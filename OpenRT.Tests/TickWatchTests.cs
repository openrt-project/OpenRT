using System;
using System.Collections.Generic;
using System.Linq;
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
        public void TheOtherStepsOfASlowTickAreNamedWithTheirTimes()
        {
            watch.Begin();
            watch.Step("uploads");
            time += 30;
            watch.Step("record");
            time += 100;
            watch.Step("uploads");
            time += 40;
            watch.Step("present");
            time += 2;
            watch.End();

            Assert.That(lines.Single(), Does.Contain("longest step: record, 100 ms; also: uploads 70 ms, present 2 ms;"));
        }

        [Test]
        public void APartNamedFromInsideATickCountsApartFromTheStepAroundIt()
        {
            using (TickWatch.Within("upload")) time += 500;
            watch.Begin();
            watch.Step("record");
            time += 30;
            using (TickWatch.Within("upload")) time += 200;
            time += 10;
            watch.End();

            Assert.That(lines.Single(), Does.Contain("longest step: upload, 200 ms; also: record 40 ms;"));
        }

        [Test]
        public void WhatTheDriverWasGivenSinceTheTickBeforeIsNamed()
        {
            var made = new DriverWork(5, 1 << 20, 1);
            var drawing = new TickWatch("draw", () => "Gameplay", lines.Add, limitMs: 100, now: () => time, ticksPerSecond: 1000)
            {
                Work = () => made
            };
            drawing.Begin();
            drawing.End();
            // Made between two ticks, as by another thread.
            made = new DriverWork(7, 4 << 20, 1);
            drawing.Begin();
            made = new DriverWork(8, 5 << 20, 2);
            time += 200;
            drawing.End();

            Assert.That(lines.Single(), Does.Contain("new textures: 3 (4.0 MB); shaders drawn for the first time: 1; screen: Gameplay"));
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
