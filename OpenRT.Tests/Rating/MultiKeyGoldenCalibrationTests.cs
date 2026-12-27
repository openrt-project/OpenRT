using System;
using System.Collections.Generic;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Rating;

namespace OpenRT.Tests.Rating
{
    [TestFixture]
    public class MultiKeyGoldenCalibrationTests
    {
        private static readonly MultiKeyRatingCalculator Calc = MultiKeyRatingCalculator.Instance;

        [Test]
        public void FourKeyStreamDominatesAndScalesWithBpmInCalibratedBand()
        {
            var slow120 = Build4kStream(bpm: 120.0, durationSec: 30.0);
            var mid180 = Build4kStream(bpm: 180.0, durationSec: 30.0);
            var fast220 = Build4kStream(bpm: 220.0, durationSec: 30.0);

            var r120 = Calc.CalculateBreakdown(slow120, 1.0);
            var r180 = Calc.CalculateBreakdown(mid180, 1.0);
            var r220 = Calc.CalculateBreakdown(fast220, 1.0);

            Log("4K Stream 120", r120);
            Log("4K Stream 180", r180);
            Log("4K Stream 220", r220);

            Assert.That(r120.Skillsets.DominantSkillset, Is.EqualTo(SkillsetId.Stream));
            Assert.That(r180.Skillsets.DominantSkillset, Is.EqualTo(SkillsetId.Stream));
            Assert.That(r220.Skillsets.DominantSkillset, Is.EqualTo(SkillsetId.Stream));

            Assert.That(r120.Overall, Is.InRange(10.0, 17.5));
            Assert.That(r180.Overall, Is.InRange(16.0, 25.0));
            Assert.That(r220.Overall, Is.InRange(20.0, 31.0));
            Assert.That(r180.Overall, Is.GreaterThan(r120.Overall + 4.0));
            Assert.That(r220.Overall, Is.GreaterThan(r180.Overall + 3.0));

            // Pure single stream should have zero jumpstream, handstream, chordjack, and scratch.
            Assert.That(r180.Skillsets.Jumpstream, Is.EqualTo(0.0));
            Assert.That(r180.Skillsets.Handstream, Is.EqualTo(0.0));
            Assert.That(r180.Skillsets.Chordjack, Is.EqualTo(0.0));
            Assert.That(r180.Skillsets.Scratch, Is.EqualTo(0.0));
        }

        [Test]
        public void FourKeyJumpstreamHandstreamJackChordjackAndTechRankTheirDominantSkillset()
        {
            var js = Calc.CalculateBreakdown(Build4kJumpstream(bpm: 175.0, durationSec: 30.0), 1.0);
            var hs = Calc.CalculateBreakdown(Build4kHandstream(bpm: 165.0, durationSec: 30.0), 1.0);
            var jack = Calc.CalculateBreakdown(Build4kJack(bpm: 145.0, durationSec: 25.0), 1.0);
            var cj = Calc.CalculateBreakdown(Build4kChordjack(bpm: 150.0, durationSec: 25.0), 1.0);
            var tech = Calc.CalculateBreakdown(Build4kTechHoldMine(bpm: 160.0, durationSec: 30.0), 1.0);
            var plainStream = Calc.CalculateBreakdown(Build4kStream(bpm: 160.0, durationSec: 30.0), 1.0);

            Log("4K Jumpstream 175", js);
            Log("4K Handstream 165", hs);
            Log("4K Jack 145", jack);
            Log("4K Chordjack 150", cj);
            Log("4K Tech/Hold/Mine 160", tech);

            Assert.That(js.Skillsets.DominantSkillset, Is.EqualTo(SkillsetId.Jumpstream));
            Assert.That(hs.Skillsets.DominantSkillset, Is.EqualTo(SkillsetId.Handstream));
            Assert.That(jack.Skillsets.DominantSkillset, Is.EqualTo(SkillsetId.JackSpeed));
            Assert.That(cj.Skillsets.DominantSkillset, Is.EqualTo(SkillsetId.Chordjack));
            Assert.That(tech.Skillsets.DominantSkillset, Is.EqualTo(SkillsetId.Technical));

            Assert.That(js.Overall, Is.InRange(18.0, 32.0));
            Assert.That(hs.Overall, Is.InRange(18.0, 33.0));
            Assert.That(jack.Overall, Is.InRange(16.0, 32.0));
            Assert.That(cj.Overall, Is.InRange(14.0, 30.0));
            Assert.That(tech.Overall, Is.InRange(15.0, 34.0));

            Assert.That(tech.Skillsets.Technical, Is.GreaterThan(plainStream.Skillsets.Technical + 12.0));
            Assert.That(jack.Skillsets.Chordjack, Is.EqualTo(0.0));
            Assert.That(js.Skillsets.Handstream, Is.EqualTo(0.0));
        }

        [Test]
        public void StaminaSeparatesSustainedEnduranceStreamsFromShortBursts()
        {
            var shortBurst = Calc.CalculateBreakdown(Build4kStream(bpm: 180.0, durationSec: 4.0), 1.0);
            var marathon = Calc.CalculateBreakdown(Build4kStream(bpm: 180.0, durationSec: 90.0), 1.0);

            Log("4K Short Burst 4s", shortBurst);
            Log("4K Marathon 90s", marathon);

            Assert.That(marathon.Skillsets.Stamina, Is.GreaterThan(shortBurst.Skillsets.Stamina * 2.0));
            double burstRatio = shortBurst.Skillsets.Stamina / shortBurst.Skillsets.Stream;
            double marathonRatio = marathon.Skillsets.Stamina / marathon.Skillsets.Stream;
            Assert.That(marathonRatio, Is.GreaterThan(burstRatio + 0.25));
        }

        [Test]
        public void SixKeySevenKeyAndWideFallbackProduceCalibratedNonScratchRatings()
        {
            var r6 = Calc.CalculateBreakdown(BuildMultiKeyStream(keyCount: 6, bpm: 165.0, durationSec: 30.0), 1.0);
            var r7NoThumb = Calc.CalculateBreakdown(BuildSevenKeyStream(bpm: 165.0, durationSec: 30.0, useCenterThumb: false), 1.0);
            var r7Thumb = Calc.CalculateBreakdown(BuildSevenKeyStream(bpm: 165.0, durationSec: 30.0, useCenterThumb: true), 1.0);
            var r10 = Calc.CalculateBreakdown(BuildMultiKeyStream(keyCount: 10, bpm: 150.0, durationSec: 30.0), 1.0);
            var r12 = Calc.CalculateBreakdown(BuildMultiKeyStream(keyCount: 12, bpm: 150.0, durationSec: 30.0), 1.0);

            Log("6K Stream 165", r6);
            Log("7K Stream 165 (no thumb)", r7NoThumb);
            Log("7K Stream 165 (thumb)", r7Thumb);
            Log("10K Stream 150", r10);
            Log("12K Stream 150", r12);

            Assert.That(r6.Overall, Is.InRange(14.0, 27.0));
            Assert.That(r7Thumb.Overall, Is.InRange(15.0, 29.0));
            Assert.That(r10.Overall, Is.InRange(14.0, 30.0));
            Assert.That(r12.Overall, Is.InRange(15.0, 32.0));

            Assert.That(r6.Skillsets.Scratch, Is.EqualTo(0.0));
            Assert.That(r7Thumb.Skillsets.Scratch, Is.EqualTo(0.0));
            Assert.That(r10.Skillsets.Scratch, Is.EqualTo(0.0));
            Assert.That(r12.Skillsets.Scratch, Is.EqualTo(0.0));

            // 7K center thumb crossovers measurably raise Technical over thumb-free 7K.
            Assert.That(r7Thumb.Skillsets.Technical, Is.GreaterThan(r7NoThumb.Skillsets.Technical + 3.0));
            Assert.That(r12.Overall, Is.GreaterThan(r10.Overall));
        }

        [Test]
        public void SevenKeyPlusOneScratchDetectsScratchLaneContentionAndNonZeroColumnMask()
        {
            var nonScratch8k = Build7k1ScratchChart(scratchMask: 0UL, scratchCol: 0, sameHandContention: true);
            var lowContention = Build7k1ScratchChart(scratchMask: 1UL << 0, scratchCol: 0, sameHandContention: false);
            var highContentionLeft = Build7k1ScratchChart(scratchMask: 1UL << 0, scratchCol: 0, sameHandContention: true);
            var highContentionRight = Build7k1ScratchChart(scratchMask: 1UL << 7, scratchCol: 7, sameHandContention: true);

            var rNonScratch = Calc.CalculateBreakdown(nonScratch8k, 1.0);
            var rLow = Calc.CalculateBreakdown(lowContention, 1.0);
            var rHighLeft = Calc.CalculateBreakdown(highContentionLeft, 1.0);
            var rHighRight = Calc.CalculateBreakdown(highContentionRight, 1.0);

            Log("8K Non-Scratch", rNonScratch);
            Log("7K+1 Low Contention", rLow);
            Log("7K+1 High Contention (col 0)", rHighLeft);
            Log("7K+1 High Contention (col 7)", rHighRight);

            Assert.That(rNonScratch.Skillsets.Scratch, Is.EqualTo(0.0));
            Assert.That(rLow.Skillsets.Scratch, Is.GreaterThan(10.0));
            Assert.That(rHighLeft.Skillsets.Scratch, Is.GreaterThan(rLow.Skillsets.Scratch + 4.0));
            Assert.That(rHighLeft.Skillsets.DominantSkillset, Is.EqualTo(SkillsetId.Scratch));
            Assert.That(rHighRight.Skillsets.DominantSkillset, Is.EqualTo(SkillsetId.Scratch));
            Assert.That(rHighLeft.Overall, Is.InRange(15.0, 34.0));
            Assert.That(rHighRight.Skillsets.Scratch, Is.EqualTo(rHighLeft.Skillsets.Scratch).Within(1e-12));
        }

        [Test]
        public void PerformanceRatingScalesMonotonicallyAcrossRateAndAccuracy()
        {
            var chart = Build4kJumpstream(bpm: 175.0, durationSec: 30.0);
            var b10 = Calc.CalculateBreakdown(chart, 1.0);
            var b12 = Calc.CalculateBreakdown(chart, 1.2);

            var p85 = VsrgPerformanceCalculator.Calculate(b10, 85.0);
            var p93 = VsrgPerformanceCalculator.Calculate(b10, 93.0);
            var p98 = VsrgPerformanceCalculator.Calculate(b10, 98.0);
            var p100 = VsrgPerformanceCalculator.Calculate(b10, 100.0);
            var p93Fast = VsrgPerformanceCalculator.Calculate(b12, 93.0);

            Assert.That(p85.Overall, Is.LessThan(p93.Overall));
            Assert.That(p93.Overall, Is.EqualTo(b10.Overall).Within(1e-12));
            Assert.That(p98.Overall, Is.GreaterThan(p93.Overall));
            Assert.That(p100.Overall, Is.EqualTo(b10.Overall * 1.25).Within(1e-12));
            Assert.That(p93Fast.Overall, Is.GreaterThan(p93.Overall));
        }

        private static void Log(string name, VsrgDifficultyBreakdown b)
        {
            var s = b.Skillsets;
            TestContext.Progress.WriteLine(
                $"[CAL] {name,-28} Overall={b.Overall:F2} Dom={s.DominantSkillset,-10} " +
                $"St={s.Stream:F2} Js={s.Jumpstream:F2} Hs={s.Handstream:F2} Sm={s.Stamina:F2} " +
                $"Jk={s.JackSpeed:F2} Cj={s.Chordjack:F2} Tc={s.Technical:F2} Sc={s.Scratch:F2}");
        }

        private static BeatmapDifficulty Build4kStream(double bpm, double durationSec)
        {
            double stepMs = 60_000.0 / (bpm * 4.0);
            int rows = (int)(durationSec * 1000.0 / stepMs);
            byte[] pattern = { 0, 1, 2, 3, 2, 1, 0, 2, 1, 3, 2, 0 };
            var notes = new List<HitNote>(rows);
            for (int i = 0; i < rows; i++)
                notes.Add(Tap(pattern[i % pattern.Length], i * stepMs));
            return new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = 4, Notes = notes };
        }

        private static BeatmapDifficulty Build4kJumpstream(double bpm, double durationSec)
        {
            double stepMs = 60_000.0 / (bpm * 4.0);
            int rows = (int)(durationSec * 1000.0 / stepMs);
            var notes = new List<HitNote>(rows * 2);
            for (int i = 0; i < rows; i++)
            {
                double t = i * stepMs;
                int phase = i % 4;
                if (phase == 0)
                {
                    bool flip = ((i / 4) & 1) == 1;
                    notes.Add(Tap(flip ? (byte)0 : (byte)1, t));
                    notes.Add(Tap(flip ? (byte)2 : (byte)3, t));
                }
                else
                {
                    byte col = (byte)((phase + (i / 4)) % 4);
                    notes.Add(Tap(col, t));
                }
            }
            return new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = 4, Notes = notes };
        }

        private static BeatmapDifficulty Build4kHandstream(double bpm, double durationSec)
        {
            double stepMs = 60_000.0 / (bpm * 4.0);
            int rows = (int)(durationSec * 1000.0 / stepMs);
            var notes = new List<HitNote>(rows * 2);
            for (int i = 0; i < rows; i++)
            {
                double t = i * stepMs;
                int phase = i % 4;
                if (phase == 0)
                {
                    byte omit = (byte)((i / 4) % 4);
                    for (byte c = 0; c < 4; c++)
                        if (c != omit) notes.Add(Tap(c, t));
                }
                else
                {
                    byte col = (byte)((phase + (i / 4)) % 4);
                    notes.Add(Tap(col, t));
                }
            }
            return new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = 4, Notes = notes };
        }

        private static BeatmapDifficulty Build4kJack(double bpm, double durationSec)
        {
            double stepMs = 60_000.0 / (bpm * 4.0);
            int rows = (int)(durationSec * 1000.0 / stepMs);
            byte[] blocks = { 0, 3, 1, 2 };
            var notes = new List<HitNote>(rows);
            for (int i = 0; i < rows; i++)
            {
                byte col = blocks[(i / 4) % blocks.Length];
                notes.Add(Tap(col, i * stepMs));
            }
            return new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = 4, Notes = notes };
        }

        private static BeatmapDifficulty Build4kChordjack(double bpm, double durationSec)
        {
            double stepMs = 60_000.0 / (bpm * 2.0);
            int rows = (int)(durationSec * 1000.0 / stepMs);
            byte[][] chords =
            {
                new byte[] { 0, 2 },
                new byte[] { 0, 1, 3 },
                new byte[] { 1, 3 },
                new byte[] { 0, 2, 3 }
            };
            var notes = new List<HitNote>(rows * 3);
            for (int i = 0; i < rows; i++)
            {
                foreach (byte c in chords[i % chords.Length])
                    notes.Add(Tap(c, i * stepMs));
            }
            return new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = 4, Notes = notes };
        }

        private static BeatmapDifficulty Build4kTechHoldMine(double bpm, double durationSec)
        {
            double beatMs = 60_000.0 / bpm;
            double[] offsets = { 0.0, 0.18, 0.50, 0.68, 0.90 };
            var notes = new List<HitNote>();
            int beats = (int)(durationSec * 1000.0 / beatMs);
            for (int b = 0; b < beats; b++)
            {
                double baseT = b * beatMs;
                byte anchor = (byte)(b % 2 == 0 ? 0 : 3);
                byte holdCol = (byte)(b % 2 == 0 ? 3 : 0);
                notes.Add(Hold(holdCol, baseT, beatMs * 0.72));
                notes.Add(Tap(anchor, baseT + offsets[1] * beatMs));
                notes.Add(Tap((byte)(b % 2 == 0 ? 1 : 2), baseT + offsets[2] * beatMs));
                notes.Add(Tap(anchor, baseT + offsets[3] * beatMs));
                notes.Add(Tap((byte)(b % 2 == 0 ? 2 : 1), baseT + offsets[4] * beatMs));
                notes.Add(Mine((byte)(b % 2 == 0 ? 2 : 1), baseT + 0.35 * beatMs));
            }
            return new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = 4, Notes = notes };
        }

        private static BeatmapDifficulty BuildMultiKeyStream(int keyCount, double bpm, double durationSec)
        {
            double stepMs = 60_000.0 / (bpm * 4.0);
            int rows = (int)(durationSec * 1000.0 / stepMs);
            var notes = new List<HitNote>(rows);
            for (int i = 0; i < rows; i++)
                notes.Add(Tap((byte)(i % keyCount), i * stepMs));
            return new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = keyCount, Notes = notes };
        }

        private static BeatmapDifficulty BuildSevenKeyStream(double bpm, double durationSec, bool useCenterThumb)
        {
            double stepMs = 60_000.0 / (bpm * 4.0);
            int rows = (int)(durationSec * 1000.0 / stepMs);
            byte[] pattern = useCenterThumb
                ? new byte[] { 0, 1, 2, 3, 4, 5, 6, 3, 2, 4, 3, 1 }
                : new byte[] { 0, 1, 2, 4, 5, 6, 5, 4, 2, 1, 0, 6 };
            var notes = new List<HitNote>(rows);
            for (int i = 0; i < rows; i++)
                notes.Add(Tap(pattern[i % pattern.Length], i * stepMs));
            return new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = 7, Notes = notes };
        }

        private static BeatmapDifficulty Build7k1ScratchChart(ulong scratchMask, byte scratchCol, bool sameHandContention)
        {
            const double stepMs = 110.0;
            const int rows = 260;
            bool mirror = scratchCol == 7;
            byte Map(byte c) => mirror ? (byte)(7 - c) : c;

            byte[] normalCols = sameHandContention ? new byte[] { 1, 2, 3 } : new byte[] { 5, 6, 7 };
            var notes = new List<HitNote>(rows * 2);
            for (int i = 0; i < rows; i++)
            {
                double t = i * stepMs;
                if (i % 2 == 0)
                    notes.Add(Tap(Map(0), t));
                notes.Add(Tap(Map(normalCols[i % normalCols.Length]), t + (i % 2 == 0 ? 0.0 : 0.0)));
                if (i % 4 == 0)
                    notes.Add(Tap(Map(normalCols[(i + 1) % normalCols.Length]), t + 55.0));
            }
            return new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = 8, ScratchMask = scratchMask, TwoHalves = scratchMask == 0UL, Notes = notes };
        }

        private static HitNote Tap(byte col, double ms) =>
            new() { Column = col, Time = TimeSpan.FromMilliseconds(ms), TypeString = "tap" };

        private static HitNote Hold(byte col, double ms, double durationMs) =>
            new() { Column = col, Time = TimeSpan.FromMilliseconds(ms), Duration = TimeSpan.FromMilliseconds(durationMs), TypeString = "hold" };

        private static HitNote Mine(byte col, double ms) =>
            new() { Column = col, Time = TimeSpan.FromMilliseconds(ms), TypeString = "mine" };
    }
}
