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

        // Two charts of a folder that earlier builds read as one and the same, and so gave one identity.
        private const string ReadApart =
            "#TITLE Two\n#BPM 150\n#BPMaa 100\n#BPMAA 200\n#00008:aa\n#00011:0101\n";

        [TestCase(ReadApart + "#BASE 62\n", ReadApart, TestName = "a base 62 chart and one without the line")]
        [TestCase("#BPM 120\n#RANK 4\n#00011:01\n", "#BPM 120\n#RANK 2\n#00011:01\n", TestName = "a very easy chart and a normal one")]
        public void PlaysUnderAnIdentityTwoChartsSharedStayWithTheOneThatStillHasIt(string changed, string unchanged)
        {
            string folder = Path.Combine(root, "two");
            Directory.CreateDirectory(folder);
            // The chart that is read another way comes first, so that nothing is right by its place.
            File.WriteAllText(Path.Combine(folder, "a-changed.bms"), changed);
            BeatmapSet alone = ExternalFolderChartSource.LoadFolder(folder)!;
            string shared = alone.Difficulties.Single().EarlierChartHash;
            Set("loadedBeatmaps", new List<BeatmapSet> { alone });
            Assert.That(Resolve(shared).Difficulty?.Name, Is.EqualTo("a-changed"));
            Assert.That(Renamed()[shared], Is.EqualTo(alone.Difficulties[0].ChartHash));

            File.WriteAllText(Path.Combine(folder, "b-unchanged.bms"), unchanged);
            BeatmapSet set = ExternalFolderChartSource.LoadFolder(folder)!;
            Set("loadedBeatmaps", new List<BeatmapSet> { set });

            Assert.That(set.Difficulties[1].ChartHash, Is.EqualTo(shared));
            Assert.That(set.Difficulties[0].EarlierChartHash, Is.EqualTo(shared), "its own list still shows the plays");
            Assert.That(Resolve(shared).Difficulty?.Name, Is.EqualTo("b-unchanged"));
            Assert.That(Resolve(set.Difficulties[0].ChartHash).Difficulty?.Name, Is.EqualTo("a-changed"));
            Assert.That(Renamed(), Does.Not.ContainKey(shared));
        }

        private IReadOnlyDictionary<string, string> Renamed() => (IReadOnlyDictionary<string, string>)Call("EarlierChartHashes")!;

        // A tempo in two cases, which 0.1.0-alpha.1 read as one: it read this file without its last line.
        private const string TwoTempos =
            "#BPM 120\n#BPMaa 100\n#BPMAA 200\n#00008:aa\n#00011:01010101\n#00111:01010101\n";

        // A file of format version 4 is played 24 ms later than 0.1.0-alpha.1 played it, which read it as one of version 14.
        private static string OldOsu(int version) =>
            $"osu file format v{version}\n\n[General]\nAudioFilename: virtual\nMode: 3\n\n[Metadata]\nTitle:Made Up\nVersion:Hard\n\n"
            + "[Difficulty]\nCircleSize:4\nOverallDifficulty:8\n\n[TimingPoints]\n0,500,4,1,0,100,1,0\n\n[HitObjects]\n"
            + "64,192,1000,1,0\n192,192,1500,1,0\n320,192,2000,1,0\n448,192,2500,1,0\n";

        private static void WriteChart(string folder, string chart) =>
            File.WriteAllText(Path.Combine(folder, chart.StartsWith("osu file", StringComparison.Ordinal) ? "chart.osu" : "chart.bms"), chart);

        private static BeatmapSet Archive(string folder, string chart)
        {
            string path = Path.Combine(folder, "set.osz");
            using (ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using var writer = new StreamWriter(zip.CreateEntry("chart.osu").Open());
                writer.Write(chart);
            }
            return RtmParser.ReadArchive(path)!;
        }

        [TestCase(TwoTempos, TwoTempos + "#BASE 62\n", TestName = "a replay on a base 62 chart keeps its numbers")]
        [TestCase("#BPM 120\n#RANK 2\n#00011:01010101\n", "#BPM 120\n#RANK 4\n#00011:01010101\n", TestName = "a replay on a very easy chart keeps its numbers")]
        public void AnOldReplayIsJudgedOnTheChartItWasPlayedOn(string asReadThen, string file) =>
            KeepsItsNumbers(asReadThen, file, packed: false);

        [TestCase(false, TestName = "a replay on moved osu notes keeps its numbers")]
        [TestCase(true, TestName = "a replay on moved notes of an osz archive keeps its numbers")]
        public void AnOldReplayOfAnOsuMapIsJudgedOnItsOwnNotes(bool packed) =>
            KeepsItsNumbers(OldOsu(version: 14), OldOsu(version: 4), packed);

        private void KeepsItsNumbers(string asReadThen, string file, bool packed)
        {
            string folder = Path.Combine(root, "song");
            Directory.CreateDirectory(folder);
            WriteChart(folder, asReadThen);
            BeatmapSet then = ExternalFolderChartSource.LoadFolder(folder, loadNotes: true)!;
            var written = ReplayPath.WriteAtomic(root, LaneReplays.Late(then, root, lateMs: 55), "Play");
            string path = ReplayPath.ResolveFullPath(root, written.RelativePath);
            var read = OrtrPackage.Read(path);
            PlayRecord Judged(BeatmapSet set, BeatmapDifficulty chart) => PlayEvaluator.Evaluate(read.Replay, written.RelativePath,
                read.ReplaySha256, new FileInfo(path).Length, File.GetLastWriteTimeUtc(path).Ticks, set, chart);
            PlayRecord made = Judged(then, then.Difficulties[0]);

            // The row as it comes out of an update: its numbers are there, its result at R7 is still to be worked out.
            database = OpenRtDatabase.Open(root, writable: true);
            var store = new PlayStore(database);
            store.UpsertBatchAsync(new[] { made with { R7Version = 0, R7Grade = "", R7Score = 0 } }).GetAwaiter().GetResult();

            WriteChart(folder, file);
            BeatmapSet now = packed ? Archive(folder, file) : ExternalFolderChartSource.LoadFolder(folder)!;
            Set("loadedBeatmaps", new List<BeatmapSet> { now });
            PlayRecord onTheCorrectedChart = Judged(now, RtmParser.ReadDetached(now.Difficulties[0])!);
            Assert.That((onTheCorrectedChart.Score, onTheCorrectedChart.OverallDifficulty),
                Is.Not.EqualTo((made.Score, made.OverallDifficulty)), "the two readings tell this play apart");

            using var scanner = new ReplayRepairScanner(root, store, Resolve);
            scanner.ScanOnce();

            PlayRecord kept = store.GetByReplayPath(written.RelativePath)!;
            Assert.That((kept.Score, kept.Grade, kept.Accuracy, kept.Miss, kept.OverallDifficulty, kept.ChartHash),
                Is.EqualTo((made.Score, made.Grade, made.Accuracy, made.Miss, made.OverallDifficulty, made.ChartHash)));
            Assert.That((kept.R7Version, kept.R7Score, kept.R7Grade), Is.EqualTo((R7Evaluator.Version, made.R7Score, made.R7Grade)));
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
