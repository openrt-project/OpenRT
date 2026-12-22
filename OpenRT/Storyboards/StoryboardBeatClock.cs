using System;
using System.Collections.Generic;
using OpenRT.Beatmaps;
using OpenRT.Formats;

namespace OpenRT.Storyboards
{
    /// <summary>Structured script API, asset, or limit failure raised during storyboard script execution.</summary>
    public sealed class OrtbScriptException : Exception
    {
        public string ErrorCode { get; }

        public OrtbScriptException(string errorCode, string message, Exception? innerException = null)
            : base(message, innerException)
        {
            ErrorCode = errorCode;
        }
    }

    /// <summary>Normalized timing point for storyboard beat-to-tick conversions.</summary>
    public readonly record struct StoryboardTimingPoint(long TimeTicks, double Bpm, int BeatsPerBar = 4, int BeatUnit = 4);

    /// <summary>
    /// IEEE 754 double beat/tick conversion clock defined in <c>docs/formats/ortb.md</c> ("Beats and ticks").
    /// </summary>
    public sealed class StoryboardBeatClock
    {
        private const double TicksPerMinuteQuarter = 2_400_000_000.0;

        private readonly StoryboardTimingPoint[] points;
        private readonly double[] beatLengths;
        private readonly double[] beatPositions;
        private readonly string? invalidReason;

        public StoryboardBeatClock(IReadOnlyList<StoryboardTimingPoint> timingPoints)
        {
            ArgumentNullException.ThrowIfNull(timingPoints);
            int n = timingPoints.Count;
            points = new StoryboardTimingPoint[n];
            beatLengths = new double[n];
            beatPositions = new double[n];

            if (n == 0)
            {
                invalidReason = "Chart has no timing points; beat helpers cannot be used.";
                return;
            }

            for (int i = 0; i < n; i++)
            {
                var tp = timingPoints[i];
                points[i] = tp;
                if (!double.IsFinite(tp.Bpm) || tp.Bpm <= 0.0)
                {
                    invalidReason = $"Timing point {i} has non-positive or non-finite BPM ({tp.Bpm}).";
                    return;
                }
                if (tp.BeatUnit <= 0 || tp.BeatsPerBar <= 0)
                {
                    invalidReason = $"Timing point {i} has invalid meter {tp.BeatsPerBar}/{tp.BeatUnit}.";
                    return;
                }
                // Formula evaluated in the exact order specified by docs/formats/ortb.md.
                beatLengths[i] = TicksPerMinuteQuarter / (tp.Bpm * tp.BeatUnit);
                if (!double.IsFinite(beatLengths[i]) || beatLengths[i] <= 0.0)
                {
                    invalidReason = $"Timing point {i} produced an invalid beat length.";
                    return;
                }
            }

            beatPositions[0] = 0.0;
            for (int i = 0; i < n - 1; i++)
            {
                beatPositions[i + 1] = beatPositions[i] + (points[i + 1].TimeTicks - points[i].TimeTicks) / beatLengths[i];
                if (!double.IsFinite(beatPositions[i + 1]))
                {
                    invalidReason = $"Timing point {i + 1} beat position overflowed.";
                    return;
                }
            }
        }

        public static StoryboardBeatClock FromOrtm(IReadOnlyList<OrtmTimingPoint> timingPoints)
        {
            ArgumentNullException.ThrowIfNull(timingPoints);
            var list = new StoryboardTimingPoint[timingPoints.Count];
            for (int i = 0; i < timingPoints.Count; i++)
            {
                var tp = timingPoints[i];
                list[i] = new StoryboardTimingPoint(tp.TimeTicks, tp.Bpm, tp.MeterNumerator, tp.MeterDenominator);
            }
            return new StoryboardBeatClock(list);
        }

        public static StoryboardBeatClock FromBeatmap(IReadOnlyList<TimingPoint> timingPoints)
        {
            ArgumentNullException.ThrowIfNull(timingPoints);
            var list = new StoryboardTimingPoint[timingPoints.Count];
            for (int i = 0; i < timingPoints.Count; i++)
            {
                var tp = timingPoints[i];
                int num = tp.TimeSignature is { Length: >= 1 } && tp.TimeSignature[0] > 0 ? tp.TimeSignature[0] : 4;
                int den = tp.TimeSignature is { Length: >= 2 } && tp.TimeSignature[1] > 0 ? tp.TimeSignature[1] : 4;
                list[i] = new StoryboardTimingPoint(tp.Time.Ticks, tp.Bpm, num, den);
            }
            return new StoryboardBeatClock(list);
        }

        /// <summary>Converts beat position <paramref name="beatPosition"/> to rounded song ticks (ties away from zero).</summary>
        public long Beat(double beatPosition)
        {
            EnsureValid();
            if (!double.IsFinite(beatPosition))
                throw new OrtbScriptException("script.api", "Beat position must be a finite number.");
            int idx = FindSegmentForBeat(beatPosition);
            return ComputeTickAtSegment(idx, beatPosition);
        }

        /// <summary>Converts song time <paramref name="tick"/> to a fractional beat position.</summary>
        public double BeatAt(double tick)
        {
            EnsureValid();
            ValidateScriptTickNumber(tick, "tick");
            int idx = FindSegmentForTick(tick);
            return beatPositions[idx] + (tick - points[idx].TimeTicks) / beatLengths[idx];
        }

        /// <summary>Returns the duration of one beat at <paramref name="tick"/>, rounded to the nearest whole tick.</summary>
        public long BeatLength(double tick)
        {
            EnsureValid();
            ValidateScriptTickNumber(tick, "tick");
            int idx = FindSegmentForTick(tick);
            double rounded = Math.Round(beatLengths[idx], MidpointRounding.AwayFromZero);
            if (!double.IsFinite(rounded) || Math.Abs(rounded) > OrtbLimits.MaxScriptTimeMagnitudeTicks)
                throw new OrtbScriptException("script.api", "Beat length exceeds valid script tick range.");
            return (long)rounded;
        }

        /// <summary>Lists the song time in ticks of every first beat of a measure across the chart.</summary>
        public long[] Downbeats(long chartLengthTicks, int maxCount = OrtbLimits.DefaultMaxArraySize)
        {
            EnsureValid();
            if (Math.Abs(chartLengthTicks) > OrtbLimits.MaxScriptTimeMagnitudeTicks)
                throw new OrtbScriptException("script.api", "Chart length exceeds valid script tick range.");
            var result = new List<long>();
            int n = points.Length;
            for (int i = 0; i < n; i++)
            {
                double bpb = points[i].BeatsPerBar;
                for (long k = 0; ; k++)
                {
                    double pos = beatPositions[i] + k * bpb;
                    if (i < n - 1 && pos >= beatPositions[i + 1])
                        break;
                    long tick = ComputeTickAtSegment(i, pos);
                    if (i == n - 1 && tick > chartLengthTicks)
                        break;
                    if (result.Count >= maxCount)
                        throw new OrtbScriptException("limit.memory", $"Downbeat count exceeded maximum array size {maxCount}.");
                    result.Add(tick);
                }
            }
            return result.ToArray();
        }

        private void EnsureValid()
        {
            if (invalidReason != null)
                throw new OrtbScriptException("script.api", invalidReason);
        }

        private int FindSegmentForBeat(double b)
        {
            if (b < beatPositions[0]) return 0;
            int idx = 0;
            for (int i = 1; i < beatPositions.Length; i++)
            {
                if (beatPositions[i] <= b) idx = i;
                else break;
            }
            return idx;
        }

        private int FindSegmentForTick(double t)
        {
            if (t < points[0].TimeTicks) return 0;
            int idx = 0;
            for (int i = 1; i < points.Length; i++)
            {
                if (points[i].TimeTicks <= t) idx = i;
                else break;
            }
            return idx;
        }

        private long ComputeTickAtSegment(int idx, double b)
        {
            double delta = Math.Round((b - beatPositions[idx]) * beatLengths[idx], MidpointRounding.AwayFromZero);
            double total = points[idx].TimeTicks + delta;
            if (!double.IsFinite(total) || Math.Abs(total) > OrtbLimits.MaxScriptTimeMagnitudeTicks)
                throw new OrtbScriptException("script.api", $"Computed tick {total} exceeds +/-2^53 tick bounds.");
            return points[idx].TimeTicks + (long)delta;
        }

        internal static void ValidateScriptTickNumber(double value, string name)
        {
            if (!double.IsFinite(value))
                throw new OrtbScriptException("script.api", $"{name} must be a finite number.");
            if (Math.Abs(value) > OrtbLimits.MaxScriptTimeMagnitudeTicks)
                throw new OrtbScriptException("script.api", $"{name} ({value}) exceeds +/-2^53 tick bounds.");
        }
    }
}
