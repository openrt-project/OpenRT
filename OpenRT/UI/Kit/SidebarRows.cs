using System;
using System.Collections.Generic;
using System.Numerics;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using static OpenRT.UI.Kit.KitControls;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// The scrolling list of the settings sidebar: collapsible section headers, group labels and settings rows in one column
    /// about a third as wide as the settings page. The page's one-line row (label left, a 240 px track and a number field
    /// right) does not fit that width, so number rows stack their track and field under the label here. The controls, number
    /// fields and hit parts are the kit's own, so a row reads and reacts as it does on the page.
    /// </summary>
    internal static class SidebarRows
    {
        /// <summary>A section's header; <paramref name="Index"/> is the section's position in the catalog.</summary>
        internal sealed record SectionItem(string Name, bool Expanded, int Index) : Item;

        /// <param name="Focus">The label of the row the keyboard focus is on, or null.</param>
        /// <param name="Selected">Whether the player selected the row <paramref name="Focus"/> names; it then explains itself with its description, whether or not the focus ring is shown.</param>
        /// <param name="Query">The normalized search, highlighted in labels and descriptions; empty when not searching.</param>
        /// <param name="OpenDropdown">The label of the row whose dropdown is open, or null.</param>
        /// <param name="Hovered">The highlighted option in the open dropdown.</param>
        /// <param name="ScrollOffset">How far the list is scrolled up, in pixels.</param>
        /// <param name="RevealRow">A row to scroll just far enough to show (with the labels above it), or null.</param>
        /// <param name="RevealSection">A section whose header is scrolled to one slot below the top, or -1; it wins over <paramref name="RevealRow"/>.</param>
        internal sealed record Scene(string? Focus, bool Selected, string Query, string? OpenDropdown, int Hovered, float ScrollOffset, int DropdownFirst, string? RevealRow = null, int RevealSection = -1);

        internal const float HeaderHeight = 44f;
        internal const float HeaderSlot = 56f;
        internal const float GroupLabelHeight = 36f;
        internal const float DropdownWidth = 240f;

        private const float DescriptionExtra = 24f;
        private const float TrackGap = 20f;
        private static readonly string[] AxisNames = { "X", "Y" };

        private static bool IsEditing(Setting setting) => setting.Control switch
        {
            SliderControl slider => slider.Edit != null,
            MiniSlidersControl mini => mini.Edit != null,
            ColourControl colour => colour.Typing != null,
            TextFieldControl textField => textField.Edit != null,
            _ => false
        };

        /// <summary>
        /// A row explains itself with its description while it is the selected row or its field is typed in, and while a search
        /// found it by something other than its label (its description, a keyword or its section), so a match never looks unexplained.
        /// </summary>
        internal static bool ShowsDescription(Setting setting, Scene scene)
        {
            if (setting.Description.Length == 0) return false;
            if (IsEditing(setting) || (scene.Selected && setting.Label == scene.Focus)) return true;
            return scene.Query.Length > 0 && !setting.Label.Contains(scene.Query, StringComparison.OrdinalIgnoreCase);
        }

        internal static float HeightOf(Item item, Scene scene)
        {
            switch (item)
            {
                case SectionItem:
                    return HeaderSlot;
                case Heading:
                    return GroupLabelHeight;
                case Setting setting:
                    bool description = ShowsDescription(setting, scene);
                    float extra = description ? DescriptionExtra : 0f;
                    return setting.Control switch
                    {
                        SliderControl => 88f + extra,
                        MiniSlidersControl => 144f + extra,
                        SwatchesControl => 112f + extra,
                        ToggleControl or ToggleSwatchControl => description ? 64f : 56f,
                        TextFieldControl { Edit.Hint.Length: > 0 } or DropdownControl { Note: not null } or ColourControl { Note: not null } => 64f + NoteHeight,
                        _ => 64f
                    };
                default:
                    return 0f;
            }
        }

        /// <summary>
        /// Draws <paramref name="items"/> as a scrolling list between <paramref name="listTop"/> and <paramref name="listBottom"/> inside
        /// <paramref name="panel"/>, text from <paramref name="x0"/>, controls ending at <paramref name="xr"/>, with a scrollbar when they
        /// do not fit and any open dropdown's list over them. The clickable parts of the visible rows are added to <paramref name="hits"/>,
        /// least specific first.
        /// </summary>
        internal static RowsLayout DrawRows(UiPainter p, RectangleF panel, float x0, float xr, float listTop, float listBottom, IReadOnlyList<Item> items, Scene scene, ICollection<RowHit>? hits)
        {
            var c = p.Skin.Colours;
            var placed = new List<(Item Item, float Top, float Height)>(items.Count);
            float content = 0f;
            foreach (var item in items)
            {
                float h = HeightOf(item, scene);
                placed.Add((item, content, h));
                content += h;
            }

            float listHeight = listBottom - listTop;
            float maxOffset = Math.Max(0f, content - listHeight);
            float offset = Math.Clamp(OffsetFor(placed, items, scene, listHeight), 0f, maxOffset);

            var visible = new RectangleF(panel.X, listTop, panel.Width, listHeight);
            (RectangleF Anchor, DropdownControl Dropdown, int Index)? open = null;

            void Report(HitPart part, int index, int sub, RectangleF rect, RectangleF track = default)
            {
                if (hits == null) return;
                float left = Math.Max(rect.X, visible.X), top = Math.Max(rect.Y, visible.Y);
                float right = Math.Min(rect.Right, visible.Right), bottom = Math.Min(rect.Bottom, visible.Bottom);
                if (right <= left || bottom <= top) return;
                hits.Add(new RowHit(part, index, sub, new RectangleF(left, top, right - left, bottom - top), track));
            }

            p.Renderer.PushScissor(visible);
            bool previousIsSetting = false;
            for (int index = 0; index < placed.Count; index++)
            {
                var (item, top, h) = placed[index];
                float y = listTop + top - offset;
                if (y + h >= listTop && y <= listBottom)
                {
                    switch (item)
                    {
                        case SectionItem header:
                            var headerRect = new RectangleF(x0, y, xr - x0, HeaderHeight);
                            DrawHeader(p, headerRect, header);
                            Report(HitPart.Section, index, header.Index, headerRect);
                            break;
                        case Heading heading:
                            p.Label(heading.Text, x0, y + 12f);
                            break;
                        case Setting setting:
                            if (previousIsSetting) p.Divider(x0, y, xr - x0);
                            Report(HitPart.Row, index, 0, new RectangleF(x0 - 14f, y, xr - x0 + 28f, h));
                            int itemIndex = index;
                            bool dropdownOpen = setting.Label == scene.OpenDropdown;
                            var anchor = DrawSetting(p, setting, y, h, x0, xr, scene, dropdownOpen, (part, sub, rect, track) => Report(part, itemIndex, sub, rect, track));
                            if (dropdownOpen && setting.Control is DropdownControl dropdown) open = (anchor, dropdown, index);
                            break;
                    }
                }
                previousIsSetting = item is Setting;
            }
            p.Renderer.PopScissor();

            if (content > listHeight)
            {
                var track = new RectangleF(panel.Right - 16f, listTop, 6f, listHeight);
                p.Fill(track, UiPainter.Over(c.Text.MultiplyAlpha(0.10f), p.PanelFace().Fill), 3f);
                float thumbHeight = Math.Max(40f, listHeight * listHeight / content);
                float thumbY = track.Y + (track.Height - thumbHeight) * (offset / (content - listHeight));
                p.Fill(new RectangleF(track.X, thumbY, track.Width, thumbHeight), c.Muted, 3f);
            }

            // An open dropdown is drawn last so its list covers the rows under it.
            int dropdownFirst = scene.DropdownFirst;
            if (open is var (anchorRect, dropdownControl, openIndex))
            {
                var geometry = DropdownListGeometry(p, anchorRect, dropdownControl.Options.Count, scene.Hovered, scene.DropdownFirst, panel.Y + 8f, listBottom + 4f);
                DrawDropdownList(p, geometry, dropdownControl.Options, dropdownControl.Selected, scene.Hovered);
                dropdownFirst = geometry.First;
                if (hits != null)
                {
                    hits.Add(new RowHit(HitPart.DropdownList, openIndex, 0, geometry.List));
                    for (int i = 0; i < geometry.Visible; i++)
                        hits.Add(new RowHit(HitPart.Option, openIndex, geometry.First + i, DropdownOptionRect(geometry.List, i)));
                }
            }

            return new RowsLayout(listTop, content, listHeight, offset, dropdownFirst);
        }

        /// <summary>The scroll position the scene asks for, before it is limited to the content.</summary>
        private static float OffsetFor(List<(Item Item, float Top, float Height)> placed, IReadOnlyList<Item> items, Scene scene, float listHeight)
        {
            if (scene.RevealSection >= 0)
            {
                foreach (var (item, top, _) in placed)
                {
                    if (item is SectionItem { } section && section.Index == scene.RevealSection) return top - HeaderSlot;
                }
            }
            if (scene.RevealRow == null) return scene.ScrollOffset;

            for (int i = 0; i < placed.Count; i++)
            {
                if (placed[i].Item is not Setting setting || setting.Label != scene.RevealRow) continue;
                float start = placed[i].Top;
                // The labels directly above a row (its group label, and the section header over that) scroll into view with it.
                for (int above = i - 1; above >= 0 && items[above] is Heading or SectionItem && i - above <= 2; above--) start = placed[above].Top;
                float end = placed[i].Top + placed[i].Height;
                if (start < scene.ScrollOffset) return start;
                if (end > scene.ScrollOffset + listHeight) return end - listHeight;
                return scene.ScrollOffset;
            }
            return scene.ScrollOffset;
        }

        /// <summary>A section's header: a raised cap while open, with a chevron that points down when open and right when closed.</summary>
        private static void DrawHeader(UiPainter p, RectangleF r, SectionItem header)
        {
            var c = p.Skin.Colours;
            p.Panel(r, raised: header.Expanded);
            float cy = r.Y + r.Height / 2f;
            float cx = r.X + 26f;
            var colour = header.Expanded ? c.Accent : c.Muted;
            if (header.Expanded)
            {
                p.Line(new Vector2(cx - 6f, cy - 3f), new Vector2(cx, cy + 3f), 2.4f, colour);
                p.Line(new Vector2(cx, cy + 3f), new Vector2(cx + 6f, cy - 3f), 2.4f, colour);
            }
            else
            {
                p.Line(new Vector2(cx - 3f, cy - 6f), new Vector2(cx + 3f, cy), 2.4f, colour);
                p.Line(new Vector2(cx + 3f, cy), new Vector2(cx - 3f, cy + 6f), 2.4f, colour);
            }
            p.TextMiddle(header.Name, r.X + 52f, cy, 17f, c.Text, FontFace.Text, FontWeight.SemiBold);
        }

        /// <summary>One settings row at <paramref name="top"/>; returns the dropdown's rectangle (the control's, or empty).</summary>
        private static RectangleF DrawSetting(UiPainter p, Setting setting, float top, float height, float x0, float xr, Scene scene, bool dropdownOpen, Action<HitPart, int, RectangleF, RectangleF> report)
        {
            var c = p.Skin.Colours;
            string query = scene.Query;
            bool description = ShowsDescription(setting, scene);
            var labelColour = setting.Enabled ? c.Text : c.Muted;
            // A remark under the row body: a text field's edit hint, or what a dropdown or colour row says about its choice.
            string? under = setting.Control switch
            {
                TextFieldControl { Edit.Hint: { Length: > 0 } hint } => hint,
                DropdownControl { Note: { } remark } => remark.Text,
                ColourControl { Note: { } remark } => remark.Text,
                _ => null
            };
            float body = under != null ? 64f : height;
            float cy = top + body / 2f;

            void Hit(HitPart part, RectangleF rect, int sub = 0, RectangleF track = default)
            {
                if (setting.Enabled) report(part, sub, rect, track);
            }

            // Rows of a track or swatches put the label on top and the controls under it; the others centre label and control on one line.
            bool stacked = setting.Control is SliderControl or MiniSlidersControl or SwatchesControl;
            float controlTop = top;
            if (stacked)
            {
                DrawHighlighted(p, setting.Label, x0, top + 10f, 18f, FontWeight.SemiBold, labelColour, query);
                controlTop = top + 32f;
                if (description)
                {
                    DrawHighlighted(p, p.Fit(setting.Description, xr - x0, 15f), x0, top + 36f, 15f, FontWeight.Regular, c.Muted, query);
                    controlTop += DescriptionExtra;
                }
            }
            else
            {
                float textTop = description ? top + (body - 46f) / 2f : cy - 11f;
                DrawHighlighted(p, setting.Label, x0, textTop, 18f, FontWeight.SemiBold, labelColour, query);
            }

            RectangleF bounds;
            RectangleF anchor = default;
            FieldNote? note = null;
            switch (setting.Control)
            {
                case SliderControl slider:
                    {
                        float fieldCy = controlTop + 8f + NumberFieldHeight / 2f;
                        var field = NumberFieldRect(xr, fieldCy);
                        var track = new RectangleF(x0, fieldCy - 3f, field.X - TrackGap - x0, 6f);
                        DrawTrack(p, track, slider.Fraction, 10f);
                        DrawNumberField(p, field, slider.Value, slider.Edit);
                        Hit(HitPart.Slider, new RectangleF(track.X - 12f, fieldCy - 14f, track.Width + 24f, 28f), 0, track);
                        Hit(HitPart.Field, field);
                        note = slider.Note;
                        bounds = new RectangleF(x0 - 4f, fieldCy - 26f, xr - x0 + 8f, 52f);
                        break;
                    }
                case MiniSlidersControl mini:
                    {
                        for (int i = 0; i < mini.Sliders.Count; i++)
                        {
                            float rowCy = controlTop + 8f + NumberFieldHeight / 2f + i * 50f;
                            var field = NumberFieldRect(xr, rowCy);
                            var track = new RectangleF(x0 + 28f, rowCy - 3f, field.X - TrackGap - x0 - 28f, 6f);
                            p.TextMiddle(i < AxisNames.Length ? AxisNames[i] : (i + 1).ToString(), x0, rowCy, 15f, c.Muted, FontFace.Text, FontWeight.SemiBold);
                            DrawTrack(p, track, mini.Sliders[i].Fraction, 9f);
                            DrawNumberField(p, field, mini.Sliders[i].Value, mini.Edit?.Part == i ? mini.Edit : null);
                            Hit(HitPart.Slider, new RectangleF(track.X - 8f, rowCy - 14f, track.Width + 16f, 28f), i, track);
                            Hit(HitPart.Field, field, i);
                        }
                        note = mini.Note;
                        bounds = new RectangleF(x0 - 4f, controlTop, xr - x0 + 8f, 100f);
                        break;
                    }
                case SwatchesControl swatches:
                    {
                        const float size = 32f;
                        const float pitch = 70f;
                        float y = controlTop + 12f;
                        for (int i = 0; i < swatches.Swatches.Count; i++)
                        {
                            float x = x0 + i * pitch;
                            DrawSwatch(p, new RectangleF(x, y, size, size), Colour4.FromHex(swatches.Swatches[i].Hex));
                            p.Text(swatches.Swatches[i].Label, x + size / 2f, y + size + 12f, 14f, c.Text, p.Skin.Type.NumberFace, FontWeight.SemiBold, TextAlign.Centre, tabular: true);
                        }
                        bounds = default;
                        break;
                    }
                case ToggleControl toggle:
                    bounds = DrawToggle(p, xr, cy, toggle.On);
                    Hit(HitPart.Toggle, bounds);
                    break;
                case ToggleSwatchControl toggleSwatch:
                    {
                        bounds = DrawToggle(p, xr, cy, toggleSwatch.On);
                        Hit(HitPart.Toggle, bounds);
                        var swatch = new RectangleF(bounds.X - 28f - 36f, cy - 16f, 32f, 32f);
                        DrawSwatch(p, swatch, Colour4.FromHex(toggleSwatch.Hex));
                        bounds = new RectangleF(swatch.X, bounds.Y, bounds.Right - swatch.X, bounds.Height);
                        break;
                    }
                case ColourControl colour:
                    {
                        var field = DrawColourField(p, xr, cy, colour.Hex, colour.Typing);
                        bounds = field.Bounds;
                        Hit(HitPart.Colour, bounds);
                        Hit(HitPart.ColourSwatch, field.Swatch);
                        break;
                    }
                case DropdownControl dropdown:
                    anchor = new RectangleF(xr - DropdownWidth, cy - 21f, DropdownWidth, 42f);
                    DrawDropdown(p, anchor, dropdown.Selected >= 0 ? dropdown.Options[dropdown.Selected] : dropdown.Fallback ?? "", dropdownOpen);
                    Hit(HitPart.Dropdown, anchor);
                    bounds = anchor;
                    break;
                case ButtonControl button:
                    {
                        float buttonWidth = p.Measure(button.Text, 16f, FontFace.Text, FontWeight.Medium) + 56f;
                        bounds = new RectangleF(xr - buttonWidth, cy - 21f, buttonWidth, 42f);
                        p.Button(bounds, button.Text);
                        Hit(HitPart.Button, bounds);
                        break;
                    }
                case KeyBindingControl keyBinding:
                    bounds = DrawKeyBinding(p, xr, cy, keyBinding);
                    Hit(HitPart.Button, bounds);
                    // The row's top right, where other rows put a remark, is the button's, so the remark goes to the button's left; the
                    // description is fitted to what is left of the row before the chip.
                    if (keyBinding.Note != null)
                    {
                        float chipRight = bounds.X - 14f;
                        float chipLeft = chipRight - DrawFieldNote(p, chipRight, cy - 13f, keyBinding.Note.Text);
                        bounds = new RectangleF(chipLeft, bounds.Y, bounds.Right - chipLeft, bounds.Height);
                    }
                    break;
                case TextFieldControl textField:
                    bounds = TextFieldRect(xr, cy, DropdownWidth);
                    DrawTextField(p, bounds, textField.Value, textField.Placeholder, textField.Edit);
                    Hit(HitPart.TextField, bounds);
                    break;
                default:
                    throw new InvalidOperationException($"ERR_UI_SIDEBAR_CONTROL: no sidebar drawing for {setting.Control.GetType().Name}");
            }

            if (description && !stacked)
            {
                float textTop = top + (body - 46f) / 2f;
                float room = Math.Max(120f, (bounds.X > 0f ? bounds.X : xr) - 16f - x0);
                DrawHighlighted(p, p.Fit(setting.Description, room, 15f), x0, textTop + 25f, 15f, FontWeight.Regular, c.Muted, query);
            }

            // A remark on the last commit sits at the row's top right, level with the label, so the row keeps its height.
            if (note != null) DrawFieldNote(p, xr, top + 6f, note.Text);
            // The remark under the body sits 4 px below it so it clears an active focus ring around a raised field.
            if (under != null) DrawFieldNote(p, xr, top + body + 4f, under);

            if (!setting.Enabled && bounds.Width > 0f)
            {
                // A scrim of the panel's own colour dims whatever control was drawn.
                var (face, _) = p.PanelFace();
                p.Fill(new RectangleF(bounds.X - 4f, bounds.Y - 4f, bounds.Width + 8f, bounds.Height + 12f), face.MultiplyAlpha(0.62f), 8f);
                anchor = default;
            }
            return anchor;
        }
    }
}
