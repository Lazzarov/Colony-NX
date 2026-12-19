namespace Nx.Input
{
    // One bit per physical button, in ControlProfile order. Keep the existing
    // native ABI: touch coordinates and both axes bypass the digital mapping.
    internal static class GamepadButtons
    {
        internal static int Read(in SceneSample frame)
        {
            ref readonly var c=ref frame.Routed.Controls;
            int extra=(int)frame.Held;
            return (c.Select&1) | ((c.Cancel&1)<<1) | ((extra&1)<<2) | ((c.Context&1)<<3) |
                ((extra&6)<<3) | ((c.ZoomIn&1)<<6) | ((c.ZoomOut&1)<<7) |
                ((extra&8)<<5) | (((int)frame.Routed.Directions&15)<<9);
        }

        internal static void Write(ref SceneSample frame,int mask)
        {
            ref var c=ref frame.Routed.Controls;
            c.Select=mask&1;
            c.Cancel=(mask>>1)&1;
            c.Context=(mask>>3)&1;
            c.ZoomIn=(mask>>6)&1;
            c.ZoomOut=(mask>>7)&1;
            frame.Held=(frame.Held & (SceneButtons.StickL|SceneButtons.StickR)) |
                (SceneButtons)(((mask>>2)&1) | ((mask>>3)&6) | ((mask>>5)&8));
            frame.Routed.Directions=(DirectionButtons)((mask>>9)&15);
        }

        internal static int Map(int mask,in ControlProfile profile)
        {
            if (mask==0 || profile.Bindings==ControlProfile.Identity) return mask;
            int result=0;
            for (int i=0;i<ControlProfile.ButtonCount;i++)
                if ((mask&(1<<i))!=0) result|=1<<profile.ActionFor(i);
            return result;
        }
    }
}
