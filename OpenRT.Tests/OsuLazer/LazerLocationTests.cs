using OpenRT.Library.OsuLazer;

namespace OpenRT.Tests.OsuLazer
{
    [TestFixture]
    public class LazerLocationTests
    {
        private DirectoryInfo home = null!;

        [SetUp]
        public void SetUp() => home = Directory.CreateTempSubdirectory("openrt-lazer-home-");

        [TearDown]
        public void TearDown() => home.Delete(recursive: true);

        private string Folder(params string[] parts) => Directory.CreateDirectory(Path.Combine([home.FullName, .. parts])).FullName;

        private string Library(params string[] parts)
        {
            string folder = Folder(parts);
            File.WriteAllText(Path.Combine(folder, "client.realm"), "");
            return folder;
        }

        private static void Point(string folder, string lines) => File.WriteAllText(Path.Combine(folder, "storage.ini"), lines);

        private LazerLocation Find(bool windows = false, string? known = null, string? data = null) =>
            LazerLocation.Find(name => name == (windows ? "APPDATA" : "XDG_DATA_HOME") ? data : null, windows, home.FullName, known);

        private static LazerLocation Found(string folder) => new(LazerPresence.Found, folder);

        private static LazerLocation Away(string? folder) => new(LazerPresence.Away, folder);

        // Windows lets only some accounts make links.
        private static void Link(Action make)
        {
            try
            {
                make();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Assert.Ignore("this account cannot make links: " + ex.Message);
            }
        }

        private static readonly LazerLocation None = new(LazerPresence.None, null);

        [Test]
        public void EachSystemHasItsPlace()
        {
            Assert.That(Find(), Is.EqualTo(None));
            Assert.That(Find(windows: true), Is.EqualTo(None));

            string flatpak = Library(".var", "app", "sh.ppy.osu", "data", "osu");
            Assert.That(Find(), Is.EqualTo(Found(flatpak)));
            Assert.That(Find(windows: true), Is.EqualTo(None));

            string linux = Library(".local", "share", "osu");
            Assert.That(Find(), Is.EqualTo(Found(linux)), "before the one of Flatpak");
            Assert.That(Find(data: "share"), Is.EqualTo(Found(linux)), "a relative folder is no folder");

            string moved = Library("data", "osu");
            Assert.That(Find(data: Path.GetDirectoryName(moved)), Is.EqualTo(Found(moved)));

            string windows = Library("AppData", "Roaming", "osu");
            Assert.That(Find(windows: true), Is.EqualTo(Found(windows)));
            Assert.That(Find(windows: true, data: Path.GetDirectoryName(moved)), Is.EqualTo(Found(moved)));
        }

        [Test]
        public void ALibraryThatWasMovedIsFoundWhereOsuSaysItIs()
        {
            string usual = Library(".local", "share", "osu");
            string moved = Library("other drive", "my osu = songs");

            Point(usual, $"# settings\nOther = 1\n\nFullPath = {moved}\r\n");

            Assert.That(Find(), Is.EqualTo(Found(moved)));
            Assert.That(LazerLocation.In(usual), Is.EqualTo(Found(moved)));
        }

        [TestCase("")]
        [TestCase("FullPath = \n")]
        [TestCase("fullpath = /example\nFullPath\n#FullPath = /example\n")]
        public void SettingsThatNameNoFolderLeaveTheLibraryWhereItIs(string settings)
        {
            string usual = Library(".local", "share", "osu");

            Point(usual, settings);

            Assert.That(Find(), Is.EqualTo(Found(usual)));
        }

        [Test]
        public void ALibraryOnADriveThatIsAwayIsNeverTheOneInTheUsualPlace()
        {
            string usual = Library(".local", "share", "osu");
            Library(".var", "app", "sh.ppy.osu", "data", "osu");
            string gone = Path.Combine(home.FullName, "unplugged", "osu");
            string empty = Folder("mount point");

            foreach (string pointed in new[] { gone, empty, "relative/osu" })
            {
                Point(usual, $"FullPath = {pointed}\n");

                Assert.That(Find(), Is.EqualTo(Away(pointed)));
                Assert.That(LazerLocation.In(usual), Is.EqualTo(Away(pointed)));
            }
        }

        [Test]
        public void SettingsThatCannotBeReadCountAsAway()
        {
            string usual = Library(".local", "share", "osu");
            Point(usual, new string('#', 70_000));

            Assert.That(Find(), Is.EqualTo(Away(null)));
            Assert.That(Find(known: "/example"), Is.EqualTo(Away("/example")));
            Assert.That(LazerLocation.In(usual), Is.EqualTo(Away(usual)));
        }

        [Test]
        public void ALibraryThatWasThereBeforeIsAway()
        {
            string chosen = Library("chosen");
            Assert.That(Find(known: chosen), Is.EqualTo(Found(chosen)), "osu! has nothing in its usual place");
            Assert.That(LazerLocation.In(chosen), Is.EqualTo(Found(chosen)));

            File.Delete(Path.Combine(chosen, "client.realm"));
            Assert.That(LazerLocation.In(chosen), Is.EqualTo(None), "a folder without a library");
            Assert.That(LazerLocation.In(chosen, known: true), Is.EqualTo(Away(chosen)));

            Directory.Delete(chosen);
            Assert.That(LazerLocation.In(chosen), Is.EqualTo(Away(chosen)));
            Assert.That(Find(known: chosen), Is.EqualTo(Away(chosen)));
        }

        [Test]
        public void AnotherLibraryNeverStandsInForTheKnownOne()
        {
            string usual = Library(".local", "share", "osu");
            string chosen = Library("chosen");
            Assert.That(Find(known: chosen), Is.EqualTo(Found(chosen)), "both are there");

            Directory.Delete(chosen, recursive: true);
            Assert.That(Find(known: chosen), Is.EqualTo(Away(chosen)));
            Assert.That(Find(), Is.EqualTo(Found(usual)));

            string moved = Library("moved");
            Point(usual, $"FullPath = {moved}\n");
            Assert.That(Find(known: chosen), Is.EqualTo(Found(moved)), "osu! says where it is now");
        }

        /// <summary>The usual folder, or only the database in it, is a link to a drive, beside an older library of the Flatpak.</summary>
        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void ALibraryBehindALinkToADriveThatIsAwayIsAway(bool onlyTheDatabase, bool another)
        {
            string drive = Library("drive", "osu");
            string usual = Path.Combine(Folder(".local", "share"), "osu");
            if (another) Library(".var", "app", "sh.ppy.osu", "data", "osu");
            Link(() =>
            {
                if (onlyTheDatabase) File.CreateSymbolicLink(Path.Combine(Folder(".local", "share", "osu"), "client.realm"), Path.Combine(drive, "client.realm"));
                else Directory.CreateSymbolicLink(usual, drive);
            });
            Assert.That(Find(), Is.EqualTo(Found(usual)));
            Assert.That(LazerLocation.In(usual), Is.EqualTo(Found(usual)));

            Directory.Delete(Path.GetDirectoryName(drive)!, recursive: true);

            foreach (string? known in new[] { null, usual }) Assert.That(Find(known: known), Is.EqualTo(Away(usual)));
            Assert.That(LazerLocation.In(usual), Is.EqualTo(Away(usual)));
            Assert.That(LazerLocation.In(usual + Path.DirectorySeparatorChar), Is.EqualTo(Away(usual)));
        }

        [Test]
        public void ADatabaseBehindARelativeLinkInALinkedFolderIsFound()
        {
            Library("drive", "database");
            string onDrive = Folder("drive", "osu"), usual = Path.Combine(Folder(".local", "share"), "osu");
            Link(() =>
            {
                File.CreateSymbolicLink(Path.Combine(onDrive, "client.realm"), Path.Combine("..", "database", "client.realm"));
                Directory.CreateSymbolicLink(usual, onDrive);
            });

            Assert.That(Find(), Is.EqualTo(Found(usual)));
            Assert.That(LazerLocation.In(usual), Is.EqualTo(Found(usual)));
        }

        [Test]
        public void AnEmptyFolderBehindARelativeLinkIsPassedOver()
        {
            string flatpak = Library(".var", "app", "sh.ppy.osu", "data", "osu"), data = Folder("drive", "data");
            Folder("drive", "osu");
            Folder(".local");
            Link(() =>
            {
                Directory.CreateSymbolicLink(Path.Combine(data, "osu"), Path.Combine("..", "osu"));
                Directory.CreateSymbolicLink(Path.Combine(home.FullName, ".local", "share"), data);
            });

            Assert.That(Find(), Is.EqualTo(Found(flatpak)));
        }

        [Test]
        public void ARelativeFolderIsAnsweredWithItsFullPath()
        {
            string chosen = Library("chosen");
            string relative = Path.GetRelativePath(Environment.CurrentDirectory, chosen);

            Assert.That(LazerLocation.In(relative), Is.EqualTo(Found(chosen)));
            Assert.That(Find(known: relative), Is.EqualTo(Found(chosen)));
            Assert.That(LazerLocation.In(relative + "-missing"), Is.EqualTo(Away(chosen + "-missing")));
        }

        [Test]
        public void AFileLiesWhereItsHashSays()
        {
            string hash = LazerTestLibrary.Sha("example");

            Assert.That(LazerLocation.FileOf("osu", hash), Is.EqualTo(Path.Combine("osu", "files", hash[..1], hash[..2], hash)));
            foreach (string wrong in new[] { "", "../../example", hash[1..], hash + "0", "/" + hash[1..], hash[..63] + "g", hash[..63] + "\u0661" })
                Assert.That(() => LazerLocation.FileOf("osu", wrong), Throws.ArgumentException, wrong);
        }
    }
}
