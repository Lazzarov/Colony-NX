using System;

namespace Nx.Input
{
    // One gesture owns the contacts until both fingers are lifted. The OS may
    // change their order from one poll to the next without changing their IDs.
    internal struct TouchCamera
    {
        internal enum Mode { Idle, Pending, Pan, Zoom, Blocked }
        internal Mode State { get; private set; }
        int first,second,ax,ay,bx,by;
        float startSpan;
        internal readonly int AnchorX => (ax+bx)/2;
        internal readonly int AnchorY => (ay+by)/2;

        internal Mode Update(in ControlSample c,bool allowed,ref FrameActions a)
        {
            if (c.Contacts==0) { this=default; return Mode.Idle; }
            if (c.Contacts==1 && State==Mode.Idle) return Mode.Idle;
            float zoom=a.ZoomFactor;
            a.ZoomFactor=1;
            if (State==Mode.Blocked || !allowed || c.Contacts!=2 || c.Cancel!=0 || c.Context!=0 ||
                c.Select!=0 || c.Finger==c.SecondFinger || (uint)c.X>=1280 || (uint)c.SecondX>=1280 ||
                (uint)c.Y>=720 || (uint)c.SecondY>=720) return State=Mode.Blocked;

            bool reverse=c.Finger>c.SecondFinger;
            int idA=reverse ? c.SecondFinger : c.Finger,idB=reverse ? c.Finger : c.SecondFinger;
            int x=reverse ? c.SecondX : c.X,y=reverse ? c.SecondY : c.Y;
            int u=reverse ? c.X : c.SecondX,v=reverse ? c.Y : c.SecondY;
            float span=MathF.Sqrt((u-x)*(u-x)+(v-y)*(v-y));
            if (span<16) return State=Mode.Blocked;
            if (State==Mode.Idle) {
                first=idA; second=idB;
                ax=x; ay=y; bx=u; by=v;
                startSpan=span;
                State=Mode.Pending;
            }
            if (first!=idA || second!=idB) return State=Mode.Blocked;
            if (State==Mode.Zoom) a.ZoomFactor=zoom;
            else if (State==Mode.Pending) {
                int dx=x-ax,dy=y-ay,du=u-bx,dv=v-by;
                int lengthA=dx*dx+dy*dy,lengthB=du*du+dv*dv;
                int dot=dx*du+dy*dv;
                float center2=((dx+du)*(dx+du)+(dy+dv)*(dy+dv))*.25f;
                float spread=Math.Abs(span-startSpan);
                if (center2>=64 && lengthA>=16 && lengthB>=16 && dot>0 && spread*spread<center2)
                    State=Mode.Pan;
                else if (spread>=Math.Min(8,startSpan*.125f)) {
                    State=Mode.Zoom;
                    // Include the small changes hidden while deciding which gesture won.
                    a.ZoomFactor=Math.Clamp(span/startSpan,.5f,2f);
                }
            }
            return State;
        }
    }
}
