using System;
using Nx.Input;
using UnityEngine;
using UnityStubs.Internal;
using Waylith.Windowing;

namespace Nx.Game
{
    public static partial class GameInput
    {
        const int keyboardLimit=256;
        static int pendingEditor;
        static bool xHeld=true,ignoreCapture;

        static partial void ShowKeyboard(string initial,bool multiline,ref string result);

        static partial void ResetKeyboard()
        {
            pendingEditor=0;
            xHeld=true;
            ignoreCapture=true;
        }

        // Run on the window thread between polls. Ignore automatic focus on
        // opening a dialog. X also reopens an editor after cancellation.
        static partial void EditText(IWindow window,in SceneSample frame,bool loaded,bool menu,ref bool shown)
        {
            ref readonly var sample=ref frame.Routed.Controls;
            bool x=(frame.Held&SceneButtons.X)!=0;
            bool requested=x && !xHeld && sample.Connected!=0;
            xHeld=x || sample.Connected==0;
            int id=loaded && TextFocus.CapturesText ? GUIUtility.keyboardControl : 0;
            // TextFieldImpl takes hotControl on a click even when the editor
            // had automatic focus. A focus change alone can also come from
            // opening a dialog, and must never pop the keyboard by itself.
            int captured=loaded ? GUIUtility.hotControl : 0;
            if (id!=pendingEditor || (captured!=0 && captured!=id)) pendingEditor=0;
            if (menu || sample.Cancel!=0 || sample.Context!=0 || right || pointer.Dragging ||
                sample.Contacts>1) { pendingEditor=0; ignoreCapture=true; return; }
            // Waylith exposes capture a poll after the button event. Do not
            // interpret a lingering drag or cancelled press as a fresh tap.
            if (ignoreCapture) {
                if (captured==0 && !left && sample.Contacts==0) ignoreCapture=false;
                return;
            }
            if (id!=0 && captured==id) pendingEditor=id;
            if (id==0 || (!requested && pendingEditor!=id) || captured!=0 || left || sample.Contacts!=0 ||
                sample.Select!=0 || !window.IsFocused) return;
            pendingEditor=0;
            if (GUIUtility.QueryStateObject(typeof(TextEditor),id) is not TextEditor editor ||
                editor.controlID!=id || editor.isPasswordField || editor.text==null ||
                editor.text.Length>keyboardLimit || editor.text.Contains('\0')) return;
            string original=editor.text;
            Suspend(window);
            shown=true;
            string result=null;
            ShowKeyboard(original,editor.multiline,ref result);
            // Always consume applet events, including cancellation and an exit
            // request made while the keyboard owned the foreground.
            if ((!desktop && !PollFocus(window)) || !window.IsFocused || result==null ||
                result.Length>keyboardLimit || result.Contains('\0') || result.Contains('\uFFFD') ||
                !TextFocus.CapturesText || GUIUtility.keyboardControl!=id ||
                !ReferenceEquals(GUIUtility.QueryStateObject(typeof(TextEditor),id),editor) ||
                editor.text!=original) return;
            if (!editor.multiline) result=result.Replace("\r","").Replace("\n","");
            if (original==result) return;
            // TextFieldImpl synchronizes the editor's selection before processing
            // events. Keep the game's normal validation and character limits.
            editor.SelectAll();
            var input=window.Platform.InputInjector;
            if (result.Length!=0) input.TypeText(result);
            else {
                input.KeyDown(PhysicalKey.Backspace);
                input.KeyUp(PhysicalKey.Backspace);
            }
        }
    }
}
