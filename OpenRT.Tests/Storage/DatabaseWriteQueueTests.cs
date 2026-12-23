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
    public class DatabaseWriteQueueTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-db-queue-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }

        [Test]
        public async Task ConcurrentProducersCommitAllWritesWithoutSqliteBusy()
        {
            const int producerCount = 50;
            const int writesPerProducer = 200;
            const int expectedTotal = producerCount * writesPerProducer;

            using var db = OpenRtDatabase.Open(root);
            var reports = new ConcurrentQueue<string>();
            using var queue = new DatabaseWriteQueue(db, report: reports.Enqueue);
            var exceptions = new ConcurrentQueue<Exception>();

            Task[] producers = Enumerable.Range(0, producerCount).Select(producer => Task.Run(async () =>
            {
                var writeTasks = new Task[writesPerProducer];
                for (int seq = 0; seq < writesPerProducer; seq++)
                {
                    int p = producer;
                    int s = seq;
                    writeTasks[seq] = queue.EnqueueAsync((conn, tx) =>
                        InsertPlay(conn, tx, $"chart-{p}", p * 1000L + s));
                }

                try
                {
                    await Task.WhenAll(writeTasks).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    exceptions.Enqueue(ex);
                }
            })).ToArray();

            await HangGuard.Within(Task.WhenAll(producers), "the producers to have every write committed");
            await HangGuard.Within(queue.FlushAsync(), "the flush after the producers");

            Assert.That(exceptions, Is.Empty);
            Assert.That(reports, Is.Empty);

            using var readConn = db.CreateConnection();
            Assert.That(ScalarLong(readConn, "SELECT COUNT(*) FROM plays;"), Is.EqualTo(expectedTotal));
            Assert.That(ScalarLong(readConn, "SELECT COUNT(DISTINCT score) FROM plays;"), Is.EqualTo(expectedTotal));
        }

        [Test]
        public async Task TryEnqueueIsNonBlockingWhenFullAndReturnsFalseOnDisposedQueue()
        {
            using var db = OpenRtDatabase.Open(root);
            using var queue = new DatabaseWriteQueue(db, capacity: 2);
            using var gateEntered = new ManualResetEventSlim();
            using var releaseGate = new ManualResetEventSlim();

            bool fourthAccepted;
            TimeSpan fourthElapsed;
            try
            {
                bool firstAccepted = queue.TryEnqueue((conn, tx) =>
                {
                    gateEntered.Set();
                    if (!releaseGate.Wait(HangGuard.Limit))
                        throw new TimeoutException("Test gate timed out.");
                    InsertMapSet(conn, tx, "item-1", "/tmp/item-1.rtm");
                });
                Assert.That(firstAccepted, Is.True);
                HangGuard.Wait(gateEntered, "the writer thread to enter the gate");

                Assert.That(queue.TryEnqueue((conn, tx) => InsertMapSet(conn, tx, "item-2", "/tmp/item-2.rtm")), Is.True);
                Assert.That(queue.TryEnqueue((conn, tx) => InsertMapSet(conn, tx, "item-3", "/tmp/item-3.rtm")), Is.True);

                // The writer stays held, so waiting for room shows as a hang, or as the same delay on every attempt.
                var enough = TimeSpan.FromSeconds(1);
                var full = Task.Run(() =>
                {
                    bool accepted = false;
                    TimeSpan fastest = Fastest.Of(5, enough, () =>
                    {
                        var watch = Stopwatch.StartNew();
                        accepted |= queue.TryEnqueue((conn, tx) => InsertMapSet(conn, tx, "item-4", "/tmp/item-4.rtm"));
                        return watch.Elapsed;
                    });
                    return (accepted, fastest);
                });
                HangGuard.Wait("TryEnqueue on a full queue to return while the writer is held", full);
                (fourthAccepted, fourthElapsed) = await full;
            }
            finally
            {
                releaseGate.Set();
            }

            Assert.That(fourthAccepted, Is.False);
            Assert.That(fourthElapsed, Is.LessThan(TimeSpan.FromSeconds(1)), "a full queue answers without waiting for room");

            await HangGuard.Within(queue.FlushAsync(), "the flush of the accepted writes");
            using (var readConn = db.CreateConnection())
            {
                Assert.That(ScalarLong(readConn, "SELECT COUNT(*) FROM map_sets;"), Is.EqualTo(3));
            }

            queue.Dispose();
            Assert.That(queue.TryEnqueue((_, _) => { }), Is.False);
            Assert.ThrowsAsync<ObjectDisposedException>(async () => await queue.EnqueueAsync((_, _) => { }));
        }

        [Test]
        public async Task ReadOnlyDatabaseRejectsTryEnqueueAndThrowsErrDbReadOnlyOnEnqueueAsync()
        {
            string existingDir = Path.Combine(root, "existing");
            using (var writable = OpenRtDatabase.Open(existingDir))
            {
                writable.ExecuteWriteTransaction((conn, tx) => InsertMapSet(conn, tx, "seed", "/tmp/seed.rtm"));
            }

            string absentDir = Path.Combine(root, "absent");
            foreach (string targetDir in new[] { absentDir, existingDir })
            {
                using var roDb = OpenRtDatabase.Open(targetDir, writable: false);
                using var roQueue = new DatabaseWriteQueue(roDb);

                bool invoked = false;
                Assert.That(roQueue.TryEnqueue((_, _) => invoked = true), Is.False);
                Assert.That(invoked, Is.False);

                var ex = Assert.ThrowsAsync<InvalidOperationException>(async () =>
                    await roQueue.EnqueueAsync((_, _) => invoked = true));
                Assert.That(ex?.Message, Does.Contain("ERR_DB_READ_ONLY"));
                Assert.That(invoked, Is.False);

                await HangGuard.Within(roQueue.FlushAsync(), "the flush of the read-only queue");
            }
        }

        [Test]
        public async Task PoisonBatchIsolationRollsBackPoisonAndReplaysHealthySiblings()
        {
            using var db = OpenRtDatabase.Open(root);
            var reports = new ConcurrentQueue<string>();
            using var queue = new DatabaseWriteQueue(db, report: reports.Enqueue);
            using var gateEntered = new ManualResetEventSlim();
            using var releaseGate = new ManualResetEventSlim();

            Task blockerTask;
            Task healthy1;
            Task poison;
            Task healthy2;
            Task flushTask;
            try
            {
                blockerTask = queue.EnqueueAsync((_, _) =>
                {
                    gateEntered.Set();
                    if (!releaseGate.Wait(HangGuard.Limit))
                        throw new TimeoutException("Test gate timed out.");
                });
                HangGuard.Wait(gateEntered, "the writer thread to enter the gate");

                healthy1 = queue.EnqueueAsync((conn, tx) => InsertMapSet(conn, tx, "healthy-1", "/tmp/h1.rtm"));
                poison = queue.EnqueueAsync((conn, tx) =>
                {
                    InsertMapSet(conn, tx, "poison-partial", "/tmp/poison.rtm");
                    throw new InvalidOperationException("ERR_TEST_POISON");
                });
                healthy2 = queue.EnqueueAsync((conn, tx) => InsertMapSet(conn, tx, "healthy-2", "/tmp/h2.rtm"));
                flushTask = queue.FlushAsync();
            }
            finally
            {
                releaseGate.Set();
            }

            await HangGuard.Within(blockerTask, "the gate write to finish");
            await HangGuard.Within(flushTask, "the flush behind the gate");
            await HangGuard.Within(healthy1, "the first healthy write");
            await HangGuard.Within(healthy2, "the second healthy write");

            var poisonEx = Assert.ThrowsAsync<InvalidOperationException>(async () => await poison);
            Assert.That(poisonEx?.Message, Does.Contain("ERR_TEST_POISON"));

            await HangGuard.Within(queue.EnqueueAsync((conn, tx) => InsertMapSet(conn, tx, "after-poison", "/tmp/after.rtm")), "the write after the poisoned one");
            await HangGuard.Within(queue.FlushAsync(), "the flush after the poisoned write");

            Assert.That(reports, Is.Empty);
            using var readConn = db.CreateConnection();
            Assert.That(ReadMapSetKeys(readConn), Is.EqualTo(new[] { "after-poison", "healthy-1", "healthy-2" }));
        }

        [Test]
        public async Task FireAndForgetPoisonItemIsIsolatedAndReportedWhileHealthySiblingsCommit()
        {
            using var db = OpenRtDatabase.Open(root);
            var reports = new ConcurrentQueue<string>();
            using var queue = new DatabaseWriteQueue(db, report: reports.Enqueue);
            using var gateEntered = new ManualResetEventSlim();
            using var releaseGate = new ManualResetEventSlim();

            try
            {
                Assert.That(queue.TryEnqueue((_, _) =>
                {
                    gateEntered.Set();
                    if (!releaseGate.Wait(HangGuard.Limit))
                        throw new TimeoutException("Test gate timed out.");
                }), Is.True);
                HangGuard.Wait(gateEntered, "the writer thread to enter the gate");

                Assert.That(queue.TryEnqueue((conn, tx) => InsertMapSet(conn, tx, "ff-healthy-1", "/tmp/ffh1.rtm")), Is.True);
                Assert.That(queue.TryEnqueue((conn, tx) =>
                {
                    InsertMapSet(conn, tx, "ff-poison-partial", "/tmp/ffpoison.rtm");
                    throw new InvalidOperationException("ff-poison-boom");
                }), Is.True);
                Assert.That(queue.TryEnqueue((conn, tx) => InsertMapSet(conn, tx, "ff-healthy-2", "/tmp/ffh2.rtm")), Is.True);
            }
            finally
            {
                releaseGate.Set();
            }

            await HangGuard.Within(queue.FlushAsync(), "the flush of the batch with a poisoned write");

            Assert.That(reports.TryDequeue(out string? batchReport), Is.True);
            Assert.That(batchReport, Does.Contain("ERR_DB_WRITE_FAILED").And.Contain("ff-poison-boom"));

            var singlePoison = queue.EnqueueAsync((conn, tx) =>
            {
                InsertMapSet(conn, tx, "single-poison-partial", "/tmp/single-poison.rtm");
                throw new InvalidOperationException("single-poison-boom");
            });
            await HangGuard.Within(queue.FlushAsync(), "the flush of the single poisoned write");
            var singleEx = Assert.ThrowsAsync<InvalidOperationException>(async () => await singlePoison);
            Assert.That(singleEx?.Message, Does.Contain("single-poison-boom"));

            await HangGuard.Within(queue.EnqueueAsync((conn, tx) => InsertMapSet(conn, tx, "ff-after", "/tmp/ffafter.rtm")), "the write after the poisoned ones");

            using var readConn = db.CreateConnection();
            Assert.That(ReadMapSetKeys(readConn), Is.EqualTo(new[] { "ff-after", "ff-healthy-1", "ff-healthy-2" }));
        }

        [Test]
        public async Task DisposeDrainsAllQueuedWritesBeforeReturning()
        {
            const int queuedCount = 400;
            using var db = OpenRtDatabase.Open(root);
            using var queue = new DatabaseWriteQueue(db);
            using var gateEntered = new ManualResetEventSlim();
            using var releaseGate = new ManualResetEventSlim();

            Task disposeTask;
            try
            {
                Assert.That(queue.TryEnqueue((_, _) =>
                {
                    gateEntered.Set();
                    if (!releaseGate.Wait(HangGuard.Limit))
                        throw new TimeoutException("Test gate timed out.");
                }), Is.True);
                HangGuard.Wait(gateEntered, "the writer thread to enter the gate");

                for (int i = 0; i < queuedCount; i++)
                {
                    int index = i;
                    Assert.That(queue.TryEnqueue((conn, tx) =>
                        InsertMapSet(conn, tx, $"drain-{index}", $"/tmp/drain-{index}.rtm")), Is.True);
                }

                disposeTask = Task.Run(() => queue.Dispose());
                HangGuard.Until(() => !queue.TryEnqueue((_, _) => { }), "Dispose to close the queue to new writes");

                Assert.That(queue.TryEnqueue((_, _) => { }), Is.False);
                Thread.Sleep(5);
                Assert.That(disposeTask.IsCompleted, Is.False);
            }
            finally
            {
                releaseGate.Set();
            }

            await HangGuard.Within(disposeTask, "Dispose to drain the queued writes");
            using var readConn = db.CreateConnection();
            Assert.That(ScalarLong(readConn, "SELECT COUNT(*) FROM map_sets;"), Is.EqualTo(queuedCount));
        }

        [Test]
        public void DisposeImmediatelyAfterTryEnqueueBurstCommitsAllQueuedWrites()
        {
            const int burstCount = 300;
            using var db = OpenRtDatabase.Open(root);
            using (var queue = new DatabaseWriteQueue(db))
            {
                for (int i = 0; i < burstCount; i++)
                {
                    int index = i;
                    Assert.That(queue.TryEnqueue((conn, tx) =>
                        InsertMapSet(conn, tx, $"burst-{index}", $"/tmp/burst-{index}.rtm")), Is.True);
                }
            }

            using var readConn = db.CreateConnection();
            Assert.That(ScalarLong(readConn, "SELECT COUNT(*) FROM map_sets;"), Is.EqualTo(burstCount));
        }

        private static void InsertMapSet(SqliteConnection conn, SqliteTransaction tx, string setKey, string sourcePath)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO map_sets (set_key, source_path, is_archive, file_length, write_ticks, song_name)
                VALUES ($setKey, $sourcePath, 1, 512, 10, 'Queue Song');
                """;
            cmd.Parameters.AddWithValue("$setKey", setKey);
            cmd.Parameters.AddWithValue("$sourcePath", sourcePath);
            cmd.ExecuteNonQuery();
        }

        private static void InsertPlay(SqliteConnection conn, SqliteTransaction tx, string chartHash, long score)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO plays (
                    replay_path, chart_hash, played_at_utc, score, accuracy, max_combo, grade,
                    marvelous, perfect, great, good, bad, miss, overall_difficulty,
                    p7_marvelous, p7_perfect, p7_great, p7_good, p7_bad, p7_miss, p7_accuracy
                ) VALUES (
                    $replayPath, $chartHash, '2026-01-01T00:00:00Z', $score, 99.0, 250, 'S',
                    200, 40, 10, 0, 0, 0, 7.0,
                    190, 45, 15, 0, 0, 0, 98.0
                );
                """;
            cmd.Parameters.AddWithValue("$replayPath", $"Replays/2026-01/{chartHash}-{score}.ortr");
            cmd.Parameters.AddWithValue("$chartHash", chartHash);
            cmd.Parameters.AddWithValue("$score", score);
            cmd.ExecuteNonQuery();
        }

        private static long ScalarLong(SqliteConnection conn, string sql)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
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
    }
}