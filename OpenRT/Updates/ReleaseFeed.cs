using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace OpenRT.Updates
{
    /// <summary>What came of asking for the releases.</summary>
    public abstract record ReleaseAnswer
    {
        private ReleaseAnswer()
        {
        }

        /// <summary>The list was read.</summary>
        /// <param name="Newest">The highest version among the releases; null when none carries a version.</param>
        /// <param name="Ignored">How many releases were left out because their tag names no version.</param>
        public sealed record Listed(SemanticVersion? Newest, int Ignored) : ReleaseAnswer;

        /// <summary>There is no list, for the reason <paramref name="Code"/> names.</summary>
        public sealed record Failed(string Code, string Detail) : ReleaseAnswer;
    }

    /// <summary>Where the game learns which releases there are.</summary>
    public interface IReleaseFeed
    {
        /// <summary>Asks once. Every failure to get the list is an answer; only a cancelled question throws.</summary>
        /// <exception cref="OperationCanceledException"><paramref name="cancel"/> was cancelled.</exception>
        Task<ReleaseAnswer> AskAsync(CancellationToken cancel);
    }

    /// <summary>
    /// The releases as GitHub lists them (https://docs.github.com/en/rest/releases/releases#list-releases). The question is a
    /// plain GET that names only the game and its version: no account, no cookie, nothing about the computer or the player.
    /// </summary>
    public sealed class GitHubReleaseFeed : IReleaseFeed
    {
        /// <summary>The list, not <c>releases/latest</c>, which leaves out pre-releases.</summary>
        public const string ListAddress = "https://api.github.com/repos/openrt-project/OpenRT/releases?per_page=10";

        /// <summary>The longest answer that is read.</summary>
        public const int MaxAnswerBytes = 1024 * 1024;

        private static readonly TimeSpan DefaultTimeLimit = TimeSpan.FromSeconds(5);

        private readonly string version;
        private readonly Func<HttpMessageHandler> newHandler;
        private readonly TimeSpan timeLimit;

        /// <param name="version">The running version, which the question names.</param>
        /// <param name="newHandler">What sends the request; <see cref="CreateHandler"/> when null.</param>
        /// <param name="timeLimit">How long the whole answer may take; five seconds when null.</param>
        public GitHubReleaseFeed(string version, Func<HttpMessageHandler>? newHandler = null, TimeSpan? timeLimit = null)
        {
            this.version = version;
            this.newHandler = newHandler ?? CreateHandler;
            this.timeLimit = timeLimit ?? DefaultTimeLimit;
        }

        /// <summary>A handler that follows no redirect, keeps no cookie and adds no tracing header.</summary>
        public static SocketsHttpHandler CreateHandler() => new()
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            ActivityHeadersPropagator = null
        };

        public async Task<ReleaseAnswer> AskAsync(CancellationToken cancel)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            deadline.CancelAfter(timeLimit);
            try
            {
                using var client = new HttpClient(newHandler(), disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
                using var request = new HttpRequestMessage(HttpMethod.Get, ListAddress);
                request.Headers.UserAgent.Add(new ProductInfoHeaderValue("OpenRT", version));
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);

                int status = (int)response.StatusCode;
                if (status is >= 300 and < 400)
                    return new ReleaseAnswer.Failed("ERR_UPDATE_REDIRECT", $"status {status}; a redirect is not followed");
                if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                    return new ReleaseAnswer.Failed("ERR_UPDATE_LIMITED", $"status {status}; GitHub takes no more questions for now");
                if (response.StatusCode != HttpStatusCode.OK)
                    return new ReleaseAnswer.Failed("ERR_UPDATE_STATUS", $"status {status}");

                byte[]? body = await ReadWithinLimit(response.Content, deadline.Token).ConfigureAwait(false);
                return body == null
                    ? new ReleaseAnswer.Failed("ERR_UPDATE_TOO_LARGE", $"the answer is longer than {MaxAnswerBytes} bytes")
                    : Read(Encoding.UTF8.GetString(body));
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                return new ReleaseAnswer.Failed("ERR_UPDATE_TIMEOUT", $"no whole answer within {timeLimit.TotalSeconds:0.###} s");
            }
            catch (HttpRequestException ex)
            {
                return new ReleaseAnswer.Failed("ERR_UPDATE_UNREACHABLE", ex.Message);
            }
            catch (IOException ex)
            {
                return new ReleaseAnswer.Failed("ERR_UPDATE_UNREACHABLE", ex.Message);
            }
            catch (JsonException ex)
            {
                return new ReleaseAnswer.Failed("ERR_UPDATE_ANSWER_INVALID", ex.Message);
            }
        }

        // Null when the content is longer than the limit, whatever length it claims to have.
        private static async Task<byte[]?> ReadWithinLimit(HttpContent content, CancellationToken cancel)
        {
            if (content.Headers.ContentLength > MaxAnswerBytes) return null;
            using var stream = await content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
            using var kept = new MemoryStream();
            var buffer = new byte[16 * 1024];
            while (true)
            {
                int read = await stream.ReadAsync(buffer, cancel).ConfigureAwait(false);
                if (read == 0) return kept.ToArray();
                if (kept.Length + read > MaxAnswerBytes) return null;
                kept.Write(buffer, 0, read);
            }
        }

        // A release counts when it is not a draft and its tag is "v" and a version; other tags name other things.
        private static ReleaseAnswer Read(string json)
        {
            using var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None, MaxDepth = 32 };
            if (JToken.ReadFrom(reader) is not JArray releases) return NotAList();

            SemanticVersion? newest = null;
            int ignored = 0;
            foreach (var item in releases)
            {
                if (item is not JObject release) return NotAList();
                if (release["draft"] is JValue { Value: true }) continue;
                if (release["tag_name"] is JValue { Value: string tag } && tag.StartsWith('v') && SemanticVersion.TryParse(tag[1..], out var version))
                {
                    if (version.CompareTo(newest) > 0) newest = version;
                }
                else
                {
                    ignored++;
                }
            }
            return new ReleaseAnswer.Listed(newest, ignored);
        }

        private static ReleaseAnswer NotAList() => new ReleaseAnswer.Failed("ERR_UPDATE_ANSWER_INVALID", "the answer is not a list of releases");
    }
}
