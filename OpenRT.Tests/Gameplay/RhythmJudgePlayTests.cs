using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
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
using OpenRT.Input;
using OpenRT.Localization;
using OpenRT.Rating;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Tests.Localization;
using OpenRT.Timing;
using OpenRT.UI.Preview;
using Veldrid;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// Whole plays through the game host: started the way the game starts one, played with key events on a clock the test
    /// moves, and read back from the results, the library, the replay file and a watched replay.
    /// </summary>
    [TestFixture]
    public class RhythmJudgePlayTests
    {
        private const int AudioMs = 12;
        private const int ReleaseMs = 40;

        private string root = "";
        private AudioManager audio = null!;
        private ModManager mods = null!;
        private Game game = null!;
        private IGameInputHost input = null!;
        private readonly Clock clock = new();
        private OpenRtDatabase database = null!;
        private DatabaseWriteQueue writes = null!;

        // A play's time, moved by the test alone.
        private sealed class Clock : IClock
        {
            public double CurrentTime { get; set; }
            public double Rate { get; set; } = 1.0;
            public bool IsRunning => false;
        }

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-rhythm-judge-play-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            audio = new AudioManager();
            game = new Game(new StorageLocation(root, StorageKind.Temporary));
            var skins = new SkinManager(Path.Combine(root, "Skins"));
            skins.AudioOffset.Value = AudioMs;
            skins.ReleaseOffsetMs.Value = ReleaseMs;
            mods = new ModManager();
            var scores = new ScoreProcessor();
            var playfield = new PlayfieldDrawable(skins, audio, scores);
            database = OpenRtDatabase.Open(root);
            writes = new DatabaseWriteQueue(database);
            Set("audioManager", audio);
            Set("skinManager", skins);
            Set("scoreProcessor", scores);
            Set("modManager", mods);
            Set("playfield", playfield);
            Set("autoplay", new AutoplayEngine(playfield, audio, scores) { IsEnabled = false });
            Set("rulesetLibrary", new RulesetLibrary(root));
            Set("shownRatings", new ShownRatings(new RatingCache(Path.Combine(root, "ratings.json"), persist: false)));
            // The background work a play pauses does not exist without a window.
            Set("ratingsPausedForPlay", true);
            Set("database", database);
            Set("dbWriteQueue", writes);
            Set("playStore", new PlayStore(database, writes));
            var host = typeof(Game).GetNestedType("InputHost", BindingFlags.NonPublic)!;
            input = (IGameInputHost)Activator.CreateInstance(host, game)!;
        }

        [TearDown]
        public void TearDown()
        {
            game.Dispose();
            writes.Dispose();
            database.Dispose();
            audio.Dispose();
            // After a play the game reads the player's rating in the background, and Windows does not delete an open database.
            HangGuard.Until(() =>
            {
                try
                {
                    if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
                    return true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return false;
                }
            }, "the game to let go of its files");
        }

        // A player who set no name is called by the words in use, also in a result built before they changed.
        private static void AssertTheUnnamedPlayerFollowsTheWords(PlayResult result)
        {
            Assert.That(result.PlayerName, Is.EqualTo(Texts.Common.PlayerUnnamed()));
            using var folder = new TextFolder();
            folder.Write("en", "common", "common-player-unnamed = Somebody\n");
            using (TextStore.Use(TextSet.Read(folder.Path, TextSet.English, _ => { }, FluentFiles.ReadBuiltIn())))
                Assert.That(result.PlayerName, Is.EqualTo("Somebody"));
        }

        private static FieldInfo Field(string name) => typeof(Game).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!;

        private void Set(string name, object? value) => Field(name).SetValue(game, value);

        private T Get<T>(string name) => (T)Field(name).GetValue(game)!;

        private object? Call(string method, params object?[] arguments) =>
            typeof(Game).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(game, arguments);

        private ScoreProcessor Scores => Get<ScoreProcessor>("scoreProcessor");
        private PlayfieldDrawable Playfield => Get<PlayfieldDrawable>("playfield");
        private VsrgGameMode Lanes => Get<VsrgGameMode>("vsrgGameMode");

        // ---- Charts ----

        private static BeatmapDifficulty WithSet(BeatmapDifficulty difficulty)
        {
            var set = new BeatmapSet { Meta = new BeatmapMeta { SongName = "Short Song" } };
            difficulty.ParentSet = set;
            set.Difficulties.Add(difficulty);
            return difficulty;
        }

        private static HitNote Hold(string key, byte column, int start, int end) => new()
        {
            Key = key, Column = column, TypeString = "hold",
            StartTime = ChartTime.FromMilliseconds(start), EndTime = ChartTime.FromMilliseconds(end)
        };

        private static HitNote Tap(string key, byte column, int start) =>
            new() { Key = key, Column = column, TypeString = "tap", StartTime = ChartTime.FromMilliseconds(start) };

        // Three keys or lanes with the same notes in both modes; the last thing of the chart is a hold's release.
        private static List<HitNote> Notes() => new()
        {
            Hold("A", 0, 1000, 2000), Tap("S", 1, 1500), Hold("D", 2, 2500, 3000), Tap("A", 0, 5000),
            Hold("F", 3, 5100, 5300), Hold("S", 1, 5500, 6500)
        };

        private static BeatmapDifficulty TypingChart()
        {
            var chart = new BeatmapDifficulty { Name = "Words", IsLoaded = true, ChartHash = new string('8', 64), Notes = Notes() };
            chart.TypingSections.Add(new TypingSection
            {
                Text = "hi", StartTime = ChartTime.FromMilliseconds(3500), EndTime = ChartTime.FromMilliseconds(4500)
            });
            return WithSet(chart);
        }

        private static BeatmapDifficulty LaneChart() => WithSet(new BeatmapDifficulty
        {
            Name = "Lanes", Mode = GameMode.Vsrg, KeyCount = 4, IsLoaded = true, ChartHash = new string('7', 64), Notes = Notes()
        });

        private static BeatmapDifficulty ChartOf(GameMode mode) => mode == GameMode.Vsrg ? LaneChart() : TypingChart();

        // ---- Playing ----

        private enum Do { Down, Up, Type, Pause, Resume, LoseFocus }

        // At is the chart time the clock shows when the event is handled; an event stamped Early happened that long before.
        private readonly record struct Move(double At, Do What, string Key = "", double Early = 0);

        private static readonly Dictionary<string, int> LaneOf = new() { ["A"] = 0, ["S"] = 1, ["D"] = 2, ["F"] = 3 };

        private Key KeyFor(string name, BeatmapDifficulty chart)
        {
            if (chart.Mode != GameMode.Vsrg) return Enum.Parse<Key>(name);
            var map = Get<VsrgSettings>("vsrgSettings").GetKeybindMap(chart.Keymode);
            return Enum.GetValues<Key>().First(k => map.TryResolveColumn(k, out byte column) && column == LaneOf[name]);
        }

        // Starts a play, or a watched replay's clock, and sets what the game's update step sets before each tick.
        private void OnTestClock(double rate)
        {
            clock.Rate = rate;
            clock.CurrentTime = -1000;
            Get<InterpolatingFramedClock>("masterClock").ChangeSource(clock);
            Call("ApplyPlayOffsets");
        }

        private bool PlayEnded => !double.IsNaN(Get<double>("resultsDueMs"));

        // The update steps of a running play up to a moment: the clock moves on in small steps, and the game judges what time
        // alone decides, plays a watched replay and notices the end. Once it has, the results are the test's to ask for.
        private void RunTo(double to)
        {
            while (clock.CurrentTime < to && !PlayEnded)
            {
                double step = Math.Min(10, to - clock.CurrentTime);
                MoveClock(clock.CurrentTime + step);
                Call("UpdatePlay", clock.CurrentTime, step, new Vector2(1920f, 1080f));
            }
        }

        private void MoveClock(double to)
        {
            clock.CurrentTime = to;
            Get<InterpolatingFramedClock>("masterClock").ProcessFrame();
        }

        private void Apply(Move move, BeatmapDifficulty chart)
        {
            switch (move.What)
            {
                case Do.Down:
                    input.PlayfieldKeyDown(new TimestampedKeyEvent(KeyFor(move.Key, chart), true, ModifierKeys.None, -move.Early));
                    break;
                case Do.Up:
                    input.PlayfieldKeyUp(new TimestampedKeyEvent(KeyFor(move.Key, chart), false, ModifierKeys.None, -move.Early));
                    break;
                case Do.Type:
                    input.PlayfieldText(move.Key[0]);
                    break;
                case Do.Pause:
                    Call("PausePlay");
                    break;
                case Do.Resume:
                    Call("ResumePlay");
                    break;
                case Do.LoseFocus:
                    Call("ReleaseKeysOnFocusLoss");
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(move), move.What, "Unknown move.");
            }
        }

        // The level of both modes, chosen as the menus save it.
        private void ChooseLevel(int level)
        {
            Get<SkinManager>("skinManager").RhythmJudgeLevel.Value = level;
            Get<VsrgSettings>("vsrgSettings").ActiveRulesetId.Value = VsrgRulesetChoice.IdOfRhythmJudge(level);
        }

        private double RateOf(string mod) => mod == "half-time" ? 0.75 : mod == "double-time" ? 1.5 : 1.0;

        private void Start(BeatmapDifficulty chart, string mod)
        {
            mods.ActiveMode = chart.Mode;
            if (mod.Length > 0 && !mods.IsModActive(mod)) mods.ToggleMod(mod);
            game.StartGameplay(chart.ParentSet!, chart);
            OnTestClock(RateOf(mod));
        }

        // Shows the results and waits for the replay to be saved; returns the saved file.
        private string Finish(double at)
        {
            MoveClock(at);
            Call("ShowResults");
            HangGuard.Until(
                () => Get<PlayResult>("playResult") is { ReplayPath: not null } result && result.RatingText != ShownRating.PendingText,
                "the replay to be saved and the play to be judged at R7");
            return Path.Combine(root, Get<PlayResult>("playResult").ReplayPath!);
        }

        private string Play(BeatmapDifficulty chart, string mod, IEnumerable<Move> moves)
        {
            Start(chart, mod);
            foreach (var move in moves)
            {
                MoveClock(move.At);
                Apply(move, chart);
            }
            return Finish(20_000);
        }

        // ---- A play without a level ----

        private static List<Move> PlainPlay(GameMode mode)
        {
            var moves = new List<Move>
            {
                new(1010, Do.Down, "A"), new(1505, Do.Down, "S"), new(1580, Do.Up, "S"), new(1700, Do.Up, "A"),
                new(1800, Do.Down, "A"), new(2050, Do.Up, "A"),
                new(2520, Do.Down, "D"), new(2600, Do.Pause), new(2600, Do.Up, "D"), new(2600, Do.Resume),
                new(2650, Do.Down, "D"), new(3010, Do.Up, "D"),
                new(5020, Do.Down, "A"), new(5030, Do.Up, "A", Early: 40),
                new(5200, Do.Down, "F", Early: 400), new(5310, Do.Up, "F"),
                new(5510, Do.Down, "S"), new(6800, Do.Up, "S")
            };
            if (mode == GameMode.Typing)
            {
                moves.Add(new(3600, Do.Type, "h"));
                moves.Add(new(3700, Do.Type, "i"));
            }
            return moves.OrderBy(m => m.At).ToList();
        }

        // The stored inputs are as the game recorded them before Rhythm Judge could be chosen: the hash is of the replay's bytes
        // without its results, the chart it names, and when, by which build and for how long on the wall clock it was paused. The results
        // are what judging that recording gives. The rules without a Rhythm Judge level are the chart's OD in the typing mode's
        // official ratings, and Etterna J4 in the lane modes. Shown is grade, score, accuracy, max combo, and the counts from
        // Marvelous to Miss.
        [TestCase(GameMode.Typing, "", "e7bebf1941d21e0872f7e106ac643d326e74410e8b44fd411938eacec4249b2f", "C 2505 77.27273 7: 0 8 0 1 0 2")]
        [TestCase(GameMode.Typing, "double-time", "cde7dd26177469557edbd17638d51e3f618450703df7a741daa261a7d68bc11a", "C 2555 79.54545 8: 0 8 0 1 1 1")]
        [TestCase(GameMode.Vsrg, "", "c71bbd98c6ffa58cbad9661e525c6baf315f07b8a94bea994e78dd1f0f7895af", "F 779078 22.90397 4: 5 0 0 1 0 1")]
        [TestCase(GameMode.Vsrg, "double-time", "8f4a2e4a7ab0cad0b9c00cd1f4437e939e5e5fe67bf1d66817e800609538afa9", "F 804096 32.01682 4: 5 0 1 0 0 1")]
        public void APlayWithoutALevelStoresItsInputsAsBeforeAndItsFileJudgesAsItPlayed(GameMode mode, string mod, string inputs, string results)
        {
            if (mode == GameMode.Typing)
            {
                Get<SkinManager>("skinManager").ShowOfficialRatings.Value = true;
                mods.OfficialMode = true;
            }
            else
            {
                Get<VsrgSettings>("vsrgSettings").ActiveRulesetId.Value = VsrgRulesetChoice.IdOfJudge(4);
            }
            BeatmapDifficulty chart = ChartOf(mode);
            string file = Play(chart, mod, PlainPlay(mode));

            PlayResult result = Get<PlayResult>("playResult");
            OrtrReplay replay = OrtrPackage.Read(file).Replay;
            OrtrRejudgeResult rejudged = mode == GameMode.Vsrg
                ? OrtrPackage.RejudgeVsrg(replay, chart).RejudgeResult
                : OrtrPackage.Rejudge(replay, chart);
            TickJudgeSummary again = rejudged.Summary;

            string dump = string.Join(" ", replay.Events.Select(e => $"{e.TimeTicks}:{e.Key}:{(int)e.Kind}"))
                + " | " + string.Join(" ", replay.Pauses.Select(p => $"{p.TimeTicks}:{p.StartEventIndex}-{p.EndEventIndex}"))
                + " | " + string.Join(" ", replay.Typing.Select(t => $"{t.TimeTicks}:{(int)t.Kind}:{t.CharScalar}"))
                + $" | {string.Join(",", replay.WindowsTicks!)} | {string.Join(",", replay.Mods)} | {replay.ProfileId} | {replay.StoryboardVisuals}"
                + $" | {replay.Results!.Score} {replay.Results.Accuracy} {replay.Results.MaxCombo} {string.Join(",", replay.Results.Counts)} {result.Grade}";

            replay.Results = null;
            replay.ChartHash = new byte[32];
            replay.FirstTicks = null;
            replay.ProfileId = null;
            replay.PlayedAtUnixSeconds = 0;
            replay.GameVersion = "any";
            replay.Pauses = replay.Pauses.Select(pause => pause with { DurationMs = 0 }).ToList();
            string stored = Convert.ToHexStringLower(SHA256.HashData(OrtrPackage.EncodeReplayCbor(replay)));

            Assert.Multiple(() =>
            {
                Assert.That(stored, Is.EqualTo(inputs), "the stored inputs: " + dump);
                Assert.That(Shown(result), Is.EqualTo(results), "the results of the play: " + dump);
                // The file judged again gives what the play gave.
                Assert.That(rejudged.MatchesStoredResults, Is.True, rejudged.MismatchDetail);
                Assert.That(
                    FormattableString.Invariant($"{again.Score} {again.AccuracyE5 / 100_000.0:F5} {again.MaxCombo}: {again.Marvelous} {again.Perfect} {again.Great} {again.Good} {again.Bad} {again.Miss}"),
                    Is.EqualTo(Shown(result)[(result.Grade.Length + 1)..]), "the file judged again");
            });
            // The plays press and release, and reach the recorder's rule that stored times never go back.
            Assert.That(replay.Events, Has.Count.EqualTo(16));
            Assert.That(replay.Events.Zip(replay.Events.Skip(1)).Count(pair => pair.First.TimeTicks == pair.Second.TimeTicks), Is.GreaterThanOrEqualTo(2));
        }

        // ---- The rules before Rhythm Judge, with inputs that come late. ----

        // The chart's OD in the typing mode's official ratings, or the named rules in the lane mode.
        private void ChooseOlderRules(GameMode mode, string lanes = "")
        {
            if (mode == GameMode.Typing)
            {
                Get<SkinManager>("skinManager").ShowOfficialRatings.Value = true;
                mods.OfficialMode = true;
                return;
            }

            Get<VsrgSettings>("vsrgSettings").ActiveRulesetId.Value = lanes == "od8" ? VsrgRulesetChoice.IdOfOd(8) : VsrgRulesetChoice.IdOfJudge(4);
        }

        // A note long after the ones a test is about, so that the play does not end while the test is still playing it.
        private static HitNote LaterNote() => Tap("F", 3, 9000);

        // Saves the play that is running, judges its file again and watches it: each has to give what the play gave.
        private void AssertTheReplayAgrees(GameMode mode, BeatmapDifficulty chart, double rate)
        {
            string file = Finish(20_000);
            PlayResult live = Get<PlayResult>("playResult");
            List<string> judged = Judgments(mode);

            OrtrReplay replay = OrtrPackage.Read(file).Replay;
            Assert.That(replay.RhythmJudgeLevel, Is.Null, "the play was judged by the older rules");
            OrtrRejudgeResult rejudged = mode == GameMode.Vsrg
                ? OrtrPackage.RejudgeVsrg(replay, chart).RejudgeResult
                : OrtrPackage.Rejudge(replay, chart);
            Assert.That(rejudged.MatchesStoredResults, Is.True, rejudged.MismatchDetail);

            Call("StartReplayPlayback", live.ReplayPath);
            Assert.That(game.IsWatchingReplay, Is.True);
            OnTestClock(rate);
            RunTo(20_000);
            Call("ShowResults");
            Assert.That(Judgments(mode), Is.EqualTo(judged), "watched");
            Assert.That(Shown(Get<PlayResult>("playResult")), Is.EqualTo(Shown(live)), "watched");
        }

        private int MissesNow(GameMode mode) => mode == GameMode.Vsrg ? Lanes.GetCurrentSummary()!.Miss : Scores.CountMiss;

        // The press is 5 ms inside the miss window. The frame on screen by the time it is handled is 20 ms past the window.
        // Under these rules a press that late in the window can still count as a miss; either way it is the press that is judged.
        [TestCase(GameMode.Typing, "", "")]
        [TestCase(GameMode.Typing, "", "double-time")]
        [TestCase(GameMode.Vsrg, "j4", "")]
        [TestCase(GameMode.Vsrg, "j4", "half-time")]
        [TestCase(GameMode.Vsrg, "od8", "")]
        [TestCase(GameMode.Vsrg, "od8", "double-time")]
        public void APressHandledAfterTheFrameThatPassedItsNoteHits(GameMode mode, string lanes, string mod)
        {
            double rate = RateOf(mod);
            ChooseOlderRules(mode, lanes);
            BeatmapDifficulty chart = ChartOf(mode);
            chart.Notes = new List<HitNote> { Tap("S", 1, 3000), LaterNote() };
            chart.TypingSections.Clear();

            Start(chart, mod);
            long miss = mode == GameMode.Vsrg ? Get<VsrgGameMode>("vsrgGameMode").ActiveWindows.Miss : Scores.TickWindows.Miss;
            double closes = 3000 + InputTiming.TicksToMilliseconds(miss) + AudioMs * rate;
            RunTo(closes + 20 * rate);
            Assert.That(MissesNow(mode), Is.Zero, "a miss shows only once nothing late can still hit");
            Apply(new Move(clock.CurrentTime, Do.Down, "S", Early: 25), chart);

            long? error = mode == GameMode.Vsrg
                ? Lanes.GetCurrentSummary()!.Events.Single().ErrorTicks
                : Scores.Judgments.Single().ExactErrorTicks;
            Assert.That(error, Is.LessThan(miss), "the note was judged by the press, not as one nobody pressed");
            AssertTheReplayAgrees(mode, chart, rate);
        }

        // A hold is let go just before a section runs out, and the release arrives after a frame past the section's end.
        [Test]
        public void AReleaseBeforeASectionRunsOutIsJudgedBeforeTheSection()
        {
            ChooseOlderRules(GameMode.Typing);
            BeatmapDifficulty chart = ChartOf(GameMode.Typing);
            chart.Notes = new List<HitNote> { Hold("A", 0, 3000, 8000) };
            chart.TypingSections.Clear();
            chart.TypingSections.Add(new TypingSection
            {
                Text = "abcd", StartTime = ChartTime.FromMilliseconds(4000), EndTime = ChartTime.FromMilliseconds(4500)
            });

            Start(chart, "");
            double Clock(double judged) => judged + AudioMs;
            RunTo(Clock(3000));
            Apply(new Move(clock.CurrentTime, Do.Down, "A"), chart);
            foreach (string letter in new[] { "a", "b", "c" })
            {
                RunTo(clock.CurrentTime < Clock(4100) ? Clock(4100) : clock.CurrentTime + 100);
                Apply(new Move(clock.CurrentTime, Do.Type, letter), chart);
            }
            RunTo(Clock(4500.3));
            Apply(new Move(clock.CurrentTime, Do.Up, "A", Early: 0.4), chart);

            AssertTheReplayAgrees(GameMode.Typing, chart, 1.0);
        }

        // The last letter of a section is typed in the update step of a later key, so the section ends at that key's time. The
        // free typing key, a note's key and the release of a hold follow, all around the quiet time after the section.
        [Test]
        public void AReleaseAfterTheTypingKeyNearTheQuietTimeIsJudgedWhereItHappened()
        {
            ChooseOlderRules(GameMode.Typing);
            Get<SkinManager>("skinManager").ReleaseOffsetMs.Value = 0;
            double miss = InputTiming.TicksToMilliseconds(OfficialRtRules.ReleaseWindows(8.0, 1000).Miss);
            BeatmapDifficulty chart = ChartOf(GameMode.Typing);
            chart.OverallDifficulty = 8.0;
            chart.Notes = new List<HitNote> { Hold("A", 0, 3000, (int)(4720 + miss)), Tap("D", 2, 8000) };
            chart.TypingSections.Clear();
            chart.TypingSections.Add(new TypingSection
            {
                Text = "ok", StartTime = ChartTime.FromMilliseconds(4000), EndTime = ChartTime.FromMilliseconds(6000)
            });

            Start(chart, "");
            double Clock(double judged) => judged + AudioMs;
            RunTo(Clock(3000));
            Apply(new Move(clock.CurrentTime, Do.Down, "A"), chart);
            RunTo(Clock(4100));
            Apply(new Move(clock.CurrentTime, Do.Type, "o"), chart);
            RunTo(Clock(4230));
            Apply(new Move(clock.CurrentTime, Do.Down, "K", Early: 30), chart);
            Apply(new Move(clock.CurrentTime, Do.Down, "D"), chart);
            // A character carries the time of its key, and the game takes it after the keys of its update step.
            MoveClock(Clock(4200));
            Apply(new Move(clock.CurrentTime, Do.Type, "k"), chart);

            MoveClock(Clock(4701));
            input.ToggleFreeTyping(new TimestampedKeyEvent(Key.Tab, true, ModifierKeys.None, 0));
            MoveClock(Clock(4705));
            Apply(new Move(clock.CurrentTime, Do.Down, "S"), chart);
            MoveClock(Clock(4710));
            Apply(new Move(clock.CurrentTime, Do.Up, "A"), chart);

            Assert.That(Scores.CountMiss, Is.EqualTo(1), "the hold was let go too early");
            AssertTheReplayAgrees(GameMode.Typing, chart, 1.0);
        }

        // A key pressed right after the resume key is handled in the same update step, and its time lies before the pause.
        [TestCase("j4")]
        [TestCase("od8")]
        public void APressHandledWithTheResumeIsJudgedAfterThePause(string lanes)
        {
            ChooseOlderRules(GameMode.Vsrg, lanes);
            BeatmapDifficulty chart = LaneChart();
            chart.Notes = new List<HitNote> { Tap("S", 1, 3000), LaterNote() };

            Start(chart, "");
            double closes = 3000 + InputTiming.TicksToMilliseconds(Get<VsrgGameMode>("vsrgGameMode").ActiveWindows.Miss) + AudioMs;
            RunTo(closes + 3);
            Apply(new Move(clock.CurrentTime, Do.Pause), chart);
            Apply(new Move(clock.CurrentTime, Do.Resume), chart);
            Apply(new Move(clock.CurrentTime, Do.Down, "S", Early: 8), chart);

            AssertTheReplayAgrees(GameMode.Vsrg, chart, 1.0);
        }

        // A hold is let go by a key stamped before a press that was already taken, so the replay stores the release at that
        // press's time. The stamped time lies just before the earliest release that keeps the hold, the stored time just after.
        [TestCase("j4")]
        [TestCase("od8")]
        public void AReleaseStampedBeforeThePressAheadOfItIsJudgedAtThatPress(string lanes)
        {
            ChooseOlderRules(GameMode.Vsrg, lanes);
            BeatmapDifficulty chart = LaneChart();
            chart.Notes = new List<HitNote> { Hold("A", 0, 3000, 5000), Tap("S", 1, 4850), LaterNote() };

            Start(chart, "");
            double miss = InputTiming.TicksToMilliseconds(Get<VsrgGameMode>("vsrgGameMode").ActiveWindows.Miss);
            // The clock time at which a release is judged one miss window before the hold's end.
            double earliest = 5000 - miss + AudioMs + ReleaseMs;
            RunTo(3000 + AudioMs);
            Apply(new Move(clock.CurrentTime, Do.Down, "A"), chart);
            RunTo(earliest + 10);
            Apply(new Move(clock.CurrentTime, Do.Down, "S"), chart);
            Apply(new Move(clock.CurrentTime, Do.Up, "A", Early: 20), chart);

            AssertTheReplayAgrees(GameMode.Vsrg, chart, 1.0);
        }

        // ---- Rhythm Judge. ----

        // A play with a break, a hold let go in a pause, a lost window, inputs stamped earlier than the ones ahead of them,
        // and a last release 180 ms late. Press(t) and Release(t) are the clock times at which an input is judged at chart
        // time t under this speed's offsets.
        private static List<Move> RhythmJudgePlay(GameMode mode, double rate)
        {
            double Press(double judged) => judged + AudioMs * rate;
            double Release(double judged) => judged + (AudioMs + ReleaseMs) * rate;

            var moves = new List<Move>
            {
                // A is let go 400 ms early, taken up again and released at its end.
                new(Press(1000), Do.Down, "A"), new(Press(1505), Do.Down, "S"), new(Release(1580), Do.Up, "S"),
                new(Release(1600), Do.Up, "A"), new(Press(1700), Do.Down, "A"), new(Release(2000), Do.Up, "A"),
                // D is let go while the play is paused and pressed again after it.
                new(Press(2500), Do.Down, "D"), new(2700, Do.Pause), new(2700, Do.Up, "D"), new(2700, Do.Resume),
                new(2701, Do.Down, "D"), new(Release(3000), Do.Up, "D"),
                new(Press(5000), Do.Down, "A"), new(Release(5060), Do.Up, "A"),
                // F's press is stamped before the release of A: it is stored, and judged, at that release's time.
                new(Release(5060) + 2, Do.Down, "F", Early: 100), new(Release(5300), Do.Up, "F"),
                // S is let go by a lost window, taken up again and released late, after the last object of the chart.
                new(Press(5500), Do.Down, "S"), new(5900, Do.LoseFocus), new(Press(5950), Do.Down, "S"),
                new(Release(6500 + 180 * rate), Do.Up, "S")
            };
            if (mode == GameMode.Typing)
            {
                moves.Add(new(3600, Do.Type, "h"));
                moves.Add(new(3700, Do.Type, "i"));
            }
            return moves.OrderBy(m => m.At).ToList();
        }

        // Every result in the order it was made: what the judge said of each press and release.
        private List<string> Judgments(GameMode mode) => mode == GameMode.Vsrg
            ? Lanes.GetCurrentSummary()!.Events.Select(e => e.ToString()).ToList()
            : Scores.Judgments.Select(j => $"{j.Result} {j.ExactErrorTicks} {j.IsRelease} {j.IsTyping} {j.Key}").ToList();

        private static string Shown(PlayResult r) => FormattableString.Invariant(
            $"{r.Grade} {r.Score} {r.Accuracy:F5} {r.MaxCombo}: {r.Marvelous ?? 0} {r.Perfect} {r.Great} {r.Good} {r.Bad} {r.Miss}");

        private static string Stored(PlayRecord r) => FormattableString.Invariant(
            $"{r.Grade} {r.Score} {r.AccuracyE5 / 100_000.0:F5} {r.MaxCombo}: {r.Marvelous} {r.Perfect} {r.Great} {r.Good} {r.Bad} {r.Miss}");

        // The expected results are worked out from docs/formats/ortr.md. They are those of R9, which is not the default level,
        // and of this test's offsets: a level or an offset lost on every way alike would still change them.
        [TestCase(GameMode.Typing, "half-time", "B 3419 82.20292 8: 8 1 0 0 2 0")]
        [TestCase(GameMode.Typing, "", "B 3444 82.33437 8: 9 0 0 0 2 0")]
        [TestCase(GameMode.Typing, "double-time", "B 3419 82.22396 8: 8 1 0 0 2 0")]
        [TestCase(GameMode.Vsrg, "half-time", "B 814616 80.42321 7: 7 1 0 0 2 0")]
        [TestCase(GameMode.Vsrg, "", "B 817839 80.56781 7: 8 0 0 0 2 0")]
        [TestCase(GameMode.Vsrg, "double-time", "B 814732 80.44636 7: 7 1 0 0 2 0")]
        public void ARhythmJudgePlayIsTheSameLiveStoredEvaluatedAndWatched(GameMode mode, string mod, string expected)
        {
            double rate = RateOf(mod);
            ChooseLevel(9);
            BeatmapDifficulty chart = ChartOf(mode);
            List<Move> moves = RhythmJudgePlay(mode, rate);

            // Live, up to just before the last release.
            Start(chart, mod);
            foreach (var move in moves.Take(moves.Count - 1))
            {
                RunTo(move.At);
                Apply(move, chart);
            }
            Move last = moves[^1];
            RunTo(last.At - 1);
            Assert.That(PlayEnded, Is.False, "the last hold can still be released");
            MoveClock(last.At);
            Apply(last, chart);
            string file = Finish(20_000);
            PlayResult live = Get<PlayResult>("playResult");
            List<string> judged = Judgments(mode);
            AssertTheUnnamedPlayerFollowsTheWords(live);

            // Two taps and four holds, each hold twice, and in the typing mode one section. Two holds were broken, so their
            // releases are Bad at best; nothing was missed, the late last release included.
            int results = mode == GameMode.Typing ? 11 : 10;
            Assert.That(live.Marvelous + live.Perfect + live.Great + live.Good + live.Bad + live.Miss, Is.EqualTo(results));
            Assert.That((live.Bad, live.Miss), Is.EqualTo((2, 0)), string.Join("\n", judged));
            Assert.That(judged, Has.Count.EqualTo(results));
            Assert.That(Shown(live), Is.EqualTo(expected), string.Join("\n", judged));

            // The replay file.
            OrtrReplay replay = OrtrPackage.Read(file).Replay;
            Assert.That(replay.Ruleset, Is.EqualTo(mode == GameMode.Vsrg ? OrtrReplay.RulesetRhythmJudgeLanes : OrtrReplay.RulesetRhythmJudgeTyping));
            Assert.That((replay.RhythmJudgeLevel, replay.RatePermille), Is.EqualTo((9, (ulong)(rate * 1000))));
            OrtrResults written = replay.Results!;
            Assert.That(
                (written.Score, written.MaxCombo, string.Join(" ", written.Counts)),
                Is.EqualTo(((ulong)live.Score, (ulong)live.MaxCombo,
                    $"{live.Marvelous} {live.Perfect} {live.Great} {live.Good} {live.Bad} {live.Miss}")));

            // The file judged again, by the format reader and by the evaluator the library uses.
            OrtrRejudgeResult rejudged = mode == GameMode.Vsrg
                ? OrtrPackage.RejudgeVsrg(replay, chart).RejudgeResult
                : OrtrPackage.Rejudge(replay, chart);
            Assert.That(rejudged.MatchesStoredResults, Is.True, rejudged.MismatchDetail);
            PlayEvaluation evaluated = PlayEvaluator.EvaluateDetailed(replay, "replay.ortr", "", 0, 0, chart.ParentSet, chart);
            Assert.That(evaluated.Rejudged, Is.True);
            Assert.That(evaluated.MatchesStoredResults, Is.True, evaluated.MismatchDetail);
            Assert.That(Stored(evaluated.Record), Is.EqualTo(Shown(live)));
            Assert.That(evaluated.HitErrorsMs, Is.EqualTo(live.HitErrors).Within(1e-9), "timing figures are of presses only");

            // The library's row, and what the lists make of it.
            PlayStore store = Get<PlayStore>("playStore");
            HangGuard.Until(() => store.GetBestPlayForChart(chart.ChartHash!) != null, "the play to be in the library");
            PlayRecord row = store.GetBestPlayForChart(chart.ChartHash!)!;
            Assert.That(Stored(row), Is.EqualTo(Shown(live)));
            Assert.That((row.JudgeLevel, row.RhythmJudgeLevel, row.R7Version), Is.EqualTo(((int?)null, (int?)9, R7Evaluator.Version)));
            Assert.That(Game.ProjectScoreRow(row, isR7: false, DateTimeOffset.UtcNow).Grade, Is.EqualTo(live.Grade));
            // The results, the library's row and the past result of it name the same level.
            Assert.That(
                (live.JudgeLabel, Game.ProjectScoreRow(row, isR7: false, DateTimeOffset.UtcNow).JudgeLabel,
                    Game.BuildPastPlayResult(row, preferR7: false, canExport: true, DateTimeOffset.UtcNow).JudgeLabel),
                Is.EqualTo(("R9", "R9", "R9")));
            Assert.That(Game.ProjectScoreRow(row, isR7: true, DateTimeOffset.UtcNow).Grade, Is.EqualTo(row.R7Grade));
            // R9 is stricter than R7, and the results screen offers the same R7 result as the library's row.
            Assert.That(row.R7Accuracy, Is.GreaterThan(live.Accuracy));
            Assert.That(live.AlternateR7!.Accuracy, Is.EqualTo(row.R7Accuracy).Within(1e-9));
            if (mode == GameMode.Typing)
                Assert.That(live.RatingLabel, Is.EqualTo(RatingWords.Heading(official: false)), "a Rhythm Judge play has no official rating");

            // Watched.
            Call("StartReplayPlayback", Get<PlayResult>("playResult").ReplayPath);
            Assert.That(game.IsWatchingReplay, Is.True);
            var hud = mode == GameMode.Vsrg ? Lanes.VsrgPlayfield.ScoreHUD : Playfield.ScoreHUD;
            Assert.That(hud.ReplayBadgeText, Does.Contain(Texts.Common.RhythmJudgeLevel(9)));
            OnTestClock(rate);
            RunTo(20_000);
            Call("ShowResults");
            Assert.That(Judgments(mode), Is.EqualTo(judged));
            Assert.That(Shown(Get<PlayResult>("playResult")), Is.EqualTo(Shown(live)));
            Assert.That(Get<PlayResult>("playResult").JudgeLabel, Is.EqualTo("R9"));
        }

        // The release of A happens 5 real ms inside its window. The frame on screen by then is 35 past the window, and the
        // release, stamped 40 before that frame, is handled after it.
        [TestCase(GameMode.Typing, "")]
        [TestCase(GameMode.Typing, "double-time")]
        [TestCase(GameMode.Vsrg, "")]
        [TestCase(GameMode.Vsrg, "double-time")]
        public void AnInputHandledAfterItsFrameIsJudgedAtItsOwnTime(GameMode mode, string mod)
        {
            double rate = RateOf(mod);
            ChooseLevel(7);
            BeatmapDifficulty chart = ChartOf(mode);
            chart.Notes = new List<HitNote> { Hold("A", 0, 1000, 2000), Tap("S", 1, 8000) };
            chart.TypingSections.Clear();
            (int Marvelous, int Bad, int Miss) Counted()
            {
                if (mode == GameMode.Typing) return (Scores.CountMarvelous, Scores.CountBad, Scores.CountMiss);
                VsrgJudgeSummary summary = Lanes.GetCurrentSummary()!;
                return (summary.Marvelous, summary.Bad, summary.Miss);
            }

            Start(chart, mod);
            var down = new Move(1000 + AudioMs * rate, Do.Down, "A");
            RunTo(down.At);
            Apply(down, chart);
            // Where the release window of R7 closes on the clock.
            double closes = 2000 + (204.75 + AudioMs + ReleaseMs) * rate;
            RunTo(closes + 35 * rate);
            Apply(new Move(clock.CurrentTime, Do.Up, "A", Early: 40), chart);

            Assert.That(Counted(), Is.EqualTo((1, 1, 0)), "the release was inside its window");

            // A miss still comes with the frames alone, shortly after its window: here the tap nobody presses.
            RunTo(8000 + 200 * rate);
            Assert.That(Counted(), Is.EqualTo((1, 1, 1)));

            OrtrReplay replay = OrtrPackage.Read(Finish(20_000)).Replay;
            OrtrRejudgeResult rejudged = mode == GameMode.Vsrg
                ? OrtrPackage.RejudgeVsrg(replay, chart).RejudgeResult
                : OrtrPackage.Rejudge(replay, chart);
            Assert.That(rejudged.MatchesStoredResults, Is.True, rejudged.MismatchDetail);
        }

        [TestCase(GameMode.Typing)]
        [TestCase(GameMode.Vsrg)]
        public void ARhythmJudgePlayOfAPastRowCanBeWatchedWhenItIsATypingPlay(GameMode mode)
        {
            ChooseLevel(7);
            BeatmapDifficulty chart = ChartOf(mode);
            Play(chart, "", RhythmJudgePlay(mode, 1.0));
            PlayStore store = Get<PlayStore>("playStore");
            HangGuard.Until(() => store.GetBestPlayForChart(chart.ChartHash!) != null, "the play to be in the library");

            PlayResult past = Game.BuildPastPlayResult(store.GetBestPlayForChart(chart.ChartHash!)!, preferR7: true, canExport: true, DateTimeOffset.UtcNow);

            // Past lane plays offer no watching under any rules.
            Assert.That(past.CanWatchReplay, Is.EqualTo(mode == GameMode.Typing));
            Assert.That(past.AlternateR7, Is.Null, "a play at R7 has no other view");
        }

        [TestCase(GameMode.Typing, "half-time")]
        [TestCase(GameMode.Typing, "double-time")]
        [TestCase(GameMode.Vsrg, "half-time")]
        [TestCase(GameMode.Vsrg, "double-time")]
        public void AutoplayUnderRhythmJudgeHasNoMiss(GameMode mode, string mod)
        {
            ChooseLevel(13);
            BeatmapDifficulty chart = ChartOf(mode);
            mods.ActiveMode = chart.Mode;
            mods.ToggleMod("autoplay");

            Start(chart, mod);
            RunTo(20_000);
            Call("ShowResults");

            PlayResult result = Get<PlayResult>("playResult");
            Assert.That((result.Marvelous, result.Miss, result.Grade), Is.EqualTo((mode == GameMode.Typing ? 11 : 10, 0, "SS")));
            Assert.That(result.Accuracy, Is.EqualTo(100.0));
            // An autoplay has no rating, and both modes say so in the same word.
            HangGuard.Until(() => Get<PlayResult>("playResult").RatingText != ShownRating.PendingText, "the rating tile");
            Assert.That(Get<PlayResult>("playResult").RatingText, Is.EqualTo(RatingWords.Unrated()));
        }

        // The typing game mode, which drives a play without the host, with inputs given as raw ticks and judged times.
        [Test]
        public void TheTypingGameModeRecordsAndWatchesARhythmJudgePlay()
        {
            var scores = Scores;
            var mode = new TypingGameMode(Playfield, new AutoplayEngine(Playfield, audio, scores) { IsEnabled = false }, scores,
                new OpenRT.Gameplay.Recording.ReplayRecorder());
            BeatmapDifficulty chart = TypingChart();
            const long Ms = 10_000;
            Playfield.JudgementOffsetMs = AudioMs;
            mode.BeginSession(new GameModeSessionConfig
            {
                Set = chart.ParentSet, Difficulty = chart, AudioOffsetMs = AudioMs, ReleaseOffsetMs = ReleaseMs, RecordReplay = true,
                TypingRulesetId = OrtrReplay.RulesetRhythmJudgeTyping, RhythmJudgeLevel = 9
            });

            void Down(long at, Key key) => mode.HandleKeyDown(key, false, at * Ms, at - AudioMs);
            void Up(long at, Key key) => mode.HandleKeyUp(key, at * Ms, at - AudioMs, at - AudioMs - ReleaseMs);

            Down(1012, Key.A);
            Down(1520, Key.S);
            // Stamped before the press of S, so stored and judged at that press's time.
            Up(1500, Key.A);
            Up(1600, Key.S);
            Down(2512, Key.D);
            mode.HandleReleaseAll(2900 * Ms, 2900 - AudioMs, 2900 - AudioMs - ReleaseMs);
            mode.HandleText('h', 3600 * Ms, 3600 - AudioMs);
            mode.HandleText('i', 3700 * Ms, 3700 - AudioMs);
            OrtrReplay replay = mode.Finish(20_000, 0)!;
            var live = (scores.Score, scores.AccuracyE5, scores.CountMiss, scores.CountBad);

            Assert.That((replay.Ruleset, replay.RhythmJudgeLevel), Is.EqualTo((OrtrReplay.RulesetRhythmJudgeTyping, (int?)9)));
            Assert.That(OrtrPackage.Rejudge(replay, chart).MatchesStoredResults, Is.True);

            mode.BeginSession(new GameModeSessionConfig
            {
                Set = chart.ParentSet, Difficulty = chart, ReplayPlayer = new OpenRT.Gameplay.Replay.ReplayPlayer(replay)
            });
            Assert.That((scores.ActiveRhythmJudgeLevel, Playfield.ReleaseOffsetMs), Is.EqualTo(((int?)9, (double)ReleaseMs)));
            mode.Update(20_000, 16);
            mode.Finish(20_000, 0);

            Assert.That((scores.Score, scores.AccuracyE5, scores.CountMiss, scores.CountBad), Is.EqualTo(live));
        }
    }
}
