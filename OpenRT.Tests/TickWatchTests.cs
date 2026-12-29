using System;
using System.Collections.Generic;
using NUnit.Framework;
using OpenRT.Threading;

namespace OpenRT.Tests
{
    [TestFixture]
    public class TickWatchTests
    {
        private long time;
        private readonly List<string> lines = new();
        private TickWatch watch = null!;

        [SetUp]
        public void SetUp()
        {
            time = 0;
            lines.Clear();
            // A clock of one tick a millisecond.
            watch = new TickWatch("update", () => "SongSelect", lines.Add, limitMs: 100, now: () => time, ticksPerSecond: 1000);
        }

        private void Tick(int quick, int slow)
        {
            watch.Begin();
            time += quick;
            watch.Step("library");
            time += slow;
            watch.End();
        }

        [Test]
        public void OnlyATickPastTheLimitIsWrittenWithItsLongestStep()
        {
            Tick(quick: 10, slow: 80);
            Assert.That(lines, Is.Empty);

            Tick(quick: 10, slow: 300);

            Assert.That(lines, Has.Count.EqualTo(1));
            Assert.That(lines[0], Does.Contain("ERR_TICK_SLOW").And.Contain("update thread took 310 ms")
                .And.Contain("longest step: library, 300 ms").And.Contain("screen: SongSelect"));
        }

        [Test]
        public void SlowTicksAreWrittenAtMostOnceASecond()
        {
            for (int i = 0; i < 12; i++) Tick(quick: 0, slow: 200);

            Assert.That(lines, Has.Count.EqualTo(3), "at 200, 1,200 and 2,200 ms");
        }

        [Test]
        public void WaitingForTheScreenDoesNotCount()
        {
            watch.Begin();
            time += 10;
            watch.Wait("present");
            time += 400;
            watch.Step("after");
            time += 10;
            watch.End();

            Assert.That(lines, Is.Empty);
        }

        [Test]
        public void AQuickTickAllocatesNothing()
        {
            Tick(quick: 1, slow: 1);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++)
            {
                watch.Begin();
                watch.Step("library");
                watch.End();
            }

            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
        }
    }
}
