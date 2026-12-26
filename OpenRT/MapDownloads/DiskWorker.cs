using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace OpenRT.MapDownloads
{
    /// <summary>
    /// Work on files that neither the update nor the draw thread may wait for. One piece runs at a time, in the order it was
    /// given, so a file removed after it was written stays removed. Giving work returns at once and is safe from any thread.
    /// </summary>
    internal sealed class DiskWorker
    {
        private readonly object gate = new();
        private readonly Action<string> log;
        private Task last = Task.CompletedTask;

        public DiskWorker(Action<string> log) => this.log = log;

        /// <summary>Queues <paramref name="work"/>; the task ends once it has run, and fails as it did.</summary>
        public Task Run(Action work)
        {
            lock (gate)
            {
                return last = last.ContinueWith(_ => work(), CancellationToken.None, TaskContinuationOptions.DenyChildAttach,
                    TaskScheduler.Default);
            }
        }

        /// <summary>Queues work nobody waits for; a file that cannot be used is one line in the log.</summary>
        public void Post(Action work) => Run(() =>
        {
            try
            {
                work();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log($"[WARN] ERR_MAPS_DISK: {ex.Message}");
            }
        });

        /// <summary>Waits for the work given so far, at most <paramref name="limit"/>. For the end of the game.</summary>
        public bool Finish(TimeSpan limit)
        {
            Task pending;
            lock (gate) pending = last;
            // Waiting for any of one task, so that a failed one, which was logged or awaited, does not throw here.
            return Task.WaitAny(new[] { pending }, limit) == 0;
        }
    }
}
