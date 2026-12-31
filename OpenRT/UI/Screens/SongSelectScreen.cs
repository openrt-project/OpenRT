using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using OpenRT.Beatmaps;
using OpenRT.Beatmaps.Filtering;
using OpenRT.Configuration;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Mods;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Input;
using OpenRT.Rating;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using Veldrid;

namespace OpenRT.UI.Screens
{
    /// <summary>The controls of song select that the keyboard focus moves between, in Tab order.</summary>
    public enum SongSelectFocus
    {
        /// <summary>The menu rail at the left, while it is shown; Up and Down move over its entries and Enter or Space opens one.</summary>
        Rail,

        /// <summary>The top-bar keymode tabs; only enters Tab order when more than one keymode is loaded.</summary>
        Tabs,

        /// <summary>The top-bar quick ruleset switcher; only enters Tab order when multiple rulesets exist for the active mode.</summary>
        Ruleset,

        /// <summary>The top-bar playback speed chip; enters Tab order in the persistent header, where Left/Right step speed and Enter resets to 1.00x.</summary>
        Speed,
        Mods,

        /// <summary>The top-bar Settings button, on a screen without the menu rail.</summary>
        Settings,

        /// <summary>The difficulty buttons under the song's details; Left and Right move over them and Enter or Space chooses one.</summary>
        Difficulties,

        /// <summary>The per-difficulty local offset stepper in the song's details; Left and Right adjust it and Enter or Space resets it.</summary>
        LocalOffset,

        /// <summary>The chosen-speed | All speeds segmented toggle in the "Scores" panel; Left and Right switch scopes.</summary>
        ScoreScope,

        /// <summary>The Played | R7 segmented toggle in the "Your best" panel; Left and Right switch modes.</summary>
        ScoreMode,

        /// <summary>The local score cards in the "Your best" panel; Up and Down move over them and Enter or Space opens Results.</summary>
        Scores,
        Search,

        /// <summary>The chart list; the arrow keys move its selection, and the focused row is the selected one.</summary>
        List
    }

    /// <summary>What the game knows about song select this frame, beyond the list itself.</summary>
    /// <param name="Items">The listed difficulties in order (all of them, or a search's matches).</param>
    /// <param name="SelectedIndex">The selected item, or -1.</param>
    /// <param name="Selected">The selected set and difficulty, which may be missing from <paramref name="Items"/> under a search.</param>
    /// <param name="KeepView">True when <paramref name="Items"/> replaced the previous list only to refresh its order or contents
    /// (ratings arrived), so the rows on screen stay where they are instead of the selection being centred again.</param>
    /// <param name="Player">What the music player in the top bar shows; null draws no player.</param>
    /// <param name="ModeTabs">The modes behind <paramref name="Tabs"/> with their song counts; without them every tab is shown.</param>
    /// <param name="RailActive">The menu rail entry to highlight; the rail is drawn with <paramref name="ShowPersistentHeader"/>.</param>
    public sealed record SongSelectInput(
        IReadOnlyList<ChartListItem> Items,
        int SelectedIndex,
        (BeatmapSet Set, BeatmapDifficulty Difficulty)? Selected,
        LibraryState State,
        (string Title, string Detail, float Progress)? Status,
        IReadOnlyList<string> Mods,
        string SearchText,
        string SearchPlaceholder,
        string SortLabel,
        string EmptyMessage,
        IReadOnlyList<string> EmptyActions,
        string? ListMessage,
        IReadOnlyList<(string Key, string Label)> Hints,
        string CountText,
        bool KeepView = false,
        NowPlaying? Player = null,
        IReadOnlyList<ScoreRow>? Scores = null,
        ScoreListState ScoreState = ScoreListState.Ready,
        string? ScoreStatusText = null,
        bool IsR7Scores = false,
        string? ScoreChartKey = null,
        IReadOnlyList<string>? Tabs = null,
        int ActiveTabIndex = 0,
        string? ActiveRulesetLabel = null,
        IReadOnlyList<string>? RulesetChoices = null,
        bool RulesetMenuOpen = false,
        int RulesetMenuHighlight = -1,
        KeymodeKey? ActiveKeymode = null,
        bool ShowPersistentHeader = false,
        SongSelectUserPill? UserPill = null,
        ScoringPopoverView? ScoringPopover = null,
        string? EmptyHeading = null,
        IReadOnlyList<SongSelectKeymodeTab>? ModeTabs = null,
        MenuRailStyle RailStyle = MenuRailStyle.IconsAndLabels,
        RailDestination RailActive = RailDestination.Play,
        double? BackdropDim = null,
        LaneLayouts? Layouts = null,
        int PlaybackRatePermille = PlaybackSpeed.DefaultPermille,
        bool AllSpeedsScores = false,
        int? LocalOffsetMs = null,
        bool? ShowOverallDifficulty = null,
        bool ScoresStale = false);

    /// <summary>
    /// Song select drawn with the UI kit on a 1920×1080 canvas. The game keeps the list, search and selection (in
    /// <see cref="ChartList"/>); this screen scrolls the list, turns library entries into the kit's chart
    /// rows, unpacks the art of the rows coming into view in the background, and reports what a click hit.
    /// </summary>
    public sealed class SongSelectScreen
    {
        public const float CanvasWidth = 1920f, CanvasHeight = 1080f;

        // Rows just outside the list are unpacked too, so a slow scroll finds their art already on disk.
        private const int ArtMarginRows = 2;

        /// <summary>The click regions of a drawn frame with the list they index, so a click resolves against what was shown.</summary>
        private sealed record DrawnFrame(IReadOnlyList<SongSelectHit> Hits, IReadOnlyList<ChartListItem> Items, BeatmapSet? Set)
        {
            /// <summary>The window of list rows the frame drew.</summary>
            public int FirstRow { get; init; }

            public int RowCount { get; init; }

            /// <summary>The keymode-filtered difficulties shown as hero pills; null only for legacy reflection fixtures.</summary>
            public IReadOnlyList<BeatmapDifficulty>? FilteredDifficulties { get; init; }

            /// <summary>The modes behind the tabs drawn.</summary>
            public IReadOnlyList<SongSelectKeymodeTab>? Modes { get; init; }
        }

        /// <summary>
        /// Filters <paramref name="set"/>'s difficulties to <paramref name="activeKeymode"/> so hero difficulty pills
        /// never display charts from other modes or keycounts in mixed-keycount song sets.
        /// </summary>
        public static IReadOnlyList<BeatmapDifficulty> FilterHeroDifficulties(BeatmapSet? set, KeymodeKey? activeKeymode,
            LaneLayouts? layouts = null) =>
            ChartSearch.FilterDifficulties(set, activeKeymode, layouts);

        private static readonly PreviewChart Placeholder = new("", "", "", "", ShownRating.Pending(RatingKind.Rhythm), 0, 0, 0, 0, "", 0, null, Colour4.FromHex("#3A3833"), Colour4.FromHex("#FF6A3D"));

        private readonly object sync = new();
        private readonly Dictionary<BeatmapDifficulty, PreviewChart> rows = new(ReferenceEqualityComparer.Instance);
        private readonly SongListScroll scroll = new();
        // Counts the lists that replaced the one before in a way that brings the selection into view again.
        private int listGeneration;
        private readonly DragScroller drag = new();
        private readonly MusicPlayerBar playerBar = new();
        // Where along the seek bar a held press points, 0 to 1, or null while the bar is not held. The song seeks when it is released.
        private double? seekFraction;
        private SongSelectFocus focusStop = SongSelectFocus.List;
        // The difficulty button the focus is on, by its position in the set, and what the last frame drew of them.
        private int pillFocus;
        private int activePill;
        private int pillCount;
        // Top-bar keymode tabs and quick ruleset switcher visibility for conditional Tab order.
        private int tabCount;
        private int activeTab;
        private bool hasRulesetSwitcher;
        private bool hasLocalOffset;
        // Whether the menu rail is drawn, the entry it highlights, and the entry the keyboard focus is on.
        private bool hasRail;
        private RailDestination railActive;
        private int railFocus;
        // A list of modes open under the header: that behind the More tab, or with modeMenuLayouts the layouts of the chosen
        // tab and their switches. The row the keyboard or the pointer marks in it.
        private bool modeMenuOpen;
        private bool modeMenuLayouts;
        private int modeMenuHighlight;
        // Local score panel scroll, keyboard selection, and visibility conditions for Tab order.
        private float scoreScrollOffset;
        private int selectedScoreIndex;
        private float scoresViewportHeight = 345f;
        private int scoreCount;
        private ScoreListState scoreState = ScoreListState.Ready;
        private bool scoresStale;
        private bool isR7Scores;
        private bool allSpeedsScores;
        private bool showScoreSpeedScope;
        private int scoreRatePermille = PlaybackSpeed.DefaultPermille;
        private bool hasLibraryForScores = true;
        private string? scoreChartKey;
        // What a held press on the list landed on, resolved when it went down so a click is not moved by a list that eased on.
        private (SongSelectHit Hit, ChartListItem? Item)? pressed;
        // How soon after a press on the list a second one completes a double click.
        private const double DoubleClickMs = 400.0;
        // How far on the canvas the second press of a double click may land from the first.
        private const float DoubleClickReach = 8f;
        // Where and when the last press on the list went down.
        private (Vector2 Point, double TimeMs) lastListPress;
        // The press that just chose a chart, until the next press or whatever else ends the double click.
        private (Vector2 Point, double TimeMs, ChartListItem Item)? firstClick;
        // The pointer on the canvas, or null before it has moved over the screen; drawn as a hover wash.
        private Vector2? hover;
        private int listedRows;
        // How many rows the last frame drew, so a rebuilt list can tell whether the selection was on screen.
        private int visibleRows;
        // The art colours of selected songs (which theme the screen and tint the accent), by background path; measured
        // on a worker, and only for a background the selection has stayed on, so a scroll through the list measures none.
        private readonly Dictionary<string, (Colour4 Art, Colour4 Vibrant)> artColours = new();
        private readonly HashSet<string> coloursPending = new();
        private readonly SelectionDebouncer coloursDebounce = new();
        private string? coloursBackground;
        private float listHeight = 600f;
        private float pitch = 96f;
        private long lastDrawTicks;
        // Selection moves closer together than this are a held key or a spinning wheel, not single presses; a key repeats every 30 ms or so.
        private const double FastSelectionMs = 120.0;
        private readonly SelectionPace selectionPace = new(FastSelectionMs);
        private volatile DrawnFrame drawn = new(Array.Empty<SongSelectHit>(), Array.Empty<ChartListItem>(), null);
        private volatile Func<BeatmapDifficulty, ShownRating> ratingOf = StoredStars;
        private volatile Func<BeatmapDifficulty, SkillsetRatings?>? skillsetsOf;
        private volatile Func<BeatmapDifficulty, double> odOf = OwnOd;

        /// <param name="mediaRoot">Where set art is unpacked (<see cref="ChartLibrary.MediaDirectory"/>).</param>
        public SongSelectScreen(string mediaRoot)
        {
            // The rows of an unpacked set were built without its art, so they are built again.
            Art = new SongArtLoader(mediaRoot, set =>
            {
                lock (sync)
                {
                    foreach (var difficulty in set.Difficulties) rows.Remove(difficulty);
                }
            });
        }

        /// <summary>The art unpacking the game's song lists share, so that one worker writes the media folder.</summary>
        public SongArtLoader Art { get; }

        private static ShownRating StoredStars(BeatmapDifficulty difficulty) => ShownRating.Rated(RatingKind.Official, difficulty.StarRating);

        private static double OwnOd(BeatmapDifficulty difficulty) => difficulty.OverallDifficulty;

        /// <summary>
        /// The overall difficulty the details tile shows for a difficulty: the one a play of it is judged at. Asked on the draw
        /// thread, so it must be cheap. Until set, the chart's own.
        /// </summary>
        public Func<BeatmapDifficulty, double> OdOf
        {
            get => odOf;
            set => odOf = value;
        }

        /// <summary>
        /// The rating each listed difficulty shows, asked on every frame for the rows in view (one dictionary lookup each), so
        /// it must be cheap and safe on the draw thread. Until set, the star rating stored with the chart.
        /// </summary>
        public Func<BeatmapDifficulty, ShownRating> RatingOf
        {
            get => ratingOf;
            set => ratingOf = value;
        }

        /// <summary>
        /// Optional per-skillset breakdown for rated VSRG charts shown in the hero panel (draw thread; must be cheap).
        /// </summary>
        public Func<BeatmapDifficulty, SkillsetRatings?>? SkillsetsOf
        {
            get => skillsetsOf;
            set => skillsetsOf = value;
        }

        /// <summary>
        /// What the last frame showed, for the game to rate first (update thread): the listed items, the window of rows drawn
        /// from <c>FirstRow</c> and the selected set, whose difficulties are in the details and the difficulty buttons.
        /// </summary>
        public (IReadOnlyList<ChartListItem> Items, int FirstRow, int RowCount, BeatmapSet? Selected) ViewedRows
        {
            get
            {
                var frame = drawn;
                return (frame.Items, frame.FirstRow, frame.RowCount, frame.Set);
            }
        }

        /// <summary>
        /// Unpacks and decodes the visible rows' art within the frame instead of over the next frames, so visual snapshots
        /// do not depend on timing.
        /// </summary>
        public bool SynchronousArt
        {
            get => Art.Synchronous;
            set => Art.Synchronous = value;
        }

        /// <summary>The smallest text the last frame drew, for the readability check of visual snapshots.</summary>
        public float SmallestTextSize { get; private set; } = float.MaxValue;

        /// <summary>Whether the focus ring is drawn; the game shares one instance between its screens.</summary>
        public FocusVisibility Visibility { get; set; } = new();

        private volatile bool underOverlay;
        private volatile bool railBesidePanel;

        /// <summary>
        /// Whether the settings panel is up beside the rail and under the header. It has the keyboard, so no focus ring is
        /// drawn; the pointer still marks the rail, the header and the lists the header opens, and nothing the panel or the
        /// song list behind it holds.
        /// </summary>
        public bool BesidePanel
        {
            get => besidePanel;
            set => besidePanel = value;
        }

        private volatile bool besidePanel;

        // The part of the screen the pointer still marks beside the settings panel.
        private bool PointsBesidePanel(Vector2 point, IReadOnlyList<SongSelectHit> hits)
        {
            // An open list, a wait for a key or the colour picker of the panel takes the next press, wherever it lands.
            if (!RailBesidePanel) return false;
            if (point.Y < PreviewScreens.PersistentHeaderHeight || point.X < MenuRail.Width) return true;
            foreach (var hit in hits)
            {
                if (hit.Action is (SongSelectHit.ModeMenuAreaAction or SongSelectHit.ScoringPopoverAreaAction or SongSelectHit.RulesetChoiceAction)
                    && hit.Rect.Contains(point)) return true;
            }
            return false;
        }

        /// <summary>Whether an overlay (the mod select) is drawn over the screen; the focus ring and the hover wash are then left out.</summary>
        public bool UnderOverlay
        {
            get => underOverlay;
            set
            {
                // The pointer moved over the overlay, not over this screen, so the position held from before is out of date.
                if (underOverlay && !value) ClearHover();
                if (value) CloseModeMenu();
                underOverlay = value;
            }
        }

        /// <summary>
        /// Whether a press on the menu rail beside the settings panel, and on the header beside it, does
        /// what it points at. While it does not, neither is marked under the pointer.
        /// </summary>
        public bool RailBesidePanel
        {
            get => railBesidePanel;
            set => railBesidePanel = value;
        }

        /// <summary>Raised when the "Your best" mode toggle switches between Played (<c>false</c>) and R7 (<c>true</c>).</summary>
        public event Action<bool>? OnScoreModeChanged;

        /// <summary>Raised when the "Scores" speed switch changes between chosen speed (<c>false</c>) and all speeds (<c>true</c>).</summary>
        public event Action<bool>? OnScoreSpeedScopeChanged;

        /// <summary>Raised when a score row in "Your best" is clicked or activated with Enter/Space.</summary>
        public event Action<int>? OnScoreSelected;

        /// <summary>Current vertical scroll offset of the "Your best" panel, in canvas pixels.</summary>
        public float ScoreScrollOffset { get { lock (sync) return scoreScrollOffset; } }

        /// <summary>Zero-based index of the keyboard-selected score row in "Your best".</summary>
        public int SelectedScoreIndex { get { lock (sync) return selectedScoreIndex; } }

        /// <summary>Whether the "Your best" panel is currently showing R7 rankings.</summary>
        public bool IsR7Scores { get { lock (sync) return isR7Scores; } }

        /// <summary>Whether the "Scores" panel is currently showing plays across all speeds ordered by Rhythm Score.</summary>
        public bool AllSpeedsScores { get { lock (sync) return allSpeedsScores; } }

        /// <summary>The control the keyboard focus is on.</summary>
        public SongSelectFocus FocusedStop
        {
            get
            {
                lock (sync) return focusStop;
            }
        }

        /// <summary>Moves the focus to <paramref name="stop"/>, as a click on it does.</summary>
        public void SetFocus(SongSelectFocus stop)
        {
            lock (sync)
            {
                if (stop == SongSelectFocus.Rail) railFocus = Math.Max(0, MenuRail.IndexOf(railActive));
                focusStop = stop;
                DemoteInvalidScoreFocusLocked();
            }
        }

        /// <summary>Moves the focus to the next (<paramref name="direction"/> above zero) or previous control, wrapping at both ends.</summary>
        public void MoveFocus(int direction)
        {
            lock (sync)
            {
                modeMenuOpen = false;
                focusStop = FocusNavigator.Next(BuildFocusOrderLocked(), focusStop, direction);
                // The buttons are entered on the entry, difficulty or score row in use.
                if (focusStop == SongSelectFocus.Rail)
                    railFocus = Math.Max(0, MenuRail.IndexOf(railActive));
                else if (focusStop == SongSelectFocus.Difficulties)
                    pillFocus = Math.Clamp(activePill, 0, Math.Max(0, pillCount - 1));
                else if (focusStop == SongSelectFocus.Scores && scoreCount > 0)
                {
                    selectedScoreIndex = Math.Clamp(selectedScoreIndex, 0, scoreCount - 1);
                    EnsureSelectedScoreVisibleLocked();
                }
            }
        }

        private List<SongSelectFocus> BuildFocusOrderLocked()
        {
            // Tabs, Ruleset, LocalOffset, ScoreScope, ScoreMode, and Scores join Tab order only when visible so single-mode/empty-DB states keep exact Tab counts.
            var order = new List<SongSelectFocus>(12);
            if (hasRail) order.Add(SongSelectFocus.Rail);
            if (tabCount > 1) order.Add(SongSelectFocus.Tabs);
            if (hasRulesetSwitcher) order.Add(SongSelectFocus.Ruleset);
            if (hasRail) order.Add(SongSelectFocus.Speed);
            order.Add(SongSelectFocus.Mods);
            // With the rail, Settings is one of its entries.
            if (!hasRail) order.Add(SongSelectFocus.Settings);
            if (pillCount > 0) order.Add(SongSelectFocus.Difficulties);
            if (hasLocalOffset) order.Add(SongSelectFocus.LocalOffset);
            if (HasScoreScopeLocked()) order.Add(SongSelectFocus.ScoreScope);
            if (HasScoreModeLocked()) order.Add(SongSelectFocus.ScoreMode);
            if (HasScoresLocked()) order.Add(SongSelectFocus.Scores);
            order.Add(SongSelectFocus.Search);
            order.Add(SongSelectFocus.List);
            return order;
        }

        private bool HasScoresLocked() => hasLibraryForScores && scoreState == ScoreListState.Ready && scoreCount > 0;

        private bool HasScoreModeLocked() => hasLibraryForScores && ((scoreState == ScoreListState.Ready && scoreCount > 0) || isR7Scores);

        private bool HasScoreScopeLocked() => hasLibraryForScores && showScoreSpeedScope;

        /// <summary>
        /// A click on <paramref name="action"/> (a <see cref="SongSelectHit"/> constant): a row or a difficulty button leaves the
        /// focus on the list, whose arrow keys move the selection it changed; the search box, score mode toggle, and score rows
        /// each take focus to their own stop. A click on Mods or Settings leaves the keyboard focus where it was, so Enter after
        /// the overlay closes still plays.
        /// </summary>
        public void NoteClick(string action)
        {
            switch (action)
            {
                case SongSelectHit.RowAction:
                case SongSelectHit.ListAction:
                case SongSelectHit.PillAction:
                case SongSelectHit.TabAction:
                case SongSelectHit.RulesetChoiceAction:
                case SongSelectHit.SpeedDecreaseAction:
                case SongSelectHit.SpeedIncreaseAction:
                case SongSelectHit.SpeedResetAction:
                case SongSelectHit.SpeedChipAreaAction:
                    SetFocus(SongSelectFocus.List);
                    break;
                case SongSelectHit.SearchAction:
                    SetFocus(SongSelectFocus.Search);
                    break;
                case SongSelectHit.ScoreScopeSpeedAction:
                case SongSelectHit.ScoreScopeAllAction:
                case SongSelectHit.ScoreShowAllSpeedsAction:
                    SetFocus(SongSelectFocus.ScoreScope);
                    break;
                case SongSelectHit.ScoreModePlayedAction:
                case SongSelectHit.ScoreModeR7Action:
                    SetFocus(SongSelectFocus.ScoreMode);
                    break;
                case SongSelectHit.ScoreAction:
                    SetFocus(SongSelectFocus.Scores);
                    break;
                case SongSelectHit.PreviousSongAction:
                case SongSelectHit.PlayPauseAction:
                case SongSelectHit.NextSongAction:
                case SongSelectHit.LikeSongAction:
                case SongSelectHit.RulesetAction:
                    if (FocusedStop == SongSelectFocus.Search) SetFocus(SongSelectFocus.List);
                    break;
                default:
                    if (SongSelectHit.IsScoringPopoverAction(action) && FocusedStop == SongSelectFocus.Search)
                        SetFocus(SongSelectFocus.List);
                    break;
            }
        }

        /// <summary>The selection moved by the arrow keys: they act on the list, so the focus is there and Enter plays what they chose.</summary>
        public void NoteSelectionMoved() => SetFocus(SongSelectFocus.List);

        /// <summary>Synchronizes the top-bar tab and quick ruleset switcher visibility for Tab order and focus demotion.</summary>
        public void SyncTopControls(int visibleTabCount, int activeTabIndex, bool rulesetSwitcherVisible)
        {
            lock (sync)
            {
                tabCount = Math.Max(0, visibleTabCount);
                int shownTab = tabCount > 0 ? Math.Clamp(activeTabIndex, 0, tabCount - 1) : 0;
                // A mode switch changes which modes are behind More.
                if (shownTab != activeTab) modeMenuOpen = false;
                activeTab = shownTab;
                hasRulesetSwitcher = rulesetSwitcherVisible;
                DemoteInvalidScoreFocusLocked();
            }
        }

        /// <summary>Synchronizes whether the menu rail is shown and which of its entries is highlighted.</summary>
        public void SyncRail(bool shown, RailDestination active)
        {
            lock (sync)
            {
                hasRail = shown;
                railActive = active;
                DemoteInvalidScoreFocusLocked();
            }
        }

        /// <summary>
        /// Up (-1) or Down (1) with the focus on the menu rail moves over its entries, stopping at the ends; returns false when
        /// the focus is elsewhere, so the key is not taken.
        /// </summary>
        public bool MoveRail(int direction)
        {
            lock (sync)
            {
                if (focusStop != SongSelectFocus.Rail || !hasRail) return false;
                railFocus = Math.Clamp(railFocus + (direction < 0 ? -1 : 1), 0, MenuRail.Entries.Count - 1);
                return true;
            }
        }

        /// <summary>The rail entry the keyboard focus is on, or null while the focus is elsewhere.</summary>
        public RailDestination? FocusedRailEntry
        {
            get
            {
                lock (sync) return focusStop == SongSelectFocus.Rail && hasRail ? MenuRail.Entries[railFocus].Destination : null;
            }
        }

        // ---------------------------------------------------------------- the lists of modes

        /// <summary>Whether a list of modes is open under the header: that behind its More tab, or the layouts of the chosen tab.</summary>
        public bool IsModeMenuOpen { get { lock (sync) return modeMenuOpen; } }

        /// <summary>Closes the list of modes.</summary>
        public void CloseModeMenu()
        {
            lock (sync) modeMenuOpen = false;
        }

        /// <summary>
        /// The left button went down at <paramref name="canvasPoint"/>. Returns true when the press was for the More tab, the
        /// chosen tab where it has layouts to choose, or the list of either; <paramref name="chosen"/> is then the row picked
        /// from the list, or null. A switch leaves its list open. A press elsewhere closes the list and returns false; what
        /// else becomes of that press is the caller's choice.
        /// </summary>
        public bool PressModeMenu(Vector2 canvasPoint, out SongSelectHit? chosen)
        {
            chosen = null;
            var hit = HitAt(canvasPoint)?.Hit;
            lock (sync)
            {
                if (hit?.Action == SongSelectHit.ModeMoreAction)
                {
                    MenuClick.Ask();
                    modeMenuOpen = !modeMenuOpen || modeMenuLayouts;
                    modeMenuLayouts = false;
                    modeMenuHighlight = 0;
                    return true;
                }
                if (hit is { Action: SongSelectHit.TabAction } tab && tab.Index == activeTab && ActiveLayoutsLocked() != null)
                {
                    MenuClick.Ask();
                    if (modeMenuOpen && modeMenuLayouts) modeMenuOpen = false;
                    else OpenLayoutsLocked();
                    return true;
                }
                if (!modeMenuOpen) return false;
                if (hit?.Action == SongSelectHit.ModeMenuAreaAction) return true;
                MenuClick.Ask();
                if (hit?.Action == SongSelectHit.ModeToggleAction)
                {
                    chosen = hit;
                    return true;
                }
                modeMenuOpen = false;
                if (hit?.Action != SongSelectHit.ModeChoiceAction) return false;
                chosen = hit;
                return true;
            }
        }

        /// <summary>Opens the layouts of the chosen tab when the keyboard is on the mode tabs and that tab has a choice.</summary>
        public bool OpenLayoutMenu()
        {
            lock (sync)
            {
                if (focusStop != SongSelectFocus.Tabs || ActiveLayoutsLocked() == null) return false;
                MenuClick.Ask();
                OpenLayoutsLocked();
                return true;
            }
        }

        /// <summary>
        /// A key press as a list of modes takes it. Down on the focused mode tabs opens the layouts of the chosen tab, or
        /// the More list where that tab has none; in a list Up and Down move, Enter or Space picks (<paramref name="chosen"/>,
        /// otherwise null) and Esc closes. A switch leaves its list open. Any other key closes it and returns false, so the
        /// key acts as usual.
        /// </summary>
        public bool HandleModeMenuKey(Key key, out SongSelectHit? chosen)
        {
            chosen = null;
            var hits = drawn.Hits;
            lock (sync)
            {
                if (!modeMenuOpen)
                {
                    if (key != Key.Down || focusStop != SongSelectFocus.Tabs) return false;
                    if (ActiveLayoutsLocked() != null)
                    {
                        MenuClick.Ask();
                        OpenLayoutsLocked();
                        return true;
                    }
                    if (!hits.Any(h => h.Action == SongSelectHit.ModeMoreAction)) return false;
                    MenuClick.Ask();
                    modeMenuOpen = true;
                    modeMenuLayouts = false;
                    modeMenuHighlight = 0;
                    return true;
                }

                var rows = hits.Where(h => SongSelectHit.IsModeRow(h.Action)).ToList();
                switch (key)
                {
                    case Key.Up:
                        modeMenuHighlight = Math.Max(0, modeMenuHighlight - 1);
                        return true;
                    case Key.Down:
                        modeMenuHighlight = Math.Clamp(modeMenuHighlight + 1, 0, Math.Max(0, rows.Count - 1));
                        return true;
                    case Key.Enter or Key.KeypadEnter or Key.Space:
                        MenuClick.Ask();
                        if (modeMenuHighlight < rows.Count) chosen = rows[modeMenuHighlight];
                        if (chosen?.Action != SongSelectHit.ModeToggleAction) modeMenuOpen = false;
                        return true;
                    case Key.Escape:
                        MenuClick.Ask();
                        modeMenuOpen = false;
                        return true;
                    default:
                        modeMenuOpen = false;
                        return false;
                }
            }
        }

        // The chosen tab where there is a layout or variation menu to choose from, else null.
        private SongSelectKeymodeTab? ActiveLayoutsLocked() =>
            drawn.Modes is { } modes && activeTab < modes.Count && modes[activeTab].HasTabMenu ? modes[activeTab] : null;

        // The row of the layout or variation in use is marked first.
        private void OpenLayoutsLocked()
        {
            var tab = ActiveLayoutsLocked()!.Value;
            modeMenuOpen = true;
            modeMenuLayouts = true;
            modeMenuHighlight = 0;
            if (tab.HasLayouts)
            {
                for (int i = 0; i < tab.Layouts!.Count; i++)
                {
                    if (tab.Layouts[i] == tab.Keymode) modeMenuHighlight = i;
                }
            }
            else if (tab.TypingVariations is { Count: > 0 } variations && tab.TypingChoice is { } primary)
            {
                for (int i = 0; i < variations.Count; i++)
                {
                    if (variations[i].Variation == primary) modeMenuHighlight = i;
                }
            }
        }

        /// <summary>Synchronizes the local score list state, resetting scroll and row selection when the chart, score mode, or speed scope changes.</summary>
        public void SyncScores(
            IReadOnlyList<ScoreRow>? scores,
            ScoreListState state,
            bool r7Mode,
            string? chartKey,
            float? viewportHeight = null,
            bool hasLibrary = true,
            bool allSpeeds = false,
            bool showSpeedScope = false,
            int ratePermille = PlaybackSpeed.DefaultPermille,
            bool stale = false)
        {
            lock (sync)
            {
                if (viewportHeight is float vh && float.IsFinite(vh) && vh >= 0f)
                    scoresViewportHeight = vh;
                SyncScoresLocked(scores?.Count ?? 0, state, r7Mode, chartKey, hasLibrary, allSpeeds, showSpeedScope, ratePermille, stale);
            }
        }

        private void SyncScoresLocked(
            int count,
            ScoreListState state,
            bool r7Mode,
            string? chartKey,
            bool hasLibrary,
            bool allSpeeds,
            bool showSpeedScope,
            int ratePermille,
            bool stale = false)
        {
            int normalizedRate = PlaybackSpeed.NormalizePermille(ratePermille);
            bool speedChanged = !allSpeeds && scoreRatePermille != normalizedRate;
            if (!string.Equals(scoreChartKey, chartKey, StringComparison.Ordinal)
                || isR7Scores != r7Mode
                || allSpeedsScores != allSpeeds
                || speedChanged)
            {
                scoreChartKey = chartKey;
                scoreScrollOffset = 0f;
                selectedScoreIndex = 0;
            }

            isR7Scores = r7Mode;
            allSpeedsScores = allSpeeds;
            showScoreSpeedScope = showSpeedScope;
            scoreRatePermille = normalizedRate;
            scoreState = state;
            scoresStale = stale;
            scoreCount = Math.Max(0, count);
            hasLibraryForScores = hasLibrary;
            selectedScoreIndex = scoreCount > 0 ? Math.Clamp(selectedScoreIndex, 0, scoreCount - 1) : 0;
            scoreScrollOffset = ClampScoreScrollLocked(scoreScrollOffset);
            DemoteInvalidScoreFocusLocked();
        }

        private float ClampScoreScrollLocked(float candidate)
        {
            if (!float.IsFinite(candidate)) return 0f;
            return Math.Clamp(candidate, 0f, MaxScoreScrollLocked());
        }

        private void DemoteInvalidScoreFocusLocked()
        {
            if (focusStop == SongSelectFocus.Rail && !hasRail)
                focusStop = SongSelectFocus.List;
            if (focusStop == SongSelectFocus.Speed && !hasRail)
                focusStop = SongSelectFocus.List;
            if (focusStop == SongSelectFocus.Settings && hasRail)
                focusStop = SongSelectFocus.List;
            if (focusStop == SongSelectFocus.Tabs && tabCount <= 1)
                focusStop = SongSelectFocus.List;
            if (focusStop == SongSelectFocus.Ruleset && !hasRulesetSwitcher)
                focusStop = SongSelectFocus.List;
            if (focusStop == SongSelectFocus.LocalOffset && !hasLocalOffset)
                focusStop = SongSelectFocus.List;
            if (focusStop == SongSelectFocus.Scores && !HasScoresLocked())
                focusStop = HasScoreModeLocked() ? SongSelectFocus.ScoreMode : (HasScoreScopeLocked() ? SongSelectFocus.ScoreScope : SongSelectFocus.List);
            if (focusStop == SongSelectFocus.ScoreMode && !HasScoreModeLocked())
                focusStop = HasScoreScopeLocked() ? SongSelectFocus.ScoreScope : SongSelectFocus.List;
            if (focusStop == SongSelectFocus.ScoreScope && !HasScoreScopeLocked())
                focusStop = SongSelectFocus.List;
        }

        private float MaxScoreScrollLocked() =>
            Math.Max(0f, scoreCount * PreviewScreens.ScoreRowHeight - Math.Max(0f, scoresViewportHeight));

        private void EnsureSelectedScoreVisibleLocked()
        {
            if (scoreCount <= 0) return;
            if (!float.IsFinite(scoreScrollOffset)) scoreScrollOffset = 0f;
            float rowTop = selectedScoreIndex * PreviewScreens.ScoreRowHeight;
            float rowBottom = rowTop + PreviewScreens.ScoreRowHeight;
            if (scoresViewportHeight > 0f && rowBottom > scoreScrollOffset + scoresViewportHeight)
                scoreScrollOffset = rowBottom - scoresViewportHeight;
            if (rowTop < scoreScrollOffset)
                scoreScrollOffset = rowTop;
            scoreScrollOffset = ClampScoreScrollLocked(scoreScrollOffset);
        }

        /// <summary>
        /// Left (-1) or Right (1) with the focus on the difficulty buttons moves it over them without choosing; returns false
        /// when the focus is elsewhere, so the key is not taken.
        /// </summary>
        public bool MovePill(int direction)
        {
            lock (sync)
            {
                if (focusStop != SongSelectFocus.Difficulties) return false;
                pillFocus = Math.Clamp(pillFocus + direction, 0, Math.Max(0, pillCount - 1));
                return true;
            }
        }

        /// <summary>The difficulty the focused button stands for, from what the last frame drew; null without one.</summary>
        public ChartListItem? FocusedPillItem()
        {
            var frame = drawn;
            var set = frame.Set;
            var diffs = frame.FilteredDifficulties ?? (IReadOnlyList<BeatmapDifficulty>?)set?.Difficulties;
            lock (sync)
            {
                // Only a drawn button can be chosen: a set with more difficulties than fit shows fewer buttons.
                if (set == null || diffs == null || pillFocus < 0 || pillFocus >= pillCount || pillFocus >= diffs.Count) return null;
                return new ChartListItem(set, diffs[pillFocus]);
            }
        }

        /// <summary>Drops a press held on the list, as when the window loses focus and the button's release will never arrive.</summary>
        public void CancelPointer()
        {
            lock (sync)
            {
                drag.Cancel();
                pressed = null;
                seekFraction = null;
                firstClick = null;
            }
        }

        /// <summary>Forgets the rows of the previous library and jumps to the selection on the next frame (after a reload).</summary>
        public void Reset()
        {
            lock (sync)
            {
                rows.Clear();
                Art.Clear();
                scroll.Reset();
                drag.Cancel();
                pressed = null;
                firstClick = null;
                scoreScrollOffset = 0f;
                selectedScoreIndex = 0;
                modeMenuOpen = false;
            }
        }

        /// <summary>Sets the score speed scope to chosen speed (<c>false</c>) or all speeds (<c>true</c>), raising <see cref="OnScoreSpeedScopeChanged"/> on change.</summary>
        public void SelectScoreSpeedScope(bool allSpeeds)
        {
            bool changed;
            lock (sync)
            {
                changed = allSpeedsScores != allSpeeds;
                if (changed)
                {
                    allSpeedsScores = allSpeeds;
                    scoreScrollOffset = 0f;
                    selectedScoreIndex = 0;
                }
                DemoteInvalidScoreFocusLocked();
            }
            if (changed) OnScoreSpeedScopeChanged?.Invoke(allSpeeds);
        }

        /// <summary>Toggles chosen speed | All speeds while <see cref="SongSelectFocus.ScoreScope"/> has focus; returns false otherwise.</summary>
        public bool ToggleScoreSpeedScope()
        {
            bool next;
            lock (sync)
            {
                if (focusStop != SongSelectFocus.ScoreScope || !HasScoreScopeLocked()) return false;
                next = !allSpeedsScores;
                allSpeedsScores = next;
                scoreScrollOffset = 0f;
                selectedScoreIndex = 0;
                DemoteInvalidScoreFocusLocked();
            }
            OnScoreSpeedScopeChanged?.Invoke(next);
            return true;
        }

        /// <summary>Left (-1) chooses current speed and Right (1) chooses All speeds while <see cref="SongSelectFocus.ScoreScope"/> has focus.</summary>
        public bool MoveScoreSpeedScope(int direction)
        {
            bool next = direction > 0;
            bool changed;
            lock (sync)
            {
                if (focusStop != SongSelectFocus.ScoreScope || !HasScoreScopeLocked()) return false;
                changed = allSpeedsScores != next;
                if (changed)
                {
                    allSpeedsScores = next;
                    scoreScrollOffset = 0f;
                    selectedScoreIndex = 0;
                    DemoteInvalidScoreFocusLocked();
                }
            }
            if (changed) OnScoreSpeedScopeChanged?.Invoke(next);
            return true;
        }

        /// <summary>Sets the score mode to Played (<c>false</c>) or R7 (<c>true</c>), raising <see cref="OnScoreModeChanged"/> on change.</summary>
        public void SelectScoreMode(bool r7)
        {
            bool changed;
            lock (sync)
            {
                changed = isR7Scores != r7;
                if (changed)
                {
                    isR7Scores = r7;
                    scoreScrollOffset = 0f;
                    selectedScoreIndex = 0;
                }
                DemoteInvalidScoreFocusLocked();
            }
            if (changed) OnScoreModeChanged?.Invoke(r7);
        }

        /// <summary>Toggles Played | R7 while <see cref="SongSelectFocus.ScoreMode"/> has focus; returns false otherwise.</summary>
        public bool ToggleScoreMode()
        {
            bool next;
            lock (sync)
            {
                if (focusStop != SongSelectFocus.ScoreMode || !HasScoreModeLocked()) return false;
                next = !isR7Scores;
                isR7Scores = next;
                scoreScrollOffset = 0f;
                selectedScoreIndex = 0;
                DemoteInvalidScoreFocusLocked();
            }
            OnScoreModeChanged?.Invoke(next);
            return true;
        }

        /// <summary>Left (-1) chooses Played and Right (1) chooses R7 while <see cref="SongSelectFocus.ScoreMode"/> has focus.</summary>
        public bool MoveScoreMode(int direction)
        {
            bool next = direction > 0;
            bool changed;
            lock (sync)
            {
                if (focusStop != SongSelectFocus.ScoreMode || !HasScoreModeLocked()) return false;
                changed = isR7Scores != next;
                if (changed)
                {
                    isR7Scores = next;
                    scoreScrollOffset = 0f;
                    selectedScoreIndex = 0;
                    DemoteInvalidScoreFocusLocked();
                }
            }
            if (changed) OnScoreModeChanged?.Invoke(next);
            return true;
        }

        /// <summary>Scrolls the list by <paramref name="rowsBy"/> rows (positive is down), without changing the selection. A glide in progress ends.</summary>
        public void Scroll(float rowsBy, int totalRows)
        {
            lock (sync)
            {
                firstClick = null;
                drag.StopGlide();
                scroll.ScrollBy(rowsBy, totalRows, pitch, listHeight);
            }
        }

        /// <summary>Ends a glide of the list, as when the selection moves and the list follows it.</summary>
        public void StopGlide()
        {
            lock (sync) drag.StopGlide();
        }

        /// <summary>Up (-1) or Down (1) moves the selected score row while <see cref="SongSelectFocus.Scores"/> has focus.</summary>
        public bool MoveScoreSelection(int direction)
        {
            lock (sync)
            {
                if (focusStop != SongSelectFocus.Scores || !HasScoresLocked()) return false;
                selectedScoreIndex = Math.Clamp(selectedScoreIndex + (direction < 0 ? -1 : 1), 0, scoreCount - 1);
                EnsureSelectedScoreVisibleLocked();
                return true;
            }
        }

        /// <summary>Selects score row <paramref name="index"/> and raises <see cref="OnScoreSelected"/>.</summary>
        public bool SelectScore(int index)
        {
            lock (sync)
            {
                if (scoresStale || !HasScoresLocked() || index < 0 || index >= scoreCount) return false;
                selectedScoreIndex = index;
                EnsureSelectedScoreVisibleLocked();
            }
            OnScoreSelected?.Invoke(index);
            return true;
        }

        /// <summary>Opens Results for the focused score row while <see cref="SongSelectFocus.Scores"/> has focus.</summary>
        public bool ActivateFocusedScore()
        {
            int index;
            lock (sync)
            {
                if (scoresStale || focusStop != SongSelectFocus.Scores || !HasScoresLocked() || selectedScoreIndex < 0 || selectedScoreIndex >= scoreCount)
                    return false;
                index = selectedScoreIndex;
            }
            OnScoreSelected?.Invoke(index);
            return true;
        }

        /// <summary>Handles a click on a score speed scope segment, mode segment, or score row; returns false for non-score controls.</summary>
        public bool HandleScoreClick(SongSelectHit hit)
        {
            switch (hit.Action)
            {
                case SongSelectHit.ScoreScopeSpeedAction:
                    lock (sync) { if (!HasScoreScopeLocked()) return true; }
                    NoteClick(hit.Action);
                    SelectScoreSpeedScope(false);
                    return true;
                case SongSelectHit.ScoreScopeAllAction:
                case SongSelectHit.ScoreShowAllSpeedsAction:
                    lock (sync) { if (!HasScoreScopeLocked()) return true; }
                    NoteClick(hit.Action);
                    SelectScoreSpeedScope(true);
                    return true;
                case SongSelectHit.ScoreModePlayedAction:
                    lock (sync) { if (!HasScoreModeLocked()) return true; }
                    NoteClick(hit.Action);
                    MenuClick.AskIf(IsR7Scores);
                    SelectScoreMode(false);
                    return true;
                case SongSelectHit.ScoreModeR7Action:
                    lock (sync) { if (!HasScoreModeLocked()) return true; }
                    NoteClick(hit.Action);
                    MenuClick.AskIf(!IsR7Scores);
                    SelectScoreMode(true);
                    return true;
                case SongSelectHit.ScoreAction:
                    if (!SelectScore(hit.Index)) return false;
                    NoteClick(hit.Action);
                    return true;
                case SongSelectHit.ScoresAreaAction:
                    if (FocusedStop == SongSelectFocus.Search) SetFocus(SongSelectFocus.List);
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Synchronizes whether the per-difficulty local offset tile is interactive in Tab order.</summary>
        public void SyncLocalOffset(bool available)
        {
            lock (sync)
            {
                hasLocalOffset = available;
                DemoteInvalidScoreFocusLocked();
            }
        }

        /// <summary>Whether <paramref name="canvasPoint"/> lies over the Song Select local offset tile or its buttons.</summary>
        public bool IsOverLocalOffset(Vector2 canvasPoint)
        {
            foreach (var hit in drawn.Hits)
            {
                if (hit.Action is SongSelectHit.OffsetAreaAction or SongSelectHit.OffsetDecreaseAction
                        or SongSelectHit.OffsetResetAction or SongSelectHit.OffsetIncreaseAction
                    && hit.Rect.Contains(canvasPoint))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Whether <paramref name="canvasPoint"/> lies over the "Your best" scores panel or its controls.</summary>
        public bool IsOverScores(Vector2 canvasPoint)
        {
            foreach (var hit in drawn.Hits)
            {
                if (hit.Action is SongSelectHit.ScoresAreaAction or SongSelectHit.ScoreAction
                        or SongSelectHit.ScoreModePlayedAction or SongSelectHit.ScoreModeR7Action
                        or SongSelectHit.ScoreScopeSpeedAction or SongSelectHit.ScoreScopeAllAction
                        or SongSelectHit.ScoreShowAllSpeedsAction
                    && hit.Rect.Contains(canvasPoint))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Whether <paramref name="canvasPoint"/> lies over the Song Select header speed control chip.</summary>
        public bool IsOverSpeedChip(Vector2 canvasPoint)
        {
            foreach (var hit in drawn.Hits)
            {
                if (SongSelectHit.IsSpeedAction(hit.Action) && hit.Rect.Contains(canvasPoint))
                    return true;
            }
            return false;
        }

        /// <summary>Scrolls the local score rows by <paramref name="notches"/> of the wheel (positive is up), clamped to bounds.</summary>
        public void ScrollScores(float notches)
        {
            if (!float.IsFinite(notches)) return;
            lock (sync)
            {
                float current = float.IsFinite(scoreScrollOffset) ? scoreScrollOffset : 0f;
                scoreScrollOffset = ClampScoreScrollLocked(current - notches * PreviewScreens.ScoreRowHeight * 2f);
            }
        }

        // ---------------------------------------------------------------- pointer

        /// <summary>The press that just ended on a row chose <paramref name="item"/>; a second one may complete a double click on it.</summary>
        public void AwaitDoubleClick(ChartListItem item)
        {
            lock (sync) firstClick = (lastListPress.Point, lastListPress.TimeMs, item);
        }

        /// <summary>
        /// The chart the press before chose, when this one comes soon enough and close enough to complete a double click;
        /// else null. Every press asks, and asking ends the wait.
        /// </summary>
        public ChartListItem? TakeDoubleClick(Vector2 canvasPoint, double timestampMs)
        {
            lock (sync)
            {
                var first = firstClick;
                firstClick = null;
                return first is { } click && timestampMs - click.TimeMs <= DoubleClickMs
                    && Vector2.Distance(canvasPoint, click.Point) <= DoubleClickReach
                    ? click.Item
                    : null;
            }
        }

        /// <summary>Ends the wait for a double click: the next press counts for what is under the pointer.</summary>
        public void ForgetDoubleClick()
        {
            lock (sync) firstClick = null;
        }

        /// <summary>
        /// The left button went down at <paramref name="canvasPoint"/>. A press on the list (a row or the free part of it) is
        /// held until <see cref="ReleaseList"/>, since it may turn into a drag; the call returns true for it. Any other press
        /// returns false and is the caller's to act on at once. A glide of the list stops.
        /// </summary>
        /// <param name="doubleClicked">The chart this press completes a double click on (see <see cref="TakeDoubleClick"/>):
        /// a press on the list then counts for it, though the list has moved another row under the pointer.</param>
        public bool PressList(Vector2 canvasPoint, double timestampMs, ChartListItem? doubleClicked = null)
        {
            if (HitAt(canvasPoint) is not { } found || found.Hit.Action is not (SongSelectHit.RowAction or SongSelectHit.ListAction)) return false;
            if (doubleClicked != null) found = (found.Hit with { Action = SongSelectHit.RowAction }, doubleClicked);
            lock (sync)
            {
                if (focusStop == SongSelectFocus.Search) focusStop = SongSelectFocus.List;
                drag.Press(canvasPoint, timestampMs);
                pressed = found;
                lastListPress = (canvasPoint, timestampMs);
            }
            return true;
        }

        /// <summary>
        /// The left button went down at <paramref name="canvasPoint"/>: on the music player's seek bar it starts a seek, which the
        /// pointer then steers and <see cref="ReleaseSeek"/> ends. Returns false when the press is not on the seek bar.
        /// </summary>
        public bool PressSeek(Vector2 canvasPoint)
        {
            if (HitAt(canvasPoint) is not { } found || found.Hit.Action != SongSelectHit.SeekAction) return false;
            lock (sync)
            {
                if (focusStop == SongSelectFocus.Search) focusStop = SongSelectFocus.List;
                seekFraction = MusicPlayerBar.SeekFraction(found.Hit.Rect, canvasPoint.X);
            }
            return true;
        }

        /// <summary>
        /// The left button went up: ends a seek started by <see cref="PressSeek"/> and returns where on the song it ended, 0 to 1;
        /// null when no seek was held (or the bar is no longer drawn).
        /// </summary>
        public double? ReleaseSeek(Vector2 canvasPoint)
        {
            lock (sync)
            {
                if (seekFraction == null) return null;
                seekFraction = null;
            }
            return RectOf(SongSelectHit.SeekAction) is { } bar ? MusicPlayerBar.SeekFraction(bar, canvasPoint.X) : null;
        }

        /// <summary>
        /// The pointer moved to <paramref name="canvasPoint"/>: it is the hover, a held seek bar follows it, and while a press on
        /// the list is held and has moved far enough, the list follows it.
        /// </summary>
        public void PointerMoved(Vector2 canvasPoint, double timestampMs)
        {
            lock (sync)
            {
                hover = canvasPoint;
                if (seekFraction != null && RectOf(SongSelectHit.SeekAction) is { } bar)
                    seekFraction = MusicPlayerBar.SeekFraction(bar, canvasPoint.X);
                if (!drag.IsHeld) return;
                float delta = drag.Move(canvasPoint, timestampMs);
                if (delta != 0f) scroll.DragBy(-delta, listedRows, pitch, listHeight);
            }
        }

        /// <summary>
        /// The left button went up. <see cref="DragOutcome.Click"/> says the press never became a drag, and
        /// <paramref name="clicked"/> is what was under it when it went down, for the caller to click (the list may have eased
        /// on since); <see cref="DragOutcome.Dragged"/> may have started a glide.
        /// </summary>
        public DragOutcome ReleaseList(Vector2 canvasPoint, double timestampMs, out (SongSelectHit Hit, ChartListItem? Item)? clicked)
        {
            lock (sync)
            {
                clicked = pressed;
                pressed = null;
                return drag.Release(canvasPoint, timestampMs);
            }
        }

        /// <summary>
        /// The pointer is at <paramref name="canvasPoint"/> while a panel takes its events: that is the hover and nothing else,
        /// so a press still held on the list or the seek bar does not move with it.
        /// </summary>
        public void Hover(Vector2 canvasPoint)
        {
            lock (sync) hover = canvasPoint;
        }

        /// <summary>
        /// The pointer is at <paramref name="canvasPoint"/> while the settings panel is up: the header beside it stays usable, so
        /// a held seek bar follows; a press still held on the list does not scroll it.
        /// </summary>
        public void HoverBesidePanel(Vector2 canvasPoint)
        {
            lock (sync)
            {
                hover = canvasPoint;
                if (seekFraction != null && RectOf(SongSelectHit.SeekAction) is { } bar)
                    seekFraction = MusicPlayerBar.SeekFraction(bar, canvasPoint.X);
            }
        }

        /// <summary>Forgets the pointer's position, as when it has left the window, so no control is washed.</summary>
        public void ClearHover()
        {
            lock (sync) hover = null;
        }

        /// <summary>The rectangle the last frame drew for the control that <paramref name="action"/> (a <see cref="SongSelectHit"/> constant) and <paramref name="index"/> name, or null.</summary>
        public RectangleF? RectOf(string action, int index = -1)
        {
            foreach (var hit in drawn.Hits)
            {
                if (hit.Action == action && (index < 0 || hit.Index == index)) return hit.Rect;
            }
            return null;
        }

        /// <summary>
        /// What the last frame drew at <paramref name="canvasPoint"/>, most specific first, with the chart a row or a
        /// difficulty pill stands for (taken from what was drawn, so a search or a key press handled in between cannot
        /// swap the chart under the click); null for nothing clickable.
        /// </summary>
        public (SongSelectHit Hit, ChartListItem? Item)? HitAt(Vector2 canvasPoint)
        {
            var frame = drawn;
            // Specific controls win over their enclosing list, scores viewport, speed chip, or offset tile rectangles regardless of insertion order.
            foreach (var hit in frame.Hits.Where(h => h.Action is not (SongSelectHit.ListAction or SongSelectHit.ScoresAreaAction or SongSelectHit.SpeedChipAreaAction or SongSelectHit.OffsetAreaAction)).Reverse())
            {
                if (!hit.Rect.Contains(canvasPoint)) continue;
                ChartListItem? item = null;
                if (hit.Action == SongSelectHit.RowAction && hit.Index >= 0 && hit.Index < frame.Items.Count)
                    item = frame.Items[hit.Index];
                else if (hit.Action == SongSelectHit.PillAction && frame.Set is { } set)
                {
                    var diffs = frame.FilteredDifficulties ?? (IReadOnlyList<BeatmapDifficulty>)set.Difficulties;
                    if (hit.Index >= 0 && hit.Index < diffs.Count)
                        item = new ChartListItem(set, diffs[hit.Index]);
                }
                return (hit, item);
            }
            if (frame.Hits.FirstOrDefault(h => h.Action == SongSelectHit.SpeedChipAreaAction && h.Rect.Contains(canvasPoint)) is { Action: not null } speedArea)
                return (speedArea, null);
            if (frame.Hits.FirstOrDefault(h => h.Action == SongSelectHit.OffsetAreaAction && h.Rect.Contains(canvasPoint)) is { Action: not null } offsetArea)
                return (offsetArea, null);
            if (frame.Hits.FirstOrDefault(h => h.Action == SongSelectHit.ScoresAreaAction && h.Rect.Contains(canvasPoint)) is { Action: not null } scoresArea)
                return (scoresArea, null);
            return frame.Hits.FirstOrDefault(h => h.Action == SongSelectHit.ListAction && h.Rect.Contains(canvasPoint)) is { Action: not null } list
                ? (list, null)
                : null;
        }

        /// <summary>Draws the screen on the 1920×1080 canvas (draw thread, inside a frame); the caller returns to window units after.</summary>
        public void Draw(VeldridRenderer renderer, Func<PreviewChart, UiSkin> theme, UiImageCache images, SongSelectInput input, Action? beforePopups = null)
        {
            long now = Stopwatch.GetTimestamp();
            double elapsedMs = lastDrawTicks == 0 ? 0.0 : (now - lastDrawTicks) * 1000.0 / Stopwatch.Frequency;
            lastDrawTicks = now;
            Art.BeginFrame();

            var effectiveSelected = input.Selected is { } rawSel
                && (input.ActiveKeymode is not KeymodeKey filterKm
                    || (input.Layouts ?? LaneLayouts.Default).Shows(filterKm, rawSel.Difficulty))
                ? rawSel
                : ((BeatmapSet Set, BeatmapDifficulty Difficulty)?)null;
            var setDifficulties = effectiveSelected is { } selForCount
                ? FilterHeroDifficulties(selForCount.Set, input.ActiveKeymode, input.Layouts)
                : Array.Empty<BeatmapDifficulty>();
            var selected = effectiveSelected is { } s ? SelectedChart(s.Set, s.Difficulty, images) with { DifficultiesInSet = Math.Max(1, setDifficulties.Count) } : null;
            var skin = theme(selected ?? Placeholder);
            int total = input.Items.Count;
            int selectedRow = Math.Clamp(input.SelectedIndex, -1, total - 1);
            // A selection moving fast leaves the details to the workers (see SelectionPace); a lone move keeps them within the frame's synchronous budget.
            renderer.FontAtlas.SyncBudgetMs = selectionPace.IsFast(selectedRow, NowMs()) ? 0.0 : FontAtlas.DefaultSyncBudgetMs;

            SongSelectView view;
            int viewFirst, viewCount;
            lock (sync)
            {
                pitch = PreviewScreens.ListRowPitch(skin, active: false);
                // A list rebuilt only to refresh its order keeps the rows on screen where they are; any other new list brings the
                // selection into view again, as a new selection does.
                object? selectedKey = selectedRow >= 0 ? input.Items[selectedRow].Difficulty : null;
                if (!ReferenceEquals(drawn.Items, input.Items))
                {
                    if (input.KeepView && scroll.IsFollowing) KeepRowsInView(drawn.Items, input.Items, selectedKey);
                    else listGeneration++;
                }
                scroll.Follow(selectedKey, listGeneration, selectedRow, total, pitch, listHeight);
                listedRows = total;
                // Visual snapshots hold a glide where the release left it, since a frame there is not a frame of play.
                float glided = drag.Advance(SynchronousArt ? 0.0 : elapsedMs);
                if (glided != 0f && !scroll.DragBy(-glided, total, pitch, listHeight)) drag.StopGlide();
                scroll.Update(SynchronousArt ? 1000.0 : elapsedMs);
                if (scroll.IsEasing) UiBusy.Report(BusySource.ScrollEase);
                // A held glide (see above) does not move, so it is not in progress.
                if (!SynchronousArt && drag.Phase == DragPhase.Gliding) UiBusy.Report(BusySource.Glide);
                var (first, offset) = scroll.Window(pitch);
                // Enough rows to fill the list at this row height, plus one scrolled partly into view.
                int rowsDrawn = (int)Math.Ceiling(listHeight / Math.Max(1f, pitch)) + 1;
                visibleRows = rowsDrawn;
                var listed = new List<PreviewChart>(rowsDrawn);
                int centre = first + rowsDrawn / 2;
                viewFirst = first;
                viewCount = Math.Max(0, Math.Min(total, first + rowsDrawn) - first);
                for (int i = first; i < Math.Min(total, first + rowsDrawn); i++)
                    listed.Add(Rated(RowChart(input.Items[i].Set, input.Items[i].Difficulty, Math.Abs(i - centre)), input.Items[i].Difficulty));
                // The margin only unpacks art; its textures are decoded once the rows scroll into view.
                for (int i = Math.Max(0, first - ArtMarginRows); i < Math.Min(total, first + rowsDrawn + ArtMarginRows); i++)
                {
                    if (i >= first && i < first + rowsDrawn) continue;
                    var item = input.Items[i];
                    if (BackgroundOf(item.Set, item.Difficulty) == null) Art.Request(item.Set, Math.Abs(i - centre));
                }
                var setCharts = effectiveSelected is { } sel
                    ? setDifficulties.Select(d => ReferenceEquals(d, sel.Difficulty) && selected != null ? selected : Rated(RowChart(sel.Set, d, 0), d) with { DifficultiesInSet = Math.Max(1, setDifficulties.Count) }).ToList()
                    : new List<PreviewChart>();
                var scores = input.Scores ?? Array.Empty<ScoreRow>();
                bool hasLibrary = input.State is LibraryState.Loaded or LibraryState.Error;
                var visibleTabs = input.Tabs ?? Array.Empty<string>();
                tabCount = visibleTabs.Count;
                activeTab = tabCount > 0 ? Math.Clamp(input.ActiveTabIndex, 0, tabCount - 1) : 0;
                hasRail = input.ShowPersistentHeader;
                railActive = input.RailActive;
                // A rail tooltip names the entry under the pointer, or else the one the keyboard is on.
                int tooltip = -1;
                // Beside the settings panel the panel draws that name, over itself.
                if (hasRail && input.RailStyle == MenuRailStyle.IconsOnly && !UnderOverlay && !BesidePanel)
                {
                    if (hover is { } over) tooltip = MenuRail.IndexAt(over, input.RailStyle, CanvasHeight);
                    if (tooltip < 0 && focusStop == SongSelectFocus.Rail && Visibility.Visible) tooltip = railFocus;
                }
                // The pointer over an open list of modes marks the row it is on.
                if (modeMenuOpen && hover is { } pointed)
                {
                    int row = 0;
                    foreach (var hit in drawn.Hits)
                    {
                        if (!SongSelectHit.IsModeRow(hit.Action)) continue;
                        if (hit.Rect.Contains(pointed)) modeMenuHighlight = row;
                        row++;
                    }
                }
                hasRulesetSwitcher = input.ScoringPopover != null || !string.IsNullOrWhiteSpace(input.ActiveRulesetLabel);
                hasLocalOffset = hasLibrary && input.LocalOffsetMs.HasValue;
                SyncScoresLocked(
                    scores.Count,
                    input.ScoreState,
                    input.IsR7Scores,
                    input.ScoreChartKey,
                    hasLibrary,
                    input.AllSpeedsScores,
                    showSpeedScope: hasLibrary && selected != null,
                    ratePermille: input.PlaybackRatePermille,
                    stale: input.ScoresStale);
                bool speedChipHovered = !UnderOverlay && drag.Phase is not (DragPhase.Dragging or DragPhase.Gliding)
                    && hover is { } speedPointer
                    && (!BesidePanel || PointsBesidePanel(speedPointer, drawn.Hits))
                    && IsOverSpeedChip(speedPointer);
                view = new SongSelectView(
                    input.State, selected ?? Placeholder, selected, setCharts, listed, first, offset, selectedRow, total,
                    visibleTabs, input.Mods, input.SearchText, input.SearchPlaceholder, input.SortLabel,
                    scores, input.Status, input.EmptyMessage, input.EmptyActions, input.ListMessage, input.Hints, input.CountText,
                    input.Player, new MusicPlayerPointer(UnderOverlay || drag.Phase is DragPhase.Dragging or DragPhase.Gliding
                        || (BesidePanel && hover is { } away && !PointsBesidePanel(away, drawn.Hits)) ? null : hover, seekFraction),
                    ScoreState: input.ScoreState, ScoreStatusText: input.ScoreStatusText, IsR7Scores: isR7Scores, ScoreScrollOffset: scoreScrollOffset,
                    ActiveTabIndex: activeTab, ActiveRulesetLabel: input.ActiveRulesetLabel, RulesetChoices: input.RulesetChoices,
                    RulesetMenuOpen: input.RulesetMenuOpen, RulesetMenuHighlight: input.RulesetMenuHighlight,
                    ShowPersistentHeader: input.ShowPersistentHeader, UserPill: input.UserPill,
                    ScoringPopover: input.ScoringPopover, EmptyHeading: input.EmptyHeading,
                    ModeTabs: input.ModeTabs, ModeMenuOpen: modeMenuOpen, ModeMenuHighlight: modeMenuHighlight,
                    RailStyle: input.RailStyle, RailActive: input.RailActive, RailTooltip: tooltip, BackdropDim: input.BackdropDim,
                    ModeMenuLayouts: modeMenuOpen && modeMenuLayouts,
                    PlaybackRatePermille: input.PlaybackRatePermille, SpeedChipHovered: speedChipHovered,
                    AllSpeedsScores: allSpeedsScores,
                    LocalOffsetMs: hasLibrary ? input.LocalOffsetMs : null,
                    ShowOverallDifficulty: input.ShowOverallDifficulty,
                    ScoresStale: input.ScoresStale);
            }

            if (SynchronousArt) Art.Drain();
            images.BeginFrame();
            UiPainter.ResetTextSizeTracking();
            renderer.SetVirtualViewport(CanvasWidth, CanvasHeight);
            var hits = PreviewScreens.SongSelect(renderer, theme, view, images, CanvasWidth, CanvasHeight, playerBar, beforePopups);
            SmallestTextSize = UiPainter.SmallestTextSize;
            drawn = new DrawnFrame(hits, input.Items, effectiveSelected?.Set)
            {
                FirstRow = viewFirst,
                RowCount = viewCount,
                FilteredDifficulties = setDifficulties,
                Modes = input.ModeTabs
            };

            float? measuredListHeight = hits.FirstOrDefault(h => h.Action == SongSelectHit.ListAction) is { Action: not null } list ? list.Rect.Height : null;
            float? measuredScoresHeight = hits.FirstOrDefault(h => h.Action == SongSelectHit.ScoresAreaAction) is { Action: not null } scoresArea ? scoresArea.Rect.Height : null;
            if (measuredListHeight != null || measuredScoresHeight != null)
            {
                lock (sync)
                {
                    if (measuredListHeight is float lh) listHeight = lh;
                    if (measuredScoresHeight is float sh)
                    {
                        scoresViewportHeight = sh;
                        scoreScrollOffset = Math.Clamp(scoreScrollOffset, 0f, MaxScoreScrollLocked());
                    }
                }
            }

            // The ring and the hover go over the finished frame, from the rectangles it recorded.
            var painter = new UiPainter(renderer, skin, images);
            int selectedPill = -1;
            if (effectiveSelected is { } active)
            {
                for (int i = 0; i < setDifficulties.Count; i++)
                {
                    if (ReferenceEquals(setDifficulties[i], active.Difficulty))
                    {
                        selectedPill = i;
                        break;
                    }
                }
            }
            int focusedScore;
            Vector2? pointer;
            string focusKey;
            lock (sync)
            {
                pillCount = hits.Count(h => h.Action == SongSelectHit.PillAction);
                activePill = selectedPill;
                focusedScore = !scoresStale && HasScoresLocked() ? selectedScoreIndex : -1;
                // A list that is being dragged or glides is not being pointed at, nor is what an open list of modes or popover covers.
                pointer = drag.Phase is DragPhase.Dragging or DragPhase.Gliding ? null : hover;
                if (modeMenuOpen && pointer is { } covering && hits.Any(h => h.Action == SongSelectHit.ModeMenuAreaAction && h.Rect.Contains(covering)))
                    pointer = null;
                if (pointer is { } overPopover && hits.Any(h => h.Action == SongSelectHit.ScoringPopoverAreaAction && h.Rect.Contains(overPopover)))
                {
                    bool overPopoverControl = hits.Any(h =>
                        SongSelectHit.IsScoringPopoverAction(h.Action)
                        && h.Action != SongSelectHit.ScoringPopoverAreaAction
                        && h.Rect.Contains(overPopover));
                    if (!overPopoverControl)
                        pointer = null;
                }
                if (BesidePanel && pointer is { } beside && !PointsBesidePanel(beside, hits)) pointer = null;
                focusKey = focusStop switch
                {
                    SongSelectFocus.Rail => FocusTargets.Rail(railFocus),
                    SongSelectFocus.Tabs => $"tab:{activeTab}",
                    SongSelectFocus.Ruleset => "ruleset",
                    SongSelectFocus.Speed => FocusTargets.Speed,
                    SongSelectFocus.Mods => FocusTargets.Mods,
                    SongSelectFocus.Settings => FocusTargets.Settings,
                    SongSelectFocus.Search => FocusTargets.Search,
                    SongSelectFocus.Difficulties => FocusTargets.Pill(pillFocus),
                    SongSelectFocus.LocalOffset => FocusTargets.LocalOffset,
                    SongSelectFocus.ScoreScope => allSpeedsScores ? FocusTargets.ScoreScopeAll : FocusTargets.ScoreScopeSpeed,
                    SongSelectFocus.ScoreMode => isR7Scores ? FocusTargets.ScoreModeR7 : FocusTargets.ScoreModePlayed,
                    SongSelectFocus.Scores => FocusTargets.Scores,
                    _ => FocusTargets.List
                };
            }
            var targets = FocusTargets.SongSelect(painter, hits, selectedRow, selectedPill, focusedScore);
            float radius = skin.Shape.Radius;
            foreach (var hit in hits)
            {
                if (hit.Action == SongSelectHit.TabAction)
                {
                    var tabTarget = new FocusTarget(hit.Rect, radius, painter.PanelDepth(hit.Index == activeTab));
                    targets.AddFocus($"tab:{hit.Index}", tabTarget);
                    targets.AddHover(tabTarget);
                }
                else if (hit.Action == SongSelectHit.RailAction)
                {
                    // The highlighted entry is a raised button with a lip under it.
                    var railTarget = new FocusTarget(hit.Rect, radius, MenuRail.Entries[hit.Index].Destination == input.RailActive ? painter.PanelDepth() : 0f);
                    targets.AddFocus(FocusTargets.Rail(hit.Index), railTarget);
                    targets.AddHover(railTarget);
                }
                else if (hit.Action == SongSelectHit.ModeMoreAction)
                {
                    targets.AddHover(new FocusTarget(hit.Rect, Math.Min(8f, radius)));
                }
                else if (hit.Action == SongSelectHit.RulesetAction)
                {
                    var rulesetTarget = new FocusTarget(hit.Rect, radius, painter.PanelDepth(true));
                    targets.AddFocus("ruleset", rulesetTarget);
                    targets.AddHover(rulesetTarget);
                }
                else if (hit.Action == SongSelectHit.SpeedChipAreaAction)
                {
                    targets.AddFocus(FocusTargets.Speed, new FocusTarget(hit.Rect, Math.Min(radius, 9f), painter.PanelDepth(true)));
                }
                else if (hit.Action == SongSelectHit.SpeedDecreaseAction)
                {
                    if (PlaybackSpeed.NormalizePermille(input.PlaybackRatePermille) > PlaybackSpeed.MinPermille)
                        targets.AddHover(new FocusTarget(hit.Rect, Math.Min(7f, radius)));
                }
                else if (hit.Action == SongSelectHit.SpeedIncreaseAction)
                {
                    if (PlaybackSpeed.NormalizePermille(input.PlaybackRatePermille) < PlaybackSpeed.MaxPermille)
                        targets.AddHover(new FocusTarget(hit.Rect, Math.Min(7f, radius)));
                }
                else if (hit.Action == SongSelectHit.SpeedResetAction)
                {
                    if (!PlaybackSpeed.IsNormal(PlaybackSpeed.NormalizePermille(input.PlaybackRatePermille)))
                        targets.AddHover(new FocusTarget(hit.Rect, Math.Min(7f, radius)));
                }
                else if (hit.Action == SongSelectHit.RulesetChoiceAction
                    || hit.Action == SongSelectHit.UserPillAction
                    || (SongSelectHit.IsScoringPopoverAction(hit.Action) && hit.Action != SongSelectHit.ScoringPopoverAreaAction))
                {
                    targets.AddHover(new FocusTarget(hit.Rect, Math.Min(8f, radius)));
                }
            }
            // An overlay over the screen has the focus and the pointer, so the screen below shows neither.
            bool covered = UnderOverlay;
            targets.Paint(painter, focusKey, Visibility.Visible && !covered && !BesidePanel, covered ? null : pointer);
        }

        /// <summary>
        /// The chart that themes a screen drawn over the same song (the settings screen): its art and the colours measured from
        /// it, or a plain placeholder without a selection. Draw thread.
        /// </summary>
        public PreviewChart ThemeChart(BeatmapSet? set, BeatmapDifficulty? difficulty, UiImageCache images) =>
            set != null && difficulty != null ? SelectedChart(set, difficulty, images) : Placeholder;

        /// <summary>
        /// The selected chart with its art's colours, which theme the screen and tint the accent. Until a worker has
        /// measured them, the difficulty's colour stands in.
        /// </summary>
        private PreviewChart SelectedChart(BeatmapSet set, BeatmapDifficulty difficulty, UiImageCache images)
        {
            string? background = BackgroundOf(set, difficulty);
            if (background == null) Art.Request(set, -1);
            var colours = background == null ? null : ColoursOf(background, images);
            var fallback = UiSkin.RatingColour(ratingOf(difficulty));
            return ChartOf(set, difficulty, background, colours?.Art ?? fallback, colours?.Vibrant ?? fallback, IsArtPending(set, difficulty, background));
        }

        /// <summary>
        /// Whether a chart without a background path may still get one: its set has an archive whose art has not been unpacked.
        /// A set whose unpacked archive holds no art, or that has no archive, has none.
        /// </summary>
        private bool IsArtPending(BeatmapSet set, BeatmapDifficulty difficulty, string? background)
        {
            if (background != null || set.ArchivePath == null) return false;
            // The worker sets the background before marking the set unpacked, so art found between the caller's read and
            // this check still counts as pending (it reaches the chart next frame) rather than missing.
            return !Art.IsUnpacked(set) || BackgroundOf(set, difficulty) != null;
        }

        /// <summary>The measured colours of <paramref name="background"/>, or null while a worker measures them.</summary>
        private (Colour4 Art, Colour4 Vibrant)? ColoursOf(string background, UiImageCache images)
        {
            lock (sync)
            {
                if (artColours.TryGetValue(background, out var known)) return known;
                if (!SynchronousArt)
                {
                    // Measuring starts once the selection has stayed on this background; until then the difficulty's colour stands in.
                    double nowMs = Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;
                    if (!string.Equals(coloursBackground, background, StringComparison.Ordinal))
                    {
                        coloursBackground = background;
                        coloursDebounce.Changed(nowMs);
                    }
                    if (coloursDebounce.IsPending && !coloursDebounce.TryFire(nowMs)) return null;
                    if (!coloursPending.Add(background)) return null;
                }
            }

            (Colour4, Colour4) Measure() => (images.AverageColour(background) ?? Placeholder.ArtColour, images.VibrantColour(background) ?? Placeholder.VibrantColour);
            if (SynchronousArt)
            {
                var measured = Measure();
                lock (sync) artColours[background] = measured;
                return measured;
            }
            Task.Run(() =>
            {
                // Whatever happens, the song leaves the pending set, so a failed measurement does not leave it waiting forever.
                var measured = (Placeholder.ArtColour, Placeholder.VibrantColour);
                try
                {
                    measured = Measure();
                }
                finally
                {
                    lock (sync)
                    {
                        artColours[background] = measured;
                        coloursPending.Remove(background);
                    }
                }
            });
            return null;
        }

        /// <summary>A list row's chart; rows without unpacked art ask for it and show their placeholder meanwhile (call under the lock).</summary>
        private PreviewChart RowChart(BeatmapSet set, BeatmapDifficulty difficulty, int distanceFromCentre)
        {
            if (rows.TryGetValue(difficulty, out var known)) return known;
            string? background = BackgroundOf(set, difficulty);
            if (background == null) Art.Request(set, distanceFromCentre);
            var fallback = UiSkin.RatingColour(ratingOf(difficulty));
            var chart = ChartOf(set, difficulty, background, fallback, fallback, IsArtPending(set, difficulty, background));
            // Rows waiting for their art are rebuilt once it is unpacked.
            if (background != null || set.ArchivePath == null) rows[difficulty] = chart;
            return chart;
        }

        // Keeps the rows on screen where they are when the list is rebuilt around the same selection: the selected row stays put
        // while it was in view, otherwise the row at the top of the view does, so rows inserted above never push the selection
        // away. When the anchor is gone the view stays where it is, clamped to the new length by the next Follow. Call under the lock.
        private void KeepRowsInView(IReadOnlyList<ChartListItem> before, IReadOnlyList<ChartListItem> after, object? selectedKey)
        {
            var (first, _) = scroll.Window(pitch);
            if (first >= before.Count) return;
            int anchorRow = first;
            if (selectedKey != null)
            {
                for (int i = first; i < Math.Min(before.Count, first + visibleRows); i++)
                {
                    if (!ReferenceEquals(before[i].Difficulty, selectedKey)) continue;
                    anchorRow = i;
                    break;
                }
            }
            var anchor = before[anchorRow].Difficulty;
            for (int i = 0; i < after.Count; i++)
            {
                if (!ReferenceEquals(after[i].Difficulty, anchor)) continue;
                if (i != anchorRow) scroll.ShiftRows(i - anchorRow, pitch);
                return;
            }
        }

        private static string? BackgroundOf(BeatmapSet set, BeatmapDifficulty difficulty) => difficulty.BackgroundFilePath ?? set.BackgroundFilePath;

        private static double NowMs() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

        /// <summary>
        /// A cached row with the rating it shows now, and the colour of that rating in place of its art colours. A rating arrives
        /// after the row is cached and changes with the mods, so it is read on every frame and written back, which keeps later
        /// frames to a lookup and a compare. Call under the lock.
        /// </summary>
        private PreviewChart Rated(PreviewChart chart, BeatmapDifficulty difficulty)
        {
            var rating = ratingOf(difficulty);
            var skillsets = skillsetsOf?.Invoke(difficulty);
            if (chart.Rating == rating && chart.Skillsets == skillsets) return chart;
            var tint = UiSkin.RatingColour(rating);
            var updated = chart with { Rating = rating, ArtColour = tint, VibrantColour = tint, Skillsets = skillsets };
            if (rows.TryGetValue(difficulty, out var cached) && ReferenceEquals(cached, chart)) rows[difficulty] = updated;
            return updated;
        }

        private PreviewChart ChartOf(BeatmapSet set, BeatmapDifficulty difficulty, string? background, Colour4 art, Colour4 vibrant, bool artPending) => new(
            set.TitleOf(difficulty), set.ArtistOf(difficulty), set.Meta.Mapper, difficulty.Name, ratingOf(difficulty), set.BpmOf(difficulty),
            ChartTime.ToWholeSeconds(difficulty.Length), difficulty.NoteCount, odOf(difficulty), set.Meta.Language,
            set.Difficulties.Count, background, art, vibrant, artPending, Keymode: difficulty.Keymode, Skillsets: skillsetsOf?.Invoke(difficulty));

    }
}
