using System.Collections.Generic;

namespace OpenRT.Rating
{
    /// <summary>
    /// A chart note as the rating calculator reads it. Times are milliseconds of chart time (scaled by
    /// the playback rate for rated copies).
    /// </summary>
    internal sealed class RatingNote
    {
        /// <summary>The key exactly as the chart names it, for the limits that compare raw key names.</summary>
        public string RawKey { get; init; } = "";

        /// <summary>The key's index in <see cref="KeyLayout"/>, or -1 when the layout does not contain it.</summary>
        public int KeyIndex { get; init; } = -1;

        public double Start { get; set; }

        /// <summary>The hold's end; 0 when the note has none.</summary>
        public double End { get; init; }

        public bool IsHold { get; init; }

        /// <summary>Rhythm snap relative to the nearest other note (see <see cref="Snaps"/>).</summary>
        public int SnapRel { get; init; }

        public RatingNote Copy() => new()
        {
            RawKey = RawKey,
            KeyIndex = KeyIndex,
            Start = Start,
            End = End,
            IsHold = IsHold,
            SnapRel = SnapRel,
        };
    }

    /// <summary>A typing section: a window of time and the number of characters typed inside it.</summary>
    internal readonly record struct RatingSection(double StartTime, double EndTime, int Characters);

    /// <summary>A note of a row (notes closer than the chord tolerance), on a key of the layout.</summary>
    internal readonly record struct RowNote(int KeyIndex, double Duration, int SnapRel);

    /// <summary>Notes pressed together, at the time of the first of them.</summary>
    internal sealed class Row
    {
        public double Time { get; internal set; }
        public List<RowNote> Notes { get; } = new();

        public Row(double time)
        {
            Time = time;
        }
    }
}
