using System.Reflection;
using System.Text;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;
using OpenRT.Storage;
using OpenRT.UI.Preview;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// A play belongs to the notes it was made on: before and after the map is converted, and when its file is replaced while
    /// the game runs.
    /// </summary>
    [TestFixture, NonParallelizable]
    public class PlaysFollowTheNotesTests
    {
        private static Stage3UiAuditTests.HeadlessCanvas? canvas;

        private string root = "";
        private AudioManager audio = null!;
        private PlayToTheEnd? open;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            UiCapture.EnsureVulkanLoader();
            canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            canvas?.Dispose();
            canvas = null;
        }

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-follow-notes-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            audio = new AudioManager(AudioManager.NoSoundDevice);
        }

        [TearDown]
        public void TearDown()
        {
            open?.Dispose();
            open = null;
            audio?.Dispose();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        private const string LateTap = """{"key":"a","time":3500,"type":"tap"}""";

        private PlayToTheEnd Open()
        {
            if (canvas == null) Assert.Ignore("no Vulkan device to draw with");
            return open = new PlayToTheEnd(root, audio, canvas!);
        }

        private static void Finish(PlayToTheEnd game, BeatmapSet set)
        {
            game.Rig.Call("LoadChartData", set, set.Difficulties[0]);
            game.Play(set);
            game.ShowResults();
            game.Saved();
        }

        private static void ConvertMaps(string dataRoot, LibraryStore store, List<BeatmapSet> sets)
        {
            using var worker = new OrtmConversionWorker(dataRoot, store);
            worker.Start(sets);
            HangGuard.Until(() => !worker.Busy, "the conversion");
            Assert.That(worker.Converted, Is.EqualTo(1));
        }

        [Test]
        public void APlayMadeBeforeTheConversionIsFoundAndJudgedAgainAfterARestart()
        {
            var game = Open();
            string archive = Path.Combine(ChartLibrary.ImportDirectory(game.Data), "song.rtm");
            Directory.CreateDirectory(Path.GetDirectoryName(archive)!);
            File.Move(game.Archive(LateTap).ArchivePath!, archive);
            Finish(game, ChartLibrary.LoadAll(game.Data, new LibraryStore(game.Rig.Get<OpenRtDatabase>("database"))).Single());
            Assert.That(game.ReplayFiles, Has.Count.EqualTo(1));
            game.Close();
            using (var first = OpenRtDatabase.Open(game.Data))
            {
                var library = new LibraryStore(first);
                ConvertMaps(game.Data, library, ChartLibrary.LoadAll(game.Data, library));
            }

            using var database = OpenRtDatabase.Open(game.Data);
            var sets = ChartLibrary.LoadAll(game.Data, new LibraryStore(database));
            var plays = new PlayStore(database);
            PlayRecord made = plays.GetTopPlaysForChart(sets.Single().Difficulties[0].ChartHash).Single();
            Assert.That(made.R7Grade, Is.Not.Empty);

            plays.UpsertBatchAsync(new[] { made with { R7Version = "", R7Grade = "", R7Score = 0 } }).GetAwaiter().GetResult();
            using var next = new Game(new StorageLocation(game.Data, StorageKind.Temporary));
            const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
            typeof(Game).GetField("loadedBeatmaps", Hidden)!.SetValue(next, sets);
            var resolve = typeof(Game).GetMethod("ResolveReplayChart", Hidden)!;
            using var scanner = new ReplayRepairScanner(game.Data, plays, (hash, name) => (ResolvedReplayChart)resolve.Invoke(next, new object?[] { hash, name })!);
            scanner.ScanOnce();

            PlayRecord again = plays.GetByReplayPath(made.ReplayPath)!;
            Assert.That((again.R7Grade, again.R7Score, again.Score), Is.EqualTo((made.R7Grade, made.R7Score, made.Score)));
        }

        [Test]
        public void APlayOnAReplacedFileIsSavedForTheNotesThatWerePlayed()
        {
            var game = Open();
            BeatmapSet set = game.Archive(LateTap), other = game.Archive("""{"key":"s","time":3750,"type":"tap"}""");
            string listed = Listed(set), replaced = Listed(other);
            Assert.That(replaced, Is.Not.EqualTo(listed));
            File.Copy(other.ArchivePath!, set.ArchivePath!, overwrite: true);

            Finish(game, set);

            var plays = game.Rig.Get<PlayStore>("playStore");
            Assert.That(plays.GetTopPlaysForChart(replaced), Has.Count.EqualTo(1));
            Assert.That(plays.GetTopPlaysForChart(listed), Is.Empty, "the play is not one of the old notes");
            Assert.That(OrtrPackage.Read(game.ReplayFiles.Single()).Replay.ChartHashHex, Is.EqualTo(replaced));
        }

        [TestCase(false, true)]
        [TestCase(true, true)]
        [TestCase(true, false)]
        public void TheResultsOfAnOldPlayAreNotJudgedOnTheNotesOfAReplacedFile(bool replaced, bool hasKeptNotes)
        {
            var game = Open();
            BeatmapSet set = game.Archive(LateTap);
            Finish(game, set);
            PlayRecord record = game.Plays(set).Single();
            // Listed as after a restart, with the notes that were played.
            BeatmapSet listed = RtmParser.ReadArchive(set.ArchivePath!)!;
            if (replaced) File.Copy(game.Archive("""{"key":"s","time":3750,"type":"tap"}""").ArchivePath!, set.ArchivePath!, overwrite: true);
            if (!hasKeptNotes)
            {
                game.Rig.Get<OpenRtDatabase>("database").ExecuteWriteTransaction((conn, tx) =>
                {
                    using var cmd = conn.CreateCommand();
                    cmd.Transaction = tx;
                    cmd.CommandText = "DELETE FROM chart_notes;";
                    cmd.ExecuteNonQuery();
                });
            }

            game.Rig.Set("playResult", Game.BuildPastPlayResult(record, preferR7: false, canExport: true, DateTimeOffset.UtcNow));
            game.Rig.Call("HydratePastPlayTiming", game.Rig.Get<int>("resultsGeneration"), record, listed, listed.Difficulties[0]);

            PlayResult shown = game.Result!;
            bool expectHydrated = !replaced || hasKeptNotes;
            Assert.That((shown.HitErrors.Count > 0, shown.TimingStatusText, shown.Score),
                Is.EqualTo((expectHydrated, expectHydrated ? null : Texts.Results.ErrorGraphMissing(), record.Score)));
        }

        [TestCase(null, 9.0)]
        [TestCase(3.0, 3.0)]
        public void APlayOnAReplacedFileIsJudgedByTheOverallDifficultyItHasNow(double? chosen, double judged)
        {
            var game = Open();
            game.Rig.Skins.ShowOfficialRatings.Value = true;
            game.Rig.Mods.OfficialMode = true;
            if (chosen is double own)
            {
                game.Rig.Mods.SetOd(own);
                game.Rig.Mods.SetOdEnabled(true);
            }
            BeatmapSet set = game.Archive("", od: 5);
            File.Copy(game.Archive("", od: 9).ArchivePath!, set.ArchivePath!, overwrite: true);

            game.Play(set);
            game.ShowResults();
            game.Saved();

            TickJudgeWindows windows = TickJudgeWindows.FromScoreProcessor(new ScoreProcessor { OfficialRtMode = true, OverallDifficulty = judged });
            Assert.That(OrtrPackage.Read(game.ReplayFiles.Single()).Replay.WindowsTicks,
                Is.EqualTo(new[] { windows.Marvelous, windows.Perfect, windows.Great, windows.Good, windows.Bad, windows.Miss }));
        }

        // The identity the chart has once its map is converted, which every build gives.
        private string Listed(BeatmapSet set)
        {
            string package = Path.Combine(root, Guid.NewGuid().ToString("N") + ".ortm");
            Assert.That(OrtmConverter.ConvertRtmToOrtm(set.ArchivePath!, package).Succeeded, Is.True);
            string identity = OrtmPackage.Read(package).Map.Charts[0].ChartHash!;
            Assert.That(set.Difficulties[0].ChartHash, Is.EqualTo(identity), "the listed chart has it already");
            return identity;
        }

        [Test]
        public void TheConversionOfAReplacedFileLeavesALoadedChartAlone()
        {
            var game = Open();
            string dataRoot = Path.Combine(root, "converted");
            using var database = OpenRtDatabase.Open(dataRoot);
            string archive = Path.Combine(ChartLibrary.ImportDirectory(dataRoot), "song.rtm");
            Directory.CreateDirectory(Path.GetDirectoryName(archive)!);
            File.Copy(game.Archive(LateTap).ArchivePath!, archive);
            var library = new LibraryStore(database);
            var sets = ChartLibrary.LoadAll(dataRoot, library);
            BeatmapDifficulty chart = sets.Single().Difficulties[0];
            string played = Listed(sets.Single());
            Assert.That(RtmParser.LoadDifficulty(chart), Is.True);

            File.Copy(game.Archive("""{"key":"s","time":3750,"type":"tap"}""").ArchivePath!, archive, overwrite: true);
            ConvertMaps(dataRoot, library, sets);

            Assert.That(chart.ChartHash, Is.EqualTo(played), "the chart still holds the notes it was loaded with");
        }

        // Everything the identity is made of, and times and texts that have to be worked out.
        private const string OddChart = """
            {"name":"Hard","overallDifficulty":6.5,"notes":[
              {"key":"j","time":2000.45678,"type":"tap"},
              {"key":"a","time":-250,"type":"tap"},
              {"key":"s","startTime":1500,"endTime":2000.00004,"type":"hold"},
              {"key":"d","startTime":1500,"duration":333.33333,"type":"hold","catchStart":true},
              {"key":"f","startTime":1500,"endTime":1750,"type":"hold","catchEnd":true},
              {"key":"g","startTime":1600,"endTime":1750,"type":"hold","catchStart":true,"catchEnd":true},
              {"key":"k","time":2500,"type":"catch"},
              {"key":"l","time":2500,"type":"typing"},
              {"key":"l","time":2500,"type":"tap"},
              {"key":"l","time":2500,"type":"tap"}],
             "typingSections":[
              {"text":"later","startTime":6000,"endTime":7000},
              {"text":"m\u00e4de up","startTime":3000,"endTime":6500},
              {"text":"one start","startTime":6000,"endTime":8000},
              {"text":"\u00e9","startTime":4000,"endTime":4500}]}
            """;

        private const string Tempos = """[{"time":0.1,"bpm":120.5},{"time":1.23456789,"bpm":90,"timeSignature":[3,4]}]""";

        [TestCase(Tempos)]
        [TestCase("[]")]
        public void AChartHasOneIdentityInItsMapAndInTheConvertedOne(string tempos)
        {
            string folder = Path.Combine(root, "map"), archive = Path.Combine(root, "map.rtm"), package = Path.Combine(root, "map.ortm");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "meta.json"),
                """{"songName":"Made Up","bpm":133.7,"offset":12.5,"audioFile":"song.ogg","timingPoints":"""
                + tempos + ""","difficulties":[{"name":"Hard","filename":"hard.rtm.json"}]}""");
            File.WriteAllText(Path.Combine(folder, "hard.rtm.json"), OddChart, new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(folder, "song.ogg"), "song");
            System.IO.Compression.ZipFile.CreateFromDirectory(folder, archive);
            Assert.That(OrtmConverter.ConvertRtmToOrtm(archive, package).Succeeded, Is.True);
            BeatmapDifficulty inPlace = RtmParser.ReadArchive(archive)!.Difficulties[0], converted = RtmParser.ReadArchive(package)!.Difficulties[0];
            string[] identities =
            {
                inPlace.ChartHash,
                RtmParser.ReadDetached(inPlace)!.ChartHash,
                RtmParser.LoadFromDirectory(folder)!.Difficulties[0].ChartHash,
                RtmParser.ReadDetached(converted)!.ChartHash,
                OrtmPackage.Read(package).Map.Charts[0].ChartHash
            };

            Assert.That(converted.ChartHash, Has.Length.EqualTo(64));
            Assert.That(identities, Is.All.EqualTo(converted.ChartHash));
        }
    }
}
