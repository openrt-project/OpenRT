using System;
using System.Text;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Gameplay.Typing
{
    /// <summary>The text rules of typing sections: what text is typed, how a part typed is graded, and how fast it was.</summary>
    public static class TypingText
    {
        /// <summary>The slowest an autoplay types, in characters per chart second.</summary>
        public const double AutoplayMinimumCharsPerSecond = 8.0;

        /// <summary>
        /// The text a section asks the player to type: only the printable ASCII characters (U+0020 to U+007E) of
        /// <paramref name="raw"/>, in order. Everything else cannot be typed from a keyboard layout the chart's author may not have.
        /// </summary>
        public static string Prepare(string? raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            var kept = new StringBuilder(raw.Length);
            foreach (char c in raw)
            {
                if (IsTypable(c)) kept.Append(c);
            }
            return kept.ToString();
        }

        /// <summary>Whether <paramref name="c"/> is a character a section's text can hold.</summary>
        public static bool IsTypable(char c) => c is >= ' ' and <= '~';

        /// <summary>
        /// The judgment of a section that ran out of time with <paramref name="correct"/> of its <paramref name="length"/>
        /// characters typed: a quarter missing or less is Good, half or more is Bad, anything less is a Miss. A section
        /// typed in full is judged Marvelous when its last character is typed, never here.
        /// </summary>
        public static HitResult Grade(int correct, int length)
        {
            if (length <= 0 || correct <= 0) return HitResult.Miss;
            // Integer comparisons: the 75% and 50% boundaries are exact, never off by a rounding error.
            if (correct * 4 >= length * 3) return HitResult.Good;
            if (correct * 2 >= length) return HitResult.Bad;
            return HitResult.Miss;
        }

        /// <summary>The characters that count as one word in a typing speed, as in the typing-test standard.</summary>
        public const double CharactersPerWord = 5.0;

        /// <summary>The shortest real time, in milliseconds, a typing speed is worked out for; a faster section shows none.</summary>
        public const double MinimumSpeedRealMs = 500.0;

        /// <summary>
        /// The typing speed of <paramref name="text"/> typed in <paramref name="chartMs"/> of chart time at
        /// <paramref name="playbackRate"/>: its characters, spaces included, in words of <see cref="CharactersPerWord"/> characters
        /// per real minute, rounded to a whole number. A rate that is not positive counts as 1. Null when the real time is under
        /// <see cref="MinimumSpeedRealMs"/>: a window that short makes a speed that says nothing about the typist.
        /// </summary>
        public static int? WordsPerMinute(string text, double chartMs, double playbackRate)
        {
            double rate = playbackRate > 0.0 ? playbackRate : 1.0;
            double realMs = chartMs / rate;
            if (!(realMs >= MinimumSpeedRealMs)) return null;
            // One division, so a speed that is exactly a half (25 characters in 8 s is 37.5) is not nudged off it by a rounding error.
            double wpm = text.Length * (60_000.0 / CharactersPerWord) / realMs;
            return (int)Math.Round(wpm, MidpointRounding.AwayFromZero);
        }

        /// <summary>The characters per chart second an autoplay types a section of <paramref name="length"/> characters shown for <paramref name="durationMs"/>.</summary>
        public static double AutoplayCharsPerSecond(int length, double durationMs)
        {
            double needed = durationMs > 0.0 ? length / (durationMs / 1000.0) : AutoplayMinimumCharsPerSecond;
            return Math.Max(needed, AutoplayMinimumCharsPerSecond);
        }

        /// <summary>The chart time an autoplay types character <paramref name="index"/> of a section that starts at <paramref name="startMs"/>.</summary>
        public static double AutoplayCharTimeMs(double startMs, int index, double charsPerSecond) =>
            startMs + index / charsPerSecond * 1000.0;
    }
}
