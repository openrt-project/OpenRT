using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Library;
using OpenRT.UI.Notifications;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT.Tests.Library
{
    /// <summary>
    /// A fault while the library is read: a file with a date no calendar has, or a search that ends in a way nobody expected.
    /// It costs what cannot be read for now, and nothing beside it.
    /// </summary>
    [TestFixture]
    public class LibraryFaultTests
    {
        private TestLibraryFolder folder = null!;
        private string? memory;

        [SetUp]
        public void SetUp()
        {
            folder = new TestLibraryFolder();
            memory = null;
        }

        [TearDown]
        public void TearDown()
        {
            try
            {
                folder.Dispose();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                HangGuard.Until(() => TryDelete(folder.Root), "the game to let go of its files");
            }
            if (memory is { } left) HangGuard.Until(() => TryDelete(left), "the song in memory to go");
        }

        private static bool TryDelete(string root)
        {
            try
            {
                if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static void Link(string link, string target)
        {
            try
            {
                Directory.CreateSymbolicLink(link, target);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Assert.Ignore("This system does not let the test make a link: " + ex.Message);
            }
        }

        private static void TickUntil(LibraryGameRig rig, Func<bool> condition, string what) => HangGuard.Until(() =>
        {
            rig.Tick();
            return condition();
        }, what);

        private static List<string> Titles(LibraryGameRig rig) =>
            rig.Get<List<BeatmapSet>>("loadedBeatmaps").Select(set => set.Meta.SongName).ToList();

        // Starts the game, lets it read the library once and returns the titles it lists.
        private List<string> StartTheGame()
        {
            using var rig = new LibraryGameRig(folder.Root);
            rig.Call("DiscoverBeatmaps");
            TickUntil(rig, () => rig.Get<bool>("libraryApplied"), "the library to be taken");
            return Titles(rig);
        }

        // ---------------------------------------------------------------- a date no calendar has

        [StructLayout(LayoutKind.Sequential)]
        private struct FileTime
        {
            public long Seconds;
            public long Nanoseconds;
        }

        [DllImport("libc", EntryPoint = "utimensat", SetLastError = true)]
        private static extern int SetFileTimes(int folder, string path, FileTime[] times, int flags);

        // The first second of the year 10000, one more than .NET has a number for. Damaged archives and some drives leave
        // files with such dates.
        private static bool GiveAnImpossibleDate(string file)
        {
            const int fromHere = -100;
            const long year10000 = 253_402_300_800;
            var times = new[] { new FileTime { Seconds = year10000 }, new FileTime { Seconds = year10000 } };
            if (SetFileTimes(fromHere, file, times, 0) != 0) return false;
            try
            {
                _ = File.GetLastWriteTimeUtc(file);
                return false;
            }
            catch (ArgumentOutOfRangeException)
            {
                return true;
            }
        }

        // Some file systems keep no such date; the one in memory does, so the song is moved there behind a link.
        private void GiveAnImpossibleDateTo(string song, string file)
        {
            if (!OperatingSystem.IsLinux()) Assert.Ignore("Only on Linux does the test know how to set such a date.");
            if (GiveAnImpossibleDate(Path.Combine(song, file))) return;

            const string inMemory = "/dev/shm";
            if (!Directory.Exists(inMemory)) Assert.Ignore("No file system here keeps such a date.");
            memory = Path.Combine(inMemory, "openrt-dates-" + Guid.NewGuid().ToString("N"));
            string moved = Path.Combine(memory, Path.GetFileName(song));
            foreach (string from in Directory.GetFiles(song, "*", SearchOption.AllDirectories))
            {
                string to = Path.Combine(moved, Path.GetRelativePath(song, from));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(from, to);
            }
            Directory.Delete(song, recursive: true);
            Link(song, moved);
            if (!GiveAnImpossibleDate(Path.Combine(moved, file))) Assert.Ignore("No file system here keeps such a date.");
        }

        [Test]
        public void AFileWithAnImpossibleDateCostsItsOwnSongOnly()
        {
            folder.OsuFolder("a", "Alpha");
            string dated = folder.OsuFolder("b", "Bravo");
            folder.OsuFolder("c", "Charlie");
            Assert.That(StartTheGame(), Is.EqualTo(new[] { "Alpha", "Bravo", "Charlie" }));

            GiveAnImpossibleDateTo(dated, "audio.ogg");
            folder.OsuFolder("d", "Delta");

            // A reading that failed would list Bravo from before.
            Assert.That(StartTheGame(), Is.EqualTo(new[] { "Alpha", "Charlie", "Delta" }));
        }

        // ---------------------------------------------------------------- a source that fails

        // Lists its songs, then fails in a way nobody expected.
        private sealed class FailingSource : SongSource
        {
            private readonly InventedSource songs;

            public FailingSource(InventedSource songs) : base(songs.Root) => this.songs = songs;

            public bool Fails { get; set; }

            /// <summary>Called with the number of each song before it is listed, and with the number of songs at the end.</summary>
            public Action<int>? Listing { get; set; }

            public override bool HoldsFolders => true;

            public override bool IsAddedFolder => true;

            public override IEnumerable<string> List(Action<string, FolderSkip>? skipped = null)
            {
                int number = 0;
                foreach (string path in songs.List(skipped))
                {
                    Listing?.Invoke(number++);
                    yield return path;
                }
                Listing?.Invoke(number);
                if (Fails) throw new InvalidOperationException("nobody expected this");
            }

            public override FoundSong? Look(string path) => songs.Look(path);

            public override BeatmapSet? Read(string path) => songs.Read(path);

            public override IEnumerable<string> ChartFiles(string path) => songs.ChartFiles(path);
        }

        private static List<NotificationToast> Toasts(LibraryGameRig rig) =>
            (List<NotificationToast>)typeof(NotificationOverlay).GetField("activeToasts", BindingFlags.NonPublic | BindingFlags.Instance)!
                .GetValue(rig.Get<NotificationOverlay>("notificationOverlay"))!;

        [Test]
        public void ARefreshThatFailedKeepsTheSongsAndIsNotReportedAsDone()
        {
            using var rig = new LibraryGameRig(folder.Root);
            var source = new FailingSource(new InventedSource(songs: 20, charts: 1));
            rig.Set("songLibrary", new SongLibrary(folder.Root, rig.Store) { Sources = () => new SongSource[] { source } });
            rig.Call("DiscoverBeatmaps");
            TickUntil(rig, () => rig.Get<bool>("libraryApplied"), "the library to be taken");
            Assert.That(Titles(rig), Has.Count.EqualTo(20));

            source.Fails = true;
            rig.Call("RefreshLibrary");
            TickUntil(rig, () => !rig.Get<bool>("libraryLoading"), "the refresh to end");

            Assert.That(Titles(rig), Has.Count.EqualTo(20));
            Assert.That(Toasts(rig).Select(toast => toast.Title), Has.None.EqualTo(Texts.Messages.LibraryReloadedTitle()));
        }

        // The songs are read, but neither they nor those from before can be made ready for the screen.
        [Test]
        [NonParallelizable]
        public void AReadingWhoseSongsCannotBeMadeReadyEnds()
        {
            using var rig = new LibraryGameRig(folder.Root);
            rig.Set("songLibrary", new SongLibrary(folder.Root, rig.Store) { Sources = () => new SongSource[] { new InventedSource(songs: 20, charts: 1) } });
            var dates = rig.Get<object>("dateAdded");
            rig.Set("dateAdded", null);
            LibraryState State() => ((SongSelectInput)rig.Call("SongSelectInputNow")!).State;

            string[] faults = ConsoleLog.LinesWith("ERR_LIBRARY_PREPARE_FAILED", () =>
            {
                rig.Call("DiscoverBeatmaps");
                TickUntil(rig, () => !rig.Get<bool>("libraryLoading"), "the reading to end");
            });
            Assert.That(faults, Has.Length.EqualTo(1));
            Assert.That((State(), rig.Call("ReadingLine")), Is.EqualTo((LibraryState.Empty, (object?)null)));

            rig.Set("dateAdded", dates);
            rig.Call("RefreshLibrary");
            TickUntil(rig, () => !rig.Get<bool>("libraryLoading"), "the songs to be read again");
            Assert.That(Titles(rig), Has.Count.EqualTo(20));
        }

        [Test]
        public void AReadingThatFailsShowsTheSongsTheReadingBeforeListed()
        {
            var source = new FailingSource(new InventedSource(songs: 20, charts: 1));
            int Songs()
            {
                using var rig = new LibraryGameRig(folder.Root);
                rig.Set("songLibrary", new SongLibrary(folder.Root, rig.Store) { Sources = () => new SongSource[] { source } });
                rig.Call("DiscoverBeatmaps");
                TickUntil(rig, () => rig.Get<bool>("libraryApplied"), "the library to be taken");
                return Titles(rig).Count;
            }
            Assert.That(Songs(), Is.EqualTo(20));

            source.Fails = true;

            Assert.That(Songs(), Is.EqualTo(20), "at the next start of the game");
        }

        // Two copies of one song, the second one newer. At the next start the reading fails once the screen shows one of them.
        // The newer one stays when the database does not have it yet, and comes back when only the older one was read.
        [TestCase(true)]
        [TestCase(false)]
        public void AReadingThatFailsLeavesTheNewerCopyOfASong(bool theNewerOneIsNewToTheGame)
        {
            var day = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            FailingSource Copy(string name, int written) =>
                new(new InventedSource(songs: 1, charts: 1, name) { Copy = _ => ("twice", day.AddDays(written)) });
            var older = Copy("older-copy", 1);
            var newer = Copy("newer-copy", 9);
            string Shown(LibraryGameRig rig) => rig.Get<List<BeatmapSet>>("loadedBeatmaps").Select(set => set.FolderPath).SingleOrDefault() ?? "";
            using (var rig = new LibraryGameRig(folder.Root))
            {
                var sources = theNewerOneIsNewToTheGame ? new SongSource[] { older } : new SongSource[] { older, newer };
                rig.Set("songLibrary", new SongLibrary(folder.Root, rig.Store) { Sources = () => sources });
                rig.Call("DiscoverBeatmaps");
                TickUntil(rig, () => rig.Get<bool>("libraryApplied"), "the library to be taken");
            }

            using var shown = new ManualResetEventSlim();
            newer.Listing = number =>
            {
                if (number != (theNewerOneIsNewToTheGame ? 1 : 0)) return;
                shown.Wait(HangGuard.Limit);
                throw new InvalidOperationException("nobody expected this");
            };
            using var next = new LibraryGameRig(folder.Root);
            next.Set("songLibrary", new SongLibrary(folder.Root, next.Store) { Sources = () => new SongSource[] { older, newer } });
            next.Call("DiscoverBeatmaps");
            string first = theNewerOneIsNewToTheGame ? newer.Root : older.Root;
            TickUntil(next, () => Shown(next).StartsWith(first, StringComparison.Ordinal), "one copy to be shown");
            shown.Set();
            TickUntil(next, () => !next.Get<bool>("libraryLoading"), "the reading to end");

            Assert.That(Path.GetDirectoryName(Shown(next)), Is.EqualTo(newer.Root));
        }
    }
}
