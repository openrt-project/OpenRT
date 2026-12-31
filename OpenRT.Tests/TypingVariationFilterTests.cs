using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Beatmaps.Filtering;
using OpenRT.Configuration;
using OpenRT.Formats;
using OpenRT.Localization;
using OpenRT.Storage;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT.Tests
{
    /// <summary>
    /// Normalization, filtering, search, tab label formatting, live counts, and settings persistence for the four
    /// RhythmTyper keymode variations (30K, 31K, 40K, 41K).
    /// </summary>
    [TestFixture]
    public class TypingVariationFilterTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-typing-variations-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private static BeatmapSet MakeTypingSet(string title, params (string Name, bool NumberRow, bool Spacebar)[] diffs)
        {
            var set = new BeatmapSet
            {
                SetKey = title,
                ArchivePath = $"/songs/{title}.ortm",
                Meta = new BeatmapMeta { SongName = title, ArtistName = "Artist", Mapper = "Mapper", Bpm = 160.0 }
            };
            foreach (var (name, numberRow, spacebar) in diffs)
            {
                set.Difficulties.Add(new BeatmapDifficulty
                {
                    Name = name,
                    Mode = GameMode.Typing,
                    KeyCount = FormatKeys.KeyCount,
                    NumberRowEnabled = numberRow,
                    SpacebarEnabled = spacebar,
                    ChartHash = $"{title}-{name}",
                    ParentSet = set,
                    IsLoaded = false
                });
            }
            return set;
        }

        private static BeatmapSet MakeVsrgSet(string title, int keys)
        {
            var set = new BeatmapSet
            {
                SetKey = title,
                ArchivePath = $"/songs/{title}.osz",
                Meta = new BeatmapMeta { SongName = title, ArtistName = "Artist", Mapper = "Mapper", Bpm = 150.0 }
            };
            set.Difficulties.Add(new BeatmapDifficulty
            {
                Name = $"{keys}K Diff",
                Mode = GameMode.Vsrg,
                KeyCount = keys,
                ChartHash = $"{title}-{keys}k",
                ParentSet = set,
                IsLoaded = false
            });
            return set;
        }

        private string WriteRtmArchive(string fileName, bool customKeys, bool numberRow, bool spacebar)
        {
            const string metaJson = """
                {
                  "mapsetId": "rtm-norm",
                  "songName": "Norm Song",
                  "artistName": "Artist",
                  "mapper": "Mapper",
                  "audioFile": "audio.ogg",
                  "timingPoints": [{ "offset": 0, "bpm": 140, "timeSignature": [4, 4] }],
                  "difficulties": [{ "diffId": "d1", "name": "Normal", "filename": "normal.rtm.json" }]
                }
                """;
            string diffJson = $$$$"""
                {
                  "diffId": "d1",
                  "name": "Normal",
                  "overallDifficulty": 7.0,
                  "customKeysEnabled": {{{{(customKeys ? "true" : "false")}}}},
                  "numberRowEnabled": {{{{(numberRow ? "true" : "false")}}}},
                  "spacebarEnabled": {{{{(spacebar ? "true" : "false")}}}},
                  "notes": [
                    { "key": "a", "time": 500, "type": "tap" },
                    { "key": "s", "time": 1000, "type": "tap" }
                  ]
                }
                """;
            string path = Path.Combine(root, fileName);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            WriteEntry(zip, "meta.json", metaJson);
            WriteEntry(zip, "normal.rtm.json", diffJson);
            WriteEntry(zip, "audio.ogg", "a");
            return path;

            static void WriteEntry(ZipArchive archive, string name, string content)
            {
                var entry = archive.CreateEntry(name);
                using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                writer.Write(content);
            }
        }

        [TestCase(false, false, false, TypingVariation.Keys30)]
        [TestCase(false, false, true, TypingVariation.Keys30)]
        [TestCase(false, true, false, TypingVariation.Keys30)]
        [TestCase(false, true, true, TypingVariation.Keys30)]
        [TestCase(true, false, false, TypingVariation.Keys30)]
        [TestCase(true, false, true, TypingVariation.Keys31)]
        [TestCase(true, true, false, TypingVariation.Keys40)]
        [TestCase(true, true, true, TypingVariation.Keys41)]
        public void RtmArchiveAndFolderNormalizeCustomKeysFlagsIntoFourVariations(
            bool customKeys, bool numberRow, bool spacebar, TypingVariation expected)
        {
            string archivePath = WriteRtmArchive($"rtm-{customKeys}-{numberRow}-{spacebar}.rtm", customKeys, numberRow, spacebar);

            var fromArchive = RtmParser.ReadArchive(archivePath)!;
            Assert.That(fromArchive, Is.Not.Null);
            var archiveDiff = fromArchive.Difficulties.Single();
            Assert.That(archiveDiff.TypingVariation, Is.EqualTo(expected));
            Assert.That(archiveDiff.NumberRowEnabled, Is.EqualTo(customKeys && numberRow));
            Assert.That(archiveDiff.SpacebarEnabled, Is.EqualTo(customKeys && spacebar));

            Assert.That(RtmParser.LoadDifficulty(archiveDiff), Is.True);
            Assert.That(archiveDiff.TypingVariation, Is.EqualTo(expected));

            string extractedDir = Path.Combine(root, $"dir-{customKeys}-{numberRow}-{spacebar}");
            ZipFile.ExtractToDirectory(archivePath, extractedDir);
            var fromDir = RtmParser.LoadFromDirectory(extractedDir)!;
            Assert.That(fromDir, Is.Not.Null);
            Assert.That(fromDir.Difficulties.Single().TypingVariation, Is.EqualTo(expected));
        }

        [TestCase(false, false, TypingVariation.Keys30)]
        [TestCase(false, true, TypingVariation.Keys31)]
        [TestCase(true, false, TypingVariation.Keys40)]
        [TestCase(true, true, TypingVariation.Keys41)]
        public void OrtmChartsNormalizeNotesIntoFourRhythmTyperVariationsAndRoundTripLibraryStore(
            bool includeNumberRow, bool includeSpacebar, TypingVariation expected)
        {
            var notes = new List<OrtmNote> { new(5_000_000L, 0, OrtmNoteKind.Tap) };
            if (includeNumberRow) notes.Add(new OrtmNote(10_000_000L, 30, OrtmNoteKind.Tap));
            if (includeSpacebar) notes.Add(new OrtmNote(15_000_000L, FormatKeys.SpaceKey, OrtmNoteKind.Tap));

            var map = new OrtmMap
            {
                Title = "Ortm Norm",
                Artist = "Artist",
                Mapper = "Mapper",
                OnlineId = $"ortm-{includeNumberRow}-{includeSpacebar}",
                Audio = "audio.ogg",
                TimingPoints = new List<OrtmTimingPoint> { new() { TimeTicks = 0L, Bpm = 140.0 } },
                Charts = new List<OrtmChart>
                {
                    new() { Name = "Chart", Mode = GameMode.Typing, KeyCount = FormatKeys.KeyCount, OverallDifficulty = 7.0, Notes = notes }
                }
            };
            string ortmPath = Path.Combine(root, $"norm-{includeNumberRow}-{includeSpacebar}.ortm");
            using (var pkg = PackageArchive.Create())
            {
                pkg.SetEntry("audio.ogg", Encoding.ASCII.GetBytes("a"), CompressionLevel.NoCompression);
                OrtmPackage.Write(ortmPath, map, pkg);
            }

            var readSet = RtmParser.ReadArchive(ortmPath)!;
            Assert.That(readSet.Difficulties.Single().TypingVariation, Is.EqualTo(expected));

            // Persist through LibraryStore (existing charts.number_row_enabled / charts.spacebar_enabled columns) and reload.
            string dbRoot = Path.Combine(root, $"db-{includeNumberRow}-{includeSpacebar}");
            using (var db = OpenRtDatabase.Open(dbRoot))
            {
                var store = new LibraryStore(db);
                store.ApplyChanges(new Dictionary<string, ChartIndexEntry> { [ortmPath] = ChartIndexEntry.From(readSet, new FileInfo(ortmPath)) }, Array.Empty<string>());
            }
            using var reopened = OpenRtDatabase.Open(dbRoot);
            var reloaded = new LibraryStore(reopened).LoadEntries()[ortmPath].ToSet(ortmPath);
            Assert.That(reloaded.Difficulties.Single().TypingVariation, Is.EqualTo(expected));
        }

        [Test]
        public void DefaultFilterListsOnly30KWhileSingleSwitchesAndAlsoShowCombinationsFilterAccurately()
        {
            var mixedSet = MakeTypingSet("Mixed",
                ("Std 30K", false, false),
                ("Space 31K", false, true),
                ("Num 40K", true, false),
                ("Full 41K", true, true));
            var maniaSet = MakeVsrgSet("Four", 4);
            var library = new[] { mixedSet, maniaSet };

            string[] Listed(LaneLayouts layouts, KeymodeKey? active = null, string query = "") =>
                ChartSearch.Run(query, SortMode.Title, library, activeKeymode: active, layouts: layouts)
                    .SelectMany(f => f.Difficulties).Select(d => d.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();

            // Default RhythmTyper tab lists 30K only.
            Assert.That(Listed(LaneLayouts.Default, KeymodeKey.Typing), Is.EqualTo(new[] { "Std 30K" }));
            Assert.That(ChartSearch.FilterDifficulties(mixedSet, KeymodeKey.Typing, LaneLayouts.Default).Select(d => d.Name),
                Is.EqualTo(new[] { "Std 30K" }));

            // Unfiltered (All) lists every mode and every RhythmTyper variation.
            Assert.That(Listed(LaneLayouts.Default, active: null),
                Is.EqualTo(new[] { "4K Diff", "Full 41K", "Num 40K", "Space 31K", "Std 30K" }));

            // Single-variation switches.
            Assert.That(Listed(LaneLayouts.Default.WithTyping(TypingVariation.Keys31), KeymodeKey.Typing), Is.EqualTo(new[] { "Space 31K" }));
            Assert.That(Listed(LaneLayouts.Default.WithTyping(TypingVariation.Keys40), KeymodeKey.Typing), Is.EqualTo(new[] { "Num 40K" }));
            Assert.That(Listed(LaneLayouts.Default.WithTyping(TypingVariation.Keys41), KeymodeKey.Typing), Is.EqualTo(new[] { "Full 41K" }));

            // Also show combinations and All.
            var thirtyAnd31 = LaneLayouts.Default.WithTypingShown(TypingVariation.Keys30, TypingVariation.Keys31, true);
            Assert.That(Listed(thirtyAnd31, KeymodeKey.Typing), Is.EqualTo(new[] { "Space 31K", "Std 30K" }));
            Assert.That(ChartSearch.FilterDifficulties(mixedSet, KeymodeKey.Typing, thirtyAnd31).Select(d => d.Name),
                Is.EqualTo(new[] { "Std 30K", "Space 31K" }));

            var allFour = thirtyAnd31
                .WithTypingShown(TypingVariation.Keys30, TypingVariation.Keys40, true)
                .WithTypingShown(TypingVariation.Keys30, TypingVariation.Keys41, true);
            Assert.That(Listed(allFour, KeymodeKey.Typing), Is.EqualTo(new[] { "Full 41K", "Num 40K", "Space 31K", "Std 30K" }));

            // Switching primary to 40K leaves 30K's AlsoShow intact and shows only 40K.
            var fortyOnly = allFour.WithTyping(TypingVariation.Keys40);
            Assert.That(Listed(fortyOnly, KeymodeKey.Typing), Is.EqualTo(new[] { "Num 40K" }));
            Assert.That(Listed(fortyOnly.WithTyping(TypingVariation.Keys30), KeymodeKey.Typing),
                Is.EqualTo(new[] { "Full 41K", "Num 40K", "Space 31K", "Std 30K" }));

            // OpeningTyping keeps primary and adds the opened variation to AlsoShow.
            var opened = LaneLayouts.Default.OpeningTyping(TypingVariation.Keys40);
            Assert.That(opened.TypingChoice, Is.EqualTo(TypingVariation.Keys30));
            Assert.That(Listed(opened, KeymodeKey.Typing), Is.EqualTo(new[] { "Num 40K", "Std 30K" }));
        }

        [Test]
        public void TabLabelsAndLiveChartCountsReflectChosenVariationAndAlsoShowToggles()
        {
            var library = new[]
            {
                MakeTypingSet("SongA", ("A30", false, false), ("A30b", false, false), ("A31", false, true)),
                MakeTypingSet("SongB", ("B40", true, false), ("B41", true, true)),
                MakeVsrgSet("SongC", 4)
            };
            var tabs = new SongSelectKeymodeTabs();
            tabs.Rebuild(library);

            SongSelectKeymodeTab RtTab() => tabs.Tabs[0];

            // Default is 30K only with a clean "RhythmTyper" label.
            Assert.That(RtTab().Label, Is.EqualTo(Texts.Common.TypingMode()));
            Assert.That(RtTab().HasTabMenu, Is.True);
            Assert.That(RtTab().HasLayouts, Is.False);
            Assert.That(RtTab().ChartCount, Is.EqualTo(5));
            Assert.That(RtTab().ListedCount, Is.EqualTo(2));
            Assert.That(RtTab().TypingVariations, Is.EqualTo(new[]
            {
                new TypingVariationCount(TypingVariation.Keys30, 2),
                new TypingVariationCount(TypingVariation.Keys31, 1),
                new TypingVariationCount(TypingVariation.Keys40, 1),
                new TypingVariationCount(TypingVariation.Keys41, 1)
            }));

            // Single non-default variation shows "RhythmTyper · 40K".
            tabs.Choices = LaneLayouts.Default.WithTyping(TypingVariation.Keys40);
            Assert.That(RtTab().Label, Is.EqualTo(Texts.SongSelect.TypingTabFiltered(Texts.Common.TypingMode(), TextNames.TypingVariation(TypingVariation.Keys40))));
            Assert.That(RtTab().ListedCount, Is.EqualTo(1));
            Assert.That(RtTab().TypingAlsoShow!.Select(s => s.Variation),
                Is.EqualTo(new[] { TypingVariation.Keys30, TypingVariation.Keys31, TypingVariation.Keys41 }));

            // Combining two variations shows "RhythmTyper · 30K + 31K".
            tabs.Choices = LaneLayouts.Default.WithTypingShown(TypingVariation.Keys30, TypingVariation.Keys31, true);
            Assert.That(RtTab().Label, Is.EqualTo(Texts.SongSelect.TypingTabFiltered(
                Texts.Common.TypingMode(),
                $"{TextNames.TypingVariation(TypingVariation.Keys30)} + {TextNames.TypingVariation(TypingVariation.Keys31)}")));
            Assert.That(RtTab().ListedCount, Is.EqualTo(3));

            // All four variations shows "RhythmTyper · All".
            tabs.Choices = tabs.Choices
                .WithTypingShown(TypingVariation.Keys30, TypingVariation.Keys40, true)
                .WithTypingShown(TypingVariation.Keys30, TypingVariation.Keys41, true);
            Assert.That(RtTab().Label, Is.EqualTo(Texts.SongSelect.TypingTabFiltered(
                Texts.Common.TypingMode(),
                Texts.SongSelect.TypingVariationsAll())));
            Assert.That(RtTab().ListedCount, Is.EqualTo(5));

            // Switching tabs to 4K and back preserves the RhythmTyper selection.
            Assert.That(tabs.SelectKeymode(KeymodeKey.Vsrg(4)), Is.True);
            Assert.That(tabs.SelectKeymode(KeymodeKey.Typing), Is.True);
            Assert.That(RtTab().Label, Is.EqualTo(Texts.SongSelect.TypingTabFiltered(
                Texts.Common.TypingMode(),
                Texts.SongSelect.TypingVariationsAll())));
        }

        [Test]
        public void SearchQueriesMatchRhythmTyperVariationsViaKeysAndShorthandTokens()
        {
            var library = new[]
            {
                MakeTypingSet("RT",
                    ("RT 30K", false, false),
                    ("RT 31K", false, true),
                    ("RT 40K", true, false),
                    ("RT 41K", true, true)),
                MakeVsrgSet("Mania", 4)
            };

            string[] Find(string query, KeymodeKey? active = null, LaneLayouts? layouts = null) =>
                ChartSearch.Run(query, SortMode.Title, library, activeKeymode: active, layouts: layouts)
                    .SelectMany(f => f.Difficulties).Select(d => d.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();

            Assert.That(Find("keys=30"), Is.EqualTo(new[] { "RT 30K" }));
            Assert.That(Find("keys=31"), Is.EqualTo(new[] { "RT 31K" }));
            Assert.That(Find("keys=40"), Is.EqualTo(new[] { "RT 40K" }));
            Assert.That(Find("keys=41"), Is.EqualTo(new[] { "RT 41K" }));
            Assert.That(Find("key=40"), Is.EqualTo(new[] { "RT 40K" }));
            Assert.That(Find("k=31"), Is.EqualTo(new[] { "RT 31K" }));
            Assert.That(Find("keys>=40"), Is.EqualTo(new[] { "RT 40K", "RT 41K" }));

            Assert.That(Find("30k"), Is.EqualTo(new[] { "RT 30K" }));
            Assert.That(Find("31K"), Is.EqualTo(new[] { "RT 31K" }));
            Assert.That(Find("40k"), Is.EqualTo(new[] { "RT 40K" }));
            Assert.That(Find("41K"), Is.EqualTo(new[] { "RT 41K" }));

            // Cross-mode isolation and active tab filter interaction.
            Assert.That(Find("40k", active: KeymodeKey.Vsrg(4)), Is.Empty);
            Assert.That(Find("40k", active: KeymodeKey.Typing, layouts: LaneLayouts.Default), Is.Empty);
            var with40 = LaneLayouts.Default.WithTypingShown(TypingVariation.Keys30, TypingVariation.Keys40, true);
            Assert.That(Find("40k", active: KeymodeKey.Typing, layouts: with40), Is.EqualTo(new[] { "RT 40K" }));

            // Quoted token stays free text.
            var quoted = FilterQueryParser.Parse("\"30k\"");
            Assert.That(quoted.ModeFilter, Is.Null);
            Assert.That(quoted.Numeric, Is.Empty);
            Assert.That(quoted.SearchTerms.Single().SearchTerm, Is.EqualTo("30k"));

            // Matching also works directly on unloaded DifficultySummary.
            var summary40 = new DifficultySummary
            {
                Name = "RT 40K",
                Mode = GameMode.Typing,
                KeyCount = FormatKeys.KeyCount,
                NumberRowEnabled = true,
                SpacebarEnabled = false
            };
            var meta = new BeatmapMeta { SongName = "RT", Bpm = 160.0 };
            Assert.That(FilterMatcher.Matches(FilterQueryParser.Parse("keys=40"), meta, summary40), Is.True);
            Assert.That(FilterMatcher.Matches(FilterQueryParser.Parse("40k"), meta, summary40), Is.True);
            Assert.That(FilterMatcher.Matches(FilterQueryParser.Parse("keys=30"), meta, summary40), Is.False);
            Assert.That(FilterMatcher.Matches(FilterQueryParser.Parse("30k"), meta, summary40), Is.False);
        }

        [Test]
        public void RhythmTyperChoiceAndAlsoShowPersistAcrossSettingsStoreReopen()
        {
            using (var store = new SettingsStore(root, _ => { }))
            {
                var settings = new VsrgSettings(_ => { });
                settings.BindTo(store);
                settings.ChooseTypingVariation(TypingVariation.Keys40);
                settings.SetTypingShown(TypingVariation.Keys40, TypingVariation.Keys30, true);
                settings.SetTypingShown(TypingVariation.Keys40, TypingVariation.Keys41, true);
                settings.SetTypingShown(TypingVariation.Keys40, TypingVariation.Keys41, false);
                settings.SetTypingShown(TypingVariation.Keys30, TypingVariation.Keys31, true);
                // Ensure Mania layouts stay intact alongside RhythmTyper choices.
                settings.ChooseLayout(KeymodeKey.Vsrg(8));
            }

            using var reopened = new SettingsStore(root, _ => { });
            var reloaded = new VsrgSettings(_ => { });
            reloaded.BindTo(reopened);

            Assert.That(reloaded.Layouts.TypingChoice, Is.EqualTo(TypingVariation.Keys40));
            Assert.That(reloaded.Layouts.TypingAlsoShown, Is.EqualTo(new[]
            {
                (TypingVariation.Keys30, TypingVariation.Keys31),
                (TypingVariation.Keys40, TypingVariation.Keys30)
            }));
            Assert.That(reloaded.Layouts.Choices, Is.EqualTo(new[] { KeymodeKey.Vsrg(8) }));
        }

        [Test]
        public void MalformedTypingKeymodeSettingsFallBackSafelyWithWarnings()
        {
            File.WriteAllText(Path.Combine(root, SettingsStore.FileName),
                """{"modes":{"typing":{"keymode":"99K","alsoShow":{"30K":["31K","30K","bad",7],"99K":["40K"],"40K":"30K"}}}}""");
            var warnings = new List<string>();
            using var store = new SettingsStore(root, _ => { });
            var settings = new VsrgSettings(warnings.Add);

            settings.BindTo(store);

            Assert.That(settings.Layouts.TypingChoice, Is.EqualTo(TypingVariation.Keys30));
            Assert.That(settings.Layouts.TypingAlsoShown, Is.EqualTo(new[] { (TypingVariation.Keys30, TypingVariation.Keys31) }));
            Assert.That(warnings, Has.Count.EqualTo(6));
            Assert.That(warnings, Has.All.Contains("ERR_SETTINGS_VALUE_INVALID"));
        }

        [TestCase(false, false, TypingVariation.Keys30)]
        [TestCase(false, true, TypingVariation.Keys31)]
        [TestCase(true, false, TypingVariation.Keys40)]
        [TestCase(true, true, TypingVariation.Keys41)]
        public void OrtmToRtmRoundTripPreservesNoteBearingVariationsWhileStaleFlagsNormalizeTo30K(
            bool includeNumberRow, bool includeSpacebar, TypingVariation expected)
        {
            var notes = new List<OrtmNote> { new(5_000_000L, 0, OrtmNoteKind.Tap) };
            if (includeNumberRow) notes.Add(new OrtmNote(10_000_000L, 30, OrtmNoteKind.Tap));
            if (includeSpacebar) notes.Add(new OrtmNote(15_000_000L, FormatKeys.SpaceKey, OrtmNoteKind.Tap));

            var map = new OrtmMap
            {
                Title = "Roundtrip",
                Artist = "Artist",
                Mapper = "Mapper",
                OnlineId = $"rt-{includeNumberRow}-{includeSpacebar}",
                Audio = "audio.ogg",
                TimingPoints = new List<OrtmTimingPoint> { new() { TimeTicks = 0L, Bpm = 140.0 } },
                Charts = new List<OrtmChart>
                {
                    new() { Name = "Chart", Mode = GameMode.Typing, KeyCount = FormatKeys.KeyCount, OverallDifficulty = 7.0, Notes = notes }
                }
            };
            string ortmPath = Path.Combine(root, $"export-{includeNumberRow}-{includeSpacebar}.ortm");
            string rtmPath = Path.Combine(root, $"export-{includeNumberRow}-{includeSpacebar}.rtm");
            using (var pkg = PackageArchive.Create())
            {
                pkg.SetEntry("audio.ogg", Encoding.ASCII.GetBytes("a"), CompressionLevel.NoCompression);
                OrtmPackage.Write(ortmPath, map, pkg);
            }

            Assert.That(OrtmConverter.ExportOrtmToRtm(ortmPath, rtmPath).Succeeded, Is.True);

            var readSet = RtmParser.ReadArchive(rtmPath)!;
            Assert.That(readSet, Is.Not.Null);
            var diff = readSet.Difficulties.Single();
            Assert.That(diff.CustomKeysEnabled, Is.False);
            Assert.That(diff.NumberRowEnabled, Is.EqualTo(includeNumberRow));
            Assert.That(diff.SpacebarEnabled, Is.EqualTo(includeSpacebar));
            Assert.That(diff.TypingVariation, Is.EqualTo(expected));

            Assert.That(RtmParser.LoadDifficulty(diff), Is.True);
            Assert.That(diff.TypingVariation, Is.EqualTo(expected));

            string extracted = Path.Combine(root, $"export-dir-{includeNumberRow}-{includeSpacebar}");
            ZipFile.ExtractToDirectory(rtmPath, extracted);
            var fromDir = RtmParser.LoadFromDirectory(extracted)!;
            Assert.That(fromDir.Difficulties.Single().TypingVariation, Is.EqualTo(expected));

            // Core-30 notes only with customKeysEnabled: false and stale flags still normalize to 30K.
            string stalePath = WriteRtmArchive($"stale-{includeNumberRow}-{includeSpacebar}.rtm", customKeys: false, numberRow: true, spacebar: true);
            var staleDiff = RtmParser.ReadArchive(stalePath)!.Difficulties.Single();
            Assert.That(staleDiff.TypingVariation, Is.EqualTo(TypingVariation.Keys30));
            Assert.That(staleDiff.NumberRowEnabled, Is.False);
            Assert.That(staleDiff.SpacebarEnabled, Is.False);
        }

        [Test]
        public void ModeMenuFitsLongRhythmTyperVariationLabelWithoutCollidingWithSongCount()
        {
            UiCapture.EnsureVulkanLoader();
            using var canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");

            try
            {
                var rtTab = new SongSelectKeymodeTab(KeymodeKey.Typing, ChartCount: 0, SongCount: 0)
                {
                    TypingChoice = TypingVariation.Keys30,
                    TypingVariations = new[]
                    {
                        new TypingVariationCount(TypingVariation.Keys30, 0),
                        new TypingVariationCount(TypingVariation.Keys31, 0),
                        new TypingVariationCount(TypingVariation.Keys40, 0),
                        new TypingVariationCount(TypingVariation.Keys41, 0)
                    },
                    TypingAlsoShow = new[]
                    {
                        new TypingVariationSwitch(TypingVariation.Keys31, On: true, ChartCount: 0),
                        new TypingVariationSwitch(TypingVariation.Keys40, On: true, ChartCount: 0),
                        new TypingVariationSwitch(TypingVariation.Keys41, On: false, ChartCount: 0)
                    }
                };
                string expectedFullLabel = Texts.SongSelect.TypingTabFiltered(
                    Texts.Common.TypingMode(),
                    $"{TextNames.TypingVariation(TypingVariation.Keys30)} + {TextNames.TypingVariation(TypingVariation.Keys31)} + {TextNames.TypingVariation(TypingVariation.Keys40)}");
                Assert.That(rtTab.Label, Is.EqualTo(expectedFullLabel));

                var modes = MenuRailScenes.TwelveModes.ToList();
                modes[0] = rtTab;
                var view = MenuRailScenes.Build(UiCapture.BuildVsrgSampleCharts(), modes, activeMode: 1) with
                {
                    ModeMenuOpen = true,
                    ModeMenuLayouts = false
                };
                var theme = PreviewTheme.For(canvas.Shipped, new UiPreferences { Mode = ThemeMode.Light });

                IReadOnlyList<SongSelectHit> hits = Array.Empty<SongSelectHit>();
                var (_, texts) = canvas.DrawAndRecord("rt-mode-menu-fit", r =>
                    hits = PreviewScreens.SongSelect(r, theme, view, canvas.Images, UiCapture.Width, UiCapture.Height));

                var menuArea = hits.Single(h => h.Action == SongSelectHit.ModeMenuAreaAction).Rect;
                var rtRow = hits.Single(h => h.Action == SongSelectHit.ModeChoiceAction && h.Index == 0).Rect;
                var rowTexts = texts
                    .Where(t => t.Box.Y + t.Box.Height / 2f >= rtRow.Y && t.Box.Y + t.Box.Height / 2f <= rtRow.Bottom
                        && t.Box.X >= menuArea.X && t.Box.X <= menuArea.Right)
                    .ToList();

                var nameRecord = rowTexts.Single(t => t.Original == expectedFullLabel);
                var noteRecord = rowTexts.Single(t => t.Text == Texts.Common.SongCount(0));

                Assert.That(nameRecord.Cut, Is.True);
                Assert.That(nameRecord.Text, Does.EndWith("…"));
                Assert.That(nameRecord.Box.X, Is.GreaterThanOrEqualTo(rtRow.X));
                Assert.That(nameRecord.Box.Right, Is.LessThanOrEqualTo(noteRecord.Box.X));
                Assert.That(nameRecord.Box.Right, Is.LessThanOrEqualTo(menuArea.Right));
                Assert.That(noteRecord.Box.Right, Is.LessThanOrEqualTo(menuArea.Right));
            }
            finally
            {
                UiPainter.Audit = null;
            }
        }
    }
}
