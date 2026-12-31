using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Library;
using OpenRT.Storage;
using OpenRT.UI.Screens;

namespace OpenRT.Tests.Library
{
    /// <summary>
    /// The game stays usable while a large library is read: the real update loop and the model song select draws run
    /// against 50,000 invented charts behind a slow drive, and no tick may wait for the reading.
    /// </summary>
    [TestFixture]
    [NonParallelizable] // It measures how long one tick takes, which work beside it would lengthen.
    public class LibraryFreezeTests
    {
        private const int Songs = 10_000;
        private const int ChartsPerSong = 5;

        // Several times what applying a portion of this library takes, and less than sorting and searching all of it on
        // the thread that ticks takes. Pauses of the garbage collector are not counted: they stop every thread, whoever
        // allocated.
        private const double TickBudgetMs = 150.0;
        // Wide enough for a shared runner's SQLite batch disk flush while still catching a stalled scan.
        private const double ProgressGapMs = 5000.0;

        private string root = null!;
        private LibraryGameRig rig = null!;

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-freeze-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            rig = new LibraryGameRig(root);
        }

        [TearDown]
        public void TearDown()
        {
            rig.Dispose();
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

        [Test]
        public void AHugeLibraryIsReadWithoutHoldingUpAnyTick()
        {
            // Every tenth song waits, so that the drive is as slow where the shortest wait is some 15 ms, as on Windows.
            var source = new InventedSource(Songs, ChartsPerSong)
            {
                ListDelay = TimeSpan.FromMilliseconds(5),
                Reading = number =>
                {
                    if (number % 10 == 0) Thread.Sleep(10);
                }
            };
            var library = new SongLibrary(root, rig.Store) { Sources = () => new SongSource[] { source } };
            Set("songLibrary", library);

            var clock = Stopwatch.StartNew();
            double longestTick = 0, longestFrame = 0, longestGap = 0, firstSongMs = 0;
            object? reading = null;
            double progressedMs = 0;
            TimeSpan progressedPause = TimeSpan.Zero;
            var startPause = GC.GetTotalPauseDuration();
            (int Found, int Done) seen = default;
            (int Found, int Done) gapFrom = default;
            (int Found, int Done) gapTo = default;
            BeatmapDifficulty? chosen = null;
            int ticks = 0;

            Call("DiscoverBeatmaps");
            HangGuard.Until(() =>
            {
                for (int i = 0; i < 20; i++)
                {
                    longestTick = Math.Max(longestTick, Timed(() => Call("UpdateStep", 1.0)));
                    var now = Reading();
                    if (now != null)
                    {
                        var progress = (LibraryProgress)now.GetType().GetProperty("Progress")!.GetValue(now)!;
                        Assert.That(progress.Found, Is.GreaterThanOrEqualTo(seen.Found), "the count never goes back");
                        Assert.That(progress.Done, Is.GreaterThanOrEqualTo(seen.Done), "the count never goes back");
                        bool running = (bool)now.GetType().GetProperty("Running")!.GetValue(now)!;
                        if (running && ((progress.Found, progress.Done) != seen || reading == null))
                        {
                            double elapsedMs = clock.Elapsed.TotalMilliseconds;
                            var paused = GC.GetTotalPauseDuration();
                            if (reading != null)
                            {
                                double gap = Math.Max(0.0, (elapsedMs - progressedMs) - (paused - progressedPause).TotalMilliseconds);
                                if (gap > longestGap)
                                {
                                    longestGap = gap;
                                    gapFrom = seen;
                                    gapTo = (progress.Found, progress.Done);
                                }
                            }
                            progressedMs = elapsedMs;
                            progressedPause = paused;
                            reading = now;
                            seen = (progress.Found, progress.Done);
                        }
                    }
                    Thread.Sleep(1);
                }
                if (++ticks % 3 == 0) longestFrame = Math.Max(longestFrame, Timed(() => Call("SongSelectInputNow")));
                var shown = Get<List<BeatmapSet>>("loadedBeatmaps");
                if (shown.Count > 0 && firstSongMs == 0)
                {
                    firstSongMs = clock.Elapsed.TotalMilliseconds;
                    // The player picks a song in the middle of what is there, and keeps it from then on.
                    var rows = Get<ChartList>("chartList").Items;
                    var row = rows[rows.Count / 2];
                    Get<ChartList>("chartList").Select(row.Set, row.Difficulty);
                    chosen = row.Difficulty;
                }
                return !Get<bool>("libraryLoading");
            }, "the library to be read");

            double total = clock.Elapsed.TotalMilliseconds;
            double gcMs = (GC.GetTotalPauseDuration() - startPause).TotalMilliseconds;
            var sets = Get<List<BeatmapSet>>("loadedBeatmaps");
            TestContext.Out.WriteLine(
                $"first song {firstSongMs:F0} ms, all {Songs * ChartsPerSong} charts {total:F0} ms (gc {gcMs:F0} ms), longest tick {longestTick:F1} ms, "
                + $"longest frame model {longestFrame:F1} ms, longest progress gap {longestGap:F0} ms ({gapFrom.Done}/{gapFrom.Found} -> {gapTo.Done}/{gapTo.Found})");

            Assert.That(sets, Has.Count.EqualTo(Songs));
            Assert.That(Get<ChartList>("chartList").Items, Has.Count.EqualTo(Songs * ChartsPerSong));
            Assert.That(firstSongMs, Is.LessThan(total / 2), "songs are shown while the rest is read");
            Assert.That(Get<ChartList>("chartList").SelectedDifficulty, Is.SameAs(chosen), "the chosen song stays chosen");
            Assert.That(longestTick, Is.LessThan(TickBudgetMs), "one update tick waited too long");
            Assert.That(longestFrame, Is.LessThan(TickBudgetMs), "the model of one frame took too long");
            Assert.That(longestGap, Is.LessThan(ProgressGapMs), "no progress was reported for too long");
        }

        // How long the call took, without the time the garbage collector stopped the program in it.
        private static double Timed(Action call)
        {
            var paused = GC.GetTotalPauseDuration();
            long start = Stopwatch.GetTimestamp();
            call();
            return Stopwatch.GetElapsedTime(start).TotalMilliseconds - (GC.GetTotalPauseDuration() - paused).TotalMilliseconds;
        }

        private void Set(string name, object value) => rig.Set(name, value);

        private T Get<T>(string name) => rig.Get<T>(name);

        private object? Call(string method, params object?[] arguments) => rig.Call(method, arguments);

        private object? Reading() => rig.Get<object?>("libraryReading");
    }
}
