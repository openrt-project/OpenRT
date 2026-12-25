using System;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>Under Rhythm Judge a hold ends the combo the first time it is let go early, and never again, in both modes.</summary>
    [TestFixture]
    public class DroppedHoldComboTests
    {
        private const long Ms = 10_000;
        private const byte KeyA = 10;
        private const byte KeyS = 11;

        private static long Ticks(double ms) => (long)Math.Round(ms * Ms);

        // ---- The keyboard. ----

        private static TickJudge Keyboard(params TickJudgeNote[] notes) =>
            new(notes, Array.Empty<TickJudgeTypingSection>(), RhythmJudgeRules.PressWindows(7, 1000), 1000)
            {
                RhythmJudge = new RhythmJudgeTickRules(7, RhythmJudgeRules.ReleaseWindows(7, 1000))
            };

        private static TickJudgeNote Held(double start, double end) => new(Ticks(start), Ticks(end), KeyA, IsHold: true);

        private static TickJudgeNote Tapped(double at) => new(Ticks(at), Ticks(at), KeyS, IsHold: false);

        private static void Down(TickJudge judge, double ms, byte key = KeyA) => judge.ProcessPress(Ticks(ms), key);

        private static void Up(TickJudge judge, double ms, byte key = KeyA) => judge.ProcessRelease(Ticks(ms), key);

        private static void Tap(TickJudge judge, double ms)
        {
            Down(judge, ms, KeyS);
            Up(judge, ms + 10, KeyS);
        }

        [Test]
        public void OnTheKeyboardASecondDropLeavesTheComboBuiltSinceTheFirst()
        {
            TickJudge judge = Keyboard(Tapped(500), Held(1000, 4000), Tapped(2000), Tapped(2200));
            Tap(judge, 500);
            Down(judge, 1000);
            Up(judge, 1500);
            Assert.That(judge.Combo, Is.Zero, "the first drop ends the combo at once");

            Tap(judge, 2000);
            Tap(judge, 2200);
            Down(judge, 2500);
            Up(judge, 2600);
            Assert.That(judge.Combo, Is.EqualTo(2));

            Down(judge, 3000);
            Up(judge, 4000);
            Assert.That((judge.CountBad, judge.Combo, judge.MaxCombo), Is.EqualTo((1L, 3L, 3L)));
        }

        [Test]
        public void OnTheKeyboardAMissedStartIsNoDropSoTheFirstDropAfterItEndsTheCombo()
        {
            TickJudge judge = Keyboard(Held(1000, 4000), Tapped(2000), Tapped(2200), Tapped(3000));
            Tap(judge, 2000);
            Tap(judge, 2200);
            Down(judge, 2500);
            Up(judge, 2600);
            Assert.That(judge.Combo, Is.Zero);

            Tap(judge, 3000);
            Down(judge, 3100);
            Up(judge, 3200);
            Assert.That(judge.Combo, Is.EqualTo(1));

            Down(judge, 3500);
            Up(judge, 4000);
            Assert.That((judge.CountBad, judge.Combo), Is.EqualTo((1L, 2L)));
        }

        [Test]
        public void OnTheKeyboardADropInAPauseCountsAsADrop()
        {
            TickJudge judge = Keyboard(Held(1000, 4000), Tapped(1800));
            Down(judge, 1000);
            Up(judge, 1500);
            Down(judge, 1600);
            judge.ProcessRelease(Ticks(1700), Ticks(1700), KeyA, isPaused: true, pausedAtJudgedTicks: Ticks(1700));
            Tap(judge, 1800);
            judge.AdvanceTo(Ticks(2000));

            Assert.That(judge.Combo, Is.EqualTo(1));
        }

        // ---- The lanes. ----

        private static IVsrgJudgeSession Lanes(params VsrgNoteEntry[] notes)
        {
            Assert.That(VsrgRulesetRegistry.TryGet(OrtrReplay.RulesetRhythmJudgeLanes, out IVsrgRuleset ruleset), Is.True);
            return ruleset.CreateSession(notes, new VsrgJudgeConfig(4));
        }

        private static VsrgNoteEntry Hold(int index, double start, double end) =>
            new(index, 0, NoteType.Hold, Ticks(start), Ticks(end));

        private static VsrgNoteEntry Note(int index, double at) => new(index, 1, NoteType.Tap, Ticks(at), Ticks(at));

        private static void Press(IVsrgJudgeSession session, double ms, byte column = 0) => session.Press(column, Ticks(ms));

        private static void Release(IVsrgJudgeSession session, double ms, byte column = 0) => session.Release(column, Ticks(ms));

        private static void Tap(IVsrgJudgeSession session, double ms)
        {
            Press(session, ms, 1);
            Release(session, ms + 10, 1);
        }

        [Test]
        public void InTheLanesASecondDropLeavesTheComboBuiltSinceTheFirst()
        {
            IVsrgJudgeSession session = Lanes(Note(0, 500), Hold(1, 1000, 4000), Note(2, 2000), Note(3, 2200));
            Tap(session, 500);
            Press(session, 1000);
            Release(session, 1500);
            Assert.That(session.GetCurrentSummary().Combo, Is.Zero, "the first drop ends the combo at once");

            Tap(session, 2000);
            Tap(session, 2200);
            Press(session, 2500);
            Release(session, 2600);
            Assert.That(session.GetCurrentSummary().Combo, Is.EqualTo(2));

            Press(session, 3000);
            Release(session, 4000);
            VsrgJudgeSummary summary = session.Finish();
            Assert.That((summary.Bad, summary.Combo, summary.MaxCombo, summary.HoldDrops), Is.EqualTo((1, 3, 3, 1)));
        }

        [Test]
        public void InTheLanesAMissedStartIsNoDropSoTheFirstDropAfterItEndsTheCombo()
        {
            IVsrgJudgeSession session = Lanes(Hold(0, 1000, 4000), Note(1, 2000), Note(2, 2200), Note(3, 3000));
            Tap(session, 2000);
            Tap(session, 2200);
            Press(session, 2500);
            Release(session, 2600);
            Assert.That(session.GetCurrentSummary().Combo, Is.Zero);

            Tap(session, 3000);
            Press(session, 3100);
            Release(session, 3200);
            Assert.That(session.GetCurrentSummary().Combo, Is.EqualTo(1));

            Press(session, 3500);
            Release(session, 4000);
            VsrgJudgeSummary summary = session.Finish();
            Assert.That((summary.Bad, summary.Combo), Is.EqualTo((1, 2)));
        }

        [Test]
        public void InTheLanesADropInAPauseCountsAsADrop()
        {
            IVsrgJudgeSession session = Lanes(Hold(0, 1000, 4000), Note(1, 1800));
            Press(session, 1000);
            Release(session, 1500);
            Press(session, 1600);
            session.Pause(Ticks(1700));
            Release(session, 1700);
            session.Resume(Ticks(1700));
            Tap(session, 1800);
            session.AdvanceTo(Ticks(2000));

            Assert.That(session.GetCurrentSummary().Combo, Is.EqualTo(1));
        }
    }
}
