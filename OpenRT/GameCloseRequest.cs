using System;
using System.Runtime.InteropServices;

namespace OpenRT
{
    // Closing the window while a ruleset is being edited: the editor asks about the edits first, as on any other way out of it.
    public partial class Game
    {
        // Set by the window's thread, and taken by the next step of the update thread.
        private volatile bool closeRequested;
        // Update thread: the editor was asked to close for the end of the game, and its question may still be open.
        private bool closeAsked;

        /// <summary>
        /// The player asks the window to close (window thread). The game ends, unless a ruleset is being edited: then the
        /// editor's question about unsaved edits decides. A second request ends the game when the update thread has not taken
        /// the first, because then nothing can answer the question either.
        /// </summary>
        // It takes no lock: a thread that hangs may hold the editor's.
        internal void RequestToClose()
        {
            if (rulesetEditor?.MayBeOpen == true && !closeRequested) closeRequested = true;
            else isRunning = false;
        }

        /// <summary>The system asks the game to end (window thread). It waits for no answer.</summary>
        internal void QuitForTheSystem() => isRunning = false;

        // Linux and macOS end a session with SIGTERM, which cuts a process off where nothing takes it, without the closing
        // save. A second one still does, for a game that is stuck. Null on Windows, which has no such signal for a window.
        private PosixSignalRegistration? EndOnSigterm() => OperatingSystem.IsWindows()
            ? null
            : PosixSignalRegistration.Create(PosixSignal.SIGTERM, signal =>
            {
                signal.Cancel = isRunning;
                QuitForTheSystem();
            });

        // Update thread, once a frame.
        private void AnswerCloseRequest()
        {
            if (closeRequested)
            {
                closeRequested = false;
                if (!closeAsked) rulesetEditor.RequestClose();
                closeAsked = true;
            }
            if (!closeAsked || rulesetEditor.HasDialog) return;

            // "Keep editing" leaves the editor open, and the game with it.
            if (!rulesetEditor.IsOpen) isRunning = false;
            closeAsked = false;
        }
    }
}
