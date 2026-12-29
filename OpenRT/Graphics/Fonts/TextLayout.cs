using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SixLabors.Fonts;
using SixLabors.Fonts.Tables.AdvancedTypographic;
using SixLabors.Fonts.Unicode;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing.Processing;

namespace OpenRT.Graphics.Fonts
{
    /// <summary>
    /// The font and metrics of kit lines at one size, face, weight and figure style. Lines of the same size share a
    /// baseline whatever glyphs they contain.
    /// </summary>
    public sealed class LineFont
    {
        private static readonly Tag TabularFigures = Tag.Parse("tnum");

        private readonly TextLayout owner;
        private readonly Font font;
        private readonly FontStyle style;
        private readonly IReadOnlyList<Tag> featureTags;
        private readonly IReadOnlyList<FontFamily> fallbacks;

        internal LineFont(TextLayout owner, Font font, FontStyle style, float pixelSize, bool tabular, IReadOnlyList<FontFamily> fallbacks)
        {
            this.owner = owner;
            this.font = font;
            this.style = style;
            featureTags = tabular ? new[] { TabularFigures } : Array.Empty<Tag>();
            this.fallbacks = fallbacks;

            var metrics = font.FontMetrics;
            float scale = pixelSize / metrics.UnitsPerEm;
            Ascender = metrics.HorizontalMetrics.Ascender * scale;
            LineHeight = metrics.HorizontalMetrics.LineHeight * scale;
            CapHeight = TextMeasurer.MeasureBounds("H", NewOptions("H")).Height;
        }

        /// <summary>Distance from the top of the line to the baseline.</summary>
        public float Ascender { get; }

        /// <summary>Line height in pixels.</summary>
        public float LineHeight { get; }

        /// <summary>Height of capital letters, for centring a line on a box.</summary>
        public float CapHeight { get; }

        /// <summary>
        /// New options for measuring or drawing <paramref name="text"/>, with its origin
        /// <see cref="TextLayout.LinePadding"/> pixels in from the top left. A new object each time, so measuring and
        /// drawing on different threads share no state.
        /// </summary>
        public RichTextOptions NewOptions(string text) => new(font)
        {
            Origin = new PointF(TextLayout.LinePadding, TextLayout.LinePadding),
            Dpi = 72,
            KerningMode = KerningMode.Standard,
            FeatureTags = featureTags,
            FallbackFontFamilies = FallbacksFor(text)
        };

        /// <summary>
        /// The fallbacks that supply a character of <paramref name="text"/> the main font lacks, in their priority
        /// order; none for text the main font covers. Each character still comes from the first fallback that has
        /// it, so the line is laid out as with every fallback, while the font library sets up only the faces the
        /// line uses: it sets up every fallback it is given for each line, and each set-up searches the whole system
        /// font collection.
        /// </summary>
        public IReadOnlyList<FontFamily> FallbacksFor(string text) => owner.NeededFallbacks(font, style, fallbacks, text);
    }

    /// <summary>
    /// Chooses the fonts for kit text and measures lines without drawing them: a width costs one layout pass, while
    /// drawing a line (<see cref="FontAtlas.GetText"/>) costs a rasterisation and a texture upload. Thread-safe.
    /// </summary>
    public sealed class TextLayout
    {
        [ThreadStatic] private static long widthPasses;

        /// <summary>How many layout passes this thread has made to measure a width that was not cached.</summary>
        internal static long WidthPassesOnThisThread => widthPasses;

        /// <summary>Margin, in pixels, on every side of a drawn line, so antialiased edges are not cut off.</summary>
        public const float LinePadding = 2f;

        // These caches hold values that are cheap to compute again, so a full cache is emptied instead of being kept
        // in order of use. Sizes come from settings and characters from song titles, so none is bounded by what the
        // code names.
        private const int MaxLineFonts = 1024;
        private const int MaxWidths = 65536;
        private const int MaxCoverageEntries = 1 << 20;

        private readonly FontCollection fontCollection = new();
        private readonly Dictionary<(FontFace, FontWeight), (FontFamily Family, FontStyle Style)> bundled = new();
        private readonly IReadOnlyList<FontFamily> fallbackFamilies;
        private readonly object sync = new();
        private readonly Dictionary<(float Size, FontFace Face, FontWeight Weight, bool Tabular), LineFont> lineFonts = new();
        private readonly Dictionary<(string Text, float Size, FontFace Face, FontWeight Weight, bool Tabular), float> widths = new();
        // FallbacksFor reads these while drawing, outside sync, as well as while measuring under sync, so they are
        // concurrent dictionaries rather than guarded by sync.
        private readonly ConcurrentDictionary<(string Family, FontStyle Style), Font> fallbackFonts = new();
        // Asking the font library allocates a glyph list each time; the characters of song titles repeat.
        private readonly ConcurrentDictionary<(string Family, FontStyle Style, int CodePoint), bool> coverage = new();
        private readonly ConcurrentDictionary<(float Size, FontStyle Style), Font> primaryFonts = new();
        private readonly IReadOnlyList<FontFamily> primaryFallbacks;

        public TextLayout(string? fontPath = null)
        {
            LoadBundledFonts(Path.Combine(AppContext.BaseDirectory, "Resources", "Fonts"));

            // The bundled Inter gives every platform the same text, and a machine may have no system fonts at all (a
            // fresh Wine prefix, a minimal container); a system font becomes the main face only when the bundle is missing.
            if (!string.IsNullOrEmpty(fontPath) && File.Exists(fontPath))
                PrimaryFamily = fontCollection.Add(fontPath);
            else if (bundled.TryGetValue((FontFace.Text, FontWeight.Regular), out var inter))
                PrimaryFamily = inter.Family;
            else if (TrySelectLoadableSystemFamily(out var systemFamily))
                PrimaryFamily = systemFamily;
            else
                throw new InvalidOperationException("ERR_FONT_NONE: no bundled font in Resources/Fonts and no loadable system font installed");

            fallbackFamilies = BuildFallbacks();
            primaryFallbacks = FallbacksFor(PrimaryFamily);
        }

        /// <summary>The face of text drawn without a <see cref="FontFace"/>, and of every face when the bundle is missing.</summary>
        public FontFamily PrimaryFamily { get; }

        /// <summary>Whether the bundled typefaces were found; when not, lines use <see cref="PrimaryFamily"/>.</summary>
        public bool HasBundledFonts => bundled.Count > 0;

        /// <summary>The font and metrics of lines at <paramref name="pixelSize"/> pixels per em.</summary>
        public LineFont Line(float pixelSize, FontFace face = FontFace.Text, FontWeight weight = FontWeight.Regular, bool tabular = false)
        {
            lock (sync) return LineLocked(pixelSize, face, weight, tabular);
        }

        // The letters that reach highest above the baseline (b d f h k l) and lowest below it (g j p q y) in the Latin alphabet.
        private const string BodyHeightReference = "bdfhklgjpqy";
        private const float BodyHeightProbeSize = 256f;
        private readonly Dictionary<(FontFace Face, FontWeight Weight), float> bodyHeights = new();

        /// <summary>
        /// The body height of a line at <paramref name="pixelSize"/> pixels per em: from the bottom of the lowest descender to the
        /// top of the highest ascender of the face's Latin letters, which is the text height the Xbox Accessibility Guidelines
        /// (101) set minimums for. Measured from the glyph outlines, so it follows each face and weight; it is smaller than
        /// the em and larger than the cap height. Thread-safe.
        /// </summary>
        public float BodyHeight(float pixelSize, FontFace face = FontFace.Text, FontWeight weight = FontWeight.Regular)
        {
            lock (sync)
            {
                if (!bodyHeights.TryGetValue((face, weight), out float perEm))
                {
                    var line = LineLocked(BodyHeightProbeSize, face, weight, tabular: false);
                    perEm = TextMeasurer.MeasureBounds(BodyHeightReference, line.NewOptions(BodyHeightReference)).Height / BodyHeightProbeSize;
                    bodyHeights[(face, weight)] = perEm;
                }
                return perEm * pixelSize;
            }
        }

        /// <summary>
        /// The layout width (advance) of <paramref name="text"/> as <see cref="FontAtlas.GetText"/> draws it. Empty
        /// text measures as a space, because that is what is drawn for it.
        /// </summary>
        public float Advance(string text, float pixelSize, FontFace face = FontFace.Text, FontWeight weight = FontWeight.Regular, bool tabular = false)
        {
            text = string.IsNullOrEmpty(text) ? " " : TextSanitiser.Sanitise(text);
            if (text.Length == 0) text = " ";
            var key = (text, pixelSize, face, weight, tabular);
            LineFont line;
            lock (sync)
            {
                if (widths.TryGetValue(key, out float known)) return known;
                line = LineLocked(pixelSize, face, weight, tabular);
            }

            // The layout pass runs outside the lock: it takes milliseconds, and a draw thread that asks for a cached width, or
            // workers measuring other lines, must not wait for it. Two threads measuring the same text both store the same width.
            widthPasses++;
            float width = TextMeasurer.MeasureAdvance(text, line.NewOptions(text)).Width;
            lock (sync)
            {
                if (widths.Count >= MaxWidths) widths.Clear();
                widths[key] = width;
            }
            return width;
        }

        /// <summary>
        /// The fallbacks, in their priority order, that supply a character of <paramref name="text"/> the main
        /// <paramref name="font"/> lacks; none for text it covers. Each character still comes from the first fallback that has
        /// it, so the line is laid out as with every fallback, while the font library sets up only the faces the
        /// line uses: it sets up every fallback it is given for each line, and each set-up searches the whole system
        /// font collection.
        /// </summary>
        internal IReadOnlyList<FontFamily> NeededFallbacks(Font font, FontStyle style, IReadOnlyList<FontFamily> fallbacks, string text)
        {
            bool[]? used = null;
            foreach (Rune rune in text.EnumerateRunes())
            {
                // The font library places these without asking which face has them: a control character takes the
                // first fallback's missing-glyph box, and a fallback's variation-sequence table can absorb a
                // selector. A line with one keeps every fallback.
                if (Rune.IsControl(rune) || IsVariationSelector(rune.Value)) return fallbacks;
                if (Covers(font, style, rune.Value)) continue;
                for (int i = 0; i < fallbacks.Count; i++)
                {
                    if (!Covers(FallbackFont(fallbacks[i], style), style, rune.Value)) continue;
                    used ??= new bool[fallbacks.Count];
                    used[i] = true;
                    break;
                }
            }

            if (used == null) return Array.Empty<FontFamily>();
            var needed = new List<FontFamily>();
            for (int i = 0; i < used.Length; i++)
            {
                if (used[i]) needed.Add(fallbacks[i]);
            }
            return needed;
        }

        private static bool IsVariationSelector(int codePoint) =>
            codePoint is >= 0xFE00 and <= 0xFE0F or >= 0xE0100 and <= 0xE01EF or >= 0x180B and <= 0x180D or 0x180F;

        /// <summary>The main face at <paramref name="size"/> in <paramref name="style"/>, made once: making a font costs a table lookup in the font library.</summary>
        public Font PrimaryFont(float size, FontStyle style)
        {
            if (primaryFonts.TryGetValue((size, style), out var known)) return known;
            // Sizes come from callers; a full cache is emptied rather than kept in order of use.
            if (primaryFonts.Count >= MaxLineFonts) primaryFonts.Clear();
            return primaryFonts.GetOrAdd((size, style), key => PrimaryFamily.CreateFont(key.Size, key.Style));
        }

        /// <summary>
        /// The fallbacks of <see cref="PrimaryFamily"/> that text drawn in <see cref="PrimaryFont"/> at <paramref name="size"/> needs for
        /// <paramref name="text"/> (see <see cref="NeededFallbacks"/>).
        /// </summary>
        public IReadOnlyList<FontFamily> PrimaryFallbacksFor(float size, FontStyle style, string text) =>
            NeededFallbacks(PrimaryFont(size, style), style, primaryFallbacks, text);

        private LineFont LineLocked(float pixelSize, FontFace face, FontWeight weight, bool tabular)
        {
            var key = (pixelSize, face, weight, tabular);
            if (lineFonts.TryGetValue(key, out var line)) return line;
            if (lineFonts.Count >= MaxLineFonts) lineFonts.Clear();
            var (font, style) = ResolveFont(face, weight, pixelSize);
            line = new LineFont(this, font, style, pixelSize, tabular, FallbacksFor(font.Family));
            lineFonts[key] = line;
            return line;
        }

        /// <summary>
        /// <paramref name="family"/> in <paramref name="style"/>, made as the font library makes a fallback face, kept
        /// for checking which characters it has. Glyph coverage does not depend on the size.
        /// </summary>
        internal Font FallbackFont(FontFamily family, FontStyle style) =>
            fallbackFonts.GetOrAdd((family.Name, style), _ => family.CreateFont(1f, style));

        /// <summary>Whether <paramref name="face"/>, made in <paramref name="style"/>, has a glyph for <paramref name="codePoint"/>.</summary>
        internal bool Covers(Font face, FontStyle style, int codePoint)
        {
            var key = (face.Family.Name, style, codePoint);
            if (coverage.TryGetValue(key, out bool has)) return has;
            // Counting takes every lock of the dictionary, so it runs only on a miss.
            if (coverage.Count >= MaxCoverageEntries) coverage.Clear();
            return coverage.GetOrAdd(key, Has(face, new CodePoint(codePoint)));
        }

        // A face without the character still answers with glyph 0, its "missing glyph" box.
        private static bool Has(Font face, CodePoint codePoint) =>
            face.TryGetGlyphs(codePoint, out var glyphs) && glyphs.Count > 0 && glyphs[0].GlyphMetrics.GlyphId != 0;

        // Fonts tried in order for characters the chosen face lacks: song titles, artists and difficulty names hold
        // Japanese, Chinese, Korean, kaomoji and symbols, which no single bundled font covers. Each platform ships
        // different fonts, so every installed one of these is used (Windows, then Linux, then macOS names).
        private static readonly string[] FallbackCandidates =
        {
            "Segoe UI", "Segoe UI Symbol", "Yu Gothic UI", "Meiryo UI", "Microsoft YaHei UI", "Microsoft JhengHei UI", "Malgun Gothic",
            "Gadugi", "Nirmala UI", "Leelawadee UI", "Ebrima", "Segoe UI Historic", "Segoe UI Emoji",
            "Noto Sans", "Noto Sans CJK JP", "Noto Sans JP", "Noto Sans CJK KR", "Noto Sans CJK SC", "Noto Sans Symbols", "Noto Sans Symbols 2",
            "Noto Sans Canadian Aboriginal", "DejaVu Sans",
            "Hiragino Sans", "Apple Symbols", "Arial Unicode MS"
        };

        /// <summary>
        /// The fallbacks for text in <paramref name="primary"/>, without that family itself: SixLabors.Fonts 2.0.4 lays
        /// out text whose family is also its own fallback with a gap of hundreds of pixels after a period ("1.1").
        /// </summary>
        public IReadOnlyList<FontFamily> FallbacksFor(FontFamily primary) => Excluding(fallbackFamilies, primary);

        /// <summary>
        /// Builds the ordered fallback font array for a custom <paramref name="primary"/> family (such as a storyboard
        /// font), putting <see cref="PrimaryFamily"/> first followed by platform fallbacks while excluding
        /// <paramref name="primary"/> itself and duplicates.
        /// </summary>
        public FontFamily[] BuildFallbacksFor(FontFamily primary)
        {
            var result = new List<FontFamily>(fallbackFamilies.Count + 1);
            if (!string.Equals(PrimaryFamily.Name, primary.Name, StringComparison.Ordinal))
                result.Add(PrimaryFamily);

            foreach (FontFamily family in FallbacksFor(primary))
            {
                bool seen = false;
                for (int i = 0; i < result.Count; i++)
                {
                    if (string.Equals(result[i].Name, family.Name, StringComparison.Ordinal))
                    {
                        seen = true;
                        break;
                    }
                }
                if (!seen)
                    result.Add(family);
            }

            return result.ToArray();
        }

        /// <summary><paramref name="fallbacks"/> without <paramref name="primary"/>'s family (see <see cref="FallbacksFor"/>).</summary>
        public static IReadOnlyList<FontFamily> Excluding(IEnumerable<FontFamily> fallbacks, FontFamily primary) =>
            fallbacks.Where(f => !string.Equals(f.Name, primary.Name, StringComparison.Ordinal)).ToList();

        private IReadOnlyList<FontFamily> BuildFallbacks()
        {
            var families = new List<FontFamily>();
            if (bundled.TryGetValue((FontFace.Text, FontWeight.Regular), out var inter)) families.Add(inter.Family);
            foreach (string name in FallbackCandidates)
            {
                if (SystemFonts.TryGet(name, out var family) && IsLoadableFamily(family)) families.Add(family);
            }
            return families;
        }

        private static bool TrySelectLoadableSystemFamily(out FontFamily family)
        {
            ReadOnlySpan<string> preferred = new[] { "Segoe UI", "Arial", "DejaVu Sans", "Liberation Sans", "Noto Sans" };
            foreach (string name in preferred)
            {
                if (SystemFonts.TryGet(name, out var candidate) && IsLoadableFamily(candidate))
                {
                    family = candidate;
                    return true;
                }
            }

            foreach (FontFamily candidate in SystemFonts.Families)
            {
                if (IsLoadableFamily(candidate))
                {
                    family = candidate;
                    return true;
                }
            }

            family = default;
            return false;
        }

        private static bool IsLoadableFamily(FontFamily family)
        {
            try
            {
                var font = family.CreateFont(12f, FontStyle.Regular);
                _ = font.TryGetGlyphs(new CodePoint('A'), out _);
                return true;
            }
            catch (FontException)
            {
                // Bitmap/color-only or non-TrueType fonts without a 'loca' table throw MissingFontTableException.
                return false;
            }
        }

        private void LoadBundledFonts(string directory)
        {
            var files = new (FontFace Face, FontWeight Weight, string File)[]
            {
                (FontFace.Text, FontWeight.Regular, "Inter-Regular.ttf"),
                (FontFace.Text, FontWeight.Medium, "Inter-Medium.ttf"),
                (FontFace.Text, FontWeight.SemiBold, "Inter-SemiBold.ttf"),
                (FontFace.Text, FontWeight.Bold, "Inter-Bold.ttf"),
                (FontFace.Display, FontWeight.SemiBold, "InterDisplay-SemiBold.ttf"),
                (FontFace.Display, FontWeight.Bold, "InterDisplay-Bold.ttf"),
                (FontFace.Mono, FontWeight.Regular, "JetBrainsMono-Regular.ttf"),
                (FontFace.Mono, FontWeight.Medium, "JetBrainsMono-Medium.ttf"),
                (FontFace.Mono, FontWeight.Bold, "JetBrainsMono-Bold.ttf"),
            };

            foreach (var (face, weight, file) in files)
            {
                string path = Path.Combine(directory, file);
                if (!File.Exists(path)) continue;
                try
                {
                    // Static weights other than Regular and Bold register as their own family
                    // ("Inter SemiBold"), so the style comes from the file's own description.
                    var family = fontCollection.Add(path, out FontDescription description);
                    bundled[(face, weight)] = (family, description.Style);
                }
                catch (Exception ex) when (ex is IOException or InvalidFontFileException or UnauthorizedAccessException)
                {
                    Console.WriteLine($"[WARN] ERR_FONT_BUNDLED_UNREADABLE: {path}: {ex.Message}");
                }
            }
        }

        private (Font Font, FontStyle Style) ResolveFont(FontFace face, FontWeight weight, float pixelSize)
        {
            if (TryBundled(face, weight, out var resolved) ||
                TryBundled(face, NearestWeight(face, weight), out resolved) ||
                TryBundled(FontFace.Text, weight, out resolved))
            {
                return (resolved.Family.CreateFont(pixelSize, resolved.Style), resolved.Style);
            }

            var style = weight >= FontWeight.SemiBold ? FontStyle.Bold : FontStyle.Regular;
            return (PrimaryFamily.CreateFont(pixelSize, style), style);
        }

        private bool TryBundled(FontFace face, FontWeight weight, out (FontFamily Family, FontStyle Style) resolved)
        {
            return bundled.TryGetValue((face, weight), out resolved);
        }

        // Display ships SemiBold and Bold only; Mono has no SemiBold.
        private static FontWeight NearestWeight(FontFace face, FontWeight weight) => face switch
        {
            FontFace.Display => weight >= FontWeight.Bold ? FontWeight.Bold : FontWeight.SemiBold,
            FontFace.Mono => weight == FontWeight.SemiBold ? FontWeight.Medium : weight,
            _ => weight
        };
    }
}
