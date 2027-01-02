using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Rating;

namespace OpenRT.Tests
{
    /// <summary>
    /// Compares the rating calculator with ratings published for a chart collection by another implementation of the same
    /// version. Runs only when OPENRT_RATING_REFERENCE_DIR names a folder that holds the .rtm archives (<c>songs/</c>) and
    /// the published ratings (<c>src/web/public/beatmaps.json</c>).
    /// The file does not say which version it was made with, so the folder has a variable of its own instead of sharing
    /// OPENRT_REFERENCE_DIR with <see cref="OfficialRatingFixtureTests"/>: set it only for ratings of the current
    /// <see cref="RhythmRating.Version"/>. Those of <c>2026-12-31</c> and earlier differ for nearly every chart.
    /// </summary>
    [TestFixture]
    public class RhythmRatingGoldenTests
    {
        private const string EnvironmentVariable = "OPENRT_RATING_REFERENCE_DIR";
        private const double RelativeTolerance = 1e-6;
        private const double AbsoluteTolerance = 1e-9;
        private const int MaxReportedMismatches = 40;

        private sealed record Computed(string Id, string Archive, string Difficulty, RatingResult Nm, RatingResult Dt, RatingResult Ht);

        private static readonly string[] SkillNames = { "stream", "jack", "chord", "prec", "ergo", "disp", "stam", "type" };

        private static double[] SkillArray(SkillValues s) =>
            new[] { s.Stream, s.Jack, s.Chord, s.Prec, s.Ergo, s.Disp, s.Stam, s.Type };

        private static bool Close(double expected, double actual) =>
            Math.Abs(expected - actual) <= Math.Max(AbsoluteTolerance, RelativeTolerance * Math.Abs(expected));

        /// <summary>Every field of one entry that differs from one computed chart, named.</summary>
        private static List<string> Differences(JToken entry, Computed computed)
        {
            var differences = new List<string>();
            var modes = new[]
            {
                ("NM", "rr", "stats", "stars", computed.Nm),
                ("DT", "rrDT", "statsDT", "starsDT", computed.Dt),
                ("HT", "rrHT", "statsHT", "starsHT", computed.Ht),
            };

            foreach (var (mode, rrField, statsField, starsField, actual) in modes)
            {
                bool expectedUnrated = entry["unrated"]![mode]!.Value<bool>();
                if (expectedUnrated != actual.Unrated) differences.Add($"{mode} unrated expected {expectedUnrated} actual {actual.Unrated} ({actual.ErrorCode})");

                // Skill values come first: they are what a wrong port changes first.
                var expectedSkills = SkillNames.Select(name => entry[statsField]![name]!.Value<double>()).ToArray();
                var actualSkills = SkillArray(actual.Skills);
                for (int i = 0; i < SkillNames.Length; i++)
                {
                    if (!Close(expectedSkills[i], actualSkills[i])) differences.Add($"{mode} {SkillNames[i]} expected {expectedSkills[i]:R} actual {actualSkills[i]:R}");
                }

                double expectedStars = entry[starsField]!.Value<double>();
                if (!Close(expectedStars, actual.Total)) differences.Add($"{mode} total expected {expectedStars:R} actual {actual.Total:R}");

                double? expectedRr = entry[rrField]!.Type == JTokenType.Null ? null : entry[rrField]!.Value<double>();
                if (expectedRr.HasValue != actual.Rr.HasValue || (expectedRr.HasValue && !Close(expectedRr.Value, actual.Rr!.Value)))
                    differences.Add($"{mode} rr expected {(expectedRr.HasValue ? expectedRr.Value.ToString("R") : "null")} actual {(actual.Rr.HasValue ? actual.Rr.Value.ToString("R") : "null")}");
            }

            var limits = entry["limits"]!;
            var actualLimits = computed.Nm.Limits;
            if (actualLimits == null)
            {
                differences.Add("limits missing");
            }
            else
            {
                if (limits["peakNotes1s"]!.Value<int>() != actualLimits.Value.PeakNotes1s) differences.Add($"limits.peakNotes1s expected {limits["peakNotes1s"]} actual {actualLimits.Value.PeakNotes1s}");
                if (limits["maxChordNotes"]!.Value<int>() != actualLimits.Value.MaxChordNotes) differences.Add($"limits.maxChordNotes expected {limits["maxChordNotes"]} actual {actualLimits.Value.MaxChordNotes}");
                double? expectedGap = limits["minSameKeyGapMs"]!.Type == JTokenType.Null ? null : limits["minSameKeyGapMs"]!.Value<double>();
                if (expectedGap.HasValue != actualLimits.Value.MinSameKeyGapMs.HasValue || (expectedGap.HasValue && !Close(expectedGap.Value, actualLimits.Value.MinSameKeyGapMs!.Value)))
                    differences.Add($"limits.minSameKeyGapMs expected {expectedGap} actual {actualLimits.Value.MinSameKeyGapMs}");
                if (!Close(limits["typingCps95"]!.Value<double>(), actualLimits.Value.TypingCps95)) differences.Add($"limits.typingCps95 expected {limits["typingCps95"]} actual {actualLimits.Value.TypingCps95}");
            }
            return differences;
        }

        /// <summary>The ids the reference ratings give a set's difficulties: the archive name's mapset id (else the meta's), then the listed diffId (else id).</summary>
        private static IEnumerable<(string Id, string? Filename)> ListedDifficulties(string archivePath, BeatmapSet set)
        {
            Match fromFileName = Regex.Match(Path.GetFileName(archivePath), "^([a-z0-9]{12})-", RegexOptions.IgnoreCase);
            string mapsetId = fromFileName.Success ? fromFileName.Groups[1].Value : set.Meta.MapsetId;

            using var zip = ZipFile.OpenRead(archivePath);
            var metaEntry = zip.Entries.FirstOrDefault(e => e.FullName.EndsWith("meta.json", StringComparison.OrdinalIgnoreCase));
            if (metaEntry == null) yield break;

            JObject meta;
            using (var reader = new StreamReader(metaEntry.Open(), Encoding.UTF8))
            {
                meta = JObject.Parse(reader.ReadToEnd());
            }
            if (meta["difficulties"] is not JArray refs) yield break;

            foreach (var reference in refs)
            {
                string? diffId = (reference["diffId"] ?? reference["id"])?.ToString();
                yield return ($"{mapsetId}_{diffId}", reference["filename"]?.ToString());
            }
        }

        /// <summary>
        /// Rates every wanted chart found in the archives. Charts OpenRT's parser rejects (a null where it
        /// expects a number) cannot be loaded by the game either, so they are returned apart.
        /// </summary>
        private static (List<Computed> Computed, List<string> Unloadable) ComputeAll(string songsDirectory, ISet<string> wantedIds)
        {
            var results = new ConcurrentBag<Computed>();
            var unloadable = new ConcurrentBag<string>();
            var archives = Directory.GetFiles(songsDirectory, "*.rtm", SearchOption.AllDirectories);

            // Half the cores: the run is long, and the workstation stays usable meanwhile.
            var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) };
            Parallel.ForEach(archives, options, archive =>
            {
                var set = RtmParser.ReadArchive(archive);
                if (set == null) return;

                foreach (var (id, filename) in ListedDifficulties(archive, set))
                {
                    if (!wantedIds.Contains(id) || filename == null) continue;
                    var difficulty = set.Difficulties.FirstOrDefault(d => d.EntryName == filename);
                    if (difficulty == null || !RtmParser.LoadDifficulty(difficulty))
                    {
                        unloadable.Add($"{id} ({Path.GetFileName(archive)})");
                        continue;
                    }

                    var rated = RhythmRating.RateAt(set, difficulty, new[] { 1.0, 1.5, 0.75 });
                    results.Add(new Computed(id, archive, difficulty.Name, rated[0], rated[1], rated[2]));
                }
            });
            return (results.ToList(), unloadable.ToList());
        }

        [Test]
        public void MatchesReferenceRatingsForEveryChart()
        {
            string? root = Environment.GetEnvironmentVariable(EnvironmentVariable);
            if (string.IsNullOrWhiteSpace(root)) Assert.Ignore($"{EnvironmentVariable} is not set");

            string goldenPath = Path.Combine(root!, "src", "web", "public", "beatmaps.json");
            string songs = Path.Combine(root!, "songs");
            if (!File.Exists(goldenPath) || !Directory.Exists(songs)) Assert.Ignore($"{EnvironmentVariable} does not hold songs/ and src/web/public/beatmaps.json");

            var golden = JArray.Parse(File.ReadAllText(goldenPath));
            var wanted = new HashSet<string>(golden.Select(e => e["id"]!.ToString()));

            var clock = Stopwatch.StartNew();
            var (computed, unloadable) = ComputeAll(songs, wanted);
            clock.Stop();
            var byId = computed.ToLookup(c => c.Id);

            int matches = 0;
            int skipped = 0;
            var mismatches = new List<string>();
            foreach (var entry in golden)
            {
                string id = entry["id"]!.ToString();
                var candidates = byId[id].ToList();
                if (candidates.Count == 0)
                {
                    if (unloadable.Any(u => u.StartsWith(id + " ", StringComparison.Ordinal))) skipped++;
                    else mismatches.Add($"{id}: no chart computed");
                    continue;
                }

                var best = candidates.Select(c => Differences(entry, c)).OrderBy(d => d.Count).First();
                if (best.Count == 0) matches++;
                else mismatches.Add($"{id}: {best[0]} ({best.Count} differences)");
            }

            var report = new StringBuilder();
            report.AppendLine($"[INFO] entries compared {golden.Count}, matches {matches}, mismatches {mismatches.Count}, rejected by the chart parser {skipped}, charts computed {computed.Count}, time {clock.Elapsed.TotalSeconds:F1} s");
            foreach (string line in unloadable) report.AppendLine("  not loadable: " + line);
            foreach (string line in mismatches.Take(MaxReportedMismatches)) report.AppendLine("  " + line);
            TestContext.Out.WriteLine(report.ToString());

            Assert.That(mismatches, Is.Empty, report.ToString());
        }
    }
}
