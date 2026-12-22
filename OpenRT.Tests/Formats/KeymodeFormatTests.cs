using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Graphics;

namespace OpenRT.Tests.Formats
{
    [TestFixture]
    public class KeymodeFormatTests
    {
        private const string ExpectedWorkedExampleHash =
            "3af1cd7973458c04fc1216f0798fd1095ab76db2a4f9a0091c75263f9936c5cf";

        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-keymode-fmt-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        [Test]
        public void KeymodeKeyValidationLabelsAndRoleConversion()
        {
            Assert.That(KeymodeKey.Typing.IsValid, Is.True);
            Assert.That(KeymodeKey.Typing.Label, Is.EqualTo("Typing"));
            Assert.That(KeymodeKey.Typing.HasScratch, Is.False);
            Assert.That(KeymodeKey.Typing.RoleOf(0), Is.EqualTo(LaneRole.Normal));
            Assert.That(KeymodeKey.Typing.RoleOf(40), Is.EqualTo(LaneRole.Normal));
            Assert.That(() => KeymodeKey.Typing.RoleOf(41), Throws.TypeOf<ArgumentOutOfRangeException>());

            var k4 = KeymodeKey.Vsrg(4);
            var k7 = KeymodeKey.Vsrg(7);
            var k7Plus1 = KeymodeKey.Vsrg(8, 1UL << 0);
            var k14Plus2 = KeymodeKey.Vsrg(16, (1UL << 0) | (1UL << 15));
            var k18 = KeymodeKey.Vsrg(18);

            Assert.That(k4.IsValid, Is.True);
            Assert.That(k4.Label, Is.EqualTo("4K"));
            Assert.That(k7.Label, Is.EqualTo("7K"));
            Assert.That(k7Plus1.IsValid, Is.True);
            Assert.That(k7Plus1.HasScratch, Is.True);
            Assert.That(k7Plus1.Label, Is.EqualTo("7K+1"));
            Assert.That(k7Plus1.RoleOf(0), Is.EqualTo(LaneRole.Scratch));
            Assert.That(k7Plus1.RoleOf(7), Is.EqualTo(LaneRole.Normal));
            Assert.That(k14Plus2.Label, Is.EqualTo("14K+2"));
            Assert.That(k18.IsValid, Is.True);
            Assert.That(k18.Label, Is.EqualTo("18K"));

            // Out-of-range key counts and scratch bits.
            Assert.That(KeymodeKey.Vsrg(0).IsValid, Is.False);
            Assert.That(KeymodeKey.Vsrg(19).IsValid, Is.False);
            Assert.That(KeymodeKey.Vsrg(4, 1UL << 4).IsValid, Is.False);
            Assert.That(new KeymodeKey(GameMode.Typing, 4, 0).IsValid, Is.False);
            Assert.That(new KeymodeKey(GameMode.Typing, 41, 1).IsValid, Is.False);

            var roles = KeymodeKey.RolesFromMask(8, 1UL << 0);
            Assert.That(roles[0], Is.EqualTo(LaneRole.Scratch));
            Assert.That(roles.Skip(1).All(r => r == LaneRole.Normal), Is.True);
            Assert.That(KeymodeKey.MaskFromRoles(roles), Is.EqualTo(1UL));
            Assert.That(() => KeymodeKey.RolesFromMask(4, 1UL << 4), Throws.TypeOf<ArgumentOutOfRangeException>());

            var sv = new ScrollVelocityPoint(12_345_000L, 1.5);
            Assert.That(sv.TimeMs, Is.EqualTo(1234.5).Within(1e-9));
        }

        [Test]
        public void BeatmapDifficultySummarizeCountsMinesSeparatelyFromTaps()
        {
            Assert.That((int)NoteType.Mine, Is.EqualTo(4));
            var diff = new BeatmapDifficulty
            {
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                Notes = new List<HitNote>
                {
                    new() { Column = 0, Time = TimeSpan.FromMilliseconds(500), TypeString = "tap" },
                    new() { Column = 1, RawStartTime = TimeSpan.FromMilliseconds(1000), EndTime = TimeSpan.FromMilliseconds(1500), TypeString = "hold" },
                    new() { Column = 2, Time = TimeSpan.FromMilliseconds(2000), TypeString = "mine" },
                    new() { Column = 3, Time = TimeSpan.FromMilliseconds(2500), TypeString = "mine" }
                }
            };

            diff.Summarize();

            Assert.That(diff.NoteCount, Is.EqualTo(4));
            Assert.That(diff.TapCount, Is.EqualTo(1));
            Assert.That(diff.HoldCount, Is.EqualTo(1));
            Assert.That(diff.MineCount, Is.EqualTo(2));
            Assert.That(diff.Length, Is.EqualTo(TimeSpan.FromMilliseconds(2500)));
            Assert.That(diff.Keymode, Is.EqualTo(KeymodeKey.Vsrg(4)));
        }

        [Test]
        public void ChartIndexV4PersistsKeymodeFieldsAndReadsV3WithTypingDefaults()
        {
            Assert.That(ChartIndex.CurrentVersion, Is.EqualTo(4));

            string v3Path = Path.Combine(root, "v3-index.json");
            File.WriteAllText(v3Path,
                """{"version":3,"entries":{"/songs/a.ortm":{"length":123,"writeTicks":456,"setKey":"a","sourceKind":1,"meta":{"songName":"Legacy"},"difficulties":[{"entry":"chart:0","name":"Normal","notes":10,"taps":8,"holds":2}]}}}""");

            var upgraded = ChartIndex.Load(v3Path);
            Assert.That(upgraded.Version, Is.EqualTo(4));
            Assert.That(upgraded.Changed, Is.True);
            Assert.That(upgraded.Entries, Contains.Key("/songs/a.ortm"));

            var v3Set = upgraded.Entries["/songs/a.ortm"].ToSet("/songs/a.ortm");
            Assert.That(v3Set.Difficulties, Has.Count.EqualTo(1));
            Assert.That(v3Set.Difficulties[0].Mode, Is.EqualTo(GameMode.Typing));
            Assert.That(v3Set.Difficulties[0].KeyCount, Is.EqualTo(FormatKeys.KeyCount));
            Assert.That(v3Set.Difficulties[0].ScratchMask, Is.EqualTo(0UL));
            Assert.That(v3Set.Difficulties[0].MineCount, Is.EqualTo(0));

            string v4Path = Path.Combine(root, "v4-index.json");
            var idx = new ChartIndex();
            var vsrgEntry = new ChartIndexEntry
            {
                Length = 999,
                WriteTicks = 1234,
                SetKey = "vsrg-set",
                SourceKind = 1,
                Difficulties = new List<DifficultySummary>
                {
                    new()
                    {
                        EntryName = "chart:0",
                        Name = "7K+1 Hard",
                        Mode = GameMode.Vsrg,
                        KeyCount = 8,
                        ScratchMask = 1UL,
                        NoteCount = 120,
                        TapCount = 100,
                        HoldCount = 15,
                        MineCount = 5
                    }
                }
            };
            idx.Entries["/songs/v.ortm"] = vsrgEntry;
            idx.Save(v4Path);

            var reloaded = ChartIndex.Load(v4Path);
            Assert.That(reloaded.Version, Is.EqualTo(4));
            Assert.That(reloaded.Changed, Is.False);
            var reloadedDiff = reloaded.Entries["/songs/v.ortm"].ToSet("/songs/v.ortm").Difficulties[0];
            Assert.That(reloadedDiff.Keymode, Is.EqualTo(KeymodeKey.Vsrg(8, 1UL)));
            Assert.That(reloadedDiff.MineCount, Is.EqualTo(5));
        }

        [Test]
        public void PureTypingOrtmMaintainsV10BytesOmitsKeys10To14AndPreservesExactHash()
        {
            var map = CreateWorkedTypingMap();
            byte[] cbor = OrtmPackage.EncodeMapCbor(map);

            Assert.That(map.Charts[0].ChartHash, Is.EqualTo(ExpectedWorkedExampleHash));
            Assert.That(ChartIdentity.ComputeFromModel(map.TimingPoints, map.Charts[0].Play), Is.EqualTo(ExpectedWorkedExampleHash));

            var rootMap = ReadUIntMap(cbor);
            Assert.That(ReadVersionPair(rootMap[0]), Is.EqualTo((1, 0)));

            var chartMap = ReadFirstElementMap(rootMap[18]);
            var playMap = ReadUIntMap(chartMap[4]);
            for (ulong k = 10; k <= 14; k++)
                Assert.That(playMap.ContainsKey(k), Is.False, $"Pure Typing play map must omit key {k}.");

            string path = WriteOrtmPackage("typing-v1.ortm", map);
            var read = OrtmPackage.Read(path);
            Assert.That((read.Map.FormatMajorVersion, read.Map.FormatMinorVersion), Is.EqualTo((1, 0)));
            Assert.That(read.Map.Charts[0].ChartHash, Is.EqualTo(ExpectedWorkedExampleHash));

            byte[] reencoded = OrtmPackage.EncodeMapCbor(read.Map);
            Assert.That(reencoded, Is.EqualTo(cbor));
        }

        [Test]
        public void VsrgOrtmV20RoundTrips4K7K8KScratchMinesSvAndPerChartTiming()
        {
            var map = new OrtmMap
            {
                Title = "Keymode Suite",
                Artist = "Synth Artist",
                Mapper = "Chart Author",
                Audio = "audio.ogg",
                TimingPoints = new List<OrtmTimingPoint>
                {
                    new() { TimeTicks = 0L, Bpm = 140.0 }
                },
                Charts = new List<OrtmChart>
                {
                    new()
                    {
                        Name = "4K Standard",
                        OverallDifficulty = 6.5,
                        Mode = GameMode.Vsrg,
                        KeyCount = 4,
                        Notes = new List<OrtmNote>
                        {
                            new(5_000_000L, 0, OrtmNoteKind.Tap),
                            new(7_500_000L, 1, OrtmNoteKind.Hold, 3_000_000L),
                            new(10_000_000L, 2, OrtmNoteKind.Mine),
                            new(12_500_000L, 3, OrtmNoteKind.Tap)
                        },
                        ScrollVelocities = new List<OrtmScrollVelocity>
                        {
                            new(0L, 1.0),
                            new(6_000_000L, 0.0),
                            new(8_000_000L, -0.5),
                            new(10_000_000L, 1.75)
                        }
                    },
                    new()
                    {
                        Name = "7K Technical",
                        OverallDifficulty = 8.0,
                        Mode = GameMode.Vsrg,
                        KeyCount = 7,
                        Notes = new List<OrtmNote>
                        {
                            new(1_000_000L, 0, OrtmNoteKind.Tap),
                            new(2_000_000L, 6, OrtmNoteKind.Tap)
                        }
                    },
                    new()
                    {
                        Name = "7K+1 Scratch",
                        OverallDifficulty = 7.0,
                        Mode = GameMode.Vsrg,
                        KeyCount = 8,
                        ScratchMask = 1UL << 0,
                        Notes = new List<OrtmNote>
                        {
                            new(3_000_000L, 0, OrtmNoteKind.Tap),
                            new(3_000_000L, 7, OrtmNoteKind.Hold, 2_000_000L),
                            new(6_000_000L, 4, OrtmNoteKind.Mine)
                        },
                        TimingPoints = new List<OrtmTimingPoint>
                        {
                            new() { TimeTicks = 0L, Bpm = 175.0, MeterNumerator = 3, MeterDenominator = 4 },
                            new() { TimeTicks = 5_000_000L, Bpm = 190.0 }
                        }
                    }
                }
            };

            string path = WriteOrtmPackage("vsrg-v2.ortm", map);
            var read = OrtmPackage.Read(path);

            Assert.That((read.Map.FormatMajorVersion, read.Map.FormatMinorVersion), Is.EqualTo((2, 0)));
            Assert.That(read.Map.Charts, Has.Count.EqualTo(3));

            var c4 = read.Map.Charts[0];
            Assert.That(c4.Keymode, Is.EqualTo(KeymodeKey.Vsrg(4)));
            Assert.That(c4.Notes.Select(n => (n.Key, n.Kind)).ToArray(), Is.EqualTo(new[]
            {
                ((byte)0, OrtmNoteKind.Tap),
                ((byte)1, OrtmNoteKind.Hold),
                ((byte)2, OrtmNoteKind.Mine),
                ((byte)3, OrtmNoteKind.Tap)
            }));
            Assert.That(c4.ScrollVelocities, Is.EqualTo(new[]
            {
                new OrtmScrollVelocity(0L, 1.0),
                new OrtmScrollVelocity(6_000_000L, 0.0),
                new OrtmScrollVelocity(8_000_000L, -0.5),
                new OrtmScrollVelocity(10_000_000L, 1.75)
            }));
            Assert.That(c4.TimingPoints, Is.Null);

            var c7 = read.Map.Charts[1];
            Assert.That(c7.Keymode, Is.EqualTo(KeymodeKey.Vsrg(7)));

            var c8 = read.Map.Charts[2];
            Assert.That(c8.Keymode, Is.EqualTo(KeymodeKey.Vsrg(8, 1UL)));
            Assert.That(c8.Keymode.Label, Is.EqualTo("7K+1"));
            Assert.That(c8.TimingPoints, Is.Not.Null);
            Assert.That(c8.TimingPoints!.Select(tp => (tp.TimeTicks, tp.Bpm, tp.MeterNumerator, tp.MeterDenominator)).ToArray(),
                Is.EqualTo(new[] { (0L, 175.0, 3, 4), (5_000_000L, 190.0, 4, 4) }));

            // ChartIdentity.ComputeFromModel matches OrtmPackage.Read hashes byte-for-byte.
            for (int i = 0; i < read.Map.Charts.Count; i++)
            {
                string fromModel = ChartIdentity.ComputeFromModel(map.TimingPoints, map.Charts[i].Play);
                Assert.That(fromModel, Is.EqualTo(read.Map.Charts[i].ChartHash));
            }

            // Changing SV, scratch mask, or per-chart timing changes ChartIdentity.
            var mutatedPlay = new OrtmPlay
            {
                OverallDifficulty = c8.OverallDifficulty,
                Mode = c8.Mode,
                KeyCount = c8.KeyCount,
                ScratchMask = 1UL << 7,
                Notes = new List<OrtmNote>(c8.Notes),
                TimingPoints = new List<OrtmTimingPoint>(c8.TimingPoints!)
            };
            Assert.That(ChartIdentity.ComputeFromModel(map.TimingPoints, mutatedPlay), Is.Not.EqualTo(c8.ChartHash));

            // BuildBeatmapDifficulty populates Column and leaves Key empty for VSRG.
            var setLoaded = OrtmPackage.ToBeatmapSet(read, path, loadNotes: true);
            var diff4 = setLoaded.Difficulties[0];
            Assert.That(diff4.Keymode, Is.EqualTo(KeymodeKey.Vsrg(4)));
            Assert.That(diff4.MineCount, Is.EqualTo(1));
            Assert.That(diff4.TapCount, Is.EqualTo(2));
            Assert.That(diff4.HoldCount, Is.EqualTo(1));
            Assert.That(diff4.Notes.All(n => n.Key == ""), Is.True);
            Assert.That(diff4.Notes.Select(n => n.Column).ToArray(), Is.EqualTo(new byte[] { 0, 1, 2, 3 }));
            Assert.That(diff4.ScrollVelocities, Has.Count.EqualTo(4));

            var diff8 = setLoaded.Difficulties[2];
            Assert.That(diff8.ChartTimingPoints, Is.Not.Null);
            Assert.That(diff8.TimingPoints.Select(tp => tp.Bpm).ToArray(), Is.EqualTo(new[] { 175.0, 190.0 }));

            var setSummary = OrtmPackage.ToBeatmapSet(read, path, loadNotes: false);
            Assert.That(setSummary.Difficulties[2].Keymode, Is.EqualTo(KeymodeKey.Vsrg(8, 1UL)));
            Assert.That(setSummary.Difficulties[2].MineCount, Is.EqualTo(1));
            Assert.That(setSummary.Difficulties[2].Notes, Is.Empty);
        }

        [Test]
        public void OrtmRejectsOutOfRangeVsrgKeyAndUnsupportedMajorVersion()
        {
            var badKeyMap = new OrtmMap
            {
                Title = "Bad Key",
                Artist = "Artist",
                Mapper = "Mapper",
                Audio = "audio.ogg",
                TimingPoints = new List<OrtmTimingPoint> { new() { TimeTicks = 0L, Bpm = 120.0 } },
                Charts = new List<OrtmChart>
                {
                    new()
                    {
                        Name = "4K OOB",
                        Mode = GameMode.Vsrg,
                        KeyCount = 4,
                        Notes = new List<OrtmNote> { new(1_000_000L, 4, OrtmNoteKind.Tap) }
                    }
                }
            };
            Assert.That(() => OrtmPackage.EncodeMapCbor(badKeyMap),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_ORTM_CHART_INVALID"));

            // Reader rejects raw v2 CBOR with note key >= keyCount (even though < 41).
            byte[] rawBadKeyCbor = EncodeRawV2OrtmMap(major: 2, keyCount: 4, noteKey: 4);
            string badKeyPath = WriteRawPackage("ortm-oob-key.ortm", (OrtmPackage.MapEntryName, rawBadKeyCbor), ("audio.ogg", new byte[] { 1 }));
            Assert.That(() => OrtmPackage.Read(badKeyPath),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_ORTM_CHART_INVALID"));

            // Reader rejects major version > 2.
            var futureMap = CreateWorkedTypingMap();
            futureMap.FormatMajorVersion = 3;
            futureMap.FormatMinorVersion = 0;
            string futurePath = WriteRawPackage("ortm-v3.ortm", (OrtmPackage.MapEntryName, OrtmPackage.EncodeMapCbor(futureMap)), ("audio.ogg", new byte[] { 1 }));
            Assert.That(() => OrtmPackage.Read(futurePath),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_ORTM_VERSION_UNSUPPORTED").And.Message.Contain("[3, 0]"));
        }

        [Test]
        public void OrtrTypingV10InvarianceAndVsrgV20Ruleset2And3RoundTrip()
        {
            byte[] chartHash = Convert.FromHexString(ExpectedWorkedExampleHash);

            // Pure Typing ruleset 0 writes [1, 0] and omits keys 23..24.
            var typingReplay = new OrtrReplay
            {
                ChartHash = chartHash,
                Ruleset = OrtrReplay.RulesetOpenRt,
                WindowsTicks = new long[] { 195_000, 495_000, 825_000, 1_125_000, 1_365_000, 1_735_000 },
                Events = new List<OrtrEvent>
                {
                    new(1_000_000L, 12, OrtrEventKind.Press),
                    new(1_500_000L, 12, OrtrEventKind.Release)
                }
            };
            byte[] typingCbor = OrtrPackage.EncodeReplayCbor(typingReplay);
            var typingTop = ReadUIntMap(typingCbor);
            Assert.That(ReadVersionPair(typingTop[0]), Is.EqualTo((1, 0)));
            Assert.That(typingTop.ContainsKey(23), Is.False);
            Assert.That(typingTop.ContainsKey(24), Is.False);

            // VSRG ruleset 2 (4K, no scratch) and ruleset 3 (7K+1 with scratchMask).
            foreach (ulong ruleset in new[] { OrtrReplay.RulesetVsrgContinuous, OrtrReplay.RulesetVsrgTimedOd })
            {
                bool withScratch = ruleset == OrtrReplay.RulesetVsrgTimedOd;
                var vsrgReplay = new OrtrReplay
                {
                    ChartHash = chartHash,
                    Ruleset = ruleset,
                    KeyCount = withScratch ? 8 : 4,
                    ScratchMask = withScratch ? 1UL << 0 : null,
                    WindowsTicks = new long[] { 180_000, 450_000, 760_000, 1_060_000, 1_270_000, 1_640_000 },
                    Events = new List<OrtrEvent>
                    {
                        new(1_000_000L, 0, OrtrEventKind.Press),
                        new(1_500_000L, 0, OrtrEventKind.Release),
                        new(2_000_000L, withScratch ? (byte)7 : (byte)3, OrtrEventKind.Press),
                        new(2_500_000L, withScratch ? (byte)7 : (byte)3, OrtrEventKind.Release)
                    }
                };

                string replayPath = Path.Combine(root, $"vsrg-r{ruleset}.ortr");
                OrtrPackage.Write(replayPath, vsrgReplay);

                var read = OrtrPackage.Read(replayPath);
                Assert.That((read.Replay.MajorVersion, read.Replay.MinorVersion), Is.EqualTo((2, 0)));
                Assert.That(read.Replay.Ruleset, Is.EqualTo(ruleset));
                Assert.That(read.Replay.KeyCount, Is.EqualTo(withScratch ? 8 : 4));
                Assert.That(read.Replay.ScratchMask, Is.EqualTo(withScratch ? 1UL : (ulong?)null));
                Assert.That(read.Replay.Events, Has.Count.EqualTo(4));

                byte[] reencoded = OrtrPackage.EncodeReplayCbor(read.Replay);
                var top = ReadUIntMap(reencoded);
                Assert.That(ReadVersionPair(top[0]), Is.EqualTo((2, 0)));
                Assert.That(top.ContainsKey(23), Is.True);
                Assert.That(top.ContainsKey(24), Is.EqualTo(withScratch));
            }
        }

        [Test]
        public void OrtrRejectsOutOfRangeVsrgKeyAndUnsupportedMajorVersion()
        {
            byte[] chartHash = Convert.FromHexString(ExpectedWorkedExampleHash);

            var badWrite = new OrtrReplay
            {
                ChartHash = chartHash,
                Ruleset = OrtrReplay.RulesetVsrgContinuous,
                KeyCount = 4,
                Events = new List<OrtrEvent> { new(1_000_000L, 4, OrtrEventKind.Press) }
            };
            Assert.That(() => OrtrPackage.EncodeReplayCbor(badWrite),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_ORTR_EVENTS_INVALID"));

            // Reader rejects raw v2 CBOR with event key >= keyCount (even though < 41).
            byte[] rawBadEvent = EncodeRawV2OrtrReplay(major: 2, chartHash: chartHash, ruleset: 2, keyCount: 4, eventKey: 4);
            string badEventPath = WriteOrtrRaw("ortr-oob-key.ortr", rawBadEvent);
            Assert.That(() => OrtrPackage.Read(badEventPath),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_ORTR_EVENTS_INVALID"));

            // Reader rejects major version > 2.
            byte[] v3Cbor = EncodeRawV2OrtrReplay(major: 3, chartHash: chartHash, ruleset: 2, keyCount: 4, eventKey: 0);
            string v3Path = WriteOrtrRaw("ortr-v3.ortr", v3Cbor);
            Assert.That(() => OrtrPackage.Read(v3Path),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_ORTR_VERSION_UNSUPPORTED").And.Message.Contain("[3, 0]"));
        }

        [Test]
        public void OrtsTypingV10InvarianceAndVsrgV11RoundTrip()
        {
            // Pure Typing skin (Vsrg == null) writes [1, 0] and omits "vsrg".
            var typingSkin = new OrtsSkin { Name = "Pure Typing", Author = "Author" };
            byte[] typingJson = OrtsPackage.EncodeSkinJson(typingSkin);
            using (var doc = JsonDocument.Parse(typingJson))
            {
                Assert.That(doc.RootElement.GetProperty("version")[0].GetInt32(), Is.EqualTo(1));
                Assert.That(doc.RootElement.GetProperty("version")[1].GetInt32(), Is.EqualTo(0));
                Assert.That(doc.RootElement.TryGetProperty("vsrg", out _), Is.False);
            }

            string typingPath = Path.Combine(root, "typing-v10.orts");
            OrtsPackage.Write(typingSkin, typingPath);
            var readTyping = OrtsPackage.Read(typingPath);
            Assert.That((readTyping.Skin.FormatMajorVersion, readTyping.Skin.FormatMinorVersion), Is.EqualTo((1, 0)));
            Assert.That(readTyping.Skin.Vsrg, Is.Null);
            Assert.That(OrtsPackage.EncodeSkinJson(readTyping.Skin), Is.EqualTo(typingJson));

            // VSRG skin (Vsrg != null) writes [1, 1] and round-trips all fields including image assets.
            byte[] validPng = TestImages.Png(new RgbaImage(2, 2, new RgbaPixel(0xFF, 0x6A, 0x3D, 0xFF)));
            var vsrgSkin = new OrtsSkin
            {
                Name = "Keymode Skin",
                Author = "Skin Maker",
                Vsrg = new OrtsVsrgSkin
                {
                    ScrollDirection = "up",
                    ReceptorPosition = 0.2,
                    ColumnWidth = 88.0,
                    ColumnSpacing = 6.0,
                    NoteHeight = 24.0,
                    NoteShape = "circle",
                    ReceptorColor = "#FFFFFFAA",
                    ReceptorPressedColor = "#38BDF8",
                    LaneBackground = "#101218F0",
                    LaneDividerColor = "#FFFFFF22",
                    LaneDividerWidth = 2.0,
                    MineColor = "#EF4444",
                    ScratchColor = "#F59E0B",
                    HoldBodyColor = "#38BDF8AA",
                    HoldTailColor = "#38BDF8",
                    ColumnColors = new Dictionary<string, List<string>>(StringComparer.Ordinal)
                    {
                        ["4K"] = new() { "#E2E8F0", "#38BDF8", "#38BDF8", "#E2E8F0" },
                        ["7K+1"] = new() { "#F59E0B", "#FFFFFF", "#38BDF8", "#FFFFFF", "#F43F5E", "#FFFFFF", "#38BDF8", "#FFFFFF" }
                    },
                    NoteImage = OrtsAssetRef<OrtsImage>.Present(new OrtsImage("images/note.png", 1.25)),
                    MineImage = OrtsAssetRef<OrtsImage>.Null
                },
                ExtraEntries = new Dictionary<string, byte[]>(StringComparer.Ordinal)
                {
                    ["images/note.png"] = validPng
                }
            };

            string vsrgPath = Path.Combine(root, "vsrg-v11.orts");
            OrtsPackage.Write(vsrgSkin, vsrgPath);

            var readVsrg = OrtsPackage.Read(vsrgPath);
            Assert.That(readVsrg.Warnings, Is.Empty);
            Assert.That((readVsrg.Skin.FormatMajorVersion, readVsrg.Skin.FormatMinorVersion), Is.EqualTo((1, 1)));
            Assert.That(readVsrg.Skin.Vsrg, Is.Not.Null);
            var v = readVsrg.Skin.Vsrg!;
            Assert.That(v.ScrollDirection, Is.EqualTo("up"));
            Assert.That(v.ReceptorPosition, Is.EqualTo(0.2));
            Assert.That(v.ColumnWidth, Is.EqualTo(88.0));
            Assert.That(v.NoteShape, Is.EqualTo("circle"));
            Assert.That(v.HoldBodyColor, Is.EqualTo("#38BDF8AA"));
            Assert.That(v.HoldTailColor, Is.EqualTo("#38BDF8"));
            Assert.That(v.ColumnColors["4K"], Is.EqualTo(new[] { "#E2E8F0", "#38BDF8", "#38BDF8", "#E2E8F0" }));
            Assert.That(v.ColumnColors["7K+1"], Has.Count.EqualTo(8));
            Assert.That(v.NoteImage.IsPresent, Is.True);
            Assert.That(v.NoteImage.Value, Is.EqualTo(new OrtsImage("images/note.png", 1.25)));
            Assert.That(v.MineImage.IsNull, Is.True);

            // Major version > 1 rejected.
            string v2SkinPath = WriteRawPackage("orts-v2.orts", (OrtsPackage.SkinEntryName, Encoding.UTF8.GetBytes("""{"version":[2,0]}""")));
            Assert.That(() => OrtsPackage.Read(v2SkinPath),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_ORTS_VERSION_UNSUPPORTED").And.Message.Contain("[2, 0]"));
        }

        private static OrtmMap CreateWorkedTypingMap() => new()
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

        private string WriteOrtmPackage(string fileName, OrtmMap map)
        {
            string path = Path.Combine(root, fileName);
            using var pkg = PackageArchive.Create();
            pkg.SetEntry(map.Audio, Encoding.UTF8.GetBytes("synthetic-audio"), CompressionLevel.NoCompression);
            foreach (string bg in map.Backgrounds)
                pkg.SetEntry(bg, Encoding.UTF8.GetBytes("synthetic-bg"), CompressionLevel.NoCompression);
            OrtmPackage.Write(path, map, pkg);
            return path;
        }

        private string WriteRawPackage(string fileName, params (string Name, byte[] Data)[] entries)
        {
            string path = Path.Combine(root, fileName);
            using var pkg = PackageArchive.Create();
            foreach (var (name, data) in entries)
                pkg.SetEntry(name, data, CompressionLevel.NoCompression);
            pkg.Save(path);
            return path;
        }

        private string WriteOrtrRaw(string fileName, byte[] replayCbor) =>
            WriteRawPackage(
                fileName,
                (OrtrPackage.ReplayEntryName, replayCbor),
                (OrtrPackage.HashEntryName, Encoding.ASCII.GetBytes(OrtrPackage.ComputeReplaySha256(replayCbor))));

        private static byte[] EncodeRawV2OrtmMap(ulong major, ulong keyCount, byte noteKey)
        {
            return DeterministicCbor.Encode(w =>
            {
                w.WriteStartMap(7);
                w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(major); w.WriteUInt64(0); w.WriteEndArray();
                w.WriteUInt64(1); w.WriteTextString("T");
                w.WriteUInt64(3); w.WriteTextString("A");
                w.WriteUInt64(5); w.WriteTextString("M");
                w.WriteUInt64(12); w.WriteTextString("audio.ogg");
                w.WriteUInt64(17); w.WriteStartArray(1); w.WriteStartMap(2); w.WriteUInt64(1); w.WriteInt64(0); w.WriteUInt64(2); DeterministicCbor.WriteFiniteDouble(w, 120.0); w.WriteEndMap(); w.WriteEndArray();
                w.WriteUInt64(18); w.WriteStartArray(1);
                w.WriteStartMap(2);
                w.WriteUInt64(1); w.WriteTextString("Chart");
                w.WriteUInt64(4); w.WriteStartMap(5);
                w.WriteUInt64(1); DeterministicCbor.WriteFiniteDouble(w, 5.0);
                w.WriteUInt64(2); w.WriteStartArray(1); w.WriteInt64(1_000_000L); w.WriteEndArray();
                w.WriteUInt64(3); w.WriteByteString(new[] { noteKey });
                w.WriteUInt64(10); w.WriteUInt64(1);
                w.WriteUInt64(11); w.WriteUInt64(keyCount);
                w.WriteEndMap();
                w.WriteEndMap();
                w.WriteEndArray();
                w.WriteEndMap();
            });
        }

        private static byte[] EncodeRawV2OrtrReplay(ulong major, byte[] chartHash, ulong ruleset, ulong keyCount, ulong eventKey)
        {
            return DeterministicCbor.Encode(w =>
            {
                w.WriteStartMap(13);
                w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(major); w.WriteUInt64(0); w.WriteEndArray();
                w.WriteUInt64(1); w.WriteUInt64(0);
                w.WriteUInt64(2); w.WriteByteString(chartHash);
                w.WriteUInt64(8); w.WriteTextString("0.2.0");
                w.WriteUInt64(9); w.WriteUInt64(ruleset);
                w.WriteUInt64(10); w.WriteUInt64(1);
                w.WriteUInt64(11); w.WriteStartArray(0); w.WriteEndArray();
                w.WriteUInt64(12); w.WriteUInt64(1000);
                w.WriteUInt64(13); w.WriteInt64(0);
                w.WriteUInt64(14); w.WriteInt64(0);
                w.WriteUInt64(15); w.WriteInt64(0);
                w.WriteUInt64(17); w.WriteStartMap(3);
                w.WriteUInt64(0); w.WriteStartArray(1); w.WriteInt64(1_000_000L); w.WriteEndArray();
                w.WriteUInt64(1); w.WriteStartArray(1); w.WriteUInt64(eventKey); w.WriteEndArray();
                w.WriteUInt64(2); w.WriteStartArray(1); w.WriteUInt64(0); w.WriteEndArray();
                w.WriteEndMap();
                w.WriteUInt64(23); w.WriteUInt64(keyCount);
                w.WriteEndMap();
            });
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

        private static Dictionary<ulong, ReadOnlyMemory<byte>> ReadFirstElementMap(ReadOnlyMemory<byte> arrayCbor)
        {
            var reader = DeterministicCbor.CreateReader(arrayCbor, requireCanonical: false);
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader);
            Assert.That(count, Is.GreaterThan(0));
            var first = reader.ReadEncodedValue();
            return ReadUIntMap(first);
        }

        private static (int Major, int Minor) ReadVersionPair(ReadOnlyMemory<byte> cbor)
        {
            var reader = DeterministicCbor.CreateReader(cbor, requireCanonical: false);
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader);
            Assert.That(count, Is.EqualTo(2));
            int major = (int)reader.ReadUInt64();
            int minor = (int)reader.ReadUInt64();
            reader.ReadEndArray();
            return (major, minor);
        }
    }
}
