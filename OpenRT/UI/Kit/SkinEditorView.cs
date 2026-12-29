using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Localization;
using OpenRT.Skinning;
using static OpenRT.UI.Kit.KitControls;

namespace OpenRT.UI.Kit
{
    /// <summary>The pages of the skin editor, in the order of its rail.</summary>
    internal enum EditorPage
    {
        KeySettings,
        LabelSettings,
        GameElements,
        ExtraNoteColoring,
        Typing,
        KeyColours,
        Judgements,
        Sounds,
        Hitsounds,
        VsrgPlayfield,
        VsrgLanes,
        VsrgNotes
    }

    /// <summary>The status card shown above the Key settings page, if any.</summary>
    internal enum EditorNotice
    {
        None,
        Importing,
        ImportFailed,
        Exported,
        RestoreFailed
    }

    /// <summary>
    /// A question the editor asks over the page, as plain values. <paramref name="Options"/> is a list to choose from
    /// (backup dates), empty for a plain confirmation. <paramref name="ConfirmText"/> is null when there is nothing to
    /// confirm, so the one button closes the dialog. <paramref name="Button"/> is the button the keyboard is on: 0 the
    /// close button, 1 the confirm button.
    /// </summary>
    internal sealed record EditorDialog(
        string Title,
        IReadOnlyList<string> Lines,
        IReadOnlyList<string> Options,
        int Selected,
        string? ConfirmText,
        string CancelText,
        int Button);

    /// <summary>
    /// Everything one frame of the skin editor shows, as plain values: the real editor builds it from its state and the
    /// editor mock from example values, so both are drawn by <see cref="SkinEditorView"/>.
    /// </summary>
    /// <param name="SkinName">Shown after the screen's name in the top bar, or null.</param>
    /// <param name="NoticeText">The card's headline for <see cref="EditorNotice.ImportFailed"/> and <see cref="EditorNotice.Exported"/>; the file name for <see cref="EditorNotice.Importing"/>.</param>
    /// <param name="Items">The page's rows, in order; the Hitsounds page takes its 15 file rows part by part, a row of three sets for each part.</param>
    /// <param name="Focus">The label of the row drawn with a focus wash (the editor mock's), or null; the live editor passes null and marks its focus with <see cref="FocusLook"/> over the frame.</param>
    /// <param name="OpenDropdown">The label of the row or hitsound cell whose list is open, or null.</param>
    /// <param name="Hints">The key hint strip; null for the editor's usual hints.</param>
    internal sealed record EditorScene(
        SkinEditSession Session,
        EditorPage Page,
        EditorNotice Notice,
        string NoticeText,
        string? SkinName,
        IReadOnlyList<Item> Items,
        string? Focus,
        string? OpenDropdown,
        int Hovered,
        int DropdownFirst,
        float Scroll,
        EditorDialog? Dialog = null,
        IReadOnlyList<(string Key, string Label)>? Hints = null,
        bool VsrgMode = false);

    /// <summary>The clickable parts of a drawn editor frame, in canvas units; filled while drawing.</summary>
    internal sealed class EditorHits
    {
        public RectangleF Back;
        public RectangleF Reset;
        public RectangleF Restore;
        public RectangleF Keyboard;
        public RectangleF VsrgDiagram;

        /// <summary>An open dialog's card, its buttons (close, then confirm when there is one) and its options; empty without a dialog.</summary>
        public RectangleF DialogCard;
        public List<RectangleF> DialogButtons { get; } = new();
        public List<RectangleF> DialogOptions { get; } = new();
        public List<RectangleF> Actions { get; } = new();
        public List<RectangleF> Tabs { get; } = new();
        public List<RectangleF> Scopes { get; } = new();
        public List<(string Key, RectangleF Rect)> Keys { get; } = new();
        public List<RectangleF> VsrgKeymodes { get; } = new();
        public List<(int Column, RectangleF Rect)> VsrgLanes { get; } = new();

        /// <summary>The rows' parts (and an open list's options), indexing <see cref="EditorScene.Items"/>.</summary>
        public List<RowHit> Rows { get; } = new();
    }

    /// <summary>The skin editor's frame, shared by the editor and its mock: top bar, rail of pages, the page's panel and the key hints.</summary>
    internal static class SkinEditorView
    {
        internal const string FocusSelect = "@select";
        internal const string FocusKeyboard = "@keyboard";
        internal const string FocusVsrgKeymode = "@vsrg-keymode";
        internal const string FocusVsrgDiagram = "@vsrg-diagram";
        internal const string FocusReset = "@reset";
        internal const string FocusRestore = "@restore";
        internal const string FocusImport = "@import";
        internal const string FocusExport = "@export";

        /// <summary>The message the game shows when a skin file cannot be loaded.</summary>
        internal static string ImportFailedMessage => Texts.Skins.LoadFailed();

        /// <summary>A page of the rail; its name is chosen as it is drawn.</summary>
        internal readonly record struct PageTab(EditorPage Page)
        {
            public string Name => Page switch
            {
                EditorPage.KeySettings => Texts.Skins.KeysPage(),
                EditorPage.LabelSettings => Texts.Skins.LabelsPage(),
                EditorPage.GameElements => Texts.Skins.NotesEffectsPage(),
                EditorPage.ExtraNoteColoring => Texts.Skins.NoteColouringPage(),
                EditorPage.Typing => Texts.Skins.TypingPage(),
                EditorPage.KeyColours => Texts.Skins.KeyColoursPage(),
                EditorPage.Judgements => Texts.Common.JudgmentsHeading(),
                EditorPage.Sounds => Texts.Skins.SoundsPage(),
                EditorPage.VsrgPlayfield => Texts.Skins.PlayfieldPage(),
                EditorPage.VsrgLanes => Texts.Skins.LaneColoursPage(),
                EditorPage.VsrgNotes => Texts.Skins.NotesPage(),
                _ => Texts.Skins.HitsoundsPage()
            };
        }

        internal static readonly PageTab[] Pages =
        {
            new(EditorPage.KeySettings), new(EditorPage.LabelSettings), new(EditorPage.GameElements),
            new(EditorPage.ExtraNoteColoring), new(EditorPage.Typing), new(EditorPage.KeyColours),
            new(EditorPage.Judgements), new(EditorPage.Sounds), new(EditorPage.Hitsounds)
        };

        internal static readonly PageTab[] VsrgPages =
        {
            new(EditorPage.VsrgPlayfield), new(EditorPage.VsrgLanes), new(EditorPage.VsrgNotes),
            new(EditorPage.Judgements), new(EditorPage.Sounds), new(EditorPage.Hitsounds)
        };

        internal static bool IsVsrgPage(EditorPage page) =>
            page is EditorPage.VsrgPlayfield or EditorPage.VsrgLanes or EditorPage.VsrgNotes;

        internal static PageTab[] PagesFor(bool vsrgMode) => vsrgMode ? VsrgPages : Pages;

        /// <summary>
        /// The line under the heading of <paramref name="page"/>, or null. A skin keeps the files of these three pages, but a play
        /// shows and plays the game's own.
        /// </summary>
        internal static string? NoteOf(EditorPage page) =>
            page is EditorPage.Judgements or EditorPage.Sounds or EditorPage.Hitsounds ? Texts.Skins.PageFilesUnused() : null;

        internal static (string Text, bool Primary)[] Actions => new[]
        {
            (Texts.Skins.AddTypingSkin(), false), (Texts.Skins.SaveTypingCopy(), true)
        };

        internal static (string Text, bool Primary)[] VsrgActions => new[]
        {
            (Texts.Skins.AddLaneSkin(), false), (Texts.Skins.SaveLaneCopy(), true)
        };

        /// <summary>One of the choices of how many keys a change reaches.</summary>
        internal readonly record struct ScopeChip(KeyScope Scope)
        {
            public string Name => Scope switch
            {
                KeyScope.Row => Texts.Skins.ReachRow(),
                KeyScope.All => Texts.Skins.ReachEverything(),
                _ => Texts.Skins.ReachSingle()
            };
        }

        internal static readonly ScopeChip[] Scopes = { new(KeyScope.Key), new(KeyScope.Row), new(KeyScope.All) };

        internal static string ResetText => Texts.Skins.ResetAllSettings();
        internal static string RestoreText => Texts.Skins.ReturnToBackup();

        /// <summary>The message the editor shows when a backup cannot be restored.</summary>
        internal static string RestoreFailedMessage => Texts.Skins.BackupReturnFailed();

        // The hitsound table's headings and line names. The session's words are the skin file's keys and stay what they are.
        private static string HitsoundSetName(string set) => set switch
        {
            "soft" => Texts.Skins.HitsoundSetSecond(),
            "drum" => Texts.Skins.HitsoundSetThird(),
            _ => Texts.Skins.HitsoundSetFirst()
        };

        private static string HitsoundPartName(string part) => part switch
        {
            "hitclap" => Texts.Skins.HitsoundClap(),
            "hitwhistle" => Texts.Skins.HitsoundWhistle(),
            "hitfinish" => Texts.Skins.HitsoundCrash(),
            "sliderslide" => Texts.Skins.HitsoundLongNote(),
            _ => Texts.Skins.HitsoundBasic()
        };

        private const float LabelColumn = 190f;
        private const float CellGap = 24f;

        /// <summary>The names of a hitsound cell's row in <see cref="EditorScene.Items"/>: its set and part.</summary>
        internal static string CellName(int index) =>
            SkinEditSession.HitsoundKey(SkinEditSession.HitsoundSets[index % SkinEditSession.HitsoundSets.Count], SkinEditSession.HitsoundParts[index / SkinEditSession.HitsoundSets.Count]);

        /// <summary>
        /// Draws <paramref name="scene"/> on a <paramref name="width"/> by <paramref name="height"/> canvas over the backdrop picture
        /// <paramref name="backdrop"/>, and fills <paramref name="hits"/> when given. Returns the rows' layout, so the caller can keep the scroll
        /// position and the open list's first option the frame settled on.
        /// </summary>
        internal static RowsLayout Draw(UiPainter p, EditorScene scene, string? backdrop, float width, float height, EditorHits? hits)
        {
            var layout = DrawFrame(p, scene, backdrop, width, height, hits);
            if (scene.Dialog is { } dialog) DrawDialog(p, dialog, width, height, hits);
            return layout;
        }

        private static RowsLayout DrawFrame(UiPainter p, EditorScene scene, string? backdrop, float width, float height, EditorHits? hits)
        {
            var skin = p.Skin;
            var c = skin.Colours;
            var session = scene.Session;
            float margin = skin.Shape.Margin;
            float gap = skin.Shape.Gap;

            bool vsrgMode = scene.VsrgMode || IsVsrgPage(scene.Page);
            var activePages = PagesFor(vsrgMode);
            var activeActions = vsrgMode ? VsrgActions : Actions;

            p.FillScreen(c.Background);
            p.Backdrop(backdrop);

            var topbar = new RectangleF(margin, margin, width - margin * 2, 48f);
            var actionRects = new List<RectangleF>();
            var back = Topbar(p, topbar, Texts.Skins.EditorTitle(), scene.SkinName, activeActions, actionRects);

            var hintBar = new RectangleF(margin, height - margin - 30f, width - margin * 2, 30f);
            Hints(p, hintBar, scene.Hints ?? new[]
            {
                ("Esc", Texts.Common.LeaveScreen()), ("Ctrl+Tab", Texts.Common.ChangeSection()), ("↑↓", Texts.Common.ChooseSetting()),
                ("←→", Texts.Common.ChangeValue()), ("Enter", Texts.Common.OpenOrSwitch()), ("Ctrl+Z", Texts.Common.TakeBackChange()),
                ("Ctrl+Y", Texts.Skins.RepeatUndoneChange())
            });

            float middleTop = topbar.Bottom + p.PanelDepth(true) + gap * 1.5f;
            float middleBottom = hintBar.Y - gap * 1.5f;

            var tabRects = new List<RectangleF>();
            Rail(p, margin, middleTop, activePages.Select(x => new RailTab(x.Name, x.Page == scene.Page)).ToList(), tabRects);
            var reset = new RectangleF(margin, middleBottom - 46f - p.PanelDepth(true), RailWidth, 46f);
            p.Button(reset, ResetText);
            var restore = new RectangleF(margin, reset.Y - 12f - 46f - p.PanelDepth(true), RailWidth, 46f);
            p.Button(restore, RestoreText);

            if (hits != null)
            {
                hits.Back = back;
                hits.Reset = reset;
                hits.Restore = restore;
                hits.Actions.AddRange(actionRects);
                hits.Tabs.AddRange(tabRects);
            }

            float panelX = margin + RailWidth + gap * 2f;
            var panel = new RectangleF(panelX, middleTop, width - margin - panelX, middleBottom - middleTop - p.PanelDepth());
            p.Panel(panel);
            string pageName = activePages.First(x => x.Page == scene.Page).Name;
            float textX = panel.X + 36f;
            float listTop = PanelHeader(p, panel, pageName, NoteOf(scene.Page)) + 8f;
            float bottomLimit = hintBar.Y - 8f;
            var rows = new RowScene(scene.Focus, "", scene.OpenDropdown, scene.Hovered, null, scene.Scroll, scene.DropdownFirst);

            if (scene.Page == EditorPage.KeyColours)
            {
                DrawKeyColoursHeader(p, panel, session.Scope, hits);
                float boardBottom = DrawKeyboard(p, session, textX, listTop + 16f, hits);
                return DrawRows(p, panel, boardBottom + 18f, scene.Items, rows, bottomLimit, hits?.Rows);
            }

            if (scene.Page == EditorPage.VsrgLanes)
            {
                DrawVsrgKeymodesHeader(p, panel, session.VsrgKeymode, hits);
                if (scene.Notice != EditorNotice.None)
                {
                    var box = new RectangleF(textX, listTop, panel.Right - 48f - textX, 72f);
                    bool failed = scene.Notice is EditorNotice.ImportFailed or EditorNotice.RestoreFailed;
                    if (scene.Notice == EditorNotice.Importing) DrawImporting(p, box, scene.NoticeText);
                    else StatusCard(p, box, failed, scene.NoticeText);
                    listTop += box.Height + 12f;
                }
                float diagramBottom = VsrgSkinDiagram.DrawInteractive(p, session, textX, listTop + 12f, panel.Right - 48f - textX, hits);
                return DrawRows(p, panel, diagramBottom + 18f, scene.Items, rows, bottomLimit, hits?.Rows);
            }

            if (scene.Page == EditorPage.Hitsounds)
            {
                return DrawHitsounds(p, scene, panel, textX, listTop, panel.Right - 48f, bottomLimit, hits);
            }

            // The game's editor keeps the preview beside the controls; Typing pages show the key preview and VSRG pages show the lane preview.
            bool withPreview = scene.Page is EditorPage.KeySettings or EditorPage.LabelSettings or EditorPage.GameElements or EditorPage.ExtraNoteColoring
                or EditorPage.VsrgPlayfield or EditorPage.VsrgNotes;
            float controlRight = withPreview ? panel.Right - 48f - 380f : panel.Right - 48f;
            if (withPreview)
            {
                bool isVsrgPreview = IsVsrgPage(scene.Page);
                var card = new RectangleF(controlRight + 40f, listTop + 8f, panel.Right - 48f - (controlRight + 40f), isVsrgPreview ? 280f : 250f);
                if (scene.Notice == EditorNotice.Importing) DrawPreviewSkeleton(p, card);
                else if (isVsrgPreview) VsrgSkinDiagram.DrawPreviewCard(p, card, session);
                else DrawPreview(p, card, session);
            }

            if (scene.Notice != EditorNotice.None)
            {
                var box = new RectangleF(textX, listTop, controlRight + 16f - textX, 72f);
                switch (scene.Notice)
                {
                    case EditorNotice.Importing:
                        DrawImporting(p, box, scene.NoticeText);
                        break;
                    case EditorNotice.ImportFailed:
                    case EditorNotice.RestoreFailed:
                        StatusCard(p, box, true, scene.NoticeText);
                        break;
                    default:
                        StatusCard(p, box, false, scene.NoticeText);
                        break;
                }
                listTop += box.Height + 16f;
            }

            if (scene.Notice == EditorNotice.Importing)
            {
                DrawRowSkeletons(p, textX, listTop, controlRight, 6);
                return new RowsLayout(listTop, 0f);
            }

            return DrawRows(p, panel, listTop, scene.Items, rows, bottomLimit, textX, controlRight, hits?.Rows);
        }

        // ---------------------------------------------------------------- key drawing

        /// <summary>A key in the skin's shape: fill, border ring and label, drawn as the playfield draws it.</summary>
        private static void DrawKey(UiPainter p, RectangleF r, float shape, Colour4 fill, Colour4 border, float thickness, string label, Colour4 labelColour, float labelSize, bool showLabel = true)
        {
            // Shapes fill 92% of their quad, so the quad is grown to leave the key at the size of r.
            const float quadScale = 1f / 0.92f;
            float w = r.Width * quadScale, h = r.Height * quadScale;
            var quad = Quad.FromRectangle(r.X + (r.Width - w) / 2f, r.Y + (r.Height - h) / 2f, w, h);
            p.Renderer.DrawShape(quad, fill, shape);
            if (thickness > 0f) p.Renderer.DrawShape(quad, border, shape, -0.015f * thickness);
            // The label is placed and fitted as on the gameplay keyboard. Its text is sized in pixels here, and the atlas sizes
            // in points at 96 dpi, hence the 0.75.
            if (showLabel)
            {
                float pixels = Math.Max(UiPainter.MinimumReadableTextSize, labelSize);
                Gameplay.Drawables.VirtualKeyboardDrawable.DrawLabel(p.Renderer, label, shape, false, new System.Numerics.Vector2(r.X + r.Width / 2f, r.Y + r.Height / 2f), r.Width / 2f, pixels * 0.75f, labelColour, bold: false);
            }
        }

        /// <summary>
        /// The key preview: the key as the game draws it (see <see cref="NoteColours.KeyFor"/>), normal and pressed, side by
        /// side. A skin that colors keys one by one shows the "A" key, with its own entries where it has them.
        /// </summary>
        private static void DrawPreview(UiPainter p, RectangleF card, SkinEditSession session)
        {
            var c = p.Skin.Colours;
            p.Panel(card, raised: true);
            const float key = 120f;
            float shape = session.Skin.Visual.GetShapeTypeIndex();
            float cy = card.Y + 40f;
            var captions = new[] { Texts.Skins.PreviewResting(), Texts.Skins.PreviewHeld() };
            for (int i = 0; i < 2; i++)
            {
                float cx = card.X + card.Width * (i == 0 ? 0.28f : 0.72f);
                var r = new RectangleF(cx - key / 2f, cy, key, key);
                float size = session.DrawnLabelSize;
                var look = NoteColours.KeyFor(session.Skin, "a", pressed: i == 1, size) ?? NoteColours.LegacyKey(session.Skin.Colors, "a", pressed: i == 1, size);
                DrawKey(p, r, shape, look.Fill, look.Border, look.BorderWidth, "A", look.Label, look.LabelSize * key / 130f, session.LabelsShown);
                p.Text(captions[i], cx, r.Bottom + 28f, 16f, c.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Centre);
            }
        }

        // ---------------------------------------------------------------- dialog

        private const float DialogWidth = 760f;
        private const float DialogOptionHeight = 34f;
        private const float DialogButtonHeight = 46f;
        private const float DialogButtonWidth = 190f;

        /// <summary>A dim layer over the editor and a card with the dialog's title, lines, options and buttons, centered.</summary>
        private static void DrawDialog(UiPainter p, EditorDialog dialog, float width, float height, EditorHits? hits)
        {
            var c = p.Skin.Colours;
            p.FillScreen(new Colour4(0f, 0f, 0f, 0.55f));

            float optionsHeight = dialog.Options.Count * DialogOptionHeight;
            float cardHeight = 36f + 34f + dialog.Lines.Count * 28f + (dialog.Options.Count > 0 ? 12f + optionsHeight : 0f) + 28f + DialogButtonHeight + 32f;
            var card = new RectangleF((width - DialogWidth) / 2f, (height - cardHeight) / 2f, DialogWidth, cardHeight);
            p.Panel(card);

            float x = card.X + 36f;
            float y = card.Y + 36f;
            p.TextMiddle(dialog.Title, x, y + 17f, 24f, c.Text, FontFace.Text, FontWeight.SemiBold);
            y += 34f + 6f;
            foreach (string line in dialog.Lines)
            {
                p.TextMiddle(p.Fit(line, DialogWidth - 72f, 17f, FontFace.Text, FontWeight.Regular), x, y + 10f, 17f, c.Muted, FontFace.Text, FontWeight.Regular);
                y += 28f;
            }

            if (dialog.Options.Count > 0)
            {
                y += 12f;
                for (int i = 0; i < dialog.Options.Count; i++)
                {
                    var row = new RectangleF(x - 12f, y + i * DialogOptionHeight, DialogWidth - 48f, DialogOptionHeight);
                    bool selected = i == dialog.Selected;
                    if (selected)
                    {
                        p.Fill(row, c.AccentWash(p.PanelFace(raised: true).Fill, 0.14f, c.Text), 8f);
                        p.Fill(new RectangleF(row.X + 4f, row.Y + 7f, 4f, row.Height - 14f), c.Accent, 2f);
                    }
                    p.TextMiddle(dialog.Options[i], x + 8f, row.Y + row.Height / 2f, 17f, c.Text, FontFace.Text, selected ? FontWeight.SemiBold : FontWeight.Regular);
                    hits?.DialogOptions.Add(row);
                }
                y += optionsHeight;
            }

            y = card.Bottom - 32f - DialogButtonHeight;
            var buttons = new List<(RectangleF Rect, string Text, bool Primary)>();
            float right = card.Right - 36f;
            if (dialog.ConfirmText != null)
            {
                buttons.Add((new RectangleF(right - DialogButtonWidth, y, DialogButtonWidth, DialogButtonHeight), dialog.ConfirmText, true));
                right -= DialogButtonWidth + 16f;
            }
            buttons.Insert(0, (new RectangleF(right - DialogButtonWidth, y, DialogButtonWidth, DialogButtonHeight), dialog.CancelText, false));

            // The button Enter presses always carries the ring, whether the player reached the dialog by keyboard or mouse.
            for (int i = 0; i < buttons.Count; i++)
            {
                var (rect, text, primary) = buttons[i];
                p.Button(rect, text, primary);
                if (i == dialog.Button) FocusLook.Ring(p, new FocusTarget(rect, p.Skin.Shape.Radius, primary ? (p.Skin.Shape.Style == SurfaceStyle.Keycap ? 4f : 0f) : p.PanelDepth(true)));
                hits?.DialogButtons.Add(rect);
            }
            if (hits != null) hits.DialogCard = card;
        }

        private static void DrawPreviewSkeleton(UiPainter p, RectangleF card)
        {
            p.Panel(card, raised: true);
            const float key = 120f;
            for (int i = 0; i < 2; i++)
            {
                float cx = card.X + card.Width * (i == 0 ? 0.28f : 0.72f);
                p.Skeleton(new RectangleF(cx - key / 2f, card.Y + 40f, key, key), key * 0.2f);
                p.Skeleton(new RectangleF(cx - 36f, card.Y + 40f + key + 18f, 72f, 18f), 6f);
            }
        }

        // ---------------------------------------------------------------- pages

        private static void DrawVsrgKeymodesHeader(UiPainter p, RectangleF panel, string activeKeymode, EditorHits? hits)
        {
            var c = p.Skin.Colours;
            float y = panel.Y + 18f;
            float right = panel.Right - 48f;
            var keymodes = SkinEditSession.VsrgKeymodes;
            var rects = new RectangleF[keymodes.Count];
            for (int i = keymodes.Count - 1; i >= 0; i--)
            {
                string label = TextNames.Mode(VsrgSkinData.ParseKeymodeLabel(keymodes[i]));
                bool active = string.Equals(keymodes[i], activeKeymode, StringComparison.OrdinalIgnoreCase);
                float w = p.Measure(label, 15f, FontFace.Text, FontWeight.SemiBold) + 32f;
                var chip = new RectangleF(right - w, y, w, 38f);
                p.Panel(chip, raised: true, highlighted: active);
                p.TextMiddle(label, chip.X + w / 2f, chip.Y + 19f, 15f, active ? p.PanelText(true) : c.Text, FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
                rects[i] = chip;
                right -= w + 10f;
            }
            p.TextMiddle(Texts.Skins.KeymodeChooser(), right - 8f, y + 19f, 15f, c.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Right);
            hits?.VsrgKeymodes.AddRange(rects);
        }

        private static void DrawKeyColoursHeader(UiPainter p, RectangleF panel, KeyScope scope, EditorHits? hits)
        {
            var c = p.Skin.Colours;
            float y = panel.Y + 18f;
            float right = panel.Right - 48f;
            var rects = new RectangleF[Scopes.Length];
            for (int i = Scopes.Length - 1; i >= 0; i--)
            {
                string label = Scopes[i].Name;
                bool active = Scopes[i].Scope == scope;
                float w = p.Measure(label, 15f, FontFace.Text, FontWeight.SemiBold) + 36f;
                var chip = new RectangleF(right - w, y, w, 38f);
                p.Panel(chip, raised: true, highlighted: active);
                p.TextMiddle(label, chip.X + w / 2f, chip.Y + 19f, 15f, active ? p.PanelText(true) : c.Text, FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
                rects[i] = chip;
                right -= w + 10f;
            }
            float labelWidth = p.TextMiddle(Texts.Skins.ChangeReach(), right - 8f, y + 19f, 15f, c.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Right);
            float legendRight = right - 8f - labelWidth - 36f;
            float textWidth = p.TextMiddle(Texts.Skins.OwnColourLegend(), legendRight, y + 19f, 15f, c.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Right);
            p.Circle(legendRight - textWidth - 14f, y + 19f, 5f, c.Accent);
            hits?.Scopes.AddRange(rects);
        }

        /// <summary>The three letter rows in the skin's shape, row offsets and per-key colours; returns the y under the last row.</summary>
        private static float DrawKeyboard(UiPainter p, SkinEditSession session, float x, float y, EditorHits? hits)
        {
            var c = p.Skin.Colours;
            const float key = 56f;
            const float pitch = 66f;
            var rt = session.Skin;
            float shape = rt.Visual.GetShapeTypeIndex();
            var colors = rt.Colors;
            float thickness = colors.KeyBorderThickness;
            float labelSize = session.DrawnLabelSize * key / 130f;
            var rows = SkinEditSession.KeyRows;
            float[] offsets = rt.Keyboard.RowOffsets.Length >= rows.Count ? rt.Keyboard.RowOffsets : new[] { 1.75f, 2f, 2.5f };
            var selected = session.SelectedKeys;

            var area = new RectangleF(x - 14f, y - 10f, 10 * pitch + 28f, rows.Count * pitch + 6f);
            if (hits != null) hits.Keyboard = area;

            for (int row = 0; row < rows.Count; row++)
            {
                for (int col = 0; col < rows[row].Length; col++)
                {
                    string k = rows[row][col].ToString();
                    var r = new RectangleF(x + (col + offsets[row] - offsets[0]) * pitch, y + row * pitch, key, key);
                    var fill = colors.KeyColors.TryGetValue(k, out var f) ? Colour4.FromObject(f, SkinEditSession.FallbackKey) : SkinEditSession.FallbackKey;
                    var border = colors.KeyBorderColors.TryGetValue(k, out var b) ? Colour4.FromObject(b, SkinEditSession.FallbackBorder) : Colour4.FromObject(colors.Border, SkinEditSession.FallbackBorder);
                    var label = colors.KeyLabelColors.TryGetValue(k, out var l) ? Colour4.FromObject(l, Colour4.White) : Colour4.FromObject(colors.Label, Colour4.White);
                    DrawKey(p, r, shape, fill, border, thickness, k.ToUpperInvariant(), label, labelSize);
                    // The mark sits on the key's corner, and keys are dark in a light theme too.
                    if (session.HasOwnColour(k)) p.Circle(r.Right - 3f, r.Y + 3f, 6f, c.AccentOn(UiPainter.Over(fill, p.PanelFace().Fill)));
                    if (selected.Contains(k))
                    {
                        var ring = UiPainter.Inset(r, -6f);
                        p.Renderer.DrawShape(Quad.FromRectangle(ring.X - ring.Width * 0.04f, ring.Y - ring.Height * 0.04f, ring.Width * 1.08f, ring.Height * 1.08f), c.Accent, shape, -0.04f);
                    }
                    hits?.Keys.Add((k, r));
                }
            }
            return y + rows.Count * pitch;
        }

        /// <summary>The 15 hitsounds as a table: sets across, sounds down, each a file dropdown; its open list is drawn last.</summary>
        private static RowsLayout DrawHitsounds(UiPainter p, EditorScene scene, RectangleF panel, float x, float top, float right, float bottomLimit, EditorHits? hits)
        {
            var c = p.Skin.Colours;
            var sets = SkinEditSession.HitsoundSets;
            float cellWidth = (right - x - LabelColumn - CellGap * (sets.Count - 1)) / sets.Count;
            for (int col = 0; col < sets.Count; col++)
                p.Label(HitsoundSetName(sets[col]), x +LabelColumn + col * (cellWidth + CellGap), top + 4f);

            float y = top + 36f;
            (RectangleF Anchor, DropdownControl Options, int Index)? open = null;
            for (int part = 0; part < SkinEditSession.HitsoundParts.Count; part++)
            {
                p.TextMiddle(HitsoundPartName(SkinEditSession.HitsoundParts[part]), x, y + 21f, 18f, c.Text, FontFace.Text, FontWeight.SemiBold);
                for (int col = 0; col < sets.Count; col++)
                {
                    int index = part * sets.Count + col;
                    var cell = new RectangleF(x + LabelColumn + col * (cellWidth + CellGap), y, cellWidth, 42f);
                    if (scene.Items[index] is not Setting { Control: FileControl file } setting) continue;
                    bool isOpen = setting.Label == scene.OpenDropdown;
                    DrawDropdown(p, cell, file.File, isOpen);
                    hits?.Rows.Add(new RowHit(HitPart.Dropdown, index, 0, cell));
                    if (isOpen) open = (cell, FileChoicesOf(file.File), index);
                }
                y += RowHeight;
            }

            int first = scene.DropdownFirst;
            if (open is var (anchor, options, openIndex))
            {
                var geometry = DropdownListGeometry(p, anchor, options.Options.Count, scene.Hovered, scene.DropdownFirst, panel.Y + 8f, bottomLimit);
                DrawDropdownList(p, geometry, options.Options, options.Selected, scene.Hovered);
                first = geometry.First;
                if (hits != null)
                {
                    hits.Rows.Add(new RowHit(HitPart.DropdownList, openIndex, 0, geometry.List));
                    for (int i = 0; i < geometry.Visible; i++)
                        hits.Rows.Add(new RowHit(HitPart.Option, openIndex, geometry.First + i, DropdownOptionRect(geometry.List, i)));
                }
            }
            return new RowsLayout(top, 0f, 0f, 0f, first);
        }

        private static void DrawImporting(UiPainter p, RectangleF box, string fileName)
        {
            var c = p.Skin.Colours;
            p.Panel(box, raised: true);
            p.TextMiddle(Texts.Skins.FileReading(fileName), box.X + 36f, box.Y + 26f, 18f, c.Text, FontFace.Text, FontWeight.SemiBold);
            p.Bar(new RectangleF(box.X + 36f, box.Y + 48f, box.Width - 72f, 6f), 0.6f, c.Accent);
        }

        /// <summary>Placeholder rows, each the size of a label and a control.</summary>
        private static void DrawRowSkeletons(UiPainter p, float textX, float top, float controlRight, int count)
        {
            for (int i = 0; i < count; i++)
            {
                float cy = top + i * RowHeight + RowHeight / 2f;
                p.Skeleton(new RectangleF(textX, cy - 9f, 200f, 18f), 6f);
                p.Skeleton(new RectangleF(controlRight - 240f, cy - 19f, 240f, 38f));
            }
        }
    }
}
