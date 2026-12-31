using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Data.Sqlite;
using OpenRT.Formats;
using OpenRT.Storage;

namespace OpenRT.Beatmaps
{
    /// <summary>
    /// Converts legacy <c>.rtm</c> archives to <c>.ortm</c> packages under <c>Cache/Maps/</c> on a single background
    /// thread and records the converted paths in SQLite. Pauses between archives during play and
    /// prunes orphaned <c>.ortm</c> files whose source <c>.rtm</c> archives have been removed.
    /// </summary>
    public sealed class OrtmConversionWorker : IDisposable
    {
        private const int MaxSlugLength = 48;
        private static readonly TimeSpan JoinTimeout = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(5);
        private static readonly StringComparer PathComparer =
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

        private sealed record WorkItem(
            string SourcePath,
            string OutputPath,
            long Length,
            long WriteTicks);

        private readonly string dataRoot;
        private readonly LibraryStore store;
        private readonly bool persist;
        private readonly Func<string, string, OrtmConvertResult> converter;
        private readonly CancellationTokenSource stop = new();
        private readonly object startLock = new();
        private readonly object gate = new();

        private readonly object outputLock = new();
        private readonly Queue<WorkItem> queue = new();
        private readonly Dictionary<string, int> pathGenerations = new(StringComparer.Ordinal);
        private readonly Dictionary<string, WorkItem> staleRetries = new(StringComparer.Ordinal);
        private HashSet<string>? activeWantedPaths;
        private string? inFlightPath;
        private string? inFlightOutputPath;
        private (long Length, long WriteTicks, int Generation) inFlightStamp;
        private Thread? worker;

        private bool paused;
        private int pending;
        private int converted;

        /// <summary>Archives waiting in the conversion queue.</summary>
        public int Pending => Volatile.Read(ref pending);

        /// <summary>Archives converted since this worker was created.</summary>
        public int Converted => Volatile.Read(ref converted);

        /// <summary>Whether any archive is queued or currently converting.</summary>
        public bool Busy
        {
            get
            {
                lock (gate) return queue.Count > 0 || inFlightPath != null;
            }
        }

        /// <summary>Whether background conversion is paused.</summary>
        public bool IsPaused
        {
            get
            {
                lock (gate) return paused;
            }
        }

        /// <summary>Reader descriptor stamped onto <c>converted_reader_key</c>; defaults to the current <c>rtm</c> reader.</summary>
        internal ChartReaderSpec ReaderSpec { get; init; } = ChartReading.ReaderFor(ChartReading.FormatRtm);

        private bool CanPersist => persist && store.Database.IsWritable;

        /// <param name="dataRoot">Player data folder containing <c>Cache/Maps/</c>.</param>
        /// <param name="store">SQLite library store used to read and record conversion state.</param>
        /// <param name="persist">False to disable background conversion and disk/SQLite writes.</param>
        /// <param name="converter">Archive converter; defaults to <see cref="OrtmConverter.ConvertRtmToOrtm"/>.</param>
        public OrtmConversionWorker(
            string dataRoot,
            LibraryStore store,
            bool persist = true,
            Func<string, string, OrtmConvertResult>? converter = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
            ArgumentNullException.ThrowIfNull(store);
            this.dataRoot = Path.GetFullPath(dataRoot);
            this.store = store;
            this.persist = persist;
            this.converter = converter ?? OrtmConverter.ConvertRtmToOrtm;
        }

        /// <summary>
        /// Deterministic cache path <c>Cache/Maps/&lt;sha256-12hex&gt;-&lt;slug&gt;.ortm</c> for <paramref name="rtmPath"/>,
        /// with <c>-sounds</c> before the extension for a map that brings hit sounds. The name is part of what makes a
        /// package current, so one written without the map's sounds is made again; it is pruned at a later start.
        /// </summary>
        public static string ConvertedPathFor(string dataRoot, string rtmPath, bool hasHitSounds = false)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
            ArgumentException.ThrowIfNullOrWhiteSpace(rtmPath);

            string fullPath = Path.GetFullPath(rtmPath);
            string hash12 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(fullPath)))[..12];
            string slug = BuildSlug(Path.GetFileNameWithoutExtension(fullPath));
            string sounds = hasHitSounds ? "-sounds" : "";
            return Path.Combine(ChartLibrary.ConvertedMapsDirectory(dataRoot), $"{hash12}-{slug}{sounds}{OrtmPackage.Extension}");
        }

        /// <summary>
        /// Queues every <c>.rtm</c> archive in <paramref name="sets"/> whose cached <c>.ortm</c> is missing or stale,
        /// replacing any previously queued list, and prunes orphaned <c>.ortm</c> files from <c>Cache/Maps/</c>.
        /// </summary>
        public void Start(IEnumerable<BeatmapSet> sets)
        {
            ArgumentNullException.ThrowIfNull(sets);
            if (!CanPersist || stop.IsCancellationRequested)
                return;

            lock (startLock)
            {
                if (stop.IsCancellationRequested)
                    return;

                var conversionStates = ReadConversionStates();
                long? currentReaderKey = ReadCurrentReaderKey();
                var wantedPaths = new HashSet<string>(StringComparer.Ordinal);
                var expectedOutputs = new HashSet<string>(PathComparer);
                var candidates = new Dictionary<string, WorkItem>(StringComparer.Ordinal);
                var todo = new List<WorkItem>();

                foreach (var set in sets)
                {
                    if (stop.IsCancellationRequested) return;
                    if (set?.ArchivePath == null || set.SourceKind != 0) continue;
                    if (!string.Equals(Path.GetExtension(set.ArchivePath), RtmParser.ArchiveExtension, StringComparison.OrdinalIgnoreCase))
                        continue;

                    string fullPath = Path.GetFullPath(set.ArchivePath);
                    var info = ChartLibrary.ResolveArchiveFile(fullPath);
                    if (info == null) continue;

                    long length = info.Length;
                    long writeTicks = info.LastWriteTimeUtc.Ticks;
                    string outputPath = Path.GetFullPath(ConvertedPathFor(dataRoot, fullPath, set.Meta.HasCustomHitsounds));
                    var item = new WorkItem(fullPath, outputPath, length, writeTicks);
                    if (!candidates.TryAdd(fullPath, item)) continue;
                    wantedPaths.Add(fullPath);
                    expectedOutputs.Add(outputPath);

                    bool hasState = conversionStates.TryGetValue(fullPath, out var state);
                    bool readerMatches = currentReaderKey.HasValue
                        && hasState
                        && state!.ConvertedReaderKey == currentReaderKey.Value
                        && state.ConvertedLength == length
                        && state.ConvertedWriteTicks == writeTicks;

                    bool knownFailure = readerMatches
                        && state!.ConvertedOrtmPath is { Length: 0 };

                    bool upToDate = knownFailure
                        || (readerMatches
                            && !string.IsNullOrEmpty(state!.ConvertedOrtmPath)
                            && PathComparer.Equals(Path.GetFullPath(state.ConvertedOrtmPath), outputPath)
                            && File.Exists(outputPath));

                    if (!upToDate)
                        todo.Add(item);
                }
                // The loop does not look again after its last song, and not at all without songs.
                if (stop.IsCancellationRequested) return;

                string? activeOutput;
                lock (gate)
                {
                    if (stop.IsCancellationRequested) return;
                    activeWantedPaths = wantedPaths;
                    activeOutput = inFlightPath != null && wantedPaths.Contains(inFlightPath)
                        ? inFlightOutputPath
                        : null;

                    if (inFlightPath != null)
                    {
                        if (!candidates.TryGetValue(inFlightPath, out var latest))
                        {
                            pathGenerations[inFlightPath] = pathGenerations.GetValueOrDefault(inFlightPath) + 1;
                            staleRetries.Remove(inFlightPath);
                        }
                        else
                        {
                            if (inFlightStamp.Length != latest.Length || inFlightStamp.WriteTicks != latest.WriteTicks)
                                pathGenerations[inFlightPath] = pathGenerations.GetValueOrDefault(inFlightPath) + 1;

                            if (pathGenerations.GetValueOrDefault(inFlightPath) != inFlightStamp.Generation)
                                staleRetries[inFlightPath] = latest;
                        }
                    }

                    queue.Clear();
                    foreach (var item in todo)
                    {
                        if (string.Equals(inFlightPath, item.SourcePath, StringComparison.Ordinal)
                            && inFlightStamp.Length == item.Length
                            && inFlightStamp.WriteTicks == item.WriteTicks
                            && pathGenerations.GetValueOrDefault(item.SourcePath) == inFlightStamp.Generation)
                        {
                            continue;
                        }
                        queue.Enqueue(item);
                    }
                    Volatile.Write(ref pending, queue.Count);
                    EnsureWorkerLocked();
                }

                PruneOrphans(expectedOutputs, conversionStates, activeOutput);
            }
        }

        /// <summary>Stops starting new conversions until <see cref="Resume"/>. Any archive in progress finishes first.</summary>
        public void Pause()
        {
            lock (gate) paused = true;
        }

        /// <summary>Continues background conversion after <see cref="Pause"/>.</summary>
        public void Resume()
        {
            lock (gate)
            {
                if (!paused) return;
                paused = false;
                Monitor.PulseAll(gate);
                EnsureWorkerLocked();
            }
        }

        /// <summary>
        /// Stops the worker and a <see cref="Start"/> on its way, and waits for both to leave the database alone. An archive or
        /// a read that takes too long is left behind.
        /// </summary>
        public void Dispose()
        {
            stop.Cancel();
            Thread? running;
            lock (gate)
            {
                Monitor.PulseAll(gate);
                running = worker;
            }
            // The cancellation source stays undisposed: a worker finishing a slow archive reads it after the join gives up.
            running?.Join(JoinTimeout);
            if (Monitor.TryEnter(startLock, StartTimeout))
                Monitor.Exit(startLock);
            else
                Console.WriteLine($"[WARN] ERR_ORTM_STOP_TIMEOUT: the songs to convert were still being looked through after {StartTimeout.TotalSeconds:F0} s");
        }

        private void EnsureWorkerLocked()
        {
            if (paused || stop.IsCancellationRequested || queue.Count == 0)
                return;
            if (worker != null && worker.IsAlive)
                return;

            worker = new Thread(Work)
            {
                IsBackground = true,
                Priority = ThreadPriority.BelowNormal,
                Name = "ortm conversion"
            };
            worker.Start();
        }

        private bool TryDequeueLocked(out WorkItem? item, out int generation)
        {
            if (queue.Count == 0)
            {
                item = null;
                generation = 0;
                return false;
            }

            item = queue.Dequeue();
            generation = pathGenerations.GetValueOrDefault(item.SourcePath);
            inFlightPath = item.SourcePath;
            inFlightOutputPath = item.OutputPath;
            inFlightStamp = (item.Length, item.WriteTicks, generation);
            Volatile.Write(ref pending, queue.Count);
            return true;
        }

        private void Work()
        {
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    WorkItem? item;
                    int generation;
                    lock (gate)
                    {
                        while (paused && !stop.IsCancellationRequested) Monitor.Wait(gate);
                        if (stop.IsCancellationRequested || !TryDequeueLocked(out item, out generation))
                        {
                            worker = null;
                            break;
                        }
                    }

                    bool retry = false;
                    try
                    {
                        retry = ConvertOne(item!, generation);
                    }
                    finally
                    {
                        lock (gate)
                        {
                            string path = item!.SourcePath;
                            inFlightPath = null;
                            inFlightOutputPath = null;
                            inFlightStamp = default;

                            if (staleRetries.Remove(path, out var latest))
                            {
                                queue.Enqueue(latest);
                                Volatile.Write(ref pending, queue.Count);
                            }
                            else if (retry && !stop.IsCancellationRequested && (activeWantedPaths == null || activeWantedPaths.Contains(path)))
                            {
                                var refreshed = TryRefreshItem(item);
                                if (refreshed != null)
                                {
                                    queue.Enqueue(refreshed);
                                    Volatile.Write(ref pending, queue.Count);
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Console.WriteLine($"[ERROR] ERR_ORTM_WORKER_FAILED: {ex.GetType().Name}: {ex.Message}");
                lock (gate)
                {
                    inFlightPath = null;
                    inFlightOutputPath = null;
                    inFlightStamp = default;
                    worker = null;
                }
            }
        }

        private bool ConvertOne(WorkItem item, int claimedGeneration)
        {
            var before = ChartLibrary.ResolveArchiveFile(item.SourcePath);
            if (before == null)
                return false;

            long length = before.Length;
            long writeTicks = before.LastWriteTimeUtc.Ticks;
            string tempPath = $"{item.OutputPath}.{Environment.ProcessId}.{Environment.CurrentManagedThreadId}.tmp";

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(item.OutputPath)!);
                var result = converter(item.SourcePath, tempPath);
                if (!result.Succeeded || result.Map == null || !File.Exists(tempPath))
                {
                    string reason = result.Errors.Count > 0 ? result.Errors[0]?.ToString() ?? "conversion failed" : "conversion failed";
                    Console.WriteLine($"[WARN] ERR_ORTM_CONVERSION_FAILED: {item.SourcePath}: {reason}");

                    bool isPermanentFailure = !result.Succeeded
                        && !result.IsTransientFailure
                        && result.Errors.Count > 0
                        && !HasTransientErrorCode(result.Errors);
                    if (isPermanentFailure && !stop.IsCancellationRequested)
                    {
                        var afterFailure = new FileInfo(item.SourcePath);
                        if (!afterFailure.Exists)
                        {
                            CleanupRemovedOutput(item.SourcePath, item.OutputPath);
                            return false;
                        }
                        if (afterFailure.Length != length || afterFailure.LastWriteTimeUtc.Ticks != writeTicks)
                            return true;

                        lock (outputLock)
                        {
                            if (stop.IsCancellationRequested || IsStaleOrRemoved(item.SourcePath, claimedGeneration))
                            {
                                if (IsRemovedFromLibrary(item.SourcePath))
                                {
                                    TryDeleteFile(item.OutputPath);
                                    TryClearConversion(item.SourcePath);
                                }
                                return false;
                            }

                            TryDeleteFile(item.OutputPath);
                        }

                        store.RecordConversionFailure(item.SourcePath, length, writeTicks, ReaderSpec);
                    }
                    return false;
                }

                var after = ChartLibrary.ResolveArchiveFile(item.SourcePath);
                if (after == null)
                {
                    CleanupRemovedOutput(item.SourcePath, item.OutputPath);
                    return false;
                }
                if (after.Length != length || after.LastWriteTimeUtc.Ticks != writeTicks)
                    return true;

                lock (outputLock)
                {
                    if (stop.IsCancellationRequested || IsStaleOrRemoved(item.SourcePath, claimedGeneration))
                    {
                        if (IsRemovedFromLibrary(item.SourcePath))
                        {
                            TryDeleteFile(item.OutputPath);
                            TryClearConversion(item.SourcePath);
                        }
                        return false;
                    }

                    FileReplacement.Move(tempPath, item.OutputPath, overwrite: true);
                }

                store.RecordConversion(item.SourcePath, item.OutputPath, length, writeTicks, ReaderSpec);
                Interlocked.Increment(ref converted);
                return false;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Console.WriteLine($"[WARN] ERR_ORTM_CONVERSION_FAILED: {item.SourcePath}: {ex.GetType().Name}: {ex.Message}");
                return false;
            }
            finally
            {
                TryDeleteFile(tempPath);
            }
        }

        private void CleanupRemovedOutput(string sourcePath, string outputPath)
        {
            lock (outputLock)
            {
                if (!IsRemovedFromLibrary(sourcePath) && ChartLibrary.ResolveArchiveFile(sourcePath) != null)
                    return;
                TryDeleteFile(outputPath);
                TryClearConversion(sourcePath);
            }
        }

        private bool IsRemovedFromLibrary(string sourcePath)
        {
            lock (gate)
                return activeWantedPaths != null && !activeWantedPaths.Contains(sourcePath);
        }

        private bool IsStaleOrRemoved(string sourcePath, int claimedGeneration)
        {
            lock (gate)
            {
                if (activeWantedPaths != null && !activeWantedPaths.Contains(sourcePath))
                    return true;
                return pathGenerations.GetValueOrDefault(sourcePath) != claimedGeneration;
            }
        }

        private static WorkItem? TryRefreshItem(WorkItem item)
        {
            var info = ChartLibrary.ResolveArchiveFile(item.SourcePath);
            return info != null ? item with { Length = info.Length, WriteTicks = info.LastWriteTimeUtc.Ticks } : null;
        }

        private static bool HasTransientErrorCode(IReadOnlyList<OrtmDiagnostic> errors)
        {
            for (int i = 0; i < errors.Count; i++)
            {
                if (string.Equals(errors[i]?.Code, "ERR_ORTM_IO_FAILED", StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private long? ReadCurrentReaderKey()
        {
            try
            {
                return store.TryGetReaderKey(ReaderSpec);
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or ObjectDisposedException)
            {
                Console.WriteLine($"[WARN] ERR_ORTM_STATE_READ_FAILED: {store.Database.DatabasePath}: {ex.Message}");
                return null;
            }
        }

        private Dictionary<string, ConversionState> ReadConversionStates()
        {
            try
            {
                return store.GetConversionStates();
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or ObjectDisposedException)
            {
                Console.WriteLine($"[WARN] ERR_ORTM_STATE_READ_FAILED: {store.Database.DatabasePath}: {ex.Message}");
                return new Dictionary<string, ConversionState>(StringComparer.Ordinal);
            }
        }

        private void PruneOrphans(
            HashSet<string> expectedOutputs,
            Dictionary<string, ConversionState> conversionStates,
            string? activeOutput)
        {
            string mapsDir = ChartLibrary.ConvertedMapsDirectory(dataRoot);
            if (!Directory.Exists(mapsDir))
                return;

            var keptFromLiveDbRows = new HashSet<string>(PathComparer);
            foreach (var state in conversionStates.Values)
            {
                // Each forgotten copy is a write of its own, and with a drive away there can be thousands.
                if (stop.IsCancellationRequested) return;
                if (string.IsNullOrEmpty(state.ConvertedOrtmPath)) continue;
                if (ChartLibrary.ResolveArchiveFile(state.SourcePath) != null)
                    keptFromLiveDbRows.Add(Path.GetFullPath(state.ConvertedOrtmPath));
                else if (state.SourceKind == 0 && !stop.IsCancellationRequested)
                    TryClearConversion(state.SourcePath);
            }

            lock (outputLock)
            {
                try
                {
                    foreach (var file in Directory.EnumerateFiles(mapsDir, "*" + OrtmPackage.Extension))
                    {
                        if (stop.IsCancellationRequested) return;
                        string full = Path.GetFullPath(file);
                        if (expectedOutputs.Contains(full) || keptFromLiveDbRows.Contains(full))
                            continue;
                        if (activeOutput != null && PathComparer.Equals(full, activeOutput))
                            continue;
                        TryDeleteFile(full);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Console.WriteLine($"[WARN] ERR_ORTM_PRUNE_FAILED: {mapsDir}: {ex.Message}");
                }
            }
        }

        private void TryClearConversion(string sourcePath)
        {
            try
            {
                store.ClearConversion(sourcePath);
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or ObjectDisposedException or InvalidOperationException)
            {
                Console.WriteLine($"[WARN] ERR_ORTM_STATE_CLEAR_FAILED: {sourcePath}: {ex.Message}");
            }
        }

        private static string BuildSlug(string? rawName)
        {
            if (string.IsNullOrWhiteSpace(rawName))
                return "map";

            var sb = new StringBuilder(Math.Min(rawName.Length, MaxSlugLength));
            bool lastDash = false;
            foreach (char ch in rawName)
            {
                if (sb.Length >= MaxSlugLength) break;
                if (ch is >= 'a' and <= 'z' or >= '0' and <= '9')
                {
                    sb.Append(ch);
                    lastDash = false;
                }
                else if (ch is >= 'A' and <= 'Z')
                {
                    sb.Append((char)(ch - 'A' + 'a'));
                    lastDash = false;
                }
                else if (!lastDash && sb.Length > 0)
                {
                    sb.Append('-');
                    lastDash = true;
                }
            }

            while (sb.Length > 0 && sb[^1] == '-')
                sb.Length--;

            return sb.Length == 0 ? "map" : sb.ToString();
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A locked file is retried on the next library scan.
            }
        }
    }
}
