using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Beatmaps.Filtering;
using OpenRT.Framework.Graphics;
using OpenRT.Rating;
using OpenRT.UI.Kit;
using static OpenRT.Tests.SearchTestData;

namespace OpenRT.Tests
{
    /// <summary>The rating song select shows: which one, at which speed, its text, and the search and sort that use it.</summary>
    [TestFixture]
    public class ShownRatingTests
    {
        private string folder = "";

        [SetUp]
        public void CreateFolder()
        {
            folder = Path.Combine(Path.GetTempPath(), "openrt-shown-rating-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
        }

        [TearDown]
        public void DeleteFolder()
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }

        private static RateRating At(double rate, double? rr, double? sr, RatingStatus status = RatingStatus.Rated) =>
            new() { Rate = rate, Rr = rr, RrStatus = status, Sr = sr };

        // Rating values by difficulty name and rate: RR = base * rate, stars = base / 3 * rate.
        private static ChartRatings Ratings(double baseRr) => new()
        {
            At =
            {
                At(0.75, baseRr * 0.75, baseRr / 3 * 0.75),
                At(1.0, baseRr, baseRr / 3),
                At(1.5, baseRr * 1.5, baseRr / 3 * 1.5)
            }
        };

        private (RatingCache Cache, ShownRatings Shown) Open(Func<BeatmapDifficulty, ChartRatings?> rater)
        {
            var cache = new RatingCache(Path.Combine(folder, "ratings.json"), persist: false,
                rater: d => rater(d) ?? new ChartRatings { Failed = true });
            return (cache, new ShownRatings(cache));
        }

        private static BeatmapSet Library(string title, params BeatmapDifficulty[] difficulties) => Set(title, difficulties: difficulties);

        [Test]
        public void ARatedDifficultyShowsItsRhythmRatingAtTheSelectedSpeed()
        {
            var set = Library("Song", Diff("a"));
            var (cache, shown) = Open(_ => Ratings(20));
            using var owned = cache;
            cache.RateNow(set.Difficulties[0]);

            shown.Rate = 0.75;
            Assert.That(shown.Of(set.Difficulties[0]), Is.EqualTo(ShownRating.Rated(RatingKind.Rhythm, 15)));
            shown.Rate = 1.0;
            Assert.That(shown.Of(set.Difficulties[0]), Is.EqualTo(ShownRating.Rated(RatingKind.Rhythm, 20)));
            shown.Rate = 1.5;
            Assert.That(shown.Of(set.Difficulties[0]), Is.EqualTo(ShownRating.Rated(RatingKind.Rhythm, 30)));
        }

        [Test]
        public void TheOfficialSettingShowsTheStarRatingAtTheSameSpeed()
        {
            var set = Library("Song", Diff("a"));
            var (cache, shown) = Open(_ => Ratings(30));
            using var owned = cache;
            cache.RateNow(set.Difficulties[0]);
            shown.Official = true;

            shown.Rate = 0.75;
            Assert.That(shown.Of(set.Difficulties[0]), Is.EqualTo(ShownRating.Rated(RatingKind.Official, 7.5)));
            shown.Rate = 1.5;
            Assert.That(shown.Of(set.Difficulties[0]), Is.EqualTo(ShownRating.Rated(RatingKind.Official, 15)));
            shown.Official = false;
            Assert.That(shown.Of(set.Difficulties[0]).Kind, Is.EqualTo(RatingKind.Rhythm));
        }

        [Test]
        public void ADifficultyNotRatedYetIsPendingAndRatedOnceItsTurnComes()
        {
            var set = Library("Song", Diff("a"));
            var (cache, shown) = Open(_ => Ratings(10));
            using var owned = cache;

            Assert.That(shown.Of(set.Difficulties[0]), Is.EqualTo(ShownRating.Pending(RatingKind.Rhythm)));
            shown.Official = true;
            Assert.That(shown.Of(set.Difficulties[0]), Is.EqualTo(ShownRating.Pending(RatingKind.Official)));

            cache.RateNow(set.Difficulties[0]);
            Assert.That(shown.Of(set.Difficulties[0]).State, Is.EqualTo(ShownState.Rated));
        }

        [Test]
        public void ABeyondHumanChartAThatCannotBeRatedAndAMissingStarRatingAreUnrated()
        {
            var set = Library("Song", Diff("beyond"), Diff("failed"), Diff("nostars"));
            var (cache, shown) = Open(d => d.Name switch
            {
                "beyond" => new ChartRatings { At = { At(1.0, null, 4.0, RatingStatus.Unrated) } },
                "failed" => null,
                _ => new ChartRatings { At = { At(1.0, 12.0, null) } }
            });
            using var owned = cache;
            foreach (var difficulty in set.Difficulties) cache.RateNow(difficulty);

            Assert.That(shown.Of(set.Difficulties[0]), Is.EqualTo(ShownRating.Unrated(RatingKind.Rhythm)), "beyond human play");
            Assert.That(shown.Of(set.Difficulties[1]), Is.EqualTo(ShownRating.Unrated(RatingKind.Rhythm)), "a chart that could not be rated");
            Assert.That(shown.Of(set.Difficulties[2]), Is.EqualTo(ShownRating.Rated(RatingKind.Rhythm, 12)));

            shown.Official = true;
            Assert.That(shown.Of(set.Difficulties[0]), Is.EqualTo(ShownRating.Rated(RatingKind.Official, 4)), "the official star rating exists for a chart RR leaves unrated");
            Assert.That(shown.Of(set.Difficulties[2]), Is.EqualTo(ShownRating.Unrated(RatingKind.Official)), "the official calculation failed");
        }

        [Test]
        public void ARateTheCacheDoesNotHaveIsUnratedNotInterpolated()
        {
            var set = Library("Song", Diff("a"));
            var (cache, shown) = Open(_ => Ratings(10));
            using var owned = cache;
            cache.RateNow(set.Difficulties[0]);

            shown.Rate = 1.25;

            Assert.That(shown.Of(set.Difficulties[0]).State, Is.EqualTo(ShownState.Unrated));
        }

        [Test]
        public void LabelsOfRatedPendingAndUnratedRatings()
        {
            var rated = ShownRating.Rated(RatingKind.Rhythm, 24.372);
            Assert.That(rated.ChipText, Is.EqualTo(Texts.SongSelect.GameRatingShort("24.37")));
            Assert.That(rated.TileLabel, Is.EqualTo(Texts.SongSelect.GameRating()));
            Assert.That(rated.TileValue, Is.EqualTo("24.37"));
            Assert.That(rated.ShowsStar, Is.False);

            var stars = ShownRating.Rated(RatingKind.Official, 8.1749);
            Assert.That(stars.ChipText, Is.EqualTo("8.17"));
            Assert.That(stars.TileLabel, Is.EqualTo(Texts.SongSelect.OriginalRating()));
            Assert.That(stars.TileValue, Is.EqualTo("8.17"));
            Assert.That(stars.ShowsStar, Is.True);

            var pendingRr = ShownRating.Pending(RatingKind.Rhythm);
            Assert.That(pendingRr.ChipText, Is.EqualTo(Texts.SongSelect.GameRatingShort(ShownRating.PendingText)));
            Assert.That(pendingRr.TileValue, Is.EqualTo("…"));
            var pendingStars = ShownRating.Pending(RatingKind.Official);
            Assert.That(pendingStars.ChipText, Is.EqualTo("…"));
            Assert.That(pendingStars.ShowsStar, Is.True);
            Assert.That(pendingStars.TileLabel, Is.EqualTo(Texts.SongSelect.OriginalRating()));

            foreach (var kind in new[] { RatingKind.Rhythm, RatingKind.Official })
            {
                var unrated = ShownRating.Unrated(kind);
                Assert.That(unrated.ChipText, Is.EqualTo(Texts.Common.RatingMissing()));
                Assert.That(unrated.TileValue, Is.EqualTo(Texts.Common.RatingMissing()));
                Assert.That(unrated.ShowsStar, Is.False);
            }
        }

        [Test]
        public void TheShownNumberIsCutToTwoDecimalsSoTheSearchSeesWhatTheRowShows()
        {
            var rating = ShownRating.Rated(RatingKind.Rhythm, 7.999);

            Assert.That(rating.ChipText, Is.EqualTo(Texts.SongSelect.GameRatingShort("7.99")));
            Assert.That(rating.SearchValue, Is.EqualTo(7.99));
            Assert.That(ShownRating.Rated(RatingKind.Rhythm, 2.3).ChipText, Is.EqualTo(Texts.SongSelect.GameRatingShort("2.30")), "2.3 is stored as 2.29999...");
            Assert.That(ShownRating.Pending(RatingKind.Rhythm).SearchValue, Is.Null);
            Assert.That(ShownRating.Unrated(RatingKind.Rhythm).SearchValue, Is.Null);
            Assert.That(ShownRating.Rated(RatingKind.Rhythm, double.NaN).State, Is.EqualTo(ShownState.Unrated));
        }

        [Test]
        public void RhythmRatingColoursFollowBandsOfFiveLevels()
        {
            Assert.That(UiSkin.RhythmRatingColour(0.0), Is.EqualTo(Colour4.FromHex("#10B981")));
            Assert.That(UiSkin.RhythmRatingColour(4.99), Is.EqualTo(UiSkin.RhythmRatingColour(0.5)));
            Assert.That(UiSkin.RhythmRatingColour(5.0), Is.EqualTo(Colour4.FromHex("#22D3EE")));
            Assert.That(UiSkin.RhythmRatingColour(24.37), Is.EqualTo(Colour4.FromHex("#C084FC")));
            Assert.That(UiSkin.RhythmRatingColour(40.0), Is.EqualTo(Colour4.FromHex("#F5F5F5")));
            Assert.That(UiSkin.RhythmRatingColour(900.0), Is.EqualTo(UiSkin.RhythmRatingColour(40.0)), "the last band covers everything above");
            Assert.That(UiSkin.RhythmRatingColour(-3.0), Is.EqualTo(UiSkin.RhythmRatingColour(0.0)));
        }

        // A library with a known rating per difficulty at each speed: "Low" is easy, "High" hard, "Pending" not rated yet.
        private (RatingCache Cache, ShownRatings Shown, List<BeatmapSet> Library) SearchLibrary()
        {
            var low = Library("Low", Diff("low1", stars: 9), Diff("low2", stars: 9));
            var high = Library("High", Diff("high", stars: 1));
            var pending = Library("Pending", Diff("later", stars: 5));
            var baseRr = new Dictionary<string, double> { ["low1"] = 4.0, ["low2"] = 6.0, ["high"] = 10.0 };
            var (cache, shown) = Open(d => Ratings(baseRr[d.Name]));
            foreach (var set in new[] { low, high })
            {
                foreach (var difficulty in set.Difficulties) cache.RateNow(difficulty);
            }
            return (cache, shown, new List<BeatmapSet> { low, high, pending });
        }

        private static List<string> Names(IEnumerable<FilteredSet> found) => found.SelectMany(f => f.Difficulties).Select(d => d.Name).ToList();

        private static SearchContext ContextOf(ShownRatings shown) => new() { RatingOf = d => shown.Of(d).SearchValue };

        [TestCase("rr")]
        [TestCase("star")]
        [TestCase("stars")]
        [TestCase("sr")]
        public void EveryRatingKeywordFiltersByTheShownRating(string keyword)
        {
            var (cache, shown, library) = SearchLibrary();
            using var owned = cache;

            Assert.That(Names(ChartSearch.Run($"{keyword}>=6", SortMode.Title, library, ContextOf(shown))), Is.EquivalentTo(new[] { "low2", "high" }));
            Assert.That(Names(ChartSearch.Run($"{keyword}<6", SortMode.Title, library, ContextOf(shown))), Is.EqualTo(new[] { "low1" }),
                "the pending difficulty matches neither side, whatever its stored stars say");
        }

        [Test]
        public void RepeatingAKeywordGivesARangeAtTheActiveSpeed()
        {
            var (cache, shown, library) = SearchLibrary();
            using var owned = cache;
            var context = ContextOf(shown);

            Assert.That(Names(ChartSearch.Run("rr>=4 rr<8", SortMode.Title, library, context)), Is.EquivalentTo(new[] { "low1", "low2" }));

            shown.Rate = 1.5;
            Assert.That(Names(ChartSearch.Run("rr>=4 rr<8", SortMode.Title, library, context)), Is.EqualTo(new[] { "low1" }), "6, 9 and 15 at double time");
            Assert.That(Names(ChartSearch.Run("rr>=9 rr<10", SortMode.Title, library, context)), Is.EqualTo(new[] { "low2" }));
            Assert.That(Names(ChartSearch.Run("sr>=9 star<=9.5", SortMode.Title, library, context)), Is.EqualTo(new[] { "low2" }), "the star keywords compare the same shown value");

            shown.Rate = 0.75;
            Assert.That(Names(ChartSearch.Run("rr>=3 rr<=4.5", SortMode.Title, library, context)), Is.EquivalentTo(new[] { "low1", "low2" }), "3 and 4.5 at half time");
        }

        [Test]
        public void TheOfficialSettingChangesWhatTheStarKeywordsCompare()
        {
            var (cache, shown, library) = SearchLibrary();
            using var owned = cache;
            var context = ContextOf(shown);
            shown.Official = true;

            Assert.That(Names(ChartSearch.Run("stars>=3", SortMode.Title, library, context)), Is.EqualTo(new[] { "high" }), "stars are a third of RR here: 1.33, 2, 3.33");
            Assert.That(Names(ChartSearch.Run("rr>=3", SortMode.Title, library, context)), Is.EqualTo(new[] { "high" }), "rr compares the same shown value");
        }

        [Test]
        public void TheRatingSortOrdersByTheShownRatingAtTheActiveSpeedWithPendingSetsLast()
        {
            var (cache, shown, library) = SearchLibrary();
            using var owned = cache;
            var context = ContextOf(shown);

            Assert.That(ChartSearch.Run("", SortMode.Rating, library, context).Select(f => f.Set.Meta.SongName), Is.EqualTo(new[] { "Low", "High", "Pending" }));
            Assert.That(Names(ChartSearch.Run("", SortMode.Rating, library, context)), Is.EqualTo(new[] { "low1", "low2", "high", "later" }));
        }

        [Test]
        public void TheRatingSortFollowsTheSpeedAndTheKind()
        {
            var low = Library("Steady", Diff("steady", stars: 1));
            var spiky = Library("Spiky", Diff("spiky", stars: 1));
            var (cache, shown) = Open(d => d.Name == "steady"
                ? new ChartRatings { At = { At(0.75, 10, 4), At(1.0, 10, 4), At(1.5, 10, 4) } }
                : new ChartRatings { At = { At(0.75, 5, 9), At(1.0, 12, 3), At(1.5, 20, 2) } });
            using var owned = cache;
            foreach (var difficulty in low.Difficulties.Concat(spiky.Difficulties)) cache.RateNow(difficulty);
            var library = new[] { low, spiky };
            var context = ContextOf(shown);

            shown.Rate = 1.0;
            Assert.That(ChartSearch.Run("", SortMode.Rating, library, context).Select(f => f.Set.Meta.SongName), Is.EqualTo(new[] { "Steady", "Spiky" }));
            shown.Rate = 0.75;
            Assert.That(ChartSearch.Run("", SortMode.Rating, library, context).Select(f => f.Set.Meta.SongName), Is.EqualTo(new[] { "Spiky", "Steady" }));
            shown.Official = true;
            Assert.That(ChartSearch.Run("", SortMode.Rating, library, context).Select(f => f.Set.Meta.SongName), Is.EqualTo(new[] { "Steady", "Spiky" }), "4 stars against 9 at half time");
        }
    }
}
