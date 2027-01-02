using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Runtime.CompilerServices;
using OpenRT.Accounts;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Beatmaps.Filtering;
using OpenRT.Configuration;
using OpenRT.Formats;
using OpenRT.Framework.Bindables;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Autoplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Recording;
using OpenRT.Gameplay.Replay;
using OpenRT.Gameplay.Scoring;
using OpenRT.Gameplay.Typing;
using OpenRT.Graphics;
using OpenRT.Graphics.Textures;
using OpenRT.Input;
using OpenRT.Library;
using OpenRT.Library.OsuLazer;
using OpenRT.Localization;
using OpenRT.Rating;
using OpenRT.Rating.Official;
using OpenRT.Skinning;
using OpenRT.Snapshots;
using OpenRT.Storage;
using OpenRT.Storyboards;
using OpenRT.Threading;
using OpenRT.Timing;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using OpenRT.Updates;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;
using Veldrid.Sdl2;
using Veldrid.StartupUtilities;

namespace OpenRT
{
    public enum ScreenState
    {
        SongSelect,
        Gameplay,
        Results
    }

    public partial class Game : IDisposable
    {
        private Sdl2Window window = null!;
        private IntPtr windowOwnerHandle;
        private IntPtr DialogOwnerHandle => OperatingSystem.IsWindows() && window is { Exists: true } ? windowOwnerHandle : IntPtr.Zero;
        /// <summary>The graphics system to draw with; null for the one the system suggests. Set it before <see cref="Run"/>.</summary>
        internal GraphicsBackend? Backend { get; set; }
        // Stands in for the window's size where pointer positions are mapped onto a canvas, for a game without a window.
        private Func<(int Width, int Height)>? canvasWindowSize = null;

        private (int Width, int Height) WindowSize => canvasWindowSize?.Invoke() ?? (window.Width, window.Height);
        private GraphicsDevice graphicsDevice = null!;
        private VeldridRenderer renderer = null!;

        private readonly InterpolatingFramedClock masterClock = new();
        private readonly OpenRT.Framework.Timing.FrameClock uiClock = new();

        private AudioManager audioManager = null!;
        private SkinManager skinManager = null!;
        private ScoreProcessor scoreProcessor = null!;
        private ModManager modManager = null!;
        private int playbackRatePermille = PlaybackSpeed.DefaultPermille;
        private readonly PlaybackSpeedDebouncer speedChangeDebounce = new(PlaybackSpeedDebouncer.DefaultDelayMs);
        private bool speedSortDeferredWhilePlaying;

        /// <summary>Selected playback speed in thousandths (500..2000 in steps of 50; 1000 is 1.00x). Persists across songs while the game runs.</summary>
        internal int PlaybackRatePermille => playbackRatePermille;

        /// <summary>Selected playback speed multiplier (0.50..2.00; 1.00 is normal speed).</summary>
        internal double PlaybackRate => PlaybackSpeed.ToRate(playbackRatePermille);

        /// <summary>Whether audio keeps its pitch when speed differs from 1.00x.</summary>
        internal bool PreservePitch => audioManager?.PreservePitch.Value ?? PlaybackSpeed.DefaultPreservePitch;

        private AudioManager? pitchBoundAudio;

        private void SubscribePitchChanges()
        {
            if (audioManager == null || ReferenceEquals(pitchBoundAudio, audioManager))
                return;
            if (pitchBoundAudio != null)
                pitchBoundAudio.PreservePitch.ValueChanged -= HandlePreservePitchChanged;
            pitchBoundAudio = audioManager;
            audioManager.PreservePitch.ValueChanged += HandlePreservePitchChanged;
        }

        private void HandlePreservePitchChanged(ValueChangedEvent<bool> _) => OnPreservePitchChanged();

        internal void OnPreservePitchChanged()
        {
            bool preservePitch = PreservePitch;
            double rate = activeReplayPlayer?.PlaybackRate ?? PlaybackRate;
            currentTrack?.SetRate(rate, preservePitch);
            musicPlayer?.RefreshPitch();
            RefreshChartSoundsForPitch();
        }

        /// <summary>Whether a debounced Song Select speed side effect (preview audio rate and full-list re-sort) is pending.</summary>
        internal bool IsSpeedChangeDebouncePending => speedChangeDebounce.IsPending;

        /// <summary>Sets the playback speed to <paramref name="permille"/> clamped to 500..2000 and snapped to steps of 50.</summary>
        internal int SetPlaybackRatePermille(int permille, bool debounce = false, double nowMs = double.NaN)
        {
            int normalized = PlaybackSpeed.NormalizePermille(permille);
            if (normalized == playbackRatePermille)
                return normalized;
            playbackRatePermille = normalized;
            OnPlaybackSpeedChanged(debounce, nowMs);
            return normalized;
        }

        /// <summary>Steps the playback speed by <paramref name="deltaSteps"/> steps of 0.05x within 0.50x..2.00x.</summary>
        internal int StepPlaybackRate(int deltaSteps, bool debounce = false, double nowMs = double.NaN) =>
            SetPlaybackRatePermille(PlaybackSpeed.StepPermilleBy(playbackRatePermille, deltaSteps), debounce, nowMs);

        /// <summary>Resets the playback speed to normal 1.00x.</summary>
        internal void ResetPlaybackRate(bool debounce = false, double nowMs = double.NaN) =>
            SetPlaybackRatePermille(PlaybackSpeed.DefaultPermille, debounce, nowMs);

        private void StepSongSelectSpeed(int deltaSteps)
        {
            int before = playbackRatePermille;
            StepPlaybackRate(deltaSteps, debounce: true, nowMs: inputFrameStampMs > 0.0 ? inputFrameStampMs : NowMs());
            if (playbackRatePermille != before)
                audioManager?.PlaySample("buttonsound");
        }

        private void ResetSongSelectSpeed()
        {
            int before = playbackRatePermille;
            ResetPlaybackRate(debounce: true, nowMs: inputFrameStampMs > 0.0 ? inputFrameStampMs : NowMs());
            if (playbackRatePermille != before)
                audioManager?.PlaySample("buttonsound");
        }

        private void OnPlaybackSpeedChanged(bool debounce, double nowMs)
        {
            double rate = PlaybackRate;
            if (scoreProcessor != null)
                scoreProcessor.SpeedMultiplier = rate;
            if (shownRatings != null)
            {
                shownRatings.Rate = rate;
                ratedViewItems = null;
                Interlocked.Increment(ref ratingChanges);
            }

            if (debounce && currentScreen == ScreenState.SongSelect && snapshotDirectory == null)
            {
                speedChangeDebounce.Schedule(double.IsNaN(nowMs) ? NowMs() : nowMs);
                return;
            }

            speedChangeDebounce.Cancel();
            ApplyPlaybackSpeedSideEffects();
        }

        private void ApplyPlaybackSpeedSideEffects()
        {
            if (!IsWatchingReplay)
                currentTrack?.SetRate(PlaybackRate, PreservePitch);
            if (shownRatings != null && SearchUsesRating())
                RefreshSearch();
        }

        /// <summary>Applies debounced preview music speed and full-list rating re-sort once rapid speed steps settle.</summary>
        internal void UpdateSpeedChangeDebounce(double nowMs)
        {
            if (currentScreen == ScreenState.SongSelect && speedChangeDebounce.TryFire(nowMs))
                ApplyPlaybackSpeedSideEffects();
        }

        private OpenRtDatabase database = null!;
        private DatabaseWriteQueue dbWriteQueue = null!;
        private LibraryStore libraryStore = null!;
        private SongLibrary songLibrary = null!;
        private RatingStore ratingStore = null!;
        private PlayStore playStore = null!;
        private ChartStateStore? chartStateStore;
        private readonly object chartAudioOffsetsLock = new();
        private readonly Dictionary<string, int> chartAudioOffsets = new(StringComparer.Ordinal);

        // Ratings of the library's charts, worked out in the background; the frame threads only read what is stored.
        private RatingCache ratingCache = null!;
        private OrtmConversionWorker ortmConversionWorker = null!;
        private ReplayRepairScanner replayRepairScanner = null!;
        private readonly ReplayRecorder replayRecorder = new();
        private static readonly TimeSpan ReplaySaveDrainTimeout = TimeSpan.FromSeconds(5);
        private readonly object pendingReplaySavesLock = new();
        private readonly List<Task> pendingReplaySaves = new();
        private ShownRatings shownRatings = null!;

        private bool CanSavePlays => snapshotDirectory == null && database?.IsWritable == true;

        private OdOverrideRatings odRatings = null!;
        // The OD the play being played or just played was judged at when the OD override is on; null for the chart's own.
        private double? playOdOverride;
        // Audio and release offsets frozen at play start so changing settings while paused cannot drift from the replay header.
        private int playGlobalAudioOffsetMs;
        private int playLocalAudioOffsetMs;
        private int playAudioOffsetMs;
        private int playReleaseOffsetMs;
        private bool playOffsetsLocked;
        private double? playFirstObjectMs;
        private readonly GameplayAdjustmentOsdState gameplayAdjustmentOsd = new();
        private volatile GameplayAdjustmentSnapshot? gameplayAdjustmentSnapshot;
        private ModifierKeys currentInputModifiers;
        private ReplayPlayer? activeReplayPlayer;
        private string? activeReplayPath;
        private string activeReplayPrimaryActionLabel = PlayResult.PlayAction;
        private (BeatmapSet Set, BeatmapDifficulty Diff)? replayOriginChart;
        private bool activeReplayIsEarlierReading;
        private bool viewingSyntheticChart;
        private int replayLoadGeneration;
        private PendingReplayLoad? pendingReplayLoad;

        private sealed record PendingReplayLoad(
            int Generation,
            int ResultsGeneration,
            ReplayPlaybackTarget Target,
            BeatmapSet? OriginSet,
            BeatmapDifficulty? OriginDiff,
            bool WasSynthetic,
            bool ResultIsEarlierReading,
            string ResultPrimaryAction);

        /// <summary>Whether gameplay is currently driven by a recorded <c>.ortr</c> replay rather than live input or autoplay.</summary>
        public bool IsWatchingReplay => activeReplayPlayer != null;

        private PlayfieldDrawable playfield = null!;
        private AutoplayEngine autoplay = null!;
        private TypingGameMode typingGameMode = null!;
        private VsrgGameMode vsrgGameMode = null!;
        private IGameMode? activeGameMode;
        private SettingsStore? settings;
        private readonly object storyboardLock = new();
        private StoryboardRenderer? activeStoryboard;
        private StoryboardChartData? activeStoryboardChart;
        private bool activeStoryboardHasAny;

        // The settings screen takes the whole window over whichever screen is current, and every key, text and pointer
        // event while it is open. Reading a settings file and applying it are split: the file is read off the update
        // thread, but applying it changes live settings (window mode, skin), so that happens on the update thread.
        private SettingsScreen settingsScreen = null!;
        private volatile bool settingsOpen;
        // The settings sidebar is the panel beside the menu rail that song select opens instead of the full page. It holds the
        // same settings as the page, so a value changed in one reads the same in the other.
        private SettingsSidebar settingsSidebar = null!;
        private volatile bool settingsSidebarOpen;
        // The menu rail entry the settings sidebar was opened by, which the rail highlights while the sidebar shows its section.
        private volatile RailDestination sidebarOpener = RailDestination.Settings;
        private Task<FilePickerResult>? settingsPick;
        private Task<FilePickerResult>? skinPick;
        private Task<FilePickerResult>? avatarPick;
        private Task<FilePickerResult>? folderPick;
        private Func<bool> folderPickerAvailable = () => FilePicker.IsAvailable;
        private Func<string, IntPtr, Task<FilePickerResult>> startFolderPick = (title, owner) => Task.Run(() => FilePicker.PickFolder(title, owner));
        private readonly VsrgSettings vsrgSettings = new();
        private bool applyingKeymodeVsrgSkin;
        private RulesetLibrary rulesetLibrary = null!;
        private RulesetManagerScreen rulesetManager = null!;
        private RulesetCompareScreen rulesetCompare = null!;
        private RulesetEditorScreen rulesetEditor = null!;
        private Task<FilePickerResult>? rulesetPick;
        private Action<string>? rulesetPicked;
        /// <summary>Optional handler that opens the ruleset manager from the song select quick switcher.</summary>
        internal Action? OpenRulesetsHandler { get; set; }
        private readonly SongSelectKeymodeTabs keymodeTabs = new();
        private sealed record KeymodeTabSnapshot(IReadOnlyList<string> VisibleTabs, int ActiveIndex, KeymodeKey? ActiveKeymode)
        {
            /// <summary>The modes behind <see cref="VisibleTabs"/>, with their song counts.</summary>
            public IReadOnlyList<SongSelectKeymodeTab>? ModeTabs { get; init; }

            /// <summary>What the layout of the tab shown lists.</summary>
            public LaneLayouts Layouts { get; init; } = LaneLayouts.Default;

            public static readonly KeymodeTabSnapshot Empty = new(Array.Empty<string>(), 0, null);
        }
        private volatile KeymodeTabSnapshot keymodeTabSnapshot = new(
            SongSelectKeymodeTabs.CoreKeymodes.Select(TextNames.Mode).ToArray(), 0, KeymodeKey.Typing);
        private sealed record SongSelectRulesetSnapshot(
            string? ActiveLabel,
            IReadOnlyList<string>? Choices,
            bool MenuOpen,
            int Highlight,
            ScoringPopoverView? Popover = null,
            bool UsesOverallDifficulty = false)
        {
            public static readonly SongSelectRulesetSnapshot Hidden = new(null, null, false, -1, null, false);
        }
        private sealed record ModeRatingCache(KeymodeKey Keymode, double? Rating);
        private IReadOnlyList<RulesetEntry> songSelectRulesetEntries = Array.Empty<RulesetEntry>();
        private volatile SongSelectRulesetSnapshot songSelectRulesetSnapshot = SongSelectRulesetSnapshot.Hidden;
        private bool rulesetMenuOpen;
        private int rulesetMenuHighlight = -1;
        private ScoringPopoverTab scoringPopoverTab = ScoringPopoverTab.RhythmJudge;
        // The lane choice last left in each tab of the header menu, per key count, so that going back to a tab brings its
        // level back. Forgotten when the menu closes.
        private readonly Dictionary<(KeymodeKey Keymode, ScoringPopoverTab Tab), string> leftScoringChoices = new();
        private volatile ModeRatingCache? cachedModeRating;
        private int modeRatingGeneration;
        private volatile AvatarEntry? cachedHeaderAvatar;
        private int cachedHeaderAvatarGen = -1;
        private int searchGeneration;
        private readonly ResultsLiveRescoreSession resultsRescoreSession = new();
        private bool resultsRulesetPickerOpen;
        private Task<AvatarImportOutcome>? avatarImport;
        private AvatarStore avatarStore = null!;
        private static readonly string[] AvatarImagePatterns = { "*.png", "*.jpg", "*.jpeg", "*.webp" };
        private sealed record AvatarImportOutcome(string SourcePath, AvatarEntry? Entry, string? Error);

        // The skin editor opens over the settings screen from its Edit skin button and takes every key, text and pointer event
        // while it is open; leaving it shows the settings again. Its file picks (skins, images, sounds) run off the update
        // thread like the settings screen's, and their results are handed back on the update thread.
        private SkinEditorScreen currentSkinEditor = null!;
        // Whichever editor is current (the game's own, or a snapshot's) draws the focus ring by the same rule as the other screens.
        private SkinEditorScreen skinEditor
        {
            get => currentSkinEditor;
            set
            {
                value.Visibility = focusVisibility;
                currentSkinEditor = value;
            }
        }
        private volatile bool skinEditorOpen;
        private Task<FilePickerResult>? editorPick;
        private Action<string>? editorPicked;
        private Task<SettingsFileRead>? settingsRead;
        // A file read while the ruleset editor had unsaved edits, held until the editor's question is answered.
        private SettingsFileRead? settingsFileOnHold;
        private readonly Queue<string> settingsFiles = new();
        private readonly List<string> pendingDrops = new();

        /// <summary>A settings file read off-thread: a plan to apply, or what went wrong.</summary>
        /// <param name="Plan">The parsed plan, or null.</param>
        /// <param name="NotAnExport">The file is readable but is not a Rhythm Typer settings export.</param>
        /// <param name="Error">Set when the file could not be read at all.</param>
        /// <param name="Gone">The file was not there; <see cref="Error"/> then holds the log's words.</param>
        private sealed record SettingsFileRead(string Path, RtSettingsImportPlan? Plan, bool NotAnExport, string? Error, bool Gone = false);

        private const long MaxSettingsFileBytes = 8L * 1024 * 1024;

        // Song select search (see ChartSearch): the query runs off the update thread
        // once typing pauses for SearchDelayMs, and its result is applied on the update thread.
        private const double SearchDelayMs = 200.0;
        private string searchQuery = "";
        // Set when a key press hands song select the keyboard (Space on Done or on the settings' Back): the space that key
        // also types arrives in the same input tick and is not part of the search. Update thread only.
        private bool dropSpaceThisTick;
        // The character a key types is not text when a binding took the key (the free typing key, or a key a settings row bound).
        private readonly BoundKeyTextGuard keyText = new();
        private SortMode searchSort = SortMode.Title;
        private double searchDueMs = double.NaN;
        private Task? searchTask;

        /// <summary>The rows a search found, with the search and the order it was for, and <see cref="searchGeneration"/> as it began.</summary>
        private sealed record SearchAnswer(string Query, SortMode Sort, int Generation, List<ChartListItem> Rows);

        private SearchAnswer? pendingSearchResult;
        // The empty list of a tab whose rows are still being made, and since when.
        private sealed record AwaitedRows(List<ChartListItem> Items, double SinceMs);
        private volatile AwaitedRows? awaitedRows;
        // Above this many charts the rows of a tab are made off the update thread: passing over them can take longer than a
        // frame.
        private const int ChartsSortedAtOnce = 3_000;
        // The layout of the tab shown, or what it lists, changed and the list is still that of before.
        private bool listDue;
        // The rows of the last answer to the search and the order as they stand, or -1 until the list shows one.
        private int searchMatches = -1;
        // The search and the mode that last listed a song, or for which the player played or looked at the chosen chart. While
        // they are not those that stand now, the player has asked for something that no list has answered yet, whatever
        // refresh, order or library comes between.
        private (string Query, KeymodeKey? Mode)? answered;
        private readonly DateAddedProvider dateAdded = new();
        private readonly List<TimestampedTextEvent> typedCharacters = new();
        // The character being routed through the input layers, whose moment and repeat flag the gameplay layer's host call reads.
        private TimestampedTextEvent routedText;
        private ModSelectScreen modSelect = null!;
        private ChartList chartList = null!;
        private NotificationOverlay notificationOverlay = null!;
        private UiSkin? fallbackToastSkin;
        // Set by the toast snapshot steps so captures include the toasts; read on the draw thread.
        private volatile bool captureToasts;
        // The volume control belongs to the update thread, which hands the draw thread a copy of how it looks each frame.
        private VolumeControlState volumeControl = null!;
        private volatile VolumeControlSnapshot? volumeSnapshot;
        // Set by the volume snapshot steps so captures include the control; read on the draw thread.
        private volatile bool captureVolume;

        // Replaced as a whole when the library finishes loading, so other threads read a complete list.
        private List<BeatmapSet> loadedBeatmaps = new();
        // The player's data folder (charts, caches, screenshots, skins); see UserStorage for how it is chosen.
        private readonly string dataRoot;
        private volatile bool libraryLoading;
        private bool libraryApplied;
        private bool libraryRefreshRequested;

        // Files dropped onto the window (main thread) are copied in off the update thread, one import at a time; its
        // result is applied on the update thread in song select, since it may unpack a skin and reload the library
        // (which replaces the chart list and switches the music). The first dropped chart is then selected.
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> droppedPaths = new();
        private Task<List<DroppedFile>>? dropImport;
        private DroppedFile? dropSelection;
        private bool libraryReloadDue;
        private string? pendingScreenshot;
        private OffscreenTarget? screenshotTarget;
        private UiSkinLibrary? uiSkins;
        private SkinGallery? skinGallery;
        // Drawn instead of every screen while the label-shapes snapshot is taken; null otherwise.
        private KeyLabelSheet? labelSheet;
        // Drawn instead of every screen while the kit-shapes snapshot is taken; null otherwise.
        private KitShapesSheet? kitShapesSheet;
        // Names the open text under the pointer; null in a build that has all its words.
        private OpenTextHints? openTextHints;
        private AudioTrack? currentTrack;
        private string? currentTrackSetKey;
        // The song of that set the track plays (BeatmapSet.SongKeyOf).
        private string? currentTrackSongKey;

        // Browsing song select: a selection starts its music, notes and wallpaper only after it has stayed put
        // (SelectionDebouncer), on a worker, and a preview that finished after a newer selection is thrown away.
        // KeepsMusic: the selection is another difficulty of the song already playing, so its load opens no audio and the music plays on.
        private sealed record PreviewLoad(int Generation, BeatmapSet Set, BeatmapDifficulty Difficulty, AudioTrack? Track, bool KeepsMusic);
        private readonly SelectionDebouncer previewDebounce = new();
        private (BeatmapSet Set, BeatmapDifficulty Difficulty)? previewWanted;
        // Where the music of a song that is opened again for a library reading goes on, and whether the player had paused it.
        private (BeatmapSet Set, string SongId, double PositionMs, bool Paused)? previewResume;
        private readonly object previewSync = new();
        private PreviewLoad? loadedPreview;
        private int previewGeneration;
        // The generation of the last selection whose load was applied or dropped; the music player shows Loading while the
        // current generation is ahead of it.
        private int previewAppliedGeneration;
        // The chart of the latest selection, which stays set after its load is dispatched.
        private ChartListItem? previewRequested;

        // The music of song select (fades, loop, pause), the order the player's next and previous buttons move in, and what the
        // update thread tells the draw thread about the music.
        private readonly SongSelectMusic songMusic = new();
        // One entry for each song, named by a difficulty played to it, so that going back finds the song of a set of several.
        private readonly ShuffleHistory<BeatmapDifficulty> shuffle = new(comparer: new OneSong());
        private volatile bool hasMusicTrack;
        private volatile bool musicLoading;
        // Visual snapshots replace the player's model with a fixed one, so a shot does not depend on what is playing.
        private volatile NowPlaying? snapshotPlayer;

        // The current play's lead-in (the wall-clock wait before chart time 0); null outside gameplay.
        private LeadInClock? leadIn;
        // The current chart's song time, replaced with every chart; the lead-in follows it during a play.
        private SongClock? songClock;

        // Esc and the ` key during a play act only once held (see HoldToAct); the update thread feeds them and the draw thread paints the meter.
        private readonly HoldToAct playHolds = new();
        private readonly PauseMenu pauseMenu = new();
        // Whether the current play is paused: the clock and music stand still and the pause menu is open. Written on the update thread.
        private volatile bool paused;
        // Whether the settings lie over a play, or are about to: from before they pause it until they are closed. Building their
        // rows takes a while, and a frame drawn meanwhile finds the play paused and no settings open, which without this would
        // show the pause menu. Written on the update thread, read on the draw thread.
        private volatile bool settingsOverPlay;
        private double pausedAtWallMs;

        // Whether the operating system cursor should be visible, decided by the update thread (CursorRule) and applied by the
        // window thread, which owns the window, when it differs from what was applied last.
        private int desiredCursorVisible = 1;
        private int appliedCursorVisible = 1;

        // Chart milliseconds subtracted from the clock when judging key releases (audio plus release offset).
        private double releaseJudgementOffsetMs;
        // Skip-intro and break marks of the current play, replaced as a whole so the draw thread reads a consistent set.
        private volatile GameplayMarks? gameplayMarks;
        private sealed record GameplayMarks(TimeSpan? SkipTarget, IReadOnlyList<TimeRange> Breaks, double SkippedAtWallMs = double.NaN);
        private double gameplayTimeMs;

        private BeatmapSet? currentBeatmapSet;
        private BeatmapDifficulty? currentDifficulty;
        // The row song select highlights, replaced whole by the update thread the moment a selection is raised. The draw
        // thread cannot pair the chart list's items with its index (the list swaps one before the other), so it takes the
        // highlighted chart from here and only looks its row up.
        private volatile ChartListItem? highlighted;
        // The picture drawn behind every screen, loaded by the image cache at window size (update thread writes, draw thread reads).
        private volatile string? wallpaperPath;

        private ScreenState currentScreen = ScreenState.SongSelect;

        // End of a play: the results appear 1 s after nothing is left to judge,
        // and the music plays on. The screen darkens over the playfield, then lightens over the results.
        private const double ResultsDelayMs = 1000.0;
        private const double ResultsFadeOutMs = 250.0;
        private const double ResultsFadeInMs = 450.0;
        private const float ResultsCanvasWidth = 1920f, ResultsCanvasHeight = 1080f;
        private double playEndMs = double.NaN;
        private double resultsDueMs = double.NaN;
        private double resultsShownMs = double.NaN;
        private volatile PlayResult? playResult;
        private volatile PreviewChart? resultsChart;
        private volatile IReadOnlyList<(string Action, RectangleF Rect)>? resultsButtons;
        private int resultsGeneration;
        private int playSaveGeneration;
        private int avatarGeneration;
        private volatile bool isR7Scores;
        private volatile bool allSpeedsScores;
        private sealed record ScoreQueryKey(
            string ChartHash,
            string SourceFileSha256,
            string SourceChart,
            // Two charts with the same notes can be made for different layouts, and a play of another layout is marked.
            KeymodeKey Layout,
            bool IsR7,
            bool AllSpeeds,
            int RatePermille,
            int SaveGeneration,
            int ConversionGeneration,
            int AvatarGeneration,
            ReplayRepairReport? RepairReport);
        private sealed record CachedChartScores(
            ScoreQueryKey Key,
            ScoreListState State,
            string? StatusText,
            IReadOnlyList<PlayRecord> Records,
            IReadOnlyList<ScoreRow> Rows);
        /// <summary>
        /// How long a newly started Song Select score query may stay in flight while the panel keeps showing the previous
        /// score rows (stale-while-revalidate) before switching to the loading skeleton state.
        /// </summary>
        public const double ScoreLoadGraceMs = 120.0;

        private volatile CachedChartScores? cachedSongSelectScores;
        private readonly object scoreReadsLock = new();
        private readonly List<Task> scoreReads = new();
        private volatile bool scoreReadsEnded;
        private volatile ScoreQueryKey? pendingScoreQueryKey;
        private double pendingScoreQuerySinceMs;
        private int scoreReadGeneration;
        private volatile bool isRunning = true;

        // Visual snapshots (--visual-snapshots): a quality check that drives the game through its screens,
        // saves a PNG of each for review or comparison between builds, then quits.
        private readonly string? snapshotDirectory;
        private readonly string? snapshotFilter;
        // The timed runs (fast scroll, search, dense chart) belong to --perf-runs, which takes no shots; a visual run takes
        // stand-in shots of the screens those runs pass through, without measuring anything.
        private readonly bool perfRunsOnly;
        private readonly List<PerfRunResult> perfRunResults = new();
        private readonly List<(string? Shot, double WaitMs, Action Enter)> snapshotSteps = new();
        private int snapshotStep = -1;
        private double snapshotStepStart;
        private int awaitedScreenshots = -1;
        private int screenshotsTaken;
        // The interface audit of the snapshot frames; null outside a snapshot run, where nothing records.
        private readonly OpenRT.UI.Audit.UiAuditSession? uiAudit;

        // A shot of a still screen is taken once the screen has been idle for a few drawn frames (SnapshotSettle) instead of after its
        // fixed wait, which stays the upper limit. The steps listed here do it; every other step keeps its fixed wait, because it
        // shows motion or a timed moment. The tracker collects what the draw thread reports busy while a frame is drawn.
        private readonly HashSet<int> settleSteps = new();
        private readonly SnapshotSettle settle = new();
        private readonly BusyTracker busyTracker = new();
        private int settledShots, timedOutShots, mismatchedShots;

        // --settle-verify: after a settled shot the step still waits out its full wait (the settle limit), takes the shot again, and compares the two.
        private readonly bool settleVerify;
        private enum VerifyStage { None, SettledRequested, WaitingForFixedWait, FixedRequested }
        private VerifyStage verifyStage;
        private CapturedFrame? settledFrame;
        // Written by the draw thread when a verify run captures; read by the update thread once the capture is counted.
        private CapturedFrame? lastCapture;
        private int pendingFrameCapture;
        private sealed record CapturedFrame(RgbaPixel[] Pixels, int Width, int Height);

        // The animation time of the art placeholders while a snapshot step holds it still; NaN follows the UI clock. Written on the
        // update thread, read on the draw thread.
        private double snapshotArtSeconds = double.NaN;

        // The fast-scroll performance snapshot moves the selection like a held arrow key (about 33 rows a second) and
        // records the interval of every frame drawn meanwhile, so a stall on either thread shows up as a long frame.
        private const int FastScrollRows = 300;
        // The row the run starts from; a library with fewer rows starts at its last one.
        private const int FastScrollStartRow = 200;
        private const double FastScrollRowMs = 30.0;
        private const double FastScrollWarmUpMs = 2000.0;
        private readonly object frameProbeSync = new();
        private List<double>? frameProbe;
        private int fastScrollRowsLeft;
        private double fastScrollNextRowMs;
        // A performance run (fast scroll, search) measures what a frame costs, so it draws without vsync or the draw thread's rate
        // cap. The update thread asks for it; the draw thread applies it, because the swapchain belongs to the thread that presents.
        private volatile bool perfRunUncapped;

        // The search performance snapshot applies these queries through the real search path, a pause apart, and records the
        // longest frame drawn after each: a search replaces every visible row at once.
        private static readonly string[] SearchRunQueries = { "a", "ka", "kar", "kare", "", "the", "zz", "" };
        private const double SearchRunQueryMs = 400.0;
        // How long after the pause following the last query the run waits for that query's list before it ends anyway.
        private const double SearchRunResultWaitMs = 600.0;
        private BeatmapSet? searchRunSavedSet;
        private BeatmapDifficulty? searchRunSavedDifficulty;
        private int searchRunNext = -1;
        private double searchRunNextMs;
        private readonly List<int> searchRunFrameMarks = new();
        private TimeSpan perfRunGcPause;
        private int perfRunFullCollections;
        // The draw thread's pace from the frame limit and the window; the main thread reads the window, the draw thread applies it.
        private readonly DrawPacing drawPacing = new();
        // The screen's refresh rate changes with the screen the window is on and with its display mode, neither of which is
        // reported as an event here, so the main thread asks again this often.
        private const double ScreenReadMs = 500.0;
        private long screenReadTicks;

        /// <param name="storage">The data folder (<see cref="UserStorage.Resolve(string, Action{string})"/>).</param>
        /// <param name="visualSnapshotDirectory">When set, the game visits each screen, saves a screenshot of
        /// it into this folder, and exits.</param>
        /// <param name="visualSnapshotFilter">When set, only snapshots whose names contain this text are saved.</param>
        /// <param name="verifySettledSnapshots">
        /// Also takes each settled snapshot again after its fixed wait and reports every difference between the two.
        /// </param>
        /// <param name="perfRuns">With <paramref name="visualSnapshotDirectory"/>: instead of taking shots, run the timed
        /// fast-scroll, search and dense-chart measurements and write their statistics as JSON into that folder.</param>
        public Game(StorageLocation storage, string? visualSnapshotDirectory = null, string? visualSnapshotFilter = null,
            bool verifySettledSnapshots = false, bool perfRuns = false)
        {
            snapshotDirectory = visualSnapshotDirectory;
            snapshotFilter = visualSnapshotFilter;
            settleVerify = verifySettledSnapshots && visualSnapshotDirectory != null;
            perfRunsOnly = perfRuns && visualSnapshotDirectory != null;
            uiAudit = visualSnapshotDirectory == null ? null : OpenRT.UI.Audit.UiAuditSession.TryStart(visualSnapshotDirectory);
            dataRoot = storage.Root;
            if (visualSnapshotDirectory != null) UiBusy.Track(busyTracker);
        }

        private long lastDrawTicks;
        private readonly FrameRateMeter frameRate = new(Stopwatch.Frequency);

        // The FPS / thread readout owns its texture and redraws it at most every ReadoutRefreshMs, because a cached
        // texture per distinct string would grow without bound as the numbers change.
        private const double ReadoutRefreshMs = 250.0;
        private OpenRT.Graphics.Fonts.FontGlyph? readoutGlyph;
        private string readoutText = "";
        private bool readoutHasMetrics;
        private long readoutUpdatedTicks;
        // Song select, drawn with the UI kit; the chart list holds the list, search results and selection behind it.
        // Song select, drawn with the UI kit; the carousel stays the list, search and selection model behind it.
        private SongSelectScreen songSelectScreen = null!;
        private volatile IReadOnlyList<string> modLabels = Array.Empty<string>();

        // Decoupled Threading & Input Queue
        private readonly object graphicsLock = new();
        private readonly InputEventQueue inputQueue = new();
        // Every key, character and pointer event is routed here on the update thread (see GameInputLayout).
        private InputStack inputStack = null!;
        // Whether screens draw the keyboard focus ring: shown by navigation keys, hidden by a button press.
        private readonly FocusVisibility focusVisibility = new();
        // The focus and hover of the results screen's buttons, which the gallery's results drawing reports as rectangles.
        private readonly ResultsControls resultsControls = new();
        // The pointer position of the last move queued, so a pump that did not move the pointer queues no move.
        private Vector2 lastQueuedPointer = new(float.NaN, float.NaN);
        private double inputFrameStampMs;
        private readonly List<TimestampedKeyEvent> keyEventBuffer = new();
        private readonly List<TimestampedMouseEvent> mouseEventBuffer = new();
        private readonly List<TimestampedScrollEvent> scrollEventBuffer = new();
        private ThreadRunner threadRunner = null!;
        private int pendingWindowMode = -1;
        // The mode the window is in, which the setting is a step ahead of until the main thread applies it (main thread).
        private WindowMode appliedWindowMode = WindowMode.Windowed;
        private readonly MaximizeWatch maximizeWatch = new();
        // Set on the main thread when the player maximizes the window; the update thread then changes the setting.
        private int maximizedPending;
        private bool firstFrameLogged;

        // Set on the main thread when the window loses focus; the update thread then releases held keys.
        private int focusLostPending;

        // Set on the main thread when the pointer leaves the window.
        private int pointerLeftPending;

        /// <summary>
        /// Opens the database of a data folder. One that cannot be opened or brought to the current schema, or that belongs to
        /// a newer game, ends the start, after <paramref name="tell"/> has given the player a title and a message. Nothing in
        /// it is lost: an upgrade is one transaction. Where scores start again, <paramref name="note"/> says so before the
        /// tables are made: a start that ends before they are saved says it again.
        /// </summary>
        internal static OpenRtDatabase OpenDatabase(
            string dataRoot, bool writable, Action<string, string> tell, DatabaseSchema? schema = null, Action<string, string>? note = null)
        {
            try
            {
                return OpenRtDatabase.Open(dataRoot, writable, schema ?? DatabaseSchema.Current, beforeTables: () =>
                {
                    if (OpenRtDatabase.HasEarlierDatabase(dataRoot))
                        note?.Invoke(Texts.Messages.ScoresStartAgainTitle(), Texts.Messages.ScoresStartAgain(dataRoot));
                });
            }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException
                || (ex is InvalidOperationException && ex.Message.StartsWith("ERR_DB_SCHEMA_VERSION_OUTDATED", StringComparison.Ordinal)))
            {
                Console.WriteLine($"[ERROR] ERR_DB_OPEN_FAILED: {OpenRtDatabase.PathIn(dataRoot)}: {ex.Message}");
                tell(Texts.Messages.StartFailedTitle(), Texts.Messages.DatabaseUnreadable());
                throw;
            }
            catch (InvalidOperationException ex) when (ex.Message.StartsWith("ERR_DB_SCHEMA_VERSION_UNSUPPORTED", StringComparison.Ordinal))
            {
                Console.WriteLine($"[ERROR] ERR_DB_OPEN_FAILED: {OpenRtDatabase.PathIn(dataRoot)}: {ex.Message}");
                tell(Texts.Messages.StartFailedTitle(), Texts.Messages.DatabaseNewer());
                throw;
            }
        }

        public void Run()
        {
            // 1. Initialize Window and Graphics Device
            var windowCI = new WindowCreateInfo
            {
                X = 100,
                Y = 100,
                WindowWidth = DesktopWindow.Width,
                WindowHeight = DesktopWindow.Height,
                WindowTitle = "OpenRT",
                WindowInitialState = WindowState.Hidden
            };

            var gdOptions = new GraphicsDeviceOptions
            {
                PreferStandardClipSpaceYDirection = true,
                PreferDepthRangeZeroToOne = true,
                SyncToVerticalBlank = true
            };

            // Visual snapshots and performance runs keep the window above, so their pictures and numbers compare between machines.
            if (snapshotDirectory == null) appliedWindowMode = WindowModes.AtStartup(dataRoot, OperatingSystem.IsMacOS(), settingsPatience);

            if (OperatingSystem.IsWindows()) DesktopWindow.ShareTheScreen();
            WindowIcon.Open(
                () => VeldridStartup.CreateWindowAndGraphicsDevice(
                    windowCI, gdOptions, Backend ?? VeldridStartup.GetPlatformDefaultBackend(), out window, out graphicsDevice),
                () =>
                {
                    WindowIcon.Set(window.SdlWindowHandle);
                    // Asked for while the window is still hidden, so it opens at this size and place.
                    if (appliedWindowMode == WindowMode.Fullscreen) window.WindowState = WindowState.BorderlessFullScreen;
                    else if (snapshotDirectory == null) DesktopWindow.PlaceWindowed(window.SdlWindowHandle, ScreenRefresh.ScreenOf(window.SdlWindowHandle));
                },
                () => window.Visible = true);
            if (OperatingSystem.IsWindows()) windowOwnerHandle = window.Handle;
            Action stopListening = DesktopWindow.KeepOpenWhenAskedToClose(window, RequestToClose, QuitForTheSystem);
            Console.WriteLine($"[INFO] graphics: {graphicsDevice.BackendType}, {graphicsDevice.DeviceName}, window {window.Width}x{window.Height}");
            renderer = new VeldridRenderer(graphicsDevice, window.Width, window.Height);

            window.Resized += () =>
            {
                if (window.Width <= 0 || window.Height <= 0) return;
                lock (graphicsLock)
                {
                    graphicsDevice.ResizeMainWindow((uint)window.Width, (uint)window.Height);
                    renderer.Resize(window.Width, window.Height);
                }
            };

            // 2. Initialize Subsystems
            audioManager = new AudioManager();
            if (snapshotDirectory != null)
            {
                Console.WriteLine(audioManager.IsInitialized
                    ? $"[INFO] audio device: {audioManager.DeviceName} (device {audioManager.Device})"
                    : "[WARN] ERR_AUDIO_DEVICE_UNAVAILABLE: no BASS device opened; the run has no sound");
            }
            volumeControl = new VolumeControlState(new AudioVolumeLevels(audioManager));
            skinManager = new SkinManager(Path.Combine(dataRoot, "Skins"));
            avatarStore = new AvatarStore(dataRoot);
            rulesetLibrary = new RulesetLibrary(dataRoot);
            scoreProcessor = new ScoreProcessor();
            modManager = new ModManager();
            // Visual snapshots read existing data without modifying the data folder or creating files on disk.
            database = OpenDatabase(dataRoot, writable: snapshotDirectory == null, (title, message) =>
            {
                if (snapshotDirectory == null) ErrorDialog.Show(window.SdlWindowHandle, title, message);
            }, note: (title, message) => ErrorDialog.ShowNote(window.SdlWindowHandle, title, message));
            dbWriteQueue = new DatabaseWriteQueue(database);
            libraryStore = new LibraryStore(database, dbWriteQueue);
            if (snapshotDirectory == null) osuLazer = new LazerLibrary(dataRoot);
            songLibrary = new SongLibrary(dataRoot, libraryStore) { OsuLazer = osuLazer };
            ratingStore = new RatingStore(database, dbWriteQueue);
            playStore = new PlayStore(database, dbWriteQueue);
            if (snapshotDirectory == null)
            {
                chartStateStore = new ChartStateStore(database, dbWriteQueue);
                try
                {
                    var loadedOffsets = chartStateStore.LoadAudioOffsets();
                    lock (chartAudioOffsetsLock)
                    {
                        foreach (var (hash, offset) in loadedOffsets)
                            chartAudioOffsets[hash] = offset;
                    }
                }
                catch (Microsoft.Data.Sqlite.SqliteException ex)
                {
                    Console.WriteLine($"[WARN] ERR_CHART_STATE_LOAD_FAILED: {ex.Message}");
                }
            }
            ratingCache = new RatingCache(ratingStore, persist: snapshotDirectory == null, loadAsync: snapshotDirectory == null);
            ortmConversionWorker = new OrtmConversionWorker(dataRoot, libraryStore, persist: snapshotDirectory == null);
            replayRepairScanner = new ReplayRepairScanner(dataRoot, playStore, ResolveReplayChart, persist: snapshotDirectory == null);
            WatchScannedPlays(replayRepairScanner);
            odRatings = new OdOverrideRatings();
            shownRatings = new ShownRatings(ratingCache, odRatings);
            // The OD override starts at the OD of the chart highlighted in song select, which is the one a player picking mods has in view.
            modManager.ChartOd = () => (highlighted?.Difficulty ?? currentDifficulty)?.OverallDifficulty;

            playfield = new PlayfieldDrawable(skinManager, audioManager, scoreProcessor)
            {
                RelativeSizeAxes = Axes.Both,
                Size = Vector2.One
            };

            autoplay = new AutoplayEngine(playfield, audioManager, scoreProcessor);
            typingGameMode = new TypingGameMode(playfield, autoplay, scoreProcessor, replayRecorder);
            vsrgGameMode = new VsrgGameMode(skinManager, audioManager, scoreProcessor);
            activeGameMode = typingGameMode;
            resultsControls.Visibility = focusVisibility;
            modSelect = new ModSelectScreen(modManager, skinManager.RhythmJudgeLevel) { Visibility = focusVisibility };
            CreateChartList();
            songSelectScreen = new SongSelectScreen(ChartLibrary.MediaDirectory(dataRoot))
            {
                SynchronousArt = snapshotDirectory != null,
                Visibility = focusVisibility,
                RatingOf = shownRatings.Of,
                SkillsetsOf = SkillsetsOfDifficulty,
                OdOf = PlayOdOf
            };
            WireSongSelectScoreEvents();
            notificationOverlay = new NotificationOverlay(ToastSkin);
            if (TextStore.Current.HasOpenTexts) UiPainter.OpenTexts = openTextHints = new OpenTextHints(TextStore.Current);

            // Hook Window Modes to be processed safely on the main thread
            skinManager.WindowMode.ValueChanged += e =>
            {
                if (snapshotDirectory == null) Interlocked.Exchange(ref pendingWindowMode, (int)e.NewValue);
            };
            window.FocusLost += () => Interlocked.Exchange(ref focusLostPending, 1);
            window.MouseLeft += () => Interlocked.Exchange(ref pointerLeftPending, 1);
            window.DragDrop += e => droppedPaths.Enqueue(e.File);

            threadRunner = new ThreadRunner(UpdateStep, AudioStep, _ => Draw());
            // Visual snapshots keep the default pace whatever the player saved, so their waits compare between machines.
            skinManager.FrameLimit.ValueChanged += e =>
            {
                if (snapshotDirectory == null) drawPacing.SetLimit(e.NewValue);
            };

            modManager.OnModsChanged += () =>
            {
                modLabels = ModLabels();
                shownRatings.OdOverride = modManager.OdOverride;
                // A new OD has no ratings, so the rows in view are handed over again to rate first.
                ratedViewItems = null;
                RatingDisplayChanged();
                // The header names the OD of the typing mode's official rating.
                RefreshSongSelectRulesetSnapshot();
            };

            // Saved settings apply after the handlers above, so a saved window mode or frame limit takes effect.
            BindSettings();
            CreateUpdateChecker();
            CreateMapDownloads();

            // Load default hitsounds & beatmaps
            LoadDefaultSounds();
            DiscoverBeatmaps();
            WatchOsuLazer();

            uiSkins = new UiSkinLibrary(UiSkinLibrary.FindDirectory(dataRoot), watch: true);
            skinGallery = new SkinGallery(uiSkins, images =>
            {
                var sets = loadedBeatmaps.Take(PreviewData.MaxSets).ToList();
                foreach (var set in sets) RtmParser.ExtractMedia(set, ChartLibrary.MediaDirectory(dataRoot));
                return sets.Count > 0 ? PreviewData.FromSets(sets, images, shownRatings.Of, SkillsetsOfDifficulty) : PreviewData.Samples();
            }, skinManager, () => skinManager.FolderSkins.Count > 0 ? (skinManager.FolderSkins[0].Skin, skinManager.FolderSkins[0].Folder) : (null, null));
            // The menu theme and UI skin are player settings; the gallery shows them and its M key changes the theme (see InputHost.HandleGalleryKey).
            skinGallery.Mode = skinManager.InterfaceMode.Value;
            skinManager.InterfaceMode.ValueChanged += e => { if (skinGallery != null) skinGallery.Mode = e.NewValue; };
            RestoreUiSkin(skinGallery, skinManager);

            var gallery = skinGallery;
            // The accent setting colours every menu and, as the dark theme shows it, the built-in OpenRT gameplay skins.
            void ApplyAccent()
            {
                gallery.ShowAccent(skinManager.Accent);
                skinManager.ApplyAccent(gallery.ActiveSkin.AccentFor(skinManager.Accent.Preferences(ThemeMode.Dark), null));
            }
            ApplyAccent();
            skinManager.Accent.Changed += ApplyAccent;
            skinEditor = new SkinEditorScreen(new SkinEditorEnvironment(
                skinManager, Path.Combine(dataRoot, "Exports"), () => FilePicker.IsAvailable, PickForSkinEditor, notificationOverlay,
                keymode => vsrgSettings.Resolve(keymode).SplitPlayfield), CloseSkinEditor);
            rulesetCompare = new RulesetCompareScreen(rulesetLibrary, CloseRulesetCompare) { Visibility = focusVisibility };
            rulesetEditor = new RulesetEditorScreen(new RulesetEditorEnvironment(
                rulesetLibrary, skinManager.ColourPickerMode, notificationOverlay, OnRulesetSaved), CloseRulesetEditor)
            {
                Visibility = focusVisibility
            };
            rulesetManager = new RulesetManagerScreen(new RulesetManagerEnvironment(
                rulesetLibrary,
                ActiveSettingsMode,
                mode => ActiveRulesetIdFor(mode, ActiveSettingsKeymode()),
                ApplySelectedRulesetId,
                () => FilePicker.IsAvailable,
                PickForRulesetManager,
                OpenFolder,
                OpenRulesetEditor,
                OpenRulesetCompare,
                OnRulesetDeleted,
                () => skinManager.RhythmJudgeLevel.Value,
                level =>
                {
                    skinManager.RhythmJudgeLevel.Value = level;
                    RefreshSongSelectRulesetSnapshot();
                },
                () => skinManager.ShowOfficialRatings.Value), CloseRulesetManager)
            {
                Visibility = focusVisibility
            };
            CreateProfile();
            OpenRulesetsHandler = OpenRulesetManager;
            var settingsEnvironment = new SettingsEnvironment(
                skinManager, audioManager,
                () => gallery.SkinNames, () => gallery.SkinName, name =>
                {
                    SelectUiSkin(gallery, skinManager, name);
                    ApplyAccent();
                },
                () => FilePicker.IsAvailable, ImportSettingsWithPicker, ImportSkinWithPicker, OpenSkinEditor, modManager, notificationOverlay,
                AccentSkin: () => gallery.ActiveSkin,
                AvatarFileNames: () => avatarStore.ListAvatars().Select(a => a.FileName).ToArray(),
                ImportAvatar: ImportAvatarWithPicker,
                OpenAvatarsFolder: OpenAvatarsFolder,
                Vsrg: vsrgSettings,
                ActiveMode: ActiveSettingsMode,
                ActiveKeymode: ActiveSettingsKeymode,
                VsrgSkinNames: () => skinManager.AvailableVsrgSkinNames,
                VsrgSkin: () => vsrgSettings.ActiveSkin.Value,
                SelectVsrgSkin: name => skinManager.SelectVsrgSkin(name),
                ScreenRefreshHz: () => drawPacing.RefreshHz,
                SongSelectSkinDim: () => Math.Round(gallery.BackdropDim * 100.0, 4),
                LibraryLayouts: LibraryLayouts,
                ExternalFolders: () => ChartLibrary.ExternalFolders(dataRoot),
                AddExternalFolder: AddExternalFolderWithPicker,
                RemoveExternalFolder: RemoveExternalFolderByPath,
                IsExternalFolderAway: folder => songLibrary.IsAway(folder),
                FolderNote: SongFolderNote,
                OsuLazer: osuLazer == null ? null : () => osuLazer.Status,
                OsuLazerShown: () => osuLazer?.WantCount(),
                SwitchOsuLazer: SwitchOsuLazer,
                ChooseOsuLazerFolder: ChooseOsuLazerFolder,
                OpenRulesets: OpenRulesetManager);
            settingsScreen = new SettingsScreen(settingsEnvironment, CloseSettings, OpenSettingsPanelFromPage)
            {
                Visibility = focusVisibility
            };
            // The skin editor opens over the full settings page, so the sidebar's Edit skin button preserves its mode filter.
            settingsSidebar = new SettingsSidebar(settingsEnvironment with
                {
                    EditSkin = () =>
                    {
                        var sidebarMode = settingsSidebar.ModeFilter;
                        OpenSettings();
                        settingsScreen.SetModeFilter(sidebarMode);
                        settingsScreen.SelectSection(SettingsSectionId.Skin);
                        OpenSkinEditor();
                    }
                },
                CloseSettingsSidebar, OpenSettingsPageFromSidebar)
            {
                Visibility = focusVisibility
            };
            CreateMusic();
            CreateGetMaps();
            inputStack = GameInputLayout.Create(new InputHost(this), settingsScreen, settingsSidebar, modSelect, focusVisibility,
                notificationOverlay, () => new Vector2(window.Width, window.Height),
                rulesetManager, rulesetCompare, rulesetEditor, profileScreen, musicScreen, getMapsScreen, audioManager);

            WatchTicks();
            threadRunner.Start();
            Action showWindow = () => ShowWindow(window);

            // 3. Message Pump Loop
            while (isRunning && window.Exists)
            {
                InputSnapshot snapshot = window.PumpEvents();
                if (!isRunning || !window.Exists) break;
                capsLockOn = capsLockSource();
                ShowRequests.Take(showWindow);

                // Process pending window mode switches on the main thread
                int targetMode = Interlocked.Exchange(ref pendingWindowMode, -1);
                if (targetMode >= 0)
                {
                    ApplyWindowMode((WindowMode)targetMode);
                }

                // The cursor belongs to the window thread; it changes only when the rule's answer does.
                int cursorVisible = Volatile.Read(ref desiredCursorVisible);
                if (cursorVisible != appliedCursorVisible)
                {
                    window.CursorVisible = cursorVisible == 1;
                    appliedCursorVisible = cursorVisible;
                }

                // High-Frequency Timestamped Input Enqueueing
                EnqueueSnapshot(snapshot);
                // A field that asked for the clipboard gets it from this thread, which the window system answers.
                clipboard.Serve();

                // After the input, whose timestamps would otherwise include the time these questions take. Visual snapshots run
                // without anyone at the window, often without focus, and must not slow down for it.
                if (snapshotDirectory == null) ReadWindowState();

                // The draw thread renders; pumping here about every millisecond keeps key
                // timestamps within ~1 ms of the key press instead of one drawn frame.
                Thread.Sleep(1);
            }

            ShowRequests.Close();

            // The cursor setting outlives the window in the video system, so a play that was left by closing the window must not
            // leave it hidden.
            if (appliedCursorVisible == 0)
            {
                window.CursorVisible = true;
                appliedCursorVisible = 1;
            }

            isRunning = false;
            stopListening();

            // Drawing ends first. Dispose releases the graphics device after it, and destroys the window last.
            threadRunner.DrawThread.Stop();
            HideWindowOnceDrawn();
        }

        /// <summary>
        /// Watches for the window being maximized, and tells the draw thread's pace what the window is doing and, now and then,
        /// its screen's refresh rate (main thread).
        /// </summary>
        private void ReadWindowState()
        {
            var flags = Sdl2Native.SDL_GetWindowFlags(window.SdlWindowHandle);
            drawPacing.SetWindow(
                hasFocus: (flags & SDL_WindowFlags.InputFocus) != 0,
                isMinimized: (flags & (SDL_WindowFlags.Minimized | SDL_WindowFlags.Hidden)) != 0);
            long now = Stopwatch.GetTimestamp();
            // A Mac stays windowed: the fullscreen window has not been seen on a real Mac yet.
            if (!OperatingSystem.IsMacOS()
                && maximizeWatch.JustMaximized(appliedWindowMode, (flags & SDL_WindowFlags.Maximized) != 0,
                    (flags & (SDL_WindowFlags.Minimized | SDL_WindowFlags.Hidden)) != 0, now * 1000.0 / Stopwatch.Frequency))
                Interlocked.Exchange(ref maximizedPending, 1);

            if (screenReadTicks != 0 && Stopwatch.GetElapsedTime(screenReadTicks, now).TotalMilliseconds < ScreenReadMs) return;
            screenReadTicks = now;
            drawPacing.SetRefreshRate(ScreenRefresh.Of(window));
        }

        private void ApplyWindowMode(WindowMode mode)
        {
            // Loading the saved settings asks for the mode the window already opened in.
            if (mode == appliedWindowMode) return;
            appliedWindowMode = mode;
            lock (graphicsLock)
            {
                switch (mode)
                {
                    case WindowMode.Windowed:
                        int screen = ScreenRefresh.ScreenOf(window.SdlWindowHandle);
                        window.WindowState = WindowState.Normal;
                        DesktopWindow.Unmaximize(window.SdlWindowHandle);
                        DesktopWindow.PlaceWindowed(window.SdlWindowHandle, screen);
                        break;
                    case WindowMode.Fullscreen:
                        // Restored first, so that leaving fullscreen does not give a maximized window back.
                        DesktopWindow.Unmaximize(window.SdlWindowHandle);
                        // Borderless fullscreen (SDL_WINDOW_FULLSCREEN_DESKTOP) prevents D3D11 exclusive mode loss / black screens
                        window.WindowState = WindowState.BorderlessFullScreen;
                        break;
                }

                if (window.Width > 0 && window.Height > 0)
                {
                    graphicsDevice.ResizeMainWindow((uint)window.Width, (uint)window.Height);
                    renderer.Resize(window.Width, window.Height);
                }

                notificationOverlay?.Post(Texts.Messages.WindowModeTitle(),
                    Texts.Messages.WindowModeChanged(mode == WindowMode.Fullscreen ? "fullscreen" : "windowed"));
            }
            // The new mode may show the window on another screen or at another rate.
            screenReadTicks = 0;
        }

        private void EnqueueSnapshot(InputSnapshot snapshot)
        {
            double nowMs = Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

            for (int i = 0; i < snapshot.KeyEvents.Count; i++)
            {
                var ke = snapshot.KeyEvents[i];
                inputQueue.EnqueueKey(ke.Key, ke.Down, ke.Modifiers, nowMs, ke.Repeat);
            }

            // The window reports one pointer position per pump, so an event is stamped with the position of its own pump, never
            // a later one. A move comes before that pump's button events: a press lands where the pointer has just arrived.
            // Visual snapshots stage their own pointer, so a real pointer over the window does not wash a control in a shot.
            if (snapshotDirectory == null && snapshot.MousePosition != lastQueuedPointer)
            {
                lastQueuedPointer = snapshot.MousePosition;
                inputQueue.EnqueueMove(snapshot.MousePosition, nowMs);
            }

            for (int i = 0; i < snapshot.MouseEvents.Count; i++)
            {
                var me = snapshot.MouseEvents[i];
                inputQueue.EnqueueMouse(me.MouseButton, me.Down, snapshot.MousePosition, nowMs, WindowModifiers.Current());
            }

            if (snapshot.WheelDelta != 0)
            {
                // The snapshot gives key events their modifiers but not the wheel, so Alt+wheel reads them from the window system.
                inputQueue.EnqueueScroll(snapshot.WheelDelta, snapshot.MousePosition, nowMs, WindowModifiers.Current());
            }

            var characters = snapshot.KeyCharPresses;
            if (characters.Count > 0)
            {
                var pumpKeys = new List<TimestampedKeyEvent>(snapshot.KeyEvents.Count);
                for (int i = 0; i < snapshot.KeyEvents.Count; i++)
                {
                    var ke = snapshot.KeyEvents[i];
                    pumpKeys.Add(new TimestampedKeyEvent(ke.Key, ke.Down, ke.Modifiers, nowMs, ke.Repeat));
                }
                bool[] repeats = TextRepeat.Of(pumpKeys, characters.Count);
                for (int i = 0; i < characters.Count; i++) inputQueue.EnqueueText(characters[i], nowMs, repeats[i]);
            }
        }

        // The offsets the play is judged and drawn with, set before each tick's input.
        private void ApplyPlayOffsets()
        {
            bool offsetsApply = !autoplay.IsEnabled;
            double rate = activeReplayPlayer?.PlaybackRate ?? masterClock.Rate;
            bool useFrozenOffsets = playOffsetsLocked && currentScreen == ScreenState.Gameplay;
            int audioOffsetMs = useFrozenOffsets ? playAudioOffsetMs : skinManager.AudioOffset.Value;
            int releaseOffsetMs = useFrozenOffsets ? playReleaseOffsetMs : skinManager.ReleaseOffsetMs.Value;
            playfield.JudgementOffsetMs = offsetsApply ? InputTiming.JudgementOffset(audioOffsetMs, rate) : 0.0;
            playfield.ReleaseOffsetMs = offsetsApply ? releaseOffsetMs * rate : 0.0;
            playfield.RenderOffsetMs = offsetsApply ? InputTiming.RenderOffset(audioOffsetMs, skinManager.VisualOffset.Value, rate) : 0.0;
            playfield.PlaybackRate = rate;
            releaseJudgementOffsetMs = offsetsApply ? InputTiming.ReleaseJudgementOffset(audioOffsetMs, releaseOffsetMs, rate) : 0.0;
        }

        // Lets go of what was held or pointed at when the window lost the focus or the pointer, whose release it never reports.
        private void TakeLostInput(double frameStampMs)
        {
            bool focusLost = Interlocked.Exchange(ref focusLostPending, 0) == 1;
            if (focusLost)
            {
                // A button released outside the window is never reported, so a press held on a list would wait for ever.
                songSelectScreen.CancelPointer();
                settingsScreen.CancelPointer();
                settingsSidebar.CancelPointer();
                skinEditor.CancelPointer();
                musicScreen.CancelPointer();
                getMapsScreen?.CancelPointer();
                profileScreen.CancelPointer();
                rulesetEditor?.CancelPointer();
                ReleaseKeysOnFocusLoss();
                // The key-up of a held Esc or ` never arrives either, and its meter would stay full of a key no longer held.
                playHolds.ReleaseAll(HoldClockMs(frameStampMs));
                releaseAfterHeldInput = true;
            }

            // A pointer that leaves the window over the volume card sends no move off it, so the card would never hide.
            if (Interlocked.Exchange(ref pointerLeftPending, 0) == 1 || focusLost)
            {
                volumeControl.PointerMoved(false, null, (long)frameStampMs);
                // The same holds for the undo toast: its timer would stay held by a pointer that is gone.
                notificationOverlay.ActionPointerMoved(false, false);
                notificationOverlay.NoticePointerMoved(false, false, false);
                // Nor does a screen hear that the pointer has left, so whatever it was over would stay lit.
                songSelectScreen.ClearHover();
                settingsScreen.ClearHover();
                settingsSidebar.ClearHover();
                modSelect.ClearHover();
                skinEditor.ClearHover();
                musicScreen.ClearHover();
                getMapsScreen?.ClearHover();
                profileScreen.ClearHover();
                rulesetManager?.ClearHover();
                rulesetCompare?.ClearHover();
                rulesetEditor?.ClearHover();
                resultsControls.ClearHover();
                pauseMenu.ClearHover();
            }
        }

        // A window that loses focus never reports the keys coming up, so a play lets them all go.
        private void ReleaseKeysOnFocusLoss()
        {
            if (IsWatchingReplay) return;

            double rawChartMs = masterClock.CurrentTime;
            if (activeGameMode is VsrgGameMode vsrgMode)
            {
                vsrgMode.HandleReleaseAll(
                    InputTiming.MillisecondsToTicks(rawChartMs),
                    rawChartMs - vsrgMode.VsrgPlayfield.JudgementOffsetMs,
                    rawChartMs - releaseJudgementOffsetMs);
            }
            else
            {
                var (rawTicks, judgedMs, releasedMs) = TypingInputTimes(rawChartMs);
                playfield.ReleaseAllKeys(judgedMs, releasedMs);
                if (currentScreen == ScreenState.Gameplay && replayRecorder.IsRecording)
                    replayRecorder.RecordReleaseAll(rawTicks);
            }
        }

        // The tick a live typing input is recorded at and the times it is judged at. A recorded play is judged in whole ticks at
        // the tick the replay stores, which is never before the input stored ahead of it, so the saved file judges every input
        // as the play did. A play without a recording is judged at the input's own time.
        private (long RawTicks, double JudgedMs, double ReleasedMs) TypingInputTimes(double rawChartMs, bool typed = false)
        {
            long rawTicks = InputTiming.MillisecondsToTicks(rawChartMs);
            if (!replayRecorder.IsRecording)
                return (rawTicks, JudgedEventTime(rawChartMs), ReleasedEventTime(rawChartMs));

            long stored = typed ? replayRecorder.JudgedTypingTicks(rawTicks) : replayRecorder.JudgedEventTicks(rawTicks);
            int permille = scoreProcessor.RatePermille;
            long judged = stored - InputTiming.PressOffsetTicks(playAudioOffsetMs, permille);
            long released = stored - InputTiming.ReleaseOffsetTotalTicks(playAudioOffsetMs, playReleaseOffsetMs, permille);
            return (rawTicks, InputTiming.TicksToMilliseconds(judged), InputTiming.TicksToMilliseconds(released));
        }

        private void UpdateStep(double elapsedMs)
        {
            // Closing takes a while before this thread stops. The play stands still meanwhile, so that no note passes that
            // nobody can press any more.
            if (!isRunning) return;

            // Clock first, then input, then the miss check: a press stamped before a note's deadline
            // must be judged before the same frame's miss check passes that deadline.
            uiClock.ProcessFrame();
            leadIn?.Update();
            masterClock.ProcessFrame();
            double frameStampMs = Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

            ApplyPlayOffsets();

            updateWatch?.Step("library");
            // Before there are songs there is nothing to disturb.
            if ((ListFollows || (!libraryApplied && loadedBeatmaps.Count == 0))
                && preparingAgain is not { IsCompleted: false }
                && Interlocked.Exchange(ref pendingLibrary, null) is { } library)
                ShowLibrary(library);
            if (libraryTask?.Exception is { } fault) EndFailedReading(fault.GetBaseException());
            updateWatch?.Step("dropped files");
            UpdateOsuLazer();
            UpdateDroppedFiles();
            TakePendingReplayLoad();
            AnswerCloseRequest();
            UpdateMapDownloads();

            updateWatch?.Step("input");
            if (Interlocked.Exchange(ref maximizedPending, 0) == 1) skinManager.WindowMode.Value = WindowMode.Fullscreen;
            TakeSavedBatches(frameStampMs);
            TakeLaneLayouts();
            RelistIfDue();
            RefreshHeaderWords();
            TakeLostInput(frameStampMs);
            ProcessQueuedInput(frameStampMs);
            UpdateSpeedChangeDebounce(frameStampMs);
            // The moves of a colour picker drag that the window reported since the last update change their colour once.
            settingsScreen.ApplyPendingColour();
            settingsSidebar.ApplyPendingColour();
            if (settingsSidebarOpen) settingsSidebar.FollowActiveMode();
            skinEditor.ApplyPendingColour();
            rulesetEditor.ApplyPendingColour();
            updateWatch?.Step("screen");
            Update();
            updateWatch?.Step("music and preview");
            // The music first: a fade-out that has finished disposes its track before a new selection can unpack audio.
            UpdateSongMusic(frameStampMs);
            UpdatePreview(frameStampMs);
            UpdatePendingStart();
            UpdateChartSounds();
            UpdateMusic(frameStampMs);
            UpdateGetMaps();
            AdvanceVisualSnapshots(frameStampMs);
        }

        /// <summary>
        /// Runs the visual snapshots one step at a time: each step changes the screen, waits for it to settle,
        /// asks for a screenshot, and waits until the draw thread has saved it before the next step.
        /// </summary>
        private void AdvanceVisualSnapshots(double nowMs)
        {
            if (snapshotDirectory == null || libraryLoading) return;
            if (snapshotStep < 0)
            {
                BuildVisualSnapshotSteps();
                snapshotStep = 0;
                snapshotStepStart = nowMs;
                snapshotSteps[0].Enter();
                return;
            }
            if (snapshotStep >= snapshotSteps.Count) return;
            if (AdvanceFastScroll(nowMs) || AdvanceSearchRun(nowMs) || AdvanceDenseRun(nowMs)) return;

            // The screen must not change until the draw thread has drawn and saved the requested shot.
            if (awaitedScreenshots >= 0)
            {
                if (Volatile.Read(ref screenshotsTaken) <= awaitedScreenshots) return;
                awaitedScreenshots = -1;
                switch (verifyStage)
                {
                    case VerifyStage.SettledRequested:
                        settledFrame = Volatile.Read(ref lastCapture);
                        verifyStage = VerifyStage.WaitingForFixedWait;
                        return;
                    case VerifyStage.FixedRequested:
                        CompareWithSettledShot(snapshotSteps[snapshotStep].Shot!);
                        verifyStage = VerifyStage.None;
                        break;
                }
                NextSnapshotStep(nowMs);
                return;
            }

            var (shot, waitMs, _) = snapshotSteps[snapshotStep];
            if (verifyStage == VerifyStage.WaitingForFixedWait)
            {
                if (nowMs - snapshotStepStart < waitMs) return;
                verifyStage = VerifyStage.FixedRequested;
                awaitedScreenshots = Volatile.Read(ref screenshotsTaken);
                Interlocked.Exchange(ref pendingFrameCapture, 1);
                return;
            }
            bool settling = shot != null && settleSteps.Contains(snapshotStep);
            if (settling)
            {
                var verdict = settle.Check(nowMs);
                if (verdict == SettleVerdict.Waiting) return;
                ReportSettle(shot!, verdict, nowMs - snapshotStepStart);
                if (settleVerify) verifyStage = VerifyStage.SettledRequested;
            }
            else if (nowMs - snapshotStepStart < waitMs)
            {
                return;
            }
            if (shot != null)
            {
                // A readability report for review, like a CI check: the smallest text on each kit screen.
                float smallest = skinGallery?.IsOpen == true ? skinGallery.SmallestTextSize
                    : rulesetEditor.IsOpen ? rulesetEditor.SmallestTextSize
                    : rulesetCompare.IsOpen ? rulesetCompare.SmallestTextSize
                    : rulesetManager.IsOpen ? rulesetManager.SmallestTextSize
                    : IsProfileOpen ? profileScreen.SmallestTextSize
                    : musicScreen.IsOpen ? musicScreen.SmallestTextSize
                    : IsGetMapsOpen ? getMapsScreen!.SmallestTextSize
                    : modSelect.IsOpen ? modSelect.SmallestTextSize
                    : settingsSidebarOpen && !settingsOpen ? settingsSidebar.SmallestTextSize
                    : settingsOpen && skinEditorOpen ? skinEditor.SmallestTextSize
                    : settingsOpen ? settingsScreen.SmallestTextSize
                    : currentScreen == ScreenState.SongSelect ? songSelectScreen.SmallestTextSize
                    : float.MaxValue;
                if (captureToasts) smallest = Math.Min(smallest, notificationOverlay.SmallestTextSize);
                if (smallest < UiPainter.MinimumReadableTextSize)
                    Console.WriteLine($"[WARN] ERR_UI_TEXT_TOO_SMALL: {shot}: smallest text {smallest:0.#} px, keep {UiPainter.MinimumReadableTextSize:0} px or more on the 1080p canvas");
                awaitedScreenshots = Volatile.Read(ref screenshotsTaken);
                RequestScreenshot(Path.Combine(snapshotDirectory, shot + ".png"));
                return;
            }
            NextSnapshotStep(nowMs);
        }

        /// <summary>Logs how a settled step ended; a step that ran into its limit while busy is a warning and is shot anyway.</summary>
        private void ReportSettle(string shot, SettleVerdict verdict, double elapsedMs)
        {
            if (verdict == SettleVerdict.TimedOut)
            {
                timedOutShots++;
                // Nothing busy in the last frame means too few frames were drawn to call the screen idle.
                string busy = settle.LastBusy == BusySource.None ? $"no source busy, {settle.FramesCounted} frames drawn" : BusyTracker.Describe(settle.LastBusy);
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[WARN] ERR_SNAPSHOT_NOT_SETTLED: {shot}: not settled after {elapsedMs:0} ms ({busy})"));
                return;
            }
            settledShots++;
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[INFO] settled: {shot}: {elapsedMs:0} ms, {settle.FramesCounted} frames"));
        }

        /// <summary>
        /// Compares the shot taken at the fixed wait (the last capture) with the settled one taken before it. A difference is kept as
        /// a PNG under the run's settle-verify folder for review.
        /// </summary>
        private void CompareWithSettledShot(string shot)
        {
            if (settledFrame is not { } settled || Volatile.Read(ref lastCapture) is not { } later || settled.Width != later.Width || settled.Height != later.Height)
            {
                mismatchedShots++;
                Console.WriteLine($"[WARN] ERR_SNAPSHOT_SETTLE_MISMATCH: {shot}: the two captures could not be compared");
                return;
            }
            int differing = ScreenshotDiff.CountDifferent(settled.Pixels, later.Pixels, settled.Width, settled.Height);
            if (differing == 0) return;
            mismatchedShots++;
            Console.WriteLine($"[WARN] ERR_SNAPSHOT_SETTLE_MISMATCH: {shot}: {differing} pixels differ");
            string path = Path.Combine(snapshotDirectory!, "settle-verify", shot + ".png");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                PngFile.Write(path, later.Pixels, later.Width, later.Height);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[WARN] ERR_SNAPSHOT_SETTLE_MISMATCH_UNSAVED: {path}: {ex.Message}");
            }
        }

        private void LogSettleSummary()
        {
            if (settleSteps.Count == 0) return;
            string verified = settleVerify ? $", {mismatchedShots} differ from their fixed-wait shot" : "";
            Console.WriteLine($"[INFO] settle summary: {settledShots} settled, {timedOutShots} ran into their limit while busy{verified}");
        }

        /// <summary>
        /// Starts the fast-scroll run: art loads as in play (in the background, within a frame budget) instead of inside the
        /// frame as the other snapshots do, so the run measures what a player sees.
        /// </summary>
        private void StartFastScroll()
        {
            if (chartList.Items.Count == 0) return;
            var start = chartList.Items[Math.Min(FastScrollStartRow, chartList.Items.Count - 1)];
            chartList.Select(start.Set, start.Difficulty);
            songSelectScreen.SynchronousArt = false;
            perfRunUncapped = true;
            fastScrollRowsLeft = FastScrollRows;
            // The step before this one switched the interface mode, and the first frames after a switch lay the whole screen
            // out again; the run starts after they have passed, so it measures scrolling.
            fastScrollNextRowMs = NowMs() + FastScrollWarmUpMs;
        }

        /// <summary>
        /// Starts the search run: art and text load as in play, and the queries are applied one after another through the search
        /// path a typing player uses, starting after the warm-up the fast-scroll run also waits out.
        /// </summary>
        private void StartSearchRun()
        {
            if (chartList.Items.Count == 0) return;
            // The searches replace the list and its selection; the steps after this one expect the song they had.
            searchRunSavedSet = chartList.SelectedSet;
            searchRunSavedDifficulty = chartList.SelectedDifficulty;
            songSelectScreen.SynchronousArt = false;
            perfRunUncapped = true;
            searchRunNext = 0;
            searchRunNextMs = NowMs() + FastScrollWarmUpMs;
        }

        /// <summary>
        /// Applies the next query of the search run when it is due; after the last one it waits out one more pause, then logs the
        /// frame statistics of the run and the longest frame after each query. Returns whether a run is active.
        /// </summary>
        private bool AdvanceSearchRun(double nowMs)
        {
            if (searchRunNext < 0) return false;
            if (nowMs < searchRunNextMs) return true;

            if (searchRunNext == 0)
            {
                lock (frameProbeSync)
                {
                    frameProbe = new List<double>(SearchRunQueries.Length * 400);
                    searchRunFrameMarks.Clear();
                }
                perfRunGcPause = GC.GetTotalPauseDuration();
                perfRunFullCollections = GC.CollectionCount(2);
            }

            if (searchRunNext < SearchRunQueries.Length)
            {
                lock (frameProbeSync) searchRunFrameMarks.Add(frameProbe?.Count ?? 0);
                searchQuery = SearchRunQueries[searchRunNext++];
                SearchChanged(immediately: true);
                searchRunNextMs = nowMs + SearchRunQueryMs;
                return true;
            }

            // The last query's list is applied by the update thread a little after the search ran; the run ends once it is in, or after a wait.
            if (searchMatches < 0 && nowMs < searchRunNextMs + SearchRunResultWaitMs) return true;

            List<double> frames;
            List<int> marks;
            lock (frameProbeSync)
            {
                frames = frameProbe ?? new List<double>();
                frameProbe = null;
                marks = new List<int>(searchRunFrameMarks);
            }
            searchRunNext = -1;
            songSelectScreen.SynchronousArt = true;
            perfRunUncapped = false;
            if (searchRunSavedSet != null && searchRunSavedDifficulty != null) chartList.Select(searchRunSavedSet, searchRunSavedDifficulty);
            searchRunSavedSet = null;
            searchRunSavedDifficulty = null;
            if (perfWarmingUp)
            {
                snapshotStepStart = nowMs;
                return false;
            }

            var summary = FrameTimeStatistics.Summarize(frames, FrameTimeStatistics.TargetBudgetMs);
            double gcPauseMs = (GC.GetTotalPauseDuration() - perfRunGcPause).TotalMilliseconds;
            int fullCollections = GC.CollectionCount(2) - perfRunFullCollections;
            int stalls = frames.Count(ms => ms > 2 * FrameTimeStatistics.TargetBudgetMs);
            // The frames from one query to the next belong to the first of the two: the pause after a query is when its page of rows
            // is cut, drawn and uploaded, so the longest frame in it is what that search cost the player.
            var longest = new List<string>();
            var perQuery = new List<object>();
            for (int i = 0; i < marks.Count; i++)
            {
                int end = i + 1 < marks.Count ? marks[i + 1] : frames.Count;
                double worst = 0.0;
                for (int f = marks[i]; f < end && f < frames.Count; f++) worst = Math.Max(worst, frames[f]);
                longest.Add(string.Create(CultureInfo.InvariantCulture, $"\"{SearchRunQueries[i]}\"={worst:0.0}"));
                perQuery.Add(new Dictionary<string, object> { ["query"] = SearchRunQueries[i], ["longestFrameMs"] = Math.Round(worst, 3) });
            }
            perfRunResults.Add(new PerfRunResult("game-song-select-search", summary, FrameTimeStatistics.TargetBudgetMs, stalls, gcPauseMs, fullCollections,
                new Dictionary<string, object> { ["queryIntervalMs"] = SearchRunQueryMs, ["longestFrameAfterEachQuery"] = perQuery }));
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[INFO] game-song-select-search: {SearchRunQueries.Length} searches, one every {SearchRunQueryMs:0} ms, uncapped: {summary.Describe(FrameTimeStatistics.TargetBudgetMs)} over {2 * FrameTimeStatistics.TargetBudgetMs:0.0} ms={stalls} gc pause={gcPauseMs:0} ms gen2={fullCollections} longest frame ms after each search: {string.Join(" ", longest)}"));
            snapshotStepStart = nowMs;
            return false;
        }

        /// <summary>Moves the selection one row per <see cref="FastScrollRowMs"/> while a fast-scroll run is active, then logs its frame statistics.</summary>
        private bool AdvanceFastScroll(double nowMs)
        {
            if (fastScrollRowsLeft <= 0) return false;
            if (nowMs < fastScrollNextRowMs) return true;

            if (fastScrollRowsLeft == FastScrollRows)
            {
                lock (frameProbeSync) frameProbe = new List<double>(FastScrollRows * 4);
                perfRunGcPause = GC.GetTotalPauseDuration();
                perfRunFullCollections = GC.CollectionCount(2);
            }

            // A row that took longer than its slot delays the next one instead of queueing a burst behind it.
            chartList.SelectNext();
            fastScrollNextRowMs = nowMs + FastScrollRowMs;
            if (--fastScrollRowsLeft > 0) return true;

            List<double> frames;
            lock (frameProbeSync)
            {
                frames = frameProbe ?? new List<double>();
                frameProbe = null;
            }
            songSelectScreen.SynchronousArt = true;
            perfRunUncapped = false;
            if (perfWarmingUp)
            {
                snapshotStepStart = nowMs;
                return false;
            }
            var summary = FrameTimeStatistics.Summarize(frames, FrameTimeStatistics.TargetBudgetMs);
            // Garbage collection pauses every thread, and frames over twice the budget tell a few long stalls from
            // many slight overruns: the two call for different fixes.
            double gcPauseMs = (GC.GetTotalPauseDuration() - perfRunGcPause).TotalMilliseconds;
            int fullCollections = GC.CollectionCount(2) - perfRunFullCollections;
            int stalls = frames.Count(ms => ms > 2 * FrameTimeStatistics.TargetBudgetMs);
            perfRunResults.Add(new PerfRunResult("game-song-select-fast-scroll", summary, FrameTimeStatistics.TargetBudgetMs, stalls, gcPauseMs, fullCollections,
                new Dictionary<string, object> { ["rows"] = FastScrollRows, ["rowIntervalMs"] = FastScrollRowMs }));
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[INFO] game-song-select-fast-scroll: {FastScrollRows} rows, one every {FastScrollRowMs:0} ms, uncapped: {summary.Describe(FrameTimeStatistics.TargetBudgetMs)} over {2 * FrameTimeStatistics.TargetBudgetMs:0.0} ms={stalls} gc pause={gcPauseMs:0} ms gen2={fullCollections}"));
            // The step's wait counts from here, so the shot is taken after the art has settled.
            snapshotStepStart = nowMs;
            return false;
        }

        // The gameplay performance snapshot autoplays the densest loaded chart without a frame cap and records every frame drawn in
        // a window that opens at the first note, with the text rasterised in it: the score, the combo and the pressed keys change
        // most often on a dense chart, and no text may be rasterised inside a frame of play.
        private const double DenseRunWindowMs = 8000.0;
        // The untimed pass before the measured one (see BuildPerfRunSteps) plays this long from the first note.
        private const double DenseRunWarmUpWindowMs = 3000.0;
        // True while a perf run's untimed warm-up pass runs: the same scroll, the same queries, or the first DenseRunWarmUpWindowMs of the dense chart, with nothing recorded.
        private bool perfWarmingUp;
        // A chart's notes must outlast the window, or the results screen would end the run.
        private const double DenseRunMinSpanMs = DenseRunWindowMs + 500.0;
        private const double DenseRunStallMs = 33.0;
        private const double DenseRunStartGraceMs = 10000.0;
        private BeatmapDifficulty? denseRunDifficulty;
        private string denseRunName = "";
        private double denseRunNotesPerSecond;
        private double denseRunFirstNoteMs;
        private double denseRunGiveUpMs;
        private double denseRunWindowStartMs = double.NaN;
        private long denseRunRasterisations;

        /// <summary>
        /// Starts the densest chart of the library (most notes per second between its first and last note, among charts that last
        /// longer than the window) on autoplay and lifts the frame cap; <see cref="AdvanceDenseRun"/> measures it.
        /// </summary>
        private void StartDenseRun()
        {
            var dense = FindDenseChart();
            if (dense == null) return;
            var (bestSet, best, bestRate, bestFirstMs) = dense.Value;

            CloseSettings();
            if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
            StartGameplay(bestSet, best);
            denseRunName = $"{bestSet.Meta.SongName} [{best.Name}]";
            denseRunNotesPerSecond = bestRate;
            denseRunFirstNoteMs = bestFirstMs;
            denseRunGiveUpMs = NowMs() + skinManager.InitialDelayMs.Value + bestFirstMs + DenseRunStartGraceMs;
            denseRunWindowStartMs = double.NaN;
            denseRunDifficulty = best;
            perfRunUncapped = true;
        }

        /// <summary>
        /// The densest chart of the library (most notes per second between its first and last note, among charts that last longer than
        /// the measured window) and its first note's time; null, with a warning, when no chart lasts that long.
        /// </summary>
        private (BeatmapSet Set, BeatmapDifficulty Difficulty, double NotesPerSecond, double FirstNoteMs)? FindDenseChart()
        {
            BeatmapSet? bestSet = null;
            BeatmapDifficulty? best = null;
            double bestRate = 0.0, bestFirstMs = 0.0;
            foreach (var set in loadedBeatmaps)
            {
                foreach (var diff in set.Difficulties)
                {
                    // A detached read keeps no chart's notes on the library: the steps after this one, the song select runs
                    // among them, must find it as a player's session has it, with notes read only when a chart is selected.
                    var full = RtmParser.ReadDetached(diff);
                    if (full == null || full.Notes.Count == 0) continue;
                    double first = double.MaxValue, last = double.MinValue;
                    foreach (var note in full.Notes)
                    {
                        first = Math.Min(first, note.StartTime.TotalMilliseconds);
                        last = Math.Max(last, note.StartTime.TotalMilliseconds);
                    }
                    if (last - first < DenseRunMinSpanMs) continue;
                    double rate = full.Notes.Count * 1000.0 / (last - first);
                    if (rate <= bestRate) continue;
                    (bestSet, best, bestRate, bestFirstMs) = (set, diff, rate, first);
                }
            }
            if (bestSet == null || best == null)
            {
                Console.WriteLine("[WARN] ERR_SNAPSHOT_DENSE_RUN_NO_CHART: no loaded chart lasts longer than the measured window");
                return null;
            }
            return (bestSet, best, bestRate, bestFirstMs);
        }

        /// <summary>
        /// Opens the window at the first note, closes it <see cref="DenseRunWindowMs"/> later and logs the frame statistics and the
        /// text rasterised meanwhile. Returns whether a run is active.
        /// </summary>
        private bool AdvanceDenseRun(double nowMs)
        {
            if (denseRunDifficulty == null) return false;

            if (double.IsNaN(denseRunWindowStartMs))
            {
                if (Volatile.Read(ref gameplayTimeMs) >= denseRunFirstNoteMs)
                {
                    lock (frameProbeSync) frameProbe = new List<double>(8192);
                    perfRunGcPause = GC.GetTotalPauseDuration();
                    perfRunFullCollections = GC.CollectionCount(2);
                    denseRunRasterisations = renderer.FontAtlas.Rasterisations;
                    denseRunWindowStartMs = nowMs;
                    return true;
                }
                if (nowMs < denseRunGiveUpMs && currentScreen == ScreenState.Gameplay) return true;

                Console.WriteLine("[WARN] ERR_SNAPSHOT_DENSE_RUN_NOT_STARTED: the first note was not reached");
                denseRunDifficulty = null;
                perfRunUncapped = false;
                snapshotStepStart = nowMs;
                return false;
            }

            double windowMs = perfWarmingUp ? DenseRunWarmUpWindowMs : DenseRunWindowMs;
            if (nowMs - denseRunWindowStartMs < windowMs && currentScreen == ScreenState.Gameplay) return true;

            List<double> frames;
            lock (frameProbeSync)
            {
                frames = frameProbe ?? new List<double>();
                frameProbe = null;
            }
            long rasterised = renderer.FontAtlas.Rasterisations - denseRunRasterisations;
            double windowS = (nowMs - denseRunWindowStartMs) / 1000.0;
            denseRunDifficulty = null;
            perfRunUncapped = false;
            if (perfWarmingUp)
            {
                snapshotStepStart = nowMs;
                return false;
            }

            var summary = FrameTimeStatistics.Summarize(frames, FrameTimeStatistics.TargetBudgetMs);
            double gcPauseMs = (GC.GetTotalPauseDuration() - perfRunGcPause).TotalMilliseconds;
            int fullCollections = GC.CollectionCount(2) - perfRunFullCollections;
            int overTwo = frames.Count(ms => ms > 2 * FrameTimeStatistics.TargetBudgetMs);
            int overStall = frames.Count(ms => ms > DenseRunStallMs);
            perfRunResults.Add(new PerfRunResult("gameplay-dense", summary, FrameTimeStatistics.TargetBudgetMs, overTwo, gcPauseMs, fullCollections,
                new Dictionary<string, object>
                {
                    ["chart"] = denseRunName,
                    ["notesPerSecond"] = Math.Round(denseRunNotesPerSecond, 3),
                    ["windowSeconds"] = Math.Round(windowS, 3),
                    ["stallMs"] = DenseRunStallMs,
                    ["overStall"] = overStall,
                    ["textRasterisations"] = rasterised,
                    ["textRasterisationsPerSecond"] = Math.Round(rasterised / windowS, 3)
                }));
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[INFO] gameplay-dense: \"{denseRunName}\" {denseRunNotesPerSecond:0.0} notes/s, autoplay, uncapped, {windowS:0.0} s from the first note: {summary.Describe(FrameTimeStatistics.TargetBudgetMs)} over {2 * FrameTimeStatistics.TargetBudgetMs:0.0} ms={overTwo} over {DenseRunStallMs:0} ms={overStall} gc pause={gcPauseMs:0} ms gen2={fullCollections} text rasterisations={rasterised} ({rasterised / windowS:0.0}/s)"));
            // The step's wait counts from here, so the shot follows the window while the chart still plays (DenseRunMinSpanMs).
            snapshotStepStart = nowMs;
            return false;
        }

        private void NextSnapshotStep(double nowMs)
        {
            snapshotStep++;
            snapshotStepStart = nowMs;
            if (snapshotStep >= snapshotSteps.Count) return;
            var (_, waitMs, enter) = snapshotSteps[snapshotStep];
            enter();
            // Frames count from after the enter action; the step's wait, counted from before it, is the limit.
            if (settleSteps.Contains(snapshotStep)) settle.Start(snapshotStepStart, waitMs);
        }

        /// <summary>
        /// The steps of <c>--perf-runs</c>: the fast-scroll, search and dense-chart runs one after another from song select, then the
        /// statistics as JSON in the output folder. Each run first does an untimed warm-up pass of the same work, because a run starts
        /// with empty caches (a fresh data folder) and the first pass through code and art pays for them; the numbers are warm.
        /// The run methods log their own lines and record their results.
        /// </summary>
        private void BuildPerfRunSteps()
        {
            bool autoplayWasOn = modManager.IsModActive("autoplay");
            void BackToSongSelect()
            {
                if (currentScreen is ScreenState.Gameplay or ScreenState.Results) ReturnToSongSelect();
                if (modManager.IsModActive("autoplay") != autoplayWasOn) modManager.ToggleMod("autoplay");
            }
            // A pass is one step whose wait is the settle after its run ends (see AdvanceFastScroll), before the next one changes the screen.
            void Pass(bool warmUp, double settleMs, Action start) =>
                snapshotSteps.Add((null, settleMs, () =>
                {
                    perfWarmingUp = warmUp;
                    start();
                }));

            snapshotSteps.Add((null, 1000, () =>
            {
                if (chartList.Items.Count == 0)
                    Console.WriteLine("[WARN] ERR_SNAPSHOT_PERF_NO_CHARTS: the library has no charts, so the runs measure nothing");
            }));
            Pass(warmUp: true, 2000, StartFastScroll);
            Pass(warmUp: false, 2000, StartFastScroll);
            Pass(warmUp: true, 2000, StartSearchRun);
            Pass(warmUp: false, 2000, StartSearchRun);
            Pass(warmUp: true, 300, StartDenseRun);
            snapshotSteps.Add((null, 500, BackToSongSelect));
            Pass(warmUp: false, 300, StartDenseRun);
            snapshotSteps.Add((null, 0, () =>
            {
                perfWarmingUp = false;
                BackToSongSelect();
            }));
            snapshotSteps.Add((null, 0, () =>
            {
                try
                {
                    string path = PerfRunReport.Write(snapshotDirectory!, perfRunResults);
                    Console.WriteLine($"[INFO] perf runs: {perfRunResults.Count} runs written to {path}");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Console.WriteLine($"[ERROR] ERR_SNAPSHOT_PERF_WRITE_FAILED: {snapshotDirectory}: {ex.Message}");
                }
            }));
            snapshotSteps.Add((null, 300, () => isRunning = false));
        }

        /// <summary>
        /// The screens the visual snapshots cover: every screen of the shipped UI skin, through the skin
        /// gallery, in light and then dark mode, with the accent taken from the song.
        /// </summary>
        private void BuildVisualSnapshotSteps()
        {
            var gallery = skinGallery;
            if (gallery == null)
            {
                snapshotSteps.Add((null, 0, () => isRunning = false));
                return;
            }
            if (perfRunsOnly)
            {
                BuildPerfRunSteps();
                return;
            }

            // File names keep letters and digits only, so they are valid on every system (screen names can hold ":").
            static string Slug(string name) => System.Text.RegularExpressions.Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
            int number = 1;
            // A filtered-out shot still runs its step, so later steps start from the same state and keep their numbers.
            void Shot(string name, double waitMs, Action enter, bool settles = false)
            {
                string shot = $"{number++:00}-{name}";
                bool wanted = snapshotFilter == null || shot.Contains(snapshotFilter, StringComparison.OrdinalIgnoreCase);
                if (wanted && settles) settleSteps.Add(snapshotSteps.Count);
                snapshotSteps.Add((wanted ? shot : null, wanted ? waitMs : 0, enter));
            }
            // A shot of a screen that stands still: taken once the screen is idle, with the wait as its upper limit. Shots of motion
            // or of a timed moment (gameplay, results, toasts, the volume card, hold meters, typing, a glide) use Shot and wait out their time.
            void StillShot(string name, double waitMs, Action enter) => Shot(name, waitMs, enter, settles: true);

            // The first draw loads the gallery's charts and art, so the first shot waits longer.
            snapshotSteps.Add((null, 0, () =>
            {
                gallery.Accent = AccentSource.Song;
                gallery.IsOpen = true;
            }));
            foreach (var mode in new[] { ThemeMode.Light, ThemeMode.Dark })
            {
                string m = mode.ToString().ToLowerInvariant();
                // Waits cover the accent's cooldown and blend after a song change.
                StillShot($"{m}-song-select", number == 1 ? 3000 : 1500, () =>
                {
                    gallery.Mode = mode;
                    gallery.Screen = 0;
                    gallery.Chart = gallery.FirstChartOfSet(0);
                });
                StillShot($"{m}-song-select-another-song", 1500, () => gallery.Chart = gallery.FirstChartOfSet(1));
                for (int screen = 1; screen < SkinGallery.FirstSettingsScreen; screen++)
                {
                    int target = screen;
                    StillShot($"{m}-{Slug(SkinGallery.Screens[screen])}", 1200, () =>
                    {
                        gallery.Screen = target;
                        gallery.Chart = gallery.FirstChartOfSet(2);
                    });
                }
            }

            // The settings screen mocks: light mode in every state, dark mode for the first. Each step sets the skin, mode and
            // accent itself, so the shots do not depend on the steps before them.
            // The charts load on the gallery's first draw, and the steps below pick a chart by set, so a run that filtered out
            // every earlier shot waits for them here, then lets the accent blend to the chosen chart's colour. An unfiltered run has
            // shown the gallery's screens above, so nothing is left to load.
            snapshotSteps.Add((null, snapshotFilter == null ? 0 : 2500, () => { }));
            snapshotSteps.Add((null, 2000, () => gallery.Chart = gallery.FirstChartOfSet(2)));
            foreach (var (settingsScreen, mode) in new[]
            {
                (0, ThemeMode.Light), (0, ThemeMode.Dark), (1, ThemeMode.Light), (2, ThemeMode.Light), (3, ThemeMode.Light),
                (4, ThemeMode.Light), (5, ThemeMode.Light), (6, ThemeMode.Light)
            })
            {
                int target = SkinGallery.FirstSettingsScreen + settingsScreen;
                string m = mode.ToString().ToLowerInvariant();
                StillShot($"{m}-{Slug(SkinGallery.Screens[target])}", 1500, () =>
                {
                    gallery.SkinName = UiSkinLoader.DefaultName;
                    gallery.Mode = mode;
                    gallery.Accent = AccentSource.Song;
                    gallery.Screen = target;
                    gallery.Chart = gallery.FirstChartOfSet(2);
                });
            }

            // Every choice of every setting the shipped skin offers (such as its song rows), on song select in light mode.
            foreach (var (settingKey, setting) in gallery.SettingsOf(UiSkinLoader.DefaultName))
            {
                foreach (var choiceKey in setting.Choices.Keys)
                {
                    string key = settingKey, choice = choiceKey;
                    StillShot($"default-{Slug(key)}-{Slug(choice)}", 1500, () =>
                    {
                        gallery.SkinName = UiSkinLoader.DefaultName;
                        gallery.Mode = ThemeMode.Light;
                        gallery.Accent = AccentSource.Song;
                        gallery.SetSkinSetting(key, choice);
                        gallery.Screen = 0;
                        gallery.Chart = gallery.FirstChartOfSet(0);
                    });
                }
                string resetKey = settingKey, resetChoice = setting.Default;
                snapshotSteps.Add((null, 0, () => gallery.SetSkinSetting(resetKey, resetChoice)));
            }

            // Every other skin in the library with the skin's own accent: song select in light and dark mode,
            // results and HUD in light mode.
            foreach (var name in gallery.SkinNames.Where(n => n != UiSkinLoader.DefaultName))
            {
                string skin = name;
                foreach (var (screen, label, mode) in new[] { (0, "song-select", ThemeMode.Light), (0, "dark-song-select", ThemeMode.Dark), (4, "results", ThemeMode.Light), (5, "hud", ThemeMode.Light) })
                {
                    int target = screen;
                    StillShot($"{Slug(skin)}-{label}", 1200, () =>
                    {
                        gallery.SkinName = skin;
                        gallery.Mode = mode;
                        gallery.Accent = AccentSource.Preset;
                        gallery.Preset = "";
                        gallery.Screen = target;
                        gallery.Chart = gallery.FirstChartOfSet(target == 0 ? 0 : 2);
                    });
                }
            }

            // The game's own song select, in the shipped skin as players first see it (the gallery steps leave the last
            // test skin and dark mode selected).
            StillShot("game-screen", 1500, () =>
            {
                gallery.IsOpen = false;
                gallery.SkinName = UiSkinLoader.DefaultName;
                gallery.Mode = ThemeMode.Light;
            });

            // The song select search: a filtered list, then a search with no matches.
            StillShot("game-search", 900, () =>
            {
                searchQuery = "stars>4 bpm>150";
                SearchChanged(immediately: true);
            });
            StillShot("game-search-empty", 900, () =>
            {
                searchQuery = "zzqqxx";
                SearchChanged(immediately: true);
            });
            snapshotSteps.Add((null, 600, () =>
            {
                searchQuery = "";
                SearchChanged(immediately: true);
            }));

            // The game's own settings screen over the current song, in the states of the settings mock. The menu theme is a
            // setting the screen follows, so the mode is changed there and put back after the last shot. Nothing is applied
            // from the invented export: only its report is read, since applying would write a skin folder.
            var savedMode = skinManager.InterfaceMode.Value;
            ThemeMode? galleryMode = null;
            AccentSource? galleryAccent = null;
            void SettingsShot(string name, ThemeMode mode, Action enter) => StillShot($"game-settings-{name}", 1200, () =>
            {
                galleryMode ??= gallery.Mode;
                galleryAccent ??= gallery.Accent;
                gallery.IsOpen = false;
                gallery.SkinName = UiSkinLoader.DefaultName;
                gallery.Accent = AccentSource.Preset;
                skinManager.InterfaceMode.Value = mode;
                OpenSettings();
                enter();
            });
            SettingsShot("light-gameplay", ThemeMode.Light, () => settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay()));
            SettingsShot("dark-gameplay", ThemeMode.Dark, () => settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay()));
            SettingsShot("light-dropdown", ThemeMode.Light, () =>
            {
                settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay());
                settingsScreen.OpenDropdown(Texts.Settings.RingCurve(), 4);
            });
            SettingsShot("light-search-judgment", ThemeMode.Light, () => settingsScreen.SetQuery("judgment"));
            SettingsShot("light-note-coloring", ThemeMode.Light, () => settingsScreen.SelectSection(Texts.Settings.SectionNoteColours()));
            SettingsShot("light-keyboard", ThemeMode.Light, () => settingsScreen.SelectSection(Texts.Settings.SectionTypingKeyboard()));
            SettingsShot("light-audio", ThemeMode.Light, () => settingsScreen.SelectSection(Texts.Settings.SectionSound()));
            SettingsShot("light-search-fade", ThemeMode.Light, () => settingsScreen.SetQuery("fade"));
            SettingsShot("light-search-keyword", ThemeMode.Light, () => settingsScreen.SetQuery("transparent"));
            SettingsShot("light-import-result", ThemeMode.Light, () => settingsScreen.ShowImportResult(ImportSummary.Of(RtSettingsImport.Parse(SnapshotSettingsExport).Report)));
            SettingsShot("light-import-not-an-export", ThemeMode.Light, () => settingsScreen.ShowImportResult(ImportSummary.NotAnExport()));

            // A number field's text is applied when the field is left, so each shot ends with a step that puts the field away
            // unapplied and puts back any setting the shot committed, so the next shot starts from the same values.
            int savedApproachTime = skinManager.ApproachTimeMs.Value;
            float savedOffsetY = skinManager.OffsetY.Value;
            void NumberShot(string name, ThemeMode mode, Action enter)
            {
                SettingsShot($"{(mode == ThemeMode.Light ? "light" : "dark")}-number-{name}", mode, enter);
                snapshotSteps.Add((null, 0, () =>
                {
                    if (settingsScreen.IsEditingNumber) settingsScreen.HandleKey(Key.Escape, ModifierKeys.None);
                    skinManager.ApproachTimeMs.Value = savedApproachTime;
                    skinManager.OffsetY.Value = savedOffsetY;
                }));
            }
            void TypeInto(SettingsScreen screen, string text)
            {
                foreach (char character in text) screen.HandleText(character);
            }
            foreach (var mode in new[] { ThemeMode.Light, ThemeMode.Dark })
            {
                NumberShot("focused", mode, () =>
                {
                    settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay());
                    settingsScreen.EditNumber(Texts.Settings.NoteLeadTime());
                });
                NumberShot("typing", mode, () =>
                {
                    settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay());
                    settingsScreen.EditNumber(Texts.Settings.NoteLeadTime());
                    TypeInto(settingsScreen, "25");
                });
                NumberShot("out-of-range", mode, () =>
                {
                    settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay());
                    settingsScreen.EditNumber(Texts.Settings.NoteLeadTime());
                    TypeInto(settingsScreen, "20000");
                });
                NumberShot("clamped", mode, () =>
                {
                    settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay());
                    settingsScreen.EditNumber(Texts.Settings.NoteLeadTime());
                    TypeInto(settingsScreen, "99999");
                    settingsScreen.HandleKey(Key.Enter, ModifierKeys.None);
                });
            }
            NumberShot("offset-typing", ThemeMode.Light, () =>
            {
                settingsScreen.SelectSection(Texts.Settings.SectionTypingKeyboard());
                settingsScreen.EditNumber(Texts.Settings.KeyboardPosition(), 1);
                TypeInto(settingsScreen, "-12");
            });
            snapshotSteps.Add((null, 0, () =>
            {
                CloseSettings();
                skinManager.ApproachTimeMs.Value = savedApproachTime;
                skinManager.OffsetY.Value = savedOffsetY;
                skinManager.InterfaceMode.Value = savedMode;
                if (galleryMode is { } mode) gallery.Mode = mode;
                if (galleryAccent is { } accent) gallery.Accent = accent;
            }));

            // The settings sidebar over the song select, on its first section, in light and dark mode; then the Audio offset
            // field under Timing opened for typing, and a search. The focus ring shows only in the shots a keyboard user would be in.
            // Every shot's end puts back the setting, section, search and focus look it changed, so the next starts from the same state.
            var savedAudioOffset = skinManager.AudioOffset.Value;
            void SidebarShot(string name, ThemeMode mode, bool keyboard, Action enter)
            {
                StillShot($"game-sidebar-{name}", 1200, () =>
                {
                    galleryMode ??= gallery.Mode;
                    galleryAccent ??= gallery.Accent;
                    gallery.IsOpen = false;
                    gallery.SkinName = UiSkinLoader.DefaultName;
                    gallery.Accent = AccentSource.Preset;
                    skinManager.InterfaceMode.Value = mode;
                    CloseSettings();
                    songSelectScreen.SetFocus(SongSelectFocus.List);
                    OpenSettingsSidebar();
                    if (keyboard) focusVisibility.NoteKey(Key.Down);
                    else focusVisibility.NotePointerPress();
                    enter();
                });
                snapshotSteps.Add((null, 0, () =>
                {
                    if (settingsSidebar.IsEditingNumber) settingsSidebar.HandleKey(Key.Escape, ModifierKeys.None);
                    CloseSettingsSidebar();
                    settingsSidebar.SelectSection(Texts.Settings.SectionMenuLook());
                    skinManager.AudioOffset.Value = savedAudioOffset;
                    focusVisibility.NotePointerPress();
                    skinManager.InterfaceMode.Value = savedMode;
                    if (galleryMode is { } restoredMode) gallery.Mode = restoredMode;
                    if (galleryAccent is { } restoredAccent) gallery.Accent = restoredAccent;
                }));
            }
            SidebarShot("light-song-select", ThemeMode.Light, false, () => settingsSidebar.SelectSection(Texts.Settings.SectionMenuLook()));
            SidebarShot("dark-song-select", ThemeMode.Dark, false, () => settingsSidebar.SelectSection(Texts.Settings.SectionMenuLook()));
            SidebarShot("light-number-field-focused", ThemeMode.Light, false, () =>
            {
                settingsSidebar.SelectSection(Texts.Settings.SectionTiming());
                skinManager.AudioOffset.Value = 25;
                settingsSidebar.EditNumber(Texts.Settings.MusicTimingShift());
            });
            SidebarShot("light-search", ThemeMode.Light, true, () => settingsSidebar.SetQuery("offset"));

            // Square keys, whose borders and approach indicators need an outline-capable shape: autoplay on a chart whose
            // first note comes soon after the start.
            string savedShape = skinManager.ShapeType.Value;
            bool autoplayWasOn = modManager.IsModActive("autoplay");
            snapshotSteps.Add((null, 0, () => skinManager.ShapeType.Value = "square"));
            double leadInMs = skinManager.InitialDelayMs.Value;
            var (playSet, playDiff) = FirstChart(d => FirstNoteMs(d) is >= 1200 and <= 3000);
            if (playSet != null && playDiff != null)
            {
                Shot("gameplay-square-keys", leadInMs + FirstNoteMs(playDiff) + 400, () =>
                {
                    CloseSettings();
                    if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                    StartGameplay(playSet, playDiff);
                });
                // Autoplay keeps hitting notes (hitsounds, judgements, screenshots) for a while: a soak for native crashes.
                Shot("gameplay-autoplay-soak", 12000, () => { });
            }
            // The later shots show the skin's own shape, also when a filter skipped the steps above.
            snapshotSteps.Add((null, 0, () =>
            {
                skinManager.ShapeType.Value = savedShape;
                CloseSettings();
            }));

            // Where hit judgments show, 400 ms after the first note: at the top of the playfield (the default) and on each note.
            // Autoplay hits are marvelous, which are hidden unless Show marvelous is on. The last shot has a larger judgment
            // moved up and right, with the keyboard itself moved sideways: the judgment follows it.
            var savedJudgmentPosition = skinManager.JudgmentPosition.Value;
            bool savedShowMarvelous = skinManager.ShowMarvelousJudgments.Value;
            float savedJudgmentSize = skinManager.JudgmentSize.Value, savedJudgmentOffsetX = skinManager.JudgmentOffsetX.Value, savedJudgmentOffsetY = skinManager.JudgmentOffsetY.Value;
            float savedKeyboardOffsetX = skinManager.OffsetX.Value;
            var (judgmentSet, judgmentDiff) = FirstChart(d => FirstNoteMs(d) <= 8000);
            if (judgmentSet != null && judgmentDiff != null)
            {
                var judgmentShots = new[]
                {
                    ("judgment-top", JudgmentPosition.TopOfPlayfield, false),
                    ("judgment-on-notes", JudgmentPosition.OnEachNote, false),
                    ("judgment-moved", JudgmentPosition.TopOfPlayfield, true)
                };
                foreach (var (label, position, moved) in judgmentShots)
                {
                    Shot($"gameplay-{label}", leadInMs + FirstNoteMs(judgmentDiff) + 400, () =>
                    {
                        CloseSettings();
                        skinManager.JudgmentPosition.Value = position;
                        skinManager.ShowMarvelousJudgments.Value = true;
                        skinManager.JudgmentSize.Value = moved ? 150f : savedJudgmentSize;
                        skinManager.JudgmentOffsetX.Value = moved ? 120f : savedJudgmentOffsetX;
                        skinManager.JudgmentOffsetY.Value = moved ? -40f : savedJudgmentOffsetY;
                        skinManager.OffsetX.Value = moved ? -150f : savedKeyboardOffsetX;
                        if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                        StartGameplay(judgmentSet, judgmentDiff);
                    });
                }
            }
            snapshotSteps.Add((null, 0, () =>
            {
                skinManager.JudgmentPosition.Value = savedJudgmentPosition;
                skinManager.ShowMarvelousJudgments.Value = savedShowMarvelous;
                skinManager.JudgmentSize.Value = savedJudgmentSize;
                skinManager.JudgmentOffsetX.Value = savedJudgmentOffsetX;
                skinManager.JudgmentOffsetY.Value = savedJudgmentOffsetY;
                skinManager.OffsetX.Value = savedKeyboardOffsetX;
            }));

            // Approach directions, captured about 600 ms before a long hold (the shot waits 400 ms after the seek): reverse
            // (indicators grow out of the keys), mixed (holds go the other way from taps) and combined (both directions at
            // once); then reverse again while the hold's release ring grows.
            bool savedReverse = skinManager.ReverseApproachCircles.Value, savedMixed = skinManager.MixedApproach.Value, savedCombined = skinManager.CombinedApproach.Value;
            static bool LongHold(HitNote n) => n.Type == NoteType.Hold && n.StartTime >= TimeSpan.FromMilliseconds(2000) && n.EffectiveEndTime - n.StartTime >= TimeSpan.FromMilliseconds(1500);
            var (holdSet, holdDiff) = FirstChart(d => d.Notes.Any(LongHold));
            if (holdSet != null && holdDiff != null)
            {
                var hold = holdDiff.Notes.First(LongHold);
                var frames = new[]
                {
                    ("reverse-approach", true, false, false, hold.StartTime.TotalMilliseconds - 1000),
                    ("mixed-approach", true, true, false, hold.StartTime.TotalMilliseconds - 1000),
                    ("combined-approach", false, false, true, hold.StartTime.TotalMilliseconds - 1000),
                    ("reverse-release", true, false, false, hold.EffectiveEndTime.TotalMilliseconds - 900),
                };
                foreach (var (label, reverse, mixed, combined, at) in frames)
                {
                    Shot($"gameplay-{label}", 400, () =>
                    {
                        CloseSettings();
                        skinManager.ReverseApproachCircles.Value = reverse;
                        skinManager.MixedApproach.Value = mixed;
                        skinManager.CombinedApproach.Value = combined;
                        if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                        StartGameplay(holdSet, holdDiff);
                        leadIn?.StartAt(at);
                    });
                }
            }
            snapshotSteps.Add((null, 0, () =>
            {
                skinManager.ReverseApproachCircles.Value = savedReverse;
                skinManager.MixedApproach.Value = savedMixed;
                skinManager.CombinedApproach.Value = savedCombined;
            }));

            // Key looks: the game's custom-skin colours and an .rts skin's per-key colours, with unpressed keys at 40% and F and
            // J held down to show the pressed look, as a long hold's rings reach their keys.
            var keyLookSkin = skinManager.CurrentSkin.Value;
            float keyLookOpacity = skinManager.NoteOpacity.Value;
            if (holdSet != null && holdDiff != null)
            {
                double keyLookAt = holdDiff.Notes.First(LongHold).StartTime.TotalMilliseconds - 240;
                foreach (var (label, sample) in new[] { ("key-look-custom", KeyLookSamples.CustomColours()), ("key-look-per-key", KeyLookSamples.PerKeyColours()) })
                {
                    Shot($"gameplay-{label}", 400, () =>
                    {
                        CloseSettings();
                        skinManager.CurrentSkin.Value = sample;
                        skinManager.NoteOpacity.Value = 40f;
                        if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                        StartGameplay(holdSet, holdDiff);
                        leadIn?.StartAt(keyLookAt);
                        playfield.Keyboard.PressKey("F");
                        playfield.Keyboard.PressKey("J");
                    });
                }
            }
            snapshotSteps.Add((null, 0, () =>
            {
                playfield.Keyboard.ReleaseKey("F");
                playfield.Keyboard.ReleaseKey("J");
                skinManager.CurrentSkin.Value = keyLookSkin;
                skinManager.NoteOpacity.Value = keyLookOpacity;
            }));

            // The densest chart on autoplay, as far into the chart as the timed run (--perf-runs, see AdvanceDenseRun) ends its window;
            // the chart still plays there (DenseRunMinSpanMs). The shot measures nothing.
            const string denseRunShot = "gameplay-dense";
            bool denseRunWanted = snapshotFilter == null || denseRunShot.Contains(snapshotFilter, StringComparison.OrdinalIgnoreCase);
            Shot(denseRunShot, 900, () =>
            {
                if (!denseRunWanted || FindDenseChart() is not { } dense) return;
                CloseSettings();
                if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                StartGameplay(dense.Set, dense.Difficulty);
                leadIn?.StartAt(dense.FirstNoteMs + DenseRunWindowMs);
            });
            snapshotSteps.Add((null, 0, () =>
            {
                if (currentScreen is ScreenState.Gameplay or ScreenState.Results) ReturnToSongSelect();
                if (modManager.IsModActive("autoplay") != autoplayWasOn) modManager.ToggleMod("autoplay");
            }));

            // The skip-intro button a second into a long intro, the screen just after Space, and a break notice.
            var (introSet, introDiff) = FirstChart(d => GameplayTimeline.SkipTarget(d.Notes, d.TypingSections) >= TimeSpan.FromMilliseconds(2000));
            if (introSet != null && introDiff != null)
            {
                Shot("gameplay-skip-intro", leadInMs + 1000, () =>
                {
                    if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                    StartGameplay(introSet, introDiff);
                });
                Shot("gameplay-after-skip", 1500, () => TrySkipIntro());
            }
            static TimeRange? LongBreak(BeatmapDifficulty d) =>
                GameplayTimeline.Breaks(d.Notes, d.TypingSections, 1.0).Where(b => b.End - b.Start >= TimeSpan.FromMilliseconds(3000)).Select(b => (TimeRange?)b).FirstOrDefault();
            var (breakSet, breakDiff) = FirstChart(d => LongBreak(d) != null);
            if (breakSet != null && breakDiff != null && LongBreak(breakDiff) is { } longBreak)
            {
                Shot("gameplay-break", 900, () =>
                {
                    if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                    StartGameplay(breakSet, breakDiff);
                    leadIn?.StartAt(longBreak.Start.TotalMilliseconds + 200);
                });
            }
            // The end of a play: autoplay through the last two seconds, then the results after the delay and the fade.
            var (endSet, endDiff) = FirstChart(d => GameplayTimeline.EndOf(d.Notes, d.TypingSections) >= TimeSpan.FromSeconds(10));
            if (endSet != null && endDiff != null && GameplayTimeline.EndOf(endDiff.Notes, endDiff.TypingSections) is TimeSpan endTime)
            {
                Shot("gameplay-results", 2000 + 200 + ResultsDelayMs + ResultsFadeOutMs + ResultsFadeInMs + 800, () =>
                {
                    // Filtered runs skip the earlier steps' waits, so a panel they opened may still be open.
                    CloseSettings();
                    modSelect.Close();
                    // The gallery steps leave the last test skin selected; players see the shipped one.
                    if (gallery != null)
                    {
                        gallery.SkinName = UiSkinLoader.DefaultName;
                        gallery.Mode = ThemeMode.Light;
                    }
                    if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                    StartGameplay(endSet, endDiff);
                    leadIn?.StartAt(endTime.TotalMilliseconds - 2000);
                });
            }
            snapshotSteps.Add((null, 300, () =>
            {
                CloseSettings();
                if (currentScreen is ScreenState.Gameplay or ScreenState.Results) ReturnToSongSelect();
                if (modManager.IsModActive("autoplay") != autoplayWasOn) modManager.ToggleMod("autoplay");
                skinManager.ShapeType.Value = savedShape;
            }));

            // The game's own skin editor over an invented skin in a temporary folder, never a player's skin: the Custom skin is
            // made from the game's defaults and changed with the editor's own edits, then exported and imported through its own
            // buttons' code. The editor of the game is put back, and the folder removed, by the last step.
            string? editorRoot = null;
            SkinEditorScreen? editorShots = null;
            var gameEditor = skinEditor;
            SkinEditorScreen EditorShots()
            {
                if (editorShots != null) return editorShots;
                editorRoot = Path.Combine(Path.GetTempPath(), "openrt-skin-editor-snapshot-" + Guid.NewGuid().ToString("N"));
                editorShots = BuildSkinEditorSnapshot(editorRoot);
                return editorShots;
            }
            void EditorShot(string name, ThemeMode mode, Action<SkinEditorScreen> enter) => StillShot($"game-skin-editor-{name}", 1200, () =>
            {
                galleryMode ??= gallery.Mode;
                galleryAccent ??= gallery.Accent;
                gallery.IsOpen = false;
                gallery.SkinName = UiSkinLoader.DefaultName;
                gallery.Accent = AccentSource.Preset;
                skinManager.InterfaceMode.Value = mode;
                var editor = EditorShots();
                OpenSettings();
                skinEditor = editor;
                skinEditorOpen = true;
                enter(editor);
            });
            // A picture is named by a word of its own, so its file keeps its name when the page's words change.
            foreach (var (shot, page) in new (string Shot, Func<string> Page)[]
            {
                ("key-settings", Texts.Skins.KeysPage), ("label-settings", Texts.Skins.LabelsPage), ("game-elements", Texts.Skins.NotesEffectsPage),
                ("extra-note-coloring", Texts.Skins.NoteColouringPage), ("per-key-colors", Texts.Skins.KeyColoursPage),
                ("judgments", Texts.Common.JudgmentsHeading), ("sounds", Texts.Skins.SoundsPage), ("hitsounds", Texts.Skins.HitsoundsPage)
            })
            {
                EditorShot($"light-{shot}", ThemeMode.Light, editor =>
                {
                    editor.SelectPage(page());
                    editor.SelectKey("q");
                });
            }
            EditorShot("dark-key-settings", ThemeMode.Dark, editor => editor.SelectPage(Texts.Skins.KeysPage()));
            EditorShot("light-per-key-colors-key-selected", ThemeMode.Light, editor =>
            {
                editor.SelectPage(Texts.Skins.KeyColoursPage());
                editor.SelectKey("f");
            });
            EditorShot("light-key-settings-typing", ThemeMode.Light, editor =>
            {
                editor.SelectPage(Texts.Skins.KeysPage());
                editor.HandleKey(Key.Enter, ModifierKeys.None);
                foreach (char character in "#E8C") editor.HandleText(character);
            });
            EditorShot("light-key-settings-number-focused", ThemeMode.Light, editor =>
            {
                editor.SelectPage(Texts.Skins.KeysPage());
                editor.EditNumber(Texts.Skins.BorderThickness());
            });
            snapshotSteps.Add((null, 0, () =>
            {
                if (editorShots?.IsEditingNumber == true) editorShots.HandleKey(Key.Escape, ModifierKeys.None);
            }));
            EditorShot("light-judgements-number-out-of-range", ThemeMode.Light, editor =>
            {
                editor.SelectPage(Texts.Common.JudgmentsHeading());
                editor.EditNumber(editor.FocusedControl!);
                foreach (char character in "9") editor.HandleText(character);
            });
            snapshotSteps.Add((null, 0, () =>
            {
                if (editorShots?.IsEditingNumber == true) editorShots.HandleKey(Key.Escape, ModifierKeys.None);
            }));
            EditorShot("light-judgements-list-open", ThemeMode.Light, editor =>
            {
                editor.SelectPage(Texts.Common.JudgmentsHeading());
                editor.HandleKey(Key.Enter, ModifierKeys.None);
            });
            EditorShot("light-exported", ThemeMode.Light, editor =>
            {
                editor.SelectPage(Texts.Skins.KeysPage());
                editor.Export();
            });
            EditorShot("light-import-failed", ThemeMode.Light, editor =>
            {
                editor.SelectPage(Texts.Skins.KeysPage());
                string notASkin = Path.Combine(editorRoot!, "not-a-skin.rts");
                File.WriteAllText(notASkin, "this is not a skin archive");
                editor.Import(notASkin);
            });
            // The pages that carry settings from the Settings screen are the longest ones; a remark under a row must not push the last row out.
            EditorShot("light-key-settings-aliases", ThemeMode.Light, editor =>
            {
                editor.SelectPage(Texts.Skins.KeysPage());
                editor.EditNumber(Texts.Settings.KeySize());
                editor.HandleText('9');
                editor.HandleKey(Key.Enter, ModifierKeys.None);
            });
            EditorShot("light-game-elements-aliases", ThemeMode.Light, editor =>
            {
                editor.SelectPage(Texts.Skins.NotesEffectsPage());
                editor.EditNumber(Texts.Settings.PressedKeyLight());
                foreach (char character in "999") editor.HandleText(character);
                editor.HandleKey(Key.Enter, ModifierKeys.None);
            });
            // The settings screen's Skin section, whose Edit skin row opens the editor above.
            SettingsShot("light-skin", ThemeMode.Light, () =>
            {
                skinEditorOpen = false;
                skinEditor = gameEditor;
                settingsScreen.SelectSection(Texts.Settings.SectionSkin());
            });
            snapshotSteps.Add((null, 0, () =>
            {
                CloseSettings();
                skinEditor = gameEditor;
                skinManager.InterfaceMode.Value = savedMode;
                if (galleryMode is { } mode) gallery.Mode = mode;
                if (galleryAccent is { } accent) gallery.Accent = accent;
                editorShots?.Dispose();
                if (editorRoot != null && Directory.Exists(editorRoot))
                {
                    try
                    {
                        Directory.Delete(editorRoot, recursive: true);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        Console.WriteLine($"[WARN] ERR_SNAPSHOT_CLEANUP_FAILED: {editorRoot}: {ex.Message}");
                    }
                }
            }));

            // Toasts over the song select, from an empty stack each time; captures include them only for these shots. The
            // paths and file names are invented.
            void ToastShot(string name, ThemeMode mode, Action post) => Shot($"game-toasts-{name}", 900, () =>
            {
                captureToasts = true;
                skinManager.InterfaceMode.Value = mode;
                notificationOverlay.DismissAll();
                post();
            });
            void LongPath() => notificationOverlay.Post(Texts.Messages.ScreenshotSaved(), "/home/player/.local/share/OpenRT/Screenshots/2026/October/openrt-20261020-153012-123.png");
            void Stacked()
            {
                notificationOverlay.Post(Texts.Messages.WindowModeTitle(), Texts.Messages.WindowModeChanged("fullscreen"));
                notificationOverlay.Post(Texts.Messages.LibraryReloadedTitle(), Texts.Messages.LibrarySize(12, 48), ToastType.Success);
                notificationOverlay.Post(Texts.Import.FailureTitle(), "OpenRT imports Rhythm Typer charts (.rtm) and skins (.rts)", ToastType.Warning);
            }
            ToastShot("light-screenshot-long-path", ThemeMode.Light, LongPath);
            ToastShot("light-stacked", ThemeMode.Light, Stacked);
            ToastShot("dark-screenshot-long-path", ThemeMode.Dark, LongPath);
            ToastShot("dark-stacked", ThemeMode.Dark, Stacked);
            // The notice of a newer version, in a narrow and in a wide window. The version is invented.
            void NoticeShot(string name, ThemeMode mode, WindowShape shape) => Shot($"game-notice-new-version-{name}", 900, () =>
            {
                captureToasts = true;
                skinManager.InterfaceMode.Value = mode;
                notificationOverlay.DismissAll();
                snapshotShape = shape;
                if (SemanticVersion.TryParse("0.1.0-alpha.2", out var newer))
                    notificationOverlay.PostNotice(UpdateChecker.Notice(newer, () => { }, () => { }, () => { }));
            });
            NoticeShot("narrow", ThemeMode.Dark, new WindowShape(960, 1080));
            NoticeShot("wide", ThemeMode.Light, new WindowShape(2560, 1080));
            snapshotSteps.Add((null, 0, () =>
            {
                snapshotShape = null;
                captureToasts = false;
                notificationOverlay.DismissAll();
                skinManager.InterfaceMode.Value = savedMode;
            }));

            // The mod select over the song select, in light and dark mode, then with two compatible mods chosen.
            void ModsShot(string name, ThemeMode mode, Action choose) => StillShot($"game-mods-{name}", 900, () =>
            {
                skinManager.InterfaceMode.Value = mode;
                choose();
                modSelect.Open();
            });
            ModsShot("light", ThemeMode.Light, () => { });
            ModsShot("dark", ThemeMode.Dark, () => { });
            ModsShot("light-selected", ThemeMode.Light, () =>
            {
                modManager.ToggleMod("autoplay");
            });
            snapshotSteps.Add((null, 0, () =>
            {
                modSelect.Close();
                modManager.ClearMods();
                skinManager.InterfaceMode.Value = savedMode;
            }));

            // The skin editor over an invented skin that colors its keys one by one, in a temporary folder: its Key settings page
            // with the rows that skin cannot use switched off, the confirmation the Key look button asks, and the list of
            // backups. The editor of the game is put back, and the folder removed, by the last step.
            string? safetyRoot = null;
            SkinEditorScreen? safetyShots = null;
            SkinEditorScreen SafetyEditor()
            {
                if (safetyShots != null) return safetyShots;
                safetyRoot = Path.Combine(Path.GetTempPath(), "openrt-skin-safety-snapshot-" + Guid.NewGuid().ToString("N"));
                safetyShots = BuildSkinSafetySnapshot(safetyRoot);
                return safetyShots;
            }
            void SafetyShot(string name, Action<SkinEditorScreen> enter) => StillShot($"game-skin-safety-{name}", 1200, () =>
            {
                galleryMode ??= gallery.Mode;
                galleryAccent ??= gallery.Accent;
                gallery.IsOpen = false;
                gallery.SkinName = UiSkinLoader.DefaultName;
                gallery.Accent = AccentSource.Preset;
                skinManager.InterfaceMode.Value = ThemeMode.Light;
                var editor = SafetyEditor();
                OpenSettings();
                skinEditor = editor;
                skinEditorOpen = true;
                enter(editor);
            });
            SafetyShot("per-key-key-settings", editor =>
            {
                editor.SelectPage(Texts.Skins.KeysPage());
                // Key color, Key opacity, Border color, Border thickness, Pressed key color, Pressed key opacity, then the Key look button.
                for (int row = 0; row < 6; row++) editor.HandleKey(Key.Down, ModifierKeys.None);
            });
            SafetyShot("switch-confirmation", editor =>
            {
                editor.SelectPage(Texts.Skins.KeysPage());
                editor.AskSwitchStyle();
            });
            SafetyShot("restore-list", editor =>
            {
                editor.SelectPage(Texts.Skins.KeysPage());
                editor.ShowBackups();
            });
            snapshotSteps.Add((null, 0, () =>
            {
                CloseSettings();
                skinEditor = gameEditor;
                skinManager.InterfaceMode.Value = savedMode;
                if (galleryMode is { } mode) gallery.Mode = mode;
                if (galleryAccent is { } accent) gallery.Accent = accent;
                safetyShots?.Dispose();
                if (safetyRoot != null && Directory.Exists(safetyRoot))
                {
                    try
                    {
                        Directory.Delete(safetyRoot, recursive: true);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        Console.WriteLine($"[WARN] ERR_SNAPSHOT_CLEANUP_FAILED: {safetyRoot}: {ex.Message}");
                    }
                }
            }));

            // The labels on every key shape, at rest and pressed, drawn by the keyboard's own label code.
            StillShot("game-label-shapes", 600, () => labelSheet = new KeyLabelSheet(skinManager.CurrentSkin.Value, skinManager.KeyLabelSize.Value));
            snapshotSteps.Add((null, 0, () => labelSheet = null));

            // The song select where the fast-scroll run (--perf-runs, see AdvanceFastScroll) leaves the selection: the same row, reached
            // by one jump instead of 300 timed steps. The wait lets the list settle on it.
            const string fastScrollShot = "game-song-select-fast-scroll";
            bool fastScrollWanted = snapshotFilter == null || fastScrollShot.Contains(snapshotFilter, StringComparison.OrdinalIgnoreCase);
            Shot(fastScrollShot, 2000.0, () =>
            {
                if (!fastScrollWanted || chartList.Items.Count == 0) return;
                var start = Math.Min(FastScrollStartRow, chartList.Items.Count - 1);
                var stop = chartList.Items[(start + FastScrollRows) % chartList.Items.Count];
                chartList.Select(stop.Set, stop.Difficulty);
            });

            // The search results of the first query the search run (--perf-runs, see AdvanceSearchRun) applies, through the same search
            // path a typing player uses; the steps after the shot put the full list and the selection back.
            const string searchRunShot = "game-song-select-search";
            bool searchRunWanted = snapshotFilter == null || searchRunShot.Contains(snapshotFilter, StringComparison.OrdinalIgnoreCase);
            Shot(searchRunShot, 2000.0, () =>
            {
                if (!searchRunWanted || chartList.Items.Count == 0) return;
                searchRunSavedSet = chartList.SelectedSet;
                searchRunSavedDifficulty = chartList.SelectedDifficulty;
                searchQuery = SearchRunQueries[0];
                SearchChanged(immediately: true);
            });
            snapshotSteps.Add((null, 600, () =>
            {
                if (searchRunSavedSet == null) return;
                searchQuery = "";
                SearchChanged(immediately: true);
            }));
            snapshotSteps.Add((null, 0, () =>
            {
                if (searchRunSavedSet != null && searchRunSavedDifficulty != null) chartList.Select(searchRunSavedSet, searchRunSavedDifficulty);
                searchRunSavedSet = null;
                searchRunSavedDifficulty = null;
            }));

            // The live song select with art held back, at a fixed animation time: half of the rows and the large cover show the
            // placeholder while their art loads (tint, drifting hues and a band mid-sweep), or the still tint of a song without
            // art. The art cache reports the held state itself, so the shots do not depend on how fast a worker decodes.
            const double artPlaceholderSeconds = 0.8;
            // Which rows are held follows the art's set folder and file name, not the data folder it sits in, so the same library
            // gives the same shot wherever it is stored.
            static bool HeldRow(string path) =>
                (ArtPlaceholder.SeedOf(Path.GetFileName(Path.GetDirectoryName(path)) ?? "", Path.GetFileName(path)) & 1u) == 0;
            void ArtShot(string name, ThemeMode mode, ArtState held) => StillShot($"game-song-select-art-{name}", 1200, () =>
            {
                gallery.IsOpen = false;
                gallery.SkinName = UiSkinLoader.DefaultName;
                skinManager.InterfaceMode.Value = mode;
                Volatile.Write(ref snapshotArtSeconds, artPlaceholderSeconds);
                gallery.Images(renderer).ForcedState = (path, large) => large || HeldRow(path) ? held : null;
            });
            ArtShot("loading-light", ThemeMode.Light, ArtState.Loading);
            ArtShot("loading-dark", ThemeMode.Dark, ArtState.Loading);
            ArtShot("none-light", ThemeMode.Light, ArtState.Missing);
            snapshotSteps.Add((null, 0, () =>
            {
                gallery.Images(renderer).ForcedState = null;
                Volatile.Write(ref snapshotArtSeconds, double.NaN);
                skinManager.InterfaceMode.Value = savedMode;
            }));

            // The keyboard focus ring, the hover wash and a glide, on the live screens, last so the shots above keep their names
            // and numbers. Keys go through the input stack as a player's do, so the ring shows by the same rule. Every shot starts
            // from the song select with nothing focused by keyboard, so it does not depend on the shot before it.
            string? focusEditorRoot = null;
            SkinEditorScreen? focusEditor = null;
            SkinEditorScreen FocusEditor()
            {
                if (focusEditor != null) return focusEditor;
                focusEditorRoot = Path.Combine(Path.GetTempPath(), "openrt-skin-focus-snapshot-" + Guid.NewGuid().ToString("N"));
                focusEditor = BuildSkinEditorSnapshot(focusEditorRoot);
                return focusEditor;
            }
            void FocusKey(Key key, ModifierKeys modifiers = ModifierKeys.None, int times = 1)
            {
                for (int i = 0; i < times; i++) inputStack.KeyDown(new TimestampedKeyEvent(key, true, modifiers, NowMs()));
            }
            void ResetFocusScene()
            {
                gallery.IsOpen = false;
                gallery.SkinName = UiSkinLoader.DefaultName;
                gallery.Accent = AccentSource.Preset;
                skinManager.InterfaceMode.Value = ThemeMode.Light;
                modSelect.Close();
                modManager.ClearMods();
                ResetPlaybackRate();
                CloseSettings();
                skinEditor = gameEditor;
                songSelectScreen.StopGlide();
                // Song select is not drawn while settings cover it, so it can still believe the mod select of an earlier step
                // covers it; its first frame would then clear the hover a step sets in the same tick.
                songSelectScreen.UnderOverlay = false;
                songSelectScreen.ClearHover();
                songSelectScreen.SetFocus(SongSelectFocus.List);
                focusVisibility.NotePointerPress();
                if (chartList.Items.Count > 0 && chartList.SelectedIndex < 0) chartList.Select(chartList.Items[0].Set, chartList.Items[0].Difficulty);
            }
            void FocusShot(string name, Action enter) => StillShot($"game-focus-{name}", 1200, () =>
            {
                ResetFocusScene();
                enter();
            });
            snapshotSteps.Add((null, 1500, ResetFocusScene));
            FocusShot("song-select-row", () => FocusKey(Key.Tab, times: 4));
            FocusShot("song-select-difficulty", () => FocusKey(Key.Tab, times: 3));
            FocusShot("song-select-search", () => FocusKey(Key.Tab, times: 4));
            FocusShot("song-select-mods-button", () => FocusKey(Key.Tab));
            FocusShot("settings-switch", () =>
            {
                OpenSettings();
                settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay());
                // Down to Reverse approach, past the pause and retry rows and Approach time.
                FocusKey(Key.Down, times: 4);
            });
            FocusShot("settings-section", () =>
            {
                OpenSettings();
                settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay());
                FocusKey(Key.Tab, ModifierKeys.Shift);
                FocusKey(Key.Up);
            });
            FocusShot("mods-row", () =>
            {
                modManager.ToggleMod("autoplay");
                modSelect.Open();
                FocusKey(Key.Down, times: 1);
            });
            FocusShot("mods-close-button", () =>
            {
                modSelect.Open();
                FocusKey(Key.Tab, ModifierKeys.Shift);
            });
            FocusShot("skin-editor-page-tab", () =>
            {
                var editor = FocusEditor();
                OpenSettings();
                skinEditor = editor;
                skinEditorOpen = true;
                editor.SelectPage(Texts.Skins.KeysPage());
                // Reset, Restore a backup, Import, Export and Back come before the rail.
                FocusKey(Key.Tab, times: 6);
                FocusKey(Key.Down);
            });
            FocusShot("skin-editor-scale-field", () =>
            {
                var editor = FocusEditor();
                OpenSettings();
                skinEditor = editor;
                skinEditorOpen = true;
                editor.SelectPage(Texts.Common.JudgmentsHeading());
                // The first judgement has an image, so Tab goes from its file list to its scale field.
                FocusKey(Key.Tab);
            });

            // Hover and glide act on the song list, whose rows move with the selection, so a point is taken from the last frame.
            Vector2 CentreOf(string action, int index = -1)
            {
                var rect = songSelectScreen.RectOf(action, index) ?? new RectangleF(0f, 0f, 1f, 1f);
                return new Vector2(rect.X + rect.Width / 2f, rect.Y + rect.Height / 2f);
            }
            StillShot("game-hover-song-select-row", 1200, () =>
            {
                ResetFocusScene();
                songSelectScreen.PointerMoved(CentreOf(SongSelectHit.RowAction, chartList.SelectedIndex + 2), NowMs());
            });
            StillShot("game-hover-song-select-button", 1200, () =>
            {
                ResetFocusScene();
                songSelectScreen.PointerMoved(CentreOf(SongSelectHit.RailAction, MenuRail.IndexOf(RailDestination.Settings)), NowMs());
            });
            // A drag of the list upward, released fast: the list is where the drag left it and still has speed. Visual snapshots
            // hold a glide where the release left it, so the shot is the same every run.
            snapshotSteps.Add((null, 1200, () =>
            {
                ResetFocusScene();
                if (chartList.Items.Count > 12) chartList.Select(chartList.Items[10].Set, chartList.Items[10].Difficulty);
            }));
            Shot("game-focus-song-select-glide", 800, () =>
            {
                var start = CentreOf(SongSelectHit.RowAction, chartList.SelectedIndex);
                double t = 0.0;
                songSelectScreen.PressList(start, t);
                for (int step = 1; step <= 10; step++)
                {
                    t += 16.0;
                    songSelectScreen.PointerMoved(new Vector2(start.X, start.Y - step * 30f), t);
                }
                songSelectScreen.ReleaseList(new Vector2(start.X, start.Y - 300f), t, out _);
                songSelectScreen.ClearHover();
            });
            // The results screen after a play, with Tab moved from Done (where the focus starts) to Retry.
            if (endSet != null && endDiff != null && GameplayTimeline.EndOf(endDiff.Notes, endDiff.TypingSections) is TimeSpan focusEndTime)
            {
                snapshotSteps.Add((null, 2000 + 200 + ResultsDelayMs + ResultsFadeOutMs + ResultsFadeInMs + 800, () =>
                {
                    ResetFocusScene();
                    if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                    StartGameplay(endSet, endDiff);
                    leadIn?.StartAt(focusEndTime.TotalMilliseconds - 2000);
                }));
                Shot("game-focus-results-retry", 400, () => FocusKey(Key.Tab));
                snapshotSteps.Add((null, 300, () =>
                {
                    if (currentScreen is ScreenState.Gameplay or ScreenState.Results) ReturnToSongSelect();
                    if (modManager.IsModActive("autoplay") != autoplayWasOn) modManager.ToggleMod("autoplay");
                }));
            }
            snapshotSteps.Add((null, 0, () =>
            {
                ResetFocusScene();
                skinManager.InterfaceMode.Value = savedMode;
                focusEditor?.Dispose();
                if (focusEditorRoot != null && Directory.Exists(focusEditorRoot))
                {
                    try
                    {
                        Directory.Delete(focusEditorRoot, recursive: true);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        Console.WriteLine($"[WARN] ERR_SNAPSHOT_CLEANUP_FAILED: {focusEditorRoot}: {ex.Message}");
                    }
                }
            }));

            // The rating on the live song select: Rhythm Rating at normal speed (the default), with double time chosen, in dark
            // mode, and the official star rating; then the two states a row can have before it is rated, forced because every
            // chart of a snapshot run is rated before the first shot. Last, so the shots above keep their names and numbers.
            void RatingShot(string name, Action enter) => StillShot($"game-ratings-{name}", 1200, () =>
            {
                ResetFocusScene();
                skinManager.ShowOfficialRatings.Value = false;
                enter();
            });
            RatingShot("rr", () => { });
            RatingShot("rr-double-time", () => SetPlaybackRatePermille(1500));
            RatingShot("rr-half-time-dark", () =>
            {
                skinManager.InterfaceMode.Value = ThemeMode.Dark;
                SetPlaybackRatePermille(750);
            });
            RatingShot("official", () => skinManager.ShowOfficialRatings.Value = true);
            RatingShot("official-double-time", () =>
            {
                skinManager.ShowOfficialRatings.Value = true;
                SetPlaybackRatePermille(1500);
            });
            RatingShot("pending", () => songSelectScreen.RatingOf = d => ShownRating.Pending(shownRatings.Kind));
            RatingShot("official-pending", () =>
            {
                skinManager.ShowOfficialRatings.Value = true;
                songSelectScreen.RatingOf = d => ShownRating.Pending(shownRatings.Kind);
            });
            RatingShot("unrated", () => songSelectScreen.RatingOf = d => ShownRating.Unrated(shownRatings.Kind));
            snapshotSteps.Add((null, 0, () =>
            {
                songSelectScreen.RatingOf = shownRatings.Of;
                skinManager.ShowOfficialRatings.Value = false;
                ResetFocusScene();
                skinManager.InterfaceMode.Value = savedMode;
            }));

            // The Rhythm Judge level: its row in Settings > Timing, and its chip on the results screen of a play at R9. Last, so the
            // shots above keep their names and numbers.
            SettingsShot("timing-judge", ThemeMode.Light, () =>
            {
                skinManager.ShowOfficialRatings.Value = false;
                settingsScreen.SelectSection(Texts.Settings.SectionTiming());
            });
            snapshotSteps.Add((null, 0, () =>
            {
                ResetFocusScene();
                skinManager.InterfaceMode.Value = savedMode;
            }));
            if (endSet != null && endDiff != null && GameplayTimeline.EndOf(endDiff.Notes, endDiff.TypingSections) is TimeSpan judgeEndTime)
            {
                int savedRhythmJudgeLevel = skinManager.RhythmJudgeLevel.Value;
                Shot("game-results-judge", 2000 + 200 + ResultsDelayMs + ResultsFadeOutMs + ResultsFadeInMs + 800, () =>
                {
                    ResetFocusScene();
                    skinManager.ShowOfficialRatings.Value = false;
                    skinManager.RhythmJudgeLevel.Value = 9;
                    if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                    StartGameplay(endSet, endDiff);
                    leadIn?.StartAt(judgeEndTime.TotalMilliseconds - 2000);
                });
                snapshotSteps.Add((null, 300, () =>
                {
                    if (currentScreen is ScreenState.Gameplay or ScreenState.Results) ReturnToSongSelect();
                    if (modManager.IsModActive("autoplay") != autoplayWasOn) modManager.ToggleMod("autoplay");
                    skinManager.RhythmJudgeLevel.Value = savedRhythmJudgeLevel;
                }));
            }

            // The antialiased shapes and icons of the UI kit on a light and a dark half. After the shots above, so they keep their
            // names and numbers.
            StillShot("kit-shapes", 600, () => kitShapesSheet = new KitShapesSheet());
            snapshotSteps.Add((null, 0, () => kitShapesSheet = null));

            // Typing sections: characters typed by hand inside a section (right so far, then with a wrong one), and a section the
            // autoplay has just completed, with a long fade so the box is still on screen beside its judgment. After the shots
            // above, so they keep their names and numbers.
            var (typingSet, typingDiff) = FirstChart(d => d.TypingSections.Any(s => TypingText.Prepare(s.Text).Length >= 8));
            if (typingSet != null && typingDiff != null)
            {
                var typingSection = typingDiff.TypingSections.First(s => TypingText.Prepare(s.Text).Length >= 8);
                string typingText = TypingText.Prepare(typingSection.Text);
                double typingStart = typingSection.StartTime.TotalMilliseconds;
                int savedFade = skinManager.TypingFadeMs.Value;
                void StartTypingPlay(double chartMs, bool autoplayOn)
                {
                    ResetFocusScene();
                    if (modManager.IsModActive("autoplay") != autoplayOn) modManager.ToggleMod("autoplay");
                    StartGameplay(typingSet, typingDiff);
                    leadIn?.StartAt(chartMs);
                }
                // Typed characters reach the playfield through the input queue, as a window's do.
                void TypeByHand(string characters)
                {
                    foreach (char c in characters) inputQueue.EnqueueText(c, NowMs());
                }
                void LeaveTypingPlay()
                {
                    if (currentScreen is ScreenState.Gameplay or ScreenState.Results) ReturnToSongSelect();
                    if (modManager.IsModActive("autoplay") != autoplayWasOn) modManager.ToggleMod("autoplay");
                    skinManager.TypingFadeMs.Value = savedFade;
                    skinManager.ShowMarvelousJudgments.Value = savedShowMarvelous;
                }

                snapshotSteps.Add((null, 500, () => StartTypingPlay(typingStart + 1200, autoplayOn: false)));
                snapshotSteps.Add((null, 150, () => TypeByHand(typingText[..4])));
                Shot("gameplay-typing-typed", 300, () => { });
                snapshotSteps.Add((null, 150, () => TypeByHand(typingText[4] == 'z' ? "q" : "z")));
                Shot("gameplay-typing-wrong", 300, () => { });
                snapshotSteps.Add((null, 300, LeaveTypingPlay));

                // The autoplay types character i at its schedule's moment, so the section is complete when the last one is typed.
                double typingCharsPerSecond = TypingText.AutoplayCharsPerSecond(typingText.Length, typingSection.EndTime.TotalMilliseconds - typingStart);
                double completedAt = TypingText.AutoplayCharTimeMs(typingStart, typingText.Length - 1, typingCharsPerSecond);
                snapshotSteps.Add((null, 500, () =>
                {
                    skinManager.TypingFadeMs.Value = 1500;
                    // The autoplay's completion is a Marvelous, whose word is hidden unless it is shown.
                    skinManager.ShowMarvelousJudgments.Value = true;
                    StartTypingPlay(completedAt - 100, autoplayOn: true);
                }));
                Shot("gameplay-typing-complete", 300, () => { });
                snapshotSteps.Add((null, 300, LeaveTypingPlay));

                // A skin that sets every typing key, held in memory for the shot and cleared after it.
                var typingColours = skinManager.CurrentSkin.Value.Colors;
                void SetTypingLook()
                {
                    typingColours.TypingTextSize = 64f;
                    typingColours.TypingPadding = 36f;
                    typingColours.TypingBackgroundColor = "#2B1B3FF5";
                    typingColours.TypingBorderColor = "#F2A65A";
                    typingColours.CorrectCharColor = "#7CE0A2";
                    typingColours.IncorrectCharColor = "#FF6B8A";
                    typingColours.TypingCurrentCharColor = "#FFE08A";
                    typingColours.TypingPendingCharColor = "#8A7FA8";
                    typingColours.TypingGlowColor = "#F2A65A";
                    typingColours.TypingTimeBarColor = "#F2A65A";
                    typingColours.TypingTimeBarTrackColor = "#F2A65A40";
                }
                snapshotSteps.Add((null, 500, () =>
                {
                    SetTypingLook();
                    StartTypingPlay(typingStart + 1200, autoplayOn: false);
                }));
                snapshotSteps.Add((null, 150, () => TypeByHand(typingText[..4])));
                snapshotSteps.Add((null, 150, () => TypeByHand(typingText[4] == 'z' ? "q" : "z")));
                Shot("gameplay-typing-skin", 300, () => { });
                snapshotSteps.Add((null, 300, () =>
                {
                    LeaveTypingPlay();
                    typingColours.ClearTypingLook();
                }));

                // The Caps Lock pill over a box with the indicator on and Caps Lock forced on, so the shot does not read the keyboard.
                bool savedCapsIndicator = skinManager.ShowCapsLockIndicator.Value;
                var savedCapsSource = capsLockSource;
                snapshotSteps.Add((null, 500, () =>
                {
                    skinManager.ShowCapsLockIndicator.Value = true;
                    capsLockSource = () => true;
                    capsLockOn = true;
                    StartTypingPlay(typingStart + 1200, autoplayOn: false);
                }));
                snapshotSteps.Add((null, 150, () => TypeByHand(typingText[..4])));
                snapshotSteps.Add((null, 150, () => TypeByHand(typingText[4] == 'z' ? "q" : "z")));
                Shot("gameplay-typing-caps-lock", 300, () => { });
                snapshotSteps.Add((null, 300, () =>
                {
                    LeaveTypingPlay();
                    skinManager.ShowCapsLockIndicator.Value = savedCapsIndicator;
                    capsLockSource = savedCapsSource;
                    capsLockOn = false;
                }));
            }

            // The volume control over the song select (master selected, in light and dark mode), with the music selected, muted, and
            // over a play. It opens the way a player opens it, with Alt+Up through the input stack, and each shot is taken within
            // the second the control stays up. The levels are set to different values so every dial reads differently.
            var savedLevels = (audioManager.MasterVolume.Value, audioManager.MusicVolume.Value, audioManager.HitsoundVolume.Value, audioManager.ButtonVolume.Value);
            void SetLevels(double master, double music, double hitsounds, double buttons)
            {
                audioManager.MasterVolume.Value = master;
                audioManager.MusicVolume.Value = music;
                audioManager.HitsoundVolume.Value = hitsounds;
                audioManager.ButtonVolume.Value = buttons;
            }
            void OpenVolumeControl(params Key[] thenAlt)
            {
                captureVolume = true;
                audioManager.Muted.Value = false;
                inputStack.KeyDown(new TimestampedKeyEvent(Key.Up, true, ModifierKeys.Alt, NowMs()));
                foreach (var key in thenAlt) inputStack.KeyDown(new TimestampedKeyEvent(key, true, ModifierKeys.Alt, NowMs()));
            }
            void VolumeShot(string name, ThemeMode mode, Action? change = null, params Key[] thenAlt)
            {
                // The control from the step before has hidden by now, so the first Alt+Up shows this one instead of changing a level.
                snapshotSteps.Add((null, 1150, () => { }));
                Shot($"game-volume-{name}", 500, () =>
                {
                    ResetFocusScene();
                    skinManager.InterfaceMode.Value = mode;
                    SetLevels(70, 60, 80, 50);
                    OpenVolumeControl(thenAlt);
                    change?.Invoke();
                });
            }
            VolumeShot("song-select-light", ThemeMode.Light);
            VolumeShot("song-select-dark", ThemeMode.Dark);
            VolumeShot("music-selected", ThemeMode.Light, thenAlt: Key.Right);
            VolumeShot("muted", ThemeMode.Light, () => audioManager.Muted.Value = true);
            var (volumePlaySet, volumePlayDiff) = breakSet != null ? (breakSet, breakDiff) : (playSet, playDiff);
            if (volumePlaySet != null && volumePlayDiff != null)
            {
                double volumePlayAt = LongBreak(volumePlayDiff)?.Start.TotalMilliseconds + 200 ?? 0.0;
                snapshotSteps.Add((null, 700, () =>
                {
                    ResetFocusScene();
                    if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                    StartGameplay(volumePlaySet, volumePlayDiff);
                    leadIn?.StartAt(volumePlayAt);
                }));
                snapshotSteps.Add((null, 1150, () => { }));
                Shot("game-volume-gameplay", 500, () =>
                {
                    SetLevels(70, 60, 0, 100);
                    OpenVolumeControl();
                });
                snapshotSteps.Add((null, 300, () =>
                {
                    if (currentScreen is ScreenState.Gameplay or ScreenState.Results) ReturnToSongSelect();
                    if (modManager.IsModActive("autoplay") != autoplayWasOn) modManager.ToggleMod("autoplay");
                }));
            }
            snapshotSteps.Add((null, 0, () =>
            {
                captureVolume = false;
                audioManager.Muted.Value = false;
                SetLevels(savedLevels.Item1, savedLevels.Item2, savedLevels.Item3, savedLevels.Item4);
                skinManager.InterfaceMode.Value = savedMode;
            }));

            // The music player in the top bar of the game's own song select: playing and paused with the real music, loading,
            // and with nothing to play (the last two are fixed models, since the loading state lasts a few frames), and the seek
            // bar held at 60%. Last, so the shots above keep their names and numbers.
            void PlayerShot(string name, Action enter) => StillShot($"game-player-{name}", 1200, () =>
            {
                ResetFocusScene();
                enter();
            });
            PlayerShot("playing", () => { });
            PlayerShot("paused", TogglePlayerPause);
            snapshotSteps.Add((null, 0, () =>
            {
                if (currentTrack is { } track && songMusic.Paused) songMusic.Resume(track);
            }));
            PlayerShot("loading", () =>
            {
                var shown = highlighted?.Set ?? currentBeatmapSet;
                var chart = highlighted?.Difficulty ?? currentDifficulty;
                snapshotPlayer = new NowPlaying(shown?.TitleOf(chart) ?? "", shown?.ArtistOf(chart) ?? "", 0, 0, MusicPlayerState.Loading, CanPrevious: true, CanNext: true);
            });
            PlayerShot("nothing", () => snapshotPlayer = new NowPlaying("", "", 0, 0, MusicPlayerState.NothingToPlay, CanPrevious: false, CanNext: false));
            // The seeking shot reads the seek bar of the last frame, so a frame with the real model is drawn first.
            snapshotSteps.Add((null, 300, () => snapshotPlayer = null));
            PlayerShot("seeking", () =>
            {
                if (songSelectScreen.RectOf(SongSelectHit.SeekAction) is not { } bar) return;
                var at = new Vector2(bar.X + 8f + (bar.Width - 16f) * 0.6f, bar.Y + bar.Height / 2f);
                songSelectScreen.PointerMoved(at, NowMs());
                songSelectScreen.PressSeek(at);
            });
            snapshotSteps.Add((null, 0, () =>
            {
                songSelectScreen.CancelPointer();
                ResetFocusScene();
            }));

            // The skin editor's Typing page: every key unset (the rows show the theme), then with a few set. The editor the earlier
            // shots used was disposed with its folder, so these make their own.
            snapshotSteps.Add((null, 0, () =>
            {
                editorShots = null;
                editorRoot = null;
            }));
            EditorShot("light-typing-page", ThemeMode.Light, editor => editor.SelectPage(Texts.Skins.TypingPage()));
            EditorShot("light-typing-page-edited", ThemeMode.Light, editor =>
            {
                editor.SelectPage(Texts.Skins.TypingPage());
                editor.EditNumber(Texts.Skins.TypingTextSize());
                foreach (char character in "72") editor.HandleText(character);
                editor.HandleKey(Key.Enter, ModifierKeys.None);
                editor.HandleKey(Key.Down, ModifierKeys.None);
                editor.HandleKey(Key.Enter, ModifierKeys.None);
                foreach (char character in "#2B1B3F") editor.HandleText(character);
                editor.HandleKey(Key.Enter, ModifierKeys.None);
            });
            snapshotSteps.Add((null, 0, () =>
            {
                CloseSettings();
                skinEditor = gameEditor;
                skinManager.InterfaceMode.Value = savedMode;
                if (galleryMode is { } mode) gallery.Mode = mode;
                editorShots?.Dispose();
                if (editorRoot != null && Directory.Exists(editorRoot))
                {
                    try
                    {
                        Directory.Delete(editorRoot, recursive: true);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        Console.WriteLine($"[WARN] ERR_SNAPSHOT_CLEANUP_FAILED: {editorRoot}: {ex.Message}");
                    }
                }
            }));

            // Pause and quick retry: each hold meter part-way through a 5 s hold time (the retry one with the screen dimming), then
            // the pause menu, which Instant pause opens on the press, and Esc resuming from it. After the shots above, so they
            // keep their names and numbers.
            bool savedInstantPause = skinManager.InstantPause.Value;
            int savedPauseHold = skinManager.PauseHoldMs.Value;
            int savedRetryHold = skinManager.RetryHoldMs.Value;
            if (judgmentSet != null && judgmentDiff != null)
            {
                void StartHoldPlay(int holdMs)
                {
                    ResetFocusScene();
                    if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                    skinManager.InstantPause.Value = false;
                    skinManager.PauseHoldMs.Value = holdMs;
                    skinManager.RetryHoldMs.Value = holdMs;
                    StartGameplay(judgmentSet, judgmentDiff);
                    leadIn?.StartAt(FirstNoteMs(judgmentDiff) - 200);
                }
                void PressKey(Key key) => inputStack.KeyDown(new TimestampedKeyEvent(key, true, ModifierKeys.None, NowMs()));
                void LiftKey(Key key) => inputStack.KeyUp(new TimestampedKeyEvent(key, false, ModifierKeys.None, NowMs()));

                snapshotSteps.Add((null, 400, () => StartHoldPlay(5000)));
                // The hold clock stands still at exactly half of the 5 s hold time, so the shots show the same fill on every run.
                void HoldHalfway(Key key)
                {
                    Volatile.Write(ref frozenHoldClockMs, 1_000_000);
                    PressKey(key);
                    Volatile.Write(ref frozenHoldClockMs, 1_002_500);
                }
                void LetGoOfHold(Key key)
                {
                    LiftKey(key);
                    playHolds.Reset();
                    Volatile.Write(ref frozenHoldClockMs, -1);
                }
                snapshotSteps.Add((null, 100, () => HoldHalfway(Key.Escape)));
                Shot("gameplay-hold-to-pause", 300, () => { });
                snapshotSteps.Add((null, 300, () => LetGoOfHold(Key.Escape)));
                snapshotSteps.Add((null, 100, () => HoldHalfway(Key.Tilde)));
                Shot("gameplay-hold-to-retry", 300, () => { });
                snapshotSteps.Add((null, 300, () => LetGoOfHold(Key.Tilde)));
                snapshotSteps.Add((null, 300, () =>
                {
                    skinManager.InstantPause.Value = true;
                    PressKey(Key.Escape);
                }));
                Shot("gameplay-pause-menu", 600, () => LiftKey(Key.Escape));
                snapshotSteps.Add((null, 300, () => PressKey(Key.Escape)));
                snapshotSteps.Add((null, 300, () =>
                {
                    LiftKey(Key.Escape);
                    if (paused) Console.WriteLine("[WARN] ERR_SNAPSHOT_PAUSE: Esc did not resume the paused play");
                    if (currentScreen is ScreenState.Gameplay or ScreenState.Results) ReturnToSongSelect();
                    if (modManager.IsModActive("autoplay") != autoplayWasOn) modManager.ToggleMod("autoplay");
                    skinManager.InstantPause.Value = savedInstantPause;
                    skinManager.PauseHoldMs.Value = savedPauseHold;
                    skinManager.RetryHoldMs.Value = savedRetryHold;
                }));
            }

            // The pause and retry rows at the top of the gameplay settings, with the keyboard focus on the first.
            SettingsShot("light-gameplay-hold-time", ThemeMode.Light, () =>
            {
                settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay());
                focusVisibility.NoteKey(Key.Down);
            });
            // Instant pause on: the pause hold row is dimmed, the retry hold row is not.
            SettingsShot("light-gameplay-instant-pause", ThemeMode.Light, () =>
            {
                focusVisibility.NotePointerPress();
                skinManager.InstantPause.Value = true;
                settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay());
            });
            snapshotSteps.Add((null, 0, () =>
            {
                CloseSettings();
                skinManager.InstantPause.Value = savedInstantPause;
                skinManager.InterfaceMode.Value = savedMode;
            }));

            // The free typing key: the unscored box open during a play (the key and the characters go through the input queue as a
            // window's do) in dark and light mode, then wrapped onto a second line; and its settings row on the page in its three
            // states (None, waiting with the refused-key remark, bound) and in the sidebar while it waits. Last, so the shots above
            // keep their names and numbers. Every group puts back what it changed.
            const Key freeTypingShotKey = Key.F2;
            var savedFreeTypingKey = skinManager.FreeTypingKey.Value;
            var (freeSet, freeDiff) = FirstChart(d => d.TypingSections.Count == 0 && d.Notes.Count >= 100);
            if (freeSet != null && freeDiff != null)
            {
                double freePlayAt = FirstNoteMs(freeDiff) + 6000;
                void StrikeFreeTypingKey()
                {
                    inputQueue.EnqueueKey(freeTypingShotKey, true, ModifierKeys.None, NowMs());
                    inputQueue.EnqueueKey(freeTypingShotKey, false, ModifierKeys.None, NowMs());
                }
                void TypeFreeText(string characters)
                {
                    foreach (char c in characters) inputQueue.EnqueueText(c, NowMs());
                }
                snapshotSteps.Add((null, 600, () =>
                {
                    ResetFocusScene();
                    if (modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                    skinManager.InterfaceMode.Value = ThemeMode.Dark;
                    skinManager.FreeTypingKey.Value = freeTypingShotKey;
                    StartGameplay(freeSet, freeDiff);
                    leadIn?.StartAt(freePlayAt);
                }));
                snapshotSteps.Add((null, 150, StrikeFreeTypingKey));
                snapshotSteps.Add((null, 150, () => TypeFreeText("hello there")));
                Shot("gameplay-free-typing-dark", 300, () => { });
                Shot("gameplay-free-typing-light", 600, () => skinManager.InterfaceMode.Value = ThemeMode.Light);
                snapshotSteps.Add((null, 150, () =>
                {
                    skinManager.InterfaceMode.Value = ThemeMode.Dark;
                    TypeFreeText(" while the music keeps going and the box wraps");
                }));
                Shot("gameplay-free-typing-wrapped", 600, () => { });
                // Far more text than the band holds: the box keeps its size and shows the last lines with the caret, the older ones scrolled out.
                snapshotSteps.Add((null, 150, () => TypeFreeText(string.Concat(Enumerable.Repeat(" and the text keeps on going without a limit", 12)))));
                Shot("gameplay-free-typing-scrolled", 600, () => { });
                snapshotSteps.Add((null, 300, () =>
                {
                    if (currentScreen is ScreenState.Gameplay or ScreenState.Results) ReturnToSongSelect();
                    if (modManager.IsModActive("autoplay") != autoplayWasOn) modManager.ToggleMod("autoplay");
                    skinManager.FreeTypingKey.Value = savedFreeTypingKey;
                    skinManager.InterfaceMode.Value = savedMode;
                }));
            }

            string freeTypingRow = Texts.Settings.FreeTypingKey();
            SettingsShot("light-free-typing-key-none", ThemeMode.Light, () =>
            {
                skinManager.FreeTypingKey.Value = null;
                settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay());
                settingsScreen.BeginKeyCapture(freeTypingRow);
                settingsScreen.CancelKeyCapture();
                focusVisibility.NoteKey(Key.Down);
            });
            SettingsShot("light-free-typing-key-waiting", ThemeMode.Light, () =>
            {
                skinManager.FreeTypingKey.Value = null;
                settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay());
                settingsScreen.BeginKeyCapture(freeTypingRow);
                settingsScreen.HandleCapturedKey(Key.A);
                focusVisibility.NoteKey(Key.Down);
            });
            SettingsShot("dark-free-typing-key-bound", ThemeMode.Dark, () =>
            {
                settingsScreen.CancelKeyCapture();
                skinManager.FreeTypingKey.Value = freeTypingShotKey;
                settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay());
                settingsScreen.BeginKeyCapture(freeTypingRow);
                settingsScreen.CancelKeyCapture();
                focusVisibility.NoteKey(Key.Down);
            });
            snapshotSteps.Add((null, 0, () =>
            {
                settingsScreen.CancelKeyCapture();
                CloseSettings();
                skinManager.FreeTypingKey.Value = savedFreeTypingKey;
                skinManager.InterfaceMode.Value = savedMode;
            }));
            SidebarShot("light-free-typing-key-waiting", ThemeMode.Light, true, () =>
            {
                skinManager.FreeTypingKey.Value = freeTypingShotKey;
                settingsSidebar.SelectSection(Texts.Settings.SectionDuringPlay());
                settingsSidebar.BeginKeyCapture(freeTypingRow);
                settingsSidebar.HandleCapturedKey(Key.A);
            });
            snapshotSteps.Add((null, 0, () =>
            {
                settingsSidebar.CancelKeyCapture();
                skinManager.FreeTypingKey.Value = savedFreeTypingKey;
            }));

            // The background colour: its row on the settings page (light and dark), the two dim rows with it, and while its hex is
            // typed, its row in the sidebar, then gameplay over a chart with an image at five dim values. After the shots above, so
            // they keep their names and numbers; each group's last step puts the colour, the dim and the screens back.
            string BackgroundColourRow = Texts.Settings.BackdropColour();
            const string ShotBackgroundColour = "#1A1A2E";
            string savedBackgroundColour = skinManager.BackgroundColour.Value;
            double savedBackgroundDim = skinManager.BackgroundDim.Value;
            void FocusBackgroundColourRow(Func<string?> focused, Action<Key> press)
            {
                focusVisibility.NoteKey(Key.Down);
                for (int i = 0; i < 8 && focused() != BackgroundColourRow; i++) press(Key.Down);
            }
            void RestoreBackground()
            {
                skinManager.BackgroundColour.Value = savedBackgroundColour;
                skinManager.BackgroundDim.Value = savedBackgroundDim;
            }
            foreach (var mode in new[] { ThemeMode.Light, ThemeMode.Dark })
            {
                SettingsShot($"{(mode == ThemeMode.Light ? "light" : "dark")}-background-colour", mode, () =>
                {
                    skinManager.BackgroundColour.Value = ShotBackgroundColour;
                    settingsScreen.SelectSection(Texts.Settings.SectionMenuLook());
                    FocusBackgroundColourRow(() => settingsScreen.FocusedRow, key => settingsScreen.HandleKey(key, ModifierKeys.None));
                });
            }
            // Both dim rows and the colour row together, with no focus ring.
            SettingsShot("light-appearance-dims-and-colour", ThemeMode.Light, () =>
            {
                skinManager.BackgroundColour.Value = ShotBackgroundColour;
                settingsScreen.SelectSection(Texts.Settings.SectionMenuLook());
                focusVisibility.NotePointerPress();
            });
            SettingsShot("light-background-colour-typing", ThemeMode.Light, () =>
            {
                skinManager.BackgroundColour.Value = ShotBackgroundColour;
                settingsScreen.SelectSection(Texts.Settings.SectionMenuLook());
                focusVisibility.NoteKey(Key.Down);
                settingsScreen.EditColour(BackgroundColourRow);
                TypeInto(settingsScreen, "#2B1B3F");
            });
            snapshotSteps.Add((null, 0, () =>
            {
                if (settingsScreen.IsEditingNumber) settingsScreen.HandleKey(Key.Escape, ModifierKeys.None);
                CloseSettings();
                RestoreBackground();
                focusVisibility.NotePointerPress();
                skinManager.InterfaceMode.Value = savedMode;
                if (galleryMode is { } restoredMode) gallery.Mode = restoredMode;
                if (galleryAccent is { } restoredAccent) gallery.Accent = restoredAccent;
            }));
            SidebarShot("light-background-colour", ThemeMode.Light, true, () =>
            {
                skinManager.BackgroundColour.Value = ShotBackgroundColour;
                settingsSidebar.SelectSection(Texts.Settings.SectionMenuLook());
                FocusBackgroundColourRow(() => settingsSidebar.FocusedRow, key => settingsSidebar.HandleKey(key, ModifierKeys.None));
            });
            snapshotSteps.Add((null, 0, RestoreBackground));
            // Archive sets leave BackgroundFilePath null until StartGameplay unpacks media (thumbnail extraction runs asynchronously).
            var (backgroundSet, backgroundDiff) = FirstChart(d =>
                FirstNoteMs(d) <= 8000
                && (d.BackgroundFilePath ?? d.BackgroundEntryName ?? d.ParentSet?.BackgroundFilePath ?? d.ParentSet?.BackgroundEntryName) != null);
            if (backgroundSet != null && backgroundDiff != null)
            {
                snapshotSteps.Add((null, 400, () =>
                {
                    ResetFocusScene();
                    skinManager.BackgroundColour.Value = ShotBackgroundColour;
                    if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                    StartGameplay(backgroundSet, backgroundDiff);
                    leadIn?.StartAt(FirstNoteMs(backgroundDiff) - 200);
                }));
                foreach (int dim in new[] { 0, 25, 50, 75, 100 })
                    Shot($"gameplay-background-dim-{dim}", 700, () => skinManager.BackgroundDim.Value = dim);
                snapshotSteps.Add((null, 300, () =>
                {
                    if (currentScreen is ScreenState.Gameplay or ScreenState.Results) ReturnToSongSelect();
                    if (modManager.IsModActive("autoplay") != autoplayWasOn) modManager.ToggleMod("autoplay");
                    RestoreBackground();
                }));
            }

            // The OD override: its row in the mod menu with the mod off, on and being typed in, and the row's absence in Rhythm Rating
            // mode; then song select and the results of a short play with it active. Last, so the shots above keep their names and
            // numbers. Each group ends by putting the rating mode, the mods and the override back.
            bool savedOfficial = skinManager.ShowOfficialRatings.Value;
            void RestoreOdOverride()
            {
                if (currentScreen is ScreenState.Gameplay or ScreenState.Results) ReturnToSongSelect();
                ResetFocusScene();
                modManager.SetOd(OdOverrideMod.DefaultValue);
                skinManager.ShowOfficialRatings.Value = savedOfficial;
                skinManager.InterfaceMode.Value = savedMode;
            }
            void OdModsShot(string name, bool official, Action choose) => Shot($"game-mods-od-{name}", 900, () =>
            {
                ResetFocusScene();
                skinManager.ShowOfficialRatings.Value = official;
                choose();
                modSelect.Open();
            });
            OdModsShot("off", official: true, () => { });
            // 10.5 gives the widest chip the row can show; the row is focused, so the hint strip offers "→ Edit OD".
            Shot("game-mods-od-on", 900, () =>
            {
                ResetFocusScene();
                skinManager.ShowOfficialRatings.Value = true;
                modManager.SetOd(10.5);
                modManager.ToggleMod(OdOverrideMod.Id);
                modSelect.Open();
                FocusKey(Key.Down, times: 5);
            });
            // Down past the five mods above the row, then Right starts the field with its value selected, and a value is typed over it.
            snapshotSteps.Add((null, 200, () =>
            {
                ResetFocusScene();
                skinManager.ShowOfficialRatings.Value = true;
                modManager.SetOd(10.5);
                modManager.ToggleMod(OdOverrideMod.Id);
                modSelect.Open();
                FocusKey(Key.Down, times: 5);
                FocusKey(Key.Right);
            }));
            snapshotSteps.Add((null, 200, () =>
            {
                foreach (char c in "8.7") inputQueue.EnqueueText(c, NowMs());
            }));
            Shot("game-mods-od-typing", 600, () => { });
            OdModsShot("rr", official: false, () => modManager.ToggleMod(OdOverrideMod.Id));
            snapshotSteps.Add((null, 0, RestoreOdOverride));

            // Song select with the override at 8.5: every chart is rated at it (the stars, the details tile's OD).
            Shot("game-od-song-select", 1500, () =>
            {
                ResetFocusScene();
                skinManager.ShowOfficialRatings.Value = true;
                modManager.SetOd(8.5);
                modManager.ToggleMod(OdOverrideMod.Id);
                // Visual snapshots rate everything here instead of in the background, so no shot depends on how far the background got.
                foreach (var set in loadedBeatmaps)
                {
                    foreach (var difficulty in set.Difficulties) odRatings.RateNow(difficulty);
                }
            });
            snapshotSteps.Add((null, 0, RestoreOdOverride));

            // The results of a short autoplay play, from the start to the last note, judged at OD 10.5: the chip and the pp.
            var (odPlaySet, odPlayDiff) = FirstChart(d => d.Notes.Count >= 20 && GameplayTimeline.EndOf(d.Notes, d.TypingSections) <= TimeSpan.FromSeconds(14));
            if (odPlaySet != null && odPlayDiff != null && GameplayTimeline.EndOf(odPlayDiff.Notes, odPlayDiff.TypingSections) is TimeSpan odPlayEnd)
            {
                Shot("game-od-results", leadInMs + odPlayEnd.TotalMilliseconds + 600 + ResultsDelayMs + ResultsFadeOutMs + ResultsFadeInMs + 800, () =>
                {
                    ResetFocusScene();
                    skinManager.ShowOfficialRatings.Value = true;
                    modManager.SetOd(10.5);
                    modManager.ToggleMod(OdOverrideMod.Id);
                    if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                    StartGameplay(odPlaySet, odPlayDiff);
                });
                snapshotSteps.Add((null, 300, () =>
                {
                    RestoreOdOverride();
                    if (modManager.IsModActive("autoplay") != autoplayWasOn) modManager.ToggleMod("autoplay");
                }));
            }

            // Rhythm Judge and OD override in both places: Settings > Timing in Rhythm Rating mode (the OD rows dimmed) and in official mode
            // (the Rhythm Judge row dimmed, and the value row while the override is off), then the mod menu in Rhythm Rating mode with its
            // Rhythm Judge row focused. Last, so the shots above keep their names and numbers.
            SettingsShot("timing-od-rr", ThemeMode.Light, () =>
            {
                skinManager.ShowOfficialRatings.Value = false;
                settingsScreen.SelectSection(Texts.Settings.SectionTiming());
            });
            SettingsShot("timing-od-official", ThemeMode.Light, () =>
            {
                skinManager.ShowOfficialRatings.Value = true;
                settingsScreen.SelectSection(Texts.Settings.SectionTiming());
            });
            snapshotSteps.Add((null, 0, RestoreOdOverride));
            Shot("game-mods-judge-focused", 900, () =>
            {
                ResetFocusScene();
                skinManager.ShowOfficialRatings.Value = false;
                modSelect.Open();
                // Down past the five mods above the row.
                FocusKey(Key.Down, times: 5);
            });
            // The same row with its list open, Enter having opened it on the current level.
            Shot("game-mods-judge-list-open", 900, () =>
            {
                ResetFocusScene();
                skinManager.ShowOfficialRatings.Value = false;
                modSelect.Open();
                FocusKey(Key.Down, times: 5);
                FocusKey(Key.Enter);
            });
            snapshotSteps.Add((null, 0, RestoreOdOverride));

            // Typing sections that follow one another closely. The charts have a single typing section, so the sections of these
            // groups are made up and swapped into the chart for the group, then put back. A long fade shows what the rules keep
            // apart: the later box waits for the section being typed, and only one box and one judgment show. A section finished in
            // under half a second shows no speed; a longer one shows it. Last, so the shots above keep their names and numbers.
            var (shortSet, shortDiff) = FirstChart(d => d.TypingSections.Count > 0);
            if (shortSet != null && shortDiff != null)
            {
                const double shortAt = 20000;
                var chartSections = shortDiff.TypingSections;
                var chartNotes = shortDiff.Notes;
                int savedShortFade = skinManager.TypingFadeMs.Value;
                bool savedHidePerfect = skinManager.HidePerfectJudgments.Value;
                // The chart's own notes would judge all through a shot and take the top indicator's place from the typing judgment
                // (the two share it), so the group plays a single note: at noteAtMs, or ten minutes on when it is null.
                void StartShortPlay(double chartMs, bool autoplayOn, double? noteAtMs, params (string Text, double Start, double End)[] sections)
                {
                    ResetFocusScene();
                    shortDiff.TypingSections = sections
                        .Select(s => new TypingSection { Text = s.Text, StartTime = ChartTime.FromMilliseconds(s.Start), EndTime = ChartTime.FromMilliseconds(s.End) })
                        .ToList();
                    shortDiff.Notes = new List<HitNote> { new HitNote { Key = "d", StartTime = ChartTime.FromMilliseconds(noteAtMs ?? shortAt + 600_000), TypeString = "tap" } };
                    skinManager.TypingFadeMs.Value = 1500;
                    // The autoplay's completions are Marvelous, whose word is hidden unless it is shown.
                    skinManager.ShowMarvelousJudgments.Value = true;
                    if (modManager.IsModActive("autoplay") != autoplayOn) modManager.ToggleMod("autoplay");
                    StartGameplay(shortSet, shortDiff);
                    leadIn?.StartAt(chartMs);
                }
                void LeaveShortPlay()
                {
                    if (currentScreen is ScreenState.Gameplay or ScreenState.Results) ReturnToSongSelect();
                    if (modManager.IsModActive("autoplay") != autoplayWasOn) modManager.ToggleMod("autoplay");
                    shortDiff.TypingSections = chartSections;
                    skinManager.TypingFadeMs.Value = savedShortFade;
                    skinManager.ShowMarvelousJudgments.Value = savedShowMarvelous;
                    skinManager.HidePerfectJudgments.Value = savedHidePerfect;
                }

                // Two sections of 2.5 s, one after the other, nobody typing: the first stays whole while the second waits, though
                // the fade is long enough to have shown it already; then the second shows alone, the first one's judgment above it.
                snapshotSteps.Add((null, 500, () => StartShortPlay(shortAt + 700, false, null,
                    ("hello there", shortAt, shortAt + 2500), ("and then this", shortAt + 2500, shortAt + 5000))));
                Shot("gameplay-typing-short-follow", 300, () => { });
                Shot("gameplay-typing-short-switched", 1150, () => { });
                snapshotSteps.Add((null, 300, LeaveShortPlay));

                // Four characters, which the autoplay types at 8 a second: done in 0.375 s, so the judgment shows without a speed.
                // The play starts 0.5 s before the last character, so the shot comes 0.3 s after it.
                snapshotSteps.Add((null, 500, () => StartShortPlay(shortAt - 125, true, null, ("good", shortAt, shortAt + 3000))));
                Shot("gameplay-typing-no-speed", 300, () => { });
                snapshotSteps.Add((null, 300, LeaveShortPlay));

                // Twenty-two characters, done in 2.625 s: the judgment shows with its speed (101 WPM).
                snapshotSteps.Add((null, 500, () => StartShortPlay(shortAt + 2125, true, null, ("type this sentence now", shortAt, shortAt + 6000))));
                Shot("gameplay-typing-speed", 300, () => { });
                snapshotSteps.Add((null, 300, LeaveShortPlay));

                // A section typed 8 characters of 11 by hand times out as Bad when the next one starts: the next box shows alone, with
                // the Bad of the timed-out section above it.
                snapshotSteps.Add((null, 500, () => StartShortPlay(shortAt + 1100, false, null,
                    ("hello there", shortAt, shortAt + 2500), ("and then this", shortAt + 2500, shortAt + 5000))));
                snapshotSteps.Add((null, 1200, () =>
                {
                    foreach (char c in "hello th") inputQueue.EnqueueText(c, NowMs());
                }));
                Shot("gameplay-typing-judgment-over-next", 0, () => { });
                snapshotSteps.Add((null, 300, LeaveShortPlay));

                // Hide perfect judgments on: the Marvelous word of the section's completion is hidden, and its speed line shows alone.
                snapshotSteps.Add((null, 500, () =>
                {
                    skinManager.HidePerfectJudgments.Value = true;
                    StartShortPlay(shortAt + 2125, true, null, ("type this sentence now", shortAt, shortAt + 6000));
                }));
                Shot("gameplay-typing-speed-alone", 300, () => { });
                snapshotSteps.Add((null, 300, LeaveShortPlay));

                // The judgments are one stream: a section typed 3 characters of 4 by hand times out as Good at 1.5 s, and a note missed
                // a little later replaces that popup. The shot shows the Miss alone, the section's Good gone from under it.
                snapshotSteps.Add((null, 500, () => StartShortPlay(shortAt + 500, false, shortAt + 1450, ("good", shortAt, shortAt + 1500))));
                snapshotSteps.Add((null, 1000, () =>
                {
                    foreach (char c in "goo") inputQueue.EnqueueText(c, NowMs());
                }));
                Shot("gameplay-typing-judgment-replaced-by-note", 0, () => { });
                snapshotSteps.Add((null, 300, LeaveShortPlay));

                // The playfield keeps the colouring it built for the one-note list until it stops drawing, so the chart's own notes
                // go back only once the play has been left and a frame has passed.
                snapshotSteps.Add((null, 0, () => shortDiff.Notes = chartNotes));
            }

            // The colour picker over the settings page, the sidebar and the skin editor, last so the shots above keep their names and
            // numbers. Each shot opens its picker in its own step, after a step that drew the screen: a picker is placed by the
            // control the last frame drew. Each group ends by putting the colour, the mode, the theme and the screens back.
            const string PickerColour = "#FF6A3D";
            var savedPickerMode = skinManager.ColourPickerMode.Value;
            string? pickerEditorRoot = null;
            SkinEditorScreen? pickerEditor = null;
            void PickerScene(ThemeMode mode)
            {
                galleryMode ??= gallery.Mode;
                galleryAccent ??= gallery.Accent;
                gallery.IsOpen = false;
                gallery.SkinName = UiSkinLoader.DefaultName;
                gallery.Accent = AccentSource.Preset;
                skinManager.InterfaceMode.Value = mode;
                skinManager.BackgroundColour.Value = "#000000";
                notificationOverlay.DismissAll();
                focusVisibility.NotePointerPress();
            }
            void PickerPage(ThemeMode mode, bool keyboard)
            {
                PickerScene(mode);
                OpenSettings();
                settingsScreen.SelectSection(Texts.Settings.SectionMenuLook());
                if (keyboard) FocusBackgroundColourRow(() => settingsScreen.FocusedRow, key => settingsScreen.HandleKey(key, ModifierKeys.None));
            }
            void PickerEnd()
            {
                settingsScreen.CloseColourPicker();
                settingsSidebar.CloseColourPicker();
                pickerEditor?.CloseColourPicker();
                notificationOverlay.DismissAll();
                captureToasts = false;
                CloseSettings();
                CloseSettingsSidebar();
                skinEditor = gameEditor;
                skinEditorOpen = false;
                RestoreBackground();
                skinManager.ColourPickerMode.Value = savedPickerMode;
                skinManager.InterfaceMode.Value = savedMode;
                focusVisibility.NotePointerPress();
                if (galleryMode is { } restoredMode) gallery.Mode = restoredMode;
                if (galleryAccent is { } restoredAccent) gallery.Accent = restoredAccent;
            }
            // The pointer over the square's handle, so the shot shows the handle's hover look.
            Vector2 HandleOf(ColourPickerSnapshot look) => ColourPickerLayout.SquareHandle(look.Origin, look.Saturation, look.Brightness);
            void TypeHex(Action<char> type)
            {
                foreach (char character in "808080") type(character);
            }

            void PickerPageShot(string name, ThemeMode mode, bool keyboard, Action enter)
            {
                snapshotSteps.Add((null, 500, () => PickerPage(mode, keyboard)));
                StillShot(name, 1200, enter);
                snapshotSteps.Add((null, 0, PickerEnd));
            }
            // Opens the page's picker on black and takes it to the picker colour by typing its hex, so the old half of the swatch pair
            // shows black; Tab then ends the typing and the pointer rests on the square's handle.
            void PickBlackToOrange()
            {
                settingsScreen.OpenColourPicker(BackgroundColourRow, editHex: true);
                foreach (char character in PickerColour) settingsScreen.HandleText(character);
                settingsScreen.HandleKey(Key.Tab, ModifierKeys.None);
                settingsScreen.PointerMoved(HandleOf(settingsScreen.ColourPickerLook!), NowMs());
            }
            PickerPageShot("colour-picker-settings", ThemeMode.Light, false, PickBlackToOrange);
            PickerPageShot("colour-picker-mode-list", ThemeMode.Light, false, () =>
            {
                skinManager.BackgroundColour.Value = PickerColour;
                settingsScreen.OpenColourPicker(BackgroundColourRow, editHex: true);
                // Hex has the focus: Tab goes to the mode dropdown, Enter opens its list, and two Downs reach HSB.
                settingsScreen.HandleKey(Key.Tab, ModifierKeys.None);
                settingsScreen.HandleKey(Key.Enter, ModifierKeys.None);
                settingsScreen.HandleKey(Key.Down, ModifierKeys.None);
                settingsScreen.HandleKey(Key.Down, ModifierKeys.None);
            });
            PickerPageShot("colour-picker-keyboard-limit", ThemeMode.Light, true, () =>
            {
                // As a keyboard player: Enter opens it, Tab goes on to the mode and the first channel, 300 is more than a channel holds,
                // and Tab commits it with the limit's remark and moves to the next channel, which carries the focus ring.
                skinManager.BackgroundColour.Value = PickerColour;
                settingsScreen.HandleKey(Key.Enter, ModifierKeys.None);
                settingsScreen.HandleKey(Key.Tab, ModifierKeys.None);
                settingsScreen.HandleKey(Key.Tab, ModifierKeys.None);
                foreach (char character in "300") settingsScreen.HandleText(character);
                settingsScreen.HandleKey(Key.Tab, ModifierKeys.None);
            });
            PickerPageShot("colour-picker-gray-hue", ThemeMode.Light, false, () =>
            {
                skinManager.BackgroundColour.Value = PickerColour;
                skinManager.ColourPickerMode.Value = ColourPickerMode.Hsb;
                settingsScreen.OpenColourPicker(BackgroundColourRow, editHex: true);
                TypeHex(settingsScreen.HandleText);
            });
            PickerPageShot("colour-picker-dark", ThemeMode.Dark, false, PickBlackToOrange);

            // The skin editor's low Typing row: the picker opens to the left of it and keeps above the hint strip.
            snapshotSteps.Add((null, 500, () =>
            {
                PickerScene(ThemeMode.Light);
                pickerEditorRoot = Path.Combine(Path.GetTempPath(), "openrt-skin-picker-snapshot-" + Guid.NewGuid().ToString("N"));
                pickerEditor = BuildSkinEditorSnapshot(pickerEditorRoot);
                OpenSettings();
                skinEditor = pickerEditor;
                skinEditorOpen = true;
                pickerEditor.SelectPage(Texts.Skins.TypingPage());
            }));
            StillShot("colour-picker-editor", 1200, () =>
            {
                pickerEditor!.OpenColourPicker(Texts.Skins.TimebarTrackColour());
                pickerEditor.PointerMoved(HandleOf(pickerEditor.ColourPickerLook!));
            });
            snapshotSteps.Add((null, 0, () =>
            {
                PickerEnd();
                pickerEditor?.Dispose();
                pickerEditor = null;
                if (pickerEditorRoot != null && Directory.Exists(pickerEditorRoot))
                {
                    try
                    {
                        Directory.Delete(pickerEditorRoot, recursive: true);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        Console.WriteLine($"[WARN] ERR_SNAPSHOT_CLEANUP_FAILED: {pickerEditorRoot}: {ex.Message}");
                    }
                }
            }));

            // The sidebar: the picker opens to the right of its row, over the song select.
            snapshotSteps.Add((null, 500, () =>
            {
                PickerScene(ThemeMode.Light);
                CloseSettings();
                songSelectScreen.SetFocus(SongSelectFocus.List);
                OpenSettingsSidebar();
                settingsSidebar.SelectSection(Texts.Settings.SectionMenuLook());
            }));
            StillShot("colour-picker-sidebar", 1200, () =>
            {
                settingsSidebar.OpenColourPicker(BackgroundColourRow, editHex: true);
                foreach (char character in PickerColour) settingsSidebar.HandleText(character);
                settingsSidebar.HandleKey(Key.Tab, ModifierKeys.None);
                settingsSidebar.PointerMoved(HandleOf(settingsSidebar.ColourPickerLook!), NowMs());
            });
            snapshotSteps.Add((null, 0, PickerEnd));

            // The undo toast after a kept change on the page: black to the picker colour, typed into the picker's hex field.
            snapshotSteps.Add((null, 500, () =>
            {
                PickerPage(ThemeMode.Light, keyboard: false);
                skinManager.BackgroundColour.Value = "#000000";
            }));
            Shot("colour-picker-undo-toast", 900, () =>
            {
                captureToasts = true;
                settingsScreen.OpenColourPicker(BackgroundColourRow, editHex: true);
                foreach (char character in PickerColour) settingsScreen.HandleText(character);
                settingsScreen.HandleKey(Key.Enter, ModifierKeys.None);
            });
            snapshotSteps.Add((null, 0, PickerEnd));

            // Storyboard visuals and Player name rows at the bottom of Gameplay on the full page and in the sidebar.
            bool savedStoryboardVisuals = skinManager.StoryboardVisuals.Value;
            string savedPlayerName = skinManager.PlayerName.Value;
            SettingsShot("light-formats-default", ThemeMode.Light, () =>
            {
                skinManager.StoryboardVisuals.Value = true;
                skinManager.PlayerName.Value = "";
                focusVisibility.NotePointerPress();
                settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay());
                settingsScreen.EditText(Texts.Settings.PlayerName());
                settingsScreen.HandleKey(Key.Escape, ModifierKeys.None);
            });
            SettingsShot("light-player-name-editing", ThemeMode.Light, () =>
            {
                skinManager.StoryboardVisuals.Value = false;
                skinManager.PlayerName.Value = "";
                focusVisibility.NoteKey(Key.Enter);
                settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay());
                settingsScreen.EditText(Texts.Settings.PlayerName());
                TypeInto(settingsScreen, "Mira");
            });
            snapshotSteps.Add((null, 0, () =>
            {
                if (settingsScreen.IsEditingText) settingsScreen.HandleKey(Key.Escape, ModifierKeys.None);
                CloseSettings();
                focusVisibility.NotePointerPress();
                skinManager.StoryboardVisuals.Value = savedStoryboardVisuals;
                skinManager.PlayerName.Value = savedPlayerName;
                skinManager.InterfaceMode.Value = savedMode;
                if (galleryMode is { } restoredMode) gallery.Mode = restoredMode;
                if (galleryAccent is { } restoredAccent) gallery.Accent = restoredAccent;
            }));
            SidebarShot("dark-formats", ThemeMode.Dark, false, () =>
            {
                skinManager.StoryboardVisuals.Value = true;
                skinManager.PlayerName.Value = "Mira";
                settingsSidebar.SelectSection(Texts.Settings.SectionDuringPlay());
                settingsSidebar.EditText(Texts.Settings.PlayerName());
                settingsSidebar.HandleKey(Key.Escape, ModifierKeys.None);
            });
            snapshotSteps.Add((null, 0, () =>
            {
                skinManager.StoryboardVisuals.Value = savedStoryboardVisuals;
                skinManager.PlayerName.Value = savedPlayerName;
            }));

            // Stage 3 VSRG and ruleset shots, appended last so every earlier Typing shot keeps its name, number, and pixels.
            List<BeatmapSet>? stage3SavedLibrary = null;
            BeatmapSet? stage3SavedSet = null;
            BeatmapDifficulty? stage3SavedDiff = null;
            string? stage3VsrgEditorRoot = null;
            SkinEditorScreen? stage3VsrgEditor = null;
            string? stage3RulesetRoot = null;
            var gameRulesetManager = rulesetManager;
            var gameRulesetCompare = rulesetCompare;
            var gameRulesetEditor = rulesetEditor;
            RulesetEntry? stage3CustomRuleset = null;
            var stage3Set4k = BuildSyntheticVsrgSnapshotSet("Midnight Pulse", "4K Hyper", keyCount: 4, scratchMask: 0UL);
            var stage3Set7k = BuildSyntheticVsrgSnapshotSet("Skyline Cascade", "7K Another", keyCount: 7, scratchMask: 0UL);
            var stage3Set8k = BuildSyntheticVsrgSnapshotSet("Turntable Horizon", "7K+1 Another", keyCount: 8, scratchMask: 1UL << 0);

            StillShot("vsrg-4k-song-select", 1200, () =>
            {
                ResetFocusScene();
                CloseRulesetScreens();
                stage3SavedLibrary ??= loadedBeatmaps.ToList();
                stage3SavedSet ??= chartList.SelectedSet;
                stage3SavedDiff ??= chartList.SelectedDifficulty;
                loadedBeatmaps = stage3SavedLibrary.Concat(new[] { stage3Set4k, stage3Set7k, stage3Set8k }).ToList();
                keymodeTabs.Rebuild(loadedBeatmaps);
                keymodeTabs.SelectKeymode(KeymodeKey.Vsrg(4));
                ApplyActiveKeymodeSwitch();
                chartList.Select(stage3Set4k, stage3Set4k.Difficulties[0]);
                songSelectScreen.Reset();
            });
            snapshotSteps.Add((null, 0, () =>
            {
                if (stage3SavedLibrary == null) return;
                loadedBeatmaps = stage3SavedLibrary;
                stage3SavedLibrary = null;
                keymodeTabs.Rebuild(loadedBeatmaps, stage3SavedDiff == null ? null : PlayKeymodeOf(stage3SavedDiff));
                PublishKeymodeTabSnapshot();
                modManager.ActiveMode = keymodeTabs.ActiveMode;
                RefreshSongSelectRulesetSnapshot();
                if (keymodeTabs.ActiveKeymode is KeymodeKey restoredKm)
                {
                    var context = new SearchContext { DateAddedOf = dateAdded.Get, RatingOf = d => shownRatings.Of(d).SearchValue };
                    var found = ChartSearch.Run("", searchSort, loadedBeatmaps, context, restoredKm, keymodeTabs.Choices);
                    chartList.PopulateFiltered(found.Select(f => (f.Set, f.Difficulties)), chooses: true);
                    searchMatches = found.Sum(f => f.Difficulties.Count);
                    listedBySearch = true;
                    if (stage3SavedSet != null && stage3SavedDiff != null && keymodeTabs.Choices.Shows(restoredKm, stage3SavedDiff))
                        chartList.Select(stage3SavedSet, stage3SavedDiff);
                }
                else
                {
                    chartList.PopulateBeatmaps(loadedBeatmaps, stage3SavedDiff);
                }
                songSelectScreen.Reset();
            }));

            Shot("vsrg-7k-playfield", 600, () =>
            {
                ResetFocusScene();
                CloseRulesetScreens();
                if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                StartGameplay(stage3Set7k, stage3Set7k.Difficulties[0]);
                leadIn?.StartAt(1850.0);
            });
            Shot("vsrg-8k-playfield", 600, () =>
            {
                ResetFocusScene();
                CloseRulesetScreens();
                if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                StartGameplay(stage3Set8k, stage3Set8k.Difficulties[0]);
                leadIn?.StartAt(1850.0);
            });
            snapshotSteps.Add((null, 300, () =>
            {
                if (currentScreen is ScreenState.Gameplay or ScreenState.Results) ReturnToSongSelect();
                if (modManager.IsModActive("autoplay") != autoplayWasOn) modManager.ToggleMod("autoplay");
            }));

            StillShot("vsrg-skin-editor", 1200, () =>
            {
                ResetFocusScene();
                CloseRulesetScreens();
                galleryMode ??= gallery.Mode;
                galleryAccent ??= gallery.Accent;
                gallery.IsOpen = false;
                gallery.SkinName = UiSkinLoader.DefaultName;
                gallery.Accent = AccentSource.Preset;
                skinManager.InterfaceMode.Value = ThemeMode.Light;
                if (stage3VsrgEditor == null)
                {
                    stage3VsrgEditorRoot = Path.Combine(Path.GetTempPath(), "openrt-vsrg-skin-snapshot-" + Guid.NewGuid().ToString("N"));
                    stage3VsrgEditor = BuildVsrgSkinEditorSnapshot(stage3VsrgEditorRoot);
                }
                OpenSettings();
                skinEditor = stage3VsrgEditor;
                skinEditorOpen = true;
                stage3VsrgEditor.SelectPage(Texts.Skins.LaneColoursPage());
            });

            void EnsureStage3RulesetScreens()
            {
                if (stage3RulesetRoot != null) return;
                stage3RulesetRoot = Path.Combine(Path.GetTempPath(), "openrt-ruleset-snapshot-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(stage3RulesetRoot);
                var snapLib = new RulesetLibrary(stage3RulesetRoot);
                stage3CustomRuleset = snapLib.Clone(RulesetLibrary.IdVsrgContinuousJ4, "VSRG Custom J4");
                rulesetCompare = new RulesetCompareScreen(snapLib, () => { }) { Visibility = focusVisibility };
                rulesetEditor = new RulesetEditorScreen(new RulesetEditorEnvironment(snapLib, skinManager.ColourPickerMode), () => { }) { Visibility = focusVisibility };
                rulesetManager = new RulesetManagerScreen(new RulesetManagerEnvironment(
                    snapLib,
                    () => GameMode.Vsrg,
                    mode => mode == GameMode.Vsrg ? RulesetLibrary.IdVsrgRhythmJudge : RulesetLibrary.IdTypingRhythmJudge,
                    (_, _) => { },
                    () => false,
                    (_, _) => { }), () => { })
                {
                    Visibility = focusVisibility
                };
            }
            StillShot("ruleset-manager", 1200, () =>
            {
                ResetFocusScene();
                skinManager.InterfaceMode.Value = ThemeMode.Light;
                EnsureStage3RulesetScreens();
                rulesetEditor.Close();
                rulesetCompare.Close();
                rulesetManager.Open(RulesetModeFilter.All);
            });
            StillShot("ruleset-editor", 1200, () =>
            {
                ResetFocusScene();
                skinManager.InterfaceMode.Value = ThemeMode.Light;
                EnsureStage3RulesetScreens();
                rulesetCompare.Close();
                rulesetManager.Close();
                if (stage3CustomRuleset != null)
                {
                    rulesetEditor.Open(stage3CustomRuleset.Id);
                    rulesetEditor.SelectSpoke(RulesetEditorSpoke.TimingWindows);
                }
            });
            StillShot("ruleset-compare", 1200, () =>
            {
                ResetFocusScene();
                skinManager.InterfaceMode.Value = ThemeMode.Light;
                EnsureStage3RulesetScreens();
                rulesetEditor.Close();
                rulesetManager.Close();
                rulesetCompare.Open(RulesetLibrary.IdVsrgContinuousJ4, RulesetLibrary.IdVsrgTimedOd9);
            });
            snapshotSteps.Add((null, 0, () =>
            {
                CloseRulesetScreens();
                rulesetManager = gameRulesetManager;
                rulesetCompare = gameRulesetCompare;
                rulesetEditor = gameRulesetEditor;
                CloseSettings();
                skinEditor = gameEditor;
                skinManager.InterfaceMode.Value = savedMode;
                if (galleryMode is { } restoredMode) gallery.Mode = restoredMode;
                if (galleryAccent is { } restoredAccent) gallery.Accent = restoredAccent;
                stage3VsrgEditor?.Dispose();
                foreach (string? tempDir in new[] { stage3VsrgEditorRoot, stage3RulesetRoot })
                {
                    if (tempDir != null && Directory.Exists(tempDir))
                    {
                        try { Directory.Delete(tempDir, recursive: true); }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            Console.WriteLine($"[WARN] ERR_SNAPSHOT_CLEANUP_FAILED: {tempDir}: {ex.Message}");
                        }
                    }
                }
            }));

            // The settings over a paused play, last, so the shots above keep their names and numbers.
            AddSettingsOverPlayShots(StillShot, ResetFocusScene);

            snapshotSteps.Add((null, 300, () =>
            {
                LogSettleSummary();
                uiAudit?.Write();
                isRunning = false;
            }));
        }

        /// <summary>
        /// A skin editor over its own skins folder in <paramref name="root"/>, holding an invented skin that colors each key one
        /// by one and a few dated backups of it; it never picks a file.
        /// </summary>
        private static SkinEditorScreen BuildSkinSafetySnapshot(string root)
        {
            var manager = new SkinManager(Path.Combine(root, "Skins"));
            string folder = Path.Combine(manager.SkinsDirectory, "Neon per-key");
            Directory.CreateDirectory(folder);

            var keys = SkinEditSession.KeyRows.SelectMany(row => row.Select(ch => ch.ToString())).ToList();
            string Table(Func<int, string> colour) => string.Join(", ", keys.Select((key, i) => $"\"{key}\": \"{colour(i)}\""));
            string fills = Table(i => $"#{20 + i * 3:X2}{24 + i * 2:X2}{60 + i * 5:X2}");
            string pressed = Table(i => $"#{200 - i * 3:X2}{70 + i * 2:X2}{140 + i * 3:X2}");
            File.WriteAllText(Path.Combine(folder, SkinFile.FileName), $$"""
                {
                  "name": "Neon per-key",
                  "author": "Invented",
                  "colors": {
                    "keyColors": { {{fills}} },
                    "keyPressedColors": { {{pressed}} },
                    "border": "#7A6FF0",
                    "label": "#FFF3C4",
                    "labelSize": 24,
                    "keyBorderThickness": 3,
                    "approachCircle": "#FFD166"
                  }
                }
                """);
            if (!manager.LoadSkinFromDirectory(folder)) throw new InvalidOperationException("ERR_SNAPSHOT_SKIN_EDITOR: the invented skin could not be loaded");

            foreach (var taken in new[]
                     {
                         new DateTime(2026, 10, 14, 10, 30, 0, DateTimeKind.Utc), new DateTime(2026, 10, 18, 17, 45, 52, DateTimeKind.Utc),
                         new DateTime(2026, 10, 19, 21, 3, 10, DateTimeKind.Utc), new DateTime(2026, 10, 20, 8, 12, 44, DateTimeKind.Utc)
                     })
            {
                SkinBackups.Create(folder, taken);
            }

            manager.SelectSkin("Neon per-key");
            var session = SkinEditSession.Open(manager)
                          ?? throw new InvalidOperationException("ERR_SNAPSHOT_SKIN_EDITOR: the invented skin could not be opened");
            var screen = new SkinEditorScreen(new SkinEditorEnvironment(manager, Path.Combine(root, "Exports"), () => false, (_, _) => { }), () => { });
            screen.Begin(session);
            return screen;
        }

        /// <summary>
        /// A skin editor over its own skins folder in <paramref name="root"/>, holding the "Custom skin" the editor makes for a
        /// built-in skin, changed to invented values with the editor's edits; it can export and import, but never picks a file.
        /// </summary>
        private static SkinEditorScreen BuildSkinEditorSnapshot(string root)
        {
            var manager = new SkinManager(Path.Combine(root, "Skins"));
            var session = SkinEditSession.Open(manager)
                          ?? throw new InvalidOperationException("ERR_SNAPSHOT_SKIN_EDITOR: the invented skin could not be made");

            string files = Path.Combine(root, "Files");
            Directory.CreateDirectory(files);
            string Make(string name)
            {
                string path = Path.Combine(files, name);
                File.WriteAllBytes(path, new byte[] { 0 });
                return path;
            }

            session.SetColour(SkinColourField.Key, Colour4.FromHex("#2B2D42"));
            session.SetOpacity(SkinColourField.Key, 0.9f);
            session.SetColour(SkinColourField.Border, Colour4.FromHex("#8D99AE"));
            session.SetBorderThickness(4);
            session.SetColour(SkinColourField.Pressed, Colour4.FromHex("#EF233C"));
            session.SetColour(SkinColourField.Label, Colour4.FromHex("#EDF2F4"));
            session.SetLabelSize(30);
            manager.KeyLabelSize.Value = 30f;
            session.SetNoteThickness(6);
            session.SetColour(SkinColourField.Approach, Colour4.FromHex("#4CC9F0"));
            session.SetColour(SkinColourField.HoldNote, Colour4.FromHex("#F72585"));
            session.SetColour(SkinColourField.HoldNoteActive, Colour4.FromHex("#FFBE0B"));
            session.SetSimultaneousNotes(true);
            session.SetColour(SkinColourField.Simultaneous, Colour4.FromHex("#FFD60A"));
            session.SetSnapColouring(true);
            session.SetSnapMode("forward");

            session.SetScope(KeyScope.Row);
            session.SelectKey("a");
            session.SetKeyColour(KeyMap.Key, Colour4.FromHex("#3A0CA3"));
            session.SetKeyColour(KeyMap.Border, Colour4.FromHex("#7209B7"));
            session.SetScope(KeyScope.Key);
            session.SelectKey("j");
            session.SetKeyColour(KeyMap.Key, Colour4.FromHex("#F72585"));
            session.SetKeyColour(KeyMap.Pressed, Colour4.FromHex("#4CC9F0"));
            session.SetKeyColour(KeyMap.Approach, Colour4.FromHex("#B5179E"));
            session.SelectKey("q");

            session.ChooseFile(SkinFileKind.Judgement, "perfect", Make("perfect.png"));
            session.SetJudgementScale("perfect", 1.2f);
            session.ChooseFile(SkinFileKind.Judgement, "miss", Make("miss.png"));
            session.ChooseFile(SkinFileKind.Sound, "hitsound", Make("tick.wav"));
            session.ChooseFile(SkinFileKind.Sound, "applause", Make("cheer.ogg"));
            session.ChooseFile(SkinFileKind.Hitsound, "soft-hitclap", Make("clap.ogg"));
            session.ChooseFile(SkinFileKind.Hitsound, "drum-hitnormal", Make("kick.wav"));

            var screen = new SkinEditorScreen(new SkinEditorEnvironment(manager, Path.Combine(root, "Exports"), () => false, (_, _) => { }), () => { });
            screen.Begin(session);
            return screen;
        }

        /// <summary>A VSRG skin editor over an isolated temporary skins folder for Stage 3 visual snapshots.</summary>
        private static SkinEditorScreen BuildVsrgSkinEditorSnapshot(string root)
        {
            var manager = new SkinManager(Path.Combine(root, "Skins"));
            var session = SkinEditSession.OpenVsrg(manager)
                          ?? throw new InvalidOperationException("ERR_SNAPSHOT_SKIN_EDITOR: the VSRG skin could not be opened");
            var screen = new SkinEditorScreen(new SkinEditorEnvironment(manager, Path.Combine(root, "Exports"), () => false, (_, _) => { }), () => { });
            screen.Begin(session);
            return screen;
        }

        /// <summary>Builds a deterministic in-memory VSRG chart set with taps, holds, and mines for visual snapshots.</summary>
        private static BeatmapSet BuildSyntheticVsrgSnapshotSet(string title, string diffName, int keyCount, ulong scratchMask)
        {
            var notes = new List<HitNote>();
            for (int i = 0; i < 40; i++)
            {
                double t = 1400.0 + i * 120.0;
                byte col = (byte)(i % keyCount);
                if (i % 7 == 2)
                {
                    notes.Add(new HitNote
                    {
                        Column = col,
                        StartTime = ChartTime.FromMilliseconds(t),
                        EndTime = ChartTime.FromMilliseconds(t + 360.0),
                        Duration = TimeSpan.FromMilliseconds(360.0),
                        TypeString = "hold"
                    });
                }
                else if (i % 9 == 5)
                {
                    notes.Add(new HitNote
                    {
                        Column = col,
                        StartTime = ChartTime.FromMilliseconds(t),
                        EndTime = ChartTime.FromMilliseconds(t),
                        TypeString = "mine"
                    });
                }
                else
                {
                    notes.Add(new HitNote
                    {
                        Column = col,
                        StartTime = ChartTime.FromMilliseconds(t),
                        EndTime = ChartTime.FromMilliseconds(t),
                        TypeString = "tap"
                    });
                }
            }

            var diff = new BeatmapDifficulty
            {
                Name = diffName,
                Mode = GameMode.Vsrg,
                KeyCount = keyCount,
                ScratchMask = scratchMask,
                OverallDifficulty = 8.0,
                StarRating = 4.2 + keyCount * 0.3,
                IsLoaded = true,
                TimingPoints = new List<TimingPoint> { new() { Time = ChartTime.FromMilliseconds(0), Bpm = 160.0 } },
                Notes = notes
            };
            var set = new BeatmapSet
            {
                Meta = new BeatmapMeta { ArtistName = "OpenRT", SongName = title, Mapper = "OpenRT", Bpm = 160.0, Language = "instrumental" },
                Difficulties = new List<BeatmapDifficulty> { diff }
            };
            diff.ParentSet = set;
            diff.Summarize();
            return set;
        }

        /// <summary>The first chart (of the first 40 sets) that <paramref name="wanted"/> accepts with its notes loaded, for gameplay snapshots.</summary>
        private (BeatmapSet? Set, BeatmapDifficulty? Difficulty) FirstChart(Func<BeatmapDifficulty, bool> wanted)
        {
            foreach (var set in loadedBeatmaps.Take(40))
            {
                foreach (var diff in set.Difficulties)
                {
                    if (RtmParser.LoadDifficulty(diff) && diff.Notes.Count > 0 && wanted(diff)) return (set, diff);
                }
            }
            return (null, null);
        }

        private static double FirstNoteMs(BeatmapDifficulty difficulty) => difficulty.Notes.Count == 0 ? 0 : difficulty.Notes.Min(n => n.StartTime).TotalMilliseconds;

        /// <summary>Raw chart time of an input event, before audio or release offsets are applied.</summary>
        private double RawEventTime(double eventTimestampMs, double frameStampMs)
        {
            return InputTiming.EventChartTime(masterClock.CurrentTime, masterClock.Rate, frameStampMs, Math.Max(eventTimestampMs, inputFloorMs));
        }

        /// <summary>Chart time of an input event, with the audio offset applied.</summary>
        private double JudgedEventTime(double rawChartMs) => rawChartMs - playfield.JudgementOffsetMs;

        private double ReleasedEventTime(double rawChartMs) => rawChartMs - releaseJudgementOffsetMs;

        private void AudioStep(double elapsedMs)
        {
            // Audio background health
        }

        private void CreateChartList()
        {
            // The tabs remember the chart chosen in each mode, and know it again in a library read afresh.
            chartList = new ChartList { Remembered = rows => keymodeTabs.ResolveSelection(PlayKeymodeOf(rows[0].Difficulty), rows) };
            chartList.OnDifficultySelected += (set, diff) =>
            {
                highlighted = new ChartListItem(set, diff);
                // Any new choice, by key, search or tab, ends a double click begun on another.
                songSelectScreen.ForgetDoubleClick();
                modManager.ActiveMode = diff.Mode;
                keymodeTabs.RememberSelection(set, diff);
                RefreshSongSelectRulesetSnapshot();
                // Visual snapshots switch at once so that each shot shows the state its step set up.
                if (snapshotDirectory != null && songSelectScreen.SynchronousArt) SwitchBeatmap(set, diff, false);
                else RequestPreview(set, diff);
            };

            chartList.OnStartGame += (set, diff) =>
            {
                StartGameplay(set, diff);
            };
        }

        /// <summary>
        /// A chart of the library before, as <paramref name="sets"/> has it: in the song at the same place, or in the
        /// newer copy that took the song's place. It is the one with the same notes, else the one of the same name, else any
        /// of the song, and one of another keymode only when the song has none of the same. The chart itself while its song
        /// is still in <paramref name="sets"/>, and null when there is none.
        /// </summary>
        private static ChartListItem? ReadAgain(List<BeatmapSet> sets, BeatmapSet? set, BeatmapDifficulty? difficulty)
        {
            if (set == null || difficulty == null) return null;
            if (sets.Contains(set)) return new ChartListItem(set, difficulty);
            string place = set.Place;
            if (place.Length == 0) return null;
            int number = set.Difficulties.IndexOf(difficulty);

            // Compared from the first to the last, so that each only decides between charts alike in those before it.
            (bool Keymode, bool Notes, bool Place, bool Name, bool SameSong, bool Number) Likeness(ChartListItem item) => (
                item.Difficulty.Keymode == difficulty.Keymode,
                item.Difficulty.ChartHash.Length > 0 && item.Difficulty.ChartHash == difficulty.ChartHash,
                item.Set.Place == place,
                item.Difficulty.Name == difficulty.Name,
                BeatmapSet.SameSong(item.Difficulty, difficulty),
                item.Set.Difficulties.IndexOf(item.Difficulty) == number);

            return sets
                .Where(song => song.Place == place || (set.SetKey.Length > 0 && song.SetKey == set.SetKey))
                .SelectMany(song => song.Difficulties, (song, chart) => new ChartListItem(song, chart))
                .Where(item => Likeness(item) is { Keymode: true } or { Notes: true } or { Name: true })
                .MaxBy(Likeness);
        }

        /// <summary>
        /// Reads the chart folders again (F5 or the refresh button in song select), for charts added or removed while the
        /// game runs. Unchanged archives come from the index, so a refresh of a large library takes about a second.
        /// </summary>
        private void RefreshLibrary()
        {
            if (libraryLoading) return;
            MenuClick.Ask();
            libraryRefreshRequested = true;
            DiscoverBeatmaps();
        }

        /// <summary>Starts importing files dropped onto the window, applies a finished import, and reloads the library when due (update thread).</summary>
        private void UpdateDroppedFiles()
        {
            if (dropImport is { IsCompleted: true } done && currentScreen == ScreenState.SongSelect)
            {
                dropImport = null;
                if (done.IsCompletedSuccessfully) ApplyDroppedFiles(done.Result);
                else Console.WriteLine($"[ERROR] ERR_DROP_IMPORT_FAILED: {done.Exception?.GetBaseException().Message}");
            }

            // A scan that still runs is stopped for the new one, so that a folder added or removed meanwhile counts at once.
            // What it has read is kept.
            if ((libraryReloadDue || osuLazerDue) && currentScreen == ScreenState.SongSelect)
            {
                bool onlyOsuLazer = !libraryReloadDue;
                libraryReloadDue = false;
                ReadLibrary(onlyOsuLazer);
            }

            UpdateSettingsImport();

            // Settings files go to the settings import at once; charts and skins wait in batches.
            while (droppedPaths.TryDequeue(out var dropped))
            {
                if (IsSettingsFile(dropped)) settingsFiles.Enqueue(dropped);
                else pendingDrops.Add(dropped);
            }

            // The next batch waits until this one's result is applied, so no result is ever replaced unread.
            if (pendingDrops.Count == 0 || dropImport != null) return;
            var paths = pendingDrops.ToList();
            pendingDrops.Clear();
            string charts = ChartLibrary.ImportDirectory(dataRoot);
            string skins = Path.Combine(dataRoot, "Skins");
            string storyboards = Path.Combine(dataRoot, "Storyboards");
            string rulesets = Path.Combine(dataRoot, RulesetLibrary.RulesetsFolderName);
            dropImport = Task.Run(() => FileDropImport.Import(paths, charts, skins, storyboards, rulesets));
        }

        private void ApplyDroppedFiles(List<DroppedFile> result)
        {
            foreach (var skin in result.Where(r => r.Kind == DropKind.Skin && r.Copied))
                skinEditor.ImportAround(() =>
                {
                    if (!skinManager.TryImportSkin(skin.Destination!, replace: true, out string? folder)) return null;
                    SkinImportSummary.Post(notificationOverlay, folder);
                    return folder;
                });
            if (result.Any(r => r.Kind == DropKind.Storyboard && r.Copied))
                DisposeActiveStoryboard();
            if (result.Any(r => r.Kind == DropKind.Ruleset && r.Copied))
            {
                rulesetManager?.Reload();
                rulesetCompare?.Reload();
                RefreshSongSelectRulesetSnapshot();
            }

            foreach (var problem in result.Where(r => r.Outcome is DropOutcome.Unreadable or DropOutcome.Failed).Take(3))
                notificationOverlay.Post(Texts.Import.FailureTitle(), DropImportWords.Refusal(problem), ToastType.Warning);
            if (result.Any(r => r.Outcome == DropOutcome.Unsupported))
                notificationOverlay.Post(Texts.Import.FailureTitle(), Texts.Import.FileKindUnsupported(), ToastType.Warning);

            string summary = DropImportWords.Summary(result);
            if (result.Any(r => r.Kind != DropKind.Other && r.Destination != null))
                notificationOverlay.Post(Texts.Import.NoticeTitle(), summary, ToastType.Success);

            var chart = result.FirstOrDefault(r => r.Kind == DropKind.Chart && r.Destination != null);
            if (chart == null) return;
            if (result.Any(r => r.Kind == DropKind.Chart && r.Copied))
            {
                // An earlier batch's chart still waiting for its reload stays the one selected.
                dropSelection ??= chart;
                libraryReloadDue = true;
            }
            else if (currentScreen == ScreenState.SongSelect && !libraryLoading && FindDroppedSet(loadedBeatmaps, chart) is { } set)
            {
                // Already in the library: switch to its keymode tab when needed and select it.
                SelectInSongSelect(set, set.Difficulties[0]);
            }
        }

        /// <summary>
        /// Selects <paramref name="target"/> in song select even when the list does not show it: its mode tab is gone to, the
        /// layout in use there lists charts of its kind as well where it did not, and the search is cleared if it hides the
        /// song.
        /// </summary>
        private void SelectInSongSelect(BeatmapSet set, BeatmapDifficulty target)
        {
            var before = keymodeTabs.ActiveKeymode;
            // The layout is the player's: a chart of a kind it does not list is added to what it shows.
            if (target.Keymode is { Mode: GameMode.Vsrg, IsValid: true } made)
            {
                vsrgSettings.ShowOpened(made, LibraryLayouts());
                TakeLaneLayouts();
            }
            else if (target.Mode == GameMode.Typing)
            {
                vsrgSettings.ShowOpenedTyping(target.TypingVariation);
                TakeLaneLayouts();
            }
            var shownIn = PlayKeymodeOf(target);
            keymodeTabs.SelectKeymode(shownIn);
            bool chosenBefore = ReferenceEquals(chartList.SelectedDifficulty, target);
            if (before != keymodeTabs.ActiveKeymode || listDue || searchQuery.Length > 0)
            {
                // Only this song is searched here; the list is made by the tab switch, which takes a large one off this thread.
                if (searchQuery.Length > 0)
                {
                    var context = new SearchContext { DateAddedOf = dateAdded.Get, RatingOf = d => shownRatings.Of(d).SearchValue };
                    if (ChartSearch.Run(searchQuery, searchSort, new[] { set }, context, shownIn, keymodeTabs.Choices).Count == 0)
                        searchQuery = "";
                }
                ShowActiveKeymode(new ChartListItem(set, target));
                // New rows tell of a choice only when it is another chart, and the music of this one is wanted in any case.
                if (!chosenBefore) return;
            }
            chartList.Select(set, target);
        }

        /// <summary>
        /// The library set of a dropped chart: the archive it was copied to, or else the set with its mapset id (the
        /// library keeps the newest copy of a set, which may be one in another chart folder).
        /// </summary>
        private static BeatmapSet? FindDroppedSet(List<BeatmapSet> sets, DroppedFile chart)
        {
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            return sets.FirstOrDefault(s => s.Difficulties.Count > 0 && string.Equals(s.ArchivePath, chart.Destination, comparison))
                   ?? (string.IsNullOrEmpty(chart.MapsetId) ? null : sets.FirstOrDefault(s => s.Difficulties.Count > 0 && s.Meta.MapsetId == chart.MapsetId));
        }

        private static bool IsSettingsFile(string path) => string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase);

        // Whatever opens them, the settings never lie over a running play.
        private void PauseForSettings()
        {
            if (currentScreen != ScreenState.Gameplay) return;
            // Set first: the draw thread must not see the pause without it.
            settingsOverPlay = true;
            PausePlay();
        }

        private void OpenSettings()
        {
            if (!retryVerifying) CancelPendingStart();
            PauseForSettings();
            // The full page replaces the sidebar, the profile page and any open ruleset overlay.
            CloseMusic();
            CloseRulesetScreens();
            CloseProfile();
            // A number being typed in the panel is kept before the page reads the settings.
            if (settingsSidebarOpen)
            {
                settingsSidebar.CommitNumberEdit();
                settingsScreen.Resume(settingsSidebar.Place);
            }
            songSelectScreen.ClearHover();
            // A list of the header left open under the page could not be seen, and would take the first press on the rail.
            CloseSongSelectRulesetMenu();
            songSelectScreen.CloseModeMenu();
            settingsScreen.BesideSongSelect = currentScreen == ScreenState.SongSelect;
            settingsScreen.Open();
            sidebarOpener = RailDestination.Settings;
            settingsOpen = true;
            // Only now, so that no frame in between finds neither of the two open and draws the play without them.
            if (settingsSidebarOpen) CloseSettingsSidebar();
        }

        private void OpenSettingsSidebar()
        {
            if (!retryVerifying) CancelPendingStart();
            PauseForSettings();
            CloseMusic();
            CloseRulesetScreens();
            CloseProfile();
            songSelectScreen.ClearHover();
            // The panel opens with the keyboard, so no list of the header stays open over it.
            CloseSongSelectRulesetMenu();
            songSelectScreen.CloseModeMenu();
            settingsSidebar.Open();
            sidebarOpener = RailDestination.Settings;
            settingsSidebarOpen = true;
        }

        private void OpenMods()
        {
            CancelPendingStart();
            CloseMusic();
            CloseRulesetScreens();
            CloseProfile();
            // No list of the header stays open under the mod select.
            CloseSongSelectRulesetMenu();
            songSelectScreen.CloseModeMenu();
            // The mod select lies over the panel, whose last pointer position is then out of date.
            settingsSidebar?.ClearHover();
            modSelect.Open();
        }

        private void CloseSettingsSidebar()
        {
            // A number field's text is not in its setting until committed; closing must not lose it.
            settingsSidebar.CommitNumberEdit();
            // The page opens where the panel was left. Not while the page is open: it took the place over before it opened.
            if (settingsSidebarOpen && !settingsOpen) settingsScreen?.Resume(settingsSidebar.Place);
            settingsSidebarOpen = false;
            if (!settingsOpen) settingsOverPlay = false;
            dropSpaceThisTick = true;
        }

        /// <summary>The sidebar's Open settings page button: the page opens on the section the sidebar had open, or on its search.</summary>
        private void OpenSettingsPageFromSidebar(string query, bool bySpace)
        {
            var place = settingsSidebar.Place;
            var opener = sidebarOpener;
            OpenSettings();
            sidebarOpener = opener;
            // The mode filter, the section or the search, the chosen row and the scroll position come along.
            settingsScreen.Resume(place with { Query = query });
            // The space the key types next goes to the top layer, which is now the page; it must not extend the query.
            if (bySpace) settingsScreen.IgnoreNextSpace();
        }

        private void CloseSettings()
        {
            // The panel opens where the player last was, on the page too.
            if (settingsOpen) settingsSidebar?.Resume(settingsScreen.Place);
            settingsOpen = false;
            if (!settingsSidebarOpen) settingsOverPlay = false;
            CloseSkinEditor();
            dropSpaceThisTick = true;
        }

        private bool ShouldOpenVsrgSkinEditor()
        {
            GameMode? filter = settingsOpen ? settingsScreen.ModeFilter : (settingsSidebarOpen ? settingsSidebar.ModeFilter : null);
            return filter == GameMode.Vsrg || (filter == null && ActiveSettingsMode() == GameMode.Vsrg);
        }

        /// <summary>The Edit skin button: opens the editor on the skin in use. It stays closed when that skin cannot be opened (the reason is logged).</summary>
        private void OpenSkinEditor()
        {
            CancelPendingStart();
            bool opened = ShouldOpenVsrgSkinEditor() ? skinEditor.OpenVsrg() : skinEditor.Open();
            if (opened) skinEditorOpen = true;
        }

        private void CloseSkinEditor()
        {
            // The pointer moved over the editor, so the settings screen under it holds an old position.
            settingsScreen.ClearHover();
            skinEditorOpen = false;
            skinEditor.Flush();
        }

        private void OpenRulesetManager()
        {
            CancelPendingStart();
            CloseMusic();
            CloseSongSelectRulesetMenu();
            CloseProfile();
            modSelect.Close();
            if (settingsSidebarOpen) CloseSettingsSidebar();
            if (skinEditorOpen) CloseSkinEditor();
            if (settingsOpen) CloseSettings();
            if (skinGallery?.IsOpen == true) skinGallery.IsOpen = false;
            rulesetEditor?.Close();
            rulesetCompare?.Close();
            songSelectScreen.ClearHover();
            rulesetManager?.Open();
        }

        private void CloseRulesetManager()
        {
            rulesetEditor?.Close();
            rulesetCompare?.Close();
            RefreshSongSelectRulesetSnapshot();
            dropSpaceThisTick = true;
        }

        private void OpenRulesetEditor(RulesetEntry entry)
        {
            if (rulesetEditor == null || !rulesetEditor.Open(entry.Id)) return;
            rulesetCompare?.Close();
        }

        private void CloseRulesetEditor()
        {
            rulesetManager?.Reload();
            rulesetCompare?.Reload();
            RefreshSongSelectRulesetSnapshot();
            dropSpaceThisTick = true;
        }

        private void OpenRulesetCompare(RulesetEntry left, RulesetEntry? right)
        {
            rulesetEditor?.Close();
            rulesetCompare?.Open(left.Id, right?.Id);
        }

        private void CloseRulesetCompare()
        {
            dropSpaceThisTick = true;
        }

        private void CloseRulesetScreens()
        {
            rulesetEditor?.Close();
            rulesetCompare?.Close();
            rulesetManager?.Close();
        }

        private bool IsRulesetOverlayOpen =>
            rulesetEditor?.IsOpen == true || rulesetCompare?.IsOpen == true || rulesetManager?.IsOpen == true;

        private SkillsetRatings? SkillsetsOfDifficulty(BeatmapDifficulty difficulty) =>
            difficulty.Mode == GameMode.Vsrg ? ratingCache?.TryGetSkillsets(difficulty, shownRatings.Rate) : null;

        internal string ActiveRecordedPlayerName() =>
            PlayerDisplayIdentity.ResolveRecordedName(mapDownloads?.Account?.State, skinManager?.PlayerName.Value);

        private ProfilePlayerIdentity GetProfilePlayerIdentity()
        {
            string name = skinManager?.PlayerName.Value ?? "";
            int curAvatarGen = Volatile.Read(ref avatarGeneration);
            if (Volatile.Read(ref cachedHeaderAvatarGen) != curAvatarGen)
            {
                string selectedAvatar = skinManager?.PlayerAvatar.Value ?? "";
                cachedHeaderAvatar = !string.IsNullOrWhiteSpace(selectedAvatar) ? avatarStore?.ResolveAvatar(selectedAvatar) : null;
                Volatile.Write(ref cachedHeaderAvatarGen, curAvatarGen);
            }
            var avatar = cachedHeaderAvatar;
            return ProfilePlayerIdentity.Build(mapDownloads?.Account?.State, name, avatar?.FullPath, avatar?.WriteTicks ?? 0L);
        }

        // The own layouts the library holds charts of; any thread may ask.
        private IReadOnlyList<KeymodeKey> LibraryLayouts() => keymodeTabs.LibraryLayouts;

        private void OnRulesetSaved(RulesetEntry saved)
        {
            rulesetManager?.Reload(saved.Id);
            rulesetCompare?.Reload();
            RefreshSongSelectRulesetSnapshot();
        }

        private void OnRulesetDeleted(string deletedId)
        {
            vsrgSettings.ClearRulesetReferences(deletedId);
            rulesetCompare?.Reload();
            RefreshSongSelectRulesetSnapshot();
        }

        /// <summary>A file pick for the ruleset manager: runs off the update thread and invokes <paramref name="chosen"/> on the update thread.</summary>
        private void PickForRulesetManager(FilePickRequest request, Action<string> chosen)
        {
            if (rulesetPick != null) return;
            rulesetPicked = chosen;
            IntPtr owner = DialogOwnerHandle;
            rulesetPick = Task.Run(() => FilePicker.Pick(request.Title, request.FilterName, request.Patterns, owner));
        }

        /// <summary>A file pick for the skin editor: shows the picker off the update thread and hands the chosen path to <paramref name="chosen"/> on the update thread.</summary>
        private void PickForSkinEditor(FilePickRequest request, Action<string> chosen)
        {
            if (editorPick != null) return;
            editorPicked = chosen;
            IntPtr owner = DialogOwnerHandle;
            editorPick = Task.Run(() => FilePicker.Pick(request.Title, request.FilterName, request.Patterns, owner));
        }

        /// <summary>The Import Rhythm Typer settings button: asks for a file in the system's picker, off the update thread.</summary>
        private void ImportSettingsWithPicker()
        {
            if (!FilePicker.IsAvailable)
            {
                notificationOverlay.Post(Texts.Import.NoticeTitle(), SettingsCatalog.DropHint, ToastType.Warning);
                return;
            }
            if (settingsPick != null || settingsRead != null) return;
            string title = Texts.Import.SettingsWindowTitle(), kind = Texts.Import.SettingsFileKind();
            IntPtr owner = DialogOwnerHandle;
            settingsPick = Task.Run(() => FilePicker.Pick(title, kind, new[] { "*.json" }, owner));
        }

        /// <summary>The Import skin button: asks for a skin file in the system's picker, off the update thread.</summary>
        private void ImportSkinWithPicker()
        {
            if (!FilePicker.IsAvailable)
            {
                notificationOverlay.Post(Texts.Import.NoticeTitle(), Texts.Import.SkinDragInstruction(), ToastType.Warning);
                return;
            }
            if (skinPick != null) return;
            string title = Texts.Import.SkinWindowTitle(), kind = Texts.Import.SkinFileKind();
            IntPtr owner = DialogOwnerHandle;
            skinPick = Task.Run(() => FilePicker.Pick(title, kind, new[] { "*.rts", "*.orts", "*.zip" }, owner));
        }

        private void InvalidateAvatarProjection()
        {
            cachedHeaderAvatar = null;
            Volatile.Write(ref cachedHeaderAvatarGen, -1);
            Interlocked.Increment(ref avatarGeneration);
        }

        private void ImportAvatarWithPicker()
        {
            if (snapshotDirectory != null) return;
            if (!FilePicker.IsAvailable)
            {
                notificationOverlay.Post(Texts.Settings.ProfilePicture(), Texts.Settings.PictureFileDrop(), ToastType.Warning);
                return;
            }
            if (avatarPick != null || avatarImport != null) return;
            string title = Texts.Import.PictureWindowTitle(), kind = Texts.Import.PictureWindowFilter();
            IntPtr owner = DialogOwnerHandle;
            avatarPick = Task.Run(() => FilePicker.Pick(title, kind, AvatarImagePatterns, owner));
        }

        private GameMode ActiveSettingsMode() =>
            currentScreen == ScreenState.SongSelect
                ? keymodeTabs.ActiveMode
                : (currentDifficulty?.Mode ?? highlighted?.Difficulty.Mode ?? keymodeTabs.ActiveMode);

        // The keymode of the play on screen or behind its results, for "Try again"; null in song select.
        private KeymodeKey? playKeymode;

        // The layout a chart is reached and played in: the one chosen for its number of lanes where that lists it.
        private KeymodeKey PlayKeymodeOf(BeatmapDifficulty difficulty) =>
            vsrgSettings.Layouts.LayoutFor(difficulty.Keymode, keymodeTabs.LibraryLayouts);

        private KeymodeKey ActiveSettingsKeymode()
        {
            if (currentScreen == ScreenState.SongSelect)
                return keymodeTabs.ActiveKeymode ?? KeymodeKey.Typing;
            var chart = currentDifficulty ?? highlighted?.Difficulty;
            // During a play, the layout it was started in, whatever has been chosen since.
            if (currentScreen == ScreenState.Gameplay && vsrgGameMode != null && ReferenceEquals(activeGameMode, vsrgGameMode)
                && chart != null && vsrgGameMode.Keymode.IsInterchangeableWith(chart.Keymode))
                return vsrgGameMode.Keymode;
            return chart != null ? PlayKeymodeOf(chart) : keymodeTabs.ActiveKeymode ?? KeymodeKey.Typing;
        }

        // The tabs follow the layouts chosen and what each shows. A choice reaches them here, as do those that arrive with a
        // settings file.
        private void TakeLaneLayouts() => GoByLayouts(vsrgSettings.Layouts);

        private void GoByLayouts(LaneLayouts choices)
        {
            if (ReferenceEquals(choices, keymodeTabs.Choices)) return;
            var before = keymodeTabs.Tabs[keymodeTabs.ActiveIndex];
            keymodeTabs.Choices = choices;
            var after = keymodeTabs.Tabs[keymodeTabs.ActiveIndex];
            // Only the list of the tab shown can be out of date; another's is made when it is gone to.
            listDue |= before.Keymode != after.Keymode
                || !(before.AlsoShow ?? []).SequenceEqual(after.AlsoShow ?? [])
                || before.TypingChoice != after.TypingChoice
                || !(before.TypingAlsoShow ?? []).SequenceEqual(after.TypingAlsoShow ?? []);
            PublishKeymodeTabSnapshot();
            RefreshSongSelectRulesetSnapshot();
            // The rows of a keymode's own settings.
            settingsScreen?.RefreshCatalog();
            settingsSidebar?.RefreshCatalog();
            // The tab of the profile page that counts layouts together is named by the one in use.
            profileScreen?.Refresh();
        }

        // Outside song select the list keeps what it has, so that a play and its results keep their chart.
        private void RelistIfDue()
        {
            if (listDue && ListFollows) ApplyActiveKeymodeSwitch();
        }

        private void ChooseLayout(KeymodeKey layout)
        {
            CloseSongSelectRulesetMenu();
            vsrgSettings.ChooseLayout(layout);
            TakeLaneLayouts();
        }

        private void ChooseTypingVariation(TypingVariation variation)
        {
            CloseSongSelectRulesetMenu();
            vsrgSettings.ChooseTypingVariation(variation);
            TakeLaneLayouts();
        }

        // The tab wanted, while there is one, by the layout in use for its lanes. One whose songs are gone can be gone too: the
        // tab of the chosen chart takes its place, else the first with songs.
        private static KeymodeKey TabFor(KeymodeKey? wanted, KeymodeKey? chosen, SongSelectKeymodeTabs.Built tabs, LaneLayouts layouts)
        {
            var tab = wanted is { } there && tabs.Has(there) ? there
                : chosen is { } own && tabs.Has(own) ? own
                : tabs.First;
            return tab.Mode == GameMode.Vsrg ? layouts.Chosen(tab.KeyCount, tabs.Layouts) : tab;
        }

        // A row of a list of modes stands for a layout: its tab is gone to, and where that tab has a choice, the layout is
        // chosen. The tab is found by the layout, since songs that arrive can move the tabs after the list was drawn. A
        // switch belongs to the layout in use, under whose tab its list stands.
        private void ChooseMode(SongSelectHit pick)
        {
            if (pick.Action == SongSelectHit.ModeToggleAction)
            {
                if (pick.TypingVariation is { } otherTyping)
                {
                    if (keymodeTabs.ActiveKeymode is not { Mode: GameMode.Typing }) return;
                    var primary = vsrgSettings.Layouts.TypingChoice;
                    vsrgSettings.SetTypingShown(primary, otherTyping, !vsrgSettings.Layouts.ShowsTyping(primary, otherTyping));
                    TakeLaneLayouts();
                    RelistIfDue();
                    return;
                }
                if (keymodeTabs.ActiveKeymode is not { Mode: GameMode.Vsrg } inUse || pick.Layout is not { } other
                    || !inUse.IsInterchangeableWith(other))
                    return;
                vsrgSettings.SetShown(inUse, other, !vsrgSettings.Layouts.Shows(inUse, other));
                TakeLaneLayouts();
                RelistIfDue();
                return;
            }
            if (pick.TypingVariation is { } chosenTyping)
            {
                ChooseTypingVariation(chosenTyping);
                if (keymodeTabs.SelectKeymode(KeymodeKey.Typing)) ApplyActiveKeymodeSwitch();
                else RelistIfDue();
                return;
            }
            if (pick.Layout is not { } layout)
            {
                SelectKeymodeTab(pick.Index);
                return;
            }
            if (keymodeTabs.Tabs.Any(tab => tab.HasLayouts && tab.Keymode.IsInterchangeableWith(layout))) ChooseLayout(layout);
            if (keymodeTabs.SelectKeymode(layout)) ApplyActiveKeymodeSwitch();
            else RelistIfDue();
        }

        private void AddExternalFolderWithPicker()
        {
            if (snapshotDirectory != null) return;
            if (!folderPickerAvailable())
            {
                notificationOverlay.Post(Texts.Settings.GroupSongFolders(), Texts.Settings.NewSongFolderNoPicker(), ToastType.Warning);
                return;
            }
            if (folderPick != null) return;
            string title = Texts.Import.FolderWindowTitle();
            IntPtr owner = DialogOwnerHandle;
            folderPick = startFolderPick(title, owner);
        }

        private void RemoveExternalFolderByPath(string folderPath)
        {
            if (snapshotDirectory != null) return;
            SongFolders.Remove(folderPath);
        }

        private void OpenAvatarsFolder()
        {
            if (snapshotDirectory != null) return;
            try
            {
                OpenFolder(avatarStore.EnsureDirectory());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[WARN] ERR_OPEN_FOLDER_FAILED: {avatarStore.AvatarsDirectory}: {ex.Message}");
                notificationOverlay.Post(Texts.Settings.PictureFolder(), Texts.Settings.PictureFolderFailed(), ToastType.Warning);
            }
        }

        private AvatarImportOutcome ImportChosenAvatarOffThread(string sourcePath)
        {
            try
            {
                return new AvatarImportOutcome(sourcePath, avatarStore.ImportAvatar(sourcePath), null);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                return new AvatarImportOutcome(sourcePath, null, ex.Message);
            }
        }

        private void ApplyAvatarImport(AvatarImportOutcome outcome)
        {
            if (outcome.Entry is { } entry)
            {
                skinManager.PlayerAvatar.Value = entry.FileName;
                // Increment explicitly so overwriting an already-selected filename refreshes its write-tick texture key.
                InvalidateAvatarProjection();
                notificationOverlay.Post(Texts.Settings.ProfilePicture(), Texts.Import.PictureChosen(entry.FileName), ToastType.Success);
                return;
            }
            Console.WriteLine($"[WARN] ERR_AVATAR_IMPORT_FAILED: {outcome.SourcePath}: {outcome.Error}");
            notificationOverlay.Post(Texts.Import.FailureTitle(), Texts.Import.PictureUnreadable(Path.GetFileName(outcome.SourcePath)), ToastType.Warning);
        }

        /// <summary>
        /// Takes finished file picks and reads, and applies a settings file once it is read (update thread): applying changes
        /// live settings such as the window mode and the skin, whose handlers expect the update thread.
        /// </summary>
        private void UpdateSettingsImport()
        {
            if (settingsPick is { IsCompleted: true } picked)
            {
                settingsPick = null;
                if (picked.IsFaulted)
                {
                    Console.WriteLine($"[ERROR] ERR_FILE_PICKER_FAILED: {picked.Exception?.GetBaseException().Message}");
                    notificationOverlay.Post(Texts.Import.NoticeTitle(), Texts.Import.FileWindowFailed(), ToastType.Warning);
                }
                else if (picked.Result.Path is { } chosen)
                    settingsFiles.Enqueue(chosen);
                else if (picked.Result.Failed)
                    notificationOverlay.Post(Texts.Import.NoticeTitle(), Texts.Import.FileWindowFailed(), ToastType.Warning);
            }

            if (skinPick is { IsCompleted: true } skinPicked)
            {
                skinPick = null;
                if (skinPicked.IsFaulted)
                {
                    Console.WriteLine($"[ERROR] ERR_FILE_PICKER_FAILED: {skinPicked.Exception?.GetBaseException().Message}");
                    notificationOverlay.Post(Texts.Import.NoticeTitle(), Texts.Import.FileWindowFailed(), ToastType.Warning);
                }
                else if (skinPicked.Result.Path is { } skinPath)
                    ImportChosenSkin(skinPath);
                else if (skinPicked.Result.Failed)
                    notificationOverlay.Post(Texts.Import.NoticeTitle(), Texts.Import.FileWindowFailed(), ToastType.Warning);
            }

            if (avatarPick is { IsCompleted: true } avatarPicked)
            {
                avatarPick = null;
                if (avatarPicked.IsFaulted)
                {
                    Console.WriteLine($"[ERROR] ERR_FILE_PICKER_FAILED: {avatarPicked.Exception?.GetBaseException().Message}");
                    notificationOverlay.Post(Texts.Settings.ProfilePicture(), Texts.Import.FileWindowFailed(), ToastType.Warning);
                }
                else if (avatarPicked.Result.Path is { } avatarPath)
                    avatarImport = Task.Run(() => ImportChosenAvatarOffThread(avatarPath));
                else if (avatarPicked.Result.Failed)
                    notificationOverlay.Post(Texts.Settings.ProfilePicture(), Texts.Import.FileWindowFailed(), ToastType.Warning);
            }

            if (avatarImport is { IsCompleted: true } avatarDone)
            {
                avatarImport = null;
                if (avatarDone.IsCompletedSuccessfully)
                    ApplyAvatarImport(avatarDone.Result);
                else
                    Console.WriteLine($"[ERROR] ERR_AVATAR_IMPORT_FAILED: {avatarDone.Exception?.GetBaseException().Message}");
            }

            if (folderPick is { IsCompleted: true } folderPicked)
            {
                folderPick = null;
                if (folderPicked.IsFaulted)
                {
                    Console.WriteLine($"[ERROR] ERR_FILE_PICKER_FAILED: {folderPicked.Exception?.GetBaseException().Message}");
                    notificationOverlay.Post(Texts.Settings.GroupSongFolders(), Texts.Import.FolderWindowFailed(), ToastType.Warning);
                }
                else if (folderPicked.Result.Path is { } folderPath)
                    SongFolders.Add(folderPath);
                else if (folderPicked.Result.Failed)
                    notificationOverlay.Post(Texts.Settings.GroupSongFolders(), Texts.Import.FolderWindowFailed(), ToastType.Warning);
            }

            if (editorPick is { IsCompleted: true } editorResult)
            {
                editorPick = null;
                var callback = editorPicked;
                editorPicked = null;
                if (editorResult.IsFaulted)
                {
                    Console.WriteLine($"[ERROR] ERR_FILE_PICKER_FAILED: {editorResult.Exception?.GetBaseException().Message}");
                    notificationOverlay.Post(Texts.Import.NoticeTitle(), Texts.Import.FileWindowFailed(), ToastType.Warning);
                }
                else if (editorResult.Result.Path is { } editorPath)
                    callback?.Invoke(editorPath);
                else if (editorResult.Result.Failed)
                    notificationOverlay.Post(Texts.Import.NoticeTitle(), Texts.Import.FileWindowFailed(), ToastType.Warning);
            }

            if (rulesetPick is { IsCompleted: true } rulesetResult)
            {
                rulesetPick = null;
                var callback = rulesetPicked;
                rulesetPicked = null;
                if (rulesetResult.IsFaulted)
                {
                    Console.WriteLine($"[ERROR] ERR_FILE_PICKER_FAILED: {rulesetResult.Exception?.GetBaseException().Message}");
                    notificationOverlay.Post(Texts.Import.NoticeTitle(), Texts.Import.FileWindowFailed(), ToastType.Warning);
                }
                else if (rulesetResult.Result.Path is { } rulesetPath)
                {
                    callback?.Invoke(rulesetPath);
                    RefreshSongSelectRulesetSnapshot();
                }
                else if (rulesetResult.Result.Failed)
                    notificationOverlay.Post(Texts.Import.NoticeTitle(), Texts.Import.FileWindowFailed(), ToastType.Warning);
            }

            if (settingsRead is { IsCompleted: true } read)
            {
                settingsRead = null;
                if (read.IsCompletedSuccessfully) ApplySettingsFile(read.Result);
                else Console.WriteLine($"[ERROR] ERR_RT_IMPORT_FAILED: {read.Exception?.GetBaseException().Message}");
            }

            if (settingsFileOnHold is { } held && rulesetEditor?.HasDialog != true)
            {
                settingsFileOnHold = null;
                // "Keep editing" leaves the editor open, and the file is then not imported.
                if (rulesetEditor?.IsOpen != true) ApplySettingsFile(held);
                else notificationOverlay.Post(Texts.Import.FailureTitle(), Path.GetFileName(held.Path), ToastType.Warning);
            }

            if (settingsRead == null && settingsFileOnHold == null && settingsFiles.Count > 0)
            {
                string path = settingsFiles.Dequeue();
                settingsRead = Task.Run(() => ReadSettingsFile(path));
            }
        }

        /// <summary>A skin picked in the file picker: an .rts or .orts goes through the same import as a dropped one, any other archive is unpacked as it is.</summary>
        private void ImportChosenSkin(string path)
        {
            string ext = Path.GetExtension(path);
            if (string.Equals(ext, FileDropImport.SkinExtension, StringComparison.OrdinalIgnoreCase)
                || string.Equals(ext, FileDropImport.OrtsSkinExtension, StringComparison.OrdinalIgnoreCase))
            {
                droppedPaths.Enqueue(path);
                return;
            }
            bool added = false;
            string? imported = null;
            skinEditor.ImportAround(() => (added = skinManager.TryImportSkin(path, replace: true, out imported)) ? imported : null);
            if (added)
            {
                notificationOverlay.Post(Texts.Import.NoticeTitle(), Texts.Import.SkinAdded(Path.GetFileName(path)), ToastType.Success);
                SkinImportSummary.Post(notificationOverlay, imported);
            }
            else notificationOverlay.Post(Texts.Import.FailureTitle(), Texts.Import.SkinUnusable(Path.GetFileName(path)), ToastType.Warning);
        }

        /// <summary>Reads and parses a settings file without touching any setting (worker thread).</summary>
        private static SettingsFileRead ReadSettingsFile(string path)
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists) return new SettingsFileRead(path, null, false, "the file does not exist", Gone: true);
                if (info.Length > MaxSettingsFileBytes)
                {
                    Console.WriteLine($"[WARN] ERR_RT_IMPORT_NOT_AN_EXPORT: {path} is {info.Length:N0} bytes, too large for a settings export");
                    return new SettingsFileRead(path, null, true, null);
                }
                return new SettingsFileRead(path, RtSettingsImport.Parse(File.ReadAllText(path, System.Text.Encoding.UTF8)), false, null);
            }
            catch (RtSettingsImportException ex)
            {
                Console.WriteLine($"[WARN] {ex.Message}");
                return new SettingsFileRead(path, null, true, null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new SettingsFileRead(path, null, false, ex.Message);
            }
        }

        /// <summary>Applies a read settings file and shows its report in the settings screen, opening it when needed (update thread).</summary>
        private void ApplySettingsFile(SettingsFileRead read)
        {
            if (read.Error != null)
            {
                Console.WriteLine($"[ERROR] ERR_RT_IMPORT_UNREADABLE: {read.Path}: {read.Error}");
                notificationOverlay.Post(Texts.Import.FailureTitle(), Texts.Import.FailureLine(Path.GetFileName(read.Path),
                    read.Gone ? Texts.Import.DroppedSettingsMissing() : read.Error), ToastType.Warning);
                return;
            }

            // The page would close the ruleset editor, so unsaved edits are asked about first, as on any way out of it.
            if (rulesetEditor?.IsOpen == true)
            {
                // A file with nothing to import is no reason to ask about unsaved edits: it is named where the player is.
                if (read.Plan == null && (rulesetEditor.IsDirty || rulesetEditor.IsEditingField))
                {
                    notificationOverlay.Post(Texts.Import.FailureTitle(), Texts.Import.FailureLine(Path.GetFileName(read.Path), Texts.Import.SettingsFileUnrecognized()), ToastType.Warning);
                    return;
                }

                rulesetEditor.RequestClose();
                if (rulesetEditor.IsOpen)
                {
                    settingsFileOnHold = read;
                    return;
                }
            }

            // The mod select would stay over the page without reacting, as the page takes the input first.
            modSelect.Close();
            if (!settingsOpen) OpenSettings();
            if (read.Plan == null)
            {
                settingsScreen.ShowImportResult(ImportSummary.NotAnExport());
                return;
            }

            try
            {
                // An open number field is kept before the import writes, so its draft cannot overwrite an imported value.
                settingsScreen.CommitNumberEdit();
                settingsSidebar.CommitNumberEdit();
                // The mod menu's OD field is committed too: a draft left open would commit later and overwrite the imported OD.
                modSelect.CommitNumberEdit();
                string skinsDirectory = Path.Combine(dataRoot, "Skins");
                var report = ImportReport.Empty;
                skinEditor.ImportAround(() =>
                {
                    report = RtSettingsImport.Apply(read.Plan, skinManager, audioManager, skinsDirectory, modManager);
                    // Failed means the import left no usable skin in that folder, so the player's edit is written back.
                    return read.Plan.NewSkin is { } created && report.Count(ImportOutcome.Failed) == 0 ? Path.Combine(skinsDirectory, created.FolderName) : null;
                });
                settingsScreen.ShowImportResult(ImportSummary.Of(report));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                Console.WriteLine($"[ERROR] ERR_RT_IMPORT_APPLY_FAILED: {read.Path}: {ex.Message}");
                notificationOverlay.Post(Texts.Import.FailureTitle(), Texts.Import.FailureLine(Path.GetFileName(read.Path), ex.Message), ToastType.Warning);
            }
        }

        // An invented export in the shape the game writes, for the settings screen's snapshot of an import result: values the
        // import applies, converts, ignores and drops, and a skin this installation does not have.
        private const string SnapshotSettingsExport = """
{
  "version": 1,
  "exportDate": "2030-01-02T03:04:05.000Z",
  "audio": { "masterVolume": 40, "musicVolume": 50, "hitsoundVolume": 500, "onlineOffsets": true },
  "keyboard": { "size": 1.2, "spacing": 1.1, "offsetX": 0.5 },
  "visual": { "particlesEnabled": true, "approachRate": 0.42, "shapeType": "hexagon", "appearingKeysOpacity": 0.75 },
  "game": { "initialDelay": 1.25, "audioOffset": -24.5, "mixedApproach": true, "hiddenFadePoint": 0.6, "approachEasing": "cubicOut", "disablePresence": true, "madeUpSetting": 1 },
  "skin": { "activeSkinType": "rts", "activeSkinName": "Invented Skin" }
}
""";

        private void LoadDefaultSounds()
        {
            // A published build ships the default sounds in Resources/Sounds; a source checkout reads them from raw_web_assets.
            string bundledSounds = Path.Combine(AppContext.BaseDirectory, "Resources", "Sounds");
            string? rawAssets = Directory.Exists(bundledSounds) ? bundledSounds : null;
            string[] baseSearchPaths = new[] { AppDomain.CurrentDomain.BaseDirectory, Directory.GetCurrentDirectory() };

            foreach (var basePath in baseSearchPaths)
            {
                if (rawAssets != null) break;
                if (string.IsNullOrEmpty(basePath)) continue;
                string direct = Path.Combine(basePath, "raw_web_assets");
                if (Directory.Exists(direct)) { rawAssets = direct; break; }

                var parent = Directory.GetParent(basePath);
                for (int i = 0; i < 5 && parent != null; i++)
                {
                    string candidate = Path.Combine(parent.FullName, "raw_web_assets");
                    if (Directory.Exists(candidate))
                    {
                        rawAssets = candidate;
                        break;
                    }
                    parent = parent.Parent;
                }
                if (rawAssets != null) break;
            }

            if (rawAssets == null || !Directory.Exists(rawAssets))
            {
                Console.WriteLine("[WARN] ERR_SOUNDS_MISSING: no default sounds (Resources/Sounds or raw_web_assets); hits play silently unless the skin brings sounds");
                return;
            }

            string soundsDir = Path.Combine(rawAssets, "sounds");
            if (!Directory.Exists(soundsDir)) soundsDir = rawAssets;
            Console.WriteLine($"[INFO] default sounds: {soundsDir}");

            void TryLoad(string key, string[] fileNames)
            {
                foreach (var fn in fileNames)
                {
                    string p1 = Path.Combine(soundsDir, fn);
                    if (File.Exists(p1) && audioManager.LoadSample(key, p1) != null) return;

                    string p2 = Path.Combine(rawAssets, fn);
                    if (File.Exists(p2) && audioManager.LoadSample(key, p2) != null) return;
                }
            }

            // DefaultSounds names them all.
            TryLoad("hitsound", new[] { "hitsound.wav", "hitsound.ogg", "hitsound.mp3" });
            TryLoad("typesound", new[] { "typesound.wav", "typesound.ogg", "typesound.mp3" });
            TryLoad("correctsound", new[] { "correctsound.wav", "correctsound.ogg", "correctsound.mp3" });
            TryLoad("combobreak", new[] { "combobreak.mp3", "combobreak.ogg", "combobreak.wav", "failsound.mp3" });
            TryLoad("buttonsound", new[] { "buttonsound.ogg", "buttonsound.wav", "buttonsound.mp3" });
        }

        /// <summary>
        /// Switches to a chart at once: unpacks and opens its audio, reads its notes and applies them, all on the calling
        /// thread. Starting a play and restoring the current chart use this; browsing song select goes through
        /// <see cref="RequestPreview"/> instead. While the music player plays on (<see cref="KeepListening"/>), no audio of
        /// the chart is opened.
        /// </summary>
        public void SwitchBeatmap(BeatmapSet set, BeatmapDifficulty diff, bool startImmediately = false, PlayStart start = PlayStart.First)
        {
            CancelPreview();
            bool listening = !startImmediately && KeepListening(set, diff);
            if (startImmediately)
            {
                CloseMusic();
                CloseProfile();
                musicPlayer?.BeforePlay();
            }
            // Coming back to the chart just played leaves the next button with the queue. A player that still sounds gives way
            // even then, or the chart's music would play over it.
            else if (!listening && (musicPlayer?.IsListening == true || !ReferenceEquals(set, currentBeatmapSet)
                || !BeatmapSet.SameSong(currentDifficulty, diff)))
            {
                musicPlayer?.Yield();
            }

            // The track holds its unpacked audio open, and Windows refuses to overwrite an open file (a re-imported chart
            // unpacks its audio again), so it is released first.
            ReleaseTrack();

            updateWatch?.Step("read the chart");
            LoadChartData(set, diff);
            updateWatch?.Step("prepare the play");
            // Here, before the chart's music starts, rather than in the frames of the play: the first play of a session
            // lays out a few hundred short texts, which would take those frames several times their budget.
            if (startImmediately && renderer != null)
            {
                if (diff.Mode == GameMode.Vsrg) VsrgPlayfieldDrawable.PrepareNumbers(renderer.FontAtlas);
                else ScoreHUDDrawable.PrepareNumbers(renderer.FontAtlas);
            }
            updateWatch?.Step("open the music");
            var track = OpenChartMusic(set, diff, listening, startImmediately);
            if (track == null && !listening) TellSongMissing(set, diff);
            updateWatch?.Step("set the chart");
            ApplyChart(set, diff, track, startImmediately, start: start);
        }

        /// <summary>Stops and disposes the current track at once, for a play starting or an audio file about to be unpacked again.</summary>
        private void ReleaseTrack()
        {
            if (currentTrack != null) songMusic.Release(currentTrack);
            currentTrack?.Stop();
            currentTrack?.Dispose();
            currentTrack = null;
            currentTrackSetKey = null;
            currentTrackSongKey = null;
        }

        /// <summary>Lets the current track go by fading it out, when song select's music moves on to another song.</summary>
        private void LeaveTrack()
        {
            if (currentTrack != null) songMusic.HandOver(currentTrack, MusicClockMs());
            currentTrack = null;
            currentTrackSetKey = null;
            currentTrackSongKey = null;
        }

        // A difficulty whose own song cannot be opened is the only one to say so: the others of its set play theirs.
        private void TellSongMissing(BeatmapSet set, BeatmapDifficulty diff)
        {
            // Without an audio device no file opens, which says nothing about the file.
            if (!audioManager.HasOutput) return;
            if (diff.Song is not { AudioName.Length: > 0 } || diff.PlaysNoMusic || BeatmapSet.ClipOf(diff) != null) return;
            Console.WriteLine($"[WARN] ERR_AUDIO_SONG_UNREADABLE: {set.ArchivePath ?? set.FolderPath}: {diff.Name}");
            notificationOverlay?.Post(Texts.Messages.SongNoticeTitle(), Texts.Music.AudioUnreadable(), ToastType.Warning);
        }

        private static long MusicClockMs() => (long)NowMs();

        /// <summary>Library sets are summaries until selected: unpacks the audio and art and reads the notes (any thread).</summary>
        private void LoadChartData(BeatmapSet set, BeatmapDifficulty diff)
        {
            RtmParser.ExtractMedia(set, ChartLibrary.MediaDirectory(dataRoot));
            RtmParser.ExtractSong(set, diff, ChartLibrary.MediaDirectory(dataRoot));
            LoadNotes(diff);
        }

        // Reads a chart's notes (any thread). The file can differ from what was listed, and a chart that is rated by something
        // else from now on has to be asked for again.
        private void LoadNotes(BeatmapDifficulty diff)
        {
            // Two previews of one difficulty can overlap when the selection returns to it; the notes are read once.
            lock (diff)
            {
                var listed = (diff.ChartHash, diff.RatingHash);
                RtmParser.LoadDifficulty(diff);
                if ((diff.ChartHash, diff.RatingHash) == listed) return;
            }
            Interlocked.Increment(ref chartsRatedAnew);
        }

        /// <summary>
        /// Makes <paramref name="set"/>'s chart the current one with <paramref name="music"/> as its music (update thread): the
        /// notes go to the playfield, the clock follows the track, and the wallpaper changes to the chart's picture. Song select
        /// starts the music at the chart's preview point and fades the previous song out; with <paramref name="keepPlaying"/>
        /// (<paramref name="music"/> is the track already playing) the music is left as it is.
        /// </summary>
        private void ApplyChart(BeatmapSet set, BeatmapDifficulty diff, AudioTrack? music, bool startImmediately, bool keepPlaying = false,
            PlayStart start = PlayStart.First)
        {
            if (!ReferenceEquals(music, currentTrack))
            {
                if (startImmediately) ReleaseTrack();
                else LeaveTrack();
            }
            currentTrack = music;
            currentTrackSetKey = music != null ? set.SetKey : null;
            currentTrackSongKey = music != null ? set.SongKeyOf(diff) : null;
            currentBeatmapSet = set;
            currentDifficulty = diff;
            shuffle.Note(diff);

            double rate = activeReplayPlayer?.PlaybackRate ?? PlaybackRate;
            bool preservePitch = PreservePitch;
            currentTrack?.SetRate(rate, preservePitch);
            if (!string.IsNullOrEmpty(set.AudioFileOf(diff)) || diff.PlaysNoMusic)
            {
                if (activeReplayPlayer == null)
                    scoreProcessor.SpeedMultiplier = rate;
            }

            var song = songClock = NewSongClock(currentTrack, rate);
            musicOwed = startImmediately && music == null && !audioManager.HasOutput;

            // The marks are drawn against this time, which the gameplay update only refreshes a tick later; until then it
            // must place the new marks before the chart, not at the previous play's moment.
            Volatile.Write(ref gameplayTimeMs, double.NegativeInfinity);
            if (startImmediately)
            {
                StartLeadIn(song, start);
                if ((NoteSounds.PlaysNoteSounds(diff) || HitSoundsOf(set, diff) != null) && !ChartSounds.IsReady) AwaitSounds(start);
                gameplayMarks = new GameplayMarks(
                    GameplayTimeline.SkipTarget(diff.Notes, diff.TypingSections),
                    GameplayTimeline.Breaks(diff.Notes, diff.TypingSections, rate));
                playFirstObjectMs = GameplayTimeline.FirstObjectTime(diff.Notes, diff.TypingSections)?.TotalMilliseconds;
            }
            else
            {
                leadIn = null;
                gameplayMarks = null;
                playFirstObjectMs = null;
                if (currentTrack is { } playing)
                {
                    if (!keepPlaying) songMusic.Begin(playing, set.PreviewMsOf(diff), MusicClockMs());
                }
                else
                {
                    song.Seek(0.0);
                }
                masterClock.ChangeSource((IClock?)currentTrack ?? song);
            }

            wallpaperPath = diff.BackgroundFilePath ?? set.BackgroundFilePath;

            if (diff.Mode != GameMode.Vsrg)
            {
                playfield.LoadDifficulty(diff);
                playfield.HitSounds = HitSoundsOf(set, diff) is { } hitSounds ? new HitSoundPlay(hitSounds, ChartSounds) : null;
                autoplay.SetDifficulty(diff);
            }

            if (startImmediately)
            {
                if (diff.Mode != GameMode.Vsrg)
                    PrepareGameplayStoryboard(set, diff, start);
                else
                    DisposeActiveStoryboard();
                currentScreen = ScreenState.Gameplay;
            }
            else
            {
                DisposeActiveStoryboard();
            }
        }

        // Gameplay waits out the initial delay (the retry delay for a replay) with the clock below zero, as Rhythm Typer does.
        private void StartLeadIn(SongClock song, PlayStart start)
        {
            leadIn = new LeadInClock(song, song.Seek, PlayStartDelay.LeadInMs(start, skinManager.InitialDelayMs.Value, skinManager.RetryDelayMs.Value),
                pauseSource: song.Pause, resumeSource: song.Resume);
            masterClock.ChangeSource(leadIn);
        }

        // ---------------------------------------------------------------- song select preview

        /// <summary>
        /// A selection in song select (update thread): the chart's music, notes and wallpaper are loaded once it has stayed
        /// selected (<see cref="UpdatePreview"/>), so scrolling through the list opens no archive and no audio file. The
        /// previous music plays on meanwhile. Another difficulty of the song that is playing leaves its music alone, except
        /// around a library reading (<see cref="KeepsMusic"/>), which stops it until the song is opened again.
        /// </summary>
        private void RequestPreview(BeatmapSet set, BeatmapDifficulty diff)
        {
            CancelPendingStart();
            Interlocked.Increment(ref previewGeneration);
            if (currentTrackSetKey == set.SetKey && !KeepsSet(set)) ReleaseToReopen(set);
            chartSoundLoader?.Leave(diff);
            previewWanted = (set, diff);
            previewRequested = new ChartListItem(set, diff);
            previewDebounce.Changed(NowMs());
        }

        // Lets go of the track of a song whose audio is about to be unpacked and opened again. When it is the very song that
        // plays, its music goes on where it was; one read anew is taken up by ShowLibrary, which knows what it was before.
        private void ReleaseToReopen(BeatmapSet set)
        {
            // Releasing clears the pause, so it is read first. A song whose file failed starts afresh: the place where it stopped
            // may still be unreadable.
            if (currentTrack != null && ReferenceEquals(currentBeatmapSet, set) && !currentTrack.ReadFailed)
                previewResume = (set, BeatmapSet.SongIdOf(currentDifficulty), currentTrack.CurrentTime, PausedByPlayer);
            ReleaseTrack();
        }

        /// <summary>Drops a selection still waiting and makes a preview still loading worthless.</summary>
        private void CancelPreview()
        {
            Interlocked.Increment(ref previewGeneration);
            previewAppliedGeneration = Volatile.Read(ref previewGeneration);
            previewDebounce.Cancel();
            previewWanted = null;
            previewResume = null;
            TakeLoadedPreview()?.Track?.Dispose();
        }

        /// <summary>Whether the current track plays what a selection of this difficulty would.</summary>
        private bool PlaysSong(BeatmapSet set, BeatmapDifficulty diff) =>
            currentTrack != null && ReferenceEquals(currentBeatmapSet, set) && BeatmapSet.SamePreview(currentDifficulty, diff);

        /// <summary>
        /// Whether the current track is of <paramref name="set"/>, its file can still be read, and no library reload is pending
        /// or running, since a replaced archive unpacks its audio again over the file the track holds open. A reload clears
        /// <c>libraryReloadDue</c> as it starts, so the two flags together cover the whole reload. The first scan only adds
        /// songs, so it changes nothing that is playing.
        /// </summary>
        private bool KeepsSet(BeatmapSet set) =>
            currentTrack != null && ReferenceEquals(currentBeatmapSet, set)
            && currentTrack.ReadFailed != true && !libraryReloadDue && !osuLazerDue && (!libraryLoading || !libraryApplied);

        /// <summary>Whether a selection of this difficulty leaves the music playing.</summary>
        private bool KeepsMusic(BeatmapSet set, BeatmapDifficulty diff) => KeepsSet(set) && PlaysSong(set, diff);

        private PreviewLoad? TakeLoadedPreview()
        {
            lock (previewSync)
            {
                var taken = loadedPreview;
                loadedPreview = null;
                return taken;
            }
        }

        /// <summary>Starts the load of a selection that has stayed put and applies a finished load that is still current (update thread, each tick).</summary>
        private void UpdatePreview(double nowMs)
        {
            if (TakeLoadedPreview() is { } done)
            {
                if (done.Generation != Volatile.Read(ref previewGeneration))
                {
                    done.Track?.Dispose();
                }
                else
                {
                    // A load that opened no audio because the song was playing carries on with that track, even when a reload has
                    // started since; the generation check above means nothing released it. A mix of sounds only carries on for
                    // another chart that has a mix of its own to take over, and a song file only for a chart that plays one.
                    bool keep = done.KeepsMusic && PlaysSong(done.Set, done.Difficulty) && done.Track == null
                        && (PlaysSoundMix ? NoteSounds.PlaysNoteSounds(done.Difficulty)
                            : !done.Difficulty.PlaysNoMusic || BeatmapSet.ClipOf(done.Difficulty) != null);
                    if (KeepListening(done.Set, done.Difficulty))
                    {
                        done.Track?.Dispose();
                        ApplyChart(done.Set, done.Difficulty, null, startImmediately: false);
                    }
                    else
                    {
                        if (!keep) musicPlayer.Yield();
                        if (!keep && done.Track == null) TellSongMissing(done.Set, done.Difficulty);
                        ApplyChart(done.Set, done.Difficulty, keep ? currentTrack : done.Track, startImmediately: false, keepPlaying: keep);
                    }
                    if (previewResume is { } resume)
                    {
                        bool resumed = ReferenceEquals(resume.Set, done.Set) && resume.SongId == BeatmapSet.SongIdOf(done.Difficulty);
                        if (resumed && currentTrack != null)
                        {
                            currentTrack.CurrentTime = resume.PositionMs;
                            if (resume.Paused) songMusic.Pause(currentTrack);
                        }
                        // A chart made of sounds has no mix to seek yet; AttachPreviewMix takes the position up when it has.
                        if (!resumed || !NoteSounds.PlaysNoteSounds(done.Difficulty) || musicPlayer.IsListening) previewResume = null;
                    }
                    Volatile.Write(ref previewAppliedGeneration, done.Generation);
                    // Without an output its music did not open, and an output that came during the load found nothing to ask for.
                    if (previewOutputReturns != outputReturns) OpenMissingPreview();
                    if (musicScreen.IsOpen)
                    {
                        musicHeldSongSelect = false;
                        SettleMusic();
                    }
                }
            }

            if (previewWanted is { } wanted && previewDebounce.TryFire(nowMs))
            {
                previewWanted = null;
                int generation = Volatile.Read(ref previewGeneration);
                // Kept from here on, so that a song of the player's that ends during the load goes on into the next one.
                bool keepsMusic = KeepListening(wanted.Set, wanted.Difficulty) || KeepsMusic(wanted.Set, wanted.Difficulty);
                // A reload that began after the selection leaves the track holding audio the load is about to unpack.
                if (!keepsMusic && currentTrackSetKey == wanted.Set.SetKey && !KeepsSet(wanted.Set)) ReleaseToReopen(wanted.Set);
                bool keepsMix = keepsMusic && PlaysSoundMix;
                previewOutputReturns = outputReturns;
                Task.Run(() => LoadPreview(generation, wanted.Set, wanted.Difficulty, keepsMusic, keepsMix));
            }
        }

        /// <summary>
        /// Reads a selection's audio and notes on a worker. Each step first checks that no newer selection arrived, so a
        /// queued load for a song the player has already passed does nothing.
        /// </summary>
        private void LoadPreview(int generation, BeatmapSet set, BeatmapDifficulty diff, bool keepsMusic, bool keepsMix)
        {
            bool Current() => generation == Volatile.Read(ref previewGeneration);
            AudioTrack? track = null;
            try
            {
                if (!Current()) return;
                bool skipLoad = false;
                if (isRunning && songLibrary != null && !songLibrary.Stopped && songLibrary.NeedsVerification(set))
                {
                    var check = songLibrary.VerifyNow(set);
                    if (!Current() || !isRunning || songLibrary.Stopped) return;
                    if (check.Status == SongVerificationStatus.MissingOrUnreadable)
                    {
                        skipLoad = true;
                    }
                    else if (check.Status == SongVerificationStatus.Changed && check.Updated is { } updated)
                    {
                        var matched = ReadAgain(new List<BeatmapSet> { updated }, set, diff);
                        if (matched == null)
                        {
                            skipLoad = true;
                        }
                        else
                        {
                            set = matched.Set;
                            diff = matched.Difficulty;
                            keepsMusic = false;
                            keepsMix = false;
                        }
                    }
                }
                if (!skipLoad)
                {
                    LoadChartData(set, diff);
                    if (!Current()) return;
                    // A chart that plays no music file gets none here: its mix is made with its sounds. A chart with one takes over
                    // from a mix that was to go on.
                    if (!keepsMusic) track = OpenClip(diff);
                    if (BeatmapSet.ClipOf(diff) == null && !diff.PlaysNoMusic && (!keepsMusic || keepsMix))
                        track = audioManager.LoadMusic(set, diff);
                }
            }
            catch (Exception ex)
            {
                // The chart is still selected without music, as when its audio file is missing. Any fault, one in a decoder or
                // the audio backend too, must publish a result: an exception that left the task would fail it unobserved and
                // the selection would never apply.
                Console.WriteLine($"[ERROR] ERR_PREVIEW_LOAD_FAILED: {ChartSoundLoader.SongName(set)}: {ChartSoundLoader.Describe(ex, set)}");
            }
            PreviewLoad? replaced;
            lock (previewSync)
            {
                // A slow load for an older selection must not push out the result of a newer one.
                if (loadedPreview != null && loadedPreview.Generation > generation)
                {
                    track?.Dispose();
                    return;
                }
                replaced = loadedPreview;
                loadedPreview = new PreviewLoad(generation, set, diff, track, keepsMusic);
            }
            replaced?.Track?.Dispose();
        }

        // ---------------------------------------------------------------- song select music player

        /// <summary>
        /// Advances the music's fades and loop and tells the draw thread what the player shows (update thread, each tick). A song
        /// that runs out starts over only in song select: during a play the clock runs on past it (<see cref="SongClock"/>).
        /// </summary>
        private void UpdateSongMusic(double frameStampMs)
        {
            var track = currentTrack;
            double previewMs = currentBeatmapSet?.PreviewMsOf(currentDifficulty) ?? 0.0;
            songMusic.Update(track, previewMs, loop: track != null && currentScreen == ScreenState.SongSelect, (long)frameStampMs);
            hasMusicTrack = track != null;
            musicLoading = MusicLoading() || AwaitsPreviewMix();
        }

        /// <summary>
        /// Whether the music is waiting for a song that was selected (update thread): its load has not been applied yet. Another
        /// difficulty of the song that is playing changes no music, so the player has nothing to wait for then.
        /// </summary>
        private bool MusicLoading()
        {
            bool selectionPending = previewWanted != null || Volatile.Read(ref previewGeneration) != Volatile.Read(ref previewAppliedGeneration);
            return selectionPending && !(previewRequested is { } requested && PlaysSong(requested.Set, requested.Difficulty));
        }

        /// <summary>The player's model for the frame (draw thread): the highlighted song, with the playing track's state and position.</summary>
        private NowPlaying PlayerNow(IReadOnlyList<ChartListItem> items, BeatmapSet? shown)
        {
            if (snapshotPlayer is { } fixedModel) return fixedModel;
            if (MusicHeader() is { } listening) return listening;

            // A mode without songs highlights nothing while the song of the mode before plays on, so the player names that song.
            shown ??= currentBeatmapSet;
            // A set of several songs names the one of the chart in view.
            var chart = highlighted is { } row && ReferenceEquals(row.Set, shown) ? row.Difficulty
                : ReferenceEquals(shown, currentBeatmapSet) ? currentDifficulty
                : null;

            bool hasTrack = hasMusicTrack;
            var state = shown != null && musicLoading ? MusicPlayerState.Loading
                : hasTrack ? (songMusic.Paused ? MusicPlayerState.Paused : MusicPlayerState.Playing)
                : MusicPlayerState.NothingToPlay;
            // A song whose audio fails to load leaves nothing to play; next and previous stay enabled while songs are listed, since
            // they are the only way out of it. With nothing listed every button is disabled.
            if (state == MusicPlayerState.NothingToPlay)
                return new NowPlaying("", "", 0, 0, state, CanPrevious: items.Count > 0, CanNext: items.Count > 0);

            double length = songMusic.LengthMs;
            double position = songMusic.PositionMs;
            // Visual snapshots hold the position where the song started, so a shot does not depend on timing.
            if (snapshotDirectory != null) position = MusicTiming.PreviewPoint(shown?.PreviewMsOf(chart) ?? 0.0, length);
            return new NowPlaying(shown?.TitleOf(chart) ?? "", shown?.ArtistOf(chart) ?? "", position, length, state, CanPrevious: true, CanNext: items.Count > 0)
            {
                Liked = shown == null ? null : likedSongs.Contains(shown.SongKeyOf(chart)),
                CanOpen = shown != null
            };
        }

        // Difficulties of one set that are played to one song stand for that song.
        private sealed class OneSong : IEqualityComparer<BeatmapDifficulty>
        {
            public bool Equals(BeatmapDifficulty? one, BeatmapDifficulty? other) =>
                ReferenceEquals(one, other)
                || (one?.ParentSet != null && ReferenceEquals(one.ParentSet, other?.ParentSet) && BeatmapSet.SameSong(one, other));

            public int GetHashCode(BeatmapDifficulty difficulty) =>
                HashCode.Combine(difficulty.ParentSet?.GetHashCode() ?? difficulty.GetHashCode(), BeatmapSet.SongIdOf(difficulty));
        }

        /// <summary>
        /// The listed songs, each once by a difficulty of it, in list order: what the player's next button chooses among, so a
        /// search narrows it.
        /// </summary>
        private List<BeatmapDifficulty> ListedSongs()
        {
            var seen = new HashSet<BeatmapDifficulty>(new OneSong());
            var songs = new List<BeatmapDifficulty>();
            foreach (var item in chartList.Items)
            {
                if (seen.Add(item.Difficulty)) songs.Add(item.Difficulty);
            }
            return songs;
        }

        /// <summary>
        /// Selects the song of <paramref name="of"/> through the chart list, as a click on a row does: its first listed
        /// difficulty, so the list scrolls to it and the preview, art and music follow the same path (update thread).
        /// </summary>
        private void SelectSong(BeatmapDifficulty of)
        {
            if (of.ParentSet is not { } set) return;
            BeatmapDifficulty? difficulty = null;
            foreach (var item in chartList.Items)
            {
                if (!ReferenceEquals(item.Set, set) || !BeatmapSet.SameSong(item.Difficulty, of)) continue;
                difficulty = item.Difficulty;
                break;
            }
            difficulty ??= ChartSearch.FilterDifficulties(set, keymodeTabs.ActiveKeymode, keymodeTabs.Choices)
                .FirstOrDefault(d => BeatmapSet.SameSong(d, of));
            if (difficulty == null) return;

            songSelectScreen.StopGlide();
            songSelectScreen.NoteSelectionMoved();
            chartList.Select(set, difficulty);
        }

        /// <summary>Starts the playing song over from its preview point.</summary>
        private void RestartSong()
        {
            if (currentTrack is { } track && currentBeatmapSet is { } set)
                songMusic.Begin(track, set.PreviewMsOf(currentDifficulty), MusicClockMs());
        }

        /// <summary>The player's next button: a random song of the list that has not played this round, never the one selected while another is listed.</summary>
        private void PlayerNext()
        {
            // A queue with nothing left to go to leaves the button to the shuffle of song select.
            if (NextContinuesQueue())
            {
                if (MenuClick.AskIf(musicPlayer.Next()) || musicPlayer.IsListening) return;
            }
            var selected = highlighted?.Difficulty ?? currentDifficulty;
            if (shuffle.PickNext(ListedSongs(), selected) is not { } next) return;
            MenuClick.Ask();
            var same = new OneSong();
            if (same.Equals(next, selected) && same.Equals(next, currentDifficulty)) RestartSong();
            else SelectSong(next);
        }

        /// <summary>
        /// The player's previous button (see <see cref="MusicTiming.PreviousButton"/>): starts the playing song over when more than
        /// 5 seconds of it have played, otherwise goes back to the song played before it, and starts this one over when there is
        /// none. While a newly selected song is still loading it does nothing, since the song and the time it would act on are the
        /// old ones.
        /// </summary>
        private void PlayerPrevious()
        {
            if (musicPlayer?.IsListening == true)
            {
                MenuClick.Ask();
                musicPlayer.Previous();
                return;
            }
            var asked = MusicTiming.PreviousButton(MusicLoading(), currentTrack != null, songMusic.PlayedMs);
            MenuClick.AskIf(asked != PreviousAction.Ignore);
            switch (asked)
            {
                case PreviousAction.Ignore:
                    return;
                case PreviousAction.Restart:
                    RestartSong();
                    return;
            }
            var library = loadedBeatmaps;
            // A song without a chart in the mode in use is not in the list, so its details would stay empty.
            bool CanReturnTo(BeatmapDifficulty song) => song.ParentSet is { } set && library.Contains(set)
                && ChartSearch.FilterDifficulties(set, keymodeTabs.ActiveKeymode, keymodeTabs.Choices).Any(d => BeatmapSet.SameSong(d, song));
            if (shuffle.Back(CanReturnTo) is { } previous) SelectSong(previous);
            else RestartSong();
        }

        /// <summary>The player's play and pause button; the pause holds until play is pressed or another song starts.</summary>
        private void TogglePlayerPause()
        {
            if (musicPlayer?.IsListening == true)
            {
                MenuClick.Ask();
                musicPlayer.TogglePlay();
                return;
            }
            if (currentTrack is not { } track) return;
            MenuClick.Ask();
            if (songMusic.Paused) songMusic.Resume(track);
            else songMusic.Pause(track);
        }

        /// <summary>Moves the playing song to <paramref name="fraction"/> (0 to 1) of its length, as the seek bar's release asks.</summary>
        private void SeekMusic(double fraction)
        {
            if (musicPlayer?.IsListening == true)
            {
                musicPlayer.Seek(fraction);
                return;
            }
            if (currentTrack is not { } track || track.Length <= 0) return;
            // BASS refuses a position at or past the end, so a seek to 100% would do nothing; just short of it is accepted and the
            // song plays out and loops.
            track.CurrentTime = Math.Min(Math.Clamp(fraction, 0.0, 1.0) * track.Length, track.Length - 50.0);
        }

        // A chart whose notes cannot be read has nothing to judge, and its empty play would be saved as a perfect one.
        private bool LeaveUnreadable(BeatmapDifficulty diff)
        {
            if (diff.IsLoaded) return false;
            LeavePlay();
            notificationOverlay.Post(Texts.Messages.SongNoticeTitle(), Texts.Messages.SongUnreadable(), ToastType.Warning);
            return true;
        }

        private sealed record PendingStart(
            int Generation,
            BeatmapSet Set,
            BeatmapDifficulty Difficulty,
            PlayStart Start,
            ScreenState OriginScreen,
            bool HadMusic,
            SongVerification Verification);

        private readonly object pendingStartLock = new();
        private int startVerificationGeneration;
        private PendingStart? pendingStartResult;

        private bool HasSongSelectOverlayOpen =>
            settingsOpen
            || settingsSidebarOpen
            || modSelect?.IsOpen == true
            || IsRulesetOverlayOpen
            || IsProfileOpen
            || musicScreen?.IsOpen == true
            || IsGetMapsOpen
            || skinGallery?.IsOpen == true
            || skinEditorOpen;

        private void CancelPendingStart()
        {
            lock (pendingStartLock)
            {
                Interlocked.Increment(ref startVerificationGeneration);
                pendingStartResult = null;
            }
            if (retryVerifying) CancelRetry();
        }

        private void HandleUnreadableStart(PlayStart start)
        {
            if (start == PlayStart.Retry)
            {
                CancelRetry();
                DiscardWaitingInput();
                if (currentScreen != ScreenState.SongSelect) LeavePlay();
            }
            else
            {
                CancelRetry();
            }
            notificationOverlay.Post(Texts.Messages.SongNoticeTitle(), Texts.Messages.SongUnreadable(), ToastType.Warning);
        }

        private void VerifyBeforeStart(int generation, BeatmapSet set, BeatmapDifficulty diff, PlayStart start, ScreenState originScreen, bool hadMusic)
        {
            var library = songLibrary;
            if (generation != Volatile.Read(ref startVerificationGeneration) || !isRunning || library == null || library.Stopped)
                return;

            SongVerification check;
            try
            {
                check = library.VerifyNow(set);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Console.WriteLine($"[WARN] ERR_START_VERIFY_FAILED: {ChartSoundLoader.SongName(set)}: {ex.Message}");
                check = new SongVerification(SongVerificationStatus.MissingOrUnreadable);
            }

            lock (pendingStartLock)
            {
                if (generation != Volatile.Read(ref startVerificationGeneration) || !isRunning || songLibrary?.Stopped == true)
                    return;
                if (pendingStartResult != null && pendingStartResult.Generation > generation)
                    return;
                pendingStartResult = new PendingStart(generation, set, diff, start, originScreen, hadMusic, check);
            }
        }

        private void UpdatePendingStart()
        {
            PendingStart? pending;
            lock (pendingStartLock)
            {
                pending = pendingStartResult;
                pendingStartResult = null;
            }
            if (pending == null) return;
            if (!isRunning || songLibrary?.Stopped == true)
            {
                if (pending.Start == PlayStart.Retry) CancelRetry();
                return;
            }
            if (pending.Generation != Volatile.Read(ref startVerificationGeneration)) return;

            if (pending.Start == PlayStart.Retry) retryVerifying = false;

            bool screenValid = pending.OriginScreen switch
            {
                ScreenState.SongSelect => currentScreen == ScreenState.SongSelect && !HasSongSelectOverlayOpen,
                ScreenState.Results => currentScreen == ScreenState.Results
                    && (pending.Start == PlayStart.Retry || (!viewingSyntheticChart && !HasSongSelectOverlayOpen && !retryPending)),
                ScreenState.Gameplay => currentScreen == ScreenState.Gameplay && pending.Start == PlayStart.Retry,
                _ => false
            };
            if (!screenValid)
            {
                if (pending.Start == PlayStart.Retry)
                {
                    CancelRetry();
                    DiscardWaitingInput();
                }
                return;
            }

            BeatmapSet targetSet = pending.Set;
            BeatmapDifficulty targetDiff = pending.Difficulty;
            switch (pending.Verification.Status)
            {
                case SongVerificationStatus.MissingOrUnreadable:
                    HandleUnreadableStart(pending.Start);
                    return;
                case SongVerificationStatus.Changed when pending.Verification.Updated is { } updated:
                    var matched = ReadAgain(new List<BeatmapSet> { updated }, pending.Set, pending.Difficulty);
                    if (matched == null)
                    {
                        HandleUnreadableStart(pending.Start);
                        return;
                    }
                    targetSet = matched.Set;
                    targetDiff = matched.Difficulty;
                    break;
            }

            BeginStartGameplay(targetSet, targetDiff, pending.Start, pending.HadMusic, alreadyVerified: true);
            if (pending.Start == PlayStart.Retry) CompleteRetryTransition(pending.HadMusic);
        }

        public void StartGameplay(BeatmapSet set, BeatmapDifficulty diff, PlayStart start = PlayStart.First) =>
            BeginStartGameplay(set, diff, start, retryHadMusic: false, alreadyVerified: false);

        private bool BeginStartGameplay(BeatmapSet set, BeatmapDifficulty diff, PlayStart start, bool retryHadMusic, bool alreadyVerified)
        {
            if (!isRunning || songLibrary?.Stopped == true) return false;
            CancelPendingStart();
            if (!alreadyVerified && snapshotDirectory == null && songLibrary != null)
            {
                if (songLibrary.TryResolveVerified(set, out var resolved))
                {
                    if (resolved.Status == SongVerificationStatus.MissingOrUnreadable)
                    {
                        HandleUnreadableStart(start);
                        return false;
                    }
                    if (resolved.Status == SongVerificationStatus.Changed && resolved.Updated is { } updated)
                    {
                        var matched = ReadAgain(new List<BeatmapSet> { updated }, set, diff);
                        if (matched == null)
                        {
                            HandleUnreadableStart(start);
                            return false;
                        }
                        set = matched.Set;
                        diff = matched.Difficulty;
                    }
                }
                else if (songLibrary.NeedsVerification(set))
                {
                    int generation = Volatile.Read(ref startVerificationGeneration);
                    var originScreen = currentScreen;
                    Task.Run(() => VerifyBeforeStart(generation, set, diff, start, originScreen, retryHadMusic));
                    return true;
                }
            }
            if (speedChangeDebounce.IsPending)
            {
                speedChangeDebounce.Cancel();
                if (SearchUsesRating()) speedSortDeferredWhilePlaying = true;
            }
            if (start == PlayStart.First) CancelRetry();
            returnToProfile = false;
            replayOriginChart = null;
            viewingSyntheticChart = false;
            ClearReplayPlayback();
            resultsRescoreSession.Clear();
            CloseSongSelectRulesetMenu();
            ClearPause();
            replayRecorder.Discard();
            SetRatingsPausedForPlay(true);
            modManager.ActiveMode = diff.Mode;

            // Typing: Rhythm Rating mode judges by the player's Rhythm Judge level; official mode keeps the chart's own windows, or the OD
            // override's. The lane modes are judged by the ruleset chosen in the header menu, which alone sets their OD.
            // "Try again" plays in the layout of the play before it, whatever has been chosen since.
            KeymodeKey playedIn = start == PlayStart.Retry && playKeymode is { } before && before.IsInterchangeableWith(diff.Keymode)
                ? before
                : PlayKeymodeOf(diff);
            playKeymode = playedIn;
            // A layout played in stays in use: songs that arrive later do not move its tab.
            if (start == PlayStart.First && playedIn.Mode == GameMode.Vsrg) vsrgSettings.KeepLayout(playedIn);
            int? rhythmJudgeLevel = RhythmJudgeLevelFor(diff.Mode, playedIn);
            bool official = skinManager.ShowOfficialRatings.Value;
            playOdOverride = official && rhythmJudgeLevel == null ? modManager.OdOverride : null;
            playGlobalAudioOffsetMs = skinManager.AudioOffset.Value;
            playLocalAudioOffsetMs = GetLocalBeatmapOffsetMs(diff);
            playAudioOffsetMs = playGlobalAudioOffsetMs + playLocalAudioOffsetMs;
            playReleaseOffsetMs = skinManager.ReleaseOffsetMs.Value;
            playOffsetsLocked = true;
            ClearGameplayAdjustmentOsd();

            if (diff.Mode == GameMode.Vsrg)
            {
                vsrgGameMode ??= new VsrgGameMode(skinManager, audioManager, scoreProcessor);
                activeGameMode = vsrgGameMode;
                bool isAuto = modManager.IsModActive("autoplay");
                autoplay.IsEnabled = false;
                SwitchBeatmap(set, diff, true, start);
                if (LeaveUnreadable(diff)) return false;
                playLocalAudioOffsetMs = GetLocalBeatmapOffsetMs(diff);
                playAudioOffsetMs = playGlobalAudioOffsetMs + playLocalAudioOffsetMs;

                VsrgModFlags vsrgFlags = modManager.GetActiveVsrgModFlags();
                int randomSeed = (vsrgFlags & VsrgModFlags.Random) != 0 ? Random.Shared.Next(1, int.MaxValue) : 0;
                ResolvedVsrgSettings resolvedVsrg = vsrgSettings.Resolve(playedIn);
                ApplyKeymodeVsrgSkin(resolvedVsrg.ActiveSkin);
                VsrgKeybindMap vsrgKeybinds = vsrgSettings.GetKeybindMap(playedIn);
                VsrgRulesetChoice rules = VsrgRulesetChoice.Parse(resolvedVsrg.ActiveRulesetId);
                // Null for the chart's own OD, and for Etterna and Rhythm Judge rules, which judge by their level.
                playOdOverride = rules.OverallDifficulty;
                var vsrgConfig = new GameModeSessionConfig
                {
                    Set = set,
                    Difficulty = diff,
                    Keymode = playedIn,
                    PlaybackRate = PlaybackRate,
                    AudioOffsetMs = playAudioOffsetMs,
                    VisualOffsetMs = skinManager.VisualOffset.Value,
                    ReleaseOffsetMs = playReleaseOffsetMs,
                    IsAutoplay = isAuto,
                    OfficialMode = official,
                    JudgeLevel = rules.JudgeLevel,
                    OdOverride = playOdOverride,
                    ActiveModIds = modManager.GetActiveMods().Select(m => m.Id).ToList(),
                    VsrgModFlags = vsrgFlags,
                    RandomSeed = randomSeed,
                    VsrgRulesetId = rules.RulesetId,
                    RhythmJudgeLevel = rules.RhythmJudgeLevel ?? RhythmJudgeRules.DefaultLevel,
                    VsrgScrollPixelsPerSecond = resolvedVsrg.ScrollSpeedPxPerSec,
                    VsrgUpscroll = resolvedVsrg.Upscroll,
                    VsrgScratchSide = resolvedVsrg.ScratchSide,
                    VsrgReceptorPosition = resolvedVsrg.PlayerReceptorPosition,
                    VsrgSplitPlayfield = resolvedVsrg.SplitPlayfield,
                    KeybindMap = vsrgKeybinds,
                    ReplayRecorder = replayRecorder,
                    // Recorded even when it cannot be saved: the results judge the play again from its inputs.
                    RecordReplay = !isAuto,
                    ProfileId = skinManager.PlayerProfileId.Value,
                    PlayerName = ActiveRecordedPlayerName(),
                    StoryboardVisualsEnabled = false,
                    PlayedAtUtc = DateTimeOffset.UtcNow
                };
                vsrgGameMode.NoteSoundOutput = ChartSounds;
                vsrgGameMode.BeginSession(vsrgConfig);
                vsrgGameMode.VsrgPlayfield.URBar.SetActiveRuleset(ResolveLiveUrBarRuleset(playedIn, diff.OverallDifficulty));
                ResetPlayEnd(vsrgGameMode.ActiveDifficulty ?? diff);
                return false;
            }

            activeGameMode = typingGameMode;
            // Only the override goes past OD 10; a chart's own OD stops there, as in the original game.
            scoreProcessor.MaxOverallDifficulty = playOdOverride != null ? OdOverrideMod.Max : ScoreProcessor.ChartMaxOverallDifficulty;
            scoreProcessor.JudgeLevel = null;
            scoreProcessor.RhythmJudgeLevel = rhythmJudgeLevel;
            scoreProcessor.OfficialRtMode = official && rhythmJudgeLevel == null;
            scoreProcessor.SpeedScalesOd = skinManager.OfficialRtSpeedScalesOd.Value;
            scoreProcessor.SpeedMultiplier = PlaybackRate;
            // Without a ruleset the bar draws the windows the play is judged with.
            playfield.URBar.SetActiveRuleset(null);
            autoplay.IsEnabled = modManager.IsModActive("autoplay");
            playfield.ScoreHUD.IsAutoplay = autoplay.IsEnabled;

            SwitchBeatmap(set, diff, true, start);
            if (LeaveUnreadable(diff)) return false;
            playLocalAudioOffsetMs = GetLocalBeatmapOffsetMs(diff);
            playAudioOffsetMs = playGlobalAudioOffsetMs + playLocalAudioOffsetMs;
            // Only now, because the file can have another overall difficulty than when it was listed.
            scoreProcessor.OverallDifficulty = playOdOverride ?? diff.OverallDifficulty;
            ResetPlayEnd(diff);

            // Recorded even when it cannot be saved: the results judge the play again from its inputs.
            if (!autoplay.IsEnabled && !modManager.IsModActive("autoplay"))
            {
                BeatmapSet replaySet = activeStoryboardHasAny && !set.HasStoryboard
                    ? new BeatmapSet { Meta = set.Meta, TimingPoints = set.TimingPoints, HasStoryboard = true }
                    : set;
                TickJudgeWindows pressWindows = scoreProcessor.TickWindows;
                TickJudgeWindows? officialReleaseWindows = scoreProcessor.ActiveOfficialRtMode
                    ? OfficialRtRules.ScaleReleaseWindows(pressWindows)
                    : null;
                replayRecorder.Start(
                    replaySet,
                    diff,
                    pressWindows,
                    PlaybackRate,
                    playAudioOffsetMs,
                    skinManager.VisualOffset.Value,
                    playReleaseOffsetMs,
                    activeModIds: modManager.GetActiveMods().Select(m => m.Id),
                    odOverride: playOdOverride,
                    profileId: skinManager.PlayerProfileId.Value,
                    playerName: ActiveRecordedPlayerName(),
                    storyboardVisualsEnabled: skinManager.StoryboardVisuals.Value,
                    isAutoplay: false,
                    playedAtUtc: DateTimeOffset.UtcNow,
                    rhythmJudgeLevel: rhythmJudgeLevel,
                    releaseWindows: officialReleaseWindows);
            }
            return false;
        }

        /// <summary>
        /// Stops the clock and the music where they are and opens the pause menu (update thread). Nothing is judged while paused
        /// because the playfield is not updated. A hold whose key stays down carries on; one let go during the pause must be
        /// pressed again within the miss window after the resume (<see cref="PlayfieldDrawable.PauseHolds"/>). A key that stays
        /// down cannot hit a note, because its auto-repeats are not presses.
        /// </summary>
        private void PausePlay() => HoldPlay(PauseCause.Player);

        private void HoldPlay(PauseCause cause)
        {
            if (paused || currentScreen != ScreenState.Gameplay || leadIn == null) return;
            pausedAtWallMs = NowMs();
            leadIn.Pause();
            playfield.HitSounds?.Pause();
            chartSoundLoader?.StopAll();
            if (!IsWatchingReplay)
            {
                double rawChartMs = masterClock.CurrentTime;
                if (activeGameMode is VsrgGameMode vsrgMode)
                {
                    vsrgMode.Pause(
                        InputTiming.MillisecondsToTicks(rawChartMs),
                        rawChartMs - vsrgMode.VsrgPlayfield.JudgementOffsetMs,
                        pausedAtWallMs);
                }
                else
                {
                    // The clock does not go back into a pause, so its tick is stored as it is; a recorded play judges it in whole ticks.
                    long pauseTicks = InputTiming.MillisecondsToTicks(rawChartMs);
                    playfield.PauseHolds(replayRecorder.IsRecording
                        ? InputTiming.TicksToMilliseconds(pauseTicks - InputTiming.PressOffsetTicks(playAudioOffsetMs, scoreProcessor.RatePermille))
                        : JudgedEventTime(rawChartMs));
                    replayRecorder.BeginPause(pauseTicks, pausedAtWallMs);
                }
            }
            playHolds.Reset();
            ClearGameplayAdjustmentOsd();
            pauseMenu.Reset(cause, NowMs(), showLocalOffset: CanAdjustCurrentChartOffset, localOffsetMs: GetLocalBeatmapOffsetMs(currentDifficulty));
            // Before the menu is drawn for the first time, so that no frame promises a sound that is not there.
            pauseMenu.ShowOutput(audioManager.HasOutput);
            // Pausing is a keyboard action, so the menu opens with its focus marked; a left-button press hides the mark as elsewhere.
            focusVisibility.NoteKey(Key.Down);
            paused = true;
        }

        /// <summary>Closes the pause menu and lets the clock and the music run on at once from where they stopped (update thread).</summary>
        private void ResumePlay()
        {
            // Without its music the play cannot go on: it is played again or left.
            if (!paused || pauseMenu.MusicLost) return;
            // Opening the music takes a moment, which must not count as time played.
            OpenOwedMusic();
            paused = false;
            playfield.HitSounds?.Continue();
            double now = NowMs();
            // A play still waiting for its sounds stays held; it starts when they are there.
            if (!awaitingSounds)
            {
                retry.Ready();
                leadIn?.Resume();
            }
            if (!IsWatchingReplay)
            {
                if (activeGameMode is VsrgGameMode vsrgMode)
                {
                    vsrgMode.Resume(now);
                }
                else
                {
                    playfield.ResumeHolds();
                    replayRecorder.EndPause(now);
                }
            }
            // The wait before the results is wall-clock time, which the pause must not use up.
            if (!double.IsNaN(resultsDueMs)) resultsDueMs += now - pausedAtWallMs;
            playHolds.Reset();
        }

        /// <summary>Forgets a pause and any half-held key, for a play that starts or ends.</summary>
        private void ClearPause()
        {
            paused = false;
            playHolds.Reset();
            pauseMenu.Reset();
            EndChartSoundPlay();
        }

        private static long WholeMs(double milliseconds) => (long)Math.Round(milliseconds);

        // The hold meters and a retry's screen change read this clock instead of the wall clock while a visual snapshot or a test
        // holds it, so a frame shows an exact moment; -1 follows the wall clock.
        private long frozenHoldClockMs = -1;

        private long HoldClockMs(double wallMs)
        {
            long frozen = Volatile.Read(ref frozenHoldClockMs);
            return frozen >= 0 ? frozen : WholeMs(wallMs);
        }

        private void HoldPressed(HoldAction action, bool repeat, double timestampMs)
        {
            // A second press of the retry key while the screen fell black must not start the chart a second time.
            if (paused || (deliveringHeldInput && action == HoldAction.Retry)) return;
            if (playHolds.Press(action, repeat, HoldClockMs(timestampMs), skinManager.HoldMs(action))) PerformHold(action);
        }

        private void HoldReleased(HoldAction action, double timestampMs)
        {
            long now = HoldClockMs(timestampMs);
            // As on the tick: the screen starts to fall black before the full meter empties.
            if (action == HoldAction.Retry && playHolds.Progress(action, now) >= 1f) RequestRetry(fromHold: true);
            if (playHolds.Release(action, now)) PerformHold(action);
        }

        private void PerformHold(HoldAction action)
        {
            if (action == HoldAction.Pause) PausePlay();
            else RequestRetry();
        }

        public void ReturnToSongSelect()
        {
            CancelPendingStart();
            EndRecording();
            playKeymode = null;
            returnToProfile = false;
            ClearReplayPlayback();
            if (replayOriginChart is { } origin)
            {
                currentBeatmapSet = origin.Set;
                currentDifficulty = origin.Diff;
                wallpaperPath = origin.Diff.BackgroundFilePath ?? origin.Set.BackgroundFilePath;
                replayOriginChart = null;
            }
            else if (viewingSyntheticChart)
            {
                currentBeatmapSet = null;
                currentDifficulty = null;
                wallpaperPath = null;
            }
            viewingSyntheticChart = false;
            resultsRescoreSession.Clear();
            playResult = null;
            bool musicLost = pauseMenu.MusicLost || currentTrack?.ReadFailed == true;
            if (musicLost)
            {
                ReleaseTrack();
                masterClock.ChangeSource(songClock = new SongClock(null, PlaybackRate));
            }
            // Leaving during the lead-in must not keep the clock below zero: song select follows the track itself.
            if (leadIn != null && currentTrack != null) masterClock.ChangeSource(currentTrack);
            leadIn = null;
            gameplayMarks = null;
            playFirstObjectMs = null;
            ClearGameplayAdjustmentOsd();
            // The screen changes first: a frame drawn in between would show the results screen without its numbers. The
            // pause is forgotten after it, so that frame does not show the play undimmed either.
            currentScreen = ScreenState.SongSelect;
            // The player chose this chart over whatever the search still finds, so its rows come without choosing another.
            answered = (searchQuery, keymodeTabs.ActiveKeymode);
            CancelRetry();
            ClearPause();
            ResetPlayEnd(null);
            // Quitting mid-map leaves keys down and effects live; a track that keeps playing means no chart load follows to clear them.
            if (activeGameMode is VsrgGameMode vsrgMode)
                vsrgMode.Flush();
            else
                playfield.Flush();
            ApplyKeymodeVsrgSkin(vsrgSettings.ActiveSkin.Value);
            activeGameMode = typingGameMode;
            DisposeActiveStoryboard();
            Volatile.Write(ref gameplayTimeMs, double.NegativeInfinity);
            // The pointer moved over the play and the results, not over song select, so the position held from before is out of date.
            songSelectScreen.ClearHover();
            songSelectScreen.SetFocus(SongSelectFocus.List);
            dropSpaceThisTick = true;
            if (speedSortDeferredWhilePlaying)
            {
                speedSortDeferredWhilePlaying = false;
                if (SearchUsesRating()) RefreshSearch();
            }

            if (currentBeatmapSet != null && currentDifficulty != null)
            {
                if (musicLost)
                {
                    // The song is opened afresh on a worker: a drive that does not answer would hold up the game.
                    RequestPreview(currentBeatmapSet, currentDifficulty);
                }
                // A chart with a preview clip or a different song leaves the play's track for its own preview.
                else if (currentTrack != null
                    && BeatmapSet.ClipOf(currentDifficulty) == null
                    && string.Equals(currentTrackSongKey, currentBeatmapSet.SongKeyOf(currentDifficulty), StringComparison.Ordinal))
                {
                    currentTrack.SetRate(PlaybackRate, PreservePitch);
                    songMusic.Begin(currentTrack, currentBeatmapSet.PreviewMsOf(currentDifficulty), MusicClockMs());
                }
                else
                {
                    SwitchBeatmap(currentBeatmapSet, currentDifficulty, false);
                }
            }
        }

        private static string KeyToString(Key key) => key switch
        {
            Key.Space => "SPACE",
            >= Key.A and <= Key.Z => key.ToString().ToUpperInvariant(),
            >= Key.Number0 and <= Key.Number9 => ((char)('0' + (key - Key.Number0))).ToString(),
            >= Key.Keypad0 and <= Key.Keypad9 => ((char)('0' + (key - Key.Keypad0))).ToString(),
            Key.Semicolon => ";",
            Key.Comma => ",",
            Key.Period => ".",
            Key.Slash => "/",
            Key.BackSlash => "\\",
            Key.Minus => "-",
            Key.Plus => "+",
            _ => key.ToString().ToUpperInvariant()
        };

        private void ProcessQueuedInput(double frameStampMs)
        {
            // While the screen falls black the input waits for the play that comes.
            if (retryPending || retryVerifying)
            {
                inputFrameStampMs = frameStampMs;
                return;
            }

            // The window queues a key press before the character it types, so characters are taken first: a character taken in this
            // tick always has its key press in the keys taken just after, and a key is never dispatched a tick after its character.
            inputQueue.DequeueText(typedCharacters);
            inputQueue.DequeueAll(keyEventBuffer, mouseEventBuffer, scrollEventBuffer);
            TakeHeldBack(typedCharacters, heldBackCharacters);
            TakeHeldBack(keyEventBuffer, heldBackKeys);
            TakeHeldBack(mouseEventBuffer, heldBackPointer);
            TakeHeldBack(scrollEventBuffer, heldBackScrolls);
            inputFrameStampMs = frameStampMs;

            // Keys first, then typed characters, then the pointer's moves and buttons in the order they happened, then the
            // wheel, so a key that opens an overlay also routes the characters typed after it in the same tick.
            dropSpaceThisTick = false;
            for (int i = 0; i < keyEventBuffer.Count; i++)
            {
                if (HoldBack(keyEventBuffer, i, heldBackKeys)) break;
                var ke = keyEventBuffer[i];
                if (ke.Down)
                {
                    keyText.KeyPressed(ke.Key, ke.Modifiers, ke.TimestampMs, ke.Repeat);
                    inputStack.KeyDown(ke);
                }
                else
                {
                    keyText.KeyReleased(ke.Key);
                    inputStack.KeyUp(ke);
                }
            }

            for (int i = 0; i < typedCharacters.Count; i++)
            {
                if (HoldBack(typedCharacters, i, heldBackCharacters)) break;
                var typed = typedCharacters[i];
                // Matched by the moment of the window pump, not by tick: a character can come a tick after its key.
                if (keyText.TakesCharacter(typed.TimestampMs, typed.Repeat, typed.Character)) continue;
                routedText = typed;
                inputStack.Text(typed.Character);
            }
            dropSpaceThisTick = false;

            for (int i = 0; i < mouseEventBuffer.Count; i++)
            {
                if (HoldBack(mouseEventBuffer, i, heldBackPointer)) break;
                var me = mouseEventBuffer[i];
                currentInputModifiers = me.Modifiers;
                if (me.Kind == MouseEventKind.Move)
                {
                    inputStack.PointerMove(me.Position, me.TimestampMs);
                    continue;
                }
                if (me.Button == MouseButton.Right)
                {
                    if (me.Down) inputStack.SecondaryPointerDown(me.Position, me.TimestampMs);
                    continue;
                }
                if (me.Button != MouseButton.Left) continue;
                if (me.Down) inputStack.PointerDown(me.Position, me.TimestampMs, me.Modifiers);
                else inputStack.PointerUp(me.Position, me.TimestampMs);
            }

            for (int i = 0; i < scrollEventBuffer.Count; i++)
            {
                if (HoldBack(scrollEventBuffer, i, heldBackScrolls)) break;
                var se = scrollEventBuffer[i];
                currentInputModifiers = se.Modifiers;
                inputStack.Wheel(se.WheelDelta, se.Position, se.Modifiers, se.TimestampMs);
            }
            currentInputModifiers = ModifierKeys.None;
            FinishInput(frameStampMs);
        }

        private void CycleWindowMode()
        {
            skinManager.WindowMode.Value = WindowModes.Other(skinManager.WindowMode.Value);
        }

        /// <summary>
        /// What the input layers ask of the game (see <see cref="IGameInputHost"/>); each member performs the action of the
        /// key or click it stands for, on the update thread.
        /// </summary>
        private sealed partial class InputHost : IGameInputHost
        {
            private readonly Game game;

            public InputHost(Game game)
            {
                this.game = game;
            }

            public ScreenState CurrentScreen => game.currentScreen;

            public ModifierKeys CurrentModifiers => game.currentInputModifiers;

            public Vector2 ToCanvas(Vector2 windowPoint, float canvasWidth, float canvasHeight) => game.ToCanvas(windowPoint, canvasWidth, canvasHeight);

            public VolumeControlState Volume => game.volumeControl;

            public VolumeHit VolumeHitAt(Vector2 windowPoint) =>
                VolumeControlLayout.Hit(windowPoint, game.WindowSize.Width, game.WindowSize.Height, game.IsMenuRailShown);

            public void RequestScreenshot() => game.RequestScreenshot();

            public void CycleWindowMode() => game.CycleWindowMode();

            public bool ToggleGallery()
            {
                if (game.skinGallery is not { } gallery) return false;
                gallery.IsOpen = !gallery.IsOpen;
                if (gallery.IsOpen) game.CancelPendingStart();
                return true;
            }

            public bool GalleryOpen => game.skinGallery?.IsOpen == true;

            public void CloseGallery()
            {
                if (game.skinGallery is { } gallery) gallery.IsOpen = false;
            }

            public void HandleGalleryKey(Key key)
            {
                if (game.skinGallery is not { } gallery) return;
                gallery.HandleKey(key);
                game.skinManager.InterfaceMode.Value = gallery.Mode;
            }

            public bool SettingsOpen => game.settingsOpen;

            public bool SkinEditorOpen => game.skinEditorOpen;

            public SkinEditorScreen SkinEditor => game.skinEditor;

            public void OpenSettings() => game.OpenSettings();

            public void CloseSettings() => game.CloseSettings();

            public bool SettingsSidebarOpen => game.settingsSidebarOpen;

            public void OpenSettingsSidebar() => game.OpenSettingsSidebar();

            public void CloseSettingsSidebar() => game.CloseSettingsSidebar();

            public bool HasSearchQuery => game.searchQuery.Length > 0;

            public bool IsSearchFocused => game.songSelectScreen.FocusedStop == SongSelectFocus.Search;

            public bool HasPendingSearchText(double timestampMs) => game.keyText.HasPriorPendingText(timestampMs);

            public void TypeSearch(char character)
            {
                if (character == ' ' && game.dropSpaceThisTick)
                {
                    game.dropSpaceThisTick = false;
                    return;
                }
                game.songSelectScreen.SetFocus(SongSelectFocus.Search);
                game.searchQuery += character;
                game.SearchChanged();
            }

            public void EraseSearch(bool wholeQuery)
            {
                if (game.searchQuery.Length == 0) return;
                game.searchQuery = wholeQuery ? "" : game.searchQuery[..^1];
                if (game.searchQuery.Length > 0) game.songSelectScreen.SetFocus(SongSelectFocus.Search);
                else if (game.songSelectScreen.FocusedStop == SongSelectFocus.Search) game.songSelectScreen.SetFocus(SongSelectFocus.List);
                game.SearchChanged();
            }

            public void ClearSearch()
            {
                bool hadQuery = game.searchQuery.Length > 0;
                game.searchQuery = "";
                if (game.songSelectScreen.FocusedStop == SongSelectFocus.Search) game.songSelectScreen.SetFocus(SongSelectFocus.List);
                if (hadQuery) game.SearchChanged(immediately: true);
            }

            public void CycleSort()
            {
                game.searchSort = (SortMode)(((int)game.searchSort + 1) % Enum.GetValues<SortMode>().Length);
                game.SearchChanged(immediately: true);
            }

            public void RefreshLibrary() => game.RefreshLibrary();

            public void OpenMods() => game.OpenMods();

            public void MoveSelection(int direction, bool repeat)
            {
                if (repeat) game.previewDebounce.KeyRepeated(game.inputFrameStampMs);
                // The list follows the selection, so a glide that carried it elsewhere ends, and the arrow keys have the focus on it.
                game.songSelectScreen.StopGlide();
                game.songSelectScreen.NoteSelectionMoved();
                if (direction < 0) game.chartList.SelectPrevious();
                else game.chartList.SelectNext();
                game.KeepLayoutOfChoice();
            }

            public void ConfirmSelection() => game.ConfirmSelection();

            public void MoveSongSelectFocus(int direction) => game.songSelectScreen.MoveFocus(direction);

            public bool ActivateSongSelectButton()
            {
                switch (game.songSelectScreen.FocusedStop)
                {
                    case SongSelectFocus.Rail:
                        if (game.songSelectScreen.FocusedRailEntry is not { } entry) return false;
                        game.OpenFromRail(MenuRail.IndexOf(entry));
                        return true;
                    case SongSelectFocus.Tabs:
                        return game.songSelectScreen.OpenLayoutMenu() || MenuClick.AskIf(game.CycleKeymodeTab(1));
                    case SongSelectFocus.Ruleset:
                        return MenuClick.AskIf(game.ToggleSongSelectRulesetMenu());
                    case SongSelectFocus.Speed:
                        game.ResetSongSelectSpeed();
                        return true;
                    case SongSelectFocus.Mods:
                        MenuClick.Ask();
                        game.OpenMods();
                        return true;
                    case SongSelectFocus.Settings:
                        MenuClick.Ask();
                        game.OpenSettingsSidebar();
                        return true;
                    case SongSelectFocus.Difficulties:
                        // With no drawn button under the focus, Enter falls through to playing the selection.
                        if (game.songSelectScreen.FocusedPillItem() is not { } item) return false;
                        game.ChooseDifficulty(item);
                        return true;
                    case SongSelectFocus.LocalOffset:
                        return game.ResetSelectedSongSelectOffset();
                    case SongSelectFocus.ScoreScope:
                        return game.songSelectScreen.ToggleScoreSpeedScope();
                    case SongSelectFocus.ScoreMode:
                        return MenuClick.AskIf(game.songSelectScreen.ToggleScoreMode());
                    case SongSelectFocus.Scores:
                        return game.songSelectScreen.ActivateFocusedScore();
                    default:
                        return false;
                }
            }

            public bool MoveSongSelectDifficulty(int direction) => game.songSelectScreen.MovePill(direction);

            public bool MoveSongSelectScoreMode(int direction) =>
                game.songSelectScreen.MoveScoreSpeedScope(direction) || game.songSelectScreen.MoveScoreMode(direction);

            // Up and Down belong to the focused control: the menu rail or the score rows.
            public bool MoveSongSelectScore(int direction) =>
                game.songSelectScreen.MoveRail(direction) || game.songSelectScreen.MoveScoreSelection(direction);

            public bool CycleSongSelectKeymode(int direction) => game.CycleKeymodeTab(direction);

            public bool IsSongSelectRulesetMenuOpen => game.rulesetMenuOpen;

            public bool HandleSongSelectRulesetMenuKey(Key key) => game.HandleSongSelectRulesetMenuKey(key);

            public void CloseSongSelectRulesetMenu() => game.CloseSongSelectRulesetMenu();

            public bool MoveSongSelectTopControl(int direction) => game.MoveSongSelectTopControl(direction);

            public bool MoveSongSelectTopControl(int direction, ModifierKeys modifiers) => game.MoveSongSelectTopControl(direction, modifiers);

            public bool AdjustFocusedSongSelectOffset(int deltaMs) =>
                game.songSelectScreen.FocusedStop == SongSelectFocus.LocalOffset && game.AdjustSelectedSongSelectOffset(deltaMs);

            public bool TryScrollSongSelectOffset(float notches, Vector2 windowPoint)
            {
                if (!float.IsFinite(notches) || notches == 0f || game.rulesetMenuOpen || game.songSelectScreen.IsModeMenuOpen)
                    return false;
                var canvas = game.ToCanvas(windowPoint, SongSelectScreen.CanvasWidth, SongSelectScreen.CanvasHeight);
                if (!game.songSelectScreen.IsOverLocalOffset(canvas)) return false;
                bool fine = game.currentInputModifiers.HasFlag(ModifierKeys.Shift) || game.currentInputModifiers.HasFlag(ModifierKeys.Alt);
                int step = fine ? ChartStateStore.FineStepMs : ChartStateStore.CoarseStepMs;
                int count = Math.Max(1, (int)MathF.Round(MathF.Min(MathF.Abs(notches), 1000f)));
                game.AdjustSelectedSongSelectOffset((notches > 0f ? 1 : -1) * step * count);
                return true;
            }

            public void PressSongSelect(Vector2 windowPoint, double timestampMs) =>
                PressSongSelect(windowPoint, timestampMs, ModifierKeys.None);

            public void PressSongSelect(Vector2 windowPoint, double timestampMs, ModifierKeys modifiers)
            {
                var canvas = game.ToCanvas(windowPoint, SongSelectScreen.CanvasWidth, SongSelectScreen.CanvasHeight);
                // Asked by every press, so only the press right after a choosing one can complete a double click on it.
                var doubleClicked = game.songSelectScreen.TakeDoubleClick(canvas, timestampMs);
                if (doubleClicked != null && !game.chartList.Items.Any(i => ReferenceEquals(i.Difficulty, doubleClicked.Difficulty)))
                    doubleClicked = null;
                if (game.rulesetMenuOpen)
                {
                    if (game.songSelectScreen.HitAt(canvas) is { } menuHit
                        && (menuHit.Hit.Action is SongSelectHit.RulesetChoiceAction or SongSelectHit.RulesetAction
                            || SongSelectHit.IsScoringPopoverAction(menuHit.Hit.Action)))
                    {
                        game.ClickSongSelectWithModifiers(menuHit.Hit, menuHit.Item, modifiers);
                        return;
                    }
                    // A press beside an open list only closes it, so that nothing under it acts as well.
                    MenuClick.Ask();
                    game.CloseSongSelectRulesetMenu();
                    return;
                }
                bool modeMenuWasOpen = game.songSelectScreen.IsModeMenuOpen;
                if (game.songSelectScreen.PressModeMenu(canvas, out var pick))
                {
                    if (pick is { } chosenMode)
                    {
                        // As after a click on a tab, the arrow keys and Enter act on the list. A switch keeps its list.
                        if (chosenMode.Action == SongSelectHit.ModeChoiceAction) game.songSelectScreen.SetFocus(SongSelectFocus.List);
                        game.ChooseMode(chosenMode);
                    }
                    return;
                }
                // The press closed a list of modes from beside it.
                if (modeMenuWasOpen) return;
                if (game.songSelectScreen.PressSeek(canvas)) return;
                if (game.songSelectScreen.PressList(canvas, timestampMs, doubleClicked)) return;
                if (game.songSelectScreen.HitAt(canvas) is { } hit)
                    game.ClickSongSelectWithModifiers(hit.Hit, hit.Item, modifiers);
                else if (game.songSelectScreen.FocusedStop == SongSelectFocus.Search)
                    game.songSelectScreen.SetFocus(SongSelectFocus.List);
            }

            public void MoveSongSelectPointer(Vector2 windowPoint, double timestampMs) =>
                game.songSelectScreen.PointerMoved(game.ToCanvas(windowPoint, SongSelectScreen.CanvasWidth, SongSelectScreen.CanvasHeight), timestampMs);

            public void ReleaseSongSelect(Vector2 windowPoint, double timestampMs)
            {
                var canvas = game.ToCanvas(windowPoint, SongSelectScreen.CanvasWidth, SongSelectScreen.CanvasHeight);
                if (game.songSelectScreen.ReleaseSeek(canvas) is double seekTo)
                {
                    game.SeekMusic(seekTo);
                    return;
                }
                // The click is on what the press landed on, not on whatever the list has eased under that point since.
                if (game.songSelectScreen.ReleaseList(canvas, timestampMs, out var clicked) == DragOutcome.Click && clicked is { } press)
                    game.ClickSongSelect(press.Hit, press.Item);
            }

            public void ScrollSongList(float notches)
            {
                if (game.rulesetMenuOpen)
                {
                    game.CloseSongSelectRulesetMenu();
                    return;
                }
                // A wheel notch moves the list two rows; the selection stays where it is.
                game.songSelectScreen.Scroll(-notches * 2f, game.chartList.Items.Count);
            }

            public bool TryScrollSongSelectScores(float notches, Vector2 windowPoint)
            {
                if (game.rulesetMenuOpen)
                {
                    game.CloseSongSelectRulesetMenu();
                    return true;
                }
                var canvas = game.ToCanvas(windowPoint, SongSelectScreen.CanvasWidth, SongSelectScreen.CanvasHeight);
                if (!game.songSelectScreen.IsOverScores(canvas)) return false;
                game.songSelectScreen.ScrollScores(notches);
                return true;
            }

            public bool TryStepSongSelectSpeedWheel(float notches, Vector2 windowPoint, ModifierKeys modifiers)
            {
                if (game.currentScreen != ScreenState.SongSelect || IsSongSelectHeaderPopupOpen) return false;
                var canvas = game.ToCanvas(windowPoint, SongSelectScreen.CanvasWidth, SongSelectScreen.CanvasHeight);
                if (!game.songSelectScreen.IsOverSpeedChip(canvas)) return false;
                if (notches == 0f || !float.IsFinite(notches)) return true;
                if (game.songSelectScreen.FocusedStop == SongSelectFocus.Search)
                    game.songSelectScreen.SetFocus(SongSelectFocus.List);
                int notchCount = Math.Max(1, (int)MathF.Round(MathF.Abs(notches)));
                int stepSize = modifiers.HasFlag(ModifierKeys.Shift) ? PlaybackSpeed.ShiftStepCount : 1;
                game.StepSongSelectSpeed((notches > 0f ? 1 : -1) * notchCount * stepSize);
                return true;
            }

            public void StepSongSelectSpeed(int deltaSteps) => game.StepSongSelectSpeed(deltaSteps);

            public void ResetSongSelectSpeed() => game.ResetSongSelectSpeed();

            public void ReturnToSongSelect()
            {
                if (game.resultsRulesetPickerOpen)
                {
                    game.SetResultsRulesetPickerOpen(false);
                    return;
                }
                game.LeavePlay();
            }

            public void RetryPlay() => game.RequestRetry();

            public void ClickResults(Vector2 windowPoint) => game.HandleResultsClick(windowPoint);

            public void MoveResultsFocus(int direction)
            {
                if (game.resultsButtons is { } buttons)
                {
                    var focusable = buttons
                        .Where(b => b.Action != PlayResult.RescorePickerAreaAction)
                        .Select(b => b.Action)
                        .ToList();
                    game.resultsControls.MoveFocus(focusable, direction);
                }
            }

            public void ActivateResultsFocus() => game.PerformResultsAction(game.resultsControls.FocusedAction);

            public bool MoveResultsScoreMode(int direction) => game.MoveResultsScoreMode(direction);

            public bool CycleResultsRuleset(int direction) => game.CycleResultsRuleset(direction);

            public void MoveResultsPointer(Vector2 windowPoint) =>
                game.resultsControls.PointerMoved(game.ToCanvas(windowPoint, ResultsCanvasWidth, ResultsCanvasHeight));

            public bool IsAutoplay => game.activeGameMode is VsrgGameMode vsrg
                ? (vsrg.IsAutoplay || vsrg.IsWatchingReplay)
                : (game.autoplay.IsEnabled || game.IsWatchingReplay);

            public bool TrySkipIntro() => game.TrySkipIntro();

            public bool TryAdjustGameplayScrollSpeed(int direction, bool fine) => game.TryAdjustGameplayScrollSpeed(direction, fine);

            public bool TryAdjustGameplayBeatmapOffset(int deltaMs) => game.TryAdjustGameplayBeatmapOffset(deltaMs);

            public bool TryAdjustGameplayBeatmapOffset(int deltaMs, Key key) => game.TryAdjustGameplayBeatmapOffset(deltaMs, key);

            public bool TryResetGameplayBeatmapOffset() => game.TryResetGameplayBeatmapOffset();

            public bool IsOverSkipButton(Vector2 windowPoint) => game.SkipButtonRect().Contains(windowPoint);

            // A saved file can hold any key; one a play uses would break the play, so it counts as none.
            public Key? FreeTypingKey => game.skinManager.FreeTypingKey.Value is { } key && FreeTypingKeys.IsBindable(key) ? key : null;

            public bool IsFreeTypingOpen => game.activeGameMode is not VsrgGameMode && !game.IsWatchingReplay && game.playfield.Typing.Free.IsOpen;

            public bool ToggleFreeTyping(in TimestampedKeyEvent e)
            {
                if (game.activeGameMode is VsrgGameMode) return false;
                double rawMs = game.RawEventTime(e.TimestampMs, game.inputFrameStampMs);
                if (IsAutoplay || !game.playfield.ToggleFreeTyping(game.TypingInputTimes(rawMs, typed: true).JudgedMs)) return false;
                game.replayRecorder.RecordFreeTypingToggle(InputTiming.MillisecondsToTicks(rawMs));
                DropTextOfKey(e);
                return true;
            }

            public void DropTextOfKey(in TimestampedKeyEvent e) => game.keyText.Taken(e.Key, e.Modifiers, e.TimestampMs);

            public void PlayfieldText(char character)
            {
                if (game.activeGameMode is VsrgGameMode) return;
                // A held key repeats its character; only the first press types.
                if (game.routedText.Repeat) return;
                double rawMs = game.RawEventTime(game.routedText.TimestampMs, game.inputFrameStampMs);
                double time = game.TypingInputTimes(rawMs, typed: true).JudgedMs;
                bool typingActive = game.playfield.Typing.Free.IsOpen || game.playfield.Typing.IsActive(time);
                game.playfield.HandleText(character, time);
                if (typingActive)
                    game.replayRecorder.RecordTypingChar(InputTiming.MillisecondsToTicks(rawMs), character);
            }

            public void PlayfieldKeyDown(in TimestampedKeyEvent e)
            {
                double rawMs = game.RawEventTime(e.TimestampMs, game.inputFrameStampMs);
                double judgedTime = game.JudgedEventTime(rawMs);
                long rawTicks = InputTiming.MillisecondsToTicks(rawMs);

                // Nothing is judged while the clock waits for the chart's sounds.
                if (game.awaitingSounds) return;

                if (game.activeGameMode is VsrgGameMode vsrg)
                {
                    vsrg.HandleKeyDown(e.Key, e.Repeat, rawTicks, judgedTime);
                    return;
                }

                if (e.Key is Key.BackSpace or Key.Delete && !e.Repeat)
                {
                    double typedAt = game.TypingInputTimes(rawMs, typed: true).JudgedMs;
                    bool typingActive = game.playfield.Typing.Free.IsOpen || game.playfield.Typing.IsActive(typedAt);
                    game.playfield.HandleBackspace(typedAt);
                    if (typingActive)
                        game.replayRecorder.RecordTypingBackspace(rawTicks);
                }
                string key = KeyToString(e.Key);
                if (!string.IsNullOrEmpty(key))
                {
                    game.playfield.HandleKeyDown(key, game.TypingInputTimes(rawMs).JudgedMs);
                    if (!e.Repeat)
                        game.replayRecorder.RecordKeyDown(key, rawTicks);
                }
            }

            public void PlayfieldKeyUp(in TimestampedKeyEvent e)
            {
                double rawMs = game.RawEventTime(e.TimestampMs, game.inputFrameStampMs);
                if (game.activeGameMode is VsrgGameMode vsrg)
                {
                    vsrg.HandleKeyUp(
                        e.Key,
                        InputTiming.MillisecondsToTicks(rawMs),
                        game.JudgedEventTime(rawMs),
                        game.ReleasedEventTime(rawMs));
                    return;
                }

                string key = KeyToString(e.Key);
                if (!string.IsNullOrEmpty(key))
                {
                    var (rawTicks, judgedMs, releasedMs) = game.TypingInputTimes(rawMs);
                    game.playfield.HandleKeyUp(key, judgedMs, releasedMs);
                    game.replayRecorder.RecordKeyUp(key, rawTicks);
                }
            }

            public void HoldKeyDown(HoldAction action, bool repeat, double timestampMs) => game.HoldPressed(action, repeat, timestampMs);

            public void HoldKeyUp(HoldAction action, double timestampMs) => game.HoldReleased(action, timestampMs);

            public bool IsPaused => game.paused;

            public PauseMenu PauseMenu => game.pauseMenu;

            public void ResumePlay() => game.ResumePlay();

            public void AdjustPauseBeatmapOffset(int deltaMs) => game.AdjustPauseBeatmapOffset(deltaMs);

            public void ResetPauseBeatmapOffset() => game.ResetPauseBeatmapOffset();
        }

        private void Update()
        {
            double elapsedFrameTime = uiClock.ElapsedFrameTime;
            double currentTime = masterClock.CurrentTime;
            UpdateSearch();
            SetRatingsPausedForPlay(currentScreen == ScreenState.Gameplay);
            UpdateRatings();

            // The window's size: the draw thread switches the renderer's canvas while this runs.
            Vector2 viewport = PlayWindow;

            // Not before the songs are in, so that the start of the game neither waits for the check nor competes with it.
            if (libraryApplied) updateChecker?.Update(currentScreen == ScreenState.Gameplay, IsMenuInView);
            notificationOverlay.Update(uiClock.CurrentTime, elapsedFrameTime);
            notificationOverlay.UpdateLayout(viewport, Vector2.Zero);

            long volumeNowMs = (long)NowMs();
            volumeControl.Update(volumeNowMs);
            volumeSnapshot = volumeControl.Snapshot(volumeNowMs);

            double osdNowMs = NowMs();
            gameplayAdjustmentOsd.Update(osdNowMs);
            gameplayAdjustmentSnapshot = currentScreen == ScreenState.Gameplay && !paused
                ? gameplayAdjustmentOsd.Snapshot(osdNowMs)
                : null;

            Volatile.Write(ref desiredCursorVisible, CursorRule.IsVisible(currentScreen, paused, settingsOpen || IsRulesetOverlayOpen || IsProfileOpen, skinGallery?.IsOpen == true) ? 1 : 0);

            WatchSoundOutput(NowMs());

            // The play before stands still while the screen falls black.
            if (retryPending)
            {
                UpdateRetry();
                return;
            }
            if (retryVerifying) return;

            if (currentScreen == ScreenState.Gameplay)
            {
                if (!paused)
                {
                    long now = HoldClockMs(inputFrameStampMs);
                    // The screen starts to fall black before the full meter empties, so no frame shows the play bright again.
                    if (playHolds.Progress(HoldAction.Pause, now) < 1f && playHolds.Progress(HoldAction.Retry, now) >= 1f)
                        RequestRetry(fromHold: true);
                    if (playHolds.Tick(now) is { } held)
                    {
                        PerformHold(held);
                        // The time read above belongs to the play a retry has just stopped.
                        if (held == HoldAction.Retry) return;
                    }
                }

                if (paused)
                {
                    // The playfield stands still, so only its layout follows the window, and its looks the settings.
                    if (activeGameMode is VsrgGameMode pausedVsrg)
                    {
                        ShowLaneSettings(pausedVsrg);
                        pausedVsrg.Playfield.UpdateLayout((int)viewport.X, (int)viewport.Y);
                    }
                    else
                        playfield.UpdateLayout(viewport, Vector2.Zero);
                    return;
                }

                if (StopForLostMusic()) return;
                UpdatePlay(currentTime, elapsedFrameTime, viewport);
            }
        }

        // A play whose music can no longer be read stands where the music stopped, with a menu that says so, and is not
        // finished. One with nothing left to judge is: it only waits for its results, which a standing clock would not bring.
        private bool StopForLostMusic()
        {
            if (!double.IsNaN(resultsDueMs) || songClock?.MusicLost != true) return false;
            if (!double.IsNaN(playEndMs) && NothingLeftToJudge())
            {
                resultsDueMs = NowMs() + ResultsDelayMs;
                return false;
            }
            HoldPlay(PauseCause.MusicLost);
            return true;
        }

        // One tick of a running play after its input: the judging that time alone brings, watched replays, autoplay and the end.
        private void UpdatePlay(double currentTime, double elapsedFrameTime, Vector2 viewport)
        {
            Volatile.Write(ref gameplayTimeMs, currentTime);
            if (activeGameMode is VsrgGameMode activeVsrg)
            {
                activeVsrg.Update(currentTime, elapsedFrameTime);
                activeVsrg.Playfield.UpdateLayout((int)viewport.X, (int)viewport.Y);
            }
            else
            {
                playfield.CurrentTrackTime = currentTime;
                if (activeReplayPlayer != null)
                    activeReplayPlayer.AdvanceTo(currentTime, playfield);
                else
                    autoplay.UpdateTyping(currentTime);
                playfield.Update(currentTime, elapsedFrameTime);
                playfield.UpdateLayout(viewport, Vector2.Zero);

                if (activeReplayPlayer == null)
                    autoplay.Update(currentTime);
            }
            UpdatePlayEnd(currentTime);
        }

        /// <summary>
        /// Notices the end of a play (the clock past the last object and its miss window; for a chart with nothing to judge, the
        /// music over) and shows the results <see cref="ResultsDelayMs"/> later (update thread, during gameplay).
        /// </summary>
        private void UpdatePlayEnd(double chartTime)
        {
            double now = NowMs();
            if (!double.IsNaN(resultsDueMs))
            {
                if (now >= resultsDueMs) ShowResults();
                return;
            }

            bool judged = !double.IsNaN(playEndMs) && chartTime > playEndMs;
            // The clock runs on past the music, so only a chart with nothing to judge ends with it.
            bool musicOver = double.IsNaN(playEndMs) && songClock?.MusicEnded == true;
            if (judged || musicOver) resultsDueMs = now + ResultsDelayMs;
        }

        /// <summary>Clears the end-of-play state for a new play of <paramref name="diff"/>, or for leaving gameplay when null.</summary>
        private void ResetPlayEnd(BeatmapDifficulty? diff)
        {
            Interlocked.Increment(ref resultsGeneration);
            playEndMs = diff != null && GameplayTimeline.EndOf(diff.Notes, diff.TypingSections) is TimeSpan end
                ? end.TotalMilliseconds + WaitAfterLastObjectMs()
                : double.NaN;
            resultsDueMs = double.NaN;
            playResult = null;
            resultsChart = null;
            resultsButtons = null;
        }

        // How far past the chart's last object the clock runs before the results are due: the miss window, and under Rhythm Judge,
        // which judges a hold at its release too, the release window with the offsets of the release clock.
        private double WaitAfterLastObjectMs()
        {
            // A play is judged behind the song by its audio offset.
            double extraOffsetMs = Math.Max(0.0, InputTiming.JudgementOffset(
                playAudioOffsetMs, activeReplayPlayer?.PlaybackRate ?? scoreProcessor.RatePermille / (double)InputTiming.RatePermilleScale));
            double wait = scoreProcessor.WindowMiss + extraOffsetMs;
            if (scoreProcessor.RhythmJudgeTickRules is not { } rhythmJudge)
                return wait;

            double rate = scoreProcessor.RatePermille / (double)InputTiming.RatePermilleScale;
            double releaseClock = Math.Max(0.0, InputTiming.ReleaseJudgementOffset(playAudioOffsetMs, playReleaseOffsetMs, rate));
            return Math.Max(wait, InputTiming.TicksToMilliseconds(rhythmJudge.ReleaseWindows.Miss) + releaseClock);
        }

        private bool TryUpdatePlayResult(int expectedGeneration, Func<PlayResult, PlayResult> update)
        {
            while (true)
            {
                if (Volatile.Read(ref resultsGeneration) != expectedGeneration) return false;
                var current = playResult;
                if (current == null) return false;
                var updated = update(current);
                if (Volatile.Read(ref resultsGeneration) != expectedGeneration) return false;
                if (Interlocked.CompareExchange(ref playResult, updated, current) == current) return true;
            }
        }

        // Judging a dense chart at R7 takes several frames, so it runs beside the results screen. The replay save asks the same
        // task, so that a play is judged once. Null without a replay.
        private static Task<R7Judgement?> JudgeAtR7InBackground(OrtrReplay? replay, BeatmapDifficulty diff) =>
            replay == null
                ? Task.FromResult<R7Judgement?>(null)
                : Task.Run<R7Judgement?>(() => R7Evaluator.TryJudge(replay, diff, diff.Name));

        // Adds the R7 view to the results once it is known, and hands the R7 result on.
        private async Task<R7Result?> ShowR7Async(Task<R7Judgement?> judging, OrtrReplay? replay, int resultGeneration, bool preferR7)
        {
            R7Result? r7 = (await judging.ConfigureAwait(false))?.Result;
            if (AlternateR7Of(replay, r7) is { } view)
            {
                // A choice made on a view that was already there stays.
                TryUpdatePlayResult(resultGeneration, cur => cur with
                {
                    AlternateR7 = view,
                    IsR7Selected = cur.AlternateR7 == null ? preferR7 : cur.IsR7Selected
                });
            }
            return r7;
        }

        // A play made at R7 has no other view to switch to.
        private static PlayResultR7View? AlternateR7Of(OrtrReplay? replay, R7Result? r7) =>
            r7 == null || (replay is { IsRhythmJudgeRuleset: true } && replay.RhythmJudgeLevel == R7Evaluator.Level)
                ? null
                : new PlayResultR7View(
                    r7.Grade, r7.Score, r7.AccuracyE5 / 100_000.0, r7.Marvelous, r7.Perfect, r7.Great, r7.Good, r7.Bad, r7.Miss);

        /// <summary>Freezes the play's numbers into the results screen and starts the transition to it (update thread).</summary>
        private void ShowResults()
        {
            resultsDueMs = double.NaN;
            var set = currentBeatmapSet;
            var diff = currentDifficulty;
            if (set == null || diff == null)
            {
                ReturnToSongSelect();
                return;
            }

            var watchedPlayer = activeReplayPlayer;
            string? watchedPath = activeReplayPath;
            string watchedPrimaryAction = activeReplayPrimaryActionLabel;
            bool wasWatchingReplay = watchedPlayer != null;
            bool wasEarlierReading = wasWatchingReplay && activeReplayIsEarlierReading;
            bool wasSynthetic = viewingSyntheticChart;
            var restoredOrigin = wasWatchingReplay && !wasSynthetic ? replayOriginChart : null;

            if (activeGameMode is VsrgGameMode finishedVsrg)
            {
                bool vsrgAutoplay = !wasWatchingReplay && (finishedVsrg.IsAutoplay || modManager.IsModActive("autoplay"));
                OrtrReplay? vsrgPlayed = finishedVsrg.Finish(masterClock.CurrentTime, NowMs());
                OrtrReplay? vsrgReplay = wasWatchingReplay || vsrgAutoplay || !CanSavePlays ? null : vsrgPlayed;
                OrtrReplay? vsrgJudged = wasWatchingReplay ? watchedPlayer!.Replay : vsrgAutoplay ? null : vsrgPlayed;
                Task<R7Judgement?> vsrgJudging = JudgeAtR7InBackground(vsrgJudged, diff);

                double vsrgRate = wasWatchingReplay ? watchedPlayer!.PlaybackRate : PlaybackRate;
                int? vsrgJudgeLevel = finishedVsrg.ActiveRuleset?.RulesetId == OrtrReplay.RulesetVsrgContinuous
                    ? (wasWatchingReplay
                        ? PlayEvaluator.RecoverJudgeLevel(watchedPlayer!.Replay.WindowsTicks, watchedPlayer.Replay.RatePermille)
                        : finishedVsrg.ActiveConfig?.EffectiveJudgeLevel)
                    : null;
                double? vsrgOdOverride = wasWatchingReplay
                    ? PlayEvaluator.ParseOdOverride(watchedPlayer!.Replay.Mods)
                    : playOdOverride;
                // An OD chosen in the ruleset menu shows as a chip, as it does on the saved score.
                TextBuilt<string>? vsrgModsLabel = wasWatchingReplay
                    ? ReplayModsLabel(watchedPlayer!.Replay, vsrgJudgeLevel, vsrgOdOverride, vsrgRate)
                    : PlayedModsLabel(modManager.GetActiveMods(), modManager.OdValue, vsrgOdOverride, vsrgRate);
                TextBuilt<string> vsrgPlayedText = wasWatchingReplay
                    ? ReplayPlayedText(watchedPlayer!.Replay.PlayedAtUnixSeconds)
                    : new TextBuilt<string>(vsrgAutoplay ? Texts.Common.AutomaticPlay : Texts.Results.FinishedNow);
                string vsrgActivePlayerName = wasWatchingReplay
                    ? ActiveRecordedPlayerName()
                    : (replayRecorder.LastFinishedPlayerName ?? ActiveRecordedPlayerName());
                string? vsrgStoredProfileId = wasWatchingReplay ? watchedPlayer!.Replay.ProfileId : skinManager.PlayerProfileId.Value;
                var vsrgIdentity = vsrgAutoplay
                    ? default
                    : ResolvePlayIdentity(
                        vsrgStoredProfileId,
                        skinManager.PlayerProfileId.Value,
                        vsrgActivePlayerName,
                        avatarStore,
                        skinManager.PlayerAvatar.Value);
                TextBuilt<string>? vsrgPlayerName = vsrgAutoplay
                    ? null
                    : PlayerWords(vsrgStoredProfileId, skinManager.PlayerProfileId.Value, vsrgActivePlayerName);

                if (wasWatchingReplay)
                    ClearReplayPlayback(keepLook: true);

                int vsrgResultGen = Interlocked.Increment(ref resultsGeneration);
                OrtrReplay? vsrgRescoreReplay = wasWatchingReplay ? watchedPlayer?.Replay : vsrgReplay;
                var (vsrgActiveRuleset, vsrgAvailableRulesets) = ConfigureResultsRescore(
                    vsrgResultGen,
                    vsrgRescoreReplay,
                    diff,
                    ResolvePlayedRulesetId(vsrgRescoreReplay, diff, vsrgJudgeLevel),
                    ResolvePlayedRulesetLabel(vsrgRescoreReplay, diff, vsrgJudgeLevel));
                ulong vsrgPlayedRules = finishedVsrg.ActiveRuleset?.RulesetId ?? OrtrReplay.RulesetVsrgContinuous;
                int? vsrgPlayedRhythmJudgeLevel = finishedVsrg.ActiveConfig?.RhythmJudgeLevel;
                double? vsrgPlayedOd = vsrgOdOverride == null ? finishedVsrg.ActiveConfig?.EffectiveOverallDifficulty : null;
                resultsRulesetPickerOpen = false;
                playResult = finishedVsrg.BuildPlayResult(
                    vsrgModsLabel,
                    vsrgPlayedText,
                    hasReplay: wasWatchingReplay,
                    // An OD chosen in the ruleset menu is named by its chip, so it is not named twice.
                    judgeLabel: TextBuilt.IfAny(() => PlayLabel.Of(vsrgPlayedRules, vsrgPlayedRhythmJudgeLevel, vsrgJudgeLevel, vsrgPlayedOd)),
                    // Filled in below, once the play has been judged at R7.
                    alternateR7: null,
                    isR7Selected: false,
                    canExport: wasWatchingReplay ? true : null,
                    canWatchReplay: wasWatchingReplay,
                    primaryActionLabel: wasSynthetic ? PlayResult.DoneAction : (wasWatchingReplay ? watchedPrimaryAction : PlayResult.RetryAction),
                    replayPath: wasWatchingReplay ? watchedPath : null,
                    playerName: vsrgPlayerName,
                    avatarPath: vsrgAutoplay ? null : vsrgIdentity.AvatarPath,
                    avatarWriteTicks: vsrgAutoplay ? 0L : vsrgIdentity.AvatarWriteTicks) with
                {
                    ActiveRulesetWords = vsrgActiveRuleset,
                    AvailableRulesetNames = vsrgAvailableRulesets,
                    RatingTextWords = vsrgJudged == null ? new TextBuilt<string>(() => RatingWords.Unrated()) : ShownRating.PendingText,
                    RulesetPicker = resultsRescoreSession.BuildPickerView(false),
                    IsEarlierReading = wasEarlierReading
                };
                if (restoredOrigin is { } vsrgOrigin)
                {
                    currentBeatmapSet = vsrgOrigin.Set;
                    currentDifficulty = vsrgOrigin.Diff;
                    wallpaperPath = vsrgOrigin.Diff.BackgroundFilePath ?? vsrgOrigin.Set.BackgroundFilePath;
                    replayOriginChart = null;
                }
                resultsChart = null;
                resultsButtons = null;
                Volatile.Write(ref resultsShownMs, NowMs());
                resultsControls.Reset();
                DisposeActiveStoryboard();
                currentScreen = ScreenState.Results;

                // The Rhythm Score compares plays across rules, so it reads the accuracy at R7.
                bool vsrgPreferR7 = skinManager.StandardizeR7Scores.Value;
                if (vsrgJudged != null) Task.Run(async () =>
                {
                    R7Result? r7 = await ShowR7Async(vsrgJudging, vsrgJudged, vsrgResultGen, vsrgPreferR7).ConfigureAwait(false);
                    TextBuilt<string> ratingText = new(() => RatingWords.Unrated());
                    try
                    {
                        if (r7 != null)
                        {
                            var breakdown = MultiKeyRatingCalculator.Instance.CalculateBreakdown(diff, vsrgRate);
                            if (double.IsFinite(breakdown.Overall) && breakdown.Overall > 0.0)
                            {
                                var perf = VsrgPerformanceCalculator.Calculate(breakdown, r7.AccuracyE5 / 100_000.0);
                                if (double.IsFinite(perf.Overall) && perf.Overall > 0.0)
                                {
                                    string rated = perf.Overall.ToString("0.00", CultureInfo.InvariantCulture);
                                    ratingText = new(() => Texts.Common.RatingValue(rated));
                                }
                            }
                        }
                    }
                    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
                    {
                        Console.WriteLine($"[WARN] ERR_RATING_PERFORMANCE_FAILED: {diff.Name}: {ex.Message}");
                    }
                    TryUpdatePlayResult(vsrgResultGen, cur => cur with { RatingTextWords = ratingText });
                });

                if (!wasWatchingReplay && vsrgReplay != null)
                    SaveFinishedPlay(new FinishedPlay(vsrgReplay, set, diff, vsrgOdOverride, vsrgJudging, PlayerName: vsrgActivePlayerName), vsrgResultGen);
                else if (!wasWatchingReplay && !vsrgAutoplay)
                    TellUnfitChart(diff, vsrgResultGen);
                return;
            }

            if (wasWatchingReplay)
                watchedPlayer!.FlushRemaining(playfield);

            // Nothing stays unjudged behind the results, whatever ended the play.
            playfield.MissUnjudged(masterClock.CurrentTime - playfield.JudgementOffsetMs);

            bool isAutoplay = !wasWatchingReplay && (autoplay.IsEnabled || modManager.IsModActive("autoplay"));
            OrtrReplay? playedReplay = null;
            if (wasWatchingReplay || isAutoplay)
                replayRecorder.Discard();
            else
                playedReplay = replayRecorder.Finish(scoreProcessor, NowMs());
            OrtrReplay? completedReplay = CanSavePlays ? playedReplay : null;
            OrtrReplay? judgedReplay = wasWatchingReplay ? watchedPlayer!.Replay : playedReplay;
            Task<R7Judgement?> judging = JudgeAtR7InBackground(judgedReplay, diff);

            double rate = wasWatchingReplay ? watchedPlayer!.PlaybackRate : PlaybackRate;
            double accuracy = scoreProcessor.AccuracyE5 / 100_000.0;
            // Asked while a watched replay's override still stands.
            int? playedRhythmJudgeLevel = scoreProcessor.ActiveRhythmJudgeLevel;
            bool rhythmJudgePlay = playedRhythmJudgeLevel != null;
            bool officialRtPlay = scoreProcessor.ActiveOfficialRtMode;
            double windowBadMs = Math.Round(scoreProcessor.WindowBad / rate);
            double windowMarvelousMs = scoreProcessor.WindowMarvelous / rate;
            double windowPerfectMs = scoreProcessor.WindowPerfect / rate;
            double windowGreatMs = scoreProcessor.WindowGreat / rate;
            double windowGoodMs = scoreProcessor.WindowGood / rate;
            // Errors and windows are shown in real milliseconds: chart milliseconds divided by the speed.
            var hitErrors = scoreProcessor.Judgments.Where(j => j.HasPressOffset).Select(j => j.TimeOffset / rate).ToList();
            // The play's own windows name its mode: a judge level means Rhythm Rating mode. The setting may have changed since
            // the play started, so it is not read again here.
            int? judgeLevel = wasWatchingReplay
                ? (rhythmJudgePlay ? null : PlayEvaluator.RecoverJudgeLevel(watchedPlayer!.Replay.WindowsTicks, watchedPlayer.Replay.RatePermille))
                : scoreProcessor.JudgeLevel;
            bool official = judgeLevel is null && !rhythmJudgePlay;
            double? odOverride = wasWatchingReplay
                ? (official ? PlayEvaluator.ParseOdOverride(watchedPlayer!.Replay.Mods) : null)
                : playOdOverride;
            var mods = modManager.GetActiveMods();
            // A Rhythm Judge play has no overall difficulty, so the OD override says nothing about it.
            var chipMods = mods.Where(m => !rhythmJudgePlay || m.Id != OdOverrideMod.Id).ToList();
            TextBuilt<string>? modsLabel = wasWatchingReplay
                ? ReplayModsLabel(watchedPlayer!.Replay, judgeLevel, odOverride, rate)
                : PlayedModsLabel(chipMods, modManager.OdValue, null, rate);
            var counts = new JudgmentCounts(
                scoreProcessor.CountMarvelous, scoreProcessor.CountPerfect, scoreProcessor.CountGreat, scoreProcessor.CountGood, scoreProcessor.CountBad, scoreProcessor.CountMiss);
            TextBuilt<string> playedText = wasWatchingReplay
                ? ReplayPlayedText(watchedPlayer!.Replay.PlayedAtUnixSeconds)
                : new TextBuilt<string>(autoplay.IsEnabled ? Texts.Common.AutomaticPlay : Texts.Results.FinishedNow);
            string resultActivePlayerName = wasWatchingReplay
                ? ActiveRecordedPlayerName()
                : (replayRecorder.LastFinishedPlayerName ?? ActiveRecordedPlayerName());
            string? resultStoredProfileId = wasWatchingReplay ? watchedPlayer!.Replay.ProfileId : skinManager.PlayerProfileId.Value;
            var resultIdentity = isAutoplay
                ? default
                : ResolvePlayIdentity(
                    resultStoredProfileId,
                    skinManager.PlayerProfileId.Value,
                    resultActivePlayerName,
                    avatarStore,
                    skinManager.PlayerAvatar.Value);
            TextBuilt<string>? resultPlayerName = isAutoplay
                ? null
                : PlayerWords(resultStoredProfileId, skinManager.PlayerProfileId.Value, resultActivePlayerName);
            if (wasWatchingReplay)
                ClearReplayPlayback(keepLook: true);

            int resultGen = Interlocked.Increment(ref resultsGeneration);
            OrtrReplay? typingRescoreReplay = wasWatchingReplay ? watchedPlayer?.Replay : completedReplay;
            var (typingActiveRuleset, typingAvailableRulesets) = ConfigureResultsRescore(
                resultGen,
                typingRescoreReplay,
                diff,
                ResolvePlayedRulesetId(typingRescoreReplay, diff, judgeLevel),
                ResolvePlayedRulesetLabel(typingRescoreReplay, diff, judgeLevel));
            string grade = rhythmJudgePlay
                ? RhythmJudgeRules.GradeOf(accuracy, (long)scoreProcessor.CountGreat + scoreProcessor.CountGood + scoreProcessor.CountBad + scoreProcessor.CountMiss)
                : PlayResult.GradeOf(accuracy, scoreProcessor.CountMiss);
            resultsRulesetPickerOpen = false;
            var result = new PlayResult(
                grade, scoreProcessor.Score, accuracy, scoreProcessor.MaxCombo,
                officialRtPlay ? null : scoreProcessor.CountMarvelous,
                scoreProcessor.CountPerfect, scoreProcessor.CountGreat, scoreProcessor.CountGood, scoreProcessor.CountBad, scoreProcessor.CountMiss,
                new TextBuilt<string>(() => RatingWords.Heading(official)), ShownRating.PendingText, hitErrors, windowBadMs, windowPerfectMs, windowGreatMs,
                modsLabel, playedText, HasReplay: wasWatchingReplay,
                // An OD chosen for an official play is named by its chip, so it is not named twice.
                JudgeLabelWords: official && odOverride != null
                    ? null
                    : TextBuilt.IfAny(() => PlayLabel.Of(rhythmJudgePlay ? OrtrReplay.RulesetRhythmJudgeTyping : OrtrReplay.RulesetOpenRt, playedRhythmJudgeLevel, judgeLevel)),
                GoodWindowMs: windowGoodMs,
                CanExport: wasWatchingReplay ? true : null,
                CanWatchReplay: wasWatchingReplay,
                PrimaryActionLabel: wasSynthetic ? PlayResult.DoneAction : (wasWatchingReplay ? watchedPrimaryAction : PlayResult.RetryAction),
                ReplayPath: wasWatchingReplay ? watchedPath : null,
                PlayerNameWords: resultPlayerName,
                AvatarPath: isAutoplay ? null : resultIdentity.AvatarPath,
                AvatarWriteTicks: isAutoplay ? 0L : resultIdentity.AvatarWriteTicks,
                ActiveRulesetWords: typingActiveRuleset,
                AvailableRulesetNames: typingAvailableRulesets,
                UseOfficialJudgmentColours: official,
                MarvelousWindowMs: windowMarvelousMs,
                IsOfficialRt: officialRtPlay,
                RulesetPicker: resultsRescoreSession.BuildPickerView(false),
                IsEarlierReading: wasEarlierReading);
            if (restoredOrigin is { } typingOrigin)
            {
                currentBeatmapSet = typingOrigin.Set;
                currentDifficulty = typingOrigin.Diff;
                wallpaperPath = typingOrigin.Diff.BackgroundFilePath ?? typingOrigin.Set.BackgroundFilePath;
                replayOriginChart = null;
            }
            playResult = result;
            resultsChart = null;
            resultsButtons = null;
            Volatile.Write(ref resultsShownMs, NowMs());
            resultsControls.Reset();
            DisposeActiveStoryboard();
            currentScreen = ScreenState.Results;

            // The Rhythm Score needs the chart's Rhythm Rating, and the pp its notes, which takes a fraction of a second to work
            // out. Both use OpenRT's accuracy and judgments until the Rhythm Typer ruleset is in, so they are close to the
            // game's but not exact.
            bool preferR7 = skinManager.StandardizeR7Scores.Value;
            Task.Run(async () =>
            {
                R7Result? r7 = await ShowR7Async(judging, judgedReplay, resultGen, preferR7).ConfigureAwait(false);
                // The Rhythm Score compares plays across rules, so it reads the accuracy at R7; a play that cannot be judged
                // there has none.
                bool unrated = !official && r7 == null;
                double ratingAccuracy = official ? accuracy : (r7?.AccuracyE5 ?? 0L) / 100_000.0;
                string? rated = unrated
                    ? null
                    : PlayRating.NumberFor(official, set, diff, rate, ratingAccuracy, counts, odOverride, Console.WriteLine);
                TextBuilt<string> text = rated ?? new TextBuilt<string>(() => RatingWords.Unrated());
                // Guarded by resultsGeneration so concurrent replay-save updates or R7 toggles are preserved.
                TryUpdatePlayResult(resultGen, cur => cur with { RatingTextWords = text });
            });

            if (!wasWatchingReplay && completedReplay != null)
                SaveFinishedPlay(new FinishedPlay(completedReplay, set, diff, odOverride, judging, PlayerName: resultActivePlayerName), resultGen);
            else if (!wasWatchingReplay && !isAutoplay)
                TellUnfitChart(diff, resultGen);
        }

        // The mods chip of a play just ended. It keeps the mods and the numbers, and asks for their marks when it is read.
        private static TextBuilt<string>? PlayedModsLabel(IReadOnlyList<Mod> mods, double odValue, double? judgedOd, double rate)
        {
            bool nonUnitRate = !PlaybackSpeed.IsNormal(rate);
            return mods.Count == 0 && judgedOd == null && !nonUnitRate
                ? null
                : new TextBuilt<string>(() =>
                {
                    var chips = mods.Select(m => m.Id == OdOverrideMod.Id ? ModWords.OdChip(odValue) : ModWords.ShortNameOf(m.Id)).ToList();
                    // An OD chosen in the ruleset menu shows as a chip, as it does on the saved score.
                    if (judgedOd is double od) chips.Add(ModWords.OdChip(od));
                    if (nonUnitRate) chips.Add(ModWords.FormatSpeed(rate));
                    return string.Join(" ", chips);
                });
        }

        // The mods chip of a watched replay, from the ids it was saved with.
        private static TextBuilt<string>? ReplayModsLabel(OrtrReplay replay, int? judgeLevel, double? odOverride, double rate)
        {
            var ids = PlayEvaluator.FormatMods(replay.Mods);
            return TextBuilt.IfAny(() => FormatModsSummary(ids, judgeLevel, odOverride, rate, includeRateSuffix: true));
        }

        private static TextBuilt<string> ReplayPlayedText(ulong? playedAtUnixSeconds) => PlayedWhen(
            playedAtUnixSeconds is ulong unix ? PlayEvaluator.FormatPlayedAtUtc(unix) : null, DateTimeOffset.UtcNow);

        // The name a result shows. A player who set none is called by the words in use, so the name is asked for when read.
        private static TextBuilt<string> PlayerWords(string? storedProfileId, string? currentProfileId, string? currentPlayerName) =>
            new(() => ResolvePlayIdentity(storedProfileId, currentProfileId, currentPlayerName).PlayerName);

        // When a saved play was made, as the results say it. The age is counted to the moment the result was opened.
        private static TextBuilt<string> PlayedWhen(string? playedAtUtc, DateTimeOffset openedAt) =>
            new(() => RelativeTime.PlayedSentence(playedAtUtc, openedAt));

        private void WaitForPendingReplaySaves()
        {
            Task[] inFlight;
            lock (pendingReplaySavesLock)
            {
                pendingReplaySaves.RemoveAll(t => t.IsCompleted);
                if (pendingReplaySaves.Count == 0) return;
                inFlight = pendingReplaySaves.ToArray();
            }

            try
            {
                if (!Task.WaitAll(inFlight, ReplaySaveDrainTimeout))
                    Console.WriteLine($"[WARN] ERR_REPLAY_SAVE_DRAIN_TIMEOUT: {inFlight.Length} replay save(s) did not finish within {ReplaySaveDrainTimeout.TotalSeconds:F0} s");
            }
            catch (AggregateException ex)
            {
                Console.WriteLine($"[ERROR] ERR_REPLAY_SAVE_FAILED: {ex.GetBaseException().Message}");
            }
        }

        /// <summary>
        /// Starts the same chart again at once, waiting the retry delay before it starts. A player asks for it through
        /// <see cref="RequestRetry"/>, which lets the screen go black first.
        /// </summary>
        private void RetryPlay()
        {
            if (!BeginRetryPlay(out bool hadMusic) && currentScreen == ScreenState.Gameplay
                && hadMusic && currentTrack == null && audioManager.HasOutput && currentDifficulty is { PlaysNoMusic: false })
            {
                HoldPlay(PauseCause.MusicLost);
            }
        }

        private bool BeginRetryPlay(out bool hadMusic)
        {
            hadMusic = false;
            if (currentBeatmapSet == null || currentDifficulty == null) return false;
            if (viewingSyntheticChart && activeReplayPlayer == null) return false;
            EndRecording();
            hadMusic = currentTrack != null || pauseMenu.MusicLost;
            if (activeReplayPlayer is { } player)
            {
                BeginReplayGameplay(player, activeReplayPath, currentBeatmapSet, currentDifficulty, PlayStart.Retry);
                return false;
            }
            return BeginStartGameplay(currentBeatmapSet, currentDifficulty, PlayStart.Retry, hadMusic, alreadyVerified: false);
        }

        /// <summary>A click on the results screen, in window units: its buttons are on the 1920×1080 canvas (update thread).</summary>
        private void HandleResultsClick(Vector2 position)
        {
            var buttons = resultsButtons;
            if (buttons == null) return;
            var canvas = ToCanvas(position, ResultsCanvasWidth, ResultsCanvasHeight);
            // Check in reverse order so the open ruleset picker popover (painted last) intercepts clicks above underlying buttons.
            for (int i = buttons.Count - 1; i >= 0; i--)
            {
                var (action, rect) = buttons[i];
                if (!rect.Contains(canvas)) continue;
                if (action == PlayResult.RescorePickerAreaAction)
                    return;
                if (resultsRulesetPickerOpen && !PlayResult.IsRescorePickerAction(action) && action != PlayResult.RescoreTogglePickerAction)
                    SetResultsRulesetPickerOpen(false);
                resultsControls.SetFocus(action);
                PerformResultsAction(action);
                return;
            }
            if (resultsRulesetPickerOpen)
                SetResultsRulesetPickerOpen(false);
        }

        private void PerformResultsAction(string action)
        {
            switch (action)
            {
                case PlayResult.RetryAction:
                    RequestRetry();
                    break;
                case PlayResult.PlayAction:
                    if (!viewingSyntheticChart && currentBeatmapSet != null && currentDifficulty != null)
                    {
                        MenuClick.Ask();
                        StartGameplay(currentBeatmapSet, currentDifficulty, PlayStart.First);
                    }
                    break;
                case PlayResult.WatchReplayAction:
                    StartReplayPlayback(playResult?.ReplayPath);
                    break;
                case PlayResult.PlayedModeAction:
                    MenuClick.AskIf(SetResultsR7Mode(false));
                    break;
                case PlayResult.R7ModeAction:
                    MenuClick.AskIf(SetResultsR7Mode(true));
                    break;
                case PlayResult.RescorePreviousAction:
                    MenuClick.AskIf(CycleResultsRuleset(-1));
                    break;
                case PlayResult.RescoreNextAction:
                    MenuClick.AskIf(CycleResultsRuleset(1));
                    break;
                case PlayResult.RescoreTogglePickerAction:
                    SetResultsRulesetPickerOpen(!resultsRulesetPickerOpen);
                    break;
                case PlayResult.RescorePickerAreaAction:
                    break;
                case PlayResult.RescorePickerCloseAction:
                    SetResultsRulesetPickerOpen(false);
                    break;
                case PlayResult.RescoreOfficialChartOdAction:
                    SelectResultsOfficialRt(overrideOd: null);
                    break;
                case PlayResult.RescoreOsuChartOdAction:
                    SelectResultsOsuMania(overrideOd: null);
                    break;
                case PlayResult.RescoreResetAction:
                    ResetResultsRuleset();
                    break;
                case PlayResult.SaveAgainAction:
                    SavePlayAgain();
                    break;
                case PlayResult.ExportReplayAction:
                    ExportCurrentReplay();
                    break;
                case PlayResult.DoneAction:
                    MenuClick.Ask();
                    LeavePlay();
                    break;
                default:
                    HandleResultsPickerSelection(action);
                    break;
            }
        }

        private void HandleResultsPickerSelection(string action)
        {
            if (action.StartsWith(PlayResult.RescoreOfficialOdPrefix, StringComparison.Ordinal)
                && int.TryParse(action.AsSpan(PlayResult.RescoreOfficialOdPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int officialOd))
            {
                SelectResultsOfficialRt(Math.Clamp(officialOd, 0, 10));
                return;
            }
            if (action.StartsWith(PlayResult.RescoreRhythmJudgePrefix, StringComparison.Ordinal)
                && int.TryParse(action.AsSpan(PlayResult.RescoreRhythmJudgePrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int rjLevel))
            {
                SelectResultsRhythmJudge(rjLevel);
                return;
            }
            if (action.StartsWith(PlayResult.RescoreEtternaPrefix, StringComparison.Ordinal)
                && int.TryParse(action.AsSpan(PlayResult.RescoreEtternaPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int judgeLevel))
            {
                SelectResultsEtterna(judgeLevel);
                return;
            }
            if (action.StartsWith(PlayResult.RescoreOsuOdPrefix, StringComparison.Ordinal)
                && int.TryParse(action.AsSpan(PlayResult.RescoreOsuOdPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int osuOd))
            {
                SelectResultsOsuMania(Math.Clamp(osuOd, 0, 10));
                return;
            }
            if (action.StartsWith(PlayResult.RescoreCustomPrefix, StringComparison.Ordinal))
            {
                SelectResultsCustomRuleset(action[PlayResult.RescoreCustomPrefix.Length..]);
            }
        }

        private void SetResultsRulesetPickerOpen(bool open)
        {
            if (!resultsRescoreSession.IsAvailable) open = false;
            MenuClick.AskIf(resultsRulesetPickerOpen != open);
            resultsRulesetPickerOpen = open;
            int gen = Volatile.Read(ref resultsGeneration);
            TryUpdatePlayResult(gen, cur => cur with
            {
                RulesetPicker = resultsRescoreSession.BuildPickerView(open)
            });
        }

        private void SelectResultsOfficialRt(double? overrideOd)
        {
            try
            {
                if (!resultsRescoreSession.TrySelectOfficialRt(overrideOd, skinManager.OfficialRtSpeedScalesOd.Value, out var preview, out _))
                    return;
                ApplyResultsPreview(preview);
            }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
            {
                Console.WriteLine($"[WARN] ERR_RESULTS_RESCORE_FAILED: {ex.Message}");
            }
        }

        private void SelectResultsRhythmJudge(int level)
        {
            try
            {
                if (!resultsRescoreSession.TrySelectRhythmJudge(level, out var preview, out _))
                    return;
                ApplyResultsPreview(preview);
            }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
            {
                Console.WriteLine($"[WARN] ERR_RESULTS_RESCORE_FAILED: {ex.Message}");
            }
        }

        private void SelectResultsEtterna(int judgeLevel)
        {
            try
            {
                if (!resultsRescoreSession.TrySelectEtterna(judgeLevel, out var preview, out _))
                    return;
                ApplyResultsPreview(preview);
            }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
            {
                Console.WriteLine($"[WARN] ERR_RESULTS_RESCORE_FAILED: {ex.Message}");
            }
        }

        private void SelectResultsOsuMania(double? overrideOd)
        {
            try
            {
                if (!resultsRescoreSession.TrySelectOsuMania(overrideOd, out var preview, out _))
                    return;
                ApplyResultsPreview(preview);
            }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
            {
                Console.WriteLine($"[WARN] ERR_RESULTS_RESCORE_FAILED: {ex.Message}");
            }
        }

        private void SelectResultsCustomRuleset(string rulesetId)
        {
            try
            {
                if (!resultsRescoreSession.TrySelectById(rulesetId, out var preview, out _))
                    return;
                ApplyResultsPreview(preview);
            }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
            {
                Console.WriteLine($"[WARN] ERR_RESULTS_RESCORE_FAILED: {ex.Message}");
            }
        }

        private void ApplyResultsPreview(PlayResultRescoreView? preview)
        {
            MenuClick.Ask();
            resultsRulesetPickerOpen = false;
            int gen = Volatile.Read(ref resultsGeneration);
            TryUpdatePlayResult(gen, cur => cur with
            {
                TemporaryRescore = preview,
                ActiveRulesetWords = resultsRescoreSession.ActiveRuleset ?? cur.ActiveRulesetWords,
                RulesetPicker = resultsRescoreSession.BuildPickerView(false)
            });
        }

        private (TextBuilt<string>? Active, IReadOnlyList<string>? AvailableNames) ConfigureResultsRescore(
            int generation,
            OrtrReplay? replay,
            BeatmapDifficulty diff,
            string? playedRulesetId,
            TextBuilt<string>? playedLabel)
        {
            if (replay == null || !diff.IsLoaded)
            {
                if (Volatile.Read(ref resultsGeneration) == generation) resultsRescoreSession.Clear();
                return (null, null);
            }

            var rulesets = ResolveRulesetsAtFirstLevel(RulesetsForMode(diff.Mode));
            if (rulesets.Count <= 1 || Volatile.Read(ref resultsGeneration) != generation)
            {
                if (Volatile.Read(ref resultsGeneration) == generation) resultsRescoreSession.Clear();
                return (null, null);
            }

            var notes = ResultsLiveRescoreSession.BuildNoteEntries(diff, replay.Mods, replay.ScratchMask ?? 0UL);
            if (Volatile.Read(ref resultsGeneration) != generation)
                return (null, null);

            resultsRescoreSession.Configure(replay, notes, rulesets, playedRulesetId, playedLabel, diff);
            return (resultsRescoreSession.ActiveRuleset, resultsRescoreSession.AvailableNames);
        }

        // What the results call the played rules when the list has no entry for them, as for an osu!mania play at OD 7.
        private static TextBuilt<string>? ResolvePlayedRulesetLabel(OrtrReplay? replay, BeatmapDifficulty diff, int? judgeLevel)
        {
            if (replay == null) return null;
            if (replay.Ruleset != OrtrReplay.RulesetVsrgTimedOd)
                return TextBuilt.IfAny(() => PlayLabel.Of(replay.Ruleset, replay.RhythmJudgeLevel, judgeLevel));
            var preset = CustomRulesetPresets.VsrgTimedOd(PlayedOdOf(replay, diff));
            return new TextBuilt<string>(() => OpenRT.UI.ShippedNames.NameOf(preset));
        }

        // The overall difficulty of a play by osu!mania's rules: the one chosen for it, or the chart's when it was played.
        private static double PlayedOdOf(OrtrReplay replay, BeatmapDifficulty diff) =>
            PlayEvaluator.ParseOdOverride(replay.Mods) ?? OrtrPackage.OdPlayed(replay, diff.OverallDifficulty);

        private static string? ResolvePlayedRulesetId(OrtrReplay? replay, BeatmapDifficulty diff, int? judgeLevel)
        {
            if (replay == null) return null;
            if (replay.Ruleset == OrtrReplay.RulesetRhythmJudgeTyping) return RulesetLibrary.IdTypingRhythmJudge;
            if (replay.Ruleset == OrtrReplay.RulesetRhythmJudgeLanes) return RulesetLibrary.IdVsrgRhythmJudge;
            if (replay.Ruleset == OrtrReplay.RulesetVsrgContinuous && judgeLevel is >= 4 and <= 9)
                return $"builtin:vsrg-continuous-j{judgeLevel.Value}";
            if (replay.Ruleset == OrtrReplay.RulesetVsrgTimedOd)
            {
                double od = PlayedOdOf(replay, diff);
                if (Math.Abs(od - 8.0) < 0.05) return RulesetLibrary.IdVsrgTimedOd8;
                if (Math.Abs(od - 9.0) < 0.05) return RulesetLibrary.IdVsrgTimedOd9;
                if (Math.Abs(od - 10.0) < 0.05) return RulesetLibrary.IdVsrgTimedOd10;
                return null;
            }
            if (replay.Ruleset == OrtrReplay.RulesetOpenRt && judgeLevel == JudgeLevels.Standard)
                return RulesetLibrary.IdTypingStandardJ4;
            return null;
        }

        private bool CycleResultsRuleset(int direction)
        {
            try
            {
                if (!resultsRescoreSession.TryCycle(direction, out var preview, out _))
                    return false;
                int gen = Volatile.Read(ref resultsGeneration);
                TryUpdatePlayResult(gen, cur => cur with
                {
                    TemporaryRescore = preview,
                    ActiveRulesetWords = resultsRescoreSession.ActiveRuleset ?? cur.ActiveRulesetWords,
                    RulesetPicker = resultsRescoreSession.BuildPickerView(resultsRulesetPickerOpen)
                });
                return true;
            }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
            {
                Console.WriteLine($"[WARN] ERR_RESULTS_RESCORE_FAILED: {ex.Message}");
                return false;
            }
        }

        private void ResetResultsRuleset()
        {
            bool wasOpen = resultsRulesetPickerOpen;
            resultsRulesetPickerOpen = false;
            if (!resultsRescoreSession.TryReset(out _))
            {
                MenuClick.AskIf(wasOpen);
                return;
            }
            MenuClick.Ask();
            int gen = Volatile.Read(ref resultsGeneration);
            TryUpdatePlayResult(gen, cur => cur with
            {
                TemporaryRescore = null,
                ActiveRulesetWords = resultsRescoreSession.ActiveRuleset ?? cur.ActiveRulesetWords,
                RulesetPicker = resultsRescoreSession.BuildPickerView(false)
            });
        }

        // Returns whether the results show other rules than before.
        private bool SetResultsR7Mode(bool r7)
        {
            if (playResult is not { AlternateR7: not null } shown) return false;
            bool hadRescore = resultsRescoreSession.TryReset(out _);
            int gen = Volatile.Read(ref resultsGeneration);
            TryUpdatePlayResult(gen, cur => cur.AlternateR7 == null
                ? cur
                : (hadRescore
                    ? cur with
                    {
                        IsR7Selected = r7,
                        TemporaryRescore = null,
                        ActiveRulesetWords = resultsRescoreSession.ActiveRuleset ?? cur.ActiveRulesetWords,
                        RulesetPicker = resultsRescoreSession.BuildPickerView(resultsRulesetPickerOpen)
                    }
                    : cur with
                    {
                        IsR7Selected = r7,
                        RulesetPicker = resultsRescoreSession.BuildPickerView(resultsRulesetPickerOpen)
                    }));
            return hadRescore || shown.IsR7Selected != r7;
        }

        private bool MoveResultsScoreMode(int direction)
        {
            if (playResult?.AlternateR7 == null) return false;
            bool r7 = direction > 0;
            SetResultsR7Mode(r7);
            if (resultsControls.FocusedAction is PlayResult.PlayedModeAction or PlayResult.R7ModeAction)
                resultsControls.SetFocus(r7 ? PlayResult.R7ModeAction : PlayResult.PlayedModeAction);
            return true;
        }

        private void ExportCurrentReplay()
        {
            string? replayPath = playResult?.ReplayPath;
            if (string.IsNullOrWhiteSpace(replayPath))
            {
                notificationOverlay.Post(Texts.Results.ReplayCopyFailed(), Texts.Results.ReplayUnreachable(), ToastType.Warning);
                return;
            }

            var exported = ReplayExporter.ExportOrtr(dataRoot, replayPath);
            if (exported.Succeeded && exported.ExportedPath != null)
            {
                MenuClick.Ask();
                notificationOverlay.Post(Texts.Results.ReplaySaved(), $"{ReplayExporter.ExportsFolderName}/{Path.GetFileName(exported.ExportedPath)}", ToastType.Success);
                return;
            }

            if (exported.ErrorCode == ReplayExporter.ErrReplayNotFound)
                TryUpdatePlayResult(Volatile.Read(ref resultsGeneration), cur => cur with { CanExport = false });
            notificationOverlay.Post(
                Texts.Results.ReplayCopyFailed(),
                exported.ErrorCode == ReplayExporter.ErrReplayNotFound ? Texts.Results.ReplayMissing() : Texts.Results.ReplayUnwritten(),
                ToastType.Warning);
        }

        // The playfield stays on screen while it darkens for the results. With keepLook, the windows on its timing bar, its badge
        // and its Hidden setting stay the replay's, until leaving the results clears them or another replay sets its own.
        private void ClearReplayPlayback(bool keepLook = false)
        {
            activeReplayPlayer = null;
            activeReplayPath = null;
            activeReplayIsEarlierReading = false;
            playOffsetsLocked = false;
            if (keepLook) return;
            scoreProcessor?.ClearReplayOverride();
            if (playfield != null)
            {
                playfield.ReplayHiddenOverride = null;
                playfield.ScoreHUD.ReplayBadgeText = null;
            }
        }

        internal readonly record struct ReplayPlaybackTarget(
            ReplayPlaybackLoadResult LoadResult,
            BeatmapSet? Set,
            BeatmapDifficulty? Difficulty,
            bool UsedKeptNotes,
            bool IsEarlierReading);

        internal static ReplayPlaybackTarget ResolveReplayPlaybackTarget(
            string dataRoot,
            string? replayRelativePath,
            BeatmapSet? set,
            BeatmapDifficulty? diff,
            ChartNotesStore? chartNotes,
            bool viewingSyntheticChart = false,
            Func<string, long?>? storedFirstTicksLookup = null,
            string? localProfileId = null,
            string? localPlayerName = null)
        {
            if (set != null && diff != null && !string.IsNullOrEmpty(diff.ChartHash))
            {
                var loaded = TryLoadReplayForPlayback(dataRoot, replayRelativePath, diff.ChartHash, diff.FirstTicks, localProfileId, localPlayerName);
                if (loaded.Succeeded && loaded.Player != null && loaded.NormalizedRelativePath != null)
                    return new ReplayPlaybackTarget(loaded, set, diff, UsedKeptNotes: false, IsEarlierReading: false);
                if (!string.Equals(loaded.ErrorCode, "ERR_REPLAY_CHART_MISMATCH", StringComparison.Ordinal))
                    return new ReplayPlaybackTarget(loaded, null, null, UsedKeptNotes: false, IsEarlierReading: false);
            }

            // Earlier-reading play, HasNoIdentity chart, or removed/edited chart: play on the exact kept notes from
            // chart_notes, never on the new notes. Decode the .ortr once and build the shifted ReplayPlayer directly.
            var unverified = TryLoadReplayForPlayback(dataRoot, replayRelativePath, expectedChartHash: null, chartFirstTicks: 0, localProfileId, localPlayerName);
            if (!unverified.Succeeded || unverified.Player == null || unverified.NormalizedRelativePath == null)
                return new ReplayPlaybackTarget(unverified, null, null, UsedKeptNotes: false, IsEarlierReading: false);

            OrtrReplay replay = unverified.Player.Replay;
            string? replayHash = replay.ChartHashHex;
            long? firstTicks = replay.FirstTicks ?? storedFirstTicksLookup?.Invoke(unverified.NormalizedRelativePath);
            double keptOd = OrtrPackage.OdPlayed(replay, diff?.OverallDifficulty ?? 5.0);
            BeatmapDifficulty? keptDiff = chartNotes != null && firstTicks is long ft
                ? chartNotes.LoadDifficulty(
                    replayHash,
                    firstTicks: ft,
                    overallDifficulty: keptOd,
                    name: replay.ChartName ?? diff?.Name,
                    parentSet: set)
                : null;

            if (keptDiff == null
                || string.IsNullOrEmpty(replayHash)
                || !string.Equals(keptDiff.ChartHash, replayHash, StringComparison.OrdinalIgnoreCase))
            {
                string missingReason = set == null && diff == null
                    ? Texts.Results.ReplayNoChart()
                    : Texts.Results.ReplayEarlierNotesMissing();
                return new ReplayPlaybackTarget(
                    ReplayPlaybackLoadResult.Fail("ERR_REPLAY_KEPT_NOTES_MISSING", missingReason),
                    null, null, UsedKeptNotes: false, IsEarlierReading: false);
            }

            ReplayPlayer movedPlayer;
            try
            {
                string? badgePlayer = ResolveReplayBadgePlayerName(replay.ProfileId, localProfileId, localPlayerName);
                movedPlayer = new ReplayPlayer(replay.MovedTo(keptDiff.ChartHash, keptDiff.FirstTicks), badgePlayer);
            }
            catch (InvalidDataException ex)
            {
                Console.WriteLine($"[WARN] ERR_REPLAY_PLAYBACK_LOAD_FAILED: {replayRelativePath}: {ex.Message}");
                return new ReplayPlaybackTarget(
                    ReplayPlaybackLoadResult.Fail("ERR_REPLAY_LOAD_FAILED", Texts.Results.ReplayReadFailed()),
                    null, null, UsedKeptNotes: false, IsEarlierReading: false);
            }
            BeatmapSet replaySet = set ?? SyntheticSetForKeptPlay(
                new PlayRecord { ChartHash = keptDiff.ChartHash, ChartName = replay.ChartName },
                keptDiff);
            keptDiff.ParentSet = replaySet;
            if (diff?.Song != null)
                keptDiff.Song = diff.Song.Copy();
            if (diff is { ChartTimingPoints.Count: > 0 })
            {
                keptDiff.ChartTimingPoints = new List<TimingPoint>(diff.ChartTimingPoints);
                keptDiff.TimingPoints = new List<TimingPoint>(diff.ChartTimingPoints);
            }
            bool isEarlier = !viewingSyntheticChart && diff != null;
            return new ReplayPlaybackTarget(
                ReplayPlaybackLoadResult.Ok(movedPlayer, unverified.NormalizedRelativePath),
                replaySet,
                keptDiff,
                UsedKeptNotes: true,
                IsEarlierReading: isEarlier);
        }

        private void StartReplayPlayback(string? replayRelativePath)
        {
            if (retryPending) return;
            int loadGen = Interlocked.Increment(ref replayLoadGeneration);
            Interlocked.Exchange(ref pendingReplayLoad, null);

            BeatmapSet? set = currentBeatmapSet;
            BeatmapDifficulty? diff = currentDifficulty;
            bool wasSynthetic = viewingSyntheticChart;
            bool resultIsEarlier = playResult?.IsEarlierReading ?? false;
            string resultPrimaryAction = playResult?.PrimaryActionLabel ?? PlayResult.PlayAction;
            int resGen = Volatile.Read(ref resultsGeneration);

            // Read first, because the file can hold other notes than when it was listed.
            if (diff != null)
                LoadNotes(diff);

            string localProfileId = skinManager.PlayerProfileId.Value;
            string localPlayerName = ActiveRecordedPlayerName();

            if (set != null && diff != null && !string.IsNullOrEmpty(diff.ChartHash))
            {
                var loaded = TryLoadReplayForPlayback(dataRoot, replayRelativePath, diff.ChartHash, diff.FirstTicks, localProfileId, localPlayerName);
                if (loaded.Succeeded && loaded.Player != null && loaded.NormalizedRelativePath != null)
                {
                    ApplyReplayPlaybackTarget(
                        new ReplayPlaybackTarget(loaded, set, diff, UsedKeptNotes: false, IsEarlierReading: false),
                        set, diff, wasSynthetic, resultIsEarlier, resultPrimaryAction);
                    return;
                }
                if (!string.Equals(loaded.ErrorCode, "ERR_REPLAY_CHART_MISMATCH", StringComparison.Ordinal))
                {
                    ApplyReplayPlaybackTarget(
                        new ReplayPlaybackTarget(loaded, null, null, UsedKeptNotes: false, IsEarlierReading: false),
                        set, diff, wasSynthetic, resultIsEarlier, resultPrimaryAction);
                    return;
                }
            }

            // Earlier-reading or kept-notes lookup touches SQLite; keep it off the update thread.
            if (!string.IsNullOrWhiteSpace(replayRelativePath)) MenuClick.Ask();
            string rootPath = dataRoot;
            var notesStore = playStore?.ChartNotes;
            var store = playStore;
            _ = Task.Run(() =>
            {
                ReplayPlaybackTarget target;
                try
                {
                    target = ResolveReplayPlaybackTarget(
                        rootPath,
                        replayRelativePath,
                        set,
                        diff,
                        notesStore,
                        wasSynthetic,
                        path =>
                        {
                            try { return store?.GetByReplayPath(path)?.FirstTicks; }
                            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or ObjectDisposedException)
                            {
                                return null;
                            }
                        },
                        localProfileId,
                        localPlayerName);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    Console.WriteLine($"[WARN] ERR_REPLAY_PLAYBACK_LOAD_FAILED: {replayRelativePath}: {ex.Message}");
                    target = new ReplayPlaybackTarget(
                        ReplayPlaybackLoadResult.Fail("ERR_REPLAY_LOAD_FAILED", Texts.Results.ReplayReadFailed()),
                        null, null, UsedKeptNotes: false, IsEarlierReading: false);
                }

                var candidate = new PendingReplayLoad(loadGen, resGen, target, set, diff, wasSynthetic, resultIsEarlier, resultPrimaryAction);
                while (Volatile.Read(ref replayLoadGeneration) == loadGen)
                {
                    var current = Volatile.Read(ref pendingReplayLoad);
                    if (current != null && current.Generation >= loadGen)
                        break;
                    if (Interlocked.CompareExchange(ref pendingReplayLoad, candidate, current) == current)
                        break;
                }
            });
        }

        private void CancelPendingReplayLoad()
        {
            Interlocked.Increment(ref replayLoadGeneration);
            Interlocked.Exchange(ref pendingReplayLoad, null);
        }

        private void TakePendingReplayLoad()
        {
            var pending = Interlocked.Exchange(ref pendingReplayLoad, null);
            if (pending == null) return;
            if (currentScreen != ScreenState.Results
                || retryPending
                || pending.Generation != Volatile.Read(ref replayLoadGeneration)
                || pending.ResultsGeneration != Volatile.Read(ref resultsGeneration))
                return;

            ApplyReplayPlaybackTarget(
                pending.Target,
                pending.OriginSet,
                pending.OriginDiff,
                pending.WasSynthetic,
                pending.ResultIsEarlierReading,
                pending.ResultPrimaryAction);
        }

        private void ApplyReplayPlaybackTarget(
            ReplayPlaybackTarget target,
            BeatmapSet? originSet,
            BeatmapDifficulty? originDiff,
            bool wasSynthetic,
            bool resultIsEarlierReading,
            string resultPrimaryAction)
        {
            if (!target.LoadResult.Succeeded
                || target.LoadResult.Player == null
                || target.LoadResult.NormalizedRelativePath == null
                || target.Set == null
                || target.Difficulty == null)
            {
                notificationOverlay?.Post(
                    Texts.Results.ReplayPlaybackFailed(),
                    target.LoadResult.UserMessage ?? Texts.Results.ReplayLoadFailed(),
                    ToastType.Warning);
                return;
            }

            MenuClick.Ask();
            if (target.UsedKeptNotes && !wasSynthetic && originSet != null && originDiff != null)
                replayOriginChart = (originSet, originDiff);
            activeReplayIsEarlierReading = target.IsEarlierReading || resultIsEarlierReading;
            activeReplayPrimaryActionLabel = wasSynthetic
                ? PlayResult.DoneAction
                : resultPrimaryAction;
            BeginReplayGameplay(
                target.LoadResult.Player,
                target.LoadResult.NormalizedRelativePath,
                target.Set,
                target.Difficulty,
                PlayStart.First);
        }

        // The badge of a watched replay, with the rules its play is judged by.
        private static TextBuilt<string> ReplayBadge(ReplayPlayer player, BeatmapDifficulty diff)
        {
            OrtrReplay replay = player.Replay;
            int? judge = replay.IsRhythmJudgeRuleset || replay.Ruleset == OrtrReplay.RulesetVsrgTimedOd
                ? null
                : PlayEvaluator.RecoverJudgeLevel(replay.WindowsTicks, replay.RatePermille);
            double? chosenOd = replay.IsRhythmJudgeRuleset || judge != null ? null : PlayEvaluator.ParseOdOverride(replay.Mods);
            double chartOd = OrtrPackage.OdPlayed(replay, diff.OverallDifficulty);
            return new TextBuilt<string>(() => player.BadgeWith(chosenOd is double od
                ? PlayLabel.OfOd(od)
                : PlayLabel.Of(replay.Ruleset, replay.RhythmJudgeLevel, judge, chartOd)));
        }

        private void BeginReplayGameplay(
            ReplayPlayer player,
            string? replayRelativePath,
            BeatmapSet set,
            BeatmapDifficulty diff,
            PlayStart start)
        {
            CancelPendingStart();
            if (start == PlayStart.First) CancelRetry();
            ClearPause();
            resultsRescoreSession.Clear();
            replayRecorder.Discard();
            SetRatingsPausedForPlay(true);

            player.Reset();
            activeReplayPlayer = player;
            activeReplayPath = replayRelativePath;

            LoadNotes(diff);

            playGlobalAudioOffsetMs = (int)player.Replay.AudioOffsetMs;
            playLocalAudioOffsetMs = 0;
            playAudioOffsetMs = (int)player.Replay.AudioOffsetMs;
            playReleaseOffsetMs = (int)player.Replay.ReleaseOffsetMs;
            playOffsetsLocked = true;
            ClearGameplayAdjustmentOsd();

            if (player.IsVsrg || diff.Mode == GameMode.Vsrg)
            {
                vsrgGameMode ??= new VsrgGameMode(skinManager, audioManager, scoreProcessor);
                activeGameMode = vsrgGameMode;
                autoplay.IsEnabled = false;
                SwitchBeatmap(set, diff, startImmediately: true, start: start);
                if (LeaveUnreadable(diff)) return;

                VsrgChartTransforms.TryParseFromMods(player.Replay.Mods, out var replayTransform);
                KeymodeKey replayedIn = VsrgGameMode.KeymodeOf(player.Replay) ?? PlayKeymodeOf(diff);
                ResolvedVsrgSettings resolvedReplayVsrg = vsrgSettings.Resolve(replayedIn);
                ApplyKeymodeVsrgSkin(resolvedReplayVsrg.ActiveSkin);
                VsrgKeybindMap replayKeybinds = vsrgSettings.GetKeybindMap(replayedIn);
                var replayConfig = new GameModeSessionConfig
                {
                    Set = set,
                    Difficulty = diff,
                    PlaybackRate = player.PlaybackRate,
                    AudioOffsetMs = playAudioOffsetMs,
                    VisualOffsetMs = (int)player.Replay.VisualOffsetMs,
                    ReleaseOffsetMs = playReleaseOffsetMs,
                    IsAutoplay = false,
                    OfficialMode = player.Ruleset == OrtrReplay.RulesetVsrgTimedOd,
                    JudgeLevel = PlayEvaluator.RecoverJudgeLevel(player.Replay.WindowsTicks, player.Replay.RatePermille) ?? JudgeLevels.Standard,
                    // A chart whose overall difficulty was changed since is watched at the one it was played at.
                    OdOverride = PlayedOdOf(player.Replay, diff) is var playedOd && playedOd != diff.OverallDifficulty
                        ? playedOd
                        : PlayEvaluator.ParseOdOverride(player.Replay.Mods),
                    ActiveModIds = player.Replay.Mods,
                    VsrgModFlags = VsrgGameMode.ToModFlags(replayTransform),
                    RandomSeed = replayTransform.RandomSeed,
                    VsrgRulesetId = player.Ruleset,
                    VsrgScrollPixelsPerSecond = resolvedReplayVsrg.ScrollSpeedPxPerSec,
                    VsrgUpscroll = resolvedReplayVsrg.Upscroll,
                    VsrgScratchSide = resolvedReplayVsrg.ScratchSide,
                    VsrgReceptorPosition = resolvedReplayVsrg.PlayerReceptorPosition,
                    VsrgSplitPlayfield = resolvedReplayVsrg.SplitPlayfield,
                    KeybindMap = replayKeybinds,
                    ReplayPlayer = player
                };
                vsrgGameMode.BeginSession(replayConfig);
                vsrgGameMode.VsrgPlayfield.ScoreHUD.ReplayBadge = ReplayBadge(player, diff);
                vsrgGameMode.VsrgPlayfield.URBar.SetActiveRuleset(
                    ResolveReplayUrBarRuleset(GameMode.Vsrg, player.Ruleset, replayConfig.JudgeLevel, replayConfig.OdOverride ?? diff.OverallDifficulty));
                ResetPlayEnd(vsrgGameMode.ActiveDifficulty ?? diff);
                return;
            }

            activeGameMode = typingGameMode;
            autoplay.IsEnabled = false;
            playfield.ScoreHUD.IsAutoplay = false;
            scoreProcessor.SetReplayOverride(player.Windows, player.RatePermille, player.Replay.RhythmJudgeLevel, player.ReleaseWindows);
            int? typingReplayJudge = player.Replay.IsRhythmJudgeRuleset
                ? null
                : PlayEvaluator.RecoverJudgeLevel(player.Replay.WindowsTicks, player.Replay.RatePermille);
            playfield.URBar.SetActiveRuleset(
                ResolveReplayUrBarRuleset(GameMode.Typing, player.Ruleset, typingReplayJudge, diff.OverallDifficulty));
            playfield.ReplayHiddenOverride = player.HasHiddenMod;
            playfield.ScoreHUD.ReplayBadge = ReplayBadge(player, diff);

            SwitchBeatmap(set, diff, startImmediately: true, start: start);
            if (LeaveUnreadable(diff)) return;
            playfield.PlaybackRate = player.PlaybackRate;
            ResetPlayEnd(diff);
        }

        // The typing replays this build can play back: ruleset 0, and Rhythm Judge (4).
        internal static bool IsTypingPlayable(ulong ruleset, string? rulesVersion) =>
            (ruleset is OrtrReplay.RulesetOpenRt or OrtrReplay.RulesetRhythmJudgeTyping)
            && OrtrPackage.IsSupportedRulesVersion(ruleset, rulesVersion);

        internal static bool IsReplayWatchable(OrtrReplay replay) =>
            replay.Origin == OrtrReplay.OriginOpenRt
            && (IsTypingPlayable(replay.Ruleset, replay.RulesVersion)
                || (replay.IsVsrgRuleset
                    && VsrgRulesetRegistry.TryGet(replay.Ruleset, out var vsrgRuleset)
                    && string.Equals(replay.RulesVersion, vsrgRuleset.RulesVersion, StringComparison.Ordinal)));

        /// <summary>Outcome of validating and compiling an <c>.ortr</c> package for live replay playback.</summary>
        public readonly record struct ReplayPlaybackLoadResult(
            bool Succeeded,
            ReplayPlayer? Player,
            string? NormalizedRelativePath,
            string? ErrorCode,
            string? UserMessage)
        {
            public static ReplayPlaybackLoadResult Ok(ReplayPlayer player, string normalizedRelativePath) =>
                new(true, player, normalizedRelativePath, null, null);

            public static ReplayPlaybackLoadResult Fail(string errorCode, string userMessage) =>
                new(false, null, null, errorCode, userMessage);
        }

        /// <summary>
        /// Validates that <paramref name="replayRelativePath"/> stays inside the <c>Replays</c> folder of
        /// <paramref name="dataRoot"/> without traversal or symlink escapes, reads it via
        /// <see cref="OrtrPackage.Read(string)"/>, verifies OpenRT ruleset parameters and optional
        /// <paramref name="expectedChartHash"/>, and compiles a <see cref="ReplayPlayer"/> of the play as it lies on that chart,
        /// whose first note starts at <paramref name="chartFirstTicks"/> (<see cref="OrtrReplay.MovedTo"/>).
        /// </summary>
        private static string? ResolveReplayBadgePlayerName(string? storedProfileId, string? localProfileId, string? localPlayerName)
        {
            string normalizedStored = SkinManager.NormalizeProfileId(storedProfileId);
            string normalizedLocal = SkinManager.NormalizeProfileId(localProfileId);
            if (normalizedStored.Length > 0 && string.Equals(normalizedStored, normalizedLocal, StringComparison.OrdinalIgnoreCase))
                return SkinManager.NormalizePlayerName(localPlayerName);
            return null;
        }

        public static ReplayPlaybackLoadResult TryLoadReplayForPlayback(
            string dataRoot,
            string? replayRelativePath,
            string? expectedChartHash,
            long chartFirstTicks = 0,
            string? localProfileId = null,
            string? localPlayerName = null)
        {
            try
            {
                if (!TryResolveReplayFile(
                        dataRoot,
                        replayRelativePath,
                        out string fullDataRoot,
                        out string resolvedFullPath,
                        out ReplayPlaybackLoadResult pathFailure))
                {
                    return pathFailure;
                }

                var replay = OrtrPackage.Read(resolvedFullPath).Replay;
                bool isTypingReplay = replay.Origin == OrtrReplay.OriginOpenRt
                    && IsTypingPlayable(replay.Ruleset, replay.RulesVersion);
                bool isVsrgReplay = replay.Origin == OrtrReplay.OriginOpenRt
                    && replay.IsVsrgRuleset
                    && VsrgRulesetRegistry.TryGet(replay.Ruleset, out var vsrgRuleset)
                    && string.Equals(replay.RulesVersion, vsrgRuleset.RulesVersion, StringComparison.Ordinal);

                if (!isTypingReplay && !isVsrgReplay)
                {
                    return ReplayPlaybackLoadResult.Fail(
                        "ERR_ORTR_RULESET_UNSUPPORTED",
                        replay.Origin == OrtrReplay.OriginOpenRt
                            ? Texts.Results.ReplayUnknownRules()
                            : Texts.Results.ReplayRulesForeign());
                }
                if (replay.WindowsTicks is not { Length: 6 }
                    || replay.ReleaseWindowsTicks is not { Length: 6 }
                    || (isVsrgReplay && (replay.KeyCount is not int kc || !FormatKeys.IsValidVsrgKeyCount(kc)))
                    || replay.RatePermille == 0
                    || replay.RatePermille > int.MaxValue)
                {
                    return ReplayPlaybackLoadResult.Fail(
                        "ERR_ORTR_FIELD_INVALID",
                        Texts.Results.ReplayValuesInvalid());
                }

                string? replayHash = replay.ChartHashHex;
                if (!string.IsNullOrEmpty(replayHash)
                    && !string.IsNullOrEmpty(expectedChartHash)
                    && !string.Equals(replayHash, expectedChartHash, StringComparison.OrdinalIgnoreCase))
                {
                    return ReplayPlaybackLoadResult.Fail(
                        "ERR_REPLAY_CHART_MISMATCH",
                        Texts.Results.ReplayChartMismatch());
                }

                string? badgePlayer = ResolveReplayBadgePlayerName(replay.ProfileId, localProfileId, localPlayerName);
                var player = new ReplayPlayer(replay.MovedTo(expectedChartHash, chartFirstTicks), badgePlayer);
                return ReplayPlaybackLoadResult.Ok(
                    player,
                    ReplayPath.NormalizeRelativePath(fullDataRoot, resolvedFullPath));
            }
            catch (NotSupportedException ex)
            {
                Console.WriteLine($"[WARN] ERR_REPLAY_PLAYBACK_UNSUPPORTED: {replayRelativePath}: {ex.Message}");
                return ReplayPlaybackLoadResult.Fail("ERR_ORTR_RULESET_UNSUPPORTED", Texts.Results.ReplayUnknownRules());
            }
            catch (InvalidDataException ex) when (ex.Message.StartsWith("ERR_ORTR_VERSION_UNSUPPORTED", StringComparison.Ordinal))
            {
                Console.WriteLine($"[WARN] ERR_REPLAY_PLAYBACK_VERSION_UNSUPPORTED: {replayRelativePath}: {ex.Message}");
                return ReplayPlaybackLoadResult.Fail("ERR_ORTR_VERSION_UNSUPPORTED", Texts.Results.ReplayVersionUnsupported());
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                Console.WriteLine($"[WARN] ERR_REPLAY_PLAYBACK_LOAD_FAILED: {replayRelativePath}: {ex.Message}");
                return ReplayPlaybackLoadResult.Fail("ERR_REPLAY_LOAD_FAILED", Texts.Results.ReplayReadFailed());
            }
        }

        private static bool TryResolveReplayFile(
            string dataRoot,
            string? replayRelativePath,
            out string fullDataRoot,
            out string resolvedFullPath,
            out ReplayPlaybackLoadResult failure)
        {
            fullDataRoot = "";
            resolvedFullPath = "";
            if (string.IsNullOrWhiteSpace(dataRoot) || dataRoot.Contains('\0'))
            {
                failure = ReplayPlaybackLoadResult.Fail("ERR_REPLAY_PATH_INVALID", Texts.Results.ReplayFolderMissing());
                return false;
            }
            if (string.IsNullOrWhiteSpace(replayRelativePath) || replayRelativePath.Contains('\0'))
            {
                failure = ReplayPlaybackLoadResult.Fail(ReplayExporter.ErrReplayNotFound, Texts.Results.ReplayUnreachable());
                return false;
            }

            string osInput = replayRelativePath
                .Replace('/', Path.DirectorySeparatorChar)
                .Replace('\\', Path.DirectorySeparatorChar);
            if (Path.IsPathRooted(osInput) || Path.IsPathFullyQualified(osInput))
            {
                failure = ReplayPlaybackLoadResult.Fail("ERR_REPLAY_PATH_ESCAPE", Texts.Results.ReplayPathOutside());
                return false;
            }

            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            fullDataRoot = Path.GetFullPath(dataRoot);
            string replaysRoot = Path.GetFullPath(ChartLibrary.ReplaysDirectory(fullDataRoot));
            string replaysPrefix = replaysRoot + Path.DirectorySeparatorChar;
            string candidate = Path.GetFullPath(Path.Combine(fullDataRoot, osInput));
            if (!candidate.StartsWith(replaysPrefix, comparison)
                || !candidate.EndsWith(OrtrPackage.Extension, StringComparison.OrdinalIgnoreCase))
            {
                failure = ReplayPlaybackLoadResult.Fail("ERR_REPLAY_PATH_ESCAPE", Texts.Results.ReplayPathOutside());
                return false;
            }
            if (!File.Exists(candidate))
            {
                failure = ReplayPlaybackLoadResult.Fail(ReplayExporter.ErrReplayNotFound, Texts.Results.ReplayMissing());
                return false;
            }

            // The folder itself may be a link to another drive, so the file is held against where it really is.
            string realReplaysRoot = ResolveReplayRealPath(replaysRoot);
            string realReplaysPrefix = Path.EndsInDirectorySeparator(realReplaysRoot)
                ? realReplaysRoot
                : realReplaysRoot + Path.DirectorySeparatorChar;
            string realCandidate = ResolveReplayRealPath(candidate);
            if (!realCandidate.StartsWith(realReplaysPrefix, comparison)
                || !realCandidate.EndsWith(OrtrPackage.Extension, StringComparison.OrdinalIgnoreCase))
            {
                failure = ReplayPlaybackLoadResult.Fail("ERR_REPLAY_PATH_ESCAPE", Texts.Results.ReplayLinkOutside());
                return false;
            }

            resolvedFullPath = candidate;
            failure = default;
            return true;
        }

        private static string ResolveReplayRealPath(string fullPath, int depth = 0)
        {
            const int maxLinkHops = 40;
            if (depth > maxLinkHops)
                throw new IOException("ERR_REPLAY_PATH_ESCAPE: too many symbolic link levels.");

            string root = Path.GetPathRoot(fullPath) ?? Path.DirectorySeparatorChar.ToString();
            string relative = Path.GetRelativePath(root, fullPath);
            if (relative == ".")
                return Path.GetFullPath(root);

            string current = root;
            int hops = depth;
            foreach (string part in relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                current = Path.Combine(current, part);
                FileSystemInfo info = Directory.Exists(current)
                    ? new DirectoryInfo(current)
                    : new FileInfo(current);
                if (info.ResolveLinkTarget(returnFinalTarget: true) is FileSystemInfo target)
                {
                    if (++hops > maxLinkHops)
                        throw new IOException("ERR_REPLAY_PATH_ESCAPE: too many symbolic link levels.");
                    current = ResolveReplayRealPath(Path.GetFullPath(target.FullName), hops);
                }
            }
            return Path.GetFullPath(current);
        }

        /// <summary>A window point on a <paramref name="width"/>×<paramref name="height"/> canvas letterboxed into the window (kit screens).</summary>
        private Vector2 ToCanvas(Vector2 windowPoint, float width, float height)
        {
            var (windowWidth, windowHeight) = WindowSize;
            var (scale, offsetX, offsetY) = VeldridRenderer.Letterbox(windowWidth, windowHeight, width, height);
            return new Vector2(windowPoint.X / scale - offsetX, windowPoint.Y / scale - offsetY);
        }

        /// <summary>
        /// A click on <paramref name="hit"/> of song select (update thread), with the chart a row or a difficulty button stands
        /// for: a row selects, the selected row plays, and the buttons do what they say.
        /// </summary>
        private void ClickSongSelect(SongSelectHit hit, ChartListItem? item) =>
            ClickSongSelectWithModifiers(hit, item, ModifierKeys.None);

        private void ClickSongSelectWithModifiers(SongSelectHit hit, ChartListItem? item, ModifierKeys modifiers)
        {
            if (rulesetMenuOpen && hit.Action is not (SongSelectHit.RulesetAction or SongSelectHit.RulesetChoiceAction)
                && !SongSelectHit.IsScoringPopoverAction(hit.Action))
                CloseSongSelectRulesetMenu();
            if (songSelectScreen.HandleScoreClick(hit)) return;
            songSelectScreen.NoteClick(hit.Action);
            switch (hit.Action)
            {
                case SongSelectHit.SpeedDecreaseAction:
                    StepSongSelectSpeed(-(modifiers.HasFlag(ModifierKeys.Shift) ? PlaybackSpeed.ShiftStepCount : 1));
                    break;
                case SongSelectHit.SpeedIncreaseAction:
                    StepSongSelectSpeed(modifiers.HasFlag(ModifierKeys.Shift) ? PlaybackSpeed.ShiftStepCount : 1);
                    break;
                case SongSelectHit.SpeedResetAction:
                    ResetSongSelectSpeed();
                    break;
                case SongSelectHit.SpeedChipAreaAction:
                    break;
                case SongSelectHit.TabAction:
                    MenuClick.AskIf(SelectKeymodeTab(hit.Index));
                    break;
                case SongSelectHit.RulesetAction:
                    MenuClick.AskIf(ToggleSongSelectRulesetMenu());
                    break;
                case SongSelectHit.RulesetChoiceAction:
                    MenuClick.Ask();
                    SelectSongSelectRulesetChoice(hit.Index);
                    break;
                case SongSelectHit.ScoringPopoverAreaAction:
                    break;
                case SongSelectHit.ScoringTabAction:
                    ChooseScoring(() => SelectScoringPopoverTab((ScoringPopoverTab)hit.Index));
                    break;
                case SongSelectHit.ScoringRhythmJudgeLevelAction:
                    ChooseScoring(() => SelectScoringRhythmJudgeLevel(hit.Index));
                    break;
                case SongSelectHit.ScoringEtternaLevelAction:
                    ChooseScoring(() => SelectScoringEtternaLevel(hit.Index));
                    break;
                case SongSelectHit.ScoringOsuAutoOdAction:
                    ChooseScoring(SelectScoringOsuAutoOd);
                    break;
                case SongSelectHit.ScoringOsuOdAction:
                    ChooseScoring(() => SelectScoringOsuOd(hit.Index));
                    break;
                case SongSelectHit.ScoringOfficialAutoOdAction:
                    ChooseScoring(SelectScoringOfficialAutoOd);
                    break;
                case SongSelectHit.ScoringOfficialOdAction:
                    ChooseScoring(() => SelectScoringOfficialOd(hit.Index));
                    break;
                case SongSelectHit.ScoringOfficialSpeedScalesOdAction:
                    ChooseScoring(ToggleScoringOfficialSpeedScalesOd);
                    break;
                case SongSelectHit.ScoringManageAllAction:
                    MenuClick.Ask();
                    CloseSongSelectRulesetMenu();
                    if (OpenRulesetsHandler != null) OpenRulesetsHandler();
                    else OpenSettingsSidebar();
                    break;
                case SongSelectHit.ScoringDoneAction:
                    MenuClick.Ask();
                    CloseSongSelectRulesetMenu();
                    break;
                case SongSelectHit.UserPillAction:
                    MenuClick.Ask();
                    OpenProfile();
                    break;
                case SongSelectHit.RailAction:
                    OpenFromRail(hit.Index);
                    break;
                // The chosen chart, not the loaded one: the music follows a choice only after a moment. A row pressed before
                // other rows came can be gone when it is released.
                case SongSelectHit.RowAction when item != null && FindIndex(chartList.Items, item.Difficulty) >= 0:
                    if (ReferenceEquals(item.Difficulty, chartList.SelectedDifficulty))
                    {
                        ConfirmSelection();
                    }
                    else
                    {
                        MenuClick.Ask();
                        chartList.Select(item.Set, item.Difficulty);
                        KeepLayoutOfChoice();
                        // The list scrolls to the choice, so the second press of a double click may find another row there.
                        songSelectScreen.AwaitDoubleClick(item);
                    }
                    break;
                case SongSelectHit.PillAction when item != null:
                    ChooseDifficulty(item);
                    break;
                case SongSelectHit.SettingsAction:
                    MenuClick.Ask();
                    OpenSettingsSidebar();
                    break;
                case SongSelectHit.ModsAction:
                    MenuClick.Ask();
                    OpenMods();
                    break;
                case SongSelectHit.OffsetDecreaseAction:
                    AdjustSelectedSongSelectOffset(-(IsFineOffsetModifierHeld() ? ChartStateStore.FineStepMs : ChartStateStore.CoarseStepMs));
                    break;
                case SongSelectHit.OffsetIncreaseAction:
                    AdjustSelectedSongSelectOffset(IsFineOffsetModifierHeld() ? ChartStateStore.FineStepMs : ChartStateStore.CoarseStepMs);
                    break;
                case SongSelectHit.OffsetResetAction:
                    ResetSelectedSongSelectOffset();
                    break;
                case SongSelectHit.OffsetAreaAction:
                    break;
                case SongSelectHit.LikeSongAction:
                    ToggleHeaderLike();
                    break;
                case SongSelectHit.OpenMusicAction:
                    MenuClick.Ask();
                    OpenMusic();
                    break;
                case SongSelectHit.PreviousSongAction:
                    PlayerPrevious();
                    break;
                case SongSelectHit.PlayPauseAction:
                    TogglePlayerPause();
                    break;
                case SongSelectHit.NextSongAction:
                    PlayerNext();
                    break;
                case OpenFolderAction:
                    MenuClick.Ask();
                    OpenFolder(ChartLibrary.ImportDirectory(dataRoot));
                    break;
                case SongSelectKeymodeTabs.AddSongFolderAction:
                    MenuClick.Ask();
                    AddExternalFolderWithPicker();
                    break;
            }
        }

        // Starts the chosen chart; an empty list has none, and the press then does nothing.
        private void ConfirmSelection()
        {
            bool canStart = chartList.Items.Count > 0 && chartList.SelectedDifficulty != null;
            if (canStart && songSelectScreen.FocusedStop == SongSelectFocus.Search)
                songSelectScreen.SetFocus(SongSelectFocus.List);
            MenuClick.AskIf(canStart);
            chartList.ConfirmSelection();
        }

        // A press on the tab or level already chosen changes nothing and does not click.
        private void ChooseScoring(Action choose)
        {
            var before = ScoringNow();
            choose();
            MenuClick.AskIf(ScoringNow() != before);
        }

        private (ScoringPopoverTab Tab, string Rules, int Level, bool Official, bool OfficialOdOn, double OfficialOd, bool SpeedScalesOd) ScoringNow() =>
            (scoringPopoverTab, ActiveRulesetIdFor(ActiveSettingsMode(), ActiveSettingsKeymode()), skinManager.RhythmJudgeLevel.Value,
                skinManager.ShowOfficialRatings.Value, modManager.IsModActive(OdOverrideMod.Id), modManager.OdValue, skinManager.OfficialRtSpeedScalesOd.Value);
        private const string OpenFolderAction = SongSelectKeymodeTabs.OpenFolderAction;

        private void ApplyKeymodeVsrgSkin(string skinName)
        {
            if (string.IsNullOrWhiteSpace(skinName)
                || string.Equals(skinManager.CurrentVsrgSkin.Value.Name, skinName, StringComparison.OrdinalIgnoreCase))
                return;
            applyingKeymodeVsrgSkin = true;
            try
            {
                skinManager.SelectVsrgSkin(skinName);
            }
            finally
            {
                applyingKeymodeVsrgSkin = false;
            }
        }

        private void PublishKeymodeTabSnapshot()
        {
            var activeKm = keymodeTabs.ActiveKeymode;
            keymodeTabSnapshot = new KeymodeTabSnapshot(
                keymodeTabs.VisibleLabels,
                keymodeTabs.ActiveIndex,
                activeKm)
            {
                ModeTabs = keymodeTabs.Tabs,
                Layouts = keymodeTabs.Choices
            };
            songSelectScreen?.SyncTopControls(
                keymodeTabs.VisibleLabels.Count,
                keymodeTabs.ActiveIndex,
                songSelectRulesetSnapshot.Popover != null || songSelectRulesetSnapshot.ActiveLabel != null);
            if (activeKm is KeymodeKey km)
                RefreshModeRatingAsync(km);
        }

        // A pass over a large library saves many batches a second, and each one taken up reads every list again, so they are
        // taken up at most this often.
        private const double SavedBatchPaceMs = 1000.0;
        private int savedBatchPending;
        private double savedBatchTakenMs = double.NegativeInfinity;

        private void WatchScannedPlays(ReplayRepairScanner scanner)
        {
            scanner.BatchSaved += () => Interlocked.Exchange(ref savedBatchPending, 1);
            scanner.PassCompleted += ShowScannedPlays;
        }

        // On the update thread. A batch that comes too soon after the last one waits here until its turn, so that the last
        // batch before a pass stops for a play is not left out.
        private void TakeSavedBatches(double nowMs)
        {
            if (nowMs - savedBatchTakenMs < SavedBatchPaceMs || Interlocked.Exchange(ref savedBatchPending, 0) == 0) return;
            savedBatchTakenMs = nowMs;
            PlaysChanged();
        }

        // A pass can bring plays and ratings that are not on screen yet, such as the first R7 results of old plays.
        private void ShowScannedPlays(ReplayRepairReport pass)
        {
            if (pass.IndexedPlays == 0 && pass.ScoredAtR7 == 0) return;
            PlaysChanged();
        }

        // Plays were saved or judged: song select, the header and the profile page read them again. Any thread may call it.
        private void PlaysChanged()
        {
            Interlocked.Increment(ref playSaveGeneration);
            RefreshModeRatingAsync(keymodeTabSnapshot.ActiveKeymode ?? KeymodeKey.Typing);
            profileScreen?.Refresh();
        }

        // What a rating read asks of the library; a test puts its own in.
        private Func<PlayStore, KeymodeKey, double?>? ratingReader;

        // Starts a rating read on a worker; a test puts its own in, to hold a read that has not begun.
        private Func<Action, Task> startRatingRead = Task.Run;

        // The rating reads still under way, which the database stays open for.
        private readonly object ratingReadsLock = new();
        private readonly List<Task> ratingReads = new();
        private volatile bool ratingReadsEnded;

        private void RefreshModeRatingAsync(KeymodeKey keymode)
        {
            if (playStore == null)
            {
                cachedModeRating = new ModeRatingCache(keymode, null);
                return;
            }
            int gen = Interlocked.Increment(ref modeRatingGeneration);
            var store = playStore;
            bool split = vsrgSettings.SplitRatings.Value;
            string? localProfileId = skinManager?.PlayerProfileId.Value;
            void Read()
            {
                if (ratingReadsEnded) return;
                double? avg = null;
                try
                {
                    avg = ratingReader != null ? ratingReader(store, keymode) : ReadModeRating(store, keymode, split, localProfileId);
                }
                catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or ObjectDisposedException or InvalidOperationException)
                {
                }
                if (Volatile.Read(ref modeRatingGeneration) == gen)
                    cachedModeRating = new ModeRatingCache(keymode, avg);
            }
            lock (ratingReadsLock)
            {
                if (ratingReadsEnded) return;
                ratingReads.RemoveAll(t => t.IsCompleted);
                ratingReads.Add(startRatingRead(Read));
            }
        }

        // Waits for the rating reads under way and starts no other, so that the database can be closed.
        private void FinishRatingReads()
        {
            Task[] inFlight;
            lock (ratingReadsLock)
            {
                ratingReadsEnded = true;
                inFlight = ratingReads.ToArray();
            }
            try
            {
                if (!Task.WaitAll(inFlight, ReplaySaveDrainTimeout))
                    Console.WriteLine($"[WARN] ERR_RATING_READ_DRAIN_TIMEOUT: a rating read did not finish within {ReplaySaveDrainTimeout.TotalSeconds:F0} s");
            }
            catch (AggregateException ex)
            {
                Console.WriteLine($"[ERROR] ERR_RATING_READ_FAILED: {ex.GetBaseException().Message}");
            }
        }

        /// <summary>
        /// The player's rating in <paramref name="keymode"/>: the average of the best performance at R7 on each of the 20
        /// best charts, or null without a rated play. The plays of every layout with its number of lanes count, or with
        /// <paramref name="splitByLayout"/> those of this layout alone.
        /// </summary>
        public static double? ReadModeRating(PlayStore store, KeymodeKey keymode, bool splitByLayout = false, string? localProfileId = null)
        {
            ArgumentNullException.ThrowIfNull(store);
            bool filterProfile = !string.IsNullOrEmpty(localProfileId);
            using var conn = store.Database.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"""
                SELECT AVG(top_rs) FROM (
                    SELECT MAX(rhythm_score) AS top_rs
                    FROM plays
                    WHERE {PlayStore.PlayedIn()}
                      AND r7_grade != '' AND rhythm_score > 0{(filterProfile ? " AND profile_id = $profile_id" : "")}
                    GROUP BY CASE WHEN chart_hash != '' THEN chart_hash ELSE replay_path END
                    ORDER BY top_rs DESC
                    LIMIT 20
                );
                """;
            PlayStore.BindPlayedIn(cmd, keymode, everyLayout: !splitByLayout);
            if (filterProfile)
                cmd.Parameters.AddWithValue("$profile_id", localProfileId!);
            object? scalar = cmd.ExecuteScalar();
            if (scalar == null || scalar == DBNull.Value)
                return null;
            double value = Convert.ToDouble(scalar, CultureInfo.InvariantCulture);
            return double.IsFinite(value) && value > 0.0 ? value : null;
        }

        // The buttons are those of the last frame: they do nothing once another song or mode is shown. Choosing the difficulty
        // already chosen would load its music a second time.
        private void ChooseDifficulty(ChartListItem item)
        {
            if (item.Set != (chartList.SelectedSet ?? currentBeatmapSet) || ReadForThisMode(item.Set, item.Difficulty) is not { } chart) return;
            if (item.Difficulty != chartList.SelectedDifficulty)
            {
                MenuClick.Ask();
                chartList.Select(chart.Set, chart.Difficulty);
            }
            KeepLayoutOfChoice();
        }

        // A chart chosen by hand keeps its tab on the layout it was chosen in: songs that arrive later do not move it.
        private void KeepLayoutOfChoice()
        {
            if (chartList.Items.Count > 0 && keymodeTabs.ActiveKeymode is { Mode: GameMode.Vsrg } inUse)
                vsrgSettings.KeepLayout(inUse);
        }

        private bool SelectKeymodeTab(int index)
        {
            if (!keymodeTabs.SelectTab(index)) return false;
            ApplyActiveKeymodeSwitch();
            return true;
        }

        private bool CycleKeymodeTab(int direction)
        {
            if (!keymodeTabs.Cycle(direction)) return false;
            ApplyActiveKeymodeSwitch();
            return true;
        }

        private void ApplyActiveKeymodeSwitch() => ShowActiveKeymode(wanted: null);

        // Shows the tab now active, with a chart to choose in it whatever its rows are, or without one.
        private void ShowActiveKeymode(ChartListItem? wanted)
        {
            listDue = false;
            CloseSongSelectRulesetMenu();
            PublishKeymodeTabSnapshot();
            modManager.ActiveMode = keymodeTabs.ActiveMode;
            RefreshSongSelectRulesetSnapshot();
            // Stops a glide, and drops a row held over from the tab left, which would be chosen on release.
            songSelectScreen.CancelPointer();

            var library = loadedBeatmaps;
            if (keymodeTabs.ActiveKeymode is not KeymodeKey activeKm) return;

            Interlocked.Increment(ref searchGeneration);
            searchDueMs = double.NaN;
            // Until a large library's rows are there the list is empty, so that nothing of the tab left can be chosen.
            // Visual snapshots make them here, so that no shot depends on how long that takes.
            if (snapshotDirectory == null && keymodeTabs.Tabs.Sum(tab => tab.ChartCount) > ChartsSortedAtOnce)
            {
                var none = new List<ChartListItem>();
                awaitedRows = new AwaitedRows(none, NowMs());
                ListCharts(none, searchQuery, searchSort, keepView: false, wanted);
                SearchChanged(immediately: true);
                return;
            }
            var context = new SearchContext { DateAddedOf = dateAdded.Get, RatingOf = d => shownRatings.Of(d).SearchValue };
            var found = ChartSearch.Run(searchQuery, searchSort, library, context, activeKm, keymodeTabs.Choices);
            ListCharts(RowsOf(found), searchQuery, searchSort, keepView: false, wanted);
        }

        // The list's rows for what a search found, one for each chart.
        private static List<ChartListItem> RowsOf(List<FilteredSet> found)
        {
            var rows = new List<ChartListItem>(found.Sum(song => song.Difficulties.Count));
            foreach (var song in found)
            {
                foreach (var difficulty in song.Difficulties) rows.Add(new ChartListItem(song.Set, difficulty));
            }
            return rows;
        }

        /// <summary>
        /// Whether the list may take new rows. New rows can choose a chart, and with it its music and clock. A play, a watched
        /// replay and the results keep theirs, so whatever a search, an order, a rating, a reading of the library or the layouts
        /// bring waits until song select is back.
        /// </summary>
        private bool ListFollows => currentScreen == ScreenState.SongSelect;

        /// <summary>
        /// Shows <paramref name="rows"/>, which the active tab lists for a search and an order (update thread). A search, a
        /// tab and a library all bring their rows here, and only here the chosen chart is looked up in the library: it stays,
        /// listed or not, and when it is gone, the one playing takes its place. The rows choose a chart when they are the
        /// first with a song for the search and the mode as they stand and no play or result has opened since the player asked
        /// for them, or when no chart is left.
        /// </summary>
        /// <param name="rows">The new rows.</param>
        /// <param name="query">The search the rows were made for, which the player may have changed since.</param>
        /// <param name="sort">The order the rows were made in.</param>
        /// <param name="keepView">Whether the player asked for nothing new, so that the rows in view stay in view.</param>
        /// <param name="wanted">A chart of the library to choose in place of all that, whether the rows list it or not.</param>
        private void ListCharts(List<ChartListItem> rows, string query, SortMode sort, bool keepView, ChartListItem? wanted = null)
        {
            var mode = keymodeTabs.ActiveKeymode;
            bool answers = query == searchQuery;
            var before = chartList.Selected;
            var chosen = wanted ?? ReadForThisMode(before?.Set, before?.Difficulty);
            // One of a mode that the tab does not list is not gone. The tabs know what was chosen in each mode.
            if (chosen == null && before != null && IsListedNow(before.Difficulty)) chosen = ReadForThisMode(currentBeatmapSet, currentDifficulty);
            chartList.PopulatePrepared(rows, chosen, chooses: wanted == null && answers && answered != (query, mode), keepView && searchMatches >= 0);
            // A chart that is wanted answers too: the rows still to come leave it chosen.
            if (answers && (rows.Count > 0 || wanted != null)) answered = (query, mode);
            // Counts as answered only once the rows are there, because the draw thread reads the two one after the other.
            if (answers && sort == searchSort) searchMatches = rows.Count;
            listedBySearch = true;
            if (chartList.Selected == null)
            {
                highlighted = null;
                CancelPendingStart();
            }
        }

        // A chart as the library has it now, or null when it is gone or the active tab does not list it.
        private ChartListItem? ReadForThisMode(BeatmapSet? set, BeatmapDifficulty? difficulty) =>
            ReadAgain(loadedBeatmaps, set, difficulty) is { } chart && IsListedNow(chart.Difficulty) ? chart : null;

        private bool IsListedNow(BeatmapDifficulty chart) =>
            keymodeTabs.ActiveKeymode is not { } mode || keymodeTabs.Choices.Shows(mode, chart);

        private IReadOnlyList<RulesetEntry> RulesetsForMode(GameMode mode)
        {
            if (rulesetLibrary == null) return Array.Empty<RulesetEntry>();
            var all = rulesetLibrary.ListAll();
            var matches = new List<RulesetEntry>(all.Count);
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Definition.TargetMode == null || all[i].Definition.TargetMode == mode)
                    matches.Add(all[i]);
            }
            return matches;
        }

        // Only built-in rules judge a play: a saved id that names a ruleset of the player's own stands for the mode's default.
        private string ActiveRulesetIdFor(GameMode mode, KeymodeKey keymode)
        {
            string saved = mode == GameMode.Vsrg && keymode.Mode == GameMode.Vsrg && keymode.IsValid
                ? vsrgSettings.Resolve(keymode).ActiveRulesetId
                : (mode == GameMode.Vsrg ? vsrgSettings.ActiveRulesetId.Value : vsrgSettings.TypingActiveRulesetId.Value);
            if (RulesetLibrary.JudgesPlays(saved)) return saved;
            return mode == GameMode.Vsrg ? VsrgSettings.DefaultActiveRulesetId : VsrgSettings.DefaultTypingActiveRulesetId;
        }

        // The details tile shows the OD the play will use.
        private double PlayOdOf(BeatmapDifficulty difficulty) =>
            (difficulty.Mode == GameMode.Vsrg
                ? VsrgRulesetChoice.Parse(ActiveRulesetIdFor(GameMode.Vsrg, PlayKeymodeOf(difficulty))).OverallDifficulty
                : shownRatings.OdOverride)
            ?? difficulty.OverallDifficulty;

        // Whether the active play ruleset for a mode and keymode uses OD to compute hit windows.
        private bool ActiveRulesetUsesOd(GameMode mode, KeymodeKey keymode) =>
            mode == GameMode.Typing
                ? skinManager.ShowOfficialRatings.Value
                : VsrgRulesetChoice.Parse(ActiveRulesetIdFor(GameMode.Vsrg, keymode)).IsTimedOd;

        // The ruleset the header's snapshot was last made for.
        private string? shownRulesetId;

        // Making the snapshot reads the Rulesets folder, and a slider of the lane settings reports a change on every step of a
        // drag, so it is made again only when the change chose other rules.
        private void RefreshRulesetChoice()
        {
            if (!string.Equals(shownRulesetId, ActiveRulesetIdFor(ActiveSettingsMode(), ActiveSettingsKeymode()), StringComparison.OrdinalIgnoreCase))
                RefreshSongSelectRulesetSnapshot();
        }

        private void RefreshSongSelectRulesetSnapshot()
        {
            if (rulesetLibrary == null)
            {
                songSelectRulesetEntries = Array.Empty<RulesetEntry>();
                songSelectRulesetSnapshot = SongSelectRulesetSnapshot.Hidden with
                {
                    UsesOverallDifficulty = ActiveRulesetUsesOd(ActiveSettingsMode(), ActiveSettingsKeymode())
                };
                songSelectScreen?.SyncTopControls(keymodeTabs.VisibleLabels.Count, keymodeTabs.ActiveIndex, false);
                return;
            }
            GameMode mode = ActiveSettingsMode();
            KeymodeKey keymode = ActiveSettingsKeymode();
            bool isRhythmTyper = mode == GameMode.Typing;
            // The menu offers the rules a play can be judged by; every other ruleset scores finished plays on the results.
            var entries = RulesetsForMode(mode).Where(e => RulesetLibrary.JudgesPlays(e.Id)).ToList();
            songSelectRulesetEntries = entries;

            string activeId = ActiveRulesetIdFor(mode, keymode);
            shownRulesetId = activeId;
            int activeIdx = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                if (string.Equals(entries[i].Id, activeId, StringComparison.OrdinalIgnoreCase))
                {
                    activeIdx = i;
                    break;
                }
            }

            RulesetEntry? activeEntry = entries.Count > 0 ? entries[activeIdx] : null;
            double chartOd = highlighted?.Difficulty.OverallDifficulty ?? currentDifficulty?.OverallDifficulty ?? 8.0;
            if (!double.IsFinite(chartOd)) chartOd = 8.0;
            VsrgRulesetChoice rules = VsrgRulesetChoice.Parse(activeId);
            string etternaLvl = JudgeLevels.LabelOf(rules.JudgeLevel);
            bool isTimedOd = !isRhythmTyper && rules.IsTimedOd;
            int? rhythmJudgeLevel = isRhythmTyper ? skinManager.RhythmJudgeLevel.Value : rules.RhythmJudgeLevel;
            bool officialTyping = isRhythmTyper && skinManager.ShowOfficialRatings.Value;

            string pillLabel = isTimedOd
                ? Texts.Sidebar.RulesOsu(PlayLabel.OfOd(rules.OverallDifficulty ?? chartOd))
                : isRhythmTyper
                    ? Texts.Sidebar.RulesTyping(TypingRulesLabel())
                    : rhythmJudgeLevel is int laneLevel
                        ? Texts.Sidebar.RulesRhythmJudge(Texts.Common.RhythmJudgeLevel(laneLevel))
                        : Texts.Sidebar.RulesEtterna(Texts.Common.JudgeLevel(JudgeLevels.Clamp(rules.JudgeLevel)));

            bool useChartOd = isRhythmTyper
                ? !modManager.IsModActive(OdOverrideMod.Id)
                : rules.OverallDifficulty == null;
            double? officialOverrideOd = isRhythmTyper && !useChartOd ? modManager.OdValue : null;
            double effOd = isRhythmTyper
                ? OfficialRtRules.ClampOd(officialOverrideOd ?? chartOd)
                : ScoringPopoverView.EffectiveOd(useChartOd, chartOd, rules.OverallDifficulty);
            ScoringPopoverTab activeTab = ScoringPopoverView.SanitizeTab(scoringPopoverTab, isRhythmTyper);
            double playbackRate = PlaybackRate;
            CustomRulesetDefinition? barDef = ScoringPopoverView.ResolveBarDefinition(
                isRhythmTyper,
                isTimedOd,
                effOd,
                rhythmJudgeLevel,
                activeEntry?.Definition,
                isOfficialRt: isRhythmTyper && activeTab == ScoringPopoverTab.OfficialRt,
                playbackSpeed: playbackRate,
                speedScalesOd: skinManager.OfficialRtSpeedScalesOd.Value);
            var (leftCap, rightCap) = BuildScoringBarCaptions(barDef);
            var popover = new ScoringPopoverView(
                IsOpen: rulesetMenuOpen,
                ActiveTab: activeTab,
                IsRhythmTyperMode: isRhythmTyper,
                ActiveModeLabel: TextNames.Mode(keymode),
                TotalInstalledCount: rulesetLibrary.ListAll().Count,
                ActivePillLabel: pillLabel,
                ActiveEtternaLevel: etternaLvl,
                UseChartOd: useChartOd,
                ChartOd: chartOd,
                OverrideOd: isRhythmTyper
                    ? (officialOverrideOd is double oo ? (int)Math.Round(oo) : null)
                    : rules.OverallDifficulty,
                BarLeftCaption: leftCap,
                BarRightCaption: rightCap,
                ActiveRulesetForBar: barDef,
                ActiveRhythmJudgeLevel: rhythmJudgeLevel,
                RhythmJudgeUnused: officialTyping,
                SpeedScalesOd: skinManager.OfficialRtSpeedScalesOd.Value,
                PlaybackSpeed: playbackRate,
                OfficialOverrideOd: officialOverrideOd);

            var choices = new string[entries.Count];
            for (int i = 0; i < entries.Count; i++) choices[i] = OpenRT.UI.ShippedNames.NameOf(entries[i].Definition);
            songSelectRulesetSnapshot = new SongSelectRulesetSnapshot(
                pillLabel,
                choices,
                rulesetMenuOpen,
                rulesetMenuHighlight,
                popover,
                ActiveRulesetUsesOd(mode, keymode));
            songSelectScreen?.SyncTopControls(keymodeTabs.VisibleLabels.Count, keymodeTabs.ActiveIndex, true);
            SyncActiveUrBarRulesets();
        }

        private bool ToggleSongSelectRulesetMenu()
        {
            if (rulesetLibrary == null) return false;
            rulesetMenuOpen = !rulesetMenuOpen;
            if (rulesetMenuOpen)
            {
                GameMode mode = ActiveSettingsMode();
                string activeId = ActiveRulesetIdFor(mode, ActiveSettingsKeymode());
                scoringPopoverTab = mode == GameMode.Vsrg
                    ? ScoringTabOf(activeId)
                    : (skinManager.ShowOfficialRatings.Value ? ScoringPopoverTab.OfficialRt : ScoringPopoverTab.RhythmJudge);
                rulesetMenuHighlight = 0;
            }
            else
            {
                rulesetMenuHighlight = -1;
                leftScoringChoices.Clear();
            }
            RefreshSongSelectRulesetSnapshot();
            return true;
        }

        private void CloseSongSelectRulesetMenu()
        {
            if (!rulesetMenuOpen) return;
            rulesetMenuOpen = false;
            rulesetMenuHighlight = -1;
            leftScoringChoices.Clear();
            RefreshSongSelectRulesetSnapshot();
        }

        // The header menu's tab a lane choice stands in.
        private static ScoringPopoverTab ScoringTabOf(string rulesetId)
        {
            VsrgRulesetChoice rules = VsrgRulesetChoice.Parse(rulesetId);
            return rules.RhythmJudgeLevel != null ? ScoringPopoverTab.RhythmJudge
                : rules.IsTimedOd ? ScoringPopoverTab.OsuMania
                : ScoringPopoverTab.Etterna;
        }

        // Left and Right move along the levels of the tab on show, Up and Down between the tabs.
        private bool HandleSongSelectRulesetMenuKey(Key key)
        {
            if (!rulesetMenuOpen) return false;
            switch (key)
            {
                case Key.Escape or Key.Enter or Key.KeypadEnter:
                    MenuClick.Ask();
                    CloseSongSelectRulesetMenu();
                    return true;
                case Key.Left or Key.Right:
                    StepScoringLevel(key == Key.Right ? 1 : -1);
                    return true;
                case Key.Up or Key.Down:
                    StepScoringTab(key == Key.Down ? 1 : -1);
                    return true;
                default:
                    return key is Key.Space or Key.Tab;
            }
        }

        private void StepScoringTab(int direction)
        {
            if (ActiveSettingsMode() == GameMode.Typing)
            {
                var nextTyping = direction > 0 ? ScoringPopoverTab.OfficialRt : ScoringPopoverTab.RhythmJudge;
                if (nextTyping != scoringPopoverTab) SelectScoringPopoverTab(nextTyping);
                return;
            }
            var next = (ScoringPopoverTab)Math.Clamp((int)scoringPopoverTab + direction, (int)ScoringPopoverTab.RhythmJudge, (int)ScoringPopoverTab.OsuMania);
            if (next != scoringPopoverTab) SelectScoringPopoverTab(next);
        }

        private void StepScoringLevel(int direction)
        {
            GameMode mode = ActiveSettingsMode();
            VsrgRulesetChoice rules = VsrgRulesetChoice.Parse(ActiveRulesetIdFor(mode, ActiveSettingsKeymode()));
            switch (ScoringPopoverView.SanitizeTab(scoringPopoverTab, mode == GameMode.Typing))
            {
                case ScoringPopoverTab.RhythmJudge:
                    int level = mode == GameMode.Typing ? skinManager.RhythmJudgeLevel.Value : rules.RhythmJudgeLevel ?? RhythmJudgeRules.DefaultLevel;
                    SelectScoringRhythmJudgeLevel(level + direction - RhythmJudgeRules.MinLevel);
                    break;
                case ScoringPopoverTab.OfficialRt:
                    int currentOfficial = modManager.IsModActive(OdOverrideMod.Id) ? (int)Math.Round(modManager.OdValue) : -1;
                    int nextOfficial = Math.Clamp(currentOfficial + direction, -1, 10);
                    if (nextOfficial < 0) SelectScoringOfficialAutoOd();
                    else SelectScoringOfficialOd(nextOfficial);
                    break;
                case ScoringPopoverTab.Etterna:
                    SelectScoringEtternaLevel(rules.JudgeLevel + direction - JudgeLevels.Min);
                    break;
                default:
                    // The chart's own OD stands before OD 0.
                    int od = Math.Clamp((rules.OverallDifficulty ?? -1) + direction, -1, VsrgRulesetChoice.MaxOd);
                    if (od < 0) SelectScoringOsuAutoOd();
                    else SelectScoringOsuOd(od);
                    break;
            }
        }

        private void SelectScoringPopoverTab(ScoringPopoverTab tab)
        {
            GameMode mode = ActiveSettingsMode();
            bool isRt = mode == GameMode.Typing;
            scoringPopoverTab = ScoringPopoverView.SanitizeTab(tab, isRt);
            if (isRt)
            {
                bool wantOfficial = scoringPopoverTab == ScoringPopoverTab.OfficialRt;
                skinManager.ShowOfficialRatings.Value = wantOfficial;
                modManager.OfficialMode = wantOfficial;
                RefreshSongSelectRulesetSnapshot();
                return;
            }
            // What a tab chooses when nothing of it has been left behind.
            string? first = scoringPopoverTab switch
            {
                ScoringPopoverTab.RhythmJudge => RulesetLibrary.IdVsrgRhythmJudge,
                ScoringPopoverTab.Etterna => RulesetLibrary.IdVsrgContinuousJ4,
                ScoringPopoverTab.OsuMania => RulesetLibrary.IdVsrgTimedChartOd,
                _ => null
            };
            KeymodeKey keymode = ActiveSettingsKeymode();
            if (mode == GameMode.Vsrg && first != null && ScoringTabOf(ActiveRulesetIdFor(mode, keymode)) != scoringPopoverTab)
                ApplySelectedRulesetId(mode, leftScoringChoices.GetValueOrDefault((keymode, scoringPopoverTab)) ?? first);
            RefreshSongSelectRulesetSnapshot();
        }

        private void SelectScoringRhythmJudgeLevel(int levelIndex)
        {
            int level = Math.Clamp(RhythmJudgeRules.MinLevel + levelIndex, RhythmJudgeRules.MinLevel, RhythmJudgeRules.MaxLevel);
            GameMode mode = ActiveSettingsMode();
            if (mode == GameMode.Typing)
            {
                skinManager.ShowOfficialRatings.Value = false;
                modManager.OfficialMode = false;
                scoringPopoverTab = ScoringPopoverTab.RhythmJudge;
                skinManager.RhythmJudgeLevel.Value = level;
                ApplySelectedRulesetId(mode, RulesetLibrary.IdTypingRhythmJudge);
                return;
            }
            ApplySelectedRulesetId(mode, VsrgRulesetChoice.IdOfRhythmJudge(level));
        }

        private void SelectScoringOfficialAutoOd()
        {
            if (ActiveSettingsMode() != GameMode.Typing) return;
            skinManager.ShowOfficialRatings.Value = true;
            modManager.OfficialMode = true;
            scoringPopoverTab = ScoringPopoverTab.OfficialRt;
            modManager.SetOdEnabled(false);
            RefreshSongSelectRulesetSnapshot();
        }

        private void SelectScoringOfficialOd(int od)
        {
            if (ActiveSettingsMode() != GameMode.Typing) return;
            skinManager.ShowOfficialRatings.Value = true;
            modManager.OfficialMode = true;
            scoringPopoverTab = ScoringPopoverTab.OfficialRt;
            modManager.SetOd(Math.Clamp(od, 0, 10));
            modManager.SetOdEnabled(true);
            RefreshSongSelectRulesetSnapshot();
        }

        private void ToggleScoringOfficialSpeedScalesOd()
        {
            if (ActiveSettingsMode() != GameMode.Typing) return;
            skinManager.OfficialRtSpeedScalesOd.Value = !skinManager.OfficialRtSpeedScalesOd.Value;
            RefreshSongSelectRulesetSnapshot();
        }

        private void SelectScoringEtternaLevel(int levelIndex)
        {
            int judge = Math.Clamp(Gameplay.Scoring.JudgeLevels.Min + levelIndex, Gameplay.Scoring.JudgeLevels.Min, Gameplay.Scoring.JudgeLevels.Max);
            GameMode mode = ActiveSettingsMode();
            // The typing mode has Rhythm Judge in place of judge levels.
            if (mode == GameMode.Typing) return;
            ApplySelectedRulesetId(mode, VsrgRulesetChoice.IdOfJudge(judge));
        }

        private void SelectScoringOsuAutoOd()
        {
            if (ActiveSettingsMode() == GameMode.Typing) return;
            ApplySelectedRulesetId(GameMode.Vsrg, RulesetLibrary.IdVsrgTimedChartOd);
        }

        private void SelectScoringOsuOd(int od)
        {
            if (ActiveSettingsMode() == GameMode.Typing) return;
            ApplySelectedRulesetId(GameMode.Vsrg, VsrgRulesetChoice.IdOfOd(od));
        }

        // A ruleset of the player's own with strictness levels scores a finished play at its first.
        private static IReadOnlyList<RulesetEntry> ResolveRulesetsAtFirstLevel(IReadOnlyList<RulesetEntry> entries)
        {
            if (entries.Count == 0) return entries;
            var resolved = new RulesetEntry[entries.Count];
            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                string? level = !entry.IsBuiltIn && entry.Definition.Levels is { Count: > 0 } levels ? levels[0].Label : null;
                if (string.IsNullOrWhiteSpace(level))
                {
                    resolved[i] = entry;
                    continue;
                }
                var leveled = entry.Definition.ApplyLevel(level);
                leveled.Name = ScoringPopoverView.FormatResultsRescoreLabel(entry.Definition, level);
                resolved[i] = entry with { Definition = leveled };
            }
            return resolved;
        }

        // The Rhythm Judge level the next play in a mode is judged by: none under Etterna or osu!mania rules in the lane modes, and
        // none under the typing mode's official rating, which keeps the chart's own windows.
        private int? RhythmJudgeLevelFor(GameMode mode, KeymodeKey keymode) =>
            mode == GameMode.Vsrg
                ? VsrgRulesetChoice.Parse(ActiveRulesetIdFor(mode, keymode)).RhythmJudgeLevel
                : skinManager.ShowOfficialRatings.Value ? null : skinManager.RhythmJudgeLevel.Value;

        // What the header calls the rules of the next typing play.
        private string TypingRulesLabel()
        {
            if (!skinManager.ShowOfficialRatings.Value)
                return Texts.Common.RhythmJudgeLevel(skinManager.RhythmJudgeLevel.Value);
            return modManager.OdOverride is double od ? PlayLabel.OfOd(od) : PlayLabel.Official;
        }

        // The built-in rules a lane play is judged by, for its timing bar. Null draws the windows the play is judged with,
        // which under Rhythm Judge are its level's.
        private CustomRulesetDefinition? ResolveLiveUrBarRuleset(KeymodeKey keymode, double chartOd)
        {
            double safeChartOd = double.IsFinite(chartOd) ? chartOd : 8.0;
            VsrgRulesetChoice rules = VsrgRulesetChoice.Parse(ActiveRulesetIdFor(GameMode.Vsrg, keymode));
            if (rules.RhythmJudgeLevel != null) return null;
            return rules.IsTimedOd
                ? CustomRulesetPresets.VsrgTimedOd(rules.OverallDifficulty ?? safeChartOd)
                : CustomRulesetPresets.VsrgContinuous(rules.JudgeLevel);
        }

        private static CustomRulesetDefinition? ResolveReplayUrBarRuleset(
            GameMode mode, ulong replayRulesetId, int? judgeLevel, double effectiveOd)
        {
            if (replayRulesetId is OrtrReplay.RulesetRhythmJudgeTyping or OrtrReplay.RulesetRhythmJudgeLanes) return null;
            if (mode == GameMode.Vsrg)
            {
                return replayRulesetId == OrtrReplay.RulesetVsrgTimedOd
                    ? CustomRulesetPresets.VsrgTimedOd(double.IsFinite(effectiveOd) ? effectiveOd : 8.0)
                    : CustomRulesetPresets.VsrgContinuous(judgeLevel ?? JudgeLevels.Standard);
            }
            return judgeLevel.HasValue ? CustomRulesetPresets.TypingStandard(judgeLevel.Value) : null;
        }

        private void SyncActiveUrBarRulesets()
        {
            // A play on screen keeps the timing bar of the rules it was started with, whatever is chosen meanwhile.
            if (currentScreen == ScreenState.Gameplay) return;
            double chartOd = highlighted?.Difficulty.OverallDifficulty ?? currentDifficulty?.OverallDifficulty ?? 8.0;

            if (vsrgGameMode != null)
            {
                KeymodeKey vsrgKeymode = ActiveSettingsKeymode();
                if (vsrgKeymode.Mode != GameMode.Vsrg || !vsrgKeymode.IsValid) vsrgKeymode = KeymodeKey.Vsrg(4);
                vsrgGameMode.VsrgPlayfield.URBar.SetActiveRuleset(ResolveLiveUrBarRuleset(vsrgKeymode, chartOd));
            }
            playfield?.URBar.SetActiveRuleset(null);
        }

        private static (string? Left, string? Right) BuildScoringBarCaptions(CustomRulesetDefinition? def)
        {
            if (def?.Judgements == null || def.Judgements.Count == 0) return (null, null);
            CustomJudgementTier? first = null;
            CustomJudgementTier? last = null;
            for (int i = 0; i < def.Judgements.Count; i++)
            {
                if (def.Judgements[i].TimingWindow is TimingWindowBounds)
                {
                    first ??= def.Judgements[i];
                    last = def.Judgements[i];
                }
            }
            if (first?.TimingWindow is not TimingWindowBounds fw || last?.TimingWindow is not TimingWindowBounds lw)
                return (null, null);
            string left = Texts.Sidebar.JudgementWindow(OpenRT.UI.ShippedNames.TierOf(def, first.Name), Math.Abs(fw.LateMs).ToString("0.#", CultureInfo.InvariantCulture));
            string right = Texts.Sidebar.JudgementWindow(OpenRT.UI.ShippedNames.TierOf(def, last.Name), Math.Abs(lw.LateMs).ToString("0.#", CultureInfo.InvariantCulture));
            return (left, right);
        }

        private bool MoveSongSelectTopControl(int direction, ModifierKeys modifiers = ModifierKeys.None)
        {
            if (songSelectScreen.FocusedStop == SongSelectFocus.Tabs)
                return CycleKeymodeTab(direction);
            if (songSelectScreen.FocusedStop == SongSelectFocus.Speed)
            {
                int steps = modifiers.HasFlag(ModifierKeys.Shift) ? PlaybackSpeed.ShiftStepCount : 1;
                StepSongSelectSpeed((direction >= 0 ? 1 : -1) * steps);
                return true;
            }
            if (songSelectScreen.FocusedStop == SongSelectFocus.Ruleset && songSelectRulesetEntries.Count > 1)
            {
                // Steps on from the row that stands for the choice: R7's for every Rhythm Judge level, and OD 8's for some osu!mania
                // choices.
                string activeId = VsrgRulesetChoice.RowIdOf(ActiveRulesetIdFor(ActiveSettingsMode(), ActiveSettingsKeymode()));
                int idx = 0;
                for (int i = 0; i < songSelectRulesetEntries.Count; i++)
                {
                    if (string.Equals(songSelectRulesetEntries[i].Id, activeId, StringComparison.OrdinalIgnoreCase))
                    {
                        idx = i;
                        break;
                    }
                }
                int next = (idx + (direction >= 0 ? 1 : -1) + songSelectRulesetEntries.Count) % songSelectRulesetEntries.Count;
                StepToRuleset(songSelectRulesetEntries[next]);
                return true;
            }
            return false;
        }

        private void SelectSongSelectRulesetChoice(int index)
        {
            var entries = songSelectRulesetEntries;
            CloseSongSelectRulesetMenu();
            if (index >= 0 && index < entries.Count)
                ApplySelectedRuleset(entries[index]);
        }

        private void ApplySelectedRuleset(RulesetEntry entry) => ApplySelectedRulesetId(ActiveSettingsMode(), entry.Id);

        // A step into another tab brings back the level left there when it stands at this row, as every Rhythm Judge level does at
        // R7's. Every other row is taken as it is, so that a round passes all of them.
        private void StepToRuleset(RulesetEntry entry)
        {
            GameMode mode = ActiveSettingsMode();
            KeymodeKey keymode = ActiveSettingsKeymode();
            ScoringPopoverTab tab = ScoringTabOf(entry.Id);
            if (mode == GameMode.Vsrg && ScoringTabOf(ActiveRulesetIdFor(mode, keymode)) != tab
                && leftScoringChoices.TryGetValue((keymode, tab), out string? left)
                && string.Equals(VsrgRulesetChoice.RowIdOf(left), entry.Id, StringComparison.OrdinalIgnoreCase))
            {
                ApplySelectedRulesetId(mode, left);
                return;
            }
            ApplySelectedRuleset(entry);
        }

        private void ApplySelectedRulesetId(GameMode mode, string rulesetId)
        {
            KeymodeKey keymode = ActiveSettingsKeymode();
            if (mode == GameMode.Vsrg)
            {
                string previous = ActiveRulesetIdFor(mode, keymode);
                leftScoringChoices[(keymode, ScoringTabOf(previous))] = previous;
                if (keymode.Mode == GameMode.Vsrg && keymode.IsValid
                    && !string.IsNullOrWhiteSpace(vsrgSettings.GetProfile(keymode)?.ActiveRulesetId))
                {
                    vsrgSettings.SetProfileActiveRulesetId(keymode, rulesetId);
                }
                else
                {
                    vsrgSettings.ActiveRulesetId.Value = rulesetId;
                }
            }
            else
            {
                vsrgSettings.TypingActiveRulesetId.Value = rulesetId;
            }
            RefreshSongSelectRulesetSnapshot();
        }

        /// <summary>Opens <paramref name="folder"/> in the system's file manager, creating it first.</summary>
        private static void OpenFolder(string folder)
        {
            try
            {
                Directory.CreateDirectory(folder);
                using var fileManager = Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                Console.WriteLine($"[WARN] ERR_OPEN_FOLDER_FAILED: {folder}: {ex.Message}");
            }
        }

        internal static bool ScoreCacheMatchesChart(
            string cachedChartHash,
            string cachedSourceFileSha256,
            string cachedSourceChart,
            BeatmapDifficulty diff)
        {
            string diffHash = diff.ChartHash ?? "";
            string diffSourceSha = diff.SourceFileSha256 ?? "";
            string diffSourceChart = diff.SourceChart ?? "";
            if (string.IsNullOrEmpty(diffHash) && string.IsNullOrEmpty(diffSourceSha))
                return false;
            return string.Equals(cachedChartHash, diffHash, StringComparison.OrdinalIgnoreCase)
                && string.Equals(cachedSourceFileSha256, diffSourceSha, StringComparison.OrdinalIgnoreCase)
                && string.Equals(cachedSourceChart, diffSourceChart, StringComparison.Ordinal);
        }

        private void WireSongSelectScoreEvents()
        {
            if (songSelectScreen == null) return;
            songSelectScreen.OnScoreModeChanged += r7 => isR7Scores = r7;
            songSelectScreen.OnScoreSpeedScopeChanged += allSpeeds =>
            {
                allSpeedsScores = allSpeeds;
                MenuClick.Ask();
            };
            songSelectScreen.OnScoreSelected += OpenSelectedScoreCard;
        }

        private void OpenSelectedScoreCard(int index)
        {
            var cached = cachedSongSelectScores;
            var shown = highlighted;
            var set = shown?.Set ?? currentBeatmapSet;
            var diff = shown?.Difficulty ?? currentDifficulty;
            if (cached == null || set == null || diff == null || index < 0 || index >= cached.Records.Count)
                return;
            if (!ScoreCacheMatchesChart(cached.Key.ChartHash, cached.Key.SourceFileSha256, cached.Key.SourceChart, diff))
                return;
            if (cached.Key.Layout != diff.Keymode || cached.Key.IsR7 != isR7Scores)
                return;
            bool allSpeeds = allSpeedsScores;
            int ratePermille = PlaybackSpeed.NormalizePermille(playbackRatePermille);
            if (cached.Key.AllSpeeds != allSpeeds || (!allSpeeds && cached.Key.RatePermille != ratePermille))
                return;

            MenuClick.Ask();
            ShowPastPlay(cached.Records[index], set, diff);
        }

        private void ShowPastPlay(PlayRecord record, BeatmapSet set, BeatmapDifficulty diff, bool isSyntheticChart = false)
        {
            if (isSyntheticChart)
            {
                if (!viewingSyntheticChart && currentBeatmapSet != null && currentDifficulty != null)
                    replayOriginChart = (currentBeatmapSet, currentDifficulty);
                viewingSyntheticChart = true;
            }
            else
            {
                viewingSyntheticChart = false;
                replayOriginChart = null;
            }
            activeReplayIsEarlierReading = false;

            if (!PlaysSong(set, diff) && previewWanted != null)
            {
                SwitchBeatmap(set, diff, startImmediately: false);
            }
            else
            {
                currentBeatmapSet = set;
                currentDifficulty = diff;
                wallpaperPath = diff.BackgroundFilePath ?? set.BackgroundFilePath;
            }

            bool hasPath = !string.IsNullOrWhiteSpace(record.ReplayPath);
            bool isEarlierReading = !isSyntheticChart && record.IsEarlierReadingOf(diff.ChartHash);
            string primaryAction = isSyntheticChart ? PlayResult.DoneAction : PlayResult.PlayAction;
            int gen = Interlocked.Increment(ref resultsGeneration);
            resultsRescoreSession.Clear();
            resultsRulesetPickerOpen = false;
            playResult = BuildPastPlayResult(
                record,
                isR7Scores,
                hasPath,
                DateTimeOffset.UtcNow,
                skinManager.PlayerProfileId.Value,
                ActiveRecordedPlayerName(),
                avatarStore,
                skinManager.PlayerAvatar.Value,
                isEarlierReading,
                primaryAction);
            resultsChart = null;
            resultsButtons = null;
            // Skip the gameplay-playfield fade-out phase when entering Results directly from Song Select.
            Volatile.Write(ref resultsShownMs, NowMs() - ResultsFadeOutMs);
            resultsControls.Reset();
            DisposeActiveStoryboard();
            currentScreen = ScreenState.Results;

            if (hasPath)
                Task.Run(() => HydratePastPlayTiming(gen, record, set, diff));
        }

        private void HydratePastPlayTiming(int generation, PlayRecord record, BeatmapSet set, BeatmapDifficulty diff)
        {
            if (Volatile.Read(ref resultsGeneration) != generation) return;
            try
            {
                string replaysRoot = Path.GetFullPath(ChartLibrary.ReplaysDirectory(dataRoot));
                string replaysPrefix = Path.EndsInDirectorySeparator(replaysRoot)
                    ? replaysRoot
                    : replaysRoot + Path.DirectorySeparatorChar;
                var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                string fullPath = ReplayPath.ResolveFullPath(dataRoot, record.ReplayPath);
                if (!fullPath.StartsWith(replaysPrefix, comparison)
                    || !fullPath.EndsWith(OrtrPackage.Extension, StringComparison.OrdinalIgnoreCase)
                    || !File.Exists(fullPath))
                {
                    TryUpdatePlayResult(generation, cur => cur with
                    {
                        TimingStatusWords = new TextBuilt<string>(Texts.Results.ErrorGraphMissing),
                        CanExport = false,
                        CanWatchReplay = false
                    });
                    return;
                }
                string realReplaysRoot = ResolveReplayRealPath(replaysRoot);
                string realReplaysPrefix = Path.EndsInDirectorySeparator(realReplaysRoot)
                    ? realReplaysRoot
                    : realReplaysRoot + Path.DirectorySeparatorChar;
                string realFullPath = ResolveReplayRealPath(fullPath);
                if (!realFullPath.StartsWith(realReplaysPrefix, comparison)
                    || !realFullPath.EndsWith(OrtrPackage.Extension, StringComparison.OrdinalIgnoreCase))
                {
                    TryUpdatePlayResult(generation, cur => cur with
                    {
                        TimingStatusWords = new TextBuilt<string>(Texts.Results.ErrorGraphMissing),
                        CanExport = false,
                        CanWatchReplay = false
                    });
                    return;
                }

                var readResult = OrtrPackage.Read(fullPath);
                if (Volatile.Read(ref resultsGeneration) != generation) return;
                BeatmapDifficulty? evalDiff = diff.IsLoaded ? diff : RtmParser.ReadDetached(diff);
                // The file can hold other notes by now, and a play is judged on none but its own: try kept notes for the
                // exact identity the play was made on, and otherwise keep its stored results untouched.
                string playedOn = readResult.Replay.ChartHashHex ?? record.ChartHash;
                if (playedOn.Length > 0 && !string.Equals(evalDiff?.ChartHash, playedOn, StringComparison.OrdinalIgnoreCase))
                {
                    long? keptFirstTicks = readResult.Replay.FirstTicks ?? record.FirstTicks;
                    evalDiff = keptFirstTicks is long ft
                        ? playStore.ChartNotes.LoadDifficulty(
                            playedOn,
                            firstTicks: ft,
                            overallDifficulty: OrtrPackage.OdPlayed(readResult.Replay, record.OverallDifficulty),
                            name: record.ChartName ?? diff.Name,
                            parentSet: set)
                        : null;
                }
                var info = new FileInfo(fullPath);
                var eval = PlayEvaluator.EvaluateDetailed(
                    readResult.Replay,
                    record.ReplayPath,
                    readResult.ReplaySha256,
                    info.Length,
                    info.LastWriteTimeUtc.Ticks,
                    set,
                    evalDiff,
                    odOverride: record.OdOverride);

                double rate = PlaybackSpeed.ToRate(eval.Record.RatePermille);
                long[]? wt = readResult.Replay.WindowsTicks;
                var (hydratedActiveRuleset, hydratedAvailableRulesets) = evalDiff != null
                    ? ConfigureResultsRescore(
                        generation,
                        readResult.Replay.MovedTo(evalDiff.ChartHash, evalDiff.FirstTicks),
                        evalDiff,
                        ResolvePlayedRulesetId(readResult.Replay, evalDiff, eval.Record.JudgeLevel),
                        ResolvePlayedRulesetLabel(readResult.Replay, evalDiff, eval.Record.JudgeLevel))
                    : (null, null);
                bool hydratedOfficialRt = !record.HasOnlyR7
                    && readResult.Replay.Ruleset == OrtrReplay.RulesetOpenRt
                    && wt is { Length: 6 }
                    && OfficialRtRules.IsOfficialRtWindows(new TickJudgeWindows(wt[0], wt[1], wt[2], wt[3], wt[4], wt[5]));
                TryUpdatePlayResult(generation, cur => cur with
                {
                    HitErrors = eval.HitErrorsMs,
                    TimingRangeMs = wt is { Length: 6 } ? Math.Round(InputTiming.TicksToMilliseconds(wt[4]) / rate) : cur.TimingRangeMs,
                    MarvelousWindowMs = wt is { Length: 6 } ? InputTiming.TicksToMilliseconds(wt[0]) / rate : cur.MarvelousWindowMs,
                    PerfectWindowMs = wt is { Length: 6 } ? InputTiming.TicksToMilliseconds(wt[1]) / rate : cur.PerfectWindowMs,
                    GreatWindowMs = wt is { Length: 6 } ? InputTiming.TicksToMilliseconds(wt[2]) / rate : cur.GreatWindowMs,
                    GoodWindowMs = wt is { Length: 6 } ? InputTiming.TicksToMilliseconds(wt[3]) / rate : cur.GoodWindowMs,
                    AlternateR7 = BuildAlternateR7(eval.Record) ?? cur.AlternateR7,
                    CanExport = true,
                    CanWatchReplay = evalDiff != null && IsReplayWatchable(readResult.Replay),
                    TimingStatusWords = eval.Rejudged ? null : new TextBuilt<string>(Texts.Results.ErrorGraphMissing),
                    ActiveRulesetWords = hydratedActiveRuleset ?? cur.ActiveRulesetWords,
                    AvailableRulesetNames = hydratedAvailableRulesets ?? cur.AvailableRulesetNames,
                    IsOfficialRt = wt is { Length: 6 } ? hydratedOfficialRt : cur.IsOfficialRt,
                    Marvelous = wt is { Length: 6 }
                        ? (hydratedOfficialRt ? null : (record.HasOnlyR7 ? cur.Marvelous : eval.Record.Marvelous))
                        : cur.Marvelous,
                    RulesetPicker = resultsRescoreSession.BuildPickerView(resultsRulesetPickerOpen)
                });
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                Console.WriteLine($"[WARN] ERR_REPLAY_TIMING_UNAVAILABLE: {record.ReplayPath}: {ex.Message}");
                TryUpdatePlayResult(generation, cur => cur with
                {
                    TimingStatusWords = new TextBuilt<string>(Texts.Results.ErrorGraphMissing),
                    CanExport = false,
                    CanWatchReplay = false
                });
            }
        }

        /// <summary>What song select shows this frame (draw thread; reads values the update thread replaces whole).</summary>
        private SongSelectInput SongSelectInputNow()
        {
            // Read before the rows: a search's rows are swapped in before it counts as answered.
            bool searchDue = searchMatches < 0;
            var items = chartList.Items;
            int selected = chartList.SelectedIndex;
            var shown = highlighted;
            // The details follow the highlighted row at once; the current chart (music, notes) catches up after the selection
            // delay, so it is only the fallback before anything has been selected.
            BeatmapSet? set = shown?.Set ?? currentBeatmapSet;
            BeatmapDifficulty? diff = shown?.Difficulty ?? currentDifficulty;
            // The chart list's items and index are read one after the other; a list swapped in between must not mark the wrong row.
            if (selected < 0 || selected >= items.Count || !ReferenceEquals(items[selected].Difficulty, diff))
                selected = diff == null ? -1 : FindIndex(items, diff);

            var library = loadedBeatmaps;
            bool loading = libraryLoading || !libraryApplied;
            var state = library.Count == 0 ? (loading ? LibraryState.Loading : LibraryState.Empty) : LibraryState.Loaded;

            var mods = modLabels;

            var tabSnap = keymodeTabSnapshot;
            var rulesetSnap = songSelectRulesetSnapshot;
            KeymodeKey? activeKm = tabSnap.ActiveKeymode;
            if (activeKm is KeymodeKey requiredKm && diff != null && !tabSnap.Layouts.Shows(requiredKm, diff))
            {
                set = null;
                diff = null;
                selected = -1;
            }
            // The tab shown holds the count; a drawn frame passes over no chart.
            int difficulties = tabSnap.ModeTabs is { } modeTabs && tabSnap.ActiveIndex < modeTabs.Count
                ? modeTabs[tabSnap.ActiveIndex].ChartCount
                : library.Sum(s => s.Difficulties.Count);
            // And how many of them its layout lists, which the counts beside the search box are of.
            int listed = tabSnap.ModeTabs is { } shownTabs && tabSnap.ActiveIndex < shownTabs.Count
                ? shownTabs[tabSnap.ActiveIndex].ListedCount
                : difficulties;
            // A mode whose first songs are still to be read is loading, not empty.
            if (difficulties == 0 && !loading)
                state = LibraryState.Empty;
            else if (difficulties == 0 && !libraryApplied)
                state = LibraryState.Loading;
            (string, string, float)? status = state == LibraryState.Loading ? ReadingStatus() : null;
            string query = searchQuery;
            var hints = new List<(string, string)>
            {
                ("Enter", Texts.Common.PlaySong()), ("-/+", Texts.Sidebar.ChangeSpeed()), ("F1", Texts.Common.OpenModifiers()),
                ("F3", Texts.Sidebar.ChangeOrder()), ("F5", Texts.Sidebar.ReloadLibrary()), ("Ctrl+O", Texts.Sidebar.OpenSettings())
            };
            if (tabSnap.VisibleTabs.Count > 1) hints.Add(("Ctrl+Tab", Texts.Sidebar.SwitchMode()));
            if (query.Length > 0) hints.Add(("Esc", Texts.Common.EraseSearch()));
            // The matches counted are the rows listed, so the number stands until the next search has run. With no rows while
            // one is due, how many it finds is not known yet.
            string count = query.Length > 0 && (items.Count > 0 || !searchDue)
                ? Texts.SongSelect.SearchCount(items.Count, listed)
                : (state == LibraryState.Loaded ? ReadingLine() : null) ?? Texts.SongSelect.LibraryCount(listed);

            var (scores, scoreState, scoreStatusText, r7Scores, allSpeeds, scoreChartKey, scoresStale) = ResolveSongSelectScores(state, diff);
            // A layout or RhythmTyper keymode filter that lists none of its mode's charts says where they are.
            string emptyHelp = difficulties > 0 && listed == 0
                ? (activeKm is { Mode: GameMode.Typing } ? Texts.SongSelect.TypingVariationEmptyHelp() : Texts.SongSelect.LayoutEmptyHelp())
                : SongSelectKeymodeTabs.EmptyLibraryMessage(activeKm);
            // A short wait for a tab's rows stays silent; a long one says that they are being read.
            var awaited = awaitedRows;
            string? listMessage = awaited != null && ReferenceEquals(items, awaited.Items)
                ? (NowMs() - awaited.SinceMs < QuietScanMs ? null : Texts.SongSelect.LibraryLoading())
                : query.Length > 0 ? Texts.SongSelect.SearchEmpty()
                : items.Count == 0 && state == LibraryState.Loaded ? emptyHelp
                : null;
            var userPill = CurrentUserPill(activeKm);
            return new SongSelectInput(
                items, selected, set != null && diff != null ? (set, diff) : null, state, status, mods,
                query, Texts.SongSelect.SearchBox(listed), SortName(searchSort),
                emptyHelp,
                SongSelectKeymodeTabs.EmptyLibraryActions(activeKm),
                listMessage, hints, count, chartList.KeptView,
                PlayerNow(items, set),
                Scores: scores, ScoreState: scoreState, ScoreStatusText: scoreStatusText, IsR7Scores: r7Scores, ScoreChartKey: scoreChartKey,
                Tabs: tabSnap.VisibleTabs, ActiveTabIndex: tabSnap.ActiveIndex,
                ActiveRulesetLabel: rulesetSnap.ActiveLabel, RulesetChoices: rulesetSnap.Choices,
                RulesetMenuOpen: rulesetSnap.MenuOpen, RulesetMenuHighlight: rulesetSnap.Highlight,
                ActiveKeymode: activeKm, ShowPersistentHeader: true, UserPill: userPill,
                ScoringPopover: rulesetSnap.Popover, EmptyHeading: SongSelectKeymodeTabs.EmptyLibraryHeading(activeKm),
                ModeTabs: tabSnap.ModeTabs, RailStyle: skinManager.MenuRail.Value, RailActive: ActiveRailEntry(),
                BackdropDim: skinManager.SongSelectDim.Value, Layouts: tabSnap.Layouts,
                PlaybackRatePermille: playbackRatePermille, AllSpeedsScores: allSpeeds,
                LocalOffsetMs: HasAdjustableChartIdentity(diff) ? GetLocalBeatmapOffsetMs(diff) : null,
                ShowOverallDifficulty: rulesetSnap.UsesOverallDifficulty,
                ScoresStale: scoresStale);
        }

        // The name of the order the list is in, as the search box shows it.
        private static string SortName(SortMode sort) => sort switch
        {
            SortMode.Artist => Texts.Common.SongArtist(),
            SortMode.Mapper => Texts.SongSelect.OrderMaker(),
            SortMode.Bpm => Texts.SongSelect.OrderTempo(),
            SortMode.Length => Texts.Common.SongLength(),
            SortMode.Rating => Texts.SongSelect.OrderDifficulty(),
            SortMode.DateAdded => Texts.SongSelect.OrderNewest(),
            _ => Texts.Common.SongTitle()
        };

        private (IReadOnlyList<ScoreRow> Scores, ScoreListState State, string? StatusText, bool IsR7, bool AllSpeeds, string? ChartKey, bool ScoresStale) ResolveSongSelectScores(
            LibraryState state, BeatmapDifficulty? diff) =>
            ResolveSongSelectScoresAt(state, diff, NowMs());

        private (IReadOnlyList<ScoreRow> Scores, ScoreListState State, string? StatusText, bool IsR7, bool AllSpeeds, string? ChartKey, bool ScoresStale) ResolveSongSelectScoresAt(
            LibraryState state, BeatmapDifficulty? diff, double nowMs)
        {
            bool r7 = isR7Scores;
            bool allSpeeds = allSpeedsScores;
            int ratePermille = PlaybackSpeed.NormalizePermille(playbackRatePermille);
            string? chartKey = diff == null
                ? null
                : (!string.IsNullOrEmpty(diff.ChartHash) ? $"{RuntimeHelpers.GetHashCode(diff):X8}:{diff.ChartHash}" : $"{RuntimeHelpers.GetHashCode(diff):X8}");
            if (state == LibraryState.Loading)
                return (Array.Empty<ScoreRow>(), ScoreListState.Loading, null, r7, allSpeeds, chartKey, false);
            if (state == LibraryState.Empty || diff == null)
                return (Array.Empty<ScoreRow>(), ScoreListState.Empty, null, r7, allSpeeds, chartKey, false);

            string chartHash = diff.ChartHash ?? "";
            string sourceFileSha256 = diff.SourceFileSha256 ?? "";
            string sourceChart = diff.SourceChart ?? "";
            if (string.IsNullOrEmpty(chartHash) && string.IsNullOrEmpty(sourceFileSha256))
            {
                return (Array.Empty<ScoreRow>(), ScoreListState.Empty, diff.HasNoIdentity ? Texts.SongSelect.PlaysUnsavable() : null, r7, allSpeeds, chartKey, false);
            }

            int saveGen = Volatile.Read(ref playSaveGeneration);
            int convGen = ortmConversionWorker?.Converted ?? 0;
            int avatarGen = Volatile.Read(ref avatarGeneration);
            var repairRep = replayRepairScanner?.LastReport;
            var key = new ScoreQueryKey(
                chartHash,
                sourceFileSha256,
                sourceChart,
                diff.Keymode,
                r7,
                allSpeeds,
                allSpeeds ? 0 : ratePermille,
                saveGen,
                convGen,
                avatarGen,
                repairRep);

            var cached = cachedSongSelectScores;
            if (cached != null && cached.Key == key)
            {
                CancelPendingSongSelectScoreRead();
                return (cached.Rows, cached.State, cached.StatusText, r7, allSpeeds, chartKey, false);
            }

            if (playStore == null)
                return (Array.Empty<ScoreRow>(), ScoreListState.Empty, diff.HasNoIdentity ? Texts.SongSelect.PlaysUnsavable() : null, r7, allSpeeds, chartKey, false);

            double pendingElapsedMs = EnsureSongSelectScoresLoading(key, diff.HasNoIdentity, nowMs);
            UiBusy.Report(BusySource.Scores);
            if (cached != null
                && pendingElapsedMs < ScoreLoadGraceMs
                && cached.State is ScoreListState.Ready or ScoreListState.Empty)
            {
                return (cached.Rows, cached.State, cached.StatusText, r7, allSpeeds, chartKey, true);
            }

            return (Array.Empty<ScoreRow>(), ScoreListState.Loading, null, r7, allSpeeds, chartKey, false);
        }

        private void CancelPendingSongSelectScoreRead()
        {
            if (pendingScoreQueryKey == null) return;
            lock (scoreReadsLock)
            {
                if (pendingScoreQueryKey == null) return;
                pendingScoreQueryKey = null;
                Interlocked.Increment(ref scoreReadGeneration);
            }
        }

        private double EnsureSongSelectScoresLoading(ScoreQueryKey key, bool hasNoIdentity, double nowMs)
        {
            var store = playStore;
            if (store == null) return 0.0;
            string currentProfileId = skinManager.PlayerProfileId.Value;
            string currentPlayer = ActiveRecordedPlayerName();
            string selectedAvatar = skinManager.PlayerAvatar.Value;
            var avatars = avatarStore;
            lock (scoreReadsLock)
            {
                if (scoreReadsEnded) return 0.0;
                if (pendingScoreQueryKey == key)
                    return Math.Max(0.0, nowMs - pendingScoreQuerySinceMs);
                pendingScoreQueryKey = key;
                pendingScoreQuerySinceMs = nowMs;
                int gen = Interlocked.Increment(ref scoreReadGeneration);
                scoreReads.RemoveAll(t => t.IsCompleted);
                scoreReads.Add(Task.Run(() =>
                    LoadSongSelectScoresWorker(store, key, hasNoIdentity, currentProfileId, currentPlayer, selectedAvatar, avatars, gen)));
                return 0.0;
            }
        }

        private void LoadSongSelectScoresWorker(
            PlayStore store,
            ScoreQueryKey key,
            bool hasNoIdentity,
            string currentProfileId,
            string currentPlayer,
            string selectedAvatar,
            AvatarStore? avatars,
            int generation) =>
            ExecuteSongSelectScoreRead(
                () => key.AllSpeeds
                    ? store.GetTopPlaysForChartByRhythmScore(key.ChartHash, key.SourceFileSha256, key.SourceChart, limit: 50)
                    : store.GetTopPlaysForChartAtRate(key.ChartHash, key.RatePermille, key.SourceFileSha256, key.SourceChart, limit: 50),
                key,
                hasNoIdentity,
                currentProfileId,
                currentPlayer,
                selectedAvatar,
                avatars,
                generation);

        private void ExecuteSongSelectScoreRead(
            Func<List<PlayRecord>> fetchRecords,
            ScoreQueryKey key,
            bool hasNoIdentity,
            string currentProfileId,
            string currentPlayer,
            string selectedAvatar,
            AvatarStore? avatars,
            int generation)
        {
            if (scoreReadsEnded || Volatile.Read(ref scoreReadGeneration) != generation)
                return;

            try
            {
                var records = fetchRecords();
                if (scoreReadsEnded || Volatile.Read(ref scoreReadGeneration) != generation)
                    return;

                var nowUtc = DateTimeOffset.UtcNow;
                AvatarEntry? activeAvatar = !string.IsNullOrWhiteSpace(selectedAvatar) ? avatars?.ResolveAvatar(selectedAvatar) : null;
                var rows = new ScoreRow[records.Count];
                for (int i = 0; i < records.Count; i++)
                {
                    rows[i] = ProjectScoreRow(
                        records[i],
                        key.IsR7,
                        nowUtc,
                        currentProfileId,
                        currentPlayer,
                        activeAvatar,
                        key.Layout,
                        records[i].IsEarlierReadingOf(key.ChartHash),
                        alwaysShowSpeed: key.AllSpeeds);
                }
                var listState = rows.Length > 0 ? ScoreListState.Ready : ScoreListState.Empty;
                string? statusText = rows.Length == 0 && hasNoIdentity ? Texts.SongSelect.PlaysUnsavable() : null;
                var published = new CachedChartScores(key, listState, statusText, records, rows);
                lock (scoreReadsLock)
                {
                    if (!scoreReadsEnded && scoreReadGeneration == generation)
                        cachedSongSelectScores = published;
                }
            }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException || ex is IOException || ex is ObjectDisposedException || ex is InvalidOperationException)
            {
                Console.WriteLine($"[WARN] ERR_PLAY_STORE_READ_FAILED: {ex.Message}");
                var published = new CachedChartScores(key, ScoreListState.Error, null, Array.Empty<PlayRecord>(), Array.Empty<ScoreRow>());
                lock (scoreReadsLock)
                {
                    if (!scoreReadsEnded && scoreReadGeneration == generation)
                        cachedSongSelectScores = published;
                }
            }
            finally
            {
                lock (scoreReadsLock)
                {
                    if (scoreReadGeneration == generation && pendingScoreQueryKey == key)
                        pendingScoreQueryKey = null;
                }
            }
        }

        // Waits for in-flight Song Select score reads and stops new ones before closing the database.
        private void FinishScoreReads()
        {
            Task[] inFlight;
            lock (scoreReadsLock)
            {
                scoreReadsEnded = true;
                inFlight = scoreReads.ToArray();
            }
            try
            {
                if (!Task.WaitAll(inFlight, ReplaySaveDrainTimeout))
                    Console.WriteLine($"[WARN] ERR_SCORE_READ_DRAIN_TIMEOUT: a score read did not finish within {ReplaySaveDrainTimeout.TotalSeconds:F0} s");
            }
            catch (AggregateException ex)
            {
                Console.WriteLine($"[ERROR] ERR_SCORE_READ_FAILED: {ex.GetBaseException().Message}");
            }
        }

        private static double SanitizeAccuracy(double accuracy) =>
            double.IsFinite(accuracy) ? Math.Clamp(accuracy, 0.0, 100.0) : 0.0;

        private static double SanitizeRate(double rate) =>
            double.IsFinite(rate) && rate > 0.0 && rate <= 100.0 ? rate : 1.0;

        /// <summary>Resolved display name, ownership, and stamped profile picture for a play.</summary>
        public readonly record struct PlayIdentity(string PlayerName, bool IsOwnPlay, string? AvatarPath, long AvatarWriteTicks);

        /// <summary>
        /// Resolves a play's identity against the active local profile: plays whose stored <c>profileId</c> is valid and
        /// matches <paramref name="currentProfileId"/> belong to the local player (<c>IsOwnPlay = true</c>) and use the
        /// local player's display name and active profile picture; plays with a different or missing <c>profileId</c> are
        /// shown as another player with no local avatar (<c>IsOwnPlay = false</c>).
        /// </summary>
        public static PlayIdentity ResolvePlayIdentity(
            string? storedProfileId,
            string? currentProfileId,
            string? currentPlayerName,
            AvatarStore? avatarStore = null,
            string? selectedAvatarFile = null)
        {
            AvatarEntry? active = avatarStore != null && !string.IsNullOrWhiteSpace(selectedAvatarFile)
                ? avatarStore.ResolveAvatar(selectedAvatarFile)
                : null;
            return ResolvePlayIdentity(storedProfileId, currentProfileId, currentPlayerName, active);
        }

        private static PlayIdentity ResolvePlayIdentity(
            string? storedProfileId,
            string? currentProfileId,
            string? currentPlayerName,
            AvatarEntry? activeAvatar)
        {
            string normalizedStored = SkinManager.NormalizeProfileId(storedProfileId);
            string normalizedCurrent = SkinManager.NormalizeProfileId(currentProfileId);
            if (normalizedStored.Length > 0 && string.Equals(normalizedStored, normalizedCurrent, StringComparison.OrdinalIgnoreCase))
            {
                string clampedCurrent = SkinManager.NormalizePlayerName(currentPlayerName);
                string displayName = clampedCurrent.Length > 0 ? clampedCurrent : Texts.Common.PlayerUnnamed();
                return new PlayIdentity(displayName, IsOwnPlay: true, activeAvatar?.FullPath, activeAvatar?.WriteTicks ?? 0L);
            }

            return new PlayIdentity(Texts.Common.OtherPlayer(), IsOwnPlay: false, AvatarPath: null, AvatarWriteTicks: 0L);
        }

        /// <summary>Projects a stored <see cref="PlayRecord"/> into a Song Select <see cref="ScoreRow"/> in Played or R7 mode.</summary>
        public static ScoreRow ProjectScoreRow(
            PlayRecord record,
            bool isR7,
            DateTimeOffset nowUtc,
            string? currentProfileId = null,
            string? currentPlayerName = null,
            AvatarStore? avatarStore = null,
            string? selectedAvatarFile = null,
            KeymodeKey? chartLayout = null,
            bool isEarlierReading = false,
            bool alwaysShowSpeed = false)
        {
            AvatarEntry? active = avatarStore != null && !string.IsNullOrWhiteSpace(selectedAvatarFile)
                ? avatarStore.ResolveAvatar(selectedAvatarFile)
                : null;
            return ProjectScoreRow(record, isR7, nowUtc, currentProfileId, currentPlayerName, active, chartLayout, isEarlierReading, alwaysShowSpeed);
        }

        // The result a saved play shows in a list: as it was played, or at R7 when that is asked for or is the only one it
        // has. The accuracy is not a number for a play that shows none.
        internal static (string Grade, long Score, double Accuracy, int Misses) ShownResult(PlayRecord record, bool atR7)
        {
            // A play without a result at R7 shows none, in any list.
            if (string.IsNullOrEmpty(record.R7Grade)) return ("-", 0, double.NaN, 0);
            if (atR7 || record.HasOnlyR7)
                return (record.R7Grade, record.R7Score, SanitizeAccuracy(record.R7Accuracy), record.R7Miss);
            double accuracy = SanitizeAccuracy(record.Accuracy);
            string grade = string.IsNullOrEmpty(record.Grade) ? PlayResult.GradeOf(accuracy, record.Miss) : record.Grade;
            return (grade, record.Score, accuracy, record.Miss);
        }

        private static ScoreRow ProjectScoreRow(PlayRecord record, bool isR7, DateTimeOffset nowUtc, string? currentProfileId, string? currentPlayerName,
            AvatarEntry? activeAvatar, KeymodeKey? chartLayout, bool isEarlierReading = false, bool alwaysShowSpeed = false)
        {
            ArgumentNullException.ThrowIfNull(record);
            var (grade, score, accuracy, _) = ShownResult(record, isR7);
            var identity = ResolvePlayIdentity(record.ProfileId, currentProfileId, currentPlayerName, activeAvatar);
            return new ScoreRow(
                grade, score, accuracy, double.IsNaN(accuracy) ? -1 : ShownCombo(record), "", "", record.ReplayPath,
                IsOwnPlay: identity.IsOwnPlay, AvatarPath: identity.AvatarPath, AvatarWriteTicks: identity.AvatarWriteTicks,
                IsEarlierReading: isEarlierReading)
            {
                Words = new SavedScoreWords(record, nowUtc, currentProfileId, currentPlayerName, chartLayout, alwaysShowSpeed)
            };
        }

        // The words of a saved play's row, made from what the play stores and kept until the words in use change, since a
        // row is read several times in every frame (draw thread).
        private sealed class SavedScoreWords : IScoreRowWords
        {
            private readonly PlayRecord record;
            private readonly DateTimeOffset listedAtUtc;
            private readonly string? currentProfileId;
            private readonly string? currentPlayerName;
            private readonly KeymodeKey? chartLayout;
            private readonly bool alwaysShowSpeed;
            private TextSet? from;
            private string mods = "", when = "", playerName = "";
            private string? judgeLabel;

            public SavedScoreWords(PlayRecord record, DateTimeOffset listedAtUtc, string? currentProfileId, string? currentPlayerName, KeymodeKey? chartLayout, bool alwaysShowSpeed = false)
            {
                this.chartLayout = chartLayout;
                this.record = record;
                this.listedAtUtc = listedAtUtc;
                this.currentProfileId = currentProfileId;
                this.currentPlayerName = currentPlayerName;
                this.alwaysShowSpeed = alwaysShowSpeed;
            }

            public string Mods => Current().mods;

            public string When => Current().when;

            public string? JudgeLabel => Current().judgeLabel;

            public string PlayerName => Current().playerName;

            private SavedScoreWords Current()
            {
                var words = TextStore.Current;
                if (ReferenceEquals(words, from)) return this;
                mods = FormatStoredMods(record, includeRateSuffix: true, includeNormalRate: alwaysShowSpeed) ?? "";
                if (record.Mode == GameMode.Vsrg && chartLayout is KeymodeKey own && record.PlayedIn != own)
                    mods = mods.Length > 0 ? $"{TextNames.Mode(record.PlayedIn)} {mods}" : TextNames.Mode(record.PlayedIn);
                when = RelativeTime.Format(record.PlayedAtUtc, listedAtUtc);
                judgeLabel = StoredLabel(record);
                playerName = ResolvePlayIdentity(record.ProfileId, currentProfileId, currentPlayerName).PlayerName;
                from = words;
                return this;
            }
        }

        // The rules of a saved play. An OD chosen for it shows as a mod chip, so it is not named twice. Only a play judged
        // again from its chart has timing figures; without the chart the stored OD is a stand-in.
        internal static string? StoredLabel(PlayRecord record) =>
            record.HasOnlyR7 ? PlayResult.R7ModeLabel
            : record.JudgeLevel == null && !IsRhythmJudgePlay(record) && record.OdOverride is double chosen && double.IsFinite(chosen)
                ? null
                : PlayLabel.Of((ulong)record.Ruleset, record.RhythmJudgeLevel, record.JudgeLevel,
                    record.MeanErrorMs != null ? record.OverallDifficulty : null);

        // By the ruleset number: a lane play without stored windows has no judge level to tell it from a typing one.
        private static bool IsLanePlay(PlayRecord record) =>
            record.Ruleset is (int)OrtrReplay.RulesetVsrgContinuous or (int)OrtrReplay.RulesetVsrgTimedOd
                or (int)OrtrReplay.RulesetRhythmJudgeLanes;

        // A play from another game has no result as played, and so no combo; negative is shown as "-".
        private static int ShownCombo(PlayRecord record) =>
            record.Grade.Length == 0 && record.MaxCombo == 0 ? -1 : record.MaxCombo;

        private static bool IsRhythmJudgePlay(PlayRecord record) =>
            record.Ruleset is (int)OrtrReplay.RulesetRhythmJudgeTyping or (int)OrtrReplay.RulesetRhythmJudgeLanes;

        /// <summary>Returns the R7 view of <paramref name="record"/>, or null when it has no R7 result or was played at R7.</summary>
        public static PlayResultR7View? BuildAlternateR7(PlayRecord record)
        {
            ArgumentNullException.ThrowIfNull(record);
            if (record.RhythmJudgeLevel == R7Evaluator.Level || record.HasOnlyR7 || string.IsNullOrEmpty(record.R7Grade))
                return null;
            return new PlayResultR7View(
                record.R7Grade,
                record.R7Score,
                SanitizeAccuracy(record.R7Accuracy),
                record.R7Marvelous,
                record.R7Perfect,
                record.R7Great,
                record.R7Good,
                record.R7Bad,
                record.R7Miss);
        }

        private static string? FormatStoredMods(PlayRecord record, bool includeRateSuffix, bool includeNormalRate = false) =>
            FormatModsSummary(record.Mods, record.JudgeLevel, record.OdOverride, PlaybackSpeed.ToRate(record.RatePermille), includeRateSuffix, includeNormalRate);

        internal static string? FormatModsSummary(
            string? modsText,
            int? judgeLevel,
            double? odOverride,
            double playbackRate,
            bool includeRateSuffix,
            bool includeNormalRate = false)
        {
            var chips = new List<string>();
            bool hasOdChip = false;
            if (!string.IsNullOrWhiteSpace(modsText))
            {
                foreach (string raw in modsText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (ReplayRecorder.TryParseOdOverrideMod(raw, out double parsedOd))
                    {
                        chips.Add(ModWords.OdChip(parsedOd));
                        hasOdChip = true;
                        continue;
                    }
                    if (PlaybackSpeed.IsSpeedModName(raw))
                        continue;
                    chips.Add(raw.ToLowerInvariant() switch
                    {
                        "autoplay" or "at" => Texts.Mods.AutomaticPlayBadge(),
                        "hidden" or "hd" => Texts.Mods.FadingNotesBadge(),
                        "hard-rock" or "hr" => Texts.Mods.StricterChartBadge(),
                        "no-fail" or "nf" => Texts.Mods.NoGameOverBadge(),
                        "sudden-death" or "sd" => Texts.Mods.OneErrorEndsBadge(),
                        _ => raw.ToUpperInvariant()
                    });
                }
            }
            if (!hasOdChip && judgeLevel == null && odOverride is double recOd && double.IsFinite(recOd))
                chips.Add(ModWords.OdChip(Math.Clamp(recOd, OdOverrideMod.Min, OdOverrideMod.Max)));

            double rate = SanitizeRate(playbackRate);
            bool nonUnitRate = !PlaybackSpeed.IsNormal(rate);
            if (includeNormalRate || (nonUnitRate && (includeRateSuffix || chips.Count == 0)))
                chips.Add(ModWords.FormatSpeed(rate));
            return chips.Count > 0 ? string.Join(" ", chips) : null;
        }

        /// <summary>Builds the immediate past-play <see cref="PlayResult"/> from SQLite columns before background <c>.ortr</c> timing hydration.</summary>
        public static PlayResult BuildPastPlayResult(
            PlayRecord record,
            bool preferR7,
            bool canExport,
            DateTimeOffset nowUtc,
            string? currentProfileId = null,
            string? currentPlayerName = null,
            AvatarStore? avatarStore = null,
            string? selectedAvatarFile = null,
            bool isEarlierReading = false,
            string primaryActionLabel = PlayResult.PlayAction)
        {
            ArgumentNullException.ThrowIfNull(record);
            double rate = SanitizeRate(PlaybackSpeed.ToRate(record.RatePermille));
            // A converted replay of another game holds no result of its own: its R7 one is shown, and rated, as every list
            // and the header's rating do.
            bool onlyR7 = record.HasOnlyR7;
            // Lane plays have no pp, under either rules, and neither has a Rhythm Judge play.
            bool official = !onlyR7 && record.JudgeLevel is null && !IsLanePlay(record) && !IsRhythmJudgePlay(record);
            // A Rhythm Score counts only when it was worked out from an R7 result.
            double? ratingValue = official ? record.Pp : record.R7Grade.Length > 0 ? record.RhythmScore : null;
            TextBuilt<string> ratingText = ratingValue is double rv && double.IsFinite(rv)
                ? rv.ToString("0.00", CultureInfo.InvariantCulture)
                : new TextBuilt<string>(() => RatingWords.Unrated());

            bool isOfficialRtRecord = !onlyR7
                && record.Ruleset == (int)OrtrReplay.RulesetOpenRt
                && record.JudgeLevel == null
                && record.Marvelous == 0
                && record.Great == 0;
            double timingRangeMs, marvelousMs, perfectMs, greatMs, goodMs;
            if (IsRhythmJudgePlay(record))
            {
                int rjLevel = record.RhythmJudgeLevel is int rj && RhythmJudgeRules.IsValidLevel(rj) ? rj : RhythmJudgeRules.DefaultLevel;
                var w = RhythmJudgeRules.PressWindows(rjLevel, InputTiming.RatePermilleScale);
                timingRangeMs = Math.Round(InputTiming.TicksToMilliseconds(w.Bad));
                marvelousMs = InputTiming.TicksToMilliseconds(w.Marvelous);
                perfectMs = InputTiming.TicksToMilliseconds(w.Perfect);
                greatMs = InputTiming.TicksToMilliseconds(w.Great);
                goodMs = InputTiming.TicksToMilliseconds(w.Good);
            }
            else if (record.JudgeLevel is int level)
            {
                var w = JudgeLevels.WindowsOf(level);
                timingRangeMs = Math.Round(w.Bad);
                marvelousMs = w.Marvelous;
                perfectMs = w.Perfect;
                greatMs = w.Great;
                goodMs = w.Good;
            }
            else
            {
                double rawOd = record.OdOverride ?? record.OverallDifficulty;
                double safeOd = double.IsFinite(rawOd) ? Math.Clamp(rawOd, 0.0, OdOverrideMod.Max) : 5.0;
                var sp = new ScoreProcessor
                {
                    OverallDifficulty = safeOd,
                    MaxOverallDifficulty = record.OdOverride != null ? OdOverrideMod.Max : ScoreProcessor.ChartMaxOverallDifficulty,
                    JudgeLevel = null,
                    OfficialRtMode = isOfficialRtRecord,
                    SpeedMultiplier = rate
                };
                timingRangeMs = Math.Round(sp.WindowBad / rate);
                marvelousMs = sp.WindowMarvelous / rate;
                perfectMs = sp.WindowPerfect / rate;
                greatMs = sp.WindowGreat / rate;
                goodMs = sp.WindowGood / rate;
            }

            double playedAcc = SanitizeAccuracy(record.Accuracy);
            TextBuilt<string> playedText = PlayedWhen(record.PlayedAtUtc, nowUtc);
            string grade = string.IsNullOrEmpty(record.Grade) ? PlayResult.GradeOf(playedAcc, record.Miss) : record.Grade;
            int? marvelous = isOfficialRtRecord
                ? null
                : record.Ruleset == (int)OrtrReplay.RulesetOpenRt ? record.Marvelous : (record.Marvelous > 0 ? record.Marvelous : null);
            var alternateR7 = BuildAlternateR7(record);
            var identity = ResolvePlayIdentity(record.ProfileId, currentProfileId, currentPlayerName, avatarStore, selectedAvatarFile);

            return new PlayResult(
                onlyR7 ? record.R7Grade : grade,
                onlyR7 ? record.R7Score : record.Score,
                onlyR7 ? SanitizeAccuracy(record.R7Accuracy) : playedAcc,
                ShownCombo(record),
                onlyR7 ? record.R7Marvelous : marvelous,
                onlyR7 ? record.R7Perfect : record.Perfect,
                onlyR7 ? record.R7Great : record.Great,
                onlyR7 ? record.R7Good : record.Good,
                onlyR7 ? record.R7Bad : record.Bad,
                onlyR7 ? record.R7Miss : record.Miss,
                new TextBuilt<string>(() => RatingWords.Heading(official)), ratingText,
                Array.Empty<double>(), timingRangeMs, perfectMs, greatMs,
                TextBuilt.IfAny(() => FormatStoredMods(record, includeRateSuffix: true)), playedText, HasReplay: canExport,
                JudgeLabelWords: TextBuilt.IfAny(() => StoredLabel(record)),
                GoodWindowMs: goodMs,
                AlternateR7: alternateR7,
                IsR7Selected: preferR7 && alternateR7 != null,
                CanExport: canExport,
                CanWatchReplay: canExport && record.Origin == OrtrReplay.OriginOpenRt && IsTypingPlayable((ulong)record.Ruleset, record.RulesVersion),
                PrimaryActionLabel: primaryActionLabel,
                TimingStatusWords: new TextBuilt<string>(canExport ? Texts.Results.ErrorGraphPending : Texts.Results.ErrorGraphMissing),
                ReplayPath: record.ReplayPath,
                StoredMeanErrorMs: record.MeanErrorMs,
                StoredUnstableRate: record.UnstableRate,
                PlayerNameWords: PlayerWords(record.ProfileId, currentProfileId, currentPlayerName),
                AvatarPath: identity.AvatarPath,
                AvatarWriteTicks: identity.AvatarWriteTicks,
                UseOfficialJudgmentColours: official,
                MarvelousWindowMs: marvelousMs,
                IsOfficialRt: !onlyR7 && isOfficialRtRecord,
                IsEarlierReading: isEarlierReading);
        }

        // The words in use when the header's mod labels and rules button were last looked at (update thread).
        private TextSet? headerWords;

        // The header keeps both between changes, so other words make them again.
        private void RefreshHeaderWords()
        {
            var words = TextStore.Current;
            if (ReferenceEquals(words, headerWords)) return;
            bool changed = headerWords != null;
            headerWords = words;
            if (!changed) return;
            modLabels = ModLabels();
            RefreshSongSelectRulesetSnapshot();
        }

        /// <summary>
        /// Labels of the active mods; built on the update thread when mods change, because the mod set is not safe to
        /// walk from the draw thread while it changes.
        /// </summary>
        private IReadOnlyList<string> ModLabels() =>
            modManager.GetActiveMods().Select(m => ModWords.ChipOf(modManager, m)).ToList();

        private static int FindIndex(IReadOnlyList<ChartListItem> items, BeatmapDifficulty difficulty)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (ReferenceEquals(items[i].Difficulty, difficulty)) return i;
            }
            return -1;
        }

        /// <summary>The results screen and its fade (draw thread): darkening over the playfield, then lightening over the results.</summary>
        private void DrawResultsTransition(SkinData skin)
        {
            double shown = Volatile.Read(ref resultsShownMs), still = Volatile.Read(ref resultsStillMs);
            // A retry stops the fade where it is; one asked for before these results does not count.
            double elapsed = (still >= shown ? Math.Min(NowMs(), still) : NowMs()) - shown;
            if (elapsed < ResultsFadeOutMs)
            {
                // The mode of the play stays the active one until its results are left.
                if (activeGameMode is VsrgGameMode lanes)
                    lanes.Draw(renderer, Volatile.Read(ref gameplayTimeMs));
                else
                    playfield.Draw(renderer);
                DrawGameplayMarks(skin);
                DrawDarkening((float)(elapsed / ResultsFadeOutMs));
                return;
            }

            var result = playResult;
            var set = currentBeatmapSet;
            var diff = currentDifficulty;
            if (result != null && set != null && diff != null && skinGallery != null)
            {
                var images = skinGallery.Images(renderer);
                // Read once: the update thread clears the field when a play starts or ends, which may happen mid-frame.
                var chart = resultsChart ??= PreviewData.FromSets(new[] { set }, images, shownRatings.Of, SkillsetsOfDifficulty).Charts.ElementAtOrDefault(Math.Max(0, set.Difficulties.IndexOf(diff)));
                if (chart != null)
                {
                    renderer.SetVirtualViewport(ResultsCanvasWidth, ResultsCanvasHeight);
                    var buttons = PreviewScreens.Results(renderer, skinGallery.Theme(), chart, result, images, ResultsCanvasWidth, ResultsCanvasHeight);
                    resultsButtons = buttons;
                    // Only once the fade has handed over to the results does the screen take the focus and the pointer.
                    resultsControls.Paint(new UiPainter(renderer, skinGallery.Theme()(chart), images), buttons, result.PrimaryActionLabel);
                    renderer.ResetViewport();
                }
            }
            DrawDarkening(1f - (float)Math.Clamp((elapsed - ResultsFadeOutMs) / ResultsFadeInMs, 0.0, 1.0));
        }

        private void DrawDarkening(float alpha)
        {
            if (alpha <= 0f) return;
            renderer.DrawQuad(Quad.FromRectangle(0, 0, renderer.ViewportWidth, renderer.ViewportHeight), new Colour4(0f, 0f, 0f, Math.Min(1f, alpha)));
        }

        /// <summary>
        /// Puts the pace in effect (draw thread only, because the swapchain belongs to the thread that presents). Performance
        /// runs measure what a frame costs, so they draw without any limit.
        /// </summary>
        private void ApplyDrawPace()
        {
            var pace = perfRunUncapped ? FramePace.Uncapped : drawPacing.Current;
            // Setting it can rebuild the swapchain, so only a change is handed over.
            if (graphicsDevice.SyncToVerticalBlank != pace.VerticalSync) graphicsDevice.SyncToVerticalBlank = pace.VerticalSync;
            threadRunner.DrawThread.TargetHz = pace.TargetHz;
        }

        private void Draw()
        {
            drawWatch?.Step("wait for the window");
            lock (graphicsLock)
            {
                drawWatch?.Step("frame start");
                ApplyDrawPace();

                // Time since the previous drawn frame; the UI clock ticks with the update thread, not here.
                long drawTicks = Stopwatch.GetTimestamp();
                double elapsedFrameTime = lastDrawTicks == 0 ? 0.0 : (drawTicks - lastDrawTicks) * 1000.0 / Stopwatch.Frequency;
                lastDrawTicks = drawTicks;
                if (elapsedFrameTime > 0.0) lock (frameProbeSync) frameProbe?.Add(elapsedFrameTime);
                frameRate.Frame(drawTicks);

                // A screenshot draws the frame twice: into an offscreen copy that is saved, then to the window.
                string? screenshotPath = Interlocked.Exchange(ref pendingScreenshot, null);
                if (screenshotPath != null) CaptureScreenshot(screenshotPath);
                else if (Interlocked.Exchange(ref pendingFrameCapture, 0) == 1) CaptureFramePixels();
                DrawFrame(null);
                if (!firstFrameLogged)
                {
                    firstFrameLogged = true;
                    Console.WriteLine("[INFO] first frame drawn");
                }
            }
        }

        /// <summary>
        /// Draws one frame into <paramref name="target"/>, or to the window when null. A visual snapshot run also tells the settle rule
        /// what was busy while the frame was drawn.
        /// </summary>
        private void DrawFrame(Framebuffer? target)
        {
            if (snapshotDirectory == null)
            {
                DrawFrameContent(target);
                return;
            }
            settle.FrameBegan();
            DrawFrameContent(target);
            ReportPendingWork();
            settle.FrameDrawn(busyTracker.TakeFrame());
        }

        /// <summary>Reports work the screens do not draw but a shot must wait for: text still being rasterised, and a search not yet applied.</summary>
        private void ReportPendingWork()
        {
            if (renderer.FontAtlas.PendingRasterisations > 0) UiBusy.Report(BusySource.TextRaster);
            // During a play the search waits for song select, and a shot of the play must not wait for it.
            if (ListFollows && (!double.IsNaN(searchDueMs) || searchTask is { IsCompleted: false } || Volatile.Read(ref pendingSearchResult) != null))
                UiBusy.Report(BusySource.Search);
        }

        private void DrawFrameContent(Framebuffer? target)
        {
            drawWatch?.Step("frame start");
            renderer.Begin(target);
            drawWatch?.Step("uploads");
            UpdateReadout();
            BeginRetryFrame();

            // Text, like art, is drawn into textures in the background while playing and inside the frame for the visual
            // snapshots. Its uploads come first in the frame's shared budget: lines are small and the player reads them at once.
            renderer.FontAtlas.DeferredRasterisation = !songSelectScreen.SynchronousArt;
            // Only song select changes the budget (while its selection moves fast); every other screen draws with the default.
            renderer.FontAtlas.SyncBudgetMs = OpenRT.Graphics.Fonts.FontAtlas.DefaultSyncBudgetMs;
            renderer.FontAtlas.BeginFrame();

            // Art is loaded in the background while playing; the visual snapshots decode it inside the frame so that
            // each shot is complete. Uploading what the workers finished belongs to the frame's start, for every screen.
            var art = skinGallery?.Images(renderer);
            if (art != null)
            {
                art.LazyLoading = !songSelectScreen.SynchronousArt;
                double heldSeconds = Volatile.Read(ref snapshotArtSeconds);
                art.ClockSeconds = double.IsNaN(heldSeconds) ? uiClock.CurrentTime / 1000.0 : heldSeconds;
                art.BeginFrame();
            }
            drawWatch?.Step("record");

            if (labelSheet != null)
            {
                labelSheet.Draw(renderer);
                renderer.End(present: target == null);
                return;
            }

            if (kitShapesSheet != null)
            {
                kitShapesSheet.Draw(renderer);
                renderer.End(present: target == null);
                return;
            }

            if (skinGallery?.IsOpen == true)
            {
                // Captures leave out the gallery's key strip, as they leave out toasts.
                skinGallery.ShowChecks = skinManager.ShowDebugChecks.Value;
                skinGallery.Draw(renderer, Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency, showStrip: target == null);
                renderer.End(present: target == null);
                return;
            }

            var skin = skinManager.CurrentSkin.Value;

            StoryboardRenderer? sbRenderer = null;
            StoryboardFrameState? sbState = null;
            // The skin editor fills the window; the settings page and panel leave the play and its background in view.
            bool editingSkin = settingsOpen && skinEditorOpen;
            if (currentScreen == ScreenState.Gameplay && !playfield.IsClockPending && !editingSkin && !IsRulesetOverlayOpen && !IsProfileOpen)
            {
                sbRenderer = Volatile.Read(ref activeStoryboard);
                if (sbRenderer != null)
                {
                    playfield.EvaluateStoryboard(sbRenderer, InputTiming.MillisecondsToTicks(playfield.RenderTimeMs));
                    sbState = sbRenderer.State;
                }
            }

            // 1. Background Wallpaper (storyboard stage 1 when active)
            // The player's background colour fills the area first: it is all a map without an image shows, and the image
            // fades toward it as the dim rises.
            var wallpaperArea = Quad.FromRectangle(0, 0, renderer.ViewportWidth, renderer.ViewportHeight);
            renderer.FillWindow(skinManager.BackgroundColourValue);
            // Browsing waits for the selection to settle before loading it; a play that is starting loads at once.
            var wallpaper = art?.Wallpaper(wallpaperPath, (int)MathF.Ceiling(renderer.ViewportWidth), (int)MathF.Ceiling(renderer.ViewportHeight), settle: currentScreen == ScreenState.SongSelect);
            if (sbState != null)
            {
                DrawStoryboardBackground(wallpaper, wallpaperArea, in sbState.Background);
            }
            else if (wallpaper != null)
            {
                float alpha = BackgroundBlend.ImageAlpha(skinManager.BackgroundDim.Value);
                renderer.DrawTexturedQuad(wallpaper, wallpaperArea, Colour4.White.MultiplyAlpha(alpha));
            }

            bool rulesetOpen = IsRulesetOverlayOpen;
            if (rulesetOpen && skinGallery != null)
            {
                var images = skinGallery.Images(renderer);
                var backdrop = songSelectScreen.ThemeChart(currentBeatmapSet, currentDifficulty, images);
                if (rulesetEditor.IsOpen) rulesetEditor.Draw(renderer, skinGallery.Theme(), images, backdrop);
                else if (rulesetCompare.IsOpen) rulesetCompare.Draw(renderer, skinGallery.Theme(), images, backdrop);
                else rulesetManager.Draw(renderer, skinGallery.Theme(), images, backdrop);
                renderer.ResetViewport();
            }
            else if (settingsOpen && (currentScreen != ScreenState.Gameplay || editingSkin) && skinGallery != null)
            {
                var images = skinGallery.Images(renderer);
                var backdrop = songSelectScreen.ThemeChart(currentBeatmapSet, currentDifficulty, images);
                if (skinEditorOpen) skinEditor.Draw(renderer, skinGallery.Theme(), images, backdrop);
                else settingsScreen.Draw(renderer, skinGallery.Theme(), images, backdrop, ActiveRailEntry());
                renderer.ResetViewport();
            }
            else if (currentScreen == ScreenState.SongSelect && IsProfileOpen && skinGallery != null)
            {
                var images = skinGallery.Images(renderer);
                profileScreen.Draw(renderer, skinGallery.Theme(), images, songSelectScreen.ThemeChart(currentBeatmapSet, currentDifficulty, images));
                renderer.ResetViewport();
            }
            else if (currentScreen == ScreenState.SongSelect && musicScreen.IsOpen && skinGallery != null)
            {
                var images = skinGallery.Images(renderer);
                musicScreen.Draw(renderer, skinGallery.Theme(), images, songSelectScreen.ThemeChart(currentBeatmapSet, currentDifficulty, images), songSelectScreen.Art);
                renderer.ResetViewport();
            }
            else if (currentScreen == ScreenState.SongSelect && IsGetMapsOpen && skinGallery != null)
            {
                var images = skinGallery.Images(renderer);
                getMapsScreen!.Draw(renderer, skinGallery.Theme(), images, songSelectScreen.ThemeChart(currentBeatmapSet, currentDifficulty, images));
                renderer.ResetViewport();
            }
            else if (currentScreen == ScreenState.SongSelect && skinGallery != null)
            {
                songSelectScreen.UnderOverlay = modSelect.IsOpen;
                songSelectScreen.BesidePanel = settingsSidebarOpen;
                songSelectScreen.RailBesidePanel = IsRailBesidePanel;
                drawWatch?.Step("song select state");
                var input = SongSelectInputNow();
                drawWatch?.Step("record");
                songSelectScreen.Draw(renderer, skinGallery.Theme(), skinGallery.Images(renderer), input,
                    settingsSidebarOpen ? drawSettingsPanel ??= DrawSettingsPanel : null);
                renderer.ResetViewport();
            }
            else if (currentScreen == ScreenState.Gameplay && (settingsOpen || settingsSidebarOpen) && skinGallery != null)
            {
                DrawSettingsOverPlay(sbRenderer, sbState);
            }
            else if (currentScreen == ScreenState.Gameplay)
            {
                if (activeGameMode is VsrgGameMode drawVsrg)
                {
                    drawVsrg.Draw(renderer, Volatile.Read(ref gameplayTimeMs));
                    DrawGameplayMarks(skin);
                    DrawSoundWait(skin);
                    DrawGameplayAdjustmentOsd();
                    DrawPlayOverlays();
                }
                else if (sbRenderer != null && sbState != null)
                {
                    playfield.Draw(renderer, sbRenderer, sbState, _ => DrawTypingSections(sbRenderer, sbState, manageViewport: false));
                    DrawGameplayMarks(skin);
                    DrawGameplayAdjustmentOsd();
                    DrawPlayOverlays();
                }
                else
                {
                    playfield.Draw(renderer);
                    DrawGameplayMarks(skin);
                    DrawTypingSections();
                    DrawGameplayAdjustmentOsd();
                    DrawPlayOverlays();
                }
            }
            else if (currentScreen == ScreenState.Results)
            {
                DrawResultsTransition(skin);
            }

            DrawRetryOverAll();

            // 2. Performance readout (bottom right), except over the results screen's Done button
            if (currentScreen != ScreenState.Results) DrawReadout(skin);

            // 3. Modals and Overlays
            if (modSelect.IsOpen && !rulesetOpen && skinGallery != null)
            {
                var images = skinGallery.Images(renderer);
                modSelect.Draw(renderer, skinGallery.Theme(), images, songSelectScreen.ThemeChart(currentBeatmapSet, currentDifficulty, images));
                renderer.ResetViewport();
            }
            // Toasts (including "screenshot saved") belong to the window, not to screenshots, except in the visual
            // snapshots of the toasts themselves.
            if (target == null || captureToasts)
            {
                notificationOverlay.ReservedBottom = ToastReservedBottom();
                notificationOverlay.Draw(renderer);
            }
            if ((target == null || captureVolume) && volumeSnapshot is { } volume) DrawVolumeControl(volume);
            if (openTextHints != null) DrawOpenTextHint(openTextHints, target == null);

            renderer.End(present: target == null);
        }

        // The hint lies over everything and belongs to the window, not to screenshots.
        private void DrawOpenTextHint(OpenTextHints hints, bool toWindow)
        {
            // The theme is built only when there is a hint to draw.
            if (toWindow && skinGallery != null && hints.At(lastQueuedPointer) != null)
            {
                var images = skinGallery.Images(renderer);
                var theme = skinGallery.Theme()(songSelectScreen.ThemeChart(currentBeatmapSet, currentDifficulty, images));
                hints.Draw(new UiPainter(renderer, theme, images), lastQueuedPointer);
            }
            // What the next frame draws is noted anew.
            hints.BeginFrame();
        }

        /// <summary>Draws the current frame into an offscreen copy of the window and saves it as a PNG (draw thread).</summary>
        private void CaptureScreenshot(string path)
        {
            var target = ScreenshotTarget();
            uiAudit?.BeginFrame();
            DrawCapture(target);
            uiAudit?.EndFrame(Path.GetFileNameWithoutExtension(path));
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (settleVerify)
                {
                    var pixels = target.ReadPixels();
                    Volatile.Write(ref lastCapture, new CapturedFrame(pixels, (int)target.Width, (int)target.Height));
                    target.SavePng(pixels, path);
                }
                else
                {
                    target.SavePng(path);
                }
                Console.WriteLine($"[INFO] screenshot {path}");
                // A snapshot run has nobody to read the toast, and its slide in the window would report busy and hold up the next step's settle.
                if (snapshotDirectory == null) notificationOverlay.Post(Texts.Messages.ScreenshotSaved(), Path.GetFileName(path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[ERROR] ERR_SCREENSHOT_UNWRITABLE: {path}: {ex.Message}");
            }
            finally
            {
                // Counted even on failure, so a waiting visual snapshot run moves on.
                Interlocked.Increment(ref screenshotsTaken);
            }
        }

        /// <summary>The offscreen copy of the window that captures are drawn into, made again when the window changes size (draw thread).</summary>
        private OffscreenTarget ScreenshotTarget()
        {
            uint width = snapshotShape?.Width ?? graphicsDevice.SwapchainFramebuffer.Width;
            uint height = snapshotShape?.Height ?? graphicsDevice.SwapchainFramebuffer.Height;
            if (screenshotTarget == null || screenshotTarget.Width != width || screenshotTarget.Height != height)
            {
                screenshotTarget?.Dispose();
                var format = graphicsDevice.SwapchainFramebuffer.OutputDescription.ColorAttachments[0].Format;
                screenshotTarget = new OffscreenTarget(graphicsDevice, width, height, format);
            }
            return screenshotTarget;
        }

        /// <summary>Draws the current frame into the offscreen copy and keeps its pixels in memory instead of saving them (draw thread, verify runs).</summary>
        private void CaptureFramePixels()
        {
            var target = ScreenshotTarget();
            DrawCapture(target);
            try
            {
                Volatile.Write(ref lastCapture, new CapturedFrame(target.ReadPixels(), (int)target.Width, (int)target.Height));
            }
            finally
            {
                // Counted even on failure, so the waiting step moves on.
                Interlocked.Increment(ref screenshotsTaken);
            }
        }

        /// <summary>Asks the draw thread to save the next frame to <paramref name="path"/> (the screenshots folder when null).</summary>
        private void RequestScreenshot(string? path = null)
        {
            path ??= Path.Combine(dataRoot, "Screenshots", $"openrt-{DateTime.Now:yyyyMMdd-HHmmss-fff}.png");
            Interlocked.Exchange(ref pendingScreenshot, path);
        }

        private static double NowMs() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

        /// <summary>Schedules the song select search after the typing pause, or at once (sort changes, Esc).</summary>
        private void SearchChanged(bool immediately = false)
        {
            searchDueMs = immediately ? NowMs() : NowMs() + SearchDelayMs;
            searchMatches = -1;
        }

        // True while the list is a search result, whose difficulties are ordered by the shown rating within each set.
        private bool listedBySearch;

        /// <summary>Runs the current search again for new ratings or songs; a search already due keeps its time.</summary>
        private void RefreshSearch()
        {
            if (!double.IsNaN(searchDueMs)) return;
            searchDueMs = NowMs();
        }

        private bool ratingsPausedForPlay;

        /// <summary>
        /// Rating pauses while a chart is played and goes on when the play ends (the results screen, or song select), because the
        /// allocations of rating would pause the game mid-song (update thread).
        /// </summary>
        private void SetRatingsPausedForPlay(bool playing)
        {
            if (playing == ratingsPausedForPlay) return;
            ratingsPausedForPlay = playing;
            if (playing)
            {
                songLibrary?.Pause();
                ratingCache.Pause();
                odRatings.Pause();
                ortmConversionWorker.Pause();
                replayRepairScanner.PauseForPlay();
            }
            else
            {
                songLibrary?.Resume();
                ratingCache.Resume();
                odRatings.Resume();
                ortmConversionWorker.Resume();
                replayRepairScanner.ResumeAfterPlay();
            }
        }

        // The scanner opens no chart while one is played; false once it has been stopped.
        private bool WaitToOpenCharts() => replayRepairScanner?.WaitWhilePaused() != false;

        /// <summary>
        /// The charts of the library that a play can have been made on: those with the identity it names, and first the one with
        /// the name of its difficulty. Charts with the same notes share their identity and differ in the rest, as in their
        /// rating, their overall difficulty and their scroll speeds.
        /// </summary>
        private IEnumerable<ChartListItem> ChartsOfPlay(string chartHash, string? chartName) =>
            string.IsNullOrEmpty(chartHash)
                ? Array.Empty<ChartListItem>()
                : NamedFirst(LibraryCharts(diff => string.Equals(diff.ChartHash, chartHash, StringComparison.OrdinalIgnoreCase)), chartName);

        private IEnumerable<ChartListItem> ChartsBySourceFile(string? sourceFileSha256, string? sourceChart, string? chartName) =>
            string.IsNullOrEmpty(sourceFileSha256)
                ? Array.Empty<ChartListItem>()
                : NamedFirst(LibraryCharts(diff =>
                    string.Equals(diff.SourceFileSha256, sourceFileSha256, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(diff.SourceChart ?? "", sourceChart ?? "", StringComparison.Ordinal)), chartName);

        private static BeatmapSet SyntheticSetForKeptPlay(PlayRecord record, BeatmapDifficulty keptDiff)
        {
            var timingPoints = new List<TimingPoint> { new() { Time = TimeSpan.Zero, Bpm = 120.0, TimeSignature = new[] { 4, 4 } } };
            string title = !string.IsNullOrWhiteSpace(record.ChartName) ? record.ChartName!.Trim() : Texts.Profile.ChartNameless();
            var set = new BeatmapSet
            {
                SetKey = record.ChartHash,
                Meta = new BeatmapMeta
                {
                    SongName = title,
                    ArtistName = "",
                    Mapper = "",
                    Bpm = 120.0,
                    TimingPoints = timingPoints
                },
                TimingPoints = new List<TimingPoint>(timingPoints)
            };
            keptDiff.ParentSet = set;
            if (keptDiff.TimingPoints.Count == 0)
                keptDiff.TimingPoints = new List<TimingPoint>(timingPoints);
            set.Difficulties.Add(keptDiff);
            return set;
        }

        // Asked before an item is made for a chart, because a large library has a hundred thousand of them.
        private IEnumerable<ChartListItem> LibraryCharts(Func<BeatmapDifficulty, bool> wanted) =>
            Volatile.Read(ref loadedBeatmaps).SelectMany(set => set.Difficulties.Where(wanted).Select(diff => new ChartListItem(set, diff)));

        // Of charts with one name the order of the library stays.
        private static IEnumerable<ChartListItem> NamedFirst(IEnumerable<ChartListItem> charts, string? chartName) =>
            charts.OrderByDescending(chart => string.Equals(chart.Difficulty.Name, chartName, StringComparison.Ordinal));

        private ResolvedReplayChart ResolveReplayChart(string chartHash, string? chartName)
        {
            foreach (var (set, diff) in ChartsOfPlay(chartHash, chartName))
            {
                if (!WaitToOpenCharts()) return default;
                // A file edited while the game runs keeps its place in the library, and a play must not be judged on the
                // notes the file has now when it was made on others.
                if (RtmParser.ReadDetached(diff) is { IsLoaded: true } loaded
                    && string.Equals(NotesIdentity.Resolve(loaded), chartHash, StringComparison.OrdinalIgnoreCase))
                    return new ResolvedReplayChart(set, loaded);
            }

            return default;
        }

        // How often finished ratings re-run a search that depends on them (a search moves the list under the player's eyes).
        private const double RatingRefreshMs = 1500.0;
        private IReadOnlyList<ChartListItem>? ratedViewItems;
        private int ratedViewFirst, ratedViewCount;
        private BeatmapSet? ratedViewSet;
        // Goes up when a loaded chart turns out to be rated by something else than the listed one (any thread).
        private int chartsRatedAnew;
        private int ratedViewAnew;
        private int ratingsShownProgress;
        // Goes up with every change seen in the shown ratings, so that rows made ready before one are searched again.
        private int ratingChanges;
        private double ratingsRefreshMs;

        /// <summary>
        /// Hands the rows in view to the rating cache so they rate first, and re-runs a search or sort that depends on ratings
        /// while new ones arrive (update thread). The cache only does dictionary work here; the rating itself runs on its own threads.
        /// </summary>
        private void UpdateRatings()
        {
            // Nothing is listed on another screen, and the refresh waits (ratingsShownProgress stays) until song select is back.
            if (currentScreen != ScreenState.SongSelect) return;
            if (snapshotDirectory == null)
            {
                var (items, first, count, selected) = songSelectScreen.ViewedRows;
                int anew = Volatile.Read(ref chartsRatedAnew);
                if (!ReferenceEquals(items, ratedViewItems) || first != ratedViewFirst || count != ratedViewCount || !ReferenceEquals(selected, ratedViewSet)
                    || anew != ratedViewAnew)
                {
                    ratedViewItems = items;
                    ratedViewFirst = first;
                    ratedViewCount = count;
                    ratedViewSet = selected;
                    ratedViewAnew = anew;
                    var order = RatingPriority.Order(items, first, count, selected);
                    // A queue that is being rebuilt is asked again at the next tick instead of being waited for.
                    bool taken = ratingCache.TryPrioritize(order);
                    if (!odRatings.TryPrioritize(order) || !taken) ratedViewItems = null;
                }
            }

            double now = NowMs();
            if (now - ratingsRefreshMs < RatingRefreshMs) return;
            int progress = shownRatings.Progress;
            if (progress == ratingsShownProgress) return;
            ratingsRefreshMs = now;
            ratingsShownProgress = progress;
            Interlocked.Increment(ref ratingChanges);
            if (SearchUsesRating()) RefreshSearch();
        }

        /// <summary>
        /// Whether the list depends on the shown rating: it is a search result (whose difficulties are ordered by rating within
        /// each set, whatever the query or sort), or a query or a sort other than title is set.
        /// </summary>
        private bool SearchUsesRating() => listedBySearch || searchQuery.Length > 0 || searchSort != SortMode.Title;

        /// <summary>The shown rating changed (mods, or the official-ratings setting): a list that depends on it is searched again.</summary>
        private void RatingDisplayChanged()
        {
            Interlocked.Increment(ref ratingChanges);
            if (SearchUsesRating()) RefreshSearch();
        }

        /// <summary>
        /// Starts rating the library. The game rates in the background and the rows show "…" until their turn comes; visual
        /// snapshots rate everything here instead, so that no shot depends on how far the background got.
        /// </summary>
        private void StartRating(List<BeatmapSet> sets)
        {
            if (snapshotDirectory != null)
            {
                foreach (var set in sets)
                {
                    foreach (var difficulty in set.Difficulties) ratingCache.RateNow(difficulty);
                }
                return;
            }

            // Stamping every archive takes a while on a large library, so it stays off the update thread.
            Task.Run(() =>
            {
                try
                {
                    ratingCache.Start(sets, verifyFilesOnDisk: false);
                    odRatings.Start(sets);
                    ortmConversionWorker.Start(sets);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    Console.WriteLine($"[ERROR] ERR_RATING_START_FAILED: {ex.GetType().Name}: {ex.Message}");
                }
            });
        }

        /// <summary>Starts a due search off the update thread and applies a finished one to the chart list (update thread).</summary>
        private void UpdateSearch()
        {
            if (!ListFollows) return;
            if (Volatile.Read(ref pendingSearchResult) is { } result)
            {
                if (result.Generation == Volatile.Read(ref searchGeneration))
                    ListCharts(result.Rows, result.Query, result.Sort, keepView: true);
                // Cleared once applied, so a visual snapshot counts the search as pending until the list shows it (ReportPendingWork).
                Interlocked.CompareExchange(ref pendingSearchResult, null, result);
            }

            // A library that is still being read is searched like any other; only before its first songs is there nothing to do.
            if (double.IsNaN(searchDueMs) || NowMs() < searchDueMs || (libraryLoading && loadedBeatmaps.Count == 0)) return;
            if (searchTask != null && !searchTask.IsCompleted) return;

            searchDueMs = double.NaN;
            string query = searchQuery;
            var sort = searchSort;
            var library = loadedBeatmaps;
            KeymodeKey? activeKeymode = keymodeTabs.ActiveKeymode;
            var layouts = keymodeTabs.Choices;
            int generation = Volatile.Read(ref searchGeneration);
            searchTask = Task.Run(() =>
            {
                try
                {
                    var context = new SearchContext { DateAddedOf = dateAdded.Get, RatingOf = d => shownRatings.Of(d).SearchValue };
                    // The rows too, which are as many as the charts found.
                    var rows = RowsOf(ChartSearch.Run(query, sort, library, context, activeKeymode, layouts));
                    Interlocked.Exchange(ref pendingSearchResult, new SearchAnswer(query, sort, generation, rows));
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException)
                {
                    Console.WriteLine($"[WARN] ERR_SEARCH_FAILED: '{query}': {ex.Message}");
                }
            });
        }

        /// <summary>
        /// The skip-intro button, centred above the keyboard where the break notice also appears (Rhythm Typer puts it just
        /// below the centre, but OpenRT's keyboard sits there); wide enough for its label at the HUD's text size.
        /// </summary>
        private RectangleF SkipButtonRect() => new(renderer.ViewportWidth / 2f - 150f, renderer.ViewportHeight * 0.3f, 300f, 46f);

        /// <summary>Jumps to the skip target while the intro skip is on offer (update thread); false when there is nothing to skip.</summary>
        private bool TrySkipIntro()
        {
            var marks = gameplayMarks;
            // Skipping would start a play whose sounds are still loading.
            if (awaitingSounds || marks?.SkipTarget is not TimeSpan skipTarget || !double.IsNaN(marks.SkippedAtWallMs)) return false;
            double target = skipTarget.TotalMilliseconds;
            if (masterClock.CurrentTime >= target) return false;
            if (leadIn != null) leadIn.StartAt(target);
            else if (currentTrack != null) currentTrack.CurrentTime = target;
            gameplayMarks = marks with { SkippedAtWallMs = NowMs() };
            return true;
        }

        private static bool HasAdjustableChartIdentity(BeatmapDifficulty? difficulty) =>
            difficulty is { HasNoIdentity: false } && ChartStateStore.NormalizeChartHash(difficulty.ChartHash) != null;

        /// <summary>Returns the cached per-difficulty local audio offset in milliseconds, or 0 when absent or unhashed.</summary>
        internal int GetLocalBeatmapOffsetMs(BeatmapDifficulty? difficulty)
        {
            if (difficulty == null || difficulty.HasNoIdentity) return 0;
            string? normalized = ChartStateStore.NormalizeChartHash(difficulty.ChartHash);
            if (normalized == null) return 0;
            lock (chartAudioOffsetsLock)
                return chartAudioOffsets.TryGetValue(normalized, out int offset) ? offset : 0;
        }

        /// <summary>Updates the cached per-difficulty local audio offset and persists it asynchronously via the write queue.</summary>
        internal int SetLocalBeatmapOffsetMs(BeatmapDifficulty? difficulty, int offsetMs)
        {
            if (difficulty == null || difficulty.HasNoIdentity) return 0;
            string? normalized = ChartStateStore.NormalizeChartHash(difficulty.ChartHash);
            if (normalized == null) return 0;
            int clamped = ChartStateStore.ClampAudioOffset(offsetMs);
            lock (chartAudioOffsetsLock)
            {
                if (clamped == 0) chartAudioOffsets.Remove(normalized);
                else chartAudioOffsets[normalized] = clamped;
            }
            if (chartStateStore != null && !chartStateStore.TrySetAudioOffset(normalized, clamped))
                Console.WriteLine($"[WARN] ERR_CHART_STATE_SAVE_FAILED: failed to queue local audio offset ({clamped} ms).");
            return clamped;
        }

        internal bool CanAdjustCurrentChartOffset =>
            !IsWatchingReplay && !viewingSyntheticChart && HasAdjustableChartIdentity(currentDifficulty);

        internal bool CanMutateActivePlayOffsetNow(int? proposedTotalOffsetMs = null)
        {
            if (!CanAdjustCurrentChartOffset || playFirstObjectMs is not double firstMs)
                return false;
            if (activeGameMode is VsrgGameMode vsrg ? vsrg.IsAutoplay : autoplay.IsEnabled)
                return false;
            if (replayRecorder.IsRecording && (replayRecorder.EventCount > 0 || replayRecorder.TypingCount > 0))
                return false;
            bool hasJudgments = activeGameMode is VsrgGameMode vsrgMode
                ? (vsrgMode.JudgeSession?.GetCurrentSummary().TotalJudged ?? 0) > 0
                : scoreProcessor.Judgments.Count > 0;
            if (hasJudgments)
                return false;
            double rate = activeReplayPlayer?.PlaybackRate ?? masterClock.Rate;
            double cutoffMs = firstMs - Math.Max(scoreProcessor.WindowMiss, 250.0) - 250.0;
            double judgedMs = masterClock.CurrentTime - InputTiming.JudgementOffset(playAudioOffsetMs, rate);
            if (judgedMs >= cutoffMs)
                return false;
            if (proposedTotalOffsetMs is int proposedOffset)
            {
                double proposedJudgedMs = masterClock.CurrentTime - InputTiming.JudgementOffset(proposedOffset, rate);
                if (proposedJudgedMs >= cutoffMs)
                    return false;
            }
            return true;
        }

        internal const double ManiaScrollSpeedFineStepPxPerSec = 5.0;
        internal const int TypingApproachTimeStepMs = 50;
        internal const int TypingApproachTimeFineStepMs = 10;

        internal GameplayAdjustmentOsdState GameplayAdjustmentOsd => gameplayAdjustmentOsd;
        internal GameplayAdjustmentSnapshot? CurrentGameplayAdjustmentSnapshot => gameplayAdjustmentSnapshot;

        private bool IsCurrentPlayAutoplay =>
            activeGameMode is VsrgGameMode vsrg ? vsrg.IsAutoplay : autoplay.IsEnabled;

        private bool IsTypingSectionActiveNow()
        {
            if (activeGameMode is VsrgGameMode) return false;
            double rate = activeReplayPlayer?.PlaybackRate ?? masterClock.Rate;
            double judgedMs = masterClock.CurrentTime - InputTiming.JudgementOffset(playAudioOffsetMs, rate);
            return playfield.Typing.Free.IsOpen || playfield.Typing.IsActive(judgedMs);
        }

        private void ShowGameplayAdjustment(
            GameplayAdjustmentKind kind,
            double value,
            GameplayAdjustmentNotice notice,
            int? secondaryOffsetMs = null)
        {
            double nowMs = NowMs();
            gameplayAdjustmentOsd.Show(kind, value, notice, nowMs, secondaryOffsetMs);
            gameplayAdjustmentSnapshot = gameplayAdjustmentOsd.Snapshot(nowMs);
        }

        private void ClearGameplayAdjustmentOsd()
        {
            gameplayAdjustmentOsd.Clear();
            gameplayAdjustmentSnapshot = null;
        }

        private void ShowPostCutoffOffsetNotice(Key? key)
        {
            if (currentScreen != ScreenState.Gameplay || paused || !CanAdjustCurrentChartOffset || IsCurrentPlayAutoplay)
                return;
            if (IsTypingSectionActiveNow())
                return;
            if (key is Key pressedKey && activeGameMode is VsrgGameMode vsrg
                && vsrg.KeybindMap?.TryResolveColumn(pressedKey, out _) == true)
                return;
            ShowGameplayAdjustment(
                GameplayAdjustmentKind.LocalOffset,
                GetLocalBeatmapOffsetMs(currentDifficulty),
                GameplayAdjustmentNotice.PauseToAdjust);
        }

        internal bool TryAdjustGameplayScrollSpeed(int direction, bool fine = false)
        {
            if (direction == 0 || currentScreen != ScreenState.Gameplay || paused) return false;
            int sign = Math.Sign(direction);
            if (activeGameMode is VsrgGameMode vsrg)
            {
                KeymodeKey keymode = vsrg.Keymode;
                double step = fine ? ManiaScrollSpeedFineStepPxPerSec : VsrgSettings.ScrollSpeedStep;
                bool hasOverride = vsrgSettings.GetProfile(keymode)?.ScrollSpeedPxPerSec.HasValue == true;
                double current = vsrgSettings.Resolve(keymode).ScrollSpeedPxPerSec;
                double next = VsrgSettings.ClampScrollSpeed(current + sign * step);
                if (hasOverride)
                    vsrgSettings.SetProfileScrollSpeed(keymode, next);
                else
                    vsrgSettings.ScrollSpeed.Value = next;
                double applied = vsrgSettings.Resolve(keymode).ScrollSpeedPxPerSec;
                vsrg.VsrgPlayfield.ScrollPixelsPerSecond = applied;
                ShowGameplayAdjustment(GameplayAdjustmentKind.ScrollSpeed, applied, GameplayAdjustmentNotice.None);
                return true;
            }

            int approachStep = fine ? TypingApproachTimeFineStepMs : TypingApproachTimeStepMs;
            // Faster (+1) shortens approach time; slower (-1) lengthens approach time.
            int nextApproach = Math.Clamp(
                skinManager.ApproachTimeMs.Value - sign * approachStep,
                skinManager.ApproachTimeMs.MinValue,
                skinManager.ApproachTimeMs.MaxValue);
            skinManager.ApproachTimeMs.Value = nextApproach;
            ShowGameplayAdjustment(GameplayAdjustmentKind.ApproachTime, skinManager.ApproachTimeMs.Value, GameplayAdjustmentNotice.None);
            return true;
        }

        internal bool CanAdjustGameplayBeatmapOffsetNow() =>
            currentScreen == ScreenState.Gameplay
            && !paused
            && CanMutateActivePlayOffsetNow();

        internal bool TryAdjustGameplayBeatmapOffset(int deltaMs, Key? key = null)
        {
            if (!CanAdjustGameplayBeatmapOffsetNow())
            {
                ShowPostCutoffOffsetNotice(key);
                return false;
            }
            ApplyLocalBeatmapOffsetChange(playLocalAudioOffsetMs + deltaMs, showGameplayHud: true);
            return true;
        }

        internal bool TryResetGameplayBeatmapOffset()
        {
            if (!CanAdjustGameplayBeatmapOffsetNow())
            {
                ShowPostCutoffOffsetNotice(key: null);
                return false;
            }
            ApplyLocalBeatmapOffsetChange(0, showGameplayHud: true);
            return true;
        }

        internal void AdjustPauseBeatmapOffset(int deltaMs)
        {
            if (!paused || !pauseMenu.ShowLocalOffset || !CanAdjustCurrentChartOffset) return;
            int clamped = ApplyLocalBeatmapOffsetChange(GetLocalBeatmapOffsetMs(currentDifficulty) + deltaMs, showGameplayHud: false);
            pauseMenu.SetLocalOffset(clamped);
        }

        internal void ResetPauseBeatmapOffset()
        {
            if (!paused || !pauseMenu.ShowLocalOffset || !CanAdjustCurrentChartOffset) return;
            int before = GetLocalBeatmapOffsetMs(currentDifficulty);
            int clamped = ApplyLocalBeatmapOffsetChange(0, showGameplayHud: false);
            pauseMenu.SetLocalOffset(clamped);
            MenuClick.AskIf(clamped != before);
        }

        private BeatmapDifficulty? SelectedSongSelectDifficulty() =>
            highlighted?.Difficulty ?? chartList.SelectedDifficulty ?? currentDifficulty;

        private bool IsFineOffsetModifierHeld() =>
            currentInputModifiers.HasFlag(ModifierKeys.Alt) || currentInputModifiers.HasFlag(ModifierKeys.Shift);

        internal bool AdjustSelectedSongSelectOffset(int deltaMs)
        {
            var diff = SelectedSongSelectDifficulty();
            if (!HasAdjustableChartIdentity(diff)) return false;
            SetLocalBeatmapOffsetMs(diff, GetLocalBeatmapOffsetMs(diff) + deltaMs);
            return true;
        }

        internal bool ResetSelectedSongSelectOffset()
        {
            var diff = SelectedSongSelectDifficulty();
            if (!HasAdjustableChartIdentity(diff)) return false;
            int before = GetLocalBeatmapOffsetMs(diff);
            int clamped = SetLocalBeatmapOffsetMs(diff, 0);
            MenuClick.AskIf(clamped != before);
            return true;
        }

        internal int ApplyLocalBeatmapOffsetChange(int newLocalOffsetMs, bool showGameplayHud)
        {
            if (!CanAdjustCurrentChartOffset) return 0;
            int clamped = SetLocalBeatmapOffsetMs(currentDifficulty, newLocalOffsetMs);
            int proposedTotalOffsetMs = playGlobalAudioOffsetMs + clamped;
            if (!CanMutateActivePlayOffsetNow(proposedTotalOffsetMs))
            {
                if (showGameplayHud)
                    ShowGameplayAdjustment(GameplayAdjustmentKind.LocalOffset, clamped, GameplayAdjustmentNotice.AppliesNextPlay);
                return clamped;
            }

            playLocalAudioOffsetMs = clamped;
            playAudioOffsetMs = proposedTotalOffsetMs;
            if (activeGameMode is VsrgGameMode vsrg)
                vsrg.UpdateSessionAudioOffset(playAudioOffsetMs, skinManager.VisualOffset.Value);
            else if (activeGameMode is TypingGameMode typing)
                typing.UpdateSessionAudioOffset(playAudioOffsetMs, playReleaseOffsetMs, skinManager.VisualOffset.Value);
            ApplyPlayOffsets();
            if (replayRecorder.IsRecording)
                replayRecorder.UpdateAudioOffset(playAudioOffsetMs);
            var activeDiff = activeGameMode is VsrgGameMode vsrgMode ? vsrgMode.ActiveDifficulty ?? currentDifficulty : currentDifficulty;
            if (activeDiff != null && GameplayTimeline.EndOf(activeDiff.Notes, activeDiff.TypingSections) is TimeSpan end)
                playEndMs = end.TotalMilliseconds + WaitAfterLastObjectMs();
            if (showGameplayHud)
            {
                int? totalOffsetMs = playGlobalAudioOffsetMs != 0 ? playAudioOffsetMs : null;
                ShowGameplayAdjustment(GameplayAdjustmentKind.LocalOffset, clamped, GameplayAdjustmentNotice.None, totalOffsetMs);
            }
            return clamped;
        }

        /// <summary>
        /// Draws the unified live gameplay adjustment OSD (scroll speed, approach time, and local beatmap offset)
        /// on the 1080p-scaled canvas over gameplay (draw thread).
        /// </summary>
        private void DrawGameplayAdjustmentOsd()
        {
            if (paused || settingsOpen || settingsSidebarOpen) return;
            var snapshot = gameplayAdjustmentSnapshot;
            if (snapshot is not { } active || active.Opacity <= 0.001f) return;

            float scale = VolumeControlLayout.CanvasScale(renderer.ViewportWidth, renderer.ViewportHeight);
            float width = renderer.ViewportWidth / scale;
            float height = renderer.ViewportHeight / scale;
            float? avoidTopReceptorCanvas = null;
            if (activeGameMode is VsrgGameMode vsrg && vsrg.VsrgPlayfield.Upscroll)
            {
                var layout = vsrg.VsrgPlayfield.Layout;
                avoidTopReceptorCanvas = (layout.ReceptorY - layout.NoteExtent * 0.5f) / scale;
            }

            renderer.SetVirtualViewport(width, height);
            renderer.Opacity = active.Opacity;
            try
            {
                GameplayAdjustmentOsdView.Draw(new UiPainter(renderer, ToastSkin(renderer)), width, height, active, avoidTopReceptorCanvas);
            }
            finally
            {
                renderer.Opacity = 1f;
                renderer.ResetViewport();
            }
        }

        /// <summary>
        /// The skip-intro button and the break notice over gameplay, with Rhythm Typer's fades:
        /// the button fades in over the first 5% of the intro and out over its last 10%, or within 200 ms of a skip; a break
        /// fades in and out over 500 ms.
        /// </summary>
        private void DrawGameplayMarks(SkinData skin)
        {
            var accent = skin.Colors.Accent;
            var marks = gameplayMarks;
            if (marks == null) return;
            double time = Volatile.Read(ref gameplayTimeMs);

            if (marks.SkipTarget is TimeSpan skipTarget && skipTarget > TimeSpan.Zero)
            {
                double target = skipTarget.TotalMilliseconds;
                double progress = Math.Min(time / target, 1.0);
                double alpha = Math.Min(20.0 * progress, 1.0);
                if (progress > 0.9) alpha = Math.Min(alpha, (1.0 - progress) / 0.1);
                if (!double.IsNaN(marks.SkippedAtWallMs)) alpha = 1.0 - (NowMs() - marks.SkippedAtWallMs) / 200.0;
                if (alpha > 0.01)
                {
                    float a = (float)Math.Min(alpha, 1.0);
                    var r = SkipButtonRect();
                    renderer.DrawCard(Quad.FromRectangle(r.X, r.Y, r.Width, r.Height), new Colour4(0.04f, 0.05f, 0.09f, 0.85f * a), accent.MultiplyAlpha(0.9f * a), 8f, 1.5f);
                    // Whole seconds keep the countdown to a handful of cached label textures.
                    int seconds = (int)Math.Ceiling(Math.Max(0.0, target - time) / 1000.0);
                    var label = renderer.FontAtlas.GetOrCreateText(Texts.Play.JumpToNotes(seconds), 13f, true);
                    renderer.DrawTexturedQuad(label.Texture, Quad.FromRectangle(r.X + (r.Width - label.Width) / 2f, r.Y + (r.Height - label.Height) / 2f - 3f, label.Width, label.Height), Colour4.White.MultiplyAlpha(a));
                    float filled = (float)Math.Clamp(1.0 - Math.Max(0.0, progress), 0.0, 1.0);
                    renderer.DrawQuad(Quad.FromRectangle(r.X + 8f, r.Bottom - 7f, (r.Width - 16f) * filled, 3f), accent.MultiplyAlpha(a));
                }
            }

            foreach (var range in marks.Breaks)
            {
                double breakStart = range.Start.TotalMilliseconds, breakEnd = range.End.TotalMilliseconds;
                if (time < breakStart || time > breakEnd) continue;
                float a = (float)Math.Clamp(Math.Min((time - breakStart) / 500.0, (breakEnd - time) / 500.0), 0.0, 1.0);
                float width = 260f, height = 64f;
                float x = (renderer.ViewportWidth - width) / 2f, y = renderer.ViewportHeight * 0.3f;
                renderer.DrawCard(Quad.FromRectangle(x, y, width, height), new Colour4(0.04f, 0.05f, 0.09f, 0.8f * a), accent.MultiplyAlpha(0.6f * a), 8f, 1.5f);
                int seconds = (int)Math.Ceiling((breakEnd - time) / 1000.0);
                var label = renderer.FontAtlas.GetOrCreateText(Texts.Play.RestCountdown(seconds), 16f, true);
                renderer.DrawTexturedQuad(label.Texture, Quad.FromRectangle(x + (width - label.Width) / 2f, y + 12f, label.Width, label.Height), Colour4.White.MultiplyAlpha(a));
                float left = (float)((breakEnd - time) / (breakEnd - breakStart));
                renderer.DrawQuad(Quad.FromRectangle(x + 16f, y + height - 14f, (width - 32f) * left, 4f), accent.MultiplyAlpha(a));
                break;
            }
        }

        /// <summary>
        /// What lies over the play (draw thread, 1920x1080 canvas): the pause menu over a dimmed screen while paused, otherwise
        /// the hold meter of the key being held, with quick retry also dimming the screen in step with it. With no key held,
        /// or while the settings are about to open over the play, only the black of a retry that waits for its sounds is drawn,
        /// and no theme is looked up.
        /// </summary>
        private void DrawPlayOverlays()
        {
            DrawRetryUnderOverlays();
            if (skinGallery is not { } gallery) return;
            // Read before the flag, which is set before the pause: a pause seen here is never seen without it.
            bool isPaused = paused;
            if (settingsOverPlay) return;
            var held = isPaused ? null : playHolds.Strongest(HoldClockMs(NowMs()));
            if (!isPaused && held is null) return;

            var images = gallery.Images(renderer);
            var theme = gallery.Theme()(songSelectScreen.ThemeChart(currentBeatmapSet, currentDifficulty, images));
            var (scale, _, offsetY) = VeldridRenderer.Letterbox(renderer.ViewportWidth, renderer.ViewportHeight, ResultsCanvasWidth, ResultsCanvasHeight);
            renderer.SetVirtualViewport(ResultsCanvasWidth, ResultsCanvasHeight);
            var p = new UiPainter(renderer, theme, images);
            if (isPaused)
            {
                pauseMenu.PaintOver(p, focusVisibility.Visible);
            }
            else if (held is { } meter)
            {
                if (meter.Action == HoldAction.Retry)
                {
                    heldBlack = RetryLook.Of(new RetryState(RetryPhase.Held, meter.Progress)).Black;
                    p.FillScreen(new Colour4(0f, 0f, 0f, heldBlack));
                }
                HoldMeterView.Paint(p, meter.Action, meter.Progress, HoldMeterView.CentreYFor(scale, offsetY));
            }
            renderer.ResetViewport();
        }

        private readonly TypingBoxView typingBoxes = new();

        // Caps Lock is sampled where the window's events are pumped and read by the draw thread. The source is a seam: the
        // visual snapshots swap it for a fixed answer instead of the real keyboard.
        private volatile Func<bool> capsLockSource = CapsLockIndicator.IsCapsLockOn;
        private volatile bool capsLockOn;

        /// <summary>
        /// Effective background image opacity after adding the storyboard's <c>dim</c> channel (0..1) on top of the
        /// player's background dim (0..100). Strictly darkens and never brightens past the player's dim (<c>docs/formats/ortb.md</c>).
        /// </summary>
        public static float ComputeEffectiveBackgroundAlpha(double playerDimPercent, float storyboardDim)
        {
            double clampedPlayer = Math.Clamp(playerDimPercent, 0.0, 100.0);
            double clampedExtra = Math.Clamp(storyboardDim, 0f, 1f) * 100.0;
            return BackgroundBlend.ImageAlpha(Math.Clamp(clampedPlayer + clampedExtra, clampedPlayer, 100.0));
        }

        private void DrawStoryboardBackground(Texture2D? wallpaper, Quad wallpaperArea, in OrtbBackgroundState bg)
        {
            float extraDim = Math.Clamp(bg.Dim, 0f, 1f);
            if (extraDim > 0f)
                renderer.DrawQuad(wallpaperArea, new Colour4(0f, 0f, 0f, extraDim));

            if (wallpaper == null || bg.Scale == 0f)
                return;

            float alpha = ComputeEffectiveBackgroundAlpha(skinManager.BackgroundDim.Value, bg.Dim);
            Colour4 bgColour = bg.Color.ResolveTint().MultiplyAlpha(alpha);
            if (bgColour.A <= 0f)
                return;

            Matrix3x2 bgCanvas = StoryboardRenderer.BuildBackgroundMatrix(in bg);
            bool pushed = false;
            if (!bgCanvas.IsIdentity)
            {
                float vpW = renderer.ViewportWidth, vpH = renderer.ViewportHeight;
                float canvasScale = Math.Min(vpW / StoryboardRenderer.CanvasWidth, vpH / StoryboardRenderer.CanvasHeight);
                if (canvasScale <= 0.001f) canvasScale = 1f;
                float canvasX = (vpW - StoryboardRenderer.CanvasWidth * canvasScale) * 0.5f;
                float canvasY = (vpH - StoryboardRenderer.CanvasHeight * canvasScale) * 0.5f;
                Matrix3x2 cToW = Matrix3x2.CreateScale(canvasScale) * Matrix3x2.CreateTranslation(canvasX, canvasY);
                Matrix3x2 wToC = Matrix3x2.CreateTranslation(-canvasX, -canvasY) * Matrix3x2.CreateScale(1f / canvasScale);
                renderer.PushTransform(wToC * bgCanvas * cToW);
                pushed = true;
            }
            try
            {
                renderer.DrawTexturedQuad(wallpaper, wallpaperArea, bgColour);
            }
            finally
            {
                if (pushed) renderer.PopTransform();
            }
        }

        /// <summary>
        /// The typing sections' boxes and judgments, and the free typing box while it is open, over the playfield, on the
        /// 1920x1080 canvas in the UI theme of the chart's art. Nothing is drawn, and no theme is looked up, for a chart without
        /// typing sections while the free typing box is closed.
        /// </summary>
        private void DrawTypingSections(StoryboardRenderer? sbRenderer = null, StoryboardFrameState? sbState = null, bool manageViewport = true)
        {
            typingBoxes.ForgetWidth();
            var sections = playfield.Typing.Sections;
            var freeTyping = playfield.Typing.Free.State;
            if ((sections.Count == 0 && !freeTyping.IsOpen) || playfield.IsClockPending || skinGallery == null) return;

            var gallery = skinGallery;
            // Looked up only when a box has something to show or warm: the theme costs a lock and copies.
            UiSkin ThemeOfChart()
            {
                var images = gallery.Images(renderer);
                return gallery.Theme()(songSelectScreen.ThemeChart(currentBeatmapSet, currentDifficulty, images));
            }
            double rate = playfield.PlaybackRate;
            if (manageViewport) renderer.SetVirtualViewport(ResultsCanvasWidth, ResultsCanvasHeight);
            float keyboardTop = playfield.Keyboard.TryGetCanvasReachTop(out float top) ? top : TypingBoxLayout.DefaultKeyboardTop;
            // Read once, so the boxes and the note judgment they are compared with belong to the same moment.
            double renderMs = playfield.RenderTimeMs;
            Func<int, ResolvedTypingStyle?>? styleOf = sbRenderer != null ? idx => sbRenderer.ResolveTypingStyle(idx) : null;
            typingBoxes.Draw(renderer, ThemeOfChart, skinManager.CurrentSkin.Value.Colors, keyboardTop, sections, renderMs, skinManager.TypingFadeMs.Value * rate, rate,
                skinManager.ShowMarvelousJudgments.Value, skinManager.HidePerfectJudgments.Value, playfield.LatestNoteJudgmentAtOrBefore(renderMs),
                skinManager.ShowCapsLockIndicator.Value, capsLockOn,
                styleOf, sbState?.TypingSections, sbRenderer?.Assets,
                officialJudgmentColours: playfield.UsesOfficialJudgmentColours,
                officialRt: scoreProcessor.ActiveOfficialRtMode);
            typingBoxes.DrawFree(renderer, ThemeOfChart, skinManager.CurrentSkin.Value.Colors, keyboardTop, freeTyping);
            if (manageViewport) renderer.ResetViewport();
        }

        /// <summary>Refreshes the readout's text (draw thread) at most every <see cref="ReadoutRefreshMs"/>, releasing the old texture.</summary>
        private void UpdateReadout()
        {
            bool metrics = skinManager.ShowThreadMetrics.Value;
            bool shown = metrics || skinManager.ShowFps.Value;
            long now = Stopwatch.GetTimestamp();
            // Decided before the text is built: a frame that changes nothing allocates nothing.
            bool due = Stopwatch.GetElapsedTime(readoutUpdatedTicks, now).TotalMilliseconds >= ReadoutRefreshMs;
            if (shown ? readoutGlyph != null && metrics == readoutHasMetrics && !due : readoutGlyph == null) return;

            string text = !shown ? ""
                : metrics ? Texts.Common.ThreadReadout(
                    $"{threadRunner.UpdateThread.CurrentHz:F0}", $"{threadRunner.UpdateThread.FrameTimeMs:F1}",
                    $"{frameRate.FramesPerSecond:F0}", $"{frameRate.FrameTimeMs:F1}")
                : Texts.Common.FrameRate($"{frameRate.FramesPerSecond:F0}", $"{frameRate.FrameTimeMs:F1}");
            readoutUpdatedTicks = now;
            readoutHasMetrics = metrics;
            if (readoutGlyph != null && text == readoutText) return;

            if (readoutGlyph != null) renderer.TextureManager.Release(readoutGlyph.Texture);
            readoutGlyph = shown ? renderer.FontAtlas.CreateText(text, 11f, true) : null;
            readoutText = text;
        }

        /// <summary>
        /// The readout at the bottom right: in song select just above the kit footer (its key hints and chart count),
        /// elsewhere in the window's corner.
        /// </summary>
        private void DrawReadout(SkinData skin)
        {
            if (readoutGlyph == null) return;
            float width = readoutGlyph.Width + 16, height = readoutGlyph.Height + 8;
            // The kit footer is the 30 px hints row inside the default skin's 40 px margin; 6 px more clears it. The settings
            // screen's panel runs down to the footer, so the readout stays in the margin below it and clear of the footer's
            // count at the right edge.
            float scale = VeldridRenderer.Letterbox(renderer.ViewportWidth, renderer.ViewportHeight, SongSelectScreen.CanvasWidth, SongSelectScreen.CanvasHeight).Scale;
            float lift = ReadoutLift(scale);
            // Over a play the settings page ends far left of the readout.
            bool overPage = settingsOpen && (currentScreen != ScreenState.Gameplay || skinEditorOpen);
            float right = renderer.ViewportWidth - 12 - (overPage || IsRulesetOverlayOpen ? 170f * scale : 0f);
            float centreY = renderer.ViewportHeight - 8 - height / 2f - lift;
            renderer.DrawCard(Quad.FromRectangle(right - width, centreY - height / 2f, width, height), new Colour4(0.04f, 0.05f, 0.09f, 0.85f), new Colour4(0.2f, 0.25f, 0.38f, 0.6f), 4f);
            var colour = skinManager.ShowThreadMetrics.Value ? skin.Colors.Accent : new Colour4(0.85f, 0.85f, 0.9f, 0.9f);
            renderer.DrawTexturedQuad(readoutGlyph.Texture, Quad.FromRectangle(right - width + 8, centreY - readoutGlyph.Height / 2f, readoutGlyph.Width, readoutGlyph.Height), colour);
        }

        /// <summary>How far (window pixels) the readout, and the toasts above it, are lifted off the bottom edge.</summary>
        // The panels of the music screen, the page of maps and the profile page reach to the foot of the window, so the readout stays in the corner there.
        private float ReadoutLift(float scale) => currentScreen == ScreenState.SongSelect && !settingsOpen && !IsRulesetOverlayOpen && !IsProfileOpen && musicScreen?.IsOpen != true && !IsGetMapsOpen ? 76f * scale : 0f;

        /// <summary>
        /// The space (1080p units) at the window's bottom edge that toasts leave free: the readout when it is drawn, and the
        /// kit footer in song select.
        /// </summary>
        private float ToastReservedBottom()
        {
            float scale = VeldridRenderer.Letterbox(renderer.ViewportWidth, renderer.ViewportHeight, SongSelectScreen.CanvasWidth, SongSelectScreen.CanvasHeight).Scale;
            float readout = readoutGlyph != null && currentScreen != ScreenState.Results ? 8f + readoutGlyph.Height + 8f : 0f;
            return (ReadoutLift(scale) + readout) / scale;
        }

        /// <summary>The kit skin toasts are drawn in: the one the settings and song select screens use, or the built-in skin before the gallery exists.</summary>
        private UiSkin ToastSkin(VeldridRenderer toastRenderer)
        {
            if (skinGallery == null) return fallbackToastSkin ??= UiSkin.CreateDefault();
            var images = skinGallery.Images(toastRenderer);
            return skinGallery.Theme()(songSelectScreen.ThemeChart(currentBeatmapSet, currentDifficulty, images));
        }

        /// <summary>
        /// Draws the volume control over the frame on the canvas the toasts use (the window in 1080p units, see
        /// <see cref="VolumeControlLayout"/>), faded by <paramref name="control"/>'s opacity (draw thread).
        /// </summary>
        private void DrawVolumeControl(VolumeControlSnapshot control)
        {
            float scale = VolumeControlLayout.CanvasScale(renderer.ViewportWidth, renderer.ViewportHeight);
            float width = renderer.ViewportWidth / scale, height = renderer.ViewportHeight / scale;
            renderer.SetVirtualViewport(width, height);
            renderer.Opacity = control.Opacity;
            try
            {
                VolumeControlView.Draw(new UiPainter(renderer, ToastSkin(renderer)), height, control,
                    VolumeControlLayout.CardLeft(width, IsMenuRailShown));
            }
            finally
            {
                renderer.Opacity = 1f;
                renderer.ResetViewport();
            }
        }

        /// <summary>
        /// Restores the saved settings and saves them as they change. The skin comes first, because choosing a skin resets
        /// the values it carries (shape, key size and so on), which the saved values then override.
        /// </summary>
        private void BindSettings()
        {
            settings = OpenSettingsStore();
            SettingsMigrations.Apply(settings);
            vsrgSettings.BindTo(settings);
            var s = skinManager;

            var activeSkin = new Bindable<string>(s.CurrentSkin.Value.Name);
            settings.Bind("skin.active", activeSkin);
            if (activeSkin.Value != s.CurrentSkin.Value.Name && s.AvailableSkinNames.Contains(activeSkin.Value))
                s.SelectSkin(activeSkin.Value);
            s.CurrentSkin.ValueChanged += e => activeSkin.Value = e.NewValue.Name;

            if (!string.IsNullOrWhiteSpace(vsrgSettings.ActiveSkin.Value)
                && s.AvailableVsrgSkinNames.Contains(vsrgSettings.ActiveSkin.Value, StringComparer.OrdinalIgnoreCase))
            {
                s.SelectVsrgSkin(vsrgSettings.ActiveSkin.Value);
            }
            vsrgSettings.ActiveSkin.ValueChanged += e =>
            {
                if (!string.IsNullOrWhiteSpace(e.NewValue)
                    && !string.Equals(s.CurrentVsrgSkin.Value.Name, e.NewValue, StringComparison.OrdinalIgnoreCase))
                {
                    s.SelectVsrgSkin(e.NewValue);
                }
            };
            s.CurrentVsrgSkin.ValueChanged += e =>
            {
                if (!applyingKeymodeVsrgSkin
                    && !string.IsNullOrWhiteSpace(e.NewValue.Name)
                    && !string.Equals(vsrgSettings.ActiveSkin.Value, e.NewValue.Name, StringComparison.OrdinalIgnoreCase))
                {
                    vsrgSettings.ActiveSkin.Value = e.NewValue.Name;
                }
            };
            vsrgSettings.Changed += RefreshRulesetChoice;
            RefreshSongSelectRulesetSnapshot();

            settings.Bind("skin.keySize", s.KeySize);
            settings.Bind("skin.keySpacing", s.KeySpacing);
            settings.Bind("skin.rowSpacing", s.RowSpacing);
            settings.Bind("skin.offsetX", s.OffsetX);
            settings.Bind("skin.offsetY", s.OffsetY);
            settings.Bind("skin.split", s.Split);
            settings.Bind("skin.keyLabelSize", s.KeyLabelSize);
            settings.Bind("skin.layout", s.Layout);
            settings.Bind("layouts.custom", s.CustomLayouts);
            settings.Bind("skin.shape", s.ShapeType);
            settings.Bind("gameplay.approachTimeMs", s.ApproachTimeMs);
            settings.Bind("gameplay.noteOpacity", s.NoteOpacity);
            settings.Bind("gameplay.particles", s.ParticlesEnabled);
            settings.Bind("gameplay.keyPressAnimation", s.KeyPressAnimation);
            settings.Bind("gameplay.reverseApproach", s.ReverseApproachCircles);
            settings.Bind("gameplay.mixedApproach", s.MixedApproach);
            settings.Bind("gameplay.combinedApproach", s.CombinedApproach);
            settings.Bind("gameplay.approachStartScale", s.ApproachStartScale);
            settings.Bind("gameplay.approachEasing", s.ApproachEasing);
            settings.Bind("gameplay.noteFadeInMs", s.NoteFadeInMs);
            settings.Bind("gameplay.noteFadeOutMs", s.NoteFadeOutMs);
            settings.Bind("gameplay.typingFadeMs", s.TypingFadeMs);
            settings.Bind("gameplay.capsLockIndicator", s.ShowCapsLockIndicator);
            settings.Bind("gameplay.freeTypingKey", s.FreeTypingKey);
            settings.Bind("gameplay.hiddenApproach", s.HiddenApproach);
            settings.Bind("gameplay.hiddenFadePoint", s.HiddenFadePoint);
            settings.Bind("gameplay.judgmentPosition", s.JudgmentPosition);
            settings.Bind("gameplay.judgmentSize", s.JudgmentSize);
            settings.Bind("gameplay.judgmentOffsetX", s.JudgmentOffsetX);
            settings.Bind("gameplay.judgmentOffsetY", s.JudgmentOffsetY);
            settings.Bind("gameplay.hidePerfect", s.HidePerfectJudgments);
            settings.Bind("gameplay.maniaNoteColours", s.ManiaNoteColours);
            settings.Bind("gameplay.maniaHeldAgain", s.ManiaHeldAgain);
            settings.Bind("gameplay.maniaLetGoColour", s.ManiaLetGoColour);
            settings.Bind("gameplay.maniaHeldAgainColour", s.ManiaHeldAgainColour);
            settings.Bind("gameplay.snapColouring", s.SnapColoringEnabled);
            settings.Bind("gameplay.snapMode", s.SnapMode);
            settings.Bind("gameplay.holdSnapColouring", s.HoldSnapColoring);
            settings.Bind("gameplay.snapColours", s.SnapColours);
            settings.Bind("gameplay.simultaneousNotes", s.SimultaneousNotes);
            settings.Bind("gameplay.ignoreSimultaneousHolds", s.IgnoreSimultaneousHolds);
            settings.Bind("gameplay.simultaneousNoteColour", s.SimultaneousNoteColour);
            settings.Bind("gameplay.keyPressGlow", s.KeyPressGlowIntensity);
            settings.Bind("gameplay.hitGlow", s.HitGlowIntensity);
            settings.Bind("gameplay.backgroundDim", s.BackgroundDim);
            settings.Bind("gameplay.songSelectPictureDim", s.SongSelectDim);
            settings.Bind("gameplay.backgroundColour", s.BackgroundColour);
            // Not gameplay.showMarvelous: that setting was off by default and every setting is saved on any change, so a saved
            // "off" under that name is mostly no one's choice.
            settings.Bind("gameplay.marvelousShown", s.ShowMarvelousJudgments);
            // gameplay.holdToActMs (one hold time for both keys, still read by older builds) is deliberately not migrated: the file
            // saves every setting on any change, so a stored value is mostly that build's 3 s default rather than a choice.
            settings.Bind("gameplay.instantPause", s.InstantPause);
            settings.Bind("gameplay.pauseHoldMs", s.PauseHoldMs);
            settings.Bind("gameplay.retryHoldMs", s.RetryHoldMs);
            settings.Bind("gameplay.storyboardVisuals", s.StoryboardVisuals);
            settings.Bind("player.name", s.PlayerName);
            s.BindProfileId(settings);
            settings.Bind("player.avatar", s.PlayerAvatar);
            settings.Bind("scores.standardizeJ4", s.StandardizeR7Scores);
            s.PlayerName.ValueChanged += _ => InvalidateAvatarProjection();
            s.PlayerProfileId.ValueChanged += _ => { InvalidateAvatarProjection(); PlaysChanged(); };
            s.PlayerAvatar.ValueChanged += _ => InvalidateAvatarProjection();
            isR7Scores = s.StandardizeR7Scores.Value;
            songSelectScreen?.SelectScoreMode(s.StandardizeR7Scores.Value);
            s.StandardizeR7Scores.ValueChanged += e =>
            {
                isR7Scores = e.NewValue;
                songSelectScreen?.SelectScoreMode(e.NewValue);
                SetResultsR7Mode(e.NewValue);
            };
            settings.Bind("timing.audioOffset", s.AudioOffset);
            settings.Bind("timing.visualOffset", s.VisualOffset);
            settings.Bind("timing.releaseOffsetMs", s.ReleaseOffsetMs);
            settings.Bind("timing.initialDelayMs", s.InitialDelayMs);
            settings.Bind("timing.retryDelayMs", s.RetryDelayMs);
            settings.Bind("timing.rhythmJudge", s.RhythmJudgeLevel);
            s.RhythmJudgeLevel.ValueChanged += _ => RefreshSongSelectRulesetSnapshot();
            settings.Bind("display.showFps", s.ShowFps);
            settings.Bind("display.showThreadMetrics", s.ShowThreadMetrics);
            settings.Bind("display.windowMode", s.WindowMode);
            ShowTheBoundWindowMode();
            settings.Bind("display.frameLimit", s.FrameLimit);
            settings.Bind("ratings.official", s.ShowOfficialRatings);
            settings.Bind("ratings.officialSpeedScalesOd", s.OfficialRtSpeedScalesOd);
            s.OfficialRtSpeedScalesOd.ValueChanged += _ => RefreshSongSelectRulesetSnapshot();
            shownRatings.Official = s.ShowOfficialRatings.Value;
            modManager.OfficialMode = s.ShowOfficialRatings.Value;
            s.ShowOfficialRatings.ValueChanged += e =>
            {
                shownRatings.Official = e.NewValue;
                // Raises the mods' change, which hands the OD override (or none, in Rhythm Rating mode) to the shown ratings.
                modManager.OfficialMode = e.NewValue;
                RatingDisplayChanged();
                RefreshSongSelectRulesetSnapshot();
            };
            RefreshSongSelectRulesetSnapshot();
            settings.Bind("debug.checks", s.ShowDebugChecks);
            settings.Bind("ui.mode", s.InterfaceMode);
            settings.Bind("ui.skin", s.UiSkin);
            settings.Bind("ui.menuRail", s.MenuRail);
            settings.Bind("maps.showExplicit", s.ShowExplicitMaps);
            settings.Bind("ui.colourPickerMode", s.ColourPickerMode);
            s.Accent.Bind(settings);
            s.Updates.Bind(settings);
            // The volume control changes these in steps from the keyboard and the wheel.
            settings.Bind("audio.master", audioManager.MasterVolume, SettingsStore.QuickSaveDelayMs);
            settings.Bind("audio.music", audioManager.MusicVolume, SettingsStore.QuickSaveDelayMs);
            settings.Bind("audio.hitsounds", audioManager.HitsoundVolume, SettingsStore.QuickSaveDelayMs);
            settings.Bind("audio.buttons", audioManager.ButtonVolume, SettingsStore.QuickSaveDelayMs);
            settings.Bind("audio.preservePitch", audioManager.PreservePitch);
            SubscribePitchChanges();
        }

        /// <summary>Resolves a saved UI skin name against the loaded skins, falling back to <see cref="UiSkinLoader.DefaultName"/>.</summary>
        internal static string ResolveUiSkinName(string? saved, IReadOnlyList<string> available)
        {
            if (!string.IsNullOrWhiteSpace(saved))
            {
                for (int i = 0; i < available.Count; i++)
                    if (string.Equals(available[i], saved, StringComparison.Ordinal)) return available[i];
                for (int i = 0; i < available.Count; i++)
                    if (string.Equals(available[i], saved, StringComparison.OrdinalIgnoreCase)) return available[i];
            }
            return UiSkinLoader.DefaultName;
        }

        /// <summary>Applies the saved UI skin to <paramref name="gallery"/>, falling back to the default skin when missing.</summary>
        internal static void RestoreUiSkin(SkinGallery gallery, SkinManager skins)
        {
            gallery.SkinName = ResolveUiSkinName(skins.UiSkin.Value, gallery.SkinNames);
        }

        /// <summary>Selects a UI skin and records the resolved name on <paramref name="skins"/> so it persists across restarts.</summary>
        internal static void SelectUiSkin(SkinGallery gallery, SkinManager skins, string name)
        {
            string resolved = ResolveUiSkinName(name, gallery.SkinNames);
            gallery.SkinName = resolved;
            skins.UiSkin.Value = resolved;
        }

        /// <summary>Result of resolving and loading a chart's storyboard for gameplay.</summary>
        public readonly record struct GameplayStoryboardResult(
            bool HasStoryboard,
            StoryboardRenderer? Renderer,
            string? SourcePath,
            string? ChartHash,
            bool Bypassed);

        private void PrepareGameplayStoryboard(BeatmapSet set, BeatmapDifficulty diff, PlayStart start)
        {
            bool visualsEnabled = skinManager.StoryboardVisuals.Value;
            string? chartHash = NotesIdentity.Resolve(diff);

            lock (storyboardLock)
            {
                // Complete bypass when StoryboardVisuals is off: dispose any prior renderer and do zero .ortb/cache/Jint/asset work.
                if (!visualsEnabled)
                {
                    DisposeActiveStoryboardLocked();
                    var bypassed = TryLoadGameplayStoryboard(set, diff, dataRoot, storyboardVisualsEnabled: false, textureManager: null);
                    activeStoryboardHasAny = bypassed.HasStoryboard;
                    activeStoryboardChart = null;
                    playfield.StoryboardInputLog = null;
                    return;
                }

                // On retry of the same chart, reuse the compiled timeline + textures and clear only live play events.
                if (start == PlayStart.Retry && activeStoryboard != null && activeStoryboardChart is { } prepared
                    && BuildStoryboardChartData(set, diff, chartHash) is { } wanted
                    && prepared.ChartId == wanted.ChartId
                    && prepared.TimelineInput().AsSpan().SequenceEqual(wanted.TimelineInput()))
                {
                    playfield.StoryboardInputLog = activeStoryboard.InputLog;
                    playfield.ClearStoryboardInputLog();
                    return;
                }

                DisposeActiveStoryboardLocked();
                var loaded = TryLoadGameplayStoryboard(set, diff, dataRoot, storyboardVisualsEnabled: true, renderer?.TextureManager);
                activeStoryboardHasAny = loaded.HasStoryboard;
                activeStoryboardChart = loaded.Renderer == null ? null : BuildStoryboardChartData(set, diff, chartHash);
                Volatile.Write(ref activeStoryboard, loaded.Renderer);
                playfield.StoryboardInputLog = loaded.Renderer?.InputLog;
            }
        }

        private void DisposeActiveStoryboard()
        {
            lock (storyboardLock)
            {
                DisposeActiveStoryboardLocked();
            }
        }

        private void DisposeActiveStoryboardLocked()
        {
            var existing = Interlocked.Exchange(ref activeStoryboard, null);
            activeStoryboardChart = null;
            activeStoryboardHasAny = false;
            if (playfield != null)
                playfield.StoryboardInputLog = null;
            typingBoxes.ReleaseStoryboardGlyphs(renderer?.TextureManager);
            existing?.Dispose();
        }

        /// <summary>
        /// Resolves and loads a chart's storyboard from embedded <c>.ortm</c> <c>storyboard/</c> or a matching standalone
        /// <c>.ortb</c> package. When <paramref name="storyboardVisualsEnabled"/> is <see langword="false"/>, performs a
        /// complete bypass without reading any <c>.ortb</c>, cache, script, or asset (<c>docs/formats/ortb.md</c>).
        /// <paramref name="listFolder"/> lists the files of the Storyboards folder; null reads the disk.
        /// </summary>
        public static GameplayStoryboardResult TryLoadGameplayStoryboard(
            BeatmapSet set,
            BeatmapDifficulty diff,
            string dataRoot,
            bool storyboardVisualsEnabled,
            TextureManager? textureManager,
            OpenRT.Graphics.Fonts.TextLayout? textLayout = null,
            OrtbLimits? limits = null,
            Action<string>? log = null,
            Func<string, string[]>? listFolder = null)
        {
            ArgumentNullException.ThrowIfNull(set);
            ArgumentNullException.ThrowIfNull(diff);

            string? chartHash = NotesIdentity.Resolve(diff);
            bool hasEmbeddedDir = string.IsNullOrEmpty(set.ArchivePath)
                && !string.IsNullOrEmpty(set.FolderPath)
                && File.Exists(Path.Combine(set.FolderPath, "storyboard", OrtbPackage.EntryName));

            if (!storyboardVisualsEnabled)
            {
                bool hasSb = set.HasStoryboard || hasEmbeddedDir || HasFilenameMatchedOrtb(set, chartHash, dataRoot, listFolder);
                return new GameplayStoryboardResult(hasSb, Renderer: null, SourcePath: null, ChartHash: chartHash, Bypassed: true);
            }

            StoryboardChartData? chartData = BuildStoryboardChartData(set, diff, chartHash);
            if (chartData == null)
                return new GameplayStoryboardResult(set.HasStoryboard || hasEmbeddedDir, Renderer: null, SourcePath: null, ChartHash: chartHash, Bypassed: false);

            Action<string> emit = log ?? Console.WriteLine;
            string externalCacheDir = Path.Combine(dataRoot, "Cache", "Storyboards");

            if (!string.IsNullOrEmpty(set.ArchivePath)
                && string.Equals(Path.GetExtension(set.ArchivePath), OrtmPackage.Extension, StringComparison.OrdinalIgnoreCase)
                && File.Exists(set.ArchivePath))
            {
                try
                {
                    using var archive = PackageArchive.Open(set.ArchivePath);
                    if (archive.Contains(OrtmPackage.StoryboardEntryName))
                    {
                        var embedded = TryInstantiateStoryboard(
                            OrtbPackage.CreateArchiveSource(archive, OrtbPackage.OrtmPrefix),
                            set.ArchivePath, chartData, externalCacheDir, textureManager, textLayout, limits, emit);
                        if (embedded.HasValue) return embedded.Value;
                    }
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    emit($"[WARN] ERR_ORTB_LOAD_FAILED: {set.ArchivePath}: {ex.Message}");
                    return new GameplayStoryboardResult(true, null, set.ArchivePath, chartHash, false);
                }
            }

            if (hasEmbeddedDir)
            {
                string sbDir = Path.Combine(set.FolderPath, "storyboard");
                var embedded = TryInstantiateStoryboard(
                    OrtbPackage.CreateDirectorySource(sbDir), sbDir, chartData, externalCacheDir, textureManager, textLayout, limits, emit);
                if (embedded.HasValue) return embedded.Value;
            }

            foreach (string ortbPath in EnumerateStandaloneOrtbPaths(set, chartHash, dataRoot, listFolder))
            {
                try
                {
                    using var archive = PackageArchive.Open(ortbPath);
                    var loaded = TryInstantiateStoryboard(
                        OrtbPackage.CreateArchiveSource(archive, ""), ortbPath, chartData, externalCacheDir, textureManager, textLayout, limits, emit);
                    if (loaded.HasValue) return loaded.Value;
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    emit($"[WARN] ERR_ORTB_LOAD_FAILED: {ortbPath}: {ex.Message}");
                }
            }

            return new GameplayStoryboardResult(set.HasStoryboard || hasEmbeddedDir, Renderer: null, SourcePath: null, ChartHash: chartHash, Bypassed: false);
        }

        private static GameplayStoryboardResult? TryInstantiateStoryboard(
            IOrtbFileSource source,
            string sourceLabel,
            StoryboardChartData chartData,
            string externalCacheDir,
            TextureManager? textureManager,
            OpenRT.Graphics.Fonts.TextLayout? textLayout,
            OrtbLimits? limits,
            Action<string> emit)
        {
            OrtbLoadResult result = StoryboardSandbox.Load(source, chartData, limits, externalCacheDir, useCache: true, writeExternalCache: true);
            for (int i = 0; i < result.Warnings.Count; i++)
                emit($"[WARN] ORTB {sourceLabel} ({result.Warnings[i].Code}): {result.Warnings[i].Message}");

            if (result.IsSkippedForChart)
                return null;

            if (!result.Succeeded)
            {
                string detail = result.Error != null ? $"{result.Error.Code}: {result.Error.Message}" : "unknown storyboard error";
                emit($"[WARN] ERR_ORTB_LOAD_FAILED: {sourceLabel}: {detail}");
                return new GameplayStoryboardResult(true, Renderer: null, SourcePath: sourceLabel, ChartHash: chartData.ChartId, Bypassed: false);
            }

            try
            {
                var inputLog = StoryboardInputLog.FromChart(chartData.Notes, chartData.TypingSections);
                var sbRenderer = new StoryboardRenderer(result.Storyboard!, source, textureManager, inputLog, chartData.TypingSections.Count, limits, textLayout);
                return new GameplayStoryboardResult(true, sbRenderer, sourceLabel, chartData.ChartId, Bypassed: false);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                emit($"[WARN] ERR_ORTB_ASSET_LOAD_FAILED: {sourceLabel}: {ex.Message}");
                return new GameplayStoryboardResult(true, Renderer: null, SourcePath: sourceLabel, ChartHash: chartData.ChartId, Bypassed: false);
            }
        }

        private static bool HasFilenameMatchedOrtb(BeatmapSet set, string? chartHash, string dataRoot, Func<string, string[]>? listFolder)
        {
            if (!string.IsNullOrEmpty(set.ArchivePath))
            {
                string sibling = Path.ChangeExtension(set.ArchivePath, OrtbPackage.Extension);
                if (File.Exists(sibling)) return true;
            }
            string sbDir = Path.Combine(dataRoot, "Storyboards");
            if (!Directory.Exists(sbDir)) return false;
            string[] files = StoryboardFiles(sbDir, listFolder);
            return StoryboardNamed(files, chartHash) != null || StoryboardNamed(files, set.SetKey) != null;
        }

        // A folder that cannot be listed holds no storyboard for the game, which goes on without one.
        private static string[] StoryboardFiles(string directory, Func<string, string[]>? listFolder)
        {
            try
            {
                return (listFolder ?? Directory.GetFiles)(directory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[WARN] ERR_ORTB_FOLDER_UNREADABLE: {directory}: {ex.Message}");
                return Array.Empty<string>();
            }
        }

        // Compared as text: a set key can hold characters that no file name has.
        private static string? StoryboardNamed(IEnumerable<string> files, string? name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            return files.FirstOrDefault(file => string.Equals(Path.GetFileName(file), name + OrtbPackage.Extension, comparison));
        }

        private static IEnumerable<string> EnumerateStandaloneOrtbPaths(BeatmapSet set, string? chartHash, string dataRoot, Func<string, string[]>? listFolder)
        {
            var seen = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            if (!string.IsNullOrEmpty(set.ArchivePath))
            {
                string sibling = Path.GetFullPath(Path.ChangeExtension(set.ArchivePath, OrtbPackage.Extension));
                if (File.Exists(sibling) && seen.Add(sibling)) yield return sibling;
            }
            string sbDir = Path.Combine(dataRoot, "Storyboards");
            if (!Directory.Exists(sbDir)) yield break;

            string[] files = StoryboardFiles(sbDir, listFolder).OrderBy(p => p, StringComparer.Ordinal).ToArray();
            foreach (string? name in new[] { chartHash, set.SetKey })
            {
                if (StoryboardNamed(files, name) is not { } named) continue;
                string full = Path.GetFullPath(named);
                if (seen.Add(full)) yield return full;
            }
            foreach (string file in files)
            {
                if (!string.Equals(Path.GetExtension(file), OrtbPackage.Extension, StringComparison.OrdinalIgnoreCase)) continue;
                string full = Path.GetFullPath(file);
                if (seen.Add(full)) yield return full;
            }
        }

        private static StoryboardChartData? BuildStoryboardChartData(BeatmapSet set, BeatmapDifficulty diff, string? chartHash)
        {
            if (string.IsNullOrEmpty(chartHash) || !diff.IsLoaded)
                return null;

            var notes = new List<OrtmNote>(diff.Notes.Count);
            for (int i = 0; i < diff.Notes.Count; i++)
            {
                var n = diff.Notes[i];
                if (!FormatKeys.TryFromPlayfield(n.Key, out byte keyNum)) continue;
                OrtmNoteKind kind = n.Type switch
                {
                    NoteType.Hold => OrtmNoteKind.Hold,
                    NoteType.Catch => OrtmNoteKind.Catch,
                    NoteType.Typing => OrtmNoteKind.Typing,
                    _ => OrtmNoteKind.Tap
                };
                long startTicks = n.StartTime.Ticks;
                long holdLen = kind == OrtmNoteKind.Hold ? Math.Max(1L, n.EffectiveEndTime.Ticks - startTicks) : 0L;
                OrtmHoldFlags flags = OrtmHoldFlags.None;
                if (kind == OrtmNoteKind.Hold)
                {
                    if (n.CatchStart) flags |= OrtmHoldFlags.CatchStart;
                    if (n.CatchEnd) flags |= OrtmHoldFlags.CatchEnd;
                }
                notes.Add(new OrtmNote(startTicks, keyNum, kind, holdLen, flags));
            }

            List<TimingPoint>? srcTiming = diff.TimingPoints.Count > 0 ? diff.TimingPoints
                : set.TimingPoints.Count > 0 ? set.TimingPoints
                : set.Meta.TimingPoints.Count > 0 ? set.Meta.TimingPoints : null;
            var timingPoints = new List<StoryboardTimingPoint>();
            if (srcTiming != null)
            {
                for (int i = 0; i < srcTiming.Count; i++)
                {
                    var tp = srcTiming[i];
                    long timeTicks = tp.Offset is TimeSpan off ? off.Ticks
                        : tp.TimeSeconds is double sec ? ChartTime.FromSeconds(sec).Ticks : tp.Time.Ticks;
                    int num = tp.TimeSignature is { Length: 2 } ts && ts[0] >= 1 && ts[1] >= 1 ? ts[0] : 4;
                    int den = tp.TimeSignature is { Length: 2 } ts2 && ts2[0] >= 1 && ts2[1] >= 1 ? ts2[1] : 4;
                    timingPoints.Add(new StoryboardTimingPoint(timeTicks, tp.Bpm, num, den));
                }
            }
            else
            {
                double diffBpm = set.BpmOf(diff);
                double bpm = double.IsFinite(diffBpm) && diffBpm > 0.0 ? diffBpm : 120.0;
                timingPoints.Add(new StoryboardTimingPoint(set.Meta.Offset.Ticks, bpm, 4, 4));
            }

            var typingSections = new List<OrtmTypingSection>(diff.TypingSections.Count);
            for (int i = 0; i < diff.TypingSections.Count; i++)
            {
                var ts = diff.TypingSections[i];
                long startTicks = ts.StartTime.Ticks;
                long lengthTicks = Math.Max(0L, ts.EndTime.Ticks - startTicks);
                typingSections.Add(new OrtmTypingSection(startTicks, lengthTicks, ts.Text ?? ""));
            }

            return new StoryboardChartData(chartHash, notes, timingPoints, typingSections, firstTicks: diff.FirstTicks);
        }

        public void Dispose()
        {
            // Run may have failed part-way (no graphics device, no audio device), leaving later fields unset; a
            // failure here would replace the startup error in the log.
            using var closing = Deadline(ClosingLimit, "the game to close");
            // Run closes them as well, unless it failed.
            ShowRequests.Close();
            SaveForClosing();
            // Everything is saved. What follows frees memory and devices, some of which a draw thread that never stopped still uses.
            if (LeaveGraphicsToTheProcessEnd()) return;
            skinGallery?.Dispose();
            uiSkins?.Dispose();
            if (pitchBoundAudio != null)
            {
                pitchBoundAudio.PreservePitch.ValueChanged -= HandlePreservePitchChanged;
                pitchBoundAudio = null;
            }
            if (!LeaveSoundToTheProcessEnd())
            {
                TakeLoadedPreview()?.Track?.Dispose();
                musicPlayer?.Dispose();
                songMusic.Dispose();
                currentTrack?.Dispose();
                chartSoundLoader?.Dispose();
                audioManager?.Dispose();
            }
            DisposeActiveStoryboard();
            ReleaseGraphics();
        }

        // Everything closing writes, after the work that still writes is stopped. It also runs on its own, before the process
        // ends, when the window system does not answer (HideWithin).
        private void SaveForClosing()
        {
            if (snapshotDirectory != null) UiBusy.Track(null);
            isRunning = false;
            profileScreen?.Dispose();
            updateChecker?.Dispose();
            settings?.Dispose();
            // Stopped first: a list cut short by closing must not be shown as the whole library.
            CancelPendingStart();
            CancelPreview();
            libraryStop?.Cancel();
            osuLazerWatch?.Dispose();
            songLibrary?.Dispose();
            ratingCache?.Dispose();
            odRatings?.Dispose();
            ortmConversionWorker?.Dispose();
            replayRepairScanner?.Dispose();
            skinEditor?.Dispose();
            threadRunner?.Dispose();
            CancelPendingStart();
            CancelPreview();
            // After the update thread, which steps the page, its search, the sign-in and a sounding preview.
            DisposeGetMaps();
            mapDownloads?.Dispose();
            // A game that never finished starting has no play to keep.
            if (currentScreen == ScreenState.Gameplay) EndRecording();
            ClearReplayPlayback();
            WaitForPendingReplaySaves();
            // After the saves, which each end with a rating read.
            FinishRatingReads();
            FinishScoreReads();
            // The queue and its position are saved while the write queue still takes work.
            musicPlayer?.SaveNow();
            musicPlayer?.FinishReading();
            // The profile page reads plays on workers, which must be done before the database closes.
            if (profileScreen?.WaitForReads(TimeSpan.FromSeconds(5)) == false)
                Console.WriteLine("[WARN] ERR_PROFILE_READS_UNFINISHED: closing the database while the profile page still reads it.");
            // Frame, rating, conversion, repair, and play-save work must finish before the write queue drains and the last SQLite handle closes.
            dbWriteQueue?.Dispose();
            database?.Dispose();
        }
    }
}
