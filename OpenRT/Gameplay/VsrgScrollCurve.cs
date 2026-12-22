using System;
using System.Collections.Generic;
using OpenRT.Beatmaps;

namespace OpenRT.Gameplay
{
    /// <summary>
    /// Prefix-integrated piecewise-linear scroll curve for VSRG charts.
    /// Builds in O(S log S) from <see cref="ScrollVelocityPoint"/> segments (with optional BPM normalization)
    /// and evaluates visual time and receptor distance in O(log S) via binary search.
    /// </summary>
    public sealed class VsrgScrollCurve
    {
        private const double TicksPerSecond = TimeSpan.TicksPerSecond;
        private const double TicksPerMillisecond = TimeSpan.TicksPerMillisecond;
        private const double DefaultMultiplier = 1.0;

        private readonly record struct Segment(long TimeTicks, double Multiplier, double PrefixVisualSeconds);
        private readonly record struct RawPoint(long TimeTicks, int Order, double Value);

        /// <summary>Shared constant-speed curve (1.0x everywhere).</summary>
        public static VsrgScrollCurve Constant { get; } = new(null);

        private readonly Segment[] segments;

        /// <summary>Number of normalized scroll-velocity change points in this curve.</summary>
        public int SegmentCount => segments.Length;

        /// <summary>
        /// Builds a scroll curve from <paramref name="scrollVelocities"/>.
        /// When <paramref name="timingPoints"/> is non-empty, each segment's effective multiplier is scaled by
        /// <c>bpm / effectiveBaseBpm</c> (where <c>effectiveBaseBpm</c> is <paramref name="baseBpm"/> if positive
        /// and finite, or the first valid timing point's BPM). When <paramref name="timingPoints"/> is null or empty,
        /// SV multipliers are integrated directly with a 1.0 default before the first SV point.
        /// </summary>
        public VsrgScrollCurve(
            IReadOnlyList<ScrollVelocityPoint>? scrollVelocities,
            IReadOnlyList<TimingPoint>? timingPoints = null,
            double? baseBpm = null)
        {
            List<(long TimeTicks, double Multiplier)> svMerged = MergeScrollVelocities(scrollVelocities);
            List<(long TimeTicks, double Multiplier)> effective = MergeWithTimingPoints(svMerged, timingPoints, baseBpm);
            segments = BuildSegments(effective);
        }

        /// <summary>Builds a scroll curve from a <see cref="BeatmapDifficulty"/>.</summary>
        public static VsrgScrollCurve FromDifficulty(
            BeatmapDifficulty difficulty,
            bool normalizeByBpm = false,
            double? baseBpm = null)
        {
            ArgumentNullException.ThrowIfNull(difficulty);
            return new VsrgScrollCurve(
                difficulty.ScrollVelocities,
                normalizeByBpm ? difficulty.TimingPoints : null,
                baseBpm);
        }

        /// <summary>Active scroll-velocity multiplier at <paramref name="chartTicks"/> in O(log S).</summary>
        public double GetMultiplierAt(long chartTicks)
        {
            int idx = FindSegmentIndex(chartTicks);
            return idx < 0 ? DefaultMultiplier : segments[idx].Multiplier;
        }

        /// <summary>Integrated visual time in seconds at <paramref name="chartTicks"/> in O(log S).</summary>
        public double GetVisualTimeSeconds(long chartTicks)
        {
            if (segments.Length == 0)
                return chartTicks / TicksPerSecond;

            int idx = FindSegmentIndex(chartTicks);
            if (idx < 0)
            {
                Segment first = segments[0];
                return first.PrefixVisualSeconds + ((chartTicks - first.TimeTicks) / TicksPerSecond) * DefaultMultiplier;
            }

            Segment seg = segments[idx];
            return seg.PrefixVisualSeconds + ((chartTicks - seg.TimeTicks) / TicksPerSecond) * seg.Multiplier;
        }

        /// <summary>Integrated visual time in seconds at <paramref name="chartMs"/> in O(log S).</summary>
        public double GetVisualTimeSeconds(double chartMs)
        {
            if (!double.IsFinite(chartMs))
                return 0.0;

            double chartSeconds = chartMs / 1000.0;
            if (segments.Length == 0)
                return chartSeconds;

            double chartTicksDouble = chartMs * TicksPerMillisecond;
            int idx = FindSegmentIndexDouble(chartTicksDouble);
            if (idx < 0)
            {
                Segment first = segments[0];
                double firstSec = first.TimeTicks / TicksPerSecond;
                return first.PrefixVisualSeconds + (chartSeconds - firstSec) * DefaultMultiplier;
            }

            Segment seg = segments[idx];
            double segSec = seg.TimeTicks / TicksPerSecond;
            return seg.PrefixVisualSeconds + (chartSeconds - segSec) * seg.Multiplier;
        }

        /// <summary>
        /// Signed visual distance in pixels from the receptor to a note at <paramref name="noteTicks"/> when the
        /// play clock is at <paramref name="currentTicks"/>. Positive values represent notes ahead of the receptor
        /// (or behind under negative SV). Returns 0 if inputs are non-finite or <paramref name="playbackRate"/> is non-positive.
        /// </summary>
        public double GetDistancePixels(long noteTicks, long currentTicks, double pixelsPerSecond, double playbackRate = 1.0)
        {
            return DistanceBetween(
                GetVisualTimeSeconds(noteTicks), GetVisualTimeSeconds(currentTicks), pixelsPerSecond, playbackRate);
        }

        /// <summary>
        /// The same distance from two values of <see cref="GetVisualTimeSeconds(long)"/>, for a caller that keeps a note's
        /// visual time and so needs no search per frame.
        /// </summary>
        public static double DistanceBetween(
            double noteVisualSeconds, double currentVisualSeconds, double pixelsPerSecond, double playbackRate)
        {
            if (!double.IsFinite(pixelsPerSecond) || !double.IsFinite(playbackRate) || playbackRate <= 0.0)
                return 0.0;

            double deltaVisualSec = noteVisualSeconds - currentVisualSeconds;
            double distance = (deltaVisualSec / playbackRate) * pixelsPerSecond;
            return double.IsFinite(distance) ? distance : 0.0;
        }

        /// <summary>
        /// Signed visual distance in pixels from the receptor to a note at <paramref name="noteMs"/> when the
        /// play clock is at <paramref name="currentMs"/>.
        /// </summary>
        public double GetDistancePixels(double noteMs, double currentMs, double pixelsPerSecond, double playbackRate = 1.0)
        {
            if (!double.IsFinite(noteMs) || !double.IsFinite(currentMs)
                || !double.IsFinite(pixelsPerSecond) || !double.IsFinite(playbackRate) || playbackRate <= 0.0)
                return 0.0;

            double deltaVisualSec = GetVisualTimeSeconds(noteMs) - GetVisualTimeSeconds(currentMs);
            double distance = (deltaVisualSec / playbackRate) * pixelsPerSecond;
            return double.IsFinite(distance) ? distance : 0.0;
        }

        /// <summary>
        /// Converts a signed receptor distance to a screen-space Y coordinate:
        /// <c>receptorY + distancePixels</c> for upscroll and <c>receptorY - distancePixels</c> for downscroll.
        /// </summary>
        public static double GetNoteY(double receptorY, double distancePixels, bool upscroll) =>
            upscroll ? receptorY + distancePixels : receptorY - distancePixels;

        private int FindSegmentIndex(long chartTicks)
        {
            int lo = 0;
            int hi = segments.Length - 1;
            int result = -1;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (segments[mid].TimeTicks <= chartTicks)
                {
                    result = mid;
                    lo = mid + 1;
                }
                else
                {
                    hi = mid - 1;
                }
            }
            return result;
        }

        private int FindSegmentIndexDouble(double chartTicks)
        {
            int lo = 0;
            int hi = segments.Length - 1;
            int result = -1;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (segments[mid].TimeTicks <= chartTicks)
                {
                    result = mid;
                    lo = mid + 1;
                }
                else
                {
                    hi = mid - 1;
                }
            }
            return result;
        }

        private static List<(long TimeTicks, double Multiplier)> MergeScrollVelocities(IReadOnlyList<ScrollVelocityPoint>? points)
        {
            if (points == null || points.Count == 0)
                return new List<(long, double)>();

            var raw = new List<RawPoint>(points.Count);
            for (int i = 0; i < points.Count; i++)
            {
                ScrollVelocityPoint pt = points[i];
                double mult = double.IsFinite(pt.Multiplier) ? pt.Multiplier : DefaultMultiplier;
                raw.Add(new RawPoint(pt.TimeTicks, i, mult));
            }
            return SortAndDeduplicateLastWins(raw);
        }

        private static List<(long TimeTicks, double Multiplier)> MergeWithTimingPoints(
            List<(long TimeTicks, double Multiplier)> svPoints,
            IReadOnlyList<TimingPoint>? timingPoints,
            double? baseBpm)
        {
            if (timingPoints == null || timingPoints.Count == 0)
                return svPoints;

            var rawTiming = new List<RawPoint>(timingPoints.Count);
            for (int i = 0; i < timingPoints.Count; i++)
            {
                TimingPoint tp = timingPoints[i];
                if (double.IsFinite(tp.Bpm) && tp.Bpm > 0.0)
                    rawTiming.Add(new RawPoint(tp.Time.Ticks, i, tp.Bpm));
            }
            if (rawTiming.Count == 0)
                return svPoints;

            List<(long TimeTicks, double Bpm)> bpms = SortAndDeduplicateLastWins(rawTiming);
            double effectiveBaseBpm = baseBpm is double b && double.IsFinite(b) && b > 0.0 ? b : bpms[0].Bpm;

            var merged = new List<(long TimeTicks, double Multiplier)>(svPoints.Count + bpms.Count);
            int s = 0, t = 0;
            double curSv = DefaultMultiplier;
            double curBpmScale = DefaultMultiplier;

            while (s < svPoints.Count || t < bpms.Count)
            {
                long nextTicks;
                if (s < svPoints.Count && (t >= bpms.Count || svPoints[s].TimeTicks < bpms[t].TimeTicks))
                    nextTicks = svPoints[s].TimeTicks;
                else if (t < bpms.Count && (s >= svPoints.Count || bpms[t].TimeTicks < svPoints[s].TimeTicks))
                    nextTicks = bpms[t].TimeTicks;
                else
                    nextTicks = svPoints[s].TimeTicks;

                if (t < bpms.Count && bpms[t].TimeTicks == nextTicks)
                {
                    curBpmScale = bpms[t].Bpm / effectiveBaseBpm;
                    t++;
                }
                if (s < svPoints.Count && svPoints[s].TimeTicks == nextTicks)
                {
                    curSv = svPoints[s].Multiplier;
                    s++;
                }

                double combined = curBpmScale * curSv;
                merged.Add((nextTicks, double.IsFinite(combined) ? combined : DefaultMultiplier));
            }

            return merged;
        }

        private static List<(long TimeTicks, double Value)> SortAndDeduplicateLastWins(List<RawPoint> raw)
        {
            raw.Sort(static (a, b) =>
            {
                int cmp = a.TimeTicks.CompareTo(b.TimeTicks);
                return cmp != 0 ? cmp : a.Order.CompareTo(b.Order);
            });

            var result = new List<(long TimeTicks, double Value)>(raw.Count);
            for (int i = 0; i < raw.Count; i++)
            {
                RawPoint current = raw[i];
                if (result.Count > 0 && result[^1].TimeTicks == current.TimeTicks)
                    result[^1] = (current.TimeTicks, current.Value);
                else
                    result.Add((current.TimeTicks, current.Value));
            }
            return result;
        }

        private static Segment[] BuildSegments(List<(long TimeTicks, double Multiplier)> points)
        {
            if (points.Count == 0)
                return Array.Empty<Segment>();

            var built = new Segment[points.Count];
            double prefix = (points[0].TimeTicks / TicksPerSecond) * DefaultMultiplier;
            built[0] = new Segment(points[0].TimeTicks, points[0].Multiplier, prefix);

            for (int i = 1; i < points.Count; i++)
            {
                Segment prev = built[i - 1];
                double dtSec = (points[i].TimeTicks - prev.TimeTicks) / TicksPerSecond;
                prefix = prev.PrefixVisualSeconds + dtSec * prev.Multiplier;
                built[i] = new Segment(points[i].TimeTicks, points[i].Multiplier, prefix);
            }

            // Re-anchor so visual time at tick 0 is 0.0 even when the first SV change occurs before tick 0.
            double originOffset = EvaluateRaw(built, 0L);
            if (originOffset != 0.0)
            {
                for (int i = 0; i < built.Length; i++)
                    built[i] = built[i] with { PrefixVisualSeconds = built[i].PrefixVisualSeconds - originOffset };
            }

            return built;
        }

        private static double EvaluateRaw(Segment[] built, long chartTicks)
        {
            if (chartTicks < built[0].TimeTicks)
                return built[0].PrefixVisualSeconds + ((chartTicks - built[0].TimeTicks) / TicksPerSecond) * DefaultMultiplier;

            int idx = 0;
            for (int i = 0; i < built.Length; i++)
            {
                if (built[i].TimeTicks <= chartTicks) idx = i;
                else break;
            }
            Segment seg = built[idx];
            return seg.PrefixVisualSeconds + ((chartTicks - seg.TimeTicks) / TicksPerSecond) * seg.Multiplier;
        }
    }
}
