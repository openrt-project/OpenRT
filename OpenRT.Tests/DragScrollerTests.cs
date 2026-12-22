using System;
using System.Numerics;
using NUnit.Framework;
using OpenRT.Input;

namespace OpenRT.Tests
{
    [TestFixture]
    public class DragScrollerTests
    {
        private static Vector2 At(float y, float x = 100f) => new(x, y);

        [Test]
        public void APressThatStaysWithinTheThresholdIsAClick()
        {
            var drag = new DragScroller();
            drag.Press(At(200f), 0.0);

            Assert.That(drag.Move(At(200f + DragScroller.StartDistance), 20.0), Is.EqualTo(0f));
            Assert.That(drag.Phase, Is.EqualTo(DragPhase.Pressed));
            Assert.That(drag.Release(At(210f), 40.0), Is.EqualTo(DragOutcome.Click));
            Assert.That(drag.Phase, Is.EqualTo(DragPhase.Idle));
        }

        [Test]
        public void ThePressPointIsKeptForTheClick()
        {
            var drag = new DragScroller();

            drag.Press(At(200f, 321f), 0.0);
            drag.Move(At(203f, 330f), 10.0);

            Assert.That(drag.PressPoint, Is.EqualTo(At(200f, 321f)));
        }

        [Test]
        public void MovingFartherThanTheThresholdStartsADrag()
        {
            var drag = new DragScroller();
            drag.Press(At(200f), 0.0);

            drag.Move(At(200f + DragScroller.StartDistance + 1f), 20.0);

            Assert.That(drag.Phase, Is.EqualTo(DragPhase.Dragging));
        }

        [Test]
        public void TheListFollowsThePointerFromWhereTheDragStarted()
        {
            var drag = new DragScroller();
            drag.Press(At(200f), 0.0);

            float first = drag.Move(At(215f), 20.0);
            float second = drag.Move(At(240f), 40.0);

            // The drag starts at the threshold, 10 past the press: 5 more up to 215, then 25 more up to 240.
            Assert.That(first, Is.EqualTo(5f).Within(1e-4f));
            Assert.That(second, Is.EqualTo(25f).Within(1e-4f));
        }

        [Test]
        public void ADragUpwardReturnsNegativeDistances()
        {
            var drag = new DragScroller();
            drag.Press(At(500f), 0.0);

            float first = drag.Move(At(480f), 20.0);
            float second = drag.Move(At(450f), 40.0);

            Assert.That(first, Is.EqualTo(-10f).Within(1e-4f));
            Assert.That(second, Is.EqualTo(-30f).Within(1e-4f));
        }

        [Test]
        public void OnlyMovementAlongTheAxisCounts()
        {
            var drag = new DragScroller();
            drag.Press(At(200f, 100f), 0.0);

            float delta = drag.Move(At(203f, 600f), 20.0);

            Assert.That(delta, Is.EqualTo(0f));
            Assert.That(drag.Phase, Is.EqualTo(DragPhase.Pressed));
            Assert.That(drag.Release(At(203f, 600f), 40.0), Is.EqualTo(DragOutcome.Click));
        }

        [Test]
        public void ADragNeverClicks()
        {
            var drag = new DragScroller();
            drag.Press(At(200f), 0.0);
            drag.Move(At(260f), 20.0);
            drag.Move(At(200f), 40.0);

            // Back at the press point, the press has still been a drag.
            Assert.That(drag.Release(At(200f), 400.0), Is.EqualTo(DragOutcome.Dragged));
        }

        [Test]
        public void AFastReleaseGlidesWithTheSpeedOfTheDrag()
        {
            var drag = new DragScroller();
            drag.Press(At(200f), 0.0);
            for (int i = 1; i <= 10; i++) drag.Move(At(200f + i * 20f), i * 10.0);

            var outcome = drag.Release(At(400f), 100.0);

            Assert.That(outcome, Is.EqualTo(DragOutcome.Dragged));
            Assert.That(drag.Phase, Is.EqualTo(DragPhase.Gliding));
            // 20 units every 10 ms.
            Assert.That(drag.GlideSpeed, Is.EqualTo(2f).Within(0.05f));
        }

        [Test]
        public void ADragUpwardGlidesUpward()
        {
            var drag = new DragScroller();
            drag.Press(At(800f), 0.0);
            for (int i = 1; i <= 10; i++) drag.Move(At(800f - i * 20f), i * 10.0);

            drag.Release(At(600f), 100.0);

            Assert.That(drag.GlideSpeed, Is.LessThan(0f));
            Assert.That(drag.Advance(16.0), Is.LessThan(0f));
        }

        [Test]
        public void AReleaseAfterAPauseDoesNotGlide()
        {
            var drag = new DragScroller();
            drag.Press(At(200f), 0.0);
            for (int i = 1; i <= 10; i++) drag.Move(At(200f + i * 20f), i * 10.0);

            drag.Release(At(400f), 600.0);

            Assert.That(drag.Phase, Is.EqualTo(DragPhase.Idle));
        }

        [Test]
        public void ASlowDragDoesNotGlide()
        {
            var drag = new DragScroller();
            drag.Press(At(200f), 0.0);
            for (int i = 1; i <= 10; i++) drag.Move(At(200f + i * 2f + 10f), i * 20.0);

            drag.Release(At(230f), 220.0);

            Assert.That(drag.Phase, Is.EqualTo(DragPhase.Idle));
        }

        [Test]
        public void TheGlideSlowsDownExponentially()
        {
            var drag = FlickedDown();
            float start = drag.GlideSpeed;

            drag.Advance(200.0);

            Assert.That(drag.GlideSpeed, Is.EqualTo(start * (float)Math.Exp(-200.0 / DragScroller.GlideTimeConstantMs)).Within(start * 0.001f));
        }

        [Test]
        public void TheDistanceCoveredDoesNotDependOnTheFrameSize()
        {
            var steps = FlickedDown();
            var whole = FlickedDown();

            float stepped = 0f;
            for (int i = 0; i < 25; i++) stepped += steps.Advance(10.0);
            float single = whole.Advance(250.0);

            Assert.That(stepped, Is.EqualTo(single).Within(single * 0.001f));
        }

        [Test]
        public void TheGlideEndsAtRest()
        {
            var drag = FlickedDown();

            for (int i = 0; i < 1000 && drag.Phase == DragPhase.Gliding; i++) drag.Advance(16.0);

            Assert.That(drag.Phase, Is.EqualTo(DragPhase.Idle));
            Assert.That(drag.Advance(16.0), Is.EqualTo(0f));
        }

        [Test]
        public void AStalledFrameDoesNotThrowTheListFurther()
        {
            var longStall = FlickedDown();
            var quarterSecond = FlickedDown();

            Assert.That(longStall.Advance(10000.0), Is.EqualTo(quarterSecond.Advance(250.0)).Within(1e-3f));
        }

        [Test]
        public void ThePeakGlideSpeedIsCapped()
        {
            var drag = new DragScroller();
            drag.Press(At(0f), 0.0);
            drag.Move(At(100f), 5.0);
            drag.Move(At(5000f), 10.0);

            drag.Release(At(5000f), 10.0);

            Assert.That(drag.GlideSpeed, Is.EqualTo(DragScroller.MaximumSpeed));
        }

        [Test]
        public void APressOnAGlidingListStopsItAndClicksNothing()
        {
            var drag = FlickedDown();
            Assert.That(drag.Phase, Is.EqualTo(DragPhase.Gliding));

            drag.Press(At(300f), 500.0);

            Assert.That(drag.Phase, Is.EqualTo(DragPhase.Pressed));
            Assert.That(drag.Advance(16.0), Is.EqualTo(0f));
            Assert.That(drag.Release(At(300f), 520.0), Is.EqualTo(DragOutcome.Stopped));
        }

        [Test]
        public void APressThatStoppedAGlideCanStillBecomeADrag()
        {
            var drag = FlickedDown();
            drag.Press(At(300f), 500.0);

            drag.Move(At(340f), 520.0);

            Assert.That(drag.Phase, Is.EqualTo(DragPhase.Dragging));
            Assert.That(drag.Release(At(340f), 700.0), Is.EqualTo(DragOutcome.Dragged));
        }

        [Test]
        public void TheNextPressAfterAStoppingPressClicksAgain()
        {
            var drag = FlickedDown();
            drag.Press(At(300f), 500.0);
            drag.Release(At(300f), 520.0);

            drag.Press(At(300f), 800.0);

            Assert.That(drag.Release(At(300f), 820.0), Is.EqualTo(DragOutcome.Click));
        }

        [Test]
        public void StopGlideEndsAGlideButNotADrag()
        {
            var gliding = FlickedDown();
            gliding.StopGlide();
            Assert.That(gliding.Phase, Is.EqualTo(DragPhase.Idle));

            var dragging = new DragScroller();
            dragging.Press(At(200f), 0.0);
            dragging.Move(At(260f), 10.0);
            dragging.StopGlide();
            Assert.That(dragging.Phase, Is.EqualTo(DragPhase.Dragging));
        }

        [Test]
        public void CancelForgetsEverything()
        {
            var drag = FlickedDown();

            drag.Cancel();

            Assert.That(drag.Phase, Is.EqualTo(DragPhase.Idle));
            Assert.That(drag.Release(At(0f), 0.0), Is.EqualTo(DragOutcome.None));
        }

        [Test]
        public void MovesAtOneInstantGiveNoSpeedAndNoGlide()
        {
            var drag = new DragScroller();
            drag.Press(At(200f), 0.0);
            drag.Move(At(260f), 500.0);
            drag.Move(At(300f), 500.0);

            drag.Release(At(300f), 500.0);

            Assert.That(drag.Phase, Is.EqualTo(DragPhase.Idle), "a span of no time has no speed to glide with");
        }

        [Test]
        public void ANaNPointIsIgnored()
        {
            var drag = new DragScroller();
            drag.Press(At(float.NaN), 0.0);
            Assert.That(drag.Phase, Is.EqualTo(DragPhase.Idle));

            drag.Press(At(200f), 0.0);
            Assert.That(drag.Move(At(float.NaN), 10.0), Is.EqualTo(0f));
            drag.Move(At(260f), 20.0);
            Assert.That(drag.Move(At(float.NaN), 30.0), Is.EqualTo(0f));
            Assert.That(drag.Release(At(float.NaN), 40.0), Is.EqualTo(DragOutcome.Dragged));
        }

        [Test]
        public void ANaNElapsedTimeCountsAsNoTime()
        {
            var drag = FlickedDown();
            float speed = drag.GlideSpeed;

            Assert.That(drag.Advance(double.NaN), Is.EqualTo(0f));

            Assert.That(drag.GlideSpeed, Is.EqualTo(speed));
            Assert.That(drag.Advance(16.0), Is.Not.NaN);
        }

        [Test]
        public void MovingAndReleasingWithoutAPressDoNothing()
        {
            var drag = new DragScroller();

            Assert.That(drag.Move(At(300f), 10.0), Is.EqualTo(0f));
            Assert.That(drag.Release(At(300f), 20.0), Is.EqualTo(DragOutcome.None));
            Assert.That(drag.Advance(16.0), Is.EqualTo(0f));
        }

        private static DragScroller FlickedDown()
        {
            var drag = new DragScroller();
            drag.Press(At(200f), 0.0);
            for (int i = 1; i <= 10; i++) drag.Move(At(200f + i * 20f), i * 10.0);
            drag.Release(At(400f), 100.0);
            return drag;
        }
    }
}
