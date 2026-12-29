using System.Numerics;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Input
{
    /// <summary>
    /// The pause menu over a play. While the play is paused it takes every key, character and pointer event, so none reaches
    /// the play under it; it must be answered, so a press outside the card does nothing. Up, Down and Tab move the focus
    /// (wrapping), Enter or Space press the focused button, Esc resumes, and Ctrl+O opens the settings panel over it. Auto-repeats
    /// are swallowed: the Esc that opened the menu is usually still down and must not close it again. A menu for lost music
    /// (<see cref="PauseMenu.MusicLost"/>) has nothing to resume: Esc leaves. In a menu that opened by itself, Esc and Enter
    /// answer only after <see cref="PauseMenu.KeyDelayMs"/>.
    /// </summary>
    public sealed class PauseInputLayer : InputLayer
    {
        private readonly IGameInputHost host;

        public PauseInputLayer(IGameInputHost host)
        {
            this.host = host;
        }

        public override bool IsOpen => host.CurrentScreen == ScreenState.Gameplay && host.IsPaused;

        public override bool IsModal => true;

        public override bool HandleKeyDown(in TimestampedKeyEvent e)
        {
            if (e.Repeat) return true;
            if (InputShortcuts.IsSettingsToggle(e))
            {
                host.OpenSettingsSidebar();
                return true;
            }
            // The menu has no undo of its own, so the key is left for a message that offers one.
            if (e.Key == Key.Z && e.Modifiers.HasFlag(ModifierKeys.Control)) return false;

            var menu = host.PauseMenu;
            if (e.Key == Key.Escape)
            {
                if (!menu.AnswersKeysAt(e.TimestampMs)) return true;
                if (menu.MusicLost) host.ReturnToSongSelect();
                else host.ResumePlay();
                return true;
            }
            if (e.Key == Key.Up)
            {
                menu.MoveFocus(-1);
                return true;
            }
            if (e.Key == Key.Down)
            {
                menu.MoveFocus(1);
                return true;
            }
            switch (FocusNavigator.Classify(e.Key, e.Modifiers))
            {
                case FocusCommand.NextStop:
                    menu.MoveFocus(1);
                    break;
                case FocusCommand.PreviousStop:
                    menu.MoveFocus(-1);
                    break;
                case FocusCommand.Activate:
                    if (menu.AnswersKeysAt(e.TimestampMs)) Activate(menu.FocusedAction);
                    break;
            }
            return true;
        }

        public override bool HandlePointerDown(Vector2 point, double timestampMs)
        {
            var menu = host.PauseMenu;
            if (PauseMenu.ActionAt(host.ToCanvas(point, PauseMenu.CanvasWidth, PauseMenu.CanvasHeight)) is { } action)
            {
                menu.SetFocus(action);
                Activate(action);
            }
            return true;
        }

        public override bool HandlePointerMove(Vector2 point, double timestampMs)
        {
            host.PauseMenu.PointerMoved(host.ToCanvas(point, PauseMenu.CanvasWidth, PauseMenu.CanvasHeight));
            return true;
        }

        private void Activate(PauseAction action)
        {
            switch (action)
            {
                case PauseAction.Resume:
                    host.ResumePlay();
                    break;
                case PauseAction.Retry:
                    host.RetryPlay();
                    break;
                default:
                    host.ReturnToSongSelect();
                    break;
            }
        }
    }
}
