using System;
using System.Collections.Generic;
using OpenRT.Graphics.Fonts;

namespace OpenRT.Gameplay.Typing
{
    /// <summary>
    /// Where the characters of the free typing box's text sit: the text wrapped at spaces (a word wider than the box is broken, see
    /// <see cref="TypingBoxLayout.At"/>) at one fixed text size, kept between frames and brought up to date as the text changes. A
    /// change lays out again only from two lines before the first changed character, so a keystroke costs the length of a few lines
    /// however long the text is, and no new glyph size is ever asked for. Only the last lines that fit the box's height are shown
    /// (<see cref="FirstVisibleLine"/>); the older ones scroll out of its top. Draw thread only.
    /// </summary>
    public sealed class FreeTypingLayout
    {
        private readonly List<TypingLine> lines = new();
        private string text = "";
        private float[] pen = new float[1];
        private float textSize = float.NaN;
        private TypingBoxMetrics metrics;

        /// <summary>The text laid out.</summary>
        public string Text => text;

        /// <summary>The em size in canvas pixels the text is laid out at.</summary>
        public float TextSize => textSize;

        /// <summary>
        /// Where each character's pen starts. The origin differs from line to line (only the distance from a line's own start means
        /// anything), the array can be longer than the text, and entry <c>Text.Length</c> is the end of the last line.
        /// </summary>
        public float[] Pen => pen;

        /// <summary>The wrapped lines of the whole text, in order; none for an empty text.</summary>
        public IReadOnlyList<TypingLine> Lines => lines;

        /// <summary>The line pitch in canvas pixels.</summary>
        public float LineHeight => textSize * metrics.LineSpacing;

        /// <summary>
        /// Brings the layout to <paramref name="newText"/> at <paramref name="size"/> with <paramref name="wrap"/>. Nothing is done for
        /// the text it already holds; a different size or wrap lays the whole text out again.
        /// </summary>
        public void Update(IGlyphSource glyphs, string newText, TypingBoxMetrics wrap, float size)
        {
            if (size != textSize || wrap != metrics)
            {
                lines.Clear();
                text = "";
                textSize = size;
                metrics = wrap;
            }
            if (ReferenceEquals(newText, text) || newText == text) return;

            // The first changed character is in some line k. A line ends where its first character that does not fit falls, and when
            // the next line is a word broken at the box edge that character can be the first of the line after next, so lines k - 1
            // and k - 2 can change too. A line of only spaces has no width to anchor the line before it, so the restart goes back past
            // those as well. The lines before that cannot change.
            int prefix = text.AsSpan().CommonPrefixLength(newText.AsSpan());
            int keep = 0;
            if (lines.Count > 0)
            {
                int containing = lines.Count - 1;
                while (containing > 0 && lines[containing].Start > prefix) containing--;
                keep = Math.Max(0, containing - 2);
                while (keep > 0 && lines[keep].Width == 0f) keep--;
            }
            int from = keep < lines.Count ? lines[keep].Start : 0;
            lines.RemoveRange(keep, lines.Count - keep);

            if (pen.Length < newText.Length + 1) Array.Resize(ref pen, Math.Max(newText.Length + 1, pen.Length * 2));
            string tail = newText[from..];
            if (tail.Length > 0)
            {
                var laid = TypingBoxLayout.At(glyphs, tail, wrap, size, breakLongWords: true);
                Array.Copy(laid.Pen, 0, pen, from, tail.Length + 1);
                foreach (var line in laid.Lines) lines.Add(new TypingLine(from + line.Start, from + line.End, line.Width));
            }
            else
            {
                pen[newText.Length] = 0f;
            }
            text = newText;
        }

        /// <summary>
        /// The first line shown when the box may be <paramref name="maxHeight"/> tall with <paramref name="padding"/> above and below:
        /// the last lines that fit, at least one, so the caret's line is always in the box.
        /// </summary>
        public int FirstVisibleLine(float maxHeight, float padding)
        {
            int fit = Math.Max(1, (int)MathF.Floor((maxHeight - padding * 2f) / LineHeight));
            return Math.Max(0, lines.Count - fit);
        }

        /// <summary>The width of the widest line from <paramref name="firstLine"/> on.</summary>
        public float WidestFrom(int firstLine)
        {
            float widest = 0f;
            for (int i = firstLine; i < lines.Count; i++) widest = Math.Max(widest, lines[i].Width);
            return widest;
        }
    }
}
