using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.MapDownloads;

namespace OpenRT.Tests.MapDownloads
{
    [TestFixture]
    public class MapSearchTests
    {
        /// <summary>A server whose answers to the list a test gives one by one.</summary>
        private sealed class Lists : IMapServer
        {
            public List<(MapQuery Query, string? Cursor, TaskCompletionSource<MapAnswer<MapPage>> Answer, CancellationToken Cancel)> Asked { get; } = new();

            public Task<MapAnswer<MapPage>> ListAsync(MapQuery query, string? cursor, CancellationToken cancel)
            {
                var answer = new TaskCompletionSource<MapAnswer<MapPage>>();
                lock (Asked) Asked.Add((query, cursor, answer, cancel));
                return answer.Task;
            }

            public Task<MapAnswer<MapCounts>> CountsAsync(CancellationToken cancel) => Task.FromResult<MapAnswer<MapCounts>>(
                new MapAnswer<MapCounts>.Ok(new MapCounts(new[] { new ModeCount("30k", 3) }, new[] { new GameCount("rhythmtyper", 3) })));

            public Task<MapAnswer<ListedMap>> MapAsync(long number, CancellationToken cancel) => throw new NotSupportedException();
            public Task<MapAnswer<MapFileList>> FilesAsync(long number, long version, CancellationToken cancel) => throw new NotSupportedException();
            public Task<MapAnswer<Uri>> AddressAsync(string sha256, CancellationToken cancel) => throw new NotSupportedException();
            public Task<MapAnswer<byte[]>> PictureAsync(string sha256, CancellationToken cancel) => throw new NotSupportedException();
            public Task<MapAnswer<MapContent>> OpenFileAsync(Uri address, long from, string? tag, CancellationToken cancel) =>
                throw new NotSupportedException();
            public void Dispose() { }
        }

        private readonly DateTimeOffset start = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);
        private Lists server = null!;
        private MapSearch search = null!;
        private DateTimeOffset now;

        [SetUp]
        public void SetUp()
        {
            server = new Lists();
            now = start;
            search = new MapSearch(server, () => now, _ => { });
        }

        [TearDown]
        public void TearDown()
        {
            search.Dispose();
            server.Dispose();
        }

        private static ListedMap Map(long number) => new(number, 1, "rhythmtyper", new[] { "30k" }, "Song " + number, "Artist", "Mapper",
            Array.Empty<MapCredit>(), "local", "English", false, null, null, null, 100, null, 1000, Array.Empty<ListedDifficulty>());

        private static MapAnswer<MapPage> Page(string? next, params long[] numbers) =>
            new MapAnswer<MapPage>.Ok(new MapPage(numbers.Select(Map).ToList(), next, Array.Empty<ListedMap>()));

        private static MapAnswer<MapPage> Fails(MapFault fault, TimeSpan? wait = null) =>
            new MapAnswer<MapPage>.Failed(new MapFailure(fault, "ERR_TEST", "test", wait));

        private void Asked(int count) => HangGuard.Until(() =>
        {
            lock (server.Asked) return server.Asked.Count >= count;
        }, $"question {count}");

        private void Answer(int question, MapAnswer<MapPage> answer)
        {
            Asked(question + 1);
            server.Asked[question].Answer.SetResult(answer);
            HangGuard.Until(() => search.Pending?.IsCompleted != false, "the answer to arrive");
            search.Update();
        }

        private long[] Shown => search.State.Maps.Select(m => m.Number).ToArray();

        [Test]
        public void PagesFollowTheCursorAndAMapShownIsNotShownTwice()
        {
            search.Show(new MapQuery());
            Assert.That(search.State.Phase, Is.EqualTo(SearchPhase.Loading));
            Answer(0, Page("c1", 1, 2));
            Assert.That((search.State.Phase, search.State.HasMore), Is.EqualTo((SearchPhase.Ready, true)));
            HangGuard.Until(() =>
            {
                search.Update();
                return search.Counts != null;
            }, "the counts");
            Assert.That(search.Counts!.Modes.Single().Maps, Is.EqualTo(3));

            search.LoadMore();
            search.LoadMore();
            Assert.That(search.State.Phase, Is.EqualTo(SearchPhase.LoadingMore));
            Answer(1, Page(null, 2, 3));

            Assert.That(Shown, Is.EqualTo(new[] { 1, 2, 3 }));
            Assert.That(server.Asked.Select(a => a.Cursor), Is.EqualTo(new[] { null, "c1" }));
            Assert.That(search.State.HasMore, Is.False);
            search.LoadMore();
            Assert.That(search.State.Phase, Is.EqualTo(SearchPhase.Ready));
        }

        [Test]
        public void AChangedQueryCancelsTheOneBeforeAndItsLateAnswerIsNotShown()
        {
            search.Show(new MapQuery { Text = "a" });
            Asked(1);
            search.Show(new MapQuery { Text = "ab" });
            Asked(2);
            Assert.That(server.Asked[0].Cancel.IsCancellationRequested, Is.True);

            Answer(1, Page(null, 2));
            server.Asked[0].Answer.SetResult(Page(null, 1));
            search.Update();

            Assert.That(Shown, Is.EqualTo(new[] { 2 }));
            Assert.That(search.State.Query!.Text, Is.EqualTo("ab"));
        }

        [Test]
        public void TheSameQueryIsNotAskedAgain()
        {
            search.Show(new MapQuery { Text = "a" });
            search.Show(new MapQuery { Text = "a" });
            Answer(0, Page(null, 1));
            search.Show(new MapQuery { Text = "a" });

            Assert.That(server.Asked, Has.Count.EqualTo(1));
        }

        [Test]
        public void AWaitTheServerAsksForIsKeptAndThenTheQuestionIsSentAgain()
        {
            search.Show(new MapQuery());
            Answer(0, Fails(MapFault.TooManyRequests, TimeSpan.FromSeconds(9)));
            Assert.That((search.State.Phase, search.State.RetryAt), Is.EqualTo((SearchPhase.Loading, (DateTimeOffset?)start.AddSeconds(9))));

            now = start.AddSeconds(8);
            search.Update();
            Assert.That(search.State.RetryAt, Is.Not.Null);
            now = start.AddSeconds(9);
            search.Update();
            Answer(1, Page(null, 1));

            Assert.That(Shown, Is.EqualTo(new[] { 1 }));
        }

        [Test]
        public void AChangedQueryKeepsTheWaitTheServerAskedFor()
        {
            search.Show(new MapQuery { Text = "a" });
            Answer(0, Fails(MapFault.TooManyRequests, TimeSpan.FromSeconds(9)));

            search.Show(new MapQuery { Text = "ab" });

            Assert.That((search.State.RetryAt, search.Pending), Is.EqualTo(((DateTimeOffset?)start.AddSeconds(9), (Task?)null)));
            now = start.AddSeconds(9);
            search.Update();
            Answer(1, Page(null, 1));
            Assert.That(server.Asked[1].Query.Text, Is.EqualTo("ab"));
        }

        [TestCase(MapFault.Offline)]
        [TestCase(MapFault.Unreachable)]
        [TestCase(MapFault.Closed)]
        public void AFailureIsShownAndAskedAgainOnlyWhenWanted(MapFault fault)
        {
            search.Show(new MapQuery());
            Answer(0, Fails(fault));
            Assert.That((search.State.Phase, search.State.Failure!.Fault), Is.EqualTo((SearchPhase.Failed, fault)));

            search.Retry();
            Answer(1, Page("c1", 1));
            search.LoadMore();
            Answer(2, Fails(fault));
            Assert.That(Shown, Is.EqualTo(new[] { 1 }), "the maps so far stay");

            search.Retry();
            Answer(3, Page(null, 2));
            Assert.That(Shown, Is.EqualTo(new[] { 1, 2 }));
            Assert.That(server.Asked[3].Cursor, Is.EqualTo("c1"));
        }

        [Test]
        public void ARefusedCursorStartsTheListAgain()
        {
            search.Show(new MapQuery());
            Answer(0, Page("c1", 1));
            search.LoadMore();
            Answer(1, Fails(MapFault.Refused));

            search.Retry();
            Answer(2, Page(null, 2));

            Assert.That(server.Asked[2].Cursor, Is.Null);
            Assert.That(Shown, Is.EqualTo(new[] { 2 }));
        }
    }
}
