using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Formats;
using OpenRT.Gameplay.Recording;
using OpenRT.Storage;

namespace OpenRT.Tests.Storage
{
    /// <summary>
    /// What the game does around the judging of old plays: which chart it hands out, when it opens one, and that it closes
    /// the database only after its reads of it.
    /// </summary>
    [TestFixture]
    public class R7GameTests
    {
        private string root = "";
        private Game game = null!;
        private OpenRtDatabase? database;

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-r7-game-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            game = new Game(new StorageLocation(root, StorageKind.Temporary));
        }

        [TearDown]
        public void TearDown()
        {
            game.Dispose();
            database?.Dispose();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        private void Set(string name, object? value) =>
            typeof(Game).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(game, value);

        private object? Call(string method, params object?[] arguments) =>
            typeof(Game).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(game, arguments);

        private ResolvedReplayChart Resolve(string chartHash, string? chartName = null) =>
            (ResolvedReplayChart)Call("ResolveReplayChart", chartHash, chartName)!;

        private static void WriteOsu(string folder, int secondColumnX) => File.WriteAllText(Path.Combine(folder, "chart.osu"), $"""
            osu file format v14

            [General]
            AudioFilename: audio.ogg
            Mode: 3

            [Metadata]
            Title:Made Up
            Artist:OpenRT
            Version:Hard

            [Difficulty]
            CircleSize:4
            OverallDifficulty:7

            [TimingPoints]
            0,500,4,1,0,100,1,0

            [HitObjects]
            64,192,1000,1,0,0:0:0:0:
            {secondColumnX},192,1500,1,0,0:0:0:0:
            """);

        [Test]
        public void AChartEditedWhileTheGameRunsIsNotTakenForTheOneAPlayWasMadeOn()
        {
            string folder = Path.Combine(root, "song");
            Directory.CreateDirectory(folder);
            WriteOsu(folder, secondColumnX: 192);
            File.WriteAllText(Path.Combine(folder, "audio.ogg"), "audio");
            BeatmapSet set = ExternalFolderChartSource.LoadFolder(folder)!;
            string hash = set.Difficulties.Single().ChartHash;
            Set("loadedBeatmaps", new List<BeatmapSet> { set });
            Assert.That(Resolve(hash).Difficulty?.Notes, Has.Count.EqualTo(2));

            WriteOsu(folder, secondColumnX: 448);

            Assert.That(Resolve(hash).Difficulty, Is.Null, "the chart in that place has other notes now");
        }

        [Test]
        public void APlayIsRatedOnTheChartItNamesWhenTwoHaveTheSameNotes()
        {
            string folder = Path.Combine(root, "song");
            Directory.CreateDirectory(folder);
            WriteOsu(folder, secondColumnX: 192);
            string text = File.ReadAllText(Path.Combine(folder, "chart.osu"));
            File.WriteAllText(Path.Combine(folder, "harder.osu"), text.Replace("Version:Hard", "Version:Harder").Replace("OverallDifficulty:7", "OverallDifficulty:9"));
            BeatmapSet set = ExternalFolderChartSource.LoadFolder(folder)!;
            string hash = set.Difficulties[0].ChartHash;
            Assert.That(set.Difficulties.Select(d => (d.Name, d.ChartHash)), Is.EquivalentTo(new[] { ("Hard", hash), ("Harder", hash) }));
            Set("loadedBeatmaps", new List<BeatmapSet> { set });

            foreach (var chart in set.Difficulties)
                Assert.That(Resolve(hash, chart.Name).Difficulty?.OverallDifficulty, Is.EqualTo(chart.OverallDifficulty), chart.Name);
            Assert.That(Resolve(hash, "Renamed").Difficulty?.Notes, Has.Count.EqualTo(2), "a name that is gone leaves the notes");

            // A pass over the replays asks with the name each replay holds.
            database = OpenRtDatabase.Open(root);
            var asked = new List<string?>();
            foreach (var chart in set.Difficulties)
            {
                RtmParser.LoadDifficulty(chart);
                OrtrReplay replay = LaneReplays.Late(new BeatmapSet { Meta = set.Meta, Difficulties = { chart } }, root, lateMs: chart.OverallDifficulty);
                replay.ChartName = chart.Name;
                ReplayPath.WriteAtomic(root, replay, "Play");
            }
            var plays = new PlayStore(database);
            using var scanner = new ReplayRepairScanner(root, plays, (chart, name) =>
            {
                asked.Add(name);
                return Resolve(chart, name);
            }, report: _ => { });
            scanner.ScanOnce();

            Assert.That(asked, Is.EquivalentTo(new[] { "Hard", "Harder" }));
            Assert.That(plays.GetTopPlaysForChart(hash).Select(p => (p.ChartName, p.RatingHash)),
                Is.EquivalentTo(set.Difficulties.Select(d => (d.Name, d.RatingHash))), "they share a score list");
        }

        private static void WriteRtm(string path)
        {
            using ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create);
            using var writer = new StreamWriter(zip.CreateEntry("hard.rtm.json").Open());
            writer.Write("""{"name":"Hard","notes":[{"key":"a","time":1000,"type":"tap"}]}""");
        }

        [Test]
        public void NoArchiveIsOpenedForAnOldPlayWhileAChartIsPlayed()
        {
            string archive = Path.Combine(root, "wanted.rtm");
            WriteRtm(archive);
            BeatmapSet set = RtmParser.ReadArchive(archive)!;
            string hash = set.Difficulties[0].ChartHash;
            Set("loadedBeatmaps", new List<BeatmapSet> { set });
            database = OpenRtDatabase.Open(root);
            var scanner = new ReplayRepairScanner(root, new PlayStore(database), report: _ => { });
            Set("replayRepairScanner", scanner);
            scanner.PauseForPlay();

            Task<ResolvedReplayChart> search = Task.Run(() => Resolve(hash));
            Assert.That(search.Wait(TimeSpan.FromMilliseconds(300)), Is.False, "the search waits for the play to end");

            scanner.ResumeAfterPlay();
            HangGuard.Wait("the search to go on", search);
            Assert.That(search.Result.Difficulty, Is.Not.Null);
        }

        [Test]
        public void TheGameClosesTheDatabaseAfterARatingReadEnds()
        {
            database = OpenRtDatabase.Open(root);
            Set("database", database);
            Set("playStore", new PlayStore(database));
            using var reading = new ManualResetEventSlim();
            using var finish = new ManualResetEventSlim();
            Set("ratingReader", (Func<PlayStore, KeymodeKey, double?>)((_, _) =>
            {
                reading.Set();
                HangGuard.Wait(finish, "the test to let the read end");
                return 12.5;
            }));
            Call("ShowScannedPlays", new ReplayRepairReport(0, 0, 1, 0, 0));
            HangGuard.Wait(reading, "the rating read to start");

            Task closing = Task.Run(game.Dispose);
            bool closedEarly = closing.Wait(TimeSpan.FromMilliseconds(500));
            finish.Set();
            HangGuard.Wait("the game to close", closing);

            Assert.That(closedEarly, Is.False, "the game closed the database under a read");
        }
    }
}
