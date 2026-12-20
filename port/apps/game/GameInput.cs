using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Nx.Input;
using Waylith.Windowing;

namespace Nx.Game
{
    // One instance of the real game's window handler. All events are delivered on its main thread.
    public static partial class GameInput
    {
        // Only implemented in a desktop build explicitly prepared for a save round-trip.
        static partial void ObserveColony(bool loaded);
        static partial void DesktopStep(IWindow window,bool loaded,ref SceneSample frame);
        static partial void ShowCursor(int x,int y,bool visible,bool pressed);
        static partial void ResetKeyboard();
        static partial void ResetGamepad();
        static partial void RouteGamepad(bool loaded,bool menu,ref SceneSample frame);
        static partial void RouteOrders(IInputInjector input,bool loaded,ref SceneSample frame);
        static partial void CancelMapDrag(bool primary,bool context);
        static partial void ReleaseMapTool(bool closeArchitect,float x,float y);
        static partial void RouteLists(bool loaded,ref ControlSample sample,ref FrameActions actions);
        static partial void RouteTouchCamera(bool loaded,in ControlSample sample,ref FrameActions actions,
                                             ref bool pan,ref bool abort);
        static partial void SetPresentation(bool focused,bool loaded);
        static partial void BridgeCapture();
        static partial void EditText(IWindow window,in SceneSample frame,bool loaded,bool menu,ref bool shown);
        static IWindow currentWindow;
        static readonly ControlActions controls=new(1280,720);
        static VirtualPointer pointer => controls.Pointer;
        static readonly Stopwatch clock=Stopwatch.StartNew();
        static TimeSpan last,scrollAt;
        static int lastX=-1,lastY=-1;
        static bool left,right,middle,rightFromTouch,escape,cursorHidden;
        static readonly bool desktop=OperatingSystem.IsWindows();
        static readonly string tap=desktop ? Environment.GetEnvironmentVariable("NX_GAME_TAP") : null;
        static int bootFrames;
        [DllImport("NxInput",ExactSpelling=true)]
        static extern int nxReadControls(out SceneSample sample,int size);
        [DllImport("NxGame",ExactSpelling=true)]
        static extern int nxGameState();

        // Optional host-only replay. No operating-system mouse or desktop automation, no knowledge
        // of a dialog or a menu. The controller and this single contact use the same event path.
        static bool Contact(bool loaded,out ControlSample sample)
        {
            sample=default;
            if (string.IsNullOrEmpty(tap) || !loaded || bootFrames>=76) return false;
            if (++bootFrames<60) return false;
            var parts=tap.Split(',');
            if (parts.Length!=2 || !int.TryParse(parts[0],out int x) || !int.TryParse(parts[1],out int y) ||
                (uint)x>=1280 || (uint)y>=720) throw new ArgumentException("Expected 720p contact");
            sample.Connected=1;
            sample.Finger=1;
            sample.X=x; sample.Y=y;
            sample.Contacts=bootFrames>=65 && bootFrames<71 ? 1 : 0;
            return true;
        }

        static bool active,ignoreTouch,wasConnected,ignorePlus,ignoreZoom;
        static long resumedAt;
        static int resumeSamples;
        static float pinch;
        static partial void Gameplay(IInputInjector input,in SceneSample frame,bool loaded,bool allow);

        // Waylith samples its clock before PrePollEvents. A suspension may have
        // happened either before that sample or inside appletMainLoop/swkbd.
        // Bound both possibly affected deltas by real time back in foreground.
        // Do not cap ordinary slow frames or change the game's tick rate.
        public static float ActiveFrameSeconds(float seconds)
        {
            if (resumeSamples==0) return seconds;
            --resumeSamples;
            return Math.Min(seconds,(float)Stopwatch.GetElapsedTime(resumedAt).TotalSeconds);
        }

        static bool PollFocus(IWindow window)
        {
            int state=nxGameState();
            if (state<0) { Suspend(window); window.Platform.RequestExit(0); return false; }
            bool focused=(state&1)!=0, interrupted=(state&2)!=0;
            if (interrupted || !focused) Suspend(window);
            if (interrupted && focused) {
                resumedAt=Stopwatch.GetTimestamp();
                resumeSamples=2;
            }
            if (focused!=window.IsFocused) window.Platform.InputInjector.SetFocused(window,focused);
            return focused;
        }

        static void Suspend(IWindow window)
        {
            SetPresentation(false,false);
            ShowCursor(0,0,false,false);
            if (!active || window==null) return;
            var input=window.Platform.InputInjector;
            if (left || right || middle) {
                CancelMapDrag(left,right);
                input.CancelPointer(window,PointerKind.Mouse,PointerId.Mouse);
            }
            if (escape) input.KeyUp(PhysicalKey.Escape);
            SceneSample neutral=default;
            RouteOrders(input,false,ref neutral);
            Gameplay(input,default,false,false);
            ResetKeyboard();
            ResetGamepad();
            controls.Update(new ControlSample {Connected=1,Cancel=1},0);
            controls.Update(default,0);
            left=right=middle=rightFromTouch=escape=active=wasConnected=false;
            lastX=lastY=-1;
            ignoreTouch=ignorePlus=ignoreZoom=true;
            pinch=0;
            last=clock.Elapsed;
            scrollAt=TimeSpan.Zero;
        }

        public static unsafe void Pump(IWindow window,bool loaded)
        {
            if (currentWindow!=window) {
                Suspend(currentWindow);
                currentWindow=window;
                if (window!=null) {
                    Console.WriteLine($"NX managed budget {GC.GetGCMemoryInfo().TotalAvailableMemoryBytes} processors {Environment.ProcessorCount}");
                    // -NoWindow hides the virtual monitor as well. A hidden
                    // Offscreen window rejects focus and drops keyboard input.
                    // The VI surface and the separate hidden Win32 HWND remain
                    // in the renderer's ownership.
                    if (window.Platform.Backend==Backend.Offscreen && !window.IsVisible)
                        window.Show();
                }
                cursorHidden=false;
                bootFrames=0;
            }
            if (window==null) return;
            var input=window.Platform.InputInjector;
            if (!desktop && !PollFocus(window)) return;
            var size=window.SurfaceSize;
            if (size.Width<=0 || size.Height<=0) { Suspend(window); return; }
            SetPresentation(true,loaded);
            active=true;
            var now=clock.Elapsed;
            float seconds=Math.Clamp((float)(now-last).TotalSeconds,0,.05f);
            last=now;
            SceneSample frame=default;
            bool menu=false;
            if (desktop) {
                ObserveColony(loaded);
                if (!Contact(loaded,out frame.Routed.Controls)) frame.Routed.Controls.Connected=1;
                if (!string.IsNullOrEmpty(tap) && bootFrames==60) input.SetFocused(window,true);
                DesktopStep(window,loaded,ref frame);
            } else {
                int status=nxReadControls(out frame,sizeof(SceneSample));
                if (status<0) throw new InvalidOperationException("Controller layout mismatch");
                menu=status!=0 && !ignorePlus;
                ignorePlus=false;
            }
            BridgeCapture();
            RouteGamepad(loaded,menu,ref frame);
            ref var sample=ref frame.Routed.Controls;
            bool connected=sample.Connected!=0;
            if (ignoreTouch && sample.Contacts==0) ignoreTouch=false;
            if (ignoreTouch) sample.Contacts=0;
            if (menu) sample.Cancel=1;
            RouteOrders(input,loaded,ref frame);
            bool shown=false;
            EditText(window,frame,loaded,menu,ref shown);
            if (shown) return;
            var actions=controls.Update(sample,seconds);
            bool pan=false,abortPan=false;
            RouteLists(loaded,ref sample,ref actions);
            RouteTouchCamera(loaded,sample,ref actions,ref pan,ref abortPan);
            if (sample.Contacts!=0) cursorHidden=true;
            else if (!wasConnected && connected) cursorHidden=false;
            else if (pointer.StickMoved || sample.Select!=0 || sample.Context!=0) cursorHidden=false;
            bool lostPad=wasConnected && !connected;
            wasConnected=connected;

            void Move(int px,int py) {
                int x=(int)Math.Round(px*(size.Width-1)/1279.0);
                int y=(int)Math.Round(py*(size.Height-1)/719.0);
                if (x==lastX && y==lastY) return;
                input.MovePointer(window,ScaledPoint.FromPhysical(new PixelPoint(x,y),window.ScaleFactor).Logical);
                lastX=x;lastY=y;
            }
            void Button(PointerButton button,ref bool current,bool pressed) {
                if (current==pressed) return;
                if (button==PointerButton.Left && pressed && loaded)
                    ReleaseMapTool(false,lastX/(float)Math.Max(1,size.Width-1),lastY/(float)Math.Max(1,size.Height-1));
                current=pressed;
                if (desktop) Console.WriteLine($"NX contact {button} {pressed} {lastX} {lastY} surface {size.Width}x{size.Height} at {now.TotalSeconds:F2}s");
                if (current) input.PressButton(window,button);
                else input.ReleaseButton(window,button);
            }

            // Defer touch-down until the gesture is known. A long press or a
            // two-finger pinch must not select or place something underneath it.
            bool touch=actions.Source==PointerSource.Touch;
            // Context holds use the right button directly and never own
            // VirtualPointer. Consume B here before it releases the group
            // order or reaches Escape and clears the selected colonists.
            bool cancelContext=right && !rightFromTouch && sample.Cancel!=0;
            bool cancel=cancelContext || actions.Action==PointerAction.Cancel ||
                        (lostPad && ((right && !rightFromTouch) || (left && !touch)));
            // A long press sends a single right click. The same finger is still
            // down on the next poll and must not cancel its own button release.
            if ((cancel || (right && !rightFromTouch && sample.Contacts!=0)) && (left || right || middle)) {
                CancelMapDrag(left,right);
                input.CancelPointer(window,PointerKind.Mouse,PointerId.Mouse);
                left=right=middle=rightFromTouch=false;
                lastX=lastY=-1;
            }
            bool pair=sample.Contacts==2;
            // End the drag at its last midpoint. Returning to a single contact
            // first would feed a spurious last motion into Verse's inertia.
            if (middle && !pan) {
                if (touch && actions.Action==PointerAction.DragEnd) Move(actions.X,actions.Y);
                if (abortPan || sample.Cancel!=0) {
                    input.CancelPointer(window,PointerKind.Mouse,PointerId.Mouse);
                    middle=false;
                    lastX=lastY=-1;
                } else Button(PointerButton.Middle,ref middle,false);
            }
            if (pan && !middle) {
                Move(actions.AnchorX,actions.AnchorY);
                Button(PointerButton.Middle,ref middle,true);
            }
            if (touch && actions.Action==PointerAction.DragStart) {
                // Verse samples the final mouse position of a poll when it
                // starts a designation. Give it one poll at the true anchor.
                // The next sample carries the latest position, even on lift.
                Move(actions.AnchorX,actions.AnchorY);
                if (!pan) Button(PointerButton.Left,ref left,true);
            } else Move(pair ? (int)actions.FocusX : actions.X,pair ? (int)actions.FocusY : actions.Y);
            if (!cancel) {
                bool primary=touch ? actions.Action==PointerAction.Select || (actions.PrimaryHeld && pointer.Dragging)
                                   : actions.PrimaryHeld;
                bool context=actions.Action==PointerAction.Context ||
                    (right && !rightFromTouch && sample.Context!=0 && connected && sample.Contacts==0 && sample.Cancel==0);
                if (right && !context) Button(PointerButton.Right,ref right,false);
                Button(PointerButton.Left,ref left,primary && !pan);
                Button(PointerButton.Right,ref right,context && !primary);
                rightFromTouch=right && touch;
            }
            ShowCursor(pointer.X,pointer.Y,connected && !cursorHidden,left || right || middle);
            bool back=menu || (!cancelContext && actions.Action==PointerAction.Back);
            if (back!=escape) {
                if (back && loaded && !cancel) ReleaseMapTool(true,0,0);
                if (back) input.KeyDown(PhysicalKey.Escape); else input.KeyUp(PhysicalKey.Escape);
                escape=back;
            }
            Gameplay(input,frame,loaded,!back && !cancel && !left && !right && sample.Contacts==0 &&
                     sample.Select==0 && sample.Context==0 && sample.Cancel==0);

            if (connected && sample.ZoomIn==0 && sample.ZoomOut==0) ignoreZoom=false;
            int wheel=connected && !ignoreZoom && sample.Contacts==0 && sample.Cancel==0 ? sample.ZoomIn-sample.ZoomOut : 0;
            if (wheel==0) scrollAt=TimeSpan.Zero;
            else if (now>=scrollAt) {
                input.Scroll(window,new ScrollDelta(ScrollUnit.Lines,0,wheel));
                scrollAt=now+TimeSpan.FromMilliseconds(110);
            }
            if (!pair || sample.Cancel!=0) pinch=0;
            else {
                pinch+=MathF.Log2(actions.ZoomFactor)*5;
                int lines=Math.Clamp((int)pinch,-3,3);
                if (lines!=0) {
                    input.Scroll(window,new ScrollDelta(ScrollUnit.Lines,0,lines));
                    pinch-=lines;
                }
            }
        }
    }
}
