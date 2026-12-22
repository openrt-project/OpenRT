using System.Collections.Generic;
using System.Numerics;
using NUnit.Framework;
using OpenRT.Input;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>Pointer moves and button events share one queue, each with its own position and time.</summary>
    [TestFixture]
    public class PointerEventQueueTests
    {
        private static List<TimestampedMouseEvent> Drain(InputEventQueue queue)
        {
            var mouse = new List<TimestampedMouseEvent>();
            queue.DequeueAll(new List<TimestampedKeyEvent>(), mouse, new List<TimestampedScrollEvent>());
            return mouse;
        }

        [Test]
        public void MovesAndButtonsComeOutInTheOrderTheyHappened()
        {
            var queue = new InputEventQueue();

            queue.EnqueueMove(new Vector2(10f, 10f), 1.0);
            queue.EnqueueMouse(MouseButton.Left, true, new Vector2(10f, 10f), 2.0);
            queue.EnqueueMove(new Vector2(10f, 60f), 3.0);
            queue.EnqueueMouse(MouseButton.Left, false, new Vector2(10f, 60f), 4.0);

            var events = Drain(queue);

            Assert.That(events, Has.Count.EqualTo(4));
            Assert.That(events[0].Kind, Is.EqualTo(MouseEventKind.Move));
            Assert.That(events[1].Kind, Is.EqualTo(MouseEventKind.Button));
            Assert.That(events[1].Down, Is.True);
            Assert.That(events[2].Kind, Is.EqualTo(MouseEventKind.Move));
            Assert.That(events[3].Kind, Is.EqualTo(MouseEventKind.Button));
            Assert.That(events[3].Down, Is.False);
        }

        [Test]
        public void EveryEventKeepsItsOwnPositionAndTime()
        {
            var queue = new InputEventQueue();
            queue.EnqueueMove(new Vector2(10f, 10f), 1.0);
            queue.EnqueueMouse(MouseButton.Left, true, new Vector2(10f, 10f), 2.0);
            queue.EnqueueMove(new Vector2(10f, 60f), 3.0);
            queue.EnqueueMouse(MouseButton.Left, false, new Vector2(10f, 60f), 4.0);

            var events = Drain(queue);

            Assert.That(events[1].Position, Is.EqualTo(new Vector2(10f, 10f)), "the press is not stamped with the later position");
            Assert.That(events[2].Position, Is.EqualTo(new Vector2(10f, 60f)));
            Assert.That(events[3].Position, Is.EqualTo(new Vector2(10f, 60f)));
            Assert.That(events[0].TimestampMs, Is.EqualTo(1.0));
            Assert.That(events[2].TimestampMs, Is.EqualTo(3.0));
        }

        [Test]
        public void AButtonEventIsNotAMove()
        {
            var queue = new InputEventQueue();

            queue.EnqueueMouse(MouseButton.Right, true, Vector2.Zero, 0.0);

            var events = Drain(queue);
            Assert.That(events[0].Kind, Is.EqualTo(MouseEventKind.Button));
            Assert.That(events[0].Button, Is.EqualTo(MouseButton.Right));
        }
    }
}
