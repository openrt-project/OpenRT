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
    /// How rolls count under the rules that are not Rhythm Judge, whose cases are in OpenRT.Judge, and what autoplay and the
    /// drawn life of a roll do.
    /// </summary>
    [TestFixture]
    public class RollJudgingTests
    {
        private static long Ms(double milliseconds) => (long)(milliseconds * 10_000);

        private static VsrgNoteEntry Roll(int index, byte column, double start, double end) =>
            new(index, column, NoteType.Roll, Ms(start), Ms(end));

        private static VsrgNoteEntry Tap(int index, byte column, double time) =>
            new(index, column, NoteType.Tap, Ms(time), Ms(time));

        private static VsrgJudgeConfig Config(int ratePermille = 1000) => new(4, ratePermille: ratePermille, overallDifficulty: 8);

        private static IVsrgJudgeSession Session(ulong ruleset, params VsrgNoteEntry[] notes)
        {
            Assert.That(VsrgRulesetRegistry.TryGet(ruleset, out IVsrgRuleset found), Is.True);
            return found.CreateSession(notes, Config());
        }

        // Each press is let go 10 ms later.
        private static VsrgJudgeSummary Played(IVsrgJudgeSession session, byte column, params double[] presses)
        {
            foreach (double at in presses)
            {
                session.Press(column, Ms(at));
                session.Release(column, Ms(at + 10));
            }
            return session.Finish();
        }

        private static (HitResult, long At, bool End)[] Results(VsrgJudgeSummary summary) =>
            summary.Events.Select(e => (e.Judgement, e.ChartTicks, e.IsRollEnd)).ToArray();

        [Test]
        public void UnderEtternaJudgesAKeptRollAddsNothingToItsHead()
        {
            var session = Session(OrtrReplay.RulesetVsrgContinuous, Roll(0, 0, 1000, 2000));

            VsrgJudgeSummary summary = Played(session, 0, 1000, 1400, 1800);

            Assert.That(Results(summary), Is.EqualTo(new[] { (HitResult.Marvelous, Ms(1000), false) }));
            Assert.That((summary.Combo, summary.Miss, summary.HoldDrops), Is.EqualTo((1, 0, 0)));
            Assert.That(session.GetHoldState(0), Is.EqualTo(VsrgHoldVisualState.Completed));
        }

        [Test]
        public void UnderEtternaJudgesADroppedRollCostsADropAndAMissedHeadOneMore()
        {
            VsrgJudgeSummary dropped = Played(Session(OrtrReplay.RulesetVsrgContinuous, Roll(0, 0, 1000, 3000)), 0, 1000);
            VsrgJudgeSummary missed = Played(Session(OrtrReplay.RulesetVsrgContinuous, Roll(0, 0, 1000, 3000)), 0);

            Assert.That(Results(dropped),
                Is.EqualTo(new[] { (HitResult.Marvelous, Ms(1000), false), (HitResult.Miss, Ms(1500), true) }));
            Assert.That((dropped.Combo, dropped.HoldDrops), Is.EqualTo((0, 1)));
            Assert.That(missed.Events.Select(e => (e.Judgement, e.IsRollEnd)),
                Is.EqualTo(new[] { (HitResult.Miss, false), (HitResult.Miss, true) }));
        }

        [Test]
        public void UnderOsuManiaAKeptRollIsAResultForItsHeadAndOneForItsEnd()
        {
            var session = Session(OrtrReplay.RulesetVsrgTimedOd, Roll(0, 0, 1000, 2000), Tap(1, 1, 5000));

            session.Press(0, Ms(1000));
            session.Release(0, Ms(1010));
            Assert.That(
                Results(session.GetCurrentSummary()), Is.EqualTo(new[] { (HitResult.Marvelous, Ms(1000), false) }),
                "the head press is judged");
            Assert.That(session.GetHoldState(0), Is.EqualTo(VsrgHoldVisualState.Active));
            VsrgJudgeSummary summary = Played(session, 0, 1400, 1800);

            Assert.That(Results(summary).Take(2), Is.EqualTo(new[]
            {
                (HitResult.Marvelous, Ms(1000), false),
                (HitResult.Marvelous, Ms(2000), true)
            }));
            Assert.That(summary.Marvelous, Is.EqualTo(2));
        }

        [Test]
        public void UnderOsuManiaADroppedRollIsOneMissAndAMissedHeadTwo()
        {
            VsrgJudgeSummary dropped = Played(Session(OrtrReplay.RulesetVsrgTimedOd, Roll(0, 0, 1000, 3000)), 0, 1000);
            VsrgJudgeSummary missed = Played(Session(OrtrReplay.RulesetVsrgTimedOd, Roll(0, 0, 1000, 3000)), 0);

            Assert.That(Results(dropped),
                Is.EqualTo(new[] { (HitResult.Marvelous, Ms(1000), false), (HitResult.Miss, Ms(1500), true) }));
            Assert.That((dropped.Miss, dropped.TotalJudged), Is.EqualTo((1, 2)));
            Assert.That(missed.Events.Select(e => (e.Judgement, e.IsRollEnd)),
                Is.EqualTo(new[] { (HitResult.Miss, false), (HitResult.Miss, true) }));
        }

        private static IEnumerable<TestCaseData> Presets()
        {
            yield return new TestCaseData(OrtrReplay.RulesetVsrgContinuous, CustomRulesetPresets.VsrgContinuous())
                .SetArgDisplayNames("Etterna J4");
            yield return new TestCaseData(OrtrReplay.RulesetVsrgTimedOd, CustomRulesetPresets.VsrgTimedOd(8))
                .SetArgDisplayNames("osu!mania OD 8");
        }

        // The result screen judges a replay again under the shipped presets, which have to count rolls as the rules do.
        [TestCaseSource(nameof(Presets))]
        public void TheShippedRulesetsCountRollsAsTheirRulesDo(ulong ruleset, CustomRulesetDefinition preset)
        {
            var notes = new[] { Roll(0, 0, 1000, 2000), Roll(1, 0, 3000, 5000), Roll(2, 0, 6000, 7000), Tap(3, 0, 8000) };
            double[] presses = { 1000, 1400, 1800, 3000, 8000 };

            VsrgJudgeSummary built = Played(Session(ruleset, notes), 0, presses);
            VsrgJudgeSummary shipped = Played(new CustomRulesetSession(notes, preset, Config()), 0, presses);

            Assert.That(
                (shipped.Marvelous, shipped.Miss, shipped.MaxCombo, shipped.TotalJudged),
                Is.EqualTo((built.Marvelous, built.Miss, built.MaxCombo, built.TotalJudged)));
            Assert.That(shipped.Events.Select(e => (e.Judgement, e.ChartTicks, e.IsRollEnd)), Is.EqualTo(Results(built)));
        }

        // A ruleset of the player's own names the tier of a dropped hold, here one that ends no combo and is worth something.
        [Test]
        public void AnOwnRulesetCountsADroppedRollOnTheTierOfADroppedHoldAndAsAPenalty([Values(0, 1)] int presses)
        {
            var own = CustomRulesetPresets.VsrgTimedOd(8.0).Clone("Own");
            own.HoldMechanics.DroppedJudgement = 4;
            var notes = new[] { Tap(0, 1, 500), Roll(1, 0, 1000, 3000) };
            var session = new CustomRulesetSession(notes, own, Config());

            session.Press(1, Ms(500));
            if (presses > 0) session.Press(0, Ms(1000));
            CustomRulesetSummary summary = session.FinishCustom();

            // The end of the roll is on the tier it names; a missed head is a miss before that.
            Assert.That((summary.TierCounts[0], summary.TierCounts[4], summary.TierCounts[5]), Is.EqualTo((1 + presses, 1, 1 - presses)));
            Assert.That((summary.BaseSummary.Combo, summary.BaseSummary.MaxCombo), Is.EqualTo((0, 1 + presses)), "a dropped roll ends the combo");
            Assert.That(summary.CustomEvents.Where(e => e.TierIndex == 4).Select(e => e.HasTiming), Is.EqualTo(new[] { false }));
        }

        private static IEnumerable<TestCaseData> EveryRuleset()
        {
            TestCaseData Case(string name, Func<VsrgNoteEntry[], IVsrgJudgeSession> create) =>
                new TestCaseData(create).SetArgDisplayNames(name);

            yield return Case("Etterna judges", notes => Session(OrtrReplay.RulesetVsrgContinuous, notes));
            yield return Case("osu!mania OD", notes => Session(OrtrReplay.RulesetVsrgTimedOd, notes));
            // At its widest level: a press 130 ms early is outside the windows of the default one.
            yield return Case("Rhythm Judge", notes =>
            {
                Assert.That(VsrgRulesetRegistry.TryGet(OrtrReplay.RulesetRhythmJudgeLanes, out IVsrgRuleset found), Is.True);
                return found.CreateSession(notes, Config() with { RhythmJudgeLevel = 1 });
            });
            yield return Case("Etterna J4 file", notes => new CustomRulesetSession(notes, CustomRulesetPresets.VsrgContinuous(), Config()));
            yield return Case("osu!mania file", notes => new CustomRulesetSession(notes, CustomRulesetPresets.VsrgTimedOd(8), Config()));
        }

        // The tap can be hit from both presses at 1400 and 1410 when no roll is alive.
        [TestCaseSource(nameof(EveryRuleset))]
        public void ANoteTakesThePressOfALiveRollOnlyWithin135Milliseconds(Func<VsrgNoteEntry[], IVsrgJudgeSession> create)
        {
            var notes = new[] { Roll(0, 0, 1000, 1500), Tap(1, 0, 1540) };

            VsrgJudgeSummary beyond = Played(create(notes), 0, 1000, 1400, 1540);
            VsrgJudgeSummary within = Played(create(notes), 0, 1000, 1410);

            Assert.That(beyond.Events.Where(e => e.NoteIndex == 1).Select(e => (e.Judgement, e.ChartTicks)),
                Is.EqualTo(new[] { (HitResult.Marvelous, Ms(1540)) }));
            Assert.That(beyond.Miss, Is.Zero, "the press at 1400 keeps the roll alive");
            Assert.That(within.Events.Where(e => e.NoteIndex == 1).Select(e => e.ChartTicks), Is.EqualTo(new[] { Ms(1410) }));
        }

        [TestCaseSource(nameof(EveryRuleset))]
        public void HoldingTheKeyOfARollDoesNotKeepItAlive(Func<VsrgNoteEntry[], IVsrgJudgeSession> create)
        {
            var session = create(new[] { Roll(0, 0, 1000, 2000) });

            session.Press(0, Ms(1000));
            session.AdvanceTo(Ms(2500));
            session.Release(0, Ms(2500));
            VsrgJudgeSummary summary = session.Finish();

            Assert.That(summary.Events.Where(e => e.IsRollEnd).Select(e => (e.Judgement, e.ChartTicks)),
                Is.EqualTo(new[] { (HitResult.Miss, Ms(1500)) }));
        }

        [TestCaseSource(nameof(EveryRuleset))]
        public void ADroppedRollEndsTheComboAndIsNotPickedUp(Func<VsrgNoteEntry[], IVsrgJudgeSession> create)
        {
            var session = create(new[] { Roll(0, 0, 1000, 3000) });

            VsrgJudgeSummary summary = Played(session, 0, 1000, 1700, 2100, 2500, 2900);

            Assert.That(Results(summary),
                Is.EqualTo(new[] { (HitResult.Marvelous, Ms(1000), false), (HitResult.Miss, Ms(1500), true) }));
            Assert.That(summary.Combo, Is.Zero);
            Assert.That(session.GetHoldState(0), Is.EqualTo(VsrgHoldVisualState.Dropped));
        }

        private static IEnumerable<TestCaseData> RulesAtOtherSpeeds()
        {
            foreach (int rate in new[] { 500, 2000 })
            {
                yield return new TestCaseData((Func<VsrgNoteEntry[], VsrgJudgeConfig, IVsrgJudgeSession>)(
                    (notes, config) => new VsrgContinuousRuleset().CreateSession(notes, config)), rate)
                    .SetArgDisplayNames("Etterna judges", rate.ToString());
                yield return new TestCaseData((Func<VsrgNoteEntry[], VsrgJudgeConfig, IVsrgJudgeSession>)(
                    (notes, config) => new CustomRulesetSession(notes, CustomRulesetPresets.VsrgContinuous(), config)), rate)
                    .SetArgDisplayNames("Etterna J4 file", rate.ToString());
                yield return new TestCaseData((Func<VsrgNoteEntry[], VsrgJudgeConfig, IVsrgJudgeSession>)(
                    (notes, config) => new CustomRulesetSession(notes, CustomRulesetPresets.VsrgTimedOd(8), config)), rate)
                    .SetArgDisplayNames("osu!mania file", rate.ToString());
            }
        }

        // Half a second of real time is 250 ms of the chart at half speed and a second at double speed.
        [TestCaseSource(nameof(RulesAtOtherSpeeds))]
        public void APressKeepsARollAliveForHalfARealSecondAtEverySpeed(
            Func<VsrgNoteEntry[], VsrgJudgeConfig, IVsrgJudgeSession> create, int ratePermille)
        {
            double life = 0.5 * ratePermille;
            var notes = new[] { Roll(0, 0, 1000, 1000 + 3 * life) };

            VsrgJudgeSummary inTime = Played(
                create(notes, Config(ratePermille)), 0, 1000, 1000 + 0.9 * life, 1000 + 1.8 * life, 1000 + 2.7 * life);
            VsrgJudgeSummary tooLate = Played(create(notes, Config(ratePermille)), 0, 1000, 1000 + 1.2 * life);

            Assert.That((inTime.Miss, inTime.HoldDrops), Is.EqualTo((0, 0)));
            Assert.That(tooLate.Events.Where(e => e.IsRollEnd).Select(e => (e.Judgement, e.ChartTicks)),
                Is.EqualTo(new[] { (HitResult.Miss, Ms(1000 + life)) }));
        }

        [TestCase(OrtrReplay.RulesetVsrgContinuous)]
        [TestCase(OrtrReplay.RulesetVsrgTimedOd)]
        [TestCase(OrtrReplay.RulesetRhythmJudgeLanes)]
        public void TheEndOfARollEntersNoMeanError(ulong ruleset)
        {
            var session = Session(ruleset, Roll(0, 0, 1000, 2000), Tap(1, 0, 4000));

            VsrgJudgeSummary summary = Played(session, 0, 1030, 1400, 1800, 4030);

            // The end copies its head's judgment, and only presses have a distance.
            double pressErrors = summary.Events.Count(e => !e.IsRollEnd);
            Assert.That(pressErrors, Is.GreaterThan(0));
            Assert.That(summary.MeanErrorMs, Is.EqualTo(30.0).Within(1e-9));
            Assert.That(summary.UnstableRate, Is.EqualTo(0.0).Within(1e-9));
        }

        [Test]
        public void TheLifeOfARollRunsDownFromEachPress()
        {
            var session = Session(OrtrReplay.RulesetRhythmJudgeLanes, Roll(0, 0, 1000, 4000));
            Assert.That(session.RollLifeLeft(0, Ms(900)), Is.EqualTo(1.0), "a roll not yet hit is drawn whole");

            session.Press(0, Ms(1000));
            session.Release(0, Ms(1010));

            Assert.That(session.RollLifeLeft(0, Ms(1000)), Is.EqualTo(1.0));
            Assert.That(session.RollLifeLeft(0, Ms(1250)), Is.EqualTo(0.5).Within(1e-9));
            Assert.That(session.RollLifeLeft(0, Ms(1600)), Is.EqualTo(0.0));
            session.Press(0, Ms(1400));
            Assert.That(session.RollLifeLeft(0, Ms(1400)), Is.EqualTo(1.0));
        }

        [Test]
        public void APauseDoesNotCountAgainstARoll()
        {
            var session = Session(OrtrReplay.RulesetRhythmJudgeLanes, Roll(0, 0, 1000, 1800));
            session.Press(0, Ms(1000));
            session.Release(0, Ms(1010));

            session.Pause(Ms(1400));
            session.AdvanceTo(Ms(60_000));
            session.Resume(Ms(1400));
            session.Press(0, Ms(1450));

            Assert.That(session.Finish().Miss, Is.EqualTo(0));
        }

        [TestCase(500)]
        [TestCase(1000)]
        [TestCase(2000)]
        public void AutoplayKeepsEveryRollAliveAndLeavesTheNextNoteItsPress(int ratePermille)
        {
            // Rolls of several lengths, each followed closely in its lane, and one that ends where its lane ends.
            var chart = new List<HitNote>();
            var entries = new List<VsrgNoteEntry>();
            void Add(NoteType type, double start, double end)
            {
                entries.Add(new VsrgNoteEntry(entries.Count, 0, type, Ms(start), Ms(end)));
                chart.Add(new HitNote
                {
                    Column = 0,
                    TypeString = type == NoteType.Roll ? "roll" : "tap",
                    RawStartTime = TimeSpan.FromTicks(Ms(start)),
                    EndTime = TimeSpan.FromTicks(Ms(end))
                });
            }

            double at = 1000;
            foreach (double length in new[] { 40.0, 390, 400, 410, 1000, 2345 })
            {
                foreach (double gap in new[] { 0.0, 20, 100, 200 })
                {
                    Add(NoteType.Roll, at, at + length);
                    Add(NoteType.Tap, at + length + gap + 1, at + length + gap + 1);
                    at += length + gap + 1500;
                }
            }
            Add(NoteType.Roll, at, at + 3000);

            VsrgRulesetRegistry.TryGet(OrtrReplay.RulesetRhythmJudgeLanes, out IVsrgRuleset rules);
            IVsrgJudgeSession session = rules.CreateSession(entries, Config(ratePermille));
            foreach (VsrgAutoplayAction action in VsrgAutoplayEngine.GenerateSchedule(chart, ratePermille: ratePermille))
            {
                if (action.IsPress) session.Press(action.Column, action.ChartTicks);
                else session.Release(action.Column, action.ChartTicks);
            }
            VsrgJudgeSummary summary = session.Finish();

            int rolls = entries.Count(e => e.Type == NoteType.Roll);
            Assert.That(
                (summary.Marvelous, summary.Miss, summary.HoldDrops),
                Is.EqualTo((entries.Count + rolls, 0, 0)));
        }

        [Test]
        public void AutoplayPressesARollFiveTimesASecond()
        {
            var roll = new HitNote
            {
                Column = 0,
                TypeString = "roll",
                RawStartTime = TimeSpan.FromMilliseconds(1000),
                EndTime = TimeSpan.FromMilliseconds(2000)
            };

            var presses = VsrgAutoplayEngine.GenerateSchedule(new[] { roll })
                .Where(a => a.IsPress)
                .Select(a => a.ChartTicks);

            Assert.That(presses, Is.EqualTo(new[] { Ms(1000), Ms(1200), Ms(1400), Ms(1600), Ms(1800) }));
        }
    }
}
