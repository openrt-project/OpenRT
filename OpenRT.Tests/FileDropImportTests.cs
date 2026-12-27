using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;
using OpenRT.Localization;
using OpenRT.Storage;
using OpenRT.UI.Screens;

namespace OpenRT.Tests
{
    [TestFixture]
    public class FileDropImportTests
    {
        private string root = "";
        private string charts = "";
        private string skins = "";
        private string drops = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-drop-" + Guid.NewGuid().ToString("N"));
            charts = Path.Combine(root, "Beatmaps");
            skins = Path.Combine(root, "Skins");
            drops = Path.Combine(root, "Downloads");
            Directory.CreateDirectory(drops);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }

        private static string WriteZip(string path, params (string Name, string Content)[] entries)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (var (name, content) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(content);
            }
            return path;
        }

        private static string WriteChart(string path, string mapsetId = "set1", string title = "Song") => WriteZip(path,
            ("meta.json", "{ 'mapsetId': '" + mapsetId + "', 'songName': '" + title + "', 'audioFile': 'audio.mp3', " +
                          "'difficulties': [ { 'name': 'Hard', 'filename': 'song-Hard.rtm.json' } ] }"),
            ("song-Hard.rtm.json", "{ 'name': 'Hard', 'overallDifficulty': 7, 'notes': [ { 'key': 'a', 'time': 1000, 'type': 'tap' } ] }"),
            ("audio.mp3", "not really audio"));

        private static string WriteSkin(string path) => WriteZip(path, ("skin.json", "{ 'name': 'Dropped' }"));

        [Test]
        public void ADroppedChartIsCopiedIntoTheChartFolder()
        {
            string source = WriteChart(Path.Combine(drops, "song.rtm"), mapsetId: "abc");

            var result = FileDropImport.Import(new[] { source }, charts, skins).Single();

            Assert.That(result.Outcome, Is.EqualTo(DropOutcome.Added));
            Assert.That(result.Kind, Is.EqualTo(DropKind.Chart));
            Assert.That(result.MapsetId, Is.EqualTo("abc"));
            Assert.That(result.Destination, Is.EqualTo(Path.GetFullPath(Path.Combine(charts, "song.rtm"))));
            Assert.That(File.ReadAllBytes(result.Destination!), Is.EqualTo(File.ReadAllBytes(source)));
            Assert.That(Directory.GetFiles(charts, "*.part"), Is.Empty, "the temporary copy is renamed into place");
        }

        [Test]
        public void TheSameFileDroppedAgainIsNotCopiedTwice()
        {
            string source = WriteChart(Path.Combine(drops, "song.rtm"));
            FileDropImport.Import(new[] { source }, charts, skins);

            var again = FileDropImport.Import(new[] { source }, charts, skins).Single();
            var fromLibrary = FileDropImport.Import(new[] { Path.Combine(charts, "song.rtm") }, charts, skins).Single();

            Assert.That(again.Outcome, Is.EqualTo(DropOutcome.AlreadyPresent));
            Assert.That(fromLibrary.Outcome, Is.EqualTo(DropOutcome.AlreadyPresent), "a chart dropped from the chart folder itself");
            Assert.That(again.Destination, Is.Not.Null, "the game can still select a chart it already has");
        }

        [Test]
        public void ANewerFileReplacesTheChartButAnOlderOneDoesNot()
        {
            string installed = WriteChart(Path.Combine(charts, "song.rtm"), title: "Installed");
            File.SetLastWriteTimeUtc(installed, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

            string older = WriteChart(Path.Combine(drops, "old", "song.rtm"), title: "Older");
            File.SetLastWriteTimeUtc(older, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            Assert.That(FileDropImport.Import(new[] { older }, charts, skins).Single().Outcome, Is.EqualTo(DropOutcome.AlreadyPresent));
            Assert.That(RtmParser.ReadArchive(installed)!.Meta.SongName, Is.EqualTo("Installed"));

            string newer = WriteChart(Path.Combine(drops, "new", "song.rtm"), title: "Newer");
            File.SetLastWriteTimeUtc(newer, new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc));
            Assert.That(FileDropImport.Import(new[] { newer }, charts, skins).Single().Outcome, Is.EqualTo(DropOutcome.Replaced));
            Assert.That(RtmParser.ReadArchive(installed)!.Meta.SongName, Is.EqualTo("Newer"));
            Assert.That(File.GetLastWriteTimeUtc(installed), Is.EqualTo(File.GetLastWriteTimeUtc(newer)), "the copy keeps the dropped file's time");
        }

        [Test]
        public void ADifferentChartWithTheSameFileNameIsKeptBesideTheInstalledOne()
        {
            string installed = WriteChart(Path.Combine(charts, "song.rtm"), mapsetId: "first", title: "First");
            File.SetLastWriteTimeUtc(installed, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            string other = WriteChart(Path.Combine(drops, "song.rtm"), mapsetId: "second", title: "Second");

            var result = FileDropImport.Import(new[] { other }, charts, skins).Single();

            Assert.That(result.Outcome, Is.EqualTo(DropOutcome.Added));
            Assert.That(Path.GetFileName(result.Destination), Is.EqualTo("song (2).rtm"));
            Assert.That(RtmParser.ReadArchive(installed)!.Meta.SongName, Is.EqualTo("First"), "the installed chart is untouched");
        }

        [Test]
        public void ADroppedFolderBringsItsChartsAndSkinsButNotItsSubfolders()
        {
            string folder = Path.Combine(drops, "pack");
            WriteChart(Path.Combine(folder, "a.rtm"), mapsetId: "a");
            WriteChart(Path.Combine(folder, "b.RTM"), mapsetId: "b");
            WriteSkin(Path.Combine(folder, "look.rts"));
            File.WriteAllText(Path.Combine(folder, "notes.txt"), "ignored");
            WriteChart(Path.Combine(folder, "nested", "c.rtm"), mapsetId: "c");

            var results = FileDropImport.Import(new[] { folder }, charts, skins);

            Assert.That(results.Select(r => (Path.GetFileName(r.Source), r.Kind, r.Outcome)), Is.EquivalentTo(new[]
            {
                ("a.rtm", DropKind.Chart, DropOutcome.Added),
                ("b.RTM", DropKind.Chart, DropOutcome.Added),
                ("look.rts", DropKind.Skin, DropOutcome.Added)
            }));
            Assert.That(File.Exists(Path.Combine(skins, "look.rts")));
        }

        [Test]
        public void FilesThatAreNotChartsOrSkinsAreReported()
        {
            string brokenChart = Path.Combine(drops, "broken.rtm");
            File.WriteAllText(brokenChart, "not a zip");
            string skinInFolder = WriteZip(Path.Combine(drops, "wrapped.rts"), ("wrapped/skin.json", "{}"));
            string text = Path.Combine(drops, "readme.txt");
            File.WriteAllText(text, "hello");
            string emptyFolder = Directory.CreateDirectory(Path.Combine(drops, "empty")).FullName;

            var results = FileDropImport.Import(new[] { brokenChart, skinInFolder, text, emptyFolder }, charts, skins);

            Assert.That(results.Select(r => r.Outcome), Is.EqualTo(new[] { DropOutcome.Unreadable, DropOutcome.Unreadable, DropOutcome.Unsupported, DropOutcome.Unsupported }));
            Assert.That(results[1].Error, Is.EqualTo(new DropReason(DropFault.SkinFileMisplaced)));
            Assert.That(DropImportWords.Refusal(results[1]), Is.EqualTo(Texts.Import.FailureLine("wrapped.rts", Texts.Import.DroppedSkinFileMisplaced())));
            Assert.That(Directory.Exists(charts) ? Directory.GetFiles(charts) : Array.Empty<string>(), Is.Empty, "nothing unreadable is copied");
        }

        private const string ManiaHead = "osu file format v14\n[General]\nAudioFilename: song.mp3\n";

        private const string ManiaTail = "[Difficulty]\nCircleSize:4\n[TimingPoints]\n0,500,4,2,0,100,1,0\n[HitObjects]\n64,192,1000,1,0,0:0:0:0:\n";

        [Test]
        public void AnOsuPackageThatIsTooLargeSaysSo()
        {
            string tempos = string.Concat(Enumerable.Repeat("0,9\n", OrtmPackage.MaxTimingPoints + 1));
            string large = WriteZip(Path.Combine(drops, "large.osz"),
                ("a.osu", ManiaHead + "Mode: 3\n" + ManiaTail + "[TimingPoints]\n" + tempos), ("song.mp3", "not really audio"));

            var result = FileDropImport.Import(new[] { large }, charts, skins).Single();

            Assert.That(result.Error, Is.EqualTo(new DropReason(DropFault.TooLarge, "large.osz", "ERR_IMPORT_CHART_TOO_LARGE")));
            Assert.That(DropImportWords.Reason(result.Error!), Is.EqualTo("ERR_IMPORT_CHART_TOO_LARGE: " + Texts.Import.DroppedTooLarge()));
        }

        [Test]
        public void ADifficultyNameTooLongForAPackageLeavesTheOtherCharts()
        {
            // 22,000 characters of three bytes each, over the 65,536 bytes of a text.
            string named = ManiaHead + "Mode: 3\n[Metadata]\nVersion:" + new string('\u6b4c', 22_000) + "\n" + ManiaTail;
            string source = WriteZip(Path.Combine(drops, "named.osz"),
                ("a.osu", named), ("b.osu", ManiaHead + "Mode: 3\n" + ManiaTail), ("song.mp3", "not really audio"));

            var result = FileDropImport.Import(new[] { source }, charts, skins).Single();

            Assert.That(result.Outcome, Is.EqualTo(DropOutcome.Added), result.Error?.Detail);
            Assert.That(RtmParser.ReadArchive(result.Destination!)!.Difficulties, Has.Count.EqualTo(1));
        }

        [TestCase("large.osz")]
        [TestCase("large.rtm")]
        [TestCase("large.rts")]
        [TestCase("large.orts")]
        [TestCase("large.ortb")]
        public void ADroppedFileThatRunsOutOfMemoryLeavesTheOthersToArrive(string name)
        {
            string large = Path.Combine(drops, name);
            switch (Path.GetExtension(name))
            {
                case ".osz": WriteZip(large, ("a.osu", ManiaHead + "Mode: 3\n" + ManiaTail), ("song.mp3", "not really audio")); break;
                case ".rtm": WriteChart(large, mapsetId: "large"); break;
                case ".rts": WriteSkin(large); break;
                case ".orts": OrtsPackage.Write(new OrtsSkin { Name = "Large", Author = "Tester" }, large); break;
                default: OrtbPackage.Write(large, new OrtbStoryboard { Name = "Large" }); break;
            }
            string small = WriteChart(Path.Combine(drops, "small.rtm"));
            string storyboards = Path.Combine(root, "Storyboards");
            var temporaries = new System.Collections.Generic.List<string>();

            var results = FileDropImport.Import(new[] { large, small }, charts, skins, storyboards, null, written: temporary =>
            {
                Assert.That(File.Exists(temporary), Is.True);
                temporaries.Add(temporary);
                if (temporaries.Count == 1) throw new OutOfMemoryException();
            });

            Assert.That(results.Select(result => result.Outcome), Is.EqualTo(new[] { DropOutcome.Unreadable, DropOutcome.Added }));
            Assert.That(results[0].Error, Is.EqualTo(new DropReason(DropFault.TooLarge)));
            Assert.That(temporaries, Has.Count.EqualTo(2));
            Assert.That(temporaries.Where(File.Exists), Is.Empty);
        }

        [Test]
        public void ARefusedOsuPackageSaysWhyAfterTheImportersCode()
        {
            string nothing = WriteZip(Path.Combine(drops, "empty.osz"), ("readme.txt", "no chart"));
            string otherGame = WriteZip(Path.Combine(drops, "other.osz"), ("a.osu", ManiaHead + "Mode: 0\n" + ManiaTail));
            string silent = WriteZip(Path.Combine(drops, "silent.osz"), ("a.osu", ManiaHead + "Mode: 3\n" + ManiaTail));

            var results = FileDropImport.Import(new[] { nothing, otherGame, silent }, charts, skins);

            // The importer's English message reads like the game's words, so only the reason shows which one was chosen.
            Assert.That(results.Select(r => r.Error), Is.EqualTo(new[]
            {
                new DropReason(DropFault.OszEmpty, "empty.osz", "ERR_IMPORT_NO_SUPPORTED_CHARTS"),
                new DropReason(DropFault.OszOtherModes, "other.osz", "ERR_IMPORT_NO_SUPPORTED_CHARTS"),
                new DropReason(DropFault.OszAudioMissing, "song.mp3", "ERR_IMPORT_AUDIO_MISSING")
            }));
            Assert.That(results.Select(r => DropImportWords.Reason(r.Error!)), Is.EqualTo(new[]
            {
                "ERR_IMPORT_NO_SUPPORTED_CHARTS: " + Texts.Import.DroppedOszEmpty("empty.osz"),
                "ERR_IMPORT_NO_SUPPORTED_CHARTS: " + Texts.Import.DroppedOszOtherModes("other.osz"),
                "ERR_IMPORT_AUDIO_MISSING: " + Texts.Import.DroppedOszAudioMissing("song.mp3")
            }));
        }

        [Test]
        public void EveryFaultHasWords()
        {
            foreach (var fault in Enum.GetValues<DropFault>())
                Assert.That(DropImportWords.Reason(new DropReason(fault, "x")),
                    Is.Not.Empty.And.Not.StartWith(TextSet.OpenMark.ToString()), fault.ToString());
        }

        [Test]
        public void TheSummaryCountsWhatHappened()
        {
            var results = new[]
            {
                new DroppedFile("a.rtm", DropKind.Chart, DropOutcome.Added),
                new DroppedFile("b.rtm", DropKind.Chart, DropOutcome.Added),
                new DroppedFile("c.rtm", DropKind.Chart, DropOutcome.AlreadyPresent),
                new DroppedFile("d.rts", DropKind.Skin, DropOutcome.Replaced),
                new DroppedFile("e.txt", DropKind.Other, DropOutcome.Unsupported)
            };

            Assert.That(DropImportWords.Summary(results), Is.EqualTo(string.Join(", ", Texts.Import.SummaryChartsAdded(2),
                Texts.Import.SummaryChartsPresent(1), Texts.Import.SummarySkinsUpdated(1), Texts.Import.SummaryRefusedCount(1))));
            Assert.That(DropImportWords.Summary(Array.Empty<DroppedFile>()), Is.Empty);
        }

        [Test]
        public void ADroppedOrtsSkinIsIdentifiedAsASkinAndInstalledIntoSkins()
        {
            string source = Path.Combine(drops, "neon.orts");
            OrtsPackage.Write(new OrtsSkin { Name = "Neon Orts", Author = "Tester" }, source);

            var result = FileDropImport.Import(new[] { source }, charts, skins).Single();

            Assert.That(result.Kind, Is.EqualTo(DropKind.Skin));
            Assert.That(result.Outcome, Is.EqualTo(DropOutcome.Added));
            Assert.That(result.Error, Is.Null);
            Assert.That(result.Destination, Is.EqualTo(Path.GetFullPath(Path.Combine(skins, "neon.orts"))));
            Assert.That(File.ReadAllBytes(result.Destination!), Is.EqualTo(File.ReadAllBytes(source)));
            Assert.That(Directory.GetFiles(skins, "*.part"), Is.Empty);
            Assert.That(DropImportWords.Summary(new[] { result }), Is.EqualTo(Texts.Import.SummarySkinsAdded(1)));

            // Case-insensitive .ORTS inside a dropped folder and missing .orts files both resolve as DropKind.Skin.
            string folder = Path.Combine(drops, "pack");
            string upper = Path.Combine(folder, "UPPER.ORTS");
            Directory.CreateDirectory(folder);
            OrtsPackage.Write(new OrtsSkin { Name = "Upper Orts" }, upper);
            string missing = Path.Combine(drops, "missing.orts");

            var folderResult = FileDropImport.Import(new[] { folder }, charts, skins).Single();
            var missingResult = FileDropImport.Import(new[] { missing }, charts, skins).Single();

            Assert.That(folderResult.Kind, Is.EqualTo(DropKind.Skin));
            Assert.That(folderResult.Outcome, Is.EqualTo(DropOutcome.Added));
            Assert.That(File.Exists(Path.Combine(skins, "UPPER.ORTS")), Is.True);
            Assert.That(missingResult.Kind, Is.EqualTo(DropKind.Skin));
            Assert.That(missingResult.Outcome, Is.EqualTo(DropOutcome.Unsupported));
        }

        private static string WriteOrtsPackage(string path, params (string Name, string Content)[] entries)
        {
            using var archive = PackageArchive.Create();
            foreach (var (name, content) in entries)
                archive.SetText(name, content);
            archive.Save(path);
            return path;
        }

        [Test]
        public void ADroppedOrtsSkinWithNonFatalWarningsIsStillInstalled()
        {
            string source = WriteOrtsPackage(
                Path.Combine(drops, "warn.orts"),
                ("skin.json", """{ "version": [1, 0], "name": "Warn Skin", "accent": "not-a-color", "keys": { "borderWidth": 99 } }"""));
            Assert.That(OrtsPackage.Read(source).Warnings, Is.Not.Empty);

            var result = FileDropImport.Import(new[] { source }, charts, skins).Single();

            Assert.That(result.Kind, Is.EqualTo(DropKind.Skin));
            Assert.That(result.Outcome, Is.EqualTo(DropOutcome.Added));
            Assert.That(result.Error, Is.Null);
            Assert.That(File.Exists(Path.Combine(skins, "warn.orts")), Is.True);
        }

        [Test]
        public void FatallyInvalidOrtsSkinsAreRejectedWithClearErrors()
        {
            string unsupportedMajor = WriteOrtsPackage(
                Path.Combine(drops, "v2.orts"),
                ("skin.json", """{ "version": [2, 0], "name": "Future Skin" }"""));
            string missingManifest = WriteOrtsPackage(
                Path.Combine(drops, "missing-manifest.orts"),
                ("other.txt", "no skin.json here"));
            string notAZip = Path.Combine(drops, "corrupt.orts");
            File.WriteAllText(notAZip, "not a zip archive");

            var results = FileDropImport.Import(new[] { unsupportedMajor, missingManifest, notAZip }, charts, skins);

            Assert.That(results.Select(r => r.Kind), Is.All.EqualTo(DropKind.Skin));
            Assert.That(results.Select(r => r.Outcome), Is.All.EqualTo(DropOutcome.Unreadable));
            Assert.That(results.Select(r => r.Error!.Fault), Is.All.EqualTo(DropFault.OrtsUnreadable));
            Assert.That(results[0].Error!.Detail, Does.Contain("ERR_ORTS_VERSION_UNSUPPORTED"));
            Assert.That(results[1].Error!.Detail, Does.Contain("ERR_ORTS_SKIN_MISSING"));
            Assert.That(DropImportWords.Reason(results[2].Error!), Is.EqualTo(Texts.Import.DroppedOrtsUnreadable(results[2].Error!.Detail!)));
            Assert.That(Directory.Exists(skins) ? Directory.GetFiles(skins) : Array.Empty<string>(), Is.Empty);
        }

        [Test]
        public void ADroppedRulesetIsValidatedAndInstalledIntoRulesets()
        {
            var custom = CustomRulesetPresets.VsrgContinuous(5);
            custom.Name = "Dropped Precision";
            string source = Path.Combine(drops, "precision.ruleset");
            File.WriteAllText(source, custom.ToJson());

            var result = FileDropImport.Import(new[] { source }, charts, skins).Single();
            string rulesetsDir = Path.Combine(root, RulesetLibrary.RulesetsFolderName);

            Assert.That(result.Kind, Is.EqualTo(DropKind.Ruleset));
            Assert.That(result.Outcome, Is.EqualTo(DropOutcome.Added));
            Assert.That(result.Error, Is.Null);
            Assert.That(result.Destination, Is.Not.Null);
            Assert.That(Path.GetDirectoryName(result.Destination), Is.EqualTo(Path.GetFullPath(rulesetsDir)));
            Assert.That(File.Exists(result.Destination), Is.True);
            Assert.That(Directory.GetFiles(rulesetsDir, "*.part"), Is.Empty);
            Assert.That(DropImportWords.Summary(new[] { result }), Is.EqualTo(Texts.Import.SummaryRulesetsAdded(1)));

            // Dropping the installed file from Rulesets/ reports AlreadyPresent without duplicating it.
            var fromLibrary = FileDropImport.Import(new[] { result.Destination! }, charts, skins).Single();
            Assert.That(fromLibrary.Kind, Is.EqualTo(DropKind.Ruleset));
            Assert.That(fromLibrary.Outcome, Is.EqualTo(DropOutcome.AlreadyPresent));
            Assert.That(Directory.GetFiles(rulesetsDir, "*.ruleset"), Has.Length.EqualTo(1));
        }

        [Test]
        public void ADroppedFolderImportsRulesetsCaseInsensitively()
        {
            string folder = Path.Combine(drops, "pack");
            Directory.CreateDirectory(folder);
            var def = CustomRulesetPresets.TypingStandard(4);
            def.Name = "Folder Typing";
            File.WriteAllText(Path.Combine(folder, "FOLDER.RULESET"), def.ToJson());

            var result = FileDropImport.Import(new[] { folder }, charts, skins).Single();

            Assert.That(result.Kind, Is.EqualTo(DropKind.Ruleset));
            Assert.That(result.Outcome, Is.EqualTo(DropOutcome.Added));
            Assert.That(File.Exists(result.Destination), Is.True);
        }

        [Test]
        public void InvalidOrTraversalRulesetDropsAreRejectedWithoutCopying()
        {
            string corrupt = Path.Combine(drops, "corrupt.ruleset");
            File.WriteAllText(corrupt, "{ not json");

            var invalidDef = CustomRulesetPresets.VsrgContinuous(4);
            invalidDef.Name = "   ";
            string invalid = Path.Combine(drops, "invalid.ruleset");
            File.WriteAllText(invalid, invalidDef.ToJson());

            var validDef = CustomRulesetPresets.VsrgContinuous(4);
            validDef.Name = "Valid Traversal Target";
            string validFile = Path.Combine(drops, "valid.ruleset");
            File.WriteAllText(validFile, validDef.ToJson());
            string sub = Directory.CreateDirectory(Path.Combine(drops, "sub")).FullName;
            string traversal = Path.Combine(sub, "..", "valid.ruleset");

            var results = FileDropImport.Import(new[] { corrupt, invalid, traversal }, charts, skins);
            string rulesetsDir = Path.Combine(root, RulesetLibrary.RulesetsFolderName);

            Assert.That(results.Select(r => r.Kind), Is.All.EqualTo(DropKind.Ruleset));
            Assert.That(results.Select(r => r.Outcome), Is.All.EqualTo(DropOutcome.Unreadable));
            Assert.That(results.Select(r => r.Error!.Fault),
                Is.EqualTo(new[] { DropFault.RulesetUnreadable, DropFault.RulesetValues, DropFault.RulesetPath }));
            Assert.That(results.Select(r => DropImportWords.Reason(r.Error!)), Is.All.Not.Empty.And.All.Not.Contain("ERR_"));
            Assert.That(Directory.Exists(rulesetsDir) ? Directory.GetFiles(rulesetsDir) : Array.Empty<string>(), Is.Empty);
        }

        [Test]
        public void RulesetDropHonorsCustomRulesetsDirectory()
        {
            string customDir = Path.Combine(root, "CustomRulesetStore");
            var def = CustomRulesetPresets.VsrgTimedOd(9.0);
            def.Name = "Custom Dir Rule";
            string source = Path.Combine(drops, "custom.ruleset");
            File.WriteAllText(source, def.ToJson());

            var result = FileDropImport.Import(new[] { source }, charts, skins, rulesetsDirectory: customDir).Single();

            Assert.That(result.Kind, Is.EqualTo(DropKind.Ruleset));
            Assert.That(result.Outcome, Is.EqualTo(DropOutcome.Added));
            Assert.That(Path.GetDirectoryName(result.Destination), Is.EqualTo(Path.GetFullPath(customDir)));
            Assert.That(File.Exists(result.Destination), Is.True);
        }
    }
}
