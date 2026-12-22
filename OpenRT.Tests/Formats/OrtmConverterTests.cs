using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Rating.Official;

namespace OpenRT.Tests.Formats
{
    [TestFixture]
    public class OrtmConverterTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-ortm-conv-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private string WriteRtm(string fileName, params (string Name, string Content)[] entries)
        {
            string path = Path.Combine(root, fileName);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (var (name, content) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write(content);
            }
            return path;
        }

        private static JsonDocument ReadZipJson(string zipPath, string entryName)
        {
            using var zip = ZipFile.OpenRead(zipPath);
            var entry = zip.GetEntry(entryName);
            Assert.That(entry, Is.Not.Null, $"Expected entry '{entryName}' in '{zipPath}'.");
            using var stream = entry!.Open();
            return JsonDocument.Parse(stream);
        }

        private static string MinimalMeta(string timingPointsJson = "[{\"offset\":0,\"time\":0,\"bpm\":120,\"timeSignature\":[4,4]}]", string extra = "") =>
            "{" +
            "\"mapsetId\":\"ms-100\",\"songName\":\"Synthetic Pulse\",\"artistName\":\"Studio Example\",\"mapper\":\"Mapper One\"," +
            "\"audioFile\":\"audio.ogg\",\"backgroundFiles\":[\"bg.png\"]," +
            extra +
            "\"timingPoints\":" + timingPointsJson + "," +
            "\"difficulties\":[{\"diffId\":\"d-1\",\"name\":\"Normal\",\"filename\":\"song-Normal.rtm.json\"}]" +
            "}";

        [Test]
        public void PreservesVideoStartTimeRawHitsoundsChordOrderAndMetaTimingOrder()
        {
            string meta = MinimalMeta(
                timingPointsJson: "[" +
                    "{\"offset\":2000,\"time\":2.0,\"bpm\":140,\"timeSignature\":[4,4]}," +
                    "{\"offset\":500,\"time\":0.5,\"bpm\":110,\"timeSignature\":[4,4]}," +
                    "{\"offset\":500,\"time\":0.5,\"bpm\":135,\"timeSignature\":[3,4]}" +
                "]",
                extra: "\"videoFile\":\"clip.mp4\",\"videoStartTime\":1234.5,");

            string diff = """
            {
              "name": "Normal",
              "overallDifficulty": 6.5,
              "notes": [
                { "key": "a", "time": 2000, "type": "tap" },
                { "key": "j", "time": 1000, "type": "tap", "hitsound": { "sampleSet": "soft", "volume": 100, "gain": 0.75, "enabled": true, "tags": [1, 2.5, "bell"], "nested": { "layer": 3, "mix": 0.5 } } },
                { "key": "f", "time": 1000, "type": "tap" },
                { "key": "k", "time": 1000, "type": "tap" },
                { "key": "a", "time": 1000, "type": "tap" },
                { "key": "s", "time": 500, "type": "tap" }
              ]
            }
            """;

            string rtmPath = WriteRtm("dropped-fields.rtm",
                ("meta.json", meta),
                ("song-Normal.rtm.json", diff),
                ("audio.ogg", "audio"),
                ("bg.png", "bg"),
                ("clip.mp4", "video"));
            string ortmPath = Path.Combine(root, "dropped-fields.ortm");

            var conv = OrtmConverter.ConvertRtmToOrtm(rtmPath, ortmPath);
            Assert.That(conv.Succeeded, Is.True);
            Assert.That(conv.Warnings, Is.Empty);

            var read = OrtmPackage.Read(ortmPath).Map;
            Assert.That(read.Video, Is.EqualTo("clip.mp4"));
            Assert.That(read.VideoStartTicks, Is.EqualTo(12_345_000L));

            // Timing points sort stably by start tick, keeping meta.json tie order (110 then 135 at 500ms).
            Assert.That(read.TimingPoints.Select(tp => (tp.TimeTicks, tp.Bpm)).ToArray(), Is.EqualTo(new[]
            {
                (5_000_000L, 110.0),
                (5_000_000L, 135.0),
                (20_000_000L, 140.0)
            }));

            // Notes sort stably by start tick, keeping .rtm file order on chord ties (j, f, k, a at 1000ms).
            var chart = read.Charts.Single();
            Assert.That(chart.Notes.Select(n => FormatKeys.ToRtmKey(n.Key)).ToArray(), Is.EqualTo(new[] { "s", "j", "f", "k", "a", "a" }));

            // Raw hitsound preserves exact int vs float and nested containers at the sorted note index (1 for 'j').
            Assert.That(chart.Hitsounds, Is.Not.Null);
            Assert.That(chart.Hitsounds![0].Kind, Is.EqualTo(OrtmHitsoundValueKind.Null));
            var hs = chart.Hitsounds[1];
            Assert.That(hs.Kind, Is.EqualTo(OrtmHitsoundValueKind.Map));
            Assert.That(hs.TryGetProperty("volume", out var vol) && vol.Kind == OrtmHitsoundValueKind.Integer && vol.IntegerValue == 100, Is.True);
            Assert.That(hs.TryGetProperty("gain", out var gain) && gain.Kind == OrtmHitsoundValueKind.Float && gain.FloatValue == 0.75, Is.True);
            Assert.That(hs.TryGetProperty("enabled", out var en) && en.Kind == OrtmHitsoundValueKind.Boolean && en.BooleanValue, Is.True);
            Assert.That(hs.TryGetProperty("tags", out var tags) && tags.Kind == OrtmHitsoundValueKind.Array, Is.True);
            Assert.That(tags.ArrayItems![0].Kind, Is.EqualTo(OrtmHitsoundValueKind.Integer));
            Assert.That(tags.ArrayItems[1].Kind, Is.EqualTo(OrtmHitsoundValueKind.Float));
            Assert.That(tags.ArrayItems[2].StringValue, Is.EqualTo("bell"));
            Assert.That(hs.TryGetProperty("nested", out var nested) && nested.TryGetProperty("layer", out var layer) && layer.IntegerValue == 3, Is.True);
        }

        [TestCase("NaN")]
        [TestCase("Infinity")]
        [TestCase("-Infinity")]
        [TestCase("\"NaN\"")]
        [TestCase("\"Infinity\"")]
        public void NonFiniteNoteTimesFailWithErrOrtmImportTimeInvalid(string rawTime)
        {
            string diff = "{\"name\":\"Broken\",\"overallDifficulty\":5,\"notes\":[{\"key\":\"a\",\"time\":" + rawTime + ",\"type\":\"tap\"}]}";
            string rtmPath = WriteRtm("nonfinite-" + Guid.NewGuid().ToString("N")[..6] + ".rtm",
                ("meta.json", MinimalMeta()),
                ("song-Normal.rtm.json", diff),
                ("audio.ogg", "audio"));

            var result = OrtmConverter.ConvertRtmToOrtm(rtmPath, Path.Combine(root, "out.ortm"));
            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.Errors.Any(e => e.Code == "ERR_ORTM_IMPORT_TIME_INVALID"), Is.True);
        }

        [Test]
        public void TypingSectionEndingBeforeStartAndInvalidVideoStartFailWithTimeInvalid()
        {
            string badTypingDiff = """
            {
              "name": "BadTyping",
              "overallDifficulty": 5,
              "notes": [],
              "typingSections": [ { "text": "hello", "startTime": 3000, "endTime": 2500 } ]
            }
            """;
            string rtmTyping = WriteRtm("bad-typing.rtm",
                ("meta.json", MinimalMeta()),
                ("song-Normal.rtm.json", badTypingDiff),
                ("audio.ogg", "audio"));
            var typingRes = OrtmConverter.ConvertRtmToOrtm(rtmTyping, Path.Combine(root, "bad-typing.ortm"));
            Assert.That(typingRes.Succeeded, Is.False);
            Assert.That(typingRes.Errors.Any(e => e.Code == "ERR_ORTM_IMPORT_TIME_INVALID"), Is.True);

            string rtmVideo = WriteRtm("bad-video-start.rtm",
                ("meta.json", MinimalMeta(extra: "\"videoFile\":\"clip.mp4\",\"videoStartTime\":Infinity,")),
                ("song-Normal.rtm.json", "{\"name\":\"Normal\",\"notes\":[]}"),
                ("audio.ogg", "audio"),
                ("clip.mp4", "video"));
            var videoRes = OrtmConverter.ConvertRtmToOrtm(rtmVideo, Path.Combine(root, "bad-video.ortm"));
            Assert.That(videoRes.Succeeded, Is.False);
            Assert.That(videoRes.Errors.Any(e => e.Code == "ERR_ORTM_IMPORT_TIME_INVALID"), Is.True);
        }

        [Test]
        public void InvalidTimeSignaturesWarnAndDefaultToFourFourAndDeepHitsoundHitsLimit()
        {
            string meta = MinimalMeta(timingPointsJson: "[" +
                "{\"offset\":0,\"bpm\":120}," +
                "{\"offset\":1000,\"bpm\":120,\"timeSignature\":[3]}," +
                "{\"offset\":2000,\"bpm\":120,\"timeSignature\":[4,0]}," +
                "{\"offset\":3000,\"bpm\":120,\"timeSignature\":[-3,4]}," +
                "{\"offset\":4000,\"bpm\":120,\"timeSignature\":[3.5,4]}" +
            "]");
            string rtmPath = WriteRtm("bad-sig.rtm",
                ("meta.json", meta),
                ("song-Normal.rtm.json", "{\"name\":\"Normal\",\"notes\":[{\"key\":\"a\",\"time\":100,\"type\":\"tap\"}]}"),
                ("audio.ogg", "audio"));
            string ortmPath = Path.Combine(root, "bad-sig.ortm");

            var res = OrtmConverter.ConvertRtmToOrtm(rtmPath, ortmPath);
            Assert.That(res.Succeeded, Is.True);
            Assert.That(res.Warnings.Count(w => w.Code == "ERR_ORTM_IMPORT_TIME_SIGNATURE_INVALID"), Is.EqualTo(5));
            Assert.That(res.Map!.TimingPoints.All(tp => tp.MeterNumerator == 4 && tp.MeterDenominator == 4), Is.True);

            // Root(1) -> charts(2) -> chart(3) -> hitsounds(4) -> 5 nested objects reaches depth 9 > MaxCborDepth(8).
            string deepDiff = "{\"name\":\"DeepHs\",\"notes\":[{\"key\":\"a\",\"time\":100,\"type\":\"tap\",\"hitsound\":{\"a\":{\"b\":{\"c\":{\"d\":{\"e\":1}}}}}}]}";
            string deepRtm = WriteRtm("deep-hs.rtm", ("meta.json", MinimalMeta()), ("song-Normal.rtm.json", deepDiff), ("audio.ogg", "audio"));
            var deepRes = OrtmConverter.ConvertRtmToOrtm(deepRtm, Path.Combine(root, "deep-hs.ortm"));
            Assert.That(deepRes.Succeeded, Is.False);
            Assert.That(deepRes.Errors.Any(e => e.Code == "ERR_ORTM_LIMIT_EXCEEDED"), Is.True);
        }

        [Test]
        public void HoldLengthSingleRoundingAndEmptyHoldRejection()
        {
            string roundingDiff = """
            {
              "name": "Holds",
              "overallDifficulty": 5,
              "notes": [
                { "key": "d", "startTime": 100.00004, "endTime": 200.00006, "type": "hold", "catchStart": true },
                { "key": "f", "startTime": 300, "duration": 500.00005, "type": "hold", "catchEnd": true }
              ]
            }
            """;
            string rtmRounding = WriteRtm("hold-round.rtm",
                ("meta.json", MinimalMeta()),
                ("song-Normal.rtm.json", roundingDiff),
                ("audio.ogg", "audio"));
            string ortmRounding = Path.Combine(root, "hold-round.ortm");

            var ok = OrtmConverter.ConvertRtmToOrtm(rtmRounding, ortmRounding);
            Assert.That(ok.Succeeded, Is.True);
            var notes = OrtmPackage.Read(ortmRounding).Map.Charts.Single().Notes;
            Assert.That(notes[0].StartTicks, Is.EqualTo(1_000_000L));
            Assert.That(notes[0].HoldLengthTicks, Is.EqualTo(1_000_001L));
            Assert.That(notes[0].HoldFlags, Is.EqualTo(OrtmHoldFlags.CatchStart));
            Assert.That(notes[1].StartTicks, Is.EqualTo(3_000_000L));
            Assert.That(notes[1].HoldLengthTicks, Is.EqualTo(5_000_001L));
            Assert.That(notes[1].HoldFlags, Is.EqualTo(OrtmHoldFlags.CatchEnd));

            string emptyHoldDiff = """
            {
              "name": "EmptyHold",
              "notes": [
                { "key": "a", "startTime": 1000, "endTime": 1000, "type": "hold" },
                { "key": "s", "startTime": 2000, "endTime": 2000.00004, "type": "hold" },
                { "key": "d", "startTime": 3000, "duration": 0, "type": "hold" }
              ]
            }
            """;
            string emptyRtm = WriteRtm("empty-hold.rtm",
                ("meta.json", MinimalMeta()),
                ("song-Normal.rtm.json", emptyHoldDiff),
                ("audio.ogg", "audio"));
            var fail = OrtmConverter.ConvertRtmToOrtm(emptyRtm, Path.Combine(root, "empty-hold.ortm"));
            Assert.That(fail.Succeeded, Is.False);
            Assert.That(fail.Errors.Any(e => e.Code == "ERR_ORTM_IMPORT_HOLD_EMPTY" && e.ChartName == "EmptyHold"), Is.True);
        }

        [Test]
        public void AllFortyOneKeysAcceptedWhileOffLayoutKeyAndMissingAudioFail()
        {
            const string layoutChars = "qwertyuiopasdfghjkl;zxcvbnm,./1234567890";
            var noteJsons = new List<string>();
            for (int i = 0; i < layoutChars.Length; i++)
                noteJsons.Add($"{{\"key\":\"{layoutChars[i]}\",\"time\":{i * 100},\"type\":\"tap\"}}");
            noteJsons.Add("{\"key\":\" \",\"time\":4000,\"type\":\"tap\"}");
            noteJsons.Add("{\"key\":\"SPACE\",\"time\":4100,\"type\":\"tap\"}");

            string metaTwoCharts = """
            {
              "mapsetId": "ms-41",
              "songName": "Layout Check",
              "artistName": "Artist",
              "mapper": "Mapper",
              "audioFile": "audio.ogg",
              "timingPoints": [{ "offset": 0, "bpm": 120, "timeSignature": [4, 4] }],
              "difficulties": [
                { "name": "All41", "filename": "all41.rtm.json" },
                { "name": "OffLayout", "filename": "off.rtm.json" }
              ]
            }
            """;
            string all41Diff = "{\"name\":\"All41\",\"overallDifficulty\":5,\"notes\":[" + string.Join(",", noteJsons) + "]}";
            string offDiff = "{\"name\":\"OffLayout\",\"overallDifficulty\":5,\"notes\":[{\"key\":\"]\",\"time\":500,\"type\":\"tap\"}]}";

            string rtmPath = WriteRtm("keys.rtm",
                ("meta.json", metaTwoCharts),
                ("all41.rtm.json", all41Diff),
                ("off.rtm.json", offDiff),
                ("audio.ogg", "audio"));
            string ortmPath = Path.Combine(root, "keys.ortm");

            var res = OrtmConverter.ConvertRtmToOrtm(rtmPath, ortmPath);
            Assert.That(res.Succeeded, Is.True);
            Assert.That(res.Warnings.Any(w => w.Code == "ERR_ORTM_IMPORT_KEY_OUTSIDE_LAYOUT" && w.ChartName == "OffLayout"), Is.True);
            var convertedNotes = OrtmPackage.Read(ortmPath).Map.Charts.Single().Notes;
            Assert.That(convertedNotes.Select(n => n.Key).ToArray(), Is.EqualTo(Enumerable.Range(0, 41).Select(k => (byte)k).Append((byte)40).ToArray()));

            string noAudioRtm = WriteRtm("no-audio.rtm",
                ("meta.json", MinimalMeta()),
                ("song-Normal.rtm.json", "{\"name\":\"Normal\",\"notes\":[]}"));
            var noAudioRes = OrtmConverter.ConvertRtmToOrtm(noAudioRtm, Path.Combine(root, "no-audio.ortm"));
            Assert.That(noAudioRes.Succeeded, Is.False);
            Assert.That(noAudioRes.Errors.Any(e => e.Code == "ERR_ORTM_IMPORT_AUDIO_MISSING"), Is.True);
        }

        [Test]
        public void RtmToOrtmToRtmToOrtmRoundTripPreservesChartHashStarRatingsLayoutFlagsAndVideoStartTime()
        {
            string meta = """
            {
              "mapsetId": "ms-rt",
              "songName": "Roundtrip Anthem",
              "artistName": "Synth Collective",
              "mapper": "Chart Author",
              "description": "Roundtrip test set",
              "tags": "synth demo",
              "language": "english",
              "explicit": true,
              "audioFile": "audio.ogg",
              "backgroundFiles": ["bg.png"],
              "videoFile": "clip.mp4",
              "videoStartTime": 2500.25,
              "previewTime": 15000,
              "timingPoints": [
                { "id": 1, "time": 0.19999999999999998, "offset": 200, "bpm": 120, "timeSignature": [4, 4] },
                { "id": 2, "time": 10.5, "bpm": 90, "timeSignature": [3, 4] }
              ],
              "difficulties": [
                { "diffId": "d-std", "name": "Standard", "filename": "std.rtm.json" },
                { "diffId": "d-ext", "name": "Extended", "filename": "ext.rtm.json" }
              ]
            }
            """;
            string stdDiff = """
            {
              "diffId": "d-std",
              "name": "Standard",
              "overallDifficulty": 6.5,
              "notes": [
                { "key": "j", "time": 500, "type": "tap", "hitsound": { "sampleSet": "normal", "volume": 80, "pitch": 1.25 } },
                { "key": "f", "time": 1000, "type": "tap" },
                { "key": "j", "time": 1000, "type": "tap" },
                { "key": "d", "startTime": 1500, "endTime": 2300, "type": "hold", "catchEnd": true },
                { "key": "a", "time": 2600, "type": "catch" },
                { "key": "k", "time": 2900, "type": "typing" }
              ],
              "typingSections": [ { "text": "hello world", "startTime": 3200, "endTime": 5000 } ]
            }
            """;
            string extDiff = """
            {
              "diffId": "d-ext",
              "name": "Extended",
              "overallDifficulty": 7.0,
              "notes": [
                { "key": "5", "time": 600, "type": "tap" },
                { "key": " ", "startTime": 1200, "endTime": 1800, "type": "hold", "catchStart": true },
                { "key": "f", "time": 2100, "type": "tap" }
              ]
            }
            """;

            string rtm1 = WriteRtm("rt1.rtm", ("meta.json", meta), ("std.rtm.json", stdDiff), ("ext.rtm.json", extDiff),
                ("audio.ogg", "audio"), ("bg.png", "bg"), ("clip.mp4", "video"));
            string ortm1 = Path.Combine(root, "rt1.ortm");
            string rtm2 = Path.Combine(root, "rt2.rtm");
            string ortm2 = Path.Combine(root, "rt2.ortm");

            Assert.That(OrtmConverter.ConvertRtmToOrtm(rtm1, ortm1).Succeeded, Is.True);
            using (var withSb = PackageArchive.Open(ortm1))
            {
                withSb.SetEntry(OrtmPackage.StoryboardEntryName, new byte[] { 0xA0 });
                withSb.Save(ortm1);
            }
            Assert.That(OrtmConverter.ExportOrtmToRtm(ortm1, rtm2).Succeeded, Is.True);
            Assert.That(OrtmConverter.ConvertRtmToOrtm(rtm2, ortm2).Succeeded, Is.True);

            var read1 = OrtmPackage.Read(ortm1);
            var read2 = OrtmPackage.Read(ortm2);
            Assert.That(read2.Map.Charts.Select(c => c.ChartHash).ToArray(), Is.EqualTo(read1.Map.Charts.Select(c => c.ChartHash).ToArray()));
            Assert.That(read2.Map.Video, Is.EqualTo("clip.mp4"));
            Assert.That(read2.Map.VideoStartTicks, Is.EqualTo(25_002_500L));

            using (var zip2 = ZipFile.OpenRead(rtm2))
                Assert.That(zip2.Entries.Any(e => e.FullName.StartsWith("storyboard/", StringComparison.Ordinal)), Is.False);

            var set1 = OrtmPackage.ToBeatmapSet(read1, ortm1, loadNotes: true);
            using var meta2 = ReadZipJson(rtm2, "meta.json");
            Assert.That(meta2.RootElement.GetProperty("videoFile").GetString(), Is.EqualTo("clip.mp4"));
            Assert.That(meta2.RootElement.GetProperty("videoStartTime").GetDouble(), Is.EqualTo(2500.25));

            var exportedDiffs = meta2.RootElement.GetProperty("difficulties").EnumerateArray().ToList();
            for (int i = 0; i < 2; i++)
            {
                string diffFile = exportedDiffs[i].GetProperty("filename").GetString()!;
                using var diffDoc = ReadZipJson(rtm2, diffFile);
                var rootEl = diffDoc.RootElement;
                Assert.That(rootEl.GetProperty("starRating").GetDouble(), Is.EqualTo(OfficialStarRating.Calculate(set1.Difficulties[i], OfficialMods.None)).Within(1e-12));
                Assert.That(rootEl.GetProperty("starRatingNC").GetDouble(), Is.EqualTo(OfficialStarRating.Calculate(set1.Difficulties[i], OfficialMods.DoubleTime)).Within(1e-12));
                Assert.That(rootEl.GetProperty("starRatingHT").GetDouble(), Is.EqualTo(OfficialStarRating.Calculate(set1.Difficulties[i], OfficialMods.HalfTime)).Within(1e-12));
                Assert.That(rootEl.GetProperty("customKeysEnabled").GetBoolean(), Is.False);
                Assert.That(rootEl.GetProperty("numberRowEnabled").GetBoolean(), Is.EqualTo(i == 1));
                Assert.That(rootEl.GetProperty("spacebarEnabled").GetBoolean(), Is.EqualTo(i == 1));
            }
        }
    }
}
