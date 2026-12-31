using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using OpenRT.Beatmaps;

namespace OpenRT.Library
{
    // One scan of the library. One thread searches the sources, several read what it finds, and the thread that asked for
    // the scan takes the songs as they are read: it alone writes the database, reports progress and hands out portions.
    internal sealed class LibraryScan
    {
        private const int ReportEveryMs = 100;
        private const int FirstPortionMs = 250;
        private const int PortionEveryMs = 1000;
        // A portion is at most this share of the time, so that preparing it for the screen never holds up the reading.
        private const int PortionCostFactor = 8;
        private const int JoinMs = 2000;

        // Songs read and not yet taken. Small, so that what was read reaches the database soon after.
        private const int ReadAheadPerReader = 2;

        private readonly record struct Listed(SongSource Source, int SourceIndex, string Path);

        private readonly record struct Read(Listed Song, SongLibrary.Taken Taken, ExceptionDispatchInfo? Failure);

        private sealed class Counts
        {
            public int Found;
            public int Done;
            public volatile bool Searched;
            public int NotSearched;
            // A song of this source that may still be there is not in the result.
            public volatile bool Incomplete;
        }

        /// <summary>The newest copy of a song that a scan has read, when it was written and where it lies.</summary>
        internal readonly record struct ReadCopy(BeatmapSet Set, DateTime Written, string Path);

        private readonly record struct Winner(BeatmapSet Set, DateTime Written, int SourceIndex, string Path);

        private readonly SongLibrary library;
        private readonly IReadOnlyList<SongSource> sources;
        private readonly Dictionary<string, ChartIndexEntry> known;
        private readonly IReadOnlyDictionary<string, long> currentReaderKeys;
        private readonly Action<LibraryProgress>? progress;
        private readonly Action<IReadOnlyList<BeatmapSet>>? portion;
        private readonly CancellationToken stop;
        // Whether a remembered song that is not found counts as missing, asked once every place has been listed; null for all.
        private readonly Func<ChartIndexEntry, bool>? canBeGone;

        private readonly Counts[] counts;
        private readonly ConcurrentQueue<string> unlisted = new();
        // Folders the search looked for. The library is told on the thread of the scan, so that a search left behind by a
        // stopped scan tells it nothing.
        private readonly ConcurrentQueue<(string Folder, bool Away)> looked = new();
        private readonly Dictionary<string, Winner> byKey = new(StringComparer.Ordinal);
        private readonly Dictionary<string, BeatmapSet> fresh = new(StringComparer.Ordinal);
        private readonly HashSet<string> found = new(StringComparer.Ordinal);
        private readonly SongLibrary.Changes changes = new();
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private long nextReportMs;
        private long nextPortionMs = FirstPortionMs;
        private int duplicates;
        private int done;
        private string current = "";
        private volatile bool searched;
        private volatile ExceptionDispatchInfo? searchFailure;

        public LibraryScan(
            SongLibrary library,
            IReadOnlyList<SongSource> sources,
            Dictionary<string, ChartIndexEntry> known,
            IReadOnlyDictionary<string, long> currentReaderKeys,
            Action<LibraryProgress>? progress,
            Action<IReadOnlyList<BeatmapSet>>? portion,
            CancellationToken stop,
            Func<ChartIndexEntry, bool>? canBeGone = null)
        {
            this.canBeGone = canBeGone;
            this.library = library;
            this.sources = sources;
            this.known = known;
            this.currentReaderKeys = currentReaderKeys;
            this.progress = progress;
            this.portion = portion;
            this.stop = stop;
            counts = sources.Select(source => new Counts { NotSearched = (source as KeptSource)?.NotSearched ?? 0 }).ToArray();
        }

        /// <summary>
        /// False when a song that may still be there is not in the result of <see cref="Run"/>; see
        /// <see cref="SongLibrary.LastScanWhole"/>. It speaks of the songs of the source kind
        /// <paramref name="kind"/> or, with <paramref name="others"/>, of all the rest.
        /// </summary>
        public bool IsWhole(int kind, bool others) =>
            finished && !counts.Where((count, i) => (sources[i].SourceKind != kind) == others && count.Incomplete).Any();

        private bool finished;

        /// <summary>How many folders inside the source with this number were left out.</summary>
        public int NotSearched(int source) => Volatile.Read(ref counts[source].NotSearched);

        public List<BeatmapSet> Run()
        {
            int readers = Math.Max(1, library.Readers);
            // Not disposed: after a stop a reader can still be inside a song, and uses them when it comes out.
            var toRead = new BlockingCollection<Listed>();
            var read = new BlockingCollection<Read>(readers * ReadAheadPerReader);
            var halt = CancellationTokenSource.CreateLinkedTokenSource(stop);
            var threads = new List<Thread>(readers + 1) { Start("OpenRT library search", () => Search(toRead, halt.Token)) };
            int reading = readers;
            for (int i = 0; i < readers; i++)
            {
                threads.Add(Start($"OpenRT library reader {i + 1}", () =>
                {
                    try
                    {
                        ReadSongs(toRead, read, halt.Token);
                    }
                    finally
                    {
                        if (Interlocked.Decrement(ref reading) == 0) read.CompleteAdding();
                    }
                }));
            }

            try
            {
                TakeAll(read);
                searchFailure?.Throw();
            }
            catch
            {
                library.ReadBeforeAFault = byKey.Values.Select(winner => new ReadCopy(winner.Set, winner.Written, winner.Path)).ToList();
                throw;
            }
            finally
            {
                halt.Cancel();
                long end = clock.ElapsedMilliseconds + JoinMs;
                foreach (var thread in threads) thread.Join((int)Math.Max(0L, end - clock.ElapsedMilliseconds));
                TellOfFolders();
            }

            // Marking, saving and sorting cost time and memory that grow with the library, so they wait for a play that
            // began as the last songs were read. A stopped scan does not wait.
            library.WaitForTurn(stop);
            finished = !stop.IsCancellationRequested;
            if (!stop.IsCancellationRequested)
            {
                library.MarkMissing(known.Where(song => canBeGone?.Invoke(song.Value) != false), found, unlisted.ToList(), changes);
                library.Forget(found);
            }
            library.Save(changes);
            Report(always: true);
            if (duplicates > 0) Console.WriteLine($"[INFO] {duplicates} duplicate set(s) found in more than one place; kept the newest copy of each");

            var sets = byKey.Values.Select(winner => winner.Set).ToList();
            sets.Sort(SongLibrary.ByTitle);
            return sets;
        }

        private static Thread Start(string name, ThreadStart work)
        {
            var thread = new Thread(work) { Name = name, IsBackground = true, Priority = ThreadPriority.BelowNormal };
            thread.Start();
            return thread;
        }

        private void Search(BlockingCollection<Listed> toRead, CancellationToken halt)
        {
            var listed = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                for (int i = 0; i < sources.Count; i++)
                {
                    var source = sources[i];
                    var count = counts[i];
                    if (!library.WaitForTurn(halt)) return;
                    // Before and after the listing: a drive can go away, and come back, while its folders are listed.
                    Look(source, count);
                    try
                    {
                        foreach (string path in source.List((folder, reason) => Skipped(count, folder, reason), () => library.WaitForTurn(halt)))
                        {
                            if (!library.WaitForTurn(halt)) return;
                            if (!listed.Add(path)) continue;
                            Interlocked.Increment(ref count.Found);
                            toRead.Add(new Listed(source, i, path), halt);
                        }
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    {
                        Console.WriteLine($"[WARN] ERR_LIBRARY_SOURCE_UNREADABLE: {source.Root}: {ex.Message}");
                        unlisted.Enqueue(source.Root);
                        count.Incomplete = true;
                    }
                    if (!library.WaitForTurn(halt)) return;
                    Look(source, count);
                    count.Searched = true;
                }
                searched = true;
            }
            catch (OperationCanceledException) when (halt.IsCancellationRequested)
            {
                // The scan was stopped while the search waited.
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Thrown again where the scan was asked for; a fault left on this thread would end the game.
                searchFailure = ExceptionDispatchInfo.Capture(ex);
            }
            finally
            {
                toRead.CompleteAdding();
            }
        }

        private void Look(SongSource source, Counts count)
        {
            if (!source.MustBeThere) return;
            bool away = !source.IsThere(folder => library.LookForFolder(folder, known));
            looked.Enqueue((source.Root, away));
            if (away) count.Incomplete = true;
        }

        private void TellOfFolders()
        {
            while (looked.TryDequeue(out var look)) library.SetAway(look.Folder, look.Away);
        }

        // What lies under a folder that could not be read stays as it was known.
        private void Skipped(Counts count, string folder, Formats.FolderSkip reason)
        {
            Interlocked.Increment(ref count.NotSearched);
            if (reason != Formats.FolderSkip.Unreadable) return;
            unlisted.Enqueue(folder);
            count.Incomplete = true;
        }

        private void ReadSongs(BlockingCollection<Listed> toRead, BlockingCollection<Read> read, CancellationToken halt)
        {
            try
            {
                foreach (var song in toRead.GetConsumingEnumerable(halt))
                {
                    if (!library.WaitForTurn(halt)) return;
                    Read result;
                    try
                    {
                        result = new Read(song, library.Take(song.Source, song.Path, known, currentReaderKeys), null);
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        // Thrown again where the scan was asked for, as if it had read the song itself.
                        result = new Read(song, default, ExceptionDispatchInfo.Capture(ex));
                    }
                    read.Add(result, halt);
                }
            }
            catch (OperationCanceledException) when (halt.IsCancellationRequested)
            {
                // The scan was stopped while this reader waited.
            }
        }

        private void TakeAll(BlockingCollection<Read> read)
        {
            try
            {
                while (!read.IsCompleted)
                {
                    if (read.TryTake(out var song, ReportEveryMs, stop)) Accept(song);
                    TellOfFolders();
                    Report(always: false);
                    Publish();
                    if (stop.IsCancellationRequested) break;
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                // What has been read by now is still taken below.
            }
            while (read.TryTake(out var rest)) Accept(rest);
        }

        private void Accept(Read read)
        {
            read.Failure?.Throw();
            var (song, taken, _) = read;
            done++;
            counts[song.SourceIndex].Done++;
            if (song.Source.NameOf(song.Path, taken.Set) is { Length: > 0 } name) current = name;
            if (taken.Keep is { } keep) library.Keep(song.Path, keep with { Source = song.SourceIndex });
            else library.KeepOutOfPlace(song.Path);
            if (taken.There) found.Add(song.Path);
            // A song listed once, which has a key, may still be there while it cannot be read.
            if (!taken.There || taken.Held || (taken.Set == null && known.TryGetValue(song.Path, out var was) && was.SetKey.Length > 0))
                counts[song.SourceIndex].Incomplete = true;
            if (taken.Upsert is { } upsert) changes.Upserts[song.Path] = upsert;
            if (taken.NewState is { } state) changes.States[song.Path] = state;
            if (changes.Upserts.Count >= SongLibrary.BatchSize) library.Save(changes);

            if (taken.Set is not { Difficulties.Count: > 0 } set) return;
            var winner = new Winner(set, taken.Written, song.SourceIndex, song.Path);
            if (!byKey.TryGetValue(set.SetKey, out var existing))
            {
                byKey[set.SetKey] = winner;
                fresh[set.SetKey] = set;
                return;
            }
            duplicates++;
            if (Beats(winner, existing))
            {
                byKey[set.SetKey] = winner;
                fresh[set.SetKey] = set;
            }
        }

        // The newer copy; of two written at the same time the one that is listed first, whichever was read first.
        private static bool Beats(Winner one, Winner other)
        {
            if (one.Written != other.Written) return one.Written > other.Written;
            if (one.SourceIndex != other.SourceIndex) return one.SourceIndex < other.SourceIndex;
            return string.CompareOrdinal(one.Path, other.Path) < 0;
        }

        private void Report(bool always)
        {
            if (progress == null || (!always && clock.ElapsedMilliseconds < nextReportMs)) return;
            nextReportMs = clock.ElapsedMilliseconds + ReportEveryMs;
            var folders = new Dictionary<string, FolderProgress>(StringComparer.Ordinal);
            // Read before the numbers: a search that is over adds no song to them.
            bool searching = !searched;
            int total = 0;
            for (int i = 0; i < sources.Count; i++)
            {
                var count = counts[i];
                bool folderSearching = !count.Searched;
                int listed = Volatile.Read(ref count.Found);
                total += listed;
                if (sources[i].IsAddedFolder)
                    folders[sources[i].Root] = new FolderProgress(listed, count.Done, folderSearching, Volatile.Read(ref count.NotSearched));
            }
            progress(new LibraryProgress(total, done, searching, current, folders));
        }

        private void Publish()
        {
            // Not once a play has started: preparing a portion for the screen would make it stutter.
            if (portion == null || fresh.Count == 0 || clock.ElapsedMilliseconds < nextPortionMs || stop.IsCancellationRequested
                || library.Paused) return;
            var sets = fresh.Values.ToList();
            fresh.Clear();
            long before = clock.ElapsedMilliseconds;
            portion(sets);
            long now = clock.ElapsedMilliseconds;
            nextPortionMs = now + Math.Max(PortionEveryMs, PortionCostFactor * (now - before));
        }
    }
}
