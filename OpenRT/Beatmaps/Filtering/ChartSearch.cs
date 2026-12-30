using System.Collections.Generic;

namespace OpenRT.Beatmaps.Filtering
{
    /// <summary>
    /// The song select search: filters the library with a query and orders what is left. A set is listed
    /// with only its matching difficulties, lowest rating first, and is left out when none match. The
    /// library's sets are only read, so one library serves every search.
    /// </summary>
    /// <example>
    /// <code>
    /// var context = new SearchContext { RatingOf = difficulty => shownRatings.Of(difficulty).SearchValue };
    /// List&lt;FilteredSet&gt; shown = ChartSearch.Run("rr&gt;=4 bpm:180 [Insane] night", SortMode.Rating, library, context);
    /// </code>
    /// </example>
    public static class ChartSearch
    {
        /// <summary>Parses <paramref name="query"/> and runs it. Never throws on any query text.</summary>
        public static List<FilteredSet> Run(
            string? query,
            SortMode sort,
            IEnumerable<BeatmapSet> library,
            SearchContext? context = null,
            KeymodeKey? activeKeymode = null,
            LaneLayouts? layouts = null) =>
            Run(FilterQueryParser.Parse(query), sort, library, context, activeKeymode, layouts);

        /// <summary>
        /// Runs already parsed criteria, for callers that keep the parsed query while the sort mode or the
        /// library changes. When <paramref name="activeKeymode"/> (or <see cref="FilterCriteria.ActiveKeymode"/>) is
        /// supplied, difficulties are filtered to the charts that layout lists by <paramref name="layouts"/> before
        /// <see cref="ChartSorter"/> orders them.
        /// </summary>
        public static List<FilteredSet> Run(
            FilterCriteria criteria,
            SortMode sort,
            IEnumerable<BeatmapSet> library,
            SearchContext? context = null,
            KeymodeKey? activeKeymode = null,
            LaneLayouts? layouts = null)
        {
            context ??= SearchContext.Empty;
            layouts ??= criteria.Layouts;
            var results = new List<FilteredSet>();

            foreach (var set in library)
            {
                if (set?.Difficulties == null) continue;
                List<BeatmapDifficulty>? matching = null;

                foreach (var difficulty in set.Difficulties)
                {
                    if (activeKeymode is KeymodeKey km && !Listed(layouts, km, difficulty))
                        continue;

                    if (!FilterMatcher.Matches(criteria, set, difficulty, context))
                        continue;

                    matching ??= new List<BeatmapDifficulty>();
                    matching.Add(difficulty);
                }

                if (matching != null)
                    results.Add(new FilteredSet(set, ChartSorter.OrderDifficulties(matching, context)));
            }

            ChartSorter.Sort(results, sort, context);
            return results;
        }

        /// <summary>
        /// Returns only the difficulties of <paramref name="set"/> that the layout <paramref name="activeKeymode"/> lists by
        /// <paramref name="layouts"/> (or all difficulties when <paramref name="activeKeymode"/> is null), preserving set
        /// order. Used by Song Select hero difficulty pills so mixed-keycount sets never leak other modes.
        /// </summary>
        public static List<BeatmapDifficulty> FilterDifficulties(BeatmapSet? set, KeymodeKey? activeKeymode, LaneLayouts? layouts = null)
        {
            layouts ??= LaneLayouts.Default;
            var result = new List<BeatmapDifficulty>();
            if (set?.Difficulties == null) return result;

            for (int i = 0; i < set.Difficulties.Count; i++)
            {
                var diff = set.Difficulties[i];
                if (activeKeymode is KeymodeKey km && !Listed(layouts, km, diff))
                    continue;
                result.Add(diff);
            }
            return result;
        }

        private static bool Listed(LaneLayouts layouts, KeymodeKey mode, BeatmapDifficulty difficulty)
        {
            var own = difficulty.Keymode;
            return own.IsValid && layouts.Shows(mode, difficulty);
        }
    }
}
