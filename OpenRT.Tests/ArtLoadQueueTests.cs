using NUnit.Framework;
using OpenRT.UI.Kit;

namespace OpenRT.Tests
{
    [TestFixture]
    public class ArtLoadQueueTests
    {
        private static ArtLoadQueue<string, string> Queue() => new();

        [Test]
        public void ARequestAskedForInTheNextFrameIsKept()
        {
            var queue = Queue();
            queue.BeginFrame();
            queue.Want("a", "job-a", 0);
            queue.BeginFrame();
            queue.Want("a", "job-a", 16);

            Assert.That(queue.TryTake(16, out var key, out _), Is.True);
            Assert.That(key, Is.EqualTo("a"));
        }

        [Test]
        public void ARequestThatScrolledAwayIsDroppedBeforeAnyWorkerSeesIt()
        {
            var queue = Queue();
            queue.BeginFrame();
            queue.Want("a", "job-a", 0);
            queue.BeginFrame();
            queue.BeginFrame();

            Assert.That(queue.Contains("a"), Is.False);
            Assert.That(queue.TryTake(100, out _, out _), Is.False);
        }

        [Test]
        public void ARequestBeingLoadedSurvivesScrollingAwayUntilItIsCompleted()
        {
            var queue = Queue();
            queue.BeginFrame();
            queue.Want("a", "job-a", 0);
            Assert.That(queue.TryTake(0, out _, out _), Is.True);
            queue.BeginFrame();
            queue.BeginFrame();
            queue.BeginFrame();

            Assert.That(queue.Contains("a"), Is.True, "a worker still holds it");
            queue.Complete("a");
            Assert.That(queue.Contains("a"), Is.False);
        }

        [Test]
        public void ARequestBeingLoadedIsNotTakenTwice()
        {
            var queue = Queue();
            queue.BeginFrame();
            queue.Want("a", "job-a", 0);

            Assert.That(queue.TryTake(0, out _, out _), Is.True);
            queue.Want("a", "job-a", 1);
            Assert.That(queue.TryTake(1, out _, out _), Is.False);
        }

        [Test]
        public void TheNewestRequestGoesFirstAmongEquals()
        {
            var queue = Queue();
            queue.BeginFrame();
            queue.Want("old", "1", 0);
            queue.Want("new", "2", 0);

            queue.TryTake(0, out var first, out _);
            queue.TryTake(0, out var second, out _);

            Assert.That(first, Is.EqualTo("new"));
            Assert.That(second, Is.EqualTo("old"));
        }

        [Test]
        public void ARequestOfHigherPriorityGoesBeforeANewerOne()
        {
            var queue = Queue();
            queue.BeginFrame();
            queue.Want("selected", "1", 0, priority: 5);
            queue.Want("margin", "2", 0, priority: 1);

            queue.TryTake(0, out var first, out _);

            Assert.That(first, Is.EqualTo("selected"));
        }

        [Test]
        public void TheMoreUrgentAskOfOneFrameWins()
        {
            var queue = Queue();
            queue.BeginFrame();
            queue.Want("selected", "1", 0, settleMs: 0, priority: 5);
            queue.Want("other", "2", 0, priority: 1);
            queue.Want("selected", "1", 0, settleMs: 50, priority: 0);

            queue.TryTake(0, out var first, out _);

            Assert.That(first, Is.EqualTo("selected"), "the second ask in the frame neither lowers the priority nor adds a wait");
        }

        [Test]
        public void ARequestWaitsForItsSettleTime()
        {
            var queue = Queue();
            queue.BeginFrame();
            queue.Want("background", "job", 1000, settleMs: 150);

            Assert.That(queue.TryTake(1100, out _, out _), Is.False);
            Assert.That(queue.TryTake(1150, out var key, out _), Is.True);
            Assert.That(key, Is.EqualTo("background"));
        }

        [Test]
        public void AskingAgainDoesNotRestartTheSettleClock()
        {
            var queue = Queue();
            queue.BeginFrame();
            queue.Want("background", "job", 1000, settleMs: 150);
            queue.BeginFrame();
            queue.Want("background", "job", 1100, settleMs: 150);

            Assert.That(queue.TryTake(1150, out _, out _), Is.True);
        }

        [Test]
        public void ABreakInAskingRestartsTheSettleClock()
        {
            var queue = Queue();
            queue.BeginFrame();
            queue.Want("background", "job", 1000, settleMs: 150);
            queue.BeginFrame();
            queue.BeginFrame();
            queue.BeginFrame();
            queue.Want("background", "job", 1200, settleMs: 150);

            Assert.That(queue.TryTake(1250, out _, out _), Is.False, "the first run was dropped, so the wait starts again");
            Assert.That(queue.TryTake(1350, out _, out _), Is.True);
        }

        [Test]
        public void ASelectionMovingFasterThanTheSettleTimeNeverLoadsItsLargeImages()
        {
            var queue = Queue();
            double now = 0;
            for (int i = 0; i < 30; i++)
            {
                queue.BeginFrame();
                queue.Want($"background-{i}", "job", now, settleMs: 150);
                Assert.That(queue.TryTake(now, out _, out _), Is.False);
                now += 30;
            }

            Assert.That(queue.Count, Is.LessThanOrEqualTo(2), "only the latest selection and the one before it are still wanted");
        }

        [Test]
        public void AskingUpdatesTheJobOfAWaitingRequest()
        {
            var queue = Queue();
            queue.BeginFrame();
            queue.Want("a", "first", 0);
            queue.BeginFrame();
            queue.Want("a", "second", 16);

            queue.TryTake(16, out _, out var job);

            Assert.That(job, Is.EqualTo("second"));
        }

        [Test]
        public void ANewKeyIsRefusedWhileTheQueueIsFull()
        {
            var queue = new ArtLoadQueue<string, string>(maxEntries: 2);
            queue.BeginFrame();

            Assert.That(queue.Want("a", "1", 0), Is.True);
            Assert.That(queue.Want("b", "2", 0), Is.True);
            Assert.That(queue.Want("c", "3", 0), Is.False);
            Assert.That(queue.Contains("c"), Is.False);
            Assert.That(queue.Count, Is.EqualTo(2));
        }

        [Test]
        public void AKnownKeyIsStillAcceptedWhileTheQueueIsFull()
        {
            var queue = new ArtLoadQueue<string, string>(maxEntries: 1);
            queue.BeginFrame();
            queue.Want("a", "1", 0);
            queue.BeginFrame();

            Assert.That(queue.Want("a", "2", 16), Is.True, "asking again keeps the request alive");
            queue.TryTake(16, out _, out var job);
            Assert.That(job, Is.EqualTo("2"));
        }

        [Test]
        public void ARequestBeingLoadedCountsTowardsTheBoundUntilItIsCompleted()
        {
            var queue = new ArtLoadQueue<string, string>(maxEntries: 1);
            queue.BeginFrame();
            queue.Want("a", "1", 0);
            queue.TryTake(0, out _, out _);

            Assert.That(queue.Want("b", "2", 0), Is.False);
            queue.Complete("a");
            Assert.That(queue.Want("b", "2", 0), Is.True);
        }

        [Test]
        public void ScrolledAwayRequestsMakeRoomForNewOnes()
        {
            var queue = new ArtLoadQueue<string, string>(maxEntries: 2);
            queue.BeginFrame();
            queue.Want("a", "1", 0);
            queue.Want("b", "2", 0);
            queue.BeginFrame();
            queue.BeginFrame();

            Assert.That(queue.Want("c", "3", 0), Is.True);
        }

        [Test]
        public void ClearForgetsEverything()
        {
            var queue = Queue();
            queue.BeginFrame();
            queue.Want("a", "job", 0);
            queue.Clear();

            Assert.That(queue.Count, Is.EqualTo(0));
        }
    }
}
