using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Rating;

namespace OpenRT.Tests
{
    /// <summary>
    /// The rating pipeline on small synthetic charts. The expected values are the output of the reference
    /// rating calculator for the same notes (generated charts below mirror the reference's input shape:
    /// taps carry <c>time</c>, holds <c>startTime</c> and <c>endTime</c>).
    /// </summary>
    [TestFixture]
    public class RhythmRatingTests
    {
        private const double Tolerance = 1e-9;

        // Chart times are whole ticks of 100 ns. The "mixed" chart has fractional note times, so its ratings differ from the
        // reference calculator's, which keeps the unrounded times, by the effect of rounding each time by at most 50 ns.
        private const double TickRoundingTolerance = 1e-6;

        private sealed record ModeExpected(bool Unrated, double? Rr, double Total, SkillValues Skills);

        private sealed record Expected(ChartLimits Limits, ModeExpected Nm, ModeExpected Dt, ModeExpected Ht);

        private static readonly Dictionary<string, Expected> Reference = new()
        {
            ["stream"] = new Expected(
                new ChartLimits(13, 160.0, 1, 0.0),
                new ModeExpected(false, 22.942656661309154, 22.536500498561498, new SkillValues(3.035243211387586, 1.1855312173473183, 0.0, 2.4430552051551495, 5.126739029856293, 0.0, 12.483254995376456, 0.0)),
                new ModeExpected(false, 30.013751239069553, 35.55073304767879, new SkillValues(5.0074718947217045, 6.549159854579128, 0.0, 3.0908269249926423, 6.031120842768718, 0.0, 18.43793704718871, 0.0)),
                new ModeExpected(false, 18.105819467945718, 16.323674664352733, new SkillValues(4.78824565240383, 0.0, 0.0, 2.050829515135233, 4.520814562381593, 0.0, 6.3940267801933155, 0.0))),
            ["chords"] = new Expected(
                new ChartLimits(18, 450.0, 4, 0.0),
                new ModeExpected(false, 37.03905657590364, 48.17716963453273, new SkillValues(0.0, 0.9037960208556508, 14.555432017721415, 0.0, 8.710575544500685, 6.590696188551906, 21.41503044990171, 0.0)),
                new ModeExpected(false, 44.63335759051148, 61.76601770632108, new SkillValues(0.0, 3.893374083485789, 19.727742097831484, 0.0, 10.656248940464934, 8.648374695135644, 24.949876938368476, 0.0)),
                new ModeExpected(false, 30.638303417028556, 39.57713033433424, new SkillValues(0.0, 0.0, 11.54906926266331, 0.0, 7.074729054002001, 5.6113242462867445, 18.38350165418734, 0.0))),
            ["mixed"] = new Expected(
                new ChartLimits(8, 250.0, 1, 0.0),
                new ModeExpected(false, 18.62885429182243, 14.619844621427589, new SkillValues(2.3226654371682494, 0.0, 4.61062454178183, 3.1214373894183414, 3.92315370315068, 1.4095311367835661, 1.710401657753651, 0.0)),
                new ModeExpected(false, 22.503996230665823, 18.710095363385005, new SkillValues(1.3688582690100957, 0.6552516483692726, 5.784591511879842, 3.6918569246260957, 4.389256230236203, 1.5644767815025546, 4.590629646985719, 0.0)),
                new ModeExpected(false, 16.80211459817816, 13.412477314765285, new SkillValues(0.0, 0.0, 0.0, 8.91476133752925, 3.54934023065914, 1.3245208918939435, 0.0, 0.0))),
            ["typing"] = new Expected(
                new ChartLimits(4, 500.0, 1, 5.5),
                new ModeExpected(false, 34.50623000468093, 3.1265995636245076, new SkillValues(0.0, 0.0, 0.0, 0.0, 3.1265995636245076, 0.0, 0.0, 5.454545454545455)),
                new ModeExpected(false, 37.24923498169866, 3.696752845499381, new SkillValues(0.0, 0.0, 0.0, 0.0, 3.696752845499381, 0.0, 0.0, 5.454545454545455)),
                new ModeExpected(false, 32.71915434022516, 2.7929259241785402, new SkillValues(0.0, 0.0, 0.0, 0.0, 2.7929259241785402, 0.0, 0.0, 5.454545454545455))),
            ["unrated"] = new Expected(
                new ChartLimits(13, 5.0, 13, 0.0),
                new ModeExpected(true, null, 12.612377150615561, new SkillValues(0.0, 0.0, 1.3574060662197898, 0.0, 4.48826413877343, 2.88088032945487, 4.88172338907932, 0.0)),
                new ModeExpected(true, null, 15.417888895122092, new SkillValues(2.7267145874581735, 0.0, 2.068067852111752, 0.0, 4.582843755188281, 2.655456570912053, 5.4106433962970995, 0.0)),
                new ModeExpected(true, null, 12.34181068917553, new SkillValues(0.0, 0.0, 1.5261516897789393, 0.0, 4.471310351320482, 2.945440452682892, 4.444486511305668, 0.0))),
            ["offlayout"] = new Expected(
                new ChartLimits(4, 300.0, 1, 9.0),
                new ModeExpected(false, 0.0, 0.0, new SkillValues(0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 1.6363636363636365)),
                new ModeExpected(false, 0.0, 0.0, new SkillValues(0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 2.4545454545454546)),
                new ModeExpected(false, 0.0, 0.0, new SkillValues(0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 1.2272727272727273))),
            ["empty"] = new Expected(
                new ChartLimits(0, null, 0, 0.0),
                new ModeExpected(false, 0.0, 0.0, new SkillValues(0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0)),
                new ModeExpected(false, 0.0, 0.0, new SkillValues(0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0)),
                new ModeExpected(false, 0.0, 0.0, new SkillValues(0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0)))
        };

        private static TimeSpan Ms(double milliseconds) => ChartTime.FromMilliseconds(milliseconds);

        private static HitNote Tap(double time, string key, string type = "tap") =>
            new() { Key = key, Time = Ms(time), TypeString = type };

        private static HitNote Hold(double start, double end, string key) =>
            new() { Key = key, RawStartTime = Ms(start), EndTime = Ms(end), TypeString = "hold" };

        private static TimingPoint Point(double bpm, int[] signature, double? seconds = null, double? offsetMs = null) =>
            new() { TimeSeconds = seconds, Offset = offsetMs is double ms ? Ms(ms) : null, Bpm = bpm, TimeSignature = signature };

        private static (BeatmapSet Set, BeatmapDifficulty Difficulty) Chart(
            BeatmapMeta meta, double overallDifficulty, List<HitNote> notes, List<TypingSection>? sections = null)
        {
            var difficulty = new BeatmapDifficulty
            {
                Name = "Synthetic",
                OverallDifficulty = overallDifficulty,
                Notes = notes,
                TypingSections = sections ?? new List<TypingSection>(),
            };
            var set = new BeatmapSet { Meta = meta, Difficulties = { difficulty } };
            difficulty.ParentSet = set;
            return (set, difficulty);
        }

        private static (BeatmapSet Set, BeatmapDifficulty Difficulty) Build(string name)
        {
            var notes = new List<HitNote>();
            switch (name)
            {
                case "stream":
                {
                    const string keys = "asdfjkl;";
                    for (int i = 0; i < 120; i++) notes.Add(Tap(1000 + i * 100, keys[i % 8].ToString()));
                    for (int i = 0; i < 60; i++) notes.Add(Tap(13000 + i * 80, i % 2 == 0 ? "f" : "j"));
                    return Chart(new BeatmapMeta { TimingPoints = { Point(150, new[] { 4, 4 }, seconds: 0) } }, 5, notes);
                }
                case "chords":
                {
                    var chords = new[]
                    {
                        new[] { "d", "f" }, new[] { "j", "k" }, new[] { "q", "a", "z" }, new[] { "e", "w" },
                        new[] { "t", "g" }, new[] { "u", "j", "m" }, new[] { "s", "x", "c", "v" },
                    };
                    for (int i = 0; i < 80; i++)
                    {
                        foreach (string key in chords[i % chords.Length]) notes.Add(Tap(1000 + i * 150, key));
                    }
                    return Chart(new BeatmapMeta { TimingPoints = { Point(200, new[] { 4, 4 }, seconds: 0.5) } }, 8, notes);
                }
                case "mixed":
                {
                    const string keys = "qwertyuiopasdfghjkl";
                    for (int i = 0; i < 60; i++)
                    {
                        double t = 1000 + i * (1000.0 / 3);
                        string key = keys[(i * 7) % keys.Length].ToString();
                        if (i % 10 == 5) notes.Add(Hold(t, t + 300, key));
                        else if (i % 10 == 8) notes.Add(Tap(t, key, "catch"));
                        else notes.Add(Tap(t, key));
                    }
                    for (int i = 0; i < 10; i++)
                    {
                        double t = 22000 + i * 431.7;
                        notes.Add(Tap(t, "f"));
                        notes.Add(Tap(t + 15, "j"));
                    }
                    for (int i = 0; i < 20; i++) notes.Add(Tap(30000 + i * 125, i % 2 == 0 ? "d" : "k"));
                    notes.Add(Hold(40000, 40030, "a"));
                    notes.Add(Tap(41000, "Z"));
                    var meta = new BeatmapMeta
                    {
                        TimingPoints = { Point(180, new[] { 4, 4 }, offsetMs: 250), Point(120, new[] { 3, 8 }, seconds: 28) },
                    };
                    return Chart(meta, 6.5, notes);
                }
                case "typing":
                {
                    for (int i = 0; i < 40; i++) notes.Add(Tap(1000 + i * 250, i % 2 == 0 ? "f" : "j"));
                    var sections = new List<TypingSection>
                    {
                        new() { StartTime = Ms(12000), EndTime = Ms(14000), Text = "hello world" },
                        new() { StartTime = Ms(15000), EndTime = Ms(19000), Text = new string('x', 120) },
                        new() { StartTime = Ms(20000), EndTime = Ms(20000), Text = "abc" },
                        new() { StartTime = Ms(21000), EndTime = Ms(23000), Text = "" },
                    };
                    return Chart(new BeatmapMeta { Bpm = 120, Offset = Ms(0) }, 7, notes, sections);
                }
                case "unrated":
                {
                    for (int i = 0; i < 30; i++) notes.Add(Tap(1000 + i * 200, i % 2 == 0 ? "d" : "k"));
                    notes.Add(Tap(7000, "f"));
                    notes.Add(Tap(7005, "f"));
                    foreach (char key in "1234567890qwe") notes.Add(Tap(9000, key.ToString()));
                    return Chart(new BeatmapMeta { TimingPoints = { Point(120, new[] { 4, 4 }, seconds: 0) } }, 5, notes);
                }
                case "offlayout":
                {
                    for (int i = 0; i < 10; i++) notes.Add(Tap(1000 + i * 300, " "));
                    var sections = new List<TypingSection> { new() { StartTime = Ms(0), EndTime = Ms(1000), Text = "type this" } };
                    return Chart(new BeatmapMeta { Bpm = 100, Offset = Ms(100) }, 0, notes, sections);
                }
                case "empty":
                    return Chart(new BeatmapMeta { Bpm = 120, Offset = Ms(0) }, 5, notes);
                default:
                    throw new ArgumentException(name);
            }
        }

        private static void AssertClose(double? expected, double? actual, string what, double tolerance)
        {
            if (expected == null || actual == null)
            {
                Assert.That(actual, Is.EqualTo(expected), what);
                return;
            }
            Assert.That(actual.Value, Is.EqualTo(expected.Value).Within(tolerance).Percent, what);
        }

        private static void AssertMode(ModeExpected expected, RatingResult actual, string what, double tolerance)
        {
            Assert.That(actual.Status, Is.Not.EqualTo(RatingStatus.Failed), $"{what}: {actual.ErrorMessage}");
            Assert.That(actual.Unrated, Is.EqualTo(expected.Unrated), $"{what} unrated");
            AssertClose(expected.Rr, actual.Rr, $"{what} rr", tolerance);
            AssertClose(expected.Total, actual.Total, $"{what} total", tolerance);
            AssertClose(expected.Skills.Stream, actual.Skills.Stream, $"{what} stream", tolerance);
            AssertClose(expected.Skills.Jack, actual.Skills.Jack, $"{what} jack", tolerance);
            AssertClose(expected.Skills.Chord, actual.Skills.Chord, $"{what} chord", tolerance);
            AssertClose(expected.Skills.Prec, actual.Skills.Prec, $"{what} prec", tolerance);
            AssertClose(expected.Skills.Ergo, actual.Skills.Ergo, $"{what} ergo", tolerance);
            AssertClose(expected.Skills.Disp, actual.Skills.Disp, $"{what} disp", tolerance);
            AssertClose(expected.Skills.Stam, actual.Skills.Stam, $"{what} stam", tolerance);
            AssertClose(expected.Skills.Type, actual.Skills.Type, $"{what} type", tolerance);
        }

        [TestCaseSource(nameof(ChartNames))]
        public void RateAllMatchesTheReferenceCalculator(string name)
        {
            var (set, difficulty) = Build(name);
            var expected = Reference[name];

            var rated = RhythmRating.RateAt(set, difficulty, new[] { 1.0, 1.5, 0.75 });
            var (nm, dt, ht) = (rated[0], rated[1], rated[2]);
            double tolerance = name == "mixed" ? TickRoundingTolerance : Tolerance;

            AssertMode(expected.Nm, nm, $"{name} NM", tolerance);
            AssertMode(expected.Dt, dt, $"{name} DT", tolerance);
            AssertMode(expected.Ht, ht, $"{name} HT", tolerance);
            Assert.That(nm.Limits, Is.EqualTo(expected.Limits), $"{name} limits");
        }

        /// <summary>A model that never changes and weighs every skill, so that only a change of code moves a rating made with it.</summary>
        internal const string FixedModel =
            "{\"intercept\":0,\"weights\":{\"stream\":1,\"jack\":1,\"chord\":1,\"prec\":1,\"ergo\":1,\"disp\":1,\"stam\":1,\"type\":1}," +
            "\"unrated\":{\"maxNotesPerSecond\":90,\"minSameKeyGapMs\":10,\"maxChordNotes\":10,\"maxTypingCps\":25}}";

        // Ratings written to a file or kept by the game are told apart by RhythmRating.Version, so new numbers from the
        // same model need a new version: update it and record the new version and numbers here.
        [Test]
        public void ChangedRatingsOfOneModelNeedANewFormulaVersion()
        {
            var model = RhythmRatingModel.Parse(FixedModel);

            string ratings = string.Join(";", Reference.Keys.OrderBy(name => name, StringComparer.Ordinal).Select(name =>
            {
                var (set, difficulty) = Build(name);
                return FormattableString.Invariant($"{name}={RhythmRating.Rate(set, difficulty, 1.0, model).Rr:F5}");
            }));

            Assert.That((RhythmRating.Version, ratings), Is.EqualTo(("2026-12-31",
                "chords=10.79813;empty=0.00000;mixed=7.81211;offlayout=0.96940;stream=7.82740;typing=3.28224;unrated=")));
        }

        [TestCaseSource(nameof(ChartNames))]
        public void RateAtAStandardRateEqualsBatchRateAt(string name)
        {
            var (set, difficulty) = Build(name);
            var dt = RhythmRating.RateAt(set, difficulty, new[] { 1.0, 1.5, 0.75 })[1];

            var single = RhythmRating.Rate(set, difficulty, 1.5);

            Assert.That(single.Status, Is.EqualTo(dt.Status));
            Assert.That(single.Rr, Is.EqualTo(dt.Rr));
            Assert.That(single.Skills, Is.EqualTo(dt.Skills));
        }

        [TestCaseSource(nameof(ChartNames))]
        public void ThirtyOneSpeedBatchMatchesDirectPerSpeedAndReferenceStrainBitIdentically(string name)
        {
            var (set, difficulty) = Build(name);
            var allRates = new double[RatingBlobCodec.GridSpeedCount];
            for (int i = 0; i < allRates.Length; i++)
                allRates[i] = RatingBlobCodec.SpeedAtIndex(i);

            IReadOnlyList<RatingResult> batch = RhythmRating.RateAt(set, difficulty, allRates);
            Assert.That(batch.Count, Is.EqualTo(RatingBlobCodec.GridSpeedCount));

            var ratingChart = RatingChart.From(set, difficulty);
            for (int i = 0; i < allRates.Length; i++)
            {
                double rate = allRates[i];
                RatingResult fast = batch[i];
                RatingResult single = RhythmRating.Rate(set, difficulty, rate);

                Assert.That(fast.Status, Is.EqualTo(single.Status), $"{name} status at {rate:0.00}x");
                Assert.That(fast.Rr.HasValue, Is.EqualTo(single.Rr.HasValue), $"{name} rr presence at {rate:0.00}x");
                if (fast.Rr.HasValue)
                {
                    Assert.That(
                        BitConverter.DoubleToInt64Bits(fast.Rr.Value),
                        Is.EqualTo(BitConverter.DoubleToInt64Bits(single.Rr!.Value)),
                        $"{name} rr bits at {rate:0.00}x");
                }

                // Also compare bit-for-bit against the standalone uncached StrainCalculator.Calculate path.
                var scaledNotes = ModUtils.ScaleNotes(ratingChart.Notes, rate);
                var scaledSections = ModUtils.ScaleSections(ratingChart.Sections, rate);
                double scaledOd = ModUtils.ScaleOd(ratingChart.OverallDifficulty, rate);
                StrainResult directStrain = StrainCalculator.Calculate(scaledNotes, scaledOd, scaledSections);

                Assert.That(BitConverter.DoubleToInt64Bits(fast.Total), Is.EqualTo(BitConverter.DoubleToInt64Bits(directStrain.Total)), $"{name} total bits at {rate:0.00}x");
                Assert.That(BitConverter.DoubleToInt64Bits(fast.Skills.Stream), Is.EqualTo(BitConverter.DoubleToInt64Bits(directStrain.Skills.Stream)), $"{name} stream bits at {rate:0.00}x");
                Assert.That(BitConverter.DoubleToInt64Bits(fast.Skills.Jack), Is.EqualTo(BitConverter.DoubleToInt64Bits(directStrain.Skills.Jack)), $"{name} jack bits at {rate:0.00}x");
                Assert.That(BitConverter.DoubleToInt64Bits(fast.Skills.Chord), Is.EqualTo(BitConverter.DoubleToInt64Bits(directStrain.Skills.Chord)), $"{name} chord bits at {rate:0.00}x");
                Assert.That(BitConverter.DoubleToInt64Bits(fast.Skills.Prec), Is.EqualTo(BitConverter.DoubleToInt64Bits(directStrain.Skills.Prec)), $"{name} prec bits at {rate:0.00}x");
                Assert.That(BitConverter.DoubleToInt64Bits(fast.Skills.Ergo), Is.EqualTo(BitConverter.DoubleToInt64Bits(directStrain.Skills.Ergo)), $"{name} ergo bits at {rate:0.00}x");
                Assert.That(BitConverter.DoubleToInt64Bits(fast.Skills.Disp), Is.EqualTo(BitConverter.DoubleToInt64Bits(directStrain.Skills.Disp)), $"{name} disp bits at {rate:0.00}x");
                Assert.That(BitConverter.DoubleToInt64Bits(fast.Skills.Stam), Is.EqualTo(BitConverter.DoubleToInt64Bits(directStrain.Skills.Stam)), $"{name} stam bits at {rate:0.00}x");
                Assert.That(BitConverter.DoubleToInt64Bits(fast.Skills.Type), Is.EqualTo(BitConverter.DoubleToInt64Bits(directStrain.Skills.Type)), $"{name} type bits at {rate:0.00}x");
            }
        }

        [Test]
        public void ChartBeyondHumanPlayIsUnratedButKeepsItsSkillValues()
        {
            var (set, difficulty) = Build("unrated");

            var result = RhythmRating.Rate(set, difficulty, 1.0);

            Assert.That(result.Status, Is.EqualTo(RatingStatus.Unrated));
            Assert.That(result.Unrated, Is.True);
            Assert.That(result.Rr, Is.Null);
            Assert.That(result.Skills.Ergo, Is.GreaterThan(0));
        }

        [Test]
        public void DifficultyWhoseNotesAreNotLoadedFailsWithACode()
        {
            var (set, difficulty) = Build("stream");
            difficulty.IsLoaded = false;

            var result = RhythmRating.Rate(set, difficulty, 1.0);

            Assert.That(result.Status, Is.EqualTo(RatingStatus.Failed));
            Assert.That(result.ErrorCode, Is.EqualTo("ERR_RATING_DIFFICULTY_NOT_LOADED"));
            Assert.That(result.ErrorMessage, Does.StartWith("ERR_RATING_DIFFICULTY_NOT_LOADED"));
            Assert.That(result.Rr, Is.Null);
        }

        [TestCase(0.0)]
        [TestCase(-1.0)]
        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        public void UnusableRateFailsWithACode(double rate)
        {
            var (set, difficulty) = Build("stream");

            var result = RhythmRating.Rate(set, difficulty, rate);

            Assert.That(result.Status, Is.EqualTo(RatingStatus.Failed));
            Assert.That(result.ErrorCode, Is.EqualTo("ERR_RATING_RATE_INVALID"));
        }

        [Test]
        public void MissingInputsFailWithACode()
        {
            var result = RhythmRating.Rate(null!, null!, 1.0);

            Assert.That(result.Status, Is.EqualTo(RatingStatus.Failed));
            Assert.That(result.ErrorCode, Is.EqualTo("ERR_RATING_INPUT_MISSING"));
        }

        [Test]
        public void ChartWithAnOutOfLayoutKeyAndNoValidNotesRatesZeroSkills()
        {
            var (set, difficulty) = Build("offlayout");

            var result = RhythmRating.Rate(set, difficulty, 1.0);

            Assert.That(result.Status, Is.EqualTo(RatingStatus.Rated));
            Assert.That(result.Skills.Stream + result.Skills.Jack + result.Skills.Ergo + result.Skills.Disp, Is.EqualTo(0.0));
            Assert.That(result.Total, Is.EqualTo(0.0));
        }

        [Test]
        public void NotesFarApartRateWithMemoryForTheNotesNotTheGap()
        {
            // Notes at both ends of the 32-bit millisecond range, where "limits test" charts put them: the gap closes about
            // 10^7 sections of 400 ms per skill, which a list of every section's peak would hold in about 600 MB.
            var notes = new List<HitNote>
            {
                Tap(-2_147_483_646, "a"), Tap(-2_147_483_546, "s"), Tap(2_147_483_546, "d"), Tap(2_147_483_646, "f"),
            };
            var (set, difficulty) = Chart(new BeatmapMeta { Bpm = 120, Offset = Ms(0) }, 5, notes);

            long before = GC.GetAllocatedBytesForCurrentThread();
            var rated = RhythmRating.RateAt(set, difficulty, new[] { 1.0, 1.5, 0.75 });
            var (nm, dt, ht) = (rated[0], rated[1], rated[2]);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(new[] { nm.Status, dt.Status, ht.Status }, Has.None.EqualTo(RatingStatus.Failed), nm.ErrorMessage);
            Assert.That(allocated, Is.LessThan(16L * 1024 * 1024));
        }

        [Test]
        public void ShippedModelIsCopiedNextToTheGame()
        {
            Assert.That(System.IO.File.Exists(RhythmRatingModel.DefaultPath), Is.True, RhythmRatingModel.DefaultPath);
            Assert.That(RhythmRatingModel.Default.Intercept, Is.LessThan(0));
        }

        [Test]
        public void MissingModelFileThrowsACodedException()
        {
            var ex = Assert.Throws<RatingException>(() => RhythmRatingModel.Load("/nonexistent/rr-model.json"))!;

            Assert.That(ex.Code, Is.EqualTo("ERR_RATING_MODEL_MISSING"));
            Assert.That(ex.Message, Does.StartWith("ERR_RATING_MODEL_MISSING"));
        }

        [TestCase("not json")]
        [TestCase("{}")]
        [TestCase("{ \"intercept\": \"high\" }")]
        public void MalformedModelThrowsACodedException(string json)
        {
            var ex = Assert.Throws<RatingException>(() => RhythmRatingModel.Parse(json))!;

            Assert.That(ex.Code, Is.EqualTo("ERR_RATING_MODEL_INVALID"));
        }

        [Test]
        public void ModelCombinesLogSkillValuesAndFloorsAtZero()
        {
            var model = RhythmRatingModel.Parse("{ \"intercept\": -2, \"weights\": { \"ergo\": 3, \"jack\": 1 } }");

            double? rated = model.RhythmRating(new SkillValues(9, 1, 0, 0, Math.E - 1, 0, 0, 0));
            double? floored = model.RhythmRating(new SkillValues(0, 0, 0, 0, 0, 0, 0, 0));

            // stream has no weight; ergo counts 3 * ln(e) and jack counts 1 * ln(2).
            Assert.That(rated!.Value, Is.EqualTo(-2 + 3 + Math.Log(2)).Within(1e-12));
            Assert.That(floored, Is.EqualTo(0.0));
        }

        [Test]
        public void ModelRejectsNonFiniteSkillValues()
        {
            var model = RhythmRatingModel.Parse("{ \"intercept\": 1, \"weights\": {} }");

            Assert.That(model.RhythmRating(new SkillValues(double.PositiveInfinity, 0, 0, 0, 0, 0, 0, 0)), Is.Null);
            Assert.That(model.RhythmRating(new SkillValues(double.NaN, 0, 0, 0, 0, 0, 0, 0)), Is.Null);
        }

        [Test]
        public void ModelUnratedLimitsScaleWithTheRate()
        {
            var model = RhythmRatingModel.Parse(
                "{ \"intercept\": 0, \"unrated\": { \"maxNotesPerSecond\": 90, \"minSameKeyGapMs\": 10, \"maxChordNotes\": 10, \"maxTypingCps\": 25 } }");

            Assert.That(model.IsUnrated(new ChartLimits(70, 40, 4, 10), 1.0), Is.False);
            Assert.That(model.IsUnrated(new ChartLimits(70, 40, 4, 10), 1.5), Is.True, "notes per second grow with the rate");
            Assert.That(model.IsUnrated(new ChartLimits(5, 14, 4, 10), 1.5), Is.True, "same-key gaps shrink with the rate");
            Assert.That(model.IsUnrated(new ChartLimits(5, 40, 11, 10), 0.75), Is.True, "chord width ignores the rate");
            Assert.That(model.IsUnrated(new ChartLimits(5, null, 4, 20), 1.5), Is.True, "typing speed grows with the rate");
            Assert.That(model.IsUnrated(new ChartLimits(5, null, 4, 20), 1.0), Is.False);
        }

        public static IEnumerable<string> ChartNames => Reference.Keys.ToList();
    }
}
