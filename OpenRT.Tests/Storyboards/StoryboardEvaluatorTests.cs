using System;
using System.Collections.Generic;
using NUnit.Framework;
using OpenRT.Formats;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay;
using OpenRT.Storyboards;

namespace OpenRT.Tests.Storyboards
{
    [TestFixture]
    public class StoryboardEvaluatorTests
    {
        private const long Sec = TimeSpan.TicksPerSecond;
        private const long Ms = TimeSpan.TicksPerMillisecond;

        [Test]
        public void AllSixteenEasesMatchSpecFormulasAndClamping()
        {
            double[] samples = { 0.0, 0.25, 0.5, 0.75, 1.0 };

            for (int id = 0; id <= 15; id++)
            {
                var ease = (OrtbEase)id;
                Assert.That(StoryboardEasing.Evaluate(ease, -0.5), Is.EqualTo(0.0), $"ease {ease} negative clamp");
                Assert.That(StoryboardEasing.Evaluate(ease, 0.0), Is.EqualTo(0.0), $"ease {ease} at 0");
                Assert.That(StoryboardEasing.Evaluate(ease, 1.0), Is.EqualTo(1.0), $"ease {ease} at 1");
                Assert.That(StoryboardEasing.Evaluate(ease, 1.5), Is.EqualTo(1.0), $"ease {ease} >1 clamp");
                Assert.That(StoryboardEasing.Evaluate(ease, double.NaN), Is.EqualTo(0.0), $"ease {ease} NaN clamp");
            }

            // IDs 0..8 match ApproachGeometry curves on [0, 1].
            ApproachEasing[] approachMap =
            {
                ApproachEasing.Linear, ApproachEasing.CubicIn, ApproachEasing.CubicOut, ApproachEasing.CubicInOut,
                ApproachEasing.ExpoIn, ApproachEasing.ExpoOut, ApproachEasing.ExpoInOut,
                ApproachEasing.BounceOut, ApproachEasing.BackOut
            };
            for (int id = 0; id <= 8; id++)
            {
                foreach (double p in samples)
                {
                    double expected = ApproachGeometry.Ease(approachMap[id], p * 1000.0, 1000, 0.0, null);
                    double actual = StoryboardEasing.Evaluate((OrtbEase)id, p);
                    Assert.That(actual, Is.EqualTo(expected).Within(1e-12), $"ease {(OrtbEase)id} at p={p}");
                }
            }

            // backOut overshoots 1.0 (peak 1.25 at p = 0.5).
            Assert.That(StoryboardEasing.Evaluate(OrtbEase.BackOut, 0.5), Is.EqualTo(1.25).Within(1e-12));

            // jump stays 0 until p >= 1.0.
            Assert.That(StoryboardEasing.Evaluate(OrtbEase.Jump, 0.0), Is.EqualTo(0.0));
            Assert.That(StoryboardEasing.Evaluate(OrtbEase.Jump, 0.5), Is.EqualTo(0.0));
            Assert.That(StoryboardEasing.Evaluate(OrtbEase.Jump, 0.999999), Is.EqualTo(0.0));
            Assert.That(StoryboardEasing.Evaluate(OrtbEase.Jump, 1.0), Is.EqualTo(1.0));

            // Sine and Quad curves (IDs 10..15).
            Assert.That(StoryboardEasing.Evaluate(OrtbEase.SineIn, 0.5), Is.EqualTo(1.0 - Math.Cos(Math.PI * 0.25)).Within(1e-12));
            Assert.That(StoryboardEasing.Evaluate(OrtbEase.SineOut, 0.5), Is.EqualTo(Math.Sin(Math.PI * 0.25)).Within(1e-12));
            Assert.That(StoryboardEasing.Evaluate(OrtbEase.SineInOut, 0.25), Is.EqualTo(-(Math.Cos(Math.PI * 0.25) - 1.0) * 0.5).Within(1e-12));
            Assert.That(StoryboardEasing.Evaluate(OrtbEase.SineInOut, 0.5), Is.EqualTo(0.5).Within(1e-12));
            Assert.That(StoryboardEasing.Evaluate(OrtbEase.QuadIn, 0.5), Is.EqualTo(0.25).Within(1e-12));
            Assert.That(StoryboardEasing.Evaluate(OrtbEase.QuadOut, 0.5), Is.EqualTo(0.75).Within(1e-12));
            Assert.That(StoryboardEasing.Evaluate(OrtbEase.QuadInOut, 0.25), Is.EqualTo(0.125).Within(1e-12));
            Assert.That(StoryboardEasing.Evaluate(OrtbEase.QuadInOut, 0.75), Is.EqualTo(0.875).Within(1e-12));

            // Unknown IDs 16..255 fall back to linear.
            foreach (byte unknownId in new byte[] { 16, 42, 128, 255 })
            {
                Assert.That(StoryboardEasing.Evaluate(unknownId, 0.3), Is.EqualTo(0.3).Within(1e-12));
                Assert.That(StoryboardEasing.Evaluate(unknownId, -2.0), Is.EqualTo(0.0));
                Assert.That(StoryboardEasing.Evaluate(unknownId, 3.0), Is.EqualTo(1.0));
            }
        }

        [Test]
        public void SetTracksMergeWildcardsInterruptMidEaseAndRespectEqualStartTiebreak()
        {
            var sb = new OrtbStoryboard
            {
                Tracks = new List<OrtbTrack>
                {
                    // Wildcard key scale: instant jump to 2.0 at 1s.
                    new()
                    {
                        Target = new OrtbTargetRef(OrtbTargetKind.Key),
                        Channel = OrtbChannel.Scale,
                        Keyframes = new List<OrtbKeyframe>
                        {
                            new(1 * Sec, 0, 2000)
                        }
                    },
                    // Specific key 5 at the exact same start time (1s) appears later in the file -> wins over wildcard.
                    new()
                    {
                        Target = new OrtbTargetRef(OrtbTargetKind.Key, 5),
                        Channel = OrtbChannel.Scale,
                        Keyframes = new List<OrtbKeyframe>
                        {
                            new(1 * Sec, 0, 3000)
                        }
                    },
                    // Playfield X: eases 0 -> 100 over [0, 2s] with backOut, then interrupted at 1s (overshoot = 125px) to 25 over [1s, 2s] linear.
                    new()
                    {
                        Target = new OrtbTargetRef(OrtbTargetKind.Playfield),
                        Channel = OrtbChannel.X,
                        Keyframes = new List<OrtbKeyframe>
                        {
                            new(0, 2 * Sec, 100_000, OrtbEase.BackOut),
                            new(1 * Sec, 1 * Sec, 25_000, OrtbEase.Linear)
                        }
                    },
                    // Equal start time: instant jump to 0 at 3s followed by linear ease to 1.0 over [3s, 4s].
                    new()
                    {
                        Target = new OrtbTargetRef(OrtbTargetKind.Hud),
                        Channel = OrtbChannel.Alpha,
                        Keyframes = new List<OrtbKeyframe>
                        {
                            new(3 * Sec, 0, 0),
                            new(3 * Sec, 1 * Sec, 1000, OrtbEase.Linear)
                        }
                    }
                }
            };

            var eval = new StoryboardEvaluator(sb);
            var state = eval.CreateFrameState();

            // Before 1s: keys remain at default scale 1.0; playfield X at 0.5s is halfway to 1s (p=0.25 of backOut).
            eval.Evaluate(500 * Ms, null, state);
            Assert.That(state.Keys[0].Scale, Is.EqualTo(1f).Within(1e-5f));
            Assert.That(state.Keys[5].Scale, Is.EqualTo(1f).Within(1e-5f));
            double expectedXAt05 = 100.0 * StoryboardEasing.Evaluate(OrtbEase.BackOut, 0.25);
            Assert.That(state.Playfield.X, Is.EqualTo((float)expectedXAt05).Within(1e-4f));

            // At 1s: key 5 jumps to 3.0 (file-order tiebreak), other keys jump to 2.0; playfield X starts interrupted ease from 125.0.
            eval.Evaluate(1 * Sec, null, state);
            Assert.That(state.Keys[0].Scale, Is.EqualTo(2f).Within(1e-5f));
            Assert.That(state.Keys[5].Scale, Is.EqualTo(3f).Within(1e-5f));
            Assert.That(state.Keys[40].Scale, Is.EqualTo(2f).Within(1e-5f));
            Assert.That(state.Playfield.X, Is.EqualTo(125f).Within(1e-4f));

            // At 1.5s: halfway from 125.0 to 25.0 -> 75.0.
            eval.Evaluate(1500 * Ms, null, state);
            Assert.That(state.Playfield.X, Is.EqualTo(75f).Within(1e-4f));

            // HUD alpha equal-start: 1.0 before 3s, 0.0 at 3s, 0.5 at 3.5s, 1.0 at 4s.
            eval.Evaluate(2999 * Ms, null, state);
            Assert.That(state.Hud.Alpha, Is.EqualTo(1f).Within(1e-5f));
            eval.Evaluate(3 * Sec, null, state);
            Assert.That(state.Hud.Alpha, Is.EqualTo(0f).Within(1e-5f));
            eval.Evaluate(3500 * Ms, null, state);
            Assert.That(state.Hud.Alpha, Is.EqualTo(0.5f).Within(1e-5f));
            eval.Evaluate(4 * Sec, null, state);
            Assert.That(state.Hud.Alpha, Is.EqualTo(1f).Within(1e-5f));
        }

        [Test]
        public void ColorSetTracksSupportFadeFromBaseColorNullClearAndTint()
        {
            var sb = new OrtbStoryboard
            {
                Objects = new List<OrtbObject>
                {
                    new() { Kind = OrtbObjectKind.Shape, StartTicks = 1 * Sec, EndTicks = 3 * Sec, Width = 100, Height = 100 }
                },
                Tracks = new List<OrtbTrack>
                {
                    // Key 3 fill: fade from "no override" to red (0xFF000080) over [0, 2s],
                    // interrupted at 1s to blue (0x0000FFFF) over [1s, 2s], then cleared with null at 3s.
                    new()
                    {
                        Target = new OrtbTargetRef(OrtbTargetKind.Key, 3),
                        Channel = OrtbChannel.Fill,
                        Keyframes = new List<OrtbKeyframe>
                        {
                            new(0, 2 * Sec, 0xFF000080, OrtbEase.Linear),
                            new(1 * Sec, 1 * Sec, 0x0000FFFF, OrtbEase.Linear),
                            new(3 * Sec, 0, null)
                        }
                    },
                    // Object 0 color: fade from white default tint to magenta (0xFF00FFFF) over [0, 1s] (before Visible start at 1s).
                    new()
                    {
                        Target = new OrtbTargetRef(OrtbTargetKind.Object, 0),
                        Channel = OrtbChannel.Color,
                        Keyframes = new List<OrtbKeyframe>
                        {
                            new(0, 1 * Sec, 0xFF00FFFF, OrtbEase.Linear)
                        }
                    }
                }
            };

            var eval = new StoryboardEvaluator(sb);
            var state = eval.CreateFrameState();
            var skinBase = new Colour4(0, 200, 100, 128); // R=0, G=200/255, B=100/255, A=128/255

            // Before 0: no override -> exact skinBase; object tint is white and not visible.
            eval.Evaluate(-100 * Ms, null, state);
            Assert.That(state.Keys[3].Fill.Active, Is.False);
            Assert.That(state.Keys[3].Fill.ResolveOverride(skinBase), Is.EqualTo(skinBase));
            Assert.That(state.Objects[0].Visible, Is.False);
            Assert.That(state.Objects[0].Color.ResolveTint(), Is.EqualTo(Colour4.White));

            // At 0.5s (p=0.25 of fade from skinBase to 0xFF000080):
            // RGB = 0.75 * (0,200,100) + 0.25 * (255,0,0) = (63.75, 150, 75);
            // Alpha multiplier = (0.75*255 + 0.25*128)/255 = 223.25/255 -> multiplied by skinBase.A.
            eval.Evaluate(500 * Ms, null, state);
            Assert.That(state.Keys[3].Fill.Active, Is.True);
            Colour4 resolved05 = state.Keys[3].Fill.ResolveOverride(skinBase);
            Assert.That(resolved05.R, Is.EqualTo(63.75f / 255f).Within(1e-4f));
            Assert.That(resolved05.G, Is.EqualTo(150f / 255f).Within(1e-4f));
            Assert.That(resolved05.B, Is.EqualTo(75f / 255f).Within(1e-4f));
            Assert.That(resolved05.A, Is.EqualTo(skinBase.A * (223.25f / 255f)).Within(1e-4f));

            // Object 0 still updates its color outside [start, end] (0.5s < 1s): halfway from white to magenta = (1, 0.5, 1, 1).
            Assert.That(state.Objects[0].Visible, Is.False);
            Colour4 objTint05 = state.Objects[0].Color.ResolveTint();
            Assert.That(objTint05.R, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(objTint05.G, Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(objTint05.B, Is.EqualTo(1f).Within(1e-4f));

            // At 1.5s: halfway from interrupted 1s state (0.5*base + 0.5*red0x80) to blue (0,0,255,255).
            eval.Evaluate(1500 * Ms, null, state);
            Assert.That(state.Objects[0].Visible, Is.True);
            Colour4 resolved15 = state.Keys[3].Fill.ResolveOverride(skinBase);
            // Expected RGB: 0.25*(0,200,100) + 0.25*(255,0,0) + 0.5*(0,0,255) = (63.75, 50, 152.5).
            Assert.That(resolved15.R, Is.EqualTo(63.75f / 255f).Within(1e-4f));
            Assert.That(resolved15.G, Is.EqualTo(50f / 255f).Within(1e-4f));
            Assert.That(resolved15.B, Is.EqualTo(152.5f / 255f).Within(1e-4f));

            // At 3s: null clear restores "no override" (Active == false).
            eval.Evaluate(3 * Sec, null, state);
            Assert.That(state.Keys[3].Fill.Active, Is.False);
            Assert.That(state.Keys[3].Fill.ResolveOverride(skinBase), Is.EqualTo(skinBase));
            Assert.That(state.Objects[0].Visible, Is.True);

            // After 3s: object is no longer visible.
            eval.Evaluate(3 * Sec + 1, null, state);
            Assert.That(state.Objects[0].Visible, Is.False);
        }

        [Test]
        public void AddTracksSumPulsesCompletedPrefixAndOverlappingLongSpans()
        {
            var addKeyframes = new List<OrtbKeyframe>
            {
                // Long span [0, 10s]: adds +100px linearly across the whole range.
                new(0, 10 * Sec, 100_000, OrtbEase.Linear),
                // Zero-duration instant add at 2s: +50px permanently from 2s on.
                new(2 * Sec, 0, 50_000)
            };

            // 50 short 100ms pulses (+20px up over 50ms, -20px back down over 50ms) at 200ms intervals.
            for (int i = 0; i < 50; i++)
            {
                long start = i * 200 * Ms;
                addKeyframes.Add(new OrtbKeyframe(start, 50 * Ms, 20_000, OrtbEase.Linear));
                addKeyframes.Add(new OrtbKeyframe(start + 50 * Ms, 50 * Ms, -20_000, OrtbEase.Linear));
            }

            var sb = new OrtbStoryboard
            {
                Tracks = new List<OrtbTrack>
                {
                    new()
                    {
                        Target = new OrtbTargetRef(OrtbTargetKind.Playfield),
                        Channel = OrtbChannel.X,
                        Mode = OrtbTrackMode.Add,
                        Keyframes = addKeyframes
                    },
                    // Separate add track on the same channel adds +10px over [1s, 2s].
                    new()
                    {
                        Target = new OrtbTargetRef(OrtbTargetKind.Playfield),
                        Channel = OrtbChannel.X,
                        Mode = OrtbTrackMode.Add,
                        Keyframes = new List<OrtbKeyframe>
                        {
                            new(1 * Sec, 1 * Sec, 10_000, OrtbEase.Linear)
                        }
                    }
                }
            };

            var eval = new StoryboardEvaluator(sb);
            var state = eval.CreateFrameState();

            // At t = 25ms (halfway up pulse 0): long = 0.25px, pulse0 = +10px -> 10.25px.
            eval.Evaluate(25 * Ms, null, state);
            Assert.That(state.Playfield.X, Is.EqualTo(10.25f).Within(1e-4f));

            // At t = 50ms (peak of pulse 0): long = 0.5px, pulse0 = +20px -> 20.5px.
            eval.Evaluate(50 * Ms, null, state);
            Assert.That(state.Playfield.X, Is.EqualTo(20.5f).Within(1e-4f));

            // At t = 150ms (pulse 0 finished, pulse 1 not started): long = 1.5px, pulses = 0 -> 1.5px.
            eval.Evaluate(150 * Ms, null, state);
            Assert.That(state.Playfield.X, Is.EqualTo(1.5f).Within(1e-4f));

            // At t = 1.5s: long = 15px, track2 = 5px, pulse 7 is at 1.4s..1.5s (finished -> 0), instant add at 2s not started -> 20px.
            eval.Evaluate(1500 * Ms, null, state);
            Assert.That(state.Playfield.X, Is.EqualTo(20f).Within(1e-4f));

            // At t = 2s: long = 20px, track2 = 10px, instant add = +50px, pulse 10 starts at 2s (p=0 -> 0) -> 80px.
            eval.Evaluate(2 * Sec, null, state);
            Assert.That(state.Playfield.X, Is.EqualTo(80f).Within(1e-4f));

            // At t = 2.05s: long = 20.5px, track2 = 10px, instant = 50px, pulse 10 at peak = +20px -> 100.5px.
            eval.Evaluate(2050 * Ms, null, state);
            Assert.That(state.Playfield.X, Is.EqualTo(100.5f).Within(1e-4f));

            // At t = 12s (everything completed): long = 100px, track2 = 10px, instant = 50px, all 50 pulses net 0 -> 160px.
            eval.Evaluate(12 * Sec, null, state);
            Assert.That(state.Playfield.X, Is.EqualTo(160f).Within(1e-4f));
        }

        [Test]
        public void ReactionsCoverAllSevenTriggersFiltersEventKeyAndEnvelopePhases()
        {
            var sb = new OrtbStoryboard
            {
                Reactions = new List<OrtbReaction>
                {
                    // 0: note trigger -> event-key (-1) ring scale, filtered to Tap notes on keys [10, 12] in [1s, 5s).
                    new()
                    {
                        Trigger = OrtbTrigger.Note,
                        Keys = new List<byte> { 10, 12 },
                        NoteTypes = new List<OrtmNoteKind> { OrtmNoteKind.Tap },
                        FromTicks = 1 * Sec,
                        UntilTicks = 5 * Sec,
                        Effects = new List<OrtbEffect>
                        {
                            new()
                            {
                                Target = new OrtbTargetRef(OrtbTargetKind.Ring, -1),
                                Channel = OrtbChannel.Scale,
                                Amount = 500,
                                AttackTicks = 100 * Ms,
                                HoldTicks = 100 * Ms,
                                ReleaseTicks = 200 * Ms,
                                Ease = OrtbEase.Linear
                            }
                        }
                    },
                    // 1: hit trigger -> event-key (-1) key scale, filtered to Marvelous(0) and Perfect(1).
                    new()
                    {
                        Trigger = OrtbTrigger.Hit,
                        Judgments = new List<byte> { 0, 1 },
                        Effects = new List<OrtbEffect>
                        {
                            new()
                            {
                                Target = new OrtbTargetRef(OrtbTargetKind.Key, -1),
                                Channel = OrtbChannel.Scale,
                                Amount = 200,
                                ReleaseTicks = 200 * Ms,
                                Ease = OrtbEase.Linear
                            }
                        }
                    },
                    // 2: miss trigger -> camera X shake.
                    new()
                    {
                        Trigger = OrtbTrigger.Miss,
                        Effects = new List<OrtbEffect>
                        {
                            new() { Target = new OrtbTargetRef(OrtbTargetKind.Camera), Channel = OrtbChannel.X, Amount = -10_000, HoldTicks = 100 * Ms }
                        }
                    },
                    // 3: press trigger -> event-key (-1) note Y.
                    new()
                    {
                        Trigger = OrtbTrigger.Press,
                        Effects = new List<OrtbEffect>
                        {
                            new() { Target = new OrtbTargetRef(OrtbTargetKind.Note, -1), Channel = OrtbChannel.Y, Amount = 4_000, HoldTicks = 100 * Ms }
                        }
                    },
                    // 4: release trigger -> playfield Y.
                    new()
                    {
                        Trigger = OrtbTrigger.Release,
                        Effects = new List<OrtbEffect>
                        {
                            new() { Target = new OrtbTargetRef(OrtbTargetKind.Playfield), Channel = OrtbChannel.Y, Amount = 6_000, HoldTicks = 100 * Ms }
                        }
                    },
                    // 5: sectionStart trigger -> wildcard typing alpha.
                    new()
                    {
                        Trigger = OrtbTrigger.SectionStart,
                        Effects = new List<OrtbEffect>
                        {
                            new() { Target = new OrtbTargetRef(OrtbTargetKind.Typing), Channel = OrtbChannel.X, Amount = 12_000, HoldTicks = 100 * Ms }
                        }
                    },
                    // 6: sectionEnd trigger -> background dim.
                    new()
                    {
                        Trigger = OrtbTrigger.SectionEnd,
                        Effects = new List<OrtbEffect>
                        {
                            new() { Target = new OrtbTargetRef(OrtbTargetKind.Background), Channel = OrtbChannel.Dim, Amount = 400, HoldTicks = 100 * Ms }
                        }
                    }
                }
            };

            var notes = new[]
            {
                new OrtmNote(1 * Sec, 12, OrtmNoteKind.Tap),   // matches note reaction (from inclusive)
                new OrtmNote(2 * Sec, 12, OrtmNoteKind.Hold),  // excluded by NoteTypes filter
                new OrtmNote(3 * Sec, 15, OrtmNoteKind.Tap),   // excluded by Keys filter
                new OrtmNote(5 * Sec, 10, OrtmNoteKind.Tap)    // excluded by UntilTicks (exclusive)
            };
            var sections = new[] { new OrtmTypingSection(6 * Sec, 1 * Sec, "abc") };
            var log = StoryboardInputLog.FromChart(notes, sections);

            log.RecordHit(1500 * Ms, 7, OrtmNoteKind.Tap, judgmentId: 1);  // Perfect -> matches
            log.RecordHit(1500 * Ms, 8, OrtmNoteKind.Tap, judgmentId: 3);  // Good -> excluded
            log.RecordMiss(2500 * Ms, 9, OrtmNoteKind.Tap, judgmentId: 5);
            log.RecordPress(3500 * Ms, 4);
            log.RecordRelease(4500 * Ms, 4);

            var eval = new StoryboardEvaluator(sb, typingSectionCount: 2);
            var state = eval.CreateFrameState();

            // Note at 1s: attack [1.0, 1.1), hold [1.1, 1.2), release [1.2, 1.4).
            eval.Evaluate(1050 * Ms, log, state); // halfway attack -> +0.25 -> 1.25
            Assert.That(state.Rings[12].Scale, Is.EqualTo(1.25f).Within(1e-4f));
            Assert.That(state.Rings[10].Scale, Is.EqualTo(1f).Within(1e-4f));

            eval.Evaluate(1150 * Ms, log, state); // hold -> +0.5 -> 1.5
            Assert.That(state.Rings[12].Scale, Is.EqualTo(1.5f).Within(1e-4f));

            eval.Evaluate(1300 * Ms, log, state); // halfway release -> +0.25 -> 1.25
            Assert.That(state.Rings[12].Scale, Is.EqualTo(1.25f).Within(1e-4f));

            eval.Evaluate(1400 * Ms, log, state); // ended -> 1.0
            Assert.That(state.Rings[12].Scale, Is.EqualTo(1f).Within(1e-4f));

            // Excluded notes (Hold at 2s, key 15 at 3s, until=5s at 5s) must not fire.
            eval.Evaluate(2150 * Ms, log, state);
            Assert.That(state.Rings[12].Scale, Is.EqualTo(1f).Within(1e-4f));
            eval.Evaluate(3150 * Ms, log, state);
            Assert.That(state.Rings[15].Scale, Is.EqualTo(1f).Within(1e-4f));
            eval.Evaluate(5150 * Ms, log, state);
            Assert.That(state.Rings[10].Scale, Is.EqualTo(1f).Within(1e-4f));

            // Hit at 1.5s: key 7 (Perfect) pulses, key 8 (Good) does not.
            eval.Evaluate(1600 * Ms, log, state);
            Assert.That(state.Keys[7].Scale, Is.EqualTo(1.1f).Within(1e-4f));
            Assert.That(state.Keys[8].Scale, Is.EqualTo(1f).Within(1e-4f));

            // Miss, Press, Release, SectionStart, SectionEnd.
            eval.Evaluate(2550 * Ms, log, state);
            Assert.That(state.Camera.X, Is.EqualTo(-10f).Within(1e-4f));
            eval.Evaluate(3550 * Ms, log, state);
            Assert.That(state.Notes[4].Y, Is.EqualTo(4f).Within(1e-4f));
            eval.Evaluate(4550 * Ms, log, state);
            Assert.That(state.Playfield.Y, Is.EqualTo(6f).Within(1e-4f));
            eval.Evaluate(6050 * Ms, log, state);
            Assert.That(state.TypingSections[0].X, Is.EqualTo(12f).Within(1e-4f));
            Assert.That(state.TypingSections[1].X, Is.EqualTo(12f).Within(1e-4f));
            eval.Evaluate(7050 * Ms, log, state);
            Assert.That(state.Background.Dim, Is.EqualTo(0.4f).Within(1e-4f));
        }

        [Test]
        public void OverlappingReactionEnvelopesSumNumericallyAndComposeAffineColorBlends()
        {
            var sb = new OrtbStoryboard
            {
                Reactions = new List<OrtbReaction>
                {
                    new()
                    {
                        Trigger = OrtbTrigger.Hit,
                        Effects = new List<OrtbEffect>
                        {
                            new()
                            {
                                Target = new OrtbTargetRef(OrtbTargetKind.Key, -1),
                                Channel = OrtbChannel.Scale,
                                Amount = 200,
                                ReleaseTicks = 200 * Ms,
                                Ease = OrtbEase.Linear
                            },
                            new()
                            {
                                Target = new OrtbTargetRef(OrtbTargetKind.Key, -1),
                                Channel = OrtbChannel.Fill,
                                Amount = 0xFF0000FF,
                                ReleaseTicks = 200 * Ms,
                                Ease = OrtbEase.Linear
                            }
                        }
                    }
                }
            };

            var log = new StoryboardInputLog();
            log.RecordHit(1000 * Ms, 2, OrtmNoteKind.Tap, 0);
            log.RecordHit(1000 * Ms, 2, OrtmNoteKind.Tap, 0);

            var eval = new StoryboardEvaluator(sb);
            var state = eval.CreateFrameState();
            var baseBlue = new Colour4(0, 0, 255, 255);

            // At 1100ms, both hits have envelope 0.5:
            // Numeric scale = 1.0 + 0.2*0.5 + 0.2*0.5 = 1.2.
            // Affine color blend: hit1 -> 0.5*base + 0.5*red; hit2 -> 0.5*(hit1) + 0.5*red = 0.25*base + 0.75*red.
            eval.Evaluate(1100 * Ms, log, state);
            Assert.That(state.Keys[2].Scale, Is.EqualTo(1.2f).Within(1e-5f));
            Assert.That(state.Keys[2].Fill.Active, Is.True);
            Colour4 blended = state.Keys[2].Fill.ResolveOverride(baseBlue);
            Assert.That(blended.R, Is.EqualTo(0.75f).Within(1e-4f));
            Assert.That(blended.G, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(blended.B, Is.EqualTo(0.25f).Within(1e-4f));
            Assert.That(blended.A, Is.EqualTo(1f).Within(1e-4f));
        }

        [Test]
        public void ChannelsClampAtFinalStepPreserveUnboundedRotationAndTrackRingThicknessOverride()
        {
            var sb = new OrtbStoryboard
            {
                Tracks = new List<OrtbTrack>
                {
                    // Set scale to 25.0 (above 20.0 max) and add -10.0 -> unclamped sum is 15.0 (proves clamping happens last).
                    new()
                    {
                        Target = new OrtbTargetRef(OrtbTargetKind.Playfield),
                        Channel = OrtbChannel.Scale,
                        Mode = OrtbTrackMode.Set,
                        Keyframes = new List<OrtbKeyframe> { new(0, 0, 25_000) }
                    },
                    new()
                    {
                        Target = new OrtbTargetRef(OrtbTargetKind.Playfield),
                        Channel = OrtbChannel.Scale,
                        Mode = OrtbTrackMode.Add,
                        Keyframes = new List<OrtbKeyframe> { new(1 * Sec, 0, -10_000) }
                    },
                    // Bounds checks across channels:
                    new() { Target = new OrtbTargetRef(OrtbTargetKind.Playfield), Channel = OrtbChannel.X, Keyframes = new List<OrtbKeyframe> { new(0, 0, 20_000_000) } },
                    new() { Target = new OrtbTargetRef(OrtbTargetKind.Playfield), Channel = OrtbChannel.Y, Keyframes = new List<OrtbKeyframe> { new(0, 0, -20_000_000) } },
                    new() { Target = new OrtbTargetRef(OrtbTargetKind.Playfield), Channel = OrtbChannel.Alpha, Keyframes = new List<OrtbKeyframe> { new(0, 0, -500) } },
                    new() { Target = new OrtbTargetRef(OrtbTargetKind.Playfield), Channel = OrtbChannel.Rotation, Keyframes = new List<OrtbKeyframe> { new(0, 0, 720_000) } },
                    new() { Target = new OrtbTargetRef(OrtbTargetKind.Camera), Channel = OrtbChannel.Zoom, Keyframes = new List<OrtbKeyframe> { new(0, 0, 50), new(1 * Sec, 0, 50_000) } },
                    new() { Target = new OrtbTargetRef(OrtbTargetKind.Background), Channel = OrtbChannel.Dim, Keyframes = new List<OrtbKeyframe> { new(0, 0, 2_000) } },
                    new() { Target = new OrtbTargetRef(OrtbTargetKind.Ring, 0), Channel = OrtbChannel.Thickness, Keyframes = new List<OrtbKeyframe> { new(1 * Sec, 0, 150_000), new(2 * Sec, 0, 0) } }
                }
            };

            var eval = new StoryboardEvaluator(sb);
            var state = eval.CreateFrameState();

            eval.Evaluate(0, null, state);
            Assert.That(state.Playfield.Scale, Is.EqualTo(20f).Within(1e-4f));
            Assert.That(state.Playfield.X, Is.EqualTo(10_000f).Within(1e-3f));
            Assert.That(state.Playfield.Y, Is.EqualTo(-10_000f).Within(1e-3f));
            Assert.That(state.Playfield.Alpha, Is.EqualTo(0f).Within(1e-5f));
            Assert.That(state.Playfield.Rotation, Is.EqualTo(720f).Within(1e-3f));
            Assert.That(state.Camera.Zoom, Is.EqualTo(0.1f).Within(1e-5f));
            Assert.That(state.Background.Dim, Is.EqualTo(1f).Within(1e-5f));
            Assert.That(state.Rings[0].HasThicknessOverride, Is.False);

            eval.Evaluate(1 * Sec, null, state);
            Assert.That(state.Playfield.Scale, Is.EqualTo(15f).Within(1e-4f));
            Assert.That(state.Camera.Zoom, Is.EqualTo(10f).Within(1e-4f));
            Assert.That(state.Rings[0].HasThicknessOverride, Is.True);
            Assert.That(state.Rings[0].ThicknessPx, Is.EqualTo(100f).Within(1e-4f));

            // Explicitly setting thickness to 0 still keeps HasThicknessOverride == true.
            eval.Evaluate(2 * Sec, null, state);
            Assert.That(state.Rings[0].HasThicknessOverride, Is.True);
            Assert.That(state.Rings[0].ThicknessPx, Is.EqualTo(0f).Within(1e-5f));
        }

        [Test]
        public void SeekingBackwardAndRetryClearArePurelyDeterministic()
        {
            var sb = new OrtbStoryboard
            {
                Tracks = new List<OrtbTrack>
                {
                    new()
                    {
                        Target = new OrtbTargetRef(OrtbTargetKind.Playfield),
                        Channel = OrtbChannel.Rotation,
                        Keyframes = new List<OrtbKeyframe>
                        {
                            new(0, 2 * Sec, 90_000, OrtbEase.CubicInOut),
                            new(2 * Sec, 2 * Sec, -45_000, OrtbEase.SineOut)
                        }
                    },
                    new()
                    {
                        Target = new OrtbTargetRef(OrtbTargetKind.Playfield),
                        Channel = OrtbChannel.Rotation,
                        Mode = OrtbTrackMode.Add,
                        Keyframes = new List<OrtbKeyframe>
                        {
                            new(500 * Ms, 500 * Ms, 15_000, OrtbEase.QuadOut),
                            new(1 * Sec, 500 * Ms, -15_000, OrtbEase.QuadIn)
                        }
                    }
                },
                Reactions = new List<OrtbReaction>
                {
                    new()
                    {
                        Trigger = OrtbTrigger.Note,
                        Effects = new List<OrtbEffect>
                        {
                            new() { Target = new OrtbTargetRef(OrtbTargetKind.Key, -1), Channel = OrtbChannel.Scale, Amount = 150, ReleaseTicks = 150 * Ms, Ease = OrtbEase.CubicOut }
                        }
                    },
                    new()
                    {
                        Trigger = OrtbTrigger.Hit,
                        Effects = new List<OrtbEffect>
                        {
                            new() { Target = new OrtbTargetRef(OrtbTargetKind.Key, -1), Channel = OrtbChannel.Fill, Amount = 0x00FF00FF, ReleaseTicks = 200 * Ms, Ease = OrtbEase.Linear }
                        }
                    }
                }
            };

            var log = StoryboardInputLog.FromChart(new[] { new OrtmNote(1 * Sec, 12, OrtmNoteKind.Tap) });
            // Insert live events out of order to verify log keeps chronological sorting.
            log.RecordHit(2000 * Ms, 12, OrtmNoteKind.Tap, 0);
            log.RecordHit(1010 * Ms, 12, OrtmNoteKind.Tap, 0);

            var eval = new StoryboardEvaluator(sb);
            var forward = eval.CreateFrameState();
            var sought = eval.CreateFrameState();

            var rng = new Random(1337);
            var sampleTimes = new long[100];
            var baselineRot = new float[sampleTimes.Length];
            var baselineScale = new float[sampleTimes.Length];
            var baselineFill = new OrtbColorState[sampleTimes.Length];

            for (int i = 0; i < sampleTimes.Length; i++)
            {
                sampleTimes[i] = i * 40 * Ms;
                eval.Evaluate(sampleTimes[i], log, forward);
                baselineRot[i] = forward.Playfield.Rotation;
                baselineScale[i] = forward.Keys[12].Scale;
                baselineFill[i] = forward.Keys[12].Fill;
            }

            // Random backward/forward seeks must reproduce every baseline value bit-for-bit.
            for (int run = 0; run < 200; run++)
            {
                int idx = rng.Next(sampleTimes.Length);
                eval.Evaluate(sampleTimes[idx], log, sought);
                Assert.That(sought.Playfield.Rotation, Is.EqualTo(baselineRot[idx]));
                Assert.That(sought.Keys[12].Scale, Is.EqualTo(baselineScale[idx]));
                Assert.That(sought.Keys[12].Fill, Is.EqualTo(baselineFill[idx]));
            }

            // Retry: Clear() removes live hit events while preserving immutable chart note events.
            log.Clear();
            Assert.That(log.LiveEventCount, Is.EqualTo(0));
            Assert.That(log.ChartEventCount, Is.EqualTo(1));

            eval.Evaluate(1050 * Ms, log, sought);
            Assert.That(sought.Keys[12].Scale, Is.GreaterThan(1f)); // Chart note reaction still fires.
            Assert.That(sought.Keys[12].Fill.Active, Is.False);     // Live hit reaction cleared on retry.
        }

        [Test]
        public void SteadyStateEvaluateAllocatesZeroBytes()
        {
            var sb = new OrtbStoryboard
            {
                Objects = new List<OrtbObject>
                {
                    new() { Kind = OrtbObjectKind.Shape, StartTicks = 0, EndTicks = 10 * Sec, Width = 1920, Height = 1080 },
                    new() { RawKind = 99, StartTicks = 0, EndTicks = 10 * Sec } // Unknown future kind stays invisible.
                },
                Tracks = new List<OrtbTrack>
                {
                    new()
                    {
                        Target = new OrtbTargetRef(OrtbTargetKind.Playfield),
                        Channel = OrtbChannel.Rotation,
                        Keyframes = new List<OrtbKeyframe>
                        {
                            new(0, 5 * Sec, 180_000, OrtbEase.CubicInOut),
                            new(5 * Sec, 5 * Sec, 0, OrtbEase.BounceOut)
                        }
                    },
                    new()
                    {
                        Target = new OrtbTargetRef(OrtbTargetKind.Playfield),
                        Channel = OrtbChannel.X,
                        Mode = OrtbTrackMode.Add,
                        Keyframes = new List<OrtbKeyframe>
                        {
                            new(0, 2 * Sec, 50_000, OrtbEase.SineInOut),
                            new(2 * Sec, 2 * Sec, -50_000, OrtbEase.QuadOut)
                        }
                    },
                    new()
                    {
                        Target = new OrtbTargetRef(OrtbTargetKind.Key),
                        Channel = OrtbChannel.Fill,
                        Keyframes = new List<OrtbKeyframe>
                        {
                            new(0, 4 * Sec, 0xFF8800FF, OrtbEase.Linear),
                            new(5 * Sec, 0, null)
                        }
                    },
                    new()
                    {
                        Target = new OrtbTargetRef(OrtbTargetKind.Object, 0),
                        Channel = OrtbChannel.Alpha,
                        Keyframes = new List<OrtbKeyframe> { new(0, 1 * Sec, 500, OrtbEase.ExpoOut) }
                    }
                },
                Reactions = new List<OrtbReaction>
                {
                    new()
                    {
                        Trigger = OrtbTrigger.Note,
                        Effects = new List<OrtbEffect>
                        {
                            new() { Target = new OrtbTargetRef(OrtbTargetKind.Key, -1), Channel = OrtbChannel.Scale, Amount = 150, ReleaseTicks = 150 * Ms, Ease = OrtbEase.CubicOut }
                        }
                    },
                    new()
                    {
                        Trigger = OrtbTrigger.Hit,
                        Effects = new List<OrtbEffect>
                        {
                            new() { Target = new OrtbTargetRef(OrtbTargetKind.Key, -1), Channel = OrtbChannel.Glow, Amount = 0xFFFFFFFF, AttackTicks = 20 * Ms, HoldTicks = 30 * Ms, ReleaseTicks = 150 * Ms, Ease = OrtbEase.QuadOut }
                        }
                    }
                }
            };

            var notes = new OrtmNote[64];
            for (int i = 0; i < notes.Length; i++)
                notes[i] = new OrtmNote(i * 150 * Ms, (byte)(i % FormatKeys.KeyCount), OrtmNoteKind.Tap);

            var log = StoryboardInputLog.FromChart(notes, initialLiveCapacity: 128);
            for (int i = 0; i < notes.Length; i++)
                log.RecordHit(notes[i].StartTicks + 5 * Ms, notes[i].Key, OrtmNoteKind.Tap, 0);

            var eval = new StoryboardEvaluator(sb, typingSectionCount: 2);
            var state = eval.CreateFrameState();

            // Warm up JIT across all code paths.
            for (int i = 0; i < 16; i++)
                eval.Evaluate(i * 300 * Ms, log, state);

            Assert.That(state.Objects[0].Visible, Is.True);
            Assert.That(state.Objects[1].Visible, Is.False);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++)
                eval.Evaluate(i * 10 * Ms, log, state);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(allocated, Is.EqualTo(0L));
        }
    }
}
