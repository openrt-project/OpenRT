using System;
using System.Collections.Generic;
using System.Globalization;

namespace OpenRT.Formats.Importers
{
    /// <summary>
    /// The timing lines of one chart as osu!lazer's <c>LegacyBeatmapDecoder</c> reads them: the beat length and the slider
    /// velocity at any time. The timing points a chart stores are read by <see cref="ManiaChartImporter"/>.
    /// </summary>
    internal sealed class ManiaControlPoints
    {
        // The limits and the fallback of osu!'s control points.
        private const double MinBeatLength = 6;
        private const double MaxBeatLength = 60000;
        private const double DefaultBeatLength = 1000;
        private const double MinSliderVelocity = 0.1;
        private const double MaxSliderVelocity = 10;

        private readonly double offsetMs;
        private readonly Timeline<double> beatLengths = new();
        // A line whose beat length is NaN also turns slider ticks off, which keeps it beside an equal velocity.
        private readonly Timeline<(double Velocity, bool Ticks)> velocities = new();

        // The lines of one time are taken together. Null where none of the kind was among them.
        private double pendingTime;
        private Line? pendingTempo;
        private Line? pendingChange;

        private readonly record struct Line(double BeatLength, double Speed);

        public ManiaControlPoints(double offsetMs) => this.offsetMs = offsetMs;

        /// <summary>Takes the next line of <c>[TimingPoints]</c>. A line osu! cannot read is left out, as it does.</summary>
        public void Read(string line)
        {
            int comment = line.IndexOf("//", StringComparison.Ordinal);
            if (comment > 0) line = line[..comment].TrimEnd();

            string[] split = line.Split(',');
            if (split.Length < 2 || Number(split[0]) is not { } written || Number(split[1], allowNaN: true) is not { } beatLength)
                return;
            if (split.Length >= 3 && (split[2].Length == 0 || (split[2][0] != '0' && (Whole(split[2]) is not { } meter || meter < 1))))
                return;
            for (int i = 3; i < Math.Min(split.Length, 6); i++)
            {
                if (Whole(split[i]) == null) return;
            }
            bool tempo = true;
            if (split.Length >= 7)
            {
                if (split[6].Length == 0) return;
                tempo = split[6][0] == '1';
            }
            if (split.Length >= 8 && Whole(split[7]) == null) return;
            if (tempo && double.IsNaN(beatLength)) return;

            double time = written + offsetMs;
            if (time != pendingTime) Complete();
            pendingTime = time;

            var read = new Line(beatLength, beatLength < 0 ? 100.0 / -beatLength : 1.0);
            // Of the lines of one time, the first tempo line gives the tempo, and the last other line gives the speeds,
            // which the tempo line gives where there is no other.
            if (tempo) pendingTempo ??= read;
            else pendingChange = read;
        }

        /// <summary>Call after the last line, before asking for anything.</summary>
        public void Complete()
        {
            if (pendingTempo is { } tempo)
                beatLengths.Set(pendingTime, Math.Clamp(tempo.BeatLength, MinBeatLength, MaxBeatLength));
            if ((pendingChange ?? pendingTempo) is { } speeds)
                velocities.SetUnlessSame(
                    pendingTime,
                    (Math.Clamp(speeds.Speed, MinSliderVelocity, MaxSliderVelocity), !double.IsNaN(speeds.BeatLength)),
                    before: (1.0, true));
            pendingTempo = null;
            pendingChange = null;
        }

        /// <summary>The beat length in force, which before the first tempo line is that line's.</summary>
        public double BeatLengthAt(double timeMs) =>
            beatLengths.TryGetAt(timeMs, out double beatLength) || beatLengths.TryGetFirst(out beatLength)
                ? beatLength
                : DefaultBeatLength;

        public double SliderVelocityAt(double timeMs) => velocities.TryGetAt(timeMs, out var held) ? held.Velocity : 1.0;

        private static double? Number(string text, bool allowNaN = false) =>
            double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                && (double.IsNaN(value) ? allowNaN : Math.Abs(value) <= int.MaxValue)
                    ? value
                    : null;

        private static int? Whole(string text) =>
            int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : null;

        // Values that hold from their time on, taken in any order of times.
        private sealed class Timeline<T> where T : struct
        {
            private readonly SortedSet<double> times = new();
            private readonly Dictionary<double, T> values = new();

            public void Set(double time, T value)
            {
                times.Add(time);
                values[time] = value;
            }

            /// <summary>Like <see cref="Set"/>, but not where the value already holds at that time.</summary>
            public void SetUnlessSame(double time, T value, T before)
            {
                if (!EqualityComparer<T>.Default.Equals(TryGetAt(time, out T held) ? held : before, value))
                    Set(time, value);
            }

            public bool TryGetAt(double time, out T value)
            {
                value = default;
                if (times.Count == 0 || times.Min > time) return false;
                value = values[times.GetViewBetween(times.Min, time).Max];
                return true;
            }

            public bool TryGetFirst(out T value)
            {
                value = default;
                if (times.Count == 0) return false;
                value = values[times.Min];
                return true;
            }
        }
    }
}
