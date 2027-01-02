using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenRT.Beatmaps;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Typing;
using OpenRT.Input;
using OpenRT.Localization;
using OpenRT.Skinning;
using OpenRT.UI.Kit;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT
{
    public partial class Game
    {
        private void AddCoreGameplayShots(VisualSnapshotContext ctx)
        {
            var gallery = ctx.Gallery;

            // Square keys, whose borders and approach indicators need an outline-capable shape: autoplay on a chart whose
            // first note comes soon after the start.
            ctx.Step(0, () => skinManager.ShapeType.Value = "square");
            var (playSet, playDiff) = FirstChart(d => VisualSnapshotFixtures.FirstNoteMs(d) is >= 1200 and <= 3000);
            ctx.PlayChart = (playSet, playDiff);
            if (playSet != null && playDiff != null)
            {
                ctx.Shot("gameplay-square-keys", ctx.LeadInMs + VisualSnapshotFixtures.FirstNoteMs(playDiff) + 400, () =>
                {
                    CloseSettings();
                    if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                    StartGameplay(playSet, playDiff);
                });
                // Autoplay keeps hitting notes (hitsounds, judgements, screenshots) for a while: a soak for native crashes.
                ctx.Shot("gameplay-autoplay-soak", 12000, () => { });
            }
            // The later shots show the skin's own shape, also when a filter skipped the steps above.
            ctx.Step(0, () =>
            {
                skinManager.ShapeType.Value = ctx.SavedShape;
                CloseSettings();
            });

            // Where hit judgments show, 400 ms after the first note: at the top of the playfield (the default) and on each note.
            // Autoplay hits are marvelous, which are hidden unless Show marvelous is on. The last shot has a larger judgment
            // moved up and right, with the keyboard itself moved sideways: the judgment follows it.
            var savedJudgmentPosition = skinManager.JudgmentPosition.Value;
            float savedJudgmentSize = skinManager.JudgmentSize.Value, savedJudgmentOffsetX = skinManager.JudgmentOffsetX.Value, savedJudgmentOffsetY = skinManager.JudgmentOffsetY.Value;
            float savedKeyboardOffsetX = skinManager.OffsetX.Value;
            var (judgmentSet, judgmentDiff) = FirstChart(d => VisualSnapshotFixtures.FirstNoteMs(d) <= 8000);
            ctx.JudgmentChart = (judgmentSet, judgmentDiff);
            if (judgmentSet != null && judgmentDiff != null)
            {
                var judgmentShots = new[]
                {
                    ("judgment-top", JudgmentPosition.TopOfPlayfield, false),
                    ("judgment-on-notes", JudgmentPosition.OnEachNote, false),
                    ("judgment-moved", JudgmentPosition.TopOfPlayfield, true)
                };
                foreach (var (label, position, moved) in judgmentShots)
                {
                    ctx.Shot($"gameplay-{label}", ctx.LeadInMs + VisualSnapshotFixtures.FirstNoteMs(judgmentDiff) + 400, () =>
                    {
                        CloseSettings();
                        skinManager.JudgmentPosition.Value = position;
                        skinManager.ShowMarvelousJudgments.Value = true;
                        skinManager.JudgmentSize.Value = moved ? 150f : savedJudgmentSize;
                        skinManager.JudgmentOffsetX.Value = moved ? 120f : savedJudgmentOffsetX;
                        skinManager.JudgmentOffsetY.Value = moved ? -40f : savedJudgmentOffsetY;
                        skinManager.OffsetX.Value = moved ? -150f : savedKeyboardOffsetX;
                        if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                        StartGameplay(judgmentSet, judgmentDiff);
                    });
                }
            }
            ctx.Step(0, () =>
            {
                skinManager.JudgmentPosition.Value = savedJudgmentPosition;
                skinManager.ShowMarvelousJudgments.Value = ctx.SavedShowMarvelous;
                skinManager.JudgmentSize.Value = savedJudgmentSize;
                skinManager.JudgmentOffsetX.Value = savedJudgmentOffsetX;
                skinManager.JudgmentOffsetY.Value = savedJudgmentOffsetY;
                skinManager.OffsetX.Value = savedKeyboardOffsetX;
            });

            // Approach directions, captured about 600 ms before a long hold (the shot waits 400 ms after the seek): reverse
            // (indicators grow out of the keys), mixed (holds go the other way from taps) and combined (both directions at
            // once); then reverse again while the hold's release ring grows.
            bool savedReverse = skinManager.ReverseApproachCircles.Value, savedMixed = skinManager.MixedApproach.Value, savedCombined = skinManager.CombinedApproach.Value;
            var (holdSet, holdDiff) = FirstChart(d => d.Notes.Any(VisualSnapshotFixtures.IsLongHold));
            if (holdSet != null && holdDiff != null)
            {
                var hold = holdDiff.Notes.First(VisualSnapshotFixtures.IsLongHold);
                var frames = new[]
                {
                    ("reverse-approach", true, false, false, hold.StartTime.TotalMilliseconds - 1000),
                    ("mixed-approach", true, true, false, hold.StartTime.TotalMilliseconds - 1000),
                    ("combined-approach", false, false, true, hold.StartTime.TotalMilliseconds - 1000),
                    ("reverse-release", true, false, false, hold.EffectiveEndTime.TotalMilliseconds - 900),
                };
                foreach (var (label, reverse, mixed, combined, at) in frames)
                {
                    ctx.Shot($"gameplay-{label}", 400, () =>
                    {
                        CloseSettings();
                        skinManager.ReverseApproachCircles.Value = reverse;
                        skinManager.MixedApproach.Value = mixed;
                        skinManager.CombinedApproach.Value = combined;
                        if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                        StartGameplay(holdSet, holdDiff);
                        leadIn?.StartAt(at);
                    });
                }
            }
            ctx.Step(0, () =>
            {
                skinManager.ReverseApproachCircles.Value = savedReverse;
                skinManager.MixedApproach.Value = savedMixed;
                skinManager.CombinedApproach.Value = savedCombined;
            });

            // Key looks: the game's custom-skin colours and an .rts skin's per-key colours, with unpressed keys at 40% and F and
            // J held down to show the pressed look, as a long hold's rings reach their keys.
            var keyLookSkin = skinManager.CurrentSkin.Value;
            float keyLookOpacity = skinManager.NoteOpacity.Value;
            if (holdSet != null && holdDiff != null)
            {
                double keyLookAt = holdDiff.Notes.First(VisualSnapshotFixtures.IsLongHold).StartTime.TotalMilliseconds - 240;
                foreach (var (label, sample) in new[] { ("key-look-custom", KeyLookSamples.CustomColours()), ("key-look-per-key", KeyLookSamples.PerKeyColours()) })
                {
                    ctx.Shot($"gameplay-{label}", 400, () =>
                    {
                        CloseSettings();
                        skinManager.CurrentSkin.Value = sample;
                        skinManager.NoteOpacity.Value = 40f;
                        if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                        StartGameplay(holdSet, holdDiff);
                        leadIn?.StartAt(keyLookAt);
                        playfield.Keyboard.PressKey("F");
                        playfield.Keyboard.PressKey("J");
                    });
                }
            }
            ctx.Step(0, () =>
            {
                playfield.Keyboard.ReleaseKey("F");
                playfield.Keyboard.ReleaseKey("J");
                skinManager.CurrentSkin.Value = keyLookSkin;
                skinManager.NoteOpacity.Value = keyLookOpacity;
            });

            // The densest chart on autoplay, as far into the chart as the timed run (--perf-runs, see AdvanceDenseRun) ends its window;
            // the chart still plays there (DenseRunMinSpanMs). The shot measures nothing.
            const string denseRunShot = "gameplay-dense";
            bool denseRunWanted = ctx.Filter == null || denseRunShot.Contains(ctx.Filter, StringComparison.OrdinalIgnoreCase);
            ctx.Shot(denseRunShot, 900, () =>
            {
                if (!denseRunWanted || VisualSnapshotFixtures.FindDenseChart(loadedBeatmaps, DenseRunMinSpanMs) is not { } dense) return;
                CloseSettings();
                if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                StartGameplay(dense.Set, dense.Difficulty);
                leadIn?.StartAt(dense.FirstNoteMs + DenseRunWindowMs);
            });
            ctx.Step(0, () =>
            {
                if (currentScreen is ScreenState.Gameplay or ScreenState.Results) ReturnToSongSelect();
                if (modManager.IsModActive("autoplay") != ctx.AutoplayWasOn) modManager.ToggleMod("autoplay");
            });

            // The skip-intro button a second into a long intro, the screen just after Space, and a break notice.
            var (introSet, introDiff) = FirstChart(d => GameplayTimeline.SkipTarget(d.Notes, d.TypingSections) >= TimeSpan.FromMilliseconds(2000));
            if (introSet != null && introDiff != null)
            {
                ctx.Shot("gameplay-skip-intro", ctx.LeadInMs + 1000, () =>
                {
                    if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                    StartGameplay(introSet, introDiff);
                });
                ctx.Shot("gameplay-after-skip", 1500, () => TrySkipIntro());
            }
            var (breakSet, breakDiff) = FirstChart(d => VisualSnapshotFixtures.FindLongBreak(d) != null);
            ctx.BreakChart = (breakSet, breakDiff);
            if (breakSet != null && breakDiff != null && VisualSnapshotFixtures.FindLongBreak(breakDiff) is { } longBreak)
            {
                ctx.Shot("gameplay-break", 900, () =>
                {
                    if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                    StartGameplay(breakSet, breakDiff);
                    leadIn?.StartAt(longBreak.Start.TotalMilliseconds + 200);
                });
            }
            // The end of a play: autoplay through the last two seconds, then the results after the delay and the fade.
            var (endSet, endDiff) = FirstChart(d => GameplayTimeline.EndOf(d.Notes, d.TypingSections) >= TimeSpan.FromSeconds(10));
            ctx.EndChart = (endSet, endDiff);
            if (endSet != null && endDiff != null && GameplayTimeline.EndOf(endDiff.Notes, endDiff.TypingSections) is TimeSpan endTime)
            {
                ctx.Shot("gameplay-results", 2000 + 200 + ResultsDelayMs + ResultsFadeOutMs + ResultsFadeInMs + 800, () =>
                {
                    // Filtered runs skip the earlier steps' waits, so a panel they opened may still be open.
                    CloseSettings();
                    modSelect.Close();
                    // The gallery steps leave the last test skin selected; players see the shipped one.
                    gallery.SkinName = UiSkinLoader.DefaultName;
                    gallery.Mode = ThemeMode.Light;
                    if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                    StartGameplay(endSet, endDiff);
                    leadIn?.StartAt(endTime.TotalMilliseconds - 2000);
                });
            }
            ctx.Step(300, () =>
            {
                CloseSettings();
                if (currentScreen is ScreenState.Gameplay or ScreenState.Results) ReturnToSongSelect();
                if (modManager.IsModActive("autoplay") != ctx.AutoplayWasOn) modManager.ToggleMod("autoplay");
                skinManager.ShapeType.Value = ctx.SavedShape;
            });
        }

        private void AddTypingSectionShots(VisualSnapshotContext ctx)
        {
            // Typing sections: characters typed by hand inside a section (right so far, then with a wrong one), and a section the
            // autoplay has just completed, with a long fade so the box is still on screen beside its judgment. After the shots
            // above, so they keep their names and numbers.
            var (typingSet, typingDiff) = FirstChart(d => d.TypingSections.Any(s => TypingText.Prepare(s.Text).Length >= 8));
            if (typingSet == null || typingDiff == null) return;

            var typingSection = typingDiff.TypingSections.First(s => TypingText.Prepare(s.Text).Length >= 8);
            string typingText = TypingText.Prepare(typingSection.Text);
            double typingStart = typingSection.StartTime.TotalMilliseconds;
            int savedFade = skinManager.TypingFadeMs.Value;
            void StartTypingPlay(double chartMs, bool autoplayOn)
            {
                ResetSnapshotFocusScene(ctx);
                if (modManager.IsModActive("autoplay") != autoplayOn) modManager.ToggleMod("autoplay");
                StartGameplay(typingSet, typingDiff);
                leadIn?.StartAt(chartMs);
            }
            // Typed characters reach the playfield through the input queue, as a window's do.
            void TypeByHand(string characters)
            {
                foreach (char c in characters) inputQueue.EnqueueText(c, NowMs());
            }
            void LeaveTypingPlay()
            {
                if (currentScreen is ScreenState.Gameplay or ScreenState.Results) ReturnToSongSelect();
                if (modManager.IsModActive("autoplay") != ctx.AutoplayWasOn) modManager.ToggleMod("autoplay");
                skinManager.TypingFadeMs.Value = savedFade;
                skinManager.ShowMarvelousJudgments.Value = ctx.SavedShowMarvelous;
            }

            ctx.Step(500, () => StartTypingPlay(typingStart + 1200, autoplayOn: false));
            ctx.Step(150, () => TypeByHand(typingText[..4]));
            ctx.Shot("gameplay-typing-typed", 300, () => { });
            ctx.Step(150, () => TypeByHand(typingText[4] == 'z' ? "q" : "z"));
            ctx.Shot("gameplay-typing-wrong", 300, () => { });
            ctx.Step(300, LeaveTypingPlay);

            // The autoplay types character i at its schedule's moment, so the section is complete when the last one is typed.
            double typingCharsPerSecond = TypingText.AutoplayCharsPerSecond(typingText.Length, typingSection.EndTime.TotalMilliseconds - typingStart);
            double completedAt = TypingText.AutoplayCharTimeMs(typingStart, typingText.Length - 1, typingCharsPerSecond);
            ctx.Step(500, () =>
            {
                skinManager.TypingFadeMs.Value = 1500;
                // The autoplay's completion is a Marvelous, whose word is hidden unless it is shown.
                skinManager.ShowMarvelousJudgments.Value = true;
                StartTypingPlay(completedAt - 100, autoplayOn: true);
            });
            ctx.Shot("gameplay-typing-complete", 300, () => { });
            ctx.Step(300, LeaveTypingPlay);

            // A skin that sets every typing key, held in memory for the shot and cleared after it.
            var typingColours = skinManager.CurrentSkin.Value.Colors;
            ctx.Step(500, () =>
            {
                VisualSnapshotFixtures.ApplyTypingSnapshotLook(typingColours);
                StartTypingPlay(typingStart + 1200, autoplayOn: false);
            });
            ctx.Step(150, () => TypeByHand(typingText[..4]));
            ctx.Step(150, () => TypeByHand(typingText[4] == 'z' ? "q" : "z"));
            ctx.Shot("gameplay-typing-skin", 300, () => { });
            ctx.Step(300, () =>
            {
                LeaveTypingPlay();
                typingColours.ClearTypingLook();
            });

            // The Caps Lock pill over a box with the indicator on and Caps Lock forced on, so the shot does not read the keyboard.
            bool savedCapsIndicator = skinManager.ShowCapsLockIndicator.Value;
            var savedCapsSource = capsLockSource;
            ctx.Step(500, () =>
            {
                skinManager.ShowCapsLockIndicator.Value = true;
                capsLockSource = () => true;
                capsLockOn = true;
                StartTypingPlay(typingStart + 1200, autoplayOn: false);
            });
            ctx.Step(150, () => TypeByHand(typingText[..4]));
            ctx.Step(150, () => TypeByHand(typingText[4] == 'z' ? "q" : "z"));
            ctx.Shot("gameplay-typing-caps-lock", 300, () => { });
            ctx.Step(300, () =>
            {
                LeaveTypingPlay();
                skinManager.ShowCapsLockIndicator.Value = savedCapsIndicator;
                capsLockSource = savedCapsSource;
                capsLockOn = false;
            });
        }

        private void AddPauseAndRetryShots(VisualSnapshotContext ctx)
        {
            // Pause and quick retry: each hold meter part-way through a 5 s hold time (the retry one with the screen dimming), then
            // the pause menu, which Instant pause opens on the press, and Esc resuming from it. After the shots above, so they
            // keep their names and numbers.
            bool savedInstantPause = skinManager.InstantPause.Value;
            int savedPauseHold = skinManager.PauseHoldMs.Value;
            int savedRetryHold = skinManager.RetryHoldMs.Value;
            var (judgmentSet, judgmentDiff) = ctx.JudgmentChart;
            if (judgmentSet != null && judgmentDiff != null)
            {
                void StartHoldPlay(int holdMs)
                {
                    ResetSnapshotFocusScene(ctx);
                    if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                    skinManager.InstantPause.Value = false;
                    skinManager.PauseHoldMs.Value = holdMs;
                    skinManager.RetryHoldMs.Value = holdMs;
                    StartGameplay(judgmentSet, judgmentDiff);
                    leadIn?.StartAt(VisualSnapshotFixtures.FirstNoteMs(judgmentDiff) - 200);
                }
                void PressKey(Key key) => inputStack.KeyDown(new TimestampedKeyEvent(key, true, ModifierKeys.None, NowMs()));
                void LiftKey(Key key) => inputStack.KeyUp(new TimestampedKeyEvent(key, false, ModifierKeys.None, NowMs()));

                ctx.Step(400, () => StartHoldPlay(5000));
                // The hold clock stands still at exactly half of the 5 s hold time, so the shots show the same fill on every run.
                void HoldHalfway(Key key)
                {
                    Volatile.Write(ref frozenHoldClockMs, 1_000_000);
                    PressKey(key);
                    Volatile.Write(ref frozenHoldClockMs, 1_002_500);
                }
                void LetGoOfHold(Key key)
                {
                    LiftKey(key);
                    playHolds.Reset();
                    Volatile.Write(ref frozenHoldClockMs, -1);
                }
                ctx.Step(100, () => HoldHalfway(Key.Escape));
                ctx.Shot("gameplay-hold-to-pause", 300, () => { });
                ctx.Step(300, () => LetGoOfHold(Key.Escape));
                ctx.Step(100, () => HoldHalfway(Key.Tilde));
                ctx.Shot("gameplay-hold-to-retry", 300, () => { });
                ctx.Step(300, () => LetGoOfHold(Key.Tilde));
                ctx.Step(300, () =>
                {
                    skinManager.InstantPause.Value = true;
                    PressKey(Key.Escape);
                });
                ctx.Shot("gameplay-pause-menu", 600, () => LiftKey(Key.Escape));
                ctx.Step(300, () => PressKey(Key.Escape));
                ctx.Step(300, () =>
                {
                    LiftKey(Key.Escape);
                    if (paused) Console.WriteLine("[WARN] ERR_SNAPSHOT_PAUSE: Esc did not resume the paused play");
                    if (currentScreen is ScreenState.Gameplay or ScreenState.Results) ReturnToSongSelect();
                    if (modManager.IsModActive("autoplay") != ctx.AutoplayWasOn) modManager.ToggleMod("autoplay");
                    skinManager.InstantPause.Value = savedInstantPause;
                    skinManager.PauseHoldMs.Value = savedPauseHold;
                    skinManager.RetryHoldMs.Value = savedRetryHold;
                });
            }

            // The pause and retry rows at the top of the gameplay settings, with the keyboard focus on the first.
            AddSettingsShot(ctx, "light-gameplay-hold-time", ThemeMode.Light, () =>
            {
                settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay());
                focusVisibility.NoteKey(Key.Down);
            });
            // Instant pause on: the pause hold row is dimmed, the retry hold row is not.
            AddSettingsShot(ctx, "light-gameplay-instant-pause", ThemeMode.Light, () =>
            {
                focusVisibility.NotePointerPress();
                skinManager.InstantPause.Value = true;
                settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay());
            });
            ctx.Step(0, () =>
            {
                CloseSettings();
                skinManager.InstantPause.Value = savedInstantPause;
                skinManager.InterfaceMode.Value = ctx.SavedMode;
            });
        }

        private void AddFreeTypingKeyShots(VisualSnapshotContext ctx)
        {
            // The free typing key: the unscored box open during a play (the key and the characters go through the input queue as a
            // window's do) in dark and light mode, then wrapped onto a second line; and its settings row on the page in its three
            // states (None, waiting with the refused-key remark, bound) and in the sidebar while it waits. Last, so the shots above
            // keep their names and numbers. Every group puts back what it changed.
            const Key freeTypingShotKey = Key.F2;
            var savedFreeTypingKey = skinManager.FreeTypingKey.Value;
            var (freeSet, freeDiff) = FirstChart(d => d.TypingSections.Count == 0 && d.Notes.Count >= 100);
            if (freeSet != null && freeDiff != null)
            {
                double freePlayAt = VisualSnapshotFixtures.FirstNoteMs(freeDiff) + 6000;
                void StrikeFreeTypingKey()
                {
                    inputQueue.EnqueueKey(freeTypingShotKey, true, ModifierKeys.None, NowMs());
                    inputQueue.EnqueueKey(freeTypingShotKey, false, ModifierKeys.None, NowMs());
                }
                void TypeFreeText(string characters)
                {
                    foreach (char c in characters) inputQueue.EnqueueText(c, NowMs());
                }
                ctx.Step(600, () =>
                {
                    ResetSnapshotFocusScene(ctx);
                    if (modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                    skinManager.InterfaceMode.Value = ThemeMode.Dark;
                    skinManager.FreeTypingKey.Value = freeTypingShotKey;
                    StartGameplay(freeSet, freeDiff);
                    leadIn?.StartAt(freePlayAt);
                });
                ctx.Step(150, StrikeFreeTypingKey);
                ctx.Step(150, () => TypeFreeText("hello there"));
                ctx.Shot("gameplay-free-typing-dark", 300, () => { });
                ctx.Shot("gameplay-free-typing-light", 600, () => skinManager.InterfaceMode.Value = ThemeMode.Light);
                ctx.Step(150, () =>
                {
                    skinManager.InterfaceMode.Value = ThemeMode.Dark;
                    TypeFreeText(" while the music keeps going and the box wraps");
                });
                ctx.Shot("gameplay-free-typing-wrapped", 600, () => { });
                // Far more text than the band holds: the box keeps its size and shows the last lines with the caret, the older ones scrolled out.
                ctx.Step(150, () => TypeFreeText(string.Concat(Enumerable.Repeat(" and the text keeps on going without a limit", 12))));
                ctx.Shot("gameplay-free-typing-scrolled", 600, () => { });
                ctx.Step(300, () =>
                {
                    if (currentScreen is ScreenState.Gameplay or ScreenState.Results) ReturnToSongSelect();
                    if (modManager.IsModActive("autoplay") != ctx.AutoplayWasOn) modManager.ToggleMod("autoplay");
                    skinManager.FreeTypingKey.Value = savedFreeTypingKey;
                    skinManager.InterfaceMode.Value = ctx.SavedMode;
                });
            }

            string freeTypingRow = Texts.Settings.FreeTypingKey();
            AddSettingsShot(ctx, "light-free-typing-key-none", ThemeMode.Light, () =>
            {
                skinManager.FreeTypingKey.Value = null;
                settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay());
                settingsScreen.BeginKeyCapture(freeTypingRow);
                settingsScreen.CancelKeyCapture();
                focusVisibility.NoteKey(Key.Down);
            });
            AddSettingsShot(ctx, "light-free-typing-key-waiting", ThemeMode.Light, () =>
            {
                skinManager.FreeTypingKey.Value = null;
                settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay());
                settingsScreen.BeginKeyCapture(freeTypingRow);
                settingsScreen.HandleCapturedKey(Key.A);
                focusVisibility.NoteKey(Key.Down);
            });
            AddSettingsShot(ctx, "dark-free-typing-key-bound", ThemeMode.Dark, () =>
            {
                settingsScreen.CancelKeyCapture();
                skinManager.FreeTypingKey.Value = freeTypingShotKey;
                settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay());
                settingsScreen.BeginKeyCapture(freeTypingRow);
                settingsScreen.CancelKeyCapture();
                focusVisibility.NoteKey(Key.Down);
            });
            ctx.Step(0, () =>
            {
                settingsScreen.CancelKeyCapture();
                CloseSettings();
                skinManager.FreeTypingKey.Value = savedFreeTypingKey;
                skinManager.InterfaceMode.Value = ctx.SavedMode;
            });
            AddSidebarShot(ctx, "light-free-typing-key-waiting", ThemeMode.Light, true, () =>
            {
                skinManager.FreeTypingKey.Value = freeTypingShotKey;
                settingsSidebar.SelectSection(Texts.Settings.SectionDuringPlay());
                settingsSidebar.BeginKeyCapture(freeTypingRow);
                settingsSidebar.HandleCapturedKey(Key.A);
            });
            ctx.Step(0, () =>
            {
                settingsSidebar.CancelKeyCapture();
                skinManager.FreeTypingKey.Value = savedFreeTypingKey;
            });
        }

        private void AddShortTypingSectionShots(VisualSnapshotContext ctx)
        {
            // Typing sections that follow one another closely. The charts have a single typing section, so the sections of these
            // groups are made up and swapped into the chart for the group, then put back. A long fade shows what the rules keep
            // apart: the later box waits for the section being typed, and only one box and one judgment show. A section finished in
            // under half a second shows no speed; a longer one shows it. Last, so the shots above keep their names and numbers.
            var (shortSet, shortDiff) = FirstChart(d => d.TypingSections.Count > 0);
            if (shortSet == null || shortDiff == null) return;

            const double shortAt = 20000;
            var chartSections = shortDiff.TypingSections;
            var chartNotes = shortDiff.Notes;
            int savedShortFade = skinManager.TypingFadeMs.Value;
            bool savedHidePerfect = skinManager.HidePerfectJudgments.Value;
            // The chart's own notes would judge all through a shot and take the top indicator's place from the typing judgment
            // (the two share it), so the group plays a single note: at noteAtMs, or ten minutes on when it is null.
            void StartShortPlay(double chartMs, bool autoplayOn, double? noteAtMs, params (string Text, double Start, double End)[] sections)
            {
                ResetSnapshotFocusScene(ctx);
                shortDiff.TypingSections = sections
                    .Select(s => new TypingSection { Text = s.Text, StartTime = ChartTime.FromMilliseconds(s.Start), EndTime = ChartTime.FromMilliseconds(s.End) })
                    .ToList();
                shortDiff.Notes = new List<HitNote> { new HitNote { Key = "d", StartTime = ChartTime.FromMilliseconds(noteAtMs ?? shortAt + 600_000), TypeString = "tap" } };
                skinManager.TypingFadeMs.Value = 1500;
                // The autoplay's completions are Marvelous, whose word is hidden unless it is shown.
                skinManager.ShowMarvelousJudgments.Value = true;
                if (modManager.IsModActive("autoplay") != autoplayOn) modManager.ToggleMod("autoplay");
                StartGameplay(shortSet, shortDiff);
                leadIn?.StartAt(chartMs);
            }
            void LeaveShortPlay()
            {
                if (currentScreen is ScreenState.Gameplay or ScreenState.Results) ReturnToSongSelect();
                if (modManager.IsModActive("autoplay") != ctx.AutoplayWasOn) modManager.ToggleMod("autoplay");
                shortDiff.TypingSections = chartSections;
                skinManager.TypingFadeMs.Value = savedShortFade;
                skinManager.ShowMarvelousJudgments.Value = ctx.SavedShowMarvelous;
                skinManager.HidePerfectJudgments.Value = savedHidePerfect;
            }

            // Two sections of 2.5 s, one after the other, nobody typing: the first stays whole while the second waits, though
            // the fade is long enough to have shown it already; then the second shows alone, the first one's judgment above it.
            ctx.Step(500, () => StartShortPlay(shortAt + 700, false, null,
                ("hello there", shortAt, shortAt + 2500), ("and then this", shortAt + 2500, shortAt + 5000)));
            ctx.Shot("gameplay-typing-short-follow", 300, () => { });
            ctx.Shot("gameplay-typing-short-switched", 1150, () => { });
            ctx.Step(300, LeaveShortPlay);

            // Four characters, which the autoplay types at 8 a second: done in 0.375 s, so the judgment shows without a speed.
            // The play starts 0.5 s before the last character, so the shot comes 0.3 s after it.
            ctx.Step(500, () => StartShortPlay(shortAt - 125, true, null, ("good", shortAt, shortAt + 3000)));
            ctx.Shot("gameplay-typing-no-speed", 300, () => { });
            ctx.Step(300, LeaveShortPlay);

            // Twenty-two characters, done in 2.625 s: the judgment shows with its speed (101 WPM).
            ctx.Step(500, () => StartShortPlay(shortAt + 2125, true, null, ("type this sentence now", shortAt, shortAt + 6000)));
            ctx.Shot("gameplay-typing-speed", 300, () => { });
            ctx.Step(300, LeaveShortPlay);

            // A section typed 8 characters of 11 by hand times out as Bad when the next one starts: the next box shows alone, with
            // the Bad of the timed-out section above it.
            ctx.Step(500, () => StartShortPlay(shortAt + 1100, false, null,
                ("hello there", shortAt, shortAt + 2500), ("and then this", shortAt + 2500, shortAt + 5000)));
            ctx.Step(1200, () =>
            {
                foreach (char c in "hello th") inputQueue.EnqueueText(c, NowMs());
            });
            ctx.Shot("gameplay-typing-judgment-over-next", 0, () => { });
            ctx.Step(300, LeaveShortPlay);

            // Hide perfect judgments on: the Marvelous word of the section's completion is hidden, and its speed line shows alone.
            ctx.Step(500, () =>
            {
                skinManager.HidePerfectJudgments.Value = true;
                StartShortPlay(shortAt + 2125, true, null, ("type this sentence now", shortAt, shortAt + 6000));
            });
            ctx.Shot("gameplay-typing-speed-alone", 300, () => { });
            ctx.Step(300, LeaveShortPlay);

            // The judgments are one stream: a section typed 3 characters of 4 by hand times out as Good at 1.5 s, and a note missed
            // a little later replaces that popup. The shot shows the Miss alone, the section's Good gone from under it.
            ctx.Step(500, () => StartShortPlay(shortAt + 500, false, shortAt + 1450, ("good", shortAt, shortAt + 1500)));
            ctx.Step(1000, () =>
            {
                foreach (char c in "goo") inputQueue.EnqueueText(c, NowMs());
            });
            ctx.Shot("gameplay-typing-judgment-replaced-by-note", 0, () => { });
            ctx.Step(300, LeaveShortPlay);

            // The playfield keeps the colouring it built for the one-note list until it stops drawing, so the chart's own notes
            // go back only once the play has been left and a frame has passed.
            ctx.Step(0, () => shortDiff.Notes = chartNotes);
        }
    }
}
