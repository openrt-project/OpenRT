using System;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Gameplay;

namespace OpenRT.Tests
{
    [TestFixture]
    public class ApproachGeometryTests
    {
        private const float Tol = 1e-5f;

        private static TimeSpan Ms(double milliseconds) => ChartTime.FromMilliseconds(milliseconds);

        // 1 s approach, 300 ms fade-in, 200 ms fade-out, rings start at 3x the key, linear, not hidden.
        private static ApproachTiming Timing(
            ApproachEasing easing = ApproachEasing.Linear, bool hidden = false, float fadePoint = 0.5f,
            int fadeInMs = 300, float startScale = 3f)
            => new(1000, fadeInMs, 200, startScale, easing, hidden, fadePoint);

        private static readonly HoldState Untouched = new(false, null, null, false);

        // ---- Direction ----

        [TestCase(false, false, false, false)]
        [TestCase(false, true, false, true)]
        [TestCase(false, false, true, false)]
        [TestCase(false, true, true, true)]
        [TestCase(true, false, false, false)]
        [TestCase(true, true, false, true)]
        [TestCase(true, false, true, true)]
        [TestCase(true, true, true, false)]
        public void MixedApproachFlipsOnlyHolds(bool isHold, bool reverseSetting, bool mixed, bool expected)
        {
            Assert.That(ApproachGeometry.Reversed(isHold, reverseSetting, mixed), Is.EqualTo(expected));
        }

        // ---- Timing ----

        [Test]
        public void ScalingRoundsEachDurationToWholeMillisecondsAndKeepsTheRest()
        {
            var timing = new ApproachTiming(1300, 300, 150, 3f, ApproachEasing.CubicIn, true, 0.7f);

            var scaled = timing.Scaled(1.25);

            Assert.That(scaled.ApproachMs, Is.EqualTo(1625));
            Assert.That(scaled.FadeInMs, Is.EqualTo(375));
            Assert.That(scaled.FadeOutMs, Is.EqualTo(188), "187.5 rounds away from zero");
            Assert.That(scaled.StartScale, Is.EqualTo(3f));
            Assert.That(scaled.Easing, Is.EqualTo(ApproachEasing.CubicIn));
            Assert.That(scaled.Hidden, Is.True);
            Assert.That(scaled.HiddenFadePoint, Is.EqualTo(0.7f));
        }

        // ---- Easing ----

        [TestCase("linear", ApproachEasing.Linear)]
        [TestCase("cubicIn", ApproachEasing.CubicIn)]
        [TestCase("cubicOut", ApproachEasing.CubicOut)]
        [TestCase("cubicInOut", ApproachEasing.CubicInOut)]
        [TestCase("expoIn", ApproachEasing.ExpoIn)]
        [TestCase("expoOut", ApproachEasing.ExpoOut)]
        [TestCase("expoInOut", ApproachEasing.ExpoInOut)]
        [TestCase("bounceOut", ApproachEasing.BounceOut)]
        [TestCase("backOut", ApproachEasing.BackOut)]
        [TestCase("stepped", ApproachEasing.Stepped)]
        [TestCase("sineIn", ApproachEasing.Linear)]
        [TestCase("", ApproachEasing.Linear)]
        [TestCase(null, ApproachEasing.Linear)]
        public void EasingNamesParseAndUnknownOnesAreLinear(string? name, ApproachEasing expected)
        {
            Assert.That(ApproachGeometry.ParseEasing(name), Is.EqualTo(expected));
        }

        private static double Ease(ApproachEasing easing, double progress) =>
            ApproachGeometry.Ease(easing, progress * 1000.0, 1000, 0.0, null);

        [TestCase(ApproachEasing.Linear, 0.5)]
        [TestCase(ApproachEasing.CubicIn, 0.125)]
        [TestCase(ApproachEasing.CubicOut, 0.875)]
        [TestCase(ApproachEasing.CubicInOut, 0.5)]
        [TestCase(ApproachEasing.ExpoIn, 0.03125)]
        [TestCase(ApproachEasing.ExpoOut, 0.96875)]
        [TestCase(ApproachEasing.ExpoInOut, 0.5)]
        [TestCase(ApproachEasing.BounceOut, 0.765625)]
        [TestCase(ApproachEasing.BackOut, 1.25)]
        [TestCase(ApproachEasing.Stepped, 1.0 / 3.0)]
        public void EveryCurveHasItsKnownMidpoint(ApproachEasing easing, double expected)
        {
            Assert.That(Ease(easing, 0.5), Is.EqualTo(expected).Within(1e-9));
        }

        [Test]
        public void EveryCurveRunsFromZeroToOne([Values] ApproachEasing easing)
        {
            Assert.That(Ease(easing, 0.0), Is.EqualTo(0.0).Within(1e-9));
            Assert.That(Ease(easing, 1.0), Is.EqualTo(1.0).Within(1e-9));
        }

        [TestCase(ApproachEasing.CubicOut, 0.25, 0.578125)]
        [TestCase(ApproachEasing.CubicInOut, 0.25, 0.0625)]
        [TestCase(ApproachEasing.CubicInOut, 0.75, 0.9375)]
        [TestCase(ApproachEasing.ExpoInOut, 0.25, 0.015625)]
        [TestCase(ApproachEasing.ExpoInOut, 0.75, 0.984375)]
        [TestCase(ApproachEasing.BounceOut, 0.25, 0.47265625)]
        [TestCase(ApproachEasing.BounceOut, 0.8, 0.94)]
        [TestCase(ApproachEasing.BounceOut, 0.95, 0.98453125)]
        [TestCase(ApproachEasing.Stepped, 0.99, 2.0 / 3.0)]
        public void CurvesFollowTheirOtherBranches(ApproachEasing easing, double progress, double expected)
        {
            Assert.That(Ease(easing, progress), Is.EqualTo(expected).Within(1e-9));
        }

        [Test]
        public void LinearIsNotClampedButEveryOtherCurveIs()
        {
            Assert.That(Ease(ApproachEasing.Linear, 1.5), Is.EqualTo(1.5).Within(1e-9));
            Assert.That(Ease(ApproachEasing.Linear, -0.5), Is.EqualTo(-0.5).Within(1e-9));
            Assert.That(Ease(ApproachEasing.CubicIn, 1.5), Is.EqualTo(1.0).Within(1e-9));
            Assert.That(Ease(ApproachEasing.CubicIn, -0.5), Is.EqualTo(0.0).Within(1e-9));
            Assert.That(Ease(ApproachEasing.BackOut, 2.0), Is.EqualTo(1.0).Within(1e-9));
            Assert.That(Ease(ApproachEasing.Stepped, 1.5), Is.EqualTo(1.0).Within(1e-9));
        }

        [Test]
        public void ASteppedApproachHoldsTheProgressOfTheLastStepBoundary()
        {
            var grid = new ApproachStep(500.0, TimeSpan.Zero);

            // 1250 ms is 250 ms past a boundary, so 900 ms of progress reads as 650 ms: 650 / 1300.
            Assert.That(ApproachGeometry.Ease(ApproachEasing.Stepped, 900.0, 1300, 1250.0, grid), Is.EqualTo(0.5).Within(1e-9));
            Assert.That(ApproachGeometry.Ease(ApproachEasing.Stepped, 650.0, 1300, 1000.0, grid), Is.EqualTo(0.5).Within(1e-9), "on a boundary nothing is held back");
            Assert.That(ApproachGeometry.Ease(ApproachEasing.Stepped, 900.0, 1300, -250.0, grid), Is.EqualTo(0.5).Within(1e-9), "before the anchor the phase still counts forward from a boundary");
            Assert.That(ApproachGeometry.Ease(ApproachEasing.Stepped, 100.0, 1300, 1250.0, grid), Is.EqualTo(0.0).Within(1e-9), "progress never goes below 0");
            Assert.That(ApproachGeometry.Ease(ApproachEasing.Stepped, 2000.0, 1300, 1000.0, grid), Is.EqualTo(1.0).Within(1e-9), "or above 1");
        }

        [Test]
        public void TheStepGridIsCountedFromItsAnchor()
        {
            var grid = new ApproachStep(500.0, Ms(100));

            // 1250 ms is 150 ms past the boundary at 1100 ms, so 900 ms reads as 750 ms: 750 / 1300.
            Assert.That(ApproachGeometry.Ease(ApproachEasing.Stepped, 900.0, 1300, 1250.0, grid), Is.EqualTo(750.0 / 1300.0).Within(1e-9));
        }

        [Test]
        public void AStepOnlyAffectsTheSteppedCurve()
        {
            var grid = new ApproachStep(500.0, TimeSpan.Zero);

            Assert.That(ApproachGeometry.Ease(ApproachEasing.CubicIn, 500.0, 1000, 1250.0, grid), Is.EqualTo(0.125).Within(1e-9));
        }

        [Test]
        public void ANonPositiveApproachReadsAsComplete()
        {
            Assert.That(ApproachGeometry.Ease(ApproachEasing.CubicIn, 0.0, 0, 0.0, null), Is.EqualTo(1.0));
            Assert.That(ApproachGeometry.Ease(ApproachEasing.Linear, 10.0, -5, 0.0, null), Is.EqualTo(1.0));
        }

        // ---- Step info ----

        [Test]
        public void At120BpmInFourFourAnApproachOf1300UsesHalfSecondSteps()
        {
            var step = ApproachGeometry.StepInfo(Ms(2400), 120.0, 4, 1300);

            Assert.That(step, Is.Not.Null);
            Assert.That(step!.Value.StepMs, Is.EqualTo(500.0).Within(1e-9), "2000, 1000 give ratios .65 and 1.3; 500 gives 2.6");
            Assert.That(step.Value.Anchor, Is.EqualTo(Ms(2400)));
        }

        [Test]
        public void TheLargestFittingStepWinsAtTheEdgesOfTheRange()
        {
            Assert.That(ApproachGeometry.StepInfo(TimeSpan.Zero, 120.0, 4, 2000)!.Value.StepMs, Is.EqualTo(1000.0).Within(1e-9), "2000 / 1000 = 2 is inside, so 500 is not reached");
            Assert.That(ApproachGeometry.StepInfo(TimeSpan.Zero, 120.0, 4, 1000)!.Value.StepMs, Is.EqualTo(500.0).Within(1e-9), "1000 / 500 = 2 is inside");
            Assert.That(ApproachGeometry.StepInfo(TimeSpan.Zero, 120.0, 4, 125)!.Value.StepMs, Is.EqualTo(62.5).Within(1e-9), "125 / 62.5 = 2 is the smallest step");
        }

        [Test]
        public void TheTimeSignatureDenominatorScalesTheBeatUnit()
        {
            // Eighth-note beats at 120 bpm are 250 ms: 8x = 2000 and 4x = 1000 are too long, 2x = 500 gives 2.6.
            Assert.That(ApproachGeometry.StepInfo(TimeSpan.Zero, 120.0, 8, 1300)!.Value.StepMs, Is.EqualTo(500.0).Within(1e-9));
        }

        [TestCase(120.0, 4, 100, TestName = "too short for the smallest step")]
        [TestCase(120.0, 4, 20000, TestName = "too long for the largest step")]
        [TestCase(0.0, 4, 1300, TestName = "no tempo")]
        [TestCase(120.0, 0, 1300, TestName = "no denominator")]
        [TestCase(120.0, 4, 0, TestName = "no approach")]
        public void NoFittingStepGivesNull(double bpm, int denominator, int approachMs)
        {
            Assert.That(ApproachGeometry.StepInfo(TimeSpan.Zero, bpm, denominator, approachMs), Is.Null);
        }

        // ---- Tap and catch ----

        [Test]
        public void ATapClosesInLinearlyFromTheStartScale()
        {
            var forward = ApproachGeometry.Tap(4500.0, Ms(5000), null, false, Timing(), null);
            var reverse = ApproachGeometry.Tap(4500.0, Ms(5000), null, true, Timing(), null);

            Assert.That(forward.Visible, Is.True);
            Assert.That(forward.Size, Is.EqualTo(2f).Within(Tol), "3 - 2 * 0.5");
            Assert.That(forward.Opacity, Is.EqualTo(1f).Within(Tol));
            Assert.That(reverse.Size, Is.EqualTo(0.5f).Within(Tol), "a reverse ring grows from 0 to the key size");
        }

        [Test]
        public void ATapStartsAtTheStartScaleWhenItAppearsAndEndsAtTheKeySize()
        {
            Assert.That(ApproachGeometry.Tap(4000.0, Ms(5000), null, false, Timing(), null).Size, Is.EqualTo(3f).Within(Tol));
            Assert.That(ApproachGeometry.Tap(4000.0, Ms(5000), null, true, Timing(), null).Size, Is.EqualTo(0f).Within(Tol));
            Assert.That(ApproachGeometry.Tap(5000.0, Ms(5000), null, false, Timing(), null).Size, Is.EqualTo(1f).Within(Tol));
        }

        [Test]
        public void ATapIsNotDrawnBeforeItsApproachBegins()
        {
            Assert.That(ApproachGeometry.Tap(3999.0, Ms(5000), null, false, Timing(), null).Visible, Is.False);
        }

        [Test]
        public void ATapFadesInOverTheFadeInDuration()
        {
            var tap = ApproachGeometry.Tap(4150.0, Ms(5000), null, false, Timing(), null);

            Assert.That(tap.Opacity, Is.EqualTo(0.5f).Within(Tol), "150 ms into a 300 ms fade-in");
            Assert.That(tap.Size, Is.EqualTo(2.7f).Within(Tol), "3 - 2 * 0.15");
        }

        [Test]
        public void ATapWithNoFadeInIsFullyOpaqueAtOnce()
        {
            var tap = ApproachGeometry.Tap(4000.0, Ms(5000), null, false, Timing(fadeInMs: 0), null);

            Assert.That(tap.Visible, Is.True);
            Assert.That(tap.Opacity, Is.EqualTo(1f));
            Assert.That(float.IsNaN(tap.Size), Is.False);
        }

        [Test]
        public void AnEarlyHitSnapsToTheKeySizeAndFadesFromTheHit()
        {
            var atHit = ApproachGeometry.Tap(4900.0, Ms(5000), 4900, false, Timing(), null);
            var midFade = ApproachGeometry.Tap(4950.0, Ms(5000), 4900, false, Timing(), null);
            var done = ApproachGeometry.Tap(5100.0, Ms(5000), 4900, false, Timing(), null);

            Assert.That(atHit.Size, Is.EqualTo(1f));
            Assert.That(atHit.Opacity, Is.EqualTo(1f).Within(Tol));
            Assert.That(midFade.Size, Is.EqualTo(1f), "the ring stops closing in");
            Assert.That(midFade.Opacity, Is.EqualTo(0.75f).Within(Tol), "1 - 50 / 200");
            Assert.That(done.Visible, Is.True);
            Assert.That(done.Opacity, Is.EqualTo(0f).Within(Tol), "200 ms after the hit");
            Assert.That(ApproachGeometry.Tap(5201.0, Ms(5000), 4900, false, Timing(), null).Visible, Is.False);
        }

        [Test]
        public void AnEarlyHitFadesTheSameInReverse()
        {
            var tap = ApproachGeometry.Tap(4950.0, Ms(5000), 4900, true, Timing(), null);

            Assert.That(tap.Size, Is.EqualTo(1f));
            Assert.That(tap.Opacity, Is.EqualTo(0.75f).Within(Tol));
        }

        [Test]
        public void AnUnhitTapFadesAfterItsStartAtTheKeySize()
        {
            var atStart = ApproachGeometry.Tap(5000.0, Ms(5000), null, false, Timing(), null);
            var late = ApproachGeometry.Tap(5100.0, Ms(5000), null, false, Timing(), null);

            Assert.That(atStart.Size, Is.EqualTo(1f));
            Assert.That(atStart.Opacity, Is.EqualTo(1f).Within(Tol));
            Assert.That(late.Size, Is.EqualTo(1f));
            Assert.That(late.Opacity, Is.EqualTo(0.5f).Within(Tol), "1 - 100 / 200");
            Assert.That(ApproachGeometry.Tap(5200.0, Ms(5000), null, false, Timing(), null).Opacity, Is.EqualTo(0f).Within(Tol));
            Assert.That(ApproachGeometry.Tap(5201.0, Ms(5000), null, false, Timing(), null).Visible, Is.False);
        }

        [Test]
        public void ALateHitFadesFromTheStartNotFromTheHit()
        {
            var tap = ApproachGeometry.Tap(5100.0, Ms(5000), 5050, false, Timing(), null);

            Assert.That(tap.Opacity, Is.EqualTo(0.5f).Within(Tol));
        }

        [Test]
        public void ANoteWithNoFadeOutVanishesTheMomentAfterItsStart()
        {
            var timing = new ApproachTiming(1000, 300, 0, 3f, ApproachEasing.Linear, false, 0.5f);

            Assert.That(ApproachGeometry.Tap(5000.0, Ms(5000), null, false, timing, null).Opacity, Is.EqualTo(1f));
            Assert.That(ApproachGeometry.Tap(5000.5, Ms(5000), null, false, timing, null).Visible, Is.False);
            Assert.That(ApproachGeometry.Tap(4999.0, Ms(5000), 4990, false, timing, null).Opacity, Is.EqualTo(0f), "an early hit has already faded out");
        }

        [Test]
        public void AHiddenTapFadesAsItClosesInAndIsGoneAtTheFadePoint()
        {
            var timing = Timing(hidden: true, fadePoint: 0.5f, fadeInMs: 250);

            var early = ApproachGeometry.Tap(4250.0, Ms(5000), null, false, timing, null);
            var atFadePoint = ApproachGeometry.Tap(4500.0, Ms(5000), null, false, timing, null);
            var beyond = ApproachGeometry.Tap(4800.0, Ms(5000), null, false, timing, null);

            Assert.That(early.Opacity, Is.EqualTo(0.5f).Within(Tol), "fully faded in, then 1 - 0.25 / 0.5");
            Assert.That(atFadePoint.Opacity, Is.EqualTo(0f).Within(Tol));
            Assert.That(beyond.Opacity, Is.EqualTo(0f).Within(Tol), "never negative");
            Assert.That(early.Size, Is.EqualTo(2.5f).Within(Tol), "hidden mode does not change the size");
        }

        [Test]
        public void AHiddenTapFadesInBeforeItFadesOut()
        {
            var tap = ApproachGeometry.Tap(4125.0, Ms(5000), null, false, Timing(hidden: true, fadePoint: 0.5f, fadeInMs: 250), null);

            Assert.That(tap.Opacity, Is.EqualTo(0.5f * 0.75f).Within(Tol), "fade-in 125 / 250, hidden factor 1 - 0.125 / 0.5");
        }

        [Test]
        public void AnUnhitHiddenTapIsGoneAtItsStartButAHitOneFades()
        {
            var timing = Timing(hidden: true);

            Assert.That(ApproachGeometry.Tap(5000.0, Ms(5000), null, false, timing, null).Visible, Is.False);
            Assert.That(ApproachGeometry.Tap(5100.0, Ms(5000), null, false, timing, null).Visible, Is.False);

            var hitLate = ApproachGeometry.Tap(5100.0, Ms(5000), 5050, false, timing, null);
            Assert.That(hitLate.Visible, Is.True);
            Assert.That(hitLate.Opacity, Is.EqualTo(0.5f).Within(Tol));
        }

        [Test]
        public void ATapUsesTheChosenCurve()
        {
            var cubic = ApproachGeometry.Tap(4500.0, Ms(5000), null, false, Timing(ApproachEasing.CubicIn), null);
            var cubicReverse = ApproachGeometry.Tap(4500.0, Ms(5000), null, true, Timing(ApproachEasing.CubicIn), null);
            var backOut = ApproachGeometry.Tap(4500.0, Ms(5000), null, true, Timing(ApproachEasing.BackOut), null);

            Assert.That(cubic.Size, Is.EqualTo(2.75f).Within(Tol), "3 - 2 * 0.125");
            Assert.That(cubicReverse.Size, Is.EqualTo(0.125f).Within(Tol));
            Assert.That(backOut.Size, Is.EqualTo(1.25f).Within(Tol), "the overshoot is drawn");
        }

        [Test]
        public void ASteppedTapFallsBackToThirdsWithoutAStepAndFollowsTheGridWithOne()
        {
            var timing = Timing(ApproachEasing.Stepped);

            var thirds = ApproachGeometry.Tap(4500.0, Ms(5000), null, false, timing, null);
            Assert.That(thirds.Size, Is.EqualTo(3f - 2f / 3f).Within(Tol), "3 - 2 * (1/3)");

            // With the grid anchored at 100, now 4750 is 150 ms past a boundary: 750 ms of progress reads as 600 ms.
            var held = ApproachGeometry.Tap(4750.0, Ms(5000), null, false, timing, new ApproachStep(500.0, Ms(100)));
            Assert.That(held.Size, Is.EqualTo(1.8f).Within(Tol), "3 - 2 * 0.6");
            // Now 4600 is on a boundary, so 600 ms of progress reads as 600 ms.
            var onBeat = ApproachGeometry.Tap(4600.0, Ms(5000), null, false, timing, new ApproachStep(500.0, Ms(100)));
            Assert.That(onBeat.Size, Is.EqualTo(1.8f).Within(Tol));
        }

        [Test]
        public void AnOvershootingCurveNeverGivesANegativeSize()
        {
            // BackOut at 0.8 is 1.088, so a start scale of 30 would give 30 - 29 * 1.088 = -1.55.
            var tap = ApproachGeometry.Tap(4800.0, Ms(5000), null, false, Timing(ApproachEasing.BackOut, startScale: 30f), null);

            Assert.That(tap.Size, Is.EqualTo(0f));
        }

        // ---- Hold ----
        // Long hold: 5000 to 8000, so the start ring begins at 4000 and the release ring at 7000.
        // Short hold: 5000 to 5400, so the release ring (from 4400) begins before the start.

        private static HoldApproach Hold(double now, int start, int end, HoldState state, bool reverse, ApproachTiming timing)
            => ApproachGeometry.Hold(now, Ms(start), Ms(end), state, reverse, timing, null);

        [Test]
        public void AForwardHoldIsDrawnAtRestOneApproachEarly()
        {
            Assert.That(Hold(2999.0, 5000, 8000, Untouched, false, Timing()).Visible, Is.False);

            var rest = Hold(3500.0, 5000, 8000, Untouched, false, Timing());
            Assert.That(rest.Visible, Is.True);
            Assert.That(rest.Phase, Is.EqualTo(HoldApproachPhase.BeforeApproach));
            Assert.That(rest.Outer, Is.EqualTo(3f));
            Assert.That(rest.Inner, Is.EqualTo(3f));
            Assert.That(rest.Opacity, Is.EqualTo(0f));
            Assert.That(rest.HiddenOuter, Is.EqualTo(1f));
            Assert.That(rest.HiddenInner, Is.EqualTo(1f));
        }

        [Test]
        public void AForwardHoldsStartRingClosesInWhileTheOuterRingWaits()
        {
            var begin = Hold(4000.0, 5000, 8000, Untouched, false, Timing());
            var half = Hold(4500.0, 5000, 8000, Untouched, false, Timing());

            Assert.That(begin.Phase, Is.EqualTo(HoldApproachPhase.Approach));
            Assert.That(begin.Outer, Is.EqualTo(3f).Within(Tol));
            Assert.That(begin.Inner, Is.EqualTo(3f).Within(Tol));
            Assert.That(half.Phase, Is.EqualTo(HoldApproachPhase.Approach));
            Assert.That(half.Outer, Is.EqualTo(3f).Within(Tol));
            Assert.That(half.Inner, Is.EqualTo(2f).Within(Tol), "3 - 2 * 0.5");
        }

        [Test]
        public void AHoldFadesInOverTheFadeInDuration()
        {
            Assert.That(Hold(4000.0, 5000, 8000, Untouched, false, Timing()).Opacity, Is.EqualTo(0f).Within(Tol));
            Assert.That(Hold(4150.0, 5000, 8000, Untouched, false, Timing()).Opacity, Is.EqualTo(0.5f).Within(Tol));
            Assert.That(Hold(4300.0, 5000, 8000, Untouched, false, Timing()).Opacity, Is.EqualTo(1f).Within(Tol));
            Assert.That(Hold(4000.0, 5000, 8000, Untouched, false, Timing(fadeInMs: 0)).Opacity, Is.EqualTo(1f), "no fade-in is fully opaque at once");
        }

        [Test]
        public void AForwardStartRingStopsAtTheKeyOnceTheHoldIsStartedEarly()
        {
            var held = Hold(4950.0, 5000, 8000, new HoldState(true, null, null, false), false, Timing());
            var hitEarly = Hold(4950.0, 5000, 8000, new HoldState(false, 4900, null, false), false, Timing());
            var hitLate = Hold(5050.0, 5000, 8000, new HoldState(true, 5020, null, false), false, Timing());

            Assert.That(held.Inner, Is.EqualTo(1f));
            Assert.That(held.Outer, Is.EqualTo(3f));
            Assert.That(hitEarly.Inner, Is.EqualTo(1f));
            Assert.That(hitLate.Phase, Is.EqualTo(HoldApproachPhase.Hold));
        }

        [Test]
        public void AForwardHoldKeepsItsOuterRingAtTheStartScaleUntilTheReleaseRingBegins()
        {
            var atStart = Hold(5000.0, 5000, 8000, Untouched, false, Timing());
            var beforeRelease = Hold(6999.0, 5000, 8000, Untouched, false, Timing());

            Assert.That(atStart.Phase, Is.EqualTo(HoldApproachPhase.Hold));
            Assert.That(atStart.Outer, Is.EqualTo(3f));
            Assert.That(atStart.Inner, Is.EqualTo(1f));
            Assert.That(atStart.Opacity, Is.EqualTo(1f));
            Assert.That(beforeRelease.Phase, Is.EqualTo(HoldApproachPhase.Hold));
            Assert.That(beforeRelease.Outer, Is.EqualTo(3f));
        }

        [Test]
        public void AForwardHoldsReleaseRingClosesInOnTheEnd()
        {
            var half = Hold(7500.0, 5000, 8000, Untouched, false, Timing());
            var late = Hold(7900.0, 5000, 8000, Untouched, false, Timing());

            Assert.That(half.Phase, Is.EqualTo(HoldApproachPhase.HoldRelease));
            Assert.That(half.Outer, Is.EqualTo(2f).Within(Tol), "3 - 2 * 0.5");
            Assert.That(half.Inner, Is.EqualTo(1f));
            Assert.That(late.Outer, Is.EqualTo(1.2f).Within(Tol), "3 - 2 * 0.9");
        }

        [Test]
        public void AFinishedHoldShowsNoStartRingAndFadesOverTheFadeOutDuration()
        {
            var state = new HoldState(false, 5000, 8000, false);

            var end = Hold(8000.0, 5000, 8000, state, false, Timing());
            var half = Hold(8100.0, 5000, 8000, state, false, Timing());
            var gone = Hold(8200.0, 5000, 8000, state, false, Timing());

            Assert.That(end.Phase, Is.EqualTo(HoldApproachPhase.AfterRelease));
            Assert.That(end.Outer, Is.EqualTo(1f));
            Assert.That(end.Inner, Is.EqualTo(0f));
            Assert.That(end.Opacity, Is.EqualTo(1f).Within(Tol));
            Assert.That(half.Opacity, Is.EqualTo(0.5f).Within(Tol), "1 - 100 / 200");
            Assert.That(gone.Visible, Is.True);
            Assert.That(gone.Opacity, Is.EqualTo(0f).Within(Tol));
            Assert.That(Hold(8201.0, 5000, 8000, state, false, Timing()).Visible, Is.False);
        }

        [Test]
        public void AnUntouchedHoldIsStillDrawnAfterItsEndUnlessHidden()
        {
            Assert.That(Hold(8100.0, 5000, 8000, Untouched, false, Timing()).Visible, Is.True);
            Assert.That(Hold(8100.0, 5000, 8000, Untouched, false, Timing(hidden: true)).Visible, Is.False);
            Assert.That(Hold(8100.0, 5000, 8000, new HoldState(false, 5000, null, false), false, Timing(hidden: true)).Visible, Is.True, "a hit hold is kept");
            Assert.That(Hold(7100.0, 5000, 8000, new HoldState(false, null, 7000, false), false, Timing(hidden: true)).Visible, Is.True, "so is a released one");
        }

        [Test]
        public void AShortHoldsReleaseRingOverlapsItsApproach()
        {
            var before = Hold(4399.0, 5000, 5400, Untouched, false, Timing());
            var overlap = Hold(4500.0, 5000, 5400, Untouched, false, Timing());
            var inHold = Hold(5100.0, 5000, 5400, Untouched, false, Timing());

            Assert.That(before.Phase, Is.EqualTo(HoldApproachPhase.Approach));
            Assert.That(before.Outer, Is.EqualTo(3f));
            Assert.That(before.Inner, Is.EqualTo(2.202f).Within(Tol), "3 - 2 * 0.399");
            Assert.That(overlap.Phase, Is.EqualTo(HoldApproachPhase.ApproachRelease));
            Assert.That(overlap.Outer, Is.EqualTo(2.8f).Within(Tol), "3 - 2 * 0.1");
            Assert.That(overlap.Inner, Is.EqualTo(2f).Within(Tol), "3 - 2 * 0.5");
            Assert.That(inHold.Phase, Is.EqualTo(HoldApproachPhase.HoldRelease));
            Assert.That(inHold.Outer, Is.EqualTo(1.6f).Within(Tol), "3 - 2 * 0.7");
            Assert.That(inHold.Inner, Is.EqualTo(1f));
        }

        [Test]
        public void AnEarlyReleaseMovesTheEndToTheRelease()
        {
            var released = new HoldState(false, 5000, 7500, false);

            var beforeRing = Hold(6400.0, 5000, 8000, released, false, Timing());
            var ring = Hold(7000.0, 5000, 8000, released, false, Timing());
            var after = Hold(7500.0, 5000, 8000, released, false, Timing());
            var fading = Hold(7600.0, 5000, 8000, released, false, Timing());

            Assert.That(beforeRing.Phase, Is.EqualTo(HoldApproachPhase.Hold));
            Assert.That(beforeRing.Outer, Is.EqualTo(3f));
            Assert.That(ring.Phase, Is.EqualTo(HoldApproachPhase.HoldRelease));
            Assert.That(ring.Outer, Is.EqualTo(1f), "the release ring is already at the key");
            Assert.That(ring.Inner, Is.EqualTo(1f));
            Assert.That(after.Phase, Is.EqualTo(HoldApproachPhase.AfterRelease));
            Assert.That(after.Opacity, Is.EqualTo(1f).Within(Tol));
            Assert.That(fading.Opacity, Is.EqualTo(0.5f).Within(Tol), "fades from the release, not the scheduled end");
            Assert.That(Hold(7700.0, 5000, 8000, released, false, Timing()).Opacity, Is.EqualTo(0f).Within(Tol));
            Assert.That(Hold(7701.0, 5000, 8000, released, false, Timing()).Visible, Is.False);
        }

        [Test]
        public void AReleaseBeforeTheStartLeavesTheApproachInTheReleaseOverlap()
        {
            var released = new HoldState(false, 4300, 4600, false);

            var overlap = Hold(4500.0, 5000, 8000, released, false, Timing());
            var after = Hold(4700.0, 5000, 8000, released, false, Timing());

            Assert.That(overlap.Phase, Is.EqualTo(HoldApproachPhase.ApproachRelease));
            Assert.That(overlap.Outer, Is.EqualTo(1.2f).Within(Tol), "release ring began at 3600: 3 - 2 * 0.9");
            Assert.That(overlap.Inner, Is.EqualTo(1f), "started early");
            Assert.That(after.Phase, Is.EqualTo(HoldApproachPhase.AfterRelease));
            Assert.That(after.Outer, Is.EqualTo(1f));
            Assert.That(after.Inner, Is.EqualTo(0f));
        }

        [Test]
        public void AMissedReleaseKeepsTheScheduledEndAndDimsFromTheRelease()
        {
            var missed = new HoldState(false, 5000, 7500, true);

            var beforeRelease = Hold(7200.0, 5000, 8000, missed, false, Timing());
            var afterRelease = Hold(7600.0, 5000, 8000, missed, false, Timing());
            var end = Hold(8000.0, 5000, 8000, missed, false, Timing());
            var fading = Hold(8100.0, 5000, 8000, missed, false, Timing());

            Assert.That(beforeRelease.Phase, Is.EqualTo(HoldApproachPhase.HoldRelease));
            Assert.That(beforeRelease.Outer, Is.EqualTo(2.6f).Within(Tol), "the ring still closes on the scheduled end: 3 - 2 * 0.2");
            Assert.That(beforeRelease.Opacity, Is.EqualTo(1f).Within(Tol));
            Assert.That(afterRelease.Opacity, Is.EqualTo(0.5f).Within(Tol));
            Assert.That(end.Opacity, Is.EqualTo(0.5f).Within(Tol));
            Assert.That(fading.Opacity, Is.EqualTo(0.25f).Within(Tol), "0.5 - 0.5 * 100 / 200");
            Assert.That(Hold(8200.0, 5000, 8000, missed, false, Timing()).Opacity, Is.EqualTo(0f).Within(Tol));
        }

        [Test]
        public void ADroppedHoldThatEndsInTheOverlapIsNotDimmedBeforeTheRelease()
        {
            var missed = new HoldState(false, 5000, 7500, true);

            Assert.That(Hold(7499.0, 5000, 8000, missed, false, Timing()).Opacity, Is.EqualTo(1f));
            Assert.That(Hold(7500.0, 5000, 8000, missed, false, Timing()).Opacity, Is.EqualTo(0.5f));
        }

        // ---- Reverse holds ----

        [Test]
        public void AReverseHoldAppearsAtTheApproachStartAndItsStartRingGrows()
        {
            Assert.That(Hold(3999.0, 5000, 8000, Untouched, true, Timing()).Visible, Is.False);

            var begin = Hold(4000.0, 5000, 8000, Untouched, true, Timing());
            var half = Hold(4500.0, 5000, 8000, Untouched, true, Timing());

            Assert.That(begin.Phase, Is.EqualTo(HoldApproachPhase.Approach));
            Assert.That(begin.Outer, Is.EqualTo(0f).Within(Tol));
            Assert.That(begin.Inner, Is.EqualTo(0f));
            Assert.That(half.Outer, Is.EqualTo(0.5f).Within(Tol));
            Assert.That(half.Inner, Is.EqualTo(0f));
        }

        [Test]
        public void AReverseHoldRestsAtTheKeyAndItsReleaseRingGrowsNegative()
        {
            var start = Hold(5000.0, 5000, 8000, Untouched, true, Timing());
            var beforeRelease = Hold(6999.0, 5000, 8000, Untouched, true, Timing());
            var ring = Hold(7500.0, 5000, 8000, Untouched, true, Timing());
            var end = Hold(8000.0, 5000, 8000, new HoldState(false, 5000, 8000, false), true, Timing());

            Assert.That(start.Phase, Is.EqualTo(HoldApproachPhase.Hold));
            Assert.That(start.Outer, Is.EqualTo(1f));
            Assert.That(start.Inner, Is.EqualTo(0f));
            Assert.That(beforeRelease.Inner, Is.EqualTo(0f));
            Assert.That(ring.Phase, Is.EqualTo(HoldApproachPhase.HoldRelease));
            Assert.That(ring.Outer, Is.EqualTo(1f));
            Assert.That(ring.Inner, Is.EqualTo(-0.5f).Within(Tol));
            Assert.That(end.Phase, Is.EqualTo(HoldApproachPhase.AfterRelease));
            Assert.That(end.Outer, Is.EqualTo(1f));
            Assert.That(end.Inner, Is.EqualTo(0f));
        }

        [Test]
        public void AShortReverseHoldShowsTheReleaseRingDuringItsApproach()
        {
            var overlap = Hold(4500.0, 5000, 5400, Untouched, true, Timing());

            Assert.That(overlap.Phase, Is.EqualTo(HoldApproachPhase.ApproachRelease));
            Assert.That(overlap.Outer, Is.EqualTo(0.5f).Within(Tol));
            Assert.That(overlap.Inner, Is.EqualTo(-0.1f).Within(Tol));
        }

        [Test]
        public void AnEarlyReleaseOfAReverseHoldMovesItsReleaseRing()
        {
            var released = new HoldState(false, 5000, 7500, false);

            var ring = Hold(7000.0, 5000, 8000, released, true, Timing());

            Assert.That(ring.Phase, Is.EqualTo(HoldApproachPhase.HoldRelease));
            Assert.That(ring.Inner, Is.EqualTo(-0.5f).Within(Tol), "the ring began at 6500");
        }

        // ---- Hidden hold factors ----
        // Fade point 0.5 and start scale 3: a forward ring is solid from radius 3 and gone at 2; a reverse ring is solid at 0 and gone at 0.5.

        [Test]
        public void HiddenForwardRingsFadeBetweenTheStartScaleAndTheFadeRadius()
        {
            var timing = Timing(hidden: true, fadePoint: 0.5f);

            var quarter = Hold(4250.0, 5000, 8000, Untouched, false, timing);
            var half = Hold(4500.0, 5000, 8000, Untouched, false, timing);
            var inHold = Hold(5000.0, 5000, 8000, Untouched, false, timing);
            var release = Hold(7500.0, 5000, 8000, Untouched, false, timing);

            Assert.That(quarter.Inner, Is.EqualTo(2.5f).Within(Tol));
            Assert.That(quarter.HiddenOuter, Is.EqualTo(1f).Within(Tol), "radius 3");
            Assert.That(quarter.HiddenInner, Is.EqualTo(0.5f).Within(Tol), "(2.5 - 2) / (3 - 2)");
            Assert.That(half.HiddenInner, Is.EqualTo(0f).Within(Tol), "radius 2");
            Assert.That(inHold.HiddenOuter, Is.EqualTo(1f).Within(Tol));
            Assert.That(inHold.HiddenInner, Is.EqualTo(0f).Within(Tol), "radius 1 is below the fade radius");
            Assert.That(release.HiddenOuter, Is.EqualTo(0f).Within(Tol), "radius 2");
        }

        [Test]
        public void HiddenReverseRingsFadeAsTheyGrow()
        {
            var timing = Timing(hidden: true, fadePoint: 0.5f);

            var quarter = Hold(4250.0, 5000, 8000, Untouched, true, timing);
            var half = Hold(4500.0, 5000, 8000, Untouched, true, timing);
            var release = Hold(7250.0, 5000, 8000, Untouched, true, timing);

            Assert.That(quarter.HiddenOuter, Is.EqualTo(0.5f).Within(Tol), "1 - 0.25 / 0.5");
            Assert.That(quarter.HiddenInner, Is.EqualTo(1f).Within(Tol), "radius 0");
            Assert.That(half.HiddenOuter, Is.EqualTo(0f).Within(Tol));
            Assert.That(release.Inner, Is.EqualTo(-0.25f).Within(Tol));
            Assert.That(release.HiddenInner, Is.EqualTo(0.5f).Within(Tol), "the magnitude of the negative radius counts");
            Assert.That(release.HiddenOuter, Is.EqualTo(0f).Within(Tol), "radius 1");
        }

        [Test]
        public void HiddenFactorsAreFullAfterTheReleaseAndWhenHiddenModeIsOff()
        {
            var hiddenAfter = Hold(8100.0, 5000, 8000, new HoldState(false, 5000, 8000, false), false, Timing(hidden: true));
            var plain = Hold(4500.0, 5000, 8000, Untouched, false, Timing());

            Assert.That(hiddenAfter.HiddenOuter, Is.EqualTo(1f));
            Assert.That(hiddenAfter.HiddenInner, Is.EqualTo(1f));
            Assert.That(plain.HiddenOuter, Is.EqualTo(1f));
            Assert.That(plain.HiddenInner, Is.EqualTo(1f));
        }

        [Test]
        public void HiddenForwardRingsAreSolidWhenTheFadeRadiusReachesTheStartScale()
        {
            var timing = Timing(hidden: true, fadePoint: 0.5f, startScale: 1f);

            var hold = Hold(5000.0, 5000, 8000, Untouched, false, timing);

            Assert.That(hold.HiddenOuter, Is.EqualTo(1f));
            Assert.That(hold.HiddenInner, Is.EqualTo(1f));
        }

        [Test]
        public void AHoldUsesTheChosenCurveForBothRings()
        {
            var cubic = Hold(7500.0, 5000, 8000, Untouched, false, Timing(ApproachEasing.CubicIn));
            var shortHold = Hold(4500.0, 5000, 5400, Untouched, false, Timing(ApproachEasing.CubicIn));

            Assert.That(cubic.Outer, Is.EqualTo(2.75f).Within(Tol), "3 - 2 * 0.125");
            Assert.That(shortHold.Inner, Is.EqualTo(2.75f).Within(Tol), "start ring at 0.5 of the approach");
            Assert.That(shortHold.Outer, Is.EqualTo(3f - 2f * 0.001f).Within(Tol), "release ring at 0.1 of the approach: 0.1 ^ 3 = 0.001");
        }
    }
}
