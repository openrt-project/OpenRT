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

            if (!MatchesKeymodeFilters(criteria, difficulty.Keymode, difficulty.TypingVariation))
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
                if (!MatchesText(criterion, set.Meta, set.TitleOf(difficulty), set.ArtistOf(difficulty), difficulty.Name))
                    return false;
            }

            foreach (var term in criteria.SearchTerms)
            {
                if (!MatchesAnyField(term, set.Meta, set.TitleOf(difficulty), set.ArtistOf(difficulty), difficulty.Name) && !NamesItsHalves(term, difficulty.Keymode))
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

            if (!MatchesKeymodeFilters(criteria, KeymodeKey.Own(summary.Mode, summary.KeyCount, summary.ScratchMask, summary.TwoHalves), summary.TypingVariation))
                return false;

            foreach (var criterion in criteria.Numeric)
            {
                double? value = SummaryNumericValue(criterion.Field, meta, summary);
                if (!value.HasValue || !criterion.Range.IsInRange(value.Value))
                    return false;
            }

            string title = summary.Song?.Title ?? meta.SongName;
            string artist = summary.Song?.Artist ?? meta.ArtistName;
            foreach (var criterion in criteria.Text)
            {
                if (!MatchesText(criterion, meta, title, artist, summary.Name))
                    return false;
            }

            foreach (var term in criteria.SearchTerms)
            {
                if (!MatchesAnyField(term, meta, title, artist, summary.Name)
                    && !NamesItsHalves(term, KeymodeKey.Own(summary.Mode, summary.KeyCount, summary.ScratchMask, summary.TwoHalves)))
                    return false;
            }

            return true;
        }

        // "double" is a word of titles too, so as well as the text it finds the charts whose own layout has two halves.
        private static bool NamesItsHalves(OptionalTextFilter term, KeymodeKey own) =>
            own.IsDouble && !term.ExcludeTerm && string.Equals(term.SearchTerm, "double", StringComparison.OrdinalIgnoreCase);

        // The chosen layout takes what it lists; every other condition is about the chart's own layout.
        private static bool MatchesKeymodeFilters(FilterCriteria criteria, KeymodeKey own, TypingVariation typingVariation)
        {
            if (criteria.ActiveKeymode is KeymodeKey active && !criteria.Layouts.Shows(active, own, typingVariation))
                return false;

            if (criteria.ModeFilter is GameMode requiredMode && own.Mode != requiredMode)
                return false;

            if (criteria.ScratchOnly is bool requireScratch && own.HasScratch != requireScratch)
                return false;

            if (criteria.RequiredScratchCount is int requiredScratchCount
                && (!own.HasScratch || own.ScratchCount != requiredScratchCount))
                return false;

            return !criteria.RequiresHalves || own.IsDouble;
        }

        private static double? NumericValue(NumericField field, BeatmapSet set, BeatmapDifficulty difficulty, SearchContext context) => field switch
        {
            NumericField.Rating => context.RatingFor(difficulty) is double rating ? ShownRating.Hundredths(rating) : null,
            NumericField.Stars => context.StarsFor(difficulty) is double stars ? ShownRating.Hundredths(stars) : null,
            NumericField.Bpm => set.BpmOf(difficulty),
            NumericField.Length => difficulty.Length.TotalMilliseconds,
            NumericField.OverallDifficulty => difficulty.OverallDifficulty,
            NumericField.Notes => difficulty.NoteCount,
            NumericField.Holds => difficulty.HoldCount,
            NumericField.Typing => difficulty.TypingSectionCount,
            NumericField.Keys => difficulty.Mode == GameMode.Typing ? (int)difficulty.TypingVariation : difficulty.KeyCount,
            NumericField.Rolls => difficulty.RollCount,
            _ => null
        };

        private static double? SummaryNumericValue(NumericField field, BeatmapMeta meta, DifficultySummary summary) => field switch
        {
            NumericField.Stars => ShownRating.Hundredths(summary.StarRating),
            NumericField.Bpm => summary.Song?.Bpm ?? meta.Bpm,
            NumericField.Length => summary.Length.TotalMilliseconds,
            NumericField.OverallDifficulty => summary.OverallDifficulty,
            NumericField.Notes => summary.NoteCount,
            NumericField.Holds => summary.HoldCount,
            NumericField.Typing => summary.TypingSectionCount,
            NumericField.Keys => summary.Mode == GameMode.Typing ? (int)summary.TypingVariation : summary.KeyCount,
            NumericField.Rolls => summary.RollCount,
            _ => null
        };

        private static bool MatchesText(TextCriterion criterion, BeatmapMeta meta, string title, string artist, string difficultyName)
        {
            var filter = criterion.Filter;

            switch (criterion.Field)
            {
                case TextField.Artist: return filter.Matches(artist);
                case TextField.Title: return filter.Matches(title);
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

        private static bool MatchesAnyField(OptionalTextFilter term, BeatmapMeta meta, string title, string artist, string difficultyName) =>
            term.Matches(difficultyName)
            || term.Matches(meta.Mapper)
            || term.Matches(artist)
            || term.Matches(title)
            || term.Matches(meta.Tags);
    }
}
