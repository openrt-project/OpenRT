using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Beatmaps.Filtering;
using OpenRT.Configuration;
using OpenRT.Formats;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Recording;
using OpenRT.Gameplay.Replay;
using OpenRT.Gameplay.Scoring;
using OpenRT.Input;
using OpenRT.Localization;
using OpenRT.Rating;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Timing;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>The layouts of each number of lanes, what each lists, and a chart played in more than one of them.</summary>
    [TestFixture]
    public class LaneLayoutsTests
    {
        private sealed class SilentSamples : ISamplePlayer
        {
            public void PlaySample(string name, float volume = 1f) { }
        }

        private static readonly KeymodeKey SixK = KeymodeKey.Vsrg(6);
        private static readonly KeymodeKey FiveOne = KeymodeKey.Vsrg(6, 1UL);
        private static readonly KeymodeKey SevenOne = KeymodeKey.Vsrg(8, 1UL);
        private static readonly KeymodeKey EightK = KeymodeKey.Vsrg(8);
        private static readonly KeymodeKey FourDouble = KeymodeKey.Double(8);

        private string root = "";
        private SkinManager skins = null!;

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-lane-layouts-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            skins = new SkinManager(Path.Combine(root, "Skins"));
        }

        [TearDown]
        public void TearDown()
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private static KeymodeKey Named(string name)
        {
            Assert.That(KeymodeKey.TryParse(name, out var layout), Is.True, name);
            return layout;
        }

        [TestCase("4K", "4K")]
        [TestCase("6K", "6K")]
        [TestCase("5K+1", "5K+1")]
        [TestCase("7K+1", "7K+1")]
        [TestCase("8K", "8K")]
        [TestCase("4K Double", "4K Double")]
        [TestCase("10K+2", "10K+2")]
        [TestCase("16K", "16K")]
        [TestCase("5K Double", "5K Double")]
        [TestCase("6K Double", "12K")]
        [TestCase("7K Double", "14K")]
        [TestCase("8K Double", "16K")]
        [TestCase("9K Double", "18K")]
        public void WithoutAChoiceTheLayoutIsOneTheLibraryHasChartsOf(string own, string layout)
        {
            var made = Named(own);

            Assert.That(LaneLayouts.Default.Chosen(made.KeyCount, new[] { made }).Label, Is.EqualTo(layout));
        }

        [TestCase("6K", "6K")]
        [TestCase("8K", "7K+1")]
        [TestCase("16K", "14K+2")]
        [TestCase("12K", "12K")]
        public void TheUsualLayoutComesFirstWhereItHasChartsOrNoneHave(string any, string usual)
        {
            int lanes = Named(any).KeyCount;

            Assert.That(LaneLayouts.UsualLayout(lanes).Label, Is.EqualTo(usual));
            Assert.That(LaneLayouts.Default.Chosen(lanes, Array.Empty<KeymodeKey>()).Label, Is.EqualTo(usual));
            Assert.That(LaneLayouts.Default.Chosen(lanes, KeymodeKey.LayoutsWith(lanes)).Label, Is.EqualTo(usual));
        }

        [Test]
        public void TheLayoutsOfANumberOfLanesAreTheNamedOnesAndAnyOtherTheLibraryHas()
        {
            var fourScratch = Named("4K+1");
            var five = Named("5K");
            var oddEight = KeymodeKey.Vsrg(8, 1UL << 7);

            Assert.That(LaneLayouts.Offered(8, Array.Empty<KeymodeKey>()), Is.EqualTo(new[] { SevenOne, EightK, FourDouble }));
            Assert.That(LaneLayouts.Offered(8, new[] { oddEight, SevenOne }), Does.Contain(oddEight).And.Count.EqualTo(4));
            Assert.That(LaneLayouts.Offered(7, Array.Empty<KeymodeKey>()), Is.EqualTo(new[] { Named("7K") }));
            // Where the game names one keymode with that many lanes, the layouts the library holds are the choice.
            Assert.That(LaneLayouts.Offered(5, new[] { fourScratch }), Is.EqualTo(new[] { fourScratch }));
            Assert.That(LaneLayouts.Offered(5, new[] { fourScratch, five, five }), Is.EqualTo(new[] { fourScratch, five }));
        }

        [Test]
        public void AChoiceHoldsForItsNumberOfLanesAlone()
        {
            var chosen = LaneLayouts.Default.With(SevenOne).With(FourDouble);
            var library = new[] { SevenOne, FiveOne, SixK };

            Assert.That(chosen.Chosen(8, library), Is.EqualTo(FourDouble), "though no chart is made for it");
            Assert.That(chosen.Chosen(6, library), Is.EqualTo(SixK));
            Assert.That(chosen.Choices, Is.EqualTo(new[] { FourDouble }));
            Assert.That(chosen.With(FourDouble), Is.SameAs(chosen));
            Assert.That(chosen.With(KeymodeKey.Typing), Is.SameAs(chosen));
            Assert.That(LaneLayouts.Default.With(Named("4K+1")).Chosen(5, new[] { Named("5K") }), Is.EqualTo(Named("5K")),
                "a choice that is no longer offered");
        }

        [Test]
        public void ALayoutListsItsOwnChartsAndThoseSwitchedOn()
        {
            var shown = LaneLayouts.Default.WithShown(SevenOne, EightK, true);

            foreach (var own in new[] { SevenOne, EightK, FourDouble })
                Assert.That(LaneLayouts.Default.Shows(own, own), Is.True, own.Label);
            Assert.That(LaneLayouts.Default.Shows(SevenOne, EightK), Is.False);
            Assert.That(shown.Shows(SevenOne, EightK), Is.True);
            Assert.That(shown.Shows(EightK, SevenOne), Is.False, "a switch is for the layout it stands at");
            Assert.That(shown.Shows(SevenOne, FourDouble), Is.False);
            Assert.That(shown.AlsoShown, Is.EqualTo(new[] { (SevenOne, EightK) }));
            Assert.That(shown.WithShown(SevenOne, EightK, false).Shows(SevenOne, EightK), Is.False);
            Assert.That(shown.WithShown(SevenOne, EightK, true), Is.SameAs(shown));
            Assert.That(shown.WithShown(SevenOne, SevenOne, false), Is.SameAs(shown), "its own charts stay");
            Assert.That(shown.WithShown(SevenOne, FiveOne, true), Is.SameAs(shown), "another number of lanes");
            Assert.That(shown.Shows(KeymodeKey.Typing, KeymodeKey.Typing), Is.True);
        }

        [TestCase("12K", "6K Double")]
        [TestCase("14K", "7K Double")]
        [TestCase("16K", "8K Double")]
        [TestCase("18K", "9K Double")]
        public void ChartsThatOsuPlaysAsTwoHalvesAreListedWithOneBlockUntilThatIsSwitchedOff(string block, string halves)
        {
            var (one, two) = (Named(block), Named(halves));
            var off = LaneLayouts.Default.WithShown(one, two, false);

            Assert.That(LaneLayouts.Default.Shows(one, two), Is.True);
            Assert.That(LaneLayouts.Default.Shows(two, one), Is.False);
            Assert.That(LaneLayouts.Default.WithShown(one, two, true), Is.SameAs(LaneLayouts.Default));
            Assert.That(off.Shows(one, two), Is.False);
            Assert.That(off.Hidden, Is.EqualTo(new[] { (one, two) }));
            Assert.That(off.With(two).Shows(one, two), Is.False, "another choice keeps the switch");
            Assert.That(off.Chosen(one.KeyCount, new[] { two }), Is.EqualTo(one), "a switch moves no tab to another layout");
            var opened = off.Opening(two, new[] { two });
            Assert.That((opened.Shows(one, two), opened.Hidden.Any(), opened.AlsoShown.Any()), Is.EqualTo((true, false, false)));
        }

        [Test]
        public void OsuMapsOfMoreThanTenKeysStayInTheListTheyWereIn()
        {
            var library = new[] { Library("6K Double", "10K+2") };
            var tabs = new SongSelectKeymodeTabs();
            tabs.Rebuild(library);
            var twelve = tabs.Tabs.Single(tab => tab.Keymode.KeyCount == 12);

            Assert.That((twelve.Keymode.Label, twelve.ChartCount, twelve.ListedCount), Is.EqualTo(("12K", 2, 1)));
            Assert.That(twelve.AlsoShow, Is.EqualTo(new[] { new LayoutSwitch(Named("10K+2"), false), new LayoutSwitch(Named("6K Double"), true) }));
            Assert.That(ChartSearch.Run("", SortMode.Title, library, activeKeymode: twelve.Keymode, layouts: tabs.Choices)
                .SelectMany(found => found.Difficulties).Select(d => d.Name), Is.EqualTo(new[] { "6K Double chart" }));
        }

        [Test]
        public void AChartIsReachedInTheLayoutInUseWhereThatListsItAndElseInItsOwn()
        {
            var library = new[] { SevenOne, EightK, FourDouble };
            var eight = LaneLayouts.Default.With(EightK);

            Assert.That(eight.LayoutFor(EightK, library), Is.EqualTo(EightK));
            Assert.That(eight.LayoutFor(SevenOne, library), Is.EqualTo(SevenOne));
            Assert.That(eight.WithShown(EightK, SevenOne, true).LayoutFor(SevenOne, library), Is.EqualTo(EightK));
            Assert.That(eight.LayoutFor(Named("4K+1"), library), Is.EqualTo(Named("4K+1")), "a chart the library does not hold");
            Assert.That(eight.LayoutFor(KeymodeKey.Typing, library), Is.EqualTo(KeymodeKey.Typing));
        }

        private static BeatmapSet Library(params string[] layouts)
        {
            var set = new BeatmapSet { Meta = new BeatmapMeta { SongName = "Song", ArtistName = "Artist", Mapper = "Mapper" } };
            foreach (string name in layouts)
            {
                var own = Named(name);
                set.Difficulties.Add(new BeatmapDifficulty
                {
                    Name = name + " chart",
                    Mode = own.Mode,
                    KeyCount = own.KeyCount,
                    ScratchMask = own.ScratchMask,
                    TwoHalves = own.IsDouble,
                    ParentSet = set
                });
            }
            return set;
        }

        [Test]
        public void ATabCountsEveryChartOfItsLanesAndIsNamedByTheLayoutInUse()
        {
            var library = new[] { Library("6K", "5K+1", "7K+1", "4K Double") };
            var tabs = new SongSelectKeymodeTabs();
            tabs.Rebuild(library);

            Assert.That(Counts(), Is.EqualTo("Typing 0/0, 4K 0/0, 6K 2/1, 7K 0/0, 7K+1 2/1"));
            Assert.That(tabs.Tabs.Select(tab => tab.HasLayouts), Is.EqualTo(new[] { false, false, true, false, true }));
            Assert.That(tabs.Tabs[2].Layouts, Is.EqualTo(new[] { FiveOne, SixK }));
            Assert.That(Switches(4), Is.EqualTo("4K Double off"), "one for each other layout the library has charts of");

            tabs.Choices = LaneLayouts.Default.With(FiveOne).With(FourDouble).WithShown(FourDouble, EightK, true);

            Assert.That(Counts(), Is.EqualTo("Typing 0/0, 4K 0/0, 5K+1 2/1, 7K 0/0, 4K Double 2/1"));
            Assert.That(Switches(4), Is.EqualTo("7K+1 off, 8K on"), "one switched on can still be switched off");
            Assert.That(tabs.Tabs.Select(tab => tab.ListedCount), Is.EqualTo(new[] { 0, 0, 1, 0, 1 }), "what each layout lists");
            tabs.Rebuild(library);
            Assert.That(Counts(), Is.EqualTo("Typing 0/0, 4K 0/0, 5K+1 2/1, 7K 0/0, 4K Double 2/1"), "read anew");
            tabs.Choices = tabs.Choices.WithShown(FourDouble, SevenOne, true);
            Assert.That(tabs.Tabs[4].ListedCount, Is.EqualTo(2));

            string Counts() => string.Join(", ", tabs.Tabs.Select(tab => $"{tab.Keymode.Label} {tab.ChartCount}/{tab.SongCount}"));
            string Switches(int tab) => string.Join(", ",
                tabs.Tabs[tab].AlsoShow!.Select(other => $"{other.Layout.Label} {(other.On ? "on" : "off")}"));
        }

        [Test]
        public void ASearchListsWhatTheLayoutListsAndItsWordsNarrowByOwnLayout()
        {
            var library = new[] { Library("6K", "5K+1", "7K+1", "4K Double") };
            var all = LaneLayouts.Default.WithShown(EightK, SevenOne, true).WithShown(EightK, FourDouble, true);

            Assert.That(Found("", SixK, null), Is.EqualTo(new[] { "6K chart" }));
            Assert.That(Found("", FiveOne, null), Is.EqualTo(new[] { "5K+1 chart" }));
            Assert.That(Found("", SixK, LaneLayouts.Default.WithShown(SixK, FiveOne, true)), Is.EqualTo(new[] { "5K+1 chart", "6K chart" }));
            Assert.That(Found("", EightK, null), Is.Empty);
            Assert.That(Found("", EightK, all), Is.EqualTo(new[] { "4K Double chart", "7K+1 chart" }));
            Assert.That(Found("double", EightK, all), Is.EqualTo(new[] { "4K Double chart" }));
            Assert.That(Found("4k double", EightK, all), Is.EqualTo(new[] { "4K Double chart" }));
            Assert.That(Found("4K+4K", EightK, all), Is.EqualTo(new[] { "4K Double chart" }), "as the game writes it");
            Assert.That(Found("5k+5k", EightK, all), Is.Empty, "another number of lanes");
            Assert.That(Found("7K+1", EightK, all), Is.EqualTo(new[] { "7K+1 chart" }));
            Assert.That(Found("7k+1", SixK, all), Is.Empty);
            Assert.That(Found("4k double", null, null), Is.EqualTo(new[] { "4K Double chart" }));
            Assert.That(ChartSearch.FilterDifficulties(library[0], EightK, all).Select(d => d.Name),
                Is.EqualTo(new[] { "7K+1 chart", "4K Double chart" }));

            string[] Found(string query, KeymodeKey? mode, LaneLayouts? layouts) =>
                ChartSearch.Run(query, SortMode.Title, library, activeKeymode: mode, layouts: layouts)
                    .SelectMany(found => found.Difficulties).Select(d => d.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        }

        [TestCase("6K+6K", "6K Double")]
        [TestCase("6k double", "6K Double")]
        [TestCase("8k+8k", "8K Double")]
        [TestCase("8K Double", "8K Double")]
        [TestCase("10K+2", "10K+2")]
        [TestCase("double", "10K+2, 14K+2, 6K Double, 8K Double")]
        [TestCase("6k double scratch", "")]
        public void TheNameOfTwoHalvesFindsNoLayoutWithAScratch(string query, string found)
        {
            var library = new[] { Library("12K+1", "10K+2", "6K Double", "14K+2", "8K Double") };

            var names = ChartSearch.Run(query, SortMode.Title, library).SelectMany(set => set.Difficulties)
                .Select(chart => chart.Keymode.Label).OrderBy(name => name, StringComparer.Ordinal);

            Assert.That(string.Join(", ", names), Is.EqualTo(found));
        }

        [Test]
        public void TheWordDoubleStillFindsTitles()
        {
            var set = Library("4K");
            set.Meta.SongName = "Double Rainbow";

            Assert.That(ChartSearch.Run("double", SortMode.Title, new[] { set }), Has.Count.EqualTo(1));
        }

        [Test]
        public void TheMusicScreenNamesTheKeymodeEachChartBelongsTo()
        {
            var set = Library("5K+1", "9K Double");
            set.SetKey = "song";
            set.AudioFilePath = Path.Combine(root, "audio.ogg");

            var song = MusicSongList.Build(new[] { set }).Songs.Single();

            Assert.That(song.Modes.Select(m => m.Label), Is.EqualTo(new[] { "5K+1", "9K Double" }));
        }

        [Test]
        public void TheLayoutsChosenAndTheirSwitchesAreKeptWithTheSettings()
        {
            using (var store = new SettingsStore(root, _ => { }))
            {
                var settings = new VsrgSettings(_ => { });
                settings.BindTo(store);
                settings.ChooseLayout(FiveOne);
                settings.ChooseLayout(EightK);
                settings.ChooseLayout(SevenOne);
                settings.SetShown(SevenOne, EightK, true);
                settings.SetShown(SevenOne, FourDouble, true);
                settings.SetShown(SevenOne, FourDouble, false);
                settings.SetShown(FourDouble, SevenOne, true);
                settings.SetShown(Named("12K"), Named("6K Double"), false);
                settings.SetShown(Named("14K"), Named("7K Double"), false);
                settings.SetShown(Named("14K"), Named("7K Double"), true);
            }

            using var again = new SettingsStore(root, _ => { });
            var restarted = new VsrgSettings(_ => { });
            restarted.BindTo(again);
            Assert.That(restarted.Layouts.Choices, Is.EqualTo(new[] { FiveOne, SevenOne }), "the usual layout is a choice too");
            Assert.That(restarted.Layouts.AlsoShown, Is.EqualTo(new[] { (SevenOne, EightK), (FourDouble, SevenOne) }));
            Assert.That(restarted.Layouts.Hidden, Is.EqualTo(new[] { (Named("12K"), Named("6K Double")) }));
        }

        [Test]
        public void UnknownOrDamagedChoicesFallBack()
        {
            File.WriteAllText(Path.Combine(root, SettingsStore.FileName),
                """{"modes":{"vsrg":{"layouts":{"6":"99K","8":"6K","10":5,"Nine":"9K","12":"10K+2","16":"16K"},"""
                + """ "alsoShow":{"7K+1":["8K","5K+1",7,"7K+1"],"99K":["8K"],"8K":"7K+1"},"""
                + """ "hide":{"7K+1":["8K"],"12K":["6K Double","10K+2"]}}}}""");
            var warnings = new List<string>();
            using var store = new SettingsStore(root, _ => { });
            var settings = new VsrgSettings(warnings.Add);

            settings.BindTo(store);

            Assert.That(settings.Layouts.Choices, Is.EqualTo(new[] { Named("10K+2"), Named("16K") }));
            Assert.That(settings.Layouts.AlsoShown, Is.EqualTo(new[] { (SevenOne, EightK) }));
            Assert.That(settings.Layouts.Hidden, Is.EqualTo(new[] { (Named("12K"), Named("6K Double")) }));
            Assert.That(warnings, Has.Count.EqualTo(11), "one for each value left out");
            Assert.That(warnings, Has.All.Contains("ERR_SETTINGS_VALUE_INVALID"));
        }

        [TestCase("""{"modes":{"vsrg":{"layouts":7}}}""")]
        [TestCase("""{"modes":{"vsrg":{"alsoShow":["5K+1"]}}}""")]
        public void ChoicesThatAreNoObjectFallBack(string file)
        {
            File.WriteAllText(Path.Combine(root, SettingsStore.FileName), file);
            var warnings = new List<string>();
            using var store = new SettingsStore(root, _ => { });
            var settings = new VsrgSettings(warnings.Add);

            settings.BindTo(store);

            Assert.That((settings.Layouts.Choices.Count(), settings.Layouts.AlsoShown.Count()), Is.EqualTo((0, 0)));
            Assert.That(warnings, Has.Count.EqualTo(1));
        }

        [TestCase("true", true, 0)]
        [TestCase("false", false, 0)]
        [TestCase("null", false, 0)]
        [TestCase("\"yes\"", false, 1)]
        public void SplittingRatingsByLayoutIsOffUntilTheFileSaysTrue(string value, bool split, int warned)
        {
            File.WriteAllText(Path.Combine(root, SettingsStore.FileName), $$$$"""{"modes":{"vsrg":{"splitRatings":{{{{value}}}}}}}""");
            var warnings = new List<string>();
            using (var store = new SettingsStore(root, _ => { }))
            {
                var settings = new VsrgSettings(warnings.Add);
                settings.BindTo(store);
                Assert.That((settings.SplitRatings.Value, warnings.Count), Is.EqualTo((split, warned)));
                settings.SplitRatings.Value = !split;
            }

            using var again = new SettingsStore(root, _ => { });
            var restarted = new VsrgSettings(_ => { });
            restarted.BindTo(again);
            Assert.That(restarted.SplitRatings.Value, Is.EqualTo(!split));
        }

        [Test]
        public void TheRatingOfAChartDoesNotDependOnWhereItIsPlayed()
        {
            var (_, chart) = Chart(FiveOne);
            double? Rated()
            {
                using var cache = new RatingCache(Path.Combine(root, "ratings.json"), persist: false);
                return cache.RateNow(chart).RatingAt(1.0)!.Sr;
            }
            double? before = Rated();
            Assert.That(before, Is.Not.Null);

            foreach (var mode in KeymodeKey.LayoutsWith(6))
            {
                var session = Play(chart, mode, VsrgModFlags.Mirror);
                Assert.That(chart.Keymode, Is.EqualTo(FiveOne), mode.Label);
                Assert.That(session.Mode.ActiveDifficulty!.Keymode, Is.EqualTo(FiveOne), mode.Label);
                Assert.That(Rated(), Is.EqualTo(before), mode.Label);
            }
        }

        [TestCase("1", false)]
        [TestCase(MultiKeyRatingCalculator.DefaultCalcVersion, true)]
        public void ARatingCachedBeforeLaneLayoutsIsWorkedOutAgain(string version, bool kept)
        {
            var (_, chart) = Chart(SevenOne);
            using var database = OpenRtDatabase.Open(Path.Combine(root, "data"), writable: true);
            var store = new RatingStore(database);
            var scope = new RatingScope(GameMode.Vsrg, 8, MultiKeyRatingCalculator.DefaultCalcId, version);
            var ratings = new ChartRatings
            {
                ChartHash = chart.ChartHash,
                OverallDifficulty = RatingCache.InputOdOf(chart),
                TempoBpm = RatingCache.InputTempoOf(chart),
                TimingHash = RatingCache.InputTimingHashOf(chart),
                At = RatingCache.Rates.Select(rate => new RateRating { Rate = rate, Rr = 14.0, RrStatus = RatingStatus.Rated, Sr = 14.0 }).ToList()
            };
            store.SaveChanges(scope, new Dictionary<string, ChartRatings> { [RatingCache.KeyOf(chart)] = ratings }, Array.Empty<string>());

            using var cache = new RatingCache(store, persist: false);

            Assert.That(cache.TryGet(chart, out _), Is.EqualTo(kept));
        }

        [Test]
        public void AMarkedAndAnUnmarkedCopyOfOneChartAreEachRatedOnItsOwn()
        {
            var (_, plain) = Chart(EightK);
            var (_, marked) = Chart(SevenOne);
            Assert.That(marked.ChartHash, Is.EqualTo(plain.ChartHash));
            using var cache = new RatingCache(Path.Combine(root, "ratings.json"), persist: false, rater: difficulty => new ChartRatings
            {
                ChartHash = difficulty.ChartHash,
                At = { new RateRating { Rate = 1.0, Rr = difficulty.ScratchMask == 0UL ? 10.0 : 12.0, RrStatus = RatingStatus.Rated } }
            });

            cache.RateNow(plain);
            Assert.That(cache.TryGet(marked, out _), Is.False, "the marked copy is not rated yet");
            cache.RateNow(marked);

            Assert.That((cache.RatingAt(plain, 1.0)!.Rr, cache.RatingAt(marked, 1.0)!.Rr), Is.EqualTo(((double?)10.0, (double?)12.0)));
        }

        [TestCase("8K", "4K Double")]
        [TestCase("8K", "7K+1")]
        [TestCase("10K", "5K Double")]
        [TestCase("6K Double", "10K+2")]
        public void TheKeyOfARatingNamesTheWholeLayout(string one, string other)
        {
            var (_, first) = Chart(Named(one));
            var (_, second) = Chart(Named(other));
            Assert.That(second.ChartHash, Is.EqualTo(first.ChartHash));

            Assert.That(RatingCache.KeyOf(second), Is.Not.EqualTo(RatingCache.KeyOf(first)));
            Assert.That(new[] { first, second }.Select(RatingCache.KeyOf), Has.All.StartsWith(first.ChartHash));
        }

        [Test]
        public void ARatingOfOneBlockIsNotTakenForItsCopyInTwoHalves()
        {
            var (_, block) = Chart(EightK);
            var (_, halves) = Chart(FourDouble);
            using var cache = new RatingCache(Path.Combine(root, "ratings.json"), persist: false, rater: difficulty => new ChartRatings
            {
                ChartHash = difficulty.ChartHash,
                At = { new RateRating { Rate = 1.0, Rr = difficulty.TwoHalves ? 12.0 : 10.0, RrStatus = RatingStatus.Rated } }
            });

            cache.RateNow(block);
            Assert.That(cache.TryGet(halves, out _), Is.False, "the copy in two halves is not rated yet");
            cache.RateNow(halves);

            Assert.That((cache.RatingAt(block, 1.0)!.Rr, cache.RatingAt(halves, 1.0)!.Rr), Is.EqualTo(((double?)10.0, (double?)12.0)));
        }

        // A rate that was rated and one that is read from the closest rate.
        [TestCase("7K+1", 1.0)]
        [TestCase("7K+1", 1.2)]
        [TestCase("4K Double", 1.0)]
        [TestCase("4K Double", 1.2)]
        public void TheSkillsetsOfAKeymodeAreThoseOfTheCopyMadeForIt(string layout, double rate)
        {
            var (_, plain) = Chart(EightK);
            var (_, marked) = Chart(Named(layout));
            using var database = OpenRtDatabase.Open(Path.Combine(root, "data"), writable: true);
            var store = new RatingStore(database);
            var scope = new RatingScope(GameMode.Vsrg, 8, MultiKeyRatingCalculator.DefaultCalcId, MultiKeyRatingCalculator.DefaultCalcVersion);
            ChartRatings Skilled(double stream) => new()
            {
                ChartHash = plain.ChartHash,
                At = RatingCache.Rates.Select(rated => new RateRating
                {
                    Rate = rated, Rr = stream, Sr = stream, RrStatus = RatingStatus.Rated,
                    Skillsets = new SkillsetRatings(stream, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0)
                }).ToList()
            };
            var saved = new Dictionary<string, ChartRatings>();
            saved[RatingCache.KeyOf(plain)] = Skilled(10.0);
            saved[RatingCache.KeyOf(marked)] = Skilled(12.0);
            store.SaveChanges(scope, saved, Array.Empty<string>());
            var provider = new RatingStoreSkillsetProvider(store);
            double Stream(BeatmapDifficulty chart, KeymodeKey page) =>
                provider.GetSkillsets(chart.ChartHash, chart.RatingHash, page, rate, 95.0)!.Single(value => value.Label == ProfileSkillsetLabels.Stream).Value;

            Assert.That(Stream(marked, Named(layout)) / Stream(plain, EightK), Is.EqualTo(1.2).Within(1e-9));
        }

        [TestCase(1UL, 0, "", "", "")]
        [TestCase(0UL, 1, "", "8K", "")]
        [TestCase(0UL, 2, "", "4K Double", "")]
        [TestCase(0UL, 1, "mirror", "8K", " MIRROR")]
        public void AScoreRowNamesTheKeymodeOfAPlayInAnotherLayout(ulong scratches, int halves, string mods, string layout, string then)
        {
            var record = new PlayRecord
            {
                Mode = GameMode.Vsrg,
                KeyCount = 8,
                ScratchMask = scratches,
                Halves = halves,
                Mods = mods,
                PlaybackRate = 1.0,
                PlayedAtUtc = "2026-12-01T00:00:00.000Z"
            };

            var row = Game.ProjectScoreRow(record, isR7: false, new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero), chartLayout: SevenOne);

            Assert.That(row.Words!.Mods, Is.EqualTo(layout.Length == 0 ? "" : TextNames.Mode(Named(layout)) + then));
        }

        // Every own layout a file can give, with a keymode other than its own that has as many lanes.
        private static IEnumerable<TestCaseData> Pairs()
        {
            foreach (var (own, mode) in new[]
            {
                ("5K+1", "6K"), ("6K", "5K+1"), ("7K+1", "8K"), ("7K+1", "4K Double"), ("4K Double", "8K"), ("4K Double", "7K+1"),
                ("10K", "5K Double"), ("10K+2", "12K"), ("12K", "10K+2"), ("14K+2", "16K"), ("18K", "9K Double"), ("9K Double", "18K")
            })
            {
                foreach (var mods in new[] { VsrgModFlags.None, VsrgModFlags.Mirror, VsrgModFlags.Random })
                    yield return new TestCaseData(own, mode, mods, 1.0, OrtrReplay.RulesetVsrgContinuous);
            }
            yield return new TestCaseData("5K+1", "6K", VsrgModFlags.Mirror, 1.25, OrtrReplay.RulesetRhythmJudgeLanes);
            yield return new TestCaseData("7K+1", "4K Double", VsrgModFlags.Random, 0.75, OrtrReplay.RulesetVsrgTimedOd);
        }

        [TestCaseSource(nameof(Pairs))]
        public void TheSamePressesByLaneGiveTheSameResultInBothKeymodes(string ownName, string otherName, VsrgModFlags mods,
            double speed, ulong ruleset)
        {
            var own = Named(ownName);
            var other = Named(otherName);
            var (_, chart) = Chart(own);

            var there = Play(chart, own, mods, speed, ruleset);
            var here = Play(chart, other, mods, speed, ruleset);

            Assert.That(here.Mode.Keymode, Is.EqualTo(other));
            Assert.That(Judged(here.Summary), Is.EqualTo(Judged(there.Summary)));

            // Mirror and random leave the scratches of the keymode played in where they are.
            var moved = here.Mode.ActiveDifficulty!.Notes;
            for (int i = 0; i < chart.Notes.Count; i++)
            {
                bool scratch = other.RoleOf(chart.Notes[i].Column) == LaneRole.Scratch;
                Assert.That(other.RoleOf(moved[i].Column) == LaneRole.Scratch, Is.EqualTo(scratch), $"note {i}");
                if (scratch) Assert.That(moved[i].Column, Is.EqualTo(chart.Notes[i].Column), $"note {i}");
            }

            // The replay keeps the keymode, and is watched and judged again in it.
            using var stream = new MemoryStream();
            OrtrPackage.Write(stream, here.Replay);
            stream.Position = 0;
            var replay = OrtrPackage.Read(stream).Replay;
            Assert.That(VsrgGameMode.KeymodeOf(replay), Is.EqualTo(other));

            var (judgedAgain, stored) = OrtrPackage.RejudgeVsrg(replay, chart);
            Assert.That(stored.MatchesStoredResults, Is.True, stored.MismatchDetail);
            Assert.That(Judged(judgedAgain), Is.EqualTo(Judged(here.Summary)));

            var watching = new VsrgGameMode(skins, new SilentSamples(), new ScoreProcessor());
            var player = new ReplayPlayer(replay);
            watching.BeginSession(new GameModeSessionConfig
            {
                Set = chart.ParentSet!,
                Difficulty = chart,
                Keymode = own,
                PlaybackRate = player.PlaybackRate,
                VsrgRulesetId = replay.Ruleset,
                ReplayPlayer = player
            });
            for (double t = 0.0; t <= EndMs; t += 8.0) watching.Update(t, 8.0);
            watching.Finish(EndMs, wallClockMs: 60_000.0);

            Assert.That(watching.Keymode, Is.EqualTo(other), "the keymode asked for does not change a replay");
            Assert.That(Judged(watching.GetCurrentSummary()!), Is.EqualTo(Judged(here.Summary)));
        }

        [Test]
        public void AChartPlayedInTwoKeymodesHasOneScoreListAndAPlayInEach()
        {
            var (_, chart) = Chart(SevenOne);
            using var database = OpenRtDatabase.Open(Path.Combine(root, "data"), writable: true);
            var store = new PlayStore(database);
            var records = new[] { SevenOne, FourDouble, EightK }.Select((mode, i) =>
                PlayEvaluator.Evaluate(Play(chart, mode, VsrgModFlags.None).Replay, $"Replays/{i}.ortr", new string((char)('1' + i), 64), 1, 1,
                    chart.ParentSet, chart)).ToArray();
            store.UpsertBatchAsync(records).GetAwaiter().GetResult();

            var listed = store.GetTopPlaysForChart(chart.ChartHash);
            Assert.That(listed.Select(p => p.PlayedIn), Is.EquivalentTo(new[] { SevenOne, FourDouble, EightK }));

            var together = new ProfileSummaryService(store);
            var apart = new ProfileSummaryService(store, splitByLayout: () => true);
            foreach (var mode in new[] { SevenOne, FourDouble, EightK })
            {
                Assert.That(together.GetModeSummary(mode).TotalPlays, Is.EqualTo(3), mode.Label);
                Assert.That(apart.GetModeSummary(mode).TotalPlays, Is.EqualTo(1), mode.Label);
            }
            Assert.That(together.GetModeTabs().Where(tab => tab.PlayCount > 0).Select(tab => tab.Keymode), Is.EqualTo(new[] { SevenOne }));
            Assert.That(apart.GetModeTabs().Where(tab => tab.PlayCount > 0).Select(tab => tab.Keymode),
                Is.EqualTo(new[] { SevenOne, EightK, FourDouble }));
        }

        private const double EndMs = 4200.0;

        private static (BeatmapSet Set, BeatmapDifficulty Chart) Chart(KeymodeKey own)
        {
            var chart = new BeatmapDifficulty
            {
                Name = own.Label,
                Mode = GameMode.Vsrg,
                KeyCount = own.KeyCount,
                ScratchMask = own.ScratchMask,
                TwoHalves = own.IsDouble,
                OverallDifficulty = 8.0,
                ChartHash = new string('a', 64),
                IsLoaded = true,
                TimingPoints = new List<TimingPoint> { new() { Time = TimeSpan.Zero, Bpm = 120.0 } }
            };
            // Each lane once, then a hold in the first and the last lane.
            for (int lane = 0; lane < own.KeyCount; lane++)
            {
                chart.Notes.Add(new HitNote { Column = (byte)lane, StartTime = At(500 + lane * 100), EndTime = At(500 + lane * 100), TypeString = "tap" });
            }
            chart.Notes.Add(new HitNote { Column = 0, StartTime = At(2600), EndTime = At(3200), TypeString = "hold" });
            chart.Notes.Add(new HitNote { Column = (byte)(own.KeyCount - 1), StartTime = At(3400), EndTime = At(3700), TypeString = "hold" });
            var set = new BeatmapSet { Meta = new BeatmapMeta { SongName = "Song" } };
            chart.ParentSet = set;
            chart.RatingHash = RatingHash.Of(chart, set.Meta);
            set.Difficulties.Add(chart);
            return (set, chart);

            static TimeSpan At(double ms) => TimeSpan.FromMilliseconds(ms);
        }

        // Plays the chart in a keymode with that keymode's own keys, each note pressed a little off its time by the same
        // amount whatever the keymode.
        private (VsrgGameMode Mode, VsrgJudgeSummary Summary, OrtrReplay Replay) Play(BeatmapDifficulty chart, KeymodeKey keymode, VsrgModFlags mods,
            double speed = 1.0, ulong ruleset = OrtrReplay.RulesetVsrgContinuous)
        {
            var keys = VsrgKeybindMap.CreateDefault(keymode);
            var mode = new VsrgGameMode(skins, new SilentSamples(), new ScoreProcessor());
            mode.BeginSession(new GameModeSessionConfig
            {
                Set = chart.ParentSet!,
                Difficulty = chart,
                Keymode = keymode,
                PlaybackRate = speed,
                JudgeLevel = 5,
                VsrgRulesetId = ruleset,
                VsrgModFlags = mods,
                ActiveModIds = mods == VsrgModFlags.None ? Array.Empty<string>() : new[] { mods == VsrgModFlags.Mirror ? "mirror" : "random" },
                RandomSeed = 1234,
                KeybindMap = keys,
                ReplayRecorder = new ReplayRecorder(),
                RecordReplay = true,
                ProfileId = "0123456789abcdef0123456789abcdef"
            });

            var inputs = mode.ActiveDifficulty!.Notes.SelectMany((note, i) =>
            {
                double press = note.StartTime.TotalMilliseconds + (i % 7 - 3) * 11.0;
                double release = note.EndTime > note.StartTime ? note.EndTime.Value.TotalMilliseconds + 7.0 : press + 40.0;
                Key key = keys.GetBinding(note.Column).PrimaryKey;
                return new[] { (At: press, Key: key, Down: true), (At: release, Key: key, Down: false) };
            }).OrderBy(input => input.At).ToList();

            int next = 0;
            for (double t = 0.0; t <= EndMs; t += 8.0)
            {
                long ticks = InputTiming.MillisecondsToTicks(t);
                for (; next < inputs.Count && inputs[next].At <= t; next++)
                {
                    long raw = InputTiming.MillisecondsToTicks(inputs[next].At);
                    if (inputs[next].Down) mode.HandleKeyDown(inputs[next].Key, repeat: false, raw, t);
                    else mode.HandleKeyUp(inputs[next].Key, raw, t, t);
                }
                mode.Update(t, 8.0);
            }

            var replay = mode.Finish(EndMs, wallClockMs: 6000.0)!;
            return (mode, mode.GetCurrentSummary()!, replay);
        }

        private static (long, long, int, int, int, int, int, int, int, int) Judged(VsrgJudgeSummary s) =>
            (s.Score, s.AccuracyE5, s.MaxCombo, s.Marvelous, s.Perfect, s.Great, s.Good, s.Bad, s.Miss, s.HoldDrops);
    }
}
