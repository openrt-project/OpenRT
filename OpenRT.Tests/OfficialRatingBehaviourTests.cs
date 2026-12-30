using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Mods;
using OpenRT.Rating.Official;

namespace OpenRT.Tests
{
    [TestFixture]
    public class OfficialRatingBehaviourTests
    {
        private static TimeSpan Ms(double milliseconds) => ChartTime.FromMilliseconds(milliseconds);

        private static HitNote Tap(string key, int timeMs, string type = "tap") =>
            new() { Key = key, StartTime = Ms(timeMs), TypeString = type };

        private static HitNote Hold(string key, int startMs, int endMs) =>
            new() { Key = key, StartTime = Ms(startMs), EndTime = Ms(endMs), TypeString = "hold" };

        private static BeatmapDifficulty Chart(double overallDifficulty, params HitNote[] notes) =>
            new() { OverallDifficulty = overallDifficulty, Notes = notes.ToList() };

        private static BeatmapDifficulty SteadyChart(double overallDifficulty = 6)
        {
            var notes = new List<HitNote>();
            string keys = "asdfjkl;";
            for (int i = 0; i < 80; i++) notes.Add(Tap(keys[i % keys.Length].ToString(), 1000 + i * 180));
            return Chart(overallDifficulty, notes.ToArray());
        }

        [TestCase("NC", OfficialMods.Nightcore)]
        [TestCase("nightcore", OfficialMods.Nightcore)]
        [TestCase("DT", OfficialMods.DoubleTime)]
        [TestCase("double-time", OfficialMods.DoubleTime)]
        [TestCase(" Half Time ", OfficialMods.HalfTime)]
        [TestCase("half_time", OfficialMods.HalfTime)]
        [TestCase("DC", OfficialMods.Daycore)]
        [TestCase("daycore", OfficialMods.Daycore)]
        [TestCase("NF", OfficialMods.None)]
        [TestCase("", OfficialMods.None)]
        [TestCase(null, OfficialMods.None)]
        public void ModNamesResolveTheWayTheGameResolvesThem(string? name, OfficialMods expected)
        {
            Assert.That(OfficialModResolver.Resolve(name), Is.EqualTo(expected));
        }

        [Test]
        public void SpeedRatesMapCleanlyToOfficialModsAtBoundary()
        {
            Assert.That(OfficialModResolver.TryFromRate(1.0), Is.EqualTo(OfficialMods.None));
            Assert.That(OfficialModResolver.TryFromRate(1.5), Is.EqualTo(OfficialMods.DoubleTime));
            Assert.That(OfficialModResolver.TryFromRate(0.75), Is.EqualTo(OfficialMods.HalfTime));
            Assert.That(OfficialModResolver.TryFromRate(1.25), Is.Null);
            Assert.That(OfficialModResolver.TryFromRate(0.0), Is.Null);
            Assert.That(OfficialModResolver.TryFromRate(double.NaN), Is.Null);

            Assert.That(OfficialModResolver.TryFromRatePermille(1000), Is.EqualTo(OfficialMods.None));
            Assert.That(OfficialModResolver.TryFromRatePermille(1500), Is.EqualTo(OfficialMods.DoubleTime));
            Assert.That(OfficialModResolver.TryFromRatePermille(750), Is.EqualTo(OfficialMods.HalfTime));
            Assert.That(OfficialModResolver.TryFromRatePermille(1150), Is.Null);

            foreach (int nearBoundary in new[] { 749, 751, 999, 1001, 1499, 1501 })
            {
                Assert.That(OfficialModResolver.TryFromRatePermille(nearBoundary), Is.Null, $"permille {nearBoundary}");
                Assert.That(OfficialModResolver.TryFromRate(nearBoundary / 1000.0), Is.Null, $"rate {nearBoundary / 1000.0}");
            }
        }

        [Test]
        public void AFastModWinsOverASlowOne()
        {
            Assert.That(OfficialModTransforms.SpeedMultiplier(OfficialMods.Nightcore | OfficialMods.HalfTime), Is.EqualTo(1.5));
            Assert.That(OfficialModTransforms.SpeedMultiplier(OfficialMods.Daycore), Is.EqualTo(0.75));
            Assert.That(OfficialModTransforms.SpeedMultiplier(OfficialMods.None), Is.EqualTo(1.0));
        }

        [Test]
        public void SpeedModsMoveTheOverallDifficultyAlongTheirLine()
        {
            Assert.That(OfficialModTransforms.TransformOverallDifficulty(5, OfficialMods.Nightcore), Is.EqualTo(4.445 + 0.667 * 5).Within(1e-12));
            Assert.That(OfficialModTransforms.TransformOverallDifficulty(5, OfficialMods.HalfTime), Is.EqualTo(-4.445 + 1.333 * 5).Within(1e-12));
            Assert.That(OfficialModTransforms.TransformOverallDifficulty(5, OfficialMods.None), Is.EqualTo(5.0));
        }

        [Test]
        public void TheOverallDifficultyStaysBetweenZeroAndEleven()
        {
            Assert.That(OfficialModTransforms.TransformOverallDifficulty(12.5, OfficialMods.None), Is.EqualTo(11.0));
            Assert.That(OfficialModTransforms.TransformOverallDifficulty(-3, OfficialMods.None), Is.EqualTo(0.0));
            Assert.That(OfficialModTransforms.TransformOverallDifficulty(10, OfficialMods.Nightcore), Is.EqualTo(11.0));
            Assert.That(OfficialModTransforms.TransformOverallDifficulty(0, OfficialMods.HalfTime), Is.EqualTo(0.0));
        }

        [Test]
        public void ACustomRateInterpolatesTowardTheSpeedLines()
        {
            Assert.That(OfficialModTransforms.TransformOverallDifficultyAtRate(5, 1), Is.EqualTo(5.0));
            Assert.That(OfficialModTransforms.TransformOverallDifficultyAtRate(5, 1.5), Is.EqualTo(4.445 + 0.667 * 5).Within(1e-12));
            Assert.That(OfficialModTransforms.TransformOverallDifficultyAtRate(5, 0.75), Is.EqualTo(-4.445 + 1.333 * 5).Within(1e-12));
            Assert.That(OfficialModTransforms.TransformOverallDifficultyAtRate(5, 1.25), Is.EqualTo(5 + 0.5 * (4.445 + 0.667 * 5 - 5)).Within(1e-12));
        }

        [Test]
        public void NoteTimesBecomeSecondsAndFollowTheSpeed()
        {
            var difficulty = Chart(5, Tap("a", 3000), Hold("s", 6000, 9000));

            var normal = OfficialFormulaInput.FromDifficulty(difficulty, OfficialMods.None);
            Assert.That(normal.Notes[0].StartTime, Is.EqualTo(3.0));
            Assert.That(normal.Notes[0].EndTime, Is.Null);
            Assert.That(normal.Notes[1].EndTime, Is.EqualTo(9.0));

            var fast = OfficialFormulaInput.FromDifficulty(difficulty, OfficialMods.Nightcore);
            Assert.That(fast.Notes[0].StartTime, Is.EqualTo(2.0));
            Assert.That(fast.Notes[1].EndTime, Is.EqualTo(6.0));
        }

        [Test]
        public void StartTimeFallsBackToTimeWhenItIsAbsentOrZero()
        {
            var difficulty = Chart(5,
                new HitNote { Key = "a", Time = Ms(2500) },
                new HitNote { Key = "s", RawStartTime = Ms(0), Time = Ms(1500) },
                new HitNote { Key = "d", RawStartTime = Ms(4000), Time = Ms(9999) });

            var input = OfficialFormulaInput.FromDifficulty(difficulty, OfficialMods.None);

            Assert.That(input.Notes.Select(n => n.StartTime), Is.EqualTo(new[] { 2.5, 1.5, 4.0 }));
        }

        [Test]
        public void TheNoteTypeIsCarriedAsWritten()
        {
            var difficulty = Chart(5, Tap("a", 100, "Tap"), Tap("s", 200, "catch"));

            var input = OfficialFormulaInput.FromDifficulty(difficulty, OfficialMods.None);

            Assert.That(input.Notes.Select(n => n.Type), Is.EqualTo(new[] { "Tap", "catch" }));
        }

        [Test]
        public void EveryRateScalesBothNotesAndTypingSectionsConsistently()
        {
            var difficulty = Chart(5, Tap("a", 3000));
            difficulty.TypingSections.Add(new TypingSection { Text = "hi", StartTime = Ms(6000), EndTime = Ms(9000) });

            var rated = OfficialFormulaInput.FromDifficulty(difficulty, 2.0);
            Assert.That(rated.Notes[0].StartTime, Is.EqualTo(1.5));
            Assert.That(rated.TypingSections[0].StartTime, Is.EqualTo(3.0));
            Assert.That(rated.TypingSections[0].EndTime, Is.EqualTo(4.5));

            var modded = OfficialFormulaInput.FromDifficulty(difficulty, OfficialMods.DoubleTime);
            var dtByRate = OfficialFormulaInput.FromDifficulty(difficulty, 1.5);
            Assert.That(dtByRate.TypingSections[0].StartTime, Is.EqualTo(modded.TypingSections[0].StartTime));
            Assert.That(dtByRate.TypingSections[0].EndTime, Is.EqualTo(modded.TypingSections[0].EndTime));
            Assert.That(dtByRate.OverallDifficulty, Is.EqualTo(modded.OverallDifficulty));

            var htModded = OfficialFormulaInput.FromDifficulty(difficulty, OfficialMods.HalfTime);
            var htByRate = OfficialFormulaInput.FromDifficulty(difficulty, 0.75);
            Assert.That(htByRate.TypingSections[0].StartTime, Is.EqualTo(htModded.TypingSections[0].StartTime));
            Assert.That(htByRate.TypingSections[0].EndTime, Is.EqualTo(htModded.TypingSections[0].EndTime));
            Assert.That(htByRate.OverallDifficulty, Is.EqualTo(htModded.OverallDifficulty));
        }

        [Test]
        public void TypingSectionsScaleSmoothlyAcrossSpeedsWithoutHalfTimeOrDoubleTimeJump()
        {
            var difficulty = SteadyChart(6.0);
            difficulty.TypingSections.Add(new TypingSection { Text = "type this section smoothly", StartTime = Ms(20000), EndTime = Ms(26000) });
            difficulty.TypingSections.Add(new TypingSection { Text = "another typing section", StartTime = Ms(30000), EndTime = Ms(35000) });

            Assert.That(OfficialStarRating.Calculate(difficulty, 0.75), Is.EqualTo(OfficialStarRating.Calculate(difficulty, OfficialMods.HalfTime)));
            Assert.That(OfficialStarRating.Calculate(difficulty, 1.00), Is.EqualTo(OfficialStarRating.Calculate(difficulty, OfficialMods.None)));
            Assert.That(OfficialStarRating.Calculate(difficulty, 1.50), Is.EqualTo(OfficialStarRating.Calculate(difficulty, OfficialMods.DoubleTime)));

            double[] rates = { 0.70, 0.75, 0.80, 1.00, 1.25, 1.45, 1.50, 1.55 };
            double[] stars = rates.Select(r => OfficialStarRating.Calculate(difficulty, r)).ToArray();
            for (int i = 1; i < stars.Length; i++)
            {
                Assert.That(stars[i], Is.GreaterThan(stars[i - 1]),
                    $"stars should rise smoothly from {rates[i - 1]:0.00}x to {rates[i]:0.00}x");
            }

            // No artificial step discontinuity at 0.75x or 1.50x: neighboring 0.05x steps stay proportionate.
            double stepBeforeHt = stars[1] - stars[0];
            double stepAfterHt = stars[2] - stars[1];
            Assert.That(Math.Abs(stepAfterHt - stepBeforeHt), Is.LessThan(0.05));

            double stepBeforeDt = stars[6] - stars[5];
            double stepAfterDt = stars[7] - stars[6];
            Assert.That(Math.Abs(stepAfterDt - stepBeforeDt), Is.LessThan(0.05));
        }

        [Test]
        public void OverallDifficultyOverrideWorksAtEverySpeedForStarsAndPerformance()
        {
            var chart = SteadyChart(6.0);
            chart.TypingSections.Add(new TypingSection { Text = "typing section", StartTime = Ms(20000), EndTime = Ms(24000) });
            var sameAtOd9 = SteadyChart(9.0);
            sameAtOd9.TypingSections.Add(new TypingSection { Text = "typing section", StartTime = Ms(20000), EndTime = Ms(24000) });
            var judgments = new OfficialJudgments(70, 6, 3, 1);

            foreach (double rate in new[] { 0.50, 0.75, 0.80, 1.00, 1.25, 1.45, 1.50, 1.55, 2.00 })
            {
                Assert.That(
                    OfficialStarRating.Calculate(chart, rate, 9.0),
                    Is.EqualTo(OfficialStarRating.Calculate(sameAtOd9, rate)),
                    $"stars at {rate:0.00}x");
                Assert.That(
                    OfficialPerformance.Calculate(chart, 96.5, judgments, rate, 9.0),
                    Is.EqualTo(OfficialPerformance.Calculate(sameAtOd9, 96.5, judgments, rate)),
                    $"pp at {rate:0.00}x");
            }
        }

        [Test]
        public void NotesTheFormulaDoesNotRateDoNotChangeTheRating()
        {
            var plain = SteadyChart();
            var withExtras = SteadyChart();
            withExtras.Notes.Add(Tap("b", 1250, "catch"));
            withExtras.Notes.Add(Tap("A", 1300));
            withExtras.Notes.Add(Tap("Enter", 1350));
            withExtras.Notes.Add(Tap("s", 1400, "Tap"));
            withExtras.Notes.Add(Tap("d", 1450, "click"));
            withExtras.TypingSections.Add(new TypingSection { Text = "", StartTime = Ms(2000), EndTime = Ms(9000) });

            Assert.That(OfficialStarRating.Calculate(withExtras, OfficialMods.None),
                Is.EqualTo(OfficialStarRating.Calculate(plain, OfficialMods.None)));
        }

        [Test]
        public void NotesThatShareAStartTimeKeepTheirListedOrderWhateverTheListingOrder()
        {
            string[] keys = { "a", "s", "d", "f", "j", "k", "l", "q", "w", "e", "r", "u", "i", "o", "p", "z", "x", "c", "v", "m" };
            var ascending = new List<HitNote>();
            for (int slot = 0; slot < 6; slot++)
                foreach (var key in keys) ascending.Add(Tap(key, 1000 + slot * 400));
            var descending = new List<HitNote>();
            for (int slot = 5; slot >= 0; slot--)
                foreach (var key in keys) descending.Add(Tap(key, 1000 + slot * 400));

            var a = Chart(8, ascending.ToArray());
            var d = Chart(8, descending.ToArray());

            Assert.That(OfficialStarRating.Calculate(d, OfficialMods.None), Is.EqualTo(OfficialStarRating.Calculate(a, OfficialMods.None)));
        }

        [Test]
        public void FasterPlayRatesTheChartHigher()
        {
            var chart = SteadyChart();

            double normal = OfficialStarRating.Calculate(chart, OfficialMods.None);

            Assert.That(OfficialStarRating.Calculate(chart, OfficialMods.Nightcore), Is.GreaterThan(normal));
            Assert.That(OfficialStarRating.Calculate(chart, OfficialMods.HalfTime), Is.LessThan(normal));
            Assert.That(OfficialStarRating.Calculate(chart, OfficialMods.DoubleTime), Is.EqualTo(OfficialStarRating.Calculate(chart, OfficialMods.Nightcore)));
            Assert.That(OfficialStarRating.Calculate(chart, 1.0), Is.EqualTo(normal));
            Assert.That(OfficialStarRating.Calculate(chart, 1.5), Is.EqualTo(OfficialStarRating.Calculate(chart, OfficialMods.Nightcore)));
        }

        [Test]
        public void ChartsWithNothingToRateRateZero()
        {
            Assert.That(OfficialStarRating.Calculate(Chart(5), OfficialMods.None), Is.EqualTo(0.0));
            Assert.That(OfficialStarRating.Calculate(Chart(5, Tap("a", 1000)), OfficialMods.None), Is.EqualTo(0.0));
            Assert.That(OfficialStarRating.Calculate(Chart(double.NaN, Tap("a", 1000), Tap("s", 1100)), OfficialMods.None), Is.EqualTo(0.0));
            Assert.That(OfficialPerformance.Calculate(Chart(5), 100, new OfficialJudgments(0, 0, 0, 0), OfficialMods.None), Is.EqualTo(0.0));
        }

        [Test]
        public void PerformanceIsRoundedToFourDecimalsAndFallsWithAccuracyAndMisses()
        {
            var chart = SteadyChart();
            var clean = new OfficialJudgments(80, 0, 0, 0);
            var sloppy = new OfficialJudgments(60, 10, 5, 5);

            double full = OfficialPerformance.Calculate(chart, 100, clean, OfficialMods.None);
            double lower = OfficialPerformance.Calculate(chart, sloppy.CalculateAccuracy(), sloppy, OfficialMods.None);

            Assert.That(full, Is.GreaterThan(lower));
            Assert.That(lower, Is.GreaterThan(0));
            Assert.That(full * 10000, Is.EqualTo(Math.Round(full * 10000)).Within(1e-6));
            Assert.That(lower * 10000, Is.EqualTo(Math.Round(lower * 10000)).Within(1e-6));
        }

        [Test]
        public void PerformanceWithoutJudgmentsUsesTheAccuracyAlone()
        {
            var chart = SteadyChart();

            double exact = OfficialPerformance.Calculate(chart, 100, new OfficialJudgments(0, 0, 0, 0), OfficialMods.None);
            double scaled = OfficialPerformance.Calculate(chart, 90, new OfficialJudgments(0, 0, 0, 0), OfficialMods.None);

            Assert.That(scaled, Is.EqualTo(exact * Math.Pow(0.9, 5)).Within(2e-4));
        }

        [Test]
        public void ANonFiniteAccuracyGivesZeroPerformance()
        {
            Assert.That(OfficialPerformance.Calculate(SteadyChart(), double.NaN, new OfficialJudgments(10, 0, 0, 0), OfficialMods.None), Is.EqualTo(0.0));
        }

        [Test]
        public void AccuracyFollowsTheGamesWeights()
        {
            Assert.That(new OfficialJudgments(10, 0, 0, 0).CalculateAccuracy(), Is.EqualTo(100.0));
            Assert.That(new OfficialJudgments(0, 0, 0, 0).CalculateAccuracy(), Is.EqualTo(0.0));
            Assert.That(new OfficialJudgments(1, 1, 0, 0).CalculateAccuracy(), Is.EqualTo((100 + 100.0 / 3) / 200 * 100).Within(1e-12));
            Assert.That(new OfficialJudgments(0, 0, 0, 0, Caught: 2, CatchMiss: 2).CalculateAccuracy(), Is.EqualTo(50.0).Within(1e-12));
            Assert.That(new OfficialJudgments(0, 0, 0, 4).CalculateAccuracy(), Is.EqualTo(0.0));
        }

        [Test]
        public void InvalidCallsReportTheirErrorCode()
        {
            var chart = SteadyChart();

            Assert.That(() => OfficialStarRating.Calculate(null!, OfficialMods.None),
                Throws.TypeOf<ArgumentNullException>().With.Message.Contain("ERR_OFFICIAL_DIFFICULTY_NULL"));
            Assert.That(() => OfficialStarRating.Calculate(new BeatmapDifficulty { IsLoaded = false }, OfficialMods.None),
                Throws.TypeOf<InvalidOperationException>().With.Message.Contain("ERR_OFFICIAL_DIFFICULTY_NOT_LOADED"));
            foreach (double rate in new[] { 0.0, -1.0, double.NaN, double.PositiveInfinity })
            {
                Assert.That(() => OfficialStarRating.Calculate(chart, rate),
                    Throws.TypeOf<ArgumentOutOfRangeException>().With.Message.Contain("ERR_OFFICIAL_RATE_INVALID"));
            }
            Assert.That(() => OfficialPerformance.Calculate(chart, 100, new OfficialJudgments(-1, 0, 0, 0), OfficialMods.None),
                Throws.TypeOf<ArgumentOutOfRangeException>().With.Message.Contain("ERR_OFFICIAL_JUDGMENTS_INVALID"));
            Assert.That(() => OfficialStarRating.Calculate((OfficialFormulaInput)null!),
                Throws.TypeOf<ArgumentNullException>().With.Message.Contain("ERR_OFFICIAL_INPUT_INVALID"));
        }

        [Test]
        public void MatchingServerVersionsAreCurrent()
        {
            var check = OfficialFormulas.CheckServerVersions(
                "{\"pp\":{\"version\":\"" + OfficialFormulas.FormulaVersion + "\",\"updatedAt\":\"2026-10-01T00:00:00.000Z\"},\"starRating\":{\"version\":\"" + OfficialFormulas.FormulaVersion + "\",\"updatedAt\":\"2026-10-01T00:00:00.000Z\"}}");

            Assert.That(check.Outcome, Is.EqualTo(OfficialVersionOutcome.Current));
            Assert.That(check.StarRatingVersion, Is.EqualTo(OfficialFormulas.FormulaVersion));
            Assert.That(check.PpVersion, Is.EqualTo(OfficialFormulas.FormulaVersion));
            Assert.That(check.ErrorCode, Is.Null);
        }

        [TestCase("{\"pp\":{\"version\":\"10.1.0\"},\"starRating\":{\"version\":\"10.0.0\"}}", "10.0.0", "10.1.0")]
        [TestCase("{\"pp\":{\"version\":\"10.0.0\"},\"starRating\":{\"version\":\"11.0.0\"}}", "11.0.0", "10.0.0")]
        public void ADifferentServerVersionIsReportedAsDrift(string json, string starRating, string pp)
        {
            var check = OfficialFormulas.CheckServerVersions(json);

            Assert.That(check.Outcome, Is.EqualTo(OfficialVersionOutcome.Drifted));
            Assert.That(check.StarRatingVersion, Is.EqualTo(starRating));
            Assert.That(check.PpVersion, Is.EqualTo(pp));
        }

        [TestCase(null, "ERR_OFFICIAL_VERSION_RESPONSE_EMPTY")]
        [TestCase("   ", "ERR_OFFICIAL_VERSION_RESPONSE_EMPTY")]
        [TestCase("{not json", "ERR_OFFICIAL_VERSION_RESPONSE_INVALID")]
        [TestCase("[1,2]", "ERR_OFFICIAL_VERSION_RESPONSE_INVALID")]
        [TestCase("{\"pp\":{\"version\":\"10.0.0\"}}", "ERR_OFFICIAL_VERSION_RESPONSE_INCOMPLETE")]
        [TestCase("{\"pp\":{\"version\":10},\"starRating\":{\"version\":\"10.0.0\"}}", "ERR_OFFICIAL_VERSION_RESPONSE_INCOMPLETE")]
        [TestCase("{\"pp\":{\"version\":\"\"},\"starRating\":{\"version\":\"10.0.0\"}}", "ERR_OFFICIAL_VERSION_RESPONSE_INCOMPLETE")]
        public void AnUnreadableResponseIsReportedWithoutThrowing(string? json, string errorCode)
        {
            var check = OfficialFormulas.CheckServerVersions(json);

            Assert.That(check.Outcome, Is.EqualTo(OfficialVersionOutcome.Unreadable));
            Assert.That(check.ErrorCode, Is.EqualTo(errorCode));
            Assert.That(check.StarRatingVersion, Is.Null);
            Assert.That(check.PpVersion, Is.Null);
        }
    }
}
