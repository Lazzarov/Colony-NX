using System;
using Nx.Input;
using Verse;
using Waylith.Windowing;

namespace Nx.Game
{
    public static partial class GameInput
    {
        // Use the physical keys of Core's default bindings. The original game
        // still interprets each event in its active map, tool or world view.
        static readonly PhysicalKey[] keys={
            PhysicalKey.KeyW,PhysicalKey.KeyA,PhysicalKey.KeyS,PhysicalKey.KeyD,
            PhysicalKey.Tab,PhysicalKey.Comma,PhysicalKey.Period,PhysicalKey.Space,
            PhysicalKey.KeyQ,PhysicalKey.Home,PhysicalKey.KeyE,PhysicalKey.End
        };
        const int movement=15, shoulders=0x60, horizontal=0x500, vertical=0xa00;
        static int heldKeys,blockedKeys,axes;
        static bool connectedLastFrame;
        static OrderChord orders;
        static bool draftDown;

        // A cancelled Waylith pointer still produces a raw mouse-up event.
        // Disarm only the in-flight map gesture before Verse sees that event.
        // Never undo a single-cell command already accepted on mouse-down.
        static partial void CancelMapDrag(bool primary,bool context)
        {
            if ((!primary && !context) || Current.ProgramState!=ProgramState.Playing ||
                LongEventHandler.AnyEventNowOrWaiting || Current.Game?.CurrentMap==null ||
                RimWorld.Planet.WorldRendererUtility.WorldSelected) return;
            var selector=Find.Selector;
            if (primary) {
                if (selector?.dragBox is { active:true } box) box.active=false;
                if (Find.DesignatorManager?.Dragger is { Dragging:true } dragger) dragger.EndDrag();
            }
            if (context && selector?.gotoController is { Active:true } group) group.Deactivate();
        }

        // Escape can close Architect before the designator sees it. A later
        // tap on a portrait would then place an order on the tile underneath.
        // Use the game's current bar layout, including reordered colonists.
        static partial void ReleaseMapTool(bool closeArchitect,float x,float y)
        {
            if (padWindow!=null || Current.ProgramState!=ProgramState.Playing ||
                LongEventHandler.AnyEventNowOrWaiting || Current.Game?.CurrentMap==null ||
                RimWorld.Planet.WorldRendererUtility.WorldSelected ||
                Find.DesignatorManager?.SelectedDesignator==null || Find.Targeter?.IsTargeting==true) return;
            var stack=Find.WindowStack;
            if (stack==null || stack.NonImmediateDialogWindowOpen || stack.AnyWindowAbsorbingAllInput ||
                stack.AnySearchWidgetFocused || UnityEngine.GUIUtility.keyboardControl!=0) return;
            if (closeArchitect) {
                if (Find.MainTabsRoot?.OpenTab!=RimWorld.MainButtonDefOf.Architect) return;
            } else {
                if (UI.screenWidth<800 || UI.screenHeight<500 || !Find.PlaySettings.showColonistBar ||
                    Find.TilePicker.Active) return;
                var at=new UnityEngine.Vector2(x*(UI.screenWidth-1),y*(UI.screenHeight-1));
                if (stack.GetWindowAt(at)!=null || !Find.ColonistBar.AnyColonistOrCorpseAt(at)) return;
            }
            Find.DesignatorManager.Deselect();
        }

        static bool CanDraft()
        {
            if (Current.ProgramState!=ProgramState.Playing || LongEventHandler.AnyEventNowOrWaiting ||
                Current.Game?.CurrentMap==null || RimWorld.Planet.WorldRendererUtility.WorldSelected ||
                (Find.MainTabsRoot?.OpenTab is { } tab && tab!=RimWorld.MainButtonDefOf.Inspect) ||
                Find.DesignatorManager?.SelectedDesignator!=null ||
                Find.Targeter?.IsTargeting==true || RimWorld.KeyBindingDefOf.Command_ColonistDraft?.MainKey!=UnityEngine.KeyCode.R)
                return false;
            var selection=Find.Selector?.SelectedObjectsListForReading;
            if (selection==null || selection.Count==0) return false;
            for (int i=0;i<selection.Count;i++)
                if (selection[i] is not Pawn pawn || !pawn.IsColonistPlayerControlled) return false;
            return true;
        }

        static bool CanModifyOrder()
        {
            if (padWindow!=null || Current.ProgramState!=ProgramState.Playing || LongEventHandler.AnyEventNowOrWaiting ||
                Current.Game?.CurrentMap==null || UnityEngine.GUIUtility.keyboardControl!=0) return false;
            var stack=Find.WindowStack;
            if (stack==null || stack.AnySearchWidgetFocused) return false;
            // A queued right click can open a menu before the player picks
            // an order. Keep the modifier for that choice only.
            var window=DialogScope(stack);
            return window==null || (orders.Shift && window is FloatMenu);
        }

        static partial void RouteOrders(IInputInjector input,bool loaded,ref SceneSample frame)
        {
            if (draftDown) { input.KeyUp(PhysicalKey.KeyR); draftDown=false; }
            if (!orders.Active && (frame.Held&(SceneButtons.L|SceneButtons.X))==0 &&
                frame.Routed.Directions==0) return;
            bool before=orders.Shift;
            long now=Environment.TickCount64;
            bool busy=left || right || middle || pointer.Down;
            orders.Update(ref frame,loaded && CanModifyOrder(),busy,now);
            if (before!=orders.Shift) {
                if (orders.Shift) input.KeyDown(PhysicalKey.ShiftLeft);
                else input.KeyUp(PhysicalKey.ShiftLeft);
            }
            SetShortcutHints(orders.ShowHints(now) && !orders.ColonyPressed && !busy &&
                frame.Routed.Controls.Select==0 && frame.Routed.Controls.Context==0 &&
                frame.Routed.Controls.Contacts==0 && CanOpenPanel() && DialogScope(Find.WindowStack)==null);
            if (orders.ColonyPressed && padStore!=null && CanOpenPanel() && DialogScope(Find.WindowStack)==null)
                OpenPanel();
            // Activate the game's own draft key once. Verse decides whether
            // each selected colonist can actually be drafted or released.
            if (orders.DraftPressed && DialogScope(Find.WindowStack)==null && CanDraft()) {
                input.KeyDown(PhysicalKey.KeyR);
                draftDown=true;
            }
        }

        static int Deflection(int value,int bit)
        {
            int dead=padProfile.Value(1)*32768/100;
            return value>=dead+((axes&bit)!=0 ? 0 : 1800) ? bit : 0;
        }

        static partial void Gameplay(IInputInjector input,in SceneSample frame,bool loaded,bool allow)
        {
            ref readonly var sample=ref frame.Routed.Controls;
            bool connected=sample.Connected!=0;
            axes=connected ? Deflection(sample.LeftY,1) | Deflection(-sample.LeftX,2) |
                             Deflection(-sample.LeftY,4) | Deflection(sample.LeftX,8) : 0;
            int raw=connected ? axes | (((int)frame.Held&15)<<4) | (((int)frame.Routed.Directions&15)<<8) : 0;
            bool worldEntry=raw!=0 && loaded && !LongEventHandler.AnyEventNowOrWaiting &&
                            Current.ProgramState==ProgramState.Entry && LandingPage(Find.WindowStack);
            if (worldEntry) {
                // The world camera reads MapDolly (WASD). Q/E and Home/End
                // are tool rotation and simulation speed on the colony map.
                var d=frame.Routed.Directions;
                if ((d&DirectionButtons.Left)!=0) raw|=2;
                if ((d&DirectionButtons.Right)!=0) raw|=8;
                if ((d&DirectionButtons.Up)!=0) raw|=1;
                if ((d&DirectionButtons.Down)!=0) raw|=4;
                raw&=movement;
                if ((raw&10)==10) raw&=~10;
                if ((raw&5)==5) raw&=~5;
            }
            // Suppressed buttons have to pass through neutral. A press made in
            // a dialog must not trigger construction or unpause after closing it.
            blockedKeys&=raw;
            if (!connectedLastFrame || !allow || !loaded || !connected ||
                (!worldEntry && (Current.ProgramState!=ProgramState.Playing || Current.Game==null)) ||
                LongEventHandler.AnyEventNowOrWaiting || UnityEngine.GUIUtility.keyboardControl!=0) {
                blockedKeys=raw;
            } else if (raw!=0 && !worldEntry) {
                var windows=Find.WindowStack;
                if (windows==null || windows.AnyWindowAbsorbingAllInput || windows.NonImmediateDialogWindowOpen ||
                    windows.AnySearchWidgetFocused) blockedKeys=raw;
                else if (windows.WindowsPreventCameraMotion) blockedKeys|=raw&movement;
            }
            connectedLastFrame=connected;
            if ((raw&shoulders)==shoulders) blockedKeys|=shoulders;
            if ((raw&horizontal)==horizontal) blockedKeys|=horizontal;
            if ((raw&vertical)==vertical) blockedKeys|=vertical;
            int next=raw&~blockedKeys;
            CameraRate(sample,!worldEntry && (next&movement)!=0);
            int changed=heldKeys^next;
            if (changed==0) return;
            for (int i=0;i<keys.Length;i++)
                if ((changed&heldKeys&(1<<i))!=0) input.KeyUp(keys[i]);
            for (int i=0;i<keys.Length;i++)
                if ((changed&next&(1<<i))!=0) input.KeyDown(keys[i]);
            heldKeys=next;
        }
    }
}
