using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using NUnit.Framework;
using OpenRT.Storage;

namespace OpenRT.Tests.Storage
{
    [TestFixture]
    public class StorageConcurrencyPropertyTests
    {
        private const int PropertyIterations = 1000;
        private const int TimeoutBudgetMs = HangGuard.LimitMs;
        private const ulong BaseSeed = 20261121UL;
        private const int ShrinkBudget = 200;

        private string root = "";

        private sealed record PropertyFailure(string Kind, string Detail);

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-storage-prop-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private static ulong SplitMix64(ulong x)
        {
            x += 0x9E3779B97F4A7C15UL;
            x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
            x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
            return x ^ (x >> 31);
        }

        private static Random CreateRng(int run, int domainTag)
        {
            ulong mixed = SplitMix64(BaseSeed ^ ((ulong)(uint)domainTag << 32) ^ (uint)run);
            return new Random(unchecked((int)(mixed ^ (mixed >> 32))));
        }

        private static void AssertWithinBudget(Stopwatch sw, int completed, string stage)
        {
            Assert.That(
                sw.ElapsedMilliseconds,
                Is.LessThan(TimeoutBudgetMs),
                HangGuard.Message($"{stage} to finish; {completed} iteration(s) done"));
        }

        private static async Task ForAllAsync<T>(
            string propertyName,
            int seedDomain,
            int cases,
            Stopwatch sw,
            Func<Random, int, T> generate,
            Func<T, Task<PropertyFailure?>> check,
            Func<T, IEnumerable<T>> shrinkCandidates) where T : notnull
        {
            CancellationToken cancelToken = TestContext.CurrentContext.CancellationToken;
            for (int i = 0; i < cases; i++)
            {
                if (cancelToken.IsCancellationRequested || sw.ElapsedMilliseconds >= TimeoutBudgetMs)
                    Assert.Fail(HangGuard.Message($"{propertyName} to finish; it stopped at case {i}/{cases}"));

                T generated = generate(CreateRng(i, seedDomain), i);
                PropertyFailure? failure = await SafeCheckAsync(check, generated).ConfigureAwait(false);
                if (failure != null)
                {
                    var (minimal, minimalFailure, replays) = await ShrinkAsync(generated, failure, check, shrinkCandidates, sw).ConfigureAwait(false);
                    Assert.Fail(
                        $"{propertyName} failed at case {i} (seed domain {seedDomain}, shrunk in {replays} replay(s)).\n" +
                        $"Minimal failing counterexample: {minimal}\n" +
                        $"Minimal failure: [{minimalFailure.Kind}] {minimalFailure.Detail}\n" +
                        $"Initial generated case: {generated}\n" +
                        $"Initial failure: [{failure.Kind}] {failure.Detail}");
                }
            }
        }

        private static async Task<PropertyFailure?> SafeCheckAsync<T>(Func<T, Task<PropertyFailure?>> check, T value)
        {
            try
            {
                return await check(value).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not AssertionException)
            {
                return new PropertyFailure("UnhandledException:" + ex.GetType().Name, ex.Message);
            }
        }

        private static async Task<(T Value, PropertyFailure Failure, int Replays)> ShrinkAsync<T>(
            T value,
            PropertyFailure failure,
            Func<T, Task<PropertyFailure?>> check,
            Func<T, IEnumerable<T>> shrinkCandidates,
            Stopwatch sw)
        {
            int replays = 0;
            bool improved = true;
            while (improved && replays < ShrinkBudget && sw.ElapsedMilliseconds < TimeoutBudgetMs)
            {
                improved = false;
                foreach (T candidate in shrinkCandidates(value))
                {
                    if (++replays > ShrinkBudget || sw.ElapsedMilliseconds >= TimeoutBudgetMs)
                        break;
                    PropertyFailure? candidateFailure = await SafeCheckAsync(check, candidate).ConfigureAwait(false);
                    if (candidateFailure == null || candidateFailure.Kind != failure.Kind)
                        continue;
                    value = candidate;
                    failure = candidateFailure;
                    improved = true;
                    break;
                }
            }
            return (value, failure, replays);
        }

        [Test]
        [CancelAfter(TimeoutBudgetMs)]
        public async Task ConcurrentReadersAndBatchFlushDisposeCycles_PreserveCommitsWithoutBusyOrDisposedLeaks()
        {
            var sw = Stopwatch.StartNew();
            string dbDir = Path.Combine(root, "inv1-cycles");
            var expectedKeys = new HashSet<string>(StringComparer.Ordinal);
            var errors = new ConcurrentQueue<string>();
            var reports = new ConcurrentQueue<string>();
            int totalOpsExecuted = 0;

            using (var db = OpenRtDatabase.Open(dbDir))
            {
                const int cycles = 20;
                int[] capacities = { 8, 32, 128, 256, 512, 4096 };

                for (int cycle = 0; cycle < cycles; cycle++)
                {
                    AssertWithinBudget(sw, cycle, nameof(ConcurrentReadersAndBatchFlushDisposeCycles_PreserveCommitsWithoutBusyOrDisposedLeaks));
                    Random rng = CreateRng(cycle, domainTag: 1);
                    int capacity = capacities[rng.Next(capacities.Length)];
                    int producerCount = rng.Next(2, 6);
                    int opsPerProducer = rng.Next(15, 35);
                    int readerCount = rng.Next(2, 5);

                    var cycleAccepted = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
                    using var readersStop = new CancellationTokenSource();
                    var queue = new DatabaseWriteQueue(db, capacity: capacity, report: reports.Enqueue);
                    long baselineCount = expectedKeys.Count;

                    // Dedicated threads prevent tight-loop readers from starving async producer/flusher
                    // ThreadPool continuations on 2-vCPU CI runners.
                    Task[] readers = Enumerable.Range(0, readerCount).Select(r => Task.Factory.StartNew(() =>
                    {
                        long lastCount = baselineCount;
                        while (!readersStop.IsCancellationRequested && sw.ElapsedMilliseconds < TimeoutBudgetMs)
                        {
                            try
                            {
                                using var conn = db.CreateConnection();
                                long count = ScalarLong(conn, "SELECT COUNT(*) FROM map_sets;");
                                if (count < lastCount)
                                    errors.Enqueue($"Cycle {cycle} reader {r}: non-monotonic map_sets count {count} < {lastCount}.");
                                lastCount = count;

                                long orphans = ScalarLong(conn, "SELECT COUNT(*) FROM charts c LEFT JOIN map_sets m ON m.id = c.map_set_id WHERE m.id IS NULL;");
                                if (orphans != 0)
                                    errors.Enqueue($"Cycle {cycle} reader {r}: observed {orphans} orphan chart row(s).");
                            }
                            catch (Exception ex)
                            {
                                errors.Enqueue($"Cycle {cycle} reader {r}: {ex.GetType().Name}: {ex.Message}");
                                return;
                            }
                            Thread.Yield();
                        }
                    }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();

                    Task[] producers = Enumerable.Range(0, producerCount).Select(p => Task.Run(async () =>
                    {
                        Random pRng = CreateRng((cycle * 100) + p, domainTag: 11);
                        for (int seq = 0; seq < opsPerProducer; seq++)
                        {
                            string key = $"c{cycle}-p{p}-s{seq}";
                            string path = $"/tmp/{key}.rtm";
                            bool useTry = pRng.Next(3) == 0;
                            Interlocked.Increment(ref totalOpsExecuted);
                            if (useTry)
                            {
                                if (queue.TryEnqueue((conn, tx) => InsertSetWithChildren(conn, tx, key, path)))
                                    cycleAccepted.TryAdd(key, 0);
                            }
                            else
                            {
                                await queue.EnqueueAsync((conn, tx) => InsertSetWithChildren(conn, tx, key, path)).ConfigureAwait(false);
                                cycleAccepted.TryAdd(key, 0);
                            }
                        }
                    })).ToArray();

                    using var flushStop = new CancellationTokenSource();
                    Task[] flushers = Enumerable.Range(0, 2).Select(f => Task.Run(async () =>
                    {
                        while (!flushStop.IsCancellationRequested && sw.ElapsedMilliseconds < TimeoutBudgetMs)
                        {
                            try
                            {
                                await queue.FlushAsync().ConfigureAwait(false);
                            }
                            catch (Exception ex)
                            {
                                errors.Enqueue($"Cycle {cycle} flusher {f}: {ex.GetType().Name}: {ex.Message}");
                                return;
                            }
                            await Task.Yield();
                        }
                    })).ToArray();

                    try
                    {
                        await HangGuard.Within(Task.WhenAll(producers), "the producers to finish").ConfigureAwait(false);
                        await HangGuard.Within(queue.FlushAsync(), "the flush after the producers").ConfigureAwait(false);

                        // Keep flushers & readers running across Dispose() to prove zero ObjectDisposedException / SQLITE_BUSY leaks.
                        queue.Dispose();
                        flushStop.Cancel();
                        await HangGuard.Within(Task.WhenAll(flushers), "the flushers to stop").ConfigureAwait(false);
                        await HangGuard.Within(queue.FlushAsync(), "the flush after Dispose").ConfigureAwait(false);

                        readersStop.Cancel();
                        await HangGuard.Within(Task.WhenAll(readers), "the readers to stop").ConfigureAwait(false);
                    }
                    finally
                    {
                        flushStop.Cancel();
                        readersStop.Cancel();
                        queue.Dispose();
                    }

                    foreach (string key in cycleAccepted.Keys)
                        expectedKeys.Add(key);

                    using var verifyConn = db.CreateConnection();
                    long actualSets = ScalarLong(verifyConn, "SELECT COUNT(*) FROM map_sets;");
                    long actualCharts = ScalarLong(verifyConn, "SELECT COUNT(*) FROM charts;");
                    Assert.That(actualSets, Is.EqualTo(expectedKeys.Count), $"Cycle {cycle} lost or duplicated map_sets.");
                    Assert.That(actualCharts, Is.EqualTo(expectedKeys.Count * 2L), $"Cycle {cycle} lost or duplicated charts.");
                }

                using var finalConn = db.CreateConnection();
                Assert.That(ReadMapSetKeys(finalConn), Is.EqualTo(expectedKeys.OrderBy(k => k, StringComparer.Ordinal).ToList()));
            }

            Assert.That(errors, Is.Empty, string.Join(Environment.NewLine, errors.Take(10)));
            Assert.That(reports, Is.Empty, string.Join(Environment.NewLine, reports.Take(10)));
            Assert.That(totalOpsExecuted, Is.GreaterThanOrEqualTo(600));
            Directory.Delete(dbDir, recursive: true);
            Assert.That(Directory.Exists(dbDir), Is.False);
            AssertWithinBudget(sw, totalOpsExecuted, nameof(ConcurrentReadersAndBatchFlushDisposeCycles_PreserveCommitsWithoutBusyOrDisposedLeaks));
        }

        private enum BatchOpKind
        {
            HealthyTryEnqueue,
            HealthyEnqueueAsync,
            PreCancelledEnqueueAsync,
            QueuedThenCancelledEnqueueAsync,
            CancelledByPoisonSiblingEnqueueAsync,
            PoisonThrowTryEnqueue,
            PoisonThrowEnqueueAsync,
            PoisonSqlConstraintEnqueueAsync,
            FlushBarrier
        }

        private sealed record BatchCase(int SeedIndex, bool UseGate, IReadOnlyList<BatchOpKind> Ops)
        {
            public override string ToString() =>
                $"BatchCase(seedIndex={SeedIndex}, useGate={UseGate}, ops=[{string.Join(", ", Ops)}])";
        }

        private static BatchCase GenerateBatchCase(Random rng, int run)
        {
            bool useGate = rng.Next(4) != 0;
            int count = rng.Next(1, 9);
            var ops = new BatchOpKind[count];
            for (int i = 0; i < count; i++)
                ops[i] = (BatchOpKind)rng.Next(9);
            return new BatchCase(run, useGate, ops);
        }

        private static IEnumerable<BatchCase> ShrinkBatchCase(BatchCase c)
        {
            if (!c.UseGate)
                yield return c with { UseGate = true };

            if (c.Ops.Count > 1)
            {
                for (int removeAt = 0; removeAt < c.Ops.Count; removeAt++)
                {
                    var reduced = new List<BatchOpKind>(c.Ops.Count - 1);
                    for (int i = 0; i < c.Ops.Count; i++)
                    {
                        if (i != removeAt)
                            reduced.Add(c.Ops[i]);
                    }
                    yield return c with { Ops = reduced };
                }
            }
        }

        private int batchExecutionTag;

        [Test]
        [CancelAfter(TimeoutBudgetMs)]
        public async Task PoisonBatchAndCancellationProperty_1000SeededBatchesIsolateFaultsAndPreserveHealthySiblings()
        {
            var sw = Stopwatch.StartNew();
            string dbDir = Path.Combine(root, "inv2-poison-prop");
            var reports = new ConcurrentQueue<string>();

            string dbPath;
            using (var db = OpenRtDatabase.Open(dbDir))
            {
                dbPath = db.DatabasePath;
                using var ambientReader = db.CreateConnection();
                using var queue = new DatabaseWriteQueue(db, capacity: 64, report: reports.Enqueue);
                await ForAllAsync(
                    nameof(PoisonBatchAndCancellationProperty_1000SeededBatchesIsolateFaultsAndPreserveHealthySiblings),
                    seedDomain: 201,
                    cases: PropertyIterations,
                    sw: sw,
                    generate: GenerateBatchCase,
                    check: batchCase => RunBatchCaseAsync(batchCase, db, queue, reports),
                    shrinkCandidates: ShrinkBatchCase).ConfigureAwait(false);
            }

            Assert.That(File.Exists(dbPath + "-wal"), Is.False);
            Assert.That(File.Exists(dbPath + "-shm"), Is.False);
            Directory.Delete(dbDir, recursive: true);
            Assert.That(Directory.Exists(dbDir), Is.False);
            AssertWithinBudget(sw, PropertyIterations, nameof(PoisonBatchAndCancellationProperty_1000SeededBatchesIsolateFaultsAndPreserveHealthySiblings));
        }

        private async Task<PropertyFailure?> RunBatchCaseAsync(
            BatchCase batchCase,
            OpenRtDatabase db,
            DatabaseWriteQueue queue,
            ConcurrentQueue<string> reports)
        {
            int runTag = Interlocked.Increment(ref batchExecutionTag);
            while (reports.TryDequeue(out _)) { }

            bool hasPoison = batchCase.Ops.Any(k => k is BatchOpKind.PoisonThrowTryEnqueue
                or BatchOpKind.PoisonThrowEnqueueAsync
                or BatchOpKind.PoisonSqlConstraintEnqueueAsync);

            using var gateEntered = new ManualResetEventSlim(false);
            using var gateRelease = new ManualResetEventSlim(false);
            Task? gateTask = null;
            if (batchCase.UseGate)
            {
                gateTask = queue.EnqueueAsync((_, _) =>
                {
                    gateEntered.Set();
                    if (!gateRelease.Wait(HangGuard.Limit))
                        throw new TimeoutException(HangGuard.Message("the batch gate to be released"));
                });
                if (!gateEntered.Wait(HangGuard.Limit))
                {
                    gateRelease.Set();
                    return new PropertyFailure("GateTimeout", HangGuard.Message("the writer thread to enter the gate"));
                }
            }

            // The writer thread goes through these while the case still adds more.
            var siblingCancelTokens = new ConcurrentQueue<CancellationTokenSource>();
            var allTokens = new List<CancellationTokenSource>();
            var recorded = new List<(BatchOpKind Kind, string Key, bool Accepted, Task? Task)>(batchCase.Ops.Count);
            Task? finalFlush = null;
            try
            {
                for (int i = 0; i < batchCase.Ops.Count; i++)
                {
                    BatchOpKind kind = batchCase.Ops[i];
                    string key = $"b{runTag}-i{i}";
                    string path = $"/tmp/{key}.rtm";
                    switch (kind)
                    {
                        case BatchOpKind.HealthyTryEnqueue:
                        {
                            bool accepted = queue.TryEnqueue((conn, tx) => InsertMapSet(conn, tx, key, path));
                            if (batchCase.UseGate && !accepted)
                                return new PropertyFailure("UnexpectedTryReject", $"TryEnqueue returned false under gate for {key}.");
                            recorded.Add((kind, key, accepted, null));
                            break;
                        }
                        case BatchOpKind.HealthyEnqueueAsync:
                            recorded.Add((kind, key, true, queue.EnqueueAsync((conn, tx) => InsertMapSet(conn, tx, key, path))));
                            break;
                        case BatchOpKind.PreCancelledEnqueueAsync:
                        {
                            var cts = new CancellationTokenSource();
                            allTokens.Add(cts);
                            cts.Cancel();
                            recorded.Add((kind, key, false, queue.EnqueueAsync((conn, tx) => InsertMapSet(conn, tx, key, path), cts.Token)));
                            break;
                        }
                        case BatchOpKind.QueuedThenCancelledEnqueueAsync:
                        {
                            var cts = new CancellationTokenSource();
                            allTokens.Add(cts);
                            Task t = queue.EnqueueAsync((conn, tx) => InsertMapSet(conn, tx, key, path), cts.Token);
                            cts.Cancel();
                            recorded.Add((kind, key, false, t));
                            break;
                        }
                        case BatchOpKind.CancelledByPoisonSiblingEnqueueAsync:
                        {
                            var cts = new CancellationTokenSource();
                            allTokens.Add(cts);
                            siblingCancelTokens.Enqueue(cts);
                            Task t = queue.EnqueueAsync((conn, tx) => InsertMapSet(conn, tx, key, path), cts.Token);
                            recorded.Add((kind, key, false, t));
                            break;
                        }
                        case BatchOpKind.PoisonThrowTryEnqueue:
                        {
                            bool accepted = queue.TryEnqueue((conn, tx) =>
                            {
                                InsertMapSet(conn, tx, key, path);
                                foreach (var s in siblingCancelTokens) s.Cancel();
                                throw new InvalidOperationException($"poison-try-{key}");
                            });
                            if (batchCase.UseGate && !accepted)
                                return new PropertyFailure("UnexpectedTryReject", $"TryEnqueue poison returned false under gate for {key}.");
                            recorded.Add((kind, key, accepted, null));
                            break;
                        }
                        case BatchOpKind.PoisonThrowEnqueueAsync:
                        {
                            Task t = queue.EnqueueAsync((conn, tx) =>
                            {
                                InsertMapSet(conn, tx, key, path);
                                foreach (var s in siblingCancelTokens) s.Cancel();
                                throw new InvalidOperationException($"poison-async-{key}");
                            });
                            recorded.Add((kind, key, true, t));
                            break;
                        }
                        case BatchOpKind.PoisonSqlConstraintEnqueueAsync:
                        {
                            Task t = queue.EnqueueAsync((conn, tx) =>
                            {
                                InsertMapSet(conn, tx, key, path);
                                foreach (var s in siblingCancelTokens) s.Cancel();
                                InsertChart(conn, tx, 999_999_999L, 0, $"bad-{key}", "Bad");
                            });
                            recorded.Add((kind, key, true, t));
                            break;
                        }
                        case BatchOpKind.FlushBarrier:
                            recorded.Add((kind, key, true, queue.FlushAsync()));
                            break;
                    }
                }

                finalFlush = queue.FlushAsync();
            }
            finally
            {
                gateRelease.Set();
            }

            if (gateTask != null)
                await HangGuard.Within(gateTask, "the gate write to finish").ConfigureAwait(false);
            await HangGuard.Within(finalFlush, "the final flush").ConfigureAwait(false);
            var expectedCommitted = new HashSet<string>(StringComparer.Ordinal);
            var expectedAbsent = new HashSet<string>(StringComparer.Ordinal);
            int expectedReportCount = 0;

            try
            {
                foreach (var (kind, key, accepted, task) in recorded)
                {
                    switch (kind)
                    {
                        case BatchOpKind.HealthyTryEnqueue:
                            if (accepted) expectedCommitted.Add(key);
                            else expectedAbsent.Add(key);
                            break;

                        case BatchOpKind.HealthyEnqueueAsync:
                            await task!.ConfigureAwait(false);
                            expectedCommitted.Add(key);
                            break;

                        case BatchOpKind.PreCancelledEnqueueAsync:
                        case BatchOpKind.QueuedThenCancelledEnqueueAsync when batchCase.UseGate:
                        case BatchOpKind.CancelledByPoisonSiblingEnqueueAsync when batchCase.UseGate && hasPoison:
                            try
                            {
                                await task!.ConfigureAwait(false);
                                return new PropertyFailure("CancelledWriteCommitted", $"Op {kind} ({key}) completed instead of cancelling.");
                            }
                            catch (OperationCanceledException)
                            {
                                expectedAbsent.Add(key);
                            }
                            break;

                        case BatchOpKind.QueuedThenCancelledEnqueueAsync:
                        case BatchOpKind.CancelledByPoisonSiblingEnqueueAsync:
                            try
                            {
                                await task!.ConfigureAwait(false);
                                expectedCommitted.Add(key);
                            }
                            catch (OperationCanceledException)
                            {
                                expectedAbsent.Add(key);
                            }
                            break;

                        case BatchOpKind.PoisonThrowTryEnqueue:
                            expectedAbsent.Add(key);
                            if (accepted) expectedReportCount++;
                            break;

                        case BatchOpKind.PoisonThrowEnqueueAsync:
                            try
                            {
                                await task!.ConfigureAwait(false);
                                return new PropertyFailure("PoisonSucceeded", $"PoisonThrowEnqueueAsync ({key}) did not fault.");
                            }
                            catch (InvalidOperationException ex) when (ex.Message.Contains($"poison-async-{key}", StringComparison.Ordinal))
                            {
                                expectedAbsent.Add(key);
                            }
                            break;

                        case BatchOpKind.PoisonSqlConstraintEnqueueAsync:
                            try
                            {
                                await task!.ConfigureAwait(false);
                                return new PropertyFailure("PoisonConstraintSucceeded", $"PoisonSqlConstraintEnqueueAsync ({key}) did not fault.");
                            }
                            catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
                            {
                                expectedAbsent.Add(key);
                            }
                            break;

                        case BatchOpKind.FlushBarrier:
                            await task!.ConfigureAwait(false);
                            break;
                    }
                }
            }
            finally
            {
                foreach (var cts in allTokens)
                    cts.Dispose();
            }

            return VerifyBatchDbAndReports(db, runTag, expectedCommitted, expectedAbsent, reports, expectedReportCount);
        }
        private static PropertyFailure? VerifyBatchDbAndReports(
            OpenRtDatabase db,
            int runTag,
            HashSet<string> expectedCommitted,
            HashSet<string> expectedAbsent,
            ConcurrentQueue<string> reports,
            int expectedReportCount)
        {
            var actualReports = new List<string>();
            while (reports.TryDequeue(out string? msg))
                actualReports.Add(msg);

            if (actualReports.Count != expectedReportCount)
                return new PropertyFailure("ReportCountMismatch", $"Run {runTag}: expected {expectedReportCount} error report(s), got {actualReports.Count} ({string.Join(" | ", actualReports)}).");

            foreach (string msg in actualReports)
            {
                if (!msg.Contains("ERR_DB_WRITE_FAILED", StringComparison.Ordinal))
                    return new PropertyFailure("MissingErrorCodeInReport", $"Unexpected report text: {msg}");
            }

            using var conn = db.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT set_key FROM map_sets WHERE set_key >= $lo AND set_key < $hi;";
            cmd.Parameters.AddWithValue("$lo", $"b{runTag}-");
            cmd.Parameters.AddWithValue("$hi", $"b{runTag}.");
            var actualKeys = new HashSet<string>(StringComparer.Ordinal);
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                    actualKeys.Add(reader.GetString(0));
            }

            foreach (string key in expectedCommitted)
            {
                if (!actualKeys.Contains(key))
                    return new PropertyFailure("MissingCommittedSibling", $"Healthy accepted sibling '{key}' vanished from DB.");
            }
            foreach (string key in expectedAbsent)
            {
                if (actualKeys.Contains(key))
                    return new PropertyFailure("UnexpectedCommittedRow", $"Poison/cancelled/rejected row '{key}' leaked into DB.");
            }
            return null;
        }

        [Test]
        [CancelAfter(TimeoutBudgetMs)]
        public async Task BoundedBackpressureAndDisposeRace_DrainsAllAcceptedItemsAndReleasesHandlesImmediately()
        {
            var sw = Stopwatch.StartNew();
            int[] capacities = { 1, 2, 3, 4, 8, 16, 64, 256, 300 };
            const int cycles = 60;

            for (int cycle = 0; cycle < cycles; cycle++)
            {
                AssertWithinBudget(sw, cycle, nameof(BoundedBackpressureAndDisposeRace_DrainsAllAcceptedItemsAndReleasesHandlesImmediately));
                Random rng = CreateRng(cycle, domainTag: 202);
                int capacity = capacities[rng.Next(capacities.Length)];
                int spinBeforeDispose = rng.Next(0, 600);
                string cycleDir = Path.Combine(root, $"inv2-race-{cycle}");

                var acceptedKeys = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
                var rejectedOrPoisonKeys = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
                var unexpectedErrors = new ConcurrentQueue<string>();
                var reports = new ConcurrentQueue<string>();
                int acceptedTryPoisonCount = 0;

                using (var db = OpenRtDatabase.Open(cycleDir))
                {
                    var queue = new DatabaseWriteQueue(db, capacity: capacity, report: reports.Enqueue);
                    Task[] producers = Enumerable.Range(0, 4).Select(p => Task.Run(async () =>
                    {
                        Random pRng = CreateRng((cycle * 31) + p, domainTag: 203);
                        for (int seq = 0; seq < 30; seq++)
                        {
                            string key = $"r{cycle}-p{p}-s{seq}";
                            string path = $"/tmp/{key}.rtm";
                            int roll = pRng.Next(10);
                            if (roll < 5)
                            {
                                if (queue.TryEnqueue((conn, tx) => InsertMapSet(conn, tx, key, path)))
                                    acceptedKeys.TryAdd(key, 0);
                                else
                                    rejectedOrPoisonKeys.TryAdd(key, 0);
                            }
                            else if (roll == 5)
                            {
                                if (queue.TryEnqueue((conn, tx) => { InsertMapSet(conn, tx, key, path); throw new InvalidOperationException("race-try-poison"); }))
                                    Interlocked.Increment(ref acceptedTryPoisonCount);
                                rejectedOrPoisonKeys.TryAdd(key, 0);
                            }
                            else if (roll == 6)
                            {
                                try
                                {
                                    await queue.EnqueueAsync((conn, tx) => { InsertMapSet(conn, tx, key, path); throw new InvalidOperationException("race-async-poison"); }).ConfigureAwait(false);
                                    unexpectedErrors.Enqueue($"Cycle {cycle} {key}: async poison unexpectedly succeeded.");
                                }
                                catch (ObjectDisposedException) { rejectedOrPoisonKeys.TryAdd(key, 0); }
                                catch (InvalidOperationException) { rejectedOrPoisonKeys.TryAdd(key, 0); }
                            }
                            else
                            {
                                using var cts = new CancellationTokenSource();
                                if (roll == 7) cts.CancelAfter(0);
                                try
                                {
                                    await queue.EnqueueAsync((conn, tx) => InsertMapSet(conn, tx, key, path), cts.Token).ConfigureAwait(false);
                                    acceptedKeys.TryAdd(key, 0);
                                }
                                catch (ObjectDisposedException) { rejectedOrPoisonKeys.TryAdd(key, 0); }
                                catch (OperationCanceledException) { rejectedOrPoisonKeys.TryAdd(key, 0); }
                                catch (Exception ex) { unexpectedErrors.Enqueue($"Cycle {cycle} {key}: {ex.GetType().Name}: {ex.Message}"); }
                            }
                        }
                    })).ToArray();

                    Task flusher = Task.Run(async () =>
                    {
                        try { await queue.FlushAsync().ConfigureAwait(false); }
                        catch (Exception ex) { unexpectedErrors.Enqueue($"Cycle {cycle} FlushAsync: {ex.GetType().Name}: {ex.Message}"); }
                    });
                    Task disposer = Task.Run(() =>
                    {
                        if (spinBeforeDispose > 0) Thread.SpinWait(spinBeforeDispose);
                        queue.Dispose();
                    });

                    await HangGuard.Within(Task.WhenAll(producers.Append(flusher).Append(disposer)), $"the producers, the flush and Dispose in cycle {cycle}").ConfigureAwait(false);
                    Assert.That(unexpectedErrors, Is.Empty, string.Join(Environment.NewLine, unexpectedErrors.Take(10)));
                    Assert.That(reports, Has.Count.EqualTo(acceptedTryPoisonCount), $"Cycle {cycle} poison report count mismatch.");
                    Assert.That(queue.TryEnqueue((_, _) => { }), Is.False);
                    Assert.ThrowsAsync<ObjectDisposedException>(async () => await queue.EnqueueAsync((_, _) => { }));

                    using var verifyConn = db.CreateConnection();
                    List<string> actualDbKeys = ReadMapSetKeys(verifyConn);
                    Assert.That(actualDbKeys, Is.EquivalentTo(acceptedKeys.Keys), $"Cycle {cycle} accepted vs committed mismatch (cap={capacity}).");
                    foreach (string rejected in rejectedOrPoisonKeys.Keys)
                        Assert.That(actualDbKeys, Does.Not.Contain(rejected), $"Cycle {cycle} rejected/poison key '{rejected}' committed.");
                }

                Assert.That(File.Exists(Path.Combine(cycleDir, OpenRtDatabase.DatabaseFileName + "-wal")), Is.False);
                Assert.That(File.Exists(Path.Combine(cycleDir, OpenRtDatabase.DatabaseFileName + "-shm")), Is.False);
                Directory.Delete(cycleDir, recursive: true);
                Assert.That(Directory.Exists(cycleDir), Is.False, $"Cycle {cycle} directory failed immediate deletion after Dispose.");
            }

            await AssertMultiBatchGatedDisposeDrainAsync(sw).ConfigureAwait(false);
            AssertWithinBudget(sw, cycles, nameof(BoundedBackpressureAndDisposeRace_DrainsAllAcceptedItemsAndReleasesHandlesImmediately));
        }
        private async Task AssertMultiBatchGatedDisposeDrainAsync(Stopwatch sw)
        {
            string multiDir = Path.Combine(root, "inv2-multibatch-dispose");
            const int totalItems = DatabaseWriteQueue.MaxBatchSize + 96; // Forces >= 2 batches during Dispose drain.
            var expectedKeys = new List<string>();
            var reports = new ConcurrentQueue<string>();
            int expectedTryPoisons = 0;

            using (var db = OpenRtDatabase.Open(multiDir))
            {
                using var queue = new DatabaseWriteQueue(db, capacity: totalItems + 512, report: reports.Enqueue);
                using var gateEntered = new ManualResetEventSlim(false);
                using var gateRelease = new ManualResetEventSlim(false);
                using var disposeStarted = new ManualResetEventSlim(false);
                var asyncTasks = new List<(string Key, bool IsPoison, bool IsCancelled, Task Task)>();
                using var cancelledCts = new CancellationTokenSource();
                Task disposeTask;

                try
                {
                    Assert.That(queue.TryEnqueue((_, _) =>
                    {
                        gateEntered.Set();
                        if (!gateRelease.Wait(HangGuard.Limit))
                            throw new TimeoutException(HangGuard.Message("the multi-batch dispose gate to be released"));
                    }), Is.True);
                    HangGuard.Wait(gateEntered, "the writer thread to enter the multi-batch gate");

                    for (int i = 0; i < totalItems; i++)
                    {
                        string key = $"mb-{i:D4}";
                        string path = $"/tmp/{key}.rtm";
                        if (i % 50 == 13)
                        {
                            Assert.That(queue.TryEnqueue((conn, tx) =>
                            {
                                InsertMapSet(conn, tx, key, path);
                                throw new InvalidOperationException("mb-try-poison");
                            }), Is.True);
                            expectedTryPoisons++;
                        }
                        else if (i % 50 == 27)
                        {
                            Task t = queue.EnqueueAsync((conn, tx) => InsertMapSet(conn, tx, key, path), cancelledCts.Token);
                            asyncTasks.Add((key, false, true, t));
                        }
                        else if (i % 50 == 41)
                        {
                            Task t = queue.EnqueueAsync((conn, tx) =>
                            {
                                InsertMapSet(conn, tx, key, path);
                                throw new InvalidOperationException("mb-async-poison");
                            });
                            asyncTasks.Add((key, true, false, t));
                        }
                        else if (i % 2 == 0)
                        {
                            Assert.That(queue.TryEnqueue((conn, tx) => InsertMapSet(conn, tx, key, path)), Is.True);
                            expectedKeys.Add(key);
                        }
                        else
                        {
                            Task t = queue.EnqueueAsync((conn, tx) => InsertMapSet(conn, tx, key, path));
                            asyncTasks.Add((key, false, false, t));
                            expectedKeys.Add(key);
                        }
                    }

                    cancelledCts.Cancel();
                    disposeTask = Task.Factory.StartNew(() =>
                    {
                        disposeStarted.Set();
                        queue.Dispose();
                    }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                    HangGuard.Wait(disposeStarted, "Dispose to start");
                    while (queue.TryEnqueue((_, _) => { }) && sw.ElapsedMilliseconds < TimeoutBudgetMs)
                        Thread.Yield();
                    Assert.That(disposeTask.IsCompleted, Is.False);
                }
                finally
                {
                    gateRelease.Set();
                }

                await HangGuard.Within(disposeTask, "Dispose to drain the batches").ConfigureAwait(false);
                Assert.That(reports, Has.Count.EqualTo(expectedTryPoisons));
                foreach (var (_, isPoison, isCancelled, task) in asyncTasks)
                {
                    if (isCancelled) Assert.CatchAsync<OperationCanceledException>(async () => await task.ConfigureAwait(false));
                    else if (isPoison) Assert.ThrowsAsync<InvalidOperationException>(async () => await task.ConfigureAwait(false));
                    else await task.ConfigureAwait(false);
                }

                using var verifyConn = db.CreateConnection();
                Assert.That(ReadMapSetKeys(verifyConn), Is.EquivalentTo(expectedKeys));
            }

            Directory.Delete(multiDir, recursive: true);
            Assert.That(Directory.Exists(multiDir), Is.False);
        }

        [Test]
        [CancelAfter(TimeoutBudgetMs)]
        public async Task ConcurrentWritableOpenSchemaIdempotencyPreservesRowsAndSchema()
        {
            var sw = Stopwatch.StartNew();
            const int rounds = 20;
            const int openerThreads = 6;

            for (int round = 0; round < rounds; round++)
            {
                AssertWithinBudget(sw, round, nameof(ConcurrentWritableOpenSchemaIdempotencyPreservesRowsAndSchema));
                string dir = Path.Combine(root, $"inv3-idemp-{round}");
                Random rng = CreateRng(round, domainTag: 301);

                await RunBarrierOpenRaceAsync(dir, openerThreads, writable: true, expectedExistingKeys: Array.Empty<string>()).ConfigureAwait(false);

                int seedCount = rng.Next(1, 15);
                var expectedKeys = new List<string>(seedCount);
                using (var db = OpenRtDatabase.Open(dir))
                {
                    db.ExecuteWriteTransaction((conn, tx) =>
                    {
                        for (int i = 0; i < seedCount; i++)
                        {
                            string key = $"idemp-{round}-{i}";
                            expectedKeys.Add(key);
                            long setId = InsertSetWithChildren(conn, tx, key, $"/tmp/{key}.rtm");
                            Assert.That(setId, Is.GreaterThan(0));
                        }
                    });
                }

                await RunBarrierOpenRaceAsync(dir, openerThreads, writable: true, expectedExistingKeys: expectedKeys).ConfigureAwait(false);

                using (var verifyDb = OpenRtDatabase.Open(dir))
                using (var conn = verifyDb.CreateConnection())
                {
                    Assert.That(ScalarLong(conn, "PRAGMA user_version;"), Is.EqualTo(OpenRtDatabase.CurrentSchemaVersion));
                    Assert.That(ScalarString(conn, "PRAGMA journal_mode;"), Is.EqualTo("wal").IgnoreCase);
                    Assert.That(ScalarLong(conn, "PRAGMA foreign_keys;"), Is.EqualTo(1));
                    Assert.That(ReadMapSetKeys(conn), Is.EquivalentTo(expectedKeys));
                    Assert.That(ScalarLong(conn, "SELECT COUNT(*) FROM charts;"), Is.EqualTo(seedCount * 2L));
                }

                Directory.Delete(dir, recursive: true);
                Assert.That(Directory.Exists(dir), Is.False);
            }

            AssertWithinBudget(sw, rounds, nameof(ConcurrentWritableOpenSchemaIdempotencyPreservesRowsAndSchema));
        }

        private static async Task RunBarrierOpenRaceAsync(
            string dir,
            int threadCount,
            bool writable,
            IReadOnlyList<string> expectedExistingKeys)
        {
            using var barrier = new Barrier(threadCount);
            Task[] tasks = Enumerable.Range(0, threadCount).Select(_ => Task.Factory.StartNew(() =>
            {
                barrier.SignalAndWait(HangGuard.Limit);
                using var db = OpenRtDatabase.Open(dir, writable: writable);
                using var conn = db.CreateConnection();
                Assert.That(ScalarLong(conn, "PRAGMA user_version;"), Is.EqualTo(OpenRtDatabase.CurrentSchemaVersion));
                Assert.That(ScalarLong(conn, "PRAGMA foreign_keys;"), Is.EqualTo(1));
                if (writable)
                    Assert.That(ScalarString(conn, "PRAGMA journal_mode;"), Is.EqualTo("wal").IgnoreCase);
                Assert.That(ReadMapSetKeys(conn), Is.EquivalentTo(expectedExistingKeys));
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();

            await HangGuard.Within(Task.WhenAll(tasks), "the racing opens to finish").ConfigureAwait(false);
        }
        [Test]
        [CancelAfter(TimeoutBudgetMs)]
        public async Task ConcurrentReadOnlySnapshotIsolation_MissingAndWalPopulatedCreateZeroExtraFilesAndRejectWrites()
        {
            var sw = Stopwatch.StartNew();

            const int missingRounds = 125;
            const int threadsPerRound = 4;
            for (int round = 0; round < missingRounds; round++)
            {
                AssertWithinBudget(sw, round, "ReadOnlyMissing");
                Random rng = CreateRng(round, domainTag: 302);
                int mode = rng.Next(3);
                string targetDir = Path.Combine(root, $"inv3-missing-{round}");
                string[] expectedEntries = Array.Empty<string>();
                if (mode == 1)
                {
                    Directory.CreateDirectory(targetDir);
                }
                else if (mode == 2)
                {
                    Directory.CreateDirectory(targetDir);
                    string ambient = Path.Combine(targetDir, "library.json");
                    File.WriteAllText(ambient, "{\"chartFolders\":[]}");
                    expectedEntries = new[] { ambient };
                }

                Task[] probes = Enumerable.Range(0, threadsPerRound).Select(_ => Task.Run(async () =>
                {
                    using var ro = OpenRtDatabase.Open(targetDir, writable: false);
                    Assert.That(ro.IsWritable, Is.False);
                    using (var conn = ro.CreateConnection())
                    {
                        Assert.That(ScalarLong(conn, "PRAGMA user_version;"), Is.EqualTo(OpenRtDatabase.CurrentSchemaVersion));
                        Assert.That(ScalarLong(conn, "PRAGMA foreign_keys;"), Is.EqualTo(1));
                        Assert.That(ScalarLong(conn, "SELECT COUNT(*) FROM map_sets;"), Is.EqualTo(0));
                        Assert.That(ScalarLong(conn, "SELECT COUNT(*) FROM charts;"), Is.EqualTo(0));
                    }
                    await AssertReadOnlyRejectsEveryWriteAsync(ro).ConfigureAwait(false);
                })).ToArray();

                await HangGuard.Within(Task.WhenAll(probes), "the read-only probes to finish").ConfigureAwait(false);

                if (mode == 0)
                    Assert.That(Directory.Exists(targetDir), Is.False);
                else
                {
                    Assert.That(Directory.GetFileSystemEntries(targetDir), Is.EquivalentTo(expectedEntries));
                    Directory.Delete(targetDir, recursive: true);
                }
            }
            const int walDirs = 25;
            const int probesPerWalDir = 20;
            for (int w = 0; w < walDirs; w++)
            {
                AssertWithinBudget(sw, missingRounds + w, "ReadOnlyWalPopulated");
                Random rng = CreateRng(w, domainTag: 303);
                bool keepLiveUncheckpointedWal = (w % 2) == 1;
                int rowCount = rng.Next(2, 18);
                string walDir = Path.Combine(root, $"inv3-wal-{w}");

                OpenRtDatabase? liveDb = null;
                SqliteConnection? pinConn = null;
                SqliteTransaction? pinTx = null;
                var expectedKeys = new List<string>(rowCount);
                try
                {
                    liveDb = OpenRtDatabase.Open(walDir);
                    liveDb.ExecuteWriteTransaction((conn, tx) =>
                    {
                        string k0 = $"wal-{w}-seed";
                        expectedKeys.Add(k0);
                        InsertSetWithChildren(conn, tx, k0, $"/tmp/{k0}.rtm");
                    });

                    if (keepLiveUncheckpointedWal)
                    {
                        pinConn = liveDb.CreateConnection();
                        pinTx = pinConn.BeginTransaction(deferred: true);
                        _ = ScalarLong(pinConn, "SELECT COUNT(*) FROM map_sets;", pinTx);
                    }

                    using (var queue = new DatabaseWriteQueue(liveDb))
                    {
                        for (int i = 1; i < rowCount; i++)
                        {
                            string key = $"wal-{w}-{i}";
                            expectedKeys.Add(key);
                            await queue.EnqueueAsync((conn, tx) => InsertSetWithChildren(conn, tx, key, $"/tmp/{key}.rtm")).ConfigureAwait(false);
                        }
                        await queue.FlushAsync().ConfigureAwait(false);
                    }

                    if (keepLiveUncheckpointedWal)
                    {
                        string walFile = liveDb.DatabasePath + "-wal";
                        Assert.That(File.Exists(walFile), Is.True, "Expected live -wal file before snapshot probes.");
                        Assert.That(new FileInfo(walFile).Length, Is.GreaterThan(0), "Expected uncheckpointed frames in -wal.");
                    }
                    else
                    {
                        liveDb.Dispose();
                        liveDb = null;
                    }

                    string dbFile = OpenRtDatabase.PathIn(walDir);
                    string walSidecar = dbFile + "-wal";
                    string[] allowedWalEntries = { dbFile, dbFile + "-shm", walSidecar };
                    string[] beforeFiles = Directory.GetFileSystemEntries(walDir).OrderBy(p => p, StringComparer.Ordinal).ToArray();
                    long beforeDbBytes = new FileInfo(dbFile).Length;
                    long beforeWalBytes = File.Exists(walSidecar) ? new FileInfo(walSidecar).Length : 0L;
                    Task[] walWorkers = Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
                    {
                        for (int p = 0; p < probesPerWalDir / 4; p++)
                        {
                            using (var ro = OpenRtDatabase.Open(walDir, writable: false))
                            {
                                Assert.That(ro.IsWritable, Is.False);
                                using (var conn = ro.CreateConnection())
                                {
                                    Assert.That(ReadMapSetKeys(conn), Is.EquivalentTo(expectedKeys));
                                    Assert.That(ScalarLong(conn, "SELECT COUNT(*) FROM charts;"), Is.EqualTo(rowCount * 2L));
                                }
                                await AssertReadOnlyRejectsEveryWriteAsync(ro).ConfigureAwait(false);
                            }
                            string[] currentFiles = Directory.GetFileSystemEntries(walDir).OrderBy(f => f, StringComparer.Ordinal).ToArray();
                            if (keepLiveUncheckpointedWal)
                                Assert.That(currentFiles, Is.EqualTo(beforeFiles), $"WAL dir {w} gained/lost files during live WAL snapshot.");
                            else
                                Assert.That(currentFiles, Is.SubsetOf(allowedWalEntries), $"WAL dir {w} created unexpected non-WAL files.");
                            Assert.That(new FileInfo(dbFile).Length, Is.EqualTo(beforeDbBytes));
                            if (File.Exists(walSidecar))
                                Assert.That(new FileInfo(walSidecar).Length, Is.EqualTo(beforeWalBytes));
                        }
                    })).ToArray();

                    await HangGuard.Within(Task.WhenAll(walWorkers), "the readers of the populated WAL to finish").ConfigureAwait(false);
                }
                finally
                {
                    pinTx?.Dispose();
                    pinConn?.Dispose();
                    liveDb?.Dispose();
                }

                using (var reopen = OpenRtDatabase.Open(walDir))
                using (var verifyConn = reopen.CreateConnection())
                {
                    Assert.That(ReadMapSetKeys(verifyConn), Is.EquivalentTo(expectedKeys));
                    Assert.That(ScalarLong(verifyConn, "SELECT COUNT(*) FROM charts;"), Is.EqualTo(rowCount * 2L));
                }
                Directory.Delete(walDir, recursive: true);
                Assert.That(Directory.Exists(walDir), Is.False);
            }

            AssertWithinBudget(sw, missingRounds + walDirs, nameof(ConcurrentReadOnlySnapshotIsolation_MissingAndWalPopulatedCreateZeroExtraFilesAndRejectWrites));
        }

        private static long InsertSetWithChildren(SqliteConnection conn, SqliteTransaction tx, string setKey, string sourcePath)
        {
            long setId = InsertMapSet(conn, tx, setKey, sourcePath);
            InsertChart(conn, tx, setId, 0, $"{setKey}-c0", "Normal");
            InsertChart(conn, tx, setId, 1, $"{setKey}-c1", "Hard");
            return setId;
        }

        private static long InsertMapSet(SqliteConnection conn, SqliteTransaction tx, string setKey, string sourcePath)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO map_sets (set_key, source_path, is_archive, file_length, write_ticks, song_name)
                VALUES ($setKey, $sourcePath, 1, 1024, 100, 'Property Song');
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$setKey", setKey);
            cmd.Parameters.AddWithValue("$sourcePath", sourcePath);
            return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        private static void InsertChart(SqliteConnection conn, SqliteTransaction tx, long mapSetId, int sortOrder, string chartHash, string name)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO charts (map_set_id, sort_order, chart_hash, name, overall_difficulty)
                VALUES ($mapSetId, $sortOrder, $chartHash, $name, 7.5);
                """;
            cmd.Parameters.AddWithValue("$mapSetId", mapSetId);
            cmd.Parameters.AddWithValue("$sortOrder", sortOrder);
            cmd.Parameters.Add("$chartHash", SqliteType.Blob).Value = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(chartHash));
            cmd.Parameters.AddWithValue("$name", name);
            cmd.ExecuteNonQuery();
        }

        private static long ScalarLong(SqliteConnection conn, string sql, SqliteTransaction? tx = null)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = sql;
            return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        private static string ScalarString(SqliteConnection conn, string sql, SqliteTransaction? tx = null)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = sql;
            return Convert.ToString(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) ?? "";
        }

        private static List<string> ReadMapSetKeys(SqliteConnection conn)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT set_key FROM map_sets ORDER BY set_key;";
            using var reader = cmd.ExecuteReader();
            var keys = new List<string>();
            while (reader.Read())
                keys.Add(reader.GetString(0));
            return keys;
        }

        private static async Task AssertReadOnlyRejectsEveryWriteAsync(OpenRtDatabase ro)
        {
            bool invoked = false;
            var txEx = Assert.Throws<InvalidOperationException>(() =>
                ro.ExecuteWriteTransaction((_, _) => invoked = true));
            Assert.That(txEx?.Message, Does.Contain("ERR_DB_READ_ONLY"));
            Assert.That(invoked, Is.False);

            using (var queue = new DatabaseWriteQueue(ro))
            {
                Assert.That(queue.TryEnqueue((_, _) => invoked = true), Is.False);
                Assert.That(invoked, Is.False);

                var enqueueEx = Assert.ThrowsAsync<InvalidOperationException>(async () =>
                    await queue.EnqueueAsync((_, _) => invoked = true).ConfigureAwait(false));
                Assert.That(enqueueEx?.Message, Does.Contain("ERR_DB_READ_ONLY"));
                Assert.That(invoked, Is.False);

                await HangGuard.Within(queue.FlushAsync(), "the last flush").ConfigureAwait(false);
            }

            using var conn = ro.CreateConnection();
            Assert.Throws<SqliteException>(() =>
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "INSERT INTO map_sets (set_key, source_path, is_archive, file_length, write_ticks) VALUES ('ro-k', '/tmp/ro.rtm', 1, 1, 1);";
                cmd.ExecuteNonQuery();
            });
        }
    }
}
