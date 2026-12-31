using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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

        /// <summary><paramref name="over"/> / <paramref name="under"/>, rounded down. What it is divided by is above 0.</summary>
        public static Int128 Floor(Int128 over, Int128 under)
        {
            (Int128 whole, Int128 rest) = Int128.DivRem(over, under);
            return rest < 0 ? whole - 1 : whole;
        }

        /// <summary>
        /// Half of <paramref name="twice"/> / <paramref name="under"/>, rounded with halves up. The caller doubles before it
        /// rounds down, so that no half is lost.
        /// </summary>
        public static Int128 HalfUp(Int128 twice, Int128 under) => Floor(twice + under, 2 * under);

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
            Int128 whole = ChartNumber.Floor(length * step, steps);
            return new BeatPlace(start + whole, (int)(length * step - whole * steps), steps);
        }

        public double Beats => ((double)parts + (double)rest / of) / (double)ChartNumber.One;

        public int CompareTo(BeatPlace other)
        {
            int order = parts.CompareTo(other.parts);
            return order != 0 ? order : ((long)rest * other.of).CompareTo((long)other.rest * of);
        }

        /// <summary>
        /// The trillionths of a beat from <paramref name="start"/> to this place, below 0 where it is later, times
        /// <paramref name="factor"/>, rounded down. Two places too far apart for that are an <see cref="OverflowException"/>.
        /// </summary>
        public Int128 SinceTimes(BeatPlace start, Int128 factor)
        {
            (Int128 whole, Int128 left) = Int128.DivRem(rest * factor, of);
            (Int128 startWhole, Int128 startLeft) = Int128.DivRem(start.rest * factor, start.of);
            Int128 product = checked((parts - start.parts) * factor + whole - startWhole);
            return left * start.of < startLeft * of ? product - 1 : product;
        }
    }

    /// <summary>What a chart does on a beat, in the order in which it happens there.</summary>
    internal enum BeatChangeKind
    {
        /// <summary>Time runs again, once every warp has ended.</summary>
        WarpEnd,

        /// <summary>Another tempo.</summary>
        Tempo,

        /// <summary>A pause before the notes of its beat. The notes are played after this one and before the next.</summary>
        Delay,

        /// <summary>A pause after the notes of its beat.</summary>
        Stop,

        /// <summary>The beats from here to the end of the warp take no time.</summary>
        Warp
    }

    /// <param name="Tempo">Above 0, for a <see cref="BeatChangeKind.Tempo"/> only.</param>
    /// <param name="Length">In picoseconds, for a <see cref="BeatChangeKind.Delay"/> and a <see cref="BeatChangeKind.Stop"/> only.</param>
    internal readonly record struct BeatChange(BeatPlace Beat, BeatChangeKind Kind, ChartNumber Tempo = default, Int128 Length = default);

    /// <summary>A change that a chart keeps: when it starts and ends, the tempo from then on, and whether it lies in a warp.</summary>
    internal readonly record struct BeatStep(BeatPlace Beat, BeatChangeKind Kind, long StartTicks, long EndTicks, double Bpm, bool Warped);

    /// <summary>
    /// The times of a chart that is written in beats, from its tempos, pauses and warps. It calculates in whole numbers only,
    /// so every computer gets the same ticks: each stretch of one tempo, which a warp ends too, and each pause is rounded
    /// once, to a picosecond, and each time once, to a tick, all with halves up. Two rules keep the notes the same distances
    /// apart when only the writing changes: a chart that starts a whole number of ticks later has every note exactly that much
    /// later, and stating the tempo that already runs changes nothing. In doubles, a note half way between two ticks goes
    /// either way.
    /// </summary>
    internal sealed class BeatClock
    {
        private const long PicosecondsPerTick = 100_000;

        /// <summary>A minute. The trillionths a beat and a tempo are both counted in cancel out.</summary>
        public const long PicosecondsPerMinute = 60_000_000_000_000;

        // In quarter notes a measure of BMS has 4 beats and 192 stop units.
        private const int StopUnitsPerBeat = 48;

        // From a change on, time is at Start on beat From and runs with Tempo, or stands still in a warp. A pause only moves
        // Start, so that the way of a note from the last change of tempo is rounded once, however many pauses lie on it.
        private readonly record struct Stretch(BeatPlace From, Int128 Start, ChartNumber Tempo, bool Warped)
        {
            public Int128 PicosecondsAt(BeatPlace beat) => Warped
                ? Start
                : Start + ChartNumber.HalfUp(beat.SinceTimes(From, 2 * (Int128)PicosecondsPerMinute), Tempo.Exact);

            // Rounding down here and again to the tick gives what one division would: the parts of a picosecond that are left
            // out are less than one, and every half of a tick is a whole number of picoseconds.
            public long TicksAt(BeatPlace beat)
            {
                Int128 time = Warped ? Start : Start + ChartNumber.Floor(beat.SinceTimes(From, PicosecondsPerMinute), Tempo.Exact);
                Int128 ticks = ChartNumber.Floor(time + PicosecondsPerTick / 2, PicosecondsPerTick);
                return (long)Int128.Clamp(ticks, -ChartTime.MaxMagnitudeTicks, ChartTime.MaxMagnitudeTicks);
            }
        }

        // The stretch from each step on, and before them the one that the chart starts with.
        private readonly List<Stretch> stretches = new();
        private readonly List<BeatStep> steps = new();

        /// <param name="start">When the first measure line is, in picoseconds, apart from the changes before it.</param>
        /// <param name="changes">
        /// By beat, and on one beat by kind. At least one of them is a tempo, and the first tempo also runs before its beat. Each
        /// warp has at most one end, and that is not before its start.
        /// </param>
        public BeatClock(Int128 start, IReadOnlyList<BeatChange> changes)
        {
            Stretch now = new(BeatPlace.At(0), start, changes.First(change => change.Kind == BeatChangeKind.Tempo).Tempo, false);
            stretches.Add(now);
            bool stated = false;
            int warps = 0;
            foreach (var (beat, kind, tempo, length) in changes)
            {
                if (kind == BeatChangeKind.Tempo && stated && tempo.Exact == now.Tempo.Exact) continue;

                Stretch before = now;
                switch (kind)
                {
                    case BeatChangeKind.Tempo:
                        now = new(beat, now.PicosecondsAt(beat), tempo, now.Warped);
                        stated = true;
                        break;
                    case BeatChangeKind.Delay:
                    case BeatChangeKind.Stop:
                        now = now with { Start = now.Start + length };
                        break;
                    default:
                        warps += kind == BeatChangeKind.Warp ? 1 : -1;
                        if (now.Warped != warps > 0) now = new(beat, now.PicosecondsAt(beat), now.Tempo, warps > 0);
                        break;
                }
                stretches.Add(now);
                steps.Add(new(beat, kind, before.TicksAt(beat), now.TicksAt(beat), now.Tempo.Value, before.Warped));
            }
        }

        /// <summary>The changes in their order, without the tempos that already ran.</summary>
        public IReadOnlyList<BeatStep> Steps => steps;

        /// <summary>When the notes of <paramref name="beat"/> are played, in chart ticks.</summary>
        public long TicksAt(BeatPlace beat)
        {
            // How many of the steps come before the notes.
            int low = 0, high = steps.Count;
            while (low < high)
            {
                int middle = low + (high - low) / 2;
                int order = steps[middle].Beat.CompareTo(beat);
                if (order < 0 || (order == 0 && steps[middle].Kind <= BeatChangeKind.Delay)) low = middle + 1;
                else high = middle;
            }
            return stretches[low].TicksAt(beat);
        }

        /// <summary>The length in picoseconds of a stop that is written in 192nds of a measure of 4 beats.</summary>
        public static Int128 LengthOfStop(ChartNumber units, ChartNumber tempo) => Int128.Min(
            ChartNumber.Largest,
            ChartNumber.HalfUp(units.Exact * (2 * (Int128)PicosecondsPerMinute), tempo.Exact * StopUnitsPerBeat));
    }
}
