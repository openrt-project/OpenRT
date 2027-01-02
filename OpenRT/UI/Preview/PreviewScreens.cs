using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Localization;
using OpenRT.Rating;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.UI.Kit;
using OpenRT.UI.Screens;

namespace OpenRT.UI.Preview
{
    /// <summary>What the song select shows: the library, the import in progress, nothing yet, or a failed import.</summary>
    public enum LibraryState
    {
        Loaded,
        Loading,
        Empty,
        Error
    }

    /// <summary>
    /// Mock screens drawn with the UI kit. Each screen is a set of named sections; the skin's layout
    /// decides which appear, where, and in what order. Charts come from <see cref="PreviewData"/>.
    /// </summary>
    public static class PreviewScreens
    {
        /// <summary>A named block of a screen: its height at a given width (0 hides it) and how to draw it.</summary>
        private record Section(Func<float, float> NaturalHeight, Action<RectangleF> Draw);

        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        // The rank of the selected row's text among the rows' lines that are left to the workers: before every other row.
        private const int RowRankSelected = 1000;

        // The rank of the details panel's lines (title, chips, pills, figures): before the selected row's, since they are the largest.
        private const int DetailsRank = 2000;

        private static readonly float[] StatWeightsWithOd = { 0.85f, 0.75f, 0.90f, 0.75f, 1.20f };
        private static readonly float[] StatWeightsWithoutOd = { 1.05f, 0.95f, 1.10f, 1.35f };

        /// <summary>
        /// Computes the canvas rectangles for the Song Select stats bar tiles inside <paramref name="statsBounds"/>.
        /// Without the local offset tile, stat tiles (4 without OD, 5 with OD) are evenly spaced across the full width.
        /// With the local offset tile, the offset tile stays anchored at the same right-hand width regardless of OD visibility,
        /// while the stat tiles fill the remaining width proportionally so the rating tile stays roomy.
        /// </summary>
        internal static RectangleF[] SongSelectStatTileRects(
            RectangleF statsBounds, float gap, float panelDepth, bool showOd, bool showOffset)
        {
            float h = statsBounds.Height - panelDepth;
            int statCount = showOd ? 5 : 4;
            if (!showOffset)
            {
                var rects = new RectangleF[statCount];
                float w = (statsBounds.Width - gap * (statCount - 1)) / statCount;
                for (int i = 0; i < statCount; i++)
                    rects[i] = new RectangleF(statsBounds.X + i * (w + gap), statsBounds.Y, w, h);
                return rects;
            }

            const float offsetWeight = 1.55f;
            const float totalWeight = 6.0f;
            const float statWeightSum = 4.45f;
            float sixTileAvailable = Math.Max(0f, statsBounds.Width - gap * 5f);
            float offsetW = sixTileAvailable * (offsetWeight / totalWeight);
            float offsetX = statsBounds.Right - offsetW;
            float[] statWeights = showOd ? StatWeightsWithOd : StatWeightsWithoutOd;
            float statAvailable = Math.Max(0f, offsetX - gap - statsBounds.X - gap * (statCount - 1));
            var allRects = new RectangleF[statCount + 1];
            float x = statsBounds.X;
            for (int i = 0; i < statCount; i++)
            {
                float w = statAvailable * (statWeights[i] / statWeightSum);
                allRects[i] = new RectangleF(x, statsBounds.Y, w, h);
                x += w + gap;
            }
            allRects[statCount] = new RectangleF(offsetX, statsBounds.Y, offsetW, h);
            return allRects;
        }

        private static string Thousands(long value) => value.ToString("#,0", Invariant);

        /// <summary>The text of a max combo; "-" for a negative one, which stands for a play that kept none.</summary>
        internal static string ComboText(int maxCombo) => maxCombo < 0 ? "-" : Texts.Common.ComboLength(maxCombo);

        private static string Clock(int seconds) => $"{seconds / 60}:{seconds % 60:00}";

        private static string Initial(string title) => title.Length > 0 ? title[..1].ToUpperInvariant() : "?";

        /// <summary>
        /// Formats up to <paramref name="maxCount"/> highest positive skillsets for a VSRG chart
        /// (for example <c>"Stream 16.4 · Jumpstream 15.1 · Stamina 14.2"</c>), including <c>Scratch</c> only
        /// for scratch-enabled keymodes.
        /// </summary>
        public static string FormatTopSkillsetsStrip(KeymodeKey keymode, SkillsetRatings skillsets, int maxCount = 3)
        {
            if (keymode.Mode != GameMode.Vsrg || maxCount <= 0 || !skillsets.HasAnyPositive)
                return "";

            int candidateCount = keymode.HasScratch ? SkillsetRatings.Count : SkillsetRatings.Count - 1;
            Span<(SkillsetId Id, double Value)> ranked = stackalloc (SkillsetId, double)[SkillsetRatings.Count];
            int count = 0;
            for (int i = 0; i < candidateCount; i++)
            {
                var id = (SkillsetId)i;
                double val = skillsets[id];
                if (!double.IsFinite(val) || val <= 0.0) continue;
                ranked[count++] = (id, val);
            }

            if (count == 0)
                return "";

            // Small fixed array (<= 8): insertion sort descending by value, breaking ties by enum order.
            for (int i = 1; i < count; i++)
            {
                var current = ranked[i];
                int j = i - 1;
                while (j >= 0 && (ranked[j].Value < current.Value
                    || (ranked[j].Value == current.Value && ranked[j].Id > current.Id)))
                {
                    ranked[j + 1] = ranked[j];
                    j--;
                }
                ranked[j + 1] = current;
            }

            int take = Math.Min(maxCount, count);
            var parts = new string[take];
            for (int i = 0; i < take; i++)
            {
                parts[i] = $"{TextNames.Pattern(ranked[i].Id)} {ranked[i].Value.ToString("0.0", Invariant)}";
            }
            return string.Join(" · ", parts);
        }

        private static void DrawHeroSkillsetStrip(
            UiPainter p, KeymodeKey keymode, SkillsetRatings skillsets, float x, float y, float maxWidth, Colour4 colour)
        {
            for (int count = 3; count >= 1; count--)
            {
                string strip = FormatTopSkillsetsStrip(keymode, skillsets, count);
                if (strip.Length == 0) return;
                if (p.Measure(strip, 15f, FontFace.Text, FontWeight.Medium) > maxWidth)
                    continue;
                if (p.GlyphOf(strip, 15f, FontFace.Text, FontWeight.Medium) is { } glyph)
                    p.DrawGlyph(glyph, x, y, UiPainter.TextAnchor.Top, colour);
                return;
            }
        }

        internal const float HeroChipHeight = 32f;
        internal const float HeroChipGap = 10f;
        internal const float HeroMinMapperWithLanguage = 140f;
        internal const float HeroMinMapperChipWidth = 64f;

        internal readonly record struct HeroChipRowPlan(
            bool ShowMapper,
            float MapperMaxWidth,
            bool ShowCount,
            float CountMaxWidth,
            bool ShowLanguage,
            float LanguageMaxWidth);

        /// <summary>
        /// Budgets the width remaining in the Song Select hero chip row after any keymode chip so that the difficulty
        /// count always fits inside the card, the optional language chip is kept only while the mapper chip still has
        /// comfortable room, and the mapper chip truncates inside the leftover width.
        /// </summary>
        internal static HeroChipRowPlan PlanHeroChipRow(
            float availableWidth,
            float countNaturalWidth,
            float languageNaturalWidth,
            bool hasLanguage,
            float? mapperNaturalWidth = null,
            float chipGap = HeroChipGap,
            float minMapperWithLanguage = HeroMinMapperWithLanguage,
            float minMapperOnly = HeroMinMapperChipWidth)
        {
            if (!float.IsFinite(availableWidth) || availableWidth <= 0f)
                return default;

            float countWidth = Math.Max(0f, countNaturalWidth);
            float languageWidth = hasLanguage ? Math.Max(0f, languageNaturalWidth) : 0f;
            float mapperBudgetWithoutLang = availableWidth - chipGap - countWidth;

            if (hasLanguage && languageWidth > 0f)
            {
                float mapperBudgetWithLang = mapperBudgetWithoutLang - chipGap - languageWidth;
                bool keepLanguage;
                if (mapperNaturalWidth is > 0f)
                {
                    float mapperNatural = mapperNaturalWidth.Value;
                    bool fitsUncutWithLang = mapperNatural <= mapperBudgetWithLang;
                    bool fitsUncutWithoutLang = mapperNatural <= mapperBudgetWithoutLang;
                    // Keep Language when the mapper fits uncut alongside it, or when the mapper truncates either way
                    // and still gets comfortable room (>= minMapperWithLanguage); never chop a mapper that fits whole without Language.
                    keepLanguage = fitsUncutWithLang || (!fitsUncutWithoutLang && mapperBudgetWithLang >= minMapperWithLanguage);
                }
                else
                {
                    keepLanguage = mapperBudgetWithLang >= minMapperWithLanguage;
                }

                if (keepLanguage && mapperBudgetWithLang > 0f)
                {
                    return new HeroChipRowPlan(
                        ShowMapper: true,
                        MapperMaxWidth: mapperBudgetWithLang,
                        ShowCount: true,
                        CountMaxWidth: countWidth,
                        ShowLanguage: true,
                        LanguageMaxWidth: languageWidth);
                }
            }

            float requiredOnly = mapperNaturalWidth is > 0f
                ? Math.Min(minMapperOnly, mapperNaturalWidth.Value)
                : minMapperOnly;
            if (mapperBudgetWithoutLang >= requiredOnly && mapperBudgetWithoutLang > 0f)
            {
                return new HeroChipRowPlan(
                    ShowMapper: true,
                    MapperMaxWidth: mapperBudgetWithoutLang,
                    ShowCount: true,
                    CountMaxWidth: countWidth,
                    ShowLanguage: false,
                    LanguageMaxWidth: 0f);
            }

            return new HeroChipRowPlan(
                ShowMapper: false,
                MapperMaxWidth: 0f,
                ShowCount: true,
                CountMaxWidth: Math.Min(countWidth, availableWidth),
                ShowLanguage: false,
                LanguageMaxWidth: 0f);
        }

        private static void DrawHeroChipRow(UiPainter p, PreviewChart chart, float tx, float chipY, float chipRowRight)
        {
            if (chipRowRight <= tx) return;
            var skin = p.Skin;
            var c = skin.Colours;
            float cx = tx;
            var chipBg = UiPainter.Over(c.Text.MultiplyAlpha(0.08f), skin.Shape.Style == SurfaceStyle.Hairline ? c.Background : c.Surface);

            if (chart.Keymode.Mode == GameMode.Vsrg)
            {
                if (p.TryChip(TextNames.Mode(chart.Keymode), cx, chipY, HeroChipHeight, c.OnAccent, c.Accent, FontWeight.Bold, maxWidth: chipRowRight - cx) is not { } kmWidth)
                    return;
                cx += kmWidth + HeroChipGap;
                if (cx >= chipRowRight) return;
            }

            string mapperText = Texts.Common.ChartAuthor(chart.Mapper);
            string countText = Texts.SongSelect.DifficultyCount(chart.DifficultiesInSet);
            bool hasLanguage = !string.IsNullOrEmpty(chart.Language);

            float remaining = chipRowRight - cx;
            // Reserve 0.5 px slack for trailing chips so float accumulation cannot trim them by an ulp.
            const float reserveSlack = 0.5f;
            float mapperNatural = p.ChipWidth(mapperText, HeroChipHeight, FontWeight.Medium);
            float countReserve = p.ChipWidth(countText, HeroChipHeight, FontWeight.Medium) + reserveSlack;
            float langReserve = hasLanguage ? p.ChipWidth(chart.Language, HeroChipHeight, FontWeight.Medium) + reserveSlack : 0f;

            var plan = PlanHeroChipRow(remaining, countReserve, langReserve, hasLanguage, mapperNatural);

            if (plan.ShowMapper)
            {
                float mapperLimit = Math.Min(plan.MapperMaxWidth, chipRowRight - cx);
                if (p.TryChip(mapperText, cx, chipY, HeroChipHeight, c.Text, chipBg, FontWeight.Medium, maxWidth: mapperLimit) is not { } mapperWidth)
                    return;
                cx += mapperWidth + HeroChipGap;
            }

            if (plan.ShowCount && cx < chipRowRight)
            {
                float countLimit = Math.Min(plan.CountMaxWidth, chipRowRight - cx);
                if (p.TryChip(countText, cx, chipY, HeroChipHeight, c.Muted, chipBg, FontWeight.Medium, maxWidth: countLimit) is not { } countWidth)
                    return;
                cx += countWidth + HeroChipGap;
            }

            if (plan.ShowLanguage && cx < chipRowRight)
            {
                float langLimit = Math.Min(plan.LanguageMaxWidth, chipRowRight - cx);
                p.TryChip(chart.Language, cx, chipY, HeroChipHeight, c.Muted, chipBg, FontWeight.Medium, maxWidth: langLimit);
            }
        }

        // The look's capitals are for the words around the name of the order, not for the name itself.
        private static string OrderLine(UiSkin skin, string order)
        {
            string line = Texts.SongSelect.ListOrder(order);
            if (!skin.Type.UppercaseLabels) return line;
            int at = line.IndexOf(order, StringComparison.Ordinal);
            return at < 0 ? skin.Label(line) : skin.Label(line[..at]) + order + skin.Label(line[(at + order.Length)..]);
        }

        // The figures a large row shows, written once per length and tempo; the words around them are chosen as it is drawn.
        // The numbers are the key, not the chart: the row of a song whose art is not unpacked is a new chart on every frame.
        private sealed record RowNumbers(string Length, string Bpm);

        private const int MaxKeptRowNumbers = 256;

        private static readonly ConcurrentDictionary<(int Seconds, double Bpm), RowNumbers> rowNumbers = new();

        private static string RowFigures(PreviewChart chart, int ratePermille = PlaybackSpeed.DefaultPermille)
        {
            int lengthSeconds = PlaybackSpeed.ScaleLengthSeconds(chart.LengthSeconds, ratePermille);
            double bpm = PlaybackSpeed.ScaleBpm(chart.Bpm, ratePermille);
            var key = (lengthSeconds, bpm);
            if (!rowNumbers.TryGetValue(key, out var numbers))
            {
                if (rowNumbers.Count >= MaxKeptRowNumbers) rowNumbers.Clear();
                numbers = rowNumbers[key] = new RowNumbers(Clock(lengthSeconds), bpm.ToString("0", Invariant));
            }
            return Texts.SongSelect.RowFigures(numbers.Length, numbers.Bpm, chart.Notes);
        }

        // A rating hands over its kind, state and number; song select chooses the words around them.
        internal static string RatingChip(ShownRating rating) =>
            rating.State != ShownState.Unrated && rating.Kind == RatingKind.Rhythm
                ? Texts.SongSelect.GameRatingShort(rating.TileValue)
                : RatingValue(rating);

        private static string RatingValue(ShownRating rating) =>
            rating.State == ShownState.Unrated ? Texts.Common.RatingMissing() : rating.TileValue;

        private static string RatingLabel(ShownRating rating) => rating.Kind switch
        {
            RatingKind.Rhythm => Texts.SongSelect.GameRating(),
            RatingKind.Official => Texts.SongSelect.OriginalRating(),
            _ => Texts.Common.ChartDifficulty()
        };

        /// <summary>Lays out the four regions of <paramref name="layout"/> on the screen and draws each section.</summary>
        private static void DrawRegions(UiPainter p, ScreenLayout layout, IReadOnlyDictionary<string, Section> sections, float width, float height, bool fullBleedTop = false, float inset = 0f)
        {
            var skin = p.Skin;
            float margin = skin.Shape.Margin;
            float gap = skin.Shape.Gap;
            // The first `inset` units of the canvas belong to the menu rail.
            var content = new RectangleF(inset + margin, margin, width - inset - margin * 2, height - margin * 2);

            float Natural(string id, float w) => sections.TryGetValue(id, out var s) ? s.NaturalHeight(w) : 24f;

            void DrawStack(RectangleF area, IReadOnlyList<SectionSlot> slots)
            {
                foreach (var (slot, rect) in ScreenLayout.Stack(area, slots, gap, Natural))
                {
                    if (sections.TryGetValue(slot.Id, out var section))
                        section.Draw(rect);
                    else
                        p.Text($"unknown section '{slot.Id}'", rect.X, rect.Y, 14f, skin.Colours.Danger, FontFace.Mono);
                }
            }

            var top = layout.Region("top");
            var bottom = layout.Region("bottom");
            float topWidth = fullBleedTop ? width - inset : content.Width;
            float topHeight = ScreenLayout.StackHeight(top, topWidth, gap, Natural);
            float bottomHeight = ScreenLayout.StackHeight(bottom, content.Width, gap, Natural);

            if (fullBleedTop)
                DrawStack(new RectangleF(inset, 0f, width - inset, topHeight), top);
            else
                DrawStack(new RectangleF(content.X, content.Y, content.Width, topHeight), top);
            DrawStack(new RectangleF(content.X, content.Bottom - bottomHeight, content.Width, bottomHeight), bottom);

            float middleTop = (fullBleedTop ? 0f : content.Y) + topHeight + (topHeight > 0 ? gap * 1.5f : 0f);
            float middleBottom = content.Bottom - bottomHeight - (bottomHeight > 0 ? gap * 1.5f : 0f);
            var middle = new RectangleF(content.X, middleTop, content.Width, Math.Max(0f, middleBottom - middleTop));

            var left = layout.Region("left");
            var right = layout.Region("right");
            if (left.Count == 0 || right.Count == 0)
            {
                DrawStack(middle, left.Count > 0 ? left : right);
                return;
            }

            float leftWidth = (middle.Width - gap * 2) * Math.Clamp(layout.Split, 0.1f, 0.9f);
            DrawStack(new RectangleF(middle.X, middle.Y, leftWidth, middle.Height), left);
            DrawStack(new RectangleF(middle.X + leftWidth + gap * 2, middle.Y, middle.Width - leftWidth - gap * 2, middle.Height), right);
        }

        /// <summary>
        /// The chart's art cropped into <paramref name="r"/>, with the song tint standing in while it loads or when the song has none.
        /// A <paramref name="letterSize"/> above zero (the letter list style) shows the title's initial on the art colour for a song
        /// without art instead of the tint.
        /// </summary>
        private static void Art(UiPainter p, RectangleF r, PreviewChart chart, float radius, float letterSize = 0f, string? slot = null)
        {
            var state = p.SongArt(r, chart.BackgroundPath, chart.ArtPending, chart.ArtSeed, radius, tintWhenMissing: letterSize <= 0f, slot: slot);
            if (state != ArtState.Missing || letterSize <= 0f) return;
            p.Fill(r, chart.ArtColour, radius);
            p.TextMiddle(Initial(chart.Title), r.X + r.Width / 2f, r.Y + r.Height / 2f, letterSize, new Colour4(1f, 1f, 1f, 0.92f), FontFace.Display, FontWeight.Bold, TextAlign.Centre);
        }

        private const float SegmentedFontSize = 14f;
        private const float SegmentedPadX = 12f;
        private const float SegmentedHeight = 28f;
        private const float SegmentedGap = 2f;

        /// <summary>
        /// Draws a compact two-option segmented control (<paramref name="playedLabel"/> | <c>R7</c>) right-aligned at
        /// <paramref name="rightEdge"/> on opaque fills so both labels maintain WCAG AA contrast even over a backdrop.
        /// </summary>
        private static (RectangleF Group, RectangleF Played, RectangleF R7) DrawModeToggle(
            UiPainter p, float rightEdge, float centreY, string playedLabel, bool r7Selected) =>
            DrawSegmentedToggle(p, rightEdge, centreY, playedLabel, PlayResult.R7ModeLabel, r7Selected, minRightWidth: 44f);

        private static float MeasureModeToggleWidth(UiPainter p, string playedLabel) =>
            MeasureSegmentedToggleWidth(p, playedLabel, PlayResult.R7ModeLabel, minRightWidth: 44f);

        private static float MeasureSegmentedToggleWidth(
            UiPainter p,
            string leftLabel,
            string rightLabel,
            FontFace leftFace = FontFace.Text,
            bool leftTabular = false,
            float minLeftWidth = 0f,
            float minRightWidth = 0f)
        {
            float leftWidth = Math.Max(minLeftWidth, p.Measure(leftLabel, SegmentedFontSize, leftFace, FontWeight.SemiBold, leftTabular) + SegmentedPadX * 2f);
            float rightWidth = Math.Max(minRightWidth, p.Measure(rightLabel, SegmentedFontSize, FontFace.Text, FontWeight.SemiBold) + SegmentedPadX * 2f);
            return leftWidth + SegmentedGap + rightWidth + 4f;
        }

        private static (RectangleF Group, RectangleF Left, RectangleF Right) DrawSegmentedToggle(
            UiPainter p,
            float rightEdge,
            float centreY,
            string leftLabel,
            string rightLabel,
            bool rightSelected,
            FontFace leftFace = FontFace.Text,
            bool leftTabular = false,
            float minLeftWidth = 0f,
            float minRightWidth = 0f)
        {
            var skin = p.Skin;
            var c = skin.Colours;

            float leftWidth = Math.Max(minLeftWidth, p.Measure(leftLabel, SegmentedFontSize, leftFace, FontWeight.SemiBold, leftTabular) + SegmentedPadX * 2f);
            float rightWidth = Math.Max(minRightWidth, p.Measure(rightLabel, SegmentedFontSize, FontFace.Text, FontWeight.SemiBold) + SegmentedPadX * 2f);
            float groupWidth = leftWidth + SegmentedGap + rightWidth + 4f;
            float groupHeight = SegmentedHeight + 4f;
            var group = new RectangleF(rightEdge - groupWidth, centreY - groupHeight / 2f, groupWidth, groupHeight);

            float outerRadius = skin.Shape.Style == SurfaceStyle.Hairline ? Math.Min(4f, skin.Shape.Radius) : 9f;
            float innerRadius = skin.Shape.Style == SurfaceStyle.Hairline ? Math.Min(3f, Math.Max(0f, outerRadius - 1f)) : 7f;
            p.Fill(group, UiPainter.Over(c.Edge, c.Raised), outerRadius);
            p.Fill(UiPainter.Inset(group, 1f), c.Raised, Math.Max(0f, outerRadius - 1f));

            var leftRect = new RectangleF(group.X + 2f, group.Y + 2f, leftWidth, SegmentedHeight);
            var rightRect = new RectangleF(leftRect.Right + SegmentedGap, group.Y + 2f, rightWidth, SegmentedHeight);
            p.Fill(leftRect, !rightSelected ? c.Accent : c.Raised, innerRadius);
            p.Fill(rightRect, rightSelected ? c.Accent : c.Raised, innerRadius);
            p.TextMiddle(leftLabel, leftRect.X + leftWidth / 2f, centreY, SegmentedFontSize, !rightSelected ? c.OnAccent : c.Muted, leftFace, FontWeight.SemiBold, TextAlign.Centre, leftTabular);
            p.TextMiddle(rightLabel, rightRect.X + rightWidth / 2f, centreY, SegmentedFontSize, rightSelected ? c.OnAccent : c.Muted, FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
            return (group, leftRect, rightRect);
        }

        // ================================================================== song select

        // The player of screens that draw no player of their own (the gallery and the captures); it caches the text it fits.
        private static readonly MusicPlayerBar SharedPlayerBar = new();

        /// <summary>
        /// The song select screen of <paramref name="view"/>; returns its clickable parts (canvas units).
        /// <paramref name="playerBar"/> draws the view's music player; a screen that draws every frame passes its own so the text it
        /// fits stays cached. <paramref name="beforePopups"/> draws what lies over the screen and the rail but under the lists
        /// the header opens, as the settings panel does.
        /// </summary>
        public static IReadOnlyList<SongSelectHit> SongSelect(VeldridRenderer renderer, Func<PreviewChart, UiSkin> skinFor, SongSelectView view, UiImageCache? images, float width, float height, MusicPlayerBar? playerBar = null, Action? beforePopups = null)
        {
            var state = view.State;
            var chart = view.Selected ?? view.Theme;
            var skin = skinFor(view.Theme);
            var p = new UiPainter(renderer, skin, images);
            var c = skin.Colours;
            float pad = Math.Max(20f, skin.Shape.Gap * 1.4f);
            bool hasLibrary = state is LibraryState.Loaded or LibraryState.Error;
            var hits = new List<SongSelectHit>();
            RectangleF? rulesetPillRect = null;
            RectangleF? speedChipRect = null;

            p.FillScreen(c.Background);
            if (hasLibrary) p.Backdrop(chart.BackgroundPath, view.BackdropDim, chart.ArtPending);

            var sections = new Dictionary<string, Section>
            {
                ["topbar"] = new(_ => view.ShowPersistentHeader ? PersistentHeaderHeight : 48f, r =>
                {
                    if (view.ShowPersistentHeader)
                    {
                        DrawPersistentHeader(p, r, view, hits, playerBar ?? SharedPlayerBar, out rulesetPillRect, out speedChipRect);
                        return;
                    }
                    float cy = r.Y + r.Height / 2f;
                    p.Fill(new RectangleF(r.X, cy - 9f, 18f, 18f), p.AccentOnBackdrop, Math.Min(skin.Shape.Radius, 5f));
                    p.TextMiddle("OpenRT", r.X + 30f, cy, 26f, p.OnBackdrop, skin.Type.TitleFace, FontWeight.Bold);

                    float x = r.X + 230f;
                    // A single tab is no choice, so the strip appears once a second mode or screen exists.
                    var tabs = view.Tabs.Count > 1 ? view.Tabs : Array.Empty<string>();
                    int activeTab = tabs.Count > 0 ? Math.Clamp(view.ActiveTabIndex, 0, tabs.Count - 1) : 0;
                    for (int i = 0; i < tabs.Count; i++)
                    {
                        bool active = i == activeTab;
                        float w = p.Measure(tabs[i], 17f, FontFace.Text, FontWeight.SemiBold);
                        var tabColour = active ? p.OnBackdrop : p.OnBackdropMuted;
                        if (active && skin.AccentFill)
                        {
                            p.Panel(new RectangleF(x - 16f, cy - 19f, w + 32f, 38f), raised: true, highlighted: true);
                            tabColour = c.OnAccent;
                        }
                        else if (active && skin.Shape.Style == SurfaceStyle.Hairline)
                        {
                            p.Fill(new RectangleF(x, r.Bottom - 2f, w, 2f), p.AccentOnBackdrop);
                        }
                        else if (active)
                        {
                            p.Fill(new RectangleF(x - 14f, cy - 18f, w + 28f, 36f), p.AccentWashOnBackdrop(0.22f), 18f);
                        }
                        p.TextMiddle(tabs[i], x, cy, 17f, tabColour, FontFace.Text, FontWeight.SemiBold);
                        hits.Add(new SongSelectHit(SongSelectHit.TabAction, i, new RectangleF(x - 16f, cy - 19f, w + 32f, 38f)));
                        x += w + 44f;
                    }

                    // The music player takes the gap between the last tab (or the mark) and the mods.
                    float playerLeft = tabs.Count > 0 ? x - 44f : r.X + 190f;
                    void DrawPlayer(float modsLeft)
                    {
                        if (view.Player == null) return;
                        var area = MusicPlayerBar.PlaceIn(r, playerLeft, modsLeft);
                        foreach (var hit in (playerBar ?? SharedPlayerBar).Draw(p, area, view.Player, view.PlayerPointer))
                            hits.Add(SongSelectHit.OfPlayer(hit));
                    }

                    float right = r.Right;
                    string settingsLabel = Texts.Sidebar.OpenSettings();
                    float buttonWidth = p.Measure(settingsLabel, 15f, FontFace.Text, FontWeight.Medium) + 36f;
                    var settings = new RectangleF(right - buttonWidth, cy - 19f, buttonWidth, 38f);
                    p.Button(settings, settingsLabel);
                    hits.Add(new SongSelectHit(SongSelectHit.SettingsAction, -1, settings));
                    right -= buttonWidth + 16f;
                    float controlsLeft;
                    if (view.Mods.Count == 0)
                    {
                        float modsWidth = p.Measure(Texts.Common.OpenModifiers(), 15f, FontFace.Text, FontWeight.Medium) + 36f;
                        var mods = new RectangleF(right - modsWidth, cy - 19f, modsWidth, 38f);
                        p.Button(mods, Texts.Common.OpenModifiers());
                        hits.Add(new SongSelectHit(SongSelectHit.ModsAction, -1, mods));
                        controlsLeft = mods.X;
                    }
                    else
                    {
                        float modsRight = right;
                        foreach (var mod in view.Mods.Reverse())
                        {
                            float w = p.Measure(mod, 15f, FontFace.Text, FontWeight.SemiBold) + 30f;
                            p.Chip(mod, right - w, cy - 16f, 32f, c.OnAccent, c.Accent);
                            right -= w + 10f;
                        }
                        p.TextMiddle(skin.Label(Texts.Common.OpenModifiers()), right - 6f, cy, 14f, p.OnBackdropMuted, FontFace.Text, FontWeight.Medium, TextAlign.Right);
                        hits.Add(new SongSelectHit(SongSelectHit.ModsAction, -1, new RectangleF(right - 60f, cy - 19f, modsRight - right + 60f, 38f)));
                        controlsLeft = right - 60f;
                    }
                    if (!string.IsNullOrWhiteSpace(view.ActiveRulesetLabel))
                    {
                        float rulesetWidth = Math.Clamp(p.Measure(view.ActiveRulesetLabel, 16f, FontFace.Text, FontWeight.Medium) + 72f, 160f, 260f);
                        var pill = new RectangleF(controlsLeft - 14f - rulesetWidth, cy - 19f, rulesetWidth, 38f);
                        KitControls.DrawDropdown(p, pill, view.ActiveRulesetLabel, view.RulesetMenuOpen);
                        hits.Add(new SongSelectHit(SongSelectHit.RulesetAction, -1, pill));
                        rulesetPillRect = pill;
                        controlsLeft = pill.X;
                    }
                    DrawPlayer(controlsLeft);
                }),

                ["hero"] = new(_ => 236f, r =>
                {
                    // The selection changes faster than its lines can be cut and drawn inside a frame; what does not fit the
                    // frame's synchronous budget arrives a frame or two later, and a line waits for the ones it is placed after.
                    using var scope = p.WithTextPriority(TextPriority.Budgeted, DetailsRank);
                    p.Panel(r);
                    var inner = UiPainter.Inset(r, pad);
                    float artSize = inner.Height;
                    var artRect = new RectangleF(inner.X, inner.Y, artSize * 16f / 9f, artSize);
                    if (!hasLibrary)
                    {
                        p.Skeleton(artRect, skin.Shape.Radius * 0.7f);
                        float sx = artRect.Right + 32f;
                        if (state == LibraryState.Loading)
                        {
                            p.Skeleton(new RectangleF(sx, inner.Y + 18f, (inner.Right - sx) * 0.7f, 44f));
                            p.Skeleton(new RectangleF(sx, inner.Y + 80f, (inner.Right - sx) * 0.45f, 22f));
                            p.Skeleton(new RectangleF(sx, inner.Y + 130f, 180f, 30f));
                        }
                        else
                        {
                            p.Text(Texts.SongSelect.DetailsEmpty(), sx, inner.Y + 30f, 34f, c.Muted, skin.Type.TitleFace, FontWeight.SemiBold);
                            p.Text(Texts.SongSelect.DetailsAdvice(), sx, inner.Y + 84f, 18f, c.Faint);
                        }
                        return;
                    }

                    Art(p, artRect, chart, Math.Max(0f, skin.Shape.Radius - 4f), slot: "songselect-hero");
                    int heroSpeed = PlaybackSpeed.NormalizePermille(view.PlaybackRatePermille);
                    if (!PlaybackSpeed.IsNormal(heroSpeed))
                    {
                        using (p.WithTextPriority(TextPriority.Immediate))
                        {
                            string rateBadge = ModWords.FormatSpeed(heroSpeed);
                            float badgeW = p.Measure(rateBadge, 14f, FontFace.Mono, FontWeight.Bold, tabular: true) + 16f;
                            var badgeRect = new RectangleF(artRect.Right - badgeW - 8f, artRect.Bottom - 26f - 8f, badgeW, 26f);
                            p.Fill(badgeRect, new Colour4(0.07f, 0.07f, 0.08f, 0.92f), 6f);
                            p.Outline(badgeRect, 6f, 1f, c.Accent);
                            p.TextMiddle(rateBadge, badgeRect.X + badgeW / 2f, badgeRect.Y + 13f, 14f, Colour4.White, FontFace.Mono, FontWeight.Bold, TextAlign.Centre, tabular: true);
                        }
                    }
                    float tx = artRect.Right + 32f;
                    float tw = inner.Right - tx;
                    float titleSize = Math.Min(skin.Type.TitleSize, 54f);
                    if (p.FittedGlyph(chart.Title, tw, titleSize, skin.Type.TitleFace, FontWeight.Bold) is { } heroTitle)
                        p.DrawGlyph(heroTitle, tx, inner.Y + 4f, UiPainter.TextAnchor.Top, c.Text);
                    if (p.FittedGlyph(chart.Artist, tw, 22f, FontFace.Text, FontWeight.Medium) is { } heroArtist)
                        p.DrawGlyph(heroArtist, tx, inner.Y + titleSize * 1.22f + 6f, UiPainter.TextAnchor.Top, c.Muted);
                    float chipY = inner.Bottom - 34f;
                    if (chart.Keymode.Mode == GameMode.Vsrg && chart.Skillsets is { HasAnyPositive: true } heroSkillsets)
                    {
                        float skillY = inner.Y + titleSize * 1.22f + 36f;
                        if (skillY + 20f <= chipY - 4f && tw > 0f)
                            DrawHeroSkillsetStrip(p, chart.Keymode, heroSkillsets, tx, skillY, tw, c.Muted);
                    }
                    DrawHeroChipRow(p, chart, tx, chipY, inner.Right);
                }),

                ["difficulties"] = new(_ => 52f, r =>
                {
                    if (!hasLibrary)
                    {
                        if (state == LibraryState.Loading)
                        {
                            float sx = r.X;
                            float pillHeight = r.Height - p.PanelDepth(true);
                            foreach (float sw in new[] { 128f, 108f, 118f })
                            {
                                if (sx + sw > r.Right) break;
                                p.Skeleton(new RectangleF(sx, r.Y, sw, pillHeight), skin.Shape.Radius);
                                sx += sw + 12f;
                            }
                        }
                        return;
                    }
                    using var scope = p.WithTextPriority(TextPriority.Budgeted, DetailsRank);
                    float x = r.X;
                    for (int position = 0; position < view.SetCharts.Count; position++)
                    {
                        var diff = view.SetCharts[position];
                        bool active = diff == chart;
                        var nameGlyph = p.FittedGlyph(diff.Difficulty, 260f, 17f, FontFace.Text, FontWeight.SemiBold);
                        var starsGlyph = p.GlyphOf(RatingChip(diff.Rating), 15f, skin.Type.NumberFace, FontWeight.Medium, tabular: true);
                        // Each pill is placed after the one before and sized by its lines, so the pills wait for each other in order.
                        if (nameGlyph == null || starsGlyph == null) break;
                        float w = 40f + nameGlyph.Width + 12f + starsGlyph.Width + 22f;
                        if (x + w > r.Right) break;
                        var pill = new RectangleF(x, r.Y, w, r.Height - p.PanelDepth(true));
                        p.Panel(pill, raised: active, highlighted: active);
                        float cy = pill.Y + pill.Height / 2f;
                        p.Circle(pill.X + 22f, cy, 6f, RatingTint(skin, diff.Rating));
                        float tx = pill.X + 40f;
                        tx += p.DrawGlyph(nameGlyph, tx, cy, UiPainter.TextAnchor.CapitalsMiddle, active ? p.PanelText(true) : c.Muted) + 12f;
                        p.DrawGlyph(starsGlyph, tx, cy, UiPainter.TextAnchor.CapitalsMiddle, p.PanelMuted(active));
                        hits.Add(new SongSelectHit(SongSelectHit.PillAction, position, pill));
                        x += w + 12f;
                    }
                }),

                ["stats"] = new(_ => 104f, r =>
                {
                    using var scope = p.WithTextPriority(TextPriority.Budgeted, DetailsRank);
                    bool showOd = view.EffectiveShowOverallDifficulty;
                    int speed = PlaybackSpeed.NormalizePermille(view.PlaybackRatePermille);
                    bool scaled = !PlaybackSpeed.IsNormal(speed);
                    int shownLength = PlaybackSpeed.ScaleLengthSeconds(chart.LengthSeconds, speed);
                    double shownBpm = PlaybackSpeed.ScaleBpm(chart.Bpm, speed);
                    double baseBpm = PlaybackSpeed.ScaleBpm(chart.Bpm, PlaybackSpeed.DefaultPermille);
                    var tiles = showOd
                        ? new (string Label, string Value, string? BaseSub)[]
                        {
                            (Texts.Common.SongLength(), Clock(shownLength), scaled ? Texts.SongSelect.BaseValue(Clock(chart.LengthSeconds)) : null),
                            (Texts.Common.SongTempo(), shownBpm.ToString("0", Invariant), scaled ? Texts.SongSelect.BaseValue(baseBpm.ToString("0", Invariant)) : null),
                            (Texts.SongSelect.NoteCount(), Thousands(chart.Notes), null),
                            (Texts.SongSelect.OverallDifficulty(), chart.Od.ToString("0.0", Invariant), null),
                            (RatingLabel(chart.Rating), RatingValue(chart.Rating), null)
                        }
                        : new (string Label, string Value, string? BaseSub)[]
                        {
                            (Texts.Common.SongLength(), Clock(shownLength), scaled ? Texts.SongSelect.BaseValue(Clock(chart.LengthSeconds)) : null),
                            (Texts.Common.SongTempo(), shownBpm.ToString("0", Invariant), scaled ? Texts.SongSelect.BaseValue(baseBpm.ToString("0", Invariant)) : null),
                            (Texts.SongSelect.NoteCount(), Thousands(chart.Notes), null),
                            (RatingLabel(chart.Rating), RatingValue(chart.Rating), null)
                        };
                    float g = skin.Shape.Gap;
                    bool showOffset = view.LocalOffsetMs.HasValue;
                    var tileRects = SongSelectStatTileRects(r, g, p.PanelDepth(), showOd, showOffset);
                    float textInset = showOffset ? 16f : 20f;
                    var panelBg = p.PanelFace().Fill;
                    var subAccent = c.AccentOn(panelBg, UiContrastCheck.NormalText);
                    for (int i = 0; i < tiles.Length; i++)
                    {
                        var tile = tileRects[i];
                        p.Panel(tile);
                        if (!hasLibrary)
                        {
                            p.Skeleton(new RectangleF(tile.X + textInset, tile.Y + 22f, tile.Width * 0.4f, 12f));
                            p.Skeleton(new RectangleF(tile.X + textInset, tile.Y + 48f, tile.Width * 0.6f, 28f));
                            continue;
                        }
                        if (tiles[i].BaseSub is { } baseSub)
                        {
                            p.Outline(tile, skin.Shape.Radius, 1.5f, c.Accent.MultiplyAlpha(0.6f));
                            p.Label(tiles[i].Label, tile.X + textInset, tile.Y + 14f);
                            p.Number(tiles[i].Value, tile.X + textInset, tile.Y + 34f, 28f, c.Text);
                            p.Text(baseSub, tile.X + textInset, tile.Y + 70f, 14f, subAccent, FontFace.Mono, FontWeight.Medium, tabular: true);
                            continue;
                        }
                        p.Label(tiles[i].Label, tile.X + textInset, tile.Y + 18f);
                        // Text in place of a number ("Unrated", "…") is set smaller, so "Unrated" stays inside its tile.
                        bool isRating = i == tiles.Length - 1;
                        float valueSize = isRating && chart.Rating.State != ShownState.Rated ? 22f : 32f;
                        p.Number(tiles[i].Value, tile.X + textInset, tile.Y + 42f + (32f - valueSize) / 2f, valueSize, isRating ? RatingTint(skin, chart.Rating) : c.Text);
                    }
                    if (!showOffset) return;

                    var offsetTile = tileRects[tiles.Length];
                    p.Panel(offsetTile);
                    if (!hasLibrary)
                    {
                        p.Skeleton(new RectangleF(offsetTile.X + 16f, offsetTile.Y + 22f, offsetTile.Width * 0.35f, 12f));
                        p.Skeleton(new RectangleF(offsetTile.X + 16f, offsetTile.Y + 48f, offsetTile.Width * 0.7f, 28f));
                        return;
                    }

                    float tileW = offsetTile.Width;
                    float padX = MathF.Min(12f, tileW * 0.06f);
                    float ctrlGap = MathF.Min(6f, tileW * 0.03f);
                    float innerW = MathF.Max(0f, tileW - padX * 2f);
                    float btnW = MathF.Min(32f, MathF.Max(0f, (innerW - ctrlGap * 2f) * 0.22f));
                    float ctrlH = 34f;
                    float ctrlY = offsetTile.Y + 46f;
                    var decRect = new RectangleF(offsetTile.X + padX, ctrlY, btnW, ctrlH);
                    var incRect = new RectangleF(offsetTile.Right - padX - btnW, ctrlY, btnW, ctrlH);
                    float valX = decRect.Right + ctrlGap;
                    float valW = MathF.Max(0f, incRect.X - ctrlGap - valX);
                    var valRect = new RectangleF(valX, ctrlY, valW, ctrlH);

                    p.Label(Texts.SongSelect.LocalOffset(), offsetTile.X + MathF.Min(16f, padX + 4f), offsetTile.Y + 18f);
                    int offsetMs = view.LocalOffsetMs!.Value;

                    p.Button(decRect, "-");
                    p.Panel(valRect, raised: true);
                    var valueColour = offsetMs != 0
                        ? c.AccentOn(p.PanelFace(raised: true).Fill, UiContrastCheck.NormalText)
                        : c.Text;
                    float offsetValueSize = valW < 64f ? 11f : valW < 76f ? 13f : 16f;
                    p.TextMiddle(
                        ChartStateStore.FormatSignedMilliseconds(offsetMs),
                        valRect.X + valRect.Width / 2f,
                        valRect.Y + valRect.Height / 2f,
                        offsetValueSize,
                        valueColour,
                        skin.Type.NumberFace,
                        FontWeight.SemiBold,
                        TextAlign.Centre,
                        tabular: true);
                    p.Button(incRect, "+");

                    hits.Add(new SongSelectHit(SongSelectHit.OffsetAreaAction, -1, offsetTile));
                    hits.Add(new SongSelectHit(SongSelectHit.OffsetDecreaseAction, -1, decRect));
                    hits.Add(new SongSelectHit(SongSelectHit.OffsetResetAction, -1, valRect));
                    hits.Add(new SongSelectHit(SongSelectHit.OffsetIncreaseAction, -1, incRect));
                }),

                ["scores"] = new(_ => 260f, r => DrawScoresSection(p, view, hasLibrary, pad, r, hits)),

                ["search"] = new(_ => 56f, r =>
                {
                    var box = new RectangleF(r.X, r.Y, r.Width, r.Height - p.PanelDepth(true));
                    p.Panel(box, raised: true);
                    float cy = box.Y + box.Height / 2f;
                    p.SearchIcon(box.X + 26f, cy, 22f, c.Muted);
                    float sortWidth = p.TextMiddle(OrderLine(skin, view.SortLabel), box.Right - 20f, cy, 15f, c.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Right);
                    if (view.SearchText.Length == 0)
                    {
                        p.Fill(new RectangleF(box.X + 52f, cy - 11f, 2f, 22f), c.Accent);
                        p.TextMiddle(view.SearchPlaceholder, box.X + 60f, cy, 17f, c.Faint);
                    }
                    else
                    {
                        // The end of a long search stays in view, with the caret after it.
                        string shown = p.FitStart(view.SearchText, box.Width - 100f - sortWidth, 17f);
                        float textWidth = p.TextMiddle(shown, box.X + 56f, cy, 17f, c.Text);
                        p.Fill(new RectangleF(box.X + 58f + textWidth, cy - 11f, 2f, 22f), c.Accent);
                    }
                    hits.Add(new SongSelectHit(SongSelectHit.SearchAction, -1, box));
                }),

                // Status banners are anchored cleanly inside the list viewport instead of taking vertical stack height so
                // transient loading/error strips never shift the song list or cards vertically.
                ["status"] = new(_ => 0f, _ => { }),

                ["list"] = new(_ => 400f, r =>
                {
                    float rowHeight = RowHeight(skin, false);
                    float rowGap = Math.Max(8f, skin.Shape.Gap * 0.5f) + p.PanelDepth();
                    if (state == LibraryState.Empty)
                    {
                        float cx = r.X + r.Width / 2f;
                        float top = r.Y + r.Height * 0.22f;
                        var icon = new RectangleF(cx - 48f, top, 96f, 96f);
                        p.Panel(icon, raised: true);
                        p.TextMiddle("+", cx, icon.Y + 46f, 52f, c.AccentOn(c.Raised, UiContrastCheck.NormalText),FontFace.Text, FontWeight.Medium, TextAlign.Centre);
                        string emptyHeading = !string.IsNullOrWhiteSpace(view.EmptyHeading) ? view.EmptyHeading : Texts.SongSelect.LibraryEmpty();
                        p.Text(emptyHeading, cx, icon.Bottom + 36f, 30f, p.OnBackdrop, skin.Type.TitleFace, FontWeight.SemiBold, TextAlign.Centre);
                        string emptyMsg = p.Fit(view.EmptyMessage, Math.Max(200f, r.Width - 48f), 17f, FontFace.Text, FontWeight.Regular);
                        p.Text(emptyMsg, cx, icon.Bottom + 84f, 17f, p.OnBackdropMuted, FontFace.Text, FontWeight.Regular, TextAlign.Centre);
                        // The buttons are centred as a group, 196 px wide and 20 px apart.
                        float left = cx - (view.EmptyActions.Count * 196f + (view.EmptyActions.Count - 1) * 20f) / 2f;
                        for (int a = 0; a < view.EmptyActions.Count; a++)
                        {
                            var button = new RectangleF(left + a * 216f, icon.Bottom + 140f, 196f, 48f);
                            p.Button(button, SongSelectKeymodeTabs.EmptyActionLabel(view.EmptyActions[a]), primary: a == 0);
                            hits.Add(new SongSelectHit(view.EmptyActions[a], -1, button));
                        }
                        return;
                    }

                    hits.Add(new SongSelectHit(SongSelectHit.ListAction, -1, r));
                    bool hasStatusBanner = view.Status.HasValue && state is LibraryState.Loading or LibraryState.Error;
                    float statusBannerHeight = !hasStatusBanner ? 0f : state == LibraryState.Loading ? 72f : 76f;
                    bool showStatusBanner = hasStatusBanner && r.Height > statusBannerHeight + skin.Shape.Gap;
                    var bannerRect = showStatusBanner
                        ? new RectangleF(r.X, r.Bottom - statusBannerHeight, r.Width, statusBannerHeight)
                        : default;
                    var rowsClip = showStatusBanner
                        ? new RectangleF(r.X, r.Y, r.Width, Math.Max(0f, bannerRect.Y - skin.Shape.Gap - r.Y))
                        : r;

                    if (view.Rows.Count == 0 && view.ListMessage != null && state == LibraryState.Loaded)
                    {
                        p.Text(view.ListMessage, rowsClip.X + rowsClip.Width / 2f, rowsClip.Y + rowsClip.Height * 0.3f, 19f, p.OnBackdropMuted, FontFace.Text, FontWeight.Medium, TextAlign.Centre);
                        return;
                    }
                    renderer.PushScissor(new RectangleF(rowsClip.X - 20f, rowsClip.Y - 4f, rowsClip.Width + 40f, rowsClip.Height + 8f));
                    float y = r.Y - view.RowOffset;
                    for (int i = 0; y < rowsClip.Bottom; i++)
                    {
                        var row = new RectangleF(r.X, y, r.Width, rowHeight);
                        float cy = row.Y + row.Height / 2f;
                        if (state == LibraryState.Loading)
                        {
                            p.Panel(row);
                            p.Skeleton(new RectangleF(row.X + 16f, row.Y + 16f, 92f, rowHeight - 32f), skin.Shape.Radius * 0.6f);
                            p.Skeleton(new RectangleF(row.X + 126f, cy - 16f, row.Width * 0.38f, 14f));
                            p.Skeleton(new RectangleF(row.X + 126f, cy + 6f, row.Width * 0.24f, 12f));
                            y += rowHeight + rowGap;
                            continue;
                        }
                        if (i >= view.Rows.Count) break;
                        int rowIndex = view.FirstRow + i;
                        bool active = rowIndex == view.SelectedRow;
                        float height = RowHeight(skin, active);
                        float indent = active ? 0f : skin.RowArt.Indent;
                        var rowRect = new RectangleF(r.X + indent, y, r.Width - indent, height);
                        // A fast scroll or a new search brings in rows faster than their text can be cut and drawn into textures
                        // inside a frame; a row may show its text a frame or two late, upper rows first, while the selected row
                        // stays within the frame's synchronous budget.
                        using (p.WithTextPriority(active ? TextPriority.Budgeted : TextPriority.Deferred, active ? RowRankSelected : -i))
                            DrawListRow(p, rowRect, view.Rows[i], active, view.PlaybackRatePermille);
                        // Only the visible part is clickable: a row scrolled half out lies under the search box or status banner.
                        var clickable = rowRect.Intersect(rowsClip);
                        if (clickable.Height > 0f) hits.Add(new SongSelectHit(SongSelectHit.RowAction, rowIndex, clickable));
                        y += height + rowGap;
                    }
                    renderer.PopScissor();
                    if (showStatusBanner && view.Status is var (statusTitle, statusDetail, statusProgress))
                    {
                        DrawStatusBanner(p, state, statusTitle, statusDetail, statusProgress, pad, bannerRect);
                    }
                }),

                ["hints"] = new(_ => 30f, r =>
                {
                    float cy = r.Y + r.Height / 2f;
                    float x = r.X;
                    foreach (var (key, label) in view.Hints)
                    {
                        x += p.KeyHint(x, cy, key, label, p.OnBackdropMuted) + 28f;
                    }
                    // The count changes with every selection; it is the only line here that does.
                    using (p.WithTextPriority(TextPriority.Budgeted, DetailsRank))
                        p.TextMiddle(view.CountText, r.Right, cy, 15f, p.OnBackdropMuted, FontFace.Text, FontWeight.Regular, TextAlign.Right);
                }),
            };

            float railRoom = view.ShowPersistentHeader ? MenuRail.Width : 0f;
            DrawRegions(p, skin.Layout("songSelect"), sections, width, height, fullBleedTop: view.ShowPersistentHeader, inset: railRoom);
            // The rail goes over the header, whose shadow would otherwise fall across it.
            if (view.ShowPersistentHeader)
            {
                MenuRail.Draw(p, height, view.RailStyle, view.RailActive);
                for (int i = 0; i < MenuRail.Entries.Count; i++)
                    hits.Add(new SongSelectHit(SongSelectHit.RailAction, i, MenuRail.EntryRect(i, view.RailStyle, height)));
            }
            beforePopups?.Invoke();
            if (view.ScoringPopover is { IsOpen: true } popover && rulesetPillRect is { } popAnchor)
            {
                DrawScoringPopover(p, renderer, popAnchor, popover, width, height, hits);
            }
            else if (view.RulesetMenuOpen && rulesetPillRect is { } anchor && view.RulesetChoices is { Count: > 0 } choices)
            {
                int selectedChoice = -1;
                for (int i = 0; i < choices.Count; i++)
                {
                    if (string.Equals(choices[i], view.ActiveRulesetLabel, StringComparison.OrdinalIgnoreCase))
                    {
                        selectedChoice = i;
                        break;
                    }
                }
                var geometry = KitControls.DropdownListGeometry(p, anchor, choices.Count, view.RulesetMenuHighlight, 0, anchor.Bottom + 4f, height - skin.Shape.Margin);
                KitControls.DrawDropdownList(p, geometry, choices, selectedChoice, view.RulesetMenuHighlight);
                for (int slot = 0; slot < geometry.Visible; slot++)
                    hits.Add(new SongSelectHit(SongSelectHit.RulesetChoiceAction, geometry.First + slot, KitControls.DropdownOptionRect(geometry.List, slot)));
            }
            if (view.ModeMenuOpen) DrawModeMenu(p, view, height, hits);
            if (view.ShowPersistentHeader && view.SpeedChipHovered && speedChipRect is { } chipAnchor
                && !view.ModeMenuOpen && !view.RulesetMenuOpen && view.ScoringPopover is not { IsOpen: true })
                DrawSpeedControlTooltip(p, chipAnchor, view.PlaybackRatePermille, width);
            if (view.ShowPersistentHeader && view.RailStyle == MenuRailStyle.IconsOnly)
                MenuRail.DrawTooltip(p, view.RailTooltip, height);
            return hits;
        }

        /// <summary>Height of the persistent Song Select header bar, in canvas units.</summary>
        public const float PersistentHeaderHeight = 64f;

        /// <summary>Maximum height of the compact Scoring System popover, kept well clear of the footer.</summary>
        public const float MaxScoringPopoverHeight = 336f;

        /// <summary>Vertical pitch of each score card row in the "Scores" panel, in canvas units.</summary>
        public const float ScoreRowHeight = 56f;

        private static void DrawPersistentHeader(
            UiPainter p, RectangleF r, SongSelectView view, List<SongSelectHit> hits, MusicPlayerBar playerBar,
            out RectangleF? rulesetPillRect, out RectangleF? speedChipRect)
        {
            rulesetPillRect = null;
            speedChipRect = null;
            var skin = p.Skin;
            var c = skin.Colours;
            float cy = r.Y + r.Height / 2f;
            float padX = 24f;

            // Elevated opaque header bar with subtle bottom shadow and 1px divider so contrast holds over any backdrop.
            var bar = p.ToScreenEdges(r);
            p.Shadow(new RectangleF(bar.X, bar.Bottom - 2f, bar.Width, 4f), 0f, 10f, 0.14f, 3f);
            p.Fill(bar, c.Surface);
            p.Fill(new RectangleF(bar.X, bar.Bottom - 1f, bar.Width, 1f), c.Edge);

            float left = r.X + padX;
            Colour4 pillBg = UiPainter.Over(c.Text.MultiplyAlpha(0.06f), c.Surface);

            // Right group (right-to-left): User Pill, Mods button, Speed Control chip, Scoring System pill.
            float right = r.Right - padX;

            if (view.UserPill is { } user)
            {
                var userRect = DrawUserPill(p, right, cy, user);
                hits.Add(new SongSelectHit(SongSelectHit.UserPillAction, -1, userRect));
                right = userRect.X - 10f;
            }

            if (view.Mods.Count == 0)
            {
                string mods = Texts.Common.OpenModifiers();
                float modsW = p.Measure(mods, 15f, FontFace.Text, FontWeight.SemiBold) + 28f;
                var modsRect = new RectangleF(right - modsW, cy - 19f, modsW, 38f);
                p.Button(modsRect, mods);
                hits.Add(new SongSelectHit(SongSelectHit.ModsAction, -1, modsRect));
                right = modsRect.X - 10f;
            }
            else
            {
                string modsText = p.Fit(Texts.Sidebar.ModsActive(string.Join(", ", view.Mods)), 170f, 14f, FontFace.Text, FontWeight.SemiBold);
                float modsW = p.Measure(modsText, 14f, FontFace.Text, FontWeight.SemiBold) + 26f;
                var modsRect = new RectangleF(right - modsW, cy - 19f, modsW, 38f);
                p.Fill(modsRect, c.Accent, Math.Min(skin.Shape.Radius, 9f));
                p.TextMiddle(modsText, modsRect.X + modsRect.Width / 2f, cy, 14f, c.OnAccent, FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
                hits.Add(new SongSelectHit(SongSelectHit.ModsAction, -1, modsRect));
                right = modsRect.X - 10f;
            }

            var drawnSpeedChip = DrawSpeedControlChip(p, right, cy, view.PlaybackRatePermille, hits);
            speedChipRect = drawnSpeedChip;
            right = drawnSpeedChip.X - 10f;

            if (view.ScoringPopover is { } pop)
            {
                string label = p.Fit(pop.ActivePillLabel, 196f, 14f, FontFace.Text, FontWeight.SemiBold);
                float labelW = p.Measure(label, 14f, FontFace.Text, FontWeight.SemiBold);
                float pillW = 12f + labelW + 28f;
                var pillRect = new RectangleF(right - pillW, cy - 19f, pillW, 38f);
                p.Panel(pillRect, raised: true);
                if (pop.IsOpen) p.Outline(pillRect, skin.Shape.Radius, 2f, c.Accent);
                p.TextMiddle(label, pillRect.X + 12f, cy, 14f, c.Text, FontFace.Text, FontWeight.SemiBold);
                DrawSmallChevron(p, pillRect.Right - 14f, cy, pop.IsOpen, c.Muted);
                hits.Add(new SongSelectHit(SongSelectHit.RulesetAction, -1, pillRect));
                rulesetPillRect = pillRect;
                right = pillRect.X - 14f;
            }
            else if (!string.IsNullOrWhiteSpace(view.ActiveRulesetLabel))
            {
                float rulesetW = Math.Clamp(p.Measure(view.ActiveRulesetLabel, 15f, FontFace.Text, FontWeight.Medium) + 56f, 150f, 240f);
                var pillRect = new RectangleF(right - rulesetW, cy - 19f, rulesetW, 38f);
                KitControls.DrawDropdown(p, pillRect, view.ActiveRulesetLabel, view.RulesetMenuOpen);
                hits.Add(new SongSelectHit(SongSelectHit.RulesetAction, -1, pillRect));
                rulesetPillRect = pillRect;
                right = pillRect.X - 14f;
            }

            // The tabs take what the right group leaves over once the player has its full width; the player takes the rest.
            float tabRoom = right - left - (MusicPlayerBar.MaxWidth + MusicPlayerBar.EdgeGap * 2f);
            float tabsRight = DrawModeTabs(p, view, left, cy, tabRoom, pillBg, hits);

            if (view.Player is { } model && (model.State != MusicPlayerState.NothingToPlay || model.CanPrevious || model.CanNext))
            {
                // The cover is the art of the song the details show.
                if (model.State != MusicPlayerState.NothingToPlay && model.Cover == null && view.Selected is { } song)
                    model = model with { Cover = new PlayerCover(song.BackgroundPath, song.ArtPending, song.ArtSeed) };
                var area = MusicPlayerBar.PlaceIn(r, tabsRight, right + 10f);
                foreach (var hit in playerBar.Draw(p, area, model, view.PlayerPointer))
                    hits.Add(SongSelectHit.OfPlayer(hit));
            }
        }

        /// <summary>Compact playback speed control chip beside Mods in the Song Select header: <c>[-] 1.00x [+]</c>.</summary>
        private static RectangleF DrawSpeedControlChip(UiPainter p, float right, float cy, int ratePermille, List<SongSelectHit> hits)
        {
            var skin = p.Skin;
            var c = skin.Colours;
            int speed = PlaybackSpeed.NormalizePermille(ratePermille);
            bool modified = !PlaybackSpeed.IsNormal(speed);
            bool canDecrease = speed > PlaybackSpeed.MinPermille;
            bool canIncrease = speed < PlaybackSpeed.MaxPermille;

            const float chipH = 38f;
            const float pad = 2f;
            const float innerH = chipH - pad * 2f;
            const float stepW = 30f;
            const float gap = 2f;
            const float valW = 78f;
            float chipW = pad * 2f + stepW + gap + valW + gap + stepW;
            var chipRect = new RectangleF(right - chipW, cy - chipH / 2f, chipW, chipH);
            float chipRadius = Math.Min(skin.Shape.Radius, 9f);

            p.Panel(chipRect, raised: true);
            Colour4 chipBg = p.PanelFace(raised: true).Fill;
            if (modified)
            {
                chipBg = UiPainter.Over(c.AccentWash(chipBg, 0.18f, c.Text), chipBg);
                p.Fill(UiPainter.Inset(chipRect, 1f), chipBg, Math.Max(0f, chipRadius - 1f));
                p.Outline(chipRect, chipRadius, 1.5f, c.Accent);
            }

            var minusRect = new RectangleF(chipRect.X + pad, chipRect.Y + pad, stepW, innerH);
            var valRect = new RectangleF(minusRect.Right + gap, chipRect.Y + pad, valW, innerH);
            var plusRect = new RectangleF(valRect.Right + gap, chipRect.Y + pad, stepW, innerH);

            Colour4 disabledColour = UiPainter.Over(c.Faint.MultiplyAlpha(0.38f), chipBg);
            Colour4 minusColour = canDecrease ? c.Text : disabledColour;
            Colour4 plusColour = canIncrease ? c.Text : disabledColour;

            const float iconSpan = 12f;
            const float iconBar = 2.2f;
            float minusCx = minusRect.X + minusRect.Width / 2f;
            p.Fill(new RectangleF(minusCx - iconSpan / 2f, cy - iconBar / 2f, iconSpan, iconBar), minusColour, iconBar / 2f);

            string speedLabel = ModWords.FormatSpeed(speed);
            Colour4 valueColour = modified ? c.AccentOn(chipBg, UiContrastCheck.NormalText) : c.Text;
            if (modified)
            {
                float textW = p.Measure(speedLabel, 14f, FontFace.Mono, FontWeight.Bold, tabular: true);
                const float iconSize = 12f;
                const float iconGap = 5f;
                float startX = valRect.X + (valRect.Width - (textW + iconGap + iconSize)) / 2f;
                p.TextMiddle(speedLabel, startX, cy, 14f, valueColour, FontFace.Mono, FontWeight.Bold, TextAlign.Left, tabular: true);
                p.RetryIcon(startX + textW + iconGap + iconSize / 2f, cy, iconSize, valueColour);
            }
            else
            {
                p.TextMiddle(speedLabel, valRect.X + valRect.Width / 2f, cy, 14f, valueColour, FontFace.Mono, FontWeight.Bold, TextAlign.Centre, tabular: true);
            }

            float plusCx = plusRect.X + plusRect.Width / 2f;
            p.Fill(new RectangleF(plusCx - iconSpan / 2f, cy - iconBar / 2f, iconSpan, iconBar), plusColour, iconBar / 2f);
            p.Fill(new RectangleF(plusCx - iconBar / 2f, cy - iconSpan / 2f, iconBar, iconSpan), plusColour, iconBar / 2f);

            hits.Add(new SongSelectHit(SongSelectHit.SpeedChipAreaAction, -1, chipRect));
            hits.Add(new SongSelectHit(SongSelectHit.SpeedDecreaseAction, -1, minusRect));
            hits.Add(new SongSelectHit(SongSelectHit.SpeedResetAction, -1, valRect));
            hits.Add(new SongSelectHit(SongSelectHit.SpeedIncreaseAction, -1, plusRect));
            return chipRect;
        }

        private static void DrawSpeedControlTooltip(UiPainter p, RectangleF anchor, int ratePermille, float canvasWidth)
        {
            var c = p.Skin.Colours;
            int speed = PlaybackSpeed.NormalizePermille(ratePermille);
            string tip = speed <= PlaybackSpeed.MinPermille
                ? Texts.Sidebar.SpeedMinimumTip(ModWords.FormatSpeed(PlaybackSpeed.MinPermille))
                : speed >= PlaybackSpeed.MaxPermille
                    ? Texts.Sidebar.SpeedMaximumTip(ModWords.FormatSpeed(PlaybackSpeed.MaxPermille))
                    : !PlaybackSpeed.IsNormal(speed)
                        ? Texts.Sidebar.SpeedResetTip(ModWords.FormatSpeed(PlaybackSpeed.DefaultPermille))
                        : Texts.Sidebar.SpeedStepTip();

            const float fontSize = 14f;
            const float padX = 11f;
            const float tipH = 28f;
            float tipW = p.Measure(tip, fontSize, FontFace.Text, FontWeight.SemiBold) + padX * 2f;
            float tipX = Math.Clamp(anchor.X + (anchor.Width - tipW) / 2f, MenuRail.Width + 12f, Math.Max(MenuRail.Width + 12f, canvasWidth - 12f - tipW));
            var tipRect = new RectangleF(tipX, anchor.Bottom + 6f, tipW, tipH);
            KitControls.TooltipBox(p, tipRect);
            p.TextMiddle(tip, tipRect.X + padX, tipRect.Y + tipRect.Height / 2f, fontSize, c.Surface, FontFace.Text, FontWeight.SemiBold);
        }

        /// <summary>The player's pill at the right of a header, ending at <paramref name="right"/>; returns where it was drawn.</summary>
        internal static RectangleF DrawUserPill(UiPainter p, float right, float cy, SongSelectUserPill user)
        {
            var c = p.Skin.Colours;
            string name = p.Fit(user.DisplayName, 168f, 14f, FontFace.Text, FontWeight.SemiBold);
            string sub = p.Fit(user.ModeAndRatingSubtitle, 168f, 14f, FontFace.Mono, FontWeight.Medium);
            float textW = Math.Max(p.Measure(name, 14f, FontFace.Text, FontWeight.SemiBold), p.Measure(sub, 14f, FontFace.Mono, FontWeight.Medium));
            float userW = 5f + 32f + 9f + textW + 14f;
            var userRect = new RectangleF(right - userW, cy - 21f, userW, 42f);
            p.Fill(userRect, c.Raised, 21f);
            p.Outline(userRect, 21f, 1f, c.Edge);
            var avatarRect = new RectangleF(userRect.X + 5f, cy - 16f, 32f, 32f);
            p.PlayerAvatar(avatarRect, user.AvatarName ?? user.DisplayName, user.AvatarPath, user.AvatarWriteTicks, 16f);
            if (user.IsSignedIn)
            {
                float dotX = avatarRect.Right - 4f;
                float dotY = avatarRect.Bottom - 4f;
                var emerald = UiColourMath.ReadableOn(Colour4.FromHex("#10B981"), UiContrastCheck.LargeTextAndShapes, c.Raised);
                p.Circle(dotX, dotY, 5.5f, c.Raised);
                p.Circle(dotX, dotY, 3.8f, emerald);
            }
            float ux = userRect.X + 46f;
            p.Text(name, ux, userRect.Y + 4f, 14f, c.Text, FontFace.Text, FontWeight.SemiBold);
            p.Text(sub, ux, userRect.Y + 21f, 14f, c.Muted, FontFace.Mono, FontWeight.Medium);
            return userRect;
        }

        private const float ModeTabHeight = 32f;
        private const float ModeTabPadding = 3f;
        private const float ModeTabGap = 2f;
        private const float ModeTabTextPad = 22f;
        private const float ModeTabChevron = 14f;
        private const float ModeMenuWidth = 250f;
        private const float ModeMenuRowHeight = 36f;
        private const float ModeMenuHeadingHeight = 28f;
        private const float ModeMenuPadding = 6f;

        // A mode's name is read from the mode as it is drawn; the view's labels are for tabs that stand for no mode.
        private static string TabName(SongSelectView view, int tab) =>
            view.ModeTabs is { } modes && tab < modes.Count ? modes[tab].Label : view.Tabs[tab];

        // A tab with a layout or RhythmTyper variation menu carries a small arrow.
        private static bool HasTabMenu(SongSelectView view, int tab) =>
            view.ModeTabs is { } modes && tab < modes.Count && modes[tab].HasTabMenu;

        /// <summary>Draws the mode tabs from <paramref name="left"/>; returns where they end, or <paramref name="left"/> without tabs.</summary>
        private static float DrawModeTabs(
            UiPainter p, SongSelectView view, float left, float cy, float room, Colour4 pillBg, List<SongSelectHit> hits)
        {
            var c = p.Skin.Colours;
            var tabs = view.Tabs;
            if (tabs.Count == 0) return left;

            int activeTab = Math.Clamp(view.ActiveTabIndex, 0, tabs.Count - 1);
            var widths = new float[tabs.Count];
            for (int i = 0; i < tabs.Count; i++)
                widths[i] = p.Measure(TabName(view, i), 15f, FontFace.Text, FontWeight.SemiBold) + ModeTabTextPad
                    + (HasTabMenu(view, i) ? ModeTabChevron : 0f);
            string moreLabel = Texts.Sidebar.ShowOtherModes();
            float moreWidth = p.Measure(moreLabel, 15f, FontFace.Text, FontWeight.SemiBold) + ModeTabTextPad + ModeTabChevron;
            // Without the modes behind the labels there is nothing to say which tabs to keep, so all are shown.
            var split = KeymodeTabOverflow.Split(widths, view.ModeTabs ?? Array.Empty<SongSelectKeymodeTab>(), activeTab,
                ModeTabGap, ModeTabPadding * 2f, moreWidth, view.ModeTabs == null ? float.MaxValue : room);
            bool overflow = split.More.Count > 0;

            float total = ModeTabPadding * 2f + Math.Max(0, split.Shown.Count - 1) * ModeTabGap + (overflow ? ModeTabGap + moreWidth : 0f);
            foreach (int i in split.Shown) total += widths[i];
            var strip = new RectangleF(left, cy - (ModeTabHeight + ModeTabPadding * 2f) / 2f, total, ModeTabHeight + ModeTabPadding * 2f);
            p.Fill(strip, pillBg, 10f);
            p.Outline(strip, 10f, 1f, c.Edge);

            float x = strip.X + ModeTabPadding;
            foreach (int i in split.Shown)
            {
                bool active = i == activeTab;
                var tabRect = new RectangleF(x, strip.Y + ModeTabPadding, widths[i], ModeTabHeight);
                if (active) p.Fill(tabRect, c.Accent, 7f);
                var tabColour = active ? c.OnAccent : c.Muted;
                bool hasMenu = HasTabMenu(view, i);
                float nameMiddle = tabRect.X + (tabRect.Width - (hasMenu ? ModeTabChevron : 0f)) / 2f;
                p.TextMiddle(TabName(view, i), nameMiddle, cy, 15f, tabColour, FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
                if (hasMenu)
                    DrawSmallChevron(p, tabRect.Right - ModeTabTextPad / 2f - 4f, cy, active && view.ModeMenuOpen && view.ModeMenuLayouts, tabColour);
                hits.Add(new SongSelectHit(SongSelectHit.TabAction, i, tabRect));
                x += widths[i] + ModeTabGap;
            }

            if (overflow)
            {
                var more = new RectangleF(x, strip.Y + ModeTabPadding, moreWidth, ModeTabHeight);
                bool moreOpen = view.ModeMenuOpen && !view.ModeMenuLayouts;
                if (moreOpen) p.Fill(more, UiPainter.Over(c.Text.MultiplyAlpha(0.10f), pillBg), 7f);
                // The wash of the open tab takes too much contrast from muted text.
                var moreColour = moreOpen ? c.Text : c.Muted;
                p.TextMiddle(moreLabel, more.X + ModeTabTextPad / 2f, cy, 15f, moreColour, FontFace.Text, FontWeight.SemiBold);
                DrawSmallChevron(p, more.Right - ModeTabTextPad / 2f - 4f, cy, moreOpen, moreColour);
                hits.Add(new SongSelectHit(SongSelectHit.ModeMoreAction, -1, more));
            }
            return strip.Right;
        }

        // One line of a list of modes: a tab, one of the layouts or RhythmTyper variations of a tab, a switch of what
        // the one in use shows, or a heading over such lines.
        private readonly record struct ModeLine(int Tab, KeymodeKey? Layout, string Name, string Note,
            bool Chosen = false, bool Heading = false, bool? On = null, TypingVariation? Typing = null);

        /// <summary>
        /// The list open under the header. Behind the More tab it holds every mode without a tab of its own, with how many
        /// songs it has; the layouts of one with several stand under a heading. Under the chosen tab it holds that tab's
        /// layouts, then the switches of the other layouts whose charts the one in use can show.
        /// </summary>
        private static void DrawModeMenu(UiPainter p, SongSelectView view, float height, List<SongSelectHit> hits)
        {
            var c = p.Skin.Colours;
            if (view.ModeTabs is not { } modes) return;
            int active = Math.Clamp(view.ActiveTabIndex, 0, Math.Max(0, view.Tabs.Count - 1));
            RectangleF? anchor = null;
            var shown = new HashSet<int>();
            foreach (var hit in hits)
            {
                if (hit.Action == SongSelectHit.TabAction)
                {
                    shown.Add(hit.Index);
                    if (view.ModeMenuLayouts && hit.Index == active) anchor = hit.Rect;
                }
                else if (!view.ModeMenuLayouts && hit.Action == SongSelectHit.ModeMoreAction) anchor = hit.Rect;
            }
            if (anchor is not { } from) return;

            var lines = new List<ModeLine>();
            void AddLayouts(int tab)
            {
                foreach (var layout in modes[tab].Layouts!)
                    lines.Add(new ModeLine(tab, layout, TextNames.Mode(layout), "", Chosen: layout == modes[tab].Keymode));
            }
            if (view.ModeMenuLayouts)
            {
                if (active < modes.Count && modes[active].HasLayouts)
                {
                    AddLayouts(active);
                    if (modes[active].AlsoShow is { Count: > 0 } others)
                    {
                        lines.Add(new ModeLine(active, null, Texts.Sidebar.AlsoShow(), "", Heading: true));
                        foreach (var other in others)
                            lines.Add(new ModeLine(active, other.Layout, TextNames.Mode(other.Layout), "", On: other.On));
                    }
                }
                else if (active < modes.Count && modes[active].TypingVariations is { Count: > 1 } variations)
                {
                    foreach (var entry in variations)
                    {
                        lines.Add(new ModeLine(
                            active,
                            null,
                            TextNames.TypingVariation(entry.Variation),
                            Texts.SongSelect.DifficultyCount(entry.ChartCount),
                            Chosen: entry.Variation == modes[active].TypingChoice,
                            Typing: entry.Variation));
                    }
                    if (modes[active].TypingAlsoShow is { Count: > 0 } typingOthers)
                    {
                        lines.Add(new ModeLine(active, null, Texts.Sidebar.AlsoShow(), "", Heading: true));
                        foreach (var other in typingOthers)
                        {
                            lines.Add(new ModeLine(
                                active,
                                null,
                                TextNames.TypingVariation(other.Variation),
                                Texts.SongSelect.DifficultyCount(other.ChartCount),
                                On: other.On,
                                Typing: other.Variation));
                        }
                    }
                }
            }
            else
            {
                for (int i = 0; i < modes.Count && i < view.Tabs.Count; i++)
                {
                    if (shown.Contains(i)) continue;
                    string songs = Texts.Common.SongCount(modes[i].SongCount);
                    if (!modes[i].HasLayouts)
                    {
                        lines.Add(new ModeLine(i, null, TabName(view, i), songs));
                        continue;
                    }
                    lines.Add(new ModeLine(i, null, Texts.Sidebar.LanesHeading(modes[i].Keymode.KeyCount), songs, Heading: true));
                    AddLayouts(i);
                }
            }
            if (lines.Count == 0) return;

            static float HeightOf(ModeLine line) => line.Heading ? ModeMenuHeadingHeight : ModeMenuRowHeight;
            float top = from.Bottom + 10f;
            float natural = 0f;
            foreach (var line in lines) natural += HeightOf(line);
            // A very long list packs its lines closer, so it ends above the bottom of the screen.
            float packed = Math.Min(1f, (height - top - p.Skin.Shape.Margin - ModeMenuPadding * 2f) / natural);
            var list = new RectangleF(from.X, top, ModeMenuWidth, natural * packed + ModeMenuPadding * 2f);
            p.Shadow(list, 12f, 18f, 0.24f, 6f);
            p.Fill(list, c.Surface, 12f);
            p.Outline(list, 12f, 1f, c.Edge);
            hits.Add(new SongSelectHit(SongSelectHit.ModeMenuAreaAction, -1, list));

            float y = list.Y + ModeMenuPadding;
            int row = 0;
            foreach (var line in lines)
            {
                var rect = new RectangleF(list.X + ModeMenuPadding, y, list.Width - ModeMenuPadding * 2f, HeightOf(line) * packed);
                float middle = rect.Y + rect.Height / 2f;
                y += rect.Height;
                if (line.Heading)
                {
                    float headingRight = line.Note.Length > 0
                        ? rect.Right - 12f - p.Measure(line.Note, 14f, FontFace.Text, FontWeight.Medium) - 10f
                        : rect.Right - 12f;
                    string headingName = p.Fit(line.Name, Math.Max(0f, headingRight - (rect.X + 12f)), 14f, FontFace.Text, FontWeight.SemiBold);
                    p.TextMiddle(headingName, rect.X + 12f, middle, 14f, c.Muted, FontFace.Text, FontWeight.SemiBold);
                    if (line.Note.Length > 0)
                        p.TextMiddle(line.Note, rect.Right - 12f, middle, 14f, c.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Right);
                    continue;
                }
                if (row == view.ModeMenuHighlight) p.Fill(rect, UiPainter.Over(c.Text.MultiplyAlpha(0.10f), c.Surface), 8f);
                // Behind More the layouts stand in from the modes, under their heading.
                float indent = !view.ModeMenuLayouts && line.Layout != null ? 24f : 12f;
                float noteRight = view.ModeMenuLayouts ? rect.Right - 36f : rect.Right - 12f;
                float nameRight = line.On != null || line.Chosen || view.ModeMenuLayouts ? rect.Right - 36f : rect.Right - 12f;
                if (line.Note.Length > 0)
                    nameRight = Math.Min(nameRight, noteRight - p.Measure(line.Note, 14f, FontFace.Text, FontWeight.Medium) - 10f);
                string name = p.Fit(line.Name, Math.Max(0f, nameRight - (rect.X + indent)), 15f, FontFace.Text, FontWeight.SemiBold);
                p.TextMiddle(name, rect.X + indent, middle, 15f, c.Text, FontFace.Text, FontWeight.SemiBold);
                if (line.Note.Length > 0)
                    p.TextMiddle(line.Note, noteRight, middle, 14f, c.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Right);
                if (line.On is bool on) DrawSwitchBox(p, new RectangleF(rect.Right - 26f, middle - 8f, 16f, 16f), on);
                else if (line.Chosen) p.Fill(new RectangleF(rect.Right - 20f, middle - 4f, 8f, 8f), c.Accent, 4f);
                hits.Add(line.On == null
                    ? new SongSelectHit(SongSelectHit.ModeChoiceAction, line.Tab, rect, line.Typing == null ? (line.Layout ?? modes[line.Tab].Keymode) : null, line.Typing)
                    : new SongSelectHit(SongSelectHit.ModeToggleAction, line.Tab, rect, line.Layout, line.Typing));
                row++;
            }
        }

        // A box that is filled and ticked while its switch is on, unlike the dot that marks the one layout in use.
        private static void DrawSwitchBox(UiPainter p, RectangleF box, bool on)
        {
            var c = p.Skin.Colours;
            if (!on)
            {
                p.Outline(box, 4f, 1.5f, c.Muted);
                return;
            }
            p.Fill(box, c.Accent, 4f);
            var low = new Vector2(box.X + box.Width * 0.42f, box.Y + box.Height * 0.72f);
            p.Triangle(new Vector2(box.X + box.Width * 0.18f, box.Y + box.Height * 0.48f), low,
                new Vector2(box.X + box.Width * 0.42f, box.Y + box.Height * 0.52f), c.OnAccent);
            p.Triangle(low, new Vector2(box.X + box.Width * 0.84f, box.Y + box.Height * 0.3f),
                new Vector2(box.X + box.Width * 0.42f, box.Y + box.Height * 0.52f), c.OnAccent);
        }

        private static void DrawSmallChevron(UiPainter p, float cx, float cy, bool up, Colour4 colour)
        {
            float hw = 4.5f, hh = 3f;
            if (up) p.Triangle(new Vector2(cx, cy - hh), new Vector2(cx - hw, cy + hh), new Vector2(cx + hw, cy + hh), colour);
            else p.Triangle(new Vector2(cx, cy + hh), new Vector2(cx - hw, cy - hh), new Vector2(cx + hw, cy - hh), colour);
        }

        private static void DrawScoringPopover(
            UiPainter p, VeldridRenderer renderer, RectangleF anchor, ScoringPopoverView pop, float width, float height, List<SongSelectHit> hits)
        {
            var c = p.Skin.Colours;
            float margin = p.Skin.Shape.Margin;
            float popW = 448f;
            float pad = 12f;
            ScoringPopoverTab tab = ScoringPopoverView.SanitizeTab(pop.ActiveTab, pop.IsRhythmTyperMode);

            float bodyH = tab switch
            {
                ScoringPopoverTab.OfficialRt => 168f,
                ScoringPopoverTab.OsuMania => 136f,
                _ => 106f
            };
            float popH = Math.Min(MaxScoringPopoverHeight, pad + 22f + 8f + 34f + 10f + bodyH + 10f + 34f + pad);
            float popX = Math.Clamp(anchor.X + (anchor.Width - popW) / 2f, margin, Math.Max(margin, width - margin - popW));
            float popY = Math.Min(anchor.Bottom + 8f, Math.Max(PersistentHeaderHeight + 4f, height - margin - 52f - popH));
            var popRect = new RectangleF(popX, popY, popW, popH);

            p.Shadow(popRect, 14f, 18f, 0.24f, 6f);
            p.Fill(popRect, c.Surface, 14f);
            p.Outline(popRect, 14f, 1f, c.Edge);
            hits.Add(new SongSelectHit(SongSelectHit.ScoringPopoverAreaAction, -1, popRect));

            float x = popRect.X + pad;
            float innerW = popRect.Width - pad * 2f;
            float y = popRect.Y + pad;

            p.TextMiddle(Texts.Sidebar.JudgingRules(), x, y + 11f, 15f, c.Text, FontFace.Text, FontWeight.Bold);
            p.TextMiddle(Texts.Sidebar.JudgingRulesCount(pop.ActiveModeLabel, pop.TotalInstalledCount), x + innerW, y + 11f, 14f, c.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Right);
            y += 30f;

            // Segmented tab bar, one tab per family of built-in rules.
            var segTabs = pop.IsRhythmTyperMode
                ? new[]
                {
                    (ScoringPopoverTab.RhythmJudge, Texts.Sidebar.ShowRhythmJudgeRules()),
                    (ScoringPopoverTab.OfficialRt, Texts.Sidebar.ShowOfficialRtRules())
                }
                : new[]
                {
                    (ScoringPopoverTab.RhythmJudge, Texts.Sidebar.ShowRhythmJudgeRules()),
                    (ScoringPopoverTab.Etterna, Texts.Sidebar.ShowEtternaRules()),
                    (ScoringPopoverTab.OsuMania, Texts.Sidebar.ShowOsuRules())
                };
            var segBar = new RectangleF(x, y, innerW, 34f);
            p.Fill(segBar, UiPainter.Over(c.Text.MultiplyAlpha(0.06f), c.Surface), 9f);
            float segW = (innerW - 6f - (segTabs.Length - 1) * 4f) / segTabs.Length;
            for (int i = 0; i < segTabs.Length; i++)
            {
                var (segId, segLabel) = segTabs[i];
                bool active = segId == tab;
                var segRect = new RectangleF(x + 3f + i * (segW + 4f), y + 3f, segW, 28f);
                if (active) p.Fill(segRect, c.Raised, 7f);
                string fitSeg = p.Fit(segLabel, segW - 8f, 14f, FontFace.Text, FontWeight.SemiBold);
                p.TextMiddle(fitSeg, segRect.X + segW / 2f, segRect.Y + 14f, 14f, active ? c.Text : c.Muted, FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
                hits.Add(new SongSelectHit(SongSelectHit.ScoringTabAction, (int)segId, segRect));
            }
            y += 42f;

            float footerH = 34f;
            float footerY = popRect.Bottom - pad - footerH;
            if (tab == ScoringPopoverTab.OfficialRt) DrawScoringOfficialRtBody(p, renderer, pop, x, y, innerW, hits);
            else if (tab == ScoringPopoverTab.OsuMania) DrawScoringOsuBody(p, renderer, pop, x, y, innerW, hits);
            else DrawScoringLevelBody(p, renderer, pop, tab == ScoringPopoverTab.RhythmJudge, x, y, innerW, hits);

            p.Divider(x, footerY - 5f, innerW);
            string manageText = Texts.Sidebar.OpenAllRulesets(pop.TotalInstalledCount);
            float manageW = p.Measure(manageText, 14f, FontFace.Text, FontWeight.Medium) + 24f;
            var manageRect = new RectangleF(x, footerY, manageW, footerH);
            p.Button(manageRect, manageText);
            hits.Add(new SongSelectHit(SongSelectHit.ScoringManageAllAction, -1, manageRect));

            string done = Texts.Common.FinishViewing();
            float doneW = p.Measure(done, 14f, FontFace.Text, FontWeight.SemiBold) + 28f;
            var doneRect = new RectangleF(x + innerW - doneW, footerY, doneW, footerH);
            p.Button(doneRect, done, primary: true);
            hits.Add(new SongSelectHit(SongSelectHit.ScoringDoneAction, -1, doneRect));
        }

        private static void DrawScoringPopoverBarSlot(UiPainter p, VeldridRenderer renderer, ScoringPopoverView pop, RectangleF barRect)
        {
            if (barRect.Height < 6f) return;
            if (pop.DrawRulesetBar != null)
            {
                pop.DrawRulesetBar(renderer, barRect);
                return;
            }
            var bands = TimingWindowBarRenderer.BuildBands(pop.ActiveRulesetForBar);
            double axisMs = TimingWindowBarRenderer.ComputeProportionalAxisMs(bands);
            TimingWindowBarRenderer.DrawBar(renderer, barRect, bands, axisMs, alpha: 1f, scale: 1f, drawCenterLine: true);
        }

        // The Rhythm Judge and Etterna tabs: a line about the levels, one chip per level and the windows of the chosen one.
        private static void DrawScoringLevelBody(
            UiPainter p, VeldridRenderer renderer, ScoringPopoverView pop, bool isRhythmJudge, float x, float y, float w, List<SongSelectHit> hits)
        {
            var c = p.Skin.Colours;
            string desc = !isRhythmJudge ? Texts.Common.EtternaScoringSummary()
                : pop.RhythmJudgeUnused ? ScoringPopoverView.RhythmJudgeUnusedText
                : Texts.Sidebar.RhythmJudgeLevelsRange();
            p.Text(p.Fit(desc, w, 14f, FontFace.Text, FontWeight.Regular), x, y, 14f, c.Muted);
            y += 22f;

            // Thirteen Rhythm Judge chips fit the row by their numbers alone, as the OD chips do.
            int count = isRhythmJudge ? RhythmJudgeRules.MaxLevel : ScoringPopoverView.EtternaLevels.Length;
            float gap = isRhythmJudge ? 4f : 6f;
            float chipW = (w - gap * (count - 1)) / count;
            for (int i = 0; i < count; i++)
            {
                string label = isRhythmJudge ? (RhythmJudgeRules.MinLevel + i).ToString(Invariant) : Texts.Common.JudgeLevel(JudgeLevels.Min + i);
                bool active = isRhythmJudge
                    ? pop.ActiveRhythmJudgeLevel == RhythmJudgeRules.MinLevel + i
                    : string.Equals(pop.ActiveEtternaLevel, ScoringPopoverView.EtternaLevels[i], StringComparison.OrdinalIgnoreCase);
                var rect = new RectangleF(x + i * (chipW + gap), y, chipW, 30f);
                p.Fill(rect, active ? c.Accent : c.Raised, 7f);
                p.Outline(rect, 7f, 1f, active ? c.Accent : c.Edge);
                p.TextMiddle(label, rect.X + chipW / 2f, rect.Y + 15f, 14f, active ? c.OnAccent : c.Text, FontFace.Mono, FontWeight.Bold, TextAlign.Centre);
                hits.Add(new SongSelectHit(isRhythmJudge ? SongSelectHit.ScoringRhythmJudgeLevelAction : SongSelectHit.ScoringEtternaLevelAction, i, rect));
            }
            y += 38f;

            DrawScoringPopoverBarSlot(p, renderer, pop, new RectangleF(x, y, w, 16f));
            y += 22f;
            if (!string.IsNullOrWhiteSpace(pop.BarLeftCaption))
                p.Text(pop.BarLeftCaption, x, y, 14f, c.Muted, FontFace.Mono, FontWeight.Medium);
            if (!string.IsNullOrWhiteSpace(pop.BarRightCaption))
                p.Text(pop.BarRightCaption, x + w, y, 14f, c.Muted, FontFace.Mono, FontWeight.Medium, TextAlign.Right);
        }

        private static void DrawScoringOsuBody(
            UiPainter p, VeldridRenderer renderer, ScoringPopoverView pop, float x, float y, float w, List<SongSelectHit> hits)
        {
            var c = p.Skin.Colours;
            var autoRect = new RectangleF(x, y, w, 30f);
            p.Fill(autoRect, pop.UseChartOd ? UiPainter.Over(c.AccentWash(c.Surface, 0.14f, c.Text), c.Surface) : c.Raised, 8f);
            p.Outline(autoRect, 8f, 1f, pop.UseChartOd ? c.Accent : c.Edge);
            p.TextMiddle(Texts.Sidebar.ChooseChartOd(), autoRect.X + 10f, autoRect.Y + 15f, 14f, c.Text, FontFace.Text, FontWeight.SemiBold);
            p.TextMiddle(Texts.Common.OdValue(pop.ChartOd.ToString("0.0", Invariant)), autoRect.Right - 10f, autoRect.Y + 15f, 14f, pop.UseChartOd ? c.Text : c.Muted, FontFace.Mono, FontWeight.Bold, TextAlign.Right);
            hits.Add(new SongSelectHit(SongSelectHit.ScoringOsuAutoOdAction, -1, autoRect));
            y += 36f;

            float gap = 4f;
            float chipW = (w - gap * 10f) / 11f;
            for (int od = 0; od <= 10; od++)
            {
                bool active = !pop.UseChartOd && pop.OverrideOd == od;
                var rect = new RectangleF(x + od * (chipW + gap), y, chipW, 28f);
                p.Fill(rect, active ? c.Accent : c.Raised, 6f);
                p.Outline(rect, 6f, 1f, active ? c.Accent : c.Edge);
                p.TextMiddle(od.ToString(Invariant), rect.X + chipW / 2f, rect.Y + 14f, 14f, active ? c.OnAccent : c.Text, FontFace.Mono, FontWeight.Bold, TextAlign.Centre);
                hits.Add(new SongSelectHit(SongSelectHit.ScoringOsuOdAction, od, rect));
            }
            y += 36f;

            DrawScoringPopoverBarSlot(p, renderer, pop, new RectangleF(x, y, w, 16f));
            y += 22f;
            double effOd = ScoringPopoverView.EffectiveOd(pop.UseChartOd, pop.ChartOd, pop.OverrideOd);
            p.Text(ScoringPopoverView.FormatOsuMania300Caption(effOd), x, y, 14f, c.Muted, FontFace.Mono, FontWeight.Medium);
            p.Text(ScoringPopoverView.FormatOsuManiaLnReleaseCaption(effOd), x + w, y, 14f, c.Muted, FontFace.Mono, FontWeight.Medium, TextAlign.Right);
        }

        private static void DrawScoringOfficialRtBody(
            UiPainter p, VeldridRenderer renderer, ScoringPopoverView pop, float x, float y, float w, List<SongSelectHit> hits)
        {
            var c = p.Skin.Colours;
            bool useChartOd = pop.UseChartOd;
            double baseOd = useChartOd
                ? OfficialRtRules.ClampOd(pop.ChartOd)
                : OfficialRtRules.ClampOd(pop.OfficialOverrideOd ?? pop.OverrideOd ?? pop.ChartOd);

            var autoRect = new RectangleF(x, y, w, 30f);
            p.Fill(autoRect, useChartOd ? UiPainter.Over(c.AccentWash(c.Surface, 0.14f, c.Text), c.Surface) : c.Raised, 8f);
            p.Outline(autoRect, 8f, 1f, useChartOd ? c.Accent : c.Edge);
            p.TextMiddle(Texts.Sidebar.ChooseChartOd(), autoRect.X + 10f, autoRect.Y + 15f, 14f, c.Text, FontFace.Text, FontWeight.SemiBold);
            p.TextMiddle(Texts.Common.OdValue(OfficialRtRules.ClampOd(pop.ChartOd).ToString("0.0", Invariant)), autoRect.Right - 10f, autoRect.Y + 15f, 14f, useChartOd ? c.Text : c.Muted, FontFace.Mono, FontWeight.Bold, TextAlign.Right);
            hits.Add(new SongSelectHit(SongSelectHit.ScoringOfficialAutoOdAction, -1, autoRect));
            y += 36f;

            float gap = 4f;
            float chipW = (w - gap * 10f) / 11f;
            for (int od = 0; od <= 10; od++)
            {
                bool active = !useChartOd && Math.Abs(baseOd - od) < 0.05;
                var rect = new RectangleF(x + od * (chipW + gap), y, chipW, 28f);
                p.Fill(rect, active ? c.Accent : c.Raised, 6f);
                p.Outline(rect, 6f, 1f, active ? c.Accent : c.Edge);
                p.TextMiddle(od.ToString(Invariant), rect.X + chipW / 2f, rect.Y + 14f, 14f, active ? c.OnAccent : c.Text, FontFace.Mono, FontWeight.Bold, TextAlign.Centre);
                hits.Add(new SongSelectHit(SongSelectHit.ScoringOfficialOdAction, od, rect));
            }
            y += 34f;

            // Speed scales OD toggle row (on by default, showing live effective OD when speed != 1.00x).
            var toggleRect = new RectangleF(x, y, w, 28f);
            p.Fill(toggleRect, c.Raised, 7f);
            p.Outline(toggleRect, 7f, 1f, c.Edge);
            var boxRect = new RectangleF(toggleRect.X + 8f, toggleRect.Y + 6f, 16f, 16f);
            DrawSwitchBox(p, boxRect, pop.SpeedScalesOd);
            p.TextMiddle(Texts.Sidebar.SpeedScalesOd(), boxRect.Right + 8f, toggleRect.Y + 14f, 14f, c.Text, FontFace.Text, FontWeight.Medium);

            double speed = double.IsFinite(pop.PlaybackSpeed) && pop.PlaybackSpeed > 0.0 ? pop.PlaybackSpeed : 1.0;
            if (pop.SpeedScalesOd && Math.Abs(speed - 1.0) > 0.005)
            {
                double scaledOd = OfficialRtRules.EffectiveOd(baseOd, speed, speedScalesOd: true);
                string speedLabel = $"{speed.ToString("0.00", Invariant)}x";
                string preview = Texts.Sidebar.SpeedScaledOdPreview(speedLabel, scaledOd.ToString("0.0", Invariant));
                p.TextMiddle(preview, toggleRect.Right - 10f, toggleRect.Y + 14f, 14f, c.AccentOn(c.Raised, UiContrastCheck.NormalText), FontFace.Mono, FontWeight.SemiBold, TextAlign.Right);
            }
            hits.Add(new SongSelectHit(SongSelectHit.ScoringOfficialSpeedScalesOdAction, -1, toggleRect));
            y += 34f;

            var officialBar = OfficialRtRules.Preset(baseOd, speed, pop.SpeedScalesOd);
            var bands = TimingWindowBarRenderer.BuildBands(officialBar);
            double axisMs = TimingWindowBarRenderer.ComputeProportionalAxisMs(bands);
            TimingWindowBarRenderer.DrawBar(renderer, new RectangleF(x, y, w, 16f), bands, axisMs, alpha: 1f, scale: 1f, drawCenterLine: true);
            y += 22f;

            var (perfectMs, _, _) = OfficialRtRules.RealTimeWindowsMs(baseOd, speed, pop.SpeedScalesOd);
            double releasePerfectMs = perfectMs * OfficialRtRules.ReleaseWindowScale;
            p.Text(
                Texts.Sidebar.JudgementWindow(Texts.Common.SecondTier(), perfectMs.ToString("0.0", Invariant)),
                x, y, 14f, c.Muted, FontFace.Mono, FontWeight.Medium);
            p.Text(
                Texts.Sidebar.OfficialHoldReleaseWindow(releasePerfectMs.ToString("0.0", Invariant)),
                x + w, y, 14f, c.Muted, FontFace.Mono, FontWeight.Medium, TextAlign.Right);
        }

        private static void DrawStatusBanner(
            UiPainter p, LibraryState state, string title, string detail, float progress, float pad, RectangleF r)
        {
            var skin = p.Skin;
            var c = skin.Colours;
            p.Panel(r, raised: true);
            var inner = UiPainter.Inset(r, pad, 0f);
            if (state == LibraryState.Loading)
            {
                p.Text(title, inner.X, r.Y + 16f, 17f, c.Text, FontFace.Text, FontWeight.SemiBold);
                p.Text(detail, inner.Right, r.Y + 16f, 16f, c.Muted, skin.Type.NumberFace, FontWeight.Medium, TextAlign.Right, true);
                p.Bar(new RectangleF(inner.X, r.Y + 48f, inner.Width, 6f), progress, c.Accent);
                return;
            }
            p.Fill(new RectangleF(r.X, r.Y, 4f, r.Height), c.Danger, Math.Min(2f, skin.Shape.Radius));
            float textMaxWidth = Math.Max(60f, inner.Width - 126f);
            p.Text(p.Fit(title, textMaxWidth, 17f, FontFace.Text, FontWeight.SemiBold), inner.X, r.Y + 15f, 17f, c.Text, FontFace.Text, FontWeight.SemiBold);
            p.Text(p.Fit(detail, textMaxWidth, 15f, FontFace.Text, FontWeight.Regular), inner.X, r.Y + 42f, 15f, c.Muted);
            p.Button(new RectangleF(inner.Right - 110f, r.Y + (r.Height - 40f) / 2f, 110f, 40f), Texts.SongSelect.ShowLoadFault());
        }

        private static void DrawScoresSection(
            UiPainter p, SongSelectView view, bool hasLibrary, float pad, RectangleF r, List<SongSelectHit> hits)
        {
            var skin = p.Skin;
            var c = skin.Colours;
            p.Panel(r);
            var inner = UiPainter.Inset(r, pad, pad * 0.8f);
            p.Label(Texts.SongSelect.ScoreList(), inner.X, inner.Y);

            float viewportTop = inner.Y + 36f;
            float viewportHeight = Math.Max(0f, inner.Bottom - viewportTop);
            var viewportRect = new RectangleF(r.X, viewportTop, r.Width, viewportHeight);
            // Recorded before mode segments and score rows so reverse hit-testing resolves specific controls first.
            hits.Add(new SongSelectHit(SongSelectHit.ScoresAreaAction, -1, viewportRect));

            ScoreListState effectiveState = !hasLibrary && view.State == LibraryState.Loading
                ? ScoreListState.Loading
                : view.ScoreState;
            bool showSpeedToggle = hasLibrary && view.Selected != null;
            bool showModeToggle = hasLibrary && ((effectiveState == ScoreListState.Ready && view.Scores.Count > 0) || view.IsR7Scores);
            string activeSpeedLabel = ModWords.FormatSpeed(PlaybackSpeed.NormalizePermille(view.PlaybackRatePermille));
            if (showModeToggle || showSpeedToggle)
            {
                string playedLabel = Texts.Common.ShowRecordedResult();
                float modeRightEdge = inner.Right;
                // Reserve the Played | R7 toggle slot width so the speed-scope toggle stays fixed across Loading/Empty/Loaded.
                float modeSlotWidth = MeasureModeToggleWidth(p, playedLabel);
                if (showModeToggle)
                {
                    var (_, playedRect, r7Rect) = DrawModeToggle(p, modeRightEdge, inner.Y + 9f, playedLabel, view.IsR7Scores);
                    hits.Add(new SongSelectHit(SongSelectHit.ScoreModePlayedAction, -1, playedRect));
                    hits.Add(new SongSelectHit(SongSelectHit.ScoreModeR7Action, -1, r7Rect));
                }
                if (showSpeedToggle)
                {
                    float speedRightEdge = modeRightEdge - modeSlotWidth - 10f;
                    var (_, speedRect, allRect) = DrawSegmentedToggle(
                        p, speedRightEdge, inner.Y + 9f, activeSpeedLabel, Texts.SongSelect.ScoresAllSpeeds(), view.AllSpeedsScores,
                        leftFace: FontFace.Mono, leftTabular: true, minLeftWidth: 66f);
                    hits.Add(new SongSelectHit(SongSelectHit.ScoreScopeSpeedAction, -1, speedRect));
                    hits.Add(new SongSelectHit(SongSelectHit.ScoreScopeAllAction, -1, allRect));
                }
            }
            else
            {
                p.Text(skin.Label(Texts.SongSelect.ScoresLocal()), inner.Right, inner.Y, 14f, c.Faint, FontFace.Text, FontWeight.Medium, TextAlign.Right);
            }

            if (effectiveState == ScoreListState.Loading)
            {
                int skeletonRows = Math.Min(5, (int)Math.Max(0, Math.Floor(viewportHeight / ScoreRowHeight)));
                float skelRadius = Math.Min(10f, skin.Shape.Radius);
                for (int i = 0; i < skeletonRows; i++)
                {
                    float sy = viewportTop + i * ScoreRowHeight;
                    p.Skeleton(new RectangleF(inner.X, sy + 2f, inner.Width, ScoreRowHeight - 4f), skelRadius);
                }
                return;
            }

            if (effectiveState == ScoreListState.Error)
            {
                string errorText = !string.IsNullOrWhiteSpace(view.ScoreStatusText) ? view.ScoreStatusText : Texts.SongSelect.ScoresUnreadable();
                p.Text(errorText, inner.X + inner.Width / 2f, inner.Y + inner.Height / 2f - 12f, 17f, c.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Centre);
                return;
            }

            if (effectiveState == ScoreListState.Empty || view.Scores.Count == 0)
            {
                if (!string.IsNullOrWhiteSpace(view.ScoreStatusText))
                {
                    p.Text(view.ScoreStatusText, inner.X + inner.Width / 2f, inner.Y + inner.Height / 2f - 12f, 17f, c.Faint, FontFace.Text, FontWeight.Regular, TextAlign.Centre);
                    return;
                }
                if (showSpeedToggle && !view.AllSpeedsScores)
                {
                    string emptyAtSpeed = Texts.SongSelect.ScoresEmptyAtSpeed(activeSpeedLabel);
                    float bodyCenterY = viewportTop + viewportHeight / 2f;
                    if (viewportHeight >= 90f)
                    {
                        p.Text(emptyAtSpeed, inner.X + inner.Width / 2f, bodyCenterY - 30f, 17f, c.Muted, FontFace.Text, FontWeight.Regular, TextAlign.Centre);
                        string showAllLabel = Texts.SongSelect.ShowAllSpeeds();
                        float btnWidth = p.Measure(showAllLabel, 16f, FontFace.Text, FontWeight.Medium) + 36f;
                        var btnRect = new RectangleF(inner.X + (inner.Width - btnWidth) / 2f, bodyCenterY + 4f, btnWidth, 38f);
                        p.Button(btnRect, showAllLabel);
                        hits.Add(new SongSelectHit(SongSelectHit.ScoreShowAllSpeedsAction, -1, btnRect));
                    }
                    else
                    {
                        p.Text(emptyAtSpeed, inner.X + inner.Width / 2f, inner.Y + inner.Height / 2f - 12f, 17f, c.Muted, FontFace.Text, FontWeight.Regular, TextAlign.Centre);
                    }
                    return;
                }
                p.Text(Texts.SongSelect.ScoresEmpty(), inner.X + inner.Width / 2f, inner.Y + inner.Height / 2f - 12f, 17f, c.Faint, FontFace.Text, FontWeight.Regular, TextAlign.Centre);
                return;
            }

            DrawScoreRows(p, view, inner, viewportRect, hits);
        }

        private static void DrawScoreRows(
            UiPainter p, SongSelectView view, RectangleF inner, RectangleF viewportRect, List<SongSelectHit> hits)
        {
            var skin = p.Skin;
            var c = skin.Colours;
            float viewportTop = viewportRect.Y;
            float viewportHeight = viewportRect.Height;
            float contentHeight = view.Scores.Count * ScoreRowHeight;
            bool hasScrollbar = contentHeight > viewportHeight + 0.5f;
            float maxScroll = Math.Max(0f, contentHeight - viewportHeight);
            float rawScroll = float.IsFinite(view.ScoreScrollOffset) ? view.ScoreScrollOffset : 0f;
            float scrollOffset = Math.Clamp(rawScroll, 0f, maxScroll);
            float rowRight = hasScrollbar ? inner.Right - 16f : inner.Right;
            float rowWidth = Math.Max(0f, rowRight - inner.X);

            float cardRadius = Math.Min(10f, skin.Shape.Radius);

            p.Renderer.PushScissor(viewportRect);
            for (int i = 0; i < view.Scores.Count; i++)
            {
                float rowTop = viewportTop + i * ScoreRowHeight - scrollOffset;
                if (rowTop + ScoreRowHeight <= viewportTop) continue;
                if (rowTop >= viewportRect.Bottom) break;

                var cardRect = new RectangleF(inner.X, rowTop + 2f, rowWidth, ScoreRowHeight - 4f);
                if (cardRect.Width <= 0f || cardRect.Height <= 0f) continue;

                DrawScoreCard(p, view, view.Scores[i], i, cardRect, cardRadius);

                if (!view.ScoresStale)
                {
                    var clickable = new RectangleF(cardRect.X, rowTop, cardRect.Width, ScoreRowHeight).Intersect(viewportRect);
                    if (clickable.Height > 0f)
                        hits.Add(new SongSelectHit(SongSelectHit.ScoreAction, i, clickable));
                }
            }
            p.Renderer.PopScissor();

            if (hasScrollbar && viewportHeight > 0f && maxScroll > 0f)
            {
                var track = new RectangleF(inner.Right - 6f, viewportTop, 6f, viewportHeight);
                p.Fill(track, UiPainter.Over(c.Text.MultiplyAlpha(0.10f), p.PanelFace().Fill), 3f);
                float thumbHeight = Math.Clamp(viewportHeight * viewportHeight / contentHeight, Math.Min(28f, viewportHeight), viewportHeight);
                float thumbY = track.Y + (track.Height - thumbHeight) * (scrollOffset / maxScroll);
                p.Fill(new RectangleF(track.X, thumbY, track.Width, thumbHeight), c.Muted, 3f);
            }
        }

        private static void DrawScoreCard(
            UiPainter p, SongSelectView view, ScoreRow s, int rankIndex, RectangleF cardRect, float cardRadius)
        {
            var skin = p.Skin;
            var c = skin.Colours;
            float cy = cardRect.Y + cardRect.Height / 2f;

            p.Fill(cardRect, c.Raised, cardRadius);
            if (s.IsOwnPlay)
            {
                var washRect = new RectangleF(cardRect.X, cardRect.Y, cardRect.Width * 0.45f, cardRect.Height);
                p.HorizontalGradient(washRect, c.AccentWash(c.Raised, 0.10f, c.Muted), c.Accent.MultiplyAlpha(0f), cardRadius);
                p.Fill(new RectangleF(cardRect.X, cardRect.Y, 4f, cardRect.Height), c.Accent, Math.Min(2f, cardRadius));
            }
            p.Outline(cardRect, cardRadius, 1f, c.Edge);

            string playerName = string.IsNullOrWhiteSpace(s.PlayerName) ? Texts.Common.PlayerUnnamed() : s.PlayerName.Trim();
            string whenText = string.IsNullOrWhiteSpace(s.When) ? Texts.Common.DateMissing() : s.When;
            // Not a number is a play that shows no result, so it has no score either.
            bool noResult = double.IsNaN(s.Accuracy);
            double safeAcc = double.IsFinite(s.Accuracy) ? Math.Clamp(s.Accuracy, 0.0, 100.0) : 0.0;
            string accText = noResult ? "--" : Texts.Common.PercentValue(safeAcc.ToString("0.00", Invariant));
            string scoreText = noResult ? "--" : Thousands(s.Score);

            p.TextMiddle($"#{rankIndex + 1}", cardRect.X + 20f, cy, 14f, s.IsOwnPlay ? c.Text : c.Muted, FontFace.Mono, FontWeight.Medium, TextAlign.Centre, tabular: true);
            p.PlayerAvatar(new RectangleF(cardRect.X + 38f, cy - 19f, 38f, 38f), playerName, s.AvatarPath, s.AvatarWriteTicks, Math.Min(8f, cardRadius));

            var gradeRect = new RectangleF(cardRect.Right - 44f, cy - 19f, 36f, 38f);
            float gradeRadius = skin.Shape.Style == SurfaceStyle.Hairline ? Math.Min(4f, cardRadius) : Math.Min(8f, cardRadius);
            bool topGrade = s.Grade is "SS" or "S";
            p.Fill(gradeRect, topGrade ? c.Accent : UiPainter.Over(c.Text.MultiplyAlpha(0.09f), c.Surface), gradeRadius);
            p.TextMiddle(string.IsNullOrWhiteSpace(s.Grade) ? "-" : TextNames.Grade(s.Grade), gradeRect.X + gradeRect.Width / 2f, cy, 18f, topGrade ? c.OnAccent : c.Text, FontFace.Display, FontWeight.Bold, TextAlign.Centre);

            float textX = cardRect.X + 86f;
            float statsLeft = DrawScoreCardStats(p, view, s, accText, scoreText, cardRect, cy, textX, gradeRect.X - 10f, out bool drewEarlierChip);
            whenText = FormatScoreCardWhenText(whenText, s.IsEarlierReading, drewEarlierChip);
            float availWidth = Math.Max(60f, statsLeft - textX - 10f);
            if (p.FittedGlyph(playerName, availWidth, 16f, FontFace.Text, FontWeight.SemiBold) is { } nameGlyph)
                p.DrawGlyph(nameGlyph, textX, cardRect.Y + 7f, UiPainter.TextAnchor.Top, c.Text);
            if (p.FittedGlyph(whenText, availWidth, 14f, FontFace.Text, FontWeight.Regular) is { } whenGlyph)
                p.DrawGlyph(whenGlyph, textX, cardRect.Y + 29f, UiPainter.TextAnchor.Top, c.Muted);
        }

        internal static bool EarlierReadingChipFits(float cardWidth, float chipRight, float textX, float earlierChipWidth) =>
            cardWidth >= 460f && chipRight - earlierChipWidth >= textX + 110f;

        internal static string FormatScoreCardWhenText(string whenText, bool isEarlierReading, bool drewEarlierChip) =>
            isEarlierReading && !drewEarlierChip ? $"{whenText} · {Texts.SongSelect.EarlierReading()}" : whenText;

        private static float DrawScoreCardStats(
            UiPainter p, SongSelectView view, ScoreRow s, string accText, string scoreText, RectangleF cardRect, float cy, float textX,
            float scoreRight, out bool drewEarlierChip)
        {
            drewEarlierChip = false;
            var skin = p.Skin;
            var c = skin.Colours;
            if (cardRect.Width < 460f)
            {
                float narrowScoreW = p.Text(scoreText, scoreRight, cardRect.Y + 6f, 18f, c.Text, skin.Type.NumberFace, FontWeight.Bold, TextAlign.Right, tabular: true);
                float narrowAccW = p.Text(accText, scoreRight, cardRect.Y + 28f, 14f, c.Muted, skin.Type.NumberFace, FontWeight.Medium, TextAlign.Right, tabular: true);
                return scoreRight - Math.Max(narrowScoreW, narrowAccW);
            }

            float scoreWidth = p.TextMiddle(scoreText, scoreRight, cy, 18f, c.Text, skin.Type.NumberFace, FontWeight.Bold, TextAlign.Right, tabular: true);
            float accRight = scoreRight - Math.Max(104f, scoreWidth) - 18f;
            float accWidth = p.Text(accText, accRight, cardRect.Y + 7f, 16f, c.Text, skin.Type.NumberFace, FontWeight.SemiBold, TextAlign.Right, tabular: true);
            float comboWidth = p.Text(ComboText(s.MaxCombo), accRight, cardRect.Y + 28f, 15f, c.Muted, skin.Type.NumberFace, FontWeight.Medium, TextAlign.Right, tabular: true);
            float statsLeft = accRight - Math.Max(74f, Math.Max(accWidth, comboWidth));

            float chipRight = statsLeft - 14f;
            if (!string.IsNullOrEmpty(s.Mods))
            {
                float modWidth = p.Measure(s.Mods, 14f, FontFace.Text, FontWeight.SemiBold) + 24f * 0.9f;
                if (chipRight - modWidth >= textX + 140f)
                {
                    chipRight -= modWidth;
                    p.Chip(s.Mods, chipRight, cy - 12f, 24f, c.OnAccent, c.Accent);
                    statsLeft = chipRight;
                    chipRight -= 6f;
                }
            }
            if (!string.IsNullOrEmpty(s.JudgeLabel))
            {
                float judgeWidth = p.Measure(s.JudgeLabel!, 14f, FontFace.Text, FontWeight.SemiBold) + 24f * 0.9f;
                if (chipRight - judgeWidth >= textX + 140f)
                {
                    chipRight -= judgeWidth;
                    p.Chip(s.JudgeLabel!, chipRight, cy - 12f, 24f, c.Text, c.Surface);
                    statsLeft = chipRight;
                    chipRight -= 6f;
                }
            }
            if (s.IsEarlierReading)
            {
                string earlierLabel = Texts.SongSelect.EarlierReading();
                float earlierWidth = p.Measure(earlierLabel, 14f, FontFace.Text, FontWeight.SemiBold) + 24f * 0.9f;
                if (EarlierReadingChipFits(cardRect.Width, chipRight, textX, earlierWidth))
                {
                    chipRight -= earlierWidth;
                    p.Chip(earlierLabel, chipRight, cy - 12f, 24f, c.Muted, c.Surface);
                    statsLeft = chipRight;
                    drewEarlierChip = true;
                }
            }
            return statsLeft;
        }

        /// <summary>
        /// The vertical distance from one list row to the next (row height plus the gap), so a screen can scroll the
        /// list without drawing it.
        /// </summary>
        public static float ListRowPitch(UiSkin skin, bool active) =>
            RowHeight(skin, active) + Math.Max(8f, skin.Shape.Gap * 0.5f) + (skin.Shape.Style == SurfaceStyle.Keycap ? 4f : 0f);

        /// <summary>A song row's height in the skin's list style.</summary>
        // At least 24 px: the list fills its area row by row, so a zero or negative height from a skin would never end.
        private static float RowHeight(UiSkin skin, bool active) => Math.Max(24f, skin.ListStyle switch
        {
            ListStyle.Cover or ListStyle.Banner => skin.RowArt.Height,
            ListStyle.Spotlight => active && skin.RowArt.ActiveHeight > 0f ? skin.RowArt.ActiveHeight : skin.RowArt.Height,
            _ => 84f
        });

        // A band colour closer to the surface than this cannot be read as text; it is darkened until it reaches ReadableTintContrast.
        private const float LostTintContrast = 1.5f;
        private const float ReadableTintContrast = 3f;

        /// <summary>
        /// The colour of a rating's chip, pill dot and tile: its band when it has a value, the skin's muted text colour otherwise.
        /// The top Rhythm Rating band is near white and would vanish on a light surface, so a band that does is darkened.
        /// </summary>
        private static Colour4 RatingTint(UiSkin skin, ShownRating rating)
        {
            if (rating.State != ShownState.Rated) return skin.Colours.Muted;
            var tint = UiSkin.RatingColour(rating);
            var surface = skin.Colours.Surface;
            if (UiColourMath.ContrastRatio(tint, surface) >= LostTintContrast) return tint;
            for (int step = 0; step < 12 && UiColourMath.ContrastRatio(tint, surface) < ReadableTintContrast; step++)
                tint = Colour4.Lerp(tint, new Colour4(0f, 0f, 0f, 1f), 0.15f);
            return tint;
        }

        /// <summary>One song list row in the skin's list style.</summary>
        private static void DrawListRow(UiPainter p, RectangleF row, PreviewChart item, bool active, int playbackRatePermille = PlaybackSpeed.DefaultPermille)
        {
            switch (p.Skin.ListStyle)
            {
                case ListStyle.Cover:
                case ListStyle.Spotlight when active:
                    DrawCoverRow(p, row, item, active, playbackRatePermille);
                    break;
                case ListStyle.Banner:
                    DrawBannerRow(p, row, item, active);
                    break;
                default:
                    DrawPanelRow(p, row, item, active);
                    break;
            }
        }

        /// <summary>A panel row with the map's initial or a thumbnail of its art; compact rows (spotlight) use smaller text.</summary>
        private static void DrawPanelRow(UiPainter p, RectangleF row, PreviewChart item, bool active)
        {
            var skin = p.Skin;
            var c = skin.Colours;
            float cy = row.Y + row.Height / 2f;
            float radius = skin.Shape.Radius;
            bool compact = row.Height < 70f;
            float inset = compact ? 10f : 14f;
            float textX;

            p.Panel(row, raised: active, highlighted: active);

            if (skin.ListStyle == ListStyle.Letter)
            {
                float side = row.Height - inset * 2f - 4f;
                Art(p, new RectangleF(row.X + inset + 2f, row.Y + inset + 2f, side, side), item, Math.Max(0f, radius * 0.6f), compact ? 18f : 24f);
                textX = row.X + inset + side + 20f;
            }
            else
            {
                float h = row.Height - inset * 2f;
                Art(p, new RectangleF(row.X + inset, row.Y + inset, h * 16f / 9f, h), item, Math.Max(0f, radius * 0.5f));
                textX = row.X + inset + h * 16f / 9f + (compact ? 14f : 18f);
            }

            float titleSize = compact ? 17f : 19f, subSize = compact ? 14f : 15f;
            float keymodeReserve = item.Keymode.Mode == GameMode.Vsrg ? 68f : 0f;
            float textWidth = row.Right - textX - 190f - keymodeReserve;
            if (p.FittedGlyph(item.Title, textWidth, titleSize, FontFace.Text, FontWeight.SemiBold) is { } title)
                p.DrawGlyph(title, textX, cy - (compact ? 21f : 25f), UiPainter.TextAnchor.Top, p.PanelText(active));
            if (p.FittedGlyph($"{item.Artist}  ·  {item.Mapper}", textWidth, subSize) is { } artist)
                p.DrawGlyph(artist, textX, cy + (compact ? 1f : 3f), UiPainter.TextAnchor.Top, p.PanelMuted(active));

            // The chip is laid out around its star rating; until that line is ready the chip and the difficulty beside it are left out.
            if (p.GlyphOf(RatingChip(item.Rating), 15f, skin.Type.NumberFace, FontWeight.Bold, tabular: true) is not { } starsGlyph) return;

            var dc = RatingTint(skin, item.Rating);
            bool showsStar = item.Rating.ShowsStar;
            bool onAccent = active && skin.AccentFill;
            var difficulty = p.FittedGlyph(item.Difficulty, 150f, 15f, FontFace.Text, FontWeight.Medium);
            float chipW = starsGlyph.Width + (showsStar ? 40f : 24f);
            var chipRect = new RectangleF(row.Right - 20f - chipW, cy - 14f, chipW, 28f);
            float chipRadius = skin.Shape.Style == SurfaceStyle.Hairline ? 2f : 14f;
            var (under, _) = p.PanelFace(raised: active, highlighted: active);
            // On the accent the chip shades away from the accent text (darker under light text, lighter under
            // dark text), so it adds contrast instead of eating into it.
            var accentChip = UiColourMath.Luminance(c.OnAccent) > 0.5f ? new Colour4(0f, 0f, 0f, 0.22f) : new Colour4(1f, 1f, 1f, 0.32f);
            p.Fill(chipRect, onAccent ? accentChip : UiPainter.Over(dc.MultiplyAlpha(0.18f), under), chipRadius);
            var starColour = onAccent ? c.OnAccent : dc;
            if (showsStar) p.Star(chipRect.X + 16f, cy, 6.5f, starColour);
            p.DrawGlyph(starsGlyph, chipRect.X + (showsStar ? 28f : 12f), cy, UiPainter.TextAnchor.CapitalsMiddle, starColour);
            float diffRight = chipRect.X - 12f;
            if (item.Keymode.Mode == GameMode.Vsrg
                && p.GlyphOf(TextNames.Mode(item.Keymode), 14f, skin.Type.NumberFace, FontWeight.Bold, tabular: true) is { } kmGlyph)
            {
                float kmW = kmGlyph.Width + 18f;
                var kmRect = new RectangleF(chipRect.X - 8f - kmW, cy - 13f, kmW, 26f);
                p.Fill(kmRect, onAccent ? accentChip : c.Accent, chipRadius);
                p.DrawGlyph(kmGlyph, kmRect.X + 9f, cy, UiPainter.TextAnchor.CapitalsMiddle, c.OnAccent);
                diffRight = kmRect.X - 10f;
            }
            if (difficulty != null) p.DrawGlyph(difficulty, diffRight, cy, UiPainter.TextAnchor.CapitalsMiddle, p.PanelMuted(active), TextAlign.Right);
        }

        /// <summary>
        /// A row whose art fills the whole cap under a shade baked into the art (by default a song panel
        /// shade: black at 0.5 behind the text easing to 0.2), with white text over a soft shadow. The lip takes a deep
        /// tone of the art (of the accent on the selected row), so cap and art read as one piece. Tall rows (the
        /// spotlight) get large type.
        /// </summary>
        private static void DrawCoverRow(UiPainter p, RectangleF row, PreviewChart item, bool active, int playbackRatePermille = PlaybackSpeed.DefaultPermille)
        {
            var skin = p.Skin;
            var c = skin.Colours;
            var art = skin.RowArt;
            float radius = skin.Shape.Radius;
            bool onSurface = art.Tone == ShadeTone.Surface;
            // A surface shade is left transparent over the face drawn under the art, because the selected face follows
            // the accent while it blends and a tone baked into the texture would need a new texture every frame.
            Colour4? tone = art.Tone switch
            {
                ShadeTone.Art => UiPainter.Over(new Colour4(0f, 0f, 0f, 0.78f), item.ArtColour),
                ShadeTone.Surface => null,
                _ => new Colour4(0f, 0f, 0f, 1f)
            };
            float depth = p.PanelDepth(active);

            if (active && art.Glow)
            {
                // A soft accent glow around the selected row.
                for (int i = 3; i >= 1; i--)
                {
                    float grow = i * 2.5f;
                    p.Fill(new RectangleF(row.X - grow, row.Y - grow, row.Width + grow * 2f, row.Height + depth + grow * 2f), c.Accent.MultiplyAlpha(0.09f), radius + grow);
                }
            }

            if (depth > 0f)
            {
                var lip = new RectangleF(row.X, row.Y + depth, row.Width, row.Height);
                p.Shadow(lip, radius, 10f, 0.12f, 4f);
                p.Fill(lip, active ? UiPainter.Over(new Colour4(0f, 0f, 0f, 0.28f), c.Accent) : UiPainter.Over(new Colour4(0f, 0f, 0f, 0.6f), item.ArtColour), radius);
            }
            else
            {
                p.Shadow(row, radius, 14f, 0.2f, 4f);
            }

            float brightness = active ? 1f : Math.Clamp(art.InactiveBrightness, 0f, 1f);
            if (onSurface) p.Fill(row, p.PanelFace(raised: active, highlighted: active).Fill, radius);
            if (!p.RowArt(row, item.BackgroundPath, art, tone, radius, brightness))
            {
                var plain = UiPainter.Over(new Colour4(0f, 0f, 0f, 0.45f), item.ArtColour);
                p.Fill(row, new Colour4(plain.R * brightness, plain.G * brightness, plain.B * brightness, 1f), radius);
            }

            if (active)
            {
                // An accent wash from the right and a crisp accent edge mark the selection without hiding the art.
                if (art.Glow) p.HorizontalGradient(new RectangleF(row.X + row.Width * 0.2f, row.Y, row.Width * 0.8f, row.Height), c.Accent.MultiplyAlpha(0f), c.Accent.MultiplyAlpha(0.32f), radius);
                // Off the panel's face the outline runs along shaded art, which is dark in a light theme too.
                p.Outline(row, radius, 2f, onSurface ? c.Accent : c.AccentOn(Colour4.Black));
            }
            if (skin.Shape.Style == SurfaceStyle.Keycap)
                p.Fill(new RectangleF(row.X + radius, row.Y + 1.5f, Math.Max(0f, row.Width - radius * 2f), 1.5f), new Colour4(1f, 1f, 1f, 0.28f));

            var titleColour = onSurface ? p.PanelText(active) : Colour4.White;
            var subColour = onSurface ? p.PanelMuted(active) : new Colour4(1f, 1f, 1f, 0.8f);
            void Draw(TextGlyph? glyph, float x, float top, Colour4 colour)
            {
                if (glyph == null) return;
                if (art.TextShadow && !onSurface) p.ShadowedGlyph(glyph, x, top, colour);
                else p.DrawGlyph(glyph, x, top, UiPainter.TextAnchor.Top, colour);
            }

            if (row.Height >= 140f)
            {
                float x = row.X + 30f;
                float textWidth = row.Width * 0.62f;
                Draw(p.FittedGlyph(item.Title, textWidth, 32f, skin.Type.TitleFace, FontWeight.Bold), x, row.Y + 24f, titleColour);
                Draw(p.FittedGlyph(Texts.SongSelect.RowMaker(item.Artist, item.Mapper), textWidth, 17f, FontFace.Text, FontWeight.Medium), x, row.Y + 68f, subColour);
                float cy = row.Bottom - 34f;
                if (ArtChip(p, x, cy, item, alignRight: false) is not { } chip) return;
                Draw(p.GlyphOf(RowFigures(item, playbackRatePermille), 15f, FontFace.Text, FontWeight.Medium), chip.Right + 16f, cy - 9f, subColour);
                return;
            }

            float mid = row.Y + row.Height / 2f;
            float left = row.X + 26f;
            // The text is cut to the room the chip leaves, so it waits for the chip's lines.
            if (ArtChip(p, row.Right - 20f, mid, item, alignRight: true) is not { } rowChip) return;
            float width = rowChip.X - left - 20f;
            Draw(p.FittedGlyph(item.Title, width, 20f, FontFace.Text, FontWeight.SemiBold), left, mid - 27f, titleColour);
            Draw(p.FittedGlyph($"{item.Artist}  ·  {item.Mapper}", width, 15f, FontFace.Text, FontWeight.Regular), left, mid + 4f, subColour);
        }

        /// <summary>
        /// A cap in the panel's own colour whose right part fades into the map's art (the art's shade is transparent
        /// over the panel's face, so the fade starts seamlessly and follows the face while the accent blends); text
        /// keeps the skin's panel colours, so the row works in light and dark mode alike.
        /// </summary>
        private static void DrawBannerRow(UiPainter p, RectangleF row, PreviewChart item, bool active)
        {
            var skin = p.Skin;
            var art = skin.RowArt;
            float radius = skin.Shape.Radius;
            p.Panel(row, raised: active, highlighted: active);

            var (_, inset) = p.PanelFace(raised: active, highlighted: active);
            var inner = UiPainter.Inset(row, inset);
            float artWidth = inner.Width * Math.Clamp(art.Width, 0.1f, 1f);
            var artRect = new RectangleF(inner.Right - artWidth, inner.Y, artWidth, inner.Height);
            float brightness = active ? 1f : Math.Clamp(art.InactiveBrightness, 0f, 1f);
            p.RowArt(artRect, item.BackgroundPath, art, null, Math.Max(0f, radius - inset), brightness);

            float mid = row.Y + row.Height / 2f;
            float left = row.X + 26f;
            // The text is cut to the room the chip leaves, so it waits for the chip's lines.
            if (ArtChip(p, row.Right - 20f, mid, item, alignRight: true) is not { } chip) return;
            float width = Math.Min(inner.Width - artWidth * 0.55f - 26f, chip.X - left - 20f);
            if (p.FittedGlyph(item.Title, width, 20f, FontFace.Text, FontWeight.SemiBold) is { } title)
                p.DrawGlyph(title, left, mid - 27f, UiPainter.TextAnchor.Top, p.PanelText(active));
            if (p.FittedGlyph($"{item.Artist}  ·  {item.Mapper}", width, 15f) is { } artist)
                p.DrawGlyph(artist, left, mid + 4f, UiPainter.TextAnchor.Top, p.PanelMuted(active));
        }

        /// <summary>
        /// The difficulty name and star rating in a dark chip that stays readable over art; returns the chip, or null (and draws
        /// nothing) while one of its two lines is not ready, since the chip is as wide as they are.
        /// </summary>
        private static RectangleF? ArtChip(UiPainter p, float x, float cy, PreviewChart item, bool alignRight)
        {
            var skin = p.Skin;
            var difficulty = p.FittedGlyph(item.Difficulty, 170f, 15f, FontFace.Text, FontWeight.Medium);
            var starsGlyph = p.GlyphOf(RatingChip(item.Rating), 15f, skin.Type.NumberFace, FontWeight.Bold, tabular: true);
            TextGlyph? kmGlyph = item.Keymode.Mode == GameMode.Vsrg
                ? p.GlyphOf(TextNames.Mode(item.Keymode), 14f, skin.Type.NumberFace, FontWeight.Bold, tabular: true)
                : null;
            if (difficulty == null || starsGlyph == null || (item.Keymode.Mode == GameMode.Vsrg && kmGlyph == null)) return null;

            bool showsStar = item.Rating.ShowsStar;
            float kmBadgeWidth = kmGlyph != null ? kmGlyph.Width + 18f : 0f;
            float kmOffset = kmGlyph != null ? kmBadgeWidth + 6f : 0f;
            float nameWidth = difficulty.Width + 14f;
            float chipWidth = kmOffset + starsGlyph.Width + (showsStar ? 40f : 24f) + nameWidth;
            var chip = new RectangleF(alignRight ? x - chipWidth : x, cy - 14f, chipWidth, 28f);
            float chipRadius = skin.Shape.Style == SurfaceStyle.Hairline ? 2f : 14f;
            // The chip is dark whatever the theme, so a muted text colour of a light theme would sink into it.
            var dc = item.Rating.State == ShownState.Rated ? UiSkin.RatingColour(item.Rating) : Colour4.White.MultiplyAlpha(0.7f);
            p.Fill(chip, new Colour4(0f, 0f, 0f, 0.5f), chipRadius);
            if (kmGlyph != null)
            {
                var kmRect = new RectangleF(chip.X + 2f, chip.Y + 2f, kmBadgeWidth, chip.Height - 4f);
                var badge = skin.Colours.AccentOn(Colour4.Black);
                p.Fill(kmRect, badge, Math.Max(0f, chipRadius - 2f));
                p.DrawGlyph(kmGlyph, kmRect.X + 9f, cy, UiPainter.TextAnchor.CapitalsMiddle, UiColourMath.ContrastText(badge));
            }
            p.DrawGlyph(difficulty, chip.X + kmOffset + 14f, cy, UiPainter.TextAnchor.CapitalsMiddle, Colour4.White);
            if (showsStar) p.Star(chip.X + kmOffset + nameWidth + 16f, cy, 6.5f, dc);
            p.DrawGlyph(starsGlyph, chip.X + kmOffset + nameWidth + (showsStar ? 28f : 12f), cy, UiPainter.TextAnchor.CapitalsMiddle, dc);
            return chip;
        }

        // ================================================================== results

        /// <summary>
        /// Resolves the judgment palette for <paramref name="result"/> on <paramref name="skin"/>: official RhythmTyper plays
        /// use official Rhythm Typer judgment colours (adjusted for contrast on light surfaces); Rhythm Judge, Mania, R7 views,
        /// and temporary rescores use the UI skin's 6-tier palette.
        /// </summary>
        public static JudgementColours ResolveResultsJudgements(UiSkin skin, PlayResult result)
        {
            ArgumentNullException.ThrowIfNull(skin);
            ArgumentNullException.ThrowIfNull(result);

            bool showingOfficial = result.TemporaryRescore != null
                ? result.TemporaryRescore.RulesetId.StartsWith("builtin:official-rt", StringComparison.Ordinal)
                : ((result.UseOfficialJudgmentColours || result.IsOfficialRt)
                    && !(result.IsR7Selected && result.AlternateR7 != null));
            if (!showingOfficial)
                return skin.Judgements;

            bool darkSurface = UiColourMath.Luminance(skin.Colours.Surface) < 0.5f;
            Colour4 Adapt(string hex)
            {
                var colour = Colour4.FromHex(hex);
                return darkSurface ? colour : UiColourMath.ReadableOn(colour, UiContrastCheck.LargeTextAndShapes, skin.Colours.Surface);
            }

            return new JudgementColours
            {
                Marvelous = Adapt(DefaultColours.OfficialMarvelous),
                Perfect = Adapt(DefaultColours.OfficialPerfect),
                Great = Adapt(DefaultColours.OfficialGreat),
                Good = Adapt(DefaultColours.OfficialGood),
                Bad = Adapt(DefaultColours.OfficialBad),
                Miss = Adapt(DefaultColours.OfficialMiss)
            };
        }

        /// <summary>The colour of a hit-error histogram bin at <paramref name="absMs"/> milliseconds from zero.</summary>
        public static Colour4 ResultsErrorBinColour(
            JudgementColours judgements,
            double absMs,
            double marvelousWindowMs,
            double perfectWindowMs,
            double greatWindowMs,
            double goodWindowMs,
            bool hasMarvelous)
        {
            if (hasMarvelous && marvelousWindowMs > 0.0 && absMs <= marvelousWindowMs) return judgements.Marvelous;
            if (absMs <= perfectWindowMs) return judgements.Perfect;
            if (absMs <= greatWindowMs) return judgements.Great;
            if (absMs <= goodWindowMs) return judgements.Good;
            return judgements.Bad;
        }

        /// <summary>
        /// The results screen of <paramref name="result"/> played on <paramref name="chart"/>; returns its interactive controls
        /// in Tab order (canvas units): primary action (<see cref="PlayResult.RetryAction"/> or <see cref="PlayResult.PlayAction"/>),
        /// replay actions, optional Played | R7 mode segments, and <see cref="PlayResult.DoneAction"/>.
        /// </summary>
        public static IReadOnlyList<(string Action, RectangleF Rect)> Results(VeldridRenderer renderer, Func<PreviewChart, UiSkin> skinFor, PreviewChart chart, PlayResult result, UiImageCache? images, float width, float height)
        {
            var skin = skinFor(chart);
            var p = new UiPainter(renderer, skin, images);
            var c = skin.Colours;
            var j = ResolveResultsJudgements(skin, result);
            float pad = Math.Max(22f, skin.Shape.Gap * 1.5f);
            var rescore = result.TemporaryRescore;
            var r7 = rescore == null && result.IsR7Selected ? result.AlternateR7 : null;
            bool hasOriginalTiming = result.HitErrors.Count > 0 || result.StoredMeanErrorMs.HasValue || result.StoredUnstableRate.HasValue;
            var errors = result.HitErrors.Count > 0 ? result.HitErrors : (rescore?.HitErrors ?? result.HitErrors);
            double mean = hasOriginalTiming
                ? (double.IsFinite(result.MeanError) ? result.MeanError : 0.0)
                : (rescore != null && double.IsFinite(rescore.MeanErrorMs) ? rescore.MeanErrorMs : 0.0);
            double unstableRate = hasOriginalTiming
                ? (double.IsFinite(result.UnstableRate) && result.UnstableRate >= 0.0 ? result.UnstableRate : 0.0)
                : (rescore != null && double.IsFinite(rescore.UnstableRate) && rescore.UnstableRate >= 0.0 ? rescore.UnstableRate : 0.0);
            bool hasRescoreSwitcher = result.AvailableRulesetNames is { Count: > 1 } || result.RulesetPicker != null;
            var buttons = new List<(string Action, RectangleF Rect)>();
            var headerButtons = new List<(string Action, RectangleF Rect)>();
            RectangleF? pickerAnchor = null;

            p.FillScreen(c.Background);
            p.Backdrop(chart.BackgroundPath);

            var sections = new Dictionary<string, Section>
            {
                ["header"] = new(_ => rescore != null || result.SaveNotice != PlaySaveNotice.None || result.IsEarlierReading ? 100f : 56f, r =>
                {
                    float headerH = 56f;
                    float cy = r.Y + headerH / 2f;
                    float x = r.X + p.KeyHint(r.X, cy, "Esc", Texts.Common.LeaveScreen(), p.OnBackdropMuted) + 40f;
                    float chipsLeft = r.Right;
                    if (result.ModsLabel != null)
                    {
                        float modsWidth = p.Measure(result.ModsLabel, 15f, FontFace.Text, FontWeight.SemiBold) + 27f;
                        chipsLeft -= modsWidth;
                        p.Chip(result.ModsLabel, chipsLeft, cy - 15f, 30f, c.OnAccent, c.Accent);
                    }
                    if (result.AlternateR7 != null)
                    {
                        if (chipsLeft < r.Right) chipsLeft -= 8f;
                        string playedLabel = !string.IsNullOrEmpty(result.JudgeLabel)
                            ? Texts.Results.OwnRulesTabDetail(result.JudgeLabel)
                            : Texts.Common.ShowRecordedResult();
                        var (groupRect, playedRect, r7Rect) = DrawModeToggle(p, chipsLeft, cy, playedLabel, result.IsR7Selected);
                        chipsLeft = groupRect.X;
                        headerButtons.Add((PlayResult.PlayedModeAction, playedRect));
                        headerButtons.Add((PlayResult.R7ModeAction, r7Rect));
                    }
                    else if (result.JudgeLabel != null)
                    {
                        if (chipsLeft < r.Right) chipsLeft -= 8f;
                        float judgeWidth = p.Measure(result.JudgeLabel, 15f, FontFace.Text, FontWeight.SemiBold) + 27f;
                        chipsLeft -= judgeWidth;
                        p.Chip(result.JudgeLabel, chipsLeft, cy - 15f, 30f, c.Text, c.Raised);
                    }
                    float playedRight = chipsLeft - (chipsLeft < r.Right ? 16f : 0f);
                    float playedWidth = p.TextMiddle(result.PlayedText, playedRight, cy, 15f, p.OnBackdropMuted, FontFace.Text, FontWeight.Regular, TextAlign.Right);
                    float metaLeft = playedRight - playedWidth;
                    string subtitle = Texts.Results.ChartCredits(chart.Difficulty, chart.Artist, chart.Mapper);
                    if (!string.IsNullOrWhiteSpace(result.PlayerName))
                    {
                        float neededTitleWidth = Math.Min(r.Width * 0.55f, Math.Max(220f, p.Measure(chart.Title, 22f, FontFace.Text, FontWeight.SemiBold)));
                        float avatarX = metaLeft - 10f - 26f;
                        if (avatarX - 24f - x >= neededTitleWidth)
                        {
                            p.PlayerAvatar(new RectangleF(avatarX, cy - 13f, 26f, 26f), result.PlayerName, result.AvatarPath, result.AvatarWriteTicks, Math.Min(6f, skin.Shape.Radius));
                            metaLeft = avatarX;
                        }
                    }
                    float titleMaxWidth = Math.Max(220f, Math.Min(r.Width * 0.55f, metaLeft - 24f - x));
                    p.Text(p.Fit(chart.Title, titleMaxWidth, 22f, FontFace.Text, FontWeight.SemiBold), x, r.Y + 2f, 22f, p.OnBackdrop, FontFace.Text, FontWeight.SemiBold);
                    p.Text(p.Fit(subtitle, titleMaxWidth, 15f), x, r.Y + 32f, 15f, p.OnBackdropMuted);

                    if (rescore != null)
                    {
                        var (banner, _) = DrawResultsStrip(p, r, c.AccentWash(c.Raised, 0.16f, c.Text), c.Accent);
                        float bcy = banner.Y + banner.Height / 2f;
                        p.TextMiddle(p.Fit(rescore.BannerText, banner.Width - 32f, 15f, FontFace.Text, FontWeight.SemiBold), banner.X + 16f, bcy, 15f, c.Text, FontFace.Text, FontWeight.SemiBold);
                    }
                    // While another ruleset is shown, its strip has the place, and the button to save again stays below.
                    else if (result.SaveNoticeText is { } saveNotice)
                    {
                        var (strip, _) = DrawResultsStrip(p, r, UiColourMath.Wash(c.Danger, c.Raised, 0.16f, c.Text), c.Danger);
                        p.TextMiddle(p.Fit(saveNotice, strip.Width - 32f, 15f, FontFace.Text, FontWeight.SemiBold), strip.X + 16f, strip.Y + strip.Height / 2f, 15f, c.Text, FontFace.Text, FontWeight.SemiBold);
                    }
                    else if (result.IsEarlierReading)
                    {
                        var (strip, _) = DrawResultsStrip(p, r, c.AccentWash(c.Raised, 0.12f, c.Text), c.Muted);
                        p.TextMiddle(p.Fit(Texts.Results.EarlierReadingNotice(), strip.Width - 32f, 15f, FontFace.Text, FontWeight.SemiBold), strip.X + 16f, strip.Y + strip.Height / 2f, 15f, c.Text, FontFace.Text, FontWeight.SemiBold);
                    }
                }),

                ["grade"] = new(_ => 300f, r =>
                {
                    string grade = TextNames.Grade(rescore?.Grade ?? r7?.Grade ?? result.Grade);
                    long score = rescore?.Score ?? r7?.Score ?? result.Score;
                    double rawAccuracy = rescore?.Accuracy ?? r7?.Accuracy ?? result.Accuracy;
                    double accuracy = double.IsFinite(rawAccuracy) ? Math.Clamp(rawAccuracy, 0.0, 100.0) : 0.0;
                    int decimals = rescore != null ? Math.Clamp(rescore.DecimalPlaces, 2, 4) : 2;
                    string accFmt = decimals switch { 3 => "0.000", 4 => "0.0000", _ => "0.00" };
                    p.Panel(r);
                    var inner = UiPainter.Inset(r, pad);
                    float gradeSize = Math.Min(260f, inner.Height * 0.9f);
                    float gradeWidth = p.Measure(grade, gradeSize, FontFace.Display, FontWeight.Bold);
                    float cy = inner.Y + inner.Height / 2f;
                    p.TextMiddle(grade, inner.X + gradeWidth / 2f + 8f, cy, gradeSize, c.AccentOn(p.PanelFace().Fill, UiContrastCheck.NormalText), FontFace.Display, FontWeight.Bold, TextAlign.Centre);
                    float tx = inner.X + gradeWidth + 64f;
                    float top = cy - 120f;
                    p.Label(Texts.Results.TotalPoints(), tx, top);
                    p.Number(Thousands(score), tx, top + 22f, 64f, c.Text, FontWeight.Bold);
                    p.Label(Texts.Common.HitAccuracy(), tx, top + 128f);
                    p.Number(Texts.Common.PercentValue(accuracy.ToString(accFmt, Invariant)), tx, top + 150f, 44f, c.Text);
                }),

                ["score"] = new(_ => 236f, r =>
                {
                    int maxCombo = rescore?.MaxCombo ?? result.MaxCombo;
                    string secondLabel = rescore != null ? (rescore.Lamp != null ? Texts.Results.AwardLabel() : Texts.Results.TemporaryViewLabel()) : result.RatingLabel;
                    string secondValue = rescore != null ? (rescore.Lamp ?? Texts.Results.AwardNone()) : result.RatingText;
                    var tiles = new (string Label, string Value, Colour4 Colour)[]
                    {
                        (Texts.Results.LongestCombo(), ComboText(maxCombo), c.Text),
                        (secondLabel, secondValue, c.AccentOn(c.Surface, UiContrastCheck.NormalText)),
                        (Texts.Results.TimingSpread(), unstableRate.ToString("0.0", Invariant), c.Text),
                        (Texts.Results.AverageError(), Texts.Common.TimeMilliseconds((mean < 0 ? "−" : "+") + Math.Abs(mean).ToString("0.0", Invariant)), c.Text),
                    };
                    float g = skin.Shape.Gap;
                    float w = (r.Width - g) / 2f;
                    float h = (r.Height - g - p.PanelDepth() * 2f) / 2f;
                    for (int i = 0; i < tiles.Length; i++)
                    {
                        var tile = new RectangleF(r.X + (i % 2) * (w + g), r.Y + (i / 2) * (h + g + p.PanelDepth()), w, h);
                        p.Panel(tile);
                        p.Label(tiles[i].Label, tile.X + 22f, tile.Y + 20f);
                        p.Number(tiles[i].Value, tile.X + 22f, tile.Y + 46f, 36f, tiles[i].Colour);
                    }
                }),

                ["breakdown"] = new(_ => 330f, r =>
                {
                    p.Panel(r);
                    var inner = UiPainter.Inset(r, pad);
                    p.Label(Texts.Common.JudgmentsHeading(), inner.X, inner.Y);
                    var rows = new List<(string Name, int Count, Colour4 Colour)>();
                    if (rescore != null && rescore.Judgements.Count > 0)
                    {
                        bool officialRescore = rescore.RulesetId.StartsWith("builtin:official-rt", StringComparison.Ordinal)
                            && rescore.Judgements.Count == 4;
                        if (officialRescore)
                        {
                            Colour4[] official = { j.Perfect, j.Good, j.Bad, j.Miss };
                            for (int idx = 0; idx < official.Length; idx++)
                                rows.Add((rescore.Judgements[idx].Name, rescore.Judgements[idx].Count, official[idx]));
                        }
                        else
                        {
                            // A built-in ruleset's six tiers are the standard judgments, so they take the menu's colours.
                            Colour4[] standard = { j.Marvelous, j.Perfect, j.Great, j.Good, j.Bad, j.Miss };
                            for (int idx = 0; idx < rescore.Judgements.Count; idx++)
                            {
                                var tier = rescore.Judgements[idx];
                                var tierColour = rescore.BuiltIn && idx < standard.Length
                                    ? standard[idx]
                                    : HexColour.TryParse(tier.ColorHex, out var parsed) ? parsed : c.Accent;
                                rows.Add((tier.Name, tier.Count, tierColour));
                            }
                        }
                    }
                    else if (result.IsOfficialRt && r7 == null)
                    {
                        rows.Add((Texts.Common.SecondTier(), result.Perfect, j.Perfect));
                        rows.Add((Texts.Common.FourthTier(), result.Good, j.Good));
                        rows.Add((Texts.Common.OfficialOkTier(), result.Bad, j.Bad));
                        rows.Add((Texts.Common.SixthTier(), result.Miss, j.Miss));
                    }
                    else
                    {
                        rows.Add((Texts.Common.SecondTier(), r7?.Perfect ?? result.Perfect, j.Perfect));
                        rows.Add((Texts.Common.ThirdTier(), r7?.Great ?? result.Great, j.Great));
                        rows.Add((Texts.Common.FourthTier(), r7?.Good ?? result.Good, j.Good));
                        rows.Add((Texts.Common.FifthTier(), r7?.Bad ?? result.Bad, j.Bad));
                        rows.Add((Texts.Common.SixthTier(), r7?.Miss ?? result.Miss, j.Miss));
                        int? shownMarvelous = r7 != null ? r7.Marvelous : result.Marvelous;
                        if (shownMarvelous is int marvelous) rows.Insert(0, (Texts.Common.FirstTier(), marvelous, j.Marvelous));
                    }
                    int total = Math.Max(1, rows.Sum(x => x.Count));
                    float y = inner.Y + 40f;
                    float rowHeight = (inner.Bottom - y) / rows.Count;
                    foreach (var row in rows)
                    {
                        p.Circle(inner.X + 6f, y + 14f, 5f, row.Colour);
                        p.Text(row.Name, inner.X + 22f, y + 2f, 17f, c.Text, FontFace.Text, FontWeight.Medium);
                        p.Number(Thousands(row.Count), inner.Right, y, 22f, c.Text, FontWeight.SemiBold, TextAlign.Right);
                        p.Bar(new RectangleF(inner.X + 22f, y + 34f, inner.Width - 22f, 5f), Math.Max(0.004f, (float)row.Count / total), row.Colour);
                        y += rowHeight;
                    }
                }),

                ["timing"] = new(_ => 200f, r =>
                {
                    p.Panel(r);
                    var inner = UiPainter.Inset(r, pad);
                    p.Label(Texts.Results.ErrorGraph(), inner.X, inner.Y);
                    double rawTimingRange = rescore?.TimingRangeMs ?? result.TimingRangeMs;
                    double marvelousWindowMs = rescore?.MarvelousWindowMs ?? result.MarvelousWindowMs;
                    double perfectWindowMs = rescore?.PerfectWindowMs ?? result.PerfectWindowMs;
                    double greatWindowMs = rescore?.GreatWindowMs ?? result.GreatWindowMs;
                    double goodWindowMs = rescore?.GoodWindowMs ?? result.GoodWindowMs;
                    bool hasMarvelous = rescore != null
                        ? rescore.Judgements.Count >= 6
                        : (r7 != null ? r7.Marvelous : result.Marvelous).HasValue;
                    double range = double.IsFinite(rawTimingRange) && rawTimingRange >= 1.0 ? rawTimingRange : 180.0;
                    p.Text(Texts.Results.ErrorGraphAxis(range.ToString("0", Invariant)), inner.Right, inner.Y, 14f, c.Faint, FontFace.Text, FontWeight.Regular, TextAlign.Right);
                    var graph = new RectangleF(inner.X, inner.Y + 36f, inner.Width, inner.Height - 36f);
                    if (rescore == null && result.TimingStatusText != null)
                    {
                        p.TextMiddle(result.TimingStatusText, graph.X + graph.Width / 2f, graph.Y + graph.Height / 2f, 16f, c.Faint, FontFace.Text, FontWeight.Regular, TextAlign.Centre);
                        return;
                    }
                    const int bins = 41;
                    var counts = new int[bins];
                    foreach (var e in errors)
                    {
                        if (!double.IsFinite(e)) continue;
                        int bin = (int)Math.Round((Math.Clamp(e, -range, range) + range) / (2 * range) * (bins - 1));
                        counts[bin]++;
                    }
                    int max = Math.Max(1, counts.Max());
                    float bw = graph.Width / bins;
                    for (int b = 0; b < bins; b++)
                    {
                        double ms = -range + 2 * range * b / (bins - 1);
                        var colour = ResultsErrorBinColour(j, Math.Abs(ms), marvelousWindowMs, perfectWindowMs, greatWindowMs, goodWindowMs, hasMarvelous);
                        float h = graph.Height * counts[b] / (float)max;
                        p.Fill(new RectangleF(graph.X + b * bw + 1.5f, graph.Bottom - h, bw - 3f, h), colour.MultiplyAlpha(0.9f), Math.Min(3f, skin.Shape.Radius));
                    }
                    p.Fill(new RectangleF(graph.X + graph.Width / 2f - 0.5f, graph.Y, 1f, graph.Height), c.Faint);
                }),

                ["actions"] = new(_ => 52f, r =>
                {
                    float x = r.X;
                    float h = r.Height - p.PanelDepth(true);
                    bool primaryIsDone = string.Equals(result.PrimaryActionLabel, PlayResult.DoneAction, StringComparison.Ordinal);
                    var actions = BuildResultsLeftActions(result);

                    foreach (var (label, primary) in actions)
                    {
                        FontWeight weight = primary ? FontWeight.SemiBold : FontWeight.Medium;
                        string words = PlayResult.ActionText(label);
                        float w = Math.Max(170f, p.Measure(words, 16f, FontFace.Text, weight) + 56f);
                        var rect = new RectangleF(x, r.Y, w, h);
                        p.Button(rect, words, primary);
                        buttons.Add((label, rect));
                        x += w + 14f;
                    }
                    var done = new RectangleF(r.Right - 150f, r.Y, 150f, h);
                    if (hasRescoreSwitcher)
                    {
                        float availW = done.X - x - 20f;
                        if (availW >= 180f)
                        {
                            string rulesetLabel = rescore?.RulesetName
                                ?? result.ActiveRulesetName
                                ?? (result.AvailableRulesetNames is { Count: > 0 } ? result.AvailableRulesetNames[0] : Texts.Common.ShowRecordedResult());
                            string text = rescore != null
                                ? Texts.Results.PreviewingRulesetTrigger(rulesetLabel)
                                : Texts.Results.PlayedRulesetTrigger(rulesetLabel);
                            float pillRadius = Math.Min(10f, skin.Shape.Radius);
                            float bcy = r.Y + h / 2f;

                            float rightEdge = done.X - 18f;
                            RectangleF? resetRect = null;
                            if (rescore != null)
                            {
                                string resetText = Texts.Results.RestoreOwnRules();
                                float resetW = Math.Max(78f, p.Measure(resetText, 15f, FontFace.Text, FontWeight.SemiBold) + 28f);
                                if (availW - resetW - 8f >= 180f)
                                {
                                    var rr = new RectangleF(rightEdge - resetW, r.Y, resetW, h);
                                    p.Fill(rr, c.Raised, pillRadius);
                                    p.Outline(rr, pillRadius, 1f, c.Edge);
                                    p.TextMiddle(resetText, rr.X + rr.Width / 2f, bcy, 15f, c.Text, FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
                                    resetRect = rr;
                                    rightEdge = rr.X - 8f;
                                    availW -= resetW + 8f;
                                }
                            }

                            float chevronReserve = 28f;
                            float maxPillW = Math.Max(0f, Math.Min(420f, availW));
                            float pillW = Math.Clamp(
                                p.Measure(text, 15f, FontFace.Text, FontWeight.SemiBold) + 32f + chevronReserve,
                                Math.Min(180f, maxPillW),
                                maxPillW);
                            var pill = new RectangleF(rightEdge - pillW, r.Y, pillW, h);
                            pickerAnchor = pill;

                            Colour4 pillFill = rescore != null
                                ? UiPainter.Over(c.AccentWash(c.Raised, 0.16f, c.Text), c.Raised)
                                : c.Raised;
                            Colour4 pillText = rescore != null
                                ? c.AccentOn(pillFill, UiContrastCheck.NormalText)
                                : c.Text;
                            p.Fill(pill, pillFill, pillRadius);
                            p.Outline(pill, pillRadius, 1f, rescore != null ? c.Accent : c.Edge);

                            float labelMaxW = Math.Max(80f, pill.Width - 28f - chevronReserve);
                            string fitted = p.Fit(text, labelMaxW, 15f, FontFace.Text, FontWeight.SemiBold);
                            p.TextMiddle(fitted, pill.X + 14f, bcy, 15f, pillText, FontFace.Text, FontWeight.SemiBold);
                            DrawSmallChevron(p, pill.Right - 16f, bcy, up: result.RulesetPicker?.IsOpen != true, pillText);

                            buttons.Add((PlayResult.RescoreTogglePickerAction, pill));
                            if (resetRect is { } rrRect)
                                buttons.Add((PlayResult.RescoreResetAction, rrRect));
                        }
                    }
                    p.Button(done, PlayResult.ActionText(PlayResult.DoneAction), primary: primaryIsDone);
                    buttons.Add((PlayResult.DoneAction, done));
                }),
            };

            DrawRegions(p, skin.Layout("results"), sections, width, height);
            if (headerButtons.Count > 0)
            {
                // Keep PrimaryActionLabel at index 0 and Done at the end so Tab from Done wraps to PrimaryActionLabel.
                int doneIndex = buttons.FindIndex(b => b.Action == PlayResult.DoneAction);
                if (doneIndex >= 0) buttons.InsertRange(doneIndex, headerButtons);
                else buttons.AddRange(headerButtons);
            }
            if (result.RulesetPicker is { IsOpen: true } picker && pickerAnchor is { } anchor)
                DrawResultsRulesetPicker(p, anchor, picker, width, height, buttons);
            return buttons;
        }

        private static void DrawResultsRulesetPicker(
            UiPainter p, RectangleF anchor, ResultsRulesetPickerView picker, float width, float height, List<(string Action, RectangleF Rect)> buttons)
        {
            var c = p.Skin.Colours;
            float margin = p.Skin.Shape.Margin;
            float pad = 12f;
            float popW = 460f;
            int customCount = Math.Min(picker.CustomRulesets.Count, 5);
            float customH = customCount > 0 ? 24f + customCount * 32f + 4f : 0f;
            float bodyH = picker.IsRhythmTyperMode
                ? 32f + 38f + 24f + 38f + customH
                : 24f + 38f + 24f + 38f + 32f + 38f + customH;
            float popH = pad + 32f + bodyH + pad;
            float popX = Math.Clamp(anchor.Right - popW, margin, Math.Max(margin, width - margin - popW));
            float popY = Math.Max(margin, anchor.Y - 8f - popH);
            var popRect = new RectangleF(popX, popY, popW, popH);

            p.Shadow(popRect, 14f, 18f, 0.24f, 6f);
            p.Fill(popRect, c.Surface, 14f);
            p.Outline(popRect, 14f, 1f, c.Edge);
            buttons.Add((PlayResult.RescorePickerAreaAction, popRect));

            float x = popRect.X + pad;
            float innerW = popRect.Width - pad * 2f;
            float y = popRect.Y + pad;

            p.TextMiddle(Texts.Results.PickerHeading(), x, y + 12f, 15f, c.Text, FontFace.Text, FontWeight.Bold);
            string closeText = Texts.Common.CloseView();
            float closeW = Math.Max(64f, p.Measure(closeText, 14f, FontFace.Text, FontWeight.Medium) + 20f);
            var closeRect = new RectangleF(x + innerW - closeW, y, closeW, 24f);
            p.Fill(closeRect, c.Raised, 6f);
            p.Outline(closeRect, 6f, 1f, c.Edge);
            p.TextMiddle(closeText, closeRect.X + closeW / 2f, closeRect.Y + 12f, 14f, c.Text, FontFace.Text, FontWeight.Medium, TextAlign.Centre);
            buttons.Add((PlayResult.RescorePickerCloseAction, closeRect));
            y += 32f;

            string chartOdText = OfficialRtRules.ClampOd(picker.ChartOd).ToString("0.0", Invariant);
            if (picker.IsRhythmTyperMode)
            {
                // Official RT section (Chart OD + OD 0..10)
                y = DrawPickerOdSection(
                    p, x, y, innerW,
                    Texts.Results.PickerOfficialRtSection(),
                    chartOdText,
                    PlayResult.RescoreOfficialChartOdAction,
                    PlayResult.RescoreOfficialOdPrefix,
                    "official:chart",
                    "official:",
                    picker.ActiveSelectionKey,
                    buttons);

                // Rhythm Judge section (R1..R13)
                y = DrawPickerRhythmJudgeSection(p, x, y, innerW, picker.ActiveSelectionKey, buttons);
            }
            else
            {
                // Rhythm Judge section (R1..R13)
                y = DrawPickerRhythmJudgeSection(p, x, y, innerW, picker.ActiveSelectionKey, buttons);

                // Etterna section (J4..J9)
                p.Text(Texts.Results.PickerEtternaSection(), x, y, 14f, c.Muted, FontFace.Text, FontWeight.SemiBold);
                y += 22f;
                float etGap = 6f;
                float etW = (innerW - etGap * 5f) / 6f;
                for (int j = JudgeLevels.Min; j <= JudgeLevels.Max; j++)
                {
                    int idx = j - JudgeLevels.Min;
                    bool active = string.Equals(picker.ActiveSelectionKey, $"etterna:{j}", StringComparison.Ordinal);
                    var rect = new RectangleF(x + idx * (etW + etGap), y, etW, 28f);
                    p.Fill(rect, active ? c.Accent : c.Raised, 6f);
                    p.Outline(rect, 6f, 1f, active ? c.Accent : c.Edge);
                    p.TextMiddle(Texts.Common.JudgeLevel(j), rect.X + etW / 2f, rect.Y + 14f, 14f, active ? c.OnAccent : c.Text, FontFace.Mono, FontWeight.Bold, TextAlign.Centre);
                    buttons.Add(($"{PlayResult.RescoreEtternaPrefix}{j}", rect));
                }
                y += 38f;

                // osu!mania section (Chart OD + OD 0..10)
                y = DrawPickerOdSection(
                    p, x, y, innerW,
                    Texts.Results.PickerOsuManiaSection(),
                    chartOdText,
                    PlayResult.RescoreOsuChartOdAction,
                    PlayResult.RescoreOsuOdPrefix,
                    "osu:chart",
                    "osu:",
                    picker.ActiveSelectionKey,
                    buttons);
            }

            if (customCount > 0)
            {
                p.Text(Texts.Results.PickerCustomSection(), x, y, 14f, c.Muted, FontFace.Text, FontWeight.SemiBold);
                y += 22f;
                for (int i = 0; i < customCount; i++)
                {
                    var item = picker.CustomRulesets[i];
                    bool active = string.Equals(picker.ActiveSelectionKey, $"custom:{item.Id}", StringComparison.OrdinalIgnoreCase);
                    var rowRect = new RectangleF(x, y, innerW, 28f);
                    p.Fill(rowRect, active ? c.Accent : c.Raised, 7f);
                    p.Outline(rowRect, 7f, 1f, active ? c.Accent : c.Edge);
                    string fitted = p.Fit(item.Name, innerW - 20f, 14f, FontFace.Text, FontWeight.Medium);
                    p.TextMiddle(fitted, rowRect.X + 10f, rowRect.Y + 14f, 14f, active ? c.OnAccent : c.Text, FontFace.Text, FontWeight.Medium);
                    buttons.Add(($"{PlayResult.RescoreCustomPrefix}{item.Id}", rowRect));
                    y += 32f;
                }
            }
        }

        private static float DrawPickerOdSection(
            UiPainter p, float x, float y, float w,
            string heading, string chartOdText,
            string chartAction, string odActionPrefix,
            string chartSelectionKey, string odSelectionPrefix,
            string? activeSelectionKey,
            List<(string Action, RectangleF Rect)> buttons)
        {
            var c = p.Skin.Colours;
            p.TextMiddle(heading, x, y + 13f, 14f, c.Muted, FontFace.Text, FontWeight.SemiBold);

            string chartLabel = Texts.Results.PickerChartOd(chartOdText);
            bool chartActive = string.Equals(activeSelectionKey, chartSelectionKey, StringComparison.Ordinal);
            float chartW = Math.Max(110f, p.Measure(chartLabel, 14f, FontFace.Text, FontWeight.SemiBold) + 20f);
            var chartRect = new RectangleF(x + w - chartW, y, chartW, 26f);
            p.Fill(chartRect, chartActive ? c.Accent : c.Raised, 6f);
            p.Outline(chartRect, 6f, 1f, chartActive ? c.Accent : c.Edge);
            p.TextMiddle(chartLabel, chartRect.X + chartW / 2f, chartRect.Y + 13f, 14f, chartActive ? c.OnAccent : c.Text, FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
            buttons.Add((chartAction, chartRect));
            y += 32f;

            float gap = 4f;
            float chipW = (w - gap * 10f) / 11f;
            for (int od = 0; od <= 10; od++)
            {
                bool active = string.Equals(activeSelectionKey, $"{odSelectionPrefix}{od}", StringComparison.Ordinal);
                var rect = new RectangleF(x + od * (chipW + gap), y, chipW, 28f);
                p.Fill(rect, active ? c.Accent : c.Raised, 6f);
                p.Outline(rect, 6f, 1f, active ? c.Accent : c.Edge);
                p.TextMiddle(od.ToString(Invariant), rect.X + chipW / 2f, rect.Y + 14f, 14f, active ? c.OnAccent : c.Text, FontFace.Mono, FontWeight.Bold, TextAlign.Centre);
                buttons.Add(($"{odActionPrefix}{od}", rect));
            }
            return y + 38f;
        }

        private static float DrawPickerRhythmJudgeSection(
            UiPainter p, float x, float y, float w, string? activeSelectionKey,
            List<(string Action, RectangleF Rect)> buttons)
        {
            var c = p.Skin.Colours;
            p.Text(Texts.Results.PickerRhythmJudgeSection(), x, y, 14f, c.Muted, FontFace.Text, FontWeight.SemiBold);
            y += 22f;

            int count = RhythmJudgeRules.MaxLevel;
            float gap = 4f;
            float chipW = (w - gap * (count - 1)) / count;
            for (int i = 0; i < count; i++)
            {
                int level = RhythmJudgeRules.MinLevel + i;
                bool active = string.Equals(activeSelectionKey, $"rj:{level}", StringComparison.Ordinal);
                var rect = new RectangleF(x + i * (chipW + gap), y, chipW, 28f);
                p.Fill(rect, active ? c.Accent : c.Raised, 6f);
                p.Outline(rect, 6f, 1f, active ? c.Accent : c.Edge);
                p.TextMiddle(level.ToString(Invariant), rect.X + chipW / 2f, rect.Y + 14f, 14f, active ? c.OnAccent : c.Text, FontFace.Mono, FontWeight.Bold, TextAlign.Centre);
                buttons.Add(($"{PlayResult.RescoreRhythmJudgePrefix}{level}", rect));
            }
            return y + 38f;
        }

        internal static List<(string Label, bool Primary)> BuildResultsLeftActions(PlayResult result)
        {
            var actions = new List<(string Label, bool Primary)>();
            if (!string.Equals(result.PrimaryActionLabel, PlayResult.DoneAction, StringComparison.Ordinal))
                actions.Add((result.PrimaryActionLabel, true));
            if (result.CanSaveAgain)
                actions.Add((PlayResult.SaveAgainAction, false));
            if (result.CanWatchReplay)
                actions.Add((PlayResult.WatchReplayAction, false));
            if (result.CanExportReplay)
                actions.Add((PlayResult.ExportReplayAction, false));
            return actions;
        }

        // The strip across the results under their title: its place and the radius of its corners.
        private static (RectangleF Rect, float Radius) DrawResultsStrip(UiPainter p, RectangleF header, Colour4 wash, Colour4 mark)
        {
            var rect = new RectangleF(header.X, header.Y + 62f, header.Width, 36f);
            float radius = Math.Min(10f, p.Skin.Shape.Radius);
            p.Fill(rect, UiPainter.Over(wash, p.Skin.Colours.Raised), radius);
            p.Fill(new RectangleF(rect.X, rect.Y, 4f, rect.Height), mark, Math.Min(2f, radius));
            p.Outline(rect, radius, 1f, mark.MultiplyAlpha(0.55f));
            return (rect, radius);
        }

        // ================================================================== gameplay HUD

        public static void Hud(VeldridRenderer renderer, Func<PreviewChart, UiSkin> skinFor, PreviewData data, UiImageCache? images, int selected, float width, float height)
        {
            var chart = data.Charts[Math.Clamp(selected, 0, data.Charts.Count - 1)];
            var skin = skinFor(chart);
            var p = new UiPainter(renderer, skin, images);
            var c = skin.Colours;
            var j = skin.Judgements;
            float margin = skin.Shape.Margin;
            float gap = skin.Shape.Gap;

            p.FillScreen(c.Background);
            p.Backdrop(chart.BackgroundPath);

            // The playfield the HUD sits around: a staggered keyboard with a few notes approaching.
            string[] rows = { "qwertyuiop", "asdfghjkl;", "zxcvbnm,./" };
            float[] stagger = { -0.25f, 0f, 0.5f };
            float key = 92f, keyGap = 12f;
            float boardWidth = 10 * key + 9 * keyGap;
            float boardTop = height - margin - 3 * key - 2 * keyGap - 70f;
            var lit = new Dictionary<char, float> { ['f'] = 0.3f, ['k'] = 0.6f, ['n'] = 0.45f };
            var approaching = new List<(RectangleF Key, float Approach)>();
            for (int row = 0; row < 3; row++)
            {
                for (int col = 0; col < 10; col++)
                {
                    char ch = rows[row][col];
                    float x = (width - boardWidth) / 2f + (col + stagger[row]) * (key + keyGap);
                    var cap = new RectangleF(x, boardTop + row * (key + keyGap), key, key);
                    bool pressed = ch == 'e';
                    p.Panel(cap, raised: !pressed, highlighted: pressed);
                    p.TextMiddle(ch.ToString().ToUpperInvariant(), cap.X + key / 2f, cap.Y + key / 2f, 26f, pressed ? (skin.AccentFill ? c.OnAccent : c.AccentOn(c.Surface, UiContrastCheck.NormalText)) : c.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Centre);
                    if (lit.TryGetValue(ch, out float approach)) approaching.Add((cap, approach));
                }
            }
            // Indicators go over every key, not under the keys drawn after them.
            foreach (var (cap, approach) in approaching)
            {
                p.ApproachIndicator(cap, 1f + 1.2f * approach, 4f, p.AccentOnBackdrop.MultiplyAlpha(1f - approach * 0.5f));
            }

            var sections = new Dictionary<string, Section>
            {
                ["progress"] = new(_ => 28f, r =>
                {
                    p.Bar(new RectangleF(r.X, r.Y, r.Width, 4f), 0.48f, p.AccentOnBackdrop, p.OnBackdropMuted.MultiplyAlpha(0.3f));
                    p.Text(Clock(chart.LengthSeconds / 2), r.X, r.Y + 10f, 14f, p.OnBackdropMuted, skin.Type.NumberFace, FontWeight.Medium, TextAlign.Left, true);
                    p.Text(Clock(chart.LengthSeconds), r.Right, r.Y + 10f, 14f, p.OnBackdropMuted, skin.Type.NumberFace, FontWeight.Medium, TextAlign.Right, true);
                }),
                ["songinfo"] = new(_ => 64f, r =>
                {
                    p.Text(p.Fit(chart.Title, r.Width, 22f, FontFace.Text, FontWeight.SemiBold), r.X, r.Y, 22f, p.OnBackdrop, FontFace.Text, FontWeight.SemiBold);
                    float x = r.X + p.Text(p.Fit(chart.Difficulty, r.Width - 80f, 16f) + "  ", r.X, r.Y + 32f, 16f, p.OnBackdropMuted);
                    var tint = RatingTint(skin, chart.Rating);
                    if (chart.Rating.ShowsStar) p.Star(x + 6f, r.Y + 42f, 6f, tint);
                    p.Text(RatingChip(chart.Rating), x + (chart.Rating.ShowsStar ? 16f : 0f), r.Y + 32f, 16f, tint, skin.Type.NumberFace, FontWeight.SemiBold, TextAlign.Left, true);
                }),
                ["score"] = new(_ => 56f, r => p.Number("4,021,880", r.Right, r.Y, 48f, p.OnBackdrop, FontWeight.Bold, TextAlign.Right)),
                ["accuracy"] = new(_ => 34f, r =>
                {
                    float w = p.Number("98.12%", r.Right, r.Y, 26f, p.OnBackdropMuted, FontWeight.SemiBold, TextAlign.Right);
                    p.Chip("S", r.Right - w - 46f, r.Y + 1f, 28f, c.OnAccent, c.Accent, FontWeight.Bold, FontFace.Display);
                }),
                ["combo"] = new(_ => 84f, r =>
                {
                    p.Number("412", r.X + r.Width / 2f, r.Y, 64f, p.OnBackdrop, FontWeight.Bold, TextAlign.Centre);
                    p.Text(skin.Label("combo"), r.X + r.Width / 2f, r.Y + 62f, 14f, p.OnBackdropMuted, FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
                }),
                ["urbar"] = new(_ => 18f, r =>
                {
                    float cx = r.X + r.Width / 2f;
                    float half = 180f;
                    float cy = r.Y + r.Height / 2f;
                    p.Fill(new RectangleF(cx - half, cy - 2f, half * 2f, 4f), j.Good.MultiplyAlpha(0.45f), 2f);
                    p.Fill(new RectangleF(cx - half * 0.66f, cy - 2f, half * 1.32f, 4f), j.Great.MultiplyAlpha(0.55f), 2f);
                    p.Fill(new RectangleF(cx - half * 0.27f, cy - 2f, half * 0.54f, 4f), j.Perfect.MultiplyAlpha(0.7f), 2f);
                    foreach (var e in PreviewSamples.HitErrors().Take(24))
                        p.Fill(new RectangleF(cx + (float)(e / 60.0) * half - 1f, cy - 8f, 2f, 16f), p.OnBackdrop.MultiplyAlpha(0.55f));
                    p.Fill(new RectangleF(cx - 1f, cy - 10f, 2f, 20f), p.AccentOnBackdrop);
                }),
            };

            // The HUD places its regions around the playfield instead of splitting the screen.
            var layout = skin.Layout("hud");
            float Natural(string id, float w) => sections.TryGetValue(id, out var s) ? s.NaturalHeight(w) : 24f;
            void Draw(RectangleF area, IReadOnlyList<SectionSlot> slots)
            {
                foreach (var (slot, rect) in ScreenLayout.Stack(area, slots, gap, Natural))
                {
                    if (sections.TryGetValue(slot.Id, out var section)) section.Draw(rect);
                    else p.Text($"unknown section '{slot.Id}'", rect.X, rect.Y, 14f, c.Danger, FontFace.Mono);
                }
            }

            float topHeight = ScreenLayout.StackHeight(layout.Region("top"), width - margin * 2, gap, Natural);
            Draw(new RectangleF(margin, margin, width - margin * 2, topHeight), layout.Region("top"));
            float columnTop = margin + topHeight + gap;
            float columnWidth = 460f;
            Draw(new RectangleF(margin, columnTop, columnWidth, 400f), layout.Region("left"));
            Draw(new RectangleF(width - margin - columnWidth, columnTop, columnWidth, 400f), layout.Region("right"));
            float bottomHeight = ScreenLayout.StackHeight(layout.Region("bottom"), 600f, gap, Natural);
            Draw(new RectangleF((width - 600f) / 2f, boardTop - bottomHeight - 48f, 600f, bottomHeight), layout.Region("bottom"));
        }
    }
}
