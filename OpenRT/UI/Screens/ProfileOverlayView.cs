using System;
using System.Collections.Generic;
using System.Globalization;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;

namespace OpenRT.UI.Screens
{
    /// <summary>Immutable frame snapshot drawn by <see cref="ProfileOverlayView"/>.</summary>
    public sealed record ProfileOverlayScene(
        ProfilePlayerIdentity Player,
        IReadOnlyList<ProfileModeTab> Tabs,
        int ActiveTabIndex,
        ProfileLoadState LoadState,
        ProfileModeSummary? Summary,
        float Scroll,
        int SelectedPlayIndex);

    /// <summary>Clickable hit regions recorded by <see cref="ProfileOverlayView.Draw"/> in canvas units.</summary>
    public sealed class ProfileOverlayHits
    {
        public RectangleF Sheet { get; set; }
        public RectangleF CloseButton { get; set; }
        public RectangleF RetryButton { get; set; }
        public RectangleF PlaysViewport { get; set; }
        public List<RectangleF> ModeTabs { get; } = new();
        public List<(int PlayIndex, RectangleF Rect)> PlayRows { get; } = new();
        public float MaxScroll { get; set; }
    }

    /// <summary>
    /// Stateless <see cref="UiPainter"/> renderer for the mode-partitioned profile overlay sheet across
    /// <see cref="ProfileLoadState.Idle"/>, <see cref="ProfileLoadState.Loading"/>, <see cref="ProfileLoadState.Success"/>,
    /// and <see cref="ProfileLoadState.Error"/> states in Light and Dark themes.
    /// </summary>
    public static class ProfileOverlayView
    {
        public const float DefaultSheetWidth = 1360f;
        public const float DefaultSheetHeight = 840f;
        public const float PlayRowHeight = 62f;

        private const float SheetPadding = 28f;
        private const float HeaderHeight = 84f;
        private const float FooterHeight = 50f;
        private const float ColumnGap = 20f;
        private const float CardGap = 16f;
        private const float TabHeight = 36f;
        private const float TabGap = 8f;

        /// <summary>Computes the centered modal sheet rectangle for a canvas of <paramref name="width"/> by <paramref name="height"/>.</summary>
        public static RectangleF ComputeSheetRect(float width, float height)
        {
            float sheetW = MathF.Min(DefaultSheetWidth, MathF.Max(320f, width - 80f));
            float sheetH = MathF.Min(DefaultSheetHeight, MathF.Max(320f, height - 80f));
            return new RectangleF(
                MathF.Round((width - sheetW) / 2f),
                MathF.Round((height - sheetH) / 2f),
                sheetW,
                sheetH);
        }

        /// <summary>
        /// Draws the complete profile overlay onto <paramref name="p"/>, records interactive hit boxes in <paramref name="hits"/>,
        /// and returns the clamped Top Plays scroll offset.
        /// </summary>
        public static float Draw(UiPainter p, ProfileOverlayScene scene, float width, float height, ProfileOverlayHits hits, float undimmedLeft = 0f)
        {
            ArgumentNullException.ThrowIfNull(p);
            ArgumentNullException.ThrowIfNull(scene);
            ArgumentNullException.ThrowIfNull(hits);

            // The first `undimmedLeft` units, where the menu rail is, stay undimmed.
            p.Fill(p.ToScreenEdges(new RectangleF(undimmedLeft, 0f, width - undimmedLeft, height)), new Colour4(0f, 0f, 0f, 0.62f));

            var sheet = ComputeSheetRect(width, height);
            hits.Sheet = sheet;
            p.Panel(sheet);

            DrawHeader(p, scene, sheet, hits);

            float headerBottom = sheet.Y + HeaderHeight;
            p.Divider(sheet.X + 24f, headerBottom, sheet.Width - 48f);

            float footerTop = sheet.Bottom - FooterHeight;
            p.Divider(sheet.X + 24f, footerTop, sheet.Width - 48f);
            DrawFooter(p, scene.LoadState, sheet, footerTop);

            var body = new RectangleF(
                sheet.X + SheetPadding,
                headerBottom + 18f,
                sheet.Width - SheetPadding * 2f,
                MathF.Max(0f, footerTop - headerBottom - 36f));

            float settledScroll = scene.LoadState switch
            {
                ProfileLoadState.Success when scene.Summary != null => DrawSuccessBody(p, scene, body, hits),
                ProfileLoadState.Error => DrawErrorBody(p, body, hits),
                _ => DrawLoadingBody(p, body)
            };

            return settledScroll;
        }

        private static void DrawHeader(UiPainter p, ProfileOverlayScene scene, RectangleF sheet, ProfileOverlayHits hits)
        {
            var c = p.Skin.Colours;
            float leftX = sheet.X + SheetPadding;
            float avatarSize = 48f;
            float avatarY = sheet.Y + (HeaderHeight - avatarSize) / 2f;

            string displayName = scene.Player.EffectiveName;
            p.PlayerAvatar(
                new RectangleF(leftX, avatarY, avatarSize, avatarSize),
                displayName,
                scene.Player.AvatarPath,
                scene.Player.AvatarWriteTicks,
                MathF.Min(10f, p.Skin.Shape.Radius));

            float closeW = MathF.Max(92f, MathF.Ceiling(p.Measure("Close", 16f, FontFace.Text, FontWeight.Medium) + 40f));
            var closeRect = new RectangleF(sheet.Right - SheetPadding - closeW, sheet.Y + (HeaderHeight - 38f) / 2f, closeW, 38f);
            p.Button(closeRect, "Close");
            hits.CloseButton = closeRect;

            float nameX = leftX + avatarSize + 14f;
            float tabsRight = closeRect.X - 18f;
            float tabY = sheet.Y + (HeaderHeight - TabHeight) / 2f;
            float tabRadius = p.Skin.Shape.Style == SurfaceStyle.Hairline ? MathF.Min(4f, p.Skin.Shape.Radius) : 8f;

            int tabCount = scene.Tabs.Count;
            var tabWidths = new float[tabCount];
            float totalTabsW = 0f;
            for (int i = 0; i < tabCount; i++)
            {
                float w = MathF.Ceiling(p.Measure(scene.Tabs[i].Label, 15f, FontFace.Text, FontWeight.SemiBold) + 28f);
                tabWidths[i] = w;
                totalTabsW += w + (i > 0 ? TabGap : 0f);
            }

            float minNameWidth = 140f;
            float tabsX = MathF.Max(nameX + minNameWidth + 16f, tabsRight - totalTabsW);
            float cursorX = tabsX;
            for (int i = 0; i < tabCount; i++)
            {
                float w = tabWidths[i];
                if (cursorX + w > tabsRight + 1f && i > 0) break;
                var tabRect = new RectangleF(cursorX, tabY, w, TabHeight);
                bool active = i == scene.ActiveTabIndex;
                if (active)
                {
                    p.Fill(tabRect, c.Accent, tabRadius);
                    p.TextMiddle(scene.Tabs[i].Label, tabRect.X + tabRect.Width / 2f, tabRect.Y + tabRect.Height / 2f, 15f, c.OnAccent, FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
                }
                else
                {
                    p.Fill(tabRect, c.Raised, tabRadius);
                    p.Outline(tabRect, tabRadius, 1f, c.Edge);
                    p.TextMiddle(scene.Tabs[i].Label, tabRect.X + tabRect.Width / 2f, tabRect.Y + tabRect.Height / 2f, 15f, c.Text, FontFace.Text, FontWeight.Medium, TextAlign.Centre);
                }
                hits.ModeTabs.Add(tabRect);
                cursorX += w + TabGap;
            }

            float availNameW = MathF.Max(80f, tabsX - nameX - 16f);
            if (p.FittedGlyph(displayName, availNameW, 22f, FontFace.Text, FontWeight.SemiBold, UiTextRole.Text) is { } nameGlyph)
                p.DrawGlyph(nameGlyph, nameX, avatarY + 2f, UiPainter.TextAnchor.Top, c.Text);
            p.Text("Profile", nameX, avatarY + 28f, 14f, c.Muted, FontFace.Text, FontWeight.Medium);
        }

        private static void DrawFooter(UiPainter p, ProfileLoadState state, RectangleF sheet, float footerTop)
        {
            float cy = footerTop + FooterHeight / 2f;
            float x = sheet.X + SheetPadding;
            x += p.KeyHint(x, cy, "Esc", "Close") + 24f;
            x += p.KeyHint(x, cy, "←→", "Switch mode") + 24f;
            if (state == ProfileLoadState.Error)
                p.KeyHint(x, cy, "R", "Retry");
            else
                p.KeyHint(x, cy, "↑↓", "Scroll plays");
        }

        private static float DrawLoadingBody(UiPainter p, RectangleF body)
        {
            float leftW = MathF.Round(body.Width * 0.34f);
            float ratingH = body.Height >= 560f ? 156f : 138f;
            var ratingCard = new RectangleF(body.X, body.Y, leftW, ratingH);
            var skillCard = new RectangleF(body.X, ratingCard.Bottom + CardGap, leftW, MathF.Max(0f, body.Bottom - ratingCard.Bottom - CardGap));
            float rightX = body.X + leftW + ColumnGap;
            var playsCard = new RectangleF(rightX, body.Y, MathF.Max(0f, body.Right - rightX), body.Height);

            p.Panel(ratingCard, raised: true);
            p.Skeleton(new RectangleF(ratingCard.X + 20f, ratingCard.Y + 18f, 128f, 16f));
            p.Skeleton(new RectangleF(ratingCard.X + 20f, ratingCard.Y + 46f, 168f, 34f));
            p.Skeleton(new RectangleF(ratingCard.X + 20f, ratingCard.Bottom - 36f, ratingCard.Width - 40f, 18f));

            p.Panel(skillCard, raised: true);
            p.Skeleton(new RectangleF(skillCard.X + 20f, skillCard.Y + 18f, 96f, 16f));
            int skillRows = Math.Clamp((int)MathF.Floor((skillCard.Height - 64f) / 42f), 3, 7);
            for (int i = 0; i < skillRows; i++)
            {
                float sy = skillCard.Y + 50f + i * 42f;
                p.Skeleton(new RectangleF(skillCard.X + 20f, sy, skillCard.Width - 40f, 24f));
            }

            p.Panel(playsCard, raised: true);
            p.Skeleton(new RectangleF(playsCard.X + 20f, playsCard.Y + 18f, 112f, 16f));
            int playRows = Math.Clamp((int)MathF.Floor((playsCard.Height - 64f) / PlayRowHeight), 3, 8);
            for (int i = 0; i < playRows; i++)
            {
                float ry = playsCard.Y + 50f + i * PlayRowHeight;
                p.Skeleton(new RectangleF(playsCard.X + 20f, ry, playsCard.Width - 40f, PlayRowHeight - 8f));
            }
            return 0f;
        }

        private static float DrawErrorBody(UiPainter p, RectangleF body, ProfileOverlayHits hits)
        {
            var c = p.Skin.Colours;
            float cardW = MathF.Min(540f, body.Width);
            float cardH = MathF.Min(216f, body.Height);
            var card = new RectangleF(
                MathF.Round(body.X + (body.Width - cardW) / 2f),
                MathF.Round(body.Y + (body.Height - cardH) / 2f),
                cardW,
                cardH);

            p.Panel(card, raised: true);
            float cx = card.X + card.Width / 2f;
            p.Text("Could not load profile summary.", cx, card.Y + 42f, 22f, c.Text, FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
            p.Text("Please try again in a moment.", cx, card.Y + 78f, 16f, c.Muted, FontFace.Text, FontWeight.Regular, TextAlign.Centre);

            float retryW = MathF.Max(136f, MathF.Ceiling(p.Measure("Retry", 16f, FontFace.Text, FontWeight.SemiBold) + 48f));
            var retryRect = new RectangleF(MathF.Round(cx - retryW / 2f), card.Bottom - 66f, retryW, 42f);
            p.Button(retryRect, "Retry", primary: true);
            hits.RetryButton = retryRect;
            return 0f;
        }

        private static float DrawSuccessBody(UiPainter p, ProfileOverlayScene scene, RectangleF body, ProfileOverlayHits hits)
        {
            var summary = scene.Summary!;
            float leftW = MathF.Round(body.Width * 0.34f);
            float ratingH = body.Height >= 560f ? 156f : 138f;
            var ratingCard = new RectangleF(body.X, body.Y, leftW, ratingH);
            var skillCard = new RectangleF(body.X, ratingCard.Bottom + CardGap, leftW, MathF.Max(0f, body.Bottom - ratingCard.Bottom - CardGap));
            float rightX = body.X + leftW + ColumnGap;
            var playsCard = new RectangleF(rightX, body.Y, MathF.Max(0f, body.Right - rightX), body.Height);

            DrawOverallRatingCard(p, summary, ratingCard);
            DrawSkillsetsCard(p, summary, skillCard);
            return DrawTopPlaysCard(p, scene, summary, playsCard, hits);
        }

        private static void DrawOverallRatingCard(UiPainter p, ProfileModeSummary summary, RectangleF card)
        {
            var c = p.Skin.Colours;
            p.Panel(card, raised: true);
            float innerX = card.X + 20f;
            float innerRight = card.Right - 20f;
            float innerW = MathF.Max(0f, innerRight - innerX);

            p.Label("Overall Rating", innerX, card.Y + 14f);

            float modeChipW = p.Measure(summary.ModeLabel, 14f, FontFace.Text, FontWeight.SemiBold) + 26f * 0.9f;
            p.Chip(summary.ModeLabel, innerRight - modeChipW, card.Y + 10f, 26f, c.Text, c.Surface);

            float ratingY = card.Y + (card.Height >= 150f ? 42f : 38f);
            if (summary.HasOverallRating)
                p.Number(summary.FormattedOverallRating, innerX, ratingY, 34f, c.Text, FontWeight.Bold);
            else
                p.Text("Unrated", innerX, ratingY + 2f, 30f, c.Muted, FontFace.Display, FontWeight.SemiBold);

            float statsY = card.Bottom - 46f;
            float colW = innerW / 3f;
            string playsText = summary.TotalPlays.ToString("N0", CultureInfo.InvariantCulture);
            string avgText = summary.AverageAccuracy is double avg
                ? $"{avg.ToString("0.00", CultureInfo.InvariantCulture)}%"
                : "--";
            string bestText = summary.BestAccuracy is double best
                ? $"{best.ToString("0.00", CultureInfo.InvariantCulture)}%"
                : "--";

            DrawStatCell(p, innerX, statsY, "Plays", playsText);
            DrawStatCell(p, innerX + colW, statsY, "Avg Acc", avgText);
            DrawStatCell(p, innerX + colW * 2f, statsY, "Best Acc", bestText);
        }

        private static void DrawStatCell(UiPainter p, float x, float y, string label, string value)
        {
            var c = p.Skin.Colours;
            p.Text(label, x, y, 14f, c.Muted, FontFace.Text, FontWeight.Medium);
            p.Number(value, x, y + 18f, 16f, c.Text, FontWeight.SemiBold);
        }

        private static void DrawSkillsetsCard(UiPainter p, ProfileModeSummary summary, RectangleF card)
        {
            var c = p.Skin.Colours;
            p.Panel(card, raised: true);
            float innerX = card.X + 20f;
            float innerRight = card.Right - 20f;
            float innerW = MathF.Max(0f, innerRight - innerX);

            p.Label("Skillsets", innerX, card.Y + 16f);

            float contentTop = card.Y + 46f;
            float contentBottom = card.Bottom - 16f;
            float availH = MathF.Max(0f, contentBottom - contentTop);

            if (!summary.HasPlays)
            {
                p.Text("Finish a chart to see your skillsets.", innerX, contentTop + 8f, 15f, c.Muted);
                return;
            }

            if (summary.Skillsets.Count == 0)
            {
                p.Text($"{summary.ModeLabel} rating summary", innerX, contentTop + 6f, 16f, c.Text, FontFace.Text, FontWeight.SemiBold);
                p.Text("Overall rating averages your top 20", innerX, contentTop + 34f, 15f, c.Muted);
                p.Text("distinct charts in this mode.", innerX, contentTop + 56f, 15f, c.Muted);
                return;
            }

            int count = summary.Skillsets.Count;
            float slotH = availH / count;
            var track = UiPainter.Over(c.Text.MultiplyAlpha(0.12f), c.Raised);

            for (int i = 0; i < count; i++)
            {
                var bar = summary.Skillsets[i];
                float rowY = contentTop + i * slotH;
                var fillColour = bar.HasValue ? c.Accent : track;
                var valueColour = bar.HasValue ? c.Text : c.Muted;

                if (slotH >= 44f)
                {
                    p.Text(bar.Label, innerX, rowY + 2f, 15f, c.Text, FontFace.Text, FontWeight.Medium);
                    p.Number(bar.FormattedValue, innerRight, rowY + 2f, 15f, valueColour, FontWeight.SemiBold, TextAlign.Right);
                    p.Bar(new RectangleF(innerX, rowY + 26f, innerW, 8f), (float)bar.FillFraction, fillColour, track);
                }
                else
                {
                    float rowCy = rowY + slotH / 2f;
                    const float labelCol = 104f;
                    const float valueCol = 58f;
                    float barX = innerX + labelCol + 8f;
                    float barW = MathF.Max(40f, innerRight - valueCol - 8f - barX);
                    p.TextMiddle(bar.Label, innerX, rowCy, 14f, c.Text, FontFace.Text, FontWeight.Medium);
                    p.Bar(new RectangleF(barX, rowCy - 4f, barW, 8f), (float)bar.FillFraction, fillColour, track);
                    p.TextMiddle(bar.FormattedValue, innerRight, rowCy, 14f, valueColour, p.Skin.Type.NumberFace, FontWeight.SemiBold, TextAlign.Right, tabular: true);
                }
            }
        }

        private static float DrawTopPlaysCard(
            UiPainter p, ProfileOverlayScene scene, ProfileModeSummary summary, RectangleF card, ProfileOverlayHits hits)
        {
            var c = p.Skin.Colours;
            p.Panel(card, raised: true);
            float innerX = card.X + 20f;
            float innerRight = card.Right - 20f;
            float innerW = MathF.Max(0f, innerRight - innerX);

            p.Label("Top Plays", innerX, card.Y + 16f);
            if (summary.TopPlays.Count > 0)
            {
                string countLabel = summary.TopPlays.Count == 1 ? "Best 1 chart" : $"Best {summary.TopPlays.Count} charts";
                p.Text(countLabel, innerRight, card.Y + 16f, 14f, c.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Right);
            }

            float viewportTop = card.Y + 46f;
            float viewportH = MathF.Max(0f, card.Bottom - 16f - viewportTop);
            var viewport = new RectangleF(innerX, viewportTop, innerW, viewportH);
            hits.PlaysViewport = viewport;

            if (!summary.HasPlays || summary.TopPlays.Count == 0)
            {
                hits.MaxScroll = 0f;
                float cx = viewport.X + viewport.Width / 2f;
                float cy = viewport.Y + viewport.Height / 2f;
                p.Text($"No plays in {summary.ModeLabel} yet", cx, cy - 26f, 22f, c.Text, FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
                p.Text("Finish a chart to build your rating.", cx, cy + 8f, 16f, c.Muted, FontFace.Text, FontWeight.Regular, TextAlign.Centre);
                return 0f;
            }

            float contentH = summary.TopPlays.Count * PlayRowHeight;
            float maxScroll = MathF.Max(0f, contentH - viewportH);
            float rawScroll = float.IsFinite(scene.Scroll) ? scene.Scroll : 0f;
            float scroll = Math.Clamp(rawScroll, 0f, maxScroll);
            hits.MaxScroll = maxScroll;

            bool hasScrollbar = maxScroll > 0.5f;
            float rowW = hasScrollbar ? MathF.Max(0f, innerW - 14f) : innerW;
            float rowRadius = MathF.Min(10f, p.Skin.Shape.Radius);

            p.Renderer.PushScissor(viewport);
            for (int i = 0; i < summary.TopPlays.Count; i++)
            {
                float rowTop = viewportTop + i * PlayRowHeight - scroll;
                if (rowTop + PlayRowHeight <= viewportTop) continue;
                if (rowTop >= viewport.Bottom) break;

                var rowRect = new RectangleF(innerX, rowTop + 3f, rowW, PlayRowHeight - 6f);
                DrawTopPlayRow(p, summary.TopPlays[i], i == scene.SelectedPlayIndex, rowRect, rowRadius);

                var clickable = new RectangleF(rowRect.X, rowTop, rowRect.Width, PlayRowHeight).Intersect(viewport);
                if (clickable.Height > 0f)
                    hits.PlayRows.Add((i, clickable));
            }
            p.Renderer.PopScissor();

            if (hasScrollbar && viewportH > 0f && maxScroll > 0f)
            {
                var track = new RectangleF(innerRight - 6f, viewportTop, 6f, viewportH);
                p.Fill(track, UiPainter.Over(c.Text.MultiplyAlpha(0.10f), c.Raised), 3f);
                float thumbH = Math.Clamp(viewportH * viewportH / contentH, MathF.Min(28f, viewportH), viewportH);
                float thumbY = track.Y + (track.Height - thumbH) * (scroll / maxScroll);
                p.Fill(new RectangleF(track.X, thumbY, track.Width, thumbH), c.Muted, 3f);
            }

            return scroll;
        }

        private static void DrawTopPlayRow(UiPainter p, ProfileTopPlayRow play, bool selected, RectangleF rect, float radius)
        {
            var c = p.Skin.Colours;
            float cy = rect.Y + rect.Height / 2f;

            p.Fill(rect, c.Surface, radius);
            if (selected)
                p.Fill(new RectangleF(rect.X, rect.Y, 4f, rect.Height), c.Accent, MathF.Min(2f, radius));
            p.Outline(rect, radius, 1f, c.Edge);

            p.TextMiddle($"#{play.Rank}", rect.X + 24f, cy, 14f, c.Muted, FontFace.Mono, FontWeight.Medium, TextAlign.Centre, tabular: true);

            var gradeRect = new RectangleF(rect.X + 46f, cy - 19f, 38f, 38f);
            float gradeRadius = p.Skin.Shape.Style == SurfaceStyle.Hairline ? MathF.Min(4f, radius) : MathF.Min(8f, radius);
            bool topGrade = play.Grade is "SS" or "S";
            p.Fill(gradeRect, topGrade ? c.Accent : UiPainter.Over(c.Text.MultiplyAlpha(0.09f), c.Surface), gradeRadius);
            p.TextMiddle(play.Grade, gradeRect.X + gradeRect.Width / 2f, cy, 17f, topGrade ? c.OnAccent : c.Text, FontFace.Display, FontWeight.Bold, TextAlign.Centre);

            float ratingRight = rect.Right - 16f;
            bool hasRating = play.PerformanceRating > 0.0;
            float ratingW = p.TextMiddle(play.FormattedRating, ratingRight, cy, 16f, hasRating ? c.Text : c.Muted, p.Skin.Type.NumberFace, FontWeight.Bold, TextAlign.Right, tabular: true);
            float accRight = ratingRight - MathF.Max(88f, ratingW) - 16f;
            float accW = p.TextMiddle(play.FormattedAccuracy, accRight, cy, 15f, c.Text, p.Skin.Type.NumberFace, FontWeight.SemiBold, TextAlign.Right, tabular: true);
            float statsLeft = accRight - MathF.Max(74f, accW) - 14f;

            float titleX = gradeRect.Right + 14f;
            string rateMods = play.RateAndModsLabel;
            float chipW = p.Measure(rateMods, 14f, FontFace.Text, FontWeight.SemiBold) + 24f * 0.9f;
            if (statsLeft - chipW >= titleX + 160f)
            {
                float chipX = statsLeft - chipW;
                p.Chip(rateMods, chipX, cy - 12f, 24f, c.Text, c.Raised);
                statsLeft = chipX - 14f;
            }

            float availTitleW = MathF.Max(60f, statsLeft - titleX);
            if (p.FittedGlyph(play.ChartTitle, availTitleW, 16f, FontFace.Text, FontWeight.SemiBold, UiTextRole.Text) is { } titleGlyph)
                p.DrawGlyph(titleGlyph, titleX, rect.Y + 8f, UiPainter.TextAnchor.Top, c.Text);
            if (p.FittedGlyph(play.PlayedAgo, availTitleW, 14f, FontFace.Text, FontWeight.Regular, UiTextRole.Text) is { } agoGlyph)
                p.DrawGlyph(agoGlyph, titleX, rect.Y + 30f, UiPainter.TextAnchor.Top, c.Muted);
        }
    }
}
