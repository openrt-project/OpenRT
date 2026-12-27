namespace OpenRT
{
    // Closing the window while a ruleset is being edited: the editor asks about the edits first, as on any other way out of it.
    public partial class Game
    {
        // Set by the window's thread and answered on the update thread.
        private volatile bool closeRequested;
        private bool closeAsked;

        /// <summary>
        /// The player or the system asks the window to close (window thread). The game ends, unless a ruleset has edits that are
        /// not saved: then the editor's question decides. One press of the close button can report itself twice, so a request
        /// that comes while the question is open is no answer to it.
        /// </summary>
        internal void RequestToClose()
        {
            if (rulesetEditor is { IsOpen: true } editor && (editor.IsDirty || editor.IsEditingField || editor.HasColourPicker))
                closeRequested = true;
            else
                isRunning = false;
        }

        // Update thread, once a frame.
        private void AnswerCloseRequest()
        {
            if (!closeRequested) return;
            if (!closeAsked)
            {
                closeAsked = true;
                rulesetEditor.RequestClose();
            }
            if (rulesetEditor.HasDialog) return;

            // "Keep editing" leaves the editor open, and the game with it.
            if (!rulesetEditor.IsOpen) isRunning = false;
            closeAsked = false;
            closeRequested = false;
        }
    }
}
