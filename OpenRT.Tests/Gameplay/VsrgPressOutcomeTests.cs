using System.Collections.Generic;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Scoring;
using OpenRT.Timing;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>What every judging session says a press did, which decides what the press is heard as.</summary>
    [TestFixture]
    public class VsrgPressOutcomeTests
    {
        public enum Judge
        {
            Continuous,
            TimedOd,
            RhythmJudge,
            Custom,
            CustomGhostTaps
        }

        private static long Ms(double ms) => InputTiming.MillisecondsToTicks(ms);

        // A tap, a mine and a hold in the first lane, and a tap in the second.
        private static IVsrgJudgeSession Session(Judge judge)
        {
            var notes = new List<VsrgNoteEntry>
            {
                new(0, 0, NoteType.Tap, Ms(1000), Ms(1000)),
                new(1, 0, NoteType.Mine, Ms(3000), Ms(3000)),
                new(2, 0, NoteType.Hold, Ms(5000), Ms(7000)),
                new(3, 1, NoteType.Tap, Ms(8000), Ms(8000))
            };
            var config = new VsrgJudgeConfig(4);
            if (judge == Judge.Continuous) return new VsrgContinuousRuleset().CreateSession(notes, config);
            if (judge == Judge.TimedOd) return new VsrgTimedOdRuleset().CreateSession(notes, config);
            if (judge == Judge.RhythmJudge) return new VsrgRhythmJudgeRuleset().CreateSession(notes, config);

            var definition = CustomRulesetPresets.VsrgContinuous();
            if (judge == Judge.CustomGhostTaps) definition.HitMechanics.GhostTapJudgement = 4;
            return new CustomRulesetSession(notes, definition, config);
        }

        [Test]
        public void APressSaysWhetherItJudgedANote([Values] Judge judge)
        {
            IVsrgJudgeSession session = Session(judge);

            Assert.That(session.Press(0, Ms(100)), Is.EqualTo(VsrgPress.Nothing), "long before the first note");
            session.Release(0, Ms(120));
            Assert.That(session.Press(0, Ms(1000)), Is.EqualTo(VsrgPress.Note(0)));
            Assert.That(session.Press(0, Ms(1010)), Is.EqualTo(VsrgPress.Other), "the key is still down");
            session.Release(0, Ms(1020));

            Assert.That(session.Press(0, Ms(3000)), Is.EqualTo(VsrgPress.Other), "a mine is not nothing");
            session.Release(0, Ms(3020));
            Assert.That(session.Press(1, Ms(5000)), Is.EqualTo(VsrgPress.Nothing), "the hold is in another lane");
            session.Release(1, Ms(5005));

            Assert.That(session.Press(0, Ms(5010)), Is.EqualTo(VsrgPress.Note(2)));
            session.Pause(Ms(5500));
            session.Release(0, Ms(5500));
            Assert.That(session.Press(2, Ms(5500)), Is.EqualTo(VsrgPress.Other), "paused");
            session.Release(2, Ms(5500));
            session.Resume(Ms(5500));
            Assert.That(session.Press(0, Ms(5540)), Is.EqualTo(VsrgPress.Other), "the hold is taken up again");
            session.Release(0, Ms(7000));

            Assert.That(session.Press(9, Ms(7500)), Is.EqualTo(VsrgPress.Other), "no such lane");
            Assert.That(session.Press(1, Ms(8300)), Is.EqualTo(VsrgPress.Nothing), "the last note has passed");
            session.Release(1, Ms(8310));

            session.Finish();
            Assert.That(session.Press(1, Ms(9000)), Is.EqualTo(VsrgPress.Other), "the play is over");
        }

        [Test]
        public void TakingUpADroppedHoldIsNotAnEmptyPress([Values] Judge judge)
        {
            IVsrgJudgeSession session = Session(judge);

            Assert.That(session.Press(0, Ms(5000)), Is.EqualTo(VsrgPress.Note(2)));
            session.Release(0, Ms(5300));
            Assert.That(session.Press(0, Ms(5600)), Is.EqualTo(VsrgPress.Other));
        }
    }
}
