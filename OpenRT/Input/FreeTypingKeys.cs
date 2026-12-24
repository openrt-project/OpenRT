using System;
using System.Globalization;
using System.Text;
using Veldrid;

namespace OpenRT.Input
{
    /// <summary>
    /// Which keys the free typing key may be, what a bound key is called on screen, and how the original game's key names
    /// (the browser's <c>KeyboardEvent.key</c>) map onto OpenRT's keys.
    /// </summary>
    public static class FreeTypingKeys
    {
        /// <summary>The remark a waiting key-binding row shows after a refused key, until the wait ends.</summary>
        public static string RefusedNote => Texts.Settings.KeyUsedInPlay();

        /// <summary>
        /// Whether <paramref name="key"/> is one of the 30 keys of the playfield's three letter rows. Charts name their keys by
        /// QWERTY position whatever keyboard layout is chosen (see <see cref="OpenRT.Skinning.KeyboardLayout"/>), so these are the
        /// physical keys of the letter block.
        /// </summary>
        public static bool IsNoteKey(Key key) => key is >= Key.A and <= Key.Z or Key.Semicolon or Key.Comma or Key.Period or Key.Slash;

        /// <summary>
        /// Whether <paramref name="key"/> is a key the game already uses and the free typing key may not be: a note key, Esc (pause),
        /// ` (retry), Alt (volume), and F11 (window mode) and F12 (screenshot), which the input stack's root takes before any layer, so a
        /// binding to them could never act.
        /// </summary>
        public static bool IsRefused(Key key) => IsNoteKey(key) || key is Key.Escape or Key.Tilde or Key.AltLeft or Key.AltRight or Key.F11 or Key.F12;

        /// <summary>
        /// Whether <paramref name="key"/> clears a key-binding row instead of being bound: Backspace and Delete, the keys that erase
        /// text, which the free typing box needs for itself.
        /// </summary>
        public static bool IsClearKey(Key key) => key is Key.BackSpace or Key.Delete;

        /// <summary>
        /// Whether the free typing key may be <paramref name="key"/>: a named key (a saved number outside the enum is not one), not
        /// refused and not a key that clears the binding.
        /// </summary>
        public static bool IsBindable(Key key) => key != Key.Unknown && Enum.IsDefined(key) && !IsRefused(key) && !IsClearKey(key);

        /// <summary>The name a bound key shows on the settings button, such as "F2", "Enter" or "Left Shift".</summary>
        public static string NameOf(Key key)
        {
            switch (key)
            {
                case >= Key.Number0 and <= Key.Number9:
                    return ((char)('0' + (key - Key.Number0))).ToString();
                case >= Key.Keypad0 and <= Key.Keypad9:
                    return "Num " + (char)('0' + (key - Key.Keypad0));
                case Key.Minus: return "-";
                case Key.Plus: return "=";
                case Key.BracketLeft: return "[";
                case Key.BracketRight: return "]";
                case Key.BackSlash or Key.NonUSBackSlash: return "\\";
                case Key.Quote: return "'";
                case Key.Tilde: return "`";
                case Key.Semicolon: return ";";
                case Key.Comma: return ",";
                case Key.Period: return ".";
                case Key.Slash: return "/";
                case Key.BackSpace: return "Backspace";
                case Key.ShiftLeft: return "Left Shift";
                case Key.ShiftRight: return "Right Shift";
                case Key.ControlLeft: return "Left Ctrl";
                case Key.ControlRight: return "Right Ctrl";
                case Key.AltLeft: return "Left Alt";
                case Key.AltRight: return "Right Alt";
                case Key.WinLeft: return "Left Win";
                case Key.WinRight: return "Right Win";
                case Key.KeypadEnter: return "Num Enter";
                case Key.KeypadDivide: return "Num /";
                case Key.KeypadMultiply: return "Num *";
                case Key.KeypadDecimal: return "Num .";
            }

            string name = key.ToString();
            if (name.StartsWith("Keypad", StringComparison.Ordinal))
            {
                string rest = name["Keypad".Length..];
                return rest switch
                {
                    "Minus" or "Subtract" => "Num -",
                    "Plus" or "Add" => "Num +",
                    _ => "Num " + Spaced(rest)
                };
            }
            return Spaced(name);
        }

        /// <summary>
        /// The key the original game's key name stands for (<c>KeyboardEvent.key</c>: "Enter", "F2", "a", " "), or false when OpenRT
        /// cannot tell which key it is: a shifted digit symbol ("!" through ")", which depends on the keyboard layout), a modifier
        /// name that does not say which side, or a key OpenRT has no name for. Other shifted punctuation maps to its US-layout key
        /// (":" is the semicolon key). The result may still be refused (<see cref="IsBindable"/>).
        /// </summary>
        public static bool TryParseGameKey(string? name, out Key key)
        {
            key = Key.Unknown;
            if (string.IsNullOrEmpty(name)) return false;

            if (name.Length == 1)
            {
                char c = name[0];
                if (c is >= 'a' and <= 'z') key = Key.A + (c - 'a');
                else if (c is >= 'A' and <= 'Z') key = Key.A + (c - 'A');
                else if (c is >= '0' and <= '9') key = Key.Number0 + (c - '0');
                else key = c switch
                {
                    ' ' => Key.Space,
                    ';' or ':' => Key.Semicolon,
                    '\'' or '"' => Key.Quote,
                    ',' or '<' => Key.Comma,
                    '.' or '>' => Key.Period,
                    '/' or '?' => Key.Slash,
                    '\\' or '|' => Key.BackSlash,
                    '-' or '_' => Key.Minus,
                    '=' or '+' => Key.Plus,
                    '[' or '{' => Key.BracketLeft,
                    ']' or '}' => Key.BracketRight,
                    '`' or '~' => Key.Tilde,
                    _ => Key.Unknown
                };
                return key != Key.Unknown;
            }

            key = name switch
            {
                "Enter" => Key.Enter,
                "Tab" => Key.Tab,
                "Escape" => Key.Escape,
                "Backspace" => Key.BackSpace,
                "Delete" => Key.Delete,
                "Insert" => Key.Insert,
                "Home" => Key.Home,
                "End" => Key.End,
                "PageUp" => Key.PageUp,
                "PageDown" => Key.PageDown,
                "ArrowUp" => Key.Up,
                "ArrowDown" => Key.Down,
                "ArrowLeft" => Key.Left,
                "ArrowRight" => Key.Right,
                "CapsLock" => Key.CapsLock,
                "ContextMenu" => Key.Menu,
                _ => Key.Unknown
            };
            if (key != Key.Unknown) return true;

            // "F1" to "F24"; a name that is not a function key, or one this Veldrid has no key for, stays unknown.
            if (name.Length is 2 or 3 && name[0] == 'F' && int.TryParse(name.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int number)
                && number is >= 1 and <= 24 && Enum.TryParse(name, out Key function) && Enum.IsDefined(function))
            {
                key = function;
                return true;
            }
            return false;
        }

        // "PageUp" -> "Page Up".
        private static string Spaced(string pascal)
        {
            var text = new StringBuilder(pascal.Length + 2);
            for (int i = 0; i < pascal.Length; i++)
            {
                if (i > 0 && char.IsUpper(pascal[i]) && !char.IsUpper(pascal[i - 1])) text.Append(' ');
                text.Append(pascal[i]);
            }
            return text.ToString();
        }
    }
}
