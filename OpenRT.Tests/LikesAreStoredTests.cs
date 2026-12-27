using Microsoft.Data.Sqlite;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Storage;

namespace OpenRT.Tests
{
    /// <summary>
    /// Likes whose write fails after it was taken, as on a full disk: the player is told, and the heart shows what is stored.
    /// A trigger in the database makes the writes fail, in place of a disk.
    /// </summary>
    [TestFixture]
    public class LikesAreStoredTests
    {
        private MusicTestLibrary library = null!;
        private OpenRtDatabase database = null!;
        private DatabaseWriteQueue writes = null!;
        private MusicStore store = null!;
        private readonly List<string> said = new();

        [SetUp]
        public void SetUp()
        {
            said.Clear();
            library = new MusicTestLibrary();
            database = OpenRtDatabase.Open(library.Root);
            writes = new DatabaseWriteQueue(database, report: _ => { });
            store = new MusicStore(database, writes);
        }

        [TearDown]
        public void TearDown()
        {
            writes.Dispose();
            database.Dispose();
            library.Dispose();
        }

        // The library closes it.
        private MusicPlayer NewPlayer()
        {
            var player = library.Player(store, notSaved: said.Add);
            player.Restore();
            player.LibraryLoaded(library.Songs("Alpha"), everyFolderPresent: true);
            player.Update(0);
            return player;
        }

        private void Sql(string text) => database.ExecuteWriteTransaction((connection, transaction) =>
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = text;
            command.ExecuteNonQuery();
        });

        private void NoLikeIsStored() => Sql(
            """
            CREATE TRIGGER full_new BEFORE INSERT ON song_state BEGIN SELECT RAISE(ABORT, 'database or disk is full'); END;
            CREATE TRIGGER full_old BEFORE UPDATE ON song_state BEGIN SELECT RAISE(ABORT, 'database or disk is full'); END;
            """);

        private void LikesAreStoredAgain() => Sql("DROP TRIGGER full_new; DROP TRIGGER full_old;");

        // Until every write asked for so far is stored or has failed, and the player has heard of it.
        private void Settle(MusicPlayer player)
        {
            HangGuard.Wait("the likes to be written", writes.FlushAsync());
            player.Update(0);
        }

        private bool Stored(string key) => store.LoadSongs().TryGetValue(key, out var song) && song.Liked;

        [Test]
        public void ALikeThatCannotBeStoredIsSaidSoAndNotShown()
        {
            var player = NewPlayer();
            NoLikeIsStored();

            player.ToggleLike("Alpha");
            Settle(player);

            Assert.Multiple(() =>
            {
                Assert.That(said, Is.EqualTo(new[] { Texts.Messages.FavouriteUnsaved() }));
                Assert.That(player.IsLiked("Alpha"), Is.False, "the heart shows what a restart would show");
            });

            LikesAreStoredAgain();
            player.ToggleLike("Alpha");
            Settle(player);

            Assert.That((player.IsLiked("Alpha"), Stored("Alpha"), said.Count), Is.EqualTo((true, true, 1)), "one more press tries again");
        }

        [Test]
        public void AFailedUnlikeKeepsTheLikeAndItsTime()
        {
            var player = NewPlayer();
            player.ToggleLike("Alpha");
            Settle(player);
            var since = player.Activity().Songs["Alpha"].LikedAtUtc;
            NoLikeIsStored();

            player.ToggleLike("Alpha");
            player.ToggleLike("Alpha");
            player.ToggleLike("Alpha");
            Settle(player);

            Assert.That(player.Activity().Songs["Alpha"].LikedAtUtc, Is.EqualTo(since));
            Assert.That(said, Is.EqualTo(new[] { Texts.Messages.UnfavouriteUnsaved() }), "three presses, one notice");
        }

        [Test]
        public void ALikeThatIsStoredInTheEndIsNotReported()
        {
            var player = NewPlayer();
            using var writing = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            try
            {
                // The writer is held, so that the like and the write that fails end up in one batch, which fails as a whole.
                Assert.That(writes.TryEnqueue((_, _) =>
                {
                    writing.Set();
                    release.Wait();
                }), Is.True);
                HangGuard.Wait(writing, "the writer to start");
                player.ToggleLike("Alpha");
                Assert.That(writes.TryEnqueue((_, _) => throw new InvalidOperationException("another write that fails")), Is.True);
            }
            finally
            {
                release.Set();
            }
            Settle(player);

            Assert.That((player.IsLiked("Alpha"), Stored("Alpha"), said.Count), Is.EqualTo((true, true, 0)));
        }

        [Test]
        public void AFailureNotHeardOfYetDoesNotCountAsALikeAtTheNextPress()
        {
            var player = NewPlayer();
            NoLikeIsStored();

            player.ToggleLike("Alpha");
            // The write has failed, and the next press comes before the player's next update.
            HangGuard.Wait("the like to fail", writes.FlushAsync());
            player.ToggleLike("Alpha");
            Settle(player);

            Assert.That((player.IsLiked("Alpha"), Stored("Alpha"), said.Count), Is.EqualTo((false, false, 0)),
                "the second press asked for what is stored");
        }

        [Test]
        public void APressTheFullQueueRefusesLeavesTheLikeBeforeItAsItEnds()
        {
            using var small = new DatabaseWriteQueue(database, capacity: 1, report: _ => { });
            var player = library.Player(new MusicStore(database, small), notSaved: said.Add);
            player.Restore();
            using var writing = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            try
            {
                Assert.That(small.TryEnqueue((_, _) =>
                {
                    writing.Set();
                    release.Wait();
                }), Is.True);
                HangGuard.Wait(writing, "the writer to start");
                // The like waits as the one write the queue takes, and taking it back is refused.
                player.ToggleLike("Alpha");
                player.ToggleLike("Alpha");
            }
            finally
            {
                release.Set();
            }
            HangGuard.Wait("the like to be written", small.FlushAsync());
            player.Update(0);

            Assert.That((player.IsLiked("Alpha"), Stored("Alpha")), Is.EqualTo((true, true)));
            Assert.That(said, Is.EqualTo(new[] { Texts.Messages.UnfavouriteUnsaved() }));
        }

        [Test]
        public void EveryWriteTellsOnceHowItEndedAndAListenerThatFailsStopsNoOther()
        {
            var ended = new List<string>();
            void Write(string name, Action<SqliteConnection, SqliteTransaction> work) =>
                Assert.That(writes.TryEnqueue(work, stored =>
                {
                    ended.Add($"{name} {stored}");
                    throw new InvalidOperationException("the listener fails");
                }), Is.True);

            Write("first", (_, _) => { });
            Write("second", (_, _) => throw new InvalidOperationException("the write fails"));
            Write("third", (_, _) => { });
            HangGuard.Wait("the writes to end", writes.FlushAsync());

            Assert.That(ended, Is.EqualTo(new[] { "first True", "second False", "third True" }));
        }
    }
}
