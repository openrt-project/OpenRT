using System.Diagnostics;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Library.OsuLazer;

namespace OpenRT.Tests.OsuLazer
{
    /// <summary>What the songs of a large osu!lazer library cost once they are known, as numbers on the machine that runs this.</summary>
    [TestFixture, NonParallelizable]
    public class LazerSpeedTests
    {
        private const int Sets = 30_000;

        [Test]
        [Category(SpeedClaims.Category), Explicit(SpeedClaims.Reason)]
        public void TimeAScanOfThirtyThousandSetsWithNothingChanged()
        {
            using var game = new LazerGameFolder();
            foreach (var part in Enumerable.Range(1, Sets).Chunk(5_000))
                game.Osu.Save(part.Select(number => game.Set(number, $"Song {number:D5}")).ToArray());
            var clock = Stopwatch.StartNew();

            double Took(Action what)
            {
                clock.Restart();
                what();
                return clock.Elapsed.TotalMilliseconds;
            }

            game.Start();
            game.SwitchOn();
            double first = Took(() => Assert.That(game.Songs.Load(), Has.Count.EqualTo(Sets)));

            List<BeatmapSet> sets = [];
            for (int run = 1; run <= 3; run++)
            {
                sets = [];
                game.Start();
                long before = GC.GetTotalMemory(forceFullCollection: true);
                double start = Took(() => sets = game.Songs.Load());
                long kept = GC.GetTotalMemory(forceFullCollection: true) - before;
                Assert.That(sets, Has.Count.EqualTo(Sets));
                Assert.That(game.Read, Is.Empty);

                long allocated = GC.GetTotalAllocatedBytes(precise: true);
                double again = Took(() => sets = game.Songs.Load(onlyOsuLazer: true));
                allocated = GC.GetTotalAllocatedBytes(precise: true) - allocated;

                TestContext.Out.WriteLine($"start {run}: first scan of the run {start:F0} ms and {kept / 1048576.0:F0} MiB kept, "
                    + $"a scan of osu!lazer alone {again:F0} ms and {allocated / 1048576.0:F0} MiB allocated");
            }

            var now = TimeSpan.FromHours(1);
            using var watch = new LazerWatch(game.Songs, game.Lazer, () => false, () => now);
            for (int look = 0; look < 5; look++) watch.Step();
            double looks = Took(() =>
            {
                for (int look = 0; look < 1_000; look++) watch.Step();
            }) / 1_000;
            game.Osu.Save(game.Set(Sets + 1, "New"));
            double noticed = Took(() =>
            {
                do
                {
                    now += LazerWatch.Every;
                    watch.Step();
                }
                while (!watch.TakeScanDue());
            });
            double shown = Took(() => Assert.That(game.Songs.Load(onlyOsuLazer: true), Has.Count.EqualTo(Sets + 1)));

            TestContext.Out.WriteLine($"reading every chart once: {first:F0} ms; one look of the watch: {looks:F3} ms; "
                + $"one new set: {noticed:F0} ms to read the change, {shown:F0} ms for the scan; "
                + $"most memory of the process: {Process.GetCurrentProcess().PeakWorkingSet64 / 1048576.0:F0} MiB");
        }
    }
}
