using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace OpenRT.Tests.MapDownloads
{
    internal sealed class FakeMap
    {
        public long Number { get; init; } = 4821;
        public long Version { get; set; } = 1;
        public string Game { get; set; } = "rhythmtyper";
        public string Title { get; set; } = "Invented Song";
        public string Artist { get; set; } = "Invented Artist";
        public List<(string Name, byte[] Content)> Files { get; set; } = new();
        public List<string> ChartHashes { get; set; } = new();
        public bool Packed { get; set; }

        /// <summary>The picture of the cover; null for a map without one.</summary>
        public byte[]? Cover { get; set; }
    }

    /// <summary>What the stand-in server was asked.</summary>
    internal sealed record Asked(Uri Address, long? From, string? IfRange, string UserAgent)
    {
        public HttpMethod Method { get; init; } = HttpMethod.Get;

        /// <summary>The <c>Authorization</c> header as it was sent; null without one.</summary>
        public string? Authorization { get; init; }

        /// <summary>Every <c>OpenRT-Api-Version</c> that was sent, joined by a comma; null without one.</summary>
        public string? InterfaceVersion { get; init; }

        public string? Origin { get; init; }

        public string? ContentType { get; init; }

        public string? Body { get; init; }

        public bool ForFile => Address.Host == FakeMapServer.FilesHost;
    }

    /// <summary>
    /// The map server and the place its files lie, inside the test process: it answers requests as a message handler, so no test
    /// opens a connection.
    /// </summary>
    internal sealed class FakeMapServer : HttpMessageHandler
    {
        public const string Address = "https://maps.example.test/";
        public const string FilesHost = "files.example.test";

        private readonly ConcurrentQueue<Asked> asked = new();
        private int generation;
        private int sessions;
        private readonly ConcurrentDictionary<(string Name, DateOnly Day), long> taken = new();

        public ConcurrentDictionary<long, FakeMap> Maps { get; } = new();

        /// <summary>Whether lists and files are answered to a session only.</summary>
        public bool RequiresSession { get; set; }

        /// <summary>The password of each account.</summary>
        public ConcurrentDictionary<string, string> Accounts { get; } = new() { ["Invented_Player"] = "an invented passphrase" };

        /// <summary>What <c>GET /me</c> says of every account.</summary>
        public string Standing { get; set; } = "active";

        /// <summary>How many downloads a day the server allows and tells of; null for a server that does neither.</summary>
        public long? Allowance { get; set; }

        /// <summary>The time on the server, whose day (UTC) the downloads are counted by.</summary>
        public Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.UtcNow;

        /// <summary>How many downloads the account has had today.</summary>
        public long Taken(string name = "Invented_Player") => taken.GetValueOrDefault((name, Today));

        /// <summary>Counts downloads that another computer of the account has had today.</summary>
        public void Take(int downloads, string name = "Invented_Player") =>
            taken.AddOrUpdate((name, Today), downloads, (_, before) => before + downloads);

        private DateOnly Today => DateOnly.FromDateTime(Clock().UtcDateTime);

        /// <summary>The account of each live token.</summary>
        public ConcurrentDictionary<string, string> Sessions { get; } = new();

        /// <summary>A live session, as an earlier sign-in would have left it; returns its token.</summary>
        public string OpenSession(string name = "Invented_Player")
        {
            string token = "ortg_" + Interlocked.Increment(ref sessions).ToString("D43", CultureInfo.InvariantCulture);
            Sessions[token] = name;
            return token;
        }

        public void EndSessions() => Sessions.Clear();

        /// <summary>Answers a request in the server's place; null lets the server answer.</summary>
        public Func<HttpRequestMessage, HttpResponseMessage?>? Intercept { get; set; }

        /// <summary>After how many bytes of a file's answer the connection breaks; null for never.</summary>
        public Func<string, int, int?>? BreakAfter { get; set; }

        /// <summary>Holds a file's answer after this many bytes until the task ends.</summary>
        public (int After, Task Until)? Hold { get; set; }

        /// <summary>Changes what is sent for a file, not what was listed.</summary>
        public Func<string, byte[], byte[]>? Sent { get; set; }

        public bool StatesLength { get; set; } = true;

        /// <summary>Sends every file whole, whatever part is asked for.</summary>
        public bool IgnoresRange { get; set; }

        /// <summary>The entity tags of the files, which a test changes to make a file count as another one.</summary>
        public string TagSalt { get; set; } = "";

        public List<Asked> Requests => asked.ToList();

        public List<Asked> FileRequests => asked.Where(a => a.ForFile).ToList();

        /// <summary>Makes every address handed out so far stop working.</summary>
        public void ExpireAddresses() => Interlocked.Increment(ref generation);

        public static string Hash(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

        public static HttpResponseMessage Status(HttpStatusCode status, TimeSpan? retryAfter = null, string? code = null)
        {
            var response = new HttpResponseMessage(status);
            if (retryAfter is { } wait) response.Headers.RetryAfter = new RetryConditionHeaderValue(wait);
            if (code != null)
                response.Content = new StringContent(new JObject { ["code"] = code }.ToString(), Encoding.UTF8, "application/problem+json");
            return response;
        }

        /// <summary>What a server answers that no longer takes the version of the interface a request names.</summary>
        public static HttpResponseMessage TooOld() => Status(HttpStatusCode.BadRequest, code: "ERR_API_VERSION_TOO_OLD");

        public static HttpResponseMessage Json(JToken body)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body.ToString(), Encoding.UTF8, "application/json")
            };
            response.Headers.Date = DateTimeOffset.UtcNow;
            return response;
        }

        public static JObject Listed(FakeMap map) => new()
        {
            ["number"] = map.Number,
            ["version"] = map.Version,
            ["game"] = map.Game,
            ["modes"] = new JArray("30k"),
            ["title"] = map.Title,
            ["artist"] = map.Artist,
            ["author"] = "Invented Mapper",
            ["credits"] = new JArray(new JObject { ["name"] = "Invented Collector", ["link"] = "https://example.com/collector" }),
            ["source"] = "local",
            ["language"] = "English",
            ["explicit"] = false,
            ["cover"] = map.Cover == null ? null : Hash(map.Cover),
            ["music"] = new string('9', 64),
            ["preview_ms"] = 41_500,
            ["length"] = 125,
            ["added"] = "2026-12-24",
            ["total_bytes"] = map.Files.Sum(f => (long)f.Content.Length),
            ["difficulties"] = new JArray(map.ChartHashes.Select((hash, i) => new JObject
            {
                ["chart"] = i + 1,
                ["hash"] = hash,
                ["name"] = "Hard",
                ["mode"] = "30k",
                ["notes"] = 1,
                ["length"] = 125,
                ["overall_difficulty"] = 7.5,
                ["rating"] = 4.25
            }))
        };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            var address = request.RequestUri!;
            string? body = request.Content?.ReadAsStringAsync(cancel).GetAwaiter().GetResult();
            asked.Enqueue(new Asked(address, request.Headers.Range?.Ranges.First().From, request.Headers.IfRange?.EntityTag?.Tag,
                request.Headers.UserAgent.ToString())
            {
                Method = request.Method,
                Authorization = request.Headers.Authorization?.ToString(),
                InterfaceVersion = request.Headers.TryGetValues("OpenRT-Api-Version", out var versions) ? string.Join(",", versions) : null,
                Origin = request.Headers.TryGetValues("Origin", out var origins) ? origins.First() : null,
                ContentType = request.Content?.Headers.ContentType?.ToString(),
                Body = body
            });
            var response = Intercept?.Invoke(request)
                ?? (address.Host == FilesHost ? File(request) : Server(request, body));
            return Task.FromResult(response);
        }

        // The account routes, and in front of every other one the question whether a session is needed.
        private HttpResponseMessage Server(HttpRequestMessage request, string? body)
        {
            string path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Post && path == "/api/v1/game/sessions")
            {
                var sent = JObject.Parse(body!);
                string name = (string)sent["name"]!;
                if (!Accounts.TryGetValue(name, out var password) || password != (string)sent["password"]!)
                    return Status(HttpStatusCode.Unauthorized, code: "ERR_SIGN_IN_REFUSED");
                var made = Json(new JObject
                {
                    ["token"] = OpenSession(name),
                    ["expires"] = "2027-03-26T12:00:00Z",
                    ["account"] = new JObject { ["number"] = 27, ["name"] = name }
                });
                made.StatusCode = HttpStatusCode.Created;
                return made;
            }

            string? token = request.Headers.Authorization is { Scheme: "Bearer" } bearer ? bearer.Parameter : null;
            string? account = null;
            if (token != null && !Sessions.TryGetValue(token, out account))
                return Status(HttpStatusCode.Unauthorized, code: "ERR_SESSION_ENDED");
            bool ofAccount = path is "/api/v1/me" or "/api/v1/session" or "/api/v1/me/sessions";
            if (token == null && (RequiresSession || ofAccount))
                return Status(HttpStatusCode.Unauthorized, code: "ERR_SIGN_IN_REQUIRED");

            if (path == "/api/v1/me")
            {
                var me = new JObject { ["number"] = 27, ["name"] = account, ["state"] = Standing };
                if (Allowance is { } allowance) me["downloads"] = new JObject { ["today"] = Taken(account!), ["allowance"] = allowance };
                var answer = Json(me);
                answer.Headers.Date = Clock();
                return answer;
            }
            if (request.Method == HttpMethod.Delete && path == "/api/v1/session")
            {
                Sessions.TryRemove(token!, out _);
                return Status(HttpStatusCode.NoContent);
            }
            if (request.Method == HttpMethod.Delete && path == "/api/v1/me/sessions")
            {
                foreach (var (other, holder) in Sessions)
                    if (holder == account) Sessions.TryRemove(other, out _);
                return Status(HttpStatusCode.NoContent);
            }
            var given = Api(request.RequestUri!);
            // As the server does it, only an answer with the files of a version is counted, and every one of them.
            if (account == null || Allowance is not { } most || !path.EndsWith("/files", StringComparison.Ordinal) || !given.IsSuccessStatusCode)
                return given;
            // Several downloads ask at once, and no more are given than the day allows.
            lock (taken)
            {
                if (Taken(account) >= most)
                {
                    var now = Clock();
                    var refusal = Status(HttpStatusCode.TooManyRequests, now.UtcDateTime.Date.AddDays(1) - now.UtcDateTime, "ERR_DAILY_LIMIT");
                    refusal.Headers.Date = now;
                    return refusal;
                }
                Take(1, account);
            }
            return given;
        }

        private HttpResponseMessage Api(Uri address)
        {
            string[] parts = address.AbsolutePath.Trim('/').Split('/');
            if (parts.Length == 4 && parts[2] == "files")
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.TemporaryRedirect);
                redirect.Headers.Location = FileAddress(parts[3]);
                return redirect;
            }
            if (parts.Length == 3 && parts[2] == "maps")
                return Json(new JObject
                {
                    ["maps"] = new JArray(Maps.Values.OrderBy(m => m.Number).Select(Listed)),
                    ["next"] = null,
                    ["close_matches"] = new JArray()
                });
            if (parts.Length == 4 && parts[3] == "counts")
                return Json(new JObject
                {
                    ["modes"] = new JArray(new JObject { ["mode"] = "30k", ["maps"] = Maps.Count }),
                    ["games"] = new JArray(new JObject { ["game"] = "rhythmtyper", ["maps"] = Maps.Count })
                });
            if (!Maps.TryGetValue(long.Parse(parts[3], CultureInfo.InvariantCulture), out var map)) return Status(HttpStatusCode.NotFound);
            if (parts.Length == 4) return Json(Listed(map));

            var files = map.Files.Select(f =>
            {
                var file = new JObject { ["name"] = f.Name, ["bytes"] = f.Content.Length, ["sha256"] = Hash(f.Content) };
                if (map.Packed)
                {
                    file["pack"] = new string('a', 64);
                    file["offset"] = 0;
                }
                else file["url"] = FileAddress(Hash(f.Content)).AbsoluteUri;
                return file;
            });
            var answer = Json(new JObject
            {
                ["map"] = map.Number,
                ["version"] = long.Parse(parts[5], CultureInfo.InvariantCulture),
                ["game"] = map.Game,
                ["expires"] = DateTimeOffset.UtcNow.AddMinutes(15).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                ["total_bytes"] = map.Files.Sum(f => (long)f.Content.Length),
                ["files"] = new JArray(files),
                ["packs"] = map.Packed ? new JArray(new JObject { ["sha256"] = new string('a', 64), ["bytes"] = 1 }) : new JArray(),
                ["a_member_from_later"] = true
            });
            return answer;
        }

        private Uri FileAddress(string sha) => new($"https://{FilesHost}/files/{sha}?t={Volatile.Read(ref generation)}");

        private HttpResponseMessage File(HttpRequestMessage request)
        {
            var address = request.RequestUri!;
            if (address.Query != "?t=" + Volatile.Read(ref generation).ToString(CultureInfo.InvariantCulture))
                return Status(HttpStatusCode.Forbidden);

            string sha = address.Segments[^1];
            var content = Maps.Values.SelectMany(m => m.Files.Select(f => f.Content).Append(m.Cover)).OfType<byte[]>()
                .FirstOrDefault(c => Hash(c) == sha);
            if (content == null) return Status(HttpStatusCode.NotFound);
            byte[] sent = Sent?.Invoke(sha, content) ?? content;

            var tag = new EntityTagHeaderValue($"\"{sha[..16]}{TagSalt}\"");
            long from = IgnoresRange ? 0 : request.Headers.Range?.Ranges.First().From ?? 0;
            if (request.Headers.IfRange?.EntityTag is { } known && !known.Equals(tag)) from = 0;
            if (from >= sent.Length && from > 0) return Status(HttpStatusCode.RequestedRangeNotSatisfiable);

            int length = sent.Length - (int)from;
            var response = new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK)
            {
                Content = new StreamContent(new Flaky(sent.AsMemory((int)from), BreakAfter?.Invoke(sha, length), Hold))
            };
            response.Headers.ETag = tag;
            if (StatesLength) response.Content.Headers.ContentLength = length;
            if (from > 0) response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, sent.Length - 1, sent.Length);
            return response;
        }

        /// <summary>A file's bytes as they arrive: in small pieces, at times held, at times broken off.</summary>
        private sealed class Flaky : Stream
        {
            private const int Piece = 1024;

            private readonly ReadOnlyMemory<byte> content;
            private readonly int? breaksAfter;
            private readonly (int After, Task Until)? hold;
            private int position;

            public Flaky(ReadOnlyMemory<byte> content, int? breaksAfter, (int After, Task Until)? hold)
            {
                this.content = content;
                this.breaksAfter = breaksAfter;
                this.hold = hold;
            }

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => position; set => throw new NotSupportedException(); }

            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default)
            {
                if (breaksAfter is { } limit && position >= limit)
                    throw new IOException("the connection was lost");
                if (hold is { } held && position >= held.After) await held.Until.WaitAsync(cancel);
                cancel.ThrowIfCancellationRequested();

                int count = Math.Min(Math.Min(buffer.Length, Piece), content.Length - position);
                if (breaksAfter is { } end) count = Math.Min(count, end - position);
                if (hold is { } next && position < next.After) count = Math.Min(count, next.After - position);
                content.Slice(position, count).CopyTo(buffer);
                position += count;
                return count;
            }

            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancel) =>
                ReadAsync(buffer.AsMemory(offset, count), cancel).AsTask();

            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
