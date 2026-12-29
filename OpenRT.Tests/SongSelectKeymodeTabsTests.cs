using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Beatmaps.Filtering;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT.Tests
{
    [TestFixture]
    public class SongSelectKeymodeTabsTests
    {
        private static BeatmapSet MakeSet(string title, string? archivePath, params (string Name, KeymodeKey Keymode, string Hash)[] diffs)
        {
            var set = new BeatmapSet
            {
                ArchivePath = archivePath,
                Meta = new BeatmapMeta { SongName = title, ArtistName = "Artist", Mapper = "Mapper", Bpm = 160 }
            };
            foreach (var (name, km, hash) in diffs)
            {
                var diff = new BeatmapDifficulty
                {
                    Name = name,
                    Mode = km.Mode,
                    KeyCount = km.KeyCount,
                    ScratchMask = km.ScratchMask,
                    TwoHalves = km.IsDouble,
                    ChartHash = hash,
                    StarRating = 4.0,
                    ParentSet = set
                };
                set.Difficulties.Add(diff);
            }
            return set;
        }

        [Test]
        public void CoreModeTabsStayAlwaysVisibleWithRhythmTyperLabelEvenWhenOtherModesAreEmpty()
        {
            var tabs = new SongSelectKeymodeTabs();
            var library = new[]
            {
                MakeSet("Alpha", "a.ortm", ("Normal", KeymodeKey.Typing, "h1"), ("Hard", KeymodeKey.Typing, "h2"))
            };

            tabs.Rebuild(library);

            Assert.That(tabs.VisibleLabels, Is.EqualTo(new[] { Texts.Common.TypingMode(), Texts.Common.ModeKeys(4), Texts.Common.ModeKeys(7), Texts.Common.ModeKeysScratch(7, 1) }));
            Assert.That(tabs.Tabs[0].Label, Is.EqualTo(Texts.Common.TypingMode()));
            Assert.That(tabs.Tabs[0].ChartCount, Is.EqualTo(2));
            Assert.That(tabs.Tabs[1].ChartCount, Is.EqualTo(0));
            Assert.That(tabs.ActiveKeymode, Is.EqualTo(KeymodeKey.Typing));
            Assert.That(tabs.Cycle(1), Is.True);
            Assert.That(tabs.ActiveKeymode, Is.EqualTo(KeymodeKey.Vsrg(4)));
            Assert.That(tabs.ActiveChartCount, Is.EqualTo(0));

            // User-selected empty mode tab stays pinned across library reloads.
            tabs.Rebuild(library);
            Assert.That(tabs.ActiveKeymode, Is.EqualTo(KeymodeKey.Vsrg(4)));
        }

        [Test]
        public void MixedLibraryBuildsDeterministicKeymodeTabOrderAndCyclesWithWrap()
        {
            var tabs = new SongSelectKeymodeTabs();
            var km4 = KeymodeKey.Vsrg(4);
            var km7 = KeymodeKey.Vsrg(7);
            var km7p1 = KeymodeKey.Vsrg(8, 1UL);
            var km8 = KeymodeKey.Double(8);
            var library = new[]
            {
                MakeSet("Mix1", "m1.ortm", ("7K+1 Hyper", km7p1, "h1"), ("4K Normal", km4, "h2")),
                MakeSet("Mix2", "m2.ortm", ("8K Max", km8, "h3"), ("Typing Hard", KeymodeKey.Typing, "h4"), ("7K Another", km7, "h5"), ("4K Insane", km4, "h6"))
            };

            tabs.Rebuild(library);

            Assert.That(tabs.VisibleLabels, Is.EqualTo(new[]
            {
                Texts.Common.TypingMode(), Texts.Common.ModeKeys(4), Texts.Common.ModeKeys(7), Texts.Common.ModeKeysScratch(7, 1)
            }));
            Assert.That(tabs.Tabs[3].ChartCount, Is.EqualTo(2));
            Assert.That(tabs.Tabs[1].ChartCount, Is.EqualTo(2));
            Assert.That(tabs.ActiveIndex, Is.EqualTo(0));
            Assert.That(tabs.ActiveMode, Is.EqualTo(GameMode.Typing));

            Assert.That(tabs.Cycle(1), Is.True);
            Assert.That(tabs.ActiveKeymode, Is.EqualTo(km4));
            Assert.That(tabs.ActiveMode, Is.EqualTo(GameMode.Vsrg));

            Assert.That(tabs.Cycle(-1), Is.True);
            Assert.That(tabs.ActiveKeymode, Is.EqualTo(KeymodeKey.Typing));

            Assert.That(tabs.Cycle(-1), Is.True);
            Assert.That(tabs.ActiveKeymode, Is.EqualTo(km7p1));

            Assert.That(tabs.Cycle(1), Is.True);
            Assert.That(tabs.ActiveKeymode, Is.EqualTo(KeymodeKey.Typing));
        }

        [Test]
        public void PerTabSelectionMemoryRestoresAcrossSwitchesAndLibraryReloads()
        {
            var tabs = new SongSelectKeymodeTabs();
            var km4 = KeymodeKey.Vsrg(4);
            var setA = MakeSet("Song A", "a.ortm", ("T1", KeymodeKey.Typing, "hash-t1"), ("4K1", km4, "hash-4k1"));
            var setB = MakeSet("Song B", "b.ortm", ("T2", KeymodeKey.Typing, "hash-t2"), ("4K2", km4, "hash-4k2"));
            tabs.Rebuild(new[] { setA, setB });

            tabs.RememberSelection(setB, setB.Difficulties[0]); // T2
            tabs.RememberSelection(setB, setB.Difficulties[1]); // 4K2

            var typingItems = new[] { new ChartListItem(setA, setA.Difficulties[0]), new ChartListItem(setB, setB.Difficulties[0]) };
            var vsrgItems = new[] { new ChartListItem(setA, setA.Difficulties[1]), new ChartListItem(setB, setB.Difficulties[1]) };

            Assert.That(tabs.ResolveSelection(KeymodeKey.Typing, typingItems)?.Difficulty, Is.SameAs(setB.Difficulties[0]));
            Assert.That(tabs.ResolveSelection(km4, vsrgItems)?.Difficulty, Is.SameAs(setB.Difficulties[1]));

            // Reload creates new BeatmapSet/BeatmapDifficulty instances; hash match restores the remembered chart.
            var reloadedA = MakeSet("Song A", "a.ortm", ("T1", KeymodeKey.Typing, "hash-t1"), ("4K1", km4, "hash-4k1"));
            var reloadedB = MakeSet("Song B", "b.ortm", ("T2", KeymodeKey.Typing, "hash-t2"), ("4K2", km4, "hash-4k2"));
            var reloadedVsrgItems = new[] { new ChartListItem(reloadedA, reloadedA.Difficulties[1]), new ChartListItem(reloadedB, reloadedB.Difficulties[1]) };

            Assert.That(tabs.ResolveSelection(km4, reloadedVsrgItems)?.Difficulty, Is.SameAs(reloadedB.Difficulties[1]));
        }

        [Test]
        public void OfTwoChartsWithTheSameNotesTheChosenOneComesBack()
        {
            var km4 = KeymodeKey.Vsrg(4);
            BeatmapSet Song() => MakeSet("Song", "a.ortm", ("Easier", km4, "one"), ("Harder", km4, "one"));
            BeatmapSet Copy() => MakeSet("Song", "copy.ortm", ("Easier", km4, "one"), ("Harder", km4, "one"));
            var tabs = new SongSelectKeymodeTabs();
            var chosen = Song();
            tabs.Rebuild(new[] { chosen });
            tabs.RememberSelection(chosen, chosen.Difficulties[1]);

            ChartListItem[] items = new[] { Copy(), Song() }.SelectMany(set => set.Difficulties, (set, chart) => new ChartListItem(set, chart)).ToArray();

            Assert.That(tabs.ResolveSelection(km4, items), Is.SameAs(items[3]));
            Assert.That(tabs.ResolveSelection(km4, items[..2]), Is.SameAs(items[1]), "the same chart of another file");
            Assert.That(tabs.ResolveSelection(km4, items[..1]), Is.SameAs(items[0]), "the same notes");
        }

        // Two copies of one song in two folders of songs, or two archives in one folder: the notes and the names are the same.
        [Test]
        public void OfTwoCopiesOfASongTheChosenOneComesBack([Values] bool archives, [Values] bool second)
        {
            KeymodeKey km4 = KeymodeKey.Vsrg(4), km7 = KeymodeKey.Vsrg(7);
            List<BeatmapSet> Read() => new[] { "first", "second" }.Select(copy =>
            {
                var set = MakeSet("Song", archives ? $"songs/{copy}.osz" : null, ("4K", km4, "four"), ("7K", km7, "seven"));
                set.FolderPath = archives ? "songs" : $"{copy}/Song";
                return set;
            }).ToList();
            static ChartListItem[] Rows(List<BeatmapSet> sets, int chart) => sets.Select(set => new ChartListItem(set, set.Difficulties[chart])).ToArray();
            var tabs = new SongSelectKeymodeTabs();
            List<BeatmapSet> library = Read();
            tabs.Rebuild(library);
            tabs.SelectKeymode(km4);
            int chosen = second ? 1 : 0;
            tabs.RememberSelection(library[chosen], library[chosen].Difficulties[0]);
            tabs.SelectKeymode(km7);
            tabs.SelectKeymode(km4);

            Assert.That(tabs.ResolveSelection(km4, Rows(library, 0))?.Set, Is.SameAs(library[chosen]));
            List<BeatmapSet> again = Read();
            tabs.Rebuild(again);
            Assert.That(tabs.ResolveSelection(km4, Rows(again, 0))?.Set, Is.SameAs(again[chosen]), "after the library was read again");
        }

        [Test]
        public void RebuildPreservesActiveKeymodeHonorsPreferredAndPreSortsViaChartSearch()
        {
            var tabs = new SongSelectKeymodeTabs();
            var km4 = KeymodeKey.Vsrg(4);
            var km7 = KeymodeKey.Vsrg(7);
            var sets = new[]
            {
                MakeSet("Zeta", "z.ortm", ("4K Easy", km4, "h1"), ("Typing Easy", KeymodeKey.Typing, "h2")),
                MakeSet("Alpha", "a.ortm", ("7K Hard", km7, "h3"), ("4K Hard", km4, "h4"))
            };

            tabs.Rebuild(sets);
            Assert.That(tabs.SelectKeymode(km4), Is.True);

            // Rebuild without preferred keeps 4K active.
            tabs.Rebuild(sets);
            Assert.That(tabs.ActiveKeymode, Is.EqualTo(km4));

            // Pre-sort keymode filtering via ChartSearch.Run returns only 4K diffs sorted by title.
            var filtered = ChartSearch.Run("", SortMode.Title, sets, SearchContext.Empty, tabs.ActiveKeymode);
            Assert.That(filtered.Select(f => f.Set.Meta.SongName).ToArray(), Is.EqualTo(new[] { "Alpha", "Zeta" }));
            Assert.That(filtered.SelectMany(f => f.Difficulties).All(d => d.Keymode == km4), Is.True);

            // Rebuild with preferredKeymode switches to dropped chart's keymode.
            tabs.Rebuild(sets, preferredKeymode: km7);
            Assert.That(tabs.ActiveKeymode, Is.EqualTo(km7));
        }

        [Test]
        public void ModeAwareEmptyLibraryHintsArePlayerFacingAndFreeOfInternalCodes()
        {
            string rtHint = SongSelectKeymodeTabs.EmptyLibraryMessage(KeymodeKey.Typing);
            string vsrg4Hint = SongSelectKeymodeTabs.EmptyLibraryMessage(KeymodeKey.Vsrg(4));
            string vsrg7p1Hint = SongSelectKeymodeTabs.EmptyLibraryMessage(KeymodeKey.Vsrg(8, 1UL));

            Assert.That(rtHint, Is.EqualTo(Texts.SongSelect.ModeEmptyHelp(".rtm")));
            Assert.That(vsrg4Hint, Is.EqualTo(Texts.SongSelect.ModeEmptyHelp(".osz")));
            Assert.That(vsrg7p1Hint, Is.EqualTo(vsrg4Hint), "the heading above names the mode");
            Assert.That(SongSelectKeymodeTabs.EmptyLibraryHeading(KeymodeKey.Typing), Is.EqualTo(Texts.SongSelect.ModeEmpty(Texts.Common.TypingMode())));
            Assert.That(SongSelectKeymodeTabs.EmptyLibraryHeading(KeymodeKey.Vsrg(4)), Is.EqualTo(Texts.SongSelect.ModeEmpty(Texts.Common.ModeKeys(4))));
            Assert.That(SongSelectKeymodeTabs.EmptyLibraryActions(KeymodeKey.Vsrg(4))[0], Is.EqualTo(SongSelectKeymodeTabs.AddSongFolderAction));
            Assert.That(SongSelectKeymodeTabs.EmptyLibraryActions(KeymodeKey.Typing)[0], Is.EqualTo(SongSelectKeymodeTabs.OpenFolderAction));
        }

        [Test]
        public void StrictModeAndKeycountIsolationPreventsLeakageInListRowsAndHeroSetCharts()
        {
            var km4 = KeymodeKey.Vsrg(4);
            var km7 = KeymodeKey.Vsrg(7);
            var km7p1 = KeymodeKey.Vsrg(8, 1UL);
            var mixedSet = MakeSet(
                "Multi-Mode Pack Song",
                "mixed.ortm",
                ("RT Normal", KeymodeKey.Typing, "h-rt"),
                ("4K Hyper", km4, "h-4k-1"),
                ("7K Another", km7, "h-7k-1"),
                ("4K Another", km4, "h-4k-2"),
                ("7K+1 Black Another", km7p1, "h-7k1"));
            var library = new[] { mixedSet };

            foreach (var km in new[] { KeymodeKey.Typing, km4, km7, km7p1 })
            {
                var rows = ChartSearch.Run("", SortMode.Title, library, SearchContext.Empty, km);
                var rowDiffs = rows.SelectMany(f => f.Difficulties).ToList();
                Assert.That(rowDiffs, Is.Not.Empty, $"expected rows for {km.Label}");
                Assert.That(rowDiffs.All(d => d.Keymode == km), Is.True, $"list rows leaked another mode for {km.Label}");

                var heroDiffs = SongSelectScreen.FilterHeroDifficulties(mixedSet, km);
                Assert.That(heroDiffs.Count, Is.EqualTo(rowDiffs.Count), $"hero SetCharts count mismatch for {km.Label}");
                Assert.That(heroDiffs.All(d => d.Keymode == km), Is.True, $"hero SetCharts leaked another mode for {km.Label}");
            }

            // Searching for another keycount while on 4K must still return zero cross-keycount matches.
            var crossSearch = ChartSearch.Run("7k", SortMode.Title, library, SearchContext.Empty, km4);
            Assert.That(crossSearch.SelectMany(f => f.Difficulties), Is.Empty);

            // Switching to an installed-but-empty keycount (6K) returns zero rows and zero hero pills.
            var empty6k = ChartSearch.Run("", SortMode.Title, library, SearchContext.Empty, KeymodeKey.Vsrg(6));
            Assert.That(empty6k, Is.Empty);
            Assert.That(SongSelectScreen.FilterHeroDifficulties(mixedSet, KeymodeKey.Vsrg(6)), Is.Empty);
        }

        [Test]
        public void UserPillPopulatesDisplayNameModeRatingSubtitleAndAvatar()
        {
            var rated4k = SongSelectUserPill.Build("  Nova  ", KeymodeKey.Vsrg(4), 14.82, "/tmp/ava.png", 12345L);
            Assert.That(rated4k.DisplayName, Is.EqualTo("Nova"));
            Assert.That(rated4k.ModeAndRatingSubtitle, Is.EqualTo(Texts.Sidebar.PlayerRating(Texts.Common.ModeKeys(4), "14.82")));
            Assert.That(rated4k.AvatarPath, Is.EqualTo("/tmp/ava.png"));
            Assert.That(rated4k.AvatarWriteTicks, Is.EqualTo(12345L));

            var ratedRt = SongSelectUserPill.Build("", KeymodeKey.Typing, 12.4);
            Assert.That(ratedRt.DisplayName, Is.EqualTo(Texts.Common.PlayerUnnamed()));
            Assert.That(ratedRt.ModeAndRatingSubtitle, Is.EqualTo(Texts.Sidebar.PlayerRating(Texts.Common.TypingMode(), "12.40")));

            var unrated7k = SongSelectUserPill.Build("Player", KeymodeKey.Vsrg(7), null);
            Assert.That(unrated7k.ModeAndRatingSubtitle, Is.EqualTo(Texts.Sidebar.PlayerRatingMissing(Texts.Common.ModeKeys(7))));
        }

        [Test]
        public void ScoringPopoverHelpersEnforceTabVisibilityOdReadoutAndAbbreviations()
        {
            Assert.That(ScoringPopoverView.SanitizeTab(ScoringPopoverTab.OsuMania, isRhythmTyperMode: true), Is.EqualTo(ScoringPopoverTab.RhythmJudge));
            Assert.That(ScoringPopoverView.SanitizeTab(ScoringPopoverTab.OsuMania, isRhythmTyperMode: false), Is.EqualTo(ScoringPopoverTab.OsuMania));

            Assert.That(ScoringPopoverView.EffectiveOd(useChartOd: true, chartOd: 8.5, overrideOd: 5), Is.EqualTo(8.5));
            Assert.That(ScoringPopoverView.EffectiveOd(useChartOd: false, chartOd: 8.5, overrideOd: 5), Is.EqualTo(5.0));
            Assert.That(ScoringPopoverView.OsuMania300WindowMs(8.0), Is.EqualTo(40.0));
            Assert.That(ScoringPopoverView.OsuManiaLnReleaseWindowMs(8.0), Is.EqualTo(60.0));

            Assert.That(ScoringPopoverView.DeriveAbbreviation("Tournament Strict"), Is.EqualTo("TS"));
            Assert.That(ScoringPopoverView.DeriveAbbreviation("Arcade"), Is.EqualTo("ARC"));
            Assert.That(ScoringPopoverView.DeriveAbbreviation(""), Is.EqualTo("CR"));
            Assert.That(SongSelectHit.IsScoringPopoverAction(SongSelectHit.ScoringManageAllAction), Is.True);
            Assert.That(SongSelectHit.IsScoringPopoverAction(SongSelectHit.RowAction), Is.False);

            // Live timing-window bar definition scales dynamically for osu!mania OD 0..10 and Rhythm Judge R1..R13.
            var od0Bar = ScoringPopoverView.ResolveBarDefinition(
                isRhythmTyperMode: false, isTimedOd: true, effectiveOd: 0.0, rhythmJudgeLevel: null, activeDefinition: null);
            var od7Bar = ScoringPopoverView.ResolveBarDefinition(
                isRhythmTyperMode: false, isTimedOd: true, effectiveOd: 7.0, rhythmJudgeLevel: null, activeDefinition: null);
            Assert.That(od0Bar!.Judgements[1].TimingWindow!.Value.LateMs, Is.EqualTo(64.0).Within(0.05));
            Assert.That(od7Bar!.Judgements[1].TimingWindow!.Value.LateMs, Is.EqualTo(43.0).Within(0.05));

            var r13Bar = ScoringPopoverView.ResolveBarDefinition(
                isRhythmTyperMode: true, isTimedOd: false, effectiveOd: 8.0, rhythmJudgeLevel: 13, activeDefinition: null);
            Assert.That(r13Bar!.Judgements[0].TimingWindow!.Value.LateMs, Is.EqualTo(7.75).Within(0.05));
            Assert.That(r13Bar.Judgements[4].TimingWindow!.Value.LateMs, Is.EqualTo(124.5).Within(0.05));
        }
    }
}
