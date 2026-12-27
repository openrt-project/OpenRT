using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using OpenRT.Accounts;
using OpenRT.Beatmaps;

namespace OpenRT.MapDownloads
{
    /// <summary>
    /// Everything behind the download page: the list, the queue and which maps the player has. Every member is called on the
    /// update thread, but for those of <see cref="Server"/> and <see cref="Downloads"/>, which take any thread.
    /// </summary>
    public sealed class MapDownloadService : IDisposable
    {
        /// <summary>The file in the data folder that lists the downloaded maps.</summary>
        public const string InstalledFileName = "downloads.json";

        // While downloads keep arriving, the library is read again at most this often.
        private static readonly TimeSpan ReloadEvery = TimeSpan.FromSeconds(10);

        // The free space is measured again at most this often.
        private static readonly TimeSpan FreeEvery = TimeSpan.FromSeconds(2);

        private readonly IDownloadDisk disk;
        private readonly DownloadEnvironment environment;
        private readonly DiskWorker worker;
        private readonly DownloadStore store;
        private readonly OwnedMaps owned;

        private long free = -1;
        private DateTimeOffset freeAsked;

        private int taken;
        private DateTimeOffset? waitingSince;
        private bool newMaps;
        // How many sign-ins there had been when a list was last answered or asked again.
        private long searchedAt;

        /// <summary>The downloads of the game at <paramref name="address"/>.</summary>
        /// <param name="dataRoot">The folder of the player's files.</param>
        /// <param name="version">The running version.</param>
        public static MapDownloadService Create(Uri address, string dataRoot, string version, Action<string> log)
        {
            var playersServer = MapServerAddress.SetByPlayer ? address : null;
            Func<HttpMessageHandler> newHandler = () => MapServerClient.CreateHandler(MapServerAddress.AllowsHttp, playersServer);
            var session = new ServerSession(DownloadEnvironment.System.Clock);
            var server = new MapServerClient(address, version, MapServerAddress.AllowsHttp, newHandler) { Session = session };
            var account = new AccountService(new AccountClient(address, version, session, newHandler), session, TokenKeyring.ForThisSystem(log),
                address.AbsoluteUri, AccountService.DeviceName, DownloadEnvironment.System.Clock, log);
            return new(server, dataRoot, new DownloadDisk(), DownloadEnvironment.System, log, account);
        }

        internal MapDownloadService(IMapServer server, string dataRoot, IDownloadDisk disk, DownloadEnvironment environment,
            Action<string> log, AccountService? account = null)
        {
            Account = account;
            this.disk = disk;
            this.environment = environment;
            Server = server;
            string charts = ChartLibrary.ImportDirectory(dataRoot);
            worker = new DiskWorker(log);
            store = new DownloadStore(charts, Path.Combine(dataRoot, InstalledFileName), disk, log);
            owned = new OwnedMaps(store, environment.Clock, () => worker.Post(store.CheckFiles));
            var installer = new MapInstaller(store, Path.Combine(dataRoot, "Skins"), disk, job =>
            {
                // The map is imported only once this is written; the thread that waits is the download's own.
                long number = job.Number;
                string text = DownloadStore.Text(job);
                worker.Run(() => store.Save(number, text)).GetAwaiter().GetResult();
            });
            Downloads = new DownloadQueue(server, store, installer, disk, worker, environment, log, account?.Session);
            Search = new MapSearch(server, environment.Clock, log);
        }

        /// <summary>For one map and for pictures.</summary>
        public IMapServer Server { get; }

        public MapSearch Search { get; }

        public DownloadQueue Downloads { get; }

        /// <summary>
        /// The player's sign-in to the server, which <see cref="Update"/> keeps current; null only where the service was made
        /// without one.
        /// </summary>
        public AccountService? Account { get; }

        /// <summary>
        /// The free bytes of the drive the maps go to, as last measured in the background; null before the first measure and
        /// when the system does not say.
        /// </summary>
        public long? FreeBytes
        {
            get
            {
                var now = environment.Clock();
                if (now - freeAsked >= FreeEvery)
                {
                    freeAsked = now;
                    worker.Post(() => Interlocked.Exchange(ref free, disk.FreeBytes(store.ChartsDirectory) ?? -1));
                }
                long known = Interlocked.Read(ref free);
                return known < 0 ? null : known;
            }
        }

        public MapPresence Presence(ListedMap map) => owned.Presence(map);

        /// <summary>
        /// A number that rises whenever the maps the player has may have changed, so that a page asks <see cref="Presence"/> again
        /// only then. It also keeps what that is answered from up to date, on workers.
        /// </summary>
        public int PresenceVersion() => owned.Look();

        /// <summary>The library set that is the map; null until the library has read it.</summary>
        public BeatmapSet? SetOf(ListedMap map) => owned.SetOf(map);

        /// <summary>The file a download of the map left in the chart folder; null when there is none.</summary>
        public string? FileOf(long number) => owned.FileOf(number);

        /// <summary>One step of the game.</summary>
        /// <param name="library">The sets of the library; null until it has been read, and nothing is downloaded before.</param>
        /// <param name="playing">A play or a replay is on: no map is put together or imported.</param>
        public void Update(IReadOnlyList<BeatmapSet>? library, bool playing)
        {
            Account?.Update();
            Downloads.TakeSignIn();
            Downloads.HoldInstalls(playing);
            if (library != null)
            {
                owned.SetLibrary(library);
                Downloads.SetLibrary(library);
                Downloads.Start(library);
            }
            Search.Update();
            AskAgainAfterSignIn();

            int installed = Downloads.Installed;
            if (installed == taken) return;
            var now = environment.Clock();
            waitingSince ??= now;
            if (Downloads.IsBusy && now - waitingSince < ReloadEvery) return;
            taken = installed;
            waitingSince = null;
            newMaps = true;
        }

        // A list the server refused for want of a session, or to a limited account, is asked for once after the next sign-in.
        private void AskAgainAfterSignIn()
        {
            if (Account == null) return;
            long signIns = Account.Session.SignIns;
            // What has been answered since the last sign-in needs no other question, so a later refusal waits for the next one.
            if (Search.State.Phase == SearchPhase.Ready) searchedAt = signIns;
            if (signIns == searchedAt || Search.State.Failure?.Fault
                is not (MapFault.SignInNeeded or MapFault.SessionEnded or MapFault.Suspended or MapFault.Closing)) return;
            searchedAt = signIns;
            Search.Retry();
        }

        /// <summary>Whether downloads have put maps into the library that it has yet to read; true once for them.</summary>
        public bool TakeNewMaps()
        {
            bool due = newMaps;
            newMaps = false;
            return due;
        }

        public void Dispose()
        {
            Search.Dispose();
            Downloads.Dispose();
            store.Dispose();
            Server.Dispose();
            Account?.Dispose();
        }
    }
}
