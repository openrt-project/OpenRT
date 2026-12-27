using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace OpenRT.MapDownloads
{
    /// <summary>
    /// The cover pictures of listed maps, as files a screen can draw. Only the pictures asked for now are fetched,
    /// <see cref="AtOnce"/> at a time, and the folder stays below its budget, the longest unused picture going first; the
    /// pictures in view stay even when they alone pass it. A picture the server did not give for a passing reason is asked
    /// for again after <see cref="AgainAfterMs"/>. Every member is called on the update thread; the disk and the server are
    /// reached on workers only.
    /// </summary>
    public sealed class CoverCache : IDisposable
    {
        public const int AtOnce = 4;
        public const long DefaultBudgetBytes = 64L * 1024 * 1024;
        public const long AgainAfterMs = 10_000;

        private const int HashLength = 64;
        private const string Unfinished = ".tmp";
        private static readonly TimeSpan LeftBehindAfter = TimeSpan.FromDays(1);

        private readonly IMapServer server;
        private readonly string folder;
        private readonly long budget;
        private readonly Action<string> log;
        private readonly Func<long> clock;
        private readonly CancellationTokenSource closing = new();

        // What the update thread knows: the files that are there, those on their way and those that did not come.
        private readonly Dictionary<string, string> ready = new(StringComparer.Ordinal);
        private readonly HashSet<string> fetching = new(StringComparer.Ordinal);
        private readonly HashSet<string> failed = new(StringComparer.Ordinal);
        private readonly Queue<string> waiting = new();
        private readonly HashSet<string> wanted = new(StringComparer.Ordinal);
        private readonly ConcurrentQueue<(string Hash, string? Path, string[] Removed, MapFailure? Passing)> done = new();
        // The failed pictures to be asked for again, when that is, and until when the server asked for none.
        private readonly List<string> again = new();
        private long againAt;
        private long quietUntil;
        // How many sign-ins there had been when the failures were last forgotten.
        private long signIns;
        // The pictures in view, for the workers, which remove none of them. Never changed once it is here.
        private volatile IReadOnlySet<string> inView = new HashSet<string>();

        // Held by the workers while they count and remove files.
        private readonly object trimming = new();
        private long? total;
        private bool disposed;

        /// <param name="nowMs">A clock in milliseconds, which the waits run on.</param>
        public CoverCache(IMapServer server, string folder, Action<string> log, long budgetBytes = DefaultBudgetBytes,
            Func<long>? nowMs = null)
        {
            this.server = server;
            this.folder = folder;
            this.log = log;
            budget = budgetBytes;
            clock = nowMs ?? (() => Environment.TickCount64);
        }

        /// <summary>Counts the pictures that have arrived or may be asked for again, for a screen to notice.</summary>
        public int Version { get; private set; }

        /// <summary>How many pictures are being fetched now.</summary>
        public int Running => fetching.Count;

        /// <summary>The file of the picture with this hash; null while it is not there.</summary>
        public string? PathOf(string? hash) => hash != null && ready.TryGetValue(hash, out var path) ? path : null;

        /// <summary>Whether the picture may still arrive.</summary>
        public bool IsPending(string? hash) => hash != null && !ready.ContainsKey(hash) && !failed.Contains(hash);

        /// <summary>Forgets what failed, so that the next look at a picture tries again.</summary>
        public void ForgetFailures()
        {
            failed.Clear();
            again.Clear();
        }

        /// <summary>The pictures in view. Those asked for before and no longer in view are not fetched.</summary>
        public void Want(IReadOnlyList<string> hashes)
        {
            inView = new HashSet<string>(hashes, StringComparer.Ordinal);
            waiting.Clear();
            wanted.Clear();
            for (int i = 0; i < hashes.Count; i++)
            {
                string hash = hashes[i];
                if (ready.ContainsKey(hash) || failed.Contains(hash) || fetching.Contains(hash) || !wanted.Add(hash)) continue;
                waiting.Enqueue(hash);
            }
        }

        /// <summary>Takes what has arrived and starts the fetches there is room for (each tick).</summary>
        public void Update()
        {
            long now = clock();
            // What was refused for want of a sign-in may come after one.
            if (server.SignIns != signIns)
            {
                signIns = server.SignIns;
                ForgetFailures();
                Version++;
            }
            while (done.TryDequeue(out var result))
            {
                fetching.Remove(result.Hash);
                foreach (string removed in result.Removed) ready.Remove(removed);
                if (result.Path != null) ready[result.Hash] = result.Path;
                else failed.Add(result.Hash);
                if (result.Passing is { } passing)
                {
                    if (again.Count == 0) againAt = now + AgainAfterMs;
                    again.Add(result.Hash);
                    if (passing.Fault == MapFault.TooManyRequests)
                        quietUntil = Math.Max(quietUntil, now + Math.Max(AgainAfterMs, (long)(passing.RetryAfter?.TotalMilliseconds ?? 0)));
                }
                Version++;
            }
            if (now < quietUntil) return;
            if (again.Count > 0 && now >= againAt)
            {
                foreach (string hash in again) failed.Remove(hash);
                again.Clear();
                Version++;
            }
            while (!disposed && fetching.Count < AtOnce && waiting.Count > 0)
            {
                string hash = waiting.Dequeue();
                if (ready.ContainsKey(hash) || !fetching.Add(hash)) continue;
                Start(hash);
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            closing.Cancel();
        }

        // Apart from Update, so that the ticks which start nothing do not allocate what the worker's lambda captures.
        private void Start(string hash)
        {
            var cancel = closing.Token;
            _ = Task.Run(async () =>
            {
                string? path = null;
                var removed = Array.Empty<string>();
                MapFailure? passing = null;
                try
                {
                    (path, removed, passing) = await FetchAsync(hash, cancel).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // The game is closing.
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    log($"[WARN] ERR_MAPS_COVER_UNSAVED: {ex.GetType().Name}");
                }
                // The boundary of the worker: a picture that failed some other way must not stand as on its way for good.
                catch (Exception ex)
                {
                    log($"[WARN] ERR_MAPS_COVER_FAILED: {ex.GetType().Name}: {ex.Message}");
                }
                done.Enqueue((hash, path, removed, passing));
            }, CancellationToken.None);
        }

        private async Task<(string? Path, string[] Removed, MapFailure? Passing)> FetchAsync(string hash, CancellationToken cancel)
        {
            // The name of the file is the hash, so nothing else of the server's answer reaches the disk.
            if (!MapJson.IsHash(hash)) return (null, Array.Empty<string>(), null);
            string path = System.IO.Path.Combine(folder, hash);
            if (File.Exists(path))
            {
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
                return (path, Array.Empty<string>(), null);
            }

            var answer = await server.PictureAsync(hash, cancel).ConfigureAwait(false);
            if (answer is not MapAnswer<byte[]>.Ok { Value: var bytes })
            {
                if (answer is not MapAnswer<byte[]>.Failed { Failure: var failure }) return (null, Array.Empty<string>(), null);
                log($"[WARN] {failure.Code}: a cover picture");
                // These can end by themselves; a picture that is not there, or is damaged, stays so.
                bool passing = failure.Fault is MapFault.Offline or MapFault.Unreachable or MapFault.Closed or MapFault.TooManyRequests;
                return (null, Array.Empty<string>(), passing ? failure : null);
            }

            Directory.CreateDirectory(folder);
            string temporary = path + Unfinished;
            await File.WriteAllBytesAsync(temporary, bytes, cancel).ConfigureAwait(false);
            File.Move(temporary, path, overwrite: true);
            try
            {
                return (path, Trim(bytes.Length, hash), null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The picture is there all the same.
                log($"[WARN] ERR_MAPS_COVER_UNTRIMMED: {ex.GetType().Name}");
                return (path, Array.Empty<string>(), null);
            }
        }

        // Removes the longest unused pictures once the folder has passed its budget; returns their hashes.
        private string[] Trim(long added, string keep)
        {
            lock (trimming)
            {
                if (total is long known && known + added <= budget)
                {
                    total = known + added;
                    return Array.Empty<string>();
                }

                var files = new List<(FileInfo File, long Length, DateTime Used)>();
                long sum = 0;
                foreach (var file in new DirectoryInfo(folder).EnumerateFiles())
                {
                    try
                    {
                        if (file.Name.Length != HashLength)
                        {
                            // A file another worker is still writing is renamed at any moment, and counts once it is a
                            // picture. An old one was left by a game that ended while it wrote.
                            if (file.Name.EndsWith(Unfinished, StringComparison.Ordinal)
                                && DateTime.UtcNow - file.LastWriteTimeUtc > LeftBehindAfter)
                                file.Delete();
                            continue;
                        }
                        files.Add((file, file.Length, file.LastWriteTimeUtc));
                        sum += files[^1].Length;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        log($"[WARN] ERR_MAPS_COVER_UNTRIMMED: {ex.GetType().Name}");
                    }
                }
                var removed = new List<string>();
                if (sum > budget)
                {
                    var shown = inView;
                    // Down to three quarters, so that the folder is not read again for every picture after this one.
                    foreach (var (file, length, _) in files.OrderBy(f => f.Used))
                    {
                        if (sum <= budget / 4 * 3) break;
                        if (file.Name == keep || shown.Contains(file.Name)) continue;
                        try
                        {
                            file.Delete();
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            // Open elsewhere: the next oldest goes instead.
                            log($"[WARN] ERR_MAPS_COVER_UNTRIMMED: {ex.GetType().Name}");
                            continue;
                        }
                        sum -= length;
                        removed.Add(file.Name);
                    }
                }
                total = sum;
                return removed.ToArray();
            }
        }
    }
}
