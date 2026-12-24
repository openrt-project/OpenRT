using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Newtonsoft.Json;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Rating;
using OpenRT.Rating.Official;
using OpenRT.Storage;
using OpenRT.UI.Preview;

namespace OpenRT.Tests.Storage
{
    [TestFixture]
    public class LibraryAndRatingPropertyTests
    {
        private const int StandardIterations = 1000;
        private const int TimeoutBudgetMs = HangGuard.LimitMs;
        private const ulong BaseSeed = 20261122UL;
        private const int ShrinkBudget = 120;

        private string root = "";
        private string defaultModelPath = "";

        private sealed record PropertyFailure(string Kind, string Detail);

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-slice3-prop-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            defaultModelPath = Path.Combine(root, "model-v1.json");
            File.WriteAllText(defaultModelPath, "{\"intercept\":1.0,\"weights\":{\"stream\":2.0}}");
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

        private static string FingerprintOf(string modelPath) =>
            Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(modelPath)))[..16];

        private static void ForAll<T>(
            string propertyName,
            int seedDomain,
            int cases,
            Stopwatch sw,
            Func<Random, int, T> generate,
            Func<T, PropertyFailure?> check,
            Func<T, IEnumerable<T>> shrinkCandidates) where T : notnull
        {
            CancellationToken cancelToken = TestContext.CurrentContext.CancellationToken;
            for (int i = 0; i < cases; i++)
            {
                if (cancelToken.IsCancellationRequested || sw.ElapsedMilliseconds >= TimeoutBudgetMs)
                    Assert.Fail(HangGuard.Message($"{propertyName} to finish; it stopped at case {i}/{cases}"));

                T generated = generate(CreateRng(i, seedDomain), i);
                PropertyFailure? failure = SafeCheck(check, generated);
                if (failure != null)
                {
                    var (minimal, minimalFailure, replays) = Shrink(generated, failure, check, shrinkCandidates, sw);
                    Assert.Fail(
                        $"{propertyName} failed at case {i} (domain {seedDomain}, shrunk in {replays} replay(s)).\n" +
                        $"Minimal failing counterexample: {minimal}\n" +
                        $"Minimal failure: [{minimalFailure.Kind}] {minimalFailure.Detail}\n" +
                        $"Initial failure: [{failure.Kind}] {failure.Detail}");
                }
            }
        }

        private static PropertyFailure? SafeCheck<T>(Func<T, PropertyFailure?> check, T value)
        {
            try
            {
                return check(value);
            }
            catch (Exception ex) when (ex is not AssertionException)
            {
                return new PropertyFailure("UnhandledException:" + ex.GetType().Name, ex.Message);
            }
        }

        private static (T Value, PropertyFailure Failure, int Replays) Shrink<T>(
            T value,
            PropertyFailure failure,
            Func<T, PropertyFailure?> check,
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
                    PropertyFailure? next = SafeCheck(check, candidate);
                    if (next != null)
                    {
                        value = candidate;
                        failure = next;
                        improved = true;
                        break;
                    }
                }
            }
            return (value, failure, replays);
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
                        $"{propertyName} failed at case {i} (domain {seedDomain}, shrunk in {replays} replay(s)).\n" +
                        $"Minimal failing counterexample: {minimal}\n" +
                        $"Minimal failure: [{minimalFailure.Kind}] {minimalFailure.Detail}\n" +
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
                    PropertyFailure? next = await SafeCheckAsync(check, candidate).ConfigureAwait(false);
                    if (next != null)
                    {
                        value = candidate;
                        failure = next;
                        improved = true;
                        break;
                    }
                }
            }
            return (value, failure, replays);
        }

        // =========================================================================
        // Domain 1: RatingCache dirty-diff & reload race
        // =========================================================================

        private enum CacheOpKind { StartReload, Prioritize, Pause, Resume, RateNow, MutateAndReload, RemoveWhileInFlight }

        private sealed record CacheOp(CacheOpKind Kind, int SetMask, int TargetSet, bool MakeFailed, int DelayMs);

        private sealed record RatingHold(string Key, ManualResetEventSlim Entered, ManualResetEventSlim Release);

        private sealed record RatingCacheRaceCase(int QueueCapacity, int Workers, int SetCount, CacheOp[] Ops)
        {
            public override string ToString() =>
                $"QueueCap={QueueCapacity}, Workers={Workers}, Sets={SetCount}, Ops=[{string.Join("; ", Ops.Select(o => $"{o.Kind}(mask={o.SetMask},set={o.TargetSet},fail={o.MakeFailed},delay={o.DelayMs})"))}]";
        }

        private static RatingCacheRaceCase GenerateRaceCase(Random rng, int run)
        {
            int cap = rng.Next(4, 65);
            int workers = rng.Next(1, 5);
            int setCount = rng.Next(2, 6);
            int opCount = rng.Next(4, 14);
            int fullMask = (1 << setCount) - 1;
            var ops = new CacheOp[opCount];
            ops[0] = new CacheOp(CacheOpKind.StartReload, fullMask, 0, rng.Next(2) == 0, rng.Next(0, 4));
            for (int i = 1; i < opCount; i++)
            {
                var kind = (CacheOpKind)rng.Next(0, 7);
                int mask = rng.Next(1, fullMask + 1);
                int target = rng.Next(0, setCount);
                bool fail = rng.Next(2) == 0;
                int delay = rng.Next(0, 5);
                ops[i] = new CacheOp(kind, mask, target, fail, delay);
            }
            return new RatingCacheRaceCase(cap, workers, setCount, ops);
        }
        private static IEnumerable<RatingCacheRaceCase> ShrinkRaceCase(RatingCacheRaceCase c)
        {
            if (c.Ops.Length > 2)
            {
                for (int i = c.Ops.Length - 1; i >= 1; i--)
                {
                    var trimmed = c.Ops.Where((_, idx) => idx != i).ToArray();
                    yield return c with { Ops = trimmed };
                }
            }
            if (c.Workers > 1)
                yield return c with { Workers = 1 };
            if (c.QueueCapacity > 4)
                yield return c with { QueueCapacity = 4 };
            if (c.SetCount > 2)
            {
                int maskLimit = (1 << (c.SetCount - 1)) - 1;
                var clamped = c.Ops.Select(o => o with
                {
                    SetMask = Math.Max(1, o.SetMask & maskLimit),
                    TargetSet = o.TargetSet % (c.SetCount - 1)
                }).ToArray();
                yield return c with { SetCount = c.SetCount - 1, Ops = clamped };
            }
        }

        [Test, CancelAfter(TimeoutBudgetMs)]
        public async Task RatingCacheDirtyDiffAndReloadRaceProperty()
        {
            var sw = Stopwatch.StartNew();
            int runSeq = 0;
            await ForAllAsync(
                nameof(RatingCacheDirtyDiffAndReloadRaceProperty),
                seedDomain: 101,
                cases: 60,
                sw: sw,
                generate: GenerateRaceCase,
                check: c => CheckRatingCacheRaceAsync(c, Interlocked.Increment(ref runSeq)),
                shrinkCandidates: ShrinkRaceCase);
        }

        [Test, CancelAfter(TimeoutBudgetMs)]
        public async Task RatingCacheInFlightStampTransitionProperty()
        {
            var sw = Stopwatch.StartNew();
            int runSeq = 0;
            await ForAllAsync(
                nameof(RatingCacheInFlightStampTransitionProperty),
                seedDomain: 102,
                cases: 40,
                sw: sw,
                generate: (rng, _) => (QueueCap: rng.Next(4, 65), StartFailed: rng.Next(2) == 0),
                check: async c =>
                {
                    int id = Interlocked.Increment(ref runSeq);
                    string dir = Path.Combine(root, $"stamp-race-{id}");
                    Directory.CreateDirectory(dir);
                    string archive = Path.Combine(dir, "s0.rtm");
                    WriteArchiveStamp(archive, "v1", 1);
                    var set = MakeSet("s0", archive, diffCount: 1);
                    var gate = new ManualResetEventSlim(false);
                    var entered = new ManualResetEventSlim(false);
                    int calls = 0;
                    bool currentFail = c.StartFailed;

                    ChartRatings Rater(BeatmapDifficulty d)
                    {
                        var info = new FileInfo(archive);
                        long len = info.Length, ticks = info.LastWriteTimeUtc.Ticks;
                        bool fail = Volatile.Read(ref currentFail);
                        if (Interlocked.Increment(ref calls) == 1)
                        {
                            entered.Set();
                            gate.Wait(HangGuard.Limit);
                        }
                        return BuildChartRatings(len, ticks, fail, calls);
                    }

                    try
                    {
                        using (var db = OpenRtDatabase.Open(dir, writable: true))
                        using (var queue = new DatabaseWriteQueue(db, capacity: c.QueueCap))
                        {
                            var store = new RatingStore(db, queue);
                            using var cache = new RatingCache(store, modelPath: defaultModelPath, workers: 1, persist: true, rater: Rater);
                            cache.Start(new[] { set });
                            HangGuard.Wait(entered, "the first rating to start");
                            Volatile.Write(ref currentFail, !c.StartFailed);
                            WriteArchiveStamp(archive, "v2-mutated", 2);
                            cache.Start(new[] { set });
                            gate.Set();
                            HangGuard.Until(() => !cache.Busy, "the cache to finish rating");
                            cache.Dispose();
                            await HangGuard.Within(queue.FlushAsync(), "the flush of the ratings").ConfigureAwait(false);
                        }
                        using var ro = OpenRtDatabase.Open(dir, writable: false);
                        var loaded = new RatingStore(ro).LoadValid(FingerprintOf(defaultModelPath), OfficialFormulas.FormulaVersion, RatingCache.Rates);
                        var finalInfo = new FileInfo(archive);
                        string key = RatingCache.KeyOf(set.Difficulties[0]);
                        if (!loaded.TryGetValue(key, out var r) || r.Length != finalInfo.Length || r.WriteTicks != finalInfo.LastWriteTimeUtc.Ticks || r.Failed != !c.StartFailed)
                            return new PropertyFailure("StaleInFlightStampPersisted",
                                $"Transition Failed={c.StartFailed}->{!c.StartFailed} lost: DB holds (len={r?.Length},ticks={r?.WriteTicks},failed={r?.Failed}), expected (len={finalInfo.Length},ticks={finalInfo.LastWriteTimeUtc.Ticks},failed={!c.StartFailed}).");
                        return null;
                    }
                    finally
                    {
                        gate.Set();
                        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
                    }
                },
                shrinkCandidates: c => c.QueueCap > 4 ? new[] { (4, c.StartFailed) } : Array.Empty<(int, bool)>());
        }

        private async Task<PropertyFailure?> CheckRatingCacheRaceAsync(RatingCacheRaceCase c, int runId)
        {
            string caseDir = Path.Combine(root, $"race-{runId}");
            Directory.CreateDirectory(caseDir);
            string modelFp = FingerprintOf(defaultModelPath);
            string official = OfficialFormulas.FormulaVersion;

            var paths = new string[c.SetCount];
            var sets = new BeatmapSet[c.SetCount];
            var shouldFailByArchive = new ConcurrentDictionary<string, bool>(StringComparer.Ordinal);
            var versionByArchive = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
            // The chart to hold in the rater, if any. Every hold has its own events: a worker that reaches an earlier hold late
            // must find it released, never a gate that has been closed again for the next one.
            RatingHold? hold = null;

            for (int i = 0; i < c.SetCount; i++)
            {
                paths[i] = Path.Combine(caseDir, $"set-{i}.rtm");
                WriteArchiveStamp(paths[i], $"init-{i}", version: 1);
                shouldFailByArchive[paths[i]] = (i % 2) == 1;
                versionByArchive[paths[i]] = 1;
                sets[i] = MakeSet($"set-{i}", paths[i], diffCount: 2);
            }

            ChartRatings Rater(BeatmapDifficulty diff)
            {
                string archive = diff.ParentSet!.ArchivePath!;
                var info = new FileInfo(archive);
                long len = info.Exists ? info.Length : 0;
                long ticks = info.Exists ? info.LastWriteTimeUtc.Ticks : 0;
                bool fail = shouldFailByArchive.TryGetValue(archive, out bool f) && f;
                int ver = versionByArchive.TryGetValue(archive, out int v) ? v : 1;

                var held = Volatile.Read(ref hold);
                if (held != null && string.Equals(RatingCache.KeyOf(diff), held.Key, StringComparison.Ordinal))
                {
                    held.Entered.Set();
                    held.Release.Wait(HangGuard.Limit);
                }
                else
                {
                    Thread.SpinWait(400);
                }
                return BuildChartRatings(len, ticks, fail, ver);
            }
            int activeMask = (1 << c.SetCount) - 1;
            var memSnapshot = new Dictionary<string, ChartRatings>(StringComparer.Ordinal);

            try
            {
                using (var db = OpenRtDatabase.Open(caseDir, writable: true))
                using (var queue = new DatabaseWriteQueue(db, capacity: c.QueueCapacity))
                {
                    var store = new RatingStore(db, queue);
                    using var cache = new RatingCache(store, modelPath: defaultModelPath, workers: c.Workers, persist: true, rater: Rater);

                    foreach (var op in c.Ops)
                    {
                        switch (op.Kind)
                        {
                            case CacheOpKind.StartReload:
                                activeMask = op.SetMask;
                                cache.Start(SelectSets(sets, activeMask));
                                break;
                            case CacheOpKind.Prioritize:
                                cache.Prioritize(SelectSets(sets, op.SetMask).SelectMany(s => s.Difficulties));
                                break;
                            case CacheOpKind.Pause:
                                cache.Pause();
                                break;
                            case CacheOpKind.Resume:
                                cache.Resume();
                                break;
                            case CacheOpKind.RateNow:
                                if ((activeMask & (1 << op.TargetSet)) != 0)
                                    cache.RateNow(sets[op.TargetSet].Difficulties[0]);
                                break;
                            case CacheOpKind.MutateAndReload:
                            {
                                int idx = op.TargetSet % c.SetCount;
                                int nextVer = versionByArchive.AddOrUpdate(paths[idx], 2, (_, cur) => cur + 1);
                                shouldFailByArchive[paths[idx]] = op.MakeFailed;
                                WriteArchiveStamp(paths[idx], $"v{nextVer}-f{op.MakeFailed}-s{idx}", nextVer);
                                activeMask |= (1 << idx);
                                cache.Start(SelectSets(sets, activeMask));
                                break;
                            }
                            case CacheOpKind.RemoveWhileInFlight:
                            {
                                int idx = op.TargetSet % c.SetCount;
                                int otherMask = activeMask & ~(1 << idx);
                                if (otherMask == 0) otherMask = 1 << ((idx + 1) % c.SetCount);
                                string key = RatingCache.KeyOf(sets[idx].Difficulties[0]);
                                var held = new RatingHold(key, new ManualResetEventSlim(false), new ManualResetEventSlim(false));
                                Volatile.Write(ref hold, held);
                                int nextVer = versionByArchive.AddOrUpdate(paths[idx], 2, (_, cur) => cur + 1);
                                shouldFailByArchive[paths[idx]] = op.MakeFailed;
                                WriteArchiveStamp(paths[idx], $"inflight-{nextVer}-{idx}", nextVer);
                                cache.Resume();
                                cache.Start(SelectSets(sets, activeMask | (1 << idx)));
                                // A worker that had passed the gate before it was armed may rate the new file, and then none comes.
                                HangGuard.Until(() => held.Entered.IsSet || !cache.Busy, "the held chart to be rated, or the cache to go idle");
                                activeMask = otherMask;
                                cache.Start(SelectSets(sets, activeMask));
                                Volatile.Write(ref hold, null);
                                held.Release.Set();
                                break;
                            }
                        }
                        if (op.DelayMs > 0) Thread.Sleep(op.DelayMs);
                    }

                    cache.Resume();

                    HangGuard.Until(() => !cache.Busy, "the cache to finish rating");

                    // A reload without some of the sets keeps their ratings.
                    var rated = sets.SelectMany(s => s.Difficulties).Where(d => cache.TryGet(d, out _)).ToList();
                    cache.Start(SelectSets(sets, activeMask & -activeMask));
                    HangGuard.Until(() => !cache.Busy, "the reload without the other sets to finish");
                    if (rated.FirstOrDefault(d => !cache.TryGet(d, out _)) is { } lost)
                        return new PropertyFailure("RemovedRatingLost", $"'{RatingCache.KeyOf(lost)}' was rated and is gone after a reload without its set.");

                    foreach (var s in sets)
                    {
                        foreach (var d in s.Difficulties)
                        {
                            string k = RatingCache.KeyOf(d);
                            if (cache.TryGet(d, out var r)) memSnapshot[k] = r;
                        }
                    }

                    cache.Dispose();
                    await HangGuard.Within(queue.FlushAsync(), "the flush of the ratings").ConfigureAwait(false);
                }
            }
            finally
            {
                Volatile.Read(ref hold)?.Release.Set();
            }
            using (var reopened = OpenRtDatabase.Open(caseDir, writable: false))
            {
                var reloaded = new RatingStore(reopened).LoadValid(modelFp, official, RatingCache.Rates);
                if (reloaded.Count != memSnapshot.Count)
                    return new PropertyFailure("DbMemoryParityCount", $"DB has {reloaded.Count} keys, memory had {memSnapshot.Count}.");

                foreach (var (k, mem) in memSnapshot)
                {
                    if (!reloaded.TryGetValue(k, out var dbVal))
                        return new PropertyFailure("DbMissingKey", $"Key '{k}' present in memory but missing in DB.");
                    string? diff = DiffChartRatings(k, mem, dbVal);
                    if (diff != null)
                        return new PropertyFailure("DbMemoryMismatch", diff);
                }

                foreach (var s in SelectSets(sets, activeMask))
                {
                    var info = new FileInfo(s.ArchivePath!);
                    long expectedLen = info.Length;
                    long expectedTicks = info.LastWriteTimeUtc.Ticks;
                    bool expectedFailed = shouldFailByArchive[s.ArchivePath!];
                    foreach (var d in s.Difficulties)
                    {
                        string k = RatingCache.KeyOf(d);
                        if (!reloaded.TryGetValue(k, out var actual))
                            return new PropertyFailure("MissingActiveKey", $"Active key '{k}' missing after drain.");
                        if (actual.Length != expectedLen || actual.WriteTicks != expectedTicks || actual.Failed != expectedFailed)
                            return new PropertyFailure("StaleRatingPersisted",
                                $"Key '{k}' expected (len={expectedLen},ticks={expectedTicks},failed={expectedFailed}) but got (len={actual.Length},ticks={actual.WriteTicks},failed={actual.Failed}).");
                    }
                }
            }

            Directory.Delete(caseDir, recursive: true);
            return null;
        }

        private static List<BeatmapSet> SelectSets(BeatmapSet[] sets, int mask)
        {
            var list = new List<BeatmapSet>();
            for (int i = 0; i < sets.Length; i++)
            {
                if ((mask & (1 << i)) != 0) list.Add(sets[i]);
            }
            return list;
        }

        private static void WriteArchiveStamp(string path, string content, int version)
        {
            File.WriteAllText(path, content + new string('x', version * 3));
            var stamp = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(version * 10);
            File.SetLastWriteTimeUtc(path, stamp);
        }

        private static BeatmapSet MakeSet(string setKey, string archivePath, int diffCount)
        {
            var set = new BeatmapSet
            {
                SetKey = setKey,
                ArchivePath = archivePath,
                FolderPath = Path.GetDirectoryName(archivePath) ?? ""
            };
            for (int i = 0; i < diffCount; i++)
            {
                set.Difficulties.Add(new BeatmapDifficulty
                {
                    ParentSet = set,
                    EntryName = $"diff-{i}.rtm.json",
                    DiffId = $"{setKey}-d{i}",
                    Name = $"Diff {i}"
                });
            }
            return set;
        }

        private static ChartRatings BuildChartRatings(long length, long ticks, bool failed, int version)
        {
            if (failed)
                return new ChartRatings { Length = length, WriteTicks = ticks, Failed = true };
            var ratings = new ChartRatings { Length = length, WriteTicks = ticks, Failed = false };
            foreach (double rate in RatingCache.Rates)
            {
                ratings.At.Add(new RateRating
                {
                    Rate = rate,
                    Rr = Math.Round(10.0 + version * 0.5 + rate, 4),
                    RrStatus = RatingStatus.Rated,
                    Sr = Math.Round(3.0 + version * 0.25 + rate, 4)
                });
            }
            return ratings;
        }

        private static string? DiffChartRatings(string key, ChartRatings a, ChartRatings b)
        {
            if (a.Length != b.Length || a.WriteTicks != b.WriteTicks || a.Failed != b.Failed)
                return $"{key}: header mismatch ({a.Length},{a.WriteTicks},{a.Failed}) vs ({b.Length},{b.WriteTicks},{b.Failed})";
            if (a.At.Count != b.At.Count)
                return $"{key}: At.Count {a.At.Count} vs {b.At.Count}";
            for (int i = 0; i < a.At.Count; i++)
            {
                if (BitConverter.DoubleToInt64Bits(a.At[i].Rate) != BitConverter.DoubleToInt64Bits(b.At[i].Rate) ||
                    a.At[i].RrStatus != b.At[i].RrStatus ||
                    NullableDoubleBits(a.At[i].Rr) != NullableDoubleBits(b.At[i].Rr) ||
                    NullableDoubleBits(a.At[i].Sr) != NullableDoubleBits(b.At[i].Sr))
                    return $"{key}: rate[{i}] mismatch";
            }
            return null;
        }

        private static long? NullableDoubleBits(double? d) => d is double v ? BitConverter.DoubleToInt64Bits(v) : null;
        // =========================================================================
        // Domain 2: RatingStore corrupt/partial/mixed-version rows & legacy JSON chaos
        // =========================================================================

        private sealed record SeededRatingRow(
            string RatingKey,
            double Rate,
            long Length,
            long Ticks,
            string Model,
            string Official,
            double? Rr,
            int RrStatus,
            double? Sr,
            int Failed);

        private sealed record RatingStoreChaosCase(SeededRatingRow[] Rows)
        {
            public override string ToString() =>
                $"Rows({Rows.Length})=[{string.Join("; ", Rows.Select(r => $"({r.RatingKey},r={r.Rate},m={r.Model},o={r.Official},st={r.RrStatus},f={r.Failed},len={r.Length})"))}]";
        }

        [Test, CancelAfter(TimeoutBudgetMs)]
        public void RatingStoreCorruptPartialAndMixedVersionRowsProperty()
        {
            var sw = Stopwatch.StartNew();
            const string activeModel = "model-active-01";
            const string activeOfficial = "official-v1";
            const string otherModel = "model-other-99";
            const string otherOfficial = "official-v0";

            using var db = OpenRtDatabase.Open(Path.Combine(root, "rating-chaos-db"), writable: true);
            var store = new RatingStore(db);

            ForAll(
                nameof(RatingStoreCorruptPartialAndMixedVersionRowsProperty),
                seedDomain: 201,
                cases: StandardIterations,
                sw: sw,
                generate: (rng, _) => GenerateRatingRowChaosCase(rng, activeModel, activeOfficial, otherModel, otherOfficial),
                check: c => CheckRatingRowChaos(db, store, c, activeModel, activeOfficial),
                shrinkCandidates: ShrinkRatingRowChaosCase);
        }

        private static RatingStoreChaosCase GenerateRatingRowChaosCase(
            Random rng, string activeModel, string activeOfficial, string otherModel, string otherOfficial)
        {
            int keyCount = rng.Next(1, 7);
            var rows = new List<SeededRatingRow>();
            for (int k = 0; k < keyCount; k++)
            {
                string key = $"k{k}.rtm|d0";
                int mode = rng.Next(0, 7);
                long len = 1000 + k * 100;
                long ticks = 638_700_000_000_000_000L + k;
                switch (mode)
                {
                    case 0: // Complete valid active
                        foreach (double r in RatingCache.Rates)
                            rows.Add(new(key, r, len, ticks, activeModel, activeOfficial, 12.5 + r, (int)RatingStatus.Rated, 4.2, 0));
                        break;
                    case 1: // Missing one rate
                    {
                        int drop = rng.Next(0, RatingCache.Rates.Count);
                        for (int i = 0; i < RatingCache.Rates.Count; i++)
                            if (i != drop)
                                rows.Add(new(key, RatingCache.Rates[i], len, ticks, activeModel, activeOfficial, 11.0, (int)RatingStatus.Rated, 3.5, 0));
                        break;
                    }
                    case 2: // Extra unknown rate
                        foreach (double r in RatingCache.Rates)
                            rows.Add(new(key, r, len, ticks, activeModel, activeOfficial, 11.0, (int)RatingStatus.Rated, 3.5, 0));
                        rows.Add(new(key, rng.Next(2) == 0 ? 2.0 : 0.5, len, ticks, activeModel, activeOfficial, 9.0, (int)RatingStatus.Rated, 3.0, 0));
                        break;
                    case 3: // Other model/official version
                        foreach (double r in RatingCache.Rates)
                            rows.Add(new(key, r, len, ticks, rng.Next(2) == 0 ? otherModel : activeModel,
                                rng.Next(2) == 0 ? otherOfficial : activeOfficial, 10.0, (int)RatingStatus.Rated, 3.1, 0));
                        break;
                    case 4: // Mixed version across rates of same key
                        rows.Add(new(key, RatingCache.Rates[0], len, ticks, activeModel, activeOfficial, 10.0, (int)RatingStatus.Rated, 3.0, 0));
                        rows.Add(new(key, RatingCache.Rates[1], len, ticks, otherModel, activeOfficial, 10.0, (int)RatingStatus.Rated, 3.0, 0));
                        rows.Add(new(key, RatingCache.Rates[2], len, ticks, activeModel, otherOfficial, 10.0, (int)RatingStatus.Rated, 3.0, 0));
                        break;
                    case 5: // failed=1 alongside stale rated rows
                        rows.Add(new(key, 0.0, len + 50, ticks + 50, activeModel, activeOfficial, null, (int)RatingStatus.Failed, null, 1));
                        rows.Add(new(key, RatingCache.Rates[0], len, ticks, activeModel, activeOfficial, 9.5, (int)RatingStatus.Rated, 2.5, 0));
                        rows.Add(new(key, RatingCache.Rates[1], len, ticks, activeModel, activeOfficial, 10.5, (int)RatingStatus.Rated, 3.5, 0));
                        break;
                    case 6: // Invalid rr_status
                        foreach (double r in RatingCache.Rates)
                            rows.Add(new(key, r, len, ticks, activeModel, activeOfficial, 11.0, r == 1.0 ? 99 : (int)RatingStatus.Rated, 3.5, 0));
                        break;
                }
            }
            return new RatingStoreChaosCase(rows.ToArray());
        }
        private static IEnumerable<RatingStoreChaosCase> ShrinkRatingRowChaosCase(RatingStoreChaosCase c)
        {
            var keys = c.Rows.Select(r => r.RatingKey).Distinct(StringComparer.Ordinal).ToArray();
            if (keys.Length > 1)
            {
                for (int i = keys.Length - 1; i >= 0; i--)
                {
                    string drop = keys[i];
                    yield return new RatingStoreChaosCase(c.Rows.Where(r => r.RatingKey != drop).ToArray());
                }
            }
            if (c.Rows.Length > 1)
            {
                for (int i = c.Rows.Length - 1; i >= 0; i--)
                    yield return new RatingStoreChaosCase(c.Rows.Where((_, idx) => idx != i).ToArray());
            }
        }

        private static PropertyFailure? CheckRatingRowChaos(
            OpenRtDatabase db,
            RatingStore store,
            RatingStoreChaosCase c,
            string activeModel,
            string activeOfficial)
        {
            db.ExecuteWriteTransaction((conn, tx) =>
            {
                using (var clear = conn.CreateCommand())
                {
                    clear.Transaction = tx;
                    clear.CommandText = "DELETE FROM chart_ratings;";
                    clear.ExecuteNonQuery();
                }
                using var ins = conn.CreateCommand();
                ins.Transaction = tx;
                ins.CommandText = """
                    INSERT INTO chart_ratings (
                        rating_key, chart_hash, rate, file_length, write_ticks,
                        model_fingerprint, official_version, rr, rr_status, sr, failed, updated_utc
                    ) VALUES (
                        $k, '', $r, $len, $ticks, $m, $o, $rr, $st, $sr, $f, '2026-01-01T00:00:00Z'
                    );
                    """;
                var pk = ins.Parameters.Add("$k", SqliteType.Text);
                var pr = ins.Parameters.Add("$r", SqliteType.Real);
                var plen = ins.Parameters.Add("$len", SqliteType.Integer);
                var pticks = ins.Parameters.Add("$ticks", SqliteType.Integer);
                var pm = ins.Parameters.Add("$m", SqliteType.Text);
                var po = ins.Parameters.Add("$o", SqliteType.Text);
                var prr = ins.Parameters.Add("$rr", SqliteType.Real);
                var pst = ins.Parameters.Add("$st", SqliteType.Integer);
                var psr = ins.Parameters.Add("$sr", SqliteType.Real);
                var pf = ins.Parameters.Add("$f", SqliteType.Integer);

                foreach (var row in c.Rows)
                {
                    pk.Value = row.RatingKey;
                    pr.Value = row.Rate;
                    plen.Value = row.Length;
                    pticks.Value = row.Ticks;
                    pm.Value = row.Model;
                    po.Value = row.Official;
                    prr.Value = (object?)row.Rr ?? DBNull.Value;
                    pst.Value = row.RrStatus;
                    psr.Value = (object?)row.Sr ?? DBNull.Value;
                    pf.Value = row.Failed;
                    ins.ExecuteNonQuery();
                }
            });

            int otherBefore = CountOtherVersionRows(db, activeModel, activeOfficial);
            var loaded = store.LoadValid(activeModel, activeOfficial, RatingCache.Rates);
            int otherAfterLoad = CountOtherVersionRows(db, activeModel, activeOfficial);
            if (otherAfterLoad != otherBefore)
                return new PropertyFailure("OtherVersionDeletedOnLoad", $"Other-version rows changed {otherBefore} -> {otherAfterLoad}.");

            var expectedRates = RatingCache.Rates.OrderBy(x => x).ToArray();
            var matchingGroups = c.Rows
                .Where(r => r.Model == activeModel && r.Official == activeOfficial)
                .GroupBy(r => r.RatingKey, StringComparer.Ordinal);

            int expectedValidCount = 0;
            foreach (var grp in matchingGroups)
            {
                var ordered = grp.OrderBy(r => r.Rate).ToList();
                var failedRows = ordered.Where(r => r.Failed != 0).ToList();
                if (failedRows.Count > 0)
                {
                    expectedValidCount++;
                    var lastFailed = failedRows[^1];
                    if (!loaded.TryGetValue(grp.Key, out var actual) || !actual.Failed ||
                        actual.Length != lastFailed.Length || actual.WriteTicks != lastFailed.Ticks || actual.At.Count != 0)
                        return new PropertyFailure("FailedRowMismatch", $"Key '{grp.Key}' failed-sentinel load mismatch.");
                    continue;
                }

                bool allValidStatus = ordered.All(r => r.RrStatus is (int)RatingStatus.Rated or (int)RatingStatus.Unrated or (int)RatingStatus.Failed);
                bool exactRates = ordered.Count == expectedRates.Length &&
                    ordered.Zip(expectedRates).All(p => Math.Abs(p.First.Rate - p.Second) <= ChartRatings.RateTolerance);
                if (allValidStatus && exactRates)
                {
                    expectedValidCount++;
                    if (!loaded.TryGetValue(grp.Key, out var actual) || actual.Failed || actual.At.Count != expectedRates.Length)
                        return new PropertyFailure("ValidRowMissing", $"Valid key '{grp.Key}' missing or malformed on LoadValid.");
                }
                else if (loaded.ContainsKey(grp.Key))
                {
                    return new PropertyFailure("CorruptRowLoaded", $"Corrupt/partial key '{grp.Key}' should have been rejected.");
                }
            }

            if (loaded.Count != expectedValidCount)
                return new PropertyFailure("LoadedCountMismatch", $"Loaded {loaded.Count} keys, expected {expectedValidCount}.");

            // Saving an unrelated key must also preserve all other-version rows.
            store.SaveChanges(
                new Dictionary<string, ChartRatings>(StringComparer.Ordinal)
                {
                    ["unrelated.rtm|d0"] = BuildChartRatings(500, 12345, failed: false, version: 1)
                },
                Array.Empty<string>(),
                activeModel,
                activeOfficial);
            int otherAfterSave = CountOtherVersionRows(db, activeModel, activeOfficial);
            if (otherAfterSave != otherBefore)
                return new PropertyFailure("OtherVersionDeletedOnSave", $"Other-version rows changed {otherBefore} -> {otherAfterSave} after unrelated save.");

            return null;
        }

        private static int CountOtherVersionRows(OpenRtDatabase db, string activeModel, string activeOfficial)
        {
            using var conn = db.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM chart_ratings WHERE model_fingerprint <> $m OR official_version <> $o;";
            cmd.Parameters.AddWithValue("$m", activeModel);
            cmd.Parameters.AddWithValue("$o", activeOfficial);
            return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
        private sealed record LegacyJsonChaosCase(bool IsRatingsJson, string Payload)
        {
            public override string ToString() =>
                $"{(IsRatingsJson ? "ratings.json" : "chart-index.json")}: {Payload}";
        }

        [Test, CancelAfter(TimeoutBudgetMs)]
        public void LegacyRatingsJsonChaosProperty()
        {
            var sw = Stopwatch.StartNew();
            string modelFp = FingerprintOf(defaultModelPath);
            string official = OfficialFormulas.FormulaVersion;
            string[] ratingPayloads =
            {
                "", "{not json", "null", "[]",
                "{\"version\":5,\"model\":\"" + modelFp + "\",\"official\":\"" + official + "\",\"rates\":[0.75,1.0,1.5],\"entries\":null}",
                "{\"version\":5,\"model\":\"" + modelFp + "\",\"official\":\"" + official + "\",\"rates\":null,\"entries\":{}}",
                "{\"version\":5,\"model\":\"" + modelFp + "\",\"official\":\"" + official + "\",\"rates\":[0.75,1.0,1.5],\"entries\":{\"a\":null}}",
                "{\"version\":5,\"model\":\"" + modelFp + "\",\"official\":\"" + official + "\",\"rates\":[0.75,1.0,1.5],\"entries\":{\"a\":{\"at\":null}}}",
                "{\"version\":5,\"model\":\"" + modelFp + "\",\"official\":\"" + official + "\",\"rates\":[0.75,1.0,1.5],\"entries\":{\"a\":{\"at\":[null]}}}",
                "{\"version\":5,\"model\":\"" + modelFp + "\",\"official\":\"" + official + "\",\"rates\":[0.75,1.0,1.5],\"entries\":{\"a\":{\"length\":10,\"ticks\":20,\"at\":[{\"rate\":0.75,\"rr\":10.0,\"rrStatus\":99,\"sr\":3.0},{\"rate\":1.0,\"rr\":11.0,\"rrStatus\":0,\"sr\":4.0},{\"rate\":1.5,\"rr\":12.0,\"rrStatus\":0,\"sr\":5.0}]}}}",
                "{\"version\":99,\"model\":\"other\",\"official\":\"other\",\"rates\":[1.0],\"entries\":{}}"
            };
            int runId = 0;
            ForAll(nameof(LegacyRatingsJsonChaosProperty), 202, 60, sw,
                (rng, idx) =>
                {
                    if (idx < ratingPayloads.Length) return new LegacyJsonChaosCase(true, ratingPayloads[idx]);
                    string p = ratingPayloads[rng.Next(ratingPayloads.Length)];
                    return new LegacyJsonChaosCase(true, p.Length > 1 ? p[..rng.Next(1, p.Length)] : p);
                },
                c => CheckLegacyJsonChaos(c, Interlocked.Increment(ref runId), modelFp, official),
                c => c.Payload.Length > 2 ? new[] { c with { Payload = c.Payload[..(c.Payload.Length / 2)] } } : Array.Empty<LegacyJsonChaosCase>());
        }

        [Test, CancelAfter(TimeoutBudgetMs)]
        public void LegacyChartIndexJsonChaosProperty()
        {
            var sw = Stopwatch.StartNew();
            string modelFp = FingerprintOf(defaultModelPath);
            string official = OfficialFormulas.FormulaVersion;
            string[] indexPayloads =
            {
                "", "{truncated", "null", "[]",
                "{\"version\":3,\"entries\":null}",
                "{\"version\":3,\"entries\":{\"a.rtm\":null}}",
                "{\"version\":3,\"entries\":{\"a.rtm\":{\"length\":10,\"writeTicks\":20,\"setKey\":\"k\",\"meta\":null,\"difficulties\":[null]}}}",
                "{\"version\":3,\"entries\":{\"a.rtm\":{\"length\":10,\"writeTicks\":20,\"setKey\":\"k\",\"meta\":{\"timingPoints\":[null]},\"difficulties\":[]}}}",
                "{\"version\":2,\"entries\":{}}"
            };
            int runId = 0;
            ForAll(nameof(LegacyChartIndexJsonChaosProperty), 204, 60, sw,
                (rng, idx) =>
                {
                    if (idx < indexPayloads.Length) return new LegacyJsonChaosCase(false, indexPayloads[idx]);
                    string p = indexPayloads[rng.Next(indexPayloads.Length)];
                    return new LegacyJsonChaosCase(false, p.Length > 1 ? p[..rng.Next(1, p.Length)] : p);
                },
                c => CheckLegacyJsonChaos(c, Interlocked.Increment(ref runId), modelFp, official),
                c => c.Payload.Length > 2 ? new[] { c with { Payload = c.Payload[..(c.Payload.Length / 2)] } } : Array.Empty<LegacyJsonChaosCase>());
        }

        private PropertyFailure? CheckLegacyJsonChaos(LegacyJsonChaosCase c, int runId, string modelFp, string official)
        {
            string dir = Path.Combine(root, $"legacy-{runId}");
            string cacheDir = Path.Combine(dir, "Cache");
            Directory.CreateDirectory(cacheDir);
            try
            {
                if (c.IsRatingsJson)
                {
                    string ratingsPath = ChartLibrary.RatingsPath(dir);
                    File.WriteAllText(ratingsPath, c.Payload);
                    using var db = OpenRtDatabase.Open(dir, writable: true);
                    var store = new RatingStore(db);
                    var first = store.LoadValid(modelFp, official, RatingCache.Rates, ratingsPath);
                    var second = store.LoadValid(modelFp, official, RatingCache.Rates);
                    if (first.Count != second.Count)
                        return new PropertyFailure("LegacyImportReopenDivergence",
                            $"First load returned {first.Count} entry(ies), reopen from DB returned {second.Count}.");
                }
                else
                {
                    string indexPath = ChartLibrary.IndexPath(dir);
                    File.WriteAllText(indexPath, c.Payload);
                    using var db = OpenRtDatabase.Open(dir, writable: true);
                    var store = new LibraryStore(db);
                    var first = store.LoadEntries(indexPath);
                    var second = store.LoadEntries();
                    if (first.Count != second.Count)
                        return new PropertyFailure("LegacyIndexReopenDivergence",
                            $"First load returned {first.Count} entry(ies), reopen from DB returned {second.Count}.");
                }
                return null;
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            }
        }
        [Test, CancelAfter(TimeoutBudgetMs)]
        public void PersistFalseAndReadOnlyCreatesZeroFilesProperty()
        {
            var sw = Stopwatch.StartNew();
            string modelFp = FingerprintOf(defaultModelPath);
            string official = OfficialFormulas.FormulaVersion;

            ForAll(
                nameof(PersistFalseAndReadOnlyCreatesZeroFilesProperty),
                seedDomain: 203,
                cases: 40,
                sw: sw,
                generate: (rng, i) => (CaseId: i, WithLegacyJson: i % 2 == 1, SeedWritableDb: i % 4 == 3),
                check: c =>
                {
                    string dir = Path.Combine(root, $"ro-{c.CaseId}");
                    Directory.CreateDirectory(dir);
                    try
                    {
                        var initialFiles = Directory.GetFileSystemEntries(dir, "*", SearchOption.AllDirectories)
                            .OrderBy(p => p, StringComparer.Ordinal).ToArray();

                        if (!c.SeedWritableDb)
                        {
                            using var roDb = OpenRtDatabase.Open(dir, writable: false);
                            var libStore = new LibraryStore(roDb);
                            var ratingStore = new RatingStore(roDb);
                            _ = ChartLibrary.LoadAll(dir, libStore);
                            using var cache = new RatingCache(ratingStore, ChartLibrary.RatingsPath(dir), defaultModelPath, workers: 1, persist: false,
                                rater: _ => BuildChartRatings(10, 20, false, 1));
                            cache.Save();
                            _ = PreviewData.Load(null, dir);

                            var afterFiles = Directory.GetFileSystemEntries(dir, "*", SearchOption.AllDirectories)
                                .OrderBy(p => p, StringComparer.Ordinal).ToArray();
                            if (!initialFiles.SequenceEqual(afterFiles))
                                return new PropertyFailure("DiskMutationOnReadOnly",
                                    $"writable:false/persist:false created disk entries: {string.Join(", ", afterFiles.Except(initialFiles))}");
                            return null;
                        }

                        // Even with a writable DB, RatingCache(..., persist: false) must not write legacy JSON into SQLite.
                        string legacyPath = ChartLibrary.RatingsPath(dir);
                        Directory.CreateDirectory(Path.GetDirectoryName(legacyPath)!);
                        string legacyJson = JsonConvert.SerializeObject(new
                        {
                            version = 5,
                            model = modelFp,
                            official,
                            rates = RatingCache.Rates,
                            entries = new Dictionary<string, ChartRatings>
                            {
                                ["k.rtm|d0"] = BuildChartRatings(123, 456, false, 1)
                            }
                        });
                        File.WriteAllText(legacyPath, legacyJson);

                        using var wDb = OpenRtDatabase.Open(dir, writable: true);
                        var wStore = new RatingStore(wDb);
                        using (var noPersistCache = new RatingCache(wStore, legacyRatingsPath: legacyPath, modelPath: defaultModelPath, workers: 1, persist: false,
                            rater: _ => BuildChartRatings(10, 20, false, 1)))
                        {
                            noPersistCache.Save();
                        }

                        using var conn = wDb.CreateConnection();
                        using var cmd = conn.CreateCommand();
                        cmd.CommandText = "SELECT COUNT(*) FROM chart_ratings;";
                        long rowCount = (long)cmd.ExecuteScalar()!;
                        if (rowCount != 0)
                            return new PropertyFailure("PersistFalseMutatedDatabase",
                                $"RatingCache(..., persist: false) wrote {rowCount} row(s) into chart_ratings during legacy import.");
                        return null;
                    }
                    finally
                    {
                        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
                    }
                },
                shrinkCandidates: _ => Array.Empty<(int, bool, bool)>());
        }
        // =========================================================================
        // Domain 3: LibraryStore timing/metadata round-trip & atomic rollback
        // =========================================================================

        private static readonly string[] UnicodeFragments =
        {
            "普通の曲", "한국어 차트", "Кириллица", "العربية", "𝄞 Musical",
            "cafe\u0301", "O'Reilly\"; DROP TABLE map_sets;--", "path\\with\"quotes\tand\nnewlines",
            "★☆♪♫", "", "plain-ascii-123"
        };

        private sealed record LibraryRoundTripCase(string SourcePath, ChartIndexEntry Entry)
        {
            public override string ToString() =>
                $"Path='{SourcePath}', Song='{Entry.Meta.SongName}', Bgs={Entry.Meta.BackgroundFiles.Count}, Tps={Entry.Meta.TimingPoints.Count}, Diffs={Entry.Difficulties.Count}";
        }

        [Test, CancelAfter(TimeoutBudgetMs)]
        public void LibraryStoreTimingAndMetadataRoundTripProperty()
        {
            var sw = Stopwatch.StartNew();
            using var db = OpenRtDatabase.Open(Path.Combine(root, "lib-rt-db"), writable: true);
            var store = new LibraryStore(db);

            ForAll(
                nameof(LibraryStoreTimingAndMetadataRoundTripProperty),
                seedDomain: 301,
                cases: StandardIterations,
                sw: sw,
                generate: GenerateLibraryRoundTripCase,
                check: c => CheckLibraryRoundTrip(db, store, c),
                shrinkCandidates: ShrinkLibraryRoundTripCase);
        }

        private static LibraryRoundTripCase GenerateLibraryRoundTripCase(Random rng, int run)
        {
            string sourcePath = $"/library/{RandomUnicode(rng, 2)}/set-{run}.rtm";
            int bgCount = rng.Next(0, 5);
            var bgs = new List<string>(bgCount);
            for (int i = 0; i < bgCount; i++)
                bgs.Add($"{RandomUnicode(rng, 2)}-{i}.png");

            int tpCount = rng.Next(0, 6);
            var tps = new List<TimingPoint>(tpCount);
            for (int i = 0; i < tpCount; i++)
            {
                TimeSpan? offset = rng.Next(4) switch
                {
                    0 => null,
                    1 => TimeSpan.FromTicks(-rng.NextInt64(1, 50_000_000_000L)),
                    2 => TimeSpan.Zero,
                    _ => TimeSpan.FromTicks(rng.NextInt64(1, ChartTime.MaxMagnitudeTicks / 4))
                };
                double? timeSeconds = rng.Next(5) switch
                {
                    0 => null,
                    1 => 0.0,
                    2 => -RandomExactDouble(rng),
                    3 => RandomExactDouble(rng),
                    _ => BitConverter.Int64BitsToDouble(rng.NextInt64(1, 1L << 40)) // subnormal
                };
                int[]? sig = rng.Next(4) switch
                {
                    0 => null,
                    1 => Array.Empty<int>(),
                    2 => new[] { 4, 4 },
                    _ => new[] { rng.Next(1, 13), rng.Next(1, 17) }
                };
                var tp = new TimingPoint
                {
                    Offset = offset,
                    TimeSeconds = timeSeconds,
                    Bpm = 10.0 + RandomExactDouble(rng) * 300.0,
                    TimeSignature = sig
                };
                tp.Time = offset ?? ChartTime.FromSeconds(timeSeconds ?? 0.0);
                tps.Add(tp);
            }

            int diffCount = rng.Next(0, 7);
            var diffs = new List<DifficultySummary>(diffCount);
            for (int i = 0; i < diffCount; i++)
            {
                diffs.Add(new DifficultySummary
                {
                    EntryName = $"charts/{RandomUnicode(rng, 1)}-{i}.rtm.json",
                    DiffId = $"diff-{run}-{i}",
                    Name = RandomUnicode(rng, 2),
                    OverallDifficulty = RandomExactDouble(rng) * 10.0,
                    StarRating = RandomExactDouble(rng) * 12.0,
                    StarRatingNC = rng.Next(2) == 0 ? null : RandomExactDouble(rng) * 14.0,
                    StarRatingHT = rng.Next(2) == 0 ? null : RandomExactDouble(rng) * 9.0,
                    BgFile = rng.Next(2) == 0 ? null : $"{RandomUnicode(rng, 1)}.jpg",
                    BackgroundEntryName = rng.Next(2) == 0 ? null : $"bg/{i}.jpg",
                    CustomKeysEnabled = rng.Next(2) == 0,
                    NumberRowEnabled = rng.Next(2) == 0,
                    SpacebarEnabled = rng.Next(2) == 0,
                    NoteCount = rng.Next(0, 50_000),
                    TapCount = rng.Next(0, 30_000),
                    HoldCount = rng.Next(0, 10_000),
                    CatchCount = rng.Next(0, 5_000),
                    TypingSectionCount = rng.Next(0, 500),
                    Length = TimeSpan.FromTicks(rng.NextInt64(0, 600L * TimeSpan.TicksPerSecond))
                });
            }
            var entry = new ChartIndexEntry
            {
                Length = rng.NextInt64(0, 10_000_000L),
                WriteTicks = rng.NextInt64(0, DateTime.MaxValue.Ticks),
                SetKey = $"key-{run}-{RandomUnicode(rng, 1)}",
                AudioEntryName = rng.Next(2) == 0 ? null : $"audio/{RandomUnicode(rng, 1)}.ogg",
                BackgroundEntryName = rng.Next(2) == 0 ? null : $"img/{RandomUnicode(rng, 1)}.png",
                Meta = new BeatmapMeta
                {
                    MapsetId = rng.Next(2) == 0 ? "" : $"ms-{run}",
                    SongName = RandomUnicode(rng, 3),
                    ArtistName = RandomUnicode(rng, 2),
                    Mapper = RandomUnicode(rng, 2),
                    Description = RandomUnicode(rng, 3),
                    Tags = RandomUnicode(rng, 3),
                    Language = RandomUnicode(rng, 1),
                    Explicit = rng.Next(2) == 0,
                    Bpm = 1.0 + RandomExactDouble(rng) * 400.0,
                    Offset = TimeSpan.FromTicks(rng.NextInt64(-10_000_000_000L, 10_000_000_000L)),
                    PreviewTime = TimeSpan.FromTicks(rng.NextInt64(-1_000_000_000L, 3_600_000_000_000L)),
                    AudioFile = $"{RandomUnicode(rng, 1)}.mp3",
                    VideoFile = rng.Next(2) == 0 ? null : $"{RandomUnicode(rng, 1)}.mp4",
                    HasCustomHitsounds = rng.Next(2) == 0,
                    BackgroundFiles = bgs,
                    TimingPoints = tps
                },
                Difficulties = diffs
            };
            return new LibraryRoundTripCase(sourcePath, entry);
        }

        private static string RandomUnicode(Random rng, int parts)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < parts; i++)
                sb.Append(UnicodeFragments[rng.Next(UnicodeFragments.Length)]);
            return sb.ToString();
        }

        private static double RandomExactDouble(Random rng) =>
            Math.Round(rng.NextDouble() * 1000.0, 9) + (rng.Next(1, 999) * 1e-12);

        private static IEnumerable<LibraryRoundTripCase> ShrinkLibraryRoundTripCase(LibraryRoundTripCase c)
        {
            if (c.Entry.Difficulties.Count > 1)
                yield return c with { Entry = CloneEntry(c.Entry, diffs: c.Entry.Difficulties.Take(1).ToList()) };
            if (c.Entry.Meta.TimingPoints.Count > 1)
                yield return c with { Entry = CloneEntry(c.Entry, tps: c.Entry.Meta.TimingPoints.Take(1).ToList()) };
            if (c.Entry.Meta.BackgroundFiles.Count > 1)
                yield return c with { Entry = CloneEntry(c.Entry, bgs: c.Entry.Meta.BackgroundFiles.Take(1).ToList()) };
        }

        private static ChartIndexEntry CloneEntry(
            ChartIndexEntry e,
            List<DifficultySummary>? diffs = null,
            List<TimingPoint>? tps = null,
            List<string>? bgs = null) => new()
        {
            Length = e.Length,
            WriteTicks = e.WriteTicks,
            SetKey = e.SetKey,
            AudioEntryName = e.AudioEntryName,
            BackgroundEntryName = e.BackgroundEntryName,
            Meta = new BeatmapMeta
            {
                MapsetId = e.Meta.MapsetId,
                SongName = e.Meta.SongName,
                ArtistName = e.Meta.ArtistName,
                Mapper = e.Meta.Mapper,
                Description = e.Meta.Description,
                Tags = e.Meta.Tags,
                Language = e.Meta.Language,
                Explicit = e.Meta.Explicit,
                Bpm = e.Meta.Bpm,
                Offset = e.Meta.Offset,
                PreviewTime = e.Meta.PreviewTime,
                AudioFile = e.Meta.AudioFile,
                VideoFile = e.Meta.VideoFile,
                HasCustomHitsounds = e.Meta.HasCustomHitsounds,
                BackgroundFiles = bgs ?? new List<string>(e.Meta.BackgroundFiles),
                TimingPoints = tps ?? new List<TimingPoint>(e.Meta.TimingPoints)
            },
            Difficulties = diffs ?? new List<DifficultySummary>(e.Difficulties)
        };
        private static PropertyFailure? CheckLibraryRoundTrip(OpenRtDatabase db, LibraryStore store, LibraryRoundTripCase c)
        {
            db.ExecuteWriteTransaction((conn, tx) =>
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "DELETE FROM map_sets;";
                cmd.ExecuteNonQuery();
            });

            store.ApplyChanges(
                new Dictionary<string, ChartIndexEntry>(StringComparer.Ordinal) { [c.SourcePath] = c.Entry },
                Array.Empty<string>());

            var loaded = store.LoadEntries();
            if (loaded.Count != 1 || !loaded.TryGetValue(c.SourcePath, out var actual))
                return new PropertyFailure("MissingRoundTripKey", $"Expected 1 key '{c.SourcePath}', got {loaded.Count}.");

            string? diff = DiffLibraryEntries(c.Entry, actual);
            return diff == null ? null : new PropertyFailure("BitExactMismatch", diff);
        }

        private static string? DiffLibraryEntries(ChartIndexEntry exp, ChartIndexEntry act)
        {
            if (exp.Length != act.Length || exp.WriteTicks != act.WriteTicks || exp.SetKey != act.SetKey ||
                exp.AudioEntryName != act.AudioEntryName || exp.BackgroundEntryName != act.BackgroundEntryName)
                return "Top-level ChartIndexEntry mismatch";

            BeatmapMeta em = exp.Meta, am = act.Meta;
            if (em.MapsetId != am.MapsetId || em.SongName != am.SongName || em.ArtistName != am.ArtistName ||
                em.Mapper != am.Mapper || em.Description != am.Description || em.Tags != am.Tags ||
                em.Language != am.Language || em.Explicit != am.Explicit ||
                BitConverter.DoubleToInt64Bits(em.Bpm) != BitConverter.DoubleToInt64Bits(am.Bpm) ||
                em.Offset.Ticks != am.Offset.Ticks || em.PreviewTime.Ticks != am.PreviewTime.Ticks ||
                em.AudioFile != am.AudioFile || em.VideoFile != am.VideoFile ||
                em.HasCustomHitsounds != am.HasCustomHitsounds)
                return "BeatmapMeta scalar mismatch";

            if (!em.BackgroundFiles.SequenceEqual(am.BackgroundFiles, StringComparer.Ordinal))
                return $"BackgroundFiles mismatch: {em.BackgroundFiles.Count} vs {am.BackgroundFiles.Count}";

            if (em.TimingPoints.Count != am.TimingPoints.Count)
                return $"TimingPoints count {em.TimingPoints.Count} vs {am.TimingPoints.Count}";

            for (int i = 0; i < em.TimingPoints.Count; i++)
            {
                TimingPoint et = em.TimingPoints[i], at = am.TimingPoints[i];
                if (et.Offset?.Ticks != at.Offset?.Ticks ||
                    NullableDoubleBits(et.TimeSeconds) != NullableDoubleBits(at.TimeSeconds) ||
                    et.Time.Ticks != at.Time.Ticks ||
                    BitConverter.DoubleToInt64Bits(et.Bpm) != BitConverter.DoubleToInt64Bits(at.Bpm))
                    return $"TimingPoint[{i}] mismatch: offset=({et.Offset?.Ticks} vs {at.Offset?.Ticks}), ts=({et.TimeSeconds} vs {at.TimeSeconds}), time=({et.Time.Ticks} vs {at.Time.Ticks}), bpm=({et.Bpm} vs {at.Bpm})";
                if ((et.TimeSignature == null) != (at.TimeSignature == null) ||
                    (et.TimeSignature != null && !et.TimeSignature.SequenceEqual(at.TimeSignature!)))
                    return $"TimingPoint[{i}] TimeSignature mismatch";
            }

            if (exp.Difficulties.Count != act.Difficulties.Count)
                return $"Difficulties count {exp.Difficulties.Count} vs {act.Difficulties.Count}";

            for (int i = 0; i < exp.Difficulties.Count; i++)
            {
                DifficultySummary ed = exp.Difficulties[i], ad = act.Difficulties[i];
                if (ed.EntryName != ad.EntryName || ed.DiffId != ad.DiffId || ed.Name != ad.Name ||
                    BitConverter.DoubleToInt64Bits(ed.OverallDifficulty) != BitConverter.DoubleToInt64Bits(ad.OverallDifficulty) ||
                    BitConverter.DoubleToInt64Bits(ed.StarRating) != BitConverter.DoubleToInt64Bits(ad.StarRating) ||
                    NullableDoubleBits(ed.StarRatingNC) != NullableDoubleBits(ad.StarRatingNC) ||
                    NullableDoubleBits(ed.StarRatingHT) != NullableDoubleBits(ad.StarRatingHT) ||
                    ed.BgFile != ad.BgFile || ed.BackgroundEntryName != ad.BackgroundEntryName ||
                    ed.CustomKeysEnabled != ad.CustomKeysEnabled || ed.NumberRowEnabled != ad.NumberRowEnabled ||
                    ed.SpacebarEnabled != ad.SpacebarEnabled || ed.NoteCount != ad.NoteCount ||
                    ed.TapCount != ad.TapCount || ed.HoldCount != ad.HoldCount ||
                    ed.CatchCount != ad.CatchCount || ed.TypingSectionCount != ad.TypingSectionCount ||
                    ed.Length.Ticks != ad.Length.Ticks)
                    return $"Difficulty[{i}] mismatch";
            }
            return null;
        }
        private enum PoisonMode { SqlTriggerOnCharts, NullDifficultyElement, NonFiniteTimingBpm }

        private sealed record PoisonRollbackCase(int PriorCount, PoisonMode Mode, bool IncludeRemoval, bool IncludeValidSibling)
        {
            public override string ToString() =>
                $"Prior={PriorCount}, Mode={Mode}, Remove={IncludeRemoval}, Sibling={IncludeValidSibling}";
        }

        [Test, CancelAfter(TimeoutBudgetMs)]
        public void LibraryStorePoisonUpsertAtomicRollbackProperty()
        {
            var sw = Stopwatch.StartNew();
            using var db = OpenRtDatabase.Open(Path.Combine(root, "lib-poison-db"), writable: true);
            var store = new LibraryStore(db);

            db.ExecuteWriteTransaction((conn, tx) =>
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    CREATE TRIGGER IF NOT EXISTS trg_poison_chart BEFORE INSERT ON charts
                    WHEN NEW.diff_id = '__POISON__'
                    BEGIN
                        SELECT RAISE(ABORT, 'poison chart rejected');
                    END;
                    """;
                cmd.ExecuteNonQuery();
            });

            ForAll(
                nameof(LibraryStorePoisonUpsertAtomicRollbackProperty),
                seedDomain: 302,
                cases: 150,
                sw: sw,
                generate: (rng, _) => new PoisonRollbackCase(
                    PriorCount: rng.Next(1, 5),
                    Mode: (PoisonMode)rng.Next(0, 3),
                    IncludeRemoval: rng.Next(2) == 0,
                    IncludeValidSibling: rng.Next(2) == 0),
                check: c => CheckPoisonRollback(db, store, c),
                shrinkCandidates: c => c.PriorCount > 1
                    ? new[] { c with { PriorCount = 1 } }
                    : Array.Empty<PoisonRollbackCase>());
        }

        private static PropertyFailure? CheckPoisonRollback(OpenRtDatabase db, LibraryStore store, PoisonRollbackCase c)
        {
            db.ExecuteWriteTransaction((conn, tx) =>
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "DELETE FROM map_sets;";
                cmd.ExecuteNonQuery();
            });

            var rng = CreateRng(c.PriorCount * 17 + (int)c.Mode, 303);
            var prior = new Dictionary<string, ChartIndexEntry>(StringComparer.Ordinal);
            for (int i = 0; i < c.PriorCount; i++)
            {
                var gen = GenerateLibraryRoundTripCase(rng, i);
                prior[gen.SourcePath] = gen.Entry;
            }
            store.ApplyChanges(prior, Array.Empty<string>());

            var poisonBatch = new Dictionary<string, ChartIndexEntry>(StringComparer.Ordinal);
            if (c.IncludeValidSibling)
            {
                var sibling = GenerateLibraryRoundTripCase(rng, 999);
                poisonBatch[sibling.SourcePath] = sibling.Entry;
            }

            var poisonEntry = GenerateLibraryRoundTripCase(rng, 777).Entry;
            switch (c.Mode)
            {
                case PoisonMode.SqlTriggerOnCharts:
                    poisonEntry.Difficulties.Add(new DifficultySummary { EntryName = "p.rtm.json", DiffId = "__POISON__", Name = "Poison" });
                    break;
                case PoisonMode.NullDifficultyElement:
                    poisonEntry.Difficulties.Add(null!);
                    break;
                case PoisonMode.NonFiniteTimingBpm:
                    poisonEntry.Meta.TimingPoints.Add(new TimingPoint { Bpm = double.NaN });
                    break;
            }
            poisonBatch["/library/poison-set.rtm"] = poisonEntry;

            var removed = c.IncludeRemoval ? new[] { prior.Keys.First() } : Array.Empty<string>();
            bool threw = false;
            try
            {
                store.ApplyChanges(poisonBatch, removed);
            }
            catch (Exception)
            {
                threw = true;
            }

            if (!threw)
                return new PropertyFailure("PoisonDidNotThrow", $"Poison mode {c.Mode} unexpectedly succeeded.");

            var after = store.LoadEntries();
            if (after.Count != prior.Count)
                return new PropertyFailure("RollbackCountMismatch", $"Expected {prior.Count} prior set(s) after rollback, got {after.Count}.");

            foreach (var (path, expected) in prior)
            {
                if (!after.TryGetValue(path, out var actual))
                    return new PropertyFailure("RollbackMissingPrior", $"Prior set '{path}' disappeared after poison rollback.");
                string? diff = DiffLibraryEntries(expected, actual);
                if (diff != null)
                    return new PropertyFailure("RollbackCorruptedPrior", $"Prior set '{path}' corrupted: {diff}");
            }
            return null;
        }
    }
}
