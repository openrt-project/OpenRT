using System;
using System.Linq;
using OpenRT.Beatmaps;

namespace OpenRT.Gameplay
{
    /// <summary>The division of the beat that a place in it belongs to, as Mania colors notes by beat.</summary>
    public static class BeatDivision
    {
        /// <summary>A place in the beat is rounded to the nearest of this many equal steps.</summary>
        public const int StepsPerBeat = 48;

        // Coarsest first: the step on the half beat also lies on the finer grids, and belongs to the half.
        private static readonly int[] Divisions = { 1, 2, 3, 4, 6, 8, 12, 16 };

        /// <summary>
        /// The coarsest of 1, 2, 3, 4, 6, 8, 12 and 16 parts of a beat whose grid holds the step nearest to
        /// <paramref name="beat"/>, or 0 when none does. <paramref name="beat"/> counts from any whole beat.
        /// </summary>
        public static int Of(double beat)
        {
            double inBeat = beat - Math.Floor(beat);
            int step = (int)Math.Floor(inBeat * StepsPerBeat + 0.5) % StepsPerBeat;
            foreach (int division in Divisions)
            {
                if (step % (StepsPerBeat / division) == 0) return division;
            }
            return 0;
        }
    }

    /// <summary>
    /// Where each moment of a chart falls in its beat. A chart whose source counts beats on through stops and tempo
    /// changes brings that count (<see cref="BeatmapDifficulty.BeatAnchors"/>); any other chart starts a new beat at each
    /// timing point.
    /// </summary>
    public sealed class BeatGrid
    {
        // A chart file may hold times in whole milliseconds, so a note meant for a timing point can lie just before it,
        // by less than one of them: a point a whole millisecond later is another moment's.
        private const long TimingPointLead = TimeSpan.TicksPerMillisecond - 1;

        // The anchors and notes of a counted chart come out of one calculation and differ by rounding at most.
        private const long CountedLead = 10;

        private readonly BeatAnchor[] anchors;
        private readonly long lead;

        private BeatGrid(BeatAnchor[] anchors, long lead)
        {
            this.anchors = anchors;
            this.lead = lead;
        }

        /// <summary>The grid of <paramref name="difficulty"/>, whose timing points must be loaded.</summary>
        public static BeatGrid Of(BeatmapDifficulty difficulty)
        {
            ArgumentNullException.ThrowIfNull(difficulty);
            if (difficulty.BeatAnchors is { Count: > 0 } counted)
                return new BeatGrid(counted.ToArray(), CountedLead);

            var restarting = NoteColouring.PointsOf(difficulty)
                .Select(point => new BeatAnchor(point.Time.Ticks, 0.0, point.BeatLengthMs))
                .ToArray();
            return new BeatGrid(restarting, TimingPointLead);
        }

        /// <summary>
        /// The <see cref="BeatDivision"/> of <paramref name="time"/>, or null when the chart has no tempo to measure it by.
        /// </summary>
        public int? DivisionAt(TimeSpan time)
        {
            if (anchors.Length == 0) return null;

            long at = time.Ticks + lead;
            int low = 0, high = anchors.Length;
            while (low < high)
            {
                int middle = low + (high - low) / 2;
                if (anchors[middle].TimeTicks <= at) low = middle + 1;
                else high = middle;
            }

            // A time before the first anchor is measured backwards from it.
            BeatAnchor anchor = anchors[Math.Max(0, low - 1)];
            if (!(anchor.BeatLengthMs > 0.0)) return null;
            double beats = (time.Ticks - anchor.TimeTicks) / (anchor.BeatLengthMs * TimeSpan.TicksPerMillisecond);
            return BeatDivision.Of(anchor.Beat + beats);
        }
    }
}
