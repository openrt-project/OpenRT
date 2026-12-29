using System;
using System.Numerics;
using OpenRT.Storage;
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
            if (InputShortcuts.IsSettingsToggle(e))
            {
                if (!e.Repeat)
                {
                    MenuClick.Ask();
                    host.OpenSettingsSidebar();
                }
                return true;
            }
            // The menu has no undo of its own, so the key is left for a message that offers one.
            if (e.Key == Key.Z && e.Modifiers.HasFlag(ModifierKeys.Control)) return false;

            var menu = host.PauseMenu;
            if (menu.ShowLocalOffset && menu.AnswersKeysAt(e.TimestampMs))
            {
                if (GameplayInputLayer.OffsetDeltaOf(e) is int offsetDelta)
                {
                    host.AdjustPauseBeatmapOffset(offsetDelta);
                    return true;
                }
                if (!e.Repeat && e.Key is Key.Number0 or Key.Keypad0
                    && (e.Modifiers == ModifierKeys.None || e.Modifiers == ModifierKeys.Control))
                {
                    host.ResetPauseBeatmapOffset();
                    return true;
                }
            }

            if (e.Repeat) return true;
            if (e.Key == Key.Escape)
            {
                if (!menu.AnswersKeysAt(e.TimestampMs)) return true;
                Activate(menu.MusicLost ? PauseAction.BackToSongSelect : PauseAction.Resume);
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
            var canvas = host.ToCanvas(point, PauseMenu.CanvasWidth, PauseMenu.CanvasHeight);
            if (menu.OffsetControlAt(canvas) is { } offsetControl)
            {
                bool fine = host.CurrentModifiers.HasFlag(ModifierKeys.Alt) || host.CurrentModifiers.HasFlag(ModifierKeys.Shift);
                int step = fine ? ChartStateStore.FineStepMs : ChartStateStore.CoarseStepMs;
                switch (offsetControl)
                {
                    case PauseOffsetControl.Decrease:
                        host.AdjustPauseBeatmapOffset(-step);
                        break;
                    case PauseOffsetControl.Increase:
                        host.AdjustPauseBeatmapOffset(step);
                        break;
                    case PauseOffsetControl.Reset:
                        host.ResetPauseBeatmapOffset();
                        break;
                }
                return true;
            }
            if (PauseMenu.ActionAt(canvas) is { } action)
            {
                menu.SetFocus(action);
                Activate(action);
            }
            return true;
        }

        public override bool HandleWheel(float notches, Vector2 point)
        {
            var menu = host.PauseMenu;
            if (!float.IsFinite(notches) || notches == 0f || !menu.ShowLocalOffset) return true;
            var canvas = host.ToCanvas(point, PauseMenu.CanvasWidth, PauseMenu.CanvasHeight);
            if (!menu.IsOverOffsetRow(canvas)) return true;
            bool fine = host.CurrentModifiers.HasFlag(ModifierKeys.Alt) || host.CurrentModifiers.HasFlag(ModifierKeys.Shift);
            int step = fine ? ChartStateStore.FineStepMs : ChartStateStore.CoarseStepMs;
            int count = Math.Max(1, (int)MathF.Round(MathF.Min(MathF.Abs(notches), 1000f)));
            host.AdjustPauseBeatmapOffset((notches > 0f ? 1 : -1) * step * count);
            return true;
        }

        public override bool HandlePointerMove(Vector2 point, double timestampMs)
        {
            host.PauseMenu.PointerMoved(host.ToCanvas(point, PauseMenu.CanvasWidth, PauseMenu.CanvasHeight));
            return true;
        }

        private void Activate(PauseAction action)
        {
            // Without its music the play has nothing to resume, and the button is dead.
            MenuClick.AskIf(action != PauseAction.Resume || !host.PauseMenu.MusicLost);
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
