using System;
using System.Collections.Generic;
using OpenRT.Beatmaps;

namespace OpenRT.Library
{
    /// <summary>
    /// Incremental library update carrying only sets added, replaced, or removed since the previous snapshot.
    /// Unchanged sets are omitted so their existing <see cref="BeatmapSet"/> references stay intact.
    /// </summary>
    internal sealed record LibraryDelta(
        IReadOnlyList<BeatmapSet> Added,
        IReadOnlyList<BeatmapSet> Changed,
        IReadOnlyList<string> RemovedKeys)
    {
        public bool IsEmpty => Added.Count == 0 && Changed.Count == 0 && RemovedKeys.Count == 0;
    }

    /// <summary>
    /// The songs to show while a scan runs: those shown when it began, with the sets it finds sorted in among them. A set
    /// that was shown before the scan stays as it is until the scan is done (unless replaced by an explicit delta), so that
    /// nothing the player looks at changes under them; a set the scan itself added is replaced when it finds a newer copy.
    /// Use it from one thread at a time.
    /// </summary>
    internal sealed class LibraryPortions
    {
        private readonly Dictionary<string, BeatmapSet> shown = new(StringComparer.Ordinal);
        private readonly HashSet<BeatmapSet> added = new(ReferenceEqualityComparer.Instance);
        private List<BeatmapSet> sets;

        /// <param name="before">The library as it is shown, in its order.</param>
        public LibraryPortions(IReadOnlyList<BeatmapSet> before)
        {
            sets = new List<BeatmapSet>(before);
            foreach (var set in sets) shown[set.SetKey] = set;
        }

        /// <summary>The songs to show now.</summary>
        public List<BeatmapSet> Sets => sets;

        /// <summary>
        /// Replaces the current snapshot with <paramref name="cached"/> (sorted by title), returning the new list or null when
        /// the exact same set instances in the same order are already shown.
        /// </summary>
        public List<BeatmapSet>? Reset(IReadOnlyList<BeatmapSet> cached)
        {
            if (cached.Count == sets.Count)
            {
                bool same = true;
                for (int i = 0; i < cached.Count; i++)
                {
                    if (!ReferenceEquals(cached[i], sets[i]))
                    {
                        same = false;
                        break;
                    }
                }
                if (same)
                {
                    foreach (var set in sets) added.Add(set);
                    return null;
                }
            }

            shown.Clear();
            added.Clear();
            var next = new List<BeatmapSet>(cached.Count);
            foreach (var set in cached)
            {
                shown[set.SetKey] = set;
                added.Add(set);
                next.Add(set);
            }
            return sets = next;
        }

        /// <summary>
        /// Applies only the additions, replacements, and removals in <paramref name="delta"/> while preserving the exact
        /// <see cref="BeatmapSet"/> references of every unchanged song. Returns null when nothing changed.
        /// </summary>
        public List<BeatmapSet>? Apply(LibraryDelta delta)
        {
            if (delta.IsEmpty) return null;

            var removed = new HashSet<BeatmapSet>(ReferenceEqualityComparer.Instance);
            var coming = new List<BeatmapSet>(delta.Added.Count + delta.Changed.Count);

            foreach (string key in delta.RemovedKeys)
            {
                if (!shown.Remove(key, out var old)) continue;
                removed.Add(old);
                added.Remove(old);
            }

            foreach (var set in delta.Changed)
            {
                if (shown.TryGetValue(set.SetKey, out var old))
                {
                    if (ReferenceEquals(old, set)) continue;
                    removed.Add(old);
                    added.Remove(old);
                }
                shown[set.SetKey] = set;
                added.Add(set);
                coming.Add(set);
            }

            foreach (var set in delta.Added)
            {
                if (shown.TryGetValue(set.SetKey, out var old))
                {
                    if (ReferenceEquals(old, set)) continue;
                    removed.Add(old);
                    added.Remove(old);
                }
                shown[set.SetKey] = set;
                added.Add(set);
                coming.Add(set);
            }

            if (removed.Count == 0 && coming.Count == 0) return null;

            coming.Sort(SongLibrary.ByTitle);
            var merged = new List<BeatmapSet>(sets.Count - removed.Count + coming.Count);
            int next = 0;
            foreach (var set in sets)
            {
                if (removed.Contains(set)) continue;
                while (next < coming.Count && SongLibrary.ByTitle(coming[next], set) < 0) merged.Add(coming[next++]);
                merged.Add(set);
            }
            while (next < coming.Count) merged.Add(coming[next++]);
            return sets = merged;
        }

        /// <summary>A new list with <paramref name="portion"/> in it, or null when the portion changes nothing.</summary>
        public List<BeatmapSet>? Add(IReadOnlyList<BeatmapSet> portion)
        {
            var coming = new List<BeatmapSet>(portion.Count);
            var replaced = new HashSet<BeatmapSet>(ReferenceEqualityComparer.Instance);
            foreach (var set in portion)
            {
                if (shown.TryGetValue(set.SetKey, out var old))
                {
                    if (ReferenceEquals(old, set) || !added.Contains(old)) continue;
                    replaced.Add(old);
                    added.Remove(old);
                }
                shown[set.SetKey] = set;
                added.Add(set);
                coming.Add(set);
            }
            if (coming.Count == 0) return null;

            coming.Sort(SongLibrary.ByTitle);
            var merged = new List<BeatmapSet>(sets.Count + coming.Count);
            int next = 0;
            foreach (var set in sets)
            {
                if (replaced.Contains(set)) continue;
                while (next < coming.Count && SongLibrary.ByTitle(coming[next], set) < 0) merged.Add(coming[next++]);
                merged.Add(set);
            }
            while (next < coming.Count) merged.Add(coming[next++]);
            return sets = merged;
        }
    }
}
