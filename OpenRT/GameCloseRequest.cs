using System;
using System.Threading;

namespace OpenRT
{
    // Closing the window while a ruleset is being edited: the editor asks about the edits first, as on any other way out of it.
    public partial class Game
    {
        /// <summary>
        /// How long a game that is asked to end may show no sign of it, in milliseconds. Past that, the close button ends it
        /// without the question, and SIGTERM ends the process.
        /// </summary>
        internal const long AnswerLimitMs = 10_000;

        /// <summary>The time in milliseconds <see cref="AnswerLimitMs"/> is measured by. It is never 0.</summary>
        internal Func<long> CloseClockMs { get; set; } = () => Environment.TickCount64;

        // Set by the window's thread, and taken by the next step of the update thread.
        private volatile bool closeRequested;
        // When the first request came that the player has seen no answer to, or 0.
        private long unansweredSince;
        // When the first SIGTERM came, or 0.
        private long signalledAt;

        // Update thread: the editor was asked to close for the end of the game, and its question may still be open.
        private bool closeAsked;
        private object? frameBeforeRequest;

        /// <summary>
        /// The player asks the window to close (window thread). The game ends, unless a ruleset is being edited: then the
        /// editor's question about unsaved edits decides. A further request ends the game only when the first has had no answer
        /// on screen for <see cref="AnswerLimitMs"/>, because then updating or drawing hangs.
        /// </summary>
        // It takes no lock: a thread that hangs may hold the editor's.
        internal void RequestToClose()
        {
            long now = CloseClockMs();
            long since = Volatile.Read(ref unansweredSince);
            if (rulesetEditor?.MayBeOpen != true || (since != 0 && now - since > AnswerLimitMs))
            {
                isRunning = false;
                return;
            }
            if (since == 0) Volatile.Write(ref unansweredSince, now);
            closeRequested = true;
        }

        /// <summary>The system asks the game to end (window thread). It waits for no answer.</summary>
        internal void QuitForTheSystem() => isRunning = false;

        /// <summary>
        /// SIGTERM asks the game to end (any thread, also while it closes). Whether the game takes it; a later one than
        /// <see cref="AnswerLimitMs"/> after the first is left to end the process, for a game that is stuck.
        /// </summary>
        internal bool QuitForSigterm()
        {
            long now = CloseClockMs();
            long first = Interlocked.CompareExchange(ref signalledAt, now, 0);
            QuitForTheSystem();
            return first == 0 || now - first <= AnswerLimitMs;
        }

        // Update thread, once a frame.
        private void AnswerCloseRequest()
        {
            if (closeRequested)
            {
                closeRequested = false;
                frameBeforeRequest = rulesetEditor.LastFrame;
                if (!closeAsked) rulesetEditor.RequestClose();
                closeAsked = true;
            }
            if (!closeAsked) return;
            if (rulesetEditor.HasDialog)
            {
                if (rulesetEditor.HasDrawnDialogSince(frameBeforeRequest)) Volatile.Write(ref unansweredSince, 0);
                return;
            }

            // "Keep editing" leaves the editor open, and the game with it.
            if (!rulesetEditor.IsOpen) isRunning = false;
            closeAsked = false;
            Volatile.Write(ref unansweredSince, 0);
        }
    }
}
