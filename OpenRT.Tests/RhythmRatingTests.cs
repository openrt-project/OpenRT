using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Rating;

namespace OpenRT.Tests
{
    /// <summary>
    /// The rating pipeline on small synthetic charts. The expected values are the calculator's own output for its current
    /// version, so a change of any number shows up here; <see cref="Rating.StrainCurveTests"/> checks the weighing of strain
    /// against a calculation of its own.
    /// </summary>
    [TestFixture]
    public class RhythmRatingTests
    {
        private const double Tolerance = 1e-9;

        private sealed record ModeExpected(bool Unrated, double? Rr, double Total, SkillValues Skills);

        private sealed record Expected(ChartLimits Limits, ModeExpected Nm, ModeExpected Dt, ModeExpected Ht);

        private static readonly Dictionary<string, Expected> Pinned = new()
        {
            ["stream"] = new Expected(
                new ChartLimits(13, 160.0, 1, 0.0),
                new ModeExpected(false, 22.108959920613326, 24.722748117560602, new SkillValues(2.9852994993237165, 1.1578162745861618, 0.0, 2.010289192117234, 5.009890546401304, 0.0, 15.165550051485276, 0.0)),
                new ModeExpected(false, 30.00504678881047, 40.50621769082778, new SkillValues(4.709524833663562, 6.440337736226576, 0.0, 2.522571042777365, 5.897201353520402, 0.0, 24.203460887867234, 0.0)),
                new ModeExpected(false, 18.047905554817312, 17.527568762971065, new SkillValues(4.65533710897401, 0.0, 0.0, 1.6391714995798097, 4.421446154240881, 0.0, 8.117390653656148, 0.0))),
            ["chords"] = new Expected(
                new ChartLimits(18, 450.0, 4, 0.0),
                new ModeExpected(false, 38.074759697071016, 51.40382955021744, new SkillValues(0.0, 0.8603281144691242, 13.701183184503924, 0.0, 8.369867931976664, 6.272626283259238, 26.009634795909186, 0.0)),
                new ModeExpected(false, 47.210908356702774, 69.44955838692692, new SkillValues(0.0, 3.7074786136283144, 18.96014810276255, 0.0, 10.31822362367345, 8.24248091280923, 34.07520582571476, 0.0)),
                new ModeExpected(false, 31.408228766183495, 40.872365469566866, new SkillValues(0.0, 0.0, 10.738139853079819, 0.0, 6.787027648075169, 5.254215392464913, 20.96149756392846, 0.0))),
            ["mixed"] = new Expected(
                new ChartLimits(8, 250.0, 1, 0.0),
                new ModeExpected(false, 19.14472263357666, 13.632477065905562, new SkillValues(2.3170211004650323, 0.0, 4.108348206389034, 2.622225424490203, 3.7280673836100022, 1.314300120661931, 1.9891420654731051, 0.0)),
                new ModeExpected(false, 22.566775023570035, 18.08463397941619, new SkillValues(1.4485138365441599, 0.6764905947539691, 5.2275799271245535, 2.8476158697818126, 4.214232468025878, 1.4747728592917009, 5.340917812211329, 0.0)),
                new ModeExpected(false, 17.457503578765017, 13.989327680439276, new SkillValues(0.0, 0.0, 0.0, 9.735238292017899, 3.3812182898788548, 1.2258023682781947, 0.0, 0.0))),
            ["typing"] = new Expected(
                new ChartLimits(4, 500.0, 1, 5.5),
                new ModeExpected(false, 34.55568832903993, 3.0269472962525525, new SkillValues(0.0, 0.0, 0.0, 0.0, 3.0269472962525525, 0.0, 0.0, 5.454545454545455)),
                new ModeExpected(false, 36.86119003878096, 3.5669446865764445, new SkillValues(0.0, 0.0, 0.0, 0.0, 3.5669446865764445, 0.0, 0.0, 5.454545454545455)),
                new ModeExpected(false, 33.128545792095295, 2.7096997113791237, new SkillValues(0.0, 0.0, 0.0, 0.0, 2.7096997113791237, 0.0, 0.0, 5.454545454545455))),
            ["unrated"] = new Expected(
                new ChartLimits(13, 5.0, 13, 0.0),
                new ModeExpected(true, null, 13.869880965725361, new SkillValues(0.0, 0.0, 1.340161995091081, 0.0, 3.492582689296063, 1.805002206311444, 8.012554039211063, 0.0)),
                new ModeExpected(true, null, 18.606912582059554, new SkillValues(2.608991919829005, 0.0, 1.6809292621329819, 0.0, 3.9211315517883327, 1.805002206311444, 10.217838800885962, 0.0)),
                new ModeExpected(true, null, 12.335991842333137, new SkillValues(0.0, 0.0, 1.1424767292446898, 0.0, 3.270614097994554, 1.805002206311444, 6.837799026940066, 0.0))),
            ["offlayout"] = new Expected(
                new ChartLimits(4, 300.0, 1, 9.0),
                new ModeExpected(false, 5.492032934617504, 0.0, new SkillValues(0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 1.6363636363636365)),
                new ModeExpected(false, 8.888982334916172, 0.0, new SkillValues(0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 2.4545454545454546)),
                new ModeExpected(false, 3.372819781721197, 0.0, new SkillValues(0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 1.2272727272727273))),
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

        private static void AssertClose(double? expected, double? actual, string what)
        {
            if (expected == null || actual == null)
            {
                Assert.That(actual, Is.EqualTo(expected), what);
                return;
            }
            Assert.That(actual.Value, Is.EqualTo(expected.Value).Within(Tolerance).Percent, what);
        }

        private static void AssertMode(ModeExpected expected, RatingResult actual, string what)
        {
            Assert.That(actual.Status, Is.Not.EqualTo(RatingStatus.Failed), $"{what}: {actual.ErrorMessage}");
            Assert.That(actual.Unrated, Is.EqualTo(expected.Unrated), $"{what} unrated");
            AssertClose(expected.Rr, actual.Rr, $"{what} rr");
            AssertClose(expected.Total, actual.Total, $"{what} total");
            AssertClose(expected.Skills.Stream, actual.Skills.Stream, $"{what} stream");
            AssertClose(expected.Skills.Jack, actual.Skills.Jack, $"{what} jack");
            AssertClose(expected.Skills.Chord, actual.Skills.Chord, $"{what} chord");
            AssertClose(expected.Skills.Prec, actual.Skills.Prec, $"{what} prec");
            AssertClose(expected.Skills.Ergo, actual.Skills.Ergo, $"{what} ergo");
            AssertClose(expected.Skills.Disp, actual.Skills.Disp, $"{what} disp");
            AssertClose(expected.Skills.Stam, actual.Skills.Stam, $"{what} stam");
            AssertClose(expected.Skills.Type, actual.Skills.Type, $"{what} type");
        }

        [TestCaseSource(nameof(ChartNames))]
        public void RatingsOfTheSyntheticChartsArePinned(string name)
        {
            var (set, difficulty) = Build(name);
            var expected = Pinned[name];

            var rated = RhythmRating.RateAt(set, difficulty, new[] { 1.0, 1.5, 0.75 });
            var (nm, dt, ht) = (rated[0], rated[1], rated[2]);

            AssertMode(expected.Nm, nm, $"{name} NM");
            AssertMode(expected.Dt, dt, $"{name} DT");
            AssertMode(expected.Ht, ht, $"{name} HT");
            Assert.That(nm.Limits, Is.EqualTo(expected.Limits), $"{name} limits");
        }

        /// <summary>
        /// A model of the tests' own that weighs every skill, so that only a change of code moves a rating made with it. It
        /// changes only together with <see cref="RhythmRating.Version"/>.
        /// </summary>
        internal const string FixedModel =
            "{\"intercept\":0,\"weights\":{\"stream\":1,\"jack\":1,\"chord\":1,\"prec\":1,\"ergo\":1,\"disp\":1,\"stam\":1,\"type\":1},\"responses\":{\"ergo\":\"sqrt\"}," +
            "\"unrated\":{\"maxNotesPerSecond\":90,\"minSameKeyGapMs\":10,\"maxChordNotes\":10,\"maxTypingCps\":25}}";

        // Ratings written to a file or kept by the game are told apart by RhythmRating.Version, so new numbers from the
        // same model need a new version: update it and record the new version and numbers here.
        [Test]
        public void ChangedRatingsOfOneModelNeedANewFormulaVersion()
        {
            var model = RhythmRatingModel.Parse(FixedModel);

            string ratings = string.Join(";", Pinned.Keys.OrderBy(name => name, StringComparer.Ordinal).Select(name =>
            {
                var (set, difficulty) = Build(name);
                return FormattableString.Invariant($"{name}={RhythmRating.Rate(set, difficulty, 1.0, model).Rr:F5}");
            }));

            Assert.That((RhythmRating.Version, ratings), Is.EqualTo(("2027-01-01",
                "chords=12.71104;empty=0.00000;mixed=8.39995;offlayout=0.96940;stream=8.93964;typing=3.87824;unrated=")));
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

        [TestCaseSource(nameof(ChartNames))]
        public void SyntheticChartsDoNotRateLowerWhenSpedUp(string name)
        {
            var (set, difficulty) = Build(name);
            double[] rates = Enumerable.Range(0, 39).Select(i => 0.1 + i * 0.05).ToArray();

            var ratings = RhythmRating.RateAt(set, difficulty, rates);

            for (int i = 1; i < rates.Length; i++)
            {
                if (ratings[i].Rr is not double faster || ratings[i - 1].Rr is not double slower) continue;
                Assert.That(faster, Is.GreaterThanOrEqualTo(slower - 1e-9), $"{name} from {rates[i - 1]:0.00}x to {rates[i]:0.00}x");
            }
        }

        // No threshold of the calculator lies in this range for this chart, so its rating moves smoothly.
        [Test]
        public void ATinyChangeOfSpeedIsATinyChangeOfTheRating()
        {
            var (set, difficulty) = Build("stream");
            double[] rates = Enumerable.Range(0, 401).Select(i => 1.2 + i * 0.001).ToArray();

            var ratings = RhythmRating.RateAt(set, difficulty, rates);

            for (int i = 1; i < rates.Length; i++)
                Assert.That(ratings[i].Rr!.Value - ratings[i - 1].Rr!.Value, Is.InRange(0.0, 0.05), $"at {rates[i]:0.000}x");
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
            // Notes at both ends of the 32-bit millisecond range, where "limits test" charts put them. Anything kept per
            // second of the chart instead of per note would take hundreds of megabytes.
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
            Assert.That(System.IO.File.Exists(OpenRT.Storage.RhythmRatingModelFiles.DefaultPath), Is.True, OpenRT.Storage.RhythmRatingModelFiles.DefaultPath);
            var fromDisk = OpenRT.Storage.RhythmRatingModelFiles.LoadDefault();
            Assert.That(RhythmRatingModel.Default.Intercept, Is.LessThan(0));
            Assert.That(RhythmRatingModel.Default.Intercept, Is.EqualTo(fromDisk.Intercept));
            var sample = new SkillValues(1.2, 3.4, 2.1, 0.8, 1.5, 0.9, 1.1, 0.4);
            Assert.That(RhythmRatingModel.Default.RhythmRating(sample), Is.EqualTo(fromDisk.RhythmRating(sample)));
        }

        [Test]
        public void ModelParsesFromStreamIdenticallyToText()
        {
            const string json = "{ \"intercept\": -1.5, \"weights\": { \"jack\": 2.25, \"ergo\": 4.5 }, \"responses\": { \"jack\": \"sqrt\" } }";
            using var stream = new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));

            var fromText = RhythmRatingModel.Parse(json);
            var fromStream = RhythmRatingModel.Parse(stream);
            var skills = new SkillValues(0, 8, 0, 0, 2, 0, 0, 0);

            Assert.That(fromStream.Intercept, Is.EqualTo(fromText.Intercept));
            Assert.That(fromStream.RhythmRating(skills), Is.EqualTo(fromText.RhythmRating(skills)));
            Assert.That(stream.CanRead, Is.True, "caller owns the stream");
        }

        [Test]
        public void MissingModelFileThrowsACodedException()
        {
            var ex = Assert.Throws<RatingException>(() => OpenRT.Storage.RhythmRatingModelFiles.Load("/nonexistent/rr-model.json"))!;

            Assert.That(ex.Code, Is.EqualTo("ERR_RATING_MODEL_MISSING"));
            Assert.That(ex.Message, Does.StartWith("ERR_RATING_MODEL_MISSING"));
        }

        [TestCase("not json")]
        [TestCase("{}")]
        [TestCase("{ \"intercept\": \"high\" }")]
        [TestCase("{ \"intercept\": 1, \"responses\": \"sqrt\" }")]
        [TestCase("{ \"intercept\": 1, \"responses\": { \"jack\": \"cube\" } }")]
        [TestCase("{ \"intercept\": 1, \"responses\": { \"jack\": 2 } }")]
        [TestCase("{ \"intercept\": 1, \"responses\": { \"juggling\": \"sqrt\" } }")]
        public void MalformedModelThrowsACodedException(string json)
        {
            var ex = Assert.Throws<RatingException>(() => RhythmRatingModel.Parse(json))!;

            Assert.That(ex.Code, Is.EqualTo("ERR_RATING_MODEL_INVALID"));
        }

        // The last one is a whole number of 351 digits, which the JSON reader takes as an integer.
        private static readonly string[] NumbersThatAreNotFinite = { "NaN", "Infinity", "-Infinity", "1e999", "1" + new string('0', 350) };

        [TestCaseSource(nameof(NumbersThatAreNotFinite))]
        public void AModelWithANumberThatIsNotFiniteThrowsACodedException(string number)
        {
            var intercept = Assert.Throws<RatingException>(() => RhythmRatingModel.Parse($"{{ \"intercept\": {number} }}"))!;
            var weight = Assert.Throws<RatingException>(() => RhythmRatingModel.Parse($"{{ \"intercept\": 1, \"weights\": {{ \"jack\": {number} }} }}"))!;
            var limit = Assert.Throws<RatingException>(() => RhythmRatingModel.Parse($"{{ \"intercept\": 1, \"unrated\": {{ \"maxTypingCps\": {number} }} }}"))!;

            Assert.That(intercept.Code, Is.EqualTo("ERR_RATING_MODEL_INVALID"));
            Assert.That(intercept.Message, Does.Contain("intercept is not a finite number"));
            Assert.That(weight.Code, Is.EqualTo("ERR_RATING_MODEL_INVALID"));
            Assert.That(weight.Message, Does.Contain("weight of 'jack' is not a finite number"));
            Assert.That(limit.Code, Is.EqualTo("ERR_RATING_MODEL_INVALID"));
            Assert.That(limit.Message, Does.Contain("limit 'maxTypingCps' is not a finite number"));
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
        public void ASquareRootResponseStartsLikeTheLogarithmAndKeepsGrowing()
        {
            var logarithm = RhythmRatingModel.Parse("{ \"intercept\": 0, \"weights\": { \"jack\": 1 }, \"responses\": { \"jack\": \"log\" } }");
            var squareRoot = RhythmRatingModel.Parse("{ \"intercept\": 0, \"weights\": { \"jack\": 1 }, \"responses\": { \"jack\": \"sqrt\" } }");
            static double Of(RhythmRatingModel model, double jack) => model.RhythmRating(new SkillValues(0, jack, 0, 0, 0, 0, 0, 0))!.Value;

            Assert.That(Of(squareRoot, 0), Is.EqualTo(0.0));
            Assert.That(Of(squareRoot, 0.001), Is.EqualTo(Of(logarithm, 0.001)).Within(0.1).Percent);
            Assert.That(Of(squareRoot, 8), Is.EqualTo(4.0).Within(1e-12), "2 * (sqrt(9) - 1)");
            Assert.That(Of(squareRoot, 24) - Of(squareRoot, 8), Is.EqualTo(4.0).Within(1e-12), "2 * (sqrt(25) - sqrt(9))");
            Assert.That(Of(logarithm, 24) - Of(logarithm, 8), Is.EqualTo(Math.Log(25.0 / 9)).Within(1e-12));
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

        public static IEnumerable<string> ChartNames => Pinned.Keys.ToList();
    }
}
