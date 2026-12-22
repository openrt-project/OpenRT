using System.Collections.Generic;
using NUnit.Framework;
using OpenRT.UI.Kit;

namespace OpenRT.Tests
{
    [TestFixture]
    public class BudgetedCacheTests
    {
        private sealed class Item
        {
            public Item(string name, long size) { Name = name; Size = size; }
            public string Name { get; }
            public long Size { get; }
        }

        private readonly List<string> evicted = new();

        private BudgetedCache<Item> Cache(long budget) => new(budget, i => i.Size, i => evicted.Add(i.Name));

        [SetUp]
        public void SetUp() => evicted.Clear();

        [Test]
        public void ContainsSeesStoredValuesAndStoredNulls()
        {
            var cache = Cache(100);
            cache.Get("a", () => new Item("a", 10));
            cache.Get("missing", () => null);

            Assert.That(cache.Contains("a"), Is.True);
            Assert.That(cache.Contains("missing"), Is.True, "a remembered miss is stored");
            Assert.That(cache.Contains("b"), Is.False);
        }

        [Test]
        public void TheLeastRecentlyUsedValuesGoFirstWhenTheBudgetIsPassed()
        {
            var cache = Cache(100);
            cache.Get("a", () => new Item("a", 40));
            cache.Get("b", () => new Item("b", 40));
            cache.Get("a", () => new Item("a again", 40));
            cache.Get("c", () => new Item("c", 40));

            Assert.That(evicted, Is.EqualTo(new[] { "b" }), "a was used after b, so b goes");
            Assert.That(cache.TotalSize, Is.EqualTo(80));
            Assert.That(cache.Get("a", () => new Item("new a", 40))!.Name, Is.EqualTo("a"), "a stayed cached");
        }

        [Test]
        public void TheValueJustRequestedIsNeverEvictedEvenWhenItAloneIsOverBudget()
        {
            var cache = Cache(100);
            cache.Get("small", () => new Item("small", 10));

            var big = cache.Get("big", () => new Item("big", 500));

            Assert.That(big!.Name, Is.EqualTo("big"));
            Assert.That(evicted, Is.EqualTo(new[] { "small" }));
            Assert.That(cache.Count, Is.EqualTo(1));
        }

        [Test]
        public void TryGetMakesNothingOnAMissAndCountsAHitAsAUse()
        {
            var cache = Cache(100);
            cache.Get("a", () => new Item("a", 40));
            cache.Get("b", () => new Item("b", 40));

            Assert.That(cache.TryGet("none", out var none), Is.False);
            Assert.That(none, Is.Null);
            Assert.That(cache.Contains("none"), Is.False, "a miss stores nothing");
            Assert.That(cache.TryGet("a", out var a), Is.True);
            Assert.That(a!.Name, Is.EqualTo("a"));

            cache.Get("c", () => new Item("c", 40));
            Assert.That(evicted, Is.EqualTo(new[] { "b" }), "the lookup made a the more recently used");
        }

        [Test]
        public void MissesAreCachedAndClearHandsBackEveryValue()
        {
            var cache = Cache(100);
            int calls = 0;
            cache.Get("missing", () => { calls++; return null; });
            cache.Get("missing", () => { calls++; return null; });
            cache.Get("x", () => new Item("x", 10));

            cache.Clear();

            Assert.That(calls, Is.EqualTo(1), "a missing file is not read again on every frame");
            Assert.That(evicted, Is.EqualTo(new[] { "x" }));
            Assert.That(cache.TotalSize, Is.EqualTo(0));
        }
    }
}
