using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Beatmaps.Filtering;
using static OpenRT.Tests.SearchTestData;

namespace OpenRT.Tests
{
    [TestFixture]
    public class ChartSearchTests
    {
        private static readonly string[] FuzzFragments =
        {
            "stars", "star", "sr", "rr", "bpm", "length", "od", "notes", "holds", "typing", "keys", "status",
            "artist", "title", "mapper", "creator", "diff", "difficulty", "tag", "tags", "language", "source",
            "=", ":", "!=", "!:", "<", "<=", "<:", ">", ">=", ">:", "=>", "==", "!", "!!",
            "\"", "\"\"", "\"!", "[", "]", "[]", "\\", "(", ")", "*", "+", "?", "|", "^", "$", ".", ",", ";",
            "0", "1", "5", "120", "4.5", "0.5", ".5", "5.", "-1", "1e9", "99999999999999999999999999999999999999",
            "1:30", "1:2:3", "7m27s", "1h", "2.5m", "70s", "m", "s", "h", "ms", ":30", "1:", "NaN", "Infinity",
            " ", "  ", "\t", "\n", "\r", "\0",
            "the", "night", "band", "Insane", "easy", "ひかり", "é", "🎵", "\uD800", "\uDC00",
            "٣", "１２"
        };

        private static string RandomQuery(Random random)
        {
            var text = new StringBuilder();
            int pieces = random.Next(0, 24);

            for (int i = 0; i < pieces; i++)
            {
                if (random.Next(8) == 0)
                    text.Append((char)random.Next(0, 0x2FFF));
                else
                    text.Append(FuzzFragments[random.Next(FuzzFragments.Length)]);

                if (random.Next(3) == 0)
                    text.Append(' ');
            }

            return text.ToString();
        }

        private static List<BeatmapSet> SmallLibrary() => new()
        {
            With(Set("Starlight", "Neon Band", "alice", "electronic dance", 180, "English"),
                Diff("Easy", stars: 2, lengthMs: 60_000), Diff("Insane", stars: 5.5, holds: 50, lengthMs: 120_000)),
            With(Set("Night Drive", "The Band", "bob", "rock, guitar solo", 120, "Japanese"),
                Diff("Normal", stars: 3, od: 5), Diff("Hard", stars: 4.37, typing: 2)),
            With(Set("ひかり", "étoile", "carol", "", 90), Diff("Expert", stars: 6.2)),
            With(Set("Empty")),
        };

        [Test]
        public void RandomQueriesNeverThrowAndOnlyNarrowTheLibrary()
        {
            var random = new Random(20240607);
            var library = SmallLibrary();
            var context = new SearchContext
            {
                RatingOf = d => d.StarRating > 4 ? d.StarRating * 0.9 : null,
                DateAddedOf = s => new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(s.SetKey.Length)
            };
            var modes = Enum.GetValues<SortMode>();
            var total = library.Sum(s => s.Difficulties.Count);

            for (int i = 0; i < 6000; i++)
            {
                string query = RandomQuery(random);
                var mode = modes[random.Next(modes.Length)];

                List<FilteredSet> results = null!;
                Assert.DoesNotThrow(() => results = ChartSearch.Run(query, mode, library, context), $"query #{i}: {Escape(query)}");

                Assert.That(results.Count, Is.LessThanOrEqualTo(library.Count));
                Assert.That(results.Sum(r => r.Difficulties.Count), Is.LessThanOrEqualTo(total));
                foreach (var result in results)
                {
                    Assert.That(result.Difficulties, Is.Not.Empty);
                    Assert.That(result.Difficulties, Is.All.Matches<BeatmapDifficulty>(d => result.Set.Difficulties.Contains(d)));
                }
            }

            Assert.That(library.Sum(s => s.Difficulties.Count), Is.EqualTo(total), "searching never edits the library");
        }

        [Test]
        public void RandomQueriesParseToTheSameCriteriaTwice()
        {
            var random = new Random(7);

            for (int i = 0; i < 2000; i++)
            {
                string query = RandomQuery(random);
                var one = FilterQueryParser.Parse(query);
                var two = FilterQueryParser.Parse(query);

                Assert.That(two.Numeric, Is.EqualTo(one.Numeric), Escape(query));
                Assert.That(two.Text, Is.EqualTo(one.Text), Escape(query));
                Assert.That(two.SearchTerms, Is.EqualTo(one.SearchTerms), Escape(query));
            }
        }

        [Test]
        public void ANullQueryListsTheWholeLibrary()
        {
            var library = SmallLibrary();

            Assert.That(ChartSearch.Run((string?)null, SortMode.Title, library), Has.Count.EqualTo(3), "the set without difficulties is not listed");
        }

        [Test]
        public void ParsedCriteriaCanBeRunAgainstAnotherSortMode()
        {
            var library = SmallLibrary();
            var criteria = FilterQueryParser.Parse("band");

            var byTitle = ChartSearch.Run(criteria, SortMode.Title, library).Select(r => r.Set.Meta.SongName);
            var byBpm = ChartSearch.Run(criteria, SortMode.Bpm, library).Select(r => r.Set.Meta.SongName);

            Assert.That(byTitle, Is.EqualTo(new[] { "Night Drive", "Starlight" }));
            Assert.That(byBpm, Is.EqualTo(new[] { "Night Drive", "Starlight" }));
        }

        [Test]
        [Category(SpeedClaims.Category), Explicit(SpeedClaims.Reason)]
        public void SearchingAThousandSetsOfFourDifficultiesIsFast()
        {
            var library = BuildLibrary(1000, 4);
            Assert.That(library.Sum(s => s.Difficulties.Count), Is.EqualTo(4000));

            var ratings = new Dictionary<BeatmapDifficulty, double>();
            foreach (var difficulty in library.SelectMany(s => s.Difficulties))
                ratings[difficulty] = difficulty.StarRating * 0.8;
            var context = new SearchContext { RatingOf = d => ratings.TryGetValue(d, out double rating) ? rating : null };

            var queries = new (string Query, SortMode Mode)[]
            {
                ("", SortMode.Title),
                ("night band", SortMode.Artist),
                ("stars>=3 bpm>100 length<4:00 artist!=the tag=rock [insane] notes>50", SortMode.Rating),
                ("\"the band\" mapper=alice title!=\"night\" typing>=0 od<9", SortMode.Length),
                ("rr>2.5 tag!=pop language=english", SortMode.Bpm),
                ("zzzz", SortMode.DateAdded),
            };

            foreach (var (query, mode) in queries)
            {
                ChartSearch.Run(query, mode, library, context);

                double best = double.MaxValue;
                for (int run = 0; run < 5; run++)
                {
                    var watch = Stopwatch.StartNew();
                    ChartSearch.Run(query, mode, library, context);
                    best = Math.Min(best, watch.Elapsed.TotalMilliseconds);
                }

                TestContext.Out.WriteLine($"[PERF] {best,7:F2} ms for 4000 difficulties: '{query}' sorted by {mode}");
                Assert.That(best, Is.LessThan(100), $"'{query}' took {best:F1} ms");
            }
        }

        private static List<BeatmapSet> BuildLibrary(int sets, int difficultiesPerSet)
        {
            var random = new Random(99);
            string[] words = { "night", "star", "drive", "the", "band", "neon", "fire", "blue", "moon", "echo", "rock", "pop" };
            string[] diffNames = { "Easy", "Normal", "Hard", "Insane", "Expert" };
            var library = new List<BeatmapSet>(sets);

            for (int i = 0; i < sets; i++)
            {
                string Phrase(int count) => string.Join(' ', Enumerable.Range(0, count).Select(_ => words[random.Next(words.Length)]));

                var set = Set(
                    title: Phrase(random.Next(1, 4)),
                    artist: Phrase(random.Next(1, 3)),
                    mapper: words[random.Next(words.Length)],
                    tags: Phrase(random.Next(0, 5)).Replace(' ', ','),
                    bpm: 80 + random.Next(120),
                    language: random.Next(2) == 0 ? "English" : "Japanese",
                    key: $"set{i}");

                for (int d = 0; d < difficultiesPerSet; d++)
                {
                    With(set, Diff(
                        diffNames[d % diffNames.Length],
                        stars: 1 + random.NextDouble() * 6,
                        od: random.Next(1, 10),
                        notes: random.Next(50, 1200),
                        holds: random.Next(0, 80),
                        typing: random.Next(0, 3),
                        lengthMs: random.Next(40_000, 300_000),
                        id: $"{i}-{d}"));
                }

                library.Add(set);
            }

            return library;
        }

        private static string Escape(string text) =>
            string.Concat(text.Select(c => c < 0x20 || c > 0x7E ? $"\\u{(int)c:X4}" : c.ToString()));
    }
}
