using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Library;
using OpenRT.Rating;
using OpenRT.Storage;

namespace OpenRT.Tests.Library
{
    /// <summary>
    /// Archives (<c>.rtm</c>, <c>.ortm</c>, <c>.osz</c>) placed directly or nested inside added song folders
    /// (<c>externalFolders</c>): discovery, caching, deduplication, incremental refresh, links, and read-only safety.
    /// </summary>
    [TestFixture]
    public class ExternalFolderArchiveTests
    {
        private TestLibraryFolder folder = null!;

        [SetUp]
        public void SetUp() => folder = new TestLibraryFolder();

        [TearDown]
        public void TearDown() => folder.Dispose();

        private static string[] Titles(IEnumerable<BeatmapSet> sets) =>
            sets.Select(s => s.Meta.SongName).ToArray();

        private static string[] Described(IEnumerable<BeatmapSet> sets) =>
            sets.Select(TestLibraryFolder.Describe).ToArray();

        private static string WriteZip(string path, params (string Name, string Text)[] entries)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (File.Exists(path)) File.Delete(path);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (var (name, text) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
            return path;
        }

        private static string WriteRtm(
            string directory,
            string fileName,
            string title,
            string mapsetId = "",
            int firstNote = 1000,
            string audioContent = "audio-bytes",
            string bgContent = "bg-bytes") =>
            WriteZip(
                Path.Combine(directory, fileName),
                ("meta.json",
                    $"{{ \"mapsetId\": \"{mapsetId}\", \"songName\": \"{title}\", \"artistName\": \"Artist\", "
                    + "\"audioFile\": \"audio.mp3\", \"backgroundFiles\": [\"bg.jpg\"], "
                    + "\"timingPoints\": [ { \"time\": 0.5, \"bpm\": 150 } ] }"),
                ("song-Hard.rtm.json",
                    "{ \"name\": \"Hard\", \"overallDifficulty\": 7, \"starRating\": 4.5, \"notes\": [ "
                    + $"{{ \"key\": \"a\", \"time\": {firstNote}, \"type\": \"tap\" }}, "
                    + $"{{ \"key\": \"s\", \"time\": {firstNote + 500}, \"type\": \"tap\" }} ] }}"),
                ("audio.mp3", audioContent),
                ("bg.jpg", bgContent));

        private static string WriteOsz(string directory, string fileName, string title, string mapsetId = "", int firstNote = 1100)
        {
            string setLine = string.IsNullOrEmpty(mapsetId) ? "" : $"BeatmapSetID:{mapsetId}\n";
            string osu = "osu file format v14\n\n[General]\nAudioFilename: audio.ogg\nMode: 3\n\n[Metadata]\n"
                + $"Title:{title}\nArtist:Artist\nCreator:Mapper\nVersion:Hard\n{setLine}\n[Difficulty]\n"
                + "CircleSize:4\nOverallDifficulty:8\n\n[Events]\n0,0,\"art/bg.png\",0,0\n\n[TimingPoints]\n"
                + $"0,500,4,2,0,100,1,0\n\n[HitObjects]\n64,192,{firstNote},1,0,0:0:0:0:\n192,192,{firstNote + 400},1,0,0:0:0:0:\n";
            return WriteZip(
                Path.Combine(directory, fileName),
                ("Hard.osu", osu),
                ("audio.ogg", "osz-audio"),
                ("art/bg.png", "osz-bg"));
        }

        private static string WriteOrtm(string directory, string fileName, string title, string onlineId = "", long firstNoteTicks = 12_000_000L)
        {
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, fileName);
            var map = new OrtmMap
            {
                OnlineId = string.IsNullOrEmpty(onlineId) ? null : onlineId,
                Title = title,
                Artist = "Artist",
                Mapper = "Mapper",
                Audio = "audio.ogg",
                Backgrounds = new List<string> { "bg.png" },
                TimingPoints = new List<OrtmTimingPoint> { new() { TimeTicks = 0L, Bpm = 120.0 } },
                Charts = new List<OrtmChart>
                {
                    new()
                    {
                        Name = "Normal",
                        Notes = new List<OrtmNote>
                        {
                            new(firstNoteTicks, FormatKeys.FromRhythmTyper("a"), OrtmNoteKind.Tap)
                        }
                    }
                }
            };
            using var assets = PackageArchive.Create();
            assets.SetEntry("audio.ogg", Encoding.UTF8.GetBytes("ortm-audio"));
            assets.SetEntry("bg.png", Encoding.UTF8.GetBytes("ortm-bg"));
            OrtmPackage.Write(path, map, assets);
            return path;
        }

        private static void LinkFile(string link, string target)
        {
            try
            {
                File.CreateSymbolicLink(link, target);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Assert.Ignore("This system does not let the test make a file link: " + ex.Message);
            }
        }

        private static void LinkDirectory(string link, string target)
        {
            try
            {
                Directory.CreateSymbolicLink(link, target);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Assert.Ignore("This system does not let the test make a directory link: " + ex.Message);
            }
        }

        [Test]
        public void TopLevelRtmOrtmAndOszArchivesLoadCachePlayAndStayUntouched()
        {
            string rtm = WriteRtm(folder.External, "alpha.rtm", "Alpha Rtm");
            string ortm = WriteOrtm(folder.External, "beta.ortm", "Beta Ortm");
            string osz = WriteOsz(folder.External, "gamma.osz", "Gamma Osz");

            byte[] rtmBytes = File.ReadAllBytes(rtm);
            byte[] ortmBytes = File.ReadAllBytes(ortm);
            byte[] oszBytes = File.ReadAllBytes(osz);

            var first = folder.Load(out var firstRead);
            var cached = folder.Load(out var secondRead);

            Assert.That(Titles(first), Is.EqualTo(new[] { "Alpha Rtm", "Beta Ortm", "Gamma Osz" }));
            Assert.That(firstRead, Is.EquivalentTo(new[] { rtm, ortm, osz }));
            Assert.That(secondRead, Is.Empty, "unchanged external archives are reused from the database");
            Assert.That(Described(cached), Is.EqualTo(Described(first)));

            var direct = TestLibraryFolder.Read(folder.Root);
            Assert.That(Titles(direct), Is.EqualTo(new[] { "Alpha Rtm", "Beta Ortm", "Gamma Osz" }));

            var source = new ExternalFolderChartSource(folder.External);
            var scanned = source.ScanSets();
            Assert.That(Titles(scanned).OrderBy(t => t, StringComparer.Ordinal),
                Is.EqualTo(new[] { "Alpha Rtm", "Beta Ortm", "Gamma Osz" }));

            string mediaDir = ChartLibrary.MediaDirectory(folder.Root);
            foreach (var set in cached)
            {
                Assert.That(set.ArchivePath, Is.Not.Null);
                RtmParser.ExtractBackgrounds(set, mediaDir);
                Assert.That(set.BackgroundFilePath, Is.Not.Null.And.StartsWith(mediaDir));
                RtmParser.ExtractMedia(set, mediaDir);
                Assert.That(set.AudioFilePath, Is.Not.Null.And.StartsWith(mediaDir));
                Assert.That(File.Exists(set.AudioFilePath!), Is.True);

                foreach (var diff in set.Difficulties)
                {
                    var detached = source.LoadDifficulty(set, diff);
                    Assert.That(detached, Is.Not.Null, set.Meta.SongName);
                    Assert.That(detached!.Notes, Has.Count.EqualTo(diff.NoteCount).And.Not.Empty);
                    Assert.That(RtmParser.LoadDifficulty(diff), Is.True, set.Meta.SongName);
                    Assert.That(diff.Notes, Has.Count.EqualTo(diff.NoteCount));
                }
            }

            using (var database = OpenRtDatabase.Open(folder.Root))
            using (var worker = new OrtmConversionWorker(folder.Root, new LibraryStore(database)))
            {
                worker.Start(cached);
                HangGuard.Until(() => !worker.Busy, "external rtm conversion to finish");
                Assert.That(worker.Converted, Is.EqualTo(1));
            }

            Assert.That(File.ReadAllBytes(rtm), Is.EqualTo(rtmBytes));
            Assert.That(File.ReadAllBytes(ortm), Is.EqualTo(ortmBytes));
            Assert.That(File.ReadAllBytes(osz), Is.EqualTo(oszBytes));
            Assert.That(Directory.GetFiles(folder.External), Is.EquivalentTo(new[] { rtm, ortm, osz }),
                "no cache or converted file is written into the external folder");
        }

        [Test]
        public void NestedArchivesRespectMaxScanDepthAndMixWithUnpackedFolders()
        {
            string topRtm = WriteRtm(folder.External, "top.rtm", "Top Rtm");
            string subOrtm = WriteOrtm(Path.Combine(folder.External, "packs", "rt"), "nested.ortm", "Nested Ortm");
            string deepLevels = Path.Combine(Enumerable.Range(1, 6).Select(i => $"d{i}").ToArray());
            string deepOsz = WriteOsz(Path.Combine(folder.External, deepLevels), "deep.osz", "Deep Osz");
            string unpackedOsu = folder.OsuFolder(Path.Combine("packs", "mania-song"), "Unpacked Mania");
            string unpackedBms = folder.BmsFolder(Path.Combine("packs", "bms-song"), "Unpacked Bms");
            string archiveBesideOsu = WriteRtm(unpackedOsu, "bonus.rtm", "Bonus Rtm");
            string folderNamedLikeArchive = folder.OsuFolder("looks-like.rtm", "Folder Named Rtm");

            string tooDeepDir = Path.Combine(folder.External,
                Path.Combine(Enumerable.Range(1, ExternalFolderChartSource.MaxScanDepth + 1).Select(i => $"level-{i}").ToArray()));
            WriteRtm(tooDeepDir, "lost.rtm", "Too Deep Rtm");

            var skipped = new List<(string Path, FolderSkip Reason)>();
            var walked = ExternalFolderChartSource.WalkSongs(
                folder.External, ChartImporterRegistry.Default, (path, reason) => skipped.Add((path, reason))).ToList();

            Assert.That(walked, Is.EquivalentTo(new[]
            {
                topRtm, subOrtm, deepOsz, unpackedOsu, unpackedBms, archiveBesideOsu, folderNamedLikeArchive
            }));
            Assert.That(skipped, Is.EqualTo(new[] { (tooDeepDir, FolderSkip.TooDeep) }));

            var sets = folder.Load(out _);
            Assert.That(Titles(sets), Is.EqualTo(new[]
            {
                "Bonus Rtm", "Deep Osz", "Folder Named Rtm", "Nested Ortm", "Top Rtm", "Unpacked Bms", "Unpacked Mania"
            }));
            Assert.That(sets.Single(s => s.Meta.SongName == "Folder Named Rtm").SourceKind,
                Is.EqualTo(ExternalFolderChartSource.ExternalSourceKind));
            Assert.That(sets.Single(s => s.Meta.SongName == "Folder Named Rtm").ArchivePath, Is.Null);
        }

        [Test]
        public void DeduplicationKeepsNewestAcrossBeatmapsChartFoldersAndExternalFolders()
        {
            string chartDir = Path.Combine(folder.Root, "legacy-charts");
            Directory.CreateDirectory(chartDir);
            File.WriteAllText(Path.Combine(folder.Root, ChartLibrary.SettingsFileName),
                "{ \"chartFolders\": [ \"legacy-charts\" ], \"externalFolders\": [ \"external\" ] }");

            var olderTime = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var newerTime = new DateTime(2025, 6, 1, 0, 0, 0, DateTimeKind.Utc);

            // External archive newer than Beatmaps archive -> external wins.
            string beatmapsOld = WriteRtm(folder.Beatmaps, "dup1-old.rtm", "Beatmaps Old", mapsetId: "dup-1");
            string externalNew = WriteRtm(folder.External, "dup1-new.rtm", "External New", mapsetId: "dup-1");
            File.SetLastWriteTimeUtc(beatmapsOld, olderTime);
            File.SetLastWriteTimeUtc(externalNew, newerTime);

            // chartFolders archive newer than external archive -> chartFolders wins.
            string chartNew = WriteOrtm(chartDir, "dup2-new.ortm", "ChartFolder New", onlineId: "dup-2");
            string externalOld = WriteOrtm(Path.Combine(folder.External, "sub"), "dup2-old.ortm", "External Old", onlineId: "dup-2");
            File.SetLastWriteTimeUtc(chartNew, newerTime);
            File.SetLastWriteTimeUtc(externalOld, olderTime);

            // Equal timestamp between chartFolders and externalFolders -> chartFolders (earlier source) wins.
            string chartTie = WriteOsz(chartDir, "dup3-chart.osz", "ChartFolder Tie", mapsetId: "dup-3");
            string externalTie = WriteOsz(folder.External, "dup3-ext.osz", "External Tie", mapsetId: "dup-3");
            File.SetLastWriteTimeUtc(chartTie, newerTime);
            File.SetLastWriteTimeUtc(externalTie, newerTime);

            // Two nested archives inside externalFolders sharing one set key -> newer wins.
            string nestedOld = WriteRtm(Path.Combine(folder.External, "pack-a"), "dup4-a.rtm", "Nested Old", mapsetId: "dup-4");
            string nestedNew = WriteRtm(Path.Combine(folder.External, "pack-b"), "dup4-b.rtm", "Nested New", mapsetId: "dup-4");
            File.SetLastWriteTimeUtc(nestedOld, olderTime);
            File.SetLastWriteTimeUtc(nestedNew, newerTime);

            // Unpacked folder and archive in externalFolders sharing one set key -> newer wins.
            string unpackedOld = folder.OsuFolder("dup-5", "Unpacked Old");
            foreach (string f in Directory.GetFiles(unpackedOld, "*", SearchOption.AllDirectories))
                File.SetLastWriteTimeUtc(f, olderTime);
            Directory.SetLastWriteTimeUtc(unpackedOld, olderTime);
            string archiveNew = WriteOsz(folder.External, "dup-5.osz", "Archive New");
            File.SetLastWriteTimeUtc(archiveNew, newerTime);

            var sqlSets = folder.Load(out _);
            var directSets = TestLibraryFolder.Read(folder.Root);

            string[] expected = { "Archive New", "ChartFolder New", "ChartFolder Tie", "External New", "Nested New" };
            Assert.That(Titles(sqlSets), Is.EqualTo(expected));
            Assert.That(Titles(directSets), Is.EqualTo(expected));
        }

        [Test]
        public void FolderListedInBothChartFoldersAndExternalFoldersReadsEachArchiveOnce()
        {
            string shared = WriteRtm(folder.External, "shared.rtm", "Shared Song", mapsetId: "shared-1");
            string nested = WriteOrtm(Path.Combine(folder.External, "nested"), "nested.ortm", "Nested Song");
            File.WriteAllText(Path.Combine(folder.Root, ChartLibrary.SettingsFileName),
                "{ \"chartFolders\": [ \"external\" ], \"externalFolders\": [ \"external\" ] }");

            var sets = folder.Load(out var read);

            Assert.That(Titles(sets), Is.EqualTo(new[] { "Nested Song", "Shared Song" }));
            Assert.That(read, Is.EquivalentTo(new[] { shared, nested }));
            Assert.That(read.Count(p => p == shared), Is.EqualTo(1));
        }

        [Test]
        public void ModifiedRemovedAndReturnedArchivesRefreshIncrementallyAndKeepLikes()
        {
            string rtm = WriteRtm(folder.External, "one.rtm", "One", mapsetId: "id-one");
            string ortm = WriteOrtm(folder.External, "two.ortm", "Two", onlineId: "id-two");
            string osz = WriteOsz(folder.External, "three.osz", "Three", mapsetId: "id-three");

            static ChartReaderSpec OsuRev(string format, int osuRevision) =>
                format == ChartReading.FormatOsu
                    ? new ChartReaderSpec(format, ChartReading.Version, osuRevision)
                    : ChartReading.ReaderFor(format);

            var initial = folder.Load(out var firstRead, f => OsuRev(f, 0));
            Assert.That(firstRead, Has.Count.EqualTo(3));

            using (var database = OpenRtDatabase.Open(folder.Root))
            {
                var music = new MusicStore(database);
                foreach (var set in initial)
                    music.TrySetLiked(SongRef.Of(set), true, DateTime.UtcNow);
            }

            // Modify only the .rtm archive.
            WriteRtm(folder.External, "one.rtm", "One Updated", mapsetId: "id-one", firstNote: 2000);
            File.SetLastWriteTimeUtc(rtm, File.GetLastWriteTimeUtc(rtm).AddMinutes(1));
            var afterModify = folder.Load(out var modifyRead, f => OsuRev(f, 0));
            Assert.That(modifyRead, Is.EqualTo(new[] { rtm }));
            Assert.That(Titles(afterModify), Is.EqualTo(new[] { "One Updated", "Three", "Two" }));

            // Advancing only the osu reader re-reads only external .osz, matching chartFolders behavior.
            folder.Load(out var buildRead, f => OsuRev(f, 1));
            Assert.That(buildRead, Is.EqualTo(new[] { osz }));

            // Remove one archive: marked missing, likes preserved; returning it restores unread.
            string stash = Path.Combine(folder.Root, "two.ortm.away");
            File.Move(ortm, stash);
            var afterRemove = folder.Load(out var removeRead, f => OsuRev(f, 1));
            Assert.That(removeRead, Is.Empty);
            Assert.That(Titles(afterRemove), Is.EqualTo(new[] { "One Updated", "Three" }));
            Assert.That(folder.Query<long>("SELECT COUNT(*) FROM map_sets WHERE state = 1"), Is.EqualTo(1));
            Assert.That(folder.Query<long>("SELECT COUNT(*) FROM song_state WHERE liked_at_utc IS NOT NULL"), Is.EqualTo(3));

            File.Move(stash, ortm);
            var afterReturn = folder.Load(out var returnRead, f => OsuRev(f, 1));
            Assert.That(returnRead, Is.Empty);
            Assert.That(Titles(afterReturn), Is.EqualTo(new[] { "One Updated", "Three", "Two" }));
            Assert.That(folder.Query<long>("SELECT COUNT(*) FROM map_sets WHERE state != 0"), Is.Zero);
        }

        [Test]
        public void RemovingExternalFolderFromSettingsNeverDeletesOriginalArchives()
        {
            string rtm = WriteRtm(folder.External, "keep-rtm.rtm", "Keep Rtm");
            string osz = WriteOsz(Path.Combine(folder.External, "sub"), "keep-osz.osz", "Keep Osz");
            byte[] rtmBefore = File.ReadAllBytes(rtm);
            byte[] oszBefore = File.ReadAllBytes(osz);

            Assert.That(Titles(folder.Load(out _)), Is.EqualTo(new[] { "Keep Osz", "Keep Rtm" }));
            Assert.That(ChartLibrary.RemoveExternalFolder(folder.Root, folder.External), Is.True);
            Assert.That(folder.Load(out _), Is.Empty);

            Assert.That(File.Exists(rtm), Is.True);
            Assert.That(File.Exists(osz), Is.True);
            Assert.That(File.ReadAllBytes(rtm), Is.EqualTo(rtmBefore));
            Assert.That(File.ReadAllBytes(osz), Is.EqualTo(oszBefore));
        }

        [Test]
        public void UnreadableAndBusyArchivesDoNotBlockHealthySongs()
        {
            string broken = Path.Combine(folder.External, "broken.rtm");
            File.WriteAllText(broken, "not a zip");
            string good = WriteOsz(folder.External, "good.osz", "Good");
            string held = WriteRtm(folder.External, "held.rtm", "Held");

            using (new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var sets = folder.Load(out _);
                Assert.That(Titles(sets), Is.EqualTo(new[] { "Good" }));
            }

            // Held archive loads on next scan; broken archive is remembered as unreadable and skipped.
            var recovered = folder.Load(out var read);
            Assert.That(Titles(recovered), Is.EqualTo(new[] { "Good", "Held" }));
            Assert.That(read, Is.EqualTo(new[] { held }));

            // Removing the broken archive cleans up its unreadable row.
            File.Delete(broken);
            folder.Load(out _);
            Assert.That(folder.Query<long>("SELECT COUNT(*) FROM map_sets WHERE state = 2"), Is.Zero);
            Assert.That(File.Exists(good), Is.True);
        }

        [Test]
        public void AwayArchiveOnlyExternalFolderIsReportedAndNotWhole()
        {
            WriteRtm(folder.External, "only.rtm", "Only Archive");
            using var database = OpenRtDatabase.Open(folder.Root);
            using var library = new SongLibrary(folder.Root, new LibraryStore(database));

            Assert.That(Titles(library.Load()), Is.EqualTo(new[] { "Only Archive" }));
            Assert.That((library.IsAway(folder.External), library.LastScanWhole), Is.EqualTo((false, true)));

            string moved = folder.External + "-unplugged";
            Directory.Move(folder.External, moved);
            Directory.CreateDirectory(folder.External);

            Assert.That(library.Load(), Is.Empty);
            Assert.That((library.IsAway(folder.External), library.LastScanWhole), Is.EqualTo((true, false)));

            Directory.Delete(folder.External);
            Directory.Move(moved, folder.External);
            Assert.That(Titles(library.Load()), Is.EqualTo(new[] { "Only Archive" }));
            Assert.That((library.IsAway(folder.External), library.LastScanWhole), Is.EqualTo((false, true)));
        }

        [Test]
        public void SymlinkedArchivesDeduplicateDetectTargetChangesAndIgnoreBrokenLinks()
        {
            string outside = Path.Combine(folder.Root, "outside");
            string realOutside = WriteRtm(outside, "remote.rtm", "Remote V1", mapsetId: "remote-1");
            string realInside = WriteOsz(Path.Combine(folder.External, "z-real"), "inside.osz", "Inside", mapsetId: "inside-1");

            // Two links to the same external file -> listed once.
            string linkFirst = Path.Combine(folder.External, "a-first.rtm");
            string linkSecond = Path.Combine(folder.External, "b-second.rtm");
            LinkFile(linkFirst, realOutside);
            LinkFile(linkSecond, realOutside);

            // File link pointing to a real file already inside external -> real path wins.
            string linkToInside = Path.Combine(folder.External, "a-link-inside.osz");
            LinkFile(linkToInside, realInside);

            // Directory link pointing to z-real -> archive inside is not listed twice.
            LinkDirectory(Path.Combine(folder.External, "a-dir-link"), Path.GetDirectoryName(realInside)!);

            // Broken/dangling and circular file links -> skipped cleanly.
            LinkFile(Path.Combine(folder.External, "dangling.rtm"), Path.Combine(outside, "missing.rtm"));
            string loopLink = Path.Combine(folder.External, "loop.osz");
            LinkFile(loopLink, loopLink);

            // Dot-prefixed directories and files -> ignored.
            WriteRtm(Path.Combine(folder.External, ".downloads"), "partial.rtm", "Partial Download");
            WriteOsz(folder.External, "._mac-resource.osz", "Mac Resource");

            var walked = ExternalFolderChartSource.WalkSongs(folder.External, ChartImporterRegistry.Default, skipped: null).ToList();
            Assert.That(walked, Is.EqualTo(new[] { realInside, linkFirst }));

            var first = folder.Load(out var firstRead);
            Assert.That(Titles(first), Is.EqualTo(new[] { "Inside", "Remote V1" }));
            Assert.That(firstRead, Is.EquivalentTo(new[] { realInside, linkFirst }));

            // Modifying the symlink target causes the symlinked entry to be re-read.
            WriteRtm(outside, "remote.rtm", "Remote V2", mapsetId: "remote-1", firstNote: 2500);
            File.SetLastWriteTimeUtc(realOutside, File.GetLastWriteTimeUtc(realOutside).AddMinutes(1));
            var updated = folder.Load(out var secondRead);
            Assert.That(secondRead, Is.EqualTo(new[] { linkFirst }));
            Assert.That(Titles(updated), Is.EqualTo(new[] { "Inside", "Remote V2" }));
        }

        [Test]
        public void SymlinkedArchiveReextractsMediaAndReconvertsWhenTargetChanges()
        {
            string outside = Path.Combine(folder.Root, "outside");
            string realTarget = WriteRtm(
                outside, "target.rtm", "Linked Media V1", mapsetId: "linked-media-1",
                firstNote: 1000, audioContent: "audio-v1", bgContent: "bg-v1");
            string link = Path.Combine(folder.External, "linked.rtm");
            LinkFile(link, realTarget);

            var first = folder.Load(out _);
            var set = first.Single();
            string mediaDir = ChartLibrary.MediaDirectory(folder.Root);
            RtmParser.ExtractMedia(set, mediaDir);

            Assert.That(File.ReadAllText(set.AudioFilePath!), Is.EqualTo("audio-v1"));
            Assert.That(File.ReadAllText(set.BackgroundFilePath!), Is.EqualTo("bg-v1"));

            using (var database = OpenRtDatabase.Open(folder.Root))
            using (var worker = new OrtmConversionWorker(folder.Root, new LibraryStore(database)))
            {
                worker.Start(first);
                HangGuard.Until(() => !worker.Busy, "first symlinked rtm conversion to finish");
                Assert.That(worker.Converted, Is.EqualTo(1));
            }

            var cached = folder.Load(out var cachedRead);
            Assert.That(cachedRead, Is.Empty);
            using (var database = OpenRtDatabase.Open(folder.Root))
            using (var worker = new OrtmConversionWorker(folder.Root, new LibraryStore(database)))
            {
                worker.Start(cached);
                HangGuard.Until(() => !worker.Busy, "unchanged symlinked rtm conversion check to finish");
                Assert.That(worker.Converted, Is.EqualTo(0));
            }

            // Replace the symlink target without touching the symlink itself.
            WriteRtm(
                outside, "target.rtm", "Linked Media V2", mapsetId: "linked-media-1",
                firstNote: 2200, audioContent: "audio-v2-updated", bgContent: "bg-v2-updated");
            File.SetLastWriteTimeUtc(realTarget, File.GetLastWriteTimeUtc(realTarget).AddMinutes(1));

            RtmParser.ExtractMedia(set, mediaDir);
            Assert.That(File.ReadAllText(set.AudioFilePath!), Is.EqualTo("audio-v2-updated"));
            Assert.That(File.ReadAllText(set.BackgroundFilePath!), Is.EqualTo("bg-v2-updated"));

            var updated = folder.Load(out var updatedRead);
            Assert.That(updatedRead, Is.EqualTo(new[] { link }));
            using (var database = OpenRtDatabase.Open(folder.Root))
            using (var worker = new OrtmConversionWorker(folder.Root, new LibraryStore(database)))
            {
                worker.Start(updated);
                HangGuard.Until(() => !worker.Busy, "updated symlinked rtm reconversion to finish");
                Assert.That(worker.Converted, Is.EqualTo(1));
            }
        }

        [Test]
        public void RatingCacheRetainsAndInvalidatesSymlinkedArchivesByTargetMetadata()
        {
            string outside = Path.Combine(folder.Root, "outside");
            string realRtm = WriteRtm(outside, "target.rtm", "Rated Rtm V1", mapsetId: "rated-rtm-1", firstNote: 1000);
            string realOsz = WriteOsz(outside, "target.osz", "Rated Osz V1", mapsetId: "rated-osz-1", firstNote: 1100);
            string linkRtm = Path.Combine(folder.External, "link-rtm.rtm");
            string linkOsz = Path.Combine(folder.External, "link-osz.osz");
            LinkFile(linkRtm, realRtm);
            LinkFile(linkOsz, realOsz);

            var first = folder.Load(out var firstRead);
            Assert.That(firstRead, Is.EquivalentTo(new[] { linkRtm, linkOsz }));

            int initialCalls = 0;
            using (var database = OpenRtDatabase.Open(folder.Root))
            using (var cache = new RatingCache(
                new RatingStore(database),
                workers: 1,
                rater: d => { Interlocked.Increment(ref initialCalls); return RatingCache.Rate(d); }))
            {
                cache.Start(first);
                HangGuard.Until(() => !cache.Busy, "initial rating of symlinked archives to finish");

                Assert.That(initialCalls, Is.EqualTo(2));
                var rtmTargetV1 = new FileInfo(realRtm);
                var rtmDiff = first.Single(s => s.ArchivePath == linkRtm).Difficulties.Single();
                var oszDiff = first.Single(s => s.ArchivePath == linkOsz).Difficulties.Single();
                Assert.That(cache.TryGet(rtmDiff, out var rtmRatings), Is.True);
                Assert.That(cache.TryGet(oszDiff, out _), Is.True);
                Assert.That((rtmRatings.Length, rtmRatings.WriteTicks),
                    Is.EqualTo((rtmTargetV1.Length, rtmTargetV1.LastWriteTimeUtc.Ticks)));
            }

            // Cached reload must retain both ratings without re-rating.
            var cached = folder.Load(out var cachedRead);
            Assert.That(cachedRead, Is.Empty);
            int reloadCalls = 0;
            using (var database = OpenRtDatabase.Open(folder.Root))
            using (var cache = new RatingCache(
                new RatingStore(database),
                workers: 1,
                rater: d => { Interlocked.Increment(ref reloadCalls); return RatingCache.Rate(d); }))
            {
                cache.Start(cached);
                HangGuard.Until(() => !cache.Busy, "cached reload rating check to finish");

                Assert.That(reloadCalls, Is.EqualTo(0));
                foreach (var set in cached)
                    Assert.That(cache.TryGet(set.Difficulties.Single(), out _), Is.True, set.Meta.SongName);
            }

            // Updating the symlink targets invalidates the cached ratings and triggers re-rating.
            WriteRtm(outside, "target.rtm", "Rated Rtm V2", mapsetId: "rated-rtm-1", firstNote: 2400, audioContent: "audio-longer-v2");
            File.SetLastWriteTimeUtc(realRtm, File.GetLastWriteTimeUtc(realRtm).AddMinutes(1));
            WriteOsz(outside, "target.osz", "Rated Osz V2", mapsetId: "rated-osz-1", firstNote: 2500);
            File.SetLastWriteTimeUtc(realOsz, File.GetLastWriteTimeUtc(realOsz).AddMinutes(1));

            var updated = folder.Load(out var updatedRead);
            Assert.That(updatedRead, Is.EquivalentTo(new[] { linkRtm, linkOsz }));
            int updatedCalls = 0;
            using (var database = OpenRtDatabase.Open(folder.Root))
            using (var cache = new RatingCache(
                new RatingStore(database),
                workers: 1,
                rater: d => { Interlocked.Increment(ref updatedCalls); return RatingCache.Rate(d); }))
            {
                cache.Start(updated);
                HangGuard.Until(() => !cache.Busy, "re-rating after symlink target update to finish");

                Assert.That(updatedCalls, Is.EqualTo(2));
                var rtmTargetV2 = new FileInfo(realRtm);
                var rtmDiff = updated.Single(s => s.ArchivePath == linkRtm).Difficulties.Single();
                Assert.That(cache.TryGet(rtmDiff, out var updatedRtmRatings), Is.True);
                Assert.That((updatedRtmRatings.Length, updatedRtmRatings.WriteTicks),
                    Is.EqualTo((rtmTargetV2.Length, rtmTargetV2.LastWriteTimeUtc.Ticks)));
            }
        }

        [Test]
        public void SwitchingPathBetweenFolderAndArchiveInvalidatesCache()
        {
            string path = Path.Combine(folder.External, "morph.rtm");

            using (var database = OpenRtDatabase.Open(folder.Root))
            {
                var read = new List<string>();
                using var library = new SongLibrary(folder.Root, new LibraryStore(database)) { Reading = read.Add };

                // Start as an unpacked folder named *.rtm.
                folder.OsuFolder("morph.rtm", "Folder Phase");
                var asFolder = library.Load();
                Assert.That(read, Is.EqualTo(new[] { path }));
                Assert.That(Titles(asFolder), Is.EqualTo(new[] { "Folder Phase" }));
                Assert.That(asFolder.Single().ArchivePath, Is.Null);
                Assert.That(asFolder.Single().SourceKind, Is.EqualTo(ExternalFolderChartSource.ExternalSourceKind));

                // Replace the folder with an archive file at the exact same path on the same SongLibrary instance.
                Directory.Delete(path, recursive: true);
                WriteRtm(folder.External, "morph.rtm", "Archive Phase", mapsetId: "morph-archive");
                read.Clear();
                var asArchive = library.Load();
                Assert.That(read, Is.EqualTo(new[] { path }));
                Assert.That(Titles(asArchive), Is.EqualTo(new[] { "Archive Phase" }));
                Assert.That(asArchive.Single().ArchivePath, Is.EqualTo(path));
                Assert.That(asArchive.Single().SourceKind, Is.EqualTo(0));
            }

            // Reopening the library reuses the cached archive entry without re-reading.
            var cachedArchive = folder.Load(out var cachedArchiveRead);
            Assert.That(cachedArchiveRead, Is.Empty);
            Assert.That(Titles(cachedArchive), Is.EqualTo(new[] { "Archive Phase" }));
            Assert.That(cachedArchive.Single().ArchivePath, Is.EqualTo(path));

            // Replace the archive file back with a folder of the same name across a reopened SongLibrary instance.
            File.Delete(path);
            folder.OsuFolder("morph.rtm", "Folder Again");
            var backToFolder = folder.Load(out var folderRead);
            Assert.That(folderRead, Is.EqualTo(new[] { path }));
            Assert.That(Titles(backToFolder), Is.EqualTo(new[] { "Folder Again" }));
            Assert.That(backToFolder.Single().ArchivePath, Is.Null);
            Assert.That(backToFolder.Single().SourceKind, Is.EqualTo(ExternalFolderChartSource.ExternalSourceKind));

            // Reopening again reuses the cached folder entry.
            var cachedFolder = folder.Load(out var cachedFolderRead);
            Assert.That(cachedFolderRead, Is.Empty);
            Assert.That(Titles(cachedFolder), Is.EqualTo(new[] { "Folder Again" }));
            Assert.That(cachedFolder.Single().ArchivePath, Is.Null);
        }
    }
}
