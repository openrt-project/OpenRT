using System;
using System.Collections.Generic;
using OpenRT.Beatmaps;

namespace OpenRT.Rating
{
    /// <summary>Which difficulties song select needs rated first.</summary>
    public static class RatingPriority
    {
        /// <summary>Rows beyond the window drawn on each side that are rated right after it, so a slow scroll finds ratings ready.</summary>
        public const int MarginRows = 4;

        /// <summary>
        /// The difficulties to rate first, most wanted first: the selected set's (the details and the difficulty buttons show
        /// them all), then the rows drawn from the middle of the window outward, then the margin rows beside the window,
        /// nearest first. A difficulty appears once.
        /// </summary>
        /// <param name="items">The listed difficulties.</param>
        /// <param name="firstRow">The first row drawn.</param>
        /// <param name="rowCount">How many rows are drawn.</param>
        /// <param name="selected">The selected set, or null.</param>
        public static List<BeatmapDifficulty> Order(IReadOnlyList<ChartListItem> items, int firstRow, int rowCount, BeatmapSet? selected)
        {
            var order = new List<BeatmapDifficulty>();
            var seen = new HashSet<BeatmapDifficulty>(ReferenceEqualityComparer.Instance);
            void Add(BeatmapDifficulty difficulty)
            {
                if (seen.Add(difficulty)) order.Add(difficulty);
            }

            if (selected != null)
            {
                foreach (var difficulty in selected.Difficulties) Add(difficulty);
            }

            int first = Math.Clamp(firstRow, 0, items.Count);
            int end = Math.Clamp(firstRow + rowCount, first, items.Count);
            int count = end - first;
            int middle = first + count / 2;
            for (int distance = 0; distance < count; distance++)
            {
                int before = middle - distance, after = middle + distance;
                if (before >= first) Add(items[before].Difficulty);
                if (distance > 0 && after < end) Add(items[after].Difficulty);
            }

            // The margins nearest the window first, the one before it and the one after it alternating.
            for (int distance = 1; distance <= MarginRows; distance++)
            {
                if (first - distance >= 0) Add(items[first - distance].Difficulty);
                if (end + distance - 1 < items.Count) Add(items[end + distance - 1].Difficulty);
            }
            return order;
        }
    }
}
