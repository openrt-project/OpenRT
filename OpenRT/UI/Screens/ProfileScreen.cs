using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using Veldrid;

namespace OpenRT.UI.Screens
{
    /// <summary>The controls of the profile page the keyboard focus moves between, in Tab order.</summary>
    public enum ProfileFocus
    {
        Rail,
        Modes,
        Picture,
        Period,
        Measure,
        MainChart,
        Dots,
        Calendar,
        Plays,
        FindChart,
        Retry
    }

    /// <summary>What the profile page needs from the game around it.</summary>
    public sealed class ProfileScreenEnvironment
    {
        public required Func<KeymodeKey, CancellationToken, Task<ProfileModeSummary>> LoadSummary { get; init; }

        /// <summary>Every play of a mode, in the order played, read off the update thread.</summary>
        public Func<KeymodeKey, CancellationToken, Task<IReadOnlyList<ProfilePlay>>> LoadHistory { get; init; } =
            (_, _) => Task.FromResult<IReadOnlyList<ProfilePlay>>(Array.Empty<ProfilePlay>());

        /// <summary>Runs work that must not hold up a frame.</summary>
        public Action<Action> Background { get; init; } = work => Task.Run(work);

        /// <summary>The time zone days are counted in.</summary>
        public TimeZoneInfo Zone { get; init; } = TimeZoneInfo.Local;

        public Func<DateTime> UtcNow { get; init; } = () => DateTime.UtcNow;

        /// <summary>The mode tabs, read off the update thread.</summary>
        public Func<CancellationToken, Task<IReadOnlyList<ProfileModeTab>>> LoadModeTabs { get; init; } =
            _ => Task.FromResult<IReadOnlyList<ProfileModeTab>>(Array.Empty<ProfileModeTab>());

        public Func<ProfilePlayerIdentity> Identity { get; init; } = () => ProfilePlayerIdentity.Default;

        /// <summary>The header player's model, read on the draw thread; null draws no player.</summary>
        public Func<NowPlaying?> Player { get; init; } = () => null;

        /// <summary>A press on the header player; the number is where on the song a seek goes, 0 to 1.</summary>
        public Action<MusicPlayerAction, double> PlayerAction { get; init; } = (_, _) => { };

        public Func<MenuRailStyle> RailStyle { get; init; } = () => MenuRailStyle.IconsAndLabels;

        /// <summary>Opens what the rail entry at this position leads to.</summary>
        public Action<int> OpenRail { get; init; } = _ => { };

        /// <summary>Takes the player to where the picture and the name are chosen.</summary>
        public Action ChangePicture { get; init; } = () => { };

        /// <summary>Leaves for song select on the mode's tab.</summary>
        public Action<KeymodeKey> FindChart { get; init; } = _ => { };

        public Action Closed { get; init; } = () => { };
    }

    /// <summary>
    /// The profile page: its mode, focus and pointer, and its input. Loads run off the update thread and are
    /// generation-counted, so a fast switch of mode never shows the numbers of another mode.
    /// </summary>
    public sealed partial class ProfileScreen : IDisposable
    {
        private const float WheelStep = 72f;

        private static readonly ProfileFocus[] Stops = Enum.GetValues<ProfileFocus>();

        private sealed record DrawnFrame(IReadOnlyList<ProfileHit> Hits, IReadOnlyList<Vector2> MainPoints, IReadOnlyList<Vector2> DotPoints);

        private static readonly DrawnFrame NothingDrawn = new(Array.Empty<ProfileHit>(), Array.Empty<Vector2>(), Array.Empty<Vector2>());

        private readonly record struct LoadStart(
            long Generation, KeymodeKey Keymode, CancellationTokenSource Cts, CancellationTokenSource? Previous);

        private readonly ProfileScreenEnvironment environment;
        private readonly ProfileView view = new();
        private readonly object sync = new();

        private bool disposed;
        private bool isOpen;
        private ProfileLoadState loadState = ProfileLoadState.Idle;
        private List<ProfileModeTab> tabs = new();
        private int activeTab;
        private ProfileModeSummary? summary;
        private float scroll;
        private int selectedPlay;
        private ProfileFocus focus = ProfileFocus.Modes;
        private int railEntry;
        private Vector2? hover;
        private double? dragSeek;
        private long generation;
        private CancellationTokenSource? activeCts;
        private Task activeLoadTask = Task.CompletedTask;
        private volatile DrawnFrame drawn = NothingDrawn;

        public ProfileScreen(ProfileScreenEnvironment environment)
        {
            this.environment = environment ?? throw new ArgumentNullException(nameof(environment));
        }

        public FocusVisibility Visibility { get; set; } = new();
        public float SmallestTextSize { get; private set; } = float.MaxValue;

        public bool IsOpen { get { lock (sync) return isOpen; } }
        public ProfileLoadState LoadState { get { lock (sync) return loadState; } }
        public ProfileModeSummary? Summary { get { lock (sync) return summary; } }
        public IReadOnlyList<ProfileModeTab> Tabs { get { lock (sync) return tabs.ToList(); } }
        public int ActiveTabIndex { get { lock (sync) return activeTab; } }
        public KeymodeKey ActiveKeymode { get { lock (sync) return ActiveKeymodeUnlocked(); } }
        public float ScrollOffset { get { lock (sync) return scroll; } }
        public int SelectedPlayIndex { get { lock (sync) return selectedPlay; } }
        public ProfileFocus Focus { get { lock (sync) return focus; } }
        public Task ActiveLoadTask { get { lock (sync) return activeLoadTask; } }

        /// <summary>What the last drawn frame can be clicked on.</summary>
        public IReadOnlyList<ProfileHit> Hits => drawn.Hits;

        /// <summary>Opens the page on <paramref name="initialKeymode"/> and starts to load it.</summary>
        public void Open(KeymodeKey? initialKeymode = null)
        {
            var keymode = initialKeymode is { IsValid: true } wanted ? wanted : KeymodeKey.Typing;
            LoadStart start;
            lock (sync)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                tabs = WithCoreTabs(Array.Empty<ProfileModeTab>(), keymode);
                activeTab = Math.Max(0, tabs.FindIndex(t => t.Keymode == keymode));
                isOpen = true;
                focus = ProfileFocus.Modes;
                hover = null;
                dragSeek = null;
                drawn = NothingDrawn;
                start = PrepareLoadUnlocked(keymode);
            }
            StartLoad(start, withTabs: true);
        }

        /// <summary>Leaves the page, cancels its loads and tells the game once.</summary>
        public void Close()
        {
            bool wasOpen;
            CancellationTokenSource? previous;
            lock (sync)
            {
                wasOpen = isOpen;
                isOpen = false;
                hover = null;
                dragSeek = null;
                generation++;
                previous = activeCts;
                activeCts = null;
            }
            CancelQuietly(previous);
            if (wasOpen) environment.Closed();
        }

        /// <summary>Closes without telling the game, which is shutting down.</summary>
        public void Dispose()
        {
            CancellationTokenSource? previous;
            lock (sync)
            {
                if (disposed) return;
                disposed = true;
                isOpen = false;
                generation++;
                previous = activeCts;
                activeCts = null;
            }
            CancelQuietly(previous);
        }

        // ---------------------------------------------------------------- loading

        public bool SelectTab(int index)
        {
            LoadStart? start;
            lock (sync) start = SelectTabUnlocked(index);
            if (start is not { } load) return false;
            StartLoad(load);
            return true;
        }

        public bool SelectKeymode(KeymodeKey keymode)
        {
            LoadStart? start;
            lock (sync)
            {
                int index = tabs.FindIndex(t => t.Keymode == keymode);
                start = index >= 0 ? SelectTabUnlocked(index) : null;
            }
            if (start is not { } load) return false;
            StartLoad(load);
            return true;
        }

        public bool Retry()
        {
            LoadStart start;
            lock (sync)
            {
                if (disposed || !isOpen) return false;
                start = PrepareLoadUnlocked(ActiveKeymodeUnlocked());
            }
            StartLoad(start);
            return true;
        }

        private LoadStart? SelectTabUnlocked(int index)
        {
            if (disposed || !isOpen || index < 0 || index >= tabs.Count || index == activeTab) return null;
            activeTab = index;
            return PrepareLoadUnlocked(tabs[activeTab].Keymode);
        }

        private LoadStart? CycleTabUnlocked(int direction) =>
            tabs.Count <= 1 ? null : SelectTabUnlocked(FocusNavigator.Step(tabs.Count, activeTab, direction));

        private LoadStart PrepareLoadUnlocked(KeymodeKey keymode)
        {
            long next = ++generation;
            var previous = activeCts;
            activeCts = new CancellationTokenSource();
            loadState = ProfileLoadState.Loading;
            ForgetHistoryUnlocked();
            summary = null;
            scroll = 0f;
            selectedPlay = 0;
            return new LoadStart(next, keymode, activeCts, previous);
        }

        private void StartLoad(LoadStart start, bool withTabs = false)
        {
            CancelQuietly(start.Previous);
            var token = start.Cts.Token;
            var task = LoadAsync(start.Generation, start.Keymode, token);
            if (withTabs) task = Task.WhenAll(task, LoadTabsAsync(token));
            lock (sync)
            {
                if (!disposed && start.Generation == generation) activeLoadTask = task;
            }
        }

        private static void CancelQuietly(CancellationTokenSource? cts)
        {
            if (cts == null) return;
            try { cts.Cancel(); }
            catch (ObjectDisposedException) { }
        }

        private async Task LoadAsync(long load, KeymodeKey keymode, CancellationToken token)
        {
            try
            {
                if (token.IsCancellationRequested) return;
                var reading = environment.LoadHistory(keymode, token);
                var result = await environment.LoadSummary(keymode, token).ConfigureAwait(false);
                var plays = await reading.ConfigureAwait(false);
                (ProfileFilter, ProfileMeasure) filtered;
                lock (sync) filtered = Wanted;
                var built = Insights(plays, filtered);
                lock (sync)
                {
                    if (disposed || !isOpen || load != generation || token.IsCancellationRequested) return;
                    summary = result ?? throw new InvalidOperationException("ERR_PROFILE_SUMMARY_NULL: profile loader returned null.");
                    loadState = ProfileLoadState.Success;
                    TakeHistoryUnlocked(plays, filtered, built);
                    if (focus == ProfileFocus.Retry) focus = ProfileFocus.Modes;
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // Superseded by a newer mode, by leaving the page or by disposal.
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[WARN] ERR_PROFILE_LOAD_FAILED: {keymode}: {ex.Message}");
                lock (sync)
                {
                    if (disposed || !isOpen || load != generation) return;
                    summary = null;
                    loadState = ProfileLoadState.Error;
                    focus = ProfileFocus.Retry;
                }
            }
        }

        // The tabs do not depend on the mode shown, so a switch of mode neither cancels nor repeats them.
        private async Task LoadTabsAsync(CancellationToken token)
        {
            try
            {
                var loaded = await environment.LoadModeTabs(token).ConfigureAwait(false);
                if (loaded == null) return;
                lock (sync)
                {
                    if (disposed || !isOpen) return;
                    var shown = ActiveKeymodeUnlocked();
                    tabs = WithCoreTabs(loaded, shown);
                    activeTab = Math.Max(0, tabs.FindIndex(t => t.Keymode == shown));
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // The page moved on before the tabs were read; the next opening reads them again.
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[WARN] ERR_PROFILE_TABS_FAILED: {ex.Message}");
            }
        }

        private static List<ProfileModeTab> WithCoreTabs(IReadOnlyList<ProfileModeTab> supplied, KeymodeKey include)
        {
            var list = new List<ProfileModeTab>();
            foreach (var tab in supplied)
            {
                if (tab.Keymode.IsValid && !list.Any(t => t.Keymode == tab.Keymode)) list.Add(tab);
            }
            foreach (var keymode in SongSelectKeymodeTabs.CoreKeymodes.Append(include))
            {
                if (!list.Any(t => t.Keymode == keymode)) list.Add(new ProfileModeTab(keymode, 0));
            }
            list.Sort(static (a, b) => SongSelectKeymodeTabs.CompareKeymodes(a.Keymode, b.Keymode));
            return list;
        }

        private KeymodeKey ActiveKeymodeUnlocked() =>
            activeTab >= 0 && activeTab < tabs.Count ? tabs[activeTab].Keymode : KeymodeKey.Typing;

        // ---------------------------------------------------------------- keyboard

        /// <summary>The stops Tab walks through, for what the page shows now.</summary>
        public List<ProfileFocus> FocusOrder()
        {
            lock (sync) return FocusOrderUnlocked();
        }

        private List<ProfileFocus> FocusOrderUnlocked() => Stops.Where(OffersUnlocked).ToList();

        private bool OffersUnlocked(ProfileFocus stop) => stop switch
        {
            ProfileFocus.Plays => loadState == ProfileLoadState.Success && summary?.TopPlays.Count > 0,
            ProfileFocus.FindChart => loadState == ProfileLoadState.Success && summary is { HasPlays: false },
            ProfileFocus.Retry => loadState == ProfileLoadState.Error,
            ProfileFocus.Period or ProfileFocus.Measure or ProfileFocus.MainChart or ProfileFocus.Dots or ProfileFocus.Calendar => HasGraphsUnlocked(),
            _ => true
        };

        /// <summary>A key press; false for a key the page has no use for, so that Esc can close it.</summary>
        public bool HandleKey(Key key, ModifierKeys modifiers)
        {
            LoadStart? load = null;
            Action? after = null;
            bool used = true;
            lock (sync)
            {
                if (disposed || !isOpen || key == Key.Escape) return false;
                switch (FocusNavigator.Classify(key, modifiers))
                {
                    case FocusCommand.NextSection:
                        load = CycleTabUnlocked(1);
                        break;
                    case FocusCommand.PreviousSection:
                        load = CycleTabUnlocked(-1);
                        break;
                    case FocusCommand.NextStop:
                        focus = FocusNavigator.Next(FocusOrderUnlocked(), focus, 1);
                        break;
                    case FocusCommand.PreviousStop:
                        focus = FocusNavigator.Next(FocusOrderUnlocked(), focus, -1);
                        break;
                    case FocusCommand.Activate:
                        after = ActivateUnlocked(out load);
                        break;
                    default:
                        used = NavigateUnlocked(key, modifiers, out load);
                        break;
                }
            }
            if (load is { } start) StartLoad(start);
            after?.Invoke();
            return used;
        }

        private Action? ActivateUnlocked(out LoadStart? load)
        {
            load = null;
            switch (focus)
            {
                case ProfileFocus.Rail:
                    int entry = railEntry;
                    return () => environment.OpenRail(entry);
                case ProfileFocus.Picture:
                    return environment.ChangePicture;
                case ProfileFocus.Period:
                    return StepPeriodUnlocked(1, wrap: true);
                case ProfileFocus.Measure:
                    return StepMeasureUnlocked(1, wrap: true);
                case ProfileFocus.FindChart when OffersUnlocked(ProfileFocus.FindChart):
                    var keymode = ActiveKeymodeUnlocked();
                    return () => environment.FindChart(keymode);
                case ProfileFocus.Retry when OffersUnlocked(ProfileFocus.Retry):
                    load = PrepareLoadUnlocked(ActiveKeymodeUnlocked());
                    return null;
                default:
                    return null;
            }
        }

        private bool NavigateUnlocked(Key key, ModifierKeys modifiers, out LoadStart? load)
        {
            load = null;
            if (NavigateGraphsUnlocked(key)) return true;
            switch (key)
            {
                case Key.Left:
                    load = CycleTabUnlocked(-1);
                    return true;
                case Key.Right:
                    load = CycleTabUnlocked(1);
                    return true;
                case Key.Up:
                    AlongUnlocked(-1);
                    return true;
                case Key.Down:
                    AlongUnlocked(1);
                    return true;
                case Key.PageUp:
                    AlongUnlocked(-5);
                    return true;
                case Key.PageDown:
                    AlongUnlocked(5);
                    return true;
                case Key.Home:
                    AlongUnlocked(int.MinValue / 2);
                    return true;
                case Key.End:
                    AlongUnlocked(int.MaxValue / 2);
                    return true;
                case Key.R when !modifiers.HasFlag(ModifierKeys.Control) && loadState == ProfileLoadState.Error:
                    load = PrepareLoadUnlocked(ActiveKeymodeUnlocked());
                    return true;
                default:
                    return false;
            }
        }

        private void AlongUnlocked(int steps)
        {
            if (focus == ProfileFocus.Rail)
            {
                railEntry = (int)Math.Clamp((long)railEntry + steps, 0, MenuRail.Entries.Count - 1);
                return;
            }
            if (summary == null || summary.TopPlays.Count == 0) return;
            focus = ProfileFocus.Plays;
            selectedPlay = (int)Math.Clamp((long)selectedPlay + steps, 0, summary.TopPlays.Count - 1);
            float top = selectedPlay * ProfileView.PlayRowPitch, height = ProfileView.TopPlaysArea.Height;
            if (top < scroll) scroll = top;
            else if (top + ProfileView.PlayRowPitch > scroll + height) scroll = top + ProfileView.PlayRowPitch - height;
        }

        // ---------------------------------------------------------------- pointer

        private static ProfileHit? HitAt(IReadOnlyList<ProfileHit> hits, Vector2 canvasPoint)
        {
            // Later hits lie over earlier ones.
            for (int i = hits.Count - 1; i >= 0; i--)
            {
                if (hits[i].Rect.Contains(canvasPoint)) return hits[i];
            }
            return null;
        }

        public void PointerDown(Vector2 canvasPoint)
        {
            var frame = drawn;
            LoadStart? load = null;
            Action? after = null;
            lock (sync)
            {
                if (disposed || !isOpen) return;
                hover = canvasPoint;
                dragSeek = null;
                if (HitAt(frame.Hits, canvasPoint) is not { } hit) return;
                switch (hit.Kind)
                {
                    case ProfileHitKind.Rail:
                        focus = ProfileFocus.Rail;
                        railEntry = hit.Index;
                        after = () => environment.OpenRail(hit.Index);
                        break;
                    case ProfileHitKind.Mode:
                        focus = ProfileFocus.Modes;
                        load = SelectTabUnlocked(hit.Index);
                        break;
                    case ProfileHitKind.ModeStep:
                        focus = ProfileFocus.Modes;
                        load = CycleTabUnlocked(hit.Index);
                        break;
                    case ProfileHitKind.Player:
                        var action = (MusicPlayerAction)hit.Index;
                        if (action == MusicPlayerAction.Seek) dragSeek = MusicPlayerBar.SeekFraction(hit.Rect, canvasPoint.X);
                        else after = () => environment.PlayerAction(action, 0.0);
                        break;
                    case ProfileHitKind.Picture:
                        focus = ProfileFocus.Picture;
                        after = environment.ChangePicture;
                        break;
                    case ProfileHitKind.Period:
                        focus = ProfileFocus.Period;
                        after = SetPeriodUnlocked((ProfilePeriod)hit.Index);
                        break;
                    case ProfileHitKind.Measure:
                        focus = ProfileFocus.Measure;
                        after = SetMeasureUnlocked((ProfileMeasure)hit.Index);
                        break;
                    case ProfileHitKind.Calendar:
                        focus = ProfileFocus.Calendar;
                        break;
                    case ProfileHitKind.MainChart:
                        focus = ProfileFocus.MainChart;
                        break;
                    case ProfileHitKind.Dots:
                        focus = ProfileFocus.Dots;
                        break;
                    case ProfileHitKind.PlayRow:
                        focus = ProfileFocus.Plays;
                        selectedPlay = hit.Index;
                        break;
                    case ProfileHitKind.FindChart:
                        focus = ProfileFocus.FindChart;
                        var keymode = ActiveKeymodeUnlocked();
                        after = () => environment.FindChart(keymode);
                        break;
                    case ProfileHitKind.Retry:
                        focus = ProfileFocus.Retry;
                        load = PrepareLoadUnlocked(ActiveKeymodeUnlocked());
                        break;
                }
            }
            if (load is { } start) StartLoad(start);
            after?.Invoke();
        }

        public void PointerMoved(Vector2 canvasPoint)
        {
            var frame = drawn;
            lock (sync)
            {
                hover = canvasPoint;
                PointAtGraphsUnlocked(canvasPoint, frame);
                if (dragSeek == null) return;
                foreach (var hit in frame.Hits)
                {
                    if (hit.Kind == ProfileHitKind.Player && hit.Index == (int)MusicPlayerAction.Seek)
                        dragSeek = MusicPlayerBar.SeekFraction(hit.Rect, canvasPoint.X);
                }
            }
        }

        public void PointerUp(Vector2 canvasPoint)
        {
            PointerMoved(canvasPoint);
            double? seek;
            lock (sync)
            {
                seek = dragSeek;
                dragSeek = null;
            }
            if (seek is double fraction) environment.PlayerAction(MusicPlayerAction.Seek, fraction);
        }

        public void Wheel(float notches)
        {
            if (!float.IsFinite(notches) || notches == 0f) return;
            lock (sync)
            {
                if (disposed || !isOpen || summary == null) return;
                scroll = Math.Clamp(scroll - notches * WheelStep, 0f, ProfileView.MaxTopScroll(summary.TopPlays.Count));
            }
        }

        /// <summary>Forgets a held press, as when the window loses focus.</summary>
        public void CancelPointer()
        {
            lock (sync) dragSeek = null;
        }

        // ---------------------------------------------------------------- drawing

        /// <summary>Draws the page over the whole window (draw thread).</summary>
        public void Draw(VeldridRenderer renderer, Func<PreviewChart, UiSkin> theme, UiImageCache images, PreviewChart backdrop)
        {
            if (!IsOpen) return;
            UiPainter.ResetTextSizeTracking();
            renderer.SetVirtualViewport(ProfileView.Width, ProfileView.Height);
            images.BeginFrame();
            Draw(new UiPainter(renderer, theme(backdrop), images), backdrop.BackgroundPath);
        }

        /// <summary>Draws the page onto <paramref name="p"/>, whose canvas is <see cref="ProfileView.Width"/> wide.</summary>
        public void Draw(UiPainter p, string? backdrop = null)
        {
            var identity = environment.Identity() ?? ProfilePlayerIdentity.Default;
            var player = environment.Player();
            var rail = environment.RailStyle();
            ProfileScene scene;
            ProfileFocus focused;
            int entry;
            lock (sync)
            {
                if (disposed || !isOpen) return;
                scene = new ProfileScene
                {
                    Player = identity,
                    Tabs = tabs.ToList(),
                    ActiveTab = activeTab,
                    LoadState = loadState,
                    Summary = summary,
                    Scroll = scroll,
                    SelectedPlay = selectedPlay,
                    NowPlaying = player,
                    PlayerPointer = new MusicPlayerPointer(hover, dragSeek),
                    RailStyle = rail,
                    RailTooltip = NamedRailEntry(rail),
                    Period = period,
                    Insights = insights,
                    MainTip = MainTipUnlocked(),
                    DotTip = DotTipUnlocked(),
                    Measure = measure,
                    DayTip = DayTipUnlocked()
                };
                focused = focus;
                entry = railEntry;
            }

            var hits = view.Draw(p, scene, backdrop);
            PaintLook(p, hits, scene, focused, entry);
            SmallestTextSize = UiPainter.SmallestTextSize;
            drawn = new DrawnFrame(hits, view.MainPoints, view.DotPoints);
        }

        // The entry an icons-only rail names: the one under the pointer, or else the one the keyboard is on.
        private int NamedRailEntry(MenuRailStyle style)
        {
            int under = hover is { } at ? MenuRail.IndexAt(at, style, ProfileView.Height) : -1;
            return under < 0 && focus == ProfileFocus.Rail && Visibility.Visible ? railEntry : under;
        }

        // The hover wash and the focus ring, on the one part each.
        private void PaintLook(UiPainter p, IReadOnlyList<ProfileHit> hits, ProfileScene scene, ProfileFocus focused, int entry)
        {
            (ProfileHitKind Kind, int Index) part = focused switch
            {
                ProfileFocus.Rail => (ProfileHitKind.Rail, entry),
                ProfileFocus.Modes => (ProfileHitKind.Mode, scene.ActiveTab),
                ProfileFocus.Picture => (ProfileHitKind.Picture, -1),
                ProfileFocus.Period => (ProfileHitKind.Period, (int)scene.Period),
                ProfileFocus.MainChart => (ProfileHitKind.MainChart, -1),
                ProfileFocus.Dots => (ProfileHitKind.Dots, -1),
                ProfileFocus.Measure => (ProfileHitKind.Measure, (int)scene.Measure),
                ProfileFocus.Calendar => (ProfileHitKind.Calendar, -1),
                ProfileFocus.Plays => (ProfileHitKind.PlayRow, scene.SelectedPlay),
                ProfileFocus.FindChart => (ProfileHitKind.FindChart, -1),
                _ => (ProfileHitKind.Retry, -1)
            };
            ProfileHit? under = null, marked = null;
            foreach (var hit in hits)
            {
                // The player draws its own hover.
                if (hit.Kind == ProfileHitKind.Player) continue;
                if (scene.PlayerPointer.Position is { } at && hit.Rect.Contains(at)) under = hit;
                if (marked == null && hit.Kind == part.Kind && hit.Index == part.Index) marked = hit;
            }
            if (under is { } hovered) FocusLook.Hover(p, TargetOf(p, hovered));
            if (Visibility.Visible && marked is { } ringed) FocusLook.Ring(p, TargetOf(p, ringed));
        }

        private static FocusTarget TargetOf(UiPainter p, ProfileHit hit) =>
            new(hit.Rect, Math.Min(10f, p.Skin.Shape.Radius), 0f, hit.Kind == ProfileHitKind.PlayRow ? ProfileView.TopPlaysArea : null);
    }
}
