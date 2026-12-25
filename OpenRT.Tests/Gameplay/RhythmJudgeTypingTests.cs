using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Autoplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;
using OpenRT.Timing;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>The RhythmTyper mode judged by Rhythm Judge: the judge itself, and the playfield that plays by it.</summary>
    [TestFixture]
    public class RhythmJudgeTypingTests
    {
        private const long Ms = 10_000;
        private const byte KeyA = 10;
        private const byte KeyS = 11;
        private const byte KeyD = 12;

        private readonly List<PlayfieldDrawable> playfields = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var playfield in playfields) playfield.Dispose();
            playfields.Clear();
        }

        // Times in whole chart milliseconds.
        private readonly record struct Note(long Start, long End, byte Key, bool Hold);

        // A release that happens while the play is paused carries the pause's time as its own.
        private readonly record struct Input(long At, byte Key, bool Release, bool Paused = false, bool FocusLoss = false);

        private readonly record struct Outcome(
            long Marvelous, long Perfect, long Great, long Good, long Bad, long Miss, long Score, long AccuracyE5, long MaxCombo);

        private sealed class Play
        {
            public List<Note> Notes = new();
            public List<Input> Inputs = new();
            public int Level = 7;
            public int Rate = 1000;
            public int AudioMs;
            public int ReleaseMs;

            public long Chart(long realMs) => realMs * Rate / 1000;
            public long PressShift => Chart(AudioMs);
            public long ReleaseShift => Chart(AudioMs + ReleaseMs);
        }

        // ---- The judge on its own, at normal speed with no offsets: times are chart milliseconds. ----

        private sealed class Judge
        {
            public readonly List<TickJudgeJudgment> Judgments = new();
            public readonly TickJudge Inner;

            public Judge(int level, params Note[] notes)
            {
                Inner = new TickJudge(
                    notes.Select(n => new TickJudgeNote(n.Start * Ms, n.End * Ms, n.Key, n.Hold)).ToArray(),
                    Array.Empty<TickJudgeTypingSection>(),
                    RhythmJudgeRules.PressWindows(level, 1000),
                    1000,
                    Judgments.Add)
                {
                    RhythmJudge = new RhythmJudgeTickRules(level, RhythmJudgeRules.ReleaseWindows(level, 1000))
                };
            }

            public TickJudgePressOutcome Press(double ms, byte key = KeyA) => Inner.ProcessPress(Ticks(ms), key);

            public void Release(double ms, byte key = KeyA) => Inner.ProcessRelease(Ticks(ms), key);

            public void Advance(double ms) => Inner.AdvanceTo(Ticks(ms));

            public (HitResult Result, long Points)[] Results =>
                Judgments.Where(j => j.Result != HitResult.None).Select(j => (j.Result, j.Points)).ToArray();

            private static long Ticks(double ms) => (long)Math.Round(ms * Ms);
        }

        private static Note Hold(long start, long end, byte key = KeyA) => new(start, end, key, Hold: true);

        private static Note Tap(long at, byte key = KeyA) => new(at, at, key, Hold: false);

        private static (HitResult, long) Perfectly => (HitResult.Marvelous, RhythmJudgeRules.FullPoints);

        private static (HitResult, long) Missed => (HitResult.Miss, 0L);

        // A release right on the end of a hold that was broken or missed: Bad, worth a press at the Good edge of R7.
        private static (HitResult, long) Rescued => (HitResult.Bad, 591_958L);

        [Test]
        public void AHoldIsTwoResultsOneForThePressAndOneForTheRelease()
        {
            var judge = new Judge(7, Hold(1000, 3000));
            judge.Press(1000);
            judge.Release(3000);
            judge.Inner.DrainRemaining();

            Assert.That(judge.Results, Is.EqualTo(new[] { Perfectly, Perfectly }));
            Assert.That(judge.Inner.MaxCombo, Is.EqualTo(2));
            Assert.That(judge.Inner.Score, Is.EqualTo(320 + 336));
            Assert.That(judge.Inner.AccuracyE5, Is.EqualTo(RhythmJudgeRules.FullPoints));
        }

        [TestCase(-204.75, HitResult.Bad)]
        [TestCase(-123.75, HitResult.Great)]
        [TestCase(-29.25, HitResult.Marvelous)]
        [TestCase(29.25, HitResult.Marvelous)]
        [TestCase(74.25, HitResult.Perfect)]
        [TestCase(168.75, HitResult.Good)]
        [TestCase(204.75, HitResult.Bad)]
        public void AReleaseIsJudgedByItsOwnWindows(double offset, HitResult expected)
        {
            var judge = new Judge(7, Hold(1000, 3000));
            judge.Press(1000);
            judge.Release(3000 + offset);

            var release = judge.Judgments.Last();
            Assert.That(release.Kind, Is.EqualTo(TickJudgeJudgmentKind.HoldRelease));
            Assert.That(release.Result, Is.EqualTo(expected));
            Assert.That(release.Points, Is.EqualTo(RhythmJudgeRules.ReleasePoints(release.ErrorTicks, 7, 1000)));
        }

        [Test]
        public void AnEarlyReleaseEndsTheComboAndAPressBeforeTheEndTakesTheHoldUpAgain()
        {
            var judge = new Judge(7, Hold(1000, 3000));
            judge.Press(1000);
            judge.Release(3000 - 204.7501);

            Assert.That(judge.Judgments.Last().Kind, Is.EqualTo(TickJudgeJudgmentKind.HoldBreak));
            Assert.That(judge.Inner.Combo, Is.Zero);
            Assert.That(judge.Results, Is.EqualTo(new[] { Perfectly }), "a break is no result");

            var again = judge.Press(2999.9999);
            Assert.That(again.Status, Is.EqualTo(TickJudgePressStatus.ResumedHold));
            judge.Release(3000);
            judge.Inner.DrainRemaining();

            Assert.That(judge.Results, Is.EqualTo(new[] { Perfectly, Rescued }));
            Assert.That(judge.Inner.Combo, Is.EqualTo(1));
        }

        [Test]
        public void ABrokenHoldCanBreakAgainAndStaysBadAtBest()
        {
            var judge = new Judge(7, Hold(1000, 4000));
            judge.Press(1000);
            judge.Release(1500);
            judge.Press(1800);
            judge.Release(2200);
            judge.Press(2500);
            judge.Release(4000);

            Assert.That(judge.Judgments.Count(j => j.Kind == TickJudgeJudgmentKind.HoldBreak), Is.EqualTo(2));
            Assert.That(judge.Results, Is.EqualTo(new[] { Perfectly, Rescued }));
        }

        [Test]
        public void AHoldNeverPressedAgainIsAMissWhenTheReleaseWindowHasPassed()
        {
            var judge = new Judge(7, Hold(1000, 3000));
            judge.Press(1000);
            judge.Release(1500);

            judge.Advance(3204.75);
            Assert.That(judge.Results, Has.Length.EqualTo(1), "a release on the edge is still inside the window");
            judge.Advance(3204.7501);
            Assert.That(judge.Results, Is.EqualTo(new[] { Perfectly, Missed }));
            Assert.That(judge.Judgments.Last().JudgedAtTicks, Is.EqualTo(32_047_500));
        }

        [Test]
        public void AHoldHeldTooLongIsAMissAndTheLateReleaseJudgesNothing()
        {
            var judge = new Judge(7, Hold(1000, 3000));
            judge.Press(1000);
            judge.Advance(3204.7501);
            judge.Release(3300);
            judge.Inner.DrainRemaining();

            Assert.That(judge.Results, Is.EqualTo(new[] { Perfectly, Missed }));
            Assert.That(judge.Inner.Combo, Is.Zero);
        }

        [Test]
        public void AMissedPressLeavesTheHoldToBeTakenUpWithAReleaseBadAtBest()
        {
            var judge = new Judge(7, Hold(1000, 3000));
            judge.Advance(1124.5001);
            Assert.That(judge.Results, Is.EqualTo(new[] { Missed }));

            Assert.That(judge.Press(2000).Status, Is.EqualTo(TickJudgePressStatus.ResumedHold));
            judge.Release(3000);

            Assert.That(judge.Results, Is.EqualTo(new[] { Missed, Rescued }));
        }

        [Test]
        public void AHoldNeverPressedAtAllIsTwoMisses()
        {
            var judge = new Judge(7, Hold(1000, 3000));
            judge.Inner.DrainRemaining();

            Assert.That(judge.Results, Is.EqualTo(new[] { Missed, Missed }));
        }

        [Test]
        public void ANoteTakesAPressBeforeABrokenHoldDoes()
        {
            var judge = new Judge(7, Hold(1000, 3000), Tap(2000));
            judge.Press(1000);
            judge.Release(1500);

            var onTheTap = judge.Press(1950);
            Assert.That((onTheTap.Status, onTheTap.NoteIndex), Is.EqualTo((TickJudgePressStatus.Hit, 1)));
            judge.Release(1980);

            var next = judge.Press(1999.9999);
            Assert.That((next.Status, next.NoteIndex), Is.EqualTo((TickJudgePressStatus.ResumedHold, 0)));
        }

        [Test]
        public void TheReleaseOffsetMovesWhenAHoldRunsOut()
        {
            var judge = new Judge(7, Hold(1000, 3000));
            judge.Inner.ReleaseOffsetTicks = 100 * Ms;
            judge.Press(1000);

            judge.Advance(3304.75);
            Assert.That(judge.Results, Has.Length.EqualTo(1));
            judge.Advance(3304.7501);
            Assert.That(judge.Results, Is.EqualTo(new[] { Perfectly, Missed }));
        }

        // A hold let go while the play was paused at pausedAt, and not pressed again in time, was released at the pause.
        [TestCase(2000, TickJudgeJudgmentKind.HoldBreak, HitResult.None)]
        [TestCase(2900, TickJudgeJudgmentKind.HoldRelease, HitResult.Great)]
        public void AHoldLeftUpAfterAPauseIsReleasedAtThePause(long pausedAt, TickJudgeJudgmentKind kind, HitResult result)
        {
            var judge = new Judge(7, Hold(1000, 3000));
            judge.Press(1000);
            judge.Inner.ProcessRelease(pausedAt * Ms, pausedAt * Ms, KeyA, isPaused: true, pausedAtJudgedTicks: pausedAt * Ms);
            judge.Advance(pausedAt + 124.5001);

            var judgment = judge.Judgments.Last();
            Assert.That((judgment.Kind, judgment.Result), Is.EqualTo((kind, result)));
            Assert.That(judgment.JudgedAtTicks, Is.EqualTo(pausedAt * Ms));
        }

        [Test]
        public void AHoldPressedAgainAfterAPauseCarriesOnWithNothingLost()
        {
            var judge = new Judge(7, Hold(1000, 3000));
            judge.Press(1000);
            judge.Inner.ProcessRelease(2000 * Ms, 2000 * Ms, KeyA, isPaused: true, pausedAtJudgedTicks: 2000 * Ms);
            Assert.That(judge.Press(2124.5).Status, Is.EqualTo(TickJudgePressStatus.ResumedHold));
            judge.Release(3000);

            Assert.That(judge.Results, Is.EqualTo(new[] { Perfectly, Perfectly }));
            Assert.That(judge.Inner.Combo, Is.EqualTo(2));
        }

        // At speed 1.5 a chart millisecond is two thirds of a real one, and the curve is read in real time.
        [Test]
        public void AtAnotherSpeedErrorsCountInRealTimeAndAPauseReleasesOnTheReleaseClock()
        {
            var judgments = new List<TickJudgeJudgment>();
            var judge = new TickJudge(
                new[] { new TickJudgeNote(1000 * Ms, 3000 * Ms, KeyA, IsHold: true) },
                Array.Empty<TickJudgeTypingSection>(),
                RhythmJudgeRules.PressWindows(7, 1500),
                1500,
                judgments.Add)
            {
                RhythmJudge = new RhythmJudgeTickRules(7, RhythmJudgeRules.ReleaseWindows(7, 1500)),
                ReleaseOffsetTicks = 60 * Ms
            };

            judge.ProcessPress(1015 * Ms, KeyA);
            judge.ProcessRelease(2940 * Ms, 2880 * Ms, KeyA, isPaused: true, pausedAtJudgedTicks: 2940 * Ms);
            judge.DrainRemaining();

            // The press is 10 real milliseconds late. The hold counts as let go at 2940 on the press clock, which is 2880
            // on the release clock: 120 chart milliseconds early, or 80 real ones shrunk by 166/273 on the press curve.
            Assert.That(
                judgments.Select(j => (j.Result, j.ErrorTicks, j.Points)),
                Is.EqualTo(new[]
                {
                    (HitResult.Marvelous, 15 * Ms, 9_950_713L),
                    (HitResult.Great, -120 * Ms, 7_787_495L)
                }));
        }

        [TestCase("abcd", HitResult.Marvelous, 10_000_000L)]
        [TestCase("abc", HitResult.Good, 5_000_000L)]
        [TestCase("ab", HitResult.Bad, 0L)]
        [TestCase("", HitResult.Miss, 0L)]
        public void ATypingSectionIsWorthTheShareItsFixedPointsHave(string typed, HitResult result, long points)
        {
            var judgments = new List<TickJudgeJudgment>();
            var judge = new TickJudge(
                Array.Empty<TickJudgeNote>(),
                new[] { new TickJudgeTypingSection(1000 * Ms, 2000 * Ms, "abcd") },
                RhythmJudgeRules.PressWindows(7, 1000),
                1000,
                judgments.Add)
            {
                RhythmJudge = new RhythmJudgeTickRules(7, RhythmJudgeRules.ReleaseWindows(7, 1000))
            };
            foreach (char c in typed) judge.ProcessTypingChar(1500 * Ms, c);
            judge.DrainRemaining();

            Assert.That(judgments.Single().Result, Is.EqualTo(result));
            Assert.That(judgments.Single().Points, Is.EqualTo(points));
            Assert.That(judge.AccuracyE5, Is.EqualTo(points));
        }

        [Test]
        public void TheAccuracyIsTheMeanRoundedDown()
        {
            var judge = new Judge(7, Tap(1000), Tap(2000), Tap(3000));
            judge.Press(1000);
            judge.Release(1010);
            judge.Press(2000);
            judge.Release(2010);
            judge.Press(3000.0001);

            Assert.That(judge.Inner.AccuracyE5, Is.EqualTo(RhythmJudgeRules.FullPoints - 1));
        }

        // ---- The same plays three ways: live on the playfield, fed as a replay feeds it, and judged again. ----

        private PlayfieldDrawable NewPlayfield(Play play, ScoreProcessor scores, BeatmapDifficulty chart)
        {
            var playfield = new PlayfieldDrawable(new SkinManager("TestSkins"), new RecordingSamplePlayer(), scores)
            {
                PlaybackRate = play.Rate / 1000.0,
                JudgementOffsetMs = play.PressShift,
                ReleaseOffsetMs = play.Chart(play.ReleaseMs)
            };
            playfields.Add(playfield);
            playfield.LoadDifficulty(chart);
            return playfield;
        }

        private static BeatmapDifficulty ChartOf(Play play)
        {
            var chart = new BeatmapDifficulty { Name = "Rhythm Judge" };
            foreach (var n in play.Notes)
            {
                chart.Notes.Add(new HitNote
                {
                    Key = FormatKeys.ToPlayfieldKey(n.Key),
                    TypeString = n.Hold ? "hold" : "tap",
                    StartTime = TimeSpan.FromMilliseconds(n.Start),
                    EndTime = n.Hold ? TimeSpan.FromMilliseconds(n.End) : null
                });
            }
            return chart;
        }

        private static Outcome OutcomeOf(ScoreProcessor s) => new(
            s.CountMarvelous, s.CountPerfect, s.CountGreat, s.CountGood, s.CountBad, s.CountMiss, s.Score, s.AccuracyE5, s.MaxCombo);

        private Outcome Live(Play play, int frameSeed)
        {
            var frames = new Random(frameSeed);
            var scores = new ScoreProcessor { RhythmJudgeLevel = play.Level, SpeedMultiplier = play.Rate / 1000.0 };
            var playfield = NewPlayfield(play, scores, ChartOf(play));
            long clock = -2000;

            void FramesBefore(long time)
            {
                while (true)
                {
                    long step = frames.Next(3, 60);
                    if (clock + step >= time) return;
                    clock += step;
                    playfield.CurrentTrackTime = clock;
                    playfield.Update(clock, step);
                }
            }

            for (int i = 0; i < play.Inputs.Count; i++)
            {
                Input input = play.Inputs[i];
                string key = FormatKeys.ToPlayfieldKey(input.Key);
                double judged = input.At - play.PressShift;
                double released = input.At - play.ReleaseShift;
                FramesBefore(input.At);

                if (input.FocusLoss)
                {
                    playfield.ReleaseAllKeys(judged, released);
                    while (i + 1 < play.Inputs.Count && play.Inputs[i + 1].FocusLoss && play.Inputs[i + 1].At == input.At) i++;
                }
                else if (input.Paused)
                {
                    if (i == 0 || !play.Inputs[i - 1].Paused) playfield.PauseHolds(judged);
                    playfield.HandleKeyUp(key, judged, released);
                    if (i + 1 >= play.Inputs.Count || !play.Inputs[i + 1].Paused) playfield.ResumeHolds();
                }
                else if (input.Release)
                {
                    playfield.HandleKeyUp(key, judged, released);
                }
                else
                {
                    playfield.HandleKeyDown(key, judged);
                }
            }

            playfield.MissUnjudged(clock + 1_000_000);
            return OutcomeOf(scores);
        }

        private Outcome Replayed(Play play, int frameSeed)
        {
            var frames = new Random(frameSeed);
            var scores = new ScoreProcessor();
            scores.SetReplayOverride(RhythmJudgeRules.PressWindows(play.Level, play.Rate), play.Rate, play.Level);
            var playfield = NewPlayfield(play, scores, ChartOf(play));
            long clock = -2000;

            foreach (var input in play.Inputs)
            {
                while (true)
                {
                    long step = frames.Next(3, 60);
                    if (clock + step >= input.At) break;
                    clock += step;
                    playfield.AdvanceReplayTicks((clock - play.PressShift) * Ms);
                }

                string key = FormatKeys.ToPlayfieldKey(input.Key);
                long judged = (input.At - play.PressShift) * Ms;
                if (input.Release)
                    playfield.HandleReplayRelease(key, judged, (input.At - play.ReleaseShift) * Ms, input.Paused, input.Paused ? judged : 0);
                else
                    playfield.HandleReplayPress(key, judged);
            }

            playfield.DrainReplayRemaining();
            return OutcomeOf(scores);
        }

        private static Outcome Evaluated(Play play)
        {
            var notes = play.Notes.Select(n => new TickJudgeNote(n.Start * Ms, n.End * Ms, n.Key, n.Hold)).ToArray();
            var events = play.Inputs
                .Select(i => new TickJudgeKeyEvent(i.At * Ms, i.Key, i.Release, i.Paused, i.Paused ? (i.At - play.PressShift) * Ms : 0))
                .ToArray();
            var s = TickJudge.Rejudge(
                notes,
                Array.Empty<TickJudgeTypingSection>(),
                RhythmJudgeRules.PressWindows(play.Level, play.Rate),
                play.Rate,
                play.AudioMs,
                play.ReleaseMs,
                events,
                rhythmJudge: new RhythmJudgeTickRules(play.Level, RhythmJudgeRules.ReleaseWindows(play.Level, play.Rate)));
            return new Outcome(s.Marvelous, s.Perfect, s.Great, s.Good, s.Bad, s.Miss, s.Score, s.AccuracyE5, s.MaxCombo);
        }

        // Taps and holds on three keys, played with every kind of slip, with pauses and lost focus. Offsets are multiples
        // of 4 ms, so that they are whole chart milliseconds at every speed used.
        private static Play MadeUpPlay(int seed)
        {
            var random = new Random(seed);
            var play = new Play
            {
                Level = random.Next(1, 14),
                Rate = new[] { 750, 1000, 1500 }[random.Next(3)],
                AudioMs = random.Next(-10, 11) * 4,
                ReleaseMs = random.Next(0, 26) * 4
            };

            var inputs = new List<Input>();
            var freeAt = new long[64];
            long time = 1000;
            for (int i = random.Next(6, 30); i > 0; i--)
            {
                time += random.Next(60, 700);
                byte key = new[] { KeyA, KeyS, KeyD }[random.Next(3)];
                if (time < freeAt[key]) continue;
                bool hold = random.Next(100) < 55;
                long end = hold ? time + random.Next(80, 1400) : time;
                play.Notes.Add(new Note(time, end, key, hold));
                freeAt[key] = end + 1;

                long Near(long at) => at + play.PressShift + play.Chart(random.Next(100) < 70 ? random.Next(-30, 31) : random.Next(-260, 261));
                void Down(long at) => inputs.Add(new Input(at, key, Release: false));
                void Up(long at) => inputs.Add(new Input(at, key, Release: true));

                int way = random.Next(100);
                long press = Near(time);
                long release = hold ? Math.Max(press + 1, Near(end) + play.Chart(play.ReleaseMs)) : press + random.Next(5, 90);
                if (way < 8) continue;
                if (hold && way < 30)
                {
                    long up = press + random.Next(1, (int)Math.Max(2, (end - time) * 3 / 4));
                    long down = up + random.Next(1, 250);
                    Down(press);
                    Up(up);
                    Down(down);
                    Up(Math.Max(down + 1, release));
                }
                else if (hold && way < 42)
                {
                    Down(press);
                    Up(press + random.Next(1, (int)Math.Max(2, end - time)));
                }
                else if (hold && way < 52)
                {
                    long late = time + random.Next(150, (int)Math.Max(151, end - time));
                    Down(late);
                    Up(Math.Max(late + 1, release));
                }
                else
                {
                    Down(press);
                    Up(hold && way < 60 ? release + play.Chart(random.Next(220, 600)) : release);
                }
            }

            var sorted = inputs.OrderBy(i => i.At).ToList();
            for (int pause = random.Next(0, 3); pause > 0 && sorted.Count > 2; pause--)
                Interrupt(random, sorted, focusLoss: false);
            if (random.Next(100) < 25 && sorted.Count > 2)
                Interrupt(random, sorted, focusLoss: true);
            play.Inputs = sorted;
            return play;
        }

        // Lets go of the keys that are down at some moment, as a pause or a lost window does, and presses some again.
        private static void Interrupt(Random random, List<Input> inputs, bool focusLoss)
        {
            long at = inputs[random.Next(inputs.Count)].At + random.Next(1, 120);
            while (inputs.Any(i => i.At == at)) at++;

            var down = new SortedSet<byte>();
            foreach (var input in inputs.TakeWhile(i => i.At < at))
            {
                if (input.Release) down.Remove(input.Key);
                else down.Add(input.Key);
            }
            if (down.Count == 0) return;

            int index = inputs.Count(i => i.At < at);
            var letGo = down.Select(key => new Input(at, key, Release: true, Paused: !focusLoss, FocusLoss: focusLoss)).ToList();
            inputs.InsertRange(index, letGo);

            foreach (byte key in down)
            {
                if (random.Next(100) >= 60) continue;
                long again = at + random.Next(1, 200);
                while (inputs.Any(i => i.At == again)) again++;
                inputs.Insert(inputs.Count(i => i.At < again), new Input(again, key, Release: false));
            }
        }

        [Test]
        public void LiveReplayAndEvaluationAgreeAtAnyLevelSpeedAndOffsetThroughPausesAndLostFocus()
        {
            var seen = new long[6];
            int pauses = 0, focusLosses = 0;
            for (int seed = 0; seed < 600; seed++)
            {
                Play play = MadeUpPlay(seed);
                pauses += play.Inputs.Count(i => i.Paused);
                focusLosses += play.Inputs.Count(i => i.FocusLoss);
                Outcome evaluated = Evaluated(play);
                string which = $"seed {seed}: R{play.Level}, speed {play.Rate}, audio {play.AudioMs}, release {play.ReleaseMs}";

                Assert.That(Live(play, seed), Is.EqualTo(evaluated), "live, " + which);
                Assert.That(Replayed(play, seed + 1), Is.EqualTo(evaluated), "replay, " + which);
                Assert.That(
                    evaluated.Marvelous + evaluated.Perfect + evaluated.Great + evaluated.Good + evaluated.Bad + evaluated.Miss,
                    Is.EqualTo(play.Notes.Count + play.Notes.Count(n => n.Hold)), "every tap is one result and every hold two, " + which);

                long[] counts = { evaluated.Marvelous, evaluated.Perfect, evaluated.Great, evaluated.Good, evaluated.Bad, evaluated.Miss };
                for (int i = 0; i < 6; i++) seen[i] += counts[i];
            }

            Assert.That(seen, Has.All.GreaterThan(100));
            Assert.That(pauses, Is.GreaterThan(50));
            Assert.That(focusLosses, Is.GreaterThan(30));
        }

        [Test]
        public void AKeyRepeatedFastIsJudgedTheSameLiveReplayedAndEvaluatedAsTheRuleSays()
        {
            var seen = new long[2];
            for (int seed = 0; seed < 150; seed++)
            {
                var random = new Random(seed);
                var play = new Play();
                var presses = new List<long>();
                long time = 1000;
                for (int i = random.Next(8, 40); i > 0; i--)
                {
                    time += random.Next(20, 151);
                    play.Notes.Add(Tap(time));
                    long press = time + random.Next(-130, 131);
                    if (random.Next(5) > 0 && (presses.Count == 0 || press >= presses[^1] + 3))
                    {
                        presses.Add(press);
                        play.Inputs.Add(new Input(press, KeyA, Release: false));
                        play.Inputs.Add(new Input(press + 1, KeyA, Release: true));
                    }
                }

                var expected = ClosestNoteRule.Judge(
                    play.Notes.Select(n => n.Start * Ms).ToArray(),
                    presses.Select(p => p * Ms).ToArray(),
                    RhythmJudgeRules.PressWindows(7, 1000),
                    RhythmJudgeRules.NoteSwitch);
                long Count(HitResult result) => expected.Values.Count(x => x.Result == result);
                Outcome evaluated = Evaluated(play);

                Assert.That(
                    (evaluated.Marvelous, evaluated.Perfect, evaluated.Great, evaluated.Good, evaluated.Bad, evaluated.Miss),
                    Is.EqualTo((Count(HitResult.Marvelous), Count(HitResult.Perfect), Count(HitResult.Great),
                        Count(HitResult.Good), Count(HitResult.Bad), Count(HitResult.Miss))), $"seed {seed}");
                Assert.That(Live(play, seed), Is.EqualTo(evaluated), $"live, seed {seed}");
                Assert.That(Replayed(play, seed + 1), Is.EqualTo(evaluated), $"replay, seed {seed}");
                seen[0] += expected.Values.Count(x => x.Result != HitResult.Miss && x.Error < 0);
                seen[1] += expected.Values.Count(x => x.Result == HitResult.Miss);
            }

            Assert.That(seen, Has.All.GreaterThan(100));
        }

        // Every result of a play at one level, by note and by end.
        private static Dictionary<(int Note, bool Release), (HitResult Result, long Points)> ResultsAt(Play play, int level)
        {
            var results = new Dictionary<(int, bool), (HitResult, long)>();
            var judge = new TickJudge(
                play.Notes.Select(n => new TickJudgeNote(n.Start * Ms, n.End * Ms, n.Key, n.Hold)).ToArray(),
                Array.Empty<TickJudgeTypingSection>(),
                RhythmJudgeRules.PressWindows(level, play.Rate),
                play.Rate,
                j =>
                {
                    if (j.Result != HitResult.None) results.Add((j.TargetIndex, j.IsRelease), (j.Result, j.Points));
                })
            {
                RhythmJudge = new RhythmJudgeTickRules(level, RhythmJudgeRules.ReleaseWindows(level, play.Rate)),
                ReleaseOffsetTicks = play.Chart(play.ReleaseMs) * Ms
            };

            foreach (var input in play.Inputs)
            {
                long judged = (input.At - play.PressShift) * Ms;
                if (input.Release)
                    judge.ProcessRelease(judged, (input.At - play.ReleaseShift) * Ms, input.Key, input.Paused, input.Paused ? judged : 0);
                else
                    judge.ProcessPress(judged, input.Key);
            }
            judge.DrainRemaining();
            return results;
        }

        [Test]
        public void FromR7ToR13TheSameNotesAreHitAndNoJudgmentGetsBetter()
        {
            for (int seed = 0; seed < 200; seed++)
            {
                Play play = MadeUpPlay(seed);
                var looser = ResultsAt(play, 7);
                for (int level = 8; level <= 13; level++)
                {
                    var stricter = ResultsAt(play, level);
                    Assert.That(stricter.Keys, Is.EquivalentTo(looser.Keys), $"seed {seed}, R{level}");
                    foreach (var (which, (result, points)) in stricter)
                    {
                        var before = looser[which];
                        Assert.That(result == HitResult.Miss, Is.EqualTo(before.Result == HitResult.Miss), $"seed {seed}, R{level}, {which}");
                        Assert.That(result, Is.LessThanOrEqualTo(before.Result), $"seed {seed}, R{level}, {which}");
                        Assert.That(points, Is.LessThanOrEqualTo(before.Points), $"seed {seed}, R{level}, {which}");
                    }
                    looser = stricter;
                }
            }
        }

        // ---- The playfield, its score and autoplay. ----

        [TestCase(0.75)]
        [TestCase(1.0)]
        [TestCase(1.5)]
        public void AutoplayHasNoMissAndReleasesMarvelous(double rate)
        {
            var scores = new ScoreProcessor { RhythmJudgeLevel = 13, SpeedMultiplier = rate };
            var samples = new RecordingSamplePlayer();
            var playfield = new PlayfieldDrawable(new SkinManager("TestSkins"), samples, scores) { PlaybackRate = rate };
            playfields.Add(playfield);
            using var audio = new AudioManager();
            var autoplay = new AutoplayEngine(playfield, audio, scores);

            var play = new Play { Notes = { Hold(1000, 1800), Tap(1400, KeyS), Hold(2000, 2001, KeyD), Tap(2200) } };
            var chart = ChartOf(play);
            chart.TypingSections.Add(new TypingSection { Text = "hi there", StartTime = TimeSpan.FromMilliseconds(2500), EndTime = TimeSpan.FromMilliseconds(5000) });
            playfield.LoadDifficulty(chart);
            autoplay.SetDifficulty(chart);

            for (double time = 0; time <= 6000; time += 16)
            {
                autoplay.UpdateTyping(time);
                playfield.CurrentTrackTime = time;
                playfield.Update(time, 16);
                autoplay.Update(time);
            }
            playfield.MissUnjudged(6000);

            Assert.That(scores.CountMiss, Is.Zero);
            Assert.That(scores.CountMarvelous, Is.EqualTo(4 + 2 + 1));
            Assert.That(scores.Judgments.Where(j => j.IsRelease).Select(j => j.Result), Is.EqualTo(new[] { HitResult.Marvelous, HitResult.Marvelous }));
            Assert.That(scores.AccuracyE5, Is.EqualTo(RhythmJudgeRules.FullPoints));
            Assert.That(scores.Accuracy, Is.EqualTo(100.0));
            Assert.That(samples.Count("hitsound"), Is.EqualTo(4), "a release makes no hit sound");
        }

        [Test]
        public void ReleasesAreLeftOutOfTheTimingFiguresAndTheBar()
        {
            var scores = new ScoreProcessor { RhythmJudgeLevel = 7 };
            var play = new Play { Notes = { Hold(1000, 2000) } };
            var playfield = NewPlayfield(play, scores, ChartOf(play));

            playfield.HandleKeyDown("A", 1010);
            playfield.HandleKeyUp("A", 2150);

            Assert.That(scores.Judgments.Select(j => (j.IsRelease, j.HasPressOffset)), Is.EqualTo(new[] { (false, true), (true, false) }));
            Assert.That(playfield.URBar.TickCount, Is.EqualTo(1));
            Assert.That(playfield.TopJudgmentResult, Is.EqualTo(HitResult.Good), "the release still shows its judgment");
        }

        [Test]
        public void ABreakEndsTheComboOnScreenWithItsSoundAndTheHoldCanBeTakenUp()
        {
            var scores = new ScoreProcessor { RhythmJudgeLevel = 7 };
            var samples = new RecordingSamplePlayer();
            var chart = ChartOf(new Play { Notes = { Hold(1000, 3000) } });
            var playfield = new PlayfieldDrawable(new SkinManager("TestSkins"), samples, scores);
            playfields.Add(playfield);
            playfield.LoadDifficulty(chart);
            HitNote note = chart.Notes[0];

            playfield.HandleKeyDown("A", 1000);
            playfield.HandleKeyUp("A", 1500);
            Assert.That(scores.Combo, Is.Zero);
            Assert.That(scores.Judgments, Has.Count.EqualTo(1));
            Assert.That(samples.Count("combobreak"), Is.EqualTo(1));
            Assert.That((note.Holding, note.ReleaseTimeMs), Is.EqualTo((false, (double?)null)));

            playfield.HandleKeyDown("A", 1700);
            Assert.That(note.Holding, Is.True);
            playfield.HandleKeyUp("A", 3000);

            Assert.That(scores.Judgments.Last().Result, Is.EqualTo(HitResult.Bad));
            Assert.That((note.Holding, note.ReleasedWithMiss, note.ReleaseTimeMs), Is.EqualTo((false, false, (double?)3000.0)));
        }

        [Test]
        public void ASecondDropLeavesTheComboOnScreen()
        {
            var scores = new ScoreProcessor { RhythmJudgeLevel = 7 };
            var play = new Play { Notes = { Hold(1000, 3000), Tap(2000, KeyS) } };
            var chart = ChartOf(play);
            var playfield = NewPlayfield(play, scores, chart);

            playfield.HandleKeyDown("A", 1000);
            playfield.HandleKeyUp("A", 1500);
            playfield.HandleKeyDown(FormatKeys.ToPlayfieldKey(KeyS), 2000);
            playfield.HandleKeyUp(FormatKeys.ToPlayfieldKey(KeyS), 2010);
            playfield.HandleKeyDown("A", 2200);
            playfield.HandleKeyUp("A", 2300);

            Assert.That(scores.Combo, Is.EqualTo(1));
            Assert.That(chart.Notes[0].Holding, Is.False);
        }

        [Test]
        public void LosingFocusReleasesKeysInTheOrderAReplayStoresThem()
        {
            // S was pressed first, but A has the lower key number: A breaks, then S is judged, and the combo counts it.
            var scores = new ScoreProcessor { RhythmJudgeLevel = 7 };
            var play = new Play { Notes = { Hold(1000, 2000, KeyS), Hold(1000, 5000, KeyA) } };
            var playfield = NewPlayfield(play, scores, ChartOf(play));

            playfield.HandleKeyDown("S", 1000);
            playfield.HandleKeyDown("A", 1000);
            playfield.ReleaseAllKeys(2000);

            Assert.That(scores.Combo, Is.EqualTo(1));
        }

        [Test]
        public void TheRhythmJudgeWindowsReachTheJudgeToTheTick()
        {
            foreach (int level in Enumerable.Range(1, 13))
            {
                foreach (int rate in new[] { 500, 750, 1000, 1337, 1500, 2000 })
                {
                    var scores = new ScoreProcessor { RhythmJudgeLevel = level, SpeedMultiplier = rate / 1000.0 };
                    Assert.That(scores.TickWindows, Is.EqualTo(RhythmJudgeRules.PressWindows(level, rate)), $"R{level}, {rate}");
                    Assert.That(scores.RhythmJudgeTickRules, Is.EqualTo(new RhythmJudgeTickRules(level, RhythmJudgeRules.ReleaseWindows(level, rate))));
                    Assert.That(scores.WindowMiss, Is.EqualTo(scores.WindowBad));
                }
            }

            var plain = new ScoreProcessor { JudgeLevel = 4 };
            Assert.That(plain.RhythmJudgeTickRules, Is.Null);
            plain.RhythmJudgeLevel = 7;
            plain.SetReplayOverride(RhythmJudgeRules.PressWindows(1, 1000), 1000);
            Assert.That(plain.RhythmJudgeTickRules, Is.Null, "another replay is not judged by the player's Rhythm Judge level");
        }

        [TestCase(100.0, 0, 0, 0, 0, "SS")]
        [TestCase(96.0, 0, 0, 0, 0, "SS")]
        [TestCase(99.99, 1, 0, 0, 0, "S")]
        [TestCase(95.0, 0, 0, 0, 3, "S")]
        [TestCase(94.99, 0, 0, 0, 0, "A")]
        [TestCase(80.0, 0, 0, 0, 0, "B")]
        [TestCase(94.99, 1, 0, 0, 0, "A")]
        [TestCase(90.0, 0, 1, 0, 0, "A")]
        [TestCase(80.0, 0, 0, 1, 0, "B")]
        [TestCase(70.0, 0, 0, 1, 0, "C")]
        [TestCase(69.99, 0, 0, 0, 1, "D")]
        public void RhythmJudgeGradesFollowOsuLazer(double accuracy, int great, int good, int bad, int miss, string grade) =>
            Assert.That(RhythmJudgeRules.GradeOf(accuracy, great + good + bad + miss), Is.EqualTo(grade));
    }
}
