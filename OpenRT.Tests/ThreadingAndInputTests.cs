using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;
using OpenRT.Input;
using OpenRT.Threading;
using Veldrid;

namespace OpenRT.Tests
{
    [TestFixture]
    public class ThreadingAndInputTests
    {
        [Test]
        public void TestInputEventQueueEnqueueDequeue()
        {
            var queue = new InputEventQueue();
            queue.EnqueueKey(Key.A, true, ModifierKeys.None, 100.0);
            queue.EnqueueKey(Key.A, false, ModifierKeys.None, 150.0);

            var keys = new List<TimestampedKeyEvent>();
            var mouse = new List<TimestampedMouseEvent>();
            var scroll = new List<TimestampedScrollEvent>();

            queue.DequeueAll(keys, mouse, scroll);

            Assert.That(keys.Count, Is.EqualTo(2));
            Assert.That(keys[0].Key, Is.EqualTo(Key.A));
            Assert.That(keys[0].Down, Is.True);
            Assert.That(keys[0].TimestampMs, Is.EqualTo(100.0));
            Assert.That(keys[1].Down, Is.False);
            Assert.That(keys[1].TimestampMs, Is.EqualTo(150.0));
        }

        [Test]
        public void TestThreadRunnerLifecycle()
        {
            int updateCount = 0;
            int audioCount = 0;
            int drawCount = 0;

            using var runner = new ThreadRunner(
                _ => Interlocked.Increment(ref updateCount),
                _ => Interlocked.Increment(ref audioCount),
                _ => Interlocked.Increment(ref drawCount));

            runner.Start();
            HangGuard.Until(
                () => Volatile.Read(ref updateCount) > 0 && Volatile.Read(ref audioCount) > 0 && Volatile.Read(ref drawCount) > 0,
                "a tick of the update, audio and draw threads");

            runner.Dispose();
            int stoppedUpdate = updateCount;
            int stoppedDraw = drawCount;

            Thread.Sleep(30);
            Assert.That(updateCount, Is.EqualTo(stoppedUpdate));
            Assert.That(drawCount, Is.EqualTo(stoppedDraw));
        }
    }
}
