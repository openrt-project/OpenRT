using System.Collections.Generic;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Scoring;
using OpenRT.Timing;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// A press that is itself judged a miss on the head of a long note, under rules that then judge the note no further:
    /// the note is shown held while the key is down, and what it scores and sounds like stays that of a miss.
    /// </summary>
    [TestFixture]
    public class MissedHeadHeldTests
    {
        public enum Rules
        {
            Continuous,
            OnlyRequireHold,
            HeadOrDropPenalty
        }

        private sealed class Heard : INoteSoundOutput
        {
            public List<int> Ids { get; } = new();

            public void Play(int soundId, float volume) => Ids.Add(soundId);
        }

        private static long Ms(double ms) => InputTiming.MillisecondsToTicks(ms);

        // One long note from 1000 to 2000 ms, under rules whose miss has a window of its own, up to 250 ms.
        private static IVsrgJudgeSession Session(Rules rules)
        {
            var notes = new List<VsrgNoteEntry> { new(0, 0, NoteType.Hold, Ms(1000), Ms(2000)) };
            var config = new VsrgJudgeConfig(keyCount: 4, ratePermille: 1000);
            if (rules == Rules.Continuous)
                return new VsrgContinuousRuleset().CreateSession(notes, config, TickJudgeWindows.FromMilliseconds(22, 45, 90, 135, 150, 250));

            var definition = CustomRulesetTests.MakeCustomDiscreteRuleset();
            definition.Judgements[3].TimingWindow = new TimingWindowBounds(-250.0, 250.0);
            definition.HitMechanics.GhostTapJudgement = null;
            definition.HoldMechanics = new CustomHoldMechanics
            {
                Kind = rules == Rules.OnlyRequireHold ? CustomHoldKind.OnlyRequireHold : CustomHoldKind.HeadOrDropPenalty,
                ReleaseGraceMs = 100.0,
                DroppedJudgement = 3,
                OverheldJudgement = 2
            };
            return new CustomRulesetSession(notes, definition, config);
        }

        [Test]
        public void TheNoteIsShownHeldOnlyWhileTheKeyIsDown([Values] Rules rules)
        {
            // What the same miss gives when the key is let go at once.
            var tapped = Session(rules);
            tapped.Press(0, Ms(800));
            tapped.Release(0, Ms(801));
            VsrgJudgeSummary expected = tapped.Finish();

            var session = Session(rules);
            VsrgPress press = session.Press(0, Ms(800));
            VsrgHoldVisualState pressed = session.GetHoldState(0);
            session.AdvanceTo(Ms(1500));
            VsrgHoldVisualState kept = session.GetHoldState(0);
            session.Release(0, Ms(1500));
            VsrgHoldVisualState letGo = session.GetHoldState(0);
            session.Press(0, Ms(1600));
            VsrgHoldVisualState takenAgain = session.GetHoldState(0);
            session.AdvanceTo(Ms(2300));
            VsrgHoldVisualState passed = session.GetHoldState(0);
            VsrgJudgeSummary summary = session.Finish();

            Assert.Multiple(() =>
            {
                Assert.That(pressed, Is.EqualTo(VsrgHoldVisualState.DroppedRelit), "the key is down");
                Assert.That(kept, Is.EqualTo(VsrgHoldVisualState.DroppedRelit), "the key stays down");
                Assert.That(letGo, Is.EqualTo(VsrgHoldVisualState.Dropped), "let go");
                Assert.That(takenAgain, Is.EqualTo(VsrgHoldVisualState.DroppedRelit), "pressed again");
                Assert.That(passed, Is.EqualTo(VsrgHoldVisualState.Dropped), "its end has passed");

                Assert.That(press, Is.EqualTo(VsrgPress.Note(0)));
                Assert.That((summary.Miss, summary.TotalJudged, summary.HoldDrops, summary.MaxCombo, summary.Events.Count),
                    Is.EqualTo((1, 1, 0, 0, 1)));
                Assert.That((summary.Score, summary.AccuracyE5), Is.EqualTo((expected.Score, expected.AccuracyE5)));
            });
        }

        [Test]
        public void ItsStartSoundsAndItsEndDoesNot([Values] Rules rules)
        {
            var chart = new BeatmapDifficulty { Name = "4K", Mode = GameMode.Vsrg, KeyCount = 4 };
            chart.Notes.Add(new HitNote
            {
                Column = 0,
                TypeString = "hold",
                StartTime = ChartTime.FromMilliseconds(1000),
                EndTime = ChartTime.FromMilliseconds(2000),
                Duration = ChartTime.FromMilliseconds(1000),
                Sound = new NoteSound(1, 1f, 2, 1f)
            });
            var sounds = new NoteSounds(chart, 4, 1000);
            var heard = new Heard();
            var session = Session(rules);

            sounds.Press(0, session.Press(0, Ms(800)), Ms(800), Ms(250), session, heard);
            foreach (double at in new[] { 1500.0, 2000.0, 2300.0 })
            {
                session.AdvanceTo(Ms(at));
                sounds.SettleHolds(session, heard, Ms(at));
            }

            Assert.That(heard.Ids, Is.EqualTo(new[] { 1 }));
        }
    }
}
