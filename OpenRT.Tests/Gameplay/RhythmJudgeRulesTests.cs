using System;
using System.Linq;
using NUnit.Framework;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// Works the written-out tables of <see cref="RhythmJudgeRules"/> out again from their definitions in
    /// <c>docs/formats/ortr.md</c>, and follows the steps written there as a second reader would.
    /// </summary>
    [TestFixture]
    public class RhythmJudgeRulesTests
    {
        // R7 at normal speed, in ticks: Marvelous, Perfect, Great, Good, Bad.
        private static readonly long[] PressR7 = { 155_000, 375_000, 705_000, 1_005_000, 1_245_000 };
        private static readonly long[] ReleaseR7 = { 292_500, 742_500, 1_237_500, 1_687_500, 2_047_500 };

        private static readonly int[] Levels = Enumerable.Range(RhythmJudgeRules.MinLevel, RhythmJudgeRules.MaxLevel).ToArray();
        private static readonly int[] Rates = { 500, 750, 1000, 1337, 1500, 2000 };

        // Taylor series of the error function. Its arguments here stay below 2.1, where it is exact to about 1e-14.
        private static double Erf(double x)
        {
            double term = x, sum = x;
            for (int n = 1; n < 80; n++)
            {
                term *= -x * x / n;
                sum += term / (2 * n + 1);
            }
            return 2.0 / Math.Sqrt(Math.PI) * sum;
        }

        private static long CurveEntry(int i)
        {
            double edge = Erf((66.0 - 124.5) / 32.0);
            double value = (Erf((66.0 - i / 2.0) / 32.0) - edge) / (Erf(66.0 / 32.0) - edge);
            return (long)Math.Round(value * 10_000_000.0, MidpointRounding.AwayFromZero);
        }

        // Steps 1 to 3 of "What one hit is worth".
        private static long PointsByThePage(long errorTicks, int level, int ratePermille, bool release)
        {
            long factor = (long)Math.Round(Math.Pow(2.0, (level - 7) / 6.0) * 1e9);
            Int128 top = (Int128)Math.Abs(errorTicks) * factor * 1000 * (release ? 166 : 1);
            Int128 bottom = (Int128)ratePermille * 1_000_000_000 * (release ? 273 : 1);
            long u = (long)((top + bottom - 1) / bottom);
            if (u >= 1_245_000) return 0;

            int i = (int)(u / 5000);
            long p = u - 5000 * i;
            long high = CurveEntry(i), low = CurveEntry(i + 1);
            return high - ((high - low) * p + 4999) / 5000;
        }

        private static long[] WindowsByThePage(long[] atR7, long cap, int level)
        {
            double factor = Math.Pow(2.0, -(level - 7) / 6.0);
            var windows = atR7.Select(ticks => (long)Math.Floor(ticks * factor)).ToArray();
            if (level >= 7) windows[4] = atR7[4];
            else windows = windows.Select(ticks => Math.Min(ticks, cap)).ToArray();
            return windows;
        }

        private static long[] Tiers(TickJudgeWindows w) => new[] { w.Marvelous, w.Perfect, w.Great, w.Good, w.Bad };

        [Test]
        public void TheCurveTableIsTheFormulaEveryHalfMillisecond()
        {
            // At R7 and normal speed a press reads the curve at its own distance.
            for (int i = 0; i < 250; i++)
                Assert.That(RhythmJudgeRules.PressPoints(i * 5000L, 7, 1000), Is.EqualTo(CurveEntry(i)), $"entry {i}");
        }

        [TestCase(1, 9_997_309L)]
        [TestCase(5, 9_982_460L)]
        [TestCase(10, 9_950_713L)]
        [TestCase(15, 9_895_980L)]
        [TestCase(20, 9_806_098L)]
        [TestCase(30, 9_456_015L)]
        [TestCase(40, 8_756_756L)]
        [TestCase(50, 7_604_292L)]
        [TestCase(60, 6_036_987L)]
        [TestCase(80, 2_649_442L)]
        [TestCase(100, 620_183L)]
        [TestCase(125, 0L)]
        public void APressAtR7IsWorthWhatTheCurveSays(int milliseconds, long points)
        {
            Assert.That(RhythmJudgeRules.PressPoints(milliseconds * 10_000L, 7, 1000), Is.EqualTo(points));
            Assert.That(RhythmJudgeRules.PressPoints(-milliseconds * 10_000L, 7, 1000), Is.EqualTo(points));
        }

        [Test]
        public void EveryLevelAndSpeedFollowsTheStepsOfTheFormatPage()
        {
            var random = new Random(60);
            foreach (int level in Levels)
            {
                foreach (int rate in Rates)
                {
                    for (int i = 0; i < 200; i++)
                    {
                        long error = random.NextInt64(-6_000_000, 6_000_000);
                        Assert.That(RhythmJudgeRules.PressPoints(error, level, rate), Is.EqualTo(PointsByThePage(error, level, rate, false)),
                            $"press {error} at R{level}, speed {rate}");
                        Assert.That(RhythmJudgeRules.ReleasePoints(error, level, rate), Is.EqualTo(PointsByThePage(error, level, rate, true)),
                            $"release {error} at R{level}, speed {rate}");
                    }
                }
            }
        }

        [Test]
        public void TheWindowTablesAreR7ScaledHeldAndCapped()
        {
            foreach (int level in Levels)
            {
                long[] press = WindowsByThePage(PressR7, 1_800_000, level);
                long[] release = WindowsByThePage(ReleaseR7, 2_700_000, level);
                foreach (int rate in Rates)
                {
                    TickJudgeWindows pressed = RhythmJudgeRules.PressWindows(level, rate);
                    TickJudgeWindows released = RhythmJudgeRules.ReleaseWindows(level, rate);
                    Assert.That(Tiers(pressed), Is.EqualTo(press.Select(t => t * rate / 1000)), $"press R{level}, speed {rate}");
                    Assert.That(Tiers(released), Is.EqualTo(release.Select(t => t * rate / 1000)), $"release R{level}, speed {rate}");
                    Assert.That(pressed.Miss, Is.EqualTo(pressed.Bad));
                    Assert.That(released.Miss, Is.EqualTo(released.Bad));
                    pressed.Validate();
                    released.Validate();
                }
            }
        }

        [Test]
        public void R7HasTheAgreedWindowsInMilliseconds()
        {
            Assert.That(Tiers(RhythmJudgeRules.PressWindows(RhythmJudgeRules.DefaultLevel, 1000)).Select(t => t / 10_000.0),
                Is.EqualTo(new[] { 15.5, 37.5, 70.5, 100.5, 124.5 }));
            Assert.That(Tiers(RhythmJudgeRules.ReleaseWindows(RhythmJudgeRules.DefaultLevel, 1000)).Select(t => t / 10_000.0),
                Is.EqualTo(new[] { 29.25, 74.25, 123.75, 168.75, 204.75 }));
        }

        [Test]
        public void OnlyNoErrorAtAllIsWorthEverything()
        {
            foreach (int level in Levels)
            {
                foreach (int rate in Rates.Append(1_000_000))
                {
                    Assert.That(RhythmJudgeRules.PressPoints(0, level, rate), Is.EqualTo(RhythmJudgeRules.FullPoints));
                    Assert.That(RhythmJudgeRules.ReleasePoints(0, level, rate), Is.EqualTo(RhythmJudgeRules.FullPoints));
                    Assert.That(RhythmJudgeRules.PressPoints(1, level, rate), Is.LessThan(RhythmJudgeRules.FullPoints), $"R{level}, speed {rate}");
                    Assert.That(RhythmJudgeRules.ReleasePoints(-1, level, rate), Is.LessThan(RhythmJudgeRules.FullPoints), $"R{level}, speed {rate}");
                }
            }
        }

        [Test]
        public void PointsFallWithDistanceAndWithAStricterLevel()
        {
            long previousLevel = RhythmJudgeRules.FullPoints;
            foreach (int level in Levels)
            {
                long at40Ms = RhythmJudgeRules.PressPoints(400_000, level, 1000);
                Assert.That(at40Ms, Is.LessThanOrEqualTo(previousLevel), $"R{level}");
                previousLevel = at40Ms;

                long previous = RhythmJudgeRules.FullPoints;
                for (long error = 0; error <= 3_000_000; error += 311)
                {
                    long points = RhythmJudgeRules.PressPoints(error, level, 1000);
                    Assert.That(points, Is.InRange(0L, previous), $"R{level} at {error} ticks");
                    previous = points;
                }
            }
        }

        [Test]
        public void TheReleaseCurveEndsAtTheReleaseWindowOfR7()
        {
            Assert.That(RhythmJudgeRules.ReleasePoints(2_047_500, 7, 1000), Is.Zero);
            Assert.That(RhythmJudgeRules.ReleasePoints(2_040_000, 7, 1000), Is.GreaterThan(0));
            Assert.That(RhythmJudgeRules.PressPoints(long.MinValue, 13, 1), Is.Zero);
        }

        [Test]
        public void AReleaseAfterABreakIsWorthNoMoreThanAPressAtTheGoodEdge()
        {
            long before = long.MaxValue;
            foreach (int level in Levels)
            {
                long edge = RhythmJudgeRules.PressPoints(RhythmJudgeRules.PressWindows(level, 1000).Good, level, 1000);
                Assert.That(edge, Is.LessThanOrEqualTo(before), $"R{level} is worth more after a break than R{level - 1}");
                before = edge;
                foreach (int rate in Rates)
                {
                    Assert.That(RhythmJudgeRules.ReleasePointsAfterBreak(0, level, rate), Is.EqualTo(edge), $"R{level}, speed {rate}");
                    long far = RhythmJudgeRules.ReleaseWindows(level, rate).Bad - 1;
                    Assert.That(RhythmJudgeRules.ReleasePointsAfterBreak(far, level, rate),
                        Is.EqualTo(Math.Min(edge, RhythmJudgeRules.ReleasePoints(far, level, rate))));
                }
            }

            // 100.5 ms at R7.
            Assert.That(RhythmJudgeRules.ReleasePointsAfterBreak(0, 7, 1000), Is.EqualTo(591_958L));
        }

        [TestCase(HitResult.Marvelous, HitResult.Bad)]
        [TestCase(HitResult.Perfect, HitResult.Bad)]
        [TestCase(HitResult.Great, HitResult.Bad)]
        [TestCase(HitResult.Good, HitResult.Bad)]
        [TestCase(HitResult.Bad, HitResult.Bad)]
        [TestCase(HitResult.Miss, HitResult.Miss)]
        [TestCase(HitResult.None, HitResult.None)]
        public void AReleaseAfterABreakIsBadAtBest(HitResult release, HitResult expected) =>
            Assert.That(RhythmJudgeRules.JudgmentAfterBreak(release), Is.EqualTo(expected));

        [Test]
        public void LevelsAreNamedR1ToR13AndNothingElseIsALevel()
        {
            Assert.That(Levels.Select(RhythmJudgeRules.LabelOf), Is.EqualTo(Levels.Select(l => "R" + l)));
            foreach (int level in new[] { int.MinValue, 0, 14, int.MaxValue })
            {
                Assert.That(RhythmJudgeRules.IsValidLevel(level), Is.False);
                Assert.That(() => RhythmJudgeRules.LabelOf(level), Throws.TypeOf<ArgumentOutOfRangeException>());
                Assert.That(() => RhythmJudgeRules.PressWindows(level, 1000), Throws.TypeOf<ArgumentOutOfRangeException>());
                Assert.That(() => RhythmJudgeRules.PressPoints(0, level, 1000), Throws.TypeOf<ArgumentOutOfRangeException>());
            }
            Assert.That(() => RhythmJudgeRules.ReleaseWindows(7, 0), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(() => RhythmJudgeRules.ReleasePoints(0, 7, -1), Throws.TypeOf<ArgumentOutOfRangeException>());
        }
    }
}
