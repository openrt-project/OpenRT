using NUnit.Framework;
using OpenRT.UI.Kit;

namespace OpenRT.Tests
{
    [TestFixture]
    public class UiBusyTests
    {
        [TearDown]
        public void RemoveTracker() => UiBusy.Track(null);

        [Test]
        public void AFrameNothingReportedOnIsStill()
        {
            var tracker = new BusyTracker();

            Assert.That(tracker.TakeFrame(), Is.EqualTo(BusySource.None));
        }

        [Test]
        public void ReportsOfOneFrameAreCombinedAndNamed()
        {
            var tracker = new BusyTracker();
            tracker.Report(BusySource.AccentBlend);
            tracker.Report(BusySource.ArtLoad);
            tracker.Report(BusySource.AccentBlend);

            var frame = tracker.TakeFrame();

            Assert.That(frame, Is.EqualTo(BusySource.AccentBlend | BusySource.ArtLoad));
            Assert.That(BusyTracker.Describe(frame), Is.EqualTo("AccentBlend, ArtLoad"));
        }

        [Test]
        public void TakingTheFrameStartsTheNextOneEmpty()
        {
            var tracker = new BusyTracker();
            tracker.Report(BusySource.ScrollEase);
            tracker.TakeFrame();

            Assert.That(tracker.TakeFrame(), Is.EqualTo(BusySource.None));
        }

        [Test]
        public void NoSourceIsDescribedAsNone()
        {
            Assert.That(BusyTracker.Describe(BusySource.None), Is.EqualTo("none"));
        }

        [Test]
        public void ReportsWithoutAnInstalledTrackerAreDropped()
        {
            var tracker = new BusyTracker();

            UiBusy.Report(BusySource.Toast);
            UiBusy.Track(tracker);

            Assert.That(UiBusy.IsTracking, Is.True);
            Assert.That(tracker.TakeFrame(), Is.EqualTo(BusySource.None));
        }

        [Test]
        public void AnInstalledTrackerCollectsTheReportsOfEveryCaller()
        {
            var tracker = new BusyTracker();
            UiBusy.Track(tracker);

            UiBusy.Report(BusySource.Glide);
            UiBusy.Report(BusySource.Search);
            UiBusy.Track(null);
            UiBusy.Report(BusySource.Toast);

            Assert.That(UiBusy.IsTracking, Is.False);
            Assert.That(tracker.TakeFrame(), Is.EqualTo(BusySource.Glide | BusySource.Search));
        }

        [Test]
        public void ConcurrentReportsAreNotLost()
        {
            var tracker = new BusyTracker();
            var sources = new[] { BusySource.AccentBlend, BusySource.ArtLoad, BusySource.ArtFade, BusySource.ScrollEase };

            Parallel.ForEach(sources, source =>
            {
                for (int i = 0; i < 10_000; i++) tracker.Report(source);
            });

            Assert.That(tracker.TakeFrame(), Is.EqualTo(BusySource.AccentBlend | BusySource.ArtLoad | BusySource.ArtFade | BusySource.ScrollEase));
        }
    }
}
