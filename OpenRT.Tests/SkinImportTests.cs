using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;
using OpenRT.Formats;
using OpenRT.Framework.Graphics;
using OpenRT.Skinning;

namespace OpenRT.Tests
{
    [TestFixture]
    public class SkinImportTests
    {
        private const string SampleSkinJson = @"{
  ""name"": ""Sample Colors"",
  ""author"": ""Sample Author"",
  ""version"": ""1.0"",
  ""description"": ""bad skin don't use"",
  ""judgments"": {
    ""perfect"": ""blank.png""
  },
  ""colors"": {
    ""label"": ""#1E272E"",
    ""labelSize"": 42,
    ""keyLabelEnabled"": true,
    ""keyLabelPressedColor"": { ""r"": 255, ""g"": 255, ""b"": 255, ""a"": 1 },
    ""keyBorderThickness"": 2,
    ""approachCircle"": ""#FFF8E1"",
    ""approachCircleThickness"": 5,
    ""holdNoteOpacity"": 0.3,
    ""keyColors"": {
      ""q"": ""#FFB3C1"", ""a"": ""#FFB3C1"", ""z"": ""#FFB3C1"",
      ""w"": ""#A2D2FF"", ""s"": ""#A2D2FF"", ""x"": ""#A2D2FF"",
      ""e"": ""#BFFFC7"", ""d"": ""#BFFFC7"", ""c"": ""#BFFFC7"",
      ""r"": ""#48CAE4"", ""f"": ""#48CAE4"", ""v"": ""#48CAE4"",
      ""t"": ""#F4E285"", ""g"": ""#F4E285"", ""b"": ""#F4E285"",
      ""y"": ""#FFC8DD"", ""h"": ""#FFC8DD"", ""n"": ""#FFC8DD"",
      ""u"": ""#BE95FF"", ""j"": ""#BE95FF"", ""m"": ""#BE95FF""
    },
    ""keyPressedColors"": {
      ""q"": ""#FFB3C1"", ""w"": ""#A2D2FF"", ""e"": ""#BFFFC7"",
      ""r"": ""#48CAE4"", ""t"": ""#F4E285"", ""y"": ""#FFC8DD"", ""u"": ""#BE95FF""
    }
  }
}";

        [Test]
        public void TestParseSkinWithPerKeyColors()
        {
            var skin = JsonConvert.DeserializeObject<SkinData>(SampleSkinJson);
            Assert.That(skin, Is.Not.Null);
            Assert.That(skin!.Name, Is.EqualTo("Sample Colors"));
            Assert.That(skin.Author, Is.EqualTo("Sample Author"));

            // Verify typography and properties
            Assert.That(skin.Colors.LabelSize, Is.EqualTo(42f));
            Assert.That(skin.Colors.KeyBorderThickness, Is.EqualTo(2f));
            Assert.That(skin.Colors.HoldNoteOpacity, Is.EqualTo(0.3f));
            Assert.That(skin.Colors.KeyLabelEnabled, Is.True);

            // Verify per-key base colors
            Colour4 colQ = skin.Colors.GetKeyColor("Q");
            Colour4 colW = skin.Colors.GetKeyColor("w");
            Colour4 colE = skin.Colors.GetKeyColor("E");
            Colour4 colR = skin.Colors.GetKeyColor("r");
            Colour4 colT = skin.Colors.GetKeyColor("T");
            Colour4 colY = skin.Colors.GetKeyColor("y");
            Colour4 colU = skin.Colors.GetKeyColor("U");

            Assert.That(colQ, Is.EqualTo(Colour4.FromHex("#FFB3C1")));
            Assert.That(colW, Is.EqualTo(Colour4.FromHex("#A2D2FF")));
            Assert.That(colE, Is.EqualTo(Colour4.FromHex("#BFFFC7")));
            Assert.That(colR, Is.EqualTo(Colour4.FromHex("#48CAE4")));
            Assert.That(colT, Is.EqualTo(Colour4.FromHex("#F4E285")));
            Assert.That(colY, Is.EqualTo(Colour4.FromHex("#FFC8DD")));
            Assert.That(colU, Is.EqualTo(Colour4.FromHex("#BE95FF")));

            // Unmapped key falls back to KeyDefault
            Colour4 colSpace = skin.Colors.GetKeyColor("SPACE");
            Assert.That(colSpace, Is.EqualTo(skin.Colors.KeyDefault));
        }

        [Test]
        public void TestRgbaObjectColorParsing()
        {
            var skin = JsonConvert.DeserializeObject<SkinData>(SampleSkinJson);
            Assert.That(skin, Is.Not.Null);

            Colour4 pressedLabelCol = skin!.Colors.GetKeyLabelColor("Q", isPressed: true);
            Assert.That(pressedLabelCol.R, Is.EqualTo(1.0f).Within(0.01f));
            Assert.That(pressedLabelCol.G, Is.EqualTo(1.0f).Within(0.01f));
            Assert.That(pressedLabelCol.B, Is.EqualTo(1.0f).Within(0.01f));
            Assert.That(pressedLabelCol.A, Is.EqualTo(1.0f).Within(0.01f));

            Colour4 idleLabelCol = skin.Colors.GetKeyLabelColor("Q", isPressed: false);
            Assert.That(idleLabelCol, Is.EqualTo(Colour4.FromHex("#1E272E")));
        }

        [Test]
        public void TestSkinManagerImportArchive()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "OpenRTSkinTest_" + Path.GetRandomFileName());
            string skinsDir = Path.Combine(tempDir, "Skins");
            Directory.CreateDirectory(skinsDir);

            string zipPath = Path.Combine(tempDir, "test-skin.zip");
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry("skin.json");
                using var writer = new StreamWriter(entry.Open());
                writer.Write(SampleSkinJson);
            }

            try
            {
                var manager = new SkinManager(skinsDir);
                bool imported = manager.ImportSkin(zipPath);
                Assert.That(imported, Is.True);
                Assert.That(manager.AvailableSkinNames, Contains.Item("Sample Colors"));

                manager.SelectSkin("Sample Colors");
                Assert.That(manager.CurrentSkin.Value.Name, Is.EqualTo("Sample Colors"));
                Assert.That(manager.CurrentSkin.Value.Colors.GetKeyColor("q"), Is.EqualTo(Colour4.FromHex("#FFB3C1")));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, true);
            }
        }

        [TestCase("""{ "creator": "Invented Maker" }""", "Invented Maker")]
        [TestCase("""{ "creator": "Invented Maker", "author": "Other Maker" }""", "Other Maker")]
        [TestCase("""{ "author": "Other Maker", "creator": "Invented Maker" }""", "Other Maker")]
        [TestCase("""{ }""", "OpenRT")]
        public void ASkinsCreatorIsItsAuthorWhenItNamesNoOther(string json, string author)
        {
            Assert.That(JsonConvert.DeserializeObject<SkinData>(json)!.Author, Is.EqualTo(author));
        }

        [Test]
        public void AnExportedSkinUsesTheNamesRhythmTyperReads()
        {
            var document = Newtonsoft.Json.Linq.JObject.Parse(
                """{ "name": "Names", "author": "Invented Maker", "colors": {}, "keys": { "a": "old-a.png", "space": "space.png", "key-b": "b.png", "b": "old-b.png", "key-down-all": "down.png" } }""");
            var skin = document.ToObject<SkinData>()!;

            var export = SkinFile.ExportDocument(document, skin, new[] { "a" });

            var keys = (Newtonsoft.Json.Linq.JObject)export["keys"]!;
            Assert.That(keys.Properties().Select(p => $"{p.Name}={(string?)p.Value}"), Is.EquivalentTo(new[]
            {
                "key-a=old-a.png", "key-space=space.png", "key-b=b.png", "b=old-b.png", "key-down-all=down.png",
            }));
            Assert.That((string?)export["creator"], Is.EqualTo("Invented Maker"));
            Assert.That(SkinFile.ReferencedFiles(export.ToObject<SkinData>()!), Is.EquivalentTo(SkinFile.ReferencedFiles(skin)));
            Assert.That(document["creator"], Is.Null, "the skin's own file is not changed");
        }

        [Test]
        public void TestSkinArchiveEntryOutsideItsFolderIsRejected()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "OpenRTSkinTest_" + Path.GetRandomFileName());
            string skinsDir = Path.Combine(tempDir, "Skins");
            Directory.CreateDirectory(skinsDir);

            string zipPath = Path.Combine(tempDir, "evil-skin.rts");
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(zip.CreateEntry("skin.json").Open())) writer.Write(SampleSkinJson);
                using (var writer = new StreamWriter(zip.CreateEntry("../../escaped.txt").Open())) writer.Write("x");
            }

            try
            {
                var manager = new SkinManager(skinsDir);
                Assert.That(manager.ImportSkin(zipPath), Is.False);
                Assert.That(File.Exists(Path.Combine(tempDir, "escaped.txt")), Is.False);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, true);
            }
        }

        private static void AssertColour(Colour4 actual, Colour4 expected)
        {
            Assert.That(actual.R, Is.EqualTo(expected.R).Within(1e-3));
            Assert.That(actual.G, Is.EqualTo(expected.G).Within(1e-3));
            Assert.That(actual.B, Is.EqualTo(expected.B).Within(1e-3));
            Assert.That(actual.A, Is.EqualTo(expected.A).Within(1e-3));
        }

        private static void WriteOrtsPackage(string path, params (string Name, string Content)[] entries)
        {
            using var archive = PackageArchive.Create();
            foreach (var (name, content) in entries)
                archive.SetText(name, content);
            archive.Save(path);
        }

        [Test]
        [NonParallelizable]
        public void TestDiscoverSkinsLoadsValidOrtsLogsWarningsAndSkipsCorrupt()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "OpenRTSkinTest_" + Path.GetRandomFileName());
            string skinsDir = Path.Combine(tempDir, "Skins");
            Directory.CreateDirectory(skinsDir);

            OrtsPackage.Write(new OrtsSkin { Name = "Valid Orts", Author = "Tester" }, Path.Combine(skinsDir, "valid.orts"));
            WriteOrtsPackage(
                Path.Combine(skinsDir, "warn.orts"),
                ("skin.json", """{ "version": [1, 0], "name": "Warn Orts", "accent": "not-a-color", "keys": { "borderWidth": 999 } }"""));
            File.WriteAllText(Path.Combine(skinsDir, "corrupt.orts"), "not a zip archive");
            WriteOrtsPackage(
                Path.Combine(skinsDir, "v2.orts"),
                ("skin.json", """{ "version": [2, 0], "name": "Future Orts" }"""));

            var originalOut = Console.Out;
            using var captured = new StringWriter();
            try
            {
                Console.SetOut(captured);
                var manager = new SkinManager(skinsDir);
                Console.SetOut(originalOut);

                Assert.That(manager.AvailableSkinNames, Contains.Item("Valid Orts"));
                Assert.That(manager.AvailableSkinNames, Contains.Item("Warn Orts"));
                Assert.That(manager.AvailableSkinNames, Does.Not.Contain("Future Orts"));
                Assert.That(manager.AvailableSkinNames, Does.Not.Contain("corrupt"));

                manager.SelectSkin("Warn Orts");
                Assert.That(manager.CurrentSkin.Value.Name, Is.EqualTo("Warn Orts"));
                Assert.That(manager.CurrentSkin.Value.Colors.UsesOrtsKeyLook, Is.True);

                string logs = captured.ToString();
                Assert.That(logs, Does.Contain("[WARN]").And.Contain("warn.orts"));
                Assert.That(logs, Does.Contain("ERR_ORTS_LOAD_FAILED").And.Contain("corrupt.orts").And.Contain("v2.orts"));
            }
            finally
            {
                Console.SetOut(originalOut);
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, true);
            }
        }

        [Test]
        public void TestSkinManagerImportAndTryImportOrtsSafely()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "OpenRTSkinTest_" + Path.GetRandomFileName());
            string skinsDir = Path.Combine(tempDir, "Skins");
            string dropA = Path.Combine(tempDir, "a");
            string dropB = Path.Combine(tempDir, "b");
            Directory.CreateDirectory(skinsDir);
            Directory.CreateDirectory(dropA);
            Directory.CreateDirectory(dropB);

            string firstSource = Path.Combine(dropA, "pack.orts");
            var firstSkin = new OrtsSkin { Name = "First Orts", Author = "Tester" };
            firstSkin.Labels.Size = 26.0;
            OrtsPackage.Write(firstSkin, firstSource);

            string secondSource = Path.Combine(dropB, "pack.orts");
            OrtsPackage.Write(new OrtsSkin { Name = "Second Orts", Author = "Tester" }, secondSource);

            string missingManifest = Path.Combine(tempDir, "missing.orts");
            WriteOrtsPackage(missingManifest, ("note.txt", "no skin.json"));
            string badVersion = Path.Combine(tempDir, "v2.orts");
            WriteOrtsPackage(badVersion, ("skin.json", """{ "version": [2, 0], "name": "Too New" }"""));

            try
            {
                var manager = new SkinManager(skinsDir);

                bool imported = manager.TryImportSkin(firstSource, replace: false, out string? storedPath, select: true);
                string expectedPath = Path.GetFullPath(Path.Combine(skinsDir, "pack.orts"));
                Assert.That(imported, Is.True);
                Assert.That(storedPath, Is.EqualTo(expectedPath));
                Assert.That(File.Exists(expectedPath), Is.True);
                Assert.That(Directory.Exists(Path.Combine(skinsDir, "pack")), Is.False, ".orts stays an archive rather than extracting into Skins/");
                Assert.That(File.ReadAllBytes(expectedPath), Is.EqualTo(File.ReadAllBytes(firstSource)));
                Assert.That(Directory.GetFiles(skinsDir, "*.part"), Is.Empty);
                Assert.That(manager.CurrentSkin.Value.Name, Is.EqualTo("First Orts"));
                Assert.That(manager.KeyLabelSize.Value, Is.EqualTo(26f));

                // Without replace, an existing archive of the same filename is kept intact rather than clobbered.
                Assert.That(manager.ImportSkin(secondSource, replace: false, select: false), Is.True);
                Assert.That(File.ReadAllBytes(expectedPath), Is.EqualTo(File.ReadAllBytes(firstSource)));
                Assert.That(manager.AvailableSkinNames, Does.Not.Contain("Second Orts"));

                // With replace: true, the archive is overwritten and select: true activates the new skin.
                Assert.That(manager.ImportSkin(secondSource, replace: true, select: true), Is.True);
                Assert.That(File.ReadAllBytes(expectedPath), Is.EqualTo(File.ReadAllBytes(secondSource)));
                Assert.That(manager.CurrentSkin.Value.Name, Is.EqualTo("Second Orts"));

                // Fatally invalid .orts archives are rejected and never copied into Skins/.
                Assert.That(manager.TryImportSkin(missingManifest, replace: false, out string? rejectedPath, select: true), Is.False);
                Assert.That(rejectedPath, Is.Null);
                Assert.That(manager.ImportSkin(badVersion, replace: false, select: true), Is.False);
                Assert.That(File.Exists(Path.Combine(skinsDir, "missing.orts")), Is.False);
                Assert.That(File.Exists(Path.Combine(skinsDir, "v2.orts")), Is.False);
                Assert.That(manager.CurrentSkin.Value.Name, Is.EqualTo("Second Orts"));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, true);
            }
        }

        [Test]
        public void TestExportOrtsWritesValidArchiveThatRoundTrips()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "OpenRTSkinTest_" + Path.GetRandomFileName());
            string exportsDir = Path.Combine(tempDir, "Exports");
            string skinFolder = Path.Combine(tempDir, "FolderSkin");
            Directory.CreateDirectory(skinFolder);

            try
            {
                byte qKey = FormatKeys.FromRhythmTyper("q");
                var sourceOrts = new OrtsSkin { Name = "Round Trip Orts", Author = "Tester", Description = "Export check" };
                sourceOrts.Keys.Fill = "#112233";
                sourceOrts.Keys.PressedFill = "#445566";
                sourceOrts.Keys.Fills[qKey] = "#FF00AA";
                sourceOrts.Keys.Fills[FormatKeys.SpaceKey] = "#00FFAA";
                sourceOrts.Labels.Size = 22.0;
                sourceOrts.Labels.PressedSize = 28.0;
                sourceOrts.Labels.Color = "#EEEEEE";
                sourceOrts.Labels.PressedColor = "#111111";
                sourceOrts.Visual.ShapeType = "hexagon";

                SkinData inMemorySkin = OrtsPackage.ToSkinData(sourceOrts);
                SkinExportResult memoryExport = SkinFile.ExportOrts(inMemorySkin, exportsDir);

                Assert.That(memoryExport.Error, Is.Null);
                Assert.That(memoryExport.Path, Is.EqualTo(Path.Combine(exportsDir, "Round Trip Orts.orts")));
                Assert.That(File.Exists(memoryExport.Path!), Is.True);

                OrtsReadResult memoryRoundTrip = OrtsPackage.Read(memoryExport.Path!);
                Assert.That(memoryRoundTrip.Warnings, Is.Empty);
                Assert.That(memoryRoundTrip.Skin.Name, Is.EqualTo("Round Trip Orts"));
                Assert.That(memoryRoundTrip.Skin.Author, Is.EqualTo("Tester"));
                Assert.That(memoryRoundTrip.Skin.Keys.Fill, Is.EqualTo("#112233"));
                Assert.That(memoryRoundTrip.Skin.Keys.PressedFill, Is.EqualTo("#445566"));
                Assert.That(memoryRoundTrip.Skin.Keys.Fills[qKey], Is.EqualTo("#FF00AA"));
                Assert.That(memoryRoundTrip.Skin.Keys.Fills[FormatKeys.SpaceKey], Is.EqualTo("#00FFAA"));
                Assert.That(memoryRoundTrip.Skin.Labels.Size, Is.EqualTo(22.0));
                Assert.That(memoryRoundTrip.Skin.Labels.PressedSize, Is.EqualTo(28.0));
                Assert.That(memoryRoundTrip.Skin.Visual.ShapeType, Is.EqualTo("hexagon"));

                // Folder-backed export converts skin.json and preserves referenced audio assets.
                File.WriteAllText(
                    Path.Combine(skinFolder, SkinFile.FileName),
                    """{ "name": "Folder Export", "sounds": { "hitsound": "hit.wav" }, "colors": { "keyColor": "#102030" } }""");
                byte[] wavHeader = { (byte)'R', (byte)'I', (byte)'F', (byte)'F', 4, 0, 0, 0, (byte)'W', (byte)'A', (byte)'V', (byte)'E' };
                File.WriteAllBytes(Path.Combine(skinFolder, "hit.wav"), wavHeader);
                var folderSkinData = new SkinData { Name = "Folder Export" };

                SkinExportResult folderExport = SkinFile.ExportOrts(skinFolder, folderSkinData, exportsDir);
                Assert.That(folderExport.Error, Is.Null);
                OrtsReadResult folderRoundTrip = OrtsPackage.Read(folderExport.Path!);
                Assert.That(folderRoundTrip.Warnings, Is.Empty);
                Assert.That(folderRoundTrip.Skin.Name, Is.EqualTo("Folder Export"));
                Assert.That(folderRoundTrip.Skin.Keys.Fill, Is.EqualTo("#102030"));
                Assert.That(folderRoundTrip.Skin.Sounds.Get("hitsound").Value, Is.EqualTo("hit.wav"));
                Assert.That(folderRoundTrip.Skin.ExtraEntries["hit.wav"], Is.EqualTo(wavHeader));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, true);
            }
        }

        [Test]
        public void TestOrtsNoteColoursPerKeyOverridesAndLabels()
        {
            byte qKey = FormatKeys.FromRhythmTyper("q");
            var orts = new OrtsSkin { Name = "Orts Look" };
            orts.Keys.Fill = "#102030";
            orts.Keys.PressedFill = "#304050";
            orts.Keys.Border = "#405060";
            orts.Keys.BorderWidth = 3.5;
            orts.Keys.Fills[qKey] = "#AA0000";
            orts.Keys.PressedFills[qKey] = "#FF0000";
            orts.Keys.Borders[qKey] = "#00AA00";
            orts.Keys.Fills[FormatKeys.SpaceKey] = "#0011AA";
            orts.Keys.PressedFills[FormatKeys.SpaceKey] = "#0022FF";
            orts.Keys.Borders[FormatKeys.SpaceKey] = "#11CCDD";
            orts.Labels.Size = 20.0;
            orts.Labels.PressedSize = 27.0;
            orts.Labels.Color = "#EEEEEE";
            orts.Labels.PressedColor = "#111111";
            orts.Labels.Colors[qKey] = "#FFFF00";
            orts.Labels.Colors[FormatKeys.SpaceKey] = "#00FFFF";

            SkinData skin = OrtsPackage.ToSkinData(orts);
            Assert.That(skin.Colors.UsesOrtsKeyLook, Is.True);
            Assert.That(NoteColours.HasPressedLook(skin.Colors), Is.True);
            Assert.That(NoteColours.LabelSizeOf(skin), Is.EqualTo(20f));

            // Unoverridden key uses base colours, KeyLabelPressedColor, and explicit KeyLabelPressedSize.
            KeyLook wRest = NoteColours.KeyFor(skin, "w", pressed: false)!.Value;
            KeyLook wPressed = NoteColours.KeyFor(skin, "w", pressed: true)!.Value;
            AssertColour(wRest.Fill, Colour4.FromHex("#102030"));
            AssertColour(wRest.Border, Colour4.FromHex("#405060"));
            Assert.That(wRest.BorderWidth, Is.EqualTo(3.5f));
            AssertColour(wRest.Label, Colour4.FromHex("#EEEEEE"));
            Assert.That(wRest.LabelSize, Is.EqualTo(20f));
            AssertColour(wPressed.Fill, Colour4.FromHex("#304050"));
            AssertColour(wPressed.Label, Colour4.FromHex("#111111"));
            Assert.That(wPressed.LabelSize, Is.EqualTo(27f));
            Assert.That(NoteColours.KeyFor(skin, "w", pressed: true, labelSize: 30f)!.Value.LabelSize, Is.EqualTo(37f));

            // Per-key overrides beat base colours on letter and space (" " and "space").
            KeyLook qRest = NoteColours.KeyFor(skin, "q", pressed: false)!.Value;
            KeyLook qPressed = NoteColours.KeyFor(skin, "q", pressed: true)!.Value;
            AssertColour(qRest.Fill, Colour4.FromHex("#AA0000"));
            AssertColour(qPressed.Fill, Colour4.FromHex("#FF0000"));
            AssertColour(qRest.Border, Colour4.FromHex("#00AA00"));
            AssertColour(qRest.Label, Colour4.FromHex("#FFFF00"));
            AssertColour(qPressed.Label, Colour4.FromHex("#FFFF00"));

            foreach (string spaceKey in new[] { " ", "space" })
            {
                KeyLook spRest = NoteColours.KeyFor(skin, spaceKey, pressed: false)!.Value;
                KeyLook spPressed = NoteColours.KeyFor(skin, spaceKey, pressed: true)!.Value;
                AssertColour(spRest.Fill, Colour4.FromHex("#0011AA"));
                AssertColour(spPressed.Fill, Colour4.FromHex("#0022FF"));
                AssertColour(spRest.Border, Colour4.FromHex("#11CCDD"));
                AssertColour(spRest.Label, Colour4.FromHex("#00FFFF"));
            }

            // Omitting KeyLabelPressedSize falls back to rest size + 2 px.
            skin.Colors.KeyLabelPressedSize = null;
            Assert.That(NoteColours.KeyFor(skin, "w", pressed: true)!.Value.LabelSize, Is.EqualTo(22f));
        }

        [Test]
        public void TestOrtsNoteColoursTransparentPressedFillSuppressesPressedLookAndGlow()
        {
            byte qKey = FormatKeys.FromRhythmTyper("q");
            var translucent = new OrtsSkin { Name = "Translucent Press" };
            translucent.Keys.Fill = "#102030";
            translucent.Keys.PressedFill = "#FF000080";
            SkinData translucentSkin = OrtsPackage.ToSkinData(translucent);

            Assert.That(NoteColours.HasPressedLook(translucentSkin.Colors), Is.True);
            KeyGlow glow = NoteColours.PressGlow(translucentSkin, 40f)!.Value;
            Colour4 expectedGlow = Colour4.FromHex("#FF000080");
            AssertColour(glow.Colour, expectedGlow);
            Assert.That(glow.BlurPx, Is.EqualTo(75f * expectedGlow.A * 0.4f).Within(1e-3));
            Assert.That(NoteColours.PressGlow(translucentSkin, 0f), Is.Null);

            var suppressed = new OrtsSkin { Name = "No Press Look" };
            suppressed.Keys.Fill = "#102030";
            suppressed.Keys.PressedFill = "#3B82F600";
            suppressed.Keys.Fills[qKey] = "#AA0000";
            suppressed.Keys.PressedFills[qKey] = "#FF0000";
            suppressed.Labels.Size = 20.0;
            suppressed.Labels.PressedSize = 28.0;
            suppressed.Labels.Color = "#EEEEEE";
            suppressed.Labels.PressedColor = "#111111";

            SkinData suppressedSkin = OrtsPackage.ToSkinData(suppressed);
            Assert.That(suppressedSkin.Colors.UsesOrtsKeyLook, Is.True);
            Assert.That(NoteColours.HasPressedLook(suppressedSkin.Colors), Is.False);
            Assert.That(NoteColours.PressGlow(suppressedSkin, 100f), Is.Null);

            Assert.That(NoteColours.KeyFor(suppressedSkin, "q", pressed: true), Is.EqualTo(NoteColours.KeyFor(suppressedSkin, "q", pressed: false)));
            Assert.That(NoteColours.KeyFor(suppressedSkin, "w", pressed: true), Is.EqualTo(NoteColours.KeyFor(suppressedSkin, "w", pressed: false)));
        }
    }
}
