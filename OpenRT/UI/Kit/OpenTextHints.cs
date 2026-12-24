using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Localization;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// Shows, over an open text under the pointer, its key and the note of the code. Only a build that lacks English words has
    /// one (<see cref="TextSet.HasOpenTexts"/>); elsewhere <see cref="UiPainter.OpenTexts"/> stays null and drawing text costs
    /// one null check. Draw thread only.
    /// </summary>
    public sealed class OpenTextHints
    {
        private const float TextSize = 14f;
        private const float LineHeight = 20f;
        private const float Pad = 11f;
        private const float MaxTextWidth = 560f;
        private const float BelowPointer = 22f;

        private readonly TextSet texts;
        // Lines are cached by their glyph and drawn frame after frame, so what a glyph shows is noted when it is asked for.
        private readonly ConditionalWeakTable<TextGlyph, TextEntry> open = new();
        private readonly List<(RectangleF Area, TextEntry Text)> drawn = new();

        public OpenTextHints(TextSet texts) => this.texts = texts ?? throw new ArgumentNullException(nameof(texts));

        /// <summary>Forgets what the last frame drew.</summary>
        public void BeginFrame() => drawn.Clear();

        /// <summary>The open text drawn last at <paramref name="point"/>, in window units, or null.</summary>
        public TextEntry? At(Vector2 point)
        {
            // Later text lies over earlier text.
            for (int i = drawn.Count - 1; i >= 0; i--)
            {
                if (drawn[i].Area.Contains(point)) return drawn[i].Text;
            }
            return null;
        }

        internal void NoteLine(TextGlyph glyph, string shown)
        {
            if (texts.TryFindOpen(shown, out var entry)) open.AddOrUpdate(glyph, entry);
        }

        internal void NoteDraw(VeldridRenderer renderer, TextGlyph glyph, float left, float top)
        {
            if (!open.TryGetValue(glyph, out var entry)) return;
            var from = renderer.ToWindow(new Vector2(left, top));
            var to = renderer.ToWindow(new Vector2(left + glyph.Width, top + glyph.LineHeight));
            drawn.Add((new RectangleF(from.X, from.Y, to.X - from.X, to.Y - from.Y), entry));
        }

        /// <summary>Draws the hint for the open text at <paramref name="pointer"/>, if one is there, in window units.</summary>
        public void Draw(UiPainter p, Vector2 pointer)
        {
            if (At(pointer) is not { } entry) return;
            p.Renderer.ResetViewport();

            var lines = new List<string> { entry.FullKey };
            foreach (string line in entry.Note.Split('\n')) Wrap(p, line, lines);
            float width = 0f;
            foreach (string line in lines) width = Math.Max(width, p.Measure(line, TextSize, FontFace.Text, FontWeight.SemiBold));

            float boxWidth = width + Pad * 2f;
            float boxHeight = lines.Count * LineHeight + Pad;
            var area = p.Renderer.VisibleArea;
            float x = Math.Clamp(pointer.X, area.X, Math.Max(area.X, area.Right - boxWidth));
            float y = pointer.Y + BelowPointer;
            if (y + boxHeight > area.Bottom) y = Math.Max(area.Y, pointer.Y - boxHeight - Pad);

            KitControls.TooltipBox(p, new RectangleF(x, y, boxWidth, boxHeight));
            for (int i = 0; i < lines.Count; i++)
                p.TextMiddle(lines[i], x + Pad, y + Pad / 2f + LineHeight * (i + 0.5f), TextSize, p.Skin.Colours.Surface, FontFace.Text,
                    i == 0 ? FontWeight.Bold : FontWeight.SemiBold);
        }

        private static void Wrap(UiPainter p, string text, List<string> lines)
        {
            string line = "";
            foreach (string word in text.Split(' '))
            {
                string longer = line.Length == 0 ? word : $"{line} {word}";
                if (line.Length > 0 && p.Measure(longer, TextSize, FontFace.Text, FontWeight.SemiBold) > MaxTextWidth)
                {
                    lines.Add(line);
                    line = word;
                }
                else
                {
                    line = longer;
                }
            }
            lines.Add(line);
        }
    }
}
