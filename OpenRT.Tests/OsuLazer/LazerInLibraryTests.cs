using Microsoft.Data.Sqlite;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Library;
using OpenRT.Library.OsuLazer;
using OpenRT.Storage;
using OpenRT.Tests.Library;

namespace OpenRT.Tests.OsuLazer
{
    /// <summary>A data folder of the game and an invented osu!lazer library beside it, read as the game reads them.</summary>
    internal sealed class LazerGameFolder : IDisposable
    {
        private readonly List<IDisposable> open = [];

        public LazerTestLibrary Osu { get; } = new();

        public TestLibraryFolder Data { get; } = new();

        public OpenRtDatabase Database { get; private set; } = null!;

        public SongLibrary Songs { get; private set; } = null!;

        public LazerLibrary Lazer { get; private set; } = null!;

        /// <summary>How each reading of osu!'s database ended, since the last start.</summary>
        public List<LazerReading> Readings { get; } = [];

        /// <summary>The songs whose charts were read, since the last start.</summary>
        public List<string> Read { get; } = [];

        /// <summary>Starts the game anew: only what lies on the disk is known.</summary>
        public void Start(string? readBy = null, Func<System.Diagnostics.ProcessStartInfo>? program = null, ChartLibrary.SettingsDisk? disk = null)
        {
            Stop();
            Lazer = NewLazer(program, disk);
            Database = OpenRtDatabase.Open(Data.Root);
            Songs = readBy == null
                ? new SongLibrary(Data.Root, new LibraryStore(Database)) { OsuLazer = Lazer, Reading = Note }
                : new SongLibrary(Data.Root, new LibraryStore(Database)) { OsuLazer = Lazer, Reading = Note, ReadBy = readBy };
            open.AddRange([Database, Songs]);
        }

        public LazerLibrary NewLazer(Func<System.Diagnostics.ProcessStartInfo>? program = null, ChartLibrary.SettingsDisk? disk = null) =>
            new(Data.Root, new LazerReader(Osu.WorkFolder, program ?? LazerStandIn.TheGame, HangGuard.Limit), Find)
            {
                ReadDone = reading => { lock (Readings) Readings.Add(reading); },
                Disk = disk ?? ChartLibrary.SettingsDisk.Real
            };

        // Never this computer's own library.
        private LazerLocation Find(LazerChoice choice) => LazerLocation.In(choice.Folder ?? Osu.Folder, known: choice.Found != null);

        private void Note(string place)
        {
            lock (Read) Read.Add(place);
        }

        public void Stop()
        {
            for (int i = open.Count - 1; i >= 0; i--) open[i].Dispose();
            open.Clear();
            Readings.Clear();
            Read.Clear();
        }

        public void SwitchOn()
        {
            Lazer.Look();
            Lazer.Switch(true);
        }

        /// <summary>The titles in the library, in its order.</summary>
        public string Titles(bool onlyOsuLazer = false) => string.Join(' ', Songs.Load(onlyOsuLazer: onlyOsuLazer).Select(set => set.Meta.SongName));

        /// <summary>A set with one chart, whose files are there.</summary>
        public MadeSet Set(int number, string title, int firstNote = 1000, int? online = null) => Osu.Store(number,
            ("song.osu", LazerTestLibrary.Chart(title, "Hard", firstNote, online: online)), ("audio.wav", [1, 2, 3]), ("bg.png", [4, 5]));

        /// <summary>Takes osu!'s folder away and back, as a drive that is unplugged.</summary>
        public void Unplug() => Directory.Move(Osu.Folder, Osu.Folder + "-unplugged");

        public void PlugIn() => Directory.Move(Osu.Folder + "-unplugged", Osu.Folder);

        public void Dispose()
        {
            Stop();
            SqliteConnection.ClearAllPools();
            Data.Dispose();
            Osu.Dispose();
        }
    }

    /// <summary>The songs of osu!lazer as one source of the library, beside the song folders.</summary>
    [TestFixture]
    public class LazerInLibraryTests
    {
        private LazerGameFolder game = null!;

        [SetUp]
        public void SetUp()
        {
            game = new LazerGameFolder();
            game.Osu.Save(game.Set(1, "A"), game.Set(2, "B"));
            game.Start();
        }

        [TearDown]
        public void TearDown() => game.Dispose();

        [Test]
        public void TheSongsAreOffUntilThePlayerSwitchesThemOn()
        {
            Assert.That(game.Titles(), Is.Empty);
            Assert.That(game.Readings, Is.Empty, "osu!'s database is left alone");

            game.SwitchOn();
            Assert.That(game.Titles(), Is.EqualTo("A B"));
            Assert.That(game.Lazer.Status, Is.EqualTo(new LazerStatus(
                new LazerChoice(true, null, game.Osu.Folder), new LazerLocation(LazerPresence.Found, game.Osu.Folder), 2, null)));
            Assert.That(game.Songs.LastScanWhole, Is.True);
        }

        [Test]
        public void ASecondStartKnowsTheSongsAndReadsNoChart()
        {
            game.SwitchOn();
            var first = game.Songs.Load().Select(TestLibraryFolder.Describe).ToList();
            Assert.That(game.Read, Has.Count.EqualTo(2));

            game.Start();
            var second = game.Songs.Load();

            Assert.That(second.Select(TestLibraryFolder.Describe), Is.EqualTo(first));
            Assert.That(game.Read, Is.Empty);
            Assert.That(game.Readings.Single().Songs!.Changed, Is.Empty);
            Assert.That(RtmParser.ReadDetached(second[0].Difficulties[0])!.Notes, Has.Count.EqualTo(3));
        }

        [Test]
        public void AnotherBuildOfTheGameReadsTheChartsAgain()
        {
            game.SwitchOn();
            game.Titles();

            game.Start(readBy: "another build");

            Assert.That(game.Titles(), Is.EqualTo("A B"));
            Assert.That(game.Read, Has.Count.EqualTo(2));
            Assert.That(game.Readings.Single().Songs!.Changed, Is.Empty, "their files are known all the same");
        }

        [Test]
        public void ASetThatIsNewChangedOrDeletedInOsuFollows()
        {
            game.SwitchOn();
            var before = game.Songs.Load();

            game.Osu.Save(game.Set(2, "B again", firstNote: 1500), game.Set(3, "C"));
            game.Osu.Remove(1);
            game.Read.Clear();

            Assert.That(game.Titles(), Is.EqualTo("B again C"));
            Assert.That(game.Read, Is.EquivalentTo(new[] { 2, 3 }.Select(n => LazerSongFiles.PlaceOf(game.Osu.Folder, LazerTestLibrary.IdOf(n)))));
            game.Osu.Save(game.Set(1, "A"));
            game.Read.Clear();
            var after = game.Songs.Load();
            Assert.That(after.Select(set => set.Meta.SongName), Is.EqualTo(new[] { "A", "B again", "C" }));
            Assert.That(game.Read, Is.Empty, "a set that is back is remembered");
            Assert.That(after[0].Difficulties[0].ChartHash, Is.EqualTo(before[0].Difficulties[0].ChartHash));
        }

        [Test]
        public void ALibraryThatIsAwayHidesItsSongsUntilItIsBack()
        {
            game.Data.OsuFolder("folder-song", "Z");
            game.SwitchOn();
            Assert.That(game.Titles(), Is.EqualTo("A B Z"));

            game.Unplug();
            for (int start = 1; start <= 2; start++)
            {
                game.Start();
                Assert.That(game.Titles(), Is.EqualTo("Z"), $"start {start}");
                Assert.That(game.Lazer.Status.IsAway, Is.True, $"start {start}");
                Assert.That(game.Songs.LastScanWhole, Is.False, "the songs have not gone");
            }

            game.PlugIn();
            game.Start();
            Assert.That(game.Titles(), Is.EqualTo("A B Z"));
            Assert.That(game.Read, Is.Empty);
            Assert.That(game.Songs.LastScanWhole, Is.True);
        }

        [Test]
        public void SwitchedOffTheSongsAreHiddenAndNotForgotten()
        {
            game.SwitchOn();
            Assert.That(game.Titles(), Is.EqualTo("A B"));

            game.Lazer.Switch(false);
            Assert.That(game.Titles(), Is.Empty);
            Assert.That(game.Songs.LastScanWhole, Is.False, "or a like would move to a song of the same name");
            Assert.That(game.Data.Query<long>("SELECT COUNT(*) FROM charts"), Is.EqualTo(2));

            game.Read.Clear();
            game.Lazer.Switch(true);
            Assert.That(game.Titles(), Is.EqualTo("A B"));
            Assert.That(game.Read, Is.Empty);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ALibraryThatCannotBeReadKeepsTheSongsListedBefore(bool otherVersion)
        {
            game.SwitchOn();
            Assert.That(game.Titles(), Is.EqualTo("A B"));
            byte[] good = File.ReadAllBytes(game.Osu.Database);
            byte[] bad = [.. good];
            // The two bytes that say in which format the file is, or all of it after the header.
            if (otherVersion) bad[20] = bad[21] = 99;
            else Array.Fill(bad, (byte)0xEE, LiveDatabase.HeaderBytes, bad.Length - LiveDatabase.HeaderBytes);
            File.WriteAllBytes(game.Osu.Database, bad);

            for (int start = 1; start <= 2; start++)
            {
                game.Start();
                Assert.That(game.Titles(), Is.EqualTo("A B"), $"start {start}");
                Assert.That(game.Lazer.Status.Trouble, Is.EqualTo(otherVersion ? LazerOutcome.OtherLayout : LazerOutcome.Unreadable));
                Assert.That(game.Songs.LastScanWhole, Is.False);
                Assert.That(game.Data.Query<long>($"SELECT COUNT(*) FROM map_sets WHERE state = {(int)StoredSongState.Here}"), Is.EqualTo(2));
            }

            File.WriteAllBytes(game.Osu.Database, good);
            game.Osu.Save(game.Set(3, "C"));
            Assert.That(game.Titles(), Is.EqualTo("A B C"));
            Assert.That(game.Lazer.Status.Trouble, Is.Null);
        }

        [Test]
        public void ASongInOsuAndInASongFolderIsOneEntry()
        {
            game.Osu.Save(game.Set(1, "Both", online: 4711));
            string folder = Path.Combine(game.Data.External, "4711 Artist - Both");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, "song.osu"), LazerTestLibrary.Chart("Both", "Hard", online: 4711));
            File.WriteAllBytes(Path.Combine(folder, "audio.wav"), [1, 2, 3]);
            game.SwitchOn();

            Assert.That(game.Titles(), Is.EqualTo("B Both"));
            string hash = game.Songs.Load()[1].Difficulties[0].ChartHash;
            game.Lazer.Switch(false);
            var left = game.Songs.Load().Single();
            Assert.That(left.StoredFiles, Is.Null, "the copy in the folder takes its place");
            Assert.That(left.Difficulties[0].ChartHash, Is.EqualTo(hash), "so the scores are the same");
        }

        [Test]
        public void ASongThatCannotBeReadIsAskedOnceUntilOsuChangesIt()
        {
            // osu! lists a chart of osu!mania, and its file holds none.
            MadeSet broken = game.Osu.Store(3, ("song.osu", LazerTestLibrary.Chart("Broken", "Hard", mode: 0)));
            game.Osu.Save(broken with { Charts = [broken.Charts[0] with { Ruleset = "mania" }] });
            game.SwitchOn();
            Assert.That(game.Titles(), Is.EqualTo("A B"));

            game.Start();
            Assert.That(game.Titles(), Is.EqualTo("A B"));
            Assert.That(game.Read, Is.Empty);
            Assert.That(game.Readings.Single().Songs!.Changed, Is.Empty);

            game.Osu.Save(game.Set(3, "C"));
            Assert.That(game.Titles(), Is.EqualTo("A B C"));
        }

        // ---------------------------------------------------------------- a scan of osu!'s songs alone

        [Test]
        public void AScanOfOsuAloneTakesTheOtherSongsAsTheyWere()
        {
            string folder = game.Data.OsuFolder("folder-song", "Z");
            game.SwitchOn();
            var before = game.Songs.Load();

            // The song folder is not even looked at.
            Directory.Delete(folder, recursive: true);
            game.Osu.Save(game.Set(3, "C"));
            game.Osu.Remove(2);
            var after = game.Songs.Load(onlyOsuLazer: true);

            Assert.That(after.Select(set => set.Meta.SongName), Is.EqualTo(new[] { "A", "C", "Z" }));
            Assert.That(after[2], Is.SameAs(before[2]));
            Assert.That(after[0], Is.SameAs(before[0]));
            Assert.That(game.Titles(onlyOsuLazer: true), Is.EqualTo("A C Z"), "and so does the one after it");
            Assert.That(game.Titles(), Is.EqualTo("A C"));
        }

        [Test]
        public void AScanOfOsuAloneIsAWholeOneWhenThereWasNoneBefore()
        {
            game.Data.OsuFolder("folder-song", "Z");
            game.SwitchOn();

            Assert.That(game.Titles(onlyOsuLazer: true), Is.EqualTo("A B Z"));
        }

        [Test]
        public void TheSourceIsSwitchedWithAScanOfOsuAlone()
        {
            string folder = game.Data.OsuFolder("folder-song", "Z");
            Assert.That(game.Titles(), Is.EqualTo("Z"));
            Directory.Delete(folder, recursive: true);

            game.SwitchOn();
            Assert.That(game.Titles(onlyOsuLazer: true), Is.EqualTo("A B Z"));
            game.Lazer.Switch(false);
            Assert.That(game.Titles(onlyOsuLazer: true), Is.EqualTo("Z"));
            Assert.That(game.Data.Query<long>($"SELECT COUNT(*) FROM map_sets WHERE state = {(int)StoredSongState.Missing}"), Is.EqualTo(2));
        }

        // ---------------------------------------------------------------- a play meanwhile

        [Test]
        public void APlayEndsTheReadingAndTheScanReadsAgainAfterIt()
        {
            game.Lazer.Look();
            game.Lazer.Switch(true);
            bool hangs = true;
            game.Start(program: () => hangs ? LazerStandIn.That(LazerStandIn.Hangs) : LazerStandIn.TheGame());
            var scan = Task.Run(() => game.Titles());
            using var process = LazerStandIn.HangingBelow(game.Osu.WorkFolder);

            hangs = false;
            game.Songs.Pause();
            Assert.That(process.WaitForExit(HangGuard.Limit), Is.True, "nothing is read during a play");
            Assert.That(scan.IsCompleted, Is.False);

            game.Songs.Resume();
            HangGuard.Wait("the scan to end", scan);
            Assert.That(scan.Result, Is.EqualTo("A B"));
        }

        // ---------------------------------------------------------------- what is saved

        [Test]
        public void TheChoiceStandsInLibraryJsonBesideWhatWasThere()
        {
            string file = Path.Combine(game.Data.Root, ChartLibrary.SettingsFileName);
            File.WriteAllText(file, "{ \"externalFolders\": [ \"external\" ], \"later\": { \"a\": 1 } }");

            game.SwitchOn();

            var saved = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(file));
            Assert.That((int)saved["later"]!["a"]!, Is.EqualTo(1));
            Assert.That(ChartLibrary.ExternalFolders(game.Data.Root), Is.EqualTo(new[] { game.Data.External }));
            Assert.That(ChartLibrary.OsuLazer(game.Data.Root, null), Is.EqualTo(new LazerChoice(true, null, game.Osu.Folder)));
        }

        [TestCase("\"osuLazer\": 5")]
        [TestCase("\"osuLazer\": { \"on\": \"often\" }")]
        [TestCase("\"osuLazer\": { \"on\": true, \"folder\": [] }")]
        public void AChoiceThatCannotBeReadIsReportedAndCountsAsOff(string written)
        {
            File.WriteAllText(Path.Combine(game.Data.Root, ChartLibrary.SettingsFileName), "{ " + written + " }");
            bool unread = false;

            Assert.That(ChartLibrary.OsuLazer(game.Data.Root, () => unread = true).On, Is.False);
            Assert.That(unread, Is.True);
            game.Start();
            Assert.That(game.Titles(), Is.Empty);
            Assert.That(game.Songs.FoldersUnread, Is.True);
        }

        [Test]
        public void AChoiceThatCannotBeSavedChangesNothing()
        {
            game.Start(disk: new ChartLibrary.SettingsDisk(File.ReadAllText, (_, _, _) => throw new IOException("full")));
            game.Lazer.Look();

            Assert.That(() => game.Lazer.Switch(true), Throws.InstanceOf<IOException>());
            Assert.That(game.Lazer.Status.Choice.On, Is.False);
            Assert.That(() => game.Lazer.Choose(game.Osu.Folder), Throws.InstanceOf<IOException>());
            Assert.That(game.Titles(), Is.Empty);
        }

        [Test]
        public void AFolderThePlayerNamesIsUsedOnlyWhenALibraryIsThere()
        {
            Assert.That(game.Lazer.Choose(game.Data.Root), Is.False);
            Assert.That(game.Lazer.Status.Choice, Is.EqualTo(LazerChoice.None));

            Assert.That(game.Lazer.Choose(game.Osu.Folder), Is.True);
            Assert.That(game.Titles(), Is.EqualTo("A B"));
            Assert.That(game.Lazer.Status.Choice, Is.EqualTo(new LazerChoice(true, game.Osu.Folder, game.Osu.Folder)));
        }

        [Test]
        public void ALibraryThatOsuMovedIsFoundAtItsNewPlace()
        {
            game.SwitchOn();
            Assert.That(game.Titles(), Is.EqualTo("A B"));

            string moved = game.Osu.Folder + "-moved";
            Directory.Move(game.Osu.Folder, moved);
            Directory.CreateDirectory(game.Osu.Folder);
            File.WriteAllText(Path.Combine(game.Osu.Folder, "storage.ini"), $"FullPath = {moved}\n");

            Assert.That(game.Titles(), Is.EqualTo("A B"));
            Assert.That(game.Lazer.Status.Place!.Folder, Is.EqualTo(moved));
            Assert.That(ChartLibrary.OsuLazer(game.Data.Root, null).Found, Is.EqualTo(moved));
        }

        [Test]
        public void SwitchedOffWhileAwayThePlaceIsForgotten()
        {
            game.Lazer.Choose(game.Osu.Folder);
            game.Unplug();
            game.Lazer.Look();
            Assert.That(game.Lazer.Status.IsAway, Is.True);

            game.Lazer.Switch(false);

            Assert.That(ChartLibrary.OsuLazer(game.Data.Root, null), Is.EqualTo(LazerChoice.None));
        }

        [Test]
        public void ALibraryThatIsOffIsCountedOnceWhenTheNumberIsWanted()
        {
            game.Lazer.Look();
            game.Lazer.CountIfWanted(CancellationToken.None);
            Assert.That(game.Readings, Is.Empty, "nobody has asked");

            for (int i = 0; i < 3; i++)
            {
                game.Lazer.WantCount();
                game.Lazer.CountIfWanted(CancellationToken.None);
            }
            Assert.That(game.Lazer.Status.Songs, Is.EqualTo(2));
            Assert.That(game.Readings.Single().Songs!.Changed, Is.Empty);

            game.Osu.Save(game.Set(3, "C"));
            game.Lazer.WantCount();
            game.Lazer.CountIfWanted(CancellationToken.None);
            Assert.That(game.Lazer.Status.Songs, Is.EqualTo(3));
        }
    }
}
