using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Rating.Skills;

namespace OpenRT.Tests.Rating
{
    /// <summary>How a skill's strain over a chart becomes one number, from its hardest moments down.</summary>
    [TestFixture]
    public class StrainCurveTests
    {
        // What is left of a strain after one second.
        private const double DecayFactor = 0.20;

        private static StrainCurve CurveOf(IEnumerable<(double Top, double Bottom)> falls)
        {
            var curve = new StrainCurve(DecayFactor);
            foreach (var (top, bottom) in falls) curve.AddFall(top, bottom);
            return curve;
        }

        /// <summary>Rows at uneven gaps, each adding its own strain to what is left of the last, as a skill records them.</summary>
        private static List<(double Top, double Bottom, double Seconds)> UnevenRows()
        {
            var random = new Random(5);
            var falls = new List<(double, double, double)>();
            double strain = 0;
            for (int i = 0; i < 60; i++)
            {
                double gap = 0.03 + random.NextDouble() * 0.5;
                strain += random.NextDouble() * 5;
                double left = strain * Math.Pow(DecayFactor, gap);
                falls.Add((strain, left, gap));
                strain = left;
            }
            falls.Add((strain, 0, 30));
            return falls;
        }

        /// <summary>The same average worked out the long way: the strain at many moments, sorted and weighted one by one.</summary>
        private static double Sampled(IEnumerable<(double Top, double Bottom, double Seconds)> falls, double decay)
        {
            const double step = 0.0005;
            var moments = new List<double>();
            foreach (var (top, _, seconds) in falls)
            {
                for (double t = step / 2; t < seconds; t += step) moments.Add(top * Math.Pow(DecayFactor, t));
            }
            moments.Sort();
            moments.Reverse();
            return moments.Select((strain, i) => strain * (Math.Pow(decay, i * step / 0.4) - Math.Pow(decay, (i + 1) * step / 0.4))).Sum() / (1 - decay);
        }

        [TestCase(0.72)]
        [TestCase(0.94)]
        public void TheResultIsTheWeightedAverageOfTheStrainAtEveryMoment(double decay)
        {
            var falls = UnevenRows();

            double result = CurveOf(falls.Select(f => (f.Top, f.Bottom))).WeighHardestFirst(decay);

            Assert.That(result, Is.EqualTo(Sampled(falls, decay)).Within(0.02).Percent);
        }

        // A skill always lets its last strain fall to nothing. Without that fall, the strain below the lowest one still counts.
        [TestCase(0.72)]
        [TestCase(0.94)]
        public void FallsThatAllEndAboveNothingAreCountedDownToNothing(double decay)
        {
            (double Top, double Bottom, double Seconds) Fall(double top, double seconds) => (top, top * Math.Pow(DecayFactor, seconds), seconds);
            var falls = new[] { Fall(10, 0.4), Fall(8, 0.25), Fall(3, 0.1) };

            double result = CurveOf(falls.Select(f => (f.Top, f.Bottom))).WeighHardestFirst(decay);

            Assert.That(result, Is.EqualTo(Sampled(falls, decay)).Within(0.1).Percent);
        }

        [Test]
        public void AskingAgainGivesTheSameResult()
        {
            var curve = CurveOf(UnevenRows().Select(f => (f.Top, f.Bottom)));
            double first = curve.WeighHardestFirst(0.72);
            double other = curve.WeighHardestFirst(0.94);

            Assert.That(curve.WeighHardestFirst(0.72), Is.EqualTo(first));
            Assert.That(curve.WeighHardestFirst(0.94), Is.EqualTo(other));
        }

        [Test]
        public void OneFallHasAClosedForm()
        {
            const double decay = 0.72;
            double steepness = Math.Log(decay) / 0.4 / Math.Log(DecayFactor);

            double result = CurveOf(new[] { (10.0, 0.0) }).WeighHardestFirst(decay);

            Assert.That(result, Is.EqualTo(10 * (1 - 1 / (1 + steepness)) / (1 - decay)).Within(1e-12));
        }

        [Test]
        public void WhereTheHardPartsAreInTheChartDoesNotMatter()
        {
            var falls = UnevenRows().Select(f => (f.Top, f.Bottom)).ToList();
            double inOrder = CurveOf(falls).WeighHardestFirst(0.72);

            falls.Reverse();

            Assert.That(CurveOf(falls).WeighHardestFirst(0.72), Is.EqualTo(inOrder));
        }

        [Test]
        public void ARepeatedStretchAddsLessThanItDidTheFirstTime()
        {
            var falls = UnevenRows().Select(f => (f.Top, f.Bottom)).ToList();
            double once = CurveOf(falls).WeighHardestFirst(0.72);
            double twice = CurveOf(falls.Concat(falls)).WeighHardestFirst(0.72);

            Assert.That(twice, Is.GreaterThan(once));
            Assert.That(twice, Is.LessThan(2 * once));
        }

        [Test]
        public void AChartWithoutStrainIsWorthNothing()
        {
            Assert.That(CurveOf(Array.Empty<(double, double)>()).WeighHardestFirst(0.72), Is.EqualTo(0.0));
            Assert.That(CurveOf(new[] { (0.0, 0.0), (0.0, 0.0) }).WeighHardestFirst(0.72), Is.EqualTo(0.0));
        }

        [Test]
        public void AStrainThatDecaysToNothingBeforeTheNextRowIsCounted()
        {
            double alone = CurveOf(new[] { (10.0, 0.0) }).WeighHardestFirst(0.72);
            double both = CurveOf(new[] { (10.0, 0.0), (10.0, 0.0) }).WeighHardestFirst(0.72);

            Assert.That(both, Is.GreaterThan(alone));
            Assert.That(double.IsFinite(both), Is.True);
        }

        [Test]
        public void AStrainThatIsNotANumberIsNotHidden()
        {
            Assert.That(CurveOf(new[] { (10.0, 1.0), (double.NaN, 0.0) }).WeighHardestFirst(0.72), Is.NaN);
            Assert.That(CurveOf(new[] { (10.0, 1.0), (5.0, double.NaN) }).WeighHardestFirst(0.72), Is.NaN);
        }
    }
}
