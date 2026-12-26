using System;
using OpenRT.Framework.Graphics;

namespace OpenRT.Graphics.Fonts
{
    /// <summary>One piece of a <see cref="NumberText"/>: a digit, or a run of other characters, and where it starts.</summary>
    /// <param name="Text">The characters of the piece.</param>
    /// <param name="Left">How far the piece's pen starts from the text's, in pixels, not rounded.</param>
    /// <param name="Glyph">The piece's texture; null for a piece that is only spaces, which has nothing to draw.</param>
    public readonly record struct NumberPiece(string Text, float Left, FontGlyph? Glyph);

    /// <summary>
    /// A readout whose characters change often (a score, a combo, a counter line), drawn from textures of single digits and of the
    /// fixed words between them, so a new value rasterises nothing: the pieces come from <see cref="IGlyphSource.GetPinnedText"/>,
    /// a few small textures that every value shares. Each piece is placed where <see cref="TextRasteriser.CharacterAdvances"/>
    /// puts its characters in the whole text, so the readout is as wide as the text drawn in one piece would be, kerning included.
    /// Those places come from <see cref="RememberedAdvances"/>, so a new value lays out and allocates nothing once its digits
    /// and words have been shown. A text that cannot be placed that way (<see cref="RememberedAdvances.TryScriptOf"/>) is laid
    /// out whole at every change.
    /// Each piece is drawn a whole number of pixels from the left edge given to <see cref="Draw"/>, at most half a pixel from its
    /// sub-pixel place in the whole text, so the pieces keep their spacing when that edge moves.
    /// Draw thread only.
    /// </summary>
    public sealed class NumberText
    {
        // Strings of one character for the digits and punctuation of a readout, so splitting a value allocates nothing per digit.
        private static readonly string[] SingleCharacters = BuildSingleCharacters();

        private readonly float fontSize;
        private readonly bool isBold;
        private IGlyphSource? source;
        private RememberedAdvances? remembered;
        private char[] characters = Array.Empty<char>();
        private int length;
        // The characters as a string, made when asked for.
        private string? text = "";
        private NumberPiece[] pieces = Array.Empty<NumberPiece>();
        private int pieceCount;
        private int generation = -1;

        /// <param name="fontSize">The size in the units of <see cref="FontAtlas.GetOrCreateText"/>.</param>
        public NumberText(float fontSize, bool isBold)
        {
            this.fontSize = fontSize;
            this.isBold = isBold;
        }

        /// <summary>The text last given to <see cref="Set"/>.</summary>
        public string Text => text ??= new string(characters, 0, length);

        /// <summary>The characters of <see cref="Text"/>, without making a string of them.</summary>
        public ReadOnlySpan<char> Characters => characters.AsSpan(0, length);

        /// <summary>The pieces the text is drawn from, in order.</summary>
        public ReadOnlySpan<NumberPiece> Pieces => pieces.AsSpan(0, pieceCount);

        /// <summary>
        /// The width of the texture the whole text would have as <see cref="FontAtlas.CreateText"/> draws it (its ink to the right
        /// plus a margin), so a readout aligned to the right keeps its edge where the one-piece text had it.
        /// </summary>
        public float Width { get; private set; }

        /// <summary>
        /// Sets the text; a text equal to the current one costs nothing, so a caller may pass its value every frame. A new text
        /// is copied, so the caller may reuse its buffer, and its pieces are taken from <paramref name="glyphs"/>, which draws the
        /// ones it has not drawn before.
        /// </summary>
        public void Set(IGlyphSource glyphs, ReadOnlySpan<char> value)
        {
            if (ReferenceEquals(source, glyphs) && value.SequenceEqual(Characters)) return;

            Place(glyphs, value);
            // An empty text has no ink to measure, and keeps a width of zero.
            if (length > 0) Resolve();
        }

        /// <summary>
        /// Measures what placing <paramref name="value"/> needs, so that no later <see cref="Set"/> of a number among the same
        /// words lays text out. It asks for no glyph, so any thread may call it.
        /// </summary>
        public static void Prepare(IGlyphSource glyphs, float fontSize, bool isBold, ReadOnlySpan<char> value) =>
            new NumberText(fontSize, isBold).Place(glyphs, value);

        // Copies the text and finds where each of its pieces starts.
        private void Place(IGlyphSource glyphs, ReadOnlySpan<char> value)
        {
            if (!ReferenceEquals(source, glyphs))
            {
                source = glyphs;
                remembered = RememberedAdvances.For(glyphs);
            }
            if (value.Length > characters.Length) characters = new char[Math.Max(16, value.Length * 2)];
            value.CopyTo(characters);
            length = value.Length;
            text = null;
            pieceCount = 0;
            Width = 0f;
            if (length == 0) return;

            ReadOnlySpan<char> shown = Characters;
            float[]? whole = RememberedAdvances.TryScriptOf(shown, out char script) ? null : glyphs.CharacterAdvances(Text, fontSize, isBold);
            float pen = 0f;
            int start = 0;
            while (start < length)
            {
                int end = start + 1;
                if (!char.IsAsciiDigit(shown[start]))
                {
                    while (end < length && !char.IsAsciiDigit(shown[end])) end++;
                }

                if (pieceCount == pieces.Length) Array.Resize(ref pieces, Math.Max(8, pieces.Length * 2));
                if (whole == null)
                {
                    var piece = remembered!.Of(glyphs, shown[start..Math.Min(length, end + 1)], script, fontSize, isBold);
                    pieces[pieceCount++] = new NumberPiece(piece.Text, pen, null);
                    foreach (float advance in piece.Advances) pen += advance;
                }
                else
                {
                    string piece = end - start == 1 ? SingleCharacter(shown[start]) : new string(shown[start..end]);
                    pieces[pieceCount++] = new NumberPiece(piece, pen, null);
                    for (int i = start; i < end; i++) pen += whole[i];
                }
                start = end;
            }
        }

        /// <summary>Draws the text with its top left at (<paramref name="left"/>, <paramref name="top"/>), as the one-piece texture would be.</summary>
        public void Draw(VeldridRenderer renderer, float left, float top, Colour4 colour)
        {
            if (source == null) return;
            Refresh();

            for (int i = 0; i < pieceCount; i++)
            {
                var glyph = pieces[i].Glyph;
                if (glyph == null) continue;
                float x = left + MathF.Round(pieces[i].Left);
                renderer.DrawTexturedQuad(glyph.Texture, Quad.FromRectangle(x, top, glyph.Width, glyph.Height), colour);
            }
        }

        /// <summary>
        /// Takes the pieces' glyphs again if the source released the ones it kept since they were taken (<see cref="Draw"/> does this
        /// first, so a caller needs it only to hold glyphs outside a draw).
        /// </summary>
        public void Refresh()
        {
            if (source != null && generation != source.PinnedGeneration) Resolve();
        }

        // Takes every piece's glyph again and measures the text's width from their ink. The source may release its kept glyphs
        // while a piece is being asked for, which leaves the earlier pieces with released ones, so the pass repeats until the
        // generation holds still.
        private void Resolve()
        {
            if (source == null) return;

            int passes = 0;
            int seen;
            do
            {
                seen = source.PinnedGeneration;
                float inkRight = 0f;
                for (int i = 0; i < pieceCount; i++)
                {
                    var piece = pieces[i];
                    FontGlyph? glyph = string.IsNullOrWhiteSpace(piece.Text) ? null : source.GetPinnedText(piece.Text, fontSize, isBold);
                    pieces[i] = piece with { Glyph = glyph };
                    if (glyph != null) inkRight = MathF.Max(inkRight, piece.Left + glyph.Ink.Right);
                }
                Width = MathF.Max(8f, MathF.Ceiling(inkRight + 4f));
            }
            while (seen != source.PinnedGeneration && ++passes < 3);

            // A generation that kept changing is picked up again by the next draw.
            generation = seen;
        }

        /// <summary>The string of <paramref name="c"/> alone, without allocating one for an ASCII character.</summary>
        internal static string SingleCharacter(char c) => c < SingleCharacters.Length ? SingleCharacters[c] : c.ToString();

        private static string[] BuildSingleCharacters()
        {
            var table = new string[128];
            for (int i = 0; i < table.Length; i++) table[i] = ((char)i).ToString();
            return table;
        }
    }
}
