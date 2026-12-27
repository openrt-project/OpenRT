using System;
using System.Threading;
using System.Threading.Tasks;

namespace OpenRT.Startup
{
    /// <summary>What a second start learns about the running game. The numbers go over the channel (<see cref="ShowChannel"/>).</summary>
    internal enum ShowAnswer : byte
    {
        /// <summary>No game was reached: it has just ended, or it could not open its channel.</summary>
        NotReached = 0,

        /// <summary>The game has asked the system to bring its window to the front.</summary>
        Shown = 1,

        /// <summary>The game is closing; its process ends once everything is saved.</summary>
        Closing = 2,

        /// <summary>The game is still starting; its window comes by itself.</summary>
        Starting = 3
    }

    /// <summary>
    /// Hands the wish of other starts to see the game's window from any thread to the one that owns the window.
    /// </summary>
    internal sealed class ShowRequests
    {
        private readonly object sync = new();
        private volatile TaskCompletionSource<ShowAnswer>? waiting;
        private volatile bool started;
        private bool closing;

        /// <summary>Whether somebody waits for the window's thread.</summary>
        internal bool IsAsked => waiting != null;

        /// <summary>
        /// Asks for the window. The task ends when the window's thread has acted, or when the game closes instead; at once in a game
        /// whose window's thread takes no wishes yet or no longer.
        /// </summary>
        public Task<ShowAnswer> Ask()
        {
            lock (sync)
            {
                if (closing) return Task.FromResult(ShowAnswer.Closing);
                if (!started) return Task.FromResult(ShowAnswer.Starting);
                // The answer goes out from another thread, so a slow asker never holds up the window's thread.
                waiting ??= new TaskCompletionSource<ShowAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
                return waiting.Task;
            }
        }

        /// <summary>
        /// Calls <paramref name="show"/> once for all who have asked; nothing happens when nobody has. The window's thread calls it
        /// again and again, and the first call says that the game has started.
        /// </summary>
        public void Take(Action show)
        {
            // Called about every millisecond, so the usual answer takes no lock.
            if (!started) started = true;
            if (waiting == null) return;
            if (TakeWaiting() is not { } asked) return;
            show();
            asked.SetResult(ShowAnswer.Shown);
        }

        /// <summary>Answers everybody who asks, from now on, that the game is closing.</summary>
        public void Close()
        {
            lock (sync) closing = true;
            TakeWaiting()?.SetResult(ShowAnswer.Closing);
        }

        private TaskCompletionSource<ShowAnswer>? TakeWaiting()
        {
            lock (sync)
            {
                var asked = waiting;
                waiting = null;
                return asked;
            }
        }
    }
}
