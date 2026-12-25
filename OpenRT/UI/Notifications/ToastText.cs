using System;
using System.Collections.Generic;

namespace OpenRT.UI.Notifications
{
    /// <summary>
    /// Sizes of a toast on the kit canvas (1080p units), shared by the layout and by the tests of how tall a toast
    /// grows with its lines.
    /// </summary>
    public static class ToastMetrics
    {
        public const float Width = 420f;

        /// <summary>Space between the toast's left edge and its text, past the type strip.</summary>
        public const float PaddingLeft = 26f;
        public const float PaddingRight = 20f;
        public const float PaddingVertical = 14f;

        /// <summary>Space between stacked toasts.</summary>
        public const float Gap = 18f;

        public const float TitleSize = 15f;
        public const float BodySize = 16f;
        public const float TitleLineHeight = 20f;
        public const float BodyLineHeight = 22f;

        /// <summary>Space between the title's last line and the body's first.</summary>
        public const float TitleBodyGap = 4f;

        public const float TextWidth = Width - PaddingLeft - PaddingRight;

        /// <summary>Lifetime of an action toast: long enough to read the change and reach the button.</summary>
        public const double ActionDurationMs = 8000.0;

        public const float ActionButtonHeight = 38f;

        /// <summary>Space the action button adds on both sides of its label together.</summary>
        public const float ActionButtonPadding = 44f;

        /// <summary>Space between an action toast's text and its button.</summary>
        public const float ActionClusterGap = 24f;

        /// <summary>Space between an action toast's button and its key hint.</summary>
        public const float ActionKeyGap = 10f;

        /// <summary>The height of a toast whose title wraps to <paramref name="titleLines"/> lines and body to <paramref name="bodyLines"/>.</summary>
        public static float Height(int titleLines, int bodyLines)
        {
            float gap = titleLines > 0 && bodyLines > 0 ? TitleBodyGap : 0f;
            return PaddingVertical * 2f + titleLines * TitleLineHeight + gap + bodyLines * BodyLineHeight;
        }

        /// <summary>The width of the button an action toast shows for a label that measures <paramref name="labelWidth"/>.</summary>
        public static float ActionButtonWidth(float labelWidth) => labelWidth + ActionButtonPadding;

        /// <summary>The width of the button and the key hint after it, which sit at the toast's right edge.</summary>
        public static float ActionClusterWidth(float labelWidth, float keyCapWidth) =>
            ActionButtonWidth(labelWidth) + ActionKeyGap + keyCapWidth;

        /// <summary>
        /// The width of an action toast whose title and description measure <paramref name="titleWidth"/> and
        /// <paramref name="bodyWidth"/> on one line each: wide enough for the longer line and the button cluster, and never
        /// narrower than other toasts.
        /// </summary>
        public static float ActionWidth(float titleWidth, float bodyWidth, float labelWidth, float keyCapWidth) =>
            ActionWidth(titleWidth, bodyWidth, ActionClusterWidth(labelWidth, keyCapWidth));

        /// <summary>As above, for a toast whose buttons and key hints take <paramref name="clustersWidth"/> together.</summary>
        public static float ActionWidth(float titleWidth, float bodyWidth, float clustersWidth) =>
            MathF.Max(Width, PaddingLeft + MathF.Max(titleWidth, bodyWidth) + ActionClusterGap + clustersWidth + PaddingRight);
    }

    /// <summary>Word wrapping for toast text.</summary>
    public static class ToastText
    {
        private const string BreakAfter = "/\\-_.,:;";

        /// <summary>
        /// Splits <paramref name="text"/> into lines no wider than <paramref name="maxWidth"/> as <paramref name="measure"/>
        /// sees them. Lines break at spaces; a token wider than a line on its own (a file path) is cut inside, after a
        /// separator when one falls in the second half of the cut, else at the last character that fits. Every line holds at
        /// least one character, so the result is finite for any width. Newlines start a new line; blank lines are dropped.
        /// </summary>
        public static IReadOnlyList<string> Wrap(string text, float maxWidth, Func<string, float> measure)
        {
            var lines = new List<string>();
            foreach (string paragraph in text.Split('\n'))
            {
                string line = "";
                foreach (string word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (line.Length > 0)
                    {
                        string joined = line + " " + word;
                        if (measure(joined) <= maxWidth)
                        {
                            line = joined;
                            continue;
                        }
                        lines.Add(line);
                    }

                    line = word;
                    while (measure(line) > maxWidth && line.Length > 1)
                    {
                        int cut = CutLength(line, maxWidth, measure);
                        lines.Add(line[..cut]);
                        line = line[cut..];
                    }
                }
                if (line.Length > 0) lines.Add(line);
            }
            return lines;
        }

        /// <summary>The length of the longest prefix of <paramref name="token"/> that fits, at least 1 and below its length.</summary>
        private static int CutLength(string token, float maxWidth, Func<string, float> measure)
        {
            int low = 1, high = token.Length - 1;
            while (low < high)
            {
                int middle = (low + high + 1) / 2;
                if (measure(token[..middle]) <= maxWidth) low = middle;
                else high = middle - 1;
            }

            for (int length = low; length > low / 2; length--)
                if (BreakAfter.Contains(token[length - 1])) return length;

            // A cut between the halves of a surrogate pair would leave two unprintable fragments.
            if (char.IsHighSurrogate(token[low - 1])) return low > 1 ? low - 1 : Math.Min(token.Length - 1, 2);
            return low;
        }
    }
}
