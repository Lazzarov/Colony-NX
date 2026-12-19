using System;
using Nx.Input;
using RimWorld;
using UnityEngine;
using Verse;

namespace Nx.Game
{
    public static partial class GameInput
    {
        // Keep only the innermost matching pane from the preceding repaint.
        // Match it again by window, nesting and geometry before applying input.
        // Never retain an arbitrary reference to the game's Vector2.
        struct Pane
        {
            public WindowStack stack;
            public Window window;
            public Rect box;
            public int depth;
            public bool vertical,horizontal;
            public readonly bool Same(in Pane other) =>
                stack!=null && stack==other.stack && window==other.window && depth==other.depth &&
                box==other.box && vertical==other.vertical && horizontal==other.horizontal;
        }

        static readonly Rect[] listClips=new Rect[16];
        static Pane hitPane,scrollPane;
        static Vector2 listPoint,listDelta;
        static ListGesture listGesture;
        static ListAxis listAxis;
        static bool probeList,touchProbe;

        static void ForgetLists()
        {
            hitPane=scrollPane=default;
            listGesture=default;
            listAxis=default;
            probeList=touchProbe=false;
            listDelta=default;
        }

        static bool VisibleInList(Vector2 center)
        {
            int depth=Widgets.mouseOverScrollViewStack.Count;
            return depth==0 || (depth<=listClips.Length && listClips[depth-1].Contains(center));
        }

        public static void ObserveList(Rect outer,ref Vector2 position,Rect contents)
        {
            if ((!probeList && requestedDirection==0) || Event.current?.type!=EventType.Repaint) return;
            int depth=Widgets.mouseOverScrollViewStack.Count;
            if ((uint)depth>=listClips.Length) return;
            var box=GUIUtility.GUIToScreenRect(outer);
            var clip=box;
            if (depth>0) {
                var parent=listClips[depth-1];
                float x=Math.Max(parent.xMin,box.xMin),y=Math.Max(parent.yMin,box.yMin);
                clip=new Rect(x,y,Math.Max(0,Math.Min(parent.xMax,box.xMax)-x),
                    Math.Max(0,Math.Min(parent.yMax,box.yMax)-y));
            }
            listClips[depth]=clip;
            if (!probeList || !GUI.enabled || !clip.Contains(listPoint) || outer.width<=0 || outer.height<=0) return;
            float maxX=contents.width-outer.width,maxY=contents.height-outer.height;
            if (!(maxY>0 || (!touchProbe && maxX>0))) return;
            // Keep the original scrollbars draggable at the right/bottom edges.
            if (touchProbe && (listPoint.x>=box.xMax-18*box.width/outer.width ||
                               (maxX>0 && listPoint.y>=box.yMax-18*box.height/outer.height))) return;
            var stack=Find.WindowStack;
            if (stack==null || !stack.CurrentWindowGetsInput) return;
            var owner=stack.currentlyDrawnWindow;
            if (owner==null && Current.ProgramState!=ProgramState.Entry) return;
            if (owner is ImmediateWindow || (owner!=null && owner.layer!=WindowLayer.Dialog &&
                !owner.absorbInputAroundWindow && owner is not MainTabWindow && Current.ProgramState!=ProgramState.Entry)) return;
            var at=new Vector2(listPoint.x*UI.screenWidth/Screen.width,listPoint.y*UI.screenHeight/Screen.height);
            var top=stack.GetWindowAt(at);
            if ((top!=null && top!=owner) || (owner!=null && !owner.windowRect.Contains(at))) return;
            var pane=new Pane { stack=stack,window=owner,box=box,depth=depth,vertical=maxY>0,horizontal=maxX>0 };
            if (hitPane.stack==null || depth>=hitPane.depth) hitPane=pane;
            if (!pane.Same(scrollPane)) return;
            // Only the scroll offset changes. Verse retains clamping, scrollbar
            // handling, scaling and the complete row hit-testing path.
            if (pane.vertical && listDelta.y!=0)
                position.y=Math.Clamp(position.y+listDelta.y*outer.height/box.height,0,maxY);
            if (pane.horizontal && listDelta.x!=0)
                position.x=Math.Clamp(position.x+listDelta.x*outer.width/box.width,0,maxX);
            listDelta=default;
        }

        static partial void RouteLists(bool loaded,ref ControlSample sample,ref FrameActions actions)
        {
            var pane=hitPane;
            hitPane=default;
            listDelta=default;
            probeList=false;
            bool touch=actions.Source==PointerSource.Touch && sample.Contacts==1 && actions.PrimaryHeld;
            bool held=controls.PanHeld(sample);
            bool moving=held && (actions.PanX!=0 || actions.PanY!=0);
            bool active=loaded && padWindow==null && sample.Cancel==0 && sample.Context==0 && !left && !right &&
                (touch || (moving && sample.Select==0 && sample.ZoomIn==0 && sample.ZoomOut==0)) &&
                !LongEventHandler.AnyEventNowOrWaiting;
            bool match=active && touch==touchProbe && pane.stack!=null && pane.stack==Find.WindowStack &&
                       (pane.window==null || pane.stack.IsOpen(pane.window));
            float swipe=listGesture.Update(ref actions,match && pane.vertical && !actions.PrimaryPressed &&
                (!listGesture.Active || pane.Same(scrollPane)));
            bool hasWindow=active && moving && listAxis.Starting &&
                (Current.ProgramState==ProgramState.Entry || Find.MainTabsRoot?.OpenTab!=null ||
                 Find.WindowStack?.NonImmediateDialogWindowOpen==true || Find.WindowStack?.AnyWindowAbsorbingAllInput==true);
            var route=listAxis.Update(held,active && moving,hasWindow,match,pane.Same(scrollPane));
            if (route is AxisRoute.Probe or AxisRoute.Scroll or AxisRoute.Blocked) sample.LeftX=sample.LeftY=0;
            if (!active || (!touch && route is not (AxisRoute.Probe or AxisRoute.Scroll))) {
                scrollPane=default;
                return;
            }
            probeList=true;
            touchProbe=touch;
            listPoint=new Vector2((touch ? actions.AnchorX : actions.X)*(Screen.width-1)/1279f,
                                  (touch ? actions.AnchorY : actions.Y)*(Screen.height-1)/719f);
            if (touch) {
                scrollPane=match ? pane : default;
                listDelta.y=swipe*(Screen.height-1)/719f;
                return;
            }
            scrollPane=route==AxisRoute.Scroll ? pane : default;
            if (route==AxisRoute.Scroll) {
                cursorHidden=false;
                listDelta.x=actions.PanX*(Screen.width-1)/1279f;
                listDelta.y=actions.PanY*(Screen.height-1)/719f;
            }
        }
    }
}
