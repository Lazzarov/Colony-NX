using Nx.Input;
using UnityEngine;
using Verse;

namespace Nx.Game
{
    public static partial class GameInput
    {
        static readonly string[] buttonLabels=(string[])GamepadWindow.Names.Clone();
        static string draftLabel="L+X";
        static ShortcutHints hints;
        static WindowStack hintStack;

        static void SetShortcutHints(bool visible)
        {
            var stack=visible ? Find.WindowStack : null;
            if (stack==hintStack) return;
            if (hintStack!=null) hintStack.TryRemove(hints,false);
            hintStack=stack;
            hints=visible ? new ShortcutHints() : null;
            if (visible) stack.Add(hints);
        }

        sealed class ShortcutHints : Window
        {
            readonly string[] shortcuts;
            readonly string[] actions;

            internal ShortcutHints()
            {
                layer=WindowLayer.GameUI;
                drawShadow=doWindowBackground=focusWhenOpened=preventCameraMotion=false;
                closeOnAccept=closeOnCancel=false;
                soundAppear=soundClose=null;
                string Key(int index) => buttonLabels[4]+" + "+buttonLabels[index];
                shortcuts=new[]{Key(10),Key(12),Key(9)+" / "+buttonLabels[11],Key(0),Key(3),Key(2)};
                actions=LanguageDatabase.activeLanguage?.folderName?.StartsWith("Russian",System.StringComparison.OrdinalIgnoreCase)==true
                    ? new[]{"Колония","Пауза","Скорость − / +","Добавить к выбору","Очередь приказов","Боевой режим"}
                    : new[]{"Colony","Pause","Slower / faster","Add to selection","Queue an order","Draft / undraft"};
            }

            protected override void SetInitialSizeAndPosition() => windowRect=default;
            public override void WindowOnGUI()
            {
                if (Event.current?.type!=EventType.Repaint || Find.UIRoot.screenshotMode.Active) return;
                DoWindowContents(new Rect((UI.screenWidth-508)/2,88,508,94));
            }

            public override void DoWindowContents(Rect box)
            {
                var font=Text.Font;
                var anchor=Text.Anchor;
                var color=GUI.color;
                try {
                    GUI.color=Color.white;
                    Widgets.DrawBoxSolid(box,new Color(.06f,.08f,.1f,.94f));
                    Text.Font=GameFont.Small;
                    Text.Anchor=TextAnchor.MiddleLeft;
                    for (int i=0;i<actions.Length;i++) {
                        float x=box.x+12+i/3*250,y=box.y+5+i%3*28;
                        GUI.color=new Color(1f,.84f,.57f);
                        Widgets.Label(new Rect(x,y,90,28),shortcuts[i]);
                        GUI.color=Color.white;
                        Widgets.Label(new Rect(x+92,y,146,28),actions[i]);
                    }
                } finally {
                    Text.Font=font;
                    Text.Anchor=anchor;
                    GUI.color=color;
                }
            }
        }

        static void RefreshButtonLabels(ControlProfile profile)
        {
            for (int i=0;i<buttonLabels.Length;i++)
                buttonLabels[profile.ActionFor(i)]=GamepadWindow.Names[i];
            draftLabel=buttonLabels[4]+"+"+buttonLabels[2];
        }

        public static string CommandKey(KeyCode key) => key switch {
            KeyCode.R when CanDraft() => draftLabel,
            KeyCode.Q => buttonLabels[9],
            KeyCode.E => buttonLabels[11],
            KeyCode.Home => buttonLabels[10],
            KeyCode.End => buttonLabels[12],
            KeyCode.Comma => buttonLabels[4],
            KeyCode.Period => buttonLabels[5],
            KeyCode.Space => buttonLabels[8],
            KeyCode.Tab => buttonLabels[2],
            _ => string.Empty
        };

        public static string DesignatorKey(object binding) =>
            binding is KeyBindingDef def ? CommandKey(def.MainKey) : string.Empty;
    }
}
