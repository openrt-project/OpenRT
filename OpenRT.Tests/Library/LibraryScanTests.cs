using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Library;
using OpenRT.Storage;

namespace OpenRT.Tests.Library
{
    [TestFixture]
    public class LibraryScanTests
    {
        private TestLibraryFolder folder = null!;

        [SetUp]
        public void SetUp() => folder = new TestLibraryFolder();

        [TearDown]
        public void TearDown() => folder.Dispose();

        private List<BeatmapSet> Load(
            InventedSource source,
            Action<LibraryProgress>? progress = null,
            Action<IReadOnlyList<BeatmapSet>>? portion = null,
            CancellationToken cancel = default)
        {
            using var database = OpenRtDatabase.Open(folder.Root);
            using var library = new SongLibrary(folder.Root, new LibraryStore(database)) { Sources = () => new SongSource[] { source } };
            return library.Load(progress, portion, cancel);
        }

        [Test]
        public void FoldersTheSearchLeftOutAreCountedForTheirSongFolder()
        {
            string deep = Path.Combine(Enumerable.Range(1, ExternalFolderChartSource.MaxScanDepth).Select(i => $"level-{i}").ToArray());
            folder.OsuFolder(Path.Combine(deep, "too-deep"), "Lost");
            folder.OsuFolder("near", "Near");
            LibraryProgress? last = null;
            using var database = OpenRtDatabase.Open(folder.Root);
            using var library = new SongLibrary(folder.Root, new LibraryStore(database));

            library.Load(now => last = now);

            Assert.That(last!.Folders[folder.External], Is.EqualTo(new FolderProgress(Found: 1, Done: 1, Searching: false, NotSearched: 1)));
        }

        [Test]
        public void SongsArriveInPortionsWhileTheRestIsRead()
        {
            var source = new InventedSource(songs: 400, charts: 2) { ReadDelay = TimeSpan.FromMilliseconds(10) };
            var portions = new List<(int Sets, int Done)>();
            var seen = new HashSet<BeatmapSet>();
            int done = 0;

            var sets = Load(source, now => done = now.Done, portion =>
            {
                portions.Add((portion.Count, done));
                seen.UnionWith(portion);
            });

            Assert.That(portions, Is.Not.Empty);
            Assert.That(portions[0].Done, Is.LessThan(400), "the first songs come before the last is read");
            Assert.That(seen, Is.SubsetOf(sets), "a portion holds the sets the whole list holds");
            Assert.That(sets, Has.Count.EqualTo(400));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void OfTwoCopiesTheNewestIsKeptWhicheverIsReadFirst(bool newestReadFirst)
        {
            var old = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            // Song 1 is the newer copy of song 0; one of the two is held back until the other has been read.
            using var other = new ManualResetEventSlim();
            var source = new InventedSource(songs: 2, charts: 1)
            {
                Copy = number => ("twice", old.AddDays(number)),
                Reading = number =>
                {
                    if (number == (newestReadFirst ? 0 : 1)) HangGuard.Wait(other, "the other copy to be read");
                }
            };
            using var database = OpenRtDatabase.Open(folder.Root);
            using var library = new SongLibrary(folder.Root, new LibraryStore(database))
            {
                Sources = () => new SongSource[] { source },
                Readers = 2,
                ReadDone = _ => other.Set()
            };

            var sets = library.Load();

            Assert.That(sets.Single().Meta.SongName, Is.EqualTo("Invented Song 00001"));
        }

        [Test]
        public void AStoppedScanKeepsWhatItReadAndTheNextReadsOnlyTheRest()
        {
            using var stop = new CancellationTokenSource();
            var read = new List<int>();
            var first = new InventedSource(songs: 500, charts: 1)
            {
                Reading = number =>
                {
                    lock (read) read.Add(number);
                    if (number >= 250) stop.Cancel();
                }
            };

            var partial = Load(first, cancel: stop.Token);
            long kept = folder.Query<long>("SELECT COUNT(*) FROM map_sets WHERE state = 0");

            Assert.That(partial.Count, Is.InRange(200, 499));
            Assert.That(kept, Is.EqualTo(partial.Count), "everything that was read is kept");

            var again = new List<int>();
            var rest = Load(new InventedSource(songs: 500, charts: 1) { Reading = number => { lock (again) again.Add(number); } });

            Assert.That(rest, Has.Count.EqualTo(500));
            Assert.That(again, Has.Count.EqualTo(500 - kept));
        }

        [Test]
        public void AScanOfUnchangedSongsGivesTheSameObjectsAgain()
        {
            folder.OneOfEveryKind();
            using var database = OpenRtDatabase.Open(folder.Root);
            using var library = new SongLibrary(folder.Root, new LibraryStore(database));

            var first = library.Load();
            folder.OsuFolder("mania", "Mania again", firstNote: 2000);
            var second = library.Load();

            Assert.That(second.Count(first.Contains), Is.EqualTo(first.Count - 1), "only the changed song is a new object");
        }

        [Test]
        public void NoPortionIsHandedOutOnceAPlayHasStarted()
        {
            using var database = OpenRtDatabase.Open(folder.Root);
            using var library = new SongLibrary(folder.Root, new LibraryStore(database))
            {
                Sources = () => new SongSource[] { new InventedSource(songs: 300, charts: 1) { ReadDelay = TimeSpan.FromMilliseconds(10) } }
            };
            using var paused = new ManualResetEventSlim();
            int portions = 0;
            var load = Task.Run(() => library.Load(portion: _ =>
            {
                // The play starts with the first portion, and ends before the rest is handed out.
                if (Interlocked.Increment(ref portions) != 1) return;
                library.Pause();
                paused.Set();
            }));

            HangGuard.Wait(paused, "the first portion");
            // Longer than a portion waits, with the songs that were being read still to be handed out.
            Thread.Sleep(2000);
            Assert.That(Volatile.Read(ref portions), Is.EqualTo(1));

            library.Resume();
            HangGuard.Wait("the resumed scan", load);
            Assert.That(load.Result, Has.Count.EqualTo(300));
        }

        [Test]
        public void APlayThatStartsAsTheLastSongIsReadHoldsTheEndOfTheScan()
        {
            using var database = OpenRtDatabase.Open(folder.Root);
            SongLibrary library = null!;
            using var read = new ManualResetEventSlim();
            int songs = 0;
            using var owned = library = new SongLibrary(folder.Root, new LibraryStore(database))
            {
                Sources = () => new SongSource[] { new InventedSource(songs: 20, charts: 1) },
                ReadDone = _ =>
                {
                    if (++songs < 20) return;
                    library.Pause();
                    read.Set();
                }
            };

            var load = Task.Run(() => library.Load());
            HangGuard.Wait(read, "the last song to be read");
            Assert.That(load.Wait(TimeSpan.FromMilliseconds(500)), Is.False, "saving and sorting wait for the play to end");

            library.Resume();
            HangGuard.Wait("the resumed scan", load);
            Assert.That(load.Result, Has.Count.EqualTo(20));
        }

        [Test]
        public void ASongFolderThatIsNotThereIsReportedAndTheLibraryIsNotWhole()
        {
            folder.OsuFolder("near", "Near");
            using var database = OpenRtDatabase.Open(folder.Root);
            using var library = new SongLibrary(folder.Root, new LibraryStore(database));

            library.Load();
            Assert.That((library.IsAway(folder.External), library.LastScanWhole), Is.EqualTo((false, true)));

            Directory.Move(folder.External, folder.External + "-unplugged");
            library.Load();

            Assert.That((library.IsAway(folder.External), library.LastScanWhole), Is.EqualTo((true, false)));
        }

        private static BeatmapSet Set(string title, string key) => new()
        {
            Meta = new BeatmapMeta { SongName = title, ArtistName = "Nobody" },
            SetKey = key
        };

        [Test]
        public void APortionLeavesWhatWasShownAndReplacesOnlyWhatItAddedItself()
        {
            var shown = Set("Bravo", "b");
            var portions = new LibraryPortions(new[] { shown });

            var first = portions.Add(new[] { Set("Delta", "d"), Set("Alpha", "a"), Set("Bravo anew", "b") })!;
            var newer = Set("Delta", "d");
            var second = portions.Add(new[] { newer })!;

            Assert.That(first.Select(s => s.Meta.SongName), Is.EqualTo(new[] { "Alpha", "Bravo", "Delta" }));
            Assert.That(second.Select(s => s.SetKey), Is.EqualTo(new[] { "a", "b", "d" }));
            Assert.That(second[1], Is.SameAs(shown));
            Assert.That(second[2], Is.SameAs(newer));
            Assert.That(portions.Add(new[] { Set("Bravo anew", "b") }), Is.Null);
        }

        [Test]
        public void TheTimeLeftIsSaidOnlyOnceThePaceIsSteady()
        {
            var steady = new ReadingPace();
            var uneven = new ReadingPace();
            for (int second = 0; second <= 20; second++)
            {
                steady.Note(second * 1000.0, second * 100);
                uneven.Note(second * 1000.0, second <= 10 ? second * 200 : 2000 + (second - 10) * 20);
                if (second < 8) Assert.That(steady.MinutesLeft(30_000), Is.Null, "too early to say");
            }

            Assert.That(steady.MinutesLeft(30_000), Is.EqualTo(5));
            Assert.That(steady.MinutesLeft(5_000), Is.Null, "less than a minute");
            Assert.That(uneven.MinutesLeft(30_000), Is.Null, "the pace fell");
        }
    }
}
