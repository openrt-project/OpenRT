using System.Diagnostics;

namespace OpenRT.Tests
{
    /// <summary>
    /// The one time limit of the tests. A test passes or fails by what the code does, never by how fast the machine is, so the
    /// only limit on the clock ends a test that would otherwise never finish. It stands far above what a busy build machine with
    /// a slow disk needs for the longest test, so reaching it means a hang.
    /// </summary>
    internal static class HangGuard
    {
        public const int LimitMs = 5 * 60 * 1000;

        // One fault can leave dozens of tests waiting for the same thing, and at five minutes each the build job would be
        // cancelled before it reports any of them. Once a wait has hung the run has failed, so the next ones give up sooner.
        // On a slow machine that can fail a healthy test as well, and the message of such a failure says so.
        private const int LimitAfterAHangMs = 10_000;

        private static volatile bool hung;

        /// <summary>How long a wait may take: <see cref="LimitMs"/>, or ten seconds once one wait of the run has hung.</summary>
        public static TimeSpan Limit => TimeSpan.FromMilliseconds(hung ? LimitAfterAHangMs : LimitMs);

        /// <summary>The failure message of a wait that reached <see cref="Limit"/>.</summary>
        public static string Message(string waitedFor) => Message(waitedFor, Limit);

        private static string Message(string waitedFor, TimeSpan waited) =>
            $"Hung: still waiting for {waitedFor} after {waited.TotalSeconds} seconds"
            + (waited.TotalMilliseconds <= LimitAfterAHangMs ? " (limit shortened: an earlier wait of this run hung)." : ".");

        /// <summary>Fails the test for a wait that took <paramref name="waited"/>, and shortens the limit for the rest of the run.</summary>
        public static void Fail(string waitedFor, TimeSpan waited)
        {
            hung = true;
            Assert.Fail(Message(waitedFor, waited));
        }

        /// <summary>Returns when <paramref name="condition"/> holds; fails the test when it never does.</summary>
        public static void Until(Func<bool> condition, string what)
        {
            var limit = Limit;
            var clock = Stopwatch.StartNew();
            while (!condition())
            {
                if (clock.Elapsed > limit) Fail(what, limit);
                Thread.Sleep(5);
            }
        }

        /// <summary>Returns when <paramref name="signal"/> is set; fails the test when it never is.</summary>
        public static void Wait(ManualResetEventSlim signal, string what)
        {
            var limit = Limit;
            if (!signal.Wait(limit)) Fail(what, limit);
        }

        /// <summary>Returns when every task has finished; fails the test when one never does.</summary>
        public static void Wait(string what, params Task[] tasks)
        {
            var limit = Limit;
            if (!Task.WaitAll(tasks, limit)) Fail(what, limit);
        }

        /// <summary>Completes as <paramref name="task"/> does; fails the test when it never does.</summary>
        public static async Task Within(Task task, string what)
        {
            var limit = Limit;
            try
            {
                await task.WaitAsync(limit).ConfigureAwait(false);
            }
            catch (TimeoutException) when (!task.IsCompleted)
            {
                Fail(what, limit);
            }
        }
    }

    /// <summary>
    /// For a fault that shows as time: code that is wrong takes at least a known time on every attempt, while a busy machine
    /// delays only some of them. So the fastest of several attempts tells the two apart on any machine.
    /// </summary>
    internal static class Fastest
    {
        /// <summary>
        /// Repeats <paramref name="measure"/> until one attempt takes less than <paramref name="enough"/> or
        /// <paramref name="attempts"/> are spent, and returns the shortest time measured.
        /// </summary>
        public static TimeSpan Of(int attempts, TimeSpan enough, Func<TimeSpan> measure)
        {
            TimeSpan fastest = measure();
            for (int attempt = 1; attempt < attempts && fastest >= enough; attempt++)
            {
                TimeSpan next = measure();
                if (next < fastest) fastest = next;
            }
            return fastest;
        }
    }

    /// <summary>
    /// For a test that changes a file while the game may be reading it. Windows refuses that for as long as the reader has the file
    /// open; Linux never does.
    /// </summary>
    internal static class WindowsFileLock
    {
        /// <summary>Repeats <paramref name="change"/> until the reader has let go. Runs it once, as it is, on other systems.</summary>
        public static void Retry(Action change)
        {
            var held = Stopwatch.StartNew();
            while (true)
            {
                try
                {
                    change();
                    return;
                }
                // The reader can hold the file for as long as the machine takes to read it; only a hang ends the wait.
                catch (Exception ex) when (OperatingSystem.IsWindows() && held.Elapsed < HangGuard.Limit && (ex is UnauthorizedAccessException or IOException))
                {
                    Thread.Sleep(5);
                }
            }
        }
    }

    /// <summary>
    /// The speed claims: tests that hold the code to a number of milliseconds. They say something only on a quiet machine of
    /// known speed, so each is marked <c>[Explicit]</c> and runs when asked for by this category (see docs/testing.md).
    /// </summary>
    internal static class SpeedClaims
    {
        public const string Category = "Performance";

        public const string Reason = "A speed claim: run it on a quiet machine with --filter TestCategory=" + Category + ".";
    }
}
