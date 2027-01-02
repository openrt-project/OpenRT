using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Rating;
using OpenRT.Rating.Official;

namespace OpenRT.Tests
{
    /// <summary>The results tile: Rhythm Score with the official ratings off, performance points with them on.</summary>
    [TestFixture]
    public class PlayRatingTests
    {
        private static BeatmapDifficulty Chart(int notes, double spacingMs)
        {
            var list = new List<HitNote>();
            const string keys = "asdfjkl;";
            for (int i = 0; i < notes; i++)
                list.Add(new HitNote { Key = keys[i % 8].ToString(), Time = ChartTime.FromMilliseconds(1000 + i * spacingMs), TypeString = "tap" });
            var difficulty = new BeatmapDifficulty { Name = "Chart", OverallDifficulty = 6, Notes = list };
            var set = new BeatmapSet
            {
                Meta = new BeatmapMeta { TimingPoints = { new TimingPoint { TimeSeconds = 0, Bpm = 150, TimeSignature = new[] { 4, 4 } } } },
                Difficulties = { difficulty }
            };
            difficulty.ParentSet = set;
            return difficulty;
        }

        private static string Fixed(double value) => value.ToString("0.00", CultureInfo.InvariantCulture);

        [Test]
        public void TheTileIsHeadedWithTheScoreOrThePerformancePoints()
        {
            Assert.That(RatingWords.Heading(official: false), Is.EqualTo(Texts.Results.PlayRating()));
            Assert.That(RatingWords.Heading(official: true), Is.EqualTo(Texts.Results.RhythmTyperPoints()));
        }

        [Test]
        public void WithTheOfficialRatingsOffTheTileShowsTheRhythmScore()
        {
            var chart = Chart(120, 100);
            var judgments = new JudgmentCounts(100, 10, 5, 3, 1, 1);
            var rr = RhythmRating.Rate(chart.ParentSet!, chart, 1.0).Rr!.Value;

            string? text = PlayRating.NumberFor(official: false, chart.ParentSet!, chart, 1.0, 96.5, judgments, OfficialMods.None);

            Assert.That(text, Is.EqualTo(Fixed(RhythmScore.Calculate(rr, 96.5))));
        }

        [Test]
        public void TheRhythmScoreUsesTheRateOfThePlay()
        {
            var chart = Chart(120, 100);
            var judgments = new JudgmentCounts(100, 10, 5, 3, 1, 1);

            string? normal = PlayRating.NumberFor(false, chart.ParentSet!, chart, 1.0, 96.5, judgments, OfficialMods.None);
            string? fast = PlayRating.NumberFor(false, chart.ParentSet!, chart, 1.5, 96.5, judgments, OfficialMods.DoubleTime);

            Assert.That(fast, Is.Not.EqualTo(normal));
        }

        [Test]
        public void ABeyondHumanChartHasNoNumber()
        {
            var chart = Chart(400, 5);
            var judgments = new JudgmentCounts(100, 10, 5, 3, 1, 1);
            Assert.That(RhythmRating.Rate(chart.ParentSet!, chart, 1.0).Status, Is.EqualTo(RatingStatus.Unrated), "the chart is beyond human play");

            Assert.That(PlayRating.NumberFor(false, chart.ParentSet!, chart, 1.0, 96.5, judgments, OfficialMods.None), Is.Null);
        }

        [Test]
        public void WithTheOfficialRatingsOnTheTileShowsThePerformancePointsOfThePlay()
        {
            var chart = Chart(120, 100);
            var judgments = new JudgmentCounts(100, 10, 5, 3, 1, 1);
            var expected = OfficialPerformance.Calculate(chart, 96.5, new OfficialJudgments(110, 5, 4, 1), OfficialMods.DoubleTime);

            string? text = PlayRating.NumberFor(official: true, chart.ParentSet!, chart, 1.5, 96.5, judgments, OfficialMods.DoubleTime);

            Assert.That(text, Is.EqualTo(Fixed(expected)));
            Assert.That(expected, Is.GreaterThan(0.0));
        }

        [Test]
        public void ThePerformancePointsFallWithAccuracyAndMisses()
        {
            var chart = Chart(120, 100);

            double clean = double.Parse(PlayRating.NumberFor(true, chart.ParentSet!, chart, 1.0, 99.0, new JudgmentCounts(110, 5, 3, 1, 0, 0), OfficialMods.None)!, CultureInfo.InvariantCulture);
            double sloppy = double.Parse(PlayRating.NumberFor(true, chart.ParentSet!, chart, 1.0, 90.0, new JudgmentCounts(60, 20, 20, 10, 5, 5), OfficialMods.None)!, CultureInfo.InvariantCulture);

            Assert.That(sloppy, Is.LessThan(clean));
        }

        [Test]
        public void TheFiveHitTiersMapToTheOfficialThreeInRankOrder()
        {
            var mapped = PlayRating.ToOfficial(new JudgmentCounts(Marvelous: 7, Perfect: 5, Great: 4, Good: 3, Bad: 2, Miss: 1));

            Assert.That(mapped, Is.EqualTo(new OfficialJudgments(Perfect: 12, Good: 4, Ok: 5, Miss: 1)));
        }

        [Test]
        public void AnUnloadedChartHasNoNumberInsteadOfThrowing()
        {
            var chart = Chart(10, 100);
            chart.IsLoaded = false;
            var warnings = new List<string>();

            var outcome = PlayRating.Evaluate(official: true, chart.ParentSet!, chart, 1.0, 96.5, new JudgmentCounts(1, 1, 1, 1, 1, 1), OfficialMods.None);
            string? text = PlayRating.NumberFor(official: true, chart.ParentSet!, chart, 1.0, 96.5, new JudgmentCounts(1, 1, 1, 1, 1, 1), OfficialMods.None, onWarning: warnings.Add);

            Assert.Multiple(() =>
            {
                Assert.That(outcome.Number, Is.Null);
                Assert.That(outcome.HasError, Is.True);
                Assert.That(outcome.ErrorCode, Is.EqualTo(PlayRating.PerformanceFailedCode));
                Assert.That(outcome.ErrorMessage, Is.Not.Null.And.Not.Empty);
                Assert.That(text, Is.Null);
                Assert.That(warnings, Has.Count.EqualTo(1));
                Assert.That(warnings[0], Does.StartWith($"[WARN] {PlayRating.PerformanceFailedCode}: {chart.Name}: "));
            });
        }

        [Test]
        public void RateOverloadReportsStructuredErrorAndInvokesDiagnosticCallbackOnFailure()
        {
            var chart = Chart(10, 100);
            chart.IsLoaded = false;
            var warnings = new List<string>();

            var outcome = PlayRating.Evaluate(official: true, chart.ParentSet!, chart, 1.25, 96.5, new JudgmentCounts(1, 1, 1, 1, 1, 1));
            string? text = PlayRating.NumberFor(official: true, chart.ParentSet!, chart, 1.25, 96.5, new JudgmentCounts(1, 1, 1, 1, 1, 1), onWarning: warnings.Add);

            Assert.Multiple(() =>
            {
                Assert.That(outcome.Number, Is.Null);
                Assert.That(outcome.HasError, Is.True);
                Assert.That(outcome.ErrorCode, Is.EqualTo(PlayRating.PerformanceFailedCode));
                Assert.That(text, Is.Null);
                Assert.That(warnings, Has.Count.EqualTo(1));
                Assert.That(warnings[0], Does.Contain(PlayRating.PerformanceFailedCode));
            });
        }

        [Test]
        public void OfficialPerformanceScalesTypingSectionsAndSupportsOdOverrideAtArbitraryRates()
        {
            var chart = Chart(120, 100);
            chart.TypingSections.Add(new TypingSection
            {
                StartTime = ChartTime.FromMilliseconds(20000),
                EndTime = ChartTime.FromMilliseconds(25000),
                Text = "typing section across rates"
            });
            var judgments = new JudgmentCounts(100, 10, 5, 3, 1, 1);

            double pp145 = double.Parse(PlayRating.NumberFor(true, chart.ParentSet!, chart, 1.45, 96.5, judgments)!, CultureInfo.InvariantCulture);
            double pp150 = double.Parse(PlayRating.NumberFor(true, chart.ParentSet!, chart, 1.50, 96.5, judgments)!, CultureInfo.InvariantCulture);
            double pp155 = double.Parse(PlayRating.NumberFor(true, chart.ParentSet!, chart, 1.55, 96.5, judgments)!, CultureInfo.InvariantCulture);
            Assert.That(pp145, Is.LessThan(pp150));
            Assert.That(pp150, Is.LessThan(pp155));

            string? withOdOverride = PlayRating.NumberFor(true, chart.ParentSet!, chart, 1.25, 96.5, judgments, overallDifficulty: 9.0);
            double expectedOverride = OfficialPerformance.Calculate(chart, 96.5, PlayRating.ToOfficial(judgments), 1.25, 9.0);
            Assert.That(withOdOverride, Is.EqualTo(Fixed(expectedOverride)));
        }
    }
}
