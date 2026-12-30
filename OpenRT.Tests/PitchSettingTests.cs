using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using ManagedBass;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Formats;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Autoplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Recording;
using OpenRT.Gameplay.Replay;
using OpenRT.Gameplay.Scoring;
using OpenRT.Rating;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Timing;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// End-to-end coverage for the persisted Keep pitch setting across settings persistence, settings UI,
    /// song select previews, music player tracks, live gameplay, key-sounded charts, and watched replays.
    /// </summary>
    [TestFixture]
    public class PitchSettingTests
    {
        private MusicTestLibrary library = null!;
        private List<BeatmapSet> sets = null!;
        private BeatmapSet bms = null!;
        private string dataDir = "";
        private SkinManager skins = null!;
        private ModManager mods = null!;
        private SettingsEnvironment settingsEnv = null!;
        private SettingsScreen settingsPage = null!;
        private SettingsSidebar settingsSidebar = null!;
        private Game game = null!;

        [SetUp]
        public void SetUp()
        {
            library = new MusicTestLibrary();
            sets = library.Songs("Alpha", "Bravo");
            bms = BmsTestSong.Write(Path.Combine(library.Root, "bms"));
            sets.Add(bms);

            dataDir = Path.Combine(library.Root, "data");
            Directory.CreateDirectory(dataDir);
            skins = new SkinManager(Path.Combine(dataDir, "Skins"));
            mods = new ModManager();
            settingsEnv = new SettingsEnvironment(
                skins, library.Audio, () => new[] { "default" }, () => "default", _ => { }, () => true, () => { }, () => { });
            settingsPage = new SettingsScreen(settingsEnv, () => { });
            settingsSidebar = new SettingsSidebar(settingsEnv, () => { }, (_, _) => { });

            var database = OpenRtDatabase.Open(dataDir);
            var writes = new DatabaseWriteQueue(database);
            var scores = new ScoreProcessor();
            var playfield = new PlayfieldDrawable(skins, library.Audio, scores);
            var ratingCache = new RatingCache(new RatingStore(database, writes), persist: false);
            var shownRatings = new ShownRatings(ratingCache, new OdOverrideRatings());

            game = new Game(new StorageLocation(dataDir, StorageKind.Temporary));
            Set("skinManager", skins);
            Set("audioManager", library.Audio);
            Set("modManager", mods);
            Set("modSelect", new ModSelectScreen(mods, skins.RhythmJudgeLevel));
            Set("songSelectScreen", new SongSelectScreen(dataDir));
            Set("settingsSidebar", settingsSidebar);
            Set("chartList", new ChartList());
            Set("scoreProcessor", scores);
            var autoplay = new AutoplayEngine(playfield, library.Audio, scores);
            Set("playfield", playfield);
            Set("autoplay", autoplay);
            Set("typingGameMode", new TypingGameMode(playfield, autoplay, scores, Get<ReplayRecorder>("replayRecorder")));
            Set("notificationOverlay", new NotificationOverlay(_ => UiSkin.CreateDefault()));
            Set("database", database);
            Set("dbWriteQueue", writes);
            Set("playStore", new PlayStore(database, writes));
            Set("ratingCache", ratingCache);
            Set("shownRatings", shownRatings);
            Set("loadedBeatmaps", sets);
            Set("libraryApplied", true);
            Set("ratingsPausedForPlay", true);
            Call("CreateMusic");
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

        private AudioTrack? Track => (AudioTrack?)Field("currentTrack").GetValue(game);
        private ChartSoundLoader Sounds => Get<ChartSoundLoader>("chartSoundLoader");
        private MusicPlayer Player => Get<MusicPlayer>("musicPlayer");
        private bool Waiting => Get<bool>("awaitingSounds");

        private void RequireSound()
        {
            if (!library.Audio.IsInitialized)
                Assert.Ignore("BASS audio device not available in this test environment");
        }

        private void Tick()
        {
            double now = Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;
            Get<LeadInClock?>("leadIn")?.Update();
            Call("UpdatePreview", now + 10_000);
            Call("UpdateChartSounds");
            Call("UpdateMusic", now);
            Call("UpdateSongMusic", now);
        }

        private void WaitFor(Func<bool> condition, string what) => HangGuard.Until(() =>
        {
            if (condition()) return true;
            Tick();
            return false;
        }, what);

        private bool Applied(BeatmapSet set) =>
            ReferenceEquals(Field("currentBeatmapSet").GetValue(game), set)
            && Get<int>("previewAppliedGeneration") == Get<int>("previewGeneration");

        private void Select(BeatmapSet set)
        {
            Call("RequestPreview", set, set.Difficulties[0]);
            WaitFor(() => Applied(set), "the selection to be applied");
        }

        private static void AssertBassPitchMode(AudioTrack track, double expectedRate, bool expectedPreservePitch)
        {
            Assert.That(track.Rate, Is.EqualTo(expectedRate).Within(1e-6));
            Assert.That(track.PreservePitch, Is.EqualTo(expectedPreservePitch));
            Assert.That(Bass.ChannelGetInfo(track.ChannelHandle, out var info), Is.True);
            Assert.That(Bass.ChannelGetAttribute(track.ChannelHandle, ChannelAttribute.Tempo, out float tempo), Is.True);
            Assert.That(Bass.ChannelGetAttribute(track.ChannelHandle, ChannelAttribute.Frequency, out float freq), Is.True);
            if (expectedPreservePitch)
            {
                Assert.That(tempo, Is.EqualTo((float)((expectedRate - 1.0) * 100.0)).Within(0.1f));
                Assert.That(freq, Is.EqualTo((float)info.Frequency).Within(1f));
            }
            else
            {
                Assert.That(tempo, Is.EqualTo(0f).Within(0.1f));
                Assert.That(freq, Is.EqualTo((float)(info.Frequency * expectedRate)).Within(2f));
            }
        }

        [Test]
        public void DefaultIsKeepPitchAndPersistsThroughSettingsStore()
        {
            Assert.That(library.Audio.PreservePitch.Value, Is.True);
            Assert.That(game.PreservePitch, Is.True);

            string storeDir = Path.Combine(library.Root, "store");
            Directory.CreateDirectory(storeDir);

            using (var store = new SettingsStore(storeDir))
            using (var first = new AudioManager(AudioManager.NoSoundDevice))
            {
                store.Bind("audio.preservePitch", first.PreservePitch);
                Assert.That(first.PreservePitch.Value, Is.True);
                first.PreservePitch.Value = false;
                store.Flush();
            }

            using (var reopened = new SettingsStore(storeDir))
            using (var second = new AudioManager(AudioManager.NoSoundDevice))
            {
                reopened.Bind("audio.preservePitch", second.PreservePitch);
                Assert.That(second.PreservePitch.Value, Is.False);
                second.PreservePitch.Value = true;
                reopened.Flush();
            }

            using (var finalStore = new SettingsStore(storeDir))
            using (var third = new AudioManager(AudioManager.NoSoundDevice))
            {
                finalStore.Bind("audio.preservePitch", third.PreservePitch);
                Assert.That(third.PreservePitch.Value, Is.True);
            }
        }

        [Test]
        public void BindSettingsPersistsAndRestoresPreservePitchOnGame()
        {
            Call("BindSettings");
            Assert.That(game.PreservePitch, Is.True);

            library.Audio.PreservePitch.Value = false;
            Get<SettingsStore>("settings").Flush();
            Assert.That(game.PreservePitch, Is.False);

            // A fresh AudioManager bound to the same data folder restores false.
            using var nextStore = new SettingsStore(dataDir);
            using var nextAudio = new AudioManager(AudioManager.NoSoundDevice);
            nextStore.Bind("audio.preservePitch", nextAudio.PreservePitch);
            Assert.That(nextAudio.PreservePitch.Value, Is.False);
        }

        [Test]
        public void KeepPitchAppearsInAudioSettingsAndTogglesFromPageAndSidebar()
        {
            var pageAudio = settingsPage.Settings.Where(s => s.Section == Texts.Settings.SectionSound()).Select(s => s.Label).ToList();
            var sidebarAudio = settingsSidebar.Settings.Where(s => s.Section == Texts.Settings.SectionSound()).Select(s => s.Label).ToList();

            Assert.That(pageAudio, Does.Contain(Texts.Settings.KeepPitch()));
            Assert.That(sidebarAudio, Does.Contain(Texts.Settings.KeepPitch()));

            // Toggle off from SettingsScreen by keyboard.
            settingsPage.SelectSection(Texts.Settings.SectionSound());
            for (int i = 0; i < 10 && settingsPage.FocusedRow != Texts.Settings.KeepPitch(); i++)
                settingsPage.HandleKey(Key.Down, ModifierKeys.None);
            Assert.That(settingsPage.FocusedRow, Is.EqualTo(Texts.Settings.KeepPitch()));
            settingsPage.HandleKey(Key.Enter, ModifierKeys.None);
            Assert.That(library.Audio.PreservePitch.Value, Is.False);
            Assert.That(game.PreservePitch, Is.False);

            // Toggle back on from SettingsSidebar by keyboard.
            settingsSidebar.SelectSection(Texts.Settings.SectionSound());
            for (int i = 0; i < 10 && settingsSidebar.FocusedRow != Texts.Settings.KeepPitch(); i++)
                settingsSidebar.HandleKey(Key.Down, ModifierKeys.None);
            Assert.That(settingsSidebar.FocusedRow, Is.EqualTo(Texts.Settings.KeepPitch()));
            settingsSidebar.HandleKey(Key.Enter, ModifierKeys.None);
            Assert.That(library.Audio.PreservePitch.Value, Is.True);
            Assert.That(game.PreservePitch, Is.True);

            // Search finds the setting by label and keywords.
            foreach (string query in new[] { "pitch", "nightcore", "daycore" })
            {
                settingsPage.SetQuery(query);
                Assert.That(settingsPage.FocusedRow, Is.EqualTo(Texts.Settings.KeepPitch()), $"query '{query}'");
                settingsSidebar.SetQuery(query);
                Assert.That(settingsSidebar.FocusedRow, Is.EqualTo(Texts.Settings.KeepPitch()), $"sidebar query '{query}'");
            }
        }

        [Test]
        public void TogglingKeepPitchUpdatesPlayingSongSelectPreviewImmediately()
        {
            RequireSound();
            game.SetPlaybackRatePermille(1500);
            Select(sets[0]);
            Assert.That(Track, Is.Not.Null);
            AssertBassPitchMode(Track!, 1.5, expectedPreservePitch: true);

            library.Audio.PreservePitch.Value = false;
            AssertBassPitchMode(Track!, 1.5, expectedPreservePitch: false);

            library.Audio.PreservePitch.Value = true;
            AssertBassPitchMode(Track!, 1.5, expectedPreservePitch: true);
        }

        [Test]
        public void TogglingKeepPitchUpdatesMusicPlayerTrackImmediately()
        {
            RequireSound();
            Player.LibraryLoaded(sets, everyFolderPresent: true);
            WaitFor(() => Player.Library != null, "music library to load");
            Player.SetSpeed(1.5);
            Player.Play("Alpha", MusicTestLibrary.Keys(sets), MusicSource.All);
            WaitFor(() => Player.Deck == MusicDeck.Playing, "music player track to play");

            AudioTrack playing = (AudioTrack)typeof(MusicPlayer).GetField("track", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(Player)!;
            AssertBassPitchMode(playing, 1.5, expectedPreservePitch: true);

            library.Audio.PreservePitch.Value = false;
            AssertBassPitchMode(playing, 1.5, expectedPreservePitch: false);

            library.Audio.PreservePitch.Value = true;
            AssertBassPitchMode(playing, 1.5, expectedPreservePitch: true);
        }

        [Test]
        public void GameplayAndKeySoundsUsePitchSettingAndRebuildWhenToggled()
        {
            RequireSound();
            game.SetPlaybackRatePermille(1500);
            library.Audio.PreservePitch.Value = false;

            Call("StartGameplay", bms, bms.Difficulties[0], PlayStart.First);
            WaitFor(() => !Waiting, "key sounds to load with pitch following speed");

            Assert.That(Sounds.Bank, Is.Not.Null);
            Assert.That((Sounds.Bank!.Rate, Sounds.Bank.PreservePitch), Is.EqualTo((1.5, false)));
            AssertBassPitchMode(Track!, 1.5, expectedPreservePitch: false);

            // Toggling Keep pitch while in gameplay updates the track immediately and rebuilds the bank.
            library.Audio.PreservePitch.Value = true;
            AssertBassPitchMode(Track!, 1.5, expectedPreservePitch: true);
            WaitFor(() => Sounds.Bank is { PreservePitch: true }, "key sounds to rebuild with keep pitch");
            Assert.That(Sounds.Bank!.Rate, Is.EqualTo(1.5));
        }

        [Test]
        public void SongSelectKeySoundedChartRebuildsBankWhenPitchToggled()
        {
            RequireSound();
            game.SetPlaybackRatePermille(1500);
            Select(bms);
            WaitFor(() => Track != null && Sounds.Bank is { PreservePitch: true }, "preview mix and bank at 1.5x keep pitch");
            AssertBassPitchMode(Track!, 1.5, expectedPreservePitch: true);

            library.Audio.PreservePitch.Value = false;
            AssertBassPitchMode(Track!, 1.5, expectedPreservePitch: false);
            WaitFor(() => Sounds.Bank is { PreservePitch: false }, "bank to rebuild with pitch following speed");
            Assert.That(Sounds.Bank!.Rate, Is.EqualTo(1.5));
        }

        [Test]
        public void WatchedReplayUsesViewersPitchSettingAndLiveTogglesIgnoreLegacyModStrings()
        {
            RequireSound();
            BeatmapSet song = sets[0];
            BeatmapDifficulty chart = song.Difficulties[0];
            chart.IsLoaded = true;
            Assert.That(VsrgRulesetRegistry.TryGet(OrtrReplay.RulesetVsrgContinuous, out var ruleset), Is.True);
            var replay = new OrtrReplay
            {
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = new byte[32],
                Ruleset = OrtrReplay.RulesetVsrgContinuous,
                RulesVersion = ruleset!.RulesVersion,
                KeyCount = chart.KeyCount,
                Mods = new List<string> { "double-time" },
                RatePermille = 1500,
                Events = new List<OrtrEvent>()
            };
            var player = new ReplayPlayer(replay);

            // Viewer has Keep pitch OFF: replay starts with pitch following speed despite "double-time" in Mods.
            library.Audio.PreservePitch.Value = false;
            Call("BeginReplayGameplay", player, null, song, chart, PlayStart.First);
            Assert.That(Track, Is.Not.Null);
            AssertBassPitchMode(Track!, 1.5, expectedPreservePitch: false);

            // Viewer toggles Keep pitch ON during replay: track switches immediately while keeping replay speed (1.5x).
            library.Audio.PreservePitch.Value = true;
            AssertBassPitchMode(Track!, 1.5, expectedPreservePitch: true);
        }

        [Test]
        public void WatchedKeySoundedReplayUsesViewersPitchSetting()
        {
            RequireSound();
            var recorder = new ReplayRecorder();
            var live = new VsrgGameMode(skins, new RecordingSamplePlayer(), new ScoreProcessor());
            live.BeginSession(new GameModeSessionConfig
            {
                Set = bms,
                Difficulty = bms.Difficulties[0],
                PlaybackRate = 1.5,
                ReplayRecorder = recorder,
                RecordReplay = true,
                VsrgRulesetId = OrtrReplay.RulesetVsrgContinuous
            });
            var replay = new ReplayPlayer(live.Finish(8000, 8000)!);

            library.Audio.PreservePitch.Value = false;
            Call("BeginReplayGameplay", replay, null, bms, bms.Difficulties[0], PlayStart.First);
            WaitFor(() => !Waiting, "replay key sounds to load");

            Assert.That(Sounds.Bank, Is.Not.Null);
            Assert.That((Sounds.Bank!.Rate, Sounds.Bank.PreservePitch), Is.EqualTo((1.5, false)));
            AssertBassPitchMode(Track!, 1.5, expectedPreservePitch: false);

            library.Audio.PreservePitch.Value = true;
            AssertBassPitchMode(Track!, 1.5, expectedPreservePitch: true);
        }
    }
}
