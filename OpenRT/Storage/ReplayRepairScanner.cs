using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Microsoft.Data.Sqlite;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Rating;
using OpenRT.Timing;

namespace OpenRT.Storage
{
    /// <summary>Loaded chart pair resolved for a replay's <c>chart_hash</c>, or nulls when unavailable.</summary>
    public readonly record struct ResolvedReplayChart(BeatmapSet? Set, BeatmapDifficulty? Difficulty);

    /// <summary>Summary counts produced by one pass of <see cref="ReplayRepairScanner"/>.</summary>
    public sealed record ReplayRepairReport(
        int ScannedFiles,
        int SkippedUnchanged,
        int IndexedPlays,
        int PrunedRows,
        int CorruptFiles);

    /// <summary>
    /// Scans <c>Replays/**/*.ortr</c> on a background thread (or synchronously via <see cref="ScanOnce"/>) to
    /// index new or changed replay files, prune rows whose files were removed or became corrupt, and rebuild the
    /// SQLite <c>plays</c> table from disk. Completely disabled when <c>!persist || !database.IsWritable</c>.
    /// </summary>
    public sealed class ReplayRepairScanner : IDisposable
    {
        private const int UpsertBatchSize = 64;
        private static readonly TimeSpan JoinTimeout = TimeSpan.FromSeconds(2);

        private readonly string dataRoot;
        private readonly PlayStore store;
        private readonly Func<string, ResolvedReplayChart>? chartResolver;
        private readonly bool persist;
        private readonly Action<string> report;
        private readonly CancellationTokenSource stop = new();
        private readonly object gate = new();

        private Thread? worker;
        private bool paused;
        private bool scanRequested;
        private bool scanning;
        private ReplayRepairReport? lastReport;

        private bool CanPersist => persist && store.Database.IsWritable;

        /// <summary>Whether background scanning is paused for active gameplay.</summary>
        public bool IsPaused
        {
            get
            {
                lock (gate) return paused;
            }
        }

        /// <summary>Whether a background scan is queued or actively running.</summary>
        public bool Busy
        {
            get
            {
                lock (gate) return scanRequested || scanning;
            }
        }

        /// <summary>Report from the most recent completed scan pass, if any.</summary>
        public ReplayRepairReport? LastReport
        {
            get
            {
                lock (gate) return lastReport;
            }
        }

        public ReplayRepairScanner(
            string dataRoot,
            PlayStore store,
            Func<string, ResolvedReplayChart>? chartResolver = null,
            bool persist = true,
            Action<string>? report = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
            ArgumentNullException.ThrowIfNull(store);
            this.dataRoot = Path.GetFullPath(dataRoot);
            this.store = store;
            this.chartResolver = chartResolver;
            this.persist = persist;
            this.report = report ?? Console.WriteLine;
        }

        /// <summary>Schedules a background repair scan pass. No-op when non-persistent or read-only.</summary>
        public void Start()
        {
            if (!CanPersist || stop.IsCancellationRequested)
                return;

            lock (gate)
            {
                if (stop.IsCancellationRequested)
                    return;

                scanRequested = true;
                EnsureWorkerLocked();
                Monitor.PulseAll(gate);
            }
        }

        /// <summary>Pauses background scanning between replay files while gameplay is active.</summary>
        public void PauseForPlay()
        {
            lock (gate) paused = true;
        }

        /// <summary>Resumes background scanning after gameplay ends.</summary>
        public void ResumeAfterPlay()
        {
            lock (gate)
            {
                if (!paused) return;
                paused = false;
                Monitor.PulseAll(gate);
            }
        }

        /// <summary>
        /// Blocks until no background scan is queued or running, or until <paramref name="timeout"/> elapses.
        /// Returns true when idle is reached (or the scanner is disabled/disposed).
        /// </summary>
        public bool WaitForIdle(TimeSpan? timeout = null)
        {
            long? deadline = timeout is TimeSpan t
                ? Environment.TickCount64 + Math.Max(0L, (long)Math.Ceiling(t.TotalMilliseconds))
                : null;

            lock (gate)
            {
                while ((scanRequested || scanning) && !stop.IsCancellationRequested)
                {
                    if (deadline is null)
                    {
                        Monitor.Wait(gate);
                        continue;
                    }

                    long remainingMs = deadline.Value - Environment.TickCount64;
                    if (remainingMs <= 0)
                        return false;
                    Monitor.Wait(gate, (int)Math.Min(remainingMs, int.MaxValue));
                }
                return true;
            }
        }

        /// <summary>Runs one synchronous repair pass immediately. No-op when non-persistent or read-only.</summary>
        public ReplayRepairReport ScanOnce(CancellationToken cancellationToken = default)
        {
            if (!CanPersist)
                return new ReplayRepairReport(0, 0, 0, 0, 0);

            var result = ScanCore(respectPause: false, cancellationToken);
            lock (gate) lastReport = result;
            return result;
        }

        public void Dispose()
        {
            stop.Cancel();
            Thread? running;
            lock (gate)
            {
                Monitor.PulseAll(gate);
                running = worker;
            }
            // Keep stop undisposed so a worker finishing a slow file can still check cancellation after JoinTimeout.
            running?.Join(JoinTimeout);
        }

        private void EnsureWorkerLocked()
        {
            if (worker != null && worker.IsAlive)
                return;

            worker = new Thread(Work)
            {
                IsBackground = true,
                Priority = ThreadPriority.BelowNormal,
                Name = "replay-repair-scanner"
            };
            worker.Start();
        }

        private void Work()
        {
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    lock (gate)
                    {
                        while ((paused || !scanRequested) && !stop.IsCancellationRequested)
                        {
                            if (!scanRequested)
                            {
                                if (ReferenceEquals(worker, Thread.CurrentThread))
                                    worker = null;
                                return;
                            }
                            Monitor.Wait(gate);
                        }
                        if (stop.IsCancellationRequested)
                        {
                            if (ReferenceEquals(worker, Thread.CurrentThread))
                                worker = null;
                            return;
                        }
                        scanRequested = false;
                        scanning = true;
                    }

                    ReplayRepairReport? completed = null;
                    try
                    {
                        completed = ScanCore(respectPause: true, stop.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        // Shutdown requested while scanning.
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        SafeReport($"[WARN] ERR_REPLAY_REPAIR_FAILED: {ex.GetType().Name}: {ex.Message}");
                    }
                    finally
                    {
                        lock (gate)
                        {
                            if (completed != null)
                                lastReport = completed;
                            scanning = false;
                            Monitor.PulseAll(gate);
                        }
                    }
                }
            }
            finally
            {
                lock (gate)
                {
                    if (ReferenceEquals(worker, Thread.CurrentThread))
                    {
                        scanning = false;
                        worker = null;
                    }
                    Monitor.PulseAll(gate);
                }
            }
        }

        private bool WaitIfPaused(CancellationToken cancellationToken)
        {
            lock (gate)
            {
                while (paused && !stop.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                    Monitor.Wait(gate);
                return !stop.IsCancellationRequested && !cancellationToken.IsCancellationRequested;
            }
        }

        private ReplayRepairReport ScanCore(bool respectPause, CancellationToken cancellationToken)
        {
            Dictionary<string, PlayFileStamp> existingStamps;
            try
            {
                existingStamps = store.LoadFileStamps();
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or ObjectDisposedException)
            {
                SafeReport($"[WARN] ERR_REPLAY_REPAIR_DB_READ_FAILED: {store.Database.DatabasePath}: {ex.Message}");
                return new ReplayRepairReport(0, 0, 0, 0, 0);
            }

            var (files, enumerationSucceeded) = EnumerateReplayFiles();
            var validOnDisk = new HashSet<string>(StringComparer.Ordinal);
            var pendingUpserts = new List<PlayRecord>(UpsertBatchSize);
            var chartCache = new Dictionary<string, ResolvedReplayChart>(StringComparer.Ordinal);
            var ratingCache = new Dictionary<(string ChartHash, int RatePermille), RatingResult>();

            int scannedFiles = 0;
            int skippedUnchanged = 0;
            int indexedPlays = 0;
            int corruptFiles = 0;
            bool completedWalk = true;

            for (int i = 0; i < files.Count; i++)
            {
                if (cancellationToken.IsCancellationRequested || (respectPause && !WaitIfPaused(cancellationToken)))
                {
                    completedWalk = false;
                    break;
                }

                string fullPath = files[i];
                FileInfo info;
                try
                {
                    info = new FileInfo(fullPath);
                    if (!info.Exists)
                        continue;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    continue;
                }

                scannedFiles++;
                string relativePath = ReplayPath.NormalizeRelativePath(dataRoot, fullPath);
                long fileLength = info.Length;
                long writeTicks = info.LastWriteTimeUtc.Ticks;

                if (existingStamps.TryGetValue(relativePath, out var stamp)
                    && stamp.FileLength == fileLength
                    && stamp.WriteTicks == writeTicks)
                {
                    validOnDisk.Add(relativePath);
                    skippedUnchanged++;
                    continue;
                }

                var record = TryReadAndEvaluate(fullPath, relativePath, fileLength, writeTicks, chartCache, ratingCache, out bool vanished);
                if (vanished)
                    continue;

                if (record == null)
                {
                    corruptFiles++;
                    continue;
                }

                validOnDisk.Add(relativePath);
                pendingUpserts.Add(record);
                indexedPlays++;

                if (pendingUpserts.Count >= UpsertBatchSize)
                    FlushUpserts(pendingUpserts, cancellationToken);
            }

            if (pendingUpserts.Count > 0 && !cancellationToken.IsCancellationRequested)
                FlushUpserts(pendingUpserts, cancellationToken);

            int prunedRows = 0;
            if (enumerationSucceeded && completedWalk && !cancellationToken.IsCancellationRequested)
                prunedRows = PruneStaleRows(existingStamps, validOnDisk, cancellationToken);

            return new ReplayRepairReport(scannedFiles, skippedUnchanged, indexedPlays, prunedRows, corruptFiles);
        }

        private PlayRecord? TryReadAndEvaluate(
            string fullPath,
            string relativePath,
            long fileLength,
            long writeTicks,
            Dictionary<string, ResolvedReplayChart> chartCache,
            Dictionary<(string ChartHash, int RatePermille), RatingResult> ratingCache,
            out bool vanished)
        {
            vanished = false;
            OrtrReadResult read;
            try
            {
                read = OrtrPackage.Read(fullPath);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                vanished = true;
                return null;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                SafeReport($"[WARN] ERR_REPLAY_REPAIR_CORRUPT: {relativePath}: {ex.Message}");
                return null;
            }

            string? chartHash = read.Replay.ChartHashHex;
            var resolved = ResolveChart(chartHash, chartCache);
            RatingResult? rating = ResolveRating(chartHash, read.Replay.RatePermille, resolved, ratingCache);

            try
            {
                return PlayEvaluator.Evaluate(
                    read.Replay,
                    relativePath,
                    read.ReplaySha256,
                    fileLength,
                    writeTicks,
                    resolved.Set,
                    resolved.Difficulty,
                    odOverride: null,
                    fallbackPlayedAtUtc: new DateTimeOffset(writeTicks, TimeSpan.Zero),
                    precomputedRhythmRating: rating);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                SafeReport($"[WARN] ERR_REPLAY_REPAIR_CORRUPT: {relativePath}: {ex.Message}");
                return null;
            }
        }

        private ResolvedReplayChart ResolveChart(string? chartHash, Dictionary<string, ResolvedReplayChart> chartCache)
        {
            if (string.IsNullOrEmpty(chartHash) || chartResolver == null)
                return default;
            if (chartCache.TryGetValue(chartHash, out var cached))
                return cached;

            ResolvedReplayChart resolved = default;
            try
            {
                resolved = chartResolver(chartHash);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                SafeReport($"[WARN] ERR_REPLAY_REPAIR_CHART_LOAD_FAILED: {chartHash}: {ex.Message}");
            }

            chartCache[chartHash] = resolved;
            return resolved;
        }

        private static RatingResult? ResolveRating(
            string? chartHash,
            ulong ratePermilleRaw,
            ResolvedReplayChart resolved,
            Dictionary<(string ChartHash, int RatePermille), RatingResult> ratingCache)
        {
            var set = resolved.Set ?? resolved.Difficulty?.ParentSet;
            var difficulty = resolved.Difficulty;
            if (string.IsNullOrEmpty(chartHash) || set == null || difficulty == null || !difficulty.IsLoaded)
                return null;
            if (ratePermilleRaw == 0 || ratePermilleRaw > int.MaxValue)
                return null;

            int ratePermille = (int)ratePermilleRaw;
            var key = (chartHash, ratePermille);
            if (!ratingCache.TryGetValue(key, out var result))
            {
                double rate = ratePermille / (double)InputTiming.RatePermilleScale;
                result = RhythmRating.Rate(set, difficulty, rate);
                ratingCache[key] = result;
            }
            return result;
        }

        private void FlushUpserts(List<PlayRecord> pendingUpserts, CancellationToken cancellationToken)
        {
            store.UpsertBatchAsync(pendingUpserts, cancellationToken).GetAwaiter().GetResult();
            pendingUpserts.Clear();
        }

        private int PruneStaleRows(
            Dictionary<string, PlayFileStamp> existingStamps,
            HashSet<string> validOnDisk,
            CancellationToken cancellationToken)
        {
            var toPrune = new List<string>();
            foreach (var path in existingStamps.Keys)
            {
                if (!validOnDisk.Contains(path))
                    toPrune.Add(path);
            }
            if (toPrune.Count == 0)
                return 0;

            store.DeleteByReplayPathsAsync(toPrune, cancellationToken).GetAwaiter().GetResult();
            return toPrune.Count;
        }

        private (List<string> Files, bool Succeeded) EnumerateReplayFiles()
        {
            string replaysDir = ChartLibrary.ReplaysDirectory(dataRoot);
            if (!Directory.Exists(replaysDir))
                return (new List<string>(), true);

            var result = new List<string>();
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                ReturnSpecialDirectories = false
            };

            bool succeeded = true;
            try
            {
                foreach (var path in Directory.EnumerateFiles(replaysDir, "*", options))
                {
                    // Exact extension check avoids Windows wildcard matching longer suffixes like .ortr2.
                    if (string.Equals(Path.GetExtension(path), OrtrPackage.Extension, StringComparison.OrdinalIgnoreCase))
                        result.Add(Path.GetFullPath(path));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                succeeded = false;
                SafeReport($"[WARN] ERR_REPLAY_REPAIR_ENUM_FAILED: {replaysDir}: {ex.Message}");
            }

            result.Sort(StringComparer.Ordinal);
            return (result, succeeded);
        }

        private void SafeReport(string message)
        {
            try
            {
                report(message);
            }
            catch
            {
                // A custom diagnostic sink failure must never terminate background repair scanning.
            }
        }
    }
}
