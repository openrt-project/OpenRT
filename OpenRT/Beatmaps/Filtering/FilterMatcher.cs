using System;
using System.Numerics;
using OpenRT.Rating;

namespace OpenRT.Beatmaps.Filtering
{
    /// <summary>
    /// Tests difficulties against a <see cref="FilterCriteria"/>. It reads only the summary fields a
    /// difficulty keeps without its notes, so it never loads a chart.
    /// </summary>
    public static class FilterMatcher
    {
        /// <summary>
        /// Whether <paramref name="difficulty"/> of <paramref name="set"/> satisfies every condition and
        /// every free-text term. Each free-text term must match the difficulty name, mapper, artist, title
        /// or tags.
        /// </summary>
        public static bool Matches(FilterCriteria criteria, BeatmapSet set, BeatmapDifficulty difficulty, SearchContext? context = null)
        {
            if (criteria.IsUnsatisfiable)
                return false;

            if (criteria.IsEmpty)
                return true;

            if (!MatchesKeymodeFilters(criteria, difficulty.Mode, difficulty.KeyCount, difficulty.ScratchMask))
                return false;

            context ??= SearchContext.Empty;

            foreach (var criterion in criteria.Numeric)
            {
                double? value = NumericValue(criterion.Field, set, difficulty, context);

                // A value the data does not have satisfies no condition, not even a "not equal" one.
                if (!value.HasValue || !criterion.Range.IsInRange(value.Value))
                    return false;
            }

            foreach (var criterion in criteria.Text)
            {
                if (!MatchesText(criterion, set.Meta, difficulty.Name))
                    return false;
            }

            foreach (var term in criteria.SearchTerms)
            {
                if (!MatchesAnyField(term, set.Meta, difficulty.Name))
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Whether an unloaded <see cref="DifficultySummary"/> satisfies <paramref name="criteria"/> without loading notes.
        /// </summary>
        public static bool Matches(FilterCriteria criteria, BeatmapMeta meta, DifficultySummary summary)
        {
            if (criteria.IsUnsatisfiable)
                return false;

            if (criteria.IsEmpty)
                return true;

            if (!MatchesKeymodeFilters(criteria, summary.Mode, summary.KeyCount, summary.ScratchMask))
                return false;

            foreach (var criterion in criteria.Numeric)
            {
                double? value = SummaryNumericValue(criterion.Field, meta, summary);
                if (!value.HasValue || !criterion.Range.IsInRange(value.Value))
                    return false;
            }

            foreach (var criterion in criteria.Text)
            {
                if (!MatchesText(criterion, meta, summary.Name))
                    return false;
            }

            foreach (var term in criteria.SearchTerms)
            {
                if (!MatchesAnyField(term, meta, summary.Name))
                    return false;
            }

            return true;
        }

        internal static bool MatchesKeymodeFilters(FilterCriteria criteria, GameMode mode, int keyCount, ulong scratchMask)
        {
            if (criteria.ActiveKeymode is KeymodeKey active)
            {
                if (mode != active.Mode || keyCount != active.KeyCount || scratchMask != active.ScratchMask)
                    return false;
            }

            if (criteria.ModeFilter is GameMode requiredMode && mode != requiredMode)
                return false;

            bool hasScratch = mode == GameMode.Vsrg && scratchMask != 0UL;
            if (criteria.ScratchOnly is bool requireScratch && hasScratch != requireScratch)
                return false;

            if (criteria.RequiredScratchCount is int requiredScratchCount
                && (!hasScratch || BitOperations.PopCount(scratchMask) != requiredScratchCount))
                return false;

            return true;
        }

        private static double? NumericValue(NumericField field, BeatmapSet set, BeatmapDifficulty difficulty, SearchContext context) => field switch
        {
            NumericField.Rating => context.RatingFor(difficulty) is double rating ? ShownRating.Hundredths(rating) : null,
            NumericField.Stars => context.StarsFor(difficulty) is double stars ? ShownRating.Hundredths(stars) : null,
            NumericField.Bpm => set.Meta.Bpm,
            NumericField.Length => difficulty.Length.TotalMilliseconds,
            NumericField.OverallDifficulty => difficulty.OverallDifficulty,
            NumericField.Notes => difficulty.NoteCount,
            NumericField.Holds => difficulty.HoldCount,
            NumericField.Typing => difficulty.TypingSectionCount,
            NumericField.Keys => difficulty.KeyCount,
            _ => null
        };

        private static double? SummaryNumericValue(NumericField field, BeatmapMeta meta, DifficultySummary summary) => field switch
        {
            NumericField.Stars => ShownRating.Hundredths(summary.StarRating),
            NumericField.Bpm => meta.Bpm,
            NumericField.Length => summary.Length.TotalMilliseconds,
            NumericField.OverallDifficulty => summary.OverallDifficulty,
            NumericField.Notes => summary.NoteCount,
            NumericField.Holds => summary.HoldCount,
            NumericField.Typing => summary.TypingSectionCount,
            NumericField.Keys => summary.KeyCount,
            _ => null
        };

        private static bool MatchesText(TextCriterion criterion, BeatmapMeta meta, string difficultyName)
        {
            var filter = criterion.Filter;

            switch (criterion.Field)
            {
                case TextField.Artist: return filter.Matches(meta.ArtistName);
                case TextField.Title: return filter.Matches(meta.SongName);
                case TextField.Mapper: return filter.Matches(meta.Mapper);
                case TextField.Difficulty: return filter.Matches(difficultyName);
                case TextField.Language: return filter.Matches(meta.Language);
                case TextField.Tag: return MatchesTags(filter, meta.Tags);
                default: return false;
            }
        }

        // Including: at least one tag matches. Excluding: no tag matches, i.e. every tag passes the filter.
        private static bool MatchesTags(OptionalTextFilter filter, string? tags)
        {
            bool any = false;

            foreach (string tag in SplitTags(tags))
            {
                bool tagMatches = filter.Matches(tag);

                if (filter.ExcludeTerm)
                {
                    if (!tagMatches)
                        return false;
                }
                else
                {
                    any |= tagMatches;
                }
            }

            return filter.ExcludeTerm || any;
        }

        /// <summary>Splits a tag string on commas and semicolons when it has any, otherwise on whitespace.</summary>
        internal static string[] SplitTags(string? tags)
        {
            if (string.IsNullOrWhiteSpace(tags))
                return Array.Empty<string>();

            char[]? separators = tags.AsSpan().IndexOfAny(',', ';') >= 0 ? new[] { ',', ';' } : null;
            return tags.Split(separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }

        private static bool MatchesAnyField(OptionalTextFilter term, BeatmapMeta meta, string difficultyName) =>
            term.Matches(difficultyName)
            || term.Matches(meta.Mapper)
            || term.Matches(meta.ArtistName)
            || term.Matches(meta.SongName)
            || term.Matches(meta.Tags);
    }
}
