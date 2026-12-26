using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;
using OpenRT.Timing;

namespace OpenRT.Tests
{
    [TestFixture]
    public class JudgeLevelTests
    {
        private static ScoreProcessor AtLevel(int level, double speed = 1.0) => new() { JudgeLevel = level, SpeedMultiplier = speed };

        [Test]
        public void Judge4IsTheStandardWindowTable()
        {
            var sp = AtLevel(4);

            Assert.That(sp.WindowMarvelous, Is.EqualTo(22.5));
            Assert.That(sp.WindowPerfect, Is.EqualTo(45.0));
            Assert.That(sp.WindowGreat, Is.EqualTo(90.0));
            Assert.That(sp.WindowGood, Is.EqualTo(135.0));
            Assert.That(sp.WindowBad, Is.EqualTo(180.0));
            Assert.That(sp.WindowMiss, Is.EqualTo(180.0));
        }

        [Test]
        public void Judge9IsTheTightestTable()
        {
            var sp = AtLevel(9);

            Assert.That(sp.WindowMarvelous, Is.EqualTo(4.5).Within(1e-12));
            Assert.That(sp.WindowPerfect, Is.EqualTo(9.0).Within(1e-12));
            Assert.That(sp.WindowGreat, Is.EqualTo(18.0).Within(1e-12));
            Assert.That(sp.WindowGood, Is.EqualTo(27.0).Within(1e-12));
            Assert.That(sp.WindowBad, Is.EqualTo(180.0));
            Assert.That(sp.WindowMiss, Is.EqualTo(180.0));
        }

        [TestCase(4, 1.00)]
        [TestCase(5, 0.84)]
        [TestCase(6, 0.66)]
        [TestCase(7, 0.50)]
        [TestCase(8, 0.33)]
        [TestCase(9, 0.20)]
        public void EveryLevelScalesTheStandardTierWindowsAndNotBad(int level, double scale)
        {
            var sp = AtLevel(level);

            Assert.That(sp.WindowMarvelous, Is.EqualTo(22.5 * scale).Within(1e-12));
            Assert.That(sp.WindowPerfect, Is.EqualTo(45.0 * scale).Within(1e-12));
            Assert.That(sp.WindowGreat, Is.EqualTo(90.0 * scale).Within(1e-12));
            Assert.That(sp.WindowGood, Is.EqualTo(135.0 * scale).Within(1e-12));
            Assert.That(sp.WindowBad, Is.EqualTo(180.0));
            Assert.That(sp.WindowMiss, Is.EqualTo(sp.WindowBad), "a press is never judged a miss at a judge level");
        }

        [Test]
        public void JudgeWindowsAreExactProductsWithoutTheHalfMillisecondRounding()
        {
            Assert.That(AtLevel(5).WindowMarvelous, Is.EqualTo(22.5 * 0.84));
            Assert.That(AtLevel(8).WindowMarvelous, Is.EqualTo(22.5 * 0.33));
            Assert.That(AtLevel(8).WindowMarvelous, Is.EqualTo(7.425).Within(1e-12));
        }

        [Test]
        public void JudgeWindowsAreRealMillisecondsStretchedByThePlaybackRate()
        {
            var sp = AtLevel(7, speed: 1.5);

            Assert.That(sp.WindowMarvelous, Is.EqualTo(22.5 * 0.5 * 1.5).Within(1e-12));
            Assert.That(sp.WindowGood, Is.EqualTo(135.0 * 0.5 * 1.5).Within(1e-12));
            Assert.That(sp.WindowBad, Is.EqualTo(270.0));
            Assert.That(sp.WindowMiss, Is.EqualTo(270.0));
        }

        [Test]
        public void TheChartDifficultyDoesNotMoveAJudgeLevelsWindows()
        {
            var easy = new ScoreProcessor { JudgeLevel = 6, OverallDifficulty = 0 };
            var hard = new ScoreProcessor { JudgeLevel = 6, OverallDifficulty = 10 };

            Assert.That(hard.WindowPerfect, Is.EqualTo(easy.WindowPerfect));
            Assert.That(hard.WindowBad, Is.EqualTo(easy.WindowBad));
        }

        [Test]
        public void WithoutAJudgeLevelTheOverallDifficultyStillSetsTheWindows()
        {
            var sp = new ScoreProcessor { OverallDifficulty = 5.0, SpeedMultiplier = 1.5 };

            Assert.That(sp.WindowMarvelous, Is.EqualTo(Math.Floor(19.4 * 1.5) + 0.5));
            Assert.That(sp.WindowMiss, Is.EqualTo(Math.Floor(173.0 * 1.5) + 0.5));
            Assert.That(sp.WindowMiss, Is.GreaterThan(sp.WindowBad), "official mode keeps a miss zone beyond Bad");

            sp.JudgeLevel = 4;
            Assert.That(sp.WindowMarvelous, Is.EqualTo(22.5 * 1.5));
            sp.JudgeLevel = null;
            Assert.That(sp.WindowMarvelous, Is.EqualTo(Math.Floor(19.4 * 1.5) + 0.5));
        }

        [TestCase(3, 4)]
        [TestCase(10, 9)]
        [TestCase(-1, 4)]
        [TestCase(6, 6)]
        public void ALevelOutsideTheRangeIsClamped(int set, int expected)
        {
            var sp = new ScoreProcessor { JudgeLevel = set };

            Assert.That(sp.JudgeLevel, Is.EqualTo(expected));
        }

        [Test]
        public void BadReachesExactly180AtEveryLevelAndNoLevelIsLenienterThanJudge4()
        {
            for (int level = JudgeLevels.Min; level <= JudgeLevels.Max; level++)
            {
                var sp = AtLevel(level);
                Assert.That(sp.JudgeOffset(180.0), Is.EqualTo(HitResult.Bad), $"J{level} late");
                Assert.That(sp.JudgeOffset(-180.0), Is.EqualTo(HitResult.Bad), $"J{level} early");
                Assert.That(sp.JudgeOffset(22.5), Is.LessThanOrEqualTo(AtLevel(4).JudgeOffset(22.5)), $"J{level}");
            }
            Assert.That(AtLevel(4).JudgeOffset(22.5), Is.EqualTo(HitResult.Marvelous));
            Assert.That(AtLevel(4).JudgeOffset(22.6), Is.EqualTo(HitResult.Perfect));
            Assert.That(AtLevel(4).JudgeOffset(135.0), Is.EqualTo(HitResult.Good));
            Assert.That(AtLevel(4).JudgeOffset(135.1), Is.EqualTo(HitResult.Bad));
        }

        private static (PlayfieldDrawable Playfield, ScoreProcessor Scores, BeatmapDifficulty Difficulty) Playfield(int level, double speed, params HitNote[] notes)
        {
            var scores = AtLevel(level, speed);
            var playfield = new PlayfieldDrawable(new SkinManager("TestSkins"), new AudioManager(), scores);
            var diff = new BeatmapDifficulty();
            foreach (var note in notes) diff.Notes.Add(note);
            playfield.LoadDifficulty(diff);
            return (playfield, scores, diff);
        }

        private static HitNote Tap(int ms) => new() { Key = "a", StartTime = ChartTime.FromMilliseconds(ms), TypeString = "tap" };

        [TestCase(-180.0)]
        [TestCase(180.0)]
        public void APressAt180MillisecondsTakesTheNoteAsBad(double offset)
        {
            var (playfield, scores, diff) = Playfield(9, 1.0, Tap(1000));

            playfield.HandleKeyDown("a", 1000 + offset);

            Assert.That(diff.Notes[0].Hit, Is.True);
            Assert.That(scores.Judgments.Single().Result, Is.EqualTo(HitResult.Bad));
        }

        [Test]
        public void AnUnpressedNoteExpiresJustPast180RealMilliseconds()
        {
            var (playfield, scores, diff) = Playfield(9, 1.5, Tap(1000));

            // A play settles what is overdue this far behind its clock.
            playfield.Update(1270.0 + InputTiming.LateInputMs, 1.0);
            Assert.That(diff.Notes[0].Missed, Is.False);

            playfield.Update(1270.01 + InputTiming.LateInputMs, 1.0);
            Assert.That(scores.Judgments.Single().Result, Is.EqualTo(HitResult.Miss));
        }

        [Test]
        public void APressEarlyBeyond180MillisecondsIsIgnoredAndTheNoteStaysHittable()
        {
            var (playfield, scores, diff) = Playfield(4, 1.0, Tap(1000));

            playfield.HandleKeyDown("a", 1000 - 180.01);

            Assert.That(scores.Judgments, Is.Empty);
            Assert.That(diff.Notes[0].Hit, Is.False);
            Assert.That(diff.Notes[0].Missed, Is.False);

            playfield.HandleKeyUp("a", 1000 - 180.01 + 10);
            playfield.HandleKeyDown("a", 1000);
            Assert.That(scores.Judgments.Single().Result, Is.EqualTo(HitResult.Marvelous));
        }

        [Test]
        public void APressLateBeyond180MillisecondsExpiresTheOverdueNoteAsAMiss()
        {
            var (playfield, scores, diff) = Playfield(4, 1.0, Tap(1000));

            playfield.HandleKeyDown("a", 1000 + 180.01);

            Assert.That(diff.Notes[0].Hit, Is.False);
            Assert.That(diff.Notes[0].Missed, Is.True);
            Assert.That(scores.Judgments.Single().Result, Is.EqualTo(HitResult.Miss));
        }

        [Test]
        public void TheBadLimitIsRealTimeAtAnyPlaybackRate()
        {
            // At 1.5x a press 180 real ms off is 270 chart ms off.
            var (onTime, scores, diff) = Playfield(7, 1.5, Tap(1000));
            onTime.HandleKeyDown("a", 1270.0);
            Assert.That(diff.Notes[0].Hit, Is.True);
            Assert.That(scores.Judgments.Single().Result, Is.EqualTo(HitResult.Bad));

            var (early, earlyScores, earlyDiff) = Playfield(7, 1.5, Tap(1000));
            early.HandleKeyDown("a", 729.98);
            Assert.That(earlyDiff.Notes[0].Hit, Is.False);
            Assert.That(earlyDiff.Notes[0].Missed, Is.False);
            Assert.That(earlyScores.Judgments, Is.Empty);

            var (late, lateScores, lateDiff) = Playfield(7, 1.5, Tap(1000));
            late.HandleKeyDown("a", 1270.02);
            Assert.That(lateDiff.Notes[0].Hit, Is.False);
            Assert.That(lateDiff.Notes[0].Missed, Is.True);
            Assert.That(lateScores.Judgments.Single().Result, Is.EqualTo(HitResult.Miss));
        }

        [Test]
        public void AJudge7PlayIsJudgedByItsOwnWindows()
        {
            var (playfield, scores, _) = Playfield(7, 1.0, Tap(1000), Tap(2000), Tap(3000));
            playfield.HandleKeyDown("a", 1100.0);
            playfield.HandleKeyUp("a", 1150.0);
            playfield.HandleKeyDown("a", 2050.0);
            playfield.HandleKeyUp("a", 2100.0);
            playfield.HandleKeyDown("a", 3020.0);

            Assert.That(scores.Judgments.Select(j => j.Result), Is.EqualTo(new[] { HitResult.Bad, HitResult.Good, HitResult.Perfect }));
        }

        [Test]
        public void AHoldIsOnePressAndAnEarlyReleaseOnlyAddsAMiss()
        {
            var hold = new HitNote { Key = "a", StartTime = ChartTime.FromMilliseconds(1000), EndTime = ChartTime.FromMilliseconds(3000), TypeString = "hold" };
            var (playfield, scores, _) = Playfield(6, 1.0, hold);

            playfield.HandleKeyDown("a", 1030.0);
            playfield.HandleKeyUp("a", 1500.0);

            Assert.That(scores.Judgments.Select(j => j.Result), Is.EqualTo(new[] { HitResult.Great, HitResult.Miss }));
        }

        [Test]
        public void LabelsReadJ4ToJ9()
        {
            Assert.That(Enumerable.Range(JudgeLevels.Min, 6).Select(JudgeLevels.LabelOf), Is.EqualTo(new[] { "J4", "J5", "J6", "J7", "J8", "J9" }));
        }

        [Test]
        public void TheWindowsOfEveryLevelAreStrictlyNestedAndNoLenienterThanJudge4()
        {
            JudgeWindows standard = JudgeLevels.WindowsOf(JudgeLevels.Standard);
            for (int level = JudgeLevels.Min; level <= JudgeLevels.Max; level++)
            {
                var w = JudgeLevels.WindowsOf(level);
                var tiers = new List<double> { w.Marvelous, w.Perfect, w.Great, w.Good, w.Bad };
                Assert.That(tiers, Is.Ordered.Ascending, $"J{level}");
                Assert.That(w.Marvelous, Is.LessThanOrEqualTo(standard.Marvelous));
                Assert.That(w.Good, Is.LessThanOrEqualTo(standard.Good));
            }
        }
    }
}
