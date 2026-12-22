using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using NUnit.Framework;
using OpenRT.Formats;
using OpenRT.Graphics;

namespace OpenRT.Tests.Formats
{
    [TestFixture]
    public class OrtsConverterTests
    {
        private string root = "";
        private static readonly byte[] ValidPng = CreateValidPngBytes();
        private static readonly byte[] ValidWav = Encoding.ASCII.GetBytes("RIFF\x24\x00\x00\x00WAVEfmt ");
        private static readonly byte[] ValidOgg = { (byte)'O', (byte)'g', (byte)'g', (byte)'S', 0x00, 0x02 };

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-orts-conv-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private static byte[] CreateValidPngBytes() =>
            TestImages.Png(new RgbaImage(2, 2, new RgbaPixel(0x30, 0x90, 0xF0, 0xFF)));

        private string WriteRtsZip(string fileName, string skinJson, params (string Name, byte[] Data)[] extraEntries)
        {
            string path = Path.Combine(root, fileName);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            using (var s = zip.CreateEntry(OrtsPackage.SkinEntryName, CompressionLevel.Optimal).Open())
            {
                byte[] jsonBytes = new UTF8Encoding(false).GetBytes(skinJson);
                s.Write(jsonBytes, 0, jsonBytes.Length);
            }
            foreach (var (name, data) in extraEntries)
            {
                using var s = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
                s.Write(data, 0, data.Length);
            }
            return path;
        }

        private static JsonDocument ReadZipJson(string zipPath, string entryName = OrtsPackage.SkinEntryName)
        {
            using var zip = ZipFile.OpenRead(zipPath);
            var entry = zip.GetEntry(entryName);
            Assert.That(entry, Is.Not.Null, $"Expected entry '{entryName}' in '{zipPath}'.");
            using var stream = entry!.Open();
            return JsonDocument.Parse(stream);
        }

        private static byte[] ReadZipBytes(string zipPath, string entryName)
        {
            using var zip = ZipFile.OpenRead(zipPath);
            var entry = zip.GetEntry(entryName);
            Assert.That(entry, Is.Not.Null, $"Expected entry '{entryName}' in '{zipPath}'.");
            using var ms = new MemoryStream();
            using var stream = entry!.Open();
            stream.CopyTo(ms);
            return ms.ToArray();
        }

        [Test]
        public void CustomKeyModeDefaultsAndLosslessRoundTrip()
        {
            // Minimal CustomKey .rts verifies all mode-specific defaults (orts.md:288-297).
            string minimalRts = WriteRtsZip("custom-min.rts", """{"name":"Custom Min","colors":{"keyColor":"#123456"}}""");
            string minimalOrts = Path.Combine(root, "custom-min.orts");
            var minRes = OrtsConverter.ConvertRtsToOrts(minimalRts, minimalOrts);
            Assert.That(minRes.Succeeded, Is.True);
            Assert.That(minRes.Warnings, Is.Empty);
            var ms = minRes.Skin!;
            Assert.That((ms.Keys.Fill, ms.Keys.PressedFill, ms.Keys.Border, ms.Approach.Color),
                Is.EqualTo(("#123456", "#3B82F6", "#47475B", "#00D9FF")));
            Assert.That((ms.Labels.Color, ms.Labels.PressedColor, ms.Labels.Size, ms.Labels.PressedSize),
                Is.EqualTo(("#E2E8F0", "#FFFFFF", 28.0, (double?)null)));

            // Full CustomKey .rts with assets, unused archive entries, visual alias, and legacy fields kept in rhythmTyper.
            string fullJson = """
            {
              "name": "Custom Full",
              "author": "Synth Lab",
              "version": "2.1",
              "description": "Custom key mode skin",
              "colors": {
                "accent": "#F2A65A",
                "keyColor": { "r": 32, "g": 40, "b": 56, "a": 1 },
                "keyPressedColor": "#F2A65A",
                "keyBorderColor": "#FFFFFF",
                "keyBorderThickness": 3,
                "keyLabelEnabled": true,
                "keyLabelColor": "#F7E8D0",
                "keyLabelPressedColor": "#1C140C",
                "keyLabelSize": 26,
                "border": "#222222",
                "label": "#EEEEEE",
                "labelSize": 19,
                "keyColors": { "a": "#AA0000" },
                "keyPressedColors": { "a": "#BB1111" },
                "keyBorderColors": { "a": "#CC2222" },
                "keyLabelColors": { "a": "#DD3333" },
                "approachCircle": "#FFD08A",
                "approachCircleThickness": 4,
                "keyApproachCircles": { "a": "#FF9F6B" },
                "holdNote": "#66AAFF",
                "holdNoteActive": "#99CCFF",
                "holdNoteOpacity": 0.7,
                "keyHoldNotes": { "f": "#AA55FF" },
                "keyHoldNotesActive": { "f": "#DDAAFF" },
                "simultaneousNotesEnabled": true,
                "simultaneousNoteColor": "#FFEE00",
                "typingTextSize": 50,
                "typingPadding": 20,
                "typingBackgroundColor": "#111218",
                "typingBorderColor": "#334455",
                "correctCharColor": "#66EE99",
                "incorrectCharColor": "#FF4455",
                "currentCharColor": "#FFFFFF",
                "pendingCharColor": "#8899AA",
                "progressBarColor": "#44BBFF",
                "progressBarBackgroundColor": "#222630"
              },
              "keys": { "a": "images/key-a.png" },
              "judgments": { "perfect": { "image": "images/perfect.png", "scale": 1.25 }, "good": "images/good.png" },
              "sounds": { "typesound": "sounds/tap.ogg" },
              "hitsounds": { "normal-hitnormal": "sounds/hit.wav" },
              "snapColoringEnabled": true,
              "snapColors": { "relativeSnapMode": "global", "holdNoteSnapColoringEnabled": false, "4": "#FFD866" },
              "keyboard": { "size": 1.1, "split": 20, "layout": "qwerty" },
              "visual": { "shapeType": "rounded_rect", "particlesEnabled": true, "keyPressGlowIntensity": 40 }
            }
            """;
            byte[] unusedBytes = Encoding.UTF8.GetBytes("author-readme");
            string rts1 = WriteRtsZip("custom1.rts", fullJson,
                ("images/key-a.png", ValidPng), ("images/perfect.png", ValidPng), ("images/good.png", ValidPng),
                ("sounds/tap.ogg", ValidOgg), ("sounds/hit.wav", ValidWav),
                ("extra/notes.txt", unusedBytes), ("preview.png", ValidPng));
            string orts1 = Path.Combine(root, "custom1.orts");
            string rts2 = Path.Combine(root, "custom2.rts");
            string orts2 = Path.Combine(root, "custom2.orts");

            Assert.That(OrtsConverter.ConvertRtsToOrts(rts1, orts1).Succeeded, Is.True);
            var read1 = OrtsPackage.Read(orts1);
            Assert.That(read1.Warnings, Is.Empty);
            Assert.That(read1.Skin.Keys.Fills, Is.Empty);
            Assert.That(read1.Skin.RhythmTyper.ContainsKey("colors.keyColors"), Is.True);
            Assert.That(read1.Skin.RhythmTyper.ContainsKey("colors.border"), Is.True);
            Assert.That(read1.Skin.Visual.ShapeType, Is.EqualTo("rounded_square"));

            var exp = OrtsConverter.ConvertOrtsToRts(orts1, rts2);
            Assert.That(exp.Succeeded, Is.True);
            Assert.That(exp.Warnings, Is.Empty);
            Assert.That(OrtsConverter.ConvertRtsToOrts(rts2, orts2).Succeeded, Is.True);
            var read2 = OrtsPackage.Read(orts2);
            Assert.That(read2.Warnings, Is.Empty);
            Assert.That((read2.Skin.Keys.Fill, read2.Skin.Keys.PressedFill, read2.Skin.Keys.Border, read2.Skin.Labels.Color, read2.Skin.Labels.Size),
                Is.EqualTo((read1.Skin.Keys.Fill, read1.Skin.Keys.PressedFill, read1.Skin.Keys.Border, read1.Skin.Labels.Color, read1.Skin.Labels.Size)));
            Assert.That(read2.Skin.Judgments.Images.Get("perfect"), Is.EqualTo(read1.Skin.Judgments.Images.Get("perfect")));
            Assert.That(read2.Skin.Judgments.Images.Get("good"), Is.EqualTo(read1.Skin.Judgments.Images.Get("good")));
            Assert.That(read2.Skin.Sounds.Get("typesound"), Is.EqualTo(read1.Skin.Sounds.Get("typesound")));
            Assert.That(read2.Skin.Hitsounds.Get("normal-hitnormal"), Is.EqualTo(read1.Skin.Hitsounds.Get("normal-hitnormal")));
            Assert.That(ReadZipBytes(rts2, "extra/notes.txt"), Is.EqualTo(unusedBytes));
            Assert.That(ReadZipBytes(rts2, "preview.png"), Is.EqualTo(ValidPng));
            Assert.That(read2.Skin.ExtraEntries["extra/notes.txt"], Is.EqualTo(unusedBytes));
        }

        [Test]
        public void LegacyKeyModeDefaultsPerKeyMapsAndRoundTrip()
        {
            // Minimal LegacyKey .rts (no keyColor) verifies mode-specific defaults (orts.md:288-297).
            string minRts = WriteRtsZip("legacy-min.rts", """{"name":"Legacy Min","colors":{}}""");
            string minOrts = Path.Combine(root, "legacy-min.orts");
            var minRes = OrtsConverter.ConvertRtsToOrts(minRts, minOrts);
            Assert.That(minRes.Succeeded, Is.True);
            var ms = minRes.Skin!;
            Assert.That((ms.Keys.Fill, ms.Keys.PressedFill, ms.Keys.Border, ms.Approach.Color),
                Is.EqualTo(("#2A2A3E", "#6366F1", "#444444", "#00D9FF")));
            Assert.That((ms.Labels.Color, ms.Labels.PressedColor, ms.Labels.Size, ms.Labels.PressedSize),
                Is.EqualTo(("#FFFFFF", "#FFFFFF", 18.0, (double?)18.0)));

            // Full LegacyKey .rts with per-key overrides, non-41 key ('enter'), and custom-only fields preserved.
            string legacyJson = """
            {
              "name": "Legacy Full",
              "colors": {
                "border": "#333344",
                "label": "#DDEEFF",
                "labelSize": 20,
                "keyPressedColor": "#7766FF",
                "keyBorderColor": "#999999",
                "keyLabelColor": "#888888",
                "keyLabelSize": 29,
                "keyLabelPressedColor": "#111111",
                "keyColors": { "q": "#112233", "a": "#334455", "space": "#556677", "enter": "#778899" },
                "keyPressedColors": { "a": "#FF5500" },
                "keyBorderColors": { "1": "#00EEAA" },
                "keyLabelColors": { "0": "#FFEECC" },
                "keyApproachCircles": { "space": "#00CCFF" },
                "keyHoldNotes": { "f": "#AA44EE" },
                "keyHoldNotesActive": { "f": "#DD99FF" }
              },
              "visual": { "shapeType": "rectangle" }
            }
            """;
            string rts1 = WriteRtsZip("legacy1.rts", legacyJson);
            string orts1 = Path.Combine(root, "legacy1.orts");
            string rts2 = Path.Combine(root, "legacy2.rts");

            var imp = OrtsConverter.ConvertRtsToOrts(rts1, orts1);
            Assert.That(imp.Succeeded, Is.True);
            Assert.That(imp.Warnings, Is.Empty);
            var s = OrtsPackage.Read(orts1).Skin;

            Assert.That((s.Keys.Fill, s.Keys.PressedFill, s.Keys.Border), Is.EqualTo(("#2A2A3E", "#7766FF", "#333344")));
            Assert.That((s.Labels.Color, s.Labels.PressedColor, s.Labels.Size, s.Labels.PressedSize),
                Is.EqualTo(("#DDEEFF", "#DDEEFF", 20.0, (double?)20.0)));
            Assert.That((s.Keys.Fills[0], s.Keys.Fills[10], s.Keys.Fills[40]), Is.EqualTo(("#112233", "#334455", "#556677")));
            Assert.That(s.Keys.PressedFills[10], Is.EqualTo("#FF5500"));
            Assert.That(s.Keys.Borders[30], Is.EqualTo("#00EEAA"));
            Assert.That(s.Labels.Colors[39], Is.EqualTo("#FFEECC"));
            Assert.That(s.Approach.Colors[40], Is.EqualTo("#00CCFF"));
            Assert.That((s.Hold.Colors[13], s.Hold.HeldColors[13]), Is.EqualTo(("#AA44EE", "#DD99FF")));
            Assert.That(s.Visual.ShapeType, Is.EqualTo("square"));
            Assert.That(s.RhythmTyper["colors.keyColors"].GetProperty("enter").GetString(), Is.EqualTo("#778899"));
            Assert.That(s.RhythmTyper.ContainsKey("colors.keyBorderColor"), Is.True);
            Assert.That(s.RhythmTyper.ContainsKey("colors.keyLabelPressedColor"), Is.True);

            var exp = OrtsConverter.ConvertOrtsToRts(orts1, rts2);
            Assert.That(exp.Succeeded, Is.True);
            Assert.That(exp.Warnings.Any(w => w.Code == "ERR_ORTS_EXPORT_PRESSED_LABEL_SIZE"), Is.True);

            using var doc2 = ReadZipJson(rts2);
            var c2 = doc2.RootElement.GetProperty("colors");
            var kc2 = c2.GetProperty("keyColors");
            Assert.That(kc2.GetProperty("q").GetString(), Is.EqualTo("#112233"));
            Assert.That(kc2.GetProperty("a").GetString(), Is.EqualTo("#334455"));
            Assert.That(kc2.GetProperty("space").GetString(), Is.EqualTo("#556677"));
            Assert.That(kc2.GetProperty("enter").GetString(), Is.EqualTo("#778899"));
            Assert.That(kc2.GetProperty("s").GetString(), Is.EqualTo("#2A2A3E"));
            Assert.That(c2.GetProperty("keyPressedColors").GetProperty("a").GetString(), Is.EqualTo("#FF5500"));
            Assert.That(c2.GetProperty("keyBorderColors").GetProperty("1").GetString(), Is.EqualTo("#00EEAA"));
            Assert.That(c2.GetProperty("keyLabelColors").GetProperty("0").GetString(), Is.EqualTo("#FFEECC"));
        }

        [Test]
        public void AllRtsColorSyntaxesAlphaRoundingAndLossyPreservation()
        {
            string rtsJson = """
            {
              "name": "Color Syntaxes",
              "colors": {
                "accent": "#f0a",
                "keyColor": "#1234",
                "keyPressedColor": "#aabbcc",
                "keyBorderColor": "#11223380",
                "keyLabelColor": { "r": 16, "g": 32, "b": 48, "a": 0.5 },
                "keyLabelPressedColor": { "r": 255, "g": 128, "b": 0 },
                "approachCircle": "rgb(10, 20, 30)",
                "holdNote": "rgba(100, 150, 200, 0.5)",
                "holdNoteActive": "not-a-color"
              }
            }
            """;
            string rts1 = WriteRtsZip("colors1.rts", rtsJson);
            string orts1 = Path.Combine(root, "colors1.orts");
            string rts2 = Path.Combine(root, "colors2.rts");

            var imp = OrtsConverter.ConvertRtsToOrts(rts1, orts1);
            Assert.That(imp.Succeeded, Is.True);
            Assert.That(imp.Warnings.Any(w => w.Code == "ERR_ORTS_RTS_COLOR_INVALID" && w.Path == "colors.holdNoteActive"), Is.True);

            var s = OrtsPackage.Read(orts1).Skin;
            Assert.That(s.Accent, Is.EqualTo("#FF00AA"));
            Assert.That(s.Keys.Fill, Is.EqualTo("#11223344"));
            Assert.That(s.Keys.PressedFill, Is.EqualTo("#AABBCC"));
            Assert.That(s.Keys.Border, Is.EqualTo("#11223380"));
            // 0.5 * 255 = 127.5 -> rounds half-away-from-zero to 128 (0x80) and preserves original in rhythmTyper.
            Assert.That(s.Labels.Color, Is.EqualTo("#10203080"));
            Assert.That(s.Labels.PressedColor, Is.EqualTo("#FF8000"));
            Assert.That(s.Approach.Color, Is.EqualTo("#0A141E"));
            Assert.That(s.Hold.Color, Is.EqualTo("#6496C880"));
            Assert.That(s.Hold.HeldColor, Is.Null);
            Assert.That(s.RhythmTyper["colors.keyLabelColor"].GetProperty("a").GetDouble(), Is.EqualTo(0.5));
            Assert.That(s.RhythmTyper["colors.holdNote"].GetString(), Is.EqualTo("rgba(100, 150, 200, 0.5)"));
            Assert.That(s.RhythmTyper["colors.holdNoteActive"].GetString(), Is.EqualTo("not-a-color"));

            // Unedited lossy colors restore original .rts representation verbatim on export.
            Assert.That(OrtsConverter.ConvertOrtsToRts(orts1, rts2).Succeeded, Is.True);
            using (var doc2 = ReadZipJson(rts2))
            {
                var c2 = doc2.RootElement.GetProperty("colors");
                Assert.That(c2.GetProperty("keyLabelColor").GetProperty("a").GetDouble(), Is.EqualTo(0.5));
                Assert.That(c2.GetProperty("holdNote").GetString(), Is.EqualTo("rgba(100, 150, 200, 0.5)"));
            }

            // Editing a color in .orts overrides the kept rhythmTyper entry on export (orts.md:387).
            s.Labels.Color = "#204060CC";
            string ortsEdited = Path.Combine(root, "colors-edited.orts");
            string rtsEdited = Path.Combine(root, "colors-edited.rts");
            OrtsPackage.Write(s, ortsEdited);
            Assert.That(OrtsConverter.ConvertOrtsToRts(ortsEdited, rtsEdited).Succeeded, Is.True);
            using (var docEdited = ReadZipJson(rtsEdited))
            {
                var klc = docEdited.RootElement.GetProperty("colors").GetProperty("keyLabelColor");
                Assert.That((klc.GetProperty("r").GetInt32(), klc.GetProperty("g").GetInt32(), klc.GetProperty("b").GetInt32()),
                    Is.EqualTo((0x20, 0x40, 0x60)));
                Assert.That(klc.GetProperty("a").GetDouble(), Is.EqualTo(0.8));
            }

            // Bounded verification across all 256 alpha bytes: exported 3-decimal alpha parses back to the exact byte.
            for (int a = 0; a <= 255; a++)
            {
                double rounded = Math.Round(a / 255.0, 3, MidpointRounding.AwayFromZero);
                using var elDoc = JsonDocument.Parse($"{{\"r\":18,\"g\":52,\"b\":86,\"a\":{rounded.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}");
                Assert.That(OrtsConverter.TryParseRtsColor(elDoc.RootElement, out string hex, out bool lossy), Is.True);
                Assert.That(lossy, Is.False);
                string expected = a == 255 ? "#123456" : $"#123456{a:X2}";
                Assert.That(hex, Is.EqualTo(expected));
            }
        }

        [Test]
        public void AllFortyOneKeysNumberRowSpaceBarAndRhythmTyperPreservation()
        {
            const string layoutChars = "qwertyuiopasdfghjkl;zxcvbnm,./1234567890";
            var keyColorEntries = layoutChars.Select((ch, idx) => $"\"{ch}\":\"#10{idx:X2}20\"").Append("\" \":\"#102820\"");
            var approachEntries = layoutChars.Select((ch, idx) => $"\"{ch}\":\"#20{idx:X2}30\"").Append("\"SPACE\":\"#202830\"");
            string rtsJson = $$"""
            {
              "name": "All 41 Keys",
              "customTopLevel": { "tag": "kept" },
              "colors": {
                "keyColors": { {{string.Join(",", keyColorEntries)}} },
                "keyApproachCircles": { {{string.Join(",", approachEntries)}} },
                "approachCircle": "#11AAFF",
                "approachCircleColor": "#22BBFF",
                "holdNote": "#33CCFF",
                "holdNoteColor": "#44DDFF",
                "holdNoteBorderColor": "#55EEFF",
                "holdNoteActive": "#66FFFF",
                "holdNoteActiveColor": "#77FFEE",
                "holdNoteThickness": 6.5,
                "simultaneousNoteColor": "#FFD700",
                "simultaneousNoteGlowColor": "#FFEEAA",
                "ignoreSimultaneousForHoldNotes": true,
                "noteOpacity": 0.85,
                "background": "#050607",
                "keyboardBackground": "#08090A",
                "keyDefault": "#0B0C0D",
                "keyPressed": "#0E0F10",
                "noteDefault": "#111213",
                "unknownColorField": 42
              }
            }
            """;

            string rts1 = WriteRtsZip("all41.rts", rtsJson);
            string orts1 = Path.Combine(root, "all41.orts");
            string rts2 = Path.Combine(root, "all41-out.rts");

            var imp = OrtsConverter.ConvertRtsToOrts(rts1, orts1);
            Assert.That(imp.Succeeded, Is.True);
            Assert.That(imp.Warnings, Is.Empty);
            var s = OrtsPackage.Read(orts1).Skin;

            // All 41 keys 0..40 (including number row 30..39 and both " " and "SPACE" -> 40) imported accurately.
            Assert.That(s.Keys.Fills, Has.Count.EqualTo(FormatKeys.KeyCount));
            Assert.That(s.Approach.Colors, Has.Count.EqualTo(FormatKeys.KeyCount));
            for (byte k = 0; k < FormatKeys.KeyCount; k++)
            {
                Assert.That(s.Keys.Fills[k], Is.EqualTo($"#10{k:X2}20"));
                Assert.That(s.Approach.Colors[k], Is.EqualTo($"#20{k:X2}30"));
            }

            // Priority winners imported; losing duplicates and .rts-only fields preserved in rhythmTyper.
            Assert.That((s.Approach.Color, s.Hold.Color, s.Hold.HeldColor), Is.EqualTo(("#11AAFF", "#33CCFF", "#66FFFF")));
            foreach (string keptPath in new[]
            {
                "customTopLevel", "colors.approachCircleColor", "colors.holdNoteColor", "colors.holdNoteBorderColor",
                "colors.holdNoteActiveColor", "colors.holdNoteThickness", "colors.simultaneousNoteGlowColor",
                "colors.ignoreSimultaneousForHoldNotes", "colors.noteOpacity", "colors.background",
                "colors.keyboardBackground", "colors.keyDefault", "colors.keyPressed", "colors.noteDefault", "colors.unknownColorField"
            })
            {
                Assert.That(s.RhythmTyper.ContainsKey(keptPath), Is.True, $"Expected '{keptPath}' in rhythmTyper.");
            }

            Assert.That(OrtsConverter.ConvertOrtsToRts(orts1, rts2).Succeeded, Is.True);
            using var doc2 = ReadZipJson(rts2);
            var r2 = doc2.RootElement;
            var c2 = r2.GetProperty("colors");
            Assert.That(r2.GetProperty("customTopLevel").GetProperty("tag").GetString(), Is.EqualTo("kept"));
            Assert.That(c2.GetProperty("keyColors").GetProperty("space").GetString(), Is.EqualTo("#102820"));
            Assert.That(c2.GetProperty("keyApproachCircles").GetProperty("space").GetString(), Is.EqualTo("#202830"));
            Assert.That(c2.GetProperty("keyColors").GetProperty("1").GetString(), Is.EqualTo("#101E20"));
            Assert.That(c2.GetProperty("keyColors").GetProperty("0").GetString(), Is.EqualTo("#102720"));
            Assert.That(c2.GetProperty("holdNoteThickness").GetDouble(), Is.EqualTo(6.5));
            Assert.That(c2.GetProperty("simultaneousNoteGlowColor").GetString(), Is.EqualTo("#FFEEAA"));
            Assert.That(c2.GetProperty("ignoreSimultaneousForHoldNotes").GetBoolean(), Is.True);
            Assert.That(c2.GetProperty("noteOpacity").GetDouble(), Is.EqualTo(0.85));
            Assert.That(c2.GetProperty("background").GetString(), Is.EqualTo("#050607"));
            Assert.That(c2.GetProperty("keyboardBackground").GetString(), Is.EqualTo("#08090A"));
            Assert.That(c2.GetProperty("keyDefault").GetString(), Is.EqualTo("#0B0C0D"));
            Assert.That(c2.GetProperty("keyPressed").GetString(), Is.EqualTo("#0E0F10"));
            Assert.That(c2.GetProperty("noteDefault").GetString(), Is.EqualTo("#111213"));
            Assert.That(c2.GetProperty("unknownColorField").GetInt32(), Is.EqualTo(42));
        }

        [Test]
        public void FolderRtsToOrtsConversionAndStreamOverloads()
        {
            string folder = Path.Combine(root, "LanternFolderSkin");
            Directory.CreateDirectory(Path.Combine(folder, "images"));
            Directory.CreateDirectory(Path.Combine(folder, "sounds"));
            Directory.CreateDirectory(Path.Combine(folder, "extra"));

            File.WriteAllText(Path.Combine(folder, "skin.json"), """
            {
              "author": "Folder Maker",
              "colors": { "keyColor": "#223344", "accent": "#FF8800" },
              "keys": { "space": "images/space.png" },
              "judgments": { "perfect": "images/perfect.png" },
              "sounds": { "typesound": "sounds/tap.ogg" }
            }
            """);
            File.WriteAllBytes(Path.Combine(folder, "images", "space.png"), ValidPng);
            File.WriteAllBytes(Path.Combine(folder, "images", "perfect.png"), ValidPng);
            File.WriteAllBytes(Path.Combine(folder, "sounds", "tap.ogg"), ValidOgg);
            byte[] readme = Encoding.UTF8.GetBytes("folder extra file");
            File.WriteAllBytes(Path.Combine(folder, "extra", "readme.txt"), readme);

            string ortsPath = Path.Combine(root, "from-folder.orts");
            var res = OrtsConverter.ConvertRtsToOrts(folder, ortsPath);
            Assert.That(res.Succeeded, Is.True);
            Assert.That(res.Warnings, Is.Empty);

            var read = OrtsPackage.Read(ortsPath);
            Assert.That(read.Warnings, Is.Empty);
            Assert.That(read.Skin.Name, Is.EqualTo("LanternFolderSkin"));
            Assert.That(read.Skin.Keys.Images[FormatKeys.SpaceKey], Is.EqualTo(OrtsAssetRef<OrtsImage>.Present(new OrtsImage("images/space.png", 1.0))));
            Assert.That(read.Skin.Judgments.Images.Get("perfect"), Is.EqualTo(OrtsAssetRef<OrtsImage>.Present(new OrtsImage("images/perfect.png", 1.0))));
            Assert.That(read.Skin.Sounds.Get("typesound"), Is.EqualTo(OrtsAssetRef<string>.Present("sounds/tap.ogg")));
            Assert.That(read.Skin.ExtraEntries["extra/readme.txt"], Is.EqualTo(readme));

            // Stream round-trip (.orts -> .rts -> .orts) works without touching disk.
            using var ortsIn = File.OpenRead(ortsPath);
            using var rtsStream = new MemoryStream();
            Assert.That(OrtsConverter.ConvertOrtsToRts(ortsIn, rtsStream).Succeeded, Is.True);
            rtsStream.Position = 0;
            using var ortsRoundTrip = new MemoryStream();
            Assert.That(OrtsConverter.ConvertRtsToOrts(rtsStream, ortsRoundTrip, "StreamFallback").Succeeded, Is.True);
            ortsRoundTrip.Position = 0;
            var streamRead = OrtsPackage.Read(ortsRoundTrip);
            Assert.That(streamRead.Warnings, Is.Empty);
            Assert.That(streamRead.Skin.Keys.Fill, Is.EqualTo("#223344"));
        }

        [Test]
        public void OrtsToRtsExportWarningsForOrtsOnlyFeatures()
        {
            var skin = new OrtsSkin { Name = "Orts Features" };
            skin.Labels.Size = 24.0;
            skin.Labels.PressedSize = 32.0; // Differs from size + 2 -> warns
            skin.Typing.CurrentGlow = "#FFD86680"; // No .rts field -> warns
            skin.Visual.ShapeType = "triangle_flipped"; // Mapped to "triangle" -> warns
            skin.Judgments.Colors.Marvelous = "#C3B5FF";
            skin.Judgments.Colors.Great = "#7BE495";
            skin.Judgments.Colors.Bad = "#F5A35C";
            skin.Keys.Images[0] = OrtsAssetRef<OrtsImage>.Present(new OrtsImage("images/q.png", 1.5)); // Scale != 1 -> warns
            skin.Keys.Images[1] = OrtsAssetRef<OrtsImage>.Null; // Null suppression -> warns
            skin.Judgments.Images.Set("miss", OrtsAssetRef<OrtsImage>.Null);
            skin.Sounds.Set("combobreak", OrtsAssetRef<string>.Null);
            skin.Hitsounds.Set("soft-hitclap", OrtsAssetRef<string>.Null);
            skin.ExtraEntries["images/q.png"] = ValidPng;

            string ortsPath = Path.Combine(root, "orts-only.orts");
            string rtsPath = Path.Combine(root, "orts-only.rts");
            OrtsPackage.Write(skin, ortsPath);

            var exp = OrtsConverter.ConvertOrtsToRts(ortsPath, rtsPath);
            Assert.That(exp.Succeeded, Is.True);
            Assert.That(exp.Warnings.Any(w => w.Code == "ERR_ORTS_EXPORT_PRESSED_LABEL_SIZE" && w.Path == "labels.pressedSize"), Is.True);
            Assert.That(exp.Warnings.Any(w => w.Code == "ERR_ORTS_EXPORT_TYPING_GLOW_DROPPED" && w.Path == "typing.currentGlow"), Is.True);
            Assert.That(exp.Warnings.Any(w => w.Code == "ERR_ORTS_EXPORT_SHAPE_MAPPED" && w.Path == "visual.shapeType"), Is.True);
            Assert.That(exp.Warnings.Any(w => w.Code == "ERR_ORTS_EXPORT_KEY_IMAGE_SCALE_DROPPED" && w.Path == "keys.images.0"), Is.True);
            Assert.That(exp.Warnings.Count(w => w.Code == "ERR_ORTS_EXPORT_NULL_UNSUPPORTED"), Is.EqualTo(4));

            using var doc = ReadZipJson(rtsPath);
            var rootEl = doc.RootElement;
            var colors = rootEl.GetProperty("colors");
            Assert.That(rootEl.GetProperty("visual").GetProperty("shapeType").GetString(), Is.EqualTo("triangle"));
            Assert.That(rootEl.GetProperty("keys").GetProperty("q").GetString(), Is.EqualTo("images/q.png"));
            Assert.That(rootEl.GetProperty("keys").TryGetProperty("w", out _), Is.False);
            Assert.That(colors.TryGetProperty("holdNote", out _), Is.False);
            Assert.That(colors.TryGetProperty("holdNoteActive", out _), Is.False);
            Assert.That(colors.GetProperty("judgmentMarvelous").GetProperty("r").GetInt32(), Is.EqualTo(0xC3));
            Assert.That(colors.GetProperty("judgment200").GetProperty("r").GetInt32(), Is.EqualTo(0x7B));
            Assert.That(colors.GetProperty("judgment50").GetProperty("r").GetInt32(), Is.EqualTo(0xF5));
        }
    }
}
