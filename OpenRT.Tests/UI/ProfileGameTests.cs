using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Formats;
using OpenRT.Gameplay.Autoplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Recording;
using OpenRT.Gameplay.Scoring;
using OpenRT.Input;
using OpenRT.Rating;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT.Tests
{
    /// <summary>
    /// The profile page inside the game: the game's own selection, preview, results and player code on the silent device,
    /// with a play opened from the page and left again.
    /// </summary>
    [TestFixture]
    public class ProfileGameTests
    {
        private MusicTestLibrary library = null!;
        private List<BeatmapSet> sets = null!;
        private Game game = null!;
        private IGameInputHost host = null!;
        private PlayStore plays = null!;
        private string data = "";

        [SetUp]
        public void SetUp()
        {
            library = new MusicTestLibrary();
            sets = library.Songs("Alpha", "Bravo");
            for (int i = 0; i < sets.Count; i++)
            {
                sets[i].Meta.PreviewTime = TimeSpan.FromSeconds(10 + i * 20);
                sets[i].Difficulties[0].ChartHash = Hash(i);
                sets[i].Difficulties[0].ParentSet = sets[i];
                // Read already, as a chart chosen in song select is.
                sets[i].Difficulties[0].IsLoaded = true;
            }
            // Only a typing play's replay can be watched from its results.
            sets[1].Difficulties[0].Mode = GameMode.Typing;
            sets[1].Difficulties[0].KeyCount = KeymodeKey.Typing.KeyCount;
            data = Path.Combine(library.Root, "data");
            Directory.CreateDirectory(data);
            var skins = new SkinManager(Path.Combine(data, "Skins"));
            var mods = new ModManager();
            var scores = new ScoreProcessor();
            var environment = new SettingsEnvironment(skins, library.Audio, () => new[] { "default" }, () => "default", _ => { }, () => true, () => { }, () => { });
            var database = OpenRtDatabase.Open(data);
            var writes = new DatabaseWriteQueue(database);
            plays = new PlayStore(database, writes);
            var playfield = new PlayfieldDrawable(skins, library.Audio, scores);
            var ratings = new RatingCache(Path.Combine(data, "ratings.json"), persist: false, rater: _ => new ChartRatings
            {
                At =
                {
                    new RateRating { Rate = 1.0, Rr = 5.0, RrStatus = RatingStatus.Rated },
                    new RateRating { Rate = 1.5, Rr = 7.0, RrStatus = RatingStatus.Rated }
                }
            });
            var shown = new ShownRatings(ratings);
            mods.OnModsChanged += () => shown.OdOverride = mods.OdOverride;

            game = new Game(new StorageLocation(data, StorageKind.Temporary));
            Set("skinManager", skins);
            Set("audioManager", library.Audio);
            Set("modManager", mods);
            Set("modSelect", new ModSelectScreen(mods, skins.RhythmJudgeLevel));
            Set("songSelectScreen", new SongSelectScreen(data));
            Set("settingsSidebar", new SettingsSidebar(environment, () => { }, (_, _) => { }));
            var chartList = new ChartList();
            // As the game wires it: a selection is what loads a song.
            chartList.OnDifficultySelected += (set, difficulty) => Call("RequestPreview", set, difficulty);
            Set("chartList", chartList);
            Set("scoreProcessor", scores);
            Set("playfield", playfield);
            Set("autoplay", new AutoplayEngine(playfield, null!, scores) { IsEnabled = false });
            Set("notificationOverlay", new NotificationOverlay(_ => UI.Kit.UiSkin.CreateDefault()));
            Set("database", database);
            Set("dbWriteQueue", writes);
            Set("playStore", plays);
            Set("ratingStore", new RatingStore(database, writes));
            Set("ratingCache", ratings);
            Set("shownRatings", shown);
            Set("rulesetLibrary", new RulesetLibrary(data));
            Set("loadedBeatmaps", sets);
            Set("libraryApplied", true);
            // The background work a play pauses does not exist without a window.
            Set("ratingsPausedForPlay", true);
            Call("CreateMusic");
            Call("CreateProfile");
            Player.LibraryLoaded(sets, everyFolderPresent: true);
            WaitFor(() => Player.Library != null, "the library to be listed");

            var hostType = typeof(Game).GetNestedType("InputHost", BindingFlags.NonPublic)!;
            host = (IGameInputHost)Activator.CreateInstance(hostType, game)!;
        }

        [TearDown]
        public void TearDown()
        {
            game.Dispose();
            try
            {
                library.Dispose();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A replay read begun for results can outlast a test that leaves them, and Windows deletes no open file.
                HangGuard.Until(() => TryDelete(library.Root), "the game to let go of its files");
            }
        }

        private static string Hash(int chart) => new((char)('a' + chart), 64);

        private static FieldInfo Field(string name) => typeof(Game).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!;

        private void Set(string name, object value) => Field(name).SetValue(game, value);

        private T Get<T>(string name) => (T)Field(name).GetValue(game)!;

        private object? Call(string method, params object?[] arguments) =>
            typeof(Game).GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(game, arguments);

        private MusicPlayer Player => Get<MusicPlayer>("musicPlayer");
        private ProfileScreen Profile => Get<ProfileScreen>("profileScreen");
        private BeatmapSet? Current => (BeatmapSet?)Field("currentBeatmapSet").GetValue(game);
        private string? TrackKey => (string?)Field("currentTrackSetKey").GetValue(game);
        private ScreenState Screen => Get<ScreenState>("currentScreen");

        private void Tick()
        {
            double now = Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;
            // Later than the selection's delay, so that a selection is loaded at once.
            Call("UpdatePreview", now + 10_000);
            Call("UpdateMusic", now);
        }

        private void WaitFor(Func<bool> condition, string what) => HangGuard.Until(() =>
        {
            if (condition()) return true;
            Tick();
            return false;
        }, what);

        private void Select(BeatmapSet set)
        {
            Call("RequestPreview", set, set.Difficulties[0]);
            WaitFor(() => ReferenceEquals(Current, set)
                && (int)Field("previewAppliedGeneration").GetValue(game)! == (int)Field("previewGeneration").GetValue(game)!, "the selection to be applied");
        }

        private void RequireSound()
        {
            if (!library.Audio.IsInitialized) Assert.Ignore("BASS audio device not available in this test environment");
        }

        // The replay file of a play of a chart, which nothing has indexed yet.
        private ReplayWriteResult Written(int chart, ulong playedAt = 1_784_116_800UL, string chartName = "Invented")
        {
            var replay = new OrtrReplay
            {
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = Convert.FromHexString(Hash(chart)),
                ChartName = chartName,
                ProfileId = Get<SkinManager>("skinManager").PlayerProfileId.Value,
                PlayedAtUnixSeconds = playedAt,
                GameVersion = "0.1.0",
                Ruleset = OrtrReplay.RulesetOpenRt,
                RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
                Mods = new List<string>(),
                RatePermille = 1000,
                WindowsTicks = new long[] { 195_000, 495_000, 825_000, 1_125_000, 1_365_000, 1_735_000 },
                ReleaseWindowsTicks = new long[] { 195_000, 495_000, 825_000, 1_125_000, 1_365_000, 1_735_000 },
                Events = new List<OrtrEvent>()
            };
            return ReplayPath.WriteAtomic(data, replay, "Invented");
        }

        // A saved play of a chart, with the replay file that lets it be watched.
        private async Task<string> Saved(int chart, string chartName = "Invented")
        {
            var written = Written(chart, chartName: chartName);
            await plays.UpsertAsync(new PlayRecord
            {
                ReplayPath = written.RelativePath,
                ChartHash = Hash(chart),
                ChartName = chartName,
                ProfileId = Get<SkinManager>("skinManager").PlayerProfileId.Value,
                Mode = sets[chart].Difficulties[0].Mode,
                KeyCount = sets[chart].Difficulties[0].KeyCount,
                PlayedAtUtc = "2026-12-01T10:00:00Z",
                Ruleset = (int)OrtrReplay.RulesetOpenRt,
                RulesVersion = (int)OrtrPackage.SupportedOpenRtRulesVersion,
                Grade = "S",
                Accuracy = 99.0,
                RhythmScore = 8.0,
                R7Version = R7Evaluator.Version,
                R7Grade = "S",
                R7Accuracy = 99.0,
                R7AccuracyE5 = 9_900_000
            });
            return written.RelativePath;
        }

        private void OpenFromProfile(string replay, int chart, bool watch = false, string chartName = "Invented")
        {
            Call("OpenProfile");
            Assert.That(Profile.IsOpen, Is.True);
            WaitFor(() => Profile.LoadState != ProfileLoadState.Loading, "the page to load");
            Call("OpenPlayFromProfile", replay, Hash(chart), chartName, watch);
            Assert.That(Profile.IsOpen, Is.False);
            // The replay is read on a worker for the results, which must be over before the folder can be deleted.
            if (!watch) WaitFor(() => Get<PlayResult?>("playResult")?.TimingStatusText != Texts.Results.ErrorGraphPending(), "the replay to be read");
        }

        [Test]
        public async Task APageLeftOpenShowsThePlaysAPassBrings()
        {
            Call("OpenProfile");
            WaitFor(() => Profile.LoadState != ProfileLoadState.Loading, "the page to load");
            Assert.That(Profile.Summary!.TotalPlays, Is.Zero);
            await Saved(1);

            Call("ShowScannedPlays", new ReplayRepairReport(0, 0, 1, 0, 0));

            HangGuard.Until(() => Profile.Summary?.TotalPlays == 1, "the open page to read the play");
        }

        [Test]
        public async Task APageLeftOpenAndTheHeaderFollowTheBatchesOfAPass()
        {
            Call("OpenProfile");
            WaitFor(() => Profile.LoadState != ProfileLoadState.Loading, "the page to load");
            int ratingReads = 0;
            Set("ratingReader", (Func<PlayStore, KeymodeKey, double?>)((_, _) =>
            {
                Interlocked.Increment(ref ratingReads);
                return 12.5;
            }));
            // One more than a batch holds.
            for (int i = 0; i < 65; i++) Written(1, 1_784_116_800UL + (ulong)i);
            using var scanner = new ReplayRepairScanner(data, plays);
            int batches = 0;
            scanner.BatchSaved += () => batches++;
            Call("WatchScannedPlays", scanner);
            int generation = Get<int>("playSaveGeneration");

            // A pass run like this never reports its end, so only its batches can bring the plays to the screen.
            scanner.ScanOnce();
            Call("TakeSavedBatches", 10_000.0);
            await HangGuard.Within(Profile.ActiveRefreshTask, "the page to read again");

            Assert.That((batches, Profile.Summary!.TotalPlays), Is.EqualTo((2, 65L)));
            Assert.That(Get<int>("playSaveGeneration"), Is.EqualTo(generation + 1), "song select reads its scores once more");
            HangGuard.Until(() => Volatile.Read(ref ratingReads) == 1, "the header's rating to be read");
        }

        [Test]
        public void BatchesAreTakenUpAtMostOnceASecondAndTheLastOneIsNotLeftOut()
        {
            Set("ratingReader", (Func<PlayStore, KeymodeKey, double?>)((_, _) => null));
            int start = Get<int>("playSaveGeneration");
            int Taken(double atMs, bool saved)
            {
                if (saved) Set("savedBatchPending", 1);
                Call("TakeSavedBatches", atMs);
                return Get<int>("playSaveGeneration") - start;
            }

            Assert.That(Taken(10_000, saved: true), Is.EqualTo(1));
            Assert.That(Taken(10_300, saved: true), Is.EqualTo(1), "too soon");
            Assert.That(Taken(10_999, saved: true), Is.EqualTo(1), "too soon");
            Assert.That(Taken(11_000, saved: false), Is.EqualTo(2), "what waited is taken up in its turn");
            Assert.That(Taken(20_000, saved: false), Is.EqualTo(2), "nothing was saved since");
        }

        [Test]
        public async Task GoingBackFromAPlayOfAnotherSongLeavesThatSongSelectedAndSounding()
        {
            RequireSound();
            string replay = await Saved(1);
            Select(sets[0]);

            OpenFromProfile(replay, 1);
            Assert.That((Screen, Current?.SetKey, TrackKey), Is.EqualTo((ScreenState.Results, "Bravo", "Bravo")));
            host.ReturnToSongSelect();

            Assert.That((Screen, Profile.IsOpen, Current?.SetKey, TrackKey), Is.EqualTo((ScreenState.SongSelect, true, "Bravo", "Bravo")));
            Assert.That(Get<SongSelectMusic>("songMusic").PositionMs, Is.EqualTo(30_000.0).Within(2_000.0), "from Bravo's preview point");
        }

        [Test]
        public async Task TheQueuePlaysOnThroughAPlayOpenedFromThePageAndBack()
        {
            RequireSound();
            string replay = await Saved(1);
            Select(sets[0]);
            Call("OpenMusic");
            Get<MusicScreen>("musicScreen").Close();
            Assert.That((Player.IsListening, Player.CurrentKey), Is.EqualTo((true, "Alpha")));

            OpenFromProfile(replay, 1);
            Assert.That((Player.IsListening, Player.CurrentKey), Is.EqualTo((true, "Alpha")));
            host.ReturnToSongSelect();

            Assert.That((Profile.IsOpen, Current?.SetKey, Player.IsListening, Player.CurrentKey, TrackKey),
                Is.EqualTo((true, "Bravo", true, "Alpha", (string?)null)));
        }

        [Test]
        public async Task TheResultsOfAPlayBegunWithRetryLeadToSongSelect()
        {
            string replay = await Saved(0);
            OpenFromProfile(replay, 0);

            Call("RetryPlay");
            Assert.That(Screen, Is.EqualTo(ScreenState.Gameplay));
            // As the end of the new play leaves it.
            Set("currentScreen", ScreenState.Results);
            host.ReturnToSongSelect();

            Assert.That((Screen, Profile.IsOpen), Is.EqualTo((ScreenState.SongSelect, false)));
        }

        [Test]
        public async Task QuittingAReplayWatchedFromThePageGoesBackToIt()
        {
            string replay = await Saved(1);
            OpenFromProfile(replay, 1, watch: true);
            Assert.That((Screen, game.IsWatchingReplay), Is.EqualTo((ScreenState.Gameplay, true)));

            // What the pause menu's quit asks of the game.
            host.ReturnToSongSelect();

            Assert.That((Screen, Profile.IsOpen, game.IsWatchingReplay), Is.EqualTo((ScreenState.SongSelect, true, false)));
        }

        private static bool TryDelete(string folder)
        {
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        // A summary of a chart whose archive is gone, as when it was deleted or its drive unplugged while the game runs,
        // or is no longer an archive. Music unpacked earlier stays.
        private void LoseArchive(int chart, bool damaged = false)
        {
            var set = sets[chart];
            set.ArchivePath = Path.Combine(data, damaged ? "damaged.rtm" : "gone.rtm");
            if (damaged) File.WriteAllText(set.ArchivePath, "not an archive");
            set.Difficulties[0].IsLoaded = false;
            set.Difficulties[0].EntryName = "normal.json";
        }

        private int ReplaysWritten()
        {
            Call("WaitForPendingReplaySaves");
            string folder = ChartLibrary.ReplaysDirectory(data);
            return Directory.Exists(folder) ? Directory.GetFiles(folder, "*.ortr", SearchOption.AllDirectories).Length : 0;
        }

        [Test]
        public async Task APlayOfAChartWhoseArchiveIsGoneStillOpens()
        {
            string replay = await Saved(0);
            LoseArchive(0);

            OpenFromProfile(replay, 0);

            Assert.That((Screen, Current?.SetKey), Is.EqualTo((ScreenState.Results, "Alpha")));
        }

        [TestCase(0, false)]
        [TestCase(0, true)]
        [TestCase(1, false)]
        [TestCase(1, true)]
        public void StartingAChartWhoseArchiveIsGoneDoesNotEndTheGame(int chart, bool damaged)
        {
            LoseArchive(chart, damaged);

            Assert.That(() => game.StartGameplay(sets[chart], sets[chart].Difficulties[0]), Throws.Nothing);

            Assert.That((Screen, Get<ReplayRecorder>("replayRecorder").IsRecording, ReplaysWritten()),
                Is.EqualTo((ScreenState.SongSelect, false, 0)));
        }

        [Test]
        public async Task WatchingAReplayOfAChartThatCannotBeReadGoesBackToThePage()
        {
            string replay = await Saved(1);
            LoseArchive(1);
            Call("OpenProfile");
            WaitFor(() => Profile.LoadState != ProfileLoadState.Loading, "the page to load");

            Call("OpenPlayFromProfile", replay, Hash(1), "Invented", true);

            Assert.That((Screen, Profile.IsOpen, game.IsWatchingReplay), Is.EqualTo((ScreenState.SongSelect, true, false)));
        }

        // A play of a chart with one note is saved; one of a chart with none has nothing to judge.
        [TestCase(0, 1)]
        [TestCase(0, 0)]
        [TestCase(1, 1)]
        [TestCase(1, 0)]
        public void APlayIsSavedOnlyWhenItsChartHasSomethingToJudge(int chart, int notes)
        {
            var difficulty = sets[chart].Difficulties[0];
            difficulty.Notes = Enumerable.Range(0, notes)
                .Select(i => new HitNote { Column = 0, StartTime = ChartTime.FromMilliseconds(500), TypeString = "tap" })
                .ToList();
            game.StartGameplay(sets[chart], difficulty);

            // As the end of the play does.
            Call("ShowResults");

            Assert.That((Screen, ReplaysWritten()), Is.EqualTo((ScreenState.Results, notes)));
        }

        // A song with two charts of the same notes, rated differently, as with another overall difficulty.
        private (BeatmapDifficulty First, BeatmapDifficulty Second) TwoOfOneIdentity()
        {
            BeatmapDifficulty first = sets[1].Difficulties[0];
            var second = new BeatmapDifficulty
            {
                Name = "Harder", EntryName = "harder.json", Mode = first.Mode, KeyCount = first.KeyCount,
                ChartHash = first.ChartHash, RatingHash = "harder", ParentSet = sets[1], IsLoaded = true
            };
            sets[1].Difficulties.Add(second);
            var ratings = new RatingCache(Path.Combine(data, "two-ratings.json"), persist: false, rater: chart => new ChartRatings
            {
                At = { new RateRating { Rate = 1.0, Rr = chart.Name == "Harder" ? 9.0 : 5.0, RrStatus = RatingStatus.Rated } }
            });
            ratings.RateNow(first);
            ratings.RateNow(second);
            Set("ratingCache", ratings);
            return (first, second);
        }

        [TestCase("Harder", "Harder", 9.0)]
        [TestCase("Normal", "Normal", 5.0)]
        [TestCase("renamed since", "Normal", 5.0)]
        public async Task ThePageListsAPlayUnderTheChartItNames(string played, string shown, double rating)
        {
            TwoOfOneIdentity();
            await Saved(1, played);
            var lookup = (Func<string, string?, double, ProfileChartInfo?>)Call("ProfileChartLookup")!;

            ProfilePlay play = new ProfileSummaryService(plays, chartLookup: () => lookup).GetHistory(KeymodeKey.Typing).Single();

            Assert.That((play.ChartName, play.Level, play.Difficulty), Is.EqualTo((played, shown, (double?)rating)));
        }

        [Test]
        public async Task APlayIsOpenedAndWatchedOnTheChartItNames([Values] bool second, [Values] bool watch)
        {
            var charts = TwoOfOneIdentity();
            BeatmapDifficulty chart = second ? charts.Second : charts.First;
            string replay = await Saved(1, chart.Name);

            OpenFromProfile(replay, 1, watch, chart.Name);

            Assert.That((Screen, game.IsWatchingReplay), Is.EqualTo((watch ? ScreenState.Gameplay : ScreenState.Results, watch)));
            Assert.That(Get<BeatmapDifficulty>("currentDifficulty"), Is.SameAs(chart));
        }

        [Test]
        public void APlayAtASpeedChartsAreNotRatedAtHasNoDifficulty()
        {
            var ratings = Get<RatingCache>("ratingCache");
            ratings.RateNow(sets[0].Difficulties[0]);
            var lookup = (Func<string, string?, double, ProfileChartInfo?>)Call("ProfileChartLookup")!;

            var other = lookup(Hash(0), null, 1.1)!;
            var rated = lookup(Hash(0), null, 1.5)!;

            Assert.That((other.Difficulty, other.OtherSpeed), Is.EqualTo(((double?)null, true)));
            Assert.That((rated.Difficulty, rated.OtherSpeed), Is.EqualTo(((double?)7.0, false)));
        }
    }
}
