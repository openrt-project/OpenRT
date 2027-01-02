using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using OpenRT.Beatmaps;
using OpenRT.Input;
using OpenRT.Localization;
using OpenRT.Snapshots;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT
{
    public partial class Game
    {
        // Visual snapshots (--visual-snapshots): a quality check that drives the game through its screens,
        // saves a PNG of each for review or comparison between builds, then quits.
        private readonly string? snapshotDirectory;
        private readonly string? snapshotFilter;
        // The timed runs (fast scroll, search, dense chart) belong to --perf-runs, which takes no shots; a visual run takes
        // stand-in shots of the screens those runs pass through, without measuring anything.
        private readonly bool perfRunsOnly;
        private readonly List<PerfRunResult> perfRunResults = new();
        private readonly List<(string? Shot, double WaitMs, Action Enter)> snapshotSteps = new();
        private int snapshotStep = -1;
        private double snapshotStepStart;
        private int awaitedScreenshots = -1;
        private int screenshotsTaken;
        // The interface audit of the snapshot frames; null outside a snapshot run, where nothing records.
        private readonly OpenRT.UI.Audit.UiAuditSession? uiAudit;

        // A shot of a still screen is taken once the screen has been idle for a few drawn frames (SnapshotSettle) instead of after its
        // fixed wait, which stays the upper limit. The steps listed here do it; every other step keeps its fixed wait, because it
        // shows motion or a timed moment. The tracker collects what the draw thread reports busy while a frame is drawn.
        private readonly HashSet<int> settleSteps = new();
        private readonly SnapshotSettle settle = new();
        private readonly BusyTracker busyTracker = new();
        private int settledShots, timedOutShots, mismatchedShots;

        // --settle-verify: after a settled shot the step still waits out its full wait (the settle limit), takes the shot again, and compares the two.
        private readonly bool settleVerify;
        private enum VerifyStage { None, SettledRequested, WaitingForFixedWait, FixedRequested }
        private VerifyStage verifyStage;
        private VisualSnapshotCapturedFrame? settledFrame;
        // Written by the draw thread when a verify run captures; read by the update thread once the capture is counted.
        private VisualSnapshotCapturedFrame? lastCapture;
        private int pendingFrameCapture;

        // The animation time of the art placeholders while a snapshot step holds it still; NaN follows the UI clock. Written on the
        // update thread, read on the draw thread.
        private double snapshotArtSeconds = double.NaN;

        /// <summary>
        /// Runs the visual snapshots one step at a time: each step changes the screen, waits for it to settle,
        /// asks for a screenshot, and waits until the draw thread has saved it before the next step.
        /// </summary>
        private void AdvanceVisualSnapshots(double nowMs)
        {
            if (snapshotDirectory == null || libraryLoading) return;
            if (snapshotStep < 0)
            {
                BuildVisualSnapshotSteps();
                snapshotStep = 0;
                snapshotStepStart = nowMs;
                snapshotSteps[0].Enter();
                return;
            }
            if (snapshotStep >= snapshotSteps.Count) return;
            if (AdvanceFastScroll(nowMs) || AdvanceSearchRun(nowMs) || AdvanceDenseRun(nowMs)) return;

            // The screen must not change until the draw thread has drawn and saved the requested shot.
            if (awaitedScreenshots >= 0)
            {
                if (Volatile.Read(ref screenshotsTaken) <= awaitedScreenshots) return;
                awaitedScreenshots = -1;
                switch (verifyStage)
                {
                    case VerifyStage.SettledRequested:
                        settledFrame = Volatile.Read(ref lastCapture);
                        verifyStage = VerifyStage.WaitingForFixedWait;
                        return;
                    case VerifyStage.FixedRequested:
                        VisualSnapshotReporting.CompareWithSettledShot(
                            snapshotSteps[snapshotStep].Shot!,
                            snapshotDirectory!,
                            settledFrame,
                            Volatile.Read(ref lastCapture),
                            ref mismatchedShots);
                        verifyStage = VerifyStage.None;
                        break;
                }
                NextSnapshotStep(nowMs);
                return;
            }

            var (shot, waitMs, _) = snapshotSteps[snapshotStep];
            if (verifyStage == VerifyStage.WaitingForFixedWait)
            {
                if (nowMs - snapshotStepStart < waitMs) return;
                verifyStage = VerifyStage.FixedRequested;
                awaitedScreenshots = Volatile.Read(ref screenshotsTaken);
                Interlocked.Exchange(ref pendingFrameCapture, 1);
                return;
            }
            bool settling = shot != null && settleSteps.Contains(snapshotStep);
            if (settling)
            {
                var verdict = settle.Check(nowMs);
                if (verdict == SettleVerdict.Waiting) return;
                VisualSnapshotReporting.ReportSettle(shot!, verdict, nowMs - snapshotStepStart, settle, ref settledShots, ref timedOutShots);
                if (settleVerify) verifyStage = VerifyStage.SettledRequested;
            }
            else if (nowMs - snapshotStepStart < waitMs)
            {
                return;
            }
            if (shot != null)
            {
                // A readability report for review, like a CI check: the smallest text on each kit screen.
                float smallest = skinGallery?.IsOpen == true ? skinGallery.SmallestTextSize
                    : rulesetEditor.IsOpen ? rulesetEditor.SmallestTextSize
                    : rulesetCompare.IsOpen ? rulesetCompare.SmallestTextSize
                    : rulesetManager.IsOpen ? rulesetManager.SmallestTextSize
                    : IsProfileOpen ? profileScreen.SmallestTextSize
                    : musicScreen.IsOpen ? musicScreen.SmallestTextSize
                    : IsGetMapsOpen ? getMapsScreen!.SmallestTextSize
                    : modSelect.IsOpen ? modSelect.SmallestTextSize
                    : settingsSidebarOpen && !settingsOpen ? settingsSidebar.SmallestTextSize
                    : settingsOpen && skinEditorOpen ? skinEditor.SmallestTextSize
                    : settingsOpen ? settingsScreen.SmallestTextSize
                    : currentScreen == ScreenState.SongSelect ? songSelectScreen.SmallestTextSize
                    : float.MaxValue;
                if (captureToasts) smallest = Math.Min(smallest, notificationOverlay.SmallestTextSize);
                if (smallest < UiPainter.MinimumReadableTextSize)
                    Console.WriteLine($"[WARN] ERR_UI_TEXT_TOO_SMALL: {shot}: smallest text {smallest:0.#} px, keep {UiPainter.MinimumReadableTextSize:0} px or more on the 1080p canvas");
                awaitedScreenshots = Volatile.Read(ref screenshotsTaken);
                RequestScreenshot(Path.Combine(snapshotDirectory, shot + ".png"));
                return;
            }
            NextSnapshotStep(nowMs);
        }

        private void NextSnapshotStep(double nowMs)
        {
            snapshotStep++;
            snapshotStepStart = nowMs;
            if (snapshotStep >= snapshotSteps.Count) return;
            var (_, waitMs, enter) = snapshotSteps[snapshotStep];
            enter();
            // Frames count from after the enter action; the step's wait, counted from before it, is the limit.
            if (settleSteps.Contains(snapshotStep)) settle.Start(snapshotStepStart, waitMs);
        }

        /// <summary>
        /// The screens the visual snapshots cover: every screen of the shipped UI skin, through the skin
        /// gallery, in light and then dark mode, with the accent taken from the song.
        /// </summary>
        private void BuildVisualSnapshotSteps()
        {
            var gallery = skinGallery;
            if (gallery == null)
            {
                snapshotSteps.Add((null, 0, () => isRunning = false));
                return;
            }
            if (perfRunsOnly)
            {
                BuildPerfRunSteps();
                return;
            }

            var ctx = new VisualSnapshotContext(
                snapshotSteps,
                settleSteps,
                snapshotFilter,
                gallery,
                skinManager.InterfaceMode.Value,
                skinEditor,
                skinManager.ShapeType.Value,
                modManager.IsModActive("autoplay"),
                skinManager.InitialDelayMs.Value,
                skinManager.ShowMarvelousJudgments.Value,
                skinManager.BackgroundColour.Value,
                skinManager.BackgroundDim.Value,
                Texts.Settings.BackdropColour(),
                skinManager.AudioOffset.Value);

            AddGalleryAndSkinShots(ctx);
            AddSongSelectAndSearchShots(ctx);
            AddSettingsAndSidebarShots(ctx);
            AddCoreGameplayShots(ctx);
            AddSkinEditorMainShots(ctx);
            AddToastAndNoticeShots(ctx);
            AddModSelectShots(ctx);
            AddSkinSafetyShots(ctx);
            AddLabelShapesShot(ctx);
            AddSongSelectPerfAndArtShots(ctx);
            AddFocusHoverAndGlideShots(ctx);
            AddRatingAndJudgeShots(ctx);
            AddKitShapesShot(ctx);
            AddTypingSectionShots(ctx);
            AddVolumeControlShots(ctx);
            AddMusicPlayerShots(ctx);
            AddSkinEditorTypingPageShots(ctx);
            AddPauseAndRetryShots(ctx);
            AddFreeTypingKeyShots(ctx);
            AddBackgroundColourAndDimShots(ctx);
            AddOdOverrideAndJudgeShots(ctx);
            AddShortTypingSectionShots(ctx);
            AddColourPickerShots(ctx);
            AddStoryboardAndPlayerNameShots(ctx);
            AddVsrgAndRulesetShots(ctx);

            // The settings over a paused play, last, so the shots above keep their names and numbers.
            AddSettingsOverPlayShots(ctx.StillShot, () => ResetSnapshotFocusScene(ctx));

            ctx.Step(300, () =>
            {
                VisualSnapshotReporting.LogSettleSummary(settleSteps.Count, settleVerify, settledShots, timedOutShots, mismatchedShots);
                uiAudit?.Write();
                isRunning = false;
            });
        }

        private (BeatmapSet? Set, BeatmapDifficulty? Difficulty) FirstChart(Func<BeatmapDifficulty, bool> wanted) =>
            VisualSnapshotFixtures.FirstChart(loadedBeatmaps, wanted);

        private void AddSettingsShot(VisualSnapshotContext ctx, string name, ThemeMode mode, Action enter) =>
            ctx.StillShot($"game-settings-{name}", 1200, () =>
            {
                ctx.GalleryMode ??= ctx.Gallery.Mode;
                ctx.GalleryAccent ??= ctx.Gallery.Accent;
                ctx.Gallery.IsOpen = false;
                ctx.Gallery.SkinName = UiSkinLoader.DefaultName;
                ctx.Gallery.Accent = AccentSource.Preset;
                skinManager.InterfaceMode.Value = mode;
                OpenSettings();
                enter();
            });

        private void AddSidebarShot(VisualSnapshotContext ctx, string name, ThemeMode mode, bool keyboard, Action enter)
        {
            ctx.StillShot($"game-sidebar-{name}", 1200, () =>
            {
                ctx.GalleryMode ??= ctx.Gallery.Mode;
                ctx.GalleryAccent ??= ctx.Gallery.Accent;
                ctx.Gallery.IsOpen = false;
                ctx.Gallery.SkinName = UiSkinLoader.DefaultName;
                ctx.Gallery.Accent = AccentSource.Preset;
                skinManager.InterfaceMode.Value = mode;
                CloseSettings();
                songSelectScreen.SetFocus(SongSelectFocus.List);
                OpenSettingsSidebar();
                if (keyboard) focusVisibility.NoteKey(Key.Down);
                else focusVisibility.NotePointerPress();
                enter();
            });
            ctx.Step(0, () =>
            {
                if (settingsSidebar.IsEditingNumber) settingsSidebar.HandleKey(Key.Escape, ModifierKeys.None);
                CloseSettingsSidebar();
                settingsSidebar.SelectSection(Texts.Settings.SectionMenuLook());
                skinManager.AudioOffset.Value = ctx.SavedAudioOffset;
                focusVisibility.NotePointerPress();
                skinManager.InterfaceMode.Value = ctx.SavedMode;
                if (ctx.GalleryMode is { } restoredMode) ctx.Gallery.Mode = restoredMode;
                if (ctx.GalleryAccent is { } restoredAccent) ctx.Gallery.Accent = restoredAccent;
            });
        }

        private void SendSnapshotKey(Key key, ModifierKeys modifiers = ModifierKeys.None, int times = 1)
        {
            for (int i = 0; i < times; i++) inputStack.KeyDown(new TimestampedKeyEvent(key, true, modifiers, NowMs()));
        }

        private void ResetSnapshotFocusScene(VisualSnapshotContext ctx)
        {
            ctx.Gallery.IsOpen = false;
            ctx.Gallery.SkinName = UiSkinLoader.DefaultName;
            ctx.Gallery.Accent = AccentSource.Preset;
            skinManager.InterfaceMode.Value = ThemeMode.Light;
            modSelect.Close();
            modManager.ClearMods();
            ResetPlaybackRate();
            CloseSettings();
            skinEditor = ctx.GameEditor;
            songSelectScreen.StopGlide();
            // Song select is not drawn while settings cover it, so it can still believe the mod select of an earlier step
            // covers it; its first frame would then clear the hover a step sets in the same tick.
            songSelectScreen.UnderOverlay = false;
            songSelectScreen.ClearHover();
            songSelectScreen.SetFocus(SongSelectFocus.List);
            focusVisibility.NotePointerPress();
            if (chartList.Items.Count > 0 && chartList.SelectedIndex < 0) chartList.Select(chartList.Items[0].Set, chartList.Items[0].Difficulty);
        }

        private void FocusSnapshotBackgroundColourRow(VisualSnapshotContext ctx, Func<string?> focused, Action<Key> press)
        {
            focusVisibility.NoteKey(Key.Down);
            for (int i = 0; i < 8 && focused() != ctx.BackgroundColourRow; i++) press(Key.Down);
        }

        private void RestoreSnapshotBackground(VisualSnapshotContext ctx)
        {
            skinManager.BackgroundColour.Value = ctx.SavedBackgroundColour;
            skinManager.BackgroundDim.Value = ctx.SavedBackgroundDim;
        }
    }
}
