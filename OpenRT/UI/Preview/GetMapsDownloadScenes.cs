using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using OpenRT.Localization;
using OpenRT.MapDownloads;
using OpenRT.UI.Screens;

namespace OpenRT.UI.Preview
{
    /// <summary>The tab of the downloads on the page of maps in each of its states, over invented songs, for captures and audits.</summary>
    public static class GetMapsDownloadScenes
    {
        private const double Megabyte = 1024 * 1024;

        // What stands in the list, with the size of each map in megabytes.
        private static readonly (string Title, string Artist, double Size)[] Songs =
        {
            ("Moth & Meridian", "Oru", 5.4), ("Tin Roof Weather", "Northline", 7.1), ("Late Tram to Ferrous", "Last Bus Home", 4.4),
            ("青い回転木馬", "真昼の灯台", 6.9), ("Saltwater Modem", "Orbit Diary", 8.2), ("Quarter Past Neon", "Kestrel Unit", 3.6),
            ("Bramble Circuit", "Mirei Aozora", 5.9), ("유리병 속의 여름", "느린 우체통", 4.8), ("Nine Paper Suns", "Suzu & Tack", 6.1),
            ("Hollow Carousel", "Hana Iwase", 12.4), ("Kitchen Radio Waltz", "Last Bus Home", 3.3), ("Gravel & Gold", "Northline", 5.2),
            ("Umbrella Protocol", "Oru", 4.1), ("Marzipan Skyline", "Kestrel Unit", 7.7), ("夜更かしの標本箱", "青空の窓口", 9.3),
            ("Low Tide Telegram", "Orbit Diary", 6.4), ("Copper Lullaby", "Mirei Aozora", 5.0), ("Second Floor Aquarium", "Suzu & Tack", 4.7),
            ("Dust on the Dial", "Northline", 6.6), ("Orchard Interference", "Hana Iwase", 5.5), ("Velvet Turnstile", "Oru", 3.9),
            ("Snowplow Serenade", "Last Bus Home", 8.8), ("Amber Dispatch", "Kestrel Unit", 4.2), ("느티나무 정거장", "조약돌 합창단", 5.8),
            ("Half a Lighthouse", "Northline", 7.3), ("Whistle Stop Orbit", "Orbit Diary", 4.5), ("Porcelain Static", "Mirei Aozora", 6.0),
            ("Sleepy Transistor", "Suzu & Tack", 3.7), ("Ink and Aluminum", "Oru", 10.2), ("Afternoon Elevator", "Hana Iwase", 5.3),
            ("Magpie Broadcast", "Kestrel Unit", 4.9), ("Rivet Garden", "Northline", 6.8), ("Postcard from Level Six", "Last Bus Home", 5.7),
            ("Thimble Rocket", "Orbit Diary", 3.4), ("Overcast Parade", "Mirei Aozora", 7.9), ("Cinder & Clover", "Suzu & Tack", 4.0),
            ("Backseat Astronomer", "Oru", 6.3), ("Lost Umbrella Club", "Hana Iwase", 5.6), ("Pewter Harvest", "Northline", 4.4),
            ("Tomorrow in Mono", "Kestrel Unit", 6.5), ("Fernlight", "Orbit Diary", 5.1), ("Ladder to Nowhere Loud", "Last Bus Home", 7.0),
            ("Ribbon Engine", "Mirei Aozora", 4.6), ("Tangerine Bureau", "Oru", 3.8), ("Hush of the Vending Machine", "Suzu & Tack", 5.9),
            ("Morning Static", "Oru", 3.4), ("Glasshouse Relay", "Northline", 4.1), ("星屑の定期券", "Hana Iwase", 4.8),
            ("Moss and Machinery", "Orbit Diary", 5.5), ("Borrowed Satellite", "Oru", 6.2), ("Tidepool Arcade", "Northline", 6.9),
            ("달빛 세탁소", "Hana Iwase", 7.6), ("Eleven Quiet Bells", "Orbit Diary", 8.3), ("Paperclip Horizon", "Oru", 9.0),
            ("Carbon Marigold", "Northline", 9.7), ("Silver Mailbox", "Hana Iwase", 10.4), ("Dandelion Voltage", "Orbit Diary", 11.1)
        };

        private static readonly (string Title, string Artist, double Size)[] LongSongs =
        {
            ("The Very Long Voyage of the Paper Boat Across the Quiet Reservoir (Extended Midnight Version)",
                "The Lantern Club and the Harbor Night Orchestra with Friends From Far Away", 1288.0),
            ("昨日の雨が今日の駅で待っているあいだに書いた長い長い手紙とその返事", "真昼の灯台", 6.9),
            ("구름 위의 빨래방에서 마지막 버스를 기다리던 어느 긴 여름밤의 이야기", "조약돌 합창단", 5.8),
            ("Everything We Left on the Last Train to the Observatory, Part Two: The Conductor Remembers", "Last Bus Home", 12.4)
        };

        /// <summary>The invented titles and artists.</summary>
        public static IEnumerable<string> Words() => Songs.Concat(LongSongs).SelectMany(song => new[] { song.Title, song.Artist });

        private static readonly DownloadState Runs = new DownloadState.Downloading(), Waits = new DownloadState.Queued(),
            Paused = new DownloadState.Paused(), Done = new DownloadState.Done(DownloadOutcome.Installed),
            Offline = new DownloadState.Waiting(WaitReason.Connection, DateTimeOffset.UnixEpoch),
            Broken = new DownloadState.Failed(DownloadFailure.Connection), Refused = new DownloadState.Failed(DownloadFailure.DailyLimit);

        private static GetMapsViewModel Page((string Title, string Artist, double Size)[] songs, params (int Count, DownloadState State)[] downloads)
        {
            var shares = new[] { 0.62, 0.35, 0.12 };
            var jobs = new List<MapJob>();
            foreach (var (count, state) in downloads)
            {
                for (int i = 0; i < count; i++)
                {
                    var (title, artist, size) = songs[jobs.Count % songs.Length];
                    double share = state is DownloadState.Done or DownloadState.Installing ? 1.0
                        : state is DownloadState.Downloading or DownloadState.Waiting || (state is DownloadState.Paused && i < 3) ? shares[i % 3] : 0.0;
                    // Their numbers are not those of the listed maps, which show no progress of their own.
                    jobs.Add(MapJob.Of(new MapDownload(1_000 + jobs.Count, 1, title, artist, state,
                        (long)(size * share * Megabyte), (long)(size * Megabyte)), null));
                }
            }
            return With(GetMapsScenes.Results() with { Side = GetMapsSide.Downloads }, jobs);
        }

        /// <summary>The page with these downloads, listed in their order.</summary>
        public static GetMapsViewModel With(GetMapsViewModel page, IReadOnlyList<MapJob> jobs)
        {
            var places = jobs.Select((job, at) => (job.Item.Number, at)).ToDictionary(p => p.Number, p => p.at);
            return page with
            {
                Queue = jobs, JobPlaces = places, Downloads = DownloadList.Sorted(jobs, places), Summary = DownloadSummary.Of(jobs)
            };
        }

        private static GetMapsViewModel Taking(GetMapsViewModel page, int minutes) =>
            page with { TimeLeft = new TextBuilt<string>(() => Texts.GetMaps.TimeLeft(minutes)) };

        /// <summary>More downloads than fit, in every state.</summary>
        public static GetMapsViewModel Many() => Taking(Page(Songs, (12, Done), (2, Broken), (3, Runs), (36, Waits)), 2);

        /// <summary>The question before all of them are cancelled.</summary>
        public static GetMapsViewModel AskingToCancelAll()
        {
            var page = Many();
            int count = page.Summary.Unfinished;
            return page with { Panel = GetMapsPanel.CancelAll, CancelQuestion = new TextBuilt<string>(() => Texts.GetMaps.CancelAllQuestion(count)) };
        }

        // The page with the pointer on the arrow of the third download that waits.
        private static GetMapsViewModel PointedAt()
        {
            var page = Many();
            var area = GetMapsView.LayoutOf(page.Downloads, false, true).Open;
            var row = page.Downloads.Open.Where(r => r.Group == DownloadGroup.Waiting && !r.IsHeading).ElementAt(2);
            return page with { Hover = new Vector2(area.Right - 8f - 2 * 32f - 15f, area.Y + row.Top + row.Height / 2f) };
        }

        // The same list a moment later, while the keyboard is on it: one that ran has finished, and the first that waited runs.
        private static GetMapsViewModel Held()
        {
            var page = Many();
            var jobs = page.Queue.ToList();
            void Change(int place, DownloadState state, double share)
            {
                var item = jobs[place].Item;
                jobs[place] = MapJob.Of(item with { State = state, ReceivedBytes = (long)(item.TotalBytes * share) }, null);
            }
            Change(14, Done, 1.0);
            Change(17, Runs, 0.27);
            return page with
            {
                Queue = jobs, Downloads = page.Downloads.Kept(jobs, page.JobPlaces), Summary = DownloadSummary.Of(jobs),
                Focus = GetMapsFocus.Queue, FocusedJob = 18, FocusIndex = (int)DownloadButton.Main
            };
        }

        /// <summary>Whether a scene stands for a player at the keyboard, so that the control in use is ringed.</summary>
        public static bool ByKeyboard(GetMapsViewModel model) =>
            model.Focus == GetMapsFocus.Queue || model is { Panel: GetMapsPanel.CancelAll, PanelCursor: 1 };

        /// <summary>Every state by the name of its capture.</summary>
        public static IReadOnlyList<(string Name, GetMapsViewModel Model)> All()
        {
            var many = Many();
            var end = many.Downloads.OpenHeight - GetMapsView.LayoutOf(many.Downloads, false, true).Open.Height;
            return new[]
            {
                ("downloads-none", GetMapsScenes.Results() with { Side = GetMapsSide.Downloads }),
                ("downloads-one", Page(Songs, (1, Runs))),
                ("downloads", many),
                ("downloads-end", many with { QueueScroll = end }),
                ("downloads-map", many with { Side = GetMapsSide.Map }),
                ("downloads-pointed", PointedAt()),
                ("downloads-held", Held()),
                ("downloads-paused", Page(Songs, (12, Done), (40, Paused))),
                ("downloads-offline", Page(Songs, (3, Offline), (9, Waits)) with { Banner = GetMapsBanner.ConnectionLost }),
                ("downloads-failed", Page(Songs, (4, Done), (3, Broken))),
                ("downloads-refused", Page(Songs, (4, Done), (30, Refused)) with { Banner = GetMapsBanner.DailyLimit, DownloadLimit = null }),
                ("downloads-finished", Page(Songs, (24, Done))),
                ("downloads-finished-shown", many with { ShowFinished = true }),
                ("downloads-long", Taking(Page(LongSongs, (4, Done), (3, Runs), (5, Waits), (2, Broken), (1, Refused)), 48) with { ShowFinished = true }),
                ("downloads-cancel-all", AskingToCancelAll()),
                ("downloads-cancel-all-chosen", AskingToCancelAll() with { PanelCursor = 1 })
            };
        }
    }
}
