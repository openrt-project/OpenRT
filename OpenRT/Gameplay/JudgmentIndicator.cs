using System;
using System.Numerics;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Gameplay
{
    /// <summary>
    /// The look and motion of the single judgment indicator at the top of the playfield. Lengths are pixels on the 1080p
    /// canvas that the keyboard also uses; times are real milliseconds since the judgment, so the indicator lasts the same
    /// at every playback rate.
    /// </summary>
    public static class JudgmentIndicator
    {
        /// <summary>How long an indicator stays on screen.</summary>
        public const double LifetimeMs = 800.0;

        /// <summary>The indicator's centre on the 1080p canvas with the default keyboard and no offset: horizontally centred, above the keys.</summary>
        public static readonly Vector2 StagePoint = new(960f, 240f);

        /// <summary>
        /// Points per pixel of em size. The text rasteriser lays text out at 96 dpi, so a size handed to it is in points
        /// and a size in canvas pixels is multiplied by this.
        /// </summary>
        public const float PointsPerPixel = 72f / 96f;

        // Fractions of the lifetime at which the pop-in ends, the settle ends and the fade starts.
        private const double PopEnd = 0.15;
        private const double SettleEnd = 0.25;
        private const double FadeStart = 0.70;

        private const float PopFromScale = 0.8f;
        private const float PopToScale = 1.1f;

        /// <summary>True while <paramref name="elapsedMs"/> falls inside the indicator's lifetime.</summary>
        public static bool IsVisible(double elapsedMs) => elapsedMs >= 0.0 && elapsedMs <= LifetimeMs;

        /// <summary>
        /// Whether the settings hide the text of <paramref name="result"/>, for a note and a typing section alike: a Marvelous is
        /// hidden unless <paramref name="showMarvelous"/>, and Marvelous and Perfect are hidden when <paramref name="hidePerfect"/>
        /// (Rhythm Typer's perfect window spans OpenRT's two best judgments).
        /// </summary>
        public static bool IsHiddenBySettings(HitResult result, bool showMarvelous, bool hidePerfect) =>
            result == HitResult.Marvelous && !showMarvelous
            || result is HitResult.Marvelous or HitResult.Perfect && hidePerfect;

        /// <summary>
        /// The scale at <paramref name="elapsedMs"/>: 0.8 growing to 1.1 over the first 15% of the lifetime, easing back to 1.0
        /// by 25%, then 1.0.
        /// </summary>
        public static float Scale(double elapsedMs)
        {
            double progress = Math.Clamp(elapsedMs / LifetimeMs, 0.0, 1.0);
            if (progress <= PopEnd)
                return PopFromScale + (PopToScale - PopFromScale) * (float)(progress / PopEnd);
            if (progress <= SettleEnd)
                return PopToScale + (1f - PopToScale) * (float)((progress - PopEnd) / (SettleEnd - PopEnd));
            return 1f;
        }

        /// <summary>The opacity at <paramref name="elapsedMs"/>: full until 70% of the lifetime, then linear to nothing.</summary>
        public static float Alpha(double elapsedMs)
        {
            double progress = Math.Clamp(elapsedMs / LifetimeMs, 0.0, 1.0);
            return progress <= FadeStart ? 1f : (float)((1.0 - progress) / (1.0 - FadeStart));
        }

        /// <summary>The text's em size in canvas pixels: the better the judgment, the larger.</summary>
        public static float SizePx(HitResult result) => result switch
        {
            HitResult.Marvelous => 62f,
            HitResult.Perfect => 62f,
            HitResult.Great => 58f,
            HitResult.Good => 54f,
            HitResult.Bad => 52f,
            HitResult.Miss => 50f,
            _ => 0f
        };

        /// <summary>The words an indicator or popup shows for <paramref name="result"/>; empty when there is nothing to show.</summary>
        public static string Text(HitResult result) => result switch
        {
            HitResult.Marvelous => Texts.Play.FirstTierPopup(),
            HitResult.Perfect => Texts.Play.SecondTierPopup(),
            HitResult.Great => Texts.Play.ThirdTierPopup(),
            HitResult.Good => Texts.Play.FourthTierPopup(),
            HitResult.Bad => Texts.Play.FifthTierPopup(),
            HitResult.Miss => Texts.Play.SixthTierPopup(),
            _ => ""
        };

        /// <summary>
        /// The words an indicator or popup shows for <paramref name="result"/>, omitting Marvelous and naming OK under
        /// Official Rhythm Typer rules.
        /// </summary>
        public static string Text(HitResult result, bool officialRt) => officialRt
            ? result switch
            {
                HitResult.Marvelous => "",
                HitResult.Bad => Texts.Play.OfficialOkPopup(),
                _ => Text(result)
            }
            : Text(result);

        /// <summary>
        /// Real milliseconds between a judgment at <paramref name="spawnChartMs"/> and the chart clock at
        /// <paramref name="nowChartMs"/>. Chart time runs <paramref name="playbackRate"/> times faster than real time; a rate
        /// that is not positive counts as 1.
        /// </summary>
        public static double ElapsedRealMs(double nowChartMs, double spawnChartMs, double playbackRate) =>
            (nowChartMs - spawnChartMs) / ValidRate(playbackRate);

        /// <summary>How long an indicator lasts on the chart clock at <paramref name="playbackRate"/>.</summary>
        public static double ChartLifetimeMs(double playbackRate) => LifetimeMs * ValidRate(playbackRate);

        /// <summary>
        /// How far above the keyboard's top edge the indicator sits, in canvas pixels. With the default keyboard (letter
        /// rows only) the top row's edge is at canvas y 450, so 210 puts the indicator at <see cref="StagePoint"/>.Y = 240.
        /// It stays 210 whatever the key size, so the gap does not grow with the keys.
        /// </summary>
        public const float RiseAboveKeyboard = 210f;

        /// <summary>
        /// Canvas pixels added to the middle of the keyboard's keys so the default keyboard's middle (952.875, the keys' bounding
        /// box centre with the default row offsets) lands on the canvas centre, <see cref="StagePoint"/>.X = 960.
        /// </summary>
        public const float SidewaysTrim = 7.125f;

        /// <summary>
        /// Where the indicator's centre sits in a viewport and the canvas scale to draw it at. It hangs from
        /// <paramref name="keyboardTop"/> (the keyboard's top centre in viewport pixels, from its layout) so it follows the
        /// keyboard's offset, key size, spacing, split and extra rows; without a laid-out keyboard it uses the default
        /// keyboard's place on the canvas. <paramref name="offsetX"/> and <paramref name="offsetY"/> are canvas pixels. The 1080p
        /// canvas is scaled uniformly and centred as the keyboard's is, so the indicator keeps its place relative to the keys
        /// at every window size.
        /// </summary>
        public static (Vector2 Centre, float CanvasScale) Placement(Vector2? keyboardTop, float viewportWidth, float viewportHeight, float offsetX = 0f, float offsetY = 0f)
        {
            float scale = Math.Min(viewportWidth / 1920f, viewportHeight / 1080f);
            if (scale <= 0.001f) scale = 1f;
            Vector2 from;
            if (keyboardTop is { } top)
            {
                from = top + new Vector2(SidewaysTrim * scale, -RiseAboveKeyboard * scale);
            }
            else
            {
                float canvasX = (viewportWidth - 1920f * scale) * 0.5f;
                float canvasY = (viewportHeight - 1080f * scale) * 0.5f;
                from = new Vector2(canvasX + StagePoint.X * scale, canvasY + StagePoint.Y * scale);
            }
            return (from + new Vector2(offsetX, offsetY) * scale, scale);
        }

        /// <summary>The size setting as a factor: 100% is 1.</summary>
        public static float SizeFactor(float sizePercent) => sizePercent / 100f;

        /// <summary>
        /// The top indicator's font size in points for <paramref name="result"/> at a size setting of
        /// <paramref name="sizePercent"/> on a canvas scaled by <paramref name="canvasScale"/>.
        /// </summary>
        public static float FontPoints(HitResult result, float sizePercent, float canvasScale) =>
            SizePx(result) * SizeFactor(sizePercent) * canvasScale * PointsPerPixel;

        /// <summary>The per-note popup's font size in points at a size setting of <paramref name="sizePercent"/> (12 at 100%).</summary>
        public static float PopupFontSize(float sizePercent) => 12f * SizeFactor(sizePercent);

        private static double ValidRate(double playbackRate) => playbackRate > 0.0 ? playbackRate : 1.0;
    }
}
