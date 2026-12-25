using System;
using System.Collections.Generic;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Gameplay;

namespace OpenRT.Tests.Gameplay
{
    [TestFixture]
    public class BeatGridTests
    {
        // The division of each of the 48 steps of a beat, written out: 0 is a step on none of the named grids.
        private static readonly int[] DivisionOfStep =
        {
            1, 0, 0, 16, 12, 0, 8, 0, 6, 16, 0, 0, 4, 0, 0, 16, 3, 0, 8, 0, 12, 16, 0, 0,
            2, 0, 0, 16, 12, 0, 8, 0, 3, 16, 0, 0, 4, 0, 0, 16, 6, 0, 8, 0, 12, 16, 0, 0
        };

        private static TimeSpan Ms(double milliseconds) => ChartTime.FromMilliseconds(milliseconds);

        private static BeatmapDifficulty Chart(params (double TimeMs, double Bpm)[] points)
        {
            var chart = new BeatmapDifficulty { KeyCount = 4, Mode = GameMode.Vsrg };
            foreach (var (time, bpm) in points)
                chart.TimingPoints.Add(new TimingPoint { Time = Ms(time), Bpm = bpm });
            return chart;
        }

        private static BeatAnchor Anchor(double timeMs, double beat, double bpm) => new(Ms(timeMs).Ticks, beat, 60000.0 / bpm);

        // Every step of the given beats, its time and the timing point's in whole milliseconds, against the table.
        private static List<string> WrongSteps(double bpm, double offsetMs, Func<double, double> whole, params int[] beats)
        {
            var grid = BeatGrid.Of(Chart((whole(offsetMs), bpm)));
            var wrong = new List<string>();
            foreach (int beat in beats)
            {
                for (int step = 0; step < 48; step++)
                {
                    double time = offsetMs + (beat + step / 48.0) * (60000.0 / bpm);
                    int? division = grid.DivisionAt(Ms(whole(time)));
                    if (division != DivisionOfStep[step]) wrong.Add($"beat {beat} step {step}: {division}");
                }
            }
            return wrong;
        }

        [TestCase(60.0)]
        [TestCase(180.0)]
        [TestCase(300.0)]
        [TestCase(400.0)]
        public void EveryStepOfTheBeatKeepsItsDivisionInWholeMilliseconds(double bpm)
        {
            Assert.That(
                WrongSteps(bpm, 137.3, time => Math.Round(time, MidpointRounding.AwayFromZero), 0, 1, 7, 401),
                Is.Empty);
        }

        // A step lasts 1250 / BPM milliseconds, and a time rounded to the nearest millisecond is off by half of one at
        // most, so below 1250 BPM the nearest step is always the note's own.
        [Test]
        public void RoundedTimesKeepTheirStepUpTo1249Bpm()
        {
            int[] beats = new int[300];
            for (int i = 0; i < beats.Length; i++) beats[i] = i;

            Assert.That(WrongSteps(1249.0, 0.0, time => Math.Round(time, MidpointRounding.AwayFromZero), beats), Is.Empty);
            Assert.That(WrongSteps(1300.0, 0.0, time => Math.Round(time, MidpointRounding.AwayFromZero), beats), Is.Not.Empty);
        }

        // Cut off instead of rounded, a note and its timing point can be apart by almost a millisecond: half a step at 625 BPM.
        [Test]
        public void TimesCutToWholeMillisecondsKeepTheirStepUpTo624Bpm()
        {
            int[] beats = new int[300];
            for (int i = 0; i < beats.Length; i++) beats[i] = i;

            Assert.That(WrongSteps(624.0, 137.9, Math.Floor, beats), Is.Empty);
            Assert.That(WrongSteps(624.0, 137.0, Math.Floor, beats), Is.Empty);
            Assert.That(WrongSteps(800.0, 137.0, Math.Floor, beats), Is.Not.Empty);
        }

        [Test]
        public void TheCoarsestDivisionNamesAPlace()
        {
            Assert.Multiple(() =>
            {
                Assert.That(BeatDivision.Of(0.0), Is.EqualTo(1));
                Assert.That(BeatDivision.Of(12.5), Is.EqualTo(2));
                Assert.That(BeatDivision.Of(-0.25), Is.EqualTo(4));
                // Less than half a step short of the next beat is on it.
                Assert.That(BeatDivision.Of(0.999), Is.EqualTo(1));
                Assert.That(BeatDivision.Of(1.0 / 5.0), Is.EqualTo(0));
            });
        }

        [Test]
        public void ATimingPointInTheMiddleOfABeatStartsANewOne()
        {
            var grid = BeatGrid.Of(Chart((0.0, 120.0), (1250.0, 120.0)));

            Assert.That(grid.DivisionAt(Ms(1500.0)), Is.EqualTo(2), "a quarter second after the new point");
            Assert.That(grid.DivisionAt(Ms(750.0)), Is.EqualTo(2), "before it");
        }

        [Test]
        public void ANoteUnderAMillisecondBeforeATimingPointBelongsToIt()
        {
            var grid = BeatGrid.Of(Chart((0.0, 120.0), (1250.4, 120.0)));

            Assert.That(grid.DivisionAt(Ms(1250.0)), Is.EqualTo(1));
        }

        [Test]
        public void ANoteOnATimingPointStaysWithItBesideOneAMillisecondLater()
        {
            var grid = BeatGrid.Of(Chart((1000.0, 120.0), (1001.0, 100_000.0)));

            Assert.That(grid.DivisionAt(Ms(1000.0)), Is.EqualTo(1));
        }

        [Test]
        public void ANoteBeforeTheFirstTimingPointIsMeasuredBackFromIt()
        {
            var grid = BeatGrid.Of(Chart((1000.0, 120.0)));

            Assert.That(grid.DivisionAt(Ms(750.0)), Is.EqualTo(2));
        }

        // 120 BPM, a stop of 100 ms on beat 1, and 240 BPM from beat 2.5, which the timing points alone would take for a new beat.
        [Test]
        public void ACountedChartKeepsItsBeatThroughStopsAndTempoChanges()
        {
            var chart = Chart((0.0, 120.0), (1350.0, 240.0));
            chart.BeatAnchors = new[] { Anchor(0.0, 0.0, 120.0), Anchor(600.0, 1.0, 120.0), Anchor(1350.0, 2.5, 240.0) };
            var grid = BeatGrid.Of(chart);

            Assert.Multiple(() =>
            {
                Assert.That(grid.DivisionAt(Ms(500.0)), Is.EqualTo(1), "on the beat the chart stops on");
                Assert.That(grid.DivisionAt(Ms(1100.0)), Is.EqualTo(1), "beat 2, after the stop");
                Assert.That(grid.DivisionAt(Ms(1350.0)), Is.EqualTo(2), "the tempo changes on beat 2.5");
                Assert.That(grid.DivisionAt(Ms(1475.0)), Is.EqualTo(1), "beat 3 at the new tempo");
            });
        }

        [Test]
        public void AChartWithoutATempoHasNoDivision()
        {
            Assert.That(BeatGrid.Of(Chart()).DivisionAt(Ms(500.0)), Is.Null);
            Assert.That(BeatGrid.Of(Chart((0.0, 0.0))).DivisionAt(Ms(500.0)), Is.Null);
        }

        [Test]
        public void AChartWithoutTimingPointsUsesItsSongsTempo()
        {
            var chart = Chart();
            chart.ParentSet = new BeatmapSet { Meta = new BeatmapMeta { Bpm = 120.0, Offset = Ms(100.0) } };

            Assert.That(BeatGrid.Of(chart).DivisionAt(Ms(850.0)), Is.EqualTo(2));
        }
    }
}
