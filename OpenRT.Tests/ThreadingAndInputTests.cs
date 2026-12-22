using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;
using OpenRT.Configuration;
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

            runner.Start(ExecutionMode.MultiThreaded);
            HangGuard.Until(
                () => Volatile.Read(ref updateCount) > 0 && Volatile.Read(ref audioCount) > 0 && Volatile.Read(ref drawCount) > 0,
                "a tick of the update, audio and draw threads");

            runner.SetExecutionMode(ExecutionMode.SingleThreaded);
            int snapUpdate = updateCount;
            int snapDraw = drawCount;

            Thread.Sleep(30);
            Assert.That(updateCount, Is.EqualTo(snapUpdate)); // Stopped in background
            Assert.That(drawCount, Is.EqualTo(snapDraw));

            // SingleThread manual tick
            runner.SingleThreadUpdate(16.6);
            Assert.That(updateCount, Is.EqualTo(snapUpdate + 1));

            // Switching back restarts the background threads.
            runner.SetExecutionMode(ExecutionMode.MultiThreaded);
            HangGuard.Until(
                () => Volatile.Read(ref updateCount) > snapUpdate + 1 && Volatile.Read(ref drawCount) > snapDraw,
                "the update and draw threads to tick again");
        }
    }
}
