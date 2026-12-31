using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using Microsoft.Data.Sqlite;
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
                At = RatingCache.Rates.Select(rate =>
                {
                    if (Math.Abs(rate - 1.0) <= ChartRatings.RateTolerance)
                        return new RateRating { Rate = rate, Rr = null, RrStatus = RatingStatus.Unrated, Sr = 5.25 };
                    if (Math.Abs(rate - 1.5) <= ChartRatings.RateTolerance)
                        return new RateRating { Rate = rate, Rr = null, RrStatus = RatingStatus.Failed, Sr = null };
                    return new RateRating { Rate = rate, Rr = Math.Round(18.0 * rate, 3), RrStatus = RatingStatus.Rated, Sr = Math.Round(5.0 * rate, 3) };
                }).ToList()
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
                RatingKey ratedRk = RatingKey.FromString(ratedKey);
                RatingKey failedRk = RatingKey.FromString(failedKey);
                Assert.That(loaded.Keys, Is.EquivalentTo(new[] { ratedRk, failedRk }));
                AssertRatingsEqual(loaded[ratedRk], rated);
                Assert.That(loaded[failedRk].Failed, Is.True);
                Assert.That(loaded[failedRk].Length, Is.EqualTo(failed.Length));
                Assert.That(loaded[failedRk].WriteTicks, Is.EqualTo(failed.WriteTicks));
                Assert.That(loaded[failedRk].At, Is.Empty);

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
            Assert.That(afterRemoval.Keys, Is.EqualTo(new[] { RatingKey.FromString(ratedKey) }));
            AssertRatingsEqual(afterRemoval[RatingKey.FromString(ratedKey)], rated);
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
                Assert.That(ScalarLong(conn, "SELECT COUNT(*) FROM chart_ratings;"), Is.EqualTo(6L));
            }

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
                Assert.That(ScalarLong(verifyConn, "SELECT COUNT(*) FROM chart_ratings;"), Is.EqualTo(6L));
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
                    ScalarLong(conn, "SELECT COUNT(*) FROM chart_ratings WHERE rating_key = $k AND main_blob = X'0101';", ("$k", RatingKey.FromDifficulty(brokenSet.Difficulties[0]).ToBytes())),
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
                    ScalarLong(conn, "SELECT COUNT(*) FROM chart_ratings WHERE rating_key = $k AND main_blob = X'0101';", ("$k", RatingKey.FromDifficulty(brokenSet.Difficulties[0]).ToBytes())),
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
            Assert.That(ScalarLong(resumedConn, "SELECT COUNT(*) FROM chart_ratings;"), Is.EqualTo(12L));
        }

        [Test]
        public void PersistFalseAndReadOnlyDatabaseNeverMutateDiskOrExistingDatabase()
        {
            string archiveA = WriteDummyArchive("iso-a.rtm", "iso-a");
            string archiveB = WriteDummyArchive("iso-b.rtm", "iso-b");
            var setA = SetOf("iso-a", 1, archiveA);
            var setB = SetOf("iso-b", 1, archiveB);

            // persist: false leaves a writable database untouched.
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

            // Read-only open on a folder without a database creates no database or cache files.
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
            Assert.That(ScalarLong(verifyConn, "SELECT COUNT(*) FROM chart_ratings;"), Is.EqualTo(2L));
            Assert.That(
                ScalarLong(verifyConn, "SELECT COUNT(*) FROM chart_ratings WHERE rating_key = $k;", ("$k", RatingKey.FromDifficulty(setB.Difficulties[0]).ToBytes())),
                Is.EqualTo(0));
        }

        [Test]
        public void RatingsKeptUnderTheModelFileAloneAreNotTakenForThisCalculators()
        {
            using var db = OpenRtDatabase.Open(Path.Combine(root, "model-alone"));
            var store = new RatingStore(db);
            var difficulty = SetOf("kept", 1).Difficulties[0];
            var sample = new Dictionary<string, ChartRatings>(StringComparer.Ordinal) { [RatingKey.FromDifficulty(difficulty).ToHex()] = RatingsFor(difficulty) };
            string modelAlone = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(defaultModelPath)))[..16];

            store.SaveChanges(sample, Array.Empty<string>(), modelAlone, OfficialFormulas.CacheVersion);
            using (var cache = new RatingCache(store, modelPath: defaultModelPath, persist: false))
                Assert.That(cache.TryGet(difficulty, out _), Is.False);

            store.SaveChanges(sample, Array.Empty<string>(), FingerprintOf(defaultModelPath), OfficialFormulas.CacheVersion);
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

                Assert.That(store.LoadValid(modelV1Fp, officialCurrent, RatingCache.Rates).Keys, Is.EqualTo(new[] { RatingKey.FromString("key-v1-cur") }));
                Assert.That(store.LoadValid(modelV2Fp, officialCurrent, RatingCache.Rates).Keys, Is.EqualTo(new[] { RatingKey.FromString("key-v2-cur") }));
                Assert.That(store.LoadValid(modelV1Fp, officialStale, RatingCache.Rates).Keys, Is.EqualTo(new[] { RatingKey.FromString("key-v1-old") }));
                Assert.That(store.LoadValid(modelV1Fp, officialCurrent, new[] { 0.75, 1.0, 1.5, 2.05 }), Is.Empty);

                using var conn = db.CreateConnection();
                Assert.That(ScalarLong(conn, "SELECT COUNT(*) FROM chart_ratings;"), Is.EqualTo(6L));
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
                Assert.That(
                    ScalarLong(conn, "SELECT COUNT(*) FROM chart_ratings cr JOIN rating_calculators rc ON rc.calc_key = cr.calc_key WHERE rc.model_sha256 = $fp;", ("$fp", modelV1Fp)),
                    Is.EqualTo(2L));

                // Re-point setB's official stars row to an outdated stars calculator row without touching setA.
                long staleStarsKey = 0;
                db.ExecuteWriteTransaction((c, tx) =>
                {
                    staleStarsKey = RatingStore.EnsureCalculator(c, tx, RatingCatalog.ForOfficialStars(officialStale));
                    using var cmd = c.CreateCommand();
                    cmd.Transaction = tx;
                    cmd.CommandText = """
                        UPDATE chart_ratings
                        SET calc_key = $old
                        WHERE rating_key = $k
                          AND calc_key IN (SELECT calc_key FROM rating_calculators WHERE calc_id = $stars_id);
                        """;
                    cmd.Parameters.AddWithValue("$old", staleStarsKey);
                    cmd.Parameters.AddWithValue("$stars_id", RatingCatalog.TypingStarsCalcId);
                    cmd.Parameters.Add("$k", SqliteType.Blob).Value = RatingKey.FromDifficulty(setB.Difficulties[0]).ToBytes();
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
                Assert.That(
                    ScalarLong(conn, "SELECT COUNT(*) FROM chart_ratings WHERE calc_key = $old;", ("$old", staleStarsKey)),
                    Is.EqualTo(1L));
            }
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

        [Test]
        public void SaveChangesRemovesStringKeyedEntryWithPopulatedInputsAndPreservesRawHexKeys()
        {
            string modelFp = FingerprintOf(defaultModelPath);
            string official = OfficialFormulas.FormulaVersion;
            const string entryKey = "populated-inputs.rtm|diff-0.rtm.json";
            var withInputs = new ChartRatings
            {
                Length = 4096L,
                WriteTicks = 638_700_000_000_000_789L,
                OverallDifficulty = 8.0,
                TempoBpm = 175.0,
                TimingHash = "0123456789abcdef0123456789abcdef",
                At = RatingCache.Rates.Select(r => new RateRating
                {
                    Rate = r,
                    Rr = Math.Round(15.5 * r, 3),
                    RrStatus = RatingStatus.Rated,
                    Sr = Math.Round(5.0 * r, 3)
                }).ToList()
            };

            // Raw 32-char and 64-char RatingKey.ToHex() round-trip through FromString without double-hashing.
            RatingKey shortRk = RatingKey.FromString(entryKey);
            Assert.That(shortRk.Length, Is.EqualTo(RatingKey.ShortLength));
            Assert.That(RatingKey.FromString(shortRk.ToHex()), Is.EqualTo(shortRk));

            var identifiedDiff = SetOf("id-hex", 1).Difficulties[0];
            identifiedDiff.ChartHash = new string('a', 64);
            identifiedDiff.RatingHash = "0123456789abcdef0123456789abcdef";
            RatingKey fullRk = RatingKey.FromDifficulty(identifiedDiff);
            Assert.That(fullRk.Length, Is.EqualTo(RatingKey.FullLength));
            Assert.That(RatingKey.FromString(fullRk.ToHex()), Is.EqualTo(fullRk));

            using var db = OpenRtDatabase.Open(Path.Combine(root, "string-delete"));
            var store = new RatingStore(db);

            store.SaveChanges(
                new Dictionary<string, ChartRatings>(StringComparer.Ordinal) { [entryKey] = withInputs },
                Array.Empty<string>(),
                modelFp,
                official);
            Assert.That(store.LoadValid(modelFp, official, RatingCache.Rates), Contains.Key(shortRk));

            store.SaveChanges(
                new Dictionary<string, ChartRatings>(StringComparer.Ordinal),
                new[] { entryKey },
                modelFp,
                official);
            Assert.That(store.LoadValid(modelFp, official, RatingCache.Rates), Is.Empty);
        }

        [Test]
        public void RatingCacheLoadIgnoresStaleCalculatorRevisionsAndNeverOverridesNewerRevision()
        {
            var set = SetOf("rev-check", 1);
            var diff = set.Difficulties[0];
            diff.Mode = GameMode.Vsrg;
            diff.KeyCount = 4;
            diff.ScratchMask = 0UL;
            diff.ChartHash = new string('c', 64);
            diff.RatingHash = "abcdef0123456789abcdef0123456789";

            RatingKey rk = RatingKey.FromDifficulty(diff);
            CalcInfo activeCalc = RatingCatalog.ForKeymode(diff.Keymode);
            CalcInfo staleModelCalc = activeCalc with { Revision = 0, ModelSha256 = "old_model" };
            CalcInfo activeRev1 = activeCalc with { Revision = 1, ModelSha256 = "" };

            ChartRatings MakeVsrg(double rr) => new()
            {
                Length = 256,
                WriteTicks = 1000,
                At = RatingCache.Rates.Select(r => new RateRating
                {
                    Rate = r,
                    Rr = rr,
                    Sr = rr,
                    RrStatus = RatingStatus.Rated
                }).ToList()
            };

            // Case 1: revision=0 (old_model, 12.0) and revision=1 (active, 18.0) coexist -> 18.0 wins.
            using (var db1 = OpenRtDatabase.Open(Path.Combine(root, "rev-both")))
            {
                var store1 = new RatingStore(db1);
                store1.SaveChanges(staleModelCalc, new Dictionary<RatingKey, ChartRatings> { [rk] = MakeVsrg(12.0) }, Array.Empty<RatingKey>());
                store1.SaveChanges(activeRev1, new Dictionary<RatingKey, ChartRatings> { [rk] = MakeVsrg(18.0) }, Array.Empty<RatingKey>());

                using var cache1 = new RatingCache(store1, persist: false);
                Assert.That(cache1.TryGet(diff, out var loaded), Is.True);
                Assert.That(loaded.RatingAt(1.0)!.Rr, Is.EqualTo(18.0).Within(0.001));
            }

            // Case 2: revision=0 (old_model, 12.0) and revision=1 (active, empty expecting recalc) coexist -> revision=0 is ignored.
            using (var db2 = OpenRtDatabase.Open(Path.Combine(root, "rev-empty")))
            {
                var store2 = new RatingStore(db2);
                store2.SaveChanges(staleModelCalc, new Dictionary<RatingKey, ChartRatings> { [rk] = MakeVsrg(12.0) }, Array.Empty<RatingKey>());
                store2.EnsureCalculator(activeRev1);

                using var cache2 = new RatingCache(store2, persist: false);
                Assert.That(cache2.TryGet(diff, out _), Is.False);
            }

            // Case 3: revision=0 (active config, 12.0) and revision=1 (active config, 18.0) coexist -> revision=1 wins.
            using (var db3 = OpenRtDatabase.Open(Path.Combine(root, "rev-same-config")))
            {
                var store3 = new RatingStore(db3);
                long calcKey0 = store3.EnsureCalculator(activeCalc with { Revision = 0 });
                long calcKey1 = 0;
                db3.ExecuteWriteTransaction((conn, tx) =>
                {
                    using var ins = conn.CreateCommand();
                    ins.Transaction = tx;
                    ins.CommandText = """
                        INSERT INTO rating_calculators (calc_id, calc_version, revision, engine, scale, decimals, slots, model_sha256)
                        VALUES ($id, $ver, 1, $eng, $scale, $dec, $slots, '');
                        SELECT last_insert_rowid();
                        """;
                    ins.Parameters.AddWithValue("$id", activeCalc.Id);
                    ins.Parameters.AddWithValue("$ver", activeCalc.Version);
                    ins.Parameters.AddWithValue("$eng", activeCalc.Engine);
                    ins.Parameters.AddWithValue("$scale", activeCalc.Scale);
                    ins.Parameters.AddWithValue("$dec", activeCalc.Decimals);
                    ins.Parameters.AddWithValue("$slots", RatingCatalog.SerializeSlotsJson(activeCalc.Slots));
                    calcKey1 = Convert.ToInt64(ins.ExecuteScalar(), CultureInfo.InvariantCulture);

                    var row0 = RatingStore.EncodeRow(activeCalc, rk, MakeVsrg(12.0));
                    var row1 = RatingStore.EncodeRow(activeRev1, rk, MakeVsrg(18.0));
                    using var up = conn.CreateCommand();
                    up.Transaction = tx;
                    up.CommandText = "INSERT INTO chart_ratings (calc_key, rating_key, main_blob, skill_blob, file_length, write_ticks) VALUES ($ck, $rk, $mb, NULL, $l, $t);";
                    up.Parameters.AddWithValue("$ck", calcKey0);
                    up.Parameters.Add("$rk", SqliteType.Blob).Value = row0.Key.ToBytes();
                    up.Parameters.Add("$mb", SqliteType.Blob).Value = row0.MainBlob;
                    up.Parameters.AddWithValue("$l", row0.FileLength);
                    up.Parameters.AddWithValue("$t", row0.WriteTicks);
                    up.ExecuteNonQuery();

                    up.Parameters["$ck"].Value = calcKey1;
                    up.Parameters["$mb"].Value = row1.MainBlob;
                    up.ExecuteNonQuery();
                });

                using var cache3 = new RatingCache(store3, persist: false);
                Assert.That(cache3.TryGet(diff, out var loaded3), Is.True);
                Assert.That(loaded3.RatingAt(1.0)!.Rr, Is.EqualTo(18.0).Within(0.001));
            }
        }

        [Test]
        public void TryLoadSkillsetsByChartHashRespectsEngineRevisionAndRatingHashPrecedence()
        {
            const string sharedChartHash = "d1d1d1d1d1d1d1d1d1d1d1d1d1d1d1d1d1d1d1d1d1d1d1d1d1d1d1d1d1d1d1d1";
            const string rh8k = "11112222333344445555666677778888";
            const string rh7k1 = "9999aaaabbbbccccddddeeeeffff0000";

            ChartRatings MakeSkillRatings(string chartHash, string ratingHash, SkillsetRatings sk) => new()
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

            // (a) Baseline engine lookup returns null when only mania-4k (vsrg-multikey-csharp) is cached.
            using (var dbA = OpenRtDatabase.Open(Path.Combine(root, "hash-engine-filter")))
            {
                var storeA = new RatingStore(dbA);
                var sk4k = new SkillsetRatings(16.0, 14.0, 12.0, 13.0, 11.0, 10.0, 12.5, 0.0);
                storeA.SaveChanges(
                    RatingScope.For(KeymodeKey.Vsrg(4)),
                    new Dictionary<string, ChartRatings> { [$"{sharedChartHash}:{rh8k}"] = MakeSkillRatings(sharedChartHash, rh8k, sk4k) },
                    Array.Empty<string>());

                Assert.That(
                    storeA.TryLoadSkillsetsByChartHash(sharedChartHash, KeymodeKey.Vsrg(4), 1.0, rh8k, engineOverride: VsrgBaselineRatingCalculator.Instance),
                    Is.Null);
                Assert.That(
                    storeA.TryLoadSkillsetsByChartHash(sharedChartHash, GameMode.Vsrg, 4, VsrgBaselineRatingCalculator.DefaultCalcId, VsrgBaselineRatingCalculator.DefaultCalcVersion, 1.0, rh8k),
                    Is.Null);
            }

            // (b) Stale revision 0 (different model_sha256 or older revision) never leaks or overrides active revision 1.
            using (var dbB = OpenRtDatabase.Open(Path.Combine(root, "hash-rev-filter")))
            {
                var storeB = new RatingStore(dbB);
                CalcInfo active4k = RatingCatalog.ForKeymode(KeymodeKey.Vsrg(4));
                var skOldModel = new SkillsetRatings(9.0, 8.0, 7.0, 8.0, 7.0, 6.0, 7.5, 0.0);
                var skRev0 = new SkillsetRatings(11.0, 10.0, 9.0, 10.0, 9.0, 8.0, 9.5, 0.0);
                var skRev1 = new SkillsetRatings(19.0, 17.0, 15.0, 16.0, 14.0, 13.0, 15.5, 0.0);
                RatingKey rk = RatingKey.FromString($"{sharedChartHash}:{rh8k}");

                storeB.SaveChanges(active4k with { Revision = 0, ModelSha256 = "old_model" }, new Dictionary<RatingKey, ChartRatings> { [rk] = MakeSkillRatings(sharedChartHash, rh8k, skOldModel) }, Array.Empty<RatingKey>());
                storeB.SaveChanges(active4k with { Revision = 1, ModelSha256 = "" }, new Dictionary<RatingKey, ChartRatings> { [rk] = MakeSkillRatings(sharedChartHash, rh8k, skRev0) }, Array.Empty<RatingKey>());
                storeB.EnsureCalculator(active4k with { Revision = 2, ModelSha256 = "" });

                // Revision 2 is newest matching active config and has no rows: neither revision 0 nor revision 1 may leak.
                Assert.That(storeB.TryLoadSkillsetsByChartHash(sharedChartHash, KeymodeKey.Vsrg(4), 1.0, rh8k), Is.Null);

                // Populating revision 2 returns revision 2's values, never overridden by older revisions.
                storeB.SaveChanges(active4k with { Revision = 2, ModelSha256 = "" }, new Dictionary<RatingKey, ChartRatings> { [rk] = MakeSkillRatings(sharedChartHash, rh8k, skRev1) }, Array.Empty<RatingKey>());
                var loaded = storeB.TryLoadSkillsetsByChartHash(sharedChartHash, KeymodeKey.Vsrg(4), 1.0, rh8k);
                Assert.That(loaded, Is.Not.Null);
                Assert.That(loaded!.Value.Stream, Is.EqualTo(19.0).Within(0.001));
            }

            // (c) Exact ratingHash match on mania-8k beats wrong-ratingHash mania-7k1 when queried under 7K+1.
            using (var dbC = OpenRtDatabase.Open(Path.Combine(root, "hash-tier-precedence")))
            {
                var storeC = new RatingStore(dbC);
                var sk8k = new SkillsetRatings(21.0, 18.0, 16.0, 17.0, 15.0, 14.0, 16.5, 0.0);
                var sk7k1 = new SkillsetRatings(14.0, 13.0, 12.0, 12.5, 11.0, 10.5, 13.5, 17.0);

                storeC.SaveChanges(
                    RatingScope.For(KeymodeKey.Vsrg(8)),
                    new Dictionary<string, ChartRatings> { [$"{sharedChartHash}:{rh8k}"] = MakeSkillRatings(sharedChartHash, rh8k, sk8k) },
                    Array.Empty<string>());
                storeC.SaveChanges(
                    RatingScope.For(KeymodeKey.Vsrg(8, 1UL)),
                    new Dictionary<string, ChartRatings> { [$"{sharedChartHash}:{rh7k1}"] = MakeSkillRatings(sharedChartHash, rh7k1, sk7k1) },
                    Array.Empty<string>());

                var loaded8kUnder7k1 = storeC.TryLoadSkillsetsByChartHash(sharedChartHash, KeymodeKey.Vsrg(8, 1UL), 1.0, rh8k);
                Assert.That(loaded8kUnder7k1, Is.Not.Null);
                Assert.That(loaded8kUnder7k1!.Value.Stream, Is.EqualTo(21.0).Within(0.001));
                Assert.That(loaded8kUnder7k1.Value.Scratch, Is.EqualTo(0.0).Within(0.001));

                var loaded7k1Exact = storeC.TryLoadSkillsetsByChartHash(sharedChartHash, KeymodeKey.Vsrg(8, 1UL), 1.0, rh7k1);
                Assert.That(loaded7k1Exact, Is.Not.Null);
                Assert.That(loaded7k1Exact!.Value.Stream, Is.EqualTo(14.0).Within(0.001));
                Assert.That(loaded7k1Exact.Value.Scratch, Is.EqualTo(17.0).Within(0.001));
            }
        }

        [Test]
        public void RatingCacheWritesToNewestRevisionAndReloadsWithoutReratingWhenIdenticalRevisionsCoexist()
        {
            string archive = WriteDummyArchive("rev-coexist.ortm", "rev-coexist-v1");
            var set = SetOf("rev-coexist", 1, archive);
            var diff = set.Difficulties[0];
            diff.Mode = GameMode.Vsrg;
            diff.KeyCount = 4;
            diff.ScratchMask = 0UL;
            diff.ChartHash = new string('e', 64);
            diff.RatingHash = "fedcba9876543210fedcba9876543210";

            CalcInfo active4k = RatingCatalog.ForKeymode(diff.Keymode);
            string dbRoot = Path.Combine(root, "rev-coexist-write");

            long calcKey0;
            long calcKey1;
            using (var db = OpenRtDatabase.Open(dbRoot))
            {
                var store = new RatingStore(db);
                calcKey0 = store.EnsureCalculator(active4k with { Revision = 0 });
                calcKey1 = store.EnsureCalculator(active4k with { Revision = 1 });
                Assert.That(calcKey1, Is.Not.EqualTo(calcKey0));
                Assert.That(store.GetCalculator(calcKey0)!.Revision, Is.EqualTo(0));
                Assert.That(store.GetCalculator(calcKey1)!.Revision, Is.EqualTo(1));

                // Default Revision = 0 lookup resolves newest matching revision (1).
                Assert.That(store.TryGetCalculatorKey(active4k, out long resolvedKey), Is.True);
                Assert.That(resolvedKey, Is.EqualTo(calcKey1));

                using var cache = new RatingCache(
                    store,
                    workers: 1,
                    persist: true,
                    rater: _ => new ChartRatings
                    {
                        Length = 128,
                        WriteTicks = 1000,
                        ChartHash = diff.ChartHash,
                        RatingHash = diff.RatingHash,
                        At = RatingCache.Rates.Select(r => new RateRating
                        {
                            Rate = r,
                            Rr = 16.25 * r,
                            Sr = 16.25 * r,
                            RrStatus = RatingStatus.Rated
                        }).ToList()
                    });
                cache.Start(new[] { set });
                WaitUntilIdle(cache);
                cache.Save();

                using var conn = db.CreateConnection();
                Assert.That(ScalarLong(conn, "SELECT COUNT(*) FROM chart_ratings WHERE calc_key = $k;", ("$k", calcKey0)), Is.EqualTo(0L));
                Assert.That(ScalarLong(conn, "SELECT COUNT(*) FROM chart_ratings WHERE calc_key = $k;", ("$k", calcKey1)), Is.EqualTo(1L));
            }

            int raterCalls = 0;
            using (var reopened = OpenRtDatabase.Open(dbRoot))
            {
                var reopenedStore = new RatingStore(reopened);
                using var reloaded = new RatingCache(
                    reopenedStore,
                    workers: 1,
                    persist: false,
                    rater: d => { Interlocked.Increment(ref raterCalls); return RatingsFor(d); });
                reloaded.Start(new[] { set });
                WaitUntilIdle(reloaded);

                Assert.That(raterCalls, Is.EqualTo(0));
                Assert.That(reloaded.Computed, Is.EqualTo(0));
                Assert.That(reloaded.TryGet(diff, out var loaded), Is.True);
                Assert.That(loaded.RatingAt(1.0)!.Rr, Is.EqualTo(16.25).Within(0.001));
            }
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
            var ratings = new ChartRatings
            {
                Length = length,
                WriteTicks = ticks,
                OverallDifficulty = RatingCache.InputOdOf(difficulty),
                TempoBpm = RatingCache.InputTempoOf(difficulty),
                TimingHash = RatingCache.InputTimingHashOf(difficulty)
            };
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
                if (expectedRate.Rr is double expRr)
                    Assert.That(actualRate!.Rr, Is.EqualTo(expRr).Within(0.001));
                else
                    Assert.That(actualRate!.Rr, Is.Null);
                Assert.That(actualRate.RrStatus, Is.EqualTo(expectedRate.RrStatus));
                if (expectedRate.Sr is double expSr)
                    Assert.That(actualRate.Sr, Is.EqualTo(expSr).Within(0.001));
                else
                    Assert.That(actualRate.Sr, Is.Null);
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
