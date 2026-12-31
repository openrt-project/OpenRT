using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using OpenRT.Accounts;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Localization;
using OpenRT.UI.Kit;
using OpenRT.UI.Screens;

namespace OpenRT.UI.Preview
{
    /// <summary>Player identity and active mode rating displayed in the persistent header's User Pill.</summary>
    public sealed record SongSelectUserPill(
        string DisplayName,
        string ModeAndRatingSubtitle,
        string? AvatarPath = null,
        long AvatarWriteTicks = 0,
        bool IsSignedIn = false,
        string? AvatarName = null)
    {
        /// <summary>Formats the mode and rating subtitle (for example <c>"4K · 14.82 RT"</c> or <c>"7K · Unrated"</c>).</summary>
        public static string FormatSubtitle(KeymodeKey keymode, double? rating)
        {
            string modeLabel = TextNames.Mode(keymode);
            if (rating is double r && double.IsFinite(r) && r > 0.0)
                return Texts.Sidebar.PlayerRating(modeLabel, r.ToString("0.00", CultureInfo.InvariantCulture));
            return Texts.Sidebar.PlayerRatingMissing(modeLabel);
        }

        /// <summary>
        /// Builds a normalized <see cref="SongSelectUserPill"/> from the active account state and local profile name,
        /// with safe display-name fallback and optional distinct local profile suffix.
        /// </summary>
        public static SongSelectUserPill Build(
            string? playerName,
            KeymodeKey keymode,
            double? rating,
            string? avatarPath = null,
            long avatarWriteTicks = 0,
            AccountState? accountState = null)
        {
            var resolved = PlayerDisplayIdentity.Resolve(accountState, playerName);
            return new SongSelectUserPill(
                resolved.HeaderPillName,
                FormatSubtitle(keymode, rating),
                avatarPath,
                avatarWriteTicks,
                resolved.IsSignedIn,
                resolved.PrimaryName);
        }
    }

    /// <summary>Active tab inside the compact Song Select Scoring System popover.</summary>
    public enum ScoringPopoverTab
    {
        RhythmJudge = 0,
        Etterna = 1,
        OsuMania = 2,
        OfficialRt = 3
    }

    /// <summary>
    /// State for the compact, non-overlapping Scoring System popover anchored under the top header pill.
    /// Exposes <see cref="ActiveRulesetForBar"/> and <see cref="DrawRulesetBar"/> so a shared timing-window
    /// bar renderer can draw directly into the popover slot without duplicating window scaling logic.
    /// </summary>
    public sealed record ScoringPopoverView(
        bool IsOpen,
        ScoringPopoverTab ActiveTab,
        bool IsRhythmTyperMode,
        string ActiveModeLabel,
        int TotalInstalledCount,
        string ActivePillLabel,
        string ActiveEtternaLevel,
        bool UseChartOd,
        double ChartOd,
        int? OverrideOd,
        string? BarLeftCaption = null,
        string? BarRightCaption = null,
        CustomRulesetDefinition? ActiveRulesetForBar = null,
        Action<VeldridRenderer, RectangleF>? DrawRulesetBar = null,
        int? ActiveRhythmJudgeLevel = null,
        bool RhythmJudgeUnused = false,
        bool SpeedScalesOd = true,
        double PlaybackSpeed = 1.0,
        double? OfficialOverrideOd = null)
    {
        /// <summary>Said of a Rhythm Judge level chosen while the typing mode's official rating judges by the chart's OD.</summary>
        public static string RhythmJudgeUnusedText => Texts.Common.RhythmJudgeRulesUnused();

        public static readonly string[] EtternaLevels = { "J4", "J5", "J6", "J7", "J8", "J9" };

        /// <summary>
        /// Constrains <paramref name="tab"/> to the tabs valid for the active mode: RhythmTyper offers Rhythm Judge and Official RT,
        /// while Mania offers Rhythm Judge, Etterna, and osu!mania.
        /// </summary>
        public static ScoringPopoverTab SanitizeTab(ScoringPopoverTab tab, bool isRhythmTyperMode) =>
            isRhythmTyperMode
                ? (tab is ScoringPopoverTab.RhythmJudge or ScoringPopoverTab.OfficialRt ? tab : ScoringPopoverTab.RhythmJudge)
                : (tab == ScoringPopoverTab.OfficialRt ? ScoringPopoverTab.RhythmJudge : tab);

        /// <summary>
        /// Whether the scoring state described by <paramref name="popover"/> uses overall difficulty (OD) to compute
        /// hit windows: true for Official Rhythm Typer and osu!mania, false for Rhythm Judge, Etterna, fixed-window
        /// custom rulesets, and when no popover state is supplied.
        /// </summary>
        public static bool UsesOverallDifficulty(ScoringPopoverView? popover)
        {
            if (popover == null) return false;
            if (popover.ActiveRulesetForBar is { Shipped: null } customDef)
                return customDef.UsesOverallDifficulty;
            return SanitizeTab(popover.ActiveTab, popover.IsRhythmTyperMode)
                is ScoringPopoverTab.OsuMania or ScoringPopoverTab.OfficialRt;
        }

        public static double EffectiveOd(bool useChartOd, double chartOd, int? overrideOd)
        {
            double raw = useChartOd || overrideOd == null ? chartOd : overrideOd.Value;
            return double.IsFinite(raw) ? Math.Clamp(raw, 0.0, 10.0) : 8.0;
        }

        public static double OsuMania300WindowMs(double od) =>
            Math.Max(1.0, Math.Round(64.0 - 3.0 * Math.Clamp(double.IsFinite(od) ? od : 8.0, 0.0, 10.0), 1));

        public static double OsuManiaLnReleaseWindowMs(double od) =>
            Math.Round(OsuMania300WindowMs(od) * 1.5, 1);

        /// <summary>Formats the osu!mania 300 timing-window caption (for example <c>"300 ±64.0 ms"</c>).</summary>
        public static string FormatOsuMania300Caption(double od) =>
            Texts.Sidebar.TopWindow(OsuMania300WindowMs(od).ToString("0.0", CultureInfo.InvariantCulture));

        /// <summary>Formats the osu!mania long-note release caption (for example <c>"LN release ±96.0 ms"</c>).</summary>
        public static string FormatOsuManiaLnReleaseCaption(double od) =>
            Texts.Sidebar.HoldEndWindow(OsuManiaLnReleaseWindowMs(od).ToString("0.0", CultureInfo.InvariantCulture));

        /// <summary>
        /// Resolves the live <see cref="CustomRulesetDefinition"/> passed to the shared timing-window bar renderer
        /// so <c>osu!mania</c> OD <c>0–10</c> / chart OD and Rhythm Judge <c>R1–R13</c> dynamically scale their windows.
        /// </summary>
        public static CustomRulesetDefinition? ResolveBarDefinition(
            bool isRhythmTyperMode,
            bool isTimedOd,
            double effectiveOd,
            int? rhythmJudgeLevel,
            CustomRulesetDefinition? activeDefinition,
            bool isOfficialRt = false,
            double playbackSpeed = 1.0,
            bool speedScalesOd = true)
        {
            if (isRhythmTyperMode && isOfficialRt)
                return OfficialRtRules.Preset(effectiveOd, playbackSpeed, speedScalesOd);
            if (isTimedOd && !isRhythmTyperMode)
                return CustomRulesetPresets.VsrgTimedOd(effectiveOd);
            if (rhythmJudgeLevel is int level)
                return CustomRulesetPresets.RhythmJudge(level, isRhythmTyperMode ? GameMode.Typing : GameMode.Vsrg);
            return activeDefinition;
        }

        /// <summary>Formats a player-facing Results rescore label including the compact <c>[ABBR · Level]</c> badge when leveled.</summary>
        public static string FormatResultsRescoreLabel(CustomRulesetDefinition definition, string? activeLevel)
        {
            ArgumentNullException.ThrowIfNull(definition);
            return string.IsNullOrWhiteSpace(activeLevel)
                ? definition.Name
                : $"{definition.Name} ({definition.FormatBadge(activeLevel)})";
        }

        /// <summary>Derives a compact 2–4 character uppercase badge abbreviation from a ruleset name.</summary>
        public static string DeriveAbbreviation(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "CR";
            string[] words = name.Trim().Split(new[] { ' ', '-', '_', '.', '/' }, StringSplitOptions.RemoveEmptyEntries);
            var sb = new StringBuilder(4);
            if (words.Length >= 2)
            {
                for (int i = 0; i < words.Length && sb.Length < 4; i++)
                {
                    foreach (char ch in words[i])
                    {
                        if (char.IsLetterOrDigit(ch))
                        {
                            sb.Append(char.ToUpperInvariant(ch));
                            break;
                        }
                    }
                }
            }
            if (sb.Length < 2)
            {
                sb.Clear();
                foreach (char ch in name)
                {
                    if (char.IsLetterOrDigit(ch))
                    {
                        sb.Append(char.ToUpperInvariant(ch));
                        if (sb.Length == 3) break;
                    }
                }
            }
            return sb.Length > 0 ? sb.ToString() : "CR";
        }
    }

    /// <summary>Display state of the local "Scores" panel on song select.</summary>
    public enum ScoreListState
    {
        Ready,
        Loading,
        Empty,
        Error
    }

    /// <summary>The words of a saved play's row, asked for as they are read, so a row loaded once shows the words in use.</summary>
    public interface IScoreRowWords
    {
        string Mods { get; }
        string When { get; }
        string? JudgeLabel { get; }
        string PlayerName { get; }
    }

    /// <summary>
    /// One score card row in the song select "Scores" panel. An <see cref="Accuracy"/> that is not a number is a play that
    /// shows no result, neither accuracy nor score. A negative <see cref="MaxCombo"/> is a combo that is not shown, and an
    /// empty <see cref="PlayerName"/> shows the name of a player who set none. A row of a saved play takes its words from
    /// <see cref="Words"/>; a sample row carries fixed ones.
    /// </summary>
    public sealed record ScoreRow(
        string Grade,
        long Score,
        double Accuracy,
        int MaxCombo,
        string Mods,
        string When,
        string? ReplayPath = null,
        string? JudgeLabel = null,
        string PlayerName = "",
        bool IsOwnPlay = true,
        string? AvatarPath = null,
        long AvatarWriteTicks = 0,
        bool IsEarlierReading = false)
    {
        private readonly string mods = Mods, when = When, playerName = PlayerName;
        private readonly string? judgeLabel = JudgeLabel;

        /// <summary>Where the words of a saved play come from, or null for a row with fixed ones.</summary>
        public IScoreRowWords? Words { get; init; }

        public string Mods { get => Words?.Mods ?? mods; init => mods = value; }

        public string When { get => Words?.When ?? when; init => when = value; }

        public string? JudgeLabel { get => Words == null ? judgeLabel : Words.JudgeLabel; init => judgeLabel = value; }

        public string PlayerName { get => Words?.PlayerName ?? playerName; init => playerName = value; }
    }

    /// <summary>
    /// What the song select screen shows. The gallery fills it with samples; the game fills it from the library, the
    /// search, the active mods and the selection. The list is a window onto all rows: <see cref="Rows"/> starts at row
    /// <see cref="FirstRow"/>, scrolled up by <see cref="RowOffset"/> pixels, and holds enough rows to fill the list.
    /// </summary>
    /// <param name="Theme">The chart whose art and colours theme the screen (the selection, or a placeholder without one).</param>
    /// <param name="Selected">The selected difficulty, or null when there is none (loading, empty library, no matches).</param>
    /// <param name="SetCharts">The difficulties of the selected set, for the difficulty pills.</param>
    /// <param name="SelectedRow">The absolute row of the selection, or -1 when it is not listed.</param>
    /// <param name="TotalRows">How many rows the list has in all (for the footer count).</param>
    /// <param name="Tabs">The screen tabs; <paramref name="ActiveTabIndex"/> marks the active one. None are drawn when there is only one.</param>
    /// <param name="Mods">Labels of the active mods; empty draws a plain Mods button.</param>
    /// <param name="SearchText">The typed search, empty when there is none.</param>
    /// <param name="SearchPlaceholder">Shown while nothing is typed.</param>
    /// <param name="SortLabel">The sort mode, shown at the right of the search box ("Title").</param>
    /// <param name="Status">The loading or error strip: a title, a detail (right-aligned for loading), and progress 0..1.</param>
    /// <param name="EmptyMessage">The line under "Your library is empty".</param>
    /// <param name="EmptyActions">Buttons under the empty-library message, by action (<see cref="SongSelectKeymodeTabs.EmptyActionLabel"/> names them); the first is the primary one.</param>
    /// <param name="ListMessage">Shown in the list when it has no rows while the library is loaded (a search that matches nothing).</param>
    /// <param name="Hints">Key hints along the bottom.</param>
    /// <param name="CountText">The count at the bottom right ("3,550 difficulties").</param>
    /// <param name="Player">What the music player in the top bar shows; null leaves the player out.</param>
    /// <param name="PlayerPointer">The pointer as the music player draws it (hover, and the position while the seek bar is dragged).</param>
    /// <param name="ShowPersistentHeader">The header bar with the menu rail at its left, as the game draws song select.</param>
    /// <param name="ModeTabs">The modes behind <paramref name="Tabs"/> with their song counts; without them every tab is shown.</param>
    /// <param name="ModeMenuOpen">Whether a list of modes is open; <paramref name="ModeMenuHighlight"/> is the row marked in it.
    /// It is the list behind the More tab, or with <paramref name="ModeMenuLayouts"/> the layouts of the chosen tab and the
    /// switches of what the one in use shows.</param>
    /// <param name="RailTooltip">The rail entry whose name shows beside it, or -1.</param>
    public sealed record SongSelectView(
        LibraryState State,
        PreviewChart Theme,
        PreviewChart? Selected,
        IReadOnlyList<PreviewChart> SetCharts,
        IReadOnlyList<PreviewChart> Rows,
        int FirstRow,
        float RowOffset,
        int SelectedRow,
        int TotalRows,
        IReadOnlyList<string> Tabs,
        IReadOnlyList<string> Mods,
        string SearchText,
        string SearchPlaceholder,
        string SortLabel,
        IReadOnlyList<ScoreRow> Scores,
        (string Title, string Detail, float Progress)? Status,
        string EmptyMessage,
        IReadOnlyList<string> EmptyActions,
        string? ListMessage,
        IReadOnlyList<(string Key, string Label)> Hints,
        string CountText,
        NowPlaying? Player = null,
        MusicPlayerPointer PlayerPointer = default,
        ScoreListState ScoreState = ScoreListState.Ready,
        string? ScoreStatusText = null,
        bool IsR7Scores = false,
        float ScoreScrollOffset = 0f,
        int ActiveTabIndex = 0,
        string? ActiveRulesetLabel = null,
        IReadOnlyList<string>? RulesetChoices = null,
        bool RulesetMenuOpen = false,
        int RulesetMenuHighlight = -1,
        bool ShowPersistentHeader = false,
        SongSelectUserPill? UserPill = null,
        ScoringPopoverView? ScoringPopover = null,
        string? EmptyHeading = null,
        IReadOnlyList<SongSelectKeymodeTab>? ModeTabs = null,
        bool ModeMenuOpen = false,
        int ModeMenuHighlight = -1,
        MenuRailStyle RailStyle = MenuRailStyle.IconsAndLabels,
        RailDestination RailActive = RailDestination.Play,
        int RailTooltip = -1,
        double? BackdropDim = null,
        bool ModeMenuLayouts = false,
        int PlaybackRatePermille = PlaybackSpeed.DefaultPermille,
        bool SpeedChipHovered = false,
        bool AllSpeedsScores = false,
        int? LocalOffsetMs = null,
        bool? ShowOverallDifficulty = null,
        bool ScoresStale = false)
    {
        /// <summary>
        /// Whether the Song Select stats bar renders the OD tile: uses <see cref="ShowOverallDifficulty"/> when set,
        /// otherwise derives OD usage from <see cref="ScoringPopover"/>.
        /// </summary>
        public bool EffectiveShowOverallDifficulty =>
            ShowOverallDifficulty ?? ScoringPopoverView.UsesOverallDifficulty(ScoringPopover);
    }

    /// <summary>A clickable part of the song select screen, in canvas units.</summary>
    /// <param name="Action">What it is: one of the constants below, or an empty-library button's action.</param>
    /// <param name="Index">The absolute row for <see cref="RowAction"/>, the score index for <see cref="ScoreAction"/>, the set position for <see cref="PillAction"/>, the tab position for <see cref="TabAction"/>, <see cref="ModeChoiceAction"/> and <see cref="ModeToggleAction"/>, the entry for <see cref="RailAction"/>, or the choice index for <see cref="RulesetChoiceAction"/>; otherwise -1.</param>
    /// <param name="Layout">
    /// The layout a <see cref="ModeChoiceAction"/> row stands for, or null where the row names a tab or RhythmTyper variation;
    /// for <see cref="ModeToggleAction"/> the Mania layout whose charts it switches.
    /// </param>
    /// <param name="TypingVariation">
    /// The RhythmTyper keymode variation a <see cref="ModeChoiceAction"/> or <see cref="ModeToggleAction"/> row stands for,
    /// or null for Mania layouts and mode tabs.
    /// </param>
    public readonly record struct SongSelectHit(
        string Action,
        int Index,
        RectangleF Rect,
        KeymodeKey? Layout = null,
        TypingVariation? TypingVariation = null)
    {
        public const string RowAction = "row";
        public const string PillAction = "pill";
        public const string TabAction = "tab";
        public const string RulesetAction = "ruleset";
        public const string RulesetChoiceAction = "ruleset-choice";
        public const string SpeedChipAreaAction = "speed-chip";
        public const string SpeedDecreaseAction = "speed-decrease";
        public const string SpeedResetAction = "speed-reset";
        public const string SpeedIncreaseAction = "speed-increase";
        public const string SettingsAction = "settings";
        public const string ModsAction = "mods";
        public const string UserPillAction = "user-pill";
        public const string ScoringPopoverAreaAction = "scoring-popover-area";
        public const string ScoringTabAction = "scoring-tab";
        public const string ScoringRhythmJudgeLevelAction = "scoring-rhythm-judge-level";
        public const string ScoringEtternaLevelAction = "scoring-etterna-level";
        public const string ScoringOsuAutoOdAction = "scoring-osu-auto-od";
        public const string ScoringOsuOdAction = "scoring-osu-od";
        public const string ScoringOfficialAutoOdAction = "scoring-official-auto-od";
        public const string ScoringOfficialOdAction = "scoring-official-od";
        public const string ScoringOfficialSpeedScalesOdAction = "scoring-official-speed-scales-od";
        public const string ScoringManageAllAction = "scoring-manage-all";
        public const string ScoringDoneAction = "scoring-done";
        public const string SearchAction = "search";
        public const string ListAction = "list";
        public const string ScoreAction = "score";
        public const string ScoreScopeSpeedAction = "scoreScopeSpeed";
        public const string ScoreScopeAllAction = "scoreScopeAll";
        public const string ScoreShowAllSpeedsAction = "scoreShowAllSpeeds";
        public const string ScoreModePlayedAction = "scoreModePlayed";
        public const string ScoreModeR7Action = "scoreModeR7";
        public const string ScoresAreaAction = "scoresArea";
        public const string PreviousSongAction = "player-previous";
        public const string PlayPauseAction = "player-play-pause";
        public const string NextSongAction = "player-next";
        public const string SeekAction = "player-seek";
        public const string LikeSongAction = "player-like";
        public const string OpenMusicAction = "player-open";
        public const string RailAction = "rail";
        public const string ModeMoreAction = "mode-more";
        public const string ModeChoiceAction = "mode-choice";
        public const string ModeToggleAction = "mode-toggle";
        public const string ModeMenuAreaAction = "mode-menu-area";
        public const string OffsetAreaAction = "offset-area";
        public const string OffsetDecreaseAction = "offset-decrease";
        public const string OffsetResetAction = "offset-reset";
        public const string OffsetIncreaseAction = "offset-increase";

        /// <summary>Whether <paramref name="action"/> is a row of a list of modes that can be picked.</summary>
        public static bool IsModeRow(string action) => action is ModeChoiceAction or ModeToggleAction;

        /// <summary>Whether <paramref name="action"/> belongs to the Song Select header speed control chip.</summary>
        public static bool IsSpeedAction(string action) => action is
            SpeedChipAreaAction or SpeedDecreaseAction or SpeedResetAction or SpeedIncreaseAction;

        /// <summary>Whether <paramref name="action"/> belongs to the compact Scoring System popover.</summary>
        public static bool IsScoringPopoverAction(string action) => action is
            ScoringPopoverAreaAction
            or ScoringTabAction
            or ScoringRhythmJudgeLevelAction
            or ScoringEtternaLevelAction
            or ScoringOsuAutoOdAction
            or ScoringOsuOdAction
            or ScoringOfficialAutoOdAction
            or ScoringOfficialOdAction
            or ScoringOfficialSpeedScalesOdAction
            or ScoringManageAllAction
            or ScoringDoneAction;

        /// <summary>The hit of a music player part, named by the constants above.</summary>
        public static SongSelectHit OfPlayer(MusicPlayerHit hit) => new(hit.Action switch
        {
            MusicPlayerAction.Previous => PreviousSongAction,
            MusicPlayerAction.PlayPause => PlayPauseAction,
            MusicPlayerAction.Next => NextSongAction,
            MusicPlayerAction.Like => LikeSongAction,
            MusicPlayerAction.Open => OpenMusicAction,
            _ => SeekAction
        }, -1, hit.Rect);
    }
}
