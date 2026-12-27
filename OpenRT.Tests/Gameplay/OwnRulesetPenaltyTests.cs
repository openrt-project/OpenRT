using System;
using System.Collections.Generic;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Scoring;
using OpenRT.Timing;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// A stray press and a hold let go too early or too late are penalties: whichever tier a ruleset gives them, the score and
    /// the accuracy never rise by them.
    /// </summary>
    [TestFixture]
    public class OwnRulesetPenaltyTests
    {
        private static readonly CustomAccuracyKind[] Kinds = { CustomAccuracyKind.DiscretePoints, CustomAccuracyKind.ContinuousCurve };

        private static long Ms(double ms) => InputTiming.MillisecondsToTicks(ms);

        private static VsrgJudgeConfig FourKeys() => new(keyCount: 4, ratePermille: 1000);

        private static CustomRulesetDefinition OwnRules(CustomAccuracyKind kind)
        {
            var rules = kind == CustomAccuracyKind.DiscretePoints
                ? CustomRulesetPresets.VsrgTimedOd(8.0).Clone("Own")
                : CustomRulesetPresets.VsrgContinuous(4).Clone("Own");
            for (int i = 0; i < 5; i++) rules.Judgements[i].BreaksCombo = false;
            return rules;
        }

        [Test]
        public void AStrayPressNeverRaisesTheScore([ValueSource(nameof(Kinds))] CustomAccuracyKind kind, [Range(0, 5)] int tier)
        {
            var rules = OwnRules(kind);
            rules.HitMechanics.GhostTapJudgement = tier;
            var notes = new List<VsrgNoteEntry>
            {
                new(0, 0, NoteType.Tap, Ms(1000), Ms(1000)),
                new(1, 0, NoteType.Tap, Ms(5000), Ms(5000)),
                new(2, 0, NoteType.Tap, Ms(6000), Ms(6000))
            };
            var session = new CustomRulesetSession(notes, rules, FourKeys());
            session.Press(0, Ms(1050));
            session.Release(0, Ms(1060));

            var before = session.GetCustomSummary();
            Assert.That(before.BaseSummary.Score, Is.GreaterThan(0));
            for (int i = 0; i < 5; i++)
            {
                session.Press(1, Ms(2000 + i * 100));
                session.Release(1, Ms(2050 + i * 100));
                var after = session.GetCustomSummary();
                Assert.That(after.BaseSummary.Score, Is.LessThanOrEqualTo(before.BaseSummary.Score), $"stray press {i + 1}");
                Assert.That(after.BaseSummary.AccuracyE5, Is.LessThan(before.BaseSummary.AccuracyE5).Or.EqualTo(0), $"stray press {i + 1}");
                before = after;
            }
            Assert.That((before.GhostTaps, before.TierCounts[tier] - (before.CustomEvents[0].TierIndex == tier ? 1 : 0)), Is.EqualTo((5, 5)),
                "the presses still count on the tier the ruleset names");
        }

        [Test]
        public void AHoldLetGoOrHeldTooLongNeverRaisesTheScore(
            [ValueSource(nameof(Kinds))] CustomAccuracyKind kind, [Range(0, 5)] int tier, [Values(-500.0, -30.0, 30.0)] double releaseError)
        {
            var rules = OwnRules(kind);
            rules.HoldMechanics = new CustomHoldMechanics
            {
                Kind = CustomHoldKind.HeadOrDropPenalty, ReleaseGraceMs = 20.0, DroppedJudgement = tier, OverheldJudgement = tier
            };
            var notes = new List<VsrgNoteEntry>
            {
                new(0, 0, NoteType.Hold, Ms(1000), Ms(2000)),
                new(1, 0, NoteType.Tap, Ms(5000), Ms(5000))
            };
            var session = new CustomRulesetSession(notes, rules, FourKeys());
            session.Press(0, Ms(1050));
            var before = session.GetCustomSummary();
            Assert.That(before.BaseSummary.Score, Is.GreaterThan(0));

            session.Release(0, Ms(2000 + releaseError));

            var after = session.GetCustomSummary();
            Assert.That(after.BaseSummary.HoldDrops, Is.EqualTo(1));
            Assert.That(after.BaseSummary.Score, Is.LessThanOrEqualTo(before.BaseSummary.Score));
            Assert.That(after.BaseSummary.AccuracyE5, Is.LessThan(before.BaseSummary.AccuracyE5));
            Assert.That(after.BaseSummary.MaxCombo, Is.EqualTo(before.BaseSummary.MaxCombo), "a penalty is no hit");
        }

        [Test]
        public void ADroppedHoldWithTimedReleaseEarnsNothingForItsRelease(
            [ValueSource(nameof(Kinds))] CustomAccuracyKind kind, [Range(0, 5)] int tier)
        {
            var rules = OwnRules(kind);
            rules.HoldMechanics = new CustomHoldMechanics
            {
                Kind = CustomHoldKind.JudgeReleasesSeparately,
                DroppedJudgement = tier,
                OverheldJudgement = 5,
                ReleaseWindows = new TimingWindowBounds?[]
                {
                    // An early side this narrow makes the curve give points for the error of a release that came too early.
                    new TimingWindowBounds(-10.0, 200.0), null, null, null, null, null
                }
            };
            var notes = new List<VsrgNoteEntry> { new(0, 0, NoteType.Hold, Ms(1000), Ms(2000)) };
            var session = new CustomRulesetSession(notes, rules, FourKeys());
            session.Press(0, Ms(1050));
            int before = session.GetCurrentSummary().Score;
            session.Release(0, Ms(1500));

            Assert.That(session.FinishCustom().BaseSummary.Score, Is.LessThanOrEqualTo(before));
        }

        [Test]
        public void AHoldHeldTooLongWithTimedReleaseEarnsNothingForItsRelease(
            [ValueSource(nameof(Kinds))] CustomAccuracyKind kind, [Range(0, 5)] int tier)
        {
            var rules = OwnRules(kind);
            rules.HoldMechanics = CustomRulesetPresets.VsrgTimedOd(8.0).HoldMechanics.Clone();
            rules.HoldMechanics.OverheldJudgement = tier;
            var notes = new List<VsrgNoteEntry> { new(0, 0, NoteType.Hold, Ms(1000), Ms(2000)) };
            var session = new CustomRulesetSession(notes, rules, FourKeys());
            session.Press(0, Ms(1000));
            var before = session.GetCustomSummary();
            var after = session.FinishCustom();

            Assert.Multiple(() =>
            {
                Assert.That(before.BaseSummary.Score, Is.EqualTo(500_000), "the press is half of the hold");
                Assert.That(after.TierCounts[tier], Is.EqualTo(tier == 0 ? 2 : 1), "it counts on the tier the ruleset names");
                Assert.That(after.BaseSummary.HoldDrops, Is.EqualTo(1));
                Assert.That(after.BaseSummary.Score, Is.LessThanOrEqualTo(500_000));
                Assert.That(after.BaseSummary.AccuracyE5, Is.LessThan(before.BaseSummary.AccuracyE5));
                Assert.That(after.BaseSummary.MaxCombo, Is.EqualTo(1));
            });
        }

        [Test]
        public void AReleaseThatNeverCameHasNoTimingError()
        {
            // Nobody presses the first hold, and the second is held to the end of time; neither result is on the last tier.
            var rules = OwnRules(CustomAccuracyKind.DiscretePoints);
            rules.HoldMechanics.DroppedJudgement = 4;
            rules.HoldMechanics.OverheldJudgement = 3;
            var notes = new List<VsrgNoteEntry>
            {
                new(0, 0, NoteType.Hold, Ms(1000), Ms(2000)),
                new(1, 1, NoteType.Hold, Ms(5000), Ms(6000))
            };
            var session = new CustomRulesetSession(notes, rules, FourKeys());
            session.Press(1, Ms(5010));

            var summary = session.FinishCustom();
            Assert.That((summary.TierCounts[3], summary.TierCounts[4]), Is.EqualTo((1, 1)));
            Assert.That((summary.BaseSummary.MeanErrorMs, summary.BaseSummary.UnstableRate), Is.EqualTo((10.0, 0.0)), "only the press has one");
        }

        [Test]
        public void APenaltyWorthLessThanNothingStillLowersTheScore()
        {
            var rules = OwnRules(CustomAccuracyKind.DiscretePoints);
            rules.Accuracy.PointsPerJudgement[4] = -0.5 * VsrgTimedOdRuleset.WeightMarvelous;
            rules.HitMechanics.GhostTapJudgement = 4;
            var notes = new List<VsrgNoteEntry> { new(0, 0, NoteType.Tap, Ms(1000), Ms(1000)) };
            var session = new CustomRulesetSession(notes, rules, FourKeys());
            session.Press(0, Ms(1000));
            session.Press(1, Ms(1500));

            Assert.That(session.GetCurrentSummary().Score, Is.EqualTo(500_000));
        }
    }
}
