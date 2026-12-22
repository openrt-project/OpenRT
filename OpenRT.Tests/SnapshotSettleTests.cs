using NUnit.Framework;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;

namespace OpenRT.Tests
{
    [TestFixture]
    public class SnapshotSettleTests
    {
        private const double Limit = 1200.0;

        private static void Frame(SnapshotSettle settle, BusySource busy = BusySource.None)
        {
            settle.FrameBegan();
            settle.FrameDrawn(busy);
        }

        [Test]
        public void ANewStepWaitsForTwoIdleFrames()
        {
            var settle = new SnapshotSettle();
            settle.Start(0, Limit);

            Assert.That(settle.Check(1), Is.EqualTo(SettleVerdict.Waiting), "no frame has been drawn");
            Frame(settle);
            Assert.That(settle.Check(10), Is.EqualTo(SettleVerdict.Waiting), "one idle frame is not enough");
            Frame(settle);
            Assert.That(settle.Check(20), Is.EqualTo(SettleVerdict.Settled));
        }

        [Test]
        public void ABusyFrameRestartsTheCount()
        {
            var settle = new SnapshotSettle();
            settle.Start(0, Limit);

            Frame(settle);
            Frame(settle, BusySource.ScrollEase);
            Frame(settle);
            Assert.That(settle.Check(30), Is.EqualTo(SettleVerdict.Waiting));
            Frame(settle);
            Assert.That(settle.Check(40), Is.EqualTo(SettleVerdict.Settled));
        }

        [Test]
        public void FramesDrawnBeforeTheStepDoNotCount()
        {
            var settle = new SnapshotSettle();
            Frame(settle);
            Frame(settle);
            Frame(settle);

            settle.Start(0, Limit);

            Assert.That(settle.Check(5), Is.EqualTo(SettleVerdict.Waiting), "the earlier idle frames showed the previous screen");
            Assert.That(settle.FramesCounted, Is.Zero);
        }

        [Test]
        public void AFrameThatBeganBeforeTheStepDoesNotCountEvenIfItEndsAfter()
        {
            var settle = new SnapshotSettle();
            settle.FrameBegan();
            settle.Start(0, Limit);
            settle.FrameDrawn(BusySource.None);
            Frame(settle);

            Assert.That(settle.Check(5), Is.EqualTo(SettleVerdict.Waiting), "only one frame showed the new screen");
            Frame(settle);
            Assert.That(settle.Check(10), Is.EqualTo(SettleVerdict.Settled));
            Assert.That(settle.FramesCounted, Is.EqualTo(2));
        }

        [Test]
        public void AScreenThatStaysBusyTimesOutAtTheLimitAndNamesWhatIsBusy()
        {
            var settle = new SnapshotSettle();
            settle.Start(100, Limit);
            var busy = BusySource.AccentBlend | BusySource.ArtLoad;

            Frame(settle, busy);
            Assert.That(settle.Check(100 + Limit - 1), Is.EqualTo(SettleVerdict.Waiting));
            Frame(settle, busy);
            Assert.That(settle.Check(100 + Limit), Is.EqualTo(SettleVerdict.TimedOut));
            Assert.That(settle.LastBusy, Is.EqualTo(busy));
        }

        [Test]
        public void AScreenWithoutFramesTimesOutToo()
        {
            var settle = new SnapshotSettle();
            settle.Start(0, Limit);

            Assert.That(settle.Check(Limit), Is.EqualTo(SettleVerdict.TimedOut));
            Assert.That(settle.LastBusy, Is.EqualTo(BusySource.None));
        }

        [Test]
        public void AScreenSettledAtTheLimitIsSettledNotTimedOut()
        {
            var settle = new SnapshotSettle();
            settle.Start(0, Limit);
            Frame(settle);
            Frame(settle);

            Assert.That(settle.Check(Limit + 500), Is.EqualTo(SettleVerdict.Settled));
        }

        [Test]
        public void ASettledScreenIsTakenAsSoonAsItIsIdleNotAtTheLimit()
        {
            var settle = new SnapshotSettle();
            settle.Start(0, Limit);
            Frame(settle);
            Frame(settle);

            Assert.That(settle.Check(30), Is.EqualTo(SettleVerdict.Settled), "30 ms into a 1200 ms step");
        }

        [Test]
        public void StartingTheNextStepForgetsTheLastOne()
        {
            var settle = new SnapshotSettle();
            settle.Start(0, Limit);
            Frame(settle);
            Frame(settle, BusySource.Glide);

            settle.Start(2000, Limit);

            Assert.That(settle.Check(2001), Is.EqualTo(SettleVerdict.Waiting));
            Assert.That(settle.LastBusy, Is.EqualTo(BusySource.None));
            Assert.That(settle.FramesCounted, Is.Zero);
        }
    }
}
