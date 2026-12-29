using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using OpenRT.Accounts;
using OpenRT.Configuration;
using OpenRT.Localization;
using OpenRT.MapDownloads;
using OpenRT.UI.Kit;
using OpenRT.UI.Screens;

namespace OpenRT.UI.Preview
{
    /// <summary>The page of maps in each of its states, over invented maps, for captures and audits.</summary>
    public static class GetMapsScenes
    {
        private const long Megabyte = 1024 * 1024;

        private sealed record Sample(string Title, string Artist, string Mapper, int Seconds, double Megabytes, string Game,
            (string Mode, double?[] Ratings)[] Sets, bool Explicit = false);

        private static readonly Sample[] Samples =
        {
            new("Lantern Parade", "Mirei Aozora", "tinfern", 182, 6.2, "rhythmtyper", new[] { ("30k", new double?[] { 9.1, 21.4, 33.8 }) }),
            new("Frost Arcade", "Kestrel Unit", "mossby", 138, 5.1, "osu", new[] { ("4k", new double?[] { 24.6, null }) }),
            new("Clockwork Koi", "Hana Iwase", "quillon", 227, 14.8, "rhythmtyper",
                new[] { ("30k", new double?[] { 7.4, 15.9, 26.1, 41.7, 53.2 }) }, Explicit: true),
            new("Glass Harbor", "Northline", "saltpine", 161, 4.9, "osu",
                new[] { ("4k", new double?[] { 12.3, 29.0 }), ("7k", new double?[] { 17.5, 34.2 }) }),
            new("Plum Satellite", "Oru", "tinfern", 109, 3.8, "pms", new[] { ("9k", new double?[] { 22.8, 33.1, 44.5 }) }),
            new("紙風船の郵便局", "青空の窓口", "brimstead", 253, 7.4, "rhythmtyper", new[] { ("30k", new double?[] { 6.2, 11.8 }) }),
            new("Paper Comet", "Suzu & Tack", "velo_k", 118, 4.3, "osu", new[] { ("7k", new double?[] { 18.7, 31.5, 46.0 }) }),
            new("구름 위의 빨래방", "조약돌 합창단", "mossby", 196, 5.6, "osu", new[] { ("4k", new double?[] { 8.8 }) }),
            new("Violet Engine", "Kestrel Unit", "harrowgate", 250, 21.3, "bms",
                new[] { ("7k1s", new double?[] { 35.4, 49.9 }), ("14k2s", new double?[] { 52.0, 57.6 }) }),
            new("The Very Long Voyage of the Paper Lantern Ferry Across Every Harbor of the Northern Sea",
                "The Lantern Club and the Harbor Night Orchestra with Friends From Far Away", "tinfern", 512, 38.6, "bms",
                new[] { ("7k1s", new double?[] { 13.2, 23.9, 36.0 }) }),
            new("Pocket Thunder", "The Lantern Club", "velo_k", 94, 3.1, "bms", new[] { ("7k1s", new double?[] { 18.2, 29.5, 39.8, 51.3 }) }),
            new("Sugar Static", "Pebble Choir", "pipwren", 127, 4.1, "rhythmtyper", new[] { ("30k", new double?[] { 14.0, 25.5 }) })
        };

        private static readonly string[] DifficultyNames = { "Easy", "Normal", "Hard", "Insane", "Expert", "Extreme" };

        /// <summary>The invented maps as the server would list them.</summary>
        public static IReadOnlyList<ListedMap> Maps() => Samples.Select((s, index) => new ListedMap(
            index + 1, 1, s.Game, s.Sets.Select(set => set.Mode).ToArray(), s.Title, s.Artist, s.Mapper,
            index == 0 ? new[] { new MapCredit("Ume Holloway", null) } : Array.Empty<MapCredit>(),
            "Glasswing Sessions", index % 5 == 1 ? "Instrumental" : "English", s.Explicit, null, null, null, s.Seconds,
            new DateOnly(2026, 12, 23).AddDays(-index), (long)(s.Megabytes * Megabyte),
            s.Sets.SelectMany((set, at) => set.Ratings.Select((rating, i) => new ListedDifficulty(
                index * 100 + at * 10 + i, $"sample-{index}-{at}-{i}", DifficultyNames[Math.Min(i, DifficultyNames.Length - 1)], set.Mode,
                300 + index * 37 + i * 211, s.Seconds, 7.0, rating))).ToArray())).ToArray();

        private static List<MapCard> Cards() => Maps().Select(MapCard.Of).ToList();

        private static MapModeChoice Choice(string? mode, long maps) => new(mode,
            new TextBuilt<string>(() => mode == null ? Texts.GetMaps.ModeAll() : MapCard.ModeName(mode)),
            new TextBuilt<string>(() => Texts.GetMaps.MapCount(maps)));

        private static IReadOnlyList<MapModeChoice> AllModes() => new[]
        {
            Choice(null, 2041), Choice("30k", 1024), Choice("4k", 1412), Choice("7k", 238), Choice("7k1s", 221), Choice("9k", 96), Choice("14k2s", 1074)
        };

        /// <summary>The grid of maps of several games, the first of them marked and two already in the library.</summary>
        public static GetMapsViewModel Results()
        {
            var cards = Cards();
            return new GetMapsViewModel
            {
                Page = GetMapsPage.Results,
                Cards = cards,
                Current = cards[0],
                CurrentIndex = 0,
                Owned = new HashSet<long> { 4, 7 },
                SearchHint = new TextBuilt<string>(() => Texts.GetMaps.SearchAllHint(2041)),
                ManyModes = true,
                ManyGames = true,
                Modes = AllModes(),
                Free = 212L * 1024 * Megabyte,
                FreeLine = new TextBuilt<string>(() => MapCard.SizeOf(212L * 1024 * Megabyte)),
                DownloadLimit = Limit(150, 2_000),
                Account = new AccountPanel(StandInWords.Say("fennel_42"), false, false),
                UserPill = SongSelectUserPill.Build(StandInWords.Say("Player"), Beatmaps.KeymodeKey.Typing, 24.10)
            };
        }

        /// <summary>Only one mode and one game on the server: no mode choice, labels or game filter.</summary>
        public static GetMapsViewModel OneGame()
        {
            var cards = Maps().Where(m => m.Game == "rhythmtyper").Select(MapCard.Of).ToList();
            return Results() with { Cards = cards, Current = cards[0], ManyModes = false, ManyGames = false, Modes = Array.Empty<MapModeChoice>() };
        }

        private static MapJob Job(MapCard card, DownloadState state, double share) =>
            MapJob.Of(new MapDownload(card.Number, 1, card.Title, card.Artist, state, (long)(card.Map.TotalBytes * share), card.Map.TotalBytes), card);

        private static GetMapsViewModel WithDownloads(GetMapsViewModel model, params MapJob[] jobs)
        {
            var places = jobs.Select((job, at) => (job.Item.Number, at)).ToDictionary(p => p.Number, p => p.at);
            return model with
            {
                Queue = jobs, JobPlaces = places, Downloads = DownloadList.Sorted(jobs, places), Summary = DownloadSummary.Of(jobs)
            };
        }

        public static GetMapsViewModel Downloading()
        {
            var model = Results();
            var cards = model.Cards;
            model = model with { Current = cards[2], CurrentIndex = 2, Owned = new HashSet<long> { 2, 4, 7 }, Side = GetMapsSide.Downloads };
            return WithDownloads(model,
                Job(cards[1], new DownloadState.Done(DownloadOutcome.Installed), 1.0),
                Job(cards[0], new DownloadState.Downloading(), 0.74),
                Job(cards[2], new DownloadState.Downloading(), 0.41),
                Job(cards[4], new DownloadState.Paused(), 0.3),
                Job(cards[8], new DownloadState.Queued(), 0.0));
        }

        public static GetMapsViewModel Failed()
        {
            var model = Results() with { Side = GetMapsSide.Downloads };
            var cards = model.Cards;
            return WithDownloads(model,
                Job(cards[0], new DownloadState.Failed(DownloadFailure.Connection), 0.5),
                Job(cards[2], new DownloadState.Installing(), 1.0),
                Job(cards[4], new DownloadState.Queued(), 0.0));
        }

        /// <summary>The list with a download in every state on its rows, where the button of a map is narrowest.</summary>
        public static GetMapsViewModel ListOfDownloads()
        {
            var model = Results();
            var cards = model.Cards;
            return WithDownloads(model with { Grid = false, Owned = new HashSet<long> { 7 } },
                Job(cards[0], new DownloadState.Downloading(), 0.74),
                Job(cards[1], new DownloadState.Paused(), 0.99),
                Job(cards[2], new DownloadState.Queued(), 0.0),
                Job(cards[3], new DownloadState.Waiting(WaitReason.Connection, DateTimeOffset.UnixEpoch), 0.6),
                Job(cards[4], new DownloadState.Installing(), 1.0),
                Job(cards[5], new DownloadState.Failed(DownloadFailure.Connection), 0.5));
        }

        /// <summary>Every filter at work on a server with one mode and one game, which fills the filter row the most.</summary>
        public static GetMapsViewModel OneGameFiltered() => OneGame() with
        {
            FiltersOn = true, Lowest = 12, Highest = 40,
            RangeLine = new TextBuilt<string>(() => Texts.GetMaps.RangeBetween(12, 40)),
            Tucked = 2, TuckedCount = "2", Sort = MapSort.Rating, Ascending = true, UnownedOnly = true,
            Query = StandInWords.Say("harbor")
        };

        private static IReadOnlySet<long> Chosen(params long[] numbers) => new HashSet<long>(numbers);

        public static GetMapsViewModel Choosing() => Results() with
        {
            Chosen = Chosen(1, 3, 5),
            ChosenLine = new TextBuilt<string>(() => Texts.GetMaps.ChosenSummary(3, MapCard.SizeOf(26 * Megabyte))),
            ChooseAllLine = new TextBuilt<string>(() => Texts.GetMaps.ChooseAll(10)),
            DownloadChosenLine = new TextBuilt<string>(() => Texts.GetMaps.DownloadChosen(3))
        };

        public static GetMapsViewModel NoSpace()
        {
            var model = Choosing() with
            {
                Banner = GetMapsBanner.DriveFull,
                Free = 2 * Megabyte,
                FreeLine = new TextBuilt<string>(() => MapCard.SizeOf(2 * Megabyte)),
                ShortLine = new TextBuilt<string>(() => Texts.GetMaps.OnlyFree(MapCard.SizeOf(2 * Megabyte)))
            };
            return WithDownloads(model, Job(model.Cards[1], new DownloadState.Failed(DownloadFailure.NoSpace), 0.0));
        }

        public static GetMapsViewModel ConnectionLost() => WithDownloads(Results() with { Banner = GetMapsBanner.ConnectionLost },
            Job(Cards()[0], new DownloadState.Waiting(WaitReason.Connection, DateTimeOffset.UnixEpoch), 0.6));

        public static GetMapsViewModel CannotSave()
        {
            var model = Results() with { Banner = GetMapsBanner.CannotSave };
            return WithDownloads(model, Job(model.Cards[0], new DownloadState.Failed(DownloadFailure.Unwritable), 0.0),
                Job(model.Cards[2], new DownloadState.Failed(DownloadFailure.NameUnusableHere), 0.0));
        }

        public static GetMapsViewModel DownloadsClosed()
        {
            // Nothing measured yet: the free space is not shown.
            var model = Results() with { Banner = GetMapsBanner.DownloadsClosed, Free = null, FreeLine = null };
            return WithDownloads(model, Job(model.Cards[0], new DownloadState.Waiting(WaitReason.Closed, DateTimeOffset.UnixEpoch), 0.2));
        }

        public static GetMapsViewModel DailyLimit()
        {
            var model = Results() with { Banner = GetMapsBanner.DailyLimit, DownloadLimit = null };
            return WithDownloads(model, Job(model.Cards[0], new DownloadState.Failed(DownloadFailure.DailyLimit), 0.0));
        }

        public static GetMapsViewModel TooOldForDownloads()
        {
            var model = Results() with { Banner = GetMapsBanner.GameTooOld };
            return WithDownloads(model, Job(model.Cards[0], new DownloadState.Failed(DownloadFailure.GameTooOld), 0.4));
        }

        public static GetMapsViewModel DownloadsAgain() =>
            DailyLimit() with { Banner = GetMapsBanner.DownloadsAgain, DownloadLimit = Limit(0, 2_000) };

        // For a player four hours behind UTC on a system with 12 hours.
        private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("invented", TimeSpan.FromHours(-4), "invented", "invented");

        /// <summary>The day's limit of downloads after <paramref name="used"/> of them, on an invented day.</summary>
        internal static DownloadLimitLine Limit(long used, long allowance)
        {
            var day = DailyDownloads.Of(used, allowance)!.Value with { NextDay = new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero) };
            return GetMapsScreen.LimitOf(day, Zone, CultureInfo.GetCultureInfo("en-US"));
        }

        /// <summary>A page with the pointer on the line of the day's limit, which opens the box that explains it.</summary>
        internal static GetMapsViewModel LimitExplained(GetMapsViewModel model)
        {
            var row = GetMapsView.LimitRow;
            return model with { Hover = new Vector2(row.X + row.Width / 2f, row.Y + row.Height / 2f) };
        }

        private static LineEntry Line(string text)
        {
            var entry = new LineEntry(64);
            entry.Paste(text);
            return entry;
        }

        /// <summary>The sign-in card with nothing typed, as a player who is not signed in meets it.</summary>
        public static GetMapsViewModel SignIn() => new()
        {
            Page = GetMapsPage.SignIn,
            SignIn = new SignInCard { Password = Line("") },
            Focus = GetMapsFocus.SignInName,
            UserPill = SongSelectUserPill.Build(StandInWords.Say("Player"), Beatmaps.KeymodeKey.Typing, 24.10)
        };

        // The card with a name and a password typed into it.
        private static SignInCard Typed() => new()
        {
            Name = StandInWords.Say("fennel_42"),
            Password = Line(StandInWords.Say("seven paper comets"))
        };

        private static GetMapsViewModel Card(SignInCard card, GetMapsFocus focus = GetMapsFocus.SignInPassword) =>
            SignIn() with { SignIn = card, Focus = focus };

        /// <summary>The sign-in card in each of its states, by the name of its capture.</summary>
        public static IReadOnlyList<(string Name, GetMapsViewModel Model)> SignInStates()
        {
            var typed = Typed();
            // After a try the password is gone; the name stays.
            var again = typed with { Password = Line("") };
            return new[]
            {
                ("sign-in", SignIn()),
                ("sign-in-typing", Card(typed)),
                ("sign-in-shown", Card(typed with { ShowPassword = true })),
                ("sign-in-wrong", Card(again with { Notice = SignInNotice.NameOrPassword })),
                ("sign-in-too-many", Card(again with
                {
                    Notice = SignInNotice.TooManyTries, Wait = new TextBuilt<string>(() => Texts.Signin.TooManyWait("4:32"))
                }, GetMapsFocus.SignInForgot)),
                ("sign-in-checking", Card(again with { Stage = SignInStage.Checking }, GetMapsFocus.SignInSubmit)),
                ("sign-in-server-away", Card(again with { Notice = SignInNotice.ServerAway })),
                ("sign-in-too-old", Card(again with { Notice = SignInNotice.GameTooOld }, GetMapsFocus.SignInSubmit)),
                ("sign-in-signed-out", Card(SignIn().SignIn! with { Notice = SignInNotice.SignedOutByServer }, GetMapsFocus.SignInName)),
                ("sign-in-suspended", Card(again with { Notice = SignInNotice.Suspended })),
                ("sign-in-closing", Card(again with { Notice = SignInNotice.Closing })),
                ("sign-in-refused", Card(again with { Notice = SignInNotice.Refused })),
                ("sign-in-no-keyring", Card(SignIn().SignIn! with { Notice = SignInNotice.NoKeyring, CanStay = false },
                    GetMapsFocus.SignInName)),
                ("sign-in-waiting", Card(SignIn().SignIn! with
                {
                    Downloads = new TextBuilt<string>(() => Texts.Maps.DownloadsAfterSignin(3))
                }, GetMapsFocus.SignInName)),
                ("sign-in-done", Card(again with
                {
                    Stage = SignInStage.Done, DoneAs = new TextBuilt<string>(() => Texts.Signin.DoneAs(StandInWords.Say("fennel_42")))
                }))
            };
        }

        /// <summary>The account's panel under the player card, over the maps.</summary>
        public static GetMapsViewModel AccountOpen(bool asking = false) => Results() with
        {
            Panel = GetMapsPanel.Account,
            Account = new AccountPanel(StandInWords.Say("fennel_42"), asking, false)
        };

        private static GetMapsViewModel OfOneMode(GetMapsViewModel model, string mode)
        {
            var cards = model.Cards.Where(c => c.Sets.Any(s => s.Mode == mode)).ToList();
            return model with { Mode = mode, Cards = cards, Current = cards[^1], CurrentIndex = cards.Count - 1 };
        }

        /// <summary>Every state by the name of its capture.</summary>
        public static IReadOnlyList<(string Name, GetMapsViewModel Model)> All()
        {
            var results = Results();
            var empty = results with { Cards = Array.Empty<MapCard>(), Current = null, CurrentIndex = -1 };
            var query = StandInWords.Say("lantren");
            return new[]
            {
                ("results", results),
                ("list", results with { Grid = false }),
                ("list-downloads", ListOfDownloads()),
                ("one-game", OneGame()),
                ("one-game-filtered", OneGameFiltered()),
                ("bare-rail", results with { RailStyle = MenuRailStyle.IconsOnly, RailTooltip = 2 }),
                ("modes", results with { Panel = GetMapsPanel.Modes }),
                ("mode", OfOneMode(results, "7k1s")),
                ("filters", results with { Panel = GetMapsPanel.Filters }),
                ("filtered", results with
                {
                    FiltersOn = true, Lowest = 12, Highest = 40,
                    RangeLine = new TextBuilt<string>(() => Texts.GetMaps.RangeBetween(12, 40)),
                    Tucked = 2, TuckedCount = "2", Sort = MapSort.Rating, Ascending = true, Query = StandInWords.Say("harbor")
                }),
                ("loading", empty with { Page = GetMapsPage.Loading }),
                ("more", results with { LoadingMore = true, Scroll = 2 * GetMapsView.GridPitch }),
                ("close", results with
                {
                    Page = GetMapsPage.CloseMatches, Query = query, Cards = results.Cards.Take(2).ToList(),
                    NothingFor = new TextBuilt<string>(() => Texts.GetMaps.NothingFoundFor(query))
                }),
                ("nothing", empty with { Page = GetMapsPage.NothingFound, Query = StandInWords.Say("zzz"), FiltersOn = true }),
                ("choosing", Choosing()),
                ("queue", Downloading()),
                ("failed", Failed()),
                ("full", NoSpace()),
                ("cannot-save", CannotSave()),
                ("downloads-closed", DownloadsClosed()),
                ("no-free-space-yet", results with { Free = null, FreeLine = null }),
                ("owned", empty with { Page = GetMapsPage.AllOwned, UnownedOnly = true, FiltersOn = true }),
                ("lost", ConnectionLost()),
                ("owned-so-far", empty with { Page = GetMapsPage.OwnedSoFar, UnownedOnly = true, FiltersOn = true }),
                ("server-unreachable", results with { Banner = GetMapsBanner.ServerUnreachable }),
                ("server-busy", empty with { Page = GetMapsPage.Loading, Banner = GetMapsBanner.ServerBusy }),
                ("another-window", results with { Banner = GetMapsBanner.AnotherWindow }),
                ("offline", empty with { Page = GetMapsPage.Offline }),
                ("closed", empty with { Page = GetMapsPage.Closed }),
                ("unreachable", empty with { Page = GetMapsPage.Unreachable }),
                ("too-old", empty with { Page = GetMapsPage.GameTooOld }),
                ("too-old-downloads", TooOldForDownloads()),
                ("daily-limit", DailyLimit()),
                ("downloads-again", DownloadsAgain()),
                ("few-left-today", Downloading() with { DownloadLimit = Limit(1_916, 2_000) }),
                ("many-left-today", Downloading() with { DownloadLimit = Limit(0, 999_999_999) }),
                ("limit-unknown", results with { DownloadLimit = null }),
                ("limit-explained", LimitExplained(results)),
                ("limit-explained-queue", LimitExplained(Choosing() with
                {
                    Queue = Downloading().Queue, JobPlaces = Downloading().JobPlaces, Downloads = Downloading().Downloads,
                    Summary = Downloading().Summary, Side = GetMapsSide.Downloads, DownloadLimit = Limit(250, 200)
                })),
                ("limit-explained-long", LimitExplained(results with { DownloadLimit = Limit(999_999_999, 999_999_999) })),
                ("account", AccountOpen()),
                ("account-unknown", AccountOpen() with
                {
                    Account = new AccountPanel(StandInWords.Say("fennel_42"), false, false, StandingUnknown: true)
                }),
                ("account-sign-out", AccountOpen(asking: true))
            }.Concat(SignInStates()).ToArray();
        }
    }
}
