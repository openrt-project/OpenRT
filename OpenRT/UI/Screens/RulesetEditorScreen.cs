using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using OpenRT.Beatmaps;
using OpenRT.Framework.Bindables;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.Localization;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using OpenRT.UI.Preview;
using Veldrid;
using static OpenRT.UI.Kit.KitControls;

namespace OpenRT.UI.Screens
{
    /// <summary>Dependencies the hub-and-spoke ruleset editor needs from the host game.</summary>
    public sealed record RulesetEditorEnvironment(
        RulesetLibrary Library,
        Bindable<ColourPickerMode>? ColourPickerMode = null,
        NotificationOverlay? Toasts = null,
        Action<RulesetEntry>? OnSaved = null);

    /// <summary>
    /// Hub-and-spoke custom ruleset editor operating on an isolated working clone of <see cref="CustomRulesetDefinition"/>
    /// with live reactive validation, automatic monotonic timing window clamping, safe tier duplicate/delete re-indexing,
    /// full colour picker integration, and explicit Save/Revert lifecycle.
    /// </summary>
    public sealed class RulesetEditorScreen
    {
        public const float CanvasWidth = 1920f;
        public const float CanvasHeight = 1080f;

        private sealed record DrawnFrame(RulesetEditorHits Hits, IReadOnlyList<SettingRow?> Rows, RulesetEditorSpoke Spoke)
        {
            public static DrawnFrame Empty { get; } = new(new RulesetEditorHits(), Array.Empty<SettingRow?>(), RulesetEditorSpoke.Overview);
        }

        private sealed record State(
            bool Open,
            CustomRulesetDefinition? Definition,
            CustomRulesetDefinition? PreviewDefinition,
            int SelectedLevelIndex,
            RulesetEditorSpoke Spoke,
            bool Dirty,
            bool CanSave,
            IReadOnlyList<string> ValidationMessages,
            IReadOnlyList<Item> Items,
            IReadOnlyList<SettingRow?> RowOf,
            int SelectedTier,
            int SelectedGrade,
            int SelectedLamp,
            string? OpenDropdown,
            int DropdownHighlight,
            int DropdownFirst,
            float Scroll,
            string? NoticeText,
            bool NoticeIsError,
            RulesetDialogView? Dialog,
            string? Focus,
            Vector2? Hover,
            NumberView Numbers,
            ColourPickerSnapshot? Picker);

        private const string FocusTabs = "@tabs";
        private const string FocusRevert = "@revert";
        private const string FocusSave = "@save";
        private const string FocusBack = "@back";

        private static string[] ModeLabels => new[] { Texts.Rulesets.ModeTargetAny(), Texts.Common.LaneMode(), Texts.Common.TypingMode() };
        private static string[] AccuracyKindLabels => new[] { Texts.Rulesets.AccuracyModelPoints(), Texts.Rulesets.AccuracyModelCurve() };
        private static string[] NotePriorityLabels => new[] { Texts.Rulesets.NotePriorityOldest(), Texts.Rulesets.NotePriorityClosest() };
        private static string[] HoldKindLabels => new[]
        {
            Texts.Rulesets.HoldStyleStayDown(), Texts.Rulesets.HoldStyleGradedRelease(), Texts.Rulesets.HoldStyleStartOnly()
        };
        private static string[] LampKindLabels => new[] { Texts.Rulesets.AwardRuleBreaks(), Texts.Rulesets.AwardRuleTier() };

        private readonly RulesetEditorEnvironment env;
        private readonly Action close;
        private readonly object sync = new();
        private readonly ColourPickerSession colours;
        private readonly NumberEditing numbers = new();

        private bool isOpen;
        private string? editingId;
        private CustomRulesetDefinition? originalDefinition;
        private string originalJson = "";
        private CustomRulesetDefinition? workingDefinition;
        private RulesetValidationResult validation = new(Array.Empty<RulesetValidationError>());
        // The problems of the invalid result, in words.
        private (RulesetValidationResult Of, TextSet Words, IReadOnlyList<string> Lines)? issues;
        private RulesetEditorSpoke spoke = RulesetEditorSpoke.Overview;
        private int selectedLevelIndex = -1;
        private int selectedTierIndex;
        private int selectedGradeIndex;
        private int selectedLampIndex;
        private List<CatalogEntry> entries = new();
        // The words the rows were made with, and their labels then: a row that asks for its words itself already answers in
        // newer ones.
        private TextSet? rowsWords;
        private List<string> rowLabels = new();
        private string? focus;
        private string? openDropdown;
        private int dropdownHighlight = -1;
        private int dropdownFirst;
        private float scroll;
        // Which notice shows, not its words, which are chosen when it is drawn.
        private Func<string>? noticeText;
        private bool noticeIsError;
        private bool discardDialogOpen;
        private int dialogButton;
        private (string Row, int Part, RectangleF Track)? dragging;
        private Vector2? hover;
        private volatile DrawnFrame drawn = DrawnFrame.Empty;

        public RulesetEditorScreen(RulesetEditorEnvironment environment, Action close)
        {
            env = environment ?? throw new ArgumentNullException(nameof(environment));
            this.close = close ?? throw new ArgumentNullException(nameof(close));
            var pickerMode = environment.ColourPickerMode ?? new Bindable<ColourPickerMode>(ColourPickerMode.Rgb);
            colours = new ColourPickerSession(sync, pickerMode, environment.Toasts, settle: numbers.Commit);
            numbers.ColourKept = (row, before, after) =>
            {
                if (ColourTarget.Of(row) is { } target) colours.PostValueChange(target, before, after);
            };
        }

        public FocusVisibility Visibility { get; set; } = new();
        public float SmallestTextSize { get; private set; } = float.MaxValue;

        public bool IsOpen { get { lock (sync) return isOpen; } }

        /// <summary><see cref="IsOpen"/> without the editor's lock, for a thread that must never wait: it can be a moment old.</summary>
        internal bool MayBeOpen => Volatile.Read(ref isOpen);

        /// <summary>Stands for the frame drawn last, to ask <see cref="HasDrawnDialogSince"/> about later.</summary>
        internal object LastFrame => drawn;

        /// <summary>Whether a later frame than <paramref name="frame"/> is drawn and shows the question.</summary>
        internal bool HasDrawnDialogSince(object? frame)
        {
            var now = drawn;
            return !ReferenceEquals(now, frame) && now.Hits.DialogButtons.Count > 0;
        }

        public string? EditingRulesetId { get { lock (sync) return editingId; } }
        public RulesetEditorSpoke Spoke { get { lock (sync) return spoke; } }
        public int SelectedLevelIndex { get { lock (sync) return selectedLevelIndex; } }
        public string? PreviewLevelLabel { get { lock (sync) return PreviewLevelLabelUnlocked(); } }
        public int SelectedTierIndex { get { lock (sync) return selectedTierIndex; } }
        public int SelectedGradeIndex { get { lock (sync) return selectedGradeIndex; } }
        public int SelectedLampIndex { get { lock (sync) return selectedLampIndex; } }
        public bool HasDialog { get { lock (sync) return discardDialogOpen; } }
        public bool HasOpenDropdown { get { lock (sync) return openDropdown != null; } }
        public bool HasColourPicker { get { lock (sync) return colours.IsOpen; } }
        public bool IsEditingField { get { lock (sync) return numbers.IsActive; } }
        public string? FocusedControl { get { lock (sync) return focus; } }
        public string? NoticeText { get { lock (sync) return noticeText?.Invoke(); } }
        public bool NoticeIsError { get { lock (sync) return noticeIsError; } }

        public bool IsValid { get { lock (sync) return validation.IsValid; } }
        public bool IsDirty { get { lock (sync) return workingDefinition != null && !string.Equals(workingDefinition.ToJson(), originalJson, StringComparison.Ordinal); } }
        public bool CanSave { get { lock (sync) return isOpen && workingDefinition != null && validation.IsValid; } }

        public RulesetValidationResult ValidationResult { get { lock (sync) return validation; } }
        public IReadOnlyList<string> ValidationMessages { get { lock (sync) return IssuesUnlocked(); } }

        /// <summary>Returns a deep copy of the current working definition, or null when closed.</summary>
        public CustomRulesetDefinition? GetWorkingClone()
        {
            lock (sync) return workingDefinition?.Clone();
        }

        /// <summary>Returns the working definition scaled by the currently selected preview strictness level.</summary>
        public CustomRulesetDefinition? GetPreviewDefinition()
        {
            lock (sync) return BuildPreviewDefinitionUnlocked();
        }

        // ---------------------------------------------------------------- lifecycle

        /// <summary>Opens the editor on an editable custom ruleset. Built-in rulesets cannot be edited directly.</summary>
        public bool Open(string customRulesetId)
        {
            if (!env.Library.TryGetById(customRulesetId, out var entry) || entry.IsBuiltIn)
                return false;

            lock (sync)
            {
                colours.Keep();
                numbers.Commit();
                // An offered undo writes by position into the copy being edited, so it goes whenever that copy does, or an entry is
                // removed or moved.
                colours.Withdraw();
                isOpen = true;
                editingId = entry.Id;
                originalDefinition = entry.Definition.Clone();
                originalJson = originalDefinition.ToJson();
                workingDefinition = entry.Definition.Clone();
                spoke = RulesetEditorSpoke.Overview;
                selectedLevelIndex = workingDefinition.Levels is { Count: > 0 } ? 0 : -1;
                selectedTierIndex = 0;
                selectedGradeIndex = 0;
                selectedLampIndex = 0;
                openDropdown = null;
                dropdownHighlight = -1;
                dropdownFirst = 0;
                scroll = 0f;
                noticeText = null;
                noticeIsError = false;
                discardDialogOpen = false;
                dialogButton = 0;
                dragging = null;
                hover = null;
                RevalidateAndRebuildUnlocked();
                focus = FirstRowLabelUnlocked() ?? FocusBack;
            }
            return true;
        }

        /// <summary>Clones <paramref name="sourceId"/> (built-in or custom) and opens the editor on the new copy.</summary>
        public RulesetEntry? OpenCloneOf(string sourceId, string? newName = null)
        {
            // The library says what is wrong with a ruleset it does not have or cannot copy.
            var source = env.Library.TryGetById(sourceId, out var entry) ? entry.Definition : null;
            string name = !string.IsNullOrWhiteSpace(newName) ? newName : source != null ? ShippedNames.CopyNameOf(source) : sourceId;
            var cloned = env.Library.Clone(sourceId, name, source != null ? ShippedNames.DescriptionOf(source) : null);
            return Open(cloned.Id) ? cloned : null;
        }

        /// <summary>Requests closing the editor; opens an unsaved-changes confirmation dialog when dirty.</summary>
        public void RequestClose()
        {
            bool shouldClose;
            lock (sync)
            {
                if (!isOpen) return;
                colours.Keep();
                numbers.Commit();
                if (IsDirtyUnlocked())
                {
                    discardDialogOpen = true;
                    dialogButton = 0;
                    // The question can come while a list is open or a slider is held, when a settings file lands on the window.
                    openDropdown = null;
                    dragging = null;
                    shouldClose = false;
                }
                else
                {
                    colours.Withdraw();
                    isOpen = false;
                    shouldClose = true;
                }
            }
            if (shouldClose) close();
        }

        /// <summary>Closes the editor immediately without saving pending edits.</summary>
        public void Close()
        {
            bool wasOpen;
            lock (sync)
            {
                colours.Keep();
                numbers.Cancel();
                colours.Withdraw();
                wasOpen = isOpen;
                isOpen = false;
                discardDialogOpen = false;
                openDropdown = null;
                dragging = null;
            }
            if (wasOpen) close();
        }

        /// <summary>Validates and atomically saves the working clone to <see cref="RulesetLibrary"/>.</summary>
        public bool TrySave(out RulesetEntry? saved)
        {
            saved = null;
            string? id;
            CustomRulesetDefinition? toSave;
            lock (sync)
            {
                if (!isOpen || workingDefinition == null || string.IsNullOrWhiteSpace(editingId))
                    return false;
                colours.Keep();
                numbers.Commit();
                RevalidateUnlocked();
                if (!validation.IsValid)
                {
                    noticeText = null;
                    noticeIsError = true;
                    return false;
                }
                MenuClick.Ask();
                id = editingId;
                toSave = workingDefinition.Clone();
            }

            try
            {
                saved = env.Library.SaveCustom(id, toSave);
                lock (sync)
                {
                    originalDefinition = saved.Definition.Clone();
                    originalJson = originalDefinition.ToJson();
                    workingDefinition = saved.Definition.Clone();
                    noticeText = Texts.Rulesets.ChangesSaved;
                    noticeIsError = false;
                    RevalidateAndRebuildUnlocked();
                }
                env.OnSaved?.Invoke(saved);
                return true;
            }
            // Keep "||": an "or" pattern here can leave the lock held (docs/testing.md).
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is ArgumentException)
            {
                Console.WriteLine($"[WARN] ERR_RULESET_SAVE_FAILED: {id}: {ex.Message}");
                lock (sync)
                {
                    noticeText = Texts.Rulesets.SaveFailed;
                    noticeIsError = true;
                }
                return false;
            }
        }

        /// <summary>Reverts the working clone back to the last saved state.</summary>
        public void Revert()
        {
            lock (sync)
            {
                if (!isOpen || originalDefinition == null) return;
                colours.Keep();
                numbers.Cancel();
                colours.Withdraw();
                workingDefinition = originalDefinition.Clone();
                selectedLevelIndex = workingDefinition.Levels is { Count: > 0 } ? 0 : -1;
                openDropdown = null;
                discardDialogOpen = false;
                noticeText = Texts.Rulesets.ChangesReset;
                noticeIsError = false;
                RevalidateAndRebuildUnlocked();
            }
        }

        /// <summary>Switches to the hub or any spoke section.</summary>
        public void SelectSpoke(RulesetEditorSpoke next)
        {
            lock (sync)
            {
                if (!isOpen) return;
                colours.Keep();
                numbers.Commit();
                spoke = next;
                openDropdown = null;
                scroll = 0f;
                RebuildRowsUnlocked();
                focus = FirstRowLabelUnlocked() ?? FocusTabs;
            }
        }

        public void CloseDialog()
        {
            lock (sync)
            {
                discardDialogOpen = false;
                dialogButton = 0;
            }
        }

        public void CloseDropdown()
        {
            lock (sync) openDropdown = null;
        }

        public void CloseColourPicker()
        {
            lock (sync) colours.Keep();
        }

        public void ApplyPendingColour()
        {
            lock (sync) colours.ApplyPending();
        }

        public bool DropdownContains(Vector2 canvasPoint) =>
            openDropdown != null && drawn.Hits.Rows.Any(h => h.Part == HitPart.DropdownList && h.Rect.Contains(canvasPoint));

        public bool ColourPickerContains(Vector2 canvasPoint)
        {
            lock (sync) return colours.Contains(canvasPoint);
        }

        // ---------------------------------------------------------------- domain mutators

        public void SetName(string name) => Mutate(d => d.Name = name ?? "");
        public void SetAbbreviation(string? abbreviation) => Mutate(d => d.Abbreviation = string.IsNullOrEmpty(abbreviation) ? null : abbreviation.ToUpperInvariant());
        public void SetDescription(string description) => Mutate(d => d.Description = description ?? "");
        public void SetTargetMode(GameMode? mode) => Mutate(d => d.TargetMode = mode);
        public void SetDecimalPlaces(int places) => Mutate(d => d.DecimalPlaces = Math.Clamp(places, CustomRulesetDefinition.MinDecimalPlaces, CustomRulesetDefinition.MaxDecimalPlaces));

        /// <summary>Selects a preview strictness level index (<c>-1</c> for Base, or <c>0..Levels.Count-1</c>).</summary>
        public void SelectPreviewLevel(int index)
        {
            lock (sync)
            {
                if (workingDefinition == null) return;
                colours.Keep();
                numbers.Commit();
                int count = workingDefinition.Levels?.Count ?? 0;
                selectedLevelIndex = count == 0 || index < 0 ? -1 : Math.Clamp(index, 0, count - 1);
                RebuildRowsUnlocked();
            }
        }

        /// <summary>Appends a strictness level to the working definition and selects it for live UR-bar preview.</summary>
        public bool AddLevel(string? label = null, double? windowScale = null)
        {
            lock (sync)
            {
                if (workingDefinition == null) return false;
                colours.Keep();
                numbers.Commit();
                return AddLevelUnlocked(label, windowScale);
            }
        }

        /// <summary>Removes the currently selected strictness level from the working definition.</summary>
        public bool RemoveSelectedLevel()
        {
            lock (sync)
            {
                if (workingDefinition == null) return false;
                colours.Keep();
                numbers.Commit();
                return RemoveSelectedLevelUnlocked();
            }
        }

        public void SetLevelLabel(int index, string label) => Mutate(d =>
        {
            if (d.Levels == null || (uint)index >= (uint)d.Levels.Count) return;
            var list = d.Levels.ToList();
            list[index] = list[index] with { Label = label ?? "" };
            d.Levels = list;
        });

        public void SetLevelWindowScale(int index, double windowScale) => Mutate(d =>
        {
            if (!double.IsFinite(windowScale) || d.Levels == null || (uint)index >= (uint)d.Levels.Count) return;
            double clamped = Math.Clamp(Math.Round(windowScale, 3), CustomRulesetDefinition.MinLevelWindowScale, CustomRulesetDefinition.MaxLevelWindowScale);
            var list = d.Levels.ToList();
            list[index] = list[index] with { WindowScale = clamped };
            d.Levels = list;
        });

        public void SelectTier(int index)
        {
            lock (sync)
            {
                if (workingDefinition == null || workingDefinition.Judgements.Count == 0) return;
                colours.Keep();
                numbers.Commit();
                selectedTierIndex = Math.Clamp(index, 0, workingDefinition.Judgements.Count - 1);
                RebuildRowsUnlocked();
            }
        }

        public void SetTierName(int index, string name) => Mutate(d =>
        {
            if ((uint)index >= (uint)d.Judgements.Count) return;
            d.Judgements[index].Name = name ?? "";
        });

        public void SetTierColor(int index, string colorHex) => Mutate(d =>
        {
            if ((uint)index >= (uint)d.Judgements.Count) return;
            d.Judgements[index].ColorHex = colorHex ?? "";
        });

        public void SetTierBreaksCombo(int index, bool breaksCombo) => Mutate(d =>
        {
            if ((uint)index >= (uint)d.Judgements.Count) return;
            d.Judgements[index].BreaksCombo = breaksCombo;
        });

        public void SetTierHasTimingWindow(int index, bool hasWindow) => Mutate(d =>
        {
            if ((uint)index >= (uint)d.Judgements.Count) return;
            if (!hasWindow)
            {
                d.Judgements[index].TimingWindow = null;
                return;
            }
            if (d.Judgements[index].TimingWindow.HasValue) return;
            var neighbor = FindDefaultMonotonicWindow(d.Judgements.Select(j => j.TimingWindow).ToArray(), index);
            d.Judgements[index].TimingWindow = neighbor;
        });

        /// <summary>Duplicates the selected judgment tier using <see cref="CustomRulesetDefinition.WithDuplicatedJudgement"/>.</summary>
        public bool DuplicateSelectedTier()
        {
            lock (sync)
            {
                if (workingDefinition == null || (uint)selectedTierIndex >= (uint)workingDefinition.Judgements.Count) return false;
                colours.Keep();
                numbers.Commit();
                colours.Withdraw();
                workingDefinition = workingDefinition.WithDuplicatedJudgement(selectedTierIndex,
                    ShippedNames.CopyNameOf(workingDefinition.Judgements[selectedTierIndex]));
                selectedTierIndex++;
                noticeText = null;
                RevalidateAndRebuildUnlocked();
                return true;
            }
        }

        /// <summary>
        /// Deletes the selected judgment tier using <see cref="CustomRulesetDefinition.WithoutJudgement"/>. False for a tier
        /// that has to stay (<see cref="CustomRulesetDefinition.CanRemoveJudgement"/>).
        /// </summary>
        public bool DeleteSelectedTier()
        {
            lock (sync)
            {
                if (workingDefinition == null || !workingDefinition.CanRemoveJudgement(selectedTierIndex)) return false;
                colours.Keep();
                numbers.Commit();
                colours.Withdraw();
                workingDefinition = workingDefinition.WithoutJudgement(selectedTierIndex);
                selectedTierIndex = Math.Clamp(selectedTierIndex, 0, workingDefinition.Judgements.Count - 1);
                noticeText = null;
                RevalidateAndRebuildUnlocked();
                return true;
            }
        }

        /// <summary>Sets tier <paramref name="tierIndex"/>'s early hit bound (<c>[-500, 0] ms</c>) with automatic monotonic clamping.</summary>
        public void SetTapWindowEarly(int tierIndex, double earlyMs) => Mutate(d =>
        {
            var windows = d.Judgements.Select(j => j.TimingWindow).ToArray();
            if (!ApplyMonotonicEarly(windows, tierIndex, earlyMs)) return;
            for (int i = 0; i < windows.Length; i++) d.Judgements[i].TimingWindow = windows[i];
        });

        /// <summary>Sets tier <paramref name="tierIndex"/>'s late hit bound (<c>[0, 500] ms</c>) with automatic monotonic clamping.</summary>
        public void SetTapWindowLate(int tierIndex, double lateMs) => Mutate(d =>
        {
            var windows = d.Judgements.Select(j => j.TimingWindow).ToArray();
            if (!ApplyMonotonicLate(windows, tierIndex, lateMs)) return;
            for (int i = 0; i < windows.Length; i++) d.Judgements[i].TimingWindow = windows[i];
        });

        /// <summary>Sets tier <paramref name="tierIndex"/>'s symmetric early/late bounds (<c>[-halfWidthMs, +halfWidthMs]</c>) with automatic monotonic clamping.</summary>
        public void SetTapWindowSymmetric(int tierIndex, double halfWidthMs) => Mutate(d =>
        {
            if (!double.IsFinite(halfWidthMs)) return;
            double clamped = Math.Clamp(Math.Abs(halfWidthMs), 0.0, TimingWindowBounds.MaxMs);
            var windows = d.Judgements.Select(j => j.TimingWindow).ToArray();
            bool a = ApplyMonotonicEarly(windows, tierIndex, -clamped);
            bool b = ApplyMonotonicLate(windows, tierIndex, clamped);
            if (!a && !b) return;
            for (int i = 0; i < windows.Length; i++) d.Judgements[i].TimingWindow = windows[i];
        });

        public void SetAccuracyKind(CustomAccuracyKind kind) => Mutate(d =>
        {
            d.Accuracy.Kind = kind;
            if (kind == CustomAccuracyKind.DiscretePoints
                && (d.Accuracy.PointsPerJudgement == null || d.Accuracy.PointsPerJudgement.Length != d.Judgements.Count))
            {
                int n = d.Judgements.Count;
                var pts = new double[n];
                for (int i = 0; i < n; i++)
                    pts[i] = i == n - 1 ? 0.0 : Math.Round(100.0 * (n - 1 - i) / Math.Max(1, n - 1), 2);
                d.Accuracy.PointsPerJudgement = pts;
            }
        });

        public void SetContinuousJudgeLevel(int level) => Mutate(d => d.Accuracy.JudgeLevel = JudgeLevels.Clamp(level));

        public void SetDiscretePoints(int tierIndex, double points) => Mutate(d =>
        {
            if (d.Accuracy.PointsPerJudgement == null || d.Accuracy.PointsPerJudgement.Length != d.Judgements.Count)
                d.Accuracy.PointsPerJudgement = new double[d.Judgements.Count];
            if ((uint)tierIndex >= (uint)d.Accuracy.PointsPerJudgement.Length) return;
            d.Accuracy.PointsPerJudgement[tierIndex] = double.IsFinite(points) ? Math.Round(points, 3) : 0.0;
        });

        public void SetNotePriority(CustomNotePriority priority) => Mutate(d => d.HitMechanics.NotePriority = priority);

        public void SetGhostTapJudgement(int? tierIndex) => Mutate(d =>
        {
            if (tierIndex is int idx && idx >= 0 && idx < d.Judgements.Count)
                d.HitMechanics.GhostTapJudgement = idx;
            else
                d.HitMechanics.GhostTapJudgement = null;
        });

        public void SetHoldKind(CustomHoldKind kind) => Mutate(d =>
        {
            d.HoldMechanics.Kind = kind;
            int n = d.Judgements.Count;
            d.HoldMechanics.DroppedJudgement = Math.Clamp(d.HoldMechanics.DroppedJudgement, 0, Math.Max(0, n - 1));
            d.HoldMechanics.OverheldJudgement = Math.Clamp(d.HoldMechanics.OverheldJudgement, 0, Math.Max(0, n - 1));
            if (kind == CustomHoldKind.JudgeReleasesSeparately
                && (d.HoldMechanics.ReleaseWindows == null || d.HoldMechanics.ReleaseWindows.Length != n))
            {
                var rel = new TimingWindowBounds?[n];
                for (int i = 0; i < n; i++)
                {
                    if (d.Judgements[i].TimingWindow is TimingWindowBounds w)
                    {
                        rel[i] = new TimingWindowBounds(
                            Math.Clamp(Math.Round(w.EarlyMs * 1.5, 2), TimingWindowBounds.MinMs, 0.0),
                            Math.Clamp(Math.Round(w.LateMs * 1.5, 2), 0.0, TimingWindowBounds.MaxMs));
                    }
                }
                d.HoldMechanics.ReleaseWindows = rel;
            }
        });

        public void SetHoldReleaseGraceMs(double graceMs) => Mutate(d =>
        {
            if (!double.IsFinite(graceMs)) return;
            d.HoldMechanics.ReleaseGraceMs = Math.Clamp(Math.Round(graceMs, 2), 0.0, TimingWindowBounds.MaxMs);
        });

        public void SetHoldDroppedJudgement(int tierIndex) => Mutate(d =>
        {
            if ((uint)tierIndex < (uint)d.Judgements.Count) d.HoldMechanics.DroppedJudgement = tierIndex;
        });

        public void SetHoldOverheldJudgement(int tierIndex) => Mutate(d =>
        {
            if ((uint)tierIndex < (uint)d.Judgements.Count) d.HoldMechanics.OverheldJudgement = tierIndex;
        });

        public void SetReleaseWindowEarly(int tierIndex, double earlyMs) => Mutate(d =>
        {
            if (d.HoldMechanics.ReleaseWindows == null || d.HoldMechanics.ReleaseWindows.Length != d.Judgements.Count) return;
            ApplyMonotonicEarly(d.HoldMechanics.ReleaseWindows, tierIndex, earlyMs);
        });

        public void SetReleaseWindowLate(int tierIndex, double lateMs) => Mutate(d =>
        {
            if (d.HoldMechanics.ReleaseWindows == null || d.HoldMechanics.ReleaseWindows.Length != d.Judgements.Count) return;
            ApplyMonotonicLate(d.HoldMechanics.ReleaseWindows, tierIndex, lateMs);
        });

        public void SetMinesEnabled(bool enabled) => Mutate(d => d.MineMechanics.Enabled = enabled);
        public void SetMineHitWindowMs(double ms) => Mutate(d =>
        {
            if (!double.IsFinite(ms)) return;
            d.MineMechanics.HitWindowMs = Math.Clamp(Math.Round(ms, 2), 0.0, TimingWindowBounds.MaxMs);
        });
        public void SetMinePenaltyPoints(double penalty) => Mutate(d => d.MineMechanics.PenaltyPoints = Math.Min(0.0, double.IsFinite(penalty) ? Math.Round(penalty, 3) : 0.0));
        public void SetMineBreaksCombo(bool breaksCombo) => Mutate(d => d.MineMechanics.BreaksCombo = breaksCombo);

        public void SelectGrade(int index)
        {
            lock (sync)
            {
                if (workingDefinition == null || workingDefinition.Grades.Count == 0) return;
                colours.Keep();
                numbers.Commit();
                selectedGradeIndex = Math.Clamp(index, 0, workingDefinition.Grades.Count - 1);
                RebuildRowsUnlocked();
            }
        }

        public void AddGrade() => Mutate(d =>
        {
            d.Grades.Add(new CustomGradeThreshold { Name = "S", MinAccuracy = 95.0, ColorHex = DefaultColours.Marvelous });
            selectedGradeIndex = d.Grades.Count - 1;
        });

        public void DeleteSelectedGrade() => Mutate(d =>
        {
            if (d.Grades.Count == 0 || (uint)selectedGradeIndex >= (uint)d.Grades.Count) return;
            colours.Withdraw();
            d.Grades.RemoveAt(selectedGradeIndex);
            selectedGradeIndex = Math.Clamp(selectedGradeIndex, 0, Math.Max(0, d.Grades.Count - 1));
        });

        public void SetGradeName(int index, string name) => Mutate(d =>
        {
            if ((uint)index < (uint)d.Grades.Count) d.Grades[index].Name = name ?? "";
        });

        public void SetGradeMinAccuracy(int index, double minAccuracy) => Mutate(d =>
        {
            if (!double.IsFinite(minAccuracy)) return;
            if ((uint)index < (uint)d.Grades.Count)
                d.Grades[index].MinAccuracy = Math.Clamp(Math.Round(minAccuracy, 4), 0.0, 100.0);
        });

        public void SetGradeColor(int index, string colorHex) => Mutate(d =>
        {
            if ((uint)index < (uint)d.Grades.Count) d.Grades[index].ColorHex = colorHex ?? "";
        });

        public void SelectLamp(int index)
        {
            lock (sync)
            {
                if (workingDefinition == null || workingDefinition.Lamps.Count == 0) return;
                colours.Keep();
                numbers.Commit();
                selectedLampIndex = Math.Clamp(index, 0, workingDefinition.Lamps.Count - 1);
                RebuildRowsUnlocked();
            }
        }

        public void AddLamp() => Mutate(d =>
        {
            d.Lamps.Add(new CustomLampRule
            {
                Name = "FC",
                ColorHex = DefaultColours.Good,
                Kind = LampRuleKind.ComboBreaksAtMost,
                Threshold = 0,
                JudgementIndex = 0
            });
            selectedLampIndex = d.Lamps.Count - 1;
        });

        public void DeleteSelectedLamp() => Mutate(d =>
        {
            if (d.Lamps.Count == 0 || (uint)selectedLampIndex >= (uint)d.Lamps.Count) return;
            colours.Withdraw();
            d.Lamps.RemoveAt(selectedLampIndex);
            selectedLampIndex = Math.Clamp(selectedLampIndex, 0, Math.Max(0, d.Lamps.Count - 1));
        });

        public void SetLampName(int index, string name) => Mutate(d =>
        {
            if ((uint)index < (uint)d.Lamps.Count) d.Lamps[index].Name = name ?? "";
        });

        public void SetLampKind(int index, LampRuleKind kind) => Mutate(d =>
        {
            if ((uint)index < (uint)d.Lamps.Count)
            {
                d.Lamps[index].Kind = kind;
                d.Lamps[index].JudgementIndex = Math.Clamp(d.Lamps[index].JudgementIndex, 0, Math.Max(0, d.Judgements.Count - 1));
            }
        });

        public void SetLampThreshold(int index, int threshold) => Mutate(d =>
        {
            if ((uint)index < (uint)d.Lamps.Count) d.Lamps[index].Threshold = Math.Max(0, threshold);
        });

        public void SetLampJudgementIndex(int index, int tierIndex) => Mutate(d =>
        {
            if ((uint)index < (uint)d.Lamps.Count && (uint)tierIndex < (uint)d.Judgements.Count)
                d.Lamps[index].JudgementIndex = tierIndex;
        });

        public void SetLampColor(int index, string colorHex) => Mutate(d =>
        {
            if ((uint)index < (uint)d.Lamps.Count) d.Lamps[index].ColorHex = colorHex ?? "";
        });

        /// <summary>Sorts grades ascending by accuracy and lamps from loosest to strictest via <see cref="CustomRulesetDefinition.WithSortedGradesAndLamps"/>.</summary>
        public void SortGradesAndLamps()
        {
            lock (sync)
            {
                if (workingDefinition == null) return;
                colours.Keep();
                numbers.Commit();
                colours.Withdraw();
                workingDefinition = workingDefinition.WithSortedGradesAndLamps();
                noticeText = Texts.Rulesets.RewardsOrdered;
                noticeIsError = false;
                RevalidateAndRebuildUnlocked();
            }
        }

        // ---------------------------------------------------------------- monotonic clamping

        internal static bool ApplyMonotonicEarly(TimingWindowBounds?[] windows, int index, double earlyMs)
        {
            if (!double.IsFinite(earlyMs) || (uint)index >= (uint)windows.Length || windows[index] is not TimingWindowBounds current)
                return false;

            double clamped = Math.Clamp(Math.Round(earlyMs, 2), TimingWindowBounds.MinMs, 0.0);
            windows[index] = current with { EarlyMs = clamped };

            // Tighter tiers (j < index) cannot extend earlier (more negative) than tier[index].
            for (int j = index - 1; j >= 0; j--)
            {
                if (windows[j] is TimingWindowBounds inner && inner.EarlyMs < clamped)
                    windows[j] = inner with { EarlyMs = clamped };
            }

            // Wider tiers (j > index) must enclose tier[index] (EarlyMs <= clamped).
            for (int j = index + 1; j < windows.Length; j++)
            {
                if (windows[j] is TimingWindowBounds outer && outer.EarlyMs > clamped)
                    windows[j] = outer with { EarlyMs = clamped };
            }

            return true;
        }

        internal static bool ApplyMonotonicLate(TimingWindowBounds?[] windows, int index, double lateMs)
        {
            if (!double.IsFinite(lateMs) || (uint)index >= (uint)windows.Length || windows[index] is not TimingWindowBounds current)
                return false;

            double clamped = Math.Clamp(Math.Round(lateMs, 2), 0.0, TimingWindowBounds.MaxMs);
            windows[index] = current with { LateMs = clamped };

            // Tighter tiers (j < index) cannot extend later than tier[index].
            for (int j = index - 1; j >= 0; j--)
            {
                if (windows[j] is TimingWindowBounds inner && inner.LateMs > clamped)
                    windows[j] = inner with { LateMs = clamped };
            }

            // Wider tiers (j > index) must enclose tier[index] (LateMs >= clamped).
            for (int j = index + 1; j < windows.Length; j++)
            {
                if (windows[j] is TimingWindowBounds outer && outer.LateMs < clamped)
                    windows[j] = outer with { LateMs = clamped };
            }

            return true;
        }

        private static TimingWindowBounds FindDefaultMonotonicWindow(TimingWindowBounds?[] windows, int index)
        {
            TimingWindowBounds? inner = null;
            for (int j = index - 1; j >= 0; j--)
            {
                if (windows[j] is TimingWindowBounds w) { inner = w; break; }
            }
            TimingWindowBounds? outer = null;
            for (int j = index + 1; j < windows.Length; j++)
            {
                if (windows[j] is TimingWindowBounds w) { outer = w; break; }
            }

            if (inner is TimingWindowBounds a && outer is TimingWindowBounds b)
                return new TimingWindowBounds(Math.Round((a.EarlyMs + b.EarlyMs) * 0.5, 2), Math.Round((a.LateMs + b.LateMs) * 0.5, 2));
            if (inner is TimingWindowBounds lo)
                return new TimingWindowBounds(Math.Max(TimingWindowBounds.MinMs, lo.EarlyMs - 30.0), Math.Min(TimingWindowBounds.MaxMs, lo.LateMs + 30.0));
            if (outer is TimingWindowBounds hi)
                return new TimingWindowBounds(Math.Round(hi.EarlyMs * 0.5, 2), Math.Round(hi.LateMs * 0.5, 2));
            return TimingWindowBounds.Symmetric(45.0);
        }

        // ---------------------------------------------------------------- row builders

        private void Mutate(Action<CustomRulesetDefinition> edit)
        {
            lock (sync)
            {
                if (workingDefinition == null) return;
                edit(workingDefinition);
                noticeText = null;
                RevalidateAndRebuildUnlocked();
            }
        }

        private void RevalidateUnlocked()
        {
            if (workingDefinition == null)
            {
                validation = new RulesetValidationResult(Array.Empty<RulesetValidationError>());
                return;
            }
            validation = workingDefinition.Validate();
        }

        // Worded when asked for, and kept only while the result and the words they were made from are the ones in use: every
        // frame asks.
        private IReadOnlyList<string> IssuesUnlocked()
        {
            if (validation.IsValid) return Array.Empty<string>();
            var words = TextStore.Current;
            if (issues is not { } kept || !ReferenceEquals(kept.Of, validation) || !ReferenceEquals(kept.Words, words))
            {
                issues = kept = (validation, words, validation.Errors.Select(RulesetVisualMath.FormatValidationMessage).Distinct().ToList());
            }
            return kept.Lines;
        }

        private void RevalidateAndRebuildUnlocked()
        {
            RevalidateUnlocked();
            RebuildRowsUnlocked();
        }

        // The words in use have changed: an open field or picker keeps what it holds, and the rows are made again.
        private void RewordRowsUnlocked()
        {
            colours.Keep();
            numbers.Commit();
            RebuildRowsUnlocked();
        }

        // A row is made with its words, which also identify it. The first rebuild after the words change moves the focus and an
        // open list to the row at the same place. That rebuild can be the one that ends an edit, before any frame is drawn.
        private void RebuildRowsUnlocked()
        {
            var wordsBefore = rowsWords;
            var labelsBefore = rowLabels;
            rowsWords = TextStore.Current;
            entries = new List<CatalogEntry>();
            if (workingDefinition == null) return;

            var def = workingDefinition;
            int lvlCount = def.Levels?.Count ?? 0;
            selectedLevelIndex = lvlCount == 0 || selectedLevelIndex < 0 ? -1 : Math.Clamp(selectedLevelIndex, 0, lvlCount - 1);
            selectedTierIndex = def.Judgements.Count > 0 ? Math.Clamp(selectedTierIndex, 0, def.Judgements.Count - 1) : 0;
            selectedGradeIndex = def.Grades.Count > 0 ? Math.Clamp(selectedGradeIndex, 0, def.Grades.Count - 1) : 0;
            selectedLampIndex = def.Lamps.Count > 0 ? Math.Clamp(selectedLampIndex, 0, def.Lamps.Count - 1) : 0;

            switch (spoke)
            {
                case RulesetEditorSpoke.Overview:
                    BuildOverviewRowsUnlocked(def);
                    break;
                case RulesetEditorSpoke.Judgments:
                    BuildJudgmentsRowsUnlocked(def);
                    break;
                case RulesetEditorSpoke.TimingWindows:
                    BuildTimingWindowsRowsUnlocked(def);
                    break;
                case RulesetEditorSpoke.AccuracyAndMechanics:
                    BuildAccuracyAndMechanicsRowsUnlocked(def);
                    break;
                case RulesetEditorSpoke.GradesAndLamps:
                    BuildGradesAndLampsRowsUnlocked(def);
                    break;
            }

            rowLabels = entries.OfType<SettingRow>().Select(r => r.Label).ToList();
            if (ReferenceEquals(wordsBefore, rowsWords)) return;
            focus = RewordedRows.SameRow(focus, labelsBefore, rowLabels);
            openDropdown = RewordedRows.SameRow(openDropdown, labelsBefore, rowLabels);
        }

        private TextFieldRow BoundTextRow(string label, string description, string current, string placeholder, int maxLength, Action<string> apply)
        {
            var bindable = new Bindable<string>(current ?? "");
            bindable.ValueChanged += e => apply(e.NewValue ?? "");
            return new TextFieldRow(label, description, bindable, placeholder, maxLength);
        }

        private void BuildOverviewRowsUnlocked(CustomRulesetDefinition def)
        {
            entries.Add(new HeadingEntry(Texts.Rulesets.DetailsHeading()));
            entries.Add(BoundTextRow(Texts.Rulesets.RulesetName(), Texts.Rulesets.RulesetNameDescription(), def.Name, Texts.Rulesets.RulesetNamePlaceholder(), 64, SetName));
            entries.Add(BoundTextRow(Texts.Rulesets.ShortBadge(), Texts.Rulesets.ShortBadgeDescription(), def.Abbreviation ?? "", ShippedNames.BadgeOf(def), CustomRulesetDefinition.MaxAbbreviationLength, SetAbbreviation));
            entries.Add(BoundTextRow(Texts.Rulesets.AboutField(), Texts.Rulesets.AboutFieldDescription(), def.Description, Texts.Rulesets.AboutFieldPlaceholder(), 160, SetDescription));
            entries.Add(new DropdownRow(
                Texts.Rulesets.ModeTarget(),
                Texts.Rulesets.ModeTargetDescription(),
                () => ModeLabels,
                () => def.TargetMode switch { GameMode.Vsrg => 1, GameMode.Typing => 2, _ => 0 },
                i => SetTargetMode(i switch { 1 => GameMode.Vsrg, 2 => GameMode.Typing, _ => null })));
            entries.Add(new SliderRow(
                Texts.Rulesets.AccuracyDecimals(),
                Texts.Rulesets.AccuracyDecimalsDescription(),
                new SliderPart(
                    CustomRulesetDefinition.MinDecimalPlaces,
                    CustomRulesetDefinition.MaxDecimalPlaces,
                    1.0,
                    () => def.DecimalPlaces,
                    v => SetDecimalPlaces((int)Math.Round(v)),
                    v => $"{(int)Math.Round(v)}",
                    NumberEntry.Plain)));

            if (def.Levels is { Count: > 0 } lvls && selectedLevelIndex >= 0 && selectedLevelIndex < lvls.Count)
            {
                int li = selectedLevelIndex;
                var lvl = lvls[li];
                entries.Add(new HeadingEntry(Texts.Rulesets.LevelHeading(li + 1, lvls.Count)));
                entries.Add(BoundTextRow(Texts.Rulesets.LevelLabel(), Texts.Rulesets.LevelLabelDescription(), lvl.Label, Texts.Rulesets.LevelLabelPlaceholder(), CustomRulesetDefinition.MaxLevelLabelLength, v => SetLevelLabel(li, v)));
                entries.Add(new SliderRow(
                    Texts.Rulesets.LevelScale(),
                    Texts.Rulesets.LevelScaleDescription(),
                    new SliderPart(
                        0.10,
                        2.00,
                        0.05,
                        () => workingDefinition?.Levels != null && li < workingDefinition.Levels.Count ? workingDefinition.Levels[li].WindowScale : 1.0,
                        v => SetLevelWindowScale(li, v),
                        v => Texts.Rulesets.LevelScaleValue(v.ToString("0.##", CultureInfo.InvariantCulture)),
                        NumberEntry.Multiplier)));
            }
        }

        private void BuildJudgmentsRowsUnlocked(CustomRulesetDefinition def)
        {
            if (def.Judgements.Count == 0) return;
            int idx = selectedTierIndex;
            var tier = def.Judgements[idx];

            entries.Add(new HeadingEntry(Texts.Rulesets.TierHeading(idx + 1, def.Judgements.Count)));
            string about = idx == def.Judgements.Count - 1 ? Texts.Rulesets.LastTierDescription() : Texts.Rulesets.TierNameDescription();
            entries.Add(BoundTextRow(Texts.Rulesets.TierName(), about, tier.Name, Texts.Rulesets.TierNamePlaceholder(), 32, v => SetTierName(idx, v)));
            entries.Add(new ColourFieldRow(
                Texts.Rulesets.TierColour(),
                () => RulesetVisualMath.ParseHex(def.Judgements[idx].ColorHex, Colour4.White),
                c => SetTierColor(idx, HexColour.Format(c)),
                describe: Texts.Rulesets.TierColourDescription));
            entries.Add(new StateToggleRow(
                Texts.Rulesets.TierComboReset(),
                () => def.Judgements[idx].BreaksCombo,
                v => SetTierBreaksCombo(idx, v),
                description: Texts.Rulesets.TierComboResetDescription()));
            entries.Add(new StateToggleRow(
                Texts.Rulesets.TierWindowEnabled(),
                () => def.Judgements[idx].TimingWindow.HasValue,
                v => SetTierHasTimingWindow(idx, v),
                description: Texts.Rulesets.TierWindowEnabledDescription()));
        }

        private void BuildTimingWindowsRowsUnlocked(CustomRulesetDefinition def)
        {
            entries.Add(new HeadingEntry(Texts.Rulesets.WindowsHeading()));
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < def.Judgements.Count; i++)
            {
                int tierIdx = i;
                var tier = def.Judgements[i];
                if (tier.TimingWindow is not TimingWindowBounds) continue;

                string baseLabel = string.IsNullOrWhiteSpace(tier.Name) ? Texts.Rulesets.TierUnnamed(i + 1) : tier.Name;
                string label = seen.Add(baseLabel) ? baseLabel : Texts.Rulesets.TierRepeated(baseLabel, i + 1);

                var earlyPart = new SliderPart(
                    TimingWindowBounds.MinMs,
                    0.0,
                    1.0,
                    () => def.Judgements[tierIdx].TimingWindow?.EarlyMs ?? 0.0,
                    v => SetTapWindowEarly(tierIdx, v),
                    Milliseconds,
                    NumberEntry.Milliseconds);

                var latePart = new SliderPart(
                    0.0,
                    TimingWindowBounds.MaxMs,
                    1.0,
                    () => def.Judgements[tierIdx].TimingWindow?.LateMs ?? 0.0,
                    v => SetTapWindowLate(tierIdx, v),
                    LateMilliseconds,
                    NumberEntry.Milliseconds,
                    Milliseconds);

                entries.Add(new MiniSlidersRow(label, Texts.Rulesets.WindowSlidersExplanation(), new[] { earlyPart, latePart }));
            }
        }

        private void BuildAccuracyAndMechanicsRowsUnlocked(CustomRulesetDefinition def)
        {
            entries.Add(new HeadingEntry(Texts.Common.HitAccuracy()));
            entries.Add(new DropdownRow(
                Texts.Rulesets.AccuracyModel(),
                Texts.Rulesets.AccuracyModelDescription(),
                () => AccuracyKindLabels,
                () => def.Accuracy.Kind == CustomAccuracyKind.ContinuousCurve ? 1 : 0,
                i => SetAccuracyKind(i == 1 ? CustomAccuracyKind.ContinuousCurve : CustomAccuracyKind.DiscretePoints)));

            if (def.Accuracy.Kind == CustomAccuracyKind.ContinuousCurve)
            {
                entries.Add(new SliderRow(
                    Texts.Rulesets.CurveStrictness(),
                    Texts.Rulesets.CurveStrictnessDescription(),
                    new SliderPart(
                        JudgeLevels.Min,
                        JudgeLevels.Max,
                        1.0,
                        () => def.Accuracy.JudgeLevel,
                        v => SetContinuousJudgeLevel((int)Math.Round(v)),
                        v => JudgeLevels.LabelOf((int)Math.Round(v)),
                        NumberEntry.Plain,
                        v => $"{(int)Math.Round(v)}")));
            }
            else
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < def.Judgements.Count; i++)
                {
                    int tierIdx = i;
                    string baseName = string.IsNullOrWhiteSpace(def.Judgements[i].Name) ? Texts.Rulesets.TierUnnamed(i + 1) : def.Judgements[i].Name;
                    string label = Texts.Rulesets.TierWeight(seen.Add(baseName) ? baseName : Texts.Rulesets.TierRepeated(baseName, i + 1));
                    entries.Add(new SliderRow(
                        label,
                        Texts.Rulesets.TierWeightDescription(),
                        new SliderPart(
                            -500.0,
                            500.0,
                            1.0,
                            () => def.Accuracy.PointsPerJudgement != null && tierIdx < def.Accuracy.PointsPerJudgement.Length ? def.Accuracy.PointsPerJudgement[tierIdx] : 0.0,
                            v => SetDiscretePoints(tierIdx, v),
                            v => v.ToString("0.##", CultureInfo.InvariantCulture),
                            NumberEntry.Plain)));
                }
            }

            entries.Add(new HeadingEntry(Texts.Rulesets.PressRulesHeading()));
            entries.Add(new DropdownRow(
                Texts.Rulesets.NotePriority(),
                Texts.Rulesets.NotePriorityDescription(),
                () => NotePriorityLabels,
                () => def.HitMechanics.NotePriority == CustomNotePriority.Nearest ? 1 : 0,
                i => SetNotePriority(i == 1 ? CustomNotePriority.Nearest : CustomNotePriority.EarliestWithLock)));

            var ghostOptions = new List<string>(def.Judgements.Count + 1) { Texts.Common.SwitchOff() };
            for (int i = 0; i < def.Judgements.Count; i++)
                ghostOptions.Add(string.IsNullOrWhiteSpace(def.Judgements[i].Name) ? Texts.Rulesets.TierUnnamed(i + 1) : def.Judgements[i].Name);

            entries.Add(new DropdownRow(
                Texts.Rulesets.StrayPressPenalty(),
                Texts.Rulesets.StrayPressPenaltyDescription(),
                () => ghostOptions,
                () => def.HitMechanics.GhostTapJudgement is int g && g >= 0 && g < def.Judgements.Count ? g + 1 : 0,
                i => SetGhostTapJudgement(i <= 0 ? null : i - 1)));

            entries.Add(new HeadingEntry(Texts.Rulesets.HoldsLabel()));
            entries.Add(new DropdownRow(
                Texts.Rulesets.HoldStyle(),
                Texts.Rulesets.HoldStyleDescription(),
                () => HoldKindLabels,
                () => (int)def.HoldMechanics.Kind,
                i => SetHoldKind((CustomHoldKind)Math.Clamp(i, 0, 2))));

            var tierLabels = Enumerable.Range(0, def.Judgements.Count)
                .Select(i => string.IsNullOrWhiteSpace(def.Judgements[i].Name) ? Texts.Rulesets.TierUnnamed(i + 1) : def.Judgements[i].Name)
                .ToList();

            if (def.HoldMechanics.Kind != CustomHoldKind.JudgeReleasesSeparately)
            {
                entries.Add(new SliderRow(
                    Texts.Rulesets.EarlyReleaseAllowance(),
                    Texts.Rulesets.EarlyReleaseAllowanceDescription(),
                    new SliderPart(
                        0.0,
                        TimingWindowBounds.MaxMs,
                        1.0,
                        () => def.HoldMechanics.ReleaseGraceMs,
                        SetHoldReleaseGraceMs,
                        Milliseconds,
                        NumberEntry.Milliseconds)));
            }

            if (def.HoldMechanics.Kind != CustomHoldKind.OnlyRequireHold)
            {
                entries.Add(new DropdownRow(
                    Texts.Rulesets.EarlyReleaseJudgment(),
                    Texts.Rulesets.EarlyReleaseJudgmentDescription(),
                    () => tierLabels,
                    () => Math.Clamp(def.HoldMechanics.DroppedJudgement, 0, Math.Max(0, tierLabels.Count - 1)),
                    SetHoldDroppedJudgement));
                entries.Add(new DropdownRow(
                    Texts.Rulesets.LateReleaseJudgment(),
                    Texts.Rulesets.LateReleaseJudgmentDescription(),
                    () => tierLabels,
                    () => Math.Clamp(def.HoldMechanics.OverheldJudgement, 0, Math.Max(0, tierLabels.Count - 1)),
                    SetHoldOverheldJudgement));
            }

            if (def.HoldMechanics.Kind == CustomHoldKind.JudgeReleasesSeparately && def.HoldMechanics.ReleaseWindows is { Length: > 0 } relWin)
            {
                var seenRel = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < def.Judgements.Count && i < relWin.Length; i++)
                {
                    if (relWin[i] is not TimingWindowBounds) continue;
                    int tierIdx = i;
                    string baseName = string.IsNullOrWhiteSpace(def.Judgements[i].Name) ? Texts.Rulesets.TierUnnamed(i + 1) : def.Judgements[i].Name;
                    string label = Texts.Rulesets.ReleaseRow(seenRel.Add(baseName) ? baseName : Texts.Rulesets.TierRepeated(baseName, i + 1));
                    var earlyPart = new SliderPart(
                        TimingWindowBounds.MinMs,
                        0.0,
                        1.0,
                        () => def.HoldMechanics.ReleaseWindows?[tierIdx]?.EarlyMs ?? 0.0,
                        v => SetReleaseWindowEarly(tierIdx, v),
                        Milliseconds,
                        NumberEntry.Milliseconds);
                    var latePart = new SliderPart(
                        0.0,
                        TimingWindowBounds.MaxMs,
                        1.0,
                        () => def.HoldMechanics.ReleaseWindows?[tierIdx]?.LateMs ?? 0.0,
                        v => SetReleaseWindowLate(tierIdx, v),
                        LateMilliseconds,
                        NumberEntry.Milliseconds,
                        Milliseconds);
                    entries.Add(new MiniSlidersRow(label, Texts.Rulesets.ReleaseSlidersExplanation(), new[] { earlyPart, latePart }));
                }
            }

            entries.Add(new HeadingEntry(Texts.Rulesets.MinesLabel()));
            entries.Add(new StateToggleRow(
                Texts.Rulesets.MinesEnabled(),
                () => def.MineMechanics.Enabled,
                SetMinesEnabled,
                description: Texts.Rulesets.MinesEnabledDescription()));
            entries.Add(new SliderRow(
                Texts.Rulesets.MineWindow(),
                Texts.Rulesets.MineWindowDescription(),
                new SliderPart(
                    0.0,
                    TimingWindowBounds.MaxMs,
                    1.0,
                    () => def.MineMechanics.HitWindowMs,
                    SetMineHitWindowMs,
                    Milliseconds,
                    NumberEntry.Milliseconds),
                enabled: () => def.MineMechanics.Enabled));
            entries.Add(new SliderRow(
                Texts.Rulesets.MinePenalty(),
                Texts.Rulesets.MinePenaltyDescription(),
                new SliderPart(
                    -500.0,
                    0.0,
                    1.0,
                    () => def.MineMechanics.PenaltyPoints,
                    SetMinePenaltyPoints,
                    v => v.ToString("0.##", CultureInfo.InvariantCulture),
                    NumberEntry.Plain),
                enabled: () => def.MineMechanics.Enabled));
            entries.Add(new StateToggleRow(
                Texts.Rulesets.MineComboReset(),
                () => def.MineMechanics.BreaksCombo,
                SetMineBreaksCombo,
                enabled: () => def.MineMechanics.Enabled,
                description: Texts.Rulesets.MineComboResetDescription()));
        }

        private void BuildGradesAndLampsRowsUnlocked(CustomRulesetDefinition def)
        {
            if (def.Grades.Count > 0)
            {
                int gi = Math.Clamp(selectedGradeIndex, 0, def.Grades.Count - 1);
                var g = def.Grades[gi];
                entries.Add(new HeadingEntry(Texts.Rulesets.GradeHeading(gi + 1, def.Grades.Count)));
                entries.Add(BoundTextRow(Texts.Rulesets.GradeName(), Texts.Rulesets.GradeNameDescription(), g.Name, Texts.Rulesets.GradeNamePlaceholder(), 16, v => SetGradeName(gi, v)));
                entries.Add(new SliderRow(
                    Texts.Rulesets.GradeMinimum(),
                    Texts.Rulesets.GradeMinimumDescription(),
                    new SliderPart(
                        0.0,
                        100.0,
                        0.1,
                        () => def.Grades[gi].MinAccuracy,
                        v => SetGradeMinAccuracy(gi, v),
                        v => Texts.Common.PercentValue(v.ToString("0.###", CultureInfo.InvariantCulture)),
                        NumberEntry.Percent)));
                entries.Add(new ColourFieldRow(
                    Texts.Rulesets.GradeColour(),
                    () => RulesetVisualMath.ParseHex(def.Grades[gi].ColorHex, Colour4.White),
                    c => SetGradeColor(gi, HexColour.Format(c)),
                    describe: Texts.Rulesets.GradeColourDescription));
            }

            if (def.Lamps.Count > 0)
            {
                int li = Math.Clamp(selectedLampIndex, 0, def.Lamps.Count - 1);
                var l = def.Lamps[li];
                var tierLabels = Enumerable.Range(0, def.Judgements.Count)
                    .Select(i => string.IsNullOrWhiteSpace(def.Judgements[i].Name) ? Texts.Rulesets.TierUnnamed(i + 1) : def.Judgements[i].Name)
                    .ToList();

                entries.Add(new HeadingEntry(Texts.Rulesets.AwardHeading(li + 1, def.Lamps.Count)));
                entries.Add(BoundTextRow(Texts.Rulesets.AwardName(), Texts.Rulesets.AwardNameDescription(), l.Name, Texts.Rulesets.AwardNamePlaceholder(), 16, v => SetLampName(li, v)));
                entries.Add(new DropdownRow(
                    Texts.Rulesets.AwardRule(),
                    Texts.Rulesets.AwardRuleDescription(),
                    () => LampKindLabels,
                    () => def.Lamps[li].Kind == LampRuleKind.JudgementAtMost ? 1 : 0,
                    i => SetLampKind(li, i == 1 ? LampRuleKind.JudgementAtMost : LampRuleKind.ComboBreaksAtMost)));
                entries.Add(new SliderRow(
                    Texts.Rulesets.AwardLimit(),
                    Texts.Rulesets.AwardLimitDescription(),
                    new SliderPart(
                        0.0,
                        100.0,
                        1.0,
                        () => def.Lamps[li].Threshold,
                        v => SetLampThreshold(li, (int)Math.Round(v)),
                        v => $"{(int)Math.Round(v)}",
                        NumberEntry.Plain)));
                if (def.Lamps[li].Kind == LampRuleKind.JudgementAtMost)
                {
                    entries.Add(new DropdownRow(
                        Texts.Rulesets.AwardTier(),
                        Texts.Rulesets.AwardTierDescription(),
                        () => tierLabels,
                        () => Math.Clamp(def.Lamps[li].JudgementIndex, 0, Math.Max(0, tierLabels.Count - 1)),
                        i => SetLampJudgementIndex(li, i)));
                }
                entries.Add(new ColourFieldRow(
                    Texts.Rulesets.AwardColour(),
                    () => RulesetVisualMath.ParseHex(def.Lamps[li].ColorHex, Colour4.White),
                    c => SetLampColor(li, HexColour.Format(c)),
                    describe: Texts.Rulesets.AwardColourDescription));
            }
        }

        private static string Milliseconds(double ms) => Texts.Common.TimeMilliseconds(ms.ToString("0.#", CultureInfo.InvariantCulture));

        private static string LateMilliseconds(double ms) => Texts.Rulesets.LateValue(ms.ToString("0.#", CultureInfo.InvariantCulture));

        // ---------------------------------------------------------------- input

        public bool HandleKey(Key key, ModifierKeys modifiers)
        {
            Action? deferred = null;
            bool handled;
            lock (sync)
            {
                if (!isOpen) return false;

                if (colours.IsOpen)
                    return colours.HandleKey(key, modifiers);

                if (discardDialogOpen)
                {
                    handled = HandleDialogKeyUnlocked(key, ref deferred);
                }
                else if (openDropdown != null)
                {
                    handled = HandleDropdownKeyUnlocked(key);
                }
                else if (numbers.IsActive && numbers.HandleKey(key, modifiers))
                {
                    handled = true;
                }
                else
                {
                    handled = HandleMainKeyUnlocked(key, modifiers, ref deferred);
                }
            }
            deferred?.Invoke();
            return handled;
        }

        public void HandleText(char character)
        {
            lock (sync)
            {
                if (!isOpen || discardDialogOpen || openDropdown != null) return;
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
                if (FindRowUnlocked(focus) is ColourFieldRow colour && HexFieldEdit.Accepts(character))
                {
                    if (numbers.BeginColour(colour)) numbers.Type(character);
                }
                else if (FindRowUnlocked(focus) is TextFieldRow textField && !char.IsControl(character))
                {
                    if (numbers.OpenText(textField)) numbers.Type(character);
                }
            }
        }

        private bool HandleDialogKeyUnlocked(Key key, ref Action? deferred)
        {
            switch (key)
            {
                case Key.Escape:
                    discardDialogOpen = false;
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
                    if (dialogButton == 1) deferred = Close;
                    else { discardDialogOpen = false; dialogButton = 0; }
                    MenuClick.Ask();
                    return true;
                default:
                    return true;
            }
        }

        private bool HandleDropdownKeyUnlocked(Key key)
        {
            var dropdown = FindRowUnlocked(openDropdown) as DropdownRow;
            int count = dropdown?.Options.Count ?? 0;
            switch (key)
            {
                case Key.Escape:
                    openDropdown = null;
                    MenuClick.Ask();
                    return true;
                case Key.Up:
                    if (count > 0) dropdownHighlight = Math.Max(0, dropdownHighlight - 1);
                    return true;
                case Key.Down:
                    if (count > 0) dropdownHighlight = Math.Min(count - 1, dropdownHighlight + 1);
                    return true;
                case Key.Enter:
                case Key.KeypadEnter:
                case Key.Space:
                    if (dropdown != null && dropdownHighlight >= 0 && dropdownHighlight < count)
                        dropdown.Select(dropdownHighlight);
                    openDropdown = null;
                    MenuClick.Ask();
                    return true;
                default:
                    return true;
            }
        }

        private bool HandleMainKeyUnlocked(Key key, ModifierKeys modifiers, ref Action? deferred)
        {
            if (modifiers.HasFlag(ModifierKeys.Control) && key == Key.S)
            {
                deferred = () => TrySave(out _);
                return true;
            }

            if (key == Key.Escape)
            {
                deferred = RequestClose;
                MenuClick.Ask();
                return true;
            }

            switch (FocusNavigator.Classify(key, modifiers))
            {
                case FocusCommand.NextSection:
                    StepSpokeUnlocked(1);
                    MenuClick.Ask();
                    return true;
                case FocusCommand.PreviousSection:
                    StepSpokeUnlocked(-1);
                    MenuClick.Ask();
                    return true;
                case FocusCommand.NextStop:
                    focus = FocusNavigator.Next(FocusOrderUnlocked(), focus ?? FocusBack, 1);
                    return true;
                case FocusCommand.PreviousStop:
                    focus = FocusNavigator.Next(FocusOrderUnlocked(), focus ?? FocusBack, -1);
                    return true;
                case FocusCommand.Activate:
                    return ActivateFocusedUnlocked(ref deferred);
            }

            var row = FindRowUnlocked(focus);
            switch (key)
            {
                case Key.Up:
                    if (focus == FocusTabs) StepSpokeUnlocked(-1);
                    else MoveRowFocusUnlocked(-1);
                    return true;
                case Key.Down:
                    if (focus == FocusTabs) StepSpokeUnlocked(1);
                    else MoveRowFocusUnlocked(1);
                    return true;
                case Key.Left when row is { Enabled: true }:
                    row.Step(-1, modifiers.HasFlag(ModifierKeys.Shift) && row.NumberCount > 1 ? 1 : 0);
                    return true;
                case Key.Right when row is { Enabled: true }:
                    row.Step(1, modifiers.HasFlag(ModifierKeys.Shift) && row.NumberCount > 1 ? 1 : 0);
                    return true;
                default:
                    return false;
            }
        }

        private bool ActivateFocusedUnlocked(ref Action? deferred)
        {
            // Save asks once the rules are known to be valid.
            MenuClick.AskIf(focus is FocusBack or FocusRevert);
            switch (focus)
            {
                case FocusBack:
                    deferred = RequestClose;
                    return true;
                case FocusRevert:
                    deferred = Revert;
                    return true;
                case FocusSave:
                    deferred = () => TrySave(out _);
                    return true;
                case FocusTabs:
                    focus = FirstRowLabelUnlocked() ?? FocusTabs;
                    return true;
            }

            if (FindRowUnlocked(focus) is not { Enabled: true } row) return false;
            MenuClick.AskIf(row is DropdownRow or ColourFieldRow);
            switch (row)
            {
                case DropdownRow dropdown:
                    openDropdown = dropdown.Label;
                    dropdownHighlight = Math.Max(0, dropdown.Selected);
                    dropdownFirst = 0;
                    return true;
                case ColourFieldRow colour:
                    OpenColourPickerUnlocked(colour, editHex: true);
                    return true;
                case TextFieldRow textField:
                    numbers.OpenText(textField);
                    return true;
                case SliderRow or MiniSlidersRow:
                    numbers.Begin(row, 0);
                    return true;
                default:
                    row.Activate();
                    return true;
            }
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

        /// <summary>Drops a drag held on the editor, as when the window loses focus and the button's release will never arrive.</summary>
        public void CancelPointer()
        {
            lock (sync)
            {
                dragging = null;
                colours.CancelPointer();
            }
        }

        public void PointerMoved(Vector2 canvasPoint)
        {
            lock (sync)
            {
                hover = canvasPoint;
                if (colours.IsOpen)
                {
                    colours.PointerMoved(canvasPoint);
                    return;
                }
                if (dragging is var (rowLabel, part, track) && FindRowUnlocked(rowLabel) is { Enabled: true } row)
                {
                    float frac = track.Width <= 0f ? 0f : Math.Clamp((canvasPoint.X - track.X) / track.Width, 0f, 1f);
                    row.SetFraction(part, frac);
                }
            }
        }

        public void PointerUp(Vector2 canvasPoint)
        {
            lock (sync)
            {
                dragging = null;
                colours.PointerUp(canvasPoint);
            }
        }

        public void Wheel(float notches)
        {
            lock (sync)
            {
                if (!isOpen || colours.IsOpen || discardDialogOpen) return;
                if (openDropdown != null)
                {
                    int count = (FindRowUnlocked(openDropdown) as DropdownRow)?.Options.Count ?? 0;
                    if (count > 0) dropdownHighlight = Math.Clamp(dropdownHighlight - (int)Math.Round(notches * 2f), 0, count - 1);
                    return;
                }
                scroll = MathF.Max(0f, scroll - notches * 64f);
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
            if (colours.IsOpen)
            {
                colours.PointerDown(point);
                return null;
            }

            if (discardDialogOpen)
            {
                if (frame.Hits.DialogButtons.Count >= 1 && frame.Hits.DialogButtons[0].Contains(point))
                {
                    discardDialogOpen = false;
                    dialogButton = 0;
                    MenuClick.Ask();
                }
                else if (frame.Hits.DialogButtons.Count >= 2 && frame.Hits.DialogButtons[1].Contains(point))
                {
                    MenuClick.Ask();
                    return Close;
                }
                return null;
            }

            if (openDropdown != null)
            {
                PressOpenDropdownUnlocked(frame, point);
                return null;
            }

            numbers.Commit();

            if (MenuClick.AskIf(frame.Hits.Back.Contains(point))) return RequestClose;
            if (MenuClick.AskIf(frame.Hits.Revert.Width > 0f && frame.Hits.Revert.Contains(point))) return Revert;
            if (frame.Hits.Save.Width > 0f && frame.Hits.Save.Contains(point)) return () => TrySave(out _);

            for (int i = 0; i < frame.Hits.Tabs.Count && i < RulesetEditorView.Spokes.Length; i++)
            {
                if (!frame.Hits.Tabs[i].Contains(point)) continue;
                MenuClick.AskIf(spoke != RulesetEditorView.Spokes[i].Spoke);
                spoke = RulesetEditorView.Spokes[i].Spoke;
                scroll = 0f;
                RebuildRowsUnlocked();
                focus = FirstRowLabelUnlocked() ?? FocusTabs;
                return null;
            }

            if (!PressSpokeHeaderUnlocked(frame.Hits, point)) PressRowUnlocked(frame, point);
            return null;
        }

        private void PressOpenDropdownUnlocked(DrawnFrame frame, Vector2 point)
        {
            for (int i = frame.Hits.Rows.Count - 1; i >= 0; i--)
            {
                var hit = frame.Hits.Rows[i];
                if (hit.Part == HitPart.Option && hit.Rect.Contains(point))
                {
                    if (FindRowUnlocked(openDropdown) is DropdownRow dropdown) dropdown.Select(hit.Sub);
                    openDropdown = null;
                    MenuClick.Ask();
                    return;
                }
                if (hit.Part == HitPart.DropdownList && hit.Rect.Contains(point)) return;
            }
            openDropdown = null;
            MenuClick.Ask();
        }

        private bool PressSpokeHeaderUnlocked(RulesetEditorHits hits, Vector2 point)
        {
            if (hits.LevelBaseChip.Width > 0f && hits.LevelBaseChip.Contains(point))
            {
                MenuClick.AskIf(selectedLevelIndex != -1);
                selectedLevelIndex = -1;
                RebuildRowsUnlocked();
                return true;
            }
            for (int i = 0; i < hits.LevelChips.Count; i++)
            {
                if (!hits.LevelChips[i].Contains(point)) continue;
                MenuClick.AskIf(selectedLevelIndex != i);
                selectedLevelIndex = i;
                RebuildRowsUnlocked();
                return true;
            }
            if (hits.LevelAdd.Width > 0f && hits.LevelAdd.Contains(point))
            {
                MenuClick.AskIf(AddLevelUnlocked(null, null));
                return true;
            }
            if (hits.LevelDelete.Width > 0f && hits.LevelDelete.Contains(point))
            {
                MenuClick.AskIf(RemoveSelectedLevelUnlocked());
                return true;
            }

            for (int i = 0; i < hits.SpokeCards.Count; i++)
            {
                if (!hits.SpokeCards[i].Contains(point)) continue;
                MenuClick.Ask();
                spoke = (RulesetEditorSpoke)(i + 1);
                scroll = 0f;
                RebuildRowsUnlocked();
                focus = FirstRowLabelUnlocked() ?? FocusTabs;
                return true;
            }

            for (int i = 0; i < hits.TierChips.Count; i++)
            {
                if (!hits.TierChips[i].Contains(point)) continue;
                MenuClick.AskIf(selectedTierIndex != i);
                selectedTierIndex = i;
                RebuildRowsUnlocked();
                return true;
            }
            if (hits.TierDuplicate.Width > 0f && hits.TierDuplicate.Contains(point))
            {
                MenuClick.AskIf(DuplicateSelectedTier());
                return true;
            }
            if (hits.TierDelete.Width > 0f && hits.TierDelete.Contains(point))
            {
                MenuClick.AskIf(DeleteSelectedTier());
                return true;
            }

            for (int i = 0; i < hits.GradeChips.Count; i++)
            {
                if (!hits.GradeChips[i].Contains(point)) continue;
                MenuClick.AskIf(selectedGradeIndex != i);
                selectedGradeIndex = i;
                RebuildRowsUnlocked();
                return true;
            }
            if (MenuClick.AskIf(hits.GradeAdd.Width > 0f && hits.GradeAdd.Contains(point))) { MutateInLock(d => { d.Grades.Add(new CustomGradeThreshold { Name = "S", MinAccuracy = 95.0, ColorHex = DefaultColours.Marvelous }); selectedGradeIndex = d.Grades.Count - 1; }); return true; }
            if (MenuClick.AskIf(hits.GradeDelete.Width > 0f && hits.GradeDelete.Contains(point))) { DeleteSelectedGrade(); return true; }
            if (MenuClick.AskIf(hits.SortGradesLamps.Width > 0f && hits.SortGradesLamps.Contains(point)))
            {
                SortGradesAndLamps();
                return true;
            }

            for (int i = 0; i < hits.LampChips.Count; i++)
            {
                if (!hits.LampChips[i].Contains(point)) continue;
                MenuClick.AskIf(selectedLampIndex != i);
                selectedLampIndex = i;
                RebuildRowsUnlocked();
                return true;
            }
            if (MenuClick.AskIf(hits.LampAdd.Width > 0f && hits.LampAdd.Contains(point))) { MutateInLock(d => { d.Lamps.Add(new CustomLampRule { Name = "FC", ColorHex = DefaultColours.Good, Kind = LampRuleKind.ComboBreaksAtMost, Threshold = 0, JudgementIndex = 0 }); selectedLampIndex = d.Lamps.Count - 1; }); return true; }
            if (MenuClick.AskIf(hits.LampDelete.Width > 0f && hits.LampDelete.Contains(point))) { DeleteSelectedLamp(); return true; }

            return false;
        }

        private void PressRowUnlocked(DrawnFrame frame, Vector2 point)
        {
            for (int i = frame.Hits.Rows.Count - 1; i >= 0; i--)
            {
                var hit = frame.Hits.Rows[i];
                if (!hit.Rect.Contains(point) || hit.Index < 0 || hit.Index >= frame.Rows.Count || frame.Rows[hit.Index] is not { } drawnRow) continue;
                var liveRow = FindRowUnlocked(drawnRow.Label);
                if (liveRow == null || !liveRow.Enabled) return;

                focus = liveRow.Label;
                switch (hit.Part)
                {
                    case HitPart.Toggle:
                    case HitPart.Button:
                        liveRow.Activate();
                        break;
                    case HitPart.Dropdown when liveRow is DropdownRow dropdown:
                        openDropdown = dropdown.Label;
                        dropdownHighlight = Math.Max(0, dropdown.Selected);
                        dropdownFirst = 0;
                        MenuClick.Ask();
                        break;
                    case HitPart.Slider:
                        numbers.ClearNote(liveRow.Label);
                        dragging = (liveRow.Label, hit.Sub, hit.Track);
                        float frac = hit.Track.Width <= 0f ? 0f : Math.Clamp((point.X - hit.Track.X) / hit.Track.Width, 0f, 1f);
                        liveRow.SetFraction(hit.Sub, frac);
                        break;
                    case HitPart.Field:
                        numbers.Begin(liveRow, hit.Sub);
                        break;
                    case HitPart.TextField when liveRow is TextFieldRow textField:
                        numbers.OpenText(textField);
                        break;
                    case HitPart.Colour when liveRow is ColourFieldRow colour:
                        numbers.BeginColour(colour);
                        break;
                    case HitPart.ColourSwatch when liveRow is ColourFieldRow colour:
                        OpenColourPickerUnlocked(colour, editHex: false);
                        MenuClick.Ask();
                        break;
                }
                return;
            }
        }

        // ---------------------------------------------------------------- drawing

        public void Draw(VeldridRenderer renderer, Func<PreviewChart, UiSkin> theme, UiImageCache images, PreviewChart song)
        {
            var state = Snapshot();
            if (!state.Open || state.Definition == null) return;

            var p = new UiPainter(renderer, theme(song), images);
            UiPainter.ResetTextSizeTracking();
            renderer.SetVirtualViewport(CanvasWidth, CanvasHeight);
            images.BeginFrame();

            var hits = new RulesetEditorHits();
            IReadOnlyList<(string Key, string Label)>? hints = state.Numbers.IsEditing
                ? NumberEditing.HintsOf(state.Numbers)
                : null;
            var scene = new RulesetEditorScene(
                state.Definition,
                state.PreviewDefinition ?? state.Definition,
                state.SelectedLevelIndex,
                state.Spoke,
                state.Dirty,
                state.CanSave,
                state.ValidationMessages,
                state.Items,
                state.SelectedTier,
                state.SelectedGrade,
                state.SelectedLamp,
                state.OpenDropdown,
                state.DropdownHighlight,
                state.DropdownFirst,
                state.Scroll,
                state.NoticeText,
                state.NoticeIsError,
                state.Dialog,
                hints);

            var layout = RulesetEditorView.DrawEditor(p, scene, song.BackgroundPath, CanvasWidth, CanvasHeight, hits);

            if (state.Dialog == null)
            {
                var targets = BuildLookTargets(p, hits, state.RowOf, layout, state);
                targets.Paint(p, state.Focus, Visibility.Visible && state.Picker == null, state.OpenDropdown != null || state.Picker != null ? null : state.Hover);
            }

            if (state.Picker is { } picker) ColourPickerView.Draw(p, picker, Visibility.Visible);
            colours.PublishLimits(ColourPickerLimits.ForStandardCanvas(p.Skin.Shape.Margin, p.PanelDepth(true)));

            SmallestTextSize = UiPainter.SmallestTextSize;
            drawn = new DrawnFrame(hits, state.RowOf, state.Spoke);
            lock (sync)
            {
                scroll = layout.Offset;
                if (openDropdown == state.OpenDropdown) dropdownFirst = layout.DropdownFirst;
            }
        }

        private State Snapshot()
        {
            lock (sync)
            {
                if (isOpen && !ReferenceEquals(rowsWords, TextStore.Current)) RewordRowsUnlocked();

                RulesetDialogView? dialogView = !discardDialogOpen
                    ? null
                    : new RulesetDialogView(
                        Texts.Rulesets.ConfirmDrop(),
                        new[] { Texts.Rulesets.ConfirmDropState(), Texts.Rulesets.ConfirmDropQuestion() },
                        ConfirmText: Texts.Rulesets.DropChanges(),
                        CancelText: Texts.Rulesets.ContinueEditing(),
                        Button: dialogButton,
                        DangerConfirm: true);

                var (items, rowOf) = ShownRowsUnlocked(numbers.View);
                return new State(
                    isOpen,
                    workingDefinition?.Clone(),
                    BuildPreviewDefinitionUnlocked(),
                    selectedLevelIndex,
                    spoke,
                    IsDirtyUnlocked(),
                    workingDefinition != null && validation.IsValid,
                    IssuesUnlocked(),
                    items,
                    rowOf,
                    selectedTierIndex,
                    selectedGradeIndex,
                    selectedLampIndex,
                    openDropdown,
                    dropdownHighlight,
                    dropdownFirst,
                    scroll,
                    noticeText?.Invoke(),
                    noticeIsError,
                    dialogView,
                    focus,
                    hover,
                    numbers.View,
                    colours.Snapshot);
            }
        }

        // A row reads its value from the ruleset being edited, where a grade or lamp can be gone a moment later. So the values are
        // taken with the rest of the frame's state, and the frame is drawn from them without the lock.
        private (List<Item> Items, List<SettingRow?> RowOf) ShownRowsUnlocked(NumberView view)
        {
            var items = new List<Item>(entries.Count);
            var rowOf = new List<SettingRow?>(entries.Count);
            foreach (var entry in entries)
            {
                if (entry is HeadingEntry heading)
                {
                    items.Add(new Heading(heading.Text));
                    rowOf.Add(null);
                }
                else if (entry is SettingRow row)
                {
                    items.Add(NumberEditing.Shown(row.ToSetting(), row, view));
                    rowOf.Add(row);
                }
            }
            return (items, rowOf);
        }

        private static LookTargets BuildLookTargets(UiPainter p, RulesetEditorHits hits, IReadOnlyList<SettingRow?> rowOf, RowsLayout layout, State state)
        {
            string? LabelOf(int index) => index >= 0 && index < rowOf.Count ? rowOf[index]?.Label : null;
            var targets = new LookTargets();
            var listArea = layout.ListHeight > 0f ? new RectangleF(0f, layout.ListTop, CanvasWidth, layout.ListHeight) : new RectangleF(0f, 0f, CanvasWidth, CanvasHeight);
            FocusTargets.Rows(p, targets, hits.Rows, LabelOf, listArea);
            FocusTargets.Tabs(p, targets, hits.Tabs, i => i == (int)state.Spoke ? FocusTabs : $"@spoke:{i}", (int)state.Spoke);
            if (hits.Revert.Width > 0f) FocusTargets.Button(p, targets, FocusRevert, hits.Revert);
            if (hits.Save.Width > 0f) FocusTargets.Button(p, targets, FocusSave, hits.Save, primary: true);
            FocusTargets.Button(p, targets, FocusBack, hits.Back);
            return targets;
        }

        // ---------------------------------------------------------------- internal helpers

        private bool AddLevelUnlocked(string? label, double? windowScale)
        {
            if (workingDefinition == null) return false;
            var list = workingDefinition.Levels is { Count: > 0 } existing
                ? existing.ToList()
                : new List<CustomRulesetLevel>();

            string resolvedLabel = string.IsNullOrWhiteSpace(label)
                ? AllocateUniqueLevelLabel(list)
                : label.Trim();

            double resolvedScale;
            if (windowScale is double s && double.IsFinite(s))
            {
                resolvedScale = Math.Clamp(Math.Round(s, 3), CustomRulesetDefinition.MinLevelWindowScale, CustomRulesetDefinition.MaxLevelWindowScale);
            }
            else if (list.Count == 0)
            {
                resolvedScale = 1.0;
            }
            else
            {
                double last = list[^1].WindowScale;
                resolvedScale = Math.Clamp(Math.Round(last - 0.15, 2), 0.20, CustomRulesetDefinition.MaxLevelWindowScale);
            }

            list.Add(new CustomRulesetLevel(resolvedLabel, resolvedScale));
            workingDefinition.Levels = list;
            selectedLevelIndex = list.Count - 1;
            noticeText = null;
            RevalidateAndRebuildUnlocked();
            return true;
        }

        private bool RemoveSelectedLevelUnlocked()
        {
            if (workingDefinition?.Levels is not { Count: > 0 } existing) return false;
            if ((uint)selectedLevelIndex >= (uint)existing.Count) return false;
            var list = existing.ToList();
            list.RemoveAt(selectedLevelIndex);
            workingDefinition.Levels = list.Count > 0 ? list : null;
            selectedLevelIndex = list.Count == 0 ? -1 : Math.Clamp(selectedLevelIndex, 0, list.Count - 1);
            noticeText = null;
            RevalidateAndRebuildUnlocked();
            return true;
        }

        private static string AllocateUniqueLevelLabel(IReadOnlyList<CustomRulesetLevel> existing)
        {
            int n = existing.Count + 1;
            while (existing.Any(l => string.Equals(l.Label?.Trim(), $"L{n}", StringComparison.OrdinalIgnoreCase)))
                n++;
            return $"L{n}";
        }

        private string? PreviewLevelLabelUnlocked()
        {
            if (workingDefinition?.Levels is not { Count: > 0 } lvls) return null;
            if (selectedLevelIndex < 0 || selectedLevelIndex >= lvls.Count) return null;
            return lvls[selectedLevelIndex]?.Label;
        }

        private CustomRulesetDefinition? BuildPreviewDefinitionUnlocked()
        {
            if (workingDefinition == null) return null;
            string? lbl = PreviewLevelLabelUnlocked();
            return string.IsNullOrWhiteSpace(lbl) ? workingDefinition.Clone() : workingDefinition.ApplyLevel(lbl);
        }

        private void MutateInLock(Action<CustomRulesetDefinition> edit)
        {
            if (workingDefinition == null) return;
            edit(workingDefinition);
            noticeText = null;
            RevalidateAndRebuildUnlocked();
        }

        private bool IsDirtyUnlocked() =>
            workingDefinition != null && !string.Equals(workingDefinition.ToJson(), originalJson, StringComparison.Ordinal);

        private void OpenColourPickerUnlocked(ColourFieldRow row, bool editHex)
        {
            if (ColourTarget.Of(row) is not { } target) return;
            numbers.Commit();
            var anchor = ColourPickerSession.AnchorOf(drawn.Hits.Rows, drawn.Rows, row);
            colours.Open(target, anchor, editHex);
        }

        private void StepSpokeUnlocked(int direction)
        {
            colours.Keep();
            numbers.Commit();
            int next = FocusNavigator.Step(RulesetEditorView.Spokes.Length, (int)spoke, direction);
            spoke = RulesetEditorView.Spokes[next].Spoke;
            openDropdown = null;
            scroll = 0f;
            RebuildRowsUnlocked();
            focus = FirstRowLabelUnlocked() ?? FocusTabs;
        }

        private SettingRow? FindRowUnlocked(string? label)
        {
            if (label == null) return null;
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i] is SettingRow row && row.Label == label) return row;
            }
            return null;
        }

        private string? FirstRowLabelUnlocked()
        {
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i] is SettingRow row) return row.Label;
            }
            return null;
        }

        private void MoveRowFocusUnlocked(int direction)
        {
            var rows = entries.OfType<SettingRow>().ToList();
            if (rows.Count == 0) return;
            int idx = rows.FindIndex(r => r.Label == focus);
            if (idx < 0)
            {
                focus = direction < 0 ? rows[^1].Label : rows[0].Label;
                return;
            }
            focus = rows[Math.Clamp(idx + direction, 0, rows.Count - 1)].Label;
        }

        private List<string> FocusOrderUnlocked()
        {
            var stops = new List<string>();
            if (FirstRowLabelUnlocked() is { } firstRow)
                stops.Add(FindRowUnlocked(focus) != null ? focus! : firstRow);
            stops.Add(FocusTabs);
            stops.Add(FocusRevert);
            if (validation.IsValid) stops.Add(FocusSave);
            stops.Add(FocusBack);
            return stops;
        }
    }
}
