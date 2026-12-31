using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using OpenRT.Beatmaps;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.Localization;
using OpenRT.Skinning;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using OpenRT.UI.Preview;
using Veldrid;
using static OpenRT.UI.Kit.KitControls;

namespace OpenRT.UI.Screens
{
    /// <summary>What the skin editor asks the system's file picker for.</summary>
    /// <param name="Patterns">File name patterns such as "*.png".</param>
    public sealed record FilePickRequest(string Title, string FilterName, IReadOnlyList<string> Patterns);

    /// <summary>
    /// What the skin editor needs from the game. <paramref name="PickFile"/> shows the picker for a request off the update
    /// thread and calls its callback with the chosen path on the update thread; it never calls back when the player cancels.
    /// </summary>
    /// <param name="Skins">The skins the editor edits and imports into.</param>
    /// <param name="ExportsDirectory">Where exported .rts files are written; created when needed.</param>
    /// <param name="CanPickFiles">Whether the system can show a file picker.</param>
    /// <param name="Toasts">Where a kept colour change posts its undo toast; no toast is posted when null.</param>
    /// <param name="SplitsPlayfield">Whether the player has two halves drawn apart in a Mania keymode; always when null.</param>
    public sealed record SkinEditorEnvironment(
        SkinManager Skins,
        string ExportsDirectory,
        Func<bool> CanPickFiles,
        Action<FilePickRequest, Action<string>> PickFile,
        NotificationOverlay? Toasts = null,
        Func<KeymodeKey, bool>? SplitsPlayfield = null);

    /// <summary>
    /// The skin editor, drawn with the UI kit on a 1920x1080 canvas as <see cref="SkinEditorView"/> shows it: a rail of
    /// pages, a panel of rows bound to the skin being edited, a key diagram for per-key colours, and Import, Export and Reset
    /// buttons. Every change applies to the skin at once and is written to its skin.json by <see cref="SkinEditSession"/>.
    /// Input arrives in canvas terms as in <see cref="SettingsScreen"/>: on the update thread, while drawing returns the hit
    /// regions the next input is resolved against.
    /// <para>
    /// The state is read once per frame under a lock and drawn without it.
    /// </para>
    /// </summary>
    public sealed class SkinEditorScreen : IDisposable
    {
        public const float CanvasWidth = 1920f, CanvasHeight = 1080f;

        private const int HexLength = 7;

        private static readonly string[] ImagePatterns = { "*.png", "*.jpg", "*.jpeg", "*.gif", "*.webp" };
        private static readonly string[] SoundPatterns = { "*.wav", "*.ogg", "*.mp3", "*.m4a" };
        private static readonly string[] SkinPatterns = { "*.rts", "*.orts", "*.zip" };

        /// <summary>What a drawn frame offered to click; input is resolved against it, not against the state that changed since.</summary>
        private sealed record DrawnFrame(EditorHits Hits, IReadOnlyList<SettingRow?> Rows, EditorPage Page)
        {
            public static DrawnFrame Empty { get; } = new(new EditorHits(), Array.Empty<SettingRow?>(), EditorPage.KeySettings);
        }

        /// <summary>A hex colour being typed: the row, its text before editing, and the text so far. <paramref name="Fresh"/> means the first typed character replaces the text.</summary>
        private sealed record HexEdit(string Label, string Original, string Buffer, bool Fresh);

        private sealed record State(
            SkinEditSession? Session, int Page, string? Focus, HexEdit? Edit, string? OpenDropdown, int Highlight, int DropdownFirst,
            EditorNotice Notice, string NoticeText, IReadOnlyList<SettingRow> Rows, EditorDialog? Dialog, int TabFocus, Vector2? Hover, NumberView Numbers, bool FieldFocus,
            ColourPickerSnapshot? Picker, bool VsrgMode);

        /// <summary>What a dialog is asking: the question, or for <see cref="DialogAction.ChooseBackup"/> the list a backup is chosen from.</summary>
        private enum DialogAction
        {
            Reset,
            SwitchStyle,
            ChooseBackup,
            Restore
        }

        /// <summary>An open dialog: its question, the backups it lists (empty unless it is about a backup), the chosen backup, and the button the keyboard is on (0 closes, 1 confirms).</summary>
        private sealed record DialogState(DialogAction Action, IReadOnlyList<SkinBackup> Backups, int Selected, int Button);

        private readonly SkinEditorEnvironment env;
        private readonly Action close;
        private readonly object sync = new();
        private readonly ColourPickerSession colours;

        // Tab walks the controls of the editor. The page's rows are one of them (the arrow keys move over the rows, and on to the
        // buttons under them), so the rows stand for one entry of the order, and the editor remembers the row to come back to.
        private const string RowsZone = "@rows";

        /// <summary>The stop for the rail of pages; Up and Down move over its tabs and Enter opens the focused one.</summary>
        private const string FocusTabs = "@tabs";

        /// <summary>The stop for the Back button.</summary>
        private const string FocusBack = "@back";

        private SkinEditSession? session;
        private bool vsrgMode;
        private IReadOnlyDictionary<EditorPage, IReadOnlyList<SettingRow>> pages = new Dictionary<EditorPage, IReadOnlyList<SettingRow>>();
        // The words the rows were made with, and each page's labels then: a row that asks for its words itself already answers
        // in newer ones.
        private TextSet? rowsWords;
        private IReadOnlyDictionary<EditorPage, List<string>> pageLabels = new Dictionary<EditorPage, List<string>>();
        private int pageIndex;

        private SkinEditorView.PageTab[] ActivePages => SkinEditorView.PagesFor(vsrgMode);
        // The colors of the theme the last frame was drawn in, which the typing rows show for a key the skin leaves unset.
        private volatile UiColours typingTheme = new();
        private string? focus;
        // The page tab the focus is on while it is in the rail; it follows the shown page until the arrow keys move it.
        private int tabFocus;
        private string? rowsMemory;
        // The file row whose scale field has the keyboard focus; it counts only while the focus is still on that row.
        private string? fieldFocus;
        // The pointer on the canvas, or null before it has moved; drawn as a hover wash.
        private Vector2? hover;
        private HexEdit? edit;
        private readonly NumberEditing numbers = new();
        private string? openDropdown;
        private int highlight = -1;
        private int dropdownFirst;
        private EditorNotice notice = EditorNotice.None;
        // Which notice shows, not its words, which are chosen when it is drawn.
        private Func<string> noticeText = NoNotice;
        private static readonly Func<string> NoNotice = static () => "";
        private DialogState? dialog;
        private (string Row, RectangleF Track)? dragging;
        private Vector2 lastPointer = new(float.NaN, float.NaN);
        private volatile DrawnFrame drawn = DrawnFrame.Empty;

        /// <param name="close">Called when the player leaves the editor (Back, or Esc with nothing left to close).</param>
        public SkinEditorScreen(SkinEditorEnvironment environment, Action close)
        {
            env = environment;
            this.close = close;
            // A picker session, like a colour typed in place, is one history step of the skin being edited.
            colours = new ColourPickerSession(sync, environment.Skins.ColourPickerMode, environment.Toasts, () => session?.BeginGroup(), EndColourGroup);
        }

        /// <summary>The smallest text the last frame drew, for the readability check of visual snapshots.</summary>
        public float SmallestTextSize { get; private set; } = float.MaxValue;

        /// <summary>Whether the editor is currently displaying VSRG skin pages.</summary>
        public bool IsVsrgMode
        {
            get
            {
                lock (sync) return vsrgMode;
            }
        }

        /// <summary>The page names in rail order.</summary>
        public IReadOnlyList<string> PageNames
        {
            get
            {
                lock (sync) return ActivePages.Select(p => p.Name).ToList();
            }
        }

        /// <summary>The rows of the page named <paramref name="name"/>; empty for an unknown page or before a skin is open.</summary>
        public IReadOnlyList<SettingInfo> SettingsOf(string name)
        {
            lock (sync)
            {
                foreach (var tab in ActivePages)
                {
                    string pageName = tab.Name;
                    if (pageName == name && pages.TryGetValue(tab.Page, out var rows)) return rows.Select(r => SettingInfo.Of(pageName, r)).ToList();
                }
                return Array.Empty<SettingInfo>();
            }
        }

        /// <summary>Whether the focus ring is drawn; the game shares one instance between its screens.</summary>
        public FocusVisibility Visibility { get; set; } = new();

        /// <summary>
        /// The control the keyboard focus is on, as the editor names it: a row's label, or <c>@tabs</c>, <c>@back</c>,
        /// <c>@select</c>, <c>@keyboard</c>, <c>@reset</c>, <c>@restore</c>, <c>@import</c> or <c>@export</c>; null before a skin is open.
        /// </summary>
        public string? FocusedControl
        {
            get
            {
                lock (sync) return focus;
            }
        }

        /// <summary>Whether the keyboard focus is on the scale field of a file row rather than on the row's file list.</summary>
        public bool FocusOnScaleField
        {
            get
            {
                lock (sync) return OnScaleField;
            }
        }

        /// <summary>The name of the page tab the focus is on while it is in the rail.</summary>
        public string FocusedPage
        {
            get
            {
                lock (sync) return ActivePages[Math.Clamp(tabFocus, 0, ActivePages.Length - 1)].Name;
            }
        }

        /// <summary>The name of the page shown.</summary>
        public string ShownPage
        {
            get
            {
                lock (sync) return ActivePages[Math.Clamp(pageIndex, 0, ActivePages.Length - 1)].Name;
            }
        }

        /// <summary>The line under the heading of the page shown; null when it has none.</summary>
        public string? ShownNote
        {
            get
            {
                lock (sync) return SkinEditorView.NoteOf(CurrentPage);
            }
        }

        // ---------------------------------------------------------------- state changes

        /// <summary>
        /// Opens the editor on the skin in use (see <see cref="SkinEditSession.Open"/>: with a built-in skin selected, the
        /// "Custom skin"), on the first page. Returns false when that skin cannot be opened or made; the editor then stays closed.
        /// </summary>
        public bool Open()
        {
            var opened = SkinEditSession.Open(env.Skins);
            if (opened == null) return false;
            Begin(opened, resetPage: true);
            return true;
        }

        /// <summary>
        /// Opens the editor on the active VSRG skin (creating <see cref="SkinEditSession.CustomVsrgSkinName"/> when a
        /// built-in VSRG preset is active) on the VSRG pages without disturbing the active Typing skin.
        /// </summary>
        public bool OpenVsrg()
        {
            var opened = SkinEditSession.OpenVsrg(env.Skins);
            if (opened == null) return false;
            Begin(opened, resetPage: true);
            return true;
        }

        /// <summary>Edits <paramref name="next"/>, ending the session being edited (its pending changes are written first).</summary>
        public void Begin(SkinEditSession next, bool resetPage = true)
        {
            lock (sync)
            {
                // A picker or a colour typed in place belongs to the session being left: its history group ends there.
                colours.Keep();
                CommitEdit();
                // The message of the session being left would take back nothing.
                colours.Withdraw();
                if (session != null && !ReferenceEquals(session, next))
                {
                    session.Changed -= OnChanged;
                    session.Dispose();
                }
                session = next;
                next.SplitsPlayfield = env.SplitsPlayfield;
                vsrgMode = next.IsVsrg;
                next.Changed += OnChanged;
                BuildPagesUnlocked(next);
                pageIndex = resetPage ? 0 : Math.Clamp(pageIndex, 0, ActivePages.Length - 1);
                ResetTransient();
                focus = Stops().FirstOrDefault();
                tabFocus = pageIndex;
                rowsMemory = null;
                // The pointer's position from before the editor opened would wash whatever is under it until the pointer moves.
                hover = null;
            }
        }

        private void BuildPagesUnlocked(SkinEditSession edited)
        {
            rowsWords = TextStore.Current;
            pages = ActivePages.ToDictionary(p => p.Page, p => SkinEditorCatalog.Rows(p.Page, edited, env.Skins, RequestFile, AskSwitchStyle, () => typingTheme));
            pageLabels = pages.ToDictionary(p => p.Key, p => p.Value.Select(r => r.Label).ToList());
        }

        private IReadOnlyList<string> CurrentLabels => pageLabels.TryGetValue(CurrentPage, out var labels) ? labels : Array.Empty<string>();

        // A row is made with its words, which also identify it. When the words in use change, the rows are made again, and the
        // focus and an open list move to the row at the same place.
        private void RewordRowsUnlocked(SkinEditSession edited)
        {
            CommitEdits();
            var before = CurrentLabels;
            BuildPagesUnlocked(edited);
            var after = CurrentLabels;
            focus = RewordedRows.SameRow(focus, before, after);
            fieldFocus = RewordedRows.SameRow(fieldFocus, before, after);
            rowsMemory = RewordedRows.SameRow(rowsMemory, before, after);
            openDropdown = RewordedRows.SameRow(openDropdown, before, after);
        }

        /// <summary>Writes any change still waiting to the skin's file (the editor closing).</summary>
        public void Flush() => session?.Flush();

        /// <summary>Writes any change still waiting and ends the session being edited.</summary>
        public void Dispose()
        {
            lock (sync)
            {
                if (session == null) return;
                session.Changed -= OnChanged;
                session.Dispose();
                session = null;
            }
        }

        /// <summary>Goes to the page named <paramref name="name"/>; an unknown name leaves the page as it is.</summary>
        public void SelectPage(string name)
        {
            lock (sync)
            {
                int index = ActivePages.ToList().FindIndex(p => p.Name == name);
                if (index >= 0) GoToPage(index);
            }
        }

        /// <summary>Chooses <paramref name="key"/> on the per-key page's diagram (for automation such as visual snapshots).</summary>
        public void SelectKey(string key)
        {
            lock (sync) session?.SelectKey(key);
        }

        /// <summary>Chooses <paramref name="keymodeLabel"/> on the VSRG lane color diagram (for automation and tests).</summary>
        public void SelectVsrgKeymode(string keymodeLabel)
        {
            lock (sync) session?.SelectVsrgKeymode(keymodeLabel);
        }

        /// <summary>Chooses zero-based logical <paramref name="column"/> on the VSRG lane color diagram.</summary>
        public void SelectVsrgColumn(int column)
        {
            lock (sync) session?.SelectVsrgColumn(column);
        }

        /// <summary>Writes the skin as an .rts file (Typing) or .orts [1, 1] package (VSRG): its file name is shown on success.</summary>
        public void Export()
        {
            lock (sync)
            {
                if (session == null) return;
                CommitEdits();
                var result = vsrgMode || session.IsVsrg
                    ? session.ExportOrts(env.ExportsDirectory)
                    : session.Export(env.ExportsDirectory);
                if (result.Path == null) return;
                MenuClick.Ask();
                notice = EditorNotice.Exported;
                string file = Path.GetFileName(result.Path);
                noticeText = () => Texts.Skins.CopySaved(file);
            }
        }

        /// <summary>Explicitly writes the skin as an <c>.orts</c> package (<c>[1, 0]</c> for Typing, <c>[1, 1]</c> for VSRG).</summary>
        public void ExportOrts()
        {
            lock (sync)
            {
                if (session == null) return;
                CommitEdits();
                var result = session.ExportOrts(env.ExportsDirectory);
                if (result.Path == null) return;
                notice = EditorNotice.Exported;
                string file = Path.GetFileName(result.Path);
                noticeText = () => Texts.Skins.CopySaved(file);
            }
        }

        /// <summary>
        /// Imports the skin file at <paramref name="path"/> and edits the skin it holds (the Import button, after the picker).
        /// A file that is not a skin keeps the skin being edited and shows the import failed message.
        /// </summary>
        public void Import(string path)
        {
            lock (sync)
            {
                if (session == null) return;
                CommitEdits();
                // Pending edits are written before the import may unpack over the skin's folder.
                session.Flush();
                bool imported = false;
                string? folder = null;
                ImportAround(() => (imported = env.Skins.TryImportSkin(path, replace: true, out folder)) ? folder : null);
                if (imported && env.Toasts is { } toasts) SkinImportSummary.Post(toasts, folder);
                var next = imported && !string.IsNullOrEmpty(folder) ? SkinEditSession.OpenFolder(env.Skins, folder) : null;
                if (next != null)
                {
                    Begin(next, resetPage: false);
                    return;
                }
                if (imported)
                {
                    // An .orts package is stored as an archive in Skins/ rather than an editable folder; keep
                    // the active editor session open and notify the player that the package was installed.
                    var kept = vsrgMode ? SkinEditSession.OpenVsrg(env.Skins) : SkinEditSession.Open(env.Skins);
                    if (kept != null) Begin(kept, resetPage: false);
                    env.Toasts?.Post(Texts.Import.NoticeTitle(), Texts.Import.SkinAdded(Path.GetFileName(path)), ToastType.Success);
                    return;
                }
                Console.WriteLine($"[ERROR] ERR_SKIN_IMPORT_FAILED: {path} is not a skin file with a skin.json");
                var current = vsrgMode ? SkinEditSession.OpenVsrg(env.Skins) : SkinEditSession.Open(env.Skins);
                if (current != null) Begin(current, resetPage: false);
                notice = EditorNotice.ImportFailed;
                noticeText = Texts.Skins.LoadFailed;
            }
        }

        /// <summary>
        /// Runs <paramref name="import"/>, which returns the skin folder it replaced or null, so that an edit still waiting to be
        /// written (a save another program blocked, also after the editor has closed) never lands on that skin. The edit is lost
        /// only when the import replaces its own skin; otherwise it is written when the import is done.
        /// </summary>
        public void ImportAround(Func<string?> import)
        {
            SkinEditSession? edited;
            bool unsaved;
            lock (sync)
            {
                edited = session;
                unsaved = edited?.HoldSave() == true;
            }

            // Not under the lock: an import changes settings, and whatever watches them must be free to use the editor.
            string? replaced = null;
            try
            {
                replaced = import();
            }
            finally
            {
                var sameCase = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                if (unsaved && !string.Equals(replaced, edited!.Folder, sameCase)) edited.WriteHeldSave();
            }
        }

        private void OnChanged()
        {
            lock (sync) notice = EditorNotice.None;
        }

        // ---------------------------------------------------------------- dialogs and history

        /// <summary>Asks whether to reset the skin to its defaults (the Reset button); the reset happens only when confirmed.</summary>
        public void AskReset()
        {
            lock (sync) OpenDialog(new DialogState(DialogAction.Reset, Array.Empty<SkinBackup>(), 0, 0));
        }

        /// <summary>Asks whether to switch the skin to its other key style (the Key look button); the switch happens only when confirmed.</summary>
        public void AskSwitchStyle()
        {
            lock (sync) OpenDialog(new DialogState(DialogAction.SwitchStyle, Array.Empty<SkinBackup>(), 0, 0));
        }

        /// <summary>Lists the skin's backups to restore from (the Restore a backup button); a restore happens only when confirmed.</summary>
        public void ShowBackups()
        {
            lock (sync)
            {
                if (session == null) return;
                var backups = session.Backups();
                OpenDialog(new DialogState(DialogAction.ChooseBackup, backups, 0, backups.Count > 0 ? 1 : 0));
            }
        }

        private void OpenDialog(DialogState next)
        {
            if (session == null) return;
            MenuClick.Ask();
            CommitEdits();
            openDropdown = null;
            dragging = null;
            dialog = next;
        }

        private static string DateOf(SkinBackup backup) => backup.TakenUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

        private static bool HasConfirm(DialogState d) => d.Action != DialogAction.ChooseBackup || d.Backups.Count > 0;

        /// <summary>The dialog as the drawing code takes it.</summary>
        private EditorDialog? DialogView()
        {
            if (dialog is not { } d || session == null) return null;
            switch (d.Action)
            {
                case DialogAction.Reset:
                    return new EditorDialog(Texts.Skins.ConfirmReset(),
                        new[] { Texts.Skins.ConfirmResetScope(), Texts.Skins.ConfirmResetKept() },
                        Array.Empty<string>(), 0, Texts.Skins.ResetSkin(), Texts.Common.AbandonChange(), d.Button);
                case DialogAction.SwitchStyle:
                    return session.Style == KeyStyle.PerKey
                        ? new EditorDialog(Texts.Skins.ConfirmUseSharedColours(),
                            new[] { Texts.Skins.ConfirmSharedEffect(), Texts.Skins.ConfirmColoursUndoable() },
                            Array.Empty<string>(), 0, Texts.Skins.ChangeKeyColouring(), Texts.Common.AbandonChange(), d.Button)
                        : new EditorDialog(Texts.Skins.ConfirmUseOwnColours(),
                            new[] { Texts.Skins.ConfirmOwnEffect(), Texts.Skins.ConfirmColoursUndoable() },
                            Array.Empty<string>(), 0, Texts.Skins.ChangeKeyColouring(), Texts.Common.AbandonChange(), d.Button);
                case DialogAction.ChooseBackup:
                    return d.Backups.Count == 0
                        ? new EditorDialog(Texts.Skins.ReturnToBackup(), new[] { Texts.Skins.BackupsEmpty() }, Array.Empty<string>(), 0, null,
                            Texts.Common.CloseView(), 0)
                        : new EditorDialog(Texts.Skins.ReturnToBackup(), new[] { Texts.Skins.BackupPrompt() },
                            d.Backups.Select(DateOf).ToList(), d.Selected, Texts.Skins.UseBackup(), Texts.Common.AbandonChange(), d.Button);
                default:
                    return new EditorDialog(Texts.Skins.ConfirmReturn(),
                        new[] { Texts.Skins.ConfirmReturnEffect(DateOf(d.Backups[d.Selected])), Texts.Skins.ConfirmReturnUndoable() },
                        Array.Empty<string>(), 0, Texts.Skins.ReturnSkin(), Texts.Common.AbandonChange(), d.Button);
            }
        }

        private void HandleDialogKey(Key key)
        {
            if (dialog is not { } d) return;
            switch (key)
            {
                case Key.Escape:
                    dialog = null;
                    MenuClick.Ask();
                    break;
                case Key.Left:
                case Key.Right:
                case Key.Tab:
                    if (HasConfirm(d)) dialog = d with { Button = 1 - d.Button };
                    break;
                case Key.Up:
                    if (d.Action == DialogAction.ChooseBackup) dialog = d with { Selected = Math.Max(0, d.Selected - 1) };
                    break;
                case Key.Down:
                    if (d.Action == DialogAction.ChooseBackup) dialog = d with { Selected = Math.Min(d.Backups.Count - 1, d.Selected + 1) };
                    break;
                case Key.Enter:
                case Key.KeypadEnter:
                case Key.Space:
                    PressDialogButton(HasConfirm(d) ? d.Button : 0);
                    break;
            }
        }

        /// <summary>Button 0 closes the dialog; button 1 does what it asked.</summary>
        private void PressDialogButton(int button)
        {
            if (dialog is not { } d || session == null) return;
            MenuClick.Ask();
            if (button == 0)
            {
                dialog = null;
                return;
            }
            switch (d.Action)
            {
                case DialogAction.ChooseBackup:
                    dialog = new DialogState(DialogAction.Restore, d.Backups, d.Selected, 0);
                    return;
                case DialogAction.Reset:
                    dialog = null;
                    session.ResetToDefaults();
                    return;
                case DialogAction.SwitchStyle:
                    dialog = null;
                    session.SwitchKeyStyle();
                    return;
                default:
                    dialog = null;
                    if (!session.Restore(d.Backups[d.Selected]))
                    {
                        notice = EditorNotice.RestoreFailed;
                        noticeText = Texts.Skins.BackupReturnFailed;
                    }
                    return;
            }
        }

        private void PressDialog(EditorHits hits, Vector2 point)
        {
            if (dialog is not { } d) return;
            int button = hits.DialogButtons.ToList().FindIndex(r => r.Contains(point));
            if (button >= 0)
            {
                PressDialogButton(button);
                return;
            }
            int option = hits.DialogOptions.ToList().FindIndex(r => r.Contains(point));
            if (option >= 0 && d.Action == DialogAction.ChooseBackup && option < d.Backups.Count)
            {
                MenuClick.AskIf(option != d.Selected);
                dialog = d with { Selected = option };
            }
        }

        /// <summary>Takes back the last change (Ctrl+Z). An undo toast that is showing goes once the history has moved on.</summary>
        public void Undo()
        {
            lock (sync)
            {
                CommitEdits();
                if (session?.Undo() == true) env.Toasts?.DismissAction();
            }
        }

        /// <summary>Applies the change that was taken back (Ctrl+Y or Ctrl+Shift+Z). An undo toast that is showing goes once the history has moved on.</summary>
        public void Redo()
        {
            lock (sync)
            {
                CommitEdits();
                if (session?.Redo() == true) env.Toasts?.DismissAction();
            }
        }

        // Ends the history group of a picker session and returns what the undo toast runs: it takes the group's step back, but only
        // while that step is still on top of the history, so a toast that outlived later edits changes nothing.
        private Action? EndColourGroup()
        {
            var current = session;
            if (current?.EndGroup() is not { } token) return null;
            return () =>
            {
                lock (sync)
                {
                    CommitEdits();
                    if (ReferenceEquals(session, current) && current.IsTopUndoStep(token)) current.Undo();
                }
            };
        }

        private void ResetTransient()
        {
            edit = null;
            fieldFocus = null;
            numbers.Cancel();
            numbers.ClearNotes();
            dialog = null;
            openDropdown = null;
            dragging = null;
            highlight = -1;
            dropdownFirst = 0;
            notice = EditorNotice.None;
            noticeText = NoNotice;
        }

        private void GoToPage(int index)
        {
            MenuClick.AskIf(index != pageIndex);
            CommitEdits();
            numbers.ClearNotes();
            pageIndex = index;
            tabFocus = index;
            rowsMemory = null;
            fieldFocus = null;
            openDropdown = null;
            dragging = null;
            notice = EditorNotice.None;
            focus = Stops().FirstOrDefault();
        }

        /// <summary>The file picker for a file row's "Choose file…": the chosen file is copied into the skin.</summary>
        private void RequestFile(FileRow row)
        {
            if (!env.CanPickFiles())
            {
                Console.WriteLine("[WARN] ERR_FILE_PICKER_UNAVAILABLE: no file picker on this system");
                return;
            }
            var request = row.Kind == SkinFileKind.Judgement
                ? new FilePickRequest(Texts.Import.ElementWindowTitle(row.Label), Texts.Import.PictureTypeFilter(), ImagePatterns)
                : new FilePickRequest(Texts.Import.ElementWindowTitle(row.Label), Texts.Import.SoundTypeFilter(), SoundPatterns);
            env.PickFile(request, path =>
            {
                lock (sync) row.Receive(path);
            });
        }

        private void RequestImport()
        {
            if (!env.CanPickFiles())
            {
                Console.WriteLine("[WARN] ERR_FILE_PICKER_UNAVAILABLE: no file picker on this system");
                return;
            }
            MenuClick.Ask();
            env.PickFile(new FilePickRequest(Texts.Import.SkinWindowTitle(), Texts.Import.SkinFileKind(), SkinPatterns), Import);
        }

        private EditorPage CurrentPage => ActivePages[Math.Clamp(pageIndex, 0, ActivePages.Length - 1)].Page;

        private IReadOnlyList<SettingRow> CurrentRows => pages.TryGetValue(CurrentPage, out var rows) ? rows : Array.Empty<SettingRow>();

        private SettingRow? FindRow(string? label) => label == null ? null : CurrentRows.FirstOrDefault(r => r.Label == label);

        /// <summary>The places the keyboard can be, top to bottom: the page's own stops, its rows, then the buttons.</summary>
        private List<string> Stops()
        {
            var stops = new List<string>();
            if (CurrentPage == EditorPage.KeyColours)
            {
                stops.Add(SkinEditorView.FocusSelect);
                stops.Add(SkinEditorView.FocusKeyboard);
            }
            else if (CurrentPage == EditorPage.VsrgLanes)
            {
                stops.Add(SkinEditorView.FocusVsrgKeymode);
                stops.Add(SkinEditorView.FocusVsrgDiagram);
            }
            stops.AddRange(CurrentRows.Select(r => r.Label));
            stops.Add(SkinEditorView.FocusReset);
            stops.Add(SkinEditorView.FocusRestore);
            stops.Add(SkinEditorView.FocusImport);
            stops.Add(SkinEditorView.FocusExport);
            return stops;
        }

        // ---------------------------------------------------------------- input

        // The three states below stack on top of the page, each taking the keyboard before the one under it: a dialog, an
        // open list, a colour being typed. The input stack gives each its own layer so that Esc closes the top one.

        /// <summary>Whether a dialog is asking something (update thread).</summary>
        public bool HasDialog
        {
            get
            {
                lock (sync) return dialog != null;
            }
        }

        /// <summary>Whether a dropdown's list is open over the rows (update thread).</summary>
        public bool HasOpenDropdown
        {
            get
            {
                lock (sync) return openDropdown != null;
            }
        }

        /// <summary>Whether a hex colour is being typed (update thread).</summary>
        public bool IsEditingHex
        {
            get
            {
                lock (sync) return edit != null;
            }
        }

        /// <summary>Closes the open dialog as its Cancel button does; nothing happens when none is open.</summary>
        public void CloseDialog()
        {
            lock (sync) dialog = null;
        }

        /// <summary>Closes the open dropdown without choosing an option; nothing happens when none is open.</summary>
        public void CloseDropdown()
        {
            lock (sync) openDropdown = null;
        }

        /// <summary>Whether a number field is being typed in (update thread).</summary>
        public bool IsEditingNumber
        {
            get
            {
                lock (sync) return numbers.IsActive;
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
        /// Keeps what is typed in the number field or colour being edited, and an open colour picker, as when focus leaves them:
        /// a number changes the setting and a remark may show, and a colour group ends. Nothing happens when none is open.
        /// </summary>
        public void CommitNumberEdit()
        {
            lock (sync) CommitEdits();
        }

        /// <summary>
        /// Focuses the row named <paramref name="label"/> of the shown page and opens its colour picker, as a click on its swatch
        /// does, or with the hex field typed in when <paramref name="editHex"/>, as Enter does (for automation such as visual
        /// snapshots). Returns false when the page has no such colour row or the row is off.
        /// </summary>
        public bool OpenColourPicker(string label, bool editHex = false)
        {
            lock (sync)
            {
                if (session == null || FindRow(label) is not { Enabled: true } row || ColourTarget.Of(row) == null) return false;
                focus = label;
                OpenPicker(row, editHex);
                return true;
            }
        }

        /// <summary>Whether a colour picker is open over the page (update thread).</summary>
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
        /// that the window reports as many moves between two updates changes the skin (and renders it) once; nothing happens when none is pending.
        /// </summary>
        public void ApplyPendingColour()
        {
            lock (sync) colours.ApplyPending();
        }

        /// <summary>Forgets the pointer's position, as when it has left the window.</summary>
        public void ClearHover()
        {
            lock (sync)
            {
                hover = null;
                colours.ClearHover();
            }
        }

        /// <summary>Drops a press or a drag held on the editor, as when the window loses focus and the button's release will never arrive.</summary>
        public void CancelPointer()
        {
            lock (sync)
            {
                dragging = null;
                colours.CancelPointer();
            }
        }

        // Opens the picker for the colour row, on the control the last frame drew for it. A colour or number being typed keeps its text first.
        private void OpenPicker(SettingRow row, bool editHex)
        {
            MenuClick.Ask();
            CommitEdits();
            var frame = drawn;
            colours.Open(ColourTarget.Of(row)!, ColourPickerSession.AnchorOf(frame.Hits.Rows, frame.Rows, row), editHex);
        }

        /// <summary>
        /// Focuses the row named <paramref name="label"/> of the shown page and starts typing in its number field
        /// <paramref name="part"/>, as pressing Enter on it does (for automation such as visual snapshots). Returns false when
        /// the page has no such row or the row has no such field.
        /// </summary>
        public bool EditNumber(string label, int part = 0)
        {
            lock (sync)
            {
                if (session == null || FindRow(label) is not { } row) return false;
                CommitEdits();
                if (!numbers.Begin(row, part)) return false;
                focus = label;
                return true;
            }
        }

        /// <summary>Stops typing a colour and puts the old colour back; nothing happens when no colour is being typed.</summary>
        public void CancelHexEdit()
        {
            lock (sync) CancelEdit();
        }

        /// <summary>
        /// Handles a key press while a colour is being typed: Enter or Space keeps the colour, Esc puts the old one back (as
        /// <see cref="CancelHexEdit"/> does) and Backspace deletes. A character key does not end the typing, since its
        /// character follows as text. Any other key keeps the colour and returns false, so the page handles it next.
        /// </summary>
        public bool HandleHexKey(Key key, ModifierKeys modifiers)
        {
            lock (sync) return edit != null && HandleEditKey(key, modifiers);
        }

        /// <summary>
        /// Whether <paramref name="canvasPoint"/> is over the open dropdown's list or one of its options in the last drawn
        /// frame. A press outside it is the player dismissing the list, which the input stack's light dismiss acts on.
        /// </summary>
        public bool DropdownContains(Vector2 canvasPoint) =>
            drawn.Hits.Rows.Any(h => h.Part is HitPart.Option or HitPart.DropdownList && h.Rect.Contains(canvasPoint));

        /// <summary>Handles a key press (including auto-repeat); returns whether the screen used it. Characters arrive through <see cref="HandleText"/>.</summary>
        public bool HandleKey(Key key, ModifierKeys modifiers)
        {
            bool leave = false;
            bool handled = true;
            lock (sync)
            {
                if (session == null) return false;
                // An open colour picker is modal for the keyboard, and swallows Ctrl+Z and Ctrl+Y: an undo would end its history group early.
                if (colours.IsOpen) return colours.HandleKey(key, modifiers);
                if (dialog != null)
                {
                    HandleDialogKey(key);
                    return true;
                }
                if (openDropdown != null && FindRow(openDropdown) is { } open)
                {
                    HandleDropdownKey(key, open);
                    return true;
                }
                openDropdown = null;

                // A field being typed in takes the keys it uses; a Control chord, or Tab off its last field, commits it first. Any
                // other key leaves it open and is handled as usual below.
                if (numbers.HandleKey(key, modifiers)) return true;

                if (edit != null)
                {
                    handled = HandleEditKey(key, modifiers);
                    if (handled) return true;
                    handled = true;
                }

                var stops = Stops();
                if (focus == null || !(stops.Contains(focus) || focus is FocusTabs or FocusBack)) focus = stops[0];
                int at = stops.IndexOf(focus);
                bool shift = modifiers.HasFlag(ModifierKeys.Shift);
                bool control = modifiers.HasFlag(ModifierKeys.Control);
                // A focus that left the row since the field had it (a key, a press) leaves the field behind.
                if (fieldFocus != focus) fieldFocus = null;
                var command = FocusNavigator.Classify(key, modifiers);
                switch (command)
                {
                    case FocusCommand.NextStop:
                    case FocusCommand.PreviousStop:
                        if (!MoveToScaleField(command == FocusCommand.PreviousStop ? -1 : 1)) MoveBetweenControls(command == FocusCommand.PreviousStop ? -1 : 1);
                        break;
                    case FocusCommand.NextSection:
                    case FocusCommand.PreviousSection:
                        GoToPage(FocusNavigator.Step(ActivePages.Length, pageIndex, command == FocusCommand.PreviousSection ? -1 : 1));
                        break;
                    case FocusCommand.Activate:
                        if (focus == FocusBack) leave = true;
                        else if (OnScaleField && FindRow(focus) is { } scaled) BeginNumber(scaled, 0);
                        else Activate(focus);
                        break;
                    default:
                        switch (key)
                        {
                            case Key.Z when control:
                                // With no step to take, another screen's message stays.
                                if (MenuClick.AskIf(shift ? session.Redo() : session.Undo())) env.Toasts?.DismissAction();
                                break;
                            case Key.Y when control:
                                if (MenuClick.AskIf(session.Redo())) env.Toasts?.DismissAction();
                                break;
                            case Key.Escape:
                                leave = true;
                                break;
                            case Key.Up:
                                if (focus == FocusTabs) tabFocus = Math.Max(0, tabFocus - 1);
                                else if (focus != FocusBack) MoveUp(stops, at);
                                break;
                            case Key.Down:
                                if (focus == FocusTabs) tabFocus = Math.Min(ActivePages.Length - 1, tabFocus + 1);
                                else if (focus != FocusBack) MoveDown(stops, at);
                                break;
                            case Key.Left:
                            case Key.Right:
                                Adjust(key == Key.Right ? 1 : -1, shift ? 1 : 0);
                                break;
                            default:
                                handled = false;
                                break;
                        }
                        break;
                }
            }
            if (leave)
            {
                MenuClick.Ask();
                Leave();
            }
            return handled;
        }

        /// <summary>Whether the focus is on the scale field of the focused file row, which has no row of its own in the order of rows.</summary>
        private bool OnScaleField => fieldFocus != null && fieldFocus == focus;

        /// <summary>
        /// Tab or Shift+Tab on a file row that has a scale: Tab goes from the file's dropdown to the scale field and Shift+Tab
        /// back. Returns false when there is nowhere to go inside the row, so the key moves between controls as usual.
        /// </summary>
        private bool MoveToScaleField(int direction)
        {
            if (FindRow(focus) is not FileRow { NumberCount: > 0 } row || !row.Enabled) return false;
            if (direction > 0 && !OnScaleField)
            {
                fieldFocus = row.Label;
                return true;
            }
            if (direction < 0 && OnScaleField)
            {
                fieldFocus = null;
                return true;
            }
            return false;
        }

        /// <summary>Tab or Shift+Tab: the next or previous control of the editor, wrapping at both ends.</summary>
        private void MoveBetweenControls(int direction)
        {
            var order = new List<string> { FocusTabs };
            if (CurrentPage == EditorPage.KeyColours)
            {
                order.Add(SkinEditorView.FocusSelect);
                order.Add(SkinEditorView.FocusKeyboard);
            }
            else if (CurrentPage == EditorPage.VsrgLanes)
            {
                order.Add(SkinEditorView.FocusVsrgKeymode);
                order.Add(SkinEditorView.FocusVsrgDiagram);
            }
            if (CurrentRows.Count > 0) order.Add(RowsZone);
            order.Add(SkinEditorView.FocusReset);
            order.Add(SkinEditorView.FocusRestore);
            order.Add(SkinEditorView.FocusImport);
            order.Add(SkinEditorView.FocusExport);
            order.Add(FocusBack);

            if (IsCell(focus)) rowsMemory = focus;
            string next = FocusNavigator.Next(order, IsCell(focus) ? RowsZone : focus!, direction);
            if (next == RowsZone) focus = rowsMemory != null && IsCell(rowsMemory) ? rowsMemory : CurrentRows[0].Label;
            else focus = next;
            if (focus == FocusTabs) tabFocus = pageIndex;
        }

        /// <summary>Keys while a hex colour is typed: Enter or Space keeps it, Esc puts the old colour back, Backspace deletes; a character key or a modifier leaves it open for the text that follows; any other key keeps the colour and then does its usual job.</summary>
        private bool HandleEditKey(Key key, ModifierKeys modifiers)
        {
            switch (key)
            {
                case Key.Escape:
                    CancelEdit();
                    return true;
                case Key.Enter:
                case Key.KeypadEnter:
                case Key.Space:
                    CommitEdit();
                    return true;
                case Key.BackSpace:
                    if (edit is { } typing)
                    {
                        string buffer = modifiers.HasFlag(ModifierKeys.Control) || typing.Buffer.Length == 0 ? "" : typing.Buffer[..^1];
                        edit = typing with { Buffer = buffer, Fresh = false };
                        ApplyBuffer();
                    }
                    return true;
                default:
                    // The window sends a key press and then the character it types, so a character key (and a modifier held
                    // for it) must leave the colour open for the text that follows.
                    if (TextKeys.IsModifier(key)) return true;
                    if (TextKeys.ProducesText(key) && !modifiers.HasFlag(ModifierKeys.Control)) return false;
                    CommitEdit();
                    return false;
            }
        }

        private void MoveUp(List<string> stops, int at)
        {
            if (focus == SkinEditorView.FocusKeyboard && KeyRowOfFocus() > 0)
            {
                MoveKey(-1, 0);
                return;
            }
            if (CurrentPage == EditorPage.Hitsounds && IsCell(focus))
            {
                int index = stops.IndexOf(focus!);
                if (index - SkinEditSession.HitsoundSets.Count >= 0) focus = stops[index - SkinEditSession.HitsoundSets.Count];
                return;
            }
            if (CurrentPage == EditorPage.Hitsounds && focus == SkinEditorView.FocusReset)
            {
                focus = stops[CurrentRows.Count - SkinEditSession.HitsoundSets.Count];
                return;
            }
            if (at > 0) focus = stops[at - 1];
        }

        private void MoveDown(List<string> stops, int at)
        {
            if (focus == SkinEditorView.FocusKeyboard && KeyRowOfFocus() < SkinEditSession.KeyRows.Count - 1)
            {
                MoveKey(1, 0);
                return;
            }
            if (CurrentPage == EditorPage.Hitsounds && IsCell(focus))
            {
                int index = stops.IndexOf(focus!);
                focus = index + SkinEditSession.HitsoundSets.Count < CurrentRows.Count ? stops[index + SkinEditSession.HitsoundSets.Count] : SkinEditorView.FocusReset;
                return;
            }
            if (at < stops.Count - 1) focus = stops[at + 1];
        }

        private bool IsCell(string? label) => label != null && CurrentRows.Any(r => r.Label == label);

        private int KeyRowOfFocus() => session == null ? 0 : SkinEditSession.RowOf(session.PrimaryKey);

        private void MoveKey(int rowDelta, int colDelta)
        {
            if (session == null) return;
            string key = session.PrimaryKey;
            int row = SkinEditSession.RowOf(key);
            int col = SkinEditSession.KeyRows[row].IndexOf(key[0]);
            int nextRow = Math.Clamp(row + rowDelta, 0, SkinEditSession.KeyRows.Count - 1);
            int nextCol = Math.Clamp(col + colDelta, 0, SkinEditSession.KeyRows[nextRow].Length - 1);
            session.SelectKey(SkinEditSession.KeyRows[nextRow][nextCol].ToString());
        }

        /// <summary>Left or right: a slider steps, the key choice or scope moves, a hitsound cell moves along its row.</summary>
        private void Adjust(int direction, int part)
        {
            if (session == null || focus == null) return;
            if (focus == SkinEditorView.FocusSelect)
            {
                int scope = Array.FindIndex(SkinEditorView.Scopes, s => s.Scope == session.Scope);
                session.SetScope(SkinEditorView.Scopes[Math.Clamp(scope + direction, 0, SkinEditorView.Scopes.Length - 1)].Scope);
                return;
            }
            if (focus == SkinEditorView.FocusKeyboard)
            {
                MoveKey(0, direction);
                return;
            }
            if (focus == SkinEditorView.FocusVsrgKeymode)
            {
                var keymodes = SkinEditSession.VsrgKeymodes;
                int idx = keymodes.ToList().FindIndex(k => string.Equals(k, session.VsrgKeymode, StringComparison.OrdinalIgnoreCase));
                int next = Math.Clamp((idx < 0 ? 0 : idx) + direction, 0, keymodes.Count - 1);
                session.SelectVsrgKeymode(keymodes[next]);
                return;
            }
            if (focus == SkinEditorView.FocusVsrgDiagram)
            {
                int count = session.VsrgActiveKeymodeKey.KeyCount;
                session.SelectVsrgColumn(Math.Clamp(session.VsrgSelectedColumn + direction, 0, count - 1));
                return;
            }
            if (focus.StartsWith('@')) return;

            if (CurrentPage == EditorPage.Hitsounds)
            {
                var rows = CurrentRows;
                int index = rows.ToList().FindIndex(r => r.Label == focus);
                int sets = SkinEditSession.HitsoundSets.Count;
                int column = Math.Clamp(index % sets + direction, 0, sets - 1);
                focus = rows[index / sets * sets + column].Label;
                return;
            }
            if (FindRow(focus) is { Enabled: true } row)
            {
                numbers.ClearNote(row.Label);
                row.Step(direction, part);
            }
        }

        private void Activate(string stop)
        {
            if (session == null) return;
            // The two choices always go on to the next one; the other controls ask where they act.
            MenuClick.AskIf(stop is SkinEditorView.FocusSelect or SkinEditorView.FocusVsrgKeymode);
            switch (stop)
            {
                case FocusTabs:
                    GoToPage(tabFocus);
                    return;
                case SkinEditorView.FocusSelect:
                    int scope = Array.FindIndex(SkinEditorView.Scopes, s => s.Scope == session.Scope);
                    session.SetScope(SkinEditorView.Scopes[(scope + 1) % SkinEditorView.Scopes.Length].Scope);
                    return;
                case SkinEditorView.FocusVsrgKeymode:
                    var keymodes = SkinEditSession.VsrgKeymodes;
                    int idx = keymodes.ToList().FindIndex(k => string.Equals(k, session.VsrgKeymode, StringComparison.OrdinalIgnoreCase));
                    session.SelectVsrgKeymode(keymodes[((idx < 0 ? 0 : idx) + 1) % keymodes.Count]);
                    return;
                case SkinEditorView.FocusReset:
                    AskReset();
                    return;
                case SkinEditorView.FocusRestore:
                    ShowBackups();
                    return;
                case SkinEditorView.FocusImport:
                    RequestImport();
                    return;
                case SkinEditorView.FocusExport:
                    Export();
                    return;
            }

            if (FindRow(stop) is not { Enabled: true } row) return;
            switch (row)
            {
                case ColourFieldRow or SnapColoursRow:
                    OpenPicker(row, editHex: true);
                    break;
                case DropdownRow dropdown:
                    OpenList(dropdown.Label, Math.Max(0, dropdown.Selected));
                    break;
                case FileRow file:
                    OpenList(file.Label, file.File == null ? 0 : -1);
                    break;
                case { NumberCount: > 0 }:
                    BeginNumber(row, 0);
                    break;
                default:
                    row.Activate();
                    break;
            }
        }

        private void BeginNumber(SettingRow row, int part)
        {
            CommitEdit();
            numbers.Begin(row, part);
        }

        private bool OnActiveField(DrawnFrame frame, Vector2 point) =>
            frame.Hits.Rows.Any(h => h.Part == HitPart.Field && h.Rect.Contains(point) && h.Index >= 0 && h.Index < frame.Rows.Count
                                     && numbers.IsEditing(frame.Rows[h.Index]?.Label, h.Sub));

        private void OpenList(string label, int selected)
        {
            MenuClick.Ask();
            openDropdown = label;
            highlight = Math.Max(0, selected);
            dropdownFirst = 0;
        }

        private void HandleDropdownKey(Key key, SettingRow row)
        {
            int count = OptionCount(row);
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
                    SelectOption(row, highlight);
                    openDropdown = null;
                    break;
            }
        }

        private static int OptionCount(SettingRow row) => row switch
        {
            DropdownRow dropdown => dropdown.Options.Count,
            FileRow file => file.Options.Count,
            _ => 0
        };

        private static void SelectOption(SettingRow row, int index)
        {
            if (row is DropdownRow dropdown) dropdown.Select(index);
            else if (row is FileRow file) file.Select(index);
        }

        private void Leave()
        {
            lock (sync)
            {
                CommitEdits();
                session?.Flush();
            }
            close();
        }

        // ---------------------------------------------------------------- hex typing

        // Starts typing the hex of the colour row named label in place, in a history group of its own so the whole edit is one step.
        // A colour already being typed is kept first, so the groups never nest.
        private void BeginEdit(string label)
        {
            if (ColourTarget.Of(FindRow(label)) is not { } target) return;
            numbers.Commit();
            CommitEdit();
            string hex = target.Hex();
            edit = new HexEdit(label, hex, hex, Fresh: true);
            colours.BeginGroup();
        }

        /// <summary>Types <paramref name="character"/> into the colour being edited; on a colour row that is not being edited, a hex digit or '#' starts editing it.</summary>
        public void HandleText(char character)
        {
            lock (sync)
            {
                if (session == null || openDropdown != null || dialog != null) return;
                if (colours.IsOpen)
                {
                    colours.HandleText(character);
                    return;
                }
                if (numbers.IsActive)
                {
                    numbers.Type(character);
                    return;
                }
                bool hexCharacter = character == '#' || Uri.IsHexDigit(character);
                if (edit == null)
                {
                    if (!hexCharacter) return;
                    if (FindRow(focus) is not { Enabled: true } row || !(row is ColourFieldRow or SnapColoursRow)) return;
                    BeginEdit(row.Label);
                }
                if (!hexCharacter || edit is not { } typing) return;

                string buffer = typing.Fresh ? "" : typing.Buffer;
                // '#' is only ever the first character; the digits follow it.
                if (character == '#' ? buffer.Length != 0 : buffer.Length >= HexLength) return;
                if (character != '#' && buffer.Length == 0) buffer = "#";
                edit = typing with { Buffer = buffer + character, Fresh = false };
                ApplyBuffer();
            }
        }

        /// <summary>Applies the typed text as the colour whenever it is a complete hex colour, so the preview follows the typing.</summary>
        private void ApplyBuffer()
        {
            if (edit is not { } typing) return;
            Apply(typing.Label, typing.Buffer);
        }

        private bool Apply(string label, string text) => FindRow(label) switch
        {
            ColourFieldRow colour => colour.TryApply(text),
            SnapColoursRow snap => snap.TryApply(text),
            _ => false
        };

        /// <summary>Keeps whatever is typed, a colour or a number, and an open colour picker, before the editor moves on to something else.</summary>
        private void CommitEdits()
        {
            colours.Keep();
            CommitEdit();
            numbers.Commit();
        }

        /// <summary>
        /// Ends editing, keeping the typed colour when it is complete and the old colour otherwise. A colour that ends different
        /// from where typing began posts the undo toast, which takes the typing's one history step back.
        /// </summary>
        private void CommitEdit()
        {
            if (edit is not { } typing) return;
            edit = null;
            if (!Apply(typing.Label, typing.Buffer)) Apply(typing.Label, typing.Original);
            var undo = colours.EndGroup();
            if (undo != null && ColourTarget.Of(FindRow(typing.Label)) is { } target && target.Hex() is var after
                && !string.Equals(after, typing.Original, StringComparison.OrdinalIgnoreCase))
                colours.PostChange(target.Label, typing.Original, after, undo);
        }

        /// <summary>Ends editing and puts the old colour back; the typing's history group ends where it began, which leaves no step.</summary>
        private void CancelEdit()
        {
            if (edit is not { } typing) return;
            edit = null;
            Apply(typing.Label, typing.Original);
            colours.EndGroup();
        }

        // ---------------------------------------------------------------- pointer

        /// <summary>The pointer moved to <paramref name="canvasPoint"/>: continues a slider drag, or highlights the option under it in an open list.</summary>
        public void PointerMoved(Vector2 canvasPoint)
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
                if (dialog != null) return;

                if (dragging is { } drag)
                {
                    if (FindRow(drag.Row) is { Enabled: true } row) row.SetFraction(0, FractionOf(canvasPoint.X, drag.Track));
                    return;
                }
                if (openDropdown == null) return;
                foreach (var hit in drawn.Hits.Rows)
                {
                    if (hit.Part == HitPart.Option && hit.Rect.Contains(canvasPoint)) highlight = hit.Sub;
                }
            }
        }

        /// <summary>The left button went down at <paramref name="canvasPoint"/>.</summary>
        public void PointerDown(Vector2 canvasPoint)
        {
            bool leave = false;
            lock (sync)
            {
                if (session == null) return;
                lastPointer = canvasPoint;
                if (colours.IsOpen)
                {
                    colours.PointerDown(canvasPoint);
                    return;
                }
                var frame = drawn;
                var hits = frame.Hits;

                if (dialog != null)
                {
                    PressDialog(hits, canvasPoint);
                    return;
                }

                if (openDropdown != null)
                {
                    if (hits.Rows.LastOrDefault(h => h.Part == HitPart.Option && h.Rect.Contains(canvasPoint)) is { Part: HitPart.Option } option
                        && FindRow(openDropdown) is { } row)
                    {
                        MenuClick.Ask();
                        SelectOption(row, option.Sub);
                        openDropdown = null;
                    }
                    // A press outside the list never gets here: the input stack closes the list first (see DropdownContains).
                    return;
                }

                // A press anywhere but on the number field being typed in keeps its text, whatever the press then does.
                if (numbers.IsActive && !OnActiveField(frame, canvasPoint)) numbers.Commit();

                // A click on the colour being typed keeps it open; a click anywhere else keeps the colour and moves on.
                if (edit != null && !frame.Hits.Rows.Any(h => h.Part is HitPart.Colour or HitPart.Swatch && h.Rect.Contains(canvasPoint)
                                                              && h.Index < frame.Rows.Count && frame.Rows[h.Index]?.Label == edit.Label))
                {
                    CommitEdit();
                }

                if (hits.Back.Contains(canvasPoint))
                {
                    focus = FocusBack;
                    leave = true;
                }
                else if (hits.Actions.Count == 2 && hits.Actions[0].Contains(canvasPoint))
                {
                    focus = SkinEditorView.FocusImport;
                    RequestImport();
                }
                else if (hits.Actions.Count == 2 && hits.Actions[1].Contains(canvasPoint))
                {
                    focus = SkinEditorView.FocusExport;
                    Export();
                }
                else if (hits.Reset.Contains(canvasPoint))
                {
                    focus = SkinEditorView.FocusReset;
                    AskReset();
                }
                else if (hits.Restore.Contains(canvasPoint))
                {
                    focus = SkinEditorView.FocusRestore;
                    ShowBackups();
                }
                else if (hits.Tabs.ToList().FindIndex(t => t.Contains(canvasPoint)) is var tab and >= 0)
                {
                    GoToPage(tab);
                }
                else if (frame.Page == EditorPage.KeyColours && PressKeyColours(hits, canvasPoint))
                {
                }
                else if (frame.Page == EditorPage.VsrgLanes && PressVsrgLanes(hits, canvasPoint))
                {
                }
                else
                {
                    PressRow(frame, canvasPoint);
                }
            }
            if (leave)
            {
                MenuClick.Ask();
                Leave();
            }
        }

        private bool PressVsrgLanes(EditorHits hits, Vector2 point)
        {
            if (session == null) return false;
            int kmIndex = hits.VsrgKeymodes.ToList().FindIndex(r => r.Contains(point));
            if (kmIndex >= 0 && kmIndex < SkinEditSession.VsrgKeymodes.Count)
            {
                string keymode = SkinEditSession.VsrgKeymodes[kmIndex];
                MenuClick.AskIf(!string.Equals(keymode, session.VsrgKeymode, StringComparison.OrdinalIgnoreCase));
                session.SelectVsrgKeymode(keymode);
                focus = SkinEditorView.FocusVsrgKeymode;
                return true;
            }
            foreach (var (col, rect) in hits.VsrgLanes)
            {
                if (!rect.Contains(point)) continue;
                MenuClick.AskIf(col != session.VsrgSelectedColumn);
                session.SelectVsrgColumn(col);
                focus = SkinEditorView.FocusVsrgDiagram;
                return true;
            }
            return false;
        }

        private bool PressKeyColours(EditorHits hits, Vector2 point)
        {
            if (session == null) return false;
            int scope = hits.Scopes.ToList().FindIndex(r => r.Contains(point));
            if (scope >= 0)
            {
                MenuClick.AskIf(session.Scope != SkinEditorView.Scopes[scope].Scope);
                session.SetScope(SkinEditorView.Scopes[scope].Scope);
                focus = SkinEditorView.FocusSelect;
                return true;
            }
            foreach (var (key, rect) in hits.Keys)
            {
                if (!rect.Contains(point)) continue;
                MenuClick.AskIf(!string.Equals(key, session.PrimaryKey, StringComparison.OrdinalIgnoreCase));
                session.SelectKey(key);
                focus = SkinEditorView.FocusKeyboard;
                return true;
            }
            return false;
        }

        private void PressRow(DrawnFrame frame, Vector2 point)
        {
            foreach (var hit in frame.Hits.Rows.Reverse<RowHit>())
            {
                if (!hit.Rect.Contains(point) || hit.Index < 0 || hit.Index >= frame.Rows.Count || frame.Rows[hit.Index] is not { } row) continue;
                focus = row.Label;
                fieldFocus = hit.Part == HitPart.Field && row is FileRow ? row.Label : null;
                switch (hit.Part)
                {
                    case HitPart.Toggle:
                    case HitPart.Button:
                        row.Activate();
                        break;
                    case HitPart.Dropdown when row is DropdownRow dropdown:
                        OpenList(row.Label, Math.Max(0, dropdown.Selected));
                        break;
                    case HitPart.Dropdown when row is FileRow file:
                        OpenList(row.Label, file.File == null ? 0 : -1);
                        break;
                    case HitPart.Slider:
                        numbers.ClearNote(row.Label);
                        dragging = (row.Label, hit.Track);
                        row.SetFraction(0, FractionOf(point.X, hit.Track));
                        break;
                    case HitPart.Field:
                        BeginNumber(row, hit.Sub);
                        break;
                    case HitPart.Colour when row is ColourFieldRow colour:
                        BeginEdit(colour.Label);
                        break;
                    case HitPart.ColourSwatch when row is ColourFieldRow:
                        OpenPicker(row, editHex: false);
                        break;
                    case HitPart.Swatch when row is SnapColoursRow snap:
                        // A hex being typed on this row belongs to the swatch chosen so far: it ends there, before the choice moves.
                        CommitEdits();
                        snap.Selected = hit.Sub;
                        OpenPicker(snap, editHex: false);
                        break;
                }
                return;
            }
        }

        private static float FractionOf(float x, RectangleF track) => track.Width <= 0f ? 0f : Math.Clamp((x - track.X) / track.Width, 0f, 1f);

        /// <summary>The left button went up at <paramref name="canvasPoint"/>: a slider drag ends, and so does a drag in the colour picker.</summary>
        public void PointerUp(Vector2 canvasPoint)
        {
            lock (sync)
            {
                dragging = null;
                colours.PointerUp(canvasPoint);
            }
        }

        /// <summary>The wheel turned by <paramref name="notches"/> (positive is up): an open list's highlight moves.</summary>
        public void Wheel(float notches)
        {
            lock (sync)
            {
                if (colours.IsOpen || openDropdown == null || dialog != null) return;
                int count = FindRow(openDropdown) is { } row ? OptionCount(row) : 0;
                highlight = Math.Clamp(highlight - (int)Math.Round(notches * 2f), 0, Math.Max(0, count - 1));
            }
        }

        // ---------------------------------------------------------------- drawing

        private State Snapshot()
        {
            lock (sync)
            {
                if (session != null && !ReferenceEquals(rowsWords, TextStore.Current)) RewordRowsUnlocked(session);
                return new State(session, pageIndex, focus, edit, openDropdown, highlight, dropdownFirst, notice, noticeText(), CurrentRows, DialogView(), tabFocus, hover, numbers.View, OnScaleField, colours.Snapshot, vsrgMode);
            }
        }

        /// <summary>
        /// Draws the screen on the 1920x1080 canvas over <paramref name="song"/>'s backdrop (draw thread, inside a frame); the
        /// caller returns to window units after.
        /// </summary>
        public void Draw(VeldridRenderer renderer, Func<PreviewChart, UiSkin> theme, UiImageCache images, PreviewChart song)
        {
            var state = Snapshot();
            if (state.Session == null) return;
            var p = new UiPainter(renderer, theme(song), images);
            // The typing rows show a key the skin leaves unset in the colors of the theme this frame is drawn in.
            typingTheme = p.Skin.Colours;

            UiPainter.ResetTextSizeTracking();
            renderer.SetVirtualViewport(CanvasWidth, CanvasHeight);
            images.BeginFrame();

            var activePages = SkinEditorView.PagesFor(state.VsrgMode);
            var page = activePages[Math.Clamp(state.Page, 0, activePages.Length - 1)].Page;
            var items = new List<Item>();
            var rowOf = new List<SettingRow?>();
            foreach (var row in state.Rows)
            {
                items.Add(Shown(row, state));
                rowOf.Add(row);
            }

            var hits = new EditorHits();
            // The page is drawn with no focus of its own: the ring below marks it, over the finished frame.
            var scene = new EditorScene(state.Session, page, state.Notice, state.NoticeText, ShippedNames.SkinName(env.Skins, state.Session.SkinName), items,
                null, state.OpenDropdown, state.Highlight, state.DropdownFirst, 0f, state.Dialog,
                state.Picker is { } look ? HintsOfColourPicker(look) : state.Numbers.IsEditing ? NumberEditing.Hints : null,
                state.VsrgMode);
            var layout = SkinEditorView.Draw(p, scene, song.BackgroundPath, CanvasWidth, CanvasHeight, hits);

            // A dialog or an open list covers the page, and neither gets the ring or the hover of the controls under it.
            if (state.Dialog == null)
            {
                var targets = LookTargetsOf(p, hits, page, rowOf, layout, state.Page, state.Session.Scope, state.Session.VsrgKeymode);
                string? ringKey = state.Focus == FocusTabs ? PageKey(state.TabFocus)
                    : state.FieldFocus ? FocusTargets.FieldKey(state.Focus!) : state.Focus;
                // An open picker covers the rows: they get neither the ring nor the hover, and the picker draws its own ring.
                targets.Paint(p, ringKey, Visibility.Visible && state.Picker == null, state.OpenDropdown != null || state.Picker != null ? null : state.Hover);
            }

            // The picker is the last thing drawn, over the rows and any open list.
            if (state.Picker is { } picker) ColourPickerView.Draw(p, picker, Visibility.Visible);
            colours.PublishLimits(ColourPickerLimits.ForStandardCanvas(p.Skin.Shape.Margin, p.PanelDepth(true)));

            SmallestTextSize = UiPainter.SmallestTextSize;
            drawn = new DrawnFrame(hits, rowOf, page);
            lock (sync)
            {
                if (openDropdown == state.OpenDropdown) dropdownFirst = layout.DropdownFirst;
            }
        }

        private static string PageKey(int index) => $"@page:{index}";

        /// <summary>The controls of the frame being drawn, for the ring and the hover: the page's rows or table cells, the rail, and the buttons.</summary>
        private static LookTargets LookTargetsOf(UiPainter p, EditorHits hits, EditorPage page, IReadOnlyList<SettingRow?> rowOf, RowsLayout layout, int activePage, KeyScope scope, string vsrgKeymode)
        {
            string? LabelOf(int index) => index >= 0 && index < rowOf.Count ? rowOf[index]?.Label : null;
            var targets = new LookTargets();
            var listArea = layout.ListHeight > 0f ? new RectangleF(0f, layout.ListTop, CanvasWidth, layout.ListHeight) : new RectangleF(0f, 0f, CanvasWidth, CanvasHeight);
            if (page == EditorPage.Hitsounds) FocusTargets.Cells(p, targets, hits.Rows, LabelOf);
            else FocusTargets.Rows(p, targets, hits.Rows, LabelOf, listArea);

            if (page == EditorPage.KeyColours)
            {
                // Select is a choice of scope, and Left and Right change it: the ring marks the scope in use.
                int chosen = Array.FindIndex(SkinEditorView.Scopes, s => s.Scope == scope);
                if (chosen >= 0 && chosen < hits.Scopes.Count)
                    targets.AddFocus(SkinEditorView.FocusSelect, new FocusTarget(hits.Scopes[chosen], p.Skin.Shape.Radius, p.PanelDepth(true)));
                targets.AddFocus(SkinEditorView.FocusKeyboard, new FocusTarget(hits.Keyboard, 10f));
            }
            else if (page == EditorPage.VsrgLanes)
            {
                int chosen = SkinEditSession.VsrgKeymodes.ToList().FindIndex(k => string.Equals(k, vsrgKeymode, StringComparison.OrdinalIgnoreCase));
                if (chosen >= 0 && chosen < hits.VsrgKeymodes.Count)
                    targets.AddFocus(SkinEditorView.FocusVsrgKeymode, new FocusTarget(hits.VsrgKeymodes[chosen], p.Skin.Shape.Radius, p.PanelDepth(true)));
                targets.AddFocus(SkinEditorView.FocusVsrgDiagram, new FocusTarget(hits.VsrgDiagram, 10f));
            }

            FocusTargets.Tabs(p, targets, hits.Tabs, PageKey, activePage);
            FocusTargets.Button(p, targets, SkinEditorView.FocusReset, hits.Reset);
            FocusTargets.Button(p, targets, SkinEditorView.FocusRestore, hits.Restore);
            if (hits.Actions.Count == 2)
            {
                FocusTargets.Button(p, targets, SkinEditorView.FocusImport, hits.Actions[0]);
                FocusTargets.Button(p, targets, SkinEditorView.FocusExport, hits.Actions[1], primary: true);
            }
            FocusTargets.Button(p, targets, FocusBack, hits.Back);
            return targets;
        }

        /// <summary>A row as drawn: a colour being typed shows its text with a caret, and a swatch row shows its chosen swatch only while it has the keyboard.</summary>
        private static Item Shown(SettingRow row, State state)
        {
            var setting = NumberEditing.Shown(row.ToSetting(), row, state.Numbers);
            bool typing = state.Edit?.Label == row.Label;
            return setting.Control switch
            {
                ColourControl colour when typing => setting with { Control = colour with { Typing = state.Edit!.Buffer } },
                SwatchesControl swatches when row is SnapColoursRow snap => setting with
                {
                    Control = swatches with
                    {
                        Selected = typing || state.Focus == row.Label ? snap.Selected : -1,
                        Typing = typing ? state.Edit!.Buffer : null
                    }
                },
                _ => setting
            };
        }
    }
}
