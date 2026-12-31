using System.IO.Compression;
using System.Text;
using Microsoft.Data.Sqlite;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Beatmaps.Filtering;
using OpenRT.Formats;
using OpenRT.Graphics;
using OpenRT.Library;
using OpenRT.Library.OsuLazer;
using OpenRT.Rating;
using OpenRT.Storage;
using OpenRT.Tests.Library;
using OpenRT.UI.Kit;

namespace OpenRT.Tests.OsuLazer
{
    /// <summary>
    /// A song of an osu!lazer library, which has neither a folder nor an archive, is opened, remembered, rated and played from
    /// osu!'s files, and is the same song as a copy elsewhere.
    /// </summary>
    [TestFixture]
    public class LazerSongTests
    {
        private static readonly byte[] Music = KeySoundTestKit.Wave(new short[KeySoundTestKit.Rate]);
        private static readonly byte[] Kick = KeySoundTestKit.Wave([1, 2, 3, 4]);
        private static readonly byte[] Picture = TestImages.Png(new RgbaImage(8, 8));

        private LazerTestLibrary library = null!;
        private DirectoryInfo data = null!;

        [SetUp]
        public void SetUp()
        {
            library = new LazerTestLibrary();
            data = Directory.CreateTempSubdirectory("openrt-lazer-data-");
        }

        [TearDown]
        public void TearDown()
        {
            SqliteConnection.ClearAllPools();
            library.Dispose();
            WindowsFileLock.Retry(() => data.Delete(recursive: true));
        }

        private static (string Name, byte[] Content)[] Files(int? online = null) =>
        [
            ("Artist - Song (Mapper) [Hard].osu", LazerTestLibrary.Chart("Song", "Hard", online: online, sound: "kick.wav")),
            ("Artist - Song (Mapper) [Easy].osu", LazerTestLibrary.Chart("Song", "Easy", 1200, online: online)),
            ("Artist - Song (Mapper) [Circles].osu", LazerTestLibrary.Chart("Song", "Circles", mode: 0, online: online)),
            ("audio.wav", Music), ("bg.png", Picture), ("Kick.WAV", Kick)
        ];

        private LazerSongFiles Stored(params (string Name, byte[] Content)[] files) =>
            new(library.Folder, LazerTestLibrary.AsRead(library.Store(1, files)));

        private BeatmapSet Song(params (string Name, byte[] Content)[] files) =>
            ExternalFolderChartSource.LoadStored(Stored(files), loadNotes: false)!;

        private string Folder((string Name, byte[] Content)[] files)
        {
            string folder = Path.Combine(data.FullName, Guid.NewGuid().ToString("N"));
            foreach (var (name, content) in files)
            {
                string path = Path.Combine(folder, name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, content);
            }
            return folder;
        }

        private static string Notes(BeatmapDifficulty chart)
        {
            var read = RtmParser.ReadDetached(chart)!;
            return $"{read.Name}|{read.ChartHash}|{read.RatingHash}|{read.FirstTicks}|{read.KeyCount}|{read.OverallDifficulty}|{read.EntryName}\n"
                + string.Join('\n', read.Notes.Select(n => $"{n.StartTime.Ticks} {n.EndTime?.Ticks} {n.Column}")) + "\n"
                + string.Join('\n', read.ScrollVelocities.Select(v => $"{v}"));
        }

        [TestCase(null)]
        [TestCase(4711)]
        public void ASongHasTheNotesAndTheIdentityOfItsCopiesElsewhere(int? online)
        {
            var files = Files(online);
            var song = Song(files);
            var folder = ExternalFolderChartSource.LoadFolder(Folder(files), mountRoot: null, loadNotes: false, ChartImporterRegistry.Default)!;
            string archive = Path.Combine(data.FullName, "copy.osz");
            ZipFile.CreateFromDirectory(folder.FolderPath, archive);
            var packed = RtmParser.ReadArchive(archive)!;

            Assert.That(song.Difficulties.Select(d => d.Name), Is.EquivalentTo(new[] { "Hard", "Easy" }), "only the charts of osu!mania");
            Assert.That(song.Difficulties.Select(d => d.IsLoaded), Has.None.True);
            Assert.That(song.Difficulties.Select(Notes), Is.EqualTo(folder.Difficulties.Select(Notes)));
            Assert.That(song.Difficulties.Select(d => d.ChartHash).Order(), Is.EqualTo(packed.Difficulties.Select(d => d.ChartHash).Order()));
            Assert.That(song.Difficulties.Select(d => d.ChartHash), Has.All.Not.Empty);
            Assert.That(song.Meta.SongName, Is.EqualTo("Song"));
            if (online != null) Assert.That(new[] { song.SetKey, folder.SetKey, packed.SetKey }, Has.All.EqualTo("4711"));
            else Assert.That(song.SetKey, Is.EqualTo($"osu-lazer-{LazerTestLibrary.IdOf(1):N}"));
        }

        [Test]
        public void ASongIsRememberedWithAllThatOpensIt()
        {
            var song = Song(Files());
            var entry = ChartIndexEntry.FromFolder(song);
            entry.WriteTicks = song.StoredFiles!.AddedUtc.Ticks;
            entry.Stamp = "mark";
            var remembered = Reopened(song.Place, entry);
            var restored = remembered.ToSet(song.Place);

            Assert.That(remembered.State, Is.EqualTo(StoredSongState.Here));
            Assert.That(remembered.Stamp, Is.EqualTo("mark"));
            Assert.That(File.Exists(library.Database), Is.False, "osu!'s database is not there, and nothing asks for it");
            Assert.That(TestLibraryFolder.Describe(restored), Is.EqualTo(TestLibraryFolder.Describe(song)));
            Assert.That(restored.StoredFiles!.List(), Is.EqualTo(song.StoredFiles.List()));
            Assert.That(restored.Difficulties.Select(Notes), Is.EqualTo(song.Difficulties.Select(Notes)));
            Assert.That(File.ReadAllBytes(restored.AudioFilePath!), Is.EqualTo(Music));
            Assert.That(File.ReadAllBytes(restored.BackgroundFilePath!), Is.EqualTo(Picture));
            Assert.That(new DateAddedProvider().Get(restored), Is.EqualTo(LazerTestLibrary.Added.UtcDateTime));
        }

        private ChartIndexEntry Reopened(string place, ChartIndexEntry entry)
        {
            using (var database = OpenRtDatabase.Open(data.FullName))
                new LibraryStore(database).ApplyChanges(new Dictionary<string, ChartIndexEntry> { [place] = entry }, []);
            using var again = OpenRtDatabase.Open(data.FullName);
            return new LibraryStore(again).LoadEntries()[place];
        }

        [TestCase("UPDATE map_sets SET stored_files = NULL;")]
        [TestCase("UPDATE map_sets SET stored_files = x'';")]
        [TestCase("UPDATE map_sets SET stored_files = x'0500616263';")]
        [TestCase("UPDATE map_sets SET stored_files = substr(stored_files, 1, length(stored_files) - 1);")]
        [TestCase("UPDATE map_sets SET write_ticks = -1;")]
        [TestCase("UPDATE map_sets SET source_path = 'nowhere';")]
        public void ASongWhoseStoredFilesAreDamagedIsReadAgain(string damage)
        {
            var song = Song(Files());
            var entry = ChartIndexEntry.FromFolder(song);
            entry.WriteTicks = song.StoredFiles!.AddedUtc.Ticks;
            entry.Stamp = "mark";
            using var database = OpenRtDatabase.Open(data.FullName);
            var store = new LibraryStore(database);
            store.ApplyChanges(new Dictionary<string, ChartIndexEntry> { [song.Place] = entry }, []);
            using (var connection = database.CreateConnection())
            {
                using var command = connection.CreateCommand();
                command.CommandText = damage;
                command.ExecuteNonQuery();
            }

            var damaged = store.LoadEntries().Values.Single();

            Assert.That(damaged.State, Is.EqualTo(StoredSongState.Unreadable));
            Assert.That(damaged.Stamp, Is.Empty, "or it would count as read");
            Assert.That(damaged.SetKey, Is.EqualTo(song.SetKey), "it is not taken for a song that has gone");
        }

        [Test]
        public void MusicPicturesAndKeySoundsOpenFromFilesWithoutAnEnding()
        {
            var song = Song(Files());

            Assert.That(Path.GetExtension(song.AudioFilePath), Is.Empty);
            Assert.That(ArtImageLoader.Load(song.BackgroundFilePath!, 4, 4), Is.Not.Null);
            using (var sounds = new ChartSoundFiles(song))
            {
                Assert.That(sounds.Read(new ChartSound(0, "kick.wav")), Is.EqualTo(Kick));
                Assert.That(sounds.Read(new ChartSound(0, "kick.ogg")), Is.EqualTo(Kick), "another ending is found as in a folder");
                Assert.That(sounds.Read(new ChartSound(0, "other.wav")), Is.Null);
            }
            using AudioManager audio = KeySoundTestKit.OpenAudio();
            using var music = audio.LoadMusic(song);
            Assert.That(music, Is.Not.Null);
            Assert.That(music!.Length, Is.EqualTo(1000).Within(1));
        }

        [Test]
        public void FilesAreFoundByTheNamesTheSongGivesThem()
        {
            byte[] first = [1], second = [2], third = [3], fourth = [4];
            // One sign, and the same sign as a letter and a mark.
            const string Composed = "caf\u00e9.wav", Decomposed = "cafe\u0301.wav";
            var stored = Stored(("Hit.wav", first), ("hit.wav", second), ("sb/deep folder/loop 1.wav", third), (Composed, first), (Decomposed, second),
                ("twice.wav", third), ("twice.wav", fourth), ("\u591c\u660e\u3051 [x] #1%.wav", fourth));
            using ISongFiles files = stored.Open();

            byte[]? Read(string name) => files.Find(name)?.ReadAll(long.MaxValue);

            Assert.That(files.Names, Has.Count.EqualTo(6), "a name stands in the list once, and one in a folder does not, as for a song folder");
            Assert.That(Read("Hit.wav"), Is.EqualTo(first));
            Assert.That(Read("hit.wav"), Is.EqualTo(second));
            Assert.That(Read("HIT.WAV"), Is.EqualTo(first).Or.EqualTo(second));
            Assert.That(Read("sb/deep folder/loop 1.wav"), Is.EqualTo(third));
            Assert.That(Read(@"SB\Deep Folder\Loop 1.wav"), Is.EqualTo(third));
            Assert.That(Read(Composed), Is.EqualTo(first));
            Assert.That(Read(Decomposed), Is.EqualTo(second));
            Assert.That(Read("twice.wav"), Is.EqualTo(third));
            Assert.That(Read("\u591c\u660e\u3051 [x] #1%.wav"), Is.EqualTo(fourth));
            Assert.That(Read("../Hit.wav"), Is.Null);
            Assert.That(Read(""), Is.Null);
        }

        [Test]
        public void ASongWithAMissingChartKeepsTheOthers()
        {
            var stored = Stored(Files());
            string lost = stored.PathOf("Artist - Song (Mapper) [Easy].osu")!;
            File.Delete(lost);

            var song = ExternalFolderChartSource.LoadStored(stored, loadNotes: false)!;

            Assert.That(song.Difficulties.Select(d => d.Name), Is.EqualTo(new[] { "Hard" }));
        }

        [Test]
        public void AChartInAFolderInsideTheSongIsNoDifficulty()
        {
            var files = Files();
            var stored = Stored([.. files, ("backup/old.osu", LazerTestLibrary.Chart("Song", "Old", 1500))]);

            var song = ExternalFolderChartSource.LoadStored(stored, loadNotes: false)!;

            Assert.That(song.Difficulties.Select(d => d.Name), Is.EquivalentTo(new[] { "Hard", "Easy" }));
            Assert.That(stored.ChartPaths(), Is.EqualTo(Stored(files).ChartPaths()), "nor do the ratings follow it");
        }

        [Test]
        public void ASongWithoutItsFilesCannotBeReadAndNothingIsThrown()
        {
            var song = Song(Files());
            Directory.Delete(Path.Combine(library.Folder, "files"), recursive: true);

            Assert.That(RtmParser.ReadDetached(song.Difficulties[0]), Is.Null);
            Assert.That(ExternalFolderChartSource.LoadStored(song.StoredFiles!, loadNotes: false), Is.Null);
            using var sounds = new ChartSoundFiles(song);
            Assert.That(() => sounds.Read(new ChartSound(0, "kick.wav")), Throws.InstanceOf<IOException>().Or.Null);
        }

        [Test]
        public void AChartThatCouldNotBeRatedIsRatedOnceItsFileIsBack()
        {
            var song = Song(Files());
            song.Difficulties.RemoveRange(1, song.Difficulties.Count - 1);
            string files = Path.Combine(library.Folder, "files"), away = Path.Combine(library.Folder, "away");
            using var cache = new RatingCache(Path.Combine(data.FullName, "ratings.json"), workers: 1, persist: false);

            void Rate()
            {
                cache.Start([song]);
                HangGuard.Until(() => !cache.Busy, "the song to be rated");
            }

            Directory.Move(files, away);
            Rate();
            Assert.That(cache.TryGet(song.Difficulties[0], out var ratings) && !ratings.Failed, Is.False);

            Directory.Move(away, files);
            Rate();
            Assert.That(cache.TryGet(song.Difficulties[0], out ratings) && !ratings.Failed, Is.True);
            int computed = cache.Computed;
            Rate();
            Assert.That(cache.Computed, Is.EqualTo(computed), "the files are the same, so nothing is rated again");
        }

        [Test]
        public void NothingInTheFolderOfOsuChanges()
        {
            library.Save(library.Store(1, Files()));
            string[] before = LazerReaderTests.State(library.Folder);
            var song = Song(Files());
            using (var database = OpenRtDatabase.Open(data.FullName))
            using (var worker = new OrtmConversionWorker(data.FullName, new LibraryStore(database)))
            {
                worker.Start([song]);
                Assert.That(worker.Pending, Is.Zero, "a song of osu! is not converted");
                RtmParser.ExtractMedia(song, Path.Combine(data.FullName, "media"));
                RtmParser.ExtractBackgrounds(song, Path.Combine(data.FullName, "media"));
                foreach (var chart in song.Difficulties) Notes(chart);
                using var sounds = new ChartSoundFiles(song);
                sounds.Read(new ChartSound(0, "kick.wav"));
                // Another program can replace and delete a file that is open here.
                using var open = SongFiles.OpenShared(song.AudioFilePath!);
                using var other = new FileStream(song.AudioFilePath!, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
            }

            Assert.That(LazerReaderTests.State(library.Folder), Is.EqualTo(before));
            Assert.That(song.AudioFilePath, Does.StartWith(library.Folder), "the music is played from where it lies");
        }
    }
}
