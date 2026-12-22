using System;

namespace OpenRT.Rating
{
    /// <summary>
    /// Physical model of a keyboard for the rating calculator: which finger, row and horizontal
    /// offset each playable key has. Fingers are numbered across both hands in keyboard order, so
    /// neighbouring fingers of one hand differ by 1, the index and thumb included.
    /// </summary>
    internal static class KeyLayout
    {
        public const int FingerCount = 10;
        public const int LeftHand = 0;
        public const int RightHand = 1;
        public const int RowTop = 1;
        public const int RowHome = 0;
        public const int RowBottom = -1;

        /// <summary>Number of keys the calculator rates; every other key of a chart is ignored.</summary>
        public const int KeyCount = 40;

        /// <summary>The kind of finger, for chord shape comfort tables.</summary>
        public enum FingerKind
        {
            Pinky,
            Ring,
            Middle,
            Index,
            Thumb,
        }

        private static readonly FingerKind[] KindOfFinger =
        {
            FingerKind.Pinky, FingerKind.Ring, FingerKind.Middle, FingerKind.Index, FingerKind.Thumb,
            FingerKind.Thumb, FingerKind.Index, FingerKind.Middle, FingerKind.Ring, FingerKind.Pinky,
        };

        // Characters in the order of the tables below; the position of a character is its key index.
        private const string KeyChars = "1qaz2wsx3edc45rtfgvb67yuhjnm8ik,9ol.0p;/";

        // Finger, row and x of each key, relative to G on a staggered keyboard: the top letter row
        // sits a quarter key left of the home row and the bottom row half a key right.
        private static readonly int[] FingerOfKey =
        {
            0, 0, 0, 0,
            1, 1, 1, 1,
            2, 2, 2, 2,
            3, 3, 3, 3, 3, 3, 3, 3,
            6, 6, 6, 6, 6, 6, 6, 6,
            7, 7, 7, 7,
            8, 8, 8, 8,
            9, 9, 9, 9,
        };

        private static readonly int[] RowOfKey =
        {
            RowTop, RowTop, RowHome, RowBottom,
            RowTop, RowTop, RowHome, RowBottom,
            RowTop, RowTop, RowHome, RowBottom,
            RowTop, RowTop, RowTop, RowTop, RowHome, RowHome, RowBottom, RowBottom,
            RowTop, RowTop, RowTop, RowTop, RowHome, RowHome, RowBottom, RowBottom,
            RowTop, RowTop, RowHome, RowBottom,
            RowTop, RowTop, RowHome, RowBottom,
            RowTop, RowTop, RowHome, RowBottom,
        };

        private static readonly double[] XOfKey =
        {
            -5, -4.25, -4, -3.5,
            -4, -3.25, -3, -2.5,
            -3, -2.25, -2, -1.5,
            -2, -1, -1.25, -0.25, -1, 0, -0.5, 0.5,
            1, 2, 0.75, 1.75, 1, 2, 1.5, 2.5,
            3, 2.75, 3, 3.5,
            4, 3.75, 4, 4.5,
            5, 4.75, 5, 5.5,
        };

        // Horizontal offset of each letter row from the home row, in key widths.
        private static double RowStagger(int row) => row == RowTop ? -0.25 : row == RowBottom ? 0.5 : 0.0;

        private static readonly int[] ColumnOfKey = BuildColumns();

        private static int[] BuildColumns()
        {
            var columns = new int[KeyCount];
            for (int i = 0; i < KeyCount; i++)
            {
                // Round half up, as the reference calculator does; digit keys fall at -1 (the '1' key) or 0 to 9.
                columns[i] = (int)Math.Floor(XOfKey[i] - RowStagger(RowOfKey[i]) + 4 + 0.5);
            }
            return columns;
        }

        /// <summary>The index of a single-character key name (already lower case), or -1 outside the layout.</summary>
        public static int IndexOf(string key) => key.Length == 1 ? KeyChars.IndexOf(key[0]) : -1;

        public static char CharOf(int keyIndex) => KeyChars[keyIndex];

        /// <summary>The home-playstyle finger of a key (each index finger covers both inner columns).</summary>
        public static int HomeFinger(int keyIndex) => FingerOfKey[keyIndex];

        public static int Row(int keyIndex) => RowOfKey[keyIndex];

        public static double X(int keyIndex) => XOfKey[keyIndex];

        /// <summary>Column of a key: 0 (q/a/z) to 9 (p/;//), with G in column 4; the '1' key sits at -1.</summary>
        public static int Column(int keyIndex) => ColumnOfKey[keyIndex];

        public static int HandOf(int finger) => finger < 5 ? LeftHand : RightHand;

        public static FingerKind KindOf(int finger) => KindOfFinger[finger];

        /// <summary>The five fingers of a hand, outermost first on the left.</summary>
        public static int HandFirstFinger(int hand) => hand == LeftHand ? 0 : 5;
    }
}
