using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using OpenRT.Formats;

namespace OpenRT.MapDownloads
{
    /// <summary>The clock and the patience of the downloads.</summary>
    /// <param name="Clock">The time now.</param>
    /// <param name="Delay">Waits; cancelled with the token.</param>
    /// <param name="Stall">How long a file may bring nothing before the connection counts as broken.</param>
    /// <param name="NetworkAvailable">Whether the computer is connected to a network.</param>
    /// <param name="Windows">Whether the files of a map end up on Windows, which takes fewer characters in a name.</param>
    internal sealed record DownloadEnvironment(
        Func<DateTimeOffset> Clock,
        Func<TimeSpan, CancellationToken, Task> Delay,
        TimeSpan Stall,
        Func<bool> NetworkAvailable,
        bool Windows)
    {
        public static DownloadEnvironment System { get; } = new(
            () => DateTimeOffset.UtcNow, Task.Delay, TimeSpan.FromSeconds(30), MapServerClient.SystemHasNetwork, OperatingSystem.IsWindows());
    }

    /// <summary>A download that cannot go on.</summary>
    internal sealed class DownloadFailedException : Exception
    {
        public DownloadFailedException(DownloadFailure reason, string message)
            : base(message) => Reason = reason;

        public DownloadFailure Reason { get; }
    }

    /// <summary>A download that cannot go on until the player signs in.</summary>
    internal sealed class SignInNeededException : Exception
    {
        public SignInNeededException(string message)
            : base(message)
        {
        }
    }

    /// <summary>What a fetch tells the queue, and asks of it.</summary>
    internal interface IFetchHost
    {
        /// <summary>Shows the download as waiting for <paramref name="duration"/>, or until the player asks to try at once.</summary>
        Task WaitAsync(WaitReason reason, TimeSpan duration, CancellationToken cancel);

        void Progress(long received);

        /// <summary>Takes note of the files the server named, so that a later start knows them.</summary>
        void Listed(List<JobFile> files, long totalBytes);

        /// <summary>The bytes that downloads started earlier still have to write.</summary>
        long ReservedBytes { get; }

        /// <summary>How long the server is still taken to be closed; null when it is not.</summary>
        TimeSpan? ClosedFor { get; }

        /// <summary>
        /// Takes the server to be closed for a while. True for the download that did so, which fails; false while it is taken
        /// to be closed already, and then the download waits.
        /// </summary>
        bool Close();
    }

    /// <summary>
    /// Brings the files of one map into its folder. A file is written to <c>&lt;sha256&gt;.part</c>, continued after a break with
    /// <c>Range</c> and <c>If-Range</c>, and gets the name <c>&lt;sha256&gt;</c> only once its size and SHA-256 are right.
    /// </summary>
    internal sealed class MapFetch
    {
        /// <summary>The space that is left free beside what a download needs.</summary>
        public const long SpareBytes = 64 * 1024 * 1024;

        /// <summary>The most files of one map.</summary>
        public const int MaxFiles = 10_000;

        private const int BufferBytes = 64 * 1024;
        private const long SpaceCheckEvery = 8 * 1024 * 1024;

        // A connection that trickles is broken too: within one stall time it has to bring this much.
        private const long StallBytes = 16 * 1024;

        private const int MaxBreaks = 5;
        private const int MaxClosed = 3;
        private const int MaxDamaged = 2;
        private const int MaxRestarts = 5;
        private static readonly TimeSpan LongestBackoff = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan ShortestLifetime = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan RenewBefore = TimeSpan.FromSeconds(10);

        private readonly IMapServer server;
        private readonly IDownloadDisk disk;
        private readonly DownloadEnvironment environment;
        private readonly IFetchHost host;
        private readonly string folder;
        private readonly long number;
        private readonly long version;

        // The files of the version, and how many names each content has.
        private List<JobFile> files = new();
        private Dictionary<string, (long Bytes, int Names)> contents = new(StringComparer.Ordinal);
        private Dictionary<string, Uri> addresses = new(StringComparer.Ordinal);
        private DateTimeOffset? renewAt;
        private long total;
        private long received;
        private int breaks;
        private int closed;

        public MapFetch(IMapServer server, IDownloadDisk disk, DownloadEnvironment environment, IFetchHost host,
            string folder, long number, long version)
        {
            this.server = server;
            this.disk = disk;
            this.environment = environment;
            this.host = host;
            this.folder = folder;
            this.number = number;
            this.version = version;
        }

        /// <exception cref="DownloadFailedException">The download cannot go on.</exception>
        /// <exception cref="SignInNeededException">The server gives the files to a signed-in player only.</exception>
        /// <exception cref="OperationCanceledException"><paramref name="cancel"/> was cancelled.</exception>
        public async Task RunAsync(CancellationToken cancel)
        {
            await WaitWhileClosedAsync(cancel).ConfigureAwait(false);
            var list = await ListAsync(cancel).ConfigureAwait(false);
            Adopt(list);
            host.Listed(files, total);
            RemoveUnlisted();
            received = contents.Sum(c => Here(c.Key, c.Value.Bytes) * c.Value.Names);
            host.Progress(received);
            CheckSpace();

            foreach (var (sha, content) in contents.ToList())
                await FileAsync(sha, content.Bytes, content.Names, cancel).ConfigureAwait(false);
        }

        private string Final(string sha) => Path.Combine(folder, sha);

        private string Part(string sha) => Path.Combine(folder, sha + ".part");

        private string Tag(string sha) => Path.Combine(folder, sha + ".tag");

        // The bytes of a content that are on disk.
        private long Here(string sha, long bytes)
        {
            var finished = new FileInfo(Final(sha));
            if (finished.Exists && finished.Length == bytes) return bytes;
            var part = new FileInfo(Part(sha));
            return part.Exists && part.LinkTarget == null && part.Length <= bytes ? part.Length : 0;
        }

        private async Task FileAsync(string sha, long bytes, int names, CancellationToken cancel)
        {
            var finished = new FileInfo(Final(sha));
            if (finished.Exists && finished.LinkTarget == null && finished.Length == bytes) return;

            int damaged = 0, restarts = 0;
            // New addresses are asked for once when one is refused, and again only after bytes have arrived.
            bool renewed = false;
            while (true)
            {
                cancel.ThrowIfCancellationRequested();
                if (renewAt is { } at && environment.Clock() >= at) await RenewAsync(cancel).ConfigureAwait(false);

                var part = new FileInfo(Part(sha));
                if (part.LinkTarget != null || (part.Exists && part.Length > bytes)) part.Delete();
                part.Refresh();
                long from = part.Exists ? part.Length : 0;

                if (bytes == 0)
                {
                    using (disk.Append(part.FullName))
                    {
                    }
                }
                else if (from < bytes)
                {
                    string? tag = from > 0 && File.Exists(Tag(sha)) ? await File.ReadAllTextAsync(Tag(sha), cancel).ConfigureAwait(false) : null;
                    var answer = await server.OpenFileAsync(addresses[sha], from, tag, cancel).ConfigureAwait(false);
                    if (answer is MapAnswer<MapContent>.Failed { Failure: var failure })
                    {
                        if (failure.Fault is MapFault.Refused or MapFault.NotFound or MapFault.Gone)
                        {
                            if (renewed)
                            {
                                if (failure.Code != "ERR_MAPS_FORBIDDEN") throw Lost(failure);
                                // New addresses refused too: the files cannot be had for now.
                                if (host.Close()) throw new DownloadFailedException(DownloadFailure.Closed, $"{failure.Code}: {failure.Detail}");
                                await WaitWhileClosedAsync(cancel).ConfigureAwait(false);
                            }
                            renewed = true;
                            await RenewAsync(cancel).ConfigureAwait(false);
                        }
                        else if (failure.Code == "ERR_MAPS_RANGE")
                        {
                            Discard(sha, names);
                            Damaged(ref damaged, failure.Detail);
                        }
                        else await AfterAsync(failure, cancel).ConfigureAwait(false);
                        continue;
                    }

                    using var content = ((MapAnswer<MapContent>.Ok)answer).Value;
                    if (content.From != from)
                    {
                        // The whole file again, because it changed or the server takes no range.
                        Discard(sha, names);
                        if (content.From != 0)
                        {
                            Damaged(ref damaged, "the server sent another part than the one asked for");
                            continue;
                        }
                        // A server that never continues a file, on a line that keeps breaking, would load it for ever.
                        if (++restarts > MaxRestarts)
                            throw new DownloadFailedException(DownloadFailure.Connection, "the file was started again too often");
                        from = 0;
                    }
                    if (content.Length is { } length && length != bytes - from)
                    {
                        Discard(sha, names);
                        Damaged(ref damaged, $"the server holds {from + length} bytes where {bytes} were listed");
                        continue;
                    }
                    if (content.Tag != null) await File.WriteAllTextAsync(Tag(sha), content.Tag, cancel).ConfigureAwait(false);

                    var (written, broke) = await CopyAsync(content.Content, sha, bytes - from, names, cancel).ConfigureAwait(false);
                    if (written > 0)
                    {
                        breaks = 0;
                        closed = 0;
                        renewed = false;
                    }
                    if (written > bytes - from)
                    {
                        Discard(sha, names);
                        Damaged(ref damaged, "the server sent more than the listed size");
                        continue;
                    }
                    if (from + written < bytes)
                    {
                        await AfterAsync(broke ?? new MapFailure(MapFault.Unreachable, "ERR_MAPS_ENDED_EARLY", "the file ended early"), cancel).ConfigureAwait(false);
                        continue;
                    }
                }

                string hash = await HashAsync(part.FullName, cancel).ConfigureAwait(false);
                if (hash != sha)
                {
                    Discard(sha, names);
                    Damaged(ref damaged, "the content does not have the listed SHA-256");
                    continue;
                }
                Storage.FileReplacement.Move(part.FullName, Final(sha), overwrite: true);
                File.Delete(Tag(sha));
                return;
            }
        }

        // Writes what arrives to the part file. Returns how much was taken, one more than allowed for a file that is too
        // long, and why the reading stopped when the connection broke.
        private async Task<(long Written, MapFailure? Broke)> CopyAsync(Stream source, string sha, long allowed, int names, CancellationToken cancel)
        {
            long written = 0, checkAt = SpaceCheckEvery, windowStart = 0;
            var window = environment.Clock();
            var buffer = new byte[BufferBytes];
            using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            using var target = Writing(() => disk.Append(Part(sha)));
            while (true)
            {
                int read;
                try
                {
                    stall.CancelAfter(environment.Stall);
                    read = await source.ReadAsync(buffer, stall.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
                {
                    return (written, new MapFailure(MapFault.Unreachable, "ERR_MAPS_STALLED", "nothing arrived in time"));
                }
                catch (Exception ex) when (ex is IOException or HttpRequestException)
                {
                    cancel.ThrowIfCancellationRequested();
                    return (written, MapServerClient.FailureOf(ex, environment.NetworkAvailable));
                }
                if (read == 0) break;
                cancel.ThrowIfCancellationRequested();
                if (written + read > allowed) return (allowed + 1, null);

                Writing(() =>
                {
                    target.Write(buffer, 0, read);
                    return true;
                });
                written += read;
                received += (long)read * names;
                host.Progress(received);

                if (written >= checkAt)
                {
                    checkAt = written + SpaceCheckEvery;
                    CheckSpace();
                }
                if (environment.Clock() - window >= environment.Stall)
                {
                    if (written - windowStart < StallBytes)
                        return (written, new MapFailure(MapFault.Unreachable, "ERR_MAPS_STALLED", "too little arrived in time"));
                    windowStart = written;
                    window = environment.Clock();
                }
            }
            Writing(() =>
            {
                target.Flush();
                return true;
            });
            return (written, null);
        }

        private T Writing<T>(Func<T> write)
        {
            try
            {
                return write();
            }
            catch (IOException ex)
            {
                bool full = DownloadDisk.IsFull(ex) || disk.FreeBytes(folder) < SpareBytes;
                throw new DownloadFailedException(full ? DownloadFailure.NoSpace : DownloadFailure.Unwritable, ex.Message);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new DownloadFailedException(DownloadFailure.Unwritable, ex.Message);
            }
        }

        // Room is needed for what is still to download and, beside the files, for the archive made of all of them. The files
        // are gone before the import copies the archive, so that copy takes their place.
        private void CheckSpace()
        {
            long needed = total - received + total + SpareBytes + host.ReservedBytes;
            if (disk.FreeBytes(folder) is { } free && free < needed)
                throw new DownloadFailedException(DownloadFailure.NoSpace, $"{needed} bytes are needed and {free} are free");
        }

        private static async Task<string> HashAsync(string path, CancellationToken cancel)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancel).ConfigureAwait(false));
        }

        private void Discard(string sha, int names)
        {
            var part = new FileInfo(Part(sha));
            long counted = part.Exists ? part.Length : 0;
            part.Delete();
            File.Delete(Tag(sha));
            received = Math.Max(0, received - counted * names);
            host.Progress(received);
        }

        private static void Damaged(ref int damaged, string why)
        {
            if (++damaged >= MaxDamaged) throw new DownloadFailedException(DownloadFailure.Damaged, why);
        }

        private async Task WaitWhileClosedAsync(CancellationToken cancel)
        {
            while (host.ClosedFor is { } rest)
                await host.WaitAsync(WaitReason.Closed, rest, cancel).ConfigureAwait(false);
        }

        private async Task<MapFileList> ListAsync(CancellationToken cancel)
        {
            while (true)
            {
                var answer = await server.FilesAsync(number, version, cancel).ConfigureAwait(false);
                if (answer is MapAnswer<MapFileList>.Ok { Value: var list })
                {
                    Check(list);
                    return list;
                }
                var failure = ((MapAnswer<MapFileList>.Failed)answer).Failure;
                if (failure.Fault is MapFault.Refused or MapFault.NotFound or MapFault.Gone or MapFault.Unreadable) throw Lost(failure);
                await AfterAsync(failure, cancel).ConfigureAwait(false);
            }
        }

        private async Task RenewAsync(CancellationToken cancel)
        {
            var list = await ListAsync(cancel).ConfigureAwait(false);
            var before = files;
            Adopt(list);
            if (!before.Select(f => (f.Name, f.Bytes, f.Sha256)).SequenceEqual(files.Select(f => (f.Name, f.Bytes, f.Sha256))))
                throw new DownloadFailedException(DownloadFailure.Unreadable, "one version of a map was listed with other files");
        }

        private void Check(MapFileList list)
        {
            if (list.Map != number || list.Version != version || list.Files.Count == 0 && !list.HasPacks)
                throw new DownloadFailedException(DownloadFailure.Unreadable, "the list is not the one of this version");
            if (list.HasPacks) throw new DownloadFailedException(DownloadFailure.NeedsNewerVersion, "the map holds its files in packs");
            if (!MapInstaller.Reads(list.Game))
                throw new DownloadFailedException(DownloadFailure.UnsupportedGame, $"maps of the game '{list.Game}' cannot be put together");
            if (list.Files.Count > MaxFiles) throw new DownloadFailedException(DownloadFailure.TooLarge, $"{list.Files.Count} files");

            long sum = 0;
            var sizes = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var file in list.Files)
            {
                // The game reads no larger archive, and checking each size keeps the sum from running over.
                if (file.Bytes > PackageArchive.MaxUnpackedBytes || (sum += file.Bytes) > PackageArchive.MaxUnpackedBytes)
                    throw new DownloadFailedException(DownloadFailure.TooLarge, "the map is larger than the game reads");
                if (!sizes.TryAdd(file.Sha256, file.Bytes) && sizes[file.Sha256] != file.Bytes)
                    throw new DownloadFailedException(DownloadFailure.Unreadable, "one content was listed with two sizes");
            }
            if (!MapNames.AreSafe(list.Files.Select(f => f.Name)))
                throw new DownloadFailedException(DownloadFailure.UnsafeName, "a file of the map has a name that is not safe");
            // The game unpacks a map's files under their own names when it is played.
            if (environment.Windows && list.Files.Any(f => f.Name.AsSpan().IndexOfAny("?*<>|\"") >= 0))
                throw new DownloadFailedException(DownloadFailure.NameUnusableHere, "a file of the map has a name Windows cannot give a file");
        }

        private void Adopt(MapFileList list)
        {
            files = list.Files.Select(f => new JobFile { Name = f.Name, Bytes = f.Bytes, Sha256 = f.Sha256 }).ToList();
            contents = files.GroupBy(f => f.Sha256, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => (g.First().Bytes, g.Count()), StringComparer.Ordinal);
            addresses = list.Files.GroupBy(f => f.Sha256, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First().Address!, StringComparer.Ordinal);
            total = files.Sum(f => f.Bytes);

            // The server's own count of the time the addresses work, so that a wrong clock here changes nothing.
            var now = environment.Clock();
            var lifetime = list.Lifetime ?? list.Expires - now;
            renewAt = lifetime > TimeSpan.Zero
                ? now + (lifetime - RenewBefore > ShortestLifetime ? lifetime - RenewBefore : ShortestLifetime)
                : null;
        }

        private void RemoveUnlisted()
        {
            foreach (string path in Directory.EnumerateFiles(folder).ToList())
            {
                if (!contents.ContainsKey(Path.GetFileNameWithoutExtension(path))) File.Delete(path);
            }
        }

        // Waits as the failure asks for, or gives up.
        private async Task AfterAsync(MapFailure failure, CancellationToken cancel)
        {
            switch (failure.Fault)
            {
                case MapFault.TooManyRequests:
                    await host.WaitAsync(WaitReason.TooManyRequests, failure.RetryAfter ?? TimeSpan.FromSeconds(5), cancel).ConfigureAwait(false);
                    break;
                case MapFault.Offline:
                    // Without a connection there is nothing to give up on: the download goes on when it is back.
                    await host.WaitAsync(WaitReason.Connection, Backoff(++breaks), cancel).ConfigureAwait(false);
                    break;
                case MapFault.Unreachable:
                    if (++breaks > MaxBreaks) throw new DownloadFailedException(DownloadFailure.Connection, $"{failure.Code}: {failure.Detail}");
                    await host.WaitAsync(WaitReason.Connection, Backoff(breaks), cancel).ConfigureAwait(false);
                    break;
                case MapFault.Closed:
                    if (++closed > MaxClosed) throw new DownloadFailedException(DownloadFailure.Closed, $"{failure.Code}: {failure.Detail}");
                    await host.WaitAsync(WaitReason.Closed, failure.RetryAfter ?? Backoff(closed), cancel).ConfigureAwait(false);
                    break;
                case MapFault.SignInNeeded or MapFault.SessionEnded or MapFault.Suspended or MapFault.Closing:
                    throw new SignInNeededException($"{failure.Code}: {failure.Detail}");
                case MapFault.DailyLimit:
                    throw new DownloadFailedException(DownloadFailure.DailyLimit, $"{failure.Code}: {failure.Detail}");
                case MapFault.GameTooOld:
                    throw new DownloadFailedException(DownloadFailure.GameTooOld, $"{failure.Code}: {failure.Detail}");
                default:
                    throw Lost(failure);
            }
        }

        private static DownloadFailedException Lost(MapFailure failure) => new(failure.Fault switch
        {
            MapFault.NotFound => DownloadFailure.NotFound,
            MapFault.Gone => DownloadFailure.Gone,
            MapFault.Refused => DownloadFailure.Refused,
            _ => DownloadFailure.Unreadable
        }, $"{failure.Code}: {failure.Detail}");

        private static TimeSpan Backoff(int attempt)
        {
            var wait = TimeSpan.FromSeconds(1 << Math.Min(attempt - 1, 5));
            return wait > LongestBackoff ? LongestBackoff : wait;
        }
    }
}
