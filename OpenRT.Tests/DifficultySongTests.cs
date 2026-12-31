using Microsoft.Data.Sqlite;
using OpenRT.Beatmaps;
using OpenRT.Beatmaps.Filtering;
using OpenRT.Storage;

namespace OpenRT.Tests
{
    /// <summary>A set whose difficulties have songs of their own, in the library, the search and the music list.</summary>
    [TestFixture]
    public class DifficultySongTests
    {
        private static readonly string HashA = new('a', 64);
        private static readonly string HashB = new('b', 64);
        private static readonly string HashC = new('c', 64);

        private string root = null!;

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-own-song-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }

        // Two difficulties of the set's song and one of a song of its own.
        private BeatmapSet Pack(string? otherAudio = "songs/two.wav")
        {
            var first = SearchTestData.Diff("Easy", lengthMs: 60000);
            var again = SearchTestData.Diff("Hard", lengthMs: 70000);
            var other = SearchTestData.Diff("Other", lengthMs: 30000);
            first.ChartHash = HashA;
            again.ChartHash = HashB;
            other.ChartHash = HashC;
            var set = SearchTestData.Set("First Song", "First Artist", bpm: 120, key: "pack", difficulties: new[] { first, again, other });
            set.FolderPath = root;
            set.AudioFilePath = Path.Combine(root, "one.wav");
            other.Song = new DifficultySong
            {
                AudioName = otherAudio,
                AudioPath = otherAudio == null ? null : Path.Combine(root, "songs", "two.wav"),
                PreviewTime = TimeSpan.FromMilliseconds(2500),
                Title = "Second Song",
                Artist = "Second Artist",
                Bpm = 200
            };
            return set;
        }

        [Test]
        public void TheLibraryRemembersADifficultysOwnSongAndNothingForTheOthers()
        {
            var set = Pack();
            var entry = ChartIndexEntry.FromFolder(set);
            using var database = OpenRtDatabase.Open(root);
            var store = new LibraryStore(database);
            store.ApplyChanges(new Dictionary<string, ChartIndexEntry> { [root] = entry }, Array.Empty<string>());

            var read = store.LoadEntries()[root].ToSet(root);

            var own = read.Difficulties[2].Song!;
            Assert.That((own.AudioName, own.PreviewTime.TotalMilliseconds, own.Title, own.Artist, own.Bpm),
                Is.EqualTo(("songs/two.wav", 2500.0, "Second Song", "Second Artist", (double?)200)));
            Assert.That(read.AudioFileOf(read.Difficulties[2]), Is.EqualTo(Path.Combine(root, "songs", "two.wav")));
            Assert.That(read.Difficulties.Take(2).Select(d => d.Song), Is.All.Null);
            using var connection = database.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM charts WHERE song IS NOT NULL;";
            Assert.That(command.ExecuteScalar(), Is.EqualTo(1L), "a chart of the set's song stores nothing more");
        }

        [Test]
        public void ADifficultyOfItsOwnSongNeverFallsBackToTheSetsFile()
        {
            var set = Pack();
            set.Difficulties[2].Song!.AudioPath = null;

            Assert.That(set.AudioFileOf(set.Difficulties[2]), Is.Null);
            Assert.That(set.AudioFileOf(set.Difficulties[0]), Is.EqualTo(set.AudioFilePath));
        }

        [TestCase("title:\"Second Song\"", "Other")]
        [TestCase("Second Artist", "Other")]
        [TestCase("title:\"First Song\"", "Easy,Hard")]
        [TestCase("bpm>=190", "Other")]
        [TestCase("bpm<150", "Easy,Hard")]
        public void SearchGoesByTheTitleArtistAndTempoOfEachDifficulty(string query, string expected)
        {
            var found = ChartSearch.Run(query, SortMode.Title, new[] { Pack() });

            Assert.That(string.Join(",", found.SelectMany(f => f.Difficulties).Select(d => d.Name).Order()), Is.EqualTo(expected));
        }

        [Test]
        public void TheMusicListHasEachSongOfASetOnce()
        {
            var set = Pack();

            var list = MusicSongList.Build(new[] { set });

            Assert.That(list.Songs.Select(s => (s.Key, s.Title, s.Artist, s.Bpm, s.Length.TotalMilliseconds)), Is.EqualTo(new[]
            {
                ("pack", "First Song", "First Artist", 120.0, 70000.0),
                ("pack\u001fsongs/two.wav", "Second Song", "Second Artist", 200.0, 30000.0)
            }));
        }

        [Test]
        public void ASearchOfTheMusicListFindsTheSongOfTheDifficultyItMatches()
        {
            var list = MusicSongList.Build(new[] { Pack() });

            var found = list.Show(MusicSet.AllSongs, null, "Second", MusicActivity.Empty);

            Assert.That(found.Select(s => s.Title), Is.EqualTo(new[] { "Second Song" }));
        }

        [Test]
        public void PlaysCountForTheSongTheyWereMadeOn()
        {
            var list = MusicSongList.Build(new[] { Pack() });
            var plays = new Dictionary<string, ChartPlays> { [HashC] = new ChartPlays(3, DateTime.UtcNow) };
            var activity = new MusicActivity(new Dictionary<string, SongState>(), plays);

            var played = list.Show(MusicSet.MostPlayed, null, "", activity);

            Assert.That(played.Select(s => s.Title), Is.EqualTo(new[] { "Second Song" }));
        }

        [Test]
        public void ASongWhoseFileIsNotThereIsLeftOutAlone()
        {
            var set = Pack();
            set.Difficulties[2].Song!.AudioPath = null;

            var list = MusicSongList.Build(new[] { set });

            Assert.That((list.Songs.Select(s => s.Key), list.LeftOutSongs), Is.EqualTo((new[] { "pack" }, true)));
        }

        [Test]
        public void ARenamedSetKeepsTheLikeOfEachOfItsSongs()
        {
            var set = Pack();
            var liked = new Dictionary<string, SongState>
            {
                ["old-folder\u001fsongs/two.wav"] = new("old-folder\u001fsongs/two.wav", "Second Song", "Second Artist", DateTime.UtcNow, 0, null)
            };

            var renames = MusicStore.FindRenames(liked, new[] { set });

            Assert.That(renames, Is.EqualTo(new Dictionary<string, string>
            {
                ["old-folder\u001fsongs/two.wav"] = "pack\u001fsongs/two.wav"
            }));
        }
    }
}
