using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Rating.Official;

namespace OpenRT.Tests
{
    /// <summary>
    /// Checks the port against numbers produced by running the official formulas themselves. The synthetic
    /// charts in the fixture always run; the chart archives need the folder named by OPENRT_REFERENCE_DIR.
    /// </summary>
    [TestFixture]
    public class OfficialRatingFixtureTests
    {
        private const string FixtureFileName = "OfficialRatingFixture.json";
        private const string ReferenceDirVariable = "OPENRT_REFERENCE_DIR";

        // The formulas run the same arithmetic as the reference; the only slack is the last bit of a
        // power function, which differs between math libraries.
        private const double StarRatingTolerance = 1e-9;

        private static readonly Lazy<JObject> Fixture = new(LoadFixture);

        private static JObject LoadFixture()
        {
            for (string? dir = TestContext.CurrentContext.TestDirectory; dir != null; dir = Path.GetDirectoryName(dir))
            {
                string candidate = Path.Combine(dir, "OpenRT.Tests", "Fixtures", FixtureFileName);
                if (File.Exists(candidate)) return JObject.Parse(File.ReadAllText(candidate));
            }
            throw new FileNotFoundException($"ERR_OFFICIAL_FIXTURE_MISSING: {FixtureFileName} was not found above the test directory");
        }

        public static IEnumerable<TestCaseData> SyntheticCharts() =>
            Fixture.Value["synthetic"]!.Select(c => new TestCaseData((string)c["name"]!).SetName("{m}(" + (string)c["name"]! + ")"));

        public static IEnumerable<TestCaseData> SongCharts() =>
            Fixture.Value["songs"]!.Select(c => new TestCaseData((string)c["set"]!, (int)c["difficulty"]!)
                .SetName("{m}(" + (string)c["set"]! + "#" + (int)c["difficulty"]! + ")"));

        private static JToken SyntheticChart(string name) => Fixture.Value["synthetic"]!.First(c => (string)c["name"]! == name);

        private static BeatmapDifficulty ParseDifficulty(string json) =>
            JsonSerializer.CreateDefault().Deserialize<BeatmapDifficulty>(new JsonTextReader(new StringReader(json)))!;

        private static bool HasNonEmptyTypingSections(BeatmapDifficulty difficulty) =>
            difficulty.TypingSections.Any(s => s != null && !string.IsNullOrEmpty(s.Text));

        private static OfficialFormulaInput UnscaledTypingInputAtRate(BeatmapDifficulty difficulty, double rate)
        {
            var scaled = OfficialFormulaInput.FromDifficulty(difficulty, rate);
            var unscaledSections = new List<OfficialFormulaTypingSection>(difficulty.TypingSections.Count);
            foreach (var section in difficulty.TypingSections)
            {
                if (section == null) continue;
                unscaledSections.Add(new OfficialFormulaTypingSection(
                    section.Text ?? "",
                    ChartTime.ToSeconds(section.StartTime),
                    ChartTime.ToSeconds(section.EndTime)));
            }
            return new OfficialFormulaInput(scaled.Notes, unscaledSections, scaled.OverallDifficulty);
        }

        private static double StarRatingFor(BeatmapDifficulty difficulty, string variant) => variant switch
        {
            "none" => OfficialStarRating.Calculate(difficulty, OfficialMods.None),
            "NC" => OfficialStarRating.Calculate(difficulty, OfficialMods.Nightcore),
            "DT" => OfficialStarRating.Calculate(difficulty, OfficialMods.DoubleTime),
            "HT" => OfficialStarRating.Calculate(difficulty, OfficialMods.HalfTime),
            "DC" => OfficialStarRating.Calculate(difficulty, OfficialMods.Daycore),
            _ when variant.StartsWith("rate", StringComparison.Ordinal) =>
                StarRatingForRateFixture(difficulty, double.Parse(variant[4..], System.Globalization.CultureInfo.InvariantCulture)),
            _ => throw new ArgumentException("ERR_OFFICIAL_FIXTURE_VARIANT: unknown star rating variant " + variant),
        };

        private static double StarRatingForRateFixture(BeatmapDifficulty difficulty, double rate)
        {
            if (!HasNonEmptyTypingSections(difficulty))
                return OfficialStarRating.Calculate(difficulty, rate);

            // Upstream custom-rate fixtures leave typing sections unscaled, whereas OpenRT scales typing sections
            // at every speed so 0.75x and 1.50x match neighboring speeds without a jump.
            double scaled = OfficialStarRating.Calculate(difficulty, rate);
            double unscaled = OfficialStarRating.Calculate(UnscaledTypingInputAtRate(difficulty, rate));
            if (rate > 1.0)
                Assert.That(scaled, Is.GreaterThanOrEqualTo(unscaled), $"scaled typing sections at {rate}x");
            else if (rate < 1.0)
                Assert.That(scaled, Is.LessThanOrEqualTo(unscaled), $"scaled typing sections at {rate}x");
            return unscaled;
        }

        private static OfficialJudgments JudgmentsOf(JToken j) =>
            new((int)j["perfect"]!, (int)j["good"]!, (int)j["ok"]!, (int)j["miss"]!, (int)j["caught"]!, (int)j["catch_miss"]!);

        private static double PerformanceFor(BeatmapDifficulty difficulty, JToken entry)
        {
            var judgments = JudgmentsOf(entry["judgments"]!);
            double accuracy = (double)entry["accuracy"]!;
            if (entry["rate"] != null)
            {
                double rate = (double)entry["rate"]!;
                if (!HasNonEmptyTypingSections(difficulty))
                    return OfficialPerformance.Calculate(difficulty, accuracy, judgments, rate);

                double scaled = OfficialPerformance.Calculate(difficulty, accuracy, judgments, rate);
                double unscaled = OfficialPerformance.Calculate(UnscaledTypingInputAtRate(difficulty, rate), accuracy, judgments);
                if (rate > 1.0)
                    Assert.That(scaled, Is.GreaterThanOrEqualTo(unscaled), $"scaled typing sections pp at {rate}x");
                else if (rate < 1.0)
                    Assert.That(scaled, Is.LessThanOrEqualTo(unscaled), $"scaled typing sections pp at {rate}x");
                return unscaled;
            }
            var mods = OfficialModResolver.FromNames(entry["mods"]!.Select(m => (string?)m));
            return OfficialPerformance.Calculate(difficulty, accuracy, judgments, mods);
        }

        private static void AssertStarRatings(BeatmapDifficulty difficulty, JToken expected)
        {
            foreach (var variant in ((JObject)expected).Properties())
            {
                Assert.That(StarRatingFor(difficulty, variant.Name), Is.EqualTo((double)variant.Value).Within(StarRatingTolerance),
                    "star rating " + variant.Name);
            }
        }

        private static void AssertPerformances(BeatmapDifficulty difficulty, JToken expected)
        {
            int index = 0;
            foreach (var entry in expected)
            {
                Assert.That(PerformanceFor(difficulty, entry), Is.EqualTo((double)entry["expected"]!),
                    $"pp variant {index} (mods {string.Join("+", entry["mods"]!)}, rate {entry["rate"]?.ToString() ?? "none"})");
                index++;
            }
        }

        [TestCaseSource(nameof(SyntheticCharts))]
        public void SyntheticChartMatchesTheOfficialStarRating(string name)
        {
            var chart = SyntheticChart(name);
            AssertStarRatings(ParseDifficulty(chart["difficulty"]!.ToString()), chart["sr"]!);
        }

        [TestCaseSource(nameof(SyntheticCharts))]
        public void SyntheticChartMatchesTheOfficialPerformance(string name)
        {
            var chart = SyntheticChart(name);
            AssertPerformances(ParseDifficulty(chart["difficulty"]!.ToString()), chart["pp"]!);
        }

        [Test]
        public void AccuracyDerivedFromTheCountsMatchesTheGame()
        {
            int checkedCount = 0;
            foreach (var chart in Fixture.Value["synthetic"]!)
            {
                foreach (var entry in chart["pp"]!.Where(e => (bool)e["accuracyDerived"]!))
                {
                    Assert.That(JudgmentsOf(entry["judgments"]!).CalculateAccuracy(), Is.EqualTo((double)entry["accuracy"]!).Within(1e-12),
                        (string)chart["name"]!);
                    checkedCount++;
                }
            }
            Assert.That(checkedCount, Is.GreaterThan(100));
        }

        [Test]
        public void FixtureWasProducedByTheVersionThatIsPorted()
        {
            Assert.That((string)Fixture.Value["formulaVersion"]!, Is.EqualTo(OfficialFormulas.FormulaVersion));
        }

        // A chart is named by its set id and the position of its difficulty in the set's meta.json. The
        // difficulty file is read as written, in the order the file lists the notes: the formulas sort the
        // notes themselves and depend on the listed order of notes that share a start time.
        [TestCaseSource(nameof(SongCharts))]
        public void SongChartMatchesTheOfficialFormulas(string setId, int difficultyIndex)
        {
            string? referenceDir = Environment.GetEnvironmentVariable(ReferenceDirVariable);
            if (string.IsNullOrEmpty(referenceDir))
                Assert.Ignore(ReferenceDirVariable + " is not set; chart archives are not available");

            string songs = Path.Combine(referenceDir!, "songs");
            string? archive = Directory.Exists(songs)
                ? Directory.EnumerateFiles(songs, setId + "-*.rtm").OrderBy(p => p, StringComparer.Ordinal).FirstOrDefault()
                : null;
            if (archive == null)
                Assert.Ignore("the chart archive for set " + setId + " is not in " + ReferenceDirVariable);

            JToken chart = Fixture.Value["songs"]!.First(c => (string)c["set"]! == setId && (int)c["difficulty"]! == difficultyIndex);
            BeatmapDifficulty difficulty;
            using (var zip = ZipFile.OpenRead(archive!))
            {
                string entryName = (string)ReadEntry(zip, "meta.json")["difficulties"]![difficultyIndex]!["filename"]!;
                difficulty = ParseDifficulty(ReadEntryText(zip, entryName));
            }

            AssertStarRatings(difficulty, chart["sr"]!);
            AssertPerformances(difficulty, chart["pp"]!);
        }

        private static string ReadEntryText(ZipArchive zip, string name)
        {
            var entry = zip.GetEntry(name);
            Assert.That(entry, Is.Not.Null, name + " is in the archive");
            using var reader = new StreamReader(entry!.Open());
            return reader.ReadToEnd();
        }

        private static JObject ReadEntry(ZipArchive zip, string name) => JObject.Parse(ReadEntryText(zip, name));

        // The official formulas depend on the listed order of notes that share a start time, so loading must sort stably.
        [Test]
        public void ALoadedArchiveKeepsTheListedOrderOfNotesThatShareAStartTime()
        {
            var chart = SyntheticChart("unsorted-ties");
            string root = Path.Combine(Path.GetTempPath(), "openrt-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                string archive = Path.Combine(root, "set.rtm");
                using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
                {
                    WriteEntry(zip, "meta.json", "{ }");
                    var difficulty = (JObject)chart["difficulty"]!.DeepClone();
                    difficulty["name"] = "ties";
                    WriteEntry(zip, "ties.rtm.json", difficulty.ToString(Formatting.None));
                }

                var diff = RtmParser.ReadArchive(archive)!.Difficulties.Single();
                Assert.That(RtmParser.LoadDifficulty(diff), Is.True);

                Assert.That(OfficialStarRating.Calculate(diff, OfficialMods.None),
                    Is.EqualTo((double)chart["sr"]!["none"]!).Within(StarRatingTolerance));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        private static void WriteEntry(ZipArchive zip, string name, string content)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(content);
        }
    }
}
