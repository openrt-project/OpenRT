using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http;
using Newtonsoft.Json.Linq;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.MapDownloads;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests.MapDownloads
{
    /// <summary>The page of maps over the stand-in server: every state it can be in, and every way through it by key.</summary>
    [TestFixture]
    public class GetMapsScreenTests
    {
        private GetMapsWorld maps = null!;

        [SetUp]
        public void SetUp() => maps = new GetMapsWorld();

        [TearDown]
        public void TearDown() => maps.Dispose();

        private static FakeMap Map(long number = 4821) => DownloadWorld.RhythmTyper(number, mapsetId: "set-" + number, noteAt: 1000 + (int)(number % 500));

        private bool Answers(HttpRequestMessage request) => request.RequestUri!.AbsolutePath == "/api/v1/maps";

        [Test]
        public void TheListIsAskedAndTheFirstMapIsMarked()
        {
            maps.OpenWith(Map(1), Map(2));
            // The counts are a question of their own, and they decide which choices there are.
            maps.Until(() => maps.World.Service.Search.Counts != null, "the counts");

            Assert.Multiple(() =>
            {
                Assert.That(maps.Model.Page, Is.EqualTo(GetMapsPage.Results));
                Assert.That(maps.Model.Cards.Select(c => c.Number), Is.EqualTo(new[] { 1L, 2L }));
                Assert.That(maps.Model.Current?.Number, Is.EqualTo(1));
                Assert.That(maps.Model.ManyModes, Is.False, "one mode: no mode choice");
                Assert.That(maps.Model.ManyGames, Is.False, "one game: no game filter");
                Assert.That(maps.Screen.Focus, Is.EqualTo(GetMapsFocus.List));
            });
        }

        [Test]
        public void TheModeChoiceAppearsOnceTheServerHasMoreThanOneMode()
        {
            maps.Intercept = request => request.RequestUri!.AbsolutePath == "/api/v1/maps/counts"
                ? FakeMapServer.Json(new JObject
                {
                    ["modes"] = new JArray(
                        new JObject { ["mode"] = "7k1s", ["maps"] = 3 }, new JObject { ["mode"] = "30k", ["maps"] = 2 },
                        new JObject { ["mode"] = "4k", ["maps"] = 0 }),
                    ["games"] = new JArray(new JObject { ["game"] = "osu", ["maps"] = 3 }, new JObject { ["game"] = "rhythmtyper", ["maps"] = 2 })
                })
                : null;
            maps.OpenWith(Map());
            maps.Until(() => maps.Model.ManyModes, "the counts");

            Assert.That(maps.Model.Modes.Select(m => m.Mode), Is.EqualTo(new[] { null, "30k", "7k1s" }), "modes without maps are not offered");
            Assert.That(maps.Model.ManyGames, Is.True);

            maps.Focus(GetMapsFocus.Mode);
            maps.Press(Key.Enter);
            Assert.That(maps.Screen.Panel, Is.EqualTo(GetMapsPanel.Modes));
            maps.Press(Key.Down);
            maps.Press(Key.Down);
            maps.Press(Key.Enter);
            maps.Until(() => maps.Queries.Any(q => q.Contains("mode=7k1s", StringComparison.Ordinal)), "the mode to be asked");
            Assert.That(maps.Screen.Panel, Is.EqualTo(GetMapsPanel.None));
        }

        [TestCase(HttpStatusCode.ServiceUnavailable, true, GetMapsPage.Closed)]
        [TestCase(HttpStatusCode.InternalServerError, true, GetMapsPage.Unreachable)]
        [TestCase(HttpStatusCode.InternalServerError, false, GetMapsPage.Offline)]
        public void AServerThatCannotBeUsedHasItsOwnPageAndCanBeAskedAgain(HttpStatusCode status, bool network, GetMapsPage page)
        {
            maps.World.Network = network;
            bool down = true;
            maps.Intercept = request => !down || !Answers(request) ? null
                : network ? FakeMapServer.Status(status) : throw new HttpRequestException("no route");
            maps.OpenWith(Map());

            Assert.That(maps.Model.Page, Is.EqualTo(page));

            down = false;
            maps.World.Network = true;
            maps.Focus(GetMapsFocus.State);
            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.Page == GetMapsPage.Results, "the list after another try");
        }

        [Test]
        public void TheSecondButtonOfAFailedPageLeadsToThePlayersOwnMaps()
        {
            maps.Intercept = request => Answers(request) ? FakeMapServer.Status(HttpStatusCode.ServiceUnavailable) : null;
            maps.OpenWith();

            maps.Focus(GetMapsFocus.State);
            maps.Press(Key.Right);
            maps.Press(Key.Enter);

            Assert.That(maps.PlayedOwn, Is.EqualTo(1));
        }

        [Test]
        public void TypingSearchesOnceThePlayerPausesAndEscClearsTheSearch()
        {
            maps.OpenWith(Map());
            int asked = maps.Queries.Count;

            foreach (char letter in "song") maps.Screen.HandleText(letter);
            maps.Step(50.0);
            Assert.That(maps.Queries.Count, Is.EqualTo(asked), "no question while the player types");
            // A question reaches the server from a worker; the search knows of it at once.
            Assert.That(maps.World.Service.Search.State.Query?.Text, Is.Null, "no question while the player types");
            Assert.That(maps.Model.Query, Is.EqualTo("song"));

            maps.Step(400.0);
            maps.Until(() => maps.Queries.Any(q => q.Contains("q=song", StringComparison.Ordinal)), "the search");
            maps.Press(Key.BackSpace);
            Assert.That(maps.Screen.Query, Is.EqualTo("son"));

            maps.Press(Key.Escape);
            Assert.That(maps.Screen.Query, Is.Empty);
            Assert.That(maps.Screen.HandleKey(Key.Escape, ModifierKeys.None), Is.False, "with nothing left, Esc is for closing");
        }

        [Test]
        public void ASearchThatFindsNothingSaysSoAndOffersCloseMatches()
        {
            bool close = false;
            maps.Intercept = request => Answers(request) && request.RequestUri!.Query.Contains("q=", StringComparison.Ordinal)
                ? FakeMapServer.Json(new JObject
                {
                    ["maps"] = new JArray(),
                    ["next"] = null,
                    ["close_matches"] = close ? new JArray(FakeMapServer.Listed(Map(7))) : new JArray()
                })
                : null;
            maps.OpenWith(Map());

            maps.Type("zz");
            maps.Until(() => maps.Model.Page == GetMapsPage.NothingFound, "nothing found");
            maps.Focus(GetMapsFocus.State);
            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.Page == GetMapsPage.Results, "the list without the search");

            close = true;
            maps.Type("lantren");
            maps.Until(() => maps.Model.Page == GetMapsPage.CloseMatches, "the close matches");
            Assert.That(maps.Model.Cards.Select(c => c.Number), Is.EqualTo(new[] { 7L }));
        }

        [Test]
        public void EveryOrderAndFilterIsReachedByKeyAndAsked()
        {
            maps.OpenWith(Map());

            maps.Focus(GetMapsFocus.Sort);
            maps.Press(Key.Right);
            maps.Press(Key.Enter);
            maps.Until(() => maps.Queries[^1].Contains("sort=title&order=asc", StringComparison.Ordinal), "by title");
            maps.Press(Key.Enter);
            maps.Until(() => maps.Queries[^1].Contains("sort=title&order=desc", StringComparison.Ordinal), "turned round");

            maps.Focus(GetMapsFocus.Lowest);
            maps.Press(Key.Right);
            maps.Step(400.0);
            // A question still on its way when the next is asked can reach the server after it.
            maps.Until(() => maps.Queries[^1].Contains("min_rating=2", StringComparison.Ordinal), "the lowest rating");
            maps.Focus(GetMapsFocus.Highest);
            maps.Press(Key.Left);
            maps.Step(400.0);
            maps.Until(() => maps.Queries[^1].Contains("min_rating=2&max_rating=58", StringComparison.Ordinal), "the range");

            maps.Focus(GetMapsFocus.Filters);
            maps.Press(Key.Enter);
            maps.Press(Key.Right);
            maps.Until(() => maps.Queries[^1].Contains("max_length=119", StringComparison.Ordinal), "short songs");
            maps.Press(Key.Down);
            maps.Press(Key.Right);
            maps.Until(() => maps.Queries[^1].Contains("language=English", StringComparison.Ordinal), "the language");
            maps.Press(Key.Down);
            maps.Press(Key.Enter);
            maps.Until(() => maps.Queries[^1].Contains("explicit=false", StringComparison.Ordinal), "no explicit maps");
            Assert.That(maps.Model.Tucked, Is.EqualTo(3));
            maps.Press(Key.Escape);
            Assert.That(maps.Screen.Focus, Is.EqualTo(GetMapsFocus.Filters));

            maps.Focus(GetMapsFocus.Clear);
            maps.Press(Key.Enter);
            maps.Until(() => maps.Queries[^1].Contains("explicit=false", StringComparison.Ordinal)
                && !maps.Queries[^1].Contains("max_length", StringComparison.Ordinal), "cleared but for the explicit switch");
        }

        [Test]
        public void NotInMyLibraryHidesWhatThePlayerHasAndSaysWhenThatIsAll()
        {
            var owned = Map(1);
            maps.OpenWith(owned);
            maps.World.Service.Downloads.Add(maps.World.Listed(owned));
            maps.Until(() => maps.Model.Owned.Contains(1), "the map to be in the library");

            maps.Focus(GetMapsFocus.Unowned);
            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.Page == GetMapsPage.AllOwned, "nothing left to show");

            maps.Focus(GetMapsFocus.State);
            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.Page == GetMapsPage.Results, "them too");
        }

        [Test]
        public void EnterDownloadsAndThenPlaysAndTheQueueShowsIt()
        {
            maps.OpenWith(Map(1));

            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.JobOf(1) != null, "the download to be listed");
            // The map is the player's once its file is in the library; its download is finished only a little later.
            maps.Until(() => maps.Model.JobOf(1) is { Finished: true }, "the download to finish");
            Assert.That(maps.Model.Owned, Does.Contain(1L));
            maps.Press(Key.Enter);

            Assert.That(maps.Played.Select(m => m.Number), Is.EqualTo(new[] { 1L }));
            Assert.That(maps.Model.Queue.Single().Finished, Is.True);

            maps.Press(Key.J, ModifierKeys.Control);
            Assert.That(maps.Model.Focus, Is.EqualTo(GetMapsFocus.Queue));
            maps.Press(Key.Enter);
            Assert.That(maps.Played.Count, Is.EqualTo(2), "Play in the list of downloads");
            maps.Focus(GetMapsFocus.QueueDone);
            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.Queue.Count == 0, "the finished to leave the list");
        }

        [Test]
        public void ShiftEnterChoosesAndCtrlEnterDownloadsTheChosen()
        {
            var never = new TaskCompletionSource();
            maps.World.Server.Hold = (0, never.Task);
            maps.OpenWith(Map(1), Map(2), Map(3));

            maps.Press(Key.Enter, ModifierKeys.Shift);
            maps.Press(Key.Right);
            maps.Press(Key.Enter, ModifierKeys.Shift);
            Assert.That(maps.Model.Chosen, Is.EquivalentTo(new[] { 1L, 2L }));
            maps.Press(Key.Escape);
            Assert.That(maps.Model.Chosen, Is.Empty);

            maps.Press(Key.Enter, ModifierKeys.Shift);
            maps.Focus(GetMapsFocus.ChooseAll);
            maps.Press(Key.Enter);
            Assert.That(maps.Model.Chosen.Count, Is.EqualTo(3));
            maps.Press(Key.Enter, ModifierKeys.Control);
            maps.Until(() => maps.Model.Queue.Count == 3, "all three in the list");
            Assert.That(maps.Model.Chosen, Is.Empty);

            maps.Press(Key.J, ModifierKeys.Control);
            maps.Focus(GetMapsFocus.QueueHeader);
            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.AllPaused, "everything paused");
            maps.Press(Key.Enter);
            maps.Until(() => !maps.Model.AllPaused, "everything going again");

            maps.Focus(GetMapsFocus.Queue);
            maps.Press(Key.Right);
            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.Queue.Count == 2, "one cancelled");
            never.SetResult();
        }

        [Test]
        public void AFullDriveStopsTheChosenAndSaysSoWithItsFolder()
        {
            maps.World.Disk.Free = 10;
            maps.OpenWith(Map(1));
            maps.Until(() => maps.Model.Free == 10, "the free space");

            maps.Press(Key.Enter, ModifierKeys.Shift);
            Assert.That(maps.Model.ShortLine, Is.Not.Null);
            maps.Press(Key.Enter, ModifierKeys.Control);
            Assert.That(maps.Model.Chosen.Count, Is.EqualTo(1), "they stay chosen");

            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.Banner == GetMapsBanner.DriveFull, "the drive to be full");
            maps.Focus(GetMapsFocus.Banner);
            maps.Press(Key.Enter);
            Assert.That(maps.OpenedFolder, Is.EqualTo(1));

            maps.World.Disk.Free = null;
            maps.Press(Key.Right);
            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.Owned.Contains(1), "the download after room was made");
        }

        [Test]
        public void AFailedDownloadCanBeTriedAgain()
        {
            var map = Map(1);
            bool gone = true;
            maps.Intercept = request => gone && request.RequestUri!.AbsolutePath.EndsWith("/files", StringComparison.Ordinal)
                ? FakeMapServer.Status(HttpStatusCode.NotFound) : null;
            maps.OpenWith(map);

            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.JobOf(1) is { Failed: true }, "the download to fail");
            gone = false;
            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.Owned.Contains(1), "the second try");
        }

        [Test]
        public void ClosedDownloadsAreSaidOnceAboveTheListAndCanBeTriedAgain()
        {
            bool closed = true;
            // Only the key ends the wait: a try the queue makes by itself would find the server open.
            maps.World.Delay = (_, cancel) => new TaskCompletionSource().Task.WaitAsync(cancel);
            maps.Intercept = request => closed && request.RequestUri!.AbsolutePath.EndsWith("/files", StringComparison.Ordinal)
                ? FakeMapServer.Status(HttpStatusCode.ServiceUnavailable) : null;
            maps.OpenWith(Map(1));

            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.Banner == GetMapsBanner.DownloadsClosed, "downloads to be closed");

            closed = false;
            maps.Focus(GetMapsFocus.Banner);
            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.Owned.Contains(1), "the download after another try");
            Assert.That(maps.Model.Banner, Is.EqualTo(GetMapsBanner.None));
        }

        [Test]
        public void TwoThousandMapsArriveAPageAtATimeAsTheListIsScrolled()
        {
            maps.Intercept = request => Answers(request) ? GetMapsWorld.Listing(2000, request.RequestUri!) : null;
            maps.OpenWith();
            Assert.That(maps.Model.Cards.Count, Is.EqualTo(50));

            maps.Until(() =>
            {
                maps.Screen.HandleKey(Key.End, ModifierKeys.None);
                return maps.Model.Cards.Count == 2000;
            }, "all the pages");

            Assert.That(maps.Model.Cards.Select(c => c.Number).Distinct().Count(), Is.EqualTo(2000));
            maps.Press(Key.Home);
            Assert.That(maps.Model.Current?.Number, Is.EqualTo(1));
        }

        [Test]
        public void ATickWithNothingNewBuildsNothing()
        {
            maps.World.Disk.Free = 1L << 40;
            maps.OpenWith(Map(1), Map(2));
            // Measured after the downloads of an earlier run are taken up, which makes a new list of them.
            maps.Until(() => maps.Model.Free != null, "the free space");
            for (int i = 0; i < 100; i++) maps.Screen.Update();
            var model = maps.Model;

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 500; i++) maps.Screen.Update();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(maps.Model, Is.SameAs(model));
            Assert.That(allocated, Is.Zero);
        }

        [Test]
        public void APreviewSoundsHoldsTheMusicAndGivesItBack()
        {
            maps.MusicBytes = PreviewMusicFiles.SilentMp3(60);
            var answering = new TaskCompletionSource();
            maps.Intercept = request =>
            {
                if (request.RequestUri!.AbsolutePath == "/api/v1/files/" + PreviewMusicFiles.Hash) answering.Task.Wait();
                return null;
            };
            maps.OpenWith(Map(1), Map(2));

            maps.Press(Key.Space);
            Assert.That(maps.Music.Held, Is.Zero, "the music plays on until there is something to hear");
            answering.SetResult();
            maps.Until(() => maps.Preview.Sounding, "the preview to sound");
            Assert.That(maps.Music.Held, Is.EqualTo(1));

            maps.Press(Key.Right);
            maps.Press(Key.Space);
            maps.Until(() => maps.Preview.Sounding && maps.Preview.Number == 2, "the other preview");
            Assert.That((maps.Music.Held, maps.Music.Returned), Is.EqualTo((1, 0)), "held on from one preview to the next");

            maps.Press(Key.Space);
            Assert.That((maps.Preview.Number, maps.Music.Returned), Is.EqualTo(((long?)null, 1)));

            maps.Focus(GetMapsFocus.Preview);
            maps.Press(Key.Enter);
            maps.Until(() => maps.Preview.Sounding, "the preview from the details");
            maps.Step(PreviewClip.PlayMs);
            Assert.That((maps.Preview.Number, maps.Music.Returned), Is.EqualTo(((long?)null, 2)), "a preview ends by itself");
        }

        [Test]
        public void LeavingThePageEndsThePreviewAndTheDownloadsGoOn()
        {
            maps.MusicBytes = PreviewMusicFiles.SilentMp3(60);
            maps.OpenWith(Map(1));
            maps.Press(Key.Space);
            maps.Until(() => maps.Preview.Sounding, "the preview to sound");

            // Held, so that the download cannot be over before the page is left.
            var arriving = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            maps.World.Server.Hold = (0, arriving.Task);
            maps.World.Server.Maps[1] = Map(1);
            maps.Press(Key.Enter);
            maps.Screen.Close();

            Assert.That((maps.Preview.Number, maps.Music.Returned), Is.EqualTo(((long?)null, 1)));
            // Still waiting its turn or already on its way, and neither paused nor gone.
            Assert.That(maps.World.Service.Downloads.Items.Single().State,
                Is.InstanceOf<DownloadState.Queued>().Or.InstanceOf<DownloadState.Downloading>());
            arriving.SetResult();
            maps.Until(() => maps.World.Service.Downloads.Items is [{ State: DownloadState.Done }], "the download to finish without the page");
        }

        [Test]
        public void APreviewThatCannotBeFetchedIsSaidAndLeavesTheMusicAlone()
        {
            maps.OpenWith(Map(1));

            maps.Press(Key.Space);
            maps.Until(() => maps.Failures.Count == 1, "the failure");

            Assert.That(maps.Failures.Single(), Is.EqualTo(MapFault.NotFound));
            Assert.That((maps.Preview.Number, maps.Music.Held), Is.EqualTo(((long?)null, 0)));
        }

        [Test]
        public void AHostileAnswerIsCutToWhatAScreenCanShow()
        {
            var map = Map(1);
            var listed = FakeMapServer.Listed(map);
            listed["title"] = new string('A', 200_000) + "\n\u202Emore";
            listed["artist"] = "B\r\nC\u0000D";
            listed["modes"] = new JArray(Enumerable.Range(1, 400).Select(i => i + "k"));
            listed["credits"] = new JArray(Enumerable.Range(0, 500).Select(i => new JObject { ["name"] = "Invented " + i }));
            listed["total_bytes"] = long.MaxValue;
            listed["length"] = long.MaxValue;
            var difficulty = (JObject)((JArray)listed["difficulties"]!)[0];
            listed["difficulties"] = new JArray(Enumerable.Range(0, 3000).Select(i =>
            {
                var one = (JObject)difficulty.DeepClone();
                one["mode"] = i % 2 == 0 ? "30k" : "4k";
                one["name"] = new string('n', 500);
                one["rating"] = 1e300;
                one["notes"] = long.MaxValue;
                return one;
            }));
            maps.Intercept = request => Answers(request)
                ? FakeMapServer.Json(new JObject { ["maps"] = new JArray(listed), ["next"] = null, ["close_matches"] = new JArray() })
                : null;

            maps.OpenWith();

            var card = maps.Model.Cards.Single();
            Assert.Multiple(() =>
            {
                Assert.That(card.Title.Length, Is.EqualTo(MapCard.MaxNameLength));
                Assert.That(card.Artist, Is.EqualTo("B  C D"));
                Assert.That(card.Credits.Count, Is.EqualTo(MapCard.MaxCredits));
                Assert.That(card.Sets.Count, Is.EqualTo(2));
                Assert.That(card.Sets.Select(s => s.Total), Is.All.EqualTo(1500));
                Assert.That(card.Sets.Select(s => s.Chips.Count), Is.All.EqualTo(MapCard.MaxChips));
                Assert.That(card.Sets[0].Chips[0].Rating, Is.EqualTo("999.9"));
                Assert.That(card.Meta.Value.Length, Is.LessThan(40));
            });
        }

        [TestCase("30k", true)]
        [TestCase("41k", true)]
        [TestCase("7k1s", false)]
        [TestCase("odd", false)]
        [TestCase("", false)]
        public void AModeAsTheServerWritesItIsNamed(string mode, bool typing)
        {
            string name = MapCard.ModeName(mode);

            Assert.That(MapCard.IsTyping(mode), Is.EqualTo(typing));
            if (mode == "7k1s") Assert.That(name, Is.EqualTo(Texts.Common.ModeKeysScratch(7, 1)));
            if (mode is "odd" or "") Assert.That(name, Is.EqualTo(mode));
        }

        // Lists this many invented maps, and fails every page after the first as `further` says once it is set.
        private void ListPages(int total, Func<HttpResponseMessage?>? further = null) => maps.Intercept = request =>
            !Answers(request) ? null
            : request.RequestUri!.Query.Contains("cursor=", StringComparison.Ordinal) && further?.Invoke() is { } failed ? failed
            : GetMapsWorld.Listing(total, request.RequestUri!);

        // A library that has the charts of these maps of a listing.
        private static List<BeatmapSet> Having(IEnumerable<int> places) => places.Select(i => new BeatmapSet
        {
            Difficulties = new() { new BeatmapDifficulty { ChartHash = i.ToString("x64", CultureInfo.InvariantCulture) } }
        }).ToList();

        private int FurtherPages => maps.Queries.Count(q => q.Contains("cursor=", StringComparison.Ordinal));

        // A further page is asked for in the step that takes the one before, so a list at rest after a step asks for no more.
        private void UntilAtRest(int pages) => maps.Until(
            () => FurtherPages >= pages && maps.World.Service.Search.State.Phase == SearchPhase.Ready, $"{pages} further pages");

        // Steps past the last answer, for a question that would come late.
        private void LetItRun()
        {
            for (int i = 0; i < 50; i++)
            {
                maps.Step();
                Thread.Sleep(1);
            }
        }

        [TestCase(HttpStatusCode.ServiceUnavailable, true, GetMapsBanner.ServerClosed)]
        [TestCase(HttpStatusCode.InternalServerError, true, GetMapsBanner.ServerUnreachable)]
        [TestCase(HttpStatusCode.InternalServerError, false, GetMapsBanner.ConnectionLost)]
        public void AFurtherPageThatDoesNotComeIsSaidAboveTheListAndCanBeAskedAgain(HttpStatusCode status, bool network, GetMapsBanner banner)
        {
            bool down = true;
            ListPages(200, () =>
            {
                if (!down) return null;
                if (!network) throw new HttpRequestException("no route");
                return FakeMapServer.Status(status);
            });
            maps.OpenWith();
            maps.World.Network = network;

            maps.Press(Key.End);
            maps.Until(() => maps.Model.Banner == banner, "the warning");
            Assert.That((maps.Model.Page, maps.Model.Cards.Count), Is.EqualTo((GetMapsPage.Results, 50)));

            down = false;
            maps.World.Network = true;
            maps.Focus(GetMapsFocus.Banner);
            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.Cards.Count == 100, "the further page");
            Assert.That(maps.Model.Banner, Is.EqualTo(GetMapsBanner.None));
        }

        [Test]
        public void AFolderThatTakesNoFileIsSaidAboveTheList()
        {
            string job = Path.Combine(maps.World.Staging, "1");
            bool refuses = true;
            maps.World.Disk.Accessing = path =>
            {
                if (refuses && path == job) throw new UnauthorizedAccessException("refused");
            };
            maps.OpenWith(Map(1));

            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.Banner == GetMapsBanner.CannotSave, "the warning");

            refuses = false;
            maps.Focus(GetMapsFocus.Banner);
            maps.Press(Key.Right);
            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.Owned.Contains(1), "the download after another try");
        }

        [Test]
        public void AnotherWindowThatDownloadsIsSaidAndTriedAgain()
        {
            string held = Path.ChangeExtension(Path.Combine(maps.World.Root, MapDownloadService.InstalledFileName), ".lock");
            var other = new FileStream(held, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            try
            {
                maps.OpenWith(Map(1));
                maps.Press(Key.Enter);
                maps.Until(() => maps.Model.Banner == GetMapsBanner.AnotherWindow, "the warning");
            }
            finally
            {
                other.Dispose();
            }

            maps.Focus(GetMapsFocus.Banner);
            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.Owned.Contains(1), "the download once the other window is gone");
        }

        [Test]
        public void AWaitTheServerAsksForIsSaidAndHasNothingToPress()
        {
            maps.Intercept = request => Answers(request)
                ? FakeMapServer.Status(HttpStatusCode.TooManyRequests, TimeSpan.FromHours(1))
                : null;
            maps.Screen.Open();
            maps.Until(() => maps.World.Service.Search.State.RetryAt != null, "the server to ask for a wait");

            maps.Step(2_000.0);
            Assert.That(maps.Model.Banner, Is.EqualTo(GetMapsBanner.None), "a short wait is not said");
            maps.Step(1_500.0);

            Assert.That((maps.Model.Banner, maps.Model.Page), Is.EqualTo((GetMapsBanner.ServerBusy, GetMapsPage.Loading)));
            for (int i = 0; i < 20; i++)
            {
                maps.Press(Key.Tab);
                Assert.That(maps.Screen.Focus, Is.Not.EqualTo(GetMapsFocus.Banner));
            }
        }

        [Test]
        public void CloseMatchesStayNamedUntilTheNextAnswer()
        {
            var next = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            maps.Intercept = request =>
            {
                if (!Answers(request) || !request.RequestUri!.Query.Contains("q=", StringComparison.Ordinal)) return null;
                if (request.RequestUri.Query.Contains("q=zzz", StringComparison.Ordinal)) next.Task.Wait();
                return FakeMapServer.Json(new JObject
                {
                    ["maps"] = new JArray(),
                    ["next"] = null,
                    ["close_matches"] = new JArray(FakeMapServer.Listed(Map(7)))
                });
            };
            maps.OpenWith(Map());
            maps.Type("zz");
            maps.Until(() => maps.Model.Page == GetMapsPage.CloseMatches, "the close matches");

            maps.Type("z");

            Assert.That(maps.Model.Page, Is.EqualTo(GetMapsPage.CloseMatches));
            Assert.That(maps.Model.NothingFor!.Value, Does.Contain("zz").And.Not.Contain("zzz"));
            next.SetResult();
        }

        [Test]
        public void ADownloadThatWasThereBeforeItsMapWasListedGetsTheCover()
        {
            var map = Map(1);
            map.Cover = DownloadWorld.Noise(500, 9);
            var downloads = maps.World.Service.Downloads;
            // As one left by an earlier run: in the queue, paused, before the page has any list.
            downloads.Add(maps.World.Listed(map));
            downloads.Pause(1);

            maps.OpenWith(map);

            Assert.That(maps.Model.Queue.Single().Cover, Is.EqualTo(FakeMapServer.Hash(map.Cover)));
        }

        [Test]
        public void TheMarkStaysInPlaceWhenTheMarkedMapArrivesAndIsHidden()
        {
            maps.OpenWith(Enumerable.Range(1, 5).Select(i => Map(i)).ToArray());
            maps.Focus(GetMapsFocus.Unowned);
            maps.Press(Key.Enter);
            maps.Focus(GetMapsFocus.List);
            maps.Press(Key.Right);
            maps.Press(Key.Right);
            Assert.That(maps.Model.Current?.Number, Is.EqualTo(3));

            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.Cards.Count == 4, "the map to arrive and leave the list");

            Assert.That((maps.Model.Current?.Number, maps.Model.CurrentIndex), Is.EqualTo(((long?)4, 2)));
        }

        [Test]
        public void HidingWhatThePlayerHasAsksForOnlySoManyPagesUntilThePlayerMovesOn()
        {
            ListPages(2000);
            // Every map but the first is in the library.
            maps.World.Library = Having(Enumerable.Range(1, 1999));
            maps.OpenWith();
            maps.Until(() => maps.Model.Owned.Count == 49, "the library to be indexed");

            maps.Focus(GetMapsFocus.Unowned);
            maps.Press(Key.Enter);
            UntilAtRest(10);
            LetItRun();
            Assert.That((FurtherPages, maps.Model.Cards.Count), Is.EqualTo((10, 1)), "one map in view asks for no more by itself");

            maps.Screen.Wheel(-1f, default);
            UntilAtRest(20);
            LetItRun();
            Assert.That(FurtherPages, Is.EqualTo(20));
        }

        [Test]
        public void AListThatIsAllInTheLibrarySoFarOffersToLookFurther()
        {
            ListPages(700);
            maps.World.Library = Having(Enumerable.Range(0, 699));
            maps.OpenWith();
            maps.Until(() => maps.Model.Owned.Count == 50, "the library to be indexed");

            maps.Focus(GetMapsFocus.Unowned);
            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.Page == GetMapsPage.OwnedSoFar, "the pages looked through");
            Assert.That(FurtherPages, Is.EqualTo(10));

            maps.Focus(GetMapsFocus.State);
            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.Cards.Count == 1, "the one map the player lacks, further down");
        }

        [Test]
        public void TheExplicitSwitchIsThePlayersSetting()
        {
            maps.ShowExplicit.Value = false;
            maps.OpenWith(Map(1));
            Assert.That(maps.Queries[^1], Does.Contain("explicit=false"));

            maps.Focus(GetMapsFocus.Filters);
            maps.Press(Key.Enter);
            maps.Press(Key.Down);
            maps.Press(Key.Down);
            maps.Press(Key.Enter);

            Assert.That(maps.ShowExplicit.Value, Is.True);
        }

        [TestCase(5_242_880, "5 MB")]
        [TestCase(1_503_238_553, "1.4 GB")]
        [TestCase(227_633_266_688, "212 GB")]
        public void ASizeIsSaidAsAPlayerReadsIt(long bytes, string said)
        {
            Assert.That(MapCard.SizeOf(bytes), Is.EqualTo(said));
        }

        [Test]
        public void ManyChosenMapsReachTheQueueAFewAtATime()
        {
            ListPages(50);
            var never = new TaskCompletionSource();
            maps.World.Server.Hold = (0, never.Task);
            maps.OpenWith();
            maps.Press(Key.Enter, ModifierKeys.Shift);
            maps.Focus(GetMapsFocus.ChooseAll);
            maps.Press(Key.Enter);
            Assert.That(maps.Model.Chosen.Count, Is.EqualTo(50));

            maps.Screen.HandleKey(Key.Enter, ModifierKeys.Control);
            Assert.That(maps.World.Service.Downloads.Items.Count, Is.EqualTo(20), "the press adds a share of them");
            maps.Screen.Close();
            maps.Screen.Update();
            Assert.That(maps.World.Service.Downloads.Items.Count, Is.EqualTo(40), "each step another, the page open or not");
            maps.Screen.Update();
            Assert.That(maps.World.Service.Downloads.Items.Count, Is.EqualTo(50));
        }

        [Test]
        public void CancellingTheLastDownloadOfTheListLeavesTheFocusOnTheOneBefore()
        {
            var never = new TaskCompletionSource();
            maps.World.Server.Hold = (0, never.Task);
            maps.OpenWith(Map(1), Map(2));
            maps.Press(Key.Enter);
            maps.Press(Key.Right);
            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.Queue.Count == 2, "both downloads");

            maps.Press(Key.J, ModifierKeys.Control);
            maps.Press(Key.Down);
            maps.Press(Key.Right);
            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.Queue.Count == 1, "the second to be cancelled");

            Assert.That((maps.Model.Focus, maps.Model.FocusedJob, maps.Model.FocusIndex),
                Is.EqualTo(((GetMapsFocus?)GetMapsFocus.Queue, 0, (int)DownloadButton.Cancel)));
        }

        [Test]
        public void AChangeOfOneDownloadBuildsNothingOfTheOthers()
        {
            var never = new TaskCompletionSource();
            maps.World.Server.Hold = (0, never.Task);
            maps.OpenWith(Enumerable.Range(1, 30).Select(i => Map(i)).ToArray());
            maps.Press(Key.Enter, ModifierKeys.Shift);
            maps.Focus(GetMapsFocus.ChooseAll);
            maps.Press(Key.Enter);
            maps.Press(Key.Enter, ModifierKeys.Control);
            maps.Step();
            maps.Until(() => maps.Model.Queue.Count == 30 && maps.Model.Queue.Count(j => j.Item.State is DownloadState.Downloading) == 3,
                "the queue");
            LetItRun();
            var before = maps.Model;

            maps.World.Service.Downloads.Pause(30);
            maps.Step();

            var after = maps.Model;
            Assert.That(after.Queue[29].Paused, Is.True);
            Assert.That(after.JobPlaces, Is.SameAs(before.JobPlaces));
            for (int i = 3; i < 29; i++) Assert.That(after.Queue[i], Is.SameAs(before.Queue[i]), $"download {i}");
        }

        // What one step of a scroll costs, over a list of this many maps: its time and the bytes it allocates.
        private (TimeSpan Time, long Bytes) ScrollStep(int total)
        {
            using var page = new GetMapsWorld();
            page.Intercept = request => Answers(request) ? GetMapsWorld.Listing(total, request.RequestUri!) : null;
            page.OpenWith();
            page.Until(() =>
            {
                page.Screen.HandleKey(Key.End, ModifierKeys.None);
                return page.Model.Cards.Count == total;
            }, "all the pages");
            page.Press(Key.Home);
            for (int i = 0; i < 60; i++) page.Screen.Update();
            float notches = -1f;
            long bytes = long.MaxValue;
            var time = Fastest.Of(200, TimeSpan.Zero, () =>
            {
                page.Screen.Wheel(notches, default);
                notches = -notches;
                page.Now += 8.0;
                long before = GC.GetAllocatedBytesForCurrentThread();
                var watch = Stopwatch.StartNew();
                page.Screen.Update();
                watch.Stop();
                bytes = Math.Min(bytes, GC.GetAllocatedBytesForCurrentThread() - before);
                return watch.Elapsed;
            });
            return (time, bytes);
        }

        [Test]
        public void AStepOfAScrollCostsNoMoreWithFortyTimesTheMaps()
        {
            var few = ScrollStep(100);
            var many = ScrollStep(4_000);

            TestContext.Progress.WriteLine(FormattableString.Invariant(
                $"[INFO] a step of a scroll: {few.Time.TotalMicroseconds:F1} us and {few.Bytes} bytes with 100 maps, {many.Time.TotalMicroseconds:F1} us and {many.Bytes} bytes with 4000"));
            Assert.That(many.Bytes, Is.LessThan(few.Bytes + 1_024), "nothing is built for each map");
            // Going through 4,000 maps once takes far longer than this.
            Assert.That(many.Time, Is.LessThan(few.Time * 3 + TimeSpan.FromMicroseconds(10)));
        }
    }
}
