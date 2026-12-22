using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay;

namespace OpenRT.Tests
{
    [TestFixture]
    public class SnapColouringTests
    {
        // 120 BPM in 4/4 is a 500 ms beat, anchored at 0.
        private static readonly SnapTimingPoint Grid = new(TimeSpan.Zero, 120.0, 4);

        private static readonly IReadOnlyList<SnapTimingPoint> GridPoints = new[] { Grid };

        private static TimeSpan Ms(double milliseconds) => ChartTime.FromMilliseconds(milliseconds);

        private static SnapNeighbourIndex Starts(params int[] times) => new(times.Select(t => Ms(t)));

        [Test]
        public void TestBeatLengthScalesWithDenominatorAndTempo()
        {
            Assert.That(new SnapTimingPoint(Ms(0), 120.0, 4).BeatLengthMs, Is.EqualTo(500.0));
            Assert.That(new SnapTimingPoint(Ms(0), 120.0, 8).BeatLengthMs, Is.EqualTo(250.0));
            Assert.That(new SnapTimingPoint(Ms(0), 120.0, 0).BeatLengthMs, Is.EqualTo(500.0));
            Assert.That(new SnapTimingPoint(Ms(0), 60.0, 4).BeatLengthMs, Is.EqualTo(1000.0));
            Assert.That(new SnapTimingPoint(Ms(0), 0.0, 4).BeatLengthMs, Is.EqualTo(0.0));
        }

        [TestCase(0, 1)]
        [TestCase(500, 1)]
        [TestCase(1000, 1)]
        [TestCase(250, 2)]
        [TestCase(750, 2)]
        [TestCase(167, 3)]     // 500 / 3 = 166.67, 0.33 ms off the third
        [TestCase(125, 4)]
        [TestCase(83, 6)]      // 500 / 6 = 83.33
        [TestCase(63, 8)]      // 500 / 8 = 62.5
        [TestCase(42, 12)]     // 500 / 12 = 41.67
        [TestCase(31, 16)]     // 500 / 16 = 31.25
        public void TestGlobalDivisorOnTheGrid(int timeMs, int expected)
        {
            Assert.That(SnapColouring.GlobalDivisor(Ms(timeMs), Grid), Is.EqualTo(expected));
        }

        [TestCase(4, 1)]       // 4 ms past a beat is inside the tolerance
        [TestCase(496, 1)]
        [TestCase(254, 2)]
        [TestCase(5, 0)]       // exactly 5 ms is outside: the distance must be smaller
        [TestCase(6, 0)]
        [TestCase(256, 0)]     // 6 ms from the half, and from every finer line nearby
        [TestCase(494, 0)]
        public void TestGlobalToleranceIsFiveMillisecondsExclusive(int timeMs, int expected)
        {
            Assert.That(SnapColouring.GlobalDivisor(Ms(timeMs), Grid), Is.EqualTo(expected));
        }

        [Test]
        public void TestGlobalDivisorHalvesTheBeatWithDenominatorEight()
        {
            var eighths = new SnapTimingPoint(Ms(0), 120.0, 8);

            Assert.That(SnapColouring.GlobalDivisor(Ms(250), eighths), Is.EqualTo(1));
            Assert.That(SnapColouring.GlobalDivisor(Ms(125), eighths), Is.EqualTo(2));
            Assert.That(SnapColouring.GlobalDivisor(Ms(250), Grid), Is.EqualTo(2));
        }

        [Test]
        public void TestGlobalDivisorMeasuresFromTheTimingPoint()
        {
            var offset = new SnapTimingPoint(Ms(1000), 120.0, 4);

            Assert.That(SnapColouring.GlobalDivisor(Ms(1000), offset), Is.EqualTo(1));
            Assert.That(SnapColouring.GlobalDivisor(Ms(1250), offset), Is.EqualTo(2));
            Assert.That(SnapColouring.GlobalDivisor(Ms(1125), offset), Is.EqualTo(4));
            // Before the point the grid extends backwards.
            Assert.That(SnapColouring.GlobalDivisor(Ms(500), offset), Is.EqualTo(1));
            Assert.That(SnapColouring.GlobalDivisor(Ms(750), offset), Is.EqualTo(2));
        }

        [Test]
        public void TestGlobalDivisorIsZeroWithoutAUsableTimingPoint()
        {
            Assert.That(SnapColouring.GlobalDivisor(Ms(500), null), Is.EqualTo(0));
            Assert.That(SnapColouring.GlobalDivisor(Ms(500), new SnapTimingPoint(Ms(0), 0.0, 4)), Is.EqualTo(0));
        }

        [Test]
        public void TestPointAtPicksTheLastPointNotAfterTheTime()
        {
            var first = new SnapTimingPoint(Ms(1000), 120.0, 4);
            var second = new SnapTimingPoint(Ms(5000), 240.0, 4);
            var points = new[] { first, second };

            Assert.That(SnapColouring.PointAt(points, Ms(500)), Is.EqualTo(first), "before the first point uses the first");
            Assert.That(SnapColouring.PointAt(points, Ms(1000)), Is.EqualTo(first));
            Assert.That(SnapColouring.PointAt(points, Ms(4999)), Is.EqualTo(first));
            Assert.That(SnapColouring.PointAt(points, Ms(5000)), Is.EqualTo(second));
            Assert.That(SnapColouring.PointAt(points, Ms(9000)), Is.EqualTo(second));
            Assert.That(SnapColouring.PointAt(new List<SnapTimingPoint>(), TimeSpan.Zero), Is.Null);
        }

        // Each gap is measured from a time that is off the grid (1013 is 13 ms past a beat), so only the gap can match.
        [TestCase(500, 1)]     // exactly 1 beat
        [TestCase(498, 1)]     // 0.996 beats is at least 0.995
        [TestCase(1250, 1)]    // 2.5 beats is not reduced to a half
        [TestCase(250, 2)]
        [TestCase(167, 3)]     // 0.334 beats vs 0.3333
        [TestCase(124, 4)]     // 0.248 beats vs 0.25
        [TestCase(83, 6)]      // 0.166 beats vs 0.1667
        [TestCase(63, 8)]      // 0.126 beats vs 0.125
        [TestCase(42, 12)]     // 0.084 beats vs 0.0833
        [TestCase(31, 16)]     // 0.062 beats vs 0.0625
        public void TestRelativeDivisorFromTheGap(int gapMs, int expected)
        {
            Assert.That(SnapColouring.RelativeDivisor(Ms(1013), Ms(1013 - gapMs), Grid), Is.EqualTo(expected));
        }

        [Test]
        public void TestRelativeDivisorUsesTheDistanceInEitherDirection()
        {
            Assert.That(SnapColouring.RelativeDivisor(Ms(513), Ms(763), Grid), Is.EqualTo(2));
            Assert.That(SnapColouring.RelativeDivisor(Ms(513), Ms(263), Grid), Is.EqualTo(2));
        }

        [Test]
        public void TestRelativeDivisorFallsBackToTheGridWhenTheGapMatchesNothing()
        {
            // 120 ms is 0.24 beats, 0.01 from a quarter and outside the 0.005 tolerance.
            Assert.That(SnapColouring.RelativeDivisor(Ms(1013), Ms(893), Grid), Is.EqualTo(0));
            // 497 ms is 0.994 beats, just short of a whole beat, and 1013 is off the grid.
            Assert.That(SnapColouring.RelativeDivisor(Ms(1013), Ms(516), Grid), Is.EqualTo(0));
            // The same unmatched gap at an on-grid time takes the grid's answer: 250 is a half.
            Assert.That(SnapColouring.RelativeDivisor(Ms(250), Ms(130), Grid), Is.EqualTo(2));
        }

        [Test]
        public void TestRelativeDivisorWithoutReferenceOrTimingPointUsesTheGrid()
        {
            Assert.That(SnapColouring.RelativeDivisor(Ms(250), null, Grid), Is.EqualTo(2));
            Assert.That(SnapColouring.RelativeDivisor(Ms(250), Ms(0), null), Is.EqualTo(0));
            Assert.That(SnapColouring.RelativeDivisor(Ms(250), Ms(0), new SnapTimingPoint(Ms(0), 0.0, 4)), Is.EqualTo(0));
        }

        [Test]
        public void TestNeighbourIndexSortsAndFindsStrictNeighbours()
        {
            var index = Starts(891, 100, 225, 225, 391);

            Assert.That(index.Previous(Ms(225)), Is.EqualTo(Ms(100)), "a duplicate of the time itself is not a neighbour");
            Assert.That(index.Next(Ms(225)), Is.EqualTo(Ms(391)));
            Assert.That(index.Previous(Ms(100)), Is.Null);
            Assert.That(index.Next(Ms(891)), Is.Null);
            Assert.That(index.Previous(Ms(500)), Is.EqualTo(Ms(391)));
            Assert.That(index.Next(Ms(500)), Is.EqualTo(Ms(891)));
        }

        [Test]
        public void TestNeighbourIndexNearestPicksPreviousOnATieAndTheOnlySide()
        {
            var index = Starts(100, 200, 225, 891);

            Assert.That(Starts(100, 200).Nearest(Ms(150)), Is.EqualTo(Ms(100)), "equal distance picks the previous");
            Assert.That(index.Nearest(Ms(210)), Is.EqualTo(Ms(200)), "closer previous");
            Assert.That(index.Nearest(Ms(222)), Is.EqualTo(Ms(225)), "closer next");
            Assert.That(index.Nearest(Ms(100)), Is.EqualTo(Ms(200)), "only a later neighbour");
            Assert.That(index.Nearest(Ms(891)), Is.EqualTo(Ms(225)), "only an earlier neighbour");
            Assert.That(Starts().Nearest(Ms(500)), Is.Null);
            Assert.That(Starts(500).Nearest(Ms(500)), Is.Null, "the time itself is not a neighbour");
        }

        [Test]
        public void TestNearestModeUsesTheClosestNote()
        {
            // 513: previous 0 is 513 ms away (a whole beat), next 763 is 250 ms away (a half). The closer one decides.
            Assert.That(SnapColouring.Divisor(Ms(513), RelativeSnapMode.Nearest, Starts(0, 513, 763), GridPoints), Is.EqualTo(2));
            // Tie at 250 ms each side: both give a half either way.
            Assert.That(SnapColouring.Divisor(Ms(1013), RelativeSnapMode.Nearest, Starts(763, 1013, 1263), GridPoints), Is.EqualTo(2));
        }

        [Test]
        public void TestNearestModeWithNoOtherNoteUsesTheGrid()
        {
            Assert.That(SnapColouring.Divisor(Ms(250), RelativeSnapMode.Nearest, Starts(250), GridPoints), Is.EqualTo(2));
            Assert.That(SnapColouring.Divisor(Ms(513), RelativeSnapMode.Nearest, Starts(513), GridPoints), Is.EqualTo(0));
        }

        [Test]
        public void TestForwardModeUsesTheNextNoteAndGivesOneForTheLast()
        {
            var index = Starts(263, 513, 1513);

            // Nearest sees 263 (a half behind); forward sees only 1513, 1000 ms ahead (more than a beat).
            Assert.That(SnapColouring.Divisor(Ms(513), RelativeSnapMode.Nearest, index, GridPoints), Is.EqualTo(2));
            Assert.That(SnapColouring.Divisor(Ms(513), RelativeSnapMode.Forward, index, GridPoints), Is.EqualTo(1));
            // Next 250 ms ahead is a half.
            Assert.That(SnapColouring.Divisor(Ms(263), RelativeSnapMode.Forward, index, GridPoints), Is.EqualTo(2));
            // The last note has no next note: 1, although 1513 is off the grid.
            Assert.That(SnapColouring.Divisor(Ms(1513), RelativeSnapMode.Forward, index, GridPoints), Is.EqualTo(1));
            Assert.That(SnapColouring.Divisor(Ms(513), RelativeSnapMode.Forward, Starts(513), GridPoints), Is.EqualTo(1));
        }

        [Test]
        public void TestGlobalModeIgnoresNeighbours()
        {
            var index = Starts(1013, 1263);

            Assert.That(SnapColouring.Divisor(Ms(1013), RelativeSnapMode.Nearest, index, GridPoints), Is.EqualTo(2));
            Assert.That(SnapColouring.Divisor(Ms(1013), RelativeSnapMode.Global, index, GridPoints), Is.EqualTo(0));
            Assert.That(SnapColouring.Divisor(Ms(250), RelativeSnapMode.Global, Starts(250, 260), GridPoints), Is.EqualTo(2));
        }

        [Test]
        public void TestMissingNeighbourIndexUsesTheGridInEveryMode()
        {
            foreach (var mode in new[] { RelativeSnapMode.Nearest, RelativeSnapMode.Forward, RelativeSnapMode.Global })
                Assert.That(SnapColouring.Divisor(Ms(250), mode, null, GridPoints), Is.EqualTo(2), mode.ToString());
        }

        [Test]
        public void TestDivisorIsNullWithoutTimingPoints()
        {
            var none = new List<SnapTimingPoint>();
            var index = Starts(0, 250);

            foreach (var mode in new[] { RelativeSnapMode.Nearest, RelativeSnapMode.Forward, RelativeSnapMode.Global })
            {
                Assert.That(SnapColouring.Divisor(Ms(250), mode, index, none), Is.Null, mode.ToString());
                Assert.That(SnapColouring.Divisor(Ms(250), mode, null, none), Is.Null, mode.ToString());
            }
        }

        [Test]
        public void TestDivisorUsesTheTimingPointInForceAtTheTime()
        {
            // 240 BPM from 2000 ms is a 250 ms beat, so a note 125 ms after the change is a half.
            var points = new[] { Grid, new SnapTimingPoint(Ms(2000), 240.0, 4) };

            Assert.That(SnapColouring.Divisor(Ms(2125), RelativeSnapMode.Global, null, points), Is.EqualTo(2));
            Assert.That(SnapColouring.Divisor(Ms(2125), RelativeSnapMode.Nearest, Starts(2000, 2125), points), Is.EqualTo(2));
            // Before the change the 500 ms beat applies: 125 ms is a quarter.
            Assert.That(SnapColouring.Divisor(Ms(125), RelativeSnapMode.Global, null, points), Is.EqualTo(4));
        }

        [Test]
        public void TestRelativeSnapModeStrings()
        {
            Assert.That(RelativeSnapModes.Parse("nearest"), Is.EqualTo(RelativeSnapMode.Nearest));
            Assert.That(RelativeSnapModes.Parse("forward"), Is.EqualTo(RelativeSnapMode.Forward));
            Assert.That(RelativeSnapModes.Parse("global"), Is.EqualTo(RelativeSnapMode.Global));
            // The game takes the global rule for a name it does not know, and forward when none is stored.
            Assert.That(RelativeSnapModes.Parse("backward"), Is.EqualTo(RelativeSnapMode.Global));
            Assert.That(RelativeSnapModes.Parse(""), Is.EqualTo(RelativeSnapMode.Global));
            Assert.That(RelativeSnapModes.Parse(null), Is.EqualTo(RelativeSnapMode.Forward));

            Assert.That(RelativeSnapModes.Format(RelativeSnapMode.Nearest), Is.EqualTo("nearest"));
            Assert.That(RelativeSnapModes.Format(RelativeSnapMode.Forward), Is.EqualTo("forward"));
            Assert.That(RelativeSnapModes.Format(RelativeSnapMode.Global), Is.EqualTo("global"));
        }

        [Test]
        public void TestDefaultPaletteMatchesTheGame()
        {
            var expected = new Dictionary<int, string>
            {
                [1] = "#ff4444", [2] = "#6666ff", [3] = "#cc44cc", [4] = "#ffff44",
                [6] = "#cc44cc", [8] = "#ff8844", [12] = "#44ffff", [16] = "#44ff44",
            };
            foreach (var (divisor, hex) in expected)
                Assert.That(SnapPalette.Default.ColourFor(divisor), Is.EqualTo(Colour4.FromHex(hex)), $"1/{divisor}");

            Assert.That(SnapPalette.Default.ColourFor(0), Is.EqualTo(Colour4.White));
            Assert.That(SnapPalette.Default.ColourFor(5), Is.EqualTo(Colour4.White));
        }

        [Test]
        public void TestCustomPaletteIsUsedRawAndMissingDivisorsAreWhite()
        {
            var palette = SnapPalette.FromTable(new Dictionary<string, Colour4>
            {
                ["1"] = Colour4.Blue,
                ["12"] = Colour4.Green,
                ["default"] = Colour4.Black,
                ["0"] = Colour4.Black,
            });

            Assert.That(palette.ColourFor(1), Is.EqualTo(Colour4.Blue));
            Assert.That(palette.ColourFor(12), Is.EqualTo(Colour4.Green));
            Assert.That(palette.ColourFor(4), Is.EqualTo(Colour4.White), "no fallback to the default yellow");
            Assert.That(palette.ColourFor(0), Is.EqualTo(Colour4.White), "unrecognised and non-numeric keys give white");
            Assert.That(SnapPalette.FromTable(new Dictionary<string, Colour4>()).ColourFor(1), Is.EqualTo(Colour4.White));
        }

        private static SimultaneityEvent Tap(string key, int timeMs) => new(key, Ms(timeMs), false);

        private static SimultaneityEvent Hold(string key, int timeMs) => new(key, Ms(timeMs), true);

        [Test]
        public void TestTwoKeysWithinOneMillisecondAreSimultaneous()
        {
            var notes = new SimultaneousNotes(new[] { Tap("A", 1000), Tap("S", 1001) }, false);

            Assert.That(notes.IsSimultaneous(Ms(999)), Is.False);
            Assert.That(notes.IsSimultaneous(Ms(1000)), Is.True);
            Assert.That(notes.IsSimultaneous(Ms(1001)), Is.True);
            Assert.That(notes.IsSimultaneous(Ms(1002)), Is.False);
        }

        [Test]
        public void TestKeysTwoMillisecondsApartAreNotSimultaneous()
        {
            var notes = new SimultaneousNotes(new[] { Tap("A", 1000), Tap("S", 1002) }, false);

            Assert.That(notes.IsSimultaneous(Ms(1000)), Is.False);
            Assert.That(notes.IsSimultaneous(Ms(1002)), Is.False);
        }

        [Test]
        public void TestSameKeyTwiceIsNotSimultaneous()
        {
            var notes = new SimultaneousNotes(new[] { Tap("A", 1000), Tap("A", 1001), Tap("A", 1000) }, false);

            Assert.That(notes.IsSimultaneous(Ms(1000)), Is.False);
            Assert.That(notes.IsSimultaneous(Ms(1001)), Is.False);
        }

        [Test]
        public void TestEventsAtTheSameTimeOnDifferentKeysAreSimultaneous()
        {
            var notes = new SimultaneousNotes(new[] { Tap("S", 500), Tap("A", 500) }, false);

            Assert.That(notes.IsSimultaneous(Ms(500)), Is.True);
        }

        [Test]
        public void TestClusterWindowIsAnchoredAtItsFirstTime()
        {
            // A@1000 starts a cluster that takes S@1001; D@1002 is 2 ms from the anchor, so it opens a new one with F@1003.
            var notes = new SimultaneousNotes(
                new[] { Tap("F", 1003), Tap("A", 1000), Tap("D", 1002), Tap("S", 1001) }, false);

            Assert.That(notes.IsSimultaneous(Ms(1000)), Is.True);
            Assert.That(notes.IsSimultaneous(Ms(1001)), Is.True);
            Assert.That(notes.IsSimultaneous(Ms(1002)), Is.True);
            Assert.That(notes.IsSimultaneous(Ms(1003)), Is.True);
            Assert.That(notes.IsSimultaneous(Ms(1004)), Is.False);
        }

        [Test]
        public void TestChainLeavesALoneTrailingEventOutside()
        {
            // D@1002 is 2 ms from the anchor at 1000, so it opens a cluster of its own with no second key.
            var notes = new SimultaneousNotes(new[] { Tap("A", 1000), Tap("S", 1001), Tap("D", 1002) }, false);

            Assert.That(notes.IsSimultaneous(Ms(1001)), Is.True);
            Assert.That(notes.IsSimultaneous(Ms(1002)), Is.False);
        }

        [Test]
        public void TestHoldStartsAndEndsTakePart()
        {
            // The hold on A runs 1000 to 2000. S@1001 meets its start, and S@2001 meets its end.
            var events = new[] { Hold("A", 1000), Hold("A", 2000), Tap("S", 1001), Tap("S", 2001) };
            var notes = new SimultaneousNotes(events, false);

            Assert.That(notes.IsSimultaneous(Ms(1000)), Is.True, "hold start");
            Assert.That(notes.IsSimultaneous(Ms(1001)), Is.True);
            Assert.That(notes.IsSimultaneous(Ms(1500)), Is.False, "between the start and the end");
            Assert.That(notes.IsSimultaneous(Ms(2000)), Is.True, "hold end");
            Assert.That(notes.IsSimultaneous(Ms(2001)), Is.True);
        }

        [Test]
        public void TestIgnoreHoldsSkipsHoldEventsEntirely()
        {
            var events = new[] { Hold("A", 1000), Hold("A", 2000), Tap("S", 1001), Tap("S", 2001), Tap("D", 3000), Tap("F", 3001) };
            var notes = new SimultaneousNotes(events, true);

            Assert.That(notes.IsSimultaneous(Ms(1000)), Is.False);
            Assert.That(notes.IsSimultaneous(Ms(1001)), Is.False);
            Assert.That(notes.IsSimultaneous(Ms(2000)), Is.False);
            Assert.That(notes.IsSimultaneous(Ms(2001)), Is.False);
            Assert.That(notes.IsSimultaneous(Ms(3000)), Is.True, "plain taps still count");
        }

        [Test]
        public void TestNoEventsAreNeverSimultaneous()
        {
            var notes = new SimultaneousNotes(new List<SimultaneityEvent>(), false);

            Assert.That(notes.IsSimultaneous(Ms(0)), Is.False);
            Assert.That(notes.IsSimultaneous(Ms(1000)), Is.False);
        }

        [Test]
        public void TestSeveralSeparateClustersAreAllFound()
        {
            var events = new[]
            {
                Tap("A", 100), Tap("S", 100),
                Tap("D", 5000), Tap("F", 5001),
                Tap("J", 9000),
            };
            var notes = new SimultaneousNotes(events, false);

            Assert.That(notes.IsSimultaneous(Ms(100)), Is.True);
            Assert.That(notes.IsSimultaneous(Ms(5000)), Is.True);
            Assert.That(notes.IsSimultaneous(Ms(5001)), Is.True);
            Assert.That(notes.IsSimultaneous(Ms(9000)), Is.False);
            Assert.That(notes.IsSimultaneous(Ms(2500)), Is.False);
        }
    }
}
