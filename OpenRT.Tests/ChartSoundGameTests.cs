using System.Diagnostics;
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
using OpenRT.Input;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Timing;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT.Tests
{
    /// <summary>
    /// A key-sounded song in the game itself: its preview in song select, the wait at the start of a play, retries, autoplay
    /// and replays, with the game's own selection and play code on the silent device.
    /// </summary>
    [TestFixture]
    public class ChartSoundGameTests
    {
        // The song's last sound ends here; its music file, which is one of its sounds, is 100 ms long.
        private const double MixLengthMs = 6100;

        private MusicTestLibrary library = null!;
        private List<BeatmapSet> sets = null!;
        private BeatmapSet bms = null!;
        private Game game = null!;
        private ModManager mods = null!;
        private SkinManager skins = null!;

        [SetUp]
        public void SetUp()
        {
            library = new MusicTestLibrary();
            if (!library.Audio.IsInitialized) Assert.Ignore("BASS audio device not available in this test environment");
            sets = library.Songs("Alpha", "Bravo");
            bms = BmsTestSong.Write(Path.Combine(library.Root, "bms"));
            sets.Add(bms);

            string dir = Path.Combine(library.Root, "data");
            Directory.CreateDirectory(dir);
            skins = new SkinManager(Path.Combine(dir, "Skins"));
            mods = new ModManager();
            var settings = new SettingsEnvironment(skins, library.Audio, () => new[] { "default" }, () => "default", _ => { }, () => true, () => { }, () => { });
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
            Set("loadedBeatmaps", sets);
            Set("libraryApplied", true);
            // The workers a play pauses are not there, so the game is told that they are paused already.
            Set("ratingsPausedForPlay", true);
            Call("CreateMusic");
        }

        [TearDown]
        public void TearDown()
        {
            game?.Dispose();
            library.Dispose();
        }

        private static FieldInfo Field(string name) => typeof(Game).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!;

        private void Set(string name, object value) => Field(name).SetValue(game, value);

        private T Get<T>(string name) => (T)Field(name).GetValue(game)!;

        private object? Call(string method, params object?[] arguments) =>
            typeof(Game).GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(game, arguments);

        private AudioTrack? Track => (AudioTrack?)Field("currentTrack").GetValue(game);
        private LeadInClock? LeadIn => (LeadInClock?)Field("leadIn").GetValue(game);
        private ChartSoundLoader Sounds => Get<ChartSoundLoader>("chartSoundLoader");
        private bool Waiting => Get<bool>("awaitingSounds");
        private VsrgGameMode Mode => Get<VsrgGameMode>("vsrgGameMode");

        private void Tick()
        {
            double now = Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;
            LeadIn?.Update();
            // Later than the selection's delay, so that a selection is loaded at once.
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

        private void Start() => Call("StartGameplay", bms, bms.Difficulties[0], PlayStart.First);

        private static List<double> OnsetTimes(byte[] music) =>
            ChartSoundLoaderTests.Onsets(ChartSoundLoaderTests.Render(music, 1.0, true)).Select(frame => Math.Round(frame / 44.1)).ToList();

        [Test]
        public void SongSelectPlaysAKeySoundedSongsMixAndNeverItsMusicFile()
        {
            Assert.That(bms.AudioFilePath, Is.Not.Null);
            Select(sets[0]);
            AudioTrack before = Track!;

            Call("RequestPreview", bms, bms.Difficulties[0]);
            // The selection is applied before its mix is made: the player shows a song that is loading.
            double now = Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;
            HangGuard.Until(() =>
            {
                Call("UpdatePreview", now + 10_000);
                return Applied(bms);
            }, "the selection to be applied");
            Assert.That(Track, Is.Null, "no file of the set is opened");
            Call("UpdateSongMusic", now);
            Assert.That(Get<bool>("musicLoading"), Is.True);

            WaitFor(() => Track != null, "the mix to be made");

            Assert.That(Track!.Length, Is.EqualTo(MixLengthMs).Within(1.0));
            Assert.That(Track.IsPlaying, Is.True);
            Assert.That(Track, Is.Not.SameAs(before));
            Assert.That(Get<string>("currentTrackSetKey"), Is.EqualTo(bms.SetKey));
        }

        [Test]
        public void AKeySoundedChartWhoseClipCannotBeDecodedPlaysItsSounds()
        {
            string clip = Path.Combine(library.Root, "broken.wav");
            File.WriteAllText(clip, "not a sound");
            bms.Difficulties[0].Song = new DifficultySong { ClipName = "broken.wav", ClipPath = clip };

            Call("RequestPreview", bms, bms.Difficulties[0]);
            WaitFor(() => Applied(bms) && Track != null, "the mix to stand in for the clip");

            Assert.That(Track!.Length, Is.EqualTo(MixLengthMs).Within(1.0));
        }

        [Test]
        public void APlayWaitsWithItsClockHeldUntilTheSoundsAreThere()
        {
            Start();

            Assert.That((Waiting, LeadIn!.Paused, Track), Is.EqualTo((true, true, (AudioTrack?)null)));
            Assert.That(Get<ScreenState>("currentScreen"), Is.EqualTo(ScreenState.Gameplay));
            double held = LeadIn.CurrentTime;
            Assert.That(held, Is.LessThan(0));
            Assert.That((bool)Call("TrySkipIntro")!, Is.False);

            WaitFor(() => !Waiting, "the sounds to load");

            Assert.That(LeadIn!.Paused, Is.False);
            Assert.That(Track!.Length, Is.EqualTo(MixLengthMs).Within(1.0));
            Assert.That(OnsetTimes(Sounds.Music!), Is.EqualTo(BmsTestSong.BackgroundTimes), "the notes are left to the player");
        }

        [Test]
        public void APressInThePlayIsHeardAsTheNotesSound()
        {
            Start();
            WaitFor(() => !Waiting, "the sounds to load");
            VsrgGameMode mode = Mode;
            HitNote note = mode.ActiveDifficulty!.Notes[0];
            int sample = Sounds.Bank!.SampleHandle(note.Sound!.SoundId);

            mode.HandleColumnPress(note.Column, note.StartTime.Ticks);

            Assert.That(Bass.SampleGetChannels(sample), Is.Not.Null.And.Not.Empty);

            Call("PausePlay");
            Assert.That(Bass.SampleGetChannels(sample), Is.Null.Or.Empty, "a pause silences it");
        }

        [Test, NonParallelizable]
        public void APlayIsPausedWhenTheSoundOutputStops()
        {
            Start();
            WaitFor(() => !Waiting, "the sounds to load");
            Call("WatchSoundOutput", 1000.0);
            Assert.That(Get<bool>("paused"), Is.False);

            Bass.CurrentDevice = library.Audio.Device;
            // What BASS does to a device that goes away.
            Assert.That(Bass.Pause(), Is.True);
            try
            {
                Call("WatchSoundOutput", 2000.0);

                Assert.That((Get<bool>("paused"), LeadIn!.Paused), Is.EqualTo((true, true)));
                Call("ResumePlay");
                Assert.That(LeadIn!.Paused, Is.False, "the output is back, and the play goes on when the player says so");
            }
            finally
            {
                Bass.Start();
            }
        }

        [Test, NonParallelizable]
        public void AChartOfSoundsWhoseOutputGoesWhileTheyLoadGetsItsMusicAfterAPause()
        {
            Start();
            HangGuard.Until(() =>
            {
                Sounds.Update();
                return Sounds.IsReady;
            }, "the sounds to be made");
            using var slow = new SlowOutput(library.Audio);
            Bass.CurrentDevice = library.Audio.Device;
            Assert.That(Bass.Pause(), Is.True);
            try
            {
                Call("WatchSoundOutput", 1000.0);
                slow.WaitForAttempt();
                Call("ResumePlay");
                Call("UpdateChartSounds");
                Assert.That((Waiting, LeadIn!.Paused, Track), Is.EqualTo((false, false, (AudioTrack?)null)), "the play goes on in silence");

                Call("PausePlay");
                slow.LetGo();
                Call("WatchSoundOutput", 1001.0);
                Assert.That(library.Audio.HasOutput, Is.True);
                Call("ResumePlay");

                Assert.That(Track, Is.Not.Null);
                Assert.That(Track!.Length, Is.EqualTo(MixLengthMs).Within(1.0));
            }
            finally
            {
                Bass.Start();
            }
        }

        [Test, NonParallelizable]
        public void AMixThatDidNotOpenWithoutAnOutputIsOpenedWhenOneIsBack()
        {
            byte[] header = MakeAMixThatCannotBeOpened();
            Call("UpdateChartSounds");
            Assert.That(Track, Is.Null);
            header.CopyTo(Sounds.Music!, 0);
            Bass.CurrentDevice = library.Audio.Device;
            Assert.That(Bass.Pause(), Is.True);

            Call("WatchSoundOutput", 1000.0);
            SlowOutput.WaitForTheEnd(library.Audio);
            Call("WatchSoundOutput", 1001.0);
            Assert.That(library.Audio.HasOutput, Is.True);
            HangGuard.Until(() =>
            {
                Call("UpdatePreview", Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency + 10_000);
                return Applied(bms);
            }, "the selection to be applied again");
            Call("UpdateChartSounds");

            Assert.That(Track, Is.Not.Null);
        }

        [Test, NonParallelizable]
        public void ARetryFallingBlackIsNotPausedByAStoppedOutput()
        {
            Start();
            WaitFor(() => !Waiting, "the sounds to load");
            Set("retryPending", true);

            Bass.CurrentDevice = library.Audio.Device;
            Assert.That(Bass.Pause(), Is.True);
            try
            {
                Call("WatchSoundOutput", 1000.0);

                Assert.That(Get<bool>("paused"), Is.False);
            }
            finally
            {
                Bass.Start();
            }
        }

        [Test]
        public void LaneKeysAreNotJudgedWhileThePlayWaits()
        {
            var host = (IGameInputHost)Activator.CreateInstance(typeof(Game).GetNestedType("InputHost", BindingFlags.NonPublic)!, game)!;
            skins.InitialDelayMs.Value = 0;
            Start();
            Veldrid.Key lane = Mode.KeybindMap!.GetBinding(0).PrimaryKey;

            host.PlayfieldKeyDown(new TimestampedKeyEvent(lane, true, Veldrid.ModifierKeys.None, 0));
            host.PlayfieldKeyUp(new TimestampedKeyEvent(lane, false, Veldrid.ModifierKeys.None, 0));
            WaitFor(() => !Waiting, "the sounds to load");

            Assert.That(Mode.Finish(8000, 8000)!.Events, Is.Empty);
        }

        [Test]
        public void ARetryStartsAtOnce()
        {
            Start();
            WaitFor(() => !Waiting, "the sounds to load");
            KeySoundBank bank = Sounds.Bank!;
            byte[] music = Sounds.Music!;

            Call("RetryPlay");

            Assert.That((Waiting, LeadIn!.Paused), Is.EqualTo((false, false)));
            Assert.That(Track!.Length, Is.EqualTo(MixLengthMs).Within(1.0));
            Assert.That(Sounds.Bank, Is.SameAs(bank));
            Assert.That(Sounds.Music, Is.SameAs(music));
        }

        [Test]
        public void APauseWhileWaitingHoldsThePlayUntilItIsClosed()
        {
            Start();
            Call("PausePlay");
            Call("ResumePlay");
            Assert.That((Waiting, LeadIn!.Paused), Is.EqualTo((true, true)), "closing the menu does not start a play without sounds");

            Call("PausePlay");
            WaitFor(() => !Waiting, "the sounds to load");
            Assert.That((Get<bool>("paused"), LeadIn!.Paused, Track!.IsPlaying), Is.EqualTo((true, true, false)));

            Call("ResumePlay");
            Assert.That(LeadIn.Paused, Is.False);
        }

        [Test]
        public void LeavingForAnotherSongStopsTheLoadAndFreesTheSounds()
        {
            Start();
            Call("ReturnToSongSelect");
            Assert.That(Waiting, Is.False);

            Select(sets[0]);
            Tick();

            Assert.That((Sounds.Bank, Sounds.Music), Is.EqualTo(((KeySoundBank?)null, (byte[]?)null)));
            Assert.That(Track!.Length, Is.Not.EqualTo(MixLengthMs).Within(1.0));
        }

        [Test]
        public void AnotherSpeedLoadsTheSoundsForThatSpeed()
        {
            Select(bms);
            WaitFor(() => Track != null, "the preview's mix");

            game.SetPlaybackRatePermille(1500);
            Start();
            Assert.That(Waiting, Is.True, "the note sounds are made again for the speed");
            WaitFor(() => !Waiting, "the sounds at 1.5x");

            Assert.That((Sounds.Bank!.Rate, Sounds.Bank.PreservePitch, Track!.Rate), Is.EqualTo((1.5, true, 1.5)));
            Assert.That(Track.Length, Is.EqualTo(MixLengthMs).Within(1.0), "the track keeps chart time");
        }

        [Test]
        public void SteppingSpeedOnSongSelectDoesNotRebuildKeySoundsUntilGameplayStarts()
        {
            Select(bms);
            WaitFor(() => Track != null && Sounds.Bank != null, "the preview's mix");
            KeySoundBank previewBank = Sounds.Bank!;
            int mixVersion = Sounds.MusicVersion;

            game.SetPlaybackRatePermille(1250);
            Tick();

            Assert.That(Sounds.Bank, Is.SameAs(previewBank), "key sounds are not rebuilt on Song Select speed changes");
            Assert.That(Sounds.MusicVersion, Is.EqualTo(mixVersion));
            Assert.That(Track!.Rate, Is.EqualTo(1.25).Within(0.001));

            Start();
            Assert.That(Waiting, Is.True, "gameplay start rebuilds key sounds for the chosen speed");
            WaitFor(() => !Waiting, "the sounds at 1.25x");
            Assert.That(Sounds.Bank!.Rate, Is.EqualTo(1.25).Within(0.001));
        }

        [Test]
        public void AnotherDifficultyTakesTheMusicOverWhereItIs()
        {
            BeatmapSet two = BmsTestSong.Write(Path.Combine(library.Root, "two"), secondChart: true);
            Select(two);
            WaitFor(() => Track != null, "the first difficulty's mix");
            AudioTrack first = Track!;
            first.CurrentTime = 1000;
            // Held, so that the position does not depend on how long the second mix takes.
            Call("TogglePlayerPause");

            Call("RequestPreview", two, two.Difficulties[1]);
            WaitFor(() => Track != null && !ReferenceEquals(Track, first), "the second difficulty's mix");

            Assert.That(Track!.Length, Is.EqualTo(8100).Within(1.0));
            Assert.That(Track.CurrentTime, Is.GreaterThanOrEqualTo(990).And.LessThan(3000), "it goes on, not back to the preview point at 3240");
            Assert.That(Get<SongSelectMusic>("songMusic").Paused, Is.True, "the player's pause holds");
        }

        [Test]
        public void ADifficultyWhoseSoundsCannotBeHadDoesNotKeepTheOneBeforeAsItsPreview()
        {
            BeatmapSet two = BmsTestSong.Write(Path.Combine(library.Root, "two"), secondChart: true);
            Select(two);
            WaitFor(() => Track != null, "the first difficulty's mix");
            foreach (string file in Directory.GetFiles(two.FolderPath, "*.wav")) File.Delete(file);

            Call("RequestPreview", two, two.Difficulties[1]);
            WaitFor(() => Applied(two) && Sounds.IsReady, "the second difficulty's load to give up");
            Tick();

            Assert.That(Track, Is.Null);
            Assert.That(Get<bool>("musicLoading"), Is.False, "nothing more is coming");
        }

        // The song's mix, made and not yet opened, without the header that makes it an audio file. Returns the header.
        private byte[] MakeAMixThatCannotBeOpened()
        {
            Call("RequestPreview", bms, bms.Difficulties[0]);
            HangGuard.Until(() =>
            {
                Call("UpdatePreview", Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency + 10_000);
                return Applied(bms);
            }, "the selection to be applied");
            Call("UpdateChartSounds");
            HangGuard.Until(() =>
            {
                Sounds.Update();
                return Sounds.IsReady;
            }, "the mix to be made");
            byte[] header = Sounds.Music![..44];
            Array.Clear(Sounds.Music!, 0, 44);
            return header;
        }

        [Test, NonParallelizable]
        public void AMixThatCannotBeOpenedIsTriedOnce()
        {
            MakeAMixThatCannotBeOpened();

            var log = new StringWriter();
            TextWriter console = Console.Out;
            Console.SetOut(TextWriter.Synchronized(log));
            try
            {
                for (int i = 0; i < 10; i++) Call("UpdateChartSounds");
            }
            finally
            {
                Console.SetOut(console);
            }

            Assert.That(log.ToString().Split("ERR_AUDIO_MEMORY_TRACK_FAILED").Length - 1, Is.EqualTo(1));
            Assert.That(Track, Is.Null);
        }

        [Test]
        public void AMixThatCouldNotBeOpenedIsTriedOnceMoreAfterAReading()
        {
            byte[] header = MakeAMixThatCannotBeOpened();
            Call("UpdateChartSounds");
            Assert.That(Track, Is.Null);
            header.CopyTo(Sounds.Music!, 0);

            Call("RetryFailedLoads", true);
            Call("UpdateChartSounds");

            Assert.That(Track, Is.Not.Null);
        }

        [Test]
        public void SoundsThatCouldNotBeHadMakeTheMusicAfterAReading()
        {
            string folder = bms.FolderPath!, away = folder + " away";
            Select(bms);
            WaitFor(() => Track != null, "the mix to be made");
            Select(sets[0]);
            Directory.Move(folder, away);
            Select(bms);
            WaitFor(() => Sounds.IsReady, "the load to give up");
            Assert.That(Track, Is.Null);
            Directory.Move(away, folder);

            Call("RetryFailedLoads", true);
            WaitFor(() => Sounds.IsReady, "the mix to be made again");
            Tick();

            Assert.That(Track, Is.Not.Null);
        }

        [Test]
        public void ALibraryRefreshTakesTheMusicUpOnceTheMixIsMade()
        {
            Call("RequestPreview", bms, bms.Difficulties[0]);
            // What a refresh leaves for the selection to take up: where the music was, and that the player had paused it.
            Set("previewResume", (bms, "", 3000.0, true));

            WaitFor(() => Track != null, "the mix to be made");

            // The preview point is at 2440 ms. The track starts where the music was and is paused at once, having moved on
            // by whatever that took.
            Assert.That(Track!.CurrentTime, Is.GreaterThanOrEqualTo(2999));
            Assert.That(Get<SongSelectMusic>("songMusic").Paused, Is.True);
            Assert.That(Field("previewResume").GetValue(game), Is.Null);
        }

        // A reading that is due makes the song open its music anew. The mix is six seconds long, so it is held.
        [Test]
        public void APausedMixStaysWhereItWasWhenItsSongIsOpenedAgainForAReading()
        {
            Select(bms);
            WaitFor(() => Track != null, "the mix to be made");
            AudioTrack before = Track!;
            Call("TogglePlayerPause");
            before.CurrentTime = 4000;
            Set("libraryReloadDue", true);

            Call("RequestPreview", bms, bms.Difficulties[0]);
            WaitFor(() => Applied(bms) && Track != null, "the mix to be opened again");

            Assert.That(Track, Is.Not.SameAs(before));
            Assert.That(Track!.CurrentTime, Is.GreaterThanOrEqualTo(3999), "the preview point is at 2440 ms");
            Assert.That(Get<SongSelectMusic>("songMusic").Paused, Is.True);
        }

        // An osu!mania set of one difficulty with a song file, one made of sounds and one with neither.
        private BeatmapSet FileAndSoundsSong()
        {
            string songs = Path.Combine(library.Root, "osu");
            string folder = Path.Combine(songs, "both");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, "song.wav"), KeySoundTestKit.Wave(new short[KeySoundTestKit.Rate * 3]));
            File.WriteAllBytes(Path.Combine(folder, "hit.wav"), KeySoundTestKit.Wave(KeySoundTestKit.Click(0, 4410)));
            File.WriteAllBytes(Path.Combine(folder, "back.wav"), KeySoundTestKit.Wave(KeySoundTestKit.Click(0, 4410)));

            static string Chart(string audio, string version, string events, string note) =>
                $"osu file format v14\n\n[General]\nAudioFilename: {audio}\nMode: 3\n\n"
                + $"[Metadata]\nTitle:Both\nArtist:Test\nCreator:Test\nVersion:{version}\n\n"
                + "[Difficulty]\nCircleSize:4\nOverallDifficulty:8\n\n"
                + $"[Events]\n{events}\n[TimingPoints]\n0,500,4,1,0,100,1,0\n\n[HitObjects]\n{note}\n";

            File.WriteAllText(Path.Combine(folder, "a.osu"), Chart("song.wav", "File", "", "64,192,1000,1,0,0:0:0:0:"));
            File.WriteAllText(Path.Combine(folder, "b.osu"),
                Chart("virtual", "Sounds", "Sample,2000,0,\"back.wav\",100\n", "64,192,1500,1,0,0:0:0:0:hit.wav"));
            File.WriteAllText(Path.Combine(folder, "c.osu"), Chart("virtual", "Silent", "", "64,192,1700,1,0,0:0:0:0:"));

            BeatmapSet set = new ExternalFolderChartSource(songs).ScanSets().Single();
            foreach (var difficulty in set.Difficulties)
                Assert.That(RtmParser.LoadDifficulty(difficulty), Is.True);
            return set;
        }

        [Test]
        public void ADifficultyWithNeitherAMusicFileNorSoundsHasNoPreviewMusic([Values] bool comingFromTheMix)
        {
            BeatmapSet set = FileAndSoundsSong();
            BeatmapDifficulty from = set.Difficulties.Single(d => comingFromTheMix ? d.Sounds.Count > 0 : !d.PlaysNoMusic);
            BeatmapDifficulty silent = set.Difficulties.Single(d => d.PlaysNoMusic && d.Sounds.Count == 0);
            Call("RequestPreview", set, from);
            WaitFor(() => Track != null, "the music of the difficulty before");

            Call("RequestPreview", set, silent);
            WaitFor(() => ReferenceEquals(Field("currentDifficulty").GetValue(game), silent), "the selection to be applied");
            Tick();

            Assert.That(Track, Is.Null);
        }

        [Test]
        public void TheMusicScreenTakesNoMixForASongThatAlsoHasAFile()
        {
            BeatmapSet both = FileAndSoundsSong();
            BeatmapDifficulty file = both.Difficulties.Single(d => !d.PlaysNoMusic);
            BeatmapDifficulty keyed = both.Difficulties.Single(d => d.Sounds.Count > 0);
            sets.Add(both);
            var player = Get<MusicPlayer>("musicPlayer");
            player.LibraryLoaded(sets, everyFolderPresent: true);
            WaitFor(() => player.Library?.Find(both.SetKey) != null, "the song to be listed");

            Call("RequestPreview", both, keyed);
            WaitFor(() => Track != null, "the mix to be made");
            AudioTrack mix = Track!;
            Call("OpenMusic");

            Assert.That((Get<MusicScreen>("musicScreen").IsOpen, player.IsListening), Is.EqualTo((true, false)));
            Assert.That(Track, Is.SameAs(mix), "the mix stays with song select");

            // The difficulty with the song file is the song, which the player does take over.
            Get<MusicScreen>("musicScreen").Close();
            Call("RequestPreview", both, file);
            WaitFor(() => ReferenceEquals(Field("currentDifficulty").GetValue(game), file) && Track != null && !ReferenceEquals(Track, mix),
                "the song file");
            Assert.That(Track!.Length, Is.EqualTo(3000).Within(1.0));
            Call("OpenMusic");

            Assert.That((player.IsListening, player.CurrentKey), Is.EqualTo((true, both.SetKey)));
        }

        [Test]
        public void SoundsThatCannotBeHadNeverRefuseThePlay()
        {
            foreach (string file in Directory.GetFiles(bms.FolderPath, "*.wav")) File.Delete(file);

            Start();
            WaitFor(() => !Waiting, "the load to give up");

            Assert.That((LeadIn!.Paused, Track), Is.EqualTo((false, (AudioTrack?)null)));
            Assert.That(Get<ScreenState>("currentScreen"), Is.EqualTo(ScreenState.Gameplay));
        }

        [Test]
        public void AutoplayHasTheNoteSoundsInItsMusic()
        {
            Select(bms);
            WaitFor(() => Track != null, "the preview's mix");
            mods.ToggleMod("autoplay");

            Start();
            WaitFor(() => !Waiting, "the mix with the notes");

            Assert.That(OnsetTimes(Sounds.Music!),
                Is.EqualTo(BmsTestSong.BackgroundTimes.Concat(BmsTestSong.NoteTimes).Order()));

            // Back in song select the preview is the background's mix again, taking over where the other one is.
            Call("ReturnToSongSelect");
            AudioTrack full = Track!;
            WaitFor(() => Track != null && !ReferenceEquals(Track, full), "the background's mix");
            Assert.That(OnsetTimes(Sounds.Music!), Is.EqualTo(BmsTestSong.BackgroundTimes));
        }

        [Test, NonParallelizable] // The line is read from the console.
        public void APreviewThatFailsToLoadIsLoggedWithoutThePlayersFolders()
        {
            var song = new BeatmapSet
            {
                SourceKind = RtmParser.ExternalFolderSourceKind,
                ArchivePath = Path.Combine(library.Root, "Alpha.osz")
            };

            // No chart at all stands for any fault of the load.
            string[] lines = ConsoleLog.LinesWith("ERR_PREVIEW_LOAD_FAILED",
                () => Call("LoadPreview", Get<int>("previewGeneration"), song, null, false, false));

            Assert.That(lines, Has.Length.EqualTo(1));
            Assert.That(lines[0], Does.StartWith("[ERROR] ERR_PREVIEW_LOAD_FAILED: Alpha.osz: ArgumentNullException: "));
            Assert.That(lines[0], Does.Contain(" [at "), "the report that leaves the folders out");
            Assert.That(lines[0], Does.Not.Contain(Path.GetFileName(library.Root)));
        }

        [Test]
        public void AWatchedReplayHasTheNoteSoundsInItsMusic()
        {
            var recorder = new ReplayRecorder();
            var live = new VsrgGameMode(skins, new RecordingSamplePlayer(), new ScoreProcessor());
            live.BeginSession(new GameModeSessionConfig
            {
                Set = bms,
                Difficulty = bms.Difficulties[0],
                ReplayRecorder = recorder,
                RecordReplay = true,
                VsrgRulesetId = OrtrReplay.RulesetVsrgContinuous
            });
            var replay = new ReplayPlayer(live.Finish(8000, 8000)!);

            Call("BeginReplayGameplay", replay, null, bms, bms.Difficulties[0], PlayStart.First);
            WaitFor(() => !Waiting, "the sounds to load");

            Assert.That(OnsetTimes(Sounds.Music!),
                Is.EqualTo(BmsTestSong.BackgroundTimes.Concat(BmsTestSong.NoteTimes).Order()));
            Assert.That(Track!.Length, Is.EqualTo(MixLengthMs).Within(1.0));
        }

        // One map read as one of format version 14 and as one of version 4, whose notes lie 24 ms later.
        private static string OsuSounds(int version) =>
            $"osu file format v{version}\n\n[General]\nAudioFilename: virtual\nMode: 3\n\n[Metadata]\nTitle:Made Up\nVersion:4K\n\n"
            + "[Difficulty]\nCircleSize:4\nOverallDifficulty:8\n\n[Events]\nSample,500,0,\"a.wav\",100\n\n"
            + "[TimingPoints]\n0,500,4,1,0,100,1,0\n\n[HitObjects]\n64,192,1000,1,0,0:0:0:0:b.wav\n64,192,2000,1,0,0:0:0:0:b.wav\n";

        [Test]
        public void AWatchedReplayFollowsTheNotesOfItsMapToWhereTheyLieNow()
        {
            string songs = Path.Combine(library.Root, "moved"), folder = Path.Combine(songs, "set");
            Directory.CreateDirectory(folder);
            foreach (string sound in new[] { "a.wav", "b.wav" })
                File.WriteAllBytes(Path.Combine(folder, sound), KeySoundTestKit.Wave(KeySoundTestKit.Click(0, BmsTestSong.SoundFrames)));
            File.WriteAllText(Path.Combine(folder, "chart.osu"), OsuSounds(14));
            BeatmapSet then = BmsTestSong.Read(songs);
            string dataRoot = Path.Combine(library.Root, "data");
            var written = ReplayPath.WriteAtomic(dataRoot, LaneReplays.Late(then, dataRoot, lateMs: 55), "Play");
            string path = ReplayPath.ResolveFullPath(dataRoot, written.RelativePath);
            byte[] saved = File.ReadAllBytes(path);

            File.WriteAllText(Path.Combine(folder, "chart.osu"), OsuSounds(4));
            BeatmapSet now = BmsTestSong.Read(songs);
            BeatmapDifficulty chart = now.Difficulties[0];
            Assert.That(chart.ChartHash, Is.EqualTo(then.Difficulties[0].ChartHash));
            Assert.That(chart.Notes.Select(note => note.StartTime.TotalMilliseconds), Is.EqualTo(new[] { 1024.0, 2024.0 }));

            // Watched: the presses lie as late on the notes as they were.
            var loaded = Game.TryLoadReplayForPlayback(dataRoot, written.RelativePath, chart.ChartHash, chart.FirstTicks);
            Assert.That(loaded.Player!.Replay.Events.Where(e => e.Kind == OrtrEventKind.Press).Select(e => e.TimeTicks / 10_000.0),
                Is.EqualTo(new[] { 1079.0, 2079.0 }));

            // In the results of the old play too.
            Set("loadedBeatmaps", new List<BeatmapSet> { now });
            Set("currentBeatmapSet", now);
            Set("currentDifficulty", chart);
            var read = OrtrPackage.Read(path);
            PlayRecord record = PlayEvaluator.Evaluate(read.Replay, written.RelativePath, read.ReplaySha256,
                saved.Length, File.GetLastWriteTimeUtc(path).Ticks, now, chart);
            Set("playResult", Game.BuildPastPlayResult(record, preferR7: false, canExport: true, DateTimeOffset.UtcNow));
            Call("HydratePastPlayTiming", Get<int>("resultsGeneration"), record, now, chart);
            Assert.That(Get<PlayResult>("playResult").HitErrors, Has.Count.EqualTo(2).And.All.EqualTo(55.0).Within(1.0));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(saved), "the file stays as it was recorded");
        }
    }
}
