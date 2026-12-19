using System;

namespace Nx.Input
{
    // A scroll can take ownership only at the start of a vertical swipe.
    // Once captured, a change of window or loss of the target must not
    // turn the remainder of the contact into a click on the next screen.
    internal struct ListGesture
    {
        bool swiping,detached;
        int previousY;

        internal bool Active => swiping;

        internal float Update(ref FrameActions a,bool canScroll)
        {
            if (a.Source!=PointerSource.Touch || !a.PrimaryHeld ||
                a.Action is PointerAction.Cancel or PointerAction.Context) {
                this=default;
                return 0;
            }
            if (a.PrimaryPressed) this=default;
            if (a.Action==PointerAction.DragStart && canScroll &&
                Math.Abs(a.Y-a.AnchorY)>Math.Abs(a.X-a.AnchorX)) {
                swiping=true;
                previousY=a.AnchorY;
            }
            if (!swiping) return 0;
            if (!canScroll) detached=true;
            int dy=previousY-a.Y;
            previousY=a.Y;
            a.PrimaryHeld=a.PrimaryPressed=false;
            a.Action=PointerAction.None;
            return detached ? 0 : dy;
        }
    }

    // At most one repaint is needed to find the list under the pointer.
    // Do not hand a held stick to another list, or back to the world.
    internal enum AxisRoute { Neutral, Probe, Camera, Scroll, Blocked }

    internal struct ListAxis
    {
        AxisRoute route;
        internal readonly bool Starting => route==AxisRoute.Neutral;

        internal AxisRoute Update(bool held,bool allowed,bool hasWindow,bool hit,bool same)
        {
            if (!held) return route=AxisRoute.Neutral;
            if (!allowed) return route=AxisRoute.Blocked;
            return route=route switch {
                AxisRoute.Neutral => hasWindow ? AxisRoute.Probe : AxisRoute.Camera,
                AxisRoute.Probe => hit ? AxisRoute.Scroll : AxisRoute.Camera,
                AxisRoute.Scroll when !hit || !same => AxisRoute.Blocked,
                _ => route
            };
        }
    }

    // Repeat a single direction only in the dialog in which it was pressed.
    // A long frame produces one step, never a burst of queued inputs.
    internal struct DialogRepeat
    {
        DirectionButtons button;
        long deadline;

        internal bool Step(DirectionButtons held,long now)
        {
            var previous=button;
            button=held;
            if (held==0 || ((int)held&((int)held-1))!=0) { deadline=0; return false; }
            if (previous==0) { deadline=now+400; return true; }
            if (held!=previous) deadline=0;
            if (deadline==0 || now<deadline) return false;
            deadline=now+130;
            return true;
        }

        internal void Disarm() => deadline=0;
    }
}
