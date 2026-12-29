using OpenRT.Library;
using OpenRT.Library.OsuLazer;
using Realms;

namespace OpenRT.Tests.OsuLazer
{
    [TestFixture]
    public class LiveDatabaseTests
    {
        private LazerTestLibrary library = null!;
        private string copy = null!;

        [SetUp]
        public void SetUp()
        {
            library = new LazerTestLibrary();
            Directory.CreateDirectory(library.WorkFolder);
            copy = Path.Combine(library.WorkFolder, "copy.realm");
        }

        [TearDown]
        public void TearDown() => library.Dispose();

        private static void Hide(Realm realm, bool hidden) =>
            realm.Write(() => realm.DynamicApi.All("Beatmap").First().DynamicApi.Set("Hidden", hidden));

        [Test]
        public void EverySaveChangesTheMarkAlsoWhenHeaderAndLengthComeBack()
        {
            library.Save(LazerTestLibrary.Example(1));
            using Realm realm = library.Open();
            var marks = new List<string> { LiveDatabase.Mark(library.Database).Text };

            for (int save = 0; save < 300; save++)
            {
                Hide(realm, save % 2 == 0);
                marks.Add(LiveDatabase.Mark(library.Database).Text);
            }

            Assert.That(marks, Is.Unique);
            Assert.That(marks.Select(mark => mark[..mark.LastIndexOf('-')]).Distinct().Count(), Is.LessThan(marks.Count),
                "header and length alone came back, or this test shows nothing");
        }

        [Test]
        public void TheMarkStaysWhileNothingIsSaved()
        {
            library.Save(LazerTestLibrary.Example(1));
            LazerMark mark = LiveDatabase.Mark(library.Database);

            Assert.That(LazerReader.HasChanged(library.Folder, mark), Is.False);
            library.Save(LazerTestLibrary.Example(2));
            Assert.That(LazerReader.HasChanged(library.Folder, mark), Is.True);
            Assert.That(LazerReader.HasChanged(library.WorkFolder, mark), Is.Null, "there is no library");
        }

        [Test]
        public void ASaveDuringTheCopyMakesItStartAgain()
        {
            library.Save(LazerTestLibrary.Example(1));
            using Realm realm = library.Open();
            int saves = 0, pauses = 0;

            LazerMark? mark = LiveDatabase.Copy(library.Database, copy, default, () => pauses++, _ =>
            {
                if (saves < 3) Hide(realm, saves++ % 2 == 0);
            });

            Assert.That(pauses, Is.EqualTo(3));
            Assert.That(mark, Is.EqualTo(LiveDatabase.Mark(library.Database)));
            // Realm still has the database open for writing, and Windows refuses a reader that does not allow that.
            using FileStream live = SongFiles.OpenShared(library.Database);
            var saved = new byte[live.Length];
            live.ReadExactly(saved);
            Assert.That(File.ReadAllBytes(copy), Is.EqualTo(saved));
        }

        [Test]
        public void ADatabaseThatIsSavedAllTheTimeIsLeftAfterTheLastTry()
        {
            library.Save(LazerTestLibrary.Example(1));
            using Realm realm = library.Open();
            int tries = 1;

            LazerMark? mark = LiveDatabase.Copy(library.Database, copy, default, () => tries++, _ => Hide(realm, tries % 2 == 0));

            Assert.That(mark, Is.Null);
            Assert.That(tries, Is.EqualTo(LiveDatabase.MaxTries));
        }

        [Test]
        public void ADatabaseThatIsReplacedMeanwhileIsWaitedFor()
        {
            library.Save(LazerTestLibrary.Example(1));
            string aside = library.Database + ".aside";
            File.Move(library.Database, aside);

            LazerMark? mark = LiveDatabase.Copy(library.Database, copy, default, () => File.Move(aside, library.Database));

            Assert.That(mark, Is.EqualTo(LiveDatabase.Mark(library.Database)));
            File.Delete(library.Database);
            Assert.That(() => LiveDatabase.Copy(library.Database, copy, default, () => { }), Throws.TypeOf<FileNotFoundException>());
        }

        [TestCase("missing/copy.realm", false)]
        [TestCase("/dev/full", false)]
        [TestCase("/dev/full", true)]
        public void ACopyThatCannotBeWrittenIsTriedOnce(string to, bool empty)
        {
            if (to == "/dev/full" && !OperatingSystem.IsLinux()) Assert.Ignore("only Linux has a drive that is always full");
            if (empty) File.WriteAllBytes(library.Database, []);
            else library.Save(LazerTestLibrary.Example(1));
            int tries = 1;

            Assert.That(() => LiveDatabase.Copy(library.Database, Path.Combine(library.WorkFolder, to), default, () => tries++), Throws.InstanceOf<IOException>());

            Assert.That(tries, Is.EqualTo(1));
        }

        [Test]
        public void ACopyOfADatabaseThatShrankHoldsNothingOfTheTryBefore()
        {
            library.Save(LazerTestLibrary.Example(1));
            byte[] small = File.ReadAllBytes(library.Database);
            library.Save([.. Enumerable.Range(2, 50).Select(number => LazerTestLibrary.Example(number))]);
            Assert.That(new FileInfo(library.Database).Length, Is.GreaterThan(small.Length));
            int tries = 1;

            LiveDatabase.Copy(library.Database, copy, default, () => tries++, _ =>
            {
                if (tries == 1) File.WriteAllBytes(library.Database, small);
            });

            Assert.That(tries, Is.EqualTo(2));
            Assert.That(File.ReadAllBytes(copy), Is.EqualTo(small));
        }

        /// <summary>osu! makes its file anew: the length is asked while it is empty, and the header read when it is not.</summary>
        [Test]
        public void AFileThatGrowsWhileItIsLookedAtHasAMark()
        {
            var bytes = new byte[64];
            bytes[0] = bytes[8] = 1;
            bytes[7] = bytes[15] = 0x80;
            File.WriteAllBytes(library.Database, bytes);
            using FileStream file = File.OpenRead(library.Database);

            for (int length = 0; length <= bytes.Length; length++)
                Assert.That(LiveDatabase.Mark(file.SafeFileHandle, length).Text, Does.StartWith($"{length}-").And.EndsWith("-"));
        }

        [Test]
        public void ATidiedDatabaseHasAMarkOfItsOwn()
        {
            library.Save([.. Enumerable.Range(1, 50).Select(number => LazerTestLibrary.Example(number))]);
            library.Remove([.. Enumerable.Range(2, 49)]);
            LazerMark before = LiveDatabase.Mark(library.Database);

            Assert.That(Realm.Compact(library.Configuration()), Is.True);
            LazerMark tidied = LiveDatabase.Mark(library.Database);
            library.Save(LazerTestLibrary.Example(1));

            Assert.That(new[] { before, tidied, LiveDatabase.Mark(library.Database) }, Is.Unique);
            Assert.That(tidied.Text, Does.Not.EndWith("-"), "the number of the last save is part of it");
        }

        [TestCase(0)]
        [TestCase(10)]
        [TestCase(24)]
        [TestCase(5_000)]
        public void AFileThatIsNoDatabaseHasAMarkToo(int length)
        {
            var noise = new byte[length];
            new Random(length).NextBytes(noise);
            File.WriteAllBytes(library.Database, noise);

            Assert.That(LiveDatabase.Copy(library.Database, copy, default), Is.EqualTo(LiveDatabase.Mark(library.Database)));
        }

        [Test]
        public void ACancelledCopyEnds()
        {
            library.Save(LazerTestLibrary.Example(1));
            using Realm realm = library.Open();
            using var cancel = new CancellationTokenSource();

            Assert.That(() => LiveDatabase.Copy(library.Database, copy, cancel.Token, cancel.Cancel, _ => Hide(realm, true)),
                Throws.InstanceOf<OperationCanceledException>());
        }

        [Test]
        public void ACopyThatIsCancelledBeforeItBeginsMakesNoFile()
        {
            library.Save(LazerTestLibrary.Example(1));

            Assert.That(() => LiveDatabase.Copy(library.Database, copy, new CancellationToken(canceled: true)), Throws.InstanceOf<OperationCanceledException>());

            Assert.That(File.Exists(copy), Is.False);
        }
    }
}
