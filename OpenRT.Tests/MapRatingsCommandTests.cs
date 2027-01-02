using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Rating;

namespace OpenRT.Tests
{
    [TestFixture]
    public class MapRatingsCommandTests
    {
        private string root = "";
        private string maps = "";
        private string output = "";
        private readonly List<string> log = new();
        private readonly List<string> complaints = new();

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-map-ratings-" + Guid.NewGuid().ToString("N"));
            maps = Path.Combine(root, "maps");
            output = Path.Combine(root, "ratings.jsonl");
            Directory.CreateDirectory(maps);
            log.Clear();
            complaints.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        private int Run(params string[] args) => MapRatingsCommand.Run(args, AppContext.BaseDirectory, log.Add, complaints.Add);

        private int Write() => Run(MapRatingsCommand.Flag, maps, output);

        private int Run(Func<string, IEnumerable<FileSystemInfo>> listFolder) => MapRatingsCommand.Run(
            new[] { MapRatingsCommand.Flag, maps, output }, AppContext.BaseDirectory, log.Add, complaints.Add, listFolder);

        private void WriteArchive(string file, params (string Name, string Content)[] entries)
        {
            using var zip = ZipFile.Open(Path.Combine(maps, file), ZipArchiveMode.Create);
            foreach (var (name, content) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write(content);
            }
        }

        // Taps that walk over the home row, a tap every `gap` milliseconds.
        private static string Stream(int count, int gap) => string.Join(",", Enumerable.Range(0, count)
            .Select(i => $"{{\"key\":\"{"asdfjkl;"[i % 8]}\",\"time\":{1000 + i * gap},\"type\":\"tap\"}}"));

        // More keys at one moment than a player has fingers, which the model leaves unrated.
        private static string WideChord() => string.Join(",", "1234567890qwe"
            .Select(key => $"{{\"key\":\"{key}\",\"time\":1000,\"type\":\"tap\"}}"));

        private string WriteMap(string file, params (string Name, string Notes)[] difficulties) => WriteMap(file, true, difficulties);

        private string WriteMap(string file, bool audio, params (string Name, string Notes)[] difficulties)
        {
            string path = Path.Combine(maps, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var listed = string.Join(",", difficulties.Select(d => $"{{\"name\":\"{d.Name}\",\"filename\":\"{d.Name}.rtm.json\"}}"));
            string meta = "{\"songName\":\"Invented\",\"artistName\":\"Nobody\",\"mapper\":\"Mapper\",\"audioFile\":\"audio.ogg\"," +
                "\"timingPoints\":[{\"time\":0.5,\"bpm\":150,\"timeSignature\":[4,4]}],\"difficulties\":[" + listed + "]}";

            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            void Add(string name, string content)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write(content);
            }
            Add("meta.json", meta);
            if (audio) Add("audio.ogg", "no sound");
            foreach (var (name, notes) in difficulties)
                Add($"{name}.rtm.json", $"{{\"name\":\"{name}\",\"overallDifficulty\":7,\"notes\":[{notes}]}}");
            return path;
        }

        private List<JObject> Lines() => File.ReadAllLines(output).Select(JObject.Parse).ToList();

        private List<string> ConvertedIdentities(string rtm)
        {
            var converted = OrtmConverter.ConvertRtmToOrtm(rtm, Path.Combine(root, Guid.NewGuid().ToString("N") + ".ortm"));
            Assert.That(converted.Succeeded, Is.True, string.Join("; ", converted.Errors));
            return converted.Map!.Charts.Select(c => c.ChartHash!).ToList();
        }

        [Test]
        public void EachLineNamesAChartItsFormulaAndItsRating()
        {
            string map = WriteMap("one.rtm", ("Easy", Stream(40, 300)));

            Assert.That(Write(), Is.EqualTo(0), string.Join("\n", complaints));

            byte[] bytes = File.ReadAllBytes(output);
            Assert.That(bytes[0], Is.EqualTo((byte)'{'), "no byte order mark");
            Assert.That(bytes[^1], Is.EqualTo((byte)'\n'));
            Assert.That(bytes, Does.Not.Contain((byte)'\r'));

            var line = Lines().Single();
            string formula = RhythmRating.FormulaOf(File.ReadAllBytes(OpenRT.Storage.RhythmRatingModelFiles.DefaultPath));
            Assert.That(line.Properties().Select(p => p.Name), Is.EqualTo(new[] { "chart", "ratingHash", "formula", "rating" }));
            Assert.That((string?)line["chart"], Is.EqualTo(ConvertedIdentities(map).Single()).And.Match("^[0-9a-f]{64}$"));
            Assert.That((string?)line["formula"], Is.EqualTo(formula).And.Match(@"^rr-(?:draft|[0-9]{4}-[0-9]{2}-[0-9]{2}(?:\.(?:[2-9]|[1-9][0-9]+))?)-[0-9a-f]{16}$"));
            Assert.That(line["rating"]!.Type, Is.EqualTo(JTokenType.Float).Or.EqualTo(JTokenType.Integer));
            Assert.That(log.Last(), Does.Contain("1 charts with a number, 0 without one, 0 maps or difficulties left out"));
            Assert.That(Directory.GetFiles(maps, "*", SearchOption.AllDirectories), Is.EqualTo(new[] { map }), "the folder is only read");
        }

        [Test]
        public void TheRatingIsTheOneSongSelectWorksOut()
        {
            string map = WriteMap("shown.rtm", ("Hard", Stream(200, 90)));

            Assert.That(Write(), Is.EqualTo(0), string.Join("\n", complaints));

            var difficulty = RtmParser.ReadArchive(map)!.Difficulties.Single();
            double? shown = RatingCache.Rate(difficulty).RatingAt(1.0)!.Rr;
            Assert.That(shown, Is.GreaterThan(0));
            Assert.That((double?)Lines().Single()["rating"], Is.EqualTo(shown));
        }

        [Test]
        public void ChartsAreSortedAndWrittenOnceAndARunCanBeRepeated()
        {
            string first = WriteMap("b.rtm", ("Easy", Stream(30, 400)), ("Hard", Stream(90, 120)));
            WriteMap("a copy.rtm", ("Renamed", Stream(30, 400)));
            string deep = WriteMap(Path.Combine("below", "deeper", "c.RTM"), ("Other", Stream(50, 200)));
            File.WriteAllText(Path.Combine(maps, "notes.txt"), "not a map");

            Assert.That(Write(), Is.EqualTo(0), string.Join("\n", complaints));
            byte[] once = File.ReadAllBytes(output);
            Assert.That(Write(), Is.EqualTo(0));

            var charts = Lines().Select(line => (string)line["chart"]!).ToList();
            var expected = ConvertedIdentities(first).Concat(ConvertedIdentities(deep)).ToList();
            expected.Sort(StringComparer.Ordinal);
            Assert.That(charts, Is.EqualTo(expected));
            Assert.That(File.ReadAllBytes(output), Is.EqualTo(once));
        }

        [Test]
        public void WhatCannotBeReadIsNamedAndTheRestIsWritten()
        {
            WriteMap("good.rtm", ("Fine", Stream(30, 300)), ("Odd key", "{\"key\":\"escape\",\"time\":10,\"type\":\"tap\"}"));
            WriteMap("silent.rtm", false, ("Quiet", Stream(10, 300)));
            File.WriteAllText(Path.Combine(maps, "broken.rtm"), "this is not an archive");

            Assert.That(Write(), Is.EqualTo(MapRatingsCommand.ExitLeftOut));

            Assert.That(Lines(), Has.Count.EqualTo(1));
            Assert.That(complaints, Has.Count.EqualTo(3), string.Join("\n", complaints));
            Assert.That(complaints, Has.Some.Contains("broken.rtm"));
            Assert.That(complaints, Has.Some.Contains("silent.rtm").And.Some.Contains("audio"));
            Assert.That(complaints, Has.Some.Contains("good.rtm (Odd key.rtm.json)"));
            Assert.That(log.Last(), Does.Contain("1 charts with a number, 0 without one, 3 maps or difficulties left out"));
        }

        [Test]
        public void EachChartKeepsItsOwnRatingWhenAnEarlierOneIsRefused()
        {
            string map = WriteMap("three.rtm",
                ("Refused", "{\"key\":\"escape\",\"time\":10,\"type\":\"tap\"}"),
                ("Slow", Stream(40, 400)),
                ("Fast", Stream(200, 90)));

            Assert.That(Write(), Is.EqualTo(MapRatingsCommand.ExitLeftOut), string.Join("\n", complaints));

            var converted = OrtmConverter.ConvertRtmToOrtm(map, Path.Combine(root, "three.ortm")).Map!.Charts;
            var listed = RtmParser.ReadArchive(map)!.Difficulties;
            var expected = converted.ToDictionary(
                chart => chart.ChartHash!,
                chart => RatingCache.Rate(listed.Single(d => d.Name == chart.Name)).RatingAt(1.0)!.Rr);
            Assert.That(expected.Values.Distinct().Count(), Is.EqualTo(2), "the two charts are told apart by their ratings");
            var written = Lines().ToDictionary(line => (string)line["chart"]!, line => (double?)line["rating"]);
            Assert.That(written, Is.EquivalentTo(expected));
        }

        // The model is fixed, so this number changes only when the code that reads an .rtm or rates a chart does. Such a change
        // needs a new RhythmRating.Version: update it and record the new version and number here.
        [Test]
        public void AChangedRatingOfOneMapNeedsANewFormulaVersion()
        {
            string program = Path.Combine(root, "program");
            Directory.CreateDirectory(Path.Combine(program, "Resources", "Rating"));
            File.WriteAllText(Path.Combine(program, "Resources", "Rating", "rr-model.json"), RhythmRatingTests.FixedModel);
            const string meta = "{\"songName\":\"Invented\",\"audioFile\":\"audio.ogg\",\"timingPoints\":[" +
                "{\"offset\":325,\"bpm\":174,\"timeSignature\":[4,4]},{\"offset\":9000,\"bpm\":87,\"timeSignature\":[3,8]}]}";
            string notes = string.Join(",", Enumerable.Range(0, 48).Select(i =>
                $"{{\"key\":\"{"qazwsxedcrfv"[(i * 5) % 12]}\",\"time\":{12000 - i * 230},\"type\":\"tap\"}}")) +
                ",{\"key\":\"j\",\"startTime\":1360,\"endTime\":1900.5,\"type\":\"hold\"}" +
                ",{\"key\":\"k\",\"startTime\":1360,\"time\":1360,\"endTime\":1705,\"type\":\"hold\"}";
            string chart = "{\"name\":\"Pinned\",\"overallDifficulty\":8,\"notes\":[" + notes + "]," +
                "\"typingSections\":[{\"startTime\":13000,\"endTime\":15500,\"text\":\"an invented line of words\"}]}";
            WriteArchive("pinned.rtm", ("meta.json", meta), ("audio.ogg", "no sound"), ("pinned.rtm.json", chart));

            int exit = MapRatingsCommand.Run(new[] { MapRatingsCommand.Flag, maps, output }, program, log.Add, complaints.Add);

            Assert.That(exit, Is.EqualTo(0), string.Join("\n", complaints));
            Assert.That(RhythmRating.Version, Is.EqualTo("2027-01-01"));
            Assert.That((double?)Lines().Single()["rating"], Is.EqualTo(7.880565376773627).Within(1e-9).Percent);
        }

        [Test]
        public void AFolderThatCannotBeListedLeavesTheEarlierFile()
        {
            WriteMap("one.rtm", ("Easy", Stream(40, 300)));
            File.WriteAllText(output, "earlier\n");

            int exit = Run((folder) => throw new UnauthorizedAccessException("denied"));

            Assert.That(exit, Is.EqualTo(MapRatingsCommand.ExitUnusable));
            Assert.That(File.ReadAllText(output), Is.EqualTo("earlier\n"));
            Assert.That(complaints.Single(), Does.Contain("ERR_RATINGS_NO_FOLDER"));
        }

        [Test]
        public void AFolderBelowOrALinkThatCannotBeReadLeavesOnlyItselfOut()
        {
            WriteMap("good.rtm", ("Easy", Stream(40, 300)));
            WriteMap(Path.Combine("closed", "hidden.rtm"), ("Hidden", Stream(20, 300)));
            WriteMap(Path.Combine("open", "other.rtm"), ("Other", Stream(30, 200)));
            // A link to itself, which no one can follow.
            string loop = Path.Combine(root, "loop");
            try
            {
                Directory.CreateSymbolicLink(loop, loop);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                Assert.Ignore($"links cannot be made here: {ex.Message}");
            }

            int exit = Run(folder =>
            {
                if (Path.GetFileName(folder) == "closed") throw new UnauthorizedAccessException("denied");
                var entries = new DirectoryInfo(folder).EnumerateFileSystemInfos().ToList();
                // Before the entries beside it, so that they show whether the walk goes on.
                if (folder == maps) entries.Insert(0, new DirectoryInfo(loop));
                return entries;
            });

            Assert.That(exit, Is.EqualTo(MapRatingsCommand.ExitLeftOut), string.Join("\n", complaints));
            Assert.That(Lines(), Has.Count.EqualTo(2));
            Assert.That(complaints, Has.Count.EqualTo(2), string.Join("\n", complaints));
            Assert.That(complaints, Has.All.Contains("ERR_RATINGS_FOLDER_UNREADABLE"));
            Assert.That(complaints, Has.Some.Contains("loop").And.Some.Contains("closed"));
        }

        [TestCase("meta.json")]
        [TestCase("large.rtm.json")]
        [TestCase("listed.txt")]
        public void AMapStatingTooMuchJsonIsLeftOut(string large)
        {
            WriteMap("good.rtm", ("Easy", Stream(40, 300)));
            string difficulty = large == "meta.json" ? "large.rtm.json" : large;
            // Spaces pack to almost nothing and unpack to more than a map may state.
            string padding = new(' ', 65 * 1024 * 1024);
            string meta = "{\"audioFile\":\"audio.ogg\",\"difficulties\":[{\"filename\":\"" + difficulty + "\"}]}";
            string chart = "{\"name\":\"Large\",\"notes\":[]}";
            WriteArchive("large.rtm",
                ("meta.json", large == "meta.json" ? meta + padding : meta),
                ("audio.ogg", "no sound"),
                (difficulty, large == "meta.json" ? chart : chart + padding));

            Assert.That(Write(), Is.EqualTo(MapRatingsCommand.ExitLeftOut), string.Join("\n", complaints));

            Assert.That(Lines(), Has.Count.EqualTo(1));
            Assert.That(complaints.Single(), Does.Contain("large.rtm").And.Contains("over the limit"));
        }

        [Test]
        public void AMapWithAChartOverALimitIsLeftOutWhole()
        {
            WriteMap("good.rtm", ("Easy", Stream(40, 300)));
            // One note more than a chart may hold, in a few megabytes of JSON.
            string notes = string.Join(",", Enumerable.Repeat("{}", OrtmPackage.MaxNotesPerChart + 1));
            WriteMap("crowded.rtm", ("Fine", Stream(30, 200)), ("Crowded", notes));

            Assert.That(Write(), Is.EqualTo(MapRatingsCommand.ExitLeftOut), string.Join("\n", complaints));

            Assert.That(Lines(), Has.Count.EqualTo(1));
            Assert.That(complaints.Single(), Does.Contain("crowded.rtm (Crowded.rtm.json)").And.Contains("the whole map is left out"));
        }

        [Test]
        public void AMapThatChangesWhileItIsReadIsLeftOut()
        {
            string map = WriteMap("moving.rtm",
                ("Refused", "{\"key\":\"escape\",\"time\":10,\"type\":\"tap\"}"),
                ("Read", Stream(40, 300)));

            // The refused chart is named between the read of the identities and the read of the notes.
            int exit = MapRatingsCommand.Run(new[] { MapRatingsCommand.Flag, maps, output }, AppContext.BaseDirectory, log.Add, message =>
            {
                complaints.Add(message);
                if (message.Contains("Refused")) File.SetLastWriteTimeUtc(map, File.GetLastWriteTimeUtc(map).AddSeconds(5));
            });

            Assert.That(exit, Is.EqualTo(MapRatingsCommand.ExitLeftOut));
            Assert.That(Lines(), Is.Empty);
            Assert.That(complaints, Has.Some.Contains("moving.rtm").And.Some.Contains("changed while it was read"));
        }

        [Test]
        public void ADifficultyWithoutARatingIsWrittenAsNull()
        {
            WriteMap("wide.rtm", ("Impossible", WideChord()), ("Possible", Stream(30, 300)));

            Assert.That(Write(), Is.EqualTo(0), string.Join("\n", complaints));

            Assert.That(Lines().Count(line => line["rating"]!.Type == JTokenType.Null), Is.EqualTo(1));
            Assert.That(File.ReadAllText(output), Does.Contain("\"rating\": null}"));
            Assert.That(log.Last(), Does.Contain("1 charts with a number, 1 without one, 0 maps or difficulties left out"));
        }

        [Test]
        public void AWriteThatStopsLeavesTheEarlierFile()
        {
            File.WriteAllText(output, "earlier\n");

            IEnumerable<string> Lines()
            {
                yield return "half";
                throw new IOException("the disk is full");
            }

            Assert.That(() => MapRatingsCommand.WriteFile(output, Lines()), Throws.TypeOf<IOException>());
            Assert.That(File.ReadAllText(output), Is.EqualTo("earlier\n"));
            Assert.That(Directory.GetFiles(root), Is.EqualTo(new[] { output }), "no temporary file stays");
        }

        [Test]
        public void AFolderOrFileThatCannotBeUsedIsRefused()
        {
            Assert.That(Run(MapRatingsCommand.Flag, maps), Is.EqualTo(MapRatingsCommand.ExitUsage));
            Assert.That(Run(MapRatingsCommand.Flag, Path.Combine(root, "none"), output), Is.EqualTo(MapRatingsCommand.ExitUnusable));
            Assert.That(Run(MapRatingsCommand.Flag, maps, Path.Combine(maps, "ratings.jsonl")), Is.EqualTo(MapRatingsCommand.ExitUnusable));
            Assert.That(Run(MapRatingsCommand.Flag, maps, Path.Combine(root, "none", "r.jsonl")), Is.EqualTo(MapRatingsCommand.ExitUnusable));
            Assert.That(MapRatingsCommand.Run(new[] { MapRatingsCommand.Flag, maps, output }, root, log.Add, complaints.Add),
                Is.EqualTo(MapRatingsCommand.ExitUnusable), "no model beside the program");
            Assert.That(Directory.GetFileSystemEntries(maps), Is.Empty);
            Assert.That(File.Exists(output), Is.False);
        }
    }
}
