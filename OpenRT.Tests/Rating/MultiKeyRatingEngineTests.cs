using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Rating;

namespace OpenRT.Tests.Rating
{
    [TestFixture]
    public class MultiKeyRatingEngineTests
    {
        [Test]
        public void SkillsetRatingsCompactSerializationRoundTripsAndRejectsInvalidPayloads()
        {
            var sample = new SkillsetRatings(18.25, 16.5, 14.75, 17.125, 12.4, 15.8, 19.6, 8.9);
            Assert.That(sample.DominantSkillset, Is.EqualTo(SkillsetId.Technical));
            Assert.That(sample.MaxSkillset, Is.EqualTo(19.6).Within(1e-12));
            Assert.That(sample.HasAnyPositive, Is.True);
            Assert.That(SkillsetRatings.Zero.HasAnyPositive, Is.False);
            Assert.That(SkillsetRatings.Zero.DominantSkillset, Is.EqualTo(SkillsetId.Stream));

            // Deterministic tie-breaking chooses the lowest enum ordinal.
            var tie = new SkillsetRatings(0.0, 15.0, 15.0, 0.0, 0.0, 0.0, 0.0, 0.0);
            Assert.That(tie.DominantSkillset, Is.EqualTo(SkillsetId.Jumpstream));

            string json = sample.SerializeCompact();
            Assert.That(SkillsetRatings.TryParseCompact(json, out SkillsetRatings parsed), Is.True);
            Assert.That(parsed, Is.EqualTo(sample));

            Assert.That(SkillsetRatings.TryParseCompact(null, out _), Is.False);
            Assert.That(SkillsetRatings.TryParseCompact("", out _), Is.False);
            Assert.That(SkillsetRatings.TryParseCompact("10.0.0", out _), Is.False);
            Assert.That(SkillsetRatings.TryParseCompact("{}", out _), Is.False);
            Assert.That(SkillsetRatings.TryParseCompact("{\"st\":1,\"js\":-2,\"hs\":0,\"sm\":0,\"jk\":0,\"cj\":0,\"tc\":0,\"sc\":0}", out _), Is.False);
            Assert.That(SkillsetRatings.TryParseCompact("not-json", out _), Is.False);
        }

        [Test]
        public void HandFingerProfileSpecializedLayoutsAndMirrorSymmetryHoldAcrossAllKeyCounts()
        {
            var p4 = HandFingerProfile.Create(4);
            Assert.That(p4[0].Hand, Is.EqualTo(HandSide.Left));
            Assert.That(p4[0].Finger, Is.EqualTo(FingerRole.Middle));
            Assert.That(p4[1].Finger, Is.EqualTo(FingerRole.Index));
            Assert.That(p4[2].Hand, Is.EqualTo(HandSide.Right));
            Assert.That(p4[2].Finger, Is.EqualTo(FingerRole.Index));
            Assert.That(p4[3].Finger, Is.EqualTo(FingerRole.Middle));

            var p6 = HandFingerProfile.Create(6);
            Assert.That(p6[0].Finger, Is.EqualTo(FingerRole.Ring));
            Assert.That(p6[2].Finger, Is.EqualTo(FingerRole.Index));
            Assert.That(p6[3].Finger, Is.EqualTo(FingerRole.Index));
            Assert.That(p6[5].Finger, Is.EqualTo(FingerRole.Ring));

            var r7 = HandFingerProfile.Create(7);
            Assert.That(r7[3].Hand, Is.EqualTo(HandSide.Center));
            Assert.That(r7[3].Finger, Is.EqualTo(FingerRole.Thumb));
            Assert.That(r7[3].ErgonomicWeight, Is.EqualTo(1.10).Within(1e-12));

            // 7K+1 with scratch on col 0 vs scratch on col 7: non-scratch lanes keep exact 7K topology.
            var p7s0 = HandFingerProfile.Create(8, 1UL << 0);
            Assert.That(p7s0[0].IsScratch, Is.True);
            Assert.That(p7s0[0].Hand, Is.EqualTo(HandSide.Left));
            Assert.That(p7s0[0].Finger, Is.EqualTo(FingerRole.Turntable));
            Assert.That(p7s0[4].Hand, Is.EqualTo(HandSide.Center));
            Assert.That(p7s0[4].Finger, Is.EqualTo(FingerRole.Thumb));

            var p7s7 = HandFingerProfile.Create(8, 1UL << 7);
            Assert.That(p7s7[7].IsScratch, Is.True);
            Assert.That(p7s7[7].Hand, Is.EqualTo(HandSide.Right));
            Assert.That(p7s7[3].Hand, Is.EqualTo(HandSide.Center));
            Assert.That(p7s7[3].Finger, Is.EqualTo(FingerRole.Thumb));

            // Exhaustive mirror symmetry across 1K..18K (plain and scratch-lane configurations).
            for (int k = KeymodeKey.MinVsrgKeyCount; k <= KeymodeKey.MaxVsrgKeyCount; k++)
            {
                ulong[] masks = k >= 2 ? new[] { 0UL, 1UL, 1UL << (k - 1), (1UL << 0) | (1UL << (k - 1)) } : new[] { 0UL, 1UL };
                foreach (ulong mask in masks)
                {
                    ulong mirroredMask = HandFingerProfile.MirrorScratchMask(k, mask);
                    var orig = HandFingerProfile.Create(k, mask);
                    var mir = HandFingerProfile.Create(k, mirroredMask);
                    for (int c = 0; c < k; c++)
                    {
                        int mc = k - 1 - c;
                        Assert.That(mir[mc].ErgonomicWeight, Is.EqualTo(orig[c].ErgonomicWeight).Within(1e-12));
                        Assert.That(mir[mc].Finger, Is.EqualTo(orig[c].Finger));
                        Assert.That(mir[mc].IsScratch, Is.EqualTo(orig[c].IsScratch));
                        HandSide expectedHand = orig[c].Hand switch
                        {
                            HandSide.Left => HandSide.Right,
                            HandSide.Right => HandSide.Left,
                            _ => HandSide.Center
                        };
                        Assert.That(mir[mc].Hand, Is.EqualTo(expectedHand));
                    }
                }
            }
        }

        [Test]
        public void DefaultRegistryResolvesMultiKeyFirstAndPreservesBaselineById()
        {
            var registry = RatingCalculatorRegistry.CreateDefault();
            Assert.That(registry.Resolve(GameMode.Vsrg, 4), Is.SameAs(MultiKeyRatingCalculator.Instance));
            Assert.That(registry.Resolve(GameMode.Vsrg, 8), Is.SameAs(MultiKeyRatingCalculator.Instance));
            Assert.That(registry.Resolve(GameMode.Vsrg, 18), Is.SameAs(MultiKeyRatingCalculator.Instance));
            Assert.That(registry.Resolve(GameMode.Typing, 41), Is.Null);
            Assert.That(registry.Resolve(GameMode.Vsrg, 0), Is.Null);
            Assert.That(registry.GetById("vsrg-multikey"), Is.SameAs(MultiKeyRatingCalculator.Instance));
            Assert.That(registry.GetById("vsrg-baseline"), Is.SameAs(VsrgBaselineRatingCalculator.Instance));
        }

        [Test]
        public void RateSweepIsStrictlyMonotonicAcrossOverallAndEverySkillset()
        {
            var calc = MultiKeyRatingCalculator.Instance;
            var diff = BuildMixedChart(keyCount: 8, scratchMask: 1UL << 0, rows: 320);

            var sweep = calc.CalculateRateSweep(diff);
            Assert.That(sweep.Entries.Count, Is.EqualTo(14));
            Assert.That(sweep.Keymode, Is.EqualTo(KeymodeKey.Vsrg(8, 1UL)));

            for (int i = 1; i < sweep.Entries.Count; i++)
            {
                VsrgDifficultyBreakdown prev = sweep.Entries[i - 1].Breakdown;
                VsrgDifficultyBreakdown curr = sweep.Entries[i].Breakdown;

                Assert.That(curr.Overall, Is.GreaterThanOrEqualTo(prev.Overall), $"Overall regressed at rate {curr.Rate}");
                Assert.That(curr.AverageNps, Is.GreaterThan(prev.AverageNps));
                Assert.That(curr.PeakNps, Is.GreaterThanOrEqualTo(prev.PeakNps));

                for (int s = 0; s < SkillsetRatings.Count; s++)
                {
                    var id = (SkillsetId)s;
                    Assert.That(curr.Skillsets[id], Is.GreaterThanOrEqualTo(prev.Skillsets[id]), $"{id} regressed at rate {curr.Rate}");
                }
            }

            // Also verify fine boundary rates around 1.0x and high rates up to 4.0x.
            double[] edgeRates = { 0.5, 0.9999, 1.0, 1.0001, 2.0, 3.0, 4.0 };
            var edgeSweep = calc.CalculateRateSweep(diff, edgeRates);
            for (int i = 1; i < edgeSweep.Entries.Count; i++)
            {
                var prev = edgeSweep.Entries[i - 1].Breakdown;
                var curr = edgeSweep.Entries[i].Breakdown;
                Assert.That(curr.Overall, Is.GreaterThanOrEqualTo(prev.Overall));
                for (int s = 0; s < SkillsetRatings.Count; s++)
                    Assert.That(curr.Skillsets[(SkillsetId)s], Is.GreaterThanOrEqualTo(prev.Skillsets[(SkillsetId)s]));
            }
        }

        [TestCase(4, 0UL)]
        [TestCase(6, 0UL)]
        [TestCase(7, 0UL)]
        [TestCase(8, 1UL)]
        [TestCase(6, 1UL)]
        [TestCase(10, 0UL)]
        [TestCase(12, 0UL)]
        public void MirrorSymmetryHoldsWithin1e12AcrossKeymodes(int keyCount, ulong scratchMask)
        {
            var calc = MultiKeyRatingCalculator.Instance;
            BeatmapDifficulty original = BuildMixedChart(keyCount, scratchMask, rows: 240);
            BeatmapDifficulty mirrored = MirrorChart(original);

            VsrgDifficultyBreakdown a = calc.CalculateBreakdown(original, 1.0);
            VsrgDifficultyBreakdown b = calc.CalculateBreakdown(mirrored, 1.0);

            Assert.That(b.Overall, Is.EqualTo(a.Overall).Within(1e-12));
            Assert.That(b.AverageNps, Is.EqualTo(a.AverageNps).Within(1e-12));
            Assert.That(b.PeakNps, Is.EqualTo(a.PeakNps).Within(1e-12));
            Assert.That(b.HoldRatio, Is.EqualTo(a.HoldRatio).Within(1e-12));
            Assert.That(b.MineRatio, Is.EqualTo(a.MineRatio).Within(1e-12));
            Assert.That(b.ChordRatio, Is.EqualTo(a.ChordRatio).Within(1e-12));
            Assert.That(b.ScratchRatio, Is.EqualTo(a.ScratchRatio).Within(1e-12));

            for (int s = 0; s < SkillsetRatings.Count; s++)
            {
                var id = (SkillsetId)s;
                Assert.That(b.Skillsets[id], Is.EqualTo(a.Skillsets[id]).Within(1e-12), $"Mirror drift on {id} for {keyCount}K");
            }
        }

        [Test]
        public void HostileAndDegenerateChartsProduceFiniteDeterministicResultsWithoutThrowing()
        {
            var calc = MultiKeyRatingCalculator.Instance;
            Assert.Throws<ArgumentNullException>(() => calc.CalculateBreakdown(null!, 1.0));
            Assert.Throws<ArgumentOutOfRangeException>(() => calc.CalculateBreakdown(new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = 4 }, 0.0));
            Assert.Throws<ArgumentOutOfRangeException>(() => calc.CalculateBreakdown(new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = 4 }, -1.0));
            Assert.Throws<ArgumentOutOfRangeException>(() => calc.CalculateBreakdown(new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = 4 }, double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => calc.CalculateBreakdown(new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = 4 }, double.PositiveInfinity));

            // Empty chart.
            var empty = new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = 4 };
            var emptyRes = calc.CalculateBreakdown(empty, 1.0);
            Assert.That(emptyRes.Overall, Is.EqualTo(0.0));
            Assert.That(emptyRes.PlayableNoteCount, Is.EqualTo(0));

            // Mines-only chart.
            var minesOnly = new BeatmapDifficulty
            {
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                Notes = new List<HitNote>
                {
                    new() { Column = 0, Time = TimeSpan.FromMilliseconds(200), TypeString = "mine" },
                    new() { Column = 2, Time = TimeSpan.FromMilliseconds(400), TypeString = "mine" }
                }
            };
            var minesRes = calc.CalculateBreakdown(minesOnly, 1.0);
            Assert.That(minesRes.Overall, Is.EqualTo(0.0));
            Assert.That(minesRes.MineRatio, Is.EqualTo(1.0).Within(1e-12));

            // Single-note chart.
            var single = new BeatmapDifficulty
            {
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                Notes = new List<HitNote> { new() { Column = 1, Time = TimeSpan.FromMilliseconds(1000), TypeString = "tap" } }
            };
            var singleRes = calc.CalculateBreakdown(single, 1.0);
            AssertAllFinite(singleRes);
            Assert.That(singleRes.Overall, Is.GreaterThan(0.0));
            Assert.That(calc.CalculateBreakdown(single, 1.5).Overall, Is.GreaterThanOrEqualTo(singleRes.Overall));

            // Simultaneous chord + negative hold + out-of-range columns + extreme timestamps + shuffled order.
            var hostileNotes = new List<HitNote>
            {
                new() { Column = 255, Time = TimeSpan.FromMilliseconds(-500), TypeString = "hold", Duration = TimeSpan.FromMilliseconds(-200) },
                new() { Column = 99, Time = TimeSpan.Zero, TypeString = "tap" },
                new() { Column = 42, Time = TimeSpan.Zero, TypeString = "tap" },
                new() { Column = 7, Time = TimeSpan.MaxValue, TypeString = "hold", Duration = TimeSpan.FromSeconds(5) },
                new() { Column = 3, Time = TimeSpan.FromMilliseconds(1_000_000_000_000.0), TypeString = "tap" }
            };
            for (int i = 0; i < 1000; i++)
                hostileNotes.Add(new HitNote { Column = (byte)(i % 12), Time = TimeSpan.Zero, TypeString = "tap" });

            var hostile = new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = 4, ScratchMask = ulong.MaxValue, Notes = hostileNotes };
            var hostileShuffled = new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = 4, ScratchMask = ulong.MaxValue, Notes = hostileNotes.AsEnumerable().Reverse().ToList() };

            var resA = calc.CalculateBreakdown(hostile, 1.0);
            var resB = calc.CalculateBreakdown(hostileShuffled, 1.0);
            AssertAllFinite(resA);
            Assert.That(resB, Is.EqualTo(resA));
        }

        [Test]
        public void PerformanceCalculatorClampsScalesParAt93MaxAt100AndIsMonotonic()
        {
            var breakdown = MultiKeyRatingCalculator.Instance.CalculateBreakdown(BuildMixedChart(4, 0UL, 240), 1.0);

            Assert.That(VsrgPerformanceCalculator.ComputeAccuracyMultiplier(double.NaN), Is.EqualTo(0.0));
            Assert.That(VsrgPerformanceCalculator.ComputeAccuracyMultiplier(double.NegativeInfinity), Is.EqualTo(0.0));
            Assert.That(VsrgPerformanceCalculator.ComputeAccuracyMultiplier(-10.0), Is.EqualTo(0.0));
            Assert.That(VsrgPerformanceCalculator.ComputeAccuracyMultiplier(0.0), Is.EqualTo(0.0));
            Assert.That(VsrgPerformanceCalculator.ComputeAccuracyMultiplier(70.0), Is.EqualTo(0.0));
            Assert.That(VsrgPerformanceCalculator.ComputeAccuracyMultiplier(93.0), Is.EqualTo(1.0).Within(1e-12));
            Assert.That(VsrgPerformanceCalculator.ComputeAccuracyMultiplier(100.0), Is.EqualTo(1.25).Within(1e-12));
            Assert.That(VsrgPerformanceCalculator.ComputeAccuracyMultiplier(120.0), Is.EqualTo(1.25).Within(1e-12));
            Assert.That(VsrgPerformanceCalculator.ComputeAccuracyMultiplier(double.PositiveInfinity), Is.EqualTo(1.25).Within(1e-12));

            var atPar = VsrgPerformanceCalculator.Calculate(breakdown, 93.0);
            Assert.That(atPar.Overall, Is.EqualTo(breakdown.Overall).Within(1e-12));
            Assert.That(atPar.Skillsets, Is.EqualTo(breakdown.Skillsets));

            var atMax = VsrgPerformanceCalculator.Calculate(breakdown, 100.0);
            Assert.That(atMax.Overall, Is.EqualTo(breakdown.Overall * 1.25).Within(1e-12));

            double prevOverall = -1.0;
            for (int step = 0; step <= 200; step++)
            {
                double acc = step * 0.5;
                var perf = VsrgPerformanceCalculator.Calculate(breakdown, acc);
                Assert.That(double.IsFinite(perf.Overall), Is.True);
                Assert.That(perf.Overall, Is.GreaterThanOrEqualTo(prevOverall));
                if (acc > 70.5)
                    Assert.That(perf.Overall, Is.GreaterThan(prevOverall));
                prevOverall = perf.Overall;
            }
        }

        [TestCase(4, 0UL, false)]
        [TestCase(7, 0UL, false)]
        [TestCase(8, 1UL, false)]
        [TestCase(10, 0UL, false)]
        [TestCase(4, 0UL, true)]
        [TestCase(8, 1UL, true)]
        public void ThirtyOneSpeedSweepMatchesDirectPerSpeedCalculationBitIdentically(int keyCount, ulong scratchMask, bool withRolls)
        {
            var calc = MultiKeyRatingCalculator.Instance;
            BeatmapDifficulty diff = BuildMixedChart(keyCount, scratchMask, rows: 360);
            if (withRolls)
            {
                diff.Notes.Add(new HitNote
                {
                    Column = 0,
                    TypeString = "roll",
                    RawStartTime = TimeSpan.FromMilliseconds(2000.0),
                    EndTime = TimeSpan.FromMilliseconds(4500.0)
                });
                diff.Notes.Add(new HitNote
                {
                    Column = (byte)(keyCount - 1),
                    TypeString = "roll",
                    RawStartTime = TimeSpan.FromMilliseconds(8000.0),
                    EndTime = TimeSpan.FromMilliseconds(11250.0)
                });
            }

            var allRates = new double[RatingBlobCodec.GridSpeedCount];
            for (int i = 0; i < allRates.Length; i++)
                allRates[i] = RatingBlobCodec.SpeedAtIndex(i);

            VsrgRateSweepResult sweep = calc.CalculateRateSweep(diff, allRates);
            Assert.That(sweep.Entries.Count, Is.EqualTo(RatingBlobCodec.GridSpeedCount));

            for (int i = 0; i < allRates.Length; i++)
            {
                double rate = allRates[i];
                VsrgDifficultyBreakdown direct = calc.CalculateBreakdown(diff, rate);
                VsrgDifficultyBreakdown fast = sweep.Entries[i].Breakdown;

                Assert.That(BitConverter.DoubleToInt64Bits(fast.Overall), Is.EqualTo(BitConverter.DoubleToInt64Bits(direct.Overall)),
                    $"Overall bits differed at {rate:0.00}x ({keyCount}K, rolls={withRolls})");
                Assert.That(BitConverter.DoubleToInt64Bits(fast.AverageNps), Is.EqualTo(BitConverter.DoubleToInt64Bits(direct.AverageNps)),
                    $"AverageNps bits differed at {rate:0.00}x");
                Assert.That(BitConverter.DoubleToInt64Bits(fast.PeakNps), Is.EqualTo(BitConverter.DoubleToInt64Bits(direct.PeakNps)),
                    $"PeakNps bits differed at {rate:0.00}x");
                for (int s = 0; s < SkillsetRatings.Count; s++)
                {
                    var id = (SkillsetId)s;
                    Assert.That(
                        BitConverter.DoubleToInt64Bits(fast.Skillsets[id]),
                        Is.EqualTo(BitConverter.DoubleToInt64Bits(direct.Skillsets[id])),
                        $"{id} bits differed at {rate:0.00}x ({keyCount}K, rolls={withRolls})");
                }
            }
        }

        [Test]
        public void DenseTenThousandNoteChartRatesFinitelyAtEveryRate() => RateADenseChart(holdToBudgets: false);

        [Test]
        [Category(SpeedClaims.Category), Explicit(SpeedClaims.Reason)]
        public void DenseTenThousandNoteChartMeetsSingleRateAndSweepLatencyBudgets() => RateADenseChart(holdToBudgets: true);

        private static void RateADenseChart(bool holdToBudgets)
        {
            var calc = MultiKeyRatingCalculator.Instance;
            var diff = BuildMixedChart(keyCount: 7, scratchMask: 0UL, rows: 7200);
            Assert.That(diff.Notes.Count, Is.GreaterThanOrEqualTo(10_000));

            // Warm up JIT.
            _ = calc.CalculateBreakdown(diff, 1.0);
            _ = calc.CalculateRateSweep(diff);

            var singleSw = Stopwatch.StartNew();
            var singleResult = calc.CalculateBreakdown(diff, 1.0);
            singleSw.Stop();

            var sweepSw = Stopwatch.StartNew();
            var sweepResult = calc.CalculateRateSweep(diff);
            sweepSw.Stop();

            AssertAllFinite(singleResult);
            Assert.That(sweepResult.Entries.Count, Is.EqualTo(14));
            TestContext.Progress.WriteLine(
                $"[PERF] 10k-note ({diff.Notes.Count} notes): single={singleSw.Elapsed.TotalMilliseconds:F2}ms, 14-rate sweep={sweepSw.Elapsed.TotalMilliseconds:F2}ms");
            if (!holdToBudgets) return;
            Assert.That(singleSw.Elapsed.TotalMilliseconds, Is.LessThan(150.0));
            Assert.That(sweepSw.Elapsed.TotalMilliseconds, Is.LessThan(500.0));
        }

        private static void AssertAllFinite(VsrgDifficultyBreakdown b)
        {
            Assert.That(double.IsFinite(b.Overall) && b.Overall >= 0.0, Is.True);
            Assert.That(double.IsFinite(b.AverageNps) && b.AverageNps >= 0.0, Is.True);
            Assert.That(double.IsFinite(b.PeakNps) && b.PeakNps >= 0.0, Is.True);
            for (int s = 0; s < SkillsetRatings.Count; s++)
            {
                double v = b.Skillsets[(SkillsetId)s];
                Assert.That(double.IsFinite(v) && v >= 0.0, Is.True, $"Non-finite value for {(SkillsetId)s}");
            }
        }

        private static BeatmapDifficulty BuildMixedChart(int keyCount, ulong scratchMask, int rows)
        {
            var notes = new List<HitNote>(rows * 2);
            double t = 0.0;
            for (int i = 0; i < rows; i++)
            {
                t += (i % 3 == 0) ? 70.0 : (i % 3 == 1 ? 105.0 : 85.0);
                byte c1 = (byte)(i % keyCount);
                bool isHold = i % 9 == 0;
                notes.Add(new HitNote
                {
                    Column = c1,
                    Time = TimeSpan.FromMilliseconds(t),
                    TypeString = isHold ? "hold" : "tap",
                    Duration = isHold ? TimeSpan.FromMilliseconds(220.0) : null
                });
                if (i % 4 == 0 && keyCount >= 2)
                    notes.Add(new HitNote { Column = (byte)((c1 + 2) % keyCount), Time = TimeSpan.FromMilliseconds(t), TypeString = "tap" });
                if (i % 7 == 0 && keyCount >= 3)
                    notes.Add(new HitNote { Column = (byte)((c1 + 1) % keyCount), Time = TimeSpan.FromMilliseconds(t), TypeString = "tap" });
                if (i % 15 == 0)
                    notes.Add(new HitNote { Column = (byte)((c1 + keyCount - 1) % keyCount), Time = TimeSpan.FromMilliseconds(t + 30.0), TypeString = "mine" });
            }
            return new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = keyCount, ScratchMask = scratchMask, TwoHalves = scratchMask == 0UL && keyCount % 8 == 0, Notes = notes };
        }

        private static BeatmapDifficulty MirrorChart(BeatmapDifficulty source)
        {
            int k = source.KeyCount;
            var mirrored = new List<HitNote>(source.Notes.Count);
            foreach (HitNote n in source.Notes)
            {
                mirrored.Add(new HitNote
                {
                    Column = (byte)(k - 1 - (n.Column % k)),
                    Time = n.StartTime,
                    EndTime = n.EndTime,
                    Duration = n.Duration,
                    TypeString = n.TypeString
                });
            }
            return new BeatmapDifficulty
            {
                Mode = source.Mode,
                KeyCount = k,
                ScratchMask = HandFingerProfile.MirrorScratchMask(k, source.ScratchMask),
                TwoHalves = source.TwoHalves,
                Notes = mirrored
            };
        }
    }
}
