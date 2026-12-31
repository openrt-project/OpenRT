using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Numerics;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using OpenRT.UI.Preview;
using Veldrid;
using static OpenRT.UI.Kit.KitControls;

namespace OpenRT.UI.Screens
{
    /// <summary>The controls of the settings screen that the keyboard focus moves between, in Tab order.</summary>
    public enum SettingsFocus
    {
        Search,

        /// <summary>The rail of sections; Up and Down move over its tabs and Enter opens the focused one.</summary>
        Sections,

        /// <summary>The button under the sections that chooses which game mode's settings are listed; skipped without one.</summary>
        ModeFilter,

        /// <summary>The rows of the shown section (or of the search results); Up and Down move over them.</summary>
        Rows,

        /// <summary>The button back to the settings panel; skipped while the page has none.</summary>
        Panel,
        Back
    }

    /// <summary>
    /// The full settings page, drawn with the UI kit on a 1920x1080 canvas: the list of sections and the flat rows the
    /// settings panel has, with a search box, dropdowns that open as a list over the rows, and the result of a Rhythm Typer
    /// settings import. Opened over song select it has the menu rail beside it and a button back to the panel. The game
    /// forwards input in window terms already mapped to the canvas; drawing returns the hit regions the next input is
    /// resolved against, as the song select does.
    /// <para>
    /// Input arrives on the update thread and drawing happens on the draw thread: the state is read once per frame under a
    /// lock and drawn without it.
    /// </para>
    /// </summary>
    public sealed class SettingsScreen
    {
        public const float CanvasWidth = 1920f, CanvasHeight = 1080f;

        /// <summary>How wide the title, search and rows are beside the section list.</summary>
        public const float ContentWidth = 900f;

        /// <summary>How wide the page is, its sections and its rows, on the 1920 unit canvas.</summary>
        public const float PageWidth = SettingsSheet.SectionListWidth + ContentWidth;

        private const float ShadowWidth = 26f;
        private const float ShadowOpacity = 0.20f;

        private const int MaxQueryLength = 100;
        private const float WheelNotchPixels = 90f;

        // The controls in the order of the screen: the search box, the sections and the mode button under them, the rows, then the two buttons.
        private static readonly SettingsFocus[] FocusOrder =
            { SettingsFocus.Search, SettingsFocus.Sections, SettingsFocus.ModeFilter, SettingsFocus.Rows, SettingsFocus.Panel, SettingsFocus.Back };

        private const string SearchKey = "@search";
        private const string BackKey = "@back";
        private const string PanelKey = "@panel";
        private const string ModeFilterKey = "@mode";

        private static string SectionKey(int index) => $"@section:{index}";

        /// <summary>What a drawn frame offered to click; input is resolved against it, not against the state that changed since.</summary>
        private sealed record DrawnFrame(IReadOnlyList<RowHit> Hits, IReadOnlyList<SettingRow?> Rows, IReadOnlyList<RectangleF> Tabs, RectangleF Back, RectangleF Search, RectangleF List)
        {
            public static DrawnFrame Empty { get; } = new(Array.Empty<RowHit>(), Array.Empty<SettingRow?>(), Array.Empty<RectangleF>(), default, default, default);

            public RectangleF ModeFilterButton { get; init; }

            public RectangleF PanelButton { get; init; }
        }

        private sealed record State(
            int Section, string? Focus, string Query, string? OpenDropdown, int Highlight, int DropdownFirst, float Scroll, bool EnsureFocusVisible, ImportSummaryView? Import, bool FocusNearTop,
            SettingsFocus Zone, int RailFocus, Vector2? Hover, bool Dragging, NumberView Numbers, bool CapturingKey, ColourPickerSnapshot? Picker, int ScrollGeneration,
            IReadOnlyList<SettingsSection> Sections, SettingsMatcher Matcher, SettingsMatcher? OtherModeMatcher, int Total, GameMode? ModeFilter, bool BesideSongSelect);

        private readonly SettingsEnvironment environment;
        private readonly bool hasModeFilter;
        private readonly Action close;
        private readonly Action<string, bool>? openPanel;
        private readonly object sync = new();
        private readonly TextWrapCache wrap = new();
        // Whether the page lies over song select, beside the menu rail and with the panel to go back to.
        private bool besideSongSelect;
        private readonly NotificationOverlay? toasts;
        private readonly ColourPickerSession colours;

        private GameMode? modeFilter;
        private KeymodeKey selectedKeymode;
        private IReadOnlyList<SettingsSection> sections = Array.Empty<SettingsSection>();
        private SettingsMatcher matcher = null!;
        private SettingsMatcher? otherModeMatcher;
        private int total;

        private int sectionIndex;
        private string? focus;
        private SettingsFocus zone = SettingsFocus.Rows;
        // The tab the focus is on while it is in the rail; it follows the shown section until the arrow keys move it.
        private int railFocus;
        private readonly DragScroller listDrag = new();
        private readonly NumberEditing numbers = new();
        // The most the list can scroll, from the last frame (the rows are only measured while drawing).
        private float maxScroll;
        private long lastDrawTicks;
        // A Space key that pressed a control: the character it types follows as text and is not search text.
        private bool spaceActivated;
        // The pointer on the canvas, or null before it has moved; drawn as a hover wash.
        private Vector2? hover;
        private string query = "";
        private string? openDropdown;
        private int highlight = -1;
        private int dropdownFirst;
        private float scroll;
        private bool ensureFocusVisible;
        private bool focusNearTop;
        private int scrollGeneration;
        private ImportSummaryView? import;
        private (SettingRow Row, int Part, RectangleF Track)? dragging;
        private Vector2 lastPointer = new(float.NaN, float.NaN);
        private volatile DrawnFrame drawn = DrawnFrame.Empty;

        /// <param name="close">Called when the player leaves the screen (Close, or Esc with nothing left to close).</param>
        /// <param name="openPanel">
        /// Called when the player goes back to the settings panel: with the search text (empty when not searching), and whether
        /// the Space key asked. The callback closes the page; the shown section is in <see cref="Place"/>. Without it the page
        /// has no button for the panel.
        /// </param>
        public SettingsScreen(SettingsEnvironment environment, Action close, Action<string, bool>? openPanel = null)
        {
            this.openPanel = openPanel;
            this.environment = environment;
            hasModeFilter = environment.Vsrg != null;
            this.close = close;
            toasts = environment.Toasts;
            colours = new ColourPickerSession(sync, environment.Skins.ColourPickerMode, toasts, settle: CommitNumbers);
            // A hex typed in place and kept posts the same undo toast as a picker session does.
            numbers.ColourKept = (row, before, after) => colours.PostValueChange(ColourTarget.Of(row)!, before, after);
            modeFilter = hasModeFilter ? (environment.ActiveMode?.Invoke() ?? GameMode.Typing) : GameMode.Typing;
            selectedKeymode = environment.ActiveKeymode?.Invoke() is { Mode: GameMode.Vsrg, IsValid: true } active
                ? active
                : KeymodeKey.Vsrg(4);
            RebuildCatalogLocked();
            focus = sections.Count > 0 ? sections[0].Rows.FirstOrDefault()?.Label : null;
            // The "Your own color" row is listed only while that is the accent choice.
            if (environment.AccentSkin != null) environment.Skins.Accent.Source.ValueChanged += _ => RefreshCatalog();
            // So is the color of a long note held again.
            if (environment.Vsrg != null) environment.Skins.ManiaHeldAgain.ValueChanged += _ => RefreshCatalog();
        }

        /// <summary>
        /// Whether the page is open over song select: it then has the menu rail beside it and the button back to the panel.
        /// The game sets it when it opens the page.
        /// </summary>
        public bool BesideSongSelect
        {
            get
            {
                lock (sync) return besideSongSelect;
            }
            set
            {
                lock (sync)
                {
                    besideSongSelect = value;
                    if (!value && zone == SettingsFocus.Panel) zone = SettingsFocus.Rows;
                }
            }
        }

        private bool HasPanelButton => besideSongSelect && openPanel != null;

        // The focus order without the buttons the page is not showing.
        private IReadOnlyList<SettingsFocus> FocusStops() => FocusOrder
            .Where(stop => (stop != SettingsFocus.Panel || HasPanelButton) && (stop != SettingsFocus.ModeFilter || hasModeFilter))
            .ToList();

        /// <summary>Current mode filter (Typing, VSRG, or null for All modes).</summary>
        public GameMode? ModeFilter
        {
            get
            {
                lock (sync) return modeFilter;
            }
        }

        /// <summary>Current VSRG keymode selected for per-keymode overrides and lane keybinds.</summary>
        public KeymodeKey SelectedKeymode
        {
            get
            {
                lock (sync) return selectedKeymode;
            }
        }

        /// <summary>Changes which gameplay mode's settings are shown (<c>null</c> shows all modes).</summary>
        public void SetModeFilter(GameMode? mode)
        {
            lock (sync)
            {
                if (!hasModeFilter) return;
                if (modeFilter == mode) return;
                numbers.Commit();
                WaitingRow()?.Cancel();
                openDropdown = null;
                modeFilter = mode;
                SettingsSectionId? shownId = sectionIndex >= 0 && sectionIndex < sections.Count ? sections[sectionIndex].Id : null;
                RebuildCatalogLocked(preferSection: shownId, preferFocus: focus);
                scroll = 0f;
                scrollGeneration++;
            }
        }

        /// <summary>Cycles the mode filter through Typing, VSRG, and All modes.</summary>
        public void CycleModeFilter()
        {
            lock (sync) CycleModeFilterLocked();
        }

        private void CycleModeFilterLocked()
        {
            if (!hasModeFilter) return;
            MenuClick.Ask();
            GameMode? next = modeFilter switch
            {
                GameMode.Typing => GameMode.Vsrg,
                GameMode.Vsrg => null,
                _ => GameMode.Typing
            };
            numbers.Commit();
            WaitingRow()?.Cancel();
            openDropdown = null;
            modeFilter = next;
            SettingsSectionId? shownId = sectionIndex >= 0 && sectionIndex < sections.Count ? sections[sectionIndex].Id : null;
            RebuildCatalogLocked(preferSection: shownId, preferFocus: focus);
            scroll = 0f;
            scrollGeneration++;
        }

        /// <summary>Switches the VSRG keymode used by the Per-keymode overrides and Keybinds sections.</summary>
        public void SelectKeymode(KeymodeKey keymode)
        {
            if (keymode.Mode != GameMode.Vsrg || !keymode.IsValid) return;
            lock (sync) OnKeymodeSelectedLocked(keymode);
        }

        /// <summary>Rebuilds the catalog from the environment (for example after adding or removing a song folder).</summary>
        public void RefreshCatalog()
        {
            lock (sync)
            {
                SettingsSectionId? shownId = sectionIndex >= 0 && sectionIndex < sections.Count ? sections[sectionIndex].Id : null;
                RebuildCatalogLocked(preferSection: shownId, preferFocus: focus);
                scrollGeneration++;
            }
        }

        private void OnKeymodeSelectedLocked(KeymodeKey next)
        {
            if (selectedKeymode == next) return;
            numbers.Commit();
            WaitingRow()?.Cancel();
            openDropdown = null;
            selectedKeymode = next;
            SettingsSectionId? shownId = sectionIndex >= 0 && sectionIndex < sections.Count ? sections[sectionIndex].Id : null;
            RebuildCatalogLocked(preferSection: shownId, preferFocus: focus);
            scrollGeneration++;
        }

        private void RebuildCatalogLocked(SettingsSectionId? preferSection = null, string? preferFocus = null)
        {
            GameMode? filter = hasModeFilter ? modeFilter : null;
            sections = SettingsCatalog.Build(environment, filter, selectedKeymode, km =>
            {
                lock (sync) OnKeymodeSelectedLocked(km);
            });
            matcher = new SettingsMatcher(sections);
            otherModeMatcher = BuildOtherModeMatcher(filter);
            total = sections.Sum(s => s.Rows.Count());

            // A focus resting on the shown section stays with it when the list of sections changes under it.
            bool followsShown = railFocus == sectionIndex;

            int nextSection = preferSection != null ? sections.ToList().FindIndex(s => s.Id == preferSection) : -1;
            sectionIndex = nextSection >= 0 ? nextSection : Math.Clamp(sectionIndex, 0, Math.Max(0, sections.Count - 1));
            railFocus = followsShown ? sectionIndex : Math.Clamp(railFocus, 0, Math.Max(0, sections.Count - 1));
            focus = preferFocus;
            EnsureFocusIn(NavigableRows());
            // With the chosen row gone, the scroll position that belonged to it means nothing: the list starts at its top.
            if (preferFocus != null && focus != preferFocus) scroll = 0f;
        }

        private SettingsMatcher? BuildOtherModeMatcher(GameMode? activeFilter)
        {
            if (!hasModeFilter || activeFilter is not GameMode current) return null;
            SettingModeScope hiddenScope = current == GameMode.Typing ? SettingModeScope.Vsrg : SettingModeScope.Typing;
            var all = SettingsCatalog.Build(environment, modeFilter: null, selectedKeymode);
            var hiddenOnly = new List<SettingsSection>();
            foreach (var section in all)
            {
                var rows = section.Entries.Where(e => e is SettingRow && (section.Scope == hiddenScope || e.Scope == hiddenScope)).ToList();
                if (rows.Count > 0)
                    hiddenOnly.Add(section with { Entries = rows });
            }
            return hiddenOnly.Count > 0 ? new SettingsMatcher(hiddenOnly) : null;
        }

        /// <summary>The smallest text the last frame drew, for the readability check of visual snapshots.</summary>
        public float SmallestTextSize { get; private set; } = float.MaxValue;

        /// <summary>The text typed into the search box.</summary>
        public string Query
        {
            get
            {
                lock (sync) return query;
            }
        }

        /// <summary>The section names in rail order.</summary>
        public IReadOnlyList<string> SectionNames
        {
            get
            {
                lock (sync) return sections.Select(s => s.Name).ToList();
            }
        }

        /// <summary>Whether the focus ring is drawn; the game shares one instance between its screens.</summary>
        public FocusVisibility Visibility { get; set; } = new();

        /// <summary>The control the keyboard focus is on.</summary>
        public SettingsFocus FocusedControl
        {
            get
            {
                lock (sync) return zone;
            }
        }

        /// <summary>Whether a number, colour or text field is being typed in (Esc then cancels or reverts it instead of leaving the screen).</summary>
        public bool IsEditingNumber
        {
            get
            {
                lock (sync) return numbers.IsActive;
            }
        }

        /// <summary>Whether a colour field is being typed in.</summary>
        public bool IsEditingColour
        {
            get
            {
                lock (sync) return numbers.IsColourActive;
            }
        }

        /// <summary>Whether a single-line text field is being typed in.</summary>
        public bool IsEditingText
        {
            get
            {
                lock (sync) return numbers.IsEditingText;
            }
        }

        /// <summary>The draft of the single-line text field being typed in, or null when none is.</summary>
        public string? TextDraft
        {
            get
            {
                lock (sync) return numbers.TextView?.Draft;
            }
        }

        /// <summary>The text of the colour field being typed in, or null when none is.</summary>
        public string? ColourDraft
        {
            get
            {
                lock (sync) return numbers.View.Hex;
            }
        }

        /// <summary>The text of the number field being typed in, or null when none is.</summary>
        public string? NumberDraft
        {
            get
            {
                lock (sync) return numbers.View.Edit?.Draft;
            }
        }

        /// <summary>The remark under the number field of row <paramref name="label"/> after its last commit, or null.</summary>
        public string? NumberNote(string label)
        {
            lock (sync) return numbers.View.Notes.TryGetValue(label, out var note) ? note.Text : null;
        }

        /// <summary>
        /// Ends the field being typed in, a number or a colour, as when focus leaves it: a number changes the setting and a
        /// remark may show; a complete colour stays and an incomplete one goes back to its old value. Nothing happens when no
        /// field is edited.
        /// </summary>
        public void CommitNumberEdit()
        {
            lock (sync)
            {
                CommitNumbers();
                colours.Keep();
            }
        }

        private void CommitNumbers()
        {
            if (!numbers.IsActive) return;
            numbers.Commit();
            scrollGeneration++;
        }

        private void ClearNote(string label)
        {
            if (!numbers.View.Notes.ContainsKey(label)) return;
            numbers.ClearNote(label);
            scrollGeneration++;
        }

        /// <summary>
        /// Focuses the row named <paramref name="label"/> and starts typing in its number field <paramref name="part"/>, as
        /// pressing Enter on it does (for automation such as visual snapshots). Returns false when the row has no such field or is off.
        /// </summary>
        public bool EditNumber(string label, int part = 0)
        {
            lock (sync)
            {
                if (FindRow(label) is not { } row) return false;
                if (!numbers.Begin(row, part)) return false;
                focus = label;
                zone = SettingsFocus.Rows;
                ensureFocusVisible = true;
                scrollGeneration++;
                return true;
            }
        }

        /// <summary>
        /// Focuses the row named <paramref name="label"/> and starts typing in its colour field in place, as a click on the hex
        /// text does (for automation such as visual snapshots). Returns false when the row is no colour row or is off.
        /// </summary>
        public bool EditColour(string label)
        {
            lock (sync)
            {
                if (FindRow(label) is not ColourFieldRow row || !numbers.BeginColour(row)) return false;
                focus = label;
                zone = SettingsFocus.Rows;
                ensureFocusVisible = true;
                scrollGeneration++;
                return true;
            }
        }

        /// <summary>
        /// Focuses the row named <paramref name="label"/> and starts typing in its single-line text field, as pressing Enter or
        /// clicking the field does. Returns false when the row is not a text field or is disabled.
        /// </summary>
        public bool EditText(string label)
        {
            lock (sync)
            {
                if (FindRow(label) is not TextFieldRow row || !numbers.OpenText(row)) return false;
                focus = label;
                zone = SettingsFocus.Rows;
                ensureFocusVisible = true;
                scrollGeneration++;
                return true;
            }
        }

        /// <summary>
        /// Focuses the row named <paramref name="label"/> and opens its colour picker, as a click on its swatch does, or with the
        /// hex field typed in when <paramref name="editHex"/>, as Enter does (for automation such as visual snapshots). Returns
        /// false when the row is no colour row or is off.
        /// </summary>
        public bool OpenColourPicker(string label, bool editHex = false)
        {
            lock (sync)
            {
                if (FindRow(label) is not ColourFieldRow { Enabled: true } row) return false;
                focus = label;
                zone = SettingsFocus.Rows;
                ensureFocusVisible = true;
                scrollGeneration++;
                OpenPicker(row, editHex);
                return true;
            }
        }

        /// <summary>Whether a colour picker is open over the rows (update thread).</summary>
        public bool HasColourPicker
        {
            get
            {
                lock (sync) return colours.IsOpen;
            }
        }

        /// <summary>What the open colour picker shows now (its place on the canvas, colour, mode, focus and hex text), or null when none is open.</summary>
        public ColourPickerSnapshot? ColourPickerLook
        {
            get
            {
                lock (sync) return colours.Snapshot;
            }
        }

        /// <summary>
        /// Whether <paramref name="canvasPoint"/> is over the open colour picker's panel or its mode list. A press outside is the
        /// player leaving the picker, which the input stack's light dismiss acts on.
        /// </summary>
        public bool ColourPickerContains(Vector2 canvasPoint)
        {
            lock (sync) return colours.Contains(canvasPoint);
        }

        /// <summary>Ends the open colour picker keeping its colour, as a press outside it does; nothing happens when none is open.</summary>
        public void CloseColourPicker()
        {
            lock (sync) colours.Keep();
        }

        /// <summary>
        /// Shows the colour that pointer moves left pending in the open colour picker. The game calls it once per update, so a drag
        /// that the window reports as many moves between two updates changes the setting once; nothing happens when none is pending.
        /// </summary>
        public void ApplyPendingColour()
        {
            lock (sync) colours.ApplyPending();
        }

        // Opens the picker for the colour row, on the control the last frame drew for it. A field being typed in keeps its text first.
        private void OpenPicker(ColourFieldRow row, bool editHex)
        {
            CommitNumbers();
            var frame = drawn;
            colours.Open(ColourTarget.Of(row)!, ColourPickerSession.AnchorOf(frame.Hits, frame.Rows, row), editHex);
        }

        /// <summary>The label of the row the focus is on while it is in the rows (and the row it returns to), or null when there is none.</summary>
        public string? FocusedRow
        {
            get
            {
                lock (sync) return focus;
            }
        }

        /// <summary>The name of the section the focus is on while it is in the rail.</summary>
        public string FocusedSection
        {
            get
            {
                lock (sync) return sections[railFocus].Name;
            }
        }

        /// <summary>The name of the section the rows are shown for.</summary>
        public string ShownSection
        {
            get
            {
                lock (sync) return sections[sectionIndex].Name;
            }
        }

        /// <summary>Which section the rows are shown for, whatever words name it.</summary>
        internal SettingsSectionId ShownSectionId
        {
            get
            {
                lock (sync) return sections[sectionIndex].Id;
            }
        }

        /// <summary>Forgets the pointer's position, as when another screen was over this one and the pointer moved there.</summary>
        public void ClearHover()
        {
            lock (sync)
            {
                hover = null;
                colours.ClearHover();
            }
        }

        /// <summary>Drops a press or a drag held on the screen, as when the window loses focus and the button's release will never arrive.</summary>
        public void CancelPointer()
        {
            lock (sync)
            {
                listDrag.Cancel();
                dragging = null;
                colours.CancelPointer();
            }
        }

        /// <summary>How far the rows are scrolled up, in canvas units.</summary>
        public float ScrollPosition
        {
            get
            {
                lock (sync) return scroll;
            }
        }

        // ---------------------------------------------------------------- state changes

        /// <summary>
        /// Shows the screen fresh: the search, any open dropdown and the last import result are cleared and the focus returns to
        /// the rows. The section, the chosen row and the scroll position stay as they were left, unless they belonged to search
        /// results or to another mode's rows.
        /// </summary>
        public void Open()
        {
            lock (sync)
            {
                numbers.Commit();
                numbers.ClearNotes();
                colours.Keep();
                WaitingRow()?.Cancel();
                bool searched = query.Length > 0;
                var shownMode = modeFilter;
                var shownKeymode = selectedKeymode;
                query = "";
                openDropdown = null;
                dragging = null;
                listDrag.Cancel();
                // The pointer's position from before the screen opened would wash whatever is under it until the pointer moves.
                hover = null;
                import = null;
                if (hasModeFilter)
                {
                    modeFilter = environment.ActiveMode?.Invoke() ?? GameMode.Typing;
                    if (environment.ActiveKeymode?.Invoke() is { Mode: GameMode.Vsrg, IsValid: true } active)
                        selectedKeymode = active;
                }
                SettingsSectionId? shownId = sectionIndex >= 0 && sectionIndex < sections.Count ? sections[sectionIndex].Id : null;
                RebuildCatalogLocked(preferSection: shownId, preferFocus: focus);
                bool moved = searched || modeFilter != shownMode;
                if (moved) scroll = 0f;
                // Another key mode has another number of lane rows, which can push the chosen row out of view.
                ensureFocusVisible = moved || selectedKeymode != shownKeymode;
                focusNearTop = false;
                scrollGeneration++;
                zone = SettingsFocus.Rows;
                railFocus = sectionIndex;
                EnsureFocusIn(NavigableRows());
            }
        }

        /// <summary>Where the player is in the settings, for the panel to take over.</summary>
        public SettingsPlace Place
        {
            get
            {
                lock (sync) return new SettingsPlace(sections[sectionIndex].Id, query, focus, scroll, modeFilter, selectedKeymode);
            }
        }

        /// <summary>Goes to a place the panel was left at; a section this list does not have changes nothing.</summary>
        public void Resume(SettingsPlace place)
        {
            lock (sync)
            {
                // The rows are those of this mode and key mode; Open sees a change from them when the game plays another.
                SetModeFilter(place.ModeFilter);
                SelectKeymode(place.Keymode);
                int index = sections.ToList().FindIndex(s => s.Id == place.Section);
                if (index < 0) return;
                GoToSection(index);
                if (place.Query.Length > 0)
                {
                    query = place.Query;
                    QueryChanged();
                }
                if (NavigableRows().Any(r => r.Label == place.Row)) focus = place.Row;
                scroll = place.Scroll;
                scrollGeneration++;
            }
        }

        /// <summary>Goes to the section named <paramref name="name"/> and clears the search; an unknown name leaves the section as it is.</summary>
        public void SelectSection(string name)
        {
            lock (sync)
            {
                int index = sections.ToList().FindIndex(s => s.Name == name);
                if (index >= 0) GoToSection(index);
            }
        }

        /// <summary>Goes to <paramref name="section"/> and clears the search; a section that is not listed leaves the screen as it is.</summary>
        internal void SelectSection(SettingsSectionId section)
        {
            lock (sync)
            {
                int index = sections.ToList().FindIndex(s => s.Id == section);
                if (index >= 0) GoToSection(index);
            }
        }

        /// <summary>
        /// Treats the next typed space as the one that pressed a control, so it is no search text. For a caller that opened the
        /// screen with a Space key press, whose space character arrives here after the screen is open.
        /// </summary>
        public void IgnoreNextSpace()
        {
            lock (sync) spaceActivated = true;
        }

        /// <summary>Types <paramref name="text"/> into the search box, replacing what was there.</summary>
        public void SetQuery(string text)
        {
            lock (sync)
            {
                query = text.Length > MaxQueryLength ? text[..MaxQueryLength] : text;
                QueryChanged();
            }
        }

        /// <summary>
        /// Focuses the row named <paramref name="label"/> and opens its dropdown with option <paramref name="highlighted"/>
        /// highlighted, scrolled to two rows below the top of the list so the dropdown's list opens under it (for automation
        /// such as visual snapshots; the player's own opening leaves the scroll position alone).
        /// </summary>
        public void OpenDropdown(string label, int highlighted)
        {
            lock (sync)
            {
                if (FindRow(label) is not DropdownRow row) return;
                focus = label;
                openDropdown = label;
                highlight = highlighted;
                dropdownFirst = 0;
                ensureFocusVisible = true;
                focusNearTop = true;
                scrollGeneration++;
            }
        }

        /// <summary>Shows the result of reading a settings file in the Import section, which is selected.</summary>
        public void ShowImportResult(ImportSummaryView result)
        {
            lock (sync)
            {
                import = result;
                int index = sections.ToList().FindIndex(s => s.Id == SettingsSectionId.BringOver);
                if (index >= 0) GoToSection(index);
            }
        }

        private void GoToSection(int index)
        {
            MenuClick.AskIf(index != sectionIndex || query.Length > 0);
            numbers.Commit();
            numbers.ClearNotes();
            sectionIndex = index;
            railFocus = index;
            query = "";
            openDropdown = null;
            dragging = null;
            listDrag.Cancel();
            scroll = 0f;
            focus = sections[index].Rows.FirstOrDefault()?.Label;
            ensureFocusVisible = false;
            focusNearTop = false;
            scrollGeneration++;
        }

        private void QueryChanged()
        {
            numbers.Commit();
            openDropdown = null;
            dragging = null;
            listDrag.Cancel();
            scroll = 0f;
            ensureFocusVisible = false;
            focusNearTop = false;
            scrollGeneration++;
            focus = NavigableRows().FirstOrDefault()?.Label;
        }

        private SettingRow? FindRow(string label) => sections.SelectMany(s => s.Rows).FirstOrDefault(r => r.Label == label);

        /// <summary>The rows the arrow keys move over: the search's matches in section order, or the shown section's rows.</summary>
        private List<SettingRow> NavigableRows()
        {
            string text = SettingsSearch.Normalize(query);
            if (text.Length == 0) return sections[sectionIndex].Rows.ToList();
            return MatchesOf(text).SelectMany(rows => rows).ToList();
        }

        /// <summary>For each section, the rows that match <paramref name="text"/> (a normalized, non-empty query).</summary>
        private IReadOnlyList<IReadOnlyList<SettingRow>> MatchesOf(string text) => matcher.PerSection(text);

        /// <summary>Every setting with the section it is in, in screen order.</summary>
        public IReadOnlyList<SettingInfo> Settings
        {
            get
            {
                lock (sync) return sections.SelectMany(s => s.Rows.Select(r => SettingInfo.Of(s.Name, r))).ToList();
            }
        }

        /// <summary>Number of hidden cross-mode settings matching the current search query, or 0 when not filtering or not searching.</summary>
        public int OtherModeMatchCount
        {
            get
            {
                lock (sync)
                {
                    string text = SettingsSearch.Normalize(query);
                    if (text.Length == 0 || otherModeMatcher == null) return 0;
                    return otherModeMatcher.PerSection(text).Sum(g => g.Count);
                }
            }
        }

        /// <summary>The search result summary line (including any cross-mode hint), or null when not searching.</summary>
        public string? ResultSummary
        {
            get
            {
                lock (sync)
                {
                    string text = SettingsSearch.Normalize(query);
                    if (text.Length == 0) return null;
                    var matches = matcher.PerSection(text);
                    int matchTotal = matches.Sum(g => g.Count);
                    int matchSections = matches.Count(g => g.Count > 0);
                    int otherMatches = otherModeMatcher?.PerSection(text).Sum(g => g.Count) ?? 0;
                    string otherModeName = SettingsLabels.ModeShortName(modeFilter == GameMode.Vsrg ? GameMode.Typing : GameMode.Vsrg);
                    return SettingsSearch.SummaryWithOtherMode(text, matchTotal, matchSections, otherMatches, otherModeName);
                }
            }
        }

        private void EnsureFocusIn(List<SettingRow> rows)
        {
            if (focus == null || rows.All(r => r.Label != focus)) focus = rows.FirstOrDefault()?.Label;
        }

        // ---------------------------------------------------------------- input

        /// <summary>Whether a dropdown's list is open over the rows (update thread).</summary>
        public bool HasOpenDropdown
        {
            get
            {
                lock (sync) return openDropdown != null;
            }
        }

        /// <summary>Closes the open dropdown without choosing an option; nothing happens when none is open.</summary>
        public void CloseDropdown()
        {
            lock (sync) openDropdown = null;
        }

        // ---------------------------------------------------------------- key bindings

        private KeyBindingRow? WaitingRow() => sections.SelectMany(s => s.Rows).OfType<KeyBindingRow>().FirstOrDefault(r => r.IsWaiting);

        /// <summary>Whether a key-binding row waits for the key to bind; the key-capture input layer takes the keyboard while it does.</summary>
        public bool IsCapturingKey
        {
            get
            {
                lock (sync) return WaitingRow() != null;
            }
        }

        /// <summary>
        /// A key pressed while a key-binding row waits: it is bound, clears the binding (Backspace, Delete) or cancels the wait (Esc),
        /// and a key a play uses leaves the row waiting with a remark. Nothing happens when no row waits. Returns whether the key was
        /// bound, in which case the character it types is not search text.
        /// </summary>
        public bool HandleCapturedKey(Key key)
        {
            lock (sync)
            {
                spaceActivated = false;
                if (WaitingRow() is not { } waiting) return false;
                var result = waiting.Offer(key);
                scrollGeneration++;
                return result == KeyCaptureResult.Bound;
            }
        }

        /// <summary>Stops the wait of a key-binding row, keeping its binding; nothing happens when none waits.</summary>
        public void CancelKeyCapture()
        {
            lock (sync)
            {
                if (WaitingRow() is { } waiting)
                {
                    waiting.Cancel();
                    scrollGeneration++;
                }
            }
        }

        /// <summary>
        /// Focuses the row named <paramref name="label"/> and makes it wait for a key, as pressing Enter on it does (for automation
        /// such as visual snapshots). Returns false when no key-binding row has that name.
        /// </summary>
        public bool BeginKeyCapture(string label)
        {
            lock (sync)
            {
                if (FindRow(label) is not KeyBindingRow row) return false;
                WaitingRow()?.Cancel();
                focus = label;
                zone = SettingsFocus.Rows;
                ensureFocusVisible = true;
                scrollGeneration++;
                row.Begin();
                return true;
            }
        }

        /// <summary>The remark under dropdown or colour row <paramref name="label"/> about its choice, or null when it shows none.</summary>
        public string? ChoiceNote(string label)
        {
            lock (sync)
            {
                return FindRow(label)?.Display() switch
                {
                    DropdownControl dropdown => dropdown.Note?.Text,
                    ColourControl colour => colour.Note?.Text,
                    _ => null
                };
            }
        }

        /// <summary>The text on the button of key-binding row <paramref name="label"/> ("None", "Press a key…" or a key's name), or null for another row.</summary>
        public string? KeyBindingText(string label)
        {
            lock (sync) return (FindRow(label) as KeyBindingRow)?.ButtonText;
        }

        /// <summary>The remark under key-binding row <paramref name="label"/> after a refused key, or null.</summary>
        public string? KeyBindingNote(string label)
        {
            lock (sync) return (FindRow(label) as KeyBindingRow)?.Note;
        }

        /// <summary>Clears the key of key-binding row <paramref name="label"/>, as a right-click on its button does; false for another row.</summary>
        public bool ClearKeyBinding(string label)
        {
            lock (sync)
            {
                if (FindRow(label) is not KeyBindingRow row) return false;
                row.SecondaryActivate();
                scrollGeneration++;
                return true;
            }
        }

        /// <summary>The right button went down at <paramref name="canvasPoint"/>: a key-binding row's button is cleared; nothing else answers it.</summary>
        public void SecondaryPointerDown(Vector2 canvasPoint)
        {
            lock (sync)
            {
                if (openDropdown != null || colours.IsOpen) return;
                var frame = drawn;
                // As a left press does: a number field keeps its text, and a wait ends unless the press is on the waiting button.
                if (!OnActiveField(frame, canvasPoint)) CommitNumbers();
                CancelKeyCaptureUnlessOnItsButton(frame, canvasPoint);
                foreach (var hit in frame.Hits.Reverse())
                {
                    if (hit.Part != HitPart.Button || !hit.Rect.Contains(canvasPoint)) continue;
                    if (hit.Index < 0 || hit.Index >= frame.Rows.Count || frame.Rows[hit.Index] is not KeyBindingRow row) continue;
                    focus = row.Label;
                    zone = SettingsFocus.Rows;
                    row.SecondaryActivate();
                    scrollGeneration++;
                    return;
                }
            }
        }

        // A press anywhere but on the button of the row that waits for a key is the player changing their mind.
        private void CancelKeyCaptureUnlessOnItsButton(DrawnFrame frame, Vector2 point)
        {
            if (WaitingRow() is not { } waiting) return;
            bool onButton = frame.Hits.Any(h => h.Part == HitPart.Button && h.Rect.Contains(point) && h.Index >= 0 && h.Index < frame.Rows.Count
                                                && ReferenceEquals(frame.Rows[h.Index], waiting));
            if (!onButton)
            {
                MenuClick.Ask();
                waiting.Cancel();
                scrollGeneration++;
            }
        }

        /// <summary>
        /// Whether <paramref name="canvasPoint"/> is over the open dropdown's list or one of its options in the last drawn
        /// frame. A press outside it is the player dismissing the list, which the input stack's light dismiss acts on.
        /// </summary>
        public bool DropdownContains(Vector2 canvasPoint) =>
            drawn.Hits.Any(h => h.Part is HitPart.Option or HitPart.DropdownList && h.Rect.Contains(canvasPoint));

        /// <summary>
        /// Handles a key press (including auto-repeat); returns whether the screen used it. Characters arrive through
        /// <see cref="HandleText"/>.
        /// </summary>
        public bool HandleKey(Key key, ModifierKeys modifiers)
        {
            bool leave = false;
            bool handled = true;
            bool undoToast = false;
            PanelRequest? panel = null;
            lock (sync)
            {
                // An open colour picker is modal for the keyboard.
                if (colours.IsOpen)
                {
                    spaceActivated = false;
                    return colours.HandleKey(key, modifiers);
                }
                spaceActivated = false;
                // A key moves the focus or the rows under a glide; the glide's frames would scroll the focused row out of view again.
                listDrag.StopGlide();
                // A field being typed in takes the keys it uses; a Control chord, or Tab off its last field, commits it first. Any
                // other key leaves it open and is handled as usual below.
                bool wasEditing = numbers.IsActive;
                if (numbers.HandleKey(key, modifiers))
                {
                    if (wasEditing != numbers.IsActive) scrollGeneration++;
                    return true;
                }
                if (wasEditing != numbers.IsActive) scrollGeneration++;
                if (openDropdown != null && FindRow(openDropdown) is DropdownRow open)
                {
                    spaceActivated = key == Key.Space;
                    HandleDropdownKey(key, open);
                    return true;
                }
                openDropdown = null;

                var rows = NavigableRows();
                EnsureFocusIn(rows);
                int at = rows.FindIndex(r => r.Label == focus);
                bool searching = SettingsSearch.IsActive(query);
                bool shift = modifiers.HasFlag(ModifierKeys.Shift);
                var command = FocusNavigator.Classify(key, modifiers);
                switch (command)
                {
                    case FocusCommand.NextStop:
                    case FocusCommand.PreviousStop:
                        zone = FocusNavigator.Next(FocusStops(), zone, command == FocusCommand.PreviousStop ? -1 : 1);
                        // Coming back to the rows shows the focused one, which a scroll may have moved out of view.
                        if (zone == SettingsFocus.Rows)
                        {
                            ensureFocusVisible = true;
                            scrollGeneration++;
                        }
                        break;
                    case FocusCommand.NextSection:
                    case FocusCommand.PreviousSection:
                        int by = command == FocusCommand.PreviousSection ? -1 : 1;
                        if (searching) NextResultGroup(by);
                        else GoToSection(FocusNavigator.Step(sections.Count, sectionIndex, by));
                        break;
                    case FocusCommand.Activate:
                        // A space belongs to the search once it holds text or the search box has the focus, and arrives as text; the
                        // buttons, which have no use for text, are still pressed by it.
                        bool onButton = zone is SettingsFocus.ModeFilter or SettingsFocus.Panel or SettingsFocus.Back;
                        if (key == Key.Space && (zone == SettingsFocus.Search || (query.Length > 0 && !onButton)))
                        {
                            handled = false;
                        }
                        else
                        {
                            spaceActivated = key == Key.Space;
                            if (zone == SettingsFocus.Panel)
                            {
                                MenuClick.Ask();
                                panel = PanelTarget(key == Key.Space);
                            }
                            else leave = ActivateFocused(rows, at, searching);
                        }
                        break;
                    default:
                        switch (key)
                        {
                            case Key.Z when modifiers.HasFlag(ModifierKeys.Control) && !shift:
                                // The page keeps no history: Ctrl+Z takes back a change only while its undo toast shows.
                                undoToast = true;
                                break;
                            case Key.Escape:
                                MenuClick.Ask();
                                if (query.Length > 0)
                                {
                                    query = "";
                                    QueryChanged();
                                }
                                else
                                {
                                    leave = true;
                                }
                                break;
                            case Key.Up:
                            case Key.Down:
                                if (zone == SettingsFocus.Sections)
                                {
                                    railFocus = Math.Clamp(railFocus + (key == Key.Down ? 1 : -1), 0, sections.Count - 1);
                                }
                                else if (rows.Count > 0)
                                {
                                    // An arrow key from the search box or Back goes into the rows, the only control the arrows move inside.
                                    zone = SettingsFocus.Rows;
                                    MoveFocus(rows, key == Key.Down ? Math.Min(rows.Count - 1, at + 1) : Math.Max(0, at - 1));
                                }
                                break;
                            case Key.Left:
                            case Key.Right:
                                if (zone == SettingsFocus.Rows && at >= 0 && rows[at].Enabled)
                                {
                                    ClearNote(rows[at].Label);
                                    rows[at].Step(key == Key.Right ? 1 : -1, shift ? 1 : 0);
                                }
                                break;
                            case Key.BackSpace:
                                if (query.Length > 0)
                                {
                                    query = modifiers.HasFlag(ModifierKeys.Control) ? "" : query[..^1];
                                    QueryChanged();
                                }
                                break;
                            default:
                                handled = false;
                                break;
                        }
                        break;
                }
            }
            // Outside the lock: the toast's undo may belong to the other settings surface and takes that surface's lock.
            if (undoToast) return MenuClick.AskIf(toasts?.InvokeAction() == true);
            if (panel is { } request) openPanel?.Invoke(request.Query, request.BySpace);
            else if (leave) close();
            return handled;
        }

        /// <summary>What the panel opens on beside <see cref="Place"/>: the search text (empty when not searching).</summary>
        private readonly record struct PanelRequest(string Query, bool BySpace);

        /// <summary>The request for the panel. Ends a field being typed in, as leaving the page does.</summary>
        private PanelRequest PanelTarget(bool bySpace)
        {
            CommitNumbers();
            return new PanelRequest(SettingsSearch.Normalize(query), bySpace);
        }

        /// <summary>Enter or Space on the focused control; returns whether the screen is left (Back).</summary>
        private bool ActivateFocused(List<SettingRow> rows, int at, bool searching)
        {
            switch (zone)
            {
                case SettingsFocus.Back:
                    MenuClick.Ask();
                    return true;
                case SettingsFocus.ModeFilter:
                    CycleModeFilterLocked();
                    return false;
                case SettingsFocus.Sections:
                    GoToSection(railFocus);
                    return false;
                default:
                    // The search box has no action of its own: Enter there, as in the rows, goes to the focused result.
                    if (searching) GoToFocusedResult();
                    else if (zone == SettingsFocus.Rows && at >= 0) ActivateRow(rows[at]);
                    return false;
            }
        }

        private void HandleDropdownKey(Key key, DropdownRow row)
        {
            int count = row.Options.Count;
            switch (key)
            {
                case Key.Escape:
                    openDropdown = null;
                    MenuClick.Ask();
                    break;
                case Key.Up:
                    highlight = Math.Max(0, highlight - 1);
                    break;
                case Key.Down:
                    highlight = Math.Min(count - 1, highlight + 1);
                    break;
                case Key.Enter:
                case Key.KeypadEnter:
                case Key.Space:
                    MenuClick.Ask();
                    row.Select(highlight);
                    openDropdown = null;
                    break;
            }
        }

        private void MoveFocus(List<SettingRow> rows, int index)
        {
            focus = rows[index].Label;
            ensureFocusVisible = true;
            scrollGeneration++;
        }

        private void ActivateRow(SettingRow row)
        {
            if (!row.Enabled) return;
            if (row is DropdownRow dropdown)
            {
                openDropdown = row.Label;
                highlight = Math.Max(0, dropdown.Selected);
                dropdownFirst = 0;
                MenuClick.Ask();
                return;
            }
            if (row is ColourFieldRow colour)
            {
                OpenPicker(colour, editHex: true);
                MenuClick.Ask();
                return;
            }
            if (row is TextFieldRow textField)
            {
                numbers.OpenText(textField);
                scrollGeneration++;
                return;
            }
            if (row.NumberCount > 0)
            {
                numbers.Begin(row, 0);
                scrollGeneration++;
                return;
            }
            if (row is KeyBindingRow) scrollGeneration++;
            row.Activate();
        }

        /// <summary>Enter in a search: leaves the search and shows the focused result in its own section.</summary>
        private void GoToFocusedResult()
        {
            if (focus == null) return;
            int index = sections.ToList().FindIndex(s => s.Rows.Any(r => r.Label == focus));
            if (index < 0) return;
            string label = focus;
            GoToSection(index);
            focus = label;
            ensureFocusVisible = true;
            scrollGeneration++;
        }

        /// <summary>Tab in a search: focuses the first result of the next (or previous) section that has results.</summary>
        private void NextResultGroup(int direction)
        {
            string text = SettingsSearch.Normalize(query);
            var matches = MatchesOf(text);
            var withResults = sections
                .Select((s, i) => (Index: i, First: matches[i].FirstOrDefault()))
                .Where(g => g.First != null)
                .ToList();
            if (withResults.Count == 0) return;
            int current = withResults.FindIndex(g => sections[g.Index].Rows.Any(r => r.Label == focus));
            int next = current < 0 ? 0 : (current + direction + withResults.Count) % withResults.Count;
            focus = withResults[next].First!.Label;
            ensureFocusVisible = true;
            scrollGeneration++;
        }

        /// <summary>Appends a typed character to the search box, or to the number, colour or text field being typed in.</summary>
        public void HandleText(char character)
        {
            if (char.IsControl(character)) return;
            lock (sync)
            {
                if (colours.IsOpen)
                {
                    // The space that pressed the row arrives here too, and is no text for the picker.
                    if (character == ' ' && spaceActivated) spaceActivated = false;
                    else colours.HandleText(character);
                    return;
                }
                if (numbers.IsEditingText)
                {
                    // The space that pressed the row arrives here too, and is not text for the field.
                    if (character == ' ' && spaceActivated) spaceActivated = false;
                    else
                    {
                        spaceActivated = false;
                        numbers.InsertText(character);
                    }
                    return;
                }
                if (numbers.IsActive)
                {
                    numbers.Type(character);
                    return;
                }
                if (openDropdown != null || query.Length >= MaxQueryLength) return;
                // The space that pressed a control arrives here too, and is no search text; neither is one that would start a search.
                if (character == ' ' && (spaceActivated || query.Length == 0))
                {
                    spaceActivated = false;
                    return;
                }
                query += character;
                QueryChanged();
            }
        }

        /// <summary>
        /// The pointer moved to <paramref name="canvasPoint"/>: it is the hover, and it continues a slider drag, scrolls the
        /// list while a press on it has become a drag, or highlights the option under it in an open dropdown.
        /// </summary>
        public void PointerMoved(Vector2 canvasPoint, double timestampMs)
        {
            lock (sync)
            {
                hover = canvasPoint;
                // Only a real movement counts: a still pointer must not undo a highlight chosen with the keyboard or wheel.
                if (canvasPoint == lastPointer) return;
                lastPointer = canvasPoint;
                if (colours.IsOpen)
                {
                    colours.PointerMoved(canvasPoint);
                    return;
                }

                if (dragging is { } drag)
                {
                    if (drag.Row is { Enabled: true } row) row.SetFraction(drag.Part, FractionOf(canvasPoint.X, drag.Track));
                    return;
                }
                if (listDrag.IsHeld)
                {
                    float delta = listDrag.Move(canvasPoint, timestampMs);
                    if (delta != 0f)
                    {
                        scroll = Math.Clamp(scroll - delta, 0f, maxScroll);
                        ensureFocusVisible = false;
                        scrollGeneration++;
                    }
                    return;
                }
                if (openDropdown == null) return;
                var frame = drawn;
                foreach (var hit in frame.Hits)
                {
                    if (hit.Part == HitPart.Option && hit.Rect.Contains(canvasPoint)) highlight = hit.Sub;
                }
            }
        }

        /// <summary>
        /// The left button went down at <paramref name="canvasPoint"/>. The buttons, a section, the search box and a slider act at
        /// once; a press anywhere else on the list is held until <see cref="PointerUp"/>, since it may turn into a drag that
        /// scrolls the list instead of pressing the row.
        /// </summary>
        public void PointerDown(Vector2 canvasPoint, double timestampMs)
        {
            bool leave = false;
            PanelRequest? panel = null;
            lock (sync)
            {
                lastPointer = canvasPoint;
                if (colours.IsOpen)
                {
                    colours.PointerDown(canvasPoint);
                    return;
                }
                var frame = drawn;
                // A press anywhere but on the field being typed in keeps its text, whatever the press then does.
                if (!OnActiveField(frame, canvasPoint)) CommitNumbers();
                CancelKeyCaptureUnlessOnItsButton(frame, canvasPoint);
                if (openDropdown != null)
                {
                    if (frame.Hits.LastOrDefault(h => h.Part == HitPart.Option && h.Rect.Contains(canvasPoint)) is { Part: HitPart.Option } option
                        && FindRow(openDropdown) is DropdownRow row)
                    {
                        MenuClick.Ask();
                        row.Select(option.Sub);
                        openDropdown = null;
                    }
                    // A press outside the list never gets here: the input stack closes the list first (see DropdownContains).
                    return;
                }

                if (frame.Back.Contains(canvasPoint))
                {
                    zone = SettingsFocus.Back;
                    leave = true;
                    MenuClick.Ask();
                }
                else if (frame.PanelButton.Contains(canvasPoint))
                {
                    zone = SettingsFocus.Panel;
                    panel = PanelTarget(false);
                    MenuClick.Ask();
                }
                else if (frame.ModeFilterButton.Width > 0f && frame.ModeFilterButton.Contains(canvasPoint))
                {
                    CycleModeFilterLocked();
                }
                else
                {
                    int tab = frame.Tabs.ToList().FindIndex(t => t.Contains(canvasPoint));
                    if (tab >= 0)
                    {
                        // The section opens on its first row, which is where the focus goes.
                        zone = SettingsFocus.Rows;
                        GoToSection(tab);
                    }
                    else if (frame.Search.Contains(canvasPoint))
                    {
                        zone = SettingsFocus.Search;
                    }
                    else if (frame.List.Contains(canvasPoint) && !frame.Hits.Any(h => h.Part == HitPart.Slider && h.Rect.Contains(canvasPoint)))
                    {
                        listDrag.Press(canvasPoint, timestampMs);
                    }
                    else
                    {
                        PressRow(frame, canvasPoint);
                    }
                }
            }
            if (panel is { } request) openPanel?.Invoke(request.Query, request.BySpace);
            else if (leave) close();
        }

        private bool OnActiveField(DrawnFrame frame, Vector2 point) =>
            frame.Hits.Any(h => h.Part is HitPart.Field or HitPart.Colour or HitPart.TextField && h.Rect.Contains(point) && h.Index >= 0 && h.Index < frame.Rows.Count
                                && numbers.IsEditing(frame.Rows[h.Index]?.Label, h.Sub));

        private void PressRow(DrawnFrame frame, Vector2 point)
        {
            foreach (var hit in frame.Hits.Reverse())
            {
                if (!hit.Rect.Contains(point) || hit.Index < 0 || hit.Index >= frame.Rows.Count || frame.Rows[hit.Index] is not { } row) continue;
                focus = row.Label;
                zone = SettingsFocus.Rows;
                switch (hit.Part)
                {
                    case HitPart.Toggle:
                    case HitPart.Button:
                        if (row is KeyBindingRow) scrollGeneration++;
                        row.Activate();
                        break;
                    case HitPart.Dropdown when row is DropdownRow dropdown:
                        openDropdown = row.Label;
                        highlight = Math.Max(0, dropdown.Selected);
                        dropdownFirst = 0;
                        MenuClick.Ask();
                        break;
                    case HitPart.Slider:
                        ClearNote(row.Label);
                        dragging = (row, hit.Sub, hit.Track);
                        row.SetFraction(hit.Sub, FractionOf(point.X, hit.Track));
                        break;
                    case HitPart.Field:
                        if (numbers.Begin(row, hit.Sub)) scrollGeneration++;
                        break;
                    case HitPart.TextField when row is TextFieldRow textField:
                        if (numbers.OpenText(textField)) scrollGeneration++;
                        break;
                    case HitPart.Colour when row is ColourFieldRow colour:
                        if (numbers.BeginColour(colour)) scrollGeneration++;
                        break;
                    case HitPart.ColourSwatch when row is ColourFieldRow colour:
                        OpenPicker(colour, editHex: false);
                        MenuClick.Ask();
                        break;
                }
                return;
            }
        }

        private static float FractionOf(float x, RectangleF track) => track.Width <= 0f ? 0f : Math.Clamp((x - track.X) / track.Width, 0f, 1f);

        /// <summary>
        /// The left button went up at <paramref name="canvasPoint"/>: a slider drag ends, a press on the list that never became a
        /// drag presses the row it landed on, and a drag of the list may glide on.
        /// </summary>
        public void PointerUp(Vector2 canvasPoint, double timestampMs)
        {
            lock (sync)
            {
                dragging = null;
                if (colours.IsOpen)
                {
                    // A press that began on the list before the picker opened ends with it and presses nothing.
                    listDrag.Cancel();
                    colours.PointerUp(canvasPoint);
                    return;
                }
                if (listDrag.Release(canvasPoint, timestampMs) == DragOutcome.Click) PressRow(drawn, listDrag.PressPoint);
            }
        }

        /// <summary>The wheel turned by <paramref name="notches"/> (positive is up): the content scrolls, or an open dropdown's highlight moves.</summary>
        public void Wheel(float notches)
        {
            lock (sync)
            {
                // Nothing scrolls under an open colour picker.
                if (colours.IsOpen) return;
                if (openDropdown != null)
                {
                    int count = FindRow(openDropdown) is DropdownRow row ? row.Options.Count : 0;
                    highlight = Math.Clamp(highlight - (int)Math.Round(notches * 2f), 0, Math.Max(0, count - 1));
                    return;
                }
                listDrag.StopGlide();
                scroll = Math.Max(0f, scroll - notches * WheelNotchPixels);
                ensureFocusVisible = false;
                scrollGeneration++;
            }
        }

        // ---------------------------------------------------------------- drawing

        private State Snapshot()
        {
            lock (sync)
            {
                bool dragged = listDrag.Phase is DragPhase.Dragging or DragPhase.Gliding;
                return new State(sectionIndex, focus, query, openDropdown, highlight, dropdownFirst, scroll, ensureFocusVisible, import, focusNearTop,
                    zone, railFocus, hover, dragged, numbers.View, WaitingRow() != null, colours.Snapshot, scrollGeneration,
                    sections, matcher, otherModeMatcher, total, modeFilter, besideSongSelect);
            }
        }

        /// <summary>Moves a glide of the list on by the time since the last frame, and ends it where the list reaches an end.</summary>
        private void AdvanceGlide()
        {
            lock (sync)
            {
                long now = Stopwatch.GetTimestamp();
                double elapsedMs = lastDrawTicks == 0 ? 0.0 : (now - lastDrawTicks) * 1000.0 / Stopwatch.Frequency;
                lastDrawTicks = now;
                float glided = listDrag.Advance(elapsedMs);
                if (listDrag.Phase == DragPhase.Gliding) UiBusy.Report(BusySource.Glide);
                if (glided == 0f) return;
                float next = Math.Clamp(scroll - glided, 0f, maxScroll);
                if (next == scroll) listDrag.StopGlide();
                scroll = next;
                ensureFocusVisible = false;
                scrollGeneration++;
            }
        }

        /// <summary>The key hints at the foot of the page, as the next frame shows them.</summary>
        public IReadOnlyList<(string Key, string Label)> KeyHints
        {
            get
            {
                var state = Snapshot();
                return HintsOf(state, SettingsSearch.IsActive(state.Query));
            }
        }

        private static IReadOnlyList<(string Key, string Label)> HintsOf(State state, bool searching)
        {
            if (state.Picker is { } picker) return HintsOfColourPicker(picker);
            if (state.Numbers.IsEditing) return NumberEditing.HintsOf(state.Numbers);
            if (state.CapturingKey)
            {
                return new[] { ("Esc", Texts.Common.AbandonChange()), ("Backspace", Texts.Settings.RemoveKey()), (Texts.Settings.AnyKey(), Texts.Settings.AssignKey()) };
            }
            if (state.OpenDropdown != null) return DropdownHints;
            if (searching)
            {
                return new[]
                {
                    ("Esc", Texts.Common.EraseSearch()), ("↑↓", Texts.Settings.ChooseResult()), ("Enter", Texts.Settings.OpenResult()),
                    ("Ctrl+Tab", Texts.Common.ChangeSection())
                };
            }
            var rows = state.Sections[Math.Clamp(state.Section, 0, state.Sections.Count - 1)].Rows;
            var focused = state.Zone == SettingsFocus.Rows ? rows.FirstOrDefault(row => row.Label == state.Focus) ?? rows.FirstOrDefault() : null;
            var hints = new List<(string, string)>
            {
                ("Esc", Texts.Common.LeaveScreen()), ("Ctrl+Tab", Texts.Common.ChangeSection()), ("↑↓", Texts.Common.ChooseSetting())
            };
            // A button has no value for the arrows to change, and one that is dimmed does nothing.
            if (focused is not ActionRow) hints.Add(("←→", Texts.Common.ChangeValue()));
            if (focused is not ActionRow { Enabled: false }) hints.Add(("Enter", focused?.EnterHint ?? Texts.Common.OpenOrSwitch()));
            return hints;
        }

        private static EntryTone ToneOf(ImportOutcome outcome) => outcome switch
        {
            ImportOutcome.Applied => EntryTone.Good,
            ImportOutcome.Converted => EntryTone.Accent,
            ImportOutcome.Ignored => EntryTone.Muted,
            _ => EntryTone.Bad
        };

        /// <summary>
        /// Draws the page on the 1920x1080 canvas over <paramref name="song"/>'s backdrop (draw thread, inside a frame); the
        /// caller returns to window units after. <paramref name="railActive"/> is the entry the menu rail highlights while the
        /// page has the rail beside it. <paramref name="overPlay"/> is for a page over a paused play that is already drawn: the
        /// page then stands at the window's left edge and leaves the rest of the window as it is.
        /// </summary>
        public void Draw(VeldridRenderer renderer, Func<PreviewChart, UiSkin> theme, UiImageCache images, PreviewChart song, RailDestination railActive = RailDestination.Settings,
            bool overPlay = false)
        {
            AdvanceGlide();
            var state = Snapshot();
            var skin = theme(song);
            var p = new UiPainter(renderer, skin, images);
            var c = skin.Colours;
            string text = SettingsSearch.Normalize(state.Query);
            bool searching = text.Length > 0;
            float margin = skin.Shape.Margin;
            const float width = CanvasWidth, height = CanvasHeight;

            UiPainter.ResetTextSizeTracking();
            renderer.SetVirtualViewport(width, height);
            images.BeginFrame();

            if (!overPlay)
            {
                p.FillScreen(c.Background);
                p.Backdrop(song.BackgroundPath);
            }

            float left = overPlay ? renderer.VisibleArea.X : state.BesideSongSelect ? MenuRail.Width : 0f;
            var outer = new RectangleF(left, 0f, PageWidth, height);
            p.HorizontalGradient(p.ToScreenEdges(new RectangleF(outer.Right, 0f, ShadowWidth, height)),
                new Colour4(0f, 0f, 0f, ShadowOpacity), new Colour4(0f, 0f, 0f, 0f));

            var stateSections = state.Sections;
            int safeSection = Math.Clamp(state.Section, 0, Math.Max(0, stateSections.Count - 1));
            var shown = stateSections[safeSection];
            var matches = searching ? state.Matcher.PerSection(text) : null;
            var tabs = stateSections
                .Select((s, i) => new SectionTab(s.Id, s.Name, matches?[i].Count ?? 0, !searching && i == safeSection))
                .ToList();

            var items = new List<Item>();
            var rowOf = new List<SettingRow?>();
            void Add(Item item, SettingRow? row)
            {
                items.Add(item);
                rowOf.Add(row);
            }

            string title, blurb;
            if (!searching)
            {
                title = shown.Name;
                blurb = shown.Blurb;
                foreach (var entry in shown.Entries)
                {
                    if (entry is HeadingEntry heading) Add(new Heading(heading.Text), null);
                    else if (entry is SettingRow row) Add(NumberEditing.Shown(row.ToSetting(), row, state.Numbers), row);
                }
                if (shown.Id == SettingsSectionId.BringOver && state.Import is { } result)
                {
                    Add(new StatusItem(result.Failed, result.Headline, result.Counts), null);
                    foreach (var e in result.Entries) Add(new EntryItem(e.Name, e.Outcome, ToneOf(e.Kind), e.Detail), null);
                }
            }
            else
            {
                int matchTotal = 0, matchSections = 0;
                for (int i = 0; i < stateSections.Count; i++)
                {
                    if (matches![i].Count == 0) continue;
                    matchTotal += matches[i].Count;
                    matchSections++;
                    Add(new Heading($"{stateSections[i].Name}  ·  {matches[i].Count}"), null);
                    foreach (var row in matches[i])
                        Add(NumberEditing.Shown(row.ToSetting(), row, state.Numbers), row);
                }
                title = Texts.Settings.SearchResults();
                int otherMatches = state.OtherModeMatcher?.PerSection(text).Sum(g => g.Count) ?? 0;
                string otherModeName = SettingsLabels.ModeShortName(state.ModeFilter == GameMode.Vsrg ? GameMode.Typing : GameMode.Vsrg);
                blurb = SettingsSearch.SummaryWithOtherMode(text, matchTotal, matchSections, otherMatches, otherModeName);
            }

            var header = new SheetHeader(title, blurb, state.Query, state.BesideSongSelect && openPanel != null ? SettingsSheet.Shrink : null,
                HintsOf(state, searching), Texts.Settings.SettingCount(state.Total),
                hasModeFilter ? SettingsLabels.ModeFilterLabel(state.ModeFilter) : null);
            var tabRects = new List<RectangleF>(tabs.Count);
            var rects = SettingsSheet.Draw(p, outer, tabs, header, tabRects);
            p.Fill(p.ToScreenEdges(new RectangleF(outer.Right - 1f, 0f, 1f, height)), c.Edge);

            string? focusLabel = rowOf.Any(r => r?.Label == state.Focus) ? state.Focus : rowOf.FirstOrDefault(r => r != null)?.Label;
            var hits = new List<RowHit>();
            // The rows are drawn with no focus of their own: the ring below marks it, over the finished frame.
            var scene = new SettingsRowList.Scene(text, state.OpenDropdown, state.Highlight, state.Scroll, state.DropdownFirst,
                state.EnsureFocusVisible ? focusLabel : null, state.FocusNearTop);
            var layout = SettingsRowList.Draw(p, rects.List, rects.Left, rects.Right, 8f, items, scene, wrap, hits);

            var targets = new LookTargets();
            FocusTargets.Rows(p, targets, hits, index => index >= 0 && index < rowOf.Count ? rowOf[index]?.Label : null, rects.List);
            SettingsSheet.Targets(p, targets, tabRects, SectionKey, rects, SearchKey, PanelKey, BackKey, ModeFilterKey);
            var railStyle = environment.Skins.MenuRail.Value;
            if (state.BesideSongSelect)
            {
                MenuRail.Draw(p, height, railStyle, railActive);
                // While a row waits for its key, a press on the rail only stops the wait, so nothing there is marked or named.
                for (int i = 0; !state.CapturingKey && i < MenuRail.Entries.Count; i++)
                {
                    float lip = MenuRail.Entries[i].Destination == railActive ? p.PanelDepth() : 0f;
                    targets.AddHover(new FocusTarget(MenuRail.EntryRect(i, railStyle, height), skin.Shape.Radius, lip));
                }
            }
            string? ringKey = state.Zone switch
            {
                SettingsFocus.Search => SearchKey,
                SettingsFocus.Sections => SectionKey(state.RailFocus),
                SettingsFocus.ModeFilter => ModeFilterKey,
                SettingsFocus.Panel => PanelKey,
                SettingsFocus.Back => BackKey,
                _ => focusLabel
            };
            // A list being dragged or gliding is not being pointed at, and neither are the rows under an open dropdown's list.
            Vector2? pointer = state.OpenDropdown != null || state.Dragging || state.Picker != null ? null : state.Hover;
            // An open picker covers the rows: they get neither the ring nor the hover, and the picker draws its own ring.
            targets.Paint(p, ringKey, Visibility.Visible && state.Picker == null, pointer);
            SettingsSheet.Tips(p, rects, SettingsSheet.OpenPanelTip, pointer, state.BesideSongSelect && !state.CapturingKey, railStyle, height);
            // The picker is the last thing drawn, over the rows and any open list.
            if (state.Picker is { } picker) ColourPickerView.Draw(p, picker, Visibility.Visible);

            SmallestTextSize = UiPainter.SmallestTextSize;
            colours.PublishLimits(ColourPickerLimits.ForStandardCanvas(margin, UiPainter.PanelDepthOf(skin, raised: true)));
            drawn = new DrawnFrame(hits, rowOf, tabRects, rects.Close, rects.Search, rects.List) { ModeFilterButton = rects.ModeFilter, PanelButton = rects.Switch };
            lock (sync)
            {
                maxScroll = Math.Max(0f, layout.ContentHeight - layout.ListHeight);
                // Draw-side corrections apply only when no update-thread scroll or edit change superseded this snapshot.
                if (state.EnsureFocusVisible && ensureFocusVisible && scrollGeneration == state.ScrollGeneration)
                {
                    scroll = layout.Offset;
                    ensureFocusVisible = false;
                    focusNearTop = false;
                }
                else if (scroll > layout.Offset && scrollGeneration == state.ScrollGeneration)
                {
                    scroll = layout.Offset;
                }
                if (openDropdown == state.OpenDropdown) dropdownFirst = layout.DropdownFirst;
            }
        }
    }
}
