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
    public class P7GameTests
    {
        private string root = "";
        private Game game = null!;
        private OpenRtDatabase? database;

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-p7-game-" + Guid.NewGuid().ToString("N"));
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

        private ResolvedReplayChart Resolve(string chartHash) => (ResolvedReplayChart)Call("ResolveReplayChart", chartHash)!;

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

        private static void WriteRtm(string path)
        {
            using ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create);
            using var writer = new StreamWriter(zip.CreateEntry("hard.rtm.json").Open());
            writer.Write("""{"name":"Hard","notes":[{"key":"a","time":1000,"type":"tap"}]}""");
        }

        // A set as the library lists an archive it has not opened yet: its chart has no identity.
        private static BeatmapSet Unopened(string archive)
        {
            var set = new BeatmapSet
            {
                ArchivePath = archive,
                SetKey = "made-up",
                Meta = new BeatmapMeta { SongName = "Made Up", Bpm = 120.0 },
                TimingPoints = new List<TimingPoint> { new() { Time = TimeSpan.Zero, TimeSeconds = 0.0, Bpm = 120.0 } }
            };
            var chart = new BeatmapDifficulty { Name = "Hard", EntryName = "hard.rtm.json", ParentSet = set, IsLoaded = false };
            set.Difficulties.Add(chart);
            return set;
        }

        [Test]
        public void AnArchiveWithoutAnIdentityIsOpenedOnceAStart()
        {
            string wanted = Path.Combine(root, "wanted.rtm");
            WriteRtm(wanted);
            BeatmapSet other = Unopened(wanted);
            string hash = ChartHashResolver.Resolve(other, RtmParser.ReadDetached(other.Difficulties[0])!)!;

            string archive = Path.Combine(root, "broken.rtm");
            Set("loadedBeatmaps", new List<BeatmapSet> { Unopened(archive) });
            Assert.That(Resolve(hash).Difficulty, Is.Null, "there is no archive to open");

            // The archive would answer now, so a second search that found it would have opened it again.
            WriteRtm(archive);

            Assert.That(Resolve(hash).Difficulty, Is.Null);
            Assert.That(ChartHashResolver.Resolve(Unopened(archive), RtmParser.ReadDetached(Unopened(archive).Difficulties[0])!), Is.EqualTo(hash),
                "the archive does hold the chart");
        }

        [Test]
        public void NoArchiveIsOpenedForAnOldPlayWhileAChartIsPlayed()
        {
            string archive = Path.Combine(root, "wanted.rtm");
            WriteRtm(archive);
            BeatmapSet set = Unopened(archive);
            string hash = ChartHashResolver.Resolve(set, RtmParser.ReadDetached(set.Difficulties[0])!)!;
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
