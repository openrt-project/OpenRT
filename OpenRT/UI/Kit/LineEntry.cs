using System;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// The characters of a single-line field as they are typed: added at the end and erased from the end. They stay in one
    /// buffer, which <see cref="Clear"/> and <see cref="Take"/> wipe, and no earlier state is kept, so that a password typed
    /// here is forgotten once it is taken. The update thread writes it; the draw thread may read it while it does.
    /// </summary>
    public sealed class LineEntry
    {
        private readonly char[] chars;
        private volatile int length;

        public LineEntry(int maxLength)
        {
            if (maxLength <= 0) throw new ArgumentOutOfRangeException(nameof(maxLength), "ERR_LINE_ENTRY_MAX_LENGTH: maxLength must be positive");
            chars = new char[maxLength];
        }

        public int Length => length;

        public char this[int index] => chars[index];

        /// <summary>The typed characters as a string, which stays in memory: for what is no secret.</summary>
        public string Text => new(chars, 0, length);

        /// <summary>Adds a character. False for a control character and for one there is no room for.</summary>
        public bool Insert(char character)
        {
            int at = length;
            // The first half of a pair needs room for the second.
            int needed = char.IsHighSurrogate(character) ? 2 : 1;
            // The second half of a pair follows its first only, which was refused when there was no room for both.
            bool alone = char.IsLowSurrogate(character) && (at == 0 || !char.IsHighSurrogate(chars[at - 1]));
            if (char.IsControl(character) || alone || at + needed > chars.Length) return false;
            chars[at] = character;
            length = at + 1;
            return true;
        }

        /// <summary>Adds the first line of pasted text, as far as it has room.</summary>
        public void Paste(string text)
        {
            foreach (char character in text)
            {
                int needed = char.IsHighSurrogate(character) ? 2 : 1;
                // Nothing after what has no room is pasted, and a long clipboard is not walked for nothing.
                if (character is '\r' or '\n' || length + needed > chars.Length) break;
                Insert(character);
            }
        }

        /// <summary>Erases the last character, or with <paramref name="whole"/> everything.</summary>
        public void Backspace(bool whole = false)
        {
            int at = length;
            if (at == 0) return;
            int next = whole ? 0 : at - 1;
            if (next > 0 && char.IsLowSurrogate(chars[next]) && char.IsHighSurrogate(chars[next - 1])) next--;
            length = next;
            Array.Clear(chars, next, at - next);
        }

        public void Clear() => Backspace(whole: true);

        /// <summary>The typed characters, which are wiped here.</summary>
        public string Take()
        {
            string taken = Text;
            Clear();
            return taken;
        }

        // Never the characters, so that no log line or message holds them by accident.
        public override string ToString() => $"(a line of {length})";
    }
}
