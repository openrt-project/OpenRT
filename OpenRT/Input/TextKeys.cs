using Veldrid;

namespace OpenRT.Input
{
    /// <summary>
    /// Which keys take part in typing text. The window reports a typed character as a key press and then the character
    /// itself, so a field being typed in must not treat the press of a character key, or of a modifier held for it, as the
    /// player leaving the field.
    /// </summary>
    public static class TextKeys
    {
        /// <summary>Whether <paramref name="key"/> is held only to change what another key types or does.</summary>
        public static bool IsModifier(Key key) => key is Key.ShiftLeft or Key.ShiftRight or Key.ControlLeft or Key.ControlRight
            or Key.AltLeft or Key.AltRight or Key.WinLeft or Key.WinRight or Key.CapsLock or Key.NumLock or Key.ScrollLock;

        /// <summary>Whether <paramref name="key"/> is one that types a character: a letter, a digit or a punctuation key, on the main block or the keypad.</summary>
        public static bool ProducesText(Key key) =>
            key == Key.KeypadMinus || key == Key.KeypadSubtract || key == Key.KeypadPlus || key == Key.KeypadAdd
            || key is >= Key.A and <= Key.Z
                or >= Key.Number0 and <= Key.Number9
                or >= Key.Keypad0 and <= Key.Keypad9
                or Key.Space or Key.Tilde or Key.Minus or Key.Plus or Key.BracketLeft or Key.BracketRight or Key.Semicolon
                or Key.Quote or Key.Comma or Key.Period or Key.Slash or Key.BackSlash or Key.NonUSBackSlash
                or Key.KeypadDivide or Key.KeypadMultiply or Key.KeypadDecimal;
    }
}
