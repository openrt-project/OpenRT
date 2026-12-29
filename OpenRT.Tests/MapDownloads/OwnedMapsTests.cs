using System.Collections;
using System.Globalization;
using OpenRT.Beatmaps;
using OpenRT.MapDownloads;

namespace OpenRT.Tests.MapDownloads
{
    /// <summary>Which maps the player has: what asking costs, and when the answer may change.</summary>
    [TestFixture]
    public class OwnedMapsTests
    {
        /// <summary>A library that counts how often it is gone through by the thread a test watches.</summary>
        private sealed class WatchedLibrary : IReadOnlyList<BeatmapSet>
        {
            private readonly List<BeatmapSet> sets;
            private int watched;
            private int ended;

            public WatchedLibrary(List<BeatmapSet> sets) => this.sets = sets;

            public int? Watching { get; set; }

            /// <summary>How often the watched thread went through the sets.</summary>
            public int Watched => Volatile.Read(ref watched);

            /// <summary>How often any thread has gone through all of them.</summary>
            public int Ended => Volatile.Read(ref ended);

            public int Count => sets.Count;

            public BeatmapSet this[int index]
            {
                get
                {
                    Note();
                    return sets[index];
                }
            }

            public IEnumerator<BeatmapSet> GetEnumerator()
            {
                Note();
                return All();
            }

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

            private IEnumerator<BeatmapSet> All()
            {
                foreach (var set in sets) yield return set;
                Interlocked.Increment(ref ended);
            }

            private void Note()
            {
                if (Watching == Environment.CurrentManagedThreadId) Interlocked.Increment(ref watched);
            }
        }

        private DownloadWorld world = null!;

        [SetUp]
        public void SetUp() => world = new DownloadWorld();

        [TearDown]
        public void TearDown() => world.Dispose();

        private static List<BeatmapSet> Library(int sets, params string[] charts) => Enumerable.Range(0, sets)
            .Select(i => new BeatmapSet
            {
                Difficulties = new() { new BeatmapDifficulty { ChartHash = i < charts.Length ? charts[i] : i.ToString("x64", CultureInfo.InvariantCulture) } }
            })
            .ToList();

        [Test]
        public void AQuestionNeverGoesThroughTheLibraryOnTheAskingThread()
        {
            var listed = world.Listed(DownloadWorld.RhythmTyper());
            var library = new WatchedLibrary(Library(5_000, listed.Difficulties[0].Hash)) { Watching = Environment.CurrentManagedThreadId };
            var owned = new OwnedMaps(new DownloadStore(world.Charts, Path.Combine(world.Root, "other.json"), world.Disk, world.Log.Enqueue),
                () => DateTimeOffset.UtcNow, () => { });
            owned.SetLibrary(library);

            HangGuard.Until(() => owned.Presence(listed) == MapPresence.Present, "the index");

            Assert.That(library.Watched, Is.Zero);
        }

        [Test]
        public void TheNumberRisesWithTheChartsAndTheDownloadsAndNotWithoutThem()
        {
            var service = world.Service;
            // Asked before the map is added: once it is installed, the number has already risen.
            int before = service.PresenceVersion();
            var listed = world.Add(DownloadWorld.RhythmTyper());
            world.Finish();
            HangGuard.Until(() => service.PresenceVersion() > before, "the installed map to raise the number");
            Assert.That(service.Presence(listed), Is.EqualTo(MapPresence.Present));

            var library = new WatchedLibrary(Library(3));
            service.Update(library, playing: false);
            int empty = service.PresenceVersion();
            HangGuard.Until(() => service.PresenceVersion() > empty, "the new charts to raise the number");

            // The same charts in a list read again.
            var again = new WatchedLibrary(Library(3));
            int settled = service.PresenceVersion();
            service.Update(again, playing: false);
            HangGuard.Until(() =>
            {
                service.PresenceVersion();
                return again.Ended > 0;
            }, "the library to be read again");
            // An index is started only once the one before it is taken, and taking the same charts must change nothing.
            var next = new WatchedLibrary(Library(3));
            service.Update(next, playing: false);
            HangGuard.Until(() =>
            {
                service.PresenceVersion();
                return next.Ended > 0;
            }, "the index of the same charts to be taken");
            Assert.That(service.PresenceVersion(), Is.EqualTo(settled));
        }

        [Test]
        public void AnUpdateThatKeepsTheNotesIsOffered()
        {
            world.Add(DownloadWorld.RhythmTyper());
            world.Finish();
            world.Library = world.ReadLibrary();
            world.Step();
            var service = world.Service;
            // The same notes in a map that was never downloaded: once it counts as there, the library has been indexed.
            var copy = world.Listed(DownloadWorld.RhythmTyper(number: 5, mapsetId: "another-set"));
            HangGuard.Until(() => service.Presence(copy) == MapPresence.Present, "the index");

            var harder = DownloadWorld.RhythmTyper(version: 2, od: 9);
            var listed = world.Listed(harder);

            Assert.That(listed.Difficulties[0].Hash, Is.EqualTo(copy.Difficulties[0].Hash));
            Assert.That(service.Presence(listed), Is.EqualTo(MapPresence.Outdated));
            world.Service.Downloads.ClearFinished();
            world.Add(harder);
            Assert.That((world.Finish() as DownloadState.Done)?.Outcome, Is.EqualTo(DownloadOutcome.Installed));
            Assert.That(service.Presence(listed), Is.EqualTo(MapPresence.Present));
            Assert.That(world.ReadLibrary().Single().Difficulties[0].OverallDifficulty, Is.EqualTo(9.0));
        }
    }
}
