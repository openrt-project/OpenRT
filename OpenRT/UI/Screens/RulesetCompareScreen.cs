using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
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
    /// <summary>Aligned comparison data between two rulesets for rendering and automated verification.</summary>
    public sealed record RulesetComparisonSnapshot(
        RulesetEntry? Left,
        RulesetEntry? Right,
        double SharedMaxWindowMs,
        IReadOnlyList<TimingWindowSegment> LeftSegments,
        IReadOnlyList<TimingWindowSegment> RightSegments,
        IReadOnlyList<AccuracyCurvePoint> LeftCurve,
        IReadOnlyList<AccuracyCurvePoint> RightCurve,
        IReadOnlyList<(string Label, string LeftValue, string RightValue)> SummaryRows);

    /// <summary>
    /// Side-by-side ruleset comparator rendering aligned color-coded timing window bars and
    /// accuracy curves sampled across 0..200 ms using <see cref="TimingAccuracy"/> and discrete tier weights.
    /// </summary>
    public sealed class RulesetCompareScreen
    {
        public const float CanvasWidth = 1920f;
        public const float CanvasHeight = 1080f;

        private sealed record DrawnFrame(RulesetCompareHits Hits, IReadOnlyList<RulesetEntry> Entries)
        {
            public static DrawnFrame Empty { get; } = new(new RulesetCompareHits(), Array.Empty<RulesetEntry>());
        }

        private sealed record State(
            bool Open,
            IReadOnlyList<RulesetEntry> Entries,
            RulesetEntry? Left,
            RulesetEntry? Right,
            int OpenDropdownSide,
            int DropdownHighlight,
            int DropdownFirst,
            string Focus,
            Vector2? Hover,
            IReadOnlyList<(string Label, string LeftValue, string RightValue)> SummaryRows);

        private const string FocusLeft = "@left";
        private const string FocusRight = "@right";
        private const string FocusSwap = "@swap";
        private const string FocusBack = "@back";

        private static readonly string[] FocusOrder = { FocusLeft, FocusRight, FocusSwap, FocusBack };

        private readonly RulesetLibrary library;
        private readonly Action close;
        private readonly object sync = new();

        private bool isOpen;
        private List<RulesetEntry> entries = new();
        private int leftIndex = -1;
        private int rightIndex = -1;
        private int openDropdownSide = -1;
        private int dropdownHighlight;
        private int dropdownFirst;
        private string focus = FocusLeft;
        private Vector2? hover;
        private volatile DrawnFrame drawn = DrawnFrame.Empty;

        public RulesetCompareScreen(RulesetLibrary library, Action close)
        {
            this.library = library ?? throw new ArgumentNullException(nameof(library));
            this.close = close ?? throw new ArgumentNullException(nameof(close));
        }

        public FocusVisibility Visibility { get; set; } = new();
        public float SmallestTextSize { get; private set; } = float.MaxValue;

        public bool IsOpen
        {
            get { lock (sync) return isOpen; }
        }

        public bool HasOpenDropdown
        {
            get { lock (sync) return openDropdownSide is 0 or 1; }
        }

        public IReadOnlyList<RulesetEntry> Entries
        {
            get { lock (sync) return entries.ToList(); }
        }

        public RulesetEntry? LeftEntry
        {
            get { lock (sync) return EntryAtUnlocked(leftIndex); }
        }

        public RulesetEntry? RightEntry
        {
            get { lock (sync) return EntryAtUnlocked(rightIndex); }
        }

        /// <summary>Opens the comparator with <paramref name="leftId"/> and <paramref name="rightId"/> selected when available.</summary>
        public void Open(string? leftId = null, string? rightId = null)
        {
            lock (sync)
            {
                isOpen = true;
                openDropdownSide = -1;
                dropdownHighlight = 0;
                dropdownFirst = 0;
                focus = FocusLeft;
                hover = null;
                ReloadUnlocked(leftId ?? RulesetLibrary.IdVsrgContinuousJ4, rightId ?? RulesetLibrary.IdVsrgTimedOd9);
            }
        }

        /// <summary>Closes the comparator and notifies the host.</summary>
        public void Close()
        {
            bool wasOpen;
            lock (sync)
            {
                wasOpen = isOpen;
                isOpen = false;
                openDropdownSide = -1;
            }
            if (wasOpen) close();
        }

        /// <summary>Refreshes rulesets from <see cref="RulesetLibrary"/> while preserving the current selections.</summary>
        public void Reload()
        {
            lock (sync)
                ReloadUnlocked(EntryAtUnlocked(leftIndex)?.Id, EntryAtUnlocked(rightIndex)?.Id);
        }

        public bool SelectLeft(string id)
        {
            lock (sync)
            {
                int idx = FindIndexUnlocked(id);
                if (idx < 0) return false;
                leftIndex = idx;
                openDropdownSide = -1;
                return true;
            }
        }

        public bool SelectRight(string id)
        {
            lock (sync)
            {
                int idx = FindIndexUnlocked(id);
                if (idx < 0) return false;
                rightIndex = idx;
                openDropdownSide = -1;
                return true;
            }
        }

        public void Swap()
        {
            lock (sync)
            {
                (leftIndex, rightIndex) = (rightIndex, leftIndex);
                openDropdownSide = -1;
            }
        }

        public void CloseDropdown()
        {
            lock (sync) openDropdownSide = -1;
        }

        public bool DropdownContains(Vector2 canvasPoint) =>
            openDropdownSide is 0 or 1 && drawn.Hits.DropdownList.Contains(canvasPoint);

        /// <summary>Computes the aligned timing segments, 0..200 ms accuracy curves, and summary rows for the current pair.</summary>
        public RulesetComparisonSnapshot BuildSnapshot()
        {
            RulesetEntry? left;
            RulesetEntry? right;
            lock (sync)
            {
                left = EntryAtUnlocked(leftIndex);
                right = EntryAtUnlocked(rightIndex);
            }

            double sharedAxis = RulesetVisualMath.ComputeSharedAxisMs(left?.Definition, right?.Definition);
            var leftSegments = RulesetVisualMath.ComputeTimingWindowSegments(left?.Definition);
            var rightSegments = RulesetVisualMath.ComputeTimingWindowSegments(right?.Definition);
            var leftCurve = RulesetVisualMath.SampleAccuracyCurve(left?.Definition, RulesetVisualMath.DefaultCurveMaxMs, RulesetVisualMath.DefaultCurveSteps);
            var rightCurve = RulesetVisualMath.SampleAccuracyCurve(right?.Definition, RulesetVisualMath.DefaultCurveMaxMs, RulesetVisualMath.DefaultCurveSteps);
            var summary = BuildSummaryRows(left?.Definition, right?.Definition);

            return new RulesetComparisonSnapshot(left, right, sharedAxis, leftSegments, rightSegments, leftCurve, rightCurve, summary);
        }

        // ---------------------------------------------------------------- input

        public bool HandleKey(Key key, ModifierKeys modifiers)
        {
            Action? deferred = null;
            bool handled;
            lock (sync)
            {
                if (!isOpen) return false;
                if (openDropdownSide is 0 or 1)
                {
                    handled = HandleDropdownKeyUnlocked(key);
                }
                else
                {
                    handled = HandleMainKeyUnlocked(key, modifiers, ref deferred);
                }
            }
            deferred?.Invoke();
            return handled;
        }

        private bool HandleDropdownKeyUnlocked(Key key)
        {
            switch (key)
            {
                case Key.Escape:
                    openDropdownSide = -1;
                    MenuClick.Ask();
                    return true;
                case Key.Up:
                    if (entries.Count > 0) dropdownHighlight = Math.Max(0, dropdownHighlight - 1);
                    return true;
                case Key.Down:
                    if (entries.Count > 0) dropdownHighlight = Math.Min(entries.Count - 1, dropdownHighlight + 1);
                    return true;
                case Key.Enter:
                case Key.KeypadEnter:
                case Key.Space:
                    if (dropdownHighlight >= 0 && dropdownHighlight < entries.Count)
                    {
                        if (openDropdownSide == 0) leftIndex = dropdownHighlight;
                        else rightIndex = dropdownHighlight;
                    }
                    openDropdownSide = -1;
                    MenuClick.Ask();
                    return true;
                default:
                    return true;
            }
        }

        private bool HandleMainKeyUnlocked(Key key, ModifierKeys modifiers, ref Action? deferred)
        {
            if (key == Key.Escape)
            {
                deferred = Close;
                MenuClick.Ask();
                return true;
            }

            switch (FocusNavigator.Classify(key, modifiers))
            {
                case FocusCommand.NextStop:
                    focus = FocusNavigator.Next(FocusOrder, focus, 1);
                    return true;
                case FocusCommand.PreviousStop:
                    focus = FocusNavigator.Next(FocusOrder, focus, -1);
                    return true;
                case FocusCommand.Activate:
                    if (focus == FocusLeft) OpenDropdownUnlocked(0);
                    else if (focus == FocusRight) OpenDropdownUnlocked(1);
                    else if (focus == FocusSwap) (leftIndex, rightIndex) = (rightIndex, leftIndex);
                    else if (focus == FocusBack) deferred = Close;
                    MenuClick.Ask();
                    return true;
            }

            switch (key)
            {
                case Key.Left:
                case Key.Up:
                    StepFocusedPickerUnlocked(-1);
                    return true;
                case Key.Right:
                case Key.Down:
                    StepFocusedPickerUnlocked(1);
                    return true;
                case Key.S when !modifiers.HasFlag(ModifierKeys.Control):
                    (leftIndex, rightIndex) = (rightIndex, leftIndex);
                    MenuClick.Ask();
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
                if (!isOpen || openDropdownSide is not (0 or 1) || entries.Count == 0) return;
                dropdownHighlight = Math.Clamp(dropdownHighlight - (int)Math.Round(notches * 2f), 0, entries.Count - 1);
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
            if (openDropdownSide is 0 or 1)
            {
                foreach (var (idx, rect) in frame.Hits.DropdownOptions)
                {
                    if (!rect.Contains(point)) continue;
                    if (idx >= 0 && idx < entries.Count)
                    {
                        if (openDropdownSide == 0) leftIndex = idx;
                        else rightIndex = idx;
                    }
                    openDropdownSide = -1;
                    MenuClick.Ask();
                    return null;
                }
                if (!frame.Hits.DropdownList.Contains(point))
                {
                    openDropdownSide = -1;
                    MenuClick.Ask();
                }
                return null;
            }

            if (frame.Hits.Back.Contains(point) || frame.Hits.Swap.Contains(point) || frame.Hits.LeftDropdown.Contains(point)
                || frame.Hits.RightDropdown.Contains(point))
                MenuClick.Ask();
            if (frame.Hits.Back.Contains(point)) return Close;
            if (frame.Hits.Swap.Contains(point))
            {
                (leftIndex, rightIndex) = (rightIndex, leftIndex);
            }
            else if (frame.Hits.LeftDropdown.Contains(point))
            {
                focus = FocusLeft;
                OpenDropdownUnlocked(0);
            }
            else if (frame.Hits.RightDropdown.Contains(point))
            {
                focus = FocusRight;
                OpenDropdownUnlocked(1);
            }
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

            var hits = new RulesetCompareHits();
            var scene = new RulesetCompareScene(
                state.Entries,
                state.Left,
                state.Right,
                state.OpenDropdownSide,
                state.DropdownHighlight,
                state.DropdownFirst,
                state.SummaryRows);

            int settledFirst = RulesetEditorView.DrawCompare(p, scene, song.BackgroundPath, CanvasWidth, CanvasHeight, hits);

            if (state.OpenDropdownSide is not (0 or 1))
            {
                var targets = new LookTargets();
                float radius = p.Skin.Shape.Radius;
                targets.AddFocus(FocusLeft, new FocusTarget(hits.LeftDropdown, radius, p.PanelDepth(true)));
                targets.AddHover(new FocusTarget(hits.LeftDropdown, radius, p.PanelDepth(true)));
                targets.AddFocus(FocusRight, new FocusTarget(hits.RightDropdown, radius, p.PanelDepth(true)));
                targets.AddHover(new FocusTarget(hits.RightDropdown, radius, p.PanelDepth(true)));
                if (hits.Swap.Width > 0f) FocusTargets.Button(p, targets, FocusSwap, hits.Swap);
                FocusTargets.Button(p, targets, FocusBack, hits.Back);
                targets.Paint(p, state.Focus, Visibility.Visible, state.Hover);
            }

            SmallestTextSize = UiPainter.SmallestTextSize;
            drawn = new DrawnFrame(hits, state.Entries);
            lock (sync)
            {
                if (openDropdownSide == state.OpenDropdownSide) dropdownFirst = settledFirst;
            }
        }

        private State Snapshot()
        {
            lock (sync)
            {
                var left = EntryAtUnlocked(leftIndex);
                var right = EntryAtUnlocked(rightIndex);
                return new State(
                    isOpen,
                    entries.ToList(),
                    left,
                    right,
                    openDropdownSide,
                    dropdownHighlight,
                    dropdownFirst,
                    focus,
                    hover,
                    BuildSummaryRows(left?.Definition, right?.Definition));
            }
        }

        private void ReloadUnlocked(string? preferLeftId, string? preferRightId)
        {
            entries = library.ListAll().ToList();
            if (entries.Count == 0)
            {
                leftIndex = -1;
                rightIndex = -1;
                return;
            }

            int l = FindIndexUnlocked(preferLeftId);
            leftIndex = l >= 0 ? l : 0;

            int r = FindIndexUnlocked(preferRightId);
            if (r >= 0) rightIndex = r;
            else rightIndex = entries.Count > 1 ? (leftIndex == 0 ? 1 : 0) : 0;
        }

        private int FindIndexUnlocked(string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) return -1;
            return entries.FindIndex(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
        }

        private RulesetEntry? EntryAtUnlocked(int idx) =>
            idx >= 0 && idx < entries.Count ? entries[idx] : null;

        private void OpenDropdownUnlocked(int side)
        {
            if (entries.Count == 0) return;
            openDropdownSide = side;
            dropdownHighlight = Math.Clamp(side == 0 ? leftIndex : rightIndex, 0, entries.Count - 1);
            dropdownFirst = 0;
        }

        private void StepFocusedPickerUnlocked(int direction)
        {
            if (entries.Count == 0) return;
            if (focus == FocusLeft) leftIndex = FocusNavigator.Step(entries.Count, Math.Max(0, leftIndex), direction);
            else if (focus == FocusRight) rightIndex = FocusNavigator.Step(entries.Count, Math.Max(0, rightIndex), direction);
        }

        private static IReadOnlyList<(string Label, string LeftValue, string RightValue)> BuildSummaryRows(
            CustomRulesetDefinition? left,
            CustomRulesetDefinition? right)
        {
            static string FormatOrDash(CustomRulesetDefinition? d, Func<CustomRulesetDefinition, string> fmt) =>
                d == null ? "—" : fmt(d);

            return new (string, string, string)[]
            {
                (Texts.Rulesets.ModeLabel(), FormatOrDash(left, d => TextNames.TargetMode(d.TargetMode)), FormatOrDash(right, d => TextNames.TargetMode(d.TargetMode))),
                (Texts.Rulesets.WindowsShortLabel(), FormatOrDash(left, RulesetVisualMath.FormatWindowRange), FormatOrDash(right, RulesetVisualMath.FormatWindowRange)),
                (Texts.Common.HitAccuracy(), FormatOrDash(left, RulesetVisualMath.FormatAccuracySummary), FormatOrDash(right, RulesetVisualMath.FormatAccuracySummary)),
                (Texts.Rulesets.HoldsLabel(), FormatOrDash(left, RulesetVisualMath.FormatHoldSummary), FormatOrDash(right, RulesetVisualMath.FormatHoldSummary)),
                (Texts.Rulesets.MinesLabel(), FormatOrDash(left, RulesetVisualMath.FormatMinesSummary), FormatOrDash(right, RulesetVisualMath.FormatMinesSummary)),
                (Texts.Rulesets.DecimalsLabel(), FormatOrDash(left, d => d.DecimalPlaces.ToString(CultureInfo.InvariantCulture)), FormatOrDash(right, d => d.DecimalPlaces.ToString(CultureInfo.InvariantCulture)))
            };
        }
    }
}
