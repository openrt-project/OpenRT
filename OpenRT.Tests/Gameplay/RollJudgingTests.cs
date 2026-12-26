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
    /// How rolls count under osu!mania OD, and what the drawn life of a roll does. The cases of Rhythm Judge are in
    /// OpenRT.Judge.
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
    }
}
