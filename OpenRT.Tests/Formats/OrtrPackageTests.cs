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
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Tests.Formats
{
    [TestFixture]
    public class OrtrPackageTests
    {
        private static readonly byte[] SampleChartHash = Convert.FromHexString(
            "2d711642b726b04401627ca9fbac32f5c8530fb1903cc4db02258717921a4881");

        private static readonly long[] SpecWindows = { 195_000, 495_000, 825_000, 1_125_000, 1_365_000, 1_735_000 };

        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-ortr-pkg-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private static OrtrReplay CreateWorkedExampleReplay() => new()
        {
            Version = OrtrPackage.Version,
            Origin = OrtrReplay.OriginOpenRt,
            ChartHash = SampleChartHash.ToArray(),
            ChartName = "Expert",
            ProfileId = "0123456789abcdef0123456789abcdef",
            FirstTicks = 11_900_000,
            PlayedAtUnixSeconds = 1792434600,
            GameVersion = "0.9.0",
            Ruleset = OrtrReplay.RulesetOpenRt,
            RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
            Mods = new List<string>(),
            RatePermille = 1000,
            AudioOffsetMs = 12,
            VisualOffsetMs = 0,
            ReleaseOffsetMs = 0,
            WindowsTicks = SpecWindows.ToArray(),
            ReleaseWindowsTicks = SpecWindows.ToArray(),
            Events = new List<OrtrEvent>
            {
                new(12_000_000, 12, OrtrEventKind.Press),
                new(12_800_000, 12, OrtrEventKind.Release),
                new(18_500_000, 17, OrtrEventKind.Press),
                new(19_010_000, 17, OrtrEventKind.Release)
            },
            Results = new OrtrResults
            {
                Counts = new ulong[] { 2, 0, 0, 0, 0, 0 },
                Score = 656,
                Accuracy = 9_993_970,
                MaxCombo = 2
            }
        };

        private string WriteRawPackage(string fileName, byte[]? replayCbor, byte[]? hashBytes, params (string Name, byte[] Data)[] extraEntries)
        {
            string path = Path.Combine(root, fileName);
            using var pkg = PackageArchive.Create();
            if (replayCbor != null)
                pkg.SetEntry(OrtrPackage.ReplayEntryName, replayCbor, CompressionLevel.Optimal);
            if (hashBytes != null)
                pkg.SetEntry(OrtrPackage.HashEntryName, hashBytes, CompressionLevel.NoCompression);
            foreach (var (name, data) in extraEntries)
                pkg.SetEntry(name, data, CompressionLevel.NoCompression);
            pkg.Save(path);
            return path;
        }

        private string WriteCborWithMatchingHash(string fileName, byte[] replayCbor, params (string Name, byte[] Data)[] extraEntries)
        {
            byte[] hash = Encoding.ASCII.GetBytes(OrtrPackage.ComputeReplaySha256(replayCbor));
            return WriteRawPackage(fileName, replayCbor, hash, extraEntries);
        }

        private static byte[] EncodeLax(Action<CborWriter> write)
        {
            var writer = new CborWriter(CborConformanceMode.Lax, convertIndefiniteLengthEncodings: false, allowMultipleRootLevelValues: false);
            write(writer);
            return writer.Encode();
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

        private static void AssertInvalidCode(TestDelegate action, string expectedCode)
        {
            var ex = Assert.Throws<InvalidDataException>(action);
            Assert.That(ex!.Message, Does.Contain(expectedCode));
        }

        [Test]
        public void FullRoundTripPreservesAllKeysIncludingMetadataWindowsProfileIdAndMapLayout()
        {
            var openRt = CreateWorkedExampleReplay();
            openRt.MapId = "map-42";
            openRt.ChartId = "chart-7";
            openRt.SourceFileSha256 = new string('a', 64);
            openRt.ReadingVersion = ChartReading.Version;
            openRt.SourceChart = "1";
            openRt.BmsMd5 = "0123456789abcdef0123456789abcdef";
            openRt.Mods = new List<string> { "double-time", "no-fail" };
            openRt.RatePermille = 1500;
            openRt.AudioOffsetMs = -8;
            openRt.VisualOffsetMs = 14;
            openRt.ReleaseOffsetMs = -3;
            openRt.Typing = new List<OrtrTypingInput>
            {
                new(10_000_000, OrtrTypingKind.Char, 'A'),
                new(10_500_000, OrtrTypingKind.Backspace, 0),
                new(11_000_000, OrtrTypingKind.FreeToggle, 0)
            };
            openRt.Pauses = new List<OrtrPause>
            {
                new(12_100_000, 1500, 1, 2),
                new(18_600_000, 420, 4, 4)
            };
            openRt.StoryboardVisuals = true;

            string openRtPath = Path.Combine(root, "full-openrt.ortr");
            OrtrPackage.Write(openRtPath, openRt);

            using (var archive = PackageArchive.Open(openRtPath))
            {
                byte[] rawCbor = archive.ReadAllBytes(OrtrPackage.ReplayEntryName);
                Assert.That(() => DeterministicCbor.Validate(rawCbor, requireCanonical: true), Throws.Nothing);
                var topMap = ReadUIntMap(rawCbor);
                Assert.That(topMap.ContainsKey(6), Is.False, "player name key 6 is never written");
                Assert.That(topMap.ContainsKey(19), Is.False, "import key 19 is never written");
                var tagReader = DeterministicCbor.CreateReader(topMap[7], requireCanonical: true);
                Assert.That(tagReader.ReadTag(), Is.EqualTo(CborTag.UnixTimeSeconds));
                Assert.That(tagReader.ReadUInt64(), Is.EqualTo(1792434600UL));
            }

            var readOpenRt = OrtrPackage.Read(openRtPath);
            Assert.That(readOpenRt.Warnings, Is.Empty);
            Assert.That(readOpenRt.Replay.Version, Is.EqualTo(OrtrPackage.Version));
            Assert.That(readOpenRt.Replay.MapId, Is.EqualTo("map-42"));
            Assert.That(readOpenRt.Replay.ChartId, Is.EqualTo("chart-7"));
            Assert.That(readOpenRt.Replay.SourceFileSha256, Is.EqualTo(openRt.SourceFileSha256));
            Assert.That(readOpenRt.Replay.ReadingVersion, Is.EqualTo(ChartReading.Version));
            Assert.That(readOpenRt.Replay.SourceChart, Is.EqualTo("1"));
            Assert.That(readOpenRt.Replay.BmsMd5, Is.EqualTo(openRt.BmsMd5));
            Assert.That(readOpenRt.Replay.ProfileId, Is.EqualTo(openRt.ProfileId));
            Assert.That(readOpenRt.Replay.FirstTicks, Is.EqualTo(11_900_000L));
            Assert.That(readOpenRt.Replay.PlayedAtUnixSeconds, Is.EqualTo(1792434600UL));
            Assert.That(readOpenRt.Replay.AudioOffsetMs, Is.EqualTo(-8));
            Assert.That(readOpenRt.Replay.VisualOffsetMs, Is.EqualTo(14));
            Assert.That(readOpenRt.Replay.ReleaseOffsetMs, Is.EqualTo(-3));
            Assert.That(readOpenRt.Replay.ReleaseWindowsTicks, Is.EqualTo(SpecWindows));
            Assert.That(readOpenRt.Replay.Typing, Is.EqualTo(openRt.Typing));
            Assert.That(readOpenRt.Replay.Pauses, Is.EqualTo(openRt.Pauses));
            Assert.That(readOpenRt.Replay.StoryboardVisuals, Is.True);
            Assert.That(readOpenRt.Replay.Results!.Score, Is.EqualTo(656UL));

            // VSRG replay round-trips played layout (23/24/27) and distinct map layout (34) without fabricating assumptions.
            var vsrg = new OrtrReplay
            {
                Version = OrtrPackage.Version,
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = SampleChartHash.ToArray(),
                GameVersion = "0.9.0",
                Ruleset = OrtrReplay.RulesetVsrgTimedOd,
                RulesVersion = OpenRT.Gameplay.Scoring.VsrgTimedOdRuleset.Version,
                RatePermille = 1000,
                WindowsTicks = new long[] { 160_000, 400_000, 730_000, 1_030_000, 1_270_000, 1_640_000 },
                ReleaseWindowsTicks = new long[] { 240_000, 600_000, 1_095_000, 1_545_000, 1_905_000, 2_460_000 },
                KeyCount = 12,
                Halves = 2,
                MapLayout = new OrtrLaneLayout(12, 0UL, TwoHalves: false),
                Events = new List<OrtrEvent> { new(1_000_000, 0, OrtrEventKind.Press) }
            };
            string vsrgPath = Path.Combine(root, "full-vsrg.ortr");
            OrtrPackage.Write(vsrgPath, vsrg);
            var readVsrg = OrtrPackage.Read(vsrgPath);
            Assert.That(readVsrg.Replay.KeyCount, Is.EqualTo(12));
            Assert.That(readVsrg.Replay.Halves, Is.EqualTo(2));
            Assert.That(readVsrg.Replay.MapLayout, Is.EqualTo(new OrtrLaneLayout(12, 0UL, TwoHalves: false)));
            Assert.That(readVsrg.Replay.ReleaseWindowsTicks, Is.EqualTo(vsrg.ReleaseWindowsTicks));
        }

        [Test]
        public void CanonicalEncodingOmitsEmptyOptionalsAndWritesSha256WithoutLineFeedWhileReaderAcceptsOptionalLf()
        {
            var replay = CreateWorkedExampleReplay();
            replay.MapId = "";
            replay.ChartId = null;
            replay.ChartName = "";
            replay.ProfileId = null;
            replay.FirstTicks = null;
            replay.SourceFileSha256 = null;
            replay.ReadingVersion = null;
            replay.SourceChart = null;
            replay.BmsMd5 = null;
            replay.PlayedAtUnixSeconds = null;
            replay.Results = null;
            replay.Typing.Clear();
            replay.Pauses.Clear();
            replay.StoryboardVisuals = null;

            string path = Path.Combine(root, "canonical.ortr");
            OrtrPackage.Write(path, replay);

            byte[] rawCbor;
            byte[] rawHash;
            using (var archive = PackageArchive.Open(path))
            {
                rawCbor = archive.ReadAllBytes(OrtrPackage.ReplayEntryName);
                rawHash = archive.ReadAllBytes(OrtrPackage.HashEntryName);
            }

            Assert.That(() => DeterministicCbor.Validate(rawCbor, requireCanonical: true), Throws.Nothing);
            var topKeys = ReadUIntMap(rawCbor).Keys.OrderBy(k => k).ToArray();
            Assert.That(topKeys, Is.EqualTo(new ulong[] { 0, 1, 2, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 25 }));

            Assert.That(rawHash.Length, Is.EqualTo(64));
            Assert.That(rawHash[^1], Is.Not.EqualTo((byte)'\n'));
            string expectedHex = OrtrPackage.ComputeReplaySha256(rawCbor);
            Assert.That(Encoding.ASCII.GetString(rawHash), Is.EqualTo(expectedHex));

            // Reader accepts a single trailing LF in replay.sha256.
            string withLfPath = WriteRawPackage("with-lf.ortr", rawCbor, Encoding.ASCII.GetBytes(expectedHex + "\n"));
            var readLf = OrtrPackage.Read(withLfPath);
            Assert.That(readLf.ReplaySha256, Is.EqualTo(expectedHex));
        }

        [Test]
        public void UnknownCborKeysAndUnknownZipEntriesSurviveReadThenWrite()
        {
            byte[] unknownTop = DeterministicCbor.Encode(w => w.WriteTextString("future-top"));
            byte[] unknownEvents = DeterministicCbor.Encode(w => w.WriteUInt64(901));
            byte[] unknownTyping = DeterministicCbor.Encode(w => w.WriteBoolean(true));
            byte[] unknownPauses = DeterministicCbor.Encode(w => w.WriteTextString("pause-meta"));
            byte[] unknownResults = DeterministicCbor.Encode(w => w.WriteUInt64(42));
            byte[] extraZipData = { 0xDE, 0xAD, 0xBE, 0xEF };

            var replay = CreateWorkedExampleReplay();
            replay.Typing.Add(new OrtrTypingInput(10_000_000, OrtrTypingKind.Char, 'x'));
            replay.Pauses.Add(new OrtrPause(12_000_000, 300, 0, 1));
            replay.UnknownTopKeys[99] = unknownTop;
            replay.UnknownEventsKeys[98] = unknownEvents;
            replay.UnknownTypingKeys[97] = unknownTyping;
            replay.UnknownPausesKeys[96] = unknownPauses;
            replay.Results!.UnknownKeys[95] = unknownResults;

            string initialPath = Path.Combine(root, "unknowns-initial.ortr");
            using (var seedArchive = PackageArchive.Create())
            {
                seedArchive.SetEntry("extras/custom.bin", extraZipData, CompressionLevel.NoCompression);
                OrtrPackage.Write(initialPath, replay, seedArchive);
            }

            var firstRead = OrtrPackage.Read(initialPath);
            Assert.That(firstRead.Replay.Version, Is.EqualTo(OrtrPackage.Version));
            Assert.That(firstRead.UnknownKeys[99], Is.EqualTo(unknownTop));
            Assert.That(firstRead.Replay.UnknownEventsKeys[98], Is.EqualTo(unknownEvents));
            Assert.That(firstRead.Replay.UnknownTypingKeys[97], Is.EqualTo(unknownTyping));
            Assert.That(firstRead.Replay.UnknownPausesKeys[96], Is.EqualTo(unknownPauses));
            Assert.That(firstRead.Replay.Results!.UnknownKeys[95], Is.EqualTo(unknownResults));

            string resavedPath = Path.Combine(root, "unknowns-resaved.ortr");
            using (var reopened = PackageArchive.Open(initialPath))
                OrtrPackage.Write(resavedPath, firstRead.Replay, reopened);

            var secondRead = OrtrPackage.Read(resavedPath);
            Assert.That(secondRead.UnknownKeys[99], Is.EqualTo(unknownTop));
            Assert.That(secondRead.Replay.UnknownEventsKeys[98], Is.EqualTo(unknownEvents));
            Assert.That(secondRead.Replay.UnknownTypingKeys[97], Is.EqualTo(unknownTyping));
            Assert.That(secondRead.Replay.UnknownPausesKeys[96], Is.EqualTo(unknownPauses));
            Assert.That(secondRead.Replay.Results!.UnknownKeys[95], Is.EqualTo(unknownResults));

            using var verifyArchive = PackageArchive.Open(resavedPath);
            Assert.That(verifyArchive.ReadAllBytes("extras/custom.bin"), Is.EqualTo(extraZipData));
        }

        [Test]
        public void UnknownUintAndNegativeKeysInsideMapLayoutSurviveReadThenWrite()
        {
            var vsrg = new OrtrReplay
            {
                Version = OrtrPackage.Version,
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = SampleChartHash.ToArray(),
                GameVersion = "0.9.0",
                Ruleset = OrtrReplay.RulesetVsrgContinuous,
                RulesVersion = OpenRT.Gameplay.Scoring.VsrgContinuousRuleset.Version,
                RatePermille = 1000,
                WindowsTicks = SpecWindows.ToArray(),
                ReleaseWindowsTicks = SpecWindows.ToArray(),
                KeyCount = 12,
                MapLayout = new OrtrLaneLayout(12, 0UL, TwoHalves: true),
                Events = new List<OrtrEvent> { new(1_000_000, 0, OrtrEventKind.Press) }
            };

            byte[] encodedVal42 = DeterministicCbor.Encode(w => w.WriteUInt64(42));
            byte[] mapLayoutWithUnknowns = EncodeLax(w =>
            {
                w.WriteStartMap(4);
                w.WriteUInt64(0); w.WriteUInt64(12);
                w.WriteUInt64(2); w.WriteBoolean(true);
                w.WriteUInt64(3); w.WriteUInt64(42);
                w.WriteInt64(-1); w.WriteUInt64(42);
                w.WriteEndMap();
            });

            var map = ReadUIntMap(OrtrPackage.EncodeReplayCbor(vsrg)).ToDictionary(kv => kv.Key, kv => kv.Value.ToArray());
            map[34] = mapLayoutWithUnknowns;
            byte[] initialCbor = EncodeLax(w =>
            {
                w.WriteStartMap(map.Count);
                foreach (var (k, v) in map.OrderBy(kv => kv.Key))
                {
                    w.WriteUInt64(k);
                    w.WriteEncodedValue(v);
                }
                w.WriteEndMap();
            });

            string initialPath = WriteCborWithMatchingHash("maplayout-unknowns-initial.ortr", initialCbor);
            var firstRead = OrtrPackage.Read(initialPath);
            Assert.That(firstRead.Replay.MapLayout, Is.EqualTo(new OrtrLaneLayout(12, 0UL, TwoHalves: true)));
            Assert.That(firstRead.Replay.UnknownMapLayoutKeys[3], Is.EqualTo(encodedVal42));

            string resavedPath = Path.Combine(root, "maplayout-unknowns-resaved.ortr");
            OrtrPackage.Write(resavedPath, firstRead.Replay);

            var secondRead = OrtrPackage.Read(resavedPath);
            Assert.That(secondRead.Replay.MapLayout, Is.EqualTo(new OrtrLaneLayout(12, 0UL, TwoHalves: true)));
            Assert.That(secondRead.Replay.UnknownMapLayoutKeys[3], Is.EqualTo(encodedVal42));

            using var archive = PackageArchive.Open(resavedPath);
            byte[] resavedCbor = archive.ReadAllBytes(OrtrPackage.ReplayEntryName);
            Assert.That(() => DeterministicCbor.Validate(resavedCbor, requireCanonical: true), Throws.Nothing);

            var resavedTop = ReadUIntMap(resavedCbor);
            var reader = DeterministicCbor.CreateReader(resavedTop[34], requireCanonical: true);
            int entryCount = DeterministicCbor.ReadDefiniteMapLength(reader);
            ulong? uintKey3 = null;
            ulong? negKeyMinus1 = null;
            for (int i = 0; i < entryCount; i++)
            {
                if (reader.PeekState() == CborReaderState.UnsignedInteger)
                {
                    ulong k = reader.ReadUInt64();
                    if (k == 3) uintKey3 = reader.ReadUInt64();
                    else reader.SkipValue();
                }
                else
                {
                    long k = reader.ReadInt64();
                    if (k == -1) negKeyMinus1 = reader.ReadUInt64();
                    else reader.SkipValue();
                }
            }
            reader.ReadEndMap();

            Assert.That(entryCount, Is.EqualTo(4));
            Assert.That(uintKey3, Is.EqualTo(42UL));
            Assert.That(negKeyMinus1, Is.EqualTo(42UL));
        }

        private static byte[] EncodeMinimalValidCborWithOverrides(Dictionary<ulong, byte[]> overrides, params ulong[] removeKeys)
        {
            byte[] baseline = OrtrPackage.EncodeReplayCbor(CreateWorkedExampleReplay());
            var map = ReadUIntMap(baseline).ToDictionary(kv => kv.Key, kv => kv.Value.ToArray());
            foreach (ulong k in removeKeys) map.Remove(k);
            foreach (var (k, v) in overrides) map[k] = v;

            return EncodeLax(w =>
            {
                w.WriteStartMap(map.Count);
                foreach (var (k, v) in map.OrderBy(kv => kv.Key))
                {
                    w.WriteUInt64(k);
                    w.WriteEncodedValue(v);
                }
                w.WriteEndMap();
            });
        }

        [Test]
        public void ValidationSteps1Through4EnforcePackageHashCborAndVersionPrecedence()
        {
            // Step 1: Missing replay.cbor fails as package error even when replay.sha256 is also missing.
            string noCbor = WriteRawPackage("step1-missing.ortr", replayCbor: null, hashBytes: null);
            AssertInvalidCode(() => OrtrPackage.Read(noCbor), "ERR_ORTR_PACKAGE_INVALID");

            string corruptZip = Path.Combine(root, "step1-corrupt.ortr");
            File.WriteAllBytes(corruptZip, Encoding.ASCII.GetBytes("not-a-zip"));
            AssertInvalidCode(() => OrtrPackage.Read(corruptZip), "ERR_ORTR_PACKAGE_INVALID");

            // Step 2: Hash mismatch fires before CBOR decoding (even with garbage replay.cbor bytes).
            byte[] malformedCbor = { 0xFF, 0xFE };
            string badHash = WriteRawPackage("step2-mismatch.ortr", malformedCbor, Encoding.ASCII.GetBytes(new string('0', 64)));
            AssertInvalidCode(() => OrtrPackage.Read(badHash), "ERR_ORTR_HASH_MISMATCH");

            string upperHash = WriteRawPackage("step2-upper.ortr", malformedCbor, Encoding.ASCII.GetBytes(OrtrPackage.ComputeReplaySha256(malformedCbor).ToUpperInvariant()));
            AssertInvalidCode(() => OrtrPackage.Read(upperHash), "ERR_ORTR_HASH_MISMATCH");

            string crlfHash = WriteRawPackage("step2-crlf.ortr", malformedCbor, Encoding.ASCII.GetBytes(OrtrPackage.ComputeReplaySha256(malformedCbor) + "\r\n"));
            AssertInvalidCode(() => OrtrPackage.Read(crlfHash), "ERR_ORTR_HASH_MISMATCH");

            // Step 3: Unsupported numbered or future version fires before float/field validation.
            byte[] legacyWithFloat = EncodeMinimalValidCborWithOverrides(new Dictionary<ulong, byte[]>
            {
                [0] = EncodeLax(w => { w.WriteStartArray(2); w.WriteUInt64(1); w.WriteUInt64(0); w.WriteEndArray(); }),
                [99] = EncodeLax(w => w.WriteDouble(1.5))
            });
            AssertInvalidCode(() => OrtrPackage.Read(WriteCborWithMatchingHash("step3-legacy-float.ortr", legacyWithFloat)), "ERR_ORTR_VERSION_UNSUPPORTED");

            // Step 4: CBOR invalid (float or text key) on current version fires before missing fields.
            byte[] floatInCurrentVersion = EncodeMinimalValidCborWithOverrides(new Dictionary<ulong, byte[]>
            {
                [99] = EncodeLax(w => w.WriteDouble(1.5))
            });
            AssertInvalidCode(() => OrtrPackage.Read(WriteCborWithMatchingHash("step4-float.ortr", floatInCurrentVersion)), "ERR_ORTR_CBOR_INVALID");

            byte[] textKeyRoot = EncodeLax(w => { w.WriteStartMap(1); w.WriteTextString("version"); w.WriteUInt64(1); w.WriteEndMap(); });
            AssertInvalidCode(() => OrtrPackage.Read(WriteCborWithMatchingHash("step4-textkey.ortr", textKeyRoot)), "ERR_ORTR_CBOR_INVALID");

            // Unknown dated version fires before missing required keys.
            byte[] futureVersionMissingFields = EncodeLax(w =>
            {
                w.WriteStartMap(1);
                w.WriteUInt64(0);
                w.WriteTextString("2099-01-01");
                w.WriteEndMap();
            });
            AssertInvalidCode(() => OrtrPackage.Read(WriteCborWithMatchingHash("step3-future.ortr", futureVersionMissingFields)), "ERR_ORTR_VERSION_UNSUPPORTED");
        }

        [Test]
        public void ValidationSteps5And6RejectInvalidFieldsOffsetRateOverflowAndTickBoundsBeforeEvents()
        {
            // Bad events map included alongside field defects to verify Steps 5-6 fire before Step 7.
            byte[] badEvents = EncodeLax(w => { w.WriteStartMap(0); w.WriteEndMap(); });

            // Signed-64 overflow on audioOffset * ratePermille * 10.
            byte[] offsetOverflow = EncodeMinimalValidCborWithOverrides(new Dictionary<ulong, byte[]>
            {
                [12] = EncodeLax(w => w.WriteUInt64(1000)),
                [13] = EncodeLax(w => w.WriteInt64(long.MaxValue / 100)),
                [17] = badEvents
            });
            AssertInvalidCode(() => OrtrPackage.Read(WriteCborWithMatchingHash("step6-offset-ovf.ortr", offsetOverflow)), "ERR_ORTR_FIELD_INVALID");

            // Signed-64 overflow on 500 * ratePermille * 10.
            byte[] rateOverflow = EncodeMinimalValidCborWithOverrides(new Dictionary<ulong, byte[]>
            {
                [12] = EncodeLax(w => w.WriteUInt64((ulong)(long.MaxValue / 5000) + 1UL)),
                [17] = badEvents
            });
            AssertInvalidCode(() => OrtrPackage.Read(WriteCborWithMatchingHash("step6-rate-ovf.ortr", rateOverflow)), "ERR_ORTR_FIELD_INVALID");

            // Window exceeding MaxTimeMagnitudeTicks (2^61 - 1).
            byte[] windowOutOfBounds = EncodeMinimalValidCborWithOverrides(new Dictionary<ulong, byte[]>
            {
                [16] = EncodeLax(w =>
                {
                    w.WriteStartArray(6);
                    for (int i = 0; i < 5; i++) w.WriteUInt64(1000);
                    w.WriteUInt64((ulong)OrtrPackage.MaxTimeMagnitudeTicks + 1UL);
                    w.WriteEndArray();
                }),
                [17] = badEvents
            });
            AssertInvalidCode(() => OrtrPackage.Read(WriteCborWithMatchingHash("step6-win-bounds.ortr", windowOutOfBounds)), "ERR_ORTR_FIELD_INVALID");

            // Missing chartHash or missing releaseWindows fails Step 5 before Step 7 events.
            byte[] missingHash = EncodeMinimalValidCborWithOverrides(new Dictionary<ulong, byte[]> { [17] = badEvents }, removeKeys: 2);
            AssertInvalidCode(() => OrtrPackage.Read(WriteCborWithMatchingHash("step5-no-hash.ortr", missingHash)), "ERR_ORTR_FIELD_INVALID");

            byte[] missingReleaseWindows = EncodeMinimalValidCborWithOverrides(new Dictionary<ulong, byte[]> { [17] = badEvents }, removeKeys: 25);
            AssertInvalidCode(() => OrtrPackage.Read(WriteCborWithMatchingHash("step5-no-release-win.ortr", missingReleaseWindows)), "ERR_ORTR_FIELD_INVALID");

            byte[] badProfileId = EncodeMinimalValidCborWithOverrides(new Dictionary<ulong, byte[]>
            {
                [33] = EncodeLax(w => w.WriteTextString("not-a-valid-profile-id")),
                [17] = badEvents
            });
            AssertInvalidCode(() => OrtrPackage.Read(WriteCborWithMatchingHash("step5-bad-profile.ortr", badProfileId)), "ERR_ORTR_FIELD_INVALID");
        }

        [Test]
        public void ValidationSteps7Through10EnforceEventsTypingPausesAndResultsInOrder()
        {
            byte[] badTyping = EncodeLax(w => { w.WriteStartMap(0); w.WriteEndMap(); });
            byte[] badPauses = EncodeLax(w => { w.WriteStartMap(0); w.WriteEndMap(); });
            byte[] badResults = EncodeLax(w => { w.WriteStartMap(0); w.WriteEndMap(); });

            // Step 7: Events invalid (key 41, negative delta, tick > 2^61-1) fires before Step 8 bad typing.
            byte[] badKeyEvent = EncodeMinimalValidCborWithOverrides(new Dictionary<ulong, byte[]>
            {
                [17] = EncodeLax(w =>
                {
                    w.WriteStartMap(3);
                    w.WriteUInt64(0); w.WriteStartArray(1); w.WriteInt64(1000); w.WriteEndArray();
                    w.WriteUInt64(1); w.WriteStartArray(1); w.WriteUInt64(41); w.WriteEndArray();
                    w.WriteUInt64(2); w.WriteStartArray(1); w.WriteUInt64(0); w.WriteEndArray();
                    w.WriteEndMap();
                }),
                [20] = badTyping
            });
            AssertInvalidCode(() => OrtrPackage.Read(WriteCborWithMatchingHash("step7-key41.ortr", badKeyEvent)), "ERR_ORTR_EVENTS_INVALID");

            byte[] eventTickOutOfBounds = EncodeMinimalValidCborWithOverrides(new Dictionary<ulong, byte[]>
            {
                [17] = EncodeLax(w =>
                {
                    w.WriteStartMap(3);
                    w.WriteUInt64(0); w.WriteStartArray(1); w.WriteInt64(OrtrPackage.MaxTimeMagnitudeTicks + 1); w.WriteEndArray();
                    w.WriteUInt64(1); w.WriteStartArray(1); w.WriteUInt64(0); w.WriteEndArray();
                    w.WriteUInt64(2); w.WriteStartArray(1); w.WriteUInt64(0); w.WriteEndArray();
                    w.WriteEndMap();
                }),
                [20] = badTyping
            });
            AssertInvalidCode(() => OrtrPackage.Read(WriteCborWithMatchingHash("step7-tickbounds.ortr", eventTickOutOfBounds)), "ERR_ORTR_EVENTS_INVALID");

            // Duplicate press/release is not an error; reader emits WARN_ORTR_DUPLICATE_KEY_STATE.
            var dupReplay = CreateWorkedExampleReplay();
            dupReplay.Events = new List<OrtrEvent>
            {
                new(1_000_000, 12, OrtrEventKind.Press),
                new(2_000_000, 12, OrtrEventKind.Press),
                new(3_000_000, 17, OrtrEventKind.Release)
            };
            string dupPath = Path.Combine(root, "step7-dup-warn.ortr");
            OrtrPackage.Write(dupPath, dupReplay);
            var dupRead = OrtrPackage.Read(dupPath);
            Assert.That(dupRead.Warnings.Count(w => w.Code == "WARN_ORTR_DUPLICATE_KEY_STATE"), Is.EqualTo(2));

            // Step 8: Typing invalid (surrogate 0xD800, non-zero char on backspace/freeToggle) fires before Step 9 bad pauses.
            static byte[] MakeTyping(long time, ulong kind, ulong ch) => EncodeLax(w =>
            {
                w.WriteStartMap(3);
                w.WriteUInt64(0); w.WriteStartArray(1); w.WriteInt64(time); w.WriteEndArray();
                w.WriteUInt64(1); w.WriteStartArray(1); w.WriteUInt64(kind); w.WriteEndArray();
                w.WriteUInt64(2); w.WriteStartArray(1); w.WriteUInt64(ch); w.WriteEndArray();
                w.WriteEndMap();
            });

            byte[] surrogateChar = EncodeMinimalValidCborWithOverrides(new Dictionary<ulong, byte[]> { [20] = MakeTyping(1000, 0, 0xD800), [21] = badPauses });
            AssertInvalidCode(() => OrtrPackage.Read(WriteCborWithMatchingHash("step8-surrogate.ortr", surrogateChar)), "ERR_ORTR_TYPING_INVALID");

            byte[] backspaceNonZero = EncodeMinimalValidCborWithOverrides(new Dictionary<ulong, byte[]> { [20] = MakeTyping(1000, 1, 'a'), [21] = badPauses });
            AssertInvalidCode(() => OrtrPackage.Read(WriteCborWithMatchingHash("step8-bs-nonzero.ortr", backspaceNonZero)), "ERR_ORTR_TYPING_INVALID");

            byte[] freeToggleNonZero = EncodeMinimalValidCborWithOverrides(new Dictionary<ulong, byte[]> { [20] = MakeTyping(1000, 2, 1), [21] = badPauses });
            AssertInvalidCode(() => OrtrPackage.Read(WriteCborWithMatchingHash("step8-ft-nonzero.ortr", freeToggleNonZero)), "ERR_ORTR_TYPING_INVALID");

            // Step 9: Pauses invalid (overlapping and out-of-bounds [startEvents, endEvents)) fires before Step 10 bad results.
            byte[] overlappingPauses = EncodeMinimalValidCborWithOverrides(new Dictionary<ulong, byte[]>
            {
                [21] = EncodeLax(w =>
                {
                    w.WriteStartMap(4);
                    w.WriteUInt64(0); w.WriteStartArray(2); w.WriteInt64(1000); w.WriteUInt64(100); w.WriteEndArray();
                    w.WriteUInt64(1); w.WriteStartArray(2); w.WriteUInt64(50); w.WriteUInt64(50); w.WriteEndArray();
                    w.WriteUInt64(2); w.WriteStartArray(2); w.WriteUInt64(0); w.WriteUInt64(1); w.WriteEndArray();
                    w.WriteUInt64(3); w.WriteStartArray(2); w.WriteUInt64(2); w.WriteUInt64(3); w.WriteEndArray();
                    w.WriteEndMap();
                }),
                [18] = badResults
            });
            AssertInvalidCode(() => OrtrPackage.Read(WriteCborWithMatchingHash("step9-overlap.ortr", overlappingPauses)), "ERR_ORTR_PAUSES_INVALID");

            byte[] oobPause = EncodeMinimalValidCborWithOverrides(new Dictionary<ulong, byte[]>
            {
                [21] = EncodeLax(w =>
                {
                    w.WriteStartMap(4);
                    w.WriteUInt64(0); w.WriteStartArray(1); w.WriteInt64(1000); w.WriteEndArray();
                    w.WriteUInt64(1); w.WriteStartArray(1); w.WriteUInt64(50); w.WriteEndArray();
                    w.WriteUInt64(2); w.WriteStartArray(1); w.WriteUInt64(2); w.WriteEndArray();
                    w.WriteUInt64(3); w.WriteStartArray(1); w.WriteUInt64(5); w.WriteEndArray(); // events.Count == 4
                    w.WriteEndMap();
                }),
                [18] = badResults
            });
            AssertInvalidCode(() => OrtrPackage.Read(WriteCborWithMatchingHash("step9-oob.ortr", oobPause)), "ERR_ORTR_PAUSES_INVALID");

            // Step 10: Results invalid (missing required keys / wrong counts length).
            byte[] invalidResults = EncodeMinimalValidCborWithOverrides(new Dictionary<ulong, byte[]> { [18] = badResults });
            AssertInvalidCode(() => OrtrPackage.Read(WriteCborWithMatchingHash("step10-results.ortr", invalidResults)), "ERR_ORTR_RESULTS_INVALID");
        }

        [Test]
        public void RejudgeWorksAgainstOrtmChartAndBeatmapDifficultyAndReportsMismatchWithoutTreatingFileAsDamaged()
        {
            var replay = CreateWorkedExampleReplay();
            string matchPath = Path.Combine(root, "worked-match.ortr");
            OrtrPackage.Write(matchPath, replay);
            var readMatch = OrtrPackage.Read(matchPath);

            var ortmChart = new OrtmChart
            {
                Name = "Expert",
                Notes = new List<OrtmNote>
                {
                    new(11_900_000, 12, OrtmNoteKind.Hold, HoldLengthTicks: 880_000),
                    new(18_520_000, 17, OrtmNoteKind.Tap)
                }
            };

            var difficulty = new BeatmapDifficulty
            {
                Name = "Expert",
                Notes = new List<HitNote>
                {
                    new() { Key = "D", StartTime = TimeSpan.FromTicks(11_900_000), EndTime = TimeSpan.FromTicks(12_780_000), TypeString = "hold" },
                    new() { Key = "K", StartTime = TimeSpan.FromTicks(18_520_000), TypeString = "tap" }
                }
            };

            var viaOrtm = OrtrPackage.Rejudge(readMatch.Replay, ortmChart);
            var viaDiff = OrtrPackage.Rejudge(readMatch.Replay, difficulty);

            Assert.That(viaOrtm.MatchesStoredResults, Is.True);
            Assert.That(viaOrtm.MismatchDetail, Is.Null);
            Assert.That(viaOrtm.Summary, Is.EqualTo(new TickJudgeSummary(2, 0, 0, 0, 0, 0, 656, 9_993_970, 2)));
            Assert.That(viaDiff, Is.EqualTo(viaOrtm));

            // Stored results disagree with re-judged values, yet replay.sha256 is valid: file loads cleanly, mismatch reported.
            var mismatchReplay = CreateWorkedExampleReplay();
            mismatchReplay.Results = new OrtrResults
            {
                Counts = new ulong[] { 1, 1, 0, 0, 0, 0 },
                Score = 600,
                Accuracy = 9_999_999,
                MaxCombo = 1
            };
            string mismatchPath = Path.Combine(root, "worked-mismatch.ortr");
            OrtrPackage.Write(mismatchPath, mismatchReplay);
            var readMismatch = OrtrPackage.Read(mismatchPath);

            var rejudgedMismatch = OrtrPackage.Rejudge(readMismatch.Replay, ortmChart);
            Assert.That(rejudgedMismatch.MatchesStoredResults, Is.False);
            Assert.That(rejudgedMismatch.MismatchDetail, Is.Not.Null);
            Assert.That(rejudgedMismatch.MismatchDetail, Does.Contain("counts"));
            Assert.That(rejudgedMismatch.MismatchDetail, Does.Contain("score"));
            Assert.That(rejudgedMismatch.MismatchDetail, Does.Contain("accuracy"));
            Assert.That(rejudgedMismatch.MismatchDetail, Does.Contain("maxCombo"));
            Assert.That(rejudgedMismatch.Summary.Score, Is.EqualTo(656));

            // Unknown ruleset cannot be re-judged.
            var unknownRulesetReplay = CreateWorkedExampleReplay();
            unknownRulesetReplay.Ruleset = 99;
            var ex = Assert.Throws<NotSupportedException>(() => OrtrPackage.Rejudge(unknownRulesetReplay, ortmChart));
            Assert.That(ex!.Message, Does.Contain("ERR_ORTR_RULESET_UNSUPPORTED"));
        }
    }
}
