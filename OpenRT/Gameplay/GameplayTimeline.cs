using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Beatmaps;

namespace OpenRT.Gameplay
{
    /// <summary>A stretch of chart time.</summary>
    public readonly record struct TimeRange(TimeSpan Start, TimeSpan End);

    /// <summary>
    /// Rhythm Typer's start-of-map and break rules, in chart time. The intro can be skipped when the first object
    /// (a note or a typing section) starts more than 4 s in, landing 3 s before it. A break is shown where objects are more
    /// than 5 s apart in real time (the gap divided by the playback rate), from 1.5 s after the earlier one ends to 3 s
    /// before the next starts; breaks cannot be skipped.
    /// </summary>
    public static class GameplayTimeline
    {
        public static readonly TimeSpan SkipThreshold = TimeSpan.FromMilliseconds(4000);
        public static readonly TimeSpan SkipLead = TimeSpan.FromMilliseconds(3000);
        public static readonly TimeSpan BreakMinimumGap = TimeSpan.FromMilliseconds(5000);
        public static readonly TimeSpan BreakStartAfter = TimeSpan.FromMilliseconds(1500);
        public static readonly TimeSpan BreakEndBefore = TimeSpan.FromMilliseconds(3000);

        /// <summary>Where the earliest note or typing section starts, or null when the chart has none.</summary>
        public static TimeSpan? FirstObjectTime(IEnumerable<HitNote> notes, IEnumerable<TypingSection> typingSections)
        {
            var first = TimeSpan.MaxValue;
            foreach (var note in notes) first = ChartTime.Min(first, note.StartTime);
            foreach (var section in typingSections) first = ChartTime.Min(first, section.StartTime);
            return first == TimeSpan.MaxValue ? null : first;
        }

        /// <summary>Where skipping the intro jumps to, or null when the first object starts within 4 s or there are none.</summary>
        public static TimeSpan? SkipTarget(IEnumerable<HitNote> notes, IEnumerable<TypingSection> typingSections)
        {
            var first = TimeSpan.MaxValue;
            foreach (var note in notes)
            {
                if (note.Type is NoteType.Tap or NoteType.Hold or NoteType.Roll or NoteType.Catch)
                    first = ChartTime.Min(first, note.StartTime);
            }
            foreach (var section in typingSections) first = ChartTime.Min(first, section.StartTime);
            if (first == TimeSpan.MaxValue || first <= SkipThreshold) return null;
            return ChartTime.Max(TimeSpan.Zero, first - SkipLead);
        }

        /// <summary>
        /// Where the last object ends (a hold's or typing section's end, otherwise a note's time), or null when there are
        /// none. Every note type counts, because the playfield judges every note: a play is over once nothing is left to hit.
        /// </summary>
        public static TimeSpan? EndOf(IEnumerable<HitNote> notes, IEnumerable<TypingSection> typingSections)
        {
            var end = TimeSpan.MinValue;
            foreach (var note in notes) end = ChartTime.Max(end, note.EffectiveEndTime);
            foreach (var section in typingSections) end = ChartTime.Max(end, section.EndTime);
            return end == TimeSpan.MinValue ? null : end;
        }

        /// <summary>The break sections of a chart played at <paramref name="rate"/>, in order.</summary>
        public static List<TimeRange> Breaks(IEnumerable<HitNote> notes, IEnumerable<TypingSection> typingSections, double rate)
        {
            var objects = notes.Select(n => (Start: n.StartTime, End: n.EffectiveEndTime))
                .Concat(typingSections.Select(s => (Start: s.StartTime, End: s.EndTime)))
                .OrderBy(o => o.Start)
                .ToList();

            var breaks = new List<TimeRange>();
            TimeSpan? lastEnd = null;
            foreach (var (start, end) in objects)
            {
                // A hold can outlast the notes that follow it, so the gap is measured from the latest end so far. The rate
                // divides the gap in milliseconds, not as a TimeSpan: an extreme gap divided by a small rate would overflow one.
                if (lastEnd is TimeSpan previousEnd
                    && (start - previousEnd).TotalMilliseconds / Math.Max(rate, 0.01) > BreakMinimumGap.TotalMilliseconds)
                {
                    var from = previousEnd + BreakStartAfter;
                    var to = start - BreakEndBefore;
                    if (to > from) breaks.Add(new TimeRange(from, to));
                }
                lastEnd = lastEnd is TimeSpan latest ? ChartTime.Max(latest, end) : end;
            }
            return breaks;
        }
    }
}
