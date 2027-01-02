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

        [TestCase(99.5)]
        [TestCase(99.9)]
        [TestCase(100.0)]
        public void TheCeilingAndAboveScoreExactlyThirtyPercentMore(double accuracy)
        {
            Assert.That(RhythmScore.Calculate(Rr, accuracy), Is.EqualTo(Rr * 1.30));
            Assert.That(RhythmScore.Calculate(37.123, accuracy), Is.EqualTo(37.123 * 1.30));
        }

        [Test]
        public void TheCurveReachesTheCeilingWithoutAStep()
        {
            Assert.That(RhythmScore.Calculate(Rr, 99.4999999), Is.EqualTo(Rr * 1.30).Within(1e-5));
        }

        [TestCase(0.0, 97.0)]
        [TestCase(-5.0, 97.0)]
        [TestCase(-5.0, 85.0)]
        [TestCase(-5.0, 100.0)]
        public void ARatingThatIsNotAboveZeroScoresNothing(double rr, double accuracy)
        {
            Assert.That(RhythmScore.Calculate(rr, accuracy), Is.EqualTo(0.0));
        }

        // Worked out from the formula of the version page for a rating of 20.
        [TestCase(85.0, 6.370486228664998)]
        [TestCase(87.5, 11.819947797562417)]
        [TestCase(90.0, 15.516713589018675)]
        [TestCase(94.99, 19.987380371833257)]
        [TestCase(96.0, 20.59675145336196)]
        [TestCase(97.5, 21.83694441721261)]
        [TestCase(99.0, 24.216539333031108)]
        public void TheCurveBetweenTheAnchorsIsPinned(double accuracy, double expected)
        {
            Assert.That(RhythmScore.Calculate(Rr, accuracy), Is.EqualTo(expected).Within(1e-9));
        }

        [Test]
        public void AHigherAccuracyNeverScoresLessAndNeverJumps()
        {
            double previous = 0;
            for (int thousandths = 79_000; thousandths <= 100_000; thousandths++)
            {
                double score = RhythmScore.Calculate(Rr, thousandths / 1000.0);
                Assert.That(score, Is.GreaterThanOrEqualTo(previous), $"at {thousandths / 1000.0}%");
                Assert.That(score - previous, Is.LessThan(0.01), $"at {thousandths / 1000.0}%");
                previous = score;
            }
        }

        [Test]
        public void HalvingTheMistakesIsWorthTheSameNearTheTopAsNearPar()
        {
            double from96To98 = RhythmScore.Calculate(Rr, 98.0) - RhythmScore.Calculate(Rr, 96.0);
            double from98To99 = RhythmScore.Calculate(Rr, 99.0) - RhythmScore.Calculate(Rr, 98.0);

            Assert.That(from98To99, Is.EqualTo(from96To98).Within(5).Percent);
        }

        [TestCase(double.NaN, 97.0)]
        [TestCase(double.PositiveInfinity, 97.0)]
        [TestCase(double.PositiveInfinity, 100.0)]
        [TestCase(20.0, double.NaN)]
        [TestCase(20.0, double.PositiveInfinity)]
        [TestCase(20.0, double.NegativeInfinity)]
        public void AnInputThatIsNotANumberScoresNothing(double rr, double accuracy)
        {
            Assert.That(RhythmScore.Calculate(rr, accuracy), Is.EqualTo(0.0));
        }

        [Test]
        public void ScoreScalesLinearlyWithTheRating()
        {
            Assert.That(RhythmScore.Calculate(40.0, 97.5), Is.EqualTo(2 * RhythmScore.Calculate(20.0, 97.5)).Within(1e-12));
        }
    }
}
