using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Recording;
using OpenRT.Gameplay.Replay;
using OpenRT.Gameplay.Scoring;
using OpenRT.Input;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Timing;
using Veldrid;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// Rhythm Judge in lane modes: what a play earns, that the play, its replay and the library agree to the tick, and that a
    /// stricter level of R7 to R13 judges the same inputs the same notes, never better.
    /// </summary>
    [TestFixture]
    public class RhythmJudgeLaneJudgeTests
    {
        private const long Ms = 10_000;
        private const long Full = RhythmJudgeRules.FullPoints;

        // What a press at the edge of R7's Good window is worth, the most a release after a break earns there.
        private const long AfterBreakCap = 591_958;

        private string root = "";
        private SkinManager skins = null!;

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-rhythm-judge-lanes-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            skins = new SkinManager(Path.Combine(root, "Skins"));
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private static IVsrgRuleset RhythmJudge()
        {
            Assert.That(VsrgRulesetRegistry.TryGet(OrtrReplay.RulesetRhythmJudgeLanes, out IVsrgRuleset ruleset), Is.True);
            return ruleset;
        }

        private static VsrgNoteEntry Tap(int index, double ms, byte column = 0) =>
            new(index, column, NoteType.Tap, Ticks(ms), Ticks(ms));

        private static VsrgNoteEntry Hold(int index, double startMs, double endMs, byte column = 0) =>
            new(index, column, NoteType.Hold, Ticks(startMs), Ticks(endMs));

        private static VsrgNoteEntry Mine(int index, double ms, byte column = 0) =>
            new(index, column, NoteType.Mine, Ticks(ms), Ticks(ms));

        private static long Ticks(double ms) => (long)Math.Round(ms * Ms);

        private static IVsrgJudgeSession Session(VsrgNoteEntry[] notes, double releaseOffsetMs = 0) =>
            RhythmJudge().CreateSession(notes, new VsrgJudgeConfig(4) { ReleaseOffsetTicks = Ticks(releaseOffsetMs) });

        private static void Press(IVsrgJudgeSession session, double ms, byte column = 0) => session.Press(column, Ticks(ms));

        private static void Release(IVsrgJudgeSession session, double ms, byte column = 0) => session.Release(column, Ticks(ms));

        private static (int Note, HitResult Result, bool Release)[] Results(VsrgJudgeSummary summary) =>
            summary.Events.Select(e => (e.NoteIndex, e.Judgement, e.IsRelease)).ToArray();

        [Test]
        public void AnExactHoldIsTwoResultsAndTheTopGrade()
        {
            IVsrgJudgeSession session = Session(new[] { Hold(0, 1000, 2000) });
            Press(session, 1000);
            Release(session, 2000);
            VsrgJudgeSummary summary = session.Finish();

            Assert.That(Results(summary), Is.EqualTo(new[] { (0, HitResult.Marvelous, false), (0, HitResult.Marvelous, true) }));
            Assert.That(summary.TotalJudged, Is.EqualTo(2));
            Assert.That(summary.MaxCombo, Is.EqualTo(2));
            Assert.That(summary.AccuracyE5, Is.EqualTo(Full));
            Assert.That(summary.Score, Is.EqualTo(1_000_000));
        }

        [Test]
        public void AReleaseIsJudgedByItsOwnWindowsAndWorthByTheMillisecond()
        {
            IVsrgJudgeSession session = Session(new[] { Hold(0, 1000, 2000) });
            Press(session, 1000);
            Release(session, 2029.26);
            VsrgJudgeSummary summary = session.Finish();

            Assert.That(summary.Events[1].Judgement, Is.EqualTo(HitResult.Perfect), "a release is Marvelous up to 29.25 ms");
            Assert.That(summary.AccuracyE5, Is.EqualTo((Full + RhythmJudgeRules.ReleasePoints(292_600, 7, 1000)) / 2));
        }

        [Test]
        public void TheAccuracyIsTheMeanRoundedDown()
        {
            IVsrgJudgeSession session = Session(new[] { Tap(0, 1000), Tap(1, 2000), Tap(2, 3000) });
            foreach (double ms in new[] { 1000.0, 2000, 3000.0001 })
            {
                Press(session, ms);
                Release(session, ms + 20);
            }

            Assert.That(session.Finish().AccuracyE5, Is.EqualTo(Full - 1));
        }

        [Test]
        public void AHoldLetGoAndPressedAgainShowsBadAndEarnsNoMoreThanAGoodEdgePress()
        {
            IVsrgJudgeSession session = Session(new[] { Hold(0, 1000, 2000) });
            Press(session, 1000);
            Release(session, 1300);
            Assert.That(session.GetCurrentSummary().Combo, Is.Zero, "letting go early breaks the combo");
            Press(session, 1400);
            Release(session, 2000);
            VsrgJudgeSummary summary = session.Finish();

            Assert.That(Results(summary), Is.EqualTo(new[] { (0, HitResult.Marvelous, false), (0, HitResult.Bad, true) }));
            Assert.That(summary.HoldDrops, Is.EqualTo(1));
            Assert.That(summary.Combo, Is.EqualTo(1));
            Assert.That(summary.AccuracyE5, Is.EqualTo((Full + AfterBreakCap) / 2));

            // Half by judgment and half by worth: (100 % + 100 %) and (15 % + 5.91958 %) of twice two results.
            Assert.That(summary.Score, Is.EqualTo(552_299));
        }

        [Test]
        public void AHoldLetGoForGoodMissesWhereItsReleaseWindowEnds()
        {
            IVsrgJudgeSession session = Session(new[] { Hold(0, 1000, 2000) });
            Press(session, 1000);
            Release(session, 1300);
            session.AdvanceTo(Ticks(2204.75));
            Assert.That(session.GetCurrentSummary().Miss, Is.Zero);
            session.AdvanceTo(Ticks(2204.75) + 1);
            VsrgJudgeSummary summary = session.Finish();

            Assert.That(Results(summary), Is.EqualTo(new[] { (0, HitResult.Marvelous, false), (0, HitResult.Miss, true) }));
            Assert.That(summary.Events[1].ChartTicks, Is.EqualTo(Ticks(2204.75)));
            Assert.That(summary.AccuracyE5, Is.EqualTo(Full / 2));
        }

        [Test]
        public void AHoldHeldTooLongMisses()
        {
            IVsrgJudgeSession session = Session(new[] { Hold(0, 1000, 2000) });
            Press(session, 1000);
            Release(session, 2500);
            VsrgJudgeSummary summary = session.Finish();

            Assert.That(Results(summary), Is.EqualTo(new[] { (0, HitResult.Marvelous, false), (0, HitResult.Miss, true) }));
            Assert.That(summary.Combo, Is.Zero);
        }

        [Test]
        public void AMissedPressLeavesTheReleaseBadAtBest()
        {
            IVsrgJudgeSession session = Session(new[] { Hold(0, 1000, 2000) });
            Press(session, 1400);
            Release(session, 2000);
            VsrgJudgeSummary summary = session.Finish();

            Assert.That(Results(summary), Is.EqualTo(new[] { (0, HitResult.Miss, false), (0, HitResult.Bad, true) }));
            Assert.That(summary.AccuracyE5, Is.EqualTo(AfterBreakCap / 2));
        }

        [Test]
        public void AHoldNeverPressedIsTwoMisses()
        {
            VsrgJudgeSummary summary = Session(new[] { Hold(0, 1000, 2000) }).Finish();

            Assert.That(Results(summary), Is.EqualTo(new[] { (0, HitResult.Miss, false), (0, HitResult.Miss, true) }));
            Assert.That(summary.AccuracyE5, Is.Zero);
            Assert.That(summary.Score, Is.Zero);
        }

        // The press is missed at 1124.5, and the hold can be taken up until 136.5 ms past its end.
        [TestCase(1186.5, HitResult.Bad)]
        [TestCase(1186.5001, HitResult.Miss)]
        public void AMissedShortHoldCanBeTakenUpUntilShortlyAfterItsEnd(double press, HitResult release)
        {
            IVsrgJudgeSession session = Session(new[] { Hold(0, 1000, 1050) });
            Press(session, press);
            Release(session, 1210);
            VsrgJudgeSummary summary = session.Finish();

            Assert.That(Results(summary), Is.EqualTo(new[] { (0, HitResult.Miss, false), (0, release, true) }));
        }

        [Test]
        public void APressTakesTheEarlierNoteBeforeTheHoldRightAfterIt()
        {
            IVsrgJudgeSession session = Session(new[] { Tap(0, 1000), Hold(1, 1080, 1600) });
            Press(session, 1050);
            Release(session, 1060);
            Press(session, 1080);
            Release(session, 1600);
            VsrgJudgeSummary summary = session.Finish();

            Assert.That(Results(summary), Is.EqualTo(new[]
            {
                (0, HitResult.Great, false), (1, HitResult.Marvelous, false), (1, HitResult.Marvelous, true)
            }));
        }

        [Test]
        public void ANoteInsideAHoldOfItsLaneIsMissedByAPlayerWhoHolds()
        {
            IVsrgJudgeSession session = Session(new[] { Hold(0, 1000, 2000), Tap(1, 1500) });
            Press(session, 1000);
            Release(session, 2000);
            VsrgJudgeSummary summary = session.Finish();

            Assert.That(Results(summary), Is.EqualTo(new[]
            {
                (0, HitResult.Marvelous, false), (1, HitResult.Miss, false), (0, HitResult.Marvelous, true)
            }));
        }

        [Test]
        public void ANoteInsideAHoldOfItsLaneEndsTheTimeToTakeTheHoldUp()
        {
            IVsrgJudgeSession session = Session(new[] { Hold(0, 1000, 2000), Tap(1, 1500) });
            Press(session, 1000);
            Release(session, 1480);
            Press(session, 1500);
            Release(session, 1560);
            Press(session, 1700);
            Release(session, 2000);
            VsrgJudgeSummary summary = session.Finish();

            Assert.That(Results(summary), Is.EqualTo(new[]
            {
                (0, HitResult.Marvelous, false), (1, HitResult.Marvelous, false), (0, HitResult.Miss, true)
            }));
        }

        [Test]
        public void TheReleaseOffsetMovesTheMomentAReleaseIsExact()
        {
            IVsrgJudgeSession session = Session(new[] { Hold(0, 1000, 2000) }, releaseOffsetMs: 40);
            Press(session, 1000);
            Release(session, 2040);
            VsrgJudgeSummary summary = session.Finish();

            Assert.That(summary.Events[1].ErrorTicks, Is.Zero);
            Assert.That(summary.AccuracyE5, Is.EqualTo(Full));
        }

        [Test]
        public void AKeyLetGoInAPauseAndPressedRightAfterKeepsItsHold()
        {
            IVsrgJudgeSession session = Session(new[] { Hold(0, 1000, 2000) });
            Press(session, 1000);
            session.Pause(Ticks(1500));
            Release(session, 1500);
            session.Resume(Ticks(1500));
            Press(session, 1600);
            Release(session, 2000);
            VsrgJudgeSummary summary = session.Finish();

            Assert.That(Results(summary), Is.EqualTo(new[] { (0, HitResult.Marvelous, false), (0, HitResult.Marvelous, true) }));
            Assert.That(summary.HoldDrops, Is.Zero);
        }

        [Test]
        public void AKeyLetGoInAPauseNearTheEndIsAReleaseAtThePause()
        {
            IVsrgJudgeSession session = Session(new[] { Hold(0, 1000, 2000) });
            Press(session, 1000);
            session.Pause(Ticks(1900));
            Release(session, 1900);
            session.Resume(Ticks(1900));
            session.AdvanceTo(Ticks(2500));
            VsrgJudgeSummary summary = session.Finish();

            Assert.That(Results(summary), Is.EqualTo(new[] { (0, HitResult.Marvelous, false), (0, HitResult.Great, true) }));
            Assert.That(summary.Events[1].ErrorTicks, Is.EqualTo(Ticks(-100)));
        }

        // Taps at 1000, which is skipped, and 1100 with a mine between them or just before the second.
        [TestCase(1060, 1055, 0)]
        [TestCase(1060, 1075, 2)]
        [TestCase(1090, 1075, 1)]
        public void OnlyAMineStillAheadTakesAPressFromTheNewerNote(double mine, double press, int hit)
        {
            IVsrgJudgeSession session = Session(new[] { Tap(0, 1000), Mine(1, mine), Tap(2, 1100) });
            Press(session, press);
            Assert.That(Enumerable.Range(0, 3).Where(session.IsNoteJudged), Is.EqualTo(new[] { hit }));
        }

        [Test]
        public void APassedMineDoesNotProtectFromTheNextOne()
        {
            IVsrgJudgeSession session = Session(new[] { Tap(0, 1000), Mine(1, 1060), Mine(2, 1090), Tap(3, 1100) });
            Press(session, 1075);
            Assert.That(Enumerable.Range(0, 4).Where(session.IsNoteJudged), Is.EqualTo(new[] { 2 }));
        }

        [Test]
        public void AMineCostsThreeAndAHalfHitsAndAddsNoResult()
        {
            VsrgNoteEntry[] notes =
            {
                Tap(0, 500), Tap(1, 1000), Mine(2, 1500), Tap(3, 2000), Tap(4, 2500), Tap(5, 3000)
            };
            IVsrgJudgeSession session = Session(notes);
            foreach (double ms in new[] { 500.0, 1000, 1500, 2000, 2500, 3000 })
            {
                Press(session, ms);
                Release(session, ms + 20);
            }
            VsrgJudgeSummary summary = session.Finish();

            Assert.That(summary.MineHits, Is.EqualTo(1));
            Assert.That(summary.Miss, Is.Zero);
            Assert.That(summary.AccuracyE5, Is.EqualTo(3 * Full / 10), "five exact hits less three and a half, over five");
            Assert.That(summary.Score, Is.EqualTo(900_000), "half a result less of five");
            Assert.That(summary.MaxCombo, Is.EqualTo(3));
        }

        [Test]
        public void AMineAloneLeavesNoAccuracy()
        {
            IVsrgJudgeSession session = Session(new[] { Mine(0, 500) });
            Press(session, 500);

            Assert.That(session.Finish().AccuracyE5, Is.Zero);
        }

        [Test]
        public void OnlyTheLevelAndTheSpeedSetTheWindows()
        {
            var config = new VsrgJudgeConfig(4, ratePermille: 1500, overallDifficulty: 10, judgeLevel: 9, windowScale: 3.0)
            {
                RhythmJudgeLevel = 3
            };

            Assert.That(RhythmJudge().WindowsFor(config), Is.EqualTo(RhythmJudgeRules.PressWindows(3, 1500)));
        }

        [TestCase(95.0, 0L, "SS")]
        [TestCase(94.995, 0L, "SS")]
        [TestCase(95.0, 1L, "S")]
        [TestCase(100.0, 0L, "SS")]
        [TestCase(94.99, 0L, "A")]
        [TestCase(90.0, 3L, "A")]
        [TestCase(89.99, 0L, "B")]
        [TestCase(80.0, 0L, "B")]
        [TestCase(79.99, 0L, "C")]
        [TestCase(70.0, 0L, "C")]
        [TestCase(69.99, 0L, "D")]
        [TestCase(0.0, 9L, "D")]
        [TestCase(double.NaN, 0L, "D")]
        public void RhythmJudgeHasItsOwnGrades(double accuracy, long belowPerfect, string grade)
        {
            Assert.That(RhythmJudgeRules.GradeOf(accuracy, belowPerfect), Is.EqualTo(grade));
        }

        [Test]
        public void AtAnotherSpeedAndLevelResultsCountInRealTime()
        {
            // R13 at 1.5 times speed: a press is Marvelous up to 11.625 chart ms, a release Great up to 92.8125. The release
            // offset leaves a release at 1990 judged 70 ms early.
            IVsrgJudgeSession session = RhythmJudge().CreateSession(
                new[] { Hold(0, 1000, 2000) },
                new VsrgJudgeConfig(4, ratePermille: 1500) { RhythmJudgeLevel = 13, ReleaseOffsetTicks = Ticks(60) });
            Press(session, 1015);
            Release(session, 1990);
            VsrgJudgeSummary summary = session.Finish();

            Assert.That(Results(summary), Is.EqualTo(new[] { (0, HitResult.Perfect, false), (0, HitResult.Great, true) }));

            // 10 real ms on R13's curve are 20 on R7's: 9,806,098. The release is 46.67 real ms off, 56.75 on the press
            // curve of R7: 6,581,112.
            Assert.That(summary.AccuracyE5, Is.EqualTo((9_806_098 + 6_581_112) / 2));
            Assert.That(summary.Score, Is.EqualTo(809_680));
        }

        // A hundred taps, one every 200 ms, and a mine between the last two, played exactly but for the fault named.
        [TestCase(false, false, "SS", 10_000_000L)]
        [TestCase(true, false, "S", 9_650_000L)]
        [TestCase(false, true, "S", 9_900_000L)]
        public void TheGradeOfALanePlayIsTheSameLiveStoredAndWithoutItsChart(bool hitMine, bool missNote, string grade, long accuracy)
        {
            var notes = Enumerable.Range(0, 100).Select(i => Note(0, 1000 + 200 * i, 0, "tap")).ToList();
            notes.Add(Note(1, 1000 + 200 * 99 - 100, 0, "mine"));
            (BeatmapSet set, BeatmapDifficulty chart) = Charted(notes, 1000);
            var mode = new VsrgGameMode(skins, new RecordingSamplePlayer(), new ScoreProcessor());
            mode.BeginSession(new GameModeSessionConfig
            {
                Set = set,
                Difficulty = chart,
                VsrgRulesetId = OrtrReplay.RulesetRhythmJudgeLanes,
                ReplayRecorder = new ReplayRecorder(),
                RecordReplay = true
            });
            for (int i = 0; i < 100; i++)
            {
                double at = 1000 + 200 * i;
                if (hitMine && i == 99)
                {
                    mode.HandleColumnPress(1, Ticks(at - 100));
                    mode.HandleColumnRelease(1, Ticks(at - 90));
                }
                if (missNote && i == 50) continue;
                mode.HandleColumnPress(0, Ticks(at));
                mode.HandleColumnRelease(0, Ticks(at + 20));
            }
            OrtrReplay replay = Reread(mode.Finish(22_000, 22_000)!);
            var live = mode.BuildPlayResult(null, "", hasReplay: true, judgeLabel: null, alternateR7: null,
                isR7Selected: false, canExport: null, canWatchReplay: false, primaryActionLabel: "", replayPath: null,
                playerName: null, avatarPath: null, avatarWriteTicks: 0);

            Assert.That(mode.GetCurrentSummary()!.AccuracyE5, Is.EqualTo(accuracy));
            Assert.That(live.Grade, Is.EqualTo(grade), "on the results screen");
            Assert.That(replay.Results!.MineHits, Is.EqualTo(hitMine ? 1UL : (ulong?)null));
            Assert.That(PlayEvaluator.Evaluate(replay, "Replays/p.ortr", new string('0', 64), 0, 0, set, chart).Grade,
                Is.EqualTo(grade), "judged again from the chart");
            Assert.That(PlayEvaluator.Evaluate(replay, "Replays/p.ortr", new string('0', 64), 0, 0).Grade,
                Is.EqualTo(grade), "without the chart");
        }

        [Test]
        public void ARecorderRefusesARhythmJudgePlayWithoutALevel()
        {
            (BeatmapSet set, BeatmapDifficulty chart) = Chart(1);

            Assert.That(
                () => new ReplayRecorder().Start(set, chart, OrtrReplay.RulesetRhythmJudgeLanes, 4, 0UL, RhythmJudgeRules.PressWindows(7, 1000),
                    1.0, 0, 0, 0),
                Throws.ArgumentNullException.With.Message.StartsWith("ERR_REPLAY_RECORDER_RHYTHM_JUDGE_LEVEL_MISSING"));
        }

        [TestCase(1, 0.75)]
        [TestCase(7, 1.0)]
        [TestCase(13, 1.5)]
        public void AutoplayMissesNothing(int level, double rate)
        {
            (BeatmapSet set, BeatmapDifficulty chart) = Chart(3);
            var mode = new VsrgGameMode(skins, new RecordingSamplePlayer(), new ScoreProcessor());
            mode.BeginSession(new GameModeSessionConfig
            {
                Set = set,
                Difficulty = chart,
                PlaybackRate = rate,
                AudioOffsetMs = 80,
                ReleaseOffsetMs = 60,
                IsAutoplay = true,
                RhythmJudgeLevel = level,
                VsrgRulesetId = OrtrReplay.RulesetRhythmJudgeLanes
            });
            double end = chart.Notes.Max(n => n.EffectiveEndTime.TotalMilliseconds) + 1000;
            for (double t = -500; t <= end; t += 8)
                mode.Update(t, 8);
            mode.Finish(end, end);
            VsrgJudgeSummary summary = mode.GetCurrentSummary()!;

            int results = chart.Notes.Sum(n => n.Type == NoteType.Mine ? 0 : n.Type == NoteType.Hold ? 2 : 1);
            Assert.That(chart.Notes.Count(n => n.Type == NoteType.Hold), Is.GreaterThan(5));
            Assert.That(summary.Miss, Is.Zero);
            Assert.That(summary.MineHits, Is.Zero);
            Assert.That(summary.Marvelous, Is.EqualTo(results));
            Assert.That(summary.AccuracyE5, Is.EqualTo(Full));
        }

        [Test]
        public void TheResultsScreenAndTheTimingBarTimePressesOnly()
        {
            (BeatmapSet set, BeatmapDifficulty chart) = OneHold();
            var scores = new ScoreProcessor();
            var mode = new VsrgGameMode(skins, new RecordingSamplePlayer(), scores);
            mode.BeginSession(new GameModeSessionConfig
            {
                Set = set,
                Difficulty = chart,
                RhythmJudgeLevel = 9,
                VsrgRulesetId = OrtrReplay.RulesetRhythmJudgeLanes
            });
            Assert.That(scores.TickWindows, Is.EqualTo(RhythmJudgeRules.PressWindows(9, 1000)), "the timing bar shows the level's windows");
            Assert.That(scores.ActiveRhythmJudgeLevel, Is.EqualTo(9));

            mode.HandleColumnPress(0, Ticks(1010));
            mode.HandleColumnRelease(0, Ticks(1900));
            Assert.That(scores.Judgments.Select(j => j.IsRelease), Is.EqualTo(new[] { false, true }));
            Assert.That(mode.VsrgPlayfield.URBar.TickCount, Is.EqualTo(1), "a release has no place on the bar");
            var result = mode.BuildPlayResult(null, "", hasReplay: false, judgeLabel: null, alternateR7: null,
                isR7Selected: false, canExport: null, canWatchReplay: false, primaryActionLabel: "", replayPath: null,
                playerName: null, avatarPath: null, avatarWriteTicks: 0);

            Assert.That(result.HitErrors, Is.EqualTo(new[] { 10.0 }));
            Assert.That(mode.GetCurrentSummary()!.MeanErrorMs, Is.EqualTo(10.0).Within(1e-9));
            Assert.That(mode.GetCurrentSummary()!.UnstableRate, Is.Zero);
        }

        [TestCase(7, 1.0, 0)]
        [TestCase(7, 0.75, 45)]
        [TestCase(11, 1.5, 70)]
        [TestCase(2, 1.5, 25)]
        public void ThePlayItsReplayAndTheLibraryAgreeToTheTick(int level, double rate, int releaseOffsetMs)
        {
            int drops = 0, afterBreak = 0, releaseMisses = 0, mines = 0, pauses = 0, focusLosses = 0;
            for (int seed = 1; seed <= 25; seed++)
            {
                Play play = PlayLive(seed, level, rate, releaseOffsetMs);
                pauses += play.Replay.Pauses.Count;
                focusLosses += play.FocusLosses;
                drops += play.Summary.HoldDrops;
                mines += play.Summary.MineHits;
                releaseMisses += play.Summary.Events.Count(e => e.IsRelease && e.Judgement == HitResult.Miss);
                afterBreak += play.Summary.Events.Count(e => e.IsRelease && e.Judgement == HitResult.Bad);

                OrtrReplay read = Reread(play.Replay);
                Assert.That(read.RhythmJudgeLevel, Is.EqualTo(level));
                Assert.That(read.MinorVersion, Is.EqualTo(OrtrPackage.RhythmJudgeMinorVersion));

                var (rejudged, check) = OrtrPackage.RejudgeVsrg(read, play.Chart);
                Assert.That(check.MatchesStoredResults, Is.True, $"seed {seed}: {check.MismatchDetail}");
                AssertSame(play.Summary, rejudged, $"seed {seed}: judged again");

                foreach (double frameMs in new[] { 3.0, 41.0 })
                    AssertSame(play.Summary, Watch(read, play.Set, play.Chart, frameMs), $"seed {seed}: watched in {frameMs} ms frames");

                PlayEvaluation stored = PlayEvaluator.EvaluateDetailed(
                    read, "Replays/rhythm-judge.ortr", new string('0', 64), 0, 0, play.Set, play.Chart);
                Assert.That(stored.Rejudged, Is.True);
                Assert.That(stored.MatchesStoredResults, Is.True, stored.MismatchDetail);
                Assert.That(stored.Record.Score, Is.EqualTo(play.Summary.Score));
                Assert.That(stored.Record.AccuracyE5, Is.EqualTo(play.Summary.AccuracyE5));
                Assert.That(stored.Record.MaxCombo, Is.EqualTo(play.Summary.MaxCombo));
                Assert.That(stored.Record.Miss, Is.EqualTo(play.Summary.Miss));
                Assert.That(stored.Record.JudgeLevel, Is.Null);
                Assert.That(stored.Record.Grade, Is.EqualTo(RhythmJudgeRules.GradeOf(play.Summary.AccuracyPercent,
                    play.Summary.Great + play.Summary.Good + play.Summary.Bad + play.Summary.Miss + play.Summary.MineHits)));
                Assert.That(stored.HitErrorsMs, Has.Count.EqualTo(play.Summary.Events.Count(
                    e => !e.IsRelease && !e.IsMineHit && e.Judgement != HitResult.Miss)));
            }

            // The plays are worth something only if they reach every way a hold can go.
            Assert.That(new[] { drops, afterBreak, releaseMisses, mines, pauses, focusLosses }, Has.All.GreaterThan(5));
        }

        [TestCase(1.0, 0)]
        [TestCase(0.75, 45)]
        [TestCase(1.5, 70)]
        public void FromR7UpAStricterLevelHitsTheSameNotesAndNeverJudgesBetter(double rate, int releaseOffsetMs)
        {
            for (int seed = 1; seed <= 25; seed++)
            {
                Play play = PlayLive(seed, 7, rate, releaseOffsetMs);
                VsrgJudgeSummary easier = play.Summary;
                for (int level = 8; level <= RhythmJudgeRules.MaxLevel; level++)
                {
                    VsrgJudgeSummary stricter = OrtrPackage.RejudgeVsrg(AtLevel(play.Replay, level), play.Chart).Summary;
                    string context = $"seed {seed}, R{level}";

                    Assert.That(stricter.Events.Select(Where), Is.EqualTo(easier.Events.Select(Where)), context);
                    for (int i = 0; i < easier.Events.Count; i++)
                    {
                        Assert.That((int)stricter.Events[i].Judgement, Is.LessThanOrEqualTo((int)easier.Events[i].Judgement),
                            $"{context}, result {i}");
                    }

                    Assert.That(stricter.AccuracyE5, Is.LessThanOrEqualTo(easier.AccuracyE5), context);
                    Assert.That(stricter.Score, Is.LessThanOrEqualTo(easier.Score), context);
                    Assert.That(stricter.Miss, Is.EqualTo(easier.Miss), context);
                    Assert.That(stricter.MaxCombo, Is.EqualTo(easier.MaxCombo), context);
                    easier = stricter;
                }
                Assert.That(easier.AccuracyE5, Is.LessThan(play.Summary.AccuracyE5), $"seed {seed}: R13 earns less than R7");
            }
        }

        // Everything about a result but its judgment, save whether it is a miss.
        private static (int, byte, bool, bool, bool, long, long) Where(VsrgJudgeEvent e) =>
            (e.NoteIndex, e.Column, e.IsRelease, e.IsMineHit, e.Judgement == HitResult.Miss, e.ErrorTicks, e.ChartTicks);

        private static void AssertSame(VsrgJudgeSummary expected, VsrgJudgeSummary actual, string context)
        {
            Assert.That(actual.Events, Is.EqualTo(expected.Events), context);
            Assert.That(
                (actual.Score, actual.AccuracyE5, actual.Combo, actual.MaxCombo, actual.MineHits, actual.HoldDrops, actual.TotalJudged),
                Is.EqualTo((expected.Score, expected.AccuracyE5, expected.Combo, expected.MaxCombo, expected.MineHits, expected.HoldDrops, expected.TotalJudged)),
                context);
            Assert.That((actual.MeanErrorMs, actual.UnstableRate), Is.EqualTo((expected.MeanErrorMs, expected.UnstableRate)), context);
        }

        private static OrtrReplay Reread(OrtrReplay replay)
        {
            using var package = new MemoryStream();
            OrtrPackage.Write(package, replay);
            package.Position = 0;
            return OrtrPackage.Read(package).Replay;
        }

        private static OrtrReplay AtLevel(OrtrReplay replay, int level)
        {
            OrtrReplay copy = Reread(replay);
            TickJudgeWindows press = RhythmJudgeRules.PressWindows(level, (int)copy.RatePermille);
            TickJudgeWindows release = RhythmJudgeRules.ReleaseWindows(level, (int)copy.RatePermille);
            copy.RhythmJudgeLevel = level;
            copy.WindowsTicks = new[] { press.Marvelous, press.Perfect, press.Great, press.Good, press.Bad, press.Miss };
            copy.ReleaseWindowsTicks = new[] { release.Marvelous, release.Perfect, release.Great, release.Good, release.Bad, release.Miss };
            copy.Results = null;
            return copy;
        }

        private VsrgJudgeSummary Watch(OrtrReplay replay, BeatmapSet set, BeatmapDifficulty chart, double frameMs)
        {
            var mode = new VsrgGameMode(skins, new RecordingSamplePlayer(), new ScoreProcessor());
            var player = new ReplayPlayer(replay);
            mode.BeginSession(new GameModeSessionConfig
            {
                Set = set,
                Difficulty = chart,
                PlaybackRate = player.PlaybackRate,
                // The replay's own level judges it, not the one that is set now.
                RhythmJudgeLevel = RhythmJudgeRules.MaxLevel,
                ReplayPlayer = player
            });
            double end = chart.Notes.Max(n => n.EffectiveEndTime.TotalMilliseconds) + 1500;
            for (double t = -800; t <= end; t += frameMs)
                mode.Update(t, frameMs);
            mode.Finish(end, end);
            return mode.GetCurrentSummary()!;
        }

        private sealed record Play(
            BeatmapSet Set,
            BeatmapDifficulty Chart,
            OrtrReplay Replay,
            VsrgJudgeSummary Summary,
            int FocusLosses);

        private enum Act
        {
            Down,
            Up,
            PauseAndLetGo,
            FocusLoss
        }

        private readonly record struct Input(double Ms, Act Act, byte Column);

        // A made-up play of the chart of this seed, driven through the game mode the way key presses drive it: taps and
        // holds hit early and late, holds broken, taken up again or let go too late, mines, pauses and lost focus.
        private Play PlayLive(int seed, int level, double rate, int releaseOffsetMs)
        {
            (BeatmapSet set, BeatmapDifficulty chart) = Chart(seed);
            var random = new Random(seed * 7919);
            const int audioOffsetMs = 12;

            // Offsets and errors are real milliseconds; the chart clock runs rate times as fast.
            double pressShift = audioOffsetMs * rate;
            double releaseShift = (audioOffsetMs + releaseOffsetMs) * rate;
            double Error() => (random.NextDouble() * 2 - 1) * (random.Next(10) switch { < 5 => 30, < 8 => 110, < 9 => 200, _ => 450 }) * rate;

            var inputs = new List<Input>();
            foreach (HitNote note in chart.Notes)
            {
                bool mine = note.Type == NoteType.Mine;
                if (random.Next(100) < (mine ? 40 : 6)) continue;

                double start = note.StartTime.TotalMilliseconds;
                double press = start + pressShift + (mine ? 0 : Error());
                byte column = note.Column;
                inputs.Add(new Input(press, Act.Down, column));
                if (note.Type != NoteType.Hold)
                {
                    inputs.Add(new Input(press + 15 + random.Next(50), Act.Up, column));
                    continue;
                }

                double end = note.EffectiveEndTime.TotalMilliseconds;
                double release = Math.Max(press + 1, end + releaseShift + Error());
                switch (random.Next(10))
                {
                    case 0:
                        release = press + 1 + (end - start) * random.NextDouble() * 0.4;
                        break;
                    case 1:
                    case 2:
                        double up = press + 1 + Math.Max(1, end - press) * random.NextDouble() * 0.5;
                        inputs.Add(new Input(up, Act.Up, column));
                        inputs.Add(new Input(up + 5 + random.Next(90), Act.Down, column));
                        release = Math.Max(release, up + 120);
                        break;
                    case 3:
                        release = end + releaseShift + (250 + random.Next(200)) * rate;
                        break;
                    case 4:
                        double paused = press + 1 + Math.Max(1, end - press) * random.NextDouble() * 0.95;
                        inputs.Add(new Input(paused, Act.PauseAndLetGo, column));
                        if (random.Next(2) == 0)
                            inputs.Add(new Input(paused + 5 + random.Next(80), Act.Down, column));
                        break;
                    case 5:
                        double lost = press + 1 + Math.Max(1, end - press) * random.NextDouble() * 0.9;
                        inputs.Add(new Input(lost, Act.FocusLoss, column));
                        if (random.Next(3) > 0)
                            inputs.Add(new Input(lost + 20 + random.Next(150), Act.Down, column));
                        break;
                }
                inputs.Add(new Input(release, Act.Up, column));
            }
            // In the order they happen; OrderBy keeps the order of two inputs of one moment.
            inputs = inputs.OrderBy(i => i.Ms).ToList();

            var recorder = new ReplayRecorder();
            var mode = new VsrgGameMode(skins, new RecordingSamplePlayer(), new ScoreProcessor());
            VsrgKeybindMap keys = VsrgKeybindMap.CreateDefault(4, 0UL, ScratchSide.Left);
            mode.BeginSession(new GameModeSessionConfig
            {
                Set = set,
                Difficulty = chart,
                PlaybackRate = rate,
                AudioOffsetMs = audioOffsetMs,
                ReleaseOffsetMs = releaseOffsetMs,
                RhythmJudgeLevel = level,
                VsrgRulesetId = OrtrReplay.RulesetRhythmJudgeLanes,
                KeybindMap = keys,
                ReplayRecorder = recorder,
                RecordReplay = true
            });

            int next = 0;
            int focusLosses = 0;
            double wallClock = 0;
            double finish = chart.Notes.Max(n => n.EffectiveEndTime.TotalMilliseconds) + 1500;
            for (double t = -800; t <= finish; t += 8)
            {
                long frame = Ticks(t);
                while (next < inputs.Count && Ticks(inputs[next].Ms) <= frame)
                {
                    Input input = inputs[next++];
                    long at = Ticks(input.Ms);
                    Key key = keys.GetBinding(input.Column).PrimaryKey;
                    switch (input.Act)
                    {
                        case Act.Down:
                            mode.HandleKeyDown(key, repeat: false, at, input.Ms);
                            break;
                        case Act.Up:
                            mode.HandleKeyUp(key, at, input.Ms, input.Ms);
                            break;
                        case Act.PauseAndLetGo:
                            mode.Pause(at, input.Ms, wallClock);
                            mode.HandleKeyUp(key, at, input.Ms, input.Ms);
                            wallClock += 500;
                            mode.Resume(wallClock);
                            break;
                        default:
                            focusLosses++;
                            mode.HandleReleaseAll(at, input.Ms, input.Ms);
                            break;
                    }
                }
                mode.Update(t, 8);
            }

            OrtrReplay replay = mode.Finish(finish, wallClock + finish)!;
            Assert.That(replay, Is.Not.Null);
            return new Play(set, chart, replay, mode.GetCurrentSummary()!, focusLosses);
        }

        [Test]
        public void FastLanesAreJudgedTheSameLiveWatchedAndJudgedAgainAsTheRuleSays()
        {
            for (int seed = 1; seed <= 20; seed++)
            {
                var random = new Random(seed * 31);
                var notes = new List<HitNote>();
                var presses = new SortedSet<double>[4];
                for (int c = 0; c < 4; c++) presses[c] = new SortedSet<double>();
                double time = 400;
                for (int i = 0; i < 200; i++)
                {
                    time += 5 + random.Next(25);
                    byte column = (byte)random.Next(4);
                    notes.Add(Note(column, time, 0, random.Next(5) == 0 ? "mine" : "tap"));
                    if (random.Next(6) > 0) presses[column].Add(time + random.Next(-130, 131));
                }
                (BeatmapSet set, BeatmapDifficulty chart) = Charted(notes, seed);

                var mode = new VsrgGameMode(skins, new RecordingSamplePlayer(), new ScoreProcessor());
                mode.BeginSession(new GameModeSessionConfig
                {
                    Set = set,
                    Difficulty = chart,
                    VsrgRulesetId = OrtrReplay.RulesetRhythmJudgeLanes,
                    ReplayRecorder = new ReplayRecorder(),
                    RecordReplay = true
                });
                var inputs = new List<(double Ms, byte Column, bool Down)>();
                for (byte c = 0; c < 4; c++)
                {
                    foreach (double ms in presses[c])
                    {
                        inputs.Add((ms, c, true));
                        inputs.Add((ms + 0.5, c, false));
                    }
                }
                foreach (var input in inputs.OrderBy(x => x.Ms))
                {
                    if (input.Down) mode.HandleColumnPress(input.Column, Ticks(input.Ms));
                    else mode.HandleColumnRelease(input.Column, Ticks(input.Ms));
                }
                double end = time + 1500;
                OrtrReplay replay = Reread(mode.Finish(end, end)!);
                VsrgJudgeSummary live = mode.GetCurrentSummary()!;

                for (byte c = 0; c < 4; c++)
                {
                    int[] lane = Enumerable.Range(0, notes.Count).Where(i => notes[i].Column == c).ToArray();
                    var expected = ClosestNoteRule.Judge(
                        lane.Select(i => notes[i].StartTime.Ticks).ToArray(),
                        presses[c].Select(Ticks).ToArray(),
                        RhythmJudgeRules.PressWindows(7, 1000),
                        RhythmJudgeRules.NoteSwitch,
                        Enumerable.Range(0, lane.Length).Where(i => notes[lane[i]].Type == NoteType.Mine).ToHashSet());
                    Assert.That(
                        live.Events.Where(x => x.Column == c).ToDictionary(x => x.NoteIndex, x => (x.Judgement, x.ErrorTicks)),
                        Is.EquivalentTo(expected.ToDictionary(x => lane[x.Key], x => x.Value)), $"seed {seed}, lane {c}");
                }
                AssertSame(live, OrtrPackage.RejudgeVsrg(replay, chart).Summary, $"seed {seed}: judged again");
                AssertSame(live, Watch(replay, set, chart, 17.0), $"seed {seed}: watched");
            }
        }

        private static (BeatmapSet Set, BeatmapDifficulty Chart) Chart(int seed)
        {
            var random = new Random(seed);
            var notes = new List<HitNote>();
            var freeAt = new double[4];
            double time = 400;
            for (int i = 0; i < 80; i++)
            {
                time += 30 + random.Next(150);
                byte column = (byte)random.Next(4);
                // Now and then the next note of a lane starts where its hold ends.
                if (random.Next(8) == 0 && freeAt[column] > time) time = freeAt[column];
                if (time < freeAt[column]) continue;

                int pick = random.Next(10);
                bool hold = pick >= 5 && pick < 9;
                double length = hold ? 40 + random.Next(700) : 0;
                notes.Add(Note(column, time, length, hold ? "hold" : pick == 9 ? "mine" : "tap"));
                freeAt[column] = time + length + (hold ? 0 : 1);
            }
            return Charted(notes, seed);
        }

        private static (BeatmapSet Set, BeatmapDifficulty Chart) OneHold() =>
            Charted(new List<HitNote> { Note(0, 1000, 1000, "hold") }, 0);

        private static HitNote Note(byte column, double ms, double lengthMs, string type) => new()
        {
            Column = column,
            StartTime = ChartTime.FromMilliseconds(ms),
            EndTime = ChartTime.FromMilliseconds(ms + lengthMs),
            Duration = TimeSpan.FromMilliseconds(lengthMs),
            TypeString = type
        };

        private static (BeatmapSet Set, BeatmapDifficulty Chart) Charted(List<HitNote> notes, int seed)
        {
            var chart = new BeatmapDifficulty
            {
                DiffId = "rhythm-judge-" + seed.ToString(CultureInfo.InvariantCulture),
                Name = "4K",
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                OverallDifficulty = 8.0,
                IsLoaded = true,
                ChartHash = new string('d', 64),
                TimingPoints = new List<TimingPoint> { new() { Time = ChartTime.FromMilliseconds(0), Bpm = 150.0 } },
                Notes = notes
            };
            var set = new BeatmapSet
            {
                Meta = new BeatmapMeta { MapsetId = "rhythm-judge-set", SongName = "Test Song", ArtistName = "OpenRT" },
                Difficulties = new List<BeatmapDifficulty> { chart }
            };
            chart.ParentSet = set;
            chart.Summarize();
            return (set, chart);
        }
    }
}
