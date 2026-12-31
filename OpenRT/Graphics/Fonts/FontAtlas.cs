using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using OpenRT.Graphics.Textures;
using OpenRT.Threading;
using OpenRT.UI.Kit;
using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace OpenRT.Graphics.Fonts
{
    public class FontGlyph
    {
        public Texture2D Texture { get; set; } = null!;
        public float Width { get; set; }
        public float Height { get; set; }

        /// <summary>
        /// Where the drawn glyphs sit inside the texture, in texture pixels from its top left: the texture also holds the
        /// space before the first glyph and above the line, so its middle is not the text's middle.
        /// </summary>
        public InkBox Ink { get; set; }

        /// <summary>The vertical span of a capital letter in the same font, in texture pixels from the top.</summary>
        public (float Top, float Bottom) Capital { get; set; }
    }

    /// <summary>The rectangle that bounds a text's drawn pixels, in the pixels of its texture.</summary>
    public readonly record struct InkBox(float Left, float Top, float Right, float Bottom)
    {
        public float Width => Right - Left;
        public float Height => Bottom - Top;
    }

    /// <summary>The bundled typefaces: Inter for text, Inter Display for large type, JetBrains Mono for figures.</summary>
    public enum FontFace
    {
        Text,
        Display,
        Mono
    }

    public enum FontWeight
    {
        Regular,
        Medium,
        SemiBold,
        Bold
    }

    /// <summary>
    /// A line of text rasterised at a fixed line height, so lines of the same size share a baseline
    /// whatever glyphs they contain. The texture has <see cref="Padding"/> pixels of margin on every side.
    /// </summary>
    public class TextGlyph
    {
        public Texture2D Texture { get; init; } = null!;
        public float TextureWidth { get; init; }
        public float TextureHeight { get; init; }
        public float Padding { get; init; }

        /// <summary>Layout width of the text (its advance), without padding.</summary>
        public float Width { get; init; }

        /// <summary>Line height in pixels.</summary>
        public float LineHeight { get; init; }

        /// <summary>Distance from the top of the line to the baseline.</summary>
        public float Baseline { get; init; }

        /// <summary>Height of capital letters, for centring a line on a box.</summary>
        public float CapHeight { get; init; }
    }

    /// <summary>
    /// Where gameplay text gets its textures: <see cref="FontAtlas"/> while playing, a stand-in where no graphics device exists.
    /// </summary>
    public interface IGlyphSource
    {
        /// <summary>A text drawn as <see cref="FontAtlas.CreateText"/> draws it, kept for the next call with the same arguments.</summary>
        FontGlyph GetOrCreateText(string text, float fontSize = 20f, bool isBold = false);

        /// <summary>
        /// A text drawn as <see cref="FontAtlas.CreateText"/> draws it and kept until <see cref="PinnedGeneration"/> changes, so a
        /// caller may hold the glyph between frames.
        /// </summary>
        FontGlyph GetPinnedText(string text, float fontSize, bool isBold);

        /// <summary>Changes when the glyphs <see cref="GetPinnedText"/> gave out are no longer kept.</summary>
        int PinnedGeneration { get; }

        /// <summary>How far each character of <paramref name="text"/> advances the pen (<see cref="TextRasteriser.CharacterAdvances"/>).</summary>
        float[] CharacterAdvances(string text, float fontSize, bool isBold);
    }

    public class FontAtlas : IDisposable, IGlyphSource
    {
        private readonly TextureManager textureManager;
        private readonly TextLayout layout;
        // HUD and key-label text: a score string changes with every hit, so what is kept is bounded by texture memory.
        private const long GlyphCacheBudgetBytes = 16L * 1024 * 1024;
        private readonly BudgetedCache<FontGlyph> glyphCache;
        private readonly object glyphSync = new();
        // The cache's key of each text asked for, so that asking for a kept text every frame builds no string. Cheap to
        // build again, so a full set is emptied.
        private const int MaxGlyphKeys = 4096;
        private readonly Dictionary<(string Text, float Size, bool Bold), string> glyphKeys = new();
        // Glyphs a caller holds between frames (the digits of a score). They are never evicted one by one: a released texture is
        // disposed a few frames later, and a holder still drawing it then gets a solid block (the renderer's white pixel), so the
        // whole set is released together when it outgrows its budget and PinnedGeneration tells holders to ask again.
        private const long PinnedBudgetBytes = 4L * 1024 * 1024;
        private readonly Dictionary<(string Text, float Size, bool Bold), FontGlyph> pinned = new();
        private long pinnedBytes;
        private int pinnedGeneration;
        // Kit text, bounded by texture memory: scrolling the whole song list renders thousands of strings once each.
        private const long LineCacheBudgetBytes = 64L * 1024 * 1024;
        private readonly BudgetedCache<TextGlyph> lineCache;
        private readonly object lineSync = new();
        // Song rows fit the same titles every frame; a cut costs a few layout passes only the first time. Cuts are
        // cheap to find again, so a full cache is emptied rather than kept in order of use.
        private const int MaxCachedFits = 16384;
        private readonly Dictionary<(string Text, float MaxWidth, float Size, FontFace Face, FontWeight Weight, bool KeepEnd), string> fits = new();
        private readonly object fitSync = new();
        private readonly TextRasteriser rasteriser;
        private readonly TextRasterPolicy policy = new(DefaultSyncBudgetMs, DefaultMinSyncLines);
        private readonly TextRasterWorkers workers;
        private long lastFrame = -1;

        /// <summary>
        /// What the draw thread may spend on lines drawn at <see cref="TextPriority.Budgeted"/> in one frame: covers the
        /// foreground labels of a single selection, speed, or control update in the same frame so visible UI text does not
        /// pop in piecemeal across frames, while staying bounded on large libraries and yielding to zero during fast scrolling.
        /// </summary>
        public const double DefaultSyncBudgetMs = 6.0;

        /// <summary>
        /// Guaranteed minimum <see cref="TextPriority.Budgeted"/> lines rasterised in the active frame when
        /// <see cref="SyncBudgetMs"/> is positive, so a single foreground song/control update finishes cleanly even on slower
        /// CPUs or complex CJK titles while fast-scroll (<see cref="SyncBudgetMs"/> = 0) and deferred list rows stay off-thread.
        /// </summary>
        public const int DefaultMinSyncLines = 16;

        // Half of the upload budget's count cap.
        private const int MaxLineUploadsPerFrame = 16;

        public FontAtlas(TextureManager textureManager, string? fontPath = null)
        {
            this.textureManager = textureManager;
            // An evicted line may have been drawn earlier this frame, so its texture is released, not disposed now.
            lineCache = new BudgetedCache<TextGlyph>(LineCacheBudgetBytes, g => (long)(g.TextureWidth * g.TextureHeight * 4), g => textureManager.Release(g.Texture));
            glyphCache = new BudgetedCache<FontGlyph>(GlyphCacheBudgetBytes, g => (long)(g.Width * g.Height * 4), g => textureManager.Release(g.Texture));
            layout = new TextLayout(fontPath);
            rasteriser = new TextRasteriser(layout);
            workers = new TextRasterWorkers(Prepare);
        }

        /// <summary>Whether the bundled typefaces were found; when not, <see cref="GetText"/> uses the system font.</summary>
        public bool HasBundledFonts => layout.HasBundledFonts;

        /// <summary>
        /// How many texts have been rasterised so far, by the draw thread and the workers together (see
        /// <see cref="TextRasteriser.Rasterisations"/>). Readable from any thread.
        /// </summary>
        public long Rasterisations => rasteriser.Rasterisations;

        /// <summary>
        /// Whether a line asked for through <see cref="TryGetText"/> with a priority below <see cref="TextPriority.Immediate"/>
        /// may be rasterised on worker threads, and is then drawn in a later frame. A screen that draws every frame turns it on;
        /// a capture that must show every line leaves it off (the default), and then every line is rasterised inside its call.
        /// Set on the draw thread.
        /// </summary>
        public bool DeferredRasterisation
        {
            get => policy.Deferral;
            set => policy.Deferral = value;
        }

        /// <summary>
        /// Lines requested from the workers, being drawn by them, or drawn and not yet uploaded. Zero while
        /// <see cref="DeferredRasterisation"/> is off: nothing uploads then, so requests left from an earlier run are not pending work.
        /// </summary>
        public int PendingRasterisations => policy.Deferral ? workers.Pending : 0;

        /// <summary>
        /// How long one frame may spend rasterising lines drawn at <see cref="TextPriority.Budgeted"/> inside their draw calls
        /// (<see cref="DefaultSyncBudgetMs"/> to start with); lines beyond it go to the workers. Zero leaves all of them to the workers.
        /// </summary>
        public double SyncBudgetMs
        {
            get => policy.SyncBudgetMs;
            set => policy.SyncBudgetMs = value;
        }

        /// <summary>
        /// A line of text at <paramref name="pixelSize"/> pixels per em in a bundled face. With
        /// <paramref name="tabular"/>, figures share one width (scores and timers do not jitter). A line that is not cached
        /// is rasterised inside the call.
        /// </summary>
        public TextGlyph GetText(string text, float pixelSize, FontFace face = FontFace.Text, FontWeight weight = FontWeight.Regular, bool tabular = false)
        {
            text = SanitiseLine(text);
            var spec = new TextLineSpec(text, pixelSize, face, weight, tabular);
            lock (lineSync)
            {
                return lineCache.Get(spec.Key, () => RenderLine(spec))!;
            }
        }

        /// <summary>
        /// Like <see cref="GetText"/>, but a line that is not cached may be left to the workers (see <see cref="TextPriority"/> and
        /// <see cref="DeferredRasterisation"/>). Returns null while the line is not ready: it is requested again on every call, so a
        /// caller that draws the line every frame sees it appear once it is uploaded, and a line that is no longer drawn is dropped.
        /// A line that failed to rasterise stays null. Draw thread only.
        /// </summary>
        public TextGlyph? TryGetText(string text, float pixelSize, FontFace face, FontWeight weight, bool tabular, TextPriority priority, int rank = 0)
        {
            text = SanitiseLine(text);
            var spec = new TextLineSpec(text, pixelSize, face, weight, tabular);
            BeginFrame();
            return TryGetLine(spec, priority, new TextJob(spec), rank);
        }

        /// <summary>
        /// The line for <paramref name="spec"/> if it is cached; otherwise rasterised in the call when <paramref name="priority"/> and the
        /// frame's budget allow, otherwise requested as <paramref name="job"/> and null.
        /// </summary>
        private TextGlyph? TryGetLine(TextLineSpec spec, TextPriority priority, TextJob job, int rank)
        {
            string key = spec.Key;
            lock (lineSync)
            {
                if (lineCache.TryGet(key, out var cached)) return cached;
                // A line a worker or an earlier call failed to make is left undrawn, not made again in every frame.
                if (workers.HasFailed(job.Key)) return null;
                if (policy.RasteriseNow(priority))
                {
                    long start = Stopwatch.GetTimestamp();
                    try
                    {
                        return lineCache.Get(key, () => RenderLine(spec));
                    }
                    // The font library or the device can fail on one odd line (a texture wider than the device allows); that line
                    // stays undrawn and the draw thread goes on.
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        workers.ReportFailure(job.Key, "ERR_UI_TEXT_RASTER_FAILED", ex);
                        return null;
                    }
                    finally
                    {
                        double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                        if (priority == TextPriority.Budgeted)
                            policy.ChargeBudgetedLine(elapsed);
                        else
                            policy.Charge(elapsed);
                    }
                }
            }

            workers.Request(job.Key, job, rank);
            return null;
        }

        /// <summary>
        /// The line <paramref name="text"/> cut to <paramref name="maxWidth"/> (<see cref="Fit"/>, or <see cref="FitStart"/> with
        /// <paramref name="keepEnd"/>) and drawn as <see cref="GetText"/> draws it. For a priority below
        /// <see cref="TextPriority.Immediate"/> the cut itself, which costs several layout passes, is left to the workers too, so a
        /// frame that brings in many new titles spends none of its time on them; null while the line is not ready. Draw thread only.
        /// </summary>
        public TextGlyph? TryGetFittedText(string text, float maxWidth, float pixelSize, FontFace face, FontWeight weight, bool keepEnd, TextPriority priority, int rank = 0)
        {
            text = TextSanitiser.CapForFit(text, keepEnd);
            BeginFrame();
            var fitJob = new TextJob(new TextLineSpec(text, pixelSize, face, weight, false), maxWidth, keepEnd);
            string cut;
            if (TryRememberedFit(text, maxWidth, pixelSize, face, weight, keepEnd, out var remembered))
            {
                cut = remembered!;
            }
            else
            {
                if (workers.HasFailed(fitJob.Key)) return null;
                if (!policy.RasteriseNow(priority))
                {
                    workers.Request(fitJob.Key, fitJob, rank);
                    return null;
                }
                long start = Stopwatch.GetTimestamp();
                try
                {
                    cut = FitRemembered(text, maxWidth, pixelSize, face, weight, keepEnd);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    workers.ReportFailure(fitJob.Key, "ERR_UI_TEXT_RASTER_FAILED", ex);
                    return null;
                }
                finally
                {
                    policy.Charge(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                }
            }

            // Asked for as the fit job, so that a cut the worker is still drawing is not drawn a second time.
            var spec = new TextLineSpec(string.IsNullOrEmpty(cut) ? " " : cut, pixelSize, face, weight, false);
            return TryGetLine(spec, priority, fitJob, rank);
        }

        /// <summary>
        /// The draw a worker does for <paramref name="job"/>: the cut first when the job has one, at the job's own face and weight, so
        /// the line is never wider than the room it was cut for. Thread-safe; touches no graphics device.
        /// </summary>
        public RasterisedLine Prepare(TextJob job)
        {
            var spec = job.Spec;
            if (job.IsFitted)
            {
                string cut = FitRemembered(spec.Text, job.MaxWidth, spec.PixelSize, spec.Face, spec.Weight, job.KeepEnd);
                spec = spec with { Text = string.IsNullOrEmpty(cut) ? " " : cut };
            }
            return rasteriser.Rasterise(spec);
        }

        /// <summary>
        /// The measures of the line <see cref="GetText"/> would draw, without drawing it: a caller that places a line it cannot
        /// draw yet needs its width and baseline.
        /// </summary>
        public TextMetrics MetricsOf(string text, float pixelSize, FontFace face = FontFace.Text, FontWeight weight = FontWeight.Regular, bool tabular = false) =>
            rasteriser.MetricsOf(new TextLineSpec(SanitiseLine(text), pixelSize, face, weight, tabular));

        /// <summary>The body height of a line at <paramref name="pixelSize"/> pixels per em (<see cref="TextLayout.BodyHeight"/>).</summary>
        public float BodyHeightOf(float pixelSize, FontFace face = FontFace.Text, FontWeight weight = FontWeight.Regular) =>
            layout.BodyHeight(pixelSize, face, weight);

        /// <summary>
        /// Starts a frame (draw thread, before drawing): requests that were not repeated since the last frame have scrolled away and
        /// are dropped, and lines the workers finished become textures within the frame's upload budget. Does nothing again within
        /// the same frame, and nothing while <see cref="DeferredRasterisation"/> is off.
        /// </summary>
        public void BeginFrame()
        {
            if (!policy.Deferral) return;
            long frame = textureManager.Frame;
            if (frame == lastFrame) return;
            lastFrame = frame;
            policy.BeginFrame();
            workers.BeginFrame();
            var budget = textureManager.Uploads;
            int share = budget.Join(frame, workers.ReadyCount);
            // Text claims first, so a backlog of lines must not take the whole count cap and leave art its single guaranteed image.
            workers.Upload(budget, Math.Min(share, MaxLineUploadsPerFrame), AcceptLine);
        }

        private void AcceptLine(string requestKey, RasterisedLine line)
        {
            lock (lineSync)
            {
                // The line is cached under the key of the text that was drawn, which for a cut line is not the request's key, so the
                // same cut drawn for another request or by a plain call is one texture. A line the draw thread rasterised itself
                // in the meantime wins; the worker's copy is dropped.
                if (!lineCache.Contains(line.LineKey)) lineCache.Get(line.LineKey, () => ToGlyph(line));
            }
        }

        /// <summary>
        /// The <see cref="TextGlyph.Width"/> <see cref="GetText"/> gives <paramref name="text"/>, without drawing it:
        /// layout code measures many strings it never draws, such as every cut it tries while fitting a title.
        /// </summary>
        public float Measure(string text, float pixelSize, FontFace face = FontFace.Text, FontWeight weight = FontWeight.Regular, bool tabular = false) =>
            layout.Advance(text, pixelSize, face, weight, tabular);

        /// <summary><paramref name="text"/> cut to <paramref name="maxWidth"/> at its end (<see cref="TextFit.End"/>).</summary>
        public string Fit(string text, float maxWidth, float pixelSize, FontFace face = FontFace.Text, FontWeight weight = FontWeight.Regular) =>
            FitRemembered(text, maxWidth, pixelSize, face, weight, keepEnd: false);

        /// <summary><paramref name="text"/> cut to <paramref name="maxWidth"/> at its start (<see cref="TextFit.Start"/>).</summary>
        public string FitStart(string text, float maxWidth, float pixelSize, FontFace face = FontFace.Text, FontWeight weight = FontWeight.Regular) =>
            FitRemembered(text, maxWidth, pixelSize, face, weight, keepEnd: true);

        private bool TryRememberedFit(string text, float maxWidth, float pixelSize, FontFace face, FontWeight weight, bool keepEnd, out string? cut)
        {
            lock (fitSync) return fits.TryGetValue((text, maxWidth, pixelSize, face, weight, keepEnd), out cut);
        }

        private string FitRemembered(string text, float maxWidth, float pixelSize, FontFace face, FontWeight weight, bool keepEnd)
        {
            text = TextSanitiser.CapForFit(text, keepEnd);
            var key = (text, maxWidth, pixelSize, face, weight, keepEnd);
            lock (fitSync)
            {
                if (fits.TryGetValue(key, out string? remembered)) return remembered;
            }

            Func<string, float> measure = s => layout.Advance(s, pixelSize, face, weight);
            string cut = keepEnd ? TextFit.Start(text, maxWidth, measure) : TextFit.End(text, maxWidth, measure);
            lock (fitSync)
            {
                if (fits.Count >= MaxCachedFits) fits.Clear();
                fits[key] = cut;
            }
            return cut;
        }

        private TextGlyph RenderLine(TextLineSpec spec)
        {
            using var part = TickWatch.Within("draw new text");
            return ToGlyph(rasteriser.Rasterise(spec));
        }

        private TextGlyph ToGlyph(RasterisedLine line) => new()
        {
            Texture = textureManager.CreateFromPixels(line.Pixels, (uint)line.PixelWidth, (uint)line.PixelHeight),
            TextureWidth = line.PixelWidth,
            TextureHeight = line.PixelHeight,
            Padding = TextLayout.LinePadding,
            Width = line.Metrics.Width,
            LineHeight = line.Metrics.LineHeight,
            Baseline = line.Metrics.Baseline,
            CapHeight = line.Metrics.CapHeight
        };

        /// <summary>
        /// Told every text asked of <see cref="GetOrCreateText"/> and <see cref="GetPinnedText"/>, which gameplay draws with
        /// and no painter sees. A test of the words on screen sets it; null in play, where it costs one null check.
        /// </summary>
        internal Action<string>? TextAsked { get; set; }

        /// <summary>
        /// A text drawn as <see cref="CreateText"/> draws it, kept for the next call with the same arguments. The cache is bounded
        /// by texture memory and drops the least recently asked for first, so text that changes all the time (a score) costs
        /// memory only for what was drawn lately. A glyph is for the frame that asked: an evicted texture stays valid for the frames
        /// still in flight (<see cref="TextureManager.Release"/>), not beyond them. Draw thread only.
        /// </summary>
        public FontGlyph GetOrCreateText(string text, float fontSize = 20f, bool isBold = false)
        {
            TextAsked?.Invoke(text);
            text = SanitiseLine(text);
            lock (glyphSync)
            {
                if (!glyphKeys.TryGetValue((text, fontSize, isBold), out string? key))
                {
                    if (glyphKeys.Count >= MaxGlyphKeys) glyphKeys.Clear();
                    key = $"{text}_{fontSize}_{(isBold ? "b" : "r")}";
                    glyphKeys[(text, fontSize, isBold)] = key;
                }
                return glyphCache.TryGet(key, out var kept) ? kept! : AddGlyph(key, text, fontSize, isBold);
            }
        }

        // Apart from the lookup, so that only a miss allocates the closure that makes the glyph. Held under glyphSync.
        private FontGlyph AddGlyph(string key, string text, float fontSize, bool isBold) =>
            glyphCache.Get(key, () => CreateText(text, fontSize, isBold))!;

        /// <summary>
        /// A text drawn as <see cref="CreateText"/> draws it, kept for as long as <see cref="PinnedGeneration"/> stays the same: for
        /// the few texts that make up changing readouts (single digits, a unit), which a caller composes and may hold between
        /// frames. When the kept texts pass a small texture budget they are all released together and the generation changes;
        /// a caller then asks again. Draw thread only.
        /// </summary>
        public FontGlyph GetPinnedText(string text, float fontSize, bool isBold)
        {
            TextAsked?.Invoke(text);
            text = TextSanitiser.Sanitise(text);
            var key = (text, fontSize, isBold);
            lock (glyphSync)
            {
                if (pinned.TryGetValue(key, out var kept)) return kept;
                if (pinnedBytes >= PinnedBudgetBytes) ClearPinned();
                var glyph = CreateText(text, fontSize, isBold);
                pinned[key] = glyph;
                pinnedBytes += (long)(glyph.Width * glyph.Height * 4);
                return glyph;
            }
        }

        /// <summary>Changes whenever the glyphs given out by <see cref="GetPinnedText"/> were released.</summary>
        public int PinnedGeneration
        {
            get { lock (glyphSync) return pinnedGeneration; }
        }

        /// <summary>How far each character of <paramref name="text"/> advances the pen when it is drawn as <see cref="CreateText"/> draws it.</summary>
        public float[] CharacterAdvances(string text, float fontSize, bool isBold) => rasteriser.CharacterAdvances(text, fontSize, isBold);

        // Held under glyphSync. Released, not disposed: the frames still in flight may draw these textures.
        private void ClearPinned()
        {
            foreach (var glyph in pinned.Values) textureManager.Release(glyph.Texture);
            pinned.Clear();
            pinnedBytes = 0;
            pinnedGeneration++;
        }

        /// <summary>
        /// Rasterises <paramref name="text"/> without caching it: for text that changes often (readouts), whose
        /// caller releases the texture when the text changes. <see cref="GetOrCreateText"/> keeps recent strings.
        /// </summary>
        public FontGlyph CreateText(string text, float fontSize = 20f, bool isBold = false)
        {
            text = SanitiseLine(text);
            using var part = TickWatch.Within("draw new text");
            var drawn = rasteriser.RasteriseGlyph(text, fontSize, isBold);
            return new FontGlyph
            {
                Texture = textureManager.CreateFromPixels(drawn.Pixels, (uint)drawn.PixelWidth, (uint)drawn.PixelHeight),
                Width = drawn.PixelWidth,
                Height = drawn.PixelHeight,
                Ink = drawn.Ink,
                Capital = drawn.Capital
            };
        }

        private static string SanitiseLine(string text)
        {
            if (string.IsNullOrEmpty(text)) return " ";
            string sanitised = TextSanitiser.Sanitise(text);
            return sanitised.Length == 0 ? " " : sanitised;
        }

        public void Dispose()
        {
            // Workers hold pixels only, never textures; a line they finish after this is dropped, not uploaded.
            workers.Dispose();

            // Released textures are disposed when the texture manager is disposed, after this.
            lock (glyphSync)
            {
                glyphCache.Clear();
                ClearPinned();
            }
            lock (lineSync) lineCache.Clear();
        }
    }
}
