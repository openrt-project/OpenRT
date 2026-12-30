using System;
using System.Collections.Generic;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Skinning;

namespace OpenRT.Gameplay.Drawables
{
    /// <summary>One hittable judgment band on a proportional timing window bar.</summary>
    public readonly record struct TimingWindowBand(
        int TierIndex,
        string Name,
        double EarlyMs,
        double LateMs,
        Colour4 Color);

    /// <summary>Projected pixel rectangle for a single <see cref="TimingWindowBand"/> inside a bar area.</summary>
    public readonly record struct TimingWindowBandRect(
        TimingWindowBand Band,
        RectangleF Rect);

    /// <summary>
    /// Shared proportional timing-window and UR-bar geometry and renderer used by live gameplay
    /// (<see cref="URBarDrawable"/>), the Ruleset Manager, Ruleset Compare, and the Ruleset Editor.
    /// </summary>
    public static class TimingWindowBarRenderer
    {
        /// <summary>Default shared millisecond half-axis for cross-ruleset previews (±188 ms).</summary>
        public const double DefaultSharedAxisMs = 188.0;

        /// <summary>Default headroom multiplier applied to the widest band in live gameplay.</summary>
        public const double GameplayAxisHeadroomFactor = 1.25;

        /// <summary>Minimum allowed half-axis in milliseconds to guard against zero division.</summary>
        public const double MinAxisMs = 1.0;

        private static readonly Colour4 DefaultBackground = new(0.08f, 0.08f, 0.14f, 0.85f);
        private static readonly Colour4 DefaultCenterLine = new(1.0f, 1.0f, 1.0f, 0.95f);

        private static readonly Colour4[] DefaultTierPalette =
        {
            Colour4.FromHex(DefaultColours.Marvelous),
            Colour4.FromHex(DefaultColours.Perfect),
            Colour4.FromHex(DefaultColours.Great),
            Colour4.FromHex(DefaultColours.Good),
            Colour4.FromHex(DefaultColours.Bad),
            Colour4.FromHex(DefaultColours.Miss)
        };

        /// <summary>
        /// Builds ordered hittable timing bands from <paramref name="definition"/> (innermost tier first).
        /// Supports arbitrary tier counts and asymmetric early/late millisecond bounds.
        /// </summary>
        /// <param name="tierColours">Colours that replace the definition's own, by tier; its own when null.</param>
        public static IReadOnlyList<TimingWindowBand> BuildBands(
            CustomRulesetDefinition? definition,
            double chartOd = 8.0,
            IReadOnlyList<Colour4>? tierColours = null)
        {
            if (definition?.Judgements == null || definition.Judgements.Count == 0)
                return Array.Empty<TimingWindowBand>();

            var bands = new List<TimingWindowBand>(definition.Judgements.Count);
            for (int i = 0; i < definition.Judgements.Count; i++)
            {
                var tier = definition.Judgements[i];
                if (tier?.TimingWindow is not TimingWindowBounds w) continue;
                if (!double.IsFinite(w.EarlyMs) || !double.IsFinite(w.LateMs)) continue;

                double early = Math.Clamp(w.EarlyMs, TimingWindowBounds.MinMs, 0.0);
                double late = Math.Clamp(w.LateMs, 0.0, TimingWindowBounds.MaxMs);
                string name = string.IsNullOrWhiteSpace(tier.Name) ? Texts.Rulesets.TierUnnamed(i + 1) : tier.Name;
                Colour4 color = tierColours != null
                    ? tierColours[Math.Min(i, tierColours.Count - 1)]
                    : ParseColor(tier.ColorHex, DefaultTierColor(i));
                bands.Add(new TimingWindowBand(i, name, early, late, color));
            }

            if (bands.Count == 0 && double.IsFinite(chartOd))
                return Array.Empty<TimingWindowBand>();

            return bands;
        }

        /// <summary>Builds ordered symmetric timing bands from a live <see cref="ScoreProcessor"/>.</summary>
        /// <param name="tierColours">The six judgment colours, Marvelous first; the default colours when null.</param>
        public static IReadOnlyList<TimingWindowBand> BuildBands(ScoreProcessor? scoreProcessor, IReadOnlyList<Colour4>? tierColours = null)
        {
            if (scoreProcessor == null)
                return Array.Empty<TimingWindowBand>();

            var colours = tierColours ?? DefaultTierPalette;
            if (scoreProcessor.ActiveOfficialRtMode)
            {
                return new List<TimingWindowBand>(3)
                {
                    MakeSymmetricBand(0, "Perfect", scoreProcessor.WindowPerfect, colours[1]),
                    MakeSymmetricBand(1, "Good", scoreProcessor.WindowGood, colours[3]),
                    MakeSymmetricBand(2, "OK", scoreProcessor.WindowBad, colours[4])
                };
            }

            var bands = new List<TimingWindowBand>(6)
            {
                MakeSymmetricBand(0, "Marvelous", scoreProcessor.WindowMarvelous, colours[0]),
                MakeSymmetricBand(1, "Perfect", scoreProcessor.WindowPerfect, colours[1]),
                MakeSymmetricBand(2, "Great", scoreProcessor.WindowGreat, colours[2]),
                MakeSymmetricBand(3, "Good", scoreProcessor.WindowGood, colours[3]),
                MakeSymmetricBand(4, "Bad", scoreProcessor.WindowBad, colours[4])
            };

            if (double.IsFinite(scoreProcessor.WindowMiss)
                && double.IsFinite(scoreProcessor.WindowBad)
                && scoreProcessor.WindowMiss > scoreProcessor.WindowBad + 1e-6)
            {
                bands.Add(MakeSymmetricBand(5, "Miss", scoreProcessor.WindowMiss, colours[5]));
            }

            return bands;
        }

        /// <summary>Returns the largest absolute millisecond bound across <paramref name="bands"/>.</summary>
        public static double ComputeMaxWindowMs(IReadOnlyList<TimingWindowBand>? bands)
        {
            if (bands == null || bands.Count == 0)
                return 0.0;

            double maxMs = 0.0;
            for (int i = 0; i < bands.Count; i++)
            {
                double e = Math.Abs(bands[i].EarlyMs);
                double l = Math.Abs(bands[i].LateMs);
                if (double.IsFinite(e) && e > maxMs) maxMs = e;
                if (double.IsFinite(l) && l > maxMs) maxMs = l;
            }
            return maxMs;
        }

        /// <summary>Returns a shared half-axis at least <paramref name="minAxisMs"/> wide enough for all bands.</summary>
        public static double ComputeAxisMaxMs(
            IReadOnlyList<TimingWindowBand>? bands,
            double minAxisMs = DefaultSharedAxisMs)
        {
            double floor = double.IsFinite(minAxisMs) && minAxisMs >= MinAxisMs ? minAxisMs : DefaultSharedAxisMs;
            double maxMs = ComputeMaxWindowMs(bands);
            return Math.Max(floor, maxMs);
        }

        /// <summary>
        /// Returns the half-axis fitted to the widest band in <paramref name="bands"/> (at least <see cref="MinAxisMs"/>)
        /// so the outermost band fills 100% of a fixed-width inner track while inner bands show relative proportions.
        /// </summary>
        public static double ComputeProportionalAxisMs(IReadOnlyList<TimingWindowBand>? bands) =>
            Math.Max(MinAxisMs, ComputeMaxWindowMs(bands));

        /// <summary>Computes the crisp rounded-rectangle corner radius (in pixels) for a bar container.</summary>
        public static float ComputeCornerRadius(RectangleF barRect, float scale = 1f)
        {
            if (barRect.Width <= 0f || barRect.Height <= 0f)
                return 0f;

            float safeScale = float.IsFinite(scale) && scale > 0f ? scale : 1f;
            float maxCorner = MathF.Min(barRect.Width, barRect.Height) * 0.25f;
            return Math.Clamp(4f * safeScale, 1f, MathF.Max(1f, maxCorner));
        }

        /// <summary>
        /// Computes the inner track rectangle strictly inside <paramref name="barRect"/> with horizontal inset at least
        /// the container corner radius by default so square timing bands never overflow rounded corners.
        /// </summary>
        public static RectangleF ComputeInnerTrack(
            RectangleF barRect,
            float scale = 1f,
            float? horizontalInset = null,
            float? verticalInset = null)
        {
            if (barRect.Width <= 0f || barRect.Height <= 0f)
                return new RectangleF(barRect.X, barRect.Y, 0f, 0f);

            float safeScale = float.IsFinite(scale) && scale > 0f ? scale : 1f;
            float defaultHInset = ComputeCornerRadius(barRect, safeScale);
            float defaultVInset = 2f * safeScale;

            float rawH = horizontalInset is float h && float.IsFinite(h) ? h : defaultHInset;
            float rawV = verticalInset is float v && float.IsFinite(v) ? v : defaultVInset;

            float clampedH = Math.Clamp(rawH, 0f, MathF.Max(0f, barRect.Width * 0.45f));
            float clampedV = Math.Clamp(rawV, 0f, MathF.Max(0f, barRect.Height * 0.45f));

            float innerW = MathF.Max(0f, barRect.Width - clampedH * 2f);
            float innerH = MathF.Max(0f, barRect.Height - clampedV * 2f);
            return new RectangleF(barRect.X + clampedH, barRect.Y + clampedV, innerW, innerH);
        }

        /// <summary>Projects a signed millisecond offset onto an X coordinate clamped within <paramref name="innerTrack"/>.</summary>
        public static float ProjectOffsetX(RectangleF innerTrack, double offsetMs, double axisMaxMs)
        {
            double safeAxis = double.IsFinite(axisMaxMs) && axisMaxMs >= MinAxisMs ? axisMaxMs : MinAxisMs;
            double clampedMs = double.IsFinite(offsetMs) ? Math.Clamp(offsetMs, -safeAxis, safeAxis) : 0.0;
            float halfW = innerTrack.Width * 0.5f;
            float centreX = innerTrack.X + halfW;
            return Math.Clamp(centreX + (float)(clampedMs / safeAxis) * halfW, innerTrack.X, innerTrack.Right);
        }

        /// <summary>
        /// Projects each band in <paramref name="bands"/> onto proportional pixel rectangles strictly contained inside
        /// <see cref="ComputeInnerTrack"/> across <c>[-axisMaxMs, +axisMaxMs]</c>, ordered outermost first for painting.
        /// </summary>
        public static IReadOnlyList<TimingWindowBandRect> ComputeBandRects(
            RectangleF barRect,
            IReadOnlyList<TimingWindowBand>? bands,
            double axisMaxMs,
            float scale = 1f,
            float? verticalInset = null,
            float? horizontalInset = null)
        {
            if (bands == null || bands.Count == 0 || barRect.Width <= 0f || barRect.Height <= 0f)
                return Array.Empty<TimingWindowBandRect>();

            var inner = ComputeInnerTrack(barRect, scale, horizontalInset, verticalInset);
            if (inner.Width <= 0f || inner.Height <= 0f)
                return Array.Empty<TimingWindowBandRect>();

            double safeAxis = double.IsFinite(axisMaxMs) && axisMaxMs >= MinAxisMs
                ? axisMaxMs
                : ComputeProportionalAxisMs(bands);

            var rects = new List<TimingWindowBandRect>(bands.Count);
            for (int i = bands.Count - 1; i >= 0; i--)
            {
                var band = bands[i];
                double early = Math.Clamp(band.EarlyMs, -safeAxis, 0.0);
                double late = Math.Clamp(band.LateMs, 0.0, safeAxis);
                float left = ProjectOffsetX(inner, early, safeAxis);
                float right = ProjectOffsetX(inner, late, safeAxis);
                float width = MathF.Max(0f, MathF.Min(right - left, inner.Right - left));
                if (width > 0f && left + width > inner.Right)
                    width = MathF.Max(0f, MathF.BitDecrement(width));
                rects.Add(new TimingWindowBandRect(band, new RectangleF(left, inner.Y, width, inner.Height)));
            }
            return rects;
        }

        /// <summary>
        /// Draws the proportional timing-window bar (background, nested colored bands, and optional center line)
        /// using <see cref="ComputeBandRects"/> so live gameplay and UI previews share identical math.
        /// </summary>
        public static void DrawBar(
            VeldridRenderer renderer,
            RectangleF barRect,
            IReadOnlyList<TimingWindowBand> bands,
            double axisMaxMs,
            float alpha = 1f,
            float scale = 1f,
            bool drawCenterLine = true,
            Colour4? backgroundColor = null,
            Colour4? centerLineColor = null)
        {
            ArgumentNullException.ThrowIfNull(renderer);
            if (alpha <= 0f || scale <= 0f || barRect.Width <= 0f || barRect.Height <= 0f)
                return;

            float clampedAlpha = Math.Clamp(alpha, 0f, 1f);
            float safeScale = float.IsFinite(scale) && scale > 0f ? scale : 1f;

            // Bar track background as a pixel-accurate rounded rectangle (never a normalized-UV pill).
            float cornerRadius = ComputeCornerRadius(barRect, safeScale);
            Colour4 bg = (backgroundColor ?? DefaultBackground).MultiplyAlpha(clampedAlpha);
            Quad bgQuad = Quad.FromRectangle(barRect.X, barRect.Y, barRect.Width, barRect.Height);
            renderer.DrawRoundedRectangle(bgQuad, bg, cornerRadius);

            // Proportional timing bands (outermost to innermost), strictly contained within the inner track.
            var inner = ComputeInnerTrack(barRect, safeScale);
            var rects = ComputeBandRects(barRect, bands, axisMaxMs, scale: safeScale);
            for (int i = 0; i < rects.Count; i++)
            {
                var r = rects[i].Rect;
                if (r.Width < 0.5f || r.Height <= 0f) continue;
                Quad bandQuad = Quad.FromRectangle(r.X, r.Y, r.Width, r.Height);
                renderer.DrawQuad(bandQuad, rects[i].Band.Color.MultiplyAlpha(clampedAlpha));
            }

            if (drawCenterLine)
            {
                float centreX = inner.X + inner.Width * 0.5f;
                float lineW = MathF.Max(1.5f, 2f * safeScale);
                float overhang = 2f * safeScale;
                Quad centerQuad = Quad.FromRectangle(centreX - lineW * 0.5f, barRect.Y - overhang, lineW, barRect.Height + overhang * 2f);
                renderer.DrawQuad(centerQuad, (centerLineColor ?? DefaultCenterLine).MultiplyAlpha(clampedAlpha));
            }
        }

        private static TimingWindowBand MakeSymmetricBand(int tierIndex, string name, double halfWidthMs, Colour4 colour)
        {
            double clamped = double.IsFinite(halfWidthMs) && halfWidthMs > 0.0
                ? Math.Min(halfWidthMs, TimingWindowBounds.MaxMs)
                : 0.0;
            return new TimingWindowBand(tierIndex, name, -clamped, clamped, colour);
        }

        private static Colour4 DefaultTierColor(int index) =>
            DefaultTierPalette[Math.Clamp(index, 0, DefaultTierPalette.Length - 1)];

        private static Colour4 ParseColor(string? hex, Colour4 fallback)
        {
            if (string.IsNullOrWhiteSpace(hex))
                return fallback;
            try
            {
                return Colour4.FromHex(hex.Trim());
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException)
            {
                return fallback;
            }
        }
    }
}
