using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.Data.Sqlite;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Rating;
using OpenRT.Rating.Official;
using OpenRT.Storage;

namespace OpenRT.Tests.Rating
{
    [TestFixture]
    public class MultiKeyRatingAdversarialTests
    {
        private const int PropertyChartCount = 260;
        private const int PropertyTimeoutMs = HangGuard.LimitMs;
        private const double Tolerance = 1e-12;
        private const double MirrorTolerance = 1e-9;

        private static readonly double[] MonotonicityRates =
        {
            0.5, 0.7, 0.8, 0.9, 1.0, 1.1, 1.25, 1.5, 1.75, 2.0, 3.0
        };

        private static readonly double[] AccuracyGrid =
        {
            0.0, 50.0, 69.99, 70.0, 70.01, 80.0, 88.0, 92.99, 93.0, 93.01, 96.0, 98.5, 99.9, 100.0
        };

        private static readonly MultiKeyRatingCalculator Calc = MultiKeyRatingCalculator.Instance;

        private string tempRoot = "";

        [SetUp]
        public void SetUp()
        {
            tempRoot = Path.Combine(Path.GetTempPath(), "openrt-mk-adv-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }

        private readonly record struct GeneratedNote(byte Column, double TimeMs, double DurationMs, string TypeString);

        private sealed record GeneratedChart(int Seed, int KeyCount, ulong ScratchMask, IReadOnlyList<GeneratedNote> Notes)
        {
            public BeatmapDifficulty ToDifficulty()
            {
                var list = new List<HitNote>(Notes.Count);
                for (int i = 0; i < Notes.Count; i++)
                {
                    GeneratedNote n = Notes[i];
                    list.Add(new HitNote
                    {
                        Column = n.Column,
                        Time = TimeSpan.FromMilliseconds(n.TimeMs),
                        Duration = n.TypeString == "hold" ? TimeSpan.FromMilliseconds(n.DurationMs) : null,
                        TypeString = n.TypeString
                    });
                }

                return new BeatmapDifficulty
                {
                    Mode = GameMode.Vsrg,
                    KeyCount = KeyCount,
                    ScratchMask = ScratchMask,
                    TwoHalves = ScratchMask == 0UL && KeyCount % 8 == 0,
                    Notes = list
                };
            }
        }

        [Test]
        public void PropertyRateMonotonicityAndSweepParityHoldAcrossSeededMultiKeyCharts()
        {
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < PropertyChartCount; i++)
            {
                Assert.That(sw.ElapsedMilliseconds, Is.LessThan(PropertyTimeoutMs), HangGuard.Message("the property to finish"));
                GeneratedChart chart = GenerateSeededChart(seed: 10_000 + i, index: i);

                string? failure = CheckRateMonotonicityAndSweepParity(chart);
                if (failure != null)
                {
                    GeneratedChart shrunk = ShrinkChart(chart, c => CheckRateMonotonicityAndSweepParity(c) != null);
                    string shrunkReason = CheckRateMonotonicityAndSweepParity(shrunk) ?? failure;
                    Assert.Fail(FormatCounterexample("RateMonotonicity", shrunk, shrunkReason));
                }
            }
        }

        [Test]
        public void PropertyAccuracyMonotonicityAndBoundaryAnchorsHoldAcrossSeededCharts()
        {
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < PropertyChartCount; i++)
            {
                Assert.That(sw.ElapsedMilliseconds, Is.LessThan(PropertyTimeoutMs), HangGuard.Message("the property to finish"));
                GeneratedChart chart = GenerateSeededChart(seed: 20_000 + i, index: i);
                VsrgDifficultyBreakdown breakdown = Calc.CalculateBreakdown(chart.ToDifficulty(), 1.0);

                string? failure = CheckAccuracyProperties(breakdown);
                if (failure != null)
                {
                    GeneratedChart shrunk = ShrinkChart(chart, c => CheckAccuracyProperties(Calc.CalculateBreakdown(c.ToDifficulty(), 1.0)) != null);
                    string shrunkReason = CheckAccuracyProperties(Calc.CalculateBreakdown(shrunk.ToDifficulty(), 1.0)) ?? failure;
                    Assert.Fail(FormatCounterexample("AccuracyMonotonicity", shrunk, shrunkReason));
                }
            }

            // Also verify zero-overall breakdown stays finite and zero across all accuracy inputs.
            var zeroBreakdown = VsrgDifficultyBreakdown.Zero(KeymodeKey.Vsrg(4), 1.0);
            Assert.That(CheckAccuracyProperties(zeroBreakdown), Is.Null);
        }

        [Test]
        public void PropertyDensityScalingAndAlternatingInsertionPreserveOrIncreaseStrain()
        {
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < PropertyChartCount; i++)
            {
                Assert.That(sw.ElapsedMilliseconds, Is.LessThan(PropertyTimeoutMs), HangGuard.Message("the property to finish"));

                // Part A: Scale all note timestamps by 0.5x on sustained charts across 1K..18K.
                GeneratedChart sustained = GenerateSustainedDensityChart(seed: 30_000 + i, index: i);
                string? scaleFailure = CheckHalfTimestampDensity(sustained);
                if (scaleFailure != null)
                {
                    GeneratedChart shrunk = ShrinkChart(sustained, c => c.Notes.Count >= 40 && CheckHalfTimestampDensity(c) != null);
                    string shrunkReason = CheckHalfTimestampDensity(shrunk) ?? scaleFailure;
                    Assert.Fail(FormatCounterexample("DensityHalfTimeScale", shrunk, shrunkReason));
                }

                // Part B: Insert denser alternating notes on stream charts across 1K..18K.
                GeneratedChart stream = GenerateStreamInsertionChart(seed: 35_000 + i, index: i);
                string? insertFailure = CheckAlternatingInsertionDensity(stream);
                if (insertFailure != null)
                {
                    GeneratedChart shrunk = ShrinkChart(stream, c => c.Notes.Count >= 8 && CheckAlternatingInsertionDensity(c) != null);
                    string shrunkReason = CheckAlternatingInsertionDensity(shrunk) ?? insertFailure;
                    Assert.Fail(FormatCounterexample("DensityAlternatingInsertion", shrunk, shrunkReason));
                }
            }
        }

        [Test]
        public void PropertyMirrorSymmetryHoldsAcrossSeededKeymodesAndAsymmetricScratchMasks()
        {
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < PropertyChartCount; i++)
            {
                Assert.That(sw.ElapsedMilliseconds, Is.LessThan(PropertyTimeoutMs), HangGuard.Message("the property to finish"));
                GeneratedChart chart = GenerateSeededChart(seed: 40_000 + i, index: i);

                string? failure = CheckMirrorSymmetry(chart);
                if (failure != null)
                {
                    GeneratedChart shrunk = ShrinkChart(chart, c => CheckMirrorSymmetry(c) != null);
                    string shrunkReason = CheckMirrorSymmetry(shrunk) ?? failure;
                    Assert.Fail(FormatCounterexample("MirrorSymmetry", shrunk, shrunkReason));
                }
            }
        }

        [Test]
        public void PropertyScratchSensitivityContentionAndEdgeMirrorHoldAcrossSeededCharts()
        {
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < PropertyChartCount; i++)
            {
                Assert.That(sw.ElapsedMilliseconds, Is.LessThan(PropertyTimeoutMs), HangGuard.Message("the property to finish"));

                // Non-scratch charts ALWAYS yield Scratch == 0.0.
                GeneratedChart nonScratch = GenerateSeededChart(seed: 50_000 + i, index: i, forceScratchMask: 0UL);
                VsrgDifficultyBreakdown nonScratchRes = Calc.CalculateBreakdown(nonScratch.ToDifficulty(), 1.0);
                if (nonScratchRes.Skillsets.Scratch != 0.0)
                {
                    GeneratedChart shrunk = ShrinkChart(nonScratch, c => Calc.CalculateBreakdown(c.ToDifficulty(), 1.0).Skillsets.Scratch != 0.0);
                    Assert.Fail(FormatCounterexample("NonScratchZero", shrunk, $"Scratch={Calc.CalculateBreakdown(shrunk.ToDifficulty(), 1.0).Skillsets.Scratch:G17}"));
                }

                // Scratch-enabled charts with LaneRole.Scratch notes ALWAYS yield Scratch > 0.0.
                GeneratedChart withScratch = GenerateScratchActiveChart(seed: 55_000 + i, index: i);
                VsrgDifficultyBreakdown withScratchRes = Calc.CalculateBreakdown(withScratch.ToDifficulty(), 1.0);
                if (!double.IsFinite(withScratchRes.Skillsets.Scratch) || withScratchRes.Skillsets.Scratch <= 0.0)
                {
                    GeneratedChart shrunk = ShrinkChart(withScratch, c => HasScratchPlayableNote(c) && Calc.CalculateBreakdown(c.ToDifficulty(), 1.0).Skillsets.Scratch <= 0.0);
                    Assert.Fail(FormatCounterexample("ScratchPositive", shrunk, $"Scratch={Calc.CalculateBreakdown(shrunk.ToDifficulty(), 1.0).Skillsets.Scratch:G17}"));
                }
            }

            // Scratch mask set with zero notes on scratch columns yields Scratch == 0.0.
            var emptyScratchLane = new BeatmapDifficulty
            {
                Mode = GameMode.Vsrg,
                KeyCount = 8,
                ScratchMask = 1UL << 0,
                Notes = Enumerable.Range(0, 40)
                    .Select(r => new HitNote { Column = (byte)(1 + (r % 7)), Time = TimeSpan.FromMilliseconds(r * 100.0), TypeString = "tap" })
                    .ToList()
            };
            Assert.That(Calc.CalculateBreakdown(emptyScratchLane, 1.0).Skillsets.Scratch, Is.EqualTo(0.0));

            // Scratch density, same-hand contention, and left-to-right edge mirror invariance across 7K+1, 5K+1, 9K+1.
            int[] scratchKeyCounts = { 6, 8, 10 };
            for (int s = 0; s < 30; s++)
            {
                int keyCount = scratchKeyCounts[s % scratchKeyCounts.Length];
                var rng = new Random(60_000 + s);
                int rows = 120 + rng.Next(80);
                double stepMs = 85.0 + rng.Next(45);

                BeatmapDifficulty sparseOpposite = BuildScratchScenario(keyCount, leftEdge: true, rows, stepMs, scratchEvery: 6, sameHandNormal: false, rng);
                BeatmapDifficulty denseOpposite = BuildScratchScenario(keyCount, leftEdge: true, rows, stepMs, scratchEvery: 2, sameHandNormal: false, new Random(60_000 + s));
                BeatmapDifficulty denseSameHandLeft = BuildScratchScenario(keyCount, leftEdge: true, rows, stepMs, scratchEvery: 2, sameHandNormal: true, new Random(60_000 + s));
                BeatmapDifficulty denseSameHandRight = MirrorDifficulty(denseSameHandLeft);

                VsrgDifficultyBreakdown rSparse = Calc.CalculateBreakdown(sparseOpposite, 1.0);
                VsrgDifficultyBreakdown rDense = Calc.CalculateBreakdown(denseOpposite, 1.0);
                VsrgDifficultyBreakdown rContendLeft = Calc.CalculateBreakdown(denseSameHandLeft, 1.0);
                VsrgDifficultyBreakdown rContendRight = Calc.CalculateBreakdown(denseSameHandRight, 1.0);

                Assert.That(rDense.Skillsets.Scratch, Is.GreaterThan(rSparse.Skillsets.Scratch), $"Dense scratch must exceed sparse scratch (seed={60_000 + s}, K={keyCount})");
                Assert.That(rContendLeft.Skillsets.Scratch, Is.GreaterThan(rDense.Skillsets.Scratch), $"Same-hand contention must exceed opposite-hand (seed={60_000 + s}, K={keyCount})");
                Assert.That(rContendRight.Skillsets.Scratch, Is.EqualTo(rContendLeft.Skillsets.Scratch).Within(MirrorTolerance));
                Assert.That(rContendRight.Overall, Is.EqualTo(rContendLeft.Overall).Within(MirrorTolerance));
            }
        }

        [Test]
        public void HostileAndDegenerateChaosProducesFiniteOrderInvariantResultsAndRejectsInvalidRates()
        {
            // Invalid rates must fail deterministically with ERR_RATING_INVALID_RATE across all entry points.
            var validChart = new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = 4 };
            double[] invalidRates = { 0.0, -0.0, -1e-12, -1.0, double.NaN, double.PositiveInfinity, double.NegativeInfinity };
            foreach (double badRate in invalidRates)
            {
                var exBreakdown = Assert.Throws<ArgumentOutOfRangeException>(() => Calc.CalculateBreakdown(validChart, badRate));
                Assert.That(exBreakdown!.Message, Does.StartWith("ERR_RATING_INVALID_RATE"));

                var exCalc = Assert.Throws<ArgumentOutOfRangeException>(() => Calc.Calculate(validChart, badRate));
                Assert.That(exCalc!.Message, Does.StartWith("ERR_RATING_INVALID_RATE"));

                var exSweep = Assert.Throws<ArgumentOutOfRangeException>(() => Calc.CalculateRateSweep(validChart, new[] { 1.0, badRate }));
                Assert.That(exSweep!.Message, Does.StartWith("ERR_RATING_INVALID_RATE"));
            }

            // Empty, null notes list, null note elements, and mines-only charts.
            var emptyRes = Calc.CalculateBreakdown(new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = 4, Notes = new List<HitNote>() }, 1.0);
            AssertAllFiniteNonNegative(emptyRes);
            Assert.That(emptyRes.Overall, Is.EqualTo(0.0));

            var nullListDiff = new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = 7 };
            nullListDiff.Notes = null!;
            var nullListRes = Calc.CalculateBreakdown(nullListDiff, 1.0);
            AssertAllFiniteNonNegative(nullListRes);
            Assert.That(nullListRes.Overall, Is.EqualTo(0.0));

            var minesOnly = new BeatmapDifficulty
            {
                Mode = GameMode.Vsrg,
                KeyCount = 8,
                ScratchMask = 1UL << 0,
                Notes = Enumerable.Range(0, 50)
                    .Select(i => new HitNote { Column = (byte)(i % 8), Time = TimeSpan.FromMilliseconds(i * 100.0), TypeString = "mine" })
                    .ToList()
            };
            var minesRes = Calc.CalculateBreakdown(minesOnly, 1.0);
            AssertAllFiniteNonNegative(minesRes);
            Assert.That(minesRes.Overall, Is.EqualTo(0.0));
            Assert.That(minesRes.MineRatio, Is.EqualTo(1.0).Within(Tolerance));

            // Single tap and single hold (valid, zero, and negative duration).
            var singleTap = new BeatmapDifficulty
            {
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                Notes = new List<HitNote> { new() { Column = 2, Time = TimeSpan.FromMilliseconds(500.0), TypeString = "tap" } }
            };
            AssertAllFiniteNonNegative(Calc.CalculateBreakdown(singleTap, 1.0));

            var singleHold = new BeatmapDifficulty
            {
                Mode = GameMode.Vsrg,
                KeyCount = 7,
                Notes = new List<HitNote> { new() { Column = 3, Time = TimeSpan.FromMilliseconds(500.0), Duration = TimeSpan.FromMilliseconds(400.0), TypeString = "hold" } }
            };
            AssertAllFiniteNonNegative(Calc.CalculateBreakdown(singleHold, 1.0));

            // 1,000 simultaneous notes at t = 0, extreme timestamps (1e12 ms, negative), negative holds, col = 255, duplicates, null item.
            var chaosNotes = new List<HitNote>(1060)
            {
                null!,
                new() { Column = 255, Time = TimeSpan.FromMilliseconds(-5000.0), Duration = TimeSpan.FromMilliseconds(-300.0), TypeString = "hold" },
                new() { Column = 255, Time = TimeSpan.FromMilliseconds(1_000_000_000_000.0), TypeString = "tap" },
                new() { Column = 200, Time = TimeSpan.FromMilliseconds(1_000_000_000_000.0), Duration = TimeSpan.FromMilliseconds(-1000.0), TypeString = "hold" },
                new() { Column = 3, Time = TimeSpan.FromMilliseconds(250.0), EndTime = TimeSpan.FromMilliseconds(100.0), TypeString = "hold" },
                new() { Column = 3, Time = TimeSpan.FromMilliseconds(250.0), TypeString = "tap" },
                new() { Column = 3, Time = TimeSpan.FromMilliseconds(250.0), TypeString = "tap" },
                new() { Column = 0, Time = TimeSpan.MinValue, TypeString = "mine" },
                new() { Column = 1, Time = TimeSpan.MaxValue, TypeString = "tap" }
            };
            for (int i = 0; i < 1000; i++)
                chaosNotes.Add(new HitNote { Column = (byte)(i % 256), Time = TimeSpan.Zero, TypeString = i % 5 == 0 ? "hold" : "tap", Duration = i % 5 == 0 ? TimeSpan.FromMilliseconds(-50.0) : null });

            var baselineDiff = new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = 8, ScratchMask = 1UL << 0, Notes = chaosNotes };
            VsrgDifficultyBreakdown baseline = Calc.CalculateBreakdown(baselineDiff, 1.0);
            AssertAllFiniteNonNegative(baseline);
            AssertAllFiniteNonNegative(Calc.CalculateBreakdown(baselineDiff, 2.0));

            // 25 deterministic Fisher-Yates permutations must produce bit-identical results within <= 1e-12.
            var rng = new Random(70_001);
            for (int p = 0; p < 25; p++)
            {
                var shuffled = new List<HitNote>(chaosNotes);
                for (int k = shuffled.Count - 1; k > 0; k--)
                {
                    int swap = rng.Next(k + 1);
                    (shuffled[k], shuffled[swap]) = (shuffled[swap], shuffled[k]);
                }

                VsrgDifficultyBreakdown permRes = Calc.CalculateBreakdown(
                    new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = 8, ScratchMask = 1UL << 0, Notes = shuffled },
                    1.0);
                AssertBreakdownsClose(baseline, permRes, Tolerance, $"Permutation {p}");
            }
        }

        [Test]
        public void CompactSkillsetSerializationRoundTripsAndSurvivesHostileJsonChaos()
        {
            var rng = new Random(80_001);
            for (int i = 0; i < 300; i++)
            {
                var sample = new SkillsetRatings(
                    NextSkillsetValue(rng, i),
                    NextSkillsetValue(rng, i + 1),
                    NextSkillsetValue(rng, i + 2),
                    NextSkillsetValue(rng, i + 3),
                    NextSkillsetValue(rng, i + 4),
                    NextSkillsetValue(rng, i + 5),
                    NextSkillsetValue(rng, i + 6),
                    NextSkillsetValue(rng, i + 7));

                string compact = sample.SerializeCompact();
                Assert.That(SkillsetRatings.TryParseCompact(compact, out SkillsetRatings parsed), Is.True, $"Failed round-trip for seed index {i}: {compact}");
                Assert.That(parsed, Is.EqualTo(sample));
            }

            // Non-finite and negative inputs sanitize to 0 on serialize and round-trip cleanly.
            var dirty = new SkillsetRatings(double.NaN, double.PositiveInfinity, double.NegativeInfinity, -5.0, -0.0, 12.5, 0.0, 3.25);
            Assert.That(SkillsetRatings.TryParseCompact(dirty.SerializeCompact(), out SkillsetRatings clean), Is.True);
            Assert.That(clean, Is.EqualTo(new SkillsetRatings(0, 0, 0, 0, 0, 12.5, 0, 3.25)));

            // Extra unknown keys: never throws; valid payload with extra key parses known fields, missing required key rejects.
            const string withExtraKey = "{\"st\":1,\"js\":2,\"hs\":3,\"sm\":4,\"jk\":5,\"cj\":6,\"tc\":7,\"sc\":8,\"extra\":99}";
            Assert.That(SkillsetRatings.TryParseCompact(withExtraKey, out SkillsetRatings parsedExtra), Is.True);
            Assert.That(parsedExtra, Is.EqualTo(new SkillsetRatings(1, 2, 3, 4, 5, 6, 7, 8)));

            string[] invalidPayloads =
            {
                "",
                "   ",
                "{",
                "{}",
                "[]",
                "123",
                "null",
                "true",
                "\"{\"st\":1}\"",
                "{\"st\":1,\"js\":2,\"hs\":3,\"sm\":4,\"jk\":5,\"cj\":6,\"tc\":7}",
                "{\"st\":1,\"js\":2,\"hs\":3,\"sm\":4,\"jk\":5,\"cj\":6,\"tc\":7,\"extra\":8}",
                "{\"st\":1,\"js\":2,\"hs\":3,\"sm\":4,\"jk\":5,\"cj\":6,\"tc\":7,\"sc\":",
                "{\"st\":-0.0001,\"js\":0,\"hs\":0,\"sm\":0,\"jk\":0,\"cj\":0,\"tc\":0,\"sc\":0}",
                "{\"st\":0,\"js\":0,\"hs\":0,\"sm\":0,\"jk\":0,\"cj\":0,\"tc\":0,\"sc\":-1}",
                "{\"st\":NaN,\"js\":0,\"hs\":0,\"sm\":0,\"jk\":0,\"cj\":0,\"tc\":0,\"sc\":0}",
                "{\"st\":Infinity,\"js\":0,\"hs\":0,\"sm\":0,\"jk\":0,\"cj\":0,\"tc\":0,\"sc\":0}",
                "{\"st\":\"NaN\",\"js\":0,\"hs\":0,\"sm\":0,\"jk\":0,\"cj\":0,\"tc\":0,\"sc\":0}",
                "{\"st\":\"1.0\",\"js\":0,\"hs\":0,\"sm\":0,\"jk\":0,\"cj\":0,\"tc\":0,\"sc\":0}",
                "{\"st\":null,\"js\":0,\"hs\":0,\"sm\":0,\"jk\":0,\"cj\":0,\"tc\":0,\"sc\":0}",
                "{\"st\":true,\"js\":0,\"hs\":0,\"sm\":0,\"jk\":0,\"cj\":0,\"tc\":0,\"sc\":0}",
                "{\"st\":1e309,\"js\":0,\"hs\":0,\"sm\":0,\"jk\":0,\"cj\":0,\"tc\":0,\"sc\":0}",
                "{\"st\":1e9999,\"js\":0,\"hs\":0,\"sm\":0,\"jk\":0,\"cj\":0,\"tc\":0,\"sc\":0}",
                "{\"st\":" + new string('9', 400) + ",\"js\":0,\"hs\":0,\"sm\":0,\"jk\":0,\"cj\":0,\"tc\":0,\"sc\":0}",
                new string('{', 200) + new string('}', 200)
            };

            Assert.That(SkillsetRatings.TryParseCompact(null, out SkillsetRatings nullOut), Is.False);
            Assert.That(nullOut, Is.EqualTo(SkillsetRatings.Zero));

            foreach (string payload in invalidPayloads)
            {
                bool ok = SkillsetRatings.TryParseCompact(payload, out SkillsetRatings parsedInvalid);
                Assert.That(ok, Is.False, $"Expected rejection for hostile payload: {payload}");
                Assert.That(parsedInvalid, Is.EqualTo(SkillsetRatings.Zero));
            }
        }

        [Test]
        public void CurrentSchemaAndMultiKeyRatingStoreOperationsPreserveTypingCacheIntact()
        {
            string modelPath = Path.Combine(tempRoot, "typing-model.json");
            File.WriteAllText(modelPath, "{\"intercept\":1.0,\"weights\":{\"stream\":2.0}}");
            string modelFp = RhythmRating.FormulaOf(File.ReadAllBytes(modelPath));
            string officialVer = OfficialFormulas.CacheVersion;

            string typingArchive = Path.Combine(tempRoot, "typing-song.rtm");
            File.WriteAllText(typingArchive, "synthetic-typing-archive-v1");
            var typingInfo = new FileInfo(typingArchive);
            var typingSet = new BeatmapSet { SetKey = "typing-song", FolderPath = tempRoot, ArchivePath = typingArchive };
            var typingDiff = new BeatmapDifficulty
            {
                DiffId = "typing-0",
                Name = "Typing Standard",
                EntryName = "typing-0.rtm.json",
                Mode = GameMode.Typing,
                KeyCount = 41,
                ParentSet = typingSet
            };
            typingSet.Difficulties.Add(typingDiff);
            string typingKey = RatingKey.FromDifficulty(typingDiff).ToHex();

            var expectedTyping = new ChartRatings
            {
                Length = typingInfo.Length,
                WriteTicks = typingInfo.LastWriteTimeUtc.Ticks,
                OverallDifficulty = RatingCache.InputOdOf(typingDiff),
                TempoBpm = RatingCache.InputTempoOf(typingDiff),
                TimingHash = RatingCache.InputTimingHashOf(typingDiff),
                At =
                {
                    new RateRating { Rate = 0.75, Rr = 12.25, RrStatus = RatingStatus.Rated, Sr = 4.10 },
                    new RateRating { Rate = 1.0, Rr = 16.50, RrStatus = RatingStatus.Rated, Sr = 5.45 },
                    new RateRating { Rate = 1.5, Rr = 23.75, RrStatus = RatingStatus.Rated, Sr = 7.80 }
                }
            };

            string vsrgArchive = Path.Combine(tempRoot, "vsrg-song.ortm");
            File.WriteAllText(vsrgArchive, "synthetic-vsrg-archive-v1");
            var vsrgSet = new BeatmapSet { SetKey = "vsrg-song", FolderPath = tempRoot, ArchivePath = vsrgArchive };
            var vsrgDiff7k1 = BuildLoadedVsrgDiff(vsrgSet, "7K+1 Another", keyCount: 8, scratchMask: 1UL << 0, rows: 160);
            vsrgSet.Difficulties.Add(vsrgDiff7k1);

            using (var db = OpenRtDatabase.Open(tempRoot))
            {
                using (var verConn = db.CreateConnection())
                    Assert.That(ScalarLong(verConn, "PRAGMA user_version;"), Is.EqualTo(OpenRtDatabase.CurrentSchemaVersion));

                var store = new RatingStore(db);
                store.SaveChanges(
                    new Dictionary<string, ChartRatings>(StringComparer.Ordinal) { [typingKey] = expectedTyping },
                    Array.Empty<string>(),
                    modelFp,
                    officialVer);

                // Upsert MultiKey ratings under both a shared rating_key (verifying RatingStore partition isolation)
                // and a distinct VSRG chart via RatingCache.
                const string sharedKey = "shared-partition.ortm|shared-0.json";
                store.SaveChanges(
                    new Dictionary<string, ChartRatings>(StringComparer.Ordinal) { [sharedKey] = expectedTyping },
                    Array.Empty<string>(),
                    modelFp,
                    officialVer);

                var scope4k = RatingScope.For(KeymodeKey.Vsrg(4));
                var scope8k = RatingScope.For(KeymodeKey.Vsrg(8));
                var syntheticVsrg = new ChartRatings
                {
                    Length = 512L,
                    WriteTicks = 638_700_000_000_000_000L,
                    At =
                    {
                        new RateRating { Rate = 0.75, Rr = 11.0, RrStatus = RatingStatus.Rated, Sr = 11.0 },
                        new RateRating { Rate = 1.0, Rr = 15.0, RrStatus = RatingStatus.Rated, Sr = 15.0 },
                        new RateRating { Rate = 1.5, Rr = 21.0, RrStatus = RatingStatus.Rated, Sr = 21.0 }
                    }
                };
                RatingKey sharedRk = RatingKey.FromString(sharedKey);
                store.SaveChanges(scope4k, new Dictionary<string, ChartRatings>(StringComparer.Ordinal) { [sharedKey] = syntheticVsrg }, Array.Empty<string>());
                store.SaveChanges(scope8k, new Dictionary<string, ChartRatings>(StringComparer.Ordinal) { [sharedKey] = syntheticVsrg }, Array.Empty<string>());
                Assert.That(store.LoadValid(scope4k, RatingCache.Rates), Contains.Key(sharedRk));
                Assert.That(store.LoadValid(scope8k, RatingCache.Rates), Contains.Key(sharedRk));

                using (var cache = new RatingCache(store, modelPath: modelPath, workers: 1, persist: true))
                {
                    cache.RateNow(vsrgDiff7k1);
                    cache.Save();
                }

                // Delete VSRG scope entries using the shared key and ensure Typing rows stay untouched.
                store.SaveChanges(scope4k, new Dictionary<string, ChartRatings>(), new[] { sharedKey });

                using (var conn = db.CreateConnection())
                {
                    Assert.That(ScalarLong(conn, "SELECT COUNT(*) FROM chart_ratings cr JOIN rating_calculators rc ON rc.calc_key = cr.calc_key WHERE rc.calc_id = 'rhythm-typer';"), Is.EqualTo(2L));
                    Assert.That(ScalarLong(conn, "SELECT COUNT(*) FROM chart_ratings cr JOIN rating_calculators rc ON rc.calc_key = cr.calc_key WHERE rc.calc_id IN ('mania-8k', 'mania-7k1');"), Is.EqualTo(2L));
                }
            }

            // Reopen and verify Typing cache rows are 100% intact and uninvalidated (zero re-rates).
            int typingRaterCalls = 0;
            using var reopened = OpenRtDatabase.Open(tempRoot);
            var reopenedStore = new RatingStore(reopened);
            Dictionary<RatingKey, ChartRatings> loadedTyping = reopenedStore.LoadValid(modelFp, officialVer, RatingCache.Rates);
            RatingKey typingRk = RatingKey.FromString(typingKey);
            RatingKey sharedTypingRk = RatingKey.FromString("shared-partition.ortm|shared-0.json");
            Assert.That(loadedTyping.Keys, Is.EquivalentTo(new[] { typingRk, sharedTypingRk }));
            foreach (RatingKey key in new[] { typingRk, sharedTypingRk })
            {
                foreach (RateRating expectedRate in expectedTyping.At)
                {
                    RateRating? actualRate = loadedTyping[key].RatingAt(expectedRate.Rate);
                    Assert.That(actualRate, Is.Not.Null);
                    Assert.That(actualRate!.Rr, Is.EqualTo(expectedRate.Rr).Within(0.001));
                    Assert.That(actualRate.Sr, Is.EqualTo(expectedRate.Sr).Within(0.001));
                    Assert.That(actualRate.RrStatus, Is.EqualTo(expectedRate.RrStatus));
                }
            }

            using var reopenedCache = new RatingCache(
                reopenedStore,
                modelPath: modelPath,
                workers: 1,
                persist: false,
                rater: d =>
                {
                    if (d.Mode == GameMode.Typing)
                        Interlocked.Increment(ref typingRaterCalls);
                    return RatingCache.Rate(d);
                });
            reopenedCache.Start(new[] { typingSet, vsrgSet });
            WaitUntilCacheIdle(reopenedCache);

            Assert.That(typingRaterCalls, Is.EqualTo(0));
            Assert.That(reopenedCache.RatingAt(typingDiff, 1.0)!.Rr, Is.EqualTo(16.50).Within(0.001));
            Assert.That(reopenedCache.RatingAt(vsrgDiff7k1, 1.0)!.Rr, Is.EqualTo(Calc.Calculate(vsrgDiff7k1, 1.0).Overall).Within(0.001));
        }

        [Test]
        public void DenseTenThousandNoteSevenKeyPlusOneRatesMonotonicallyAcrossRates() => RateADenseSevenKeyPlusOneChart(holdToBudgets: false);

        [Test]
        [Category(SpeedClaims.Category), Explicit(SpeedClaims.Reason)]
        public void DenseTenThousandNoteSevenKeyPlusOneLatencyMeetsCiBudgets() => RateADenseSevenKeyPlusOneChart(holdToBudgets: true);

        private static void RateADenseSevenKeyPlusOneChart(bool holdToBudgets)
        {
            BeatmapDifficulty chart = BuildDense7k1Chart(targetPlayableNotes: 10_000);

            // Warm up JIT and ArrayPool.
            VsrgDifficultyBreakdown warmupSingle = Calc.CalculateBreakdown(chart, 1.0);
            Assert.That(warmupSingle.PlayableNoteCount, Is.GreaterThanOrEqualTo(10_000));
            _ = Calc.CalculateRateSweep(chart);

            var singleSw = Stopwatch.StartNew();
            VsrgDifficultyBreakdown single = Calc.CalculateBreakdown(chart, 1.0);
            singleSw.Stop();

            var sweepSw = Stopwatch.StartNew();
            VsrgRateSweepResult sweep = Calc.CalculateRateSweep(chart);
            sweepSw.Stop();

            AssertAllFiniteNonNegative(single);
            Assert.That(single.Skillsets.Scratch, Is.GreaterThan(0.0));
            Assert.That(sweep.Entries.Count, Is.EqualTo(14));
            for (int i = 0; i < sweep.Entries.Count; i++)
            {
                AssertAllFiniteNonNegative(sweep.Entries[i].Breakdown);
                if (i > 0)
                    Assert.That(sweep.Entries[i].Breakdown.Overall + Tolerance, Is.GreaterThanOrEqualTo(sweep.Entries[i - 1].Breakdown.Overall));
            }

            TestContext.Progress.WriteLine(
                $"[ADV-PERF] 7K+1 dense ({single.PlayableNoteCount} playable notes): single={singleSw.Elapsed.TotalMilliseconds:F2}ms, 14-rate sweep={sweepSw.Elapsed.TotalMilliseconds:F2}ms");

            if (!holdToBudgets) return;
            Assert.That(singleSw.Elapsed.TotalMilliseconds, Is.LessThan(150.0));
            Assert.That(sweepSw.Elapsed.TotalMilliseconds, Is.LessThan(500.0));
        }

        private static string? CheckRateMonotonicityAndSweepParity(GeneratedChart chart)
        {
            BeatmapDifficulty diff = chart.ToDifficulty();
            VsrgDifficultyBreakdown? prev = null;

            for (int r = 0; r < MonotonicityRates.Length; r++)
            {
                double rate = MonotonicityRates[r];
                VsrgDifficultyBreakdown curr = Calc.CalculateBreakdown(diff, rate);
                string? finiteErr = ValidateFiniteNonNegative(curr, $"rate={rate}");
                if (finiteErr != null) return finiteErr;

                if (prev.HasValue)
                {
                    string? monoErr = ValidateMonotonicStep(prev.Value, curr);
                    if (monoErr != null) return monoErr;
                }
                prev = curr;
            }

            VsrgRateSweepResult sweep = Calc.CalculateRateSweep(diff);
            if (sweep.Entries.Count != MultiKeyRatingCalculator.DefaultSweepRates.Count)
                return $"Sweep count mismatch: expected {MultiKeyRatingCalculator.DefaultSweepRates.Count}, got {sweep.Entries.Count}";

            for (int i = 0; i < sweep.Entries.Count; i++)
            {
                double rate = MultiKeyRatingCalculator.DefaultSweepRates[i];
                VsrgDifficultyBreakdown swept = sweep.Entries[i].Breakdown;
                string? finiteErr = ValidateFiniteNonNegative(swept, $"sweep[{i}] rate={rate}");
                if (finiteErr != null) return finiteErr;

                if (i > 0)
                {
                    string? monoErr = ValidateMonotonicStep(sweep.Entries[i - 1].Breakdown, swept);
                    if (monoErr != null) return monoErr;
                }

                VsrgDifficultyBreakdown single = Calc.CalculateBreakdown(diff, rate);
                string? parityErr = ValidateBreakdownsClose(single, swept, Tolerance, $"sweep parity rate={rate}");
                if (parityErr != null) return parityErr;
            }

            return null;
        }

        private static string? CheckAccuracyProperties(VsrgDifficultyBreakdown breakdown)
        {
            double[] hostileAccuracies = { double.NaN, double.NegativeInfinity, -50.0, 0.0, 50.0, 69.99, 70.0 };
            foreach (double acc in hostileAccuracies)
            {
                VsrgPerformanceRating perf = VsrgPerformanceCalculator.Calculate(breakdown, acc);
                if (!double.IsFinite(perf.Overall) || perf.Overall != 0.0 || perf.AccuracyMultiplier != 0.0)
                    return $"Expected 0 at acc={acc}, got Overall={perf.Overall:G17}, Mult={perf.AccuracyMultiplier:G17}";
                for (int s = 0; s < SkillsetRatings.Count; s++)
                {
                    if (perf.Skillsets[(SkillsetId)s] != 0.0)
                        return $"Expected 0 skillset {(SkillsetId)s} at acc={acc}";
                }
            }

            double[] upperClamped = { 100.0, 150.0, double.PositiveInfinity };
            foreach (double acc in upperClamped)
            {
                VsrgPerformanceRating perf = VsrgPerformanceCalculator.Calculate(breakdown, acc);
                if (!double.IsFinite(perf.Overall) || Math.Abs(perf.AccuracyMultiplier - 1.25) > Tolerance)
                    return $"Expected 1.25x at acc={acc}, got Mult={perf.AccuracyMultiplier:G17}";
                if (Math.Abs(perf.Overall - breakdown.Overall * 1.25) > 1e-10)
                    return $"Expected Overall*1.25 at acc={acc}, got {perf.Overall:G17} vs {breakdown.Overall * 1.25:G17}";
            }

            VsrgPerformanceRating atPar = VsrgPerformanceCalculator.Calculate(breakdown, 93.0);
            if (Math.Abs(atPar.AccuracyMultiplier - 1.0) > Tolerance || Math.Abs(atPar.Overall - breakdown.Overall) > 1e-10)
                return $"Expected 1.0x at 93%, got Mult={atPar.AccuracyMultiplier:G17}, Overall={atPar.Overall:G17} vs {breakdown.Overall:G17}";

            VsrgPerformanceRating? prev = null;
            foreach (double acc in AccuracyGrid)
            {
                VsrgPerformanceRating curr = VsrgPerformanceCalculator.Calculate(breakdown, acc);
                if (!double.IsFinite(curr.Overall) || curr.Overall < 0.0 || !double.IsFinite(curr.AccuracyMultiplier))
                    return $"Non-finite performance at acc={acc}";
                for (int s = 0; s < SkillsetRatings.Count; s++)
                {
                    double sv = curr.Skillsets[(SkillsetId)s];
                    if (!double.IsFinite(sv) || sv < 0.0)
                        return $"Non-finite skillset {(SkillsetId)s} at acc={acc}";
                }

                if (prev.HasValue)
                {
                    if (curr.Overall + Tolerance < prev.Value.Overall)
                        return $"Overall regressed from acc={prev.Value.AccuracyPercent} ({prev.Value.Overall:G17}) to acc={acc} ({curr.Overall:G17})";
                    if (breakdown.Overall > 0.0 && acc > 70.0 && curr.Overall <= prev.Value.Overall)
                        return $"Overall not strictly increasing at acc={acc}: prev={prev.Value.Overall:G17}, curr={curr.Overall:G17}";
                }
                prev = curr;
            }

            return null;
        }

        private static string? CheckHalfTimestampDensity(GeneratedChart chart)
        {
            var scaledNotes = new List<GeneratedNote>(chart.Notes.Count);
            for (int i = 0; i < chart.Notes.Count; i++)
            {
                GeneratedNote n = chart.Notes[i];
                scaledNotes.Add(n with { TimeMs = n.TimeMs * 0.5, DurationMs = n.DurationMs * 0.5 });
            }

            GeneratedChart dense = chart with { Notes = scaledNotes };
            VsrgDifficultyBreakdown baseRes = Calc.CalculateBreakdown(chart.ToDifficulty(), 1.0);
            VsrgDifficultyBreakdown denseRes = Calc.CalculateBreakdown(dense.ToDifficulty(), 1.0);

            if (denseRes.Overall + Tolerance < baseRes.Overall)
                return $"0.5x timestamp scaling lowered Overall: {baseRes.Overall:G17} -> {denseRes.Overall:G17}";
            if (denseRes.Skillsets.Stream + Tolerance < baseRes.Skillsets.Stream)
                return $"0.5x timestamp scaling lowered Stream: {baseRes.Skillsets.Stream:G17} -> {denseRes.Skillsets.Stream:G17}";
            if (denseRes.PeakNps + Tolerance < baseRes.PeakNps)
                return $"0.5x timestamp scaling lowered PeakNps: {baseRes.PeakNps:G17} -> {denseRes.PeakNps:G17}";
            return null;
        }

        private static string? CheckAlternatingInsertionDensity(GeneratedChart chart)
        {
            var denseNotes = new List<GeneratedNote>(chart.Notes.Count * 2);
            for (int i = 0; i < chart.Notes.Count; i++)
            {
                GeneratedNote curr = chart.Notes[i];
                denseNotes.Add(curr);
                if (i + 1 < chart.Notes.Count)
                {
                    GeneratedNote next = chart.Notes[i + 1];
                    double gap = next.TimeMs - curr.TimeMs;
                    if (gap >= 20.0)
                    {
                        byte altCol = (byte)((curr.Column + 1) % chart.KeyCount);
                        denseNotes.Add(new GeneratedNote(altCol, curr.TimeMs + gap * 0.5, 0.0, "tap"));
                    }
                }
            }

            GeneratedChart dense = chart with { Notes = denseNotes };
            VsrgDifficultyBreakdown baseRes = Calc.CalculateBreakdown(chart.ToDifficulty(), 1.0);
            VsrgDifficultyBreakdown denseRes = Calc.CalculateBreakdown(dense.ToDifficulty(), 1.0);

            if (denseRes.Overall + Tolerance < baseRes.Overall)
                return $"Alternating insertion lowered Overall: {baseRes.Overall:G17} -> {denseRes.Overall:G17}";
            if (denseRes.Skillsets.Stream + Tolerance < baseRes.Skillsets.Stream)
                return $"Alternating insertion lowered Stream: {baseRes.Skillsets.Stream:G17} -> {denseRes.Skillsets.Stream:G17}";
            if (denseRes.PeakNps + Tolerance < baseRes.PeakNps)
                return $"Alternating insertion lowered PeakNps: {baseRes.PeakNps:G17} -> {denseRes.PeakNps:G17}";
            return null;
        }

        private static string? CheckMirrorSymmetry(GeneratedChart chart)
        {
            BeatmapDifficulty orig = chart.ToDifficulty();
            BeatmapDifficulty mirrored = MirrorDifficulty(orig);
            VsrgDifficultyBreakdown a = Calc.CalculateBreakdown(orig, 1.0);
            VsrgDifficultyBreakdown b = Calc.CalculateBreakdown(mirrored, 1.0);
            return ValidateBreakdownsClose(a, b, MirrorTolerance, $"mirror K={chart.KeyCount} mask=0x{chart.ScratchMask:X}");
        }

        private static string? ValidateFiniteNonNegative(VsrgDifficultyBreakdown b, string label)
        {
            if (!double.IsFinite(b.Overall) || b.Overall < 0.0) return $"{label}: non-finite Overall={b.Overall:G17}";
            if (!double.IsFinite(b.AverageNps) || b.AverageNps < 0.0) return $"{label}: non-finite AverageNps={b.AverageNps:G17}";
            if (!double.IsFinite(b.PeakNps) || b.PeakNps < 0.0) return $"{label}: non-finite PeakNps={b.PeakNps:G17}";
            for (int s = 0; s < SkillsetRatings.Count; s++)
            {
                double v = b.Skillsets[(SkillsetId)s];
                if (!double.IsFinite(v) || v < 0.0)
                    return $"{label}: non-finite {(SkillsetId)s}={v:G17}";
            }
            return null;
        }

        private static string? ValidateMonotonicStep(VsrgDifficultyBreakdown prev, VsrgDifficultyBreakdown curr)
        {
            if (curr.Overall + Tolerance < prev.Overall)
                return $"Overall regressed from rate {prev.Rate} ({prev.Overall:G17}) to {curr.Rate} ({curr.Overall:G17})";
            if (curr.AverageNps + Tolerance < prev.AverageNps)
                return $"AverageNps regressed from rate {prev.Rate} ({prev.AverageNps:G17}) to {curr.Rate} ({curr.AverageNps:G17})";
            if (curr.PeakNps + Tolerance < prev.PeakNps)
                return $"PeakNps regressed from rate {prev.Rate} ({prev.PeakNps:G17}) to {curr.Rate} ({curr.PeakNps:G17})";

            for (int s = 0; s < SkillsetRatings.Count; s++)
            {
                var id = (SkillsetId)s;
                if (curr.Skillsets[id] + Tolerance < prev.Skillsets[id])
                    return $"{id} regressed from rate {prev.Rate} ({prev.Skillsets[id]:G17}) to {curr.Rate} ({curr.Skillsets[id]:G17})";
            }
            return null;
        }

        private static string? ValidateBreakdownsClose(VsrgDifficultyBreakdown a, VsrgDifficultyBreakdown b, double eps, string label)
        {
            if (Math.Abs(a.Overall - b.Overall) > eps) return $"{label}: Overall drift {a.Overall:G17} vs {b.Overall:G17}";
            if (Math.Abs(a.AverageNps - b.AverageNps) > eps) return $"{label}: AverageNps drift {a.AverageNps:G17} vs {b.AverageNps:G17}";
            if (Math.Abs(a.PeakNps - b.PeakNps) > eps) return $"{label}: PeakNps drift {a.PeakNps:G17} vs {b.PeakNps:G17}";
            if (Math.Abs(a.HoldRatio - b.HoldRatio) > eps) return $"{label}: HoldRatio drift";
            if (Math.Abs(a.MineRatio - b.MineRatio) > eps) return $"{label}: MineRatio drift";
            if (Math.Abs(a.ChordRatio - b.ChordRatio) > eps) return $"{label}: ChordRatio drift";
            if (Math.Abs(a.ScratchRatio - b.ScratchRatio) > eps) return $"{label}: ScratchRatio drift";

            for (int s = 0; s < SkillsetRatings.Count; s++)
            {
                var id = (SkillsetId)s;
                if (Math.Abs(a.Skillsets[id] - b.Skillsets[id]) > eps)
                    return $"{label}: {id} drift {a.Skillsets[id]:G17} vs {b.Skillsets[id]:G17}";
            }
            return null;
        }

        private static void AssertAllFiniteNonNegative(VsrgDifficultyBreakdown b)
        {
            string? err = ValidateFiniteNonNegative(b, "breakdown");
            Assert.That(err, Is.Null, err ?? "");
        }

        private static void AssertBreakdownsClose(VsrgDifficultyBreakdown a, VsrgDifficultyBreakdown b, double eps, string label)
        {
            string? err = ValidateBreakdownsClose(a, b, eps, label);
            Assert.That(err, Is.Null, err ?? "");
        }

        private static (int KeyCount, ulong ScratchMask) ChooseKeymode(Random rng, int index)
        {
            // Cover all 1K..18K explicitly, plus weighted 4K, 6K, 7K, 7K+1, 5K+1, and arbitrary asymmetric masks.
            int slot = index % 26;
            if (slot < 18)
            {
                int k = slot + 1;
                ulong mask = (index / 26) % 3 == 0 ? 0UL : RandomScratchMask(rng, k);
                return (k, mask);
            }

            return slot switch
            {
                18 => (4, 0UL),
                19 => (6, 0UL),
                20 => (7, 0UL),
                21 => (8, 1UL << 0),
                22 => (8, 1UL << 7),
                23 => (6, 1UL << 0),
                24 => (6, 1UL << 5),
                _ => (rng.Next(2, 19), RandomScratchMask(rng, 18))
            };
        }

        private static ulong RandomScratchMask(Random rng, int keyCount)
        {
            ulong valid = (1UL << keyCount) - 1UL;
            int mode = rng.Next(5);
            return mode switch
            {
                0 => 1UL << 0,
                1 => 1UL << (keyCount - 1),
                2 => (1UL << 0) | (1UL << (keyCount - 1)),
                3 => 1UL << rng.Next(keyCount),
                _ => (((ulong)rng.Next() << 1) ^ (ulong)rng.Next()) & valid
            };
        }

        private static GeneratedChart GenerateSeededChart(int seed, int index, ulong? forceScratchMask = null)
        {
            var rng = new Random(seed);
            var (keyCount, chosenMask) = ChooseKeymode(rng, index);
            ulong validMask = (1UL << keyCount) - 1UL;
            ulong scratchMask = (forceScratchMask ?? chosenMask) & validMask;

            int rows = 15 + rng.Next(120);
            var notes = new List<GeneratedNote>(rows * 2);
            double t = rng.Next(0, 500);

            for (int r = 0; r < rows; r++)
            {
                t += 35.0 + rng.NextDouble() * 210.0;
                int chordMax = Math.Min(keyCount, 4);
                int chordSize = 1 + (rng.Next(100) < 35 ? rng.Next(1, chordMax) : 0);
                uint used = 0U;

                for (int c = 0; c < chordSize; c++)
                {
                    int col = rng.Next(keyCount);
                    if (((used >> col) & 1U) != 0U) continue;
                    used |= 1U << col;

                    int kindRoll = rng.Next(100);
                    if (kindRoll < 78)
                        notes.Add(new GeneratedNote((byte)col, t, 0.0, "tap"));
                    else if (kindRoll < 94)
                        notes.Add(new GeneratedNote((byte)col, t, 60.0 + rng.Next(360), "hold"));
                    else
                        notes.Add(new GeneratedNote((byte)col, t, 0.0, "mine"));
                }
            }

            return new GeneratedChart(seed, keyCount, scratchMask, notes);
        }

        private static GeneratedChart GenerateSustainedDensityChart(int seed, int index)
        {
            var rng = new Random(seed);
            var (keyCount, chosenMask) = ChooseKeymode(rng, index);
            ulong validMask = (1UL << keyCount) - 1UL;
            ulong scratchMask = chosenMask & validMask;

            int rows = 140 + rng.Next(80);
            var notes = new List<GeneratedNote>(rows * 2);
            double t = 0.0;

            for (int r = 0; r < rows; r++)
            {
                t += 85.0 + rng.NextDouble() * 130.0;
                byte col = (byte)rng.Next(keyCount);
                notes.Add(new GeneratedNote(col, t, 0.0, "tap"));

                if (keyCount >= 2 && rng.Next(100) < 30)
                {
                    byte col2 = (byte)((col + 1 + rng.Next(keyCount - 1)) % keyCount);
                    notes.Add(new GeneratedNote(col2, t, 0.0, "tap"));
                }
            }

            return new GeneratedChart(seed, keyCount, scratchMask, notes);
        }

        private static GeneratedChart GenerateStreamInsertionChart(int seed, int index)
        {
            var rng = new Random(seed);
            var (keyCount, _) = ChooseKeymode(rng, index);
            int rows = 80 + rng.Next(60);
            var notes = new List<GeneratedNote>(rows);
            double t = 0.0;
            int prevCol = -1;

            for (int r = 0; r < rows; r++)
            {
                t += 120.0 + rng.NextDouble() * 140.0;
                int col = keyCount == 1 ? 0 : (prevCol + 1 + rng.Next(keyCount - 1)) % keyCount;
                notes.Add(new GeneratedNote((byte)col, t, 0.0, "tap"));
                prevCol = col;
            }

            return new GeneratedChart(seed, keyCount, 0UL, notes);
        }

        private static GeneratedChart GenerateScratchActiveChart(int seed, int index)
        {
            var rng = new Random(seed);
            var (keyCount, chosenMask) = ChooseKeymode(rng, index);
            ulong validMask = (1UL << keyCount) - 1UL;
            ulong scratchMask = chosenMask & validMask;
            if (scratchMask == 0UL)
                scratchMask = 1UL << rng.Next(keyCount);

            var scratchCols = new List<byte>();
            for (int c = 0; c < keyCount; c++)
            {
                if (((scratchMask >> c) & 1UL) != 0UL)
                    scratchCols.Add((byte)c);
            }

            GeneratedChart baseChart = GenerateSeededChart(seed, index, forceScratchMask: scratchMask);
            var notes = new List<GeneratedNote>(baseChart.Notes);
            if (!HasScratchPlayableNote(baseChart))
            {
                byte sc = scratchCols[rng.Next(scratchCols.Count)];
                notes.Add(new GeneratedNote(sc, 250.0, 0.0, "tap"));
            }

            return baseChart with { Notes = notes };
        }

        private static bool HasScratchPlayableNote(GeneratedChart chart)
        {
            for (int i = 0; i < chart.Notes.Count; i++)
            {
                GeneratedNote n = chart.Notes[i];
                if (n.TypeString == "mine") continue;
                int c = n.Column % chart.KeyCount;
                if (((chart.ScratchMask >> c) & 1UL) != 0UL)
                    return true;
            }
            return false;
        }

        private static BeatmapDifficulty BuildScratchScenario(
            int keyCount,
            bool leftEdge,
            int rows,
            double stepMs,
            int scratchEvery,
            bool sameHandNormal,
            Random rng)
        {
            ulong scratchMask = leftEdge ? (1UL << 0) : (1UL << (keyCount - 1));
            var profile = HandFingerProfile.Create(keyCount, scratchMask);
            HandSide targetHand = leftEdge
                ? (sameHandNormal ? HandSide.Left : HandSide.Right)
                : (sameHandNormal ? HandSide.Right : HandSide.Left);

            var normalCols = new List<byte>();
            for (int c = 0; c < keyCount; c++)
            {
                if (!profile[c].IsScratch && profile[c].Hand == targetHand)
                    normalCols.Add((byte)c);
            }

            byte scratchCol = leftEdge ? (byte)0 : (byte)(keyCount - 1);
            var notes = new List<HitNote>(rows * 2);
            for (int r = 0; r < rows; r++)
            {
                double t = r * stepMs;
                byte normalCol = normalCols[rng.Next(normalCols.Count)];
                notes.Add(new HitNote { Column = normalCol, Time = TimeSpan.FromMilliseconds(t), TypeString = "tap" });
                if (r % scratchEvery == 0)
                    notes.Add(new HitNote { Column = scratchCol, Time = TimeSpan.FromMilliseconds(t), TypeString = "tap" });
            }

            return new BeatmapDifficulty
            {
                Mode = GameMode.Vsrg,
                KeyCount = keyCount,
                ScratchMask = scratchMask,
                Notes = notes
            };
        }

        private static BeatmapDifficulty BuildDense7k1Chart(int targetPlayableNotes)
        {
            var notes = new List<HitNote>(targetPlayableNotes + 500);
            int playable = 0;
            double t = 0.0;
            int row = 0;

            while (playable < targetPlayableNotes)
            {
                t += (row % 3 == 0) ? 55.0 : ((row % 3 == 1) ? 75.0 : 65.0);
                byte c1 = (byte)(1 + (row % 7));
                bool isHold = row % 11 == 0;
                notes.Add(new HitNote
                {
                    Column = c1,
                    Time = TimeSpan.FromMilliseconds(t),
                    TypeString = isHold ? "hold" : "tap",
                    Duration = isHold ? TimeSpan.FromMilliseconds(180.0) : null
                });
                playable++;

                if (row % 2 == 0 && playable < targetPlayableNotes)
                {
                    notes.Add(new HitNote { Column = (byte)(1 + ((row + 3) % 7)), Time = TimeSpan.FromMilliseconds(t), TypeString = "tap" });
                    playable++;
                }

                if (row % 3 == 0 && playable < targetPlayableNotes)
                {
                    notes.Add(new HitNote { Column = 0, Time = TimeSpan.FromMilliseconds(t), TypeString = "tap" });
                    playable++;
                }

                if (row % 19 == 0)
                    notes.Add(new HitNote { Column = (byte)(1 + ((row + 5) % 7)), Time = TimeSpan.FromMilliseconds(t + 25.0), TypeString = "mine" });

                row++;
            }

            return new BeatmapDifficulty
            {
                Mode = GameMode.Vsrg,
                KeyCount = 8,
                ScratchMask = 1UL << 0,
                Notes = notes
            };
        }

        private static BeatmapDifficulty BuildLoadedVsrgDiff(BeatmapSet parent, string name, int keyCount, ulong scratchMask, int rows)
        {
            var notes = new List<HitNote>(rows * 2);
            for (int i = 0; i < rows; i++)
            {
                double t = i * 95.0;
                notes.Add(new HitNote { Column = (byte)(i % keyCount), Time = TimeSpan.FromMilliseconds(t), TypeString = "tap" });
                if (i % 3 == 0)
                    notes.Add(new HitNote { Column = 0, Time = TimeSpan.FromMilliseconds(t), TypeString = "tap" });
            }

            return new BeatmapDifficulty
            {
                DiffId = name.ToLowerInvariant().Replace(' ', '-'),
                Name = name,
                EntryName = name.ToLowerInvariant().Replace(' ', '-') + ".ortm.json",
                Mode = GameMode.Vsrg,
                KeyCount = keyCount,
                ScratchMask = scratchMask,
                ParentSet = parent,
                Notes = notes
            };
        }

        private static BeatmapDifficulty MirrorDifficulty(BeatmapDifficulty source)
        {
            int k = source.KeyCount;
            var mirrored = new List<HitNote>(source.Notes.Count);
            for (int i = 0; i < source.Notes.Count; i++)
            {
                HitNote n = source.Notes[i];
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

        private static GeneratedChart ShrinkChart(GeneratedChart failing, Func<GeneratedChart, bool> stillFails)
        {
            GeneratedChart current = failing;
            int chunkSize = Math.Max(1, current.Notes.Count / 2);

            while (chunkSize >= 1 && current.Notes.Count > 1)
            {
                bool shrunkAny = false;
                for (int start = 0; start < current.Notes.Count; start += chunkSize)
                {
                    int end = Math.Min(current.Notes.Count, start + chunkSize);
                    if (end - start == current.Notes.Count) continue;

                    var candidateNotes = new List<GeneratedNote>(current.Notes.Count - (end - start));
                    for (int i = 0; i < start; i++) candidateNotes.Add(current.Notes[i]);
                    for (int i = end; i < current.Notes.Count; i++) candidateNotes.Add(current.Notes[i]);

                    GeneratedChart candidate = current with { Notes = candidateNotes };
                    if (stillFails(candidate))
                    {
                        current = candidate;
                        shrunkAny = true;
                        break;
                    }
                }

                if (!shrunkAny)
                    chunkSize /= 2;
            }

            return current;
        }

        private static string FormatCounterexample(string property, GeneratedChart chart, string reason)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"COUNTEREXAMPLE [{property}]: {reason}");
            sb.AppendLine($"seed={chart.Seed}, keyCount={chart.KeyCount}, scratchMask=0x{chart.ScratchMask:X}, notes={chart.Notes.Count}");
            int show = Math.Min(chart.Notes.Count, 24);
            for (int i = 0; i < show; i++)
            {
                GeneratedNote n = chart.Notes[i];
                sb.AppendLine(CultureInfo.InvariantCulture, $"  [{i}] col={n.Column} t={n.TimeMs:F3}ms dur={n.DurationMs:F3}ms type={n.TypeString}");
            }
            if (chart.Notes.Count > show)
                sb.AppendLine($"  ... ({chart.Notes.Count - show} more notes omitted)");
            return sb.ToString();
        }

        private static double NextSkillsetValue(Random rng, int variant) => (variant % 7) switch
        {
            0 => 0.0,
            1 => double.Epsilon,
            2 => rng.NextDouble() * 45.0,
            3 => Math.Round(rng.NextDouble() * 30.0, 4),
            4 => 1e-9 + rng.NextDouble() * 1e-6,
            5 => 1e12 * rng.NextDouble(),
            _ => rng.Next(0, 100) + rng.NextDouble()
        };

        private static void WaitUntilCacheIdle(RatingCache cache)
        {
            HangGuard.Until(() => !cache.Busy, "RatingCache to become idle");
        }

        private static long ScalarLong(SqliteConnection connection, string sql)
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = sql;
            return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
    }
}
