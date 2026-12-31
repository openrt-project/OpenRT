using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Rating.Skills;

namespace OpenRT.Rating
{
    /// <summary>Rows of simultaneous notes and strain aggregation.</summary>
    internal static class Normalization
    {
        // Holds shorter than this are rated as taps.
        internal const double MinHoldMs = 40.0;

        // Notes within this distance of a row's first note join the row.
        internal const double ChordToleranceMs = 10.0;

        private const double MinPeakWeight = 0.001;

        /// <summary>
        /// Groups notes into rows by time. Notes on keys outside the layout stay in their rows (with key
        /// index -1) so that row times, and the chart's first note, still count them.
        /// </summary>
        public static List<Row> NormalizeNotes(IReadOnlyList<RatingNote> notes)
        {
            var rows = new List<Row>();
            if (notes.Count == 0) return rows;

            var ordered = notes.OrderBy(n => n.Start).ToList();
            Row current = new(ordered[0].Start);
            current.Notes.Add(ToRowNote(ordered[0]));
            for (int i = 1; i < ordered.Count; i++)
            {
                var note = ordered[i];
                if (Math.Abs(note.Start - current.Time) < ChordToleranceMs)
                {
                    current.Notes.Add(ToRowNote(note));
                }
                else
                {
                    rows.Add(current);
                    current = new Row(note.Start);
                    current.Notes.Add(ToRowNote(note));
                }
            }
            rows.Add(current);
            return rows;
        }

        private static RowNote ToRowNote(RatingNote note)
        {
            double duration = 0;
            if (note.IsHold && note.End != 0)
            {
                duration = Math.Max(0, note.End - note.Start);
                if (duration < MinHoldMs) duration = 0;
            }
            return new RowNote(note.KeyIndex, duration, note.SnapRel);
        }

        /// <summary>
        /// Top-heavy aggregation: the hardest peak counts fully and each next one counts less, so a chart's
        /// rating is defined by its hardest stretch. Peaks are visited from the hardest down, and the weight
        /// shrinks by <paramref name="decay"/> after each, stopping when it is negligible. A run of equal peaks is visited
        /// one peak at a time, so the additions are the same, in the same order, as over a list of every peak.
        /// </summary>
        public static double AggregatePeaks(PeakRuns peaks, double decay)
        {
            double total = 0;
            double weight = 1.0;
            foreach (var (peak, count) in peaks.Descending())
            {
                for (long i = 0; i < count; i++)
                {
                    total += peak * weight;
                    weight *= decay;
                    if (weight < MinPeakWeight) return total;
                }
            }
            return total;
        }
    }
}
