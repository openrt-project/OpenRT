using System;
using System.Collections.Generic;
using System.Numerics;
using OpenRT.Formats;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Scoring;
using OpenRT.Gameplay.Typing;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Graphics.Textures;
using OpenRT.Localization;
using OpenRT.Skinning;
using OpenRT.Storyboards;
using OpenRT.UI.Kit;
using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using RectangleF = OpenRT.Graphics.RectangleF;

namespace OpenRT.UI.Preview
{
    /// <summary>
    /// Draws the typing boxes of a play on the 1080p canvas: the box with its text, cursor and time bar, and a judged section's
    /// word and speed stacked above the box on screen. Everything it needs per section is worked out once and kept: the wrapped layout
    /// (<see cref="TypingBoxLayout"/>), and the characters are drawn from one small texture each (the glyphs of the printable
    /// ASCII range, made once per size), so typing, deleting and the cursor moving rasterize nothing. A section's layout and glyphs
    /// are made a few at a time in the seconds before its box shows, so the frame that shows it pays for none. Draw thread only.
    /// </summary>
    internal sealed class TypingBoxView
    {
        // The stack above the box: the gap from its lowest line to the box's top edge, and the speed line's text size.
        private const float GapToBox = 22f;
        private const float SpeedSize = 24f;

        // The margin the text rasteriser leaves left of a character's pen position in its texture.
        private const float GlyphMargin = 2f;

        // The free typing box's caret: its width, and the gap between it and the last character.
        private const float CaretWidth = 3f;
        private const float CaretGap = 4f;

        /// <summary>How long before a box starts to fade in its layout and glyphs begin to be made, in chart milliseconds.</summary>
        private const double WarmAheadMs = 5000.0;

        /// <summary>The glyph textures made in one frame while warming up.</summary>
        private const int WarmGlyphsPerFrame = 3;

        private readonly Dictionary<TypingSectionPlay, SectionLayouts> layouts = new();
        private readonly Dictionary<(char Character, float Size), FontGlyph> glyphs = new();
        private readonly object customGlyphLock = new();
        private readonly Dictionary<(int FontAssetIndex, bool Bold, char Character, float Size), FontGlyph> customGlyphs = new();
        private readonly List<Texture2D> customGlyphTextures = new();
        private StoryboardAssetStore? customGlyphOwner;
        private IReadOnlyList<TypingSectionPlay>? knownSections;
        private int glyphGeneration = -1;
        private (float TextSize, float Padding, float MaxHeight)? layoutBasis;
        private readonly FreeTypingLayout freeLayout = new();

        /// <summary>The widest box drawn since <see cref="ForgetWidth"/>, in canvas units; boxes are centred on the canvas. 0 for none.</summary>
        public float WidestDrawn { get; private set; }

        /// <summary>Starts counting <see cref="WidestDrawn"/> anew, for the boxes of the next frame.</summary>
        public void ForgetWidth() => WidestDrawn = 0f;

        /// <summary>Releases any GPU glyph textures created for a storyboard's custom typing fonts.</summary>
        public void ReleaseStoryboardGlyphs(TextureManager? textureManager)
        {
            lock (customGlyphLock)
            {
                if (textureManager != null)
                {
                    for (int i = 0; i < customGlyphTextures.Count; i++)
                        textureManager.Release(customGlyphTextures[i]);
                }
                customGlyphTextures.Clear();
                customGlyphs.Clear();
                customGlyphOwner = null;
            }
        }

        // A section's layouts: the target text, and the text with the wrong character inserted, kept for the last wrong character only.
        private sealed class SectionLayouts
        {
            public TypingBoxLayout? Plain;
            public TypingBoxLayout? WithWrong;
            public int WrongAt = -1;
            public char WrongChar;
            public int WarmedTo;
            public int? StoryboardFontIndex;
            public float StoryboardFontSize;
            public bool StoryboardBold = true;
        }

        /// <summary>
        /// Draws the box and judgment that show at <paramref name="timeMs"/> on the render clock: never two boxes or two judgments
        /// at once (see <see cref="TypingFade.Visibility"/>). A box fades in over the <paramref name="fadeChartMs"/> before its section
        /// starts, or over less when the section before it is still open, and out over the same time after it is judged (or ends);
        /// zero is a hard cut. A judgment lasts its full time unless a newer one replaces it, above the box on screen even when that
        /// is the next section's; <paramref name="latestNoteJudgedMs"/>, the newest note judgment of the top indicator that has reached
        /// <paramref name="timeMs"/> (<see cref="JudgmentStream.None"/> for none), replaces an older typing judgment. Its word follows
        /// <paramref name="showMarvelous"/> and <paramref name="hidePerfect"/> as a note's does (<see cref="TypingFade.PopupParts"/>),
        /// and its speed line shows whenever the section has one. <paramref name="skinColours"/> is the active skin's colors, whose
        /// typing keys restyle the box (see <see cref="TypingStyle.Section(UiColours, float, SkinColors)"/>). The Caps Lock pill shows
        /// above the box on screen when <see cref="CapsLockIndicator.IsShown"/> says so, and hides once the section is judged or while
        /// an earlier section's judgment is up over the box, so it never meets the judgment word. <paramref name="keyboardTop"/> is
        /// the keyboard's highest point on the canvas (<see cref="TypingBoxLayout.DefaultKeyboardTop"/> before it has been laid out):
        /// a box and its time bar stay above it, the box rising or shrinking its text when it must. Call it with the renderer on the
        /// 1920x1080 canvas.
        /// </summary>
        public void Draw(VeldridRenderer renderer, Func<UiSkin> skinOf, SkinColors skinColours, float keyboardTop, IReadOnlyList<TypingSectionPlay> sections, double timeMs, double fadeChartMs, double playbackRate,
            bool showMarvelous, bool hidePerfect, double latestNoteJudgedMs, bool capsLockIndicatorOn = false, bool capsLockOn = false,
            Func<int, ResolvedTypingStyle?>? storyboardStyleOf = null, OrtbTypingState[]? storyboardTypingStates = null, StoryboardAssetStore? storyboardAssets = null,
            bool officialJudgmentColours = false, bool officialRt = false)
        {
            lock (customGlyphLock)
            {
                if (!ReferenceEquals(storyboardAssets, customGlyphOwner))
                {
                    if (renderer.TextureManager != null)
                    {
                        for (int i = 0; i < customGlyphTextures.Count; i++)
                            renderer.TextureManager.Release(customGlyphTextures[i]);
                    }
                    customGlyphTextures.Clear();
                    customGlyphs.Clear();
                    customGlyphOwner = storyboardAssets;
                }
            }

            float bottomLimit = TypingStyle.BoxBottomLimit(keyboardTop);
            float maxHeight = TypingBoxLayout.MaxHeightFor(bottomLimit);
            if (!ReferenceEquals(sections, knownSections))
            {
                layouts.Clear();
                knownSections = sections;
            }
            if (sections.Count == 0) return;

            var atlas = renderer.FontAtlas;
            if (glyphGeneration != atlas.PinnedGeneration)
            {
                glyphs.Clear();
                glyphGeneration = atlas.PinnedGeneration;
            }

            // The theme is looked up (a lock and copies) only once something is warmed or drawn, never in a frame that shows nothing.
            UiSkin? skin = null;
            UiPainter? painter = null;
            TypingStyle? style = null;
            TypingProgress? popup = null;
            var popupParts = new TypingPopupParts(false, false);
            float popupOwnBoxTop = 0f;
            float boxOnScreenTop = float.NaN;
            bool hasStoryboard = storyboardStyleOf != null || storyboardTypingStates != null || storyboardAssets != null;
            for (int i = 0; i < sections.Count; i++)
            {
                var section = sections[i];
                // Sections are in start order, so none after this one is near either. The warm-up keys off the earliest a box
                // can begin to show; a box waits for the section before it, so it never begins earlier.
                double earliestShowsFrom = section.StartMs - fadeChartMs;
                if (timeMs < earliestShowsFrom - WarmAheadMs) break;

                ResolvedTypingStyle? sbStyle = storyboardStyleOf?.Invoke(i);
                if (timeMs < earliestShowsFrom)
                {
                    if (!NeedsWarming(section)) continue;
                    skin ??= skinOf();
                    style ??= StyleOf(skin, skinColours, maxHeight);
                    Warm(renderer, atlas, section, style, maxHeight, sbStyle, storyboardAssets);
                    continue;
                }

                var progress = section.Progress;
                var shown = TypingFade.Visibility(sections, i, timeMs, fadeChartMs, playbackRate, latestNoteJudgedMs);
                if (shown.IsHidden) continue;
                float alpha = shown.BoxAlpha;

                skin ??= skinOf();
                style ??= StyleOf(skin, skinColours, maxHeight);
                painter ??= new UiPainter(renderer, skin);
                OrtbTypingState? sbState = storyboardTypingStates != null && (uint)i < (uint)storyboardTypingStates.Length
                    ? storyboardTypingStates[i]
                    : null;

                var layout = LayoutOf(renderer, atlas, section, progress, style, maxHeight, sbStyle, storyboardAssets);
                float width = renderer.ViewportWidth;
                var box = new RectangleF((width - layout.Width) / 2f, TypingBoxLayout.BoxTop(layout.Height, bottomLimit), layout.Width, layout.Height);
                if (alpha > 0f) WidestDrawn = Math.Max(WidestDrawn, box.Width);
                double endedAt = progress.IsJudged ? progress.JudgedAtMs : section.DeadlineMs;
                if (hasStoryboard && (sbStyle.HasValue || sbState.HasValue))
                {
                    if (DrawBoxWithStoryboard(painter, renderer, atlas, style, layout, progress, box, alpha,
                        TypingFade.TimeLeft(timeMs, section.StartMs, section.EndMs, endedAt), sbStyle, sbState, storyboardAssets))
                    {
                        boxOnScreenTop = box.Y;
                    }
                }
                else if (alpha > 0f)
                {
                    DrawBox(painter, renderer, style, layout, progress, box, alpha, TypingFade.TimeLeft(timeMs, section.StartMs, section.EndMs, endedAt));
                    boxOnScreenTop = box.Y;
                }
                // The judgment word is centered over the box, where the pill sits, so the pill leaves with a judgment, this section's
                // or an earlier one's that is still up over this box.
                if (CapsLockIndicator.IsShown(capsLockIndicatorOn, capsLockOn, alpha > 0f && !progress.IsJudged && popup == null))
                    CapsLockIndicator.Draw(painter, box, alpha);
                // A judgment with nothing to show (its word hidden, no speed) is no popup: the pill need not leave for it.
                var parts = TypingFade.PopupParts(progress, showMarvelous, hidePerfect);
                if (shown.JudgmentShows && !parts.IsEmpty)
                {
                    popup = progress;
                    popupParts = parts;
                    popupOwnBoxTop = box.Y;
                }
            }

            // The judgment outlives its box: it stacks above whichever box is on screen, which is the next section's when that has
            // begun to show, and above its own box's place when none shows. It is drawn last, over the boxes.
            if (popup != null && skin != null && painter != null)
                DrawJudgment(painter, skin, skinColours, officialJudgmentColours, popup, popupParts, float.IsNaN(boxOnScreenTop) ? popupOwnBoxTop : boxOnScreenTop, renderer.ViewportWidth, timeMs, playbackRate, officialRt);
        }

        /// <summary>
        /// Draws the free typing box when <paramref name="state"/> is open: the text typed so far in the section box's place, in the free
        /// look (<see cref="TypingStyle.Free(UiColours, float, SkinColors)"/>), with a caret after the last character and no time bar or
        /// judgment. The text keeps the free box's size and wraps; the box grows with the lines until it reaches the band above the
        /// keyboard (see <see cref="TypingBoxLayout.MaxHeightFor"/>), then the oldest lines scroll out of its top so the latest lines and
        /// the caret stay in view. Call it with the renderer on the 1920x1080 canvas.
        /// </summary>
        public void DrawFree(VeldridRenderer renderer, Func<UiSkin> skinOf, SkinColors skinColours, float keyboardTop, FreeTypingState state)
        {
            if (!state.IsOpen) return;

            var skin = skinOf();
            var style = TypingStyle.Free(skin.Colours, skin.Shape.Radius, skinColours);
            var p = new UiPainter(renderer, skin);
            var atlas = renderer.FontAtlas;
            if (glyphGeneration != atlas.PinnedGeneration)
            {
                glyphs.Clear();
                glyphGeneration = atlas.PinnedGeneration;
            }

            float bottomLimit = TypingStyle.BoxBottomLimit(keyboardTop);
            float maxHeight = TypingBoxLayout.MaxHeightFor(bottomLimit);
            freeLayout.Update(atlas, state.Text, style.Metrics, style.TextSize);
            var layout = freeLayout;
            float lineHeight = layout.LineHeight;

            // An empty text has no lines: the box is one line tall and as wide as its padding and the caret.
            int first = layout.FirstVisibleLine(maxHeight, style.Padding);
            int shown = layout.Lines.Count - first;
            float width = Math.Max(layout.WidestFrom(first) + style.Padding * 2f, style.Padding * 2f + CaretWidth + CaretGap);
            float height = Math.Max(shown, 1) * lineHeight + style.Padding * 2f;

            var box = new RectangleF((renderer.ViewportWidth - width) / 2f, TypingBoxLayout.BoxTop(height, bottomLimit), width, height);
            WidestDrawn = Math.Max(WidestDrawn, box.Width);
            DrawFrame(p, style, box, 1f);

            float caretX = box.X + style.Padding;
            for (int row = 0; row < shown; row++)
            {
                var line = layout.Lines[first + row];
                float x = box.X + style.Padding - layout.Pen[line.Start];
                DrawGlyphs(renderer, layout.Text, layout.Pen, layout.TextSize, line, x, box.Y + style.Padding + lineHeight * (row + 0.5f), style, int.MaxValue, -1, -1, 1f);
            }
            if (shown > 0)
            {
                // The caret sits where the next character lands, after a trailing space too; a run of spaces cannot push it out of the box.
                var last = layout.Lines[^1];
                caretX = Math.Min(box.X + style.Padding + layout.Pen[layout.Text.Length] - layout.Pen[last.Start] + CaretGap, box.Right - style.Padding / 2f - CaretWidth);
            }
            float caretY = box.Y + style.Padding + lineHeight * (Math.Max(shown, 1) - 0.5f);
            p.Fill(new RectangleF(caretX, caretY - layout.TextSize * 0.5f, CaretWidth, layout.TextSize), style.Glow, CaretWidth / 2f);
        }

        // A layout is wrapped and fitted for one text size, padding and height cap, so the ones kept for another triple (a skin
        // chosen or edited, or the keyboard moved, between two frames) are made again.
        private TypingStyle StyleOf(UiSkin skin, SkinColors skinColours, float maxHeight)
        {
            var style = TypingStyle.Section(skin.Colours, skin.Shape.Radius, skinColours);
            var basis = (style.TextSize, style.Padding, maxHeight);
            if (layoutBasis != basis)
            {
                layouts.Clear();
                layoutBasis = basis;
            }
            return style;
        }

        private bool NeedsWarming(TypingSectionPlay section) =>
            !layouts.TryGetValue(section, out var kept) || kept.Plain == null || kept.WarmedTo < section.Text.Length;

        // Makes the layout in one frame and the glyphs of its text a few per frame after that.
        private void Warm(VeldridRenderer renderer, FontAtlas atlas, TypingSectionPlay section, TypingStyle style, float maxHeight,
            ResolvedTypingStyle? sbStyle, StoryboardAssetStore? sbAssets)
        {
            var kept = EnsureSectionLayoutBasis(section, style, sbStyle, out float targetSize, out int? fontIdx, out bool bold);
            IGlyphSource glyphSource = ResolveGlyphSource(renderer, atlas, fontIdx, bold, sbAssets);
            if (kept.Plain == null)
            {
                kept.Plain = TypingBoxLayout.Fit(glyphSource, section.Text, style.Metrics, targetSize, maxHeight);
                return;
            }

            int made = 0;
            while (kept.WarmedTo < section.Text.Length && made < WarmGlyphsPerFrame)
            {
                char c = section.Text[kept.WarmedTo++];
                if (c == ' ') continue;
                if (fontIdx == null && bold)
                {
                    if (glyphs.ContainsKey((c, kept.Plain.TextSize))) continue;
                    GlyphOf(atlas, c, kept.Plain.TextSize);
                }
                else
                {
                    GlyphOfStyled(renderer, atlas, glyphSource, c, kept.Plain.TextSize, fontIdx, bold);
                }
                made++;
            }
        }

        private SectionLayouts LayoutsOf(TypingSectionPlay section)
        {
            if (!layouts.TryGetValue(section, out var kept)) layouts[section] = kept = new SectionLayouts();
            return kept;
        }

        private SectionLayouts EnsureSectionLayoutBasis(TypingSectionPlay section, TypingStyle style, ResolvedTypingStyle? sbStyle,
            out float targetSize, out int? fontIdx, out bool bold)
        {
            targetSize = sbStyle?.FontSize is int sz && sz > 0 ? sz : style.TextSize;
            fontIdx = sbStyle?.FontAssetIndex;
            bold = sbStyle?.Bold ?? true;
            var kept = LayoutsOf(section);
            if (kept.Plain != null && (kept.StoryboardFontIndex != fontIdx || kept.StoryboardFontSize != targetSize || kept.StoryboardBold != bold))
            {
                kept.Plain = null;
                kept.WithWrong = null;
                kept.WarmedTo = 0;
            }
            kept.StoryboardFontIndex = fontIdx;
            kept.StoryboardFontSize = targetSize;
            kept.StoryboardBold = bold;
            return kept;
        }

        // The layout of what is shown: the target text, or with the wrong character inserted where it was typed. The plain layout
        // picks the text size; the one with a wrong character keeps that size so the text does not jump when a mistake is typed.
        private TypingBoxLayout LayoutOf(VeldridRenderer renderer, FontAtlas atlas, TypingSectionPlay section, TypingProgress progress, TypingStyle style, float maxHeight,
            ResolvedTypingStyle? sbStyle, StoryboardAssetStore? sbAssets)
        {
            var kept = EnsureSectionLayoutBasis(section, style, sbStyle, out float targetSize, out int? fontIdx, out bool bold);
            IGlyphSource glyphSource = ResolveGlyphSource(renderer, atlas, fontIdx, bold, sbAssets);
            kept.Plain ??= TypingBoxLayout.Fit(glyphSource, section.Text, style.Metrics, targetSize, maxHeight);
            if (!progress.HasWrong) return kept.Plain;

            char wrong = progress.Typed[^1];
            if (kept.WithWrong == null || kept.WrongAt != progress.Correct || kept.WrongChar != wrong)
            {
                kept.WithWrong = TypingBoxLayout.At(glyphSource, section.Text.Insert(progress.Correct, wrong.ToString()), style.Metrics, kept.Plain.TextSize);
                kept.WrongAt = progress.Correct;
                kept.WrongChar = wrong;
            }
            return kept.WithWrong;
        }

        private FontGlyph GlyphOf(FontAtlas atlas, char character, float size)
        {
            if (glyphs.TryGetValue((character, size), out var known)) return known;
            var glyph = atlas.GetPinnedText(character.ToString(), size * JudgmentIndicator.PointsPerPixel, true);
            glyphs[(character, size)] = glyph;
            return glyph;
        }

        private bool DrawBoxWithStoryboard(UiPainter p, VeldridRenderer renderer, FontAtlas atlas, TypingStyle baseStyle, TypingBoxLayout layout,
            TypingProgress progress, RectangleF box, float fade, float timeLeft,
            ResolvedTypingStyle? sbStyle, OrtbTypingState? sbState, StoryboardAssetStore? sbAssets)
        {
            float effectiveAlpha = sbState is { } st ? fade * Math.Clamp(st.Alpha, 0f, 1f) : fade;
            if (effectiveAlpha <= 0f || (sbState is { } stScale && stScale.Scale == 0f))
                return false;

            TypingStyle drawStyle = sbState is { } stCol
                ? baseStyle with
                {
                    Correct = stCol.ColorTyped.ResolveOverride(baseStyle.Correct),
                    Pending = stCol.ColorPending.ResolveOverride(baseStyle.Pending),
                    Current = stCol.ColorCurrent.ResolveOverride(baseStyle.Current)
                }
                : baseStyle;

            int? fontIdx = sbStyle?.FontAssetIndex;
            bool bold = sbStyle?.Bold ?? true;
            OrtbTextAlign align = sbStyle?.Align ?? OrtbTextAlign.Left;
            IGlyphSource glyphSource = ResolveGlyphSource(renderer, atlas, fontIdx, bold, sbAssets);

            bool pushed = false;
            if (sbState is { } stTx && (stTx.X != 0f || stTx.Y != 0f || stTx.Rotation != 0f || stTx.Scale != 1f))
            {
                float cx = box.X + box.Width * 0.5f;
                float cy = box.Y + box.Height * 0.5f;
                Matrix3x2 tx = Matrix3x2.CreateTranslation(-cx, -cy)
                    * Matrix3x2.CreateScale(stTx.Scale)
                    * Matrix3x2.CreateRotation(stTx.Rotation * (MathF.PI / 180f))
                    * Matrix3x2.CreateTranslation(cx + stTx.X, cy + stTx.Y);
                renderer.PushTransform(tx);
                pushed = true;
            }

            try
            {
                DrawBox(p, renderer, drawStyle, layout, progress, box, effectiveAlpha, timeLeft, align, glyphSource, fontIdx, bold);
            }
            finally
            {
                if (pushed) renderer.PopTransform();
            }
            return true;
        }

        private void DrawBox(UiPainter p, VeldridRenderer renderer, TypingStyle style, TypingBoxLayout layout, TypingProgress progress, RectangleF box, float fade, float timeLeft,
            OrtbTextAlign align = OrtbTextAlign.Left, IGlyphSource? glyphSource = null, int? fontAssetIndex = null, bool bold = true)
        {
            DrawFrame(p, style, box, fade);

            string shown = layout.Text;
            float size = layout.TextSize;
            // The wrong character takes its own slot after the correct ones, and the cursor stays on the character the player must
            // still type, which is the one after it.
            int wrongAt = progress.HasWrong ? progress.Correct : -1;
            int cursorAt = progress.Correct + (wrongAt >= 0 ? 1 : 0);
            // A judged section has no cursor: the box fades out showing only how far the player got.
            int current = !progress.IsJudged && cursorAt < shown.Length ? cursorAt : -1;
            float[] pen = layout.Pen;
            float contentWidth = box.Width - style.Padding * 2f;

            for (int row = 0; row < layout.Lines.Count; row++)
            {
                var line = layout.Lines[row];
                float lineOffset = align switch
                {
                    OrtbTextAlign.Center => (contentWidth - line.Width) * 0.5f,
                    OrtbTextAlign.Right => contentWidth - line.Width,
                    _ => 0f
                };
                float x = box.X + style.Padding + lineOffset - pen[line.Start];
                float centreY = box.Y + style.Padding + layout.LineHeight * (row + 0.5f);

                // The wrong character's tint and the current character's glow go under the text, so the letters stay crisp.
                if (wrongAt >= line.Start && wrongAt < line.End)
                    p.Fill(Slot(layout, wrongAt, x, centreY), style.Incorrect.MultiplyAlpha(0.22f * fade), 8f);
                if (current >= line.Start && current < line.End)
                {
                    var slot = Slot(layout, current, x, centreY);
                    for (int layer = TypingStyle.GlowHalos; layer >= 1; layer--)
                        p.Fill(new RectangleF(slot.X - layer * 5f, slot.Y - layer * 5f, slot.Width + layer * 10f, slot.Height + layer * 10f), style.Glow.MultiplyAlpha(TypingStyle.GlowHaloAlpha * style.GlowStrength * fade), 8f + layer * 5f);
                    p.Fill(slot, style.Glow.MultiplyAlpha(TypingStyle.GlowSlotAlpha * style.GlowStrength * fade), 8f);
                }

                DrawGlyphs(renderer, layout.Text, pen, size, line, x, centreY, style, progress.Correct, wrongAt, current, fade, glyphSource, fontAssetIndex, bold);

                // The bar under the wrong and the current character is what shows a space, which has no ink of its own.
                float bar = Math.Max(5f, size * 0.1f);
                if (wrongAt >= line.Start && wrongAt < line.End)
                {
                    var slot = Slot(layout, wrongAt, x, centreY);
                    p.Fill(new RectangleF(slot.X + 1f, centreY + size * 0.6f, slot.Width - 2f, bar), style.Incorrect.MultiplyAlpha(fade), bar / 2f);
                }
                if (current >= line.Start && current < line.End)
                {
                    var slot = Slot(layout, current, x, centreY);
                    p.Fill(new RectangleF(slot.X + 1f, centreY + size * 0.6f, slot.Width - 2f, bar), style.Glow.MultiplyAlpha(fade), bar / 2f);
                }
            }

            var track = new RectangleF((renderer.ViewportWidth - TypingStyle.TimeBarWidth) / 2f, box.Bottom + TypingStyle.TimeBarGap, TypingStyle.TimeBarWidth, TypingStyle.TimeBarHeight);
            p.Fill(track, style.TimeTrack.MultiplyAlpha(fade), TypingStyle.TimeBarHeight / 2f);
            // A fill shorter than the bar is tall would draw as a sliver, so any time left shows at least a dot.
            if (timeLeft > 0f)
                p.Fill(new RectangleF(track.X, track.Y, Math.Max(track.Width * timeLeft, TypingStyle.TimeBarHeight), track.Height), style.TimeFill.MultiplyAlpha(fade), TypingStyle.TimeBarHeight / 2f);
        }

        private static void DrawFrame(UiPainter p, TypingStyle style, RectangleF box, float fade)
        {
            p.Shadow(box, style.CornerRadius, 22f, 0.28f * fade, 6f);
            p.Fill(box, style.Background.MultiplyAlpha(fade), style.CornerRadius);
            p.Outline(box, style.CornerRadius, style.BorderWidth, style.Border.MultiplyAlpha(fade));
        }

        // One texture per character, placed where the whole line's layout puts it, in the color of the character's kind: the ones
        // before correctCount are Correct, then the wrong character, the current one, and the rest Pending. Picked here per
        // character rather than by a passed-in function, so drawing a line allocates nothing; the free box passes a correctCount past
        // its text and every glyph is Correct.
        private void DrawGlyphs(VeldridRenderer renderer, string shown, float[] pen, float textSize, TypingLine line, float x, float centreY, TypingStyle style, int correctCount, int wrongAt, int current, float fade,
            IGlyphSource? glyphSource = null, int? fontAssetIndex = null, bool bold = true)
        {
            var atlas = renderer.FontAtlas;
            bool useDefault = glyphSource == null || (fontAssetIndex == null && bold);
            for (int i = line.Start; i < line.End; i++)
            {
                char c = shown[i];
                if (c == ' ') continue;
                var glyph = useDefault
                    ? GlyphOf(atlas, c, textSize)
                    : GlyphOfStyled(renderer, atlas, glyphSource!, c, textSize, fontAssetIndex, bold);
                float capitalMiddle = (glyph.Capital.Top + glyph.Capital.Bottom) / 2f;
                var quad = Quad.FromRectangle(MathF.Round(x + pen[i] - GlyphMargin), MathF.Round(centreY - capitalMiddle), glyph.Width, glyph.Height);
                var colour = i < correctCount ? style.Correct : i == wrongAt ? style.Incorrect : i == current ? style.Current : style.Pending;
                renderer.DrawTexturedQuad(glyph.Texture, quad, colour.MultiplyAlpha(fade));
                if (UiPainter.Audit is { } audit)
                {
                    var weight = bold ? FontWeight.Bold : FontWeight.Regular;
                    var ink = new RectangleF(x + pen[i], quad.TopLeft.Y + glyph.Capital.Top, pen[i + 1] - pen[i], glyph.Capital.Bottom - glyph.Capital.Top);
                    audit.NoteInk(c.ToString(), textSize, atlas.BodyHeightOf(textSize, FontFace.Text, weight), FontFace.Text, weight, ink, colour.MultiplyAlpha(fade));
                }
            }
        }

        private IGlyphSource ResolveGlyphSource(VeldridRenderer renderer, FontAtlas atlas, int? fontAssetIndex, bool bold, StoryboardAssetStore? sbAssets)
        {
            if (fontAssetIndex == null && bold)
                return atlas;
            if (fontAssetIndex is int idx && sbAssets != null && sbAssets.TryGetFont(idx, out StoryboardFontAsset? customFont))
                return new StoryboardGlyphSource(atlas, renderer.TextureManager, customFont, bold, customGlyphLock, customGlyphs, customGlyphTextures);
            return new StoryboardGlyphSource(atlas, renderer.TextureManager, null, bold, customGlyphLock, customGlyphs, customGlyphTextures);
        }

        private FontGlyph GlyphOfStyled(VeldridRenderer renderer, FontAtlas atlas, IGlyphSource source, char character, float size, int? fontAssetIndex, bool bold)
        {
            float pointSize = size * JudgmentIndicator.PointsPerPixel;
            if (fontAssetIndex is int idx && source is StoryboardGlyphSource)
            {
                var key = (idx, bold, character, pointSize);
                lock (customGlyphLock)
                {
                    if (customGlyphs.TryGetValue(key, out var cached))
                        return cached;
                }
            }
            return source.GetPinnedText(character.ToString(), pointSize, bold);
        }

        /// <summary>The rectangle of character <paramref name="index"/> for a line whose character 0 would have its pen at <paramref name="x"/>, with the line's middle at <paramref name="centreY"/>.</summary>
        private static RectangleF Slot(TypingBoxLayout layout, int index, float x, float centreY)
        {
            float left = x + layout.Pen[index];
            float right = x + layout.Pen[index + 1];
            // A space is narrow and has no ink, so its tint and underline are widened about its middle until they can be seen.
            float minimum = layout.Text[index] == ' ' ? layout.TextSize * 0.5f : 0f;
            if (right - left < minimum)
            {
                float middle = (left + right) / 2f;
                left = middle - minimum / 2f;
                right = middle + minimum / 2f;
            }
            float height = layout.TextSize * 1.05f;
            return new RectangleF(left, centreY - height / 2f, right - left, height);
        }

        /// <summary>
        /// The judgment in the top indicator's style, its typing speed small under it when the section has one
        /// (<see cref="TypingProgress.Wpm"/>), stacked above the box: the indicator's usual center is the box's own place. The parts
        /// are the ones <paramref name="parts"/> says to draw, so a hidden word leaves the speed line alone in its place. It lasts as
        /// long as the indicator does and fades the same way.
        /// </summary>
        /// <summary>Resolves the colour of a typing-section judgment word under <paramref name="skinColours"/> and the active scoring mode.</summary>
        internal static Colour4 JudgmentColour(SkinColors skinColours, HitResult result, bool officialJudgmentColours) =>
            DefaultColours.TypingJudgmentColour(skinColours, result, officialJudgmentColours);

        private void DrawJudgment(UiPainter p, UiSkin skin, SkinColors skinColours, bool officialJudgmentColours, TypingProgress progress, TypingPopupParts parts, float boxTop, float width, double timeMs, double playbackRate, bool officialRt = false)
        {
            if (progress.Result is not { } result) return;
            double elapsed = JudgmentIndicator.ElapsedRealMs(timeMs, progress.JudgedAtMs, playbackRate);
            float alpha = JudgmentIndicator.Alpha(elapsed);
            if (alpha <= 0f) return;

            float x = width / 2f;
            float speedY = boxTop - GapToBox - SpeedSize * 0.5f;
            float wordSize = JudgmentIndicator.SizePx(result);
            float wordY = (progress.Wpm != null ? speedY - SpeedSize * 0.5f - 12f : boxTop - GapToBox) - wordSize * 0.35f;
            HitResult effectiveResult = officialRt ? OfficialRtRules.NormalizeResult(result) : result;
            var colour = JudgmentColour(skinColours, effectiveResult, officialJudgmentColours || officialRt);
            string word = JudgmentIndicator.Text(effectiveResult, officialRt);
            var face = skin.Type.TitleFace;

            // A word or speed seen for the first time is rasterized by a worker when the frame has no time left for it.
            using var priority = p.WithTextPriority(TextPriority.Budgeted);
            if (parts.Word && word.Length > 0)
            {
                p.TextMiddle(word, x, wordY + 2f, wordSize, new Colour4(0f, 0f, 0f, 0.22f * alpha), face, FontWeight.Bold, TextAlign.Centre);
                p.TextMiddle(word, x, wordY + 1f, wordSize, new Colour4(0f, 0f, 0f, 0.38f * alpha), face, FontWeight.Bold, TextAlign.Centre);
                p.TextMiddle(word, x, wordY, wordSize, colour.MultiplyAlpha(alpha), face, FontWeight.Bold, TextAlign.Centre);
            }
            if (parts.Speed && progress.Wpm is int speed)
            {
                // The judgment's shadow and a white that holds on the dimmed backdrop in both themes.
                string line = Texts.Play.TypingSpeed(speed);
                p.TextMiddle(line, x, speedY + 1f, SpeedSize, new Colour4(0f, 0f, 0f, 0.38f * alpha), FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
                p.TextMiddle(line, x, speedY, SpeedSize, Colour4.White.MultiplyAlpha(0.92f * alpha), FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
            }
        }

        private sealed class StoryboardGlyphSource : IGlyphSource
        {
            private readonly FontAtlas defaultAtlas;
            private readonly TextureManager textureManager;
            private readonly StoryboardFontAsset? customFont;
            private readonly bool bold;
            private readonly object cacheLock;
            private readonly Dictionary<(int FontAssetIndex, bool Bold, char Character, float Size), FontGlyph> cache;
            private readonly List<Texture2D> ownedTextures;

            public StoryboardGlyphSource(
                FontAtlas defaultAtlas,
                TextureManager textureManager,
                StoryboardFontAsset? customFont,
                bool bold,
                object cacheLock,
                Dictionary<(int FontAssetIndex, bool Bold, char Character, float Size), FontGlyph> cache,
                List<Texture2D> ownedTextures)
            {
                this.defaultAtlas = defaultAtlas;
                this.textureManager = textureManager;
                this.customFont = customFont;
                this.bold = bold;
                this.cacheLock = cacheLock;
                this.cache = cache;
                this.ownedTextures = ownedTextures;
            }

            public int PinnedGeneration => defaultAtlas.PinnedGeneration;

            public FontGlyph GetOrCreateText(string text, float fontSize = 20f, bool isBold = false) =>
                GetPinnedText(text, fontSize, isBold);

            public FontGlyph GetPinnedText(string text, float fontSize, bool isBold)
            {
                if (customFont == null)
                    return defaultAtlas.GetPinnedText(text, fontSize, bold);

                text = string.IsNullOrEmpty(text) ? " " : TextSanitiser.Sanitise(text);
                if (text.Length == 0) text = " ";

                char ch = text[0];
                var key = (customFont.AssetIndex, bold, ch, fontSize);
                lock (cacheLock)
                {
                    if (cache.TryGetValue(key, out var cached))
                        return cached;
                }

                var options = CreateOptions(customFont, fontSize, bold);
                FontRectangle rect = TextMeasurer.MeasureBounds(text, options);
                FontRectangle capital = TextMeasurer.MeasureBounds("H", options);
                int width = TextRasteriser.ClampTextureDimension(rect.Right + 4, minimum: 8);
                int height = TextRasteriser.ClampTextureDimension(rect.Bottom + 4, minimum: 8);

                using var image = new Image<Rgba32>(width, height);
                image.Mutate(ctx => ctx.DrawText(options, text, Color.White));
                Texture2D texture = textureManager.CreateFromImage(image);

                var glyph = new FontGlyph
                {
                    Texture = texture,
                    Width = width,
                    Height = height,
                    Ink = new InkBox(rect.Left, rect.Top, rect.Right, rect.Bottom),
                    Capital = (capital.Top, capital.Bottom)
                };

                lock (cacheLock)
                {
                    if (cache.TryGetValue(key, out var existing))
                    {
                        textureManager.Release(texture);
                        return existing;
                    }
                    ownedTextures.Add(texture);
                    cache[key] = glyph;
                    return glyph;
                }
            }

            public float[] CharacterAdvances(string text, float fontSize, bool isBold)
            {
                if (customFont == null)
                    return defaultAtlas.CharacterAdvances(text, fontSize, bold);

                var advances = new float[text.Length];
                if (text.Length == 0) return advances;

                string sanitised = TextSanitiser.SanitiseWithMap(text, TextSanitiser.MaxCharacterAdvancesLength, out int[]? indexMap);
                if (sanitised.Length == 0) return advances;

                if (TextMeasurer.TryMeasureCharacterAdvances(sanitised, CreateOptions(customFont, fontSize, bold), out var measured))
                {
                    foreach (var g in measured)
                    {
                        if (g.StringIndex < 0 || g.StringIndex >= sanitised.Length) continue;
                        int target = indexMap != null ? indexMap[g.StringIndex] : g.StringIndex;
                        if (target >= 0 && target < advances.Length)
                            advances[target] += g.Bounds.Width;
                    }
                }
                return advances;
            }

            private static RichTextOptions CreateOptions(StoryboardFontAsset fontAsset, float fontSize, bool isBold) =>
                new(fontAsset.CreateFont(Math.Max(1f, fontSize), isBold))
                {
                    Origin = new PointF(2, 2),
                    Dpi = 96,
                    KerningMode = KerningMode.Standard,
                    FallbackFontFamilies = fontAsset.Fallbacks
                };
        }
    }
}
