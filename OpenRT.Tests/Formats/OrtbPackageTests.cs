using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.IO;
using System.IO.Compression;
using System.Text;
using NUnit.Framework;
using OpenRT.Formats;

namespace OpenRT.Tests.Formats
{
    [TestFixture]
    public class OrtbPackageTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-ortb-pkg-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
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

        private static OrtbStoryboard CreateWorkedExpectedTimeline() => new()
        {
            Assets = new List<OrtbAsset>
            {
                new() { Kind = OrtbAssetKind.Font, Path = "fonts/Display.ttf" }
            },
            Tracks = new List<OrtbTrack>
            {
                new()
                {
                    Target = new OrtbTargetRef(OrtbTargetKind.Typing, 0),
                    Channel = OrtbChannel.ColorTyped,
                    Keyframes = new List<OrtbKeyframe> { new(0, 0, 0x7FDBCAFF) }
                },
                new()
                {
                    Target = new OrtbTargetRef(OrtbTargetKind.Typing, 0),
                    Channel = OrtbChannel.Alpha,
                    Keyframes = new List<OrtbKeyframe>
                    {
                        new(60_000_000, 3_000_000, 1000, OrtbEase.Linear),
                        new(0, 0, 0, OrtbEase.Linear)
                    }
                },
                new()
                {
                    Target = new OrtbTargetRef(OrtbTargetKind.Playfield),
                    Channel = OrtbChannel.Rotation,
                    Keyframes = new List<OrtbKeyframe>
                    {
                        new(5_000_000, 5_000_000, 4000, OrtbEase.CubicOut),
                        new(25_000_000, 5_000_000, 0, OrtbEase.CubicInOut)
                    }
                }
            },
            Reactions = new List<OrtbReaction>
            {
                new()
                {
                    Trigger = OrtbTrigger.Note,
                    Keys = new List<byte> { 12 },
                    Effects = new List<OrtbEffect>
                    {
                        new()
                        {
                            Target = new OrtbTargetRef(OrtbTargetKind.Key, 12),
                            Channel = OrtbChannel.Scale,
                            Amount = 150,
                            ReleaseTicks = 1_500_000,
                            Ease = OrtbEase.CubicOut
                        }
                    }
                }
            },
            TypingStyles = new List<OrtbTypingStyle>
            {
                new() { Section = 0, FontAssetIndex = 0, FontSize = 56, Bold = true, Align = OrtbTextAlign.Center }
            }
        };

        [Test]
        public void WorkedExampleEncodesAndDecodesCanonicalCborWithExactLayout()
        {
            var expectedTimeline = CreateWorkedExpectedTimeline();
            byte[] encoded = OrtbPackage.EncodeStoryboardCbor(expectedTimeline, omitScripts: true);

            // Build the spec's exact CBOR diagnostic structure from docs/formats/ortb.md:629-641.
            byte[] specBytes = DeterministicCbor.Encode(w =>
            {
                w.WriteStartMap(5);
                w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(1); w.WriteUInt64(0); w.WriteEndArray();
                w.WriteUInt64(5); w.WriteStartArray(1);
                w.WriteStartMap(2); w.WriteUInt64(0); w.WriteUInt64(1); w.WriteUInt64(1); w.WriteTextString("fonts/Display.ttf"); w.WriteEndMap();
                w.WriteEndArray();
                w.WriteUInt64(8); w.WriteStartArray(3);
                w.WriteStartMap(3);
                w.WriteUInt64(0); w.WriteStartArray(1); w.WriteUInt64(0); w.WriteEndArray();
                w.WriteUInt64(1); w.WriteUInt64(2);
                w.WriteUInt64(3); w.WriteStartArray(2);
                w.WriteStartArray(4); w.WriteInt64(5_000_000); w.WriteUInt64(5_000_000); w.WriteInt64(4000); w.WriteUInt64(2); w.WriteEndArray();
                w.WriteStartArray(4); w.WriteUInt64(20_000_000); w.WriteUInt64(5_000_000); w.WriteInt64(0); w.WriteUInt64(3); w.WriteEndArray();
                w.WriteEndArray();
                w.WriteEndMap();
                w.WriteStartMap(3);
                w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(7); w.WriteUInt64(0); w.WriteEndArray();
                w.WriteUInt64(1); w.WriteUInt64(6);
                w.WriteUInt64(3); w.WriteStartArray(2);
                w.WriteStartArray(3); w.WriteInt64(0); w.WriteUInt64(0); w.WriteInt64(0); w.WriteEndArray();
                w.WriteStartArray(3); w.WriteUInt64(60_000_000); w.WriteUInt64(3_000_000); w.WriteInt64(1000); w.WriteEndArray();
                w.WriteEndArray();
                w.WriteEndMap();
                w.WriteStartMap(3);
                w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(7); w.WriteUInt64(0); w.WriteEndArray();
                w.WriteUInt64(1); w.WriteUInt64(18);
                w.WriteUInt64(3); w.WriteStartArray(1);
                w.WriteStartArray(3); w.WriteInt64(0); w.WriteUInt64(0); w.WriteUInt64(2145110783); w.WriteEndArray();
                w.WriteEndArray();
                w.WriteEndMap();
                w.WriteEndArray();
                w.WriteUInt64(9); w.WriteStartArray(1);
                w.WriteStartMap(3);
                w.WriteUInt64(0); w.WriteUInt64(0);
                w.WriteUInt64(1); w.WriteStartArray(1); w.WriteUInt64(12); w.WriteEndArray();
                w.WriteUInt64(4); w.WriteStartArray(1);
                w.WriteStartMap(5);
                w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(4); w.WriteUInt64(12); w.WriteEndArray();
                w.WriteUInt64(1); w.WriteUInt64(3);
                w.WriteUInt64(2); w.WriteInt64(150);
                w.WriteUInt64(5); w.WriteUInt64(1_500_000);
                w.WriteUInt64(6); w.WriteUInt64(2);
                w.WriteEndMap();
                w.WriteEndArray();
                w.WriteEndMap();
                w.WriteEndArray();
                w.WriteUInt64(10); w.WriteStartArray(1);
                w.WriteStartMap(5);
                w.WriteUInt64(0); w.WriteUInt64(0);
                w.WriteUInt64(1); w.WriteUInt64(0);
                w.WriteUInt64(2); w.WriteUInt64(56);
                w.WriteUInt64(3); w.WriteBoolean(true);
                w.WriteUInt64(4); w.WriteUInt64(1);
                w.WriteEndMap();
                w.WriteEndArray();
                w.WriteEndMap();
            });

            Assert.That(encoded, Is.EqualTo(specBytes));
            var decoded = OrtbPackage.ReadCbor(encoded);
            Assert.That(decoded.Succeeded, Is.True);
            Assert.That(decoded.Storyboard!.Tracks, Has.Count.EqualTo(3));
            Assert.That(decoded.Storyboard.Tracks[0].Target, Is.EqualTo(new OrtbTargetRef(OrtbTargetKind.Playfield)));
            Assert.That(decoded.Storyboard.Tracks[1].Channel, Is.EqualTo(OrtbChannel.Alpha));
            Assert.That(decoded.Storyboard.Tracks[2].Channel, Is.EqualTo(OrtbChannel.ColorTyped));
        }

        [Test]
        public void RoundTripAcrossOrtbOrtmAndUnpackedDirectoryPreservesAllFields()
        {
            byte[] chartHash = new byte[32];
            for (int i = 0; i < 32; i++) chartHash[i] = (byte)(i + 1);

            var sb = new OrtbStoryboard
            {
                Name = "Full Feature Storyboard",
                Charts = new List<byte[]> { chartHash },
                Seed = 123456789UL,
                Assets = new List<OrtbAsset>
                {
                    new() { Kind = OrtbAssetKind.Image, Path = "images/star.png" },
                    new() { Kind = OrtbAssetKind.Font, Path = "fonts/Main.ttf" }
                },
                Objects = new List<OrtbObject>
                {
                    new() { Kind = OrtbObjectKind.Sprite, Layer = OrtbLayer.Background, Z = -5, Anchor = OrtbAnchor.TopLeft, Origin = OrtbAnchor.BottomRight, StartTicks = -1_000_000, EndTicks = 50_000_000, AssetIndex = 0 },
                    new() { Kind = OrtbObjectKind.Text, StartTicks = 0, EndTicks = 20_000_000, AssetIndex = 1, Text = "Hello", FontSize = 48, Bold = true, Align = OrtbTextAlign.Right },
                    new() { Kind = OrtbObjectKind.Shape, StartTicks = 0, EndTicks = 10_000_000, Width = 1920, Height = 1080, Shape = OrtbShapeKind.Circle }
                },
                Tracks = new List<OrtbTrack>
                {
                    new()
                    {
                        Target = new OrtbTargetRef(OrtbTargetKind.Object, 2),
                        Channel = OrtbChannel.Color,
                        Mode = OrtbTrackMode.Set,
                        Keyframes = new List<OrtbKeyframe>
                        {
                            new(-500_000, 0, 0xFFFFFFFF, OrtbEase.Linear),
                            new(5_000_000, 0, null, OrtbEase.Linear)
                        }
                    },
                    new()
                    {
                        Target = new OrtbTargetRef(OrtbTargetKind.Playfield),
                        Channel = OrtbChannel.X,
                        Mode = OrtbTrackMode.Add,
                        Keyframes = new List<OrtbKeyframe> { new(1_000_000, 500_000, 25_000, OrtbEase.SineOut) }
                    }
                },
                Reactions = new List<OrtbReaction>
                {
                    new()
                    {
                        Trigger = OrtbTrigger.Hit,
                        Keys = new List<byte> { 0, 40 },
                        NoteTypes = new List<OrtmNoteKind> { OrtmNoteKind.Tap, OrtmNoteKind.Hold },
                        Judgments = new List<byte> { 0, 1 },
                        FromTicks = 0,
                        UntilTicks = 100_000_000,
                        Effects = new List<OrtbEffect>
                        {
                            new() { Target = new OrtbTargetRef(OrtbTargetKind.Key, -1), Channel = OrtbChannel.Glow, Amount = 0xFF00FFFF, AttackTicks = 100_000, HoldTicks = 200_000, ReleaseTicks = 300_000, Ease = OrtbEase.QuadOut }
                        }
                    }
                },
                TypingStyles = new List<OrtbTypingStyle>
                {
                    new() { Section = null, Bold = false, Align = OrtbTextAlign.Left }
                }
            };

            // 1. Standalone .ortb archive
            string ortbPath = Path.Combine(root, "sample.ortb");
            using (var pkg = PackageArchive.Create())
            {
                pkg.SetEntry("images/star.png", Encoding.UTF8.GetBytes("synthetic-img"), CompressionLevel.NoCompression);
                pkg.SetEntry("fonts/Main.ttf", Encoding.UTF8.GetBytes("synthetic-font"), CompressionLevel.NoCompression);
                OrtbPackage.Write(ortbPath, sb, pkg);
            }
            var r1 = OrtbPackage.Read(ortbPath);
            Assert.That(r1.Succeeded, Is.True, r1.Error?.Message);
            Assert.That(r1.Storyboard!.Name, Is.EqualTo("Full Feature Storyboard"));
            Assert.That(r1.Storyboard.Seed, Is.EqualTo(123456789UL));
            Assert.That(r1.Storyboard.AppliesToChart(chartHash), Is.True);
            Assert.That(r1.Storyboard.AppliesToChart(new byte[32]), Is.False);
            Assert.That(r1.Storyboard.Objects, Has.Count.EqualTo(3));
            Assert.That(r1.Storyboard.Reactions[0].Effects[0].Target, Is.EqualTo(new OrtbTargetRef(OrtbTargetKind.Key, -1)));
            Assert.That(r1.Storyboard.TypingStyles[0].Bold, Is.False);

            // 2. Embedded inside .ortm under storyboard/
            string ortmPath = Path.Combine(root, "map.ortm");
            using (var ortm = PackageArchive.Create())
            {
                ortm.SetEntry(OrtbPackage.OrtmPrefix + "images/star.png", Encoding.UTF8.GetBytes("synthetic-img"), CompressionLevel.NoCompression);
                ortm.SetEntry(OrtbPackage.OrtmPrefix + "fonts/Main.ttf", Encoding.UTF8.GetBytes("synthetic-font"), CompressionLevel.NoCompression);
                OrtbPackage.WriteToOrtm(ortmPath, sb, ortm);
            }
            var r2 = OrtbPackage.ReadFromOrtm(ortmPath);
            Assert.That(r2.Succeeded, Is.True, r2.Error?.Message);
            Assert.That(r2.Storyboard!.Tracks, Has.Count.EqualTo(2));

            // 3. Unpacked folder on disk
            string dirPath = Path.Combine(root, "unpacked");
            Directory.CreateDirectory(Path.Combine(dirPath, "images"));
            Directory.CreateDirectory(Path.Combine(dirPath, "fonts"));
            File.WriteAllBytes(Path.Combine(dirPath, "images", "star.png"), Encoding.UTF8.GetBytes("synthetic-img"));
            File.WriteAllBytes(Path.Combine(dirPath, "fonts", "Main.ttf"), Encoding.UTF8.GetBytes("synthetic-font"));
            OrtbPackage.WriteToDirectory(dirPath, sb);
            var r3 = OrtbPackage.ReadFromDirectory(dirPath);
            Assert.That(r3.Succeeded, Is.True, r3.Error?.Message);
            Assert.That(r3.Storyboard!.Tracks[1].Keyframes[1].Value, Is.Null);
        }

        [Test]
        public void CanonicalEncodingOmitsDefaultKeysAndTrailingLinearEase()
        {
            var sb = new OrtbStoryboard
            {
                ApiVersion = 1,
                Seed = 0,
                Objects = new List<OrtbObject>
                {
                    new() { Kind = OrtbObjectKind.Shape, Layer = OrtbLayer.Foreground, Z = 0, Anchor = OrtbAnchor.Center, Origin = OrtbAnchor.Center, StartTicks = 0, EndTicks = 1000, Width = 100, Height = 100, Shape = OrtbShapeKind.Square }
                },
                Tracks = new List<OrtbTrack>
                {
                    new() { Target = new OrtbTargetRef(OrtbTargetKind.Key, 5), Channel = OrtbChannel.Alpha, Mode = OrtbTrackMode.Set, Keyframes = new List<OrtbKeyframe> { new(100, 50, 500, OrtbEase.Linear) } },
                    new() { Target = new OrtbTargetRef(OrtbTargetKind.Key, 5), Channel = OrtbChannel.Alpha, Mode = OrtbTrackMode.Set, Keyframes = new List<OrtbKeyframe> { new(200, 50, 1000, OrtbEase.CubicOut) } }
                }
            };
            byte[] encoded = OrtbPackage.EncodeStoryboardCbor(sb);
            var rootMap = ReadUIntMap(encoded);
            Assert.That(rootMap.Keys, Is.EquivalentTo(new ulong[] { 0, 7, 8 }));

            // Shape object omits layer (1), z (2), anchor (3), origin (4), shape (14).
            var objReader = DeterministicCbor.CreateReader(rootMap[7]);
            objReader.ReadStartArray();
            var objMap = ReadUIntMap(objReader.ReadEncodedValue());
            Assert.That(objMap.Keys, Is.EquivalentTo(new ulong[] { 0, 5, 6, 12, 13 }));

            // Both tracks merged into 1; mode (2) omitted; first keyframe has 3 items, second has 4.
            var trReader = DeterministicCbor.CreateReader(rootMap[8]);
            Assert.That(trReader.ReadStartArray(), Is.EqualTo(1));
            var trMap = ReadUIntMap(trReader.ReadEncodedValue());
            Assert.That(trMap.Keys, Is.EquivalentTo(new ulong[] { 0, 1, 3 }));
            var kfReader = DeterministicCbor.CreateReader(trMap[3]);
            Assert.That(kfReader.ReadStartArray(), Is.EqualTo(2));
            Assert.That(kfReader.ReadStartArray(), Is.EqualTo(3));
            kfReader.SkipValue(); kfReader.SkipValue(); kfReader.SkipValue(); kfReader.ReadEndArray();
            Assert.That(kfReader.ReadStartArray(), Is.EqualTo(4));
        }

        [Test]
        public void RejectsNewerMajorVersionNamingFoundAndSupported()
        {
            byte[] cbor = DeterministicCbor.Encode(w =>
            {
                w.WriteStartMap(1);
                w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(2); w.WriteUInt64(3); w.WriteEndArray();
                w.WriteEndMap();
            });
            var res = OrtbPackage.ReadCbor(cbor);
            Assert.That(res.Succeeded, Is.False);
            Assert.That(res.Storyboard, Is.Null);
            Assert.That(res.Error!.Code, Is.EqualTo("format.version"));
            Assert.That(res.Error.Message, Does.Contain("2").And.Contain("1"));
        }

        [Test]
        public void RejectsInvalidFilesAllOrNothing()
        {
            // Missing required key 0 (version)
            byte[] missingVersion = DeterministicCbor.Encode(w => { w.WriteStartMap(0); w.WriteEndMap(); });
            Assert.That(OrtbPackage.ReadCbor(missingVersion).Succeeded, Is.False);

            // Wrong type (float for seed)
            byte[] wrongType = DeterministicCbor.Encode(w =>
            {
                w.WriteStartMap(2);
                w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(1); w.WriteUInt64(0); w.WriteEndArray();
                w.WriteUInt64(4); w.WriteDouble(1.5);
                w.WriteEndMap();
            });
            Assert.That(OrtbPackage.ReadCbor(wrongType).Succeeded, Is.False);

            // Out-of-range key index 41
            byte[] badKey = EncodeSingleTrack(w => { w.WriteStartArray(2); w.WriteUInt64(4); w.WriteUInt64(41); w.WriteEndArray(); }, 0, 0,
                w => { w.WriteStartArray(1); w.WriteStartArray(3); w.WriteInt64(0); w.WriteUInt64(0); w.WriteInt64(0); w.WriteEndArray(); w.WriteEndArray(); });
            Assert.That(OrtbPackage.ReadCbor(badKey).Succeeded, Is.False);

            // Negative duration
            byte[] negDur = EncodeSingleTrack(w => { w.WriteStartArray(1); w.WriteUInt64(0); w.WriteEndArray(); }, 0, 0,
                w => { w.WriteStartArray(1); w.WriteStartArray(3); w.WriteInt64(0); w.WriteInt64(-10); w.WriteInt64(0); w.WriteEndArray(); w.WriteEndArray(); });
            Assert.That(OrtbPackage.ReadCbor(negDur).Succeeded, Is.False);

            // Negative delta after first keyframe
            byte[] negDelta = EncodeSingleTrack(w => { w.WriteStartArray(1); w.WriteUInt64(0); w.WriteEndArray(); }, 0, 0,
                w =>
                {
                    w.WriteStartArray(2);
                    w.WriteStartArray(3); w.WriteInt64(100); w.WriteUInt64(0); w.WriteInt64(0); w.WriteEndArray();
                    w.WriteStartArray(3); w.WriteInt64(-1); w.WriteUInt64(0); w.WriteInt64(0); w.WriteEndArray();
                    w.WriteEndArray();
                });
            Assert.That(OrtbPackage.ReadCbor(negDelta).Succeeded, Is.False);

            // Invalid target/channel pair (camera + scale)
            byte[] badPair = EncodeSingleTrack(w => { w.WriteStartArray(1); w.WriteUInt64(1); w.WriteEndArray(); }, 3, 0,
                w => { w.WriteStartArray(1); w.WriteStartArray(3); w.WriteInt64(0); w.WriteUInt64(0); w.WriteInt64(1000); w.WriteEndArray(); w.WriteEndArray(); });
            Assert.That(OrtbPackage.ReadCbor(badPair).Succeeded, Is.False);

            // Add mode on color channel (key + fill)
            byte[] addColor = EncodeSingleTrack(w => { w.WriteStartArray(2); w.WriteUInt64(4); w.WriteUInt64(0); w.WriteEndArray(); }, 14, 1,
                w => { w.WriteStartArray(1); w.WriteStartArray(3); w.WriteInt64(0); w.WriteUInt64(0); w.WriteUInt64(0xFFFFFFFF); w.WriteEndArray(); w.WriteEndArray(); });
            Assert.That(OrtbPackage.ReadCbor(addColor).Succeeded, Is.False);

            // Null color with duration > 0
            byte[] nullColorDur = EncodeSingleTrack(w => { w.WriteStartArray(2); w.WriteUInt64(4); w.WriteUInt64(0); w.WriteEndArray(); }, 14, 0,
                w => { w.WriteStartArray(1); w.WriteStartArray(3); w.WriteInt64(0); w.WriteUInt64(100); w.WriteNull(); w.WriteEndArray(); w.WriteEndArray(); });
            Assert.That(OrtbPackage.ReadCbor(nullColorDur).Succeeded, Is.False);
        }

        [Test]
        public void RejectsMissingAssetAndExceededLimits()
        {
            // Missing asset in package
            string ortbPath = Path.Combine(root, "missing-asset.ortb");
            var missingSb = new OrtbStoryboard
            {
                Assets = new List<OrtbAsset> { new() { Kind = OrtbAssetKind.Image, Path = "images/nope.png" } }
            };
            OrtbPackage.Write(ortbPath, missingSb);
            var missRes = OrtbPackage.Read(ortbPath);
            Assert.That(missRes.Succeeded, Is.False);
            Assert.That(missRes.Storyboard, Is.Null);
            Assert.That(missRes.Error!.Code, Is.EqualTo("asset.missing"));

            // Exceeded font limit (33 > 32)
            byte[] tooManyFonts = DeterministicCbor.Encode(w =>
            {
                w.WriteStartMap(2);
                w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(1); w.WriteUInt64(0); w.WriteEndArray();
                w.WriteUInt64(5); w.WriteStartArray(33);
                for (int i = 0; i < 33; i++)
                {
                    w.WriteStartMap(2); w.WriteUInt64(0); w.WriteUInt64(1); w.WriteUInt64(1); w.WriteTextString($"fonts/f{i}.ttf"); w.WriteEndMap();
                }
                w.WriteEndArray();
                w.WriteEndMap();
            });
            var fontRes = OrtbPackage.ReadCbor(tooManyFonts);
            Assert.That(fontRes.Succeeded, Is.False);
            Assert.That(fontRes.Error!.Code, Is.EqualTo("limit.timeline"));

            // Exceeded text length (> 1024 chars)
            byte[] longText = DeterministicCbor.Encode(w =>
            {
                w.WriteStartMap(2);
                w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(1); w.WriteUInt64(0); w.WriteEndArray();
                w.WriteUInt64(7); w.WriteStartArray(1);
                w.WriteStartMap(4);
                w.WriteUInt64(0); w.WriteUInt64(1);
                w.WriteUInt64(5); w.WriteInt64(0);
                w.WriteUInt64(6); w.WriteInt64(1000);
                w.WriteUInt64(8); w.WriteTextString(new string('a', 1025));
                w.WriteEndMap();
                w.WriteEndArray();
                w.WriteEndMap();
            });
            Assert.That(OrtbPackage.ReadCbor(longText).Error!.Code, Is.EqualTo("limit.timeline"));

            // Exceeded lowered track limit
            byte[] twoTracks = DeterministicCbor.Encode(w =>
            {
                w.WriteStartMap(2);
                w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(1); w.WriteUInt64(0); w.WriteEndArray();
                w.WriteUInt64(8); w.WriteStartArray(2);
                for (int i = 0; i < 2; i++)
                {
                    w.WriteStartMap(3);
                    w.WriteUInt64(0); w.WriteStartArray(1); w.WriteUInt64(0); w.WriteEndArray();
                    w.WriteUInt64(1); w.WriteUInt64((ulong)i);
                    w.WriteUInt64(3); w.WriteStartArray(0); w.WriteEndArray();
                    w.WriteEndMap();
                }
                w.WriteEndArray();
                w.WriteEndMap();
            });
            Assert.That(OrtbPackage.ReadCbor(twoTracks, limits: new OrtbLimits { MaxTracks = 1 }).Error!.Code, Is.EqualTo("limit.timeline"));
        }

        [Test]
        public void SkipsUnknownMinorKeysUnknownObjectsPreservingIndexReservedTargetsChannelsAndUnknownEases()
        {
            byte[] cbor = DeterministicCbor.Encode(w =>
            {
                w.WriteStartMap(6);
                w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(1); w.WriteUInt64(4); w.WriteEndArray();
                w.WriteUInt64(7); w.WriteStartArray(2);
                // Index 0: unknown future object kind 99
                w.WriteStartMap(2); w.WriteUInt64(0); w.WriteUInt64(99); w.WriteUInt64(50); w.WriteTextString("future"); w.WriteEndMap();
                // Index 1: valid shape object that keeps index 1
                w.WriteStartMap(5); w.WriteUInt64(0); w.WriteUInt64(2); w.WriteUInt64(5); w.WriteInt64(0); w.WriteUInt64(6); w.WriteInt64(1000); w.WriteUInt64(12); w.WriteUInt64(10); w.WriteUInt64(13); w.WriteUInt64(10); w.WriteEndMap();
                w.WriteEndArray();
                w.WriteUInt64(8); w.WriteStartArray(3);
                // Track 0: reserved target kind 9 (shader) -> skipped + warned
                w.WriteStartMap(3); w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(9); w.WriteUInt64(0); w.WriteEndArray(); w.WriteUInt64(1); w.WriteUInt64(0); w.WriteUInt64(3); w.WriteStartArray(0); w.WriteEndArray(); w.WriteEndMap();
                // Track 1: reserved channel 21 (blur) on background -> skipped + warned
                w.WriteStartMap(3); w.WriteUInt64(0); w.WriteStartArray(1); w.WriteUInt64(2); w.WriteEndArray(); w.WriteUInt64(1); w.WriteUInt64(21); w.WriteUInt64(3); w.WriteStartArray(0); w.WriteEndArray(); w.WriteEndMap();
                // Track 2: valid track targeting object index 1 with unknown ease 42 -> warned, treated as linear
                w.WriteStartMap(3);
                w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(8); w.WriteUInt64(1); w.WriteEndArray();
                w.WriteUInt64(1); w.WriteUInt64(6);
                w.WriteUInt64(3); w.WriteStartArray(1); w.WriteStartArray(4); w.WriteInt64(0); w.WriteUInt64(500); w.WriteInt64(500); w.WriteUInt64(42); w.WriteEndArray(); w.WriteEndArray();
                w.WriteEndMap();
                w.WriteEndArray();
                w.WriteUInt64(9); w.WriteStartArray(1);
                // Unknown minor-version trigger 20 -> skipped + warned
                w.WriteStartMap(2); w.WriteUInt64(0); w.WriteUInt64(20); w.WriteUInt64(4); w.WriteStartArray(0); w.WriteEndArray(); w.WriteEndMap();
                w.WriteEndArray();
                w.WriteUInt64(11); w.WriteStartArray(0); w.WriteEndArray();
                w.WriteUInt64(99); w.WriteTextString("unknown-minor-field");
                w.WriteEndMap();
            });

            var res = OrtbPackage.ReadCbor(cbor);
            Assert.That(res.Succeeded, Is.True, res.Error?.Message);
            Assert.That(res.Storyboard!.Objects, Has.Count.EqualTo(2));
            Assert.That(res.Storyboard.Objects[0].IsUnknown, Is.True);
            Assert.That(res.Storyboard.Objects[1].Kind, Is.EqualTo(OrtbObjectKind.Shape));
            Assert.That(res.Storyboard.Tracks, Has.Count.EqualTo(1));
            Assert.That(res.Storyboard.Tracks[0].Target, Is.EqualTo(new OrtbTargetRef(OrtbTargetKind.Object, 1)));
            Assert.That(res.Storyboard.Tracks[0].Keyframes[0].Ease, Is.EqualTo(OrtbEase.Linear));
            Assert.That(res.Storyboard.UnknownKeys.ContainsKey(99), Is.True);
            Assert.That(res.Warnings, Has.Some.Matches<OrtbDiagnostic>(d => d.Code == "format.unknown_object"));
            Assert.That(res.Warnings, Has.Some.Matches<OrtbDiagnostic>(d => d.Code == "format.reserved_target"));
            Assert.That(res.Warnings, Has.Some.Matches<OrtbDiagnostic>(d => d.Code == "format.reserved_channel"));
            Assert.That(res.Warnings, Has.Some.Matches<OrtbDiagnostic>(d => d.Code == "format.unknown_ease"));
        }

        [Test]
        public void EmptyReactionFilterLists_PreservedAcrossCborRoundTrip()
        {
            var sb = new OrtbStoryboard();
            sb.Reactions.Add(new OrtbReaction
            {
                Trigger = OrtbTrigger.Hit,
                Keys = new List<byte>(),
                NoteTypes = new List<OrtmNoteKind>(),
                Judgments = new List<byte>(),
                Effects = new List<OrtbEffect>
                {
                    new() { Target = new OrtbTargetRef(OrtbTargetKind.Playfield), Channel = OrtbChannel.Alpha, Amount = -100, ReleaseTicks = 1_000_000 }
                }
            });

            byte[] encoded = OrtbPackage.EncodeStoryboardCbor(sb);
            var decoded = OrtbPackage.ReadCbor(encoded);
            Assert.That(decoded.Succeeded, Is.True, decoded.Error?.Message);
            var r = decoded.Storyboard!.Reactions[0];
            Assert.That(r.Keys, Is.Not.Null.And.Empty);
            Assert.That(r.NoteTypes, Is.Not.Null.And.Empty);
            Assert.That(r.Judgments, Is.Not.Null.And.Empty);
        }

        private static byte[] EncodeSingleTrack(Action<CborWriter> writeTarget, ulong channel, ulong mode, Action<CborWriter> writeKf) =>
            DeterministicCbor.Encode(w =>
            {
                w.WriteStartMap(2);
                w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(1); w.WriteUInt64(0); w.WriteEndArray();
                w.WriteUInt64(8); w.WriteStartArray(1);
                w.WriteStartMap(4);
                w.WriteUInt64(0); writeTarget(w);
                w.WriteUInt64(1); w.WriteUInt64(channel);
                w.WriteUInt64(2); w.WriteUInt64(mode);
                w.WriteUInt64(3); writeKf(w);
                w.WriteEndMap();
                w.WriteEndArray();
                w.WriteEndMap();
            });
    }
}
