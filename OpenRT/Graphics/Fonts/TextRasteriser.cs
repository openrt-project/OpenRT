using System.Globalization;
using System.Threading;
using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace OpenRT.Graphics.Fonts
{
    /// <summary>One line of kit text: what <see cref="FontAtlas.GetText"/> is asked for, with empty text already replaced by a space.</summary>
    public readonly record struct TextLineSpec(string Text, float PixelSize, FontFace Face, FontWeight Weight, bool Tabular)
    {
        /// <summary>The key under which the line's texture is cached.</summary>
        public string Key => string.Create(CultureInfo.InvariantCulture, $"{Text}\u0001{PixelSize}\u0001{Face}\u0001{Weight}\u0001{Tabular}");
    }

    /// <summary>
    /// A line to prepare on a worker: <paramref name="Spec"/> as it is, or, when <paramref name="MaxWidth"/> is a number, its text
    /// first cut to that width (at its end, or at its start with <paramref name="KeepEnd"/>) and the cut drawn. Cutting costs
    /// several layout passes, which is why it belongs to the worker for a line that may appear late.
    /// </summary>
    public readonly record struct TextJob(TextLineSpec Spec, float MaxWidth = float.NaN, bool KeepEnd = false)
    {
        public bool IsFitted => !float.IsNaN(MaxWidth);

        /// <summary>
        /// The key that identifies the request: the line's own key for a plain line. For a fitted line it starts with the text
        /// and tells the cut apart from the line, since the line it produces is only known once it is cut.
        /// </summary>
        public string Key => IsFitted ? string.Create(CultureInfo.InvariantCulture, $"{Spec.Key}\u0001fit\u0001{MaxWidth}\u0001{KeepEnd}") : Spec.Key;
    }

    /// <summary>The measures of a line that do not need its pixels: all in pixels, without the padding around the texture.</summary>
    public readonly record struct TextMetrics(float Width, float LineHeight, float Baseline, float CapHeight);

    /// <summary>
    /// A line drawn into RGBA bytes (four per pixel, rows from the top), ready to become a texture on the draw thread, with the
    /// cache key of the line that was drawn (the cut text, for a fitted job).
    /// </summary>
    public sealed record RasterisedLine(byte[] Pixels, int PixelWidth, int PixelHeight, TextMetrics Metrics, string LineKey)
    {
        public long PixelCount => (long)PixelWidth * PixelHeight;
    }

    /// <summary>A text drawn by <see cref="TextRasteriser.RasteriseGlyph"/>: pixels as in <see cref="RasterisedLine"/>, and where the ink lies in them.</summary>
    public sealed record RasterisedGlyph(byte[] Pixels, int PixelWidth, int PixelHeight, InkBox Ink, (float Top, float Bottom) Capital);

    /// <summary>
    /// Draws lines of kit text into pixels. It touches no graphics device, so any thread may call it: the draw thread for a line
    /// that is needed at once, workers for the rest. Both produce the same pixels, because both run this code with options from
    /// <see cref="LineFont.NewOptions"/>, which share no state between calls. Thread-safe.
    /// </summary>
    public sealed class TextRasteriser
    {
        /// <summary>
        /// Maximum width or height, in pixels, of a rasterised text texture: fits within Vulkan's guaranteed minimum
        /// 2D image dimension (4096) and prevents oversized unfitted strings from exhausting memory.
        /// </summary>
        public const int MaxTextureDimension = 4096;

        private readonly TextLayout layout;
        private long rasterisations;

        public TextRasteriser(TextLayout layout)
        {
            this.layout = layout;
        }

        /// <summary>
        /// How many texts this rasteriser has drawn so far, on any thread: performance runs read it before and after a window to
        /// tell text that costs a draw from text served by a cache.
        /// </summary>
        public long Rasterisations => Interlocked.Read(ref rasterisations);

        /// <summary>
        /// Draws <paramref name="text"/> in white at <paramref name="fontSize"/> in the main face (bold or regular), 96 dpi, as the
        /// gameplay HUD and the key labels use it: a texture that is as large as the text's bounds plus a margin, with the ink's
        /// bounds and the capitals' span reported so a caller can centre by ink. The font is made once per size and style, and the
        /// fallbacks are those the text needs, so a score string costs one layout with no fallback set-up.
        /// </summary>
        public RasterisedGlyph RasteriseGlyph(string text, float fontSize, bool isBold)
        {
            text = string.IsNullOrEmpty(text) ? " " : TextSanitiser.Sanitise(text);
            if (text.Length == 0) text = " ";
            Interlocked.Increment(ref rasterisations);
            var options = GlyphOptions(text, fontSize, isBold);

            FontRectangle rect = TextMeasurer.MeasureBounds(text, options);
            FontRectangle capital = TextMeasurer.MeasureBounds("H", options);
            int width = ClampTextureDimension(rect.Right + 4, minimum: 8);
            int height = ClampTextureDimension(rect.Bottom + 4, minimum: 8);

            using var image = new Image<Rgba32>(width, height);
            image.Mutate(ctx => ctx.DrawText(options, text, Color.White));
            var pixels = new byte[width * height * 4];
            image.CopyPixelDataTo(pixels);
            return new RasterisedGlyph(pixels, width, height, new InkBox(rect.Left, rect.Top, rect.Right, rect.Bottom), (capital.Top, capital.Bottom));
        }

        /// <summary>
        /// How far each character of <paramref name="text"/> advances the pen when <see cref="RasteriseGlyph"/> lays the whole text
        /// out, kerning with its neighbours included, in pixels and not rounded: the entry of a character that shares a glyph with
        /// the one before it (a combining mark) is zero. A caller that draws the characters one by one puts each where the sum of
        /// the entries before it says, and gets the whole text's layout without drawing the whole text.
        /// </summary>
        public float[] CharacterAdvances(string text, float fontSize, bool isBold)
        {
            var advances = new float[text.Length];
            if (text.Length == 0) return advances;

            string sanitised = TextSanitiser.SanitiseWithMap(text, TextSanitiser.MaxCharacterAdvancesLength, out int[]? indexMap);
            if (sanitised.Length == 0) return advances;

            if (TextMeasurer.TryMeasureCharacterAdvances(sanitised, GlyphOptions(sanitised, fontSize, isBold), out var glyphs))
            {
                foreach (var glyph in glyphs)
                {
                    if (glyph.StringIndex < 0 || glyph.StringIndex >= sanitised.Length) continue;
                    int target = indexMap != null ? indexMap[glyph.StringIndex] : glyph.StringIndex;
                    if (target >= 0 && target < advances.Length) advances[target] += glyph.Bounds.Width;
                }
            }
            return advances;
        }

        private RichTextOptions GlyphOptions(string text, float fontSize, bool isBold)
        {
            var style = isBold ? FontStyle.Bold : FontStyle.Regular;
            return new RichTextOptions(layout.PrimaryFont(fontSize, style))
            {
                Origin = new PointF(2, 2),
                Dpi = 96,
                KerningMode = KerningMode.Standard,
                FallbackFontFamilies = layout.PrimaryFallbacksFor(fontSize, style, text)
            };
        }

        /// <summary>The measures <see cref="Rasterise"/> gives <paramref name="spec"/>, without drawing it.</summary>
        public TextMetrics MetricsOf(TextLineSpec spec)
        {
            var line = layout.Line(spec.PixelSize, spec.Face, spec.Weight, spec.Tabular);
            float advance = layout.Advance(spec.Text, spec.PixelSize, spec.Face, spec.Weight, spec.Tabular);
            return new TextMetrics(advance, line.LineHeight, line.Ascender, line.CapHeight);
        }

        /// <summary>
        /// Draws <paramref name="spec"/> in white on a transparent texture that has <see cref="TextLayout.LinePadding"/> pixels of
        /// margin on every side, so antialiased edges are not cut off.
        /// </summary>
        public RasterisedLine Rasterise(TextLineSpec spec)
        {
            string text = string.IsNullOrEmpty(spec.Text) ? " " : TextSanitiser.Sanitise(spec.Text);
            if (text.Length == 0) text = " ";
            Interlocked.Increment(ref rasterisations);
            var line = layout.Line(spec.PixelSize, spec.Face, spec.Weight, spec.Tabular);
            float advance = layout.Advance(text, spec.PixelSize, spec.Face, spec.Weight, spec.Tabular);
            int width = ClampTextureDimension(advance + TextLayout.LinePadding * 2, minimum: 1);
            int height = ClampTextureDimension(line.LineHeight + TextLayout.LinePadding * 2, minimum: 1);

            using var image = new Image<Rgba32>(width, height);
            var options = line.NewOptions(text);
            image.Mutate(ctx => ctx.DrawText(options, text, Color.White));

            // The conversion belongs here: on a worker it is time the draw thread does not spend.
            var pixels = new byte[width * height * 4];
            image.CopyPixelDataTo(pixels);
            return new RasterisedLine(pixels, width, height, new TextMetrics(advance, line.LineHeight, line.Ascender, line.CapHeight), spec.Key);
        }

        internal static int ClampTextureDimension(float pixels, int minimum)
        {
            if (!float.IsFinite(pixels) || pixels <= minimum) return minimum;
            return pixels >= MaxTextureDimension ? MaxTextureDimension : (int)MathF.Ceiling(pixels);
        }
    }
}
