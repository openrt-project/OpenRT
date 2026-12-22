using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.UI.Kit;

namespace OpenRT.UI.Audit
{
    /// <summary>
    /// Collects what the painter draws in one frame, for the interface audit: every text with its box, size, face, colour and cut,
    /// and every fill and picture in draw order so the background behind each text can be worked out. It is installed on
    /// <see cref="UiPainter.Audit"/> only while a snapshot frame is drawn, so normal play never reaches it. Draw thread only.
    /// </summary>
    public sealed class UiTextRecorder
    {
        // A translucent fill at least this opaque, drawn over a text, counts as a scrim that dims it: the text is then inactive.
        // Soft shadows and focus washes are far below it.
        private const float ScrimAlpha = 0.3f;

        // A fill this opaque hides what is under it.
        private const float OpaqueAlpha = 0.999f;

        // The canvas every screen is laid out on; a fill that covers all of it is a modal's dim layer.
        private static readonly RectangleF Canvas = new(0f, 0f, 1920f, 1080f);

        // Rounded corners and the one-pixel inset of a panel's face are not modelled: a text counts as inside a fill when it is
        // within this many pixels of it.
        private const float Tolerance = 1f;

        private enum LayerKind : byte
        {
            Fill,
            Image,
            Gradient
        }

        private readonly record struct Layer(RectangleF Rect, LayerKind Kind, Colour4 Colour);

        private sealed record LineInfo(string Text, float Size, FontFace Face, FontWeight Weight, float BodyHeight, string? Original, UiTextRole Role);

        private readonly record struct Pending(LineInfo Line, RectangleF Box, RectangleF Ink, Colour4 Colour, int LayerCount, bool OverImage);

        public enum ScopeKind : byte
        {
            /// <summary>The dark copies a text draws under itself to stay readable over a picture; they are not texts of their own.</summary>
            Shadow,

            /// <summary>Text drawn over map art.</summary>
            OverImage
        }

        /// <summary>Ends a scope when disposed; the default value ends nothing, so a caller without a recorder pays nothing.</summary>
        public readonly struct Scope : IDisposable
        {
            private readonly UiTextRecorder? recorder;
            private readonly ScopeKind kind;

            internal Scope(UiTextRecorder recorder, ScopeKind kind)
            {
                this.recorder = recorder;
                this.kind = kind;
            }

            public void Dispose() => recorder?.Leave(kind);
        }

        private readonly List<Layer> layers = new();
        private readonly List<Pending> pending = new();
        // Lines are looked up by the glyph object the atlas gave out: the same glyph comes back for the same text, size and face.
        private readonly ConditionalWeakTable<TextGlyph, LineInfo> lines = new();
        // A cut text is drawn from the string a fitting call returned, so the cut is remembered by that string.
        private readonly Dictionary<string, (string Original, UiTextRole Role)> cuts = new(StringComparer.Ordinal);
        private readonly List<Colour4> stack = new();
        private int shadowDepth;
        private int imageDepth;

        /// <summary>How many glyphs were drawn in this frame without the recorder having seen them fetched.</summary>
        public int Unattributed { get; private set; }

        /// <summary>
        /// Whether recording has failed: a frame that hit an error is not trusted, and the session stops auditing. The error is
        /// logged once by <see cref="Fault"/>.
        /// </summary>
        public bool Faulted { get; private set; }

        /// <summary>
        /// Reports an error found while recording and stops the audit for the rest of the run. A hook in the painter calls it
        /// instead of letting the error reach the draw thread.
        /// </summary>
        public void Fault(string code, Exception ex)
        {
            if (Faulted) return;
            Faulted = true;
            Console.WriteLine($"[ERROR] {code}: {ex.GetType().Name}: {ex.Message}");
        }

        /// <summary>Starts a frame: forgets what the last one drew.</summary>
        public void Begin()
        {
            layers.Clear();
            pending.Clear();
            cuts.Clear();
            shadowDepth = 0;
            imageDepth = 0;
            Unattributed = 0;
        }

        public Scope Enter(ScopeKind kind)
        {
            if (kind == ScopeKind.Shadow) shadowDepth++;
            else imageDepth++;
            return new Scope(this, kind);
        }

        private void Leave(ScopeKind kind)
        {
            if (kind == ScopeKind.Shadow) shadowDepth--;
            else imageDepth--;
        }

        /// <summary>A fill of <paramref name="colour"/> (translucent ones composite over what is under them).</summary>
        public void NoteFill(RectangleF rect, Colour4 colour)
        {
            if (colour.A > 0f) layers.Add(new Layer(rect, LayerKind.Fill, colour));
        }

        /// <summary>A picture drawn over <paramref name="rect"/>.</summary>
        public void NoteImage(RectangleF rect) => layers.Add(new Layer(rect, LayerKind.Image, Colour4.Transparent));

        /// <summary>A gradient drawn over <paramref name="rect"/>.</summary>
        public void NoteGradient(RectangleF rect) => layers.Add(new Layer(rect, LayerKind.Gradient, Colour4.Transparent));

        /// <summary>
        /// A text the painter gave out as <paramref name="glyph"/>. <paramref name="original"/> is the text before a fitting call
        /// cut it, when it did.
        /// </summary>
        public void NoteLine(TextGlyph glyph, string text, float size, FontFace face, FontWeight weight, float bodyHeight, string? original = null, UiTextRole role = UiTextRole.Text)
        {
            if (original == null && cuts.TryGetValue(text, out var cut)) (original, role) = (cut.Original, cut.Role);
            lines.AddOrUpdate(glyph, new LineInfo(text, size, face, weight, bodyHeight, original, role));
        }

        /// <summary>A fitting call turned <paramref name="original"/> into <paramref name="shown"/>; nothing is noted when it fitted.</summary>
        public void NoteFit(string original, string shown, UiTextRole role)
        {
            if (!string.Equals(original, shown, StringComparison.Ordinal)) cuts[shown] = (original, role);
        }

        /// <summary>
        /// Text drawn from its own textures rather than as a painter line (the typing box's characters): <paramref name="ink"/>
        /// is where its capitals are drawn, in canvas units, and <paramref name="bodyHeight"/> its size for the large text rule.
        /// </summary>
        public void NoteInk(string text, float size, float bodyHeight, FontFace face, FontWeight weight, RectangleF ink, Colour4 colour)
        {
            if (shadowDepth > 0 || colour.A <= 0f || string.IsNullOrWhiteSpace(text)) return;
            var line = new LineInfo(text, size, face, weight, bodyHeight, null, UiTextRole.Text);
            pending.Add(new Pending(line, ink, ink, colour, layers.Count, imageDepth > 0));
        }

        /// <summary>A glyph drawn with its line box's top left at (<paramref name="left"/>, <paramref name="top"/>), optionally clipped by <paramref name="clip"/>.</summary>
        public void NoteDraw(TextGlyph glyph, float left, float top, Colour4 colour, RectangleF? clip = null)
        {
            if (shadowDepth > 0 || colour.A <= 0f) return;
            if (!lines.TryGetValue(glyph, out var line))
            {
                Unattributed++;
                return;
            }
            if (string.IsNullOrWhiteSpace(line.Text)) return;

            var box = new RectangleF(left, top, glyph.Width, glyph.LineHeight);
            // The pixels of a line lie between the top of its capitals and its baseline (and the stems and tails around them);
            // the background is read there, so a line box taller than its container still finds the container.
            var ink = new RectangleF(left, top + glyph.Baseline - glyph.CapHeight, glyph.Width, glyph.CapHeight);
            if (clip is { } scissor)
            {
                float clipLeft = MathF.Max(ink.Left, scissor.Left);
                float clipTop = MathF.Max(ink.Top, scissor.Top);
                float clipRight = MathF.Min(ink.Right, scissor.Right);
                float clipBottom = MathF.Min(ink.Bottom, scissor.Bottom);
                if (clipRight <= clipLeft || clipBottom <= clipTop) return;
                ink = new RectangleF(clipLeft, clipTop, clipRight - clipLeft, clipBottom - clipTop);
            }
            pending.Add(new Pending(line, box, ink, colour, layers.Count, imageDepth > 0));
        }

        /// <summary>
        /// Ends the frame and returns its texts. Each text's background is the fills drawn before it that contain it. A scrim
        /// drawn after it dims text and background alike and marks the text inactive, unless the scrim covers the whole canvas (a
        /// modal's dim layer): that text gets <see cref="UiBackgroundKind.BehindOverlay"/> and is not scored. A text that a
        /// picture, a gradient or an opaque fill was drawn over afterwards is not visible and is left out.
        /// </summary>
        public IReadOnlyList<UiTextRecord> End()
        {
            var records = new List<UiTextRecord>(pending.Count);
            foreach (var text in pending)
            {
                var background = text.OverImage ? UiBackground.Image : Resolve(text.Ink, text.LayerCount);
                // Over a flat background the text is recorded as the opaque colour the viewer sees.
                var colour = background.IsFlat ? UiPainter.Over(text.Colour, background.Colour) : text.Colour;
                bool inactive = false;
                bool hidden = false;
                bool behindOverlay = false;

                for (int i = text.LayerCount; i < layers.Count; i++)
                {
                    var layer = layers[i];
                    if (layer.Kind == LayerKind.Fill && layer.Colour.A >= ScrimAlpha && layer.Colour.A < OpaqueAlpha && Covers(layer.Rect, Canvas))
                    {
                        behindOverlay = true;
                        continue;
                    }
                    if (!Covers(layer.Rect, text.Ink)) continue;
                    if (layer.Kind != LayerKind.Fill || layer.Colour.A >= OpaqueAlpha)
                    {
                        hidden = true;
                        break;
                    }
                    if (layer.Colour.A >= ScrimAlpha) inactive = true;
                    if (!background.IsFlat) continue;
                    colour = UiPainter.Over(layer.Colour, colour);
                    background = UiBackground.Flat(UiPainter.Over(layer.Colour, background.Colour));
                }
                if (hidden) continue;
                if (behindOverlay) background = UiBackground.BehindOverlay;

                var line = text.Line;
                records.Add(new UiTextRecord(line.Text, text.Box, line.Size, line.Face, line.Weight, line.BodyHeight, colour, background, inactive,
                    line.Original != null, line.Original, line.Role));
            }
            return records;
        }

        /// <summary>The background behind <paramref name="rect"/> from the first <paramref name="below"/> layers.</summary>
        private UiBackground Resolve(RectangleF rect, int below)
        {
            // Walk back over the translucent fills that contain the rectangle to what they lie on, then composite forwards.
            stack.Clear();
            UiBackground under = UiBackground.Unknown;
            for (int i = below - 1; i >= 0; i--)
            {
                var layer = layers[i];
                if (!Covers(layer.Rect, rect)) continue;
                if (layer.Kind == LayerKind.Image) { under = UiBackground.Image; break; }
                if (layer.Kind == LayerKind.Gradient) { under = UiBackground.Gradient; break; }
                if (layer.Colour.A >= OpaqueAlpha) { under = UiBackground.Flat(new Colour4(layer.Colour.R, layer.Colour.G, layer.Colour.B, 1f)); break; }
                stack.Add(layer.Colour);
            }

            if (!under.IsFlat) return under;
            var colour = under.Colour;
            for (int i = stack.Count - 1; i >= 0; i--) colour = UiPainter.Over(stack[i], colour);
            return UiBackground.Flat(colour);
        }

        private static bool Covers(RectangleF outer, RectangleF inner) =>
            inner.Left >= outer.Left - Tolerance && inner.Top >= outer.Top - Tolerance
            && inner.Right <= outer.Right + Tolerance && inner.Bottom <= outer.Bottom + Tolerance;
    }
}
