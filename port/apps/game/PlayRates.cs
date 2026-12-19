namespace Nx.Game
{
    // One game-thread sample with the same endpoints for ticks and
    // successful presentations. Store only normal-speed play on this map.
    internal readonly struct PlayRates
    {
        internal readonly double Fps,Tps,TickMs,WaitMs;
        internal readonly bool Ready;
        internal PlayRates(int frames,int ticks,double seconds,double tickMs,double waitMs)
        {
            Fps=frames/seconds;
            Tps=ticks/seconds;
            TickMs=tickMs;
            WaitMs=waitMs;
            Ready=true;
        }
    }

    internal struct MapRates
    {
        int startFrame,startTick;
        internal PlayRates At30,At60;
        internal static bool Adjustable(int limit) => limit is 30 or 60;

        internal void Begin(int frame,int tick)
        {
            startFrame=frame;
            startTick=tick;
        }

        internal bool Complete(int limit,int speed,int frame,int tick,double seconds,
                               double tickMs,double waitMs,out PlayRates result)
        {
            result=default;
            int frames=unchecked(frame-startFrame);
            if (speed!=1 || !Adjustable(limit) || frames<=0 || startTick<0 || tick<startTick || seconds<60 ||
                !double.IsFinite(seconds)) return false;
            result=new PlayRates(frames,tick-startTick,seconds,tickMs,waitMs);
            if (limit==30) At30=result;
            else At60=result;
            return true;
        }
    }
}
