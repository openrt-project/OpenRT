using OpenRT.Audio;

namespace OpenRT.Tests
{
    [TestFixture]
    public class ShuffleHistoryTests
    {
        private sealed class Song
        {
            public Song(string name) => Name = name;

            public string Name { get; }

            public override string ToString() => Name;
        }

        private static List<Song> Songs(int count) => Enumerable.Range(0, count).Select(i => new Song($"song {i}")).ToList();

        // Plays the songs the way the game does: each pick starts playing and is noted.
        private static List<Song> PlayRound(ShuffleHistory<Song> shuffle, IReadOnlyList<Song> songs, Song current, int picks)
        {
            var played = new List<Song>();
            for (int i = 0; i < picks; i++)
            {
                var next = shuffle.PickNext(songs, current)!;
                shuffle.Note(next);
                played.Add(next);
                current = next;
            }
            return played;
        }

        [Test]
        public void AnEmptyListHasNoNextSong()
        {
            var shuffle = new ShuffleHistory<Song>(new Random(1));

            Assert.That(shuffle.PickNext(Array.Empty<Song>(), null), Is.Null);
        }

        [Test]
        public void ALoneSongIsItsOwnNextSong()
        {
            var shuffle = new ShuffleHistory<Song>(new Random(1));
            var only = Songs(1);
            shuffle.Note(only[0]);

            Assert.That(shuffle.PickNext(only, only[0]), Is.SameAs(only[0]));
        }

        [Test]
        public void TheNextSongIsNeverTheCurrentOneWhileAnotherIsListed()
        {
            for (int seed = 0; seed < 50; seed++)
            {
                var shuffle = new ShuffleHistory<Song>(new Random(seed));
                var songs = Songs(2);
                shuffle.Note(songs[0]);

                Assert.That(shuffle.PickNext(songs, songs[0]), Is.SameAs(songs[1]));
            }
        }

        [Test]
        public void EverySongPlaysOnceBeforeAnyPlaysAgain()
        {
            var shuffle = new ShuffleHistory<Song>(new Random(7));
            var songs = Songs(12);
            shuffle.Note(songs[0]);

            var played = PlayRound(shuffle, songs, songs[0], songs.Count - 1);

            Assert.That(played, Has.No.Member(songs[0]));
            Assert.That(played.Distinct().Count(), Is.EqualTo(songs.Count - 1));
        }

        [Test]
        public void ANewRoundStartsWhenEverySongHasPlayedAndNeverRepeatsTheCurrentSong()
        {
            for (int seed = 0; seed < 100; seed++)
            {
                var shuffle = new ShuffleHistory<Song>(new Random(seed));
                var songs = Songs(5);
                shuffle.Note(songs[0]);
                var played = PlayRound(shuffle, songs, songs[0], 4);
                var last = played[^1];

                var firstOfNewRound = shuffle.PickNext(songs, last)!;

                Assert.That(firstOfNewRound, Is.Not.SameAs(last), $"seed {seed}");
                shuffle.Note(firstOfNewRound);
                Assert.That(shuffle.PlayedInRound, Is.EqualTo(2), "the round restarted with the song that was playing, then the new pick");
            }
        }

        [Test]
        public void ManyRoundsKeepPlayingEverySongEqually()
        {
            var shuffle = new ShuffleHistory<Song>(new Random(3));
            var songs = Songs(6);
            shuffle.Note(songs[0]);

            var played = PlayRound(shuffle, songs, songs[0], 6 * 20);
            var counts = songs.Select(s => played.Count(p => ReferenceEquals(p, s))).ToList();

            Assert.That(counts.Max() - counts.Min(), Is.LessThanOrEqualTo(3), "a round plays each song once, so the counts stay close");
            for (int i = 1; i < played.Count; i++) Assert.That(played[i], Is.Not.SameAs(played[i - 1]));
        }

        [Test]
        public void OnlyTheListedSongsAreChosen()
        {
            var shuffle = new ShuffleHistory<Song>(new Random(11));
            var all = Songs(30);
            var filtered = all.Where((_, i) => i % 5 == 0).ToList();
            shuffle.Note(filtered[0]);

            var played = PlayRound(shuffle, filtered, filtered[0], 40);

            Assert.That(played.Distinct(), Is.SubsetOf(filtered));
        }

        [Test]
        public void AFilterThatExcludesTheCurrentSongStillGivesAListedOne()
        {
            var shuffle = new ShuffleHistory<Song>(new Random(5));
            var all = Songs(10);
            shuffle.Note(all[0]);
            var filtered = all.Skip(4).ToList();

            var next = shuffle.PickNext(filtered, all[0]);

            Assert.That(filtered, Contains.Item(next));
        }

        [Test]
        public void BackReturnsTheSongBeforeAndIsTheLatestAgain()
        {
            var shuffle = new ShuffleHistory<Song>(new Random(1));
            var songs = Songs(4);
            foreach (var song in songs) shuffle.Note(song);

            Assert.That(shuffle.Back(_ => true), Is.SameAs(songs[2]));
            Assert.That(shuffle.Latest, Is.SameAs(songs[2]));
            Assert.That(shuffle.Back(_ => true), Is.SameAs(songs[1]));
            Assert.That(shuffle.Back(_ => true), Is.SameAs(songs[0]));
            Assert.That(shuffle.Back(_ => true), Is.Null, "nothing is before the first song");
            Assert.That(shuffle.Latest, Is.SameAs(songs[0]));
        }

        [Test]
        public void NotingTheLatestSongAgainDoesNotAddAnEntry()
        {
            var shuffle = new ShuffleHistory<Song>(new Random(1));
            var songs = Songs(2);
            shuffle.Note(songs[0]);
            shuffle.Note(songs[1]);
            shuffle.Note(songs[1]);

            Assert.That(shuffle.HistoryCount, Is.EqualTo(2));
            Assert.That(shuffle.Back(_ => true), Is.SameAs(songs[0]));
        }

        [Test]
        public void ReturningThroughBackKeepsTheHistoryWhenTheSongIsNotedAgain()
        {
            var shuffle = new ShuffleHistory<Song>(new Random(1));
            var songs = Songs(3);
            foreach (var song in songs) shuffle.Note(song);

            var back = shuffle.Back(_ => true)!;
            shuffle.Note(back);

            Assert.That(shuffle.HistoryCount, Is.EqualTo(2));
            Assert.That(shuffle.Back(_ => true), Is.SameAs(songs[0]));
        }

        [Test]
        public void BackSkipsSongsThatLeftTheLibrary()
        {
            var shuffle = new ShuffleHistory<Song>(new Random(1));
            var songs = Songs(4);
            foreach (var song in songs) shuffle.Note(song);

            Assert.That(shuffle.Back(s => !ReferenceEquals(s, songs[2])), Is.SameAs(songs[1]));
        }

        [Test]
        public void BackWithNoAvailableSongKeepsTheHistory()
        {
            var shuffle = new ShuffleHistory<Song>(new Random(1));
            var songs = Songs(3);
            foreach (var song in songs) shuffle.Note(song);

            Assert.That(shuffle.Back(_ => false), Is.Null);
            Assert.That(shuffle.HistoryCount, Is.EqualTo(3));
        }

        [Test]
        public void BackWithAnEmptyHistoryIsNull()
        {
            Assert.That(new ShuffleHistory<Song>().Back(_ => true), Is.Null);
        }

        [Test]
        public void TheHistoryHoldsAtMostItsLimitAndDropsTheOldest()
        {
            var shuffle = new ShuffleHistory<Song>(new Random(1));
            var songs = Songs(ShuffleHistory<Song>.MaxHistory + 10);
            foreach (var song in songs) shuffle.Note(song);

            Assert.That(shuffle.HistoryCount, Is.EqualTo(ShuffleHistory<Song>.MaxHistory));
            Assert.That(shuffle.Latest, Is.SameAs(songs[^1]));
        }

        [Test]
        public void WithAComparerEqualNamesAreOneSong()
        {
            var shuffle = new ShuffleHistory<string>(new Random(1), StringComparer.Ordinal);
            string copy = new('a', 1);
            shuffle.Note("a");
            shuffle.Note(copy);

            Assert.That(shuffle.HistoryCount, Is.EqualTo(1));
            Assert.That(shuffle.PickUnplayed(new[] { new string('a', 1), "b" }, null), Is.EqualTo("b"));
        }

        [Test]
        public void PickUnplayedStartsNoNewRound()
        {
            var shuffle = new ShuffleHistory<Song>(new Random(1));
            var songs = Songs(2);
            shuffle.Note(songs[0]);
            shuffle.Note(songs[1]);

            Assert.That(shuffle.PickUnplayed(songs, songs[1]), Is.Null);
            Assert.That(shuffle.PlayedInRound, Is.EqualTo(2));
            shuffle.StartRound(songs[1]);
            Assert.That(shuffle.PickUnplayed(songs, songs[1]), Is.SameAs(songs[0]));
        }

        [Test]
        public void ReplacingTheLatestSongLeavesItOutOfTheHistory()
        {
            var shuffle = new ShuffleHistory<Song>(new Random(1));
            var songs = Songs(3);
            shuffle.Note(songs[0]);
            shuffle.Note(songs[1]);

            shuffle.ReplaceLatest(songs[2]);

            Assert.That(shuffle.Latest, Is.SameAs(songs[2]));
            Assert.That(shuffle.Back(_ => true), Is.SameAs(songs[0]));
        }

        [Test]
        public void ClearForgetsTheRoundAndTheHistory()
        {
            var shuffle = new ShuffleHistory<Song>(new Random(1));
            var songs = Songs(3);
            foreach (var song in songs) shuffle.Note(song);

            shuffle.Clear();

            Assert.That(shuffle.HistoryCount, Is.Zero);
            Assert.That(shuffle.PlayedInRound, Is.Zero);
            Assert.That(shuffle.Latest, Is.Null);
        }
    }
}
