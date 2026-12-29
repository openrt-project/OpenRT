using System.Net;
using System.Numerics;
using OpenRT.MapDownloads;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests.MapDownloads
{
    /// <summary>The tab of the downloads on the page of maps, by key: its order, its focus and each of its buttons.</summary>
    [TestFixture]
    public class GetMapsDownloadsTests
    {
        private GetMapsWorld maps = null!;
        private TaskCompletionSource release = null!;
        // Maps whose files the server does not have.
        private readonly HashSet<long> missing = new();

        [SetUp]
        public void SetUp()
        {
            missing.Clear();
            release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            maps = new GetMapsWorld
            {
                Intercept = request => missing.Any(n => request.RequestUri!.AbsolutePath.EndsWith($"/{n}/versions/1/files", StringComparison.Ordinal))
                    ? FakeMapServer.Status(HttpStatusCode.NotFound) : null
            };
        }

        [TearDown]
        public void TearDown()
        {
            release.TrySetResult();
            maps.Dispose();
        }

        private DownloadQueue Queue => maps.World.Service.Downloads;

        private static FakeMap Map(long number) => DownloadWorld.RhythmTyper(number, mapsetId: "set-" + number, noteAt: 1000 + (int)number);

        // The page over these maps, all of them being downloaded: three run and stand still, the others wait.
        private void Download(int count)
        {
            int before = Queue.Items.Count;
            maps.World.Server.Hold = (0, release.Task);
            maps.OpenWith(Enumerable.Range(1, count).Select(i => Map(i)).ToArray());
            for (int number = 1; number <= count; number++) Queue.Add(maps.World.Listed(Map(number)));
            maps.Until(() => maps.Model.Queue.Count == before + count
                && maps.Model.Queue.Count(j => j.Item.State is DownloadState.Downloading) == Math.Min(DownloadQueue.AtOnce, count - missing.Count),
                "the downloads to begin");
        }

        private void ShowDownloads()
        {
            maps.Press(Key.J, ModifierKeys.Control);
            Assert.That(maps.Model.Side, Is.EqualTo(GetMapsSide.Downloads));
        }

        private long? Focused => maps.Model.Focus == GetMapsFocus.Queue && maps.Model.FocusedJob >= 0
            ? maps.Model.Queue[maps.Model.FocusedJob].Item.Number : null;

        private DownloadButton Button => (DownloadButton)maps.Model.FocusIndex;

        private long[] Order => Queue.Items.Select(i => i.Number).ToArray();

        private long[] Of(DownloadGroup group) => maps.Model.Downloads.Open.Concat(maps.Model.Downloads.Finished)
            .Where(row => row.Group == group && !row.IsHeading).Select(row => row.Number).ToArray();

        private DownloadState State(long number) => Queue.Items.Single(i => i.Number == number).State;

        [Test]
        public void TheTabsShowTheMapOrTheDownloads()
        {
            maps.OpenWith(Map(1));
            Assert.That(maps.Model.Side, Is.EqualTo(GetMapsSide.Map));
            Assert.That(maps.Model.Downloads.Open, Is.Empty);

            maps.Focus(GetMapsFocus.SideTabs);
            Assert.That(maps.Model.FocusIndex, Is.EqualTo((int)GetMapsSide.Map));
            maps.Press(Key.Right);
            Assert.That(maps.Model.Side, Is.EqualTo(GetMapsSide.Map), "only a press changes the tab");
            maps.Press(Key.Enter);
            Assert.That(maps.Model.Side, Is.EqualTo(GetMapsSide.Downloads));
            maps.Press(Key.Tab);
            Assert.That(maps.Model.Focus, Is.Not.EqualTo(GetMapsFocus.Preview).And.Not.EqualTo(GetMapsFocus.Action), "the facts are not there");

            maps.Focus(GetMapsFocus.SideTabs);
            Assert.That(maps.Model.FocusIndex, Is.EqualTo((int)GetMapsSide.Downloads));
            maps.Press(Key.Left);
            maps.Press(Key.Space);
            Assert.That(maps.Model.Side, Is.EqualTo(GetMapsSide.Map));
            maps.Focus(GetMapsFocus.Preview);
            maps.Focus(GetMapsFocus.Action);
        }

        [TestCase(Key.J, ModifierKeys.Control)]
        [TestCase(Key.Escape, ModifierKeys.None)]
        public void CtrlJGoesToTheDownloadsAndBackToTheMap(Key back, ModifierKeys modifiers)
        {
            Download(2);
            maps.Press(Key.Right);

            ShowDownloads();
            Assert.That(Focused, Is.EqualTo(1));
            maps.Press(Key.Down);
            maps.Press(back, modifiers);
            Assert.That((maps.Model.Side, maps.Model.Focus, maps.Model.Current?.Number), Is.EqualTo((GetMapsSide.Map, (GetMapsFocus?)GetMapsFocus.List, (long?)2)));
            Assert.That(maps.Screen.IsOpen, Is.True);

            ShowDownloads();
            Assert.That(Focused, Is.EqualTo(2), "the one that had the focus last");
            // A tab the player has chosen stays when the keyboard leaves it.
            maps.Focus(GetMapsFocus.SideTabs);
            maps.Press(Key.Enter);
            maps.Press(back, modifiers);
            Assert.That((maps.Model.Side, maps.Model.Focus), Is.EqualTo((GetMapsSide.Downloads, (GetMapsFocus?)GetMapsFocus.List)));
        }

        [Test]
        public void CtrlJOnTheTabsOverTheMapGoesToTheDownloads()
        {
            Download(2);
            maps.Focus(GetMapsFocus.SideTabs);

            ShowDownloads();

            Assert.That(Focused, Is.EqualTo(1));
        }

        [Test]
        public void APageOpenedAgainForgetsWhichButtonWasChosen()
        {
            Download(2);
            ShowDownloads();
            maps.Press(Key.Right);
            Assert.That(Button, Is.EqualTo(DownloadButton.Cancel));

            maps.Screen.Close();
            maps.Screen.Open();
            maps.Until(() => maps.Model.Page == GetMapsPage.Results, "the maps");
            ShowDownloads();

            Assert.That(Button, Is.EqualTo(DownloadButton.Main));
        }

        [Test]
        public void CtrlJWithAltTypesALetterAndLeavesThePageAlone()
        {
            maps.OpenWith(Map(1));

            maps.Press(Key.J, ModifierKeys.Control | ModifierKeys.Alt);

            Assert.That(maps.Model.Side, Is.EqualTo(GetMapsSide.Map));
        }

        [Test]
        public void WithoutADownloadTheFocusIsOnTheTab()
        {
            maps.OpenWith(Map(1));

            ShowDownloads();

            Assert.That((maps.Model.Focus, maps.Model.FocusIndex), Is.EqualTo(((GetMapsFocus?)GetMapsFocus.SideTabs, (int)GetMapsSide.Downloads)));
            maps.Press(Key.Down);
            Assert.That(maps.Model.Focus, Is.EqualTo(GetMapsFocus.SideTabs));
            maps.Press(Key.Escape);
            Assert.That((maps.Model.Side, maps.Model.Focus), Is.EqualTo((GetMapsSide.Map, (GetMapsFocus?)GetMapsFocus.List)));
        }

        [Test]
        public void UpAndDownGoFromTheTabsToTheLastFinishedDownload()
        {
            maps.OpenWith(Map(9));
            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.JobOf(9) is { Finished: true }, "the first map");
            Download(4);
            ShowDownloads();
            maps.Focus(GetMapsFocus.SideTabs);

            var way = new List<(GetMapsFocus?, long?)>();
            void Walk(Key key, int steps)
            {
                way.Clear();
                for (int i = 0; i < steps; i++)
                {
                    maps.Press(key);
                    way.Add((maps.Model.Focus, Focused));
                }
            }

            Walk(Key.Down, 7);
            Assert.That(way, Is.EqualTo(new (GetMapsFocus?, long?)[]
            {
                (GetMapsFocus.QueueHeader, null), (GetMapsFocus.Queue, 1), (GetMapsFocus.Queue, 2), (GetMapsFocus.Queue, 3),
                (GetMapsFocus.Queue, 4), (GetMapsFocus.QueueDone, null), (GetMapsFocus.QueueDone, null)
            }));

            maps.Press(Key.Enter);
            Assert.That(maps.Model.ShowFinished, Is.True);
            maps.Press(Key.Down);
            Assert.That(Focused, Is.EqualTo(9));
            maps.Press(Key.Enter);
            Assert.That(maps.Played.Single().Number, Is.EqualTo(9));

            Walk(Key.Up, 7);
            Assert.That(way, Is.EqualTo(new (GetMapsFocus?, long?)[]
            {
                (GetMapsFocus.QueueDone, null), (GetMapsFocus.Queue, 4), (GetMapsFocus.Queue, 3), (GetMapsFocus.Queue, 2),
                (GetMapsFocus.Queue, 1), (GetMapsFocus.QueueHeader, null), (GetMapsFocus.SideTabs, null)
            }));
        }

        [Test]
        public void LeftAndRightGoThroughTheButtonsOfADownload()
        {
            Download(5);
            ShowDownloads();
            maps.Press(Key.End);
            Assert.That((Focused, Button), Is.EqualTo(((long?)5, DownloadButton.Main)));

            maps.Press(Key.Left);
            Assert.That(Button, Is.EqualTo(DownloadButton.First));
            maps.Press(Key.Left);
            Assert.That(Button, Is.EqualTo(DownloadButton.First), "no further");
            maps.Press(Key.Enter);
            Assert.That(Order, Is.EqualTo(new long[] { 1, 2, 3, 5, 4 }));
            Assert.That((Focused, Button), Is.EqualTo(((long?)5, DownloadButton.Main)), "the first in the line has no button for that");
            Assert.That(Of(DownloadGroup.Waiting), Is.EqualTo(new long[] { 5, 4 }));

            maps.Press(Key.Right);
            maps.Press(Key.Left);
            maps.Press(Key.Enter);
            Assert.That(State(5), Is.InstanceOf<DownloadState.Paused>());
            maps.Press(Key.Enter);
            Assert.That(State(5), Is.InstanceOf<DownloadState.Queued>());

            maps.Press(Key.Right);
            maps.Press(Key.Right);
            Assert.That(Button, Is.EqualTo(DownloadButton.Cancel));
            maps.Press(Key.Enter);
            Assert.That(Order, Is.EqualTo(new long[] { 1, 2, 3, 4 }));
            Assert.That((Focused, Button), Is.EqualTo(((long?)4, DownloadButton.Cancel)), "the next download has the focus");
        }

        [Test]
        public void TheFocusedDownloadMovesWithControl()
        {
            Download(7);
            ShowDownloads();
            maps.Press(Key.End);

            maps.Press(Key.Up, ModifierKeys.Control);
            Assert.That(Order, Is.EqualTo(new long[] { 1, 2, 3, 4, 5, 7, 6 }));
            Assert.That(Of(DownloadGroup.Waiting), Is.EqualTo(new long[] { 4, 5, 7, 6 }), "also while the player is at the list");
            maps.Press(Key.Home, ModifierKeys.Control);
            Assert.That(Order, Is.EqualTo(new long[] { 1, 2, 3, 7, 4, 5, 6 }));
            maps.Press(Key.Down, ModifierKeys.Control);
            maps.Press(Key.Down, ModifierKeys.Control);
            Assert.That(Order, Is.EqualTo(new long[] { 1, 2, 3, 4, 5, 7, 6 }));
            Assert.That(Focused, Is.EqualTo(7), "it keeps the focus");

            maps.Press(Key.Home);
            Assert.That(Focused, Is.EqualTo(1));
            maps.Press(Key.Down, ModifierKeys.Control);
            Assert.That((Order[0], Focused), Is.EqualTo((1L, (long?)1)), "one that runs stays, and so does the focus");
        }

        [Test]
        public void DeleteCancelsAndTheFocusGoesOnUntilNoneIsLeft()
        {
            Download(4);
            ShowDownloads();
            maps.Press(Key.Down);

            maps.Press(Key.Delete);
            Assert.That((Order, Focused), Is.EqualTo((new long[] { 1, 3, 4 }, (long?)3)));
            maps.Press(Key.End);
            maps.Press(Key.Delete);
            Assert.That(Focused, Is.EqualTo(3), "under the last there is none");
            maps.Press(Key.Delete);
            maps.Press(Key.Delete);

            Assert.That(Order, Is.Empty);
            Assert.That((maps.Model.Side, maps.Model.Focus), Is.EqualTo((GetMapsSide.Map, (GetMapsFocus?)GetMapsFocus.List)));
        }

        [Test]
        public void APressMeantForPauseDoesNotCancelAMapThatIsPutIntoTheLibrary()
        {
            maps.OpenWith(Map(1));
            // While a play goes on, what has arrived waits to be put into the library.
            void StepDuringAPlay()
            {
                maps.Now += 20.0;
                maps.World.Step(playing: true);
                maps.Screen.Update();
            }
            StepDuringAPlay();
            Queue.Add(maps.World.Listed(Map(1)));
            HangGuard.Until(() =>
            {
                StepDuringAPlay();
                return maps.Model.Queue.SingleOrDefault()?.Item.State is DownloadState.Installing;
            }, "the files to be here");
            maps.Screen.HandleKey(Key.J, ModifierKeys.Control);
            StepDuringAPlay();
            Assert.That((Focused, Button), Is.EqualTo(((long?)1, DownloadButton.Main)));

            maps.Screen.HandleKey(Key.Enter, ModifierKeys.None);
            StepDuringAPlay();
            Assert.That(Order, Is.EqualTo(new long[] { 1 }));

            maps.Screen.HandleKey(Key.Right, ModifierKeys.None);
            StepDuringAPlay();
            Assert.That(Button, Is.EqualTo(DownloadButton.Cancel), "it can still be cancelled");
            maps.Screen.HandleKey(Key.Enter, ModifierKeys.None);
            Assert.That(Order, Is.Empty);
        }

        [Test]
        public void DownloadsAddedWhileThePointerRestsOnTheEmptyTabStandInOrder()
        {
            maps.World.Server.Hold = (0, release.Task);
            maps.OpenWith(Enumerable.Range(1, 5).Select(i => Map(i)).ToArray());
            maps.Focus(GetMapsFocus.SideTabs);
            maps.Press(Key.Right);
            maps.Press(Key.Enter);
            var area = GetMapsView.DownloadsArea;
            maps.Screen.PointerMoved(new Vector2(area.X + 40f, area.Y + 200f));
            maps.Step();
            maps.Focus(GetMapsFocus.List);

            for (int number = 1; number <= 5; number++)
            {
                Queue.Add(maps.World.Listed(Map(number)));
                maps.Step();
            }

            Assert.That((Of(DownloadGroup.Running), Of(DownloadGroup.Waiting)), Is.EqualTo((new long[] { 1, 2, 3 }, new long[] { 4, 5 })));
            Assert.That(maps.Model.Downloads.HasTools, Is.True);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void WhatFinishesKeepsItsPlaceWhileThePlayerIsAtTheList(bool pointer)
        {
            Download(5);
            var area = GetMapsView.DownloadsArea;
            if (pointer)
            {
                maps.Focus(GetMapsFocus.SideTabs);
                maps.Press(Key.Right);
                maps.Press(Key.Enter);
                maps.Screen.PointerMoved(new Vector2(area.X + 40f, area.Y + 200f));
                maps.Step();
            }
            else
            {
                ShowDownloads();
            }
            var before = maps.Model.Downloads.Open;

            release.SetResult();
            maps.Until(() => maps.Model.Queue.All(j => j.Finished), "all of them");
            maps.Step(1_000.0);
            Assert.That(maps.Model.Downloads.Open, Is.EqualTo(before), "each on its line");
            Assert.That(maps.Model.Downloads.Finished, Is.Empty);
            Assert.That(maps.Model.Summary.State?.Value, Is.EqualTo("5 done"), "the tab says it at once");

            if (pointer) maps.Screen.PointerMoved(new Vector2(200f, 300f));
            else maps.Press(Key.J, ModifierKeys.Control);
            maps.Step(100.0);
            Assert.That(maps.Model.Downloads.Finished, Is.Empty, "a moment beside the list changes nothing");
            maps.Step(300.0);
            Assert.That(maps.Model.Downloads.Open, Is.Empty);
            Assert.That(maps.Model.Downloads.Finished.Select(r => r.Number), Is.EqualTo(new long[] { 1, 2, 3, 4, 5 }));
        }

        [Test]
        public void WhatStillHasItsLineIsNotFolded()
        {
            maps.World.Server.Hold = (1, release.Task);
            maps.OpenWith(Map(1), Map(2), Map(3));
            for (int number = 1; number <= 2; number++) Queue.Add(maps.World.Listed(Map(number)));
            // With a byte of each here, both are held whatever holds the next one.
            maps.Until(() => Queue.Items.Count(i => i.ReceivedBytes > 0) == 2, "the first two to begin");
            ShowDownloads();
            var third = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            maps.World.Server.Hold = (1, third.Task);
            Queue.Add(maps.World.Listed(Map(3)));
            maps.Until(() => Of(DownloadGroup.Running).Contains(3), "the third to get its line");
            third.SetResult();
            maps.Until(() => maps.Model.Queue.Any(j => j.Finished), "it to finish");
            Assert.That((Of(DownloadGroup.Running), Of(DownloadGroup.Finished)), Is.EqualTo((new long[] { 1, 2, 3 }, Array.Empty<long>())));

            maps.Press(Key.End);
            maps.Press(Key.Down);
            Assert.That((maps.Model.Focus, maps.Model.FocusIndex), Is.EqualTo(((GetMapsFocus?)GetMapsFocus.QueueDone, 1)), "there is nothing to show");
            maps.Press(Key.Left);
            Assert.That(maps.Model.FocusIndex, Is.EqualTo(1));
            maps.Press(Key.Tab, ModifierKeys.Shift);
            maps.Press(Key.Tab);
            Assert.That((maps.Model.Focus, maps.Model.FocusIndex), Is.EqualTo(((GetMapsFocus?)GetMapsFocus.QueueDone, 1)));

            maps.Press(Key.J, ModifierKeys.Control);
            maps.Step(1_000.0);
            maps.Step();
            Assert.That(Of(DownloadGroup.Finished), Is.EqualTo(new long[] { 3 }));
            maps.Focus(GetMapsFocus.SideTabs);
            maps.Press(Key.Right);
            maps.Press(Key.Enter);
            maps.Focus(GetMapsFocus.QueueDone);
            maps.Press(Key.Enter);
            Assert.That((maps.Model.FocusIndex, maps.Model.ShowFinished), Is.EqualTo((0, true)));
        }

        [Test]
        public void AListNobodyIsAtPutsItselfInOrderAtOnce()
        {
            Download(4);

            Queue.Pause(1);
            maps.Until(() => State(4) is DownloadState.Downloading, "the fourth to take the place");
            maps.Step();

            Assert.That((Of(DownloadGroup.Running), Of(DownloadGroup.Waiting)), Is.EqualTo((new long[] { 2, 3, 4 }, new long[] { 1 })));
        }

        [Test]
        public void PauseAllHoldsTheRunningAndTheWaitingOnesAndPutsThemInOrder()
        {
            Download(5);
            ShowDownloads();
            maps.Focus(GetMapsFocus.QueueHeader);

            maps.Press(Key.Enter);
            Assert.That(maps.Model.AllPaused, Is.True);
            Assert.That(Of(DownloadGroup.Waiting), Is.EqualTo(new long[] { 1, 2, 3, 4, 5 }), "although the focus is on the buttons of the list");
            Assert.That(maps.Model.Summary.State?.Value, Is.EqualTo("Paused · 5 left"));

            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.Queue.Count(j => j.Item.State is DownloadState.Downloading) == 3, "three to run again");
            Assert.That(maps.Model.AllPaused, Is.False);
        }

        [Test]
        public void FailedOnesAreTriedAgainTogetherFromTheirHeadingOrOverTheList()
        {
            missing.UnionWith(new long[] { 1, 2 });
            Download(6);
            ShowDownloads();
            maps.Until(() => Of(DownloadGroup.Failed).Length + maps.Model.Queue.Count(j => j.Failed) >= 2, "two to fail");
            // The keyboard leaves and comes back, so that the list is in order.
            maps.Press(Key.Escape);
            maps.Step(1_000.0);
            maps.Step();
            Assert.That(Of(DownloadGroup.Failed), Is.EqualTo(new long[] { 1, 2 }));
            Assert.That(maps.Model.Summary.FailedLine?.Value, Is.EqualTo("2 failed"));
            ShowDownloads();
            maps.Press(Key.End);
            maps.Press(Key.Up);
            maps.Press(Key.Up);
            Assert.That((maps.Model.Focus, maps.Model.FocusedJob), Is.EqualTo(((GetMapsFocus?)GetMapsFocus.Queue, -1)), "the button beside the heading");

            maps.Press(Key.Enter);
            Assert.That(maps.Model.Queue.Any(j => j.Failed), Is.False);
            Assert.That(Focused, Is.Not.Null, "the button is gone, so a download has the focus");

            for (long number = 3; number <= 6; number++) Queue.Cancel(number);
            maps.Until(() => maps.Model.Queue.Count == 2 && maps.Model.Queue.All(j => j.Failed), "both to fail again");
            missing.Clear();
            release.SetResult();
            maps.Focus(GetMapsFocus.QueueHeader);
            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.Queue.All(j => j.Finished), "both to arrive");
        }

        private void AskToCancelAll()
        {
            ShowDownloads();
            maps.Focus(GetMapsFocus.QueueHeader);
            maps.Press(Key.Right);
            maps.Press(Key.Enter);
            Assert.That((maps.Model.Panel, maps.Model.PanelCursor), Is.EqualTo((GetMapsPanel.CancelAll, 0)), "the answer that changes nothing has the focus");
        }

        [Test]
        public void CancelAllAsksOnceAndThenClearsTheList()
        {
            Download(6);
            AskToCancelAll();
            Assert.That(maps.Model.CancelQuestion?.Value, Is.EqualTo("Cancel 6 downloads?"));
            Assert.That(Order.Length, Is.EqualTo(6), "nothing has happened yet");

            maps.Press(Key.Right);
            Assert.That(maps.Model.PanelCursor, Is.EqualTo(1));
            maps.Press(Key.Enter);

            Assert.That(Order, Is.Empty);
            Assert.That((maps.Model.Panel, maps.Model.Side, maps.Model.Focus),
                Is.EqualTo((GetMapsPanel.None, GetMapsSide.Map, (GetMapsFocus?)GetMapsFocus.List)));
        }

        [TestCase(Key.Enter, 0)]
        [TestCase(Key.Escape, 0)]
        [TestCase(Key.Escape, 1)]
        public void KeepingTheDownloadsChangesNothing(Key key, int cursor)
        {
            Download(6);
            AskToCancelAll();
            if (cursor == 1) maps.Press(Key.Tab);
            Assert.That(maps.Model.PanelCursor, Is.EqualTo(cursor));

            maps.Press(key);

            Assert.That(Order, Is.EqualTo(new long[] { 1, 2, 3, 4, 5, 6 }));
            Assert.That((maps.Model.Panel, maps.Model.Side, maps.Model.Focus, maps.Model.FocusIndex),
                Is.EqualTo((GetMapsPanel.None, GetMapsSide.Downloads, (GetMapsFocus?)GetMapsFocus.QueueHeader, 1)));
        }

        [Test]
        public void WhileTheQuestionIsThereTheKeysDoNothingElse()
        {
            Download(6);
            maps.Type("invented");
            AskToCancelAll();

            foreach (var key in new[] { Key.Delete, Key.BackSpace, Key.PageDown, Key.End }) maps.Press(key);
            maps.Press(Key.Home, ModifierKeys.Control);
            maps.Press(Key.J, ModifierKeys.Control);
            maps.Type("n");

            Assert.That((maps.Model.Panel, maps.Screen.Query), Is.EqualTo((GetMapsPanel.CancelAll, "invented")));
            Assert.That(Order, Is.EqualTo(new long[] { 1, 2, 3, 4, 5, 6 }));
            foreach (var (key, cursor) in new[] { (Key.Tab, 1), (Key.Tab, 0), (Key.Down, 1), (Key.Right, 1), (Key.Up, 0), (Key.Left, 0) })
            {
                maps.Press(key);
                Assert.That(maps.Model.PanelCursor, Is.EqualTo(cursor), key.ToString());
            }
        }

        [Test]
        public void TheQuestionGoesWhenNothingIsLeftToCancel()
        {
            Download(3);
            AskToCancelAll();

            release.SetResult();
            maps.Until(() => maps.Model.Queue.All(j => j.Finished), "all of them");

            Assert.That((maps.Model.Panel, maps.Model.CancelQuestion), Is.EqualTo((GetMapsPanel.None, (object?)null)));
            Assert.That(maps.Model.Queue.Count, Is.EqualTo(3));
            maps.Press(Key.Enter);
            Assert.That((maps.PlayedOwn, maps.Played.Count, maps.Screen.IsOpen), Is.EqualTo((0, 0, true)), "a press meant for the question starts no song");
        }

        [Test]
        public void CancelAllAlsoTakesTheChosenMapsThatAreStillBeingAdded()
        {
            maps.Intercept = request => request.RequestUri!.AbsolutePath == "/api/v1/maps" ? GetMapsWorld.Listing(50, request.RequestUri!) : null;
            maps.World.Server.Hold = (0, release.Task);
            maps.OpenWith();
            maps.Press(Key.Enter, ModifierKeys.Shift);
            maps.Focus(GetMapsFocus.ChooseAll);
            maps.Press(Key.Enter);
            maps.Screen.HandleKey(Key.Enter, ModifierKeys.Control);
            Assert.That(Order.Length, Is.EqualTo(20), "the first of them");
            // Without a step of the game in between, which would add the next.
            maps.Screen.Publish();
            maps.Screen.HandleKey(Key.J, ModifierKeys.Control);
            maps.Screen.HandleKey(Key.Up, ModifierKeys.None);
            maps.Screen.HandleKey(Key.Right, ModifierKeys.None);
            maps.Screen.HandleKey(Key.Enter, ModifierKeys.None);
            maps.Screen.HandleKey(Key.Right, ModifierKeys.None);
            maps.Screen.HandleKey(Key.Enter, ModifierKeys.None);

            for (int i = 0; i < 5; i++) maps.Step();

            Assert.That(maps.Model.Panel, Is.EqualTo(GetMapsPanel.None));
            Assert.That(Order, Is.Empty);
        }

        [Test]
        public void TheFinishedOnesAreDismissedAndTheFocusGoesBackToTheList()
        {
            Download(3);
            release.SetResult();
            maps.Until(() => maps.Model.Queue.All(j => j.Finished), "all of them");
            maps.Step(1_000.0);
            ShowDownloads();
            Assert.That(maps.Model.Downloads.Open, Is.Empty, "with nothing else to show they are listed by themselves");
            Assert.That(Focused, Is.EqualTo(1));

            maps.Press(Key.Up);
            Assert.That((maps.Model.Focus, maps.Model.FocusIndex), Is.EqualTo(((GetMapsFocus?)GetMapsFocus.QueueDone, 1)), "there is nothing to fold");
            maps.Press(Key.Left);
            Assert.That(maps.Model.FocusIndex, Is.EqualTo(1));
            maps.Press(Key.Enter);

            Assert.That(maps.Model.Queue, Is.Empty);
            Assert.That(maps.Model.Owned, Is.SupersetOf(new long[] { 1, 2, 3 }), "the maps stay");
            Assert.That(maps.Model.Focus, Is.EqualTo(GetMapsFocus.List));
        }

        [Test]
        public void TheLongListFollowsTheFocus()
        {
            Download(40);
            ShowDownloads();
            var layout = GetMapsView.LayoutOf(maps.Model.Downloads, false, false);
            Assert.That(maps.Model.QueueScroll, Is.Zero);

            maps.Press(Key.End);
            Assert.That(maps.Model.QueueScroll, Is.EqualTo(maps.Model.Downloads.OpenHeight - layout.Open.Height).Within(0.01f));
            for (int i = 0; i < 40; i++)
            {
                maps.Press(Key.Up);
                if (Focused is not { } number) break;
                var row = maps.Model.Downloads.RowOf(number)!.Value;
                float top = row.Top - maps.Model.QueueScroll;
                Assert.That(top, Is.GreaterThanOrEqualTo(row.Group == DownloadGroup.Waiting ? DownloadList.HeadingHeight : 0f), $"{number} is clear of the heading");
                Assert.That(top + row.Height, Is.LessThanOrEqualTo(layout.Open.Height + 0.01f));
            }
            Assert.That(maps.Model.QueueScroll, Is.Zero);
            maps.Press(Key.Down);
            maps.Press(Key.PageDown);
            Assert.That(Focused, Is.EqualTo(9));
            maps.Press(Key.PageUp);
            Assert.That(Focused, Is.EqualTo(1));
        }

        [Test]
        public void TheKeysOfTheListAreTheMapsElsewhere()
        {
            Download(5);

            maps.Press(Key.Delete);
            maps.Press(Key.Home, ModifierKeys.Control);
            maps.Press(Key.Down, ModifierKeys.Control);

            Assert.That(Order, Is.EqualTo(new long[] { 1, 2, 3, 4, 5 }));
        }

        [Test]
        public void ALineAtRestBuildsNothingOnTheTabOfTheDownloads()
        {
            maps.World.Disk.Free = 1L << 40;
            Download(4);
            ShowDownloads();
            maps.Until(() => maps.Model.Free != null, "the free space");
            Queue.PauseAll();
            for (int i = 0; i < 100; i++) maps.Screen.Update();
            var model = maps.Model;

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 500; i++) maps.Screen.Update();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(maps.Model, Is.SameAs(model));
            Assert.That(allocated, Is.Zero);
        }
    }
}
