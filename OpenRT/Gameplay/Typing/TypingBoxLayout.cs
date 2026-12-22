using System;
using System.Collections.Generic;
using OpenRT.Graphics.Fonts;

namespace OpenRT.Gameplay.Typing
{
    /// <summary>One line of a typing box: the characters from <paramref name="Start"/> up to <paramref name="End"/> (the space that ends a wrapped line stays with it).</summary>
    /// <param name="Width">The line's width without the space it ends with.</param>
    public readonly record struct TypingLine(int Start, int End, float Width);

    /// <summary>The wrapping rules of a box, in pixels on the 1080p canvas.</summary>
    /// <param name="Padding">The space between the box edge and the text.</param>
    /// <param name="LineSpacing">The line pitch as a multiple of the text size.</param>
    /// <param name="MaxTextWidth">The widest a line may be before the text wraps at a space.</param>
    public readonly record struct TypingBoxMetrics(float Padding, float LineSpacing, float MaxTextWidth);

    /// <summary>
    /// Where each character of a typing box's text sits: the text wrapped at spaces and the box it needs, worked out with a single
    /// layout pass of the whole text (<see cref="IGlyphSource.CharacterAdvances"/>) so no per-character measuring runs while
    /// playing. A layout is built when a section first needs its box and kept; the draw reads it every frame.
    /// </summary>
    public sealed class TypingBoxLayout
    {
        /// <summary>The vertical center of a box on the 1080p canvas while it fits there; a taller box rises (see <see cref="BoxTop"/>).</summary>
        public const float BoxCenterY = 340f;

        /// <summary>The room above every box for the stacked judgment word, speed line and Caps Lock pill: no box rises above it.</summary>
        public const float TopReserve = 130f;

        /// <summary>The keyboard's highest point (<see cref="OpenRT.Gameplay.Drawables.VirtualKeyboardDrawable.TryGetCanvasReachTop"/>) of the default layout, used before the keyboard has been laid out.</summary>
        public const float DefaultKeyboardTop = 434.4f;

        /// <summary>The least height the band for a box may have, so a keyboard pushed far up still leaves room for a readable line of text.</summary>
        public const float MinMaxHeight = 96f;

        /// <summary>
        /// The tallest a box may be when its time bar must end by <paramref name="bottomLimit"/> (see
        /// <see cref="OpenRT.UI.Preview.TypingStyle.BoxBottomLimit"/>): the band from <see cref="TopReserve"/> down to it, at least <see cref="MinMaxHeight"/>.
        /// </summary>
        public static float MaxHeightFor(float bottomLimit) => Math.Max(MinMaxHeight, bottomLimit - TopReserve);

        /// <summary>
        /// The top edge of a box <paramref name="height"/> tall: centered on <see cref="BoxCenterY"/> while its bottom stays above
        /// <paramref name="bottomLimit"/>, otherwise raised until it does, and never above <see cref="TopReserve"/>.
        /// </summary>
        public static float BoxTop(float height, float bottomLimit) =>
            Math.Max(TopReserve, Math.Min(BoxCenterY - height / 2f, bottomLimit - height));

        // The text shrinks to these shares of its preferred size until the wrapped text fits the box's height cap.
        private static readonly float[] ShrinkSteps = { 1f, 0.9f, 0.8f, 0.7f, 0.6f, 0.5f, 0.45f };

        private TypingBoxLayout(string text, float textSize, float[] pen, IReadOnlyList<TypingLine> lines, float lineHeight, float padding)
        {
            Text = text;
            TextSize = textSize;
            Pen = pen;
            Lines = lines;
            LineHeight = lineHeight;
            float widest = 0f;
            foreach (var line in lines) widest = Math.Max(widest, line.Width);
            Width = widest + padding * 2f;
            Height = lineHeight * lines.Count + padding * 2f;
            Padding = padding;
        }

        /// <summary>The text laid out (the target text, with a wrong character inserted when one is shown).</summary>
        public string Text { get; }

        /// <summary>The em size in canvas pixels the text is laid out at.</summary>
        public float TextSize { get; }

        /// <summary>Where each character's pen starts, counted from the first character; one entry more than the text has characters, the last being the whole text's width.</summary>
        public float[] Pen { get; }

        public IReadOnlyList<TypingLine> Lines { get; }

        public float LineHeight { get; }

        public float Padding { get; }

        /// <summary>The box's width: its widest line and the padding on both sides.</summary>
        public float Width { get; }

        /// <summary>The box's height: its lines and the padding above and below.</summary>
        public float Height { get; }

        /// <summary>
        /// The text at the largest size that keeps the wrapped box within <paramref name="maxHeight"/> (see <see cref="MaxHeightFor"/>),
        /// trying the preferred size first and shrinking in steps, and then by a tenth at a time down to 1 px, so the box never
        /// passes the cap for any text that fits at a size of 1 px. <paramref name="breakLongWords"/> is passed on to <see cref="At"/>.
        /// </summary>
        public static TypingBoxLayout Fit(IGlyphSource glyphs, string text, TypingBoxMetrics metrics, float preferredSize, float maxHeight, bool breakLongWords = false)
        {
            TypingBoxLayout? last = null;
            foreach (float step in ShrinkSteps)
            {
                last = At(glyphs, text, metrics, MathF.Round(preferredSize * step), breakLongWords);
                if (last.Height <= maxHeight) return last;
            }
            // Past the last step the size keeps shrinking, so no text pushes the time bar onto the keyboard.
            float size = last!.TextSize;
            while (last.Height > maxHeight && size > 1f)
            {
                size = MathF.Max(1f, MathF.Floor(size * 0.9f));
                last = At(glyphs, text, metrics, size, breakLongWords);
            }
            return last;
        }

        /// <summary>
        /// The text laid out at exactly <paramref name="textSize"/> canvas pixels. A word wider than the wrap width keeps its own line
        /// (a section's text is the chart's, whose words are short); with <paramref name="breakLongWords"/> it is broken after the last
        /// character that fits instead, at least one character to a line, as typed text with no spaces must not leave the box.
        /// </summary>
        public static TypingBoxLayout At(IGlyphSource glyphs, string text, TypingBoxMetrics metrics, float textSize, bool breakLongWords = false)
        {
            float[] advances = glyphs.CharacterAdvances(text, textSize * JudgmentIndicator.PointsPerPixel, true);
            var pen = new float[text.Length + 1];
            for (int i = 0; i < text.Length; i++) pen[i + 1] = pen[i] + advances[i];

            float Trimmed(int from, int to)
            {
                while (to > from && text[to - 1] == ' ') to--;
                return pen[to] - pen[from];
            }

            var lines = new List<TypingLine>();
            int start = 0;
            while (start < text.Length)
            {
                int end = text.Length;
                if (Trimmed(start, text.Length) > metrics.MaxTextWidth)
                {
                    // The line ends after the last space whose preceding word still fits; a first word wider than the box gets
                    // its own line.
                    int cut = start;
                    for (int i = start; i < text.Length; i++)
                    {
                        if (text[i] != ' ') continue;
                        if (pen[i] - pen[start] > metrics.MaxTextWidth) break;
                        cut = i + 1;
                    }
                    if (cut > start) end = cut;
                    else if (breakLongWords)
                    {
                        end = start + 1;
                        while (end < text.Length && pen[end + 1] - pen[start] <= metrics.MaxTextWidth) end++;
                    }
                    else
                    {
                        end = text.IndexOf(' ', start) + 1;
                        if (end <= start) end = text.Length;
                    }
                }
                lines.Add(new TypingLine(start, end, Trimmed(start, end)));
                start = end;
            }

            return new TypingBoxLayout(text, textSize, pen, lines, textSize * metrics.LineSpacing, metrics.Padding);
        }
    }
}
