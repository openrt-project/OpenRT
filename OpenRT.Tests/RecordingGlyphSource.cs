using OpenRT.Graphics.Fonts;

namespace OpenRT.Tests
{
    /// <summary>
    /// A glyph source for tests that have no graphics device: glyphs are rasterised by the real code, so their ink and sizes are
    /// the game's, and have no texture. It records what was asked for.
    /// </summary>
    internal sealed class RecordingGlyphSource : IGlyphSource
    {
        private static readonly TextRasteriser Rasteriser = new(new TextLayout());

        private readonly Dictionary<(string Text, float Size, bool Bold), FontGlyph> text = new();
        private readonly Dictionary<(string Text, float Size, bool Bold), FontGlyph> pinned = new();

        /// <summary>Every call of <see cref="GetOrCreateText"/>, in order.</summary>
        public List<(string Text, float Size, bool Bold)> TextRequests { get; } = new();

        /// <summary>How many distinct texts <see cref="GetPinnedText"/> has drawn since the glyphs were last released.</summary>
        public int PinnedDrawn => pinned.Count;

        /// <summary>Every text <see cref="GetPinnedText"/> has drawn at all, released ones included.</summary>
        public int PinnedDrawnEver { get; private set; }

        public int CharacterAdvanceCalls { get; private set; }

        public int PinnedGeneration { get; private set; }

        /// <summary>Releases every kept glyph, as the atlas does when its small texts outgrow their budget.</summary>
        public void ReleasePinned()
        {
            pinned.Clear();
            PinnedGeneration++;
        }

        public FontGlyph GetOrCreateText(string value, float fontSize = 20f, bool isBold = false)
        {
            TextRequests.Add((value, fontSize, isBold));
            return Get(text, value, fontSize, isBold);
        }

        /// <summary>When set, the kept glyphs are released during the call of <see cref="GetPinnedText"/> with this number (counted from 1).</summary>
        public int? ReleaseOnPinnedCall { get; set; }

        private int pinnedCalls;

        public FontGlyph GetPinnedText(string value, float fontSize, bool isBold)
        {
            if (++pinnedCalls == ReleaseOnPinnedCall) ReleasePinned();
            var key = (value, fontSize, isBold);
            if (!pinned.ContainsKey(key)) PinnedDrawnEver++;
            return Get(pinned, value, fontSize, isBold);
        }

        public float[] CharacterAdvances(string value, float fontSize, bool isBold)
        {
            CharacterAdvanceCalls++;
            return Rasteriser.CharacterAdvances(value, fontSize, isBold);
        }

        /// <summary>The width of the one texture the whole <paramref name="value"/> would be drawn into.</summary>
        public static int WholeTextureWidth(string value, float fontSize, bool isBold) => Rasteriser.RasteriseGlyph(value, fontSize, isBold).PixelWidth;

        private static FontGlyph Get(Dictionary<(string, float, bool), FontGlyph> kept, string value, float fontSize, bool isBold)
        {
            var key = (value, fontSize, isBold);
            if (kept.TryGetValue(key, out var glyph)) return glyph;

            var drawn = Rasteriser.RasteriseGlyph(value, fontSize, isBold);
            glyph = new FontGlyph { Width = drawn.PixelWidth, Height = drawn.PixelHeight, Ink = drawn.Ink, Capital = drawn.Capital };
            kept[key] = glyph;
            return glyph;
        }
    }
}
