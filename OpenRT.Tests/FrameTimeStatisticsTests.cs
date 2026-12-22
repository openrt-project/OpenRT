using System.Linq;
using NUnit.Framework;
using OpenRT.Timing;

namespace OpenRT.Tests
{
    [TestFixture]
    public class FrameTimeStatisticsTests
    {
        [Test]
        public void AnEmptyRunIsAllZeros()
        {
            var summary = FrameTimeStatistics.Summarize(new double[0]);

            Assert.That(summary, Is.EqualTo(new FrameTimeSummary(0, 0.0, 0.0, 0.0, 0)));
        }

        [Test]
        public void TheSlowestFrameIsTheMaximumAndCountsOverBudget()
        {
            var summary = FrameTimeStatistics.Summarize(new[] { 8.0, 16.0, 17.0, 90.0, 12.0 });

            Assert.That(summary.Frames, Is.EqualTo(5));
            Assert.That(summary.MaxMs, Is.EqualTo(90.0));
            Assert.That(summary.OverBudget, Is.EqualTo(2));
            Assert.That(summary.MeanMs, Is.EqualTo(28.6).Within(1e-9));
        }

        [Test]
        public void ThePercentileIsTheNearestRankOfTheSortedFrames()
        {
            // 100 frames of 1..100 ms: the 99th ranked frame is 99 ms, so the single slowest frame is excluded.
            var summary = FrameTimeStatistics.Summarize(Enumerable.Range(1, 100).Select(i => (double)i).Reverse().ToList());

            Assert.That(summary.P99Ms, Is.EqualTo(99.0));
            Assert.That(summary.MaxMs, Is.EqualTo(100.0));
        }

        [Test]
        public void AFrameExactlyOnBudgetIsNotOver()
        {
            var summary = FrameTimeStatistics.Summarize(new[] { 16.7, 16.70001 }, 16.7);

            Assert.That(summary.OverBudget, Is.EqualTo(1));
        }

        [Test]
        public void ASingleFrameIsItsOwnPercentile()
        {
            var summary = FrameTimeStatistics.Summarize(new[] { 40.0 });

            Assert.That(summary.P99Ms, Is.EqualTo(40.0));
        }

        [Test]
        public void TheDescriptionUsesInvariantNumbers()
        {
            string text = FrameTimeStatistics.Summarize(new[] { 10.0, 20.0 }).Describe(16.7);

            Assert.That(text, Is.EqualTo("frames=2 mean=15.0 ms p99=20.0 ms max=20.0 ms over 16.7 ms=1"));
        }
    }
}
