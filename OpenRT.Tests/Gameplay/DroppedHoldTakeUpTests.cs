using System;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>Until when a dropped hold can be taken up under Rhythm Judge, in both modes.</summary>
    [TestFixture]
    public class DroppedHoldTakeUpTests
    {
        private const long Ms = 10_000;
        private const byte KeyA = 10;
        private const byte KeyS = 11;

        private static long Ticks(double ms) => (long)Math.Round(ms * Ms);

        // ---- The keyboard. ----

        private static TickJudge Keyboard(int level, int rate, params TickJudgeNote[] notes) =>
            new(notes, Array.Empty<TickJudgeTypingSection>(), PulseRules.PressWindows(level, rate), rate)
            {
                Pulse = new TickJudgePulse(level, PulseRules.ReleaseWindows(level, rate))
            };

        private static TickJudgeNote Held(double start, double end, byte key = KeyA) => new(Ticks(start), Ticks(end), key, IsHold: true);

        private static TickJudgeNote Tapped(double at, byte key = KeyA) => new(Ticks(at), Ticks(at), key, IsHold: false);

        // A hold from 1000 to 2000, pressed on time and let go at 1500.
        private static TickJudge KeyboardDropped(int level, int rate, params TickJudgeNote[] more)
        {
            var notes = new TickJudgeNote[more.Length + 1];
            notes[0] = Held(1000, 2000);
            more.CopyTo(notes, 1);
            TickJudge judge = Keyboard(level, rate, notes);
            judge.ProcessPress(Ticks(1000), KeyA);
            judge.ProcessRelease(Ticks(1500), KeyA);
            return judge;
        }

        // The last tick past the end is two thirds of the level's Bad release window at the speed, rounded down.
        [TestCase(7, 1000, 1_365_000L)]
        [TestCase(13, 1000, 1_365_000L)]
        [TestCase(1, 1000, 1_800_000L)]
        [TestCase(5, 1000, 1_719_792L)]
        [TestCase(7, 1500, 2_047_500L)]
        [TestCase(7, 1337, 1_825_004L)]
        [TestCase(1, 750, 1_350_000L)]
        public void OnTheKeyboardAHoldIsTakenUpUntilShortlyAfterItsEnd(int level, int rate, long last)
        {
            TickJudgePressOutcome onTheLast = KeyboardDropped(level, rate).ProcessPress(Ticks(2000) + last, KeyA);
            TickJudgePressOutcome oneLater = KeyboardDropped(level, rate).ProcessPress(Ticks(2000) + last + 1, KeyA);

            Assert.That(onTheLast.Status, Is.EqualTo(TickJudgePressStatus.ResumedHold));
            Assert.That(oneLater.Status, Is.EqualTo(TickJudgePressStatus.NoTarget));
        }

        // The tap at 2100 is hit early, so that only the hold is left for the presses that follow it.
        [TestCase(2099.9999, TickJudgePressStatus.ResumedHold)]
        [TestCase(2100, TickJudgePressStatus.NoTarget)]
        public void OnTheKeyboardAHoldIsNotTakenUpFromTheNextNoteOfItsKeyOn(double ms, TickJudgePressStatus expected)
        {
            TickJudge judge = KeyboardDropped(7, 1000, Tapped(2100), Tapped(2050, KeyS));
            Assert.That(judge.ProcessPress(Ticks(2000), KeyA).NoteIndex, Is.EqualTo(1));
            judge.ProcessRelease(Ticks(2010), KeyA);

            Assert.That(judge.ProcessPress(Ticks(ms), KeyA).Status, Is.EqualTo(expected));
        }

        // The tap at 1500 lies inside the hold and is hit early, so that only the hold is left for the press after it.
        [TestCase(1499.9999, TickJudgePressStatus.ResumedHold)]
        [TestCase(1500, TickJudgePressStatus.NoTarget)]
        public void OnTheKeyboardANoteInsideAHoldEndsTheTimeToTakeItUp(double ms, TickJudgePressStatus expected)
        {
            TickJudge judge = Keyboard(7, 1000, Held(1000, 2000), Tapped(1500));
            judge.ProcessPress(Ticks(1000), KeyA);
            judge.ProcessRelease(Ticks(1300), KeyA);
            Assert.That(judge.ProcessPress(Ticks(1450), KeyA).NoteIndex, Is.EqualTo(1));
            judge.ProcessRelease(Ticks(1460), KeyA);

            Assert.That(judge.ProcessPress(Ticks(ms), KeyA).Status, Is.EqualTo(expected));
        }

        [Test]
        public void OnTheKeyboardAReleaseAfterALateTakeUpIsBadAndAddsToTheCombo()
        {
            TickJudge judge = KeyboardDropped(7, 1000, Tapped(500, KeyS));
            judge.ProcessPress(Ticks(2100), KeyA);
            judge.ProcessRelease(Ticks(2120), KeyA);

            Assert.That((judge.CountBad, judge.CountMiss, judge.Combo), Is.EqualTo((1L, 1L, 1L)));
        }

        // ---- The lanes. ----

        private static IVsrgJudgeSession Lanes(int level, int rate, params VsrgNoteEntry[] notes)
        {
            Assert.That(VsrgRulesetRegistry.TryGet(OrtrReplay.RulesetPulseLanes, out IVsrgRuleset ruleset), Is.True);
            return ruleset.CreateSession(notes, new VsrgJudgeConfig(4, ratePermille: rate) { PulseLevel = level });
        }

        private static VsrgNoteEntry Hold(int index, double start, double end) =>
            new(index, 0, NoteType.Hold, Ticks(start), Ticks(end));

        private static VsrgNoteEntry Note(int index, double at, byte column = 0) =>
            new(index, column, NoteType.Tap, Ticks(at), Ticks(at));

        private static IVsrgJudgeSession LanesDropped(int level, int rate, params VsrgNoteEntry[] more)
        {
            var notes = new VsrgNoteEntry[more.Length + 1];
            notes[0] = Hold(0, 1000, 2000);
            more.CopyTo(notes, 1);
            IVsrgJudgeSession session = Lanes(level, rate, notes);
            session.Press(0, Ticks(1000));
            session.Release(0, Ticks(1500));
            return session;
        }

        [TestCase(7, 1000, 1_365_000L)]
        [TestCase(13, 1000, 1_365_000L)]
        [TestCase(1, 1000, 1_800_000L)]
        [TestCase(5, 1000, 1_719_792L)]
        [TestCase(7, 1500, 2_047_500L)]
        [TestCase(7, 1337, 1_825_004L)]
        [TestCase(1, 750, 1_350_000L)]
        public void InTheLanesAHoldIsTakenUpUntilShortlyAfterItsEnd(int level, int rate, long last)
        {
            IVsrgJudgeSession onTheLast = LanesDropped(level, rate);
            onTheLast.Press(0, Ticks(2000) + last);
            IVsrgJudgeSession oneLater = LanesDropped(level, rate);
            oneLater.Press(0, Ticks(2000) + last + 1);

            Assert.That(onTheLast.GetHoldState(0), Is.EqualTo(VsrgHoldVisualState.DroppedRelit));
            Assert.That(oneLater.GetHoldState(0), Is.EqualTo(VsrgHoldVisualState.Dropped));
        }

        [TestCase(2099.9999, VsrgHoldVisualState.DroppedRelit)]
        [TestCase(2100, VsrgHoldVisualState.Dropped)]
        public void InTheLanesAHoldIsNotTakenUpFromTheNextNoteOfItsColumnOn(double ms, VsrgHoldVisualState expected)
        {
            IVsrgJudgeSession session = LanesDropped(7, 1000, Note(1, 2100), Note(2, 2050, column: 1));
            session.Press(0, Ticks(2000));
            Assert.That(session.IsNoteJudged(1), Is.True);
            session.Release(0, Ticks(2010));
            session.Press(0, Ticks(ms));

            Assert.That(session.GetHoldState(0), Is.EqualTo(expected));
        }

        [TestCase(1499.9999, VsrgHoldVisualState.DroppedRelit)]
        [TestCase(1500, VsrgHoldVisualState.Dropped)]
        public void InTheLanesANoteInsideAHoldEndsTheTimeToTakeItUp(double ms, VsrgHoldVisualState expected)
        {
            IVsrgJudgeSession session = Lanes(7, 1000, Hold(0, 1000, 2000), Note(1, 1500));
            session.Press(0, Ticks(1000));
            session.Release(0, Ticks(1300));
            session.Press(0, Ticks(1450));
            Assert.That(session.IsNoteJudged(1), Is.True);
            session.Release(0, Ticks(1460));
            session.Press(0, Ticks(ms));

            Assert.That(session.GetHoldState(0), Is.EqualTo(expected));
        }

        [Test]
        public void InTheLanesAReleaseAfterALateTakeUpIsBadAndAddsToTheCombo()
        {
            IVsrgJudgeSession session = LanesDropped(7, 1000, Note(1, 500, column: 1));
            session.Press(0, Ticks(2100));
            session.Release(0, Ticks(2120));
            VsrgJudgeSummary summary = session.Finish();

            Assert.That((summary.Bad, summary.Miss, summary.Combo), Is.EqualTo((1, 1, 1)));
        }
    }
}
