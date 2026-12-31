using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Library.OsuLazer;
using OpenRT.Storage;

namespace OpenRT.Library
{
    /// <summary>Result of probing a configured library root folder before building the initial cached list.</summary>
    internal enum RootProbeResult
    {
        Present,
        Missing,
        TimedOut
    }

    /// <summary>Result of a just-in-time single-song verification before preview or gameplay.</summary>
    internal enum SongVerificationStatus
    {
        Current,
        Changed,
        MissingOrUnreadable
    }

    internal readonly record struct SongVerification(SongVerificationStatus Status, BeatmapSet? Updated = null);

    /// <summary>
    /// Every song the game knows, and where each one comes from. It lists the sources, reads only the songs that are new
    /// or changed, remembers them in the database and marks those it no longer finds; what the player did with a song is
    /// never removed. What it has read is written in batches, each in one transaction, so a game that is stopped at any
    /// moment keeps a whole library and reads only the rest next time.
    /// </summary>
    public sealed class SongLibrary : IDisposable
    {
        /// <summary>How many read songs are written in one transaction.</summary>
        internal const int BatchSize = 100;

        /// <summary>Default per-root timeout when probing root folders before showing the cached database list.</summary>
        internal static readonly TimeSpan DefaultRootProbeTimeout = TimeSpan.FromMilliseconds(250);

        private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(5);

        private sealed record UnverifiedEntry(
            SongSource Source,
            ChartIndexEntry Entry,
            IReadOnlyDictionary<string, long> ReaderKeys,
            int ScanId);

        private readonly string dataRoot;
        private readonly LibraryStore store;
        private readonly object loadLock = new();
        private readonly ManualResetEventSlim running = new(initialState: true);
        private readonly CancellationTokenSource stop = new();
        private readonly object hookLock = new();
        // The set made of each song by the last scan, handed out again while the song is as it was, so that a library read
        // again keeps the objects the game has in hand. A set or chart therefore remembers no load that failed: it would stay
        // failed until the game is restarted. Only the thread of a scan writes here: a reader left behind by a stopped scan
        // must not replace what a later one handed out.
        private readonly ConcurrentDictionary<string, Kept> kept = new(StringComparer.Ordinal);
        // Whether each folder the player named was away when a scan last looked for it.
        private readonly ConcurrentDictionary<string, bool> foldersAway = new(StringComparer.Ordinal);
        // Songs emitted from the cached DB snapshot that Pass 1/Pass 2 have not yet verified on disk.
        private readonly ConcurrentDictionary<string, UnverifiedEntry> unverified = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, (int ScanId, Taken Result)> jitResults = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, object> jitPathLocks = new(StringComparer.Ordinal);
        private readonly object jitStateLock = new();
        private readonly ManualResetEventSlim jitIdle = new(initialState: true);
        private int activeJitCount;
        private int scanGeneration;
        private volatile bool foldersUnread;
        // The places of the last scan that came to its end, for one that asks osu!lazer alone; null where osu!lazer was.
        private IReadOnlyList<SearchedPlace?>? places;
        private bool placesWhole;
        private volatile CancellationTokenSource turn = new();

        /// <summary>A place of songs, and how many folders inside it a scan left out.</summary>
        private readonly record struct SearchedPlace(SongSource Source, int NotSearched);

        /// <summary>
        /// A song as a scan took it: what it was like, the set made of it, when it was written, its reader format, and the number
        /// of its source in that scan.
        /// </summary>
        internal readonly record struct Kept(
            long Length,
            long WriteTicks,
            long Stamp,
            bool IsFolder,
            long? ReaderKey,
            BeatmapSet Set,
            DateTime Written,
            string? Format = null,
            int Source = -1);

        internal readonly record struct CachedEntry(string Path, int SourceIndex, BeatmapSet Set, DateTime Written);

        public SongLibrary(string dataRoot, LibraryStore store)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
            ArgumentNullException.ThrowIfNull(store);
            this.dataRoot = dataRoot;
            this.store = store;
        }

        /// <summary>
        /// Resolves the active <see cref="ChartReaderSpec"/> for a canonical format name; defaults to
        /// <see cref="ChartReading.ReaderFor"/>.
        /// </summary>
        internal Func<string, ChartReaderSpec>? ReaderSpecs { get; init; }

        private ChartReaderSpec SpecFor(string format) => (ReaderSpecs ?? ChartReading.ReaderFor)(format);

        /// <summary>
        /// How many songs are read at once. Four read song folders of hundreds of files several times as fast as one, and a
        /// slow drive about four times as fast; eight gain little more on a disk. No more than half the cores are taken, so
        /// that the game's own threads keep theirs.
        /// </summary>
        internal int Readers { get; init; } = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);

        /// <summary>The places songs come from; null takes those of the data folder.</summary>
        internal Func<IReadOnlyList<SongSource>>? Sources { get; init; }

        /// <summary>The osu!lazer library, whose songs come after those of every other place; null for none.</summary>
        internal LazerLibrary? OsuLazer { get; init; }

        /// <summary>Lists the folders directly in a folder of an added song folder; null reads the disk.</summary>
        internal Func<DirectoryInfo, IEnumerable<DirectoryInfo>>? ListSubfolders { get; init; }

        /// <summary>Whether <see cref="Dispose"/> has been called; what a scan returns from then on is cut short.</summary>
        internal bool Stopped => stop.IsCancellationRequested;

        /// <summary>Whether a scan is held by <see cref="Pause"/>.</summary>
        internal bool Paused => !running.IsSet;

        /// <summary>
        /// Whether the last <see cref="Load"/> saw every song there is, but for <see cref="HiddenSongs"/>. False when another song
        /// that may still be there is not in its list: the scan was stopped, a folder was missing or could not be read,
        /// library.json could not be read, another program held a file, or a song listed once could not be read. Such a list
        /// says nothing about which songs have gone or were renamed.
        /// </summary>
        internal bool LastScanWhole { get; private set; }

        /// <summary>
        /// The keys of the songs of osu!lazer that the last <see cref="Load"/> knew without reading osu!'s database: they are
        /// switched off or away, or the database cannot be read. Those that are not in its list have not gone.
        /// </summary>
        internal IReadOnlySet<string> HiddenSongs { get; private set; } = new HashSet<string>();

        /// <summary>Whether the last <see cref="Load"/> could not read library.json, or a part of its lists of folders.</summary>
        internal bool FoldersUnread => foldersUnread;

        /// <summary>
        /// Whether a scan, when it last looked for <paramref name="folder"/>, one of the folders the player named, did not find
        /// it, or found it empty where songs had been. It asks no disk, so a drawing thread may call it.
        /// </summary>
        internal bool IsAway(string folder) => foldersAway.GetValueOrDefault(folder);

        /// <summary>Called with the path of a song before its charts are read, for one song at a time.</summary>
        internal Action<string>? Reading { get; init; }

        /// <summary>Called with the path of a song after each attempt to read it.</summary>
        internal Action<string>? ReadDone { get; init; }

        private bool HasHooks => Reading != null || ReadDone != null;

        /// <summary>Whether batch saves during a scan can overlap with reading on the database write queue.</summary>
        internal bool CanSaveInBackground => store.WriteQueue != null && !HasHooks;

        /// <summary>Per-root timeout for the startup root presence check; defaults to 250 ms.</summary>
        internal TimeSpan RootProbeTimeout { get; init; } = DefaultRootProbeTimeout;

        /// <summary>Optional root presence probe override for tests; null probes the disk through each source.</summary>
        internal Func<string, bool>? RootProbe { get; init; }

        /// <summary>Called once Pass 1 (enumeration + fast mtime/archive check) finishes and its deltas have been emitted.</summary>
        internal Action? Pass1Completed { get; init; }

        /// <summary>Called just before Pass 2 (deep per-file stamp check) begins.</summary>
        internal Action? Pass2Starting { get; init; }

        /// <summary>Holds the scan before its next folder or song until <see cref="Resume"/>: reading songs would stutter a play.</summary>
        public void Pause()
        {
            running.Reset();
            turn.Cancel();
        }

        /// <summary>Continues a scan after <see cref="Pause"/>.</summary>
        public void Resume()
        {
            if (turn.IsCancellationRequested) turn = new CancellationTokenSource();
            running.Set();
        }

        /// <summary>
        /// Canceled by <see cref="Pause"/>, for a reading of osu!'s database, which cannot be held on its way: it ends then and
        /// begins again after <see cref="Resume"/>.
        /// </summary>
        internal CancellationToken Turn => turn.Token;

        /// <summary>
        /// Every set in the library, sorted by title; a set found twice (same set key) keeps its newest copy. The folders
        /// are searched and the songs read side by side, on threads of their own. <paramref name="progress"/> is told
        /// several times a second how far the scan is, and <paramref name="portion"/> gets the sets that are new or
        /// replaced since its last call, at most about once a second. Both are called on the calling thread. After
        /// <paramref name="cancel"/> or <see cref="Dispose"/> it returns what it has, and marks nothing as missing.
        /// </summary>
        /// <param name="onlyOsuLazer">
        /// Whether to ask only the osu!lazer library, and to take every other song as the scan before did, without a look at the
        /// disk. After a scan that did not come to its end, and as the first one, it asks every place all the same.
        /// </param>
        public List<BeatmapSet> Load(
            Action<LibraryProgress>? progress = null,
            Action<IReadOnlyList<BeatmapSet>>? portion = null,
            CancellationToken cancel = default,
            bool onlyOsuLazer = false)
        {
            Action<LibraryDelta>? delta = portion == null ? null : d =>
            {
                if (d.Added.Count == 0 && d.Changed.Count == 0) return;
                var list = new List<BeatmapSet>(d.Added.Count + d.Changed.Count);
                list.AddRange(d.Added);
                list.AddRange(d.Changed);
                portion(list);
            };
            return Load(progress, cached: null, delta, cancel, onlyOsuLazer);
        }

        /// <summary>
        /// Loads the library using cached-startup + two-pass background verification:
        /// 1) Reads remembered sets from SQLite, probes only configured roots (each bounded by <see cref="RootProbeTimeout"/>),
        ///    and invokes <paramref name="cached"/> immediately with sets from present/timed-out roots without touching song folders.
        /// 2) Pass 1 enumerates roots and checks directory write times and archive stats, invoking <paramref name="delta"/> with
        ///    additions, changes, and removals while keeping unchanged <see cref="BeatmapSet"/> references intact.
        /// 3) Pass 2 verifies per-file stamps inside song folders for in-place edits and invokes <paramref name="delta"/> only for changes.
        /// </summary>
        internal List<BeatmapSet> Load(
            Action<LibraryProgress>? progress,
            Action<IReadOnlyList<BeatmapSet>>? cached,
            Action<LibraryDelta>? delta,
            CancellationToken cancel = default,
            bool onlyOsuLazer = false)
        {
            lock (loadLock)
            {
                // Dispose waits only for a scan that has this lock, and the database may be closed after it.
                if (stop.IsCancellationRequested || cancel.IsCancellationRequested)
                {
                    LastScanWhole = false;
                    return new List<BeatmapSet>();
                }
                int scanId = Interlocked.Increment(ref scanGeneration);
                unverified.Clear();
                jitResults.Clear();
                lock (jitStateLock)
                {
                    if (activeJitCount == 0) jitPathLocks.Clear();
                }
                ReadBeforeAFault = Array.Empty<LibraryScan.ReadCopy>();
                var known = store.LoadEntries();
                var currentReaderKeys = LoadCurrentReaderKeys();
                // The songs of a folder whose entry in library.json cannot be read are missing from the list.
                bool settingsRead = true;
                void Unread() => settingsRead = false;
                using var either = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, cancel);
                var before = onlyOsuLazer ? places : null;
                places = null;
                List<SongSource> sources = before != null ? AsBefore(before) : [.. Sources?.Invoke() ?? DataSources(Unread)];
                bool foldersRead = before != null ? !foldersUnread : settingsRead;
                long? osuReaderKey = currentReaderKeys.TryGetValue(ChartReading.FormatOsu, out long rk) ? rk : null;
                var osu = OsuLazer?.Source(known, osuReaderKey, Unread, () => CancellationTokenSource.CreateLinkedTokenSource(turn.Token, either.Token));
                if (osu != null) sources.Add(osu);
                foldersUnread = !foldersRead || !settingsRead;

                IReadOnlyList<CachedEntry> cachedEntries = Array.Empty<CachedEntry>();
                if (cached != null && known.Count > 0 && WaitForTurn(either.Token))
                {
                    var probeResults = ProbeRoots(sources, known, either.Token);
                    if (!either.Token.IsCancellationRequested)
                    {
                        var (cachedSets, entries) = BuildCachedSnapshot(sources, known, currentReaderKeys, probeResults, scanId);
                        cachedEntries = entries;
                        if (cachedSets.Count > 0) cached(cachedSets);
                    }
                }

                // Only osu!'s database says that a song of osu! has gone, and a scan of osu!lazer alone says it of no other song.
                bool CanBeGone(ChartIndexEntry song) => song.SourceKind == LazerSongFiles.SourceKind ? osu?.WasRead == true : before == null;
                var scan = new LibraryScan(this, sources, known, currentReaderKeys, progress, delta, either.Token, scanId, cachedEntries, CanBeGone);
                var sets = scan.Run();
                bool osuRead = osu?.WasRead == true;
                HiddenSongs = osuRead ? new HashSet<string>() : known.Values
                    .Where(song => song.SourceKind == LazerSongFiles.SourceKind && song.State != StoredSongState.Missing && song.SetKey.Length > 0)
                    .Select(song => song.SetKey).ToHashSet(StringComparer.Ordinal);
                placesWhole = (before == null || placesWhole) && foldersRead && scan.IsWhole(LazerSongFiles.SourceKind, others: true);
                LastScanWhole = placesWhole && settingsRead && (!osuRead || scan.IsWhole(LazerSongFiles.SourceKind, others: false));
                if (!either.IsCancellationRequested)
                    places = sources.Select((source, i) => source is LazerSource ? (SearchedPlace?)null : new SearchedPlace(source, scan.NotSearched(i))).ToList();
                return sets;
            }
        }

        // The places of the scan before with the songs it took from each. Their order stays, which decides between two copies.
        private List<SongSource> AsBefore(IReadOnlyList<SearchedPlace?> before)
        {
            var songs = before.Select(_ => new Dictionary<string, FoundSong>(StringComparer.Ordinal)).ToList();
            foreach (var (path, song) in kept)
            {
                if (song.Source >= 0) songs[song.Source][path] = new FoundSong(song.Length, song.WriteTicks, song.Stamp, song.Written, song.IsFolder, song.Format);
            }
            return before.Select((place, i) => place is var (source, notSearched) ? new KeptSource(source, songs[i], notSearched) : null)
                .OfType<SongSource>().ToList();
        }

        internal Dictionary<int, RootProbeResult> ProbeRoots(
            IReadOnlyList<SongSource> sources,
            IReadOnlyDictionary<string, ChartIndexEntry> known,
            CancellationToken cancel)
        {
            var results = new Dictionary<int, RootProbeResult>();
            var toProbe = new HashSet<int>();
            foreach (var (path, entry) in known)
            {
                if (entry.State != StoredSongState.Here || entry.Difficulties.Count == 0) continue;
                int index = OwningSourceIndex(sources, path, entry.IsFolder, sourceKind: entry.SourceKind);
                if (index >= 0) toProbe.Add(index);
            }
            if (toProbe.Count == 0) return results;

            var tasks = new List<(int Index, Task<bool> Task)>(toProbe.Count);
            foreach (int index in toProbe)
            {
                var source = sources[index];
                tasks.Add((index, Task.Run(() => ProbeSingleRoot(source, known))));
            }

            try
            {
                var all = Task.WhenAll(tasks.Select(t => t.Task));
                if (!all.IsCompleted && RootProbeTimeout > TimeSpan.Zero)
                {
                    using var delayStop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                    var delay = Task.Delay(RootProbeTimeout, delayStop.Token);
                    Task.WhenAny(all, delay).GetAwaiter().GetResult();
                    delayStop.Cancel();
                }
            }
            catch (OperationCanceledException)
            {
                // Stopped while probing roots.
            }

            foreach (var (index, task) in tasks)
            {
                if (task.IsCompletedSuccessfully)
                {
                    results[index] = task.Result ? RootProbeResult.Present : RootProbeResult.Missing;
                }
                else if (task.IsFaulted)
                {
                    _ = task.Exception;
                    results[index] = RootProbeResult.Present;
                }
                else
                {
                    _ = task.ContinueWith(
                        static t => _ = t.Exception,
                        CancellationToken.None,
                        TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default);
                    results[index] = RootProbeResult.TimedOut;
                }
            }
            return results;
        }

        private bool ProbeSingleRoot(SongSource source, IReadOnlyDictionary<string, ChartIndexEntry> known)
        {
            try
            {
                return RootProbe != null ? RootProbe(source.Root) : source.ProbeRoot(known);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // Treat an unreadable-but-present root as present so the scan reports it and keeps entries intact.
                return true;
            }
        }

        private (List<BeatmapSet> Sets, List<CachedEntry> Entries) BuildCachedSnapshot(
            IReadOnlyList<SongSource> sources,
            IReadOnlyDictionary<string, ChartIndexEntry> known,
            IReadOnlyDictionary<string, long> currentReaderKeys,
            IReadOnlyDictionary<int, RootProbeResult> probeResults,
            int scanId)
        {
            var entries = new List<CachedEntry>();
            var winners = new Dictionary<string, (BeatmapSet Set, DateTime Written, int SourceIndex, string Path)>(StringComparer.Ordinal);

            foreach (var (path, entry) in known)
            {
                if (entry.State != StoredSongState.Here || entry.Difficulties.Count == 0) continue;
                int sourceIndex = OwningSourceIndex(sources, path, entry.IsFolder, sourceKind: entry.SourceKind);
                if (sourceIndex < 0) continue;
                if (probeResults.TryGetValue(sourceIndex, out var status) && status == RootProbeResult.Missing) continue;

                var written = new DateTime(Math.Clamp(entry.WriteTicks, DateTime.MinValue.Ticks, DateTime.MaxValue.Ticks), DateTimeKind.Utc);
                string? format = FormatOfReaderKey(entry.ReaderKey, currentReaderKeys);
                var keep = KeptOf(path, entry.IsFolder, entry.Length, entry.WriteTicks, entry.Stamp, entry.ReaderKey, written, format, () => entry.ToSet(path));
                Keep(path, keep);
                // LazerSource populates its per-song lookup only once List() reads osu!'s database; verifying before that would falsely mark cached songs missing.
                if (sources[sourceIndex] is not LazerSource and not KeptSource)
                    unverified[path] = new UnverifiedEntry(sources[sourceIndex], entry, currentReaderKeys, scanId);

                entries.Add(new CachedEntry(path, sourceIndex, keep.Set, written));

                var candidate = (keep.Set, written, sourceIndex, path);
                if (!winners.TryGetValue(keep.Set.SetKey, out var existing) || BeatsCached(candidate, existing))
                    winners[keep.Set.SetKey] = candidate;
            }

            var sets = winners.Values.Select(w => w.Set).ToList();
            sets.Sort(ByTitle);
            return (sets, entries);
        }

        internal static string? FormatOfReaderKey(long? readerKey, IReadOnlyDictionary<string, long> currentReaderKeys)
        {
            if (readerKey is not long key) return null;
            foreach (var (format, currentKey) in currentReaderKeys)
            {
                if (currentKey == key) return format;
            }
            return null;
        }

        private static bool BeatsCached(
            (BeatmapSet Set, DateTime Written, int SourceIndex, string Path) one,
            (BeatmapSet Set, DateTime Written, int SourceIndex, string Path) other)
        {
            if (one.Written != other.Written) return one.Written > other.Written;
            if (one.SourceIndex != other.SourceIndex) return one.SourceIndex < other.SourceIndex;
            return string.CompareOrdinal(one.Path, other.Path) < 0;
        }

        internal static StringComparison PathComparison =>
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        internal static int OwningSourceIndex(
            IReadOnlyList<SongSource> sources,
            string path,
            bool isFolder,
            StringComparison? pathComparison = null,
            int sourceKind = 0)
        {
            var comparison = pathComparison ?? PathComparison;
            string? directory = Path.GetDirectoryName(path);
            for (int i = 0; i < sources.Count; i++)
            {
                var source = sources[i];
                if (source.SourceKind is { } kind)
                {
                    if (kind != sourceKind) continue;
                    if (IsUnder(path, source.Root, comparison)) return i;
                    continue;
                }
                if (sourceKind == LazerSongFiles.SourceKind) continue;

                if (source is ArchiveSource)
                {
                    if (!isFolder && directory != null && string.Equals(directory, source.Root, comparison))
                        return i;
                }
                else if (source.IsAddedFolder)
                {
                    if (string.Equals(path, source.Root, comparison) || IsUnder(path, source.Root, comparison))
                        return i;
                }
                else
                {
                    if (isFolder && (string.Equals(path, source.Root, comparison) || IsUnder(path, source.Root, comparison)))
                        return i;
                }
            }
            return -1;
        }

        private Dictionary<string, long> LoadCurrentReaderKeys()
        {
            var registered = store.LoadReaderKeys();
            var active = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var spec in ChartReading.AllReaders)
            {
                var current = SpecFor(spec.Format);
                if (registered.TryGetValue(current, out long key))
                    active[spec.Format] = key;
            }
            return active;
        }

        /// <summary>The order of the library: by title, then artist; the set key settles what is equal in both.</summary>
        internal static int ByTitle(BeatmapSet one, BeatmapSet other)
        {
            int order = StringComparer.OrdinalIgnoreCase.Compare(one.Meta.SongName, other.Meta.SongName);
            if (order == 0) order = StringComparer.OrdinalIgnoreCase.Compare(one.Meta.ArtistName, other.Meta.ArtistName);
            return order != 0 ? order : string.CompareOrdinal(one.SetKey, other.SetKey);
        }

        /// <summary>Stops a running scan and waits for it to write what it has read.</summary>
        public void Dispose()
        {
            lock (jitStateLock) stop.Cancel();
            // The event and the cancellation source stay undisposed: a scan that outlives the wait still reads them.
            if (Monitor.TryEnter(loadLock, StopTimeout))
                Monitor.Exit(loadLock);
            else
                Console.WriteLine($"[WARN] ERR_LIBRARY_STOP_TIMEOUT: the library was still being read after {StopTimeout.TotalSeconds:F0} s");

            if (!jitIdle.Wait(StopTimeout))
                Console.WriteLine($"[WARN] ERR_LIBRARY_STOP_TIMEOUT: a chart check was still running after {StopTimeout.TotalSeconds:F0} s");
        }

        // Extracted sets first, then the archives of each chart folder, then the added folders: of two copies written at
        // the same time the first stays.
        private List<SongSource> DataSources(Action unread)
        {
            var sources = new List<SongSource> { new ExtractedSource(Path.GetFullPath(ChartLibrary.SongsDirectory(dataRoot))) };
            // The first chart folder is the game's own, which may not exist yet, unless the player made it a link to
            // another place; every other one the player named.
            sources.AddRange(ChartLibrary.ChartFolders(dataRoot, unread).Select((folder, index) =>
                new ArchiveSource(folder) { MustBeThere = index > 0 || new DirectoryInfo(folder).LinkTarget != null }));
            sources.AddRange(ChartLibrary.ExternalFolders(dataRoot, unread).Select(folder =>
                new ExternalSource(folder, ListSubfolders) { MustBeThere = true }));
            return sources;
        }

        // Whether a folder the player named is there with its songs, which the game cannot bring back itself.
        internal bool LookForFolder(string folder, IReadOnlyDictionary<string, ChartIndexEntry> known)
        {
            return Directory.Exists(folder) && !HasLostEverything(folder, known);
        }

        internal void SetAway(string folder, bool away) => foldersAway[folder] = away;

        // On Linux the folder a drive is mounted on stays, empty, while the drive is away.
        internal static bool HasLostEverything(string folder, IReadOnlyDictionary<string, ChartIndexEntry> known)
        {
            try
            {
                return !Directory.EnumerateFileSystemEntries(folder).Any()
                    && known.Keys.Any(path => string.Equals(path, folder, PathComparison) || IsUnder(path, folder, PathComparison));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // Listing its songs meets the same failure and reports it.
                return false;
            }
        }

        // False once the scan is to stop; waits while it is paused.
        internal bool WaitForTurn(CancellationToken halt)
        {
            try
            {
                running.Wait(halt);
                return !halt.IsCancellationRequested;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }

        // One song: from the database while its files and format reader are what they were, else read and put among the
        // changes. "There" is false when the song is gone since it was listed. Safe to call from several threads.
        internal Taken Take(
            SongSource source,
            string path,
            IReadOnlyDictionary<string, ChartIndexEntry> known,
            IReadOnlyDictionary<string, long> currentReaderKeys)
        {
            try
            {
                if (source.Look(path) is not { } now) return default;

                if (known.TryGetValue(path, out var entry) && IsCurrent(entry, now, currentReaderKeys))
                {
                    StoredSongState? state = entry.State == StoredSongState.Missing ? StoredSongState.Here : null;
                    long writeTicks = now.IsFolder
                        ? (now.WriteTicks != 0 ? now.WriteTicks : now.Written.Ticks)
                        : now.WriteTicks;
                    long? updatedWriteTicks = now.IsFolder && writeTicks != 0 && entry.WriteTicks != writeTicks
                        ? writeTicks
                        : null;
                    Kept? listed = entry.State == StoredSongState.Unreadable ? null
                        : KeptOf(path, now.IsFolder, now.Length, writeTicks, now.Stamp, entry.ReaderKey, now.Written, now.Format, () => entry.ToSet(path));
                    return new Taken(listed?.Set, now.Written, There: true, NewState: state, Keep: listed, UpdatedWriteTicks: updatedWriteTicks);
                }

                if (Reading != null) lock (hookLock) Reading(path);
                bool free = CanOpen(source, path);
                var set = ReadSong(source, path, out bool outOfMemory);
                // A file can be let go between the read and the check, so only a second failure is the song's own. A song
                // that ran out of memory would take as much again, so it is not read twice.
                if (!outOfMemory && (set == null || set.Difficulties.Count == 0)) set = ReadSong(source, path, out outOfMemory);
                // Another program can have taken the memory, so nothing is remembered, as for a file another one holds.
                if (outOfMemory) return new Taken(null, now.Written, There: true, Held: true);
                bool readable = set != null && set.Difficulties.Count > 0;
                bool unchanged = entry != null && !now.IsFolder && entry.State != StoredSongState.Unreadable
                    && entry.Length == now.Length && entry.WriteTicks == now.WriteTicks;
                // An unchanged archive that cannot be made out this time stays as it is remembered, and the next scan tries
                // again.
                if (unchanged && !readable)
                {
                    StoredSongState? state = entry!.State == StoredSongState.Missing ? StoredSongState.Here : null;
                    Kept keptEntry = KeptOf(path, now.IsFolder, now.Length, now.WriteTicks, now.Stamp, entry.ReaderKey, now.Written, now.Format, () => entry.ToSet(path));
                    return new Taken(keptEntry.Set.Difficulties.Count > 0 ? keptEntry.Set : null, now.Written, There: true, NewState: state, Keep: keptEntry);
                }
                if (unchanged) KeepIdentities(set!, entry!);
                // A file another program holds, or one the player may not open, is no property of the song: nothing is
                // remembered about this read, and the next scan tries again. The check runs on both sides of the read.
                ChartIndexEntry? upsert = null;
                long writeTicksRecorded = now.IsFolder
                    ? (now.WriteTicks != 0 ? now.WriteTicks : now.Written.Ticks)
                    : now.WriteTicks;
                long? resolvedReaderKey = now.Format != null && currentReaderKeys.TryGetValue(now.Format, out long ek) ? ek : null;
                bool recorded = free && CanOpen(source, path);
                if (recorded)
                {
                    // The key stays, so that a song listed once is not taken for one that has gone.
                    upsert = !readable ? new ChartIndexEntry { State = StoredSongState.Unreadable, SetKey = entry?.SetKey ?? "" }
                        : now.IsFolder ? ChartIndexEntry.FromFolder(set!)
                        : ChartIndexEntry.From(set!, now.Length, now.WriteTicks);
                    upsert.IsFolder = now.IsFolder;
                    // One that could not be read says nothing of its source itself.
                    if (source.SourceKind is { } kind) upsert.SourceKind = kind;
                    upsert.Length = now.Length;
                    // For folders this records the folder's own directory write time for Pass 1 checks (or Written when synthetic).
                    upsert.WriteTicks = writeTicksRecorded;
                    upsert.Stamp = now.Stamp;
                    if (now.Format != null)
                    {
                        ChartReaderSpec spec = SpecFor(now.Format);
                        upsert.ReaderSpec = spec;
                        if (resolvedReaderKey is long existingKey)
                            upsert.ReaderKey = existingKey;
                    }
                }
                // Also when nothing is remembered: the song is listed, so a scan that takes this place as it was has to know it.
                Kept? keep = readable ? new Kept(now.Length, writeTicksRecorded, now.Stamp, now.IsFolder, upsert?.ReaderKey ?? resolvedReaderKey, set!, now.Written, now.Format) : null;
                return new Taken(readable ? set : null, now.Written, There: true, Upsert: upsert, Held: !readable && !recorded, Keep: keep);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException
                || ex is OverflowException || ex is FormatException || ex is OutOfMemoryException)
            {
                Console.WriteLine($"[WARN] ERR_LIBRARY_SONG_SKIPPED: {path}: {ex.Message}");
                return new Taken(null, default, There: true, Held: true);
            }
        }

        internal Kept KeptOf(
            string path,
            bool isFolder,
            long length,
            long writeTicks,
            long stamp,
            long? readerKey,
            DateTime written,
            string? format,
            Func<BeatmapSet> make) =>
            kept.TryGetValue(path, out var old) && KeptMatches(old, isFolder, length, writeTicks, stamp, readerKey)
                ? old with { Written = written, Format = format ?? old.Format }
                : new Kept(length, writeTicks, stamp, isFolder, readerKey, make(), written, format);

        private static bool KeptMatches(Kept old, bool isFolder, long length, long writeTicks, long stamp, long? readerKey)
        {
            if (old.IsFolder != isFolder || old.ReaderKey != readerKey) return false;
            return isFolder
                ? old.Stamp == stamp
                : old.Length == length && old.WriteTicks == writeTicks;
        }

        internal void Keep(string path, Kept song) => kept[path] = song;

        // A song that is there and not in the result is in none of the places a scan of osu!lazer alone takes as they were.
        internal void KeepOutOfPlace(string path)
        {
            if (kept.TryGetValue(path, out var song)) kept[path] = song with { Source = -1 };
        }

        /// <summary>
        /// Resolves an already-verified song without disk I/O. Returns false when <paramref name="set"/> has no path or is
        /// still waiting in <see cref="unverified"/>.
        /// </summary>
        internal bool TryResolveVerified(BeatmapSet? set, out SongVerification result)
        {
            result = new SongVerification(SongVerificationStatus.Current);
            string? path = set?.Place;
            if (string.IsNullOrEmpty(path) || unverified.ContainsKey(path)) return false;

            if (jitResults.TryGetValue(path, out var prior) && prior.ScanId == Volatile.Read(ref scanGeneration))
            {
                if (!prior.Result.There || prior.Result.Set == null)
                    result = new SongVerification(SongVerificationStatus.MissingOrUnreadable);
                else if (!ReferenceEquals(prior.Result.Set, set))
                    result = new SongVerification(SongVerificationStatus.Changed, prior.Result.Set);
                return true;
            }
            if (kept.TryGetValue(path, out var already) && !ReferenceEquals(already.Set, set))
            {
                result = new SongVerification(SongVerificationStatus.Changed, already.Set);
                return true;
            }
            return true;
        }

        /// <summary>
        /// True when <paramref name="set"/> came from the cached startup snapshot and is still unverified or has already
        /// been superseded by a newer verified set or found missing.
        /// </summary>
        internal bool NeedsVerification(BeatmapSet? set)
        {
            string? path = set?.Place;
            if (string.IsNullOrEmpty(path)) return false;
            if (unverified.ContainsKey(path)) return true;
            return TryResolveVerified(set, out var resolved) && resolved.Status != SongVerificationStatus.Current;
        }

        /// <summary>
        /// Just-in-time single-song verification before selecting or starting a cached song whose folder or archive has not yet
        /// been verified by Pass 1 / Pass 2. Safe to call off the update thread.
        /// </summary>
        internal SongVerification VerifyNow(BeatmapSet set)
        {
            string? path = set?.Place;
            if (string.IsNullOrEmpty(path))
                return new SongVerification(SongVerificationStatus.Current);

            if (!unverified.ContainsKey(path))
            {
                return TryResolveVerified(set, out var alreadyResolved)
                    ? alreadyResolved
                    : new SongVerification(SongVerificationStatus.Current);
            }

            lock (jitStateLock)
            {
                if (stop.IsCancellationRequested)
                    return new SongVerification(SongVerificationStatus.Current);
                activeJitCount++;
                jitIdle.Reset();
            }

            try
            {
                object pathLock = jitPathLocks.GetOrAdd(path, _ => new object());
                lock (pathLock)
                {
                    if (stop.IsCancellationRequested)
                        return new SongVerification(SongVerificationStatus.Current);

                    if (!unverified.TryGetValue(path, out var item))
                    {
                        return TryResolveVerified(set, out var alreadyResolved)
                            ? alreadyResolved
                            : new SongVerification(SongVerificationStatus.Current);
                    }

                    var singleKnown = new Dictionary<string, ChartIndexEntry>(1, StringComparer.Ordinal) { [path] = item.Entry };
                    var taken = Take(item.Source, path, singleKnown, item.ReaderKeys);

                    if (taken.Upsert != null || taken.NewState != null || taken.UpdatedWriteTicks != null)
                    {
                        var changes = new Changes();
                        if (taken.Upsert is { } upsert) changes.Upserts[path] = upsert;
                        if (taken.NewState is { } newState) changes.States[path] = newState;
                        if (taken.UpdatedWriteTicks is { } writeTicks) changes.WriteTicks[path] = writeTicks;
                        Save(changes);
                        if (taken.Keep is { } keptBefore && taken.Upsert?.ReaderKey is long resolvedKey && keptBefore.ReaderKey != resolvedKey)
                            taken = taken with { Keep = keptBefore with { ReaderKey = resolvedKey } };
                    }

                    if (item.ScanId == Volatile.Read(ref scanGeneration))
                    {
                        jitResults[path] = (item.ScanId, taken);
                        if (taken.Keep is { } keep) Keep(path, keep);
                    }
                    unverified.TryRemove(KeyValuePair.Create(path, item));

                    if (!taken.There || taken.Set == null)
                        return new SongVerification(SongVerificationStatus.MissingOrUnreadable);
                    return ReferenceEquals(taken.Set, set)
                        ? new SongVerification(SongVerificationStatus.Current)
                        : new SongVerification(SongVerificationStatus.Changed, taken.Set);
                }
            }
            finally
            {
                lock (jitStateLock)
                {
                    if (--activeJitCount == 0) jitIdle.Set();
                }
            }
        }

        internal Taken TakeOrReuseJit(
            SongSource source,
            string path,
            IReadOnlyDictionary<string, ChartIndexEntry> known,
            IReadOnlyDictionary<string, long> currentReaderKeys,
            int scanId,
            out bool alreadySaved)
        {
            if (scanId == 0)
            {
                alreadySaved = false;
                return Take(source, path, known, currentReaderKeys);
            }

            object pathLock = jitPathLocks.GetOrAdd(path, _ => new object());
            lock (pathLock)
            {
                if (TryGetJitResult(path, scanId, out var jitTaken))
                {
                    alreadySaved = true;
                    return jitTaken;
                }
                alreadySaved = false;
                var taken = Take(source, path, known, currentReaderKeys);
                if (scanId == Volatile.Read(ref scanGeneration))
                {
                    if (!taken.There || taken.Set == null) jitResults[path] = (scanId, taken);
                    if (taken.Keep is { } keep) Keep(path, keep);
                }
                if (unverified.TryGetValue(path, out var item) && item.ScanId == scanId)
                    unverified.TryRemove(KeyValuePair.Create(path, item));
                return taken;
            }
        }

        internal bool TryGetJitResultLocked(string path, int scanId, out Taken taken)
        {
            if (scanId != 0 && jitPathLocks.TryGetValue(path, out var pathLock))
            {
                lock (pathLock) return TryGetJitResult(path, scanId, out taken);
            }
            return TryGetJitResult(path, scanId, out taken);
        }

        internal bool TryAcceptFastHit(
            string path,
            int scanId,
            int sourceIndex,
            ChartIndexEntry entry,
            IReadOnlyDictionary<string, long> currentReaderKeys,
            out Taken jitTaken,
            out Kept keep)
        {
            if (scanId != 0 && TryGetJitResultLocked(path, scanId, out jitTaken))
            {
                keep = default;
                return true;
            }

            var written = new DateTime(Math.Clamp(entry.WriteTicks, DateTime.MinValue.Ticks, DateTime.MaxValue.Ticks), DateTimeKind.Utc);
            string? format = FormatOfReaderKey(entry.ReaderKey, currentReaderKeys);
            if (kept.TryGetValue(path, out var existing)
                && KeptMatches(existing, entry.IsFolder, entry.Length, entry.WriteTicks, entry.Stamp, entry.ReaderKey))
            {
                jitTaken = default;
                keep = existing with { Written = written, Format = format ?? existing.Format, Source = sourceIndex };
                Keep(path, keep);
                return false;
            }

            if (scanId != 0 && TryGetJitResultLocked(path, scanId, out jitTaken))
            {
                keep = default;
                return true;
            }

            jitTaken = default;
            keep = new Kept(entry.Length, entry.WriteTicks, entry.Stamp, entry.IsFolder, entry.ReaderKey, entry.ToSet(path), written, format, sourceIndex);
            Keep(path, keep);
            return false;
        }

        internal void MarkVerified(string path, int scanId)
        {
            if (scanId == 0)
            {
                unverified.TryRemove(path, out _);
                return;
            }
            if (unverified.TryGetValue(path, out var item) && item.ScanId == scanId)
                unverified.TryRemove(KeyValuePair.Create(path, item));
        }

        internal bool TryGetJitResult(string path, int scanId, out Taken taken)
        {
            if (jitResults.TryGetValue(path, out var entry) && entry.ScanId == scanId)
            {
                taken = entry.Result;
                return true;
            }
            taken = default;
            return false;
        }

        internal void ClearUnverified(int scanId)
        {
            foreach (var (path, entry) in unverified)
            {
                if (entry.ScanId == scanId) unverified.TryRemove(KeyValuePair.Create(path, entry));
            }
            foreach (var (path, entry) in jitResults)
            {
                if (entry.ScanId == scanId) jitResults.TryRemove(KeyValuePair.Create(path, entry));
            }
            lock (jitStateLock)
            {
                if (activeJitCount == 0 && scanId == Volatile.Read(ref scanGeneration)) jitPathLocks.Clear();
            }
        }

        /// <summary>
        /// The songs for when the library could not be read: those that the scan read before it failed, which the database
        /// may not have yet, and those that the database has from the scans before. Of two copies of a song it is the newer
        /// one. A song the game has in hand is the same object. Empty after <see cref="Dispose"/>, which waits for it as for a
        /// scan, because the database may be closed then.
        /// </summary>
        internal List<BeatmapSet> Remembered()
        {
            lock (loadLock) return stop.IsCancellationRequested ? new List<BeatmapSet>() : ReadRemembered();
        }

        private List<BeatmapSet> ReadRemembered()
        {
            var read = ReadBeforeAFault;
            var readNow = read.Select(song => song.Path).ToHashSet(StringComparer.Ordinal);
            // The database keeps the songs of osu! as they were while they are hidden.
            string? osu = OsuLazer?.ShownFolder();
            bool IsShown(string path, ChartIndexEntry song) =>
                song.SourceKind != LazerSongFiles.SourceKind || (osu != null && IsUnder(path, osu));
            var before = store.LoadEntries()
                .Where(song => song.Value.State == StoredSongState.Here && song.Value.Difficulties.Count > 0 && !readNow.Contains(song.Key)
                    && IsShown(song.Key, song.Value))
                .OrderBy(song => song.Key, StringComparer.Ordinal)
                .Select(song => (song.Value.SetKey, song.Value.WriteTicks,
                    Set: (Func<BeatmapSet>)(() => kept.TryGetValue(song.Key, out var old) ? old.Set : song.Value.ToSet(song.Key))));
            return read.Select(song => (song.Set.SetKey, WriteTicks: song.Written.Ticks, Set: (Func<BeatmapSet>)(() => song.Set)))
                .Concat(before)
                .OrderByDescending(song => song.WriteTicks)
                .DistinctBy(song => song.SetKey, StringComparer.Ordinal)
                .Select(song => song.Set())
                .ToList();
        }

        /// <summary>What the last scan had read when it failed; empty when it did not. The scan sets it.</summary>
        internal IReadOnlyList<LibraryScan.ReadCopy> ReadBeforeAFault { get; set; } = Array.Empty<LibraryScan.ReadCopy>();

        internal void Forget(HashSet<string> found)
        {
            foreach (string path in kept.Keys)
            {
                if (!found.Contains(path)) kept.TryRemove(path, out _);
            }
        }

        private BeatmapSet? ReadSong(SongSource source, string path, out bool outOfMemory)
        {
            outOfMemory = false;
            try
            {
                var set = source.Read(path);
                if (ReadDone != null) lock (hookLock) ReadDone(path);
                return set;
            }
            catch (OutOfMemoryException ex)
            {
                // What the read had taken is free again once it has unwound, so the songs after this one can be read.
                Console.WriteLine($"[WARN] ERR_LIBRARY_SONG_TOO_LARGE: {path}: {ex.Message}");
                outOfMemory = true;
                return null;
            }
            // Not an "or" pattern: a filter beside a lock must not use one (docs/testing.md).
            catch (Exception ex) when (!(ex is IOException || ex is UnauthorizedAccessException
                || ex is InvalidDataException || ex is OverflowException || ex is FormatException))
            {
                // A file its reader did not expect costs its own song, never the songs after it.
                Console.WriteLine($"[WARN] ERR_LIBRARY_SONG_UNREADABLE: {path}: {ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        private static bool IsCurrent(
            ChartIndexEntry entry,
            FoundSong now,
            IReadOnlyDictionary<string, long> currentReaderKeys)
        {
            if (entry.IsFolder != now.IsFolder) return false;
            if (!entry.IsFolder && (entry.Length != now.Length || entry.WriteTicks != now.WriteTicks)) return false;
            if (entry.Stamp != now.Stamp) return false;
            if (now.Format == null) return false;
            return entry.ReaderKey is long storedKey
                && currentReaderKeys.TryGetValue(now.Format, out long currentKey)
                && storedKey == currentKey;
        }

        // An unchanged archive read again keeps the identities already known of its charts, which its summaries alone may
        // not name.
        private static void KeepIdentities(BeatmapSet set, ChartIndexEntry known)
        {
            foreach (var difficulty in set.Difficulties)
            {
                if (difficulty.ChartHash.Length > 0 || difficulty.HasNoIdentity) continue;
                var before = known.Difficulties.FirstOrDefault(d => d.EntryName == (difficulty.EntryName ?? "") && d.Name == difficulty.Name);
                if (before != null) difficulty.ChartHash = before.ChartHash;
            }
        }

        private static bool CanOpen(SongSource source, string path)
        {
            try
            {
                foreach (string file in source.ChartFiles(path))
                {
                    using var stream = SongFiles.OpenShared(file);
                    stream.ReadByte();
                }
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Console.WriteLine($"[WARN] ERR_LIBRARY_SONG_BUSY: {path}: {ex.Message}");
                return false;
            }
        }

        // A remembered song that was not found keeps its row, so that it comes back with everything it had. A row of
        // unreadable files holds nothing to keep, unless the song was listed once and the row holds its key.
        internal void MarkMissing(
            IEnumerable<KeyValuePair<string, ChartIndexEntry>> known,
            HashSet<string> found,
            List<string> unlisted,
            Changes changes)
        {
            foreach (var (path, entry) in known)
            {
                if (found.Contains(path) || unlisted.Any(root => string.Equals(path, root, PathComparison) || IsUnder(path, root, PathComparison))) continue;
                if (entry.State == StoredSongState.Unreadable && entry.SetKey.Length == 0) changes.Removed.Add(path);
                else if (entry.State == StoredSongState.Here) changes.States[path] = StoredSongState.Missing;
            }
        }

        // The root of a drive ends in a separator already.
        internal static bool IsUnder(string path, string root, StringComparison comparison = StringComparison.Ordinal) => path.StartsWith(
            Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar, comparison);

        // A database that takes no write, on a full disk for one, leaves the songs in memory for this run.
        internal void Save(Changes changes)
        {
            try
            {
                // Not while a hook runs, so that a test sees the database between two writes.
                if (HasHooks)
                    lock (hookLock) store.ApplyChanges(changes.Upserts, changes.Removed, changes.States, changes.WriteTicks);
                else
                    store.ApplyChanges(changes.Upserts, changes.Removed, changes.States, changes.WriteTicks);
                ApplyResolvedReaderKeys(changes);
            }
            catch (Exception ex) when (IsHandledSaveFailure(ex))
            {
                HandleSaveFailure(ex);
            }
            changes.Clear();
        }

        // Queues a detached batch onto the database write queue so reading and progress reporting never wait on disk I/O.
        // Callers finish every returned task through FinishSave before the scan ends.
        internal Task StartSave(Changes batch)
        {
            try
            {
                return store.EnqueueApplyChanges(batch.Upserts, batch.Removed, batch.States, batch.WriteTicks);
            }
            catch (Exception ex) when (IsHandledSaveFailure(ex))
            {
                HandleSaveFailure(ex);
                batch.Clear();
                return Task.CompletedTask;
            }
        }

        internal void FinishSave(Task writeTask, Changes batch)
        {
            try
            {
                writeTask.GetAwaiter().GetResult();
                ApplyResolvedReaderKeys(batch);
            }
            catch (Exception ex) when (IsHandledSaveFailure(ex))
            {
                HandleSaveFailure(ex);
            }
            finally
            {
                batch.Clear();
            }
        }

        private void ApplyResolvedReaderKeys(Changes changes)
        {
            foreach (var (path, entry) in changes.Upserts)
            {
                if (entry.ReaderKey is long resolvedKey
                    && kept.TryGetValue(path, out var existing)
                    && existing.ReaderKey != resolvedKey
                    && (entry.IsFolder ? existing.Stamp == entry.Stamp : existing.Length == entry.Length && existing.WriteTicks == entry.WriteTicks))
                {
                    kept[path] = existing with { ReaderKey = resolvedKey };
                }
            }
        }

        // Pure filter (no side effects and no "or" pattern around locks/finally; docs/testing.md).
        private static bool IsHandledSaveFailure(Exception ex) =>
            ex is ObjectDisposedException || ex is SqliteException || ex is IOException || ex is UnauthorizedAccessException;

        private void HandleSaveFailure(Exception ex)
        {
            if (ex is ObjectDisposedException)
            {
                Console.WriteLine($"[WARN] ERR_LIBRARY_SAVE_FAILED: the database is closed: {ex.Message}");
                stop.Cancel();
                return;
            }
            Console.WriteLine($"[WARN] ERR_LIBRARY_SAVE_FAILED: {store.Database.DatabasePath}: {ex.Message}");
        }

        /// <summary>
        /// What one song came to: its set, when it can be listed, and what the database is to take of it. "Held" is true
        /// when it is there and could not be read for now. "Keep" is what to hand out again while the song is as it was.
        /// </summary>
        internal readonly record struct Taken(
            BeatmapSet? Set,
            DateTime Written,
            bool There,
            ChartIndexEntry? Upsert = null,
            StoredSongState? NewState = null,
            bool Held = false,
            Kept? Keep = null,
            long? UpdatedWriteTicks = null);

        internal sealed class Changes
        {
            public Dictionary<string, ChartIndexEntry> Upserts { get; } = new(StringComparer.Ordinal);
            public List<string> Removed { get; } = new();
            public Dictionary<string, StoredSongState> States { get; } = new(StringComparer.Ordinal);
            public Dictionary<string, long> WriteTicks { get; } = new(StringComparer.Ordinal);

            public void Clear()
            {
                Upserts.Clear();
                Removed.Clear();
                States.Clear();
                WriteTicks.Clear();
            }
        }
    }
}
