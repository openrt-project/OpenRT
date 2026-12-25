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
    /// Under Rhythm Judge a dropped hold misses its release as soon as a note of its lane or key after its end is hit, as in
    /// osu!lazer.
    /// </summary>
    [TestFixture]
    public class PassedHoldTests
    {
        private const long Ms = 10_000;
        private const byte KeyA = 10;
        private const byte KeyS = 11;

        private static long Ticks(double ms) => (long)Math.Round(ms * Ms);

        // One note: its start and end, and whether it lies on the second lane or key.
        private readonly record struct Note(double Start, double End, bool Other = false);

        private static Note Hold(double start, double end) => new(start, end);

        private static Note Tap(double at, bool other = false) => new(at, at, other);

        // The same play on the keyboard and in the lanes, with one way to drive and to read both.
        private sealed class Judge
        {
            private readonly TickJudge? keyboard;
            private readonly IVsrgJudgeSession? lanes;
            private readonly List<TickJudgeJudgment> judgments = new();

            public Judge(bool inLanes, params Note[] notes)
            {
                if (inLanes)
                {
                    Assert.That(VsrgRulesetRegistry.TryGet(OrtrReplay.RulesetRhythmJudgeLanes, out IVsrgRuleset ruleset), Is.True);
                    lanes = ruleset.CreateSession(notes.Select((n, index) => new VsrgNoteEntry(
                        index, (byte)(n.Other ? 1 : 0), n.End > n.Start ? NoteType.Hold : NoteType.Tap,
                        Ticks(n.Start), Ticks(n.End))).ToArray(), new VsrgJudgeConfig(4));
                }
                else
                {
                    keyboard = new TickJudge(
                        notes.Select(n => new TickJudgeNote(Ticks(n.Start), Ticks(n.End), n.Other ? KeyS : KeyA, n.End > n.Start)).ToArray(),
                        Array.Empty<TickJudgeTypingSection>(), RhythmJudgeRules.PressWindows(7, 1000), 1000, judgments.Add)
                    {
                        RhythmJudge = new RhythmJudgeTickRules(7, RhythmJudgeRules.ReleaseWindows(7, 1000))
                    };
                }
            }

            public void Down(double ms, bool other = false)
            {
                if (lanes != null) lanes.Press((byte)(other ? 1 : 0), Ticks(ms));
                else keyboard!.ProcessPress(Ticks(ms), other ? KeyS : KeyA);
            }

            public void Up(double ms, bool other = false)
            {
                if (lanes != null) lanes.Release((byte)(other ? 1 : 0), Ticks(ms));
                else keyboard!.ProcessRelease(Ticks(ms), other ? KeyS : KeyA);
            }

            public void Press(double ms, bool other = false)
            {
                Down(ms, other);
                Up(ms + 5, other);
            }

            public void AdvanceTo(long ticks)
            {
                if (lanes != null) lanes.AdvanceTo(ticks);
                else keyboard!.AdvanceTo(ticks);
            }

            public long Combo => lanes != null ? lanes.GetCurrentSummary().Combo : keyboard!.Combo;

            public long AccuracyE5 => lanes != null ? lanes.GetCurrentSummary().AccuracyE5 : keyboard!.AccuracyE5;

            // Every result in the order made: the note, its judgment and whether it is a release.
            public (int Note, HitResult Result, bool Release)[] Results => lanes != null
                ? lanes.GetCurrentSummary().Events.Select(e => (e.NoteIndex, e.Judgement, e.IsRelease)).ToArray()
                : judgments.Where(j => j.Result != HitResult.None).Select(j => (j.TargetIndex, j.Result, j.IsRelease)).ToArray();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HittingTheNextNoteEndsTheDroppedHoldAtOnce(bool inLanes)
        {
            var judge = new Judge(inLanes, Hold(1000, 2000), Tap(2100), Tap(2150, other: true), Tap(2190, other: true));
            judge.Down(1000);
            judge.Up(1500);
            judge.Down(2100);

            Assert.That(judge.Results, Is.EqualTo(new[]
            {
                (0, HitResult.Marvelous, false), (1, HitResult.Marvelous, false), (0, HitResult.Miss, true)
            }), "the hit counts first, then the hold's miss");
            Assert.That(judge.Combo, Is.Zero);

            judge.Up(2105);
            judge.Press(2150, other: true);
            judge.Press(2190, other: true);
            judge.AdvanceTo(Ticks(2500));

            Assert.That(judge.Combo, Is.EqualTo(2));
            Assert.That(judge.Results, Has.Length.EqualTo(5));
            Assert.That(judge.AccuracyE5, Is.EqualTo(4 * RhythmJudgeRules.FullPoints / 5));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AMissedNextNoteLeavesTheDroppedHoldToRunOut(bool inLanes)
        {
            var judge = new Judge(inLanes, Hold(1000, 2000), Tap(2050));
            judge.Down(1000);
            judge.Up(1500);
            judge.AdvanceTo(Ticks(2204.75));
            Assert.That(judge.Results, Is.EqualTo(new[] { (0, HitResult.Marvelous, false), (1, HitResult.Miss, false) }));

            judge.AdvanceTo(Ticks(2204.75) + 1);
            Assert.That(judge.Results.Last(), Is.EqualTo((0, HitResult.Miss, true)));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HittingALaterNoteAfterAMissedOneEndsTheDroppedHold(bool inLanes)
        {
            var judge = new Judge(inLanes, Hold(1000, 1900), Tap(2000), Tap(2050));
            judge.Down(1000);
            judge.Up(1500);
            judge.Down(2050);

            Assert.That(judge.Results, Is.EqualTo(new[]
            {
                (0, HitResult.Marvelous, false), (2, HitResult.Marvelous, false), (0, HitResult.Miss, true)
            }));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HittingANoteInsideTheHoldDoesNotEndIt(bool inLanes)
        {
            var judge = new Judge(inLanes, Hold(1000, 2000), Tap(1500));
            judge.Down(1000);
            judge.Up(1300);
            judge.Press(1500);

            Assert.That(judge.Results, Has.Length.EqualTo(2));
        }

        // The second hold's press is missed, so only its release is a hit, and that ends the dropped hold before it.
        [TestCase(false)]
        [TestCase(true)]
        public void HittingTheReleaseOfALaterHoldEndsTheDroppedHold(bool inLanes)
        {
            var judge = new Judge(inLanes, Hold(1000, 2000), Hold(2010, 2100));
            judge.Down(1000);
            judge.Up(1500);
            judge.Down(2140);
            Assert.That(judge.Results, Has.Length.EqualTo(2), "the first hold still waits");

            judge.Up(2150);
            Assert.That(judge.Results.Skip(2), Is.EqualTo(new[] { (1, HitResult.Bad, true), (0, HitResult.Miss, true) }));
        }

        // The press counts for the tap, so the short hold before it is missed only afterwards, and whole.
        [TestCase(false)]
        [TestCase(true)]
        public void AHoldMissedAfterALaterNoteWasHitIsMissedWhole(bool inLanes)
        {
            var judge = new Judge(inLanes, Hold(1000, 1050), Tap(1100));
            judge.Press(1090);
            judge.AdvanceTo(Ticks(1124.5) + 1);

            Assert.That(judge.Results, Is.EqualTo(new[]
            {
                (1, HitResult.Marvelous, false), (0, HitResult.Miss, false), (0, HitResult.Miss, true)
            }));
        }
    }
}
