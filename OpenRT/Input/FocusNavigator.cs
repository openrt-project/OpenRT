using System;
using System.Collections.Generic;
using Veldrid;

namespace OpenRT.Input
{
    /// <summary>What a key press asks of the keyboard focus, the same on every screen.</summary>
    public enum FocusCommand
    {
        /// <summary>Not a focus key: the screen decides what it does.</summary>
        None,

        /// <summary>Tab: the next control.</summary>
        NextStop,

        /// <summary>Shift+Tab: the previous control.</summary>
        PreviousStop,

        /// <summary>Ctrl+Tab: the next section or page.</summary>
        NextSection,

        /// <summary>Ctrl+Shift+Tab: the previous section or page.</summary>
        PreviousSection,

        /// <summary>Enter or Space: use the focused control.</summary>
        Activate
    }

    /// <summary>
    /// The rules every screen's keyboard focus shares. A screen lists its controls in Tab order (a list of rows is one
    /// control, and the arrow keys move inside it) and asks here which one comes next; what it does with arrows, and how it
    /// draws the ring, stays its own. Nothing here holds state.
    /// </summary>
    public static class FocusNavigator
    {
        /// <summary>
        /// What <paramref name="key"/> with <paramref name="modifiers"/> asks of the focus. Alt+Tab belongs to the window
        /// manager and is no focus command.
        /// </summary>
        public static FocusCommand Classify(Key key, ModifierKeys modifiers)
        {
            if (modifiers.HasFlag(ModifierKeys.Alt)) return FocusCommand.None;
            bool shift = modifiers.HasFlag(ModifierKeys.Shift);
            switch (key)
            {
                case Key.Tab:
                    if (modifiers.HasFlag(ModifierKeys.Control)) return shift ? FocusCommand.PreviousSection : FocusCommand.NextSection;
                    return shift ? FocusCommand.PreviousStop : FocusCommand.NextStop;
                case Key.Enter:
                case Key.KeypadEnter:
                case Key.Space:
                    return FocusCommand.Activate;
                default:
                    return FocusCommand.None;
            }
        }

        /// <summary>
        /// The control after (<paramref name="direction"/> above zero) or before (below zero) <paramref name="current"/> in
        /// <paramref name="order"/>, wrapping at both ends. A <paramref name="current"/> that is not in the order, as when
        /// the page changed under the focus, enters at the first control going forward and at the last going back.
        /// </summary>
        public static T Next<T>(IReadOnlyList<T> order, T current, int direction)
        {
            if (order.Count == 0) throw new ArgumentException("ERR_FOCUS_ORDER_EMPTY: a focus order needs at least one control", nameof(order));
            int at = -1;
            for (int i = 0; i < order.Count; i++)
            {
                if (EqualityComparer<T>.Default.Equals(order[i], current))
                {
                    at = i;
                    break;
                }
            }
            if (at < 0) return direction < 0 ? order[order.Count - 1] : order[0];
            return order[Step(order.Count, at, direction)];
        }

        /// <summary>The index after or before <paramref name="index"/> among <paramref name="count"/> items, wrapping.</summary>
        public static int Step(int count, int index, int direction)
        {
            if (count <= 0) throw new ArgumentOutOfRangeException(nameof(count), "ERR_FOCUS_ORDER_EMPTY: nothing to step over");
            int by = direction < 0 ? -1 : 1;
            return ((index + by) % count + count) % count;
        }
    }
}
