using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Autoplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Recording;
using OpenRT.Gameplay.Replay;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;
using OpenRT.Timing;
using Veldrid;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// Made-up plays under every kind of judging, delivered as the game's update steps deliver them: inputs that arrive a
    /// frame late, frames that stall, pauses. The play, the watched replay and the re-judged file have to agree.
    /// </summary>
    [TestFixture]
    public class LateInputReplayTests
    {
        private const int Cases = 150;
        private const int SongMs = 20_000;
        private const long EndMs = 60_000;
        private const long Ms = InputTiming.TicksPerMillisecond;

        // The latest an input arrives after a frame that already passed its time, in real milliseconds.
        private const int LatestMs = 40;

        private static readonly Key[] PlayKeys = { Key.A, Key.S, Key.D, Key.F, Key.Space };
        private const string SectionText = "asdf";

        private string root = "";
        private SkinManager skins = null!;
        private AudioManager audio = null!;

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-late-input-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            skins = new SkinManager(Path.Combine(root, "Skins"));
            audio = new AudioManager();
        }

        [TearDown]
        public void TearDown()
        {
            audio.Dispose();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        public enum Family { TypingChartOd, TypingOdOverride, TypingJudgeLevel, TypingRhythmJudge, LanesJudgeLevel, LanesChartOd, LanesOd, LanesRhythmJudge }

        private enum Act { Press, Release, Type, Backspace, Toggle, Pause }

        // Something the player did at a chart millisecond. A pause holds what was done while it was open.
        private sealed record Input(long At, Act Act, int Key = 0, char Character = '\0', IReadOnlyList<Input>? Paused = null);

        private sealed record Rules(Family Family, double Rate, int AudioOffsetMs, int ReleaseOffsetMs, int Level, double Od)
        {
            public bool IsLanes => Family >= Family.LanesJudgeLevel;
        }

        private static bool IsKey(Act act) => act is Act.Press or Act.Release or Act.Backspace or Act.Toggle;

        // ---- Charts and what is played on them. ----

        private static BeatmapDifficulty Chart(Random random, Rules rules, int lanes)
        {
            var set = new BeatmapSet { Meta = new BeatmapMeta { MapsetId = "late-input", SongName = "Quiet Signal" } };
            var chart = new BeatmapDifficulty
            {
                ParentSet = set,
                DiffId = "late-input",
                Name = "Random",
                Mode = rules.IsLanes ? GameMode.Vsrg : GameMode.Typing,
                KeyCount = rules.IsLanes ? lanes : 0,
                OverallDifficulty = Math.Min(rules.Od, 10.0),
                IsLoaded = true,
                ChartHash = new string('9', 64),
                TimingPoints = new List<TimingPoint> { new() { Time = TimeSpan.Zero, Bpm = 120.0 } }
            };

            var freeAt = new long[lanes];
            for (long at = 1000; at < SongMs; at += random.Next(60, 500))
            {
                int key = random.Next(lanes);
                if (at < freeAt[key]) continue;
                bool hold = random.Next(3) == 0;
                long end = hold ? at + random.Next(150, 1500) : at;
                freeAt[key] = end + 120;
                bool mine = rules.IsLanes && !hold && random.Next(10) == 0;
                chart.Notes.Add(new HitNote
                {
                    Key = rules.IsLanes ? "" : TypingGameMode.MapKeyToPlayfieldString(PlayKeys[key]),
                    Column = (byte)key,
                    StartTime = ChartTime.FromMilliseconds(at),
                    EndTime = ChartTime.FromMilliseconds(end),
                    Duration = ChartTime.FromMilliseconds(end - at),
                    TypeString = mine ? "mine" : hold ? "hold" : "tap"
                });
            }

            if (!rules.IsLanes)
            {
                for (long at = random.Next(2000, 6000); at < SongMs; at += random.Next(2500, 6000))
                {
                    chart.TypingSections.Add(new TypingSection
                    {
                        Text = SectionText,
                        StartTime = ChartTime.FromMilliseconds(at),
                        EndTime = ChartTime.FromMilliseconds(at + random.Next(500, 2000))
                    });
                }
            }

            chart.Summarize();
            set.Difficulties.Add(chart);
            return chart;
        }

        private static List<Input> Inputs(Random random, BeatmapDifficulty chart, Rules rules, int lanes)
        {
            var inputs = new List<Input>();
            int Error() => (int)(random.Next(-200, 201) * rules.Rate);

            foreach (HitNote note in chart.Notes)
            {
                if (random.Next(10) == 0) continue;
                int key = rules.IsLanes ? note.Column : PlayKeys.ToList().FindIndex(k => TypingGameMode.MapKeyToPlayfieldString(k) == note.Key);
                long start = (long)note.StartTime.TotalMilliseconds;
                long end = (long)note.EffectiveEndTime.TotalMilliseconds;
                long press = start + Error();
                inputs.Add(new Input(press, Act.Press, key));
                if (note.Type != NoteType.Hold)
                {
                    inputs.Add(new Input(press + random.Next(20, 150), Act.Release, key));
                    continue;
                }

                long release = random.Next(3) == 0 ? press + random.Next(1, (int)(end - start) + 1) : end + Error();
                inputs.Add(new Input(Math.Max(press + 1, release), Act.Release, key));
                if (random.Next(4) == 0)
                {
                    long again = release + random.Next(1, 150);
                    inputs.Add(new Input(again, Act.Press, key));
                    inputs.Add(new Input(Math.Max(again + 1, end + Error()), Act.Release, key));
                }
            }

            for (int i = 0; i < 20; i++)
            {
                long at = random.Next(500, SongMs);
                int key = random.Next(lanes);
                inputs.Add(new Input(at, Act.Press, key));
                inputs.Add(new Input(at + random.Next(10, 300), Act.Release, key));
            }

            if (!rules.IsLanes)
            {
                // A letter is a key that goes down and a character, as a keyboard gives it.
                void Letter(long at, char character)
                {
                    int key = Array.IndexOf(PlayKeys, Enum.Parse<Key>(character.ToString(), ignoreCase: true));
                    inputs.Add(new Input(at, Act.Press, key));
                    inputs.Add(new Input(at, Act.Type, Character: character));
                    inputs.Add(new Input(at + random.Next(10, 90), Act.Release, key));
                }

                foreach (TypingSection section in chart.TypingSections)
                {
                    long at = (long)section.StartTime.TotalMilliseconds + random.Next(-100, 200);
                    foreach (char character in SectionText)
                    {
                        if (random.Next(12) == 0)
                        {
                            Letter(at, 'a');
                            inputs.Add(new Input(at + 5, Act.Backspace));
                            at += 10;
                        }
                        Letter(at, character);
                        at += random.Next(5, 350);
                    }
                    // The free typing key just before and after the quiet time that follows the section.
                    long end = (long)section.EndTime.TotalMilliseconds;
                    for (int i = 0; i < 4; i++)
                        inputs.Add(new Input(at + (long)(InputTiming.FreeTypingQuietMs * rules.Rate) + random.Next(-40, 60), Act.Toggle));
                    inputs.Add(new Input(end + random.Next(-100, 1200), Act.Toggle));
                }

                for (int i = 0; i < 6; i++)
                {
                    long at = random.Next(500, SongMs);
                    inputs.Add(new Input(at, Act.Toggle));
                    Letter(at + random.Next(1, 200), SectionText[random.Next(SectionText.Length)]);
                }
            }

            if (random.Next(2) == 0)
            {
                for (int i = random.Next(1, 4); i > 0; i--)
                {
                    var during = Enumerable.Range(0, lanes).Where(_ => random.Next(2) == 0)
                        .Select(key => new Input(random.Next(0, 10), Act.Release, key)).ToList();
                    // A key pressed right after the resume key, which arrives in the same update step.
                    if (random.Next(2) == 0) during.Add(new Input(random.Next(0, 30), Act.Press, random.Next(lanes)));
                    inputs.Add(new Input(random.Next(500, SongMs), Act.Pause, Paused: during));
                }
            }

            return inputs.OrderBy(input => input.At).ToList();
        }

        // ---- The play, as the game's update steps run it. ----

        private static double NextFrame(Random random, Rules rules)
        {
            int roll = random.Next(100);
            return rules.Rate * (roll < 70 ? random.Next(3, 20) : roll < 92 ? random.Next(20, 70) : random.Next(100, 500));
        }

        /// <summary>One play: its replay, what was judged one result after the other, and the totals.</summary>
        private sealed record Outcome(OrtrReplay? Replay, List<string> Judged, (long Score, long AccuracyE5, long MaxCombo) Totals);

        private static GameModeSessionConfig Config(BeatmapDifficulty chart, Rules rules) => new()
        {
            Set = chart.ParentSet,
            Difficulty = chart,
            PlaybackRate = rules.Rate,
            AudioOffsetMs = rules.AudioOffsetMs,
            ReleaseOffsetMs = rules.ReleaseOffsetMs,
            RecordReplay = true,
            PlayedAtUtc = new DateTimeOffset(2026, 6, 15, 14, 30, 0, TimeSpan.Zero),
            TypingRulesetId = rules.Family == Family.TypingRhythmJudge ? OrtrReplay.RulesetRhythmJudgeTyping : OrtrReplay.RulesetOpenRt,
            OdOverride = rules.Family is Family.TypingOdOverride or Family.LanesOd ? rules.Od : null,
            JudgeLevel = rules.Level,
            RhythmJudgeLevel = rules.Level,
            VsrgRulesetId = rules.Family switch
            {
                Family.LanesJudgeLevel => OrtrReplay.RulesetVsrgContinuous,
                Family.LanesRhythmJudge => OrtrReplay.RulesetRhythmJudgeLanes,
                _ => OrtrReplay.RulesetVsrgTimedOd
            }
        };

        // One play of the inputs, or with a replay the watched replay.
        private Outcome Run(Random random, BeatmapDifficulty chart, Rules rules, IReadOnlyList<Input> inputs, OrtrReplay? watched)
        {
            var scores = new ScoreProcessor();
            var samples = new RecordingSamplePlayer();
            var config = Config(chart, rules) with { ReplayPlayer = watched == null ? null : new ReplayPlayer(watched) };

            VsrgGameMode? lanes = null;
            PlayfieldDrawable? playfield = null;
            IGameMode mode;
            int permille = InputTiming.RateToPermille(rules.Rate);
            long pressOffset = InputTiming.PressOffsetTicks(rules.AudioOffsetMs, permille);
            long releaseOffset = InputTiming.ReleaseOffsetTotalTicks(rules.AudioOffsetMs, rules.ReleaseOffsetMs, permille);
            if (rules.IsLanes)
            {
                mode = lanes = new VsrgGameMode(skins, samples, scores);
                config = config with { ReplayRecorder = new ReplayRecorder() };
            }
            else
            {
                playfield = new PlayfieldDrawable(skins, samples, scores);
                playfield.JudgementOffsetMs = InputTiming.TicksToMilliseconds(pressOffset);
                mode = new TypingGameMode(playfield, new AutoplayEngine(playfield, audio, scores) { IsEnabled = false }, scores, new ReplayRecorder());
            }
            mode.BeginSession(config);

            void Apply(Input input, long raw)
            {
                double judged = InputTiming.TicksToMilliseconds(raw - pressOffset);
                double released = InputTiming.TicksToMilliseconds(raw - releaseOffset);
                switch (input.Act)
                {
                    case Act.Press when lanes != null:
                        lanes.HandleColumnPress((byte)input.Key, raw);
                        break;
                    case Act.Release when lanes != null:
                        lanes.HandleColumnRelease((byte)input.Key, raw);
                        break;
                    case Act.Press:
                        mode.HandleKeyDown(PlayKeys[input.Key], false, raw, judged);
                        break;
                    case Act.Release:
                        mode.HandleKeyUp(PlayKeys[input.Key], raw, judged, released);
                        break;
                    case Act.Type:
                        mode.HandleText(input.Character, raw, judged);
                        break;
                    case Act.Backspace:
                        mode.HandleKeyDown(Key.BackSpace, false, raw, judged);
                        break;
                    case Act.Toggle:
                        ((TypingGameMode)mode).ToggleFreeTyping(raw, judged);
                        break;
                    default:
                        throw new InvalidOperationException($"{input.Act} is not one input.");
                }
            }

            // When each input reaches the game: at once, or a little after a frame that has passed its time.
            var arrives = new double[inputs.Count];
            double latest = 0;
            for (int i = 0; i < inputs.Count; i++)
            {
                double late = random.Next(5) < 2 ? random.Next(1, LatestMs + 1) * rules.Rate : 0;
                latest = arrives[i] = Math.Max(latest, inputs[i].At + late);
            }

            var batch = new List<(Input Input, long Raw)>();
            int next = 0;
            long resumedAt = long.MinValue;
            for (double clock = 0; clock < EndMs; clock += clock > SongMs + 2000 ? EndMs : NextFrame(random, rules))
            {
                long now = (long)clock;
                Input? pause = null;
                batch.Clear();
                while (watched == null && pause == null && next < inputs.Count && arrives[next] <= now)
                {
                    Input input = inputs[next++];
                    // What a player does after a pause happens after the time the clock stood at.
                    if (input.Act == Act.Pause) pause = input;
                    // The clock does not run evenly from step to step, so a later input can be stamped earlier.
                    else batch.Add((input, (Math.Max(input.At, resumedAt) - random.Next(0, 4)) * Ms));
                }

                // The game takes an update step's keys first and the typed characters after them.
                foreach (var (input, raw) in batch.Where(item => IsKey(item.Input.Act))) Apply(input, raw);
                foreach (var (input, raw) in batch.Where(item => !IsKey(item.Input.Act))) Apply(input, raw);

                if (pause != null)
                {
                    resumedAt = now;
                    mode.Pause(now * Ms, InputTiming.TicksToMilliseconds(now * Ms - pressOffset), now);
                    foreach (Input release in pause.Paused!.Where(input => input.Act == Act.Release))
                        Apply(release, (now - release.At) * Ms);
                    mode.Resume(now + 1);
                    foreach (Input press in pause.Paused!.Where(input => input.Act == Act.Press))
                        Apply(press, (now - press.At) * Ms);
                }

                mode.Update(now, 16.0);
            }

            OrtrReplay? replay = mode.Finish(EndMs, EndMs);
            List<string> judgedList;
            (long, long, long) totals;
            if (lanes != null)
            {
                VsrgJudgeSummary summary = lanes.GetCurrentSummary()!;
                judgedList = summary.Events.Select(e => e.ToString()).ToList();
                totals = (summary.Score, summary.AccuracyE5, summary.MaxCombo);
            }
            else
            {
                judgedList = scores.Judgments.Select(j => $"{j.Result} {j.ExactErrorTicks} {j.IsRelease} {j.IsTyping} {j.Key}").ToList();
                totals = (scores.Score, scores.AccuracyE5, scores.MaxCombo);
                playfield!.Dispose();
            }
            return new Outcome(replay, judgedList, totals);
        }

        private static string Difference(Outcome live, Outcome other)
        {
            int at = live.Judged.Zip(other.Judged).TakeWhile(pair => pair.First == pair.Second).Count();
            return $"totals {live.Totals} against {other.Totals}; judgment {at}: " +
                $"'{live.Judged.ElementAtOrDefault(at)}' against '{other.Judged.ElementAtOrDefault(at)}'";
        }

        private static bool Agrees(Outcome live, Outcome other) => live.Totals == other.Totals && live.Judged.SequenceEqual(other.Judged);

        [Test]
        public void APlayItsReplayAndItsFileAgreeWhateverArrivesLate([Values] Family family)
        {
            var random = new Random(20261225 + (int)family);
            var differences = new List<string>();
            int results = 0, pauses = 0, typed = 0;
            for (int c = 0; c < Cases; c++)
            {
                double rate = new[] { 0.75, 1.0, 1.0, 1.5 }[random.Next(4)];
                bool isJudgeLevel = family is Family.TypingJudgeLevel or Family.LanesJudgeLevel;
                bool isRhythmJudge = family is Family.TypingRhythmJudge or Family.LanesRhythmJudge;
                var rules = new Rules(
                    family,
                    rate,
                    random.Next(-40, 41),
                    random.Next(-40, 41),
                    isRhythmJudge ? random.Next(RhythmJudgeRules.MinLevel, RhythmJudgeRules.MaxLevel + 1)
                        : isJudgeLevel ? random.Next(JudgeLevels.Min, JudgeLevels.Max + 1) : JudgeLevels.Standard,
                    random.Next(0, 11));
                int lanes = rules.IsLanes ? 4 : PlayKeys.Length;
                BeatmapDifficulty chart = Chart(random, rules, lanes);
                List<Input> inputs = Inputs(random, chart, rules, lanes);

                Outcome live = Run(random, chart, rules, inputs, watched: null);
                OrtrReplay replay = live.Replay!;
                results += live.Judged.Count;
                pauses += replay.Pauses.Count;
                typed += replay.Typing.Count;

                Outcome watched = Run(random, chart, rules, inputs, replay);
                if (!Agrees(live, watched)) differences.Add($"case {c} watched: {Difference(live, watched)}");

                OrtrRejudgeResult again = rules.IsLanes
                    ? OrtrPackage.RejudgeVsrg(replay, chart).RejudgeResult
                    : OrtrPackage.Rejudge(replay, chart);
                if (!again.MatchesStoredResults) differences.Add($"case {c} re-judged: {again.MismatchDetail}");
                else if ((again.Summary.Score, again.Summary.AccuracyE5, again.Summary.MaxCombo) != live.Totals)
                    differences.Add($"case {c} re-judged: the file stores other results than the play showed");
            }

            Assert.That(differences, Is.Empty, $"{differences.Count} differences, the first of them:\n" + string.Join("\n", differences.Take(3)));
            Assert.That(results, Is.GreaterThan(Cases * 15), "the random plays have to be judged");
            Assert.That(pauses, Is.GreaterThan(Cases / 4), "the random plays have to pause");
            Assert.That(typed, family < Family.LanesJudgeLevel ? Is.GreaterThan(Cases * 5) : Is.Zero, "the random typing plays have to type");
        }
    }
}
