using System;
using Nx.Input;
using RimWorld;
using UnityEngine;
using Verse;

namespace Nx.Game
{
    public static partial class GameInput
    {
        public static int MinimumLayoutWidth() =>
            Screen.width==1280 && Screen.height==720 && UI.screenHeight>=480 &&
            Prefs.UIScale>=1f && Prefs.UIScale<=1.5f ? 853 : 1024;

        public static float MenuPanelOffset()
        {
            float height=UI.screenHeight;
            float top=Math.Min(131f,height-393f);
            return Math.Max(50f,275f+top-height*.5f);
        }

        public static float TranslationPanelTop() => Math.Clamp(UI.screenHeight-387f,100f,137f);
        public static float TranslationPanelHeight() => Math.Clamp(UI.screenHeight-TranslationPanelTop()-112f,160f,400f);
        public static float MenuPanelMargin() => Math.Min(30f,UI.screenWidth-450f-436f);
        public static float MenuTitleScale() => Math.Clamp((UI.screenHeight-437f)/
            (146f*Math.Min(1f,UI.screenWidth/1032f)),.35f,.5f);
        public static int MenuLogoRight() =>
            (int)(UI.screenWidth-Math.Min(UI.screenWidth,1032)*MenuTitleScale()-54f);

        public static bool ShowLearningReadout()
        {
            if (!TutorSystem.AdaptiveTrainingEnabled) return false;
            var windows=Find.WindowStack?.Windows;
            if (windows==null) return true;
            var area=new Rect(UI.screenWidth-208,8,200,UI.screenHeight*.5f);
            for (int i=windows.Count-1;i>=0;i--) {
                var window=windows[i];
                if (window is ImmediateWindow) continue;
                if ((window is MainTabWindow or Page || window.layer==WindowLayer.Dialog) &&
                    window.windowRect.Overlaps(area)) return false;
            }
            return true;
        }

        public static void FitDialog(object candidate)
        {
            if (candidate is not Window window || window is ImmediateWindow or MainTabWindow ||
                (window is not Page && window.layer!=WindowLayer.Dialog && !window.absorbInputAroundWindow)) return;
            int width=UI.screenWidth,height=UI.screenHeight;
            var rect=window.windowRect;
            if (width<640 || height<360 || rect.width<=0 || rect.height<=0) return;
            if (rect.height>height && rect.yMin<0 && rect.yMax>height) {
                rect.height=height-8;
                rect.y=4;
            }
            if (rect.width>width && rect.xMin<0 && rect.xMax>width) {
                rect.width=width-8;
                rect.x=4;
            }
            bool panel=window is GamepadWindow && Current.ProgramState==ProgramState.Playing;
            bool ideology=window is (Page_ChooseIdeoPreset or Page_ConfigureIdeo or
                                     Page_ConfigureFluidIdeo or Page_ConfigureStartingPawns) && ModsConfig.IdeologyActive;
            if ((panel || ideology) && (TutorSystem.TutorialMode || TutorSystem.AdaptiveTrainingEnabled)) {
                const int gutter=200+8+8;
                if (panel && width-gutter-10>=800) rect.width=Math.Min(rect.width,width-gutter-10);
                if (rect.xMax>width-gutter && rect.width+gutter+4<=width)
                    rect.x=width-gutter-rect.width;
            }
            window.windowRect=rect;
        }

        static DirectionButtons requestedDirection;
        static DialogRepeat dialogRepeat;
        static Window repeatOwner;
        static bool consumeDirection;
        static WindowStack pendingStack;
        static Window pendingOwner,pendingScope,firstOwner;
        static Window focusOnOpen;
        static bool firstOnly;
        static bool SeekingButton => requestedDirection!=0 || firstOnly;
        static int fromX,fromY,targetX,targetY,firstX,firstY;
        static bool insideButton;
        static float bestDistance;

        internal static void FocusFirstButton(Window dialog) => focusOnOpen=dialog;

        static void ForgetTargets()
        {
            requestedDirection=0;
            firstOnly=false;
            pendingStack=null;
            pendingOwner=pendingScope=firstOwner=null;
            firstY=int.MaxValue;
            insideButton=false;
            bestDistance=float.PositiveInfinity;
        }

        static Window DialogScope(WindowStack stack)
        {
            var windows=stack.Windows;
            for (int i=windows.Count-1;i>=0;i--) {
                var w=windows[i];
                if (w is not ImmediateWindow && (w.absorbInputAroundWindow || w.layer==WindowLayer.Dialog))
                    return w;
            }
            if (Current.ProgramState==ProgramState.Playing && Find.MainTabsRoot?.OpenTab==MainButtonDefOf.Menu)
                return MainButtonDefOf.Menu.TabWindow;
            return null;
        }

        static Rect DeviceRect(Rect box)
        {
            var backend=UnityStubs.Gui.GuiBackend.Current;
            if (backend==null) return default;
            var min=backend.GuiToDevicePoint(box.min);
            var max=backend.GuiToDevicePoint(box.max);
            return Rect.MinMaxRect(min.x,min.y,max.x,max.y);
        }

        public static void ObserveButton(Rect box)
        {
            if (!SeekingButton || !GUI.enabled || Event.current?.type!=EventType.Repaint ||
                box.width<12 || box.height<12 || box.height>120 || box.width>UI.screenWidth*.94f) return;
            var stack=pendingStack;
            if (stack!=Find.WindowStack || !stack.CurrentWindowGetsInput) return;
            var owner=stack.currentlyDrawnWindow;
            if (pendingScope!=null && owner!=pendingScope) return;
            if (owner is Dialog_FileList && box.width<2*box.height) return;
            var rect=DeviceRect(box);
            var center=rect.center;
            if (!VisibleInList(center) || rect.width<=0 || rect.height<=0 || center.x<0 || center.y<0 ||
                center.x>=Screen.width || center.y>=Screen.height) return;
            var at=new Vector2(center.x*UI.screenWidth/Screen.width,center.y*UI.screenHeight/Screen.height);
            if (owner!=null && !owner.windowRect.Contains(at)) return;
            var top=stack.GetWindowAt(at);
            if (top!=null && top!=owner) return;
            float x=center.x*1279/(Screen.width-1);
            float y=center.y*719/(Screen.height-1);
            float dx=x-fromX,dy=y-fromY;
            float halfX=rect.width*640/Screen.width,halfY=rect.height*360/Screen.height;
            if (!firstOnly && Math.Abs(dx)<halfX && Math.Abs(dy)<halfY) { insideButton=true; return; }
            if ((owner is MainTabWindow_Menu or Dialog_SaveFileList_Load or Dialog_ResolutionConfirm ||
                 (pendingScope==null && Current.ProgramState==ProgramState.Entry)) &&
                box.height>=32 && box.width>=2.5f*box.height && box.width<=UI.screenWidth*.5f) {
                int py=(int)Math.Round(y),px=(int)Math.Round(x);
                if (py<firstY-halfY || (Math.Abs(py-firstY)<=halfY && px<firstX)) {
                    firstX=px;
                    firstY=py;
                    firstOwner=owner;
                }
            }
            if (firstOnly) return;
            bool vertical=requestedDirection==DirectionButtons.Up || requestedDirection==DirectionButtons.Down;
            int sign=requestedDirection==DirectionButtons.Up || requestedDirection==DirectionButtons.Left ? -1 : 1;
            float forward=sign*(vertical ? dy : dx);
            if (forward<1) return;
            float cross=vertical ? Math.Abs(dx) : Math.Abs(dy);
            float gap=Math.Max(0,cross-(vertical ? halfX : halfY));
            float cost=forward*forward+5*gap*gap+.035f*cross*cross;
            if (!(cost<bestDistance)) return;
            bestDistance=cost;
            targetX=(int)Math.Round(x);
            targetY=(int)Math.Round(y);
            pendingOwner=owner;
        }

        static void NavigateDialogs(bool active,ref SceneSample frame)
        {
            var focus=focusOnOpen;
            focusOnOpen=null;
            ref var c=ref frame.Routed.Controls;
            var held=frame.Routed.Directions;
            bool step=dialogRepeat.Step(held,Environment.TickCount64);
            if (held==0) { consumeDirection=false; repeatOwner=null; }
            if (consumeDirection) frame.Routed.Directions=0;
            if (!active || c.Connected==0 || c.Contacts!=0 || pointer.Down || left || right || c.Cancel!=0 ||
                c.Context!=0 || controls.PointerMoving(c) || controls.CameraHeld(c)) {
                dialogRepeat.Disarm();
                ForgetTargets();
                return;
            }
            if (!SeekingButton && !step && focus==null) return;
            if (LongEventHandler.AnyEventNowOrWaiting) { dialogRepeat.Disarm(); ForgetTargets(); return; }
            var stack=Find.WindowStack;
            if (stack==null) { dialogRepeat.Disarm(); ForgetTargets(); return; }
            var scope=DialogScope(stack);
            if (scope is Page_SelectStartingSite && LandingPage(stack)) {
                dialogRepeat.Disarm();
                ForgetTargets();
                return;
            }
            if ((scope==null && Current.ProgramState!=ProgramState.Entry) || (consumeDirection && scope!=repeatOwner)) {
                dialogRepeat.Disarm();
                ForgetTargets();
                return;
            }
            bool enter=!insideButton && firstY!=int.MaxValue;
            var owner=enter ? firstOwner : pendingOwner;
            if (SeekingButton && stack==pendingStack && scope==pendingScope &&
                (enter || float.IsFinite(bestDistance)) && (owner==null || stack.IsOpen(owner)) &&
                pointer.X==fromX && pointer.Y==fromY &&
                pointer.Position(enter ? firstX : targetX,enter ? firstY : targetY)) {
                cursorHidden=false;
                lastX=lastY=-1;
            }
            ForgetTargets();
            if (c.Select!=0) { dialogRepeat.Disarm(); return; }
            if (step) {
                requestedDirection=held;
                repeatOwner=scope;
                consumeDirection=true;
                frame.Routed.Directions=0;
            } else if (focus!=null && scope==focus) {
                firstOnly=true;
            } else return;
            pendingStack=stack;
            pendingScope=scope;
            fromX=pointer.X;
            fromY=pointer.Y;
        }
    }
}
