using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Formats;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Autoplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Scoring;
using OpenRT.Rating;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// The ruleset chosen in the header menu judges a lane play: the choice is made with the game's own menu handlers, the
    /// play started the way the game starts one, and the running session and its replay are read back.
    /// </summary>
    [TestFixture]
    public class LaneRulesetPlayTests
    {
        private const double ChartOd = 5.5;

        private string root = "";
        private AudioManager audio = null!;
        private SkinManager skins = null!;
        private ModManager mods = null!;
        private Game game = null!;
        private OpenRtDatabase? database;
        private DatabaseWriteQueue? writes;
        private SettingsStore? store;

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-lane-ruleset-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            audio = new AudioManager();
            NewGame();
        }

        [TearDown]
        public void TearDown()
        {
            CloseGame();
            audio.Dispose();
            // After a play the game reads the player's rating in the background, and Windows does not delete an open database.
            HangGuard.Until(TryDeleteRoot, "the game to let go of its files");
        }

        private bool TryDeleteRoot()
        {
            try
            {
                if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return false;
            }
        }

        // A game with what starting a lane play needs, without a window.
        private void NewGame()
        {
            game = new Game(new StorageLocation(root, StorageKind.Temporary));
            skins = new SkinManager(Path.Combine(root, "Skins"));
            mods = new ModManager();
            var scores = new ScoreProcessor();
            var playfield = new PlayfieldDrawable(skins, audio, scores);
            Set("audioManager", audio);
            Set("skinManager", skins);
            Set("scoreProcessor", scores);
            Set("modManager", mods);
            Set("playfield", playfield);
            Set("autoplay", new AutoplayEngine(playfield, null!, scores) { IsEnabled = false });
            Set("rulesetLibrary", new RulesetLibrary(root));
            // The details tile reads the OD the shown ratings are at, which the game keeps on the mods' override.
            var shown = new ShownRatings(new RatingCache(Path.Combine(root, "ratings.json"), persist: false));
            var mine = mods;
            mine.OnModsChanged += () => shown.OdOverride = mine.OdOverride;
            Set("shownRatings", shown);
            // The background work a play pauses does not exist without a window.
            Set("ratingsPausedForPlay", true);
        }

        private void CloseGame()
        {
            game.Dispose();
            store?.Dispose();
            store = null;
            writes?.Dispose();
            writes = null;
            database?.Dispose();
            database = null;
        }

        private static FieldInfo Field(string name) => typeof(Game).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!;

        private void Set(string name, object? value) => Field(name).SetValue(game, value);

        private T Get<T>(string name) => (T)Field(name).GetValue(game)!;

        private void Call(string method, params object?[] arguments) =>
            typeof(Game).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(game, arguments);

        private VsrgSettings Settings => Get<VsrgSettings>("vsrgSettings");

        private static BeatmapDifficulty Chart(int keys = 4, double od = ChartOd)
        {
            var difficulty = new BeatmapDifficulty
            {
                Name = $"Lanes {keys}K", Mode = GameMode.Vsrg, KeyCount = keys, IsLoaded = true, ChartHash = new string('7', 64),
                OverallDifficulty = od,
                Notes = new List<HitNote>
                {
                    new() { Column = 0, StartTime = ChartTime.FromMilliseconds(500), TypeString = "tap" },
                    new() { Column = 1, StartTime = ChartTime.FromMilliseconds(5000), TypeString = "tap" }
                }
            };
            var set = new BeatmapSet { Meta = new BeatmapMeta { SongName = "Short Song" } };
            difficulty.ParentSet = set;
            set.Difficulties.Add(difficulty);
            return difficulty;
        }

        // Song select's menu works on the chart in hand.
        private void Hold(BeatmapDifficulty difficulty) => Set("currentDifficulty", difficulty);

        // The header menu's three built-in choices, as a click on them runs them.
        private void ChooseEtterna(int judge)
        {
            Set("currentScreen", ScreenState.Results);
            Call("SelectScoringEtternaLevel", judge - JudgeLevels.Min);
        }

        private void ChooseOd(int od)
        {
            Set("currentScreen", ScreenState.Results);
            Call("SelectScoringOsuOd", od);
        }

        private void ChooseChartOd()
        {
            Set("currentScreen", ScreenState.Results);
            Call("SelectScoringOsuAutoOd");
        }

        /// <summary>What a started play is judged by; the judge level counts for Etterna and the OD for osu!mania.</summary>
        private (ulong Ruleset, int? Judge, double? Od) Play(BeatmapDifficulty difficulty)
        {
            game.StartGameplay(difficulty.ParentSet!, difficulty);
            return Judged();
        }

        private (ulong Ruleset, int? Judge, double? Od) Judged()
        {
            var mode = Get<VsrgGameMode>("vsrgGameMode");
            ulong ruleset = mode.ActiveRuleset!.RulesetId;
            var config = mode.ActiveConfig!;
            return ruleset == OrtrReplay.RulesetVsrgContinuous
                ? (ruleset, config.EffectiveJudgeLevel, null)
                : (ruleset, null, config.EffectiveOverallDifficulty);
        }

        private static (ulong, int?, double?) Etterna(int judge) => (OrtrReplay.RulesetVsrgContinuous, judge, null);

        private static (ulong, int?, double?) OsuMania(double od) => (OrtrReplay.RulesetVsrgTimedOd, null, od);

        private string? TimingBar => Get<VsrgGameMode>("vsrgGameMode").VsrgPlayfield.URBar.ActiveRuleset?.Name;

        private string? Header
        {
            get
            {
                Call("RefreshSongSelectRulesetSnapshot");
                object snapshot = Field("songSelectRulesetSnapshot").GetValue(game)!;
                return (string?)snapshot.GetType().GetProperty("ActiveLabel")!.GetValue(snapshot);
            }
        }

        [TestCase(4)]
        [TestCase(5)]
        [TestCase(6)]
        [TestCase(7)]
        [TestCase(8)]
        [TestCase(9)]
        public void TheChosenEtternaLevelJudgesTheLanePlay(int judge)
        {
            var chart = Chart();
            Hold(chart);
            // The Judge setting is the typing mode's, so it is set to another level here.
            skins.JudgeLevel.Value = judge == 9 ? 4 : 9;

            ChooseEtterna(judge);

            Assert.That(Play(chart), Is.EqualTo(Etterna(judge)));
            Assert.That(TimingBar, Is.EqualTo($"Etterna Judge (J{judge})"));
            Assert.That(Header, Is.EqualTo($"Etterna · J{judge}"));
        }

        [TestCase(0)]
        [TestCase(7)]
        [TestCase(10)]
        public void TheChosenOdJudgesTheLanePlayByOsuManiaRules(int od)
        {
            var chart = Chart();
            Hold(chart);

            ChooseOd(od);

            Assert.That(Play(chart), Is.EqualTo(OsuMania(od)));
            Assert.That(TimingBar, Is.EqualTo($"osu!mania OD {od}"));
            Assert.That(Header, Is.EqualTo($"osu!mania · OD {od}"));
        }

        [Test]
        public void TheChartsOdFollowsEachChart()
        {
            var chart = Chart();
            Hold(chart);

            ChooseOd(9);
            ChooseChartOd();

            Assert.That(Play(chart), Is.EqualTo(OsuMania(ChartOd)));
            Assert.That(TimingBar, Is.EqualTo("osu!mania OD 5.5"));
            Assert.That(Header, Is.EqualTo("osu!mania · OD 5.5"));
            Assert.That(Play(Chart(od: 8.2)), Is.EqualTo(OsuMania(8.2)));
        }

        [Test]
        public void AKeyModeWithItsOwnChoiceKeepsIt()
        {
            var four = Chart(4);
            var seven = Chart(7);
            Hold(four);
            ChooseEtterna(6);
            Settings.SetProfileActiveRulesetId(KeymodeKey.Vsrg(7), "builtin:vsrg-continuous-j4");

            Hold(seven);
            ChooseOd(7);

            Assert.That(Play(four), Is.EqualTo(Etterna(6)));
            Assert.That(Play(seven), Is.EqualTo(OsuMania(7)));
        }

        [TestCase("etterna")]
        [TestCase("od")]
        [TestCase("chart")]
        public void TheChoiceSurvivesARestart(string choice)
        {
            var chart = Chart();
            store = new SettingsStore(root, _ => { });
            Settings.BindTo(store);
            Hold(chart);
            if (choice == "etterna") ChooseEtterna(7);
            else if (choice == "od") ChooseOd(3);
            else ChooseChartOd();
            CloseGame();

            NewGame();
            store = new SettingsStore(root, _ => { });
            Settings.BindTo(store);

            var expected = choice == "etterna" ? Etterna(7) : OsuMania(choice == "od" ? 3 : ChartOd);
            Assert.That(Play(chart), Is.EqualTo(expected));
        }

        [TestCase("builtin:vsrg-timed-od11")]
        [TestCase("builtin:vsrg-continuous-j3")]
        [TestCase("something-else")]
        public void AnUnknownSavedChoiceIsJudgedAsTheDefault(string id)
        {
            skins.JudgeLevel.Value = 8;
            Settings.ActiveRulesetId.Value = id;

            Assert.That(Play(Chart()), Is.EqualTo(Etterna(4)));
        }

        [TestCase("builtin:vsrg-continuous-j7")]
        [TestCase("builtin:vsrg-timed-od9")]
        [TestCase("builtin:vsrg-timed-od2")]
        [TestCase("builtin:vsrg-timed-chart-od")]
        public void TheOfficialRatingSettingDoesNotChangeTheJudging(string id)
        {
            var chart = Chart();
            Settings.ActiveRulesetId.Value = id;
            var expected = id.EndsWith("j7", StringComparison.Ordinal) ? Etterna(7)
                : OsuMania(id.EndsWith("od9", StringComparison.Ordinal) ? 9 : id.EndsWith("od2", StringComparison.Ordinal) ? 2 : ChartOd);

            var off = Play(chart);
            string? barOff = TimingBar;
            skins.ShowOfficialRatings.Value = true;
            mods.OfficialMode = true;
            var on = Play(chart);

            Assert.That((off, on), Is.EqualTo((expected, expected)));
            Assert.That(TimingBar, Is.EqualTo(barOff));
        }

        // The play's replay as saving would get it; only a game that can save records one.
        private OrtrReplay Record(BeatmapDifficulty difficulty)
        {
            database ??= OpenRtDatabase.Open(root);
            Set("database", database);
            Play(difficulty);
            return Get<VsrgGameMode>("vsrgGameMode").Finish(6000.0, 6000.0)!;
        }

        private static PlayRecord Evaluate(OrtrReplay replay, BeatmapDifficulty difficulty) =>
            PlayEvaluator.Evaluate(replay, "replay.ortr", "", 0, 0, difficulty.ParentSet, difficulty);

        [Test]
        public void TheReplayIsSavedUnderTheChosenRules()
        {
            var chart = Chart();
            Hold(chart);

            ChooseEtterna(7);
            var etterna = Record(chart);
            ChooseOd(7);
            var chosen = Record(chart);
            ChooseChartOd();
            var own = Record(chart);

            Assert.That(etterna.Ruleset, Is.EqualTo(OrtrReplay.RulesetVsrgContinuous));
            Assert.That(Evaluate(etterna, chart).JudgeLevel, Is.EqualTo(7));
            Assert.That(PlayEvaluator.ParseOdOverride(etterna.Mods), Is.Null);
            Assert.That(chosen.Ruleset, Is.EqualTo(OrtrReplay.RulesetVsrgTimedOd));
            Assert.That(PlayEvaluator.ParseOdOverride(chosen.Mods), Is.EqualTo(7.0));
            Assert.That(Evaluate(chosen, chart).OdOverride, Is.EqualTo(7.0));
            Assert.That(own.Ruleset, Is.EqualTo(OrtrReplay.RulesetVsrgTimedOd));
            Assert.That(PlayEvaluator.ParseOdOverride(own.Mods), Is.Null);
        }

        [TestCase(false, "etterna")]
        [TestCase(false, "od")]
        [TestCase(false, "chart")]
        [TestCase(true, "etterna")]
        [TestCase(true, "od")]
        [TestCase(true, "chart")]
        public void TheTypingModesOdOverrideNeverReachesALanePlay(bool official, string choice)
        {
            // Switched on in the typing mode, the one place that offers it.
            skins.ShowOfficialRatings.Value = true;
            mods.OfficialMode = true;
            mods.ToggleMod(OdOverrideMod.Id);
            mods.SetOd(3.5);
            skins.ShowOfficialRatings.Value = official;
            mods.OfficialMode = official;

            var chart = Chart();
            Hold(chart);
            mods.ActiveMode = GameMode.Vsrg;
            if (choice == "etterna") ChooseEtterna(5);
            else if (choice == "od") ChooseOd(7);
            else ChooseChartOd();

            var expected = choice == "etterna" ? Etterna(5) : OsuMania(choice == "od" ? 7 : ChartOd);
            Assert.That(Play(chart), Is.EqualTo(expected));
            Assert.That(Header, Is.EqualTo(choice == "etterna" ? "Etterna · J5" : choice == "od" ? "osu!mania · OD 7" : "osu!mania · OD 5.5"));
            Assert.That(TimingBar, Is.EqualTo(choice == "etterna" ? "Etterna Judge (J5)" : choice == "od" ? "osu!mania OD 7" : "osu!mania OD 5.5"));
            Assert.That(Record(chart).Mods, Is.EqualTo(choice == "od" ? new[] { "od-override=7.0" } : Array.Empty<string>()));
            Assert.That(TileOd(chart), Is.EqualTo(choice == "od" ? 7.0 : ChartOd));

            // The lane modes neither list the mod nor let it be switched.
            Assert.That(mods.OdOverride, Is.Null);
            Assert.That(mods.GetActiveMods(), Is.Empty);
            Assert.That(mods.ToggleMod(OdOverrideMod.Id), Is.False);
            Assert.That(Listed(new ModSelectScreen(mods, skins.JudgeLevel)), Does.Not.Contain(OdOverrideMod.Id));
            Assert.That((ListsSetting(GameMode.Vsrg, "OD override"), ListsSetting(GameMode.Vsrg, "OD override value")), Is.EqualTo((false, false)));

            mods.ActiveMode = GameMode.Typing;
            mods.OfficialMode = true;
            Assert.That(mods.OdOverride, Is.EqualTo(3.5));
            Assert.That((ListsSetting(GameMode.Typing, "OD override"), ListsSetting(GameMode.Typing, "OD override value")), Is.EqualTo((true, true)));
        }

        // Settings > all modes and an import of the game's settings switch the typing mode's override while a lane mode is active.
        [Test]
        public void TheOdOverrideCanBeSwitchedForTheTypingModeFromALaneMode()
        {
            mods.OfficialMode = true;
            mods.ActiveMode = GameMode.Vsrg;

            mods.SetOdEnabled(true);
            mods.ActiveMode = GameMode.Typing;

            Assert.That(mods.OdOverride, Is.Not.Null);
        }

        private double TileOd(BeatmapDifficulty difficulty) =>
            (double)typeof(Game).GetMethod("PlayOdOf", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(game, new object[] { difficulty })!;

        private bool ListsSetting(GameMode mode, string label)
        {
            var environment = new SettingsEnvironment(skins, audio, () => new[] { "default" }, () => "default", _ => { }, () => true, () => { }, () => { },
                Mods: mods, Vsrg: Settings);
            foreach (var section in SettingsCatalog.Build(environment, mode))
            {
                foreach (var entry in section.Entries)
                {
                    if (entry is SettingRow row && row.Label == label) return true;
                }
            }
            return false;
        }

        [Test]
        public void ACustomRulesetIsJudgedAndShownAsTheDefault()
        {
            var custom = Get<RulesetLibrary>("rulesetLibrary").Clone("builtin:vsrg-timed-od9", "Mine");
            Settings.ActiveRulesetId.Value = custom.Id;
            skins.JudgeLevel.Value = 8;

            Assert.That(Play(Chart()), Is.EqualTo(Etterna(4)));
            Assert.That(TimingBar, Is.EqualTo("Etterna Judge (J4)"));
        }

        [Test]
        public void TheResultsNameTheOdThePlayWasJudgedAt()
        {
            var chart = Chart();
            Hold(chart);
            database = OpenRtDatabase.Open(root);
            writes = new DatabaseWriteQueue(database);
            Set("database", database);
            Set("dbWriteQueue", writes);
            Set("playStore", new PlayStore(database, writes));
            Set("currentBeatmapSet", chart.ParentSet);
            ChooseOd(7);
            Play(chart);

            Call("ShowResults");

            var result = Get<PlayResult>("playResult");
            Assert.That(result.ActiveRulesetName, Is.EqualTo("osu!mania OD 7"));
            Assert.That(result.ModsLabel, Is.EqualTo("OD 7.0"));
            HangGuard.Until(() => Get<PlayResult>("playResult").ReplayPath != null, "the replay to be saved");
        }

        [Test]
        public void APastOsuManiaLanePlayIsNotCalledOfficial()
        {
            // Timing figures say the play was judged again from its chart, so the OD is the chart's.
            var record = new PlayRecord
            {
                Ruleset = (int)OrtrReplay.RulesetVsrgTimedOd, OverallDifficulty = 8.0, Grade = "S", Accuracy = 99.0, RhythmScore = 12.5,
                MeanErrorMs = 4.0, P7Version = P7Evaluator.Version, P7Grade = "S"
            };

            var row = Game.ProjectScoreRow(record, isP7: false, DateTimeOffset.UtcNow);
            var past = Game.BuildPastPlayResult(record, preferP7: false, canExport: true, DateTimeOffset.UtcNow);

            Assert.That(row.JudgeLabel, Is.EqualTo("OD 8.0"));
            Assert.That(past.RatingText, Is.EqualTo("12.50"));
        }

        private static BeatmapDifficulty TypingChart()
        {
            var difficulty = new BeatmapDifficulty
            {
                Name = "Words", IsLoaded = true, ChartHash = new string('8', 64),
                Notes = new List<HitNote> { new() { Key = "F", StartTime = ChartTime.FromMilliseconds(5000), TypeString = "tap" } }
            };
            var set = new BeatmapSet { Meta = new BeatmapMeta { SongName = "Short Song" } };
            difficulty.ParentSet = set;
            set.Difficulties.Add(difficulty);
            return difficulty;
        }

        // The results, once the judging at P7 and the rating it gives have filled them in.
        private PlayResult JudgedResult()
        {
            HangGuard.Until(() => Get<PlayResult>("playResult").RatingText != ShownRating.PendingText, "the play to be judged at P7");
            return Get<PlayResult>("playResult");
        }

        // No database here, so no play can be saved; the results still judge it at P7 from its inputs.
        [Test]
        public void ALanePlayThatCannotBeSavedStillShowsItsP7Result()
        {
            var chart = Chart();
            Hold(chart);
            ChooseOd(0);
            skins.StandardizeP7Scores.Value = true;
            Play(chart);
            var mode = Get<VsrgGameMode>("vsrgGameMode");
            mode.HandleColumnPress(0, ChartTime.FromMilliseconds(600).Ticks);
            mode.HandleColumnRelease(0, ChartTime.FromMilliseconds(650).Ticks);

            Call("ShowResults");
            PlayResult result = JudgedResult();

            Assert.That(result.AlternateP7, Is.Not.Null);
            Assert.That((result.AlternateP7!.Good, result.AlternateP7.Miss), Is.EqualTo((1, 1)), "100 ms late is Good at P7");
            Assert.That(result.IsP7Selected, Is.True);
            Assert.That(result.CanExportReplay, Is.False);
        }

        [Test]
        public void ARhythmTyperPlayThatCannotBeSavedStillShowsItsP7Result()
        {
            var chart = TypingChart();
            Hold(chart);
            skins.JudgeLevel.Value = 4;
            game.StartGameplay(chart.ParentSet!, chart);
            var recorder = Get<OpenRT.Gameplay.Recording.ReplayRecorder>("replayRecorder");
            Assert.That(recorder.IsRecording, Is.True, "recorded in memory although nothing can be saved");
            var playfield = Get<PlayfieldDrawable>("playfield");
            recorder.RecordKeyDown("F", ChartTime.FromMilliseconds(5080).Ticks);
            playfield.HandleKeyDown("F", 5080);
            recorder.RecordKeyUp("F", ChartTime.FromMilliseconds(5120).Ticks);
            playfield.HandleKeyUp("F", 5120);

            Call("ShowResults");
            PlayResult result = JudgedResult();

            Assert.That(result.AlternateP7, Is.Not.Null);
            Assert.That(result.AlternateP7!.Good, Is.EqualTo(1), "80 ms late is Good at P7 and Great at J4");
        }

        // A ruleset of the player's own in the mode's library.
        private RulesetEntry Own(GameMode mode) => Get<RulesetLibrary>("rulesetLibrary")
            .Clone(mode == GameMode.Vsrg ? "builtin:vsrg-continuous-j4" : "builtin:typing-standard-j4", $"Mine {mode}");

        private string ActiveId(GameMode mode, KeymodeKey keymode) => (string)typeof(Game)
            .GetMethod("ActiveRulesetIdFor", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(game, new object[] { mode, keymode })!;

        private IReadOnlyList<string> HeaderChoices
        {
            get
            {
                Call("RefreshSongSelectRulesetSnapshot");
                object snapshot = Field("songSelectRulesetSnapshot").GetValue(game)!;
                return (IReadOnlyList<string>)snapshot.GetType().GetProperty("Choices")!.GetValue(snapshot)!;
            }
        }

        [TestCase(GameMode.Typing)]
        [TestCase(GameMode.Vsrg)]
        public void TheHeaderMenuOffersNoRulesetOfThePlayersOwn(GameMode mode)
        {
            var own = Own(mode);
            var songSelect = new SongSelectScreen(root);
            Set("songSelectScreen", songSelect);
            var chart = mode == GameMode.Vsrg ? Chart() : TypingChart();
            Hold(chart);
            Set("currentScreen", ScreenState.Results);

            Assert.That(HeaderChoices, Has.None.EqualTo(own.Definition.Name));

            // Left and Right go round the list without landing on it.
            songSelect.SetFocus(SongSelectFocus.Ruleset);
            for (int i = 0; i < 12; i++)
            {
                Call("MoveSongSelectTopControl", 1);
                Assert.That(ActiveId(mode, chart.Keymode), Does.StartWith("builtin:"));
            }

            // Nor is there a tab after the built-in ones to choose it from.
            Call("SelectScoringPopoverTab", (ScoringPopoverTab)2);
            Assert.That((mode == GameMode.Vsrg ? Settings.ActiveRulesetId : Settings.TypingActiveRulesetId).Value, Does.StartWith("builtin:"));
        }

        [TestCase("typing")]
        [TestCase("lanes")]
        [TestCase("keymode")]
        public void ASavedRulesetOfThePlayersOwnFallsBackToTheDefault(string where)
        {
            var mode = where == "typing" ? GameMode.Typing : GameMode.Vsrg;
            var own = Own(mode);
            if (where == "typing") Settings.TypingActiveRulesetId.Value = own.Id;
            else if (where == "lanes") Settings.ActiveRulesetId.Value = own.Id;
            else Settings.SetProfileActiveRulesetId(KeymodeKey.Vsrg(4), own.Id);
            var chart = mode == GameMode.Vsrg ? Chart() : TypingChart();
            Hold(chart);
            Set("currentScreen", ScreenState.Results);
            string fallback = mode == GameMode.Vsrg ? "builtin:vsrg-continuous-j4" : "builtin:typing-standard-j4";

            // The header, and what the Rulesets screen is told is active.
            Assert.That(Header, Is.EqualTo(mode == GameMode.Vsrg ? "Etterna · J4" : "RhythmTyper · J4"));
            Assert.That(ActiveId(mode, chart.Keymode), Is.EqualTo(fallback));

            // The play and its timing bar.
            game.StartGameplay(chart.ParentSet!, chart);
            if (mode == GameMode.Vsrg)
            {
                Assert.That(Judged(), Is.EqualTo(Etterna(4)));
                Assert.That(TimingBar, Is.EqualTo("Etterna Judge (J4)"));
            }
            else
            {
                Assert.That(Get<ScoreProcessor>("scoreProcessor").JudgeLevel, Is.EqualTo(4));
                Assert.That(Get<PlayfieldDrawable>("playfield").URBar.ActiveRuleset?.Name,
                    Is.EqualTo(CustomRulesetPresets.TypingStandard(4).Name));
            }

            Assert.That(Get<RulesetLibrary>("rulesetLibrary").TryGetById(own.Id, out _), Is.True, "the player's file is kept");
        }

        [Test]
        public void TheResultsStillOfferARulesetOfThePlayersOwn()
        {
            var library = Get<RulesetLibrary>("rulesetLibrary");
            var levelled = Own(GameMode.Vsrg).Definition.Clone();
            levelled.Name = "Levelled";
            levelled.Abbreviation = "LV";
            levelled.Levels = new[] { new CustomRulesetLevel("L1", 1.0), new CustomRulesetLevel("L2", 0.8) };
            library.SaveCustom("levelled", levelled);
            var chart = Chart();
            Hold(chart);
            database = OpenRtDatabase.Open(root);
            writes = new DatabaseWriteQueue(database);
            Set("database", database);
            Set("dbWriteQueue", writes);
            Set("playStore", new PlayStore(database, writes));
            Set("currentBeatmapSet", chart.ParentSet);
            Play(chart);

            Call("ShowResults");

            var offered = Get<PlayResult>("playResult").AvailableRulesetNames;
            // One with strictness levels scores at its first.
            Assert.That(offered, Does.Contain("Mine Vsrg (ET · J4)").And.Contain("Levelled (LV · L1)"));
            HangGuard.Until(() => Get<PlayResult>("playResult").ReplayPath != null, "the replay to be saved");
        }

        [TestCase("builtin:vsrg-continuous-j7")]
        [TestCase("builtin:vsrg-timed-chart-od")]
        public void ALanePlayOfAMissingChartShowsNoPpOfficialOrOd(string id)
        {
            var chart = Chart();
            Settings.ActiveRulesetId.Value = id;
            var replay = Record(chart);
            replay.WindowsTicks = null;
            var record = PlayEvaluator.Evaluate(replay, "replay.ortr", "", 0, 0);

            var row = Game.ProjectScoreRow(record, isP7: false, DateTimeOffset.UtcNow);
            var past = Game.BuildPastPlayResult(record, preferP7: false, canExport: false, DateTimeOffset.UtcNow);

            Assert.That(row.JudgeLabel, Is.Null);
            Assert.That(past.RatingLabel, Is.EqualTo(PlayRating.ScoreLabel));
        }

        [Test]
        public void DoubleTimeScalesTheWindowsOfTheChosenOd()
        {
            var chart = Chart();
            Hold(chart);
            ChooseOd(7);
            mods.ActiveMode = GameMode.Vsrg;
            mods.ToggleMod("double-time");

            var replay = Record(chart);

            var mode = Get<VsrgGameMode>("vsrgGameMode");
            var judged = (TickJudgeWindows)typeof(VsrgGameMode)
                .GetField("activeWindows", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(mode)!;
            // The 300 window of OD 7 is 64 - 3 x 7 = 43 ms, and 64.5 ms of chart time at 1.5x.
            Assert.That(judged.Perfect, Is.EqualTo(645_000L));
            Assert.That(replay.RatePermille, Is.EqualTo(1500UL));
            Assert.That(replay.WindowsTicks,
                Is.EqualTo(new[] { judged.Marvelous, judged.Perfect, judged.Great, judged.Good, judged.Bad, judged.Miss }));
        }

        [Test]
        public void ARetryTakesTheMenusChoiceOfThatMoment()
        {
            var chart = Chart();
            Hold(chart);
            ChooseEtterna(7);
            Assert.That(Play(chart), Is.EqualTo(Etterna(7)));

            ChooseOd(3);
            Call("RetryPlay");

            Assert.That(Judged(), Is.EqualTo(OsuMania(3)));
        }

        [Test]
        public void TheOsuManiaTabChoosesTheChartsOdAndKeepsAChosenOne()
        {
            var chart = Chart();
            Hold(chart);
            Set("currentScreen", ScreenState.Results);

            Call("SelectScoringPopoverTab", ScoringPopoverTab.OsuMania);
            Assert.That(Settings.ActiveRulesetId.Value, Is.EqualTo("builtin:vsrg-timed-chart-od"));
            Assert.That(Play(chart), Is.EqualTo(OsuMania(ChartOd)));

            ChooseOd(3);
            Call("SelectScoringPopoverTab", ScoringPopoverTab.OsuMania);
            Assert.That(Play(chart), Is.EqualTo(OsuMania(3)));
        }

        [TestCase("builtin:vsrg-timed-od3", 1, "builtin:vsrg-timed-od9")]
        [TestCase("builtin:vsrg-timed-od3", -1, "builtin:vsrg-continuous-j9")]
        [TestCase("builtin:vsrg-timed-chart-od", 1, "builtin:vsrg-timed-od9")]
        public void LeftAndRightStepOnFromOd8ForAnOdWithoutARow(string chosen, int direction, string next)
        {
            var songSelect = new SongSelectScreen(root);
            Set("songSelectScreen", songSelect);
            var chart = Chart();
            Hold(chart);
            Set("currentScreen", ScreenState.Results);
            Settings.ActiveRulesetId.Value = chosen;
            Call("RefreshSongSelectRulesetSnapshot");
            songSelect.SetFocus(SongSelectFocus.Ruleset);

            Call("MoveSongSelectTopControl", direction);

            Assert.That(Settings.ActiveRulesetId.Value, Is.EqualTo(next));
        }

        [Test]
        public void TheModMenuListsNoJudgeForTheLaneModes()
        {
            var menu = new ModSelectScreen(mods, skins.JudgeLevel);
            Assert.That(Listed(menu), Does.Contain(ModSelectScreen.JudgeId));

            mods.ActiveMode = GameMode.Vsrg;

            Assert.That(Listed(menu), Does.Contain("autoplay").And.Not.Contain(ModSelectScreen.JudgeId));
        }

        // Every row the keys reach, walked from the top.
        private static List<string> Listed(ModSelectScreen menu)
        {
            menu.Open();
            var seen = new List<string>();
            for (int i = 0; i < 40; i++)
            {
                if (menu.FocusedModId is { } id && !seen.Contains(id)) seen.Add(id);
                menu.HandleKey(Veldrid.Key.Down, Veldrid.ModifierKeys.None);
            }
            return seen;
        }

        [Test]
        public void TheJudgeSettingIsListedForTheTypingModeOnly() =>
            Assert.That((ListsSetting(GameMode.Typing, "Judge"), ListsSetting(GameMode.Vsrg, "Judge")), Is.EqualTo((true, false)));
    }
}
