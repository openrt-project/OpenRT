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
using OpenRT.Rating;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Timing;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>Which keymode lists which charts, and a chart played in more than one of them.</summary>
    [TestFixture]
    public class ModeListsTests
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
            root = Path.Combine(Path.GetTempPath(), "openrt-mode-lists-" + Guid.NewGuid().ToString("N"));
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

        [TestCase("6K", "6K")]
        [TestCase("5K+1", "6K")]
        [TestCase("7K+1", "7K+1")]
        [TestCase("4K Double", "4K Double")]
        [TestCase("8K", "8K")]
        [TestCase("10K", "10K")]
        [TestCase("5K Double", "5K Double")]
        [TestCase("12K", "12K")]
        [TestCase("10K+2", "12K")]
        [TestCase("14K+2", "14K+2")]
        [TestCase("16K", "16K")]
        [TestCase("18K", "18K")]
        [TestCase("9K Double", "18K")]
        [TestCase("4K", "4K")]
        public void AtFirstAChartStandsInItsHomeAlone(string own, string mode)
        {
            var layout = Named(own);

            Assert.That(ModeLists.Default.ModesOf(layout).Select(m => m.Label), Is.EqualTo(new[] { mode }));
            foreach (var other in KeymodeKey.LayoutsWith(layout.KeyCount))
                Assert.That(ModeLists.Default.Lists(other, layout), Is.EqualTo(other.Label == mode), other.Label);
            Assert.That(ModeLists.Default.ModeOf(layout).Label, Is.EqualTo(mode));
        }

        [Test]
        public void AChartCanStandInSeveralKeymodesAndTheHomeCanLetItGo()
        {
            var both = ModeLists.Default.With(FiveOne, FiveOne, true);
            Assert.That(both.ModesOf(FiveOne), Is.EqualTo(new[] { FiveOne, SixK }));
            Assert.That(both.ModeOf(FiveOne), Is.EqualTo(SixK), "the home, while it lists the chart");
            Assert.That(both.PlayIn(FiveOne, FiveOne), Is.EqualTo(FiveOne), "the chosen keymode");
            Assert.That(both.PlayIn(FiveOne, KeymodeKey.Vsrg(4)), Is.EqualTo(SixK), "a keymode that does not list it is no choice");

            var moved = both.With(SixK, FiveOne, false);
            Assert.That(moved.ModesOf(FiveOne), Is.EqualTo(new[] { FiveOne }));
            Assert.That(moved.ModeOf(FiveOne), Is.EqualTo(FiveOne));
            Assert.That(moved.Lists(SixK, SixK), Is.True, "only that list loses it");
            Assert.That(moved.IsOnlyPlace(FiveOne, FiveOne), Is.True);
            Assert.That(moved.With(SixK, FiveOne, true).With(FiveOne, FiveOne, false).Choices, Is.Empty);
        }

        [Test]
        public void NoChartLeavesTheLibraryWhenEveryKeymodeIsToldToHideItsLayout()
        {
            foreach (int lanes in Enumerable.Range(1, KeymodeKey.MaxVsrgKeyCount))
            {
                var layouts = KeymodeKey.LayoutsWith(lanes);
                foreach (var own in layouts)
                {
                    var lists = layouts.Aggregate(ModeLists.Default, (all, mode) => all.With(mode, own, false));

                    Assert.That(lists.ModesOf(own), Is.EqualTo(new[] { own.Home }), own.Label);
                    Assert.That(lists.Lists(own.Home, own), Is.True, own.Label);
                    Assert.That(lists.IsOnlyPlace(own.Home, own), Is.True, own.Label);
                }
            }
        }

        [Test]
        public void AKeymodeOnlyListsLayoutsWithItsNumberOfLanes()
        {
            var lists = ModeLists.Default.With(SevenOne, FiveOne, true);

            Assert.That(lists.Lists(SevenOne, FiveOne), Is.False);
            Assert.That(lists.Lists(KeymodeKey.Typing, KeymodeKey.Typing), Is.True);
            Assert.That(lists.Lists(KeymodeKey.Typing, SixK), Is.False);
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
        public void TabsAndTheirCountsFollowWhatEachKeymodeLists()
        {
            var library = new[] { Library("6K", "5K+1", "7K+1", "4K Double") };

            var tabs = SongSelectKeymodeTabs.BuildTabs(library);
            Assert.That(Counts(tabs), Is.EqualTo("Typing 0/0, 4K 0/0, 6K 2/1, 7K 0/0, 7K+1 1/1, 4K Double 1/1"));

            var lists = ModeLists.Default.With(FiveOne, FiveOne, true).With(EightK, SevenOne, true).With(EightK, FourDouble, true);
            tabs = SongSelectKeymodeTabs.BuildTabs(library, lists);
            Assert.That(Counts(tabs), Is.EqualTo("Typing 0/0, 4K 0/0, 5K+1 1/1, 6K 2/1, 7K 0/0, 7K+1 1/1, 8K 2/1, 4K Double 1/1"));

            tabs = SongSelectKeymodeTabs.BuildTabs(library, lists.With(SixK, FiveOne, false));
            Assert.That(Counts(tabs), Is.EqualTo("Typing 0/0, 4K 0/0, 5K+1 1/1, 6K 1/1, 7K 0/0, 7K+1 1/1, 8K 2/1, 4K Double 1/1"));

            static string Counts(IReadOnlyList<SongSelectKeymodeTab> tabs) =>
                string.Join(", ", tabs.Select(tab => $"{tab.Keymode.Label} {tab.ChartCount}/{tab.SongCount}"));
        }

        [Test]
        public void ASearchLooksAtTheOwnLayoutInsideTheChosenKeymode()
        {
            var library = new[] { Library("6K", "5K+1", "7K+1", "4K Double") };
            var eight = ModeLists.Default.With(EightK, SevenOne, true).With(EightK, FourDouble, true);

            Assert.That(Found("", SixK, ModeLists.Default), Is.EqualTo(new[] { "5K+1 chart", "6K chart" }));
            Assert.That(Found("5k+1", SixK, ModeLists.Default), Is.EqualTo(new[] { "5K+1 chart" }));
            Assert.That(Found("6k", SixK, ModeLists.Default), Is.EqualTo(new[] { "5K+1 chart", "6K chart" }), "by lanes");
            Assert.That(Found("double", EightK, eight), Is.EqualTo(new[] { "4K Double chart" }));
            Assert.That(Found("4k double", EightK, eight), Is.EqualTo(new[] { "4K Double chart" }));
            Assert.That(Found("7K+1", EightK, eight), Is.EqualTo(new[] { "7K+1 chart" }));
            Assert.That(Found("7k+1", SixK, ModeLists.Default), Is.Empty);
            Assert.That(Found("4k double", null, ModeLists.Default), Is.EqualTo(new[] { "4K Double chart" }));

            string[] Found(string query, KeymodeKey? mode, ModeLists lists) =>
                ChartSearch.Run(query, SortMode.Title, library, activeKeymode: mode, lists: lists)
                    .SelectMany(found => found.Difficulties).Select(d => d.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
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

            Assert.That(song.Modes.Select(m => m.Label), Is.EqualTo(new[] { "6K", "18K" }));
        }

        [Test]
        public void TheChoicesAreKeptWithTheSettings()
        {
            using (var store = new SettingsStore(root, _ => { }))
            {
                var settings = new VsrgSettings(_ => { });
                settings.BindTo(store);
                settings.SetListed(FiveOne, FiveOne, true);
                settings.SetListed(SixK, FiveOne, false);
            }

            using var again = new SettingsStore(root, _ => { });
            var restarted = new VsrgSettings(_ => { });
            restarted.BindTo(again);
            Assert.That(restarted.Lists.ModesOf(FiveOne), Is.EqualTo(new[] { FiveOne }));
        }

        [Test]
        public void UnknownNamesInASettingsFileKeepTheDefaults()
        {
            File.WriteAllText(Path.Combine(root, SettingsStore.FileName),
                """{"modes":{"vsrg":{"lists":{"6K":{"5K+1":false,"99K":true},"Nine":{"6K":true},"7K+1":{"6K":true},"5K+1":{"5K+1":"yes"}}}}}""");
            var warnings = new List<string>();
            using var store = new SettingsStore(root, _ => { });
            var settings = new VsrgSettings(warnings.Add);

            settings.BindTo(store);

            Assert.That(settings.Lists.Choices, Is.EqualTo(new[] { (SixK, FiveOne, false) }));
            Assert.That(settings.Lists.ModesOf(FiveOne), Is.EqualTo(new[] { SixK }), "no other keymode lists it, so the home does");
            Assert.That(warnings, Has.Count.EqualTo(4));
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
                At = RatingCache.Rates.Select(rate => new RateRating { Rate = rate, Rr = 14.0, RrStatus = RatingStatus.Rated, Sr = 14.0 }).ToList()
            };
            store.SaveChanges(scope, new Dictionary<string, ChartRatings> { [chart.ChartHash] = ratings }, Array.Empty<string>());

            using var cache = new RatingCache(store, persist: false);

            Assert.That(cache.TryGet(chart, out _), Is.EqualTo(kept));
        }

        [TestCase(1UL, 0, "", "")]
        [TestCase(0UL, 1, "", "8K")]
        [TestCase(0UL, 2, "", "4K Double")]
        [TestCase(0UL, 1, "mirror", "8K MIRROR")]
        public void AScoreRowNamesTheKeymodeOfAPlayMadeAnotherWay(ulong scratches, int halves, string mods, string said)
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

            Assert.That(row.Words!.Mods, Is.EqualTo(said));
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

            var profile = new ProfileSummaryService(store);
            foreach (var mode in new[] { SevenOne, FourDouble, EightK })
                Assert.That(profile.GetModeSummary(mode).TotalPlays, Is.EqualTo(1), mode.Label);
            Assert.That(profile.GetModeTabs().Where(tab => tab.PlayCount > 0).Select(tab => tab.Keymode),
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
                PlayerName = "Mira"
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
