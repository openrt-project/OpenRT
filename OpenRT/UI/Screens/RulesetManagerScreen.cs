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
using OpenRT.Localization;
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
        Action<string>? OnDeleted = null,
        Func<int>? TypingRhythmJudgeLevel = null,
        Action<int>? SelectTypingRhythmJudgeLevel = null,
        Func<bool>? TypingIsOfficial = null);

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
            bool? IsSelectionActive,
            RulesetDialogView? Dialog,
            string Focus,
            Vector2? Hover,
            bool RevealSelection);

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
        // A key moved the choice, and the next frame scrolls the list until the chosen row is in view.
        private bool revealSelection;
        private bool isImporting;
        // Which notice shows, not its words, which are chosen when it is drawn.
        private Func<string>? noticeText;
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
            get { lock (sync) return noticeText?.Invoke(); }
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

        /// <summary>
        /// Toggles pinned state for <paramref name="id"/> and refreshes the visible list; returns the state it then has. A
        /// change that cannot be saved is told and leaves the state as it was.
        /// </summary>
        public bool TogglePinById(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            try
            {
                MenuClick.Ask();
                bool nowPinned = env.Library.TogglePinned(id);
                lock (sync)
                {
                    if (noticeIsError)
                    {
                        noticeText = null;
                        noticeIsError = false;
                    }
                    ApplyFilterUnlocked(CurrentSelectedIdUnlocked());
                }
                return nowPinned;
            }
            // Keep "||": an "or" pattern here can leave the lock held (docs/testing.md).
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                Console.WriteLine($"[WARN] ERR_RULESET_PIN_FAILED: {id}: {ex.Message}");
                lock (sync)
                {
                    noticeText = Texts.Rulesets.StarFailed;
                    noticeIsError = true;
                }
                return env.Library.IsPinned(id);
            }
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
            int? typingRhythmJudgeLevel = null;
            lock (sync)
            {
                var selected = CurrentSelectedUnlocked();
                if (selected == null || !RulesetLibrary.JudgesPlays(selected.Id)) return false;
                MenuClick.Ask();
                targetMode = ResolveTargetModeUnlocked(selected);
                id = ActivationIdUnlocked(selected, previewLevelLabel);
                var inspected = BuildInspectedDefinitionUnlocked(selected, previewLevelLabel)!;
                if (targetMode == GameMode.Typing) typingRhythmJudgeLevel = inspected.RhythmJudgeLevel;
                var named = string.Equals(id, selected.Id, StringComparison.OrdinalIgnoreCase) && selected.Definition.RhythmJudgeLevel == null
                    ? selected.Definition
                    : inspected;
                noticeText = targetMode == GameMode.Typing && env.TypingIsOfficial?.Invoke() == true
                    ? Texts.Common.RhythmJudgeRulesUnused
                    : () => Texts.Rulesets.RulesetActivated(ShippedNames.NameOf(named), TextNames.TargetMode(targetMode));
                noticeIsError = false;
            }
            env.SelectActiveRuleset(targetMode, id);
            if (typingRhythmJudgeLevel is int level) env.SelectTypingRhythmJudgeLevel?.Invoke(level);
            return true;
        }

        /// <summary>Clones the selected built-in or custom ruleset into a new editable custom file.</summary>
        public RulesetEntry? CloneSelected(string? newName = null)
        {
            RulesetEntry? selected;
            lock (sync) selected = CurrentSelectedUnlocked();
            if (selected == null || RefuseCopy(selected)) return null;
            MenuClick.Ask();

            try
            {
                var cloned = env.Library.Clone(selected.Id,
                    string.IsNullOrWhiteSpace(newName) ? ShippedNames.CopyNameOf(selected.Definition) : newName,
                    ShippedNames.DescriptionOf(selected.Definition));
                lock (sync)
                {
                    ReloadUnlocked(selectId: cloned.Id);
                    noticeText = () => Texts.Rulesets.RulesetCopied(cloned.Definition.Name);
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
                    noticeText = Texts.Rulesets.CopyFailed;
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
            if (selected == null || RefuseCopy(selected)) return null;
            MenuClick.Ask();

            RulesetEntry? editable = selected.IsBuiltIn ? CloneSelected() : selected;
            if (editable != null) env.OpenEditor?.Invoke(editable);
            return editable;
        }

        // Rhythm Judge has nothing to copy or edit; the key for either says why.
        private bool RefuseCopy(RulesetEntry entry)
        {
            if (!RulesetLibrary.IsRhythmJudgeId(entry.Id)) return false;
            lock (sync)
            {
                noticeText = Texts.Rulesets.RhythmJudgeLocked;
                noticeIsError = false;
            }
            return true;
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
                        noticeText = Texts.Rulesets.ShippedProtected;
                        noticeIsError = false;
                    }
                    return false;
                }
                MenuClick.Ask();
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
                        noticeText = Texts.Rulesets.RulesetAlreadyGone;
                        noticeIsError = false;
                        ReloadUnlocked(selectId: null);
                    }
                    return false;
                }

                env.OnDeleted?.Invoke(toDelete.Id);

                lock (sync)
                {
                    ReloadUnlocked(selectId: null);
                    noticeText = () => Texts.Rulesets.RulesetRemoved(toDelete.Definition.Name);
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
                    noticeText = Texts.Rulesets.RemoveFailed;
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
                    noticeText = Texts.Rulesets.FileWindowMissing;
                    noticeIsError = true;
                }
                return false;
            }

            lock (sync)
            {
                noticeText = null;
                noticeIsError = false;
            }

            MenuClick.Ask();
            // PickFile does not invoke its callback when cancelled, so importing state begins only once a path is chosen.
            env.PickFile(
                new FilePickRequest(Texts.Import.RulesetWindowTitle(), Texts.Import.RulesetFileKind(), RulesetFilePatterns),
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
                        var added = result.Entry.Definition;
                        noticeText = () => Texts.Rulesets.RulesetAdded(added.Name);
                        noticeIsError = false;
                        return true;
                    }

                    Console.WriteLine($"[WARN] {result.ErrorCode ?? "ERR_RULESET_IMPORT_FAILED"}: {result.ErrorMessage}");
                    noticeText = () => FormatImportFailure(result.ErrorCode);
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
                MenuClick.Ask();
                env.OpenFolder?.Invoke(dir);
                lock (sync)
                {
                    noticeText = Texts.Rulesets.FolderOpened;
                    noticeIsError = false;
                }
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[WARN] ERR_RULESET_FOLDER_OPEN_FAILED: {ex.Message}");
                lock (sync)
                {
                    noticeText = Texts.Rulesets.FolderFailed;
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
            MenuClick.Ask();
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
                    MenuClick.Ask();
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
                    MenuClick.Ask();
                    return true;
                default:
                    return true;
            }
        }

        /// <summary>Whether the filter box takes the keys, so that a letter is text and no shortcut.</summary>
        public bool IsTyping
        {
            get
            {
                lock (sync) return pendingDelete == null && TypingUnlocked;
            }
        }

        private bool TypingUnlocked => isSearching || focus == FocusSearch;

        public void HandleText(char character)
        {
            lock (sync)
            {
                if (!isOpen || pendingDelete != null || char.IsControl(character)) return;
                // A filter never starts with a space, and the space that opens the box arrives here too.
                if (searchQuery.Length >= 64 || (character == ' ' && searchQuery.Length == 0)) return;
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
                        MenuClick.Ask();
                        searchQuery = "";
                        scroll = 0f;
                        ApplyFilterUnlocked(CurrentSelectedIdUnlocked());
                    }
                    focus = FocusList;
                    return true;
                }
                MenuClick.Ask();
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

            if ((modifiers.HasFlag(ModifierKeys.Control) && key == Key.F) || (!TypingUnlocked && key == Key.Slash))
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
                    MenuClick.Ask();
                    return true;
                case FocusCommand.PreviousSection:
                    CycleFilterUnlocked(-1);
                    MenuClick.Ask();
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
                    // The other buttons ask where they act, since some rulesets refuse them.
                    MenuClick.AskIf(focus == FocusBack);
                    return true;
            }

            switch (key)
            {
                case Key.Up:
                case Key.Down:
                    isSearching = false;
                    // From the filter box the arrows go into the list, where the letters are shortcuts again.
                    if (focus == FocusSearch) focus = FocusList;
                    if (focus == FocusFilter) CycleFilterUnlocked(key == Key.Down ? 1 : -1);
                    else MoveSelectionUnlocked(key == Key.Down ? 1 : -1);
                    return true;
                case Key.Left:
                case Key.Right:
                    return StepPreviewLevelUnlocked(key == Key.Right ? 1 : -1);
                case Key.Home:
                    if (visibleEntries.Count > 0) SelectAndRevealUnlocked(0);
                    return true;
                case Key.End:
                    if (visibleEntries.Count > 0) SelectAndRevealUnlocked(visibleEntries.Count - 1);
                    return true;
                case Key.P when !TypingUnlocked && !modifiers.HasFlag(ModifierKeys.Control):
                    deferred = () => TogglePinSelected();
                    return true;
                case Key.E when !TypingUnlocked && !modifiers.HasFlag(ModifierKeys.Control):
                    deferred = () => EditOrCloneSelected();
                    return true;
                case Key.C when !TypingUnlocked && !modifiers.HasFlag(ModifierKeys.Control):
                    deferred = () => OpenCompareSelected();
                    return true;
                case Key.Delete when !TypingUnlocked:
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

        /// <summary>Forgets the pointer's position, as when it has left the window.</summary>
        public void ClearHover()
        {
            lock (sync) hover = null;
        }

        public void PointerUp(Vector2 canvasPoint)
        {
        }

        public void Wheel(float notches)
        {
            lock (sync)
            {
                if (!isOpen || pendingDelete != null) return;
                revealSelection = false;
                scroll = MathF.Max(0f, scroll - notches * 72f);
            }
        }

        public void PointerDown(Vector2 canvasPoint)
        {
            var frame = drawn;
            Action? action;
            lock (sync) action = PressUnlocked(frame, canvasPoint);
            action?.Invoke();
        }

        // What the press asks to run once the lock is let go, or null for nothing. It is the return value, so no early
        // return can leave it behind.
        private Action? PressUnlocked(DrawnFrame frame, Vector2 point)
        {
            if (!isOpen) return null;
            if (pendingDelete != null)
            {
                if (frame.Hits.DialogButtons.Count >= 1 && frame.Hits.DialogButtons[0].Contains(point))
                {
                    MenuClick.Ask();
                    pendingDelete = null;
                    dialogButton = 0;
                }
                else if (frame.Hits.DialogButtons.Count >= 2 && frame.Hits.DialogButtons[1].Contains(point))
                {
                    MenuClick.Ask();
                    return () => ConfirmDelete();
                }
                return null;
            }

            if (MenuClick.AskIf(frame.Hits.Back.Contains(point))) return Close;
            if (frame.Hits.Actions.Count >= 1 && frame.Hits.Actions[0].Contains(point)) return () => RequestImport();
            if (frame.Hits.Actions.Count >= 2 && frame.Hits.Actions[1].Contains(point)) return () => OpenRulesetsFolder();
            if (frame.Hits.Actions.Count >= 3 && frame.Hits.Actions[2].Contains(point)) return () => OpenCompareSelected();

            if (frame.Hits.SearchBox.Width > 0f && frame.Hits.SearchBox.Contains(point))
            {
                isSearching = true;
                focus = FocusSearch;
                return null;
            }
            isSearching = false;
            // A press elsewhere leaves the filter box, so the letters are shortcuts again.
            if (focus == FocusSearch) focus = FocusList;

            for (int i = 0; i < frame.Hits.FilterTabs.Count && i < RulesetEditorView.ModeFilters.Length; i++)
            {
                if (!frame.Hits.FilterTabs[i].Contains(point)) continue;
                MenuClick.AskIf(modeFilter != RulesetEditorView.ModeFilters[i].Filter);
                modeFilter = RulesetEditorView.ModeFilters[i].Filter;
                scroll = 0f;
                ApplyFilterUnlocked(CurrentSelectedIdUnlocked());
                return null;
            }

            if (frame.Hits.ListArea.Contains(point))
            {
                for (int i = 0; i < frame.Hits.PinButtons.Count && i < frame.Entries.Count; i++)
                {
                    if (!frame.Hits.PinButtons[i].Contains(point)) continue;
                    string pinId = frame.Entries[i].Id;
                    return () => TogglePinById(pinId);
                }

                for (int i = 0; i < frame.Hits.EntryRows.Count && i < frame.Entries.Count; i++)
                {
                    if (!frame.Hits.EntryRows[i].Contains(point)) continue;
                    string id = frame.Entries[i].Id;
                    int idx = visibleEntries.FindIndex(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
                    if (idx >= 0)
                    {
                        MenuClick.AskIf(idx != selectedIndex);
                        selectedIndex = idx;
                        SyncPreviewLevelUnlocked();
                    }
                    focus = FocusList;
                    return null;
                }
            }

            for (int i = 0; i < frame.Hits.LevelChips.Count; i++)
            {
                var (lvlLabel, chipRect) = frame.Hits.LevelChips[i];
                if (!chipRect.Contains(point)) continue;
                MenuClick.AskIf(!string.Equals(previewLevelLabel, lvlLabel, StringComparison.Ordinal));
                previewLevelLabel = lvlLabel;
                return null;
            }

            if (frame.Hits.SelectButton.Contains(point)) return () => SelectActive();
            if (frame.Hits.EditOrCloneButton.Contains(point)) return () => EditOrCloneSelected();
            if (frame.Hits.CloneButton.Contains(point)) return () => CloneSelected();
            if (frame.Hits.CompareButton.Contains(point)) return () => OpenCompareSelected();
            if (frame.Hits.DeleteButton.Width > 0f && frame.Hits.DeleteButton.Contains(point)) RequestDeleteSelected();
            return null;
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
                ActivationId: state.ActivationId,
                IsSelectionActive: state.IsSelectionActive,
                RevealSelection: state.RevealSelection);

            float settledScroll = RulesetEditorView.DrawManager(p, scene, song.BackgroundPath, CanvasWidth, CanvasHeight, hits);

            if (state.Dialog == null)
            {
                var targets = BuildLookTargets(p, hits, state);
                targets.Paint(p, state.Focus, Visibility.Visible, state.Hover);
            }

            SmallestTextSize = UiPainter.SmallestTextSize;
            drawn = new DrawnFrame(hits, state.Visible);
            lock (sync)
            {
                scroll = settledScroll;
                // A choice that moved while this frame was drawn is brought into view by the next one.
                if (state.RevealSelection && selectedIndex == state.SelectedIndex) revealSelection = false;
            }
        }

        private State Snapshot()
        {
            lock (sync)
            {
                RulesetDialogView? dialogView = pendingDelete == null
                    ? null
                    : new RulesetDialogView(
                        Texts.Rulesets.ConfirmRemove(),
                        new[]
                        {
                            Texts.Rulesets.ConfirmRemoveDetail(pendingDelete.Definition.Name),
                            Texts.Rulesets.ConfirmRemoveEffect()
                        },
                        ConfirmText: Texts.Rulesets.RemoveRuleset(),
                        CancelText: Texts.Common.AbandonChange(),
                        Button: dialogButton,
                        DangerConfirm: true);

                var selected = CurrentSelectedUnlocked();
                var previewLevels = GetPreviewLevelsUnlocked(selected);
                var inspected = BuildInspectedDefinitionUnlocked(selected, previewLevelLabel);
                return new State(
                    isOpen,
                    visibleEntries.Select(AtLevelInUse).ToList(),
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
                    noticeText?.Invoke(),
                    noticeIsError,
                    selected == null ? null : ActivationIdUnlocked(selected, previewLevelLabel),
                    inspected is { RhythmJudgeLevel: int level, TargetMode: GameMode.Typing }
                        ? RulesetLibrary.IsRhythmJudgeId(env.GetActiveRulesetId(GameMode.Typing)) && level == ActiveRhythmJudgeLevel(GameMode.Typing)
                        : null,
                    dialogView,
                    focus,
                    hover,
                    revealSelection);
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

                return ShippedNames.NameOf(e.Definition).Contains(q, StringComparison.OrdinalIgnoreCase)
                    || ShippedNames.BadgeOf(e.Definition).Contains(q, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrWhiteSpace(e.Definition.Abbreviation)
                        && e.Definition.Abbreviation.Contains(q, StringComparison.OrdinalIgnoreCase))
                    || (!string.IsNullOrWhiteSpace(e.Definition.Description)
                        && ShippedNames.DescriptionOf(e.Definition).Contains(q, StringComparison.OrdinalIgnoreCase));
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
            SelectAndRevealUnlocked(Math.Clamp(selectedIndex + direction, 0, visibleEntries.Count - 1));
        }

        private void SelectAndRevealUnlocked(int index)
        {
            selectedIndex = index;
            revealSelection = true;
            SyncPreviewLevelUnlocked();
        }

        // Left and Right step the level on show, as its chips do, and stop at either end.
        private bool StepPreviewLevelUnlocked(int direction)
        {
            var levels = GetPreviewLevelsUnlocked(CurrentSelectedUnlocked());
            if (levels.Count == 0) return false;
            int at = 0;
            while (at < levels.Count && !string.Equals(levels[at], previewLevelLabel, StringComparison.OrdinalIgnoreCase)) at++;
            previewLevelLabel = levels[Math.Clamp((at < levels.Count ? at : 0) + direction, 0, levels.Count - 1)];
            return true;
        }

        private void SyncPreviewLevelUnlocked()
        {
            var selected = CurrentSelectedUnlocked();
            if (selected == null)
            {
                previewLevelLabel = null;
                return;
            }
            // The focus cannot stay on a button the row does not have.
            if (focus == FocusSelect && !RulesetLibrary.JudgesPlays(selected.Id)) focus = FocusEdit;
            if (focus is FocusEdit or FocusClone && RulesetLibrary.IsRhythmJudgeId(selected.Id)) focus = FocusSelect;
            // An osu!mania, Etterna or Rhythm Judge row opens on its own level: activating takes the level on show, so another row's
            // pick must not come along.
            if ((IsBuiltInOdPreset(selected) || IsBuiltInEtternaPreset(selected) || selected.Definition.RhythmJudgeLevel != null)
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
            if (entry.Definition is { RhythmJudgeLevel: not null, TargetMode: GameMode.Vsrg }
                && levelLabel is { Length: > 1 } && int.TryParse(levelLabel.AsSpan(1), out int level))
                return VsrgRulesetChoice.IdOfRhythmJudge(level);
            return entry.Id;
        }

        private static IReadOnlyList<string> GetPreviewLevelsUnlocked(RulesetEntry? entry)
        {
            if (entry == null) return Array.Empty<string>();
            if (IsBuiltInOdPreset(entry)) return BuiltInOdPreviewLevels;
            if (entry.Definition.Levels is not { Count: > 0 } lvls) return Array.Empty<string>();
            return lvls.Where(l => !string.IsNullOrWhiteSpace(l?.Label)).Select(l => l.Label.Trim()).ToList();
        }

        // The Rhythm Judge level in effect for the row's mode, or the default while other rules are.
        private int ActiveRhythmJudgeLevel(GameMode mode) =>
            (mode == GameMode.Typing
                ? env.TypingRhythmJudgeLevel?.Invoke()
                : VsrgRulesetChoice.Parse(env.GetActiveRulesetId(mode)).RhythmJudgeLevel)
            ?? RhythmJudgeRules.DefaultLevel;

        // A Rhythm Judge row is drawn at the level in use, so that it never calls another level active.
        private RulesetEntry AtLevelInUse(RulesetEntry entry) =>
            entry.Definition is { RhythmJudgeLevel: not null, TargetMode: GameMode mode }
                ? entry with { Definition = entry.Definition.ApplyLevel(RhythmJudgeRules.LabelOf(ActiveRhythmJudgeLevel(mode))) }
                : entry;

        private string? DefaultPreviewLevelUnlocked(RulesetEntry entry)
        {
            if (entry.Definition is { RhythmJudgeLevel: not null, TargetMode: GameMode mode })
                return RhythmJudgeRules.LabelOf(ActiveRhythmJudgeLevel(mode));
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
                if (RulesetLibrary.JudgesPlays(selected.Id)) stops.Add(FocusSelect);
                if (!RulesetLibrary.IsRhythmJudgeId(selected.Id))
                {
                    stops.Add(FocusEdit);
                    stops.Add(FocusClone);
                }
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
            "ERR_RULESET_IMPORT_NOT_FOUND" => Texts.Rulesets.FileMissing(),
            "ERR_RULESET_IMPORT_SIZE_INVALID" => Texts.Rulesets.FileSizeInvalid(),
            "ERR_RULESET_IMPORT_SYMLINK_REJECTED" => Texts.Rulesets.FileLinkRefused(),
            "ERR_RULESET_IMPORT_TRAVERSAL" or "ERR_RULESET_IMPORT_PATH_INVALID" => Texts.Rulesets.FilePathRefused(),
            "ERR_RULESET_IMPORT_INVALID_JSON" => Texts.Rulesets.FileUnreadable(),
            "ERR_RULESET_IMPORT_VALIDATION_FAILED" => Texts.Rulesets.FileValuesInvalid(),
            _ => Texts.Rulesets.FileAddFailed()
        };
    }
}
