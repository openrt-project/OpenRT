using System.Reflection;
using ManagedBass;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Storage;

namespace OpenRT.Tests
{
    /// <summary>
    /// The music player on the silent device: what starts and stops, who has the music after song select and a play, what a
    /// reloaded library keeps and what comes back after a restart.
    /// </summary>
    [TestFixture]
    public class MusicPlayerTests
    {
        private MusicTestLibrary library = null!;

        [SetUp]
        public void SetUp() => library = new MusicTestLibrary();

        [TearDown]
        public void TearDown() => library.Dispose();

        // Ends the song on the deck by seeking to its end and ticking until the player has reacted.
        private static void RunOut(MusicPlayer player, Func<bool> reacted)
        {
            player.Seek(1.0);
            long now = 1000;
            HangGuard.Until(() =>
            {
                if (reacted()) return true;
                player.Update(now += 10);
                return false;
            }, "the song to run out");
        }

        // Ticks the player as if the deck's song had been heard for this long.
        private static void Hear(MusicPlayer player, ref long now, long milliseconds)
        {
            for (long heard = 0; heard < milliseconds; heard += 200) player.Update(now += 200);
        }

        [Test]
        public void APickedSongStartsAtItsBeginningAndTheListGoesOnAfterIt()
        {
            var sets = library.Songs("Alpha", "Bravo", "Charlie");
            var player = library.Loaded(sets);

            MusicTestLibrary.Play(player, sets, "Bravo");

            Assert.That((player.Owner, player.CurrentKey), Is.EqualTo((MusicOwner.Listening, "Bravo")));
            Assert.That(player.PositionMs, Is.LessThan(1000), "from the beginning, not the preview point");

            RunOut(player, () => player.CurrentKey == "Charlie");
            player.Update(2000);

            Assert.That(player.Deck, Is.EqualTo(MusicDeck.Playing));
        }

        [Test]
        public void TheLastSongStopsWithoutRepeatAndOneRepeatsItsSong()
        {
            var sets = library.Songs("Alpha", "Bravo");
            var player = library.Loaded(sets);
            player.Queue.Repeat = RepeatMode.Off;
            MusicTestLibrary.Play(player, sets, "Bravo");

            RunOut(player, () => player.Deck == MusicDeck.Paused);

            Assert.That(player.CurrentKey, Is.EqualTo("Bravo"));
            Assert.That(player.PositionMs, Is.Zero);

            player.Queue.Repeat = RepeatMode.One;
            player.TogglePlay();
            int loads = library.Loads;
            RunOut(player, () => player.PositionMs < 30_000);

            Assert.That((player.CurrentKey, player.Deck, library.Loads), Is.EqualTo(("Bravo", MusicDeck.Playing, loads)), "no second open");
        }

        [Test]
        public void ASongThatCannotBePlayedIsShownAndThenSkipped()
        {
            var sets = library.Songs("Alpha", "Bravo");
            library.Broken.Add("Alpha");
            var player = library.Loaded(sets);
            MusicTestLibrary.Play(player, sets, "Alpha");

            Assert.That((player.Deck, player.SkippingBroken, player.CannotPlay("Alpha")), Is.EqualTo((MusicDeck.Broken, true, true)));

            player.Update(MusicPlayer.BrokenSkipMs - 1);
            Assert.That(player.CurrentKey, Is.EqualTo("Alpha"), "still shown");

            player.Update(MusicPlayer.BrokenSkipMs);
            player.Update(MusicPlayer.BrokenSkipMs + 1);
            Assert.That((player.CurrentKey, player.Deck), Is.EqualTo(("Bravo", MusicDeck.Playing)));
        }

        [Test]
        public void WithoutAnOutputNoSongCountsAsOneThatCannotBePlayed()
        {
            var sets = library.Songs("Alpha", "Bravo");
            var player = library.Loaded(sets);
            library.HasOutput = false;
            MusicTestLibrary.Play(player, sets, "Alpha");

            Assert.That((player.OutputMissing, player.CannotBeHeard, player.CannotPlay("Alpha"), player.SkippingBroken),
                Is.EqualTo((true, true, false, false)));
            for (int i = 1; i <= 4; i++) player.Update(MusicPlayer.BrokenSkipMs * i);
            Assert.That(player.CurrentKey, Is.EqualTo("Alpha"), "it stays with the song");
            player.Next();
            player.Update(MusicPlayer.BrokenSkipMs * 5);
            Assert.That((player.CurrentKey, player.CannotPlay("Alpha")), Is.EqualTo(("Bravo", false)));

            library.HasOutput = true;
            player.Update(MusicPlayer.BrokenSkipMs * 6);
            player.Update(MusicPlayer.BrokenSkipMs * 6 + 1);

            library.RequireLoaded();
            Assert.That((player.CurrentKey, player.Deck, player.CannotBeHeard), Is.EqualTo(("Bravo", MusicDeck.Playing, false)));
        }

        [Test]
        public void ASongThatDidNotOpenBecauseAnOutputWasMissingIsOpenedAgain([Values] bool missingFromTheStart)
        {
            var sets = library.Songs("Alpha");
            var work = new Queue<Action>();
            bool output = true;
            int loads = 0;
            using var player = new MusicPlayer(new MusicPlayerEnvironment
            {
                Load = (set, _) => loads++ == 0 ? null : library.Audio.LoadTrack(set.AudioFilePath!),
                HasOutput = () => output,
                Background = work.Enqueue
            });
            player.LibraryLoaded(sets, everyFolderPresent: true);
            work.Dequeue()();
            player.Update(0);

            output = !missingFromTheStart;
            player.Play("Alpha", MusicTestLibrary.Keys(sets), MusicSource.All);
            output = false;
            player.Update(1);
            work.Dequeue()();
            // The output is back before the result is looked at.
            output = true;
            player.Update(2);

            Assert.That((player.Deck, player.CannotPlay("Alpha"), work.Count), Is.EqualTo((MusicDeck.Loading, false, 1)));
            work.Dequeue()();
            player.Update(3);
            Assert.That((player.Deck, loads), Is.EqualTo((library.Audio.IsInitialized ? MusicDeck.Playing : MusicDeck.Broken, 2)));
        }

        [TestCase(true)]
        [TestCase(false)]
        [NonParallelizable] // The line is read from the console.
        public void ASongWhoseMusicFailsToLoadIsLoggedWithoutThePlayersFolders(bool packed)
        {
            BeatmapSet set = library.Song("Alpha");
            if (packed) set.ArchivePath = Path.Combine(library.Root, "Alpha.osz");
            else set.FolderPath = Path.Combine(library.Root, "Alpha");
            // The music of an archive is unpacked into the game's data folder, away from the archive.
            set.AudioFilePath = Path.Combine(library.Root, packed ? "media" : "Alpha", "song.mp3");
            using var player = new MusicPlayer(new MusicPlayerEnvironment
            {
                Load = (song, _) => throw new InvalidOperationException($"no decoder for '{song.AudioFilePath}'"),
                Background = work => work()
            });
            player.LibraryLoaded(new[] { set }, everyFolderPresent: true);
            player.Update(0);

            string[] lines = ConsoleLog.LinesWith("ERR_MUSIC_LOAD_FAILED", () => player.Play("Alpha", new[] { "Alpha" }, MusicSource.All));

            Assert.That(lines, Has.Length.EqualTo(1));
            Assert.That(lines[0], Does.StartWith(
                $"[ERROR] ERR_MUSIC_LOAD_FAILED: {(packed ? "Alpha.osz" : "Alpha")}: InvalidOperationException: no decoder for 'song.mp3'"));
            Assert.That(lines[0], Does.Not.Contain(Path.GetFileName(library.Root)));
        }

        [Test]
        public void ASongWhoseFileHasNoSoundIsSkippedToo()
        {
            var sets = new[] { library.Song("Alpha", seconds: 0), library.Song("Bravo") };
            var player = library.Loaded(sets);
            MusicTestLibrary.Play(player, sets, "Alpha");
            var silent = library.RequireLoaded();

            Assert.That(silent.Length, Is.Zero, "the file opens, but there is nothing in it");
            Assert.That((player.Deck, player.SkippingBroken, player.CannotPlay("Alpha")), Is.EqualTo((MusicDeck.Broken, true, true)));
            Assert.That(Bass.ChannelGetInfo(silent.ChannelHandle, out _), Is.False, "its stream is freed");

            player.Update(MusicPlayer.BrokenSkipMs);
            player.Update(MusicPlayer.BrokenSkipMs + 1);
            Assert.That((player.CurrentKey, player.Deck), Is.EqualTo(("Bravo", MusicDeck.Playing)));
        }

        [Test]
        public void ALibraryOfBrokenSongsIsTriedOnceAndNoMore()
        {
            var sets = library.Songs("Alpha", "Bravo");
            library.Broken.UnionWith(new[] { "Alpha", "Bravo" });
            var player = library.Loaded(sets);
            MusicTestLibrary.Play(player, sets, "Alpha");

            for (long now = 0; now <= MusicPlayer.BrokenSkipMs * 8; now += MusicPlayer.BrokenSkipMs / 2) player.Update(now);

            Assert.That((player.Deck, player.SkippingBroken, library.Loads), Is.EqualTo((MusicDeck.Broken, false, 2)));
        }

        [Test]
        public void SongSelectTakesTheMusicAndTheQueueWaitsWithItsPosition()
        {
            var sets = library.Songs("Alpha", "Bravo");
            var player = library.Loaded(sets);
            MusicTestLibrary.Play(player, sets, "Alpha");
            player.Seek(0.5);
            player.Update(10);

            player.Yield();
            player.Update(1000);

            Assert.That((player.Owner, player.Deck, player.IsWaiting), Is.EqualTo((MusicOwner.SongSelect, MusicDeck.Stopped, true)));
            Assert.That(player.PositionMs, Is.EqualTo(30_000).Within(2000));

            player.TogglePlay();
            player.Update(1010);

            Assert.That((player.CurrentKey, player.Deck), Is.EqualTo(("Alpha", MusicDeck.Playing)));
            Assert.That(player.PositionMs, Is.EqualTo(30_000).Within(2000));
        }

        [Test]
        public void ThePlayerMakesTheOtherMusicGiveWayBeforeItStarts()
        {
            var sets = library.Songs("Alpha");
            int asked = 0;
            var player = library.Player(takingOver: () => asked++);
            player.LibraryLoaded(sets, everyFolderPresent: true);
            player.Update(0);

            MusicTestLibrary.Play(player, sets, "Alpha");
            player.Next();

            Assert.That(asked, Is.EqualTo(1), "once, when it took over");
        }

        [Test]
        public void AfterAPlayTheQueueWaitsAndNextCarriesOnWithIt()
        {
            var sets = library.Songs("Alpha", "Bravo", "Charlie");
            var player = library.Loaded(sets);
            MusicTestLibrary.Play(player, sets, "Alpha");
            player.Add("Charlie");

            player.BeforePlay();

            Assert.That((player.Owner, player.Deck, player.CurrentKey), Is.EqualTo((MusicOwner.AfterPlay, MusicDeck.Stopped, "Alpha")));
            player.Update(60_000);
            Assert.That(player.Deck, Is.EqualTo(MusicDeck.Stopped), "the queue does not go on by itself");

            player.Next();
            player.Update(60_010);

            Assert.That((player.CurrentKey, player.Deck, player.Queue.UpNext.Count), Is.EqualTo(("Charlie", MusicDeck.Playing, 0)));
        }

        [Test]
        public void APlayByAPlayerWhoNeverListenedLeavesSongSelectAsItWas()
        {
            var sets = library.Songs("Alpha");
            var player = library.Loaded(sets);

            player.BeforePlay();

            Assert.That(player.Owner, Is.EqualTo(MusicOwner.SongSelect));
        }

        [Test]
        public void TheSoundingSongIsTakenOverOnlyWhenTheQueueWaitsOnNoOtherSong()
        {
            var sets = library.Songs("Alpha", "Bravo");
            var player = library.Loaded(sets);
            var bravo = library.Sounding(sets[1]);

            Assert.That(player.TryAdopt("Bravo", bravo, paused: false), Is.True, "nothing is waiting");
            Assert.That((player.Owner, player.CurrentKey, player.Deck), Is.EqualTo((MusicOwner.Listening, "Bravo", MusicDeck.Playing)));

            player.Yield();
            player.Update(1000);
            using var alpha = library.Sounding(sets[0]);

            Assert.That(player.TryAdopt("Alpha", alpha, paused: false), Is.False, "the queue waits on Bravo");
            Assert.That((player.Owner, player.CurrentKey), Is.EqualTo((MusicOwner.SongSelect, "Bravo")));
        }

        [Test]
        public void ASongWithoutSoundIsLeftWithSongSelect()
        {
            var sets = new[] { library.Song("Alpha", seconds: 0), library.Song("Bravo") };
            var player = library.Loaded(sets);
            using var silent = library.Sounding(sets[0]);

            Assert.That((player.TryAdopt("Alpha", silent, paused: false), player.IsListening), Is.EqualTo((false, false)),
                "it never ends, so the queue would stay on it");
        }

        [Test]
        public void TheSongJustPlayedIsTakenOverAndPreviousReturnsToTheWaitingSong()
        {
            var sets = library.Songs("Alpha", "Bravo");
            var player = library.Loaded(sets);
            MusicTestLibrary.Play(player, sets, "Alpha");
            player.Seek(0.5);
            player.Update(10);
            player.BeforePlay();
            var played = library.Sounding(sets[1]);

            Assert.That(player.TryAdopt("Bravo", played, paused: false), Is.True);
            player.Update(20);
            Assert.That((player.CurrentKey, player.Queue.Current), Is.EqualTo(("Bravo", "Alpha")), "the queue keeps its place");

            player.Previous();
            player.Update(30);

            Assert.That((player.CurrentKey, player.Deck), Is.EqualTo(("Alpha", MusicDeck.Playing)));
            Assert.That(player.PositionMs, Is.EqualTo(30_000).Within(2000));
        }

        [Test]
        public void SpeedKeepsThePitchAndStaysWithinTheOfferedSteps()
        {
            var sets = library.Songs("Alpha");
            var player = library.Loaded(sets);

            MusicTestLibrary.Play(player, sets, "Alpha");
            var track = library.LastLoaded!;

            player.SetSpeed(1.3);
            Assert.That((player.Speed, track.Rate), Is.EqualTo((1.25, 1.25)));
            for (int i = 0; i < 20; i++) player.StepSpeed(1);
            Assert.That((player.Speed, track.Rate), Is.EqualTo((2.0, 2.0)));
            player.StepSpeed(1, wrap: true);
            Assert.That((player.Speed, track.Rate), Is.EqualTo((0.5, 0.5)));

            player.LibraryLoaded(sets, everyFolderPresent: true);
            player.Update(20);
            player.Update(30);
            Assert.That(library.LastLoaded!.Rate, Is.EqualTo(0.5), "a song opened later plays at the chosen speed");
        }

        [Test]
        public void ARemovedSongWithNothingAfterItGivesTheMusicBackToSongSelect()
        {
            var sets = library.Songs("Alpha", "Bravo");
            var player = library.Loaded(sets);
            player.Queue.Repeat = RepeatMode.Off;
            MusicTestLibrary.Play(player, sets, "Bravo");

            player.LibraryLoaded(new[] { sets[0] }, everyFolderPresent: true);
            player.Update(20);
            player.Update(30);

            Assert.That((player.Owner, player.Deck, player.IsPlaying), Is.EqualTo((MusicOwner.SongSelect, MusicDeck.Stopped, false)));
        }

        [Test]
        public void ASongResumedAfterAPlayCountsOnceAndAgainWhenItStartsOver()
        {
            var sets = library.Songs("Alpha");
            using var database = OpenRtDatabase.Open(library.Root);
            var store = new MusicStore(database);
            var player = library.Loaded(sets, store);
            player.Queue.Repeat = RepeatMode.Off;
            MusicTestLibrary.Play(player, sets, "Alpha");
            // Half of the 60 seconds counts; the seek leaves a position to resume from and adds nothing heard.
            player.Seek(0.5);
            long now = 0;
            int Count() => store.LoadSongs().GetValueOrDefault("Alpha")?.ListenCount ?? 0;

            Hear(player, ref now, 20_000);
            player.BeforePlay();
            player.TogglePlay();
            player.Update(now += 200);
            Hear(player, ref now, 12_000);
            Assert.That(Count(), Is.EqualTo(1), "20 s before the play and 12 s after it are one playthrough");

            player.BeforePlay();
            player.TogglePlay();
            player.Update(now += 200);
            Hear(player, ref now, 32_000);
            Assert.That(Count(), Is.EqualTo(1), "a counted playthrough is not counted again");

            RunOut(player, () => player.Deck == MusicDeck.Paused);
            now += 20_000;
            player.Update(now);
            player.TogglePlay();
            Hear(player, ref now, 32_000);
            Assert.That(Count(), Is.EqualTo(2), "played again from the start");
        }

        [Test]
        public void AfterAFewSongsInARowThatCannotBePlayedThePlayerStopsSkipping()
        {
            var sets = library.Songs("Alpha", "Bravo", "Charlie", "Delta", "Echo", "Foxtrot", "Golf", "Hotel");
            library.Broken.UnionWith(MusicTestLibrary.Keys(sets));
            var player = library.Loaded(sets);
            MusicTestLibrary.Play(player, sets, "Alpha");
            long now = 0;

            for (int i = 0; i < 40; i++) player.Update(now += MusicPlayer.BrokenSkipMs / 2);
            Assert.That((player.Deck, player.SkippingBroken, library.Loads), Is.EqualTo((MusicDeck.Broken, false, 5)));

            MusicTestLibrary.Play(player, sets, "Foxtrot", now);
            for (int i = 0; i < 4; i++) player.Update(now += MusicPlayer.BrokenSkipMs);
            Assert.That(library.Loads, Is.GreaterThan(6), "a pick starts the count again");
        }

        [Test]
        public void APlayStartingSavesTheQueueAtOnce()
        {
            var sets = library.Songs("Alpha", "Bravo");
            using var database = OpenRtDatabase.Open(library.Root);
            var store = new MusicStore(database);
            var player = library.Loaded(sets, store);
            MusicTestLibrary.Play(player, sets, "Alpha");
            player.Add("Bravo");

            player.BeforePlay();

            Assert.That(store.LoadQueue().UpNext.Select(s => s.Key), Is.EqualTo(new[] { "Bravo" }));
        }

        [Test]
        public void UpNextIsWrittenAgainOnlyWhenItChanged()
        {
            var sets = library.Songs("Alpha", "Bravo", "Charlie");
            using var database = OpenRtDatabase.Open(library.Root);
            var store = new MusicStore(database);
            var player = library.Loaded(sets, store);
            MusicTestLibrary.Play(player, sets, "Alpha");
            player.Add("Bravo");
            long now = MusicPlayer.SaveIntervalMs;
            player.Update(now);
            // Emptied behind the player's back, so that a save that writes the rows again shows.
            using (var connection = database.CreateConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "DELETE FROM music_queue;";
                command.ExecuteNonQuery();
            }

            player.TogglePlay();
            player.Update(now += MusicPlayer.SaveIntervalMs);
            Assert.That((store.LoadQueue().UpNext.Count, store.LoadQueue().Current?.Key), Is.EqualTo((0, "Alpha")), "a pause writes no rows");

            player.Add("Charlie");
            player.Update(now + MusicPlayer.SaveIntervalMs);
            Assert.That(store.LoadQueue().UpNext.Select(s => s.Key), Is.EqualTo(new[] { "Bravo", "Charlie" }));
        }

        [Test]
        public void TheQueuePositionAndSwitchesComeBackPausedAfterARestart()
        {
            var sets = library.Songs("Alpha", "Bravo", "Charlie");
            using var database = OpenRtDatabase.Open(library.Root);
            var store = new MusicStore(database);
            var before = library.Loaded(sets, store);
            MusicTestLibrary.Play(before, sets, "Bravo");
            before.Add("Charlie");
            before.Add("Alpha");
            before.ToggleShuffle();
            before.CycleRepeat();
            before.SetSpeed(1.5);
            before.Seek(0.5);
            before.Update(10);
            before.SaveNow();

            var after = library.Loaded(sets, store);
            after.Update(100);

            Assert.That((after.Owner, after.Deck, after.IsPlaying), Is.EqualTo((MusicOwner.SongSelect, MusicDeck.Stopped, false)));
            Assert.That(after.CurrentKey, Is.EqualTo("Bravo"));
            Assert.That(after.Queue.UpNext, Is.EqualTo(new[] { "Charlie", "Alpha" }));
            Assert.That((after.Queue.Shuffle, after.Queue.Repeat, after.Speed), Is.EqualTo((true, RepeatMode.One, 1.5)));
            Assert.That(after.PositionMs, Is.EqualTo(30_000).Within(2000));
        }

        [Test]
        public void TheQueueIsSavedAtMostEveryFewSeconds()
        {
            var sets = library.Songs("Alpha", "Bravo");
            using var database = OpenRtDatabase.Open(library.Root);
            var store = new MusicStore(database);
            var player = library.Loaded(sets, store);
            player.Add("Alpha");
            player.Update(MusicPlayer.SaveIntervalMs);
            Assert.That(store.LoadQueue().UpNext.Count, Is.EqualTo(1));

            player.Add("Bravo");
            player.Update(MusicPlayer.SaveIntervalMs + 100);
            Assert.That(store.LoadQueue().UpNext.Count, Is.EqualTo(1), "too soon after the last save");

            player.Update(MusicPlayer.SaveIntervalMs * 2);
            Assert.That(store.LoadQueue().UpNext.Count, Is.EqualTo(2));
        }

        [Test]
        public void AListenCountsAfterHalfTheSongIsHeardAndNotForASeek()
        {
            var sets = new List<BeatmapSet> { library.Song("Alpha", seconds: 4) };
            using var database = OpenRtDatabase.Open(library.Root);
            var store = new MusicStore(database);
            var player = library.Loaded(sets, store);
            MusicTestLibrary.Play(player, sets, "Alpha");
            player.Seek(0.6);

            long now = 0;
            for (int i = 0; i < 9; i++) player.Update(now += 200);
            Assert.That(store.LoadSongs().GetValueOrDefault("Alpha")?.ListenCount ?? 0, Is.Zero, "1.8 s of 4 s heard");

            player.Update(now += 200);
            for (int i = 0; i < 9; i++) player.Update(now += 200);

            Assert.That(store.LoadSongs()["Alpha"].ListenCount, Is.EqualTo(1), "once per playthrough");
        }

        [Test]
        public void LikesAreKept()
        {
            var sets = library.Songs("Alpha");
            using var database = OpenRtDatabase.Open(library.Root);
            var store = new MusicStore(database);
            var player = library.Loaded(sets, store);

            player.ToggleLike("Alpha");
            Assert.That((player.IsLiked("Alpha"), store.LoadSongs()["Alpha"].Liked), Is.EqualTo((true, true)));

            player.ToggleLike("Alpha");
            Assert.That((player.IsLiked("Alpha"), store.LoadSongs()["Alpha"].Liked), Is.EqualTo((false, false)));
        }

        [Test]
        public void ALikeTheDatabaseRefusesIsSaidSo()
        {
            var sets = library.Songs("Alpha");
            using (OpenRtDatabase.Open(library.Root)) { }
            using var database = OpenRtDatabase.Open(library.Root, writable: false);
            var said = new List<string>();
            var player = library.Player(new MusicStore(database), notSaved: said.Add);

            player.ToggleLike("Alpha");

            Assert.That(said, Has.Count.EqualTo(1));
        }

        [Test]
        public void AReloadedLibraryKeepsTheSongPlayingFromWhereItWas()
        {
            var sets = library.Songs("Alpha", "Bravo");
            var player = library.Loaded(sets);
            MusicTestLibrary.Play(player, sets, "Alpha");
            player.Seek(0.5);
            player.Update(10);

            player.LibraryLoaded(sets, everyFolderPresent: true);
            player.Update(20);
            player.Update(30);

            Assert.That((player.CurrentKey, player.Deck, library.Loads), Is.EqualTo(("Alpha", MusicDeck.Playing, 2)));
            Assert.That(player.PositionMs, Is.EqualTo(30_000).Within(2000));
        }

        [Test]
        public void ClosingWaitsForAReadOfThePlaysAndStartsNoOther()
        {
            using var reading = new ManualResetEventSlim();
            using var goOn = new ManualResetEventSlim();
            int reads = 0;
            var player = new MusicPlayer(new MusicPlayerEnvironment
            {
                Load = (_, _) => null,
                LoadPlays = () =>
                {
                    Interlocked.Increment(ref reads);
                    reading.Set();
                    HangGuard.Wait(goOn, "the test to let the read go on");
                    return new Dictionary<string, ChartPlays>();
                }
            });
            player.RefreshPlays();
            HangGuard.Wait(reading, "the read to begin");

            var closing = Task.Run(player.FinishReading);
            bool closedEarly = closing.Wait(100);
            goOn.Set();
            HangGuard.Wait("closing to go on after the read", closing);
            Assert.That(closedEarly, Is.False, "the read is still under way");

            player.RefreshPlays();
            player.FinishReading();
            Assert.That(reads, Is.EqualTo(1));
            player.Dispose();
        }

        [Test]
        public void AReadOfThePlaysThatHasNotBegunWhenTheGameClosesIsLeftOut()
        {
            Action? waiting = null;
            int reads = 0;
            var player = new MusicPlayer(new MusicPlayerEnvironment
            {
                Load = (_, _) => null,
                LoadPlays = () =>
                {
                    reads++;
                    return new Dictionary<string, ChartPlays>();
                },
                Background = work => waiting = work
            });
            player.RefreshPlays();
            var closing = Task.Run(player.FinishReading);
            var ended = typeof(MusicPlayer).GetField("readingEnded", BindingFlags.NonPublic | BindingFlags.Instance)!;
            HangGuard.Until(() => (bool)ended.GetValue(player)!, "closing to begin");

            waiting!();

            HangGuard.Wait("closing to go on", closing);
            Assert.That(reads, Is.Zero);
            player.Dispose();
        }

        [Test]
        public void ARemovedSongGivesWayToTheNextOne()
        {
            var sets = library.Songs("Alpha", "Bravo", "Charlie");
            var player = library.Loaded(sets);
            MusicTestLibrary.Play(player, sets, "Bravo");

            player.LibraryLoaded(new[] { sets[0], sets[2] }, everyFolderPresent: true);
            player.Update(20);
            player.Update(30);

            Assert.That((player.CurrentKey, player.Deck), Is.EqualTo(("Charlie", MusicDeck.Playing)));
        }

        [TestCase(true, "Alpha renamed")]
        [TestCase(false, "Alpha")]
        public void ARenamedSongIsFollowedOnlyWhenEveryFolderIsThere(bool present, string key)
        {
            var sets = library.Songs("Alpha");
            using var database = OpenRtDatabase.Open(library.Root);
            var store = new MusicStore(database);
            var before = library.Loaded(sets, store);
            before.ToggleLike("Alpha");

            var renamed = library.Songs("Alpha");
            renamed[0].SetKey = "Alpha renamed";
            var after = library.Player(store);
            after.Restore();
            after.LibraryLoaded(renamed, present);
            after.Update(0);

            Assert.That(store.LoadSongs().Values.Single(s => s.Liked).Key, Is.EqualTo(key));
        }
    }
}
