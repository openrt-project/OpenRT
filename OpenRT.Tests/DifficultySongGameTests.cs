using System.Diagnostics;
using System.Reflection;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Formats;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Autoplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Recording;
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
            // The workers a play pauses are not there, so the game is told that they are paused already.
            Set("ratingsPausedForPlay", true);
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

        [Test]
        public void EarlierReadingReplayOfOwnSongPlaysOwnAudioAndReturnToSongSelectKeepsOwnSong()
        {
            RequireSound();
            string dataRoot = Path.Combine(library.Root, "data");
            var playStore = Get<PlayStore>("playStore");

            // Give Other real VSRG notes + its own ChartTimingPoints so it has a distinct current reading.
            Other.OverallDifficulty = 7.0;
            Other.Notes = new List<HitNote> { new() { Column = 1, Time = TimeSpan.FromMilliseconds(1000), TypeString = "tap" } };
            Other.ChartTimingPoints = new List<TimingPoint> { new() { Time = TimeSpan.FromMilliseconds(500), Bpm = 200.0, TimeSignature = new[] { 4, 4 } } };
            Other.TimingPoints = new List<TimingPoint>(Other.ChartTimingPoints);
            Other.Summarize();
            Other.IsLoaded = true;
            NotesIdentity.Give(Other);

            // Earlier reading of Other with a different ChartHash (lane 0 at 1000ms), stored in chart_notes.
            var earlier = new BeatmapDifficulty
            {
                Name = Other.Name,
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                OverallDifficulty = 7.0,
                Notes = { new HitNote { Column = 0, Time = TimeSpan.FromMilliseconds(1000), TypeString = "tap" } },
                TimingPoints = { new TimingPoint { Time = TimeSpan.Zero, Bpm = 120.0 } },
                IsLoaded = true
            };
            earlier.Summarize();
            NotesIdentity.Give(earlier);
            Assert.That(earlier.ChartHash, Is.Not.EqualTo(Other.ChartHash));
            playStore.ChartNotes.SaveAsync(earlier).GetAwaiter().GetResult();

            var pressW = RhythmJudgeRules.PressWindows(7, 1000);
            var relW = RhythmJudgeRules.ReleaseWindows(7, 1000);
            var replay = new OrtrReplay
            {
                Version = OrtrPackage.Version,
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = Convert.FromHexString(earlier.ChartHash),
                FirstTicks = earlier.FirstTicks,
                ChartName = earlier.Name,
                ProfileId = "0123456789abcdef0123456789abcdef",
                PlayedAtUnixSeconds = 1_784_116_800UL,
                GameVersion = "0.1.0",
                Ruleset = OrtrReplay.RulesetRhythmJudgeLanes,
                RulesVersion = VsrgRhythmJudgeRuleset.Version,
                KeyCount = 4,
                RatePermille = 1000,
                RhythmJudgeLevel = 7,
                WindowsTicks = new[] { pressW.Marvelous, pressW.Perfect, pressW.Great, pressW.Good, pressW.Bad, pressW.Miss },
                ReleaseWindowsTicks = new[] { relW.Marvelous, relW.Perfect, relW.Great, relW.Good, relW.Bad, relW.Miss },
                Events =
                {
                    new OrtrEvent(10_000_000L, 0, OrtrEventKind.Press),
                    new OrtrEvent(10_500_000L, 0, OrtrEventKind.Release)
                }
            };
            var written = ReplayPath.WriteAtomic(dataRoot, replay, "Pack");

            var target = Game.ResolveReplayPlaybackTarget(dataRoot, written.RelativePath, pack, Other, playStore.ChartNotes);
            Assert.That(target.LoadResult.Succeeded, Is.True);
            Assert.That((target.UsedKeptNotes, target.IsEarlierReading), Is.EqualTo((true, true)));
            Assert.That(target.Difficulty!.Song, Is.Not.Null);
            Assert.That(target.Set!.SongKeyOf(target.Difficulty), Is.EqualTo(pack.SongKeyOf(Other)));
            Assert.That(target.Difficulty.ChartTimingPoints, Has.Count.EqualTo(1));

            // Starting replay playback plays Other's own audio (40s), not the set's audio (60s).
            Set("replayOriginChart", (pack, Other));
            Call("BeginReplayGameplay", target.LoadResult.Player!, target.LoadResult.NormalizedRelativePath, target.Set!, target.Difficulty!, PlayStart.First);
            Assert.That(Track!.Length, Is.EqualTo(OtherSongMs).Within(1.0));

            // Returning to Song Select keeps Other's own song.
            Call("ReturnToSongSelect");
            Assert.That(Track!.Length, Is.EqualTo(OtherSongMs).Within(1.0));

            // Even if currentTrack held the set's song while replayOriginChart points to Other, ReturnToSongSelect
            // must switch back to Other's own song instead of reusing the set's track.
            Select(Easy);
            Assert.That(Track!.Length, Is.EqualTo(SetSongMs).Within(1.0));
            Set("replayOriginChart", (pack, Other));
            Call("ReturnToSongSelect");
            Assert.That(Track!.Length, Is.EqualTo(OtherSongMs).Within(1.0));
        }

        [Test]
        public void ApplyChartAppliesPlaybackRateToPreviewClipWithoutAudioFile()
        {
            RequireSound();
            const double clipMs = 10_000;
            var clip = library.Song("ClipOnly", (int)(clipMs / 1000));
            AddDifficulty("ClipOnly", new DifficultySong
            {
                AudioName = "missing-own.wav",
                AudioPath = null,
                AudioMissing = true,
                ClipName = "clip.wav",
                ClipPath = clip.AudioFilePath
            });
            var clipOnly = pack.Difficulties[^1];
            clipOnly.PlaysNoMusic = false;
            Assert.That(pack.AudioFileOf(clipOnly), Is.Null);
            Assert.That(BeatmapSet.ClipOf(clipOnly), Is.EqualTo(clip.AudioFilePath));

            var mods = Get<ModManager>("modManager");
            mods.ToggleMod("double-time");
            Select(clipOnly);
            Assert.That(Track, Is.Not.Null);
            Assert.That(Track!.Length, Is.EqualTo(clipMs).Within(1.0));
            Assert.That(Track.Rate, Is.EqualTo(1.5).Within(1e-6));

            mods.ToggleMod("half-time");
            Select(Easy);
            Select(clipOnly);
            Assert.That(Track!.Length, Is.EqualTo(clipMs).Within(1.0));
            Assert.That(Track.Rate, Is.EqualTo(0.75).Within(1e-6));
        }

        [Test]
        public void LiveAndReplayEvaluationMatchForOwnSongWithOwnChartTimingPoints()
        {
            var own = SearchTestData.Diff("OwnTimed");
            own.Mode = GameMode.Vsrg;
            own.KeyCount = 4;
            own.OverallDifficulty = 7.0;
            own.Song = new DifficultySong
            {
                AudioName = "other.wav",
                AudioPath = Other.Song!.AudioPath,
                Bpm = 200.0,
                Title = "Second"
            };
            own.ChartTimingPoints = new List<TimingPoint>
            {
                new() { Time = TimeSpan.FromMilliseconds(500), Bpm = 200.0, TimeSignature = new[] { 4, 4 } }
            };
            own.TimingPoints = new List<TimingPoint>(own.ChartTimingPoints);
            own.Notes = new List<HitNote>
            {
                new() { Column = 0, Time = TimeSpan.FromMilliseconds(1000), TypeString = "tap" },
                new() { Column = 1, Time = TimeSpan.FromMilliseconds(1300), TypeString = "tap" },
                new() { Column = 2, Time = TimeSpan.FromMilliseconds(1600), TypeString = "tap" }
            };
            own.Summarize();
            own.IsLoaded = true;
            NotesIdentity.Give(own);
            SearchTestData.With(pack, own);

            var recorder = new ReplayRecorder();
            var mode = new VsrgGameMode(Get<SkinManager>("skinManager"), library.Audio, new ScoreProcessor());
            mode.BeginSession(new GameModeSessionConfig
            {
                Set = pack,
                Difficulty = own,
                ReplayRecorder = recorder,
                RecordReplay = true,
                PlaybackRate = 1.0,
                VsrgRulesetId = OrtrReplay.RulesetRhythmJudgeLanes,
                JudgeLevel = 7
            });

            (byte Col, double PressMs)[] hits = { (0, 1005.0), (1, 1290.0), (2, 1612.0) };
            foreach (var (col, pressMs) in hits)
            {
                mode.Update(pressMs, 16.0);
                mode.HandleColumnPress(col, ChartTime.FromMilliseconds(pressMs).Ticks);
                mode.Update(pressMs + 40.0, 40.0);
                mode.HandleColumnRelease(col, ChartTime.FromMilliseconds(pressMs + 40.0).Ticks);
            }
            mode.Update(2500.0, 100.0);
            VsrgJudgeSummary live = mode.GetCurrentSummary()!;
            OrtrReplay replay = mode.Finish(2500.0, 2500.0)!;

            PlayEvaluation eval = PlayEvaluator.EvaluateDetailed(replay, "replays/own-timed.ortr", "", 0, 0, pack, own);
            Assert.That(eval.Record.Score, Is.EqualTo(live.Score));
            Assert.That(eval.Record.Accuracy, Is.EqualTo(live.AccuracyPercent).Within(1e-4));
            Assert.That(eval.Record.MaxCombo, Is.EqualTo(live.MaxCombo));
            Assert.That((eval.Record.Marvelous, eval.Record.Perfect, eval.Record.Great, eval.Record.Good, eval.Record.Bad, eval.Record.Miss),
                Is.EqualTo((live.Marvelous, live.Perfect, live.Great, live.Good, live.Bad, live.Miss)));
            Assert.That(eval.HitErrorsMs, Has.Count.EqualTo(3));
            Assert.That(eval.HitErrorsMs[0], Is.EqualTo(5.0).Within(0.5));
            Assert.That(eval.HitErrorsMs[1], Is.EqualTo(-10.0).Within(0.5));
            Assert.That(eval.HitErrorsMs[2], Is.EqualTo(12.0).Within(0.5));
        }
    }
}
