using System.Numerics;
using OpenRT.Beatmaps;
using OpenRT.Formats.Importers;

namespace OpenRT.Tests.Formats
{
    [TestFixture]
    public class BeatClockTests
    {
        private static readonly Int128 One = ChartNumber.One;
        private static readonly Int128 Largest = ChartNumber.Largest;

        [TestCase("0.1", "100000000000")]
        [TestCase(" -12.5\t", "-12500000000000")]
        [TestCase("1.5e3", "1500000000000000")]
        [TestCase("128.000", "128000000000000")]
        [TestCase("4097.123456789012", "4097123456789012")]
        [TestCase("0.12345678901249999", "123456789012")]
        [TestCase("0.0000000000005", "1")]
        [TestCase("-0.0000000000005", "0")]
        [TestCase("-0.0000000000006", "-1")]
        [TestCase("1e-30", "0")]
        [TestCase("0e9", "0")]
        [TestCase("999999999999.999", "999999999999999000000000")]
        [TestCase("999999999999.99995", "999999999999999950000000")]
        [TestCase("-999999999999.99995", "-999999999999999950000000")]
        [TestCase("0.00000004999949999999999999999999999", "49999")]
        [TestCase("0.00000000000050000000000000000000000000000", "1")]
        [TestCase("-0.0000000000005000000000000000000000000000", "0")]
        [TestCase("-0.0000000000005000000000000000000000000001", "-1")]
        [TestCase("123456789012345678901234567890e-20", "1234567890123456789012")]
        [TestCase("0.00000000000000000000000000000000000000000012E+42", "120000000000")]
        [TestCase(".5", "500000000000")]
        [TestCase("+5.", "5000000000000")]
        [TestCase("0e2147483648", "0")]
        [TestCase("1e-2147483649", "0")]
        [TestCase("1e12", "1000000000000000000000000")]
        [TestCase("1000000000000.0000000000001", "1000000000000000000000000")]
        [TestCase("1e300", "1000000000000000000000000")]
        [TestCase("-1e300", "-1000000000000000000000000")]
        public void ANumberIsTakenAsTheDecimalItIs(string text, string trillionths)
        {
            Assert.That(ChartNumber.TryRead(text, out ChartNumber number), Is.True);
            Assert.That(number.Exact, Is.EqualTo(Int128.Parse(trillionths)));
            Assert.That(number.Value, Is.EqualTo(double.Parse(text, System.Globalization.CultureInfo.InvariantCulture)));
        }

        [TestCase("")]
        [TestCase("1,5")]
        [TestCase("NaN")]
        [TestCase("Infinity")]
        [TestCase("1e400")]
        public void WhatIsNoFiniteNumberIsNotRead(string text) => Assert.That(ChartNumber.TryRead(text, out _), Is.False);

        // The rules of docs/formats/README.md in fractions of whole numbers without a limit.
        private sealed record Fraction(BigInteger Over, BigInteger Under)
        {
            public static Fraction operator +(Fraction a, Fraction b) => new(a.Over * b.Under + b.Over * a.Under, a.Under * b.Under);
            public static Fraction operator -(Fraction a, Fraction b) => a + b * new Fraction(-1, 1);
            public static Fraction operator *(Fraction a, Fraction b) => new(a.Over * b.Over, a.Under * b.Under);

            public BigInteger HalfUp()
            {
                BigInteger under = 2 * Under, whole = BigInteger.DivRem(2 * Over + Under, under, out BigInteger rest);
                return rest.Sign < 0 ? whole - 1 : whole;
            }

            public int CompareTo(Fraction other) => (Over * other.Under).CompareTo(other.Over * Under);
        }

        private sealed record Place(BeatPlace Beat, Fraction Beats)
        {
            public static Place Of(Int128 start, Int128 length, int step, int steps) => new(
                BeatPlace.InMeasure(start, length, step, steps),
                new Fraction((BigInteger)start * steps + (BigInteger)length * step, steps));
        }

        private static long ExpectedTicks(
            Int128 start, List<(Place At, ChartNumber Tempo)> tempos, List<(Place At, Int128 Length)> stops, Place note)
        {
            static Fraction Way(Fraction from, Fraction to, ChartNumber tempo) =>
                (to - from) * new Fraction(60_000_000_000_000, (BigInteger)tempo.Exact);

            var time = new Fraction((BigInteger)start, 1);
            var (at, running) = tempos[0];
            foreach (var (next, tempo) in tempos.Skip(1))
            {
                if (next.Beats.CompareTo(note.Beats) > 0) break;
                if (tempo.Exact == running.Exact) continue;
                time += new Fraction(Way(at.Beats, next.Beats, running).HalfUp(), 1);
                (at, running) = (next, tempo);
            }
            foreach (var (stop, length) in stops)
                if (stop.Beats.CompareTo(note.Beats) < 0) time += new Fraction((BigInteger)length, 1);

            BigInteger ticks = ((time + Way(at.Beats, note.Beats, running)) * new Fraction(1, 100_000)).HalfUp();
            return (long)BigInteger.Clamp(ticks, -ChartTime.MaxMagnitudeTicks, ChartTime.MaxMagnitudeTicks);
        }

        [Test]
        public void EveryTimeIsTheOneTheRulesGive()
        {
            var random = new Random(269);
            Int128[] tempoPool = { 120 * One, 128 * One, 100 * One, 133_333 * One / 1000, 200 * One / 3, 999_999 * One, 1, Largest };
            int[] grids = { 1, 3, 32, 48, 192, 1000, 1024, 30_000_000 };
            long inRange = 0;

            for (int chart = 0; chart < 3_000; chart++)
            {
                bool extreme = random.Next(5) == 0;
                Place SomePlace()
                {
                    int steps = grids[random.Next(grids.Length)];
                    Int128 length = extreme ? 4096 * One : random.Next(4) == 0 ? (Int128)random.NextInt64(1, 8_000_000_000_000) : 4 * One;
                    return Place.Of(random.Next(extreme ? 100_000_000 : 40) * One, length, random.Next(steps), steps);
                }
                ChartNumber SomeTempo() => new(random.Next(4) == 0 ? random.NextInt64(1_000_000_000_000, 400_000_000_000_000) : tempoPool[random.Next(extreme ? 8 : 5)], 0.0);

                var places = Enumerable.Range(0, random.Next(6)).Select(_ => SomePlace()).ToList();
                places.Sort((a, b) => a.Beats.CompareTo(b.Beats));
                var tempos = new List<(Place At, ChartNumber Tempo)> { (Place.Of(0, 0, 0, 1), SomeTempo()) };
                foreach (Place place in places)
                    if (place.Beats.CompareTo(tempos[^1].At.Beats) > 0) tempos.Add((place, SomeTempo()));
                // Some on the beat of a tempo, and some on the beat of another stop.
                var stops = Enumerable.Range(0, random.Next(5))
                    .Select(_ => (At: random.Next(2) == 0 ? tempos[random.Next(tempos.Count)].At : SomePlace(), Length: (Int128)random.NextInt64(1, 3_000_000_000_000)))
                    .OrderBy(stop => stop.At.Beat)
                    .ToList();
                Int128 start = extreme ? random.Next(3) switch { 0 => -Largest, 1 => Largest, _ => 0 } : random.NextInt64(-5_000_000_000_000, 5_000_000_000_000);
                long shift = random.Next(-90_000_000, 90_000_000);

                BeatClock Clock(Int128 from, List<(Place At, ChartNumber Tempo)> its) => new(
                    from, its.Select(tempo => (tempo.At.Beat, tempo.Tempo)), stops.Select(stop => (stop.At.Beat, stop.Length)).ToList());
                BeatClock clock = Clock(start, tempos), moved = Clock(start + (Int128)shift * 100_000, tempos);
                // The tempo that runs is stated once more in the middle of every stretch.
                var again = tempos.SelectMany((tempo, i) => i + 1 == tempos.Count || random.Next(2) == 0
                    ? new[] { tempo }
                    : new[] { tempo, (Between(tempo.At, tempos[i + 1].At), tempo.Tempo) }).ToList();
                BeatClock restated = Clock(start, again);

                foreach (Place note in places.Concat(stops.Select(stop => stop.At)).Append(SomePlace()).Append(SomePlace()))
                {
                    long ticks = clock.TicksAt(note.Beat);
                    Assert.That(ticks, Is.EqualTo(ExpectedTicks(start, tempos, stops, note)), $"chart {chart}, beat {note.Beat.Beats}");
                    Assert.That(restated.TicksAt(note.Beat), Is.EqualTo(ticks), $"chart {chart}, beat {note.Beat.Beats}, with a tempo stated again");
                    if (extreme) continue;
                    Assert.That(moved.TicksAt(note.Beat) - ticks, Is.EqualTo(shift), $"chart {chart}, beat {note.Beat.Beats}, moved");
                    inRange++;
                }
            }
            Assert.That(inRange, Is.GreaterThan(5_000));
        }

        private static Place Between(Place from, Place to)
        {
            // Rounded up to a trillionth of a beat, so it is not before the first of the two.
            Fraction half = (from.Beats + to.Beats) * new Fraction(1, 2);
            var parts = (Int128)BigInteger.Divide(half.Over + half.Under - 1, half.Under);
            return Place.Of(parts, 0, 0, 1);
        }

        [Test]
        public void TheLongestChartWithTheSlowestTempoEndsAtTheLastTime()
        {
            var clock = new BeatClock(
                Largest,
                new[] { (BeatPlace.At(0), new ChartNumber(1, 0.0)), (BeatPlace.At(Largest), new ChartNumber(2, 0.0)) },
                new[] { (BeatPlace.At(0), Largest), (BeatPlace.At(1), BeatClock.LengthOfStop(new ChartNumber(Largest, 0.0), new ChartNumber(1, 0.0))) });

            Assert.That(clock.TicksAt(BeatPlace.At(0)), Is.EqualTo(ChartTime.MaxMagnitudeTicks));
            Assert.That(clock.TicksAt(BeatPlace.At(Largest)), Is.EqualTo(ChartTime.MaxMagnitudeTicks));
            Assert.That(clock.TicksAfterStop(1), Is.EqualTo(ChartTime.MaxMagnitudeTicks));
        }

        // 48 units are a quarter of a measure, which is one beat.
        [TestCase(48, 120, 500_000_000_000)]
        [TestCase(1, 128, 9_765_625_000)]
        [TestCase(7, 133, 65_789_473_684)]
        public void AStopLastsAsLongAsItsUnitsAtTheTempoOfItsBeat(int units, int tempo, long picoseconds)
        {
            Assert.That(BeatClock.LengthOfStop(ChartNumber.Whole(units), ChartNumber.Whole(tempo)), Is.EqualTo((Int128)picoseconds));
        }
    }
}
