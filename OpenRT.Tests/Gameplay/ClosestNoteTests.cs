using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// Which note a press counts for under Rhythm Judge: of the open notes around it, the older one for seven tenths of
    /// the gap between them, and the newer one from there on.
    /// </summary>
    [TestFixture]
    public class ClosestNoteTests
    {
        private const long Ms = 10_000;
        private const byte KeyA = 10;

        private static long Ticks(double ms) => (long)Math.Round(ms * Ms);

        private static TickJudge Keyboard(List<TickJudgeJudgment> judgments, params (double Start, double End)[] notes) =>
            new(notes.Select(n => new TickJudgeNote(Ticks(n.Start), Ticks(n.End), KeyA, n.End > n.Start)).ToArray(),
                Array.Empty<TickJudgeTypingSection>(), RhythmJudgeRules.PressWindows(7, 1000), 1000, judgments.Add)
            {
                RhythmJudge = new RhythmJudgeTickRules(7, RhythmJudgeRules.ReleaseWindows(7, 1000))
            };

        private static IVsrgJudgeSession Lanes(params (double Start, double End)[] notes)
        {
            Assert.That(VsrgRulesetRegistry.TryGet(OrtrReplay.RulesetRhythmJudgeLanes, out IVsrgRuleset ruleset), Is.True);
            VsrgNoteEntry[] entries = notes.Select((n, index) => new VsrgNoteEntry(
                index, 0, n.End > n.Start ? NoteType.Hold : NoteType.Tap, Ticks(n.Start), Ticks(n.End))).ToArray();
            return ruleset.CreateSession(entries, new VsrgJudgeConfig(4));
        }

        private static (double, double)[] Taps(params double[] starts) => starts.Select(s => (s, s)).ToArray();

        private static double[] TenFast => Enumerable.Range(0, 10).Select(i => 1000.0 + 100 * i).ToArray();

        [Test]
        public void OnTheKeyboardASkippedNoteCostsOneMissAndNoMore()
        {
            var judgments = new List<TickJudgeJudgment>();
            TickJudge judge = Keyboard(judgments, Taps(TenFast));
            foreach (double ms in TenFast.Skip(1))
            {
                judge.ProcessPress(Ticks(ms), KeyA);
                judge.ProcessRelease(Ticks(ms + 10), KeyA);
            }
            judge.DrainRemaining();

            Assert.That((judge.CountMarvelous, judge.CountMiss, judge.MaxCombo), Is.EqualTo((9L, 1L, 8L)));
        }

        [Test]
        public void InTheLanesASkippedNoteCostsOneMissAndNoMore()
        {
            IVsrgJudgeSession session = Lanes(Taps(TenFast));
            foreach (double ms in TenFast.Skip(1))
            {
                session.Press(0, Ticks(ms));
                session.Release(0, Ticks(ms + 10));
            }
            VsrgJudgeSummary summary = session.Finish();

            Assert.That((summary.Marvelous, summary.Miss, summary.MaxCombo), Is.EqualTo((9, 1, 8)));
        }

        // Late by more than half the gap and less than seven tenths of it: each press still counts for its own note.
        [Test]
        public void PressesSixtyMsLateInAFastLaneKeepTheirOwnNotes()
        {
            var judgments = new List<TickJudgeJudgment>();
            TickJudge keyboard = Keyboard(judgments, Taps(TenFast));
            IVsrgJudgeSession lanes = Lanes(Taps(TenFast));
            foreach (double ms in TenFast.Skip(1))
            {
                keyboard.ProcessPress(Ticks(ms + 60), KeyA);
                keyboard.ProcessRelease(Ticks(ms + 70), KeyA);
                lanes.Press(0, Ticks(ms + 60));
                lanes.Release(0, Ticks(ms + 70));
            }
            keyboard.DrainRemaining();
            VsrgJudgeSummary summary = lanes.Finish();

            Assert.That((keyboard.CountGreat, keyboard.CountMiss), Is.EqualTo((9L, 1L)), "keyboard");
            Assert.That((summary.Great, summary.Miss), Is.EqualTo((9, 1)), "lanes");
        }

        // Two notes 100 ms apart: the older one has the press for 70 ms.
        [TestCase(1000.0, 0)]
        [TestCase(1060.0, 0)]
        [TestCase(1069.9999, 0)]
        [TestCase(1070.0, 1)]
        [TestCase(1099.0, 1)]
        public void APressBetweenTwoNotesSwitchesAtSevenTenthsOfTheGap(double press, int expected)
        {
            var judgments = new List<TickJudgeJudgment>();
            TickJudge keyboard = Keyboard(judgments, Taps(1000, 1100));
            IVsrgJudgeSession lanes = Lanes(Taps(1000, 1100));

            Assert.That(keyboard.ProcessPress(Ticks(press), KeyA).NoteIndex, Is.EqualTo(expected), "keyboard");
            Assert.That(lanes.Press(0, Ticks(press)).NoteIndex, Is.EqualTo(expected), "lanes");
        }

        // With no open note on one side of the press within the window, the nearest one on the other side takes it.
        [TestCase(920.0, 0)]
        [TestCase(1110.0, 1)]
        [TestCase(1180.0, 1)]
        public void WithANoteOnOneSideOnlyThatNoteTakesThePress(double press, int expected)
        {
            var judgments = new List<TickJudgeJudgment>();
            TickJudge keyboard = Keyboard(judgments, Taps(1000, 1100));
            IVsrgJudgeSession lanes = Lanes(Taps(1000, 1100));

            Assert.That(keyboard.ProcessPress(Ticks(press), KeyA).NoteIndex, Is.EqualTo(expected), "keyboard");
            Assert.That(lanes.Press(0, Ticks(press)).NoteIndex, Is.EqualTo(expected), "lanes");
        }

        [Test]
        public void ANotePassedOverStaysOpenUntilItsWindowEnds()
        {
            var judgments = new List<TickJudgeJudgment>();
            TickJudge judge = Keyboard(judgments, Taps(1000, 1100));
            judge.ProcessPress(Ticks(1080), KeyA);
            judge.ProcessRelease(Ticks(1085), KeyA);
            Assert.That(judgments.Select(j => j.TargetIndex), Is.EqualTo(new[] { 1 }));

            Assert.That(judge.ProcessPress(Ticks(1090), KeyA).NoteIndex, Is.Zero);
            Assert.That(judgments.Last().Result, Is.EqualTo(HitResult.Good));

            IVsrgJudgeSession lanes = Lanes(Taps(1000, 1100));
            lanes.Press(0, Ticks(1080));
            lanes.AdvanceTo(Ticks(1124.5));
            Assert.That(lanes.GetCurrentSummary().Miss, Is.Zero);
            lanes.AdvanceTo(Ticks(1124.5) + 1);
            Assert.That(lanes.GetCurrentSummary().Miss, Is.EqualTo(1));
        }

        // Random lanes of notes 10 to 150 ms apart, some stacked and some held, pressed up to 130 ms off and now and then
        // not at all, and let go at once. Judged as they happen and judged again, the presses give what the rule gives; no
        // dropped hold outlives a hit after its end; and both modes make the same results in the same order.
        [TestCase(7, 10)]
        [TestCase(1, 2)]
        [TestCase(1, 1)]
        public void RandomFastLanesAreJudgedAsTheRuleSays(int numerator, int denominator)
        {
            var switchPoint = new NoteSwitchPoint(numerator, denominator);
            TickJudgeWindows windows = RhythmJudgeRules.PressWindows(7, 1000);
            var rhythmJudge = new RhythmJudgeTickRules(7, RhythmJudgeRules.ReleaseWindows(7, 1000), switchPoint);
            int keptByTheOlder = 0;
            int passedHolds = 0;

            for (int seed = 0; seed < 300; seed++)
            {
                var random = new Random(seed);
                FastLane lane = FastLane.Make(random);
                Dictionary<int, (HitResult Result, long Error)> expected =
                    ClosestNoteRule.Judge(lane.Starts, lane.Presses, windows, switchPoint);
                string context = $"seed {seed}, {numerator}/{denominator}";

                TickJudgeNote[] keyNotes = lane.Starts
                    .Select((start, i) => new TickJudgeNote(start, lane.Ends[i], KeyA, lane.Ends[i] > start)).ToArray();
                var judgments = new List<TickJudgeJudgment>();
                var keyboard = new TickJudge(keyNotes, Array.Empty<TickJudgeTypingSection>(), windows, 1000, judgments.Add)
                {
                    RhythmJudge = rhythmJudge
                };
                var events = new List<TickJudgeKeyEvent>();
                IVsrgJudgeSession lanes = new VsrgRhythmJudgeRuleset().CreateSession(
                    lane.Starts.Select((start, i) => new VsrgNoteEntry(
                        i, 0, lane.Ends[i] > start ? NoteType.Hold : NoteType.Tap, start, lane.Ends[i])).ToArray(),
                    new VsrgJudgeConfig(4), windows, switchPoint);

                foreach (long press in lane.Presses)
                {
                    // Time passes in between now and then, which must change nothing.
                    if (random.Next(2) == 0)
                    {
                        keyboard.AdvanceTo(press - 1);
                        lanes.AdvanceTo(press - 1);
                    }
                    keyboard.ProcessPress(press, KeyA);
                    keyboard.ProcessRelease(press + 1, KeyA);
                    lanes.Press(0, press);
                    lanes.Release(0, press + 1);
                    events.Add(new TickJudgeKeyEvent(press, KeyA, IsRelease: false));
                    events.Add(new TickJudgeKeyEvent(press + 1, KeyA, IsRelease: true));
                    AssertNoDroppedHoldBehindAHit(lane, lanes.GetCurrentSummary(), context);
                }
                keyboard.DrainRemaining();
                VsrgJudgeSummary summary = lanes.Finish();

                Assert.That(
                    judgments.Where(x => x.Kind is TickJudgeJudgmentKind.NoteHit or TickJudgeJudgmentKind.NoteMiss)
                        .ToDictionary(x => x.TargetIndex, x => (x.Result, x.ErrorTicks)),
                    Is.EquivalentTo(expected), "keyboard, " + context);
                Assert.That(
                    summary.Events.Where(x => !x.IsRelease).ToDictionary(x => x.NoteIndex, x => (x.Judgement, x.ErrorTicks)),
                    Is.EquivalentTo(expected), "lanes, " + context);
                Assert.That(
                    TickJudge.Rejudge(keyNotes, Array.Empty<TickJudgeTypingSection>(), windows, 1000, 0, 0, events, rhythmJudge: rhythmJudge),
                    Is.EqualTo(keyboard.GetSummary()), "judged again, " + context);

                Assert.That(
                    judgments.Where(x => x.Result != HitResult.None).Select(x => (x.TargetIndex, x.Result, x.IsRelease)),
                    Is.EqualTo(summary.Events.Select(x => (x.NoteIndex, x.Judgement, x.IsRelease))), "the two modes, " + context);
                passedHolds += summary.Events.Count(x => x.IsRelease && x.Judgement == HitResult.Miss
                    && x.ChartTicks < lane.Ends[x.NoteIndex] + rhythmJudge.ReleaseWindows.Miss);
                keptByTheOlder += ClosestNoteRule.Judge(lane.Starts, lane.Presses, windows, new NoteSwitchPoint(0, 1))
                    .Count(x => !expected[x.Key].Equals(x.Value));
            }

            // The plays are worth something only if the switch point decides many presses.
            Assert.That(keptByTheOlder, Is.GreaterThan(100));
            Assert.That(passedHolds, Is.GreaterThan(20));
        }

        // The same lanes with mines among the notes. The keyboard has none, so only the lanes are asked.
        [TestCase(7, 10)]
        [TestCase(1, 2)]
        [TestCase(1, 1)]
        public void RandomFastLanesWithMinesAreJudgedAsTheRuleSays(int numerator, int denominator)
        {
            var switchPoint = new NoteSwitchPoint(numerator, denominator);
            TickJudgeWindows windows = RhythmJudgeRules.PressWindows(7, 1000);
            int minesHit = 0;

            for (int seed = 0; seed < 300; seed++)
            {
                var random = new Random(seed);
                FastLane lane = FastLane.Make(random);
                var starts = new List<long>(lane.Starts);
                var mines = new HashSet<int>();
                var presses = new SortedSet<long>(lane.Presses);
                foreach (long start in lane.Starts)
                {
                    if (random.Next(3) > 0) continue;
                    long mine = start + random.NextInt64(-60 * Ms, 60 * Ms + 1);
                    mines.Add(starts.Count);
                    starts.Add(mine);
                    if (random.Next(2) == 0) presses.Add(mine + random.NextInt64(-40 * Ms, 40 * Ms + 1));
                }

                IVsrgJudgeSession lanes = new VsrgRhythmJudgeRuleset().CreateSession(
                    starts.Select((start, i) => new VsrgNoteEntry(
                        i, 0, mines.Contains(i) ? NoteType.Mine : NoteType.Tap, start, start)).ToArray(),
                    new VsrgJudgeConfig(4), windows, switchPoint);
                var apart = new List<long>();
                foreach (long press in presses)
                {
                    if (apart.Count == 0 || press >= apart[^1] + 2)
                        apart.Add(press);
                }
                foreach (long press in apart)
                {
                    lanes.Press(0, press);
                    lanes.Release(0, press + 1);
                }
                VsrgJudgeSummary summary = lanes.Finish();

                Assert.That(
                    summary.Events.ToDictionary(x => x.NoteIndex, x => (x.Judgement, x.ErrorTicks)),
                    Is.EquivalentTo(ClosestNoteRule.Judge(starts, apart, windows, switchPoint, mines)),
                    $"seed {seed}, {numerator}/{denominator}");
                minesHit += summary.MineHits;
            }

            Assert.That(minesHit, Is.GreaterThan(100));
        }

        // A hold whose release is not judged, though its press is and a note after its end has been hit, is one a later
        // hit should have ended. Every key is up when this is asked.
        private static void AssertNoDroppedHoldBehindAHit(FastLane lane, VsrgJudgeSummary summary, string context)
        {
            long hit = summary.Events
                .Where(x => x.Judgement != HitResult.Miss)
                .Select(x => x.IsRelease ? lane.Ends[x.NoteIndex] : lane.Starts[x.NoteIndex])
                .DefaultIfEmpty(long.MinValue)
                .Max();
            IEnumerable<int> open = summary.Events.Where(x => !x.IsRelease).Select(x => x.NoteIndex)
                .Except(summary.Events.Where(x => x.IsRelease).Select(x => x.NoteIndex))
                .Where(i => lane.Ends[i] > lane.Starts[i]);

            Assert.That(open.Where(i => lane.Ends[i] < hit), Is.Empty, context);
        }

        private sealed record FastLane(long[] Starts, long[] Ends, long[] Presses)
        {
            public static FastLane Make(Random random)
            {
                var starts = new List<long>();
                var ends = new List<long>();
                var presses = new SortedSet<long>();
                long time = 1000 * Ms;
                for (int i = random.Next(5, 40); i > 0; i--)
                {
                    time += random.Next(12) == 0 ? 0 : random.Next(10, 151) * Ms;
                    starts.Add(time);
                    ends.Add(random.Next(5) == 0 ? time + random.Next(1, 300) * Ms : time);
                    if (random.Next(5) > 0)
                        presses.Add(time + random.NextInt64(-130 * Ms, 130 * Ms + 1));
                }

                // A release takes the tick after its press, so no press may come sooner than two ticks after another.
                var apart = new List<long>();
                foreach (long press in presses)
                {
                    if (apart.Count == 0 || press >= apart[^1] + 2)
                        apart.Add(press);
                }
                return new FastLane(starts.ToArray(), ends.ToArray(), apart.ToArray());
            }
        }

        [Test]
        public void ShortHoldsInAFastLaneKeepTheirOwnPresses()
        {
            (double, double)[] holds = { (1000, 1080), (1100, 1180), (1200, 1280) };
            var judgments = new List<TickJudgeJudgment>();
            TickJudge judge = Keyboard(judgments, holds);
            IVsrgJudgeSession lanes = Lanes(holds);
            foreach (var (start, end) in holds.Skip(1))
            {
                judge.ProcessPress(Ticks(start), KeyA);
                judge.ProcessRelease(Ticks(end), KeyA);
                lanes.Press(0, Ticks(start));
                lanes.Release(0, Ticks(end));
            }
            judge.DrainRemaining();
            VsrgJudgeSummary summary = lanes.Finish();

            Assert.That((judge.CountMarvelous, judge.CountMiss), Is.EqualTo((4L, 2L)), "keyboard");
            Assert.That((summary.Marvelous, summary.Miss), Is.EqualTo((4, 2)), "lanes");
        }
    }

    /// <summary>The choice of a note as the rule states it, with every note looked at for every press.</summary>
    internal static class ClosestNoteRule
    {
        /// <summary>
        /// What the press of every note of one lane or key is judged, and how far off it was. A mine that was pressed is
        /// there as a miss; one that was not is left out.
        /// </summary>
        public static Dictionary<int, (HitResult Result, long Error)> Judge(
            IReadOnlyList<long> starts,
            IReadOnlyList<long> presses,
            TickJudgeWindows windows,
            NoteSwitchPoint switchPoint,
            IReadOnlySet<int>? mines = null)
        {
            var judged = new Dictionary<int, (HitResult, long)>();
            bool IsMine(int i) => mines != null && mines.Contains(i);
            long mineWindow = VsrgRulesetRegistry.MineWindowTicks(1000);
            foreach (long press in presses)
            {
                for (int i = 0; i < starts.Count; i++)
                {
                    if (!judged.ContainsKey(i) && !IsMine(i) && starts[i] + windows.Miss < press)
                        judged[i] = (HitResult.Miss, windows.Miss);
                }

                List<int> open = Enumerable.Range(0, starts.Count)
                    .Where(i => !judged.ContainsKey(i) && !IsMine(i) && Math.Abs(press - starts[i]) <= windows.Miss)
                    .ToList();
                int? older = open.Where(i => starts[i] <= press)
                    .OrderByDescending(i => starts[i]).ThenBy(i => i).Cast<int?>().FirstOrDefault();
                int? newer = open.Where(i => starts[i] > press)
                    .OrderBy(i => starts[i]).ThenBy(i => i).Cast<int?>().FirstOrDefault();

                int? taken = older ?? newer;
                if (older is int a && newer is int b
                    && (press - starts[a]) * switchPoint.Denominator >= (starts[b] - starts[a]) * switchPoint.Numerator)
                {
                    taken = b;
                }

                // With a note to press, only the mines not before the press count. The earliest of them in reach has the
                // press when there is no note, or when it lies before the note.
                int? inReach = Enumerable.Range(0, starts.Count)
                    .Where(i => !judged.ContainsKey(i) && IsMine(i) && Math.Abs(press - starts[i]) <= mineWindow
                        && (taken is null || starts[i] >= press))
                    .OrderBy(i => starts[i]).ThenBy(i => i).Cast<int?>().FirstOrDefault();

                if (inReach is int mine && (taken is not int ahead || starts[mine] < starts[ahead]))
                    judged[mine] = (HitResult.Miss, press - starts[mine]);
                else if (taken is int note)
                    judged[note] = (windows.JudgeAbsoluteError(Math.Abs(press - starts[note])), press - starts[note]);
            }

            for (int i = 0; i < starts.Count; i++)
            {
                if (!IsMine(i)) judged.TryAdd(i, (HitResult.Miss, windows.Miss));
            }
            return judged;
        }
    }
}
