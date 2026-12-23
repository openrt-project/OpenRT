using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using OpenRT.Beatmaps;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.Storage;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using Veldrid;

namespace OpenRT.UI.Screens
{
    /// <summary>Dependencies the ruleset manager needs from the host game.</summary>
    public sealed record RulesetManagerEnvironment(
        RulesetLibrary Library,
        Func<GameMode> ActiveMode,
        Func<GameMode, string> GetActiveRulesetId,
        Action<GameMode, string> SelectActiveRuleset,
        Func<bool> CanPickFiles,
        Action<FilePickRequest, Action<string>> PickFile,
        Action<string>? OpenFolder = null,
        Action<RulesetEntry>? OpenEditor = null,
        Action<RulesetEntry, RulesetEntry?>? OpenCompare = null,
        Action<string>? OnDeleted = null);

    /// <summary>
    /// Manager screen over <see cref="RulesetLibrary"/> for VSRG and Typing: browsing, filtering and making built-in rulesets
    /// active; cloning, importing, comparing, opening the editor on, and deleting custom ones.
    /// </summary>
    public sealed class RulesetManagerScreen
    {
        public const float CanvasWidth = 1920f;
        public const float CanvasHeight = 1080f;

        private static readonly string[] RulesetFilePatterns = { "*" + RulesetLibrary.FileExtension };

        private sealed record DrawnFrame(RulesetManagerHits Hits, IReadOnlyList<RulesetEntry> Entries)
        {
            public static DrawnFrame Empty { get; } = new(new RulesetManagerHits(), Array.Empty<RulesetEntry>());
        }

        private sealed record State(
            bool Open,
            IReadOnlyList<RulesetEntry> Visible,
            int SelectedIndex,
            RulesetModeFilter ModeFilter,
            string ActiveTypingId,
            string ActiveVsrgId,
            IReadOnlySet<string> PinnedIds,
            string SearchQuery,
            string? PreviewLevelLabel,
            IReadOnlyList<string> PreviewLevels,
            CustomRulesetDefinition? InspectedDefinition,
            float Scroll,
            bool Importing,
            string? NoticeText,
            bool NoticeIsError,
            string? ActivationId,
            RulesetDialogView? Dialog,
            string Focus,
            Vector2? Hover);

        private const string FocusSearch = "@search";
        private const string FocusList = "@list";
        private const string FocusFilter = "@filter";
        private const string FocusSelect = "@select";
        private const string FocusEdit = "@edit";
        private const string FocusClone = "@clone";
        private const string FocusCompare = "@compare";
        private const string FocusDelete = "@delete";
        private const string FocusImport = "@import";
        private const string FocusFolder = "@folder";
        private const string FocusTopCompare = "@top-compare";
        private const string FocusBack = "@back";

        private static readonly string[] BuiltInOdPreviewLevels = { "OD 0", "OD 4", "OD 6", "OD 7", "OD 8", "OD 9", "OD 10" };

        private readonly RulesetManagerEnvironment env;
        private readonly Action close;
        private readonly object sync = new();

        private bool isOpen;
        private RulesetModeFilter modeFilter = RulesetModeFilter.All;
        private string searchQuery = "";
        private bool isSearching;
        private List<RulesetEntry> allEntries = new();
        private List<RulesetEntry> visibleEntries = new();
        private int selectedIndex;
        private string? previewLevelLabel;
        // The row the preview level was last set for.
        private string? previewRowId;
        private float scroll;
        private bool isImporting;
        private string? noticeText;
        private bool noticeIsError;
        private RulesetEntry? pendingDelete;
        private int dialogButton;
        private string focus = FocusList;
        private Vector2? hover;
        private volatile DrawnFrame drawn = DrawnFrame.Empty;

        public RulesetManagerScreen(RulesetManagerEnvironment environment, Action close)
        {
            env = environment ?? throw new ArgumentNullException(nameof(environment));
            this.close = close ?? throw new ArgumentNullException(nameof(close));
        }

        public FocusVisibility Visibility { get; set; } = new();
        public float SmallestTextSize { get; private set; } = float.MaxValue;

        public bool IsOpen
        {
            get { lock (sync) return isOpen; }
        }

        public bool HasDialog
        {
            get { lock (sync) return pendingDelete != null; }
        }

        public RulesetModeFilter ModeFilter
        {
            get { lock (sync) return modeFilter; }
        }

        public string SearchQuery
        {
            get { lock (sync) return searchQuery; }
        }

        public bool IsSearching
        {
            get { lock (sync) return isSearching; }
        }

        public string? SelectedPreviewLevel
        {
            get { lock (sync) return previewLevelLabel; }
        }

        public IReadOnlyList<string> AvailablePreviewLevels
        {
            get { lock (sync) return GetPreviewLevelsUnlocked(CurrentSelectedUnlocked()); }
        }

        public bool IsPinned(string id) => env.Library.IsPinned(id);

        /// <summary>Returns the currently selected ruleset resolved at <see cref="SelectedPreviewLevel"/> for live UR-bar inspection.</summary>
        public CustomRulesetDefinition? GetInspectedDefinition()
        {
            lock (sync) return BuildInspectedDefinitionUnlocked(CurrentSelectedUnlocked(), previewLevelLabel);
        }

        public IReadOnlyList<RulesetEntry> VisibleEntries
        {
            get { lock (sync) return visibleEntries.ToList(); }
        }

        public RulesetEntry? SelectedEntry
        {
            get
            {
                lock (sync)
                    return selectedIndex >= 0 && selectedIndex < visibleEntries.Count ? visibleEntries[selectedIndex] : null;
            }
        }

        public string? NoticeText
        {
            get { lock (sync) return noticeText; }
        }

        public bool NoticeIsError
        {
            get { lock (sync) return noticeIsError; }
        }

        public bool IsImporting
        {
            get { lock (sync) return isImporting; }
        }

        public string FocusedControl
        {
            get { lock (sync) return focus; }
        }

        /// <summary>Opens the manager, optionally filtering to <paramref name="initialFilter"/>.</summary>
        public void Open(RulesetModeFilter? initialFilter = null)
        {
            lock (sync)
            {
                isOpen = true;
                if (initialFilter.HasValue) modeFilter = initialFilter.Value;
                searchQuery = "";
                isSearching = false;
                pendingDelete = null;
                dialogButton = 0;
                noticeText = null;
                noticeIsError = false;
                isImporting = false;
                focus = FocusList;
                hover = null;
                // Some osu!mania choices have no row: the screen opens on OD 8's, which is not marked as active.
                ReloadUnlocked(selectId: VsrgRulesetChoice.RowIdOf(GetCurrentModeActiveIdUnlocked()));
            }
        }

        /// <summary>Closes the manager and notifies the host.</summary>
        public void Close()
        {
            bool wasOpen;
            lock (sync)
            {
                wasOpen = isOpen;
                isOpen = false;
                pendingDelete = null;
                isImporting = false;
            }
            if (wasOpen) close();
        }

        /// <summary>Reloads built-in and custom rulesets from disk while keeping the current selection when possible.</summary>
        public void Reload(string? selectId = null)
        {
            lock (sync)
                ReloadUnlocked(selectId ?? CurrentSelectedIdUnlocked());
        }

        /// <summary>Switches the active mode filter tab.</summary>
        public void SetModeFilter(RulesetModeFilter filter)
        {
            lock (sync)
            {
                if (modeFilter == filter) return;
                modeFilter = filter;
                scroll = 0f;
                ApplyFilterUnlocked(CurrentSelectedIdUnlocked());
            }
        }

        /// <summary>Updates the live search query matching ruleset names, abbreviations, or descriptions.</summary>
        public void SetSearchQuery(string? query)
        {
            lock (sync)
            {
                string next = query ?? "";
                if (next.Length > 64) next = next[..64];
                if (string.Equals(searchQuery, next, StringComparison.Ordinal)) return;
                searchQuery = next;
                scroll = 0f;
                ApplyFilterUnlocked(CurrentSelectedIdUnlocked());
            }
        }

        /// <summary>Clears any active search filter and exits search typing mode.</summary>
        public void ClearSearch()
        {
            lock (sync)
            {
                isSearching = false;
                if (searchQuery.Length == 0) return;
                searchQuery = "";
                scroll = 0f;
                ApplyFilterUnlocked(CurrentSelectedIdUnlocked());
            }
        }

        /// <summary>Toggles pinned state on the selected ruleset and persists <c>pinned.json</c>.</summary>
        public bool TogglePinSelected()
        {
            RulesetEntry? selected;
            lock (sync) selected = CurrentSelectedUnlocked();
            if (selected == null) return false;
            return TogglePinById(selected.Id);
        }

        /// <summary>Toggles pinned state for <paramref name="id"/> and refreshes the visible list.</summary>
        public bool TogglePinById(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            bool nowPinned = env.Library.TogglePinned(id);
            lock (sync)
            {
                ApplyFilterUnlocked(CurrentSelectedIdUnlocked());
            }
            return nowPinned;
        }

        /// <summary>Selects a strictness level chip in the Inspector so the shared UR bar resizes live.</summary>
        public bool SelectPreviewLevel(string? levelLabel)
        {
            lock (sync)
            {
                var selected = CurrentSelectedUnlocked();
                if (selected == null) return false;
                if (string.IsNullOrWhiteSpace(levelLabel))
                {
                    previewLevelLabel = DefaultPreviewLevelUnlocked(selected);
                    return true;
                }

                var levels = GetPreviewLevelsUnlocked(selected);
                string trimmed = levelLabel.Trim();
                for (int i = 0; i < levels.Count; i++)
                {
                    if (string.Equals(levels[i], trimmed, StringComparison.OrdinalIgnoreCase))
                    {
                        previewLevelLabel = levels[i];
                        return true;
                    }
                }
                return false;
            }
        }

        /// <summary>Selects the entry with <paramref name="id"/> in the current filtered list if present.</summary>
        public bool SelectById(string id)
        {
            lock (sync)
            {
                int idx = visibleEntries.FindIndex(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
                if (idx < 0) return false;
                selectedIndex = idx;
                SyncPreviewLevelUnlocked();
                return true;
            }
        }

        /// <summary>
        /// Sets the currently selected built-in ruleset as active for its mode (or the current game mode when mode-agnostic).
        /// A ruleset of the player's own only scores finished plays, so it changes nothing and returns false.
        /// </summary>
        public bool SelectActive()
        {
            string id;
            GameMode targetMode;
            lock (sync)
            {
                var selected = CurrentSelectedUnlocked();
                if (selected == null || !selected.IsBuiltIn) return false;
                targetMode = ResolveTargetModeUnlocked(selected);
                id = ActivationIdUnlocked(selected, previewLevelLabel);
                string name = string.Equals(id, selected.Id, StringComparison.OrdinalIgnoreCase)
                    ? selected.Definition.Name
                    : BuildInspectedDefinitionUnlocked(selected, previewLevelLabel)!.Name;
                noticeText = $"{name} is now active for {RulesetVisualMath.FormatModeLabel(targetMode)}.";
                noticeIsError = false;
            }
            env.SelectActiveRuleset(targetMode, id);
            return true;
        }

        /// <summary>Clones the selected built-in or custom ruleset into a new editable custom file.</summary>
        public RulesetEntry? CloneSelected(string? newName = null)
        {
            RulesetEntry? selected;
            lock (sync) selected = CurrentSelectedUnlocked();
            if (selected == null) return null;

            try
            {
                var cloned = env.Library.Clone(selected.Id, newName);
                lock (sync)
                {
                    ReloadUnlocked(selectId: cloned.Id);
                    noticeText = $"Cloned to \"{cloned.Definition.Name}\".";
                    noticeIsError = false;
                }
                return cloned;
            }
            // Keep "||": an "or" pattern here can leave the lock held (docs/testing.md).
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is KeyNotFoundException)
            {
                Console.WriteLine($"[WARN] ERR_RULESET_CLONE_FAILED: {selected.Id}: {ex.Message}");
                lock (sync)
                {
                    noticeText = "Could not clone that ruleset.";
                    noticeIsError = true;
                }
                return null;
            }
        }

        /// <summary>
        /// Opens the editor on the selected custom ruleset; if the selection is an immutable built-in preset,
        /// clones it first ("Clone to edit") and opens the editor on the editable copy.
        /// </summary>
        public RulesetEntry? EditOrCloneSelected()
        {
            RulesetEntry? selected;
            lock (sync) selected = CurrentSelectedUnlocked();
            if (selected == null) return null;

            RulesetEntry? editable = selected.IsBuiltIn ? CloneSelected() : selected;
            if (editable != null) env.OpenEditor?.Invoke(editable);
            return editable;
        }

        /// <summary>Opens a confirmation dialog to delete the selected custom ruleset; built-ins are protected.</summary>
        public bool RequestDeleteSelected()
        {
            lock (sync)
            {
                var selected = CurrentSelectedUnlocked();
                if (selected == null || selected.IsBuiltIn)
                {
                    if (selected?.IsBuiltIn == true)
                    {
                        noticeText = "Built-in rulesets cannot be deleted.";
                        noticeIsError = false;
                    }
                    return false;
                }
                pendingDelete = selected;
                dialogButton = 0; // Default keyboard focus on Cancel so accidental Enter never deletes.
                return true;
            }
        }

        /// <summary>Confirms deletion of the pending custom ruleset.</summary>
        public bool ConfirmDelete()
        {
            RulesetEntry? toDelete;
            lock (sync)
            {
                toDelete = pendingDelete;
                pendingDelete = null;
                dialogButton = 0;
            }
            if (toDelete == null || toDelete.IsBuiltIn) return false;

            try
            {
                bool deleted = env.Library.DeleteCustom(toDelete.Id);
                if (!deleted)
                {
                    lock (sync)
                    {
                        noticeText = "That custom ruleset was already removed.";
                        noticeIsError = false;
                        ReloadUnlocked(selectId: null);
                    }
                    return false;
                }

                env.OnDeleted?.Invoke(toDelete.Id);

                lock (sync)
                {
                    ReloadUnlocked(selectId: null);
                    noticeText = $"Deleted \"{toDelete.Definition.Name}\".";
                    noticeIsError = false;
                }
                return true;
            }
            // Keep "||": an "or" pattern here can leave the lock held (docs/testing.md).
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is ArgumentException)
            {
                Console.WriteLine($"[WARN] ERR_RULESET_DELETE_FAILED: {toDelete.Id}: {ex.Message}");
                lock (sync)
                {
                    noticeText = "Could not delete that ruleset file.";
                    noticeIsError = true;
                }
                return false;
            }
        }

        /// <summary>Dismisses the open confirmation dialog without deleting anything.</summary>
        public void CancelDialog()
        {
            lock (sync)
            {
                pendingDelete = null;
                dialogButton = 0;
            }
        }

        /// <summary>Asks the OS file picker for a <c>.ruleset</c> file and imports it on selection.</summary>
        public bool RequestImport()
        {
            if (!env.CanPickFiles())
            {
                lock (sync)
                {
                    noticeText = "File picker is unavailable here. Drop a .ruleset file onto the window or open the Rulesets folder.";
                    noticeIsError = true;
                }
                return false;
            }

            lock (sync)
            {
                noticeText = null;
                noticeIsError = false;
            }

            // PickFile does not invoke its callback when cancelled, so importing state begins only once a path is chosen.
            env.PickFile(
                new FilePickRequest("Import ruleset", "Ruleset files", RulesetFilePatterns),
                path => ImportFromPath(path));
            return true;
        }

        /// <summary>Imports a <c>.ruleset</c> file through <see cref="RulesetLibrary.TryImportFile"/> with player-facing feedback.</summary>
        public bool ImportFromPath(string path)
        {
            lock (sync) isImporting = true;
            try
            {
                var result = env.Library.TryImportFile(path);
                lock (sync)
                {
                    if (result.Success && result.Entry != null)
                    {
                        ReloadUnlocked(selectId: result.Entry.Id);
                        noticeText = $"Imported \"{result.Entry.Definition.Name}\".";
                        noticeIsError = false;
                        return true;
                    }

                    Console.WriteLine($"[WARN] {result.ErrorCode ?? "ERR_RULESET_IMPORT_FAILED"}: {result.ErrorMessage}");
                    noticeText = FormatImportFailure(result.ErrorCode);
                    noticeIsError = true;
                    return false;
                }
            }
            finally
            {
                lock (sync) isImporting = false;
            }
        }

        /// <summary>Ensures the Rulesets directory exists and asks the host to open it.</summary>
        public bool OpenRulesetsFolder()
        {
            try
            {
                string dir = env.Library.EnsureDirectory();
                env.OpenFolder?.Invoke(dir);
                lock (sync)
                {
                    noticeText = "Opened the Rulesets folder.";
                    noticeIsError = false;
                }
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[WARN] ERR_RULESET_FOLDER_OPEN_FAILED: {ex.Message}");
                lock (sync)
                {
                    noticeText = "Could not open the Rulesets folder.";
                    noticeIsError = true;
                }
                return false;
            }
        }

        /// <summary>Opens the comparator with the selected ruleset on the left and a sensible counterpart on the right.</summary>
        public bool OpenCompareSelected()
        {
            RulesetEntry? left;
            RulesetEntry? right;
            lock (sync)
            {
                left = CurrentSelectedUnlocked();
                if (left == null) return false;
                right = visibleEntries.FirstOrDefault(e => !string.Equals(e.Id, left.Id, StringComparison.OrdinalIgnoreCase))
                    ?? allEntries.FirstOrDefault(e => !string.Equals(e.Id, left.Id, StringComparison.OrdinalIgnoreCase));
            }
            env.OpenCompare?.Invoke(left, right);
            return true;
        }

        // ---------------------------------------------------------------- input

        public bool HandleKey(Key key, ModifierKeys modifiers)
        {
            Action? deferred = null;
            bool handled = false;
            lock (sync)
            {
                if (!isOpen) return false;

                if (pendingDelete != null)
                {
                    handled = HandleDialogKeyUnlocked(key, ref deferred);
                }
                else
                {
                    handled = HandleMainKeyUnlocked(key, modifiers, ref deferred);
                }
            }
            deferred?.Invoke();
            return handled;
        }

        private bool HandleDialogKeyUnlocked(Key key, ref Action? deferred)
        {
            switch (key)
            {
                case Key.Escape:
                    pendingDelete = null;
                    dialogButton = 0;
                    return true;
                case Key.Left:
                case Key.Right:
                case Key.Tab:
                    dialogButton = dialogButton == 0 ? 1 : 0;
                    return true;
                case Key.Enter:
                case Key.KeypadEnter:
                case Key.Space:
                    if (dialogButton == 1) deferred = () => ConfirmDelete();
                    else { pendingDelete = null; dialogButton = 0; }
                    return true;
                default:
                    return true;
            }
        }

        public void HandleText(char character)
        {
            lock (sync)
            {
                if (!isOpen || pendingDelete != null || char.IsControl(character)) return;
                if (searchQuery.Length >= 64) return;
                isSearching = true;
                focus = FocusSearch;
                searchQuery += character;
                scroll = 0f;
                ApplyFilterUnlocked(CurrentSelectedIdUnlocked());
            }
        }

        private bool HandleMainKeyUnlocked(Key key, ModifierKeys modifiers, ref Action? deferred)
        {
            if (key == Key.Escape)
            {
                if (isSearching || searchQuery.Length > 0)
                {
                    isSearching = false;
                    if (searchQuery.Length > 0)
                    {
                        searchQuery = "";
                        scroll = 0f;
                        ApplyFilterUnlocked(CurrentSelectedIdUnlocked());
                    }
                    focus = FocusList;
                    return true;
                }
                deferred = Close;
                return true;
            }

            if (key == Key.BackSpace && (isSearching || focus == FocusSearch || searchQuery.Length > 0))
            {
                if (searchQuery.Length > 0)
                {
                    searchQuery = searchQuery[..^1];
                    scroll = 0f;
                    ApplyFilterUnlocked(CurrentSelectedIdUnlocked());
                }
                return true;
            }

            if ((modifiers.HasFlag(ModifierKeys.Control) && key == Key.F) || (!isSearching && key == Key.Slash))
            {
                isSearching = true;
                focus = FocusSearch;
                return true;
            }

            if (isSearching && (key == Key.Enter || key == Key.KeypadEnter))
            {
                isSearching = false;
                focus = FocusList;
                return true;
            }

            switch (FocusNavigator.Classify(key, modifiers))
            {
                case FocusCommand.NextSection:
                    CycleFilterUnlocked(1);
                    return true;
                case FocusCommand.PreviousSection:
                    CycleFilterUnlocked(-1);
                    return true;
                case FocusCommand.NextStop:
                    isSearching = false;
                    focus = FocusNavigator.Next(FocusOrderUnlocked(), focus, 1);
                    return true;
                case FocusCommand.PreviousStop:
                    isSearching = false;
                    focus = FocusNavigator.Next(FocusOrderUnlocked(), focus, -1);
                    return true;
                case FocusCommand.Activate:
                    if (focus == FocusSearch)
                    {
                        isSearching = true;
                        return true;
                    }
                    deferred = ActivateFocusedUnlocked();
                    return true;
            }

            switch (key)
            {
                case Key.Up:
                    isSearching = false;
                    if (focus == FocusFilter) CycleFilterUnlocked(-1);
                    else MoveSelectionUnlocked(-1);
                    return true;
                case Key.Down:
                    isSearching = false;
                    if (focus == FocusFilter) CycleFilterUnlocked(1);
                    else MoveSelectionUnlocked(1);
                    return true;
                case Key.Home:
                    if (visibleEntries.Count > 0) { selectedIndex = 0; SyncPreviewLevelUnlocked(); }
                    return true;
                case Key.End:
                    if (visibleEntries.Count > 0) { selectedIndex = visibleEntries.Count - 1; SyncPreviewLevelUnlocked(); }
                    return true;
                case Key.P when !isSearching && !modifiers.HasFlag(ModifierKeys.Control):
                    deferred = () => TogglePinSelected();
                    return true;
                case Key.E when !isSearching && !modifiers.HasFlag(ModifierKeys.Control):
                    deferred = () => EditOrCloneSelected();
                    return true;
                case Key.C when !isSearching && !modifiers.HasFlag(ModifierKeys.Control):
                    deferred = () => OpenCompareSelected();
                    return true;
                case Key.Delete when !isSearching:
                    RequestDeleteSelected();
                    return true;
                default:
                    return false;
            }
        }

        public void PointerMoved(Vector2 canvasPoint)
        {
            lock (sync) hover = canvasPoint;
        }

        public void PointerUp(Vector2 canvasPoint)
        {
        }

        public void Wheel(float notches)
        {
            lock (sync)
            {
                if (!isOpen || pendingDelete != null) return;
                scroll = MathF.Max(0f, scroll - notches * 72f);
            }
        }

        public void PointerDown(Vector2 canvasPoint)
        {
            var frame = drawn;
            Action? deferred = null;
            lock (sync)
            {
                if (!isOpen) return;
                if (pendingDelete != null)
                {
                    if (frame.Hits.DialogButtons.Count >= 1 && frame.Hits.DialogButtons[0].Contains(canvasPoint))
                    {
                        pendingDelete = null;
                        dialogButton = 0;
                    }
                    else if (frame.Hits.DialogButtons.Count >= 2 && frame.Hits.DialogButtons[1].Contains(canvasPoint))
                    {
                        deferred = () => ConfirmDelete();
                    }
                    return;
                }

                if (frame.Hits.Back.Contains(canvasPoint)) { deferred = Close; return; }
                if (frame.Hits.Actions.Count >= 1 && frame.Hits.Actions[0].Contains(canvasPoint)) { deferred = () => RequestImport(); return; }
                if (frame.Hits.Actions.Count >= 2 && frame.Hits.Actions[1].Contains(canvasPoint)) { deferred = () => OpenRulesetsFolder(); return; }
                if (frame.Hits.Actions.Count >= 3 && frame.Hits.Actions[2].Contains(canvasPoint)) { deferred = () => OpenCompareSelected(); return; }

                if (frame.Hits.SearchBox.Width > 0f && frame.Hits.SearchBox.Contains(canvasPoint))
                {
                    isSearching = true;
                    focus = FocusSearch;
                    return;
                }
                isSearching = false;

                for (int i = 0; i < frame.Hits.FilterTabs.Count && i < RulesetEditorView.ModeFilters.Length; i++)
                {
                    if (!frame.Hits.FilterTabs[i].Contains(canvasPoint)) continue;
                    modeFilter = RulesetEditorView.ModeFilters[i].Filter;
                    scroll = 0f;
                    ApplyFilterUnlocked(CurrentSelectedIdUnlocked());
                    return;
                }

                if (frame.Hits.ListArea.Contains(canvasPoint))
                {
                    for (int i = 0; i < frame.Hits.PinButtons.Count && i < frame.Entries.Count; i++)
                    {
                        if (!frame.Hits.PinButtons[i].Contains(canvasPoint)) continue;
                        string pinId = frame.Entries[i].Id;
                        deferred = () => TogglePinById(pinId);
                        return;
                    }

                    for (int i = 0; i < frame.Hits.EntryRows.Count && i < frame.Entries.Count; i++)
                    {
                        if (!frame.Hits.EntryRows[i].Contains(canvasPoint)) continue;
                        string id = frame.Entries[i].Id;
                        int idx = visibleEntries.FindIndex(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
                        if (idx >= 0)
                        {
                            selectedIndex = idx;
                            SyncPreviewLevelUnlocked();
                        }
                        focus = FocusList;
                        return;
                    }
                }

                for (int i = 0; i < frame.Hits.LevelChips.Count; i++)
                {
                    var (lvlLabel, chipRect) = frame.Hits.LevelChips[i];
                    if (!chipRect.Contains(canvasPoint)) continue;
                    previewLevelLabel = lvlLabel;
                    return;
                }

                if (frame.Hits.SelectButton.Contains(canvasPoint)) { deferred = () => SelectActive(); return; }
                if (frame.Hits.EditOrCloneButton.Contains(canvasPoint)) { deferred = () => EditOrCloneSelected(); return; }
                if (frame.Hits.CloneButton.Contains(canvasPoint)) { deferred = () => CloneSelected(); return; }
                if (frame.Hits.CompareButton.Contains(canvasPoint)) { deferred = () => OpenCompareSelected(); return; }
                if (frame.Hits.DeleteButton.Width > 0f && frame.Hits.DeleteButton.Contains(canvasPoint)) { RequestDeleteSelected(); return; }
            }
            deferred?.Invoke();
        }

        // ---------------------------------------------------------------- drawing

        public void Draw(VeldridRenderer renderer, Func<PreviewChart, UiSkin> theme, UiImageCache images, PreviewChart song)
        {
            var state = Snapshot();
            if (!state.Open) return;

            var p = new UiPainter(renderer, theme(song), images);
            UiPainter.ResetTextSizeTracking();
            renderer.SetVirtualViewport(CanvasWidth, CanvasHeight);
            images.BeginFrame();

            var hits = new RulesetManagerHits();
            var scene = new RulesetManagerScene(
                state.Visible,
                state.SelectedIndex,
                state.ModeFilter,
                state.ActiveTypingId,
                state.ActiveVsrgId,
                state.PinnedIds,
                state.SearchQuery,
                state.PreviewLevelLabel,
                state.PreviewLevels,
                state.InspectedDefinition,
                state.Scroll,
                state.Importing,
                state.NoticeText,
                state.NoticeIsError,
                state.Dialog,
                ActivationId: state.ActivationId);

            float settledScroll = RulesetEditorView.DrawManager(p, scene, song.BackgroundPath, CanvasWidth, CanvasHeight, hits);

            if (state.Dialog == null)
            {
                var targets = BuildLookTargets(p, hits, state);
                targets.Paint(p, state.Focus, Visibility.Visible, state.Hover);
            }

            SmallestTextSize = UiPainter.SmallestTextSize;
            drawn = new DrawnFrame(hits, state.Visible);
            lock (sync) scroll = settledScroll;
        }

        private State Snapshot()
        {
            lock (sync)
            {
                RulesetDialogView? dialogView = pendingDelete == null
                    ? null
                    : new RulesetDialogView(
                        "Delete custom ruleset?",
                        new[]
                        {
                            $"Remove \"{pendingDelete.Definition.Name}\" from your Rulesets folder?",
                            "Existing scores remain in your history, and built-in presets are never affected."
                        },
                        ConfirmText: "Delete",
                        CancelText: "Cancel",
                        Button: dialogButton,
                        DangerConfirm: true);

                var selected = CurrentSelectedUnlocked();
                var previewLevels = GetPreviewLevelsUnlocked(selected);
                var inspected = BuildInspectedDefinitionUnlocked(selected, previewLevelLabel);
                return new State(
                    isOpen,
                    visibleEntries.ToList(),
                    selectedIndex,
                    modeFilter,
                    env.GetActiveRulesetId(GameMode.Typing),
                    env.GetActiveRulesetId(GameMode.Vsrg),
                    env.Library.PinnedIds,
                    searchQuery,
                    previewLevelLabel,
                    previewLevels,
                    inspected,
                    scroll,
                    isImporting,
                    noticeText,
                    noticeIsError,
                    selected == null ? null : ActivationIdUnlocked(selected, previewLevelLabel),
                    dialogView,
                    focus,
                    hover);
            }
        }

        private static LookTargets BuildLookTargets(UiPainter p, RulesetManagerHits hits, State state)
        {
            var targets = new LookTargets();
            float radius = p.Skin.Shape.Radius;
            if (hits.SearchBox.Width > 0f)
            {
                var searchTarget = new FocusTarget(hits.SearchBox, radius, p.PanelDepth(true));
                targets.AddFocus(FocusSearch, searchTarget);
                targets.AddHover(searchTarget);
            }
            for (int i = 0; i < hits.FilterTabs.Count; i++)
            {
                bool active = i < RulesetEditorView.ModeFilters.Length && RulesetEditorView.ModeFilters[i].Filter == state.ModeFilter;
                var tab = new FocusTarget(hits.FilterTabs[i], radius, p.PanelDepth(active));
                if (active) targets.AddFocus(FocusFilter, tab);
                targets.AddHover(tab);
            }
            for (int i = 0; i < hits.EntryRows.Count; i++)
            {
                var row = new FocusTarget(hits.EntryRows[i], radius, p.PanelDepth(i == state.SelectedIndex), hits.ListArea);
                if (i == state.SelectedIndex) targets.AddFocus(FocusList, row);
                targets.AddHover(row);
            }
            if (hits.SelectButton.Width > 0f) FocusTargets.Button(p, targets, FocusSelect, hits.SelectButton, primary: true);
            if (hits.EditOrCloneButton.Width > 0f) FocusTargets.Button(p, targets, FocusEdit, hits.EditOrCloneButton);
            if (hits.CloneButton.Width > 0f) FocusTargets.Button(p, targets, FocusClone, hits.CloneButton);
            if (hits.CompareButton.Width > 0f) FocusTargets.Button(p, targets, FocusCompare, hits.CompareButton);
            if (hits.DeleteButton.Width > 0f) FocusTargets.Button(p, targets, FocusDelete, hits.DeleteButton);
            if (hits.Actions.Count >= 1) FocusTargets.Button(p, targets, FocusImport, hits.Actions[0]);
            if (hits.Actions.Count >= 2) FocusTargets.Button(p, targets, FocusFolder, hits.Actions[1]);
            if (hits.Actions.Count >= 3) FocusTargets.Button(p, targets, FocusTopCompare, hits.Actions[2]);
            FocusTargets.Button(p, targets, FocusBack, hits.Back);
            return targets;
        }

        private void ReloadUnlocked(string? selectId)
        {
            allEntries = env.Library.ListAll().ToList();
            ApplyFilterUnlocked(selectId);
        }

        private void ApplyFilterUnlocked(string? preferId)
        {
            var pinned = env.Library.PinnedIds;
            string q = searchQuery.Trim();

            visibleEntries = allEntries.Where(e =>
            {
                bool matchesTab = modeFilter switch
                {
                    RulesetModeFilter.Pinned => pinned.Contains(e.Id),
                    RulesetModeFilter.BuiltIn => e.IsBuiltIn,
                    RulesetModeFilter.Custom => !e.IsBuiltIn,
                    RulesetModeFilter.Vsrg => e.Definition.TargetMode is null or GameMode.Vsrg,
                    RulesetModeFilter.Typing => e.Definition.TargetMode is null or GameMode.Typing,
                    _ => true
                };
                if (!matchesTab) return false;
                if (q.Length == 0) return true;

                return e.Definition.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || e.Definition.EffectiveAbbreviation().Contains(q, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrWhiteSpace(e.Definition.Abbreviation)
                        && e.Definition.Abbreviation.Contains(q, StringComparison.OrdinalIgnoreCase))
                    || (!string.IsNullOrWhiteSpace(e.Definition.Description)
                        && e.Definition.Description.Contains(q, StringComparison.OrdinalIgnoreCase));
            }).ToList();

            if (visibleEntries.Count == 0)
            {
                selectedIndex = -1;
                previewLevelLabel = null;
                return;
            }

            int idx = !string.IsNullOrWhiteSpace(preferId)
                ? visibleEntries.FindIndex(e => string.Equals(e.Id, preferId, StringComparison.OrdinalIgnoreCase))
                : -1;
            selectedIndex = idx >= 0 ? idx : Math.Clamp(selectedIndex, 0, visibleEntries.Count - 1);
            SyncPreviewLevelUnlocked();
        }

        private void CycleFilterUnlocked(int direction)
        {
            int next = FocusNavigator.Step(RulesetEditorView.ModeFilters.Length, (int)modeFilter, direction);
            modeFilter = RulesetEditorView.ModeFilters[next].Filter;
            scroll = 0f;
            ApplyFilterUnlocked(CurrentSelectedIdUnlocked());
        }

        private void MoveSelectionUnlocked(int direction)
        {
            if (visibleEntries.Count == 0) return;
            selectedIndex = Math.Clamp(selectedIndex + direction, 0, visibleEntries.Count - 1);
            SyncPreviewLevelUnlocked();
        }

        private void SyncPreviewLevelUnlocked()
        {
            var selected = CurrentSelectedUnlocked();
            if (selected == null)
            {
                previewLevelLabel = null;
                return;
            }
            // A player's own ruleset has no activate button, so the focus cannot stay on it.
            if (focus == FocusSelect && !selected.IsBuiltIn) focus = FocusEdit;
            // An osu!mania or Etterna row opens on its own level: activating takes the level on show, so another row's pick
            // must not come along.
            if ((IsBuiltInOdPreset(selected) || IsBuiltInEtternaPreset(selected))
                && !string.Equals(selected.Id, previewRowId, StringComparison.OrdinalIgnoreCase))
            {
                previewLevelLabel = null;
            }
            previewRowId = selected.Id;
            var levels = GetPreviewLevelsUnlocked(selected);
            if (levels.Count == 0)
            {
                previewLevelLabel = null;
                return;
            }
            if (!string.IsNullOrWhiteSpace(previewLevelLabel)
                && levels.Any(l => string.Equals(l, previewLevelLabel, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }
            previewLevelLabel = DefaultPreviewLevelUnlocked(selected);
        }

        private static bool IsBuiltInOdPreset(RulesetEntry entry) => entry.IsBuiltIn && VsrgRulesetChoice.Parse(entry.Id).IsTimedOd;

        private static bool IsBuiltInEtternaPreset(RulesetEntry entry) =>
            entry.IsBuiltIn && entry.Id.StartsWith("builtin:vsrg-continuous-", StringComparison.OrdinalIgnoreCase);

        private static bool IsBuiltInJudgePreset(RulesetEntry entry) =>
            IsBuiltInEtternaPreset(entry)
            || (entry.IsBuiltIn && entry.Id.StartsWith("builtin:typing-standard-", StringComparison.OrdinalIgnoreCase));

        // What activating a built-in row chooses: the OD or judge level on show, for the rows that stand for other ones too.
        private static string ActivationIdUnlocked(RulesetEntry entry, string? levelLabel)
        {
            if (IsBuiltInOdPreset(entry) && levelLabel is { Length: > 3 } && int.TryParse(levelLabel.AsSpan(3), out int od))
                return VsrgRulesetChoice.IdOfOd(od);
            if (IsBuiltInEtternaPreset(entry) && levelLabel is { Length: > 1 } && int.TryParse(levelLabel.AsSpan(1), out int judge))
                return VsrgRulesetChoice.IdOfJudge(judge);
            return entry.Id;
        }

        private static IReadOnlyList<string> GetPreviewLevelsUnlocked(RulesetEntry? entry)
        {
            if (entry == null) return Array.Empty<string>();
            if (IsBuiltInOdPreset(entry)) return BuiltInOdPreviewLevels;
            if (entry.Definition.Levels is not { Count: > 0 } lvls) return Array.Empty<string>();
            return lvls.Where(l => !string.IsNullOrWhiteSpace(l?.Label)).Select(l => l.Label.Trim()).ToList();
        }

        private static string? DefaultPreviewLevelUnlocked(RulesetEntry entry)
        {
            if (IsBuiltInOdPreset(entry)) return $"OD {VsrgRulesetChoice.Parse(entry.Id).OverallDifficulty}";

            if (entry.Definition.Levels is not { Count: > 0 } lvls)
                return null;

            if (entry.Definition.Accuracy.Kind == CustomAccuracyKind.ContinuousCurve)
            {
                string judgeTag = JudgeLevels.LabelOf(entry.Definition.Accuracy.JudgeLevel);
                var judgeMatch = lvls.FirstOrDefault(l => string.Equals(l?.Label?.Trim(), judgeTag, StringComparison.OrdinalIgnoreCase));
                if (judgeMatch != null) return judgeMatch.Label.Trim();
            }

            return lvls[0]?.Label?.Trim();
        }

        private static CustomRulesetDefinition? BuildInspectedDefinitionUnlocked(RulesetEntry? entry, string? levelLabel)
        {
            if (entry == null) return null;
            if (IsBuiltInOdPreset(entry)
                && !string.IsNullOrWhiteSpace(levelLabel)
                && levelLabel.StartsWith("OD ", StringComparison.OrdinalIgnoreCase)
                && double.TryParse(levelLabel[3..], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double od))
            {
                return CustomRulesetPresets.VsrgTimedOd(od);
            }

            if (IsBuiltInJudgePreset(entry)
                && !string.IsNullOrWhiteSpace(levelLabel)
                && levelLabel.Length >= 2
                && (levelLabel[0] is 'J' or 'j')
                && int.TryParse(levelLabel[1..], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int judge)
                && judge >= JudgeLevels.Min && judge <= JudgeLevels.Max)
            {
                return entry.Id.StartsWith("builtin:typing-standard-", StringComparison.OrdinalIgnoreCase)
                    ? CustomRulesetPresets.TypingStandard(judge)
                    : CustomRulesetPresets.VsrgContinuous(judge);
            }

            return entry.Definition.ApplyLevel(levelLabel);
        }

        private List<string> FocusOrderUnlocked()
        {
            var stops = new List<string> { FocusSearch, FocusList, FocusFilter };
            var selected = CurrentSelectedUnlocked();
            if (selected != null)
            {
                if (selected.IsBuiltIn) stops.Add(FocusSelect);
                stops.Add(FocusEdit);
                stops.Add(FocusClone);
                stops.Add(FocusCompare);
                if (!selected.IsBuiltIn) stops.Add(FocusDelete);
            }
            stops.Add(FocusImport);
            stops.Add(FocusFolder);
            stops.Add(FocusTopCompare);
            stops.Add(FocusBack);
            return stops;
        }

        private Action? ActivateFocusedUnlocked() => focus switch
        {
            FocusList or FocusSelect => () => SelectActive(),
            FocusEdit => () => EditOrCloneSelected(),
            FocusClone => () => CloneSelected(),
            FocusCompare or FocusTopCompare => () => OpenCompareSelected(),
            FocusDelete => () => RequestDeleteSelected(),
            FocusImport => () => RequestImport(),
            FocusFolder => () => OpenRulesetsFolder(),
            FocusBack => Close,
            _ => null
        };

        private RulesetEntry? CurrentSelectedUnlocked() =>
            selectedIndex >= 0 && selectedIndex < visibleEntries.Count ? visibleEntries[selectedIndex] : null;

        private string? CurrentSelectedIdUnlocked() => CurrentSelectedUnlocked()?.Id;

        private string GetCurrentModeActiveIdUnlocked() => env.GetActiveRulesetId(env.ActiveMode());

        private GameMode ResolveTargetModeUnlocked(RulesetEntry entry) =>
            entry.Definition.TargetMode ?? modeFilter switch
            {
                RulesetModeFilter.Vsrg => GameMode.Vsrg,
                RulesetModeFilter.Typing => GameMode.Typing,
                _ => env.ActiveMode()
            };

        private static string FormatImportFailure(string? errorCode) => errorCode switch
        {
            "ERR_RULESET_IMPORT_NOT_FOUND" => "That ruleset file could not be found.",
            "ERR_RULESET_IMPORT_SIZE_INVALID" => "That ruleset file is empty or too large (max 1 MB).",
            "ERR_RULESET_IMPORT_SYMLINK_REJECTED" => "Shortcut or link files cannot be imported as rulesets.",
            "ERR_RULESET_IMPORT_TRAVERSAL" or "ERR_RULESET_IMPORT_PATH_INVALID" => "That file path cannot be imported.",
            "ERR_RULESET_IMPORT_INVALID_JSON" => "Could not read that .ruleset file. Make sure it is valid JSON.",
            "ERR_RULESET_IMPORT_VALIDATION_FAILED" => "That ruleset has invalid timing windows or settings and could not be imported.",
            _ => "Could not import that ruleset file."
        };
    }
}
