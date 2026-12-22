using System;
using NUnit.Framework;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Tests
{
    [TestFixture]
    public class HitWindowsTests
    {
        [Test]
        public void TestHitWindowsDynamicScaling()
        {
            var sp = new ScoreProcessor();

            // OD 0 (Easy)
            sp.OverallDifficulty = 0.0;
            Assert.That(sp.WindowMarvelous, Is.EqualTo(22.5));
            Assert.That(sp.WindowPerfect, Is.EqualTo(64.5));
            Assert.That(sp.WindowGreat, Is.EqualTo(97.5));
            Assert.That(sp.WindowGood, Is.EqualTo(127.5));
            Assert.That(sp.WindowBad, Is.EqualTo(151.5));
            Assert.That(sp.WindowMiss, Is.EqualTo(188.5));

            // OD 5 (Normal)
            sp.OverallDifficulty = 5.0;
            Assert.That(sp.WindowMarvelous, Is.EqualTo(19.5));
            Assert.That(sp.WindowPerfect, Is.EqualTo(49.5));
            Assert.That(sp.WindowGreat, Is.EqualTo(82.5));
            Assert.That(sp.WindowGood, Is.EqualTo(112.5));
            Assert.That(sp.WindowBad, Is.EqualTo(136.5));
            Assert.That(sp.WindowMiss, Is.EqualTo(173.5));

            // OD 10 (Hard)
            sp.OverallDifficulty = 10.0;
            Assert.That(sp.WindowMarvelous, Is.EqualTo(13.5));
            Assert.That(sp.WindowPerfect, Is.EqualTo(34.5));
            Assert.That(sp.WindowGreat, Is.EqualTo(67.5));
            Assert.That(sp.WindowGood, Is.EqualTo(97.5));
            Assert.That(sp.WindowBad, Is.EqualTo(121.5));
            Assert.That(sp.WindowMiss, Is.EqualTo(158.5));
        }

        [Test]
        public void TestWindowsKeepTighteningPastOd10AlongTheFiveToTenLine()
        {
            // The Great window: 82 at OD 5, 67 at OD 10, so 3 ms tighter per OD point on both sides of 10.
            const double Max = 11.0;
            Assert.That(ScoreProcessor.CalculateDifficultyRange(10.0, 97.0, 82.0, 67.0, Max), Is.EqualTo(67.0).Within(1e-9));
            Assert.That(ScoreProcessor.CalculateDifficultyRange(10.5, 97.0, 82.0, 67.0, Max), Is.EqualTo(65.5).Within(1e-9));
            Assert.That(ScoreProcessor.CalculateDifficultyRange(11.0, 97.0, 82.0, 67.0, Max), Is.EqualTo(64.0).Within(1e-9));
            Assert.That(ScoreProcessor.CalculateDifficultyRange(14.0, 97.0, 82.0, 67.0, Max), Is.EqualTo(64.0).Within(1e-9), "the range stops at the limit passed in");

            // Continuous at 10: the step just past it is as small as the slope says.
            double justPast = ScoreProcessor.CalculateDifficultyRange(10.0001, 97.0, 82.0, 67.0, Max);
            Assert.That(67.0 - justPast, Is.EqualTo(0.0003).Within(1e-9));
        }

        [Test]
        public void TestAChartsOwnOdStopsAtTen()
        {
            Assert.That(ScoreProcessor.CalculateDifficultyRange(10.5, 97.0, 82.0, 67.0), Is.EqualTo(67.0).Within(1e-9));

            var ten = new ScoreProcessor { OverallDifficulty = 10.0 };
            var tooHigh = new ScoreProcessor { OverallDifficulty = 10.5 };
            Assert.That(tooHigh.WindowMarvelous, Is.EqualTo(ten.WindowMarvelous));
            Assert.That(tooHigh.WindowMiss, Is.EqualTo(ten.WindowMiss));
            Assert.That(tooHigh.JudgeOffset(34.0), Is.EqualTo(ten.JudgeOffset(34.0)));
        }

        [Test]
        public void TestAnOverrideOfTenAndAHalfJudgesAtTenAndAHalf()
        {
            var chart = new ScoreProcessor { OverallDifficulty = 10.5 };
            var overridden = new ScoreProcessor { OverallDifficulty = 10.5, MaxOverallDifficulty = 11.0 };

            // Perfect at OD 10 is 34 -> 34.5; along the same line at 10.5 it is 32.5 -> 32.5.
            Assert.That(chart.WindowPerfect, Is.EqualTo(34.5));
            Assert.That(overridden.WindowPerfect, Is.EqualTo(Math.Floor(49.0 + (34.0 - 49.0) * 1.1) + 0.5));
            Assert.That(overridden.WindowPerfect, Is.LessThan(chart.WindowPerfect));
            Assert.That(chart.JudgeOffset(33.0), Is.EqualTo(HitResult.Perfect));
            Assert.That(overridden.JudgeOffset(33.0), Is.EqualTo(HitResult.Great));
        }

        [Test]
        public void TestWindowsAtOd11AreTighterThanAtOd10WhenTheLimitAllowsIt()
        {
            var ten = new ScoreProcessor { OverallDifficulty = 10.0, MaxOverallDifficulty = 11.0 };
            var eleven = new ScoreProcessor { OverallDifficulty = 11.0, MaxOverallDifficulty = 11.0 };
            var tooHigh = new ScoreProcessor { OverallDifficulty = 11.5, MaxOverallDifficulty = 11.0 };

            Assert.That(eleven.WindowMarvelous, Is.LessThan(ten.WindowMarvelous));
            Assert.That(eleven.WindowPerfect, Is.LessThan(ten.WindowPerfect));
            Assert.That(eleven.WindowGreat, Is.LessThan(ten.WindowGreat));
            Assert.That(eleven.WindowGood, Is.LessThan(ten.WindowGood));
            Assert.That(eleven.WindowBad, Is.LessThan(ten.WindowBad));
            Assert.That(eleven.WindowMiss, Is.LessThan(ten.WindowMiss));
            Assert.That(tooHigh.WindowMiss, Is.EqualTo(eleven.WindowMiss));
        }

        [Test]
        public void TestJudgmentAtAnOverrideOd()
        {
            // 40 ms is a Perfect at OD 5 (Marvelous 19.5, Perfect 49.5) and a Great at OD 11 (Perfect 31.5).
            Assert.That(new ScoreProcessor { OverallDifficulty = 5.0 }.JudgeOffset(40.0), Is.EqualTo(HitResult.Perfect));
            Assert.That(new ScoreProcessor { OverallDifficulty = 11.0, MaxOverallDifficulty = 11.0 }.JudgeOffset(40.0), Is.EqualTo(HitResult.Great));
        }

        [Test]
        public void TestJudgmentHierarchy()
        {
            var sp = new ScoreProcessor { OverallDifficulty = 5.0 };

            Assert.That(sp.JudgeOffset(5.0), Is.EqualTo(HitResult.Marvelous));
            Assert.That(sp.JudgeOffset(-15.0), Is.EqualTo(HitResult.Marvelous));
            Assert.That(sp.JudgeOffset(25.0), Is.EqualTo(HitResult.Perfect));
            Assert.That(sp.JudgeOffset(60.0), Is.EqualTo(HitResult.Great));
            Assert.That(sp.JudgeOffset(95.0), Is.EqualTo(HitResult.Good));
            Assert.That(sp.JudgeOffset(125.0), Is.EqualTo(HitResult.Bad));
            Assert.That(sp.JudgeOffset(200.0), Is.EqualTo(HitResult.Miss));
        }

        [Test]
        public void TestSpeedMultiplierCompensation()
        {
            var sp = new ScoreProcessor
            {
                OverallDifficulty = 5.0,
                SpeedMultiplier = 1.5 // DoubleTime
            };

            // DoubleTime expands the window in song time so that in real time it feels equal
            Assert.That(sp.WindowMarvelous, Is.EqualTo(Math.Floor(19.4 * 1.5) + 0.5));
            Assert.That(sp.WindowPerfect, Is.EqualTo(Math.Floor(49.0 * 1.5) + 0.5));
        }
    }
}
