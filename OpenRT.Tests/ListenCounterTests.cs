using OpenRT.Audio;

namespace OpenRT.Tests
{
    [TestFixture]
    public class ListenCounterTests
    {
        private static ListenCounter Started(double lengthMs)
        {
            var counter = new ListenCounter();
            counter.Start(lengthMs);
            return counter;
        }

        [Test]
        public void AListenCountsAtHalfTheSongAndOnlyOnce()
        {
            var counter = Started(100_000);

            Assert.That(counter.Listen(49_999), Is.False);
            Assert.That(counter.Listen(1), Is.True);
            Assert.That(counter.Listen(100_000), Is.False);
        }

        [Test]
        public void ALongSongCountsAfterFourMinutes()
        {
            var counter = Started(60 * 60 * 1000);

            Assert.That(counter.Listen(239_999), Is.False);
            Assert.That(counter.Listen(1), Is.True);
        }

        [Test]
        public void SpeedChangesHowMuchOfTheSongWasHeardButNotTheFourMinutes()
        {
            Assert.That(Started(100_000).Listen(25_000, rate: 2.0), Is.True);
            Assert.That(Started(100_000).Listen(50_000, rate: 0.5), Is.False);
            Assert.That(Started(3_600_000).Listen(200_000, rate: 2.0), Is.False);
        }

        [Test]
        public void ANewPlaythroughStartsFromNothing()
        {
            var counter = Started(100_000);
            counter.Listen(40_000);

            counter.Start(100_000);
            Assert.That(counter.Listen(40_000), Is.False);
            Assert.That(counter.Listen(10_000), Is.True);
            counter.Start(100_000);
            Assert.That(counter.Listen(50_000), Is.True);
        }

        [Test]
        public void TimeThatIsNotListeningCountsForNothing()
        {
            var counter = Started(100);

            Assert.That(new ListenCounter().Listen(500_000), Is.False, "no playthrough started");
            Assert.That(counter.Listen(0), Is.False);
            Assert.That(counter.Listen(-500), Is.False);
            Assert.That(counter.Listen(double.NaN), Is.False);
            Assert.That(counter.Listen(double.PositiveInfinity), Is.False);
        }

        [Test]
        public void AnUnknownLengthLeavesTheFourMinutes()
        {
            foreach (double unknown in new[] { 0.0, -1.0, double.NaN })
            {
                var counter = Started(unknown);
                Assert.That(counter.Listen(1000), Is.False);
                Assert.That(counter.Listen(ListenCounter.LongSongListenMs), Is.True);
            }
        }
    }
}
