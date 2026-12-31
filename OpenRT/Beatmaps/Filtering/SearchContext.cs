using System;
using OpenRT.Rating;

namespace OpenRT.Beatmaps.Filtering
{
    /// <summary>
    /// Data the library cannot compute itself: what the caller knows about a difficulty or a set beyond the
    /// stored chart summary. Both delegates may run on any thread, many times per search, and must not
    /// throw.
    /// </summary>
    public sealed class SearchContext
    {
        /// <summary>No rating source and no add dates.</summary>
        public static readonly SearchContext Empty = new();

        /// <summary>
        /// The rating the screen shows for a difficulty (Rhythm Rating or official star rating, at the selected speed), or
        /// null while it has none. With a source, the keywords <c>rr</c>, <c>star</c>, <c>stars</c> and <c>sr</c> all compare
        /// this value, a difficulty without one never satisfies them, and the rating sort lists such difficulties last.
        /// Without a source, <c>rr</c> matches nothing and the star keywords compare the star rating stored with the chart.
        /// </summary>
        public Func<BeatmapDifficulty, double?>? RatingOf { get; init; }

        /// <summary>
        /// When a set was added to the library (UTC). Without it every set counts as added at the same
        /// time, which leaves the add-date sort and tie-break to the set key.
        /// </summary>
        public Func<BeatmapSet, DateTime>? DateAddedOf { get; init; }

        /// <summary>
        /// Optional comparability scale resolver for <see cref="SortMode.Rating"/> grouping.
        /// Defaults to <see cref="RatingCatalog.ScaleFor(BeatmapDifficulty, bool)"/>.
        /// </summary>
        public Func<BeatmapDifficulty, string>? ScaleOf { get; init; }

        /// <summary>The comparability scale of <paramref name="difficulty"/>.</summary>
        public string ScaleFor(BeatmapDifficulty difficulty) => ScaleOf?.Invoke(difficulty) ?? RatingCatalog.ScaleFor(difficulty);

        /// <summary>The shown rating of <paramref name="difficulty"/>, or null when it is unknown or not a finite number.</summary>
        public double? RatingFor(BeatmapDifficulty difficulty)
        {
            double? rating = RatingOf?.Invoke(difficulty);
            return rating.HasValue && double.IsFinite(rating.Value) ? rating : null;
        }

        /// <summary>
        /// The value a star keyword compares: the shown rating with a source, the stored star rating without one. Null for a
        /// difficulty the source has no rating for.
        /// </summary>
        public double? StarsFor(BeatmapDifficulty difficulty) => RatingOf == null ? difficulty.StarRating : RatingFor(difficulty);

        /// <summary>
        /// The rating used for ordering: the shown rating, or the stored star rating when there is no source. Null with a
        /// source and no rating, which orders after every rating (a star rating is on another scale and would interleave).
        /// </summary>
        public double? SortRatingFor(BeatmapDifficulty difficulty) => RatingFor(difficulty) ?? (RatingOf == null ? difficulty.StarRating : null);

        public DateTime DateAddedFor(BeatmapSet set) => DateAddedOf?.Invoke(set) ?? DateTime.MinValue;
    }
}
