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
            string formula = MapRatingsCommand.FormulaOf(File.ReadAllBytes(RhythmRatingModel.DefaultPath));
            Assert.That(line.Properties().Select(p => p.Name), Is.EqualTo(new[] { "chart", "formula", "rating" }));
            Assert.That((string?)line["chart"], Is.EqualTo(ConvertedIdentities(map).Single()).And.Match("^[0-9a-f]{64}$"));
            Assert.That((string?)line["formula"], Is.EqualTo(formula).And.Match("^rr[0-9]+-[0-9a-f]{16}$"));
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
