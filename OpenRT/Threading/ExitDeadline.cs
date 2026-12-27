using System;
using System.Threading;

namespace OpenRT.Threading
{
    /// <summary>
    /// Calls <c>end</c>, on a thread of its own, unless disposed within the limit. A thread that waits inside a driver or for a
    /// lock cannot be interrupted, so a wait that never returns ends only with the process.
    /// </summary>
    internal sealed class ExitDeadline : IDisposable
    {
        private const int Waiting = 0, Met = 1, Missed = 2;

        private readonly ManualResetEventSlim disposed = new();
        private readonly Thread watcher;
        private int state = Waiting;

        /// <param name="waitingFor">What the log names when the limit passes.</param>
        public ExitDeadline(TimeSpan limit, string waitingFor, Action end)
        {
            watcher = new Thread(() =>
            {
                if (disposed.Wait(limit) || Interlocked.CompareExchange(ref state, Missed, Waiting) != Waiting) return;
                Console.WriteLine($"[ERROR] ERR_CLOSE_TIMEOUT: still waiting for {waitingFor} after {limit.TotalSeconds:F1} s; ending the process");
                end();
            })
            {
                IsBackground = true,
                Name = "exit deadline"
            };
            watcher.Start();
        }

        public void Dispose()
        {
            bool inTime = Interlocked.CompareExchange(ref state, Met, Waiting) != Missed;
            disposed.Set();
            // An end that has begun is not raced: this thread stays here while it runs.
            if (!inTime) watcher.Join();
        }
    }
}
