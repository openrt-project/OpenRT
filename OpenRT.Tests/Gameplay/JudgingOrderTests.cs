using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Tests.Storage;
using OpenRT.UI.Preview;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// Two charts with one identity give one result for the same inputs, in whatever order their files list the notes of one
    /// time: chords, notes of several kinds on one lane, and holds that end together.
    /// </summary>
    [TestFixture]
    public class JudgingOrderTests
    {
        private const int Lanes = 4;
        private const long Ms = TimeSpan.TicksPerMillisecond;

        private sealed record Written(int Lane, string Type, long Start, long End);

        private static List<Written> Notes(Random random, bool lanes)
        {
            var notes = new List<Written>();
            for (int beat = 0; beat < 30; beat++)
            {
                long start = (1000 + beat * 120) * Ms;
                for (int i = random.Next(1, 5); i > 0; i--)
                {
                    int kind = random.Next(100);
                    string type = kind < 35 ? "hold"
                        : kind < 50 && lanes ? "roll"
                        : kind < 60 && lanes ? "mine"
                        : "tap";
                    long end = type is "hold" or "roll" ? start + random.Next(1, 5) * 120 * Ms : start;
                    notes.Add(new Written(random.Next(Lanes), type, start, end));
                }
            }
            return notes;
        }

        private static (BeatmapSet Set, BeatmapDifficulty Chart) Chart(IEnumerable<Written> notes, bool lanes)
        {
            var chart = new BeatmapDifficulty
            {
                Name = "Hard",
                Mode = lanes ? GameMode.Vsrg : GameMode.Typing,
                KeyCount = lanes ? Lanes : FormatKeys.KeyCount,
                OverallDifficulty = 7,
                Notes = notes.Select(note => new HitNote
                {
                    Column = (byte)note.Lane,
                    Key = lanes ? "" : FormatKeys.ToRtmKey(note.Lane),
                    TypeString = note.Type,
                    StartTime = TimeSpan.FromTicks(note.Start),
                    EndTime = TimeSpan.FromTicks(note.End)
                }).ToList(),
                IsLoaded = true
            };
            var set = new BeatmapSet { Meta = new BeatmapMeta { SongName = "Made Up", Bpm = 125 }, Difficulties = { chart } };
            chart.ParentSet = set;
            chart.Summarize();
            NotesIdentity.Give(chart);
            Assert.That(chart.ChartHash, Is.Not.Empty);
            return (set, chart);
        }

        // Presses anywhere in the reach of the notes, some of them while the game is paused, and some keys never pressed.
        private static OrtrReplay Play(BeatmapDifficulty chart, Random random, bool lanes)
        {
            OrtrReplay replay = R7RatingFixtures.Play(chart, random.Next(), mirrored: false);
            replay.Mods.Clear();
            var events = new List<OrtrEvent>();
            for (byte key = 0; key < Lanes; key++)
            {
                long at = 900 * Ms;
                while (at < 5200 * Ms)
                {
                    long down = random.Next(5, 200) * Ms;
                    events.Add(new OrtrEvent(at, key, OrtrEventKind.Press));
                    events.Add(new OrtrEvent(at + down, key, OrtrEventKind.Release));
                    at += down + (random.Next(100) < 15 ? 900 : random.Next(5, 90)) * Ms;
                }
            }
            replay.Events = events.OrderBy(e => e.TimeTicks).ToList();
            int from = replay.Events.Count / 2, to = Math.Min(from + 4, replay.Events.Count);
            replay.Pauses = new List<OrtrPause> { new(replay.Events[from].TimeTicks, 500, from, to) };
            if (lanes) replay.Mods.AddRange(random.Next(4) switch
            {
                0 => new[] { VsrgModIds.Mirror },
                1 => new[] { VsrgChartTransforms.FormatRandomModId(random.Next()) },
                2 => new[] { VsrgModIds.NoMines },
                _ => Array.Empty<string>()
            });
            return replay;
        }

        private static object ResultsOf(PlayRecord play) => (play.Score, play.AccuracyE5, play.MaxCombo,
            (play.Marvelous, play.Perfect, play.Great, play.Good, play.Bad, play.Miss),
            play.R7Score, play.R7AccuracyE5, play.R7Grade, (play.R7Marvelous, play.R7Miss));

        private static object OwnRulesetOf(OrtrReplay replay, BeatmapDifficulty chart, CustomRulesetDefinition rules)
        {
            var entries = ResultsLiveRescoreSession.BuildNoteEntries(chart, replay.Mods);
            var session = new CustomRulesetSession(entries, rules, new VsrgJudgeConfig(keyCount: Lanes));
            foreach (OrtrEvent e in replay.Events)
            {
                if (e.Kind == OrtrEventKind.Press) session.Press(e.Key, e.TimeTicks);
                else session.Release(e.Key, e.TimeTicks);
            }
            VsrgJudgeSummary summary = session.Finish();
            return (summary.Score, summary.AccuracyE5, summary.MaxCombo, summary.Miss, summary.MineHits, summary.HoldDrops);
        }

        private static CustomRulesetDefinition ReleasesJudged()
        {
            var rules = CustomRulesetPresets.VsrgContinuous();
            rules.HoldMechanics = new CustomHoldMechanics
            {
                Kind = CustomHoldKind.JudgeReleasesSeparately,
                ReleaseWindows = CustomRulesetPresets.RhythmJudge().HoldMechanics.ReleaseWindows
            };
            return rules;
        }

        private const long At = 10_000_000;

        private static OrtmChart Listed(GameMode mode, params OrtmNote[] notes) =>
            new() { Mode = mode, KeyCount = mode == GameMode.Vsrg ? Lanes : FormatKeys.KeyCount, Notes = notes.ToList() };

        private static OrtmChart OfALaterVersion(OrtmChart chart)
        {
            chart.UnknownPlayKeys[15] = new byte[] { 0x01 };
            return chart;
        }

        private static OrtmChart WithABrokenSection(OrtmChart chart)
        {
            chart.TypingSections.Add(new OrtmTypingSection(ChartTime.MaxMagnitudeTicks + 1, 10_000_000, "never"));
            return chart;
        }

        private static IEnumerable<TestCaseData> Chords()
        {
            static OrtmNote Tap(byte key, long length = 0, OrtmHoldFlags flags = OrtmHoldFlags.None) => new(At, key, OrtmNoteKind.Tap, length, flags);
            static OrtmNote Roll(byte key, long length, OrtmHoldFlags flags = OrtmHoldFlags.None) => new(At, key, OrtmNoteKind.Roll, length, flags);
            OrtmNote[] chord = { Tap(3), Tap(0), Tap(2) };
            int[] asListed = { 0, 1, 2 }, asInTheText = { 1, 2, 0 };
            foreach (GameMode mode in new[] { GameMode.Vsrg, GameMode.Typing })
            {
                yield return new TestCaseData(Listed(mode, chord), true, asInTheText).SetArgDisplayNames($"{mode}, with an identity");
                yield return new TestCaseData(OfALaterVersion(Listed(mode, chord)), false, asListed).SetArgDisplayNames($"{mode}, unknown play data");
                // What a hold would have means nothing on a tap, so the lines of these are equal.
                yield return new TestCaseData(Listed(mode, Tap(0), Tap(0, flags: OrtmHoldFlags.CatchEnd), Tap(0, flags: OrtmHoldFlags.CatchStart)), true, asListed)
                    .SetArgDisplayNames($"{mode}, taps with the marks of a hold");
                yield return new TestCaseData(Listed(mode, Tap(0, length: 9), Tap(0, length: 5), Tap(0)), true, asListed)
                    .SetArgDisplayNames($"{mode}, taps with an end");
            }
            yield return new TestCaseData(WithABrokenSection(Listed(GameMode.Typing, chord)), false, asListed).SetArgDisplayNames("Typing, a section out of range");
            // In the identity text "roll" precedes "tap"; a roll's end orders it, while hold flags are not written on rolls.
            yield return new TestCaseData(Listed(GameMode.Vsrg, Tap(0), Roll(0, 500 * Ms)), true, new[] { 1, 1, 0 })
                .SetArgDisplayNames("Vsrg, tap and roll on one lane");
            yield return new TestCaseData(Listed(GameMode.Vsrg, Roll(0, 900 * Ms), Roll(0, 400 * Ms)), true, new[] { 1, 1, 0, 0 })
                .SetArgDisplayNames("Vsrg, rolls with different ends");
            yield return new TestCaseData(
                Listed(GameMode.Vsrg, Roll(0, 500 * Ms), Roll(0, 500 * Ms, OrtmHoldFlags.CatchEnd), Roll(0, 500 * Ms, OrtmHoldFlags.CatchStart)),
                true,
                new[] { 0, 0, 1, 1, 2, 2 })
                .SetArgDisplayNames("Vsrg, equal rolls with the marks of a hold");
        }

        // Notes of one time that nobody presses are missed in the judging order.
        [TestCaseSource(nameof(Chords))]
        public void AChordIsJudgedInOneOrderLiveAndFromItsReplay(OrtmChart chart, bool hasIdentity, int[] expected)
        {
            NotesIdentity.Give(chart);
            Assert.That(chart.ChartHash.Length > 0, Is.EqualTo(hasIdentity));
            BeatmapDifficulty packaged = OrtmPackage.BuildBeatmapDifficulty(
                chart, 0, null, new List<TimingPoint>(), null, new HashSet<string>(), loadNotes: true);

            Assert.Multiple(() =>
            {
                Assert.That(MissedAgain(chart), Is.EqualTo(expected), "from the replay");
                Assert.That(MissedLive(packaged), Is.EqualTo(expected), "live, from a package");
                Assert.That(MissedLive(AsInAMap(chart)), Is.EqualTo(expected), "live, from a map read in place");
            });
        }

        // The chart as a reader of maps gives it, which keeps the marks and the end of a hold on whatever note has them.
        private static BeatmapDifficulty AsInAMap(OrtmChart chart)
        {
            bool lanes = chart.Mode == GameMode.Vsrg;
            var read = new BeatmapDifficulty
            {
                Mode = chart.Mode,
                KeyCount = chart.KeyCount,
                HasUnknownPlayData = chart.Play.HasUnknownKeys,
                Notes = chart.Notes.Select(note => new HitNote
                {
                    Column = note.Key,
                    Key = lanes ? "" : FormatKeys.ToRtmKey(note.Key),
                    TypeString = note.Kind switch
                    {
                        OrtmNoteKind.Hold => "hold",
                        OrtmNoteKind.Roll => "roll",
                        OrtmNoteKind.Catch => "catch",
                        OrtmNoteKind.Typing => "typing",
                        OrtmNoteKind.Mine => "mine",
                        _ => "tap"
                    },
                    StartTime = TimeSpan.FromTicks(note.StartTicks),
                    EndTime = note.HoldLengthTicks != 0 ? TimeSpan.FromTicks(note.StartTicks + note.HoldLengthTicks) : null,
                    CatchStart = note.HoldFlags.HasFlag(OrtmHoldFlags.CatchStart),
                    CatchEnd = note.HoldFlags.HasFlag(OrtmHoldFlags.CatchEnd)
                }).ToList(),
                TypingSections = chart.TypingSections.Select(section => new TypingSection
                {
                    Text = section.Text, StartTime = TimeSpan.FromTicks(section.StartTicks), EndTime = TimeSpan.FromTicks(section.EndTicks)
                }).ToList(),
                IsLoaded = true
            };
            NotesIdentity.Give(read);
            return read;
        }

        private static int[] MissedLive(BeatmapDifficulty chart)
        {
            var skins = new SkinManager("TestSkins");
            var scores = new ScoreProcessor { RhythmJudgeLevel = RhythmJudgeRules.DefaultLevel };
            var missed = new List<object?>();
            scores.Listen(chart.Mode, judged => missed.Add(judged.Note));
            if (chart.Mode == GameMode.Vsrg)
            {
                var mode = new VsrgGameMode(skins, new RecordingSamplePlayer(), scores);
                mode.BeginSession(new GameModeSessionConfig
                {
                    Set = new BeatmapSet { Difficulties = { chart } }, Difficulty = chart, VsrgRulesetId = OrtrReplay.RulesetRhythmJudgeLanes
                });
                mode.Finish(20_000, 20_000);
                chart = mode.ActiveDifficulty!;
            }
            else
            {
                var playfield = new PlayfieldDrawable(skins, new RecordingSamplePlayer(), scores);
                playfield.LoadDifficulty(chart);
                playfield.Update(20_000, 16);
            }
            return missed.OfType<HitNote>().Select(note => chart.Notes.IndexOf(note)).ToArray();
        }

        private static int[] MissedAgain(OrtmChart chart)
        {
            bool lanes = chart.Mode == GameMode.Vsrg;
            var replay = new OrtrReplay
            {
                MajorVersion = lanes ? 2 : 1,
                MinorVersion = OrtrPackage.RhythmJudgeMinorVersion,
                GameVersion = "0.1.0",
                Ruleset = lanes ? OrtrReplay.RulesetRhythmJudgeLanes : OrtrReplay.RulesetRhythmJudgeTyping,
                RulesVersion = OrtrPackage.RhythmJudgeRulesVersion,
                RatePermille = 1000,
                RhythmJudgeLevel = RhythmJudgeRules.DefaultLevel,
                WindowsTicks = R7RatingFixtures.Ticks(RhythmJudgeRules.PressWindows(RhythmJudgeRules.DefaultLevel, 1000)),
                ReleaseWindowsTicks = R7RatingFixtures.Ticks(RhythmJudgeRules.ReleaseWindows(RhythmJudgeRules.DefaultLevel, 1000)),
                KeyCount = lanes ? chart.KeyCount : null
            };
            var missed = new List<int>();
            if (lanes) OrtrPackage.RejudgeVsrg(replay, chart, onResult: (judged, _) => missed.Add(judged.NoteIndex));
            else OrtrPackage.RejudgeTyping(replay, chart, judged =>
            {
                if (judged.Kind is not (TickJudgeJudgmentKind.TypingComplete or TickJudgeJudgmentKind.TypingTimeout)) missed.Add(judged.TargetIndex);
            });
            return missed.ToArray();
        }

        [Test]
        public void TheOrderOfAFileChangesNoResult([Range(1, 40)] int seed, [Values] bool lanes)
        {
            var random = new Random(seed);
            List<Written> notes = Notes(random, lanes);
            var (set, chart) = Chart(notes, lanes);
            // The same notes, those of one time in another order.
            var (otherSet, other) = Chart(notes.OrderBy(note => note.Start).ThenBy(_ => random.Next()), lanes);
            Assert.That(other.ChartHash, Is.EqualTo(chart.ChartHash));

            for (int i = 0; i < 5; i++)
            {
                OrtrReplay replay = Play(chart, random, lanes);
                foreach (bool timedOd in lanes ? new[] { false, true } : new[] { false })
                {
                    if (timedOd)
                    {
                        replay.Ruleset = OrtrReplay.RulesetVsrgTimedOd;
                        replay.WindowsTicks = R7RatingFixtures.Ticks(VsrgTimedOdRuleset.ComputeWindows(new VsrgJudgeConfig(keyCount: Lanes, ratePermille: 1000, overallDifficulty: 7)));
                    }
                    Assert.That(
                        ResultsOf(PlayEvaluator.Evaluate(replay, "Replays/play.ortr", new string('a', 64), 1, 1, otherSet, other)),
                        Is.EqualTo(ResultsOf(PlayEvaluator.Evaluate(replay, "Replays/play.ortr", new string('a', 64), 1, 1, set, chart))),
                        $"play {i}, ruleset {replay.Ruleset}, {string.Join(' ', replay.Mods)}");
                }

                if (!lanes) continue;
                foreach (var rules in new[] { CustomRulesetPresets.VsrgContinuous(), ReleasesJudged() })
                    Assert.That(OwnRulesetOf(replay, other, rules), Is.EqualTo(OwnRulesetOf(replay, chart, rules)), $"play {i}, {rules.HoldMechanics.Kind}");
            }
        }

        [Test]
        public void SimultaneousRollsAndTapsAreJudgedInIdentityOrder()
        {
            // Two simultaneous rolls on lanes 3 and 0 that end together, listed lane 3 first:
            // when both are kept alive until their shared end, lane 0 settles before lane 3.
            OrtmChart rolls = Listed(GameMode.Vsrg,
                new OrtmNote(At, 3, OrtmNoteKind.Roll, 1000 * Ms),
                new OrtmNote(At, 0, OrtmNoteKind.Roll, 1000 * Ms));
            NotesIdentity.Give(rolls);
            var rollReplay = new OrtrReplay
            {
                MajorVersion = 2,
                MinorVersion = OrtrPackage.RhythmJudgeMinorVersion,
                GameVersion = "0.1.0",
                Ruleset = OrtrReplay.RulesetRhythmJudgeLanes,
                RulesVersion = OrtrPackage.RhythmJudgeRulesVersion,
                RatePermille = 1000,
                RhythmJudgeLevel = RhythmJudgeRules.DefaultLevel,
                WindowsTicks = R7RatingFixtures.Ticks(RhythmJudgeRules.PressWindows(RhythmJudgeRules.DefaultLevel, 1000)),
                ReleaseWindowsTicks = R7RatingFixtures.Ticks(RhythmJudgeRules.ReleaseWindows(RhythmJudgeRules.DefaultLevel, 1000)),
                KeyCount = Lanes,
                Events = new List<OrtrEvent>
                {
                    new(At, 3, OrtrEventKind.Press),
                    new(At, 0, OrtrEventKind.Press),
                    new(At + 10 * Ms, 3, OrtrEventKind.Release),
                    new(At + 10 * Ms, 0, OrtrEventKind.Release),
                    new(At + 500 * Ms, 3, OrtrEventKind.Press),
                    new(At + 500 * Ms, 0, OrtrEventKind.Press),
                    new(At + 510 * Ms, 3, OrtrEventKind.Release),
                    new(At + 510 * Ms, 0, OrtrEventKind.Release)
                }
            };
            var rollEnds = new List<int>();
            OrtrPackage.RejudgeVsrg(rollReplay, rolls, onResult: (judged, _) =>
            {
                if (judged.IsRollEnd) rollEnds.Add(judged.NoteIndex);
            });
            Assert.That(rollEnds, Is.EqualTo(new[] { 1, 0 }), "roll ends at one tick settle in judging order");

            // A tap and a roll at the same time on one lane: "roll" precedes "tap" in the identity text,
            // so a single press takes the roll first even when the tap is listed first.
            OrtmChart rollAndTap = Listed(GameMode.Vsrg,
                new OrtmNote(At, 0, OrtmNoteKind.Tap, 0),
                new OrtmNote(At, 0, OrtmNoteKind.Roll, 300 * Ms));
            NotesIdentity.Give(rollAndTap);
            var tapVsRollReplay = new OrtrReplay
            {
                MajorVersion = 2,
                MinorVersion = OrtrPackage.RhythmJudgeMinorVersion,
                GameVersion = "0.1.0",
                Ruleset = OrtrReplay.RulesetRhythmJudgeLanes,
                RulesVersion = OrtrPackage.RhythmJudgeRulesVersion,
                RatePermille = 1000,
                RhythmJudgeLevel = RhythmJudgeRules.DefaultLevel,
                WindowsTicks = R7RatingFixtures.Ticks(RhythmJudgeRules.PressWindows(RhythmJudgeRules.DefaultLevel, 1000)),
                ReleaseWindowsTicks = R7RatingFixtures.Ticks(RhythmJudgeRules.ReleaseWindows(RhythmJudgeRules.DefaultLevel, 1000)),
                KeyCount = Lanes,
                Events = new List<OrtrEvent>
                {
                    new(At, 0, OrtrEventKind.Press),
                    new(At + 20 * Ms, 0, OrtrEventKind.Release)
                }
            };
            var taken = new List<(int Index, bool IsRollEnd, HitResult Judgement)>();
            OrtrPackage.RejudgeVsrg(tapVsRollReplay, rollAndTap, onResult: (judged, _) =>
                taken.Add((judged.NoteIndex, judged.IsRollEnd, judged.Judgement)));
            Assert.That(taken[0], Is.EqualTo((1, false, HitResult.Marvelous)), "the press hits the roll first");
            Assert.That(taken, Has.Some.EqualTo((0, false, HitResult.Miss)), "the tap misses later");
            Assert.That(taken, Has.Some.EqualTo((1, true, HitResult.Marvelous)), "the kept roll finishes");
        }
    }
}
