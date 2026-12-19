using System;
using System.Runtime.InteropServices;

namespace Nx.Input
{
    // One libnx poll. Fixed-width integers match nxinput::ControlSample.
    [StructLayout(LayoutKind.Sequential)]
    public struct ControlSample
    {
        public int Connected, Select, Cancel, RightX, RightY, Contacts, Finger, X, Y;
        public int LeftX, LeftY, Context, ZoomIn, ZoomOut, SecondFinger, SecondX, SecondY;

        internal readonly PointerFrame Pointer => new PointerFrame {
            Connected=Connected!=0, Select=Select!=0, Cancel=Connected!=0 && Cancel!=0,
            RightX=RightX, RightY=RightY, Contacts=Contacts, Finger=Finger, X=X, Y=Y
        };
    }

    // The game and the shared input router use the same libnx wire layout.
    [Flags]
    public enum DirectionButtons : int { None=0, Left=1, Up=2, Right=4, Down=8 }

    [Flags]
    public enum SceneButtons : int { None=0, X=1, L=2, R=4, Minus=8, StickL=16, StickR=32 }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RoutedSample
    {
        public ControlSample Controls;
        public DirectionButtons Directions;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SceneSample
    {
        public RoutedSample Routed;
        public SceneButtons Held;
    }

    public enum PointerAction { None, Select, DragStart, DragMove, DragEnd, Cancel, Context, Back }

    // One edge or drag update plus independent camera motion in logical screen pixels.
    public struct FrameActions
    {
        public PointerAction Action;
        public PointerSource Source;
        public bool PrimaryPressed, PrimaryHeld;
        public int X, Y, AnchorX, AnchorY;
        public float PanX, PanY, ZoomFactor, FocusX, FocusY;
    }

    public sealed class ControlActions
    {
        readonly VirtualPointer pointer;
        internal VirtualPointer Pointer => pointer;
        readonly int maxX, maxY;
        float panSpeed, holdTime, stickDeadZone;
        bool contextReady, backReady, hasPair;
        int first, second;
        float held, span;

        public ControlActions(int width, int height, float pointerSpeed=920, float deadZone=.18f,
                              float panPixelsPerSecond=700, float holdSeconds=.5f)
        {
            pointer = new VirtualPointer(width,height);
            maxX=width-1; maxY=height-1;
            Configure(pointerSpeed,deadZone,panPixelsPerSecond,holdSeconds);
        }

        // Reconfigure in place without re-arming buttons or resetting the cursor.
        public void Configure(float pointerSpeed, float deadZone, float panPixelsPerSecond, float holdSeconds)
        {
            if (!(panPixelsPerSecond>0 && panPixelsPerSecond<=20000) ||
                !(holdSeconds>0 && holdSeconds<=5)) throw new ArgumentOutOfRangeException();
            pointer.Configure(pointerSpeed,deadZone);
            stickDeadZone=deadZone;
            panSpeed=panPixelsPerSecond;
            holdTime=holdSeconds;
        }

        public FrameActions Update(in ControlSample sample, float seconds)
        {
            var frame = sample.Pointer;
            float dt = seconds>0 && float.IsFinite(seconds) ? Math.Min(.05f,seconds) : 0;
            var previous = pointer.Owner;
            bool dragging = pointer.Dragging;
            int oldX=pointer.X, oldY=pointer.Y;
            bool back = backReady && frame.Cancel;
            bool context = contextReady && frame.Connected && sample.Context!=0;
            backReady = frame.Connected && !frame.Cancel;
            contextReady = frame.Connected && sample.Context==0 && frame.Contacts==0;

            pointer.Update(frame,dt);
            var result = new FrameActions {
                X=pointer.X, Y=pointer.Y, AnchorX=pointer.AnchorX, AnchorY=pointer.AnchorY,
                Source=pointer.Down ? pointer.Owner : previous, ZoomFactor=1,
                FocusX=pointer.X, FocusY=pointer.Y
            };
            if (pointer.Cancelled) result.Action=PointerAction.Cancel;
            else if (pointer.Released) result.Action=pointer.DragEnded ? PointerAction.DragEnd : PointerAction.Select;
            else if (pointer.Dragging && !dragging) result.Action=PointerAction.DragStart;
            else if (pointer.Dragging && (pointer.X!=oldX || pointer.Y!=oldY)) result.Action=PointerAction.DragMove;
            else if (back && frame.Contacts==0) {
                result.Source=PointerSource.Pad;
                result.Action=PointerAction.Back;
            }
            else if (context && !frame.Cancel && !pointer.Down && frame.Contacts==0) {
                result.Source=PointerSource.Pad;
                result.Action=PointerAction.Context;
            }

            // Consume a long press through the same neutral-contact latch as cancellation.
            if (pointer.Owner==PointerSource.Touch && !pointer.Dragging) {
                held = pointer.Pressed ? 0 : held+dt;
                if (held>=holdTime) {
                    result.Action=PointerAction.Context;
                    frame.Cancel=true;
                    pointer.Update(frame,0);
                    held=0;
                }
            } else held=0;

            if (!frame.Cancel && frame.Contacts==2 && sample.Finger!=sample.SecondFinger)
                Pinch(sample,ref result);
            else hasPair=false;
            if (frame.Connected && !frame.Cancel && frame.Contacts==0 && previous!=PointerSource.Touch)
                Camera(sample,dt,ref result);
            result.PrimaryPressed=pointer.Pressed;
            result.PrimaryHeld=pointer.Down;
            return result;
        }

        void Pinch(in ControlSample sample, ref FrameActions result)
        {
            int a=Math.Min(sample.Finger,sample.SecondFinger), b=Math.Max(sample.Finger,sample.SecondFinger);
            float x=Math.Clamp(sample.X,0,maxX), y=Math.Clamp(sample.Y,0,maxY);
            float dx=Math.Clamp(sample.SecondX,0,maxX)-x, dy=Math.Clamp(sample.SecondY,0,maxY)-y;
            float distance=MathF.Sqrt(dx*dx+dy*dy);
            result.FocusX=x+dx*.5f;
            result.FocusY=y+dy*.5f;
            if (hasPair && a==first && b==second && distance>=16) {
                if (Math.Abs(distance-span)<2) return;
                result.ZoomFactor=Math.Clamp(distance/span,.5f,2f);
            }
            first=a; second=b; span=distance;
            hasPair=distance>=16;
        }

        internal bool InBounds(int x, int y) => x>=0 && y>=0 && x<=maxX && y<=maxY;

        internal bool MoveFocus(int x, int y, ref FrameActions actions)
        {
            if (!pointer.Position(x,y)) return false;
            actions.X=x; actions.Y=y;
            actions.FocusX=x; actions.FocusY=y;
            return true;
        }

        internal bool PointerMoving(in ControlSample sample)
        {
            float x=sample.RightX/32768f, y=sample.RightY/32768f;
            return x*x+y*y>stickDeadZone*stickDeadZone;
        }

        // Track the physical deflection even while a touch suppresses camera output.
        internal bool CameraHeld(in ControlSample sample) =>
            PanHeld(sample) || (sample.Connected!=0 && (sample.ZoomIn!=0 || sample.ZoomOut!=0));

        internal bool PanHeld(in ControlSample sample)
        {
            if (sample.Connected==0) return false;
            float x=sample.LeftX/32768f, y=sample.LeftY/32768f;
            return x*x+y*y>stickDeadZone*stickDeadZone;
        }

        void Camera(in ControlSample sample, float dt, ref FrameActions result)
        {
            float dead=stickDeadZone;
            float x=Math.Clamp(sample.LeftX,-32768,32767)/32768f;
            float y=Math.Clamp(sample.LeftY,-32768,32767)/32768f;
            float length=MathF.Sqrt(x*x+y*y);
            if (length>dead) {
                float step=panSpeed*dt*(Math.Min(length,1)-dead)/((1-dead)*length);
                result.PanX=x*step;
                result.PanY=-y*step;
            }
            int direction=(sample.ZoomIn!=0?1:0)-(sample.ZoomOut!=0?1:0);
            if (direction!=0) result.ZoomFactor=MathF.Pow(2,dt*direction);
        }
    }
}
