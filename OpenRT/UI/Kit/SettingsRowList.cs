using System;
using System.Collections.Generic;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using static OpenRT.UI.Kit.KitControls;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// The lines of each row description at the width it was last asked for. A screen keeps one, so a list that is drawn
    /// every frame splits each description only once. Draw thread only.
    /// </summary>
    internal sealed class TextWrapCache
    {
        // Enough for every row of every section at the two widths the settings use; past it the cache starts over.
        private const int Capacity = 512;

        private readonly Dictionary<(string Text, int Width, float Size), string[]> lines = new();

        /// <summary>
        /// <paramref name="text"/> split at spaces into lines of at most <paramref name="width"/>, never more than
        /// <paramref name="maxLines"/>: the last one then holds the rest, and like a single word that is wider than a line it
        /// is for the caller to cut.
        /// </summary>
        public IReadOnlyList<string> Lines(UiPainter p, string text, float width, float size, int maxLines)
        {
            var key = (text, (int)width, size);
            if (lines.TryGetValue(key, out var known)) return known;

            var split = new List<string>(maxLines);
            var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string line = "";
            for (int i = 0; i < words.Length; i++)
            {
                string longer = line.Length == 0 ? words[i] : line + " " + words[i];
                if (line.Length == 0 || p.Measure(longer, size) <= width)
                {
                    line = longer;
                    continue;
                }
                if (split.Count == maxLines - 1)
                {
                    line = line + " " + string.Join(' ', words, i, words.Length - i);
                    break;
                }
                split.Add(line);
                line = words[i];
            }
            if (line.Length > 0) split.Add(line);

            if (lines.Count >= Capacity) lines.Clear();
            return lines[key] = split.ToArray();
        }
    }

    /// <summary>
    /// The scrolling list of settings, shared by the settings panel and the full settings page: flat rows divided by thin
    /// lines, each with its name and short description on the left and its control on the right. Group labels and the result
    /// of an import are items of the same list. The controls, number fields and hit parts are the kit's own.
    /// </summary>
    internal static class SettingsRowList
    {
        /// <param name="Query">The normalized search, highlighted in names and descriptions; empty when not searching.</param>
        /// <param name="OpenDropdown">The label of the row whose dropdown is open, or null.</param>
        /// <param name="Hovered">The highlighted option in the open dropdown.</param>
        /// <param name="ScrollOffset">How far the list is scrolled up, in pixels.</param>
        /// <param name="RevealRow">A row to scroll just far enough to show (with the group label above it), or null.</param>
        /// <param name="RevealNearTop">The revealed row goes two rows below the top instead, so a dropdown's list opens under it.</param>
        internal sealed record Scene(string Query, string? OpenDropdown, int Hovered, float ScrollOffset, int DropdownFirst, string? RevealRow = null, bool RevealNearTop = false);

        internal const float MinRowHeight = 72f;
        internal const float GroupLabelHeight = 40f;
        internal const float DropdownWidth = 240f;

        private const float NameSize = 17f;
        private const float NameHeight = 22f;
        private const float DescriptionSize = 15f;
        private const float DescriptionLineHeight = 20f;
        private const int DescriptionLines = 3;
        private const float RowPad = 12f;
        private const float ColumnGap = 24f;
        private const float TopPad = 4f;
        private const float EndPad = 12f;

        private const float FieldWidth = 124f;
        private const float TrackWidth = 150f;
        private const float TrackGap = 14f;
        private const float AxisWidth = 22f;
        private const float SliderWidth = TrackWidth + TrackGap + FieldWidth;
        private const float MiniPitch = 46f;
        private const float ToggleWidth = 102f;
        private const float ToggleSwatchWidth = 160f;
        private const float ColourWidth = 188f;
        private const float SwatchSize = 32f;
        private const float SwatchPitch = 70f;
        private const float SwatchStripHeight = 66f;

        /// <summary>A row's place in the list and the lines its description takes there.</summary>
        private readonly record struct Placed(Item Item, float Top, float Height, IReadOnlyList<string> Lines);

        // What stands before each slider of a row with several; past the two axes, its number.
        private static string AxisName(int index) => index switch
        {
            0 => Texts.Settings.FirstAxisLetter(),
            1 => Texts.Settings.SecondAxisLetter(),
            _ => (index + 1).ToString()
        };

        private static float ButtonWidth(UiPainter p, string text) => p.Measure(text, 16f, FontFace.Text, FontWeight.Medium) + 56f;

        // How much of a row's width its control takes at the right; a control drawn under the text takes none.
        private static float ControlWidth(UiPainter p, Control control) => control switch
        {
            DropdownControl or TextFieldControl => DropdownWidth,
            SliderControl => SliderWidth,
            MiniSlidersControl => SliderWidth + AxisWidth,
            ToggleControl => ToggleWidth,
            ToggleSwatchControl => ToggleSwatchWidth,
            ButtonControl button => ButtonWidth(p, button.Text),
            KeyBindingControl key => Math.Max(KeyBindingMinWidth, ButtonWidth(p, key.Text)),
            ColourControl => ColourWidth,
            _ => 0f
        };

        private static float ControlHeight(Control control) => control switch
        {
            MiniSlidersControl mini => mini.Sliders.Count * MiniPitch,
            ToggleControl or ToggleSwatchControl => 28f,
            _ => 42f
        };

        // What a row says under its body: a text field's edit hint, or a remark on the last change.
        private static string? RemarkOf(Control control) => control switch
        {
            TextFieldControl { Edit.Hint: { Length: > 0 } hint } => hint,
            DropdownControl { Note: { } note } => note.Text,
            ColourControl { Note: { } note } => note.Text,
            SliderControl { Note: { } note } => note.Text,
            MiniSlidersControl { Note: { } note } => note.Text,
            KeyBindingControl { Note: { } note } => note.Text,
            _ => null
        };

        private static float TextHeight(int lines) => NameHeight + (lines > 0 ? 3f + lines * DescriptionLineHeight : 0f);

        private static float BodyHeight(Setting setting, int lines) => setting.Control is SwatchesControl
            ? TextHeight(lines) + SwatchStripHeight + RowPad * 2f
            : Math.Max(MinRowHeight, Math.Max(TextHeight(lines), ControlHeight(setting.Control)) + RowPad * 2f);

        private static Placed Place(UiPainter p, TextWrapCache wrap, Item item, float top, float width)
        {
            switch (item)
            {
                case Heading:
                    return new Placed(item, top, GroupLabelHeight, Array.Empty<string>());
                case Setting setting:
                    float control = ControlWidth(p, setting.Control);
                    float textWidth = control > 0f ? width - control - ColumnGap : width;
                    var lines = setting.Description.Length == 0
                        ? Array.Empty<string>()
                        : wrap.Lines(p, setting.Description, textWidth, DescriptionSize, DescriptionLines);
                    float remark = RemarkOf(setting.Control) != null ? NoteHeight : 0f;
                    return new Placed(item, top, BodyHeight(setting, lines.Count) + remark, lines);
                default:
                    return new Placed(item, top, KitControls.HeightOf(item), Array.Empty<string>());
            }
        }

        /// <summary>
        /// Draws <paramref name="items"/> as a scrolling list in <paramref name="area"/>, text from <paramref name="x0"/> and
        /// controls ending at <paramref name="xr"/>, with a scrollbar when they do not fit and any open dropdown's list over
        /// them, which stays under <paramref name="dropdownTop"/>. The clickable parts of the visible rows are added to
        /// <paramref name="hits"/>, least specific first.
        /// </summary>
        internal static RowsLayout Draw(UiPainter p, RectangleF area, float x0, float xr, float dropdownTop, IReadOnlyList<Item> items, Scene scene, TextWrapCache wrap, ICollection<RowHit>? hits)
        {
            var c = p.Skin.Colours;
            float listTop = area.Y, listBottom = area.Bottom, listHeight = area.Height;
            var placed = new List<Placed>(items.Count);
            float content = TopPad;
            foreach (var item in items)
            {
                var row = Place(p, wrap, item, content, xr - x0);
                placed.Add(row);
                content += row.Height;
            }
            content += EndPad;

            float maxOffset = Math.Max(0f, content - listHeight);
            float offset = Math.Clamp(OffsetFor(placed, scene, listHeight), 0f, maxOffset);
            (RectangleF Anchor, DropdownControl Dropdown, int Index)? open = null;

            void Report(HitPart part, int index, int sub, RectangleF rect, RectangleF track = default)
            {
                if (hits == null) return;
                float left = Math.Max(rect.X, area.X), top = Math.Max(rect.Y, area.Y);
                float right = Math.Min(rect.Right, area.Right), bottom = Math.Min(rect.Bottom, area.Bottom);
                if (right <= left || bottom <= top) return;
                hits.Add(new RowHit(part, index, sub, new RectangleF(left, top, right - left, bottom - top), track));
            }

            p.Renderer.PushScissor(area);
            bool previousIsSetting = false;
            bool previousIsEntry = false;
            for (int index = 0; index < placed.Count; index++)
            {
                var row = placed[index];
                float y = listTop + row.Top - offset;
                if (y + row.Height >= listTop && y <= listBottom)
                {
                    switch (row.Item)
                    {
                        case Heading heading:
                            p.Label(heading.Text, x0, y + 16f);
                            break;
                        case Setting setting:
                            if (previousIsSetting) p.Divider(x0, y, xr - x0);
                            Report(HitPart.Row, index, 0, new RectangleF(x0 - 14f, y, xr - x0 + 28f, row.Height));
                            int itemIndex = index;
                            bool dropdownOpen = setting.Label == scene.OpenDropdown;
                            var anchor = DrawSetting(p, setting, row.Lines, y, x0, xr, scene.Query, dropdownOpen,
                                (part, sub, rect, track) => Report(part, itemIndex, sub, rect, track));
                            if (dropdownOpen && setting.Control is DropdownControl dropdown) open = (anchor, dropdown, index);
                            break;
                        case StatusItem status:
                            StatusCard(p, new RectangleF(x0, y + 16f, xr - x0, row.Height - 32f), status.Failed, status.Headline, status.Counts);
                            break;
                        case EntryItem entry:
                            DrawEntry(p, entry, y, x0, xr, previousIsEntry);
                            break;
                    }
                }
                previousIsSetting = row.Item is Setting;
                previousIsEntry = row.Item is EntryItem;
            }
            p.Renderer.PopScissor();

            if (content > listHeight)
            {
                var track = new RectangleF(area.Right - 14f, listTop + 4f, 6f, listHeight - 8f);
                p.Fill(track, UiPainter.Over(c.Text.MultiplyAlpha(0.10f), c.Surface), 3f);
                float thumbHeight = Math.Max(40f, track.Height * listHeight / content);
                float thumbY = track.Y + (track.Height - thumbHeight) * (offset / (content - listHeight));
                p.Fill(new RectangleF(track.X, thumbY, track.Width, thumbHeight), c.Muted, 3f);
            }

            // An open dropdown is drawn last so its list covers the rows under it.
            int dropdownFirst = scene.DropdownFirst;
            if (open is var (anchorRect, dropdownControl, openIndex))
            {
                var geometry = DropdownListGeometry(p, anchorRect, dropdownControl.Options.Count, scene.Hovered, scene.DropdownFirst, dropdownTop, listBottom + 4f);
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
        private static float OffsetFor(List<Placed> placed, Scene scene, float listHeight)
        {
            if (scene.RevealRow == null) return scene.ScrollOffset;

            for (int i = 0; i < placed.Count; i++)
            {
                if (placed[i].Item is not Setting setting || setting.Label != scene.RevealRow) continue;
                if (scene.RevealNearTop) return placed[i].Top - MinRowHeight * 2f;
                // The group label directly above a row scrolls into view with it.
                float start = i > 0 && placed[i - 1].Item is Heading ? placed[i - 1].Top : placed[i].Top;
                float end = placed[i].Top + placed[i].Height;
                if (start - TopPad < scene.ScrollOffset) return start - TopPad;
                if (end > scene.ScrollOffset + listHeight) return end - listHeight;
                return scene.ScrollOffset;
            }
            return scene.ScrollOffset;
        }

        /// <summary>One settings row at <paramref name="top"/>; returns the dropdown's rectangle (the control's, or empty).</summary>
        private static RectangleF DrawSetting(UiPainter p, Setting setting, IReadOnlyList<string> lines, float top, float x0, float xr, string query, bool dropdownOpen, Action<HitPart, int, RectangleF, RectangleF> report)
        {
            var c = p.Skin.Colours;
            var face = c.Surface;
            float body = BodyHeight(setting, lines.Count);
            bool stacked = setting.Control is SwatchesControl;
            float control = ControlWidth(p, setting.Control);
            float textWidth = control > 0f ? xr - x0 - control - ColumnGap : xr - x0;
            float textTop = stacked ? top + RowPad : top + (body - TextHeight(lines.Count)) / 2f;
            // A stacked row's controls have the lower part to themselves, so its centre line is the text's.
            float cy = stacked ? textTop + TextHeight(lines.Count) / 2f : top + body / 2f;

            void Hit(HitPart part, RectangleF rect, int sub = 0, RectangleF track = default)
            {
                if (setting.Enabled) report(part, sub, rect, track);
            }

            var nameColour = setting.Enabled ? c.Text : c.Muted;
            DrawHighlighted(p, p.Fit(setting.Label, textWidth, NameSize, FontFace.Text, FontWeight.SemiBold), x0, textTop, NameSize, FontWeight.SemiBold, nameColour, query, face);
            for (int i = 0; i < lines.Count; i++)
                DrawHighlighted(p, p.Fit(lines[i], textWidth, DescriptionSize), x0, textTop + NameHeight + 3f + i * DescriptionLineHeight, DescriptionSize, FontWeight.Regular, c.Muted, query, face);

            RectangleF bounds = default;
            RectangleF anchor = default;
            switch (setting.Control)
            {
                case SliderControl slider:
                    {
                        var field = new RectangleF(xr - FieldWidth, cy - NumberFieldHeight / 2f, FieldWidth, NumberFieldHeight);
                        var track = new RectangleF(field.X - TrackGap - TrackWidth, cy - 3f, TrackWidth, 6f);
                        DrawTrack(p, track, slider.Fraction, 9f);
                        DrawNumberField(p, field, slider.Value, slider.Edit);
                        Hit(HitPart.Slider, new RectangleF(track.X - 12f, cy - 14f, track.Width + 24f, 28f), 0, track);
                        Hit(HitPart.Field, field);
                        bounds = new RectangleF(track.X - 10f, field.Y, xr - track.X + 10f, field.Height);
                        break;
                    }
                case MiniSlidersControl mini:
                    {
                        float first = cy - (mini.Sliders.Count - 1) * MiniPitch / 2f;
                        for (int i = 0; i < mini.Sliders.Count; i++)
                        {
                            float rowCy = first + i * MiniPitch;
                            var field = new RectangleF(xr - FieldWidth, rowCy - NumberFieldHeight / 2f, FieldWidth, NumberFieldHeight);
                            var track = new RectangleF(field.X - TrackGap - TrackWidth, rowCy - 3f, TrackWidth, 6f);
                            p.TextMiddle(AxisName(i), track.X - AxisWidth, rowCy, 15f, c.Muted, FontFace.Text, FontWeight.SemiBold);
                            DrawTrack(p, track, mini.Sliders[i].Fraction, 9f);
                            DrawNumberField(p, field, mini.Sliders[i].Value, mini.Edit?.Part == i ? mini.Edit : null);
                            Hit(HitPart.Slider, new RectangleF(track.X - 8f, rowCy - 14f, track.Width + 16f, 28f), i, track);
                            Hit(HitPart.Field, field, i);
                        }
                        float height = mini.Sliders.Count * MiniPitch;
                        bounds = new RectangleF(xr - SliderWidth - AxisWidth, cy - height / 2f, SliderWidth + AxisWidth, height);
                        break;
                    }
                case SwatchesControl swatches:
                    {
                        float y = textTop + TextHeight(lines.Count) + 10f;
                        for (int i = 0; i < swatches.Swatches.Count; i++)
                        {
                            float x = x0 + 8f + i * SwatchPitch;
                            DrawSwatch(p, new RectangleF(x, y, SwatchSize, SwatchSize), Colour4.FromHex(swatches.Swatches[i].Hex));
                            p.Text(swatches.Swatches[i].Label, x + SwatchSize / 2f, y + SwatchSize + 12f, 14f, c.Text, p.Skin.Type.NumberFace, FontWeight.SemiBold, TextAlign.Centre, tabular: true);
                        }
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
                        var swatch = new RectangleF(bounds.X - 28f - 26f, cy - 16f, SwatchSize, SwatchSize);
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
                        float width = ButtonWidth(p, button.Text);
                        bounds = new RectangleF(xr - width, cy - 21f, width, 42f);
                        p.Button(bounds, button.Text);
                        Hit(HitPart.Button, bounds);
                        break;
                    }
                case KeyBindingControl keyBinding:
                    bounds = DrawKeyBinding(p, xr, cy, keyBinding);
                    Hit(HitPart.Button, bounds);
                    break;
                case TextFieldControl textField:
                    bounds = TextFieldRect(xr, cy, DropdownWidth);
                    DrawTextField(p, bounds, textField.Value, textField.Placeholder, textField.Edit);
                    Hit(HitPart.TextField, bounds);
                    break;
                default:
                    throw new InvalidOperationException($"ERR_UI_SETTINGS_CONTROL: no row drawing for {setting.Control.GetType().Name}");
            }

            // The remark sits under the body, clear of the focus ring around the control above it.
            if (RemarkOf(setting.Control) is { } remark) DrawFieldNote(p, xr, top + body - 4f, remark);

            if (!setting.Enabled && bounds.Width > 0f)
            {
                // A scrim of the panel's own colour dims whatever control was drawn.
                p.Fill(new RectangleF(bounds.X - 4f, bounds.Y - 4f, bounds.Width + 8f, bounds.Height + 12f), face.MultiplyAlpha(0.62f), 8f);
                anchor = default;
            }
            return anchor;
        }
    }
}
