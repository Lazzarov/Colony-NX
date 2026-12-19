using System;
using System.Diagnostics;
using System.Threading;

namespace Nx.Game
{
    public static partial class GamePresentation
    {
        // These scopes are all owned by the game thread. The engine's OnUpdate
        // includes TickManager, so tick time is a subset, never an extra charge.
        static long updateStart,tickStart,waitStart,captureStart;
        static long thisUpdate,thisTick,thisWait;
        static long epoch,sumUpdate,sumTicks,sumWait,sumCapture;
        static int samples,intervalScene,intervalSpeed,currentSpeed,gen0,gen1,gen2;
        static long allocated;
        static TimeSpan paused;
        static bool updated;
        static double Millis(long ticks) => ticks*(1000.0/Stopwatch.Frequency);

        static int currentTick,intervalLimit;
        static MapRates rates;
        // PrePollEvents is one update earlier. Read both counters at the
        // frame boundary instead, and reject a map that is being replaced.
        static int TickAtCapture() =>
            Verse.Current.ProgramState==Verse.ProgramState.Playing && !Verse.LongEventHandler.AnyEventNowOrWaiting
                ? Verse.Find.TickManager?.TicksGame ?? -1 : -1;
        internal static MapRates Rates => rates;
        internal static int Limit => Waylith.EngineWindow.TargetFrameRateOverride.GetValueOrDefault();

        internal static void SelectLimit(int limit)
        {
            if (!MapRates.Adjustable(limit) || !MapRates.Adjustable(Limit) || Limit==limit) return;
            Waylith.EngineWindow.TargetFrameRateOverride=limit;
            ResetInterval();
            Log(FormattableString.Invariant($"NX session frame limit {Limit}"));
        }

        // Change just the sampling generation, preserving the published scene.
        // The render thread then starts with a fresh presentation interval.
        static void ResetInterval()
        {
            epoch=0;
            Interlocked.Add(ref scene,4);
        }

        internal static void Simulation(int speed,int tick,bool newMap)
        {
            if (newMap || tick<currentTick) rates=default;
            if (newMap || tick<currentTick || currentSpeed!=speed) ResetInterval();
            currentSpeed=speed;
            currentTick=tick;
        }
        public static void BeginUpdate()
        {
            thisTick=thisWait=0;
            updated=false;
            updateStart=Stopwatch.GetTimestamp();
        }
        public static void EndUpdate()
        {
            thisUpdate=Stopwatch.GetTimestamp()-updateStart;
            updated=true;
        }
        public static void BeginTicks() => tickStart=Stopwatch.GetTimestamp();
        public static void EndTicks() => thisTick+=Stopwatch.GetTimestamp()-tickStart;
        public static void BeginDequeue() => waitStart=Stopwatch.GetTimestamp();
        public static void EndDequeue() => thisWait=Stopwatch.GetTimestamp()-waitStart;
        public static void BeginCapture() => captureStart=Stopwatch.GetTimestamp();
        public static void EndCapture()
        {
            long now=Stopwatch.GetTimestamp();
            int state=Volatile.Read(ref scene);
            if ((state&3)!=3 || !updated) { epoch=0; return; }
            updated=false;
            if (epoch==0 || state!=intervalScene || currentSpeed!=intervalSpeed || intervalLimit!=Limit) {
                epoch=now;
                intervalScene=state;
                intervalSpeed=currentSpeed;
                intervalLimit=Limit;
                rates.Begin(Successful,TickAtCapture());
                samples=0;
                sumUpdate=sumTicks=sumWait=sumCapture=0;
                gen0=GC.CollectionCount(0);
                gen1=GC.CollectionCount(1);
                gen2=GC.CollectionCount(2);
                paused=GC.GetTotalPauseDuration();
                allocated=GC.GetTotalAllocatedBytes(false);
                return;
            }
            samples++;
            sumUpdate+=thisUpdate;
            sumTicks+=thisTick;
            sumWait+=thisWait;
            sumCapture+=now-captureStart;
            if (now-epoch<60*Stopwatch.Frequency) return;
            double seconds=(now-epoch)/(double)Stopwatch.Frequency;
            double gcMs=(GC.GetTotalPauseDuration()-paused).TotalMilliseconds;
            double kb=(GC.GetTotalAllocatedBytes(false)-allocated)/(1024.0*samples);
            if (rates.Complete(intervalLimit,intervalSpeed,Successful,TickAtCapture(),seconds,
                    Millis(sumTicks)/samples,Millis(sumWait)/samples,out var play))
                Log(FormattableString.Invariant(
                    $"NX minute cap={intervalLimit} seconds={seconds:F3} fps={play.Fps:F2} tps={play.Tps:F2}"));
            Log(FormattableString.Invariant(
                $"NX cost speed={intervalSpeed} samples={samples} seconds={seconds:F3} updateMs={Millis(sumUpdate)/samples:F2} ticksMs={Millis(sumTicks)/samples:F2} dequeueMs={Millis(sumWait)/samples:F2} captureMs={Millis(sumCapture)/samples:F2} allocKiB={kb:F1} gc={GC.CollectionCount(0)-gen0}/{GC.CollectionCount(1)-gen1}/{GC.CollectionCount(2)-gen2} gcPauseMs={gcMs:F1}"));
            epoch=0;
        }

        // Presentation thread only. At either supported cap one minute fits
        // comfortably. If the cap changes, flag overflow instead of truncating.
        static readonly long[] intervals=new long[4096];
        static long previousPresent;
        static void Distribution(string label,int count)
        {
            if (count<100 || count>intervals.Length) return;
            Array.Sort(intervals,0,count);
            int slow=(count+99)/100;
            long total=0;
            for (int i=count-slow;i<count;i++) total+=intervals[i];
            if (total<=0) return;
            double low=slow*(double)Stopwatch.Frequency/total;
            Log(FormattableString.Invariant(
                $"NX times {label} frames={count} p50Ms={Millis(intervals[(count-1)/2]):F2} p95Ms={Millis(intervals[(95*count+99)/100-1]):F2} p99Ms={Millis(intervals[(99*count+99)/100-1]):F2} maxMs={Millis(intervals[count-1]):F2} low1={low:F2}"));
        }
    }
}
