using System.Globalization;
using System.Net;
using System.Net.Http;
using Newtonsoft.Json.Linq;
using OpenRT.Accounts;
using OpenRT.Audio;
using OpenRT.Framework.Bindables;
using OpenRT.Input;
using OpenRT.MapDownloads;
using OpenRT.UI.Notifications;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests.MapDownloads
{
    /// <summary>The page of maps over the stand-in server, without a game around it, on a clock which only a test moves.</summary>
    internal sealed class GetMapsWorld : IDisposable
    {
        // Five hours behind UTC, so that a day of the server ends at 7:00 PM.
        private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("invented", TimeSpan.FromHours(-5), "invented", "invented");

        private readonly AudioManager audio = new(AudioManager.NoSoundDevice);
        private Game.GetMapsPillStamp? pillStamp;

        /// <param name="signedIn">Starts with a sign-in kept from an earlier start, so that the page shows the maps.</param>
        public GetMapsWorld(bool signedIn = true)
        {
            World = new DownloadWorld();
            World.Server.Intercept = Answer;
            Clipboard = new ClipboardText(() => Copied);
            if (signedIn)
            {
                World.Keyring.Kept[FakeMapServer.Address] = World.Server.OpenSession();
                // The account alone: a step of the whole service would take up the downloads before a test has set the scene.
                HangGuard.Until(() =>
                {
                    World.Account.Update();
                    return World.Account.State is AccountState.SignedIn;
                }, "the kept sign-in");
            }
            var service = World.Service;
            Covers = new CoverCache(service.Server, Path.Combine(World.Root, "covers"), World.Log.Enqueue);
            Preview = new MapPreviewPlayer(service.Server, audio.LoadTrack, Music, Failures.Add, World.Log.Enqueue);
            Screen = new GetMapsScreen(new GetMapsEnvironment
            {
                Service = service,
                Covers = Covers,
                Preview = Preview,
                Library = () => World.Library,
                ShowExplicit = ShowExplicit,
                NowMs = () => Now,
                PlayMap = Played.Add,
                PlayOwnMaps = () => PlayedOwn++,
                OpenMapsFolder = () => OpenedFolder++,
                OpenProfile = () => OpenedProfile++,
                OpenPage = OpenedPages.Add,
                Notify = (message, type) => Notices.Add((message, type)),
                Clipboard = Clipboard,
                UserPill = () => SongSelectUserPill.Build(LocalPlayerName, OpenRT.Beatmaps.KeymodeKey.Typing, 24.10, accountState: World.Account.State),
                PillStamp = () => Game.UpdateGetMapsPillStamp(ref pillStamp, null, World.Account.State, LocalPlayerName, 0),
                Clock = () => World.Now,
                Zone = Zone,
                Culture = CultureInfo.GetCultureInfo("en-US")
            });
        }

        public DownloadWorld World { get; }
        public CoverCache Covers { get; }
        public MapPreviewPlayer Preview { get; }
        public GetMapsScreen Screen { get; }
        public RecordedMusic Music { get; } = new();
        public BindableBool ShowExplicit { get; } = new(true);
        public List<MapFault?> Failures { get; } = new();
        public List<ListedMap> Played { get; } = new();
        public int PlayedOwn { get; private set; }
        public int OpenedFolder { get; private set; }
        public int OpenedProfile { get; private set; }
        public List<string> OpenedPages { get; } = new();
        public List<(string Message, ToastType Type)> Notices { get; } = new();
        public ClipboardText Clipboard { get; }
        public string LocalPlayerName { get; set; } = "";

        /// <summary>What the clipboard holds.</summary>
        public string? Copied { get; set; }
        public double Now { get; set; } = 1_000.0;

        /// <summary>Answers in the server's place before the stand-in does; null lets it answer.</summary>
        public Func<HttpRequestMessage, HttpResponseMessage?>? Intercept { get; set; }

        /// <summary>The bytes of the music every listed map names; null answers that there is no such file.</summary>
        public byte[]? MusicBytes { get; set; }

        public GetMapsViewModel Model => Screen.Model!;

        /// <summary>One step of the game, a little later than the last.</summary>
        public void Step(double elapsedMs = 20.0)
        {
            Now += elapsedMs;
            World.Step();
            Screen.Update();
        }

        public void Until(Func<bool> condition, string what) => HangGuard.Until(() =>
        {
            Step();
            return condition();
        }, what);

        /// <summary>Puts the maps on the server and opens the page on them.</summary>
        public void OpenWith(params FakeMap[] maps)
        {
            foreach (var map in maps) World.Server.Maps[map.Number] = map;
            Screen.Open();
            Until(() => Model.Page != GetMapsPage.Loading, "the server's answer");
        }

        public void Press(Key key, ModifierKeys modifiers = ModifierKeys.None)
        {
            Screen.HandleKey(key, modifiers);
            Step();
        }

        public void Type(string text)
        {
            foreach (char character in text) Screen.HandleText(character);
            // Past the pause the search waits for.
            Step(400.0);
        }

        /// <summary>Walks Tab until the focus is on <paramref name="stop"/>.</summary>
        public void Focus(GetMapsFocus stop)
        {
            for (int i = 0; i < 40 && Screen.Focus != stop; i++) Press(Key.Tab);
            Assert.That(Screen.Focus, Is.EqualTo(stop), "Tab reaches the control");
        }

        /// <summary>The queries of the list the server was asked, the latest last.</summary>
        public List<string> Queries => World.Server.Requests
            .Where(r => !r.ForFile && r.Address.AbsolutePath == "/api/v1/maps").Select(r => r.Address.Query).ToList();

        private HttpResponseMessage? Answer(HttpRequestMessage request)
        {
            if (Intercept?.Invoke(request) is { } response) return response;
            return PreviewMusicFiles.Answer(request, MusicBytes);
        }

        /// <summary>
        /// One page of a list of <paramref name="total"/> invented maps, 50 to a page, each titled <paramref name="name"/>
        /// and its place.
        /// </summary>
        public static HttpResponseMessage Listing(int total, Uri address, string name = "Invented Song ")
        {
            string cursor = address.Query.Split('&').Select(part => part.TrimStart('?').Split('=')).FirstOrDefault(p => p[0] == "cursor")?[1] ?? "0";
            int first = int.Parse(cursor, CultureInfo.InvariantCulture);
            var maps = Enumerable.Range(first, Math.Min(50, total - first)).Select(i => FakeMapServer.Listed(new FakeMap
            {
                Number = i + 1,
                Title = name + (i + 1),
                ChartHashes = new() { i.ToString("x64", CultureInfo.InvariantCulture) }
            }));
            int next = first + 50;
            return FakeMapServer.Json(new JObject
            {
                ["maps"] = new JArray(maps),
                ["next"] = next < total ? next.ToString(CultureInfo.InvariantCulture) : null,
                ["close_matches"] = new JArray()
            });
        }

        public void Dispose()
        {
            Screen.Dispose();
            World.Dispose();
            audio.Dispose();
        }
    }
}
