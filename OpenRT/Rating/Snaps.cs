using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Beatmaps;

namespace OpenRT.Rating
{
    /// <summary>A timing section with its start in seconds and its length of one beat.</summary>
    internal readonly record struct SnapTimingPoint(double TimeSeconds, double Bpm, int BeatUnit);

    /// <summary>
    /// RhythmTyper's rhythm snaps, computed the way the game client computes them.
    ///
    /// A note's absolute snap is the coarsest beat division whose grid it sits on; its relative snap is
    /// the beat division matching the gap to the nearest other note, falling back to the absolute snap
    /// when no division matches. 0 means the note is on no grid. Times are chart time: snaps do not
    /// change under speed mods, so they are computed once per difficulty before any rate scaling.
    /// </summary>
    internal static class Snaps
    {
        private static readonly int[] SnapDivisors = { 1, 2, 3, 4, 6, 8, 12, 16 };

        // Tolerances: 5 ms for grid positions (seconds), 0.005 beats for gaps between notes.
        private const double SnapTolerance = 0.005;
        private const double FullBeat = 0.995;

        private static readonly (double Fraction, int Divisor)[] RelativeGaps =
        {
            (0.5, 2), (1.0 / 3, 3), (0.25, 4), (1.0 / 6, 6), (0.125, 8), (1.0 / 12, 12), (0.0625, 16),
        };

        /// <summary>
        /// The set's timing points in seconds, sorted. A point's time is its offset (milliseconds, read as a chart time) when
        /// it has one, else its time in seconds as the chart wrote it; a set without timing points gets one from its bpm and
        /// offset.
        /// </summary>
        public static List<SnapTimingPoint> TimingFromMeta(BeatmapMeta meta)
        {
            if (meta.TimingPoints.Count == 0)
            {
                return new List<SnapTimingPoint> { new(ChartTime.ToSeconds(meta.Offset), meta.Bpm != 0 ? meta.Bpm : 120.0, 4) };
            }

            return TimingFromPoints(meta.TimingPoints);
        }

        /// <summary>
        /// Timing points in seconds, sorted stably by start time.
        /// </summary>
        public static List<SnapTimingPoint> TimingFromPoints(IReadOnlyList<TimingPoint> points)
        {
            // OrderBy is stable, like the reference sort, so points at one time keep their listed order.
            return points
                .Where(p => p != null)
                .Select(p => new SnapTimingPoint(
                    SecondsOf(p),
                    p.Bpm,
                    p.TimeSignature is { Length: > 1 } signature && signature[1] != 0 ? signature[1] : 4))
                .OrderBy(p => p.TimeSeconds)
                .ToList();
        }

        // A note sitting exactly on the 5 ms snap tolerance is decided by the last bits of the grid anchor. The reference tools
        // anchor the grid at the double the chart wrote (1.6849999999999998), so a time in seconds is not rounded to ticks
        // here, except to clamp a magnitude beyond what a chart time can hold.
        private static double SecondsOf(TimingPoint point)
        {
            if (point.Offset is TimeSpan offset) return ChartTime.ToSeconds(offset);
            if (point.TimeSeconds is double seconds)
                return Math.Abs(seconds) <= MaxChartSeconds ? seconds : ChartTime.ToSeconds(ChartTime.FromSeconds(seconds));
            return ChartTime.ToSeconds(point.Time);
        }

        private static readonly double MaxChartSeconds = ChartTime.ToSeconds(ChartTime.MaxMagnitude);

        /// <summary>The latest timing point at or before <paramref name="t"/> (seconds), else the first one.</summary>
        private static SnapTimingPoint? ActiveTimingPoint(List<SnapTimingPoint> points, double t)
        {
            if (points.Count == 0) return null;
            var active = points[0];
            foreach (var point in points)
            {
                if (point.TimeSeconds > t) break;
                active = point;
            }
            return active;
        }

        /// <summary>Length of one beat in seconds; the time signature's denominator sets the beat unit.</summary>
        private static double BeatSeconds(SnapTimingPoint point) => 60.0 / point.Bpm * (4.0 / point.BeatUnit);

        private static int AbsoluteSnap(double t, SnapTimingPoint point)
        {
            if (point.Bpm == 0) return 0;
            double offset = t - point.TimeSeconds;
            double beat = BeatSeconds(point);
            foreach (int divisor in SnapDivisors)
            {
                double step = beat / divisor;
                if (Math.Abs(offset - RatingMath.RoundHalfUp(offset / step) * step) < SnapTolerance) return divisor;
            }
            return 0;
        }

        private static int RelativeSnap(double t, double? other, SnapTimingPoint point)
        {
            if (point.Bpm == 0 || other == null) return AbsoluteSnap(t, point);
            double beats = Math.Abs(other.Value - t) / BeatSeconds(point);
            if (beats >= FullBeat) return 1;
            foreach (var (fraction, divisor) in RelativeGaps)
            {
                if (Math.Abs(beats - fraction) < SnapTolerance) return divisor;
            }
            return AbsoluteSnap(t, point);
        }

        /// <summary>
        /// The relative snap of each note, given its start in chart milliseconds. Notes at the same time
        /// share one value; the nearest other note is the closer neighbouring distinct time.
        /// </summary>
        public static int[] NoteSnaps(IReadOnlyList<double> timesMs, List<SnapTimingPoint> points)
        {
            var times = new double[timesMs.Count];
            for (int i = 0; i < times.Length; i++) times[i] = timesMs[i] / 1000.0;

            var distinct = times.Distinct().ToArray();
            Array.Sort(distinct);
            var indexOf = new Dictionary<double, int>(distinct.Length);
            for (int i = 0; i < distinct.Length; i++) indexOf[distinct[i]] = i;

            var snaps = new int[times.Length];
            for (int n = 0; n < times.Length; n++)
            {
                double t = times[n];
                var point = ActiveTimingPoint(points, t);
                if (point == null || point.Value.Bpm == 0)
                {
                    snaps[n] = 0;
                    continue;
                }

                int i = indexOf[t];
                double? prev = i > 0 ? distinct[i - 1] : null;
                double? next = i + 1 < distinct.Length ? distinct[i + 1] : null;
                double? nearest = next == null || (prev != null && t - prev.Value <= next.Value - t) ? prev : next;
                snaps[n] = RelativeSnap(t, nearest, point.Value);
            }
            return snaps;
        }
    }
}
