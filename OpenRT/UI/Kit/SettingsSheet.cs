using System;
using System.Collections.Generic;
using System.Numerics;
using OpenRT.Configuration;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.UI.Screens;
using static OpenRT.UI.Kit.KitControls;

namespace OpenRT.UI.Kit
{
    /// <summary>A section as the section list shows it.</summary>
    /// <param name="Matches">The search matches in the section, shown as a count when above zero.</param>
    /// <param name="Current">Its settings are the ones shown.</param>
    internal readonly record struct SectionTab(SettingsSectionId Id, string Name, int Matches, bool Current);

    /// <summary>What the settings panel and the settings page write around their rows.</summary>
    /// <param name="Note">A line under the title: the result of a search, or what a section is for; null for none.</param>
    /// <param name="Query">The text in the search box.</param>
    /// <param name="Switch">The icon of the button that changes between the panel and the page, or null to leave the button out.</param>
    /// <param name="Count">A line at the right end of the key hints, or null.</param>
    /// <param name="ModeFilter">The text of the button that chooses which game mode's settings are listed, or null to leave it out.</param>
    internal sealed record SheetHeader(
        string Title, string? Note, string Query, MenuRailGlyph? Switch, IReadOnlyList<(string Key, string Label)> Hints, string? Count, string? ModeFilter);

    /// <summary>Where <see cref="SettingsSheet.Draw"/> put the parts that take input, and the room it left for the rows.</summary>
    /// <param name="List">The area of the scrolling rows.</param>
    /// <param name="Switch">The button between panel and page; empty when left out.</param>
    /// <param name="ModeFilter">The mode filter button; empty when left out.</param>
    internal readonly record struct SheetRects(RectangleF List, RectangleF Search, RectangleF Switch, RectangleF Close, RectangleF ModeFilter)
    {
        /// <summary>Where the rows' text starts.</summary>
        public float Left => List.X + SettingsSheet.Pad;

        /// <summary>Where the rows' controls end.</summary>
        public float Right => List.Right - SettingsSheet.Pad;
    }

    /// <summary>
    /// The frame the settings panel and the full settings page share: the list of sections with their icons, then the
    /// title of what is shown beside the search box and the buttons, the room for the rows, and the key hints.
    /// </summary>
    internal static class SettingsSheet
    {
        internal const float SectionListWidth = 214f;
        internal const float Pad = 28f;
        internal const float ToplineHeight = 74f;

        private const float FooterHeight = 48f;
        private const float NoteLineHeight = 32f;
        private const float ButtonSize = 42f;
        private const float ButtonGap = 16f;
        private const float SearchWidth = 300f;
        private const float TabHeight = 44f;
        private const float TabGap = 3f;
        private const float TabInset = 12f;
        private const float TabRadius = 10f;
        private const float IconSize = 21f;
        private const float TooltipHeight = 28f;
        private const float TooltipPad = 11f;

        /// <summary>The words shown over the button that opens the full page from the panel.</summary>
        internal static string OpenPageTip => Texts.Settings.OpenPageTip();

        /// <summary>The words shown over the button that goes from the full page back to the panel.</summary>
        internal static string OpenPanelTip => Texts.Settings.OpenPanelTip();

        /// <summary>The arrows out of a corner: the panel's button to the full page.</summary>
        internal static readonly MenuRailGlyph Expand = Lines(
            MenuRailGlyphs.Points(14, 4, 20, 4, 20, 10), MenuRailGlyphs.Points(20, 4, 13, 11),
            MenuRailGlyphs.Points(10, 20, 4, 20, 4, 14), MenuRailGlyphs.Points(4, 20, 11, 13));

        /// <summary>The arrows into the middle: the page's button back to the panel.</summary>
        internal static readonly MenuRailGlyph Shrink = Lines(
            MenuRailGlyphs.Points(20, 10, 14, 10, 14, 4), MenuRailGlyphs.Points(14, 10, 20, 4),
            MenuRailGlyphs.Points(4, 14, 10, 14, 10, 20), MenuRailGlyphs.Points(10, 14, 4, 20));

        private static readonly MenuRailGlyph Cross = Lines(MenuRailGlyphs.Points(6, 6, 18, 18), MenuRailGlyphs.Points(18, 6, 6, 18));

        private static readonly MenuRailGlyph Drop = new(
            new[] { MenuRailGlyphs.Points(6.8f, 11f, 12, 3.5f, 17.2f, 11) },
            new[] { new MenuRailArc(12f, 14f, 6f, 60f, 240f) }, Array.Empty<Vector2>());

        private static readonly MenuRailGlyph Keys = new(
            new[]
            {
                MenuRailGlyphs.Points(4.5f, 6, 19.5f, 6, 21.5f, 8, 21.5f, 16, 19.5f, 18, 4.5f, 18, 2.5f, 16, 2.5f, 8, 4.5f, 6),
                MenuRailGlyphs.Points(7, 14, 17, 14)
            },
            Array.Empty<MenuRailArc>(), new[] { new Vector2(6f, 10f), new Vector2(10f, 10f), new Vector2(14f, 10f), new Vector2(18f, 10f) });

        private static readonly MenuRailGlyph Bind = new(
            new[] { MenuRailGlyphs.Points(11, 13, 20, 4), MenuRailGlyphs.Points(17, 7, 20, 10), MenuRailGlyphs.Points(14.5f, 9.5f, 16.5f, 11.5f) },
            new[] { new MenuRailArc(8f, 16f, 4.2f) }, Array.Empty<Vector2>());

        private static readonly MenuRailGlyph Speed = new(
            new[] { MenuRailGlyphs.Points(12, 14, 16, 9) }, new[] { new MenuRailArc(12f, 13f, 9f, 240f, 240f) }, Array.Empty<Vector2>());

        private static readonly MenuRailGlyph Music = new(
            new[] { MenuRailGlyphs.Points(9, 18, 9, 5, 21, 3, 21, 16) },
            new[] { new MenuRailArc(6f, 18f, 3f), new MenuRailArc(18f, 16f, 3f) }, Array.Empty<Vector2>());

        private static readonly MenuRailGlyph Speaker = new(
            new[] { MenuRailGlyphs.Points(4, 9.5f, 8, 9.5f, 13, 5, 13, 19, 8, 14.5f, 4, 14.5f, 4, 9.5f) },
            new[] { new MenuRailArc(13f, 12f, 4f, 50f, 80f), new MenuRailArc(13f, 12f, 8f, 48f, 84f) }, Array.Empty<Vector2>());

        private static readonly MenuRailGlyph Clock = new(
            new[] { MenuRailGlyphs.Points(12, 7, 12, 12, 15, 14) }, new[] { new MenuRailArc(12f, 12f, 9f) }, Array.Empty<Vector2>());

        private static readonly MenuRailGlyph Monitor = Lines(
            MenuRailGlyphs.Points(3, 4, 21, 4, 21, 17, 3, 17, 3, 4), MenuRailGlyphs.Points(8, 21, 16, 21), MenuRailGlyphs.Points(12, 17, 12, 21));

        private static readonly MenuRailGlyph Star = Lines(MenuRailGlyphs.Points(
            12, 3.5f, 14.6f, 8.9f, 20.5f, 9.7f, 16.2f, 13.8f, 17.2f, 19.7f, 12, 16.9f, 6.8f, 19.7f, 7.8f, 13.8f, 3.5f, 9.7f, 9.4f, 8.9f, 12, 3.5f));

        private static readonly MenuRailGlyph Wrench = Lines(MenuRailGlyphs.Points(
            14.5f, 6.5f, 16.5f, 5, 19.5f, 5.5f, 16.5f, 8.5f, 17.5f, 10.5f, 20.5f, 9.5f, 19.7f, 12.5f, 17, 14, 14, 14,
            8, 21, 5, 18, 12, 11, 12, 8.5f, 14.5f, 6.5f));

        private static MenuRailGlyph Lines(params Vector2[][] lines) => new(lines, Array.Empty<MenuRailArc>(), Array.Empty<Vector2>());

        private static MenuRailGlyph GlyphOf(SettingsSectionId section) => section switch
        {
            SettingsSectionId.MenuLook => MenuRailGlyphs.Skins,
            SettingsSectionId.Skin => Drop,
            SettingsSectionId.LaneModes => Speed,
            SettingsSectionId.LaneKeys => Bind,
            SettingsSectionId.TypingKeyboard => Keys,
            SettingsSectionId.DuringPlay => MenuRailGlyphs.Play,
            SettingsSectionId.NoteColours => Music,
            SettingsSectionId.Sound => Speaker,
            SettingsSectionId.Timing => Clock,
            SettingsSectionId.Screen => Monitor,
            SettingsSectionId.DifficultyNumbers => Star,
            SettingsSectionId.BringOver => MenuRailGlyphs.Import,
            SettingsSectionId.CreatorTools => Wrench,
            _ => MenuRailGlyphs.Settings
        };

        /// <summary>
        /// Draws the sheet on <paramref name="outer"/> in the menu rail's surface: the sections, whose rectangles are added to
        /// <paramref name="tabRects"/> in order, and beside them the title line, the key hints and the room for the rows.
        /// </summary>
        internal static SheetRects Draw(UiPainter p, RectangleF outer, IReadOnlyList<SectionTab> tabs, SheetHeader header, ICollection<RectangleF> tabRects)
        {
            var c = p.Skin.Colours;
            bool searching = SettingsSearch.IsActive(header.Query);
            var surface = p.ToScreenEdges(outer);
            p.Fill(surface, c.Surface);

            // ---- the sections
            var sections = new RectangleF(outer.X, outer.Y, SectionListWidth, outer.Height);
            p.Fill(new RectangleF(sections.Right - 1f, surface.Y, 1f, surface.Height), c.Edge);
            float y = outer.Y + 18f;
            var currentFace = c.AccentWash(c.Surface, 0.15f, c.Text);
            foreach (var tab in tabs)
            {
                var r = new RectangleF(sections.X + TabInset, y, SectionListWidth - TabInset * 2f, TabHeight);
                tabRects.Add(r);
                if (tab.Current)
                {
                    p.Fill(r, currentFace, TabRadius);
                    p.Fill(new RectangleF(r.X, r.Y + 9f, 4f, r.Height - 18f), c.Accent, 2f);
                }
                var colour = tab.Current || tab.Matches > 0 ? c.Text : c.Muted;
                float cy = r.Y + r.Height / 2f;
                MenuRail.DrawGlyph(p, GlyphOf(tab.Id), r.X + 14f + IconSize / 2f, cy, colour, IconSize);
                float textX = r.X + 14f + IconSize + 12f;
                float room = r.Right - textX - 8f;
                if (tab.Matches > 0)
                {
                    string count = tab.Matches.ToString();
                    float chipWidth = p.Measure(count, 14f, FontFace.Text, FontWeight.SemiBold) + 24f * 0.9f;
                    p.Chip(count, r.Right - 8f - chipWidth, cy - 12f, 24f, c.OnAccent, c.Accent);
                    room -= chipWidth + 6f;
                }
                p.TextMiddle(p.Fit(tab.Name, room, 16f, FontFace.Text, FontWeight.SemiBold), textX, cy, 16f, colour, FontFace.Text, FontWeight.SemiBold);
                y += TabHeight + TabGap;
            }

            RectangleF modeFilter = default;
            if (header.ModeFilter != null)
            {
                modeFilter = new RectangleF(sections.X + TabInset, sections.Bottom - 58f, SectionListWidth - TabInset * 2f, 40f);
                p.Button(modeFilter, header.ModeFilter);
            }

            // ---- the title line
            float left = sections.Right + Pad;
            float right = outer.Right - Pad;
            float centre = outer.Y + ToplineHeight / 2f;
            var close = new RectangleF(right - ButtonSize, centre - ButtonSize / 2f, ButtonSize, ButtonSize);
            float edge = close.X - ButtonGap;
            MenuRail.DrawGlyph(p, Cross, close.X + ButtonSize / 2f, centre, c.Muted, IconSize);
            RectangleF switchRect = default;
            if (header.Switch is { } glyph)
            {
                switchRect = new RectangleF(edge - ButtonSize, close.Y, ButtonSize, ButtonSize);
                MenuRail.DrawGlyph(p, glyph, switchRect.X + ButtonSize / 2f, centre, c.Muted, IconSize);
                edge = switchRect.X - ButtonGap;
            }
            var search = new RectangleF(edge - SearchWidth, centre - ButtonSize / 2f, SearchWidth, ButtonSize);
            SearchBox(p, search, header.Query, Texts.Settings.SearchBox());
            string title = p.Fit(header.Title, search.X - ButtonGap - left, 26f, p.Skin.Type.TitleFace, FontWeight.Bold);
            p.TextMiddle(title, left, centre, 26f, c.Text, p.Skin.Type.TitleFace, FontWeight.Bold);
            float listTop = outer.Y + ToplineHeight;
            p.Fill(new RectangleF(sections.Right, listTop - 1f, outer.Right - sections.Right, 1f), c.Edge);

            if (header.Note is { } note)
            {
                p.TextMiddle(p.Fit(note, right - left, 15f), left, listTop + NoteLineHeight / 2f + 2f, 15f, searching ? c.Text : c.Muted);
                listTop += NoteLineHeight;
                // Rows scroll up to here, so the edge they are cut at is drawn.
                p.Fill(new RectangleF(sections.Right, listTop - 1f, outer.Right - sections.Right, 1f), c.Edge);
            }

            // ---- the key hints
            float footerTop = outer.Bottom - FooterHeight;
            p.Fill(new RectangleF(sections.Right, footerTop, outer.Right - sections.Right, 1f), c.Edge);
            float hintX = left;
            float hintY = footerTop + FooterHeight / 2f;
            foreach (var (key, label) in header.Hints) hintX += p.KeyHint(hintX, hintY, key, label, c.Muted) + 24f;
            if (header.Count is { } total && hintX + p.Measure(total, 15f) <= right)
                p.TextMiddle(total, right, hintY, 15f, c.Muted, FontFace.Text, FontWeight.Regular, TextAlign.Right);

            var list = new RectangleF(sections.Right, listTop, outer.Right - sections.Right, footerTop - listTop);
            return new SheetRects(list, search, switchRect, close, modeFilter);
        }

        /// <summary>
        /// Offers the sheet's controls to the focus ring and the hover wash: each section under <c>sectionKey(i)</c>, then the
        /// search box, the button between panel and page, Close and the mode button, under the keys given.
        /// </summary>
        internal static void Targets(UiPainter p, LookTargets targets, IReadOnlyList<RectangleF> tabs, Func<int, string> sectionKey, SheetRects rects,
            string searchKey, string switchKey, string closeKey, string modeKey)
        {
            float radius = p.Skin.Shape.Radius;
            void Flat(string key, RectangleF rect)
            {
                var target = new FocusTarget(rect, TabRadius);
                targets.AddFocus(key, target);
                targets.AddHover(target);
            }

            for (int i = 0; i < tabs.Count; i++) Flat(sectionKey(i), tabs[i]);
            if (rects.Switch.Width > 0f) Flat(switchKey, rects.Switch);
            Flat(closeKey, rects.Close);
            targets.AddFocus(searchKey, new FocusTarget(rects.Search, radius, p.PanelDepth(true)));
            if (rects.ModeFilter.Width > 0f)
            {
                var mode = new FocusTarget(rects.ModeFilter, radius, p.PanelDepth(true));
                targets.AddFocus(modeKey, mode);
                targets.AddHover(mode);
            }
        }

        /// <summary>
        /// What lies over the finished sheet: the words of the button between panel and page while the pointer is on it, and,
        /// for a rail without labels, the name of the rail entry under the pointer. The sheet covers the place the song select
        /// draws that name, so it is drawn again here.
        /// </summary>
        internal static void Tips(UiPainter p, SheetRects rects, string switchTip, Vector2? pointer, bool hasRail, MenuRailStyle railStyle, float height)
        {
            if (pointer is not { } at) return;
            var c = p.Skin.Colours;
            if (rects.Switch.Contains(at))
            {
                float width = p.Measure(switchTip, 14f, FontFace.Text, FontWeight.SemiBold) + TooltipPad * 2f;
                var tip = new RectangleF(rects.Switch.X + rects.Switch.Width / 2f - width / 2f, rects.Switch.Bottom + 8f, width, TooltipHeight);
                p.Shadow(tip, 8f, 8f, 0.18f, 3f);
                p.Fill(tip, c.Text, 8f);
                p.TextMiddle(switchTip, tip.X + TooltipPad, tip.Y + tip.Height / 2f, 14f, c.Surface, FontFace.Text, FontWeight.SemiBold);
            }
            if (hasRail && railStyle == MenuRailStyle.IconsOnly)
                MenuRail.DrawTooltip(p, MenuRail.IndexAt(at, railStyle, height), height);
        }
    }
}
