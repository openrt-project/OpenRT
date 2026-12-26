using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Localization;
using OpenRT.UI.Audit;
using OpenRT.UI.Screens;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// The drawing pieces of the settings screen and of the skin editor: the top bar, the key hint strip, the section
    /// rail, rows of label, description and control, and the controls themselves. Everything is drawn from plain values;
    /// the screens build those values from the live settings or skin and use the hit regions reported while drawing, and
    /// the mocks (<c>OpenRT.UI.Preview</c>) draw example values through the same code, so both look the same.
    /// </summary>
    internal static class KitControls
    {
        // ---------------------------------------------------------------- row model

        internal abstract record Control;

        /// <param name="Selected">The chosen option, or -1 when the value is not one of the options (then <paramref name="Fallback"/> is shown).</param>
        /// <param name="Note">The remark under the row; the row is taller while it shows.</param>
        internal sealed record DropdownControl(IReadOnlyList<string> Options, int Selected, string? Fallback = null, FieldNote? Note = null) : Control;

        /// <summary>A number field being typed in: its text, and whether all of it is selected (the next character replaces it).</summary>
        /// <param name="Part">Which of a row's number fields: 0 for a slider, the slider's place in a row of several.</param>
        /// <param name="OutOfRange">The draft is a number outside the range, which committing would limit: the field is outlined as a warning.</param>
        internal sealed record FieldEdit(int Part, string Draft, bool Selected, bool OutOfRange = false);

        /// <summary>What a number field's last commit tells the player; shown under the row's field until the next edit.</summary>
        internal sealed record FieldNote
        {
            private readonly Func<string> words;

            /// <param name="words">Gives the remark: a remark that is kept holds this, so that it follows the words in use.</param>
            public FieldNote(Func<string> words) => this.words = words;

            /// <summary>A remark made where it is drawn.</summary>
            public FieldNote(string text) : this(() => text)
            {
            }

            public string Text => words();
        }

        /// <param name="Value">The value as text, for the number field beside the track.</param>
        /// <param name="Edit">The number field's typed text while it is edited; null when it is not.</param>
        /// <param name="Note">The remark under the field; the row is taller while it shows.</param>
        internal sealed record SliderControl(float Fraction, string Value, FieldEdit? Edit = null, FieldNote? Note = null) : Control;

        internal sealed record ToggleControl(bool On) : Control;

        internal sealed record ToggleSwatchControl(bool On, string Hex) : Control;

        internal sealed record ButtonControl(string Text) : Control;

        /// <summary>A key binding shown as a button holding the key's name; <paramref name="Waiting"/> draws it as the row waiting for the next key.</summary>
        /// <param name="Note">The remark about the last key refused; the page's row is taller while it shows.</param>
        internal sealed record KeyBindingControl(string Text, bool Waiting, FieldNote? Note = null) : Control;

        /// <param name="Selected">The swatch that has the keyboard's choice, or -1.</param>
        /// <param name="Typing">The hex text being typed for the selected swatch, shown under it with a caret; null when not typing.</param>
        internal sealed record SwatchesControl(IReadOnlyList<(string Label, string Hex)> Swatches, int Selected = -1, string? Typing = null) : Control;

        /// <param name="Edit">The number field being typed in, or null; <see cref="FieldEdit.Part"/> picks the slider.</param>
        /// <param name="Note">The remark under the row's fields; the row is taller while it shows.</param>
        internal sealed record MiniSlidersControl(IReadOnlyList<(float Fraction, string Value)> Sliders, FieldEdit? Edit = null, FieldNote? Note = null) : Control;

        /// <summary>A colour edited as a hex value with a swatch.</summary>
        /// <param name="Hex">The colour in use; the swatch shows it.</param>
        /// <param name="Typing">The hex text being typed, shown in the field with a caret; null when the field is not being edited.</param>
        /// <param name="Note">The remark under the row; the row is taller while it shows.</param>
        internal sealed record ColourControl(string Hex, string? Typing = null, FieldNote? Note = null) : Control;

        /// <summary>A file choice shown as a closed dropdown holding the file name; <paramref name="Scale"/> is drawn before it when not null.</summary>
        /// <param name="Edit">The scale's number field being typed in, or null.</param>
        /// <param name="Note">The remark under the scale's field; the row is taller while it shows.</param>
        internal sealed record FileControl(string File, string? Scale = null, FieldEdit? Edit = null, FieldNote? Note = null) : Control;

        /// <summary>Inline edit-mode pill text shown under an active single-line text field.</summary>
        internal static string TextFieldEditHint => Texts.Common.TextFieldKeys();

        /// <summary>A text field being typed in: its draft text, whether all of it is selected, and an optional inline edit hint.</summary>
        internal sealed record TextFieldEditState(string Draft, bool Selected = false, Func<string>? HintWords = null)
        {
            public string? Hint => HintWords?.Invoke();
        }

        /// <summary>A single-line text field showing <paramref name="Value"/>, or <paramref name="Placeholder"/> when blank.</summary>
        /// <param name="Edit">The typed draft while the field is being edited; null when committed.</param>
        internal sealed record TextFieldControl(string Value, string Placeholder, TextFieldEditState? Edit = null) : Control;

        /// <summary>The name a file row shows while the skin sets no file, and the first choice of its list.</summary>
        internal static string DefaultFile => Texts.Skins.FileBuiltIn();

        /// <summary>The choices of a file row's open list: the game's default, or a file picked in the system's file picker.</summary>
        internal static IReadOnlyList<string> FileChoices => new[] { DefaultFile, Texts.Skins.ChooseFile() };

        internal abstract record Item;

        internal sealed record Heading(string Text) : Item;

        /// <param name="Description">One line under the label; empty for a row that has only a label.</param>
        /// <param name="Enabled">False dims the row's control and text: the setting only applies while another is on.</param>
        internal sealed record Setting(string Label, string Description, Control Control, bool Enabled = true) : Item;

        /// <summary>How an <see cref="EntryItem"/>'s tag is coloured.</summary>
        internal enum EntryTone
        {
            Good,
            Accent,
            Muted,
            Bad
        }

        /// <summary>
        /// A result card as a list item: <see cref="StatusCard"/> with the counts under the headline, in its own row so it
        /// scrolls with the settings above it.
        /// </summary>
        internal sealed record StatusItem(bool Failed, string Headline, IReadOnlyList<(string Label, int Count)> Counts) : Item;

        /// <summary>One line of a report: a path, a coloured tag and a detail.</summary>
        internal sealed record EntryItem(string Path, string Tag, EntryTone Tone, string Detail) : Item;

        /// <param name="Focus">The label of the row the keyboard focus is on, or null.</param>
        /// <param name="Query">The typed search, highlighted in labels and descriptions; empty when not searching.</param>
        /// <param name="OpenDropdown">The label of the row whose dropdown is open, or null.</param>
        /// <param name="Hovered">The highlighted option in the open dropdown.</param>
        /// <param name="ScrollTo">A row label that is scrolled to near the top of the list, or null to use <paramref name="ScrollOffset"/>.</param>
        /// <param name="ScrollOffset">How far the rows are scrolled up, in pixels; clamped to the content.</param>
        /// <param name="DropdownFirst">The first option shown when the open dropdown has more options than fit.</param>
        internal sealed record RowScene(string? Focus, string Query, string? OpenDropdown, int Hovered, string? ScrollTo, float ScrollOffset = 0f, int DropdownFirst = 0);

        /// <param name="ListTop">Where the first row starts.</param>
        /// <param name="ContentHeight">The height of all rows together, before scrolling.</param>
        /// <param name="ListHeight">The height of the visible list.</param>
        /// <param name="Offset">How far the rows were scrolled up.</param>
        /// <param name="DropdownFirst">The first option the open dropdown showed.</param>
        internal readonly record struct RowsLayout(float ListTop, float ContentHeight, float ListHeight = 0f, float Offset = 0f, int DropdownFirst = 0);

        /// <summary>What a <see cref="RowHit"/> stands for.</summary>
        internal enum HitPart
        {
            /// <summary>The whole row of a setting.</summary>
            Row,
            Toggle,
            Dropdown,
            Slider,

            /// <summary>A slider's number field (<see cref="RowHit.Sub"/> is the slider it belongs to).</summary>
            Field,
            /// <summary>A single-line text field.</summary>
            TextField,
            Button,
            /// <summary>A colour row's hex field and swatch together; a press on the hex text types in place.</summary>
            Colour,
            /// <summary>
            /// A colour row's swatch, reported after the <see cref="Colour"/> hit that holds it. Screens resolve a press from the
            /// last hit that contains the point, so a press on the swatch opens the colour picker and one elsewhere on the control types the hex.
            /// </summary>
            ColourSwatch,
            /// <summary>One swatch of a swatch row (<see cref="RowHit.Sub"/>).</summary>
            Swatch,
            /// <summary>An option of the open dropdown (<see cref="RowHit.Sub"/>).</summary>
            Option,
            /// <summary>The open dropdown's list as a whole, so a click inside it that misses every option is not a click on the rows under it.</summary>
            DropdownList
        }

        /// <summary>
        /// A clickable part of a drawn list, in canvas units, clipped to the visible list. <paramref name="Index"/> is the item's
        /// position in the drawn items; <paramref name="Sub"/> the option or slider number; <paramref name="Track"/> the exact
        /// track of a slider, whose left and right ends map to 0 and 1 (the hit area <paramref name="Rect"/> is a little larger).
        /// </summary>
        internal readonly record struct RowHit(HitPart Part, int Index, int Sub, RectangleF Rect, RectangleF Track = default);

        /// <param name="Matches">The search matches in the section, shown as a count chip when above zero.</param>
        /// <param name="Highlight">The tab's text is drawn at full strength although it is not the active one.</param>
        internal sealed record RailTab(string Name, bool Active, int Matches = 0, bool Highlight = false);

        internal const float RowHeight = 62f;

        /// <summary>How much taller a row is while a number field's remark shows under it.</summary>
        internal const float NoteHeight = 30f;
        internal const float HeadingHeight = 40f;
        internal const float SwatchRowHeight = 120f;
        internal const float EntryHeight = 36f;
        internal const float DropdownWidth = 300f;
        internal const float DropdownItemHeight = 38f;
        internal const float RailWidth = 300f;
        internal const float RailTabHeight = 46f;

        private const float StatusCardHeight = 72f;
        private const float StatusCardWithCountsHeight = 118f;
        private const float StatusItemMargin = 16f;

        internal static Setting Dropdown(string label, string description, int selected, params string[] options) =>
            new(label, description, new DropdownControl(options, selected));

        internal static Setting Slider(string label, string description, float value, float min, float max, string text, bool enabled = true) =>
            new(label, description, new SliderControl((value - min) / (max - min), text), enabled);

        internal static Setting Toggle(string label, string description, bool on, bool enabled = true) =>
            new(label, description, new ToggleControl(on), enabled);

        internal static Setting ButtonRow(string label, string description, string text) => new(label, description, new ButtonControl(text));

        internal static Setting TextField(string label, string description, string value, string placeholder, TextFieldEditState? edit = null, bool enabled = true) =>
            new(label, description, new TextFieldControl(value, placeholder, edit), enabled);

        // ---------------------------------------------------------------- screen frame

        /// <summary>
        /// The top bar: the app mark, the screen's name as the active tab, <paramref name="detail"/> after it, then
        /// <paramref name="actions"/> and Back at the right edge. Returns Back's rectangle; when <paramref name="actionRects"/>
        /// is given, each action's rectangle is added to it, in the order of <paramref name="actions"/>.
        /// </summary>
        internal static RectangleF Topbar(UiPainter p, RectangleF r, string screen, string? detail = null, IReadOnlyList<(string Text, bool Primary)>? actions = null, IList<RectangleF>? actionRects = null)
        {
            var skin = p.Skin;
            var c = skin.Colours;
            float cy = r.Y + r.Height / 2f;
            p.Fill(new RectangleF(r.X, cy - 9f, 18f, 18f), p.AccentOnBackdrop, Math.Min(skin.Shape.Radius, 5f));
            p.TextMiddle("OpenRT", r.X + 30f, cy, 26f, p.OnBackdrop, skin.Type.TitleFace, FontWeight.Bold);

            // The song select's active tab, with the screen's name.
            float x = r.X + 230f;
            float w = p.Measure(screen, 17f, FontFace.Text, FontWeight.SemiBold);
            var tabColour = p.OnBackdrop;
            if (skin.AccentFill)
            {
                p.Panel(new RectangleF(x - 16f, cy - 19f, w + 32f, 38f), raised: true, highlighted: true);
                tabColour = c.OnAccent;
            }
            else if (skin.Shape.Style == SurfaceStyle.Hairline)
            {
                p.Fill(new RectangleF(x, r.Bottom - 2f, w, 2f), p.AccentOnBackdrop);
            }
            else
            {
                p.Fill(new RectangleF(x - 14f, cy - 18f, w + 28f, 36f), p.AccentWashOnBackdrop(0.22f), 18f);
            }
            p.TextMiddle(screen, x, cy, 17f, tabColour, FontFace.Text, FontWeight.SemiBold);
            if (detail != null) p.TextMiddle(detail, x + w + 40f, cy, 16f, p.OnBackdropMuted, FontFace.Text, FontWeight.Medium);

            float right = r.Right;
            RectangleF back = default;
            var shownActions = actions ?? Array.Empty<(string Text, bool Primary)>();
            var placed = new RectangleF[shownActions.Count];
            // Drawn from the right edge: Back, then the actions last to first.
            for (int i = -1; i < shownActions.Count; i++)
            {
                int action = i < 0 ? -1 : shownActions.Count - 1 - i;
                var (text, primary) = action < 0 ? (Texts.Common.LeaveScreen(), false) : shownActions[action];
                float width = p.Measure(text, 16f, FontFace.Text, FontWeight.Medium) + 40f;
                var button = new RectangleF(right - width, cy - 19f, width, 38f);
                p.Button(button, text, primary);
                if (action < 0) back = button;
                else placed[action] = button;
                right -= width + 14f;
            }
            if (actionRects != null)
            {
                foreach (var rect in placed) actionRects.Add(rect);
            }
            return back;
        }

        /// <summary>The key hint strip along the bottom edge, with an optional right-aligned count.</summary>
        internal static void Hints(UiPainter p, RectangleF r, IReadOnlyList<(string Key, string Label)> hints, string? right = null)
        {
            float y = r.Y + r.Height / 2f;
            float x = r.X;
            foreach (var (key, label) in hints) x += p.KeyHint(x, y, key, label, p.OnBackdropMuted) + 28f;
            if (right != null) p.TextMiddle(right, r.Right, y, 15f, p.OnBackdropMuted, FontFace.Text, FontWeight.Regular, TextAlign.Right);
        }

        /// <summary>The box of a tooltip, dark on a light skin; its text is drawn in the surface colour.</summary>
        internal static void TooltipBox(UiPainter p, RectangleF box)
        {
            p.Shadow(box, 8f, 8f, 0.18f, 3f);
            p.Fill(box, p.Skin.Colours.Text, 8f);
        }

        /// <summary>The search box: a magnifier, then the query or the placeholder, with the caret after it.</summary>
        internal static void SearchBox(UiPainter p, RectangleF box, string query, string placeholder)
        {
            var c = p.Skin.Colours;
            p.Panel(box, raised: true);
            float cy = box.Y + box.Height / 2f;
            p.SearchIcon(box.X + 26f, cy, 22f, c.Muted);
            if (query.Length == 0)
            {
                p.Fill(new RectangleF(box.X + 52f, cy - 11f, 2f, 22f), c.Accent);
                p.TextMiddle(placeholder, box.X + 60f, cy, 17f, c.Faint);
                return;
            }
            string shown = p.FitStart(query, box.Width - 100f, 17f);
            float textWidth = p.TextMiddle(shown, box.X + 56f, cy, 17f, c.Text);
            p.Fill(new RectangleF(box.X + 58f + textWidth, cy - 11f, 2f, 22f), c.Accent);
        }

        /// <summary>
        /// The rail of section tabs from <paramref name="y"/>; returns the y under the last tab. When <paramref name="rects"/>
        /// is given, each tab's rectangle is added to it, in order.
        /// </summary>
        internal static float Rail(UiPainter p, float x, float y, IReadOnlyList<RailTab> tabs, ICollection<RectangleF>? rects = null)
        {
            var c = p.Skin.Colours;
            foreach (var tab in tabs)
            {
                var rect = new RectangleF(x, y, RailWidth, RailTabHeight);
                rects?.Add(rect);
                p.Panel(rect, raised: tab.Active, highlighted: tab.Active);
                float cy = rect.Y + rect.Height / 2f;
                var textColour = tab.Active ? p.PanelText(true) : tab.Highlight ? c.Text : c.Muted;
                p.TextMiddle(tab.Name, rect.X + 22f, cy, 17f, textColour, FontFace.Text, FontWeight.SemiBold);
                if (tab.Matches > 0)
                {
                    string count = tab.Matches.ToString();
                    float chipWidth = p.Measure(count, 14f, FontFace.Text, FontWeight.SemiBold) + 26f * 0.9f;
                    p.Chip(count, rect.Right - 18f - chipWidth, cy - 13f, 26f, c.OnAccent, c.Accent);
                }
                y += rect.Height + p.PanelDepth(tab.Active) + 12f;
            }
            return y;
        }

        /// <summary>The content panel's title, optional one-line blurb and the divider under them; returns where the content starts.</summary>
        internal static float PanelHeader(UiPainter p, RectangleF panel, string title, string? blurb)
        {
            var c = p.Skin.Colours;
            p.Text(title, panel.X + 36f, panel.Y + 20f, 30f, c.Text, p.Skin.Type.TitleFace, FontWeight.Bold);
            float divider = blurb != null ? 98f : 70f;
            if (blurb != null) p.Text(blurb, panel.X + 36f, panel.Y + 62f, 16f, c.Muted);
            p.Divider(panel.X + 24f, panel.Y + divider, panel.Width - 48f);
            return panel.Y + divider + 8f;
        }

        /// <summary>The height of the list inside <paramref name="panel"/> when it starts at <paramref name="listTop"/>.</summary>
        internal static float ListHeightOf(RectangleF panel, float listTop) => panel.Bottom - 14f - listTop;

        /// <summary>
        /// A result card: a check on a success colour, or an exclamation mark on the danger colour with an accent bar, then the
        /// headline. With <paramref name="counts"/> the card is taller and shows them as chips under the headline; the box's
        /// height is then <see cref="StatusCardWithCountsHeight"/>.
        /// </summary>
        internal static void StatusCard(UiPainter p, RectangleF box, bool failed, string headline, IReadOnlyList<(string Label, int Count)>? counts = null)
        {
            var skin = p.Skin;
            var c = skin.Colours;
            var accent = failed ? c.Danger : skin.Judgements.Great;
            p.Panel(box, raised: true);
            if (failed) p.Fill(new RectangleF(box.X, box.Y + 10f, 4f, box.Height - 20f), c.Danger, 2f);
            float cy = counts is { Count: > 0 } ? box.Y + StatusCardHeight / 2f : box.Y + box.Height / 2f;
            p.Circle(box.X + 44f, cy, 16f, accent);
            var mark = UiColourMath.ContrastText(accent);
            if (failed)
            {
                p.TextMiddle("!", box.X + 44f, cy, 20f, mark, FontFace.Text, FontWeight.Bold, TextAlign.Centre);
            }
            else
            {
                p.Line(new Vector2(box.X + 36f, cy), new Vector2(box.X + 42f, cy + 6f), 2.6f, mark);
                p.Line(new Vector2(box.X + 42f, cy + 6f), new Vector2(box.X + 53f, cy - 6f), 2.6f, mark);
            }
            p.TextMiddle(p.Fit(headline, box.Width - 100f, 22f, FontFace.Text, FontWeight.SemiBold), box.X + 76f, cy, 22f, c.Text, FontFace.Text, FontWeight.SemiBold);

            if (counts is not { Count: > 0 }) return;
            var (face, _) = p.PanelFace(raised: true);
            var chipBackground = UiPainter.Over(c.Text.MultiplyAlpha(0.08f), face);
            float x = box.X + 76f;
            float y = box.Y + StatusCardHeight - 4f;
            foreach (var (label, count) in counts)
            {
                string text = $"{label}  {count}";
                float width = p.Measure(text, 14f, FontFace.Text, FontWeight.SemiBold) + 28f * 0.9f;
                if (x + width > box.Right - 24f) break;
                x += p.Chip(text, x, y, 28f, count > 0 ? c.Text : c.Faint, chipBackground, FontWeight.SemiBold) + 10f;
            }
        }

        // ---------------------------------------------------------------- rows

        internal static float HeightOf(Item item) => item switch
        {
            Heading => HeadingHeight,
            Setting { Control: SwatchesControl } => SwatchRowHeight,
            Setting { Control: SliderControl { Note: not null } or MiniSlidersControl { Note: not null } or FileControl { Note: not null } or KeyBindingControl { Note: not null } or DropdownControl { Note: not null } or ColourControl { Note: not null } or TextFieldControl { Edit.Hint.Length: > 0 } } => RowHeight + NoteHeight,
            StatusItem status => (status.Counts.Count > 0 ? StatusCardWithCountsHeight : StatusCardHeight) + StatusItemMargin * 2f,
            EntryItem => EntryHeight,
            _ => RowHeight
        };

        /// <summary>
        /// Draws <paramref name="items"/> as a scrolling list inside <paramref name="panel"/> from <paramref name="listTop"/> down,
        /// with a scrollbar when they do not fit and any open dropdown's list over them, kept above <paramref name="bottomLimit"/>.
        /// </summary>
        internal static RowsLayout DrawRows(UiPainter p, RectangleF panel, float listTop, IReadOnlyList<Item> items, RowScene scene, float bottomLimit, ICollection<RowHit>? hits = null)
        {
            return DrawRows(p, panel, listTop, items, scene, bottomLimit, panel.X + 36f, panel.Right - 48f, hits);
        }

        /// <summary>
        /// As <see cref="DrawRows(UiPainter, RectangleF, float, IReadOnlyList{Item}, RowScene, float, ICollection{RowHit}?)"/>, with the
        /// text column and the controls' right edge given, for panels that share their width with a card. When <paramref name="hits"/>
        /// is given, the clickable parts of the visible rows are added to it, least specific first.
        /// </summary>
        internal static RowsLayout DrawRows(UiPainter p, RectangleF panel, float listTop, IReadOnlyList<Item> items, RowScene scene, float bottomLimit, float textX, float controlRight, ICollection<RowHit>? hits = null)
        {
            var c = p.Skin.Colours;
            var placed = new List<(Item Item, float Top, float Height)>();
            float contentHeight = 0f;
            foreach (var item in items)
            {
                float h = HeightOf(item);
                placed.Add((item, contentHeight, h));
                contentHeight += h;
            }

            float listBottom = panel.Bottom - 14f;
            float listHeight = listBottom - listTop;
            float maxOffset = Math.Max(0f, contentHeight - listHeight);
            float offset;
            if (scene.ScrollTo != null)
            {
                float target = placed.First(x => x.Item is Setting s && s.Label == scene.ScrollTo).Top;
                offset = Math.Clamp(target - RowHeight * 2f, 0f, maxOffset);
            }
            else
            {
                offset = Math.Clamp(scene.ScrollOffset, 0f, maxOffset);
            }

            float frameLeft = panel.X + 16f;
            float frameRight = controlRight + 16f;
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
            bool previousIsEntry = false;
            for (int index = 0; index < placed.Count; index++)
            {
                var (item, top, h) = placed[index];
                float ry = listTop + top - offset;
                bool isSetting = item is Setting;
                bool isEntry = item is EntryItem;
                if (ry + h >= listTop && ry <= listBottom)
                {
                    switch (item)
                    {
                        case Heading heading:
                            p.Label(heading.Text, textX, ry + 16f);
                            break;
                        case Setting setting:
                            if (previousIsSetting) p.Divider(textX, ry, controlRight - textX);
                            Report(HitPart.Row, index, 0, new RectangleF(frameLeft, ry, frameRight - frameLeft, h));
                            int itemIndex = index;
                            var anchor = DrawSetting(p, setting, ry, h, textX, frameLeft, frameRight, controlRight, setting.Label == scene.Focus, scene.Query,
                                setting.Label == scene.OpenDropdown, (part, sub, rect, track) => Report(part, itemIndex, sub, rect, track));
                            if (setting.Label == scene.OpenDropdown)
                            {
                                if (setting.Control is DropdownControl dropdown) open = (anchor, dropdown, index);
                                else if (setting.Control is FileControl file) open = (anchor, FileChoicesOf(file.File), index);
                            }
                            break;
                        case StatusItem status:
                            var card = new RectangleF(textX, ry + StatusItemMargin, controlRight - textX + 12f, h - StatusItemMargin * 2f);
                            StatusCard(p, card, status.Failed, status.Headline, status.Counts);
                            break;
                        case EntryItem entry:
                            DrawEntry(p, entry, ry, textX, controlRight, previousIsEntry);
                            break;
                    }
                }
                previousIsSetting = isSetting;
                previousIsEntry = isEntry;
            }
            p.Renderer.PopScissor();

            if (contentHeight > listHeight)
            {
                var track = new RectangleF(panel.Right - 20f, listTop, 6f, listHeight);
                p.Fill(track, UiPainter.Over(c.Text.MultiplyAlpha(0.10f), p.PanelFace().Fill), 3f);
                float thumbHeight = Math.Max(40f, listHeight * listHeight / contentHeight);
                float thumbY = track.Y + (track.Height - thumbHeight) * (offset / (contentHeight - listHeight));
                p.Fill(new RectangleF(track.X, thumbY, track.Width, thumbHeight), c.Muted, 3f);
            }

            // An open dropdown is drawn last so its list covers the rows under it.
            int dropdownFirst = scene.DropdownFirst;
            if (open is var (anchorRect, dropdownControl, openIndex))
            {
                var geometry = DropdownListGeometry(p, anchorRect, dropdownControl.Options.Count, scene.Hovered, scene.DropdownFirst, panel.Y + 8f, bottomLimit);
                DrawDropdownList(p, geometry, dropdownControl.Options, dropdownControl.Selected, scene.Hovered);
                dropdownFirst = geometry.First;
                if (hits != null)
                {
                    hits.Add(new RowHit(HitPart.DropdownList, openIndex, 0, geometry.List));
                    for (int i = 0; i < geometry.Visible; i++)
                    {
                        int option = geometry.First + i;
                        hits.Add(new RowHit(HitPart.Option, openIndex, option, DropdownOptionRect(geometry.List, i)));
                    }
                }
            }

            return new RowsLayout(listTop, contentHeight, listHeight, offset, dropdownFirst);
        }

        /// <summary>The list a file row opens: <see cref="FileChoices"/>, with the default marked when the row shows no file.</summary>
        internal static DropdownControl FileChoicesOf(string file) => new(FileChoices, file == DefaultFile ? 0 : -1, file);

        /// <summary>
        /// One setting row at <paramref name="top"/>: focus wash, label and description on the left, the control
        /// right-aligned at <paramref name="controlRight"/>. Returns the dropdown's rectangle (the control's, or empty).
        /// <paramref name="report"/> receives the control's clickable parts unless the row is disabled.
        /// </summary>
        private static RectangleF DrawSetting(UiPainter p, Setting setting, float top, float height, float textX, float frameLeft, float frameRight, float controlRight, bool focused, string query, bool dropdownOpen, Action<HitPart, int, RectangleF, RectangleF>? report)
        {
            var c = p.Skin.Colours;
            // A number field's remark is drawn in the extra height under the row, so the label and the control keep their place.
            FieldNote? note = setting.Control switch
            {
                SliderControl slider => slider.Note,
                MiniSlidersControl mini => mini.Note,
                FileControl file => file.Note,
                KeyBindingControl key => key.Note,
                DropdownControl dropdown => dropdown.Note,
                ColourControl colour => colour.Note,
                TextFieldControl { Edit.Hint: { Length: > 0 } hint } => new FieldNote(hint),
                _ => null
            };
            float body = note != null ? RowHeight : height;
            float cy = top + body / 2f;

            void Hit(HitPart part, RectangleF rect, int sub = 0, RectangleF track = default)
            {
                if (setting.Enabled) report?.Invoke(part, sub, rect, track);
            }

            // What the row's text lies on; a search match's wash goes over this, the focus wash included.
            var rowFace = p.PanelFace().Fill;
            if (focused)
            {
                var wash = c.AccentWash(rowFace, 0.12f, c.Muted);
                p.Fill(new RectangleF(frameLeft, top + 3f, frameRight - frameLeft, height - 6f), wash, 10f);
                rowFace = UiPainter.Over(wash, rowFace);
                p.Fill(new RectangleF(frameLeft + 6f, top + 14f, 4f, height - 28f), c.Accent, 2f);
            }

            var labelColour = setting.Enabled ? c.Text : c.Muted;
            if (setting.Description.Length == 0)
            {
                DrawHighlighted(p, setting.Label, textX, cy - 11f, 18f, FontWeight.SemiBold, labelColour, query, rowFace);
            }
            else
            {
                float textTop = top + (body - 46f) / 2f;
                DrawHighlighted(p, setting.Label, textX, textTop, 18f, FontWeight.SemiBold, labelColour, query, rowFace);
                DrawHighlighted(p, setting.Description, textX, textTop + 25f, 15f, FontWeight.Regular, c.Muted, query, rowFace);
            }

            RectangleF bounds;
            RectangleF anchor = default;
            switch (setting.Control)
            {
                case DropdownControl dropdown:
                    anchor = new RectangleF(controlRight - DropdownWidth, cy - 21f, DropdownWidth, 42f);
                    DrawDropdown(p, anchor, dropdown.Selected >= 0 ? dropdown.Options[dropdown.Selected] : dropdown.Fallback ?? "", dropdownOpen);
                    bounds = anchor;
                    Hit(HitPart.Dropdown, anchor);
                    break;
                case SliderControl slider:
                    bounds = DrawSlider(p, controlRight, cy, slider.Fraction, slider.Value, slider.Edit);
                    var sliderTrack = SliderTrack(controlRight, cy);
                    Hit(HitPart.Slider, new RectangleF(sliderTrack.X - 12f, cy - 14f, sliderTrack.Width + 24f, 28f), 0, sliderTrack);
                    Hit(HitPart.Field, NumberFieldRect(controlRight, cy));
                    break;
                case ToggleControl toggle:
                    bounds = DrawToggle(p, controlRight, cy, toggle.On);
                    Hit(HitPart.Toggle, bounds);
                    break;
                case ToggleSwatchControl toggleSwatch:
                    bounds = DrawToggle(p, controlRight, cy, toggleSwatch.On);
                    Hit(HitPart.Toggle, bounds);
                    var swatch = new RectangleF(bounds.X - 28f - 36f, cy - 16f, 32f, 32f);
                    DrawSwatch(p, swatch, Colour4.FromHex(toggleSwatch.Hex));
                    bounds = new RectangleF(swatch.X, bounds.Y, bounds.Right - swatch.X, bounds.Height);
                    break;
                case ButtonControl button:
                    float buttonWidth = p.Measure(button.Text, 16f, FontFace.Text, FontWeight.Medium) + 56f;
                    bounds = new RectangleF(controlRight - buttonWidth, cy - 21f, buttonWidth, 42f);
                    p.Button(bounds, button.Text);
                    Hit(HitPart.Button, bounds);
                    break;
                case KeyBindingControl keyBinding:
                    bounds = DrawKeyBinding(p, controlRight, cy, keyBinding);
                    Hit(HitPart.Button, bounds);
                    break;
                case SwatchesControl swatches:
                    bounds = DrawSwatches(p, controlRight, top, height, swatches, (rect, i) => Hit(HitPart.Swatch, rect, i));
                    break;
                case MiniSlidersControl mini:
                    bounds = DrawMiniSliders(p, controlRight, cy, mini.Sliders, mini.Edit);
                    for (int i = 0; i < mini.Sliders.Count; i++)
                    {
                        var track = MiniTrack(controlRight, cy, mini.Sliders.Count, i);
                        Hit(HitPart.Slider, new RectangleF(track.X - 8f, track.Y - 12f, track.Width + 16f, 26f), i, track);
                        Hit(HitPart.Field, MiniFieldRect(controlRight, cy, mini.Sliders.Count, i), i);
                    }
                    break;
                case ColourControl colour:
                    {
                        var field = DrawColourField(p, controlRight, cy, colour.Hex, colour.Typing);
                        bounds = field.Bounds;
                        Hit(HitPart.Colour, bounds);
                        Hit(HitPart.ColourSwatch, field.Swatch);
                        break;
                    }
                case FileControl file:
                    anchor = new RectangleF(controlRight - DropdownWidth, cy - 21f, DropdownWidth, 42f);
                    DrawDropdown(p, anchor, file.File, dropdownOpen);
                    bounds = anchor;
                    Hit(HitPart.Dropdown, anchor);
                    if (file.Scale != null)
                    {
                        var scaleField = new RectangleF(anchor.X - 18f - ScaleFieldWidth, cy - NumberFieldHeight / 2f, ScaleFieldWidth, NumberFieldHeight);
                        DrawNumberField(p, scaleField, file.Scale, file.Edit);
                        p.TextMiddle(Texts.Skins.PictureSize(), scaleField.X - 12f, cy, 15f, c.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Right);
                        // The scale is changed by dragging across its name, as across a slider's track, or typed into its field.
                        var scaleTrack = new RectangleF(scaleField.X - ScaleDragWidth, cy - 20f, ScaleDragWidth - 6f, 40f);
                        Hit(HitPart.Slider, scaleTrack, 0, scaleTrack);
                        Hit(HitPart.Field, scaleField);
                    }
                    break;
                case TextFieldControl textField:
                    bounds = TextFieldRect(controlRight, cy);
                    DrawTextField(p, bounds, textField.Value, textField.Placeholder, textField.Edit);
                    Hit(HitPart.TextField, bounds);
                    break;
                default:
                    throw new InvalidOperationException($"ERR_UI_KIT_CONTROL: unknown control {setting.Control.GetType().Name}");
            }

            if (!setting.Enabled)
            {
                // A scrim of the panel's own colour dims whatever control was drawn.
                var (face, _) = p.PanelFace();
                p.Fill(new RectangleF(bounds.X - 4f, bounds.Y - 4f, bounds.Width + 8f, bounds.Height + 12f), face.MultiplyAlpha(0.62f), 8f);
                anchor = default;
            }
            if (note != null)
            {
                // A text field's inline edit hint sits 4 px lower so it clears an active focus ring around the raised field.
                float noteY = setting.Control is TextFieldControl ? top + RowHeight + 4f : top + RowHeight;
                DrawFieldNote(p, controlRight, noteY, note.Text);
            }
            return anchor;
        }

        /// <summary>One report line: the path, a tag coloured by its tone, and the detail, with a divider above when it follows another line.</summary>
        internal static void DrawEntry(UiPainter p, EntryItem entry, float top, float textX, float controlRight, bool dividerAbove)
        {
            var c = p.Skin.Colours;
            float cy = top + EntryHeight / 2f;
            if (dividerAbove) p.Divider(textX, top, controlRight - textX);

            const float pathWidth = 330f;
            const float tagWidth = 104f;
            p.TextMiddle(p.Fit(entry.Path, pathWidth, 15f, FontFace.Mono, FontWeight.Regular), textX, cy, 15f, c.Text, FontFace.Mono, FontWeight.Regular);

            var tone = entry.Tone switch
            {
                EntryTone.Good => p.Skin.Judgements.Great,
                EntryTone.Accent => c.Accent,
                EntryTone.Bad => c.Danger,
                _ => c.Muted
            };
            var (face, _) = p.PanelFace();
            float tagX = textX + pathWidth + 16f;
            p.Chip(entry.Tag, tagX, cy - 13f, 26f, UiColourMath.ContrastText(UiPainter.Over(tone.MultiplyAlpha(0.22f), face)), UiPainter.Over(tone.MultiplyAlpha(0.22f), face), FontWeight.SemiBold);

            float detailX = tagX + tagWidth + 16f;
            if (entry.Detail.Length > 0)
                p.TextMiddle(p.Fit(entry.Detail, Math.Max(40f, controlRight - detailX), 15f, FontFace.Text, FontWeight.Regular), detailX, cy, 15f, c.Muted);
        }

        /// <summary>
        /// Text with the first occurrence of each word of <paramref name="query"/> marked by an accent wash, since the settings
        /// search matches the words one by one (<see cref="SettingsSearch.Matches(string, string, string, IReadOnlyList{string}, string?)"/>).
        /// </summary>
        /// <param name="face">The opaque colour under the text; the panel's face when null.</param>
        internal static void DrawHighlighted(UiPainter p, string text, float x, float top, float size, FontWeight weight, Colour4 colour, string query, Colour4? face = null)
        {
            var under = face ?? p.PanelFace().Fill;
            var rest = query.AsSpan();
            while (!rest.IsEmpty)
            {
                int end = rest.IndexOfAny(' ', '\t');
                var word = end < 0 ? rest : rest[..end];
                rest = end < 0 ? ReadOnlySpan<char>.Empty : rest[(end + 1)..];
                int index = word.IsEmpty ? -1 : text.AsSpan().IndexOf(word, StringComparison.OrdinalIgnoreCase);
                if (index < 0) continue;
                float left = x + p.Measure(text[..index], size, FontFace.Text, weight);
                float match = p.Measure(text.Substring(index, word.Length), size, FontFace.Text, weight);
                p.Fill(new RectangleF(left - 3f, top + 1f, match + 6f, size * 1.25f), p.Skin.Colours.AccentWash(under, 0.30f, colour), 4f);
                // The audit gives a text only the fills that hold all of it, so the marked part reports itself on its mark.
                UiPainter.Audit?.NoteInk(text.Substring(index, word.Length), size, p.Renderer.FontAtlas.BodyHeightOf(size, FontFace.Text, weight),
                    FontFace.Text, weight, new RectangleF(left, top + size * 0.3f, match, size * 0.7f), colour);
            }
            p.Text(text, x, top, size, colour, FontFace.Text, weight);
        }

        // ---------------------------------------------------------------- controls

        internal static void DrawDropdown(UiPainter p, RectangleF r, string value, bool open)
        {
            p.Panel(r, raised: true, highlighted: open);
            float cy = r.Y + r.Height / 2f;
            p.TextMiddle(p.Fit(value, r.Width - 64f, 16f, FontFace.Text, FontWeight.Medium, UiTextRole.DropdownValue), r.X + 16f, cy, 16f, p.PanelText(open), FontFace.Text, FontWeight.Medium);
            Chevron(p, r.Right - 26f, cy, open, p.PanelMuted(open));
        }

        internal static void Chevron(UiPainter p, float cx, float cy, bool up, Colour4 colour)
        {
            float dy = up ? -3.5f : 3.5f;
            p.Line(new Vector2(cx - 7f, cy - dy), new Vector2(cx, cy + dy), 2.4f, colour);
            p.Line(new Vector2(cx, cy + dy), new Vector2(cx + 7f, cy - dy), 2.4f, colour);
        }

        private const float DropdownPad = 8f;

        /// <summary>The key hints of every screen while a dropdown's list is open.</summary>
        internal static IReadOnlyList<(string Key, string Label)> DropdownHints => OpenListHints.Value;

        private static readonly TextBuilt<IReadOnlyList<(string Key, string Label)>> OpenListHints = new(() => new[]
        {
            ("Esc", Texts.Common.CloseView()), ("↑↓", Texts.Common.MoveHighlight()), ("Enter", Texts.Common.PickHighlighted())
        });

        /// <summary>
        /// The key hints of every screen while a colour picker is open. Esc gives the colour up and Enter keeps it; with the mode
        /// list open the picker's keys are the list's, and <see cref="DropdownHints"/> applies.
        /// </summary>
        internal static IReadOnlyList<(string Key, string Label)> ColourPickerHints => PickerHints.Value;

        private static readonly TextBuilt<IReadOnlyList<(string Key, string Label)>> PickerHints = new(() => new[]
        {
            ("Esc", Texts.Common.RestoreValue()), ("Tab", Texts.Common.ChangePickerPart()), ("←→↑↓", Texts.Common.ChangeValue()),
            ("Enter", Texts.Common.AcceptColour())
        });

        /// <summary>The key hints for the picker drawn as <paramref name="look"/>.</summary>
        internal static IReadOnlyList<(string Key, string Label)> HintsOfColourPicker(ColourPickerSnapshot look) => look.ModeListOpen ? DropdownHints : ColourPickerHints;

        /// <param name="List">The list's rectangle.</param>
        /// <param name="First">The first option shown.</param>
        /// <param name="Visible">How many options are shown.</param>
        internal readonly record struct DropdownGeometry(RectangleF List, int First, int Visible);

        /// <summary>
        /// Where an open dropdown's list goes: under <paramref name="anchor"/>, or above it when there is no room below
        /// <paramref name="bottomLimit"/>. A list that fits on neither side shows as many options as the larger side holds and
        /// scrolls; <paramref name="highlight"/> is kept inside the shown window, starting from <paramref name="first"/>.
        /// </summary>
        internal static DropdownGeometry DropdownListGeometry(UiPainter p, RectangleF anchor, int count, int highlight, int first, float topLimit, float bottomLimit)
        {
            float depth = p.PanelDepth(true);
            float belowTop = anchor.Bottom + depth + 8f;
            float roomBelow = bottomLimit - belowTop - depth;
            float roomAbove = anchor.Y - 8f - depth - topLimit;
            static int Fit(float room) => Math.Max(1, (int)Math.Floor((room - DropdownPad * 2f) / DropdownItemHeight));

            int visible = count;
            bool above = false;
            if (count > Fit(roomBelow))
            {
                if (count <= Fit(roomAbove))
                {
                    above = true;
                }
                else if (Fit(roomAbove) > Fit(roomBelow))
                {
                    above = true;
                    visible = Fit(roomAbove);
                }
                else
                {
                    visible = Fit(roomBelow);
                }
            }

            float height = visible * DropdownItemHeight + DropdownPad * 2f;
            float y = above ? anchor.Y - 8f - height - depth : belowTop;
            return new DropdownGeometry(new RectangleF(anchor.X, y, anchor.Width, height), DropdownWindow.Start(count, visible, highlight, first), visible);
        }

        /// <summary>The rectangle of the <paramref name="slot"/>-th shown option of a dropdown list.</summary>
        internal static RectangleF DropdownOptionRect(RectangleF list, int slot) =>
            new(list.X + DropdownPad, list.Y + DropdownPad + slot * DropdownItemHeight, list.Width - DropdownPad * 2f, DropdownItemHeight);

        /// <summary>The open dropdown's shown options as a raised list, with a scroll thumb when some are out of view.</summary>
        internal static void DrawDropdownList(UiPainter p, DropdownGeometry geometry, IReadOnlyList<string> options, int selected, int hovered)
        {
            var c = p.Skin.Colours;
            p.Panel(geometry.List, raised: true);

            for (int slot = 0; slot < geometry.Visible; slot++)
            {
                int i = geometry.First + slot;
                var row = DropdownOptionRect(geometry.List, slot);
                float cy = row.Y + row.Height / 2f;
                bool current = i == selected;
                if (i == hovered) p.Fill(row, c.AccentWash(p.PanelFace(raised: true).Fill, 0.22f, c.Text), 8f);
                if (current)
                {
                    p.Line(new Vector2(row.X + 14f, cy), new Vector2(row.X + 19f, cy + 5f), 2.4f, c.Text);
                    p.Line(new Vector2(row.X + 19f, cy + 5f), new Vector2(row.X + 28f, cy - 6f), 2.4f, c.Text);
                }
                p.TextMiddle(p.Fit(options[i], row.Width - 52f, 16f, FontFace.Text, FontWeight.Medium, UiTextRole.DropdownValue), row.X + 42f, cy, 16f, c.Text, FontFace.Text, current ? FontWeight.SemiBold : FontWeight.Regular);
            }

            if (geometry.Visible >= options.Count) return;
            var track = new RectangleF(geometry.List.Right - 12f, geometry.List.Y + DropdownPad, 4f, geometry.Visible * DropdownItemHeight);
            p.Fill(track, UiPainter.Over(c.Text.MultiplyAlpha(0.10f), p.PanelFace(raised: true).Fill), 2f);
            float thumbHeight = Math.Max(24f, track.Height * geometry.Visible / options.Count);
            float thumbY = track.Y + (track.Height - thumbHeight) * geometry.First / Math.Max(1, options.Count - geometry.Visible);
            p.Fill(new RectangleF(track.X, thumbY, track.Width, thumbHeight), c.Muted, 2f);
        }

        // A file row's scale field is narrower than a slider's: it holds a number such as "1.5×" and sits beside the file's dropdown.
        private const float ScaleFieldWidth = 104f;
        private const float ScaleDragWidth = 140f;
        internal const float NumberFieldWidth = 132f;
        internal const float NumberFieldHeight = 38f;
        private const float SliderFieldGap = 20f;
        private const float SliderTrackWidth = 240f;

        /// <summary>The track of a slider whose number field ends at <paramref name="right"/>, centred on <paramref name="cy"/>.</summary>
        internal static RectangleF SliderTrack(float right, float cy) =>
            new(right - NumberFieldWidth - SliderFieldGap - SliderTrackWidth, cy - 3f, SliderTrackWidth, 6f);

        /// <summary>The number field of a slider whose field ends at <paramref name="right"/>, centred on <paramref name="cy"/>.</summary>
        internal static RectangleF NumberFieldRect(float right, float cy) =>
            new(right - NumberFieldWidth, cy - NumberFieldHeight / 2f, NumberFieldWidth, NumberFieldHeight);

        /// <summary>A slider with its number field at the right edge; returns the bounds of both.</summary>
        internal static RectangleF DrawSlider(UiPainter p, float right, float cy, float fraction, string value, FieldEdit? edit = null)
        {
            var track = SliderTrack(right, cy);
            var field = NumberFieldRect(right, cy);
            DrawNumberField(p, field, value, edit);
            DrawTrack(p, track, fraction, 10f);
            return new RectangleF(track.X - 10f, field.Y, right - track.X + 10f, field.Height);
        }

        /// <summary>
        /// A number in a raised box: the digits right-aligned with the unit of <paramref name="value"/> fixed after them. A focused
        /// field has an accent outline rather than a panel highlight, so the selection wash reads on every skin. While
        /// <paramref name="edit"/> is given the field shows its draft with a caret; an empty draft shows the value faintly.
        /// </summary>
        internal static void DrawNumberField(UiPainter p, RectangleF r, string value, FieldEdit? edit)
        {
            var skin = p.Skin;
            var c = skin.Colours;
            float cy = r.Y + r.Height / 2f;
            p.Panel(r, raised: true);
            var focus = edit is { OutOfRange: true } ? c.Danger : c.Accent;
            if (edit != null) p.Outline(r, skin.Shape.Radius, 2f, focus);

            var (number, unit) = NumberEntry.Split(value);
            // A draft that carries its own unit or other letters is shown as typed, without the fixed unit beside it.
            bool typedUnit = edit != null && NumberEntry.CarriesUnit(edit.Draft);
            float right = r.Right - 14f;
            float numberRight = right;
            if (unit.Length > 0 && !typedUnit)
            {
                float unitWidth = p.TextMiddle(unit, right, cy, 15f, c.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Right);
                numberRight = right - unitWidth - 12f;
            }

            var face = skin.Type.NumberFace;
            if (edit == null)
            {
                p.TextMiddle(number, numberRight, cy, 16f, c.Text, face, FontWeight.Medium, TextAlign.Right, tabular: true);
            }
            else if (edit.Selected)
            {
                float selectedWidth = p.Measure(edit.Draft, 16f, face, FontWeight.Medium, true);
                p.Fill(new RectangleF(numberRight - selectedWidth - 6f, cy - 13f, selectedWidth + 12f, 26f), c.AccentWash(p.PanelFace(raised: true).Fill, 0.32f, c.Text), 5f);
                p.TextMiddle(edit.Draft, numberRight, cy, 16f, c.Text, face, FontWeight.Medium, TextAlign.Right, tabular: true);
            }
            else
            {
                if (edit.Draft.Length == 0) p.TextMiddle(number, numberRight, cy, 16f, c.Faint, face, FontWeight.Medium, TextAlign.Right, tabular: true);
                else p.TextMiddle(edit.Draft, numberRight, cy, 16f, c.Text, face, FontWeight.Medium, TextAlign.Right, tabular: true);
                p.Fill(new RectangleF(numberRight + 4f, cy - 10f, 2f, 20f), focus);
            }
        }

        internal const float TextFieldHeight = NumberFieldHeight;

        /// <summary>A text field ending at <paramref name="right"/>, centred on <paramref name="cy"/>.</summary>
        internal static RectangleF TextFieldRect(float right, float cy, float width = DropdownWidth) =>
            new(right - width, cy - TextFieldHeight / 2f, width, TextFieldHeight);

        /// <summary>
        /// A single-line text field in a raised box: left-aligned 16 px text with <see cref="UiPainter.FitStart"/> overflow,
        /// a faint placeholder when blank, and a 2 px accent border with a caret while <paramref name="edit"/> is active.
        /// </summary>
        internal static void DrawTextField(UiPainter p, RectangleF r, string value, string placeholder, TextFieldEditState? edit = null)
        {
            var skin = p.Skin;
            var c = skin.Colours;
            float cy = r.Y + r.Height / 2f;
            const float padX = 16f;
            float innerWidth = Math.Max(0f, r.Width - padX * 2f);

            p.Panel(r, raised: true);
            if (edit != null) p.Outline(r, skin.Shape.Radius, 2f, c.Accent);

            if (edit == null)
            {
                if (value.Length == 0)
                {
                    if (placeholder.Length > 0)
                        p.TextMiddle(p.Fit(placeholder, innerWidth, 16f, FontFace.Text, FontWeight.Medium), r.X + padX, cy, 16f, c.Faint, FontFace.Text, FontWeight.Medium);
                    return;
                }
                string shown = p.FitStart(value, innerWidth, 16f, FontFace.Text, FontWeight.Medium);
                p.TextMiddle(shown, r.X + padX, cy, 16f, c.Text, FontFace.Text, FontWeight.Medium);
                return;
            }

            if (edit.Selected && edit.Draft.Length > 0)
            {
                string shown = p.FitStart(edit.Draft, innerWidth, 16f, FontFace.Text, FontWeight.Medium);
                float selectedWidth = p.Measure(shown, 16f, FontFace.Text, FontWeight.Medium);
                p.Fill(new RectangleF(r.X + padX - 4f, cy - 12f, selectedWidth + 8f, 24f), c.AccentWash(p.PanelFace(raised: true).Fill, 0.32f, c.Text), 5f);
                p.TextMiddle(shown, r.X + padX, cy, 16f, c.Text, FontFace.Text, FontWeight.Medium);
                return;
            }

            if (edit.Draft.Length == 0)
            {
                p.Fill(new RectangleF(r.X + padX - 2f, cy - 10f, 2f, 20f), c.Accent);
                if (placeholder.Length > 0)
                    p.TextMiddle(p.Fit(placeholder, Math.Max(0f, innerWidth - 6f), 16f, FontFace.Text, FontWeight.Medium), r.X + padX + 4f, cy, 16f, c.Faint, FontFace.Text, FontWeight.Medium);
                return;
            }

            string draftShown = p.FitStart(edit.Draft, Math.Max(0f, innerWidth - 4f), 16f, FontFace.Text, FontWeight.Medium);
            float draftWidth = p.TextMiddle(draftShown, r.X + padX, cy, 16f, c.Text, FontFace.Text, FontWeight.Medium);
            p.Fill(new RectangleF(r.X + padX + draftWidth + 2f, cy - 10f, 2f, 20f), c.Accent);
        }

        /// <summary>The narrowest a key-binding button is, so "F2", "None" and "Press a key…" do not make the row's control jump in width.</summary>
        internal const float KeyBindingMinWidth = 168f;

        /// <summary>A key-binding button ending at <paramref name="right"/>, filled with the accent while it waits for a key; returns its rectangle.</summary>
        internal static RectangleF DrawKeyBinding(UiPainter p, float right, float cy, KeyBindingControl key)
        {
            float width = Math.Max(KeyBindingMinWidth, p.Measure(key.Text, 16f, FontFace.Text, FontWeight.Medium) + 56f);
            var bounds = new RectangleF(right - width, cy - 21f, width, 42f);
            p.Button(bounds, key.Text, primary: key.Waiting);
            return bounds;
        }

        /// <summary>The width <see cref="DrawFieldNote"/> gives the chip of <paramref name="note"/>: its text plus 0.9 of the chip's height, which is the padding UiPainter.Chip adds.</summary>
        internal static float FieldNoteWidth(UiPainter p, string note) => p.Measure(note, 14f, FontFace.Text, FontWeight.SemiBold) + 26f * 0.9f;

        /// <summary>A number field's remark as a chip ending at <paramref name="right"/>, so it reads as a passing message rather than a value; returns the chip's width.</summary>
        internal static float DrawFieldNote(UiPainter p, float right, float y, string note)
        {
            var c = p.Skin.Colours;
            var (face, _) = p.PanelFace();
            float width = FieldNoteWidth(p, note);
            p.Chip(note, right - width, y, 26f, c.Text, UiPainter.Over(c.AccentWash(face, 0.22f, c.Text), face));
            return width;
        }

        internal static void DrawTrack(UiPainter p, RectangleF track, float fraction, float handleRadius)
        {
            var c = p.Skin.Colours;
            var (face, _) = p.PanelFace();
            p.Bar(track, fraction, c.Accent, UiPainter.Over(c.Text.MultiplyAlpha(0.16f), face));
            float hx = track.X + track.Width * Math.Clamp(fraction, 0f, 1f);
            float hy = track.Y + track.Height / 2f;
            p.Circle(hx, hy, handleRadius, c.Raised);
            p.Ring(hx, hy, handleRadius, 3f, c.Accent);
        }

        private const float MiniCell = 104f;
        private const float MiniCellGap = 16f;

        /// <summary>The track of the <paramref name="index"/>-th of <paramref name="count"/> mini sliders ending at <paramref name="right"/>.</summary>
        internal static RectangleF MiniTrack(float right, float cy, int count, int index)
        {
            float left = right - (count * MiniCell + (count - 1) * MiniCellGap);
            float x = left + index * (MiniCell + MiniCellGap);
            return new RectangleF(x + 8f, cy + 17f, MiniCell - 16f, 6f);
        }

        /// <summary>The number field of the <paramref name="index"/>-th of <paramref name="count"/> mini sliders ending at <paramref name="right"/>, above its track.</summary>
        internal static RectangleF MiniFieldRect(float right, float cy, int count, int index)
        {
            float left = right - (count * MiniCell + (count - 1) * MiniCellGap);
            return new RectangleF(left + index * (MiniCell + MiniCellGap), cy - 27f, MiniCell, 32f);
        }

        private static RectangleF DrawMiniSliders(UiPainter p, float right, float cy, IReadOnlyList<(float Fraction, string Value)> sliders, FieldEdit? edit)
        {
            float left = right - (sliders.Count * MiniCell + (sliders.Count - 1) * MiniCellGap);
            for (int i = 0; i < sliders.Count; i++)
            {
                DrawNumberField(p, MiniFieldRect(right, cy, sliders.Count, i), sliders[i].Value, edit?.Part == i ? edit : null);
                DrawTrack(p, MiniTrack(right, cy, sliders.Count, i), sliders[i].Fraction, 8f);
            }
            return new RectangleF(left, cy - 27f, right - left, 54f);
        }

        internal static RectangleF DrawToggle(UiPainter p, float right, float cy, bool on)
        {
            var c = p.Skin.Colours;
            var switchRect = new RectangleF(right - 52f, cy - 14f, 52f, 28f);
            p.Switch(switchRect, on);
            p.TextMiddle(on ? Texts.Common.SwitchOn() : Texts.Common.SwitchOff(), switchRect.X - 14f, cy, 15f, c.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Right);
            return new RectangleF(switchRect.X - 50f, switchRect.Y, switchRect.Width + 50f, switchRect.Height);
        }

        /// <summary>A colour swatch: keycap skins give it a lip like their keys; a darker edge of its own colour keeps pale ones visible.</summary>
        internal static void DrawSwatch(UiPainter p, RectangleF r, Colour4 colour)
        {
            float radius = Math.Min(p.Skin.Shape.Radius, 9f);
            var edge = UiPainter.Over(new Colour4(0f, 0f, 0f, 0.34f), colour);
            if (p.Skin.Shape.Style == SurfaceStyle.Keycap)
                p.Fill(new RectangleF(r.X, r.Y + 4f, r.Width, r.Height), UiPainter.Over(new Colour4(0f, 0f, 0f, 0.30f), colour), radius);
            p.Fill(r, edge, radius);
            p.Fill(UiPainter.Inset(r, 2f), colour, Math.Max(0f, radius - 2f));
            // A dark colour on a dark panel has no visible edge of its own.
            p.Outline(r, radius, 1f, p.Skin.Colours.Muted.MultiplyAlpha(0.5f));
        }

        /// <summary>
        /// A hex colour as the game's editor shows it: the value in a field, with the swatch before it. Returns the whole control,
        /// which is where the colour picker is anchored, and the part of it a press on the swatch lands on: the swatch's width,
        /// over the control's full height.
        /// </summary>
        internal static (RectangleF Bounds, RectangleF Swatch) DrawColourField(UiPainter p, float right, float cy, string hex, string? typing = null)
        {
            const float fieldWidth = 140f;
            var field = new RectangleF(right - fieldWidth, cy - 19f, fieldWidth, 38f);
            bool editing = typing != null;
            p.Panel(field, raised: true, highlighted: editing);
            if (editing)
            {
                // The typed text is centred with its caret, so the field reads the same as it fills.
                string text = typing!.ToUpperInvariant();
                float textWidth = p.Measure(text, 16f, FontFace.Mono, FontWeight.Medium);
                float left = field.X + (field.Width - textWidth - 3f) / 2f;
                p.TextMiddle(text, left, cy, 16f, p.PanelText(true), FontFace.Mono, FontWeight.Medium);
                p.Fill(new RectangleF(left + textWidth + 2f, cy - 10f, 2f, 20f), p.PanelText(true));
            }
            else
            {
                p.TextMiddle(hex.ToUpperInvariant(), field.X + field.Width / 2f, cy, 16f, p.Skin.Colours.Text, FontFace.Mono, FontWeight.Medium, TextAlign.Centre);
            }
            var swatch = new RectangleF(field.X - 16f - 32f, cy - 16f, 32f, 32f);
            DrawSwatch(p, swatch, Colour4.FromHex(hex));
            return (new RectangleF(swatch.X, field.Y, right - swatch.X, field.Height), new RectangleF(swatch.X, field.Y, swatch.Width, field.Height));
        }

        private static RectangleF DrawSwatches(UiPainter p, float right, float top, float height, SwatchesControl control, Action<RectangleF, int>? hit = null)
        {
            var c = p.Skin.Colours;
            var swatches = control.Swatches;
            const float size = 44f;
            const float pitch = 76f;
            float left = right - (swatches.Count - 1) * pitch - size - (pitch - size) / 2f;
            float y = top + (height - 106f) / 2f;
            for (int i = 0; i < swatches.Count; i++)
            {
                float x = left + i * pitch + (pitch - size) / 2f;
                float centre = x + size / 2f;
                var rect = new RectangleF(x, y, size, size);
                bool selected = i == control.Selected;
                if (selected) p.Outline(UiPainter.Inset(rect, -5f), Math.Min(p.Skin.Shape.Radius, 9f) + 5f, 2.5f, c.Accent);
                DrawSwatch(p, rect, Colour4.FromHex(swatches[i].Hex));
                p.Text(swatches[i].Label, centre, y + size + 14f, 16f, c.Text, p.Skin.Type.NumberFace, FontWeight.SemiBold, TextAlign.Centre, tabular: true);
                if (selected && control.Typing != null)
                {
                    string typed = control.Typing.ToUpperInvariant();
                    float width = p.Measure(typed, 14f, FontFace.Mono, FontWeight.Regular);
                    float textLeft = centre - (width + 3f) / 2f;
                    p.Text(typed, textLeft, y + size + 36f, 14f, c.Text, FontFace.Mono, FontWeight.Regular);
                    p.Fill(new RectangleF(textLeft + width + 2f, y + size + 36f, 2f, 17f), c.Accent);
                }
                else
                {
                    p.Text(swatches[i].Hex, centre, y + size + 36f, 14f, c.Muted, FontFace.Mono, FontWeight.Regular, TextAlign.Centre);
                }
                hit?.Invoke(new RectangleF(x - 8f, y - 6f, size + 16f, 106f), i);
            }
            return new RectangleF(left, y, right - left, 106f);
        }
    }
}
