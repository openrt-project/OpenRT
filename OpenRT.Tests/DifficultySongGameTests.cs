using System.Diagnostics;
using System.Reflection;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Autoplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using OpenRT.UI.Screens;

namespace OpenRT.Tests
{
    /// <summary>
    /// What the game plays for the difficulties of a set of several songs, with its own selection, preview and play code on
    /// the silent device. The songs are told apart by their lengths.
    /// </summary>
    [TestFixture]
    public class DifficultySongGameTests
    {
        private const double SetSongMs = 60_000, OtherSongMs = 40_000;

        private MusicTestLibrary library = null!;
        private BeatmapSet pack = null!;
        private BeatmapSet single = null!;
        private Game game = null!;
        private int nextHash;

        private BeatmapDifficulty Easy => pack.Difficulties[0];
        private BeatmapDifficulty Hard => pack.Difficulties[1];
        private BeatmapDifficulty Other => pack.Difficulties[2];
        private BeatmapDifficulty Lost => pack.Difficulties[3];

        [SetUp]
        public void SetUp()
        {
            nextHash = 1;
            library = new MusicTestLibrary();
            pack = library.Song("Pack", (int)(SetSongMs / 1000));
            pack.Difficulties[0].ChartHash = NextHash();
            var other = library.Song("Second", (int)(OtherSongMs / 1000));
            AddDifficulty("Hard", null);
            AddDifficulty("Other", new DifficultySong
            {
                AudioName = "other.wav",
                AudioPath = other.AudioFilePath,
                PreviewTime = TimeSpan.FromMilliseconds(12_000),
                Title = "Second"
            });
            AddDifficulty("Lost", new DifficultySong { AudioName = "lost.wav", AudioPath = Path.Combine(library.Root, "lost.wav") });
            pack.Meta.PreviewTime = TimeSpan.FromMilliseconds(5_000);
            single = library.Song("Single");
            single.Difficulties[0].ChartHash = NextHash();

            string dir = Path.Combine(library.Root, "data");
            Directory.CreateDirectory(dir);
            var skins = new SkinManager(Path.Combine(dir, "Skins"));
            var mods = new ModManager();
            var settings = new SettingsEnvironment(skins, library.Audio, () => new[] { "default" }, () => "default", _ => { },
                () => true, () => { }, () => { });
            var database = OpenRtDatabase.Open(dir);
            var writes = new DatabaseWriteQueue(database);
            var scores = new ScoreProcessor();
            var playfield = new PlayfieldDrawable(skins, library.Audio, scores);

            game = new Game(new StorageLocation(dir, StorageKind.Temporary));
            Set("skinManager", skins);
            Set("audioManager", library.Audio);
            Set("modManager", mods);
            Set("modSelect", new ModSelectScreen(mods, skins.RhythmJudgeLevel));
            Set("songSelectScreen", new SongSelectScreen(dir));
            Set("settingsSidebar", new SettingsSidebar(settings, () => { }, (_, _) => { }));
            Set("chartList", new ChartList());
            Set("scoreProcessor", scores);
            Set("playfield", playfield);
            Set("autoplay", new AutoplayEngine(playfield, library.Audio, scores));
            Set("notificationOverlay", new NotificationOverlay(_ => UiSkin.CreateDefault()));
            Set("database", database);
            Set("dbWriteQueue", writes);
            Set("playStore", new PlayStore(database, writes));
            var sets = new List<BeatmapSet> { pack, single };
            Set("loadedBeatmaps", sets);
            Set("libraryApplied", true);
            Call("CreateMusic");
            Player.LibraryLoaded(sets, everyFolderPresent: true);
            WaitFor(() => Player.Library != null, "the library to be listed");
        }

        [TearDown]
        public void TearDown()
        {
            game.Dispose();
            library.Dispose();
        }

        private string NextHash() => (nextHash++).ToString("x64");

        private void AddDifficulty(string name, DifficultySong? song)
        {
            var difficulty = SearchTestData.Diff(name);
            difficulty.Mode = GameMode.Vsrg;
            difficulty.KeyCount = 4;
            difficulty.ChartHash = NextHash();
            difficulty.Song = song;
            SearchTestData.With(pack, difficulty);
        }

        private static FieldInfo Field(string name) => typeof(Game).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!;

        private void Set(string name, object value) => Field(name).SetValue(game, value);

        private T Get<T>(string name) => (T)Field(name).GetValue(game)!;

        private object? Call(string method, params object?[] arguments) =>
            typeof(Game).GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(game, arguments);

        private MusicPlayer Player => Get<MusicPlayer>("musicPlayer");
        private AudioTrack? Track => (AudioTrack?)Field("currentTrack").GetValue(game);
        private SongSelectMusic Music => Get<SongSelectMusic>("songMusic");

        private IEnumerable<string> Warnings => ((List<NotificationToast>)typeof(NotificationOverlay)
            .GetField("activeToasts", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(Get<NotificationOverlay>("notificationOverlay"))!)
            .Where(t => t.Type == ToastType.Warning).Select(t => t.Description);

        private void Tick()
        {
            double now = Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;
            // Later than the selection's delay, so that a selection is loaded at once.
            Call("UpdatePreview", now + 10_000);
            Call("UpdateMusic", now);
            Call("UpdateSongMusic", now);
        }

        private void WaitFor(Func<bool> condition, string what) => HangGuard.Until(() =>
        {
            if (condition()) return true;
            Tick();
            return false;
        }, what);

        private void Select(BeatmapDifficulty difficulty)
        {
            Call("RequestPreview", difficulty.ParentSet, difficulty);
            WaitFor(() => ReferenceEquals(Field("currentDifficulty").GetValue(game), difficulty)
                && (int)Field("previewAppliedGeneration").GetValue(game)! == (int)Field("previewGeneration").GetValue(game)!,
                "the selection to be applied");
        }

        private void RequireSound()
        {
            if (!library.Audio.IsInitialized) Assert.Ignore("BASS audio device not available in this test environment");
        }

        [Test]
        public void TheMusicGoesOnOverDifficultiesOfOneSongAndChangesWithTheSong()
        {
            RequireSound();
            Select(Easy);
            var first = Track!;
            first.CurrentTime = 20_000;

            Select(Hard);

            Assert.That(Track, Is.SameAs(first), "the same song goes on without a break");
            Assert.That(first.CurrentTime, Is.GreaterThanOrEqualTo(20_000));

            Select(Other);

            Assert.That(Track, Is.Not.SameAs(first));
            Assert.That(Track!.Length, Is.EqualTo(OtherSongMs).Within(1));
            Assert.That(Track.CurrentTime, Is.EqualTo(12_000).Within(500), "the song starts at its own preview point");

            Select(Hard);

            Assert.That(Track!.Length, Is.EqualTo(SetSongMs).Within(1));
            Assert.That(Track.CurrentTime, Is.EqualTo(5_000).Within(500));
        }

        [Test]
        public void TheSongPlayingIsKeptWhileAnotherSongOfTheSetIsStillLoading()
        {
            RequireSound();
            Select(Easy);
            var first = Track!;

            Call("RequestPreview", pack, Other);

            Assert.That((ReferenceEquals(Track, first), first.IsPlaying), Is.EqualTo((true, true)));

            Call("RequestPreview", pack, Hard);
            WaitFor(() => ReferenceEquals(Field("currentDifficulty").GetValue(game), Hard), "the selection to be applied");

            Assert.That(Track, Is.SameAs(first), "going back before the other song loaded starts nothing again");
        }

        [Test]
        public void OnlyTheDifficultyWhoseSongIsMissingIsSilentAndSaysSo()
        {
            RequireSound();
            Select(Easy);
            Assert.That(Warnings, Is.Empty);

            Select(Lost);

            Assert.That(Track, Is.Null);
            Assert.That(Warnings, Is.EqualTo(new[] { OpenRT.Texts.Music.AudioUnreadable() }));

            Select(Other);

            Assert.That(Track!.Length, Is.EqualTo(OtherSongMs).Within(1));
        }

        [Test]
        public void APlayAndItsRetryUseTheDifficultysSong()
        {
            RequireSound();
            Select(Easy);

            Call("SwitchBeatmap", pack, Other, true, PlayStart.First);

            Assert.That(Track!.Length, Is.EqualTo(OtherSongMs).Within(1));

            Call("SwitchBeatmap", pack, Other, true, PlayStart.Retry);

            Assert.That(Track!.Length, Is.EqualTo(OtherSongMs).Within(1));

            LeaveThePlay();

            Assert.That(Music.PositionMs, Is.EqualTo(12_000).Within(500), "back in song select the song starts at its own point");
        }

        private const double ClipMs = 10_000;

        // A difficulty of the set's song that names a preview clip.
        private BeatmapDifficulty Clipped(string clipPath)
        {
            AddDifficulty("Clipped", new DifficultySong { ClipName = Path.GetFileName(clipPath), ClipPath = clipPath });
            return pack.Difficulties[^1];
        }

        private BeatmapDifficulty Clipped() => Clipped(library.Song("Clip", (int)(ClipMs / 1000)).AudioFilePath!);

        private BeatmapDifficulty WithABrokenClip()
        {
            string path = Path.Combine(library.Root, "broken.wav");
            File.WriteAllText(path, "not a sound");
            return Clipped(path);
        }

        private void LeaveThePlay()
        {
            Set("activeGameMode", new VsrgGameMode(Get<SkinManager>("skinManager"), library.Audio, Get<ScoreProcessor>("scoreProcessor")));
            Set("currentScreen", ScreenState.Results);
            Call("ReturnToSongSelect");
        }

        [Test]
        public void ADifficultysClipPlaysInSongSelectAndItsSongInThePlay()
        {
            RequireSound();
            var clipped = Clipped();

            Select(clipped);
            Assert.That(Track!.Length, Is.EqualTo(ClipMs).Within(1));

            Call("SwitchBeatmap", pack, clipped, true, PlayStart.First);
            Assert.That(Track!.Length, Is.EqualTo(SetSongMs).Within(1));

            LeaveThePlay();
            Assert.That(Track!.Length, Is.EqualTo(ClipMs).Within(1));
            Assert.That(Music.PositionMs, Is.LessThan(500), "a clip starts at its beginning");
        }

        [Test]
        public void TheMusicScreenLeavesAClipWithSongSelect()
        {
            RequireSound();
            Select(Clipped());
            var clip = Track!;

            Call("OpenMusic");

            Assert.That((Player.IsListening, ReferenceEquals(Track, clip)), Is.EqualTo((false, true)));
        }

        [Test]
        public void AClipThatCannotBeDecodedLeavesTheDifficultyToItsSong()
        {
            RequireSound();

            Select(WithABrokenClip());

            Assert.That(Track?.Length, Is.EqualTo(SetSongMs).Within(1));
            Assert.That(Track!.CurrentTime, Is.EqualTo(5_000).Within(500), "from the song's preview point");
        }

        [Test]
        public void AClipThatCannotBeDecodedIsPassedOverWhenADifficultyIsAppliedAtOnce()
        {
            RequireSound();

            Call("SwitchBeatmap", pack, WithABrokenClip(), false, PlayStart.First);

            Assert.That(Track?.Length, Is.EqualTo(SetSongMs).Within(1));
        }

        [Test]
        public void WithoutAnAudioDeviceNoSongIsCalledUnplayable()
        {
            var device = typeof(AudioManager).GetField("initialized", BindingFlags.NonPublic | BindingFlags.Instance)!;
            bool there = library.Audio.IsInitialized;
            device.SetValue(library.Audio, false);
            try
            {
                Select(Lost);

                Assert.That(Warnings, Is.Empty);
            }
            finally
            {
                device.SetValue(library.Audio, there);
            }
        }

        [Test]
        public void ThePlayerNamesAndLikesTheSongOfTheSelectedDifficulty()
        {
            Select(Other);

            Call("ToggleHeaderLike");
            Tick();

            Assert.That((Player.IsLiked("Pack\u001fother.wav"), Player.IsLiked("Pack")), Is.EqualTo((true, false)));
            var shown = (NowPlaying)Call("PlayerNow", Get<ChartList>("chartList").Items, pack)!;
            Assert.That((shown.Title, shown.Liked), Is.EqualTo(("Second", (bool?)true)));
        }

        [Test]
        public void SelectingAnotherSongOfTheSetTakesTheMusicFromThePlayer()
        {
            RequireSound();
            Select(Easy);
            Call("OpenMusic");
            Get<MusicScreen>("musicScreen").Close();

            Select(Hard);
            Assert.That(Player.IsListening, Is.True, "the song the player plays");

            Select(Other);

            Assert.That((Player.IsListening, Track!.Length), Is.EqualTo((false, OtherSongMs)).Using<(bool, double)>(
                (a, b) => a.Item1 == b.Item1 && Math.Abs(a.Item2 - b.Item2) < 1 ? 0 : 1));
        }

        [Test]
        public void ThePlayersPreviousButtonGoesBackToTheSongNotOnlyTheSet()
        {
            RequireSound();
            var list = new ChartList();
            list.PopulateBeatmaps(new List<BeatmapSet> { pack, single });
            var selected = new List<BeatmapDifficulty>();
            list.OnDifficultySelected += (_, difficulty) => selected.Add(difficulty);
            Set("chartList", list);
            var tabs = Get<SongSelectKeymodeTabs>("keymodeTabs");
            tabs.Rebuild(new[] { pack, single });
            tabs.SelectKeymode(KeymodeKey.Vsrg(4));
            Select(Other);
            Select(single.Difficulties[0]);

            Call("PlayerPrevious");

            Assert.That(selected, Is.EqualTo(new[] { Other }));
        }
    }
}
