using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    /// Summary counts produced by one pass of <see cref="ReplayRepairScanner"/>. <paramref name="MissingReplays"/> counts
    /// the plays whose replay file was not found, <paramref name="ScoredAtR7"/> the plays that waited for an R7 result and
    /// got one, <paramref name="WaitingForR7"/> those that still wait.
    /// </summary>
    public sealed record ReplayRepairReport(
        int ScannedFiles,
        int SkippedUnchanged,
        int IndexedPlays,
        int MissingReplays,
        int CorruptFiles,
        int ScoredAtR7 = 0,
        int WaitingForR7 = 0);

    /// <summary>
    /// Scans <c>Replays/**/*.ortr</c> on a background thread (or synchronously via <see cref="ScanOnce"/>) to
    /// index new or changed replay files and rebuild the SQLite <c>plays</c> table from disk. A pass never deletes a play:
    /// one whose file is missing, damaged or cannot be read keeps its row, and so does one whose file was exchanged for
    /// another replay. A replay is one play however many files hold it: a further copy adds no row, a replay found under
    /// another path belongs to the row of the same content again, and rows that repeat a replay become one. It then judges
    /// at R7 every indexed play that has not been. A play whose file or
    /// chart is missing keeps its row as it is and is tried again on a later pass. One whose judging fails keeps its row
    /// too, and is tried again once the evaluator's version or its replay file changes; its chart is named by its content,
    /// so it cannot change. Completely disabled when <c>!persist || !database.IsWritable</c>.
    /// </summary>
    public sealed class ReplayRepairScanner : IDisposable
    {
        private const int UpsertBatchSize = 64;

        // A pass keeps only the charts it used last, so that a large library does not end up in memory.
        private const int ChartsKept = 4;
        private static readonly TimeSpan JoinTimeout = TimeSpan.FromSeconds(2);

        private readonly string dataRoot;
        private readonly PlayStore store;
        private readonly Func<string, string?, ResolvedReplayChart>? chartResolver;
        private readonly bool persist;
        private readonly Action<string> report;
        private readonly CancellationTokenSource stop = new();
        private readonly object gate = new();

        private Thread? worker;
        private bool paused;
        private bool scanRequested;
        private bool scanning;
        private ReplayRepairReport? lastReport;
        private bool toldOfMissing;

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

        /// <param name="chartResolver">
        /// The chart with an identity, which is the first argument. The second is the name of the chart that was played, for
        /// when several have that identity; it is null in a play that does not say it.
        /// </param>
        public ReplayRepairScanner(
            string dataRoot,
            PlayStore store,
            Func<string, string?, ResolvedReplayChart>? chartResolver,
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

        public ReplayRepairScanner(
            string dataRoot,
            PlayStore store,
            Func<string, ResolvedReplayChart>? chartResolver = null,
            bool persist = true,
            Action<string>? report = null)
            : this(dataRoot, store, chartResolver == null ? null : (hash, _) => chartResolver(hash), persist, report)
        {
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
            if (!cancellationToken.IsCancellationRequested)
                RemoveRepeatedRows(cancellationToken);

            // The write above can outlast the wait of Dispose, and the database may be closed after it.
            if (cancellationToken.IsCancellationRequested)
                return new ReplayRepairReport(0, 0, 0, 0, 0);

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
            var onDisk = new HashSet<string>(StringComparer.Ordinal);
            foreach (string file in files)
                onDisk.Add(ReplayPath.NormalizeRelativePath(dataRoot, file));

            // Files of known rows come first, so that what they hold is known before any other file is looked at.
            files = files.OrderBy(file => !existingStamps.ContainsKey(ReplayPath.NormalizeRelativePath(dataRoot, file))).ToList();

            // The replays of the rows whose file is there, and the rows whose file is not, by the replay they hold.
            var held = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var lost = new Dictionary<string, Queue<string>>(StringComparer.OrdinalIgnoreCase);
            int missingReplays = 0;
            foreach (var (path, stamp) in existingStamps)
            {
                if (onDisk.Contains(path))
                {
                    held.Add(stamp.ReplaySha256);
                    continue;
                }
                missingReplays++;
                AddLost(lost, stamp.ReplaySha256, path);
            }

            var pendingChanges = new List<PlayFileChange>(UpsertBatchSize);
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
                    skippedUnchanged++;
                    continue;
                }

                var read = TryRead(fullPath, relativePath, out bool vanished, out bool unreadable);
                if (vanished)
                    continue;

                if (unreadable)
                    corruptFiles++;
                if (read == null)
                    continue;

                // Where the row of this very replay is saved, if it has one.
                string replayHash = read.ReplaySha256;
                string? savedAs = null;
                if (existingStamps.TryGetValue(relativePath, out var known))
                {
                    if (known.ReplaySha256.Length == 0
                        || string.Equals(known.ReplaySha256, replayHash, StringComparison.OrdinalIgnoreCase))
                    {
                        savedAs = relativePath;
                    }
                    else
                    {
                        // The file was exchanged for another replay. The play it held keeps its row, under a name that no
                        // file has, until its replay turns up again.
                        string aside = SetAsidePath(relativePath, known.ReplaySha256);
                        pendingChanges.Add(new PlayFileChange(relativePath, aside, known.FileLength, known.WriteTicks));
                        held.Remove(known.ReplaySha256);
                        AddLost(lost, known.ReplaySha256, aside);
                        missingReplays++;
                    }
                }

                if (savedAs == null)
                {
                    if (lost.TryGetValue(replayHash, out var paths) && paths.TryDequeue(out savedAs))
                        missingReplays--;
                    // A further copy of a replay is not another play.
                    else if (held.Contains(replayHash))
                        continue;
                    held.Add(replayHash);
                }

                // A replay that reads but cannot be evaluated keeps the row it has, which still follows its file.
                // An unknown-rule replay that already has a row keeps all stored results untouched; only its file stamp
                // or path updates.
                bool knownRules = R7Evaluator.CanJudgeRules(read.Replay);
                PlayRecord? existingRow = null;
                PlayRecord? record = (savedAs != null && !knownRules)
                    ? null
                    : TryEvaluate(
                        read,
                        relativePath,
                        fileLength,
                        writeTicks,
                        charts,
                        existingRowLookup: savedAs != null ? () => existingRow ??= store.GetByReplayPath(savedAs) : null);
                if (record == null && (savedAs == null || (savedAs == relativePath && knownRules)))
                    continue;

                // Without its chart or known judging rules a replay says less than its row holds, such as the result at
                // R7 and the timing figures, so only the file of such a row changes.
                bool keepsRow = savedAs != null
                    && (record == null || !knownRules || !R7Evaluator.IsCurrentVersion(record.R7Version));
                if (savedAs != null && (keepsRow || savedAs != relativePath))
                    pendingChanges.Add(new PlayFileChange(savedAs, relativePath, fileLength, writeTicks));
                if (!keepsRow)
                    pendingUpserts.Add(record!);
                indexedPlays++;

                if (pendingChanges.Count >= UpsertBatchSize || pendingUpserts.Count >= UpsertBatchSize)
                    FlushFound(pendingChanges, pendingUpserts, cancellationToken);
            }

            if (!cancellationToken.IsCancellationRequested)
                FlushFound(pendingChanges, pendingUpserts, cancellationToken);

            // Only a walk that saw the whole folder can say what is not in it.
            if (!completedWalk || !enumerationSucceeded)
                missingReplays = 0;
            if (missingReplays > 0 && !toldOfMissing)
            {
                toldOfMissing = true;
                SafeReport($"[INFO] plays without a replay file, all kept: {missingReplays}");
            }

            int scored = 0;
            int waiting = 0;
            if (completedWalk && !cancellationToken.IsCancellationRequested)
                (scored, waiting) = ScoreAtR7(charts, respectPause, cancellationToken);

            return new ReplayRepairReport(scannedFiles, skippedUnchanged, indexedPlays, missingReplays, corruptFiles, scored, waiting);
        }

        // Judges every indexed play that has no R7 result, the plays of one chart together so that it is read once. A stop
        // loses at most the unsaved batch: the next pass starts with whatever is still without a result.
        private (int Scored, int Waiting) ScoreAtR7(PassCache charts, bool respectPause, CancellationToken cancellationToken)
        {
            List<PlayWithoutR7> pending;
            try
            {
                pending = store.LoadPlaysWithoutR7();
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
            foreach (PlayWithoutR7 play in pending)
            {
                if (cancellationToken.IsCancellationRequested || (respectPause && !WaitIfPaused(cancellationToken)))
                    break;

                PlayRecord? record = null;
                bool judgingFailed = false;
                bool skippedUnknownRules = false;
                try
                {
                    string fullPath = ReplayPath.ResolveFullPath(dataRoot, play.ReplayPath);
                    var info = new FileInfo(fullPath);
                    // The file is looked for first: a play without one must not have its chart read on every pass.
                    if (info.Exists)
                    {
                        var libraryChart = ResolveLibraryChart(play.ChartHash, play.ChartName, charts);
                        bool hasChart = libraryChart.Difficulty is { IsLoaded: true };
                        bool canUseWithoutSet = play.NeedsR7
                            || play.NeedsOfficialRating
                            || (play.NeedsRhythmRating && play.Mode != GameMode.Typing);
                        bool hasUsableChart = hasChart
                            && ((libraryChart.Set ?? libraryChart.Difficulty!.ParentSet) != null || canUseWithoutSet);
                        bool hasKeptNotes = !hasChart && canUseWithoutSet && store.ChartNotes.HasNotes(play.ChartHash);
                        if (hasUsableChart || hasKeptNotes)
                        {
                            var read = TryRead(fullPath, play.ReplayPath, out _, out _);
                            // A file exchanged since the walk holds another play; the next pass sorts the two out.
                            bool sameReplay = read != null && (play.ReplaySha256.Length == 0
                                || string.Equals(read.ReplaySha256, play.ReplaySha256, StringComparison.OrdinalIgnoreCase));
                            if (sameReplay)
                            {
                                if (!R7Evaluator.CanJudgeRules(read!.Replay))
                                {
                                    skippedUnknownRules = true;
                                }
                                else
                                {
                                    ResolvedReplayChart target = hasUsableChart
                                        ? libraryChart
                                        : ResolveKeptNotesChart(read.Replay, play.FirstTicks, play.OverallDifficulty);
                                    if (target.Difficulty is { IsLoaded: true })
                                    {
                                        bool hasSet = (target.Set ?? target.Difficulty.ParentSet) != null;
                                        if (hasSet || read.Replay.IsVsrgRuleset || play.NeedsR7 || play.NeedsOfficialRating)
                                        {
                                            record = TryEvaluateWithChart(read, play.ReplayPath, info.Length, info.LastWriteTimeUtc.Ticks, target, charts);
                                            // The chart is there and the file holds the play, so what stops the play is its judging.
                                            judgingFailed = record == null || !R7Evaluator.IsCurrentVersion(record.R7Version);
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
                {
                    SafeReport($"[WARN] ERR_REPLAY_REPAIR_R7_FAILED: {play.ReplayPath}: {ex.Message}");
                }

                if (skippedUnknownRules)
                    continue;

                if (record == null || !R7Evaluator.IsCurrentVersion(record.R7Version))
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
                store.MarkR7FailedAsync(failed, cancellationToken).GetAwaiter().GetResult();
            return (scored, waiting);
        }

        // Null with vanished set for a file that is gone, and with unreadable set for one that is no replay.
        private OrtrReadResult? TryRead(string fullPath, string relativePath, out bool vanished, out bool unreadable)
        {
            vanished = false;
            unreadable = false;
            try
            {
                return OrtrPackage.Read(fullPath);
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
        }

        // Null for a replay that cannot be evaluated.
        private PlayRecord? TryEvaluate(
            OrtrReadResult read,
            string relativePath,
            long fileLength,
            long writeTicks,
            PassCache charts,
            Func<PlayRecord?>? existingRowLookup = null)
        {
            try
            {
                string? chartHash = read.Replay.ChartHashHex;
                var resolved = ResolveLibraryChart(chartHash, read.Replay.ChartName, charts);
                if (resolved.Difficulty is not { IsLoaded: true } && store.ChartNotes.HasNotes(chartHash))
                {
                    PlayRecord? existing = existingRowLookup?.Invoke();
                    resolved = ResolveKeptNotesChart(read.Replay, existing?.FirstTicks, existing?.OverallDifficulty);
                }
                return TryEvaluateWithChart(read, relativePath, fileLength, writeTicks, resolved, charts);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                SafeReport($"[WARN] ERR_REPLAY_REPAIR_EVAL_FAILED: {relativePath}: {ex.Message}");
                return null;
            }
        }

        private PlayRecord? TryEvaluateWithChart(
            OrtrReadResult read,
            string relativePath,
            long fileLength,
            long writeTicks,
            ResolvedReplayChart resolved,
            PassCache charts)
        {
            try
            {
                string? chartHash = read.Replay.ChartHashHex;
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

        private ResolvedReplayChart ResolveKeptNotesChart(OrtrReplay replay, long? existingFirstTicks, double? existingOd)
        {
            string? chartHash = replay.ChartHashHex;
            long? firstTicks = replay.FirstTicks ?? existingFirstTicks;
            if (string.IsNullOrEmpty(chartHash) || firstTicks is not long ft)
                return default;

            double fallbackOd = existingOd is double od && double.IsFinite(od) && od >= 0.0 && od <= 20.0 ? od : 5.0;
            double effectiveOd = OrtrPackage.OdPlayed(replay, fallbackOd);
            BeatmapDifficulty? kept = store.ChartNotes.LoadDifficulty(
                chartHash,
                firstTicks: ft,
                overallDifficulty: effectiveOd,
                name: replay.ChartName);
            return kept != null ? new ResolvedReplayChart(null, kept) : default;
        }

        private ResolvedReplayChart ResolveLibraryChart(string? chartHash, string? chartName, PassCache charts)
        {
            if (string.IsNullOrEmpty(chartHash) || charts.Missing.Contains(chartHash))
                return default;
            int held = charts.Charts.FindIndex(c => c.Hash == chartHash && c.Name == chartName);
            if (held >= 0)
            {
                var entry = charts.Charts[held];
                charts.Charts.RemoveAt(held);
                charts.Charts.Add(entry);
                return entry.Chart;
            }

            ResolvedReplayChart resolved = default;
            if (chartResolver != null)
            {
                try
                {
                    resolved = chartResolver(chartHash, chartName);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    SafeReport($"[WARN] ERR_REPLAY_REPAIR_CHART_LOAD_FAILED: {chartHash}: {ex.Message}");
                }
            }

            if (resolved.Difficulty != null && resolved.Difficulty.IsLoaded)
            {
                store.ChartNotes.TrySave(resolved.Difficulty);
            }
            else
            {
                charts.Missing.Add(chartHash);
                return default;
            }

            if (charts.Charts.Count >= ChartsKept)
                charts.Charts.RemoveAt(0);
            charts.Charts.Add((chartHash, chartName, resolved));
            return resolved;
        }

        private static RatingResult? ResolveRating(
            string? chartHash,
            ulong ratePermilleRaw,
            ResolvedReplayChart resolved,
            Dictionary<(string RatingKey, int RatePermille), RatingResult> ratingCache)
        {
            var set = resolved.Set ?? resolved.Difficulty?.ParentSet;
            var difficulty = resolved.Difficulty;
            if (string.IsNullOrEmpty(chartHash) || set == null || difficulty == null || !difficulty.IsLoaded)
                return null;
            if (ratePermilleRaw == 0 || ratePermilleRaw > int.MaxValue)
                return null;

            int ratePermille = (int)ratePermilleRaw;
            var key = (RatingCache.KeyOf(difficulty), ratePermille);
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
            Dictionary<(string RatingKey, int RatePermille), VsrgDifficultyBreakdown?> ratingCache)
        {
            var difficulty = resolved.Difficulty;
            if (string.IsNullOrEmpty(chartHash) || difficulty == null || !difficulty.IsLoaded)
                return null;
            if (ratePermilleRaw == 0 || ratePermilleRaw > int.MaxValue)
                return null;

            var key = (RatingCache.KeyOf(difficulty), (int)ratePermilleRaw);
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

        private void RemoveRepeatedRows(CancellationToken cancellationToken)
        {
            int removed = store.RemoveRepeatedRowsAsync(cancellationToken).GetAwaiter().GetResult();
            if (removed == 0)
                return;
            SafeReport($"[INFO] rows that repeated a play, removed: {removed}");
            BatchSaved?.Invoke();
        }

        private static void AddLost(Dictionary<string, Queue<string>> lost, string replayHash, string path)
        {
            if (!lost.TryGetValue(replayHash, out var paths))
                lost[replayHash] = paths = new Queue<string>();
            paths.Enqueue(path);
        }

        // Like the path of the file and unlike every one the game writes, so that no file is taken for this play.
        private static string SetAsidePath(string relativePath, string replayHash) =>
            $"{relativePath[..^OrtrPackage.Extension.Length]}~{replayHash}{OrtrPackage.Extension}";

        // The rows move first, so that what is saved under a new path lands in the row that moved there.
        private void FlushFound(List<PlayFileChange> changes, List<PlayRecord> upserts, CancellationToken cancellationToken)
        {
            if (changes.Count == 0 && upserts.Count == 0)
                return;
            store.UpdateFilesAsync(changes, cancellationToken).GetAwaiter().GetResult();
            store.UpsertBatchAsync(upserts, cancellationToken).GetAwaiter().GetResult();
            changes.Clear();
            upserts.Clear();
            BatchSaved?.Invoke();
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
            public List<(string Hash, string? Name, ResolvedReplayChart Chart)> Charts { get; } = new(ChartsKept);
            public HashSet<string> Missing { get; } = new(StringComparer.Ordinal);
            public Dictionary<(string RatingKey, int RatePermille), RatingResult> TypingRatings { get; } = new();
            public Dictionary<(string RatingKey, int RatePermille), VsrgDifficultyBreakdown?> LaneRatings { get; } = new();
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
