using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;
using OpenRT.Rating;
using OpenRT.Storage;
using OpenRT.Timing;
using OpenRT.UI.Screens;

namespace OpenRT.Tests.Storage
{
    [TestFixture]
    public class PlayRatingSnapshotTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-play-snap-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        [Test]
        public void PlayEvaluatorAndPlayStorePersistCalculatorRatingAndSkillsetSnapshotsForManiaLayouts()
        {
            var diff7k1 = BuildManiaChart(keyCount: 8, scratchMask: 1UL, twoHalves: false, noteCount: 64);
            var diff4kDouble = BuildManiaChart(keyCount: 8, scratchMask: 0UL, twoHalves: true, noteCount: 64);

            var eval7k1 = EvaluateMania(diff7k1, "Replays/2026-12/play-7k1.ortr", 'a');
            var evalDouble = EvaluateMania(diff4kDouble, "Replays/2026-12/play-4kd.ortr", 'b');

            Assert.That(eval7k1.RatingCalculator, Is.Not.Null);
            Assert.That(eval7k1.RatingCalculator!.Id, Is.EqualTo("mania-7k1"));
            Assert.That(eval7k1.RatingCalculator.Scale, Is.EqualTo("mania-8k"));
            Assert.That(eval7k1.ChartRating, Is.GreaterThan(0));
            Assert.That(eval7k1.ChartSkillsets, Is.Not.Null);

            Assert.That(evalDouble.RatingCalculator, Is.Not.Null);
            Assert.That(evalDouble.RatingCalculator!.Id, Is.EqualTo("mania-4k-double"));
            Assert.That(evalDouble.RatingCalculator.Scale, Is.EqualTo("mania-8k"));
            Assert.That(evalDouble.ChartRating, Is.GreaterThan(0));
            Assert.That(evalDouble.ChartSkillsets, Is.Not.Null);

            using var db = OpenRtDatabase.Open(root);
            var playStore = new PlayStore(db);
            var ratingStore = new RatingStore(db);
            playStore.UpsertBatchAsync(new[] { eval7k1, evalDouble }).GetAwaiter().GetResult();

            PlayRecord stored7k1 = playStore.GetByReplayPath(eval7k1.ReplayPath)!;
            PlayRecord storedDouble = playStore.GetByReplayPath(evalDouble.ReplayPath)!;

            Assert.That(stored7k1.RatingCalcKey, Is.Not.Null);
            Assert.That(storedDouble.RatingCalcKey, Is.Not.Null);
            Assert.That(stored7k1.RatingCalcKey, Is.Not.EqualTo(storedDouble.RatingCalcKey));

            CalcInfo calc7k1 = ratingStore.GetCalculator(stored7k1.RatingCalcKey!.Value)!;
            CalcInfo calcDouble = ratingStore.GetCalculator(storedDouble.RatingCalcKey!.Value)!;
            Assert.That(calc7k1.Id, Is.EqualTo("mania-7k1"));
            Assert.That(calc7k1.Scale, Is.EqualTo("mania-8k"));
            Assert.That(calcDouble.Id, Is.EqualTo("mania-4k-double"));
            Assert.That(calcDouble.Scale, Is.EqualTo("mania-8k"));

            Assert.That(stored7k1.ChartRating, Is.EqualTo(eval7k1.ChartRating));
            Assert.That(stored7k1.ChartSkillsets, Is.EqualTo(eval7k1.ChartSkillsets));
            Assert.That(storedDouble.ChartRating, Is.EqualTo(evalDouble.ChartRating));
            Assert.That(storedDouble.ChartSkillsets, Is.EqualTo(evalDouble.ChartSkillsets));

            // Re-upserting the same replay without its chart (empty r7_version) preserves snapshot columns.
            var chartless = stored7k1 with
            {
                R7Version = "",
                RhythmScore = null,
                ChartRatingVersion = "",
                PlayRatingVersion = "",
                RatingCalcKey = null,
                RatingCalculator = null,
                ChartRating = null,
                ChartSkillsets = null
            };
            playStore.UpsertAsync(chartless).GetAwaiter().GetResult();
            PlayRecord preserved = playStore.GetByReplayPath(eval7k1.ReplayPath)!;
            Assert.That(preserved.RatingCalcKey, Is.EqualTo(stored7k1.RatingCalcKey));
            Assert.That(preserved.ChartRating, Is.EqualTo(stored7k1.ChartRating));
            Assert.That(preserved.ChartSkillsets, Is.EqualTo(stored7k1.ChartSkillsets));
        }

        [Test]
        public void ProfileSkillsetsSurviveDeletedChartsAndEmptyChartRatingsTable()
        {
            var diff4k = BuildManiaChart(keyCount: 4, scratchMask: 0UL, twoHalves: false, noteCount: 64);
            var expectedBreakdown = MultiKeyRatingCalculator.Instance.CalculateBreakdown(diff4k, 1.0);
            PlayRecord evaluated = EvaluateMania(diff4k, "Replays/2026-12/deleted-chart-4k.ortr", 'c');

            using var db = OpenRtDatabase.Open(root);
            var playStore = new PlayStore(db);
            playStore.UpsertAsync(evaluated).GetAwaiter().GetResult();

            // Confirm chart_ratings and charts are completely empty (chart deleted and never cached in chart_ratings).
            using (var conn = db.CreateConnection())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT (SELECT COUNT(*) FROM charts) + (SELECT COUNT(*) FROM chart_ratings);";
                Assert.That(Convert.ToInt64(cmd.ExecuteScalar()), Is.EqualTo(0L));
            }

            // ProfileSummaryService recovers skillsets directly from plays.chart_skillsets even with no provider.
            var service = new ProfileSummaryService(playStore, skillsetProvider: null);
            var summary = service.GetModeSummary(KeymodeKey.Vsrg(4));

            Assert.That(summary.TotalPlays, Is.EqualTo(1));
            Assert.That(summary.Skillsets, Has.Count.EqualTo(7));
            double mult = VsrgPerformanceCalculator.ComputeAccuracyMultiplier(evaluated.R7Accuracy);
            double expectedStream = Math.Floor(expectedBreakdown.Skillsets.Stream * 100.0 + 1e-9) / 100.0 * mult;
            Assert.That(
                summary.Skillsets.Single(b => b.Label == ProfileSkillsetLabels.Stream).Value,
                Is.EqualTo(expectedStream).Within(0.02));
        }

        [Test]
        public void PlayEvaluatorPopulatesTypingCalculatorSnapshotOnRatedPlay()
        {
            var set = new BeatmapSet
            {
                SetKey = "typing-snap",
                Meta = new BeatmapMeta
                {
                    SongName = "Typing Snapshot",
                    Bpm = 150.0,
                    TimingPoints = new List<TimingPoint> { new() { Time = TimeSpan.Zero, Bpm = 150.0, TimeSignature = new[] { 4, 4 } } }
                }
            };
            var diff = new BeatmapDifficulty
            {
                Name = "Normal",
                Mode = GameMode.Typing,
                KeyCount = FormatKeys.KeyCount,
                OverallDifficulty = 7.0,
                IsLoaded = true,
                ParentSet = set
            };
            string keys = "asdfjkl;";
            for (int i = 0; i < 60; i++)
            {
                diff.Notes.Add(new HitNote
                {
                    Key = keys[i % keys.Length].ToString(),
                    TypeString = "tap",
                    Time = TimeSpan.FromMilliseconds(1000 + i * 200)
                });
            }
            set.Difficulties.Add(diff);
            diff.Summarize();
            NotesIdentity.Give(diff);

            var w = RhythmJudgeRules.PressWindows(7, 1000);
            var rw = RhythmJudgeRules.ReleaseWindows(7, 1000);
            var events = new List<OrtrEvent>(diff.Notes.Count * 2);
            foreach (var n in diff.Notes)
            {
                byte k = FormatKeys.FromRhythmTyper(n.Key);
                events.Add(new OrtrEvent(n.StartTime.Ticks, k, OrtrEventKind.Press));
                events.Add(new OrtrEvent(n.StartTime.Ticks + 400_000L, k, OrtrEventKind.Release));
            }
            var replay = new OrtrReplay
            {
                Version = OrtrPackage.Version,
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = Convert.FromHexString(diff.ChartHash),
                FirstTicks = diff.FirstTicks,
                Ruleset = OrtrReplay.RulesetRhythmJudgeTyping,
                RulesVersion = RhythmJudgeRules.RhythmTyperVersion,
                RhythmJudgeLevel = 7,
                RatePermille = 1000,
                WindowsTicks = new[] { w.Marvelous, w.Perfect, w.Great, w.Good, w.Bad, w.Miss },
                ReleaseWindowsTicks = new[] { rw.Marvelous, rw.Perfect, rw.Great, rw.Good, rw.Bad, rw.Miss },
                Events = events
            };

            PlayRecord record = PlayEvaluator.Evaluate(replay, "Replays/2026-12/typing-snap.ortr", new string('e', 64), 512L, 1000L, set, diff);
            Assert.That(record.RatingCalculator, Is.Not.Null);
            Assert.That(record.RatingCalculator!.Id, Is.EqualTo(RatingCatalog.TypingCalcId));
            Assert.That(record.ChartRating, Is.GreaterThan(0));

            using var db = OpenRtDatabase.Open(root);
            var playStore = new PlayStore(db);
            var ratingStore = new RatingStore(db);
            playStore.UpsertAsync(record).GetAwaiter().GetResult();

            PlayRecord fetched = playStore.GetByReplayPath(record.ReplayPath)!;
            Assert.That(fetched.RatingCalcKey, Is.Not.Null);
            Assert.That(ratingStore.GetCalculator(fetched.RatingCalcKey!.Value)!.Id, Is.EqualTo(RatingCatalog.TypingCalcId));
            Assert.That(fetched.ChartRating, Is.EqualTo(record.ChartRating));
            Assert.That(fetched.ChartSkillsets, Is.EqualTo(record.ChartSkillsets));
        }

        [Test]
        public void GroupedEightLaneProfileTabResolvesFallbackSkillsetsForEightKeyAndFourKeyDouble()
        {
            const string hash8k = "8888888888888888888888888888888888888888888888888888888888888888";
            const string hash4kDouble = "9999999999999999999999999999999999999999999999999999999999999999";
            const string ratingHash8k = "11223344556677889900aabbccddeeff";
            const string ratingHash4kDouble = "ffeeddccbbaa00998877665544332211";

            var sk8k = new SkillsetRatings(20.0, 16.0, 14.0, 15.0, 12.0, 11.0, 13.0, 0.0);
            var sk4kDouble = new SkillsetRatings(10.0, 12.0, 18.0, 11.0, 14.0, 13.0, 16.0, 0.0);

            ChartRatings MakeVsrg(string chartHash, string ratingHash, SkillsetRatings sk) => new()
            {
                Length = 512,
                WriteTicks = 1000,
                ChartHash = chartHash,
                RatingHash = ratingHash,
                At = RatingCache.Rates.Select(r => new RateRating
                {
                    Rate = r,
                    Rr = sk.MaxSkillset,
                    Sr = sk.MaxSkillset,
                    RrStatus = RatingStatus.Rated,
                    Skillsets = sk
                }).ToList()
            };

            PlayRecord MakeLegacyPlay(string replayPath, string chartHash, string ratingHash, KeymodeKey layout, double perfRating) => new()
            {
                ReplayPath = replayPath,
                ReplaySha256 = new string(layout.IsDouble ? 'd' : 'e', 64),
                FileLength = 256,
                WriteTicks = 1000,
                ChartHash = chartHash,
                RatingHash = ratingHash,
                ChartName = layout.IsDouble ? "4K Double Song" : "8K Song",
                Mode = layout.Mode,
                KeyCount = layout.KeyCount,
                ScratchMask = layout.ScratchMask,
                Halves = layout.StoredHalves,
                PlayedAtUtc = "2026-12-21T10:00:00Z",
                Score = 950_000,
                Accuracy = 93.0,
                AccuracyE5 = 9_300_000,
                MaxCombo = 200,
                Grade = "S",
                Marvelous = 180,
                Perfect = 20,
                OverallDifficulty = 8.0,
                PlaybackRate = 1.0,
                RatePermille = 1000,
                RhythmScore = perfRating,
                R7Version = R7Evaluator.Version,
                R7Grade = "S",
                R7Accuracy = 93.0,
                R7AccuracyE5 = 9_300_000,
                ChartSkillsets = null
            };

            using var db = OpenRtDatabase.Open(root);
            var ratingStore = new RatingStore(db);
            var playStore = new PlayStore(db);

            // Cache 8K under mania-8k and 4K Double under mania-4k-double (neither under mania-7k1).
            ratingStore.SaveChanges(
                RatingScope.For(KeymodeKey.Vsrg(8)),
                new Dictionary<string, ChartRatings> { [$"{hash8k}:{ratingHash8k}"] = MakeVsrg(hash8k, ratingHash8k, sk8k) },
                Array.Empty<string>());
            ratingStore.SaveChanges(
                RatingScope.For(KeymodeKey.Double(8)),
                new Dictionary<string, ChartRatings> { [$"{hash4kDouble}:{ratingHash4kDouble}"] = MakeVsrg(hash4kDouble, ratingHash4kDouble, sk4kDouble) },
                Array.Empty<string>());

            // Insert legacy plays with NULL plays.chart_skillsets.
            playStore.UpsertBatchAsync(new[]
            {
                MakeLegacyPlay("Replays/8k-legacy.ortr", hash8k, ratingHash8k, KeymodeKey.Vsrg(8), perfRating: 20.0),
                MakeLegacyPlay("Replays/4kd-legacy.ortr", hash4kDouble, ratingHash4kDouble, KeymodeKey.Double(8), perfRating: 18.0)
            }).GetAwaiter().GetResult();

            var provider = new RatingStoreSkillsetProvider(ratingStore);
            var service = new ProfileSummaryService(playStore, provider, splitByLayout: () => false);

            // Query via the default grouped 8-lane tab (7K+1) where neither chart is cached under mania-7k1.
            var groupedTab = LaneLayouts.UsualLayout(8);
            var summary = service.GetModeSummary(groupedTab);
            Assert.That(summary.TotalPlays, Is.EqualTo(2));

            // 93.0% accuracy has multiplier 1.0; top play (weight 1.0) is 8K (Stream 20.0), second (weight 0.9) is 4K Double (Stream 10.0).
            double expectedStream = (20.0 * 1.0 + 10.0 * 0.9) / 1.9;
            double expectedHandstream = (14.0 * 1.0 + 18.0 * 0.9) / 1.9;
            Assert.That(summary.Skillsets.Single(b => b.Label == ProfileSkillsetLabels.Stream).Value, Is.EqualTo(expectedStream).Within(0.01));
            Assert.That(summary.Skillsets.Single(b => b.Label == ProfileSkillsetLabels.Handstream).Value, Is.EqualTo(expectedHandstream).Within(0.01));

            // Direct TryLoadSkillsetsByChartHash also falls back across shared scale mania-8k when queried with 7K+1.
            var crossLayout = ratingStore.TryLoadSkillsetsByChartHash(hash8k, KeymodeKey.Vsrg(8, 1UL), 1.0, ratingHash8k);
            Assert.That(crossLayout, Is.Not.Null);
            Assert.That(crossLayout!.Value.Stream, Is.EqualTo(20.0).Within(0.001));
        }

        [Test]
        public void CrossLayoutFallbackPreservesScratchOnGroupedTabsAndHidesItOnSplitEightKeyTab()
        {
            const string hash7k1 = "7777777777777777777777777777777777777777777777777777777777777777";
            const string ratingHash7k1 = "aabbccddeeff00112233445566778899";
            var sk7k1 = new SkillsetRatings(18.0, 15.0, 13.0, 14.0, 12.0, 11.0, 16.0, 22.0);

            var ratings = new ChartRatings
            {
                Length = 512,
                WriteTicks = 1000,
                ChartHash = hash7k1,
                RatingHash = ratingHash7k1,
                At = RatingCache.Rates.Select(r => new RateRating
                {
                    Rate = r,
                    Rr = sk7k1.MaxSkillset,
                    Sr = sk7k1.MaxSkillset,
                    RrStatus = RatingStatus.Rated,
                    Skillsets = sk7k1
                }).ToList()
            };

            var playIn8k = new PlayRecord
            {
                ReplayPath = "Replays/7k1-played-in-8k.ortr",
                ReplaySha256 = new string('f', 64),
                FileLength = 256,
                WriteTicks = 1000,
                ChartHash = hash7k1,
                RatingHash = ratingHash7k1,
                ChartName = "Turntable Played In 8K",
                Mode = GameMode.Vsrg,
                KeyCount = 8,
                ScratchMask = 0UL,
                Halves = 1,
                PlayedAtUtc = "2026-12-21T10:00:00Z",
                Score = 950_000,
                Accuracy = 93.0,
                AccuracyE5 = 9_300_000,
                MaxCombo = 200,
                Grade = "S",
                Marvelous = 180,
                Perfect = 20,
                OverallDifficulty = 8.0,
                PlaybackRate = 1.0,
                RatePermille = 1000,
                RhythmScore = 22.0,
                R7Version = R7Evaluator.Version,
                R7Grade = "S",
                R7Accuracy = 93.0,
                R7AccuracyE5 = 9_300_000,
                ChartSkillsets = null
            };

            using var db = OpenRtDatabase.Open(root);
            var ratingStore = new RatingStore(db);
            var playStore = new PlayStore(db);

            // Cache only under mania-7k1; the play itself was recorded in 8K with no stored play skillset blob.
            ratingStore.SaveChanges(
                RatingScope.For(KeymodeKey.Vsrg(8, 1UL)),
                new Dictionary<string, ChartRatings> { [$"{hash7k1}:{ratingHash7k1}"] = ratings },
                Array.Empty<string>());
            playStore.UpsertAsync(playIn8k).GetAwaiter().GetResult();

            var provider = new RatingStoreSkillsetProvider(ratingStore);
            var groupedService = new ProfileSummaryService(playStore, provider, splitByLayout: () => false);
            var splitService = new ProfileSummaryService(playStore, provider, splitByLayout: () => true);

            // Both grouped 7K+1 and grouped 8K tabs preserve the Scratch skillset (93.0% accuracy -> 1.0x multiplier).
            var grouped7k1 = groupedService.GetModeSummary(KeymodeKey.Vsrg(8, 1UL));
            Assert.That(grouped7k1.TotalPlays, Is.EqualTo(1));
            Assert.That(grouped7k1.Skillsets, Has.Count.EqualTo(8));
            Assert.That(grouped7k1.Skillsets.Single(b => b.Label == ProfileSkillsetLabels.Scratch).Value, Is.EqualTo(22.0).Within(0.01));
            Assert.That(grouped7k1.Skillsets.Single(b => b.Label == ProfileSkillsetLabels.Stream).Value, Is.EqualTo(18.0).Within(0.01));

            var grouped8k = groupedService.GetModeSummary(KeymodeKey.Vsrg(8));
            Assert.That(grouped8k.TotalPlays, Is.EqualTo(1));
            Assert.That(grouped8k.Skillsets, Has.Count.EqualTo(8));
            Assert.That(grouped8k.Skillsets.Single(b => b.Label == ProfileSkillsetLabels.Scratch).Value, Is.EqualTo(22.0).Within(0.01));
            Assert.That(grouped8k.Skillsets.Single(b => b.Label == ProfileSkillsetLabels.Stream).Value, Is.EqualTo(18.0).Within(0.01));

            // Split 8K tab excludes Scratch and retains all 7 non-scratch skillsets.
            var split8k = splitService.GetModeSummary(KeymodeKey.Vsrg(8));
            Assert.That(split8k.TotalPlays, Is.EqualTo(1));
            Assert.That(split8k.Skillsets, Has.Count.EqualTo(7));
            Assert.That(split8k.Skillsets.Any(b => b.Label == ProfileSkillsetLabels.Scratch), Is.False);
            Assert.That(split8k.Skillsets.Single(b => b.Label == ProfileSkillsetLabels.Stream).Value, Is.EqualTo(18.0).Within(0.01));
        }

        private static BeatmapDifficulty BuildManiaChart(int keyCount, ulong scratchMask, bool twoHalves, int noteCount)
        {
            var notes = new List<HitNote>(noteCount);
            for (int i = 0; i < noteCount; i++)
            {
                double t = 1000.0 + i * 110.0;
                notes.Add(new HitNote
                {
                    Column = (byte)(i % keyCount),
                    StartTime = ChartTime.FromMilliseconds(t),
                    EndTime = ChartTime.FromMilliseconds(t),
                    TypeString = "tap"
                });
            }
            var diff = new BeatmapDifficulty
            {
                Name = $"{keyCount}K Test",
                Mode = GameMode.Vsrg,
                KeyCount = keyCount,
                ScratchMask = scratchMask,
                TwoHalves = twoHalves,
                OverallDifficulty = 8.0,
                IsLoaded = true,
                TimingPoints = new List<TimingPoint> { new() { Time = TimeSpan.Zero, Bpm = 160.0 } },
                Notes = notes
            };
            diff.Summarize();
            NotesIdentity.Give(diff);
            return diff;
        }

        private static PlayRecord EvaluateMania(BeatmapDifficulty diff, string replayPath, char shaChar)
        {
            var events = new List<OrtrEvent>(diff.Notes.Count * 2);
            foreach (var n in diff.Notes)
            {
                events.Add(new OrtrEvent(n.StartTime.Ticks, n.Column, OrtrEventKind.Press));
                events.Add(new OrtrEvent(n.StartTime.Ticks + InputTiming.MillisecondsToTicks(40.0), n.Column, OrtrEventKind.Release));
            }
            var w = RhythmJudgeRules.PressWindows(7, 1000);
            var rw = RhythmJudgeRules.ReleaseWindows(7, 1000);
            var replay = new OrtrReplay
            {
                Version = OrtrPackage.Version,
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = Convert.FromHexString(diff.ChartHash),
                FirstTicks = diff.FirstTicks,
                ChartName = diff.Name,
                Ruleset = OrtrReplay.RulesetRhythmJudgeLanes,
                RulesVersion = VsrgRhythmJudgeRuleset.Version,
                RhythmJudgeLevel = 7,
                KeyCount = diff.KeyCount,
                ScratchMask = diff.ScratchMask,
                Halves = diff.Keymode.StoredHalves,
                RatePermille = 1000,
                WindowsTicks = new[] { w.Marvelous, w.Perfect, w.Great, w.Good, w.Bad, w.Miss },
                ReleaseWindowsTicks = new[] { rw.Marvelous, rw.Perfect, rw.Great, rw.Good, rw.Bad, rw.Miss },
                Events = events
            };
            return PlayEvaluator.Evaluate(replay, replayPath, new string(shaChar, 64), 512L, 1000L, difficulty: diff);
        }
    }
}
