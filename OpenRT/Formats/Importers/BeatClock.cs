using System;
using System.Collections.Generic;
using System.Globalization;
using OpenRT.Beatmaps;

namespace OpenRT.Formats.Importers
{
    /// <summary>
    /// A number as a chart file writes it. Files write decimals, and most of them are no binary fraction, so
    /// <paramref name="Exact"/> is what times are worked out from.
    /// </summary>
    /// <param name="Exact">
    /// The number in trillionths, rounded once with halves up (towards plus infinity), and at most <see cref="Largest"/>
    /// either way.
    /// </param>
    /// <param name="Value">The nearest double, to show and to store.</param>
    internal readonly record struct ChartNumber(Int128 Exact, double Value)
    {
        /// <summary>The number 1 as <see cref="Exact"/> counts it.</summary>
        public static readonly Int128 One = 1_000_000_000_000;

        /// <summary>A trillion. No tempo, beat or time of a playable chart comes near, and no product with it overflows.</summary>
        public static readonly Int128 Largest = One * One;

        public static ChartNumber Whole(int number) => new(number * One, number);

        public static bool TryRead(string text, out ChartNumber number)
        {
            number = default;
            text = text.Trim();
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value))
                return false;

            number = new ChartNumber(ExactOf(text, double.IsNegative(value)), value);
            return true;
        }

        // Goes through the digits itself: a decimal holds 28 of them and rounds a longer number to those first, and a double
        // rounds a number just below the largest one up to it.
        private static Int128 ExactOf(ReadOnlySpan<char> text, bool negative)
        {
            long power = 12;
            int mark = text.IndexOfAny('e', 'E');
            if (mark >= 0)
            {
                ReadOnlySpan<char> written = text[(mark + 1)..];
                // An exponent beyond an int belongs to a number that is 0 or that only as many zeros bring back into range.
                if (!int.TryParse(written, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int exponent))
                    exponent = written[0] == '-' ? int.MinValue : int.MaxValue;
                power += exponent;
                text = text[..mark];
            }
            foreach (char c in text)
            {
                if (c == '.') break;
                if (char.IsAsciiDigit(c)) power++;
            }

            // From here on the power of ten of the last digit that was read, in trillionths.
            Int128 whole = 0;
            int firstLeftOut = 0;
            bool moreLeftOut = false;
            foreach (char c in text)
            {
                if (!char.IsAsciiDigit(c)) continue;
                int digit = c - '0';
                power--;
                if (power >= 0) whole = whole * 10 + digit;
                else if (power == -1) firstLeftOut = digit;
                else moreLeftOut |= digit != 0;
                if (whole > Largest) break;
            }
            for (; power > 0 && whole != 0 && whole <= Largest; power--) whole *= 10;
            if (firstLeftOut > 5 || (firstLeftOut == 5 && (moreLeftOut || !negative))) whole++;
            whole = Int128.Min(whole, Largest);
            return negative ? -whole : whole;
        }
    }

    /// <summary>
    /// A place in a chart, counted in beats from its first measure line, exact also where it is a third of something:
    /// <c>(parts + rest / of)</c> trillionths of a beat.
    /// </summary>
    internal readonly struct BeatPlace : IComparable<BeatPlace>
    {
        private readonly Int128 parts;
        private readonly int rest;
        private readonly int of;

        private BeatPlace(Int128 parts, int rest, int of)
        {
            this.parts = parts;
            this.rest = rest;
            this.of = of;
        }

        /// <summary>The place <paramref name="parts"/> trillionths of a beat after the first measure line.</summary>
        public static BeatPlace At(Int128 parts) => new(parts, 0, 1);

        /// <summary>
        /// The start of step <paramref name="step"/> when <paramref name="length"/> from <paramref name="start"/> on is
        /// divided into <paramref name="steps"/> equal steps; start and length are in trillionths of a beat.
        /// </summary>
        public static BeatPlace InMeasure(Int128 start, Int128 length, long step, int steps)
        {
            (Int128 whole, Int128 rest) = Int128.DivRem(length * step, steps);
            return new BeatPlace(start + whole, (int)rest, steps);
        }

        public double Beats => ((double)parts + (double)rest / of) / (double)ChartNumber.One;

        public int CompareTo(BeatPlace other)
        {
            int order = parts.CompareTo(other.parts);
            return order != 0 ? order : ((long)rest * other.of).CompareTo((long)other.rest * of);
        }

        /// <summary>
        /// The trillionths of a beat from <paramref name="start"/>, which is not later, to this place, times
        /// <paramref name="factor"/>, rounded down.
        /// </summary>
        public Int128 SinceTimes(BeatPlace start, Int128 factor)
        {
            (Int128 whole, Int128 left) = Int128.DivRem(rest * factor, of);
            (Int128 startWhole, Int128 startLeft) = Int128.DivRem(start.rest * factor, start.of);
            Int128 product = (parts - start.parts) * factor + whole - startWhole;
            return left * start.of < startLeft * of ? product - 1 : product;
        }
    }

    /// <summary>
    /// The times of a chart that is written in beats, from its tempos and stops. It calculates in whole numbers only, so
    /// every computer gets the same ticks: each stretch of one tempo and each stop is rounded once, to a picosecond, and each
    /// time once, to a tick, all with halves up. Two rules keep the notes the same distances apart when only the writing
    /// changes: a chart that starts a whole number of ticks later has every note exactly that much later, and stating the
    /// tempo that already runs changes nothing. In doubles, a note half way between two ticks goes either way.
    /// </summary>
    internal sealed class BeatClock
    {
        private static readonly Int128 PicosecondsPerTick = 100_000;

        // The trillionths a beat and a tempo are both counted in cancel out.
        private static readonly Int128 PicosecondsPerMinute = 60_000_000_000_000;

        // In quarter notes a measure of BMS has 4 beats and 192 stop units.
        private const int StopUnitsPerBeat = 48;

        private readonly List<(BeatPlace Beat, ChartNumber Tempo, Int128 Start)> stretches = new();
        private readonly BeatPlace[] stops;

        // What all stops before each stop take together, and at the end what all of them take.
        private readonly Int128[] stopTotals;

        /// <param name="start">When the first measure line is, in picoseconds.</param>
        /// <param name="tempos">The tempos by beat, one for each beat at most and the first one on the first measure line. All are above 0.</param>
        /// <param name="stops">The stops by beat, each with its length in picoseconds. What stands on the beat of a stop comes before it.</param>
        public BeatClock(
            Int128 start,
            IEnumerable<(BeatPlace Beat, ChartNumber Tempo)> tempos,
            IReadOnlyList<(BeatPlace Beat, Int128 Length)> stops)
        {
            foreach (var (beat, tempo) in tempos)
            {
                if (stretches.Count > 0)
                {
                    var (lastBeat, lastTempo, lastStart) = stretches[^1];
                    if (lastTempo.Exact == tempo.Exact) continue;
                    start = lastStart + HalfUp(beat.SinceTimes(lastBeat, 2 * PicosecondsPerMinute), lastTempo.Exact);
                }
                stretches.Add((beat, tempo, start));
            }

            this.stops = new BeatPlace[stops.Count];
            stopTotals = new Int128[stops.Count + 1];
            for (int i = 0; i < stops.Count; i++)
            {
                this.stops[i] = stops[i].Beat;
                stopTotals[i + 1] = stopTotals[i] + stops[i].Length;
            }
        }

        /// <summary>How many stretches of one tempo the chart has.</summary>
        public int TempoCount => stretches.Count;

        public BeatPlace BeatOfTempo(int tempo) => stretches[tempo].Beat;

        public double Bpm(int tempo) => stretches[tempo].Tempo.Value;

        /// <summary>When the notes of <paramref name="beat"/> are played, in chart ticks.</summary>
        public long TicksAt(BeatPlace beat) => TicksAt(beat, StopsBefore(beat));

        public long TicksAtStop(int stop) => TicksAt(stops[stop], stop);

        public long TicksAfterStop(int stop) => TicksAt(stops[stop], stop + 1);

        /// <summary>The length in picoseconds of a stop that is written in 192nds of a measure of 4 beats.</summary>
        public static Int128 LengthOfStop(ChartNumber units, ChartNumber tempo) => Int128.Min(
            ChartNumber.Largest,
            HalfUp(units.Exact * (2 * PicosecondsPerMinute), tempo.Exact * StopUnitsPerBeat));

        private long TicksAt(BeatPlace beat, int stopsPassed)
        {
            // The last stretch that starts by then.
            int low = 0, high = stretches.Count - 1;
            while (low < high)
            {
                int middle = low + (high - low + 1) / 2;
                if (stretches[middle].Beat.CompareTo(beat) <= 0) low = middle;
                else high = middle - 1;
            }

            // Rounding down here and again below gives what one division would: the parts of a picosecond that are left out
            // are less than one, and every half of a tick is a whole number of picoseconds.
            var (start, tempo, startTime) = stretches[low];
            Int128 time = startTime + beat.SinceTimes(start, PicosecondsPerMinute) / tempo.Exact + stopTotals[stopsPassed];

            (Int128 ticks, Int128 rest) = Int128.DivRem(time + PicosecondsPerTick / 2, PicosecondsPerTick);
            if (rest < 0) ticks--;
            return (long)Int128.Clamp(ticks, -ChartTime.MaxMagnitudeTicks, ChartTime.MaxMagnitudeTicks);
        }

        private int StopsBefore(BeatPlace beat)
        {
            int low = 0, high = stops.Length;
            while (low < high)
            {
                int middle = low + (high - low) / 2;
                if (stops[middle].CompareTo(beat) < 0) low = middle + 1;
                else high = middle;
            }
            return low;
        }

        // Half of twice / divisor, which is not negative. The caller doubles before it rounds down, so that no half is lost.
        private static Int128 HalfUp(Int128 twice, Int128 divisor) => (twice + divisor) / (2 * divisor);
    }
}
