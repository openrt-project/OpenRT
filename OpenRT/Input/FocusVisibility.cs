using Veldrid;

namespace OpenRT.Input
{
    /// <summary>
    /// Whether the keyboard focus ring is drawn. The ring shows once the player navigates with the keyboard and goes away
    /// when the left button is pressed, so a click moves focus to what was clicked without marking it, and the next
    /// navigation key marks it again. One instance is shared by every screen, so the state follows the player from one
    /// screen to the next.
    /// <para>
    /// The update thread writes it and the draw thread reads it.
    /// </para>
    /// </summary>
    public sealed class FocusVisibility
    {
        private volatile bool visible;

        /// <summary>Whether the focus ring is drawn.</summary>
        public bool Visible => visible;

        /// <summary>Whether <paramref name="key"/> navigates or activates, as opposed to typing or a shortcut.</summary>
        public static bool IsNavigationKey(Key key) => key is
            Key.Tab or Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End or Key.PageUp or Key.PageDown
            or Key.Enter or Key.KeypadEnter or Key.Space;

        /// <summary>
        /// A key went down: a navigation key shows the ring, any other key leaves it as it is. A key held with Alt belongs to a
        /// window shortcut (Alt+Enter changes the window mode), not to the focus.
        /// </summary>
        public void NoteKey(Key key, ModifierKeys modifiers = ModifierKeys.None)
        {
            if (modifiers.HasFlag(ModifierKeys.Alt)) return;
            if (IsNavigationKey(key)) visible = true;
        }

        /// <summary>The left button went down (the only button the input stack routes): the ring is hidden until the next navigation key.</summary>
        public void NotePointerPress() => visible = false;
    }
}
