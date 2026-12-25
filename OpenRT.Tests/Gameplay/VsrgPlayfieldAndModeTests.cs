using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Autoplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Recording;
using OpenRT.Gameplay.Replay;
using OpenRT.Gameplay.Scoring;
using OpenRT.Input;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Timing;
using OpenRT.UI.Preview;
using Veldrid;

namespace OpenRT.Tests.Gameplay
{
    [TestFixture]
    public class VsrgPlayfieldAndModeTests
    {
        private sealed class RecordingSamples : ISamplePlayer
        {
            public List<string> Played { get; } = new();
            public void PlaySample(string name, float volume = 1f) => Played.Add(name);
        }

        private string root = "";
        private SkinManager skinManager = null!;
        private RecordingSamples samples = null!;

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-vsrg-mode-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            skinManager = new SkinManager(Path.Combine(root, "Skins"));
            samples = new RecordingSamples();
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        // ---------------------------------------------------------------- VsrgPlayfieldLayout unit tests

        [TestCase(4)]
        [TestCase(7)]
        public void Layout_CenteredColumnsAndUniformWidths_ForNormalKeymodes(int keyCount)
        {
            var layout = VsrgPlayfieldLayout.Compute(1920, 1080, keyCount, scratchMask: 0UL, ScratchSide.Left, upscroll: false);

            Assert.That(layout.VisualColumns, Has.Count.EqualTo(keyCount));
            Assert.That(layout.PlayfieldX, Is.EqualTo((1920f - layout.PlayfieldWidth) * 0.5f).Within(1f));
            Assert.That(layout.ReceptorY, Is.EqualTo(MathF.Round(1080f * VsrgPlayfieldLayout.DownscrollReceptorRatio)).Within(0.5f));

            float expectedWidth = layout.VisualColumns[0].Width;
            for (int i = 0; i < keyCount; i++)
            {
                var col = layout.VisualColumns[i];
                Assert.That(col.LogicalColumn, Is.EqualTo(i));
                Assert.That(col.VisualIndex, Is.EqualTo(i));
                Assert.That(col.IsScratch, Is.False);
                Assert.That(col.Width, Is.EqualTo(expectedWidth));
                if (i > 0)
                    Assert.That(col.X, Is.EqualTo(layout.VisualColumns[i - 1].Right + layout.ColumnGap).Within(0.01f));
            }
            Assert.That(layout.VisualColumns[^1].Right, Is.EqualTo(layout.PlayfieldRight).Within(0.5f));
        }

        [Test]
        public void Layout_8K7Plus1Scratch_RespectsLeftAndRightOrderingAndWiderScratchColumn()
        {
            const ulong scratchMask = 1UL << 0;
            var leftLayout = VsrgPlayfieldLayout.Compute(1920, 1080, 8, scratchMask, ScratchSide.Left, upscroll: false);
            var rightLayout = VsrgPlayfieldLayout.Compute(1920, 1080, 8, scratchMask, ScratchSide.Right, upscroll: false);

            // Left: visual order is [0(scratch), 1, 2, 3, 4, 5, 6, 7]
            Assert.That(leftLayout.VisualColumns[0].LogicalColumn, Is.EqualTo(0));
            Assert.That(leftLayout.VisualColumns[0].IsScratch, Is.True);
            Assert.That(leftLayout.VisualColumns[0].Width, Is.GreaterThan(leftLayout.VisualColumns[1].Width));
            for (int v = 1; v < 8; v++)
            {
                Assert.That(leftLayout.VisualColumns[v].LogicalColumn, Is.EqualTo(v));
                Assert.That(leftLayout.VisualColumns[v].IsScratch, Is.False);
            }

            // Right: visual order is [1, 2, 3, 4, 5, 6, 7, 0(scratch)]
            Assert.That(rightLayout.VisualColumns[7].LogicalColumn, Is.EqualTo(0));
            Assert.That(rightLayout.VisualColumns[7].IsScratch, Is.True);
            Assert.That(rightLayout.VisualColumns[7].Width, Is.GreaterThan(rightLayout.VisualColumns[0].Width));
            Assert.That(rightLayout.VisualColumns[7].Width, Is.EqualTo(leftLayout.VisualColumns[0].Width));
            for (int v = 0; v < 7; v++)
            {
                Assert.That(rightLayout.VisualColumns[v].LogicalColumn, Is.EqualTo(v + 1));
                Assert.That(rightLayout.VisualColumns[v].IsScratch, Is.False);
            }

            // Logical lookup returns the right visual column regardless of side
            Assert.That(leftLayout.GetColumnByLogicalIndex(0).X, Is.EqualTo(leftLayout.PlayfieldX));
            Assert.That(rightLayout.GetColumnByLogicalIndex(0).Right, Is.EqualTo(rightLayout.PlayfieldRight).Within(0.5f));
            Assert.That(rightLayout.PlayfieldWidth, Is.EqualTo(leftLayout.PlayfieldWidth).Within(0.5f));
        }

        [Test]
        public void Layout_UpscrollVsDownscroll_NoteYDirectionAndVisibleWindow()
        {
            var down = VsrgPlayfieldLayout.Compute(1920, 1080, 4, 0UL, ScratchSide.Left, upscroll: false, scrollPixelsPerSecond: 1000.0);
            var up = VsrgPlayfieldLayout.Compute(1920, 1080, 4, 0UL, ScratchSide.Left, upscroll: true, scrollPixelsPerSecond: 1000.0);

            Assert.That(down.ReceptorY, Is.GreaterThan(up.ReceptorY));

            long now = InputTiming.MillisecondsToTicks(1000.0);
            long ahead = InputTiming.MillisecondsToTicks(1500.0); // 0.5s ahead -> 500px

            float downY = down.ComputeNoteY(VsrgScrollCurve.Constant, ahead, now, playbackRate: 1.0);
            float upY = up.ComputeNoteY(VsrgScrollCurve.Constant, ahead, now, playbackRate: 1.0);

            Assert.That(downY, Is.EqualTo(down.ReceptorY - 500f).Within(0.1f));
            Assert.That(upY, Is.EqualTo(up.ReceptorY + 500f).Within(0.1f));

            // 1.5x playback rate covers 1.5x more chart time in the same screen span
            Assert.That(down.VisibleAheadMs(1.5), Is.EqualTo(down.VisibleAheadMs(1.0) * 1.5).Within(0.01));
            Assert.That(up.VisibleBehindMs(1.0), Is.GreaterThan(0.0));
        }

        [TestCase(false, TestName = "HoldGeometry_Downscroll_ClampingAndRelight")]
        [TestCase(true, TestName = "HoldGeometry_Upscroll_ClampingAndRelight")]
        public void Layout_HoldGeometry_ClampsActiveAndRelitWithoutUnshrinkingBrokenHead(bool upscroll)
        {
            var layout = VsrgPlayfieldLayout.Compute(1920, 1080, 4, 0UL, ScratchSide.Left, upscroll: upscroll, scrollPixelsPerSecond: 1000.0);
            float r = layout.ReceptorY;
            float dir = upscroll ? 1f : -1f; // +1 toward incoming side in upscroll, -1 in downscroll

            // Head has scrolled 200px past receptor; tail is 400px ahead of receptor.
            float headY = r - dir * 200f;
            float tailY = r + dir * 400f;

            // Active: clamped cleanly to receptor, head drawn, not dimmed/relit
            var active = layout.ComputeHoldGeometry(headY, tailY, VsrgHoldVisualState.Active);
            Assert.That(active.IsClampedToReceptor, Is.True);
            Assert.That(active.HeadY, Is.EqualTo(r));
            Assert.That(active.DrawHead, Is.True);
            Assert.That(active.DrawBody, Is.True);
            Assert.That(active.IsDimmed, Is.False);
            Assert.That(active.IsRelit, Is.False);
            Assert.That(active.BodyHeight, Is.EqualTo(400f).Within(0.1f));

            // Dropped after being consumed up to 100px past receptor: dimmed, NOT clamped, broken head does NOT un-shrink back to headY
            float brokenHeadY = r - dir * 100f;
            var dropped = layout.ComputeHoldGeometry(headY, tailY, VsrgHoldVisualState.Dropped, brokenHeadY);
            Assert.That(dropped.IsClampedToReceptor, Is.False);
            Assert.That(dropped.IsDimmed, Is.True);
            Assert.That(dropped.DrawHead, Is.False);
            Assert.That(dropped.HeadY, Is.EqualTo(brokenHeadY));
            Assert.That(dropped.BodyHeight, Is.EqualTo(500f).Within(0.1f)); // 500px, NOT 600px!

            // DroppedRelit: clamped cleanly to receptor, relit bright, DrawHead == false (broken head not restored)
            var relit = layout.ComputeHoldGeometry(headY, tailY, VsrgHoldVisualState.DroppedRelit, brokenHeadY);
            Assert.That(relit.IsClampedToReceptor, Is.True);
            Assert.That(relit.IsRelit, Is.True);
            Assert.That(relit.IsDimmed, Is.False);
            Assert.That(relit.DrawHead, Is.False);
            Assert.That(relit.HeadY, Is.EqualTo(r));
            Assert.That(relit.BodyHeight, Is.EqualTo(400f).Within(0.1f));

            // Completed: nothing drawn
            var done = layout.ComputeHoldGeometry(headY, tailY, VsrgHoldVisualState.Completed);
            Assert.That((done.DrawHead, done.DrawBody, done.DrawTail), Is.EqualTo((false, false, false)));
        }

        // ---------------------------------------------------------------- End-to-end VsrgGameMode & Replay tests

        [TestCase(OrtrReplay.RulesetVsrgContinuous)]
        [TestCase(OrtrReplay.RulesetVsrgTimedOd)]
        public void APlayPausedBeforeItsFirstDrawnTimeResumes(ulong rulesetId)
        {
            var (set, diff) = BuildTestChart(keyCount: 4, scratchMask: 0UL);
            var mode = new VsrgGameMode(skinManager, samples, new ScoreProcessor());
            mode.BeginSession(new GameModeSessionConfig
            {
                Set = set,
                Difficulty = diff,
                PlaybackRate = 1.0,
                JudgeLevel = JudgeLevels.Standard,
                VsrgRulesetId = rulesetId
            });

            // The playfield keeps the time it was last drawn with, which is infinite until the play's clock has given one.
            mode.VsrgPlayfield.CurrentTrackTime = double.NegativeInfinity;
            mode.Pause(0L, 0.0, wallClockMs: 1000.0);

            Assert.DoesNotThrow(() => mode.Resume(wallClockMs: 1500.0));
            Assert.DoesNotThrow(() => mode.Update(8.0, 8.0));
        }

        [TestCase(OrtrReplay.RulesetVsrgContinuous, TestName = "Autoplay_VsrgContinuous_FullComboAndZeroMiss")]
        [TestCase(OrtrReplay.RulesetVsrgTimedOd, TestName = "Autoplay_VsrgTimedOd_FullComboAndZeroMiss")]
        public void VsrgGameMode_LiveAutoplay_HitsAllTapsAndHoldsIgnoresMinesAndDoesNotRecordReplay(ulong rulesetId)
        {
            var (set, diff) = BuildTestChart(keyCount: 4, scratchMask: 0UL);
            var scores = new ScoreProcessor();
            var recorder = new ReplayRecorder();
            var mode = new VsrgGameMode(skinManager, samples, scores);

            mode.BeginSession(new GameModeSessionConfig
            {
                Set = set,
                Difficulty = diff,
                PlaybackRate = 1.0,
                IsAutoplay = true,
                JudgeLevel = JudgeLevels.Standard,
                VsrgRulesetId = rulesetId,
                ReplayRecorder = recorder,
                RecordReplay = true
            });

            Assert.That(mode.IsAutoplay, Is.True);
            Assert.That(recorder.IsRecording, Is.False);

            StepMode(mode, -200.0, 4200.0, fps: 120.0);
            OrtrReplay? recorded = mode.Finish(4200.0, wallClockMs: 5000.0);
            VsrgJudgeSummary summary = mode.GetCurrentSummary()!;

            Assert.That(recorded, Is.Null);
            Assert.That(summary.Miss, Is.EqualTo(0));
            Assert.That(summary.MineHits, Is.EqualTo(0));
            Assert.That(summary.HoldDrops, Is.EqualTo(0));
            Assert.That(summary.Score, Is.EqualTo(1_000_000));
            Assert.That(summary.AccuracyE5, Is.EqualTo(10_000_000L));
            Assert.That(mode.VsrgPlayfield.URBar.TickCount, Is.GreaterThan(0));

            var playResult = mode.BuildPlayResult(
                modsLabel: "AT", playedText: "Autoplay", hasReplay: false, judgeLabel: "J4",
                alternateP7: null, isP7Selected: false, canExport: false, canWatchReplay: false,
                primaryActionLabel: PlayResult.RetryAction, replayPath: null,
                playerName: null, avatarPath: null, avatarWriteTicks: 0L);
            Assert.That(playResult.Score, Is.EqualTo(1_000_000));
            Assert.That(playResult.Accuracy, Is.EqualTo(100.0).Within(0.0001));
            Assert.That(playResult.Miss, Is.EqualTo(0));
        }

        [TestCase(OrtrReplay.RulesetVsrgContinuous, 15.0, 12, -8, 1000, TestName = "EndToEnd_Continuous_15fps_Offsets")]
        [TestCase(OrtrReplay.RulesetVsrgContinuous, 144.0, -15, 10, 1500, TestName = "EndToEnd_Continuous_144fps_DT")]
        [TestCase(OrtrReplay.RulesetVsrgTimedOd, 60.0, 10, -6, 1000, TestName = "EndToEnd_TimedOd_60fps_Offsets")]
        [TestCase(OrtrReplay.RulesetVsrgTimedOd, 144.0, -18, 14, 750, TestName = "EndToEnd_TimedOd_144fps_HT")]
        public void VsrgGameMode_ManualPlay_ToOrtrV2_MatchesReplayPlayerAndOrtrRejudgeBitForBit(
            ulong rulesetId,
            double replayFps,
            int audioOffsetMs,
            int releaseOffsetMs,
            int ratePermille)
        {
            double rate = ratePermille / 1000.0;
            var (set, diff) = BuildTestChart(keyCount: 4, scratchMask: 0UL);
            var keybinds = VsrgKeybindMap.CreateDefault(4, 0UL, ScratchSide.Left);

            // 1. Live manual play with intentional timing jitter, a dropped+relit hold, a pause, and a mine avoidance
            var liveScores = new ScoreProcessor();
            var recorder = new ReplayRecorder();
            var liveMode = new VsrgGameMode(skinManager, samples, liveScores);
            liveMode.BeginSession(new GameModeSessionConfig
            {
                Set = set,
                Difficulty = diff,
                PlaybackRate = rate,
                AudioOffsetMs = audioOffsetMs,
                VisualOffsetMs = 0,
                ReleaseOffsetMs = releaseOffsetMs,
                IsAutoplay = false,
                JudgeLevel = 5,
                VsrgRulesetId = rulesetId,
                KeybindMap = keybinds,
                ReplayRecorder = recorder,
                RecordReplay = true,
                PlayerName = "TestPlayer"
            });

            Assert.That(recorder.IsVsrgRecording, Is.True);

            var inputs = BuildManualInputsForChart(diff, keybinds, audioOffsetMs, rate);
            int nextInput = 0;
            bool pausedOnce = false;
            for (double t = 0.0; t <= 4200.0; t += 8.0)
            {
                long ticks = InputTiming.MillisecondsToTicks(t);
                while (nextInput < inputs.Count && inputs[nextInput].RawTicks <= ticks)
                {
                    var inp = inputs[nextInput++];
                    if (inp.IsPress)
                        liveMode.HandleKeyDown(inp.Key, repeat: false, inp.RawTicks, t);
                    else
                        liveMode.HandleKeyUp(inp.Key, inp.RawTicks, t, t);
                }

                // Exercise a mid-hold pause slice
                if (!pausedOnce && t >= 1520.0)
                {
                    pausedOnce = true;
                    liveMode.Pause(ticks, t, wallClockMs: 2000.0);
                    liveMode.Resume(wallClockMs: 2450.0);
                }

                liveMode.Update(t, 8.0);
            }

            OrtrReplay? replay = liveMode.Finish(4200.0, wallClockMs: 6000.0);
            VsrgJudgeSummary liveSummary = liveMode.GetCurrentSummary()!;
            Assert.That(replay, Is.Not.Null);
            Assert.That(replay!.MajorVersion, Is.EqualTo(2));
            Assert.That(replay.MinorVersion, Is.EqualTo(0));
            Assert.That(replay.Ruleset, Is.EqualTo(rulesetId));
            Assert.That(replay.KeyCount, Is.EqualTo(4));

            // 2. Round-trip through canonical .ortr v2.0 package
            using var ms = new MemoryStream();
            OrtrPackage.Write(ms, replay);
            ms.Position = 0;
            OrtrReadResult decoded = OrtrPackage.Read(ms);
            Assert.That(decoded.Warnings, Is.Empty);
            Assert.That(decoded.Replay.MajorVersion, Is.EqualTo(2));
            Assert.That(decoded.Replay.KeyCount, Is.EqualTo(4));

            // 3. Rejudge directly via OrtrPackage.RejudgeVsrg
            var (rejudgedSummary, rejudgeResult) = OrtrPackage.RejudgeVsrg(decoded.Replay, diff);
            Assert.That(rejudgeResult.MatchesStoredResults, Is.True, rejudgeResult.MismatchDetail);
            AssertBitExactSummary(liveSummary, rejudgedSummary, "Live vs OrtrPackage.RejudgeVsrg");

            // 4. Play back via ReplayPlayer + VsrgGameMode at the target framerate
            var replayScores = new ScoreProcessor();
            var replayMode = new VsrgGameMode(skinManager, samples, replayScores);
            var player = new ReplayPlayer(decoded.Replay);
            Assert.That(player.IsVsrg, Is.True);
            Assert.That(player.KeyCount, Is.EqualTo(4));

            replayMode.BeginSession(new GameModeSessionConfig
            {
                Set = set,
                Difficulty = diff,
                PlaybackRate = player.PlaybackRate,
                AudioOffsetMs = (int)decoded.Replay.AudioOffsetMs,
                VisualOffsetMs = (int)decoded.Replay.VisualOffsetMs,
                ReleaseOffsetMs = (int)decoded.Replay.ReleaseOffsetMs,
                VsrgRulesetId = decoded.Replay.Ruleset,
                ReplayPlayer = player
            });

            StepMode(replayMode, -200.0, 4200.0, fps: replayFps);
            replayMode.Finish(4200.0, wallClockMs: 6000.0);
            VsrgJudgeSummary playedSummary = replayMode.GetCurrentSummary()!;

            Assert.That(player.IsFinished, Is.True);
            AssertBitExactSummary(rejudgedSummary, playedSummary, $"ReplayPlayer ({replayFps}fps) vs OrtrPackage.RejudgeVsrg");
        }

        [Test]
        public void AScratchKeyHeldWhileTheSideChangesStillLetsItsLaneGo()
        {
            var (set, diff) = Build8KScratchChart(1UL);
            var mode = new VsrgGameMode(skinManager, samples, new ScoreProcessor());
            mode.BeginSession(new GameModeSessionConfig
            {
                Set = set,
                Difficulty = diff,
                PlaybackRate = 1.0,
                VsrgRulesetId = OrtrReplay.RulesetVsrgContinuous,
                KeybindMap = VsrgKeybindMap.CreateDefault(8, 1UL, ScratchSide.Left),
                ReplayRecorder = new ReplayRecorder(),
                RecordReplay = true
            });

            mode.HandleKeyDown(Key.A, repeat: false, InputTiming.MillisecondsToTicks(500), 500);
            mode.Pause(InputTiming.MillisecondsToTicks(600), 600, wallClockMs: 1000);
            mode.ShowWith(1000.0, upscroll: false, ScratchSide.Right, 0, () => VsrgKeybindMap.CreateDefault(8, 1UL, ScratchSide.Right));
            mode.HandleKeyUp(Key.A, InputTiming.MillisecondsToTicks(600), 600, 600);
            mode.Resume(wallClockMs: 2000);
            mode.HandleKeyDown(Key.A, repeat: false, InputTiming.MillisecondsToTicks(700), 700);
            mode.HandleKeyDown(Key.Semicolon, repeat: false, InputTiming.MillisecondsToTicks(700), 700);
            mode.HandleKeyUp(Key.Semicolon, InputTiming.MillisecondsToTicks(750), 750, 750);
            OrtrReplay replay = mode.Finish(2200.0, wallClockMs: 3000.0)!;

            Assert.That(mode.KeybindMap!.GetBinding(0).PrimaryKey, Is.EqualTo(Key.Semicolon));
            Assert.That(replay.Events.Select(e => (e.Key, e.Kind)), Is.EqualTo(new[]
            {
                ((byte)0, OrtrEventKind.Press), ((byte)0, OrtrEventKind.Release),
                ((byte)0, OrtrEventKind.Press), ((byte)0, OrtrEventKind.Release)
            }));
        }

        [Test]
        public void VsrgGameMode_8K7Plus1_DualKeyScratchOverlappingPresses_AndMirrorNoMinesTransforms_RoundTripBitExact()
        {
            const ulong scratchMask = 1UL << 0;
            var (set, sourceDiff) = Build8KScratchChart(scratchMask);
            var keybinds = VsrgKeybindMap.CreateDefault(8, scratchMask, ScratchSide.Left);

            // Verify column 0 has both Primary (A) and Alternate (ShiftLeft)
            var scratchBinding = keybinds.GetBinding(0);
            Assert.That(scratchBinding.PrimaryKey, Is.EqualTo(Key.A));
            Assert.That(scratchBinding.AlternateKey, Is.EqualTo(Key.ShiftLeft));

            var liveScores = new ScoreProcessor();
            var recorder = new ReplayRecorder();
            var liveMode = new VsrgGameMode(skinManager, samples, liveScores);

            const VsrgModFlags modFlags = VsrgModFlags.Mirror | VsrgModFlags.NoMines;
            liveMode.BeginSession(new GameModeSessionConfig
            {
                Set = set,
                Difficulty = sourceDiff,
                PlaybackRate = 1.0,
                JudgeLevel = JudgeLevels.Standard,
                ActiveModIds = new[] { VsrgModIds.Mirror, VsrgModIds.NoMines },
                VsrgModFlags = modFlags,
                VsrgRulesetId = OrtrReplay.RulesetVsrgContinuous,
                KeybindMap = keybinds,
                ReplayRecorder = recorder,
                RecordReplay = true
            });

            // Verify Mirror kept scratch lane 0 fixed, mirrored normal lanes 1..7 -> 7..1, and NoMines stripped mines
            BeatmapDifficulty activeDiff = liveMode.ActiveDifficulty!;
            Assert.That(activeDiff.Notes.Any(n => n.Type == NoteType.Mine), Is.False);
            Assert.That(sourceDiff.Notes.Any(n => n.Type == NoteType.Mine), Is.True);
            Assert.That(activeDiff.Notes.Count(n => n.Column == 0), Is.EqualTo(sourceDiff.Notes.Count(n => n.Column == 0)));

            // Drive overlapping dual-key scratch presses: A down on first scratch note (500ms),
            // ShiftLeft down on second scratch note (700ms) BEFORE A is released (740ms)!
            // Also hit mirrored normal notes (originally col 1 -> mirrored to col 7, originally col 7 -> mirrored to col 1).
            var scripted = new List<(long Ticks, Key Key, bool IsPress)>
            {
                (InputTiming.MillisecondsToTicks(500), Key.A, true),
                (InputTiming.MillisecondsToTicks(700), Key.ShiftLeft, true), // overlapping dual-key scratch press!
                (InputTiming.MillisecondsToTicks(740), Key.A, false),
                (InputTiming.MillisecondsToTicks(780), Key.ShiftLeft, false),
                // Originally col 1 at 1000ms -> mirrored to col 7
                (InputTiming.MillisecondsToTicks(1000), keybinds.GetBinding(7).PrimaryKey, true),
                (InputTiming.MillisecondsToTicks(1060), keybinds.GetBinding(7).PrimaryKey, false),
                // Originally col 7 at 1300ms -> mirrored to col 1
                (InputTiming.MillisecondsToTicks(1300), keybinds.GetBinding(1).PrimaryKey, true),
                (InputTiming.MillisecondsToTicks(1360), keybinds.GetBinding(1).PrimaryKey, false),
            };
            scripted.Sort((a, b) => a.Ticks.CompareTo(b.Ticks));

            int idx = 0;
            for (double t = 0.0; t <= 2200.0; t += 10.0)
            {
                long ticks = InputTiming.MillisecondsToTicks(t);
                while (idx < scripted.Count && scripted[idx].Ticks <= ticks)
                {
                    var ev = scripted[idx++];
                    if (ev.IsPress)
                        liveMode.HandleKeyDown(ev.Key, repeat: false, ev.Ticks, t);
                    else
                        liveMode.HandleKeyUp(ev.Key, ev.Ticks, t, t);
                }
                liveMode.Update(t, 10.0);
            }

            OrtrReplay? replay = liveMode.Finish(2200.0, wallClockMs: 3000.0);
            VsrgJudgeSummary liveSummary = liveMode.GetCurrentSummary()!;

            Assert.That(replay, Is.Not.Null);
            Assert.That(replay!.KeyCount, Is.EqualTo(8));
            Assert.That(replay.ScratchMask, Is.EqualTo(scratchMask));
            Assert.That(liveSummary.Marvelous, Is.EqualTo(4));
            Assert.That(liveSummary.Miss, Is.EqualTo(0));
            Assert.That(liveSummary.MineHits, Is.EqualTo(0));

            // Round-trip package: zero duplicate-key warnings even with overlapping dual-key scratch!
            using var ms = new MemoryStream();
            OrtrPackage.Write(ms, replay);
            ms.Position = 0;
            OrtrReadResult decoded = OrtrPackage.Read(ms);
            Assert.That(decoded.Warnings, Is.Empty);
            Assert.That(decoded.Replay.ScratchMask, Is.EqualTo(scratchMask));

            var (rejudged, rejudgeRes) = OrtrPackage.RejudgeVsrg(decoded.Replay, sourceDiff);
            Assert.That(rejudgeRes.MatchesStoredResults, Is.True, rejudgeRes.MismatchDetail);
            AssertBitExactSummary(liveSummary, rejudged, "8K+1 Live vs Rejudge (untransformed source)");

            var eval = PlayEvaluator.EvaluateDetailed(
                decoded.Replay, "Replays/2026-12/8k-mirror.ortr", decoded.ReplaySha256, 1024, 0, set, sourceDiff);
            Assert.That(eval.Rejudged, Is.True);
            Assert.That(eval.MatchesStoredResults, Is.True, eval.MismatchDetail);
            Assert.That(eval.Record.Score, Is.EqualTo(liveSummary.Score));

            // Replay from sourceDiff (automatic replay mod transform parsing)
            var replayScores = new ScoreProcessor();
            var replayMode = new VsrgGameMode(skinManager, samples, replayScores);
            var player = new ReplayPlayer(decoded.Replay);
            replayMode.BeginSession(new GameModeSessionConfig
            {
                Set = set,
                Difficulty = sourceDiff,
                PlaybackRate = player.PlaybackRate,
                VsrgRulesetId = decoded.Replay.Ruleset,
                ReplayPlayer = player
            });
            StepMode(replayMode, 0.0, 2200.0, fps: 60.0);
            replayMode.Finish(2200.0, wallClockMs: 3000.0);

            AssertBitExactSummary(rejudged, replayMode.GetCurrentSummary()!, "8K+1 ReplayPlayer vs Rejudge");
        }

        [TestCase(VsrgModFlags.Random, 77421, OrtrReplay.RulesetVsrgContinuous, TestName = "ModParity_SeededRandom_Continuous")]
        [TestCase(VsrgModFlags.Random | VsrgModFlags.NoLongNotes | VsrgModFlags.NoMines, 99123, OrtrReplay.RulesetVsrgTimedOd, TestName = "ModParity_SeededRandomNoLnNoMines_TimedOd")]
        [TestCase(VsrgModFlags.Mirror | VsrgModFlags.NoLongNotes, 0, OrtrReplay.RulesetVsrgTimedOd, TestName = "ModParity_MirrorNoLn_TimedOd")]
        public void VsrgGameMode_ChartModsIncludingSeededRandom_MatchRejudgePlayEvaluatorAndReplayPlayerOnUntransformedSource(
            VsrgModFlags flags,
            int randomSeed,
            ulong rulesetId)
        {
            const ulong scratchMask = 1UL << 0;
            var (set, sourceDiff) = Build8KScratchChart(scratchMask);
            // Add a hold note to exercise NoLongNotes transformation as well.
            sourceDiff.Notes.Add(new HitNote
            {
                Column = 3,
                StartTime = ChartTime.FromMilliseconds(1600),
                EndTime = ChartTime.FromMilliseconds(2100),
                Duration = TimeSpan.FromMilliseconds(500),
                TypeString = "hold"
            });
            sourceDiff.Summarize();

            var keybinds = VsrgKeybindMap.CreateDefault(8, scratchMask, ScratchSide.Left);
            var activeModIds = new List<string>();
            if ((flags & VsrgModFlags.Mirror) != 0) activeModIds.Add(VsrgModIds.Mirror);
            if ((flags & VsrgModFlags.Random) != 0) activeModIds.Add(VsrgModIds.Random);
            if ((flags & VsrgModFlags.NoLongNotes) != 0) activeModIds.Add(VsrgModIds.NoLongNotes);
            if ((flags & VsrgModFlags.NoMines) != 0) activeModIds.Add(VsrgModIds.NoMines);

            var liveScores = new ScoreProcessor();
            var recorder = new ReplayRecorder();
            var liveMode = new VsrgGameMode(skinManager, samples, liveScores);
            liveMode.BeginSession(new GameModeSessionConfig
            {
                Set = set,
                Difficulty = sourceDiff,
                PlaybackRate = 1.0,
                JudgeLevel = JudgeLevels.Standard,
                ActiveModIds = activeModIds,
                VsrgModFlags = flags,
                RandomSeed = randomSeed,
                VsrgRulesetId = rulesetId,
                KeybindMap = keybinds,
                ReplayRecorder = recorder,
                RecordReplay = true
            });

            // Drive live play using the exact transformed ActiveDifficulty schedule as manual key events.
            var schedule = VsrgAutoplayEngine.GenerateSchedule(liveMode.ActiveDifficulty!.Notes);
            int idx = 0;
            for (double t = 0.0; t <= 2600.0; t += 10.0)
            {
                long ticks = InputTiming.MillisecondsToTicks(t);
                while (idx < schedule.Count && schedule[idx].ChartTicks <= ticks)
                {
                    var act = schedule[idx++];
                    Key key = keybinds.GetBinding(act.Column).PrimaryKey;
                    if (act.IsPress)
                        liveMode.HandleKeyDown(key, repeat: false, act.ChartTicks, t);
                    else
                        liveMode.HandleKeyUp(key, act.ChartTicks, t, t);
                }
                liveMode.Update(t, 10.0);
            }

            OrtrReplay? replay = liveMode.Finish(2600.0, wallClockMs: 4000.0);
            VsrgJudgeSummary liveSummary = liveMode.GetCurrentSummary()!;
            Assert.That(replay, Is.Not.Null);
            if ((flags & VsrgModFlags.Random) != 0)
            {
                Assert.That(replay!.Mods, Does.Contain(VsrgChartTransforms.FormatRandomModId(randomSeed)));
                Assert.That(replay.Mods, Does.Not.Contain(VsrgModIds.Random));
            }

            using var ms = new MemoryStream();
            OrtrPackage.Write(ms, replay!);
            ms.Position = 0;
            OrtrReadResult decoded = OrtrPackage.Read(ms);
            Assert.That(decoded.Warnings, Is.Empty);

            // Rejudge and PlayEvaluator directly against the UNTRANSFORMED sourceDiff!
            var (rejudged, rejudgeRes) = OrtrPackage.RejudgeVsrg(decoded.Replay, sourceDiff);
            Assert.That(rejudgeRes.MatchesStoredResults, Is.True, rejudgeRes.MismatchDetail);
            AssertBitExactSummary(liveSummary, rejudged, "Live vs Rejudge on untransformed source");

            var eval = PlayEvaluator.EvaluateDetailed(
                decoded.Replay, "Replays/2026-12/mod-parity.ortr", decoded.ReplaySha256, 1024, 0, set, sourceDiff);
            Assert.That(eval.Rejudged, Is.True);
            Assert.That(eval.MatchesStoredResults, Is.True, eval.MismatchDetail);
            Assert.That(eval.Record.Score, Is.EqualTo(liveSummary.Score));
            Assert.That(eval.Record.AccuracyE5, Is.EqualTo(liveSummary.AccuracyE5));

            // ReplayPlayer + VsrgGameMode against UNTRANSFORMED sourceDiff using parsed mod options
            VsrgChartTransforms.TryParseFromMods(decoded.Replay.Mods, out var parsedTransform);
            var replayScores = new ScoreProcessor();
            var replayMode = new VsrgGameMode(skinManager, samples, replayScores);
            var player = new ReplayPlayer(decoded.Replay);
            replayMode.BeginSession(new GameModeSessionConfig
            {
                Set = set,
                Difficulty = sourceDiff,
                PlaybackRate = player.PlaybackRate,
                VsrgModFlags = VsrgGameMode.ToModFlags(parsedTransform),
                RandomSeed = parsedTransform.RandomSeed,
                VsrgRulesetId = decoded.Replay.Ruleset,
                ReplayPlayer = player
            });
            StepMode(replayMode, 0.0, 2600.0, fps: 60.0);
            replayMode.Finish(2600.0, wallClockMs: 4000.0);

            AssertBitExactSummary(rejudged, replayMode.GetCurrentSummary()!, "ReplayPlayer vs Rejudge on untransformed source");
        }

        [Test]
        public void ReplayPlayer_VsrgPauseSliceAtEndOfEventStream_ResumesImmediatelyAndAllowsAdvance()
        {
            var (set, diff) = BuildTestChart(keyCount: 4, scratchMask: 0UL);
            // Replay has a single press+release inside a pause slice [0, 2) and NO events after the pause.
            var replay = new OrtrReplay
            {
                MajorVersion = 2,
                MinorVersion = 0,
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = Convert.FromHexString(diff.ChartHash!),
                Ruleset = OrtrReplay.RulesetVsrgContinuous,
                RulesVersion = 1,
                KeyCount = 4,
                RatePermille = 1000,
                Events = new List<OrtrEvent>
                {
                    new(InputTiming.MillisecondsToTicks(500), 0, OrtrEventKind.Press),
                    new(InputTiming.MillisecondsToTicks(560), 0, OrtrEventKind.Release)
                },
                Pauses = new List<OrtrPause>
                {
                    new(InputTiming.MillisecondsToTicks(480), 300, StartEventIndex: 0, EndEventIndex: 2)
                }
            };

            var player = new ReplayPlayer(replay);
            int pauseCalls = 0;
            int resumeCalls = 0;
            int advanceCalls = 0;

            player.AdvanceTo(
                600.0,
                (_, _, _) => { },
                onPause: _ => pauseCalls++,
                onResume: _ => resumeCalls++,
                onAdvance: _ => advanceCalls++);

            Assert.That(pauseCalls, Is.EqualTo(1));
            Assert.That(resumeCalls, Is.EqualTo(1), "Pause slice must close immediately after its final event.");
            Assert.That(advanceCalls, Is.EqualTo(1), "onAdvance must not be suppressed once the pause slice has closed.");

            // Subsequent frame with no more events must continue invoking onAdvance so notes expire visually.
            player.AdvanceTo(
                1500.0,
                (_, _, _) => { },
                onPause: _ => pauseCalls++,
                onResume: _ => resumeCalls++,
                onAdvance: _ => advanceCalls++);
            Assert.That(advanceCalls, Is.EqualTo(2));
        }

        [Test]
        public void ScoreHUDDrawable_VsrgSummaryOverride_ReflectsExactScoreAccuracyAndMineComboReset()
        {
            var (set, diff) = BuildTestChart(keyCount: 4, scratchMask: 0UL);
            var keybinds = VsrgKeybindMap.CreateDefault(4, 0UL, ScratchSide.Left);
            var scores = new ScoreProcessor();
            var mode = new VsrgGameMode(skinManager, samples, scores);

            mode.BeginSession(new GameModeSessionConfig
            {
                Set = set,
                Difficulty = diff,
                PlaybackRate = 1.0,
                JudgeLevel = JudgeLevels.Standard,
                VsrgRulesetId = OrtrReplay.RulesetVsrgContinuous,
                KeybindMap = keybinds
            });

            // Hit tap 0 (500ms) and tap 1 (800ms) -> combo 2, score > 0
            mode.HandleKeyDown(keybinds.GetBinding(0).PrimaryKey, false, InputTiming.MillisecondsToTicks(500), 500);
            mode.HandleKeyUp(keybinds.GetBinding(0).PrimaryKey, InputTiming.MillisecondsToTicks(540), 540, 540);
            mode.HandleKeyDown(keybinds.GetBinding(1).PrimaryKey, false, InputTiming.MillisecondsToTicks(800), 800);
            mode.HandleKeyUp(keybinds.GetBinding(1).PrimaryKey, InputTiming.MillisecondsToTicks(840), 840, 840);
            mode.Update(900, 16);

            var hud = mode.VsrgPlayfield.ScoreHUD;
            var preMine = mode.GetCurrentSummary()!;
            Assert.That(hud.DisplayedCombo, Is.EqualTo(2));
            Assert.That(hud.DisplayedScore, Is.EqualTo(preMine.Score));
            Assert.That(hud.DisplayedAccuracy, Is.EqualTo(preMine.AccuracyPercent).Within(1e-6));

            // Intentionally hit the mine on column 3 at 1600ms -> VSRG summary combo resets to 0
            mode.HandleKeyDown(keybinds.GetBinding(3).PrimaryKey, false, InputTiming.MillisecondsToTicks(1600), 1600);
            mode.HandleKeyUp(keybinds.GetBinding(3).PrimaryKey, InputTiming.MillisecondsToTicks(1640), 1640, 1640);
            mode.Update(1650, 16);

            var postMine = mode.GetCurrentSummary()!;
            Assert.That(postMine.MineHits, Is.EqualTo(1));
            Assert.That(postMine.Combo, Is.EqualTo(0));
            Assert.That(hud.DisplayedCombo, Is.EqualTo(0), "ScoreHUD combo must match VsrgJudgeSummary (0) after mine hit.");
            Assert.That(hud.DisplayedScore, Is.EqualTo(postMine.Score));
            Assert.That(hud.DisplayedAccuracy, Is.EqualTo(postMine.AccuracyPercent).Within(1e-6));

            // Clearing override returns ScoreHUD to reading ScoreProcessor directly (Typing behavior)
            mode.Flush();
            Assert.That(hud.DisplayedScore, Is.EqualTo(scores.Score));
            Assert.That(hud.DisplayedCombo, Is.EqualTo(scores.Combo));
        }

        [Test]
        public void VsrgGameMode_TimedOdReplayWithNonUnitWindowScale_ResolvesScaledReleaseWindowsBitExact()
        {
            var (set, diff) = BuildTestChart(keyCount: 4, scratchMask: 0UL);
            const double customScale = 0.5; // Tighter 0.5x windows -> release windows also tighten by 0.5x!
            var keybinds = VsrgKeybindMap.CreateDefault(4, 0UL, ScratchSide.Left);

            // Live play with Timed OD + WindowScale = 0.5; release hold 2 (1200..2100ms) 32ms late (2132ms).
            // At OD 7, default release Perfect is (64 - 21) * 1.5 = 64.5ms (so 32ms would be Perfect at scale 1.0),
            // whereas at scale 0.5, release Perfect is 21.5 * 1.5 = 32.25ms and Marvelous is 8 * 1.5 = 12ms;
            // releasing 40ms late falls outside 0.5x Perfect (becomes Great) while inside 1.0x Perfect!
            var liveScores = new ScoreProcessor();
            var recorder = new ReplayRecorder();
            var liveMode = new VsrgGameMode(skinManager, samples, liveScores);
            liveMode.BeginSession(new GameModeSessionConfig
            {
                Set = set,
                Difficulty = diff,
                PlaybackRate = 1.0,
                WindowScale = customScale,
                VsrgRulesetId = OrtrReplay.RulesetVsrgTimedOd,
                KeybindMap = keybinds,
                ReplayRecorder = recorder,
                RecordReplay = true
            });

            // Hit hold on column 2 at 1200ms and release 40ms late (2140ms)
            Key col2Key = keybinds.GetBinding(2).PrimaryKey;
            liveMode.HandleKeyDown(col2Key, false, InputTiming.MillisecondsToTicks(1200), 1200);
            liveMode.Update(1600, 16);
            liveMode.HandleKeyUp(col2Key, InputTiming.MillisecondsToTicks(2140), 2140, 2140);
            StepMode(liveMode, 2200, 3800, fps: 60.0);

            OrtrReplay? replay = liveMode.Finish(3800, 5000);
            VsrgJudgeSummary liveSummary = liveMode.GetCurrentSummary()!;
            Assert.That(replay, Is.Not.Null);
            Assert.That(liveSummary.Great, Is.EqualTo(1), "40ms late release must judge Great under 0.5x Timed-OD release windows.");

            var (rejudged, rejudgeRes) = OrtrPackage.RejudgeVsrg(replay!, diff);
            Assert.That(rejudgeRes.MatchesStoredResults, Is.True, rejudgeRes.MismatchDetail);
            AssertBitExactSummary(liveSummary, rejudged, "Timed-OD 0.5x scale Live vs Rejudge");

            // Play back via ReplayPlayer + VsrgGameMode (without passing WindowScale explicitly in config)
            var replayScores = new ScoreProcessor();
            var replayMode = new VsrgGameMode(skinManager, samples, replayScores);
            var player = new ReplayPlayer(replay!);
            replayMode.BeginSession(new GameModeSessionConfig
            {
                Set = set,
                Difficulty = diff,
                PlaybackRate = player.PlaybackRate,
                VsrgRulesetId = replay!.Ruleset,
                ReplayPlayer = player
            });
            StepMode(replayMode, 0, 3800, fps: 60.0);
            replayMode.Finish(3800, 5000);

            Assert.That(replayMode.ActiveConfig!.WindowScale, Is.EqualTo(customScale).Within(0.01));
            AssertBitExactSummary(rejudged, replayMode.GetCurrentSummary()!, "Timed-OD 0.5x scale ReplayPlayer vs Rejudge");
        }

        [Test]
        public void TypingGameMode_WrapsPlayfieldAndAutoplayWithZeroBehavioralChange()
        {
            var scores = new ScoreProcessor { JudgeLevel = JudgeLevels.Standard };
            using var pf = new PlayfieldDrawable(skinManager, samples, scores);
            var auto = new AutoplayEngine(pf, null!, scores);
            var recorder = new ReplayRecorder();
            var mode = new TypingGameMode(pf, auto, scores, recorder);

            var diff = new BeatmapDifficulty
            {
                Name = "TypingCheck",
                Mode = GameMode.Typing,
                OverallDifficulty = 6.0,
                IsLoaded = true,
                ChartHash = new string('a', 64),
                Notes = new List<HitNote>
                {
                    new() { Key = "F", StartTime = ChartTime.FromMilliseconds(500), TypeString = "tap" },
                    new() { Key = "J", StartTime = ChartTime.FromMilliseconds(900), TypeString = "tap" }
                }
            };
            diff.Summarize();

            mode.BeginSession(new GameModeSessionConfig
            {
                Difficulty = diff,
                IsAutoplay = true,
                JudgeLevel = JudgeLevels.Standard
            });

            Assert.That(mode.Mode, Is.EqualTo(GameMode.Typing));
            Assert.That(mode.IsAutoplay, Is.True);
            mode.Playfield.UpdateLayout(1280, 720);
            for (double t = 0.0; t <= 1500.0; t += 16.0)
                mode.Update(t, 16.0);
            mode.Finish(1500.0, 2000.0);

            Assert.That(scores.CountMarvelous, Is.EqualTo(2));
            Assert.That(scores.CountMiss, Is.EqualTo(0));
        }

        // ---------------------------------------------------------------- Helpers

        private static void StepMode(VsrgGameMode mode, double startMs, double endMs, double fps)
        {
            double dt = 1000.0 / fps;
            for (double t = startMs; t <= endMs; t += dt)
                mode.Update(t, dt);
        }

        private static void AssertBitExactSummary(VsrgJudgeSummary expected, VsrgJudgeSummary actual, string context)
        {
            Assert.That(actual.Score, Is.EqualTo(expected.Score), $"{context}: Score");
            Assert.That(actual.AccuracyE5, Is.EqualTo(expected.AccuracyE5), $"{context}: AccuracyE5");
            Assert.That(actual.MaxCombo, Is.EqualTo(expected.MaxCombo), $"{context}: MaxCombo");
            Assert.That(actual.Marvelous, Is.EqualTo(expected.Marvelous), $"{context}: Marvelous");
            Assert.That(actual.Perfect, Is.EqualTo(expected.Perfect), $"{context}: Perfect");
            Assert.That(actual.Great, Is.EqualTo(expected.Great), $"{context}: Great");
            Assert.That(actual.Good, Is.EqualTo(expected.Good), $"{context}: Good");
            Assert.That(actual.Bad, Is.EqualTo(expected.Bad), $"{context}: Bad");
            Assert.That(actual.Miss, Is.EqualTo(expected.Miss), $"{context}: Miss");
            Assert.That(actual.MineHits, Is.EqualTo(expected.MineHits), $"{context}: MineHits");
            Assert.That(actual.HoldDrops, Is.EqualTo(expected.HoldDrops), $"{context}: HoldDrops");
        }

        private static (BeatmapSet Set, BeatmapDifficulty Diff) BuildTestChart(int keyCount, ulong scratchMask)
        {
            var diff = new BeatmapDifficulty
            {
                DiffId = "vsrg-test-1",
                Name = $"{keyCount}K Test",
                Mode = GameMode.Vsrg,
                KeyCount = keyCount,
                ScratchMask = scratchMask,
                OverallDifficulty = 7.0,
                IsLoaded = true,
                ChartHash = new string('c', 64),
                TimingPoints = new List<TimingPoint> { new() { Time = ChartTime.FromMilliseconds(0), Bpm = 150.0 } },
                Notes = new List<HitNote>
                {
                    new() { Column = 0, StartTime = ChartTime.FromMilliseconds(500), EndTime = ChartTime.FromMilliseconds(500), TypeString = "tap" },
                    new() { Column = 1, StartTime = ChartTime.FromMilliseconds(800), EndTime = ChartTime.FromMilliseconds(800), TypeString = "tap" },
                    new() { Column = 2, StartTime = ChartTime.FromMilliseconds(1200), EndTime = ChartTime.FromMilliseconds(2100), Duration = TimeSpan.FromMilliseconds(900), TypeString = "hold" },
                    new() { Column = 3, StartTime = ChartTime.FromMilliseconds(1600), EndTime = ChartTime.FromMilliseconds(1600), TypeString = "mine" },
                    new() { Column = 0, StartTime = ChartTime.FromMilliseconds(2400), EndTime = ChartTime.FromMilliseconds(3100), Duration = TimeSpan.FromMilliseconds(700), TypeString = "hold" },
                    new() { Column = 3, StartTime = ChartTime.FromMilliseconds(3400), EndTime = ChartTime.FromMilliseconds(3400), TypeString = "tap" }
                }
            };
            var set = new BeatmapSet
            {
                Meta = new BeatmapMeta { MapsetId = "vsrg-set-1", SongName = "Pulse Grid", ArtistName = "OpenRT" },
                Difficulties = new List<BeatmapDifficulty> { diff }
            };
            diff.ParentSet = set;
            diff.Summarize();
            return (set, diff);
        }

        private static (BeatmapSet Set, BeatmapDifficulty Diff) Build8KScratchChart(ulong scratchMask)
        {
            var diff = new BeatmapDifficulty
            {
                DiffId = "vsrg-8k-scratch",
                Name = "7K+1 Scratch",
                Mode = GameMode.Vsrg,
                KeyCount = 8,
                ScratchMask = scratchMask,
                OverallDifficulty = 7.5,
                IsLoaded = true,
                ChartHash = new string('e', 64),
                TimingPoints = new List<TimingPoint> { new() { Time = ChartTime.FromMilliseconds(0), Bpm = 160.0 } },
                Notes = new List<HitNote>
                {
                    new() { Column = 0, StartTime = ChartTime.FromMilliseconds(500), EndTime = ChartTime.FromMilliseconds(500), TypeString = "tap" },
                    new() { Column = 0, StartTime = ChartTime.FromMilliseconds(700), EndTime = ChartTime.FromMilliseconds(700), TypeString = "tap" },
                    new() { Column = 1, StartTime = ChartTime.FromMilliseconds(1000), EndTime = ChartTime.FromMilliseconds(1000), TypeString = "tap" },
                    new() { Column = 4, StartTime = ChartTime.FromMilliseconds(1150), EndTime = ChartTime.FromMilliseconds(1150), TypeString = "mine" },
                    new() { Column = 7, StartTime = ChartTime.FromMilliseconds(1300), EndTime = ChartTime.FromMilliseconds(1300), TypeString = "tap" }
                }
            };
            var set = new BeatmapSet
            {
                Meta = new BeatmapMeta { MapsetId = "vsrg-8k-set", SongName = "Turntable Test", ArtistName = "OpenRT" },
                Difficulties = new List<BeatmapDifficulty> { diff }
            };
            diff.ParentSet = set;
            diff.Summarize();
            return (set, diff);
        }

        private static List<(long RawTicks, Key Key, bool IsPress)> BuildManualInputsForChart(
            BeatmapDifficulty diff,
            VsrgKeybindMap keybinds,
            int audioOffsetMs,
            double rate)
        {
            // Shift raw press times by audioOffset * rate so judged error sits within the hit window,
            // plus small varied offsets (-14ms, +26ms, etc.) to exercise non-zero UR and varied judgments.
            double offsetShiftMs = audioOffsetMs * rate;
            double[] offsets = { -8.0, 28.0, -14.0, 12.0, 35.0 };
            int offIdx = 0;

            var list = new List<(long RawTicks, Key Key, bool IsPress)>();
            for (int i = 0; i < diff.Notes.Count; i++)
            {
                HitNote n = diff.Notes[i];
                if (n.Type == NoteType.Mine) continue;

                Key key = keybinds.GetBinding(n.Column).PrimaryKey;
                double errMs = offsets[offIdx++ % offsets.Length] * rate;
                double pressMs = n.StartTime.TotalMilliseconds + offsetShiftMs + errMs;
                long pressTicks = InputTiming.MillisecondsToTicks(pressMs);

                if (n.Type == NoteType.Hold && i == 4)
                {
                    // Intentionally drop and relight this hold (2400..3100ms): drop at 2620ms, relight at 2760ms, release at 3100ms
                    list.Add((pressTicks, key, true));
                    list.Add((InputTiming.MillisecondsToTicks(2620.0 + offsetShiftMs), key, false));
                    list.Add((InputTiming.MillisecondsToTicks(2760.0 + offsetShiftMs), key, true));
                    list.Add((InputTiming.MillisecondsToTicks(3100.0 + offsetShiftMs), key, false));
                }
                else if (n.Type == NoteType.Hold)
                {
                    list.Add((pressTicks, key, true));
                    list.Add((InputTiming.MillisecondsToTicks(n.EffectiveEndTime.TotalMilliseconds + offsetShiftMs + 10.0 * rate), key, false));
                }
                else
                {
                    list.Add((pressTicks, key, true));
                    list.Add((InputTiming.MillisecondsToTicks(pressMs + 55.0), key, false));
                }
            }

            list.Sort((a, b) => a.RawTicks.CompareTo(b.RawTicks));
            return list;
        }
    }
}
