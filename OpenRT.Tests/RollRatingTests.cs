using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Rating;

namespace OpenRT.Tests
{
    /// <summary>The lane calculators read a roll as the fewest presses that keep it alive.</summary>
    [TestFixture]
    public class RollRatingTests
    {
        private static HitNote Note(string type, byte column, double start, double end) => new()
        {
            Column = column,
            TypeString = type,
            RawStartTime = TimeSpan.FromMilliseconds(start),
            EndTime = TimeSpan.FromMilliseconds(end)
        };

        private static BeatmapDifficulty Chart(params HitNote[] notes) => new()
        {
            Mode = GameMode.Vsrg,
            KeyCount = 4,
            Notes = notes.ToList()
        };

        private static List<double> Presses(double rate, double start, double end) =>
            RollPresses.AsTaps(new List<HitNote> { Note("roll", 2, start, end) }, rate)!
                .Select(note => note.StartTime.TotalMilliseconds)
                .ToList();

        [TestCase(1.0, 1000, 1500, new double[] { 1000 })]
        [TestCase(1.0, 1000, 1501, new double[] { 1000, 1500 })]
        [TestCase(1.0, 1000, 3000, new double[] { 1000, 1500, 2000, 2500 })]
        [TestCase(2.0, 1000, 3000, new double[] { 1000, 2000 })]
        [TestCase(0.5, 1000, 2000, new double[] { 1000, 1250, 1500, 1750 })]
        public void ARollIsAPressEveryHalfSecondOfRealTime(double rate, double start, double end, double[] presses)
        {
            Assert.That(Presses(rate, start, end), Is.EqualTo(presses));
        }

        [Test]
        public void AChartWithoutRollsIsReadAsItIs()
        {
            var notes = new List<HitNote> { Note("tap", 0, 0, 0), Note("hold", 1, 0, 4000) };

            Assert.That(RollPresses.AsTaps(notes, 1.0), Is.SameAs(notes));
        }

        [Test]
        public void ARollIsRatedAsItsPresses()
        {
            var roll = Chart(Enumerable.Range(0, 8)
                .Select(i => Note("roll", (byte)(i % 4), i * 3000.0, i * 3000.0 + 2000)).ToArray());
            var taps = Chart(Enumerable.Range(0, 8)
                .SelectMany(i => Enumerable.Range(0, 4).Select(p => Note("tap", (byte)(i % 4), i * 3000.0 + p * 500, i * 3000.0 + p * 500)))
                .ToArray());
            var holds = Chart(roll.Notes.Select(n => Note("hold", n.Column, n.StartTime.TotalMilliseconds, n.EffectiveEndTime.TotalMilliseconds)).ToArray());

            foreach (ISkillsetRatingCalculator calculator in new[] { MultiKeyRatingCalculator.Instance })
            {
                Assert.That(calculator.Calculate(roll, 1.0).Overall, Is.EqualTo(calculator.Calculate(taps, 1.0).Overall));
                Assert.That(calculator.Calculate(roll, 1.0).Overall, Is.Not.EqualTo(calculator.Calculate(holds, 1.0).Overall));
            }
            Assert.That(
                VsrgBaselineRatingCalculator.Instance.Calculate(roll, 1.0),
                Is.EqualTo(VsrgBaselineRatingCalculator.Instance.Calculate(taps, 1.0)));
        }

        [Test]
        public void ARateSweepOfARollIsItsRatingAtEachSpeed()
        {
            var chart = Chart(Note("roll", 0, 0, 2000), Note("roll", 3, 1000, 4000), Note("tap", 1, 4100, 4100));
            double[] rates = { 0.7, 1.0, 1.5 };

            var sweep = MultiKeyRatingCalculator.Instance.CalculateRateSweep(chart, rates);

            Assert.That(
                sweep.Entries.Select(e => e.Breakdown.Overall),
                Is.EqualTo(rates.Select(rate => MultiKeyRatingCalculator.Instance.CalculateBreakdown(chart, rate).Overall)));
        }
    }
}
