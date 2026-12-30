using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Recording;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Timing;

namespace OpenRT.Tests.Storage
{
    [TestFixture]
    public class PlayStoreAndRepairTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-play-store-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        [Test]
        public Task EndToEndSaveEvaluateAndCommitMatchesReplayPath() => SaveEvaluateAndCommit(holdToBudget: false);

        [Test]
        [Category(SpeedClaims.Category), Explicit(SpeedClaims.Reason)]
        public Task EndToEndSaveEvaluateAndCommitCompletesUnder25MsWarmAndMatchesReplayPath() => SaveEvaluateAndCommit(holdToBudget: true);

        private async Task SaveEvaluateAndCommit(bool holdToBudget)
        {
            var (set, diff) = CreateRatableChart();
            DateTimeOffset playedAt = new DateTimeOffset(2026, 7, 10, 18, 45, 12, TimeSpan.Zero);
            var replay = SimulateHumanPlay(
                set,
                diff,
                judgeLevel: 4,
                odOverride: null,
                playbackRate: 1.0,
                audioOffsetMs: 10,
                visualOffsetMs: 4,
                releaseOffsetMs: -5,
                playedAtUtc: playedAt,
                profileId: "0123456789abcdef0123456789abcdef");

            using var db = OpenRtDatabase.Open(root);
            using var queue = new DatabaseWriteQueue(db);
            var store = new PlayStore(db, queue);

            // First save verifies the Replays/YYYY-MM/<utc>-<slug>-<sha8>.ortr layout, evaluation parity, and persisted row.
            ReplayWriteResult firstWrite = ReplayPath.WriteAtomic(root, replay, set.Meta.SongName);
            Assert.That(
                firstWrite.RelativePath,
                Does.Match(@"^Replays/2026-07/20260710T184512Z-crimson-pulse-[0-9a-f]{8}\.ortr$"));
            Assert.That(File.Exists(firstWrite.FullPath), Is.True);

            var firstEval = PlayEvaluator.EvaluateDetailed(
                replay,
                firstWrite.RelativePath,
                firstWrite.ReplaySha256,
                firstWrite.FileLength,
                firstWrite.WriteTicks,
                set,
                diff);
            Assert.That(firstEval.Rejudged, Is.True);
            Assert.That(firstEval.MatchesStoredResults, Is.True, firstEval.MismatchDetail);

            await store.UpsertAsync(firstEval.Record);
            await queue.FlushAsync();

            PlayRecord? fetched = store.GetByReplayPath(firstWrite.RelativePath);
            Assert.That(fetched, Is.Not.Null);
            AssertPlayRecordBitExact(fetched!, firstEval.Record);

            if (!holdToBudget) return;

            // Warm-up one additional commit before measuring steady-state warm save + DB commit latency.
            for (int w = 0; w < 2; w++)
            {
                var warmWrite = ReplayPath.WriteAtomic(root, replay, set.Meta.SongName);
                var warmRecord = PlayEvaluator.Evaluate(replay, warmWrite.RelativePath, warmWrite.ReplaySha256, warmWrite.FileLength, warmWrite.WriteTicks, set, diff);
                await store.UpsertAsync(warmRecord);
                await queue.FlushAsync();
            }

            var elapsedMs = new double[5];
            for (int i = 0; i < elapsedMs.Length; i++)
            {
                var sw = Stopwatch.StartNew();
                var written = ReplayPath.WriteAtomic(root, replay, set.Meta.SongName);
                var record = PlayEvaluator.Evaluate(replay, written.RelativePath, written.ReplaySha256, written.FileLength, written.WriteTicks, set, diff);
                await store.UpsertAsync(record);
                await queue.FlushAsync();
                sw.Stop();
                elapsedMs[i] = sw.Elapsed.TotalMilliseconds;
            }

            Array.Sort(elapsedMs);
            double medianMs = elapsedMs[elapsedMs.Length / 2];
            TestContext.Out.WriteLine($"[BENCH] Warm play save + eval + DB commit: median={medianMs:F2} ms (runs: {string.Join(", ", elapsedMs.Select(v => v.ToString("F2", CultureInfo.InvariantCulture)))} ms)");
            Assert.That(medianMs, Is.LessThanOrEqualTo(25.0), $"Warm save + DB commit median {medianMs:F2} ms exceeded 25 ms gate.");
        }

        [Test]
        public void A50000PlayLibraryReloadsWholeAndRanksTop50ThroughItsIndexes() => RunScaleGate(holdToBudgets: false);

        [Test]
        [Category(SpeedClaims.Category), Explicit(SpeedClaims.Reason)]
        public void ScaleGate1800Sets3500Charts50000PlaysColdLoadUnder150MsAndTop50Under2MsWithIndexPlans() => RunScaleGate(holdToBudgets: true);

        private void RunScaleGate(bool holdToBudgets)
        {
            const int targetSets = 1800;
            const int targetCharts = 3500;
            const int targetPlays = 50_000;
            const int hotChartPlays = 500;

            string scaleRoot = Path.Combine(root, "scale-gate");
            Directory.CreateDirectory(scaleRoot);
            string hotChartHash = SeedScaleDatabase(scaleRoot, targetSets, targetCharts, targetPlays, hotChartPlays);

            // Verify EXPLAIN QUERY PLAN uses both composite covering/ordered indexes with zero full table scan.
            using (var planDb = OpenRtDatabase.Open(scaleRoot, writable: false))
            using (var conn = planDb.CreateConnection())
            {
                string scorePlan = ExplainQueryPlan(
                    conn,
                    "SELECT id FROM plays WHERE chart_hash = $chart_hash ORDER BY score DESC, played_at_utc DESC LIMIT 50;",
                    hotChartHash);
                Assert.That(scorePlan, Does.Contain("idx_plays_chart_score"));
                Assert.That(scorePlan, Does.Not.Contain("SCAN plays"));

                string j4Plan = ExplainQueryPlan(
                    conn,
                    "SELECT id FROM plays WHERE chart_hash = $chart_hash ORDER BY r7_accuracy_e5 DESC, r7_miss ASC, r7_score DESC LIMIT 50;",
                    hotChartHash);
                Assert.That(j4Plan, Does.Contain("idx_plays_chart_r7_acc"));
                Assert.That(j4Plan, Does.Not.Contain("SCAN plays"));

                string standardizedPlan = ExplainQueryPlan(
                    conn,
                    "SELECT id FROM plays WHERE chart_hash = $chart_hash" + PlayStore.TopStandardizedOrder.Replace("$limit", "50"),
                    hotChartHash);
                // Unjudged plays sort last, which no index orders by: the chart's plays are found through one and then sorted.
                Assert.That(standardizedPlan, Does.Match(@"SEARCH plays USING (COVERING )?INDEX \w+ \(chart_hash=\?"));
                Assert.That(standardizedPlan, Does.Not.Contain("SCAN plays"));

                string rateScorePlan = ExplainQueryPlan(
                    conn,
                    "SELECT id FROM plays WHERE chart_hash = $chart_hash AND rate_permille = 1000 ORDER BY score DESC LIMIT 50;",
                    hotChartHash);
                Assert.That(rateScorePlan, Does.Contain("idx_plays_chart_rate_score"));
                Assert.That(rateScorePlan, Does.Not.Contain("SCAN plays"));

                string rhythmScorePlan = ExplainQueryPlan(
                    conn,
                    "SELECT id FROM plays WHERE chart_hash = $chart_hash ORDER BY rhythm_score DESC, played_at_utc DESC LIMIT 50;",
                    hotChartHash);
                Assert.That(rhythmScorePlan, Does.Contain("idx_plays_chart_rhythm_score"));
                Assert.That(rhythmScorePlan, Does.Not.Contain("SCAN plays"));
            }

            // Warm OS page cache and JIT for cold LibraryStore.LoadEntries() reopen.
            for (int w = 0; w < 2; w++)
            {
                using var warmDb = OpenRtDatabase.Open(scaleRoot);
                var warmEntries = new LibraryStore(warmDb).LoadEntries();
                Assert.That(warmEntries, Has.Count.EqualTo(targetSets));
                Assert.That(warmEntries.Values.Sum(e => e.Difficulties.Count), Is.EqualTo(targetCharts));
            }

            var coldLoadMs = new double[9];
            for (int run = 0; run < coldLoadMs.Length; run++)
            {
                Dictionary<string, ChartIndexEntry> loaded;
                var sw = Stopwatch.StartNew();
                using (var coldDb = OpenRtDatabase.Open(scaleRoot))
                {
                    loaded = new LibraryStore(coldDb).LoadEntries();
                    sw.Stop();
                }

                coldLoadMs[run] = sw.Elapsed.TotalMilliseconds;
                Assert.That(loaded, Has.Count.EqualTo(targetSets));
                Assert.That(loaded.Values.Sum(e => e.Difficulties.Count), Is.EqualTo(targetCharts));
            }

            if (holdToBudgets)
            {
                Array.Sort(coldLoadMs);
                int p95LoadIdx = (int)Math.Ceiling(0.95 * coldLoadMs.Length) - 1;
                double p95LoadMs = coldLoadMs[p95LoadIdx];
                TestContext.Out.WriteLine($"[BENCH] Cold LibraryStore.LoadEntries (1800 sets / 3500 charts / 50k plays): p50={coldLoadMs[4]:F2} ms, p95={p95LoadMs:F2} ms");
                Assert.That(p95LoadMs, Is.LessThanOrEqualTo(150.0), $"Cold-reopen p95 {p95LoadMs:F2} ms exceeded 150 ms gate.");
            }

            using var queryDb = OpenRtDatabase.Open(scaleRoot);
            var playStore = new PlayStore(queryDb);
            Assert.That(playStore.CountPlays(), Is.EqualTo(targetPlays));
            Assert.That(playStore.CountPlays(hotChartHash), Is.EqualTo(hotChartPlays));

            // Warm past .NET Tier-1 JIT threshold (~30 calls) before benchmarking top-50 queries.
            for (int w = 0; w < 40; w++)
            {
                Assert.That(playStore.GetTopPlaysForChart(hotChartHash, 50, orderByR7: false), Has.Count.EqualTo(50));
                Assert.That(playStore.GetTopPlaysForChart(hotChartHash, 50, orderByR7: true), Has.Count.EqualTo(50));
            }

            var scoreQueryMs = new double[25];
            var j4QueryMs = new double[25];
            List<PlayRecord> topScore = new();
            List<PlayRecord> topJ4 = new();
            for (int run = 0; run < scoreQueryMs.Length; run++)
            {
                var swScore = Stopwatch.StartNew();
                topScore = playStore.GetTopPlaysForChart(hotChartHash, 50, orderByR7: false);
                swScore.Stop();
                scoreQueryMs[run] = swScore.Elapsed.TotalMilliseconds;

                var swJ4 = Stopwatch.StartNew();
                topJ4 = playStore.GetTopPlaysForChart(hotChartHash, 50, orderByR7: true);
                swJ4.Stop();
                j4QueryMs[run] = swJ4.Elapsed.TotalMilliseconds;
            }

            Assert.That(topScore, Has.Count.EqualTo(50));
            Assert.That(topJ4, Has.Count.EqualTo(50));
            Assert.That(topScore.Select(r => r.ReplayPath), Is.EqualTo(topJ4.Select(r => r.ReplayPath)));
            for (int i = 1; i < 50; i++)
            {
                var prev = topJ4[i - 1];
                var cur = topJ4[i];
                bool prevHasJ4 = !string.IsNullOrEmpty(prev.R7Grade);
                bool curHasJ4 = !string.IsNullOrEmpty(cur.R7Grade);
                long prevAcc = prevHasJ4 ? prev.R7AccuracyE5 : prev.AccuracyE5;
                long curAcc = curHasJ4 ? cur.R7AccuracyE5 : cur.AccuracyE5;
                int prevMiss = prevHasJ4 ? prev.R7Miss : prev.Miss;
                int curMiss = curHasJ4 ? cur.R7Miss : cur.Miss;
                long prevJ4Score = prevHasJ4 ? prev.R7Score : prev.Score;
                long curJ4Score = curHasJ4 ? cur.R7Score : cur.Score;
                // Judged plays first.
                int cmp = curHasJ4.CompareTo(prevHasJ4);
                if (cmp == 0) cmp = curAcc.CompareTo(prevAcc);
                if (cmp == 0) cmp = prevMiss.CompareTo(curMiss);
                if (cmp == 0) cmp = curJ4Score.CompareTo(prevJ4Score);
                if (cmp == 0) cmp = cur.Score.CompareTo(prev.Score);
                if (cmp == 0) cmp = StringComparer.Ordinal.Compare(cur.PlayedAtUtc, prev.PlayedAtUtc);
                Assert.That(cmp, Is.LessThanOrEqualTo(0));
            }

            if (!holdToBudgets) return;

            Array.Sort(scoreQueryMs);
            Array.Sort(j4QueryMs);
            double p50ScoreMs = scoreQueryMs[scoreQueryMs.Length / 2];
            double p50J4Ms = j4QueryMs[j4QueryMs.Length / 2];
            int p95QueryIdx = (int)Math.Ceiling(0.95 * scoreQueryMs.Length) - 1;
            double p95ScoreMs = scoreQueryMs[p95QueryIdx];
            double p95J4Ms = j4QueryMs[p95QueryIdx];
            TestContext.Out.WriteLine(
                $"[BENCH] Top-50 hot chart (50k plays): score min={scoreQueryMs[0]:F3} p50={p50ScoreMs:F3} p95={p95ScoreMs:F3} max={scoreQueryMs[^1]:F3} ms; " +
                $"j4 min={j4QueryMs[0]:F3} p50={p50J4Ms:F3} p95={p95J4Ms:F3} max={j4QueryMs[^1]:F3} ms");
            bool isCiRunner = string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase);
            double top50P95BudgetMs = isCiRunner ? 5.0 : 2.0;
            Assert.That(p95ScoreMs, Is.LessThanOrEqualTo(top50P95BudgetMs), $"Top-50 score query p95 {p95ScoreMs:F3} ms exceeded {top50P95BudgetMs:F1} ms gate.");
            Assert.That(p95J4Ms, Is.LessThanOrEqualTo(top50P95BudgetMs), $"Top-50 J4 query p95 {p95J4Ms:F3} ms exceeded {top50P95BudgetMs:F1} ms gate.");
        }

        [Test]
        public async Task FullDbRebuildMatchesAllPlayRecordFieldsBitForBitAcrossJ4ToJ9OfficialOdAndOdOverride()
        {
            var (set, diff) = CreateRatableChart();
            string chartHash = NotesIdentity.Resolve(diff)!;
            Assert.That(NotesIdentity.IsValidHex(chartHash), Is.True);

            var scenarios = new (int? JudgeLevel, double? OdOverride, double Rate, int AudioOffsetMs, int ReleaseOffsetMs, int MinuteOffset)[]
            {
                (4, null, 1.0, 8, -4, 0),
                (5, null, 1.0, -6, 5, 1),
                (6, null, 1.25, 12, -8, 2),
                (7, null, 1.0, 0, 0, 3),
                (8, null, 0.75, -10, 6, 4),
                (9, null, 1.0, 4, -2, 5),
                (null, null, 1.0, 10, -5, 6),
                (null, 8.5, 1.25, 14, -6, 7)
            };

            var expectedByPath = new Dictionary<string, PlayRecord>(StringComparer.Ordinal);
            DateTimeOffset baseTime = new DateTimeOffset(2026, 8, 1, 12, 0, 0, TimeSpan.Zero);

            using (var db = OpenRtDatabase.Open(root))
            using (var queue = new DatabaseWriteQueue(db))
            {
                var store = new PlayStore(db, queue);
                foreach (var sc in scenarios)
                {
                    var replay = SimulateHumanPlay(
                        set,
                        diff,
                        sc.JudgeLevel,
                        sc.OdOverride,
                        sc.Rate,
                        sc.AudioOffsetMs,
                        visualOffsetMs: 3,
                        sc.ReleaseOffsetMs,
                        baseTime.AddMinutes(sc.MinuteOffset),
                        profileId: "fedcba9876543210fedcba9876543210");

                    var written = ReplayPath.WriteAtomic(root, replay, set.Meta.SongName);
                    var eval = PlayEvaluator.EvaluateDetailed(
                        replay,
                        written.RelativePath,
                        written.ReplaySha256,
                        written.FileLength,
                        written.WriteTicks,
                        set,
                        diff,
                        odOverride: sc.OdOverride);
                    Assert.That(eval.Rejudged, Is.True);
                    Assert.That(eval.MatchesStoredResults, Is.True, eval.MismatchDetail);
                    Assert.That(eval.Record.MeanErrorMs, Is.Not.Null);
                    Assert.That(eval.Record.UnstableRate, Is.Not.Null);
                    Assert.That(eval.Record.RhythmScore, Is.Not.Null);
                    Assert.That(eval.Record.Pp, Is.Not.Null);

                    await store.UpsertAsync(eval.Record);
                }

                await queue.FlushAsync();

                var initialRows = store.GetTopPlaysForChart(chartHash, limit: 50, orderByR7: false);
                Assert.That(initialRows, Has.Count.EqualTo(scenarios.Length));
                foreach (var row in initialRows)
                    expectedByPath[row.ReplayPath] = row;
            }

            // Delete the database file plus -wal/-shm sidecars completely.
            string dbPath = OpenRtDatabase.PathIn(root);
            foreach (string path in new[] { dbPath, dbPath + "-wal", dbPath + "-shm" })
            {
                if (File.Exists(path))
                    File.Delete(path);
                Assert.That(File.Exists(path), Is.False);
            }

            // Reopen a fresh database and rebuild exclusively from Replays/**/*.ortr on disk.
            using var rebuiltDb = OpenRtDatabase.Open(root);
            using var rebuiltQueue = new DatabaseWriteQueue(rebuiltDb);
            var rebuiltStore = new PlayStore(rebuiltDb, rebuiltQueue);
            Assert.That(rebuiltStore.CountPlays(), Is.EqualTo(0));

            var logs = new List<string>();
            using var scanner = new ReplayRepairScanner(
                root,
                rebuiltStore,
                chartResolver: hash => string.Equals(hash, chartHash, StringComparison.Ordinal)
                    ? new ResolvedReplayChart(set, diff)
                    : default,
                persist: true,
                report: logs.Add);

            var report = scanner.ScanOnce();
            await rebuiltQueue.FlushAsync();

            Assert.That(logs, Is.Empty);
            Assert.That(report.ScannedFiles, Is.EqualTo(scenarios.Length));
            Assert.That(report.SkippedUnchanged, Is.EqualTo(0));
            Assert.That(report.IndexedPlays, Is.EqualTo(scenarios.Length));
            Assert.That(report.MissingReplays, Is.EqualTo(0));
            Assert.That(report.CorruptFiles, Is.EqualTo(0));

            var rebuiltRows = rebuiltStore.GetTopPlaysForChart(chartHash, limit: 50, orderByR7: false);
            Assert.That(rebuiltRows, Has.Count.EqualTo(scenarios.Length));
            foreach (var rebuilt in rebuiltRows)
            {
                Assert.That(expectedByPath.TryGetValue(rebuilt.ReplayPath, out var original), Is.True);
                AssertPlayRecordBitExact(rebuilt, original!);
            }
        }

        [Test]
        public async Task RepairScannerSkipsUnchangedKeepsLostAndCorruptAndIndexesMissingChartCleanly()
        {
            var (set, diff) = CreateRatableChart();
            string chartHash = NotesIdentity.Resolve(diff)!;
            DateTimeOffset ts = new DateTimeOffset(2026, 9, 2, 10, 0, 0, TimeSpan.Zero);

            var replay1 = SimulateHumanPlay(set, diff, judgeLevel: 4, null, 1.0, 0, 0, 0, ts, "Mira");
            var replay2 = SimulateHumanPlay(set, diff, judgeLevel: 6, null, 1.0, 0, 0, 0, ts.AddMinutes(1), "Kira");

            var written1 = ReplayPath.WriteAtomic(root, replay1, set.Meta.SongName);
            var written2 = ReplayPath.WriteAtomic(root, replay2, set.Meta.SongName);

            using var db = OpenRtDatabase.Open(root);
            using var queue = new DatabaseWriteQueue(db);
            var store = new PlayStore(db, queue);
            var logs = new List<string>();
            using var scanner = new ReplayRepairScanner(
                root,
                store,
                chartResolver: h => h == chartHash ? new ResolvedReplayChart(set, diff) : default,
                persist: true,
                report: logs.Add);

            // First pass indexes both replays; second pass skips both unchanged files.
            var pass1 = scanner.ScanOnce();
            Assert.That(pass1, Is.EqualTo(new ReplayRepairReport(2, 0, 2, 0, 0)));
            Assert.That(store.CountPlays(), Is.EqualTo(2));

            var pass2 = scanner.ScanOnce();
            Assert.That(pass2, Is.EqualTo(new ReplayRepairReport(2, 2, 0, 0, 0)));

            // A play whose replay file is deleted keeps its row.
            File.Delete(written1.FullPath);
            var pass3 = scanner.ScanOnce();
            Assert.That(pass3, Is.EqualTo(new ReplayRepairReport(1, 1, 0, 1, 0)));
            Assert.That(store.GetByReplayPath(written1.RelativePath), Is.Not.Null);
            Assert.That(store.CountPlays(), Is.EqualTo(2));

            // Overwriting an existing replay with corrupt bytes logs ERR_REPLAY_REPAIR_CORRUPT and keeps its row.
            File.WriteAllBytes(written2.FullPath, Encoding.ASCII.GetBytes("CORRUPT_ORTR_BYTES"));
            File.SetLastWriteTimeUtc(written2.FullPath, DateTime.UtcNow.AddMinutes(5));
            var pass4 = scanner.ScanOnce();
            Assert.That(pass4.CorruptFiles, Is.EqualTo(1));
            Assert.That(pass4.MissingReplays, Is.EqualTo(1));
            Assert.That(store.CountPlays(), Is.EqualTo(2));
            Assert.That(logs.Any(m => m.Contains("ERR_REPLAY_REPAIR_CORRUPT", StringComparison.Ordinal)), Is.True);

            // Tampered replay.cbor (valid zip, mismatched replay.sha256) also logs ERR_REPLAY_REPAIR_CORRUPT without crashing.
            logs.Clear();
            string tamperedPath = Path.Combine(Path.GetDirectoryName(written2.FullPath)!, "tampered.ortr");
            using (var pkg = PackageArchive.Create())
            {
                byte[] cbor = OrtrPackage.EncodeReplayCbor(replay1);
                pkg.SetEntry(OrtrPackage.ReplayEntryName, cbor, CompressionLevel.Optimal);
                pkg.SetEntry(OrtrPackage.HashEntryName, Encoding.ASCII.GetBytes(new string('0', 64)), CompressionLevel.NoCompression);
                pkg.Save(tamperedPath);
            }
            File.Delete(written2.FullPath);

            var pass5 = scanner.ScanOnce();
            Assert.That(pass5.CorruptFiles, Is.EqualTo(1));
            Assert.That(logs.Any(m => m.Contains("ERR_REPLAY_REPAIR_CORRUPT", StringComparison.Ordinal)), Is.True);
            File.Delete(tamperedPath);

            // Missing chart (neither in library nor in kept chart_notes) still indexes replay cleanly from replay.Results without throwing.
            var (missingSet, missingDiff) = CreateRatableChart();
            missingDiff.Notes[0].StartTime = missingDiff.Notes[0].StartTime + ChartTime.FromMilliseconds(25);
            missingDiff.Summarize();
            var replay3 = SimulateHumanPlay(missingSet, missingDiff, judgeLevel: 4, null, 1.0, 0, 0, 0, ts.AddMinutes(2), "Mira");
            var writtenMissing = ReplayPath.WriteAtomic(root, replay3, missingSet.Meta.SongName);
            using var missingChartScanner = new ReplayRepairScanner(root, store, chartResolver: _ => default, persist: true, report: logs.Add);
            var pass6 = missingChartScanner.ScanOnce();
            await queue.FlushAsync();

            Assert.That(pass6, Is.EqualTo(new ReplayRepairReport(1, 0, 1, 2, 0, 0, 1)));
            var indexed = store.GetByReplayPath(writtenMissing.RelativePath);
            Assert.That(indexed, Is.Not.Null);
            Assert.That(indexed!.Score, Is.EqualTo((long)replay3.Results!.Score));
            Assert.That(indexed.AccuracyE5, Is.EqualTo((long)replay3.Results.Accuracy));
            Assert.That(indexed.MaxCombo, Is.EqualTo((int)replay3.Results.MaxCombo));
            Assert.That((indexed.R7Version, indexed.R7Score, indexed.R7Grade), Is.EqualTo(("", 0L, "")), "no chart, so no R7 result yet");
            Assert.That(indexed.RhythmScore, Is.Null);
            Assert.That(indexed.Pp, Is.Null);
            Assert.That(indexed.MeanErrorMs, Is.Null);
            Assert.That(indexed.UnstableRate, Is.Null);
        }

        [Test]
        public async Task ReadOnlyDatabaseAndNonPersistentScannerPerformZeroWritesAndCreateNoReplaysFolder()
        {
            string roRoot = Path.Combine(root, "readonly-isolation");
            Directory.CreateDirectory(roRoot);

            using (var roDb = OpenRtDatabase.Open(roRoot, writable: false))
            {
                Assert.That(roDb.IsWritable, Is.False);
                var roStore = new PlayStore(roDb);
                var sample = new PlayRecord
                {
                    ReplayPath = "Replays/2026-09/sample.ortr",
                    ReplaySha256 = new string('a', 64),
                    ChartHash = new string('b', 64),
                    PlayedAtUtc = "2026-09-02T10:00:00Z",
                    Grade = "S",
                    R7Grade = "S"
                };

                Assert.That(roStore.TryEnqueueUpsert(sample), Is.False);
                await roStore.UpsertAsync(sample);
                await roStore.UpdateFilesAsync(new[] { new PlayFileChange(sample.ReplayPath, sample.ReplayPath, 1, 1) });
                Assert.That(roStore.CountPlays(), Is.EqualTo(0));

                using var roScanner = new ReplayRepairScanner(roRoot, roStore, persist: true);
                Assert.That(roScanner.ScanOnce(), Is.EqualTo(new ReplayRepairReport(0, 0, 0, 0, 0)));
                roScanner.Start();
                Assert.That(roScanner.WaitForIdle(HangGuard.Limit), Is.True, HangGuard.Message("the read-only scanner to go idle"));
            }

            Assert.That(File.Exists(OpenRtDatabase.PathIn(roRoot)), Is.False);
            Assert.That(Directory.Exists(ChartLibrary.ReplaysDirectory(roRoot)), Is.False);

            // Even on a writable DB, persist: false disables scanning and creates no Replays/ folder.
            string npRoot = Path.Combine(root, "non-persistent");
            using var writableDb = OpenRtDatabase.Open(npRoot, writable: true);
            var writableStore = new PlayStore(writableDb);
            using var npScanner = new ReplayRepairScanner(npRoot, writableStore, persist: false);
            Assert.That(npScanner.ScanOnce(), Is.EqualTo(new ReplayRepairReport(0, 0, 0, 0, 0)));
            npScanner.Start();
            Assert.That(npScanner.WaitForIdle(HangGuard.Limit), Is.True, HangGuard.Message("the scanner that does not persist to go idle"));
            Assert.That(Directory.Exists(ChartLibrary.ReplaysDirectory(npRoot)), Is.False);
        }

        [Test]
        public void ReplayPathHandlesCollisionsSanitizesSlugsNormalizesRelativePathsAndRejectsInvalidArguments()
        {
            Assert.That(ReplayPath.BuildSlug("  Crimson Pulse!! [Remix] 2026  "), Is.EqualTo("crimson-pulse-remix-2026"));
            Assert.That(ReplayPath.BuildSlug("   ---!!!   "), Is.EqualTo(ReplayPath.FallbackSlug));
            Assert.That(ReplayPath.BuildSlug(null), Is.EqualTo(ReplayPath.FallbackSlug));
            Assert.That(ReplayPath.BuildSlug("日本語タイトル"), Is.EqualTo(ReplayPath.FallbackSlug));

            string overlong = "a-very-long-song-title-that-definitely-exceeds-forty-eight-characters-total";
            string truncated = ReplayPath.BuildSlug(overlong);
            Assert.That(truncated.Length, Is.LessThanOrEqualTo(ReplayPath.MaxSlugLength));
            Assert.That(truncated.EndsWith('-'), Is.False);

            string sampleHash = "0123456789abcdef" + new string('0', 48);
            DateTimeOffset utc = new DateTimeOffset(2026, 11, 5, 9, 8, 7, TimeSpan.Zero);
            string expectedBase = "Replays/2026-11/20261105T090807Z-neon-drift-01234567.ortr";
            Assert.That(ReplayPath.BuildRelativePath(utc, "Neon Drift", sampleHash), Is.EqualTo(expectedBase));
            Assert.That(ReplayPath.BuildRelativePath(utc, "Neon Drift", sampleHash, 2), Is.EqualTo("Replays/2026-11/20261105T090807Z-neon-drift-01234567-2.ortr"));

            string nestedFull = Path.Combine(root, "Replays", "2026-11", "sample.ortr");
            string normalized = ReplayPath.NormalizeRelativePath(root, nestedFull);
            Assert.That(normalized, Is.EqualTo("Replays/2026-11/sample.ortr"));
            Assert.That(normalized, Does.Not.Contain("\\"));
            Assert.That(ReplayPath.ResolveFullPath(root, normalized), Is.EqualTo(Path.GetFullPath(nestedFull)));

            var hashEx = Assert.Throws<ArgumentException>(() => ReplayPath.BuildRelativePath(utc, "Neon", "short"));
            Assert.That(hashEx!.Message, Does.Contain("ERR_REPLAY_PATH_HASH_INVALID"));
            var suffixEx = Assert.Throws<ArgumentOutOfRangeException>(() => ReplayPath.BuildRelativePath(utc, "Neon", sampleHash, 1));
            Assert.That(suffixEx!.Message, Does.Contain("ERR_REPLAY_PATH_SUFFIX_INVALID"));

            // Writing the exact same replay 3 times produces base, -2, and -3 without overwriting prior files.
            var (set, diff) = CreateRatableChart();
            var replay = SimulateHumanPlay(set, diff, judgeLevel: 4, null, 1.0, 0, 0, 0, utc, "Mira");
            var w1 = ReplayPath.WriteAtomic(root, replay, "Neon Drift");
            var w2 = ReplayPath.WriteAtomic(root, replay, "Neon Drift");
            var w3 = ReplayPath.WriteAtomic(root, replay, "Neon Drift");

            string stem = w1.RelativePath[..^OrtrPackage.Extension.Length];
            Assert.That(w2.RelativePath, Is.EqualTo($"{stem}-2{OrtrPackage.Extension}"));
            Assert.That(w3.RelativePath, Is.EqualTo($"{stem}-3{OrtrPackage.Extension}"));
            Assert.That(w2.ReplaySha256, Is.EqualTo(w1.ReplaySha256));
            Assert.That(w3.ReplaySha256, Is.EqualTo(w1.ReplaySha256));
            Assert.That(File.Exists(w1.FullPath), Is.True);
            Assert.That(File.Exists(w2.FullPath), Is.True);
            Assert.That(File.Exists(w3.FullPath), Is.True);
            Assert.That(OrtrPackage.Read(w1.FullPath).ReplaySha256, Is.EqualTo(w1.ReplaySha256));
            Assert.That(OrtrPackage.Read(w3.FullPath).ReplaySha256, Is.EqualTo(w1.ReplaySha256));
        }

        private static (BeatmapSet Set, BeatmapDifficulty Diff) CreateRatableChart()
        {
            var set = new BeatmapSet
            {
                SetKey = "ms-crimson-pulse",
                HasStoryboard = true,
                Meta = new BeatmapMeta
                {
                    MapsetId = "ms-crimson-pulse",
                    SongName = "Crimson Pulse",
                    ArtistName = "Synthetic Ensemble",
                    Mapper = "Test Charter",
                    Bpm = 150.0,
                    AudioFile = "audio.mp3"
                },
                TimingPoints = new List<TimingPoint>
                {
                    new() { TimeSeconds = 0.0, Time = TimeSpan.Zero, Bpm = 150.0, TimeSignature = new[] { 4, 4 } }
                }
            };

            string[] patternKeys = { "A", "S", "D", "F", "J", "K", "L", ";" };
            var notes = new List<HitNote>();
            for (int i = 0; i < 16; i++)
            {
                int startMs = 1000 + i * 250;
                if (i == 4)
                {
                    notes.Add(new HitNote
                    {
                        Key = "D",
                        StartTime = ChartTime.FromMilliseconds(startMs),
                        EndTime = ChartTime.FromMilliseconds(startMs + 800),
                        TypeString = "hold"
                    });
                }
                else
                {
                    notes.Add(new HitNote
                    {
                        Key = patternKeys[i % patternKeys.Length],
                        StartTime = ChartTime.FromMilliseconds(startMs),
                        TypeString = "tap"
                    });
                }
            }

            var diff = new BeatmapDifficulty
            {
                ParentSet = set,
                DiffId = "diff-crimson-01",
                Name = "Expert",
                OverallDifficulty = 6.5,
                IsLoaded = true,
                TimingPoints = new List<TimingPoint>(set.TimingPoints),
                Notes = notes,
                TypingSections = new List<TypingSection>
                {
                    new() { StartTime = ChartTime.FromMilliseconds(5500), EndTime = ChartTime.FromMilliseconds(7200), Text = "pulse" }
                }
            };
            diff.Summarize();
            set.Difficulties.Add(diff);
            return (set, diff);
        }

        private static OrtrReplay SimulateHumanPlay(
            BeatmapSet set,
            BeatmapDifficulty diff,
            int? judgeLevel,
            double? odOverride,
            double playbackRate,
            int audioOffsetMs,
            int visualOffsetMs,
            int releaseOffsetMs,
            DateTimeOffset playedAtUtc,
            string? profileId)
        {
            var scores = new ScoreProcessor
            {
                OverallDifficulty = odOverride ?? diff.OverallDifficulty,
                MaxOverallDifficulty = odOverride.HasValue ? OdOverrideMod.Max : ScoreProcessor.ChartMaxOverallDifficulty,
                SpeedMultiplier = playbackRate,
                JudgeLevel = judgeLevel
            };

            int ratePermille = InputTiming.RateToPermille(playbackRate);
            long pressOffset = InputTiming.PressOffsetTicks(audioOffsetMs, ratePermille);
            long releaseOffsetTotal = InputTiming.ReleaseOffsetTotalTicks(audioOffsetMs, releaseOffsetMs, ratePermille);

            using var playfield = new PlayfieldDrawable(new SkinManager("TestSkins"), new RecordingSamplePlayer(), scores)
            {
                PlaybackRate = playbackRate,
                JudgementOffsetMs = InputTiming.TicksToMilliseconds(pressOffset),
                RenderOffsetMs = InputTiming.TicksToMilliseconds(InputTiming.PressOffsetTicks(audioOffsetMs + visualOffsetMs, ratePermille))
            };
            playfield.LoadDifficulty(diff);

            var activeMods = new List<string>();
            if (odOverride.HasValue)
                activeMods.Add(OdOverrideMod.Id);

            var recorder = new ReplayRecorder();
            Assert.That(
                recorder.Start(
                    set,
                    diff,
                    scores.TickWindows,
                    playbackRate,
                    audioOffsetMs,
                    visualOffsetMs,
                    releaseOffsetMs,
                    activeModIds: activeMods,
                    odOverride: odOverride,
                    profileId: profileId,
                    storyboardVisualsEnabled: true,
                    isAutoplay: false,
                    playedAtUtc: playedAtUtc,
                    gameVersion: "0.9.0-test"),
                Is.True);

            long BaseRaw(long targetJudgedMs) => targetJudgedMs * InputTiming.TicksPerMillisecond + pressOffset;
            void Press(string key, long rawTicks)
            {
                playfield.HandleKeyDown(key, InputTiming.TicksToMilliseconds(InputTiming.JudgedPressTicks(rawTicks, pressOffset)));
                recorder.RecordKeyDown(key, rawTicks);
            }
            void Release(string key, long rawTicks)
            {
                double judgedMs = InputTiming.TicksToMilliseconds(InputTiming.JudgedPressTicks(rawTicks, pressOffset));
                double releaseMs = InputTiming.TicksToMilliseconds(InputTiming.JudgedReleaseTicks(rawTicks, releaseOffsetTotal));
                playfield.HandleKeyUp(key, judgedMs, releaseMs);
                recorder.RecordKeyUp(key, rawTicks);
            }
            void TypeChar(char ch, long rawTicks)
            {
                playfield.HandleText(ch, InputTiming.TicksToMilliseconds(InputTiming.JudgedPressTicks(rawTicks, pressOffset)));
                recorder.RecordTypingChar(rawTicks, ch);
            }
            void Backspace(long rawTicks)
            {
                playfield.HandleBackspace(InputTiming.TicksToMilliseconds(InputTiming.JudgedPressTicks(rawTicks, pressOffset)));
                recorder.RecordTypingBackspace(rawTicks);
            }

            int[] errorsMs = { -4, 8, -14, 22, 4, 10, -8, 16, -24, 30, 2, -10, 14, -6, 26, -12 };
            for (int i = 0; i < diff.Notes.Count; i++)
            {
                var n = diff.Notes[i];
                long startMs = (long)Math.Round(n.StartTime.TotalMilliseconds);
                int err = errorsMs[i % errorsMs.Length];

                if (i == 4)
                {
                    Press(n.Key, BaseRaw(startMs + err));
                    continue;
                }
                if (i == 6)
                {
                    long pauseRaw = BaseRaw(2400);
                    recorder.BeginPause(pauseRaw, 1000.0);
                    playfield.PauseHolds(InputTiming.TicksToMilliseconds(InputTiming.JudgedPressTicks(pauseRaw, pressOffset)));
                    Release("D", pauseRaw);
                    recorder.EndPause(1850.0);
                    playfield.ResumeHolds();
                    Press("D", BaseRaw(2430));
                }

                Press(n.Key, BaseRaw(startMs + err));
                if (i == 7)
                {
                    long holdTailRaw = BaseRaw(2795) + (releaseOffsetTotal - pressOffset);
                    Release("D", holdTailRaw);
                    Release(n.Key, Math.Max(holdTailRaw + 100_000, BaseRaw(startMs + 60)));
                }
                else
                {
                    Release(n.Key, BaseRaw(startMs + 60));
                }
            }

            TypeChar('p', BaseRaw(5700));
            TypeChar('x', BaseRaw(5800));
            Backspace(BaseRaw(5900));
            TypeChar('u', BaseRaw(6000));
            TypeChar('l', BaseRaw(6100));
            TypeChar('s', BaseRaw(6200));
            TypeChar('e', BaseRaw(6300));

            playfield.MissUnjudged(InputTiming.TicksToMilliseconds(InputTiming.JudgedPressTicks(BaseRaw(7500), pressOffset)));
            return recorder.Finish(scores)!;
        }

        private static string SeedScaleDatabase(string scaleRoot, int targetSets, int targetCharts, int targetPlays, int hotChartPlays)
        {
            int twoDiffSets = targetCharts - targetSets;
            var upserts = new Dictionary<string, ChartIndexEntry>(targetSets, StringComparer.Ordinal);
            var chartHashes = new List<string>(targetCharts);

            for (int i = 0; i < targetSets; i++)
            {
                string setKey = $"scale-set-{i:D4}";
                string archivePath = Path.GetFullPath(Path.Combine(scaleRoot, "Beatmaps", $"{setKey}.rtm"));
                int diffCount = i < twoDiffSets ? 2 : 1;
                var entry = new ChartIndexEntry
                {
                    Length = 1024 + i,
                    WriteTicks = 638_700_000_000_000_000L + i,
                    SetKey = setKey,
                    AudioEntryName = "audio.mp3",
                    BackgroundEntryName = "bg.jpg",
                    Meta = new BeatmapMeta
                    {
                        MapsetId = setKey,
                        SongName = $"Scale Track {i:D4}",
                        ArtistName = $"Artist {i % 64:D2}",
                        Mapper = $"Mapper {i % 32:D2}",
                        Bpm = 120.0 + (i % 80),
                        AudioFile = "audio.mp3",
                        BackgroundFiles = new List<string> { "bg.jpg" },
                        TimingPoints = new List<TimingPoint>
                        {
                            new() { TimeSeconds = 0.0, Time = TimeSpan.Zero, Bpm = 120.0 + (i % 80), TimeSignature = new[] { 4, 4 } }
                        }
                    }
                };

                for (int d = 0; d < diffCount; d++)
                {
                    int chartIndex = chartHashes.Count;
                    string hash = chartIndex.ToString("x64", CultureInfo.InvariantCulture);
                    chartHashes.Add(hash);
                    entry.Difficulties.Add(new DifficultySummary
                    {
                        EntryName = $"diff-{d}.rtm.json",
                        DiffId = $"{setKey}-d{d}",
                        Name = d == 0 ? "Normal" : "Hard",
                        ChartHash = hash,
                        OverallDifficulty = 5.0 + d * 2.0,
                        StarRating = 3.0 + d * 1.5,
                        NoteCount = 300 + d * 150,
                        TapCount = 260 + d * 120,
                        HoldCount = 30 + d * 20,
                        CatchCount = 10 + d * 10,
                        TypingSectionCount = d,
                        Length = TimeSpan.FromSeconds(90 + d * 15)
                    });
                }

                upserts[archivePath] = entry;
            }

            string hotChartHash = chartHashes[0];
            using var db = OpenRtDatabase.Open(scaleRoot);
            new LibraryStore(db).ApplyChanges(upserts, Array.Empty<string>());

            var rng = new Random(0x5CA1E001);
            db.ExecuteWriteTransaction((conn, tx) =>
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO plays (
                        replay_path, replay_sha256, file_length, write_ticks, chart_hash,
                        played_at_utc, game_version, origin, ruleset, rules_version,
                        score, accuracy, accuracy_e5, max_combo, grade,
                        marvelous, perfect, great, good, bad, miss,
                        judge_level, overall_difficulty, rate_permille, mods,
                        r7_score, r7_accuracy, r7_accuracy_e5, r7_grade,
                        r7_marvelous, r7_perfect, r7_great, r7_good, r7_bad, r7_miss
                    ) VALUES (
                        $path, $sha, 2048, $wt, $hash,
                        $played, '0.9.0', 0, 0, 'draft',
                        $score, $acc, $acce5, $combo, 'S',
                        200, 50, 10, 2, 1, 0,
                        4, 6.0, 1000, '',
                        $j4score, $j4acc, $j4acce5, 'S',
                        195, 55, 10, 2, 1, 0
                    );
                    """;
                var pPath = cmd.Parameters.Add("$path", SqliteType.Text);
                var pSha = cmd.Parameters.Add("$sha", SqliteType.Text);
                var pWt = cmd.Parameters.Add("$wt", SqliteType.Integer);
                var pHash = cmd.Parameters.Add("$hash", SqliteType.Text);
                var pPlayed = cmd.Parameters.Add("$played", SqliteType.Text);
                var pScore = cmd.Parameters.Add("$score", SqliteType.Integer);
                var pAcc = cmd.Parameters.Add("$acc", SqliteType.Real);
                var pAccE5 = cmd.Parameters.Add("$acce5", SqliteType.Integer);
                var pCombo = cmd.Parameters.Add("$combo", SqliteType.Integer);
                var pJ4Score = cmd.Parameters.Add("$j4score", SqliteType.Integer);
                var pJ4Acc = cmd.Parameters.Add("$j4acc", SqliteType.Real);
                var pJ4AccE5 = cmd.Parameters.Add("$j4acce5", SqliteType.Integer);
                cmd.Prepare();

                DateTime baseUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                for (int i = 0; i < targetPlays; i++)
                {
                    string chartHash = i < hotChartPlays
                        ? hotChartHash
                        : chartHashes[1 + ((i - hotChartPlays) % (chartHashes.Count - 1))];
                    long score = 100_000 + rng.Next(0, 900_000);
                    long j4Score = 100_000 + rng.Next(0, 900_000);
                    long accE5 = 8_500_000 + rng.Next(0, 1_500_001);
                    long j4AccE5 = 8_500_000 + rng.Next(0, 1_500_001);

                    pPath.Value = $"Replays/2026-01/play-{i:D6}.ortr";
                    pSha.Value = i.ToString("x64", CultureInfo.InvariantCulture);
                    pWt.Value = 638_700_000_000_000_000L + i;
                    pHash.Value = chartHash;
                    pPlayed.Value = baseUtc.AddSeconds(i).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
                    pScore.Value = score;
                    pAcc.Value = accE5 / 100_000.0;
                    pAccE5.Value = accE5;
                    pCombo.Value = 50 + (i % 400);
                    pJ4Score.Value = j4Score;
                    pJ4Acc.Value = j4AccE5 / 100_000.0;
                    pJ4AccE5.Value = j4AccE5;
                    cmd.ExecuteNonQuery();
                }
            });

            return hotChartHash;
        }

        private static string ExplainQueryPlan(SqliteConnection conn, string sql, string chartHash)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "EXPLAIN QUERY PLAN " + sql;
            cmd.Parameters.AddWithValue("$chart_hash", chartHash);
            var lines = new List<string>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                lines.Add(reader.GetString(3));
            return string.Join("\n", lines);
        }

        private static void AssertPlayRecordBitExact(PlayRecord actual, PlayRecord expected)
        {
            Assert.That(actual.ReplayPath, Is.EqualTo(expected.ReplayPath));
            Assert.That(actual.ReplaySha256, Is.EqualTo(expected.ReplaySha256));
            Assert.That(actual.FileLength, Is.EqualTo(expected.FileLength));
            Assert.That(actual.WriteTicks, Is.EqualTo(expected.WriteTicks));
            Assert.That(actual.ChartHash, Is.EqualTo(expected.ChartHash));
            Assert.That(actual.OnlineMapId, Is.EqualTo(expected.OnlineMapId));
            Assert.That(actual.OnlineChartId, Is.EqualTo(expected.OnlineChartId));
            Assert.That(actual.ChartName, Is.EqualTo(expected.ChartName));
            Assert.That(actual.Player, Is.EqualTo(expected.Player));
            Assert.That(actual.ProfileId, Is.EqualTo(expected.ProfileId));
            Assert.That(actual.BmsMd5, Is.EqualTo(expected.BmsMd5));
            Assert.That(actual.PlayedAtUtc, Is.EqualTo(expected.PlayedAtUtc));
            Assert.That(actual.GameVersion, Is.EqualTo(expected.GameVersion));
            Assert.That(actual.Origin, Is.EqualTo(expected.Origin));
            Assert.That(actual.Ruleset, Is.EqualTo(expected.Ruleset));
            Assert.That(actual.RulesVersion, Is.EqualTo(expected.RulesVersion));
            Assert.That(actual.Score, Is.EqualTo(expected.Score));
            AssertDoubleBitExact(actual.Accuracy, expected.Accuracy, nameof(PlayRecord.Accuracy));
            Assert.That(actual.AccuracyE5, Is.EqualTo(expected.AccuracyE5));
            Assert.That(actual.MaxCombo, Is.EqualTo(expected.MaxCombo));
            Assert.That(actual.Grade, Is.EqualTo(expected.Grade));
            Assert.That(actual.Marvelous, Is.EqualTo(expected.Marvelous));
            Assert.That(actual.Perfect, Is.EqualTo(expected.Perfect));
            Assert.That(actual.Great, Is.EqualTo(expected.Great));
            Assert.That(actual.Good, Is.EqualTo(expected.Good));
            Assert.That(actual.Bad, Is.EqualTo(expected.Bad));
            Assert.That(actual.Miss, Is.EqualTo(expected.Miss));
            Assert.That(actual.JudgeLevel, Is.EqualTo(expected.JudgeLevel));
            AssertDoubleBitExact(actual.OverallDifficulty, expected.OverallDifficulty, nameof(PlayRecord.OverallDifficulty));
            AssertNullableDoubleBitExact(actual.OdOverride, expected.OdOverride, nameof(PlayRecord.OdOverride));
            Assert.That(actual.RatePermille, Is.EqualTo(expected.RatePermille));
            Assert.That(actual.Mods, Is.EqualTo(expected.Mods));
            Assert.That(actual.AudioOffsetMs, Is.EqualTo(expected.AudioOffsetMs));
            Assert.That(actual.VisualOffsetMs, Is.EqualTo(expected.VisualOffsetMs));
            Assert.That(actual.ReleaseOffsetMs, Is.EqualTo(expected.ReleaseOffsetMs));
            Assert.That(actual.StoryboardVisuals, Is.EqualTo(expected.StoryboardVisuals));
            AssertNullableDoubleBitExact(actual.RhythmScore, expected.RhythmScore, nameof(PlayRecord.RhythmScore));
            AssertNullableDoubleBitExact(actual.Pp, expected.Pp, nameof(PlayRecord.Pp));
            AssertNullableDoubleBitExact(actual.MeanErrorMs, expected.MeanErrorMs, nameof(PlayRecord.MeanErrorMs));
            AssertNullableDoubleBitExact(actual.UnstableRate, expected.UnstableRate, nameof(PlayRecord.UnstableRate));
            Assert.That(actual.R7Score, Is.EqualTo(expected.R7Score));
            AssertDoubleBitExact(actual.R7Accuracy, expected.R7Accuracy, nameof(PlayRecord.R7Accuracy));
            Assert.That(actual.R7AccuracyE5, Is.EqualTo(expected.R7AccuracyE5));
            Assert.That(actual.R7Grade, Is.EqualTo(expected.R7Grade));
            Assert.That(actual.R7Marvelous, Is.EqualTo(expected.R7Marvelous));
            Assert.That(actual.R7Perfect, Is.EqualTo(expected.R7Perfect));
            Assert.That(actual.R7Great, Is.EqualTo(expected.R7Great));
            Assert.That(actual.R7Good, Is.EqualTo(expected.R7Good));
            Assert.That(actual.R7Bad, Is.EqualTo(expected.R7Bad));
            Assert.That(actual.R7Miss, Is.EqualTo(expected.R7Miss));
        }

        private static void AssertDoubleBitExact(double actual, double expected, string field)
        {
            Assert.That(
                BitConverter.DoubleToInt64Bits(actual),
                Is.EqualTo(BitConverter.DoubleToInt64Bits(expected)),
                $"Field {field} differed: actual={actual:R}, expected={expected:R}");
        }

        [Test]
        public async Task UpsertPreservesPlayerOnSameReplayReEvaluationAndUpdatesOnReplacement()
        {
            using var db = OpenRtDatabase.Open(root);
            var store = new PlayStore(db);
            const string replayPath = "Replays/2026-12/sample-play.ortr";
            string chartHash = new string('d', 64);
            string hashA = new string('1', 64);
            string hashB = new string('2', 64);
            string hashC = new string('3', 64);

            PlayRecord Make(string replaySha256, string? player, long score) => new()
            {
                ReplayPath = replayPath,
                ReplaySha256 = replaySha256,
                ChartHash = chartHash,
                Player = player,
                PlayedAtUtc = "2026-12-29T12:00:00Z",
                Score = score,
                Accuracy = 99.0,
                AccuracyE5 = 99_000_00,
                MaxCombo = 250,
                Grade = "S",
                RatePermille = 1000,
                R7Version = R7Evaluator.Version,
                R7Score = score,
                R7Accuracy = 99.0,
                R7AccuracyE5 = 99_000_00,
                R7Grade = "S"
            };

            await store.UpsertAsync(Make(hashA, "Nova", 950_000));
            PlayRecord initial = store.GetByReplayPath(replayPath)!;
            Assert.That(initial.Player, Is.EqualTo("Nova"));

            // Re-evaluating the same replay file without a player name (as ReplayRepairScanner does) keeps plays.player.
            await store.UpsertAsync(Make(hashA, null, 960_000));
            PlayRecord reEvaluated = store.GetByReplayPath(replayPath)!;
            Assert.Multiple(() =>
            {
                Assert.That(reEvaluated.Player, Is.EqualTo("Nova"));
                Assert.That(reEvaluated.Score, Is.EqualTo(960_000));
            });

            // A different replay file at the same path replaces plays.player, including clearing it to null.
            await store.UpsertAsync(Make(hashB, null, 910_000));
            PlayRecord replacedNull = store.GetByReplayPath(replayPath)!;
            Assert.Multiple(() =>
            {
                Assert.That(replacedNull.ReplaySha256, Is.EqualTo(hashB));
                Assert.That(replacedNull.Player, Is.Null);
            });

            await store.UpsertAsync(Make(hashC, "Aria", 970_000));
            PlayRecord replacedNamed = store.GetByReplayPath(replayPath)!;
            Assert.Multiple(() =>
            {
                Assert.That(replacedNamed.ReplaySha256, Is.EqualTo(hashC));
                Assert.That(replacedNamed.Player, Is.EqualTo("Aria"));
            });
        }

        [Test]
        public async Task PlayStoreStripsSpeedModNamesAndQueriesByRateOrRhythmScore()
        {
            using var db = OpenRtDatabase.Open(root);
            var store = new PlayStore(db);
            string hash = new string('c', 64);

            PlayRecord Make(string name, int ratePermille, long score, long r7AccE5, double rhythmScore, string mods) => new()
            {
                ReplayPath = $"Replays/2026-12/{name}.ortr",
                ReplaySha256 = new string(name[0], 64),
                ChartHash = hash,
                PlayedAtUtc = "2026-12-29T12:00:00Z",
                Score = score,
                Accuracy = r7AccE5 / 100_000.0,
                AccuracyE5 = r7AccE5,
                MaxCombo = 200,
                Grade = "S",
                RatePermille = ratePermille,
                Mods = mods,
                RhythmScore = rhythmScore,
                R7Version = R7Evaluator.Version,
                R7Score = score,
                R7Accuracy = r7AccE5 / 100_000.0,
                R7AccuracyE5 = r7AccE5,
                R7Grade = "S"
            };

            await store.UpsertAsync(Make("slow", 750, 990_000, 99_500_00, 14.2, "HT,half-time,daycore,DC,mirror"));
            await store.UpsertAsync(Make("normal", 1000, 960_000, 98_000_00, 21.5, "double-time,DT"));
            await store.UpsertAsync(Make("fast", 1500, 940_000, 96_500_00, 31.8, "NC,nightcore,od-override=8.5"));
            await store.UpsertAsync(Make("fast-low", 1500, 880_000, 93_000_00, 26.0, ""));

            Assert.That(store.GetByReplayPath("Replays/2026-12/slow.ortr")!.Mods, Is.EqualTo("mirror"));
            Assert.That(store.GetByReplayPath("Replays/2026-12/normal.ortr")!.Mods, Is.EqualTo(""));
            Assert.That(store.GetByReplayPath("Replays/2026-12/fast.ortr")!.Mods, Is.EqualTo("od-override=8.5"));

            var at1500 = store.GetTopPlaysForChartAtRate(hash, 1500);
            Assert.That(at1500.Select(r => r.ReplayPath), Is.EqualTo(new[]
            {
                "Replays/2026-12/fast.ortr",
                "Replays/2026-12/fast-low.ortr"
            }));

            var at750 = store.GetTopPlaysForChartAtRate(hash, 750);
            Assert.That(at750.Select(r => r.ReplayPath), Is.EqualTo(new[] { "Replays/2026-12/slow.ortr" }));

            var allByRhythmScore = store.GetTopPlaysForChartByRhythmScore(hash);
            Assert.That(allByRhythmScore.Select(r => r.ReplayPath), Is.EqualTo(new[]
            {
                "Replays/2026-12/fast.ortr",
                "Replays/2026-12/fast-low.ortr",
                "Replays/2026-12/normal.ortr",
                "Replays/2026-12/slow.ortr"
            }));
        }

        private static void AssertNullableDoubleBitExact(double? actual, double? expected, string field)
        {
            Assert.That(actual.HasValue, Is.EqualTo(expected.HasValue), $"Field {field} nullability differed.");
            if (expected.HasValue)
                AssertDoubleBitExact(actual!.Value, expected.Value, field);
        }
    }
}
