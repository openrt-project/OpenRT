using System.Net.Http;
using System.Reflection;
using OpenRT.Accounts;
using OpenRT.Audio;
using OpenRT.MapDownloads;
using OpenRT.Rating;
using OpenRT.Tests.Accounts;
using OpenRT.Threading;
using OpenRT.Tests.MapDownloads;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// The page of maps in the game itself: its entry of the menu rail, the keys that open and leave it, and the game's update
    /// step while a server is slow.
    /// </summary>
    [TestFixture]
    public class GetMapsGameTests
    {
        /// <summary>A server that answers nothing until it is let go.</summary>
        private sealed class SlowServer : HttpMessageHandler
        {
            private readonly HttpMessageInvoker answers;
            private readonly Task until;

            public SlowServer(HttpMessageHandler answers, Task until)
            {
                this.answers = new HttpMessageInvoker(answers, disposeHandler: false);
                this.until = until;
            }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
            {
                await until.WaitAsync(cancel);
                return await answers.SendAsync(request, cancel);
            }
        }

        private readonly string root = Path.Combine(Path.GetTempPath(), "openrt-get-maps-" + Guid.NewGuid().ToString("N"));
        private TaskCompletionSource answering = null!;
        private FakeMapServer server = null!;
        private ScreenRig? rig;

        // The tests share one instance of this class, so each gets a server of its own that has not been let go yet.
        [SetUp]
        public void SetUp()
        {
            Directory.CreateDirectory(root);
            answering = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            server = new FakeMapServer();
        }

        [TearDown]
        public void TearDown()
        {
            answering.TrySetResult();
            rig?.Dispose();
            rig = null;
            server.Dispose();
            if (Directory.Exists(root)) WindowsFileLock.Retry(() => Directory.Delete(root, recursive: true));
        }

        private ScreenRig Rig(bool slow = false, bool accounts = false)
        {
            var handler = slow ? (HttpMessageHandler)new SlowServer(server, answering.Task) : server;
            var address = new Uri(FakeMapServer.Address);
            var session = new ServerSession();
            var client = new MapServerClient(address, "1.2.3", allowHttp: false, () => handler,
                timeLimit: TimeSpan.FromMinutes(10), networkAvailable: () => true) { Session = session };
            var environment = new DownloadEnvironment(() => DateTimeOffset.UtcNow, (_, cancel) => Task.Delay(1, cancel),
                TimeSpan.FromMinutes(5), () => true, Windows: false);
            var account = accounts
                ? new AccountService(new AccountClient(address, "1.2.3", session, () => handler, networkAvailable: () => true), session,
                    new TestKeyring(), FakeMapServer.Address, "OpenRT on Linux", environment.Clock, _ => { })
                : null;
            rig = new ScreenRig(maps: new MapDownloadService(client, root, new TestDisk(), environment, _ => { }, account));
            // The update step of the game asks for ratings and for the window's shape, which the rig's screens never do. The
            // shape of a capture stands in for the window, so that the step runs without a graphics device.
            rig.Set("odRatings", new OdOverrideRatings());
            var shape = typeof(Game).GetNestedType("WindowShape", BindingFlags.NonPublic)!;
            rig.Set("snapshotShape", Activator.CreateInstance(shape, 1920u, 1080u));
            return rig;
        }

        private static GetMapsScreen Page(ScreenRig rig) => rig.Get<GetMapsScreen>("getMapsScreen");

        private static int Entry => MenuRail.IndexOf(RailDestination.GetMaps);

        [Test]
        public void TheRailHasTheEntryOnlyWithAMapServer()
        {
            using (var without = new ScreenRig())
            {
                Assert.That(Entry, Is.EqualTo(-1));
                Assert.That(without.Get<object?>("getMapsScreen"), Is.Null);
            }

            Rig();
            Assert.That(Entry, Is.EqualTo(2), "after Play and Music");
        }

        [Test]
        public void TheEntryOpensThePageAndEscLeavesIt()
        {
            var rig = Rig();
            rig.Call("OpenFromRail", Entry);
            rig.Call("UpdateStep", 1.0);

            Assert.That(Page(rig).IsOpen, Is.True);
            Assert.That(rig.Call("ActiveRailEntry"), Is.EqualTo(RailDestination.GetMaps));

            // Typed on the page, so song select under it hears nothing.
            rig.Type("abc");
            Assert.That(Page(rig).Query, Is.EqualTo("abc"));
            Assert.That(rig.Get<string>("searchQuery"), Is.Empty);

            rig.Press(Key.Escape);
            Assert.That(Page(rig).IsOpen, Is.True, "the first Esc clears the search");
            rig.Press(Key.Escape);
            Assert.That(Page(rig).IsOpen, Is.False);
        }

        [Test]
        public void TypingOnTheSignInCardWorksNoKeyOfTheMenus()
        {
            var rig = Rig(accounts: true);
            rig.Call("OpenGetMaps");
            rig.Call("UpdateStep", 1.0);

            Assert.That(Page(rig).Focus, Is.EqualTo(GetMapsFocus.SignInName));
            rig.Type("m p 5");
            Assert.That(Page(rig).IsOpen, Is.True, "no letter or space of the name is a key of the menus");
            rig.Press(Key.Tab);
            rig.Type("o j k");
            Assert.That(Page(rig).TypesInACardField, Is.True);
            // AltGr as Windows reports it: the letter it types arrives on its own, and Control with its key opens nothing.
            rig.Press(Key.O, ModifierKeys.Control | ModifierKeys.Alt);
            rig.Press(Key.M, ModifierKeys.Control | ModifierKeys.Alt);
            rig.Call("UpdateStep", 1.0);

            var card = Page(rig).Model!.SignIn!;
            Assert.Multiple(() =>
            {
                Assert.That(card.Name, Is.EqualTo("m p 5"));
                Assert.That(card.Password.Length, Is.EqualTo(5));
                Assert.That(Page(rig).IsOpen, Is.True);
                Assert.That(rig.Get<MusicScreen>("musicScreen").IsOpen, Is.False);
                Assert.That(rig.PanelOpen, Is.False);
                Assert.That(rig.Get<string>("searchQuery"), Is.Empty);
            });
            rig.Press(Key.Escape);
            Assert.That(Page(rig).IsOpen, Is.False);
        }

        [Test]
        public void TheOtherScreensTakeItsPlaceAndItTakesTheirs()
        {
            var rig = Rig();
            rig.Call("OpenGetMaps");

            rig.Press(Key.M, ModifierKeys.Control);
            Assert.That(Page(rig).IsOpen, Is.False);
            Assert.That(rig.Get<MusicScreen>("musicScreen").IsOpen, Is.True);

            rig.Call("OpenGetMaps");
            Assert.That(rig.Get<MusicScreen>("musicScreen").IsOpen, Is.False);
            rig.Press(Key.O, ModifierKeys.Control);
            Assert.That(Page(rig).IsOpen, Is.False);
            Assert.That(rig.PanelOpen, Is.True);
        }

        [Test]
        public void TheRailCountsTheDownloadsThatGoOnWithoutThePage()
        {
            var rig = Rig();
            var map = DownloadWorld.RhythmTyper();
            server.Maps[map.Number] = map;
            var never = new TaskCompletionSource();
            server.Hold = (0, never.Task);
            rig.Call("OpenGetMaps");
            HangGuard.Until(() =>
            {
                rig.Call("UpdateStep", 1.0);
                return Page(rig).Model is { Page: GetMapsPage.Results };
            }, "the list");
            rig.Press(Key.Enter);
            rig.Press(Key.Escape);
            Assert.That(Page(rig).IsOpen, Is.False);

            HangGuard.Until(() =>
            {
                rig.Call("UpdateStep", 1.0);
                return MenuRail.MapsWaiting == 1;
            }, "the number on the rail");
            never.SetResult();
            HangGuard.Until(() =>
            {
                rig.Call("UpdateStep", 1.0);
                return MenuRail.MapsWaiting == 0;
            }, "the download to finish");
        }

        [Test]
        public void NoUpdateStepWaitsForASlowServerWhileTwoThousandMapsAreScrolled()
        {
            server.Intercept = request => request.RequestUri!.AbsolutePath == "/api/v1/maps"
                ? GetMapsWorld.Listing(2000, request.RequestUri!) : null;
            var rig = Rig(slow: true);
            // The server answers only when this test lets it, so a step that waited for an answer would never return. The timer
            // is there so that such a fault ends in a failure and not in a hang.
            bool letGoByTimer = false;
            using var release = new Timer(_ =>
            {
                letGoByTimer = !answering.Task.IsCompleted;
                answering.TrySetResult();
            }, null, HangGuard.Limit, Timeout.InfiniteTimeSpan);
            void Step() => rig.Call("UpdateStep", 1.0);

            rig.Call("OpenGetMaps");
            for (int i = 0; i < 100; i++) Step();
            // Keys while nothing has answered: each is handled in a step, which must not wait either.
            foreach (var key in new[] { Key.Tab, Key.Tab, Key.Down, Key.Up, Key.PageDown, Key.Space }) rig.Press(key);
            for (int i = 0; i < 100; i++) Step();
            Assert.That(Page(rig).Model!.Page, Is.EqualTo(GetMapsPage.Loading), "nothing has been answered");
            Assert.That(letGoByTimer, Is.False, "a step waited for the server");

            answering.TrySetResult();
            HangGuard.Until(() =>
            {
                if (Page(rig).Model is { Cards.Count: > 0 })
                {
                    Page(rig).HandleKey(Key.Tab, ModifierKeys.None);
                    while (Page(rig).Focus != GetMapsFocus.List) Page(rig).HandleKey(Key.Tab, ModifierKeys.None);
                    Page(rig).HandleKey(Key.End, ModifierKeys.None);
                }
                Step();
                return Page(rig).Model!.Cards.Count == 2000;
            }, "two thousand maps to be scrolled through");
            // What a step costs with that many maps is held by GetMapsScreenTests.AStepOfAScrollCostsNoMoreWithFortyTimesTheMaps.
        }

        [Test]
        public void APlayCostsNothingOfThePageOrItsQueue()
        {
            var map = DownloadWorld.RhythmTyper();
            server.Maps[map.Number] = map;
            var never = new TaskCompletionSource();
            server.Hold = (0, never.Task);
            var rig = Rig();
            var service = rig.Get<MapDownloadService>("mapDownloads");
            rig.Call("OpenGetMaps");
            HangGuard.Until(() =>
            {
                rig.Call("UpdateStep", 1.0);
                return Page(rig).Model is { Page: GetMapsPage.Results };
            }, "the list");
            rig.Press(Key.Enter);
            HangGuard.Until(() =>
            {
                rig.Call("UpdateStep", 1.0);
                return MenuRail.MapsWaiting == 1;
            }, "the number on the rail");

            rig.Screen = ScreenState.Gameplay;
            rig.Call("UpdateGetMaps");
            Assert.That(Page(rig).IsOpen, Is.False, "a play leaves no page open behind it");
            int built = service.Downloads.SnapshotsBuilt;
            for (int i = 0; i < 20; i++)
            {
                // Changes the queue, which anything that reads it would have to read again.
                service.Downloads.Pause(map.Number);
                rig.Call("UpdateGetMaps");
                service.Downloads.Resume(map.Number);
                rig.Call("UpdateGetMaps");
            }
            Assert.That(service.Downloads.SnapshotsBuilt, Is.EqualTo(built));

            rig.Screen = ScreenState.SongSelect;
            rig.Call("UpdateGetMaps");
            Assert.That(service.Downloads.SnapshotsBuilt, Is.GreaterThan(built), "the rail counts again");
            never.SetResult();
        }

        // A server that fails leaves the player online, so only a missing connection is named as one.
        [TestCase(MapFault.Offline, true)]
        [TestCase(MapFault.Unreachable, false)]
        [TestCase(MapFault.Closed, false)]
        [TestCase(null, false)]
        public void AFailedPreviewNamesTheConnectionOnlyWhenThereIsNone(MapFault? fault, bool offline)
        {
            var rig = Rig();

            rig.Call("PreviewFailed", fault);

            var notices = (List<NotificationToast>)ScreenRig.Peek(rig.Toasts, "activeToasts")!;
            Assert.That(notices.Select(n => n.Description),
                Is.EqualTo(new[] { offline ? Texts.GetMaps.PreviewOffline() : Texts.GetMaps.PreviewFailed() }));
        }

        [Test]
        public void APreviewThatAGameTooOldCannotHaveSaysWhereTheUpdateIs()
        {
            var rig = Rig();

            rig.Call("PreviewFailed", (MapFault?)MapFault.GameTooOld);

            var notices = (List<NotificationToast>)ScreenRig.Peek(rig.Toasts, "activeToasts")!;
            Assert.That(notices.Select(n => n.Description), Is.EqualTo(new[] { Texts.Common.GameTooOldNotice() }));
        }

        [Test]
        public void AQuitDuringAPreviewEndsItAfterTheUpdateThread()
        {
            server.Intercept = request => PreviewMusicFiles.Answer(request, PreviewMusicFiles.SilentMp3(30));
            var map = DownloadWorld.RhythmTyper();
            server.Maps[map.Number] = map;
            var game = Rig();
            game.Call("OpenGetMaps");
            var preview = (MapPreviewPlayer)ScreenRig.Peek(Page(game), "preview")!;
            HangGuard.Until(() =>
            {
                game.Call("UpdateStep", 1.0);
                return Page(game).Model is { Page: GetMapsPage.Results };
            }, "the list");
            game.Press(Key.Space);
            HangGuard.Until(() =>
            {
                game.Call("UpdateStep", 1.0);
                return preview.Sounding;
            }, "the preview to sound");

            // An update thread that is in the middle of a step.
            using var inStep = new ManualResetEventSlim();
            using var stepEnds = new ManualResetEventSlim();
            var threads = new ThreadRunner(_ =>
            {
                inStep.Set();
                stepEnds.Wait();
            }, _ => { }, _ => { });
            threads.Start();
            HangGuard.Wait(inStep, "the update thread");
            game.Set("threadRunner", threads);
            rig = null;
            var quit = Task.Run(game.Dispose);
            // Gives a quit that ends the preview or the downloads under the running step the time to do so.
            Thread.Sleep(300);
            bool sounding = preview.Sounding;
            // A queue that has been disposed takes nothing more.
            var downloads = game.Get<MapDownloadService>("mapDownloads").Downloads;
            var later = DownloadWorld.RhythmTyper(number: 2);
            downloads.Add(MapJson.Map(System.Text.Encoding.UTF8.GetBytes(FakeMapServer.Listed(later).ToString())));
            bool taken = downloads.Items.Any(i => i.Number == 2);
            stepEnds.Set();
            HangGuard.Wait("the game to quit", quit);

            Assert.That((sounding, taken), Is.EqualTo((true, true)), "neither ends under a running step");
            Assert.That(preview.Sounding, Is.False);
        }

        private static IPreviewMusic MenuMusicOf(ScreenRig rig) =>
            (IPreviewMusic)ScreenRig.Peek(ScreenRig.Peek(Page(rig), "preview")!, "music")!;

        [Test]
        public void SongSelectsMusicMakesWayForAPreviewAndComesBack()
        {
            var rig = Rig();
            var menus = MenuMusicOf(rig);
            var audio = rig.Get<AudioManager>("audioManager");
            var song = rig.Get<SongSelectMusic>("songMusic");
            AudioTrack Playing()
            {
                var track = audio.LoadTrack(rig.Sets[0].AudioFilePath!)!;
                song.Begin(track, 0.0, 0);
                rig.Set("currentTrack", track);
                return track;
            }
            Playing();

            menus.Hold();
            Assert.That((song.Paused, menus.Keep()), Is.EqualTo((true, true)));
            menus.Return();
            Assert.That(song.Paused, Is.False);

            menus.Hold();
            // A library read again starts its song anew, which is held too.
            var again = Playing();
            Assert.That((menus.Keep(), song.Paused), Is.EqualTo((true, true)));
            song.Resume(again);
            Assert.That(menus.Keep(), Is.False, "the player started the music again");
            menus.Return();
            Assert.That(song.Paused, Is.False);
        }

        [Test]
        public void TheMusicPlayerMakesWayForAPreviewAndComesBack()
        {
            var rig = Rig();
            var menus = MenuMusicOf(rig);
            var player = rig.Get<MusicPlayer>("musicPlayer");
            var order = rig.Sets.Select(s => s.SetKey).ToList();
            // The player sorts the library on a worker before it can play from it.
            HangGuard.Until(() =>
            {
                player.Update(0);
                return player.Library != null;
            }, "the music player's list");
            player.Play(order[0], order, MusicSource.All);
            Assert.That((player.IsListening, player.IsPlaying), Is.EqualTo((true, true)));

            menus.Hold();
            Assert.That((player.IsPlaying, menus.Keep()), Is.EqualTo((false, true)));
            menus.Return();
            Assert.That(player.IsPlaying, Is.True);

            menus.Hold();
            player.TogglePlay();
            Assert.That(menus.Keep(), Is.False, "the player started the music again");

            player.TogglePlay();
            menus.Hold();
            menus.Return();
            Assert.That(player.IsPlaying, Is.False, "a paused player stays paused");
        }
    }
}
