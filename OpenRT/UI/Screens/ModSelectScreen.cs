using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using OpenRT.Beatmaps;
using OpenRT.Framework.Bindables;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Input;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using Veldrid;
using static OpenRT.UI.Kit.KitControls;

namespace OpenRT.UI.Screens
{
    /// <summary>
    /// The mod select, a panel centered on a dimmed 1920x1080 canvas over the screen underneath, drawn with the UI kit: one
    /// row per mod (short name chip, name, one-line description, switch) under the category headings, and the Deselect all
    /// and Close buttons. While it is open it takes every key, so nothing reaches the screen under it.
    /// <para>
    /// The OD override row shows only for the typing mode in official rating mode, and carries a number field beside its
    /// switch while the mod is on. The field is typed in as the settings' number fields are (see <see cref="NumberEditing"/>);
    /// while it is, the screen takes the text, and Esc reverts the field before it closes the screen.
    /// </para>
    /// <para>
    /// Input arrives on the update thread and drawing happens on the draw thread. What the draw thread needs of the mods is
    /// mirrored into an immutable <see cref="ModsView"/> whenever <see cref="ModManager"/> reports a change, because the
    /// manager's own set is not safe to walk from the draw thread; hits are resolved against the last drawn frame, as the
    /// settings screen does.
    /// </para>
    /// </summary>
    public sealed class ModSelectScreen
    {
        public const float CanvasWidth = 1920f, CanvasHeight = 1080f;

        private const float PanelWidth = 960f;
        private const float ButtonHeight = 42f;
        private const float ChipHeight = 30f;
        // Wide enough for the longest chip, "OD 10.5", with a gap before the name.
        private const float ChipColumn = 96f;

        // The switch with its "On" or "Off" word to the left of it (see KitControls.DrawToggle), and the gap before the number field.
        private const float ToggleSpan = 102f;
        private const float FieldGap = 16f;
        private const float NoteGap = 12f;
        private const float DescriptionGap = 16f;

        // Names the number field in its edit and remark; it is never drawn.
        private const string OdLabel = OdOverrideMod.Id;

        private sealed record DrawnFrame(IReadOnlyList<RectangleF> Rows, RectangleF DeselectAll, RectangleF Close, RectangleF Panel)
        {
            public static DrawnFrame Empty { get; } = new(Array.Empty<RectangleF>(), default, default, default);

            /// <summary>The OD override's number field, or an empty rectangle while the row is not drawn or the mod is off.</summary>
            public RectangleF OdField { get; init; }

            /// <summary>The Rhythm Judge list while it is open: its rectangle and the options shown; no options while it is closed.</summary>
            public DropdownGeometry DropdownList { get; init; }
        }

        /// <summary>What the draw thread reads of the mods: the rows shown (in drawing order), the active ids, the Rhythm Judge level and the OD override's value. It holds no words; they are asked for as the screen is drawn.</summary>
        private sealed record ModsView(IReadOnlyList<Mod> Shown, IReadOnlySet<string> Active, int Level, string OdText)
        {
            public static ModsView Empty { get; } = new(Array.Empty<Mod>(), new HashSet<string>(), RhythmJudgeRules.DefaultLevel, OdOverrideMod.Format(OdOverrideMod.DefaultValue));

            /// <summary>The text of the chip of <paramref name="mod"/>'s row.</summary>
            public string ChipOf(Mod mod) =>
                mod.Id == RhythmJudgeId ? Texts.Common.RhythmJudgeLevel(Level)
                : mod.Id == OdOverrideMod.Id && Active.Contains(mod.Id) ? Texts.Common.OdValue(OdText)
                : ModWords.ShortNameOf(mod.Id);
        }

        /// <summary>
        /// The id of the Rhythm Judge row. The level is a setting, not a mod: the row is in the list in Rhythm Rating mode, where the OD
        /// override row is not, and the manager knows nothing of it, so it is never an active mod, a chip on the Mods button or on the results.
        /// </summary>
        public const string RhythmJudgeId = "rhythm-judge";

        private static readonly Mod RhythmJudgeMod = new()
        {
            Id = RhythmJudgeId,
            Category = ModCategory.Special
        };

        private readonly ModManager manager;
        private readonly BindableInt? rhythmJudgeLevel;
        private readonly NumberEditing numbers = new();
        private readonly SliderRow odRow;
        private readonly object sync = new();

        // Tab walks three controls: the mod list as one, then Deselect all, then Close. This stands for the list in that order.
        private const int ModsZone = -1;

        private int focus;
        // The Rhythm Judge list, opened by Enter or a click on its row: the option the highlight is on, which Enter picks.
        private bool dropdownOpen;
        private int highlight;
        // The mod the focus was on when it last left the list, where Tab comes back to.
        private int modsMemory;
        // The pointer on the panel's canvas, or null before it has moved; drawn as a hover wash.
        private Vector2? hover;
        private volatile bool isOpen;
        private volatile ModsView view = ModsView.Empty;
        private volatile DrawnFrame drawn = DrawnFrame.Empty;

        /// <param name="rhythmJudgeLevel">
        /// The Rhythm Judge level setting, shown as a row for the typing mode in Rhythm Rating mode; no Rhythm Judge row when null.
        /// </param>
        public ModSelectScreen(ModManager manager, BindableInt? rhythmJudgeLevel = null)
        {
            this.manager = manager;
            this.rhythmJudgeLevel = rhythmJudgeLevel;
            if (rhythmJudgeLevel != null) rhythmJudgeLevel.ValueChanged += _ => RefreshView();
            odRow = new SliderRow(
                OdLabel, "",
                new SliderPart(OdOverrideMod.Min, OdOverrideMod.Max, OdOverrideMod.Step, () => manager.OdValue, v => manager.SetOd(v), OdOverrideMod.Format, NumberEntry.Plain),
                () => manager.IsModActive(OdOverrideMod.Id));
            manager.OnModsChanged += RefreshView;
            view = BuildView();
        }

        /// <summary>Whether the screen is shown (and taking input).</summary>
        public bool IsOpen => isOpen;

        /// <summary>The smallest text the last frame drew, for the readability check of visual snapshots.</summary>
        public float SmallestTextSize { get; private set; } = float.MaxValue;

        /// <summary>Whether the focus ring is drawn; the game shares one instance between its screens.</summary>
        public FocusVisibility Visibility { get; set; } = new();

        /// <summary>The id of the mod the focus is on, or null while it is on the Deselect all or Close button.</summary>
        public string? FocusedModId
        {
            get
            {
                lock (sync)
                {
                    var shown = view.Shown;
                    return focus < shown.Count ? shown[focus].Id : null;
                }
            }
        }

        /// <summary>Whether the focus is on the Deselect all button.</summary>
        public bool FocusOnDeselectAll
        {
            get
            {
                lock (sync) return focus == DeselectAllStop;
            }
        }

        /// <summary>Whether the focus is on the Close button.</summary>
        public bool FocusOnClose
        {
            get
            {
                lock (sync) return focus == CloseStop;
            }
        }

        /// <summary>Whether the OD override's number field is being typed in.</summary>
        public bool IsEditingNumber
        {
            get
            {
                lock (sync) return numbers.IsActive;
            }
        }

        /// <summary>The text in the OD override's number field while it is typed in, or null.</summary>
        public string? NumberDraft
        {
            get
            {
                lock (sync) return numbers.View.Edit?.Draft;
            }
        }

        /// <summary>The remark under the OD override's field (which limit a typed value was held to), or null.</summary>
        public string? NumberNote
        {
            get
            {
                lock (sync) return numbers.View.Notes.TryGetValue(OdLabel, out var note) ? note.Text : null;
            }
        }

        /// <summary>The mods in the order the keys move over them (category by category), then the two buttons.</summary>
        private int StopCount => view.Shown.Count + 2;

        private int DeselectAllStop => view.Shown.Count;

        private int CloseStop => view.Shown.Count + 1;

        /// <summary>The heading shown over the mods of <paramref name="category"/>.</summary>
        public static string CategoryName(ModCategory category) => category switch
        {
            ModCategory.DifficultyReduction => Texts.Mods.EasierGroup(),
            ModCategory.DifficultyIncrease => Texts.Mods.HarderGroup(),
            _ => Texts.Mods.OtherGroup()
        };

        private int RhythmJudgeLevelNow => Math.Clamp(rhythmJudgeLevel?.Value ?? RhythmJudgeRules.DefaultLevel, RhythmJudgeRules.MinLevel, RhythmJudgeRules.MaxLevel);

        private const int RhythmJudgeLevelCount = RhythmJudgeRules.MaxLevel - RhythmJudgeRules.MinLevel + 1;

        private ModsView BuildView()
        {
            // Resolve mode-scoped mods dynamically so switching between Typing and VSRG exposes each mode's mods.
            var available = Enum.GetValues<ModCategory>().SelectMany(manager.GetModsByCategory).ToList();
            if (rhythmJudgeLevel != null) available.Add(RhythmJudgeMod);
            // The OD override applies in official mode and Rhythm Judge in Rhythm Rating mode, both to the typing mode only (the
            // override is its mod): the lane modes are judged by the ruleset chosen in song select.
            bool rhythmJudgeApplies = !manager.OfficialMode && manager.ActiveMode != GameMode.Vsrg;
            var shown = available.Where(m => m.Id == OdOverrideMod.Id ? manager.OfficialMode : m.Id != RhythmJudgeId || rhythmJudgeApplies).ToList();
            return new ModsView(shown, manager.GetActiveMods().Select(m => m.Id).ToHashSet(), RhythmJudgeLevelNow, OdOverrideMod.Format(manager.OdValue));
        }

        private void RefreshView()
        {
            var next = BuildView();
            lock (sync)
            {
                int before = view.Shown.Count;
                view = next;
                // A row that appears or goes (the rating mode changed) moves the two buttons; the focus keeps its place among them.
                if (focus >= before) focus += next.Shown.Count - before;
                focus = Math.Clamp(focus, 0, StopCount - 1);
                modsMemory = Math.Clamp(modsMemory, 0, Math.Max(0, next.Shown.Count - 1));
            }
        }

        // ---------------------------------------------------------------- state changes

        /// <summary>Shows the screen with the first mod focused.</summary>
        public void Open()
        {
            RefreshView();
            lock (sync)
            {
                focus = 0;
                modsMemory = 0;
                // The pointer's position from before the screen opened would wash whatever is under it until the pointer moves.
                hover = null;
                dropdownOpen = false;
                numbers.Cancel();
                numbers.ClearNotes();
            }
            isOpen = true;
        }

        /// <summary>Hides the screen; the text of the number field being typed in is kept.</summary>
        public void Close()
        {
            lock (sync)
            {
                hover = null;
                dropdownOpen = false;
                numbers.Commit();
                numbers.ClearNotes();
            }
            isOpen = false;
        }

        public void Toggle()
        {
            if (isOpen) Close();
            else Open();
        }

        /// <summary>Keeps the text of the number field being typed in, as pressing outside it does.</summary>
        public void CommitNumberEdit()
        {
            lock (sync) numbers.Commit();
        }

        /// <summary>
        /// Whether <paramref name="canvasPoint"/> is over the panel of the last drawn frame; nothing is before the first
        /// frame is drawn. A press outside it is the player leaving, which the input stack's light dismiss acts on.
        /// </summary>
        public bool PanelContains(Vector2 canvasPoint) => drawn.Panel.Contains(canvasPoint);

        // ---------------------------------------------------------------- input

        private void Activate(int stop)
        {
            var shown = view.Shown;
            MenuClick.AskIf(stop != DeselectAllStop || view.Active.Count > 0);
            if (stop < shown.Count && shown[stop].Id == RhythmJudgeId) OpenRhythmJudgeList();
            else if (stop < shown.Count) manager.ToggleMod(shown[stop].Id);
            else if (stop == DeselectAllStop) manager.ClearMods();
            else Close();
        }

        // Left and Right step the level without opening the list, and stop at R1 and R13.
        private void StepRhythmJudge(int direction)
        {
            if (rhythmJudgeLevel == null) return;
            rhythmJudgeLevel.Value = Math.Clamp(rhythmJudgeLevel.Value + direction, RhythmJudgeRules.MinLevel, RhythmJudgeRules.MaxLevel);
        }

        /// <summary>Whether the Rhythm Judge list is open; it then takes every key.</summary>
        public bool HasOpenDropdown
        {
            get
            {
                lock (sync) return dropdownOpen;
            }
        }

        /// <summary>The option the open list's highlight is on, as an index into the levels from R1 (Enter picks it); 0 while it is closed.</summary>
        public int DropdownHighlight
        {
            get
            {
                lock (sync) return dropdownOpen ? highlight : 0;
            }
        }

        /// <summary>Opens the Rhythm Judge list with the highlight on the current level; does nothing without a Rhythm Judge setting.</summary>
        private void OpenRhythmJudgeList()
        {
            if (rhythmJudgeLevel == null) return;
            lock (sync)
            {
                highlight = RhythmJudgeLevelNow - RhythmJudgeRules.MinLevel;
                dropdownOpen = true;
            }
        }

        /// <summary>Closes the Rhythm Judge list without choosing (Esc, or a press outside it).</summary>
        public void CloseDropdown()
        {
            lock (sync) dropdownOpen = false;
        }

        /// <summary>Whether <paramref name="canvasPoint"/> is over the open list of the last drawn frame.</summary>
        public bool DropdownContains(Vector2 canvasPoint)
        {
            var frame = drawn;
            lock (sync) return dropdownOpen && frame.DropdownList.Visible > 0 && frame.DropdownList.List.Contains(canvasPoint);
        }

        // The option of the last drawn list under the point, or -1.
        private static int OptionAt(DrawnFrame frame, Vector2 point)
        {
            var list = frame.DropdownList;
            for (int slot = 0; slot < list.Visible; slot++)
            {
                if (DropdownOptionRect(list.List, slot).Contains(point)) return list.First + slot;
            }
            return -1;
        }

        private void SelectRhythmJudge(int option)
        {
            if (rhythmJudgeLevel != null) rhythmJudgeLevel.Value = RhythmJudgeRules.MinLevel + Math.Clamp(option, 0, RhythmJudgeLevelCount - 1);
        }

        // Up and Down move the highlight, Enter and Space pick it, Esc closes; every other key is used and does nothing.
        private void HandleDropdownKey(Key key)
        {
            switch (key)
            {
                case Key.Escape:
                    dropdownOpen = false;
                    MenuClick.Ask();
                    break;
                case Key.Up:
                    highlight = Math.Max(0, highlight - 1);
                    break;
                case Key.Down:
                    highlight = Math.Min(RhythmJudgeLevelCount - 1, highlight + 1);
                    break;
                case Key.Enter:
                case Key.KeypadEnter:
                case Key.Space:
                    SelectRhythmJudge(highlight);
                    dropdownOpen = false;
                    MenuClick.Ask();
                    break;
            }
        }

        /// <summary>
        /// Esc while a number field is typed in reverts it and returns true; the input stack then does not close the screen.
        /// Returns false when no field is open, and Esc closes the screen.
        /// </summary>
        public bool HandleEscape()
        {
            lock (sync)
            {
                if (dropdownOpen)
                {
                    dropdownOpen = false;
                    MenuClick.Ask();
                    return true;
                }
                if (!numbers.IsActive) return false;
                numbers.Cancel();
                return true;
            }
        }

        /// <summary>Appends a typed character to the number field being typed in; the screen takes the text either way, so it never reaches a search box underneath.</summary>
        public void HandleText(char character)
        {
            lock (sync)
            {
                if (numbers.IsActive) numbers.Type(character);
            }
        }

        /// <summary>
        /// Handles a key press (including auto-repeat) while the screen is open; every key is used, so none reaches the
        /// screen underneath. Esc closes (after reverting a number field being typed in); Up and Down move the focus over the
        /// mods and then the two buttons; Tab and Shift+Tab move it between the mod list, Deselect all and Close; Enter and
        /// Space press the focused row or button; Right on the OD override row starts typing in its number field. While the
        /// field is typed in it takes Enter, Esc, Up, Down, Backspace and Tab as <see cref="NumberEditing"/> defines them. Enter or
        /// Space on the Rhythm Judge row opens its list, and Left and Right on it step the level; while the list is open it takes every key.
        /// </summary>
        public bool HandleKey(Key key, ModifierKeys modifiers)
        {
            int? pressed = null;
            lock (sync)
            {
                if (dropdownOpen)
                {
                    HandleDropdownKey(key);
                    return true;
                }
                if (numbers.HandleKey(key, modifiers)) return true;
                // The mods have no undo, so the key is left for a message that offers one.
                if (key == Key.Z && modifiers.HasFlag(ModifierKeys.Control)) return false;
                switch (FocusNavigator.Classify(key, modifiers))
                {
                    case FocusCommand.NextStop:
                        MoveBetweenControls(1);
                        break;
                    case FocusCommand.PreviousStop:
                        MoveBetweenControls(-1);
                        break;
                    case FocusCommand.Activate:
                        pressed = focus;
                        break;
                    default:
                        switch (key)
                        {
                            case Key.Escape:
                                Close();
                                break;
                            case Key.Up:
                                focus = Math.Max(0, focus - 1);
                                break;
                            case Key.Down:
                                focus = Math.Min(StopCount - 1, focus + 1);
                                break;
                            case Key.Left:
                            case Key.Right:
                                var shown = view.Shown;
                                if (focus >= shown.Count) break;
                                if (shown[focus].Id == RhythmJudgeId) StepRhythmJudge(key == Key.Right ? 1 : -1);
                                else if (key == Key.Right && shown[focus].Id == OdOverrideMod.Id) numbers.Begin(odRow, 0);
                                break;
                        }
                        break;
                }
            }
            if (pressed is int stop) Activate(stop);
            return true;
        }

        private void MoveBetweenControls(int direction)
        {
            int count = view.Shown.Count;
            if (focus < count) modsMemory = focus;
            int zone = FocusNavigator.Next(new[] { ModsZone, DeselectAllStop, CloseStop }, focus < count ? ModsZone : focus, direction);
            focus = zone == ModsZone ? Math.Clamp(modsMemory, 0, Math.Max(0, count - 1)) : zone;
        }

        /// <summary>
        /// The left button went down at <paramref name="canvasPoint"/>, inside the panel (see <see cref="PanelContains"/>). A press
        /// anywhere but on the number field being typed in keeps its text, whatever the press then does.
        /// </summary>
        public void PointerDown(Vector2 canvasPoint)
        {
            var frame = drawn;
            int? pressed = null;
            lock (sync)
            {
                if (dropdownOpen)
                {
                    // The list's own press: an option picks it; any other press ends the list (the input stack takes the ones outside it first).
                    int option = OptionAt(frame, canvasPoint);
                    if (option >= 0) SelectRhythmJudge(option);
                    dropdownOpen = false;
                    MenuClick.Ask();
                    return;
                }
                bool onField = frame.OdField.Width > 0f && frame.OdField.Contains(canvasPoint);
                if (numbers.IsActive && !onField) numbers.Commit();
                if (onField)
                {
                    int at = view.Shown.ToList().FindIndex(m => m.Id == OdOverrideMod.Id);
                    if (at >= 0) focus = at;
                    numbers.Begin(odRow, 0);
                }
                else if (frame.Close.Contains(canvasPoint)) pressed = CloseStop;
                else if (frame.DeselectAll.Contains(canvasPoint)) pressed = DeselectAllStop;
                else
                {
                    for (int i = 0; i < frame.Rows.Count; i++)
                    {
                        if (!frame.Rows[i].Contains(canvasPoint)) continue;
                        pressed = i;
                        break;
                    }
                }
                if (pressed is int target) focus = target;
            }
            if (pressed is int stop) Activate(stop);
        }

        /// <summary>Forgets the pointer's position, as when it has left the window.</summary>
        public void ClearHover()
        {
            lock (sync) hover = null;
        }

        /// <summary>The pointer moved to <paramref name="canvasPoint"/>; the control under it gets the hover wash.</summary>
        public void PointerMoved(Vector2 canvasPoint)
        {
            var frame = drawn;
            lock (sync)
            {
                hover = canvasPoint;
                // An option under the pointer takes the highlight, as in the settings' lists.
                if (dropdownOpen && OptionAt(frame, canvasPoint) is int option and >= 0) highlight = option;
            }
        }

        // ---------------------------------------------------------------- drawing

        /// <summary>
        /// Draws the screen on the 1920x1080 canvas over what is already drawn (draw thread, inside a frame); the caller
        /// returns to window units after. <paramref name="song"/> themes the colors.
        /// </summary>
        public void Draw(VeldridRenderer renderer, Func<PreviewChart, UiSkin> theme, UiImageCache images, PreviewChart song)
        {
            int focused;
            Vector2? pointer;
            NumberView numberView;
            bool listOpen;
            int listHighlight;
            lock (sync)
            {
                focused = focus;
                pointer = hover;
                numberView = numbers.View;
                listOpen = dropdownOpen;
                listHighlight = highlight;
            }
            var snapshot = view;
            var shown = snapshot.Shown;
            var on = snapshot.Active;

            var skin = theme(song);
            var p = new UiPainter(renderer, skin, images);
            var c = skin.Colours;
            const float width = CanvasWidth, height = CanvasHeight;

            UiPainter.ResetTextSizeTracking();
            renderer.SetVirtualViewport(width, height);
            images.BeginFrame();

            p.FillScreen(new Colour4(0f, 0f, 0f, 0.6f));

            var categories = Enum.GetValues<ModCategory>().Where(cat => shown.Any(m => m.Category == cat)).ToList();
            float listHeight = categories.Count * HeadingHeight + shown.Count * RowHeight;
            const float headerHeight = 78f;
            const float footerHeight = 6f + 16f + ButtonHeight + 22f;
            float panelHeight = headerHeight + listHeight + footerHeight;
            var panel = new RectangleF((width - PanelWidth) / 2f, (height - panelHeight) / 2f, PanelWidth, panelHeight);
            p.Panel(panel);
            float listTop = PanelHeader(p, panel, Texts.Common.OpenModifiers(), null);

            float textX = panel.X + 36f;
            float controlRight = panel.Right - 48f;
            float frameLeft = panel.X + 16f;
            float frameRight = controlRight + 16f;

            var rows = new List<RectangleF>();
            var odField = default(RectangleF);
            var rhythmJudgeAnchor = default(RectangleF);
            float y = listTop;
            int index = 0;
            foreach (var category in categories)
            {
                p.Label(CategoryName(category), textX, y + 16f);
                y += HeadingHeight;
                bool first = true;
                foreach (var mod in shown.Where(m => m.Category == category))
                {
                    var rect = new RectangleF(frameLeft, y, frameRight - frameLeft, RowHeight);
                    if (!first) p.Divider(textX, y, controlRight - textX);
                    bool selected = on.Contains(mod.Id);
                    var number = mod.Id == OdOverrideMod.Id && selected ? new NumberDraw(snapshot.OdText, numberView) : null;
                    var field = DrawRow(p, mod, snapshot.ChipOf(mod), rect, textX, controlRight, selected, number,
                        mod.Id == RhythmJudgeId ? SettingsLabels.RhythmJudgeOptions[snapshot.Level - RhythmJudgeRules.MinLevel] : null, listOpen);
                    if (field is { } drawnField) odField = drawnField;
                    if (mod.Id == RhythmJudgeId) rhythmJudgeAnchor = RhythmJudgeAnchor(rect, controlRight);
                    rows.Add(rect);
                    first = false;
                    y += RowHeight;
                    index++;
                }
            }

            float dividerY = y + 6f;
            p.Divider(panel.X + 24f, dividerY, panel.Width - 48f);
            float buttonTop = dividerY + 16f;
            float buttonCentre = buttonTop + ButtonHeight / 2f;

            float close = ButtonWidth(p, Texts.Common.CloseView());
            var closeRect = new RectangleF(panel.Right - 36f - close, buttonTop, close, ButtonHeight);
            float deselect = ButtonWidth(p, Texts.Mods.RemoveAll());
            var deselectRect = new RectangleF(closeRect.X - 14f - deselect, buttonTop, deselect, ButtonHeight);
            p.Button(deselectRect, Texts.Mods.RemoveAll());
            p.Button(closeRect, Texts.Common.CloseView(), primary: true);

            float hintX = textX;
            bool onActiveOdRow = focused < shown.Count && shown[focused].Id == OdOverrideMod.Id && on.Contains(OdOverrideMod.Id);
            bool onRhythmJudgeRow = focused < shown.Count && shown[focused].Id == RhythmJudgeId;
            foreach (var (key, label) in HintsFor(numberView.IsEditing, onActiveOdRow, onRhythmJudgeRow, listOpen))
                hintX += p.KeyHint(hintX, buttonCentre, key, label) + 24f;

            string focusKey = focused < shown.Count ? ModKey(focused) : focused == shown.Count ? DeselectKey : CloseKey;
            FocusTargets.ModSelect(p, rows, ModKey, DeselectKey, deselectRect, CloseKey, closeRect)
                .Paint(p, focusKey, Visibility.Visible, pointer);

            // The open list goes over everything else, below the Rhythm Judge row's control or above it when there is no room below.
            var list = default(DropdownGeometry);
            if (listOpen && rhythmJudgeAnchor.Width > 0f)
            {
                // Past the panel's top edge if need be: the list has no wheel, so the mouse can only reach what is shown.
                list = DropdownListGeometry(p, rhythmJudgeAnchor, RhythmJudgeLevelCount, listHighlight, 0, 24f, height - 24f);
                DrawDropdownList(p, list, SettingsLabels.RhythmJudgeOptions, RhythmJudgeLevelNow - RhythmJudgeRules.MinLevel, listHighlight);
            }

            SmallestTextSize = UiPainter.SmallestTextSize;
            drawn = new DrawnFrame(rows, deselectRect, closeRect, panel) { OdField = odField, DropdownList = list };
        }

        // The closed dropdown of the Rhythm Judge row, at the right edge of the row's controls.
        private static RectangleF RhythmJudgeAnchor(RectangleF rect, float controlRight) =>
            new(controlRight - DropdownWidth, rect.Y + rect.Height / 2f - 21f, DropdownWidth, 42f);

        /// <summary>
        /// The key hints under the mods: while the OD override's number field is typed in, the number-field hints the settings show for
        /// any field; otherwise the menu's own, with "→ Edit OD" added while the focus is on the OD override row and the mod is on,
        /// and "←→ Change level" while it is on the Rhythm Judge row. While the Rhythm Judge list is open: the hints of any open dropdown.
        /// </summary>
        public static IReadOnlyList<(string Key, string Label)> HintsFor(bool editingNumber, bool onActiveOdRow, bool onRhythmJudgeRow = false, bool listOpen = false)
        {
            if (listOpen) return DropdownHints;
            if (editingNumber) return NumberEditing.Hints;
            var hints = new List<(string, string)> { ("Esc", Texts.Common.CloseView()), ("↑↓", Texts.Mods.MoveBetweenRows()), ("Enter", Texts.Mods.SwitchMod()) };
            if (onActiveOdRow) hints.Add(("→", Texts.Mods.TypeDifficultyValue()));
            if (onRhythmJudgeRow) hints.Add(("←→", Texts.Common.ChangeLevel()));
            return hints;
        }

        private const string DeselectKey = "deselect-all";
        private const string CloseKey = "close";

        private static string ModKey(int index) => $"mod:{index}";

        private static float ButtonWidth(UiPainter p, string text) => p.Measure(text, 16f, FontFace.Text, FontWeight.Medium) + 40f;

        /// <summary>What the OD override row draws beside its switch: the value as text, and the typing and remark of its number field.</summary>
        private sealed record NumberDraw(string Value, NumberView View);

        /// <summary>
        /// One mod: a wash while it is on, the chip, the name over its description, and the switch. The OD override row also has
        /// its number field left of the switch while it is on, and the field's remark left of that; returns the field's bounds,
        /// or null for any other row. The Rhythm Judge row, given its level name, has a closed dropdown in place of the switch.
        /// </summary>
        private static RectangleF? DrawRow(UiPainter p, Mod mod, string chip, RectangleF rect, float textX, float controlRight, bool selected, NumberDraw? number,
            string? levelName, bool listOpen)
        {
            var c = p.Skin.Colours;
            float cy = rect.Y + rect.Height / 2f;

            if (selected) p.Fill(new RectangleF(rect.X, rect.Y + 3f, rect.Width, rect.Height - 6f), c.Accent.MultiplyAlpha(0.06f), 10f);

            p.Chip(chip, textX, cy - ChipHeight / 2f, ChipHeight, selected ? c.OnAccent : c.Text, selected ? c.Accent : c.Raised);

            float nameX = textX + ChipColumn;
            float textTop = rect.Y + (rect.Height - 46f) / 2f;
            string name = mod.Id == RhythmJudgeId ? Texts.Settings.JudgingStrictness() : ModWords.NameOf(mod.Id);
            p.Text(name, nameX, textTop, 18f, c.Text, FontFace.Text, FontWeight.SemiBold);

            RectangleF? field = null;
            float descriptionRoom = controlRight - 52f - 70f - nameX;
            if (levelName != null) descriptionRoom = controlRight - DropdownWidth - DescriptionGap - nameX;
            if (number != null)
            {
                var fieldRect = NumberFieldRect(controlRight - ToggleSpan - FieldGap, cy);
                var edit = number.View.Row == OdLabel ? number.View.Edit : null;
                DrawNumberField(p, fieldRect, number.Value, edit);
                field = fieldRect;
                float descriptionRight = fieldRect.X;
                if (number.View.Notes.TryGetValue(OdLabel, out var note))
                {
                    float noteWidth = p.Measure(note.Text, 14f, FontFace.Text, FontWeight.SemiBold) + 26f * 0.9f;
                    DrawFieldNote(p, fieldRect.X - NoteGap, cy - 13f, note.Text);
                    descriptionRight = fieldRect.X - NoteGap - noteWidth;
                }
                descriptionRoom = descriptionRight - DescriptionGap - nameX;
            }
            string description = mod.Id == RhythmJudgeId ? SettingsCatalog.RhythmJudgeDescription : ModWords.DescriptionOf(mod.Id);
            p.Text(p.Fit(description, descriptionRoom, 15f), nameX, textTop + 25f, 15f, c.Muted);

            if (levelName != null) DrawDropdown(p, RhythmJudgeAnchor(rect, controlRight), levelName, open: listOpen);
            else DrawToggle(p, controlRight, cy, selected);
            return field;
        }
    }
}
