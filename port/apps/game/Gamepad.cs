using System;
using Nx.Input;
using Verse;

namespace Nx.Game
{
    public static partial class GameInput
    {
        static ProfileStore padStore;
        static ControlProfile padProfile=ControlProfile.Default;
        static GamepadWindow padWindow;
        static bool quickHeld=true,waitForButtons=true,finePointer,waitForPan;
        static int openingButtons;
        static CameraMapConfig scaledCamera;
        static float originalRate,scaledRate;

        static void SetProfile(ControlProfile profile)
        {
            padProfile=profile;
            RefreshButtonLabels(profile);
            finePointer=false;
            profile.Apply(controls);
        }

        static partial void ResetGamepad()
        {
            cameraTouch=default;
            worldDrag=false;
            quickHeld=waitForButtons=waitForPan=true;
            dialogRepeat=default;
            repeatOwner=null;
            focusOnOpen=null;
            consumeDirection=false;
            ForgetTargets();
            ForgetLists();
            if (finePointer) SetProfile(padProfile);
            ResetCameraRate();
        }

        static void ResetCameraRate()
        {
            if (scaledCamera!=null && scaledCamera.dollyRateKeys==scaledRate)
                scaledCamera.dollyRateKeys=originalRate;
            scaledCamera=null;
        }

        // Scale the original keyboard dolly, leaving camera bounds, damping,
        // zoom and world navigation to the game. Never write a camera setting.
        static void CameraRate(in ControlSample sample,bool moving)
        {
            ResetCameraRate();
            if (!moving) return;
            var config=Find.CameraDriver?.config;
            if (config==null || !(config.dollyRateKeys>0)) return;
            float x=sample.LeftX/32768f,y=sample.LeftY/32768f;
            float dead=padProfile.Value(1)*.01f;
            float magnitude=Math.Clamp((MathF.Sqrt(x*x+y*y)-dead)/(1-dead),.16f,1);
            scaledCamera=config;
            originalRate=config.dollyRateKeys;
            scaledRate=originalRate*magnitude*(padProfile.Value(2)/700f);
            config.dollyRateKeys=scaledRate;
        }

        static void PanelClosed()
        {
            padWindow=null;
            waitForButtons=waitForPan=true;
            if (padStore!=null) SetProfile(padStore.Saved);
        }

        static bool CanOpenPanel()
        {
            if (Current.ProgramState!=ProgramState.Entry && Current.ProgramState!=ProgramState.Playing)
                return false;
            var stack=Find.WindowStack;
            return stack!=null && !stack.NonImmediateDialogWindowOpen && !stack.AnyWindowAbsorbingAllInput &&
                   !stack.AnySearchWidgetFocused && UnityEngine.GUIUtility.keyboardControl==0;
        }

        static void OpenPanel()
        {
            padWindow=new GamepadWindow(padStore,PanelClosed);
            Find.WindowStack.Add(padWindow);
            waitForPan=true;
        }

        // The colony shortcut opens later in the same poll, after remapping.
        // Remember its physical buttons and release each one independently.
        // R3 opens on a neutral digital sample, so it leaves no blocked keys.
        static int PanelButtons(int buttons,bool panel)
        {
            if (!panel) {
                openingButtons=buttons;
                return buttons;
            }
            openingButtons&=buttons;
            return buttons&~openingButtons;
        }

        static partial void RouteGamepad(bool loaded,bool menu,ref SceneSample frame)
        {
            ref var c=ref frame.Routed.Controls;
            bool connected=c.Connected!=0;
            bool quick=(frame.Held&SceneButtons.StickR)!=0;
            bool request=connected && quick && !quickHeld;
            quickHeld=quick || !connected;
            int buttons=GamepadButtons.Read(frame);
            if (!connected) { waitForButtons=waitForPan=true; buttons=0; }
            if (waitForButtons) {
                if (connected && buttons==0) waitForButtons=false;
                buttons=0;
            }
            if (loaded && padStore==null && !LongEventHandler.AnyEventNowOrWaiting) {
                padStore=ProfileStore.ForGame(GenFilePaths.ConfigFolderPath);
                FpsOverlay.Load(GenFilePaths.ConfigFolderPath);
                SetProfile(padStore.Saved);
                GamePresentation.Log("NX gamepad profile "+padStore.Status);
            }
            if (padStore!=null && loaded && !LongEventHandler.AnyEventNowOrWaiting)
                FpsOverlay.SyncWindow();
            if (padWindow!=null && (!loaded || !padWindow.IsOpen)) PanelClosed();
            if (request && loaded && padStore!=null && !menu && buttons==0 && !left && !right &&
                !pointer.Down && c.Contacts==0 && !LongEventHandler.AnyEventNowOrWaiting) {
                if (padWindow!=null) padWindow.Close();
                else if (CanOpenPanel()) OpenPanel();
            }

            // In the settings window the physical controls are always the
            // ones printed on its buttons. A custom layout cannot lock it.
            bool panel=padWindow!=null;
            buttons=PanelButtons(buttons,panel);
            bool fine=connected && !panel && (frame.Held&SceneButtons.StickL)!=0;
            if (fine!=finePointer) {
                finePointer=fine;
                pointer.Configure(padProfile.Value(0)*(fine ? .25f : 1f),padProfile.Value(1)*.01f);
            }
            if (fine || panel) waitForPan=true;
            if (waitForPan) {
                int dead=padProfile.Value(1)*32768/100;
                if (!fine && !panel && connected && Math.Abs((long)c.LeftX)<=dead && Math.Abs((long)c.LeftY)<=dead)
                    waitForPan=false;
                c.LeftX=c.LeftY=0;
            }
            if (panel) {
                GamepadButtons.Write(ref frame,buttons);
                if (padWindow.Navigate(frame,pointer,controls.PointerMoving(c))) {
                    cursorHidden=false;
                    lastX=lastY=-1;
                }
                // Consume page and focus navigation, including shoulder chords.
                buttons&=3;
            } else buttons=GamepadButtons.Map(buttons,padProfile);
            GamepadButtons.Write(ref frame,buttons);
            NavigateDialogs(loaded && !panel && !menu,ref frame);
        }
    }
}
