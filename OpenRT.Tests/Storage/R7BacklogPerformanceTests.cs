using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Storage;

namespace OpenRT.Tests.Storage
{
    /// <summary>
    /// The work the upgrade to R7 ratings leaves: 3,000 saved plays, half RhythmTyper and half 4K, over 200 charts.
    /// </summary>
    [TestFixture, Explicit("A measurement"), Category("Performance")]
    public class R7BacklogPerformanceTests
    {
        private const int PlayCount = 3000;
        private const int ChartCount = 200;
        private const int NotesPerChart = 800;

        [Test]
        public void ThreeThousandWaitingPlaysAreJudgedInTheBackground()
        {
            string root = Path.Combine(Path.GetTempPath(), "openrt-r7-scale-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                (BeatmapSet Set, BeatmapDifficulty Chart) Made(int seed) => seed % 2 == 0
                    ? R7RatingFixtures.TypingChart(seed, NotesPerChart)
                    : R7RatingFixtures.LaneChart(seed, NotesPerChart);

                var seedByHash = new Dictionary<string, int>();
                for (int c = 0; c < ChartCount; c++)
                {
                    var (set, chart) = Made(c + 1);
                    seedByHash[chart.ChartHash!] = c + 1;
                    for (int i = 0; i < PlayCount / ChartCount; i++)
                        ReplayPath.WriteAtomic(root, R7RatingFixtures.Play(chart, c * 100 + i), set.Meta.SongName + " " + i);
                }

                using (var seeded = OpenRtDatabase.Open(root))
                {
                    using var index = new ReplayRepairScanner(root, new PlayStore(seeded), _ => default, report: _ => { });
                    index.ScanOnce();
                    seeded.ExecuteWriteTransaction((connection, transaction) =>
                    {
                        using var command = connection.CreateCommand();
                        command.Transaction = transaction;
                        command.CommandText = "UPDATE plays SET r7_grade = '', r7_version = 0;";
                        command.ExecuteNonQuery();
                    });
                }

                var opening = Stopwatch.StartNew();
                using var database = OpenRtDatabase.Open(root);
                opening.Stop();
                var store = new PlayStore(database);
                Assert.That(store.LoadPlaysWithoutR7(), Has.Count.EqualTo(PlayCount));

                // As the game loads a chart for the scanner: a fresh object each time, which the scanner then holds or drops.
                using var scanner = new ReplayRepairScanner(root, store, hash =>
                {
                    var (set, chart) = Made(seedByHash[hash]);
                    return new ResolvedReplayChart(set, chart);
                }, report: _ => { });

                GC.Collect();
                long heapBefore = GC.GetTotalMemory(forceFullCollection: true);
                long heapPeak = heapBefore;
                using var process = Process.GetCurrentProcess();
                process.Refresh();
                long setBefore = process.WorkingSet64;
                long setPeak = setBefore;

                var starting = Stopwatch.StartNew();
                scanner.Start();
                starting.Stop();
                var working = Stopwatch.StartNew();
                while (!scanner.WaitForIdle(TimeSpan.FromMilliseconds(100)))
                {
                    heapPeak = Math.Max(heapPeak, GC.GetTotalMemory(forceFullCollection: false));
                    process.Refresh();
                    setPeak = Math.Max(setPeak, process.WorkingSet64);
                }
                working.Stop();

                long live = GC.GetTotalMemory(forceFullCollection: true);
                TestContext.Progress.WriteLine(
                    $"[R7-BACKLOG] plays {PlayCount}, charts {ChartCount}, {NotesPerChart} notes; open with upgrade {opening.ElapsedMilliseconds} ms; " +
                    $"Start() {starting.Elapsed.TotalMilliseconds:F2} ms; pass {working.Elapsed.TotalSeconds:F1} s; " +
                    $"heap before {heapBefore / 1048576} MB, peak {heapPeak / 1048576} MB, after {live / 1048576} MB; " +
                    $"working set before {setBefore / 1048576} MB, peak {setPeak / 1048576} MB");
                Assert.That(scanner.LastReport!.ScoredAtR7, Is.EqualTo(PlayCount));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
