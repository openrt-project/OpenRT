using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Storage;

namespace OpenRT.Tests.Beatmaps
{
    [TestFixture]
    public class OrtmLibraryAndWorkerTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-ortm-lib-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(ChartLibrary.ImportDirectory(root));
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private static string WriteOrtm(
            string path,
            string title = "Hoshizora",
            string mapsetId = "ms-ortm-1",
            bool includeStoryboard = true,
            long firstNoteTicks = 5_000_000L)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var map = new OrtmMap
            {
                Title = title,
                TitleRomanized = "Starry Sky",
                Artist = "Kaze",
                ArtistRomanized = "Wind Ensemble",
                Mapper = "Mapper Alpha",
                Source = "Synthetic OST",
                Description = "Test ortm map",
                Tags = new List<string> { "synth", "test" },
                Language = "japanese",
                OnlineId = mapsetId,
                Audio = "audio.ogg",
                Backgrounds = new List<string> { "bg.png" },
                Video = "clip.mp4",
                VideoStartTicks = 12_500_000L,
                PreviewTimeTicks = 100_000_000L,
                TimingPoints = new List<OrtmTimingPoint> { new() { TimeTicks = 0L, Bpm = 120.0 } },
                Charts = new List<OrtmChart>
                {
                    new()
                    {
                        Name = "Normal",
                        OnlineId = "ch-1",
                        Background = "chart-bg.png",
                        OverallDifficulty = 6.0,
                        Notes = new List<OrtmNote>
                        {
                            new(firstNoteTicks, FormatKeys.FromRhythmTyper("a"), OrtmNoteKind.Tap),
                            new(firstNoteTicks + 5_000_000L, FormatKeys.FromRhythmTyper("s"), OrtmNoteKind.Hold, 4_000_000L, OrtmHoldFlags.CatchEnd),
                            new(firstNoteTicks + 12_000_000L, FormatKeys.FromRhythmTyper("d"), OrtmNoteKind.Catch)
                        },
                        TypingSections = new List<OrtmTypingSection> { new(25_000_000L, 10_000_000L, "type me") }
                    }
                }
            };
            using var pkg = PackageArchive.Create();
            pkg.SetEntry("audio.ogg", Encoding.UTF8.GetBytes("ortm-audio"), CompressionLevel.NoCompression);
            pkg.SetEntry("bg.png", Encoding.UTF8.GetBytes("ortm-bg"), CompressionLevel.NoCompression);
            pkg.SetEntry("chart-bg.png", Encoding.UTF8.GetBytes("ortm-chart-bg"), CompressionLevel.NoCompression);
            pkg.SetEntry("clip.mp4", Encoding.UTF8.GetBytes("ortm-video"), CompressionLevel.NoCompression);
            if (includeStoryboard)
                pkg.SetEntry(OrtmPackage.StoryboardEntryName, new byte[] { 0xA0 }, CompressionLevel.Optimal);
            OrtmPackage.Write(path, map, pkg);
            return path;
        }

        // The identity of the first chart once the archive is converted.
        private string OrtmHashOf(string rtmPath)
        {
            string package = Path.Combine(root, "compared", Guid.NewGuid().ToString("N") + ".ortm");
            Directory.CreateDirectory(Path.GetDirectoryName(package)!);
            Assert.That(OrtmConverter.ConvertRtmToOrtm(rtmPath, package).Succeeded, Is.True);
            return OrtmPackage.Read(package).Map.Charts[0].ChartHash;
        }

        private static string WriteRtm(
            string path,
            string title = "Legacy Song",
            string mapsetId = "ms-rtm-1",
            int noteTimeMs = 1000,
            double od = 5.0,
            int? secondNoteMs = null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (File.Exists(path)) File.Delete(path);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            void Add(string name, string content)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                w.Write(content);
            }
            Add("meta.json",
                "{\"mapsetId\":\"" + mapsetId + "\",\"songName\":\"" + title + "\",\"artistName\":\"Studio Beta\",\"mapper\":\"Mapper Beta\"," +
                "\"audioFile\":\"audio.ogg\",\"backgroundFiles\":[\"bg.png\"]," +
                "\"timingPoints\":[{\"offset\":0,\"time\":0,\"bpm\":128,\"timeSignature\":[4,4]}]," +
                "\"difficulties\":[{\"diffId\":\"d-rtm\",\"name\":\"Hard\",\"filename\":\"song-Hard.rtm.json\"}]}");
            Add("song-Hard.rtm.json",
                "{\"diffId\":\"d-rtm\",\"name\":\"Hard\",\"overallDifficulty\":" + od.ToString(System.Globalization.CultureInfo.InvariantCulture) + "," +
                "\"notes\":[{\"key\":\"f\",\"time\":" + noteTimeMs + ",\"type\":\"tap\"},{\"key\":\"j\",\"time\":" + (secondNoteMs ?? noteTimeMs + 500) + ",\"type\":\"tap\"}]}");
            Add("audio.ogg", "rtm-audio");
            Add("bg.png", "rtm-bg");
            return path;
        }

        private static void WaitUntil(Func<bool> condition, string description) => HangGuard.Until(condition, description);

        private static string QuerySingleChartHash(OpenRtDatabase db, string sourcePath)
        {
            using var conn = db.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT c.chart_hash FROM charts c
                INNER JOIN map_sets m ON m.id = c.map_set_id
                WHERE m.source_path = $p;
                """;
            cmd.Parameters.AddWithValue("$p", Path.GetFullPath(sourcePath));
            object? value = cmd.ExecuteScalar();
            return value is byte[] bytes ? Convert.ToHexStringLower(bytes) : "";
        }

        [Test]
        public void RtmParserLoadsDetachesAndExtractsOrtmArchives()
        {
            string ortmPath = WriteOrtm(Path.Combine(ChartLibrary.ImportDirectory(root), "hoshizora.ortm"));
            string expectedHash = OrtmPackage.Read(ortmPath).Map.Charts.Single().ChartHash;

            var set = RtmParser.ReadArchive(ortmPath);
            Assert.That(set, Is.Not.Null);
            Assert.That(set!.SourceKind, Is.EqualTo(1));
            Assert.That(set.HasStoryboard, Is.True);
            Assert.That(set.Meta.TitleRomanized, Is.EqualTo("Starry Sky"));
            Assert.That(set.Meta.ArtistRomanized, Is.EqualTo("Wind Ensemble"));
            Assert.That(set.Meta.Source, Is.EqualTo("Synthetic OST"));
            Assert.That(set.Meta.VideoStartTime, Is.EqualTo(TimeSpan.FromTicks(12_500_000L)));

            var diff = set.Difficulties.Single();
            Assert.That(diff.ChartHash, Is.EqualTo(expectedHash));
            Assert.That(diff.IsLoaded, Is.False);
            Assert.That(diff.Notes, Is.Empty);
            Assert.That((diff.NoteCount, diff.TapCount, diff.HoldCount, diff.CatchCount, diff.TypingSectionCount), Is.EqualTo((3, 1, 1, 1, 1)));

            var detached = RtmParser.ReadDetached(diff);
            Assert.That(detached, Is.Not.Null.And.Not.SameAs(diff));
            Assert.That(detached!.IsLoaded, Is.True);
            Assert.That(detached.Notes, Has.Count.EqualTo(3));
            Assert.That(detached.TypingSections.Single().Text, Is.EqualTo("type me"));
            Assert.That(detached.ChartHash, Is.EqualTo(expectedHash));
            Assert.That(diff.IsLoaded, Is.False);
            Assert.That(diff.Notes, Is.Empty);

            Assert.That(RtmParser.LoadDifficulty(diff), Is.True);
            Assert.That(diff.IsLoaded, Is.True);
            Assert.That(diff.Notes, Has.Count.EqualTo(3));

            string mediaDir = ChartLibrary.MediaDirectory(root);
            RtmParser.ExtractBackgrounds(set, mediaDir);
            Assert.That(set.BackgroundFilePath, Is.Not.Null);
            Assert.That(File.ReadAllText(set.BackgroundFilePath!), Is.EqualTo("ortm-bg"));
            Assert.That(diff.BackgroundFilePath, Is.Not.Null);
            Assert.That(File.ReadAllText(diff.BackgroundFilePath!), Is.EqualTo("ortm-chart-bg"));
            Assert.That(set.AudioFilePath, Is.Null);
            Assert.That(File.Exists(Path.Combine(Path.GetDirectoryName(set.BackgroundFilePath!)!, "audio.ogg")), Is.False);

            RtmParser.ExtractMedia(set, mediaDir);
            Assert.That(set.AudioFilePath, Is.Not.Null);
            Assert.That(File.ReadAllText(set.AudioFilePath!), Is.EqualTo("ortm-audio"));
        }

        [Test]
        public void ChartLibraryAndLibraryStorePersistAndReloadOrtmAndRtmColumns()
        {
            string ortmPath = Path.GetFullPath(WriteOrtm(Path.Combine(ChartLibrary.ImportDirectory(root), "alpha.ortm"), title: "Alpha Ortm", mapsetId: "ms-ortm"));
            string rtmPath = Path.GetFullPath(WriteRtm(Path.Combine(ChartLibrary.ImportDirectory(root), "beta.rtm"), title: "Beta Rtm", mapsetId: "ms-rtm"));
            string expectedOrtmHash = OrtmPackage.Read(ortmPath).Map.Charts.Single().ChartHash;

            using (var db = OpenRtDatabase.Open(root))
            {
                var store = new LibraryStore(db);
                var sets = ChartLibrary.LoadAll(root, store);
                Assert.That(sets.Select(s => s.Meta.SongName).ToArray(), Is.EqualTo(new[] { "Alpha Ortm", "Beta Rtm" }));
                Assert.That(sets[0].SourceKind, Is.EqualTo(1));
                Assert.That(sets[1].SourceKind, Is.EqualTo(0));
            }

            using var reopened = OpenRtDatabase.Open(root);
            var reloadedStore = new LibraryStore(reopened);
            var reloadedSets = ChartLibrary.LoadAll(root, reloadedStore);
            var ortmSet = reloadedSets.Single(s => s.SourceKind == 1);

            Assert.That(ortmSet.Meta.TitleRomanized, Is.EqualTo("Starry Sky"));
            Assert.That(ortmSet.Meta.ArtistRomanized, Is.EqualTo("Wind Ensemble"));
            Assert.That(ortmSet.Meta.Source, Is.EqualTo("Synthetic OST"));
            Assert.That(ortmSet.Meta.VideoStartTime, Is.EqualTo(TimeSpan.FromTicks(12_500_000L)));
            Assert.That(ortmSet.HasStoryboard, Is.True);
            Assert.That(ortmSet.Difficulties.Single().ChartHash, Is.EqualTo(expectedOrtmHash));

            using var conn = reopened.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT source_kind, title_romanized, artist_romanized, source, video_start_ticks, has_storyboard
                FROM map_sets WHERE source_path = $p;
                """;
            cmd.Parameters.AddWithValue("$p", ortmPath);
            using var reader = cmd.ExecuteReader();
            Assert.That(reader.Read(), Is.True);
            Assert.That(reader.GetInt32(0), Is.EqualTo(1));
            Assert.That(reader.GetString(1), Is.EqualTo("Starry Sky"));
            Assert.That(reader.GetString(2), Is.EqualTo("Wind Ensemble"));
            Assert.That(reader.GetString(3), Is.EqualTo("Synthetic OST"));
            Assert.That(reader.GetInt64(4), Is.EqualTo(12_500_000L));
            Assert.That(reader.GetInt64(5), Is.EqualTo(1L));
            Assert.That(QuerySingleChartHash(reopened, ortmPath), Is.EqualTo(expectedOrtmHash));
            Assert.That(QuerySingleChartHash(reopened, rtmPath), Is.EqualTo(OrtmHashOf(rtmPath)), "a chart has its identity before it is converted");
        }

        [Test]
        public void FileDropImportAcceptsOrtmArchivesFoldersAndRejectsCorruptOrtm()
        {
            string chartsDir = ChartLibrary.ImportDirectory(root);
            string skinsDir = Path.Combine(root, "Skins");
            string dropDir = Path.Combine(root, "Drops");
            Directory.CreateDirectory(dropDir);

            string ortmSrc = WriteOrtm(Path.Combine(dropDir, "song.ortm"), title: "Dropped V1", mapsetId: "ms-drop-1");
            File.SetLastWriteTimeUtc(ortmSrc, new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc));

            var added = FileDropImport.Import(new[] { ortmSrc }, chartsDir, skinsDir).Single();
            Assert.That(added.Kind, Is.EqualTo(DropKind.Chart));
            Assert.That(added.Outcome, Is.EqualTo(DropOutcome.Added));
            Assert.That(added.MapsetId, Is.EqualTo("ms-drop-1"));
            Assert.That(File.Exists(added.Destination!), Is.True);

            var dup = FileDropImport.Import(new[] { ortmSrc }, chartsDir, skinsDir).Single();
            Assert.That(dup.Outcome, Is.EqualTo(DropOutcome.AlreadyPresent));

            string newerSrc = WriteOrtm(Path.Combine(dropDir, "newer", "song.ortm"), title: "Dropped V2", mapsetId: "ms-drop-1");
            File.SetLastWriteTimeUtc(newerSrc, new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc));
            var replaced = FileDropImport.Import(new[] { newerSrc }, chartsDir, skinsDir).Single();
            Assert.That(replaced.Outcome, Is.EqualTo(DropOutcome.Replaced));
            Assert.That(RtmParser.ReadArchive(replaced.Destination!)!.Meta.SongName, Is.EqualTo("Dropped V2"));

            string folderDrop = Path.Combine(dropDir, "pack");
            WriteOrtm(Path.Combine(folderDrop, "pack-a.ortm"), mapsetId: "ms-pack-a");
            WriteRtm(Path.Combine(folderDrop, "pack-b.rtm"), mapsetId: "ms-pack-b");
            var folderRes = FileDropImport.Import(new[] { folderDrop }, chartsDir, skinsDir);
            Assert.That(folderRes.Count(r => r.Kind == DropKind.Chart && r.Outcome == DropOutcome.Added), Is.EqualTo(2));

            string badOrtm = Path.Combine(dropDir, "corrupt.ortm");
            File.WriteAllText(badOrtm, "not-a-zip");
            var bad = FileDropImport.Import(new[] { badOrtm }, chartsDir, skinsDir).Single();
            Assert.That(bad.Kind, Is.EqualTo(DropKind.Chart));
            Assert.That(bad.Outcome, Is.EqualTo(DropOutcome.Unreadable));
        }

        [Test]
        public void WorkerConvertsRtmSkipsUnchangedReConvertsOnMetadataAndPlayEditsAndPrunesOrphans()
        {
            string rtmPath = Path.GetFullPath(WriteRtm(Path.Combine(ChartLibrary.ImportDirectory(root), "My Track! 01.rtm"), title: "Track One", noteTimeMs: 1000));
            byte[] originalRtmBytes = File.ReadAllBytes(rtmPath);
            string expectedOutPath = OrtmConversionWorker.ConvertedPathFor(root, rtmPath);
            string expectedSha12 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(rtmPath)))[..12];
            Assert.That(Path.GetFileName(expectedOutPath), Is.EqualTo($"{expectedSha12}-my-track-01.ortm"));
            Assert.That(Path.GetDirectoryName(expectedOutPath), Is.EqualTo(Path.GetFullPath(ChartLibrary.ConvertedMapsDirectory(root))));

            using var db = OpenRtDatabase.Open(root);
            var store = new LibraryStore(db);
            var sets = ChartLibrary.LoadAll(root, store);

            using (var worker = new OrtmConversionWorker(root, store))
            {
                worker.Start(sets);
                WaitUntil(() => !worker.Busy && worker.Converted == 1, "initial conversion");
            }

            Assert.That(File.Exists(expectedOutPath), Is.True);
            Assert.That(File.ReadAllBytes(rtmPath), Is.EqualTo(originalRtmBytes));
            string initialHash = OrtmPackage.Read(expectedOutPath).Map.Charts.Single().ChartHash;
            Assert.That(initialHash, Does.Match("^[0-9a-f]{64}$"));
            Assert.That(sets.Single().Difficulties.Single().ChartHash, Is.EqualTo(initialHash));
            Assert.That(QuerySingleChartHash(db, rtmPath), Is.EqualTo(initialHash));

            // Restart skips unchanged (length, writeTicks).
            int restartCalls = 0;
            using (var worker2 = new OrtmConversionWorker(root, store, converter: (src, dst) => { Interlocked.Increment(ref restartCalls); return OrtmConverter.ConvertRtmToOrtm(src, dst); }))
            {
                worker2.Start(ChartLibrary.LoadAll(root, store));
                Assert.That(worker2.Busy, Is.False);
                Assert.That(restartCalls, Is.EqualTo(0));
            }

            // Metadata-only edit changes stat, re-converts atomically, and keeps chart_hash unchanged.
            WriteRtm(rtmPath, title: "Track One Renamed Metadata", noteTimeMs: 1000);
            File.SetLastWriteTimeUtc(rtmPath, DateTime.UtcNow.AddSeconds(5));
            var setsMetaEdit = ChartLibrary.LoadAll(root, store);
            using (var worker3 = new OrtmConversionWorker(root, store))
            {
                worker3.Start(setsMetaEdit);
                WaitUntil(() => !worker3.Busy && worker3.Converted == 1, "metadata-only reconversion");
            }
            Assert.That(OrtmPackage.Read(expectedOutPath).Map.Title, Is.EqualTo("Track One Renamed Metadata"));
            Assert.That(OrtmPackage.Read(expectedOutPath).Map.Charts.Single().ChartHash, Is.EqualTo(initialHash));
            Assert.That(setsMetaEdit.Single().Difficulties.Single().ChartHash, Is.EqualTo(initialHash));
            Assert.That(QuerySingleChartHash(db, rtmPath), Is.EqualTo(initialHash));

            // Play edit changes stat, re-converts atomically, and updates chart_hash in SQLite and memory.
            WriteRtm(rtmPath, title: "Track One Renamed Metadata", noteTimeMs: 1000, secondNoteMs: 1750);
            File.SetLastWriteTimeUtc(rtmPath, DateTime.UtcNow.AddSeconds(10));
            var setsPlayEdit = ChartLibrary.LoadAll(root, store);
            using (var worker4 = new OrtmConversionWorker(root, store))
            {
                worker4.Start(setsPlayEdit);
                WaitUntil(() => !worker4.Busy && worker4.Converted == 1, "play-edit reconversion");
            }
            string updatedHash = OrtmPackage.Read(expectedOutPath).Map.Charts.Single().ChartHash;
            Assert.That(updatedHash, Is.Not.EqualTo(initialHash));
            Assert.That(setsPlayEdit.Single().Difficulties.Single().ChartHash, Is.EqualTo(updatedHash));
            Assert.That(QuerySingleChartHash(db, rtmPath), Is.EqualTo(updatedHash));
            Assert.That(Directory.GetFiles(ChartLibrary.ConvertedMapsDirectory(root), "*.tmp"), Is.Empty);

            // Deleting the source .rtm causes the next scan to prune the orphaned .ortm.
            string strayOrphan = Path.Combine(ChartLibrary.ConvertedMapsDirectory(root), "000000000000-stray.ortm");
            File.WriteAllText(strayOrphan, "orphan");
            File.Delete(rtmPath);
            var afterDelete = ChartLibrary.LoadAll(root, store);
            using (var worker5 = new OrtmConversionWorker(root, store))
                worker5.Start(afterDelete);

            Assert.That(File.Exists(expectedOutPath), Is.False);
            Assert.That(File.Exists(strayOrphan), Is.False);
        }

        [Test]
        public void AnArchiveThatLeavesAfterTheScanKeepsItsChartIdentity()
        {
            string rtmPath = Path.GetFullPath(WriteRtm(Path.Combine(ChartLibrary.ImportDirectory(root), "unplugged.rtm"), title: "Unplugged", noteTimeMs: 1000));
            using var db = OpenRtDatabase.Open(root);
            var store = new LibraryStore(db);
            var sets = ChartLibrary.LoadAll(root, store);
            using (var worker = new OrtmConversionWorker(root, store))
            {
                worker.Start(sets);
                WaitUntil(() => !worker.Busy && worker.Converted == 1, "the conversion");
            }
            string hash = QuerySingleChartHash(db, rtmPath);
            Assert.That(hash, Does.Match("^[0-9a-f]{64}$"));

            // The drive goes while the game runs: the row still counts as here, and the worker no longer finds the file.
            File.Move(rtmPath, rtmPath + ".away");
            using (var worker = new OrtmConversionWorker(root, store))
                worker.Start(sets);

            Assert.That(store.GetConversionStates()[rtmPath].ConvertedOrtmPath, Is.Null, "the worker did give up the copy");
            Assert.That(QuerySingleChartHash(db, rtmPath), Is.EqualTo(hash));
        }

        [TestCase(3, 1)]
        [TestCase(0, 0)]
        public void AStoppedWorkerGoesThroughNoMoreSongsAndForgetsNoCopy(int songsLeft, int songsTaken)
        {
            string rtmPath = Path.GetFullPath(WriteRtm(Path.Combine(ChartLibrary.ImportDirectory(root), "stopped.rtm"), title: "Stopped"));
            using var db = OpenRtDatabase.Open(root);
            var store = new LibraryStore(db);
            var sets = ChartLibrary.LoadAll(root, store);
            using (var first = new OrtmConversionWorker(root, store))
            {
                first.Start(sets);
                WaitUntil(() => !first.Busy && first.Converted == 1, "the conversion");
            }
            File.Move(rtmPath, rtmPath + ".away");

            var worker = new OrtmConversionWorker(root, store);
            int taken = 0;
            IEnumerable<BeatmapSet> StoppedOnTheWay()
            {
                worker.Dispose();
                for (int i = 0; i < songsLeft; i++)
                {
                    taken++;
                    yield return sets[0];
                }
            }
            worker.Start(StoppedOnTheWay());

            Assert.That(taken, Is.EqualTo(songsTaken));
            Assert.That(store.GetConversionStates()[rtmPath].ConvertedOrtmPath, Is.Not.Null);
        }

        [Test]
        public void AStartStoppedBeforeItsFirstSongDeletesNoCopy()
        {
            string copy = WriteCopyOfNoSong();
            using var db = OpenRtDatabase.Open(root);
            var worker = new OrtmConversionWorker(root, new LibraryStore(db));
            IEnumerable<BeatmapSet> NoSongs()
            {
                worker.Dispose();
                yield break;
            }

            worker.Start(NoSongs());

            Assert.That(File.Exists(copy), Is.True);
        }

        [Test]
        public void AStartStoppedAfterItsLastSongQueuesNothing()
        {
            WriteRtm(Path.Combine(ChartLibrary.ImportDirectory(root), "last.rtm"), title: "Last");
            using var db = OpenRtDatabase.Open(root);
            var store = new LibraryStore(db);
            var sets = ChartLibrary.LoadAll(root, store);
            var worker = new OrtmConversionWorker(root, store);
            IEnumerable<BeatmapSet> StoppedAtTheEnd()
            {
                yield return sets[0];
                worker.Dispose();
            }

            worker.Start(StoppedAtTheEnd());

            Assert.Multiple(() =>
            {
                Assert.That(worker.Pending, Is.Zero);
                Assert.That(worker.Busy, Is.False);
            });
        }

        [Test]
        public void AStoppedStartLeavesTheSongUnderConversionItsEarlierCopy()
        {
            string rtmPath = Path.GetFullPath(WriteRtm(Path.Combine(ChartLibrary.ImportDirectory(root), "active.rtm"), title: "Active"));
            using var db = OpenRtDatabase.Open(root);
            var store = new LibraryStore(db);
            var sets = ChartLibrary.LoadAll(root, store);
            using (var first = new OrtmConversionWorker(root, store))
            {
                first.Start(sets);
                WaitUntil(() => !first.Busy && first.Converted == 1, "the first conversion");
            }
            string copy = store.GetConversionStates()[rtmPath].ConvertedOrtmPath!;
            File.SetLastWriteTimeUtc(rtmPath, File.GetLastWriteTimeUtc(rtmPath).AddSeconds(5));

            using var converting = new ManualResetEventSlim(false);
            using var finishConverting = new ManualResetEventSlim(false);
            var worker = new OrtmConversionWorker(root, store, converter: (src, dst) =>
            {
                converting.Set();
                finishConverting.Wait(HangGuard.Limit);
                return OrtmConverter.ConvertRtmToOrtm(src, dst);
            });
            Task? closing = null;
            IEnumerable<BeatmapSet> NoSongs()
            {
                closing = Task.Run(worker.Dispose);
                WaitUntilStopped(worker);
                yield break;
            }

            worker.Start(sets);
            HangGuard.Wait(converting, "the second conversion to start");
            try
            {
                worker.Start(NoSongs());
            }
            finally
            {
                finishConverting.Set();
            }
            HangGuard.Wait("the worker to stop", closing!);
            WaitUntil(() => !worker.Busy, "the second conversion to end");

            Assert.Multiple(() =>
            {
                Assert.That(File.Exists(copy), Is.True);
                Assert.That(store.GetConversionStates()[rtmPath].ConvertedOrtmPath, Is.EqualTo(copy));
            });
        }

        [TestCase("gate", 0)]
        [TestCase("outputLock", 1)]
        public void AStartStoppedWhileItWaitsForTheConversionGoesNoFurther(string heldLock, int queued)
        {
            string copy = WriteCopyOfNoSong();
            WriteRtm(Path.Combine(ChartLibrary.ImportDirectory(root), "waiting.rtm"), title: "Waiting");
            using var db = OpenRtDatabase.Open(root);
            var store = new LibraryStore(db);
            var sets = ChartLibrary.LoadAll(root, store);
            var worker = new OrtmConversionWorker(root, store);
            worker.Pause();
            using var songsOver = new ManualResetEventSlim(false);
            Thread? startThread = null;
            IEnumerable<BeatmapSet> Songs()
            {
                yield return sets[0];
                startThread = Thread.CurrentThread;
                songsOver.Set();
            }

            Task starting, closing;
            lock (Field<object>(worker, heldLock))
            {
                starting = Task.Run(() => worker.Start(Songs()));
                HangGuard.Wait(songsOver, "the songs to be gone through");
                // The thread can block for a moment before it has queued the songs, and that is not yet the wait for the held lock.
                WaitUntil(() => starting.IsCompleted
                        || (worker.Pending == queued && startThread!.ThreadState.HasFlag(System.Threading.ThreadState.WaitSleepJoin)),
                    "the start to wait for the lock");
                closing = Task.Run(worker.Dispose);
                WaitUntilStopped(worker);
            }
            HangGuard.Wait("the start and the worker to end", starting, closing);

            Assert.Multiple(() =>
            {
                Assert.That(worker.Pending, Is.EqualTo(queued));
                Assert.That(File.Exists(copy), Is.True);
            });
        }

        /// <summary>A converted map that no song of the library and no row of the database knows.</summary>
        private string WriteCopyOfNoSong()
        {
            string copy = Path.Combine(ChartLibrary.ConvertedMapsDirectory(root), "no-song" + OrtmPackage.Extension);
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.WriteAllText(copy, "ortm");
            return copy;
        }

        private static void WaitUntilStopped(OrtmConversionWorker worker)
        {
            var stop = Field<CancellationTokenSource>(worker, "stop");
            WaitUntil(() => stop.IsCancellationRequested, "the worker to be told to stop");
        }

        private static T Field<T>(OrtmConversionWorker worker, string name) =>
            (T)typeof(OrtmConversionWorker).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(worker)!;

        [Test]
        public void WorkerRespectsPauseAndResumeBetweenArchives()
        {
            WriteRtm(Path.Combine(ChartLibrary.ImportDirectory(root), "a-first.rtm"), title: "First", mapsetId: "ms-a");
            WriteRtm(Path.Combine(ChartLibrary.ImportDirectory(root), "b-second.rtm"), title: "Second", mapsetId: "ms-b");

            using var db = OpenRtDatabase.Open(root);
            var store = new LibraryStore(db);
            var sets = ChartLibrary.LoadAll(root, store);

            using var firstStarted = new ManualResetEventSlim(false);
            using var allowFirstFinish = new ManualResetEventSlim(false);
            using var secondStarted = new ManualResetEventSlim(false);
            int callIndex = 0;

            using var worker = new OrtmConversionWorker(root, store, converter: (src, dst) =>
            {
                int n = Interlocked.Increment(ref callIndex);
                if (n == 1)
                {
                    firstStarted.Set();
                    allowFirstFinish.Wait(HangGuard.Limit);
                }
                else
                {
                    secondStarted.Set();
                }
                return OrtmConverter.ConvertRtmToOrtm(src, dst);
            });

            worker.Start(sets);
            HangGuard.Wait(firstStarted, "the first conversion to start");

            worker.Pause();
            Assert.That(worker.IsPaused, Is.True);
            allowFirstFinish.Set();

            WaitUntil(() => worker.Converted == 1, "first archive finishes while paused");
            Assert.That(secondStarted.Wait(TimeSpan.FromMilliseconds(200)), Is.False, "second archive must not start while paused");
            Assert.That(worker.Pending, Is.EqualTo(1));

            worker.Resume();
            Assert.That(worker.IsPaused, Is.False);
            HangGuard.Wait(secondStarted, "the second conversion to start after Resume");
            WaitUntil(() => !worker.Busy && worker.Converted == 2, "second archive completes after resume");
        }

        [Test]
        public void WorkerRespectsPersistFalseAndReadOnlyDatabase()
        {
            string rtmPath = Path.GetFullPath(WriteRtm(Path.Combine(ChartLibrary.ImportDirectory(root), "readonly.rtm"), title: "Read Only"));
            string mapsDir = ChartLibrary.ConvertedMapsDirectory(root);

            using (var db = OpenRtDatabase.Open(root, writable: true))
            {
                var store = new LibraryStore(db);
                var sets = ChartLibrary.LoadAll(root, store);
                int calls = 0;

                using var nonPersistent = new OrtmConversionWorker(root, store, persist: false, converter: (src, dst) =>
                {
                    Interlocked.Increment(ref calls);
                    return OrtmConverter.ConvertRtmToOrtm(src, dst);
                });
                nonPersistent.Start(sets);

                Assert.That(nonPersistent.Busy, Is.False);
                Assert.That(nonPersistent.Pending, Is.EqualTo(0));
                Assert.That(nonPersistent.Converted, Is.EqualTo(0));
                Assert.That(calls, Is.EqualTo(0));
                Assert.That(Directory.Exists(mapsDir), Is.False);
                Assert.That(QuerySingleChartHash(db, rtmPath), Is.EqualTo(OrtmHashOf(rtmPath)));
            }

            using (var roDb = OpenRtDatabase.Open(root, writable: false))
            {
                var roStore = new LibraryStore(roDb);
                var sets = ChartLibrary.LoadAll(root, roStore);
                int calls = 0;

                using var roWorker = new OrtmConversionWorker(root, roStore, persist: true, converter: (src, dst) =>
                {
                    Interlocked.Increment(ref calls);
                    return OrtmConverter.ConvertRtmToOrtm(src, dst);
                });
                roWorker.Start(sets);

                Assert.That(roWorker.Busy, Is.False);
                Assert.That(roWorker.Pending, Is.EqualTo(0));
                Assert.That(roWorker.Converted, Is.EqualTo(0));
                Assert.That(calls, Is.EqualTo(0));
                Assert.That(Directory.Exists(mapsDir), Is.False);
            }
        }

        private static string WriteAudioMissingRtm(string path, string title = "No Audio Song")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (File.Exists(path)) File.Delete(path);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            void Add(string name, string content)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                w.Write(content);
            }
            Add("meta.json",
                "{\"mapsetId\":\"ms-no-audio\",\"songName\":\"" + title + "\",\"artistName\":\"Studio Beta\",\"mapper\":\"Mapper Beta\"," +
                "\"audioFile\":\"missing.ogg\",\"timingPoints\":[{\"offset\":0,\"time\":0,\"bpm\":128,\"timeSignature\":[4,4]}]," +
                "\"difficulties\":[{\"diffId\":\"d-na\",\"name\":\"Hard\",\"filename\":\"song-Hard.rtm.json\"}]}");
            Add("song-Hard.rtm.json",
                "{\"diffId\":\"d-na\",\"name\":\"Hard\",\"overallDifficulty\":5.0," +
                "\"notes\":[{\"key\":\"f\",\"time\":1000,\"type\":\"tap\"}]}");
            return path;
        }

        [Test]
        public void WorkerSkipsPermanentFailureAndRetriesOnFileOrReaderChange()
        {
            string rtmPath = Path.GetFullPath(WriteAudioMissingRtm(Path.Combine(ChartLibrary.ImportDirectory(root), "broken-audio.rtm")));
            using var db = OpenRtDatabase.Open(root);
            var store = new LibraryStore(db);
            var sets = ChartLibrary.LoadAll(root, store);
            Assert.That(sets, Has.Count.EqualTo(1));

            int firstCalls = 0;
            using (var worker1 = new OrtmConversionWorker(root, store, converter: (src, dst) =>
            {
                Interlocked.Increment(ref firstCalls);
                return OrtmConverter.ConvertRtmToOrtm(src, dst);
            }))
            {
                worker1.Start(sets);
                WaitUntil(() => !worker1.Busy && Volatile.Read(ref firstCalls) == 1, "first failure attempt");
                Assert.That(worker1.Converted, Is.EqualTo(0));
            }

            var state = store.GetConversionStates()[rtmPath];
            var info = new FileInfo(rtmPath);
            Assert.That(state.ConvertedOrtmPath, Is.EqualTo(""));
            Assert.That(state.ConvertedLength, Is.EqualTo(info.Length));
            Assert.That(state.ConvertedWriteTicks, Is.EqualTo(info.LastWriteTimeUtc.Ticks));
            Assert.That(state.ConvertedReaderKey, Is.EqualTo(store.TryGetReaderKey(ChartReading.ReaderFor(ChartReading.FormatRtm))));

            // Second launch skips the known permanent failure without invoking the converter.
            int secondCalls = 0;
            using (var worker2 = new OrtmConversionWorker(root, store, converter: (src, dst) =>
            {
                Interlocked.Increment(ref secondCalls);
                return OrtmConverter.ConvertRtmToOrtm(src, dst);
            }))
            {
                worker2.Start(sets);
                Assert.That(worker2.Busy, Is.False);
                Assert.That(secondCalls, Is.EqualTo(0));
            }

            // Advancing the rtm reader revision retries the previously failed file.
            int bumpedReaderCalls = 0;
            var bumpedSpec = ChartReading.ReaderFor(ChartReading.FormatRtm) with { Revision = ChartReading.RtmRevision + 1 };
            using (var worker3 = new OrtmConversionWorker(root, store, converter: (src, dst) =>
            {
                Interlocked.Increment(ref bumpedReaderCalls);
                return OrtmConverter.ConvertRtmToOrtm(src, dst);
            })
            { ReaderSpec = bumpedSpec })
            {
                worker3.Start(sets);
                WaitUntil(() => !worker3.Busy && Volatile.Read(ref bumpedReaderCalls) == 1, "retry after reader revision bump");
            }
            Assert.That(store.GetConversionStates()[rtmPath].ConvertedReaderKey, Is.EqualTo(store.TryGetReaderKey(bumpedSpec)));

            // Replacing the broken .rtm with a valid one (new write time / length) retries and succeeds.
            WriteRtm(rtmPath, title: "Fixed Audio Song", mapsetId: "ms-no-audio");
            File.SetLastWriteTimeUtc(rtmPath, DateTime.UtcNow.AddSeconds(15));
            var updatedSets = ChartLibrary.LoadAll(root, store);
            using (var worker4 = new OrtmConversionWorker(root, store) { ReaderSpec = bumpedSpec })
            {
                worker4.Start(updatedSets);
                WaitUntil(() => !worker4.Busy && worker4.Converted == 1, "conversion after file fix");
            }
            var fixedState = store.GetConversionStates()[rtmPath];
            Assert.That(string.IsNullOrEmpty(fixedState.ConvertedOrtmPath), Is.False);
            Assert.That(File.Exists(fixedState.ConvertedOrtmPath!), Is.True);
        }

        [Test]
        public void WorkerReconvertsStaleOrtmWhenConvertedReaderKeyAdvances()
        {
            string rtmPath = Path.GetFullPath(WriteRtm(Path.Combine(ChartLibrary.ImportDirectory(root), "stale-reader.rtm"), title: "Reader Upgrade"));
            using var db = OpenRtDatabase.Open(root);
            var store = new LibraryStore(db);
            var sets = ChartLibrary.LoadAll(root, store);

            var rev0 = ChartReading.ReaderFor(ChartReading.FormatRtm);
            var rev1 = rev0 with { Revision = rev0.Revision + 1 };

            using (var worker1 = new OrtmConversionWorker(root, store) { ReaderSpec = rev0 })
            {
                worker1.Start(sets);
                WaitUntil(() => !worker1.Busy && worker1.Converted == 1, "initial rev0 conversion");
            }
            long rev0Key = store.TryGetReaderKey(rev0)!.Value;
            Assert.That(store.GetConversionStates()[rtmPath].ConvertedReaderKey, Is.EqualTo(rev0Key));

            // Same reader skips reconversion.
            int sameCalls = 0;
            using (var worker2 = new OrtmConversionWorker(root, store, converter: (src, dst) =>
            {
                Interlocked.Increment(ref sameCalls);
                return OrtmConverter.ConvertRtmToOrtm(src, dst);
            })
            { ReaderSpec = rev0 })
            {
                worker2.Start(sets);
                Assert.That(worker2.Busy, Is.False);
                Assert.That(sameCalls, Is.EqualTo(0));
            }

            // Advanced reader re-converts the .rtm and updates converted_reader_key.
            int upgradedCalls = 0;
            using (var worker3 = new OrtmConversionWorker(root, store, converter: (src, dst) =>
            {
                Interlocked.Increment(ref upgradedCalls);
                return OrtmConverter.ConvertRtmToOrtm(src, dst);
            })
            { ReaderSpec = rev1 })
            {
                worker3.Start(sets);
                WaitUntil(() => !worker3.Busy && worker3.Converted == 1, "reconversion on reader bump");
                Assert.That(upgradedCalls, Is.EqualTo(1));
            }
            long rev1Key = store.TryGetReaderKey(rev1)!.Value;
            Assert.That(rev1Key, Is.Not.EqualTo(rev0Key));
            Assert.That(store.GetConversionStates()[rtmPath].ConvertedReaderKey, Is.EqualTo(rev1Key));
        }

        [Test]
        public void WorkerDoesNotCacheTransientIoOrAccessFailures()
        {
            string rtmPath = Path.GetFullPath(WriteRtm(Path.Combine(ChartLibrary.ImportDirectory(root), "transient.rtm"), title: "Transient Track"));
            using var db = OpenRtDatabase.Open(root);
            var store = new LibraryStore(db);
            var sets = ChartLibrary.LoadAll(root, store);

            // 1. Thrown IOException (e.g. disk full) is NOT recorded as a permanent failure.
            int ioCalls = 0;
            using (var wIo = new OrtmConversionWorker(root, store, converter: (_, _) =>
            {
                Interlocked.Increment(ref ioCalls);
                throw new IOException("No space left on device");
            }))
            {
                wIo.Start(sets);
                WaitUntil(() => !wIo.Busy && Volatile.Read(ref ioCalls) == 1, "disk full attempt");
            }
            Assert.That(store.GetConversionStates()[rtmPath].ConvertedOrtmPath, Is.Null);
            Assert.That(store.GetConversionStates()[rtmPath].ConvertedReaderKey, Is.Null);

            // 2. Thrown UnauthorizedAccessException is NOT recorded as a permanent failure.
            int accessCalls = 0;
            using (var wAccess = new OrtmConversionWorker(root, store, converter: (_, _) =>
            {
                Interlocked.Increment(ref accessCalls);
                throw new UnauthorizedAccessException("Access to path denied");
            }))
            {
                wAccess.Start(sets);
                WaitUntil(() => !wAccess.Busy && Volatile.Read(ref accessCalls) == 1, "access denied attempt");
            }
            Assert.That(store.GetConversionStates()[rtmPath].ConvertedOrtmPath, Is.Null);

            // 3. Returned transient OrtmConvertResult (IsTransientFailure = true) is NOT recorded.
            int transientResultCalls = 0;
            using (var wTransient = new OrtmConversionWorker(root, store, converter: (_, _) =>
            {
                Interlocked.Increment(ref transientResultCalls);
                return new OrtmConvertResult(
                    null,
                    Array.Empty<OrtmDiagnostic>(),
                    new[] { new OrtmDiagnostic("ERR_ORTM_IO_FAILED", "sharing violation") })
                { IsTransientFailure = true };
            }))
            {
                wTransient.Start(sets);
                WaitUntil(() => !wTransient.Busy && Volatile.Read(ref transientResultCalls) == 1, "transient result attempt");
            }
            Assert.That(store.GetConversionStates()[rtmPath].ConvertedOrtmPath, Is.Null);

            // 4. Subsequent pass retries and converts successfully.
            using (var wSuccess = new OrtmConversionWorker(root, store))
            {
                wSuccess.Start(sets);
                WaitUntil(() => !wSuccess.Busy && wSuccess.Converted == 1, "conversion succeeds after transient faults");
            }
            Assert.That(string.IsNullOrEmpty(store.GetConversionStates()[rtmPath].ConvertedOrtmPath), Is.False);
        }
    }
}
