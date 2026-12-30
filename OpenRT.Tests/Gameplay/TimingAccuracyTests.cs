using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Timing;

namespace OpenRT.Tests.Gameplay
{
    [TestFixture]
    public class TimingAccuracyTests
    {
        private sealed class SilentSamples : ISamplePlayer
        {
            public void PlaySample(string sampleName, float volume = 1f) { }
        }

        [Test]
        public void CurveLandmarksAtStandardTimingScaleMatchSpecification()
        {
            Assert.That(TimingAccuracy.HitPoints(0.0, 1.0), Is.EqualTo(2.0));
            Assert.That(TimingAccuracy.HitPoints(5.0, 1.0), Is.EqualTo(2.0));
            Assert.That(TimingAccuracy.HitPoints(65.0, 1.0), Is.EqualTo(0.0).Within(1e-12));
            Assert.That(TimingAccuracy.HitPoints(180.0, 1.0), Is.EqualTo(-5.5).Within(1e-12));
            Assert.That(TimingAccuracy.HitPoints(220.0, 1.0), Is.EqualTo(-5.5));
            Assert.That(TimingAccuracy.HitPoints(-0.001, 1.0), Is.EqualTo(-5.5));
            Assert.That(TimingAccuracy.HitPoints(double.NaN, 1.0), Is.EqualTo(-5.5));
            Assert.That(TimingAccuracy.HitPoints(double.PositiveInfinity, 1.0), Is.EqualTo(-5.5));
            Assert.That(TimingAccuracy.HitPoints(10.0, double.NaN), Is.EqualTo(-5.5));
            Assert.That(TimingAccuracy.HitPointsFromTicks(long.MinValue, 1000, 1.0), Is.EqualTo(-5.5));

            double midErf = 2.0 * TimingAccuracy.Erf((65.0 - 20.0) / 22.7);
            Assert.That(TimingAccuracy.HitPoints(20.0, 1.0), Is.EqualTo(midErf).Within(1e-15));
            Assert.That(TimingAccuracy.Erf(0.0), Is.EqualTo(0.0));
            Assert.That(TimingAccuracy.Erf(-1.25), Is.EqualTo(-TimingAccuracy.Erf(1.25)).Within(1e-15));
            double midBad = (122.5 - 65.0) * (-5.5) / (180.0 - 65.0);
            Assert.That(TimingAccuracy.HitPoints(122.5, 1.0), Is.EqualTo(midBad).Within(1e-15));
        }

        [TestCase(4, 1.00)]
        [TestCase(5, 0.84)]
        [TestCase(6, 0.66)]
        [TestCase(7, 0.50)]
        [TestCase(8, 0.33)]
        [TestCase(9, 0.20)]
        public void ScaleOfMatchesJudgeLevelScalesAndClampsMinimumAndInvalidRates(int level, double expectedScale)
        {
            var windows = PlayEvaluator.JudgeLevelWindowsTicks(level, 1000);
            Assert.That(TimingAccuracy.ScaleOf(windows, 1000), Is.EqualTo(expectedScale).Within(1e-12));

            var tiny = new TickJudgeWindows(0, 100, 200, 300, 400, 500);
            Assert.That(TimingAccuracy.ScaleOf(tiny, 1000), Is.EqualTo(TimingAccuracy.MinTimingScale));

            var badRateEx = Assert.Throws<ArgumentOutOfRangeException>(() => TimingAccuracy.ScaleOf(windows, 0));
            Assert.That(badRateEx!.Message, Does.Contain("ERR_TIMING_ACCURACY_INVALID_RATE"));
            var badTicksEx = Assert.Throws<ArgumentOutOfRangeException>(() => TimingAccuracy.HitPointsFromTicks(0, -1, 1.0));
            Assert.That(badTicksEx!.Message, Does.Contain("ERR_TIMING_ACCURACY_INVALID_RATE"));
        }

        [Test]
        public void TypingPointsAndAccumulatorPercentagesHandleZeroNegativeAndHalfTieRounding()
        {
            Assert.That(TimingAccuracy.TypingPoints(HitResult.Marvelous), Is.EqualTo(2.0));
            Assert.That(TimingAccuracy.TypingPoints(HitResult.Good), Is.EqualTo(1.0));
            Assert.That(TimingAccuracy.TypingPoints(HitResult.Bad), Is.EqualTo(0.0));
            Assert.That(TimingAccuracy.TypingPoints(HitResult.Miss), Is.EqualTo(-5.5));
            Assert.That(TimingAccuracy.PercentFromPoints(0.0, 0), Is.EqualTo(100.0));
            Assert.That(TimingAccuracy.AccuracyE5FromPoints(0.0, 0), Is.EqualTo(10_000_000L));
            Assert.That(TimingAccuracy.PercentFromPoints(-11.0, 2), Is.EqualTo(0.0));
            Assert.That(TimingAccuracy.AccuracyE5FromPoints(-11.0, 2), Is.EqualTo(0L));
            // earned = 1.0 over max = 256.0 => pct = 0.390625 => pct * 100_000 = 39062.5 -> 39063.
            Assert.That(TimingAccuracy.AccuracyE5FromPoints(1.0, 128), Is.EqualTo(39_063L));
        }

        [Test]
        public void LivePlayfieldMatchesTickJudgeWithZeroDriftAndPlayEvaluatorRespectsRulesetFallbacks()
        {
            const int ratePermille = 1250;
            var scores = new ScoreProcessor { OverallDifficulty = 7.0, SpeedMultiplier = 1.25 };
            using var playfield = new PlayfieldDrawable(new SkinManager("TestSkins"), new SilentSamples(), scores)
            {
                PlaybackRate = 1.25
            };

            var diff = new BeatmapDifficulty { Name = "Continuous", OverallDifficulty = 7.0 };
            diff.Notes.Add(new HitNote { Key = "A", StartTime = ChartTime.FromMilliseconds(1000), TypeString = "tap" });
            diff.Notes.Add(new HitNote { Key = "S", StartTime = ChartTime.FromMilliseconds(2000), TypeString = "tap" });
            diff.Notes.Add(new HitNote { Key = "D", StartTime = ChartTime.FromMilliseconds(3000), TypeString = "tap" });
            diff.TypingSections.Add(new TypingSection { StartTime = ChartTime.FromMilliseconds(4000), EndTime = ChartTime.FromMilliseconds(5000), Text = "abcd" });
            playfield.LoadDifficulty(diff);

            // Tap 1: subtle non-zero error; Tap 2: OD wide press (outside Bad, within Miss); Tap 3: unpressed miss; Typing: Good (3/4).
            playfield.HandleKeyDown("A", 1017.3);
            playfield.HandleKeyUp("A", 1060.0);
            playfield.HandleKeyDown("S", 2180.0);
            playfield.HandleKeyUp("S", 2220.0);
            playfield.HandleText('a', 4100.0);
            playfield.HandleText('b', 4200.0);
            playfield.HandleText('c', 4300.0);
            playfield.MissUnjudged(6000.0);

            var tickNotes = diff.Notes
                .Select(n => new TickJudgeNote(n.StartTime.Ticks, n.EffectiveEndTime.Ticks, FormatKeys.FromPlayfield(n.Key), false))
                .ToArray();
            var tickSections = diff.TypingSections
                .Select(s => new TickJudgeTypingSection(s.StartTime.Ticks, s.EndTime.Ticks, s.Text))
                .ToArray();
            var keyEvents = new[]
            {
                new TickJudgeKeyEvent(InputTiming.MillisecondsToTicks(1017.3), FormatKeys.FromPlayfield("A"), false),
                new TickJudgeKeyEvent(InputTiming.MillisecondsToTicks(1060.0), FormatKeys.FromPlayfield("A"), true),
                new TickJudgeKeyEvent(InputTiming.MillisecondsToTicks(2180.0), FormatKeys.FromPlayfield("S"), false),
                new TickJudgeKeyEvent(InputTiming.MillisecondsToTicks(2220.0), FormatKeys.FromPlayfield("S"), true)
            };
            var typingEvents = new[]
            {
                new TickJudgeTypingEvent(InputTiming.MillisecondsToTicks(4100.0), TickJudge.TypingKindChar, 'a'),
                new TickJudgeTypingEvent(InputTiming.MillisecondsToTicks(4200.0), TickJudge.TypingKindChar, 'b'),
                new TickJudgeTypingEvent(InputTiming.MillisecondsToTicks(4300.0), TickJudge.TypingKindChar, 'c')
            };

            var summary = TickJudge.Rejudge(tickNotes, tickSections, scores.TickWindows, ratePermille, 0, 0, keyEvents, typingEvents);
            Assert.That(scores.AccuracyE5, Is.EqualTo(summary.AccuracyE5));

            var openRtStored = new OrtrReplay
            {
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = new byte[32],
                GameVersion = "0.1.0",
                Ruleset = OrtrReplay.RulesetOpenRt,
                RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
                RatePermille = 1000,
                WindowsTicks = new[] { 225_000L, 450_000L, 900_000L, 1_350_000L, 1_800_000L, 1_800_000L },
                Results = new OrtrResults { Counts = new ulong[] { 2, 0, 0, 0, 0, 0 }, Score = 656, Accuracy = 9_876_543, MaxCombo = 2 }
            };
            var evalOpenRt = PlayEvaluator.Evaluate(openRtStored, "Replays/2026-08/a.ortr", new string('a', 64), 128, 100L);
            Assert.That(evalOpenRt.Accuracy, Is.EqualTo(98.76543).Within(1e-12));
            Assert.That((evalOpenRt.R7Version, evalOpenRt.R7Grade), Is.EqualTo(("", "")), "no chart, so no R7 result yet");

            var unknownFallback = new OrtrReplay
            {
                Origin = OrtrReplay.OriginOpenRt,
                GameVersion = "0.1.0",
                Ruleset = 99,
                RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
                RatePermille = 1000,
                Results = new OrtrResults { Counts = new ulong[] { 1, 0, 1, 0, 0, 0 }, Score = 500, Accuracy = 0, MaxCombo = 2 }
            };
            var evalFallback = PlayEvaluator.Evaluate(unknownFallback, "Replays/2026-08/b.ortr", new string('b', 64), 128, 100L);
            Assert.That(evalFallback.Accuracy, Is.EqualTo(ScoreProcessor.EstimateTierAccuracy(1, 0, 1, 0, 0, 0)).Within(1e-12));
        }

        [Test]
        public void PlayStoreOrdersByStandardizedJ4AccuracyMissJ4ScorePlayedScoreAndTimestampRegardlessOfFlag()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "openrt-j4-sort-" + Guid.NewGuid().ToString("N"));
            try
            {
                using var db = OpenRtDatabase.Open(tempDir);
                var store = new PlayStore(db);
                const string hash = "chart-sort";

                PlayRecord Make(string path, long score, long accE5, long j4Score, long j4AccE5, string j4Grade, int j4Miss, string utc) => new()
                {
                    ReplayPath = path,
                    ReplaySha256 = new string('1', 64),
                    ChartHash = hash,
                    PlayedAtUtc = utc,
                    Score = score,
                    Accuracy = accE5 / 100_000.0,
                    AccuracyE5 = accE5,
                    Grade = "A",
                    R7Score = j4Score,
                    R7Accuracy = j4AccE5 / 100_000.0,
                    R7AccuracyE5 = j4AccE5,
                    R7Grade = j4Grade,
                    R7Miss = j4Miss
                };

                store.TryEnqueueUpsert(Make("p-low-acc-high-score.ortr", 999_999, 9_500_000, 999_999, 9_500_000, "A", 0, "2026-08-01T10:00:00Z"));
                store.TryEnqueueUpsert(Make("p-fallback-no-j4.ortr", 700_000, 9_920_000, 0, 0, "", 0, "2026-08-01T10:01:00Z"));
                store.TryEnqueueUpsert(Make("p-tie-more-miss.ortr", 850_000, 9_900_000, 850_000, 9_900_000, "S", 2, "2026-08-01T10:02:00Z"));
                store.TryEnqueueUpsert(Make("p-tie-less-miss-older.ortr", 800_000, 9_900_000, 800_000, 9_900_000, "S", 1, "2026-08-01T10:03:00Z"));
                store.TryEnqueueUpsert(Make("p-tie-less-miss-newer.ortr", 800_000, 9_900_000, 800_000, 9_900_000, "S", 1, "2026-08-01T10:04:00Z"));

                var expected = new[]
                {
                    "p-tie-less-miss-newer.ortr",
                    "p-tie-less-miss-older.ortr",
                    "p-tie-more-miss.ortr",
                    "p-low-acc-high-score.ortr",
                    "p-fallback-no-j4.ortr"
                };

                Assert.That(store.GetTopPlaysForChart(hash, 10, orderByR7: false).Select(r => r.ReplayPath), Is.EqualTo(expected));
                Assert.That(store.GetTopPlaysForChart(hash, 10, orderByR7: true).Select(r => r.ReplayPath), Is.EqualTo(expected));
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
            }
        }

        [Test]
        public void PropertyMonotonicityBoundsAndExactTickParityHoldAcross1000Runs()
        {
            const int numRuns = 1000;
            var sw = Stopwatch.StartNew();
            var rng = new Random(0x20261128);

            for (int run = 0; run < numRuns; run++)
            {
                Assert.That(sw.Elapsed, Is.LessThan(HangGuard.Limit), HangGuard.Message($"the property to finish; it stopped at run {run}"));
                double ts = 0.05 + rng.NextDouble() * 2.5;
                double a = rng.NextDouble() * 220.0;
                double b = a + rng.NextDouble() * 80.0;
                double pa = TimingAccuracy.HitPoints(a, ts);
                double pb = TimingAccuracy.HitPoints(b, ts);
                Assert.That(pa, Is.InRange(TimingAccuracy.MissPoints, TimingAccuracy.MaxPointsPerJudgment), $"counterexample: a={a:R}, ts={ts:R}");
                Assert.That(pb, Is.LessThanOrEqualTo(pa + 1e-15), $"non-monotonic counterexample: a={a:R}, b={b:R}, ts={ts:R}, pa={pa:R}, pb={pb:R}");

                int ratePermille = rng.Next(500, 2001);
                var sp = new ScoreProcessor { JudgeLevel = rng.Next(4, 10), SpeedMultiplier = ratePermille / 1000.0 };
                long noteTick = 10_000_000L;
                long errTicks = rng.Next(-1_700_000, 1_700_001);
                var notes = new[] { new TickJudgeNote(noteTick, noteTick, 0, false) };
                var judge = new TickJudge(notes, Array.Empty<TickJudgeTypingSection>(), sp.TickWindows, ratePermille);
                var outcome = judge.ProcessPress(noteTick + errTicks, 0);
                judge.DrainRemaining();
                if (outcome.Status == TickJudgePressStatus.Hit)
                    sp.ApplyJudgment(outcome.Result, InputTiming.TicksToMilliseconds(outcome.ErrorTicks), 1000.0, "Q", exactErrorTicks: outcome.ErrorTicks);
                else
                    sp.ApplyJudgment(HitResult.Miss, 180.0, 1000.0, "Q", exactErrorTicks: sp.TickWindows.Miss);

                Assert.That(sp.AccuracyE5, Is.EqualTo(judge.AccuracyE5), $"counterexample run={run} ratePermille={ratePermille} errTicks={errTicks}");
            }
        }
    }
}
