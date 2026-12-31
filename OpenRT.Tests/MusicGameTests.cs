using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// Who has the music in the game itself, between song select, the music screen and a play, with the game's own selection,
    /// preview and player code on the silent device.
    /// </summary>
    [TestFixture]
    public class MusicGameTests
    {
        private MusicTestLibrary library = null!;
        private List<BeatmapSet> sets = null!;
        private Game game = null!;
        private InputStack stack = null!;
        private SettingsEnvironment settingsEnvironment = null!;

        [SetUp]
        public void SetUp()
        {
            library = new MusicTestLibrary();
            sets = library.Songs("Alpha", "Bravo", "Charlie");
            string dir = Path.Combine(library.Root, "data");
            Directory.CreateDirectory(dir);
            var skins = new SkinManager(Path.Combine(dir, "Skins"));
            var mods = new ModManager();
            settingsEnvironment = new SettingsEnvironment(skins, library.Audio, () => new[] { "default" }, () => "default", _ => { }, () => true, () => { }, () => { });
            var database = OpenRtDatabase.Open(dir);
            var writes = new DatabaseWriteQueue(database);

            game = new Game(new StorageLocation(dir, StorageKind.Temporary));
            Set("skinManager", skins);
            Set("audioManager", library.Audio);
            Set("modManager", mods);
            Set("modSelect", new ModSelectScreen(mods, skins.RhythmJudgeLevel));
            Set("songSelectScreen", new SongSelectScreen(dir));
            Set("settingsSidebar", new SettingsSidebar(settingsEnvironment, () => { }, (_, _) => { }));
            Set("chartList", new ChartList());
            Set("scoreProcessor", new ScoreProcessor());
            Set("notificationOverlay", new NotificationOverlay(_ => UiSkin.CreateDefault()));
            Set("database", database);
            Set("dbWriteQueue", writes);
            Set("playStore", new PlayStore(database, writes));
            Set("loadedBeatmaps", sets);
            Set("libraryApplied", true);
            Call("CreateMusic");
            Player.LibraryLoaded(sets, everyFolderPresent: true);
            WaitFor(() => Player.Library != null, "the library to be listed");

            var hostType = typeof(Game).GetNestedType("InputHost", BindingFlags.NonPublic)!;
            var host = (IGameInputHost)Activator.CreateInstance(hostType, game)!;
            stack = new InputStack(new RootShortcutsLayer(host));
            stack.Push(new SongSelectInputLayer(host));
            stack.Push(new MusicInputLayer(host, Screen));
        }

        [TearDown]
        public void TearDown()
        {
            game.Dispose();
            library.Dispose();
        }

        private static FieldInfo Field(string name) => typeof(Game).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!;

        private void Set(string name, object value) => Field(name).SetValue(game, value);

        private T Get<T>(string name) => (T)Field(name).GetValue(game)!;

        private object? Call(string method, params object?[] arguments) =>
            typeof(Game).GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(game, arguments);

        private MusicPlayer Player => Get<MusicPlayer>("musicPlayer");
        private MusicScreen Screen => Get<MusicScreen>("musicScreen");
        private SongSelectMusic SongSelectMusic => Get<SongSelectMusic>("songMusic");
        private AudioTrack? SongSelectTrack => (AudioTrack?)Field("currentTrack").GetValue(game);
        private string? SongSelectTrackKey => (string?)Field("currentTrackSetKey").GetValue(game);

        private void Tick()
        {
            double now = Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;
            // Later than the selection's delay, so that a selection is loaded at once.
            Call("UpdatePreview", now + 10_000);
            Call("UpdateMusic", now);
        }

        // Ticks the game until the condition holds.
        private void WaitFor(Func<bool> condition, string what) => HangGuard.Until(() =>
        {
            if (condition()) return true;
            Tick();
            return false;
        }, what);

        // Selects a set in song select and waits until its preview is applied.
        private void Select(BeatmapSet set)
        {
            Call("RequestPreview", set, set.Difficulties[0]);
            WaitFor(() => ReferenceEquals(Field("currentBeatmapSet").GetValue(game), set)
                && (int)Field("previewAppliedGeneration").GetValue(game)! == (int)Field("previewGeneration").GetValue(game)!, "the selection to be applied");
        }

        private void RequireSound()
        {
            if (!library.Audio.IsInitialized) Assert.Ignore("BASS audio device not available in this test environment");
        }

        private void Key(Key key, ModifierKeys modifiers = ModifierKeys.None) => stack.KeyDown(new TimestampedKeyEvent(key, true, modifiers, 0));

        [Test]
        public void OpeningMusicTakesTheSoundingSongOverWithoutStartingItAgain()
        {
            RequireSound();
            Select(sets[0]);
            var track = SongSelectTrack!;

            Key(Veldrid.Key.M, ModifierKeys.Control);

            Assert.That((Screen.IsOpen, Player.IsListening, Player.CurrentKey), Is.EqualTo((true, true, "Alpha")));
            Assert.That(SongSelectTrack, Is.Null);
            Assert.That(track.IsPlaying, Is.True);

            Key(Veldrid.Key.M, ModifierKeys.Control);
            Assert.That((Screen.IsOpen, Player.IsListening), Is.EqualTo((false, true)), "it keeps playing in song select");
        }

        [Test]
        public void OpeningMusicBeforeANewSelectionHasLoadedTakesTheNewSong()
        {
            RequireSound();
            Select(sets[0]);

            Call("RequestPreview", sets[1], sets[1].Difficulties[0]);
            Call("OpenMusic");
            Assert.That(Player.IsListening, Is.False, "the sounding song is the one being left");

            WaitFor(() => Player.IsListening, "the player to take the new selection over");
            Assert.That(Player.CurrentKey, Is.EqualTo("Bravo"));
        }

        [Test]
        public void TheQueuesSongPlaysOnUntilAnotherSongIsSelected()
        {
            RequireSound();
            Select(sets[0]);
            Call("OpenMusic");
            Screen.Close();

            Select(sets[0]);
            Assert.That((Player.IsListening, SongSelectTrack), Is.EqualTo((true, (AudioTrack?)null)), "the same selection again");

            Select(sets[1]);
            Assert.That((Player.IsListening, Player.IsWaiting, Player.CurrentKey), Is.EqualTo((false, true, "Alpha")));
            Assert.That(SongSelectTrackKey, Is.EqualTo("Bravo"));
        }

        [Test]
        public void SelectingTheSongThePlayerPlaysKeepsItPlaying()
        {
            RequireSound();
            Select(sets[0]);
            Call("OpenMusic");
            Player.Play("Charlie", MusicTestLibrary.Keys(sets), MusicSource.All);
            WaitFor(() => Player.Deck == MusicDeck.Playing, "the player's song to play");
            Screen.Close();

            Select(sets[2]);

            Assert.That((Player.IsListening, SongSelectTrack), Is.EqualTo((true, (AudioTrack?)null)));
        }

        [Test]
        public void TheWaitingSongIsShownWithSongSelectsMusicHeldAndReleasedOnClosing()
        {
            RequireSound();
            Select(sets[0]);
            Call("OpenMusic");
            Screen.Close();
            Select(sets[1]);

            Call("OpenMusic");
            Assert.That((Player.CurrentKey, SongSelectMusic.Paused), Is.EqualTo(("Alpha", true)));
            var pausedByPlayer = typeof(Game).GetProperty("PausedByPlayer", BindingFlags.NonPublic | BindingFlags.Instance)!;
            Assert.That(pausedByPlayer.GetValue(game), Is.False, "the screen holds the music, not the player");

            Key(Veldrid.Key.Escape);
            Assert.That((Screen.IsOpen, SongSelectMusic.Paused, SongSelectTrack!.IsPlaying), Is.EqualTo((false, false, true)));

            Call("OpenMusic");
            Player.TogglePlay();
            WaitFor(() => Player.Deck == MusicDeck.Playing, "the player's song to play");
            Assert.That((Player.CurrentKey, SongSelectTrack), Is.EqualTo(("Alpha", (AudioTrack?)null)));
        }

        [Test]
        public void APlayClosesThePlayersTrackAndItsNextButtonCarriesOnAfterwards()
        {
            RequireSound();
            Select(sets[0]);
            Call("OpenMusic");
            Player.Add("Charlie");

            Call("SwitchBeatmap", sets[1], sets[1].Difficulties[0], true, PlayStart.First);

            Assert.That((Screen.IsOpen, Player.Owner, Player.Deck), Is.EqualTo((false, MusicOwner.AfterPlay, MusicDeck.Stopped)));

            // Results lead back to song select, where the played song goes on.
            Set("currentScreen", ScreenState.SongSelect);
            Call("PlayerNext");
            WaitFor(() => Player.Deck == MusicDeck.Playing, "the player's song to play");

            Assert.That((Player.CurrentKey, SongSelectTrack), Is.EqualTo(("Charlie", (AudioTrack?)null)));
        }

        [Test]
        public void APlayOfAChartWithoutMusicLeavesTheNextButtonWithTheQueue()
        {
            Listen();
            Player.Add("Charlie");
            // As a key-sounded chart, which has no music file of its own.
            var keySounded = library.Song("Delta");
            keySounded.AudioFilePath = "";
            Call("SwitchBeatmap", keySounded, keySounded.Difficulties[0], true, PlayStart.First);
            Set("activeGameMode", new VsrgGameMode(Get<SkinManager>("skinManager"), library.Audio, Get<ScoreProcessor>("scoreProcessor")));
            Set("currentScreen", ScreenState.Results);

            Call("ReturnToSongSelect");

            Assert.That((Player.Owner, SongSelectTrack), Is.EqualTo((MusicOwner.AfterPlay, (AudioTrack?)null)),
                "coming back from the play leaves the next button with the queue");
            Call("PlayerNext");
            WaitFor(() => Player.Deck == MusicDeck.Playing, "the player's song to play");
            Assert.That(Player.CurrentKey, Is.EqualTo("Charlie"));
        }

        [Test]
        public void GoingBackToAChartThePlayerHasLeftStopsThePlayerForIt()
        {
            Listen();
            PlayerPlays("Bravo");
            // Bravo's load has begun, so it is the selection kept, while the chart up is still Alpha's.
            Call("RequestPreview", sets[1], sets[1].Difficulties[0]);
            Call("UpdatePreview", Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency + 10_000);
            Assert.That(PreviewApplied, Is.False);

            Call("SwitchBeatmap", sets[0], sets[0].Difficulties[0], false, PlayStart.First);

            Assert.That((Player.IsListening, SongSelectTrackKey), Is.EqualTo((false, "Alpha")), "never two songs at once");
        }

        [Test]
        public void TheHeadersHeartLikesAndItsTitleOpensTheScreen()
        {
            Select(sets[0]);

            Call("ClickSongSelect", new SongSelectHit(SongSelectHit.LikeSongAction, -1, default), null);
            Assert.That(Player.IsLiked("Alpha"), Is.True);

            Call("ClickSongSelect", new SongSelectHit(SongSelectHit.OpenMusicAction, -1, default), null);
            Assert.That(Screen.IsOpen, Is.True);
            Assert.That(Call("ActiveRailEntry"), Is.EqualTo(RailDestination.Music));

            Call("ClickSongSelect", new SongSelectHit(SongSelectHit.RailAction, MenuRail.IndexOf(RailDestination.Play), default), null);
            Assert.That(Screen.IsOpen, Is.False);
        }

        // A library of three songs listening to the first one, left on song select.
        private void Listen()
        {
            RequireSound();
            Select(sets[0]);
            Call("OpenMusic");
            Screen.Close();
        }

        private void PlayerPlays(string key)
        {
            Player.Play(key, MusicTestLibrary.Keys(sets), MusicSource.All);
            WaitFor(() => Player.Deck == MusicDeck.Playing, "the player's song to play");
        }

        private bool PreviewApplied => (int)Field("previewAppliedGeneration").GetValue(game)! == (int)Field("previewGeneration").GetValue(game)!;

        [Test]
        public void ComingBackFromAScoreCardLeavesThePlayerPlaying()
        {
            Listen();
            Set("activeGameMode", new VsrgGameMode(Get<SkinManager>("skinManager"), library.Audio, Get<ScoreProcessor>("scoreProcessor")));
            Set("currentScreen", ScreenState.Results);

            Call("ReturnToSongSelect");

            Assert.That((Player.IsListening, Player.IsPlaying, SongSelectTrack), Is.EqualTo((true, true, (AudioTrack?)null)));
        }

        [Test]
        public void AScoreCardOpenedBeforeTheSelectionLoadedLeavesThePlayerPlaying()
        {
            Listen();
            Call("RequestPreview", sets[0], sets[0].Difficulties[0]);

            Call("SwitchBeatmap", sets[0], sets[0].Difficulties[0], false, PlayStart.First);

            Assert.That((Player.IsListening, SongSelectTrack), Is.EqualTo((true, (AudioTrack?)null)));
        }

        [Test]
        public void TheSongPlayerShowedInSongSelectStaysSelectedWhenTheQueueMovesOn()
        {
            Listen();
            PlayerPlays("Bravo");
            Select(sets[1]);

            PlayerPlays("Charlie");
            Select(sets[1]);

            Assert.That((Player.IsListening, Player.CurrentKey, SongSelectTrack), Is.EqualTo((true, "Charlie", (AudioTrack?)null)));
        }

        [Test]
        public void ASongThatEndsWhileItsSelectionLoadsGoesOnIntoTheNextOne()
        {
            Listen();
            PlayerPlays("Bravo");
            Call("RequestPreview", sets[1], sets[1].Difficulties[0]);
            // The load starts without music of its own, since the player plays this song.
            Call("UpdatePreview", Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency + 10_000);
            Assert.That(PreviewApplied, Is.False);

            Player.Next();
            WaitFor(() => PreviewApplied && Player.Deck != MusicDeck.Loading, "the selection and the next song to load");

            Assert.That((Player.IsListening, Player.Deck, Player.CurrentKey), Is.EqualTo((true, MusicDeck.Playing, "Charlie")));
        }

        [Test]
        public void ASelectionThatChangesUnderTheMusicScreenLeavesItPlaying()
        {
            Listen();
            Call("OpenMusic");

            // As a chart dropped on the window or a rescan selects it.
            Select(sets[2]);
            Assert.That((Screen.IsOpen, Player.IsListening, Player.CurrentKey, SongSelectTrack), Is.EqualTo((true, true, "Alpha", (AudioTrack?)null)));

            Screen.Close();
            PlayerPlays("Bravo");
            Select(sets[2]);
            Assert.That((Player.IsListening, SongSelectTrack), Is.EqualTo((true, (AudioTrack?)null)), "it is the selection now");
        }

        [Test]
        public void AMapPlayedWhileThePlayerIsFasterStillPlaysAtItsOwnSpeed()
        {
            Listen();
            Player.SetSpeed(2.0);

            Call("SwitchBeatmap", sets[1], sets[1].Difficulties[0], true, PlayStart.First);

            Assert.That(SongSelectTrack!.Rate, Is.EqualTo(1.0));
        }

        [Test]
        public void AHeaderNextWithNothingLeftInTheQueuePicksFromSongSelect()
        {
            Listen();
            Player.Queue.Repeat = RepeatMode.Off;
            PlayerPlays("Charlie");
            Call("SwitchBeatmap", sets[0], sets[0].Difficulties[0], true, PlayStart.First);
            Set("currentScreen", ScreenState.SongSelect);
            var list = Get<ChartList>("chartList");
            list.PopulateBeatmaps(sets, sets[0].Difficulties[0]);
            var picked = new List<BeatmapSet>();
            list.OnDifficultySelected += (set, _) => picked.Add(set);

            Call("PlayerNext");

            Assert.That(picked, Has.Count.EqualTo(1));
            Assert.That(picked[0], Is.Not.SameAs(sets[0]));
        }

        [Test]
        public void UndoingTheClearedQueueFromTheKeyboardTakesItsMessageDown()
        {
            var toasts = Get<NotificationOverlay>("notificationOverlay");
            Player.Add("Alpha");
            Call("OpenMusic");
            WaitFor(() => Screen.Rows.Count == 3, "the songs to be listed");
            for (int i = 0; i < 40 && Screen.Focus != MusicFocus.Clear; i++) Key(Veldrid.Key.Tab);
            Key(Veldrid.Key.Enter);
            Assert.That((Player.Queue.UpNext.Count, toasts.HasActionToast), Is.EqualTo((0, true)));

            Key(Veldrid.Key.Z, ModifierKeys.Control);

            Assert.That((Player.Queue.UpNext.Count, toasts.HasActionToast), Is.EqualTo((1, false)));
        }

        [Test]
        public void SettingsModsAndProfileOpenedOverTheScreenCloseIt()
        {
            using var profile = new ProfileScreen(new ProfileScreenEnvironment { LoadSummary = (_, token) => new TaskCompletionSource<ProfileModeSummary>().Task.WaitAsync(token) });
            Set("profileScreen", profile);
            var host = (IGameInputHost)Activator.CreateInstance(typeof(Game).GetNestedType("InputHost", BindingFlags.NonPublic)!, game)!;
            bool SidebarOpen() => Get<bool>("settingsSidebarOpen");

            Call("OpenMusic");
            Key(Veldrid.Key.O, ModifierKeys.Control);
            Assert.That((Screen.IsOpen, SidebarOpen()), Is.EqualTo((false, true)));

            Call("OpenMusic");
            Assert.That((Screen.IsOpen, SidebarOpen()), Is.EqualTo((true, false)));
            Key(Veldrid.Key.P, ModifierKeys.Control);
            Assert.That((Screen.IsOpen, profile.IsOpen), Is.EqualTo((false, true)));

            Call("OpenMusic");
            Assert.That((Screen.IsOpen, profile.IsOpen), Is.EqualTo((true, false)));
            host.OpenMods();
            Assert.That((Screen.IsOpen, Get<ModSelectScreen>("modSelect").IsOpen), Is.EqualTo((false, true)));
        }

        [Test]
        public void TheListBehindTheMoreTabClosesWhenTheScreenOpens()
        {
            var songSelect = Get<SongSelectScreen>("songSelectScreen");
            var more = new SongSelectHit(SongSelectHit.ModeMoreAction, -1, new RectangleF(300f, 16f, 70f, 32f));
            var drawn = typeof(SongSelectScreen).GetField("drawn", BindingFlags.NonPublic | BindingFlags.Instance)!;
            drawn.SetValue(songSelect, Activator.CreateInstance(drawn.FieldType, new[] { more }, Array.Empty<ChartListItem>(), null));
            songSelect.PressModeMenu(new Vector2(335f, 32f), out _);
            Assert.That(songSelect.IsModeMenuOpen, Is.True);

            Key(Veldrid.Key.M, ModifierKeys.Control);
            Assert.That(Screen.IsOpen, Is.True);
            Key(Veldrid.Key.Escape);

            Assert.That((Screen.IsOpen, songSelect.IsModeMenuOpen), Is.EqualTo((false, false)), "no list left open in song select");
        }

        [Test]
        public void MusicPressedBesideTheSettingsPageClosesThePage()
        {
            var skins = Get<SkinManager>("skinManager");
            Set("settingsScreen", new SettingsScreen(settingsEnvironment, () => { }, (_, _) => { }));
            Set("currentSkinEditor", new SkinEditorScreen(
                new SkinEditorEnvironment(skins, Path.Combine(library.Root, "exports"), () => false, (_, _) => { }), () => { }));
            Call("OpenSettings");
            Assert.That(Get<bool>("settingsOpen"), Is.True);

            Call("OpenFromRail", MenuRail.IndexOf(RailDestination.Music));

            Assert.That((Screen.IsOpen, Get<bool>("settingsOpen"), Call("ActiveRailEntry")), Is.EqualTo((true, false, RailDestination.Music)));
        }

        [Test]
        public void TheHeadersHeartAndTitleAreWhereTheyAreDrawn()
        {
            Select(sets[0]);
            var box = new RectangleF(300f, 980f, 520f, 72f);
            var model = new NowPlaying("Alpha", "The Lantern Club", 0, 60_000, MusicPlayerState.Playing, CanPrevious: true, CanNext: true)
            {
                Cover = new PlayerCover(null, false, 1),
                Liked = false,
                CanOpen = true
            };
            var hits = MusicPlayerBar.HitRegions(box, model);
            MusicPlayerHit At(float x, float y) => hits.Single(h => h.Rect.Contains(new Vector2(x, y)));
            var heart = At(box.Right - 23f, box.Y + box.Height / 2f);
            var cover = At(box.X + 30f, box.Y + box.Height / 2f);
            var title = At(cover.Rect.Right + 150f, box.Y + 14f);

            Call("ClickSongSelect", SongSelectHit.OfPlayer(heart), null);
            Assert.That((Player.IsLiked("Alpha"), Screen.IsOpen), Is.EqualTo((true, false)));

            foreach (var opener in new[] { title, cover })
            {
                Call("ClickSongSelect", SongSelectHit.OfPlayer(opener), null);
                Assert.That(Screen.IsOpen, Is.True);
                Screen.Close();
            }
        }

        [Test]
        public void TypingOnTheScreenSearchesItAndNotSongSelect()
        {
            Key(Veldrid.Key.M, ModifierKeys.Control);
            WaitFor(() => Screen.Rows.Count == 3, "the songs to be listed");

            stack.Text('b');

            Assert.That((Screen.Query, Get<string>("searchQuery")), Is.EqualTo(("b", "")));
            Key(Veldrid.Key.Escape);
            Assert.That((Screen.IsOpen, Screen.Query), Is.EqualTo((true, "")));
            Key(Veldrid.Key.Escape);
            Assert.That(Screen.IsOpen, Is.False);
        }

        private MusicLibraryState LibraryShown
        {
            get
            {
                object published = typeof(MusicScreen).GetField("published", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(Screen)!;
                return ((MusicViewModel)published.GetType().GetProperty("Model")!.GetValue(published)!).Library;
            }
        }

        // A player's first song folder is read when the library, still without songs, has long been shown.
        [TestCase(true, true, MusicLibraryState.Loading)]
        [TestCase(true, false, MusicLibraryState.Loading)]
        [TestCase(false, false, MusicLibraryState.Loading)]
        [TestCase(false, true, MusicLibraryState.Empty)]
        public void ALibraryWithoutSongsIsEmptyOnlyOnceNothingIsRead(bool reading, bool shownBefore, MusicLibraryState expected)
        {
            Player.LibraryLoaded([], everyFolderPresent: true);
            WaitFor(() => Player.Library!.Songs.Count == 0, "the library without songs to be listed");
            Set("libraryLoading", reading);
            Set("libraryApplied", shownBefore);

            Key(Veldrid.Key.M, ModifierKeys.Control);
            Tick();

            Assert.That(LibraryShown, Is.EqualTo(expected));
        }

        [Test]
        public void SongsStayListedWhileTheLibraryIsReadAgain()
        {
            Set("libraryLoading", true);

            Key(Veldrid.Key.M, ModifierKeys.Control);
            WaitFor(() => Screen.Rows.Count == 3, "the songs to be listed");

            Assert.That(LibraryShown, Is.EqualTo(MusicLibraryState.Ready));
        }

        [Test]
        public void ClosingTheGameWaitsForAReadOfThePlays()
        {
            using var reading = new ManualResetEventSlim();
            using var goOn = new ManualResetEventSlim();
            Player.Dispose();
            Set("musicPlayer", new MusicPlayer(new MusicPlayerEnvironment
            {
                Load = (_, _) => null,
                LoadPlays = () =>
                {
                    reading.Set();
                    HangGuard.Wait(goOn, "the test to let the read go on");
                    return new Dictionary<string, ChartPlays>();
                }
            }));
            Player.RefreshPlays();
            HangGuard.Wait(reading, "the read to begin");

            var closing = Task.Run(game.Dispose);
            bool closedEarly = closing.Wait(200);
            goOn.Set();
            HangGuard.Wait("the game to close", closing);

            Assert.That(closedEarly, Is.False, "the database would close under the read");
            game = new Game(new StorageLocation(library.Root, StorageKind.Temporary));
        }

        [Test]
        public void TheQueueIsSavedWhenTheGameCloses()
        {
            RequireSound();
            Player.Add("Bravo");

            game.Dispose();

            using var database = OpenRtDatabase.Open(Path.Combine(library.Root, "data"));
            Assert.That(new MusicStore(database).LoadQueue().UpNext.Select(s => s.Key), Is.EqualTo(new[] { "Bravo" }));
            game = new Game(new StorageLocation(library.Root, StorageKind.Temporary));
        }
    }
}
