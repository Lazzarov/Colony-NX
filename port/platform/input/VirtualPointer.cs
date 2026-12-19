using System;

namespace Nx.Input
{
    // One absolute contact in logical pixels, stick axes in the libnx signed range.
    public struct PointerFrame
    {
        public int RightX, RightY, Contacts, Finger, X, Y;
        public bool Connected, Select, Cancel;
    }

    public enum PointerSource { None, Pad, Touch }

    public sealed class VirtualPointer
    {
        readonly int maxX, maxY;
        float deadZone, speed;
        float px, py;
        bool selectBlocked = true, touchBlocked;
        int finger;

        public int X => (int)(px + .5f);
        public int Y => (int)(py + .5f);
        public int AnchorX { get; private set; }
        public int AnchorY { get; private set; }
        public PointerSource Owner { get; private set; }
        public bool Down => Owner != PointerSource.None;
        public bool Pressed { get; private set; }
        public bool Released { get; private set; }
        public bool Cancelled { get; private set; }
        public bool StickMoved { get; private set; }
        public bool Dragging { get; private set; }
        public bool DragEnded { get; private set; }

        public VirtualPointer(int width, int height, float pixelsPerSecond = 920, float deadZone = .18f)
        {
            if (width < 1 || height < 1) throw new ArgumentOutOfRangeException();
            Configure(pixelsPerSecond, deadZone);
            maxX = width - 1;
            maxY = height - 1;
            px = maxX * .5f;
            py = maxY * .5f;
        }

        internal void Configure(float pixelsPerSecond, float deadZone)
        {
            if (!(pixelsPerSecond > 0 && pixelsPerSecond <= 20000) ||
                !(deadZone >= 0 && deadZone < 1)) throw new ArgumentOutOfRangeException();
            speed = pixelsPerSecond;
            this.deadZone = deadZone;
        }

        internal bool Position(int x, int y)
        {
            if (Down || x<0 || y<0 || x>maxX || y>maxY) return false;
            px=x; py=y;
            return true;
        }

        void Start(PointerSource source)
        {
            Owner = source;
            Pressed = true;
            AnchorX = X;
            AnchorY = Y;
        }

        void Stop(bool cancel)
        {
            Cancelled = Down && cancel;
            Released = Down && !cancel;
            DragEnded = Dragging && Released;
            Owner = PointerSource.None;
            Dragging = false;
        }

        public void Update(PointerFrame frame, float seconds)
        {
            Pressed = Released = Cancelled = DragEnded = StickMoved = false;
            if (frame.Contacts == 0) touchBlocked = false;
            if (!frame.Connected || frame.Cancel || frame.Contacts != 0) selectBlocked = true;
            else if (!frame.Select) selectBlocked = false;

            // Changing the active finger or adding another cancels the gesture.
            // Wait for a neutral sample before acquiring the next one.
            if (frame.Cancel || frame.Contacts > 1 || frame.Contacts < 0 ||
                (Owner == PointerSource.Touch && frame.Contacts == 1 && finger != frame.Finger))
            {
                touchBlocked = frame.Contacts != 0;
                Stop(true);
                return;
            }
            if (touchBlocked) return;
            if (Owner == PointerSource.Pad && (!frame.Connected || frame.Contacts != 0))
            {
                Stop(true);
                return;
            }
            if (frame.Contacts == 1)
            {
                px = Math.Clamp(frame.X, 0, maxX);
                py = Math.Clamp(frame.Y, 0, maxY);
                finger = frame.Finger;
                if (!Down) Start(PointerSource.Touch);
            }
            else if (Owner == PointerSource.Touch)
            {
                Stop(false);
                return;
            }
            else if (frame.Connected)
            {
                if (Owner == PointerSource.Pad && !frame.Select) { Stop(false); return; }
                if (!Down && frame.Select && !selectBlocked) Start(PointerSource.Pad);
                float x = Math.Clamp(frame.RightX, -32768, 32767) / 32768f;
                float y = Math.Clamp(frame.RightY, -32768, 32767) / 32768f;
                float radius = MathF.Sqrt(x*x + y*y);
                if (radius > deadZone && seconds > 0)
                {
                    float t = (Math.Min(radius, 1) - deadZone) / (1 - deadZone);
                    float step = speed * (.18f + .82f*t) * t * Math.Min(seconds, .05f) / radius;
                    int oldX = X, oldY = Y;
                    px = Math.Clamp(px + x * step, 0, maxX);
                    py = Math.Clamp(py - y * step, 0, maxY);
                    StickMoved = oldX != X || oldY != Y;
                }
            }
            if (Down && (Math.Abs(X - AnchorX) >= 5 || Math.Abs(Y - AnchorY) >= 5)) Dragging = true;
        }
    }
}
