using System;
using System.Collections.Generic;
using OpenRT.Beatmaps;

namespace OpenRT.Library
{
    /// <summary>
    /// The songs to show while a scan runs: those shown when it began, with the sets it finds sorted in among them. A set
    /// that was shown before the scan stays as it is until the scan is done, so that nothing the player looks at changes
    /// under them; a set the scan itself added is replaced when it finds a newer copy. Use it from one thread at a time.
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
