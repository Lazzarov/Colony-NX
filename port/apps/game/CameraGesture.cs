using Nx.Input;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace Nx.Game
{
    public static partial class GameInput
    {
        static TouchCamera cameraTouch;
        static int gestureMap;
        static bool gestureWorld,worldDrag;

        // The landing page itself is a dialog with zero bounds. It deliberately
        // leaves the globe interactive. A popup above it still owns the input.
        static bool LandingPage(WindowStack stack) =>
            Current.ProgramState==ProgramState.Entry && stack!=null &&
            DialogScope(stack) is RimWorld.Page_SelectStartingSite &&
            !stack.WindowsPreventCameraMotion && !stack.AnyWindowAbsorbingAllInput &&
            !stack.AnySearchWidgetFocused && WorldRendererUtility.WorldSelected;

        static bool Uncovered(WindowStack stack,float x,float y) =>
            stack.GetWindowAt(new Vector2(x*(UI.screenWidth-1)/1279f,y*(UI.screenHeight-1)/719f))==null;

        static bool CanMoveMap(in ControlSample c,in FrameActions a,bool loaded)
        {
            if (!loaded || left || right || padWindow!=null ||
                LongEventHandler.AnyEventNowOrWaiting || GUIUtility.keyboardControl!=0) return false;
            var stack=Find.WindowStack;
            if (!LandingPage(stack) && (Current.ProgramState!=ProgramState.Playing ||
                stack==null || stack.NonImmediateDialogWindowOpen || stack.AnyWindowAbsorbingAllInput ||
                stack.AnySearchWidgetFocused || stack.WindowsPreventCameraMotion)) return false;
            bool world=WorldRendererUtility.WorldSelected;
            var map=Current.Game?.CurrentMap;
            if (!world && map==null) return false;
            if (c.Contacts==1) return world && Uncovered(stack,a.AnchorX,a.AnchorY);
            int id=map?.uniqueID ?? -1;
            if (cameraTouch.State==TouchCamera.Mode.Idle) {
                gestureMap=id;
                gestureWorld=world;
            }
            if (world!=gestureWorld || id!=gestureMap) return false;
            // Once the map owns this pair, sliding across a HUD element must
            // not terminate the drag. Modal and scene checks still run above.
            if (cameraTouch.State is TouchCamera.Mode.Pan or TouchCamera.Mode.Zoom) return true;
            return Uncovered(stack,a.FocusX,a.FocusY) && Uncovered(stack,c.X,c.Y) &&
                   Uncovered(stack,c.SecondX,c.SecondY);
        }

        static partial void RouteTouchCamera(bool loaded,in ControlSample sample,ref FrameActions actions,
                                             ref bool pan,ref bool abort)
        {
            if (sample.Contacts!=1 || !actions.PrimaryHeld) worldDrag=false;
            if (sample.Contacts<2 && cameraTouch.State==TouchCamera.Mode.Idle) {
                // Claim once at the original contact. A stationary sample in
                // the middle of a drag has no action and must not press Left.
                if (actions.Source==PointerSource.Touch && actions.Action==PointerAction.DragStart)
                    worldDrag=CanMoveMap(sample,actions,loaded);
                pan=worldDrag;
                return;
            }
            bool allowed=sample.Contacts==2 && cameraTouch.State!=TouchCamera.Mode.Blocked &&
                         CanMoveMap(sample,actions,loaded);
            var mode=cameraTouch.Update(sample,allowed,ref actions);
            pan=mode==TouchCamera.Mode.Pan;
            abort=mode==TouchCamera.Mode.Blocked && (sample.Contacts!=1 || sample.Cancel!=0);
            if (pan) {
                actions.AnchorX=cameraTouch.AnchorX;
                actions.AnchorY=cameraTouch.AnchorY;
                pointer.Position((int)actions.FocusX,(int)actions.FocusY);
            }
            if (mode==TouchCamera.Mode.Blocked) {
                actions.ZoomFactor=1;
                pinch=0;
            }
        }
    }
}
