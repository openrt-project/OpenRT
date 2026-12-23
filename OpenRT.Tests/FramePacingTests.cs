using System;
using NUnit.Framework;
using OpenRT.Configuration;
using OpenRT.Threading;
using OpenRT.Timing;

namespace OpenRT.Tests
{
    /// <summary>
    /// The frame limit's pace: what each choice asks of the draw thread, and that the schedule keeps it. Time is made up
    /// here, so no test depends on an idle machine.
    /// </summary>
    [TestFixture]
    public class FramePacingTests
    {
        private const long TicksPerSecond = 1_000_000_000;
        private const long TicksPerMs = TicksPerSecond / 1000;

        [TestCase(FrameLimit.VSync, 60, 240, true)]
        [TestCase(FrameLimit.VSync, 144, 288, true)]
        [TestCase(FrameLimit.VSync, 240, 480, true)]
        [TestCase(FrameLimit.Refresh2x, 60, 120, false)]
        [TestCase(FrameLimit.Refresh4x, 144, 576, false)]
        [TestCase(FrameLimit.Refresh8x, 240, 1920, false)]
        [TestCase(FrameLimit.Unlimited, 144, 0, false)]
        public void EachChoiceHasItsRateAndSync(FrameLimit limit, double refresh, double hz, bool verticalSync)
        {
            Assert.That(DrawPacing.Resolve(limit, refresh, focused: true, minimized: false), Is.EqualTo(new FramePace(hz, verticalSync)));
        }

        [TestCase(0.0)]
        [TestCase(1.0)]
        [TestCase(19.0)]
        [TestCase(-1.0)]
        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        public void AnUnknownRefreshRateCountsAs60(double refresh)
        {
            var pacing = new DrawPacing();
            pacing.SetLimit(FrameLimit.Refresh4x);
            pacing.SetRefreshRate(refresh);

            Assert.That(pacing.RefreshHz, Is.EqualTo(60.0));
            Assert.That(pacing.Current.TargetHz, Is.EqualTo(240.0));
        }

        [TestCase(FrameLimit.VSync)]
        [TestCase(FrameLimit.Refresh2x)]
        [TestCase(FrameLimit.Refresh4x)]
        [TestCase(FrameLimit.Refresh8x)]
        [TestCase(FrameLimit.Unlimited)]
        public void DrawingSlowsDownInTheBackgroundAndRecovers(FrameLimit limit)
        {
            var pacing = new DrawPacing();
            pacing.SetLimit(limit);
            pacing.SetRefreshRate(144);
            var playing = pacing.Current;

            pacing.SetWindow(hasFocus: false, isMinimized: false);
            Assert.That(pacing.Current, Is.EqualTo(playing with { TargetHz = 144 }), "no focus");

            pacing.SetWindow(hasFocus: false, isMinimized: true);
            Assert.That(pacing.Current, Is.EqualTo(playing with { TargetHz = 30 }), "minimized");

            pacing.SetWindow(hasFocus: true, isMinimized: true);
            Assert.That(pacing.Current.TargetHz, Is.EqualTo(30), "minimized, even with the focus");

            pacing.SetWindow(hasFocus: true, isMinimized: false);
            Assert.That(pacing.Current, Is.EqualTo(playing), "back in front");
        }

        [Test]
        public void TheRateFollowsTheScreenTheWindowIsOn()
        {
            var pacing = new DrawPacing();
            Assert.That(pacing.Current, Is.EqualTo(new FramePace(240, true)), "the pace before anything is read");

            pacing.SetLimit(FrameLimit.Refresh2x);
            pacing.SetRefreshRate(144);
            Assert.That(pacing.Current.TargetHz, Is.EqualTo(288));

            pacing.SetRefreshRate(60);
            Assert.That(pacing.Current.TargetHz, Is.EqualTo(120));
        }

        [Test]
        public void TheSameRefreshRateReadAgainPublishesNothing()
        {
            var pacing = new DrawPacing();
            pacing.SetRefreshRate(144);
            var pace = pacing.Current;

            pacing.SetRefreshRate(144);

            Assert.That(pacing.Current, Is.SameAs(pace));
        }

        [Test]
        public void ANumberThatNamesNoChoiceDrawsLikeTheDefault()
        {
            Assert.That(DrawPacing.Resolve((FrameLimit)99, 60, true, false), Is.EqualTo(DrawPacing.Resolve(FrameLimit.VSync, 60, true, false)));
        }

        /// <summary>
        /// Runs a draw step the way the thread does, on a made-up clock: each tick costs <paramref name="costMs"/>, and each
        /// wait ends late by up to <paramref name="worstLateMs"/>. Returns the ticks a second.
        /// </summary>
        private static double CountedRate(double targetHz, double costMs, double worstLateMs)
        {
            var random = new Random(1);
            var schedule = new FrameSchedule(TicksPerSecond, 0);
            long now = 0;
            int ticks = 0;
            while (now < 20 * TicksPerSecond)
            {
                ticks++;
                now += (long)(costMs * TicksPerMs);
                long deadline = schedule.Next(now, targetHz);
                if (deadline > now) now = deadline + (long)(random.NextDouble() * worstLateMs * TicksPerMs);
            }
            return ticks * (double)TicksPerSecond / now;
        }

        [Test]
        public void TheScheduleKeepsEveryLimitWithinOnePercent(
            [Values(60, 144, 240)] int refresh,
            [Values(FrameLimit.Refresh2x, FrameLimit.Refresh4x, FrameLimit.Refresh8x)] FrameLimit limit,
            [Values(0.0, 1.0)] double worstLateMs)
        {
            double target = DrawPacing.Resolve(limit, refresh, true, false).TargetHz;

            Assert.That(CountedRate(target, costMs: 0.2, worstLateMs), Is.EqualTo(target).Within(target * 0.01));
        }

        [Test]
        public void WithoutALimitNothingIsWaitedFor()
        {
            var schedule = new FrameSchedule(TicksPerSecond, 0);
            for (long now = 0; now < 100 * TicksPerMs; now += TicksPerMs / 4)
                Assert.That(schedule.Next(now, 0), Is.EqualTo(now));
        }

        [Test]
        public void AStallIsNotFollowedByARush()
        {
            var schedule = new FrameSchedule(TicksPerSecond, 0);
            schedule.Next(0, 960);

            long now = 500 * TicksPerMs;
            Assert.That(schedule.Next(now, 960), Is.EqualTo(now), "the late tick is followed at once");
            Assert.That(schedule.Next(now, 960), Is.GreaterThan(now), "and the next one a period later");
        }

        [Test]
        public void AMachineThatCannotKeepUpDrawsAsFastAsItCan()
        {
            Assert.That(CountedRate(1920, costMs: 4.0, worstLateMs: 0.0), Is.EqualTo(250).Within(1));
        }

        [Test]
        public void TheFrameRateIsMeasuredAQuarterSecondAtATime()
        {
            var meter = new FrameRateMeter(TicksPerSecond);
            long now = 0;
            meter.Frame(now);
            for (int i = 0; i < 499; i++) meter.Frame(now += TicksPerMs / 2);
            Assert.That(meter.FramesPerSecond, Is.EqualTo(60), "no new number before the quarter second is over");

            meter.Frame(now += TicksPerMs / 2);
            Assert.That(meter.FramesPerSecond, Is.EqualTo(2000).Within(1e-6));
            Assert.That(meter.FrameTimeMs, Is.EqualTo(0.5).Within(1e-9));

            for (int i = 0; i < 100; i++) meter.Frame(now += TicksPerMs);
            Assert.That(meter.FramesPerSecond, Is.EqualTo(2000).Within(1e-6), "held until the next quarter second is over");
            for (int i = 0; i < 150; i++) meter.Frame(now += TicksPerMs);
            Assert.That(meter.FramesPerSecond, Is.EqualTo(1000).Within(1e-6));
        }

        [Test]
        public void CountingFramesAllocatesNothing()
        {
            var meter = new FrameRateMeter(TicksPerSecond);
            var schedule = new FrameSchedule(TicksPerSecond, 0);
            var pacing = new DrawPacing();
            long now = 0;
            void Frames()
            {
                for (int i = 0; i < 10_000; i++)
                {
                    meter.Frame(now += TicksPerMs / 2);
                    schedule.Next(now, pacing.Current.TargetHz);
                    pacing.SetWindow(hasFocus: true, isMinimized: false);
                }
            }
            Frames();

            long before = GC.GetAllocatedBytesForCurrentThread();
            Frames();
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
        }
    }
}
