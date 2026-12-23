using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Storage;

namespace OpenRT.Tests.Storage
{
    [TestFixture]
    public class MusicStoreTests
    {
        private static readonly DateTime First = new(2026, 3, 4, 5, 6, 7, DateTimeKind.Utc);
        private static readonly DateTime Later = First.AddDays(1);

        private static readonly SongRef Alpha = new("alpha", "Alpha Song", "Alpha Band");
        private static readonly SongRef Beta = new("beta", "Beta Song", "Beta Band");

        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-music-store-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }

        // Writes through the queue as the game does, then closes both, which drains the queue.
        private void Run(Action<MusicStore> work)
        {
            using var db = OpenRtDatabase.Open(root);
            using var queue = new DatabaseWriteQueue(db);
            work(new MusicStore(db, queue));
        }

        private T Read<T>(Func<MusicStore, T> read)
        {
            using var db = OpenRtDatabase.Open(root);
            return read(new MusicStore(db));
        }

        [Test]
        public void LikesAndListensSurviveARestart()
        {
            Run(store =>
            {
                Assert.That(store.TrySetLiked(Alpha, true, First), Is.True);
                Assert.That(store.TryCountListen(Beta, First), Is.True);
                Assert.That(store.TryCountListen(Beta, Later), Is.True);
            });

            var songs = Read(store => store.LoadSongs());

            Assert.That(songs.Keys, Is.EquivalentTo(new[] { "alpha", "beta" }));
            Assert.That(songs["alpha"], Is.EqualTo(new SongState("alpha", "Alpha Song", "Alpha Band", First, 0, null)));
            Assert.That(songs["beta"], Is.EqualTo(new SongState("beta", "Beta Song", "Beta Band", null, 2, Later)));
            Assert.That(songs["alpha"].LikedAtUtc!.Value.Kind, Is.EqualTo(DateTimeKind.Utc));
        }

        [Test]
        public void LikingAgainKeepsTheFirstTimeAndUnlikingKeepsTheListens()
        {
            Run(store =>
            {
                store.TryCountListen(Alpha, First);
                store.TrySetLiked(Alpha, true, First);
                store.TrySetLiked(Alpha, true, Later);
            });
            Assert.That(Read(store => store.LoadSongs())["alpha"].LikedAtUtc, Is.EqualTo(First));

            Run(store => store.TrySetLiked(Alpha, false, Later));

            var state = Read(store => store.LoadSongs())["alpha"];
            Assert.That(state.Liked, Is.False);
            Assert.That(state.ListenCount, Is.EqualTo(1));
        }

        [Test]
        public void TheQueueAndTheSwitchesSurviveARestart()
        {
            var saved = new SavedMusic(Alpha, new[] { Beta, Alpha, Beta }, 12345.5, true, RepeatMode.One, 1.25);
            Run(store => Assert.That(store.TrySaveQueue(saved), Is.True));

            var loaded = Read(store => store.LoadQueue());

            Assert.That(loaded.Current, Is.EqualTo(Alpha));
            Assert.That(loaded.UpNext, Is.EqualTo(saved.UpNext));
            Assert.That(loaded.PositionMs, Is.EqualTo(12345.5));
            Assert.That(loaded.Shuffle, Is.True);
            Assert.That(loaded.Repeat, Is.EqualTo(RepeatMode.One));
            Assert.That(loaded.Speed, Is.EqualTo(1.25));
        }

        [Test]
        public void ASaveReplacesTheSavedQueueAndKeepsLikesAndNames()
        {
            Run(store =>
            {
                store.TrySetLiked(Alpha, true, First);
                store.TrySaveQueue(SavedMusic.Empty with { Current = Alpha, UpNext = new[] { Alpha, Beta } });
                // The library no longer lists Beta, so the caller has no names for it.
                store.TrySaveQueue(SavedMusic.Empty with { UpNext = new[] { new SongRef("beta", "", "") } });
            });

            var loaded = Read(store => store.LoadQueue());
            var songs = Read(store => store.LoadSongs());

            Assert.That(loaded.Current, Is.Null);
            Assert.That(loaded.UpNext, Is.EqualTo(new[] { Beta }));
            Assert.That(songs["alpha"].LikedAtUtc, Is.EqualTo(First));
            Assert.That(songs["beta"].HasHistory, Is.False);
        }

        [Test]
        public void ASaveCanLeaveUpNextAlone()
        {
            Run(store =>
            {
                store.TrySaveQueue(SavedMusic.Empty with { Current = Alpha, UpNext = new[] { Beta, Alpha } });
                store.TrySaveQueue(SavedMusic.Empty with { Current = Beta, PositionMs = 1500 }, replaceUpNext: false);
            });

            var loaded = Read(store => store.LoadQueue());

            Assert.That((loaded.Current?.Key, loaded.PositionMs), Is.EqualTo(("beta", 1500.0)));
            Assert.That(loaded.UpNext.Select(s => s.Key), Is.EqualTo(new[] { "beta", "alpha" }));
        }

        [Test]
        public void ANeverUsedDatabaseGivesAnEmptyPlayer()
        {
            var loaded = Read(store => store.LoadQueue());

            Assert.That(loaded.Current, Is.Null);
            Assert.That(loaded.UpNext, Is.Empty);
            Assert.That(loaded.Shuffle, Is.False);
            Assert.That(loaded.Repeat, Is.EqualTo(RepeatMode.All));
            Assert.That(loaded.Speed, Is.EqualTo(1.0));
            Assert.That(Read(store => store.LoadSongs()), Is.Empty);
        }

        [Test]
        public void ImpossiblePositionsAndSpeedsAreSavedAsTheStart()
        {
            Run(store => store.TrySaveQueue(SavedMusic.Empty with { PositionMs = double.NaN, Speed = 0 }));

            var loaded = Read(store => store.LoadQueue());

            Assert.That(loaded.PositionMs, Is.Zero);
            Assert.That(loaded.Speed, Is.EqualTo(1.0));
        }

        [Test]
        public void LikesAndTheQueueSurviveAReimportOfTheSet()
        {
            Run(store =>
            {
                store.TrySetLiked(Alpha, true, First);
                store.TrySaveQueue(SavedMusic.Empty with { Current = Alpha, UpNext = new[] { Alpha } });
            });

            // A re-import deletes the set's row and inserts it again under another id.
            using (var db = OpenRtDatabase.Open(root))
            {
                db.ExecuteWriteTransaction((conn, tx) =>
                {
                    using var cmd = conn.CreateCommand();
                    cmd.Transaction = tx;
                    const string insert = "INSERT INTO map_sets (set_key, source_path, is_archive, file_length, write_ticks) VALUES ('alpha', '/tmp/alpha.ortm', 1, 1, 1);";
                    cmd.CommandText = insert + " DELETE FROM map_sets WHERE set_key = 'alpha';" + insert;
                    cmd.ExecuteNonQuery();
                });
            }

            Assert.That(Read(store => store.LoadSongs())["alpha"].Liked, Is.True);
            Assert.That(Read(store => store.LoadQueue()).UpNext, Is.EqualTo(new[] { Alpha }));
        }

        [Test]
        public void ASetWithNullNamesIsLikedCountedAndQueued()
        {
            var nameless = SongRef.Of(Set("nameless", null!, null!));
            Assert.That(nameless, Is.EqualTo(new SongRef("nameless", "", "")));

            Run(store =>
            {
                store.TrySetLiked(nameless, true, First);
                store.TryCountListen(nameless, Later);
                store.TrySaveQueue(SavedMusic.Empty with { Current = nameless, UpNext = new[] { Alpha, nameless } });
            });

            var state = Read(store => store.LoadSongs())["nameless"];
            var queue = Read(store => store.LoadQueue());
            Assert.That(state, Is.EqualTo(new SongState("nameless", "", "", First, 1, Later)));
            Assert.That(queue.Current, Is.EqualTo(nameless));
            Assert.That(queue.UpNext, Is.EqualTo(new[] { Alpha, nameless }));
        }

        [Test]
        public void ARenameFindsASetWithANullArtistAndSkipsOneWithoutAKey()
        {
            var songs = Songs(new SongState("gone", "Title", "", First, 0, null));

            Assert.That(MusicStore.FindRenames(songs, new[] { Set("a", "Title", null!) }),
                Is.EqualTo(new Dictionary<string, string> { ["gone"] = "a" }));
            Assert.That(MusicStore.FindRenames(songs, new[] { Set("", "Title", "") }), Is.Empty);
        }

        [Test]
        public void AReadOnlyDatabaseRefusesEveryWrite()
        {
            Run(store => store.TrySetLiked(Alpha, true, First));

            using var db = OpenRtDatabase.Open(root, writable: false);
            using var queue = new DatabaseWriteQueue(db);
            foreach (var store in new[] { new MusicStore(db, queue), new MusicStore(db) })
            {
                Assert.That(store.TrySetLiked(Beta, true, First), Is.False);
                Assert.That(store.TryCountListen(Beta, First), Is.False);
                Assert.That(store.TrySaveQueue(SavedMusic.Empty), Is.False);
                Assert.That(store.LoadSongs().Keys, Is.EqualTo(new[] { "alpha" }));
            }
        }

        [Test]
        public async Task AWriteTheFullQueueRefusesIsReportedToTheCaller()
        {
            using var db = OpenRtDatabase.Open(root);
            using var queue = new DatabaseWriteQueue(db, capacity: 1);
            using var writing = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var store = new MusicStore(db, queue);

            bool liked;
            try
            {
                // The writer is held inside one write while another fills the queue.
                Assert.That(queue.TryEnqueue((_, _) =>
                {
                    writing.Set();
                    release.Wait();
                }), Is.True);
                writing.Wait();
                Assert.That(queue.TryEnqueue((_, _) => { }), Is.True);

                liked = store.TrySetLiked(Alpha, true, First);
            }
            finally
            {
                release.Set();
            }

            await queue.FlushAsync();
            Assert.That(liked, Is.False);
            Assert.That(store.LoadSongs(), Is.Empty);
        }

        [Test]
        public void ARenamedSongKeepsItsLikeListensAndPlaceInTheQueue()
        {
            var old = new SongRef("old name", "Alpha Song", "Alpha Band");
            Run(store =>
            {
                store.TrySetLiked(old, true, First);
                store.TryCountListen(old, Later);
                // The new key already has a row that only holds names.
                store.TrySaveQueue(SavedMusic.Empty with { UpNext = new[] { new SongRef("new name", "Alpha Song", "Alpha Band") } });
                store.TrySaveQueue(SavedMusic.Empty with { Current = old, UpNext = new[] { Beta, old } });
            });
            var sets = new[] { Set("new name", "Alpha Song", "Alpha Band"), Set("beta", "Beta Song", "Beta Band") };

            Dictionary<string, string> renames = new();
            Run(store =>
            {
                var songs = store.LoadSongs();
                renames = store.FollowRenames(songs, sets);
                Assert.That(songs.ContainsKey("old name"), Is.False);
                Assert.That(songs["new name"].Key, Is.EqualTo("new name"));
                Assert.That(songs["new name"].Liked, Is.True);
            });

            Assert.That(renames, Is.EqualTo(new Dictionary<string, string> { ["old name"] = "new name" }));
            var stored = Read(store => store.LoadSongs());
            Assert.That(stored.Keys, Is.EquivalentTo(new[] { "new name", "beta" }));
            Assert.That(stored["new name"], Is.EqualTo(new SongState("new name", "Alpha Song", "Alpha Band", First, 1, Later)));
            var queue = Read(store => store.LoadQueue());
            Assert.That(queue.Current!.Key, Is.EqualTo("new name"));
            Assert.That(queue.UpNext.Select(s => s.Key), Is.EqualTo(new[] { "beta", "new name" }));
        }

        [Test]
        public void ARenameIsFollowedOnlyWhenExactlyOneSongMatches()
        {
            var liked = new SongState("gone", "Title", "Artist", First, 0, null);
            var songs = new Dictionary<string, SongState> { ["gone"] = liked };

            Assert.That(MusicStore.FindRenames(songs, new[] { Set("a", "Title", "Artist"), Set("b", "Title", "Artist") }), Is.Empty, "two candidates");
            Assert.That(MusicStore.FindRenames(songs, new[] { Set("a", "Title", "Someone else") }), Is.Empty, "another artist");
            Assert.That(MusicStore.FindRenames(songs, new[] { Set("a", "Another", "Artist") }), Is.Empty, "another title");
            Assert.That(MusicStore.FindRenames(songs, new[] { Set("77", "Title", "Artist", mapsetId: "77") }), Is.Empty, "a set with an online id keeps its key");
            Assert.That(MusicStore.FindRenames(songs, new[] { Set("gone", "Title", "Artist"), Set("a", "Title", "Artist") }), Is.Empty, "still listed");
            Assert.That(MusicStore.FindRenames(songs, new[] { Set("a", "Title", "Artist") }), Is.EqualTo(new Dictionary<string, string> { ["gone"] = "a" }));
        }

        [Test]
        public void ARenameNeverMergesTwoHistories()
        {
            var sets = new[] { Set("new", "Title", "Artist") };
            var one = new SongState("one", "Title", "Artist", First, 0, null);
            var two = new SongState("two", "Title", "Artist", null, 3, Later);
            var names = new SongState("queued", "Title", "Artist", null, 0, null);
            var taken = new SongState("new", "Title", "Artist", null, 1, Later);

            Assert.That(MusicStore.FindRenames(Songs(one, two), sets), Is.Empty, "two old songs claim one");
            Assert.That(MusicStore.FindRenames(Songs(one, taken), sets), Is.Empty, "the new song has its own history");
            Assert.That(MusicStore.FindRenames(Songs(one, names), sets), Is.EqualTo(new Dictionary<string, string> { ["one"] = "new" }),
                "a song with a like outweighs one only queued");
        }

        [Test]
        public void PlaysAreCountedPerChartWhateverTheSpellingOfTheHash()
        {
            using var db = OpenRtDatabase.Open(root);
            var plays = new PlayStore(db);
            int n = 0;
            PlayRecord Play(string hash, string at) => new()
            {
                ReplayPath = $"Replays/{n++}.ortr",
                ChartHash = hash,
                PlayedAtUtc = at,
                Grade = "S"
            };
            Assert.That(plays.TryEnqueueUpsert(Play("ab12", "2026-01-02T03:04:05Z")), Is.True);
            plays.TryEnqueueUpsert(Play("ab12", "2026-02-02T03:04:05Z"));
            plays.TryEnqueueUpsert(Play("AB12", "2025-12-31T00:00:00Z"));
            plays.TryEnqueueUpsert(Play("cd34", ""));

            var counted = plays.LoadChartPlays();

            Assert.That(counted.Count, Is.EqualTo(2));
            Assert.That(counted["ab12"], Is.EqualTo(new ChartPlays(3, new DateTime(2026, 2, 2, 3, 4, 5, DateTimeKind.Utc))));
            Assert.That(counted["ab12"].LastPlayedUtc!.Value.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(counted["CD34"], Is.EqualTo(new ChartPlays(1, null)));
        }

        private static Dictionary<string, SongState> Songs(params SongState[] states) => states.ToDictionary(s => s.Key);

        private static BeatmapSet Set(string key, string title, string artist, string mapsetId = "") => new()
        {
            SetKey = key,
            Meta = new BeatmapMeta { SongName = title, ArtistName = artist, MapsetId = mapsetId }
        };
    }
}
