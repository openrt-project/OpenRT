using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Beatmaps;

namespace OpenRT.Rating
{
    /// <summary>
    /// A difficulty as the rating calculator reads it, in chart time at the original speed: the input
    /// adapter between OpenRT's chart model and the calculator. It reproduces what the reference dataset
    /// generator feeds the calculator, so both calculators start from the same input.
    /// </summary>
    internal sealed class RatingChart
    {
        // A chart without an overall difficulty (or with 0) is rated at the default.
        private const double DefaultOverallDifficulty = 5.0;

        public IReadOnlyList<RatingNote> Notes { get; }
        public IReadOnlyList<RatingSection> Sections { get; }
        public double OverallDifficulty { get; }

        private RatingChart(IReadOnlyList<RatingNote> notes, IReadOnlyList<RatingSection> sections, double overallDifficulty)
        {
            Notes = notes;
            Sections = sections;
            OverallDifficulty = overallDifficulty;
        }

        /// <summary>
        /// Reads a loaded difficulty. Every note counts, whatever its type: only holds (type exactly
        /// "hold" with an end) last, and notes on keys outside the layout still set the chart's timing.
        /// </summary>
        public static RatingChart From(BeatmapSet set, BeatmapDifficulty difficulty)
        {
            var timing = difficulty.ChartTimingPoints is { Count: > 0 } own
                ? Snaps.TimingFromPoints(own)
                : Snaps.TimingFromMeta(set.Meta);
            var hitNotes = difficulty.Notes;

            var starts = new double[hitNotes.Count];
            for (int i = 0; i < starts.Length; i++) starts[i] = StartOf(hitNotes[i]);
            int[] snaps = Snaps.NoteSnaps(starts, timing);

            var notes = new List<RatingNote>(hitNotes.Count);
            for (int i = 0; i < hitNotes.Count; i++)
            {
                var hit = hitNotes[i];
                string rawKey = hit.Key ?? "";
                notes.Add(new RatingNote
                {
                    RawKey = rawKey,
                    KeyIndex = KeyLayout.IndexOf(rawKey.ToLowerInvariant()),
                    Start = starts[i],
                    End = hit.EndTime is TimeSpan end ? ChartTime.ToMilliseconds(end) : 0,
                    IsHold = hit.TypeString == "hold",
                    SnapRel = snaps[i],
                });
            }

            var sections = difficulty.TypingSections
                .Select(s => new RatingSection(ChartTime.ToMilliseconds(s.StartTime), ChartTime.ToMilliseconds(s.EndTime), s.Text?.Length ?? 0))
                .ToList();

            double od = difficulty.OverallDifficulty;
            return new RatingChart(notes, sections, od == 0 || double.IsNaN(od) ? DefaultOverallDifficulty : od);
        }

        private static double StartOf(HitNote note) => (note.Time ?? note.RawStartTime) is TimeSpan start ? ChartTime.ToMilliseconds(start) : 0.0;

        /// <summary>Measures of the chart at its original speed that decide whether it is beyond human play.</summary>
        public ChartLimits Limits()
        {
            var starts = Notes.Select(n => (n.RawKey, T: n.Start)).OrderBy(n => n.T).ToList();

            int peakNotes1s = 0;
            for (int i = 0, j = 0; i < starts.Count; i++)
            {
                while (starts[i].T - starts[j].T >= 1000) j++;
                peakNotes1s = Math.Max(peakNotes1s, i - j + 1);
            }

            var lastByKey = new Dictionary<string, double>(StringComparer.Ordinal);
            double? minSameKeyGapMs = null;
            foreach (var (key, t) in starts)
            {
                if (lastByKey.TryGetValue(key, out double prev) && t > prev)
                {
                    minSameKeyGapMs = minSameKeyGapMs == null ? t - prev : Math.Min(minSameKeyGapMs.Value, t - prev);
                }
                lastByKey[key] = t;
            }

            // Chord members share an editor timestamp; rounding to whole milliseconds absorbs float noise.
            var keysAt = new Dictionary<double, HashSet<string>>();
            foreach (var (key, t) in starts)
            {
                double ms = RatingMath.RoundHalfUp(t);
                if (!keysAt.TryGetValue(ms, out var keys)) keysAt[ms] = keys = new HashSet<string>(StringComparer.Ordinal);
                keys.Add(key);
            }
            int maxChordNotes = keysAt.Values.Select(k => k.Count).DefaultIfEmpty(0).Max();

            int holds = Notes.Count(n => n.IsHold);
            double typingCps95 = Typing.TypingSpeedForAccuracy(Sections, Notes.Count - holds, holds, 0.95);
            return new ChartLimits(peakNotes1s, minSameKeyGapMs, maxChordNotes, typingCps95);
        }
    }
}
