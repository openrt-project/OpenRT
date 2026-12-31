using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;

namespace OpenRT.Tests.Formats
{
    /// <summary>
    /// Safeguard against silent chart-reader drift: reads deterministic fixtures for every format in
    /// <see cref="ChartReading.AllReaders"/>, hashes every field produced by each reader, and compares the
    /// per-format digest against the committed <c>reader-digests.json</c> paired with <c>(format, version, revision)</c>.
    /// </summary>
    [TestFixture]
    public class ChartReaderFixtureHashTests
    {
        private string root = "";

        [SetUp]
        public void SetUp() => root = Directory.CreateTempSubdirectory("openrt-reader-digest-").FullName;

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private static string DigestsPath()
        {
            for (string? dir = TestContext.CurrentContext.TestDirectory; dir != null; dir = Path.GetDirectoryName(dir))
            {
                string candidate = Path.Combine(dir, "OpenRT.Tests", "Fixtures", "ChartReading", "reader-digests.json");
                if (File.Exists(candidate))
                    return candidate;
            }
            throw new FileNotFoundException("ERR_READER_DIGEST_FIXTURE_MISSING: could not locate reader-digests.json.");
        }

        [Test]
        public void AllFormatReadersMatchCommittedFixtureDigests()
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(DigestsPath()));
            var committed = new Dictionary<string, (string Version, int Revision, string Digest)>(StringComparer.Ordinal);
            foreach (var entry in doc.RootElement.GetProperty("readers").EnumerateArray())
            {
                string format = entry.GetProperty("format").GetString()!;
                string version = entry.GetProperty("version").GetString()!;
                int revision = entry.GetProperty("revision").GetInt32();
                string digest = entry.GetProperty("digest").GetString()!;
                committed[format] = (version, revision, digest);
            }

            string[] registeredFormats = ChartReading.AllReaders.Select(r => r.Format).OrderBy(f => f, StringComparer.Ordinal).ToArray();
            string[] committedFormats = committed.Keys.OrderBy(f => f, StringComparer.Ordinal).ToArray();
            Assert.That(committedFormats, Is.EqualTo(registeredFormats),
                "Every format in ChartReading.AllReaders must have an entry in reader-digests.json.");

            var actual = ComputeAllDigests();
            Assert.Multiple(() =>
            {
                foreach (var spec in ChartReading.AllReaders)
                {
                    var expected = committed[spec.Format];
                    Assert.That(expected.Version, Is.EqualTo(spec.Version),
                        $"reader-digests.json version for '{spec.Format}' is out of sync with ChartReading.Version.");
                    Assert.That(expected.Revision, Is.EqualTo(spec.Revision),
                        $"reader-digests.json revision for '{spec.Format}' is out of sync with ChartReading.");
                    Assert.That(actual[spec.Format], Is.EqualTo(expected.Digest),
                        $"Format '{spec.Format}' ({spec.Version} rev {spec.Revision}) reader output changed. "
                        + "Bump ChartReading.Version or that format's revision and update reader-digests.json if intentional.");
                }
            });
        }

        [Test]
        public void DigestHasherDetectsSingleFieldDrift()
        {
            var sets = ReadOsuFixtures();
            string baseline = HashSets(sets);

            sets[0].Set.Difficulties[0].Notes[0].StartTime += TimeSpan.FromTicks(1);
            Assert.That(HashSets(sets), Is.Not.EqualTo(baseline), "note timing drift must change digest");

            sets = ReadOsuFixtures();
            sets[0].Set.Difficulties[0].ScratchMask ^= 1UL;
            Assert.That(HashSets(sets), Is.Not.EqualTo(baseline), "scratch mask drift must change digest");

            sets = ReadOsuFixtures();
            sets[0].Set.Meta.Bpm += 0.001;
            Assert.That(HashSets(sets), Is.Not.EqualTo(baseline), "BPM drift must change digest");

            sets = ReadOsuFixtures();
            sets[0].Set.Difficulties[0].SourceChart = "1";
            Assert.That(HashSets(sets), Is.Not.EqualTo(baseline), "source chart drift must change digest");
        }

        private Dictionary<string, string> ComputeAllDigests() => new(StringComparer.Ordinal)
        {
            [ChartReading.FormatRtm] = HashSets(ReadRtmFixtures()),
            [ChartReading.FormatOrtm] = HashSets(ReadOrtmFixtures()),
            [ChartReading.FormatOsu] = HashSets(ReadOsuFixtures()),
            [ChartReading.FormatStep] = HashSets(ReadStepFixtures()),
            [ChartReading.FormatBms] = HashSets(ReadBmsFixtures())
        };

        private List<(string Label, BeatmapSet Set)> ReadRtmFixtures()
        {
            const string metaJson = """
                {
                  "mapsetId": "fixture-rtm-1",
                  "songName": "Fixture Typed",
                  "artistName": "Synth Artist",
                  "mapper": "Fixture Mapper",
                  "description": "Deterministic typing fixture",
                  "tags": "typing fixture",
                  "language": "english",
                  "audioFile": "audio.ogg",
                  "backgroundFiles": ["bg.png"],
                  "previewTime": 1500,
                  "timingPoints": [{ "offset": 0, "time": 0, "bpm": 140, "timeSignature": [4, 4] }],
                  "difficulties": [{ "diffId": "d-hard", "name": "Hard", "filename": "hard.rtm.json" }]
                }
                """;
            const string diffJson = """
                {
                  "diffId": "d-hard",
                  "name": "Hard",
                  "overallDifficulty": 7.5,
                  "starRating": 4.25,
                  "notes": [
                    { "key": "a", "time": 1000, "type": "tap" },
                    { "key": "s", "startTime": 1500, "endTime": 2100, "type": "hold", "catchStart": true, "catchEnd": true },
                    { "key": "d", "time": 2500, "type": "catch" }
                  ],
                  "typingSections": [
                    { "text": "steady rhythm", "startTime": 3000, "endTime": 4200 }
                  ]
                }
                """;

            string archivePath = WriteZip(Path.Combine(root, "rtm", "fixture.rtm"),
                ("meta.json", metaJson), ("hard.rtm.json", diffJson), ("audio.ogg", "a"), ("bg.png", "b"));
            BeatmapSet archiveSet = RtmParser.ReadArchive(archivePath)!;
            Assert.That(archiveSet, Is.Not.Null);
            foreach (var d in archiveSet.Difficulties) Assert.That(RtmParser.LoadDifficulty(d), Is.True);

            string extractedDir = Directory.CreateDirectory(Path.Combine(root, "rtm-extracted")).FullName;
            WriteUtf8(Path.Combine(extractedDir, "meta.json"), metaJson);
            WriteUtf8(Path.Combine(extractedDir, "hard.rtm.json"), diffJson);
            WriteUtf8(Path.Combine(extractedDir, "audio.ogg"), "a");
            WriteUtf8(Path.Combine(extractedDir, "bg.png"), "b");
            BeatmapSet folderSet = RtmParser.LoadFromDirectory(extractedDir)!;
            Assert.That(folderSet, Is.Not.Null);

            string convertedPath = Path.Combine(root, "rtm", "converted.ortm");
            Assert.That(OrtmConverter.ConvertRtmToOrtm(archivePath, convertedPath).Succeeded, Is.True);
            BeatmapSet convertedSet = RtmParser.ReadArchive(convertedPath)!;
            Assert.That(convertedSet, Is.Not.Null);
            foreach (var d in convertedSet.Difficulties) Assert.That(RtmParser.LoadDifficulty(d), Is.True);

            return new() { ("rtm-archive", archiveSet), ("rtm-folder", folderSet), ("rtm-converted", convertedSet) };
        }

        private List<(string Label, BeatmapSet Set)> ReadOrtmFixtures()
        {
            string ortmPath = Path.Combine(root, "ortm", "fixture.ortm");
            Directory.CreateDirectory(Path.GetDirectoryName(ortmPath)!);
            var map = new OrtmMap
            {
                Title = "Fixture Packed",
                TitleRomanized = "Fixture Packed Romaji",
                Artist = "Synth Artist",
                ArtistRomanized = "Synth Romaji",
                Mapper = "Fixture Mapper",
                Source = "Fixture OST",
                Description = "Deterministic ortm fixture",
                Tags = new List<string> { "ortm", "fixture" },
                Language = "instrumental",
                OnlineId = "fixture-ortm-1",
                Audio = "audio.ogg",
                Backgrounds = new List<string> { "bg.png" },
                PreviewTimeTicks = 15_000_000L,
                TimingPoints = new List<OrtmTimingPoint> { new() { TimeTicks = 0L, Bpm = 160.0 } },
                Charts = new List<OrtmChart>
                {
                    new()
                    {
                        Name = "4K Mania",
                        OnlineId = "ch-mania",
                        Mode = GameMode.Vsrg,
                        KeyCount = 4,
                        OverallDifficulty = 8.0,
                        Notes = new List<OrtmNote>
                        {
                            new(5_000_000L, 0, OrtmNoteKind.Tap),
                            new(10_000_000L, 1, OrtmNoteKind.Hold, 5_000_000L),
                            new(16_000_000L, 2, OrtmNoteKind.Roll, 4_000_000L),
                            new(22_000_000L, 3, OrtmNoteKind.Mine)
                        }
                    }
                }
            };
            using (var pkg = PackageArchive.Create())
            {
                pkg.SetEntry("audio.ogg", Encoding.ASCII.GetBytes("a"), CompressionLevel.NoCompression);
                pkg.SetEntry("bg.png", Encoding.ASCII.GetBytes("b"), CompressionLevel.NoCompression);
                OrtmPackage.Write(ortmPath, map, pkg);
            }
            BeatmapSet set = RtmParser.ReadArchive(ortmPath)!;
            Assert.That(set, Is.Not.Null);
            foreach (var d in set.Difficulties) Assert.That(RtmParser.LoadDifficulty(d), Is.True);
            return new() { ("ortm-archive", set) };
        }

        private List<(string Label, BeatmapSet Set)> ReadOsuFixtures()
        {
            const string osuText =
                "osu file format v14\n\n[General]\nAudioFilename: audio.ogg\nPreviewTime: 1000\nMode: 3\n\n"
                + "[Metadata]\nTitle:Fixture Osu\nArtist:Synth Artist\nCreator:Fixture Mapper\nVersion:4K Hard\nBeatmapSetID:12345\n\n"
                + "[Difficulty]\nCircleSize:4\nOverallDifficulty:8\n\n"
                + "[Events]\n0,0,\"bg.png\",0,0\n\n"
                + "[TimingPoints]\n0,500,4,2,0,100,1,0\n2000,-50,4,2,0,100,0,0\n\n"
                + "[HitObjects]\n"
                + "64,192,1000,1,0,0:0:0:0:\n"
                + "192,192,1500,128,0,2100:0:0:0:0:\n"
                + "320,192,2500,1,0,0:0:0:0:\n";

            string folder = Directory.CreateDirectory(Path.Combine(root, "osu-folder")).FullName;
            WriteUtf8(Path.Combine(folder, "chart.osu"), osuText);
            WriteUtf8(Path.Combine(folder, "audio.ogg"), "a");
            WriteUtf8(Path.Combine(folder, "bg.png"), "b");
            BeatmapSet folderSet = ExternalFolderChartSource.LoadFolder(folder, loadNotes: true)!;
            Assert.That(folderSet, Is.Not.Null);

            string oszPath = WriteZip(Path.Combine(root, "osu", "fixture.osz"),
                ("chart.osu", osuText), ("audio.ogg", "a"), ("bg.png", "b"));
            BeatmapSet oszSet = RtmParser.ReadArchive(oszPath)!;
            Assert.That(oszSet, Is.Not.Null);
            foreach (var d in oszSet.Difficulties) Assert.That(RtmParser.LoadDifficulty(d), Is.True);

            return new() { ("osu-folder", folderSet), ("osz-archive", oszSet) };
        }

        private List<(string Label, BeatmapSet Set)> ReadStepFixtures()
        {
            const string sscText =
                "#VERSION:0.83;\n#TITLE:Fixture Step;\n#ARTIST:Synth Artist;\n#CREDIT:Fixture Mapper;\n"
                + "#MUSIC:audio.ogg;\n#BACKGROUND:bg.png;\n#OFFSET:0.000;\n#BPMS:0.000=120.000,4.000=180.000;\n#STOPS:2.000=0.250;\n"
                + "#NOTEDATA:;\n#STEPSTYPE:dance-single;\n#DIFFICULTY:Hard;\n#METER:8;\n#NOTES:\n"
                + "1000\n0200\n0300\n00M0\n,\n0004\n0000\n0003\n1001\n;\n"
                + "#NOTEDATA:;\n#STEPSTYPE:dance-double;\n#DIFFICULTY:Challenge;\n#METER:12;\n#NOTES:\n"
                + "10000001\n01000010\n00100100\n00011000\n;\n";

            string folder = Directory.CreateDirectory(Path.Combine(root, "step-folder")).FullName;
            WriteUtf8(Path.Combine(folder, "song.ssc"), sscText);
            WriteUtf8(Path.Combine(folder, "audio.ogg"), "a");
            WriteUtf8(Path.Combine(folder, "bg.png"), "b");
            BeatmapSet folderSet = ExternalFolderChartSource.LoadFolder(folder, loadNotes: true)!;
            Assert.That(folderSet, Is.Not.Null);
            return new() { ("step-ssc", folderSet) };
        }

        private List<(string Label, BeatmapSet Set)> ReadBmsFixtures()
        {
            const string bmsText =
                "#PLAYER 1\n#TITLE Fixture BMS\n#ARTIST Synth Artist\n#BPM 150\n#BPM01 180\n#STOP01 48\n"
                + "#LNTYPE 1\n#WAV01 kick.wav\n#WAV02 snare.wav\n#STAGEFILE bg.png\n"
                + "#00101:01000000\n#00111:01000200\n#00116:00010000\n#00152:01000100\n#00208:0100\n#00209:0001\n#002D3:0100\n";

            string folder = Directory.CreateDirectory(Path.Combine(root, "bms-folder")).FullName;
            WriteUtf8(Path.Combine(folder, "chart.bms"), bmsText);
            WriteUtf8(Path.Combine(folder, "kick.wav"), "a");
            WriteUtf8(Path.Combine(folder, "snare.wav"), "b");
            WriteUtf8(Path.Combine(folder, "bg.png"), "c");
            BeatmapSet folderSet = ExternalFolderChartSource.LoadFolder(folder, loadNotes: true)!;
            Assert.That(folderSet, Is.Not.Null);
            return new() { ("bms-7k1", folderSet) };
        }

        private string HashSets(IEnumerable<(string Label, BeatmapSet Set)> sets)
        {
            var sb = new StringBuilder(4096);
            foreach (var (label, set) in sets)
            {
                sb.Append("SET|").Append(label).Append('\n');
                AppendLine(sb, "key", set.SetKey);
                AppendLine(sb, "sourceKind", set.SourceKind.ToString(CultureInfo.InvariantCulture));
                AppendLine(sb, "hasStoryboard", set.HasStoryboard ? "1" : "0");
                AppendLine(sb, "audioIsKeySound", set.AudioIsKeySound ? "1" : "0");
                AppendLine(sb, "audioFilePath", RelPath(set.AudioFilePath));
                AppendLine(sb, "bgFilePath", RelPath(set.BackgroundFilePath));
                AppendLine(sb, "videoFilePath", RelPath(set.VideoFilePath));
                AppendLine(sb, "audioEntry", set.AudioEntryName);
                AppendLine(sb, "bgEntry", set.BackgroundEntryName);

                var m = set.Meta;
                AppendLine(sb, "meta.mapsetId", m.MapsetId);
                AppendLine(sb, "meta.songName", m.SongName);
                AppendLine(sb, "meta.titleRom", m.TitleRomanized);
                AppendLine(sb, "meta.artist", m.ArtistName);
                AppendLine(sb, "meta.artistRom", m.ArtistRomanized);
                AppendLine(sb, "meta.mapper", m.Mapper);
                AppendLine(sb, "meta.source", m.Source);
                AppendLine(sb, "meta.desc", m.Description);
                AppendLine(sb, "meta.tags", m.Tags);
                AppendLine(sb, "meta.lang", m.Language);
                AppendLine(sb, "meta.explicit", m.Explicit ? "1" : "0");
                AppendLine(sb, "meta.bpm", DoubleBits(m.Bpm));
                AppendLine(sb, "meta.offset", m.Offset.Ticks.ToString(CultureInfo.InvariantCulture));
                AppendLine(sb, "meta.preview", m.PreviewTime.Ticks.ToString(CultureInfo.InvariantCulture));
                AppendLine(sb, "meta.audioFile", m.AudioFile);
                AppendLine(sb, "meta.videoFile", m.VideoFile);
                AppendLine(sb, "meta.videoStart", m.VideoStartTime?.Ticks.ToString(CultureInfo.InvariantCulture));
                AppendLine(sb, "meta.hitsounds", m.HasCustomHitsounds ? "1" : "0");
                AppendLine(sb, "meta.bgs", string.Join(",", m.BackgroundFiles));
                AppendTimingPoints(sb, "set.tp", set.TimingPoints);
                AppendTimingPoints(sb, "meta.tp", m.TimingPoints);

                foreach (var d in set.Difficulties)
                {
                    sb.Append("DIFF\n");
                    AppendLine(sb, "diffId", d.DiffId);
                    AppendLine(sb, "name", d.Name);
                    AppendLine(sb, "entry", d.EntryName);
                    AppendLine(sb, "od", DoubleBits(d.OverallDifficulty));
                    AppendLine(sb, "stars", DoubleBits(d.StarRating));
                    AppendLine(sb, "bgFile", d.BgFile);
                    AppendLine(sb, "bgPath", RelPath(d.BackgroundFilePath));
                    AppendLine(sb, "bgEntry", d.BackgroundEntryName);
                    AppendLine(sb, "flags", $"{d.CustomKeysEnabled}|{d.NumberRowEnabled}|{d.SpacebarEnabled}|{d.TwoHalves}|{d.HasUnknownPlayData}|{d.HasNoIdentity}|{d.PlaysNoMusic}");
                    AppendLine(sb, "mode", $"{(int)d.Mode}|{d.KeyCount}|{d.ScratchMask}");
                    AppendLine(sb, "counts", $"{d.NoteCount}|{d.TapCount}|{d.HoldCount}|{d.CatchCount}|{d.MineCount}|{d.RollCount}|{d.TypingSectionCount}|{d.Length.Ticks}");
                    AppendLine(sb, "hashes", $"{d.ChartHash}|{d.FirstTicks}|{d.RatingHash}|{d.SourceFileSha256}|{d.ReadingVersion}|{d.SourceChart}|{d.BmsMd5}");
                    AppendTimingPoints(sb, "diff.tp", d.TimingPoints);
                    if (d.ChartTimingPoints != null) AppendTimingPoints(sb, "diff.ctp", d.ChartTimingPoints);
                    foreach (var sv in d.ScrollVelocities)
                        AppendLine(sb, "sv", $"{sv.TimeTicks}|{DoubleBits(sv.Multiplier)}");
                    if (d.BeatAnchors != null)
                        foreach (var a in d.BeatAnchors)
                            AppendLine(sb, "anchor", $"{a.TimeTicks}|{DoubleBits(a.Beat)}|{DoubleBits(a.BeatLengthMs)}");
                    foreach (var s in d.Sounds)
                        AppendLine(sb, "sound", $"{s.Id}|{s.Name}|{s.Folder}");
                    foreach (var bg in d.BackgroundSounds)
                        AppendLine(sb, "bgsound", $"{bg.TimeTicks}|{bg.SoundId}|{FloatBits(bg.Volume)}");
                    foreach (var n in d.Notes)
                    {
                        string sound = n.Sound == null ? "" : $"{n.Sound.SoundId}:{FloatBits(n.Sound.Volume)}:{n.Sound.EndSoundId}:{FloatBits(n.Sound.EndVolume)}";
                        AppendLine(sb, "note", $"{n.Key}|{n.Column}|{n.JudgingRank}|{n.StartTime.Ticks}|{n.EffectiveEndTime.Ticks}|{(int)n.Type}|{n.CatchStart}|{n.CatchEnd}|{sound}");
                    }
                    foreach (var ts in d.TypingSections)
                        AppendLine(sb, "typing", $"{ts.StartTime.Ticks}|{ts.EndTime.Ticks}|{ts.Text}");
                }
            }
            return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
        }

        private string? RelPath(string? path) =>
            string.IsNullOrEmpty(path) ? null : Path.GetRelativePath(root, path).Replace('\\', '/');

        private static void AppendTimingPoints(StringBuilder sb, string tag, IReadOnlyList<TimingPoint> points)
        {
            foreach (var tp in points)
            {
                string sig = tp.TimeSignature == null ? "" : string.Join("/", tp.TimeSignature);
                AppendLine(sb, tag, $"{tp.Time.Ticks}|{tp.Offset?.Ticks}|{(tp.TimeSeconds.HasValue ? DoubleBits(tp.TimeSeconds.Value) : "")}|{DoubleBits(tp.Bpm)}|{sig}");
            }
        }

        private static void AppendLine(StringBuilder sb, string key, string? value) =>
            sb.Append(key).Append('=').Append(value ?? "<null>").Append('\n');

        private static string DoubleBits(double value) =>
            BitConverter.DoubleToInt64Bits(value == 0.0 ? 0.0 : value).ToString("x16", CultureInfo.InvariantCulture);

        private static string FloatBits(float value) =>
            BitConverter.SingleToInt32Bits(value == 0.0f ? 0.0f : value).ToString("x8", CultureInfo.InvariantCulture);

        private static void WriteUtf8(string path, string content) =>
            File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        private static string WriteZip(string path, params (string Name, string Content)[] entries)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (File.Exists(path)) File.Delete(path);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (var (name, content) in entries)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                w.Write(content);
            }
            return path;
        }
    }
}
