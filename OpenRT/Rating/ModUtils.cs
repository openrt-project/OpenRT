using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenRT.Rating
{
    /// <summary>
    /// Playback rate changes and flam snapping: the
    /// transformations applied to a chart's notes, sections and overall difficulty before strain is
    /// calculated.
    /// </summary>
    internal static class ModUtils
    {
        private const double MinRate = 0.1;
        private const double MaxRate = 2.0;

        // Notes closer than this are treated as a chord.
        internal const double SnapThresholdMs = 20.0;

        // A rate this close to 1 leaves times and overall difficulty untouched.
        private const double NeutralRateTolerance = 0.001;

        internal static double SafeRate(double rate) => Math.Max(MinRate, Math.Min(MaxRate, rate));

        internal static bool IsNeutral(double safeRate) => Math.Abs(safeRate - 1.0) < NeutralRateTolerance;

        /// <summary>Copies of the notes with their times divided by the playback rate (a faster song has smaller times).</summary>
        public static List<RatingNote> ScaleNotes(IReadOnlyList<RatingNote> notes, double rate)
        {
            double safeRate = SafeRate(rate);
            bool neutral = IsNeutral(safeRate);
            var scaled = new List<RatingNote>(notes.Count);
            foreach (var note in notes)
            {
                var copy = neutral
                    ? note.Copy()
                    : new RatingNote
                    {
                        RawKey = note.RawKey,
                        KeyIndex = note.KeyIndex,
                        Start = note.Start / safeRate,
                        End = note.End / safeRate,
                        IsHold = note.IsHold,
                        SnapRel = note.SnapRel,
                    };
                scaled.Add(copy);
            }
            return scaled;
        }

        /// <summary>Copies of the typing sections with their times divided by the playback rate.</summary>
        public static List<RatingSection> ScaleSections(IReadOnlyList<RatingSection> sections, double rate)
        {
            double safeRate = SafeRate(rate);
            if (IsNeutral(safeRate)) return sections.ToList();
            return sections.Select(s => s with { StartTime = s.StartTime / safeRate, EndTime = s.EndTime / safeRate }).ToList();
        }

        /// <summary>
        /// The overall difficulty that keeps the perfect window (80 - 6 * OD milliseconds of wall-clock
        /// time) at the same width relative to the sped-up chart.
        /// </summary>
        public static double ScaleOd(double originalOd, double rate)
        {
            double safeRate = SafeRate(rate);
            if (IsNeutral(safeRate)) return originalOd;

            double originalWindow = 80 - 6 * originalOd;
            double newWindow = originalWindow / safeRate;
            double newOd = (80 - newWindow) / 6;
            return Math.Max(0, Math.Min(11, newOd));
        }

        /// <summary>
        /// Copies of the notes sorted by start (ties keep their order) with notes closer than 20 ms to the
        /// first note of their cluster moved onto its time, so flams are rated as chords rather than as
        /// impossibly fast streams. Hold ends do not move.
        /// </summary>
        public static List<RatingNote> SnapNotes(IReadOnlyList<RatingNote> notes)
        {
            var sorted = notes.Select(n => n.Copy()).OrderBy(n => n.Start).ToList();
            if (sorted.Count == 0) return sorted;

            double clusterTime = sorted[0].Start;
            foreach (var note in sorted)
            {
                double t = note.Start;
                if (t - clusterTime < SnapThresholdMs) note.Start = clusterTime;
                else clusterTime = t;
            }
            return sorted;
        }
    }
}
