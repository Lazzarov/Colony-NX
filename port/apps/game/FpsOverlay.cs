using System;
using System.IO;
using UnityEngine;
using Verse;

namespace Nx.Game
{
    // The counter is deliberately a paint-only window. It never owns focus,
    // pauses the game, or adds an input target over the map.
    static class FpsOverlay
    {
        static string settingsPath;
        static bool initialized;
        static volatile bool enabled;
        static CounterWindow window;

        internal static bool Enabled => enabled;

        internal static void Load(string configFolder)
        {
            settingsPath=string.IsNullOrEmpty(configFolder) ? null :
                Path.Combine(configFolder,"nx-display-fps.cfg");
            enabled=false;
            initialized=true;
            try {
                enabled=settingsPath!=null && File.Exists(settingsPath) &&
                    File.ReadAllText(settingsPath).Trim()=="1";
            } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            SyncWindow();
        }

        internal static bool Save(bool value)
        {
            if (!initialized || string.IsNullOrEmpty(settingsPath)) return false;
            try {
                string folder=Path.GetDirectoryName(settingsPath);
                if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
                using (var file=new FileStream(settingsPath,FileMode.Create,FileAccess.Write,FileShare.Read)) {
                    file.WriteByte(value ? (byte)'1' : (byte)'0');
                    file.WriteByte((byte)'\n');
                    file.Flush(true);
                }
                enabled=value;
                SyncWindow();
                return true;
            } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException ||
                                        e is NotSupportedException) { return false; }
        }

        // Entering a colony and returning to the main menu replace the window
        // stack. Attach the counter to the active one after either transition.
        internal static void SyncWindow()
        {
            if (!enabled && window==null) return;
            var stack=Find.WindowStack;
            if (stack==null) return;
            if (!enabled) {
                if (window!=null) stack.TryRemove(window,false);
                window=null;
            } else if (window==null || !stack.IsOpen(window)) {
                window=new CounterWindow();
                stack.Add(window);
            }
        }

        sealed class CounterWindow : Window
        {
            int lastTenths;
            string label;

            internal CounterWindow()
            {
                layer=WindowLayer.GameUI;
                drawShadow=doWindowBackground=focusWhenOpened=preventCameraMotion=false;
                absorbInputAroundWindow=false;
                closeOnAccept=closeOnCancel=false;
                soundAppear=soundClose=null;
            }

            protected override void SetInitialSizeAndPosition() => windowRect=default;

            public override void DoWindowContents(Rect box) { }

            public override void WindowOnGUI()
            {
                if (!FpsOverlay.enabled || Event.current?.type!=EventType.Repaint ||
                    Find.UIRoot.screenshotMode.Active || LongEventHandler.AnyEventNowOrWaiting) return;
                int tenths=GamePresentation.HudFpsTenths;
                if (tenths<=0) return;
                if (tenths!=lastTenths) {
                    label=$"{tenths/10f:0.0} FPS";
                    lastTenths=tenths;
                }
                var oldFont=Text.Font;
                var oldAnchor=Text.Anchor;
                var oldColor=GUI.color;
                try {
                    // Keep the version stamp and the landing site's terrain
                    // panel readable, including at the largest UI scale.
                    bool world=RimWorld.Planet.WorldRendererUtility.WorldSelected;
                    // The resource list occupies x=2..126. The portrait bar
                    // reserves 260 logical pixels on either side at all scales.
                    var box=world ? new Rect((UI.screenWidth-94)/2,36,94,28) :
                        Current.ProgramState==ProgramState.Entry ? new Rect(8,52,94,28) :
                        new Rect(144,8,94,28);
                    Widgets.DrawBoxSolid(box,new Color(.05f,.07f,.09f,.82f));
                    Text.Font=GameFont.Small;
                    Text.Anchor=TextAnchor.MiddleCenter;
                    GUI.color=new Color(1f,.84f,.57f);
                    Widgets.Label(box,label);
                } finally {
                    GUI.color=oldColor;
                    Text.Anchor=oldAnchor;
                    Text.Font=oldFont;
                }
            }
        }
    }
}
