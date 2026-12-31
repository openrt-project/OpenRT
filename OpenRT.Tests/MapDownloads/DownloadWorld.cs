using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using OpenRT.Accounts;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.MapDownloads;
using OpenRT.Tests.Accounts;
using OpenRT.Tests.Library;

namespace OpenRT.Tests.MapDownloads
{
    /// <summary>A drive whose free space a test sets, and which can be full at a write.</summary>
    internal sealed class TestDisk : IDownloadDisk
    {
        private readonly DownloadDisk real = new();
        private long written;

        public long? Free { get; set; }

        /// <summary>After how many written bytes a write fails as on a full drive; null for never.</summary>
        public long? FullAfter { get; set; }

        /// <summary>Called when the free space of a folder is asked for, and may take its time.</summary>
        public Action<string>? Asked { get; set; }

        public long? FreeBytes(string folder)
        {
            Asked?.Invoke(folder);
            return Free;
        }

        public Stream Append(string path) => new Filling(real.Append(path), this);

        /// <summary>Called before a record or folder of the downloads is used, and may take its time.</summary>
        public Action<string>? Accessing { get; set; }

        void IDownloadDisk.Accessing(string path) => Accessing?.Invoke(path);

        private sealed class Filling : Stream
        {
            private readonly Stream stream;
            private readonly TestDisk disk;

            public Filling(Stream stream, TestDisk disk)
            {
                this.stream = stream;
                this.disk = disk;
            }

            public override void Write(byte[] buffer, int offset, int count)
            {
                // ERROR_DISK_FULL of Windows and ENOSPC of Linux, as .NET reports them.
                if (Interlocked.Add(ref disk.written, count) > disk.FullAfter)
                    throw new IOException("no space left", OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28);
                stream.Write(buffer, offset, count);
            }

            public override bool CanRead => false;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => stream.Length;
            public override long Position { get => stream.Position; set => throw new NotSupportedException(); }
            public override void Flush() => stream.Flush();
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();

            protected override void Dispose(bool disposing)
            {
                if (disposing) stream.Dispose();
                base.Dispose(disposing);
            }
        }
    }

    /// <summary>
    /// A data folder, the stand-in server and the game's download service between them. Waiting passes at once unless a test
    /// takes <see cref="Delay"/> over, and every wait that was asked for is written down.
    /// </summary>
    internal sealed class DownloadWorld : IDisposable
    {
        public DownloadWorld()
        {
            Root = Path.Combine(Path.GetTempPath(), "openrt-maps-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            Server.Clock = () => Now;
            Service = Open();
        }

        public string Root { get; }
        public FakeMapServer Server { get; } = new();
        public TestDisk Disk { get; } = new();
        public TestKeyring Keyring { get; } = new();
        public List<BeatmapSet> Library { get; set; } = new();
        public ConcurrentQueue<TimeSpan> Delays { get; } = new();
        public ConcurrentQueue<string> Log { get; } = new();
        public Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = (_, cancel) => Task.Delay(1, cancel);
        public TimeSpan Ahead { get; set; }

        /// <summary>A time at which the clock stands until a test moves it; null lets it run, <see cref="Ahead"/> of the real one.</summary>
        public DateTimeOffset? At
        {
            get => Interlocked.Read(ref at) is var ticks && ticks > 0 ? new DateTimeOffset(ticks, TimeSpan.Zero) : null;
            set => Interlocked.Exchange(ref at, value?.UtcTicks ?? 0);
        }

        private long at;

        /// <summary>The time in the game.</summary>
        public DateTimeOffset Now => At ?? DateTimeOffset.UtcNow + Ahead;
        public TimeSpan Stall { get; set; } = TimeSpan.FromMinutes(5);
        public bool Network { get; set; } = true;
        public bool Windows { get; set; }
        public MapDownloadService Service { get; private set; }

        public AccountService Account => Service.Account!;

        public string Charts => Path.Combine(Root, "Beatmaps");
        public string Staging => Path.Combine(Charts, ".downloads");

        public MapDownloadService Open()
        {
            var address = new Uri(FakeMapServer.Address);
            var session = new ServerSession(() => Now);
            var server = new MapServerClient(address, "1.2.3", allowHttp: false, () => Server, networkAvailable: () => Network)
            {
                Session = session
            };
            var environment = new DownloadEnvironment(
                () => Now,
                (time, cancel) =>
                {
                    Delays.Enqueue(time);
                    return Delay(time, cancel);
                },
                Stall,
                () => Network,
                Windows);
            var account = new AccountService(
                new AccountClient(address, "1.2.3", session, () => Server, networkAvailable: () => Network),
                session, Keyring, FakeMapServer.Address, "OpenRT on Linux", environment.Clock, Log.Enqueue)
            {
                CloseLimit = HangGuard.Limit
            };
            return new MapDownloadService(server, Root, Disk, environment, Log.Enqueue, account);
        }

        /// <summary>Ends the game in the middle of whatever it does, and starts it again.</summary>
        public void Restart()
        {
            Service.Dispose();
            Service = Open();
        }

        public void Step(bool playing = false) => Service.Update(Library, playing);

        /// <summary>The data folder as it is now, which is what a game that ended here would leave.</summary>
        public void Snapshot(string to) => Copy(Root, to);

        /// <summary>Ends the game, puts the data folder back to <paramref name="from"/> and starts it again.</summary>
        public void Restore(string from)
        {
            Service.Dispose();
            WindowsFileLock.Retry(() => Directory.Delete(Root, recursive: true));
            Copy(from, Root);
            Directory.Delete(from, recursive: true);
            Service = Open();
        }

        private static void Copy(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (string folder in Directory.GetDirectories(from)) Copy(folder, Path.Combine(to, Path.GetFileName(folder)));
            // A running game holds its lock file, which holds nothing.
            foreach (string file in Directory.GetFiles(from).Where(f => Path.GetExtension(f) != ".lock"))
            {
                string copy = Path.Combine(to, Path.GetFileName(file));
                File.Copy(file, copy);
                // The times of the files tell which import wrote them.
                File.SetLastWriteTimeUtc(copy, File.GetLastWriteTimeUtc(file));
            }
        }

        public void Until(Func<bool> condition, string what) => HangGuard.Until(() =>
        {
            Step();
            return condition();
        }, what);

        /// <summary>Adds the map as the page does, from what the server lists.</summary>
        public ListedMap Add(FakeMap map)
        {
            Server.Maps[map.Number] = map;
            var listed = Listed(map);
            Service.Downloads.Add(listed);
            Step();
            return listed;
        }

        /// <summary>Puts the map on the server and returns it as the server lists it, without a request.</summary>
        public ListedMap Listed(FakeMap map)
        {
            Server.Maps[map.Number] = map;
            return MapJson.Map(Encoding.UTF8.GetBytes(FakeMapServer.Listed(map).ToString()));
        }

        public DownloadState State(long number = 4821) => Service.Downloads.Items.Single(i => i.Number == number).State;

        public DownloadState Finish(long number = 4821)
        {
            // A download left by an earlier run is listed only once it has been read.
            Until(() => Service.Downloads.Items.Any(i => i.Number == number && i.State is DownloadState.Done or DownloadState.Failed),
                $"the download of map {number}");
            return State(number);
        }

        /// <summary>An archive of the map's files, as a player could have it from elsewhere.</summary>
        public static void WriteArchive(string path, FakeMap map)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (var (name, content) in map.Files)
            {
                using var entry = zip.CreateEntry(name).Open();
                entry.Write(content);
            }
        }

        /// <summary>The library as a start of the game would read it.</summary>
        public List<BeatmapSet> ReadLibrary() => TestLibraryFolder.Read(Root);

        public void Dispose()
        {
            Service.Dispose();
            if (Directory.Exists(Root)) WindowsFileLock.Retry(() => Directory.Delete(Root, recursive: true));
        }

        private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text.Replace('\'', '"'));

        public static byte[] Noise(int bytes, int seed)
        {
            var noise = new byte[bytes];
            new Random(seed).NextBytes(noise);
            return noise;
        }

        /// <summary>A Rhythm Typer map with one chart, a song and a picture in a folder of its own.</summary>
        public static FakeMap RhythmTyper(long number = 4821, long version = 1, string mapsetId = "invented-set", int audioBytes = 20_000, int noteAt = 1000, int od = 7)
        {
            var files = new List<(string, byte[])>
            {
                ("meta.json", Utf8("{ 'mapsetId': '" + mapsetId + "', 'songName': 'Invented Song', 'audioFile': 'audio.mp3', " +
                                   "'difficulties': [ { 'name': 'Hard', 'filename': 'song-Hard.rtm.json' } ] }")),
                ("song-Hard.rtm.json", Utf8("{ 'name': 'Hard', 'overallDifficulty': " + od + ", 'notes': [ { 'key': 's', 'time': 500, 'type': 'tap' }, { 'key': 'a', 'time': " + noteAt +
                                            ", 'type': 'tap' } ] }")),
                ("audio.mp3", Noise(audioBytes, (int)number)),
                ("art/background.png", Noise(3_000, (int)number + 1))
            };
            return new FakeMap { Number = number, Version = version, Files = files, ChartHashes = new() { HashOfChart(files) } };
        }

        /// <summary>An osu!mania map of one 4K chart.</summary>
        public static FakeMap Osu(long number = 77)
        {
            string chart = "osu file format v14\n\n[General]\nAudioFilename: audio.mp3\nMode: 3\n\n[Metadata]\nTitle:Invented Song\n" +
                "Artist:Invented Artist\nCreator:Invented Mapper\nVersion:Hard\nBeatmapSetID:9001\n\n[Difficulty]\nCircleSize:4\n" +
                "OverallDifficulty:8\n\n[TimingPoints]\n0,500,4,1,0,100,1,0\n\n[HitObjects]\n64,192,1000,1,0,0:0:0:0:\n";
            return new FakeMap
            {
                Number = number,
                Game = "osu",
                Files = new() { ("Invented Song [Hard].osu", Encoding.UTF8.GetBytes(chart)), ("audio.mp3", Noise(5_000, 3)) },
                ChartHashes = new() { new string('b', 64) }
            };
        }

        // The identity the game gives the chart, which the server lists.
        private static string HashOfChart(List<(string Name, byte[] Content)> files)
        {
            string folder = Path.Combine(Path.GetTempPath(), "openrt-maps-chart-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                foreach (var (name, content) in files.Where(f => f.Name.EndsWith(".json", StringComparison.Ordinal)))
                    File.WriteAllBytes(Path.Combine(folder, name), content);
                var set = RtmParser.LoadFromDirectory(folder)!;
                return NotesIdentity.Resolve(set.Difficulties[0])!;
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }
}
