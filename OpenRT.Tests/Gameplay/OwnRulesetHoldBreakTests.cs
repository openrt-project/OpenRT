using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Scoring;
using OpenRT.Timing;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>With timed releases a hold is judged twice, and letting it go too early is still one combo break for the lamps.</summary>
    [TestFixture]
    public class OwnRulesetHoldBreakTests
    {
        private static long Ms(double ms) => InputTiming.MillisecondsToTicks(ms);

        private static List<VsrgNoteEntry> Holds(int count) =>
            Enumerable.Range(0, count).Select(i => new VsrgNoteEntry(i, 0, NoteType.Hold, Ms(1000 + i * 2000), Ms(2000 + i * 2000))).ToList();

        // osu!mania's rules, whose releases are timed; the tier of a dropped hold can be another one than the miss.
        private static CustomRulesetSession Session(int holds, int droppedTier = 5)
        {
            var rules = CustomRulesetPresets.VsrgTimedOd(8.0).Clone("Own");
            rules.HoldMechanics.DroppedJudgement = droppedTier;
            return new CustomRulesetSession(Holds(holds), rules, new VsrgJudgeConfig(keyCount: 4, ratePermille: 1000));
        }

        [TestCase(5)]
        [TestCase(4)]
        public void ADroppedHoldIsOneComboBreak(int droppedTier)
        {
            var session = Session(1, droppedTier);
            session.Press(0, Ms(1000));
            session.Release(0, Ms(1300));
            Assert.That(session.GetCustomSummary().ComboBreaks, Is.EqualTo(1), "it counts when the key comes up");

            var summary = session.FinishCustom();
            Assert.That((summary.ComboBreaks, summary.BaseSummary.HoldDrops, summary.TierCounts[droppedTier]), Is.EqualTo((1, 1, 1)));
        }

        [Test]
        public void AHoldDroppedAgainIsStillOneComboBreak()
        {
            var session = Session(1);
            session.Press(0, Ms(1000));
            session.Release(0, Ms(1200));
            session.Press(0, Ms(1300));
            session.Release(0, Ms(1500));
            session.Press(0, Ms(1600));
            session.Release(0, Ms(2000));

            var summary = session.FinishCustom();
            Assert.That((summary.ComboBreaks, summary.TierCounts[0]), Is.EqualTo((1, 2)), "the last release is judged by its time");
        }

        [Test]
        public void AHoldLetGoInAPauseIsOneComboBreak()
        {
            var session = Session(1);
            session.Press(0, Ms(1000));
            session.Pause(Ms(1300));
            session.Release(0, Ms(1300));
            session.Resume(Ms(1300));

            Assert.That(session.FinishCustom().ComboBreaks, Is.EqualTo(1));
        }

        [Test]
        public void NineDroppedHoldsKeepTheLampForNineComboBreaksAndTenDoNot()
        {
            Assert.That(LampOfDropping(9), Is.EqualTo("SDCB"));
            Assert.That(LampOfDropping(10), Is.Null);
        }

        [Test]
        public void ComboAndCountsOfADroppedHoldStay()
        {
            // Judged as osu!mania's own rules judge it: the press counts, letting go ends the combo and so does the missed release.
            var native = new VsrgTimedOdRuleset().CreateSession(Holds(3), new VsrgJudgeConfig(keyCount: 4, ratePermille: 1000, overallDifficulty: 8.0));
            var own = Session(3);
            foreach (var session in new IVsrgJudgeSession[] { native, own }) Play(session);

            var (expected, actual) = (native.Finish(), own.Finish());
            Assert.That((actual.Score, actual.AccuracyE5, actual.MaxCombo, actual.Marvelous, actual.Miss),
                Is.EqualTo((expected.Score, expected.AccuracyE5, expected.MaxCombo, expected.Marvelous, expected.Miss)));

            static void Play(IVsrgJudgeSession session)
            {
                session.Press(0, Ms(1000));
                session.Release(0, Ms(2000));
                session.Press(0, Ms(3000));
                session.Release(0, Ms(3200));
                session.Press(0, Ms(5000));
                session.Release(0, Ms(6000));
            }
        }

        private static string? LampOfDropping(int holds)
        {
            var session = Session(holds);
            for (int i = 0; i < holds; i++)
            {
                session.Press(0, Ms(1000 + i * 2000));
                session.Release(0, Ms(1300 + i * 2000));
            }
            return session.FinishCustom().AchievedLamp;
        }
    }
}
