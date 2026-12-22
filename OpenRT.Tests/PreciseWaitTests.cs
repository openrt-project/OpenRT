using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using NUnit.Framework;
using OpenRT.Threading;

namespace OpenRT.Tests
{
    [TestFixture]
    public class PreciseWaitTests
    {
        private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

        private static long In(double milliseconds) => Stopwatch.GetTimestamp() + (long)(milliseconds * Stopwatch.Frequency / 1000.0);

        // How late each of 60 waits ended, in milliseconds, earliest first.
        private static List<double> Lateness(double milliseconds)
        {
            using var wait = new PreciseWait();
            var late = new List<double>();
            for (int i = 0; i < 60; i++)
            {
                long deadline = In(milliseconds);
                wait.Until(deadline);
                late.Add(Ms(Stopwatch.GetTimestamp() - deadline));
            }

            late.Sort();
            return late;
        }

        [TestCase(0.05)]
        [TestCase(0.5)]
        [TestCase(1.0)]
        [TestCase(4.2)]
        public void AWaitNeverEndsEarlyNorAlwaysLate(double milliseconds)
        {
            // Earliest first: unless the wait itself is coarse, the least disturbed of 60 ends within half a millisecond.
            Assert.That(Lateness(milliseconds)[0], Is.InRange(0.0, 0.5));
        }

        [TestCase(0.05)]
        [TestCase(0.5)]
        [TestCase(1.0)]
        [TestCase(4.2)]
        [Category(SpeedClaims.Category), Explicit(SpeedClaims.Reason)]
        public void AWaitUsuallyEndsWithinHalfAMillisecond(double milliseconds)
        {
            var late = Lateness(milliseconds);
            // The median, because a busy test machine may take the processor away from any single wait.
            Assert.That(late[late.Count / 2], Is.LessThan(0.5));
        }

        [Test]
        public void AWaitLeavesTheProcessorFree()
        {
            if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux()) Assert.Ignore("no reading of a thread's processor time here");

            using var wait = new PreciseWait();
            var rounds = new List<string>();
            bool free = false;
            while (!free && rounds.Count < 3)
            {
                TimeSpan spinning = TimeSpan.Zero;
                TimeSpan waiting = TimeSpan.Zero;
                for (int turn = 0; turn < 5; turn++)
                {
                    TimeSpan before = ThreadProcessorTime();
                    long spinUntil = In(40.0);
                    while (Stopwatch.GetTimestamp() < spinUntil) Thread.SpinWait(20);
                    TimeSpan between = ThreadProcessorTime();
                    for (int i = 0; i < 4; i++) wait.Until(In(10.0));
                    spinning += between - before;
                    waiting += ThreadProcessorTime() - between;
                }

                rounds.Add($"waits {waiting.TotalMilliseconds:F0} ms, spins {spinning.TotalMilliseconds:F0} ms");
                free = waiting < spinning / 2;
            }

            // A busy machine gives a spinning thread only a part of a processor, so there is no fixed number of milliseconds
            // that tells a spin apart. The waits are held against spins of the same length, taken in turns with them: a wait
            // that spins costs about as much. Only this thread's processor time counts, whatever else the process is doing.
            Assert.That(free, Is.True, $"processor time per round: {string.Join("; ", rounds)}");
        }

        private static TimeSpan ThreadProcessorTime()
        {
            if (OperatingSystem.IsWindows())
            {
                // Windows counts both in units of 100 ns, which is what a TimeSpan tick is.
                if (!GetThreadTimes(GetCurrentThread(), out _, out _, out long kernel, out long user))
                    Assert.Fail($"GetThreadTimes failed with Windows error {Marshal.GetLastPInvokeError()}");
                return TimeSpan.FromTicks(kernel + user);
            }

            const int linuxThreadCpuTimeClock = 3;
            if (ClockGetTime(linuxThreadCpuTimeClock, out var time) != 0)
                Assert.Fail($"clock_gettime failed with error {Marshal.GetLastPInvokeError()}");
            return TimeSpan.FromTicks(time.Seconds * TimeSpan.TicksPerSecond + time.Nanoseconds / 100);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Timespec
        {
            public nint Seconds;
            public nint Nanoseconds;
        }

        [DllImport("libc", EntryPoint = "clock_gettime", SetLastError = true)]
        private static extern int ClockGetTime(int clock, out Timespec time);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentThread();

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetThreadTimes(IntPtr thread, out long created, out long exited, out long kernel, out long user);

        [Test]
        public void ADeadlineThatHasPassedReturnsAtOnce()
        {
            using var wait = new PreciseWait();

            TimeSpan AThousandPassedDeadlines()
            {
                long start = Stopwatch.GetTimestamp();
                for (int i = 0; i < 1000; i++) wait.Until(start - 1);
                return TimeSpan.FromMilliseconds(Ms(Stopwatch.GetTimestamp() - start));
            }

            // Waiting even a millisecond for each would take a second or more every time.
            var enough = TimeSpan.FromMilliseconds(100);
            Assert.That(Fastest.Of(5, enough, AThousandPassedDeadlines), Is.LessThan(enough));
        }

        [Test]
        public void CancellingEndsALongWait()
        {
            TimeSpan TimeToNoticeACancel()
            {
                using var cancel = new CancellationTokenSource();
                using var started = new ManualResetEventSlim();
                long returned = 0;
                var waiter = new Thread(() =>
                {
                    using var wait = new PreciseWait();
                    started.Set();
                    // Further off than the hang limit, so only the cancellation can end this wait inside it.
                    wait.Until(In(HangGuard.LimitMs * 2.0), cancel.Token);
                    returned = Stopwatch.GetTimestamp();
                })
                {
                    IsBackground = true
                };

                waiter.Start();
                HangGuard.Wait(started, "the wait to start");
                Thread.Sleep(30);
                long cancelled = Stopwatch.GetTimestamp();
                cancel.Cancel();
                Assert.That(waiter.Join(HangGuard.Limit), Is.True, HangGuard.Message("the cancelled wait to return"));
                return TimeSpan.FromMilliseconds(Ms(returned - cancelled));
            }

            // A wait that sleeps in long stretches notices only when a stretch ends, every time; the thread that owns it is
            // given two seconds to stop.
            var enough = TimeSpan.FromSeconds(1);
            Assert.That(Fastest.Of(5, enough, TimeToNoticeACancel), Is.LessThan(enough));
        }

        [Test]
        public void AThreadKeepsItsRateWhateverItsTicksCost()
        {
            const double periodMs = 20.0;
            const double costMs = 12.0;
            const int wantedOnTime = 10;
            const int mostTicks = 300;

            int ticks = 0;
            int onTime = 0;
            long last = 0;
            using var judged = new ManualResetEventSlim();
            var thread = new UpdateThread(_ =>
            {
                long begun = Stopwatch.GetTimestamp();
                // Waiting a whole period after each tick would never start one sooner than a period and a cost after the last.
                if (ticks > 0 && Ms(begun - last) < periodMs + costMs / 2) onTime++;
                last = begun;
                if (++ticks >= mostTicks || onTime >= wantedOnTime) judged.Set();
                // A tick that takes a good part of the period must not add to it.
                long busyUntil = In(costMs);
                while (Stopwatch.GetTimestamp() < busyUntil) Thread.SpinWait(10);
            }, 1000.0 / periodMs);

            long start = Stopwatch.GetTimestamp();
            thread.Start();
            HangGuard.Wait(judged, "enough ticks to judge the rate");
            thread.Stop();
            double due = Ms(Stopwatch.GetTimestamp() - start) / periodMs;

            Assert.That(ticks, Is.LessThanOrEqualTo(due + 2.0));
            Assert.That(onTime, Is.GreaterThanOrEqualTo(wantedOnTime), $"ticks a period apart, of {ticks}");
        }

        [Test]
        public void AThreadThatWasHeldUpDoesNotRushToCatchUp()
        {
            const int wantedTicks = 30;
            var starts = new List<long>();
            using var enough = new ManualResetEventSlim();
            var thread = new UpdateThread(_ =>
            {
                starts.Add(Stopwatch.GetTimestamp());
                if (starts.Count == 5) Thread.Sleep(200);
                if (starts.Count == wantedTicks) enough.Set();
            }, 100.0);

            thread.Start();
            HangGuard.Wait(enough, "the ticks after the hold-up");
            thread.Stop();

            // After the hold-up the ticks are a period apart again: catching up on 200 ms would put about 20 of them back to
            // back. A tick leaves the next one due at most a period in the past, so four gaps in a row span at least two
            // periods (20 ms) on any machine, and no four of them can all be under 5 ms.
            int run = 0;
            int longest = 0;
            for (int i = 6; i < starts.Count; i++)
            {
                run = Ms(starts[i] - starts[i - 1]) < 5.0 ? run + 1 : 0;
                longest = Math.Max(longest, run);
            }
            Assert.That(longest, Is.LessThanOrEqualTo(3));
        }
    }
}
