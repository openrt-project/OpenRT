using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Beatmaps.Filtering;
using static OpenRT.Tests.SearchTestData;

namespace OpenRT.Tests
{
    [TestFixture]
    public class FilterMatcherTests
    {
        private BeatmapSet starlight = null!;
        private BeatmapSet nightDrive = null!;
        private BeatmapSet starIsBorn = null!;
        private List<BeatmapSet> library = null!;

        [SetUp]
        public void SetUp()
        {
            starlight = With(
                Set("Starlight", "Neon Band", "alice", "electronic dance", 180, "English"),
                Diff("Easy", stars: 2.0, od: 3, notes: 100, lengthMs: 60_000),
                Diff("Insane", stars: 5.5, od: 8, notes: 600, holds: 50, lengthMs: 120_000));

            nightDrive = With(
                Set("Night Drive", "The Band", "bob", "rock, guitar solo", 120, "Japanese"),
                Diff("Normal", stars: 3.0, od: 5, notes: 200, lengthMs: 150_000),
                Diff("Hard", stars: 4.37, od: 7, notes: 400, typing: 2, lengthMs: 180_000));

            starIsBorn = With(
                Set("A Star Is Born", "Solo Artist", "carol", "", 90),
                Diff("Expert", stars: 6.2, od: 9, notes: 900, lengthMs: 240_000));

            library = new List<BeatmapSet> { starlight, nightDrive, starIsBorn };
        }

        private List<string> Run(string query, SearchContext? context = null) =>
            Titles(ChartSearch.Run(query, SortMode.Title, library, context));

        private List<string> Difficulties(string query, string title, SearchContext? context = null) =>
            ChartSearch.Run(query, SortMode.Title, library, context)
                .Single(r => r.Set.Meta.SongName == title)
                .Difficulties.Select(d => d.Name).ToList();

        [Test]
        public void AnEmptyQueryListsEverySetWithEveryDifficulty()
        {
            var results = ChartSearch.Run("", SortMode.Title, library);

            Assert.That(results.Sum(r => r.Difficulties.Count), Is.EqualTo(5));
            Assert.That(results, Has.Count.EqualTo(3));
        }

        [Test]
        public void EveryFreeTextTermMustMatch()
        {
            Assert.That(Run("band"), Is.EqualTo(new[] { "Night Drive", "Starlight" }));
            Assert.That(Run("band night"), Is.EqualTo(new[] { "Night Drive" }));
            Assert.That(Run("night band"), Is.EqualTo(new[] { "Night Drive" }));
            Assert.That(Run("neon drive"), Is.Empty, "the terms match different sets");
        }

        [Test]
        public void FreeTextMatchesTitleArtistMapperTagsAndDifficultyName()
        {
            Assert.That(Run("starlight"), Is.EqualTo(new[] { "Starlight" }));
            Assert.That(Run("solo"), Is.EqualTo(new[] { "A Star Is Born", "Night Drive" }), "artist of one set, tag of another");
            Assert.That(Run("alice"), Is.EqualTo(new[] { "Starlight" }));
            Assert.That(Run("dance"), Is.EqualTo(new[] { "Starlight" }));
            Assert.That(Run("expert"), Is.EqualTo(new[] { "A Star Is Born" }));
        }

        [Test]
        public void FreeTextMatchesIgnoreCase()
        {
            Assert.That(Run("NIGHT dRiVe"), Is.EqualTo(new[] { "Night Drive" }));
        }

        [Test]
        public void ATermInsideASetNameKeepsTheDifficultiesThatMatchOnlyBecauseOfIt()
        {
            Assert.That(Difficulties("night", "Night Drive"), Is.EqualTo(new[] { "Normal", "Hard" }));
        }

        [Test]
        public void AnUnquotedTermIsASubstringAndAQuotedOneIsolated()
        {
            Assert.That(Run("star"), Is.EqualTo(new[] { "A Star Is Born", "Starlight" }));
            Assert.That(Run("\"star\""), Is.EqualTo(new[] { "A Star Is Born" }));
        }

        [Test]
        public void AFullPhraseMustEqualAWholeField()
        {
            Assert.That(Run("\"Night Drive\"!"), Is.EqualTo(new[] { "Night Drive" }));
            Assert.That(Run("\"night drive\"!"), Is.EqualTo(new[] { "Night Drive" }));
            Assert.That(Run("\"Night\"!"), Is.Empty);
        }

        [TestCase("\"arti\"", false)]
        [TestCase("\"artist\"", true)]
        [TestCase("\"solo artist\"", true)]
        [TestCase("\"solo\"!", false)]
        [TestCase("\"Solo Artist\"!", true)]
        [TestCase("\"solo artist\"!", true)]
        [TestCase("\"\\\"", false)]
        [TestCase("\"c++\"", false)]
        public void QuoteModesMatchTheDocumentedSyntax(string query, bool shown)
        {
            Assert.That(Run(query).Contains("A Star Is Born"), Is.EqualTo(shown));
        }

        [Test]
        public void AnIsolatedPhraseEndingInPunctuationStillMatchesBeforeASpace()
        {
            var cpp = With(Set("C++ Remix"), Diff("Normal"));

            var results = ChartSearch.Run("\"c++\" \"remix\"", SortMode.Title, new[] { cpp });

            Assert.That(results, Has.Count.EqualTo(1));
        }

        [Test]
        public void ArtistKeywordFiltersTheArtistOnly()
        {
            Assert.That(Run("artist=band"), Is.EqualTo(new[] { "Night Drive", "Starlight" }));
            Assert.That(Run("artist=\"the band\""), Is.EqualTo(new[] { "Night Drive" }));
            Assert.That(Run("artist=\"band\""), Is.EqualTo(new[] { "Night Drive", "Starlight" }));
            Assert.That(Run("artist=\"the band\"!"), Is.EqualTo(new[] { "Night Drive" }));
            Assert.That(Run("artist=alice"), Is.Empty, "alice is a mapper");
        }

        [Test]
        public void NotEqualExcludesMatchingFields()
        {
            Assert.That(Run("artist!=band"), Is.EqualTo(new[] { "A Star Is Born" }));
            Assert.That(Run("artist!:\"the band\""), Is.EqualTo(new[] { "A Star Is Born", "Starlight" }));
            Assert.That(Run("title!=star"), Is.EqualTo(new[] { "Night Drive" }));
        }

        [Test]
        public void KeywordsAndFreeTextCombine()
        {
            Assert.That(Run("band artist!=neon"), Is.EqualTo(new[] { "Night Drive" }));
            Assert.That(Run("star mapper=carol"), Is.EqualTo(new[] { "A Star Is Born" }));
        }

        [Test]
        public void MapperAliasesFilterTheMapper()
        {
            Assert.That(Run("mapper=bob"), Is.EqualTo(new[] { "Night Drive" }));
            Assert.That(Run("creator=bob"), Is.EqualTo(new[] { "Night Drive" }));
            Assert.That(Run("author=bob"), Is.EqualTo(new[] { "Night Drive" }));
        }

        [Test]
        public void KeywordsAreCaseInsensitiveAndOrdinal()
        {
            Assert.That(Run("ARTIST=NEON"), Is.EqualTo(new[] { "Starlight" }));
        }

        [Test]
        public void TagKeywordTestsEachTagSeparately()
        {
            Assert.That(Run("tag=rock"), Is.EqualTo(new[] { "Night Drive" }));
            Assert.That(Run("tag=\"guitar solo\"!"), Is.EqualTo(new[] { "Night Drive" }), "tags split on commas");
            Assert.That(Run("tag=\"guitar\""), Is.EqualTo(new[] { "Night Drive" }));
            Assert.That(Run("tag=elec"), Is.EqualTo(new[] { "Starlight" }));
            Assert.That(Run("tag=\"elec\""), Is.Empty);
            Assert.That(Run("tag=\"dance\"!"), Is.EqualTo(new[] { "Starlight" }), "tags without commas split on spaces");
        }

        [Test]
        public void SeveralTagConditionsMustAllHold()
        {
            Assert.That(Run("tag=dance tag=electronic"), Is.EqualTo(new[] { "Starlight" }));
            Assert.That(Run("tag=dance tag=rock"), Is.Empty);
        }

        [Test]
        public void ExcludingATagKeepsSetsWithoutThatTag()
        {
            Assert.That(Run("tag!=rock"), Is.EqualTo(new[] { "A Star Is Born", "Starlight" }), "a set with no tags has nothing to exclude");
            Assert.That(Run("tag!=guitar tag!=electronic"), Is.EqualTo(new[] { "A Star Is Born" }));
        }

        [Test]
        public void LanguageKeywordFiltersTheLanguage()
        {
            Assert.That(Run("language=english"), Is.EqualTo(new[] { "Starlight" }));
            Assert.That(Run("language!=english"), Is.EqualTo(new[] { "A Star Is Born", "Night Drive" }));
        }

        [Test]
        public void ASetListsOnlyTheDifficultiesThatMatch()
        {
            var results = ChartSearch.Run("stars>4", SortMode.Title, library);

            Assert.That(results.Select(r => r.Set.Meta.SongName), Is.EqualTo(new[] { "A Star Is Born", "Night Drive", "Starlight" }));
            Assert.That(Difficulties("stars>4", "Starlight"), Is.EqualTo(new[] { "Insane" }));
            Assert.That(Difficulties("stars>4", "Night Drive"), Is.EqualTo(new[] { "Hard" }));
            Assert.That(starlight.Difficulties, Has.Count.EqualTo(2), "the library is not changed by a search");
        }

        [Test]
        public void ASetWithNoMatchingDifficultyIsLeftOut()
        {
            Assert.That(Run("stars>6"), Is.EqualTo(new[] { "A Star Is Born" }));
            Assert.That(Run("stars>7"), Is.Empty);
        }

        [Test]
        public void ASetWithoutDifficultiesIsNeverListed()
        {
            library.Add(Set("Empty Set"));

            Assert.That(Run(""), Has.No.Member("Empty Set"));
        }

        [Test]
        public void ARangeOfTwoConditionsKeepsTheDifficultiesBetweenThem()
        {
            Assert.That(Difficulties("stars>3 stars<5", "Night Drive"), Is.EqualTo(new[] { "Hard" }), "3.0 is not above 3");
            Assert.That(Run("stars>3 stars<5"), Is.EqualTo(new[] { "Night Drive" }));
        }

        [TestCase("stars=3", "Night Drive")]
        [TestCase("stars=4.37", "Night Drive")]
        [TestCase("stars=4.3", null)]
        [TestCase("stars!=3", "Night Drive")]
        [TestCase("stars>=6.2", "A Star Is Born")]
        [TestCase("stars<=2", "Starlight")]
        [TestCase("sr<2", null)]
        public void StarConditionsCompareExactly(string query, string? expectedTitle)
        {
            var titles = Run(query);

            if (expectedTitle == null)
                Assert.That(titles, Is.Empty);
            else
                Assert.That(titles, Does.Contain(expectedTitle));
        }

        [Test]
        public void StarsAreFlooredToTwoDecimalsBeforeComparing()
        {
            var edge = With(Set("Edge"), Diff("Normal", stars: 4.999), Diff("Hard", stars: 2.3));

            Assert.That(ChartSearch.Run("stars<5", SortMode.Title, new[] { edge }).Single().Difficulties, Has.Count.EqualTo(2), "4.999 shows as 4.99");
            Assert.That(ChartSearch.Run("stars>=5", SortMode.Title, new[] { edge }), Is.Empty);
            Assert.That(ChartSearch.Run("stars=4.99", SortMode.Title, new[] { edge }).Single().Difficulties.Single().Name, Is.EqualTo("Normal"));
            Assert.That(ChartSearch.Run("stars=2.3", SortMode.Title, new[] { edge }).Single().Difficulties.Single().Name, Is.EqualTo("Hard"));
        }

        [Test]
        public void BpmIsReadFromTheSetAndAllowsHalfABeatOfSlack()
        {
            Assert.That(Run("bpm>=180"), Is.EqualTo(new[] { "Starlight" }));
            Assert.That(Run("bpm<100"), Is.EqualTo(new[] { "A Star Is Born" }));
            Assert.That(Run("bpm=120"), Is.EqualTo(new[] { "Night Drive" }));
            Assert.That(Run("bpm=120.4"), Is.EqualTo(new[] { "Night Drive" }));
            Assert.That(Run("bpm=121"), Is.Empty);
            Assert.That(Run("bpm>120"), Is.EqualTo(new[] { "Starlight" }), "above 120.5");
            Assert.That(Run("bpm!=120"), Is.EqualTo(new[] { "A Star Is Born", "Starlight" }));
            Assert.That(Difficulties("bpm>=180", "Starlight"), Is.EqualTo(new[] { "Easy", "Insane" }));
        }

        [Test]
        public void OverallDifficultyAllowsAHundredthOfSlack()
        {
            Assert.That(Difficulties("od>=8", "Starlight"), Is.EqualTo(new[] { "Insane" }));
            Assert.That(Run("od=5"), Is.EqualTo(new[] { "Night Drive" }));
            Assert.That(Run("od=5.04"), Is.EqualTo(new[] { "Night Drive" }));
            Assert.That(Run("od=5.2"), Is.Empty);
        }

        [Test]
        public void LengthComparesTheDifficultyLength()
        {
            Assert.That(Difficulties("length>1:30", "Starlight"), Is.EqualTo(new[] { "Insane" }));
            Assert.That(Difficulties("length<=2m", "Starlight"), Is.EqualTo(new[] { "Easy", "Insane" }));
            Assert.That(Run("length=4m"), Is.EqualTo(new[] { "A Star Is Born" }));
            Assert.That(Run("length=3m"), Is.EqualTo(new[] { "Night Drive" }), "3m covers just over 2:30 to just under 3:30");
            Assert.That(Difficulties("length=3m", "Night Drive"), Is.EqualTo(new[] { "Hard" }));
            Assert.That(Run("length=1h"), Is.Empty);
        }

        [Test]
        public void ALengthWithinHalfTheSmallestUnitCountsAsEqual()
        {
            var set = With(
                Set("Timing"),
                Diff("Below", stars: 1, lengthMs: 510_000),
                Diff("Inside low", stars: 2, lengthMs: 510_001),
                Diff("Inside high", stars: 3, lengthMs: 569_999),
                Diff("Above", stars: 4, lengthMs: 570_000));

            var shown = ChartSearch.Run("length=9m", SortMode.Title, new[] { set }).Single().Difficulties.Select(d => d.Name);

            Assert.That(shown, Is.EqualTo(new[] { "Inside low", "Inside high" }), "the 30 s of slack excludes its own edges");
        }

        [Test]
        public void CountKeywordsFindMapsWithHoldsAndTypingSections()
        {
            Assert.That(Difficulties("typing>0", "Night Drive"), Is.EqualTo(new[] { "Hard" }));
            Assert.That(Run("typing>0"), Is.EqualTo(new[] { "Night Drive" }));
            Assert.That(Difficulties("holds>0", "Starlight"), Is.EqualTo(new[] { "Insane" }));
            Assert.That(Run("holds=0"), Is.EqualTo(new[] { "A Star Is Born", "Night Drive", "Starlight" }));
            Assert.That(Difficulties("notes>=400", "Night Drive"), Is.EqualTo(new[] { "Hard" }));
            Assert.That(Run("notes=900"), Is.EqualTo(new[] { "A Star Is Born" }));
        }

        [Test]
        public void ADifficultyWithoutARhythmRatingNeverMatchesAnRrCondition()
        {
            var ratings = new Dictionary<string, double>
            {
                ["Easy"] = 1.5,
                ["Insane"] = 6.0,
                ["Hard"] = 4.0
            };
            var context = new SearchContext { RatingOf = d => ratings.TryGetValue(d.Name, out double value) ? value : null };

            Assert.That(Difficulties("rr>=4", "Starlight", context), Is.EqualTo(new[] { "Insane" }));
            Assert.That(Difficulties("rr>=4", "Night Drive", context), Is.EqualTo(new[] { "Hard" }));
            Assert.That(Run("rr>=4", context), Is.EqualTo(new[] { "Night Drive", "Starlight" }), "Normal and Expert have no rating");
            Assert.That(Run("rr!=4", context), Is.EqualTo(new[] { "Starlight" }), "no rating is not 'not 4'");
        }

        [Test]
        public void WithoutARatingSourceNoDifficultyMatchesAnRrCondition()
        {
            Assert.That(Run("rr>0"), Is.Empty);
            Assert.That(Run("rr<100"), Is.Empty);
        }

        [Test]
        public void ARatingThatIsNotANumberCountsAsMissing()
        {
            var context = new SearchContext { RatingOf = _ => double.NaN };

            Assert.That(Run("rr>0", context), Is.Empty);
        }

        [Test]
        public void ANoteFreeSummaryIsEnoughToFilter()
        {
            Assert.That(library.SelectMany(s => s.Difficulties), Has.All.Matches<BeatmapDifficulty>(d => !d.IsLoaded && d.Notes.Count == 0));

            Assert.That(Run("stars>1 notes>50 length>10s typing>=0 holds>=0 od>0 [e"), Is.Not.Empty);
            Assert.That(library.SelectMany(s => s.Difficulties), Has.All.Matches<BeatmapDifficulty>(d => !d.IsLoaded && d.Notes.Count == 0));
        }

        [Test]
        public void UnknownKeywordsAndInvalidValuesAreSearchedAsText()
        {
            var tagged = With(Set("Source=Anime Hits"), Diff("Normal"));
            var all = new List<BeatmapSet>(library) { tagged };

            Assert.That(Titles(ChartSearch.Run("source=anime", SortMode.Title, all)), Is.EqualTo(new[] { "Source=Anime Hits" }));
            Assert.That(Run("bpm>=bad"), Is.Empty);
        }

        [Test]
        public void ARegexLookingQueryIsTakenLiterally()
        {
            Assert.That(Run("\"(\""), Is.Empty);
            Assert.That(Run("(.*)"), Is.Empty);
            Assert.That(Run("\"[a-z]+\""), Is.Empty);
        }

        private static readonly (string Title, string Difficulty)[] DifficultyNameLibrary =
        {
            ("Title1", "Diff1"),
            ("Title1", "Diff2"),
            ("My[Favourite]Song", "Expert"),
            ("Title", "My Favourite Diff"),
            ("Another One", "diff ]with [[ brackets]]]"),
            ("Diff in title", "a"),
            ("a", "Diff in diff"),
        };

        [TestCase("[1]", new[] { 0 })]
        [TestCase("[1", new[] { 0 })]
        [TestCase("My[Favourite", new[] { 2 })]
        [TestCase("My[Favourite]", new[] { 2 })]
        [TestCase("My[Favourite]Song", new[] { 2 })]
        [TestCase("Favourite]", new[] { 2 })]
        [TestCase("[Diff", new[] { 0, 1, 3, 4, 6 })]
        [TestCase("[Diff]", new[] { 0, 1, 3, 4, 6 })]
        [TestCase("[Favourite]", new[] { 3 })]
        [TestCase("Title1 [Diff]", new[] { 0, 1 })]
        [TestCase("Title1[Diff]", new int[] { })]
        [TestCase("[diff ]with]", new[] { 4 })]
        [TestCase("[diff ]with [[ brackets]]]]", new[] { 4 })]
        [TestCase("[Diff in title]", new int[] { })]
        [TestCase("[Diff in diff]", new[] { 6 })]
        [TestCase("diff=Diff", new[] { 0, 1, 3, 4, 6 })]
        [TestCase("diff=Diff1", new[] { 0 })]
        [TestCase("diff=\"Diff\"", new[] { 3, 4, 6 })]
        [TestCase("diff=!\"Diff\"", new int[] { })]
        [TestCase("difficulty!=diff", new[] { 2, 5 })]
        public void DifficultyNamesAreSearchedWithBracketsAndTheDiffKeyword(string query, int[] expected)
        {
            var sets = DifficultyNameLibrary
                .Select(entry => With(Set(entry.Title), Diff(entry.Difficulty)))
                .ToList();

            var shown = ChartSearch.Run(query, SortMode.Title, sets).Select(r => sets.IndexOf(r.Set)).OrderBy(i => i).ToArray();

            Assert.That(shown, Is.EqualTo(expected));
        }
    }
}
