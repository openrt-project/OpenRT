using System;
using System.Collections.Generic;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Input;
using OpenRT.Timing;

namespace OpenRT.Tests.Gameplay
{
    [TestFixture]
    public class VsrgPreparedNotesTests
    {
        // Answers the two queries drawing and the hold walk make, from arrays a test sets.
        private sealed class StateSession : IVsrgJudgeSession
        {
            public VsrgHoldVisualState[] Holds { get; }
            public bool[] Judged { get; }

            public StateSession(int count)
            {
                Holds = new VsrgHoldVisualState[count];
                Judged = new bool[count];
            }

            public VsrgHoldVisualState GetHoldState(int noteIndex) => Holds[noteIndex];
            public bool EverythingJudged(long chartTicks) => false;
            public bool IsNoteJudged(int noteIndex) => Judged[noteIndex];
            public VsrgPress Press(byte column, long chartTicks) => throw new NotSupportedException();
            public void Release(byte column, long chartTicks) => throw new NotSupportedException();
            public void AdvanceTo(long chartTicks) => throw new NotSupportedException();
            public void Pause(long chartTicks) => throw new NotSupportedException();
            public void Resume(long chartTicks) => throw new NotSupportedException();
            public VsrgJudgeSummary Finish() => throw new NotSupportedException();
            public VsrgJudgeSummary GetCurrentSummary() => throw new NotSupportedException();
        }

        private static long Ms(double ms) => InputTiming.MillisecondsToTicks(ms);

        // Scroll changes with negative, zero and large speeds, many of them at equal times.
        private static VsrgScrollCurve RandomCurve(Random rng)
        {
            if (rng.Next(5) == 0)
                return VsrgScrollCurve.Constant;

            var points = new List<ScrollVelocityPoint>();
            int count = rng.Next(1, 60);
            for (int i = 0; i < count; i++)
            {
                long at = Ms(rng.Next(-4, 80) * 250);
                double multiplier = rng.Next(6) switch
                {
                    0 => -1.0 - rng.NextDouble() * 3,
                    1 => 0.0,
                    2 => 8.0 * rng.NextDouble(),
                    _ => 0.25 + rng.NextDouble() * 2
                };
                points.Add(new ScrollVelocityPoint(at, multiplier));
            }
            return new VsrgScrollCurve(points);
        }

        private static List<HitNote> RandomNotes(Random rng, int count)
        {
            var notes = new List<HitNote>(count);
            string[] types = { "tap", "tap", "hold", "hold", "HOLD", "mine", "catch", "typing" };
            for (int i = 0; i < count; i++)
            {
                long start = Ms(rng.Next(0, 20000));
                string type = types[rng.Next(types.Length)];
                var note = new HitNote
                {
                    Column = (byte)rng.Next(5),
                    TypeString = type,
                    StartTime = TimeSpan.FromTicks(start)
                };
                if (string.Equals(type, "hold", StringComparison.OrdinalIgnoreCase))
                    note.EndTime = TimeSpan.FromTicks(start + Ms(rng.Next(-50, 3000)));
                notes.Add(note);
            }
            return notes;
        }

        private static VsrgPlayfieldLayout RandomLayout(Random rng) => VsrgPlayfieldLayout.Compute(
            1280,
            720,
            4,
            upscroll: rng.Next(2) == 0,
            scrollPixelsPerSecond: rng.Next(3) switch { 0 => 200.0, 1 => 900.0, _ => 6000.0 },
            receptorPosition: rng.Next(3) == 0 ? (float?)(0.05f + 0.9f * (float)rng.NextDouble()) : null);

        private static int Bits(float value) => BitConverter.SingleToInt32Bits(value);

        [Test]
        public void APreparedPositionIsTheFloatComputeNoteYGives()
        {
            double[] rates = { 1.0, 0.75, 1.5, 1.1, 0.0, -1.0, double.NaN };
            for (int seed = 0; seed < 60; seed++)
            {
                var rng = new Random(seed);
                var curve = RandomCurve(rng);
                var prepared = VsrgPreparedNotes.From(RandomNotes(rng, 60), curve);
                var layout = RandomLayout(rng);

                for (int frame = 0; frame < 20; frame++)
                {
                    long now = Ms(rng.Next(-2000, 24000)) + rng.Next(10000);
                    double rate = rates[rng.Next(rates.Length)];
                    double visualNow = prepared.VisualSecondsAt(now);

                    foreach (var note in prepared.Notes)
                    {
                        Assert.That(
                            Bits(layout.ProjectNoteY(note.StartVisualSeconds, visualNow, rate)),
                            Is.EqualTo(Bits(layout.ComputeNoteY(curve, note.StartTicks, now, rate))),
                            $"seed {seed} note {note.Index} start");
                        Assert.That(
                            Bits(layout.ProjectNoteY(note.EndVisualSeconds, visualNow, rate)),
                            Is.EqualTo(Bits(layout.ComputeNoteY(curve, note.EndTicks, now, rate))),
                            $"seed {seed} note {note.Index} end");
                    }
                }
            }
        }

        private readonly record struct Drawn(int Index, float NoteY, VsrgHoldBodyGeometry Hold);

        // The reference rule: every note's state and positions are worked out from the chart, then it is culled.
        private static List<Drawn> ExpectedDrawn(
            IReadOnlyList<HitNote> notes,
            VsrgScrollCurve curve,
            VsrgPlayfieldLayout layout,
            IVsrgJudgeSession session,
            long[] consumed,
            Dictionary<int, VsrgHoldOverride> overrides,
            HashSet<int> hidden,
            long now,
            double rate)
        {
            var drawn = new List<Drawn>();
            float noteH = layout.NoteHeight;
            float half = noteH * 0.5f;
            float margin = noteH * 3f;
            float height = layout.ViewportHeight;

            for (int i = 0; i < notes.Count; i++)
            {
                HitNote note = notes[i];
                if (note.Type == NoteType.Typing || note.Column >= layout.KeyCount || hidden.Contains(i))
                    continue;

                if (note.Type == NoteType.Hold)
                {
                    var state = overrides.TryGetValue(i, out var forced) ? forced.State : session.GetHoldState(i);
                    if (state == VsrgHoldVisualState.Completed)
                        continue;

                    long start = note.StartTime.Ticks;
                    long end = Math.Max(start, note.EffectiveEndTime.Ticks);
                    float headY = layout.ComputeNoteY(curve, start, now, rate);
                    float tailY = layout.ComputeNoteY(curve, end, now, rate);
                    float? brokenHeadY = null;
                    if (state == VsrgHoldVisualState.Dropped)
                    {
                        long eaten = overrides.TryGetValue(i, out var other) && other.ConsumedTicks is long ticks ? ticks : consumed[i];
                        if (eaten > start)
                            brokenHeadY = layout.ComputeNoteY(curve, eaten, now, rate);
                    }

                    var geometry = layout.ComputeHoldGeometry(headY, tailY, state, brokenHeadY);
                    if (!geometry.DrawBody && !geometry.DrawHead && !geometry.DrawTail)
                        continue;
                    float minY = MathF.Min(geometry.BodyTopY, MathF.Min(geometry.HeadY, geometry.TailY)) - half;
                    float maxY = MathF.Max(geometry.BodyBottomY, MathF.Max(geometry.HeadY, geometry.TailY)) + half;
                    if (maxY < -margin || minY > height + margin)
                        continue;
                    drawn.Add(new Drawn(i, headY, geometry));
                    continue;
                }

                if (session.IsNoteJudged(i))
                    continue;
                float y = layout.ComputeNoteY(curve, note.StartTime.Ticks, now, rate);
                if (y + half < -margin || y - half > height + margin)
                    continue;
                drawn.Add(new Drawn(i, y, default));
            }
            return drawn;
        }

        [Test]
        public void TheNotesPlacedAreTheNotesTheReferenceRuleDraws()
        {
            int drawnTotal = 0;
            int heldFromBeyondTheScreen = 0;
            for (int seed = 0; seed < 150; seed++)
            {
                var rng = new Random(seed);
                var curve = RandomCurve(rng);
                var notes = RandomNotes(rng, 80);
                var prepared = VsrgPreparedNotes.From(notes, curve);
                var layout = RandomLayout(rng);
                var session = new StateSession(notes.Count);
                var consumed = new long[notes.Count];
                var overrides = new Dictionary<int, VsrgHoldOverride>();
                var hidden = new HashSet<int>();

                for (int frame = 0; frame < 12; frame++)
                {
                    long now = Ms(rng.Next(-2000, 24000));
                    double rate = rng.Next(2) == 0 ? 1.0 : 1.5;
                    overrides.Clear();
                    hidden.Clear();
                    for (int i = 0; i < notes.Count; i++)
                    {
                        long start = notes[i].StartTime.Ticks;
                        session.Holds[i] = (VsrgHoldVisualState)rng.Next(5);
                        session.Judged[i] = rng.Next(4) == 0;
                        consumed[i] = start + (rng.Next(2) == 0 ? 0 : Ms(rng.Next(0, 2500)));
                        if (rng.Next(12) == 0)
                        {
                            overrides[i] = new VsrgHoldOverride(
                                (VsrgHoldVisualState)rng.Next(5), rng.Next(2) == 0 ? start + Ms(rng.Next(0, 2500)) : null);
                        }
                        if (rng.Next(15) == 0)
                            hidden.Add(i);
                    }

                    var placed = new List<Drawn>();
                    double visualNow = prepared.VisualSecondsAt(now);
                    foreach (var note in prepared.Notes)
                    {
                        if (!prepared.TryPlace(
                                in note, layout, visualNow, now, rate, session, consumed, overrides, hidden, lightTakenAgain: false, out var placement))
                            continue;
                        placed.Add(new Drawn(note.Index, placement.NoteY, placement.Hold));

                        if (note.Type == NoteType.Hold)
                        {
                            float head = layout.ComputeNoteY(curve, note.StartTicks, now, rate);
                            float tail = layout.ComputeNoteY(curve, note.EndTicks, now, rate);
                            if ((head < -200f && tail < -200f) || (head > 920f && tail > 920f))
                                heldFromBeyondTheScreen++;
                        }
                    }

                    var expected = ExpectedDrawn(notes, curve, layout, session, consumed, overrides, hidden, now, rate);
                    Assert.That(placed, Is.EqualTo(expected), $"seed {seed} frame {frame}");
                    drawnTotal += placed.Count;
                }
            }

            Assert.That(drawnTotal, Is.GreaterThan(1000));
            Assert.That(heldFromBeyondTheScreen, Is.GreaterThan(0), "a held body shows while its head and tail are off screen");
        }

        // The reference walk: every note of the chart, every tick.
        private static void WalkEveryNote(IReadOnlyList<HitNote> notes, IVsrgJudgeSession session, long now, long[] consumed)
        {
            for (int i = 0; i < notes.Count; i++)
            {
                if (notes[i].Type != NoteType.Hold) continue;
                var state = session.GetHoldState(i);
                if (state is VsrgHoldVisualState.Active or VsrgHoldVisualState.DroppedRelit)
                {
                    long start = notes[i].StartTime.Ticks;
                    long clamped = Math.Clamp(now, start, Math.Max(start, notes[i].EffectiveEndTime.Ticks));
                    if (clamped > consumed[i])
                        consumed[i] = clamped;
                }
            }
        }

        [Test]
        public void TheHoldWalkConsumesAsWalkingEveryNoteDoesThroughSeeksBothWays()
        {
            for (int seed = 0; seed < 40; seed++)
            {
                var rng = new Random(seed);
                var notes = RandomNotes(rng, 120);
                var prepared = VsrgPreparedNotes.From(notes, VsrgScrollCurve.Constant);
                var session = new StateSession(notes.Count);
                var walked = new long[notes.Count];
                var expected = new long[notes.Count];
                for (int i = 0; i < notes.Count; i++)
                    walked[i] = expected[i] = notes[i].StartTime.Ticks;

                long now = Ms(-1500);
                for (int tick = 0; tick < 200; tick++)
                {
                    now = rng.Next(20) == 0 ? Ms(rng.Next(-2000, 24000)) : now + Ms(rng.Next(0, 250)) + rng.Next(100);
                    for (int changed = 0; changed < 15; changed++)
                        session.Holds[rng.Next(notes.Count)] = (VsrgHoldVisualState)rng.Next(5);

                    prepared.AdvanceConsumed(session, now, walked);
                    WalkEveryNote(notes, session, now, expected);

                    Assert.That(walked, Is.EqualTo(expected), $"seed {seed} tick {tick}");
                }
            }
        }

        [Test]
        public void PlacingAndWalkingAllocateNothing()
        {
            var rng = new Random(3);
            var notes = RandomNotes(rng, 500);
            var prepared = VsrgPreparedNotes.From(notes, RandomCurve(rng));
            var layout = RandomLayout(rng);
            var session = new StateSession(notes.Count);
            var consumed = new long[notes.Count];
            for (int i = 0; i < notes.Count; i++)
                session.Holds[i] = VsrgHoldVisualState.Active;

            int Frame(long now)
            {
                int placed = 0;
                prepared.AdvanceConsumed(session, now, consumed);
                double visualNow = prepared.VisualSecondsAt(now);
                foreach (var note in prepared.Notes)
                {
                    if (prepared.TryPlace(in note, layout, visualNow, now, 1.0, session, consumed, null, null, lightTakenAgain: false, out _))
                        placed++;
                }
                return placed;
            }

            Frame(Ms(5000));
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++)
                Frame(Ms(5000 + i * 16));
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
        }
    }
}
