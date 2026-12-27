using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace OpenRT.Formats.Importers
{
    /// <summary>
    /// The sliders and spinners of a mania file, as osu!lazer turns them into notes. A slider is a hold as long as its path
    /// takes. A spinner is a hold from 100 ms, else a single note, in a column drawn from a generator seeded with the
    /// chart's difficulty values (<c>PassThroughPatternGenerator</c> and <c>SpinnerPatternGenerator</c>).
    /// </summary>
    internal static class ManiaLongObjects
    {
        private const int Circle = 1;
        private const int Slider = 2;
        private const int Spinner = 8;
        private const int Finish = 4;

        private const int MinSpinnerHoldMs = 100;
        private const int FinishColumnBelowMs = 1000;
        private const int MaxRepeats = 9000;

        // The parts of a sound up to its file name. What a line has beyond them stays in one piece, because all lines of a
        // chart are held together and one can have tens of thousands of parts.
        private const int ExtrasRead = 5;

        private const double BaseScoringDistance = 100;

        /// <summary>The difficulty values of a file that sliders and spinners depend on, with osu!'s defaults and limits.</summary>
        internal sealed class Difficulty
        {
            private float drainRate = 5;
            private float circleSize = 5;
            private float overallDifficulty = 5;
            private float? approachRate;
            private double sliderMultiplier = 1.4;

            public void Read(string key, string value)
            {
                if (key.Equals("SliderMultiplier", StringComparison.Ordinal))
                {
                    if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double multiplier) && Math.Abs(multiplier) <= int.MaxValue)
                        sliderMultiplier = multiplier;
                    return;
                }
                if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) || !(Math.Abs(number) <= int.MaxValue))
                    return;
                if (key.Equals("HPDrainRate", StringComparison.Ordinal)) drainRate = number;
                else if (key.Equals("CircleSize", StringComparison.Ordinal)) circleSize = number;
                else if (key.Equals("OverallDifficulty", StringComparison.Ordinal)) overallDifficulty = number;
                else if (key.Equals("ApproachRate", StringComparison.Ordinal)) approachRate = number;
            }

            public double SliderMultiplier => Math.Clamp(sliderMultiplier, 0.4, 3.6);

            // A file that writes no approach rate takes its overall difficulty for it.
            public int Seed =>
                (int)MathF.Round(Math.Clamp(drainRate, 0, 10) + Math.Clamp(circleSize, 1, 18)) * 20
                + (int)(Math.Clamp(overallDifficulty, 0, 10) * 41.2)
                + (int)MathF.Round(Math.Clamp(approachRate ?? overallDifficulty, 0, 10));
        }

        /// <summary>
        /// One slider or spinner. <paramref name="EndMs"/> is null where osu! cannot read the line, which then adds no note.
        /// <paramref name="SoundMs"/> is where the object ends for its sound, and <paramref name="Extras"/> the parts of its
        /// sound.
        /// </summary>
        internal readonly record struct LongObject(double? EndMs, int Column, double SoundMs, string[] Extras)
        {
            public static LongObject Unread => new(null, 0, 0, Array.Empty<string>());
        }

        /// <summary>
        /// The sliders and spinners among <paramref name="lines"/> of <c>[HitObjects]</c>, by their place. The steps of
        /// measuring the paths are taken from <paramref name="stepsLeft"/>.
        /// </summary>
        /// <exception cref="System.IO.InvalidDataException">
        /// The slider paths are larger than <see cref="ManiaSliderPath"/> measures.
        /// </exception>
        public static Dictionary<int, LongObject> Read(
            IReadOnlyList<string> lines,
            int version,
            double offsetMs,
            int keyCount,
            Difficulty difficulty,
            ManiaControlPoints points,
            ref long stepsLeft)
        {
            var objects = new Dictionary<int, LongObject>();
            var spinners = new List<(int Line, double StartMs, double EndMs, bool Finishes, string[] Extras)>();
            // Beyond 10 keys osu! plays two halves of the same width.
            int columns = keyCount > 10 ? keyCount / 2 * 2 : keyCount;

            for (int i = 0; i < lines.Count; i++)
            {
                string[] split = lines[i].Split(',');
                if (split.Length < 4 || !int.TryParse(split[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int type))
                    continue;
                if ((type & Circle) != 0 || (type & (Slider | Spinner)) == 0) continue;

                if (split.Length < 6
                    || ManiaSliderPath.Coordinate(split[0]) is not { } x
                    || ManiaSliderPath.Coordinate(split[1]) is not { } y
                    || Time(split[2]) is not { } written
                    || !int.TryParse(split[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out int hitSound))
                {
                    objects[i] = LongObject.Unread;
                    continue;
                }
                double startMs = written + offsetMs;

                if ((type & Slider) == 0)
                {
                    if (Time(split[5]) is not { } end)
                        objects[i] = LongObject.Unread;
                    else
                        spinners.Add((i, startMs, startMs + Math.Max(0, end + offsetMs - startMs), (hitSound & Finish) != 0,
                            split.Length > 6 ? split[6].Trim().Split(':', ExtrasRead + 1) : Array.Empty<string>()));
                    continue;
                }

                var head = new Vector2(Math.Clamp(x, 0, 512), Math.Clamp(y, 0, 512));
                if (version < ManiaSliderPath.FirstLazerVersion) head = new Vector2((int)head.X, (int)head.Y);
                double? duration = SliderDuration(split, head, version, difficulty, points, startMs, ref stepsLeft);
                int column = Math.Clamp((int)MathF.Floor(head.X / (512f / columns)), 0, columns - 1);
                objects[i] = duration is { } length
                    ? new LongObject(startMs + length, column, startMs + length, Array.Empty<string>())
                    : LongObject.Unread;
            }

            var random = new LegacyRandom(difficulty.Seed);
            // Columns are drawn in the order the spinners are played, lines of one time in file order.
            foreach (var (line, startMs, endMs, finishes, extras) in spinners.OrderBy(spinner => spinner.StartMs))
            {
                // osu! cuts the end to a whole millisecond before it measures the spinner.
                double wholeEnd = (int)endMs;
                bool holds = wholeEnd - startMs >= MinSpinnerHoldMs;
                int column;
                if (columns == 8 && finishes && wholeEnd - startMs < FinishColumnBelowMs)
                    column = 0;
                else
                    column = random.Next(columns == 8 ? 1 : 0, columns);
                objects[line] = new LongObject(holds ? wholeEnd : startMs, column, endMs, extras);
            }
            return objects;
        }

        private static double? Time(string text) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && Math.Abs(value) <= int.MaxValue
                ? value
                : null;

        // x,y,time,type,sound,path,repeats,length: the time the ball needs for the path, there and back as often as written.
        private static double? SliderDuration(
            string[] split,
            Vector2 head,
            int version,
            Difficulty difficulty,
            ManiaControlPoints points,
            double startMs,
            ref long stepsLeft)
        {
            if (split.Length < 7
                || !int.TryParse(split[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out int slides)
                || slides > MaxRepeats)
                return null;

            double? written = null;
            if (split.Length > 7)
            {
                if (!double.TryParse(split[7], NumberStyles.Float, CultureInfo.InvariantCulture, out double length)
                    || !(Math.Abs(length) <= ManiaSliderPath.MaxCoordinate))
                    return null;
                if (length > 0) written = length;
            }

            if (ManiaSliderPath.Length(split[5], head, written, version, ref stepsLeft) is not { } distance) return null;

            // A path of no length is run once, however often the file says.
            int spans = Math.Abs(distance) <= 1e-7 ? 1 : Math.Max(0, slides - 1) + 1;
            double velocity = BaseScoringDistance * difficulty.SliderMultiplier * points.SliderVelocityAt(startMs)
                / points.BeatLengthAt(startMs);
            return spans * distance / velocity;
        }

        /// <summary>
        /// The generator osu!lazer's <c>LegacyRandom</c> takes from osu!stable, an xorshift described at
        /// http://heliosphan.org/fastrandom.html.
        /// </summary>
        private sealed class LegacyRandom
        {
            private uint x;
            private uint y = 842502087;
            private uint z = 3579807591;
            private uint w = 273326509;

            public LegacyRandom(int seed) => x = (uint)seed;

            /// <summary>A value in [<paramref name="lower"/>, <paramref name="upper"/>).</summary>
            public int Next(int lower, int upper) => (int)(lower + NextDouble() * (upper - lower));

            private double NextDouble()
            {
                uint t = x ^ (x << 11);
                x = y;
                y = z;
                z = w;
                w = w ^ (w >> 19) ^ t ^ (t >> 8);
                return 1.0 / (int.MaxValue + 1.0) * (int)(0x7FFFFFFF & w);
            }
        }
    }
}
