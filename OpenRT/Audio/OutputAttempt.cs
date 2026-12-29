using System;
using System.Collections.Generic;
using System.Threading;

namespace OpenRT.Audio
{
    /// <summary>
    /// Opens or starts the sound output on a thread of its own, one attempt at a time, and keeps the calls to BASS that would
    /// be made meanwhile until the attempt's result is taken over.
    /// </summary>
    /// <remarks>
    /// A driver can take as long as it likes, and BASS does not say which of its calls wait while a device is being opened or
    /// started. So none that belongs to the output is made from <see cref="Begin"/> to <see cref="Take"/>, both of which
    /// belong to the update thread. <see cref="Do"/> may be called from any thread.
    /// </remarks>
    internal sealed class OutputAttempt
    {
        /// <param name="Ok">Whether BASS opened or started a device.</param>
        /// <param name="Reason">Why it did not, for the log. BASS keeps its errors for each thread.</param>
        /// <param name="Device">The device that was opened, and its name.</param>
        public sealed record Result(bool Ok, string Reason = "", int Device = 0, string DeviceName = "");

        private readonly object sync = new();
        private List<Action> kept = new();
        private volatile bool underWay;
        private volatile Result? result;

        /// <summary>Whether an attempt has begun whose result is not taken over yet.</summary>
        public bool UnderWay => underWay;

        /// <summary>Whether the thread of the attempt under way is still inside BASS.</summary>
        public bool Runs => underWay && result == null;

        /// <summary>Runs <paramref name="attempt"/> in the background, on a thread that never keeps the process alive.</summary>
        public void Begin(Func<Result> attempt)
        {
            if (underWay) throw new InvalidOperationException("an attempt is under way");
            result = null;
            lock (sync) underWay = true;
            new Thread(() =>
            {
                try
                {
                    result = attempt();
                }
                // An exception that left the thread would end the game.
                catch (Exception ex)
                {
                    result = new Result(false, ex.Message);
                }
            })
            { IsBackground = true, Name = "Sound output" }.Start();
        }

        /// <summary>Makes <paramref name="call"/> now, or as the result is taken over when an attempt is under way.</summary>
        public void Do(Action call)
        {
            lock (sync)
            {
                if (underWay)
                {
                    kept.Add(call);
                    return;
                }
            }
            call();
        }

        /// <summary>The result of a finished attempt, once, after the calls kept for it were made in their order; null without one.</summary>
        public Result? Take()
        {
            if (!underWay || result is not { } done) return null;
            while (true)
            {
                List<Action> calls;
                lock (sync)
                {
                    if (kept.Count == 0)
                    {
                        underWay = false;
                        return done;
                    }
                    calls = kept;
                    kept = new List<Action>();
                }
                foreach (var call in calls) call();
            }
        }
    }
}
