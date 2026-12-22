using System;
using System.Collections.Generic;

namespace OpenRT.Formats
{
    /// <summary>
    /// The names a Rhythm Typer skin file gives its key pictures in <c>keys</c>: <c>key-a</c> for one key,
    /// <c>key-down-a</c> for that key while it is held down, and <c>key-all</c> and <c>key-down-all</c> for every other key.
    /// </summary>
    public static class RtsKeyImages
    {
        public const string All = "key-all";
        public const string PressedAll = "key-down-all";

        private const string Prefix = "key-";
        private const string PressedPrefix = "key-down-";

        /// <summary>The name of the picture of key <paramref name="keyNumber"/> (<c>0..40</c>).</summary>
        public static string NameOf(int keyNumber, bool pressed) =>
            (pressed ? PressedPrefix : Prefix) + FormatKeys.ToRtsKey(keyNumber);

        /// <summary>
        /// Reads a single key's picture name. False for <see cref="All"/>, <see cref="PressedAll"/> and any name whose key
        /// is not one of the 41 written the way Rhythm Typer looks it up, in lower case.
        /// </summary>
        public static bool TryParse(string? name, out byte keyNumber, out bool pressed)
        {
            keyNumber = 0;
            pressed = false;
            if (name == null || !name.StartsWith(Prefix, StringComparison.Ordinal)) return false;
            pressed = name.StartsWith(PressedPrefix, StringComparison.Ordinal);
            string key = name[(pressed ? PressedPrefix : Prefix).Length..];
            return FormatKeys.TryFromRhythmTyper(key, out keyNumber)
                && string.Equals(FormatKeys.ToRtsKey(keyNumber), key, StringComparison.Ordinal);
        }

        /// <summary>
        /// The picture a skin's <paramref name="keys"/> table gives the key labelled <paramref name="label"/>, or null. The
        /// order is Rhythm Typer's: the key's pressed picture (only while pressed), the key's picture, the pressed picture of
        /// all keys (only while pressed), the picture of all keys. A key named without the <c>key-</c> prefix counts as the
        /// key's picture when the prefixed name is absent. The space bar takes no picture of all keys.
        /// </summary>
        public static string? Find(IReadOnlyDictionary<string, string> keys, string label, bool pressed)
        {
            ArgumentNullException.ThrowIfNull(keys);
            ArgumentNullException.ThrowIfNull(label);

            string key = label.ToLowerInvariant();
            if (key == FormatKeys.RtmSpaceKey) key = FormatKeys.RtsSpaceKey;

            if (pressed && Named(keys, PressedPrefix + key) is { } ownPressed) return ownPressed;
            if ((Named(keys, Prefix + key) ?? Named(keys, key)) is { } own) return own;
            if (key == FormatKeys.RtsSpaceKey) return null;
            if (pressed && Named(keys, PressedAll) is { } everyPressed) return everyPressed;
            return Named(keys, All);
        }

        private static string? Named(IReadOnlyDictionary<string, string> keys, string name) =>
            keys.TryGetValue(name, out string? file) && !string.IsNullOrEmpty(file) ? file : null;
    }
}
