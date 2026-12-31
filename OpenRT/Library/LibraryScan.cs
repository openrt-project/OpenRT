using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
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

        private readonly record struct FastHit(Listed Song, bool Gone, bool NeedsPass2);

        private readonly record struct Read(Listed Song, SongLibrary.Taken Taken, ExceptionDispatchInfo? Failure, bool AlreadySaved = false);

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
        private readonly HashSet<long> activeReaderKeys;
        private readonly Action<LibraryProgress>? progress;
        private readonly Action<LibraryDelta>? delta;
        private readonly CancellationToken stop;
        private readonly int scanId;
        // Whether a remembered song that is not found counts as missing, asked once every place has been listed; null for all.
        private readonly Func<ChartIndexEntry, bool>? canBeGone;

        private readonly Counts[] counts;
        private readonly ConcurrentQueue<string> unlisted = new();
        // Folders the search looked for. The library is told on the thread of the scan, so that a search left behind by a
        // stopped scan tells it nothing.
        private readonly ConcurrentQueue<(string Folder, bool Away)> looked = new();
        private readonly Dictionary<string, Winner> activeByPath = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> pathsByKey = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Winner> byKey = new(StringComparer.Ordinal);
        private readonly Dictionary<string, BeatmapSet> shownByKey = new(StringComparer.Ordinal);
        private readonly HashSet<string> pendingDeltaKeys = new(StringComparer.Ordinal);
        private readonly List<Listed> pass2Queue = new();
        private readonly HashSet<string> found = new(StringComparer.Ordinal);
        private SongLibrary.Changes changes = new();
        private readonly Queue<(Task Write, SongLibrary.Changes Batch)> pendingSaves = new();
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private long nextReportMs;
        private long nextPortionMs = FirstPortionMs;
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
            : this(library, sources, known, currentReaderKeys, progress,
                portion == null ? null : d =>
                {
                    if (d.Added.Count == 0 && d.Changed.Count == 0) return;
                    var sets = new List<BeatmapSet>(d.Added.Count + d.Changed.Count);
                    sets.AddRange(d.Added);
                    sets.AddRange(d.Changed);
                    portion(sets);
                },
                stop, scanId: 0, cachedEntries: Array.Empty<SongLibrary.CachedEntry>(), canBeGone)
        {
        }

        public LibraryScan(
            SongLibrary library,
            IReadOnlyList<SongSource> sources,
            Dictionary<string, ChartIndexEntry> known,
            IReadOnlyDictionary<string, long> currentReaderKeys,
            Action<LibraryProgress>? progress,
            Action<LibraryDelta>? delta,
            CancellationToken stop,
            int scanId,
            IReadOnlyList<SongLibrary.CachedEntry> cachedEntries,
            Func<ChartIndexEntry, bool>? canBeGone = null)
        {
            this.canBeGone = canBeGone;
            this.library = library;
            this.sources = sources;
            this.known = known;
            this.currentReaderKeys = currentReaderKeys;
            activeReaderKeys = new HashSet<long>(currentReaderKeys.Values);
            this.progress = progress;
            this.delta = delta;
            this.stop = stop;
            this.scanId = scanId;
            counts = sources.Select(source => new Counts { NotSearched = (source as KeptSource)?.NotSearched ?? 0 }).ToArray();

            foreach (var entry in cachedEntries)
                PutPath(entry.Path, entry.SourceIndex, entry.Set, entry.Written, markDelta: false);
            foreach (var (key, winner) in byKey)
                shownByKey[key] = winner.Set;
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
            try
            {
                RunPass1(readers);
                if (!stop.IsCancellationRequested)
                {
                    PruneMissingAfterPass1();
                    Report(always: true);
                    Publish(force: true);
                    library.Pass1Completed?.Invoke();
                }

                if (!stop.IsCancellationRequested && pass2Queue.Count > 0)
                {
                    library.Pass2Starting?.Invoke();
                    RunPass2(readers);
                    if (!stop.IsCancellationRequested)
                    {
                        Report(always: true);
                        Publish(force: true);
                    }
                }

                // Marking, saving and sorting cost time and memory that grow with the library, so they wait for a play that
                // began as the last songs were read. A stopped scan does not wait.
                library.WaitForTurn(stop);
                // Report the completed read count before the final database flush so progress does not stall behind disk I/O.
                Report(always: true);
                FlushPendingSaves(rethrow: true);
            }
            catch
            {
                library.ReadBeforeAFault = byKey.Values.Select(winner => new ReadCopy(winner.Set, winner.Written, winner.Path)).ToList();
                FlushPendingSaves(rethrow: false);
                throw;
            }

            finished = !stop.IsCancellationRequested;
            if (!stop.IsCancellationRequested)
            {
                library.MarkMissing(known.Where(song => canBeGone?.Invoke(song.Value) != false), found, unlisted.ToList(), changes);
                library.Forget(found);
                if (scanId != 0) library.ClearUnverified(scanId);
            }
            library.Save(changes);
            int duplicates = Math.Max(0, activeByPath.Count - byKey.Count);
            if (duplicates > 0) Console.WriteLine($"[INFO] {duplicates} duplicate set(s) found in more than one place; kept the newest copy of each");

            var sets = byKey.Values.Select(winner => winner.Set).ToList();
            sets.Sort(SongLibrary.ByTitle);
            return sets;
        }

        private void RunPass1(int readers)
        {
            // Not disposed: after a stop a reader can still be inside a song, and uses them when it comes out.
            var toRead = new BlockingCollection<Listed>();
            var fastHits = new ConcurrentQueue<FastHit>();
            var read = new BlockingCollection<Read>(readers * ReadAheadPerReader);
            var halt = CancellationTokenSource.CreateLinkedTokenSource(stop);
            var threads = new List<Thread>(readers + 1)
            {
                Start("OpenRT library search", () => Search(toRead, fastHits, halt.Token))
            };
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
                TakeAll(read, fastHits);
                searchFailure?.Throw();
            }
            finally
            {
                halt.Cancel();
                long end = clock.ElapsedMilliseconds + JoinMs;
                foreach (var thread in threads) thread.Join((int)Math.Max(0L, end - clock.ElapsedMilliseconds));
                TellOfFolders();
            }
        }

        private void RunPass2(int readers)
        {
            var toCheck = new BlockingCollection<Listed>();
            foreach (var song in pass2Queue) toCheck.Add(song);
            toCheck.CompleteAdding();

            int workerCount = Math.Min(readers, pass2Queue.Count);
            var read = new BlockingCollection<Read>(workerCount * ReadAheadPerReader);
            var halt = CancellationTokenSource.CreateLinkedTokenSource(stop);
            var threads = new List<Thread>(workerCount);
            int reading = workerCount;
            for (int i = 0; i < workerCount; i++)
            {
                threads.Add(Start($"OpenRT library verify {i + 1}", () =>
                {
                    try
                    {
                        ReadSongs(toCheck, read, halt.Token);
                    }
                    finally
                    {
                        if (Interlocked.Decrement(ref reading) == 0) read.CompleteAdding();
                    }
                }));
            }

            try
            {
                TakeAll(read, fastHits: null);
            }
            finally
            {
                halt.Cancel();
                long end = clock.ElapsedMilliseconds + JoinMs;
                foreach (var thread in threads) thread.Join((int)Math.Max(0L, end - clock.ElapsedMilliseconds));
            }
        }

        private static Thread Start(string name, ThreadStart work)
        {
            var thread = new Thread(work) { Name = name, IsBackground = true, Priority = ThreadPriority.BelowNormal };
            thread.Start();
            return thread;
        }

        private void Search(BlockingCollection<Listed> toRead, ConcurrentQueue<FastHit> fastHits, CancellationToken halt)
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
                        foreach (string path in source.List(
                            (folder, reason) => Skipped(count, folder, reason),
                            () => library.WaitForTurn(halt),
                            source.SupportsFastCheck ? IsKnownFastFolder : null))
                        {
                            if (!library.WaitForTurn(halt)) return;
                            if (!listed.Add(path)) continue;
                            Interlocked.Increment(ref count.Found);
                            var song = new Listed(source, i, path);
                            if (TryHandlePass1Fast(song, fastHits)) continue;
                            toRead.Add(song, halt);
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

        private bool IsKnownFastFolder(string folder)
        {
            if (!known.TryGetValue(folder, out var entry) || !entry.IsFolder || entry.WriteTicks == 0)
                return false;
            try
            {
                var info = new DirectoryInfo(folder);
                return info.Exists
                    && (info.Attributes & FileAttributes.ReparsePoint) == 0
                    && info.LastWriteTimeUtc.Ticks == entry.WriteTicks;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentOutOfRangeException)
            {
                return false;
            }
        }

        private bool TryHandlePass1Fast(Listed song, ConcurrentQueue<FastHit> fastHits)
        {
            if (!song.Source.SupportsFastCheck) return false;
            FastSong? fast;
            try
            {
                fast = song.Source.LookFast(song.Path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                // Fall back to full Take on a worker so the song's fault is reported and isolated cleanly.
                return false;
            }

            if (fast is not { } now)
            {
                fastHits.Enqueue(new FastHit(song, Gone: true, NeedsPass2: false));
                return true;
            }

            if (!known.TryGetValue(song.Path, out var entry) || !MatchesPass1Fast(entry, song.Source, now))
                return false;

            fastHits.Enqueue(new FastHit(song, Gone: false, NeedsPass2: now.NeedsDeepCheck));
            return true;
        }

        private bool MatchesPass1Fast(ChartIndexEntry entry, SongSource source, FastSong fast)
        {
            if (entry.IsFolder != fast.IsFolder) return false;
            if (entry.ReaderKey is not long storedKey) return false;
            if (!fast.IsFolder)
            {
                if (entry.Length != fast.Length || entry.WriteTicks != fast.WriteTicks) return false;
                return fast.Format != null
                    && currentReaderKeys.TryGetValue(fast.Format, out long currentKey)
                    && storedKey == currentKey;
            }
            if (entry.WriteTicks == 0 || entry.WriteTicks != fast.WriteTicks) return false;
            if (fast.Format != null)
                return currentReaderKeys.TryGetValue(fast.Format, out long currentKey) && storedKey == currentKey;
            return activeReaderKeys.Contains(storedKey);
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
                        var taken = library.TakeOrReuseJit(song.Source, song.Path, known, currentReaderKeys, scanId, out bool alreadySaved);
                        result = new Read(song, taken, null, AlreadySaved: alreadySaved);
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

        private void TakeAll(BlockingCollection<Read> read, ConcurrentQueue<FastHit>? fastHits)
        {
            try
            {
                while (!read.IsCompleted)
                {
                    DrainFastHits(fastHits);
                    if (read.TryTake(out var song, ReportEveryMs, stop)) Accept(song);
                    DrainFastHits(fastHits);
                    TellOfFolders();
                    DrainCompletedSaves();
                    Report(always: false);
                    Publish(force: false);
                    Report(always: false);
                    if (stop.IsCancellationRequested) break;
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                // What has been read by now is still taken below.
            }
            DrainFastHits(fastHits);
            while (read.TryTake(out var rest)) Accept(rest);
            DrainFastHits(fastHits);
            TellOfFolders();
            DrainCompletedSaves();
        }

        private void DrainFastHits(ConcurrentQueue<FastHit>? fastHits)
        {
            if (fastHits == null) return;
            while (fastHits.TryDequeue(out var hit))
            {
                AcceptFastHit(hit);
                Report(always: false);
            }
        }

        private void AcceptFastHit(FastHit hit)
        {
            var song = hit.Song;
            if (hit.Gone)
            {
                done++;
                counts[song.SourceIndex].Done++;
                if (song.Source.NameOf(song.Path, null) is { Length: > 0 } goneName) current = goneName;
                counts[song.SourceIndex].Incomplete = true;
                library.KeepOutOfPlace(song.Path);
                RemovePath(song.Path, markDelta: true);
                library.MarkVerified(song.Path, scanId);
                return;
            }

            if (scanId != 0 && library.TryGetJitResultLocked(song.Path, scanId, out var jitTaken))
            {
                Accept(new Read(song, jitTaken, null, AlreadySaved: true));
                return;
            }

            var entry = known[song.Path];
            BeatmapSet? shownSet = null;
            if (entry.State == StoredSongState.Unreadable)
            {
                found.Add(song.Path);
                if (entry.SetKey.Length > 0) counts[song.SourceIndex].Incomplete = true;
                library.KeepOutOfPlace(song.Path);
                RemovePath(song.Path, markDelta: true);
            }
            else if (entry.Difficulties.Count > 0)
            {
                if (library.TryAcceptFastHit(song.Path, scanId, song.SourceIndex, entry, currentReaderKeys, out var racedJit, out var keep))
                {
                    Accept(new Read(song, racedJit, null, AlreadySaved: true));
                    return;
                }
                found.Add(song.Path);
                if (entry.State == StoredSongState.Missing) changes.States[song.Path] = StoredSongState.Here;
                var written = new DateTime(Math.Clamp(entry.WriteTicks, DateTime.MinValue.Ticks, DateTime.MaxValue.Ticks), DateTimeKind.Utc);
                shownSet = keep.Set;
                PutPath(song.Path, song.SourceIndex, keep.Set, written, markDelta: true);
            }
            else
            {
                found.Add(song.Path);
                library.KeepOutOfPlace(song.Path);
                if (entry.State == StoredSongState.Missing) changes.States[song.Path] = StoredSongState.Here;
            }

            if (hit.NeedsPass2)
            {
                pass2Queue.Add(song);
            }
            else
            {
                done++;
                counts[song.SourceIndex].Done++;
                if (song.Source.NameOf(song.Path, shownSet) is { Length: > 0 } hitName) current = hitName;
                library.MarkVerified(song.Path, scanId);
            }
        }

        private void Accept(Read read)
        {
            read.Failure?.Throw();
            var (song, taken, _, alreadySaved) = read;
            done++;
            counts[song.SourceIndex].Done++;
            if (song.Source.NameOf(song.Path, taken.Set) is { Length: > 0 } name) current = name;
            library.MarkVerified(song.Path, scanId);

            if (taken.Keep is { } keep) library.Keep(song.Path, keep with { Source = song.SourceIndex });
            else library.KeepOutOfPlace(song.Path);

            if (taken.There) found.Add(song.Path);
            else found.Remove(song.Path);

            // A song listed once, which has a key, may still be there while it cannot be read.
            if (!taken.There || taken.Held || (taken.Set == null && known.TryGetValue(song.Path, out var was) && was.SetKey.Length > 0))
                counts[song.SourceIndex].Incomplete = true;

            if (!alreadySaved)
            {
                if (taken.Upsert is { } upsert) changes.Upserts[song.Path] = upsert;
                if (taken.NewState is { } state) changes.States[song.Path] = state;
                if (taken.UpdatedWriteTicks is { } writeTicks) changes.WriteTicks[song.Path] = writeTicks;
                if (changes.Upserts.Count + changes.WriteTicks.Count >= SongLibrary.BatchSize) SaveBatch();
            }

            if (taken.Set is { Difficulties.Count: > 0 } set)
                PutPath(song.Path, song.SourceIndex, set, taken.Written, markDelta: true);
            else
                RemovePath(song.Path, markDelta: true);
        }

        private void SaveBatch()
        {
            if (!library.CanSaveInBackground)
            {
                library.Save(changes);
                return;
            }
            var batch = changes;
            changes = new SongLibrary.Changes();
            pendingSaves.Enqueue((library.StartSave(batch), batch));
            DrainCompletedSaves();
        }

        private void DrainCompletedSaves()
        {
            while (pendingSaves.Count > 0 && pendingSaves.Peek().Write.IsCompleted)
            {
                var (write, batch) = pendingSaves.Dequeue();
                library.FinishSave(write, batch);
            }
        }

        private void FlushPendingSaves(bool rethrow)
        {
            ExceptionDispatchInfo? firstFailure = null;
            while (pendingSaves.Count > 0)
            {
                var (write, batch) = pendingSaves.Dequeue();
                try
                {
                    library.FinishSave(write, batch);
                }
                catch (Exception ex)
                {
                    if (rethrow)
                        firstFailure ??= ExceptionDispatchInfo.Capture(ex);
                    else
                        Console.WriteLine($"[WARN] ERR_LIBRARY_SAVE_FAILED: {ex.GetType().Name}: {ex.Message}");
                }
            }
            firstFailure?.Throw();
        }

        private void PruneMissingAfterPass1()
        {
            if (activeByPath.Count == 0) return;
            var unlistedRoots = unlisted.IsEmpty ? null : unlisted.ToList();
            List<string>? missing = null;
            foreach (string path in activeByPath.Keys)
            {
                if (found.Contains(path)) continue;
                if (unlistedRoots != null && unlistedRoots.Any(root =>
                    string.Equals(path, root, SongLibrary.PathComparison) || SongLibrary.IsUnder(path, root, SongLibrary.PathComparison)))
                    continue;
                (missing ??= new List<string>()).Add(path);
            }
            if (missing == null) return;
            foreach (string path in missing)
            {
                RemovePath(path, markDelta: true);
                library.MarkVerified(path, scanId);
            }
        }

        private void PutPath(string path, int sourceIndex, BeatmapSet set, DateTime written, bool markDelta)
        {
            string newKey = set.SetKey;
            if (activeByPath.TryGetValue(path, out var previous))
            {
                string oldKey = previous.Set.SetKey;
                if (ReferenceEquals(previous.Set, set) && string.Equals(oldKey, newKey, StringComparison.Ordinal))
                {
                    if (previous.Written == written && previous.SourceIndex == sourceIndex) return;
                    activeByPath[path] = new Winner(set, written, sourceIndex, path);
                    RecomputeWinner(newKey, markDelta);
                    return;
                }
                if (!string.Equals(oldKey, newKey, StringComparison.Ordinal))
                {
                    if (pathsByKey.TryGetValue(oldKey, out var oldList))
                    {
                        oldList.Remove(path);
                        if (oldList.Count == 0) pathsByKey.Remove(oldKey);
                    }
                    RecomputeWinner(oldKey, markDelta);
                }
            }

            activeByPath[path] = new Winner(set, written, sourceIndex, path);
            if (!pathsByKey.TryGetValue(newKey, out var list))
                pathsByKey[newKey] = list = new List<string>(1);
            if (!list.Contains(path)) list.Add(path);
            RecomputeWinner(newKey, markDelta);
        }

        private void RemovePath(string path, bool markDelta)
        {
            if (!activeByPath.Remove(path, out var previous)) return;
            string oldKey = previous.Set.SetKey;
            if (pathsByKey.TryGetValue(oldKey, out var list))
            {
                list.Remove(path);
                if (list.Count == 0) pathsByKey.Remove(oldKey);
            }
            RecomputeWinner(oldKey, markDelta);
        }

        private void RecomputeWinner(string setKey, bool markDelta)
        {
            if (!pathsByKey.TryGetValue(setKey, out var paths) || paths.Count == 0)
            {
                if (byKey.Remove(setKey) && markDelta) pendingDeltaKeys.Add(setKey);
                return;
            }

            Winner best = activeByPath[paths[0]];
            for (int i = 1; i < paths.Count; i++)
            {
                Winner candidate = activeByPath[paths[i]];
                if (Beats(candidate, best)) best = candidate;
            }

            bool changed = !byKey.TryGetValue(setKey, out var currentWinner)
                || !ReferenceEquals(currentWinner.Set, best.Set);
            byKey[setKey] = best;
            if (changed && markDelta) pendingDeltaKeys.Add(setKey);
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

        private void Publish(bool force)
        {
            // Not once a play has started: preparing a portion for the screen would make it stutter.
            if (delta == null || pendingDeltaKeys.Count == 0 || (!force && clock.ElapsedMilliseconds < nextPortionMs)
                || stop.IsCancellationRequested || library.Paused) return;

            var added = new List<BeatmapSet>();
            var changed = new List<BeatmapSet>();
            var removed = new List<string>();
            foreach (string key in pendingDeltaKeys)
            {
                bool had = shownByKey.TryGetValue(key, out var wasShown);
                bool has = byKey.TryGetValue(key, out var nowWinner);
                if (!had && has)
                {
                    added.Add(nowWinner.Set);
                    shownByKey[key] = nowWinner.Set;
                }
                else if (had && !has)
                {
                    removed.Add(key);
                    shownByKey.Remove(key);
                }
                else if (had && has && !ReferenceEquals(wasShown, nowWinner.Set))
                {
                    changed.Add(nowWinner.Set);
                    shownByKey[key] = nowWinner.Set;
                }
            }
            pendingDeltaKeys.Clear();

            if (added.Count == 0 && changed.Count == 0 && removed.Count == 0) return;

            long before = clock.ElapsedMilliseconds;
            delta(new LibraryDelta(added, changed, removed));
            long now = clock.ElapsedMilliseconds;
            nextPortionMs = now + Math.Max(PortionEveryMs, PortionCostFactor * (now - before));
        }
    }
}
