using System.Collections.Generic;
using Veldrid;

namespace OpenRT.Input
{
    /// <summary>
    /// Tells which of the characters one window pump produced came from a held key's auto-repeat. The window reports typed
    /// characters apart from key events, and a held key repeats both, so a repeated character is recognised by the repeated
    /// key press that produced it: the pump's text-producing key presses and its characters come in the same order, one
    /// character per press. The pairing is a heuristic with known gaps: a character typed with Alt or Control held (AltGr on
    /// Windows, Option on macOS) has no text-producing press to pair with, so it counts as fresh and its auto-repeats are not
    /// filtered; and a held key that types nothing in a pump (a dead key) can pair with a fresh character of another key.
    /// </summary>
    public static class TextRepeat
    {
        /// <summary>
        /// Whether each of the <paramref name="characterCount"/> characters of a pump is an auto-repeat. A character with no
        /// text-producing key press left to pair with (a dead key or an input method composing) counts as a fresh press.
        /// </summary>
        public static bool[] Of(IReadOnlyList<TimestampedKeyEvent> keyEvents, int characterCount)
        {
            var repeats = new bool[characterCount];
            int next = 0;
            for (int i = 0; i < keyEvents.Count && next < characterCount; i++)
            {
                var e = keyEvents[i];
                if (!e.Down || !ProducesText(e.Key, e.Modifiers)) continue;
                repeats[next++] = e.Repeat;
            }
            return repeats;
        }

        /// <summary>Whether pressing <paramref name="key"/> with <paramref name="modifiers"/> types a character: a printable key with no Control, Alt or Gui held.</summary>
        public static bool ProducesText(Key key, ModifierKeys modifiers)
        {
            if ((modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Gui)) != 0) return false;
            if (key == Key.KeypadMinus || key == Key.KeypadSubtract || key == Key.KeypadPlus || key == Key.KeypadAdd) return true;
            return key switch
            {
                >= Key.A and <= Key.Z => true,
                >= Key.Number0 and <= Key.Number9 => true,
                >= Key.Keypad0 and <= Key.Keypad9 => true,
                Key.Space or Key.Tilde or Key.Minus or Key.Plus or Key.BracketLeft or Key.BracketRight or Key.Semicolon
                    or Key.Quote or Key.Comma or Key.Period or Key.Slash or Key.BackSlash or Key.NonUSBackSlash => true,
                Key.KeypadDecimal or Key.KeypadDivide or Key.KeypadMultiply => true,
                _ => false
            };
        }
    }
}
