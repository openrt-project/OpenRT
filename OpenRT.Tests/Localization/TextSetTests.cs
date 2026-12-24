using System.Globalization;
using OpenRT.Localization;

namespace OpenRT.Tests.Localization
{
    /// <summary>How the game reads its words and what shows where they are missing or wrong.</summary>
    [TestFixture]
    public class TextSetTests
    {
        private readonly List<string> log = new();

        [SetUp]
        public void SetUp() => log.Clear();

        private static int Number(string key) => Array.FindIndex(TextCatalog.All, t => t.FullKey == key);

        private string Format(TextSet texts, string key, params TextValue[] values) => texts.Format(Number(key), values);

        private TextSet Read(TextFolder folder, string language = TextSet.English) => TextSet.Read(folder.Path, language, log.Add);

        [Test]
        public void ANumberChoosesItsFormAndIsWrittenWithSeparators()
        {
            using var folder = new TextFolder();
            folder.Write("en", "common",
                "common-song-count = { $songs ->\n    [0] none\n    [one] { $songs } single\n   *[other] { $songs } several\n}\n");
            var texts = Read(folder);

            Assert.Multiple(() =>
            {
                Assert.That(Format(texts, "common-song-count", new TextValue("songs", 0)), Is.EqualTo("none"));
                Assert.That(Format(texts, "common-song-count", new TextValue("songs", 1)), Is.EqualTo("1 single"));
                Assert.That(Format(texts, "common-song-count", new TextValue("songs", 2)), Is.EqualTo("2 several"));
                Assert.That(Format(texts, "common-song-count", new TextValue("songs", 1807)), Is.EqualTo("1,807 several"));
                Assert.That(log, Is.Empty);
            });
        }

        [Test, SetCulture("de-DE")]
        public void NumbersAreWrittenTheSameOnEveryComputer()
        {
            Assert.That(1204.ToString("N0", CultureInfo.CurrentCulture), Is.EqualTo("1.204"), "this computer writes numbers otherwise");
            using var folder = new TextFolder();
            folder.Write("en", "common", "common-song-count = { $songs } songs\n");
            var texts = Read(folder);

            Assert.Multiple(() =>
            {
                Assert.That(Format(texts, "common-song-count", new TextValue("songs", 1204)), Is.EqualTo("1,204 songs"));
                Assert.That(Format(texts, "common-combo-length", new TextValue("count", 1204)), Is.EqualTo("‹combo length: 1,204›"));
            });
        }

        [Test]
        public void WithoutItsFilesTheGameShowsTheWordsItWasBuiltWith()
        {
            using var folder = new TextFolder();
            var written = TextSet.Read(TextFilesTests.Folder, TextSet.English, log.Add);

            var texts = TextStore.ReadGame(folder.Path, log.Add);

            Assert.Multiple(() =>
            {
                // The source files may lack a text whose words are not written yet, so they are the measure, not a full set.
                Assert.That(texts.HasOpenTexts, Is.EqualTo(written.HasOpenTexts));
                for (int i = 0; i < TextCatalog.All.Length; i++)
                {
                    if (TextCatalog.All[i].Values.Length == 0)
                        Assert.That(texts.Fixed(i), Is.EqualTo(written.Fixed(i)), TextCatalog.All[i].FullKey);
                }
                Assert.That(texts.Fixed(Number("music-queue-heading")), Does.Not.StartWith("‹"));
                Assert.That(Format(texts, "common-song-count", new TextValue("songs", 3)),
                    Is.EqualTo(Format(written, "common-song-count", new TextValue("songs", 3))));
                Assert.That(log, Has.Some.Contains("ERR_TEXTS_FILE_MISSING").And.Contains("music"));
            });
        }

        [Test]
        public void ADamagedFileBesideTheProgramCostsNoWords()
        {
            using var folder = new TextFolder();
            folder.Write("en", "common", "common-song-title = Changed here\n");
            folder.Write("en", "messages", "messages-favourite-unsaved = Kept here\n");
            folder.Write("en", "music", "music-show-whole-library = {\n\u0000\u0001 not a text file");
            var written = TextSet.Read(TextFilesTests.Folder, TextSet.English, log.Add);

            var texts = TextStore.ReadGame(folder.Path, log.Add);

            Assert.Multiple(() =>
            {
                int music = Number("music-show-whole-library"), artist = Number("common-song-artist");
                Assert.That(texts.HasOpenTexts, Is.EqualTo(written.HasOpenTexts));
                Assert.That(texts.Fixed(music), Is.EqualTo(written.Fixed(music)));
                Assert.That(texts.Fixed(artist), Is.EqualTo(written.Fixed(artist)), "an entry gone from a file that reads");
                Assert.That(texts.Fixed(Number("common-song-title")), Is.EqualTo("Changed here"), "the words of a file still count");
                Assert.That(log, Has.Some.Contains("ERR_TEXTS_FILE_INVALID").And.Contains("music.ftl"));
            });
        }

        [Test]
        public void TwoTextsOfOneNameKeepTheirOwnKeys()
        {
            using var folder = new TextFolder();
            var texts = Read(folder);
            var skins = new TextEntry("skins", "skins-confirm-delete", null, "confirm delete", [], "");
            var rulesets = new TextEntry("rulesets", "rulesets-confirm-delete", null, "confirm delete", [], "");

            string first = texts.Open(skins, []), second = texts.Open(rulesets, []);

            Assert.That(first, Is.EqualTo(second));
            Assert.That(texts.TryFindOpen(first, out var one), Is.True);
            Assert.That(texts.TryFindOpen(second, out var other), Is.True);
            Assert.That(new[] { one, other }, Is.EqualTo(new[] { skins, rulesets }));
        }

        [Test]
        public void ManyValuesDoNotCostAFixedTextItsKey()
        {
            using var folder = new TextFolder();
            var texts = Read(folder);
            for (int i = 0; i < 2000; i++) Format(texts, "common-song-count", new TextValue("songs", i));

            Assert.That(texts.TryFindOpen(texts.Fixed(Number("music-queue-heading")), out var entry), Is.True);
            Assert.That(entry.FullKey, Is.EqualTo("music-queue-heading"));
        }

        // A checkout on Windows may hold the files with its own line endings.
        [TestCase("\n")]
        [TestCase("\r\n")]
        public void BothKindsOfLineEndingReadTheSame(string ending)
        {
            using var folder = new TextFolder();
            folder.Write("en", "common", string.Join(ending,
                "# A note", "common-song-title = Words", "common-song-artist =", "    Indented words", "common-song-count = { $songs ->",
                "    [one] { $songs } single", "   *[other] { $songs } several", "}, and more", ""));
            var texts = Read(folder);

            Assert.Multiple(() =>
            {
                Assert.That(texts.Fixed(Number("common-song-title")), Is.EqualTo("Words"));
                Assert.That(texts.Fixed(Number("common-song-artist")), Is.EqualTo("Indented words"));
                Assert.That(Format(texts, "common-song-count", new TextValue("songs", 2)), Is.EqualTo("2 several, and more"));
                Assert.That(log, Is.Empty);
            });
        }

        [Test]
        public void ALanguageShowsEnglishForWhatItLacks()
        {
            using var folder = new TextFolder();
            folder.Write("en", "common", "common-song-title = English title\ncommon-song-artist = English artist\n");
            folder.Write("de", "common", "common-song-title = German title\n");
            var texts = Read(folder, "de");

            Assert.Multiple(() =>
            {
                Assert.That(texts.Fixed(Number("common-song-title")), Is.EqualTo("German title"));
                Assert.That(texts.Fixed(Number("common-song-artist")), Is.EqualTo("English artist"));
            });
        }

        [Test]
        public void ATextWithoutWordsShowsItsNameAndValues()
        {
            using var folder = new TextFolder();
            folder.Write("en", "common", "common-song-title = Words\n");
            var texts = Read(folder);

            Assert.Multiple(() =>
            {
                Assert.That(texts.HasOpenTexts, Is.True);
                Assert.That(texts.Fixed(Number("music-remove-queued-songs")), Is.EqualTo("‹remove queued songs›"));
                Assert.That(Format(texts, "common-song-count", new TextValue("songs", 3)), Is.EqualTo("‹song count: 3›"));
                Assert.That(Format(texts, "common-chart-author", new TextValue("mapper", "Classic")), Is.EqualTo("‹chart author: Classic›"));
                Assert.That(Format(texts, "music-songs-total-hours", new TextValue("songs", 2), new TextValue("hours", 86)),
                    Is.EqualTo("‹songs total hours: 2, 86›"));
                Assert.That(log, Is.Empty, "an open text is no mistake");
            });
        }

        [TestCase("‹remove queued songs›")]
        [TestCase("‹remove que…")]
        [TestCase("3 · ‹remove queued songs›")]
        public void AnOpenTextIsKnownOnScreenEvenWhenItIsCutOrJoined(string shown)
        {
            using var folder = new TextFolder();
            folder.Write("en", "common", "common-song-title = Words\n");
            var texts = Read(folder);

            Assert.That(texts.TryFindOpen(shown, out var entry), Is.True);
            Assert.That(entry.FullKey, Is.EqualTo("music-remove-queued-songs"));
            Assert.That(texts.TryFindOpen("Words", out _), Is.False);
        }

        [Test]
        public void AMistakeInAFileCostsOnlyItsOwnEntry()
        {
            using var folder = new TextFolder();
            folder.Write("en", "common", "common-song-title = A\ncommon-song-artist = a } too many\ncommon-song-tempo = C\n");
            var texts = Read(folder);

            Assert.Multiple(() =>
            {
                Assert.That(texts.Fixed(Number("common-song-title")), Is.EqualTo("A"));
                Assert.That(texts.Fixed(Number("common-song-artist")), Is.EqualTo("‹song artist›"));
                Assert.That(texts.Fixed(Number("common-song-tempo")), Is.EqualTo("C"));
                Assert.That(log, Has.Some.StartsWith("[WARN] ERR_TEXTS_FILE_INVALID"));
            });
        }

        [Test]
        public void AValueTheCodeDoesNotPassShowsTheNextBestAndIsToldOnce()
        {
            using var folder = new TextFolder();
            folder.Write("en", "common", "common-speed-factor = { $speed } fast\n");
            folder.Write("de", "common", "common-speed-factor = { $pace } schnell\n");
            var texts = Read(folder, "de");

            Assert.Multiple(() =>
            {
                Assert.That(Format(texts, "common-speed-factor", new TextValue("speed", "1.5")), Is.EqualTo("1.5 fast"));
                Assert.That(Format(texts, "common-speed-factor", new TextValue("speed", "2.0")), Is.EqualTo("2.0 fast"));
                Assert.That(log.Count(line => line.Contains("ERR_TEXTS_ENTRY_INVALID", StringComparison.Ordinal)), Is.EqualTo(1));
            });
        }

        [Test]
        public void MissingOrUnreadableFilesNeverStopTheGame()
        {
            using var folder = new TextFolder();
            // No English folder, and a German file that is not text.
            Directory.CreateDirectory(Path.Combine(folder.Path, "de"));
            File.WriteAllBytes(Path.Combine(folder.Path, "de", "common.ftl"), [0xFF, 0xFE, 0x00, 0x01, 0x80]);
            var texts = Read(folder, "de");

            Assert.Multiple(() =>
            {
                Assert.That(texts.Fixed(Number("common-song-title")), Is.EqualTo("‹song title›"));
                Assert.That(log, Has.Some.Contains("ERR_TEXTS_FOLDER_UNREADABLE"));
                Assert.That(log, Has.Some.Contains("common.ftl"));
            });
        }

        [Test]
        public void ATextWithValuesIsBuiltAgainOnlyForANewValue()
        {
            string first = Texts.Common.SongCount(41);

            Assert.Multiple(() =>
            {
                Assert.That(Texts.Common.SongCount(41), Is.SameAs(first));
                Assert.That(Texts.Common.SongCount(42), Is.Not.EqualTo(first));
                Assert.That(Texts.Common.SongCount(41), Is.SameAs(first));
            });
        }

        [Test]
        public void TheCacheFollowsTheWordsInUse()
        {
            using var folder = new TextFolder();
            folder.Write("en", "common", "common-song-count = { $songs } first\n");
            using var other = new TextFolder();
            other.Write("en", "common", "common-song-count = { $songs } second\n");

            using (TextStore.Use(Read(folder)))
                Assert.That(Texts.Common.SongCount(7), Is.EqualTo("7 first"));
            using (TextStore.Use(Read(other)))
                Assert.That(Texts.Common.SongCount(7), Is.EqualTo("7 second"));
        }

        [Test]
        public void TextsAlreadyShownAllocateNothing()
        {
            const string Mapper = "Invented Mapper";
            int length = 0;
            void Frame()
            {
                length += Texts.Common.MusicScreen().Length;
                length += Texts.Music.QueueHeading().Length;
                length += Texts.Music.SongsTotalHours(1807, 81).Length;
                length += Texts.Common.ChartAuthor(Mapper).Length;
                length += Texts.Music.CurrentTempo("174").Length;
                // One text with several values in one frame, as a list draws it.
                length += Texts.Common.SongCount(1).Length + Texts.Common.SongCount(5).Length;
            }
            Frame();

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) Frame();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(allocated, Is.Zero);
            Assert.That(length, Is.Positive);
        }
    }
}
