using System;
using System.Collections.Generic;

namespace OpenRT.Beatmaps
{
    /// <summary>
    /// Which keys a RhythmTyper chart uses: the 30 core keys alone, with spacebar (31K), with the number row (40K),
    /// or with both (41K).
    /// </summary>
    public enum TypingVariation : byte
    {
        Keys30 = 30,
        Keys31 = 31,
        Keys40 = 40,
        Keys41 = 41
    }

    /// <summary>Normalization, labels, and parsing for the four RhythmTyper keymode variations.</summary>
    public static class TypingVariations
    {
        /// <summary>Default variation shown on the RhythmTyper tab until the player chooses another.</summary>
        public const TypingVariation Default = TypingVariation.Keys30;

        /// <summary>All four RhythmTyper variations in ascending key-count order.</summary>
        public static IReadOnlyList<TypingVariation> All { get; } = new[]
        {
            TypingVariation.Keys30,
            TypingVariation.Keys31,
            TypingVariation.Keys40,
            TypingVariation.Keys41
        };

        /// <summary>Whether <paramref name="variation"/> is one of the four defined variations.</summary>
        public static bool IsDefined(TypingVariation variation) =>
            variation is TypingVariation.Keys30 or TypingVariation.Keys31 or TypingVariation.Keys40 or TypingVariation.Keys41;

        /// <summary>Whether <paramref name="keyCount"/> is one of the four RhythmTyper variation counts (30, 31, 40, 41).</summary>
        public static bool IsValidKeyCount(int keyCount) => keyCount is 30 or 31 or 40 or 41;

        /// <summary>Classifies normalized number-row and spacebar flags into a RhythmTyper variation.</summary>
        public static TypingVariation Of(bool numberRowEnabled, bool spacebarEnabled) => (numberRowEnabled, spacebarEnabled) switch
        {
            (false, false) => TypingVariation.Keys30,
            (false, true) => TypingVariation.Keys31,
            (true, false) => TypingVariation.Keys40,
            (true, true) => TypingVariation.Keys41
        };

        /// <summary>The normalized RhythmTyper variation of <paramref name="difficulty"/>.</summary>
        public static TypingVariation Of(BeatmapDifficulty difficulty)
        {
            ArgumentNullException.ThrowIfNull(difficulty);
            return Of(difficulty.NumberRowEnabled, difficulty.SpacebarEnabled);
        }

        /// <summary>The normalized RhythmTyper variation of <paramref name="summary"/>.</summary>
        public static TypingVariation Of(DifficultySummary summary)
        {
            ArgumentNullException.ThrowIfNull(summary);
            return Of(summary.NumberRowEnabled, summary.SpacebarEnabled);
        }

        /// <summary>Canonical ASCII storage label (<c>"30K"</c>, <c>"31K"</c>, <c>"40K"</c>, or <c>"41K"</c>).</summary>
        public static string Label(TypingVariation variation) => variation switch
        {
            TypingVariation.Keys30 => "30K",
            TypingVariation.Keys31 => "31K",
            TypingVariation.Keys40 => "40K",
            TypingVariation.Keys41 => "41K",
            _ => throw new ArgumentOutOfRangeException(nameof(variation), variation, "ERR_TYPING_VARIATION_INVALID: unknown RhythmTyper variation.")
        };

        /// <summary>Parses a storage label such as <c>"30K"</c>, <c>"31K"</c>, <c>"40K"</c>, or <c>"41K"</c> in any case.</summary>
        public static bool TryParse(string? label, out TypingVariation variation)
        {
            variation = Default;
            if (string.IsNullOrWhiteSpace(label)) return false;
            switch (label.Trim().ToUpperInvariant())
            {
                case "30K":
                    variation = TypingVariation.Keys30;
                    return true;
                case "31K":
                    variation = TypingVariation.Keys31;
                    return true;
                case "40K":
                    variation = TypingVariation.Keys40;
                    return true;
                case "41K":
                    variation = TypingVariation.Keys41;
                    return true;
                default:
                    return false;
            }
        }
    }
}
