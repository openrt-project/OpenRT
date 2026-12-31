using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenRT.Accounts;
using OpenRT.Beatmaps;
using OpenRT.Formats;

namespace OpenRT.MapDownloads
{
    /// <summary>
    /// The downloads of maps: <see cref="AtOnce"/> run, the others wait in order. Every member is safe to call from any thread,
    /// and none waits for a disk. A download that is not finished keeps its files, so that the next start of the game goes on
    /// with it.
    /// </summary>
    public sealed class DownloadQueue : IDisposable
    {
        public const int AtOnce = 3;
        private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(5);

        // The room left between the places of downloads that are numbered anew, so that the next moves find a number between them.
        private const long PlaceRoom = 1L << 20;

        // How long the others wait after the server has refused the files of one download at new addresses too.
        private static readonly TimeSpan ClosedPause = TimeSpan.FromMinutes(15);

        private readonly IMapServer server;
        private readonly DownloadStore store;
        private readonly MapInstaller installer;
        private readonly IDownloadDisk disk;
        private readonly DiskWorker worker;
        private readonly DownloadEnvironment environment;
        private readonly Action<string> log;
        private readonly ServerSession? session;

        // Held for changes in memory only, never while a file is read, written or removed.
        private readonly object gate = new();
        private readonly List<Job> jobs = new();
        // Cancelled downloads whose work has not ended yet; their folders go when it has.
        private readonly List<Job> retiring = new();
        private readonly SemaphoreSlim installing = new(1, 1);

        private IReadOnlyList<MapDownload>? snapshot;
        private volatile IReadOnlyList<BeatmapSet> library = Array.Empty<BeatmapSet>();
        private TaskCompletionSource? held;
        private volatile bool holding;
        private int awaitingTurn;
        private int awaitingPlayEnd;
        private long order;
        private DateTimeOffset closedUntil;
        // Set while the server gives files to a signed-in player only; nothing is started until the next sign-in.
        private volatile bool awaitingSignIn;
        // How many sign-ins there had been when the download that was refused began.
        private long refusedAt;
        private int installed;
        private volatile bool starting;
        private bool started;
        private bool disposed;

        internal DownloadQueue(IMapServer server, DownloadStore store, MapInstaller installer, IDownloadDisk disk,
            DiskWorker worker, DownloadEnvironment environment, Action<string> log, ServerSession? session = null)
        {
            this.session = session;
            this.server = server;
            this.store = store;
            this.installer = installer;
            this.disk = disk;
            this.worker = worker;
            this.environment = environment;
            this.log = log;
        }

        /// <summary>The downloads in their order. The same list is returned until something changes.</summary>
        public IReadOnlyList<MapDownload> Items
        {
            get
            {
                lock (gate)
                {
                    if (snapshot != null) return snapshot;
                    SnapshotsBuilt++;
                    var items = new MapDownload[jobs.Count];
                    for (int i = 0; i < items.Length; i++) items[i] = jobs[i].Item();
                    return snapshot = items;
                }
            }
        }

        /// <summary>
        /// Whether downloads wait because the server wants a sign-in. They go on by themselves after one.
        /// </summary>
        public bool NeedsSignIn
        {
            get
            {
                lock (gate) return awaitingSignIn && jobs.Any(j => j.State is DownloadState.Queued);
            }
        }

        private long SignIns => session?.SignIns ?? 0;

        /// <summary>How often <see cref="Items"/> has made a new list.</summary>
        internal int SnapshotsBuilt { get; private set; }

        /// <summary>How many downloads have added a file to the library since the queue was made.</summary>
        internal int Installed => Volatile.Read(ref installed);

        /// <summary>How many downloads wait for their turn to be put together.</summary>
        internal int AwaitingTurn => Volatile.Read(ref awaitingTurn);

        /// <summary>How many downloads wait for a play to end.</summary>
        internal int AwaitingPlayEnd => Volatile.Read(ref awaitingPlayEnd);

        /// <summary>How many download worker tasks are currently active, including cancelling ones.</summary>
        internal int Running
        {
            get
            {
                lock (gate) return jobs.Count(j => j.Run != null) + retiring.Count;
            }
        }

        internal bool IsBusy
        {
            get
            {
                lock (gate) return jobs.Any(j => j.State is DownloadState.Queued or DownloadState.Downloading or DownloadState.Installing);
            }
        }

        /// <summary>
        /// Adds a map at the end. One already in the queue is left there, unless it has finished or failed; one that failed while
        /// it was put into the library is tried again instead.
        /// </summary>
        public void Add(ListedMap map)
        {
            lock (gate)
            {
                if (disposed) return;
                bool ownsFiles = false;
                if (Find(map.Number) is { } earlier)
                {
                    if (earlier.State is not (DownloadState.Done or DownloadState.Failed)) return;
                    // Its file may already be in the library without a record, which only the same record knows to be its own.
                    // A new one would take that file for the player's.
                    if (earlier.State is DownloadState.Failed && earlier.Record.Importing)
                    {
                        Retry(map.Number);
                        return;
                    }
                    ownsFiles = earlier.OwnsFiles;
                    earlier.OwnsFiles = false;
                    jobs.Remove(earlier);
                }
                var record = new JobRecord
                {
                    Number = map.Number,
                    Version = map.Version,
                    Game = map.Game,
                    Title = map.Title,
                    Artist = map.Artist,
                    Hashes = map.Difficulties.Select(d => d.Hash).ToList(),
                    // Larger maps fail when their files are listed; until then the figure is only added up and shown.
                    TotalBytes = Math.Clamp(map.TotalBytes, 0, PackageArchive.MaxUnpackedBytes),
                    Order = NextOrder()
                };
                var job = new Job(record, new DownloadState.Queued()) { OwnsFiles = ownsFiles };
                jobs.Add(job);
                Save(job);
                Changed();
                Pump();
            }
        }

        /// <summary>Stops a download where it is; it frees its place. One being put into the library goes on.</summary>
        public void Pause(long number)
        {
            lock (gate)
            {
                if (Find(number) is not { State: DownloadState.Queued or DownloadState.Downloading or DownloadState.Waiting } job) return;
                job.State = new DownloadState.Paused();
                job.Record.Paused = true;
                job.Record.Failure = null;
                Stop(job);
                Save(job);
                Changed();
            }
        }

        public void Resume(long number)
        {
            lock (gate)
            {
                if (Find(number) is not { State: DownloadState.Paused } job) return;
                job.State = new DownloadState.Queued();
                job.Record.Paused = false;
                Save(job);
                Changed();
                Pump();
            }
        }

        /// <summary>Removes a download and what it has brought. A finished one is only taken off the list.</summary>
        public void Cancel(long number)
        {
            lock (gate)
            {
                if (Find(number) is not { } job) return;
                jobs.Remove(job);
                job.Cancelled = true;
                if (job.Run != null)
                {
                    retiring.Add(job);
                    Stop(job);
                }
                else if (!job.IsOver) worker.Post(() => DeleteOwned(job));
                Changed();
                Pump();
            }
        }

        /// <summary>
        /// Starts a failed download again, or ends the wait of one that waits for the connection, the server or a sign-in.
        /// </summary>
        public void Retry(long number)
        {
            lock (gate)
            {
                var job = Find(number);
                if (job != null) awaitingSignIn = false;
                // The player asks for the server to be tried again now, which also ends the others' wait for it; they hold
                // the places a download tried again needs.
                if (job != null && closedUntil > environment.Clock())
                {
                    closedUntil = default;
                    foreach (var waiting in jobs.Where(j => j.State is DownloadState.Waiting { Reason: WaitReason.Closed }))
                        waiting.Wake?.TrySetResult();
                }
                if (job?.State is DownloadState.Failed)
                {
                    job.State = new DownloadState.Queued();
                    job.Record.Failure = null;
                    Save(job);
                    Changed();
                    Pump();
                }
                else
                {
                    job?.Wake?.TrySetResult();
                    Pump();
                }
            }
        }

        /// <summary>
        /// Moves a download that waits or is paused by <paramref name="by"/> places among those that do, the first of which starts
        /// next; past an end it stops there. One that has started, finished or failed stays where it is, and so do the others of
        /// its kind. The next start of the game keeps the order.
        /// </summary>
        /// <returns>Whether it stands in another place now.</returns>
        public bool Move(long number, int by)
        {
            lock (gate)
            {
                if (disposed) return false;
                var line = new List<int>();
                int from = -1;
                for (int i = 0; i < jobs.Count; i++)
                {
                    if (jobs[i].State is not (DownloadState.Queued or DownloadState.Paused)) continue;
                    if (jobs[i].Record.Number == number) from = line.Count;
                    line.Add(i);
                }
                if (from < 0) return false;
                int to = (int)Math.Clamp((long)from + by, 0, line.Count - 1);
                if (to == from) return false;
                var job = jobs[line[from]];
                jobs.RemoveAt(line[from]);
                jobs.Insert(line[to], job);
                NumberAnew(line[to]);
                Changed();
                return true;
            }
        }

        /// <summary>Moves a download that waits or is paused before all others that do, so that it is the next to start.</summary>
        /// <returns>Whether it stands in another place now.</returns>
        public bool MoveFirst(long number) => Move(number, -int.MaxValue);

        public void PauseAll() => ForAll(Pause);

        public void ResumeAll() => ForAll(Resume);

        /// <summary>Removes every download that is not finished.</summary>
        public void CancelAll() => ForAll(Cancel, job => job.State is not DownloadState.Done);

        public void RetryAll() => ForAll(Retry);

        /// <summary>Takes the finished downloads off the list.</summary>
        public void ClearFinished()
        {
            lock (gate)
            {
                if (jobs.RemoveAll(j => j.State is DownloadState.Done) > 0) Changed();
            }
        }

        /// <summary>
        /// Takes up what an earlier run left, in the background, and begins. Called once the library is there, which the
        /// downloads are compared with.
        /// </summary>
        internal void Start(IReadOnlyList<BeatmapSet> sets)
        {
            library = sets;
            if (starting) return;
            starting = true;
            worker.Post(TakeUpLeftovers);
        }

        // Runs on the disk worker, before anything that is given to it later.
        private void TakeUpLeftovers()
        {
            var left = new List<Job>();
            try
            {
                store.LoadInstalled();
                foreach (var record in store.LoadJobs())
                {
                    // A failure that another try cannot mend leaves nothing to keep.
                    if (record.Failure is { } failure && !CanMend(failure))
                    {
                        store.Delete(record.Number);
                        continue;
                    }
                    // The game may have been updated since, so the server is asked again before it is called too old.
                    if (record.Failure == DownloadFailure.GameTooOld) record.Failure = null;
                    DownloadState state = record.Failure is { } reason ? new DownloadState.Failed(reason)
                        : record.Paused ? new DownloadState.Paused()
                        : new DownloadState.Queued();
                    left.Add(new Job(record, state) { Received = BytesOnDisk(record), OwnsFiles = true });
                }
            }
            finally
            {
                // Downloads begin even when the leftovers cannot all be read.
                lock (gate)
                {
                    var added = new List<Job>();
                    foreach (var job in left)
                    {
                        order = Math.Max(order, job.Record.Order);
                        if (Find(job.Record.Number) is { } existing)
                        {
                            existing.OwnsFiles = true;
                            if (KeepsRecord(existing)) Save(existing);
                        }
                        else added.Add(job);
                    }
                    if (added.Count > 0) jobs.InsertRange(0, added);
                    started = true;
                    Changed();
                    Pump();
                }
            }
        }

        /// <summary>Starts what waits for a sign-in once there has been one (each step of the game).</summary>
        internal void TakeSignIn()
        {
            if (!awaitingSignIn) return;
            lock (gate)
            {
                if (!awaitingSignIn || SignIns == refusedAt) return;
                awaitingSignIn = false;
                Changed();
                Pump();
            }
        }

        /// <summary>Gives the queue the sets of the library as they are now.</summary>
        internal void SetLibrary(IReadOnlyList<BeatmapSet> sets) => library = sets;

        /// <summary>Holds downloaded maps back from being put together and imported, while a play must not be disturbed.</summary>
        internal void HoldInstalls(bool hold)
        {
            // Asked at every step of the game, so nothing is locked while nothing changes.
            if (hold == holding) return;
            lock (gate)
            {
                holding = hold;
                if (hold) held ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                else
                {
                    held?.TrySetResult();
                    held = null;
                }
            }
        }

        /// <summary>Stops the work and keeps what it has, for the next start.</summary>
        public void Dispose()
        {
            Task[] running;
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
                foreach (var job in jobs.Concat(retiring)) Stop(job);
                running = jobs.Concat(retiring).Select(j => j.Run).OfType<Task>().ToArray();
            }
            if (!Task.WaitAll(running, StopTimeout) || !worker.Finish(StopTimeout))
                log($"[WARN] ERR_MAPS_STOP_TIMEOUT: a download was still working after {StopTimeout.TotalSeconds:F0} s");
        }

        private Job? Find(long number) => jobs.FirstOrDefault(j => j.Record.Number == number);

        // The work notices on a thread of its own: what it does next must not happen inside the caller's hold of the gate.
        private static void Stop(Job job) => _ = job.Cancel?.CancelAsync();

        private void Changed() => snapshot = null;

        private long NextOrder() => order = Math.Max(order + 1, environment.Clock().UtcTicks);

        // Gives the job at this place a number between its neighbours', by which the next start puts it there again. Those behind
        // it are only numbered anew where no number is left between them, so a move seldom writes more than one record.
        private void NumberAnew(int place)
        {
            for (int i = place; i < jobs.Count; i++)
            {
                long before = i > 0 ? jobs[i - 1].Record.Order : 0;
                if (i > place && jobs[i].Record.Order > before) return;
                long after = i == place && i + 1 < jobs.Count ? jobs[i + 1].Record.Order : long.MaxValue;
                jobs[i].Record.Order = after > before && after - before > 1 ? before + Math.Min(PlaceRoom, (after - before) / 2) : before + PlaceRoom;
                order = Math.Max(order, jobs[i].Record.Order);
                if (KeepsRecord(jobs[i])) Save(jobs[i]);
            }
        }

        // The record of one that is over is gone or on its way out, and a new one would bring the download back. That of one being
        // put into the library is written by that work alone, which takes the number from here. After a failure that another try
        // cannot mend nothing is kept, or the files are those of another window.
        private static bool KeepsRecord(Job job) => !job.IsOver && job.State is not DownloadState.Installing
            && (job.Record.Failure is not { } failure || CanMend(failure));

        private void ForAll(Action<long> action, Func<Job, bool>? which = null)
        {
            lock (gate)
            {
                foreach (long number in jobs.Where(j => which?.Invoke(j) ?? true).Select(j => j.Record.Number).ToList()) action(number);
            }
        }

        // Starts waiting downloads while a place is free. Called with the gate held.
        private void Pump()
        {
            if (!started || disposed || awaitingSignIn) return;
            int places = AtOnce - jobs.Count(j => j.Run != null) - retiring.Count;
            foreach (var job in jobs)
            {
                if (places <= 0) return;
                if (job.State is not DownloadState.Queued || job.Run != null || retiring.Any(r => r.Record.Number == job.Record.Number)) continue;
                var cancel = new CancellationTokenSource();
                job.Cancel = cancel;
                job.State = new DownloadState.Downloading();
                long signIns = SignIns;
                job.Run = Task.Run(() => RunAsync(job, signIns, cancel.Token));
                places--;
                Changed();
            }
        }

        private async Task RunAsync(Job job, long signIns, CancellationToken cancel)
        {
            try
            {
                var outcome = AlreadyThere(job.Record) ?? await BringAsync(job, cancel).ConfigureAwait(false);
                Task removed = Task.CompletedTask;
                lock (gate)
                {
                    // A download of the same map added after this one was cancelled keeps the folder.
                    long number = job.Record.Number;
                    if (Find(number) is var current && (current == null || current == job)) removed = DeleteAsync(job);
                    job.IsOver = true;
                }
                await removed.ConfigureAwait(false);
                lock (gate)
                {
                    job.State = new DownloadState.Done(outcome);
                    job.Received = job.Record.TotalBytes;
                    if (outcome == DownloadOutcome.Installed) installed++;
                    Changed();
                }
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                // Paused, cancelled or closing: whoever cancelled has set the state.
            }
            catch (SignInNeededException ex)
            {
                AwaitSignIn(job, signIns, cancel, ex.Message);
            }
            catch (DownloadFailedException ex)
            {
                await FailAsync(job, cancel, ex.Reason, ex.Message).ConfigureAwait(false);
            }
            catch (AnotherWindowException ex)
            {
                await FailAsync(job, cancel, DownloadFailure.UsedByAnotherWindow, ex.Message).ConfigureAwait(false);
            }
            catch (IOException ex)
            {
                await FailAsync(job, cancel, DownloadDisk.IsFull(ex) ? DownloadFailure.NoSpace : DownloadFailure.Unwritable, ex.Message)
                    .ConfigureAwait(false);
            }
            catch (UnauthorizedAccessException ex)
            {
                await FailAsync(job, cancel, DownloadFailure.Unwritable, ex.Message).ConfigureAwait(false);
            }
            // The boundary of the worker: a download that ended some other way must not stand as running for good.
            catch (Exception ex)
            {
                await FailAsync(job, cancel, DownloadFailure.NotImportable, $"{ex.GetType().Name}: {ex.Message}").ConfigureAwait(false);
            }
            finally
            {
                lock (gate)
                {
                    job.Run = null;
                    job.Wake = null;
                    job.Cancel = null;
                    if (retiring.Remove(job)) worker.Post(() => ReleaseOrHandOff(job));
                    Pump();
                }
            }
        }

        // Back to its place in the line, with what it has brought. Nothing of its record changes, so a later start takes it up too.
        private void AwaitSignIn(Job job, long signIns, CancellationToken cancel, string detail)
        {
            lock (gate)
            {
                if (cancel.IsCancellationRequested) return;
                log($"[INFO] ERR_MAPS_SIGN_IN_NEEDED: map {job.Record.Number} waits for a sign-in: {detail.ReplaceLineEndings(" ")}");
                job.State = new DownloadState.Queued();
                refusedAt = signIns;
                // A sign-in since the download began has not been tried yet.
                awaitingSignIn = SignIns == signIns;
                Changed();
            }
        }

        // The failure shows once the record of it is written, or what is of no use is removed.
        private async Task FailAsync(Job job, CancellationToken cancel, DownloadFailure reason, string detail)
        {
            log($"[WARN] ERR_MAPS_DOWNLOAD_FAILED: map {job.Record.Number}: {reason}: {detail.ReplaceLineEndings(" ")}");
            Task written;
            lock (gate)
            {
                if (cancel.IsCancellationRequested) return;
                if (reason == DownloadFailure.UsedByAnotherWindow)
                {
                    // The files are the other window's: nothing of them is written or removed.
                    job.Record.Failure = reason;
                    written = Task.CompletedTask;
                }
                else if (CanMend(reason))
                {
                    job.Record.Failure = reason;
                    written = SaveAsync(job);
                }
                else
                {
                    // What was brought is of no use: another try starts from nothing, and the next start knows nothing of it.
                    job.Record.Failure = reason;
                    job.Record.Importing = false;
                    job.Record.Files.Clear();
                    job.Received = 0;
                    written = DeleteAsync(job);
                }
            }
            try
            {
                await written.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log($"[WARN] ERR_MAPS_JOB_UNSAVED: map {job.Record.Number}: {ex.Message}");
            }
            lock (gate)
            {
                if (cancel.IsCancellationRequested) return;
                job.State = new DownloadState.Failed(reason);
                Changed();
            }
        }

        // Whether another try can go on with the files that are here.
        private static bool CanMend(DownloadFailure reason) => reason is DownloadFailure.Connection or DownloadFailure.Closed
            or DownloadFailure.NoSpace or DownloadFailure.Unwritable or DownloadFailure.DailyLimit or DownloadFailure.GameTooOld;

        // What can be told before anything is downloaded.
        private DownloadOutcome? AlreadyThere(JobRecord record)
        {
            if (record.Importing) return null;
            if (store.Installed(record.Number) is { } earlier && File.Exists(store.PathOf(earlier)))
            {
                if (!store.IsUnchanged(earlier)) return DownloadOutcome.KeptPlayerCopy;
                // A list page from before a newer version was downloaded still names the earlier one.
                return earlier.Version >= record.Version ? DownloadOutcome.AlreadyPresent : null;
            }
            if (record.Hashes.Count == 0) return null;
            var here = library.SelectMany(s => s.Difficulties).Select(d => d.ChartHash).ToHashSet(StringComparer.Ordinal);
            return record.Hashes.All(here.Contains) ? DownloadOutcome.AlreadyPresent : null;
        }

        private async Task<DownloadOutcome> BringAsync(Job job, CancellationToken cancel)
        {
            var record = job.Record;
            cancel.ThrowIfCancellationRequested();
            // After whatever the worker was given before, such as the removal of a cancelled download of this map.
            await worker.Run(() =>
            {
                cancel.ThrowIfCancellationRequested();
                store.Prepare(record.Number);
                store.ClearOtherVersions(record.Number, record.Version);
                lock (gate)
                {
                    if (!cancel.IsCancellationRequested) job.OwnsFiles = true;
                }
            }).ConfigureAwait(false);
            cancel.ThrowIfCancellationRequested();
            // Asked again: a window that got the lock only now has read the list anew, with what the other one installed.
            if (AlreadyThere(record) is { } there) return there;
            if (!installer.IsAssembled(record))
            {
                var fetch = new MapFetch(server, disk, environment, new Host(this, job, cancel),
                    store.FilesFolder(record.Number), record.Number, record.Version);
                await fetch.RunAsync(cancel).ConfigureAwait(false);
            }

            SetState(job, cancel, new DownloadState.Installing());
            while (true)
            {
                await WaitWhileHeldAsync(cancel).ConfigureAwait(false);
                Interlocked.Increment(ref awaitingTurn);
                try
                {
                    await installing.WaitAsync(cancel).ConfigureAwait(false);
                }
                finally
                {
                    Interlocked.Decrement(ref awaitingTurn);
                }

                // A play may have started while this one waited for its turn, or while it was put together: then the turn is
                // given up and asked for again once the play is over.
                try
                {
                    if (holding) continue;
                    if (!installer.IsAssembled(record) && !installer.Assemble(record, () => holding, cancel)) continue;
                    if (holding) continue;
                    cancel.ThrowIfCancellationRequested();
                    return installer.Import(record, library);
                }
                finally
                {
                    installing.Release();
                }
            }
        }

        private async Task WaitWhileHeldAsync(CancellationToken cancel)
        {
            while (true)
            {
                Task? wait;
                lock (gate) wait = held?.Task;
                if (wait == null) return;
                Interlocked.Increment(ref awaitingPlayEnd);
                try
                {
                    await wait.WaitAsync(cancel).ConfigureAwait(false);
                }
                finally
                {
                    Interlocked.Decrement(ref awaitingPlayEnd);
                }
            }
        }

        private void SetState(Job job, CancellationToken cancel, DownloadState state)
        {
            lock (gate)
            {
                cancel.ThrowIfCancellationRequested();
                job.State = state;
                Changed();
            }
        }

        // Takes the record as it is now, to be written in the background. A download whose record cannot be written goes on;
        // only a start after this one would not know of it.
        private void Save(Job job)
        {
            long number = job.Record.Number;
            string text = DownloadStore.Text(job.Record);
            worker.Post(() => WriteRecord(job, number, text));
        }

        private Task SaveAsync(Job job)
        {
            long number = job.Record.Number;
            string text = DownloadStore.Text(job.Record);
            return worker.Run(() => WriteRecord(job, number, text));
        }

        // Writes the record on the disk worker, creating a new folder only when no other window left one there.
        private void WriteRecord(Job job, long number, string text)
        {
            bool owned;
            lock (gate)
            {
                if (job.Cancelled) return;
                owned = job.OwnsFiles;
            }
            if (owned) store.Save(number, text);
            else if (store.SaveNew(number, text))
            {
                lock (gate) job.OwnsFiles = true;
            }
        }

        private Task DeleteAsync(Job job) => worker.Run(() => DeleteOwned(job));

        // Removes the folder only when this window created or prepared it, leaving another window's files untouched.
        private void DeleteOwned(Job job)
        {
            bool owned;
            lock (gate) owned = job.OwnsFiles;
            if (!owned) return;
            store.Delete(job.Record.Number);
            lock (gate) job.OwnsFiles = false;
        }

        // Runs on the disk worker when a cancelled job ends: hands ownership to a replacement job for the same map,
        // or removes the staging folder if none replaced it.
        private void ReleaseOrHandOff(Job retired)
        {
            Job? replacement = null;
            string? text = null;
            lock (gate)
            {
                if (!retired.OwnsFiles) return;
                retired.OwnsFiles = false;
                if (Find(retired.Record.Number) is { } current && current != retired)
                {
                    current.OwnsFiles = true;
                    if (KeepsRecord(current)) text = DownloadStore.Text(current.Record);
                    replacement = current;
                }
            }
            if (replacement == null) store.Delete(retired.Record.Number);
            else if (text != null) store.Save(retired.Record.Number, text);
        }

        private long BytesOnDisk(JobRecord record)
        {
            var folder = new DirectoryInfo(store.FilesFolder(record.Number));
            if (!folder.Exists) return 0;
            var sizes = folder.EnumerateFiles()
                .Where(f => f.Extension != ".tag")
                .GroupBy(f => Path.GetFileNameWithoutExtension(f.Name), StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Max(f => f.Length), StringComparer.Ordinal);
            return record.Files.Sum(f => sizes.TryGetValue(f.Sha256, out long length) ? Math.Min(length, f.Bytes) : 0);
        }

        private sealed class Job
        {
            public Job(JobRecord record, DownloadState state)
            {
                Record = record;
                State = state;
            }

            private MapDownload? item;

            public JobRecord Record { get; }

            // As it is shown; the same object for as long as nothing of it changes, so that a reader can tell.
            public MapDownload Item()
            {
                if (item is { } made && made.ReceivedBytes == Received && made.TotalBytes == Record.TotalBytes && made.State == State)
                    return made;
                return item = new MapDownload(Record.Number, Record.Version, Record.Title, Record.Artist, State, Received, Record.TotalBytes);
            }

            public DownloadState State { get; set; }
            public long Received { get; set; }
            /// <summary>Set once the map is in the library, a little before <see cref="State"/> says so.</summary>
            public bool IsOver { get; set; }

            /// <summary>Set once this window loaded, created, or prepared the download's staging folder.</summary>
            public bool OwnsFiles { get; set; }

            /// <summary>Set when the download is cancelled so queued saves stop writing its record.</summary>
            public bool Cancelled { get; set; }

            public Task? Run { get; set; }
            public CancellationTokenSource? Cancel { get; set; }

            /// <summary>Set while the download waits and the wait may be cut short.</summary>
            public TaskCompletionSource? Wake { get; set; }
        }

        private sealed class Host : IFetchHost
        {
            private readonly DownloadQueue queue;
            private readonly Job job;
            private readonly CancellationToken run;

            public Host(DownloadQueue queue, Job job, CancellationToken run)
            {
                this.queue = queue;
                this.job = job;
                this.run = run;
            }

            public long ReservedBytes
            {
                get
                {
                    lock (queue.gate)
                    {
                        return queue.jobs.Where(j => j != job && j.Run != null && j.Record.Order < job.Record.Order)
                            .Sum(j => Math.Max(0, j.Record.TotalBytes - j.Received) + j.Record.TotalBytes);
                    }
                }
            }

            public TimeSpan? ClosedFor
            {
                get
                {
                    lock (queue.gate)
                    {
                        var rest = queue.closedUntil - queue.environment.Clock();
                        return rest > TimeSpan.Zero ? rest : null;
                    }
                }
            }

            public bool Close()
            {
                lock (queue.gate)
                {
                    var now = queue.environment.Clock();
                    if (queue.closedUntil > now) return false;
                    queue.closedUntil = now + ClosedPause;
                    return true;
                }
            }

            public void Progress(long received)
            {
                lock (queue.gate)
                {
                    job.Received = received;
                    queue.Changed();
                }
            }

            public void Listed(List<JobFile> files, long totalBytes)
            {
                lock (queue.gate)
                {
                    run.ThrowIfCancellationRequested();
                    job.Record.Files = files;
                    job.Record.TotalBytes = totalBytes;
                    queue.Save(job);
                    queue.Changed();
                }
            }

            public async Task WaitAsync(WaitReason reason, TimeSpan duration, CancellationToken cancel)
            {
                var wake = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                lock (queue.gate)
                {
                    cancel.ThrowIfCancellationRequested();
                    job.Wake = reason == WaitReason.TooManyRequests ? null : wake;
                    job.State = new DownloadState.Waiting(reason, queue.environment.Clock() + duration);
                    queue.Changed();
                }
                using (var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel))
                {
                    await Task.WhenAny(queue.environment.Delay(duration, stop.Token), wake.Task).ConfigureAwait(false);
                    stop.Cancel();
                }
                queue.SetState(job, cancel, new DownloadState.Downloading());
                lock (queue.gate) job.Wake = null;
            }
        }
    }
}
