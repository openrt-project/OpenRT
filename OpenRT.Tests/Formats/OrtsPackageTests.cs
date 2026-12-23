using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.Formats;
using OpenRT.Graphics;

namespace OpenRT.Tests.Formats
{
    [TestFixture]
    public class OrtsPackageTests
    {
        private string root = "";
        private static readonly byte[] ValidPng = CreateValidPngBytes();
        private static readonly byte[] ValidJpeg = CreateValidJpegBytes();
        private static readonly byte[] ValidWav = Encoding.ASCII.GetBytes("RIFF\x24\x00\x00\x00WAVEfmt ");
        private static readonly byte[] ValidOgg = { (byte)'O', (byte)'g', (byte)'g', (byte)'S', 0x00, 0x02 };
        private static readonly byte[] ValidMp3 = { (byte)'I', (byte)'D', (byte)'3', 0x03, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-orts-pkg-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private static byte[] CreateValidPngBytes() =>
            TestImages.Png(new RgbaImage(2, 2, new RgbaPixel(0xF2, 0xA6, 0x5A, 0xFF)));

        private static byte[] CreateValidJpegBytes() =>
            TestImages.Jpeg(new RgbaImage(2, 2, new RgbaPixel(0x40, 0x80, 0xC0, 0xFF)));

        private static JsonElement ParseJsonElement(string json)
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.Clone();
        }

        private string WriteRawOrts(string fileName, byte[]? skinJsonBytes, params (string Name, byte[] Data)[] extraEntries)
        {
            string path = Path.Combine(root, fileName);
            using var pkg = PackageArchive.Create();
            if (skinJsonBytes != null)
                pkg.SetEntry(OrtsPackage.SkinEntryName, skinJsonBytes, CompressionLevel.Optimal);
            foreach (var (name, data) in extraEntries)
                pkg.SetEntry(name, data, CompressionLevel.NoCompression);
            pkg.Save(path);
            return path;
        }

        private static OrtsSkin CreateFullSkin() => new()
        {
            Name = "Paper Lanterns",
            Author = "Example Studio",
            SkinVersion = "1.2",
            Description = "Warm paper colors with round keys.",
            Accent = "#F2A65A",
            Keys = new OrtsKeys
            {
                Fill = "#2B2118E6",
                PressedFill = "#F2A65A",
                Border = "#FFFFFF33",
                BorderWidth = 3.5,
                Fills = new Dictionary<byte, string> { [0] = "#112233", [10] = "#3A2B1D", [40] = "#445566AA" },
                PressedFills = new Dictionary<byte, string> { [10] = "#FFAA00" },
                Borders = new Dictionary<byte, string> { [30] = "#00FFCC" },
                Images = new Dictionary<byte, OrtsAssetRef<OrtsImage>>
                {
                    [10] = OrtsAssetRef<OrtsImage>.Present(new OrtsImage("images/key-a.png", 1.25)),
                    [40] = OrtsAssetRef<OrtsImage>.Null
                }
            },
            Labels = new OrtsLabels
            {
                Shown = false,
                Size = 26.0,
                PressedSize = 30.0,
                Color = "#F7E8D0",
                PressedColor = "#1C140C",
                Colors = new Dictionary<byte, string> { [10] = "#FFE0B2" }
            },
            Approach = new OrtsApproach
            {
                Color = "#FFD08A",
                Thickness = 4.5,
                Colors = new Dictionary<byte, string> { [10] = "#FF9F6B", [40] = "#88CCFF" }
            },
            Hold = new OrtsHold
            {
                Color = "#FFD08A99",
                HeldColor = "#FFD08ACC",
                Opacity = 0.75,
                Colors = new Dictionary<byte, string> { [13] = "#AA55FF" },
                HeldColors = new Dictionary<byte, string> { [13] = "#DDAAFF" }
            },
            Judgments = new OrtsJudgments
            {
                Colors = new OrtsJudgmentColors
                {
                    Marvelous = "#D4C2FF", Perfect = "#FFE9B8", Great = "#8CE89E",
                    Good = "#F8DC78", Bad = "#F8A860", Miss = "#E5484D"
                },
                Images = new OrtsJudgmentImages
                {
                    Entries = new Dictionary<string, OrtsAssetRef<OrtsImage>>(StringComparer.Ordinal)
                    {
                        ["perfect"] = OrtsAssetRef<OrtsImage>.Present(new OrtsImage("images/perfect.png", 1.2)),
                        ["caught"] = OrtsAssetRef<OrtsImage>.Present(new OrtsImage("images/caught.jpg", 1.0)),
                        ["miss"] = OrtsAssetRef<OrtsImage>.Null
                    }
                }
            },
            Sounds = new OrtsSounds
            {
                Entries = new Dictionary<string, OrtsAssetRef<string>>(StringComparer.Ordinal)
                {
                    ["typesound"] = OrtsAssetRef<string>.Present("sounds/tap.ogg"),
                    ["hitsound"] = OrtsAssetRef<string>.Present("sounds/hit.mp3"),
                    ["combobreak"] = OrtsAssetRef<string>.Null
                }
            },
            Hitsounds = new OrtsHitsounds
            {
                Entries = new Dictionary<string, OrtsAssetRef<string>>(StringComparer.Ordinal)
                {
                    ["normal-hitnormal"] = OrtsAssetRef<string>.Present("sounds/hit.wav"),
                    ["soft-hitclap"] = OrtsAssetRef<string>.Null
                }
            },
            NoteColoring = new OrtsNoteColoring
            {
                Snap = new OrtsSnapColoring
                {
                    Enabled = true,
                    Mode = "forward",
                    HoldRings = false,
                    Colors = new Dictionary<string, string>(StringComparer.Ordinal) { ["4"] = "#FFD866", ["8"] = "#FF8A5B" }
                },
                Simultaneous = new OrtsSimultaneousColoring { Enabled = true, Color = "#FFFFFF" }
            },
            Typing = new OrtsTyping
            {
                TextSize = 48.0, Padding = 18.0, BoxFill = "#101218EE", BoxBorder = "#334455",
                TypedColor = "#66EE99", WrongColor = "#FF4455", CurrentColor = "#FFFFFF",
                UntypedColor = "#8899AA", CurrentGlow = "#FFD86680", TimeBarColor = "#44BBFF", TimeBarTrack = "#222630"
            },
            Keyboard = new OrtsKeyboard
            {
                Size = 1.15, Spacing = 0.95, RowSpacing = 1.05, OffsetX = -24.0, OffsetY = 36.0,
                RowOffsets = new[] { 1.5, 2.25, 2.75 }, Split = 40.0, Layout = "dvorak", UrBarScale = 0.85
            },
            Visual = new OrtsVisual
            {
                ShapeType = "triangle_flipped", ParticlesEnabled = true, KeyPressAnimation = false,
                KeyPressGlowIntensity = 35.0, HitGlowIntensity = 65.0
            },
            RhythmTyper = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["colors.holdNoteThickness"] = ParseJsonElement("6.5"),
                ["colors.ignoreSimultaneousForHoldNotes"] = ParseJsonElement("true")
            },
            ExtraEntries = new Dictionary<string, byte[]>(StringComparer.Ordinal)
            {
                ["images/key-a.png"] = ValidPng,
                ["images/perfect.png"] = ValidPng,
                ["images/caught.jpg"] = ValidJpeg,
                ["sounds/tap.ogg"] = ValidOgg,
                ["sounds/hit.mp3"] = ValidMp3,
                ["sounds/hit.wav"] = ValidWav
            }
        };

        [Test]
        public void FullSkinWriteReadRoundTripAcrossAllGroupsAndBomHandling()
        {
            var original = CreateFullSkin();
            string path = Path.Combine(root, "paper-lanterns.orts");
            OrtsPackage.Write(original, path);

            // Written skin.json must be BOM-less UTF-8.
            byte[] encoded = OrtsPackage.EncodeSkinJson(original);
            Assert.That(encoded.Length >= 3 && encoded[0] == 0xEF && encoded[1] == 0xBB && encoded[2] == 0xBF, Is.False);
            using (var rawZip = ZipFile.OpenRead(path))
            using (var ms = new MemoryStream())
            {
                rawZip.GetEntry(OrtsPackage.SkinEntryName)!.Open().CopyTo(ms);
                byte[] stored = ms.ToArray();
                Assert.That(stored.Length >= 3 && stored[0] == 0xEF && stored[1] == 0xBB && stored[2] == 0xBF, Is.False);
            }

            var read = OrtsPackage.Read(path);
            Assert.That(read.Warnings, Is.Empty);
            var s = read.Skin;
            Assert.That((s.FormatMajorVersion, s.FormatMinorVersion), Is.EqualTo((1, 0)));
            Assert.That((s.Name, s.Author, s.SkinVersion, s.Description, s.Accent),
                Is.EqualTo(("Paper Lanterns", "Example Studio", "1.2", "Warm paper colors with round keys.", "#F2A65A")));
            Assert.That((s.Keys.Fill, s.Keys.PressedFill, s.Keys.Border, s.Keys.BorderWidth),
                Is.EqualTo(("#2B2118E6", "#F2A65A", "#FFFFFF33", 3.5)));
            Assert.That(s.Keys.Fills, Is.EqualTo(original.Keys.Fills));
            Assert.That(s.Keys.PressedFills, Is.EqualTo(original.Keys.PressedFills));
            Assert.That(s.Keys.Borders, Is.EqualTo(original.Keys.Borders));
            Assert.That(s.Keys.Images[10], Is.EqualTo(OrtsAssetRef<OrtsImage>.Present(new OrtsImage("images/key-a.png", 1.25))));
            Assert.That(s.Keys.Images[40], Is.EqualTo(OrtsAssetRef<OrtsImage>.Null));
            Assert.That((s.Labels.Shown, s.Labels.Size, s.Labels.PressedSize, s.Labels.Color, s.Labels.PressedColor),
                Is.EqualTo((false, 26.0, 30.0, "#F7E8D0", "#1C140C")));
            Assert.That(s.Labels.Colors, Is.EqualTo(original.Labels.Colors));
            Assert.That((s.Approach.Color, s.Approach.Thickness), Is.EqualTo(("#FFD08A", 4.5)));
            Assert.That(s.Approach.Colors, Is.EqualTo(original.Approach.Colors));
            Assert.That((s.Hold.Color, s.Hold.HeldColor, s.Hold.Opacity), Is.EqualTo(("#FFD08A99", "#FFD08ACC", 0.75)));
            Assert.That(s.Hold.Colors, Is.EqualTo(original.Hold.Colors));
            Assert.That(s.Hold.HeldColors, Is.EqualTo(original.Hold.HeldColors));
            Assert.That((s.Judgments.Colors.Marvelous, s.Judgments.Colors.Perfect, s.Judgments.Colors.Great,
                s.Judgments.Colors.Good, s.Judgments.Colors.Bad, s.Judgments.Colors.Miss),
                Is.EqualTo(("#D4C2FF", "#FFE9B8", "#8CE89E", "#F8DC78", "#F8A860", "#E5484D")));
            Assert.That(s.Judgments.Images.Get("perfect"), Is.EqualTo(OrtsAssetRef<OrtsImage>.Present(new OrtsImage("images/perfect.png", 1.2))));
            Assert.That(s.Judgments.Images.Get("caught"), Is.EqualTo(OrtsAssetRef<OrtsImage>.Present(new OrtsImage("images/caught.jpg", 1.0))));
            Assert.That(s.Judgments.Images.Get("miss"), Is.EqualTo(OrtsAssetRef<OrtsImage>.Null));
            Assert.That(s.Sounds.Get("typesound"), Is.EqualTo(OrtsAssetRef<string>.Present("sounds/tap.ogg")));
            Assert.That(s.Sounds.Get("hitsound"), Is.EqualTo(OrtsAssetRef<string>.Present("sounds/hit.mp3")));
            Assert.That(s.Sounds.Get("combobreak"), Is.EqualTo(OrtsAssetRef<string>.Null));
            Assert.That(s.Hitsounds.Get("normal-hitnormal"), Is.EqualTo(OrtsAssetRef<string>.Present("sounds/hit.wav")));
            Assert.That(s.Hitsounds.Get("soft-hitclap"), Is.EqualTo(OrtsAssetRef<string>.Null));
            Assert.That(s.NoteColoring.Snap, Is.Not.Null);
            Assert.That((s.NoteColoring.Snap!.Enabled, s.NoteColoring.Snap.Mode, s.NoteColoring.Snap.HoldRings), Is.EqualTo((true, "forward", false)));
            Assert.That(s.NoteColoring.Snap.Colors, Is.EqualTo(original.NoteColoring.Snap!.Colors));
            Assert.That((s.NoteColoring.Simultaneous!.Enabled, s.NoteColoring.Simultaneous.Color), Is.EqualTo((true, "#FFFFFF")));
            Assert.That((s.Typing.TextSize, s.Typing.Padding, s.Typing.BoxFill, s.Typing.BoxBorder, s.Typing.TypedColor,
                s.Typing.WrongColor, s.Typing.CurrentColor, s.Typing.UntypedColor, s.Typing.CurrentGlow, s.Typing.TimeBarColor, s.Typing.TimeBarTrack),
                Is.EqualTo((48.0, 18.0, "#101218EE", "#334455", "#66EE99", "#FF4455", "#FFFFFF", "#8899AA", "#FFD86680", "#44BBFF", "#222630")));
            Assert.That((s.Keyboard.Size, s.Keyboard.Spacing, s.Keyboard.RowSpacing, s.Keyboard.OffsetX, s.Keyboard.OffsetY,
                s.Keyboard.Split, s.Keyboard.Layout, s.Keyboard.UrBarScale),
                Is.EqualTo((1.15, 0.95, 1.05, -24.0, 36.0, 40.0, "dvorak", 0.85)));
            Assert.That(s.Keyboard.RowOffsets, Is.EqualTo(new[] { 1.5, 2.25, 2.75 }));
            Assert.That((s.Visual.ShapeType, s.Visual.ParticlesEnabled, s.Visual.KeyPressAnimation, s.Visual.KeyPressGlowIntensity, s.Visual.HitGlowIntensity),
                Is.EqualTo(("triangle_flipped", true, false, 35.0, 65.0)));
            Assert.That(s.RhythmTyper["colors.holdNoteThickness"].GetDouble(), Is.EqualTo(6.5));
            Assert.That(s.RhythmTyper["colors.ignoreSimultaneousForHoldNotes"].GetBoolean(), Is.True);

            // UTF-8 BOM accepted on read, missing name falls back to filename, and newer minor [1, 3] opens cleanly.
            byte[] bomJson = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("{\"version\":[1,3]}")).ToArray();
            string bomPath = WriteRawOrts("fallback-title.orts", bomJson);
            var bomRead = OrtsPackage.Read(bomPath);
            Assert.That(bomRead.Warnings, Is.Empty);
            Assert.That((bomRead.Skin.FormatMajorVersion, bomRead.Skin.FormatMinorVersion), Is.EqualTo((1, 3)));
            Assert.That(bomRead.Skin.Name, Is.EqualTo("fallback-title"));
        }

        [Test]
        public void FatalRefusalCasesThrowInvalidDataException()
        {
            // Corrupt zip bytes
            string corruptZip = Path.Combine(root, "corrupt.orts");
            File.WriteAllBytes(corruptZip, Encoding.ASCII.GetBytes("not-a-zip-archive"));
            Assert.That(() => OrtsPackage.Read(corruptZip),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_ORTS_PACKAGE_INVALID"));

            // Missing skin.json
            string missingSkin = WriteRawOrts("missing-skin.orts", null, ("extra.txt", new byte[] { 1, 2 }));
            Assert.That(() => OrtsPackage.Read(missingSkin),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_ORTS_SKIN_MISSING"));

            // skin.json > 1 MiB
            byte[] oversized = Encoding.UTF8.GetBytes("{\"version\":[1,0],\"description\":\"" + new string('a', OrtsPackage.MaxSkinJsonBytes) + "\"}");
            string oversizedPath = WriteRawOrts("oversized.orts", oversized);
            Assert.That(() => OrtsPackage.Read(oversizedPath),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_ORTS_LIMIT_EXCEEDED"));

            // Invalid UTF-8 bytes
            string badUtf8 = WriteRawOrts("bad-utf8.orts", new byte[] { 0x7B, 0xFF, 0xFE, 0x7D });
            Assert.That(() => OrtsPackage.Read(badUtf8),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_ORTS_JSON_INVALID"));

            // Invalid JSON syntax
            string badJson = WriteRawOrts("bad-json.orts", Encoding.UTF8.GetBytes("{\"version\":[1,0],}"));
            Assert.That(() => OrtsPackage.Read(badJson),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_ORTS_JSON_INVALID"));

            // Non-object roots
            foreach (string nonObj in new[] { "[]", "\"skin\"", "123", "null" })
            {
                string nonObjPath = WriteRawOrts($"nonobj-{Guid.NewGuid():N}.orts", Encoding.UTF8.GetBytes(nonObj));
                Assert.That(() => OrtsPackage.Read(nonObjPath),
                    Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_ORTS_JSON_INVALID"));
            }

            // Missing or invalid version
            foreach (string badVer in new[]
            {
                "{}",
                "{\"version\": \"1.0\"}",
                "{\"version\": [1]}",
                "{\"version\": [1, 0, 0]}",
                "{\"version\": [\"1\", 0]}",
                "{\"version\": [1.5, 0]}",
                "{\"version\": [-1, 0]}"
            })
            {
                string verPath = WriteRawOrts($"badver-{Guid.NewGuid():N}.orts", Encoding.UTF8.GetBytes(badVer));
                Assert.That(() => OrtsPackage.Read(verPath),
                    Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_ORTS_VERSION_INVALID"));
            }

            // Major version != 1 (newer and zero)
            string v2Path = WriteRawOrts("v2.orts", Encoding.UTF8.GetBytes("{\"version\":[2,0]}"));
            Assert.That(() => OrtsPackage.Read(v2Path),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_ORTS_VERSION_UNSUPPORTED").And.Message.Contain("[2, 0]"));

            string v0Path = WriteRawOrts("v0.orts", Encoding.UTF8.GetBytes("{\"version\":[0,9]}"));
            Assert.That(() => OrtsPackage.Read(v0Path),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_ORTS_VERSION_UNSUPPORTED").And.Message.Contain("[0, 9]"));
        }

        [Test]
        public void PerFieldValidationWarnsAndDefaultsOrClampsWithoutRefusing()
        {
            var allValidFills = string.Join(",", Enumerable.Range(0, 41).Select(k => $"\"{k}\":\"#11aa{k:x2}\""));
            string json = $$"""
            {
              "version": [1, 0],
              "accent": "#fff",
              "keys": {
                "fill": "rgb(10, 20, 30)",
                "pressedFill": "red",
                "border": "#a1b2c3d4",
                "borderWidth": 25,
                "fills": { {{allValidFills}}, "07": "#123456", "41": "#123456", "q": "#123456", "-1": "#123456" },
                "borders": { "10": "#ABC" }
              },
              "labels": { "shown": "yes", "size": 99, "pressedSize": -5, "color": "blue" },
              "approach": { "thickness": 0 },
              "hold": { "opacity": 2.5, "color": "not-a-color" },
              "noteColoring": { "snap": { "mode": "forward" } },
              "typing": { "textSize": 4, "padding": 250 },
              "keyboard": { "size": 0.05, "offsetX": 900, "rowOffsets": [1.25, "bad"], "urBarScale": 9 },
              "visual": { "shapeType": "octagon", "hitGlowIntensity": 150 }
            }
            """;

            string path = WriteRawOrts("per-field.orts", Encoding.UTF8.GetBytes(json));
            var read = OrtsPackage.Read(path);
            var s = read.Skin;

            // Bad colors fall back to defaults; valid lowercase hex normalizes to uppercase.
            Assert.That(s.Accent, Is.EqualTo(OrtsDefaults.Accent));
            Assert.That(s.Keys.Fill, Is.EqualTo(OrtsDefaults.KeyFill));
            Assert.That(s.Keys.PressedFill, Is.EqualTo(OrtsDefaults.KeyPressedFill));
            Assert.That(s.Keys.Border, Is.EqualTo("#A1B2C3D4"));
            Assert.That(s.Labels.Color, Is.EqualTo(OrtsDefaults.LabelColor));
            Assert.That(s.Hold.Color, Is.Null);
            Assert.That(s.Keys.Borders, Is.Empty);

            // All 41 canonical keys ("0".."40") accepted; non-canonical ("07", "41", "q", "-1") rejected with warning.
            Assert.That(s.Keys.Fills, Has.Count.EqualTo(41));
            for (byte k = 0; k < 41; k++)
                Assert.That(s.Keys.Fills[k], Is.EqualTo($"#11AA{k:X2}"));
            Assert.That(read.Warnings.Count(w => w.Code == "ERR_ORTS_KEY_INVALID"), Is.EqualTo(4));

            // Numbers clamped to nearest range end; wrong types fall back to default.
            Assert.That(s.Keys.BorderWidth, Is.EqualTo(10.0));
            Assert.That(s.Labels.Shown, Is.EqualTo(OrtsDefaults.LabelsShown));
            Assert.That(s.Labels.Size, Is.EqualTo(50.0));
            Assert.That(s.Labels.PressedSize, Is.EqualTo(0.0));
            Assert.That(s.Approach.Thickness, Is.EqualTo(1.0));
            Assert.That(s.Hold.Opacity, Is.EqualTo(1.0));
            Assert.That(s.Typing.TextSize, Is.EqualTo(12.0));
            Assert.That(s.Typing.Padding, Is.EqualTo(100.0));
            Assert.That(s.Keyboard.Size, Is.EqualTo(0.2));
            Assert.That(s.Keyboard.OffsetX, Is.EqualTo(500.0));
            Assert.That(s.Keyboard.UrBarScale, Is.EqualTo(2.0));
            Assert.That(s.Keyboard.RowOffsets, Is.EqualTo(new[] { 1.25, OrtsDefaults.KeyboardRowOffsets[1], OrtsDefaults.KeyboardRowOffsets[2] }));
            Assert.That(s.Visual.ShapeType, Is.EqualTo(OrtsDefaults.VisualShapeType));
            Assert.That(s.Visual.HitGlowIntensity, Is.EqualTo(100.0));
            Assert.That(s.NoteColoring.Snap, Is.Null);

            Assert.That(read.Warnings.Any(w => w.Code == "ERR_ORTS_COLOR_INVALID"), Is.True);
            Assert.That(read.Warnings.Any(w => w.Code == "ERR_ORTS_NUMBER_OUT_OF_RANGE"), Is.True);
            Assert.That(read.Warnings.Any(w => w.Code == "ERR_ORTS_FIELD_TYPE"), Is.True);
            Assert.That(read.Warnings.Any(w => w.Code == "ERR_ORTS_FIELD_INVALID" && w.Path == "noteColoring.snap.enabled"), Is.True);
            Assert.That(read.Warnings.Any(w => w.Code == "ERR_ORTS_FIELD_INVALID" && w.Path == "visual.shapeType"), Is.True);
        }

        [Test]
        public void AssetValidationWarnsWithoutRefusingAndPreservesNullTriState()
        {
            string json = """
            {
              "version": [1, 0],
              "name": "Asset Checks",
              "keys": {
                "images": {
                  "0": { "file": "images/valid.png" },
                  "1": null,
                  "2": { "file": "images/missing.png" },
                  "3": { "file": "images/wrong.txt" },
                  "4": { "file": "images/corrupt.png" },
                  "5": { "file": "../escape.png" },
                  "6": { "scale": 1.5 }
                }
              },
              "judgments": {
                "images": {
                  "perfect": { "file": "images/valid.png", "scale": 1.4 },
                  "miss": null,
                  "good": { "file": "skin.json" }
                }
              },
              "sounds": {
                "typesound": "sounds/ok.ogg",
                "combobreak": null,
                "applause": "sounds/missing.wav",
                "failsound": "sounds/bad.flac",
                "buttonsound": "sounds/corrupt.wav"
              },
              "hitsounds": {
                "normal-hitnormal": "sounds/ok.wav",
                "soft-hitclap": null,
                "drum-hitfinish": "/absolute.ogg"
              }
            }
            """;

            string path = WriteRawOrts("assets.orts", Encoding.UTF8.GetBytes(json),
                ("images/valid.png", ValidPng),
                ("images/wrong.txt", Encoding.UTF8.GetBytes("text")),
                ("images/corrupt.png", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x00, 0x01 }),
                ("sounds/ok.ogg", ValidOgg),
                ("sounds/ok.wav", ValidWav),
                ("sounds/bad.flac", Encoding.ASCII.GetBytes("fLaC0000")),
                ("sounds/corrupt.wav", Encoding.ASCII.GetBytes("NOT_A_WAV_HEADER")));

            var read = OrtsPackage.Read(path);
            var s = read.Skin;

            // Valid and Null entries preserved; invalid entries treated as Missing without refusing.
            Assert.That(s.Keys.Images[0], Is.EqualTo(OrtsAssetRef<OrtsImage>.Present(new OrtsImage("images/valid.png", 1.0))));
            Assert.That(s.Keys.Images[1].IsNull, Is.True);
            Assert.That(s.Keys.Images.ContainsKey(2), Is.False);
            Assert.That(s.Keys.Images.ContainsKey(3), Is.False);
            Assert.That(s.Keys.Images.ContainsKey(4), Is.False);
            Assert.That(s.Keys.Images.ContainsKey(5), Is.False);
            Assert.That(s.Keys.Images.ContainsKey(6), Is.False);

            Assert.That(s.Judgments.Images.Get("perfect").IsPresent, Is.True);
            Assert.That(s.Judgments.Images.Get("miss").IsNull, Is.True);
            Assert.That(s.Judgments.Images.Get("good").IsMissing, Is.True);
            Assert.That(s.Judgments.Images.Get("ok").IsMissing, Is.True);

            Assert.That(s.Sounds.Get("typesound"), Is.EqualTo(OrtsAssetRef<string>.Present("sounds/ok.ogg")));
            Assert.That(s.Sounds.Get("combobreak").IsNull, Is.True);
            Assert.That(s.Sounds.Get("applause").IsMissing, Is.True);
            Assert.That(s.Sounds.Get("failsound").IsMissing, Is.True);
            Assert.That(s.Sounds.Get("buttonsound").IsMissing, Is.True);
            Assert.That(s.Hitsounds.Get("normal-hitnormal"), Is.EqualTo(OrtsAssetRef<string>.Present("sounds/ok.wav")));
            Assert.That(s.Hitsounds.Get("soft-hitclap").IsNull, Is.True);
            Assert.That(s.Hitsounds.Get("drum-hitfinish").IsMissing, Is.True);

            Assert.That(read.Warnings.Any(w => w.Code == "ERR_ORTS_ASSET_MISSING" && w.Path == "keys.images.2"), Is.True);
            Assert.That(read.Warnings.Any(w => w.Code == "ERR_ORTS_IMAGE_INVALID" && w.Path == "keys.images.3"), Is.True);
            Assert.That(read.Warnings.Any(w => w.Code == "ERR_ORTS_IMAGE_INVALID" && w.Path == "keys.images.4"), Is.True);
            Assert.That(read.Warnings.Any(w => w.Code == "ERR_ORTS_ASSET_PATH_INVALID" && w.Path == "keys.images.5"), Is.True);
            Assert.That(read.Warnings.Any(w => w.Code == "ERR_ORTS_IMAGE_INVALID" && w.Path == "keys.images.6"), Is.True);
            Assert.That(read.Warnings.Any(w => w.Code == "ERR_ORTS_ASSET_MISSING" && w.Path == "sounds.applause"), Is.True);
            Assert.That(read.Warnings.Any(w => w.Code == "ERR_ORTS_AUDIO_INVALID" && w.Path == "sounds.failsound"), Is.True);
            Assert.That(read.Warnings.Any(w => w.Code == "ERR_ORTS_AUDIO_INVALID" && w.Path == "sounds.buttonsound"), Is.True);
            Assert.That(read.Warnings.Any(w => w.Code == "ERR_ORTS_ASSET_PATH_INVALID" && w.Path == "hitsounds.drum-hitfinish"), Is.True);

            // Tri-state Null vs Missing survives Write -> Read round-trip.
            string resaved = Path.Combine(root, "assets-resaved.orts");
            OrtsPackage.Write(s, resaved);
            var second = OrtsPackage.Read(resaved);
            Assert.That(second.Warnings, Is.Empty);
            Assert.That(second.Skin.Keys.Images[1].IsNull, Is.True);
            Assert.That(second.Skin.Judgments.Images.Get("miss").IsNull, Is.True);
            Assert.That(second.Skin.Judgments.Images.Get("ok").IsMissing, Is.True);
            Assert.That(second.Skin.Sounds.Get("combobreak").IsNull, Is.True);
            Assert.That(second.Skin.Sounds.Get("applause").IsMissing, Is.True);
            Assert.That(second.Skin.Hitsounds.Get("soft-hitclap").IsNull, Is.True);
        }

        [Test]
        public void UnknownJsonFieldsAndUnusedArchiveEntriesSurviveRoundTrip()
        {
            string json = """
            {
              "version": [1, 0],
              "name": "Future Proof",
              "futureRoot": { "nested": [1, true, "ok"] },
              "keys": {
                "fill": "#111111",
                "futureKeys": 42,
                "images": { "0": { "file": "images/k.png", "futureImg": "keep" } }
              },
              "labels": { "futureLabels": "x" },
              "approach": { "futureApproach": 7 },
              "hold": { "futureHold": false },
              "judgments": {
                "futureJudgments": 1,
                "colors": { "futureColor": "#ABCDEF" },
                "images": { "custom_judge": { "file": "images/k.png" } }
              },
              "sounds": { "custom_sound": "sounds/ok.ogg" },
              "hitsounds": { "custom-hit": "sounds/ok.wav" },
              "noteColoring": {
                "futureNc": "nc",
                "snap": { "enabled": true, "futureSnap": 3, "colors": { "24": "#123456" } },
                "simultaneous": { "enabled": true, "futureSim": "sim" }
              },
              "typing": { "futureTyping": 99 },
              "keyboard": { "futureKeyboard": "iso" },
              "visual": { "futureVisual": [1, 2] }
            }
            """;

            byte[] notesBytes = Encoding.UTF8.GetBytes("author notes\nline 2");
            string initial = WriteRawOrts("unknowns.orts", Encoding.UTF8.GetBytes(json),
                ("images/k.png", ValidPng),
                ("extra/notes.txt", notesBytes),
                ("preview.png", ValidPng));

            var first = OrtsPackage.Read(initial);
            Assert.That(first.Warnings, Is.Empty);

            string resaved = Path.Combine(root, "unknowns-resaved.orts");
            OrtsPackage.Write(first.Skin, resaved);

            var second = OrtsPackage.Read(resaved);
            Assert.That(second.Warnings, Is.Empty);
            var s = second.Skin;

            Assert.That(s.UnknownFields["futureRoot"].GetProperty("nested")[2].GetString(), Is.EqualTo("ok"));
            Assert.That(s.Keys.UnknownFields["futureKeys"].GetInt32(), Is.EqualTo(42));
            Assert.That(s.Keys.Images[0].Value!.UnknownFields["futureImg"].GetString(), Is.EqualTo("keep"));
            Assert.That(s.Labels.UnknownFields["futureLabels"].GetString(), Is.EqualTo("x"));
            Assert.That(s.Approach.UnknownFields["futureApproach"].GetInt32(), Is.EqualTo(7));
            Assert.That(s.Hold.UnknownFields["futureHold"].GetBoolean(), Is.False);
            Assert.That(s.Judgments.UnknownFields["futureJudgments"].GetInt32(), Is.EqualTo(1));
            Assert.That(s.Judgments.Colors.UnknownFields["futureColor"].GetString(), Is.EqualTo("#ABCDEF"));
            Assert.That(s.Judgments.Images.UnknownFields["custom_judge"].GetProperty("file").GetString(), Is.EqualTo("images/k.png"));
            Assert.That(s.Sounds.UnknownFields["custom_sound"].GetString(), Is.EqualTo("sounds/ok.ogg"));
            Assert.That(s.Hitsounds.UnknownFields["custom-hit"].GetString(), Is.EqualTo("sounds/ok.wav"));
            Assert.That(s.NoteColoring.UnknownFields["futureNc"].GetString(), Is.EqualTo("nc"));
            Assert.That(s.NoteColoring.Snap!.UnknownFields["futureSnap"].GetInt32(), Is.EqualTo(3));
            Assert.That(s.NoteColoring.Snap.UnknownColorFields["24"].GetString(), Is.EqualTo("#123456"));
            Assert.That(s.NoteColoring.Simultaneous!.UnknownFields["futureSim"].GetString(), Is.EqualTo("sim"));
            Assert.That(s.Typing.UnknownFields["futureTyping"].GetInt32(), Is.EqualTo(99));
            Assert.That(s.Keyboard.UnknownFields["futureKeyboard"].GetString(), Is.EqualTo("iso"));
            Assert.That(s.Visual.UnknownFields["futureVisual"][1].GetInt32(), Is.EqualTo(2));

            using var verifyPkg = PackageArchive.Open(resaved);
            Assert.That(verifyPkg.ReadAllBytes("extra/notes.txt"), Is.EqualTo(notesBytes));
            Assert.That(verifyPkg.ReadAllBytes("preview.png"), Is.EqualTo(ValidPng));
        }

        [Test]
        public void ToSkinDataProjectsAllGroupsCustomAndPerKeyModesAndExtractsAssets()
        {
            var full = CreateFullSkin();
            string extractDir = Path.Combine(root, "extracted");
            var data = OrtsPackage.ToSkinData(full, extractDir);

            Assert.That((data.Name, data.Author, data.Version, data.Description, data.IsBuiltIn),
                Is.EqualTo(("Paper Lanterns", "Example Studio", "1.2", "Warm paper colors with round keys.", false)));
            Assert.That(data.Colors.UsesCustomColours, Is.False);
            Assert.That(data.Colors.KeyColor, Is.Null);
            Assert.That(data.Colors.KeyColors, Has.Count.EqualTo(FormatKeys.KeyCount));
            Assert.That(data.Colors.KeyColors["q"], Is.EqualTo("#112233"));
            Assert.That(data.Colors.KeyColors["a"], Is.EqualTo("#3A2B1D"));
            Assert.That(data.Colors.KeyColors["space"], Is.EqualTo("#445566AA"));
            Assert.That(data.Colors.KeyColors["s"], Is.EqualTo("#2B2118E6"));
            Assert.That(data.Colors.KeyPressedColors["a"], Is.EqualTo("#FFAA00"));
            Assert.That(data.Colors.KeyBorderColors["1"], Is.EqualTo("#00FFCC"));
            Assert.That(data.Colors.KeyLabelColors["a"], Is.EqualTo("#FFE0B2"));

            Assert.That((data.Colors.AccentHex, data.Colors.KeyDefaultHex, data.Colors.KeyPressedHex, data.Colors.Border, data.Colors.KeyBorderThickness),
                Is.EqualTo(("#F2A65A", "#2B2118E6", "#F2A65A", "#FFFFFF33", 3.5f)));
            Assert.That((data.Colors.KeyLabelEnabled, data.Colors.LabelSize, data.Colors.Label, data.Colors.KeyLabelPressedColor),
                Is.EqualTo((false, 26.0f, "#F7E8D0", "#1C140C")));
            Assert.That((data.Colors.ApproachCircle, data.Colors.ApproachCircleThickness, data.Colors.KeyApproachCircles["a"], data.Colors.KeyApproachCircles["space"]),
                Is.EqualTo(("#FFD08A", 4.5f, "#FF9F6B", "#88CCFF")));
            Assert.That((data.Colors.HoldNote, data.Colors.HoldNoteActive, data.Colors.HoldNoteOpacity, data.Colors.KeyHoldNotes["f"], data.Colors.KeyHoldNotesActive["f"]),
                Is.EqualTo(("#FFD08A99", "#FFD08ACC", 0.75f, "#AA55FF", "#DDAAFF")));
            Assert.That((data.Colors.JudgmentMarvelousHex, data.Colors.Judgment300Hex, data.Colors.Judgment200Hex,
                data.Colors.Judgment100Hex, data.Colors.Judgment50Hex, data.Colors.JudgmentMissHex),
                Is.EqualTo(("#D4C2FF", "#FFE9B8", "#8CE89E", "#F8DC78", "#F8A860", "#E5484D")));

            Assert.That(data.SnapColoringEnabled, Is.True);
            Assert.That(data.SnapColors!["relativeSnapMode"], Is.EqualTo("forward"));
            Assert.That(data.SnapColors["holdNoteSnapColoringEnabled"], Is.EqualTo(false));
            Assert.That(data.SnapColors["4"], Is.EqualTo("#FFD866"));
            Assert.That(data.SnapColors["1"], Is.EqualTo(OrtsDefaults.SnapColors["1"]));
            Assert.That((data.Colors.SimultaneousNotesEnabled, data.Colors.SimultaneousNoteColor), Is.EqualTo((true, "#FFFFFF")));

            Assert.That((data.Colors.TypingTextSize, data.Colors.TypingPadding, data.Colors.TypingBackgroundColor, data.Colors.TypingBorderColor,
                data.Colors.CorrectCharColor, data.Colors.IncorrectCharColor, data.Colors.TypingCurrentCharColor,
                data.Colors.TypingPendingCharColor, data.Colors.TypingGlowColor, data.Colors.TypingTimeBarColor, data.Colors.TypingTimeBarTrackColor),
                Is.EqualTo((48.0f, 18.0f, "#101218EE", "#334455", "#66EE99", "#FF4455", "#FFFFFF", "#8899AA", "#FFD86680", "#44BBFF", "#222630")));
            Assert.That((data.Keyboard.Size, data.Keyboard.Spacing, data.Keyboard.RowSpacing, data.Keyboard.OffsetX, data.Keyboard.OffsetY,
                data.Keyboard.Split, data.Keyboard.Layout, data.Keyboard.UrBarScale),
                Is.EqualTo((1.15f, 0.95f, 1.05f, -24.0f, 36.0f, 40.0f, "dvorak", 0.85f)));
            Assert.That(data.Keyboard.RowOffsets, Is.EqualTo(new[] { 1.5f, 2.25f, 2.75f }));
            Assert.That((data.Visual.ShapeType, data.Visual.ParticlesEnabled, data.Visual.KeyPressAnimation, data.Visual.KeyPressGlowIntensity, data.Visual.HitGlowIntensity),
                Is.EqualTo(("triangle_flipped", true, false, 35.0f, 65.0f)));

            Assert.That(data.Keys["key-a"], Is.EqualTo("images/key-a.png"));
            Assert.That(data.Keys.ContainsKey("key-space"), Is.False);
            Assert.That(data.Judgments["caught"], Is.EqualTo("images/caught.jpg"));
            Assert.That(data.Judgments["perfect"], Is.InstanceOf<JObject>());
            Assert.That(((JObject)data.Judgments["perfect"])["scale"]!.Value<double>(), Is.EqualTo(1.2));
            Assert.That(data.Judgments.ContainsKey("miss"), Is.False);
            Assert.That(data.Sounds["typesound"], Is.EqualTo("sounds/tap.ogg"));
            Assert.That(data.Sounds.ContainsKey("combobreak"), Is.False);
            Assert.That(data.Hitsounds["normal-hitnormal"], Is.EqualTo("sounds/hit.wav"));
            Assert.That(data.Hitsounds.ContainsKey("soft-hitclap"), Is.False);
            Assert.That(File.ReadAllBytes(Path.Combine(extractDir, "images", "perfect.png")), Is.EqualTo(ValidPng));

            // Custom-color mode (no per-key key overrides) projects KeyColor/KeyBorderColor/KeyLabelColor/KeyLabelSize.
            var custom = new OrtsSkin { Name = "Custom Only" };
            custom.Keys.Fill = "#102030";
            custom.Keys.Border = "#405060";
            custom.Labels.Color = "#FAFAFA";
            custom.Labels.Size = 28.0;
            var customData = OrtsPackage.ToSkinData(custom);
            Assert.That(customData.Colors.UsesCustomColours, Is.True);
            Assert.That((customData.Colors.KeyColor, customData.Colors.KeyBorderColor, customData.Colors.KeyLabelColor, customData.Colors.KeyLabelSize),
                Is.EqualTo(("#102030", "#405060", "#FAFAFA", 28.0f)));
            Assert.That(customData.Colors.KeyColors, Is.Empty);
            Assert.That(customData.Vsrg, Is.Null);
        }

        [Test]
        public void FromSkinDataAndToSkinDataBridgeVsrgSectionAndKeepTypingV10Clean()
        {
            var typingData = new OpenRT.Skinning.SkinData { Name = "Typing Baseline" };
            var typingOrts = OrtsPackage.FromSkinData(typingData);
            Assert.That((typingOrts.FormatMajorVersion, typingOrts.FormatMinorVersion), Is.EqualTo((1, 0)));
            Assert.That(typingOrts.Vsrg, Is.Null);
            string typingJson = Encoding.UTF8.GetString(OrtsPackage.EncodeSkinJson(typingOrts));
            Assert.That(typingJson, Does.Not.Contain("\"vsrg\""));

            var vsrgOrts = CreateFullSkin();
            vsrgOrts.FormatMinorVersion = OrtsPackage.VsrgMinorVersion;
            vsrgOrts.Vsrg = new OrtsVsrgSkin
            {
                ScrollDirection = "up",
                ReceptorPosition = 0.2,
                ColumnWidth = 88.0,
                ColumnSpacing = 3.0,
                NoteHeight = 24.0,
                NoteShape = "circle",
                ScratchColor = "#FF4488",
                HoldBodyColor = "#2288EE",
                HoldTailColor = "#99DDFF",
                ColumnColors = new Dictionary<string, List<string>>(StringComparer.Ordinal)
                {
                    ["4K"] = new() { "#FFFFFF", "#44CCFF", "#44CCFF", "#FFFFFF" }
                }
            };

            var projected = OrtsPackage.ToSkinData(vsrgOrts);
            Assert.That(projected.Vsrg, Is.Not.Null);
            Assert.That(projected.Vsrg!.ScrollDirection, Is.EqualTo("up"));
            Assert.That(projected.Vsrg.NoteShape, Is.EqualTo("circle"));
            Assert.That(projected.Vsrg.ColumnColors["4K"], Has.Count.EqualTo(4));

            var reencoded = OrtsPackage.FromSkinData(projected);
            Assert.That((reencoded.FormatMajorVersion, reencoded.FormatMinorVersion), Is.EqualTo((1, 1)));
            Assert.That(reencoded.Vsrg, Is.Not.Null);
            Assert.That(reencoded.Vsrg!.HoldBodyColor, Is.EqualTo("#2288EE"));
            Assert.That(reencoded.Vsrg.HoldTailColor, Is.EqualTo("#99DDFF"));
        }
    }
}
