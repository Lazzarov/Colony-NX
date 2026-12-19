using Nx.Input;
using UnityEngine;
using Verse;

namespace Nx.Game
{
    public static partial class GameInput
    {
        static readonly string[] buttonLabels=(string[])GamepadWindow.Names.Clone();
        static string draftLabel="L+X";

        // The inverse of the live mapping. Recompute only when a profile is
        // applied, never during a repaint or while the user previews changes.
        static void RefreshButtonLabels(ControlProfile profile)
        {
            for (int i=0;i<buttonLabels.Length;i++)
                buttonLabels[profile.ActionFor(i)]=GamepadWindow.Names[i];
            draftLabel=buttonLabels[4]+"+"+buttonLabels[2];
        }

        // Only the five visual call sites in the build tools use these.
        // An unavailable keyboard shortcut should not look like a pad button.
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
