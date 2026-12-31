using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.MapDownloads;

namespace OpenRT.Tests.MapDownloads
{
    [TestFixture]
    public class DownloadQueueTests
    {
        private DownloadWorld world = null!;

        [SetUp]
        public void SetUp() => world = new DownloadWorld();

        [TearDown]
        public void TearDown() => world.Dispose();

        private static DownloadState Done(DownloadOutcome outcome) => new DownloadState.Done(outcome);

        private static DownloadState Failed(DownloadFailure reason) => new DownloadState.Failed(reason);

        private string InstalledFile() => Directory.GetFiles(world.Charts).Single();

        [Test]
        public void ADownloadedMapIsInTheLibraryAndReadyToPlay()
        {
            var map = DownloadWorld.RhythmTyper();
            var listed = world.Add(map);

            Assert.That(world.Finish(), Is.EqualTo(Done(DownloadOutcome.Installed)));

            var set = world.ReadLibrary().Single();
            var difficulty = set.Difficulties.Single();
            Assert.That(Path.GetFileName(InstalledFile()), Is.EqualTo("Invented Artist - Invented Song [4821].rtm"));
            Assert.That(RtmParser.LoadDifficulty(difficulty), Is.True);
            Assert.That(difficulty.Notes, Has.Count.EqualTo(2));
            using (var zip = ZipFile.OpenRead(InstalledFile()))
                Assert.That(zip.Entries.Select(e => e.FullName), Is.EqualTo(map.Files.Select(f => f.Name)));
            Assert.That(Directory.GetDirectories(world.Staging), Is.Empty, "nothing is left of the download");
            Assert.That(world.Service.Presence(listed), Is.EqualTo(MapPresence.Present), "before the library is read again");
            world.Library = world.ReadLibrary();
            world.Step();
            Assert.That(world.Service.SetOf(listed), Is.SameAs(world.Library.Single()));
        }

        [Test]
        public void TheServerLearnsNothingButTheGameAndTheMapAskedFor()
        {
            world.Add(DownloadWorld.RhythmTyper());
            world.Finish();

            Assert.That(world.Server.Requests.Select(r => r.UserAgent).Distinct(), Is.EqualTo(new[] { "OpenRT/1.2.3" }));
            Assert.That(world.Server.Requests.Where(r => !r.ForFile).Select(r => r.Address.PathAndQuery).Distinct(),
                Is.EqualTo(new[] { "/api/v1/maps/4821/versions/1/files" }));
        }

        [Test]
        public void AnOsuMapComesThroughTheImportAsAPackage()
        {
            world.Add(DownloadWorld.Osu());

            Assert.That(world.Finish(77), Is.EqualTo(Done(DownloadOutcome.Installed)));

            Assert.That(Path.GetExtension(InstalledFile()), Is.EqualTo(".ortm"));
            var set = world.ReadLibrary().Single();
            Assert.That(set.Meta.MapsetId, Is.EqualTo("9001"));
            Assert.That(RtmParser.LoadDifficulty(set.Difficulties.Single()), Is.True);
        }

        [Test]
        public void BreaksAtAnyPlaceAreContinuedWhereTheyHappened([Range(1, 12)] int seed)
        {
            var random = new Random(seed);
            // Every answer brings something before it breaks, so the download always gets on.
            world.Server.BreakAfter = (_, length) => random.Next(3) == 0 ? null : random.Next(1, length + 1);
            var map = DownloadWorld.RhythmTyper();
            world.Add(map);

            Assert.That(world.Finish(), Is.EqualTo(Done(DownloadOutcome.Installed)));

            using var zip = ZipFile.OpenRead(InstalledFile());
            foreach (var (name, content) in map.Files)
            {
                using var kept = new MemoryStream();
                using (var entry = zip.GetEntry(name)!.Open()) entry.CopyTo(kept);
                Assert.That(FakeMapServer.Hash(kept.ToArray()), Is.EqualTo(FakeMapServer.Hash(content)), name);
            }
            Assert.That(world.Server.FileRequests.Where(r => r.From != null).Select(r => r.IfRange), Has.None.Null);
        }

        [Test]
        public void AContinuedFileThatChangedIsTakenWholeAgain()
        {
            bool broken = false;
            world.Server.BreakAfter = (_, length) =>
            {
                if (broken || length < 10_000) return null;
                broken = true;
                return 4_000;
            };
            world.Delay = (_, _) =>
            {
                world.Server.TagSalt = "-again";
                return Task.CompletedTask;
            };
            world.Add(DownloadWorld.RhythmTyper());

            Assert.That(world.Finish(), Is.EqualTo(Done(DownloadOutcome.Installed)));
            Assert.That(world.Server.FileRequests.Count(r => r.From == 4_000 && r.IfRange != null), Is.EqualTo(1));
        }

        [Test]
        public void AServerThatNeverContinuesAFileDoesNotHaveItLoadedForEver()
        {
            world.Server.IgnoresRange = true;
            world.Server.BreakAfter = (_, length) => length == 20_000 ? 5_000 : null;
            var map = DownloadWorld.RhythmTyper();
            world.Add(map);

            Assert.That(world.Finish(), Is.EqualTo(Failed(DownloadFailure.Connection)));
            string audio = FakeMapServer.Hash(map.Files.Single(f => f.Name == "audio.mp3").Content);
            Assert.That(world.Server.FileRequests.Count(r => r.Address.AbsolutePath.EndsWith(audio, StringComparison.Ordinal)), Is.EqualTo(7));
        }

        [Test]
        public void AnOldListPageDoesNotTakeANewerDownloadBack()
        {
            world.Add(DownloadWorld.RhythmTyper(version: 2, noteAt: 2000));
            world.Finish();
            world.Service.Downloads.ClearFinished();
            int fetched = world.Server.FileRequests.Count;

            world.Add(DownloadWorld.RhythmTyper());

            Assert.That(world.Finish(), Is.EqualTo(Done(DownloadOutcome.AlreadyPresent)));
            Assert.That(world.Server.FileRequests, Has.Count.EqualTo(fetched));
        }

        [Test]
        public void AWrongContentIsFetchedAgainAndAcceptedOnceItIsRight()
        {
            int wrong = 0;
            world.Server.Sent = (_, content) => content.Length == 20_000 && wrong++ == 0 ? new byte[content.Length] : content;
            world.Add(DownloadWorld.RhythmTyper());

            Assert.That(world.Finish(), Is.EqualTo(Done(DownloadOutcome.Installed)));
        }

        [TestCase("other content", true)]
        [TestCase("longer", true)]
        [TestCase("longer", false)]
        [TestCase("shorter", true)]
        public void AFileThatStaysWrongFailsTheDownload(string fault, bool statesLength)
        {
            world.Server.StatesLength = statesLength;
            world.Server.Sent = (_, content) => content.Length != 20_000 ? content : fault switch
            {
                "longer" => content.Append((byte)1).ToArray(),
                "shorter" => content.Take(100).ToArray(),
                _ => new byte[content.Length]
            };
            world.Add(DownloadWorld.RhythmTyper());

            Assert.That(world.Finish(), Is.EqualTo(Failed(DownloadFailure.Damaged)));
            Assert.That(Directory.GetFiles(world.Charts), Is.Empty);
        }

        [Test]
        public void AFileThatKeepsEndingEarlyFailsForTheConnection()
        {
            world.Server.StatesLength = false;
            world.Server.Sent = (_, content) => content.Length != 20_000 ? content : Array.Empty<byte>();
            world.Add(DownloadWorld.RhythmTyper());

            Assert.That(world.Finish(), Is.EqualTo(Failed(DownloadFailure.Connection)));
        }

        [Test]
        public void AConnectionThatBringsNothingCountsAsBroken()
        {
            world.Stall = TimeSpan.FromMilliseconds(100);
            world.Restart();
            world.Server.Hold = (0, new TaskCompletionSource().Task);
            world.Add(DownloadWorld.RhythmTyper());

            Assert.That(world.Finish(), Is.EqualTo(Failed(DownloadFailure.Connection)));
        }

        [Test]
        public void RefusedAddressesAreAskedForAgain()
        {
            bool expired = false;
            world.Server.Intercept = request =>
            {
                if (expired || request.RequestUri!.Host != FakeMapServer.FilesHost) return null;
                expired = true;
                world.Server.ExpireAddresses();
                return null;
            };
            world.Add(DownloadWorld.RhythmTyper());

            Assert.That(world.Finish(), Is.EqualTo(Done(DownloadOutcome.Installed)));
            Assert.That(world.Server.Requests.Count(r => r.Address.AbsolutePath.EndsWith("/files", StringComparison.Ordinal)), Is.EqualTo(2));
        }

        [Test]
        public void AddressesPastTheirTimeAreRenewedBeforeTheyAreUsed()
        {
            world.Server.Intercept = request =>
            {
                if (request.RequestUri!.Host != FakeMapServer.FilesHost || world.Ahead != default) return null;
                world.Ahead = TimeSpan.FromHours(1);
                return null;
            };
            world.Add(DownloadWorld.RhythmTyper());

            Assert.That(world.Finish(), Is.EqualTo(Done(DownloadOutcome.Installed)));
            Assert.That(world.Server.Requests.Count(r => r.Address.AbsolutePath.EndsWith("/files", StringComparison.Ordinal)), Is.EqualTo(2));
        }

        [Test]
        public void AddressesRefusedEvenWhenNewCountAsAClosedServer()
        {
            world.Server.Intercept = request => request.RequestUri!.Host == FakeMapServer.FilesHost
                ? FakeMapServer.Status(HttpStatusCode.Forbidden)
                : null;
            world.Add(DownloadWorld.RhythmTyper());

            Assert.That(world.Finish(), Is.EqualTo(Failed(DownloadFailure.Closed)));
            Assert.That(world.Server.FileRequests, Has.Count.EqualTo(2));
        }

        [Test]
        public void OneDownloadFailsForAServerThatRefusesAndTheOthersWait()
        {
            var over = new TaskCompletionSource();
            world.Delay = (_, cancel) => over.Task.WaitAsync(cancel);
            world.Server.Intercept = request => request.RequestUri!.Host == FakeMapServer.FilesHost
                ? FakeMapServer.Status(HttpStatusCode.Forbidden)
                : null;
            var maps = Enumerable.Range(1, 4).Select(number => DownloadWorld.RhythmTyper(number, mapsetId: "set" + number)).ToList();
            foreach (var map in maps) world.Add(map);

            world.Until(() => world.Service.Downloads.Items.Count(i => i.State is DownloadState.Waiting { Reason: WaitReason.Closed }) == 3,
                "the others to wait");
            var failed = world.Service.Downloads.Items.Single(i => i.State is DownloadState.Failed);
            Assert.That(failed.State, Is.EqualTo(Failed(DownloadFailure.Closed)));
            // The fourth started once the server was taken to be closed, so it asked for none of its files.
            string fourth = FakeMapServer.Hash(maps[3].Files[0].Content);
            Assert.That(world.Server.FileRequests.Where(r => r.Address.AbsolutePath.EndsWith(fourth, StringComparison.Ordinal)), Is.Empty);

            world.Server.Intercept = null;
            world.Service.Downloads.Retry(failed.Number);
            Assert.That(world.Finish(failed.Number), Is.EqualTo(Done(DownloadOutcome.Installed)));
            over.SetResult();
            for (int number = 1; number <= 4; number++)
                Assert.That(world.Finish(number), Is.EqualTo(Done(DownloadOutcome.Installed)));
        }

        [Test]
        public void TooManyRequestsAreWaitedOutForAsLongAsTheServerSays()
        {
            var over = new TaskCompletionSource();
            world.Delay = (_, cancel) => over.Task.WaitAsync(cancel);
            int asked = 0;
            world.Server.Intercept = request => request.RequestUri!.AbsolutePath.EndsWith("/files", StringComparison.Ordinal) && asked++ == 0
                ? FakeMapServer.Status(HttpStatusCode.TooManyRequests, TimeSpan.FromSeconds(7))
                : null;
            world.Add(DownloadWorld.RhythmTyper());

            world.Until(() => world.State() is DownloadState.Waiting { Reason: WaitReason.TooManyRequests }, "the wait");
            world.Service.Downloads.Retry(4821);
            Assert.That(world.State(), Is.InstanceOf<DownloadState.Waiting>(), "a wait the server asked for is not cut short");
            over.SetResult();

            Assert.That(world.Finish(), Is.EqualTo(Done(DownloadOutcome.Installed)));
            Assert.That(world.Delays, Is.EqualTo(new[] { TimeSpan.FromSeconds(7) }));
        }

        [Test]
        public void WithoutAConnectionADownloadWaitsForAsLongAsItTakes()
        {
            world.Network = false;
            int refused = 0;
            world.Server.Intercept = request =>
            {
                if (request.RequestUri!.Host != FakeMapServer.FilesHost) return null;
                if (++refused > 12) world.Network = true;
                return world.Network ? null : throw new HttpRequestException("no route");
            };
            world.Add(DownloadWorld.RhythmTyper());

            Assert.That(world.Finish(), Is.EqualTo(Done(DownloadOutcome.Installed)));
            Assert.That(world.Delays.Max(), Is.EqualTo(TimeSpan.FromSeconds(30)), "the waits grow up to half a minute");
        }

        [Test]
        public void AServerThatStaysAwayFailsTheDownloadWhichCanBeTriedAgain()
        {
            world.Server.Intercept = _ => throw new HttpRequestException("connection refused");
            world.Add(DownloadWorld.RhythmTyper());

            Assert.That(world.Finish(), Is.EqualTo(Failed(DownloadFailure.Connection)));
            Assert.That(world.Delays.Select(d => d.TotalSeconds), Is.EqualTo(new[] { 1.0, 2, 4, 8, 16 }));

            world.Server.Intercept = null;
            world.Service.Downloads.Retry(4821);
            Assert.That(world.Finish(), Is.EqualTo(Done(DownloadOutcome.Installed)));
        }

        [Test]
        public void AWaitForTheConnectionEndsAtOnceWhenAsked()
        {
            world.Delay = (_, cancel) => new TaskCompletionSource().Task.WaitAsync(cancel);
            int asked = 0;
            world.Server.Intercept = _ => asked++ == 1 ? throw new HttpRequestException("reset") : null;
            world.Add(DownloadWorld.RhythmTyper());
            world.Until(() => world.State() is DownloadState.Waiting { Reason: WaitReason.Connection }, "the wait");

            world.Service.Downloads.RetryAll();

            Assert.That(world.Finish(), Is.EqualTo(Done(DownloadOutcome.Installed)));
        }

        [Test]
        public void AClosedServerFailsTheDownloadAfterAFewTries()
        {
            world.Server.Intercept = request => request.RequestUri!.AbsolutePath.EndsWith("/files", StringComparison.Ordinal)
                ? FakeMapServer.Status(HttpStatusCode.ServiceUnavailable)
                : null;
            world.Add(DownloadWorld.RhythmTyper());

            Assert.That(world.Finish(), Is.EqualTo(Failed(DownloadFailure.Closed)));
            Assert.That(world.Delays, Has.Count.EqualTo(3));
        }

        [TestCase(HttpStatusCode.NotFound, DownloadFailure.NotFound)]
        [TestCase(HttpStatusCode.Gone, DownloadFailure.Gone)]
        [TestCase(HttpStatusCode.BadRequest, DownloadFailure.Refused)]
        public void AMapThatCannotBeHadFailsAndLeavesNothing(HttpStatusCode status, DownloadFailure reason)
        {
            world.Server.Intercept = request => request.RequestUri!.AbsolutePath.EndsWith("/files", StringComparison.Ordinal)
                ? FakeMapServer.Status(status)
                : null;
            world.Add(DownloadWorld.RhythmTyper());

            Assert.That(world.Finish(), Is.EqualTo(Failed(reason)));
            Assert.That(Directory.GetFileSystemEntries(world.Staging), Is.Empty);
        }

        [TestCase("../outside.json")]
        [TestCase("art/../../outside.json")]
        [TestCase("/etc/outside.json")]
        [TestCase("C:/outside.json")]
        [TestCase("c:outside.json")]
        [TestCase("art\\..\\outside.json")]
        [TestCase("CON")]
        [TestCase("art/nul.png")]
        [TestCase("COM1.json")]
        [TestCase("lpt\u00b9 .png")]
        [TestCase("art./outside.png")]
        [TestCase("outside.png.")]
        [TestCase("outside.png ")]
        [TestCase("art//outside.png")]
        [TestCase("art/")]
        [TestCase("")]
        [TestCase("new\nline.png")]
        [TestCase("meta.json:stream")]
        [TestCase("META.json")]
        [TestCase("ART/other.png")]
        [TestCase("art")]
        public void AHostileNameFailsTheDownloadBeforeAnyFileIsFetched(string name)
        {
            var map = DownloadWorld.RhythmTyper();
            map.Files.Add((name, new byte[] { 1 }));
            world.Add(map);

            Assert.That(world.Finish(), Is.EqualTo(Failed(DownloadFailure.UnsafeName)));
            Assert.That(world.Server.FileRequests, Is.Empty);
            Assert.That(Directory.GetFiles(world.Root, "*", SearchOption.AllDirectories)
                .Where(f => Path.GetFileName(f).Contains("outside", StringComparison.Ordinal)), Is.Empty);
        }

        [TestCase("../outside")]
        [TestCase("a/b")]
        [TestCase("..")]
        [TestCase("c:set")]
        [TestCase("set.")]
        public void ASetIdHasToBeAPlainName(string id)
        {
            world.Add(DownloadWorld.RhythmTyper(mapsetId: id));

            Assert.That(world.Finish(), Is.EqualTo(Failed(DownloadFailure.UnsafeName)));
            Assert.That(Directory.GetFiles(world.Charts), Is.Empty);
        }

        [Test]
        public void ANameWindowsCannotTakeIsRefusedThereWithItsOwnReason([Values] bool windows)
        {
            world.Windows = windows;
            world.Restart();
            var map = DownloadWorld.RhythmTyper();
            map.Files.Add(("art/why?.png", new byte[] { 1 }));
            world.Add(map);

            Assert.That(world.Finish(),
                Is.EqualTo(windows ? Failed(DownloadFailure.NameUnusableHere) : Done(DownloadOutcome.Installed)));
        }

        [Test]
        public void AMapThatWouldLeaveItsFolderByItsTitleStaysInTheChartFolder()
        {
            var map = DownloadWorld.RhythmTyper();
            map.Artist = "../..";
            map.Title = "a/b\\c:d " + new string('x', 400);
            world.Add(map);

            Assert.That(world.Finish(), Is.EqualTo(Done(DownloadOutcome.Installed)));

            Assert.That(Path.GetDirectoryName(InstalledFile()), Is.EqualTo(world.Charts));
            Assert.That(Path.GetFileName(InstalledFile()), Does.EndWith(" [4821].rtm"));
        }

        [TestCase("packs", DownloadFailure.NeedsNewerVersion)]
        [TestCase("bms", DownloadFailure.UnsupportedGame)]
        [TestCase("too large", DownloadFailure.TooLarge)]
        [TestCase("no chart", DownloadFailure.NotImportable)]
        public void AMapTheGameCannotTakeSaysWhy(string what, DownloadFailure reason)
        {
            var map = DownloadWorld.RhythmTyper();
            if (what == "packs") map.Packed = true;
            if (what == "bms") map.Game = "bms";
            if (what == "no chart") map.Files.RemoveAll(f => f.Name.EndsWith(".rtm.json", StringComparison.Ordinal));
            if (what == "too large")
                world.Server.Intercept = request => request.RequestUri!.AbsolutePath.EndsWith("/files", StringComparison.Ordinal)
                    ? new HttpResponseMessage
                    {
                        Content = new StringContent("{\"map\":4821,\"version\":1,\"game\":\"rhythmtyper\",\"expires\":\"2030-01-01T00:00:00Z\"," +
                            "\"files\":[{\"name\":\"audio.mp3\",\"bytes\":3000000000,\"sha256\":\"" + new string('c', 64) +
                            "\",\"url\":\"https://files.example.test/x\"}],\"packs\":[]}", Encoding.UTF8, "application/json")
                    }
                    : null;
            world.Add(map);

            Assert.That(world.Finish(), Is.EqualTo(Failed(reason)));
            Assert.That(Directory.Exists(world.Charts) ? Directory.GetFiles(world.Charts) : Array.Empty<string>(), Is.Empty);
        }

        [Test]
        public void TheFreeSpaceIsToldAlsoBeforeTheFolderIsMade()
        {
            Assert.That(new DownloadDisk().FreeBytes(Path.Combine(world.Root, "not", "made")), Is.GreaterThan(0));
        }

        [Test]
        public void TooLittleRoomFailsBeforeAnythingIsFetched()
        {
            world.Disk.Free = MapFetch.SpareBytes + 30_000;
            world.Add(DownloadWorld.RhythmTyper());

            Assert.That(world.Finish(), Is.EqualTo(Failed(DownloadFailure.NoSpace)));
            Assert.That(world.Server.FileRequests, Is.Empty);

            world.Disk.Free = null;
            world.Service.Downloads.Retry(4821);
            Assert.That(world.Finish(), Is.EqualTo(Done(DownloadOutcome.Installed)));
        }

        [Test]
        public void ADriveThatFillsUpKeepsWhatArrivedForTheNextTry()
        {
            world.Disk.FullAfter = 8_000;
            world.Add(DownloadWorld.RhythmTyper());

            Assert.That(world.Finish(), Is.EqualTo(Failed(DownloadFailure.NoSpace)));
            Assert.That(Directory.GetFiles(world.Staging, "*", SearchOption.AllDirectories), Is.Not.Empty);

            world.Disk.FullAfter = null;
            world.Service.Downloads.Retry(4821);
            Assert.That(world.Finish(), Is.EqualTo(Done(DownloadOutcome.Installed)));
            Assert.That(world.Server.FileRequests.Any(r => r.From > 0), Is.True);
        }

        [Test]
        public void AnArchiveLeftByAFailedImportIsNotTakenForALaterVersion()
        {
            int asked = 0;
            // The room for the archive is asked for first, and then the room for the import's copy of it, which is refused.
            world.Disk.Asked = folder =>
            {
                if (folder == world.Charts) world.Disk.Free = ++asked >= 2 ? 0 : null;
            };
            world.Add(DownloadWorld.RhythmTyper());
            Assert.That(world.Finish(), Is.EqualTo(Failed(DownloadFailure.NoSpace)));
            world.Disk.Asked = null;
            world.Disk.Free = null;
            var next = DownloadWorld.RhythmTyper(version: 2, noteAt: 2000);

            world.Add(next);

            Assert.That(world.Finish(), Is.EqualTo(Done(DownloadOutcome.Installed)));
            using var zip = ZipFile.OpenRead(InstalledFile());
            using var chart = new StreamReader(zip.GetEntry("song-Hard.rtm.json")!.Open());
            Assert.That(chart.ReadToEnd(), Is.EqualTo(Encoding.UTF8.GetString(next.Files.Single(f => f.Name == "song-Hard.rtm.json").Content)));
        }

        [Test]
        public void AFailedImportAskedForAgainStillKnowsItsOwnFile()
        {
            string job = Path.Combine(world.Staging, "4821");
            // The files are fetched while a play holds the import back, so that every record of them is written before the
            // drive starts to refuse, and the one the import itself writes is the next.
            var map = DownloadWorld.RhythmTyper();
            world.Server.Maps[map.Number] = map;
            var listed = world.Listed(map);
            world.Step(playing: true);
            world.Service.Downloads.Add(listed);
            string written = Path.Combine(job, DownloadStore.JobFileName);
            HangGuard.Until(() => world.State() is DownloadState.Installing
                && File.Exists(written) && File.ReadAllText(written).Contains("meta.json", StringComparison.Ordinal), "the files to be here");
            bool refused = false;
            // The file lands in the library and the drive takes nothing more, so no record of the installed map is written.
            world.Disk.Accessing = path =>
            {
                if (refused || path != job || !Directory.Exists(job)) return;
                if (Directory.EnumerateFiles(job, "*.rtm", SearchOption.AllDirectories).SingleOrDefault() is not { } archive) return;
                refused = true;
                string landed = Path.Combine(world.Charts, Path.GetFileName(archive));
                File.Copy(archive, landed);
                File.SetLastWriteTimeUtc(landed, File.GetLastWriteTimeUtc(archive));
                throw new IOException("no space left", OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28);
            };
            Assert.That(world.Finish(), Is.EqualTo(Failed(DownloadFailure.NoSpace)));
            world.Disk.Accessing = null;

            world.Service.Downloads.Add(listed);

            Assert.That(world.Finish(), Is.EqualTo(Done(DownloadOutcome.Installed)));
            Assert.That(world.Service.FileOf(4821), Is.EqualTo(InstalledFile()));
        }

        [Test]
        public void AFullDriveThatRefusesTheLockIsToldAsAFullDrive()
        {
            world.Disk.Accessing = path =>
            {
                if (path.EndsWith(".lock", StringComparison.Ordinal))
                    throw new IOException("no space left", OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28);
            };

            world.Add(DownloadWorld.RhythmTyper());

            Assert.That(world.Finish(), Is.EqualTo(Failed(DownloadFailure.NoSpace)));
        }

        [Test]
        public void ALinkWhereAVersionIsPutTogetherIsRemovedAndNotFollowed()
        {
            if (OperatingSystem.IsWindows()) Assert.Ignore("Windows makes links only for some accounts.");
            string elsewhere = Path.Combine(world.Root, "elsewhere");
            Directory.CreateDirectory(elsewhere);
            File.WriteAllText(Path.Combine(elsewhere, "keep"), "keep");
            // A list of its own, so that the lock of the running service is not in the way.
            using var store = new DownloadStore(world.Charts, Path.Combine(world.Root, "other.json"), world.Disk, world.Log.Enqueue);
            store.Prepare(4821);
            Directory.CreateSymbolicLink(store.VersionFolder(4821, 1), elsewhere);

            store.ClearOtherVersions(4821, 1);

            Assert.That(new DirectoryInfo(store.VersionFolder(4821, 1)).LinkTarget, Is.Null);
            Assert.That(Directory.GetFiles(elsewhere).Select(Path.GetFileName), Is.EqualTo(new[] { "keep" }));
        }

        [Test]
        public void SpaceThatShrinksDuringADownloadStopsIt()
        {
            world.Server.Intercept = request =>
            {
                if (request.RequestUri!.Host == FakeMapServer.FilesHost) world.Disk.Free = MapFetch.SpareBytes;
                return null;
            };
            world.Add(DownloadWorld.RhythmTyper(audioBytes: 9 * 1024 * 1024));

            Assert.That(world.Finish(), Is.EqualTo(Failed(DownloadFailure.NoSpace)));
        }

        [Test]
        public void ThreeDownloadsRunAndTheOthersWaitTheirTurn()
        {
            var release = new TaskCompletionSource();
            world.Server.Hold = (0, release.Task);
            for (int number = 1; number <= 5; number++)
                world.Add(DownloadWorld.RhythmTyper(number, mapsetId: "set" + number));

            world.Until(() => world.Server.FileRequests.Count == 3, "three files to be asked for");
            Assert.That(world.Service.Downloads.Items.Select(i => i.State), Is.EqualTo(new DownloadState[]
            {
                new DownloadState.Downloading(), new DownloadState.Downloading(), new DownloadState.Downloading(),
                new DownloadState.Queued(), new DownloadState.Queued()
            }));

            release.SetResult();
            for (int number = 1; number <= 5; number++)
                Assert.That(world.Finish(number), Is.EqualTo(Done(DownloadOutcome.Installed)));
            Assert.That(world.Service.Downloads.Items.Select(i => i.ReceivedBytes == i.TotalBytes), Has.All.True);
            world.Service.Downloads.ClearFinished();
            Assert.That(world.Service.Downloads.Items, Is.Empty);
        }

        // As many downloads as this, in a queue that has not begun: nothing starts before the library has been read.
        private void Queue(int count)
        {
            for (int number = 1; number <= count; number++)
                world.Service.Downloads.Add(world.Listed(DownloadWorld.RhythmTyper(number, mapsetId: "set" + number)));
        }

        private void UntilThreeRun() =>
            world.Until(() => new long[] { 1, 2, 3 }.All(number => world.State(number) is DownloadState.Downloading), "the first three to run");

        private long[] Order => world.Service.Downloads.Items.Select(i => i.Number).ToArray();

        [TestCase(5, -1, new long[] { 1, 2, 3, 5, 4 })]
        [TestCase(2, 2, new long[] { 1, 3, 4, 2, 5 })]
        [TestCase(1, -1, new long[] { 1, 2, 3, 4, 5 })]
        [TestCase(5, 1, new long[] { 1, 2, 3, 4, 5 })]
        [TestCase(4, -100, new long[] { 4, 1, 2, 3, 5 })]
        [TestCase(1, int.MaxValue, new long[] { 2, 3, 4, 5, 1 })]
        [TestCase(3, int.MinValue, new long[] { 3, 1, 2, 4, 5 })]
        [TestCase(9, 1, new long[] { 1, 2, 3, 4, 5 })]
        public void AWaitingDownloadMovesByPlacesAndStopsAtTheEnds(long number, int by, long[] expected)
        {
            Queue(5);
            var before = Order;

            bool moved = world.Service.Downloads.Move(number, by);

            Assert.That(Order, Is.EqualTo(expected));
            Assert.That(moved, Is.EqualTo(!before.SequenceEqual(expected)));
        }

        [Test]
        public void ADownloadMovedFirstIsTheNextToStart()
        {
            var release = new TaskCompletionSource();
            world.Server.Hold = (0, release.Task);
            for (int number = 1; number <= 6; number++) world.Add(DownloadWorld.RhythmTyper(number, mapsetId: "set" + number));
            UntilThreeRun();

            Assert.That(world.Service.Downloads.MoveFirst(6), Is.True);

            Assert.That(Order, Is.EqualTo(new long[] { 1, 2, 3, 6, 4, 5 }), "before the others that wait, behind those that run");
            world.Service.Downloads.Pause(1);
            world.Until(() => world.State(6) is DownloadState.Downloading, "it to take the free place");
            Assert.That((world.State(4), world.State(5)), Is.EqualTo(((DownloadState)new DownloadState.Queued(), (DownloadState)new DownloadState.Queued())));
            release.SetResult();
        }

        [Test]
        public void OnlyWaitingAndPausedDownloadsChangePlaces()
        {
            world.Server.Hold = (0, new TaskCompletionSource().Task);
            for (int number = 1; number <= 5; number++) world.Add(DownloadWorld.RhythmTyper(number, mapsetId: "set" + number));
            var downloads = world.Service.Downloads;
            UntilThreeRun();

            Assert.That((downloads.Move(1, 1), downloads.MoveFirst(3)), Is.EqualTo((false, false)), "they run");
            downloads.Pause(2);
            world.Until(() => world.State(4) is DownloadState.Downloading, "the fourth to take the place");
            Assert.That(downloads.Move(5, -1), Is.True);

            Assert.That(Order, Is.EqualTo(new long[] { 1, 5, 2, 3, 4 }), "the paused one is the only other that waits");
        }

        [Test]
        public void TheOrderAPlayerMadeIsKeptOverARestart()
        {
            // On a clock that stands, no number is left between two downloads that were added one after the other.
            world.At = DateTimeOffset.UtcNow;
            Queue(8);
            var downloads = world.Service.Downloads;
            downloads.PauseAll();
            for (int i = 0; i < 30; i++)
            {
                downloads.Move(Order[^1], -6);
                downloads.MoveFirst(Order[4]);
            }
            downloads.Move(Order[2], 3);
            var order = Order;

            world.Restart();
            world.Until(() => world.Service.Downloads.Items.Count == 8, "the downloads to be taken up");

            Assert.That(Order, Is.EqualTo(order));
            world.Service.Downloads.Add(world.Listed(DownloadWorld.RhythmTyper(9, mapsetId: "set9")));
            Assert.That(Order[^1], Is.EqualTo(9), "a new one still comes last");
        }

        [Test]
        public void MovingWritesFewRecordsHoweverLongTheQueueIs()
        {
            world.At = DateTimeOffset.UtcNow;
            int written = 0;
            world.Disk.Accessing = path =>
            {
                if (path.StartsWith(world.Staging, StringComparison.Ordinal)) Interlocked.Increment(ref written);
            };
            Queue(200);

            for (int i = 0; i < 100; i++) world.Service.Downloads.Move(Order[^1], -198);
            var order = Order;
            world.Service.Dispose();

            // The 200 that were added, and far from 200 for each move.
            Assert.That(written, Is.LessThan(200 + 2_000));
            world.Restart();
            world.Until(() => world.Service.Downloads.Items.Count == 200, "the downloads to be taken up");
            Assert.That(Order, Is.EqualTo(order));
        }

        [Test]
        public void ADownloadThatEndsAsOthersMoveDoesNotComeBack()
        {
            world.At = DateTimeOffset.UtcNow;
            FakeMap Map(long number) => DownloadWorld.RhythmTyper(number, mapsetId: "set" + number);
            world.Add(Map(1));
            world.Finish(1);
            var downloads = world.Service.Downloads;
            downloads.ClearFinished();
            world.Server.Hold = (0, new TaskCompletionSource().Task);
            void AddPaused(long number)
            {
                downloads.Add(world.Listed(Map(number)));
                downloads.Pause(number);
            }
            AddPaused(5);
            AddPaused(2);
            // The first map is found in the library, and its record is still on the disk while the others move.
            using var removing = new ManualResetEventSlim();
            using var moved = new ManualResetEventSlim();
            string own = Path.Combine(world.Staging, "1");
            world.Disk.Accessing = path =>
            {
                if (path != own || !File.Exists(Path.Combine(own, "job.json"))) return;
                removing.Set();
                moved.Wait();
            };
            downloads.Add(world.Listed(Map(1)));
            HangGuard.Wait(removing, "the record of the map to go");
            AddPaused(3);

            // No number is left between the first two, so all that stand behind are numbered anew.
            downloads.Move(3, -1);
            Assert.That(Order, Is.EqualTo(new long[] { 5, 3, 2, 1 }));
            moved.Set();
            world.Until(() => world.State(1) is DownloadState.Done, "the download to end");

            world.Restart();
            world.Until(() => world.Service.Downloads.Items.Count >= 3, "the others to be taken up");
            Assert.That(Order, Is.EqualTo(new long[] { 5, 3, 2 }));
        }

        [Test]
        public void MovingWhileDownloadsStartEndAndFailLosesNone([Range(1, 6)] int seed)
        {
            // Each tenth map is not there, so that some fail while others start and arrive.
            world.Server.Intercept = request => request.RequestUri!.AbsolutePath.EndsWith("0/versions/1/files", StringComparison.Ordinal)
                ? FakeMapServer.Status(HttpStatusCode.NotFound) : null;
            world.At = DateTimeOffset.UtcNow;
            var random = new Random(seed);
            const int Count = 30;
            for (int number = 1; number <= Count; number++)
                world.Service.Downloads.Add(world.Listed(DownloadWorld.RhythmTyper(number, mapsetId: "set" + number)));
            var downloads = world.Service.Downloads;

            world.Until(() =>
            {
                for (int i = 0; i < 5; i++) downloads.Move(random.Next(1, Count + 1), random.Next(-8, 9));
                downloads.MoveFirst(random.Next(1, Count + 1));
                var items = downloads.Items;
                Assert.That(items.Select(i => i.Number).Order(), Is.EqualTo(Enumerable.Range(1, Count).Select(n => (long)n)));
                Assert.That(items.Count(i => i.State is DownloadState.Downloading or DownloadState.Installing or DownloadState.Waiting),
                    Is.LessThanOrEqualTo(DownloadQueue.AtOnce));
                return items.All(i => i.State is DownloadState.Done or DownloadState.Failed);
            }, "every download to end");

            Assert.That(downloads.Items.Where(i => i.State is DownloadState.Failed).Select(i => i.Number), Is.EquivalentTo(new long[] { 10, 20, 30 }));
            world.Restart();
            world.Service.Downloads.Add(world.Listed(DownloadWorld.RhythmTyper(99, mapsetId: "set99")));
            world.Finish(99);
            Assert.That(Order, Is.EqualTo(new long[] { 99 }), "none that ended comes back");
        }

        [Test]
        public void TheSameMapAddedTwiceIsDownloadedOnce()
        {
            var release = new TaskCompletionSource();
            world.Server.Hold = (0, release.Task);
            var map = DownloadWorld.RhythmTyper();
            world.Add(map);
            world.Add(map);

            Assert.That(world.Service.Downloads.Items, Has.Count.EqualTo(1));
            release.SetResult();
            world.Finish();
            Assert.That(world.Server.FileRequests, Has.Count.EqualTo(map.Files.Count));
        }

        [Test]
        public void APausedDownloadFreesItsPlaceAndGoesOnWhereItStopped()
        {
            var release = new TaskCompletionSource();
            world.Server.Hold = (5_000, release.Task);
            for (int number = 1; number <= 4; number++)
                world.Add(DownloadWorld.RhythmTyper(number, mapsetId: "set" + number));
            world.Until(() => world.Service.Downloads.Items[0].ReceivedBytes > 5_000, "bytes of the first map");

            world.Service.Downloads.Pause(1);

            Assert.That(world.State(1), Is.InstanceOf<DownloadState.Paused>());
            world.Until(() => world.State(4) is DownloadState.Downloading, "the fourth to take the place");
            release.SetResult();
            for (int number = 2; number <= 4; number++) world.Finish(number);
            Assert.That(world.State(1), Is.InstanceOf<DownloadState.Paused>());

            world.Service.Downloads.ResumeAll();
            Assert.That(world.Finish(1), Is.EqualTo(Done(DownloadOutcome.Installed)));
            Assert.That(world.Server.FileRequests.Count(r => r.From == 5_000), Is.EqualTo(1));
        }

        [Test]
        public void CancellingWhileAFileIsWrittenLeavesNothing()
        {
            world.Server.Hold = (5_000, new TaskCompletionSource().Task);
            world.Add(DownloadWorld.RhythmTyper());
            world.Until(() => world.Service.Downloads.Items[0].ReceivedBytes > 5_000, "bytes to be written");

            world.Service.Downloads.CancelAll();

            Assert.That(world.Service.Downloads.Items, Is.Empty);
            HangGuard.Until(() => Directory.GetFileSystemEntries(world.Staging).Length == 0, "the folder of the download to go");
            Assert.That(Directory.GetFiles(world.Charts), Is.Empty);
        }

        [Test]
        public void CancellingAllClearsWhatIsNotFinishedAndStartsNothing()
        {
            world.Server.Intercept = request => request.RequestUri!.AbsolutePath.EndsWith("/2/versions/1/files", StringComparison.Ordinal)
                ? FakeMapServer.Status(HttpStatusCode.NotFound) : null;
            FakeMap Map(long number) => DownloadWorld.RhythmTyper(number, mapsetId: "set" + number);
            world.Add(Map(1));
            world.Finish(1);
            world.Add(Map(2));
            world.Finish(2);
            world.Server.Hold = (5_000, new TaskCompletionSource().Task);
            for (int number = 3; number <= 9; number++) world.Add(Map(number));
            var downloads = world.Service.Downloads;
            world.Until(() => downloads.Items.Count(i => i.State is DownloadState.Downloading && i.ReceivedBytes > 5_000) == 3, "bytes of three maps");
            downloads.Pause(9);
            int asked = world.Server.Requests.Count;

            downloads.CancelAll();

            Assert.That(downloads.Items.Select(i => i.Number), Is.EqualTo(new long[] { 1 }), "running, waiting, paused and failed ones go");
            HangGuard.Until(() => Directory.GetFileSystemEntries(world.Staging).Length == 0, "the folders of the downloads to go");
            Assert.That(world.Server.Requests, Has.Count.EqualTo(asked), "none that waited has begun in between");
            Assert.That(Directory.GetFiles(world.Charts), Has.Length.EqualTo(1), "the finished map stays in the library");

            world.Restart();
            world.Server.Hold = null;
            world.Add(Map(4));
            world.Finish(4);
            Assert.That(world.Service.Downloads.Items.Select(i => i.Number), Is.EqualTo(new long[] { 4 }), "the next start of the game takes none of them up");
        }

        [Test]
        public void ADownloadThatEndsAsAllAreCancelledDoesNotComeBack([Values(false, true)] bool restarted)
        {
            world.Add(DownloadWorld.RhythmTyper());
            world.Finish();
            var downloads = world.Service.Downloads;
            downloads.ClearFinished();
            // The map is found in the library, and its record is about to go when everything is cancelled.
            using var ending = new ManualResetEventSlim();
            using var cancelled = new ManualResetEventSlim();
            string own = Path.Combine(world.Staging, "4821");
            world.Disk.Accessing = path =>
            {
                if (path != own || !File.Exists(Path.Combine(own, "job.json"))) return;
                ending.Set();
                cancelled.Wait();
            };
            world.Add(DownloadWorld.RhythmTyper());
            HangGuard.Wait(ending, "the download to end");

            downloads.CancelAll();
            cancelled.Set();

            HangGuard.Until(() => Directory.GetFileSystemEntries(world.Staging).Length == 0, "the folder of the download to go");
            if (restarted) world.Restart();
            world.Add(DownloadWorld.RhythmTyper(2, mapsetId: "set2"));
            world.Finish(2);
            Assert.That(world.Service.Downloads.Items.Select(i => i.Number), Is.EqualTo(new long[] { 2 }));
            Assert.That(Directory.GetFiles(world.Charts), Has.Length.EqualTo(2), "the map itself stays");
        }

        [Test]
        public void TheSameMapAgainIsRecognisedWithoutDownloadingIt()
        {
            var map = DownloadWorld.RhythmTyper();
            world.Add(map);
            world.Finish();
            world.Service.Downloads.ClearFinished();
            int fetched = world.Server.FileRequests.Count;

            world.Add(map);

            Assert.That(world.Finish(), Is.EqualTo(Done(DownloadOutcome.AlreadyPresent)));
            Assert.That(world.Server.FileRequests, Has.Count.EqualTo(fetched));
        }

        [Test]
        public void AMapThePlayerGotElsewhereIsRecognisedByItsCharts()
        {
            var map = DownloadWorld.RhythmTyper();
            world.Add(map);
            world.Finish();
            File.Move(InstalledFile(), Path.Combine(world.Charts, "own.rtm"));
            File.Delete(Path.Combine(world.Root, MapDownloadService.InstalledFileName));
            world.Library = world.ReadLibrary();
            foreach (var difficulty in world.Library.Single().Difficulties) difficulty.ChartHash = map.ChartHashes[0];
            world.Restart();
            var listed = world.Listed(map);

            // The charts of the library are indexed on a worker.
            world.Until(() => world.Service.Presence(listed) == MapPresence.Present, "the map to be known as the player's");
            world.Add(map);
            Assert.That(world.Finish(), Is.EqualTo(Done(DownloadOutcome.AlreadyPresent)));
        }

        [Test]
        public void ThePlayersOwnCopyOfAMapIsNeverWrittenOver()
        {
            world.Add(DownloadWorld.RhythmTyper(noteAt: 2000));
            world.Finish();
            string own = Path.Combine(world.Charts, "own.rtm");
            File.Move(InstalledFile(), own);
            File.Delete(Path.Combine(world.Root, MapDownloadService.InstalledFileName));
            byte[] before = File.ReadAllBytes(own);
            world.Library = world.ReadLibrary();
            // The identity the game works out for the chart in the background.
            world.Library.Single().Difficulties.Single().ChartHash = DownloadWorld.RhythmTyper(noteAt: 2000).ChartHashes[0];
            world.Restart();

            world.Add(DownloadWorld.RhythmTyper());

            Assert.That(world.Finish(), Is.EqualTo(Done(DownloadOutcome.KeptPlayerCopy)));
            Assert.That(Directory.GetFiles(world.Charts), Is.EqualTo(new[] { own }));
            Assert.That(File.ReadAllBytes(own), Is.EqualTo(before));
        }

        // A set without an id is known by the name of its file.
        [TestCase("their-set", "their-set", "own.rtm")]
        [TestCase("", "", "other/Invented Artist - Invented Song [4821].rtm")]
        public void AnUpdateUnderTheKeyOfAMapThePlayerHasIsNotInstalled(string nextId, string ownId, string ownFile)
        {
            world.Add(DownloadWorld.RhythmTyper());
            world.Finish();
            world.Service.Downloads.ClearFinished();
            string ours = InstalledFile();
            byte[] before = File.ReadAllBytes(ours);
            string own = Path.GetFullPath(Path.Combine(ownFile.Contains('/') ? world.Root : world.Charts, ownFile));
            DownloadWorld.WriteArchive(own, DownloadWorld.RhythmTyper(mapsetId: ownId, noteAt: 3000));
            File.WriteAllText(Path.Combine(world.Root, "library.json"), "{ \"chartFolders\": [ \"other\" ] }");
            world.Library = world.ReadLibrary();
            world.Library.Single(s => s.ArchivePath == own).Difficulties.Single().ChartHash = new string('e', 64);

            world.Add(DownloadWorld.RhythmTyper(version: 2, mapsetId: nextId, noteAt: 2000));

            Assert.That(world.Finish(), Is.EqualTo(Done(DownloadOutcome.KeptPlayerCopy)));
            Assert.That(File.ReadAllBytes(ours), Is.EqualTo(before));
            Assert.That(File.Exists(own), Is.True);
        }

        [Test]
        public void ADownloadedMapThePlayerChangedIsKeptWhenANewVersionComes()
        {
            world.Add(DownloadWorld.RhythmTyper());
            world.Finish();
            using (var zip = ZipFile.Open(InstalledFile(), ZipArchiveMode.Update)) zip.CreateEntry("mine.txt");
            byte[] changed = File.ReadAllBytes(InstalledFile());
            world.Service.Downloads.ClearFinished();
            int fetched = world.Server.FileRequests.Count;

            world.Add(DownloadWorld.RhythmTyper(version: 2, noteAt: 2000));

            Assert.That(world.Finish(), Is.EqualTo(Done(DownloadOutcome.KeptPlayerCopy)));
            Assert.That(File.ReadAllBytes(InstalledFile()), Is.EqualTo(changed));
            Assert.That(world.Server.FileRequests, Has.Count.EqualTo(fetched));
        }

        [Test]
        public void ANewVersionReplacesTheUnchangedDownloadEvenUnderANewTitle([Values] bool renamed)
        {
            world.Add(DownloadWorld.RhythmTyper());
            world.Finish();
            world.Service.Downloads.ClearFinished();
            var next = DownloadWorld.RhythmTyper(version: 2, noteAt: 2000);
            if (renamed) next.Title = "Invented Song, again";
            var listed = world.Listed(next);
            world.Step();
            Assert.That(world.Service.Presence(listed), Is.EqualTo(MapPresence.Outdated));
            // The library holds the earlier version, as it does for a player who has played it.
            world.Library = world.ReadLibrary();
            world.Step();

            world.Add(next);

            Assert.That(world.Finish(), Is.EqualTo(Done(DownloadOutcome.Installed)));
            Assert.That(Path.GetFileName(InstalledFile()), Does.StartWith("Invented Artist - " + next.Title));
            Assert.That(world.ReadLibrary().Single().Difficulties, Has.Count.EqualTo(1));
            Assert.That(world.Service.Presence(listed), Is.EqualTo(MapPresence.Present));
        }

        [Test]
        public void AnUpdateThatLandedBeforeTheGameEndedIsTakenAsInstalled([Values] bool renamed)
        {
            world.Add(DownloadWorld.RhythmTyper());
            world.Finish();
            world.Service.Downloads.ClearFinished();
            var next = DownloadWorld.RhythmTyper(version: 2, noteAt: 2000);
            if (renamed) next.Title = "Invented Song, again";
            string crash = world.Root + "-crash";
            bool taken = false;
            // The list is written once the new version has landed: the data folder of that moment has the earlier record.
            world.Disk.Accessing = path =>
            {
                if (taken || Path.GetFileName(path) != MapDownloadService.InstalledFileName) return;
                taken = true;
                world.Snapshot(crash);
            };
            world.Add(next);
            world.Finish();
            world.Disk.Accessing = null;

            world.Restore(crash);
            var listed = world.Listed(next);

            Assert.That(world.Finish(), Is.EqualTo(Done(DownloadOutcome.Installed)));
            Assert.That(Path.GetFileName(InstalledFile()), Does.StartWith("Invented Artist - " + next.Title));
            Assert.That(world.Service.Presence(listed), Is.EqualTo(MapPresence.Present));
        }

        [Test]
        public void EndingTheGameKeepsAHalfDoneDownloadAndTheNextStartGoesOnWithIt()
        {
            world.Server.Hold = (5_000, new TaskCompletionSource().Task);
            var map = DownloadWorld.RhythmTyper();
            world.Add(map);
            world.Until(() => world.Service.Downloads.Items[0].ReceivedBytes > 5_000, "bytes to be written");

            world.Service.Dispose();

            Assert.That(Directory.GetFiles(world.Staging, "*.part", SearchOption.AllDirectories), Is.Not.Empty);
            Assert.That(world.ReadLibrary(), Is.Empty, "a half-done download is never a map");

            world.Server.Hold = null;
            world.Restart();
            Assert.That(world.Finish(), Is.EqualTo(Done(DownloadOutcome.Installed)));
            Assert.That(world.Server.FileRequests.Count(r => r.From == 5_000), Is.EqualTo(1));
        }

        [Test]
        public void APausedAndAFailedDownloadStaySoAfterARestart()
        {
            world.Server.Intercept = request => request.RequestUri!.AbsolutePath.StartsWith("/api/v1/maps/2/", StringComparison.Ordinal)
                ? throw new HttpRequestException("refused")
                : null;
            world.Server.Hold = (0, new TaskCompletionSource().Task);
            world.Add(DownloadWorld.RhythmTyper(1, mapsetId: "set1"));
            world.Service.Downloads.Pause(1);
            world.Add(DownloadWorld.RhythmTyper(2, mapsetId: "set2"));
            world.Finish(2);

            world.Restart();
            world.Until(() => world.Service.Downloads.Items.Count == 2, "both downloads to be taken up");

            Assert.That(world.Service.Downloads.Items.Select(i => (i.Number, i.State)), Is.EqualTo(new (long, DownloadState)[]
            {
                (1, new DownloadState.Paused()), (2, Failed(DownloadFailure.Connection))
            }));
        }

        [Test]
        public void WhatIsNoDownloadIsClearedAwayAtTheNextStart()
        {
            string leftover = Path.Combine(world.Staging, "99", "files");
            Directory.CreateDirectory(leftover);
            File.WriteAllText(Path.Combine(leftover, "abc.part"), "half");
            Directory.CreateDirectory(Path.Combine(world.Staging, "not a number"));
            File.WriteAllText(Path.Combine(world.Staging, "stray"), "stray");

            world.Until(() => Directory.GetFileSystemEntries(world.Staging).Length == 0, "the leftovers to be cleared away");
        }

        [Test]
        public void ALinkInTheDownloadFolderIsRemovedAndNotFollowed()
        {
            if (OperatingSystem.IsWindows()) Assert.Ignore("Windows makes links only for some accounts.");
            string elsewhere = Path.Combine(world.Root, "elsewhere");
            Directory.CreateDirectory(elsewhere);
            File.WriteAllText(Path.Combine(elsewhere, "keep"), "keep");
            Directory.CreateDirectory(world.Staging);
            Directory.CreateSymbolicLink(Path.Combine(world.Staging, "4821"), elsewhere);

            world.Add(DownloadWorld.RhythmTyper());

            Assert.That(world.Finish(), Is.EqualTo(Done(DownloadOutcome.Installed)));
            Assert.That(Directory.GetFiles(elsewhere).Select(Path.GetFileName), Is.EqualTo(new[] { "keep" }));
        }

        [Test]
        public void NothingIsImportedWhileAPlayIsOn()
        {
            var listed = world.Listed(DownloadWorld.RhythmTyper());
            world.Step(playing: true);
            world.Service.Downloads.Add(listed);
            HangGuard.Until(() => world.State() is DownloadState.Installing, "the files to be here");

            world.Step(playing: true);
            Assert.That(Directory.GetFiles(world.Charts), Is.Empty);

            world.Step();
            Assert.That(world.Finish(), Is.EqualTo(Done(DownloadOutcome.Installed)));
        }

        [Test]
        public void APlayThatStartsWhileMapsWaitForTheirTurnHoldsThemAll()
        {
            using var turn = new ManualResetEventSlim();
            using var packing = new ManualResetEventSlim();
            int first = 0;
            world.Disk.Asked = folder =>
            {
                // The room for the first archive is asked for in the chart folder, with its turn taken.
                if (folder != world.Charts || Interlocked.Exchange(ref first, 1) != 0) return;
                packing.Set();
                turn.Wait();
            };
            for (int number = 1; number <= 3; number++)
                world.Add(DownloadWorld.RhythmTyper(number, mapsetId: "set" + number));
            HangGuard.Wait(packing, "the first map to be put together");
            HangGuard.Until(() => world.Service.Downloads.AwaitingTurn == 2, "the others to wait for their turn");

            world.Step(playing: true);
            turn.Set();
            HangGuard.Until(() => world.Service.Downloads.AwaitingPlayEnd == 3, "all three to wait for the play to end");

            Assert.That(Directory.GetFiles(world.Charts), Is.Empty);
            Assert.That(Directory.GetFiles(world.Staging, "*.rtm*", SearchOption.AllDirectories), Is.Empty, "none was put together");
            for (int number = 1; number <= 3; number++)
                Assert.That(world.Finish(number), Is.EqualTo(Done(DownloadOutcome.Installed)));
        }

        [Test]
        public void NothingTheGameCallsWaitsForTheDisk([Values] bool beforeTheLeftoversAreRead)
        {
            // Not disposed: the disk worker can still be waiting on it when the test ends.
            var stuck = new ManualResetEventSlim();
            var map = DownloadWorld.RhythmTyper();
            var other = DownloadWorld.RhythmTyper(2, mapsetId: "set2");
            var listed = world.Listed(map);
            var second = world.Listed(other);
            var release = new TaskCompletionSource();
            world.Server.Hold = (5_000, release.Task);
            if (!beforeTheLeftoversAreRead)
            {
                world.Add(map);
                world.Until(() => world.Service.Downloads.Items[0].ReceivedBytes > 5_000, "bytes of the first map");
            }
            world.Disk.Accessing = _ => stuck.Wait();
            try
            {
                var calls = Task.Run(() =>
                {
                    var downloads = world.Service.Downloads;
                    world.Step();
                    downloads.Add(listed);
                    downloads.Add(second);
                    world.Step(playing: true);
                    downloads.Pause(4821);
                    downloads.Resume(4821);
                    downloads.Retry(2);
                    downloads.Cancel(2);
                    downloads.Add(second);
                    downloads.PauseAll();
                    downloads.ResumeAll();
                    downloads.RetryAll();
                    _ = downloads.Items.Count;
                    downloads.CancelAll();
                    downloads.ClearFinished();
                    world.Step();
                    _ = world.Service.Presence(listed);
                    _ = world.Service.SetOf(listed);
                    _ = world.Service.FileOf(4821);
                    _ = world.Service.FreeBytes;
                });
                HangGuard.Wait("every call to return while the disk does not answer", calls);
            }
            finally
            {
                stuck.Set();
                release.SetResult();
            }
        }

        [Test]
        public void NewMapsAreReportedOnceForTheLibraryToBeRead()
        {
            world.Add(DownloadWorld.RhythmTyper());
            world.Finish();
            world.Step();

            Assert.That((world.Service.TakeNewMaps(), world.Service.TakeNewMaps()), Is.EqualTo((true, false)));
        }

        [TestCase("{ \"Format\": 1, \"Maps\": [")]
        [TestCase("{ \"Format\": 2, \"Maps\": [] }")]
        [TestCase("[]")]
        public void AListOfDownloadsThatCannotBeUsedIsKeptAside(string text)
        {
            string list = Path.Combine(world.Root, MapDownloadService.InstalledFileName);
            File.WriteAllText(list, text);

            world.Add(DownloadWorld.RhythmTyper());

            Assert.That(world.Finish(), Is.EqualTo(Done(DownloadOutcome.Installed)));
            Assert.That(File.ReadAllText(list + ".bad"), Is.EqualTo(text));
            Assert.That(File.ReadAllText(list), Does.Contain("4821"));
        }

        [Test]
        public void AListOfDownloadsThatCannotBeReadIsNeverWrittenOver()
        {
            string list = Path.Combine(world.Root, MapDownloadService.InstalledFileName);
            File.WriteAllText(list, "whatever it holds");
            int reads = 0;
            world.Disk.Accessing = path =>
            {
                if (path == list && reads++ == 0) throw new IOException("the drive did not answer");
            };

            world.Add(DownloadWorld.RhythmTyper());

            Assert.That(world.Finish(), Is.EqualTo(Done(DownloadOutcome.Installed)));
            Assert.That(File.ReadAllText(list), Is.EqualTo("whatever it holds"));
        }

        [Test]
        public void ASecondWindowDownloadsNothingUntilTheFirstHasClosed()
        {
            world.Add(DownloadWorld.RhythmTyper());
            world.Finish();
            string list = Path.Combine(world.Root, MapDownloadService.InstalledFileName);
            string before = File.ReadAllText(list);
            using var second = world.Open();

            second.Downloads.Add(world.Listed(DownloadWorld.RhythmTyper(2, mapsetId: "set2")));

            HangGuard.Until(() =>
            {
                second.Update(world.Library, playing: false);
                return second.Downloads.Items.Any(i => i.State is DownloadState.Failed);
            }, "the second window to give the download up");
            Assert.That(second.Downloads.Items.Single().State, Is.EqualTo(Failed(DownloadFailure.UsedByAnotherWindow)));
            Assert.That(File.ReadAllText(list), Is.EqualTo(before));
            Assert.That(Directory.GetFiles(world.Charts), Has.Length.EqualTo(1));
            Assert.That(Directory.GetDirectories(world.Staging), Is.Empty);

            // What the first window installs after the second has read the list stays in it.
            world.Add(DownloadWorld.RhythmTyper(3, mapsetId: "set3"));
            world.Finish(3);
            world.Service.Dispose();
            second.Downloads.Retry(2);
            HangGuard.Until(() =>
            {
                second.Update(world.Library, playing: false);
                return second.Downloads.Items.Single().State is DownloadState.Done;
            }, "the second window to download the map");

            Assert.That(second.Downloads.Items.Single().State, Is.EqualTo(Done(DownloadOutcome.Installed)));
            Assert.That(JObject.Parse(File.ReadAllText(list))["Maps"]!.Select(m => (long)m["Map"]!), Is.EquivalentTo(new[] { 4821L, 2L, 3L }));
        }

        [Test]
        public void MovingDownloadsWritesNothingForAMapThatAnotherWindowHad()
        {
            world.At = DateTimeOffset.UtcNow;
            world.Server.Hold = (0, new TaskCompletionSource().Task);
            FakeMap Map(long number) => DownloadWorld.RhythmTyper(number, mapsetId: "set" + number);
            string record = Path.Combine(world.Staging, "4", DownloadStore.JobFileName);
            world.Add(Map(4));
            HangGuard.Until(() =>
            {
                world.Step();
                return File.Exists(record) && File.ReadAllText(record).Contains("meta.json", StringComparison.Ordinal);
            }, "the first window to know the files");
            using var second = world.Open();
            void AddPaused(long number)
            {
                second.Downloads.Add(world.Listed(Map(number)));
                second.Downloads.Pause(number);
            }
            AddPaused(1);
            AddPaused(2);
            second.Downloads.Add(world.Listed(Map(4)));
            HangGuard.Until(() =>
            {
                second.Update(world.Library, playing: false);
                return second.Downloads.Items.Any(i => i.State is DownloadState.Failed { Reason: DownloadFailure.UsedByAnotherWindow });
            }, "the second window to give the map up");
            AddPaused(3);
            world.Service.Dispose();
            string kept = File.ReadAllText(record);

            // On a clock that stands no number is left between them, so those behind are numbered anew, the failed one too.
            Assert.That(second.Downloads.Move(3, -1), Is.True);
            Assert.That(second.Downloads.Items.Select(i => i.Number), Is.EqualTo(new long[] { 1, 3, 2, 4 }));
            second.Dispose();

            Assert.That(File.Exists(Path.Combine(world.Staging, "3", DownloadStore.JobFileName)), Is.True, "the folder is free, and the move was written");
            Assert.That(File.ReadAllText(record), Is.EqualTo(kept));
        }

        [Test]
        public void CancellingDownloadsRemovesNothingForAMapThatAnotherWindowHad([Values] bool all)
        {
            world.Server.Hold = (5_000, new TaskCompletionSource().Task);
            FakeMap Map(long number) => DownloadWorld.RhythmTyper(number, mapsetId: "set" + number);
            string folder = Path.Combine(world.Staging, "4");
            string record = Path.Combine(folder, DownloadStore.JobFileName);
            world.Add(Map(4));
            world.Until(() => world.Service.Downloads.Items[0].ReceivedBytes > 5_000, "bytes of the first window's map");
            using var second = world.Open();
            second.Downloads.Add(world.Listed(Map(4)));
            HangGuard.Until(() =>
            {
                second.Update(world.Library, playing: false);
                return second.Downloads.Items.Any(i => i.State is DownloadState.Failed { Reason: DownloadFailure.UsedByAnotherWindow });
            }, "the second window to give the map up");
            world.Service.Dispose();
            string keptRecord = File.ReadAllText(record);
            string partFile = Directory.GetFiles(folder, "*.part", SearchOption.AllDirectories).Single();
            byte[] keptPart = File.ReadAllBytes(partFile);

            // Claim the lock with a download of this window's own so that cancellation actually deletes on disk.
            string ownFolder = Path.Combine(world.Staging, "3");
            string ownRecord = Path.Combine(ownFolder, DownloadStore.JobFileName);
            second.Downloads.Add(world.Listed(Map(3)));
            second.Downloads.Pause(3);
            HangGuard.Until(() => File.Exists(ownRecord), "the second window to claim the lock and save its own download");

            if (all) second.Downloads.CancelAll();
            else
            {
                second.Downloads.Cancel(4);
                second.Downloads.Cancel(3);
            }
            Assert.That(second.Downloads.Items, Is.Empty);
            second.Dispose();

            Assert.That(Directory.Exists(ownFolder), Is.False, "the folder is free, and the second window's own download went");
            Assert.That(File.ReadAllText(record), Is.EqualTo(keptRecord));
            Assert.That(File.ReadAllBytes(partFile), Is.EqualTo(keptPart));
        }

        [Test]
        public void CancellingWhileAnotherWindowRefusesTheLockLeavesItsFilesAlone()
        {
            world.Server.Hold = (5_000, new TaskCompletionSource().Task);
            FakeMap Map(long number) => DownloadWorld.RhythmTyper(number, mapsetId: "set" + number);
            string folder = Path.Combine(world.Staging, "4");
            string record = Path.Combine(folder, DownloadStore.JobFileName);
            world.Add(Map(4));
            world.Until(() => world.Service.Downloads.Items[0].ReceivedBytes > 5_000, "bytes of the first window's map");
            using var second = world.Open();
            // Let the second window finish reading its startup leftovers before counting lock attempts for map 4.
            second.Downloads.Add(world.Listed(Map(1)));
            HangGuard.Until(() =>
            {
                second.Update(world.Library, playing: false);
                return second.Downloads.Items.Any(i => i.State is DownloadState.Failed { Reason: DownloadFailure.UsedByAnotherWindow });
            }, "the second window to start");

            using var preparing = new ManualResetEventSlim();
            using var cancelled = new ManualResetEventSlim();
            int lockAttempts = 0;
            world.Disk.Accessing = path =>
            {
                if (!path.EndsWith(".lock", StringComparison.Ordinal)) return;
                // First attempt is Add's Save; second is RunAsync's Prepare while job.Run is active.
                if (Interlocked.Increment(ref lockAttempts) == 2)
                {
                    preparing.Set();
                    cancelled.Wait();
                }
            };
            try
            {
                second.Downloads.Add(world.Listed(Map(4)));
                HangGuard.Wait(preparing, "the second window's download to try the lock");
                second.Downloads.Cancel(4);
                cancelled.Set();
                second.Dispose();
            }
            finally
            {
                cancelled.Set();
                world.Disk.Accessing = null;
            }

            world.Service.Dispose();
            Assert.That(lockAttempts, Is.EqualTo(2), "cancelling during AnotherWindowException must not post a folder delete");
            Assert.That(File.Exists(record), Is.True);
            Assert.That(Directory.GetFiles(folder, "*.part", SearchOption.AllDirectories), Is.Not.Empty);
        }

        [Test]
        public void PausingWhileAnotherWindowRefusesTheLockLeavesItsFilesAloneAfterClose([Values] bool all)
        {
            world.At = DateTimeOffset.UtcNow;
            world.Server.Hold = (5_000, new TaskCompletionSource().Task);
            FakeMap Map(long number) => DownloadWorld.RhythmTyper(number, mapsetId: "set" + number);
            string folder = Path.Combine(world.Staging, "4");
            string record = Path.Combine(folder, DownloadStore.JobFileName);
            world.Add(Map(4));
            world.Until(() => world.Service.Downloads.Items[0].ReceivedBytes > 5_000, "bytes of the first window's map");
            using var second = world.Open();
            second.Downloads.Add(world.Listed(Map(1)));
            HangGuard.Until(() =>
            {
                second.Update(world.Library, playing: false);
                return second.Downloads.Items.Any(i => i.State is DownloadState.Failed { Reason: DownloadFailure.UsedByAnotherWindow });
            }, "the second window to start");

            using var preparing = new ManualResetEventSlim();
            using var paused = new ManualResetEventSlim();
            using var savingPaused = new ManualResetEventSlim();
            using var firstClosed = new ManualResetEventSlim();
            int lockAttempts = 0;
            world.Disk.Accessing = path =>
            {
                if (!path.EndsWith(".lock", StringComparison.Ordinal)) return;
                // 1: Add's Save; 2: RunAsync's Prepare; 3: Pause's queued Save running after the first window closes.
                int attempt = Interlocked.Increment(ref lockAttempts);
                if (attempt == 2)
                {
                    preparing.Set();
                    paused.Wait();
                }
                else if (attempt == 3)
                {
                    savingPaused.Set();
                    firstClosed.Wait();
                }
            };
            string keptRecord;
            string partFile;
            byte[] keptPart;
            try
            {
                second.Downloads.Add(world.Listed(Map(4)));
                HangGuard.Wait(preparing, "the second window's download to try the lock");
                second.Downloads.Pause(4);
                paused.Set();
                HangGuard.Wait(savingPaused, "the queued pause save to reach the disk worker");
                HangGuard.Until(() => second.Downloads.Running == 0, "the paused download to finish unwinding");
                Assert.That(second.Downloads.Items.Single(i => i.Number == 4).State, Is.InstanceOf<DownloadState.Paused>());
                world.Service.Dispose();
                keptRecord = File.ReadAllText(record);
                partFile = Directory.GetFiles(folder, "*.part", SearchOption.AllDirectories).Single();
                keptPart = File.ReadAllBytes(partFile);
                firstClosed.Set();
            }
            finally
            {
                paused.Set();
                firstClosed.Set();
                world.Disk.Accessing = null;
            }

            string ownFolder = Path.Combine(world.Staging, "3");
            string ownRecord = Path.Combine(ownFolder, DownloadStore.JobFileName);
            second.Downloads.Add(world.Listed(Map(3)));
            second.Downloads.Pause(3);
            HangGuard.Until(() => File.Exists(ownRecord), "the second window to claim the lock and drain prior saves");

            // On a fixed clock, moving 3 ahead of 4 renumbers 4 too; the foreign download must still not overwrite disk.
            Assert.That(second.Downloads.Move(3, -1), Is.True);
            if (all) second.Downloads.CancelAll();
            else
            {
                second.Downloads.Cancel(4);
                second.Downloads.Cancel(3);
            }
            second.Dispose();

            Assert.That(Directory.Exists(ownFolder), Is.False, "the folder is free, and the second window's own download went");
            Assert.That(File.ReadAllText(record), Is.EqualTo(keptRecord));
            Assert.That(File.ReadAllBytes(partFile), Is.EqualTo(keptPart));
        }

        [Test]
        public void PausedDownloadThatNeverPreparedLeavesAnotherWindowsFilesAlone([Values] bool all)
        {
            world.At = DateTimeOffset.UtcNow;
            world.Server.Hold = (5_000, new TaskCompletionSource().Task);
            FakeMap Map(long number) => DownloadWorld.RhythmTyper(number, mapsetId: "set" + number);
            string folder = Path.Combine(world.Staging, "4");
            string record = Path.Combine(folder, DownloadStore.JobFileName);
            world.Add(Map(4));
            world.Until(() => world.Service.Downloads.Items[0].ReceivedBytes > 5_000, "bytes of the first window's map");
            using var second = world.Open();
            // Queued and paused before Start() so Prepare never runs for map 4 in the second window.
            second.Downloads.Add(world.Listed(Map(4)));
            second.Downloads.Pause(4);
            second.Downloads.Add(world.Listed(Map(1)));
            HangGuard.Until(() =>
            {
                second.Update(world.Library, playing: false);
                return second.Downloads.Items.Any(i => i.State is DownloadState.Failed { Reason: DownloadFailure.UsedByAnotherWindow });
            }, "the second window to start while the first holds the lock");

            world.Service.Dispose();
            string keptRecord = File.ReadAllText(record);
            string partFile = Directory.GetFiles(folder, "*.part", SearchOption.AllDirectories).Single();
            byte[] keptPart = File.ReadAllBytes(partFile);

            string ownFolder = Path.Combine(world.Staging, "3");
            string ownRecord = Path.Combine(ownFolder, DownloadStore.JobFileName);
            second.Downloads.Add(world.Listed(Map(3)));
            second.Downloads.Pause(3);
            HangGuard.Until(() => File.Exists(ownRecord), "the second window to claim the lock and save its own download");

            Assert.That(second.Downloads.Move(3, -1), Is.True);
            if (all) second.Downloads.CancelAll();
            else
            {
                second.Downloads.Cancel(4);
                second.Downloads.Cancel(3);
            }
            second.Dispose();

            Assert.That(Directory.Exists(ownFolder), Is.False, "the folder is free, and the second window's own download went");
            Assert.That(File.ReadAllText(record), Is.EqualTo(keptRecord));
            Assert.That(File.ReadAllBytes(partFile), Is.EqualTo(keptPart));
        }

        [Test]
        public void CancellingAndReaddingWhileRetiringLeavesAnotherWindowsFilesAlone()
        {
            world.Server.Hold = (5_000, new TaskCompletionSource().Task);
            FakeMap Map(long number) => DownloadWorld.RhythmTyper(number, mapsetId: "set" + number);
            string folder = Path.Combine(world.Staging, "4");
            string record = Path.Combine(folder, DownloadStore.JobFileName);
            world.Add(Map(4));
            world.Until(() => world.Service.Downloads.Items[0].ReceivedBytes > 5_000, "bytes of the first window's map");
            using var second = world.Open();
            second.Downloads.Add(world.Listed(Map(1)));
            HangGuard.Until(() =>
            {
                second.Update(world.Library, playing: false);
                return second.Downloads.Items.Any(i => i.State is DownloadState.Failed { Reason: DownloadFailure.UsedByAnotherWindow });
            }, "the second window to start");

            using var preparing = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            int lockAttempts = 0;
            world.Disk.Accessing = path =>
            {
                if (!path.EndsWith(".lock", StringComparison.Ordinal)) return;
                if (Interlocked.Increment(ref lockAttempts) == 2)
                {
                    preparing.Set();
                    release.Wait();
                }
            };
            try
            {
                second.Downloads.Add(world.Listed(Map(4)));
                HangGuard.Wait(preparing, "the first attempt for map 4 to try the lock");
                second.Downloads.Cancel(4);
                // Re-add and pause map 4 while the cancelled job is still retiring.
                second.Downloads.Add(world.Listed(Map(4)));
                second.Downloads.Pause(4);
                release.Set();
                HangGuard.Until(() => second.Downloads.Running == 0, "the retiring job to finish");
            }
            finally
            {
                release.Set();
                world.Disk.Accessing = null;
            }

            world.Service.Dispose();
            string keptRecord = File.ReadAllText(record);
            string partFile = Directory.GetFiles(folder, "*.part", SearchOption.AllDirectories).Single();
            byte[] keptPart = File.ReadAllBytes(partFile);

            string ownFolder = Path.Combine(world.Staging, "3");
            string ownRecord = Path.Combine(ownFolder, DownloadStore.JobFileName);
            second.Downloads.Add(world.Listed(Map(3)));
            second.Downloads.Pause(3);
            HangGuard.Until(() => File.Exists(ownRecord), "the second window to claim the lock and save its own download");

            second.Downloads.CancelAll();
            second.Dispose();

            Assert.That(Directory.Exists(ownFolder), Is.False, "the folder is free, and the second window's own download went");
            Assert.That(File.ReadAllText(record), Is.EqualTo(keptRecord));
            Assert.That(File.ReadAllBytes(partFile), Is.EqualTo(keptPart));
        }

        [Test]
        public void MatchingLocalHashesDoNotDeleteAnotherWindowsStagingFolder()
        {
            world.Server.Hold = (5_000, new TaskCompletionSource().Task);
            var map = DownloadWorld.RhythmTyper(4, mapsetId: "set4");
            string folder = Path.Combine(world.Staging, "4");
            string record = Path.Combine(folder, DownloadStore.JobFileName);
            world.Add(map);
            world.Until(() => world.Service.Downloads.Items[0].ReceivedBytes > 5_000, "bytes of the first window's map");
            using var second = world.Open();
            second.Downloads.Add(world.Listed(DownloadWorld.RhythmTyper(1, mapsetId: "set1")));
            HangGuard.Until(() =>
            {
                second.Update(world.Library, playing: false);
                return second.Downloads.Items.Any(i => i.State is DownloadState.Failed { Reason: DownloadFailure.UsedByAnotherWindow });
            }, "the second window to start while the first holds the lock");

            string own = Path.Combine(world.Charts, "own.rtm");
            DownloadWorld.WriteArchive(own, map);
            var library = world.ReadLibrary();
            foreach (var difficulty in library.Single().Difficulties) difficulty.ChartHash = map.ChartHashes[0];

            world.Service.Dispose();
            string keptRecord = File.ReadAllText(record);
            string partFile = Directory.GetFiles(folder, "*.part", SearchOption.AllDirectories).Single();
            byte[] keptPart = File.ReadAllBytes(partFile);

            second.Update(library, playing: false);
            second.Downloads.Add(world.Listed(map));
            HangGuard.Until(() =>
            {
                second.Update(library, playing: false);
                return second.Downloads.Items.Single(i => i.Number == 4).State is DownloadState.Done;
            }, "the map to be recognised as already present");
            Assert.That(second.Downloads.Items.Single(i => i.Number == 4).State, Is.EqualTo(Done(DownloadOutcome.AlreadyPresent)));
            second.Dispose();

            Assert.That(File.ReadAllText(record), Is.EqualTo(keptRecord));
            Assert.That(File.ReadAllBytes(partFile), Is.EqualTo(keptPart));
        }

        [Test]
        public void ResumingAPausedForeignDownloadAfterTheFirstWindowClosesTakesItOver()
        {
            var hold = new TaskCompletionSource();
            world.Server.Hold = (5_000, hold.Task);
            FakeMap Map(long number) => DownloadWorld.RhythmTyper(number, mapsetId: "set" + number);
            string folder = Path.Combine(world.Staging, "4");
            world.Add(Map(4));
            world.Until(() => world.Service.Downloads.Items[0].ReceivedBytes > 5_000, "bytes of the first window's map");
            using var second = world.Open();
            second.Downloads.Add(world.Listed(Map(1)));
            HangGuard.Until(() =>
            {
                second.Update(world.Library, playing: false);
                return second.Downloads.Items.Any(i => i.State is DownloadState.Failed { Reason: DownloadFailure.UsedByAnotherWindow });
            }, "the second window to start");

            using var preparing = new ManualResetEventSlim();
            using var paused = new ManualResetEventSlim();
            int lockAttempts = 0;
            world.Disk.Accessing = path =>
            {
                if (!path.EndsWith(".lock", StringComparison.Ordinal)) return;
                if (Interlocked.Increment(ref lockAttempts) == 2)
                {
                    preparing.Set();
                    paused.Wait();
                }
            };
            try
            {
                second.Downloads.Add(world.Listed(Map(4)));
                HangGuard.Wait(preparing, "the second window's download to try the lock");
                second.Downloads.Pause(4);
                paused.Set();
                HangGuard.Until(() => second.Downloads.Running == 0, "the paused download to finish unwinding");
            }
            finally
            {
                paused.Set();
                world.Disk.Accessing = null;
            }

            world.Service.Dispose();
            world.Server.Hold = null;
            hold.SetResult();
            second.Downloads.Resume(4);
            HangGuard.Until(() =>
            {
                second.Update(world.Library, playing: false);
                return second.Downloads.Items.Single(i => i.Number == 4).State is DownloadState.Done;
            }, "the resumed download to finish");

            Assert.That(second.Downloads.Items.Single(i => i.Number == 4).State, Is.EqualTo(Done(DownloadOutcome.Installed)));
            second.Dispose();
            Assert.That(Directory.Exists(folder), Is.False, "once this window prepared and installed the map, staging is cleaned up");
        }

        [Test]
        public void ReaddingAMendableFailedDownloadThenCancellingDeletesItsFolder()
        {
            world.Server.Intercept = request => request.RequestUri!.AbsolutePath.StartsWith("/api/v1/maps/4/", StringComparison.Ordinal)
                ? throw new HttpRequestException("refused")
                : null;
            var map = DownloadWorld.RhythmTyper(4, mapsetId: "set4");
            string folder = Path.Combine(world.Staging, "4");
            world.Add(map);
            Assert.That(world.Finish(4), Is.EqualTo(Failed(DownloadFailure.Connection)));
            Assert.That(Directory.Exists(folder), Is.True, "the mendable failure kept its folder on disk");

            world.Service.Downloads.Add(world.Listed(map));
            world.Service.Downloads.Pause(4);
            world.Service.Downloads.Cancel(4);

            HangGuard.Until(() => !Directory.Exists(folder), "the re-added download's folder to be removed on cancel");
        }

        [Test]
        public void CancellingAndReaddingAnOwnedDownloadWhileRetiringCleansUpOnCancel()
        {
            var map = DownloadWorld.RhythmTyper(4, mapsetId: "set4");
            string folder = Path.Combine(world.Staging, "4");
            using var assembling = new ManualResetEventSlim();
            using var readded = new ManualResetEventSlim();
            int asked = 0;
            world.Disk.Asked = path =>
            {
                if (path != world.Charts || Interlocked.Exchange(ref asked, 1) != 0) return;
                assembling.Set();
                readded.Wait();
            };
            try
            {
                world.Add(map);
                HangGuard.Wait(assembling, "the download to reach assembly while holding ownership");
                world.Service.Downloads.Cancel(4);
                world.Service.Downloads.Add(world.Listed(map));
                world.Service.Downloads.Pause(4);
                readded.Set();
                HangGuard.Until(() => world.Service.Downloads.Running == 0, "the retiring download to finish");
            }
            finally
            {
                readded.Set();
                world.Disk.Asked = null;
            }

            world.Service.Downloads.Cancel(4);
            world.Service.Dispose();
            Assert.That(Directory.Exists(folder), Is.False, "ownership handed off to the replacement and cancel deleted the folder");
        }

        [Test]
        public void CancellingAndReaddingDuringImportDeletesFolderAfterAlreadyPresent()
        {
            var map = DownloadWorld.RhythmTyper(4, mapsetId: "set4");
            string folder = Path.Combine(world.Staging, "4");
            using var recording = new ManualResetEventSlim();
            using var readded = new ManualResetEventSlim();
            int hits = 0;
            world.Disk.Accessing = path =>
            {
                if (Path.GetFileName(path) != MapDownloadService.InstalledFileName || Interlocked.Increment(ref hits) != 2) return;
                // First access is LoadInstalled at startup; second is Record inside Import after the archive landed.
                recording.Set();
                readded.Wait();
            };
            try
            {
                world.Add(map);
                HangGuard.Wait(recording, "the download to record its installed map");
                world.Service.Downloads.Cancel(4);
                world.Service.Downloads.Add(world.Listed(map));
                readded.Set();
                Assert.That(world.Finish(4), Is.EqualTo(Done(DownloadOutcome.AlreadyPresent)));
            }
            finally
            {
                readded.Set();
                world.Disk.Accessing = null;
            }

            world.Service.Dispose();
            Assert.That(Directory.Exists(folder), Is.False, "the replacement inherited ownership and deleted the folder");
        }

        [Test]
        public void AddingAndPausingALeftoverBeforeStartThenCancellingDeletesItsFolder()
        {
            world.Server.Hold = (5_000, new TaskCompletionSource().Task);
            var map = DownloadWorld.RhythmTyper(4, mapsetId: "set4");
            string folder = Path.Combine(world.Staging, "4");
            string record = Path.Combine(folder, DownloadStore.JobFileName);
            world.Add(map);
            world.Until(() => world.Service.Downloads.Items[0].ReceivedBytes > 5_000, "bytes of the first run");
            world.Service.Dispose();
            Assert.That(File.Exists(record), Is.True);

            using var restarted = world.Open();
            restarted.Downloads.Add(world.Listed(map));
            restarted.Downloads.Pause(4);
            restarted.Update(world.Library, playing: false);
            HangGuard.Until(() => File.Exists(record) && File.ReadAllText(record).Contains("\"Paused\":true", StringComparison.Ordinal),
                "TakeUpLeftovers to hand ownership to the pre-start job and save its paused state");

            restarted.Downloads.Cancel(4);
            restarted.Dispose();
            Assert.That(Directory.Exists(folder), Is.False, "cancelling the pre-start replacement deleted the leftover folder");
        }

        [Test]
        public void AWindowThatGetsTheLockLateDoesNotTakeANewerDownloadBack()
        {
            world.Add(DownloadWorld.RhythmTyper(1, mapsetId: "set1"));
            world.Finish(1);
            using var second = world.Open();
            var earlier = DownloadWorld.RhythmTyper();
            second.Downloads.Add(world.Listed(earlier));
            HangGuard.Until(() =>
            {
                second.Update(world.Library, playing: false);
                return second.Downloads.Items.Any(i => i.State is DownloadState.Failed);
            }, "the second window to have read the list and given the download up");
            world.Add(DownloadWorld.RhythmTyper(version: 2, noteAt: 2000));
            world.Finish();
            string installed = Directory.GetFiles(world.Charts, "* [4821].rtm").Single();
            byte[] newer = File.ReadAllBytes(installed);
            world.Service.Dispose();
            world.Server.Maps[earlier.Number] = earlier;
            int fetched = world.Server.FileRequests.Count;
            // The list is read slowly, so that whatever does not wait for it goes first.
            world.Disk.Accessing = path =>
            {
                if (Path.GetFileName(path) == MapDownloadService.InstalledFileName) Thread.Sleep(200);
            };

            second.Downloads.Retry(4821);

            HangGuard.Until(() =>
            {
                second.Update(world.Library, playing: false);
                return second.Downloads.Items.Single().State is DownloadState.Done;
            }, "the second window to settle the map");
            Assert.That(second.Downloads.Items.Single().State, Is.EqualTo(Done(DownloadOutcome.AlreadyPresent)));
            Assert.That(File.ReadAllBytes(installed), Is.EqualTo(newer));
            Assert.That(world.Server.FileRequests, Has.Count.EqualTo(fetched));
        }

        [Test]
        public void ADataFolderThatTakesNoFileIsNotAnotherWindow()
        {
            // A folder where the lock file should be: it may not be opened, as in a data folder that may not be written.
            Directory.CreateDirectory(Path.Combine(world.Root, Path.ChangeExtension(MapDownloadService.InstalledFileName, ".lock")));

            world.Add(DownloadWorld.RhythmTyper());

            Assert.That(world.Finish(), Is.EqualTo(Failed(DownloadFailure.Unwritable)));
        }

        [Test]
        public void NothingIsFetchedBeforeTheLibraryHasBeenRead()
        {
            var listed = world.Listed(DownloadWorld.RhythmTyper());
            int asked = world.Server.Requests.Count;

            world.Service.Downloads.Add(listed);
            world.Service.Update(library: null, playing: false);

            Assert.That(world.State(), Is.InstanceOf<DownloadState.Queued>());
            Assert.That(world.Server.Requests, Has.Count.EqualTo(asked));
        }
    }
}
