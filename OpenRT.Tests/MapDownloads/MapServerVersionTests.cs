using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using Newtonsoft.Json.Linq;
using OpenRT.Accounts;
using OpenRT.MapDownloads;
using OpenRT.Snapshots;

namespace OpenRT.Tests.MapDownloads
{
    /// <summary>
    /// The version of the interface in every request to the server, the answer that the game is too old, and the examples of
    /// <c>docs/versions/map-server.md</c>.
    /// </summary>
    [TestFixture]
    public class MapServerVersionTests
    {
        private bool network;
        private FakeMapServer server = null!;
        private ServerSession session = null!;
        private MapServerClient maps = null!;
        private AccountClient account = null!;

        [SetUp]
        public void SetUp()
        {
            network = true;
            server = new FakeMapServer();
            session = new ServerSession();
            var address = new Uri(FakeMapServer.Address);
            maps = new MapServerClient(address, "1.2.3", allowHttp: false, () => server, networkAvailable: () => network) { Session = session };
            account = new AccountClient(address, "1.2.3", session, () => server, networkAvailable: () => network);
        }

        [TearDown]
        public void TearDown()
        {
            maps.Dispose();
            account.Dispose();
            server.Dispose();
        }

        // Every question the game can ask, found by its form, so that a new one is among them by itself.
        private static IEnumerable<TestCaseData> Questions() =>
            typeof(IMapServer).GetMethods().Concat(typeof(AccountClient).GetMethods())
                .Where(m => typeof(Task).IsAssignableFrom(m.ReturnType))
                .Select(m => new TestCaseData(m).SetArgDisplayNames(m.DeclaringType!.Name + "." + m.Name));

        private static object Sample(ParameterInfo parameter)
        {
            var kind = parameter.ParameterType;
            return kind == typeof(string) ? new string('a', 64)
                : kind == typeof(long) ? 4821L
                : kind == typeof(MapQuery) ? new MapQuery()
                : kind == typeof(Uri) ? new Uri($"https://{FakeMapServer.FilesHost}/files/a")
                : kind == typeof(SessionToken) ? SessionToken.From("ortg_invented")!
                : kind == typeof(CancellationToken) ? CancellationToken.None
                : throw new AssertionException($"{parameter.Member.Name} takes a {kind.Name}; give it a sample here");
        }

        [TestCaseSource(nameof(Questions))]
        public async Task EveryRequestToTheServerNamesTheVersionOfTheInterface(MethodInfo question)
        {
            object asked = question.DeclaringType == typeof(IMapServer) ? maps : account;

            await (Task)question.Invoke(asked, question.GetParameters().Select(Sample).ToArray())!;

            Assert.That(server.Requests, Is.Not.Empty);
            Assert.Multiple(() =>
            {
                Assert.That(server.Requests.Where(a => !a.ForFile).Select(a => a.InterfaceVersion),
                    Is.All.EqualTo(MapServerRequests.InterfaceVersion));
                Assert.That(server.FileRequests.Select(a => a.InterfaceVersion), Is.All.Null, "a file can lie anywhere");
            });
        }

        [Test]
        public async Task AGameThatIsTooOldIsToldApartFromAServerThatIsAwayAndFromOneThatDoesNotKnowTheVersion()
        {
            Assert.That(await CallAsync("counts"), Is.EqualTo("30k 0, rhythmtyper 0"), "a server that does not look at the version");

            server.Intercept = _ => FakeMapServer.TooOld();
            Assert.That(await CallAsync("counts"), Is.EqualTo(nameof(MapFault.GameTooOld)));
            server.Intercept = _ => FakeMapServer.Status(HttpStatusCode.BadRequest, code: "ERR_API_VERSION_UNKNOWN");
            Assert.That(await CallAsync("counts"), Is.EqualTo(nameof(MapFault.Refused)));
            server.Intercept = _ => FakeMapServer.Status(HttpStatusCode.BadRequest, code: "ERR_FROM_LATER");
            Assert.That(await CallAsync("counts"), Is.EqualTo(nameof(MapFault.Refused)));
            server.Intercept = _ => FakeMapServer.Status(HttpStatusCode.BadRequest);
            Assert.That(await CallAsync("counts"), Is.EqualTo(nameof(MapFault.Refused)));
            server.Intercept = _ => throw new HttpRequestException("the connection was refused");
            Assert.That(await CallAsync("counts"), Is.EqualTo(nameof(MapFault.Unreachable)));
            network = false;
            Assert.That(await CallAsync("counts"), Is.EqualTo(nameof(MapFault.Offline)));
        }

        [Test]
        public async Task ThePlaceOfAFileCannotSayThatTheGameIsTooOld()
        {
            server.Intercept = _ => FakeMapServer.TooOld();

            var answer = await maps.OpenFileAsync(new Uri($"https://{FakeMapServer.FilesHost}/files/a"), 0, null, default);

            Assert.That(ResultOf(answer, _ => "a file"), Is.EqualTo(nameof(MapFault.Refused)));
        }

        // ---------------------------------------------------------------- the examples

        private static JObject Example(string file)
        {
            string path = Path.Combine(SourceCheckout.FindRoot(AppContext.BaseDirectory)!, "OpenRT.Tests", "Fixtures", "Versions",
                "map-server", MapServerRequests.InterfaceVersion, file);
            Assert.That(File.Exists(path), Is.True, $"There are no examples of {MapServerRequests.InterfaceVersion}: {path}");
            return JObject.Parse(File.ReadAllText(path));
        }

        [Test]
        public async Task TheGameSendsTheRequestsOfTheExamples()
        {
            var example = Example("requests.json");
            var expected = example["requests"]!.Cast<JObject>().ToList();

            foreach (var request in expected) await CallAsync((string)request["call"]!);

            var sent = server.Requests;
            Assert.That(sent, Has.Count.EqualTo(expected.Count));
            Assert.Multiple(() =>
            {
                foreach (var (request, asked) in expected.Zip(sent))
                {
                    string call = (string)request["call"]!;
                    Assert.That((asked.Method.Method, asked.Address.AbsoluteUri),
                        Is.EqualTo(((string)request["method"]!, FakeMapServer.Address + (string)request["address"]!)), call);
                    Assert.That(asked.InterfaceVersion, Is.EqualTo((string)example["version"]!), call);
                    Assert.That(JToken.DeepEquals(asked.Body == null ? null : JObject.Parse(asked.Body), request["body"]), Is.True, $"{call}: the body");
                }
            });
        }

        [Test]
        public async Task TheGameReadsTheAnswersOfTheExamplesAsTheySay()
        {
            var read = new List<(string About, string Result, string Expected)>();
            foreach (var example in Example("answers.json")["answers"]!)
            {
                server.Intercept = _ => new HttpResponseMessage((HttpStatusCode)(int)example["status"]!)
                {
                    Content = new StringContent(example["body"]!.ToString(), Encoding.UTF8, "application/json")
                };
                read.Add(((string)example["about"]!, await CallAsync((string)example["call"]!), (string)example["result"]!));
            }

            Assert.That(read, Is.Not.Empty);
            Assert.Multiple(() =>
            {
                foreach (var (about, result, expected) in read) Assert.That(result, Is.EqualTo(expected), about);
            });
        }

        // Asks one of the questions of the examples and says in a line what the game made of the answer.
        private async Task<string> CallAsync(string call)
        {
            var token = SessionToken.From("ortg_invented")!;
            return call switch
            {
                "list" => ResultOf(await maps.ListAsync(new MapQuery(), null, default), page => $"{page.Maps.Count} maps"),
                "counts" => ResultOf(await maps.CountsAsync(default), counts => string.Join(", ",
                    counts.Modes.Select(m => $"{m.Mode} {m.Maps}").Concat(counts.Games.Select(g => $"{g.Game} {g.Maps}")))),
                "map" => ResultOf(await maps.MapAsync(4821, default), map => map.Title),
                "files" => ResultOf(await maps.FilesAsync(4821, 2, default), files => $"{files.Files.Count} files"),
                "address" => ResultOf(await maps.AddressAsync(new string('a', 64), default), address => address.AbsoluteUri),
                "sign-in" => ResultOf(await account.SignInAsync("Invented_Player", "an invented passphrase", "OpenRT on Linux", default), made => made.Name),
                "account" => ResultOf(await account.MeAsync(token, default), who => $"{who.Name}, {who.Standing}, {who.Downloads?.Left} left"),
                "sign-out" => ResultOf(await account.EndAsync(token, default), _ => "signed out"),
                "sign-out-everywhere" => ResultOf(await account.EndAllAsync(token, default), _ => "signed out everywhere"),
                _ => throw new AssertionException($"no question is called '{call}'")
            };
        }

        private static string ResultOf<T>(MapAnswer<T> answer, Func<T, string> say) => answer switch
        {
            MapAnswer<T>.Ok ok => say(ok.Value),
            MapAnswer<T>.Failed failed => failed.Failure.Fault.ToString(),
            _ => throw new AssertionException("neither an answer nor a failure")
        };
    }
}
