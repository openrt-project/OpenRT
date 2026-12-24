using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Data.Sqlite;
using OpenRT.Beatmaps;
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

        public SongLibrary(string dataRoot, LibraryStore store)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
            ArgumentNullException.ThrowIfNull(store);
            this.dataRoot = dataRoot;
            this.store = store;
        }

        /// <summary>
        /// Names the build that reads songs. A song folder, and a song that could not be read, is read again by another
        /// build, because what a build makes of the same files can differ.
        /// </summary>
        internal string ReadBy { get; init; } = typeof(SongLibrary).Module.ModuleVersionId.ToString("N");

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
                var known = store.LoadEntries(ChartLibrary.IndexPath(dataRoot));
                var changes = new Changes();
                var found = new HashSet<string>(StringComparer.Ordinal);
                var unlisted = new List<string>();
                var songs = List(unlisted);
                int archives = songs.Count(song => !song.Source.HoldsFolders);
                int archivesDone = 0;

                var byKey = new Dictionary<string, (BeatmapSet Set, DateTime Written)>(StringComparer.Ordinal);
                int duplicates = 0;

                foreach (var (source, path) in songs)
                {
                    if (!WaitForTurn()) break;
                    var (set, written, there) = Take(source, path, known, changes);
                    if (there) found.Add(path);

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

        // Extracted sets first, then the archives of each chart folder, then the added folders: of two copies written at
        // the same time the first stays.
        private List<(SongSource Source, string Path)> List(List<string> unlisted)
        {
            var sources = new List<SongSource> { new ExtractedSource(Path.GetFullPath(ChartLibrary.SongsDirectory(dataRoot))) };
            sources.AddRange(ChartLibrary.ChartFolders(dataRoot).Select(folder => new ArchiveSource(folder)));
            sources.AddRange(ChartLibrary.ExternalFolders(dataRoot).Select(folder => new ExternalSource(folder)));

            var songs = new List<(SongSource, string)>();
            var listed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var source in sources)
            {
                try
                {
                    foreach (string path in source.List().ToList())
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
        // false when the song is gone since it was listed.
        private (BeatmapSet? Set, DateTime Written, bool There) Take(
            SongSource source,
            string path,
            Dictionary<string, ChartIndexEntry> known,
            Changes changes)
        {
            try
            {
                if (source.Look(path) is not { } now) return (null, default, false);

                if (known.TryGetValue(path, out var entry) && IsCurrent(entry, source, now))
                {
                    if (entry.State == StoredSongState.Missing) changes.States[path] = StoredSongState.Here;
                    return (entry.State == StoredSongState.Unreadable ? null : entry.ToSet(path), now.Written, true);
                }

                Reading?.Invoke(path);
                bool free = CanOpen(source, path);
                var set = ReadSong(source, path);
                // A file can be let go between the read and the check, so only a second failure is the song's own.
                if (set == null || set.Difficulties.Count == 0) set = ReadSong(source, path);
                bool readable = set != null && set.Difficulties.Count > 0;
                // A file another program holds, or one the player may not open, is no property of the song: nothing is
                // remembered about this read, and the next scan tries again. The check runs on both sides of the read.
                if (free && CanOpen(source, path))
                {
                    var read = !readable ? new ChartIndexEntry { State = StoredSongState.Unreadable }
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
                return (readable ? set : null, now.Written, true);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException
                || ex is OverflowException || ex is FormatException)
            {
                Console.WriteLine($"[WARN] ERR_LIBRARY_SONG_SKIPPED: {path}: {ex.Message}");
                return (null, default, true);
            }
        }

        private BeatmapSet? ReadSong(SongSource source, string path)
        {
            var set = source.Read(path);
            ReadDone?.Invoke(path);
            return set;
        }

        private bool IsCurrent(ChartIndexEntry entry, SongSource source, FoundSong now)
        {
            if (entry.IsFolder != source.HoldsFolders) return false;
            if (!entry.IsFolder && (entry.Length != now.Length || entry.WriteTicks != now.WriteTicks)) return false;
            if (!string.Equals(entry.Stamp, now.Stamp, StringComparison.Ordinal)) return false;
            bool readAgainByAnotherBuild = entry.IsFolder || entry.State == StoredSongState.Unreadable;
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
        // unreadable files holds nothing to keep.
        private static void MarkMissing(
            Dictionary<string, ChartIndexEntry> known,
            HashSet<string> found,
            List<string> unlisted,
            Changes changes)
        {
            foreach (var (path, entry) in known)
            {
                if (found.Contains(path) || unlisted.Any(root => IsUnder(path, root))) continue;
                if (entry.State == StoredSongState.Unreadable) changes.Removed.Add(path);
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
