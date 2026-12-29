using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Autoplay;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// How autoplay presses rolls: it hits no mine, keeps every roll that can be kept without one, leaves the other notes of
    /// the lane their presses, and stays small however long a roll is.
    /// </summary>
    [TestFixture]
    public class RollAutoplayTests
    {
        private static readonly ulong[] Rulesets =
        {
            OrtrReplay.RulesetRhythmJudgeLanes, OrtrReplay.RulesetVsrgTimedOd, OrtrReplay.RulesetVsrgContinuous
        };

        private static long Ms(double milliseconds) => (long)(milliseconds * 10_000);

        private static HitNote Note(string type, byte column, long start, long end) => new()
        {
            Column = column,
            TypeString = type,
            RawStartTime = TimeSpan.FromTicks(start),
            EndTime = TimeSpan.FromTicks(end)
        };

        private static HitNote Roll(double start, double end, byte column = 0) => Note("roll", column, Ms(start), Ms(end));
        private static HitNote Tap(double at, byte column = 0) => Note("tap", column, Ms(at), Ms(at));
        private static HitNote Mine(double at, byte column = 0) => Note("mine", column, Ms(at), Ms(at));

        private static double[] PressesMs(IEnumerable<VsrgAutoplayAction> schedule, byte column = 0) =>
            schedule.Where(a => a.IsPress && a.Column == column).Select(a => a.ChartTicks / 10_000.0).ToArray();

        private static VsrgJudgeSummary Autoplayed(IReadOnlyList<HitNote> chart, ulong ruleset, int ratePermille = 1000)
        {
            Assert.That(VsrgRulesetRegistry.TryGet(ruleset, out IVsrgRuleset rules), Is.True);
            VsrgNoteEntry[] entries = chart
                .Select((note, i) => new VsrgNoteEntry(i, note.Column, note.Type, note.StartTime.Ticks, note.EffectiveEndTime.Ticks))
                .ToArray();
            IVsrgJudgeSession session = rules.CreateSession(entries, new VsrgJudgeConfig(4, ratePermille: ratePermille, overallDifficulty: 8));
            foreach (VsrgAutoplayAction action in VsrgAutoplayEngine.GenerateSchedule(chart, ratePermille: ratePermille))
            {
                if (action.IsPress) session.Press(action.Column, action.ChartTicks);
                else session.Release(action.Column, action.ChartTicks);
            }
            return session.Finish();
        }

        private static int[] Dropped(VsrgJudgeSummary summary) => summary.Events
            .Where(e => e.IsRollEnd && e.Judgement == HitResult.Miss)
            .Select(e => e.NoteIndex)
            .Order()
            .ToArray();

        // Each list of mines leaves a roll from 1000 to 3000 ms a press at least every half second.
        [TestCase(1450.0)]
        [TestCase(1000.0)]
        [TestCase(3000.0)]
        [TestCase(1200.0, 1600.0, 2000.0, 2400.0)]
        [TestCase(1500.0, 1520.0, 1650.0, 1690.0)]
        [TestCase(1091.0, 1300.0)]
        public void AutoplayPressesARollBetweenItsMines(params double[] mines)
        {
            var chart = new List<HitNote> { Roll(1000, 3000) };
            chart.AddRange(mines.Select(at => Mine(at)));

            foreach (ulong ruleset in Rulesets)
            {
                VsrgJudgeSummary summary = Autoplayed(chart, ruleset);
                Assert.That((summary.MineHits, summary.Miss, summary.HoldDrops), Is.EqualTo((0, 0, 0)), $"ruleset {ruleset}");
            }
        }

        [Test]
        public void AutoplayDropsARollRatherThanHitAMine()
        {
            // Four mines close off 1310 to 1850 ms, longer than one press lasts.
            var chart = new[] { Roll(1000, 3000), Mine(1400), Mine(1550), Mine(1700), Mine(1760), Tap(3100) };

            foreach (ulong ruleset in Rulesets)
            {
                VsrgJudgeSummary summary = Autoplayed(chart, ruleset);
                Assert.That(summary.MineHits, Is.Zero);
                Assert.That(Dropped(summary), Is.EqualTo(new[] { 0 }));
                Assert.That(summary.Events.Single(e => e.NoteIndex == 5).ErrorTicks, Is.Zero, "the tap after it has its own press");
            }
            Assert.That(PressesMs(VsrgAutoplayEngine.GenerateSchedule(chart)).Where(at => at is > 1310 and < 3100), Is.Empty,
                "a dropped roll is not pressed any more");
        }

        [Test]
        public void AMineOnAnotherLaneChangesNoPress()
        {
            var alone = new List<HitNote> { Roll(1000, 3000) };
            var beside = new List<HitNote> { Roll(1000, 3000), Mine(1400, column: 1), Mine(2000, column: 2) };

            Assert.That(VsrgAutoplayEngine.GenerateSchedule(beside), Is.EqualTo(VsrgAutoplayEngine.GenerateSchedule(alone)));
        }

        // The latest press that the lane's own notes, the mines and the life of the roll allow, again and again: a roll that
        // is dropped even so cannot be kept.
        private static bool CanBeKept(HitNote roll, IReadOnlyList<long> laneStarts, IReadOnlyList<long> mines, int ratePermille)
        {
            long life = 5000L * ratePermille, reach = 1350L * ratePermille, window = 900L * ratePermille;
            long end = roll.EffectiveEndTime.Ticks;
            long last = roll.StartTime.Ticks;
            while (last + life < end)
            {
                long next = laneStarts.Where(start => start > last).DefaultIfEmpty(long.MaxValue / 2).Min();
                if (next <= last + life)
                {
                    last = next;
                    continue;
                }

                long press = Math.Min(last + life, next - reach - 1);
                while (mines.Any(mine => Math.Abs(press - mine) <= window))
                    press = mines.Where(mine => Math.Abs(press - mine) <= window).Min() - window - 1;
                if (press <= last) return false;
                last = press;
            }
            return true;
        }

        [Test]
        public void AutoplayHitsNoMineAndKeepsEveryRollThatCanBeKept(
            [ValueSource(nameof(Rulesets))] ulong ruleset, [Values(500, 1000, 2000)] int ratePermille)
        {
            var random = new Random(20261229);
            int keptBesideMines = 0, dropped = 0;
            for (int round = 0; round < 300; round++)
            {
                var chart = new List<HitNote>();
                long Real(double least, double most) => (long)((least + random.NextDouble() * (most - least)) * 10 * ratePermille);

                long at = Real(500, 1500);
                for (int rolls = 0; rolls < 5; rolls++)
                {
                    long end = at + Real(0, 4000);
                    chart.Add(Note("roll", 0, at, end));
                    for (int mines = random.Next(25); mines > 0; mines--)
                    {
                        long mine = random.Next(8) switch
                        {
                            0 => at,
                            1 => end,
                            _ => at + (long)(random.NextDouble() * (end - at))
                        };
                        chart.Add(Note("mine", 0, mine, mine));
                        chart.Add(Note("mine", 1, mine + Real(0, 100), mine + Real(0, 100)));
                    }
                    for (int inside = random.Next(3); inside > 0; inside--)
                    {
                        long tap = at + 1 + (long)(random.NextDouble() * (end - at));
                        chart.Add(Note("tap", 0, tap, tap));
                    }
                    at = end + Real(1, 400);
                    if (random.Next(2) == 0)
                    {
                        chart.Add(Note("tap", 0, at, at));
                        at += Real(1, 400);
                    }
                }

                VsrgJudgeSummary summary = Autoplayed(chart, ruleset, ratePermille);

                long[] starts = chart.Where(n => n.Column == 0 && n.Type != NoteType.Mine).Select(n => n.StartTime.Ticks).ToArray();
                long[] laneMines = chart.Where(n => n.Column == 0 && n.Type == NoteType.Mine).Select(n => n.StartTime.Ticks).ToArray();
                int[] lost = Enumerable.Range(0, chart.Count)
                    .Where(i => chart[i].Type == NoteType.Roll && !CanBeKept(chart[i], starts, laneMines, ratePermille))
                    .ToArray();
                Assert.That(summary.MineHits, Is.Zero, $"round {round}");
                Assert.That(Dropped(summary), Is.EqualTo(lost), $"round {round}");
                Assert.That(
                    summary.Events.Where(e => !e.IsRollEnd).Select(e => (e.NoteIndex, e.Judgement, e.ErrorTicks)).Order(),
                    Is.EqualTo(Enumerable.Range(0, chart.Count).Where(i => chart[i].Type != NoteType.Mine).Select(i => (i, HitResult.Marvelous, 0L))),
                    $"round {round}: every note has a press of its own");

                dropped += lost.Length;
                keptBesideMines += Enumerable.Range(0, chart.Count).Count(i => chart[i].Type == NoteType.Roll && !lost.Contains(i)
                    && laneMines.Any(mine => mine > chart[i].StartTime.Ticks && mine < chart[i].EffectiveEndTime.Ticks));
            }
            Assert.That((keptBesideMines > 100, dropped > 100), Is.EqualTo((true, true)), $"{keptBesideMines} kept, {dropped} dropped");
        }

        [Test]
        public void AutoplayPressesOnAfterANoteInsideARoll()
        {
            var chart = new[] { Roll(1000, 3000), Tap(1500) };

            foreach (ulong ruleset in Rulesets)
            {
                VsrgJudgeSummary summary = Autoplayed(chart, ruleset);
                Assert.That((summary.Miss, summary.HoldDrops), Is.EqualTo((0, 0)), $"ruleset {ruleset}");
                Assert.That(summary.Events.Single(e => e.NoteIndex == 1).ErrorTicks, Is.Zero);
            }
            Assert.That(PressesMs(VsrgAutoplayEngine.GenerateSchedule(chart)),
                Is.EqualTo(new double[] { 1000, 1200, 1500, 1700, 1900, 2100, 2300, 2500, 2700, 2900 }));
        }

        [Test]
        public void AutoplayHoldsAHoldInsideARollToItsEnd()
        {
            var chart = new[] { Roll(1000, 3000), Note("hold", 0, Ms(1500), Ms(1900)) };

            VsrgJudgeSummary summary = Autoplayed(chart, OrtrReplay.RulesetRhythmJudgeLanes);

            Assert.That((summary.Miss, summary.HoldDrops), Is.EqualTo((0, 0)));
            Assert.That(VsrgAutoplayEngine.GenerateSchedule(chart).Where(a => a.ChartTicks >= Ms(1500) && a.ChartTicks <= Ms(1900)),
                Is.EqualTo(new[] { new VsrgAutoplayAction(0, Ms(1500), true), new VsrgAutoplayAction(0, Ms(1900), false) }));
        }

        [Test]
        public void TwoRollsOfOneLaneShareTheirPresses()
        {
            var chart = new[] { Roll(1000, 3000), Roll(1500, 4000), Mine(2150) };

            VsrgJudgeSummary summary = Autoplayed(chart, OrtrReplay.RulesetRhythmJudgeLanes);

            Assert.That((summary.MineHits, summary.Miss, summary.HoldDrops), Is.EqualTo((0, 0, 0)));
        }

        private static IEnumerable<TestCaseData> LongRolls()
        {
            yield return new TestCaseData(0L, TimeSpan.FromHours(3).Ticks).SetArgDisplayNames("three hours");
            yield return new TestCaseData(0L, TimeSpan.FromDays(3650).Ticks).SetArgDisplayNames("ten years");
            yield return new TestCaseData(-ChartTime.MaxMagnitudeTicks, ChartTime.MaxMagnitudeTicks).SetArgDisplayNames("all of time");
        }

        [TestCaseSource(nameof(LongRolls))]
        public void AVeryLongRollKeepsTheScheduleSmall(long start, long end)
        {
            var chart = new List<HitNote>();
            for (byte column = 0; column < 17; column++) chart.Add(Note("roll", column, start, end));
            chart.Add(Mine(5000));
            chart.Add(Roll(1000, 61_000, column: 17));
            chart.Add(Note("roll", 17, ChartTime.MaxMagnitudeTicks - 1, ChartTime.MaxMagnitudeTicks));

            foreach (int ratePermille in new[] { 500, 1000, 2000 })
            {
                IReadOnlyList<VsrgAutoplayAction> schedule = VsrgAutoplayEngine.GenerateSchedule(chart, ratePermille: ratePermille);

                Assert.That(schedule, Has.Count.LessThanOrEqualTo(2 * (VsrgAutoplayEngine.MaxRollPresses + chart.Count)));
                double[] presses = PressesMs(schedule, column: 17);
                Assert.That(presses.Take(presses.Length - 1), Is.EqualTo(
                    Enumerable.Range(0, 300 * 1000 / ratePermille).Select(i => 1000 + i * ratePermille / 5.0)),
                    "the roll of a normal length has all its presses");
            }
        }

        [Test]
        public void AChartWithoutRollsHasAPressAndAReleaseForEachNoteAndNoMore()
        {
            var random = new Random(7);
            var chart = new List<HitNote>();
            var expected = new List<VsrgAutoplayAction>();
            for (byte column = 0; column < 4; column++)
            {
                long at = Ms(1000);
                for (int i = 0; i < 200; i++)
                {
                    long gap = random.NextInt64(1, Ms(300));
                    long next = at + gap;
                    bool hold = random.Next(3) == 0;
                    long release = hold ? at + gap / 2 : gap <= Ms(60) ? at + gap / 2 : at + Ms(60);
                    chart.Add(hold ? Note("hold", column, at, release) : Note("tap", column, at, at));
                    if (random.Next(4) == 0) chart.Add(Note("mine", column, at + gap / 3, at + gap / 3));
                    expected.Add(new VsrgAutoplayAction(column, at, true));
                    // The last note of a lane has nothing after it that could shorten its press.
                    expected.Add(new VsrgAutoplayAction(column, i == 199 && !hold ? at + Ms(60) : release, false));
                    at = next;
                }
            }

            Assert.That(VsrgAutoplayEngine.GenerateSchedule(chart), Is.EqualTo(
                expected.OrderBy(a => a.ChartTicks).ThenBy(a => a.Column).ThenByDescending(a => a.IsPress)));
        }
    }
}
