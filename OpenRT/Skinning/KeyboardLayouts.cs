using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace OpenRT.Skinning
{
    /// <summary>
    /// A player-made keyboard layout in the shape Rhythm Typer saves it, so an exported layout loads as it is. It is only a
    /// stored record: <see cref="KeyboardLayouts.Resolve"/> checks it and turns it into a <see cref="KeyboardLayout"/>.
    /// </summary>
    public sealed class CustomKeyboardLayout
    {
        [JsonProperty("name")]
        public string Name { get; set; } = "";

        [JsonProperty("description")]
        public string Description { get; set; } = "";

        /// <summary>The characters the player types, as 3 rows of 10 single-character strings.</summary>
        [JsonProperty("rows")]
        public string[][] Rows { get; set; } = Array.Empty<string[]>();

        /// <summary>The labels drawn on the keys, as 3 rows of 10 single-character strings; a single space draws no label.</summary>
        [JsonProperty("displayRows")]
        public string[][] DisplayRows { get; set; } = Array.Empty<string[]>();

        /// <summary>When the layout was made, in milliseconds since 1970-01-01 UTC.</summary>
        [JsonProperty("created")]
        public double Created { get; set; }

        [JsonProperty("isCustom")]
        public bool IsCustom { get; set; } = true;
    }

    /// <summary>
    /// A valid keyboard layout: the 30 characters a player types and the 30 labels drawn on the keys, in 3 rows of 10.
    /// <para>
    /// Charts name their keys by QWERTY position ("q" is the first key of the top row, "a" the first of the home row), whatever
    /// layout is selected. A layout changes which character a position needs and which label it shows; it never moves a
    /// position. <see cref="ToChartKey"/> and <see cref="ToInputKey"/> convert between the two.
    /// </para>
    /// Input characters are compared case-insensitively and held in lower case.
    /// </summary>
    public sealed class KeyboardLayout
    {
        public const int RowCount = 3;
        public const int ColumnCount = 10;
        public const int KeyCount = RowCount * ColumnCount;

        private const string QwertyKeys = "qwertyuiopasdfghjkl;zxcvbnm,./";

        private readonly string[] inputKeys;
        private readonly string[] labels;

        // Null for the built-in layout, whose name is a text of the game.
        private readonly string? name;

        private KeyboardLayout(string id, string? name, string[] inputKeys, string[] labels)
        {
            Id = id;
            this.name = name;
            this.inputKeys = inputKeys;
            this.labels = labels;
        }

        /// <summary>The built-in US layout, which every invalid or unknown layout id falls back to.</summary>
        public static KeyboardLayout Qwerty { get; } = CreateQwerty();

        public string Id { get; }

        public string Name => name ?? Texts.Settings.KeyboardLayoutQwerty();

        /// <summary>The character a player types for the key at <paramref name="row"/> (0 to 2) and <paramref name="column"/> (0 to 9).</summary>
        public string InputKeyAt(int row, int column) => inputKeys[Index(row, column)];

        /// <summary>The label drawn on the key at <paramref name="row"/> and <paramref name="column"/>; a blank key returns a space.</summary>
        public string LabelAt(int row, int column) => labels[Index(row, column)];

        /// <summary>The chart key (lower case) of the position at <paramref name="row"/> and <paramref name="column"/>.</summary>
        public static string ChartKeyAt(int row, int column) => QwertyKeys[Index(row, column)].ToString();

        /// <summary>Finds the position of a chart key such as "q" or ";"; false for a key outside the 30 letter-row keys (the number row, the space bar).</summary>
        public static bool TryGetChartPosition(string? chartKey, out int row, out int column)
        {
            row = column = -1;
            if (chartKey == null || chartKey.Length != 1) return false;
            int index = QwertyKeys.IndexOf(char.ToLowerInvariant(chartKey[0]));
            if (index < 0) return false;
            row = index / ColumnCount;
            column = index % ColumnCount;
            return true;
        }

        /// <summary>Finds where the character <paramref name="inputKey"/> sits in this layout; false when the layout does not use it.</summary>
        public bool TryGetInputPosition(string? inputKey, out int row, out int column)
        {
            row = column = -1;
            int index = IndexOfInput(inputKey);
            if (index < 0) return false;
            row = index / ColumnCount;
            column = index % ColumnCount;
            return true;
        }

        /// <summary>
        /// The chart key a typed character stands for: the QWERTY key at the position where this layout has the character.
        /// A character this layout does not use (a digit, the space bar) is returned as it is.
        /// </summary>
        public string ToChartKey(string inputKey)
        {
            int index = IndexOfInput(inputKey);
            return index < 0 ? inputKey : QwertyKeys[index].ToString();
        }

        /// <summary>The character to type for a chart key in this layout; a key outside the 30 letter-row keys is returned as it is.</summary>
        public string ToInputKey(string chartKey)
        {
            return TryGetChartPosition(chartKey, out int row, out int column) ? InputKeyAt(row, column) : chartKey;
        }

        /// <summary>The label drawn on the key a chart key names; null for a key outside the 30 letter-row keys.</summary>
        public string? LabelForChartKey(string chartKey)
        {
            return TryGetChartPosition(chartKey, out int row, out int column) ? LabelAt(row, column) : null;
        }

        internal static KeyboardLayout Create(string id, string name, string[] inputKeys, string[] labels) => new(id, name, inputKeys, labels);

        private int IndexOfInput(string? inputKey)
        {
            if (inputKey == null || inputKey.Length != 1) return -1;
            string key = inputKey.ToLowerInvariant();
            for (int i = 0; i < inputKeys.Length; i++)
            {
                if (string.Equals(inputKeys[i], key, StringComparison.Ordinal)) return i;
            }
            return -1;
        }

        private static int Index(int row, int column)
        {
            if (row < 0 || row >= RowCount) throw new ArgumentOutOfRangeException(nameof(row));
            if (column < 0 || column >= ColumnCount) throw new ArgumentOutOfRangeException(nameof(column));
            return row * ColumnCount + column;
        }

        private static KeyboardLayout CreateQwerty()
        {
            var input = new string[KeyCount];
            var shown = new string[KeyCount];
            for (int i = 0; i < KeyCount; i++)
            {
                input[i] = QwertyKeys[i].ToString();
                shown[i] = char.ToUpperInvariant(QwertyKeys[i]).ToString();
            }
            return new KeyboardLayout(KeyboardLayouts.QwertyId, null, input, shown);
        }
    }

    /// <summary>Looks up keyboard layouts by id and checks custom ones.</summary>
    public static class KeyboardLayouts
    {
        public const string QwertyId = "qwerty";

        /// <summary>Every id of a player-made layout starts with this.</summary>
        public const string CustomIdPrefix = "custom_";

        /// <summary>
        /// The layout for <paramref name="id"/>: the built-in "qwerty", or a valid entry of <paramref name="customLayouts"/>
        /// whose id starts with <see cref="CustomIdPrefix"/>. An unknown id, a missing entry or an invalid layout gives
        /// <see cref="KeyboardLayout.Qwerty"/>, so a bad setting never leaves the player without a keyboard.
        /// </summary>
        public static KeyboardLayout Resolve(string? id, IReadOnlyDictionary<string, CustomKeyboardLayout>? customLayouts)
        {
            if (id == null || customLayouts == null) return KeyboardLayout.Qwerty;
            if (!customLayouts.TryGetValue(id, out var record)) return KeyboardLayout.Qwerty;
            return TryCreate(id, record, out var layout) ? layout : KeyboardLayout.Qwerty;
        }

        /// <summary>
        /// Checks a stored layout the way Rhythm Typer does when a player makes one: 30 input characters, all different, in
        /// 3 rows of 10, and 30 display characters in the same shape. Rhythm Typer types lower case only, so two characters that
        /// differ in case count as the same character here. The id must start with <see cref="CustomIdPrefix"/>.
        /// </summary>
        public static bool TryCreate(string id, CustomKeyboardLayout? record, out KeyboardLayout layout)
        {
            layout = KeyboardLayout.Qwerty;
            if (record == null || !id.StartsWith(CustomIdPrefix, StringComparison.Ordinal)) return false;
            if (!TryFlatten(record.Rows, out var input) || !TryFlatten(record.DisplayRows, out var shown)) return false;

            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < input.Length; i++)
            {
                input[i] = input[i].ToLowerInvariant();
                if (!seen.Add(input[i])) return false;
            }

            layout = KeyboardLayout.Create(id, string.IsNullOrWhiteSpace(record.Name) ? id : record.Name, input, shown);
            return true;
        }

        // A row is one single-character string per key; a null row or entry is a layout that was edited by hand.
        private static bool TryFlatten(string[][]? rows, out string[] keys)
        {
            keys = new string[KeyboardLayout.KeyCount];
            if (rows == null || rows.Length != KeyboardLayout.RowCount) return false;
            for (int r = 0; r < rows.Length; r++)
            {
                var row = rows[r];
                if (row == null || row.Length != KeyboardLayout.ColumnCount) return false;
                for (int c = 0; c < row.Length; c++)
                {
                    if (row[c] == null || row[c].Length != 1) return false;
                    keys[r * KeyboardLayout.ColumnCount + c] = row[c];
                }
            }
            return true;
        }
    }

    /// <summary>
    /// Where the keyboard's rows sit, in key pitches from the left edge of the keyboard, as Rhythm Typer places them. The three
    /// letter rows' offsets are a setting (<see cref="SkinKeyboard.RowOffsets"/>); the other rows' are fixed.
    /// </summary>
    public static class KeyboardRows
    {
        /// <summary>The fixed offset of the number row.</summary>
        public const float NumberRowOffset = 1.25f;

        /// <summary>
        /// The space bar's left edge sits this many pitches right of the home row's fixed start (<see cref="SpaceBarAnchorOffset"/>),
        /// which centres its three-pitch width under the home row.
        /// </summary>
        public const float SpaceBarOffset = 3f;

        /// <summary>The home-row start the space bar is measured from. It does not follow a changed home-row offset.</summary>
        public const float SpaceBarAnchorOffset = 2f;

        private static readonly float[] DefaultLetterRowOffsets = { 1.75f, 2f, 2.5f };

        /// <summary>
        /// The offset of letter row <paramref name="letterRow"/> (0 top, 1 home, 2 bottom): the matching entry of
        /// <paramref name="configured"/>, or the default when the list is missing, too short or holds a value that is not a number.
        /// </summary>
        public static float LetterRowOffset(float[]? configured, int letterRow)
        {
            if (letterRow < 0 || letterRow >= DefaultLetterRowOffsets.Length) throw new ArgumentOutOfRangeException(nameof(letterRow));
            if (configured != null && letterRow < configured.Length && float.IsFinite(configured[letterRow])) return configured[letterRow];
            return DefaultLetterRowOffsets[letterRow];
        }
    }
}
