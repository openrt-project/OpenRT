using NUnit.Framework;
using OpenRT.Rating;

namespace OpenRT.Tests
{
    [TestFixture]
    public class RhythmScoreTests
    {
        private const double Rr = 20.0;

        [TestCase(0.0)]
        [TestCase(50.0)]
        [TestCase(79.9)]
        public void BelowTheFloorScoresNothing(double accuracy)
        {
            Assert.That(RhythmScore.Calculate(Rr, accuracy), Is.EqualTo(0.0));
        }

        [Test]
        public void TheFloorItselfScoresNothing()
        {
            Assert.That(RhythmScore.Calculate(Rr, 80.0), Is.EqualTo(0.0));
        }

        [Test]
        public void ParAccuracyScoresTheRating()
        {
            Assert.That(RhythmScore.Calculate(Rr, 95.0), Is.EqualTo(Rr).Within(1e-12));
        }

        [Test]
        public void PerfectAccuracyScoresThirtyPercentMore()
        {
            Assert.That(RhythmScore.Calculate(Rr, 100.0), Is.EqualTo(1.3 * Rr).Within(1e-12));
        }

        // Reference values of the Rhythm Score for a rating of 20.
        [TestCase(87.5, 7.071067811865475)]
        [TestCase(94.99, 19.980003333703785)]
        [TestCase(97.5, 21.5)]
        public void CurvesBetweenTheAnchorsMatchTheReference(double accuracy, double expected)
        {
            Assert.That(RhythmScore.Calculate(Rr, accuracy), Is.EqualTo(expected).Within(1e-9));
        }

        [Test]
        public void ScoreScalesLinearlyWithTheRating()
        {
            Assert.That(RhythmScore.Calculate(40.0, 97.5), Is.EqualTo(2 * RhythmScore.Calculate(20.0, 97.5)).Within(1e-12));
        }
    }
}
