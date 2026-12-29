using OpenRT.MapDownloads;
using OpenRT.UI.Screens;

namespace OpenRT.Tests.MapDownloads
{
    /// <summary>The order in which the downloads are listed, how it is kept, and what is said of all of them together.</summary>
    [TestFixture]
    public class DownloadListTests
    {
        private const long Megabyte = 1024 * 1024;

        private static readonly DownloadState Queued = new DownloadState.Queued(), Paused = new DownloadState.Paused(),
            Running = new DownloadState.Downloading(), Adding = new DownloadState.Installing(),
            Done = new DownloadState.Done(DownloadOutcome.Installed),
            Offline = new DownloadState.Waiting(WaitReason.Connection, DateTimeOffset.UnixEpoch),
            Broken = new DownloadState.Failed(DownloadFailure.Connection), Refused = new DownloadState.Failed(DownloadFailure.DailyLimit);

        private static MapJob Job(long number, DownloadState state, long received = 0, long total = 10 * Megabyte) =>
            MapJob.Of(new MapDownload(number, 1, "Invented Song " + number, "Invented Artist", state, received, total), null);

        // A queue of maps 1, 2, 3 and so on in these states.
        private static MapJob[] Queue(params DownloadState[] states) => states.Select((state, i) => Job(i + 1, state)).ToArray();

        private static Dictionary<long, int> Places(MapJob[] queue) => queue.Select((job, at) => (job.Item.Number, at)).ToDictionary(p => p.Number, p => p.at);

        private static DownloadList Sorted(params MapJob[] queue) => DownloadList.Sorted(queue, Places(queue));

        private static DownloadList Kept(DownloadList list, params MapJob[] queue) => list.Kept(queue, Places(queue));

        private static long[] Of(DownloadList list, DownloadGroup group) =>
            list.Open.Concat(list.Finished).Where(row => row.Group == group && !row.IsHeading).Select(row => row.Number).ToArray();

        [Test]
        public void TheRunningOnesComeFirstThenTheWaitingThenTheFailedAndTheFinishedAreFolded()
        {
            var list = Sorted(Queue(Done, Queued, Broken, Running, Paused, Offline, Done, Adding));

            Assert.Multiple(() =>
            {
                Assert.That(list.Open.Select(row => row.Number), Is.EqualTo(new long[] { 4, 6, 8, 0, 2, 5, 0, 3 }), "0 stands for a heading");
                Assert.That(list.Finished.Select(row => row.Number), Is.EqualTo(new long[] { 1, 7 }));
                Assert.That(list.Headings.Select(h => h.Row.Group), Is.EqualTo(new[] { DownloadGroup.Waiting, DownloadGroup.Failed }));
                Assert.That((list.WaitingCount, list.FailedCount, list.FirstInLine), Is.EqualTo(("2", "1", 2L)));
                for (int i = 1; i < list.Open.Count; i++)
                    Assert.That(list.Open[i].Top, Is.EqualTo(list.Open[i - 1].Top + list.Open[i - 1].Height), $"line {i} follows the one before");
                Assert.That(list.OpenHeight, Is.EqualTo(list.Open[^1].Top + list.Open[^1].Height));
                foreach (var row in list.Open.Where(row => !row.IsHeading)) Assert.That(row.Place, Is.EqualTo(row.Number - 1));
            });
        }

        [Test]
        public void OneThatWaitsAloneHasNoHeading()
        {
            Assert.That(Sorted(Queue(Queued)).Headings, Is.Empty);
            Assert.That(Sorted(Queue(Queued, Done)).Headings, Is.Empty);
            Assert.That(Sorted(Queue(Queued, Queued)).Headings.Count, Is.EqualTo(1));
            Assert.That(Sorted(Queue(Queued, Running)).Headings.Count, Is.EqualTo(1));
        }

        [Test]
        public void AListThePlayerIsAtMovesNothing()
        {
            var list = Sorted(Queue(Running, Running, Queued, Queued, Broken, Done));

            var kept = Kept(list, Queue(Done, Broken, Running, Queued, Queued, Done));

            Assert.That(kept.Open.Select(r => (r.Group, r.Number, r.Top, r.Height)), Is.EqualTo(list.Open.Select(r => (r.Group, r.Number, r.Top, r.Height))));
            Assert.That(kept.Finished.Select(r => r.Number), Is.EqualTo(new long[] { 6 }), "the one that has just finished keeps its line");
            Assert.That(Of(Sorted(Queue(Done, Broken, Running, Queued, Queued, Done)), DownloadGroup.Finished), Is.EqualTo(new long[] { 1, 6 }));
        }

        [Test]
        public void WhatWaitsChangesPlacesInAKeptListAndNothingElseDoes()
        {
            var list = Sorted(Queue(Running, Queued, Queued, Queued, Queued));
            // The second has started since, and the last was moved before the others that wait.
            var queue = new[] { Job(1, Running), Job(2, Running), Job(5, Queued), Job(3, Queued), Job(4, Queued) };

            var kept = Kept(list, queue);

            Assert.That(Of(kept, DownloadGroup.Running), Is.EqualTo(new long[] { 1 }));
            Assert.That(Of(kept, DownloadGroup.Waiting), Is.EqualTo(new long[] { 2, 5, 3, 4 }));
            Assert.That(kept.WaitingCount, Is.EqualTo("3"));
        }

        [Test]
        public void AKeptListLosesWhatIsCancelledAndTakesNewOnesAtTheEndOfTheLine()
        {
            var list = Sorted(Queue(Running, Queued, Broken));

            var kept = Kept(list, Job(1, Running), Job(3, Broken), Job(8, Queued), Job(9, Running));

            Assert.That(Of(kept, DownloadGroup.Waiting), Is.EqualTo(new long[] { 8, 9 }));
            Assert.That(Of(kept, DownloadGroup.Failed), Is.EqualTo(new long[] { 3 }));
        }

        [Test]
        public void TheHeadingNamesTheDailyLimitOnlyWhenNothingElseFailed()
        {
            Assert.That(Sorted(Queue(Refused, Refused)).AllRefused, Is.True);
            Assert.That(Sorted(Queue(Refused, Broken)).AllRefused, Is.False);
            Assert.That(Sorted(Queue(Queued)).AllRefused, Is.False);
            Assert.That((Sorted(Queue(Broken, Broken, Queued)).CanRetryAll, Sorted(Queue(Broken, Broken)).CanRetryAll, Sorted(Queue(Broken, Queued)).CanRetryAll),
                Is.EqualTo((true, false, false)), "with nothing else to do the button stands over the list");
        }

        [Test]
        public void EachDownloadHasTheButtonsItNeeds()
        {
            var queue = Queue(Running, Adding, Queued, Paused, Broken, Done);
            var list = Sorted(queue);
            string Buttons(int number) => string.Join(' ', Enum.GetValues<DownloadButton>()
                .Where(button => list.Offers(list.RowOf(number)!.Value, queue[number - 1], button)));

            Assert.Multiple(() =>
            {
                Assert.That(Buttons(1), Is.EqualTo("Main Cancel"));
                Assert.That(Buttons(2), Is.EqualTo("Cancel"), "one that is being added cannot be paused");
                Assert.That(Buttons(3), Is.EqualTo("Main Cancel"), "the first in the line is the next one anyway");
                Assert.That(Buttons(4), Is.EqualTo("First Main Cancel"));
                Assert.That(Buttons(5), Is.EqualTo("Main Cancel"));
                Assert.That(Buttons(6), Is.EqualTo("Main"));
                Assert.That(list.Nearest(list.RowOf(1)!.Value, queue[0], DownloadButton.First), Is.EqualTo(DownloadButton.Main));
                Assert.That(list.Nearest(list.RowOf(2)!.Value, queue[1], DownloadButton.First), Is.EqualTo(DownloadButton.Cancel));
                Assert.That(list.Nearest(list.RowOf(6)!.Value, queue[5], DownloadButton.Cancel), Is.EqualTo(DownloadButton.Main));
            });
        }

        [Test]
        public void TheTabSaysHowManyAreLeftAndWhatHoldsThem()
        {
            static (string? State, string? Failed, string? Total) Said(params MapJob[] queue)
            {
                var s = DownloadSummary.Of(queue);
                return (s.State?.Value, s.FailedLine?.Value, s.Total?.Value);
            }

            Assert.Multiple(() =>
            {
                Assert.That(Said(), Is.EqualTo(((string?)null, (string?)null, (string?)null)));
                Assert.That(Said(Job(1, Running, 4 * Megabyte), Job(2, Queued), Job(3, Done, 10 * Megabyte)),
                    Is.EqualTo(("2 left", (string?)null, "14 MB of 30 MB")));
                Assert.That(Said(Job(1, Running), Job(2, Paused)).State, Is.EqualTo("2 left"));
                Assert.That(Said(Job(1, Paused), Job(2, Paused)).State, Is.EqualTo("Paused · 2 left"));
                Assert.That(Said(Job(1, Offline), Job(2, Queued)).State, Is.EqualTo("Offline · 2 left"));
                Assert.That(Said(Job(1, Broken), Job(2, Queued)), Is.EqualTo(("1 left", "1 failed", "0 MB of 10 MB")), "a failed one has no size to come");
                Assert.That(Said(Job(1, Refused), Job(2, Done)), Is.EqualTo(((string?)null, "1 failed", (string?)null)));
                Assert.That(Said(Job(1, Done), Job(2, Done)).State, Is.EqualTo("2 done"));
            });
        }

        [Test]
        public void TheShareCountsWhatWasTakenOffTheList()
        {
            var running = Job(1, Running, 5 * Megabyte);

            Assert.That(DownloadSummary.Of(new[] { running }).Share, Is.EqualTo(0.5f));
            Assert.That(DownloadSummary.Of(new[] { running }, dismissed: 30 * Megabyte).Share, Is.EqualTo(0.875f));
            Assert.That(DownloadSummary.Of(new[] { Job(1, Queued, 0, 0) }).Share, Is.Zero, "a size that is not known");
            Assert.That(DownloadSummary.Of(new[] { running, Job(2, Paused, 1), Job(3, Queued, 0, 7) }).Rest, Is.EqualTo(5 * Megabyte + 7), "paused ones do not come");
        }

        [Test]
        public void TheTimeLeftIsSaidOnceTheSpeedHasBeenMeasured()
        {
            var pace = new DownloadPace();
            const long Speed = 1_000, Rest = 300_000;
            int? At(double seconds, bool runs = true, long rest = Rest)
            {
                pace.Measure(seconds * 1000.0, runs, (long)(seconds * Speed), rest);
                return pace.Minutes;
            }

            for (int second = 0; second < 10; second++) Assert.That(At(second), Is.Null, $"after {second} seconds");
            Assert.That(At(10), Is.EqualTo(5));
            Assert.That(At(11, rest: 1), Is.EqualTo(1), "never less than a minute");
            Assert.That(At(12, rest: long.MaxValue / 2), Is.Null, "too long to be more than a guess");
            Assert.That(At(13), Is.EqualTo(5));
            Assert.That(At(14, runs: false), Is.Null, "nothing arrives");
            Assert.That(At(15), Is.Null, "measured anew");
            for (int second = 16; second < 60; second++) At(second);
            for (int second = 60; second < 120; second++) pace.Measure(second * 1000.0, true, 59 * Speed, Rest);
            Assert.That(pace.Minutes, Is.Null, "files are open but bring nothing");
        }
    }
}
