using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Gameplay;
using OpenRT.Timing;

namespace OpenRT.Tests
{
    [TestFixture]
    public class MapStartTests
    {
        private sealed class FakeTrack : IClock
        {
            public double CurrentTime { get; set; }
            public double Rate { get; set; } = 1.0;
            public bool IsRunning { get; set; }
        }

        private static TimeSpan Ms(double milliseconds) => ChartTime.FromMilliseconds(milliseconds);

        private static HitNote Tap(int ms) => new() { Key = "a", StartTime = Ms(ms), TypeString = "tap" };

        private static HitNote Hold(int from, int to) => new() { Key = "a", StartTime = Ms(from), EndTime = Ms(to), TypeString = "hold" };

        [Test]
        public void TheLeadInReadsNegativeTimeScaledByRateUntilTheTrackStarts()
        {
            double wall = 1000.0;
            var track = new FakeTrack { Rate = 1.5 };
            var started = new List<double>();
            var clock = new LeadInClock(track, t => { started.Add(t); track.CurrentTime = t; track.IsRunning = true; }, 1500.0, () => wall);

            Assert.That(clock.CurrentTime, Is.EqualTo(-2250.0).Within(1e-9), "1.5 s of wall time is 2.25 s of chart time at 1.5x");
            Assert.That(clock.IsRunning, Is.True);

            wall += 1000.0;
            clock.Update();
            Assert.That(clock.CurrentTime, Is.EqualTo(-750.0).Within(1e-9));
            Assert.That(started, Is.Empty);

            wall += 500.0;
            clock.Update();
            Assert.That(started, Is.EqualTo(new[] { 0.0 }), "the track starts at chart time 0 once the delay has passed");
            track.CurrentTime = 40.0;
            Assert.That(clock.CurrentTime, Is.EqualTo(40.0), "then the clock follows the track");
        }

        [Test]
        public void SkippingDuringTheLeadInStartsTheTrackAtTheTarget()
        {
            var track = new FakeTrack();
            var started = new List<double>();
            var clock = new LeadInClock(track, t => started.Add(t), 1500.0, () => 0.0);

            clock.StartAt(5000.0);
            clock.Update();

            Assert.That(started, Is.EqualTo(new[] { 5000.0 }), "no second start at 0 after a skip");
            Assert.That(clock.Started, Is.True);
        }

        [Test]
        public void TheIntroCanBeSkippedOnlyWhenTheFirstObjectIsMoreThanFourSecondsIn()
        {
            var none = new List<TypingSection>();

            Assert.That(GameplayTimeline.SkipTarget(new[] { Tap(4000) }, none), Is.Null, "exactly 4 s is not enough");
            Assert.That(GameplayTimeline.SkipTarget(new[] { Tap(4100), Tap(9000) }, none), Is.EqualTo(Ms(1100)), "3 s before the first note");
            Assert.That(GameplayTimeline.SkipTarget(new[] { Tap(20000) }, new[] { new TypingSection { StartTime = Ms(6000), EndTime = Ms(8000) } }), Is.EqualTo(Ms(3000)), "a typing section counts as the first object");
            Assert.That(GameplayTimeline.SkipTarget(new HitNote[0], none), Is.Null);
        }

        [Test]
        public void APlayEndsWhereTheLastJudgedObjectEnds()
        {
            var none = new List<TypingSection>();

            Assert.That(GameplayTimeline.EndOf(new[] { Tap(1000), Tap(5000) }, none), Is.EqualTo(Ms(5000)));
            Assert.That(GameplayTimeline.EndOf(new[] { Hold(2000, 9000), Tap(6000) }, none), Is.EqualTo(Ms(9000)), "a hold that outlasts later notes");
            Assert.That(GameplayTimeline.EndOf(new[] { Tap(3000) }, new[] { new TypingSection { StartTime = Ms(4000), EndTime = Ms(7000) } }), Is.EqualTo(Ms(7000)), "a closing typing section");
            Assert.That(GameplayTimeline.EndOf(new[] { Tap(3000), new HitNote { Key = "a", StartTime = Ms(8000), TypeString = "typing" } }, none), Is.EqualTo(Ms(8000)), "typing notes are judged too");
            Assert.That(GameplayTimeline.EndOf(new HitNote[0], none), Is.Null);
        }

        [Test]
        public void BreaksSpanGapsOfMoreThanFiveSecondsInRealTime()
        {
            var none = new List<TypingSection>();
            var notes = new[] { Tap(1000), Hold(2000, 4000), Tap(10000), Tap(14000) };

            var atNormal = GameplayTimeline.Breaks(notes, none, 1.0);
            Assert.That(atNormal, Is.EqualTo(new[] { new TimeRange(Ms(5500), Ms(7000)) }), "from 1.5 s after the hold ends to 3 s before the next note");

            Assert.That(GameplayTimeline.Breaks(notes, none, 1.5), Is.Empty, "a 6 s gap lasts 4 s at 1.5x, which is no break");
            Assert.That(GameplayTimeline.Breaks(new[] { Tap(0), Tap(5000) }, none, 1.0), Is.Empty, "exactly 5 s is no break");
        }

        [Test]
        public void ALongHoldIsNotABreakForTheNotesItOutlasts()
        {
            var notes = new[] { Hold(0, 20000), Tap(1000), Tap(21000) };

            Assert.That(GameplayTimeline.Breaks(notes, new List<TypingSection>(), 1.0).Any(), Is.False);
        }
    }
}
