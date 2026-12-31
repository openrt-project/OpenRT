using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Library;
using OpenRT.Library.OsuLazer;
using OpenRT.Rating;
using OpenRT.Storage;
using OpenRT.Tests.Library;
using OpenRT.UI.Screens;

namespace OpenRT.Tests.OsuLazer
{
    /// <summary>
    /// The songs of osu!lazer in the running game: they come and go around a play, what the player did with them waits for them,
    /// and osu!'s folder stays as it is whatever the game does.
    /// </summary>
    [TestFixture]
    public class LazerGameTests
    {
        private static readonly byte[] Music = KeySoundTestKit.Wave(new short[8000 * 30], rate: 8000);

        private LazerGameFolder folder = null!;
        private LibraryGameRig? rig;

        [SetUp]
        public void SetUp()
        {
            folder = new LazerGameFolder();
            folder.Osu.Save(Set(1, "A"), Set(2, "B"));
        }

        [TearDown]
        public void TearDown()
        {
            Close();
            folder.Dispose();
        }

        // Their first note comes so late that no test ever reaches it.
        private MadeSet Set(int number, string title) => folder.Osu.Store(number,
            ("song.osu", LazerTestLibrary.Chart(title, "Hard", firstNote: 3_600_000)), ("audio.wav", Music), ("bg.png", TestImages.Png(new(8, 8))));

        // ---------------------------------------------------------------- the game

        // The game as it is made, with its own ratings and its own conversion of songs.
        private void Start(bool on = true)
        {
            Close();
            folder.Readings.Clear();
            LazerLibrary lazer = folder.NewLazer();
            lazer.Look();
            if (lazer.Status.Choice.On != on) lazer.Switch(on);

            rig = new LibraryGameRig(folder.Data.Root);
            rig.Get<SongLibrary>("songLibrary").Dispose();
            rig.Get<RatingCache>("ratingCache").Dispose();
            rig.Get<OrtmConversionWorker>("ortmConversionWorker").Dispose();
            rig.Set("ratingCache", new RatingCache(new RatingStore(rig.Get<OpenRtDatabase>("database"))));
            rig.Set("ortmConversionWorker", new OrtmConversionWorker(folder.Data.Root, rig.Store));
            rig.Set("osuLazer", lazer);
            rig.Set("songLibrary", new SongLibrary(folder.Data.Root, rig.Store) { OsuLazer = lazer });
            rig.Call("DiscoverBeatmaps");
            rig.Call("WatchOsuLazer");
            TickUntil(() => rig.Get<bool>("libraryApplied") && !rig.Get<bool>("libraryLoading"), "the library to be read");
        }

        private void Close()
        {
            rig?.Call("WaitForPendingReplaySaves");
            rig?.Dispose();
            rig = null;
        }

        private List<BeatmapSet> Sets => rig!.Get<List<BeatmapSet>>("loadedBeatmaps");

        private string Titles => string.Join(' ', Sets.Select(set => set.Meta.SongName).Order(StringComparer.Ordinal));

        private ScreenState Screen => rig!.Get<ScreenState>("currentScreen");

        private void TickUntil(Func<bool> condition, string what) => HangGuard.Until(() =>
        {
            rig!.Tick();
            return condition();
        }, what);

        private void Play(string title)
        {
            BeatmapSet song = Sets.Single(set => set.Meta.SongName == title);
            rig!.Game.StartGameplay(song, song.Difficulties[0]);
            Assert.That(Screen, Is.EqualTo(ScreenState.Gameplay));
        }

        // ---------------------------------------------------------------- a play

        [Test]
        public void AChangeDuringAPlayIsThereAfterItAndLeavesThePlayAlone()
        {
            Start();
            Assert.That(Titles, Is.EqualTo("A B"));
            Play("A");
            var play = (rig!.Get<object?>("currentBeatmapSet"), rig.Get<object?>("currentDifficulty"), rig.Get<object?>("currentTrack"));
            var sets = Sets;
            int readings = folder.Readings.Count;

            folder.Osu.Save(Set(3, "C"));
            folder.Osu.Remove(1);
            // As when the watch had noticed a change in the moment before the play.
            rig.Set("osuLazerDue", true);
            for (int i = 0; i < 200; i++) rig.Tick();

            Assert.That(Screen, Is.EqualTo(ScreenState.Gameplay));
            Assert.That((rig.Get<object?>("currentBeatmapSet"), rig.Get<object?>("currentDifficulty"), rig.Get<object?>("currentTrack")), Is.EqualTo(play));
            Assert.That(Sets, Is.SameAs(sets));
            Assert.That(folder.Readings, Has.Count.EqualTo(readings), "osu!'s database is left alone during a play");

            rig.Game.ReturnToSongSelect();
            TickUntil(() => Titles == "B C", "the change to be shown");
        }

        [Test]
        public void ASongThatOsuBringsInWhileTheMenusAreOpenIsShown()
        {
            Start();

            folder.Osu.Save(Set(3, "C"));

            TickUntil(() => Titles == "A B C", "the new song to be shown");
        }

        // ---------------------------------------------------------------- what the player did

        private string Kept() => string.Join('\n',
            folder.Data.Query<string>("SELECT group_concat(song_key || ' ' || (liked_at_utc IS NOT NULL) || ' ' || listen_count) FROM song_state"),
            folder.Data.Query<string>("SELECT coalesce(group_concat(chart_hash), '') FROM plays"));

        [TestCase(true)]
        [TestCase(false)]
        public void ScoresLikesAndListenCountsStayWhileTheSongsAreHidden(bool switchedOff)
        {
            Start();
            BeatmapSet song = Sets.Single(set => set.Meta.SongName == "A");
            Close();
            using (var database = OpenRtDatabase.Open(folder.Data.Root))
            {
                var music = new MusicStore(database);
                Assert.That(music.TrySetLiked(SongRef.Of(song), true, DateTime.UtcNow), Is.True);
                Assert.That(music.TryCountListen(SongRef.Of(song), DateTime.UtcNow), Is.True);
                new PlayStore(database).UpsertAsync(new PlayRecord
                {
                    ReplayPath = "Replays/2030-01/play.ortr",
                    ChartHash = song.Difficulties[0].ChartHash,
                    Mode = GameMode.Vsrg,
                    KeyCount = 4,
                    PlayedAtUtc = "2030-01-02T03:04:05.000Z",
                    Grade = "A"
                }).GetAwaiter().GetResult();
            }
            string kept = Kept();
            Assert.That(kept, Does.Contain($"{song.SetKey} 1 1").And.Contain(song.Difficulties[0].ChartHash));
            // Of the same title and artist: a like follows a renamed song to such a one.
            folder.Data.OsuFolder("namesake", "A");

            if (!switchedOff) folder.Unplug();
            for (int start = 1; start <= 2; start++)
            {
                Start(on: !switchedOff);
                Assert.That(Titles, Is.EqualTo("A"), $"start {start}, only the song of the folder");
                Close();
                Assert.That(Kept(), Is.EqualTo(kept), $"start {start}");
            }

            if (!switchedOff) folder.PlugIn();
            Start();
            Assert.That(Titles, Is.EqualTo("A A B"));
            Close();
            Assert.That(Kept(), Is.EqualTo(kept));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ARenamedFolderSongIsFollowedWhileTheSongsOfOsuAreHidden(bool switchedOff)
        {
            string before = folder.Data.OsuFolder("before", "Zebra");
            Start();
            var song = SongRef.Of(Sets.Single(set => set.Meta.SongName == "Zebra"));
            Close();
            if (!switchedOff) folder.Unplug();
            Start(on: !switchedOff);
            Close();
            using (var database = OpenRtDatabase.Open(folder.Data.Root))
            {
                var music = new MusicStore(database);
                Assert.That(music.TrySetLiked(song, true, DateTime.UtcNow), Is.True);
                Assert.That(music.TryCountListen(song, DateTime.UtcNow), Is.True);
                Assert.That(music.TrySaveQueue(SavedMusic.Empty with { UpNext = [song] }), Is.True);
            }
            Assert.That(Kept(), Does.StartWith("before 1 1"));

            Directory.Move(before, Path.Combine(folder.Data.External, "after"));
            Start(on: !switchedOff);
            Assert.That(Titles, Is.EqualTo("Zebra"));
            Close();

            Assert.That(Kept(), Does.StartWith("after 1 1"));
            using var renamed = OpenRtDatabase.Open(folder.Data.Root);
            Assert.That(new MusicStore(renamed).LoadQueue().UpNext.Select(next => next.Key), Is.EqualTo(new[] { "after" }));
        }

        // ---------------------------------------------------------------- osu!'s folder

        [Test]
        public void NothingInTheFolderOfOsuChangesWhateverTheGameDoes()
        {
            string[] before = LazerReaderTests.State(folder.Osu.Folder);

            Start();
            var ratings = rig!.Get<RatingCache>("ratingCache");
            TickUntil(() => Sets.SelectMany(set => set.Difficulties).All(chart => ratings.TryGet(chart, out _)), "the songs to be rated");
            TickUntil(() => rig.Get<OrtmConversionWorker>("ortmConversionWorker").Pending == 0, "the conversion of songs to end");
            Play("A");
            for (int i = 0; i < 50; i++) rig.Tick();
            rig.Game.ReturnToSongSelect();

            rig.Call("SwitchOsuLazer");
            TickUntil(() => Titles.Length == 0, "the songs to be taken out");
            rig.Call("SwitchOsuLazer");
            TickUntil(() => Titles == "A B", "the songs to be back");
            Close();
            Start();
            Close();

            Assert.That(LazerReaderTests.State(folder.Osu.Folder), Is.EqualTo(before));
            // Nor is anything of it copied, but for the pictures the game keeps small.
            Assert.That(Directory.EnumerateFiles(folder.Data.Root, "*", SearchOption.AllDirectories)
                .Select(Path.GetExtension), Has.None.EqualTo(".osu").And.None.EqualTo(".wav").And.None.EqualTo(".ortm"));
        }
    }
}
