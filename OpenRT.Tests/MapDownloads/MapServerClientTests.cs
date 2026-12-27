using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.MapDownloads;

namespace OpenRT.Tests.MapDownloads
{
    [TestFixture]
    public class MapServerClientTests
    {
        private sealed class Answering : HttpMessageHandler
        {
            public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Answer { get; set; } =
                (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));

            public List<string> Asked { get; } = new();

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
            {
                Asked.Add(request.RequestUri!.AbsoluteUri);
                return Answer(request, cancel);
            }
        }

        private Answering handler = null!;
        private bool network;

        [SetUp]
        public void SetUp()
        {
            handler = new Answering();
            network = true;
        }

        [TearDown]
        public void TearDown() => handler.Dispose();

        private MapServerClient Client(bool allowHttp = false, TimeSpan? timeLimit = null) =>
            new(new Uri("https://maps.example.test/base/"), "1.2.3", allowHttp, () => handler, timeLimit, () => network);

        private void Answers(HttpStatusCode status, string body = "")
        {
            handler.Answer = (_, _) => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }

        private static MapFailure Failure<T>(MapAnswer<T> answer) => ((MapAnswer<T>.Failed)answer).Failure;

        private static T Value<T>(MapAnswer<T> answer) => ((MapAnswer<T>.Ok)answer).Value;

        private static string Page(JObject map) => new JObject
        {
            ["maps"] = new JArray(map),
            ["next"] = "c2",
            ["close_matches"] = new JArray(),
            ["a_member_from_later"] = 1
        }.ToString();

        private static JObject Sample()
        {
            var map = FakeMapServer.Listed(new FakeMap { ChartHashes = new() { new string('d', 64) } });
            map["game"] = "a game from later";
            map["modes"] = new JArray("12kquad");
            map["a_member_from_later"] = new JObject { ["x"] = 1 };
            return map;
        }

        [Test]
        public async Task AListIsReadWithItsUnknownGamesModesAndMembersKept()
        {
            Answers(HttpStatusCode.OK, Page(Sample()));
            using var client = Client();

            var page = Value(await client.ListAsync(new MapQuery(), null, default));

            var map = page.Maps.Single();
            Assert.That((map.Number, map.Game, map.Modes.Single(), page.Next), Is.EqualTo((4821L, "a game from later", "12kquad", "c2")));
            Assert.That(map.Added, Is.EqualTo(new DateOnly(2026, 12, 24)));
            Assert.That(map.Credits.Single().Name, Is.EqualTo("Invented Collector"));
            Assert.That(map.Difficulties.Single().Rating, Is.EqualTo(4.25));
            Assert.That(map.Cover, Is.Null);
            Assert.That((map.Music, map.PreviewMilliseconds), Is.EqualTo((new string('9', 64), (double?)41_500)));
            Assert.That(handler.Asked.Single(), Is.EqualTo("https://maps.example.test/base/api/v1/maps?limit=50&sort=newest"));
        }

        [Test]
        public async Task TextsAndSizesOfAListAreBounded()
        {
            var sent = Sample();
            sent["title"] = new string('t', 499) + "\U0001F600" + new string('t', 5000);
            sent["author"] = new string('a', 5000);
            sent["total_bytes"] = long.MaxValue;
            Answers(HttpStatusCode.OK, Page(sent));
            using var client = Client();

            var map = Value(await client.ListAsync(new MapQuery(), null, default)).Maps.Single();

            Assert.That((map.Title, map.Author.Length, map.TotalBytes), Is.EqualTo((new string('t', 499), 200, 1L << 40)));
        }

        [Test]
        public async Task CountsAreRead()
        {
            Answers(HttpStatusCode.OK, "{\"modes\":[{\"mode\":\"4k\",\"maps\":12}],\"games\":[{\"game\":\"osu\",\"maps\":12}]}");
            using var client = Client();

            var counts = Value(await client.CountsAsync(default));

            Assert.That((counts.Modes.Single(), counts.Games.Single()), Is.EqualTo((new ModeCount("4k", 12), new GameCount("osu", 12))));
        }

        [Test]
        public void AQueryNamesEveryFilterAsTheServerTakesIt()
        {
            var query = new MapQuery
            {
                Text = "  a&b  c=d  ",
                Game = "osu",
                Mode = "7k1s",
                MinRating = 1.5,
                MaxRating = 9,
                MinLengthSeconds = 60,
                MaxLengthSeconds = 240,
                Language = "English",
                IncludeExplicit = false,
                Sort = MapSort.Rating,
                Ascending = true
            };

            Assert.That(query.ToQueryString("x/y", 20), Is.EqualTo("limit=20&q=a%26b%20c%3Dd&game=osu&mode=7k1s&min_rating=1.5&max_rating=9" +
                "&min_length=60&max_length=240&language=English&explicit=false&sort=rating&order=asc&cursor=x%2Fy"));
        }

        [Test]
        public void ASearchIsCutToWhatTheServerTakes()
        {
            string words = string.Join(' ', Enumerable.Range(0, 30).Select(i => "w" + i)) + " W0";
            string long_ = string.Concat(Enumerable.Repeat("\U0001F600", 250));

            Assert.That(new MapQuery { Text = words }.ToQueryString(null, 1),
                Does.Contain("q=" + string.Join("%20", Enumerable.Range(0, 16).Select(i => "w" + i)) + "&"));
            Assert.That(new MapQuery { Text = long_ }.ToQueryString(null, 1),
                Does.Contain("q=" + Uri.EscapeDataString(string.Concat(Enumerable.Repeat("\U0001F600", 200))) + "&"));
        }

        [TestCase(HttpStatusCode.ServiceUnavailable, MapFault.Closed)]
        [TestCase(HttpStatusCode.TooManyRequests, MapFault.TooManyRequests)]
        [TestCase(HttpStatusCode.NotFound, MapFault.NotFound)]
        [TestCase(HttpStatusCode.Gone, MapFault.Gone)]
        [TestCase(HttpStatusCode.BadRequest, MapFault.Refused)]
        [TestCase(HttpStatusCode.InternalServerError, MapFault.Unreachable)]
        [TestCase(HttpStatusCode.Found, MapFault.Unreadable)]
        public async Task EveryStatusHasItsFailure(HttpStatusCode status, MapFault fault)
        {
            Answers(status, "{\"code\":\"ERR_PARAMETER_INVALID\"}");
            using var client = Client();

            var failure = Failure(await client.MapAsync(1, default));

            Assert.That(failure.Fault, Is.EqualTo(fault));
            if ((int)status >= 400) Assert.That(failure.Detail, Does.Contain("ERR_PARAMETER_INVALID"));
        }

        [TestCase("ERR_PARAMETER_INVALID", 0, true)]
        [TestCase("", 64, true)]
        [TestCase("", 65, false)]
        [TestCase("an invented passphrase", 0, false)]
        [TestCase("err_parameter", 0, false)]
        [TestCase("ERR_ONE\nERR_TWO", 0, false)]
        public async Task OnlyWhatHasTheFormOfACodeIsTakenFromARefusal(string code, int length, bool taken)
        {
            if (length > 0) code = new string('A', length);
            handler.Answer = (_, _) => Task.FromResult(FakeMapServer.Status(HttpStatusCode.BadRequest, code: code));
            using var client = Client();

            var failure = Failure(await client.CountsAsync(default));

            Assert.That(failure.Detail, Is.EqualTo(taken ? "status 400, " + code : "status 400"));
        }

        [Test]
        public async Task ARequestTheServerGaveUpOnIsWaitedOutLikeOneTooMany()
        {
            handler.Answer = (_, _) => Task.FromResult(FakeMapServer.Status(HttpStatusCode.ServiceUnavailable,
                TimeSpan.FromSeconds(3), "ERR_REQUEST_TIMEOUT"));
            using var client = Client();

            var failure = Failure(await client.CountsAsync(default));

            Assert.That((failure.Fault, failure.RetryAfter), Is.EqualTo((MapFault.TooManyRequests, (TimeSpan?)TimeSpan.FromSeconds(3))));
        }

        [Test]
        public async Task AMusicFileIsReadInPartsAtTheAddressTheServerNames()
        {
            handler.Answer = (request, _) => Task.FromResult(request.RequestUri!.Host != "files.example.test"
                ? Redirect("https://files.example.test/m?key=1")
                : new HttpResponseMessage(HttpStatusCode.PartialContent)
                {
                    Content = new ByteArrayContent(new byte[] { 7, 8 })
                    {
                        Headers = { ContentRange = new System.Net.Http.Headers.ContentRangeHeaderValue(40, 41, 100) }
                    }
                });
            using var client = Client();

            var address = Value(await client.AddressAsync(new string('9', 64), default));
            using var content = Value(await client.OpenFileAsync(address, 40, null, default));

            Assert.That((content.From, content.Length), Is.EqualTo((40L, (long?)2)));
        }

        [TestCase(null, 5)]
        [TestCase(12, 12)]
        [TestCase(0, 1)]
        [TestCase(999_999, 3600)]
        public async Task TheWaitTheServerAsksForIsKeptWithinReason(int? asked, int expected)
        {
            handler.Answer = (_, _) => Task.FromResult(FakeMapServer.Status(HttpStatusCode.TooManyRequests,
                asked is { } seconds ? TimeSpan.FromSeconds(seconds) : null));
            using var client = Client();

            Assert.That(Failure(await client.CountsAsync(default)).RetryAfter, Is.EqualTo(TimeSpan.FromSeconds(expected)));
        }

        [TestCase("")]
        [TestCase("<html>")]
        [TestCase("[]")]
        [TestCase("{\"maps\":[{}],\"close_matches\":[]}")]
        [TestCase("{\"maps\":{},\"close_matches\":[]}")]
        [TestCase("{\"maps\":[]}")]
        public async Task AnAnswerThatCannotBeReadIsSaidToBeSo(string body)
        {
            Answers(HttpStatusCode.OK, body);
            using var client = Client();

            Assert.That(Failure(await client.ListAsync(new MapQuery(), null, default)).Fault, Is.EqualTo(MapFault.Unreadable));
        }

        [Test]
        public async Task AnAnswerWithAWrongKindOfMemberCannotBeRead()
        {
            var map = Sample();
            map["number"] = "4821";
            Answers(HttpStatusCode.OK, Page(map));
            using var client = Client();

            Assert.That(Failure(await client.ListAsync(new MapQuery(), null, default)).Fault, Is.EqualTo(MapFault.Unreadable));
        }

        [Test]
        public async Task AnAnswerLongerThanTheLimitIsNotRead()
        {
            Answers(HttpStatusCode.OK, new string(' ', MapServerClient.MaxListBytes + 1));
            using var client = Client();

            var failure = Failure(await client.ListAsync(new MapQuery(), null, default));

            Assert.That((failure.Fault, failure.Code), Is.EqualTo((MapFault.Unreadable, "ERR_MAPS_ANSWER_TOO_LARGE")));
        }

        [Test]
        public async Task NoNetworkAndNoNameAreBeingOffline()
        {
            using var client = Client();
            handler.Answer = (_, _) => throw new HttpRequestException(HttpRequestError.NameResolutionError, "no such host");
            Assert.That(Failure(await client.CountsAsync(default)).Fault, Is.EqualTo(MapFault.Offline));

            handler.Answer = (_, _) => throw new HttpRequestException("down", new SocketException((int)SocketError.NetworkUnreachable));
            Assert.That(Failure(await client.CountsAsync(default)).Fault, Is.EqualTo(MapFault.Offline));

            handler.Answer = (_, _) => throw new HttpRequestException("refused", new SocketException((int)SocketError.ConnectionRefused));
            Assert.That(Failure(await client.CountsAsync(default)).Fault, Is.EqualTo(MapFault.Unreachable));

            network = false;
            Assert.That(Failure(await client.CountsAsync(default)).Fault, Is.EqualTo(MapFault.Offline));
        }

        [Test]
        public async Task AnAnswerThatDoesNotComeInTimeIsAServerNotReached()
        {
            handler.Answer = async (_, cancel) =>
            {
                await Task.Delay(Timeout.Infinite, cancel);
                return new HttpResponseMessage();
            };
            using var client = Client(timeLimit: TimeSpan.FromMilliseconds(50));

            var failure = Failure(await client.CountsAsync(default));

            Assert.That((failure.Fault, failure.Code), Is.EqualTo((MapFault.Unreachable, "ERR_MAPS_TIMEOUT")));
        }

        [Test]
        public void ACancelledQuestionThrows()
        {
            using var client = Client();
            using var cancel = new CancellationTokenSource();
            cancel.Cancel();
            handler.Answer = (_, token) => Task.FromCanceled<HttpResponseMessage>(token);

            Assert.That(async () => await client.CountsAsync(cancel.Token), Throws.InstanceOf<OperationCanceledException>());
        }

        private static HttpResponseMessage Redirect(string to)
        {
            var response = new HttpResponseMessage(HttpStatusCode.TemporaryRedirect);
            response.Headers.Location = new Uri(to, UriKind.RelativeOrAbsolute);
            return response;
        }

        [Test]
        public async Task APictureIsFetchedThroughTheRedirectAndChecked()
        {
            byte[] picture = Encoding.UTF8.GetBytes("a picture");
            string sha = FakeMapServer.Hash(picture);
            handler.Answer = (request, _) => Task.FromResult(request.RequestUri!.Host == "files.example.test"
                ? new HttpResponseMessage { Content = new ByteArrayContent(picture) }
                : Redirect("https://files.example.test/p?key=1"));
            using var client = Client();

            Assert.That(Value(await client.PictureAsync(sha, default)), Is.EqualTo(picture));
            Assert.That(Failure(await client.PictureAsync(new string('e', 64), default)).Code, Is.EqualTo("ERR_MAPS_PICTURE_DAMAGED"));
            Assert.That(Failure(await client.PictureAsync("../maps", default)).Fault, Is.EqualTo(MapFault.Refused));
        }

        [Test]
        public async Task ARedirectWithoutEncryptionIsNotFollowedInARelease()
        {
            handler.Answer = (_, _) => Task.FromResult(Redirect("http://files.example.test/p"));
            using var client = Client();

            var failure = Failure(await client.PictureAsync(new string('e', 64), default));

            Assert.That(failure.Code, Is.EqualTo("ERR_MAPS_ADDRESS_INSECURE"));
            Assert.That(handler.Asked, Has.Count.EqualTo(1));
            Assert.That(Failure(await client.OpenFileAsync(new Uri("http://files.example.test/f"), 0, null, default)).Code,
                Is.EqualTo("ERR_MAPS_ADDRESS_INSECURE"));
        }

        [Test]
        public void TheConnectionFollowsNoRedirectKeepsNoCookieAndAddsNoTrace()
        {
            using var handler = MapServerClient.CreateHandler();

            Assert.That((handler.AllowAutoRedirect, handler.UseCookies, handler.Credentials, handler.ActivityHeadersPropagator),
                Is.EqualTo((false, false, (ICredentials?)null, (System.Diagnostics.DistributedContextPropagator?)null)));
        }

        [TestCase("93.184.215.14", true)]
        [TestCase("2606:2800:21f:cb07:6820:80da:af6b:8b2c", true)]
        [TestCase("::ffff:93.184.215.14", true)]
        [TestCase("64:ff9b::5db8:d70e", true)]
        [TestCase("0.0.0.0", false)]
        [TestCase("10.1.2.3", false)]
        [TestCase("100.64.0.1", false)]
        [TestCase("127.0.0.1", false)]
        [TestCase("169.254.169.254", false)]
        [TestCase("172.31.255.255", false)]
        [TestCase("192.168.1.1", false)]
        [TestCase("198.19.0.1", true)]
        [TestCase("224.0.0.1", false)]
        [TestCase("255.255.255.255", false)]
        [TestCase("::", false)]
        [TestCase("::1", false)]
        [TestCase("fc00::1", false)]
        [TestCase("fd12:3456::1", false)]
        [TestCase("fe80::1", false)]
        [TestCase("fec0::1", false)]
        [TestCase("ff02::1", false)]
        [TestCase("::ffff:127.0.0.1", false)]
        [TestCase("::ffff:192.168.0.1", false)]
        [TestCase("64:ff9b::a00:1", false)]
        [TestCase("2002:7f00:1::", false)]
        [TestCase("2001:db8::1", false)]
        [TestCase("2001::1", false)]
        public void PrivateAndSpecialAddressesAreNotPublic(string address, bool expected) =>
            Assert.That(MapServerClient.IsPublic(IPAddress.Parse(address)), Is.EqualTo(expected));

        // These addresses are this computer's own, or are refused before a connection is tried: no test asks the network.
        [TestCase("https://127.0.0.1:9/")]
        [TestCase("https://[::1]:9/")]
        [TestCase("https://[::ffff:10.0.0.1]:9/")]
        [TestCase("https://localhost:9/")]
        public async Task AnAddressThatIsNotPublicIsNotConnectedTo(string address)
        {
            using var client = new MapServerClient(new Uri(address), "1.2.3", allowHttp: false, () =>
            {
                var direct = MapServerClient.CreateHandler();
                direct.UseProxy = false;
                return direct;
            }, networkAvailable: () => true);

            var failure = Failure(await client.CountsAsync(default));

            Assert.That((failure.Fault, failure.Code), Is.EqualTo((MapFault.Unreadable, "ERR_MAPS_ADDRESS_PRIVATE")));
        }

        [Test]
        public async Task ADevelopersBuildAndTheServerThePlayerNamedReachThisComputer([Values] bool developer)
        {
            var named = new Uri("https://127.0.0.1:9/");
            using var client = new MapServerClient(named, "1.2.3", allowHttp: false, () =>
            {
                var direct = developer ? MapServerClient.CreateHandler(allowPrivate: true) : MapServerClient.CreateHandler(playersServer: named);
                direct.UseProxy = false;
                return direct;
            }, networkAvailable: () => true);

            var failure = Failure(await client.CountsAsync(default));

            Assert.That(failure.Code, Is.EqualTo("ERR_MAPS_UNREACHABLE"), "the connection was tried");
        }

        // A proxy on this computer, which leaves every address out or none.
        private sealed class Proxy : IWebProxy
        {
            private readonly bool leavesOut;

            public Proxy(bool leavesOut) => this.leavesOut = leavesOut;

            public ICredentials? Credentials { get; set; }

            public Uri GetProxy(Uri destination) => new("http://127.0.0.1:9/");

            public bool IsBypassed(Uri host) => leavesOut;
        }

        [Test]
        public async Task AProxyIsReachedWhereverItIsAndWhatItLeavesOutIsStillChecked([Values] bool leftOut)
        {
            var server = new Uri(leftOut ? "https://127.0.0.1:9/" : "https://maps.example.test/");
            using var client = new MapServerClient(server, "1.2.3", allowHttp: false, () =>
            {
                var handler = MapServerClient.CreateHandler();
                handler.Proxy = new Proxy(leftOut);
                return handler;
            }, networkAvailable: () => true);

            var failure = Failure(await client.CountsAsync(default));

            Assert.That(failure.Code, Is.EqualTo(leftOut ? "ERR_MAPS_ADDRESS_PRIVATE" : "ERR_MAPS_UNREACHABLE"));
        }

        [TestCase(null, null, false, null)]
        [TestCase("", "  ", false, null)]
        [TestCase("https://maps.example.test", null, false, "https://maps.example.test/")]
        [TestCase("https://maps.example.test/a", "", false, "https://maps.example.test/a/")]
        [TestCase("https://maps.example.test", "https://other.example.test/", false, "https://other.example.test/")]
        [TestCase(null, "https://maps.example.test", false, "https://maps.example.test/")]
        [TestCase("http://maps.example.test", null, false, null)]
        [TestCase("http://localhost:8080", null, true, "http://localhost:8080/")]
        [TestCase("file:///tmp/maps", null, true, null)]
        [TestCase("maps.example.test", null, false, null)]
        [TestCase("https://user:word@maps.example.test", null, false, null)]
        [TestCase("https://maps.example.test/?key=1", null, false, null)]
        [TestCase("https://maps.example.test", "not an address", false, null)]
        public void TheAddressComesFromTheBuildOrTheEnvironment(string? built, string? overridden, bool allowHttp, string? expected)
        {
            var log = new List<string>();

            var address = MapServerAddress.Resolve(built, overridden, allowHttp, log.Add);

            Assert.That(address?.AbsoluteUri, Is.EqualTo(expected));
            Assert.That(log.Any(line => line.Contains("word", StringComparison.Ordinal)), Is.False);
        }

        [Test]
        public void TheSourceNamesNoServer()
        {
            string? fromEnvironment = Environment.GetEnvironmentVariable("MapServerAddress");
            Assume.That(fromEnvironment, Is.Null.Or.Empty, "a build that was given an address holds it");

            Assert.That(MapServerAddress.Resolve(null, null, false, _ => { }), Is.Null);
            Assert.That(typeof(MapServerAddress).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Select(a => a.Key),
                Has.None.EqualTo(MapServerAddress.BuildKey));
        }
    }
}
