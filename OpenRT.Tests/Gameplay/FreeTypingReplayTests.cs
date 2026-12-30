using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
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
using OpenRT.Gameplay.Recording;
using OpenRT.Gameplay.Replay;
using OpenRT.Gameplay.Scoring;
using OpenRT.Gameplay.Typing;
using OpenRT.Input;
using OpenRT.Rating;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Timing;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using OpenRT.UI.Preview;
using Veldrid;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// A replay shows the free typing box on purpose: what a player types there is a message to whoever watches. It is
    /// saved, watched and exported as it was typed, and it plays no part in judging.
    /// </summary>
    [TestFixture]
    public class FreeTypingReplayTests
    {
        private const int AudioMs = 12;
        // The moment of the window pump the inputs of a frame are stamped against.
        private const double FrameStampMs = 1_000_000;
        private const long SampleMs = 5;
        private const long ResultsMs = 20_000;

        private const int Cases = 200;
        private const int StepsPerCase = 120;
        private const long EndMs = 120_000;

        private static readonly Key[] PlayKeys = { Key.A, Key.S, Key.D, Key.F, Key.Space };

        private string root = "";
        private AudioManager audio = null!;
        private ModManager mods = null!;
        private Game game = null!;
        private OpenRtDatabase database = null!;
        private DatabaseWriteQueue writes = null!;
        private NotificationOverlay toasts = null!;
        private readonly Clock clock = new();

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
            root = Path.Combine(Path.GetTempPath(), "openrt-free-typing-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            audio = new AudioManager();
            game = new Game(new StorageLocation(root, StorageKind.Temporary));
            var skins = new SkinManager(Path.Combine(root, "Skins"));
            skins.AudioOffset.Value = AudioMs;
            skins.FreeTypingKey.Value = Key.Tab;
            mods = new ModManager();
            var scores = new ScoreProcessor();
            var playfield = new PlayfieldDrawable(skins, audio, scores);
            database = OpenRtDatabase.Open(root);
            writes = new DatabaseWriteQueue(database);
            toasts = new NotificationOverlay(_ => UiSkin.CreateDefault());
            Set("audioManager", audio);
            Set("skinManager", skins);
            Set("scoreProcessor", scores);
            Set("modManager", mods);
            Set("playfield", playfield);
            Set("autoplay", new AutoplayEngine(playfield, audio, scores) { IsEnabled = false });
            Set("typingGameMode", new TypingGameMode(playfield, Get<AutoplayEngine>("autoplay"), scores, Get<ReplayRecorder>("replayRecorder")));
            Set("notificationOverlay", toasts);
            Set("rulesetLibrary", new RulesetLibrary(root));
            Set("shownRatings", new ShownRatings(new RatingCache(Path.Combine(root, "ratings.json"), persist: false)));
            // The background work a play pauses does not exist without a window.
            Set("ratingsPausedForPlay", true);
            Set("database", database);
            Set("dbWriteQueue", writes);
            Set("playStore", new PlayStore(database, writes));

            var hostType = typeof(Game).GetNestedType("InputHost", BindingFlags.NonPublic)!;
            var host = (IGameInputHost)Activator.CreateInstance(hostType, game)!;
            var input = new InputStack(new RootShortcutsLayer(host));
            input.Push(new GameplayInputLayer(host));
            Set("inputStack", input);
        }

        [TearDown]
        public void TearDown()
        {
            game.Dispose();
            toasts.Dispose();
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

        private static FieldInfo Field(string name) => typeof(Game).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!;

        private void Set(string name, object? value) => Field(name).SetValue(game, value);

        private T Get<T>(string name) => (T)Field(name).GetValue(game)!;

        private object? Call(string method, params object?[] arguments) =>
            typeof(Game).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(game, arguments);

        private ScoreProcessor Scores => Get<ScoreProcessor>("scoreProcessor");
        private PlayfieldDrawable Playfield => Get<PlayfieldDrawable>("playfield");

        // What the free typing box shows, or null while it is closed.
        private string? Box => Playfield.Typing.Free.State is { IsOpen: true } state ? state.Text : null;

        // ---- Plays through the game. ----

        // A key that went down Early chart ms before the clock's time of its frame, with the character it typed, if any.
        private readonly record struct Stroke(Key Key, char Character, double Early, bool Released);

        private static Stroke Tap(Key key, char character = '\0', double early = 0) => new(key, character, early, Released: true);

        private static Stroke Hold(Key key, double early = 0) => new(key, '\0', early, Released: false);

        // One tick of the game: what the keyboard delivered by the time the clock showed At, and what the box shows then.
        private sealed record Frame(double At, string? Box, params Stroke[] Strokes);

        private static BeatmapDifficulty Chart(params (string Key, int AtMs)[] notes)
        {
            var chart = new BeatmapDifficulty
            {
                Name = "Messages", IsLoaded = true, ChartHash = new string('8', 64),
                Notes = notes.Select(note => new HitNote { Key = note.Key, TypeString = "tap", StartTime = ChartTime.FromMilliseconds(note.AtMs) }).ToList()
            };
            var set = new BeatmapSet { Meta = new BeatmapMeta { SongName = "Quiet Signal" } };
            chart.ParentSet = set;
            set.Difficulties.Add(chart);
            return chart;
        }

        private static void AddSection(BeatmapDifficulty chart, string text, int startMs, int endMs) => chart.TypingSections.Add(new TypingSection
        {
            Text = text, StartTime = ChartTime.FromMilliseconds(startMs), EndTime = ChartTime.FromMilliseconds(endMs)
        });

        private static int SpeedPermilleOf(string speed) => speed switch
        {
            "0.75x" => 750,
            "1.50x" => 1500,
            _ => 1000,
        };

        private static double RateOf(string speed) => SpeedPermilleOf(speed) / (double)InputTiming.RatePermilleScale;

        // Without Rhythm Judge the chart is played by the official ratings' rules, which are replay ruleset 0.
        private void ChooseRules(bool rhythmJudge)
        {
            Get<SkinManager>("skinManager").ShowOfficialRatings.Value = !rhythmJudge;
            mods.OfficialMode = !rhythmJudge;
        }

        private void OnTestClock(double rate)
        {
            clock.Rate = rate;
            clock.CurrentTime = -1000;
            Get<InterpolatingFramedClock>("masterClock").ChangeSource(clock);
            Call("ApplyPlayOffsets");
        }

        // The update steps of a running play or watched replay up to a moment.
        private void RunTo(double to)
        {
            while (clock.CurrentTime < to)
            {
                double step = Math.Min(10, to - clock.CurrentTime);
                clock.CurrentTime += step;
                Get<InterpolatingFramedClock>("masterClock").ProcessFrame();
                Call("UpdatePlay", clock.CurrentTime, step, new Vector2(1920f, 1080f));
            }
        }

        // The window's queues as the game empties them: keys first, then the characters they typed.
        private void Deliver(Frame frame)
        {
            InputEventQueue queue = Get<InputEventQueue>("inputQueue");
            foreach (Stroke stroke in frame.Strokes)
            {
                double stamp = FrameStampMs - stroke.Early / clock.Rate;
                queue.EnqueueKey(stroke.Key, true, ModifierKeys.None, stamp);
                if (stroke.Released) queue.EnqueueKey(stroke.Key, false, ModifierKeys.None, stamp);
                if (stroke.Character != '\0') queue.EnqueueText(stroke.Character, stamp);
            }
            Call("ProcessQueuedInput", FrameStampMs);
        }

        private List<string> Judgments() =>
            Scores.Judgments.Select(j => $"{j.Result} {j.ExactErrorTicks} {j.IsRelease} {j.IsTyping} {j.Key}").ToList();

        private PlayResult Results(double at)
        {
            clock.CurrentTime = at;
            Get<InterpolatingFramedClock>("masterClock").ProcessFrame();
            Call("ShowResults");
            HangGuard.Until(
                () => Get<PlayResult>("playResult") is { ReplayPath: not null } result && result.RatingText != ShownRating.PendingText,
                "the replay to be saved and the play to be judged at R7");
            return Get<PlayResult>("playResult");
        }

        private sealed record Played(List<string?> Boxes, List<string> Judged, string File, long Score, long MaxCombo);

        private Played Play(BeatmapDifficulty chart, string speed, IReadOnlyList<Frame> frames)
        {
            mods.ActiveMode = chart.Mode;
            game.SetPlaybackRatePermille(SpeedPermilleOf(speed));
            game.StartGameplay(chart.ParentSet!, chart);
            OnTestClock(RateOf(speed));

            var boxes = new List<string?>();
            foreach (Frame frame in frames)
            {
                RunTo(frame.At);
                Deliver(frame);
                RunTo(frame.At + SampleMs);
                boxes.Add(Box);
            }
            PlayResult result = Results(ResultsMs);
            return new Played(boxes, Judgments(), Path.Combine(root, result.ReplayPath!), result.Score, result.MaxCombo);
        }

        // "Watch replay" on the results of the last play: the box at the moments the play showed it, and what was judged.
        private (List<string?> Boxes, List<string> Judged) Watch(string speed, IReadOnlyList<Frame> frames)
        {
            Call("PerformResultsAction", PlayResult.WatchReplayAction);
            Assert.That(game.IsWatchingReplay, Is.True);
            OnTestClock(RateOf(speed));
            Assert.That(Box, Is.Null, "a replay starts with the box closed");

            var boxes = new List<string?>();
            foreach (Frame frame in frames)
            {
                RunTo(frame.At + SampleMs);
                boxes.Add(Box);
            }
            Results(ResultsMs);
            return (boxes, Judgments());
        }

        private static long Milliseconds(OrtrTypingInput input) => input.TimeTicks / InputTiming.TicksPerMillisecond;

        // Two messages, a Backspace, a box the typing key closes, one a typing section closes and one still open at the end,
        // with notes pressed while it is closed and while it is open.
        private static List<Frame> Messages(bool withText)
        {
            Stroke Typed(Key key, char character) => Tap(key, withText ? character : '\0');
            Stroke[] Erased() => withText ? new[] { Tap(Key.BackSpace) } : Array.Empty<Stroke>();
            string? Shown(string text) => withText ? text : "";

            return new List<Frame>
            {
                new(500, "", Tap(Key.Tab)),
                new(600, Shown("y"), Typed(Key.Y, 'y')),
                new(700, Shown("yo"), Typed(Key.O, 'o')),
                new(800, Shown("y"), Erased()),
                new(1010, Shown("y"), Tap(Key.A)),
                new(1200, null, Tap(Key.Tab)),
                new(1610, null, Tap(Key.S)),
                new(2000, "", Tap(Key.Tab)),
                new(2100, Shown("g"), Typed(Key.G, 'g')),
                new(2510, Shown("g"), Tap(Key.D)),
                // The section starts, and closes the box. A live play settles that a moment behind its clock.
                new(4090, null),
                new(4100, null, Tap(Key.H, 'h')),
                new(4200, null, Tap(Key.I, 'i')),
                new(5000, "", Tap(Key.Tab)),
                new(5100, Shown("o"), Typed(Key.O, 'o')),
                new(5200, Shown("ok"), Typed(Key.K, 'k')),
                new(5250, null, Tap(Key.Tab)),
                new(5400, "", Tap(Key.Tab)),
                new(5500, Shown("u"), Typed(Key.U, 'u')),
                new(6510, Shown("u"), Tap(Key.F))
            };
        }

        private static BeatmapDifficulty MessageChart()
        {
            BeatmapDifficulty chart = Chart(("A", 1000), ("S", 1600), ("D", 2500), ("F", 6500), ("A", 12_000));
            AddSection(chart, "hi", 4000, 4800);
            return chart;
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AReplayShowsAndExportsTheBoxAsItWasTyped(bool rhythmJudge)
        {
            ChooseRules(rhythmJudge);
            BeatmapDifficulty chart = MessageChart();
            List<Frame> silentFrames = Messages(withText: false);
            Played silent = Play(chart, "", silentFrames);
            Assert.That(silent.Boxes, Is.EqualTo(silentFrames.Select(frame => frame.Box)), "live, with nothing typed");

            List<Frame> frames = Messages(withText: true);
            Played typed = Play(chart, "", frames);
            Assert.That(typed.Boxes, Is.EqualTo(frames.Select(frame => frame.Box)), "live");
            Assert.That(typed.Judged, Is.EqualTo(silent.Judged), "the text of the box changes no result");
            Assert.That((typed.Score, typed.MaxCombo), Is.EqualTo((silent.Score, silent.MaxCombo)));
            Assert.That(typed.Judged, Has.Count.EqualTo(6), "five notes and a section");

            OrtrReplay replay = OrtrPackage.Read(typed.File).Replay;
            Assert.That(replay.Ruleset, Is.EqualTo(rhythmJudge ? OrtrReplay.RulesetRhythmJudgeTyping : OrtrReplay.RulesetOpenRt));
            const OrtrTypingKind Toggle = OrtrTypingKind.FreeToggle, Letter = OrtrTypingKind.Char, Erase = OrtrTypingKind.Backspace;
            Assert.That(replay.Typing.Select(input => (Milliseconds(input), input.Kind, (char)input.CharScalar)), Is.EqualTo(new[]
            {
                (500L, Toggle, '\0'), (600L, Letter, 'y'), (700L, Letter, 'o'), (800L, Erase, '\0'), (1200L, Toggle, '\0'),
                (2000L, Toggle, '\0'), (2100L, Letter, 'g'), (4100L, Letter, 'h'), (4200L, Letter, 'i'),
                (5000L, Toggle, '\0'), (5100L, Letter, 'o'), (5200L, Letter, 'k'), (5250L, Toggle, '\0'),
                (5400L, Toggle, '\0'), (5500L, Letter, 'u')
            }));

            Call("PerformResultsAction", PlayResult.ExportReplayAction);
            string[] exported = Directory.GetFiles(ReplayExporter.ExportsDirectory(root));
            Assert.That(exported, Has.Length.EqualTo(1));
            Assert.That(File.ReadAllBytes(exported[0]), Is.EqualTo(File.ReadAllBytes(typed.File)));

            var watched = Watch("", frames);
            Assert.That(watched.Boxes, Is.EqualTo(typed.Boxes), "watched");
            Assert.That(watched.Judged, Is.EqualTo(typed.Judged), "watched");

            OrtrRejudgeResult again = OrtrPackage.Rejudge(replay, chart);
            Assert.That(again.MatchesStoredResults, Is.True, again.MismatchDetail);
            Assert.That((again.Summary.Score, again.Summary.MaxCombo), Is.EqualTo((typed.Score, typed.MaxCombo)));
        }

        // The last letter of a section is typed in one frame with a key that goes down after it, so the letter is stored behind
        // that key and the section ends at the key's time. The quiet time after a section is 500 real ms, so it is longer in
        // chart time at a higher speed. It counts from the stored end, live as when watched: the typing key that comes that long
        // after the letter was typed opens nothing, and the one that comes that long after the key opens the box.
        [TestCase(false, "", 500)]
        [TestCase(false, "1.50x", 750)]
        [TestCase(false, "0.75x", 375)]
        [TestCase(true, "", 500)]
        public void ABoxOpenedAsSoonAsASectionAllowsIsWatchedAsItWasSeen(bool rhythmJudge, string speed, int quietMs)
        {
            ChooseRules(rhythmJudge);
            BeatmapDifficulty chart = Chart(("S", 5510), ("A", 12_000));
            AddSection(chart, "ok", 4000, 6000);
            // The letter is typed at 4200 and the key after it goes down at 4203. The second typing key comes late enough that
            // the watched box is still shut when it is looked at after the first.
            int opens = 4203 + quietMs + 8;
            var frames = new List<Frame>
            {
                new(4100, null, Tap(Key.O, 'o')),
                new(4210, null, Tap(Key.K, 'k', early: 10), Tap(Key.D, early: 7)),
                new(4200 + quietMs + 2, null, Tap(Key.Tab, early: 1)),
                new(opens + 9, "", Tap(Key.Tab, early: 9)),
                new(5000, "z", Tap(Key.Z, 'z')),
                new(5520, "z", Tap(Key.S))
            };

            Played played = Play(chart, speed, frames);
            Assert.That(played.Boxes, Is.EqualTo(frames.Select(frame => frame.Box)), "live");
            OrtrReplay replay = OrtrPackage.Read(played.File).Replay;

            var watched = Watch(speed, frames);
            Assert.That(watched.Boxes, Is.EqualTo(played.Boxes), "watched");
            Assert.That(watched.Judged, Is.EqualTo(played.Judged), "watched");
            OrtrRejudgeResult again = OrtrPackage.Rejudge(replay, chart);
            Assert.That(again.MatchesStoredResults, Is.True, again.MismatchDetail);
        }

        // ---- Random plays through the typing game mode. ----

        private enum Act { Press, Release, Type, Backspace, Toggle, Pause, Resume }

        private readonly record struct Step(long AtMs, Act Act, Key Key = Key.Unknown, char Character = '\0');

        private readonly record struct Rules(bool RhythmJudge, double Rate, int AudioOffsetMs, int ReleaseOffsetMs);

        private readonly record struct Judged(HitResult Result, long? ErrorTicks, bool IsRelease, bool IsTyping, string Key);

        /// <summary>
        /// One play: its replay, what was judged live, what the box showed one state after the other, and which steps typed or
        /// erased in the box.
        /// </summary>
        private sealed record RandomPlay(
            OrtrReplay Replay, List<Judged> Live, (long Score, long AccuracyE5, long MaxCombo) Totals,
            List<FreeTypingState> Boxes, HashSet<int> Text);

        private static List<Judged> JudgedBy(ScoreProcessor scores) =>
            scores.Judgments.Select(j => new Judged(j.Result, j.ExactErrorTicks, j.IsRelease, j.IsTyping, j.Key)).ToList();

        private static (long, long, long) TotalsOf(ScoreProcessor scores) => (scores.Score, scores.AccuracyE5, scores.MaxCombo);

        private static void Note(List<FreeTypingState> boxes, PlayfieldDrawable playfield)
        {
            FreeTypingState state = playfield.Typing.Free.State;
            if (boxes[^1] != state) boxes.Add(state);
        }

        // Plays the steps as the typing game mode takes them live. A skipped step still takes its frame.
        private RandomPlay PlayThrough(BeatmapDifficulty chart, IReadOnlyList<Step> steps, Rules rules, IReadOnlySet<int>? skipped = null)
        {
            var scores = new ScoreProcessor();
            using var playfield = new PlayfieldDrawable(new SkinManager(Path.Combine(root, "ModeSkins")), new RecordingSamplePlayer(), scores);
            var mode = new TypingGameMode(playfield, new AutoplayEngine(playfield, audio, scores) { IsEnabled = false }, scores, new ReplayRecorder());

            int permille = InputTiming.RateToPermille(rules.Rate);
            long pressOffset = InputTiming.PressOffsetTicks(rules.AudioOffsetMs, permille);
            long releaseOffset = InputTiming.ReleaseOffsetTotalTicks(rules.AudioOffsetMs, rules.ReleaseOffsetMs, permille);
            playfield.JudgementOffsetMs = InputTiming.TicksToMilliseconds(pressOffset);
            mode.BeginSession(new GameModeSessionConfig
            {
                Set = chart.ParentSet,
                Difficulty = chart,
                PlaybackRate = rules.Rate,
                AudioOffsetMs = rules.AudioOffsetMs,
                ReleaseOffsetMs = rules.ReleaseOffsetMs,
                RecordReplay = true,
                TypingRulesetId = rules.RhythmJudge ? OrtrReplay.RulesetRhythmJudgeTyping : OrtrReplay.RulesetOpenRt,
                PlayedAtUtc = new DateTimeOffset(2026, 6, 15, 14, 30, 0, TimeSpan.Zero)
            });

            var boxes = new List<FreeTypingState> { FreeTypingState.Closed };
            var text = new HashSet<int>();
            for (int i = 0; i < steps.Count; i++)
            {
                Step step = steps[i];
                mode.Update(step.AtMs, 16.0);
                Note(boxes, playfield);
                if (skipped?.Contains(i) == true) continue;

                long raw = step.AtMs * InputTiming.TicksPerMillisecond;
                double judged = InputTiming.TicksToMilliseconds(raw - pressOffset);
                double released = InputTiming.TicksToMilliseconds(raw - releaseOffset);
                switch (step.Act)
                {
                    case Act.Press:
                        mode.HandleKeyDown(step.Key, false, raw, judged);
                        break;
                    case Act.Release:
                        mode.HandleKeyUp(step.Key, raw, judged, released);
                        break;
                    case Act.Type:
                        mode.HandleText(step.Character, raw, judged);
                        if (playfield.Typing.Free.IsOpen) text.Add(i);
                        break;
                    case Act.Backspace:
                        mode.HandleKeyDown(Key.BackSpace, false, raw, judged);
                        if (playfield.Typing.Free.IsOpen) text.Add(i);
                        break;
                    case Act.Toggle:
                        mode.ToggleFreeTyping(raw, judged);
                        break;
                    case Act.Pause:
                        mode.Pause(raw, judged, step.AtMs);
                        break;
                    case Act.Resume:
                        mode.Resume(step.AtMs);
                        break;
                }
                Note(boxes, playfield);
            }

            mode.Update(EndMs, 16.0);
            Note(boxes, playfield);
            OrtrReplay replay = mode.Finish(EndMs, EndMs)!;
            return new RandomPlay(replay, JudgedBy(scores), TotalsOf(scores), boxes, text);
        }

        // Watching the replay, one stored input or section start after the other.
        private (List<Judged> Judgments, (long, long, long) Totals, List<FreeTypingState> Boxes) WatchThrough(
            BeatmapDifficulty chart, OrtrReplay replay)
        {
            var scores = new ScoreProcessor();
            using var playfield = new PlayfieldDrawable(new SkinManager(Path.Combine(root, "ModeSkins")), new RecordingSamplePlayer(), scores);
            var mode = new TypingGameMode(playfield, new AutoplayEngine(playfield, audio, scores) { IsEnabled = false }, scores, new ReplayRecorder());
            mode.BeginSession(new GameModeSessionConfig
            {
                Set = chart.ParentSet,
                Difficulty = chart,
                ReplayPlayer = new ReplayPlayer(replay)
            });

            long pressOffset = InputTiming.PressOffsetTicks((int)replay.AudioOffsetMs, (int)replay.RatePermille);
            var times = replay.Typing.Select(input => input.TimeTicks)
                .Concat(chart.TypingSections.Select(section => InputTiming.MillisecondsToTicks(section.StartTime.TotalMilliseconds) + pressOffset))
                .Append(EndMs * InputTiming.TicksPerMillisecond)
                .OrderBy(time => time);
            var boxes = new List<FreeTypingState> { FreeTypingState.Closed };
            foreach (long time in times)
            {
                mode.Update(InputTiming.TicksToMilliseconds(time), 16.0);
                Note(boxes, playfield);
            }
            mode.Finish(EndMs, EndMs);
            return (JudgedBy(scores), TotalsOf(scores), boxes);
        }

        private static BeatmapDifficulty RandomChart(Random random)
        {
            var set = new BeatmapSet
            {
                SetKey = "free-typing-replay",
                Meta = new BeatmapMeta { MapsetId = "free-typing-replay", SongName = "Quiet Signal", AudioFile = "audio.mp3", Bpm = 120.0 },
                TimingPoints = new List<TimingPoint> { new() { TimeSeconds = 0.0, Time = TimeSpan.Zero, Bpm = 120.0, TimeSignature = new[] { 4, 4 } } }
            };
            var chart = new BeatmapDifficulty
            {
                ParentSet = set,
                DiffId = "free-typing",
                Name = "Random",
                OverallDifficulty = 6.0,
                IsLoaded = true,
                TimingPoints = new List<TimingPoint>(set.TimingPoints)
            };

            for (long at = 1000; at < 30_000; at += random.Next(150, 700))
            {
                string key = TypingGameMode.MapKeyToPlayfieldString(PlayKeys[random.Next(PlayKeys.Length)]);
                bool free = !chart.Notes.Any(n => n.Key == key && n.EffectiveEndTime >= ChartTime.FromMilliseconds(at - 200));
                if (!free) continue;
                var note = new HitNote { Key = key, StartTime = ChartTime.FromMilliseconds(at), TypeString = "tap" };
                if (random.Next(4) == 0)
                {
                    note.TypeString = "hold";
                    note.EndTime = ChartTime.FromMilliseconds(at + random.Next(200, 900));
                }
                chart.Notes.Add(note);
            }

            long sectionAt = random.Next(2000, 9000);
            for (int i = random.Next(3); i > 0; i--)
            {
                AddSection(chart, "asdf", (int)sectionAt, (int)sectionAt + 1500);
                sectionAt += random.Next(4000, 9000);
            }

            chart.Summarize();
            set.Difficulties.Add(chart);
            return chart;
        }

        // Characters of a range no section asks for, so that none of the box's text can pass for a section's.
        private static char BoxCharacter(Random random) => (char)random.Next(0x4E00, 0x9FFF);

        private static List<Step> RandomSteps(Random random)
        {
            var steps = new List<Step>();
            var down = new HashSet<Key>();
            bool paused = false;
            long at = 500;
            for (int i = 0; i < StepsPerCase; i++)
            {
                at += random.Next(1, 450);
                int roll = random.Next(100);
                Key key = PlayKeys[random.Next(PlayKeys.Length)];
                if (paused)
                {
                    if (roll < 60 && down.Remove(key)) steps.Add(new Step(at, Act.Release, key));
                    else if (roll >= 60)
                    {
                        steps.Add(new Step(at, Act.Resume));
                        paused = false;
                    }
                }
                else if (roll < 30)
                {
                    steps.Add(down.Add(key) ? new Step(at, Act.Press, key) : new Step(at, Act.Release, key));
                    if (steps[^1].Act == Act.Release) down.Remove(key);
                }
                else if (roll < 50 && down.Remove(key)) steps.Add(new Step(at, Act.Release, key));
                else if (roll < 70) steps.Add(new Step(at, Act.Type, Character: random.Next(3) == 0 ? "asdf"[random.Next(4)] : BoxCharacter(random)));
                else if (roll < 75) steps.Add(new Step(at, Act.Backspace));
                else if (roll < 88) steps.Add(new Step(at, Act.Toggle));
                else if (roll < 91)
                {
                    steps.Add(new Step(at, Act.Pause));
                    paused = true;
                }
            }
            return steps;
        }

        private const long LateSectionMs = 100_000;

        // A section typed in full while two more keys go down in the same frame, and the free typing key pressed right after the
        // quiet time that follows the typing of the last letter. Keys are taken before characters within a frame, so the
        // section's end is stored later than that, and the key comes inside the quiet time and opens nothing. Returns the step
        // that types afterwards.
        private static int AddBoxRightAfterASection(Random random, BeatmapDifficulty chart, List<Step> steps, Rules rules)
        {
            long typed = LateSectionMs + 200;
            long opened = typed + (long)(InputTiming.FreeTypingQuietMs * rules.Rate);
            int apart = random.Next(2, 30);
            AddSection(chart, "ok", (int)LateSectionMs, (int)LateSectionMs + 2000);
            chart.Notes.Add(new HitNote { Key = "S", StartTime = ChartTime.FromMilliseconds(opened + 200), TypeString = "tap" });
            chart.Summarize();

            steps.Add(new Step(LateSectionMs - 100, Act.Resume));
            foreach (Key key in PlayKeys) steps.Add(new Step(LateSectionMs - 50, Act.Release, key));
            steps.Add(new Step(typed - 100, Act.Type, Character: 'o'));
            steps.Add(new Step(typed, Act.Press, Key.A));
            steps.Add(new Step(typed + apart, Act.Press, Key.D));
            steps.Add(new Step(typed, Act.Type, Character: 'k'));
            steps.Add(new Step(typed + apart + 1, Act.Release, Key.A));
            steps.Add(new Step(typed + apart + 2, Act.Release, Key.D));
            steps.Add(new Step(opened + random.Next(apart), Act.Toggle));
            int boxText = steps.Count;
            steps.Add(new Step(opened + 100, Act.Type, Character: BoxCharacter(random)));
            steps.Add(new Step(opened + 200, Act.Press, Key.S));
            steps.Add(new Step(opened + 250, Act.Release, Key.S));
            return boxText;
        }

        [Test]
        public void RandomPlaysShowTheSameBoxWatchedAndAreJudgedTheSameWithOrWithoutItsText()
        {
            var random = new Random(20260615);
            int textSteps = 0, casesWithBoxText = 0;
            for (int c = 0; c < Cases; c++)
            {
                BeatmapDifficulty chart = RandomChart(random);
                List<Step> steps = RandomSteps(random);
                var rules = new Rules(c % 2 == 0, c % 3 == 0 ? 1.5 : 1.0, c % 5 == 0 ? 17 : 0, c % 7 == 0 ? -9 : 0);
                int lateBoxText = AddBoxRightAfterASection(random, chart, steps, rules);
                string context = $"case {c}";

                RandomPlay typed = PlayThrough(chart, steps, rules);
                RandomPlay silent = PlayThrough(chart, steps, rules, skipped: typed.Text);
                Assert.That(typed.Text, Does.Not.Contain(lateBoxText), context + ": the box right after a section");
                textSteps += typed.Text.Count;
                if (typed.Text.Any(i => steps[i].Act == Act.Type)) casesWithBoxText++;

                Assert.That(silent.Live, Is.EqualTo(typed.Live), context + ": the text of the box changes no result");
                Assert.That(silent.Totals, Is.EqualTo(typed.Totals), context);
                foreach (int i in typed.Text)
                {
                    OrtrTypingKind kind = steps[i].Act == Act.Type ? OrtrTypingKind.Char : OrtrTypingKind.Backspace;
                    Assert.That(typed.Replay.Typing.Any(t => Milliseconds(t) == steps[i].AtMs && t.Kind == kind && t.CharScalar == steps[i].Character),
                        Is.True, $"{context}: step {i} of the box is not in the replay");
                }

                var watched = WatchThrough(chart, typed.Replay);
                Assert.That(watched.Boxes, Is.EqualTo(typed.Boxes), context + ": watching the replay");
                Assert.That(watched.Judgments, Is.EqualTo(typed.Live), context + ": watching the replay");
                Assert.That(watched.Totals, Is.EqualTo(typed.Totals), context + ": watching the replay");

                foreach (RandomPlay play in new[] { typed, silent })
                {
                    OrtrRejudgeResult again = OrtrPackage.Rejudge(play.Replay, chart);
                    Assert.That(again.MatchesStoredResults, Is.True, $"{context}: {again.MismatchDetail}");
                    Assert.That((again.Summary.Score, again.Summary.AccuracyE5, again.Summary.MaxCombo), Is.EqualTo(typed.Totals), context);
                }
            }

            Assert.That(textSteps, Is.GreaterThan(500), "the random plays have to use the box");
            Assert.That(casesWithBoxText, Is.GreaterThan(50), "the random plays have to use the box");
        }
    }
}
