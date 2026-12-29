using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Library;
using OpenRT.UI.Screens;

namespace OpenRT.Tests.Library
{
    /// <summary>
    /// Reading the library waits while a chart is played, through the real start of a play and the real update step, and
    /// goes on however the play ends.
    /// </summary>
    [TestFixture]
    public class LibraryPlayTests
    {
        private const int Songs = 600;
        // Read at once; the songs after them wait until the play has started, however fast the machine is.
        private const int ReadBeforeThePlay = 300;
        private const int Readers = 2;

        private string root = null!;
        private LibraryGameRig rig = null!;
        private bool disposed;
        private int read;
        private int readAtTheStart;
        private ManualResetEventSlim started = null!;

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-library-play-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            rig = new LibraryGameRig(root);
            disposed = false;
            read = 0;
            started = new ManualResetEventSlim();
        }

        [TearDown]
        public void TearDown()
        {
            // A test that failed before its play began leaves readers waiting.
            started.Set();
            if (!disposed) rig.Dispose();
            started.Dispose();
            HangGuard.Until(() =>
            {
                try
                {
                    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                    if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
                    return true;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    return false;
                }
            }, "the game to let go of its files");
        }

        public enum PlayEnd
        {
            Quit,
            Results
        }

        [TestCase(PlayEnd.Quit)]
        [TestCase(PlayEnd.Results)]
        public void ReadingWaitsDuringAPlayAndGoesOnAfterIt(PlayEnd end)
        {
            StartAPlayWhileTheLibraryIsRead(playable: true);
            AssertReadingWaits();

            if (end == PlayEnd.Quit) rig.Game.ReturnToSongSelect();
            else rig.Set("currentScreen", ScreenState.Results);

            WaitUntilRead();
        }

        [Test]
        public void ReadingGoesOnWhenAChartCannotBePlayed()
        {
            StartAPlayWhileTheLibraryIsRead(playable: false);

            Assert.That(rig.Get<ScreenState>("currentScreen"), Is.EqualTo(ScreenState.SongSelect), "no play began");
            WaitUntilRead();
        }

        [Test]
        public void ClosingTheGameDuringAPlayEndsTheReading()
        {
            StartAPlayWhileTheLibraryIsRead(playable: true);
            AssertReadingWaits();

            disposed = true;
            var closing = System.Threading.Tasks.Task.Run(rig.Dispose);
            HangGuard.Wait("the game to close", closing);
            int closedAt = Volatile.Read(ref read);
            Thread.Sleep(200);

            Assert.That(Volatile.Read(ref read), Is.EqualTo(closedAt));
            Assert.That(closedAt, Is.LessThan(Songs));
        }

        // Each song takes a while, so that reading that goes on shows.
        private void StartAPlayWhileTheLibraryIsRead(bool playable)
        {
            var source = new InventedSource(Songs, charts: 1)
            {
                Reading = number =>
                {
                    if (number >= ReadBeforeThePlay) HangGuard.Wait(started, "the play to start");
                    Interlocked.Increment(ref read);
                    Thread.Sleep(2);
                }
            };
            rig.Set("songLibrary", new SongLibrary(root, rig.Store) { Sources = () => new SongSource[] { source }, Readers = Readers });
            rig.Call("DiscoverBeatmaps");
            HangGuard.Until(() =>
            {
                rig.Tick();
                return rig.Get<List<BeatmapSet>>("loadedBeatmaps").Count > 0;
            }, "the first songs");

            var set = rig.Get<List<BeatmapSet>>("loadedBeatmaps")[0];
            var chart = set.Difficulties[0];
            // A chart whose notes are not there and whose files are gone cannot be read for a play.
            if (!playable) chart.IsLoaded = false;
            rig.Game.StartGameplay(set, chart);
            readAtTheStart = Volatile.Read(ref read);
            started.Set();
        }

        private void AssertReadingWaits()
        {
            Tick(TimeSpan.FromMilliseconds(300));
            int held = Volatile.Read(ref read);

            // Each reader still finishes the song it is in.
            Assert.That(held, Is.LessThanOrEqualTo(readAtTheStart + Readers), "nothing more is read while the chart is played");
            Assert.That(held, Is.LessThan(Songs), "the play started before the library was read");
            Assert.That(rig.Get<ScreenState>("currentScreen"), Is.EqualTo(ScreenState.Gameplay));
        }

        private void Tick(TimeSpan time)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (watch.Elapsed < time)
            {
                rig.Tick();
                Thread.Sleep(1);
            }
        }

        private void WaitUntilRead() => HangGuard.Until(() =>
        {
            rig.Tick();
            return Volatile.Read(ref read) == Songs;
        }, "the rest of the library to be read");
    }
}
