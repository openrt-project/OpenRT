using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Rating;

namespace OpenRT.Tests.Formats
{
    [TestFixture]
    public class OrtmPackageTests
    {
        private const string ExpectedWorkedChartHash =
            "3af1cd7973458c04fc1216f0798fd1095ab76db2a4f9a0091c75263f9936c5cf";

        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-ortm-pkg-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private static OrtmMap CreateWorkedExampleMap() => new()
        {
            Title = "Example Song",
            Artist = "Example Artist",
            Mapper = "Example Mapper",
            Tags = new List<string> { "example", "demo" },
            Language = "english",
            Audio = "audio.ogg",
            Backgrounds = new List<string> { "bg.png" },
            PreviewTimeTicks = 200_000_000L,
            TimingPoints = new List<OrtmTimingPoint>
            {
                new() { TimeTicks = 2_000_000L, Bpm = 120.0, ExactSeconds = 0.19999999999999998 },
                new() { TimeTicks = 105_000_000L, Bpm = 90.0, MeterNumerator = 3, MeterDenominator = 4, SecondsOnly = true }
            },
            Charts = new List<OrtmChart>
            {
                new()
                {
                    Name = "Normal",
                    OverallDifficulty = 5.0,
                    Notes = new List<OrtmNote>
                    {
                        new(5_000_000L, FormatKeys.FromRhythmTyper("j")),
                        new(7_500_000L, FormatKeys.FromRhythmTyper("k")),
                        new(10_000_000L, FormatKeys.FromRhythmTyper("f")),
                        new(10_000_000L, FormatKeys.FromRhythmTyper("j")),
                        new(15_000_000L, FormatKeys.FromRhythmTyper("d"), OrtmNoteKind.Hold, 8_000_000L, OrtmHoldFlags.CatchEnd),
                        new(25_000_000L, FormatKeys.FromRhythmTyper("a"), OrtmNoteKind.Catch)
                    },
                    TypingSections = new List<OrtmTypingSection>
                    {
                        new(30_000_000L, 20_000_000L, "hello world")
                    }
                }
            }
        };

        private string WritePackage(
            string fileName,
            OrtmMap map,
            IReadOnlyDictionary<int, byte[]>? unknownMapKeys = null,
            params (string Name, byte[] Data)[] extraEntries)
        {
            string path = Path.Combine(root, fileName);
            using var pkg = PackageArchive.Create();
            pkg.SetEntry(map.Audio, Encoding.UTF8.GetBytes("synthetic-audio"), CompressionLevel.NoCompression);
            foreach (string bg in map.Backgrounds)
                pkg.SetEntry(bg, Encoding.UTF8.GetBytes("synthetic-bg-" + bg), CompressionLevel.NoCompression);
            foreach (var (name, data) in extraEntries)
                pkg.SetEntry(name, data, CompressionLevel.NoCompression);
            OrtmPackage.Write(path, map, pkg, unknownMapKeys);
            return path;
        }

        private string WriteRawCborPackage(string fileName, byte[]? mapCbor, params (string Name, byte[] Data)[] entries)
        {
            string path = Path.Combine(root, fileName);
            using var pkg = PackageArchive.Create();
            if (mapCbor != null)
                pkg.SetEntry(OrtmPackage.MapEntryName, mapCbor, CompressionLevel.Optimal);
            foreach (var (name, data) in entries)
                pkg.SetEntry(name, data, CompressionLevel.NoCompression);
            pkg.Save(path);
            return path;
        }

        private static Dictionary<ulong, ReadOnlyMemory<byte>> ReadUIntMap(ReadOnlyMemory<byte> cbor)
        {
            var reader = DeterministicCbor.CreateReader(cbor, requireCanonical: false);
            int count = DeterministicCbor.ReadDefiniteMapLength(reader);
            var map = new Dictionary<ulong, ReadOnlyMemory<byte>>(count);
            for (int i = 0; i < count; i++)
            {
                ulong key = reader.ReadUInt64();
                map[key] = reader.ReadEncodedValue();
            }
            reader.ReadEndMap();
            return map;
        }

        [Test]
        public void WorkedExampleMatchesSpecExactChartHashAndRebuiltColumns()
        {
            var map = CreateWorkedExampleMap();
            string path = WritePackage("worked.ortm", map);

            Assert.That(map.Charts[0].ChartHash, Is.EqualTo(ExpectedWorkedChartHash));

            var result = OrtmPackage.Read(path);
            Assert.That(result.Warnings, Is.Empty);
            Assert.That(result.HasStoryboard, Is.False);
            Assert.That(result.Map.Title, Is.EqualTo("Example Song"));
            Assert.That(result.Map.PreviewTimeTicks, Is.EqualTo(200_000_000L));
            Assert.That(result.Map.TimingPoints, Has.Count.EqualTo(2));
            Assert.That(result.Map.TimingPoints[0].ExactSeconds, Is.EqualTo(0.19999999999999998));
            Assert.That(result.Map.TimingPoints[0].RatingStartSeconds, Is.EqualTo(0.2));
            Assert.That(result.Map.TimingPoints[1].SecondsOnly, Is.True);
            Assert.That(result.Map.TimingPoints[1].ExactSeconds, Is.Null);
            Assert.That(result.Map.TimingPoints[1].RatingStartSeconds, Is.EqualTo(10.5));

            var chart = result.Map.Charts.Single();
            Assert.That(chart.ChartHash, Is.EqualTo(ExpectedWorkedChartHash));
            Assert.That(chart.Notes.Select(n => (n.StartTicks, n.Key, n.Kind, n.HoldLengthTicks, n.HoldFlags)).ToArray(), Is.EqualTo(new[]
            {
                (5_000_000L, FormatKeys.FromRhythmTyper("j"), OrtmNoteKind.Tap, 0L, OrtmHoldFlags.None),
                (7_500_000L, FormatKeys.FromRhythmTyper("k"), OrtmNoteKind.Tap, 0L, OrtmHoldFlags.None),
                (10_000_000L, FormatKeys.FromRhythmTyper("f"), OrtmNoteKind.Tap, 0L, OrtmHoldFlags.None),
                (10_000_000L, FormatKeys.FromRhythmTyper("j"), OrtmNoteKind.Tap, 0L, OrtmHoldFlags.None),
                (15_000_000L, FormatKeys.FromRhythmTyper("d"), OrtmNoteKind.Hold, 8_000_000L, OrtmHoldFlags.CatchEnd),
                (25_000_000L, FormatKeys.FromRhythmTyper("a"), OrtmNoteKind.Catch, 0L, OrtmHoldFlags.None)
            }));
            Assert.That(chart.TypingSections.Single(), Is.EqualTo(new OrtmTypingSection(30_000_000L, 20_000_000L, "hello world")));
        }

        [Test]
        public void ASummaryHoldsNoneOfWhatAChartSaysAboutItsSounds()
        {
            var map = new OrtmMap
            {
                Charts = new List<OrtmChart>
                {
                    new()
                    {
                        Mode = GameMode.Vsrg,
                        KeyCount = 4,
                        Sounds = new[] { new ChartSound(1, "kick.wav") },
                        BackgroundSounds = new[] { new BackgroundSound(0, 1, 1f) },
                        PlaysNoMusic = true
                    }
                }
            };
            var read = new OrtmReadResult(map, Array.Empty<OrtmDiagnostic>(), new Dictionary<int, byte[]>(), false);
            string archive = Path.Combine(Path.GetTempPath(), "unread.ortm");

            var summary = OrtmPackage.ToBeatmapSet(read, archive).Difficulties[0];
            var loaded = OrtmPackage.ToBeatmapSet(read, archive, loadNotes: true).Difficulties[0];

            Assert.That((summary.Sounds.Count, summary.BackgroundSounds.Count, summary.PlaysNoMusic), Is.EqualTo((0, 0, false)));
            Assert.That((loaded.Sounds.Count, loaded.BackgroundSounds.Count, loaded.PlaysNoMusic), Is.EqualTo((1, 1, true)));
        }

        [Test]
        public void CanonicalEncodingOmitsOptionalsNormalizesNegativeZeroAndUsesShortestFloat()
        {
            const double singleOnly = 1.5000001192092896; // Exact IEEE-754 float32, not representable in float16.
            const double doubleOnly = 0.19999999999999998;
            var map = new OrtmMap
            {
                Title = "Canonical Song",
                TitleRomanized = "",
                Artist = "Synthetic Artist",
                ArtistRomanized = null,
                Mapper = "Synthetic Mapper",
                Source = "",
                Description = "",
                Language = "",
                Explicit = false,
                OnlineId = "",
                Audio = "audio.ogg",
                Video = null,
                VideoStartTicks = 10_000_000L, // Must be omitted when Video is absent.
                PreviewTimeTicks = 0L,
                TimingPoints = new List<OrtmTimingPoint>
                {
                    new() { TimeTicks = 1_000_000L, Bpm = -0.0, MeterNumerator = 4, MeterDenominator = 4, ExactSeconds = -0.0 },
                    new() { TimeTicks = 2_000_000L, Bpm = 120.0, ExactSeconds = 0.2 }, // Equals TimeTicks / 1e7 -> omitted.
                    new() { TimeTicks = 3_000_000L, Bpm = singleOnly, ExactSeconds = doubleOnly }
                },
                Charts = new List<OrtmChart>
                {
                    new()
                    {
                        Name = "Taps",
                        OverallDifficulty = -0.0,
                        Notes = new List<OrtmNote> { new(0L, 10, OrtmNoteKind.Tap) },
                        Hitsounds = new List<OrtmHitsoundEntry> { OrtmHitsoundEntry.Null }
                    }
                }
            };

            byte[] encoded = OrtmPackage.EncodeMapCbor(map);
            Assert.That(() => DeterministicCbor.Validate(encoded, requireCanonical: true), Throws.Nothing);

            var rootMap = ReadUIntMap(encoded);
            Assert.That(rootMap.Keys.OrderBy(k => k).ToArray(), Is.EqualTo(new ulong[] { 0, 1, 3, 5, 12, 17, 18 }));

            var tpReader = DeterministicCbor.CreateReader(rootMap[17], requireCanonical: true);
            Assert.That(DeterministicCbor.ReadDefiniteArrayLength(tpReader), Is.EqualTo(3));
            var tp0 = ReadUIntMap(tpReader.ReadEncodedValue());
            var tp1 = ReadUIntMap(tpReader.ReadEncodedValue());
            var tp2 = ReadUIntMap(tpReader.ReadEncodedValue());
            tpReader.ReadEndArray();

            Assert.That(tp0.Keys.OrderBy(k => k).ToArray(), Is.EqualTo(new ulong[] { 1, 2, 4 }));
            Assert.That(Convert.ToHexStringLower(tp0[2].Span), Is.EqualTo("f90000"));
            Assert.That(Convert.ToHexStringLower(tp0[4].Span), Is.EqualTo("f90000"));
            Assert.That(tp1.Keys.OrderBy(k => k).ToArray(), Is.EqualTo(new ulong[] { 1, 2 }));
            Assert.That(Convert.ToHexStringLower(tp1[2].Span), Is.EqualTo("f95780"));
            Assert.That(tp2[2].Length, Is.EqualTo(5)); // float32 header + 4 bytes
            Assert.That(tp2[2].Span[0], Is.EqualTo(0xFA));
            Assert.That(tp2[4].Length, Is.EqualTo(9)); // float64 header + 8 bytes
            Assert.That(tp2[4].Span[0], Is.EqualTo(0xFB));

            var chartsReader = DeterministicCbor.CreateReader(rootMap[18], requireCanonical: true);
            Assert.That(DeterministicCbor.ReadDefiniteArrayLength(chartsReader), Is.EqualTo(1));
            var chartMap = ReadUIntMap(chartsReader.ReadEncodedValue());
            chartsReader.ReadEndArray();
            Assert.That(chartMap.Keys.OrderBy(k => k).ToArray(), Is.EqualTo(new ulong[] { 1, 4 }));

            var playMap = ReadUIntMap(chartMap[4]);
            Assert.That(playMap.Keys.OrderBy(k => k).ToArray(), Is.EqualTo(new ulong[] { 1, 2, 3 }));
            Assert.That(Convert.ToHexStringLower(playMap[1].Span), Is.EqualTo("f90000"));
        }

        [Test]
        public void NonCanonicalValidCborReadsAndHashesRawStoredBytesWithoutReencoding()
        {
            byte[] rawTiming = EncodeLax(w =>
            {
                w.WriteStartArray(1);
                w.WriteStartMap(2);
                w.WriteUInt64(2); w.WriteEncodedValue(Convert.FromHexString("fb405e000000000000")); // 120.0 as float64
                w.WriteUInt64(1); w.WriteInt64(0);
                w.WriteEndMap();
                w.WriteEndArray();
            });
            byte[] rawPlay = EncodeLax(w =>
            {
                w.WriteStartMap(3);
                w.WriteUInt64(3); w.WriteByteString(new byte[] { 10 });
                w.WriteUInt64(2); w.WriteStartArray(1); w.WriteInt64(5_000_000); w.WriteEndArray();
                w.WriteUInt64(1); w.WriteEncodedValue(Convert.FromHexString("fb4014000000000000")); // 5.0 as float64
                w.WriteEndMap();
            });
            byte[] nonCanonicalMap = EncodeLax(w =>
            {
                w.WriteStartMap(7);
                w.WriteUInt64(18);
                w.WriteStartArray(1);
                w.WriteStartMap(2);
                w.WriteUInt64(4); w.WriteEncodedValue(rawPlay);
                w.WriteUInt64(1); w.WriteTextString("Normal");
                w.WriteEndMap();
                w.WriteEndArray();
                w.WriteUInt64(17); w.WriteEncodedValue(rawTiming);
                w.WriteUInt64(12); w.WriteTextString("audio.ogg");
                w.WriteUInt64(5); w.WriteTextString("Mapper");
                w.WriteUInt64(3); w.WriteTextString("Artist");
                w.WriteUInt64(1); w.WriteTextString("Title");
                w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(1); w.WriteUInt64(0); w.WriteEndArray();
                w.WriteEndMap();
            });

            string path = WriteRawCborPackage("non-canonical.ortm", nonCanonicalMap, ("audio.ogg", new byte[] { 1, 2, 3 }));
            var read = OrtmPackage.Read(path);

            string expectedRawHash = ChartIdentity.Compute(rawTiming, rawPlay);
            Assert.That(read.Map.Charts.Single().ChartHash, Is.EqualTo(expectedRawHash));

            // Re-encoding deterministically changes the stored bytes and therefore the identity.
            string resavedPath = WritePackage("canonical-resave.ortm", read.Map);
            var resaved = OrtmPackage.Read(resavedPath);
            Assert.That(resaved.Map.Charts.Single().ChartHash, Is.Not.EqualTo(expectedRawHash));
        }

        [Test]
        public void UnknownCborKeysUnknownZipEntriesAndStoryboardSurviveReadThenWrite()
        {
            byte[] unknownMapVal = DeterministicCbor.Encode(w => w.WriteTextString("future-map"));
            byte[] unknownTpVal = DeterministicCbor.Encode(w => w.WriteUInt64(777));
            byte[] unknownChartVal = DeterministicCbor.Encode(w => w.WriteBoolean(true));
            byte[] unknownPlayVal = DeterministicCbor.Encode(w => w.WriteTextString("future-play-mechanic"));
            byte[] extraZipBytes = { 0xCA, 0xFE, 0xBA, 0xBE };
            byte[] storyboardBytes = DeterministicCbor.Encode(w => { w.WriteStartMap(1); w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(1); w.WriteUInt64(0); w.WriteEndArray(); w.WriteEndMap(); });

            var map = CreateWorkedExampleMap();
            map.TimingPoints[0].UnknownKeys[98] = unknownTpVal;
            map.Charts[0].UnknownChartKeys[97] = unknownChartVal;
            map.Charts[0].UnknownPlayKeys[96] = unknownPlayVal;

            string initialPath = WritePackage(
                "ext.ortm",
                map,
                new Dictionary<int, byte[]> { [99] = unknownMapVal },
                ("extras/custom.bin", extraZipBytes),
                (OrtmPackage.StoryboardEntryName, storyboardBytes));

            var firstRead = OrtmPackage.Read(initialPath);
            Assert.That(firstRead.HasStoryboard, Is.True);
            Assert.That(firstRead.UnknownMapKeys[99], Is.EqualTo(unknownMapVal));
            Assert.That(firstRead.Map.TimingPoints[0].UnknownKeys[98], Is.EqualTo(unknownTpVal));
            Assert.That(firstRead.Map.Charts[0].UnknownChartKeys[97], Is.EqualTo(unknownChartVal));
            Assert.That(firstRead.Map.Charts[0].UnknownPlayKeys[96], Is.EqualTo(unknownPlayVal));
            string hashWithUnknownPlay = firstRead.Map.Charts[0].ChartHash;
            Assert.That(hashWithUnknownPlay, Is.Not.EqualTo(ExpectedWorkedChartHash));

            string resavedPath = Path.Combine(root, "ext-resaved.ortm");
            using (var reopened = PackageArchive.Open(initialPath))
                OrtmPackage.Write(resavedPath, firstRead.Map, reopened, firstRead.UnknownMapKeys);

            var secondRead = OrtmPackage.Read(resavedPath);
            Assert.That(secondRead.HasStoryboard, Is.True);
            Assert.That(secondRead.UnknownMapKeys[99], Is.EqualTo(unknownMapVal));
            Assert.That(secondRead.Map.TimingPoints[0].UnknownKeys[98], Is.EqualTo(unknownTpVal));
            Assert.That(secondRead.Map.Charts[0].UnknownChartKeys[97], Is.EqualTo(unknownChartVal));
            Assert.That(secondRead.Map.Charts[0].UnknownPlayKeys[96], Is.EqualTo(unknownPlayVal));
            Assert.That(secondRead.Map.Charts[0].ChartHash, Is.EqualTo(hashWithUnknownPlay));

            using var verifyPkg = PackageArchive.Open(resavedPath);
            Assert.That(verifyPkg.ReadAllBytes("extras/custom.bin"), Is.EqualTo(extraZipBytes));
            Assert.That(verifyPkg.ReadAllBytes(OrtmPackage.StoryboardEntryName), Is.EqualTo(storyboardBytes));
        }

        private static byte[] EncodeLax(Action<CborWriter> write)
        {
            var writer = new CborWriter(CborConformanceMode.Lax);
            write(writer);
            return writer.Encode();
        }

        [Test]
        public void ValidationRejectsMissingMapUnsupportedVersionAndMissingAudio()
        {
            string noMapPath = WriteRawCborPackage("no-map.ortm", null, ("audio.ogg", new byte[] { 1 }));
            Assert.That(() => OrtmPackage.Read(noMapPath),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_ORTM_MAP_MISSING"));

            var futureMap = CreateWorkedExampleMap();
            futureMap.FormatMajorVersion = 3;
            futureMap.FormatMinorVersion = 0;
            string futurePath = WriteRawCborPackage("v3.ortm", OrtmPackage.EncodeMapCbor(futureMap), ("audio.ogg", new byte[] { 1 }));
            Assert.That(() => OrtmPackage.Read(futurePath),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_ORTM_VERSION_UNSUPPORTED").And.Message.Contain("[3, 0]"));

            byte[] missingAudioCbor = OrtmPackage.EncodeMapCbor(CreateWorkedExampleMap());
            string missingAudioPath = WriteRawCborPackage("no-audio.ortm", missingAudioCbor, ("bg.png", new byte[] { 1 }));
            Assert.That(() => OrtmPackage.Read(missingAudioPath),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_ORTM_ENTRY_MISSING"));
        }

        [Test]
        public void MissingOptionalAssetsProduceWarningsAndFallbackBackgrounds()
        {
            var map = CreateWorkedExampleMap();
            map.Backgrounds = new List<string> { "missing-bg.png", "fallback-bg.png" };
            map.Video = "missing-video.mp4";
            map.VideoStartTicks = 5_000_000L;
            map.Charts[0].Background = "missing-chart-bg.png";

            byte[] mapCbor = OrtmPackage.EncodeMapCbor(map);
            string path = WriteRawCborPackage(
                "missing-assets.ortm",
                mapCbor,
                ("audio.ogg", Encoding.UTF8.GetBytes("audio")),
                ("fallback-bg.png", Encoding.UTF8.GetBytes("png")));

            var read = OrtmPackage.Read(path);
            Assert.That(read.Warnings.Count(w => w.Code == "ERR_ORTM_ASSET_MISSING"), Is.EqualTo(3));
            Assert.That(read.Warnings.Any(w => w.Code == "ERR_ORTM_ASSET_MISSING" && w.ChartName == "Normal"), Is.True);

            var set = OrtmPackage.ToBeatmapSet(read, path, loadNotes: false);
            Assert.That(set.BackgroundEntryName, Is.EqualTo("fallback-bg.png"));
            Assert.That(set.Difficulties.Single().BackgroundEntryName, Is.EqualTo("fallback-bg.png"));

            // When every referenced background is missing, both set and chart fall back to null.
            string noBgPath = WriteRawCborPackage("no-bg.ortm", mapCbor, ("audio.ogg", Encoding.UTF8.GetBytes("audio")));
            var noBgSet = OrtmPackage.ToBeatmapSet(OrtmPackage.Read(noBgPath), noBgPath, loadNotes: false);
            Assert.That(noBgSet.BackgroundEntryName, Is.Null);
            Assert.That(noBgSet.Difficulties.Single().BackgroundEntryName, Is.Null);
        }

        [Test]
        public void InvalidChartIsDroppedWhenValidSiblingExistsAndRefusesMapWhenZeroRemain()
        {
            byte[] validPlay = DeterministicCbor.Encode(w =>
            {
                w.WriteStartMap(3);
                w.WriteUInt64(1); DeterministicCbor.WriteFiniteDouble(w, 6.0);
                w.WriteUInt64(2); w.WriteStartArray(1); w.WriteInt64(1_000_000); w.WriteEndArray();
                w.WriteUInt64(3); w.WriteByteString(new byte[] { 10 });
                w.WriteEndMap();
            });
            byte[] badPlayInvalidKey = DeterministicCbor.Encode(w =>
            {
                w.WriteStartMap(3);
                w.WriteUInt64(1); DeterministicCbor.WriteFiniteDouble(w, 5.0);
                w.WriteUInt64(2); w.WriteStartArray(1); w.WriteInt64(1_000_000); w.WriteEndArray();
                w.WriteUInt64(3); w.WriteByteString(new byte[] { 41 });
                w.WriteEndMap();
            });
            byte[] badPlayNaNOd = EncodeLax(w =>
            {
                w.WriteStartMap(3);
                w.WriteUInt64(1); w.WriteDouble(double.NaN);
                w.WriteUInt64(2); w.WriteStartArray(0); w.WriteEndArray();
                w.WriteUInt64(3); w.WriteByteString(Array.Empty<byte>());
                w.WriteEndMap();
            });

            byte[] mixedMap = BuildRawMapWithPlayMaps(("BadKey", badPlayInvalidKey), ("Valid", validPlay), ("BadOd", badPlayNaNOd));
            string mixedPath = WriteRawCborPackage("mixed.ortm", mixedMap, ("audio.ogg", new byte[] { 1 }));
            var read = OrtmPackage.Read(mixedPath);

            Assert.That(read.Map.Charts.Select(c => c.Name).ToArray(), Is.EqualTo(new[] { "Valid" }));
            Assert.That(read.Warnings.Where(w => w.Code == "ERR_ORTM_CHART_INVALID").Select(w => w.ChartName).ToArray(),
                Is.EqualTo(new[] { "BadKey", "BadOd" }));

            byte[] allBadMap = BuildRawMapWithPlayMaps(("BadKey", badPlayInvalidKey), ("BadOd", badPlayNaNOd));
            string allBadPath = WriteRawCborPackage("all-bad.ortm", allBadMap, ("audio.ogg", new byte[] { 1 }));
            Assert.That(() => OrtmPackage.Read(allBadPath),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_ORTM_CHART_INVALID"));
        }

        private static byte[] BuildRawMapWithPlayMaps(params (string Name, byte[] PlayCbor)[] charts) => EncodeLax(w =>
        {
            w.WriteStartMap(7);
            w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(1); w.WriteUInt64(0); w.WriteEndArray();
            w.WriteUInt64(1); w.WriteTextString("Test Song");
            w.WriteUInt64(3); w.WriteTextString("Test Artist");
            w.WriteUInt64(5); w.WriteTextString("Test Mapper");
            w.WriteUInt64(12); w.WriteTextString("audio.ogg");
            w.WriteUInt64(17);
            w.WriteStartArray(1);
            w.WriteStartMap(2);
            w.WriteUInt64(1); w.WriteInt64(0);
            w.WriteUInt64(2); DeterministicCbor.WriteFiniteDouble(w, 120.0);
            w.WriteEndMap();
            w.WriteEndArray();
            w.WriteUInt64(18);
            w.WriteStartArray(charts.Length);
            foreach (var (name, play) in charts)
            {
                w.WriteStartMap(2);
                w.WriteUInt64(1); w.WriteTextString(name);
                w.WriteUInt64(4); w.WriteEncodedValue(play);
                w.WriteEndMap();
            }
            w.WriteEndArray();
            w.WriteEndMap();
        });

        [Test]
        public void ValidationEnforcesFormatLimits()
        {
            byte[] emptyPlay = DeterministicCbor.Encode(w =>
            {
                w.WriteStartMap(3);
                w.WriteUInt64(1); DeterministicCbor.WriteFiniteDouble(w, 5.0);
                w.WriteUInt64(2); w.WriteStartArray(0); w.WriteEndArray();
                w.WriteUInt64(3); w.WriteByteString(Array.Empty<byte>());
                w.WriteEndMap();
            });

            // Exceeds MaxCharts (64).
            var tooManyCharts = Enumerable.Range(0, OrtmPackage.MaxCharts + 1).Select(i => ($"C{i}", emptyPlay)).ToArray();
            string manyChartsPath = WriteRawCborPackage("many-charts.ortm", BuildRawMapWithPlayMaps(tooManyCharts), ("audio.ogg", new byte[] { 1 }));
            Assert.That(() => OrtmPackage.Read(manyChartsPath),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_ORTM_LIMIT_EXCEEDED"));

            // Exceeds MaxTimingPoints.
            byte[] manyTps = EncodeLax(w =>
            {
                w.WriteStartMap(7);
                w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(1); w.WriteUInt64(0); w.WriteEndArray();
                w.WriteUInt64(1); w.WriteTextString("T");
                w.WriteUInt64(3); w.WriteTextString("A");
                w.WriteUInt64(5); w.WriteTextString("M");
                w.WriteUInt64(12); w.WriteTextString("audio.ogg");
                w.WriteUInt64(17);
                w.WriteStartArray(OrtmPackage.MaxTimingPoints + 1);
                for (int i = 0; i <= OrtmPackage.MaxTimingPoints; i++)
                {
                    w.WriteStartMap(2);
                    w.WriteUInt64(1); w.WriteInt64(i);
                    w.WriteUInt64(2); DeterministicCbor.WriteFiniteDouble(w, 120.0);
                    w.WriteEndMap();
                }
                w.WriteEndArray();
                w.WriteUInt64(18);
                w.WriteStartArray(1);
                w.WriteStartMap(2); w.WriteUInt64(1); w.WriteTextString("N"); w.WriteUInt64(4); w.WriteEncodedValue(emptyPlay); w.WriteEndMap();
                w.WriteEndArray();
                w.WriteEndMap();
            });
            string manyTpPath = WriteRawCborPackage("many-tp.ortm", manyTps, ("audio.ogg", new byte[] { 1 }));
            Assert.That(() => OrtmPackage.Read(manyTpPath),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_ORTM_LIMIT_EXCEEDED"));

            // Exceeds MaxTextBytes (65,536 UTF-8 bytes).
            byte[] longTitleCbor = EncodeLax(w =>
            {
                w.WriteStartMap(7);
                w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(1); w.WriteUInt64(0); w.WriteEndArray();
                w.WriteUInt64(1); w.WriteTextString(new string('x', OrtmPackage.MaxTextBytes + 1));
                w.WriteUInt64(3); w.WriteTextString("A");
                w.WriteUInt64(5); w.WriteTextString("M");
                w.WriteUInt64(12); w.WriteTextString("audio.ogg");
                w.WriteUInt64(17); w.WriteStartArray(1); w.WriteStartMap(2); w.WriteUInt64(1); w.WriteInt64(0); w.WriteUInt64(2); DeterministicCbor.WriteFiniteDouble(w, 120.0); w.WriteEndMap(); w.WriteEndArray();
                w.WriteUInt64(18); w.WriteStartArray(1); w.WriteStartMap(2); w.WriteUInt64(1); w.WriteTextString("N"); w.WriteUInt64(4); w.WriteEncodedValue(emptyPlay); w.WriteEndMap(); w.WriteEndArray();
                w.WriteEndMap();
            });
            string longTitlePath = WriteRawCborPackage("long-title.ortm", longTitleCbor, ("audio.ogg", new byte[] { 1 }));
            Assert.That(() => OrtmPackage.Read(longTitlePath),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_ORTM_LIMIT_EXCEEDED"));

            // Exceeds MaxCborDepth (8).
            byte[] deepNested = EncodeLax(w =>
            {
                w.WriteStartMap(1);
                w.WriteUInt64(99);
                for (int d = 0; d < OrtmPackage.MaxCborDepth; d++) w.WriteStartArray(1);
                w.WriteUInt64(1);
                for (int d = 0; d < OrtmPackage.MaxCborDepth; d++) w.WriteEndArray();
                w.WriteEndMap();
            });
            string deepPath = WriteRawCborPackage("deep.ortm", deepNested, ("audio.ogg", new byte[] { 1 }));
            Assert.That(() => OrtmPackage.Read(deepPath),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_ORTM_LIMIT_EXCEEDED"));
        }

        [Test]
        public void AListedChartCountsItsNotesAsALoadedOneDoes()
        {
            var map = CreateWorkedExampleMap();
            map.Charts[0].Notes.Add(new OrtmNote(60_000_000L, FormatKeys.FromRhythmTyper("j"), OrtmNoteKind.Mine));
            map.Charts[0].Notes.Add(new OrtmNote(61_000_000L, FormatKeys.FromRhythmTyper("k"), OrtmNoteKind.Typing));
            string path = WritePackage("counts.ortm", map);
            var read = OrtmPackage.Read(path);

            var listed = OrtmPackage.ToBeatmapSet(read, path, loadNotes: false).Difficulties.Single();
            var loaded = OrtmPackage.ToBeatmapSet(read, path, loadNotes: true).Difficulties.Single();

            static object Counts(BeatmapDifficulty d) => (d.NoteCount, d.TapCount, d.HoldCount, d.CatchCount, d.MineCount,
                d.TypingSectionCount, d.Length, d.NumberRowEnabled, d.SpacebarEnabled);
            Assert.That(Counts(listed), Is.EqualTo(Counts(loaded)));
            Assert.That(listed.MineCount, Is.EqualTo(1));
        }

        // A library lists every chart it holds, so a listed chart keeps no room for the notes it does not hold.
        [Test]
        public void AListedChartKeepsNoRoomForItsNotes()
        {
            var map = CreateWorkedExampleMap();
            string path = WritePackage("listed.ortm", map);

            var listed = OrtmPackage.ToBeatmapSet(OrtmPackage.Read(path), path, loadNotes: false).Difficulties.Single();

            Assert.That((listed.Notes.Capacity, listed.TypingSections.Capacity, listed.TimingPoints.Capacity, listed.ScrollVelocities.Capacity),
                Is.EqualTo((0, 0, 0, 0)));
        }

        [Test]
        public void ToBeatmapSetLoadDifficultyAndTryExtractAssetPreserveSecondsOnlyFidelity()
        {
            const double exactSecondsOnly = 1.6849999999999998;
            var map = CreateWorkedExampleMap();
            map.TimingPoints = new List<OrtmTimingPoint>
            {
                new() { TimeTicks = 2_000_000L, Bpm = 120.0, ExactSeconds = 0.19999999999999998, SecondsOnly = false },
                new() { TimeTicks = ChartTime.FromSeconds(exactSecondsOnly).Ticks, Bpm = 120.0, ExactSeconds = exactSecondsOnly, SecondsOnly = true }
            };
            map.Charts[0].Notes.Add(new OrtmNote(35_000_000L, FormatKeys.FromRhythmTyper("1")));
            map.Charts[0].Notes.Add(new OrtmNote(40_000_000L, FormatKeys.SpaceKey));

            string path = WritePackage("projection.ortm", map);
            var read = OrtmPackage.Read(path);

            var summarySet = OrtmPackage.ToBeatmapSet(read, path, loadNotes: false);
            var summaryDiff = summarySet.Difficulties.Single();
            Assert.That(summaryDiff.IsLoaded, Is.False);
            Assert.That(summaryDiff.Notes, Is.Empty);
            Assert.That(summaryDiff.NoteCount, Is.EqualTo(8));
            Assert.That(summaryDiff.HoldCount, Is.EqualTo(1));
            Assert.That(summaryDiff.CatchCount, Is.EqualTo(1));
            Assert.That(summaryDiff.TypingSectionCount, Is.EqualTo(1));
            Assert.That(summaryDiff.NumberRowEnabled, Is.True);
            Assert.That(summaryDiff.SpacebarEnabled, Is.True);
            Assert.That(summaryDiff.Length, Is.EqualTo(TimeSpan.FromTicks(50_000_000L)));

            // SecondsOnly maps to Offset=null with exact TimeSeconds so Snaps.SecondsOf preserves IEEE-754 anchor precision.
            Assert.That(summarySet.Meta.TimingPoints[0].Offset, Is.EqualTo(TimeSpan.FromTicks(2_000_000L)));
            Assert.That(summarySet.Meta.TimingPoints[0].TimeSeconds, Is.EqualTo(0.19999999999999998));
            Assert.That(summarySet.Meta.TimingPoints[1].Offset, Is.Null);
            Assert.That(summarySet.Meta.TimingPoints[1].TimeSeconds, Is.EqualTo(exactSecondsOnly));
            Assert.That(summarySet.Meta.TimingPoints[1].Time, Is.EqualTo(TimeSpan.FromTicks(ChartTime.FromSeconds(exactSecondsOnly).Ticks)));

            var loaded = OrtmPackage.LoadDifficulty(path, 0, summarySet);
            Assert.That(loaded, Is.Not.Null);
            Assert.That(loaded!.IsLoaded, Is.True);
            Assert.That(loaded.Notes, Has.Count.EqualTo(8));
            Assert.That(loaded.TypingSections, Has.Count.EqualTo(1));
            Assert.That(loaded.TimingPoints[1].Offset, Is.Null);
            Assert.That(loaded.TimingPoints[1].TimeSeconds, Is.EqualTo(exactSecondsOnly));
            Assert.That(OrtmPackage.LoadDifficulty(path, 5, summarySet), Is.Null);
            Assert.That(OrtmPackage.LoadDifficulty(path, -1, summarySet), Is.Null);

            // SecondsOnly timing points project cleanly into RhythmRating without failing snap evaluation.
            var fullSet = OrtmPackage.ToBeatmapSet(read, path, loadNotes: true);
            var ratingFromOrtm = RhythmRating.Rate(fullSet, fullSet.Difficulties[0], 1.0);
            Assert.That(ratingFromOrtm.Status, Is.Not.EqualTo(RatingStatus.Failed));

            string destAudio = Path.Combine(root, "extracted", "audio.ogg");
            Assert.That(OrtmPackage.TryExtractAsset(path, "audio.ogg", destAudio), Is.True);
            Assert.That(File.ReadAllText(destAudio), Is.EqualTo("synthetic-audio"));
            Assert.That(Directory.GetFiles(Path.Combine(root, "extracted"), "*.tmp"), Is.Empty);
            Assert.That(OrtmPackage.TryExtractAsset(path, "does-not-exist.ogg", Path.Combine(root, "extracted", "missing")), Is.False);
        }
    }
}
