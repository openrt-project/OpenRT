using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Beatmaps.Filtering;
using static OpenRT.Tests.SearchTestData;

namespace OpenRT.Tests
{
    [TestFixture]
    public class ChartSorterTests
    {
        private static List<string> Sorted(SortMode mode, IEnumerable<BeatmapSet> sets, string query = "", SearchContext? context = null) =>
            Titles(ChartSearch.Run(query, mode, sets, context));

        private static BeatmapSet Simple(string title, string artist = "Artist", string mapper = "Mapper", double bpm = 120, string? key = null, params BeatmapDifficulty[] difficulties) =>
            With(Set(title, artist, mapper, "", bpm, "", key), difficulties.Length > 0 ? difficulties : new[] { Diff("Normal") });

        [Test]
        public void TitlesSortIgnoringCaseWithTheCaseSensitiveOrderBreakingTies()
        {
            var sets = new[] { Simple("cherry"), Simple("banana"), Simple("apple", key: "lower"), Simple("Apple", key: "upper") };

            Assert.That(Sorted(SortMode.Title, sets), Is.EqualTo(new[] { "Apple", "apple", "banana", "cherry" }));
        }

        [Test]
        public void ArtistsSortFirstAndTitlesBreakTies()
        {
            var sets = new[]
            {
                Simple("Zeta", artist: "Beta"),
                Simple("Alpha", artist: "Beta"),
                Simple("Omega", artist: "Alpha"),
                Simple("Kappa", artist: "Gamma")
            };

            Assert.That(Sorted(SortMode.Artist, sets), Is.EqualTo(new[] { "Omega", "Alpha", "Zeta", "Kappa" }));
        }

        [Test]
        public void MappersSortFirstAndTitlesBreakTies()
        {
            var sets = new[]
            {
                Simple("Two", mapper: "bob"),
                Simple("One", mapper: "bob"),
                Simple("Three", mapper: "alice")
            };

            Assert.That(Sorted(SortMode.Mapper, sets), Is.EqualTo(new[] { "Three", "One", "Two" }));
        }

        [Test]
        public void BpmSortsLowestFirstWithTitlesBreakingTies()
        {
            var sets = new[]
            {
                Simple("Fast", bpm: 200),
                Simple("Slow", bpm: 80),
                Simple("B Mid", bpm: 120),
                Simple("A Mid", bpm: 120)
            };

            Assert.That(Sorted(SortMode.Bpm, sets), Is.EqualTo(new[] { "Slow", "A Mid", "B Mid", "Fast" }));
        }

        [Test]
        public void LengthUsesTheLongestDifficultyThatIsStillListed()
        {
            var both = Simple("Both", difficulties: new[] { Diff("Short", stars: 1, lengthMs: 60_000), Diff("Long", stars: 2, lengthMs: 300_000) });
            var middle = Simple("Middle", difficulties: Diff("Only", lengthMs: 200_000));
            var sets = new[] { both, middle };

            Assert.That(Sorted(SortMode.Length, sets), Is.EqualTo(new[] { "Middle", "Both" }));
            Assert.That(Sorted(SortMode.Length, sets, "length<250s"), Is.EqualTo(new[] { "Both", "Middle" }), "the 300 s difficulty is hidden, so the set counts as 60 s");
        }

        [Test]
        public void WithoutARatingSourceTheRatingSortUsesTheHighestListedStarRating()
        {
            var sets = new[]
            {
                Simple("Wide", difficulties: new[] { Diff("a", stars: 1), Diff("b", stars: 7) }),
                Simple("Narrow", difficulties: Diff("c", stars: 4))
            };

            Assert.That(Sorted(SortMode.Rating, sets), Is.EqualTo(new[] { "Narrow", "Wide" }));
            Assert.That(Sorted(SortMode.Rating, sets, "stars<5"), Is.EqualTo(new[] { "Wide", "Narrow" }));
        }

        [Test]
        public void RatingSortsBySetsHighestShownRatingWithUnratedSetsLast()
        {
            var high = Simple("High", difficulties: new[] { Diff("h1", stars: 1), Diff("h2", stars: 1) });
            var low = Simple("Low", difficulties: Diff("l", stars: 9));
            var pending = Simple("Pending", difficulties: Diff("p", stars: 2));
            var partly = Simple("Partly", difficulties: new[] { Diff("x", stars: 1), Diff("y", stars: 1) });
            var shown = new Dictionary<string, double> { ["h1"] = 3.0, ["h2"] = 30.5, ["l"] = 12.0, ["x"] = 20.0 };
            var context = new SearchContext { RatingOf = d => shown.TryGetValue(d.Name, out double value) ? value : null };

            Assert.That(Sorted(SortMode.Rating, new[] { high, low, pending, partly }, "", context),
                Is.EqualTo(new[] { "Low", "Partly", "High", "Pending" }),
                "12 < 20 < 30.5; a pending difficulty counts for nothing, and a set with none is after every rated set; stars on another scale are ignored");
        }

        [Test]
        public void RatingSortFollowsTheRatingTheSourceNamesNotTheStoredStars()
        {
            var sets = new[]
            {
                Simple("Hard on paper", difficulties: Diff("a", stars: 9)),
                Simple("Easy on paper", difficulties: Diff("b", stars: 1))
            };
            var context = new SearchContext { RatingOf = d => d.Name == "a" ? 1.5 : 8.0 };

            Assert.That(Sorted(SortMode.Rating, sets, "", context), Is.EqualTo(new[] { "Hard on paper", "Easy on paper" }));
        }

        [Test]
        public void DateAddedPutsTheNewestSetFirst()
        {
            var old = Simple("A Old");
            var recent = Simple("B Recent");
            var middle = Simple("C Middle");
            var added = new Dictionary<BeatmapSet, DateTime>
            {
                [old] = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                [recent] = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                [middle] = new DateTime(2022, 1, 1, 0, 0, 0, DateTimeKind.Utc)
            };
            var context = new SearchContext { DateAddedOf = s => added[s] };

            Assert.That(Sorted(SortMode.DateAdded, new[] { old, recent, middle }, "", context), Is.EqualTo(new[] { "B Recent", "C Middle", "A Old" }));
        }

        // For a song on disk the date is the file's, so asking for it reads the disk.
        [Test]
        public void AnOrderThatTitlesSettleAsksForNoAddDate()
        {
            int asked = 0;
            var context = new SearchContext { DateAddedOf = _ => { asked++; return default; } };

            Assert.That(Sorted(SortMode.Title, new[] { Simple("b"), Simple("a"), Simple("c") }, "", context), Is.EqualTo(new[] { "a", "b", "c" }));
            Assert.That(asked, Is.Zero);
        }

        [Test]
        public void WithoutAddDatesTheDateSortFallsBackToTitles()
        {
            var sets = new[] { Simple("b"), Simple("a"), Simple("c") };

            Assert.That(Sorted(SortMode.DateAdded, sets), Is.EqualTo(new[] { "a", "b", "c" }));
        }

        [Test]
        public void EqualTitlesFallToTheNewestAddDateThenTheSetKey()
        {
            var oldest = Simple("Same", key: "k1");
            var newest = Simple("Same", key: "k2");
            var tiedB = Simple("Same", key: "k4");
            var tiedA = Simple("Same", key: "k3");
            var added = new Dictionary<BeatmapSet, DateTime>
            {
                [oldest] = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                [newest] = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                [tiedA] = new DateTime(2022, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                [tiedB] = new DateTime(2022, 1, 1, 0, 0, 0, DateTimeKind.Utc)
            };
            var context = new SearchContext { DateAddedOf = s => added[s] };

            var keys = ChartSearch.Run("", SortMode.Title, new[] { oldest, tiedB, newest, tiedA }, context).Select(r => r.Set.SetKey);

            Assert.That(keys, Is.EqualTo(new[] { "k2", "k3", "k4", "k1" }));
        }

        [Test]
        public void SetsThatShareEverySortKeyKeepTheirInputOrderAndLocationDecidesFirst()
        {
            var first = Simple("Same", key: "k");
            var second = Simple("Same", key: "k");
            var elsewhere = Simple("Same", key: "k");
            first.FolderPath = "b";
            second.FolderPath = "b";
            elsewhere.FolderPath = "a";

            var results = ChartSearch.Run("", SortMode.Title, new[] { first, second, elsewhere });

            Assert.That(results.Select(r => r.Set), Is.EqualTo(new[] { elsewhere, first, second }));
        }

        [Test]
        public void SortingIsRepeatableForEveryMode()
        {
            var sets = Enumerable.Range(0, 60)
                .Select(i => Simple($"Song {i % 7}", artist: $"Artist {i % 5}", mapper: $"Mapper {i % 3}", bpm: 100 + i % 4, key: $"key{i}"))
                .ToList();
            var shuffled = sets.OrderBy(s => s.SetKey.GetHashCode()).ToList();

            foreach (var mode in Enum.GetValues<SortMode>())
            {
                var one = ChartSearch.Run("", mode, sets).Select(r => r.Set.SetKey);
                var two = ChartSearch.Run("", mode, shuffled).Select(r => r.Set.SetKey);

                Assert.That(two, Is.EqualTo(one), $"{mode} gives one order whatever the library order");
            }
        }

        [Test]
        public void SortingEmptyAndSingleResultsIsAllowed()
        {
            Assert.That(ChartSearch.Run("", SortMode.Bpm, Array.Empty<BeatmapSet>()), Is.Empty);
            Assert.That(Sorted(SortMode.Rating, new[] { Simple("Only") }), Is.EqualTo(new[] { "Only" }));
        }

        [Test]
        public void DifficultiesAreListedLowestRatingFirst()
        {
            var set = With(Set("Set"), Diff("Hard", stars: 5, id: "3"), Diff("Easy", stars: 1, id: "1"), Diff("Normal", stars: 3, id: "2"));

            var names = ChartSearch.Run("", SortMode.Title, new[] { set }).Single().Difficulties.Select(d => d.Name);

            Assert.That(names, Is.EqualTo(new[] { "Easy", "Normal", "Hard" }));
        }

        [Test]
        public void DifficultiesOrderByTheRhythmRatingWhenKnown()
        {
            var set = With(Set("Set"), Diff("A", stars: 1), Diff("B", stars: 2), Diff("C", stars: 3));
            var context = new SearchContext { RatingOf = d => d.Name switch { "A" => 9.0, "C" => 0.5, _ => null } };

            var names = ChartSearch.Run("", SortMode.Title, new[] { set }, context).Single().Difficulties.Select(d => d.Name);

            Assert.That(names, Is.EqualTo(new[] { "C", "A", "B" }), "B has no rating yet and comes last");
        }

        [Test]
        public void EqualRatingsFallToStarsThenNameThenIdThenInputOrder()
        {
            var set = With(Set("Set"),
                Diff("b", stars: 2, id: "x"),
                Diff("a", stars: 2, id: "y"),
                Diff("a", stars: 2, id: "x"),
                Diff("a", stars: 2, id: "x"));
            var firstDuplicate = set.Difficulties[2];
            var secondDuplicate = set.Difficulties[3];
            var context = new SearchContext { RatingOf = _ => 1.0 };

            var order = ChartSorter.OrderDifficulties(set.Difficulties, context);

            Assert.That(order.Select(d => (d.Name, d.DiffId)), Is.EqualTo(new[] { ("a", "x"), ("a", "x"), ("a", "y"), ("b", "x") }));
            Assert.That(order[0], Is.SameAs(firstDuplicate));
            Assert.That(order[1], Is.SameAs(secondDuplicate));
        }

        [Test]
        public void TheAddDateProviderReadsFilesAndFoldersOnce()
        {
            string root = Path.Combine(Path.GetTempPath(), "openrt-search-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                string archive = Path.Combine(root, "set.rtm");
                File.WriteAllText(archive, "x");
                var archiveTime = new DateTime(2021, 5, 6, 7, 8, 9, DateTimeKind.Utc);
                File.SetLastWriteTimeUtc(archive, archiveTime);

                string folder = Path.Combine(root, "extracted");
                Directory.CreateDirectory(folder);
                var folderTime = new DateTime(2023, 1, 2, 3, 4, 5, DateTimeKind.Utc);
                Directory.SetLastWriteTimeUtc(folder, folderTime);

                var provider = new DateAddedProvider();
                var archived = new BeatmapSet { ArchivePath = archive };
                var extracted = new BeatmapSet { FolderPath = folder };

                Assert.That(provider.Get(archived), Is.EqualTo(archiveTime));
                Assert.That(provider.Get(extracted), Is.EqualTo(folderTime));

                File.SetLastWriteTimeUtc(archive, archiveTime.AddYears(1));
                Assert.That(provider.Get(archived), Is.EqualTo(archiveTime), "answers are kept until Clear");

                provider.Clear();
                Assert.That(provider.Get(archived), Is.EqualTo(archiveTime.AddYears(1)));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Test]
        public void ThePlaceOfASetThatCannotBeReadCountsAsTheOldestDate()
        {
            var provider = new DateAddedProvider();

            Assert.That(provider.Get(new BeatmapSet()), Is.EqualTo(DateTime.MinValue));
            Assert.That(provider.Get(new BeatmapSet { ArchivePath = "/no/such/set.rtm" }), Is.EqualTo(DateTime.MinValue));
            Assert.That(provider.Get(new BeatmapSet { FolderPath = "bad\0path" }), Is.EqualTo(DateTime.MinValue));
        }

        [Test]
        public void RatingSortGroupsByCalculatorScaleAndSharesScaleAcrossInterchangeableLayouts()
        {
            BeatmapDifficulty ManiaDiff(string name, int keys, double rating, ulong scratch = 0UL, bool twoHalves = false) => new()
            {
                Name = name,
                DiffId = name,
                Mode = GameMode.Vsrg,
                KeyCount = keys,
                ScratchMask = scratch,
                TwoHalves = twoHalves,
                StarRating = rating
            };

            var sets = new[]
            {
                Simple("10K Easy", difficulties: ManiaDiff("10k", 10, 5.0)),
                Simple("7K Hard", difficulties: ManiaDiff("7k-hi", 7, 25.0)),
                Simple("4K Hard", difficulties: ManiaDiff("4k-hi", 4, 30.0)),
                Simple("8K Mid", difficulties: ManiaDiff("8k", 8, 16.0)),
                Simple("7K+1 Low", difficulties: ManiaDiff("7k1", 8, 12.0, scratch: 1UL)),
                Simple("4K Double High", difficulties: ManiaDiff("4kd", 8, 20.0, twoHalves: true)),
                Simple("7K Easy", difficulties: ManiaDiff("7k-lo", 7, 10.0)),
                Simple("4K Easy", difficulties: ManiaDiff("4k-lo", 4, 8.0)),
                Simple("9K Mid", difficulties: ManiaDiff("9k", 9, 14.0)),
                Simple("Typing High", difficulties: Diff("typing", stars: 40.0))
            };
            var context = new SearchContext { RatingOf = d => d.StarRating };

            Assert.That(
                Sorted(SortMode.Rating, sets, "", context),
                Is.EqualTo(new[]
                {
                    "Typing High",
                    "4K Easy",
                    "4K Hard",
                    "7K Easy",
                    "7K Hard",
                    "7K+1 Low",
                    "8K Mid",
                    "4K Double High",
                    "9K Mid",
                    "10K Easy"
                }));
        }

        [Test]
        public void MixedScaleSetMaxRatingAndOrderDifficultiesPartitionByScale()
        {
            var mixed4kAnd7k = Simple(
                "Mixed 4K+7K",
                difficulties: new[]
                {
                    new BeatmapDifficulty { Name = "7K 40", DiffId = "d7", Mode = GameMode.Vsrg, KeyCount = 7, StarRating = 40.0 },
                    new BeatmapDifficulty { Name = "4K 10", DiffId = "d4", Mode = GameMode.Vsrg, KeyCount = 4, StarRating = 10.0 }
                });
            var pure4kMid = Simple(
                "Pure 4K 20",
                difficulties: new BeatmapDifficulty { Name = "4K 20", DiffId = "p4", Mode = GameMode.Vsrg, KeyCount = 4, StarRating = 20.0 });

            var context = new SearchContext { RatingOf = d => d.StarRating };
            var results = ChartSearch.Run("", SortMode.Rating, new[] { pure4kMid, mixed4kAnd7k }, context);

            // OrderDifficulties places 4K before 7K, so Mixed 4K+7K has primary scale mania-4k (10.0) and sorts before Pure 4K 20.
            Assert.That(results.Select(r => r.Set.Meta.SongName), Is.EqualTo(new[] { "Mixed 4K+7K", "Pure 4K 20" }));
            Assert.That(results[0].Difficulties.Select(d => d.Name), Is.EqualTo(new[] { "4K 10", "7K 40" }));

            // Interchangeable 8-lane layouts share scale mania-8k in OrderDifficulties.
            var eightLane = new[]
            {
                new BeatmapDifficulty { Name = "8K 18", DiffId = "a", Mode = GameMode.Vsrg, KeyCount = 8, StarRating = 18.0 },
                new BeatmapDifficulty { Name = "4K Double 11", DiffId = "b", Mode = GameMode.Vsrg, KeyCount = 8, TwoHalves = true, StarRating = 11.0 },
                new BeatmapDifficulty { Name = "7K+1 15", DiffId = "c", Mode = GameMode.Vsrg, KeyCount = 8, ScratchMask = 1UL, StarRating = 15.0 }
            };
            var ordered = ChartSorter.OrderDifficulties(eightLane, context);
            Assert.That(ordered.Select(d => d.Name), Is.EqualTo(new[] { "4K Double 11", "7K+1 15", "8K 18" }));
        }

        [Test]
        public void DirectRatingSortIsInvariantToDifficultyPermutationWithinMixedScaleSet()
        {
            var diff7k = new BeatmapDifficulty { Name = "7K 40", DiffId = "d7", Mode = GameMode.Vsrg, KeyCount = 7, StarRating = 40.0 };
            var diff4k = new BeatmapDifficulty { Name = "4K 10", DiffId = "d4", Mode = GameMode.Vsrg, KeyCount = 4, StarRating = 10.0 };
            var mixedSet = Simple("Mixed 4K+7K", difficulties: new[] { diff7k, diff4k });
            var pure4kMid = Simple(
                "Pure 4K 20",
                difficulties: new BeatmapDifficulty { Name = "4K 20", DiffId = "p4", Mode = GameMode.Vsrg, KeyCount = 4, StarRating = 20.0 });
            var context = new SearchContext { RatingOf = d => d.StarRating };

            var orderSevenFirst = new List<FilteredSet>
            {
                new(pure4kMid, pure4kMid.Difficulties),
                new(mixedSet, new[] { diff7k, diff4k })
            };
            var orderFourFirst = new List<FilteredSet>
            {
                new(pure4kMid, pure4kMid.Difficulties),
                new(mixedSet, new[] { diff4k, diff7k })
            };

            ChartSorter.Sort(orderSevenFirst, SortMode.Rating, context);
            ChartSorter.Sort(orderFourFirst, SortMode.Rating, context);

            Assert.That(orderSevenFirst.Select(r => r.Set.Meta.SongName), Is.EqualTo(new[] { "Mixed 4K+7K", "Pure 4K 20" }));
            Assert.That(orderFourFirst.Select(r => r.Set.Meta.SongName), Is.EqualTo(orderSevenFirst.Select(r => r.Set.Meta.SongName)));
        }
    }
}
