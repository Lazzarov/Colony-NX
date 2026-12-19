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
        static bool gestureWorld;

        static bool CanMoveMap(in ControlSample c,in FrameActions a,bool loaded)
        {
            if (!loaded || left || right || padWindow!=null || Current.Game==null ||
                Current.ProgramState!=ProgramState.Playing || LongEventHandler.AnyEventNowOrWaiting ||
                GUIUtility.keyboardControl!=0) return false;
            var stack=Find.WindowStack;
            if (stack==null || stack.NonImmediateDialogWindowOpen || stack.AnyWindowAbsorbingAllInput ||
                stack.AnySearchWidgetFocused || stack.WindowsPreventCameraMotion) return false;
            bool world=WorldRendererUtility.WorldSelected;
            var map=Current.Game.CurrentMap;
            if (!world && map==null) return false;
            int id=map?.uniqueID ?? -1;
            if (cameraTouch.State==TouchCamera.Mode.Idle) {
                gestureMap=id;
                gestureWorld=world;
            }
            if (world!=gestureWorld || id!=gestureMap) return false;
            // Once the map owns this pair, sliding across a HUD element must
            // not terminate the drag. Modal and scene checks still run above.
            if (cameraTouch.State is TouchCamera.Mode.Pan or TouchCamera.Mode.Zoom) return true;
            bool Uncovered(float x,float y) =>
                stack.GetWindowAt(new Vector2(x*(UI.screenWidth-1)/1279f,y*(UI.screenHeight-1)/719f))==null;
            return Uncovered(a.FocusX,a.FocusY) && Uncovered(c.X,c.Y) && Uncovered(c.SecondX,c.SecondY);
        }

        static partial void RouteTouchCamera(bool loaded,in ControlSample sample,ref FrameActions actions,
                                             ref bool pan,ref bool abort)
        {
            if (sample.Contacts<2 && cameraTouch.State==TouchCamera.Mode.Idle) return;
            // Before a colony exists the planet picker owns its original
            // wheel input. Only take over gestures that start during play.
            if (cameraTouch.State==TouchCamera.Mode.Idle && loaded &&
                Current.ProgramState==ProgramState.Entry) return;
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
