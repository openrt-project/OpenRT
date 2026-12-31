using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Scoring;
using OpenRT.Timing;

namespace OpenRT.Tests.Gameplay
{
    [TestFixture]
    public class VsrgSummaryCacheTests
    {
        public enum Judge
        {
            Continuous,
            TimedOd,
            CustomRequireHold,
            CustomSeparateRelease,
            CustomHeadOrDrop
        }

        private const int Keys = 4;

        private enum ActionKind { Advance, Press, Release, Pause, Resume }

        private readonly record struct PlayAction(ActionKind Kind, byte Column, long Ticks);

        private static long Ms(double ms) => InputTiming.MillisecondsToTicks(ms);

        private static CustomRulesetDefinition? CustomDefinition(Judge judge)
        {
            switch (judge)
            {
                case Judge.CustomRequireHold:
                    return CustomRulesetPresets.VsrgContinuous();
                case Judge.CustomSeparateRelease:
                    return CustomRulesetPresets.VsrgTimedOd();
                case Judge.CustomHeadOrDrop:
                    var definition = CustomRulesetPresets.VsrgContinuous();
                    definition.HitMechanics.GhostTapJudgement = 4;
                    definition.HoldMechanics = new CustomHoldMechanics
                    {
                        Kind = CustomHoldKind.HeadOrDropPenalty,
                        ReleaseGraceMs = 100.0,
                        DroppedJudgement = 5,
                        OverheldJudgement = 3
                    };
                    return definition;
                default:
                    return null;
            }
        }

        private static IVsrgJudgeSession CreateSession(Judge judge, IReadOnlyList<VsrgNoteEntry> notes, int ratePermille)
        {
            var config = new VsrgJudgeConfig(Keys, ratePermille: ratePermille);
            return judge switch
            {
                Judge.Continuous => new VsrgContinuousRuleset().CreateSession(notes, config),
                Judge.TimedOd => new VsrgTimedOdRuleset().CreateSession(notes, config),
                _ => new CustomRulesetSession(notes, CustomDefinition(judge)!, config)
            };
        }

        // A chart with taps, holds and mines, and a play of it that is often early, late, short or missing, with stray
        // presses and pauses.
        private static (List<VsrgNoteEntry> Notes, List<PlayAction> Actions) RandomPlay(int seed)
        {
            var rng = new Random(seed);
            var notes = new List<VsrgNoteEntry>();
            var inputs = new List<(double Ms, ActionKind Kind, byte Column)>();
            var columnFree = new double[Keys];
            double time = 500;
            for (int i = 0; i < 70; i++)
            {
                time += rng.Next(40, 320);
                byte column = (byte)rng.Next(Keys);
                double start = Math.Max(time, columnFree[column] + 60);
                int roll = rng.Next(10);
                NoteType type = roll < 5 ? NoteType.Tap : roll < 9 ? NoteType.Hold : NoteType.Mine;
                double end = type == NoteType.Hold ? start + rng.Next(150, 1200) : start;
                columnFree[column] = end;
                notes.Add(new VsrgNoteEntry(i, column, type, Ms(start), Ms(end)));

                if (rng.Next(8) == 0 || (type == NoteType.Mine && rng.Next(3) != 0))
                    continue;
                double press = start + rng.Next(-190, 190);
                double release = type == NoteType.Hold ? end + rng.Next(-400, 260) : press + rng.Next(20, 90);
                release = Math.Max(release, press + 5);
                inputs.Add((press, ActionKind.Press, column));
                inputs.Add((release, ActionKind.Release, column));
                if (type == NoteType.Hold && rng.Next(3) == 0)
                {
                    double again = release + rng.Next(5, 120);
                    inputs.Add((again, ActionKind.Press, column));
                    inputs.Add((again + rng.Next(20, 500), ActionKind.Release, column));
                }
            }

            for (int i = 0; i < 20; i++)
            {
                double at = rng.Next(0, (int)time);
                byte column = (byte)rng.Next(Keys);
                inputs.Add((at, ActionKind.Press, column));
                inputs.Add((at + rng.Next(10, 100), ActionKind.Release, column));
            }
            for (int i = 0; i < 3; i++)
            {
                double at = rng.Next(1000, (int)time);
                inputs.Add((at, ActionKind.Pause, 0));
                inputs.Add((at + rng.Next(20, 700), ActionKind.Resume, 0));
            }
            for (double at = 0; at < time + 2500; at += 150)
                inputs.Add((at, ActionKind.Advance, 0));

            var actions = inputs
                .OrderBy(a => a.Ms)
                .Select(a => new PlayAction(a.Kind, a.Column, Ms(a.Ms)))
                .ToList();
            return (notes, actions);
        }

        private static void Apply(IVsrgJudgeSession session, in PlayAction action)
        {
            switch (action.Kind)
            {
                case ActionKind.Advance: session.AdvanceTo(action.Ticks); break;
                case ActionKind.Press: session.Press(action.Column, action.Ticks); break;
                case ActionKind.Release: session.Release(action.Column, action.Ticks); break;
                case ActionKind.Pause: session.Pause(action.Ticks); break;
                case ActionKind.Resume: session.Resume(action.Ticks); break;
            }
        }

        // The timing statistics computed directly over every judgement, as two passes in event order.
        private static (double Mean, double UnstableRate) TimingOf(IReadOnlyList<long> errorTicks, int ratePermille)
        {
            if (errorTicks.Count == 0)
                return (0.0, 0.0);
            double divisor = 10.0 * ratePermille;
            double sum = 0.0;
            foreach (long error in errorTicks)
                sum += error / divisor;
            double mean = sum / errorTicks.Count;
            double squares = 0.0;
            foreach (long error in errorTicks)
            {
                double delta = (error / divisor) - mean;
                squares += delta * delta;
            }
            return (mean, Math.Sqrt(squares / errorTicks.Count) * 10.0);
        }

        private static (double Mean, double UnstableRate) ExpectedTiming(
            Judge judge, IVsrgJudgeSession session, VsrgJudgeSummary summary, int ratePermille)
        {
            if (session is CustomRulesetSession custom)
            {
                var definition = CustomDefinition(judge)!;
                int miss = definition.Judgements.Count - 1;
                bool missBreaks = definition.Judgements[miss].BreaksCombo;
                return TimingOf(
                    custom.GetCustomSummary().CustomEvents
                        .Where(e => !e.IsMineHit && !e.IsGhostTap && !e.IsRelease && e.HasTiming && !(e.TierIndex == miss && missBreaks))
                        .Select(e => e.ErrorTicks)
                        .ToList(),
                    ratePermille);
            }

            return TimingOf(
                summary.Events
                    .Where(e => !e.IsMineHit && e.Judgement is not (HitResult.Miss or HitResult.None))
                    .Select(e => e.ErrorTicks)
                    .ToList(),
                ratePermille);
        }

        private static long Bits(double value) => BitConverter.DoubleToInt64Bits(value);

        private static void AssertSameSummary(VsrgJudgeSummary actual, VsrgJudgeSummary expected, string at)
        {
            Assert.That(actual with { Events = expected.Events }, Is.EqualTo(expected), at);
            Assert.That(Bits(actual.MeanErrorMs), Is.EqualTo(Bits(expected.MeanErrorMs)), at);
            Assert.That(Bits(actual.UnstableRate), Is.EqualTo(Bits(expected.UnstableRate)), at);
            Assert.That(actual.Events.SequenceEqual(expected.Events), Is.True, at);
        }

        [Test]
        public void EverySummaryOfAPlayEqualsOneBuiltFromScratchAndStaysAsItWas(
            [Values] Judge judge,
            [Values(1000, 1500)] int ratePermille)
        {
            var (notes, actions) = RandomPlay(seed: 1100 + (int)judge + ratePermille);
            var live = CreateSession(judge, notes, ratePermille);
            var taken = new List<(VsrgJudgeSummary Summary, VsrgJudgeEvent[] Events)>();
            int changesWithoutAnEvent = 0;

            VsrgJudgeSummary previous = live.GetCurrentSummary();
            for (int step = 0; step < actions.Count; step++)
            {
                Apply(live, actions[step]);
                VsrgJudgeSummary summary = live.GetCurrentSummary();
                Assert.That(live.GetCurrentSummary(), Is.SameAs(summary));

                if (!ReferenceEquals(summary, previous) && summary.Events.Count == previous.Events.Count)
                    changesWithoutAnEvent++;
                previous = summary;

                // A session asked for its first summary has nothing kept, so it builds one from its state alone.
                if (step % 3 == 0 || step == actions.Count - 1)
                {
                    var fresh = CreateSession(judge, notes, ratePermille);
                    for (int i = 0; i <= step; i++)
                        Apply(fresh, actions[i]);
                    AssertSameSummary(summary, fresh.GetCurrentSummary(), $"step {step}");

                    var (mean, unstableRate) = ExpectedTiming(judge, live, summary, ratePermille);
                    Assert.That(Bits(summary.MeanErrorMs), Is.EqualTo(Bits(mean)), $"mean at step {step}");
                    Assert.That(Bits(summary.UnstableRate), Is.EqualTo(Bits(unstableRate)), $"unstable rate at step {step}");
                }

                taken.Add((summary, summary.Events.ToArray()));
            }

            live.Finish();

            foreach (var (summary, events) in taken)
            {
                Assert.That(summary.Events.Count, Is.EqualTo(events.Length));
                Assert.That(summary.Events.SequenceEqual(events), Is.True);
            }
            Assert.That(taken[^1].Events, Has.Length.GreaterThan(30), "the play judges enough to grow the event buffer");
            if (judge is Judge.TimedOd or Judge.CustomSeparateRelease)
                Assert.That(changesWithoutAnEvent, Is.GreaterThan(0), "the play lets a hold go early");
        }

        [Test]
        public void ASummaryNothingChangedSinceCostsNoAllocation([Values] Judge judge)
        {
            var (notes, actions) = RandomPlay(seed: 77);
            var session = CreateSession(judge, notes, 1000);
            foreach (var action in actions.Take(actions.Count / 2))
                Apply(session, action);

            VsrgJudgeSummary first = session.GetCurrentSummary();
            session.GetCurrentSummary();

            long before = GC.GetAllocatedBytesForCurrentThread();
            VsrgJudgeSummary last = first;
            for (int i = 0; i < 1000; i++)
                last = session.GetCurrentSummary();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(allocated, Is.Zero);
            Assert.That(last, Is.SameAs(first));
        }

        [Test]
        public void ACustomSummaryKeepsItsEventsAndOwnsItsTierCounts()
        {
            var (notes, actions) = RandomPlay(seed: 5);
            var session = (CustomRulesetSession)CreateSession(Judge.CustomHeadOrDrop, notes, 1000);
            foreach (var action in actions.Take(actions.Count / 2))
                Apply(session, action);

            var early = session.GetCustomSummary();
            var earlyEvents = early.CustomEvents.ToArray();
            int earlyFirstTier = early.TierCounts[0];
            early.TierCounts[0] = -1;
            Assert.That(session.GetCustomSummary().TierCounts[0], Is.EqualTo(earlyFirstTier));

            foreach (var action in actions.Skip(actions.Count / 2))
                Apply(session, action);

            Assert.That(early.CustomEvents.SequenceEqual(earlyEvents), Is.True);
            Assert.That(session.GetCustomSummary().CustomEvents.Count, Is.GreaterThan(earlyEvents.Length));
        }
    }
}
