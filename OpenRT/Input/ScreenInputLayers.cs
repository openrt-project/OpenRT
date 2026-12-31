using System;
using System.Numerics;
using OpenRT.Gameplay.Mods;
using OpenRT.Storage;
using Veldrid;

namespace OpenRT.Input
{
    /// <summary>
    /// A layer for one of the screens that fill the window (<see cref="ScreenState"/>): open while that screen is current,
    /// and the lowest thing a key can reach. Ctrl+O opens the settings from all of them.
    /// </summary>
    public abstract class ScreenInputLayer : InputLayer
    {
        private readonly ScreenState screen;

        protected ScreenInputLayer(IGameInputHost host, ScreenState screen)
        {
            Host = host;
            this.screen = screen;
        }

        protected IGameInputHost Host { get; }

        public sealed override bool IsOpen => Host.CurrentScreen == screen;

        public sealed override bool HandleKeyDown(in TimestampedKeyEvent e)
        {
            if (InputShortcuts.IsSettingsToggle(e))
            {
                MenuClick.Ask();
                OpenSettings();
                return true;
            }
            return HandleScreenKeyDown(e);
        }

        /// <summary>What the settings shortcut opens: the full settings page, unless the screen keeps itself in view beside the panel.</summary>
        protected virtual void OpenSettings() => Host.OpenSettings();

        /// <summary>A key press other than the settings shortcut.</summary>
        protected abstract bool HandleScreenKeyDown(in TimestampedKeyEvent e);
    }

    /// <summary>
    /// Song select: Up and Down move over the focused menu rail or score rows, or else the chart selection (Down on the focused
    /// mode tabs opens the list of the modes without a tab), Left and Right move focused difficulty
    /// buttons or the Played | R7 score toggle, Enter plays the selection (or activates the focused control), F1 opens the
    /// mods, F3 changes the sort, F5 reloads the library, typing and Backspace edit the search, and Esc only clears the
    /// search. Tab and Shift+Tab move the focus across visible controls; Enter or Space activates a focused control, and
    /// Space is search text once the search holds any. Every point of the window reaches this layer: the wheel scrolls the
    /// local scores panel when over it and the chart list everywhere else, and a press on the list that moves far enough drags
    /// it instead of clicking.
    /// </summary>
    public sealed class SongSelectInputLayer : ScreenInputLayer
    {
        // Window in milliseconds within which pressing both '-' and '=' resets speed to 1.00x.
        private const double SpeedChordWindowMs = 50.0;
        private double lastSpeedMinusMs = double.NegativeInfinity;
        private double lastSpeedPlusMs = double.NegativeInfinity;

        public SongSelectInputLayer(IGameInputHost host)
            : base(host, ScreenState.SongSelect)
        {
        }

        public override bool Contains(Vector2 point) => true;

        /// <summary>Over the song select the settings shortcut opens the sidebar, which leaves the list in view.</summary>
        protected override void OpenSettings() => Host.OpenSettingsSidebar();

        protected override bool HandleScreenKeyDown(in TimestampedKeyEvent e)
        {
            if (InputShortcuts.IsProfileToggle(e))
            {
                MenuClick.Ask();
                if (!e.Repeat) Host.ToggleProfile();
                return true;
            }

            if (InputShortcuts.IsMusicToggle(e))
            {
                MenuClick.Ask();
                if (!e.Repeat) Host.OpenMusic();
                return true;
            }

            if (Host.IsSongSelectRulesetMenuOpen && Host.HandleSongSelectRulesetMenuKey(e.Key))
                return true;

            if (Host.HandleSongSelectModeMenuKey(e.Key))
            {
                // The space that picks a mode also arrives as text, which a search already begun would take.
                Host.DropTextOfKey(e);
                return true;
            }

            switch (FocusNavigator.Classify(e.Key, e.Modifiers))
            {
                case FocusCommand.NextStop:
                    Host.MoveSongSelectFocus(1);
                    return true;
                case FocusCommand.PreviousStop:
                    Host.MoveSongSelectFocus(-1);
                    return true;
                case FocusCommand.NextSection:
                    return MenuClick.AskIf(Host.CycleSongSelectKeymode(1));
                case FocusCommand.PreviousSection:
                    return MenuClick.AskIf(Host.CycleSongSelectKeymode(-1));
            }

            if (e.Key is Key.Left or Key.Right)
            {
                int direction = e.Key == Key.Left ? -1 : 1;
                bool fine = e.Modifiers.HasFlag(ModifierKeys.Alt) || e.Modifiers.HasFlag(ModifierKeys.Shift);
                int offsetDelta = direction * (fine ? ChartStateStore.FineStepMs : ChartStateStore.CoarseStepMs);
                if (Host.MoveSongSelectTopControl(direction, e.Modifiers) || Host.MoveSongSelectDifficulty(direction)
                    || Host.AdjustFocusedSongSelectOffset(offsetDelta) || Host.MoveSongSelectScoreMode(direction)) return true;
            }

            if (!Host.IsSongSelectRulesetMenuOpen && (e.Modifiers & (ModifierKeys.Alt | ModifierKeys.Gui)) == 0)
            {
                bool withCtrl = e.Modifiers.HasFlag(ModifierKeys.Control);
                if (withCtrl && e.Key is Key.Number0 or Key.Keypad0)
                {
                    ResetSpeedChord();
                    Host.DropTextOfKey(e);
                    if (!e.Repeat) Host.ResetSongSelectSpeed();
                    return true;
                }

                int speedDirection = e.Key == Key.Minus || e.Key == Key.KeypadMinus || e.Key == Key.KeypadSubtract ? -1
                    : e.Key == Key.Plus || e.Key == Key.KeypadPlus || e.Key == Key.KeypadAdd ? 1
                    : 0;
                if (speedDirection != 0 && (withCtrl || (!Host.IsSearchFocused && !Host.HasPendingSearchText(e.TimestampMs))))
                {
                    Host.DropTextOfKey(e);
                    if (CheckSpeedChordReset(speedDirection, e.TimestampMs, e.Repeat))
                    {
                        Host.ResetSongSelectSpeed();
                        return true;
                    }
                    int steps = e.Modifiers.HasFlag(ModifierKeys.Shift) ? PlaybackSpeed.ShiftStepCount : 1;
                    Host.StepSongSelectSpeed(speedDirection * steps);
                    return true;
                }
            }

            // The space the keyboard types next arrives as text and is dropped there, as a space opens no search.
            if (e.Key == Key.Space && !e.Repeat && !Host.HasSearchQuery && Host.ActivateSongSelectButton()) return true;

            switch (e.Key)
            {
                case Key.F1 when !e.Repeat:
                    // Mods cannot change during a play, so only song select opens the mod select.
                    MenuClick.Ask();
                    Host.OpenMods();
                    return true;
                case Key.F5:
                    Host.RefreshLibrary();
                    return true;
                case Key.F3:
                    MenuClick.Ask();
                    Host.CycleSort();
                    return true;
                case Key.BackSpace when Host.HasSearchQuery:
                    Host.EraseSearch(e.Modifiers.HasFlag(ModifierKeys.Control));
                    return true;
                case Key.Escape when Host.HasSearchQuery || Host.IsSearchFocused:
                    MenuClick.AskIf(Host.HasSearchQuery);
                    Host.ClearSearch();
                    return true;
                case Key.Up:
                    if (!Host.MoveSongSelectScore(-1)) Host.MoveSelection(-1, e.Repeat);
                    return true;
                case Key.Down:
                    if (!Host.MoveSongSelectScore(1)) Host.MoveSelection(1, e.Repeat);
                    return true;
                case Key.Enter or Key.KeypadEnter when !e.Repeat:
                    // A held Enter that left the results screen repeats into song select; only a fresh press starts a chart.
                    if (!Host.ActivateSongSelectButton()) Host.ConfirmSelection();
                    return true;
                default:
                    return false;
            }
        }

        public override bool HandleText(char character)
        {
            if (Host.IsSongSelectRulesetMenuOpen) return true;
            if (char.IsControl(character)) return false;
            // A search never starts with a space, and the space that pressed a button arrives here too.
            if (character == ' ' && !Host.HasSearchQuery) return true;
            // Layouts that place '-' or '=' on other physical keys still step speed while the search box is not focused.
            if (!Host.IsSearchFocused)
            {
                int layoutSteps = character switch
                {
                    '-' => -1,
                    '_' => -PlaybackSpeed.ShiftStepCount,
                    // '+' is unshifted on several non-US layouts, so HandleText treats it as a single step.
                    '=' or '+' => 1,
                    _ => 0
                };
                if (layoutSteps != 0)
                {
                    Host.StepSongSelectSpeed(layoutSteps);
                    return true;
                }
            }
            Host.TypeSearch(character);
            return true;
        }

        private bool CheckSpeedChordReset(int direction, double timestampMs, bool repeat)
        {
            if (repeat) return false;
            double other = direction < 0 ? lastSpeedPlusMs : lastSpeedMinusMs;
            if (direction < 0) lastSpeedMinusMs = timestampMs;
            else lastSpeedPlusMs = timestampMs;
            if (Math.Abs(timestampMs - other) <= SpeedChordWindowMs)
            {
                ResetSpeedChord();
                return true;
            }
            return false;
        }

        private void ResetSpeedChord()
        {
            lastSpeedMinusMs = double.NegativeInfinity;
            lastSpeedPlusMs = double.NegativeInfinity;
        }

        public override bool HandlePointerDown(Vector2 point, double timestampMs) =>
            HandlePointerDown(point, timestampMs, ModifierKeys.None);

        public override bool HandlePointerDown(Vector2 point, double timestampMs, ModifierKeys modifiers)
        {
            Host.PressSongSelect(point, timestampMs, modifiers);
            return true;
        }

        public override bool HandlePointerMove(Vector2 point, double timestampMs)
        {
            Host.MoveSongSelectPointer(point, timestampMs);
            return false;
        }

        public override void HandlePointerUp(Vector2 point, double timestampMs) => Host.ReleaseSongSelect(point, timestampMs);

        public override bool HandleWheel(float notches, Vector2 point) =>
            HandleWheel(notches, point, ModifierKeys.None);

        public override bool HandleWheel(float notches, Vector2 point, ModifierKeys modifiers)
        {
            if (Host.IsSongSelectHeaderPopupOpen)
            {
                if (Host.IsSongSelectRulesetMenuOpen) Host.CloseSongSelectRulesetMenu();
                return true;
            }
            if (Host.TryStepSongSelectSpeedWheel(notches, point, modifiers)) return true;
            if (!Host.TryScrollSongSelectOffset(notches, point) && !Host.TryScrollSongSelectScores(notches, point))
                Host.ScrollSongList(notches);
            return true;
        }
    }

    /// <summary>
    /// The results screen: Enter or Space activates the focused button or mode segment (Done, the one to begin with, returns to
    /// song select), Tab and Shift+Tab move the focus across controls, Left and Right switch Played | R7 when available, R or
    /// Tilde (the usual quick-retry key) plays the chart again, and Esc returns. A repeat of a key held from gameplay is not a
    /// fresh press, so none acts on repeats, Esc included.
    /// </summary>
    public sealed class ResultsInputLayer : ScreenInputLayer
    {
        public ResultsInputLayer(IGameInputHost host)
            : base(host, ScreenState.Results)
        {
        }

        public override bool IsClosable => true;

        public override void Close() => Host.ReturnToSongSelect();

        protected override bool HandleScreenKeyDown(in TimestampedKeyEvent e)
        {
            // An Esc held from the play repeats into the results; only a fresh press leaves them.
            if (e.Repeat) return e.Key == Key.Escape;
            switch (FocusNavigator.Classify(e.Key, e.Modifiers))
            {
                case FocusCommand.NextStop:
                    Host.MoveResultsFocus(1);
                    return true;
                case FocusCommand.PreviousStop:
                    Host.MoveResultsFocus(-1);
                    return true;
                case FocusCommand.NextSection:
                    return MenuClick.AskIf(Host.CycleResultsRuleset(1));
                case FocusCommand.PreviousSection:
                    return MenuClick.AskIf(Host.CycleResultsRuleset(-1));
                case FocusCommand.Activate:
                    Host.ActivateResultsFocus();
                    return true;
            }
            if (e.Key is Key.Left or Key.Right && Host.MoveResultsScoreMode(e.Key == Key.Left ? -1 : 1))
                return true;
            if (e.Key is Key.R or Key.Tilde)
            {
                Host.RetryPlay();
                return true;
            }
            return false;
        }

        public override bool HandlePointerDown(Vector2 point, double timestampMs)
        {
            Host.ClickResults(point);
            return true;
        }

        public override bool HandlePointerMove(Vector2 point, double timestampMs)
        {
            Host.MoveResultsPointer(point);
            return false;
        }
    }

    /// <summary>
    /// A play: keys go to the playfield with their judged times, except Space while the intro skip is on offer, the free typing
    /// key when it can open or close the box, and Esc and the ` key, which only act when held (Esc pauses, ` retries) and are
    /// never typed or played. Under autoplay the playfield takes no keys. Releases go to the playfield even when an overlay opened after the press. A key's auto-repeat
    /// is not a press: a key held since before a pause or a retry cannot hit a note.
    /// </summary>
    public sealed class GameplayInputLayer : ScreenInputLayer
    {
        public GameplayInputLayer(IGameInputHost host)
            : base(host, ScreenState.Gameplay)
        {
        }

        /// <summary>Over a play the settings shortcut opens the panel, which leaves the playfield in view.</summary>
        protected override void OpenSettings() => Host.OpenSettingsSidebar();

        /// <summary>What holding <paramref name="key"/> asks for during a play, or null for a key that plays.</summary>
        public static HoldAction? HoldActionOf(Key key) => key switch
        {
            Key.Escape => HoldAction.Pause,
            Key.Tilde => HoldAction.Retry,
            _ => null
        };

        /// <summary>
        /// Gameplay scroll-speed (Mania) or approach-time (RhythmTyper) step direction: <c>F3</c> slows down (<c>-1</c>)
        /// and <c>F4</c> speeds up (<c>+1</c>); returns null for other keys or when Ctrl, Alt, or Gui is held so OS shortcuts
        /// such as <c>Alt+F4</c> are never intercepted.
        /// </summary>
        public static int? ScrollSpeedDirectionOf(in TimestampedKeyEvent e)
        {
            if ((e.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Gui)) != 0) return null;
            return e.Key switch
            {
                Key.F3 => -1,
                Key.F4 => 1,
                _ => null
            };
        }

        /// <summary>
        /// Local beatmap offset delta for <c>-</c>/<c>=</c> (and keypad <c>-</c>/<c>+</c>): <c>±5 ms</c> by default,
        /// <c>±1 ms</c> when Alt is held, or null for other keys or when Ctrl is held.
        /// </summary>
        public static int? OffsetDeltaOf(in TimestampedKeyEvent e)
        {
            if (e.Modifiers.HasFlag(ModifierKeys.Control)) return null;
            int step = e.Modifiers.HasFlag(ModifierKeys.Alt) ? ChartStateStore.FineStepMs : ChartStateStore.CoarseStepMs;
            return e.Key switch
            {
                Key.Minus or Key.KeypadMinus => -step,
                Key.Plus or Key.KeypadPlus => step,
                _ => null
            };
        }

        /// <summary>
        /// Local beatmap offset reset during gameplay: <c>Alt+0</c> or <c>Ctrl+0</c> (including keypad 0).
        /// Plain <c>0</c> is left untouched so custom lane bindings and typed text are never intercepted.
        /// </summary>
        public static bool IsOffsetReset(in TimestampedKeyEvent e)
        {
            if (e.Key is not (Key.Number0 or Key.Keypad0)) return false;
            if (e.Modifiers.HasFlag(ModifierKeys.Gui)) return false;
            return e.Modifiers.HasFlag(ModifierKeys.Alt) || e.Modifiers.HasFlag(ModifierKeys.Control);
        }

        protected override bool HandleScreenKeyDown(in TimestampedKeyEvent e)
        {
            if (HoldActionOf(e.Key) is { } action)
            {
                Host.HoldKeyDown(action, e.Repeat, e.TimestampMs);
                return true;
            }
            // The open free typing box takes every character, Space included, so Space does not skip the intro then.
            if (e.Key == Key.Space && !Host.IsFreeTypingOpen && Host.TrySkipIntro()) return true;
            // Alt is held to turn the volume during a play; it is not a typing key, so it plays no keystroke sound.
            if (e.Key is Key.AltLeft or Key.AltRight) return true;
            // Scroll speed (Mania) / approach time (RhythmTyper): allowed during live play, replays, and autoplay.
            if (!Host.IsFreeTypingOpen
                && Host.FreeTypingKey != e.Key
                && ScrollSpeedDirectionOf(e) is int speedDirection
                && Host.TryAdjustGameplayScrollSpeed(speedDirection, e.Modifiers.HasFlag(ModifierKeys.Shift)))
            {
                Host.DropTextOfKey(e);
                return true;
            }
            // Pre-first-note local beatmap offset adjustment; returns false once notes begin or in replays so keys pass through.
            if (!Host.IsFreeTypingOpen && OffsetDeltaOf(e) is int offsetDelta && Host.TryAdjustGameplayBeatmapOffset(offsetDelta, e.Key))
            {
                Host.DropTextOfKey(e);
                return true;
            }
            // Pre-first-note local beatmap offset reset (Alt+0 / Ctrl+0).
            if (!Host.IsFreeTypingOpen && !e.Repeat && IsOffsetReset(e) && Host.TryResetGameplayBeatmapOffset())
            {
                Host.DropTextOfKey(e);
                return true;
            }
            // A press of the free typing key that cannot toggle the box (a section is open or just ended, or autoplay) is an ordinary key, and
            // the key's auto-repeats never toggle: a held key would flicker the box.
            if (!e.Repeat && Host.FreeTypingKey == e.Key && Host.ToggleFreeTyping(e)) return true;
            if (!Host.IsAutoplay && !e.Repeat) Host.PlayfieldKeyDown(e);
            return true;
        }

        /// <summary>
        /// Typed characters go to the open typing section or the open free typing box (nothing else in a play types), except
        /// under autoplay, which types its sections itself. The layer takes every character, so none falls through to a layer under the play. The two
        /// characters of the retry key (` and, with Shift, ~) are dropped: that key starts the retry hold and is not text.
        /// </summary>
        public override bool HandleText(char character)
        {
            if (character is '`' or '~') return true;
            if (!Host.IsAutoplay) Host.PlayfieldText(character);
            return true;
        }

        public override bool HandleKeyUp(in TimestampedKeyEvent e)
        {
            if (HoldActionOf(e.Key) is { } action)
            {
                Host.HoldKeyUp(action, e.TimestampMs);
                return true;
            }
            if (Host.IsAutoplay) return false;
            Host.PlayfieldKeyUp(e);
            return true;
        }

        public override bool HandlePointerDown(Vector2 point, double timestampMs)
        {
            if (!Host.IsOverSkipButton(point)) return false;
            Host.TrySkipIntro();
            return true;
        }
    }
}
