using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Library;
using OpenRT.Storage;

namespace OpenRT.Tests.Library
{
    /// <summary>
    /// A reading that is stopped or held: the search of the folders stops and waits as the reading of songs does, and what a
    /// stopped reading left behind changes nothing once the next one is under way.
    /// </summary>
    [TestFixture]
    public class LibraryStopTests
    {
        private TestLibraryFolder folder = null!;

        [SetUp]
        public void SetUp() => folder = new TestLibraryFolder();

        [TearDown]
        public void TearDown() => folder.Dispose();

        // The first song takes so long to read that the stopped reading gives up waiting for it. It is read again meanwhile.
        [Test]
        public void ASongStillBeingReadWhenItsReadingWasStoppedChangesNothingLater()
        {
            using var begun = new ManualResetEventSlim();
            using var goOn = new ManualResetEventSlim();
            int reads = 0;
            var source = new InventedSource(songs: 3, charts: 1)
            {
                Reading = number =>
                {
                    if (number != 0 || Interlocked.Increment(ref reads) != 1) return;
                    begun.Set();
                    goOn.Wait(HangGuard.Limit);
                }
            };
            using var database = OpenRtDatabase.Open(folder.Root);
            using var library = new SongLibrary(folder.Root, new LibraryStore(database)) { Sources = () => new SongSource[] { source }, Readers = 2 };
            using var stop = new CancellationTokenSource();
            var stopped = Task.Run(() => library.Load(cancel: stop.Token));
            HangGuard.Wait(begun, "the slow song to be read");
            stop.Cancel();
            HangGuard.Wait("the stopped reading", stopped);
            var inHand = library.Load();
            Assert.That(inHand, Has.Count.EqualTo(3));

            goOn.Set();

            for (int reading = 0; reading < 40; reading++)
            {
                // Time in which the reader left behind ends.
                Thread.Sleep(10);
                var again = library.Load();
                for (int i = 0; i < 3; i++) Assert.That(again[i], Is.SameAs(inHand[i]), $"song {i} of reading {reading}, which did not change");
            }
        }

        // The search of the stopped reading is still at a folder when the next reading has found it there.
        [Test]
        public void ASearchStillGoingWhenItsReadingWasStoppedSaysNothingLaterAboutTheFolder()
        {
            folder.OsuFolder("near", "Near");
            using var begun = new ManualResetEventSlim();
            using var goOn = new ManualResetEventSlim();
            int searches = 0;
            using var database = OpenRtDatabase.Open(folder.Root);
            using var library = new SongLibrary(folder.Root, new LibraryStore(database))
            {
                ListSubfolders = at =>
                {
                    if (Interlocked.Increment(ref searches) == 1)
                    {
                        begun.Set();
                        goOn.Wait(HangGuard.Limit);
                    }
                    return at.EnumerateDirectories();
                }
            };
            using var stop = new CancellationTokenSource();
            var stopped = Task.Run(() => library.Load(cancel: stop.Token));
            HangGuard.Wait(begun, "the folder to be searched");
            stop.Cancel();
            HangGuard.Wait("the stopped reading", stopped);
            Assert.That(library.Load(), Has.Count.EqualTo(1));
            Directory.Move(folder.External, folder.External + "-unplugged");

            goOn.Set();

            // Time in which the search left behind ends.
            for (int i = 0; i < 40; i++)
            {
                Thread.Sleep(10);
                Assert.That(library.IsAway(folder.External), Is.False, "as the last reading found it");
            }
        }

        // ---------------------------------------------------------------- the search of the folders

        private const int EnoughFolders = 1000;

        // As many folders as a drive full of other things has, and no song in any of them.
        private static IEnumerable<DirectoryInfo> TwoFoldersIn(DirectoryInfo at) =>
            new[] { new DirectoryInfo(Path.Combine(at.FullName, "a")), new DirectoryInfo(Path.Combine(at.FullName, "b")) };

        [Test]
        public void AStopAlsoEndsTheSearchOfFoldersWithoutSongs()
        {
            using var stop = new CancellationTokenSource();
            int before = 0, after = 0;
            using var database = OpenRtDatabase.Open(folder.Root);
            using var library = new SongLibrary(folder.Root, new LibraryStore(database))
            {
                ListSubfolders = at =>
                {
                    if (stop.IsCancellationRequested) Interlocked.Increment(ref after);
                    else if (Interlocked.Increment(ref before) == 10) stop.Cancel();
                    // The test ends a search that does not end by itself.
                    return Volatile.Read(ref after) >= EnoughFolders ? Array.Empty<DirectoryInfo>() : TwoFoldersIn(at);
                }
            };

            library.Load(cancel: stop.Token);

            Assert.That(Volatile.Read(ref after), Is.LessThan(EnoughFolders / 10), "folders searched after the stop");
        }

        [Test]
        public void ThePauseForAPlayAlsoHoldsTheSearchOfFoldersWithoutSongs()
        {
            int before = 0, during = 0;
            bool resumed = false;
            using var paused = new ManualResetEventSlim();
            using var database = OpenRtDatabase.Open(folder.Root);
            SongLibrary library = null!;
            library = new SongLibrary(folder.Root, new LibraryStore(database))
            {
                ListSubfolders = at =>
                {
                    if (Volatile.Read(ref resumed)) return Array.Empty<DirectoryInfo>();
                    if (paused.IsSet) return Interlocked.Increment(ref during) >= EnoughFolders ? Array.Empty<DirectoryInfo>() : TwoFoldersIn(at);
                    if (Interlocked.Increment(ref before) == 10)
                    {
                        library.Pause();
                        paused.Set();
                    }
                    return TwoFoldersIn(at);
                }
            };
            var load = Task.Run(() => library.Load());
            HangGuard.Wait(paused, "the search to be under way");

            // Time in which a search that is not held goes on.
            SpinWait.SpinUntil(() => Volatile.Read(ref during) >= EnoughFolders, 1000);
            int searched = Volatile.Read(ref during);
            Volatile.Write(ref resumed, true);
            library.Resume();
            HangGuard.Wait("the resumed search", load);
            library.Dispose();

            Assert.That(searched, Is.LessThan(EnoughFolders / 10), "folders searched while a chart is played");
        }

        // The folder of another game has every song in a folder of its own, all side by side.
        private const int SongsSideBySide = 5000;

        private static IEnumerable<DirectoryInfo> SideBySide(DirectoryInfo at, Action<int> taken)
        {
            for (int i = 0; i < SongsSideBySide; i++)
            {
                taken(i);
                yield return new DirectoryInfo(Path.Combine(at.FullName, $"song-{i:00000}"));
            }
        }

        [Test]
        public void AStopAlsoEndsTheListingOfOneLargeFolder()
        {
            using var stop = new CancellationTokenSource();
            int after = 0;
            using var database = OpenRtDatabase.Open(folder.Root);
            using var library = new SongLibrary(folder.Root, new LibraryStore(database))
            {
                ListSubfolders = at => at.FullName != folder.External ? Array.Empty<DirectoryInfo>() : SideBySide(at, number =>
                {
                    if (number == 10) stop.Cancel();
                    if (number > 10) Interlocked.Increment(ref after);
                })
            };

            library.Load(cancel: stop.Token);

            Assert.That(Volatile.Read(ref after), Is.LessThan(SongsSideBySide / 10), "folders looked at after the stop");
        }

        [Test]
        public void ThePauseForAPlayAlsoHoldsTheListingOfOneLargeFolder()
        {
            int during = 0;
            using var ended = new ManualResetEventSlim();
            using var database = OpenRtDatabase.Open(folder.Root);
            SongLibrary library = null!;
            library = new SongLibrary(folder.Root, new LibraryStore(database))
            {
                ListSubfolders = at => at.FullName != folder.External ? Array.Empty<DirectoryInfo>() : SideBySide(at, number =>
                {
                    if (number == 10) library.Pause();
                    if (number > 10 && library.Paused) Interlocked.Increment(ref during);
                    if (number == SongsSideBySide - 1) ended.Set();
                })
            };
            var load = Task.Run(() => library.Load());

            // Time in which a listing that is not held ends.
            ended.Wait(1000);
            int looked = Volatile.Read(ref during);
            library.Resume();
            HangGuard.Wait("the resumed search", load);
            library.Dispose();

            Assert.That(looked, Is.LessThan(SongsSideBySide / 10), "folders looked at while a chart is played");
        }

        // A folder the player named, which is away.
        private sealed class AwaySource : SongSource
        {
            private int listings;

            public AwaySource(string root) : base(root) => MustBeThere = true;

            public Action? Listed { get; init; }

            public int Listings => Volatile.Read(ref listings);

            public override bool HoldsFolders => true;

            public override IEnumerable<string> List(Action<string, FolderSkip>? skipped = null)
            {
                Interlocked.Increment(ref listings);
                Listed?.Invoke();
                return Array.Empty<string>();
            }

            public override FoundSong? Look(string path) => null;

            public override BeatmapSet? Read(string path) => null;

            public override IEnumerable<string> ChartFiles(string path) => Array.Empty<string>();
        }

        // The play begins before the reading does, or at the end of the first of two folders.
        [TestCase(true)]
        [TestCase(false)]
        public void ThePauseForAPlayHoldsTheSearchBeforeTheNextFolderIsLookedAt(bool pausedFromTheStart)
        {
            using var database = OpenRtDatabase.Open(folder.Root);
            SongLibrary library = null!;
            using var paused = new ManualResetEventSlim();
            var first = new AwaySource(Path.Combine(folder.Root, "first"))
            {
                Listed = () =>
                {
                    if (pausedFromTheStart) return;
                    library.Pause();
                    paused.Set();
                }
            };
            var second = new AwaySource(Path.Combine(folder.Root, "second"));
            library = new SongLibrary(folder.Root, new LibraryStore(database)) { Sources = () => new SongSource[] { first, second } };
            if (pausedFromTheStart)
            {
                library.Pause();
                paused.Set();
            }
            var load = Task.Run(() => library.Load());
            HangGuard.Wait(paused, "the play to begin");
            var next = pausedFromTheStart ? first : second;

            // Time in which a search that is not held goes on.
            SpinWait.SpinUntil(() => next.Listings > 0 || library.IsAway(next.Root), 500);
            var during = (next.Listings, library.IsAway(next.Root));
            library.Resume();
            HangGuard.Wait("the resumed search", load);
            var after = (next.Listings, library.IsAway(next.Root));
            library.Dispose();

            Assert.That(during, Is.EqualTo((0, false)), "looked at while a chart is played");
            Assert.That(after, Is.EqualTo((1, true)));
        }

        [Test]
        public void AReadingStoppedBeforeItBeginsLooksAtNoFolder()
        {
            var source = new AwaySource(Path.Combine(folder.Root, "drive"));
            using var database = OpenRtDatabase.Open(folder.Root);
            using var library = new SongLibrary(folder.Root, new LibraryStore(database)) { Sources = () => new SongSource[] { source } };

            library.Load(cancel: new CancellationToken(canceled: true));

            Assert.That((source.Listings, library.IsAway(source.Root)), Is.EqualTo((0, false)));
        }

        // ---------------------------------------------------------------- the numbers

        // Its second song is found while a report is being made.
        private sealed class LateSource : SongSource
        {
            private readonly ManualResetEventSlim reported = new();

            public LateSource() : base(Path.Combine(Path.GetTempPath(), "openrt-made-up", "late")) { }

            public Func<bool> SearchEnded { get; set; } = () => true;

            public override bool HoldsFolders => true;

            // Asked by each report after it has taken the number of songs found.
            public override bool IsAddedFolder
            {
                get
                {
                    reported.Set();
                    SpinWait.SpinUntil(SearchEnded, HangGuard.Limit);
                    return true;
                }
            }

            public override IEnumerable<string> List(Action<string, FolderSkip>? skipped = null)
            {
                yield return Path.Combine(Root, "song-1");
                reported.Wait(HangGuard.Limit);
                yield return Path.Combine(Root, "song-2");
            }

            public override FoundSong? Look(string path) => null;

            public override BeatmapSet? Read(string path) => null;

            public override IEnumerable<string> ChartFiles(string path) => Array.Empty<string>();
        }

        [Test]
        public void TheNumberOfSongsIsFinalOnceTheSearchIsSaidToBeOver()
        {
            using var database = OpenRtDatabase.Open(folder.Root);
            using var library = new SongLibrary(folder.Root, new LibraryStore(database));
            var source = new LateSource();
            var reports = new List<LibraryProgress>();
            var scan = new LibraryScan(library, new SongSource[] { source }, new Dictionary<string, ChartIndexEntry>(StringComparer.Ordinal),
                reports.Add, null, CancellationToken.None);
            var searched = typeof(LibraryScan).GetField("searched", BindingFlags.NonPublic | BindingFlags.Instance)!;
            source.SearchEnded = () => (bool)searched.GetValue(scan)!;

            scan.Run();

            Assert.That(reports[^1].Found, Is.EqualTo(2));
            Assert.That(reports.Where(report => !report.Searching).Select(report => report.Found), Is.All.EqualTo(2));
        }
    }
}
