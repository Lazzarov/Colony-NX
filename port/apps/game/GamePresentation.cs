using System;
using System.Diagnostics;
using System.Threading;
using Verse;

namespace Nx.Game
{
    public static partial class GameInput
    {
        static int mapId=-1,firstTick,lastTick;
        static long firstStamp;
        static TimeSpeed speed;
        static bool reportedTicks;
        static System.WeakReference<Map> playedMap;
        static int playThread;

        // A direct platform quit skips GenScene.GoToMainMenu. Give the same
        // owner a chance to finish path jobs and dispose its grids while the
        // job system and renderer still exist. Never tear down a loading map.
        public static void CloseColony()
        {
            if (Environment.CurrentManagedThreadId!=playThread || playedMap==null ||
                !playedMap.TryGetTarget(out var map)) return;
            playedMap=null;
            try {
                if (Current.ProgramState!=ProgramState.Playing || LongEventHandler.AnyEventNowOrWaiting ||
                    map.Disposed) return;
                var game=Current.Game;
                if (game==null || !ReferenceEquals(map,game.CurrentMap)) return;
                game.Dispose();
                GamePresentation.Log("NX colony disposed before engine shutdown");
            } catch (Exception ex) {
                // The engine still owns the final allocation sweep.
                Console.Error.WriteLine("NX colony shutdown failed: "+ex);
            }
        }

        static partial void SetPresentation(bool focused,bool loaded)
        {
            // Only inspect Verse on its own thread. Loading a map and returning
            // from HOME must not turn a stalled frame into a TPS measurement.
            int phase=!focused ? 0 : !loaded ? 1 :
                Current.ProgramState==ProgramState.Playing ? 3 : 2;
            Map map=null;
            if (phase==3 && (LongEventHandler.AnyEventNowOrWaiting ||
                             (map=Current.Game?.CurrentMap)==null)) phase=1;
            GamePresentation.Scene(phase);
            if (phase!=3) {
                // Suspend is also used to release input before RequestExit.
                if (phase!=0) playedMap=null;
                mapId=-1;
                firstStamp=0;
                return;
            }
            var clock=Find.TickManager;
            if (clock==null) { firstStamp=0; return; }
            int tick=clock.TicksGame;
            bool newMap=mapId!=map.uniqueID || playedMap==null ||
                !playedMap.TryGetTarget(out var prior) || !ReferenceEquals(map,prior);
            if (newMap) {
                mapId=map.uniqueID;
                playThread=Environment.CurrentManagedThreadId;
                playedMap=new System.WeakReference<Map>(map);
                firstStamp=0;
                GamePresentation.Log(FormattableString.Invariant(
                    $"NX map {map.Size.x}x{map.Size.z} colonists={map.mapPawns.FreeColonistsCount} tick={tick}"));
            }
            GamePresentation.Simulation(clock.Paused ? 0 : (int)clock.CurTimeSpeed,tick,newMap);
            if (clock.Paused) { firstStamp=0; return; }
            long now=Stopwatch.GetTimestamp();
            if (firstStamp==0 || clock.CurTimeSpeed!=speed || tick<lastTick) {
                speed=clock.CurTimeSpeed;
                firstTick=lastTick=tick;
                firstStamp=now;
                reportedTicks=false;
                return;
            }
            lastTick=tick;
            long elapsed=now-firstStamp;
            if (elapsed<(reportedTicks ? 60 : 5)*Stopwatch.Frequency) return;
            double seconds=(double)elapsed/Stopwatch.Frequency;
            GamePresentation.Log(FormattableString.Invariant(
                $"NX simulation speed={speed} ticks={tick-firstTick} seconds={seconds:F3} tps={(tick-firstTick)/seconds:F2} gcBytes={GC.GetTotalMemory(false)}"));
            firstTick=tick;
            firstStamp=now;
            reportedTicks=true;
        }
    }

    // The presentation thread owns the timer. The window thread only publishes
    // phase changes, including a trip to HOME entirely between two presents.
    public static partial class GamePresentation
    {
        static int scene,observed=-1,frames;
        static long began;
        static bool first=true,reported;
        static int successful;
        // A short presentation window shared by the optional on-screen
        // counter. The renderer owns the samples and the GUI only reads the
        // published integer, so enabling the counter adds no worker thread.
        static readonly long[] hudPresents=new long[128];
        static int hudHead,hudCount;
        static long hudNext;
        static int hudFpsTenths;
        internal static int Successful => Volatile.Read(ref successful);
        internal static int HudFpsTenths => Volatile.Read(ref hudFpsTenths);
        static partial void ReportPresent();
        static partial void BridgeScene(int value);

        internal static void Scene(int value)
        {
            int current=Volatile.Read(ref scene);
            if ((current&3)!=value) {
                if (value==2) rates=default;
                Volatile.Write(ref scene,unchecked((current&~3)+4+value));
                BridgeScene(value);
            }
        }

        public static void Presented(int result)
        {
            // Count only completed calls to Queue.PresentKHR, never SkipPresent,
            // failed acquisitions, or the successful early return for a hidden window.
            if (result!=0 && result!=1000001003) return;
            Interlocked.Increment(ref successful);
            ReportPresent();
            int stamp=Volatile.Read(ref scene);
            int phase=stamp&3;
            if (phase==0) return;
            long now=Stopwatch.GetTimestamp();
            if (stamp!=observed) {
                hudHead=hudCount=0;
                hudNext=0;
                Volatile.Write(ref hudFpsTenths,0);
                observed=stamp;
                previousPresent=began=now;
                frames=0;
                reported=false;
                if (first) {
                    first=false;
                    Log("NX Vulkan first successful present");
                }
                return;
            }
            if (phase>=2 && FpsOverlay.Enabled) SampleHud(now);
            else if (hudCount!=0) {
                hudHead=hudCount=0;
                hudNext=0;
                Volatile.Write(ref hudFpsTenths,0);
            }
            if ((uint)frames<(uint)intervals.Length) intervals[frames]=now-previousPresent;
            previousPresent=now;
            ++frames;
            long elapsed=now-began;
            if (phase==1 || elapsed<(reported ? 60 : 5)*Stopwatch.Frequency) return;
            double seconds=(double)elapsed/Stopwatch.Frequency;
            string label=phase==3 ? "play" : "entry";
            Log(FormattableString.Invariant($"NX present {label} frames={frames} seconds={seconds:F3} fps={frames/seconds:F2}"));
            if (reported) Distribution(label,frames);
            began=now;
            frames=0;
            reported=true;
        }

        static void SampleHud(long now)
        {
            hudPresents[hudHead]=now;
            hudHead=(hudHead+1)&(hudPresents.Length-1);
            if (hudCount<hudPresents.Length) ++hudCount;
            int oldest=(hudHead-hudCount)&(hudPresents.Length-1);
            while (hudCount>1 && now-hudPresents[oldest]>Stopwatch.Frequency) {
                oldest=(oldest+1)&(hudPresents.Length-1);
                --hudCount;
            }
            if (now<hudNext) return;
            long span=now-hudPresents[oldest];
            if (span<Stopwatch.Frequency/4) {
                Volatile.Write(ref hudFpsTenths,0);
                return;
            }
            double rate=(hudCount-1)*10.0*Stopwatch.Frequency/span;
            Volatile.Write(ref hudFpsTenths,(int)Math.Round(Math.Min(rate,9990)));
            hudNext=now+Stopwatch.Frequency/4;
        }

        internal static void Log(string value)
        {
            try { Console.WriteLine(value); }
            catch (System.IO.IOException) { }
        }
    }
}
