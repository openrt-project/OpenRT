using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenRT.MapDownloads;

namespace OpenRT.Accounts
{
    /// <summary>A session the server has just made.</summary>
    internal sealed record NewSession(SessionToken Token, string Name);

    internal enum AccountStanding
    {
        Active,
        Suspended,
        Closing,

        /// <summary>
        /// A state this version has no name for. The player stays signed in: a server that wants the session over ends it.
        /// </summary>
        Unknown
    }

    /// <summary>Who the server takes the player to be.</summary>
    /// <param name="Downloads">The downloads of the day; null when the server gives none, or numbers that cannot be right.</param>
    /// <param name="ServerTime">The time of the answer by the server's clock; null when it does not say.</param>
    internal sealed record Account(string Name, AccountStanding Standing, DailyDownloads? Downloads, DateTimeOffset? ServerTime);

    /// <summary>
    /// The questions to the server about the player's session. Every failure is an answer; only a cancelled question throws
    /// <see cref="OperationCanceledException"/>. No text of a failure holds what was sent or answered, which names a password or
    /// a token. Safe to use from several threads.
    /// </summary>
    internal sealed class AccountClient : IDisposable
    {
        private const int MaxAnswerBytes = 64 * 1024;
        private const int MaxNameChars = 64;

        private static readonly TimeSpan DefaultTimeLimit = TimeSpan.FromSeconds(15);

        private readonly MapServerRequests requests;
        private readonly ServerSession session;
        private readonly TimeSpan timeLimit;
        private readonly Func<bool> networkAvailable;
        private readonly Lazy<HttpClient> client;

        /// <param name="address">The address of the server, ending in <c>/</c>.</param>
        /// <param name="session">Told when the server no longer takes its token.</param>
        /// <param name="newHandler">What sends the requests; it must follow no redirect.</param>
        public AccountClient(Uri address, string version, ServerSession session, Func<HttpMessageHandler> newHandler,
            TimeSpan? timeLimit = null, Func<bool>? networkAvailable = null)
        {
            requests = new MapServerRequests(address, version);
            this.session = session;
            this.timeLimit = timeLimit ?? DefaultTimeLimit;
            this.networkAvailable = networkAvailable ?? MapServerClient.SystemHasNetwork;
            client = new Lazy<HttpClient>(() => new HttpClient(newHandler(), disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan });
        }

        /// <param name="device">How the server lists the session.</param>
        public Task<MapAnswer<NewSession>> SignInAsync(string name, string password, string device, CancellationToken cancel)
        {
            var body = new JObject { ["name"] = name, ["password"] = password, ["device"] = device };
            return AskAsync(HttpMethod.Post, "api/v1/game/sessions", null, Encoding.UTF8.GetBytes(body.ToString(Formatting.None)),
                HttpStatusCode.Created, (answer, _) => ReadSession(answer), cancel);
        }

        public Task<MapAnswer<Account>> MeAsync(SessionToken token, CancellationToken cancel) =>
            AskAsync(HttpMethod.Get, "api/v1/me", token, null, HttpStatusCode.OK, ReadAccount, cancel);

        /// <summary>Ends the session of <paramref name="token"/>.</summary>
        public Task<MapAnswer<bool>> EndAsync(SessionToken token, CancellationToken cancel) =>
            AskAsync(HttpMethod.Delete, "api/v1/session", token, null, HttpStatusCode.NoContent, (_, _) => true, cancel);

        /// <summary>Ends every session of the account, that of <paramref name="token"/> included.</summary>
        public Task<MapAnswer<bool>> EndAllAsync(SessionToken token, CancellationToken cancel) =>
            AskAsync(HttpMethod.Delete, "api/v1/me/sessions", token, null, HttpStatusCode.NoContent, (_, _) => true, cancel);

        public void Dispose()
        {
            if (client.IsValueCreated) client.Value.Dispose();
        }

        private async Task<MapAnswer<T>> AskAsync<T>(HttpMethod method, string path, SessionToken? token, byte[]? body,
            HttpStatusCode expected, Func<byte[], DateTimeOffset?, T> read, CancellationToken cancel)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            deadline.CancelAfter(timeLimit);
            try
            {
                using var request = requests.ToServer(method, path, token);
                if (body != null)
                {
                    request.Content = new ByteArrayContent(body);
                    request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                }
                using var response = await client.Value.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
                if (response.StatusCode != expected)
                {
                    var failure = await MapServerClient.FailureOf(response, fromServer: true, deadline.Token).ConfigureAwait(false);
                    session.Heed(token, failure);
                    return new MapAnswer<T>.Failed(failure);
                }
                if (expected == HttpStatusCode.NoContent) return new MapAnswer<T>.Ok(read(Array.Empty<byte>(), response.Headers.Date));
                byte[]? answer = await MapServerClient.ReadWithinLimit(response.Content, MaxAnswerBytes, deadline.Token).ConfigureAwait(false);
                return answer == null ? Unreadable<T>() : new MapAnswer<T>.Ok(read(answer, response.Headers.Date));
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                return new MapAnswer<T>.Failed(networkAvailable()
                    ? new MapFailure(MapFault.Unreachable, "ERR_ACCOUNT_TIMEOUT", "no answer in time")
                    : new MapFailure(MapFault.Offline, "ERR_ACCOUNT_OFFLINE", "no answer in time and no network"));
            }
            // What a reader of JSON says can quote the answer, which can hold the token.
            catch (Exception ex) when (ex is JsonException or InvalidDataException)
            {
                return Unreadable<T>();
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                return new MapAnswer<T>.Failed(MapServerClient.FailureOf(ex, networkAvailable));
            }
        }

        private static MapAnswer<T> Unreadable<T>() =>
            new MapAnswer<T>.Failed(new MapFailure(MapFault.Unreadable, "ERR_ACCOUNT_ANSWER_INVALID", "the answer cannot be read"));

        private static NewSession ReadSession(byte[] body)
        {
            var root = Root(body);
            var token = SessionToken.From(Text(root["token"])) ?? throw new InvalidDataException("ERR_ACCOUNT_ANSWER_INVALID: token");
            var account = root["account"] as JObject ?? throw new InvalidDataException("ERR_ACCOUNT_ANSWER_INVALID: account");
            return new NewSession(token, NameOf(account));
        }

        private static Account ReadAccount(byte[] body, DateTimeOffset? serverTime)
        {
            var root = Root(body);
            var standing = Text(root["state"]) switch
            {
                "active" => AccountStanding.Active,
                "suspended" => AccountStanding.Suspended,
                "closing" => AccountStanding.Closing,
                _ => AccountStanding.Unknown
            };
            return new Account(NameOf(root), standing, ReadDownloads(root["downloads"]), serverTime);
        }

        private static DailyDownloads? ReadDownloads(JToken? value) =>
            value is JObject day && day["today"] is JValue { Value: long used } && day["allowance"] is JValue { Value: long allowance }
                ? DailyDownloads.Of(used, allowance)
                : null;

        private static JObject Root(byte[] body)
        {
            using var reader = new JsonTextReader(new StreamReader(new MemoryStream(body), Encoding.UTF8))
            {
                DateParseHandling = DateParseHandling.None,
                MaxDepth = 16
            };
            return JToken.ReadFrom(reader) as JObject ?? throw new InvalidDataException("ERR_ACCOUNT_ANSWER_INVALID: not an object");
        }

        private static string? Text(JToken? value) => value is JValue { Value: string text } ? text : null;

        // A name is drawn on screen, so it is kept short and free of control characters whatever the answer holds.
        private static string NameOf(JObject account)
        {
            string name = new((Text(account["name"]) ?? "").Where(c => !char.IsControl(c)).Take(MaxNameChars).ToArray());
            return name.Length > 0 ? name : throw new InvalidDataException("ERR_ACCOUNT_ANSWER_INVALID: name");
        }
    }
}
