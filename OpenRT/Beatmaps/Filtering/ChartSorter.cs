using System;
using System.Collections.Generic;
using OpenRT.Rating;

namespace OpenRT.Beatmaps.Filtering
{
    /// <summary>What the song list is ordered by.</summary>
    public enum SortMode
    {
        /// <summary>Title, A to Z.</summary>
        Title,

        /// <summary>Artist, A to Z.</summary>
        Artist,

        /// <summary>Mapper, A to Z.</summary>
        Mapper,

        /// <summary>The set's BPM, lowest first.</summary>
        Bpm,

        /// <summary>The longest listed difficulty of the set, shortest first.</summary>
        Length,

        /// <summary>
        /// The highest shown rating (<see cref="SearchContext.RatingOf"/>) among the listed difficulties, lowest first; sets
        /// with no rating yet come last. Without a rating source, the stored star rating.
        /// </summary>
        Rating,

        /// <summary>When the set was added, newest first.</summary>
        DateAdded
    }

    /// <summary>
    /// Orders search results by the chosen mode, then title, then add
    /// date (newest first), then set key, so equal sets keep a stable position between searches.
    /// </summary>
    public static class ChartSorter
    {
        private sealed class Entry
        {
            private readonly SearchContext context;
            private DateTime? added;

            public Entry(FilteredSet filtered, int index, SearchContext context)
            {
                Filtered = filtered;
                Index = index;
                this.context = context;
            }

            public FilteredSet Filtered { get; }
            public int Index { get; }
            public string PrimaryScale { get; set; } = RatingCatalog.TypingScale;
            public double Number { get; set; }
            // Asked for only where the order needs it: for a song on disk it reads the file's time.
            public DateTime Added => added ??= context.DateAddedFor(Filtered.Set);
        }

        /// <summary>
        /// Orders <paramref name="sets"/> in place by <paramref name="mode"/>. Length and rating sorts
        /// use the maximum over the difficulties each set lists, so a filter that hides its longest or
        /// hardest difficulty moves the set.
        /// </summary>
        public static void Sort(List<FilteredSet> sets, SortMode mode, SearchContext? context = null)
        {
            if (sets.Count < 2)
                return;

            context ??= SearchContext.Empty;

            var entries = new Entry[sets.Count];
            for (int i = 0; i < entries.Length; i++)
            {
                var filtered = sets[i];
                string primaryScale = mode == SortMode.Rating
                    ? PrimaryScaleOf(filtered, context)
                    : RatingCatalog.TypingScale;
                entries[i] = new Entry(filtered, i, context)
                {
                    PrimaryScale = primaryScale,
                    Number = PrimaryNumber(mode, filtered, context, primaryScale)
                };
            }

            Array.Sort(entries, (a, b) => Compare(a, b, mode));

            for (int i = 0; i < entries.Length; i++)
                sets[i] = entries[i].Filtered;
        }

        /// <summary>
        /// Difficulties grouped by calculator scale and ordered lowest rating first, using the same rating as
        /// <see cref="SortMode.Rating"/>; those without a rating come last within their scale. Ties fall to the
        /// star rating, the name, the difficulty id and finally the input order.
        /// </summary>
        public static List<BeatmapDifficulty> OrderDifficulties(IReadOnlyList<BeatmapDifficulty> difficulties, SearchContext? context = null)
        {
            context ??= SearchContext.Empty;

            var keys = new (string Scale, double Rating, int Index)[difficulties.Count];
            for (int i = 0; i < keys.Length; i++)
                keys[i] = (context.ScaleFor(difficulties[i]), context.SortRatingFor(difficulties[i]) ?? double.PositiveInfinity, i);

            Array.Sort(keys, (a, b) =>
            {
                var left = difficulties[a.Index];
                var right = difficulties[b.Index];

                int comparison = RatingCatalog.CompareScales(a.Scale, b.Scale);
                if (comparison == 0) comparison = a.Rating.CompareTo(b.Rating);
                if (comparison == 0) comparison = left.StarRating.CompareTo(right.StarRating);
                if (comparison == 0) comparison = CompareText(left.Name, right.Name);
                if (comparison == 0) comparison = string.CompareOrdinal(left.DiffId, right.DiffId);
                if (comparison == 0) comparison = a.Index.CompareTo(b.Index);
                return comparison;
            });

            var ordered = new List<BeatmapDifficulty>(keys.Length);
            foreach (var key in keys)
                ordered.Add(difficulties[key.Index]);
            return ordered;
        }

        /// <summary>Ordinal comparison ignoring case, with the case-sensitive order breaking exact ties.</summary>
        public static int CompareText(string? left, string? right)
        {
            int comparison = string.Compare(left ?? "", right ?? "", StringComparison.OrdinalIgnoreCase);
            return comparison != 0 ? comparison : string.CompareOrdinal(left ?? "", right ?? "");
        }

        private static string PrimaryScaleOf(FilteredSet filtered, SearchContext context)
        {
            if (filtered.Difficulties.Count == 0)
                return RatingCatalog.TypingScale;

            string minScale = context.ScaleFor(filtered.Difficulties[0]);
            for (int j = 1; j < filtered.Difficulties.Count; j++)
            {
                string candidate = context.ScaleFor(filtered.Difficulties[j]);
                if (RatingCatalog.CompareScales(candidate, minScale) < 0)
                    minScale = candidate;
            }
            return minScale;
        }

        private static double PrimaryNumber(SortMode mode, FilteredSet filtered, SearchContext context, string primaryScale)
        {
            switch (mode)
            {
                case SortMode.Bpm:
                    return MaxOf(filtered, filtered.Set.BpmOf);

                case SortMode.Length:
                    return MaxOf(filtered, d => d.Length.TotalMilliseconds);

                case SortMode.Rating:
                    return MaxRating(filtered, context, primaryScale);

                default:
                    return 0;
            }
        }

        // The highest known rating of the listed difficulties matching primaryScale; a set with none known sorts last.
        private static double MaxRating(FilteredSet filtered, SearchContext context, string primaryScale)
        {
            double max = double.NegativeInfinity;
            bool known = false;
            foreach (var difficulty in filtered.Difficulties)
            {
                if (!string.Equals(context.ScaleFor(difficulty), primaryScale, StringComparison.Ordinal)) continue;
                if (context.SortRatingFor(difficulty) is not double rating) continue;
                max = Math.Max(max, rating);
                known = true;
            }
            return known ? max : double.PositiveInfinity;
        }

        private static double MaxOf(FilteredSet filtered, Func<BeatmapDifficulty, double> selector)
        {
            double max = double.NegativeInfinity;
            foreach (var difficulty in filtered.Difficulties)
                max = Math.Max(max, selector(difficulty));
            return max;
        }

        private static int Compare(Entry a, Entry b, SortMode mode)
        {
            var left = a.Filtered.Set;
            var right = b.Filtered.Set;
            int comparison;

            switch (mode)
            {
                case SortMode.Artist:
                    comparison = CompareText(left.Meta.ArtistName, right.Meta.ArtistName);
                    break;

                case SortMode.Mapper:
                    comparison = CompareText(left.Meta.Mapper, right.Meta.Mapper);
                    break;

                case SortMode.Bpm:
                case SortMode.Length:
                    comparison = a.Number.CompareTo(b.Number);
                    break;

                case SortMode.Rating:
                    // Keep incomparable calculator scales partitioned even when sorting an unfiltered mixed library.
                    comparison = RatingCatalog.CompareScales(a.PrimaryScale, b.PrimaryScale);
                    if (comparison == 0) comparison = a.Number.CompareTo(b.Number);
                    break;

                case SortMode.DateAdded:
                    comparison = b.Added.CompareTo(a.Added);
                    break;

                default:
                    comparison = CompareText(left.Meta.SongName, right.Meta.SongName);
                    break;
            }

            if (comparison == 0) comparison = CompareText(left.Meta.SongName, right.Meta.SongName);
            if (comparison == 0) comparison = b.Added.CompareTo(a.Added);
            if (comparison == 0) comparison = string.CompareOrdinal(left.SetKey, right.SetKey);

            // SetKey falls back to a file name and can repeat across folders, so the location and finally the
            // input order complete a total order.
            if (comparison == 0) comparison = string.CompareOrdinal(left.Place, right.Place);
            if (comparison == 0) comparison = a.Index.CompareTo(b.Index);
            return comparison;
        }
    }
}
