using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using OpenRT.Accounts;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Framework.Bindables;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.Localization;
using OpenRT.MapDownloads;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using OpenRT.UI.Preview;
using Veldrid;

namespace OpenRT.UI.Screens
{
    /// <summary>What the page that searches and downloads maps needs from the game around it.</summary>
    public sealed class GetMapsEnvironment
    {
        /// <summary>The server, its list, the queue and which maps the player has. The game moves it on each tick.</summary>
        public required MapDownloadService Service { get; init; }

        public required CoverCache Covers { get; init; }
        public required MapPreviewPlayer Preview { get; init; }

        /// <summary>The sets of the library; null until it has been read.</summary>
        public Func<IReadOnlyList<BeatmapSet>?> Library { get; init; } = () => null;

        /// <summary>The time in milliseconds, which the page's delays and scrolling run on.</summary>
        public Func<double> NowMs { get; init; } = () => Environment.TickCount64;

        /// <summary>The header player's model, read on the update and the draw thread; null draws no player.</summary>
        public Func<NowPlaying?> Player { get; init; } = () => null;

        public Action<MusicPlayerAction, double> PlayerAction { get; init; } = (_, _) => { };
        public Func<SongSelectUserPill?> UserPill { get; init; } = () => null;

        /// <summary>Changes when <see cref="UserPill"/> would give another answer.</summary>
        public Func<object?> PillStamp { get; init; } = () => null;

        /// <summary>Changes when the parts of the header player would.</summary>
        public Func<object?> PlayerStamp { get; init; } = () => null;

        public Func<MenuRailStyle> RailStyle { get; init; } = () => MenuRailStyle.IconsAndLabels;

        /// <summary>Whether maps marked explicit are listed: the player's setting, which the filter changes.</summary>
        public BindableBool ShowExplicit { get; init; } = new(true);

        /// <summary>Opens what the rail entry at this position leads to.</summary>
        public Action<int> OpenRail { get; init; } = _ => { };

        public Action OpenProfile { get; init; } = () => { };

        /// <summary>Selects a map the player has in song select, leaving the page.</summary>
        public Action<ListedMap> PlayMap { get; init; } = _ => { };

        public Action PlayOwnMaps { get; init; } = () => { };
        public Action OpenMapsFolder { get; init; } = () => { };

        /// <summary>Opens a page in the player's web browser.</summary>
        public Action<string> OpenPage { get; init; } = _ => { };

        /// <summary>Posts a short notice.</summary>
        public Action<string, ToastType> Notify { get; init; } = (_, _) => { };

        /// <summary>The clipboard, which the sign-in card pastes from; null offers none.</summary>
        public ClipboardText? Clipboard { get; init; }

        /// <summary>The time of day, which the server's waits are told in.</summary>
        public Func<DateTimeOffset> Clock { get; init; } = () => DateTimeOffset.UtcNow;

        /// <summary>The player's time zone, which times of day are shown in.</summary>
        public TimeZoneInfo Zone { get; init; } = TimeZoneInfo.Local;

        /// <summary>The culture of the system's times, which says whether a day has 12 or 24 hours.</summary>
        public CultureInfo Culture { get; init; } = TimeCulture.OfSystem();
    }

    /// <summary>
    /// The page that searches and downloads maps: its search and filters, focus and pointer, and its input, all on the update
    /// thread. It asks the server, the disk and the queue on workers only. Each tick <see cref="Publish"/> hands the draw
    /// thread a whole snapshot when something changed, so drawing reads nothing that changes under it and a tick at rest
    /// builds nothing.
    /// </summary>
    public sealed partial class GetMapsScreen : IDisposable
    {
        // How long after the last typed character the search is asked.
        private const double TypingPauseMs = 250.0;
        // How many pages are asked for on the way to one map the player does not have.
        private const int PagesToFindUnowned = 10;
        // How often the free space is looked at again, which does not tell when it changes.
        private const double LookAgainMs = 1000.0;
        // How often the service is asked whether the maps the player has have changed.
        private const double OwnedAgainMs = 100.0;
        // How many downloads are added, paused, resumed or tried again in one step, however many a press asks for.
        private const int DownloadsPerStep = 20;
        private const int LowestPitchRowsBeforeMore = 2;
        // A shorter wait that the server asks for is not worth a warning that moves the list down and back.
        private const double WaitShownAfterMs = 3000.0;
        // How long after a lost connection the server is asked again by itself.
        private const double AskAgainMs = 15_000.0;

        private static readonly string[] Languages = { "English", "Japanese", "Instrumental", "Other" };
        private static readonly GetMapsFocus[] Stops = Enum.GetValues<GetMapsFocus>();
        private static readonly IReadOnlySet<long> NoMaps = new HashSet<long>();

        private sealed record Snapshot(GetMapsViewModel Model);

        // A frame as drawn: a click acts on the maps that were seen, whatever has changed since.
        private sealed record DrawnFrame(IReadOnlyList<GetMapsHit> Hits, Snapshot? Shot);

        private static readonly DrawnFrame NothingDrawn = new(Array.Empty<GetMapsHit>(), null);

        /// <summary>Everything a snapshot is made from, compared without building one.</summary>
        private readonly record struct Stamp(
            (long Changes, MapSearchState Search, MapCounts? Counts, object? Library, object Downloads, long? Free, object? Account, DailyDownloads? Today, DateTimeOffset? UsedUpUntil) Data,
            (int Covers, float Scroll, object? Pill, object? Player, MenuRailStyle Rail, object Words) View,
            (long? Number, bool Sounding) Preview);

        private readonly GetMapsEnvironment environment;
        private readonly MapDownloadService service;
        private readonly DownloadQueue downloads;
        private readonly CoverCache covers;
        private readonly MapPreviewPlayer preview;
        private readonly GetMapsView view = new();
        private readonly SongListScroll scroller = new();
        private readonly ConditionalWeakTable<ListedMap, MapCard> built = new();

        private bool isOpen;
        // Counts every change the player makes, for the stamp.
        private long changes;

        private string text = "";
        private double askAtMs = double.PositiveInfinity;
        private MapSort sort = MapSort.Newest;
        private bool ascending;
        private int lowest;
        private int highest = GetMapsView.HighestRating;
        private bool unownedOnly;
        private int length;
        private int language;
        private string? game;
        private string? mode;
        private bool grid = true;

        private GetMapsPanel panel;
        private int panelCursor;
        private GetMapsFocus focus = GetMapsFocus.List;
        private int focusIndex;
        private int railEntry;
        private long current;
        // The free bytes of the drive as last asked; null while they are not measured.
        private long? free;
        private double lookDueMs;
        private double ownedDueMs;
        private int ownedVersion;
        private bool ownedStale;
        // Since when the list has waited because the server asked to, and whether that has lasted long enough to be said.
        private double? waitingSinceMs;
        private bool waitShown;
        // When a lost connection is asked about again, and the warning that stays while that asks.
        private double? retryDueMs, checkDueMs;
        private GetMapsBanner heldBanner;
        // What a press asked of many downloads and is still to be done.
        private readonly Queue<Action> pending = new();

        // The maps as they are listed, and what they were made from.
        private List<MapCard> cards = new();
        private GetMapsPage page = GetMapsPage.Loading;
        private MapSearchState? listedState;
        // The words the close matches were found for.
        private string closeQuery = "";
        // Where the marked map was last found in the list.
        private int currentAt;
        // How many listed maps could be chosen, and the bytes of those that are.
        private int choosable;
        private long chosenBytes;
        private object? listedLibrary;
        private int listedDone;
        private bool listedUnownedOnly;
        private readonly HashSet<long> owned = new();
        private IReadOnlySet<long> ownedShown = NoMaps;
        private int autoPages;

        // The chosen maps in the order they were chosen.
        private readonly List<MapCard> chosen = new();
        private IReadOnlySet<long> chosenShown = NoMaps;
        private readonly Dictionary<long, MapCard> known = new();
        private List<MapJob> queue = new();
        // The place of each download in the queue, by the number of its map.
        private Dictionary<long, int> places = new();
        private IReadOnlyList<MapDownload>? jobsFrom;
        // Counted when the downloads change, so that a step which changes none of them does not go through them.
        private int finished;
        private GetMapsBanner jobBanner;
        private bool limited, connectionWaits;
        private readonly List<string> wantedCovers = new();

        private IReadOnlyList<MapModeChoice> modes = Array.Empty<MapModeChoice>();
        private IReadOnlyList<string> games = Array.Empty<string>();
        private long? totalMaps;
        private MapCounts? modesFrom;

        private volatile Snapshot? published;
        private volatile DrawnFrame drawn = NothingDrawn;
        private Stamp publishedStamp;
        private double updatedAtMs;

        public GetMapsScreen(GetMapsEnvironment environment)
        {
            this.environment = environment ?? throw new ArgumentNullException(nameof(environment));
            service = environment.Service;
            downloads = service.Downloads;
            covers = environment.Covers;
            preview = environment.Preview;
        }

        public bool IsOpen => System.Threading.Volatile.Read(ref isOpen);

        public FocusVisibility Visibility { get; set; } = new();
        public float SmallestTextSize { get; private set; } = float.MaxValue;

        public GetMapsFocus Focus => focus;
        public GetMapsPanel Panel => panel;
        public string Query => text;

        /// <summary>What the next frame shows; null before the page was first opened.</summary>
        public GetMapsViewModel? Model => published?.Model;

        /// <summary>What the last drawn frame can be clicked on.</summary>
        public IReadOnlyList<GetMapsHit> Hits => drawn.Hits;

        public void Open()
        {
            if (IsOpen) return;
            CancelPointer();
            hover = null;
            panel = GetMapsPanel.None;
            focus = GetMapsFocus.List;
            focusIndex = 0;
            OpenSide();
            drawn = NothingDrawn;
            published = null;
            updatedAtMs = environment.NowMs();
            lookDueMs = updatedAtMs;
            ownedDueMs = updatedAtMs;
            covers.ForgetFailures();
            System.Threading.Volatile.Write(ref isOpen, true);
            cardUp = false;
            if (Account?.State is AccountState.ServerAway { StillSignedIn: true, Fault: MapFault.GameTooOld }) Account.Check();
            TakeAccount(updatedAtMs);
            TakeCard();
            Account?.AskDownloads();
            // A list already there stays; one that failed is asked for again.
            Ask();
            changes++;
            Publish();
        }

        public void Close()
        {
            if (!IsOpen) return;
            System.Threading.Volatile.Write(ref isOpen, false);
            CancelPointer();
            preview.Stop();
            ForgetPassword();
            askingSignOut = false;
            doneUntilMs = null;
        }

        public void Dispose()
        {
            preview.Dispose();
            covers.Dispose();
        }

        /// <summary>Moves the page on (update thread, each tick). Closed, it only finishes what a press asked of the downloads.</summary>
        public void Update()
        {
            DoPending();
            double now = environment.NowMs();
            TakeAccount(now);
            if (!IsOpen) return;
            TakeCard();
            UpdateCard();
            AskAgain(now);
            Account?.KeepDownloadsCurrent();
            if (now >= askAtMs) Ask();
            if (now >= lookDueMs)
            {
                lookDueMs = now + LookAgainMs;
                free = service.FreeBytes;
            }
            if (now >= ownedDueMs)
            {
                ownedDueMs = now + OwnedAgainMs;
                int version = service.PresenceVersion();
                if (version != ownedVersion)
                {
                    ownedVersion = version;
                    ownedStale = true;
                    changes++;
                }
            }
            NoteWait(now);
            covers.Update();
            preview.Update(now);
            double elapsed = now - updatedAtMs;
            updatedAtMs = now;
            if (scroller.IsEasing) scroller.Update(elapsed);
            UpdateHold(now);
            UpdatePace(now);
            Publish();
        }

        // The wait lasts until the list is answered, also while it is asked again in between.
        private void NoteWait(double now)
        {
            var state = service.Search.State;
            if (state.Phase is not (SearchPhase.Loading or SearchPhase.LoadingMore))
            {
                waitingSinceMs = null;
                waitShown = false;
                return;
            }
            if (state.RetryAt != null) waitingSinceMs ??= now;
            if (waitShown || waitingSinceMs is not { } since || now - since < WaitShownAfterMs) return;
            waitShown = true;
            changes++;
        }

        // A further page and a sign-in that the lost connection left open are asked for again, not only at a press.
        private void AskAgain(double now)
        {
            // Asking again does not make the game newer, so a game that is too old asks once each time the page opens.
            if (Account is { State: AccountState.ServerAway { StillSignedIn: true, Fault: not MapFault.GameTooOld } } account)
            {
                checkDueMs ??= now + AskAgainMs;
                if (now >= checkDueMs)
                {
                    checkDueMs = null;
                    account.Check();
                    AccountChanged();
                }
            }
            else
            {
                checkDueMs = null;
            }

            var state = service.Search.State;
            if (!cardUp && state is { Phase: SearchPhase.Failed, Maps.Count: > 0, Failure.Fault: MapFault.Offline or MapFault.Unreachable })
            {
                retryDueMs ??= now + AskAgainMs;
                if (now < retryDueMs) return;
                retryDueMs = null;
                // The warning that the page did not come stays while it asks, so that the list does not move down and back. One
                // about the downloads stands or goes with them.
                heldBanner = published?.Model.Banner is { } shown and (GetMapsBanner.ConnectionLost or GetMapsBanner.ServerUnreachable)
                    ? shown : GetMapsBanner.None;
                service.Search.Retry();
                changes++;
            }
            else
            {
                retryDueMs = null;
                if (state.Phase != SearchPhase.LoadingMore) heldBanner = GetMapsBanner.None;
            }
        }

        private void DoPending()
        {
            for (int i = 0; i < DownloadsPerStep && pending.Count > 0; i++) pending.Dequeue()();
        }

        // ---------------------------------------------------------------- the question

        private MapQuery BuildQuery() => new()
        {
            Text = text.Trim() is { Length: > 0 } words ? words : null,
            Mode = mode,
            Game = game,
            MinRating = lowest > 0 ? lowest : null,
            MaxRating = highest < GetMapsView.HighestRating ? highest : null,
            MinLengthSeconds = length == 2 ? 120 : length == 3 ? 241 : null,
            MaxLengthSeconds = length == 1 ? 119 : length == 2 ? 240 : null,
            Language = language > 0 ? Languages[language - 1] : null,
            IncludeExplicit = environment.ShowExplicit.Value,
            Sort = sort,
            Ascending = sort == MapSort.Newest ? null : ascending
        };

        private void Ask()
        {
            askAtMs = double.PositiveInfinity;
            // The list is asked for once somebody is signed in.
            if (SignInShows) return;
            var query = BuildQuery();
            if (query != service.Search.State.Query)
            {
                scroller.Reset();
                current = 0;
                autoPages = 0;
            }
            service.Search.Show(query);
        }

        // A change of what is asked for: the typed words wait for a pause, everything else is asked at once.
        private void Requery(bool typing = false)
        {
            changes++;
            if (typing) askAtMs = environment.NowMs() + TypingPauseMs;
            else Ask();
        }

        private void Retry()
        {
            covers.ForgetFailures();
            service.Search.Retry();
            foreach (var job in queue)
            {
                if (job.Item.State is DownloadState.Waiting { Reason: not WaitReason.TooManyRequests }
                    or DownloadState.Failed
                    {
                        Reason: DownloadFailure.NoSpace or DownloadFailure.Unwritable or DownloadFailure.Closed
                            or DownloadFailure.UsedByAnotherWindow or DownloadFailure.DailyLimit
                    })
                {
                    long number = job.Item.Number;
                    pending.Enqueue(() => downloads.Retry(number));
                }
            }
            DoPending();
            changes++;
        }

        private bool FiltersOn => text.Length > 0 || lowest > 0 || highest < GetMapsView.HighestRating || length > 0 || language > 0
            || game != null || unownedOnly;

        // The mode and the explicit switch say what the player wants to see at all, so clearing leaves them.
        private void ClearFilters()
        {
            MenuClick.AskIf(FiltersOn);
            text = "";
            lowest = 0;
            highest = GetMapsView.HighestRating;
            length = 0;
            language = 0;
            game = null;
            unownedOnly = false;
            Requery();
        }

        // ---------------------------------------------------------------- publishing

        /// <summary>Hands the draw thread the page as it is now, when something on it changed.</summary>
        public void Publish()
        {
            if (!IsOpen) return;
            var search = service.Search;
            var state = search.State;
            var library = environment.Library();
            var items = downloads.Items;
            var stamp = new Stamp(
                (changes, state, search.Counts, library, items, free, Account?.State, Account?.DownloadsToday, Account?.DownloadsUsedUpUntil),
                (covers.Version, scroller.Position, environment.PillStamp(), environment.PlayerStamp(), environment.RailStyle(),
                    TextStore.Current),
                (preview.Number, preview.Sounding));
            if (published != null && stamp == publishedStamp)
            {
                if (pending.Count == 0) settling = false;
                return;
            }
            publishedStamp = stamp;

            UpdateModes(search.Counts);
            UpdateJobs(items);
            UpdateCards(state, library);
            if (pending.Count == 0) settling = false;
            UpdateScroll();
            if (SignInShows)
            {
                if (doneUntilMs == null && !Offers(focus)) focus = StartOfCard();
                wantedCovers.Clear();
                published = new Snapshot(BuildCard());
            }
            else
            {
                LoadMoreWhenNear(state);
                // What lay open over the page is gone with it and takes no more keys. The account's panel is on this page too.
                if (IsUnavailable && panel is not (GetMapsPanel.None or GetMapsPanel.Account)) panel = GetMapsPanel.None;
                // While maps are on their way the focus stays where it is, so that it is on the list once that is there, and it
                // waits for the line above the list in the same way. A page that cannot be used has its own button to try again.
                if (page != GetMapsPage.Loading && (focus != GetMapsFocus.Banner || IsUnavailable) && !Offers(focus))
                {
                    if (IsInDownloads) LeaveGoneControl();
                    else
                    {
                        focus = DefaultFocus();
                        focusIndex = 0;
                    }
                }
                published = new Snapshot(BuildModel(service.Search.State));
            }
            covers.Want(wantedCovers);
            covers.Update();
        }

        private void UpdateModes(MapCounts? counts)
        {
            if (ReferenceEquals(counts, modesFrom)) return;
            modesFrom = counts;
            if (counts == null) return;
            var choices = new List<MapModeChoice>();
            long total = 0;
            var names = new List<string>();
            foreach (var entry in counts.Games)
            {
                if (entry.Maps <= 0 || names.Count >= 8) continue;
                total += entry.Maps;
                names.Add(entry.Game);
            }
            games = names;
            totalMaps = names.Count > 0 ? total : null;

            var offered = new List<ModeCount>();
            foreach (var entry in counts.Modes)
            {
                if (entry.Maps > 0 && offered.Count < 24) offered.Add(entry);
            }
            // The mode of the whole keyboard stands before the key counts, which go from the fewest keys up.
            offered.Sort((x, y) => ModeOrder(x.Mode).CompareTo(ModeOrder(y.Mode)));
            if (offered.Count > 1)
            {
                choices.Add(ChoiceOf(null, total));
                foreach (var entry in offered) choices.Add(ChoiceOf(entry.Mode, entry.Maps));
            }
            modes = choices;
        }

        private static int ModeOrder(string mode)
        {
            if (MapCard.IsTyping(mode)) return 0;
            int k = mode.IndexOf('k');
            return k > 0 && int.TryParse(mode.AsSpan(0, k), out int keys) ? keys * 2 + (mode.EndsWith('s') ? 1 : 0) : int.MaxValue;
        }

        private static MapModeChoice ChoiceOf(string? choice, long maps) => new(choice,
            new TextBuilt<string>(() => choice == null ? Texts.GetMaps.ModeAll() : MapCard.ModeName(MapCard.Clean(choice, 12))),
            new TextBuilt<string>(() => Texts.GetMaps.MapCount(maps)));

        private MapCard CardOf(ListedMap map)
        {
            var card = built.GetValue(map, MapCard.Of);
            known[card.Number] = card;
            return card;
        }

        private void UpdateCards(MapSearchState state, IReadOnlyList<BeatmapSet>? library)
        {
            bool relisted = !ReferenceEquals(state, listedState);
            bool reowned = ownedStale || !ReferenceEquals(library, listedLibrary) || finished != listedDone;
            ownedStale = false;
            if (!relisted && !reowned && unownedOnly == listedUnownedOnly) return;
            listedState = state;
            listedLibrary = library;
            listedDone = finished;
            listedUnownedOnly = unownedOnly;

            bool close = state.Maps.Count == 0 && state.CloseMatches.Count > 0;
            var source = close ? state.CloseMatches : state.Maps;
            // The maps of the question before stay until the answer to the new one arrives.
            bool stale = state.Phase == SearchPhase.Loading && cards.Count > 0;

            if (stale)
            {
                if (reowned) Own(cards);
                // Close matches stay named as such until the answer says what the new list is.
                if (page != GetMapsPage.CloseMatches) page = GetMapsPage.Results;
                CountChoosable();
                return;
            }

            var all = new List<MapCard>(source.Count);
            for (int i = 0; i < source.Count; i++) all.Add(CardOf(source[i]));
            if (reowned) owned.Clear();
            Own(all);
            int at = IndexOfCurrent();
            cards = unownedOnly ? all.FindAll(card => !owned.Contains(card.Number)) : all;
            // A map that left the list, such as one that has just arrived, leaves the mark to the one in its place.
            if (at >= 0 && cards.Count > 0 && IndexOfCurrent() < 0) current = cards[Math.Min(at, cards.Count - 1)].Number;

            page = state.Phase switch
            {
                SearchPhase.Failed when source.Count == 0 => state.Failure?.Fault switch
                {
                    MapFault.Offline => GetMapsPage.Offline,
                    MapFault.Closed => GetMapsPage.Closed,
                    MapFault.GameTooOld => GetMapsPage.GameTooOld,
                    // The session has just ended, which the account says at the next step.
                    MapFault.SignInNeeded or MapFault.SessionEnded or MapFault.Suspended or MapFault.Closing
                        when Account is { Session.Token: null } => GetMapsPage.Loading,
                    _ => GetMapsPage.Unreachable
                },
                SearchPhase.Idle or SearchPhase.Loading => GetMapsPage.Loading,
                _ when source.Count == 0 => GetMapsPage.NothingFound,
                _ when cards.Count == 0 => state.Phase == SearchPhase.LoadingMore || (state.HasMore && autoPages < PagesToFindUnowned)
                    ? GetMapsPage.Loading
                    : state.HasMore ? GetMapsPage.OwnedSoFar : GetMapsPage.AllOwned,
                _ => close ? GetMapsPage.CloseMatches : GetMapsPage.Results
            };
            if (page == GetMapsPage.CloseMatches) closeQuery = state.Query?.Text ?? "";

            // A chosen map the player now has, or that the filters took away, is no longer chosen.
            bool explicitShown = environment.ShowExplicit.Value;
            if (chosen.RemoveAll(card => owned.Contains(card.Number) || (!explicitShown && card.Explicit)) > 0) ChoiceChanged();
            CountChoosable();
            if (relisted) CoverJobs();
        }

        // A download that was there before its map was listed, such as one of an earlier run, gets the map's cover.
        private void CoverJobs()
        {
            List<MapJob>? next = null;
            for (int i = 0; i < queue.Count; i++)
            {
                if (queue[i].Cover != null || !known.TryGetValue(queue[i].Item.Number, out var card) || card.Cover == null) continue;
                (next ??= new List<MapJob>(queue))[i] = MapJob.Of(queue[i].Item, card);
            }
            if (next != null) queue = next;
        }

        // Which of these maps the player has, as the service last indexed the library and the downloads.
        private void Own(List<MapCard> list)
        {
            foreach (var card in list)
            {
                if (service.Presence(card.Map) == MapPresence.Present) owned.Add(card.Number);
                else owned.Remove(card.Number);
            }
            ownedShown = new HashSet<long>(owned);
        }

        private void LoadMoreWhenNear(MapSearchState state)
        {
            if (state.Phase != SearchPhase.Ready || !state.HasMore) return;
            var area = GetMapsView.ResultsArea(grid, false, false, chosen.Count > 0);
            float content = GetMapsView.RowsOf(cards.Count, grid) * GetMapsView.Pitch(grid);
            bool near = cards.Count == 0
                ? unownedOnly
                : scroller.Target + area.Height > content - LowestPitchRowsBeforeMore * GetMapsView.Pitch(grid);
            // With the maps the player has hidden, pages can come without one to show, so only so many are asked for unattended.
            if (!near || (unownedOnly && autoPages >= PagesToFindUnowned)) return;
            if (unownedOnly) autoPages++;
            service.Search.LoadMore();
        }

        // A download that did not change keeps what was built for it, and a change of none but its progress keeps the places.
        private void UpdateJobs(IReadOnlyList<MapDownload> items)
        {
            if (ReferenceEquals(items, jobsFrom) && !settling) return;
            jobsFrom = items;
            var next = new List<MapJob>(items.Count);
            bool moved = items.Count != queue.Count, regrouped = settling;
            int done = 0, left = 0;
            bool full = false, unwritable = false, closed = false, elsewhere = false, offline = false, refused = false, old = false;
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var before = places.TryGetValue(item.Number, out int at) ? queue[at] : null;
                var job = before != null && ReferenceEquals(before.Item, item) ? before : MapJob.Of(item, known.GetValueOrDefault(item.Number));
                next.Add(job);
                if (before != null && !ReferenceEquals(before, job))
                {
                    regrouped |= DownloadList.GroupOf(before.Item.State) != DownloadList.GroupOf(item.State);
                    if (item.State is DownloadState.Downloading) arrived += Math.Max(0L, item.ReceivedBytes - before.Item.ReceivedBytes);
                }
                moved = moved || queue[i].Item.Number != item.Number || queue[i].Refused != job.Refused;
                if (job.Finished) done++;
                if (job.Active) left++;
                switch (item.State)
                {
                    case DownloadState.Failed { Reason: var reason }:
                        full |= reason == DownloadFailure.NoSpace;
                        unwritable |= reason == DownloadFailure.Unwritable;
                        closed |= reason == DownloadFailure.Closed;
                        elsewhere |= reason == DownloadFailure.UsedByAnotherWindow;
                        refused |= reason == DownloadFailure.DailyLimit;
                        old |= reason == DownloadFailure.GameTooOld;
                        break;
                    case DownloadState.Waiting { Reason: var wait }:
                        closed |= wait == WaitReason.Closed;
                        offline |= wait == WaitReason.Connection;
                        break;
                }
            }
            queue = next;
            finished = done;
            // The sizes of what was taken off the list count until nothing is left to download.
            if (left == 0) dismissed = 0;
            summary = DownloadSummary.Of(queue, dismissed);
            connectionWaits = offline;
            limited = refused;
            // Nothing else that is mended lets a game that is too old download.
            jobBanner = old ? GetMapsBanner.GameTooOld
                : full ? GetMapsBanner.DriveFull
                : unwritable ? GetMapsBanner.CannotSave
                : elsewhere ? GetMapsBanner.AnotherWindow
                : closed ? GetMapsBanner.DownloadsClosed
                : GetMapsBanner.None;
            if (moved)
            {
                var numbers = new Dictionary<long, int>(queue.Count);
                for (int i = 0; i < queue.Count; i++) numbers[queue[i].Item.Number] = i;
                places = numbers;
            }
            if (moved || regrouped) UpdateList();
            // With nothing left to cancel there is nothing to ask. A late press of Enter then does nothing on the tab.
            if (panel == GetMapsPanel.CancelAll && summary.Unfinished == 0)
            {
                panel = GetMapsPanel.None;
                FocusTabs(GetMapsSide.Downloads);
            }
            if (!moved) return;
            if (chosen.RemoveAll(card => !Choosable(card)) > 0) ChoiceChanged();
            CountChoosable();
        }

        private MapJob? JobOf(long number) => places.TryGetValue(number, out int at) ? queue[at] : null;

        private void CountChoosable()
        {
            int count = 0;
            foreach (var card in cards)
            {
                if (Choosable(card)) count++;
            }
            choosable = count;
        }

        private void ChoiceChanged()
        {
            var numbers = new HashSet<long>();
            long bytes = 0;
            foreach (var card in chosen)
            {
                numbers.Add(card.Number);
                bytes += Math.Clamp(card.Map.TotalBytes, 0L, 1L << 50);
            }
            chosenShown = numbers;
            chosenBytes = bytes;
            changes++;
        }

        private int IndexOfCurrent()
        {
            if (currentAt < cards.Count && cards[currentAt].Number == current) return currentAt;
            for (int i = 0; i < cards.Count; i++)
            {
                if (cards[i].Number == current) return currentAt = i;
            }
            return -1;
        }

        private MapCard? Current
        {
            get
            {
                int at = IndexOfCurrent();
                return at >= 0 ? cards[at] : cards.Count > 0 ? cards[0] : null;
            }
        }

        private bool Choosable(MapCard card) => !owned.Contains(card.Number) && JobOf(card.Number) is null or { Refused: true };

        // What holds for every download is said once, above the list, and not on each map: what the player has to mend first, then
        // what the server or the connection keeps back, and last the good news, which waits.
        private GetMapsBanner BannerOf(MapSearchState state)
        {
            if (jobBanner != GetMapsBanner.None) return jobBanner;
            // Downloads refused for a used up day are kept over days and accounts, so they alone say nothing of today.
            if (limited && IsUsedUp) return GetMapsBanner.DailyLimit;
            if (heldBanner != GetMapsBanner.None && state.Phase == SearchPhase.LoadingMore) return heldBanner;
            if (state.Phase == SearchPhase.Failed && state.Maps.Count > 0
                && state.Failure?.Fault is not (MapFault.SignInNeeded or MapFault.SessionEnded or MapFault.Suspended or MapFault.Closing))
            {
                return state.Failure?.Fault switch
                {
                    MapFault.Closed => GetMapsBanner.ServerClosed,
                    MapFault.Offline => GetMapsBanner.ConnectionLost,
                    MapFault.GameTooOld => GetMapsBanner.GameTooOld,
                    _ => GetMapsBanner.ServerUnreachable
                };
            }
            if (connectionWaits) return GetMapsBanner.ConnectionLost;
            if (waitShown && state.Phase is SearchPhase.Loading or SearchPhase.LoadingMore) return GetMapsBanner.ServerBusy;
            return limited && Account?.DownloadsToday is { Left: > 0 } ? GetMapsBanner.DownloadsAgain : GetMapsBanner.None;
        }

        // At midnight a warning that is shown stays until the number of the new day has come or failed to come, so that the line
        // does not blink and keeps the focus.
        private bool IsUsedUp => Account?.DownloadsUsedUpUntil is { } until
            && (environment.Clock() < until || published?.Model.Banner == GetMapsBanner.DailyLimit);

        private GetMapsViewModel BuildModel(MapSearchState state)
        {
            var banner = BannerOf(state);
            var area = GetMapsView.ResultsArea(grid, banner != GetMapsBanner.None, page == GetMapsPage.CloseMatches, chosen.Count > 0);
            // A list that shrank under the view would otherwise lie past its end.
            int rows = GetMapsView.RowsOf(cards.Count, grid);
            scroller.ScrollBy(0f, rows, GetMapsView.Pitch(grid), area.Height - GetMapsView.ListPad);
            if (scroller.Position > Math.Max(0f, rows * GetMapsView.Pitch(grid) - area.Height + GetMapsView.ListPad))
                scroller.DragBy(0f, rows, GetMapsView.Pitch(grid), area.Height - GetMapsView.ListPad);

            var card = page is GetMapsPage.Results or GetMapsPage.CloseMatches ? Current : null;
            if (card != null) current = card.Number;

            int chosenCount = chosen.Count;
            long chosenSize = chosenBytes;
            int open = choosable;
            long? known = free;
            bool tight = known is long room && chosenSize > room;
            bool explicitShown = environment.ShowExplicit.Value;
            int low = lowest, high = highest, hiddenFilters = (length > 0 ? 1 : 0) + (language > 0 ? 1 : 0) + (game != null ? 1 : 0)
                + (explicitShown ? 0 : 1) + (modes.Count > 0 && unownedOnly ? 1 : 0);
            string query = closeQuery;
            long? total = totalMaps;
            int unfinished = summary.Unfinished;

            return new GetMapsViewModel
            {
                Page = page,
                Cards = cards,
                LoadingMore = state.Phase == SearchPhase.LoadingMore,
                Grid = grid,
                Scroll = scroller.Position,
                Current = card,
                CurrentIndex = card == null ? -1 : Math.Max(0, IndexOfCurrent()),
                Owned = ownedShown,
                Chosen = chosenShown,
                JobPlaces = places,
                Queue = queue,
                Side = side,
                Downloads = list,
                Summary = summary,
                TimeLeft = pace.Minutes is { } minutes ? new TextBuilt<string>(() => Texts.GetMaps.TimeLeft(minutes)) : null,
                CancelQuestion = panel == GetMapsPanel.CancelAll
                    ? new TextBuilt<string>(() => Texts.GetMaps.CancelAllQuestion(unfinished)) : null,
                ShowFinished = showFinished,
                QueueScroll = queueScroll,
                FinishedScroll = finishedScroll,
                Free = known,
                Covers = CoversInView(card, area.Height),
                Query = text,
                SearchHint = total is long count ? new TextBuilt<string>(() => Texts.GetMaps.SearchAllHint(count)) : null,
                NothingFor = page == GetMapsPage.CloseMatches ? new TextBuilt<string>(() => Texts.GetMaps.NothingFoundFor(query.Trim())) : null,
                Sort = sort,
                Ascending = ascending,
                Lowest = low,
                Highest = high,
                RangeLine = RangeOf(low, high),
                UnownedOnly = unownedOnly,
                Length = length,
                Language = language,
                Game = game,
                Explicit = explicitShown,
                Mode = mode,
                ManyModes = modes.Count > 0,
                ManyGames = games.Count > 1,
                Modes = modes,
                Panel = panel,
                PanelCursor = panelCursor,
                FiltersOn = FiltersOn,
                Tucked = hiddenFilters,
                TuckedCount = hiddenFilters > 0 ? hiddenFilters.ToString(CultureInfo.InvariantCulture) : null,
                Banner = banner,
                ChosenLine = chosenCount > 0
                    ? new TextBuilt<string>(() => Texts.GetMaps.ChosenSummary(chosenCount, MapCard.SizeOf(chosenSize))) : null,
                ShortLine = tight && chosenCount > 0 ? new TextBuilt<string>(() => Texts.GetMaps.OnlyFree(MapCard.SizeOf(known!.Value))) : null,
                ChooseAllLine = open > chosenCount ? new TextBuilt<string>(() => Texts.GetMaps.ChooseAll(open)) : null,
                DownloadChosenLine = chosenCount > 0 ? new TextBuilt<string>(() => Texts.GetMaps.DownloadChosen(chosenCount)) : null,
                FreeLine = known is long spare ? new TextBuilt<string>(() => MapCard.SizeOf(spare)) : null,
                DownloadLimit = LimitShown(banner) is { } day ? LimitOf(day, environment.Zone, environment.Culture) : null,
                Preview = preview.Number,
                Focus = IsLineGone ? null : focus,
                FocusIndex = focus == GetMapsFocus.Queue ? (int)ButtonNow : focusIndex,
                FocusedJob = focus == GetMapsFocus.Queue && places.TryGetValue(focusedMap, out int focused) ? focused : -1,
                Hover = hover,
                UserPill = environment.UserPill(),
                Account = PanelOfAccount(),
                RailStyle = environment.RailStyle(),
                RailTooltip = NamedRailEntry()
            };
        }

        // The day whose limit the page shows. The warning of a used up day says it already.
        private DailyDownloads? LimitShown(GetMapsBanner banner) =>
            Account?.DownloadsToday is { } day && (day.Left > 0 || banner != GetMapsBanner.DailyLimit) ? day : null;

        internal static DownloadLimitLine LimitOf(DailyDownloads day, TimeZoneInfo zone, CultureInfo culture) => new(
            new TextBuilt<string>(() => Texts.GetMaps.LeftOfAllowance(day.Left, day.Allowance)),
            new TextBuilt<string>(() => Texts.GetMaps.DownloadLimitTip(day.Allowance)),
            new TextBuilt<string>(() => Texts.GetMaps.DownloadsTakenTip(day.Used, TextNames.TimeOfDay(day.NextDay, zone, culture))),
            day.AreFew);

        private static TextBuilt<string>? RangeOf(int low, int high)
        {
            bool bottom = low <= 0, top = high >= GetMapsView.HighestRating;
            if (bottom && top) return null;
            return new TextBuilt<string>(() => top ? Texts.GetMaps.RangeFrom(low)
                : bottom ? Texts.GetMaps.RangeUpTo(high)
                : Texts.GetMaps.RangeBetween(low, high));
        }

        // ---------------------------------------------------------------- covers

        // The pictures of the maps in view, of the one the details are of and of the downloads in view.
        private void ListCovers(MapCard? card, float areaHeight)
        {
            wantedCovers.Clear();
            var (first, count) = GetMapsView.Visible(scroller.Position, cards.Count, grid, areaHeight);
            if (card?.Cover != null) wantedCovers.Add(card.Cover);
            for (int i = first; i < first + count; i++)
            {
                if (cards[i].Cover is { } hash) wantedCovers.Add(hash);
            }
            ListDownloadCovers();
        }

        private Dictionary<string, string?> CoversInView(MapCard? card, float areaHeight)
        {
            ListCovers(card, areaHeight);
            var inView = new Dictionary<string, string?>(wantedCovers.Count, StringComparer.Ordinal);
            foreach (string hash in wantedCovers)
            {
                if (covers.PathOf(hash) is { } path) inView[hash] = path;
                else if (covers.IsPending(hash)) inView[hash] = null;
            }
            return inView;
        }

        // ---------------------------------------------------------------- drawing

        /// <summary>Draws the latest snapshot (draw thread).</summary>
        public void Draw(VeldridRenderer renderer, Func<PreviewChart, UiSkin> theme, UiImageCache images, PreviewChart backdrop)
        {
            if (published is not { } snapshot) return;
            UiPainter.ResetTextSizeTracking();
            renderer.SetVirtualViewport(GetMapsView.Width, GetMapsView.Height);
            images.BeginFrame();
            var p = new UiPainter(renderer, theme(backdrop), images);
            bool ring = Visibility.Visible;
            // A frame that looks like the last one keeps its list of parts, so that a page at rest builds none.
            var before = drawn;
            bool same = ReferenceEquals(before.Shot, snapshot);
            var hits = same ? null : new List<GetMapsHit>(128);
            view.Draw(p, snapshot.Model, hits, preview.Progress, environment.Player(), backdrop.BackgroundPath, ring);
            SmallestTextSize = UiPainter.SmallestTextSize;
            if (hits != null) drawn = new DrawnFrame(hits, snapshot);
        }
    }
}
