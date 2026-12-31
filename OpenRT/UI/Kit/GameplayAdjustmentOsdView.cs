using System;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Storage;
using OpenRT.UI.Screens;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// Pure geometry for the unified gameplay adjustment OSD on the 1080p-scaled full-window canvas
    /// (<see cref="VolumeControlLayout.CanvasScale"/>). Places a compact centered card in the upper-center band
    /// clear of RhythmTyper's typing box, judgments, and keyboard as well as Mania's judgments and hit line; when
    /// a high upscroll hit line would enter that band, flips cleanly to the lower-center band.
    /// </summary>
    public static class GameplayAdjustmentOsdLayout
    {
        public const float TopMargin = 20f;
        public const float BottomMargin = 36f;
        public const float EdgeMargin = 16f;
        public const float MinCardWidth = 228f;
        public const float MaxCardWidth = 380f;
        public const float HorizontalPadding = 26f;
        public const float CompactCardHeight = 78f;
        public const float DetailedCardHeight = 98f;
        public const float ReceptorClearance = 16f;

        public const float AccentBarTop = 8f;
        public const float AccentBarHeight = 3f;
        public const float TitleCentreY = 25f;
        public const float ValueCentreY = 54f;
        public const float SublineCentreY = 80f;

        public const float TitleSize = 15f;
        public const float ValueSize = 28f;
        public const float SublineSize = 14f;

        /// <summary>
        /// Computes the card rectangle on a canvas of <paramref name="canvasWidth"/> by <paramref name="canvasHeight"/>.
        /// When <paramref name="avoidTopReceptorCanvas"/> indicates an upscroll hit line intruding on the upper band,
        /// places the card at the lower-center band instead.
        /// </summary>
        public static RectangleF CardRect(
            float canvasWidth,
            float canvasHeight,
            float contentWidth,
            bool hasSubline,
            float slideOffset = 0f,
            float? avoidTopReceptorCanvas = null)
        {
            float maxW = Math.Max(120f, Math.Min(MaxCardWidth, canvasWidth - EdgeMargin * 2f));
            float minW = Math.Min(MinCardWidth, maxW);
            float width = Math.Clamp(contentWidth + HorizontalPadding * 2f, minW, maxW);
            float height = hasSubline ? DetailedCardHeight : CompactCardHeight;

            bool placeAtBottom = avoidTopReceptorCanvas is float receptorTop
                && float.IsFinite(receptorTop)
                && receptorTop < TopMargin + height + ReceptorClearance;

            float y = placeAtBottom
                ? Math.Max(TopMargin, canvasHeight - BottomMargin - height) - slideOffset
                : TopMargin + slideOffset;
            float x = (canvasWidth - width) * 0.5f;
            return new RectangleF(x, y, width, height);
        }
    }

    /// <summary>
    /// Renders the unified live gameplay adjustment OSD (scroll speed, approach time, and local beatmap audio offset)
    /// using the active UI kit skin so it matches both dark and light themes.
    /// </summary>
    public static class GameplayAdjustmentOsdView
    {
        /// <summary>Localized setting title for <paramref name="kind"/>.</summary>
        public static string TitleOf(GameplayAdjustmentKind kind) => kind switch
        {
            GameplayAdjustmentKind.ScrollSpeed => Texts.Play.OsdScrollSpeed(),
            GameplayAdjustmentKind.ApproachTime => Texts.Play.OsdApproachTime(),
            GameplayAdjustmentKind.LocalOffset => Texts.Play.OsdLocalOffset(),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "ERR_GAMEPLAY_OSD_UNKNOWN_KIND")
        };

        /// <summary>Localized formatted value for <paramref name="snapshot"/>.</summary>
        public static string ValueOf(GameplayAdjustmentSnapshot snapshot) => snapshot.Kind switch
        {
            GameplayAdjustmentKind.ScrollSpeed => SettingsLabels.PixelsPerSecond(snapshot.Value),
            GameplayAdjustmentKind.ApproachTime => SettingsLabels.Milliseconds(snapshot.Value),
            GameplayAdjustmentKind.LocalOffset => ChartStateStore.FormatSignedMilliseconds((int)Math.Round(snapshot.Value)),
            _ => throw new ArgumentOutOfRangeException(nameof(snapshot), snapshot.Kind, "ERR_GAMEPLAY_OSD_UNKNOWN_KIND")
        };

        /// <summary>Optional localized subline for <paramref name="snapshot"/>, or null when a compact two-line pill is shown.</summary>
        public static string? SublineOf(GameplayAdjustmentSnapshot snapshot) => snapshot.Notice switch
        {
            GameplayAdjustmentNotice.AppliesNextPlay => Texts.Play.OsdAppliesNextPlay(),
            GameplayAdjustmentNotice.PauseToAdjust => Texts.Play.OsdPauseToAdjust(),
            _ => snapshot.Kind == GameplayAdjustmentKind.LocalOffset && snapshot.SecondaryOffsetMs is int total
                ? Texts.Play.OsdTotalOffset(ChartStateStore.FormatSignedMilliseconds(total))
                : null
        };

        /// <summary>
        /// Draws the OSD card onto <paramref name="p"/> (virtual 1080p-scaled canvas active, caller sets renderer opacity)
        /// and returns the drawn card rectangle in canvas units.
        /// </summary>
        public static RectangleF Draw(
            UiPainter p,
            float canvasWidth,
            float canvasHeight,
            GameplayAdjustmentSnapshot snapshot,
            float? avoidTopReceptorCanvas = null)
        {
            string title = TitleOf(snapshot.Kind);
            string value = ValueOf(snapshot);
            string? subline = SublineOf(snapshot);

            float titleW = p.Measure(title, GameplayAdjustmentOsdLayout.TitleSize, FontFace.Text, FontWeight.SemiBold);
            float valueW = p.Measure(value, GameplayAdjustmentOsdLayout.ValueSize, p.Skin.Type.NumberFace, FontWeight.Bold, tabular: true);
            float sublineW = subline != null
                ? p.Measure(subline, GameplayAdjustmentOsdLayout.SublineSize, FontFace.Text, FontWeight.Medium)
                : 0f;
            float contentWidth = Math.Max(titleW, Math.Max(valueW, sublineW));

            var card = GameplayAdjustmentOsdLayout.CardRect(
                canvasWidth,
                canvasHeight,
                contentWidth,
                hasSubline: subline != null,
                slideOffset: snapshot.SlideOffset,
                avoidTopReceptorCanvas: avoidTopReceptorCanvas);

            var c = p.Skin.Colours;
            var face = p.PanelFace(raised: true).Fill;
            var accent = c.AccentOn(face);

            p.Panel(card, raised: true);

            float barW = Math.Clamp(card.Width * 0.34f, 64f, 112f);
            p.Fill(
                new RectangleF(card.X + (card.Width - barW) * 0.5f, card.Y + GameplayAdjustmentOsdLayout.AccentBarTop, barW, GameplayAdjustmentOsdLayout.AccentBarHeight),
                accent,
                GameplayAdjustmentOsdLayout.AccentBarHeight * 0.5f);

            float centreX = card.X + card.Width * 0.5f;
            p.TextMiddle(
                title,
                centreX,
                card.Y + GameplayAdjustmentOsdLayout.TitleCentreY,
                GameplayAdjustmentOsdLayout.TitleSize,
                c.Muted,
                FontFace.Text,
                FontWeight.SemiBold,
                TextAlign.Centre);

            p.TextMiddle(
                value,
                centreX,
                card.Y + GameplayAdjustmentOsdLayout.ValueCentreY,
                GameplayAdjustmentOsdLayout.ValueSize,
                c.Text,
                p.Skin.Type.NumberFace,
                FontWeight.Bold,
                TextAlign.Centre,
                tabular: true);

            if (subline != null)
            {
                Colour4 sublineColour = snapshot.Notice != GameplayAdjustmentNotice.None
                    ? c.AccentOn(face, UiContrastCheck.NormalText)
                    : c.Muted;
                p.TextMiddle(
                    subline,
                    centreX,
                    card.Y + GameplayAdjustmentOsdLayout.SublineCentreY,
                    GameplayAdjustmentOsdLayout.SublineSize,
                    sublineColour,
                    FontFace.Text,
                    FontWeight.Medium,
                    TextAlign.Centre);
            }

            return card;
        }
    }
}
