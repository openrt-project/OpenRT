using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Gameplay.Typing;
using OpenRT.Skinning;
using OpenRT.Timing;

namespace OpenRT.Tests.Gameplay
{
    [TestFixture]
    public class TickJudgeTests
    {
        private static readonly TickJudgeWindows DefaultWindows = new(
            Marvelous: 195_000,
            Perfect: 495_000,
            Great: 825_000,
            Good: 1_125_000,
            Bad: 1_365_000,
            Miss: 1_735_000);

        [Test]
        public void WorkedExampleFromOrtrSpecProducesExactScoreAccuracyComboAndCounts()
        {
            var notes = new[]
            {
                new TickJudgeNote(11_900_000, 12_780_000, FormatKeys.FromRhythmTyper("d"), IsHold: true),
                new TickJudgeNote(18_520_000, 18_520_000, FormatKeys.FromRhythmTyper("k"), IsHold: false)
            };

            var keyEvents = new[]
            {
                new TickJudgeKeyEvent(12_000_000, 12, IsRelease: false),
                new TickJudgeKeyEvent(12_800_000, 12, IsRelease: true),
                new TickJudgeKeyEvent(18_500_000, 17, IsRelease: false),
                new TickJudgeKeyEvent(19_010_000, 17, IsRelease: true)
            };

            var summary = TickJudge.Rejudge(
                notes,
                Array.Empty<TickJudgeTypingSection>(),
                DefaultWindows,
                ratePermille: 1000,
                audioOffsetMs: 12,
                releaseOffsetMs: 0,
                keyEvents);

            Assert.That(summary.Marvelous, Is.EqualTo(2));
            Assert.That(summary.Perfect, Is.EqualTo(0));
            Assert.That(summary.Great, Is.EqualTo(0));
            Assert.That(summary.Good, Is.EqualTo(0));
            Assert.That(summary.Bad, Is.EqualTo(0));
            Assert.That(summary.Miss, Is.EqualTo(0));
            Assert.That(summary.Score, Is.EqualTo(656));
            Assert.That(summary.AccuracyE5, Is.EqualTo(9_993_970));
            Assert.That(summary.MaxCombo, Is.EqualTo(2));
        }

        [Test]
        public void ScoreDeltaUsesExactIntegerFloorDivisionAcrossAllTiersAndCombos()
        {
            Assert.That(TickJudge.ScoreDelta(HitResult.Marvelous, 1), Is.EqualTo(320));
            Assert.That(TickJudge.ScoreDelta(HitResult.Marvelous, 2), Is.EqualTo(336));
            Assert.That(TickJudge.ScoreDelta(HitResult.Marvelous, 21), Is.EqualTo(640));
            Assert.That(TickJudge.ScoreDelta(HitResult.Perfect, 2), Is.EqualTo(315));
            Assert.That(TickJudge.ScoreDelta(HitResult.Great, 4), Is.EqualTo(230));
            Assert.That(TickJudge.ScoreDelta(HitResult.Good, 3), Is.EqualTo(110));
            Assert.That(TickJudge.ScoreDelta(HitResult.Bad, 2), Is.EqualTo(52));
            Assert.That(TickJudge.ScoreDelta(HitResult.Bad, 3), Is.EqualTo(55));
            Assert.That(TickJudge.ScoreDelta(HitResult.Miss, 10), Is.EqualTo(0));
            Assert.That(TickJudge.ScoreDelta(HitResult.None, 5), Is.EqualTo(0));

            var processor = new ScoreProcessor();
            processor.ApplyJudgment(HitResult.Bad, 130.0, 100, "A");
            processor.ApplyJudgment(HitResult.Bad, 120.0, 200, "A");
            processor.ApplyJudgment(HitResult.Marvelous, 2.0, 300, "A");
            Assert.That(processor.Score, Is.EqualTo(50 + 52 + (320 + (320 * 2) / 20)));
            double ts = TimingAccuracy.ScaleOf(processor.TickWindows, 1000);
            double pts = TimingAccuracy.HitPoints(130.0, ts) + TimingAccuracy.HitPoints(120.0, ts) + TimingAccuracy.HitPoints(2.0, ts);
            Assert.That(processor.AccuracyE5, Is.EqualTo(TimingAccuracy.AccuracyE5FromPoints(pts, 3)));
        }

        [Test]
        public void ComputeTierAccuracyE5ReturnsFullAccuracyForZeroTotalAndRoundsHalfTiesUp()
        {
            Assert.That(TickJudge.ComputeTierAccuracyE5(0, 0, 0, 0, 0, 0), Is.EqualTo(10_000_000));

            // 3 Bad + 125 Miss: points = 150, total = 128 => 200000*150 / (6*128) = 39062.5 -> 39063.
            Assert.That(TickJudge.ComputeTierAccuracyE5(0, 0, 0, 0, 3, 125), Is.EqualTo(39_063));
            // 1 Marvelous + 255 Miss: points = 300, total = 256 => 39062.5 -> 39063.
            Assert.That(TickJudge.ComputeTierAccuracyE5(1, 0, 0, 0, 0, 255), Is.EqualTo(39_063));
            // 1 Marvelous + 2 Miss => 3333333.333... -> 3333333; 2 Marvelous + 1 Miss => 6666666.666... -> 6666667.
            Assert.That(TickJudge.ComputeTierAccuracyE5(1, 0, 0, 0, 0, 2), Is.EqualTo(3_333_333));
            Assert.That(TickJudge.ComputeTierAccuracyE5(2, 0, 0, 0, 0, 1), Is.EqualTo(6_666_667));
        }

        [Test]
        public void SimultaneousExpirationsBreakTiesInTypingNoteSuspendedHoldOrder()
        {
            const long missWindow = 1_000_000;
            const long sharedExpiry = 20_000_000;
            var windows = new TickJudgeWindows(100_000, 200_000, 400_000, 600_000, 800_000, missWindow);

            byte holdKey = FormatKeys.FromRhythmTyper("d");
            byte tapKey = FormatKeys.FromRhythmTyper("k");
            var notes = new[]
            {
                new TickJudgeNote(10_000_000, 30_000_000, holdKey, IsHold: true),
                new TickJudgeNote(sharedExpiry - missWindow, sharedExpiry - missWindow, tapKey, IsHold: false)
            };
            var typing = new[]
            {
                new TickJudgeTypingSection(15_000_000, sharedExpiry, "abcd")
            };

            var log = new List<TickJudgeJudgment>();
            var judge = new TickJudge(notes, typing, windows, ratePermille: 1000, onJudgment: log.Add);

            // Hit hold (combo -> 1), then release while paused at sharedExpiry - missWindow so hold expiry equals sharedExpiry.
            Assert.That(judge.ProcessPress(10_000_000, holdKey).Status, Is.EqualTo(TickJudgePressStatus.Hit));
            judge.ProcessRelease(12_000_000, 12_000_000, holdKey, isPaused: true, pausedAtJudgedTicks: sharedExpiry - missWindow);

            // Type 3 of 4 characters -> Good on timeout (keeps combo alive before the note miss resets it).
            judge.ProcessTypingChar(16_000_000, 'a');
            judge.ProcessTypingChar(16_100_000, 'b');
            judge.ProcessTypingChar(16_200_000, 'c');

            // Advance strictly past sharedExpiry so all three expire in one sweep.
            judge.AdvanceTo(sharedExpiry + 1);

            Assert.That(log.Select(j => (j.Kind, j.Result)).ToArray(), Is.EqualTo(new[]
            {
                (TickJudgeJudgmentKind.NoteHit, HitResult.Marvelous),
                (TickJudgeJudgmentKind.TypingTimeout, HitResult.Good),
                (TickJudgeJudgmentKind.NoteMiss, HitResult.Miss),
                (TickJudgeJudgmentKind.SuspendedHoldMiss, HitResult.Miss)
            }));
            // Typing Good ran at combo 2 (100 + floor(100*1/20) = 105) before note miss reset combo to 0.
            Assert.That(judge.MaxCombo, Is.EqualTo(2));
            Assert.That(judge.Score, Is.EqualTo(320 + 105));
            Assert.That(judge.Combo, Is.EqualTo(0));
        }

        [Test]
        public void ExactDeadlinePressIsInclusiveWhileStrictlyPastDeadlineExpiresAsMiss()
        {
            byte keyD = FormatKeys.FromRhythmTyper("d");
            byte keyF = FormatKeys.FromRhythmTyper("f");
            byte keyJ = FormatKeys.FromRhythmTyper("j");
            var notes = new[]
            {
                new TickJudgeNote(10_000_000, 10_000_000, keyD, IsHold: false),
                new TickJudgeNote(20_000_000, 20_000_000, keyF, IsHold: false),
                new TickJudgeNote(30_000_000, 30_000_000, keyJ, IsHold: false)
            };

            var judge = new TickJudge(notes, Array.Empty<TickJudgeTypingSection>(), DefaultWindows, ratePermille: 1000);

            // Exact Bad boundary hits as Bad; exact Miss boundary hits as NoteHit(Miss); +1 tick past Miss expires first.
            var hitBad = judge.ProcessPress(10_000_000 + DefaultWindows.Bad, keyD);
            var hitMissBoundary = judge.ProcessPress(20_000_000 + DefaultWindows.Miss, keyF);
            var pastMiss = judge.ProcessPress(30_000_000 + DefaultWindows.Miss + 1, keyJ);

            Assert.That(hitBad, Is.EqualTo(new TickJudgePressOutcome(TickJudgePressStatus.Hit, 0, HitResult.Bad, DefaultWindows.Bad)));
            Assert.That(hitMissBoundary, Is.EqualTo(new TickJudgePressOutcome(TickJudgePressStatus.Hit, 1, HitResult.Miss, DefaultWindows.Miss)));
            Assert.That(pastMiss.Status, Is.EqualTo(TickJudgePressStatus.NoTarget));
            Assert.That(judge.CountBad, Is.EqualTo(1));
            Assert.That(judge.CountMiss, Is.EqualTo(2));
        }

        [Test]
        public void EqualRawTickProcessesTypingEntriesBeforeKeyEvents()
        {
            byte keyA = FormatKeys.FromRhythmTyper("a");
            byte keyS = FormatKeys.FromRhythmTyper("s");

            // Case 1: Typing completes the section at raw tick 15_000_000; press at the exact same raw tick hits the note.
            var notesComplete = new[] { new TickJudgeNote(15_000_000, 15_000_000, keyA, IsHold: false) };
            var sectionsComplete = new[] { new TickJudgeTypingSection(10_000_000, 20_000_000, "x") };
            var summaryComplete = TickJudge.Rejudge(
                notesComplete,
                sectionsComplete,
                DefaultWindows,
                ratePermille: 1000,
                audioOffsetMs: 0,
                releaseOffsetMs: 0,
                new[] { new TickJudgeKeyEvent(15_000_000, keyA, IsRelease: false) },
                new[] { new TickJudgeTypingEvent(15_000_000, TickJudge.TypingKindChar, 'x') });

            Assert.That(summaryComplete.Marvelous, Is.EqualTo(2));
            Assert.That(summaryComplete.Miss, Is.EqualTo(0));

            // Case 2: Free-typing toggle opens at raw tick 15_000_000; press at the exact same raw tick is suppressed.
            var notesToggle = new[] { new TickJudgeNote(15_000_000, 15_000_000, keyS, IsHold: false) };
            var summaryToggle = TickJudge.Rejudge(
                notesToggle,
                Array.Empty<TickJudgeTypingSection>(),
                DefaultWindows,
                ratePermille: 1000,
                audioOffsetMs: 0,
                releaseOffsetMs: 0,
                new[] { new TickJudgeKeyEvent(15_000_000, keyS, IsRelease: false) },
                new[] { new TickJudgeTypingEvent(15_000_000, TickJudge.TypingKindFreeToggle, 0) });

            Assert.That(summaryToggle.Marvelous, Is.EqualTo(0));
            Assert.That(summaryToggle.Miss, Is.EqualTo(1));
        }

        [Test]
        public void FreeTypingEnforcesRateScaledQuietWindowSuppressesNotesAndClosesOnNextSection()
        {
            const int ratePermille = 1500;
            // Quiet window at 1.5x is 500 * 1500 * 10 = 7_500_000 ticks (750 ms chart time).
            const long quietTicks = 7_500_000;
            Assert.That(InputTiming.FreeTypingQuietTicks(ratePermille), Is.EqualTo(quietTicks));

            byte keyA = FormatKeys.FromRhythmTyper("a");
            byte keyS = FormatKeys.FromRhythmTyper("s");
            var notes = new[]
            {
                new TickJudgeNote(20_000_000, 20_000_000, keyA, IsHold: false),
                new TickJudgeNote(30_000_000, 30_000_000, keyS, IsHold: false)
            };
            var sections = new[]
            {
                new TickJudgeTypingSection(10_000_000, 14_000_000, "a"),
                new TickJudgeTypingSection(25_000_000, 26_000_000, "b")
            };

            var judge = new TickJudge(notes, sections, DefaultWindows, ratePermille);
            Assert.That(judge.ProcessTypingChar(12_000_000, 'a').KeyResult, Is.EqualTo(TypingKeyResult.Completed));

            // One tick before quiet window ends: toggle fails; note at 20_000_000 is not suppressed yet.
            Assert.That(judge.ProcessFreeTypingToggle(12_000_000 + quietTicks - 1), Is.False);
            Assert.That(judge.FreeTypingOpen, Is.False);

            // At exact quiet window boundary: toggle opens free typing and suppresses note press at 20_000_000.
            Assert.That(judge.ProcessFreeTypingToggle(12_000_000 + quietTicks), Is.True);
            Assert.That(judge.FreeTypingOpen, Is.True);
            Assert.That(judge.ProcessPress(20_000_000, keyA).Status, Is.EqualTo(TickJudgePressStatus.SuppressedByTyping));

            // Next section starting at 25_000_000 auto-closes free typing; completing it lets later notes hit.
            judge.AdvanceTo(25_000_000);
            Assert.That(judge.FreeTypingOpen, Is.False);
            Assert.That(judge.ProcessTypingChar(25_100_000, 'b').KeyResult, Is.EqualTo(TypingKeyResult.Completed));
            Assert.That(judge.ProcessPress(30_000_000, keyS).Status, Is.EqualTo(TickJudgePressStatus.Hit));

            judge.DrainRemaining();
            Assert.That(judge.CountMarvelous, Is.EqualTo(3));
            Assert.That(judge.CountMiss, Is.EqualTo(1));
        }

        [Test]
        public void SuspendedHoldSupportsExactDeadlineResumeEarlyReleaseAndTimeoutExpiry()
        {
            const long missWindow = 1_000_000;
            var windows = new TickJudgeWindows(100_000, 200_000, 400_000, 600_000, 800_000, missWindow);
            byte keyD = FormatKeys.FromRhythmTyper("d");
            byte keyF = FormatKeys.FromRhythmTyper("f");
            byte keyJ = FormatKeys.FromRhythmTyper("j");
            byte keyK = FormatKeys.FromRhythmTyper("k");

            var notes = new[]
            {
                // Hold 0: paused at 15M, resumed on exact deadline 16M, released on exact tail window 19M -> no miss.
                new TickJudgeNote(10_000_000, 20_000_000, keyD, IsHold: true),
                // Hold 1: paused at 15M, resumed at 15.5M, then released early at 18_999_999 -> HoldEarlyRelease Miss.
                new TickJudgeNote(10_000_000, 20_000_000, keyF, IsHold: true),
                // Hold 2: paused at 15M (< end - miss = 19M), never resumed -> SuspendedHoldMiss on timeout.
                new TickJudgeNote(10_000_000, 20_000_000, keyJ, IsHold: true),
                // Hold 3: paused at 19M (== end - miss), never resumed -> expires cleanly with no miss.
                new TickJudgeNote(10_000_000, 20_000_000, keyK, IsHold: true)
            };

            var log = new List<TickJudgeJudgment>();
            var judge = new TickJudge(notes, Array.Empty<TickJudgeTypingSection>(), windows, ratePermille: 1000, onJudgment: log.Add);

            foreach (byte k in new[] { keyD, keyF, keyJ, keyK })
                Assert.That(judge.ProcessPress(10_000_000, k).Status, Is.EqualTo(TickJudgePressStatus.Hit));

            // Pause at 15M: release D, F, J while paused.
            Assert.That(judge.ProcessRelease(15_000_000, 15_000_000, keyD, isPaused: true, pausedAtJudgedTicks: 15_000_000).Single().Suspended, Is.True);
            Assert.That(judge.ProcessRelease(15_000_000, 15_000_000, keyF, isPaused: true, pausedAtJudgedTicks: 15_000_000).Single().Suspended, Is.True);
            Assert.That(judge.ProcessRelease(15_000_000, 15_000_000, keyJ, isPaused: true, pausedAtJudgedTicks: 15_000_000).Single().Suspended, Is.True);

            // Resume F at 15.5M, resume D at exact deadline 16.0M.
            Assert.That(judge.ProcessPress(15_500_000, keyF), Is.EqualTo(new TickJudgePressOutcome(TickJudgePressStatus.ResumedHold, 1, HitResult.None, 0)));
            Assert.That(judge.ProcessPress(16_000_000, keyD), Is.EqualTo(new TickJudgePressOutcome(TickJudgePressStatus.ResumedHold, 0, HitResult.None, 0)));

            // Advancing to 16_000_001 expires Hold 2 (J) with SuspendedHoldMiss.
            judge.AdvanceTo(16_000_001);
            Assert.That(log.Count(j => j.Kind == TickJudgeJudgmentKind.SuspendedHoldMiss && j.TargetIndex == 2), Is.EqualTo(1));

            // Early release F at 18_999_999 (< 20M - 1M) misses; release D at 19_000_000 (== 20M - 1M) succeeds.
            Assert.That(judge.ProcessRelease(18_999_999, keyF).Single().ReleasedWithMiss, Is.True);
            Assert.That(judge.ProcessRelease(19_000_000, keyD).Single().ReleasedWithMiss, Is.False);

            // Pause at 19M and release K while paused, then drain -> no miss for Hold 3.
            Assert.That(judge.ProcessRelease(19_000_000, 19_000_000, keyK, isPaused: true, pausedAtJudgedTicks: 19_000_000).Single().Suspended, Is.True);
            judge.DrainRemaining();

            Assert.That(judge.CountMarvelous, Is.EqualTo(4));
            Assert.That(judge.CountMiss, Is.EqualTo(2));
            Assert.That(log.Where(j => j.Result == HitResult.Miss).Select(j => (j.Kind, j.TargetIndex)).ToArray(), Is.EqualTo(new[]
            {
                (TickJudgeJudgmentKind.SuspendedHoldMiss, 2),
                (TickJudgeJudgmentKind.HoldEarlyRelease, 1)
            }));
        }

        [Test]
        public void EverythingJudgedRespectsNarrowerAndWiderReleaseWindowsOnRulesetZeroHolds()
        {
            byte holdKey = FormatKeys.FromRhythmTyper("d");
            var notes = new[] { new TickJudgeNote(10_000_000, 20_000_000, holdKey, IsHold: true) };
            var pressWindows = new TickJudgeWindows(100_000, 200_000, 400_000, 600_000, 800_000, 1_000_000);

            // Narrower release miss window (400k < 1M): EndTicks - ReleaseWindows.Miss = 19_600_000.
            var narrowerRelease = new TickJudgeWindows(100_000, 150_000, 200_000, 250_000, 300_000, 400_000);
            var narrowJudge = new TickJudge(notes, Array.Empty<TickJudgeTypingSection>(), pressWindows, ratePermille: 1000)
            {
                ReleaseWindows = narrowerRelease
            };
            Assert.That(narrowJudge.ProcessPress(10_000_000, holdKey).Status, Is.EqualTo(TickJudgePressStatus.Hit));
            narrowJudge.AdvanceTo(19_000_000);
            Assert.That(narrowJudge.EverythingJudged(19_000_000), Is.False, "press Miss boundary is still too early to release");
            narrowJudge.AdvanceTo(19_599_999);
            Assert.That(narrowJudge.EverythingJudged(19_599_999), Is.False);
            narrowJudge.AdvanceTo(19_600_000);
            Assert.That(narrowJudge.EverythingJudged(19_600_000), Is.True);
            Assert.That(narrowJudge.ProcessRelease(19_600_000, holdKey).Single().ReleasedWithMiss, Is.False);

            // Wider release miss window (2M > 1M): EndTicks - ReleaseWindows.Miss = 18_000_000.
            var widerRelease = new TickJudgeWindows(200_000, 400_000, 800_000, 1_200_000, 1_600_000, 2_000_000);
            var wideJudge = new TickJudge(notes, Array.Empty<TickJudgeTypingSection>(), pressWindows, ratePermille: 1000)
            {
                ReleaseWindows = widerRelease
            };
            Assert.That(wideJudge.ProcessPress(10_000_000, holdKey).Status, Is.EqualTo(TickJudgePressStatus.Hit));
            wideJudge.AdvanceTo(17_999_999);
            Assert.That(wideJudge.EverythingJudged(17_999_999), Is.False);
            wideJudge.AdvanceTo(18_000_000);
            Assert.That(wideJudge.EverythingJudged(18_000_000), Is.True, "wider release window already allows releasing without miss");
            Assert.That(wideJudge.ProcessRelease(18_000_000, holdKey).Single().ReleasedWithMiss, Is.False);
        }

        [Test]
        public void LivePlayfieldMatchesTickJudgeRejudgeExactlyOnMultiFeatureChart()
        {
            const int ratePermille = 1500;
            const int audioOffsetMs = 15;
            long pressOffset = InputTiming.PressOffsetTicks(audioOffsetMs, ratePermille);

            var scores = new ScoreProcessor { OverallDifficulty = 6.0, SpeedMultiplier = 1.5 };
            var samples = new RecordingSamplePlayer();
            using var playfield = new PlayfieldDrawable(new SkinManager("TestSkins"), samples, scores)
            {
                PlaybackRate = 1.5,
                JudgementOffsetMs = InputTiming.TicksToMilliseconds(pressOffset)
            };

            var chart = new BeatmapDifficulty { Name = "Parity" };
            chart.Notes.Add(new HitNote { Key = "A", StartTime = ChartTime.FromMilliseconds(1000), TypeString = "tap" });
            chart.Notes.Add(new HitNote { Key = "D", StartTime = ChartTime.FromMilliseconds(1500), EndTime = ChartTime.FromMilliseconds(3000), TypeString = "hold" });
            chart.Notes.Add(new HitNote { Key = "F", StartTime = ChartTime.FromMilliseconds(1600), EndTime = ChartTime.FromMilliseconds(3200), TypeString = "hold" });
            chart.Notes.Add(new HitNote { Key = "K", StartTime = ChartTime.FromMilliseconds(5100), TypeString = "tap" });
            chart.Notes.Add(new HitNote { Key = "L", StartTime = ChartTime.FromMilliseconds(6000), TypeString = "tap" });
            chart.Notes.Add(new HitNote { Key = ";", StartTime = ChartTime.FromMilliseconds(7800), TypeString = "tap" });
            chart.TypingSections.Add(new TypingSection { StartTime = ChartTime.FromMilliseconds(3500), EndTime = ChartTime.FromMilliseconds(5500), Text = "ok" });
            chart.TypingSections.Add(new TypingSection { StartTime = ChartTime.FromMilliseconds(6500), EndTime = ChartTime.FromMilliseconds(7500), Text = "abcd" });
            playfield.LoadDifficulty(chart);

            var keyEvents = new List<TickJudgeKeyEvent>();
            var typingEvents = new List<TickJudgeTypingEvent>();
            void Press(string k, double judgedMs)
            {
                playfield.HandleKeyDown(k, judgedMs);
                keyEvents.Add(new TickJudgeKeyEvent(InputTiming.MillisecondsToTicks(judgedMs) + pressOffset, FormatKeys.FromPlayfield(k), false));
            }
            void Release(string k, double judgedMs, bool paused = false, double pausedAtMs = 0)
            {
                playfield.HandleKeyUp(k, judgedMs);
                keyEvents.Add(new TickJudgeKeyEvent(
                    InputTiming.MillisecondsToTicks(judgedMs) + pressOffset,
                    FormatKeys.FromPlayfield(k),
                    true,
                    paused,
                    paused ? InputTiming.MillisecondsToTicks(pausedAtMs) : 0));
            }
            void TypeChar(char c, double judgedMs)
            {
                playfield.HandleText(c, judgedMs);
                typingEvents.Add(new TickJudgeTypingEvent(InputTiming.MillisecondsToTicks(judgedMs) + pressOffset, TickJudge.TypingKindChar, c));
            }
            void Backspace(double judgedMs)
            {
                playfield.HandleBackspace(judgedMs);
                typingEvents.Add(new TickJudgeTypingEvent(InputTiming.MillisecondsToTicks(judgedMs) + pressOffset, TickJudge.TypingKindBackspace, 0));
            }
            void ToggleFree(double judgedMs)
            {
                Assert.That(playfield.ToggleFreeTyping(judgedMs), Is.True);
                typingEvents.Add(new TickJudgeTypingEvent(InputTiming.MillisecondsToTicks(judgedMs) + pressOffset, TickJudge.TypingKindFreeToggle, 0));
            }

            Press("A", 1010);
            Release("A", 1050);
            Press("D", 1505);
            Press("F", 1600);
            playfield.PauseHolds(2000);
            Release("D", 2000, paused: true, pausedAtMs: 2000);
            playfield.ResumeHolds();
            Press("D", 2050);
            Release("F", 2200);
            Release("D", 2950);
            TypeChar('o', 3800);
            TypeChar('x', 3900);
            Backspace(3950);
            TypeChar('k', 4200);
            ToggleFree(5000);
            Press("K", 5100);
            Release("K", 5150);
            ToggleFree(5200);
            Press("L", 6060);
            Release("L", 6120);
            TypeChar('a', 6600);
            TypeChar('b', 6700);
            TypeChar('c', 6800);
            playfield.MissUnjudged(8000);

            var tickNotes = chart.Notes
                .Select(n => new TickJudgeNote(n.StartTime.Ticks, n.EffectiveEndTime.Ticks, FormatKeys.FromPlayfield(n.Key), n.Type == NoteType.Hold))
                .ToArray();
            var tickSections = chart.TypingSections
                .Select(s => new TickJudgeTypingSection(s.StartTime.Ticks, s.EndTime.Ticks, s.Text))
                .ToArray();

            var rejudged = TickJudge.Rejudge(
                tickNotes,
                tickSections,
                scores.TickWindows,
                ratePermille,
                audioOffsetMs,
                releaseOffsetMs: 0,
                keyEvents,
                typingEvents);

            Assert.That(rejudged.Score, Is.EqualTo(scores.Score));
            Assert.That(rejudged.AccuracyE5, Is.EqualTo(scores.AccuracyE5));
            Assert.That(rejudged.MaxCombo, Is.EqualTo(scores.MaxCombo));
            Assert.That(rejudged.Marvelous, Is.EqualTo(scores.CountMarvelous));
            Assert.That(rejudged.Perfect, Is.EqualTo(scores.CountPerfect));
            Assert.That(rejudged.Great, Is.EqualTo(scores.CountGreat));
            Assert.That(rejudged.Good, Is.EqualTo(scores.CountGood));
            Assert.That(rejudged.Bad, Is.EqualTo(scores.CountBad));
            Assert.That(rejudged.Miss, Is.EqualTo(scores.CountMiss));
            Assert.That(rejudged.Score, Is.GreaterThan(0));
            Assert.That(rejudged.Miss, Is.GreaterThanOrEqualTo(3));
        }

        [Test]
        public void RejudgeSatisfiesBoundedDeterminismAndJudgmentBoundInvariants()
        {
            var rng = new Random(0x5EED1234);
            for (int run = 0; run < 200; run++)
            {
                int noteCount = rng.Next(1, 15);
                var notes = new TickJudgeNote[noteCount];
                long cursor = 10_000_000;
                int holdCount = 0;
                for (int i = 0; i < noteCount; i++)
                {
                    cursor += rng.Next(0, 4_000_000);
                    byte key = (byte)rng.Next(0, FormatKeys.KeyCount);
                    bool isHold = rng.Next(4) == 0;
                    long end = isHold ? cursor + rng.Next(1_000_000, 10_000_000) : cursor;
                    if (isHold) holdCount++;
                    notes[i] = new TickJudgeNote(cursor, end, key, isHold);
                }

                var events = new List<TickJudgeKeyEvent>();
                long eventTime = 5_000_000;
                int eventCount = rng.Next(0, 30);
                for (int i = 0; i < eventCount; i++)
                {
                    eventTime += rng.Next(0, 3_000_000);
                    events.Add(new TickJudgeKeyEvent(eventTime, (byte)rng.Next(0, FormatKeys.KeyCount), rng.Next(2) == 1));
                }

                int audioOffset = rng.Next(-20, 21);
                int releaseOffset = rng.Next(-10, 11);
                var first = TickJudge.Rejudge(notes, Array.Empty<TickJudgeTypingSection>(), DefaultWindows, 1000, audioOffset, releaseOffset, events);
                var second = TickJudge.Rejudge(notes, Array.Empty<TickJudgeTypingSection>(), DefaultWindows, 1000, audioOffset, releaseOffset, events);
                long total = first.Marvelous + first.Perfect + first.Great + first.Good + first.Bad + first.Miss;

                Assert.That(second, Is.EqualTo(first));
                Assert.That(total, Is.InRange(noteCount, noteCount + holdCount));
                Assert.That(first.AccuracyE5, Is.InRange(0, 10_000_000));
                Assert.That(first.MaxCombo, Is.InRange(0, total));
                Assert.That(first.Score, Is.GreaterThanOrEqualTo(0));
            }
        }
    }
}
