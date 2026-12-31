using System;
using System.Numerics;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.UI.Audit;

namespace OpenRT.UI.Kit
{
    public enum TextAlign
    {
        Left,
        Centre,
        Right
    }

    /// <summary>
    /// Immediate-mode drawing in a skin's style. Screens draw only through these calls, so changing the
    /// skin restyles every screen. Edges are drawn as an outer fill under an inset fill, which assumes an
    /// opaque background behind the panel.
    /// </summary>
    public sealed partial class UiPainter
    {
        // The SDF shapes fill 0.46 of their quad (see ShaderSources), so a quad 1/0.92 larger than the
        // wanted diameter draws a circle of exactly that diameter.
        private const float ShapeFill = 0.92f;
        private const float ShapeCircle = 1f;
        private const float ShapeStar = 4f;

        public VeldridRenderer Renderer { get; }
        public UiSkin Skin { get; }

        /// <summary>Map art; without it, images are drawn as plain placeholders.</summary>
        public UiImageCache? Images { get; }

        private UiColours C => Skin.Colours;

        public UiPainter(VeldridRenderer renderer, UiSkin skin, UiImageCache? images = null)
        {
            Renderer = renderer;
            Skin = skin;
            Images = images;
        }

        /// <summary>Text colour on a panel: the accent's contrast colour on an accent-filled panel.</summary>
        public Colour4 PanelText(bool highlighted) => highlighted && Skin.AccentFill ? C.OnAccent : C.Text;

        /// <summary>Secondary text on a panel; see <see cref="PanelText"/>.</summary>
        public Colour4 PanelMuted(bool highlighted) =>
            highlighted && Skin.AccentFill ? UiColourMath.Faded(C.OnAccent, C.Accent, 0.78f) : C.Muted;

        /// <summary>
        /// The accent for a line or mark drawn straight on the screen's background: over dimmed art, which is dark under
        /// light backdrop text, it takes the dark theme's step (see <see cref="UiColours.AccentOn"/>).
        /// </summary>
        public Colour4 AccentOnBackdrop => BackdropDrawn ? C.AccentOn(UiColourMath.ContrastText(C.OnBackdrop)) : C.Accent;

        /// <summary><see cref="AccentOnBackdrop"/> at <paramref name="alpha"/> as a wash behind backdrop text.</summary>
        public Colour4 AccentWashOnBackdrop(float alpha) =>
            UiColourMath.Wash(AccentOnBackdrop, BackdropDrawn ? UiColourMath.ContrastText(C.OnBackdrop) : C.Background, alpha, OnBackdrop);

        public static RectangleF Inset(RectangleF r, float by) => new(r.X + by, r.Y + by, Math.Max(0, r.Width - by * 2), Math.Max(0, r.Height - by * 2));

        public static RectangleF Inset(RectangleF r, float horizontal, float vertical) =>
            new(r.X + horizontal, r.Y + vertical, Math.Max(0, r.Width - horizontal * 2), Math.Max(0, r.Height - vertical * 2));

        /// <summary><paramref name="top"/> composited over an opaque <paramref name="under"/>.</summary>
        public static Colour4 Over(Colour4 top, Colour4 under) =>
            new(under.R + (top.R - under.R) * top.A, under.G + (top.G - under.G) * top.A, under.B + (top.B - under.B) * top.A, 1f);

        // ---------------------------------------------------------------- text

        public TextGlyph Glyph(string text, float size, FontFace face = FontFace.Text, FontWeight weight = FontWeight.Regular, bool tabular = false) =>
            Renderer.FontAtlas.GetText(text, size, face, weight, tabular);

        public float Measure(string text, float size, FontFace face = FontFace.Text, FontWeight weight = FontWeight.Regular, bool tabular = false) =>
            Renderer.FontAtlas.Measure(text, size, face, weight, tabular);

        /// <summary>
        /// The smallest text size drawn since <see cref="ResetTextSizeTracking"/>, for readability checks of a screen
        /// (draw thread only, like all drawing).
        /// </summary>
        public static float SmallestTextSize { get; private set; } = float.MaxValue;

        /// <summary>Starts tracking <see cref="SmallestTextSize"/> afresh, before a screen is drawn.</summary>
        public static void ResetTextSizeTracking() => SmallestTextSize = float.MaxValue;

        /// <summary>The smallest text size, on the 1920×1080 canvas, that stays readable when the window is smaller.</summary>
        public const float MinimumReadableTextSize = 14f;

        /// <summary>
        /// The recorder that sees every text and fill drawn through any painter, set only while a visual snapshot frame is drawn
        /// (the interface audit); null in play, where each hook is one null check. Draw thread only.
        /// </summary>
        public static UiTextRecorder? Audit { get; set; }

        /// <summary>Where open texts are drawn, set only in a build that has any (<see cref="OpenTextHints"/>). Draw thread only.</summary>
        public static OpenTextHints? OpenTexts { get; set; }

        /// <summary>
        /// How urgently the text drawn from now on needs its texture (see <see cref="TextPriority"/>); text that is not
        /// ready is not drawn in this frame, but its width is still returned, so a layout that places what follows is unchanged.
        /// </summary>
        public TextPriority TextPriority { get; set; } = TextPriority.Immediate;

        /// <summary>
        /// Which of the lines a frame leaves to the workers is prepared first: higher goes first, and among equals the line asked for
        /// last. A list sets it per row so that the rows at the top of a new page fill in before the ones below.
        /// </summary>
        public int TextRank { get; set; }

        /// <summary>
        /// Draws text at <paramref name="priority"/> and <paramref name="rank"/> until the returned scope is disposed, then as it was
        /// drawn before.
        /// </summary>
        public TextPriorityScope WithTextPriority(TextPriority priority, int rank = 0) => new(this, priority, rank);

        /// <summary>Restores the text priority and rank a <see cref="WithTextPriority"/> call replaced.</summary>
        public readonly struct TextPriorityScope : IDisposable
        {
            private readonly UiPainter painter;
            private readonly TextPriority previous;
            private readonly int previousRank;

            internal TextPriorityScope(UiPainter painter, TextPriority priority, int rank)
            {
                this.painter = painter;
                previous = painter.TextPriority;
                previousRank = painter.TextRank;
                painter.TextPriority = priority;
                painter.TextRank = rank;
            }

            public void Dispose()
            {
                painter.TextPriority = previous;
                painter.TextRank = previousRank;
            }
        }

        /// <summary>Which edge of a line <see cref="DrawGlyph"/> puts at the y it is given.</summary>
        public enum TextAnchor
        {
            /// <summary>The top of the line box.</summary>
            Top,

            /// <summary>The middle of the capital letters.</summary>
            CapitalsMiddle,

            /// <summary>The baseline.</summary>
            Baseline
        }

        /// <summary>Draws a line of text with the top of its line box at <paramref name="top"/>; returns its width.</summary>
        public float Text(string text, float x, float top, float size, Colour4 colour, FontFace face = FontFace.Text, FontWeight weight = FontWeight.Regular, TextAlign align = TextAlign.Left, bool tabular = false) =>
            DrawLine(text, x, top, TextAnchor.Top, size, colour, face, weight, align, tabular);

        /// <summary>Draws text with its capital letters centred on <paramref name="centreY"/>.</summary>
        public float TextMiddle(string text, float x, float centreY, float size, Colour4 colour, FontFace face = FontFace.Text, FontWeight weight = FontWeight.Regular, TextAlign align = TextAlign.Left, bool tabular = false) =>
            DrawLine(text, x, centreY, TextAnchor.CapitalsMiddle, size, colour, face, weight, align, tabular);

        /// <summary>Draws text with its baseline at <paramref name="baselineY"/>.</summary>
        public float TextBaseline(string text, float x, float baselineY, float size, Colour4 colour, FontFace face = FontFace.Text, FontWeight weight = FontWeight.Regular, TextAlign align = TextAlign.Left, bool tabular = false) =>
            DrawLine(text, x, baselineY, TextAnchor.Baseline, size, colour, face, weight, align, tabular);

        private float DrawLine(string text, float x, float anchorY, TextAnchor anchor, float size, Colour4 colour, FontFace face, FontWeight weight, TextAlign align, bool tabular)
        {
            var glyph = GlyphOf(text, size, face, weight, tabular);
            // A line that is not ready is not drawn, but it still has its width, so what follows it lands where it will once it is drawn.
            if (glyph == null) return Renderer.FontAtlas.MetricsOf(text, size, face, weight, tabular).Width;
            return DrawGlyph(glyph, x, anchorY, anchor, colour, align);
        }

        /// <summary>
        /// The line for <paramref name="text"/>, or null while it is not ready (see <see cref="TextPriority"/>); a caller that lays
        /// out around the line draws what depends on it only once it has the glyph.
        /// </summary>
        public TextGlyph? GlyphOf(string text, float size, FontFace face = FontFace.Text, FontWeight weight = FontWeight.Regular, bool tabular = false)
        {
            if (size < SmallestTextSize) SmallestTextSize = size;
            var glyph = Renderer.FontAtlas.TryGetText(text, size, face, weight, tabular, TextPriority, TextRank);
            if (glyph != null && Audit is { } audit) RecordLine(audit, glyph, text, null, size, face, weight, UiTextRole.Text);
            if (glyph != null) OpenTexts?.NoteLine(glyph, text);
            return glyph;
        }

        // The audit measures fonts and fits text on the draw thread; whatever goes wrong there stops the audit and not the frame.
        private void RecordLine(UiTextRecorder audit, TextGlyph glyph, string text, float? maxWidth, float size, FontFace face, FontWeight weight, UiTextRole role)
        {
            try
            {
                string shown = text;
                if (maxWidth is { } width)
                {
                    shown = Renderer.FontAtlas.Fit(text, width, size, face, weight);
                    audit.NoteFit(text, shown, role);
                }
                audit.NoteLine(glyph, shown, size, face, weight, Renderer.FontAtlas.BodyHeightOf(size, face, weight));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                audit.Fault("ERR_UI_AUDIT_FAILED", ex);
            }
        }

        /// <summary>
        /// The line for <paramref name="text"/> cut with an ellipsis to <paramref name="maxWidth"/> (<see cref="Fit"/>), or null while
        /// it is not ready. At a priority below immediate the cut is made off the draw thread as well. <paramref name="role"/> tells
        /// the interface audit how serious a cut is for this text.
        /// </summary>
        public TextGlyph? FittedGlyph(string text, float maxWidth, float size, FontFace face = FontFace.Text, FontWeight weight = FontWeight.Regular, UiTextRole role = UiTextRole.Text)
        {
            if (size < SmallestTextSize) SmallestTextSize = size;
            var glyph = Renderer.FontAtlas.TryGetFittedText(text, maxWidth, size, face, weight, keepEnd: false, TextPriority, TextRank);
            if (glyph != null && Audit is { } audit) RecordLine(audit, glyph, text, maxWidth, size, face, weight, role);
            if (glyph != null) OpenTexts?.NoteLine(glyph, text);
            return glyph;
        }

        /// <summary>Draws a line that <see cref="GlyphOf"/> or <see cref="FittedGlyph"/> gave; returns its width.</summary>
        public float DrawGlyph(TextGlyph glyph, float x, float anchorY, TextAnchor anchor, Colour4 colour, TextAlign align = TextAlign.Left)
        {
            float top = anchor switch
            {
                TextAnchor.CapitalsMiddle => anchorY - (glyph.Baseline - glyph.CapHeight / 2f),
                TextAnchor.Baseline => anchorY - glyph.Baseline,
                _ => anchorY
            };
            float left = align switch
            {
                TextAlign.Centre => x - glyph.Width / 2f,
                TextAlign.Right => x - glyph.Width,
                _ => x
            };
            Renderer.DrawTexturedQuad(glyph.Texture, Quad.FromRectangle(MathF.Round(left - glyph.Padding), MathF.Round(top - glyph.Padding), glyph.TextureWidth, glyph.TextureHeight), colour);
            // The renderer fades everything it draws by its opacity (the volume card fades in and out), so the audit sees the faded colour.
            Audit?.NoteDraw(glyph, left, top, colour.MultiplyAlpha(Renderer.Opacity), Renderer.ActiveScissor);
            OpenTexts?.NoteDraw(Renderer, glyph, left, top);
            return glyph.Width;
        }

        /// <summary>
        /// The text cut with an ellipsis to fit <paramref name="maxWidth"/>. <paramref name="role"/> tells the interface audit how
        /// serious a cut is for the text drawn from the result.
        /// </summary>
        public string Fit(string text, float maxWidth, float size, FontFace face = FontFace.Text, FontWeight weight = FontWeight.Regular, UiTextRole role = UiTextRole.Text)
        {
            string shown = Renderer.FontAtlas.Fit(text, maxWidth, size, face, weight);
            Audit?.NoteFit(text, shown, role);
            return shown;
        }

        /// <summary><paramref name="text"/>, or its end after "…" when it is wider than <paramref name="maxWidth"/> (typed text, whose end matters).</summary>
        public string FitStart(string text, float maxWidth, float size, FontFace face = FontFace.Text, FontWeight weight = FontWeight.Regular, UiTextRole role = UiTextRole.Text)
        {
            string shown = Renderer.FontAtlas.FitStart(text, maxWidth, size, face, weight);
            Audit?.NoteFit(text, shown, role);
            return shown;
        }

        /// <summary>A label in the skin's label case (upper case for some skins), small and muted.</summary>
        public float Label(string text, float x, float top, Colour4? colour = null, TextAlign align = TextAlign.Left)
        {
            bool upper = Skin.Type.UppercaseLabels;
            return Text(Skin.Label(text), x, top, 14f, colour ?? C.Muted, FontFace.Text, upper ? FontWeight.SemiBold : FontWeight.Medium, align);
        }

        /// <summary>A number in the skin's number face, with figures of equal width.</summary>
        public float Number(string text, float x, float top, float size, Colour4? colour = null, FontWeight weight = FontWeight.SemiBold, TextAlign align = TextAlign.Left) =>
            Text(text, x, top, size, colour ?? C.Text, Skin.Type.NumberFace, weight, align, tabular: true);

        // ---------------------------------------------------------------- shapes

        /// <summary>
        /// Fills everything the window shows, the margins beside the canvas included: a screen's background, or what dims it
        /// under an overlay. An opaque fill hides what the frame drew before it, which is then not painted.
        /// </summary>
        public void FillScreen(Colour4 colour)
        {
            Audit?.NoteFill(Renderer.VisibleArea, colour.MultiplyAlpha(Renderer.Opacity));
            Renderer.FillWindow(colour);
        }

        /// <summary>
        /// <paramref name="r"/> with each side that lies on an edge of the canvas moved out to that edge of the window, for a
        /// bar or a panel that must not stop short of it where the window has another shape than the canvas.
        /// </summary>
        public RectangleF ToScreenEdges(RectangleF r)
        {
            var screen = Renderer.VisibleArea;
            float left = r.X <= 0f ? screen.X : r.X;
            float top = r.Y <= 0f ? screen.Y : r.Y;
            float right = r.Right >= Renderer.ViewportWidth ? screen.Right : r.Right;
            float bottom = r.Bottom >= Renderer.ViewportHeight ? screen.Bottom : r.Bottom;
            return new RectangleF(left, top, right - left, bottom - top);
        }

        public void Fill(RectangleF r, Colour4 colour, float radius = 0f)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            Audit?.NoteFill(r, colour.MultiplyAlpha(Renderer.Opacity));
            var quad = Quad.FromRectangle(r.X, r.Y, r.Width, r.Height);
            if (radius >= 1f)
                Renderer.DrawRoundedRectangle(quad, colour, radius);
            else
                Renderer.DrawQuad(quad, colour);
        }

        // The part of a face that hides everything under it: inside its corners and its antialiased edge, and nothing of a
        // face that lets what is under it through.
        private RectangleF HiddenBy(RectangleF face, Colour4 fill, float radius) =>
            fill.A >= 1f && Renderer.Opacity >= 1f ? Inset(face, Renderer.InsideInset(radius)) : default;

        public void HorizontalGradient(RectangleF r, Colour4 left, Colour4 right, float radius = 0f)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            Audit?.NoteGradient(r);
            Renderer.DrawHorizontalGradient(Quad.FromRectangle(r.X, r.Y, r.Width, r.Height), left, right, radius);
        }

        public void VerticalGradient(RectangleF r, Colour4 top, Colour4 bottom, float radius = 0f)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            Audit?.NoteGradient(r);
            Renderer.DrawVerticalGradient(Quad.FromRectangle(r.X, r.Y, r.Width, r.Height), top, bottom, radius);
        }

        /// <summary>A rectangle with a colour at each corner, blended across it, optionally clipped to a rounded rectangle.</summary>
        public void CornerGradient(RectangleF r, Colour4 topLeft, Colour4 topRight, Colour4 bottomLeft, Colour4 bottomRight, float radius = 0f)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            Audit?.NoteGradient(r);
            Renderer.DrawCornerGradient(Quad.FromRectangle(r.X, r.Y, r.Width, r.Height), topLeft, topRight, bottomLeft, bottomRight, radius);
        }

        /// <summary>
        /// A soft light band leaning like "/" that has crossed <paramref name="phase"/> (0 to 1) of the way over <paramref name="r"/>,
        /// clipped to the rectangle's rounded corners; <paramref name="colour"/>'s alpha is its peak opacity.
        /// </summary>
        public void SweepBand(RectangleF r, Colour4 colour, float phase, float radius = 0f)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            Renderer.DrawSweepBand(Quad.FromRectangle(r.X, r.Y, r.Width, r.Height), colour, phase, radius);
        }

        public void Circle(float cx, float cy, float radius, Colour4 colour)
        {
            // A mark or a letter drawn on a circle sits in the square inscribed in it, which the audit takes as the fill behind it.
            if (Audit is { } audit)
            {
                float half = radius * 0.7071f;
                audit.NoteFill(new RectangleF(cx - half, cy - half, half * 2f, half * 2f), colour.MultiplyAlpha(Renderer.Opacity));
            }
            float size = radius * 2f / ShapeFill;
            Renderer.DrawShape(Quad.FromRectangle(cx - size / 2f, cy - size / 2f, size, size), colour, ShapeCircle);
        }

        public void Ring(float cx, float cy, float radius, float thickness, Colour4 colour)
        {
            float size = radius * 2f / ShapeFill;
            float inner = Math.Clamp((radius - thickness) / radius, 0.01f, 0.98f);
            Renderer.DrawShape(Quad.FromRectangle(cx - size / 2f, cy - size / 2f, size, size), colour, ShapeCircle, inner);
        }

        /// <summary>
        /// A ring segment with round ends around (<paramref name="cx"/>, <paramref name="cy"/>), <paramref name="radius"/> to the
        /// middle of its width. Angles are clock-face degrees: 0 points up and they grow clockwise, so 90 is right and 180 down.
        /// A sweep of 0 draws nothing, a negative sweep runs counterclockwise, and 360 or more is a full ring.
        /// </summary>
        public void Arc(float cx, float cy, float radius, float thickness, float startDegrees, float sweepDegrees, Colour4 colour) =>
            Renderer.DrawArc(new Vector2(cx, cy), radius, thickness, startDegrees, sweepDegrees, colour);

        /// <summary>A filled triangle with antialiased edges; <paramref name="cornerRadius"/> rounds its corners (0 keeps them sharp).</summary>
        public void Triangle(Vector2 a, Vector2 b, Vector2 c, Colour4 colour, float cornerRadius = 0f) =>
            Renderer.DrawTriangle(a, b, c, colour, cornerRadius);

        /// <summary>An antialiased straight line of any angle with round ends, which reach half a thickness beyond both points.</summary>
        public void Capsule(Vector2 from, Vector2 to, float thickness, Colour4 colour) =>
            Renderer.DrawCapsule(from, to, thickness, colour);

        /// <summary>The outline of a rounded rectangle, <paramref name="thickness"/> pixels wide inside its edge.</summary>
        public void Outline(RectangleF r, float radius, float thickness, Colour4 colour)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            // Inside the line the shader discards every pixel, after having worked out that it is empty.
            Renderer.BeginAround(Inset(r, Renderer.InsideInset(Math.Max(1f, radius), Math.Max(0.5f, Math.Abs(thickness)))));
            Renderer.DrawRoundedBorder(Quad.FromRectangle(r.X, r.Y, r.Width, r.Height), colour, radius, thickness);
            Renderer.EndAround();
        }

        /// <summary>
        /// A note's approach indicator around the key <paramref name="key"/>: the key's own shape (the skin's panel
        /// corners) grown <paramref name="scale"/> times about its centre, so it closes exactly onto the key.
        /// </summary>
        public void ApproachIndicator(RectangleF key, float scale, float thickness, Colour4 colour)
        {
            float w = key.Width * scale, h = key.Height * scale;
            var r = new RectangleF(key.X + (key.Width - w) / 2f, key.Y + (key.Height - h) / 2f, w, h);
            Outline(r, Skin.Shape.Radius * scale, thickness, colour);
        }

        public void Star(float cx, float cy, float radius, Colour4 colour)
        {
            float size = radius * 2f / ShapeFill;
            Renderer.DrawShape(Quad.FromRectangle(cx - size / 2f, cy - size / 2f, size, size), colour, ShapeStar);
        }

        /// <summary>A straight line of any angle.</summary>
        public void Line(Vector2 from, Vector2 to, float thickness, Colour4 colour)
        {
            var along = Vector2.Normalize(to - from);
            var across = new Vector2(-along.Y, along.X) * (thickness / 2f);
            Renderer.DrawQuad(new Quad(from + across, to + across, from - across, to - across), colour);
        }

        public void SearchIcon(float cx, float cy, float size, Colour4 colour)
        {
            float r = size * 0.32f;
            Ring(cx - size * 0.08f, cy - size * 0.08f, r, Math.Max(1.6f, size * 0.09f), colour);
            var handleStart = new Vector2(cx + r * 0.62f, cy + r * 0.62f);
            Line(handleStart, handleStart + new Vector2(size * 0.24f, size * 0.24f), Math.Max(1.8f, size * 0.1f), colour);
        }

        /// <summary>A soft shadow under a rounded rectangle: layers of falling opacity.</summary>
        public void Shadow(RectangleF r, float radius, float spread, float opacity, float offsetY = 0f)
        {
            const int layers = 6;
            for (int i = layers; i >= 1; i--)
            {
                float grow = spread * i / layers;
                var layer = new RectangleF(r.X - grow, r.Y - grow + offsetY, r.Width + grow * 2, r.Height + grow * 2);
                Fill(layer, new Colour4(0f, 0f, 0f, opacity / layers), radius + grow);
            }
        }

        // ---------------------------------------------------------------- panels

        /// <summary>The skin's panel: a card, a keycap, an outline or a flat block.</summary>
        public void Panel(RectangleF r, bool raised = false, bool highlighted = false)
        {
            float radius = Skin.Shape.Radius;
            bool accentFill = highlighted && Skin.AccentFill;
            var fill = accentFill ? C.Accent : raised ? C.Raised : C.Surface;
            var edge = accentFill ? Over(new Colour4(0f, 0f, 0f, 0.18f), C.Accent) : highlighted ? C.Accent : Over(C.Edge, fill);
            float edgeWidth = highlighted && !accentFill ? 2f : 1f;
            var face = Inset(r, edgeWidth);
            float faceRadius = Math.Max(0f, radius - edgeWidth);
            var covered = HiddenBy(face, fill, faceRadius);

            switch (Skin.Shape.Style)
            {
                case SurfaceStyle.Solid:
                    Renderer.BeginAround(covered);
                    Shadow(r, radius, 18f, 0.22f, 6f);
                    Fill(r, edge, radius);
                    Renderer.EndAround();
                    Fill(face, fill, faceRadius);
                    break;

                case SurfaceStyle.Keycap:
                    float lip = raised ? 6f : 4f;
                    var lipColour = accentFill ? Over(new Colour4(0f, 0f, 0f, 0.28f), C.Accent)
                        : highlighted ? Over(C.Accent.MultiplyAlpha(0.65f), C.Lip) : C.Lip;
                    Renderer.BeginAround(covered);
                    Shadow(new RectangleF(r.X, r.Y + lip, r.Width, r.Height), radius, 10f, 0.10f, 4f);
                    Fill(new RectangleF(r.X, r.Y + lip, r.Width, r.Height), lipColour, radius);
                    Fill(r, accentFill ? edge : highlighted ? C.Accent : C.Edge, radius);
                    Renderer.EndAround();
                    Fill(face, fill, faceRadius);
                    // Light catches the top edge of the cap.
                    Fill(new RectangleF(r.X + radius, r.Y + edgeWidth + 1f, Math.Max(0f, r.Width - radius * 2f), 1.5f), accentFill ? new Colour4(1f, 1f, 1f, 0.45f) : C.Highlight);
                    break;

                case SurfaceStyle.Hairline:
                    var under = accentFill ? C.Accent : raised ? C.Raised : C.Background;
                    float inner = Math.Max(0f, radius - 1f);
                    Renderer.BeginAround(HiddenBy(Inset(r, 1f), under, inner));
                    Fill(r, highlighted ? C.Accent : Over(C.Edge, under), radius);
                    Renderer.EndAround();
                    Fill(Inset(r, 1f), under, inner);
                    break;

                default:
                    Fill(r, fill, radius);
                    if (highlighted && !accentFill) Fill(new RectangleF(r.X, r.Y, 4f, r.Height), C.Accent, Math.Min(radius, 2f));
                    break;
            }
        }

        /// <summary>The colour of <see cref="Panel"/>'s face and how far inside its rectangle the face starts, for drawing over it.</summary>
        public (Colour4 Fill, float Inset) PanelFace(bool raised = false, bool highlighted = false)
        {
            bool accentFill = highlighted && Skin.AccentFill;
            var fill = accentFill ? C.Accent : raised ? C.Raised : C.Surface;
            return Skin.Shape.Style switch
            {
                SurfaceStyle.Hairline => (accentFill ? C.Accent : raised ? C.Raised : C.Background, 1f),
                SurfaceStyle.Solid or SurfaceStyle.Keycap => (fill, highlighted && !accentFill ? 2f : 1f),
                _ => (fill, 0f)
            };
        }

        // ---------------------------------------------------------------- images

        /// <summary>Map art cropped to fill <paramref name="r"/>; a plain block when there is no image.</summary>
        public bool Image(RectangleF r, string? path, float radius = 0f, Colour4? placeholder = null)
        {
            var texture = Images?.Cover(path, (int)MathF.Ceiling(r.Width), (int)MathF.Ceiling(r.Height));
            if (texture == null)
            {
                Fill(r, placeholder ?? C.Raised, radius);
                return false;
            }
            Audit?.NoteImage(r);
            var quad = Quad.FromRectangle(r.X, r.Y, r.Width, r.Height);
            if (radius >= 1f)
                Renderer.DrawTexturedRoundedQuad(texture, quad, Colour4.White, radius);
            else
                Renderer.DrawTexturedQuad(texture, quad, Colour4.White);
            return true;
        }

        /// <summary>
        /// A song's art cropped to fill <paramref name="r"/>, keeping the previous ready cover during a brief grace window when
        /// an explicit <paramref name="slot"/> is given and crossfading smoothly when the next art arrives, or drawing the song
        /// tint (<see cref="ArtPlaceholder"/>) when the song has no art or loading exceeds the grace window. Returns how the art
        /// stood in this frame.
        /// </summary>
        /// <param name="path">The art file; null or empty when the song has none (yet).</param>
        /// <param name="pending">With no <paramref name="path"/>: whether the art is still being unpacked, so it may yet appear.</param>
        /// <param name="seed">Picks the tint (<see cref="ArtPlaceholder.SeedOf"/>).</param>
        /// <param name="tintWhenMissing">False draws nothing for a song without art, leaving the caller its own stand-in.</param>
        /// <param name="slot">Optional explicit slot key (such as hero cover or player cover) so single-cover slots keep the previous cover without flashing a placeholder; leave null for multi-card grids and list rows.</param>
        public ArtState SongArt(RectangleF r, string? path, bool pending, uint seed, float radius, bool tintWhenMissing = true, string? slot = null)
        {
            bool hasPath = !string.IsNullOrEmpty(path);
            if (!hasPath && pending) UiBusy.Report(BusySource.ArtLoad);
            var view = Images != null
                ? Images.CoverArt(path, (int)MathF.Ceiling(r.Width), (int)MathF.Ceiling(r.Height), pending, slot)
                : new ArtView(null, !hasPath && pending ? ArtState.Loading : ArtState.Missing, 1f);

            if (view.Texture != null || view.PlaceholderOpacity > 0f) Audit?.NoteImage(r);
            if (view.Texture != null)
            {
                var quad = Quad.FromRectangle(r.X, r.Y, r.Width, r.Height);
                if (view.PreviousTexture != null && view.PreviousOpacity > 0f)
                {
                    DrawTexturedRect(view.PreviousTexture, quad, Colour4.White, radius);
                    float incoming = Math.Clamp(1f - view.PreviousOpacity, 0f, 1f);
                    if (incoming > 0f)
                        DrawTexturedRect(view.Texture, quad, Colour4.White.MultiplyAlpha(incoming), radius);
                }
                else
                {
                    DrawTexturedRect(view.Texture, quad, Colour4.White, radius);
                }
            }

            if (view.State == ArtState.Missing && !tintWhenMissing) return view.State;
            if (view.PlaceholderOpacity > 0f)
                ArtPlaceholder.Draw(this, r, radius, seed, view.State != ArtState.Missing, Images?.ClockSeconds ?? 0.0, view.PlaceholderOpacity);
            return view.State;
        }

        private void DrawTexturedRect(OpenRT.Graphics.Textures.Texture2D texture, Quad quad, Colour4 colour, float radius)
        {
            if (radius >= 1f)
                Renderer.DrawTexturedRoundedQuad(texture, quad, colour, radius);
            else
                Renderer.DrawTexturedQuad(texture, quad, colour);
        }

        /// <summary>
        /// Stable 32-bit FNV-1a seed for a player's deterministic avatar gradient. A player who set no name has one colour,
        /// whether the name is blank or is what the words in use call such a player.
        /// </summary>
        public static uint AvatarSeed(string? playerName)
        {
            string name = playerName?.Trim() ?? "";
            // "Player" is the stored default name, so it seeds the colour of every unnamed player and is not a word to translate.
            string effective = name.Length == 0 || name == Texts.Common.PlayerUnnamed() ? "Player" : name;
            return ArtPlaceholder.SeedOf(effective, "");
        }

        /// <summary>Uppercase initial glyph extracted from <paramref name="playerName"/> (defaults to <c>"P"</c> when blank).</summary>
        public static string AvatarInitial(string? playerName)
        {
            string effective = string.IsNullOrWhiteSpace(playerName) ? Texts.Common.PlayerUnnamed() : playerName.Trim();
            System.Text.Rune? fallback = null;
            foreach (var rune in effective.EnumerateRunes())
            {
                if (System.Text.Rune.IsLetterOrDigit(rune))
                    return System.Text.Rune.ToUpperInvariant(rune).ToString();
                if (fallback is null && IsVisibleAvatarGlyph(rune))
                    fallback = rune;
            }
            return fallback is { } first ? System.Text.Rune.ToUpperInvariant(first).ToString() : "P";
        }

        private static bool IsVisibleAvatarGlyph(System.Text.Rune rune) =>
            rune != System.Text.Rune.ReplacementChar
            && System.Text.Rune.GetUnicodeCategory(rune) is not (
                System.Globalization.UnicodeCategory.Control
                or System.Globalization.UnicodeCategory.Format
                or System.Globalization.UnicodeCategory.Surrogate
                or System.Globalization.UnicodeCategory.PrivateUse
                or System.Globalization.UnicodeCategory.OtherNotAssigned
                or System.Globalization.UnicodeCategory.NonSpacingMark
                or System.Globalization.UnicodeCategory.SpacingCombiningMark
                or System.Globalization.UnicodeCategory.EnclosingMark
                or System.Globalization.UnicodeCategory.SpaceSeparator
                or System.Globalization.UnicodeCategory.LineSeparator
                or System.Globalization.UnicodeCategory.ParagraphSeparator);

        /// <summary>
        /// Draws a player's profile tile inside <paramref name="r"/>: the stamped rounded texture when loaded, or a deterministic
        /// dark dual-hue <see cref="ArtPlaceholder"/> gradient with a bold uppercase initial (<c>&gt;= 14 px</c>, <c>#FFFFFF</c>).
        /// </summary>
        public ArtState PlayerAvatar(RectangleF r, string playerName, string? avatarPath, long avatarWriteTicks, float radius)
        {
            if (r.Width <= 0f || r.Height <= 0f) return ArtState.Missing;
            uint seed = AvatarSeed(playerName);
            int size = (int)MathF.Ceiling(Math.Max(r.Width, r.Height));
            var view = !string.IsNullOrEmpty(avatarPath) && Images != null
                ? Images.Avatar(avatarPath, avatarWriteTicks, size)
                : new ArtView(null, ArtState.Missing, 1f);

            if (view.Texture != null)
            {
                Audit?.NoteImage(r);
                var quad = Quad.FromRectangle(r.X, r.Y, r.Width, r.Height);
                if (radius >= 1f) Renderer.DrawTexturedRoundedQuad(view.Texture, quad, Colour4.White, radius);
                else Renderer.DrawTexturedQuad(view.Texture, quad, Colour4.White);

                if (view.PlaceholderOpacity > 0f)
                {
                    var fadeTint = ArtPlaceholder.TintOf(seed, Images?.ClockSeconds ?? 0.0, light: false);
                    float op = view.PlaceholderOpacity;
                    CornerGradient(r, fadeTint.TopLeft.MultiplyAlpha(op), fadeTint.TopRight.MultiplyAlpha(op), fadeTint.BottomLeft.MultiplyAlpha(op), fadeTint.BottomRight.MultiplyAlpha(op), radius);
                }
                return ArtState.Ready;
            }

            bool animate = view.State == ArtState.Loading;
            double seconds = animate ? (Images?.ClockSeconds ?? 0.0) : 0.0;
            var tint = ArtPlaceholder.TintOf(seed, seconds, light: false);
            CornerGradient(r, tint.TopLeft, tint.TopRight, tint.BottomLeft, tint.BottomRight, radius);
            if (animate && ArtPlaceholder.BandPhase(seconds) is { } phase)
                SweepBand(r, new Colour4(1f, 1f, 1f, 0.16f), phase, radius);

            float fontSize = Math.Max(MinimumReadableTextSize, MathF.Round(Math.Min(r.Width, r.Height) * 0.45f));
            TextMiddle(AvatarInitial(playerName), r.X + r.Width / 2f, r.Y + r.Height / 2f, fontSize, Colour4.White, FontFace.Text, FontWeight.Bold, TextAlign.Centre);
            return view.State;
        }

        /// <summary>
        /// Map art baked into a song row as <paramref name="style"/> asks (see <see cref="UiImageCache.RowArt"/>),
        /// darkened to <paramref name="brightness"/>; false, drawing nothing, when there is no image.
        /// </summary>
        public bool RowArt(RectangleF r, string? path, UiRowArt style, Colour4? tone, float radius, float brightness = 1f)
        {
            var texture = Images?.RowArt(path, (int)MathF.Ceiling(r.Width), (int)MathF.Ceiling(r.Height), style, tone);
            if (texture == null) return false;
            Audit?.NoteImage(r);
            var tint = new Colour4(brightness, brightness, brightness, 1f);
            var quad = Quad.FromRectangle(r.X, r.Y, r.Width, r.Height);
            if (radius >= 1f)
                Renderer.DrawTexturedRoundedQuad(texture, quad, tint, radius);
            else
                Renderer.DrawTexturedQuad(texture, quad, tint);
            return true;
        }

        /// <summary>Text over art: a soft dark copy one and two pixels lower keeps it readable on light patches.</summary>
        public float ShadowedText(string text, float x, float top, float size, Colour4 colour, FontFace face = FontFace.Text, FontWeight weight = FontWeight.Regular, TextAlign align = TextAlign.Left, bool tabular = false)
        {
            // The audit sees one text, over a picture: the dark copies are part of how it is drawn, not texts of their own.
            using (Audit?.Enter(UiTextRecorder.ScopeKind.Shadow) ?? default)
            {
                Text(text, x, top + 2f, size, new Colour4(0f, 0f, 0f, 0.22f * colour.A), face, weight, align, tabular);
                Text(text, x, top + 1f, size, new Colour4(0f, 0f, 0f, 0.38f * colour.A), face, weight, align, tabular);
            }
            using (Audit?.Enter(UiTextRecorder.ScopeKind.OverImage) ?? default)
                return Text(text, x, top, size, colour, face, weight, align, tabular);
        }

        /// <summary><see cref="ShadowedText"/> for a line that <see cref="GlyphOf"/> or <see cref="FittedGlyph"/> gave.</summary>
        public float ShadowedGlyph(TextGlyph glyph, float x, float top, Colour4 colour, TextAlign align = TextAlign.Left)
        {
            using (Audit?.Enter(UiTextRecorder.ScopeKind.Shadow) ?? default)
            {
                DrawGlyph(glyph, x, top + 2f, TextAnchor.Top, new Colour4(0f, 0f, 0f, 0.22f * colour.A), align);
                DrawGlyph(glyph, x, top + 1f, TextAnchor.Top, new Colour4(0f, 0f, 0f, 0.38f * colour.A), align);
            }
            using (Audit?.Enter(UiTextRecorder.ScopeKind.OverImage) ?? default)
                return DrawGlyph(glyph, x, top, TextAnchor.Top, colour, align);
        }

        /// <summary>The skin's backdrop: the song's background, blurred and dimmed, over everything the window shows.</summary>
        /// <param name="dimPercent">
        /// The opacity of the dimming layer in percent, where the player set one for the screen; null is the skin's.
        /// </param>
        public void Backdrop(string? path, double? dimPercent = null, bool pending = false)
        {
            var backdrop = Skin.Backdrop;
            if (!backdrop.Show) return;
            const int width = 480, height = 270;
            var texture = Images?.Cover(path, width, height, backdrop.Blur, pending);
            if (texture == null) return;
            // The picture keeps its shape and covers the window; what hangs over an edge is not shown.
            var screen = Renderer.VisibleArea;
            float scale = Math.Max(screen.Width / width, screen.Height / height);
            var art = new RectangleF(screen.X + (screen.Width - width * scale) / 2f, screen.Y + (screen.Height - height * scale) / 2f, width * scale, height * scale);
            Audit?.NoteImage(art);
            Renderer.DrawTexturedQuad(texture, Quad.FromRectangle(art.X, art.Y, art.Width, art.Height), Colour4.White);
            var colour = backdrop.Colour;
            var shade = dimPercent is { } percent
                ? new Colour4(colour.R, colour.G, colour.B, (float)(Math.Clamp(percent, 0.0, 100.0) / 100.0))
                : colour.MultiplyAlpha(Math.Clamp(backdrop.Dim, 0f, 1f));
            // A layer with no opacity would still cost a pass over every pixel.
            if (shade.A > 0f) FillScreen(shade);
            BackdropDrawn = true;
        }

        /// <summary>Whether <see cref="Backdrop"/> drew the song art (there may be no art, or the skin hides it).</summary>
        public bool BackdropDrawn { get; private set; }

        /// <summary>
        /// Text drawn straight on the screen's background: the skin's backdrop text colour over the dimmed art, its
        /// ordinary text colour where no art was drawn (an empty library), since backdrop colours assume a dark dim.
        /// </summary>
        public Colour4 OnBackdrop => BackdropDrawn ? C.OnBackdrop : C.Text;

        /// <summary>Secondary text on the screen's background; see <see cref="OnBackdrop"/>.</summary>
        public Colour4 OnBackdropMuted => BackdropDrawn ? C.OnBackdropMuted : C.Muted;

        /// <summary>Extra height a panel draws below its rectangle (the keycap lip), for spacing.</summary>
        public float PanelDepth(bool raised = false) => PanelDepthOf(Skin, raised);

        /// <summary>
        /// <see cref="PanelDepth"/> for <paramref name="skin"/> without a painter, for code on the update thread that lays out
        /// what the draw thread paints.
        /// </summary>
        public static float PanelDepthOf(UiSkin skin, bool raised = false) => skin.Shape.Style == SurfaceStyle.Keycap ? (raised ? 6f : 4f) : 0f;

        /// <summary>A placeholder block shown while content loads, sized like the content it stands for.</summary>
        public void Skeleton(RectangleF r, float? radius = null)
        {
            var under = Skin.Shape.Style == SurfaceStyle.Hairline ? C.Background : C.Surface;
            Fill(r, Over(C.Text.MultiplyAlpha(0.08f), under), radius ?? Math.Min(Skin.Shape.Radius, r.Height / 2f));
        }

        public void Divider(float x, float y, float width) => Fill(new RectangleF(x, y, width, 1f), C.Edge);

        /// <summary>The unconstrained width <see cref="Chip"/> draws for <paramref name="text"/> at <paramref name="height"/>.</summary>
        public float ChipWidth(string text, float height, FontWeight weight = FontWeight.SemiBold, FontFace face = FontFace.Text, bool tabular = false)
        {
            float size = Math.Max(MinimumReadableTextSize, height * 0.5f);
            return Measure(text, size, face, weight, tabular) + height * 0.9f;
        }

        /// <summary>
        /// A pill with text at half its height, never below <see cref="MinimumReadableTextSize"/>; returns its width.
        /// </summary>
        public float Chip(string text, float x, float y, float height, Colour4 foreground, Colour4 background, FontWeight weight = FontWeight.SemiBold, FontFace face = FontFace.Text, bool tabular = false) =>
            TryChip(text, x, y, height, foreground, background, weight, face, tabular) ?? ChipWidth(text, height, weight, face, tabular);

        /// <summary>
        /// <see cref="Chip"/> for a caller that places more after it: null, with nothing drawn, while the text is not ready (see
        /// <see cref="TextPriority"/>), since the chip is as wide as its text. When <paramref name="maxWidth"/> is set, the text
        /// is cut with an ellipsis to fit inside the chip's horizontal padding, the drawn pill never exceeds
        /// <paramref name="maxWidth"/>, and null is returned without drawing when <paramref name="maxWidth"/> is too narrow to
        /// render the chip cleanly.
        /// </summary>
        public float? TryChip(string text, float x, float y, float height, Colour4 foreground, Colour4 background, FontWeight weight = FontWeight.SemiBold, FontFace face = FontFace.Text, bool tabular = false, float? maxWidth = null)
        {
            float size = Math.Max(MinimumReadableTextSize, height * 0.5f);
            float pad = height * 0.9f;
            bool capped = maxWidth is { } capValue && !float.IsPositiveInfinity(capValue);
            TextGlyph? glyph;
            if (capped)
            {
                float cap = maxWidth!.Value;
                if (float.IsNaN(cap) || cap <= 0f || cap <= pad) return null;
                float textBudget = cap - pad;
                glyph = tabular && Measure(text, size, face, weight, tabular: true) <= textBudget
                    ? GlyphOf(text, size, face, weight, tabular: true)
                    : FittedGlyph(text, textBudget, size, face, weight);
            }
            else
            {
                glyph = GlyphOf(text, size, face, weight, tabular);
            }

            if (glyph == null) return null;
            float width = glyph.Width + pad;
            if (capped)
            {
                float cap = maxWidth!.Value;
                // TextFit.End always returns at least "…", which can still exceed the pill when textBudget is tiny.
                if (glyph.Width > cap - 4f) return null;
                width = Math.Min(width, cap);
            }
            float radius = Skin.Shape.Style == SurfaceStyle.Hairline ? Skin.Shape.Radius : height / 2f;
            Fill(new RectangleF(x, y, width, height), background, radius);
            DrawGlyph(glyph, x + width / 2f, y + height / 2f, TextAnchor.CapitalsMiddle, foreground, TextAlign.Centre);
            return width;
        }

        /// <summary>A primary button without its label, for a label that is not centred text alone.</summary>
        public void ButtonFace(RectangleF r)
        {
            if (Skin.Shape.Style == SurfaceStyle.Keycap)
            {
                Renderer.BeginAround(HiddenBy(r, C.Accent, Skin.Shape.Radius));
                Fill(new RectangleF(r.X, r.Y + 4f, r.Width, r.Height), Over(new Colour4(0f, 0f, 0f, 0.25f), C.Accent), Skin.Shape.Radius);
                Renderer.EndAround();
            }
            Fill(r, C.Accent, Skin.Shape.Radius);
        }

        public void Button(RectangleF r, string text, bool primary = false)
        {
            if (primary)
            {
                ButtonFace(r);
                TextMiddle(text, r.X + r.Width / 2f, r.Y + r.Height / 2f, 16f, C.OnAccent, FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
                return;
            }
            Panel(r, raised: true);
            TextMiddle(text, r.X + r.Width / 2f, r.Y + r.Height / 2f, 16f, C.Text, FontFace.Text, FontWeight.Medium, TextAlign.Centre);
        }

        private const float KeyHintHeight = 26f;

        private float KeyCapWidth(string key) => Math.Max(KeyHintHeight, Measure(key, 14f, FontFace.Mono, FontWeight.Medium) + 14f);

        /// <summary>The width <see cref="KeyHint"/> draws for <paramref name="key"/> and <paramref name="label"/>, for centering a row of hints.</summary>
        public float KeyHintWidth(string key, string label) => KeyCapWidth(key) + 10f + Measure(label, 15f);

        /// <summary>A key cap with a label after it ("[Enter] Play"); returns the total width.</summary>
        public float KeyHint(float x, float centreY, string key, string label, Colour4? labelColour = null)
        {
            float height = KeyHintHeight;
            float keyWidth = KeyCapWidth(key);
            var cap = new RectangleF(x, centreY - height / 2f, keyWidth, height);
            float radius = Math.Min(Skin.Shape.Radius, 6f);
            if (Skin.Shape.Style == SurfaceStyle.Keycap)
            {
                Fill(new RectangleF(cap.X, cap.Y + 3f, cap.Width, cap.Height), C.Lip, radius);
                Fill(cap, C.Edge, radius);
                Fill(Inset(cap, 1f), C.Raised, Math.Max(0f, radius - 1f));
            }
            else
            {
                var under = Skin.Shape.Style == SurfaceStyle.Hairline ? C.Background : C.Surface;
                Fill(cap, Over(C.Edge, under), radius);
                Fill(Inset(cap, 1f), Skin.Shape.Style == SurfaceStyle.Hairline ? C.Background : C.Raised, Math.Max(0f, radius - 1f));
            }
            TextMiddle(key, cap.X + cap.Width / 2f, centreY, 14f, C.Text, FontFace.Mono, FontWeight.Medium, TextAlign.Centre);
            float labelWidth = TextMiddle(label, cap.Right + 10f, centreY, 15f, labelColour ?? C.Muted);
            return keyWidth + 10f + labelWidth;
        }

        /// <summary>A horizontal bar filled to <paramref name="fraction"/>.</summary>
        public void Bar(RectangleF r, float fraction, Colour4 fill, Colour4? track = null)
        {
            float radius = Skin.Shape.Style == SurfaceStyle.Hairline ? 0f : r.Height / 2f;
            Fill(r, track ?? C.Edge, radius);
            float width = r.Width * Math.Clamp(fraction, 0f, 1f);
            if (width >= 1f) Fill(new RectangleF(r.X, r.Y, Math.Max(width, r.Height), r.Height), fill, radius);
        }

        /// <summary>
        /// An on/off switch in the skin's style: a pill track, accent-filled when on, with the knob at the matching end.
        /// Keycap skins give the knob a lip like their keys; hairline skins outline the track instead of filling it.
        /// </summary>
        public void Switch(RectangleF r, bool on)
        {
            bool hairline = Skin.Shape.Style == SurfaceStyle.Hairline;
            float radius = hairline ? 2f : r.Height / 2f;
            var trackColour = on ? C.Accent : Over(C.Text.MultiplyAlpha(0.14f), hairline ? C.Background : C.Surface);
            if (hairline && !on)
                Outline(r, radius, 1f, Over(C.Edge, C.Background));
            else
                Fill(r, trackColour, radius);

            float inset = 3f;
            float knob = r.Height - inset * 2f;
            float kx = on ? r.Right - inset - knob : r.X + inset;
            var knobRect = new RectangleF(kx, r.Y + inset, knob, knob);
            float knobRadius = hairline ? 1f : knob / 2f;
            var knobColour = on ? C.OnAccent : hairline ? C.Muted : C.Raised;
            if (Skin.Shape.Style == SurfaceStyle.Keycap)
                Fill(new RectangleF(knobRect.X, knobRect.Y + 2f, knob, knob), Over(new Colour4(0f, 0f, 0f, 0.25f), on ? C.Accent : C.Lip), knobRadius);
            else if (!hairline)
                Shadow(knobRect, knobRadius, 4f, 0.18f, 1f);
            Fill(knobRect, knobColour, knobRadius);
        }
    }
}
