using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;

namespace OpenRT.Tests
{
    [TestFixture]
    public class ChartLibraryTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-library-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(root, "Beatmaps"));
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }

        private const string Notes = @"
            { 'key': 'a', 'time': 1000, 'type': 'tap' },
            { 'key': 's', 'startTime': 2000, 'endTime': 2600, 'type': 'hold' },
            { 'key': 'd', 'time': 3000, 'type': 'catch' }";

        private static string Meta(string mapsetId, string title) =>
            "{ 'mapsetId': '" + mapsetId + "', 'songName': '" + title + "', 'audioFile': 'audio.mp3', 'backgroundFiles': ['bg.jpg'], " +
            "'timingPoints': [ { 'time': 0.5, 'bpm': 120 } ], 'difficulties': [ { 'name': 'Hard', 'filename': 'song-Hard.rtm.json' } ] }";

        private static string Difficulty() =>
            "{ 'name': 'Hard', 'overallDifficulty': 7, 'starRating': 4.5, 'notes': [" + Notes + "], " +
            "'typingSections': [ { 'text': 'hello', 'startTime': 3500, 'endTime': 4200 } ] }";

        private string WriteArchive(string folder, string fileName, string mapsetId, string title)
        {
            string path = Path.Combine(folder, fileName);
            Directory.CreateDirectory(folder);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            void Entry(string name, string content)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(content);
            }
            Entry("meta.json", Meta(mapsetId, title));
            Entry("song-Hard.rtm.json", Difficulty());
            Entry("audio.mp3", "not really audio");
            Entry("bg.jpg", "not really an image");
            return path;
        }

        [Test]
        public void AnArchiveIsSummarisedWithoutKeepingItsNotes()
        {
            var set = RtmParser.ReadArchive(WriteArchive(root, "x-Song.rtm", "x", "Song"))!;
            var diff = set.Difficulties.Single();

            Assert.That(set.SetKey, Is.EqualTo("x"));
            Assert.That(set.AudioEntryName, Is.EqualTo("audio.mp3"));
            Assert.That(set.BackgroundEntryName, Is.EqualTo("bg.jpg"));
            Assert.That(diff.IsLoaded, Is.False);
            Assert.That(diff.Notes, Is.Empty);
            Assert.That((diff.Notes.Capacity, diff.TypingSections.Capacity), Is.EqualTo((0, 0)), "no room is kept for them");
            Assert.That((diff.NoteCount, diff.TapCount, diff.HoldCount, diff.CatchCount, diff.TypingSectionCount), Is.EqualTo((3, 1, 1, 1, 1)));
            Assert.That(diff.Length, Is.EqualTo(ChartTime.FromMilliseconds(4200)), "the typing section ends last");
        }

        [Test]
        public void ThumbnailsUnpackOnlyTheBackgroundImages()
        {
            var set = RtmParser.ReadArchive(WriteArchive(root, "x-Song.rtm", "x", "Song"))!;
            string media = Path.Combine(root, "Cache", "Media");

            RtmParser.ExtractBackgrounds(set, media);

            Assert.That(set.BackgroundFilePath, Is.Not.Null);
            Assert.That(File.ReadAllText(set.BackgroundFilePath!), Is.EqualTo("not really an image"));
            Assert.That(set.Difficulties.Single().BackgroundFilePath, Is.EqualTo(set.BackgroundFilePath), "a difficulty without its own art uses the set's");
            Assert.That(set.AudioFilePath, Is.Null, "the audio stays in the archive until the set is selected");
            Assert.That(Directory.GetFiles(Path.GetDirectoryName(set.BackgroundFilePath!)!, "audio.mp3"), Is.Empty);
        }

        [Test]
        public void SelectingADifficultyLoadsItsNotesAndTimingPoints()
        {
            var set = RtmParser.ReadArchive(WriteArchive(root, "x-Song.rtm", "x", "Song"))!;
            var diff = set.Difficulties.Single();

            Assert.That(RtmParser.LoadDifficulty(diff), Is.True);

            Assert.That(diff.IsLoaded, Is.True);
            Assert.That(diff.Notes.Select(n => n.Key), Is.EqualTo(new[] { "a", "s", "d" }));
            Assert.That(diff.TypingSections.Single().Text, Is.EqualTo("hello"));
            Assert.That(diff.TimingPoints.Single().Time, Is.EqualTo(ChartTime.FromMilliseconds(500)));
        }

        [Test]
        public void MediaIsUnpackedOnceIntoTheSetsCacheFolder()
        {
            var set = RtmParser.ReadArchive(WriteArchive(root, "x-Song.rtm", "x", "Song"))!;
            string media = Path.Combine(root, "Cache", "Media");

            RtmParser.ExtractMedia(set, media);
            Assert.That(set.AudioFilePath, Is.EqualTo(Path.Combine(media, "x", "audio.mp3")));
            Assert.That(File.ReadAllText(set.AudioFilePath!), Is.EqualTo("not really audio"));
            Assert.That(set.Difficulties.Single().BackgroundFilePath, Is.EqualTo(Path.Combine(media, "x", "bg.jpg")));

            File.WriteAllText(set.AudioFilePath!, "edited");
            RtmParser.ExtractMedia(set, media);
            Assert.That(File.ReadAllText(set.AudioFilePath!), Is.EqualTo("edited"), "an unchanged archive is not unpacked again");
        }

        [Test]
        public void TheIndexIsReusedUntilAnArchiveChanges()
        {
            string archive = WriteArchive(Path.Combine(root, "Beatmaps"), "x-Song.rtm", "x", "Song");
            ChartLibrary.LoadAll(root);
            string indexPath = ChartLibrary.IndexPath(root);
            Assert.That(File.Exists(indexPath), Is.True);

            // Rename the song inside the index only: a reused entry shows the index's title.
            var index = ChartIndex.Load(indexPath);
            index.Entries.Values.Single().Meta.SongName = "From the index";
            index.Save(indexPath);
            Assert.That(ChartLibrary.LoadAll(root).Single().Meta.SongName, Is.EqualTo("From the index"));

            File.SetLastWriteTimeUtc(archive, File.GetLastWriteTimeUtc(archive).AddMinutes(1));
            Assert.That(ChartLibrary.LoadAll(root).Single().Meta.SongName, Is.EqualTo("Song"), "a changed archive is read again");
        }

        [Test]
        public void AnIndexFromAnotherVersionIsRebuilt()
        {
            WriteArchive(Path.Combine(root, "Beatmaps"), "x-Song.rtm", "x", "Song");
            Directory.CreateDirectory(Path.Combine(root, "Cache"));
            File.WriteAllText(ChartLibrary.IndexPath(root), "{ 'version': 999, 'entries': { } }");

            Assert.That(ChartLibrary.LoadAll(root).Single().Meta.SongName, Is.EqualTo("Song"));
            Assert.That(ChartIndex.Load(ChartLibrary.IndexPath(root)).Version, Is.EqualTo(ChartIndex.CurrentVersion));
        }

        [Test]
        public void FoldersInLibraryJsonAreReadAndDuplicateSetsKeepTheNewestCopy()
        {
            string collection = Path.Combine(root, "elsewhere", "songs");
            string older = WriteArchive(Path.Combine(root, "Beatmaps"), "dup-Old.rtm", "dup", "Old copy");
            string newer = WriteArchive(collection, "dup-New.rtm", "dup", "New copy");
            WriteArchive(collection, "other-Song.rtm", "other", "Other");
            File.SetLastWriteTimeUtc(older, DateTime.UtcNow.AddDays(-2));
            File.SetLastWriteTimeUtc(newer, DateTime.UtcNow.AddDays(-1));
            File.WriteAllText(Path.Combine(root, ChartLibrary.SettingsFileName), "{ 'chartFolders': [ 'elsewhere/songs' ] }");

            var sets = ChartLibrary.LoadAll(root);

            Assert.That(sets.Select(s => s.Meta.SongName), Is.EqualTo(new[] { "New copy", "Other" }));
        }

        [Test]
        public void ABrokenLibraryJsonStillLoadsTheBeatmapsFolder()
        {
            WriteArchive(Path.Combine(root, "Beatmaps"), "x-Song.rtm", "x", "Song");
            File.WriteAllText(Path.Combine(root, ChartLibrary.SettingsFileName), "{ not json");

            Assert.That(ChartLibrary.LoadAll(root).Single().Meta.SongName, Is.EqualTo("Song"));
        }

        [Test]
        public void ProgressIsReportedUpToTheTotal()
        {
            for (int i = 0; i < 3; i++) WriteArchive(Path.Combine(root, "Beatmaps"), $"s{i}-Song.rtm", $"s{i}", $"Song {i}");
            (int Done, int Total) last = default;

            ChartLibrary.LoadAll(root, new SynchronousProgress(p => last = p));

            Assert.That(last, Is.EqualTo((3, 3)));
        }

        private sealed class SynchronousProgress : IProgress<(int Done, int Total)>
        {
            private readonly Action<(int, int)> report;
            public SynchronousProgress(Action<(int, int)> report) => this.report = report;
            public void Report((int Done, int Total) value) => report(value);
        }
    }
}
