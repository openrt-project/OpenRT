using System;
using NUnit.Framework;
using OpenRT.UI.Preview;

namespace OpenRT.Tests
{
    [TestFixture]
    public class PlayResultTests
    {
        private static PlayResult WithErrors(params double[] errors) => new(
            "A", 0, 90, 0, null, 0, 0, 0, 0, 0, "Rhythm Score", "…", errors, 100, 20, 50, null, "Played just now", false);

        [TestCase(100.0, 0, "SS")]
        [TestCase(100.0, 1, "A")]
        [TestCase(99.995, 0, "SS")]
        [TestCase(99.994, 0, "S")]
        [TestCase(95.0, 0, "S")]
        [TestCase(97.0, 2, "A")]
        [TestCase(94.999, 0, "S")]
        [TestCase(94.99, 0, "A")]
        [TestCase(80.0, 5, "B")]
        [TestCase(70.0, 5, "C")]
        [TestCase(60.0, 5, "D")]
        [TestCase(59.99, 0, "F")]
        public void GradesFollowRhythmTypersLadder(double accuracy, int misses, string grade)
        {
            Assert.That(PlayResult.GradeOf(accuracy, misses), Is.EqualTo(grade));
        }

        [Test]
        public void TheUnstableRateIsTenTimesTheStandardDeviationOfTheErrors()
        {
            var result = WithErrors(-10, 10, -10, 10);

            Assert.That(result.MeanError, Is.EqualTo(0.0).Within(1e-9));
            Assert.That(result.UnstableRate, Is.EqualTo(100.0).Within(1e-9));
            Assert.That(WithErrors(5, 7).MeanError, Is.EqualTo(6.0).Within(1e-9), "late on average");
        }

        [Test]
        public void APlayWithoutHitsHasNoTimingSpread()
        {
            var result = WithErrors();

            Assert.That(result.MeanError, Is.EqualTo(0.0));
            Assert.That(result.UnstableRate, Is.EqualTo(0.0));
        }
    }
}
