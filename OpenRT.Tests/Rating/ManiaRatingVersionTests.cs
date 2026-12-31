using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Rating;

namespace OpenRT.Tests.Rating
{
    /// <summary>Mania ratings kept by the game are told apart by the calculators' versions.</summary>
    [TestFixture]
    public class ManiaRatingVersionTests
    {
        // Jumps, a trill and a few long notes over every lane.
        private static BeatmapDifficulty Chart(int lanes, ulong scratches)
        {
            var chart = new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = lanes, ScratchMask = scratches, IsLoaded = true };
            chart.TimingPoints.Add(new TimingPoint { Time = TimeSpan.Zero, Bpm = 180.0 });
            for (int i = 0; i < 400; i++)
            {
                var at = TimeSpan.FromMilliseconds(500 + i * 90);
                bool held = i % 17 == 0;
                chart.Notes.Add(new HitNote { Column = (byte)(i * 3 % lanes), StartTime = at, EndTime = held ? at + TimeSpan.FromMilliseconds(60) : at, TypeString = held ? "hold" : "tap" });
                if (i % 5 == 0)
                    chart.Notes.Add(new HitNote { Column = (byte)((i * 3 + 1) % lanes), StartTime = at, EndTime = at, TypeString = "tap" });
            }
            return chart;
        }

        // A change that moves a number needs a new version, or cached ratings keep the old one: raise the version and record
        // the new version and numbers here.
        [Test]
        public void ChangedManiaRatingsNeedANewCalculatorVersion()
        {
            var charts = new[] { Chart(4, 0UL), Chart(7, 0UL), Chart(8, 1UL), Chart(16, 1UL | (1UL << 15)) };

            string Rated(Func<BeatmapDifficulty, ChartRatingResult> calculate) => string.Join(";",
                charts.Select(chart => FormattableString.Invariant($"{chart.Keymode.Label}={calculate(chart).Overall:F5}")));

            var multiKey = new MultiKeyRatingCalculator();
            var baseline = new VsrgBaselineRatingCalculator();
            Assert.That((MultiKeyRatingCalculator.DefaultCalcVersion, Rated(chart => multiKey.Calculate(chart, 1.0))),
                Is.EqualTo(("2026-12-31", "4K=22.99700;7K=28.57291;7K+1=28.57454;14K+2=36.60850")));
            Assert.That((VsrgBaselineRatingCalculator.DefaultCalcVersion, Rated(chart => baseline.Calculate(chart, 1.0))),
                Is.EqualTo(("2026-12-31", "4K=11.31091;7K=12.45469;7K+1=13.37513;14K+2=16.45247")));
        }
    }
}
