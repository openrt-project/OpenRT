using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Rating;
using static OpenRT.Tests.SearchTestData;

namespace OpenRT.Tests
{
    [TestFixture]
    public class RatingPriorityTests
    {
        private static List<ChartListItem> Rows(int count, out BeatmapSet[] sets)
        {
            sets = Enumerable.Range(0, count).Select(i => Set($"Song {i}", difficulties: Diff($"d{i}"))).ToArray();
            return sets.Select(s => new ChartListItem(s, s.Difficulties[0])).ToList();
        }

        private static string[] Names(IEnumerable<BeatmapDifficulty> difficulties) => difficulties.Select(d => d.Name).ToArray();

        [Test]
        public void TheSelectedSetComesFirstThenTheWindowFromItsMiddleThenTheMargins()
        {
            var items = Rows(40, out var sets);
            var selected = Set("Selected", difficulties: new[] { Diff("s1"), Diff("s2") });

            var order = RatingPriority.Order(items, firstRow: 10, rowCount: 5, selected);

            Assert.That(Names(order.Take(2)), Is.EqualTo(new[] { "s1", "s2" }));
            Assert.That(Names(order.Skip(2).Take(5)), Is.EqualTo(new[] { "d12", "d11", "d13", "d10", "d14" }), "from the middle outward");
            Assert.That(Names(order.Skip(7)), Is.EqualTo(new[] { "d9", "d15", "d8", "d16", "d7", "d17", "d6", "d18" }), "the margins beside the window, nearest first");
        }

        [Test]
        public void ADifficultyInTheSelectedSetAndTheWindowIsListedOnce()
        {
            var items = Rows(5, out var sets);

            var order = RatingPriority.Order(items, 0, 5, sets[2]);

            Assert.That(Names(order), Is.EqualTo(new[] { "d2", "d1", "d3", "d0", "d4" }));
        }

        [Test]
        public void AWindowPastTheEndOfTheListIsClamped()
        {
            var items = Rows(6, out _);

            Assert.That(RatingPriority.Order(items, firstRow: 4, rowCount: 20, selected: null), Has.Count.EqualTo(6).And.Unique);
            Assert.That(RatingPriority.Order(items, firstRow: 99, rowCount: 3, selected: null), Has.Count.LessThanOrEqualTo(6));
            Assert.That(RatingPriority.Order(new List<ChartListItem>(), 0, 5, null), Is.Empty);
        }
    }
}
