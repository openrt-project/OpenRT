using NUnit.Framework;
using OpenRT.UI.Kit;

namespace OpenRT.Tests
{
    [TestFixture]
    public class UploadBudgetTests
    {
        private static int Claimed(UploadBudget budget, int queued, long pixelsEach)
        {
            budget.Begin(queued);
            int claimed = 0;
            for (int i = 0; i < queued && budget.TryClaim(pixelsEach); i++) claimed++;
            return claimed;
        }

        [Test]
        public void AShortQueueIsUploadedWhole()
        {
            Assert.That(Claimed(new UploadBudget(), 3, 1000), Is.EqualTo(3));
        }

        [Test]
        public void ALongQueueIsUploadedByHalfAFrame()
        {
            Assert.That(Claimed(new UploadBudget(), 20, 1000), Is.EqualTo(10));
        }

        [Test]
        public void TheCountCapLimitsAHugeQueue()
        {
            Assert.That(Claimed(new UploadBudget(maxCount: 8), 200, 100), Is.EqualTo(8));
        }

        [Test]
        public void ThePixelCapStopsUploadsBeforeTheCountCap()
        {
            Assert.That(Claimed(new UploadBudget(32, 1_000_000), 40, 300_000), Is.EqualTo(3));
        }

        [Test]
        public void AnImageLargerThanThePixelCapStillGoesUpAloneEachFrame()
        {
            var budget = new UploadBudget(32, 1_000_000);

            Assert.That(Claimed(budget, 2, 8_000_000), Is.EqualTo(1));
            Assert.That(Claimed(budget, 1, 8_000_000), Is.EqualTo(1));
        }

        [Test]
        public void ANewFrameStartsWithAFreshBudget()
        {
            var budget = new UploadBudget(32, 1_000_000);
            Claimed(budget, 10, 900_000);

            Assert.That(Claimed(budget, 10, 400_000), Is.EqualTo(2));
        }

        [Test]
        public void AnEmptyQueueStillAllowsTheFirstClaim()
        {
            var budget = new UploadBudget();
            budget.Begin(0);

            Assert.That(budget.TryClaim(1000), Is.True);
        }

        private static int ClaimedUpTo(UploadBudget budget, int most, long pixelsEach)
        {
            int claimed = 0;
            while (claimed < most && budget.TryClaim(pixelsEach)) claimed++;
            return claimed;
        }

        [Test]
        public void TwoSourcesOfOneFrameShareTheCountCap()
        {
            var budget = new UploadBudget(maxCount: 10, maxPixels: 10_000_000);

            budget.Join(1, 100);
            int first = ClaimedUpTo(budget, 100, 100);
            budget.Join(1, 100);
            int second = ClaimedUpTo(budget, 100, 100);

            Assert.That(first, Is.EqualTo(10));
            Assert.That(second, Is.EqualTo(1), "the caps are spent, so the second source gets only its one guaranteed image");
        }

        [Test]
        public void ASourceThatUploadsFirstWithinItsShareLeavesTheRestToTheNext()
        {
            var budget = new UploadBudget(maxCount: 32, maxPixels: 10_000_000);

            int share = budget.Join(1, 30);
            int first = ClaimedUpTo(budget, share, 100);
            budget.Join(1, 30);
            int second = ClaimedUpTo(budget, 100, 100);

            Assert.That(share, Is.EqualTo(15));
            Assert.That(first, Is.EqualTo(15));
            Assert.That(second, Is.EqualTo(15), "the second source gets the share its own queue earns");
        }

        [Test]
        public void ALongQueueAloneMayFillTheFrame()
        {
            var budget = new UploadBudget(maxCount: 32, maxPixels: 10_000_000);

            int share = budget.Join(1, 100);

            Assert.That(share, Is.EqualTo(50));
            Assert.That(ClaimedUpTo(budget, 100, 100), Is.EqualTo(32));
        }

        [Test]
        public void ASecondSourceInANewFrameStartsFromAFreshBudget()
        {
            var budget = new UploadBudget(maxCount: 4, maxPixels: 10_000_000);
            budget.Join(1, 100);
            ClaimedUpTo(budget, 100, 100);

            budget.Join(2, 100);

            Assert.That(ClaimedUpTo(budget, 100, 100), Is.EqualTo(4));
        }

        [Test]
        public void ThePixelCapIsSharedBySourcesOfOneFrame()
        {
            var budget = new UploadBudget(maxCount: 32, maxPixels: 1_000_000);
            budget.Join(1, 1);
            Assert.That(budget.TryClaim(900_000), Is.True);

            budget.Join(1, 5);

            Assert.That(budget.TryClaim(900_000), Is.True, "the second source's first image goes up whatever the first used");
            Assert.That(budget.TryClaim(900_000), Is.False, "its next one has to fit the pixel cap, which both sources share");
        }

        [Test]
        public void AnImageOverThePixelCapStillGoesUpForASourceThatJoinsAfterAnother()
        {
            var budget = new UploadBudget(32, 2_000_000);
            budget.Join(1, 3);
            Assert.That(budget.TryClaim(5_000), Is.True);

            budget.Join(1, 1);

            Assert.That(budget.TryClaim(2_073_600), Is.True, "a full-HD wallpaper is larger than the cap");
        }
    }
}
