using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Data.Sqlite;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Storage;

namespace OpenRT.Library
{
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

        private const int ProgressEvery = 25;
        private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(5);

        private readonly string dataRoot;
        private readonly LibraryStore store;
        private readonly object loadLock = new();
        private readonly ManualResetEventSlim running = new(initialState: true);
        private readonly CancellationTokenSource stop = new();
        private volatile bool foldersUnread;
        private volatile List<string> foldersAway = new();

        public SongLibrary(string dataRoot, LibraryStore store)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
            ArgumentNullException.ThrowIfNull(store);
            this.dataRoot = dataRoot;
            this.store = store;
        }

        /// <summary>
        /// Names the build that reads songs. A song folder, an <c>.osz</c> archive and a song that could not be read are read
        /// again by another build, because what a build makes of the same files can differ.
        /// </summary>
        internal string ReadBy { get; init; } = typeof(SongLibrary).Module.ModuleVersionId.ToString("N");

        /// <summary>Lists the folders directly in a folder of an added song folder; null reads the disk.</summary>
        internal Func<DirectoryInfo, IEnumerable<DirectoryInfo>>? ListSubfolders { get; init; }

        /// <summary>Whether <see cref="Dispose"/> has been called; what a scan returns from then on is cut short.</summary>
        internal bool Stopped => stop.IsCancellationRequested;

        /// <summary>
        /// Whether the last <see cref="Load"/> saw every song there is. False when a song that may still be there is not in
        /// its list: the scan was stopped, a folder was missing or could not be read, library.json could not be read, another
        /// program held a file, or a song listed once could not be read. Such a list says nothing about which songs have
        /// gone or were renamed.
        /// </summary>
        internal bool LastScanWhole { get; private set; }

        /// <summary>Whether the last <see cref="Load"/> could not read library.json, or a part of its lists of folders.</summary>
        internal bool FoldersUnread => foldersUnread;

        /// <summary>
        /// Whether the last <see cref="Load"/> did not find <paramref name="folder"/>, one of the folders the player named, or
        /// found it empty where songs had been. It asks no disk, so a drawing thread may call it.
        /// </summary>
        internal bool IsAway(string folder) => foldersAway.Contains(folder);

        /// <summary>Called with the path of a song before its charts are read.</summary>
        internal Action<string>? Reading { get; init; }

        /// <summary>Called with the path of a song after each attempt to read it.</summary>
        internal Action<string>? ReadDone { get; init; }

        /// <summary>Holds the scan before its next song until <see cref="Resume"/>: reading songs would stutter a play.</summary>
        public void Pause() => running.Reset();

        /// <summary>Continues a scan after <see cref="Pause"/>.</summary>
        public void Resume() => running.Set();

        /// <summary>
        /// Every set in the library, sorted by title; a set found twice (same set key) keeps its newest copy.
        /// <paramref name="progress"/> receives (archives done, archives total). After <see cref="Dispose"/> it returns
        /// what it has, and marks nothing as missing.
        /// </summary>
        public List<BeatmapSet> Load(IProgress<(int Done, int Total)>? progress = null)
        {
            lock (loadLock)
            {
                // Dispose waits only for a scan that has this lock, and the database may be closed after it.
                if (stop.IsCancellationRequested)
                {
                    LastScanWhole = false;
                    return new List<BeatmapSet>();
                }
                var known = store.LoadEntries(ChartLibrary.IndexPath(dataRoot));
                var changes = new Changes();
                var found = new HashSet<string>(StringComparer.Ordinal);
                var unlisted = new List<string>();
                // The songs of a folder whose entry in library.json cannot be read are missing from the list.
                bool settingsRead = true;
                void Unread() => settingsRead = false;
                bool foldersThere = FoldersAway(known, Unread).Count == 0;
                var songs = List(unlisted, Unread);
                // Before and after the listing: a drive can go away, and come back, while the folders are listed.
                var away = FoldersAway(known, Unread);
                foldersThere &= away.Count == 0;
                foldersAway = away;
                foldersUnread = !settingsRead;
                bool missed = false;
                int archives = songs.Count(song => !song.Source.HoldsFolders);
                int archivesDone = 0;

                var byKey = new Dictionary<string, (BeatmapSet Set, DateTime Written)>(StringComparer.Ordinal);
                int duplicates = 0;

                foreach (var (source, path) in songs)
                {
                    if (!WaitForTurn()) break;
                    var (set, written, there, held) = Take(source, path, known, changes);
                    if (there) found.Add(path);
                    // A song listed once, which has a key, may still be there while it cannot be read.
                    missed |= !there || held || (set == null && known.TryGetValue(path, out var was) && was.SetKey.Length > 0);

                    if (set != null && set.Difficulties.Count > 0)
                    {
                        if (!byKey.TryGetValue(set.SetKey, out var existing))
                            byKey[set.SetKey] = (set, written);
                        else
                        {
                            duplicates++;
                            if (written > existing.Written) byKey[set.SetKey] = (set, written);
                        }
                    }

                    if (changes.Upserts.Count >= BatchSize) Save(changes);
                    if (!source.HoldsFolders && (++archivesDone % ProgressEvery == 0 || archivesDone == archives))
                        progress?.Report((archivesDone, archives));
                }

                LastScanWhole = !stop.IsCancellationRequested && settingsRead && foldersThere && unlisted.Count == 0 && !missed;
                if (!stop.IsCancellationRequested) MarkMissing(known, found, unlisted, changes);
                Save(changes);
                if (duplicates > 0) Console.WriteLine($"[INFO] {duplicates} duplicate set(s) found in more than one place; kept the newest copy of each");

                return byKey.Values.Select(v => v.Set)
                    .OrderBy(s => s.Meta.SongName, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(s => s.Meta.ArtistName, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
        }

        /// <summary>Stops a running scan and waits for it to write what it has read.</summary>
        public void Dispose()
        {
            stop.Cancel();
            // The event and the cancellation source stay undisposed: a scan that outlives the wait still reads them.
            if (Monitor.TryEnter(loadLock, StopTimeout))
                Monitor.Exit(loadLock);
            else
                Console.WriteLine($"[WARN] ERR_LIBRARY_STOP_TIMEOUT: the library was still being read after {StopTimeout.TotalSeconds:F0} s");
        }

        // The folders the player named, whose songs the game cannot bring back itself. The first chart folder is the
        // game's own, which may not exist yet, unless the player made it a link to another place.
        private List<string> FoldersAway(Dictionary<string, ChartIndexEntry> known, Action unread) =>
            ChartLibrary.ChartFolders(dataRoot, unread)
                .Where((folder, index) => index > 0 || new DirectoryInfo(folder).LinkTarget != null)
                .Concat(ChartLibrary.ExternalFolders(dataRoot, unread))
                .Where(folder => !Directory.Exists(folder) || HasLostEverything(folder, known))
                .ToList();

        // On Linux the folder a drive is mounted on stays, empty, while the drive is away.
        private static bool HasLostEverything(string folder, Dictionary<string, ChartIndexEntry> known)
        {
            try
            {
                return !Directory.EnumerateFileSystemEntries(folder).Any() && known.Keys.Any(path => IsUnder(path, folder));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // Listing its songs meets the same failure and reports it.
                return false;
            }
        }

        // Extracted sets first, then the archives of each chart folder, then the added folders: of two copies written at
        // the same time the first stays.
        private List<(SongSource Source, string Path)> List(List<string> unlisted, Action unread)
        {
            var sources = new List<SongSource> { new ExtractedSource(Path.GetFullPath(ChartLibrary.SongsDirectory(dataRoot))) };
            sources.AddRange(ChartLibrary.ChartFolders(dataRoot, unread).Select(folder => new ArchiveSource(folder)));
            sources.AddRange(ChartLibrary.ExternalFolders(dataRoot, unread).Select(folder => new ExternalSource(folder, ListSubfolders)));

            var songs = new List<(SongSource, string)>();
            var listed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var source in sources)
            {
                try
                {
                    void Skipped(string folder, FolderSkip reason)
                    {
                        // What lies under a folder that cannot be listed stays as it was known.
                        if (reason == FolderSkip.Unreadable) unlisted.Add(folder);
                    }
                    foreach (string path in source.List(Skipped).ToList())
                    {
                        if (listed.Add(path)) songs.Add((source, path));
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    Console.WriteLine($"[WARN] ERR_LIBRARY_SOURCE_UNREADABLE: {source.Root}: {ex.Message}");
                    unlisted.Add(source.Root);
                }
            }
            return songs;
        }

        private bool WaitForTurn()
        {
            try
            {
                running.Wait(stop.Token);
                return !stop.IsCancellationRequested;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }

        // One song: from the database while its files are what they were, else read and put among the changes. "There" is
        // false when the song is gone since it was listed, "Held" true when it is there and could not be read for now.
        private (BeatmapSet? Set, DateTime Written, bool There, bool Held) Take(
            SongSource source,
            string path,
            Dictionary<string, ChartIndexEntry> known,
            Changes changes)
        {
            try
            {
                if (source.Look(path) is not { } now) return (null, default, false, false);

                if (known.TryGetValue(path, out var entry) && IsCurrent(entry, path, source, now))
                {
                    if (entry.State == StoredSongState.Missing) changes.States[path] = StoredSongState.Here;
                    return (entry.State == StoredSongState.Unreadable ? null : entry.ToSet(path), now.Written, true, false);
                }

                Reading?.Invoke(path);
                bool free = CanOpen(source, path);
                var set = ReadSong(source, path, out bool outOfMemory);
                // A file can be let go between the read and the check, so only a second failure is the song's own. A song
                // that ran out of memory would take as much again, so it is not read twice.
                if (!outOfMemory && (set == null || set.Difficulties.Count == 0)) set = ReadSong(source, path, out outOfMemory);
                // Another program can have taken the memory, so nothing is remembered, as for a file another one holds.
                if (outOfMemory) return (null, now.Written, true, true);
                bool readable = set != null && set.Difficulties.Count > 0;
                // A file another program holds, or one the player may not open, is no property of the song: nothing is
                // remembered about this read, and the next scan tries again. The check runs on both sides of the read.
                bool recorded = free && CanOpen(source, path);
                if (recorded)
                {
                    // The key stays, so that a song listed once is not taken for one that has gone.
                    var read = !readable ? new ChartIndexEntry { State = StoredSongState.Unreadable, SetKey = entry?.SetKey ?? "" }
                        : source.HoldsFolders ? ChartIndexEntry.FromFolder(set!)
                        : ChartIndexEntry.From(set!, new FileInfo(path));
                    read.IsFolder = source.HoldsFolders;
                    read.Length = now.Length;
                    // The newest write of a folder is worked out on every scan and only recorded here.
                    read.WriteTicks = source.HoldsFolders ? now.Written.Ticks : now.WriteTicks;
                    read.Stamp = now.Stamp;
                    read.ReadBy = ReadBy;
                    changes.Upserts[path] = read;
                }
                return (readable ? set : null, now.Written, true, !readable && !recorded);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException
                || ex is OverflowException || ex is FormatException || ex is OutOfMemoryException)
            {
                Console.WriteLine($"[WARN] ERR_LIBRARY_SONG_SKIPPED: {path}: {ex.Message}");
                return (null, default, true, true);
            }
        }

        private BeatmapSet? ReadSong(SongSource source, string path, out bool outOfMemory)
        {
            outOfMemory = false;
            try
            {
                var set = source.Read(path);
                ReadDone?.Invoke(path);
                return set;
            }
            catch (OutOfMemoryException ex)
            {
                // What the read had taken is free again once it has unwound, so the songs after this one can be read.
                Console.WriteLine($"[WARN] ERR_LIBRARY_SONG_TOO_LARGE: {path}: {ex.Message}");
                outOfMemory = true;
                return null;
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or IOException or UnauthorizedAccessException
                or InvalidDataException or OverflowException or FormatException))
            {
                // A file its reader did not expect costs its own song, never the songs after it.
                Console.WriteLine($"[WARN] ERR_LIBRARY_SONG_UNREADABLE: {path}: {ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        private bool IsCurrent(ChartIndexEntry entry, string path, SongSource source, FoundSong now)
        {
            if (entry.IsFolder != source.HoldsFolders) return false;
            if (!entry.IsFolder && (entry.Length != now.Length || entry.WriteTicks != now.WriteTicks)) return false;
            if (!string.Equals(entry.Stamp, now.Stamp, StringComparison.Ordinal)) return false;
            // An .osz archive is converted as it is read, as a folder's charts are; the game's own archives are not.
            bool readAgainByAnotherBuild = entry.IsFolder || entry.State == StoredSongState.Unreadable || RtmParser.IsOszArchive(path);
            return !readAgainByAnotherBuild || string.Equals(entry.ReadBy, ReadBy, StringComparison.Ordinal);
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
        private static void MarkMissing(
            Dictionary<string, ChartIndexEntry> known,
            HashSet<string> found,
            List<string> unlisted,
            Changes changes)
        {
            foreach (var (path, entry) in known)
            {
                if (found.Contains(path) || unlisted.Any(root => path == root || IsUnder(path, root))) continue;
                if (entry.State == StoredSongState.Unreadable && entry.SetKey.Length == 0) changes.Removed.Add(path);
                else if (entry.State == StoredSongState.Here) changes.States[path] = StoredSongState.Missing;
            }
        }

        // The root of a drive ends in a separator already.
        private static bool IsUnder(string path, string root) => path.StartsWith(
            Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar, StringComparison.Ordinal);

        // A database that takes no write, on a full disk for one, leaves the songs in memory for this run.
        private void Save(Changes changes)
        {
            try
            {
                store.ApplyChanges(changes.Upserts, changes.Removed, changes.States);
            }
            catch (ObjectDisposedException ex)
            {
                Console.WriteLine($"[WARN] ERR_LIBRARY_SAVE_FAILED: the database is closed: {ex.Message}");
                stop.Cancel();
            }
            catch (Exception ex) when (ex is SqliteException || ex is IOException || ex is UnauthorizedAccessException)
            {
                Console.WriteLine($"[WARN] ERR_LIBRARY_SAVE_FAILED: {store.Database.DatabasePath}: {ex.Message}");
            }
            changes.Upserts.Clear();
            changes.Removed.Clear();
            changes.States.Clear();
        }

        private sealed class Changes
        {
            public Dictionary<string, ChartIndexEntry> Upserts { get; } = new(StringComparer.Ordinal);
            public List<string> Removed { get; } = new();
            public Dictionary<string, StoredSongState> States { get; } = new(StringComparer.Ordinal);
        }
    }
}
