using System;
using OpenRT.Beatmaps;
using OpenRT.Skinning;

namespace OpenRT.Formats
{
    /// <summary>
    /// Converts between the 41 positional key numbers (<c>0..40</c>) shared by OpenRT formats and the text
    /// representations used by Rhythm Typer (<c>.rtm</c>/<c>.rtr</c>/<c>.rts</c>) and OpenRT's playfield.
    /// </summary>
    public static class FormatKeys
    {
        /// <summary>Total number of positional keys in OpenRT Typing formats.</summary>
        public const int KeyCount = 41;

        /// <summary>Minimum lane count supported for VSRG charts.</summary>
        public const int MinVsrgKeyCount = KeymodeKey.MinVsrgKeyCount;

        /// <summary>Maximum lane count supported for VSRG charts.</summary>
        public const int MaxVsrgKeyCount = KeymodeKey.MaxVsrgKeyCount;

        /// <summary>Positional key number of the space bar.</summary>
        public const byte SpaceKey = 40;

        /// <summary>Number-row keys corresponding to positional numbers <c>30..39</c>.</summary>
        public const string NumberRowKeys = "1234567890";

        public const string RtmSpaceKey = " ";
        public const string RtsSpaceKey = "space";
        public const string PlayfieldSpaceKey = "SPACE";

        private static readonly string[] RtmKeys = BuildRtmKeys();
        private static readonly string[] RtsKeys = BuildRtsKeys();
        private static readonly string[] PlayfieldKeys = BuildPlayfieldKeys();

        /// <summary>Whether <paramref name="keyNumber"/> lies within <c>0..40</c>.</summary>
        public static bool IsValidKey(int keyNumber) => (uint)keyNumber < KeyCount;

        /// <summary>Whether <paramref name="keyCount"/> lies within the VSRG range <c>1..18</c>.</summary>
        public static bool IsValidVsrgKeyCount(int keyCount) =>
            keyCount is >= MinVsrgKeyCount and <= MaxVsrgKeyCount;

        /// <summary>Whether <paramref name="column"/> lies within <c>0..keyCount-1</c> for a valid VSRG lane count.</summary>
        public static bool IsValidVsrgColumn(int column, int keyCount) =>
            IsValidVsrgKeyCount(keyCount) && (uint)column < (uint)keyCount;

        /// <summary>Whether <paramref name="keyNumber"/> is valid for the given <paramref name="mode"/> and <paramref name="keyCount"/>.</summary>
        public static bool IsValidKeyForMode(GameMode mode, int keyCount, int keyNumber) => mode switch
        {
            GameMode.Typing => IsValidKey(keyNumber),
            GameMode.Vsrg => IsValidVsrgColumn(keyNumber, keyCount),
            _ => false
        };

        /// <summary>
        /// Parses any supported key representation (Rhythm Typer <c>.rtm</c>/<c>.rtr</c>/<c>.rts</c> or OpenRT
        /// playfield) into a key number (<c>0..40</c>), matching letters and <c>"space"</c> case-insensitively.
        /// </summary>
        public static bool TryParse(string? key, out byte keyNumber)
        {
            keyNumber = 0;
            if (string.IsNullOrEmpty(key))
                return false;

            if (key.Length == 1)
            {
                if (key[0] == ' ')
                {
                    keyNumber = SpaceKey;
                    return true;
                }

                if (KeyboardLayout.TryGetChartPosition(key, out int row, out int column))
                {
                    keyNumber = (byte)(row * KeyboardLayout.ColumnCount + column);
                    return true;
                }

                int numberIndex = NumberRowKeys.IndexOf(key[0]);
                if (numberIndex >= 0)
                {
                    keyNumber = (byte)(KeyboardLayout.KeyCount + numberIndex);
                    return true;
                }

                return false;
            }

            if (string.Equals(key, RtsSpaceKey, StringComparison.OrdinalIgnoreCase))
            {
                keyNumber = SpaceKey;
                return true;
            }

            return false;
        }

        /// <summary>Parses a Rhythm Typer key (<c>.rtm</c>, <c>.rtr</c>, or <c>.rts</c>) into <c>0..40</c>.</summary>
        public static bool TryFromRhythmTyper(string? key, out byte keyNumber) => TryParse(key, out keyNumber);

        /// <summary>Parses an OpenRT playfield key name (<c>"SPACE"</c>, uppercase/lowercase letter, or digit) into <c>0..40</c>.</summary>
        public static bool TryFromPlayfield(string? key, out byte keyNumber) => TryParse(key, out keyNumber);

        /// <summary>Parses a Rhythm Typer key into <c>0..40</c>, throwing if outside the 41 keys.</summary>
        public static byte FromRhythmTyper(string? key) =>
            TryFromRhythmTyper(key, out byte keyNumber)
                ? keyNumber
                : throw new ArgumentException($"ERR_FORMAT_KEY_INVALID: '{key}' is not one of the 41 keys.", nameof(key));

        /// <summary>Parses an OpenRT playfield key name into <c>0..40</c>, throwing if outside the 41 keys.</summary>
        public static byte FromPlayfield(string? key) =>
            TryFromPlayfield(key, out byte keyNumber)
                ? keyNumber
                : throw new ArgumentException($"ERR_FORMAT_KEY_INVALID: '{key}' is not one of the 41 keys.", nameof(key));

        /// <summary>Formats <paramref name="keyNumber"/> (<c>0..40</c>) for <c>.rtm</c> export (space is <c>" "</c>).</summary>
        public static string ToRtmKey(int keyNumber) => RtmKeys[ValidateKeyIndex(keyNumber)];

        /// <summary>Formats <paramref name="keyNumber"/> (<c>0..40</c>) for <c>.rtr</c> export (space is <c>" "</c>).</summary>
        public static string ToRtrKey(int keyNumber) => RtmKeys[ValidateKeyIndex(keyNumber)];

        /// <summary>Formats <paramref name="keyNumber"/> (<c>0..40</c>) for <c>.rts</c> export (space is <c>"space"</c>).</summary>
        public static string ToRtsKey(int keyNumber) => RtsKeys[ValidateKeyIndex(keyNumber)];

        /// <summary>Formats <paramref name="keyNumber"/> (<c>0..40</c>) for OpenRT's playfield (<c>"SPACE"</c>, uppercase letters, digits).</summary>
        public static string ToPlayfieldKey(int keyNumber) => PlayfieldKeys[ValidateKeyIndex(keyNumber)];

        private static int ValidateKeyIndex(int keyNumber)
        {
            if ((uint)keyNumber >= KeyCount)
                throw new ArgumentOutOfRangeException(nameof(keyNumber), keyNumber, $"ERR_FORMAT_KEY_OUT_OF_RANGE: key number must be 0 to {KeyCount - 1}, got {keyNumber}.");
            return keyNumber;
        }

        private static string[] BuildRtmKeys()
        {
            var keys = new string[KeyCount];
            for (int i = 0; i < KeyboardLayout.KeyCount; i++)
                keys[i] = KeyboardLayout.ChartKeyAt(i / KeyboardLayout.ColumnCount, i % KeyboardLayout.ColumnCount);
            for (int i = 0; i < NumberRowKeys.Length; i++)
                keys[KeyboardLayout.KeyCount + i] = NumberRowKeys[i].ToString();
            keys[SpaceKey] = RtmSpaceKey;
            return keys;
        }

        private static string[] BuildRtsKeys()
        {
            var keys = BuildRtmKeys();
            keys[SpaceKey] = RtsSpaceKey;
            return keys;
        }

        private static string[] BuildPlayfieldKeys()
        {
            var keys = new string[KeyCount];
            for (int i = 0; i < KeyboardLayout.KeyCount; i++)
                keys[i] = KeyboardLayout.ChartKeyAt(i / KeyboardLayout.ColumnCount, i % KeyboardLayout.ColumnCount).ToUpperInvariant();
            for (int i = 0; i < NumberRowKeys.Length; i++)
                keys[KeyboardLayout.KeyCount + i] = NumberRowKeys[i].ToString();
            keys[SpaceKey] = PlayfieldSpaceKey;
            return keys;
        }
    }
}
