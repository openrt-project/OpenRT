using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using OpenRT.Beatmaps;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using Veldrid;

namespace OpenRT.UI.Screens
{
    /// <summary>
    /// Modal overlay screen displaying a player's mode-partitioned overall rating, skillset breakdown, and top-20
    /// distinct-chart plays. Async loads are generation-counted so rapid tab switches never render stale data.
    /// </summary>
    public sealed class ProfileOverlayScreen : IDisposable
    {
        public const float CanvasWidth = 1920f;
        public const float CanvasHeight = 1080f;

        public const string FocusTabs = "@tabs";
        public const string FocusPlays = "@plays";
        public const string FocusRetry = "@retry";
        public const string FocusClose = "@close";

        private sealed record DrawnFrame(bool HasFrame, ProfileOverlayHits Hits)
        {
            public static DrawnFrame Empty { get; } = new(false, new ProfileOverlayHits());
        }

        private readonly record struct LoadStart(
            long Generation,
            KeymodeKey Keymode,
            CancellationTokenSource Cts,
            CancellationTokenSource? PreviousCts);

        private readonly Func<KeymodeKey, CancellationToken, Task<ProfileModeSummary>> loadSummaryAsync;
        private readonly Func<IReadOnlyList<ProfileModeTab>> getModeTabs;
        private readonly Func<ProfilePlayerIdentity> getPlayerIdentity;
        private readonly Action? onClose;
        private readonly object sync = new();

        private bool disposed;
        private bool isOpen;
        private ProfileLoadState loadState = ProfileLoadState.Idle;
        private List<ProfileModeTab> tabs = new();
        private int activeTabIndex;
        private ProfileModeSummary? summary;
        private float scroll;
        private int selectedPlayIndex;
        private string focus = FocusTabs;
        private Vector2? hover;
        private long loadGeneration;
        private CancellationTokenSource? activeLoadCts;
        private Task activeLoadTask = Task.CompletedTask;
        private volatile DrawnFrame drawn = DrawnFrame.Empty;

        public ProfileOverlayScreen(
            ProfileSummaryService service,
            Func<ProfilePlayerIdentity>? getPlayerIdentity = null,
            Func<IReadOnlyList<KeymodeKey>>? getInstalledKeymodes = null,
            Action? onClose = null)
            : this(
                (service ?? throw new ArgumentNullException(nameof(service))).GetModeSummaryAsync,
                () => service.GetModeTabs(getInstalledKeymodes?.Invoke()),
                getPlayerIdentity,
                onClose)
        {
        }

        public ProfileOverlayScreen(
            Func<KeymodeKey, CancellationToken, Task<ProfileModeSummary>> loadSummaryAsync,
            Func<IReadOnlyList<ProfileModeTab>>? getModeTabs = null,
            Func<ProfilePlayerIdentity>? getPlayerIdentity = null,
            Action? onClose = null)
        {
            this.loadSummaryAsync = loadSummaryAsync ?? throw new ArgumentNullException(nameof(loadSummaryAsync));
            this.getModeTabs = getModeTabs ?? DefaultCoreTabs;
            this.getPlayerIdentity = getPlayerIdentity ?? (() => ProfilePlayerIdentity.Default);
            this.onClose = onClose;
        }

        public FocusVisibility Visibility { get; set; } = new();
        public float SmallestTextSize { get; private set; } = float.MaxValue;

        public bool IsOpen
        {
            get { lock (sync) return isOpen; }
        }

        public ProfileLoadState LoadState
        {
            get { lock (sync) return loadState; }
        }

        public ProfileModeSummary? Summary
        {
            get { lock (sync) return summary; }
        }

        public IReadOnlyList<ProfileModeTab> Tabs
        {
            get { lock (sync) return tabs.ToList(); }
        }

        public int ActiveTabIndex
        {
            get { lock (sync) return activeTabIndex; }
        }

        public KeymodeKey ActiveKeymode
        {
            get { lock (sync) return ActiveKeymodeUnlocked(); }
        }

        public float ScrollOffset
        {
            get { lock (sync) return scroll; }
        }

        public int SelectedPlayIndex
        {
            get { lock (sync) return selectedPlayIndex; }
        }

        public string FocusedControl
        {
            get { lock (sync) return focus; }
        }

        public Task ActiveLoadTask
        {
            get { lock (sync) return activeLoadTask; }
        }

        /// <summary>Opens the profile overlay for <paramref name="initialKeymode"/> and begins an async load.</summary>
        public void Open(KeymodeKey? initialKeymode = null)
        {
            lock (sync) ObjectDisposedException.ThrowIf(disposed, this);
            var freshTabs = ResolveTabsSafe(initialKeymode);
            LoadStart? start;
            lock (sync)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                tabs = freshTabs;
                activeTabIndex = FindTabIndexUnlocked(initialKeymode);
                isOpen = true;
                scroll = 0f;
                selectedPlayIndex = 0;
                focus = FocusTabs;
                hover = null;
                start = PrepareLoadUnlocked(ActiveKeymodeUnlocked());
            }
            if (start is { } loadStart) StartLoad(loadStart);
        }

        /// <summary>Closes the overlay, cancels any in-flight load, and notifies the host once.</summary>
        public void Close()
        {
            bool wasOpen;
            CancellationTokenSource? prev;
            lock (sync)
            {
                wasOpen = isOpen;
                isOpen = false;
                hover = null;
                loadGeneration++;
                prev = activeLoadCts;
                activeLoadCts = null;
            }
            CancelQuietly(prev);
            if (wasOpen) onClose?.Invoke();
        }

        /// <summary>Closes the overlay without invoking <c>onClose</c> and cancels any in-flight load.</summary>
        public void Dispose()
        {
            CancellationTokenSource? prev;
            lock (sync)
            {
                if (disposed) return;
                disposed = true;
                isOpen = false;
                hover = null;
                loadGeneration++;
                prev = activeLoadCts;
                activeLoadCts = null;
            }
            CancelQuietly(prev);
        }

        public void Toggle(KeymodeKey? keymode = null)
        {
            if (IsOpen) Close();
            else Open(keymode);
        }

        public bool SelectTab(int index)
        {
            LoadStart? start;
            lock (sync)
                start = SelectTabUnlocked(index);
            if (start is not { } loadStart) return false;
            StartLoad(loadStart);
            return true;
        }

        public bool SelectKeymode(KeymodeKey keymode)
        {
            LoadStart? start;
            lock (sync)
            {
                int idx = tabs.FindIndex(t => t.Keymode == keymode);
                start = idx >= 0 ? SelectTabUnlocked(idx) : null;
            }
            if (start is not { } loadStart) return false;
            StartLoad(loadStart);
            return true;
        }

        public bool CycleTab(int direction)
        {
            LoadStart? start;
            lock (sync)
                start = CycleTabUnlocked(direction);
            if (start is not { } loadStart) return false;
            StartLoad(loadStart);
            return true;
        }

        public bool Retry()
        {
            LoadStart? start;
            lock (sync)
            {
                if (disposed || !isOpen || tabs.Count == 0) return false;
                start = PrepareLoadUnlocked(ActiveKeymodeUnlocked());
            }
            if (start is not { } loadStart) return false;
            StartLoad(loadStart);
            return true;
        }

        public bool PanelContains(Vector2 canvasPoint)
        {
            var frame = drawn;
            if (frame.HasFrame && frame.Hits.Sheet.Width > 0f)
                return frame.Hits.Sheet.Contains(canvasPoint);
            return ProfileOverlayView.ComputeSheetRect(CanvasWidth, CanvasHeight).Contains(canvasPoint);
        }

        private LoadStart? SelectTabUnlocked(int index)
        {
            if (disposed || !isOpen || index < 0 || index >= tabs.Count || index == activeTabIndex)
                return null;
            activeTabIndex = index;
            return PrepareLoadUnlocked(tabs[activeTabIndex].Keymode);
        }

        private LoadStart? CycleTabUnlocked(int direction)
        {
            if (disposed || !isOpen || tabs.Count <= 1) return null;
            int next = FocusNavigator.Step(tabs.Count, activeTabIndex, direction);
            return SelectTabUnlocked(next);
        }

        private LoadStart? PrepareLoadUnlocked(KeymodeKey keymode)
        {
            if (disposed) return null;
            long gen = ++loadGeneration;
            var prev = activeLoadCts;
            var cts = new CancellationTokenSource();
            activeLoadCts = cts;
            loadState = ProfileLoadState.Loading;
            summary = null;
            scroll = 0f;
            selectedPlayIndex = 0;
            return new LoadStart(gen, keymode, cts, prev);
        }

        private void StartLoad(LoadStart start)
        {
            CancelQuietly(start.PreviousCts);
            var task = LoadAsync(start.Generation, start.Keymode, start.Cts);
            lock (sync)
            {
                if (!disposed && start.Generation == loadGeneration)
                    activeLoadTask = task;
            }
        }

        private static void CancelQuietly(CancellationTokenSource? cts)
        {
            if (cts == null) return;
            try { cts.Cancel(); }
            catch (ObjectDisposedException) { }
        }

        private async Task LoadAsync(long gen, KeymodeKey keymode, CancellationTokenSource cts)
        {
            var token = cts.Token;
            try
            {
                if (token.IsCancellationRequested) return;
                var result = await loadSummaryAsync(keymode, token).ConfigureAwait(false);
                lock (sync)
                {
                    if (disposed || !isOpen || gen != loadGeneration || token.IsCancellationRequested)
                        return;
                    summary = result ?? throw new InvalidOperationException("ERR_PROFILE_SUMMARY_NULL: profile loader returned null.");
                    loadState = ProfileLoadState.Success;
                    scroll = 0f;
                    selectedPlayIndex = 0;
                    if (focus == FocusRetry) focus = FocusTabs;
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // Superseded by a newer tab switch, overlay close, or disposal.
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[WARN] ERR_PROFILE_LOAD_FAILED: {keymode}: {ex.Message}");
                lock (sync)
                {
                    if (disposed || !isOpen || gen != loadGeneration)
                        return;
                    summary = null;
                    loadState = ProfileLoadState.Error;
                    scroll = 0f;
                    selectedPlayIndex = 0;
                    focus = FocusRetry;
                }
            }
            finally
            {
                lock (sync)
                {
                    if (ReferenceEquals(activeLoadCts, cts))
                        activeLoadCts = null;
                }
                cts.Dispose();
            }
        }

        // ---------------------------------------------------------------- input

        public bool HandleKey(Key key, ModifierKeys modifiers)
        {
            Action? deferred = null;
            LoadStart? loadStart = null;
            bool handled = false;
            lock (sync)
            {
                if (disposed || !isOpen) return false;

                if (key == Key.Escape)
                {
                    deferred = Close;
                    handled = true;
                }
                else
                {
                    switch (FocusNavigator.Classify(key, modifiers))
                    {
                        case FocusCommand.NextSection:
                            loadStart = CycleTabUnlocked(1);
                            handled = true;
                            break;
                        case FocusCommand.PreviousSection:
                            loadStart = CycleTabUnlocked(-1);
                            handled = true;
                            break;
                        case FocusCommand.NextStop:
                            focus = FocusNavigator.Next(FocusOrderUnlocked(), focus, 1);
                            handled = true;
                            break;
                        case FocusCommand.PreviousStop:
                            focus = FocusNavigator.Next(FocusOrderUnlocked(), focus, -1);
                            handled = true;
                            break;
                        case FocusCommand.Activate:
                            if (focus == FocusClose) deferred = Close;
                            else if (focus == FocusRetry && loadState == ProfileLoadState.Error)
                                loadStart = PrepareLoadUnlocked(ActiveKeymodeUnlocked());
                            handled = true;
                            break;
                        default:
                            handled = HandleNavigationKeyUnlocked(key, modifiers, out loadStart);
                            break;
                    }
                }
            }
            if (loadStart is { } start) StartLoad(start);
            deferred?.Invoke();
            return handled;
        }

        private bool HandleNavigationKeyUnlocked(Key key, ModifierKeys modifiers, out LoadStart? loadStart)
        {
            loadStart = null;
            switch (key)
            {
                case Key.Left:
                    loadStart = CycleTabUnlocked(-1);
                    return true;
                case Key.Right:
                    loadStart = CycleTabUnlocked(1);
                    return true;
                case Key.Up:
                    MovePlaySelectionUnlocked(-1);
                    return true;
                case Key.Down:
                    MovePlaySelectionUnlocked(1);
                    return true;
                case Key.PageUp:
                    MovePlaySelectionUnlocked(-5);
                    return true;
                case Key.PageDown:
                    MovePlaySelectionUnlocked(5);
                    return true;
                case Key.Home:
                    SetPlaySelectionUnlocked(0);
                    return true;
                case Key.End:
                    SetPlaySelectionUnlocked((summary?.TopPlays.Count ?? 1) - 1);
                    return true;
                case Key.R when !modifiers.HasFlag(ModifierKeys.Control) && loadState == ProfileLoadState.Error:
                    loadStart = PrepareLoadUnlocked(ActiveKeymodeUnlocked());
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
            if (!float.IsFinite(notches) || notches == 0f) return;
            var frame = drawn;
            lock (sync)
            {
                if (disposed || !isOpen || loadState != ProfileLoadState.Success) return;
                float next = MathF.Max(0f, scroll - notches * 72f);
                if (frame.HasFrame)
                    next = Math.Clamp(next, 0f, frame.Hits.MaxScroll);
                scroll = next;
            }
        }

        public void PointerDown(Vector2 canvasPoint)
        {
            var frame = drawn;
            Action? deferred = null;
            LoadStart? loadStart = null;
            lock (sync)
            {
                if (disposed || !isOpen || !frame.HasFrame) return;

                if (frame.Hits.CloseButton.Contains(canvasPoint))
                {
                    deferred = Close;
                }
                else if (loadState == ProfileLoadState.Error && frame.Hits.RetryButton.Width > 0f && frame.Hits.RetryButton.Contains(canvasPoint))
                {
                    loadStart = PrepareLoadUnlocked(ActiveKeymodeUnlocked());
                }
                else
                {
                    bool matchedTab = false;
                    for (int i = 0; i < frame.Hits.ModeTabs.Count && i < tabs.Count; i++)
                    {
                        if (!frame.Hits.ModeTabs[i].Contains(canvasPoint)) continue;
                        focus = FocusTabs;
                        loadStart = SelectTabUnlocked(i);
                        matchedTab = true;
                        break;
                    }

                    if (!matchedTab && loadState == ProfileLoadState.Success && frame.Hits.PlaysViewport.Contains(canvasPoint))
                    {
                        for (int i = 0; i < frame.Hits.PlayRows.Count; i++)
                        {
                            var (playIndex, rect) = frame.Hits.PlayRows[i];
                            if (!rect.Contains(canvasPoint)) continue;
                            selectedPlayIndex = playIndex;
                            focus = FocusPlays;
                            break;
                        }
                    }
                }
            }
            if (loadStart is { } start) StartLoad(start);
            deferred?.Invoke();
        }

        // ---------------------------------------------------------------- drawing

        public void Draw(VeldridRenderer renderer, Func<PreviewChart, UiSkin> theme, UiImageCache images, PreviewChart song)
        {
            if (!IsOpen) return;
            var p = new UiPainter(renderer, theme(song), images);
            UiPainter.ResetTextSizeTracking();
            renderer.SetVirtualViewport(CanvasWidth, CanvasHeight);
            images.BeginFrame();
            Draw(p, CanvasWidth, CanvasHeight);
        }

        /// <summary>Draws the profile overlay onto <paramref name="p"/> at the given canvas dimensions.</summary>
        public void Draw(UiPainter p, float width = CanvasWidth, float height = CanvasHeight)
        {
            var identity = getPlayerIdentity() ?? ProfilePlayerIdentity.Default;
            ProfileOverlayScene scene;
            string focusKey;
            Vector2? pointer;
            long drawGen;
            lock (sync)
            {
                if (disposed || !isOpen) return;
                drawGen = loadGeneration;
                scene = new ProfileOverlayScene(
                    identity,
                    tabs.ToList(),
                    activeTabIndex,
                    loadState,
                    summary,
                    scroll,
                    selectedPlayIndex);
                focusKey = focus;
                pointer = hover;
            }

            var hits = new ProfileOverlayHits();
            ProfileOverlayView.Draw(p, scene, width, height, hits, MenuRail.Width);

            var targets = BuildLookTargets(p, hits, scene);
            targets.Paint(p, focusKey, Visibility.Visible, pointer);

            SmallestTextSize = UiPainter.SmallestTextSize;
            drawn = new DrawnFrame(true, hits);
            lock (sync)
            {
                if (!disposed && isOpen && loadGeneration == drawGen && loadState == ProfileLoadState.Success)
                    scroll = Math.Clamp(scroll, 0f, hits.MaxScroll);
            }
        }

        private static LookTargets BuildLookTargets(UiPainter p, ProfileOverlayHits hits, ProfileOverlayScene scene)
        {
            var targets = new LookTargets();
            float tabRadius = p.Skin.Shape.Style == SurfaceStyle.Hairline ? MathF.Min(4f, p.Skin.Shape.Radius) : 8f;
            for (int i = 0; i < hits.ModeTabs.Count; i++)
            {
                var target = new FocusTarget(hits.ModeTabs[i], tabRadius);
                if (i == scene.ActiveTabIndex) targets.AddFocus(FocusTabs, target);
                targets.AddHover(target);
            }

            if (scene.LoadState == ProfileLoadState.Error && hits.RetryButton.Width > 0f)
                FocusTargets.Button(p, targets, FocusRetry, hits.RetryButton, primary: true);

            if (scene.LoadState == ProfileLoadState.Success)
            {
                float rowRadius = MathF.Min(10f, p.Skin.Shape.Radius);
                for (int i = 0; i < hits.PlayRows.Count; i++)
                {
                    var (playIndex, rect) = hits.PlayRows[i];
                    var row = new FocusTarget(rect, rowRadius, 0f, hits.PlaysViewport);
                    if (playIndex == scene.SelectedPlayIndex) targets.AddFocus(FocusPlays, row);
                    targets.AddHover(row);
                }
            }

            if (hits.CloseButton.Width > 0f)
                FocusTargets.Button(p, targets, FocusClose, hits.CloseButton);

            return targets;
        }

        private List<string> FocusOrderUnlocked()
        {
            var order = new List<string> { FocusTabs };
            if (loadState == ProfileLoadState.Error)
                order.Add(FocusRetry);
            else if (loadState == ProfileLoadState.Success && summary?.TopPlays.Count > 0)
                order.Add(FocusPlays);
            order.Add(FocusClose);
            return order;
        }

        private void MovePlaySelectionUnlocked(int delta)
        {
            if (loadState != ProfileLoadState.Success || summary == null || summary.TopPlays.Count == 0)
                return;
            SetPlaySelectionUnlocked(selectedPlayIndex + delta);
        }

        private void SetPlaySelectionUnlocked(int target)
        {
            if (loadState != ProfileLoadState.Success || summary == null || summary.TopPlays.Count == 0)
                return;
            selectedPlayIndex = Math.Clamp(target, 0, summary.TopPlays.Count - 1);
            EnsureSelectedPlayVisibleUnlocked();
        }

        private void EnsureSelectedPlayVisibleUnlocked()
        {
            var frame = drawn;
            float viewportH = frame.HasFrame && frame.Hits.PlaysViewport.Height > 0f
                ? frame.Hits.PlaysViewport.Height
                : 560f;
            float rowTop = selectedPlayIndex * ProfileOverlayView.PlayRowHeight;
            float rowBottom = rowTop + ProfileOverlayView.PlayRowHeight;
            if (rowTop < scroll)
                scroll = rowTop;
            else if (rowBottom > scroll + viewportH)
                scroll = MathF.Max(0f, rowBottom - viewportH);
        }

        private KeymodeKey ActiveKeymodeUnlocked() =>
            tabs.Count > 0 && activeTabIndex >= 0 && activeTabIndex < tabs.Count
                ? tabs[activeTabIndex].Keymode
                : KeymodeKey.Typing;

        private int FindTabIndexUnlocked(KeymodeKey? keymode)
        {
            if (keymode is KeymodeKey target)
            {
                int idx = tabs.FindIndex(t => t.Keymode == target);
                if (idx >= 0) return idx;
            }
            return 0;
        }

        private List<ProfileModeTab> ResolveTabsSafe(KeymodeKey? includeKeymode)
        {
            var list = new List<ProfileModeTab>();
            try
            {
                var supplied = getModeTabs();
                if (supplied != null)
                {
                    for (int i = 0; i < supplied.Count; i++)
                    {
                        if (supplied[i].Keymode.IsValid && !list.Any(t => t.Keymode == supplied[i].Keymode))
                            list.Add(supplied[i]);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[WARN] ERR_PROFILE_TABS_FAILED: {ex.Message}");
            }

            if (list.Count == 0)
                list.AddRange(DefaultCoreTabs());

            if (includeKeymode is KeymodeKey extra && extra.IsValid && !list.Any(t => t.Keymode == extra))
                list.Add(new ProfileModeTab(extra, 0));

            list.Sort(static (a, b) => SongSelectKeymodeTabs.CompareKeymodes(a.Keymode, b.Keymode));
            return list;
        }

        private static IReadOnlyList<ProfileModeTab> DefaultCoreTabs()
        {
            var core = SongSelectKeymodeTabs.CoreKeymodes;
            var result = new ProfileModeTab[core.Count];
            for (int i = 0; i < core.Count; i++)
                result[i] = new ProfileModeTab(core[i], 0);
            return result;
        }
    }
}
