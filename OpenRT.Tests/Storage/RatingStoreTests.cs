using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using Microsoft.Data.Sqlite;
using Newtonsoft.Json;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Rating;
using OpenRT.Rating.Official;
using OpenRT.Storage;

namespace OpenRT.Tests.Storage
{
    [TestFixture]
    public class RatingStoreTests
    {
        private string root = "";
        private string defaultModelPath = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-rating-store-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            defaultModelPath = WriteModelFile("rr-model-v1.json", "{\"intercept\":1.0,\"weights\":{\"stream\":2.0}}");
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        [Test]
        public void RatingStoreRoundTripPersistsRatingsFailedSentinelsAndRemovalsThroughWriteQueue()
        {
            string modelFp = FingerprintOf(defaultModelPath);
            string official = OfficialFormulas.FormulaVersion;
            const string ratedKey = "alpha.rtm|diff-0.rtm.json";
            const string failedKey = "broken.rtm|diff-0.rtm.json";

            var rated = new ChartRatings
            {
                Length = 12_345L,
                WriteTicks = 638_700_000_000_000_123L,
                At =
                {
                    new RateRating { Rate = 0.75, Rr = 14.125, RrStatus = RatingStatus.Rated, Sr = 3.75 },
                    new RateRating { Rate = 1.0, Rr = null, RrStatus = RatingStatus.Unrated, Sr = 5.25 },
                    new RateRating { Rate = 1.5, Rr = null, RrStatus = RatingStatus.Failed, Sr = null }
                }
            };
            var failed = new ChartRatings
            {
                Length = 999L,
                WriteTicks = 638_700_000_000_000_456L,
                Failed = true
            };

            using (var db = OpenRtDatabase.Open(root))
            using (var queue = new DatabaseWriteQueue(db))
            {
                var store = new RatingStore(db, queue);
                Assert.That(store.Database, Is.SameAs(db));
                Assert.That(store.WriteQueue, Is.SameAs(queue));

                store.SaveChanges(
                    new Dictionary<string, ChartRatings>(StringComparer.Ordinal)
                    {
                        [ratedKey] = rated,
                        [failedKey] = failed
                    },
                    Array.Empty<string>(),
                    modelFp,
                    official);
                queue.FlushAsync().GetAwaiter().GetResult();

                var loaded = store.LoadValid(modelFp, official, RatingCache.Rates);
                Assert.That(loaded.Keys, Is.EquivalentTo(new[] { ratedKey, failedKey }));
                AssertRatingsEqual(loaded[ratedKey], rated);
                Assert.That(loaded[failedKey].Failed, Is.True);
                Assert.That(loaded[failedKey].Length, Is.EqualTo(failed.Length));
                Assert.That(loaded[failedKey].WriteTicks, Is.EqualTo(failed.WriteTicks));
                Assert.That(loaded[failedKey].At, Is.Empty);

                store.SaveChanges(
                    new Dictionary<string, ChartRatings>(StringComparer.Ordinal),
                    new[] { failedKey },
                    modelFp,
                    official);
                queue.FlushAsync().GetAwaiter().GetResult();
            }

            using var reopened = OpenRtDatabase.Open(root);
            var syncStore = new RatingStore(reopened);
            Assert.That(syncStore.WriteQueue, Is.Null);
            var afterRemoval = syncStore.LoadValid(modelFp, official, RatingCache.Rates);
            Assert.That(afterRemoval.Keys, Is.EqualTo(new[] { ratedKey }));
            AssertRatingsEqual(afterRemoval[ratedKey], rated);
        }

        [Test]
        public void BackgroundWorkersPersistRatingsThroughWriteQueueAndReloadWithoutRerating()
        {
            string archiveA = WriteDummyArchive("alpha.rtm", "alpha-v1");
            string archiveB = WriteDummyArchive("beta.rtm", "beta-v1");
            var setA = SetOf("alpha", 2, archiveA);
            var setB = SetOf("beta", 1, archiveB);

            using (var db = OpenRtDatabase.Open(root))
            using (var queue = new DatabaseWriteQueue(db))
            {
                var store = new RatingStore(db, queue);
                using (var cache = new RatingCache(store, modelPath: defaultModelPath, workers: 2, persist: true, rater: RatingsFor))
                {
                    cache.Start(new[] { setA, setB });
                    WaitUntilIdle(cache);
                    Assert.That(cache.Computed, Is.EqualTo(3));
                }
                queue.FlushAsync().GetAwaiter().GetResult();

                using var conn = db.CreateConnection();
                Assert.That(ScalarLong(conn, "SELECT COUNT(*) FROM chart_ratings;"), Is.EqualTo(3 * RatingCache.Rates.Count));
            }

            Assert.That(File.Exists(ChartLibrary.RatingsPath(root)), Is.False);

            int raterCalls = 0;
            using (var reopened = OpenRtDatabase.Open(root))
            using (var queue = new DatabaseWriteQueue(reopened))
            {
                var store = new RatingStore(reopened, queue);
                using (var cache = new RatingCache(
                    store,
                    modelPath: defaultModelPath,
                    workers: 1,
                    persist: true,
                    rater: d => { Interlocked.Increment(ref raterCalls); return RatingsFor(d); }))
                {
                    cache.Start(new[] { setA, setB });
                    WaitUntilIdle(cache);

                    Assert.That(raterCalls, Is.EqualTo(0));
                    Assert.That(cache.Computed, Is.EqualTo(0));
                    AssertRatingsEqual(cache.TryGet(setA.Difficulties[0], out var loadedA0) ? loadedA0 : null!, RatingsFor(setA.Difficulties[0]));
                    AssertRatingsEqual(cache.TryGet(setB.Difficulties[0], out var loadedB0) ? loadedB0 : null!, RatingsFor(setB.Difficulties[0]));

                    // A set that is away keeps its rows.
                    cache.Start(new[] { setA });
                    WaitUntilIdle(cache);
                }
                queue.FlushAsync().GetAwaiter().GetResult();

                using var verifyConn = reopened.CreateConnection();
                Assert.That(ScalarLong(verifyConn, "SELECT COUNT(*) FROM chart_ratings;"), Is.EqualTo(3 * RatingCache.Rates.Count));
            }
        }

        [Test]
        public void FailedSentinelPersistsAcrossReopenAndRecoversOnArchiveStatChange()
        {
            string brokenArchive = WriteDummyArchive("broken.rtm", "corrupt-v1");
            string healthyArchive = WriteDummyArchive("healthy.rtm", "healthy-v1");
            var brokenSet = SetOf("broken", 1, brokenArchive);
            var healthySet = SetOf("healthy", 1, healthyArchive);

            using (var db = OpenRtDatabase.Open(root))
            using (var queue = new DatabaseWriteQueue(db))
            {
                var store = new RatingStore(db, queue);
                using (var cache = new RatingCache(
                    store,
                    modelPath: defaultModelPath,
                    workers: 1,
                    persist: true,
                    rater: d =>
                    {
                        if (d.ParentSet == brokenSet)
                            throw new InvalidOperationException("synthetic decode failure");
                        return RatingsFor(d);
                    }))
                {
                    cache.Start(new[] { brokenSet, healthySet });
                    WaitUntilIdle(cache);
                }
                queue.FlushAsync().GetAwaiter().GetResult();

                using var conn = db.CreateConnection();
                Assert.That(
                    ScalarLong(conn, "SELECT COUNT(*) FROM chart_ratings WHERE rating_key = $k AND failed = 1;", ("$k", RatingCache.KeyOf(brokenSet.Difficulties[0]))),
                    Is.GreaterThanOrEqualTo(1));
            }

            int callsWhileUnchanged = 0;
            using (var reopened = OpenRtDatabase.Open(root))
            using (var queue = new DatabaseWriteQueue(reopened))
            {
                var store = new RatingStore(reopened, queue);
                using var cache = new RatingCache(
                    store,
                    modelPath: defaultModelPath,
                    workers: 1,
                    persist: true,
                    rater: d => { Interlocked.Increment(ref callsWhileUnchanged); return RatingsFor(d); });

                cache.Start(new[] { brokenSet, healthySet });
                WaitUntilIdle(cache);

                Assert.That(callsWhileUnchanged, Is.EqualTo(0));
                Assert.That(cache.TryGet(brokenSet.Difficulties[0], out var sentinel), Is.True);
                Assert.That(sentinel.Failed, Is.True);
                Assert.That(cache.RatingAt(brokenSet.Difficulties[0], 1.0), Is.Null);
                Assert.That(cache.RatingAt(healthySet.Difficulties[0], 1.0), Is.Not.Null);
            }

            // Changing the archive's size and write time invalidates the failed sentinel so the chart recovers.
            DateTime priorWrite = File.GetLastWriteTimeUtc(brokenArchive);
            File.WriteAllText(brokenArchive, "repaired-archive-payload-v2");
            File.SetLastWriteTimeUtc(brokenArchive, priorWrite.AddMinutes(2));

            int recoveryCalls = 0;
            using (var recoveredDb = OpenRtDatabase.Open(root))
            using (var queue = new DatabaseWriteQueue(recoveredDb))
            {
                var store = new RatingStore(recoveredDb, queue);
                using (var cache = new RatingCache(
                    store,
                    modelPath: defaultModelPath,
                    workers: 1,
                    persist: true,
                    rater: d => { Interlocked.Increment(ref recoveryCalls); return RatingsFor(d); }))
                {
                    cache.Start(new[] { brokenSet, healthySet });
                    WaitUntilIdle(cache);

                    Assert.That(recoveryCalls, Is.EqualTo(1));
                    Assert.That(cache.TryGet(brokenSet.Difficulties[0], out var recovered), Is.True);
                    Assert.That(recovered.Failed, Is.False);
                    Assert.That(cache.RatingAt(brokenSet.Difficulties[0], 1.0), Is.Not.Null);
                }
                queue.FlushAsync().GetAwaiter().GetResult();

                using var conn = recoveredDb.CreateConnection();
                Assert.That(
                    ScalarLong(conn, "SELECT COUNT(*) FROM chart_ratings WHERE rating_key = $k AND failed = 1;", ("$k", RatingCache.KeyOf(brokenSet.Difficulties[0]))),
                    Is.EqualTo(0));
            }
        }

        [Test]
        public void PauseBuffersWorkAndDatabaseWritesUntilResume()
        {
            string archive = WriteDummyArchive("pause.rtm", "pause-payload");
            var set = SetOf("pause", 6, archive);
            int calls = 0;
            using var firstStarted = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();

            ChartRatings Rater(BeatmapDifficulty difficulty)
            {
                if (Interlocked.Increment(ref calls) == 1)
                {
                    firstStarted.Set();
                    release.Wait(HangGuard.Limit);
                }
                return RatingsFor(difficulty);
            }

            using var db = OpenRtDatabase.Open(root);
            using var queue = new DatabaseWriteQueue(db);
            var store = new RatingStore(db, queue);
            using var cache = new RatingCache(store, modelPath: defaultModelPath, workers: 1, persist: true, rater: Rater);

            cache.Start(new[] { set });
            HangGuard.Wait(firstStarted, "the first rating to start");
            cache.Pause();
            Assert.That(cache.IsPaused, Is.True);
            release.Set();

            HangGuard.Until(() => cache.Computed >= 1, "the chart already being rated to finish");
            Thread.Sleep(150);
            queue.FlushAsync().GetAwaiter().GetResult();

            Assert.That(cache.Computed, Is.EqualTo(1));
            Assert.That(cache.Busy, Is.True);
            using (var pausedConn = db.CreateConnection())
                Assert.That(ScalarLong(pausedConn, "SELECT COUNT(*) FROM chart_ratings;"), Is.EqualTo(0));

            cache.Prioritize(new[] { set.Difficulties[5] });
            Thread.Sleep(100);
            queue.FlushAsync().GetAwaiter().GetResult();
            Assert.That(cache.Computed, Is.EqualTo(1));
            using (var stillPausedConn = db.CreateConnection())
                Assert.That(ScalarLong(stillPausedConn, "SELECT COUNT(*) FROM chart_ratings;"), Is.EqualTo(0));

            cache.Resume();
            WaitUntilIdle(cache);
            queue.FlushAsync().GetAwaiter().GetResult();

            Assert.That(cache.IsPaused, Is.False);
            Assert.That(cache.Computed, Is.EqualTo(6));
            Assert.That(calls, Is.EqualTo(6));
            using var resumedConn = db.CreateConnection();
            Assert.That(ScalarLong(resumedConn, "SELECT COUNT(*) FROM chart_ratings;"), Is.EqualTo(6 * RatingCache.Rates.Count));
        }

        [Test]
        public void PersistFalseAndReadOnlyDatabaseNeverMutateDiskOrExistingDatabase()
        {
            string archiveA = WriteDummyArchive("iso-a.rtm", "iso-a");
            string archiveB = WriteDummyArchive("iso-b.rtm", "iso-b");
            var setA = SetOf("iso-a", 1, archiveA);
            var setB = SetOf("iso-b", 1, archiveB);

            // persist: false leaves a writable database and legacy ratings file untouched.
            string noPersistRoot = Path.Combine(root, "no-persist");
            using (var db = OpenRtDatabase.Open(noPersistRoot, writable: true))
            using (var queue = new DatabaseWriteQueue(db))
            {
                var store = new RatingStore(db, queue);
                using (var cache = new RatingCache(store, modelPath: defaultModelPath, workers: 1, persist: false, rater: RatingsFor))
                {
                    cache.Start(new[] { setA, setB });
                    WaitUntilIdle(cache);
                    cache.Save();
                    Assert.That(cache.Computed, Is.EqualTo(2));
                }
                queue.FlushAsync().GetAwaiter().GetResult();

                using var conn = db.CreateConnection();
                Assert.That(ScalarLong(conn, "SELECT COUNT(*) FROM chart_ratings;"), Is.EqualTo(0));
            }
            Assert.That(File.Exists(ChartLibrary.RatingsPath(noPersistRoot)), Is.False);

            // Read-only open on a folder without openrt.db creates no database or cache files.
            string roEmptyRoot = Path.Combine(root, "ro-empty");
            Directory.CreateDirectory(roEmptyRoot);
            using (var roDb = OpenRtDatabase.Open(roEmptyRoot, writable: false))
            {
                Assert.That(roDb.IsWritable, Is.False);
                var store = new RatingStore(roDb);
                using var cache = new RatingCache(store, modelPath: defaultModelPath, workers: 1, persist: true, rater: RatingsFor);
                cache.Start(new[] { setA });
                WaitUntilIdle(cache);
                cache.Save();
                Assert.That(cache.RatingAt(setA.Difficulties[0], 1.0), Is.Not.Null);
            }
            string roEmptyDbPath = OpenRtDatabase.PathIn(roEmptyRoot);
            Assert.That(File.Exists(roEmptyDbPath), Is.False);
            Assert.That(File.Exists(roEmptyDbPath + "-wal"), Is.False);
            Assert.That(File.Exists(roEmptyDbPath + "-shm"), Is.False);
            Assert.That(File.Exists(ChartLibrary.RatingsPath(roEmptyRoot)), Is.False);

            // Read-only snapshot against an existing database reads seeded rows and writes nothing back.
            string snapRoot = Path.Combine(root, "ro-snapshot");
            using (var seedDb = OpenRtDatabase.Open(snapRoot, writable: true))
            using (var seedQueue = new DatabaseWriteQueue(seedDb))
            {
                var seedStore = new RatingStore(seedDb, seedQueue);
                using (var seedCache = new RatingCache(seedStore, modelPath: defaultModelPath, workers: 1, persist: true, rater: RatingsFor))
                {
                    seedCache.Start(new[] { setA });
                    WaitUntilIdle(seedCache);
                }
                seedQueue.FlushAsync().GetAwaiter().GetResult();
            }

            int snapshotRaterCalls = 0;
            using (var snapDb = OpenRtDatabase.Open(snapRoot, writable: false))
            {
                var snapStore = new RatingStore(snapDb);
                using var snapCache = new RatingCache(
                    snapStore,
                    modelPath: defaultModelPath,
                    workers: 1,
                    persist: false,
                    rater: d => { Interlocked.Increment(ref snapshotRaterCalls); return RatingsFor(d); });

                snapCache.Start(new[] { setA, setB });
                WaitUntilIdle(snapCache);
                snapCache.Save();
                Assert.That(snapshotRaterCalls, Is.EqualTo(1));
                Assert.That(snapCache.RatingAt(setB.Difficulties[0], 1.0), Is.Not.Null);
            }

            using var verifyDb = OpenRtDatabase.Open(snapRoot, writable: false);
            using var verifyConn = verifyDb.CreateConnection();
            Assert.That(ScalarLong(verifyConn, "SELECT COUNT(*) FROM chart_ratings;"), Is.EqualTo(RatingCache.Rates.Count));
            Assert.That(
                ScalarLong(verifyConn, "SELECT COUNT(*) FROM chart_ratings WHERE rating_key = $k;", ("$k", RatingCache.KeyOf(setB.Difficulties[0]))),
                Is.EqualTo(0));
        }

        [Test]
        public void RatingsKeptUnderTheModelFileAloneAreNotTakenForThisCalculators()
        {
            using var db = OpenRtDatabase.Open(Path.Combine(root, "model-alone"));
            var store = new RatingStore(db);
            var difficulty = SetOf("kept", 1).Difficulties[0];
            var sample = new Dictionary<string, ChartRatings>(StringComparer.Ordinal) { [RatingCache.KeyOf(difficulty)] = RatingsFor(difficulty) };
            string modelAlone = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(defaultModelPath)))[..16];

            store.SaveChanges(sample, Array.Empty<string>(), modelAlone, OfficialFormulas.FormulaVersion);
            using (var cache = new RatingCache(store, modelPath: defaultModelPath, persist: false))
                Assert.That(cache.TryGet(difficulty, out _), Is.False);

            store.SaveChanges(sample, Array.Empty<string>(), FingerprintOf(defaultModelPath), OfficialFormulas.FormulaVersion);
            using (var cache = new RatingCache(store, modelPath: defaultModelPath, persist: false))
                Assert.That(cache.TryGet(difficulty, out _), Is.True);
        }

        [Test]
        public void FormulaAndModelVersionGuardIgnoresStaleRowsWithoutDeletingOtherVersions()
        {
            string modelV2Path = WriteModelFile("rr-model-v2.json", "{\"intercept\":2.5,\"weights\":{\"stream\":3.0}}");
            string modelV1Fp = FingerprintOf(defaultModelPath);
            string modelV2Fp = FingerprintOf(modelV2Path);
            string officialCurrent = OfficialFormulas.FormulaVersion;
            const string officialStale = "0.0.1-stale";

            string guardRoot = Path.Combine(root, "version-guard");
            using (var db = OpenRtDatabase.Open(guardRoot))
            {
                var store = new RatingStore(db);
                var sample = RatingsFor(SetOf("sample", 1).Difficulties[0]);

                store.SaveChanges(new Dictionary<string, ChartRatings>(StringComparer.Ordinal) { ["key-v1-cur"] = sample }, Array.Empty<string>(), modelV1Fp, officialCurrent);
                store.SaveChanges(new Dictionary<string, ChartRatings>(StringComparer.Ordinal) { ["key-v2-cur"] = sample }, Array.Empty<string>(), modelV2Fp, officialCurrent);
                store.SaveChanges(new Dictionary<string, ChartRatings>(StringComparer.Ordinal) { ["key-v1-old"] = sample }, Array.Empty<string>(), modelV1Fp, officialStale);

                Assert.That(store.LoadValid(modelV1Fp, officialCurrent, RatingCache.Rates).Keys, Is.EqualTo(new[] { "key-v1-cur" }));
                Assert.That(store.LoadValid(modelV2Fp, officialCurrent, RatingCache.Rates).Keys, Is.EqualTo(new[] { "key-v2-cur" }));
                Assert.That(store.LoadValid(modelV1Fp, officialStale, RatingCache.Rates).Keys, Is.EqualTo(new[] { "key-v1-old" }));
                Assert.That(store.LoadValid(modelV1Fp, officialCurrent, new[] { 0.75, 1.0, 1.5, 2.0 }), Is.Empty);

                using var conn = db.CreateConnection();
                Assert.That(ScalarLong(conn, "SELECT COUNT(*) FROM chart_ratings;"), Is.EqualTo(9));
            }

            string archiveA = WriteDummyArchive("guard-a.rtm", "guard-a");
            string archiveB = WriteDummyArchive("guard-b.rtm", "guard-b");
            var setA = SetOf("guard-a", 1, archiveA);
            var setB = SetOf("guard-b", 1, archiveB);
            string cacheRoot = Path.Combine(root, "version-guard-cache");

            using (var db = OpenRtDatabase.Open(cacheRoot))
            using (var queue = new DatabaseWriteQueue(db))
            {
                var store = new RatingStore(db, queue);
                using (var seed = new RatingCache(store, modelPath: defaultModelPath, workers: 1, persist: true, rater: RatingsFor))
                {
                    seed.Start(new[] { setA, setB });
                    WaitUntilIdle(seed);
                }
                queue.FlushAsync().GetAwaiter().GetResult();
            }

            int matchingCalls = 0;
            using (var db = OpenRtDatabase.Open(cacheRoot))
            {
                using var matchingCache = new RatingCache(
                    new RatingStore(db),
                    modelPath: defaultModelPath,
                    workers: 1,
                    persist: false,
                    rater: d => { Interlocked.Increment(ref matchingCalls); return RatingsFor(d); });
                matchingCache.Start(new[] { setA, setB });
                WaitUntilIdle(matchingCache);
                Assert.That(matchingCalls, Is.EqualTo(0));
                Assert.That(matchingCache.Computed, Is.EqualTo(0));
            }

            int modelMismatchCalls = 0;
            using (var db = OpenRtDatabase.Open(cacheRoot))
            {
                using var modelMismatchCache = new RatingCache(
                    new RatingStore(db),
                    modelPath: modelV2Path,
                    workers: 1,
                    persist: false,
                    rater: d => { Interlocked.Increment(ref modelMismatchCalls); return RatingsFor(d); });
                modelMismatchCache.Start(new[] { setA, setB });
                WaitUntilIdle(modelMismatchCache);
                Assert.That(modelMismatchCalls, Is.EqualTo(2));

                using var conn = db.CreateConnection();
                Assert.That(ScalarLong(conn, "SELECT COUNT(*) FROM chart_ratings WHERE model_fingerprint = $fp;", ("$fp", modelV1Fp)), Is.EqualTo(6));

                db.ExecuteWriteTransaction((c, tx) =>
                {
                    using var cmd = c.CreateCommand();
                    cmd.Transaction = tx;
                    cmd.CommandText = "UPDATE chart_ratings SET official_version = $old WHERE rating_key = $k;";
                    cmd.Parameters.AddWithValue("$old", officialStale);
                    cmd.Parameters.AddWithValue("$k", RatingCache.KeyOf(setB.Difficulties[0]));
                    cmd.ExecuteNonQuery();
                });

                int officialMismatchCalls = 0;
                using var officialMismatchCache = new RatingCache(
                    new RatingStore(db),
                    modelPath: defaultModelPath,
                    workers: 1,
                    persist: false,
                    rater: d => { Interlocked.Increment(ref officialMismatchCalls); return RatingsFor(d); });
                officialMismatchCache.Start(new[] { setA, setB });
                WaitUntilIdle(officialMismatchCache);

                Assert.That(officialMismatchCalls, Is.EqualTo(1));
                Assert.That(ScalarLong(conn, "SELECT COUNT(*) FROM chart_ratings WHERE official_version = $old;", ("$old", officialStale)), Is.EqualTo(3));
            }
        }

        [Test]
        public void LegacyV5RatingsJsonImportsOnceIntoChartRatingsWithZeroRaterCalls()
        {
            string archiveA = WriteDummyArchive("legacy-a.rtm", "legacy-a-payload");
            string archiveB = WriteDummyArchive("legacy-b.rtm", "legacy-b-payload");
            var setA = SetOf("legacy-a", 1, archiveA);
            var setB = SetOf("legacy-b", 1, archiveB);

            var infoA = new FileInfo(archiveA);
            var infoB = new FileInfo(archiveB);
            var expectedA = new ChartRatings
            {
                Length = infoA.Length,
                WriteTicks = infoA.LastWriteTimeUtc.Ticks,
                At =
                {
                    new RateRating { Rate = 0.75, Rr = 11.25, RrStatus = RatingStatus.Rated, Sr = 3.25 },
                    new RateRating { Rate = 1.0, Rr = null, RrStatus = RatingStatus.Unrated, Sr = 5.5 },
                    new RateRating { Rate = 1.5, Rr = null, RrStatus = RatingStatus.Failed, Sr = null }
                }
            };
            var expectedB = new ChartRatings
            {
                Length = infoB.Length,
                WriteTicks = infoB.LastWriteTimeUtc.Ticks,
                Failed = true
            };

            string legacyPath = ChartLibrary.RatingsPath(root);
            WriteLegacyV5RatingsJson(
                legacyPath,
                FingerprintOf(defaultModelPath),
                OfficialFormulas.FormulaVersion,
                new Dictionary<string, ChartRatings>(StringComparer.Ordinal)
                {
                    [RatingCache.KeyOf(setA.Difficulties[0])] = expectedA,
                    [RatingCache.KeyOf(setB.Difficulties[0])] = expectedB
                });

            int firstLoadCalls = 0;
            using (var db = OpenRtDatabase.Open(root, writable: true))
            using (var queue = new DatabaseWriteQueue(db))
            {
                var store = new RatingStore(db, queue);
                using (var cache = new RatingCache(
                    store,
                    legacyRatingsPath: legacyPath,
                    modelPath: defaultModelPath,
                    workers: 1,
                    persist: true,
                    rater: d => { Interlocked.Increment(ref firstLoadCalls); return RatingsFor(d); }))
                {
                    cache.Start(new[] { setA, setB });
                    WaitUntilIdle(cache);

                    Assert.That(firstLoadCalls, Is.EqualTo(0));
                    Assert.That(cache.Computed, Is.EqualTo(0));
                    Assert.That(cache.TryGet(setA.Difficulties[0], out var loadedA), Is.True);
                    AssertRatingsEqual(loadedA, expectedA);
                    Assert.That(cache.TryGet(setB.Difficulties[0], out var loadedB), Is.True);
                    Assert.That(loadedB.Failed, Is.True);
                    Assert.That(cache.RatingAt(setB.Difficulties[0], 1.0), Is.Null);
                }
                queue.FlushAsync().GetAwaiter().GetResult();

                using var conn = db.CreateConnection();
                Assert.That(
                    ScalarLong(conn, "SELECT COUNT(*) FROM chart_ratings WHERE rating_key = $k;", ("$k", RatingCache.KeyOf(setA.Difficulties[0]))),
                    Is.EqualTo(RatingCache.Rates.Count));
                Assert.That(
                    ScalarLong(conn, "SELECT COUNT(*) FROM chart_ratings WHERE rating_key = $k AND failed = 1;", ("$k", RatingCache.KeyOf(setB.Difficulties[0]))),
                    Is.GreaterThanOrEqualTo(1));
            }

            // Mutate ratings.json after import: a populated chart_ratings table must not re-import it.
            var mutatedA = new ChartRatings
            {
                Length = infoA.Length,
                WriteTicks = infoA.LastWriteTimeUtc.Ticks,
                At =
                {
                    new RateRating { Rate = 0.75, Rr = 99.0, RrStatus = RatingStatus.Rated, Sr = 9.0 },
                    new RateRating { Rate = 1.0, Rr = 99.0, RrStatus = RatingStatus.Rated, Sr = 9.0 },
                    new RateRating { Rate = 1.5, Rr = 99.0, RrStatus = RatingStatus.Rated, Sr = 9.0 }
                }
            };
            WriteLegacyV5RatingsJson(
                legacyPath,
                FingerprintOf(defaultModelPath),
                OfficialFormulas.FormulaVersion,
                new Dictionary<string, ChartRatings>(StringComparer.Ordinal)
                {
                    [RatingCache.KeyOf(setA.Difficulties[0])] = mutatedA,
                    ["ghost.rtm|ghost.rtm.json"] = mutatedA
                });

            int secondLoadCalls = 0;
            using var reopened = OpenRtDatabase.Open(root, writable: true);
            using var reopenedCache = new RatingCache(
                new RatingStore(reopened),
                legacyRatingsPath: legacyPath,
                modelPath: defaultModelPath,
                workers: 1,
                persist: true,
                rater: d => { Interlocked.Increment(ref secondLoadCalls); return RatingsFor(d); });
            reopenedCache.Start(new[] { setA, setB });
            WaitUntilIdle(reopenedCache);

            Assert.That(secondLoadCalls, Is.EqualTo(0));
            Assert.That(reopenedCache.Computed, Is.EqualTo(0));
            Assert.That(reopenedCache.RatingAt(setA.Difficulties[0], 0.75)!.Rr, Is.EqualTo(11.25));
            Assert.That(reopenedCache.RatingAt(setA.Difficulties[0], 1.0)!.RrStatus, Is.EqualTo(RatingStatus.Unrated));
            using var verifyConn = reopened.CreateConnection();
            Assert.That(ScalarLong(verifyConn, "SELECT COUNT(*) FROM chart_ratings WHERE rating_key = 'ghost.rtm|ghost.rtm.json';"), Is.EqualTo(0));
        }

        [Test]
        public void LegacyV5RatingsJsonInReadOnlyModeLoadsInMemoryWithoutCreatingDatabaseFile()
        {
            string roRoot = Path.Combine(root, "ro-legacy-v5");
            string archive = Path.Combine(roRoot, ChartLibrary.ImportFolderName, "ro-song.rtm");
            Directory.CreateDirectory(Path.GetDirectoryName(archive)!);
            File.WriteAllText(archive, "ro-song-payload");

            var set = SetOf("ro-song", 1, archive);
            var expected = RatingsFor(set.Difficulties[0]);
            string legacyPath = ChartLibrary.RatingsPath(roRoot);
            WriteLegacyV5RatingsJson(
                legacyPath,
                FingerprintOf(defaultModelPath),
                OfficialFormulas.FormulaVersion,
                new Dictionary<string, ChartRatings>(StringComparer.Ordinal)
                {
                    [RatingCache.KeyOf(set.Difficulties[0])] = expected
                });

            int calls = 0;
            using (var roDb = OpenRtDatabase.Open(roRoot, writable: false))
            {
                var store = new RatingStore(roDb);
                using var cache = new RatingCache(
                    store,
                    legacyRatingsPath: legacyPath,
                    modelPath: defaultModelPath,
                    workers: 1,
                    persist: true,
                    rater: d => { Interlocked.Increment(ref calls); return RatingsFor(d); });

                cache.Start(new[] { set });
                WaitUntilIdle(cache);

                Assert.That(calls, Is.EqualTo(0));
                Assert.That(cache.Computed, Is.EqualTo(0));
                Assert.That(cache.TryGet(set.Difficulties[0], out var loaded), Is.True);
                AssertRatingsEqual(loaded, expected);
            }

            string dbPath = OpenRtDatabase.PathIn(roRoot);
            Assert.That(File.Exists(dbPath), Is.False);
            Assert.That(File.Exists(dbPath + "-wal"), Is.False);
            Assert.That(File.Exists(dbPath + "-shm"), Is.False);
        }

        [Test]
        public void RemoveThenReAddWithUnchangedStampWhileInFlightReQueuesAndPersistsRating()
        {
            string modelPath = WriteModelFile("model.json", "{\"weights\":[1,2,3]}");
            string alphaPath = WriteDummyArchive("alpha-readd.rtm", "alpha-v1");
            string betaPath = WriteDummyArchive("beta-readd.rtm", "beta-v1");
            BeatmapSet alpha = SetOf("alpha", 1, alphaPath);
            BeatmapSet beta = SetOf("beta", 1, betaPath);

            using var firstAlphaEntered = new ManualResetEventSlim(false);
            using var releaseFirstAlpha = new ManualResetEventSlim(false);
            using var betaRated = new ManualResetEventSlim(false);
            int alphaCalls = 0;

            using (var db = OpenRtDatabase.Open(root))
            using (var queue = new DatabaseWriteQueue(db))
            {
                var store = new RatingStore(db, queue);
                using var cache = new RatingCache(store, modelPath: modelPath, workers: 2, persist: true, rater: diff =>
                {
                    if (diff.ParentSet?.SetKey == "alpha")
                    {
                        if (Interlocked.Increment(ref alphaCalls) == 1)
                        {
                            firstAlphaEntered.Set();
                            HangGuard.Wait(releaseFirstAlpha, "the test to release the first rating of alpha");
                        }
                    }
                    else if (diff.ParentSet?.SetKey == "beta")
                    {
                        betaRated.Set();
                    }
                    return RatingsFor(diff);
                });

                cache.Start(new[] { alpha });
                HangGuard.Wait(firstAlphaEntered, "the first rating of alpha to start");

                cache.Start(new[] { beta });
                cache.Start(new[] { alpha, beta });
                HangGuard.Wait(betaRated, "beta to be rated");
                Thread.Sleep(25);

                releaseFirstAlpha.Set();
                WaitUntilIdle(cache);

                Assert.That(Volatile.Read(ref alphaCalls), Is.GreaterThanOrEqualTo(2));
                Assert.That(cache.TryGet(alpha.Difficulties[0], out var alphaRatings), Is.True);
                AssertRatingsEqual(alphaRatings, RatingsFor(alpha.Difficulties[0]));
            }

            using var verifyDb = OpenRtDatabase.Open(root);
            var verifyStore = new RatingStore(verifyDb);
            using var reloaded = new RatingCache(verifyStore, modelPath: modelPath, workers: 1, persist: false, rater: _ => throw new AssertionException("unexpected re-rate"));
            Assert.That(reloaded.TryGet(alpha.Difficulties[0], out var persisted), Is.True);
            AssertRatingsEqual(persisted, RatingsFor(alpha.Difficulties[0]));
        }

        private string WriteModelFile(string fileName, string json)
        {
            string path = Path.Combine(root, fileName);
            File.WriteAllText(path, json);
            return path;
        }

        private string WriteDummyArchive(string fileName, string payload)
        {
            string dir = Path.Combine(root, ChartLibrary.ImportFolderName);
            Directory.CreateDirectory(dir);
            string path = Path.GetFullPath(Path.Combine(dir, fileName));
            File.WriteAllText(path, payload);
            return path;
        }

        private static string FingerprintOf(string modelPath) => RhythmRating.FormulaOf(File.ReadAllBytes(modelPath));

        private static void WriteLegacyV5RatingsJson(
            string path,
            string modelFingerprint,
            string officialVersion,
            IDictionary<string, ChartRatings> entries)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var payload = new
            {
                version = 5,
                model = modelFingerprint,
                official = officialVersion,
                rates = RatingCache.Rates.ToList(),
                entries
            };
            File.WriteAllText(path, JsonConvert.SerializeObject(payload));
        }

        private static BeatmapSet SetOf(string name, int difficulties, string? archive = null)
        {
            var set = new BeatmapSet { SetKey = name, FolderPath = "charts/" + name, ArchivePath = archive };
            for (int i = 0; i < difficulties; i++)
            {
                set.Difficulties.Add(new BeatmapDifficulty
                {
                    DiffId = $"{name}-{i}",
                    Name = $"{name} {i}",
                    EntryName = $"{name}-{i}.rtm.json",
                    ParentSet = set
                });
            }
            return set;
        }

        private static ChartRatings RatingsFor(BeatmapDifficulty difficulty)
        {
            long length = 0;
            long ticks = 0;
            string? archivePath = difficulty.ParentSet?.ArchivePath;
            if (!string.IsNullOrEmpty(archivePath) && File.Exists(archivePath))
            {
                var info = new FileInfo(archivePath);
                length = info.Length;
                ticks = info.LastWriteTimeUtc.Ticks;
            }

            double seed = difficulty.Name.Length + difficulty.Name[^1] / 10.0;
            var ratings = new ChartRatings { Length = length, WriteTicks = ticks };
            foreach (double rate in RatingCache.Rates)
                ratings.At.Add(new RateRating { Rate = rate, Rr = seed * rate, RrStatus = RatingStatus.Rated, Sr = seed * 0.5 * rate });
            return ratings;
        }

        private static void AssertRatingsEqual(ChartRatings actual, ChartRatings expected)
        {
            Assert.That(actual, Is.Not.Null);
            Assert.That(actual.Length, Is.EqualTo(expected.Length));
            Assert.That(actual.WriteTicks, Is.EqualTo(expected.WriteTicks));
            Assert.That(actual.Failed, Is.EqualTo(expected.Failed));
            Assert.That(actual.At, Has.Count.EqualTo(expected.At.Count));
            foreach (RateRating expectedRate in expected.At)
            {
                RateRating? actualRate = actual.RatingAt(expectedRate.Rate);
                Assert.That(actualRate, Is.Not.Null);
                Assert.That(actualRate!.Rr, Is.EqualTo(expectedRate.Rr));
                Assert.That(actualRate.RrStatus, Is.EqualTo(expectedRate.RrStatus));
                Assert.That(actualRate.Sr, Is.EqualTo(expectedRate.Sr));
            }
        }

        private static void WaitUntilIdle(RatingCache cache)
        {
            HangGuard.Until(() => !cache.Busy, "the rating cache to finish");
        }

        private static long ScalarLong(SqliteConnection connection, string sql, params (string Name, object Value)[] parameters)
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = sql;
            foreach (var (name, value) in parameters)
                cmd.Parameters.AddWithValue(name, value);
            return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
    }
}
