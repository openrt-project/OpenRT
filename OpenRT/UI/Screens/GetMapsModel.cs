using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Localization;
using OpenRT.MapDownloads;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;

namespace OpenRT.UI.Screens
{
    /// <summary>What the list of the page shows.</summary>
    public enum GetMapsPage
    {
        Loading,
        Results,
        CloseMatches,
        NothingFound,
        AllOwned,

        /// <summary>Every map of the pages looked through is in the library, and there are more pages.</summary>
        OwnedSoFar,
        Offline,
        Closed,
        Unreachable,

        /// <summary>The server takes only a newer version of the game.</summary>
        GameTooOld,

        /// <summary>Nobody is signed in: the sign-in card takes the place of the whole page.</summary>
        SignIn
    }

    /// <summary>The line above the list: a warning, or that refused downloads can go on.</summary>
    public enum GetMapsBanner
    {
        None,
        ConnectionLost,
        ServerClosed,
        DownloadsClosed,
        DriveFull,
        CannotSave,

        /// <summary>A further page did not come, and not for want of a connection.</summary>
        ServerUnreachable,

        /// <summary>The server asked to wait, which goes by itself.</summary>
        ServerBusy,

        /// <summary>Another window of the game holds the downloads.</summary>
        AnotherWindow,

        /// <summary>The downloads of the day are used up.</summary>
        DailyLimit,

        /// <summary>There are downloads left again for those that a used up day refused.</summary>
        DownloadsAgain,

        /// <summary>The server takes only a newer version of the game.</summary>
        GameTooOld
    }

    /// <summary>The list that lies open over the page.</summary>
    public enum GetMapsPanel
    {
        None,
        Modes,
        Filters,

        /// <summary>The account's panel under the player card.</summary>
        Account,

        /// <summary>The question before all downloads are cancelled, over their list.</summary>
        CancelAll
    }

    /// <summary>The controls of the page the keyboard focus moves between, in Tab order.</summary>
    public enum GetMapsFocus
    {
        Rail,

        // The controls of the sign-in card, from the top.
        SignInName,
        SignInPassword,
        SignInReveal,
        SignInStay,
        SignInForgot,
        SignInRegister,
        SignInSubmit,

        Search,
        Layout,
        Mode,
        Sort,
        Lowest,
        Highest,
        Unowned,
        Filters,
        Clear,
        Banner,
        List,
        State,
        ChooseAll,
        ClearChosen,
        DownloadChosen,

        /// <summary>The tabs of the column at the right.</summary>
        SideTabs,
        Preview,
        Action,

        /// <summary>The buttons for all downloads.</summary>
        QueueHeader,

        /// <summary>The list of downloads.</summary>
        Queue,

        /// <summary>The line of the finished downloads.</summary>
        QueueDone,

        /// <summary>The line of the day's limit of downloads, which has nothing to press and is explained while it has the focus.</summary>
        DownloadLimit,
        Player,

        /// <summary>The player card, which opens the account's panel while a player is signed in.</summary>
        Account
    }

    /// <summary>A row of the list of further filters.</summary>
    public enum GetMapsFilter
    {
        Unowned,
        Length,
        Language,
        Game,
        Explicit
    }

    /// <summary>A button of the downloads or of an empty or failed page.</summary>
    public enum GetMapsButton
    {
        /// <summary>Ask the server again.</summary>
        Retry,
        OpenFolder,
        ClearEverything,
        ShowOwned,
        PlayOwn,

        /// <summary>Search further down the list for maps the player does not have.</summary>
        LookFurther,
        PauseAll,

        /// <summary>Try all failed downloads again.</summary>
        RetryAll,

        /// <summary>Ask whether all downloads that are not finished should go.</summary>
        CancelAll,

        /// <summary>The two answers to that question.</summary>
        KeepDownloads,
        ConfirmCancelAll,

        /// <summary>Unfold the finished downloads, or fold them again.</summary>
        ShowFinished,
        ClearFinished,
        ChooseAll,
        ClearChosen,
        DownloadChosen,

        /// <summary>The page in the player's browser that has the newest version of the game.</summary>
        OpenReleases
    }

    /// <summary>A control of the sign-in card.</summary>
    public enum GetMapsSignInPart
    {
        Name,
        Password,

        /// <summary>The button that shows or hides the password.</summary>
        Reveal,
        Stay,
        Forgot,
        Register,

        /// <summary>
        /// The button that signs in, or that gives the sign-in up while it is on its way. Under
        /// <see cref="SignInNotice.GameTooOld"/> it opens the page of the releases.
        /// </summary>
        Submit
    }

    /// <summary>A row of the account's panel that can be pressed.</summary>
    public enum GetMapsAccountRow
    {
        Profile,
        SignOut,
        SignOutEverywhere,

        /// <summary>The two answers to the question before signing out everywhere.</summary>
        ConfirmSignOut,
        KeepSignedIn
    }

    /// <summary>Where the sign-in card stands.</summary>
    public enum SignInStage
    {
        Form,
        Checking,
        Done
    }

    /// <summary>What the sign-in card says above its fields.</summary>
    public enum SignInNotice
    {
        None,
        NameOrPassword,
        TooManyTries,
        Refused,
        ServerAway,

        /// <summary>The server takes only a newer version of the game.</summary>
        GameTooOld,
        SignedOutByServer,
        Suspended,
        Closing,
        NoKeyring
    }

    /// <summary>The sign-in card as it is drawn.</summary>
    public sealed record SignInCard
    {
        public SignInStage Stage { get; init; }
        public SignInNotice Notice { get; init; }

        /// <summary>What the name field holds.</summary>
        public string Name { get; init; } = "";

        /// <summary>The password field itself, so that no copy of what it holds outlives it.</summary>
        public required LineEntry Password { get; init; }

        public bool ShowPassword { get; init; }
        public bool Stay { get; init; } = true;

        /// <summary>Whether this computer can keep a sign-in.</summary>
        public bool CanStay { get; init; } = true;

        /// <summary>How long it is until a try counts again; null unless tries are locked.</summary>
        public TextBuilt<string>? Wait { get; init; }

        /// <summary>What says that downloads wait for the sign-in; null without any.</summary>
        public TextBuilt<string>? Downloads { get; init; }

        /// <summary>Who signed in, at the end.</summary>
        public TextBuilt<string>? DoneAs { get; init; }

        /// <summary>Whether the fields and the button take nothing for a while.</summary>
        public bool Locked => Wait != null;
    }

    /// <summary>The account's panel under the player card.</summary>
    /// <param name="Name">The account's name; null while the server has not said it.</param>
    /// <param name="Asking">Whether the question before signing out everywhere is up.</param>
    /// <param name="Busy">Whether signing out everywhere is on its way.</param>
    /// <param name="StandingUnknown">Whether the server gave the account a state that this version of the game does not know.</param>
    public sealed record AccountPanel(string? Name, bool Asking, bool Busy, bool StandingUnknown = false)
    {
        private static readonly GetMapsAccountRow[] Question = { GetMapsAccountRow.ConfirmSignOut, GetMapsAccountRow.KeepSignedIn };
        private static readonly GetMapsAccountRow[] Whole =
            { GetMapsAccountRow.Profile, GetMapsAccountRow.SignOut, GetMapsAccountRow.SignOutEverywhere };
        private static readonly GetMapsAccountRow[] While = { GetMapsAccountRow.Profile };

        /// <summary>The rows that can be pressed now, from the top.</summary>
        public IReadOnlyList<GetMapsAccountRow> Rows => Busy ? While : Asking ? Question : Whole;
    }

    /// <summary>One difficulty of a listed map, ready to draw.</summary>
    /// <param name="Rating">The number to show, or a dash for a difficulty without one.</param>
    public sealed record MapChip(string Name, string Rating, double? Value, TextBuilt<string> Notes);

    /// <summary>The difficulties of one mode of a map.</summary>
    /// <param name="Chips">The first of them; <paramref name="Total"/> counts them all.</param>
    public sealed record MapModeSet(string Mode, TextBuilt<string> Label, IReadOnlyList<MapChip> Chips, int Total);

    /// <summary>
    /// A listed map as the page draws it: every string cut to what a screen can show and built once, so that drawing it each
    /// frame builds nothing and no answer of the server is too large to draw.
    /// </summary>
    public sealed class MapCard
    {
        public const int MaxNameLength = 160;
        public const int MaxModes = 12;
        public const int MaxChips = 40;
        public const int MaxCredits = 6;

        public required ListedMap Map { get; init; }
        public required string Title { get; init; }
        public required string Artist { get; init; }
        public required string Mapper { get; init; }
        public required IReadOnlyList<MapModeSet> Sets { get; init; }
        public required uint Seed { get; init; }
        public required string Language { get; init; }
        public required string Release { get; init; }
        public required IReadOnlyList<string> Credits { get; init; }
        public required TextBuilt<string> Mapped { get; init; }
        public required TextBuilt<string> Meta { get; init; }
        public required TextBuilt<string> Size { get; init; }
        public required TextBuilt<string> ModesLine { get; init; }
        public required TextBuilt<string> Game { get; init; }
        public required string Length { get; init; }
        public required TextBuilt<string>? Added { get; init; }
        public required TextBuilt<string>? MoreCredits { get; init; }

        public long Number => Map.Number;
        public bool Explicit => Map.Explicit;
        public string? Cover => Map.Cover;

        public static MapCard Of(ListedMap map)
        {
            string title = Clean(map.Title, MaxNameLength), artist = Clean(map.Artist, MaxNameLength), mapper = Clean(map.Author, MaxNameLength);
            var sets = map.Difficulties
                .GroupBy(d => d.Mode, StringComparer.Ordinal)
                .Take(MaxModes)
                .Select(group => SetOf(group.Key, group))
                .ToList();
            string length = MusicTiming.FormatTime(Math.Clamp(map.LengthSeconds, 0L, 359_999L) * 1000.0);
            long bytes = map.TotalBytes;
            string game = Clean(map.Game, 24);
            int hiddenCredits = map.Credits.Count - MaxCredits;
            return new MapCard
            {
                Map = map,
                Title = title,
                Artist = artist,
                Mapper = mapper,
                Sets = sets,
                Seed = ArtPlaceholder.SeedOf(title, artist),
                Language = Clean(map.Language, 32),
                Release = Clean(map.Source, MaxNameLength),
                Credits = map.Credits.Take(MaxCredits).Select(c => Clean(c.Name, MaxNameLength)).Where(n => n.Length > 0).ToList(),
                Mapped = new TextBuilt<string>(() => Texts.Common.ChartAuthor(mapper)),
                Meta = new TextBuilt<string>(() => $"{length} · {SizeOf(bytes)}"),
                Size = new TextBuilt<string>(() => SizeOf(bytes)),
                ModesLine = new TextBuilt<string>(() => string.Join(" · ", sets.Select(s => s.Label.Value))),
                Game = new TextBuilt<string>(() => GameName(game)),
                Length = length,
                Added = map.Added is { } day ? new TextBuilt<string>(() => TextNames.FullDate(day)) : null,
                MoreCredits = hiddenCredits > 0 ? new TextBuilt<string>(() => Texts.GetMaps.HiddenCount(hiddenCredits)) : null
            };
        }

        private static MapModeSet SetOf(string mode, IEnumerable<ListedDifficulty> difficulties)
        {
            var chips = new List<MapChip>();
            int total = 0;
            foreach (var difficulty in difficulties)
            {
                total++;
                if (chips.Count >= MaxChips) continue;
                double? value = difficulty.Rating is double rating && double.IsFinite(rating) ? Math.Clamp(rating, 0.0, 999.9) : null;
                long notes = difficulty.Notes;
                chips.Add(new MapChip(Clean(difficulty.Name, 64),
                    value is double number ? number.ToString("0.0", CultureInfo.InvariantCulture) : "–", value,
                    new TextBuilt<string>(() => Texts.GetMaps.NoteCount(notes))));
            }
            string kept = Clean(mode, 12);
            return new MapModeSet(mode, new TextBuilt<string>(() => ModeName(kept)), chips, total);
        }

        /// <summary>
        /// <paramref name="text"/> as one line of at most <paramref name="max"/> characters: line breaks and control characters
        /// become spaces, and marks that turn the direction of writing are left out.
        /// </summary>
        public static string Clean(string? text, int max)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var line = new StringBuilder(Math.Min(text.Length, max));
            foreach (var rune in text.EnumerateRunes())
            {
                if (rune.Value is >= 0x202A and <= 0x202E or >= 0x2066 and <= 0x2069) continue;
                bool space = Rune.IsControl(rune) || rune.Value is 0x2028 or 0x2029;
                int size = space ? 1 : rune.Utf16SequenceLength;
                if (line.Length + size > max) break;
                if (space) line.Append(' ');
                else line.Append(rune.ToString());
            }
            return line.ToString().Trim();
        }

        /// <summary>The name of a mode as the server writes it, such as <c>30k</c> or <c>7k1s</c>; an unknown one as it is.</summary>
        public static string ModeName(string mode)
        {
            int k = mode.IndexOf('k');
            if (k < 1 || !int.TryParse(mode.AsSpan(0, k), NumberStyles.None, CultureInfo.InvariantCulture, out int keys)) return mode;
            int scratch = 0;
            var rest = mode.AsSpan(k + 1);
            if (rest.Length > 0 && (rest[^1] != 's' || !int.TryParse(rest[..^1], NumberStyles.None, CultureInfo.InvariantCulture, out scratch))) return mode;
            // RhythmTyper's maps name the keys of their keyboard, more than any lane mode has.
            if (keys > KeymodeKey.MaxVsrgKeyCount) return TextNames.Mode(KeymodeKey.Typing);
            return scratch > 0 ? Texts.Common.ModeKeysScratch(keys, scratch) : Texts.Common.ModeKeys(keys);
        }

        /// <summary>Whether <paramref name="mode"/> is the mode of the whole keyboard.</summary>
        public static bool IsTyping(string mode)
        {
            int k = mode.IndexOf('k');
            return k > 0 && int.TryParse(mode.AsSpan(0, k), NumberStyles.None, CultureInfo.InvariantCulture, out int keys)
                && keys > KeymodeKey.MaxVsrgKeyCount;
        }

        /// <summary>The name of a game as the server writes it; an unknown one as it is.</summary>
        public static string GameName(string game) => game switch
        {
            "rhythmtyper" => Texts.GetMaps.GameRhythmTyper(),
            "osu" => Texts.GetMaps.GameOsu(),
            "bms" => Texts.GetMaps.GameBms(),
            "pms" => Texts.GetMaps.GamePms(),
            _ => game
        };

        public static string SizeOf(long bytes)
        {
            double megabytes = Math.Max(0L, bytes) / (1024.0 * 1024.0);
            if (megabytes >= 1024.0)
            {
                double gigabytes = Math.Min(megabytes / 1024.0, 999_999.0);
                return Texts.GetMaps.SizeGigabytes(gigabytes.ToString(gigabytes < 10.0 ? "0.#" : "0", CultureInfo.InvariantCulture));
            }
            return Texts.GetMaps.SizeMegabytes(megabytes.ToString(megabytes < 10.0 ? "0.#" : "0", CultureInfo.InvariantCulture));
        }
    }

    /// <summary>One download as the list of downloads and the maps show it.</summary>
    public sealed record MapJob(MapDownload Item, string Title, string Artist, string? Cover, uint Seed, float Fraction,
        TextBuilt<string> Detail, TextBuilt<string> Progress, TextBuilt<string> Percent, TextBuilt<string> Size)
    {
        public bool Finished => Item.State is DownloadState.Done;
        public bool Failed => Item.State is DownloadState.Failed;
        public bool Paused => Item.State is DownloadState.Paused;

        /// <summary>Has not started, or is paused, so that its place in the line can be changed.</summary>
        public bool Waits => Item.State is DownloadState.Queued or DownloadState.Paused;

        /// <summary>Failed because the downloads of the day were used up, so that the map can be chosen again.</summary>
        public bool Refused => Item.State is DownloadState.Failed { Reason: DownloadFailure.DailyLimit };

        /// <summary>Not finished and not failed: it counts as left to do.</summary>
        public bool Active => !Finished && !Failed;

        public static MapJob Of(MapDownload item, MapCard? card)
        {
            float fraction = item.TotalBytes > 0 ? (float)Math.Clamp((double)item.ReceivedBytes / item.TotalBytes, 0.0, 1.0) : 0f;
            string percent = ((int)(fraction * 100f)).ToString(CultureInfo.InvariantCulture);
            var state = item.State;
            long received = item.ReceivedBytes, total = item.TotalBytes;
            string title = card?.Title ?? MapCard.Clean(item.Title, MapCard.MaxNameLength);
            string artist = card?.Artist ?? MapCard.Clean(item.Artist, MapCard.MaxNameLength);
            return new MapJob(item, title, artist, card?.Cover, card?.Seed ?? ArtPlaceholder.SeedOf(title, ""), fraction,
                new TextBuilt<string>(() => DetailOf(state, received, total)),
                new TextBuilt<string>(() => ProgressOf(state, percent)),
                new TextBuilt<string>(() => Texts.Common.PercentValue(percent)),
                new TextBuilt<string>(() => MapCard.SizeOf(total)));
        }

        private static string DetailOf(DownloadState state, long received, long total) => state switch
        {
            DownloadState.Done done => done.Outcome == DownloadOutcome.KeptPlayerCopy ? Texts.GetMaps.DownloadKeptCopy() : MapCard.SizeOf(total),
            DownloadState.Failed failed => failed.Reason switch
            {
                DownloadFailure.NoSpace => Texts.GetMaps.DownloadNoSpace(),
                DownloadFailure.NameUnusableHere => Texts.GetMaps.DownloadBadName(),
                DownloadFailure.NeedsNewerVersion or DownloadFailure.UnsupportedGame or DownloadFailure.GameTooOld =>
                    Texts.GetMaps.DownloadTooNew(),
                DownloadFailure.Gone or DownloadFailure.NotFound => Texts.GetMaps.DownloadWithdrawn(),
                DownloadFailure.DailyLimit => Texts.GetMaps.DownloadDailyLimit(),
                _ => Texts.GetMaps.DownloadFailed()
            },
            DownloadState.Downloading => Texts.GetMaps.DownloadProgress(MapCard.SizeOf(received), MapCard.SizeOf(total)),
            _ => ProgressOf(state, "")
        };

        private static string ProgressOf(DownloadState state, string percent) => state switch
        {
            DownloadState.Waiting { Reason: WaitReason.Connection } => Texts.GetMaps.DownloadOffline(),
            DownloadState.Waiting or DownloadState.Queued => Texts.GetMaps.DownloadWaiting(),
            DownloadState.Paused => percent.Length > 0 ? Texts.GetMaps.PausedAt(Texts.Common.PercentValue(percent)) : Texts.GetMaps.DownloadPaused(),
            DownloadState.Installing => Texts.GetMaps.DownloadInstalling(),
            DownloadState.Downloading => percent.Length > 0 ? Texts.Common.PercentValue(percent) : "",
            _ => ""
        };
    }

    /// <summary>A mode of the list of modes, with how many maps it has.</summary>
    /// <param name="Mode">As the server writes it; null stands for every mode.</param>
    public sealed record MapModeChoice(string? Mode, TextBuilt<string> Label, TextBuilt<string> Count);

    /// <summary>The line of the day's limit of downloads, and the box that explains it.</summary>
    /// <param name="Left">How many are left, of how many.</param>
    /// <param name="Allowed">How many a day allows.</param>
    /// <param name="Taken">How many the day has had, and when the count starts again.</param>
    /// <param name="Few">Whether so few are left that the line stands out.</param>
    public sealed record DownloadLimitLine(TextBuilt<string> Left, TextBuilt<string> Allowed, TextBuilt<string> Taken, bool Few);

    /// <summary>Everything the page shows, apart from how far a preview has played.</summary>
    public sealed record GetMapsViewModel
    {
        public GetMapsPage Page { get; init; } = GetMapsPage.Loading;
        public IReadOnlyList<MapCard> Cards { get; init; } = Array.Empty<MapCard>();

        /// <summary>Whether the next maps are on their way, which placeholders stand for at the end of the list.</summary>
        public bool LoadingMore { get; init; }

        public bool Grid { get; init; } = true;

        /// <summary>How far the maps are scrolled, in pixels.</summary>
        public float Scroll { get; init; }

        /// <summary>The map the details are of.</summary>
        public MapCard? Current { get; init; }

        /// <summary>The place of <see cref="Current"/> in <see cref="Cards"/>; -1 without one.</summary>
        public int CurrentIndex { get; init; } = -1;

        public IReadOnlySet<long> Owned { get; init; } = new HashSet<long>();
        public IReadOnlySet<long> Chosen { get; init; } = new HashSet<long>();

        /// <summary>The place in <see cref="Queue"/> of each download, by the number of its map.</summary>
        public IReadOnlyDictionary<long, int> JobPlaces { get; init; } = new Dictionary<long, int>();

        /// <summary>The downloads in the order of the queue.</summary>
        public IReadOnlyList<MapJob> Queue { get; init; } = Array.Empty<MapJob>();

        /// <summary>What the column at the right shows.</summary>
        public GetMapsSide Side { get; init; }

        /// <summary>The downloads as the page lists them.</summary>
        public DownloadList Downloads { get; init; } = DownloadList.Empty;

        /// <summary>How far the downloads are together.</summary>
        public DownloadSummary Summary { get; init; } = DownloadSummary.None;

        /// <summary>How long they still take; null while that cannot be told.</summary>
        public TextBuilt<string>? TimeLeft { get; init; }

        /// <summary>What is asked before all downloads are cancelled; set while <see cref="Panel"/> is that question.</summary>
        public TextBuilt<string>? CancelQuestion { get; init; }

        /// <summary>Whether the player has unfolded the finished downloads.</summary>
        public bool ShowFinished { get; init; }

        /// <summary>How far the downloads are scrolled, and the finished ones in their own list, in pixels.</summary>
        public float QueueScroll { get; init; }

        public float FinishedScroll { get; init; }

        /// <summary>The download of the map with this number; null when there is none.</summary>
        public MapJob? JobOf(long number) => JobPlaces.TryGetValue(number, out int at) && at < Queue.Count ? Queue[at] : null;

        /// <summary>The free bytes of the drive the maps go to; null when the system does not say.</summary>
        public long? Free { get; init; }

        /// <summary>The cover pictures in view: a file, or null while it is on its way. A picture that never comes is not listed.</summary>
        public IReadOnlyDictionary<string, string?> Covers { get; init; } = new Dictionary<string, string?>();

        public string Query { get; init; } = "";
        public TextBuilt<string>? SearchHint { get; init; }
        public TextBuilt<string>? NothingFor { get; init; }
        public MapSort Sort { get; init; } = MapSort.Newest;
        public bool Ascending { get; init; }

        /// <summary>The ends of the difficulty range, from 0 to <see cref="GetMapsView.HighestRating"/>.</summary>
        public int Lowest { get; init; }

        public int Highest { get; init; } = GetMapsView.HighestRating;

        /// <summary>The range in words; null while it limits nothing.</summary>
        public TextBuilt<string>? RangeLine { get; init; }

        public bool UnownedOnly { get; init; }

        /// <summary>0 for any length, else short, medium or long.</summary>
        public int Length { get; init; }

        /// <summary>0 for any language, else its place among the languages offered.</summary>
        public int Language { get; init; }

        public string? Game { get; init; }
        public bool Explicit { get; init; } = true;
        public string? Mode { get; init; }

        /// <summary>Whether maps differ in mode, which shows the mode choice and the labels.</summary>
        public bool ManyModes { get; init; }

        /// <summary>Whether maps differ in game, which shows the game filter.</summary>
        public bool ManyGames { get; init; }

        public IReadOnlyList<MapModeChoice> Modes { get; init; } = Array.Empty<MapModeChoice>();
        public GetMapsPanel Panel { get; init; }

        /// <summary>The marked entry of the open list.</summary>
        public int PanelCursor { get; init; }

        public bool FiltersOn { get; init; }

        /// <summary>How many of the filters behind the Filters button are not at their start.</summary>
        public int Tucked { get; init; }

        public TextBuilt<string>? TuckedCount { get; init; }
        public GetMapsBanner Banner { get; init; }
        public TextBuilt<string>? ChosenLine { get; init; }
        public TextBuilt<string>? ShortLine { get; init; }
        public TextBuilt<string>? ChooseAllLine { get; init; }
        public TextBuilt<string>? DownloadChosenLine { get; init; }
        public TextBuilt<string>? FreeLine { get; init; }

        /// <summary>The day's limit of downloads; null while it is not known or a warning says that it is used up.</summary>
        public DownloadLimitLine? DownloadLimit { get; init; }

        public bool AllPaused => Summary.AllPaused;

        /// <summary>The map whose music is being fetched or played.</summary>
        public long? Preview { get; init; }

        /// <summary>The control that has the keyboard focus; null while the focus waits for the line above the list to come back.</summary>
        public GetMapsFocus? Focus { get; init; } = GetMapsFocus.List;

        /// <summary>Which button of the focused control has the focus; in the list of downloads a <see cref="DownloadButton"/>.</summary>
        public int FocusIndex { get; init; }

        /// <summary>The place in <see cref="Queue"/> of the download that has the focus; -1 for the heading of the failed ones.</summary>
        public int FocusedJob { get; init; } = -1;

        /// <summary>The pointer, on the canvas.</summary>
        public System.Numerics.Vector2? Hover { get; init; }

        public SongSelectUserPill? UserPill { get; init; }

        /// <summary>The sign-in card; set while <see cref="Page"/> is <see cref="GetMapsPage.SignIn"/>.</summary>
        public SignInCard? SignIn { get; init; }

        /// <summary>The account's panel, which there is while a player is signed in.</summary>
        public AccountPanel? Account { get; init; }
        public MenuRailStyle RailStyle { get; init; } = MenuRailStyle.IconsAndLabels;

        /// <summary>The rail entry whose name shows beside it, or -1.</summary>
        public int RailTooltip { get; init; } = -1;
    }
}
