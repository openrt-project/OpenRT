using System;
using System.Collections.Generic;
using System.Globalization;
using OpenRT.Framework.Graphics;

namespace OpenRT.Gameplay
{
    /// <summary>How Rhythm Typer picks the beat divisor that colours an approach indicator.</summary>
    public enum RelativeSnapMode
    {
        /// <summary>Measure the gap to the closest other note, falling back to the timing grid.</summary>
        Nearest,

        /// <summary>Measure the gap to the next note only.</summary>
        Forward,

        /// <summary>Ignore other notes and read the position on the timing grid.</summary>
        Global,
    }

    /// <summary>Converts <see cref="RelativeSnapMode"/> to and from the strings a skin stores.</summary>
    public static class RelativeSnapModes
    {
        public const string NearestName = "nearest";
        public const string ForwardName = "forward";
        public const string GlobalName = "global";

        /// <summary>
        /// Reads a stored mode as the game does: <see cref="RelativeSnapMode.Forward"/> when none is stored, and the global
        /// rule for a name it does not know.
        /// </summary>
        public static RelativeSnapMode Parse(string? value) => value switch
        {
            null or ForwardName => RelativeSnapMode.Forward,
            NearestName => RelativeSnapMode.Nearest,
            _ => RelativeSnapMode.Global,
        };

        /// <summary>The string a skin stores for <paramref name="mode"/>.</summary>
        public static string Format(RelativeSnapMode mode) => mode switch
        {
            RelativeSnapMode.Forward => ForwardName,
            RelativeSnapMode.Global => GlobalName,
            _ => NearestName,
        };
    }

    /// <summary>
    /// A tempo section as snap colouring sees it. <paramref name="Time"/> is its start,
    /// <paramref name="Bpm"/> the tempo in beats per minute, and <paramref name="Denominator"/> the lower number of the
    /// time signature (0 or negative means 4).
    /// </summary>
    public readonly record struct SnapTimingPoint(TimeSpan Time, double Bpm, int Denominator)
    {
        /// <summary>
        /// Length of one beat in milliseconds: 60000 / bpm scaled by 4 / denominator, so an 8 denominator halves the beat.
        /// 0 when the tempo is not a positive number, which marks the point unusable for snapping.
        /// </summary>
        public double BeatLengthMs
        {
            get
            {
                if (!(Bpm > 0.0)) return 0.0;
                int denominator = Denominator > 0 ? Denominator : 4;
                return 60000.0 / Bpm * (4.0 / denominator);
            }
        }
    }

    /// <summary>
    /// Every note start time of a chart, sorted once so that neighbour queries are binary searches. Hold ends are not
    /// part of the index; the caller passes only starts, from every key.
    /// </summary>
    public sealed class SnapNeighbourIndex
    {
        private readonly TimeSpan[] starts;

        /// <summary>Builds the index from note start times, in any order; duplicates are kept.</summary>
        public SnapNeighbourIndex(IEnumerable<TimeSpan> noteStartTimes)
        {
            starts = new List<TimeSpan>(noteStartTimes).ToArray();
            Array.Sort(starts);
        }

        /// <summary>The latest start strictly before <paramref name="time"/>, or null.</summary>
        public TimeSpan? Previous(TimeSpan time)
        {
            int i = LowerBound(time);
            return i > 0 ? starts[i - 1] : null;
        }

        /// <summary>The earliest start strictly after <paramref name="time"/>, or null.</summary>
        public TimeSpan? Next(TimeSpan time)
        {
            int i = UpperBound(time);
            return i < starts.Length ? starts[i] : null;
        }

        /// <summary>
        /// The closer of <see cref="Previous"/> and <see cref="Next"/>; an equal distance picks the previous one, and
        /// when only one side exists that side is returned. Null when no other start exists.
        /// </summary>
        public TimeSpan? Nearest(TimeSpan time)
        {
            TimeSpan? previous = Previous(time);
            TimeSpan? next = Next(time);
            if (previous is not { } before) return next;
            if (next is not { } after) return previous;
            return time - before <= after - time ? before : after;
        }

        // First index whose start is >= time.
        private int LowerBound(TimeSpan time)
        {
            int lo = 0, hi = starts.Length;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (starts[mid] < time) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }

        // First index whose start is > time.
        private int UpperBound(TimeSpan time)
        {
            int lo = 0, hi = starts.Length;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (starts[mid] <= time) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }
    }

    /// <summary>
    /// Maps a beat divisor to the colour Rhythm Typer draws for it. A custom palette is used as given: a divisor it does
    /// not list is white, never the default colour. The unrecognised divisor 0 is always white.
    /// </summary>
    public sealed class SnapPalette
    {
        private readonly IReadOnlyDictionary<int, Colour4> colours;

        private SnapPalette(IReadOnlyDictionary<int, Colour4> colours)
        {
            this.colours = colours;
        }

        /// <summary>The game's own colours for 1/1, 1/2, 1/3, 1/4, 1/6, 1/8, 1/12 and 1/16.</summary>
        public static SnapPalette Default { get; } = FromTable(new Dictionary<string, Colour4>
        {
            ["1"] = Colour4.FromHex("#ff4444"),
            ["2"] = Colour4.FromHex("#6666ff"),
            ["3"] = Colour4.FromHex("#cc44cc"),
            ["4"] = Colour4.FromHex("#ffff44"),
            ["6"] = Colour4.FromHex("#cc44cc"),
            ["8"] = Colour4.FromHex("#ff8844"),
            ["12"] = Colour4.FromHex("#44ffff"),
            ["16"] = Colour4.FromHex("#44ff44"),
        });

        /// <summary>
        /// Builds a palette from a skin's snap table, whose keys are divisors written as integers ("1", "2", "12").
        /// Keys that are not positive integers are ignored.
        /// </summary>
        public static SnapPalette FromTable(IReadOnlyDictionary<string, Colour4> table)
        {
            var parsed = new Dictionary<int, Colour4>();
            foreach (var entry in table)
            {
                if (int.TryParse(entry.Key, NumberStyles.None, CultureInfo.InvariantCulture, out int divisor) && divisor > 0)
                    parsed[divisor] = entry.Value;
            }
            return new SnapPalette(parsed);
        }

        /// <summary>The colour for <paramref name="divisor"/>, or white when the palette has none.</summary>
        public Colour4 ColourFor(int divisor) => colours.TryGetValue(divisor, out var colour) ? colour : Colour4.White;
    }

    /// <summary>
    /// Rhythm Typer's snap colouring: the beat divisor of a note time, from the timing grid or from the gap to a
    /// neighbouring note. Every divisor is 1, 2, 3, 4, 6, 8, 12 or 16, with 0 for
    /// a time that fits none of them.
    /// </summary>
    public static class SnapColouring
    {
        /// <summary>Largest distance from a grid line that still counts as on it; the distance must be smaller.</summary>
        public static readonly TimeSpan GlobalTolerance = TimeSpan.FromMilliseconds(5);

        /// <summary>Largest distance in beats from a ratio that still counts as matching it; the distance must be smaller.</summary>
        public const double RelativeToleranceBeats = 0.005;

        /// <summary>A gap of at least this many beats is a whole-beat (1/1) gap, however long it is.</summary>
        public const double WholeBeatRatio = 0.995;

        private static readonly int[] GlobalDivisors = { 1, 2, 3, 4, 6, 8, 12, 16 };

        // Gap in beats and the divisor it stands for, checked in this order.
        private static readonly (double Ratio, int Divisor)[] RelativeRatios =
        {
            (1.0 / 2.0, 2),
            (1.0 / 3.0, 3),
            (1.0 / 4.0, 4),
            (1.0 / 6.0, 6),
            (1.0 / 8.0, 8),
            (1.0 / 12.0, 12),
            (1.0 / 16.0, 16),
        };

        /// <summary>
        /// The timing point in force at <paramref name="time"/>: the last one starting at or before it, else the first.
        /// <paramref name="sortedPoints"/> must be ordered by time. Null when there are none.
        /// </summary>
        public static SnapTimingPoint? PointAt(IReadOnlyList<SnapTimingPoint> sortedPoints, TimeSpan time)
        {
            if (sortedPoints.Count == 0) return null;

            int lo = 0, hi = sortedPoints.Count;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (sortedPoints[mid].Time <= time) lo = mid + 1;
                else hi = mid;
            }
            return lo > 0 ? sortedPoints[lo - 1] : sortedPoints[0];
        }

        /// <summary>
        /// The coarsest divisor whose grid, anchored at the timing point, has a line within <see cref="GlobalTolerance"/>
        /// of <paramref name="time"/>. 0 when there is no usable timing point or no divisor fits.
        /// </summary>
        public static int GlobalDivisor(TimeSpan time, SnapTimingPoint? tp)
        {
            if (tp is not { } point) return 0;
            double beatLength = point.BeatLengthMs;
            if (beatLength <= 0.0) return 0;

            double offset = (time - point.Time).TotalMilliseconds;
            double tolerance = GlobalTolerance.TotalMilliseconds;
            foreach (int divisor in GlobalDivisors)
            {
                double step = beatLength / divisor;
                double nearestLine = RoundHalfUp(offset / step) * step;
                if (Math.Abs(offset - nearestLine) < tolerance) return divisor;
            }
            return 0;
        }

        /// <summary>
        /// The divisor for the gap between <paramref name="time"/> and <paramref name="referenceTime"/>. The gap is measured
        /// in beats without reducing it to one beat, so a gap of 2.5 beats is 1/1 rather than 1/2. A gap that matches no
        /// ratio, a missing reference, or an unusable timing point uses <see cref="GlobalDivisor"/> instead.
        /// </summary>
        public static int RelativeDivisor(TimeSpan time, TimeSpan? referenceTime, SnapTimingPoint? tp)
        {
            if (referenceTime is not { } reference || tp is not { } point) return GlobalDivisor(time, tp);
            double beatLength = point.BeatLengthMs;
            if (beatLength <= 0.0) return GlobalDivisor(time, tp);

            double ratio = Math.Abs((reference - time).TotalMilliseconds) / beatLength;
            if (ratio >= WholeBeatRatio) return 1;

            foreach (var (target, divisor) in RelativeRatios)
            {
                if (Math.Abs(ratio - target) < RelativeToleranceBeats) return divisor;
            }
            return GlobalDivisor(time, tp);
        }

        /// <summary>
        /// The divisor that colours a note or hold end at <paramref name="time"/> under <paramref name="mode"/>; the
        /// neighbours are always note starts, also when <paramref name="time"/> is a hold end. Null when
        /// <paramref name="points"/> is empty, in which case the caller keeps the skin's own colour. With no
        /// <paramref name="neighbours"/>, every mode reads the timing grid. Forward mode gives 1 to a time with no later note.
        /// </summary>
        public static int? Divisor(TimeSpan time, RelativeSnapMode mode, SnapNeighbourIndex? neighbours, IReadOnlyList<SnapTimingPoint> points)
        {
            SnapTimingPoint? tp = PointAt(points, time);
            if (tp is null) return null;

            if (mode == RelativeSnapMode.Global || neighbours is null) return GlobalDivisor(time, tp);

            if (mode == RelativeSnapMode.Forward)
            {
                TimeSpan? next = neighbours.Next(time);
                return next is null ? 1 : RelativeDivisor(time, next, tp);
            }

            return RelativeDivisor(time, neighbours.Nearest(time), tp);
        }

        // The game rounds with JavaScript's Math.round, which sends a tie up (-0.5 to 0, 2.5 to 3);
        // Math.Round's default sends it to even, which moves a point exactly between two grid lines.
        private static double RoundHalfUp(double value) => Math.Floor(value + 0.5);
    }
}
