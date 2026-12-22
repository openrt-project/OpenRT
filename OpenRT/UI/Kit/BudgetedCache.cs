using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// A cache that keeps values until their total size passes a budget, then drops the least recently used ones
    /// (never the value just requested) and hands each dropped value to <c>evicted</c>. Not thread-safe: the caller locks.
    /// </summary>
    public sealed class BudgetedCache<TValue> where TValue : class
    {
        private sealed class Entry
        {
            public TValue? Value;
            public long Size;
            public long LastUse;
        }

        private readonly Dictionary<string, Entry> entries = new();
        private readonly Func<TValue, long> sizeOf;
        private readonly Action<TValue> evicted;
        private long uses;

        public long Budget { get; }
        public long TotalSize { get; private set; }
        public int Count => entries.Count;

        public BudgetedCache(long budget, Func<TValue, long> sizeOf, Action<TValue> evicted)
        {
            Budget = budget;
            this.sizeOf = sizeOf;
            this.evicted = evicted;
        }

        /// <summary>The value stored under <paramref name="key"/>, made by <paramref name="create"/> on a miss; a null result is cached too (as size 0).</summary>
        public TValue? Get(string key, Func<TValue?> create)
        {
            if (entries.TryGetValue(key, out var hit))
            {
                hit.LastUse = ++uses;
                return hit.Value;
            }

            var value = create();
            var entry = new Entry { Value = value, Size = value == null ? 0 : sizeOf(value), LastUse = ++uses };
            entries[key] = entry;
            TotalSize += entry.Size;
            if (TotalSize > Budget) Evict(key);
            return value;
        }

        /// <summary>
        /// Looks <paramref name="key"/> up without making anything on a miss, so a caller that makes its values elsewhere (on a
        /// worker thread) finds out in one lookup whether it must. A hit counts as a use; a stored null is a hit with a null value.
        /// </summary>
        public bool TryGet(string key, out TValue? value)
        {
            if (entries.TryGetValue(key, out var hit))
            {
                hit.LastUse = ++uses;
                value = hit.Value;
                return true;
            }
            value = null;
            return false;
        }

        /// <summary>Whether <paramref name="key"/> is stored (a stored null counts), without marking it used.</summary>
        public bool Contains(string key) => entries.ContainsKey(key);

        /// <summary>Removes every value, handing each to <c>evicted</c>.</summary>
        public void Clear()
        {
            foreach (var entry in entries.Values)
                if (entry.Value != null) evicted(entry.Value);
            entries.Clear();
            TotalSize = 0;
        }

        private void Evict(string keep)
        {
            foreach (var (key, entry) in entries.Where(e => e.Key != keep && e.Value.Size > 0).OrderBy(e => e.Value.LastUse).ToList())
            {
                if (TotalSize <= Budget) break;
                entries.Remove(key);
                TotalSize -= entry.Size;
                evicted(entry.Value!);
            }
        }
    }
}
