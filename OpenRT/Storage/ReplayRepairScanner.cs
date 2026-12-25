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

    /// <summary>
    /// Summary counts produced by one pass of <see cref="ReplayRepairScanner"/>. <paramref name="ScoredAtP7"/> counts the
    /// plays that waited for an R7 result and got one, <paramref name="WaitingForP7"/> those that still wait.
    /// </summary>
    public sealed record ReplayRepairReport(
        int ScannedFiles,
        int SkippedUnchanged,
        int IndexedPlays,
        int PrunedRows,
        int CorruptFiles,
        int ScoredAtP7 = 0,
        int WaitingForP7 = 0);

    /// <summary>
    /// Scans <c>Replays/**/*.ortr</c> on a background thread (or synchronously via <see cref="ScanOnce"/>) to
    /// index new or changed replay files, prune rows whose files were removed or became corrupt, and rebuild the
    /// SQLite <c>plays</c> table from disk. It then judges at R7 every indexed play that has not been. A play whose chart
    /// is missing keeps its row as it is and is tried again on a later pass. One whose judging fails keeps its row too, and
    /// is tried again once the evaluator's version or its replay file changes; its chart is named by its content, so it
    /// cannot change. Completely disabled when <c>!persist || !database.IsWritable</c>.
    /// </summary>
    public sealed class ReplayRepairScanner : IDisposable
    {
        private const int UpsertBatchSize = 64;

        // A pass keeps only the charts it used last, so that a large library does not end up in memory.
        private const int ChartsKept = 4;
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

        /// <summary>Raised on the scanner's thread when a background pass has ended.</summary>
        public event Action<ReplayRepairReport>? PassCompleted;

        /// <summary>
        /// Raised on the thread of the pass each time it has saved a batch of plays. A pass stops while a chart is played, so
        /// it can end long after its first plays are saved.
        /// </summary>
        public event Action? BatchSaved;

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

        /// <summary>
        /// For work done on the scanner's thread, such as loading a chart: blocks while a chart is played. False once the
        /// scanner has been disposed.
        /// </summary>
        public bool WaitWhilePaused() => WaitIfPaused(CancellationToken.None);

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
                        // Before the pass counts as over, so that a caller waiting for it sees what was done with it.
                        if (!stop.IsCancellationRequested)
                            PassCompleted?.Invoke(completed);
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
            var charts = new PassCache();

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

                var record = TryReadAndEvaluate(fullPath, relativePath, fileLength, writeTicks, charts, out bool vanished, out bool unreadable);
                if (vanished)
                    continue;

                if (unreadable)
                {
                    corruptFiles++;
                    continue;
                }

                validOnDisk.Add(relativePath);
                // A replay that reads but cannot be evaluated keeps the row it has.
                if (record == null)
                    continue;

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

            int scored = 0;
            int waiting = 0;
            if (completedWalk && !cancellationToken.IsCancellationRequested)
                (scored, waiting) = ScoreAtP7(charts, respectPause, cancellationToken);

            return new ReplayRepairReport(scannedFiles, skippedUnchanged, indexedPlays, prunedRows, corruptFiles, scored, waiting);
        }

        // Judges every indexed play that has no R7 result, the plays of one chart together so that it is read once. A stop
        // loses at most the unsaved batch: the next pass starts with whatever is still without a result.
        private (int Scored, int Waiting) ScoreAtP7(PassCache charts, bool respectPause, CancellationToken cancellationToken)
        {
            List<PlayWithoutP7> pending;
            try
            {
                pending = store.LoadPlaysWithoutP7();
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or ObjectDisposedException)
            {
                SafeReport($"[WARN] ERR_REPLAY_REPAIR_DB_READ_FAILED: {store.Database.DatabasePath}: {ex.Message}");
                return (0, 0);
            }

            var batch = new List<PlayRecord>(UpsertBatchSize);
            var failed = new List<string>();
            int scored = 0;
            int waiting = 0;
            foreach (PlayWithoutP7 play in pending)
            {
                if (cancellationToken.IsCancellationRequested || (respectPause && !WaitIfPaused(cancellationToken)))
                    break;

                PlayRecord? record = null;
                bool judgingFailed = false;
                if (ResolveChart(play.ChartHash, charts).Difficulty is { IsLoaded: true })
                {
                    try
                    {
                        string fullPath = ReplayPath.ResolveFullPath(dataRoot, play.ReplayPath);
                        var info = new FileInfo(fullPath);
                        if (info.Exists)
                        {
                            record = TryReadAndEvaluate(
                                fullPath, play.ReplayPath, info.Length, info.LastWriteTimeUtc.Ticks, charts,
                                out bool vanished, out bool unreadable);
                            // The chart is there and the file reads, so what stops the play is its judging.
                            judgingFailed = !vanished && !unreadable && (record == null || record.P7Version < P7Evaluator.Version);
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
                    {
                        SafeReport($"[WARN] ERR_REPLAY_REPAIR_P7_FAILED: {play.ReplayPath}: {ex.Message}");
                    }
                }

                if (record == null || record.P7Version < P7Evaluator.Version)
                {
                    if (judgingFailed) failed.Add(play.ReplayPath);
                    waiting++;
                    continue;
                }

                batch.Add(record);
                scored++;
                if (batch.Count >= UpsertBatchSize)
                    FlushUpserts(batch, cancellationToken);
            }

            if (batch.Count > 0 && !cancellationToken.IsCancellationRequested)
                FlushUpserts(batch, cancellationToken);
            if (failed.Count > 0 && !cancellationToken.IsCancellationRequested)
                store.MarkP7FailedAsync(failed, cancellationToken).GetAwaiter().GetResult();
            return (scored, waiting);
        }

        // Null with unreadable set for a file that is no replay, and null without it for a replay that cannot be evaluated.
        private PlayRecord? TryReadAndEvaluate(
            string fullPath,
            string relativePath,
            long fileLength,
            long writeTicks,
            PassCache charts,
            out bool vanished,
            out bool unreadable)
        {
            vanished = false;
            unreadable = false;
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
                unreadable = true;
                SafeReport($"[WARN] ERR_REPLAY_REPAIR_CORRUPT: {relativePath}: {ex.Message}");
                return null;
            }

            try
            {
                string? chartHash = read.Replay.ChartHashHex;
                var resolved = ResolveChart(chartHash, charts);
                RatingResult? typingRating = read.Replay.IsVsrgRuleset
                    ? null
                    : ResolveRating(chartHash, read.Replay.RatePermille, resolved, charts.TypingRatings);
                VsrgDifficultyBreakdown? laneRating = read.Replay.IsVsrgRuleset
                    ? ResolveLaneRating(chartHash, read.Replay.RatePermille, resolved, charts.LaneRatings)
                    : null;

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
                    precomputedRhythmRating: typingRating,
                    precomputedLaneRating: laneRating);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                SafeReport($"[WARN] ERR_REPLAY_REPAIR_EVAL_FAILED: {relativePath}: {ex.Message}");
                return null;
            }
        }

        private ResolvedReplayChart ResolveChart(string? chartHash, PassCache charts)
        {
            if (string.IsNullOrEmpty(chartHash) || chartResolver == null || charts.Missing.Contains(chartHash))
                return default;
            int held = charts.Charts.FindIndex(c => string.Equals(c.Hash, chartHash, StringComparison.Ordinal));
            if (held >= 0)
            {
                var entry = charts.Charts[held];
                charts.Charts.RemoveAt(held);
                charts.Charts.Add(entry);
                return entry.Chart;
            }

            ResolvedReplayChart resolved = default;
            try
            {
                resolved = chartResolver(chartHash);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                SafeReport($"[WARN] ERR_REPLAY_REPAIR_CHART_LOAD_FAILED: {chartHash}: {ex.Message}");
            }

            if (resolved.Difficulty == null)
            {
                charts.Missing.Add(chartHash);
                return resolved;
            }

            if (charts.Charts.Count >= ChartsKept)
                charts.Charts.RemoveAt(0);
            charts.Charts.Add((chartHash, resolved));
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

        private VsrgDifficultyBreakdown? ResolveLaneRating(
            string? chartHash,
            ulong ratePermilleRaw,
            ResolvedReplayChart resolved,
            Dictionary<(string ChartHash, int RatePermille), VsrgDifficultyBreakdown?> ratingCache)
        {
            var difficulty = resolved.Difficulty;
            if (string.IsNullOrEmpty(chartHash) || difficulty == null || !difficulty.IsLoaded)
                return null;
            if (ratePermilleRaw == 0 || ratePermilleRaw > int.MaxValue)
                return null;

            var key = (chartHash, (int)ratePermilleRaw);
            if (ratingCache.TryGetValue(key, out var known))
                return known;

            VsrgDifficultyBreakdown? result = null;
            try
            {
                result = MultiKeyRatingCalculator.Instance.CalculateBreakdown(difficulty, key.Item2 / (double)InputTiming.RatePermilleScale);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                SafeReport($"[WARN] ERR_RATING_PERFORMANCE_FAILED: {difficulty.Name}: {ex.Message}");
            }
            ratingCache[key] = result;
            return result;
        }

        private void FlushUpserts(List<PlayRecord> pendingUpserts, CancellationToken cancellationToken)
        {
            store.UpsertBatchAsync(pendingUpserts, cancellationToken).GetAwaiter().GetResult();
            pendingUpserts.Clear();
            BatchSaved?.Invoke();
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

        // What one pass remembers: the charts used last, the hashes that have none, and the ratings worked out so far.
        private sealed class PassCache
        {
            public List<(string Hash, ResolvedReplayChart Chart)> Charts { get; } = new(ChartsKept);
            public HashSet<string> Missing { get; } = new(StringComparer.Ordinal);
            public Dictionary<(string ChartHash, int RatePermille), RatingResult> TypingRatings { get; } = new();
            public Dictionary<(string ChartHash, int RatePermille), VsrgDifficultyBreakdown?> LaneRatings { get; } = new();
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
