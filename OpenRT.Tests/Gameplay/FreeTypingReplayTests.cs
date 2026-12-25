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
using OpenRT.Storage;
using OpenRT.Timing;
using Veldrid;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>What a replay keeps of the free typing box: that it opened and closed, and nothing typed or pressed in it.</summary>
    [TestFixture]
    public class FreeTypingReplayTests
    {
        private const int Cases = 200;
        private const int StepsPerCase = 120;
        private const long EndMs = 120_000;

        private static readonly Key[] PlayKeys = { Key.A, Key.S, Key.D, Key.F, Key.Space };

        private AudioManager audio = null!;
        private string root = "";

        [OneTimeSetUp]
        public void OpenAudio() => audio = new AudioManager();

        [OneTimeTearDown]
        public void CloseAudio() => audio.Dispose();

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-free-typing-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private enum Act { Press, Release, Type, Backspace, Toggle, Pause, Resume }

        private readonly record struct Step(long AtMs, Act Act, Key Key = Key.Unknown, char Character = '\0');

        private readonly record struct Rules(bool RhythmJudge, double Rate, int AudioOffsetMs, int ReleaseOffsetMs);

        private readonly record struct Judged(HitResult Result, long? ErrorTicks, bool IsRelease, bool IsTyping, string Key);

        /// <summary>One play: its replay, what was judged live, and which steps the free typing box took.</summary>
        private sealed record Play(OrtrReplay Replay, List<Judged> Live, (long Score, long AccuracyE5, long MaxCombo) Totals, HashSet<int> InBox);

        private static List<Judged> JudgedBy(ScoreProcessor scores) =>
            scores.Judgments.Select(j => new Judged(j.Result, j.ExactErrorTicks, j.IsRelease, j.IsTyping, j.Key)).ToList();

        private static (long, long, long) TotalsOf(ScoreProcessor scores) => (scores.Score, scores.AccuracyE5, scores.MaxCombo);

        // Plays the steps as the typing game mode takes them live. A skipped step still takes its frame.
        private Play PlayThrough(BeatmapDifficulty chart, IReadOnlyList<Step> steps, Rules rules, IReadOnlySet<int>? skipped = null)
        {
            var scores = new ScoreProcessor();
            using var playfield = new PlayfieldDrawable(new SkinManager("TestSkins"), new RecordingSamplePlayer(), scores);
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

            var inBox = new HashSet<int>();
            var pressedInBox = new Dictionary<Key, int>();
            for (int i = 0; i < steps.Count; i++)
            {
                Step step = steps[i];
                mode.Update(step.AtMs, 16.0);
                if (skipped?.Contains(i) == true) continue;

                long raw = step.AtMs * InputTiming.TicksPerMillisecond;
                double judged = InputTiming.TicksToMilliseconds(raw - pressOffset);
                double released = InputTiming.TicksToMilliseconds(raw - releaseOffset);
                switch (step.Act)
                {
                    case Act.Press:
                        mode.HandleKeyDown(step.Key, false, raw, judged);
                        if (playfield.Typing.Free.IsOpen)
                        {
                            inBox.Add(i);
                            pressedInBox[step.Key] = i;
                        }
                        break;
                    case Act.Release:
                        mode.HandleKeyUp(step.Key, raw, judged, released);
                        if (pressedInBox.Remove(step.Key)) inBox.Add(i);
                        break;
                    case Act.Type:
                        mode.HandleText(step.Character, raw, judged);
                        if (playfield.Typing.Free.IsOpen) inBox.Add(i);
                        break;
                    case Act.Backspace:
                        mode.HandleKeyDown(Key.BackSpace, false, raw, judged);
                        if (playfield.Typing.Free.IsOpen) inBox.Add(i);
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
            }

            OrtrReplay replay = mode.Finish(EndMs, EndMs)!;
            return new Play(replay, JudgedBy(scores), TotalsOf(scores), inBox);
        }

        // The judgments of watching the replay.
        private (List<Judged> Judgments, (long, long, long) Totals) Watch(BeatmapDifficulty chart, OrtrReplay replay)
        {
            var scores = new ScoreProcessor();
            using var playfield = new PlayfieldDrawable(new SkinManager("TestSkins"), new RecordingSamplePlayer(), scores);
            var mode = new TypingGameMode(playfield, new AutoplayEngine(playfield, audio, scores) { IsEnabled = false }, scores, new ReplayRecorder());
            mode.BeginSession(new GameModeSessionConfig
            {
                Set = chart.ParentSet,
                Difficulty = chart,
                ReplayPlayer = new ReplayPlayer(replay)
            });
            mode.Update(EndMs, 16.0);
            mode.Finish(EndMs, EndMs);
            return (JudgedBy(scores), TotalsOf(scores));
        }

        private static byte[] SavedReplayCbor(OrtrReplay replay)
        {
            using var saved = new MemoryStream();
            OrtrPackage.Write(saved, replay);
            saved.Position = 0;
            using var package = PackageArchive.Open(saved);
            Assert.That(package.EntryNames, Is.EquivalentTo(new[] { "replay.cbor", "replay.sha256" }));
            return package.ReadAllBytes("replay.cbor", int.MaxValue);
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
                chart.TypingSections.Add(new TypingSection
                {
                    Text = "asdf",
                    StartTime = ChartTime.FromMilliseconds(sectionAt),
                    EndTime = ChartTime.FromMilliseconds(sectionAt + 1500)
                });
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

        // A section typed in full while two more keys go down in the same tick, and the box opened right after the wait. Keys
        // are taken before characters within a tick, so the section's end is stored later than it was judged. The play ends with
        // the box open. Returns the step that types into the box.
        private static int AddBoxRightAfterASection(Random random, BeatmapDifficulty chart, List<Step> steps, Rules rules)
        {
            long typed = LateSectionMs + 200;
            long opened = typed + (long)(InputTiming.FreeTypingQuietMs * rules.Rate);
            int apart = random.Next(2, 30);
            chart.TypingSections.Add(new TypingSection
            {
                Text = "ok",
                StartTime = ChartTime.FromMilliseconds(LateSectionMs),
                EndTime = ChartTime.FromMilliseconds(LateSectionMs + 2000)
            });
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
        public void ASavedReplayIsTheSameWhateverWasTypedInTheBoxAndIsJudgedAsThePlayWas()
        {
            var random = new Random(20260615);
            int boxSteps = 0, casesWithBoxText = 0;
            for (int c = 0; c < Cases; c++)
            {
                BeatmapDifficulty chart = RandomChart(random);
                List<Step> steps = RandomSteps(random);
                var rules = new Rules(c % 2 == 0, c % 3 == 0 ? 1.5 : 1.0, c % 5 == 0 ? 17 : 0, c % 7 == 0 ? -9 : 0);
                int lateBoxText = AddBoxRightAfterASection(random, chart, steps, rules);
                string context = $"case {c}";

                Play typed = PlayThrough(chart, steps, rules);
                Play silent = PlayThrough(chart, steps, rules, skipped: typed.InBox);
                // A Rhythm Judge play judges the section at the stored time, so there the key comes inside the wait and opens nothing.
                Assert.That(typed.InBox.Contains(lateBoxText), Is.EqualTo(!rules.RhythmJudge), context + ": the box right after a section");
                boxSteps += typed.InBox.Count;
                if (typed.InBox.Any(i => steps[i].Act == Act.Type)) casesWithBoxText++;

                Assert.That(silent.Live, Is.EqualTo(typed.Live), context + ": the box changes no result live");
                Assert.That(SavedReplayCbor(typed.Replay), Is.EqualTo(SavedReplayCbor(silent.Replay)),
                    context + ": the saved replay holds something of what was typed or pressed in the free typing box");
                var boxTimes = typed.InBox.Where(i => steps[i].Act is Act.Type or Act.Backspace).Select(i => steps[i].AtMs).ToHashSet();
                Assert.That(typed.Replay.Typing.Any(t => boxTimes.Contains(t.TimeTicks / InputTiming.TicksPerMillisecond)
                    && t.Kind != OrtrTypingKind.FreeToggle), Is.False, context + ": an input of the box is stored");

                var (watched, totals) = Watch(chart, typed.Replay);
                Assert.That(watched, Is.EqualTo(typed.Live), context + ": watching the replay");
                Assert.That(totals, Is.EqualTo(typed.Totals), context + ": watching the replay");

                OrtrRejudgeResult again = OrtrPackage.Rejudge(typed.Replay, chart);
                Assert.That(again.MatchesStoredResults, Is.True, $"{context}: {again.MismatchDetail}");
                Assert.That((again.Summary.Score, again.Summary.AccuracyE5, again.Summary.MaxCombo), Is.EqualTo(typed.Totals), context);
            }

            Assert.That((boxSteps, casesWithBoxText), Is.GreaterThan((1000, 50)), "the random plays have to use the box");
        }

        [Test]
        public void TheBoxStaysInTheReplayAsAnOpeningAndAClosingWithNothingBetween()
        {
            BeatmapDifficulty chart = RandomChart(new Random(1));
            chart.TypingSections.Clear();
            var steps = new List<Step>
            {
                new(600, Act.Press, Key.A),
                new(700, Act.Toggle),
                new(800, Act.Release, Key.A),
                new(900, Act.Press, Key.S),
                new(901, Act.Type, Character: 's'),
                new(950, Act.Release, Key.S),
                new(1000, Act.Press, Key.D),
                new(1001, Act.Type, Character: 'd'),
                new(1100, Act.Backspace),
                new(1200, Act.Toggle),
                new(1300, Act.Release, Key.D),
                new(1400, Act.Press, Key.F),
                new(1500, Act.Release, Key.F)
            };

            OrtrReplay replay = PlayThrough(chart, steps, new Rules(true, 1.0, 0, 0)).Replay;

            Assert.That(replay.Typing.Select(t => t.Kind), Is.EqualTo(new[] { OrtrTypingKind.FreeToggle, OrtrTypingKind.FreeToggle }));
            // A held before the box opened is judged at its release, so both of its events stay.
            Assert.That(replay.Events.Select(e => (e.TimeTicks / InputTiming.TicksPerMillisecond, e.Kind)), Is.EqualTo(new[]
            {
                (600L, OrtrEventKind.Press),
                (800L, OrtrEventKind.Release),
                (1400L, OrtrEventKind.Press),
                (1500L, OrtrEventKind.Release)
            }));
        }

        [Test]
        public void ABoxOpenedRightAfterTheWaitBehindASectionLeavesNothing()
        {
            var sections = new[] { new TickJudgeTypingSection(5000 * InputTiming.TicksPerMillisecond, 7000 * InputTiming.TicksPerMillisecond, "ok") };
            static long At(long ms) => ms * InputTiming.TicksPerMillisecond;
            var replay = new OrtrReplay
            {
                Ruleset = OrtrReplay.RulesetOpenRt,
                RatePermille = 1000,
                Events = new List<OrtrEvent>
                {
                    new(At(5200), 17, OrtrEventKind.Press),
                    new(At(5201), 16, OrtrEventKind.Press),
                    new(At(5800), 11, OrtrEventKind.Press),
                    new(At(5850), 11, OrtrEventKind.Release)
                },
                Typing = new List<OrtrTypingInput>
                {
                    new(At(5100), OrtrTypingKind.Char, 'o'),
                    // Judged at 5200 ms, and stored behind the key taken before it in the same tick.
                    new(At(5201) + 1, OrtrTypingKind.Char, 'k'),
                    new(At(5700), OrtrTypingKind.FreeToggle),
                    new(At(5801), OrtrTypingKind.Char, 's')
                }
            };

            Assert.That(FreeTypingRedaction.Remove(replay, sections), Is.True);

            Assert.That(replay.Events.Select(e => e.TimeTicks), Is.EqualTo(new[] { At(5200), At(5201) }));
            Assert.That(replay.Typing.Select(t => t.TimeTicks), Is.EqualTo(new[] { At(5100), At(5201) + 1, At(5700) }));
        }

        private const string OldReplayPath = "Replays/2026-06/old.ortr";

        private static (BeatmapDifficulty Chart, OrtrReplay Replay) ReplayAsOnceSaved()
        {
            var set = new BeatmapSet
            {
                SetKey = "free-typing-export",
                Meta = new BeatmapMeta { MapsetId = "free-typing-export", SongName = "Quiet Signal", AudioFile = "audio.mp3", Bpm = 120.0 },
                TimingPoints = new List<TimingPoint> { new() { TimeSeconds = 0.0, Time = TimeSpan.Zero, Bpm = 120.0, TimeSignature = new[] { 4, 4 } } }
            };
            var chart = new BeatmapDifficulty
            {
                ParentSet = set,
                DiffId = "free-typing",
                Name = "Once",
                OverallDifficulty = 6.0,
                IsLoaded = true,
                TimingPoints = new List<TimingPoint>(set.TimingPoints),
                Notes = new List<HitNote>
                {
                    new() { Key = "A", StartTime = ChartTime.FromMilliseconds(1000), TypeString = "tap" },
                    new() { Key = "F", StartTime = ChartTime.FromMilliseconds(8000), TypeString = "tap" }
                },
                TypingSections = new List<TypingSection>
                {
                    new() { Text = "ok", StartTime = ChartTime.FromMilliseconds(5000), EndTime = ChartTime.FromMilliseconds(7000) }
                }
            };
            chart.Summarize();
            set.Difficulties.Add(chart);

            static long At(long ms) => ms * InputTiming.TicksPerMillisecond;
            static OrtrEvent Down(long ms, string key) => new(At(ms), Number(key), OrtrEventKind.Press);
            static OrtrEvent Up(long ms, string key) => new(At(ms), Number(key), OrtrEventKind.Release);
            static byte Number(string key) => FormatKeys.TryFromPlayfield(key, out byte number) ? number : throw new ArgumentException(key);
            static OrtrTypingInput Typed(long ms, char character) => new(At(ms), OrtrTypingKind.Char, character);
            static OrtrTypingInput Toggle(long ms) => new(At(ms), OrtrTypingKind.FreeToggle);

            var replay = new OrtrReplay
            {
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = Convert.FromHexString(ChartHashResolver.Resolve(set, chart)!),
                PlayedAtUnixSeconds = 1_781_533_800UL,
                GameVersion = "0.1.0",
                Ruleset = OrtrReplay.RulesetOpenRt,
                RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
                RatePermille = 1000,
                WindowsTicks = new long[] { 225_000, 450_000, 900_000, 1_350_000, 1_800_000, 1_800_000 },
                Events = new List<OrtrEvent>
                {
                    Down(1000, "A"), Up(1050, "A"),
                    Down(2100, "S"), Up(2150, "S"),
                    Down(2200, "D"), Up(2250, "D"),
                    Down(4100, "G"), Up(4150, "G"),
                    Down(5100, "O"), Up(5150, "O"),
                    Down(5200, "K"), Up(5250, "K"),
                    Down(8000, "F"), Up(8050, "F")
                },
                Typing = new List<OrtrTypingInput>
                {
                    // Opened and closed with its key.
                    Toggle(2000), Typed(2101, 's'), Typed(2201, (char)0x4E2D), new(At(2300), OrtrTypingKind.Backspace), Toggle(2600),
                    // Opened and closed by the section that starts.
                    Toggle(4000), Typed(4101, 'g'),
                    Typed(5101, 'o'), Typed(5201, 'k')
                },
                Pauses = new List<OrtrPause> { new(At(2220), 500, 5, 6) }
            };
            return (chart, replay);
        }

        private string Store(OrtrReplay replay)
        {
            string path = Path.Combine(root, "Replays", "2026-06", "old.ortr");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var beside = PackageArchive.Create();
            beside.SetText("note.txt", "kept");
            OrtrPackage.Write(path, replay, beside);
            return path;
        }

        [Test]
        public void ExportingAReplayOnceSavedWithTheBoxTextLeavesItOutAndKeepsTheFile()
        {
            var (chart, replay) = ReplayAsOnceSaved();
            string stored = Store(replay);
            byte[] before = File.ReadAllBytes(stored);

            ReplayExportResult result = ReplayExporter.ExportOrtr(root, OldReplayPath, chart);

            Assert.That(result.Succeeded, Is.True, result.ErrorMessage);
            Assert.That(File.ReadAllBytes(stored), Is.EqualTo(before), "the player's own file is not rewritten");

            OrtrReplay exported = OrtrPackage.Read(result.ExportedPath!).Replay;
            Assert.That(exported.Typing.Where(t => t.Kind == OrtrTypingKind.Char).Select(t => (char)t.CharScalar), Is.EqualTo(new[] { 'o', 'k' }));
            Assert.That(exported.Typing.Count(t => t.Kind == OrtrTypingKind.FreeToggle), Is.EqualTo(3));
            Assert.That(exported.Typing.Any(t => t.Kind == OrtrTypingKind.Backspace), Is.False);
            Assert.That(exported.Events.Where(e => e.Kind == OrtrEventKind.Press).Select(e => FormatKeys.ToPlayfieldKey(e.Key)),
                Is.EqualTo(new[] { "A", "O", "K", "F" }));
            Assert.That(exported.Events, Has.Count.EqualTo(8));
            Assert.That(exported.Pauses, Is.EqualTo(new[] { replay.Pauses[0] with { StartEventIndex = 2, EndEventIndex = 2 } }));

            using (var package = PackageArchive.Open(result.ExportedPath!))
                Assert.That(package.ReadAllBytes("note.txt", 64), Is.EqualTo(System.Text.Encoding.UTF8.GetBytes("kept")));

            TickJudgeSummary wholeSummary = OrtrPackage.Rejudge(replay, chart).Summary;
            Assert.That(OrtrPackage.Rejudge(exported, chart).Summary, Is.EqualTo(wholeSummary));
            Assert.That(Watch(chart, exported).Judgments, Is.EqualTo(Watch(chart, replay).Judgments));
        }

        [Test]
        public void AReplayWithAnOpenedBoxIsNotExportedWithoutItsChart()
        {
            var (chart, replay) = ReplayAsOnceSaved();
            Store(replay);

            ReplayExportResult without = ReplayExporter.ExportOrtr(root, OldReplayPath);
            chart.Notes.RemoveAt(1);
            chart.ChartHash = "";
            ReplayExportResult another = ReplayExporter.ExportOrtr(root, OldReplayPath, chart);

            Assert.That((without.Succeeded, without.ErrorCode), Is.EqualTo((false, ReplayExporter.ErrReplayExportFailed)));
            Assert.That((another.Succeeded, another.ErrorCode), Is.EqualTo((false, ReplayExporter.ErrReplayExportFailed)));
            Assert.That(Directory.GetFiles(ReplayExporter.ExportsDirectory(root)), Is.Empty);
        }

        [Test]
        public void AReplayWithNothingOfTheBoxIsExportedByteForByte()
        {
            var (chart, replay) = ReplayAsOnceSaved();
            Assert.That(FreeTypingRedaction.Remove(replay, PlayEvaluator.ConvertTypingSections(chart)), Is.True);
            string stored = Store(replay);

            ReplayExportResult result = ReplayExporter.ExportOrtr(root, OldReplayPath, chart);

            Assert.That(result.Succeeded, Is.True, result.ErrorMessage);
            Assert.That(File.ReadAllBytes(result.ExportedPath!), Is.EqualTo(File.ReadAllBytes(stored)));
        }
    }
}
