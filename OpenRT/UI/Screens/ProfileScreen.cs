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
        View,
        Period,
        Grade,
        Speed,
        Mods,
        Clear,
        Search,
        BestOnly,
        Columns,
        List,
        Measure,
        MainChart,
        Dots,
        Calendar,
        Plays,
        SeeAll,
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

        /// <summary>Whether each layout has a mode tab of its own; else those with a number of lanes share one.</summary>
        public Func<bool> RatesByLayout { get; init; } = () => false;

        /// <summary>
        /// Shows a saved play's results, or starts its replay: the path of the replay, and the hash of its chart with the name
        /// of the difficulty, because charts with the same notes share the hash.
        /// </summary>
        public Action<string, string, string?, bool> OpenPlay { get; init; } = (_, _, _, _) => { };

        /// <summary>
        /// Leaves for song select on the chart of this hash and difficulty name, to play it in the page's keymode.
        /// </summary>
        public Action<string, string?, KeymodeKey> PlayChart { get; init; } = (_, _, _) => { };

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
            long Generation, KeymodeKey Keymode, CancellationTokenSource Cts, CancellationTokenSource? Previous,
            CancellationTokenSource? Tabs, CancellationTokenSource? PreviousTabs);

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
        // The mode tabs do not depend on the mode shown, so a switch of mode leaves their read running.
        private CancellationTokenSource? tabsCts;
        // Every read begun and not yet over, those of loads since replaced included: each one reads the database.
        private readonly List<Task> reads = new();
        private Task activeLoadTask = Task.CompletedTask;
        // A change no read has begun since, and whether a read for one is under way.
        private bool refreshDue, refreshRunning;
        private Task activeRefreshTask = Task.CompletedTask;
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
        public Task ActiveRefreshTask { get { lock (sync) return activeRefreshTask; } }

        /// <summary>What the last drawn frame can be clicked on.</summary>
        public IReadOnlyList<ProfileHit> Hits => drawn.Hits;

        /// <summary>Opens the page on <paramref name="initialKeymode"/> and starts to load it.</summary>
        public void Open(KeymodeKey? initialKeymode = null) => Open(initialKeymode, asLeft: false);

        private void Open(KeymodeKey? initialKeymode, bool asLeft)
        {
            var keymode = initialKeymode is { IsValid: true } wanted ? wanted : KeymodeKey.Typing;
            LoadStart start;
            lock (sync)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                tabs = WithCoreTabs(Array.Empty<ProfileModeTab>(), keymode);
                activeTab = Math.Max(0, tabs.FindIndex(t => SameTab(t.Keymode, keymode)));
                isOpen = true;
                ArriveUnlocked(asLeft);
                hover = null;
                dragSeek = null;
                drawn = NothingDrawn;
                start = PrepareLoadUnlocked(keymode, readTabs: true);
            }
            StartLoad(start);
        }

        /// <summary>Leaves the page, cancels its loads and tells the game once.</summary>
        public void Close()
        {
            bool wasOpen;
            CancellationTokenSource? previous, previousTabs;
            lock (sync)
            {
                wasOpen = isOpen;
                isOpen = false;
                hover = null;
                dragSeek = null;
                generation++;
                // Drops a rebuild of the graphs and the list that is still running.
                insightsRequest++;
                previous = activeCts;
                activeCts = null;
                previousTabs = tabsCts;
                tabsCts = null;
            }
            CancelQuietly(previous);
            CancelQuietly(previousTabs);
            if (wasOpen) environment.Closed();
        }

        /// <summary>Closes without telling the game, which is shutting down.</summary>
        public void Dispose()
        {
            CancellationTokenSource? previous, previousTabs;
            lock (sync)
            {
                if (disposed) return;
                disposed = true;
                isOpen = false;
                generation++;
                // Drops a rebuild of the graphs and the list that is still running.
                insightsRequest++;
                previous = activeCts;
                activeCts = null;
                previousTabs = tabsCts;
                tabsCts = null;
            }
            CancelQuietly(previous);
            CancelQuietly(previousTabs);
        }

        /// <summary>
        /// Waits until every read the page began is over, for at most <paramref name="limit"/>, so that the database can be
        /// closed. False when one is still running.
        /// </summary>
        public bool WaitForReads(TimeSpan limit)
        {
            Task[] pending;
            lock (sync) pending = reads.ToArray();
            return Task.WaitAll(pending, limit);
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
                int index = tabs.FindIndex(t => SameTab(t.Keymode, keymode));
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
                start = RetryUnlocked();
            }
            StartLoad(start);
            return true;
        }

        /// <summary>
        /// Reads what an open page shows once more, after plays were saved or judged, without a loading state. Any thread may
        /// call it.
        /// </summary>
        public void Refresh()
        {
            lock (sync)
            {
                if (disposed || !isOpen) return;
                refreshDue = true;
                StartRefreshUnlocked();
            }
        }

        // A load still under way may have read before the change, so the refresh starts at its end. A page that failed to
        // load reads everything anew on Retry.
        private void StartRefreshUnlocked()
        {
            if (!refreshDue || refreshRunning || disposed || !isOpen || loadState != ProfileLoadState.Success) return;
            refreshRunning = true;
            activeRefreshTask = Task.Run(RefreshAsync);
            TrackUnlocked(activeRefreshTask);
        }

        // One read at a time, and one more for whatever changed while it ran. What is shown stays until a read succeeds.
        private async Task RefreshAsync()
        {
            while (true)
            {
                long load;
                KeymodeKey keymode;
                CancellationToken token, tabsToken;
                lock (sync)
                {
                    if (!refreshDue || disposed || !isOpen || loadState != ProfileLoadState.Success)
                    {
                        refreshRunning = false;
                        return;
                    }
                    refreshDue = false;
                    load = generation;
                    keymode = ActiveKeymodeUnlocked();
                    token = activeCts!.Token;
                    tabsToken = tabsCts!.Token;
                }

                try
                {
                    var summing = Begin(() => environment.LoadSummary(keymode, token));
                    var reading = Begin(() => environment.LoadHistory(keymode, token));
                    await Task.WhenAll(summing, reading, LoadTabsAsync(tabsToken)).ConfigureAwait(false);
                    var result = await summing.ConfigureAwait(false)
                        ?? throw new InvalidOperationException("ERR_PROFILE_SUMMARY_NULL: profile loader returned null.");
                    var plays = await reading.ConfigureAwait(false);
                    ProfileRequest asked;
                    lock (sync) asked = Wanted;
                    while (true)
                    {
                        var built = Insights(plays, asked);
                        lock (sync)
                        {
                            // The mode was switched or the page left meanwhile.
                            if (disposed || !isOpen || load != generation) break;
                            if (asked == Wanted)
                            {
                                TakeRefreshUnlocked(result, plays, built);
                                break;
                            }
                            // A choice made meanwhile is worked out from the new plays.
                            asked = Wanted;
                        }
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    // Superseded by a newer mode, by leaving the page or by disposal.
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[WARN] ERR_PROFILE_REFRESH_FAILED: {keymode}: {ex.Message}");
                }
            }
        }

        private LoadStart? SelectTabUnlocked(int index)
        {
            if (disposed || !isOpen || index < 0 || index >= tabs.Count || index == activeTab) return null;
            activeTab = index;
            ForgetPlaceUnlocked();
            return PrepareLoadUnlocked(tabs[activeTab].Keymode);
        }

        private LoadStart? CycleTabUnlocked(int direction) =>
            tabs.Count <= 1 ? null : SelectTabUnlocked(FocusNavigator.Step(tabs.Count, activeTab, direction));

        // A retry reads the mode tabs again as well: they may be what could not be read.
        private LoadStart RetryUnlocked()
        {
            MenuClick.Ask();
            return PrepareLoadUnlocked(ActiveKeymodeUnlocked(), readTabs: true);
        }

        private LoadStart PrepareLoadUnlocked(KeymodeKey keymode, bool readTabs = false)
        {
            long next = ++generation;
            var previous = activeCts;
            activeCts = new CancellationTokenSource();
            CancellationTokenSource? previousTabs = null;
            if (readTabs)
            {
                previousTabs = tabsCts;
                tabsCts = new CancellationTokenSource();
            }
            loadState = ProfileLoadState.Loading;
            // This load reads whatever changed before it.
            refreshDue = false;
            ForgetHistoryUnlocked();
            summary = null;
            scroll = 0f;
            selectedPlay = 0;
            return new LoadStart(next, keymode, activeCts, previous, readTabs ? tabsCts : null, previousTabs);
        }

        private void StartLoad(LoadStart start)
        {
            CancelQuietly(start.Previous);
            CancelQuietly(start.PreviousTabs);
            var task = LoadAsync(start.Generation, start.Keymode, start.Cts.Token);
            Track(task);
            if (start.Tabs != null)
            {
                var tabsTask = LoadTabsAsync(start.Tabs.Token);
                Track(tabsTask);
                task = Task.WhenAll(task, tabsTask);
            }
            lock (sync)
            {
                if (!disposed && start.Generation == generation) activeLoadTask = task;
            }
        }

        private void Track(Task read)
        {
            lock (sync) TrackUnlocked(read);
        }

        private void TrackUnlocked(Task read)
        {
            reads.RemoveAll(t => t.IsCompleted);
            reads.Add(read);
        }

        private static void CancelQuietly(CancellationTokenSource? cts)
        {
            if (cts == null) return;
            try { cts.Cancel(); }
            catch (ObjectDisposedException) { }
        }

        // A loader that throws before it returns its task fails the load as one whose task fails does.
        private static Task<T> Begin<T>(Func<Task<T>> read)
        {
            try
            {
                return read();
            }
            catch (Exception ex)
            {
                return Task.FromException<T>(ex);
            }
        }

        private async Task LoadAsync(long load, KeymodeKey keymode, CancellationToken token)
        {
            try
            {
                if (token.IsCancellationRequested) return;
                var summing = Begin(() => environment.LoadSummary(keymode, token));
                var reading = Begin(() => environment.LoadHistory(keymode, token));
                // Waits for both even when one fails, so that this load is not over while either still reads.
                await Task.WhenAll(summing, reading).ConfigureAwait(false);
                var result = await summing.ConfigureAwait(false);
                var plays = await reading.ConfigureAwait(false);
                ProfileRequest asked;
                lock (sync) asked = Wanted;
                var built = Insights(plays, asked);
                lock (sync)
                {
                    if (disposed || !isOpen || load != generation || token.IsCancellationRequested) return;
                    summary = result ?? throw new InvalidOperationException("ERR_PROFILE_SUMMARY_NULL: profile loader returned null.");
                    loadState = ProfileLoadState.Success;
                    TakeHistoryUnlocked(plays, asked, built);
                    StartRefreshUnlocked();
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

        private async Task LoadTabsAsync(CancellationToken token)
        {
            try
            {
                var loaded = await environment.LoadModeTabs(token).ConfigureAwait(false);
                if (loaded == null) return;
                lock (sync)
                {
                    if (disposed || !isOpen || token.IsCancellationRequested) return;
                    var shown = ActiveKeymodeUnlocked();
                    tabs = WithCoreTabs(loaded, shown);
                    activeTab = Math.Max(0, tabs.FindIndex(t => SameTab(t.Keymode, shown)));
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // The page was left or opened again, which reads them anew.
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[WARN] ERR_PROFILE_TABS_FAILED: {ex.Message}");
            }
        }

        // Whether the two layouts are counted on one tab.
        private bool SameTab(KeymodeKey one, KeymodeKey other) =>
            one == other || (!environment.RatesByLayout() && one.IsInterchangeableWith(other));

        // The layout asked for comes before the core modes, so that the tab of its lanes is named by it.
        private List<ProfileModeTab> WithCoreTabs(IReadOnlyList<ProfileModeTab> supplied, KeymodeKey include)
        {
            var list = new List<ProfileModeTab>();
            foreach (var tab in supplied)
            {
                if (tab.Keymode.IsValid && !list.Any(t => SameTab(t.Keymode, tab.Keymode))) list.Add(tab);
            }
            foreach (var keymode in SongSelectKeymodeTabs.CoreKeymodes.Prepend(include))
            {
                if (!list.Any(t => SameTab(t.Keymode, keymode))) list.Add(new ProfileModeTab(keymode, 0));
            }
            list.Sort(static (a, b) => a.Keymode.CompareTo(b.Keymode));
            return list;
        }

        private KeymodeKey ActiveKeymodeUnlocked() =>
            activeTab >= 0 && activeTab < tabs.Count ? tabs[activeTab].Keymode : KeymodeKey.Typing;

    }
}
