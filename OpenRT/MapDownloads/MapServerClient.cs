using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using OpenRT.Accounts;

namespace OpenRT.MapDownloads
{
    /// <summary>A connection that was not made because the name leads only to private addresses.</summary>
    internal sealed class RefusedAddressException : IOException
    {
        public RefusedAddressException(string message)
            : base(message)
        {
        }
    }

    /// <summary>A file of a map as it arrives. The caller reads <see cref="Content"/> and disposes this.</summary>
    public sealed class MapContent : IDisposable
    {
        private readonly IDisposable? response;

        /// <param name="from">The place in the file the content starts at; 0 when the whole file is sent again.</param>
        /// <param name="length">How many bytes the answer says it holds; null when it does not say.</param>
        /// <param name="tag">The strong entity tag of the file, to continue it with; null when there is none.</param>
        public MapContent(long from, long? length, string? tag, Stream content, IDisposable? response = null)
        {
            From = from;
            Length = length;
            Tag = tag;
            Content = content;
            this.response = response;
        }

        public long From { get; }
        public long? Length { get; }
        public string? Tag { get; }
        public Stream Content { get; }

        public void Dispose()
        {
            Content.Dispose();
            response?.Dispose();
        }
    }

    /// <summary>
    /// The map server as the game asks it. Every failure is an answer; only a cancelled question throws
    /// <see cref="OperationCanceledException"/>. Safe to use from several threads.
    /// </summary>
    public interface IMapServer : IDisposable
    {
        /// <summary>Rises with each sign-in to the server, after which what it refused may be had.</summary>
        long SignIns => 0;

        /// <summary>One page of the list; <paramref name="cursor"/> is <see cref="MapPage.Next"/> of the page before.</summary>
        Task<MapAnswer<MapPage>> ListAsync(MapQuery query, string? cursor, CancellationToken cancel);

        Task<MapAnswer<MapCounts>> CountsAsync(CancellationToken cancel);

        Task<MapAnswer<ListedMap>> MapAsync(long number, CancellationToken cancel);

        Task<MapAnswer<MapFileList>> FilesAsync(long number, long version, CancellationToken cancel);

        /// <summary>
        /// Where a picture or music file of a listed map lies for a short time, for a preview read in parts with
        /// <see cref="OpenFileAsync"/>.
        /// </summary>
        Task<MapAnswer<Uri>> AddressAsync(string sha256, CancellationToken cancel);

        /// <summary>The bytes of a cover picture, checked against its SHA-256.</summary>
        Task<MapAnswer<byte[]>> PictureAsync(string sha256, CancellationToken cancel);

        /// <summary>
        /// Opens a file at the address the server gave, from <paramref name="from"/> on when the file is still the one of
        /// <paramref name="tag"/>.
        /// </summary>
        Task<MapAnswer<MapContent>> OpenFileAsync(Uri address, long from, string? tag, CancellationToken cancel);
    }

    /// <summary>
    /// The map server over HTTP. A question names the game, its version and that of the interface and, once the player has signed
    /// in, carries the token of that session, which goes to the server's own address only: no cookie, nothing about the computer
    /// or the maps they have.
    /// </summary>
    public sealed class MapServerClient : IMapServer
    {
        /// <summary>How many maps one page asks for.</summary>
        public const int PageSize = 50;

        public const int MaxListBytes = 8 * 1024 * 1024;
        public const int MaxPictureBytes = 8 * 1024 * 1024;
        private const int MaxProblemBytes = 64 * 1024;

        private static readonly TimeSpan DefaultTimeLimit = TimeSpan.FromSeconds(15);
        private static readonly TimeSpan PictureTimeLimit = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan DefaultRetryAfter = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan LongestRetryAfter = TimeSpan.FromHours(1);
        // A limit of the day ends at midnight, and a wait for wrong passwords is shorter than that.
        private static readonly TimeSpan LongestLimit = TimeSpan.FromHours(25);
        private static readonly TimeSpan DefaultTriesAfter = TimeSpan.FromMinutes(1);

        private readonly Uri address;
        private readonly MapServerRequests requests;
        private readonly bool allowHttp;
        private readonly TimeSpan? timeLimit;
        private readonly Func<bool> networkAvailable;
        private readonly Lazy<HttpClient> client;

        /// <param name="address">The address of the server, ending in <c>/</c> (<see cref="MapServerAddress"/>).</param>
        /// <param name="version">The running version, which every question names.</param>
        /// <param name="allowHttp">Whether addresses without encryption are used; see <see cref="MapServerAddress.AllowsHttp"/>.</param>
        /// <param name="newHandler">
        /// What sends the requests; <see cref="CreateHandler"/> when null, which reaches private addresses where
        /// <paramref name="allowHttp"/> is set.
        /// </param>
        /// <param name="timeLimit">How long an answer may take to arrive; 15 seconds when null, 30 for a picture.</param>
        /// <param name="networkAvailable">Whether the computer is connected to a network; the system is asked when null.</param>
        public MapServerClient(Uri address, string version, bool allowHttp, Func<HttpMessageHandler>? newHandler = null,
            TimeSpan? timeLimit = null, Func<bool>? networkAvailable = null)
        {
            this.address = address;
            requests = new MapServerRequests(address, version);
            this.allowHttp = allowHttp;
            this.timeLimit = timeLimit;
            this.networkAvailable = networkAvailable ?? SystemHasNetwork;
            var make = newHandler ?? (() => CreateHandler(allowPrivate: allowHttp));
            client = new Lazy<HttpClient>(() => new HttpClient(make(), disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan });
        }

        /// <summary>The session whose token goes with each question to the server; null asks without one.</summary>
        internal ServerSession? Session { get; init; }

        public long SignIns => Session?.SignIns ?? 0;

        /// <summary>
        /// A handler that follows no redirect, keeps no cookie, adds no tracing header, and connects to no private address,
        /// such as one of this computer alone or of a home or company network (<see cref="IsPublic"/>). It resolves a name
        /// itself and connects to the address it checked.
        /// </summary>
        /// <param name="allowPrivate">Reaches every address, for a server on a developer's computer.</param>
        /// <param name="playersServer">The server the player named, which is reached wherever it is.</param>
        /// <remarks>A proxy of the system is reached wherever it is too: it resolves the names it is asked for itself.</remarks>
        public static SocketsHttpHandler CreateHandler(bool allowPrivate = false, Uri? playersServer = null)
        {
            var handler = new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                ActivityHeadersPropagator = null,
                ConnectTimeout = TimeSpan.FromSeconds(10),
                PooledConnectionLifetime = TimeSpan.FromMinutes(5)
            };
            handler.ConnectCallback = (context, cancel) => ConnectAsync(context, handler,
                allowPrivate || (playersServer != null && Names(playersServer, context.DnsEndPoint)), cancel);
            return handler;
        }

        /// <summary>
        /// Whether <paramref name="address"/> is in none of the private and special ranges. A computer's own address on the
        /// internet counts as public.
        /// </summary>
        public static bool IsPublic(IPAddress address)
        {
            if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
            byte[] b = address.GetAddressBytes();
            if (address.AddressFamily == AddressFamily.InterNetwork)
            {
                // The blocks the IANA registry of special-purpose addresses does not count as reachable, and multicast. The one
                // for benchmarks, 198.18.0.0/15, is left open: some VPN and proxy tools answer every name with an address of it.
                return !(b[0] is 0 or 10 or 127 or >= 224
                    || (b[0] == 100 && (b[1] & 0xC0) == 64)
                    || (b[0] == 169 && b[1] == 254)
                    || (b[0] == 172 && (b[1] & 0xF0) == 16)
                    || (b[0] == 192 && b[1] == 168)
                    || (b[0] == 192 && b[1] == 0 && b[2] is 0 or 2)
                    || (b[0] == 192 && b[1] == 88 && b[2] == 99)
                    || (b[0] == 198 && b[1] == 51 && b[2] == 100)
                    || (b[0] == 203 && b[1] == 0 && b[2] == 113));
            }

            // A network with only IPv6 reaches IPv4 hosts through 64:ff9b::/96 (RFC 6052), so the address inside decides.
            if (b.AsSpan(0, 12).SequenceEqual(new byte[] { 0, 0x64, 0xFF, 0x9B, 0, 0, 0, 0, 0, 0, 0, 0 }))
                return IsPublic(new IPAddress(b.AsSpan(12, 4)));
            // Only global unicast, 2000::/3, which leaves out loopback, unique local and link-local addresses.
            if ((b[0] & 0xE0) != 0x20) return false;
            // 6to4 (2002::/16) carries an IPv4 address that decides too.
            if (b[0] == 0x20 && b[1] == 0x02) return IsPublic(new IPAddress(b.AsSpan(2, 4)));
            // Protocol assignments (2001::/23, which holds Teredo) and the documentation blocks.
            bool assigned = b[0] == 0x20 && b[1] == 0x01 && (b[2] & 0xFE) == 0;
            bool documentation = (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0D && b[3] == 0xB8) || (b[0] == 0x3F && b[1] == 0xFF && (b[2] & 0xF0) == 0);
            return !assigned && !documentation;
        }

        private static bool Names(Uri uri, DnsEndPoint endPoint) =>
            uri.Port == endPoint.Port && string.Equals(uri.IdnHost, endPoint.Host.Trim('[', ']'), StringComparison.OrdinalIgnoreCase);

        private static bool GoesToProxy(SocketsHttpConnectionContext context, SocketsHttpHandler handler)
        {
            if (!handler.UseProxy) return false;
            // Only the handler itself sends CONNECT, to open a tunnel through a proxy.
            if (context.InitialRequestMessage.Method == HttpMethod.Connect) return true;
            var proxy = handler.Proxy ?? HttpClient.DefaultProxy;
            return context.InitialRequestMessage.RequestUri is { } target && !proxy.IsBypassed(target)
                && proxy.GetProxy(target) is { } via && via != target && Names(via, context.DnsEndPoint);
        }

        private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, SocketsHttpHandler handler,
            bool anywhere, CancellationToken cancel)
        {
            var endPoint = context.DnsEndPoint;
            var found = IPAddress.TryParse(endPoint.Host.Trim('[', ']'), out var literal)
                ? new[] { literal }
                : await Dns.GetHostAddressesAsync(endPoint.Host, cancel).ConfigureAwait(false);
            if (!anywhere && !GoesToProxy(context, handler))
            {
                found = Array.FindAll(found, IsPublic);
                if (found.Length == 0) throw new RefusedAddressException($"{endPoint.Host} leads only to private addresses");
            }

            SocketException? failed = null;
            foreach (var address in found)
            {
                var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(new IPEndPoint(address, endPoint.Port), cancel).ConfigureAwait(false);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch (SocketException ex)
                {
                    socket.Dispose();
                    failed = ex;
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }
            throw failed ?? new SocketException((int)SocketError.HostNotFound);
        }

        public Task<MapAnswer<MapPage>> ListAsync(MapQuery query, string? cursor, CancellationToken cancel) =>
            GetAsync("api/v1/maps?" + query.ToQueryString(cursor, PageSize), (body, _) => MapJson.Page(body), cancel);

        public Task<MapAnswer<MapCounts>> CountsAsync(CancellationToken cancel) =>
            GetAsync("api/v1/maps/counts", (body, _) => MapJson.Counts(body), cancel);

        public Task<MapAnswer<ListedMap>> MapAsync(long number, CancellationToken cancel) =>
            GetAsync("api/v1/maps/" + Invariant(number), (body, _) => MapJson.Map(body), cancel);

        public Task<MapAnswer<MapFileList>> FilesAsync(long number, long mapVersion, CancellationToken cancel) =>
            GetAsync($"api/v1/maps/{Invariant(number)}/versions/{Invariant(mapVersion)}/files", MapJson.Files, cancel, isDownload: true);

        public async Task<MapAnswer<Uri>> AddressAsync(string sha256, CancellationToken cancel)
        {
            if (!MapJson.IsHash(sha256)) return Fail<Uri>(MapFault.Refused, "ERR_MAPS_FILE_NAME", "not a SHA-256");
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            deadline.CancelAfter(timeLimit ?? DefaultTimeLimit);
            try
            {
                var sent = Session?.Token;
                using var response = await AskServerAsync("api/v1/files/" + sha256, sent, deadline.Token).ConfigureAwait(false);
                if ((int)response.StatusCode is not (>= 300 and < 400))
                    return new MapAnswer<Uri>.Failed(await ServerFailureAsync(response, sent, deadline.Token).ConfigureAwait(false));

                // The server answers with a redirect to where the file lies for a short time.
                var target = response.Headers.Location is { } location ? new Uri(address, location) : null;
                return target != null && MapServerAddress.Allowed(target, allowHttp)
                    ? new MapAnswer<Uri>.Ok(target)
                    : Fail<Uri>(MapFault.Unreadable, "ERR_MAPS_ADDRESS_INSECURE", "the file's address may not be used");
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                return Fail<Uri>(TimedOut());
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or UriFormatException)
            {
                return Fail<Uri>(FailureOf(ex));
            }
        }

        public async Task<MapAnswer<byte[]>> PictureAsync(string sha256, CancellationToken cancel)
        {
            var found = await AddressAsync(sha256, cancel).ConfigureAwait(false);
            if (found is MapAnswer<Uri>.Failed refused) return Fail<byte[]>(refused.Failure);

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            deadline.CancelAfter(timeLimit ?? PictureTimeLimit);
            try
            {
                using var request = requests.ToFile(((MapAnswer<Uri>.Ok)found).Value);
                using var response = await client.Value.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
                if (response.StatusCode != HttpStatusCode.OK)
                    return new MapAnswer<byte[]>.Failed(await FailureOf(response, fromServer: false, deadline.Token).ConfigureAwait(false));

                byte[]? body = await ReadWithinLimit(response.Content, MaxPictureBytes, deadline.Token).ConfigureAwait(false);
                if (body == null) return TooLarge<byte[]>(MaxPictureBytes);
                return Convert.ToHexStringLower(SHA256.HashData(body)) == sha256
                    ? new MapAnswer<byte[]>.Ok(body)
                    : Fail<byte[]>(MapFault.Unreadable, "ERR_MAPS_PICTURE_DAMAGED", "the picture is not the one asked for");
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                return Fail<byte[]>(TimedOut());
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                return Fail<byte[]>(FailureOf(ex));
            }
        }

        public async Task<MapAnswer<MapContent>> OpenFileAsync(Uri file, long from, string? tag, CancellationToken cancel)
        {
            if (!MapServerAddress.Allowed(file, allowHttp))
                return Fail<MapContent>(MapFault.Unreadable, "ERR_MAPS_ADDRESS_INSECURE", "a file's address may not be used");

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            deadline.CancelAfter(timeLimit ?? DefaultTimeLimit);
            HttpResponseMessage? response = null;
            try
            {
                using var request = requests.ToFile(file);
                if (from > 0)
                {
                    request.Headers.Range = new RangeHeaderValue(from, null);
                    if (tag != null && EntityTagHeaderValue.TryParse(tag, out var known)) request.Headers.IfRange = new RangeConditionHeaderValue(known);
                }
                response = await client.Value.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);

                long start;
                if (response.StatusCode == HttpStatusCode.OK) start = 0;
                else if (response.StatusCode == HttpStatusCode.PartialContent && response.Content.Headers.ContentRange?.From is long sent) start = sent;
                else if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
                    return Fail<MapContent>(MapFault.Unreadable, "ERR_MAPS_RANGE", "the file is shorter than the part that is here");
                else return new MapAnswer<MapContent>.Failed(await FailureOf(response, fromServer: false, deadline.Token).ConfigureAwait(false));

                // Read without the deadline: how long a file may take depends on its size, so the reader watches for a stall.
                var stream = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
                var entity = response.Headers.ETag is { IsWeak: false } strong ? strong.Tag : null;
                var content = new MapContent(start, response.Content.Headers.ContentLength, entity, stream, response);
                response = null;
                return new MapAnswer<MapContent>.Ok(content);
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                return Fail<MapContent>(TimedOut());
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                return Fail<MapContent>(FailureOf(ex));
            }
            finally
            {
                response?.Dispose();
            }
        }

        public void Dispose()
        {
            if (client.IsValueCreated) client.Value.Dispose();
        }

        /// <summary>The failure an error of sending or reading stands for.</summary>
        internal static MapFailure FailureOf(Exception ex, Func<bool> networkAvailable)
        {
            if (ex.InnerException is RefusedAddressException refused)
                return new MapFailure(MapFault.Unreadable, "ERR_MAPS_ADDRESS_PRIVATE", refused.Message);

            bool offline = !networkAvailable()
                || ex is HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError }
                || ex.InnerException is SocketException { SocketErrorCode: SocketError.NetworkDown or SocketError.NetworkUnreachable };
            return offline
                ? new MapFailure(MapFault.Offline, "ERR_MAPS_OFFLINE", ex.Message)
                : new MapFailure(MapFault.Unreachable, "ERR_MAPS_UNREACHABLE", ex.Message);
        }

        private MapFailure FailureOf(Exception ex) => FailureOf(ex, networkAvailable);

        private MapFailure TimedOut() => networkAvailable()
            ? new MapFailure(MapFault.Unreachable, "ERR_MAPS_TIMEOUT", "no answer in time")
            : new MapFailure(MapFault.Offline, "ERR_MAPS_OFFLINE", "no answer in time and no network");

        internal static bool SystemHasNetwork()
        {
            try
            {
                return NetworkInterface.GetIsNetworkAvailable();
            }
            catch (NetworkInformationException ex)
            {
                Console.WriteLine($"[WARN] ERR_MAPS_NETWORK_UNKNOWN: {ex.Message}");
                return true;
            }
        }

        // The server counts every answer with the files of a version as a download of the day, and no other answer. Its refusal
        // of a preview has the same code but is about another limit.
        private async Task<MapAnswer<T>> GetAsync<T>(string relative, Func<byte[], DateTimeOffset?, T> read, CancellationToken cancel,
            bool isDownload = false)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            deadline.CancelAfter(timeLimit ?? DefaultTimeLimit);
            var sent = Session?.Token;
            var files = FilesAnswer.Lost;
            TimeSpan? wait = null;
            if (isDownload) Session?.FilesAsked(sent);
            try
            {
                using var response = await AskServerAsync(relative, sent, deadline.Token).ConfigureAwait(false);
                if (response.StatusCode != HttpStatusCode.OK)
                {
                    var failure = await ServerFailureAsync(response, sent, deadline.Token).ConfigureAwait(false);
                    files = failure.Fault == MapFault.DailyLimit ? FilesAnswer.UsedUp
                        // A failure of the server, or of what stands between it and the game, can come after the download was counted.
                        : (int)response.StatusCode >= 500 ? FilesAnswer.Lost
                        : FilesAnswer.NotGiven;
                    wait = failure.RetryAfter;
                    return new MapAnswer<T>.Failed(failure);
                }

                // The server has counted it, whether or not the rest arrives and can be read.
                files = FilesAnswer.Given;
                byte[]? body = await ReadWithinLimit(response.Content, MaxListBytes, deadline.Token).ConfigureAwait(false);
                return body == null ? TooLarge<T>(MaxListBytes) : new MapAnswer<T>.Ok(read(body, response.Headers.Date));
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                return Fail<T>(TimedOut());
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException)
            {
                return Fail<T>(MapFault.Unreadable, "ERR_MAPS_ANSWER_INVALID", ex.Message);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                // Without a connection nothing was sent, so that nothing was counted.
                if (ex is HttpRequestException
                    {
                        HttpRequestError: HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError
                            or HttpRequestError.SecureConnectionError
                    }) files = FilesAnswer.NotGiven;
                return Fail<T>(FailureOf(ex));
            }
            finally
            {
                if (isDownload) Session?.FilesAnswered(sent, files, wait);
            }
        }

        // A question to the server itself, with the token of the session when there is one, which the answer is heeded for.
        private async Task<HttpResponseMessage> AskServerAsync(string path, SessionToken? token, CancellationToken cancel)
        {
            using var request = requests.ToServer(HttpMethod.Get, path, token);
            return await client.Value.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
        }

        private async Task<MapFailure> ServerFailureAsync(HttpResponseMessage response, SessionToken? sent, CancellationToken cancel)
        {
            var failure = await FailureOf(response, fromServer: true, cancel).ConfigureAwait(false);
            Session?.Heed(sent, failure);
            return failure;
        }

        // Every status that is not the one hoped for. Only the server's own answers speak of accounts: what the place of a file
        // answers never ends a session.
        internal static async Task<MapFailure> FailureOf(HttpResponseMessage response, bool fromServer, CancellationToken cancel)
        {
            int status = (int)response.StatusCode;
            byte[]? body = status >= 400 ? await ReadWithinLimit(response.Content, MaxProblemBytes, cancel).ConfigureAwait(false) : null;
            string? problem = body == null ? null : MapJson.ProblemCode(body);
            var (fault, code) = (status, fromServer ? problem : null) switch
            {
                // The code alone says it: a game that is out for long outlasts the choice of a status.
                (>= 400 and < 500, "ERR_API_VERSION_TOO_OLD") => (MapFault.GameTooOld, "ERR_MAPS_GAME_TOO_OLD"),
                (401, "ERR_SESSION_ENDED") => (MapFault.SessionEnded, "ERR_MAPS_SESSION_ENDED"),
                (401, "ERR_SIGN_IN_REFUSED") => (MapFault.SignInRefused, "ERR_MAPS_SIGN_IN_REFUSED"),
                (401, _) when fromServer => (MapFault.SignInNeeded, "ERR_MAPS_SIGN_IN_NEEDED"),
                (403, "ERR_ACCOUNT_SUSPENDED") => (MapFault.Suspended, "ERR_MAPS_ACCOUNT_SUSPENDED"),
                (403, "ERR_ACCOUNT_CLOSING") => (MapFault.Closing, "ERR_MAPS_ACCOUNT_CLOSING"),
                (429, "ERR_TOO_MANY_TRIES") => (MapFault.TooManyTries, "ERR_MAPS_TOO_MANY_TRIES"),
                (429, "ERR_DAILY_LIMIT") => (MapFault.DailyLimit, "ERR_MAPS_DAILY_LIMIT"),
                (403, _) => (MapFault.Refused, "ERR_MAPS_FORBIDDEN"),
                (429, _) => (MapFault.TooManyRequests, "ERR_MAPS_LIMITED"),
                (503, _) => (MapFault.Closed, "ERR_MAPS_CLOSED"),
                (404, _) => (MapFault.NotFound, "ERR_MAPS_NOT_FOUND"),
                (410, _) => (MapFault.Gone, "ERR_MAPS_GONE"),
                (>= 400 and < 500, _) => (MapFault.Refused, "ERR_MAPS_REFUSED"),
                (>= 500, _) => (MapFault.Unreachable, "ERR_MAPS_SERVER_ERROR"),
                _ => (MapFault.Unreadable, "ERR_MAPS_STATUS")
            };
            // A request the server gave up on for taking too long is waited out like one too many.
            if (fault == MapFault.Closed && problem == "ERR_REQUEST_TIMEOUT") (fault, code) = (MapFault.TooManyRequests, "ERR_MAPS_LIMITED");
            return new MapFailure(fault, code, problem == null ? $"status {status}" : $"status {status}, {problem}", RetryAfter(response, fault));
        }

        // Null for a failure that no wait mends.
        private static TimeSpan? RetryAfter(HttpResponseMessage response, MapFault fault)
        {
            (TimeSpan? unnamed, TimeSpan longest) = fault switch
            {
                MapFault.TooManyRequests => (DefaultRetryAfter, LongestRetryAfter),
                MapFault.Closed => (default(TimeSpan?), LongestRetryAfter),
                MapFault.TooManyTries => (DefaultTriesAfter, LongestLimit),
                MapFault.DailyLimit => (default(TimeSpan?), LongestLimit),
                _ => (default(TimeSpan?), TimeSpan.Zero)
            };
            if (longest == TimeSpan.Zero) return null;
            var header = response.Headers.RetryAfter;
            TimeSpan? asked = header?.Delta ?? (header?.Date - (response.Headers.Date ?? DateTimeOffset.UtcNow));
            if (asked == null) return unnamed;
            if (asked < TimeSpan.FromSeconds(1)) return TimeSpan.FromSeconds(1);
            return asked > longest ? longest : asked;
        }

        // Null when the content is longer than the limit, whatever length it claims to have.
        internal static async Task<byte[]?> ReadWithinLimit(HttpContent content, int limit, CancellationToken cancel)
        {
            if (content.Headers.ContentLength > limit) return null;
            using var stream = await content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
            using var kept = new MemoryStream();
            var buffer = new byte[16 * 1024];
            while (true)
            {
                int read = await stream.ReadAsync(buffer, cancel).ConfigureAwait(false);
                if (read == 0) return kept.ToArray();
                if (kept.Length + read > limit) return null;
                kept.Write(buffer, 0, read);
            }
        }

        private static string Invariant(long number) => number.ToString(CultureInfo.InvariantCulture);

        private static MapAnswer<T> Fail<T>(MapFailure failure) => new MapAnswer<T>.Failed(failure);

        private static MapAnswer<T> Fail<T>(MapFault fault, string code, string detail) => Fail<T>(new MapFailure(fault, code, detail));

        private static MapAnswer<T> TooLarge<T>(int limit) =>
            Fail<T>(MapFault.Unreadable, "ERR_MAPS_ANSWER_TOO_LARGE", $"the answer is longer than {limit} bytes");
    }
}
