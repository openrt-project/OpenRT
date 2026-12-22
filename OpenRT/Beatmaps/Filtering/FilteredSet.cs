using System.Collections.Generic;

namespace OpenRT.Beatmaps.Filtering
{
    /// <summary>
    /// A set together with the difficulties of it that passed a search, in display order. The set itself is
    /// the library's own object and is never changed by a search.
    /// </summary>
    public sealed class FilteredSet
    {
        public FilteredSet(BeatmapSet set, IReadOnlyList<BeatmapDifficulty> difficulties)
        {
            Set = set;
            Difficulties = difficulties;
        }

        public BeatmapSet Set { get; }

        /// <summary>The matching difficulties of <see cref="Set"/>, lowest rating first.</summary>
        public IReadOnlyList<BeatmapDifficulty> Difficulties { get; }
    }
}
