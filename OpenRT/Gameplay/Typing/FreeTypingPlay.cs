namespace OpenRT.Gameplay.Typing
{
    /// <summary>
    /// What the free typing box holds. The update thread replaces the whole record on every change and the draw thread reads one
    /// snapshot of it, so a frame never sees a half-applied keystroke.
    /// </summary>
    /// <param name="IsOpen">Whether the box is shown and takes characters.</param>
    /// <param name="Text">What was typed since it opened; empty while it is closed.</param>
    public sealed record FreeTypingState(bool IsOpen, string Text)
    {
        public static readonly FreeTypingState Closed = new(false, "");
    }

    /// <summary>
    /// The unscored text box a player opens during a play with the free typing key: it takes the characters and Backspace
    /// while open and nothing else, and everything in it is lost when it closes. Whether it may open at a moment is the
    /// <see cref="TypingPlay"/>'s to say, since that depends on the typing sections. Every method runs on the update thread.
    /// </summary>
    public sealed class FreeTypingPlay
    {
        private volatile FreeTypingState state = FreeTypingState.Closed;

        public FreeTypingState State => state;

        public bool IsOpen => state.IsOpen;

        /// <summary>Opens the box empty; false when it already was open.</summary>
        public bool Open()
        {
            if (state.IsOpen) return false;
            state = new FreeTypingState(true, "");
            return true;
        }

        /// <summary>Closes the box and loses its text; nothing happens when it is closed.</summary>
        public void Close() => state = FreeTypingState.Closed;

        /// <summary>
        /// Adds <paramref name="character"/> to the text. A control character and half of a surrogate pair are dropped (a lone half
        /// cannot be drawn); any other character is kept, so a layout with accents types them. Returns whether it was added.
        /// </summary>
        public bool Type(char character)
        {
            var now = state;
            if (!now.IsOpen || char.IsControl(character) || char.IsSurrogate(character)) return false;
            state = now with { Text = now.Text + character };
            return true;
        }

        /// <summary>Removes the last character; false when the box is closed or empty.</summary>
        public bool Backspace()
        {
            var now = state;
            if (!now.IsOpen || now.Text.Length == 0) return false;
            state = now with { Text = now.Text[..^1] };
            return true;
        }

        /// <summary>Closes the box, as a retry or a new play does.</summary>
        public void Reset() => Close();
    }
}
