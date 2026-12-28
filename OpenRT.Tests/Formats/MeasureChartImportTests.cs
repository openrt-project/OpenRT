using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Data.Sqlite;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Formats.Importers;
using OpenRT.Gameplay.Recording;
using OpenRT.Input;
using OpenRT.Storage;
using OpenRT.UI.Screens;

namespace OpenRT.Tests.Formats
{
    [TestFixture]
    public class MeasureChartImportTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-measure-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private static Encoding CodePage(int codePage) => CodePagesEncodingProvider.Instance.GetEncoding(codePage)!;

        private string Folder(string name)
        {
            string folder = Path.Combine(root, name);
            Directory.CreateDirectory(folder);
            return folder;
        }

        private static string Write(string folder, string name, string text, Encoding? encoding = null)
        {
            string path = Path.Combine(folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text, encoding ?? new UTF8Encoding(false));
            return path;
        }

        private static ChartImportResult Import(string path) =>
            Directory.Exists(path)
                ? new MeasureChartImporter().ImportDirectory(path)
                : new MeasureChartImporter().ImportFile(path);

        /// <summary><paramref name="count"/> taps spread over one measure of <paramref name="channel"/>.</summary>
        private static string Taps(string channel, int count, int measure = 0) =>
            $"#{measure:000}{channel}:{string.Concat(Enumerable.Repeat("01", count))}\n";

        [Test]
        public void TextIsReadInEveryEncodingAChartMayUse()
        {
            const string japaneseTitle = "星空の約束";
            const string japaneseArtist = "つきあかり楽団";
            const string koreanTitle = "푸른 하늘의 노래";
            const string koreanArtist = "달빛 악단";

            var cases = new (string Name, Encoding Encoding, string Title, string Artist)[]
            {
                ("utf8", new UTF8Encoding(false), japaneseTitle, koreanArtist),
                ("utf8-mark", new UTF8Encoding(true), koreanTitle, japaneseArtist),
                ("utf16", new UnicodeEncoding(bigEndian: false, byteOrderMark: true), japaneseTitle, japaneseArtist),
                ("utf16-big", new UnicodeEncoding(bigEndian: true, byteOrderMark: true), koreanTitle, koreanArtist),
                ("shift-jis", CodePage(932), japaneseTitle, japaneseArtist),
                ("shift-jis-half-width", CodePage(932), "ﾒﾛﾃﾞｨ 星", "ﾊﾞﾝﾄﾞ"),
                ("euc-kr", CodePage(949), koreanTitle, koreanArtist),
                // Every byte pair of these two is also valid Shift-JIS, as half-width katakana.
                ("euc-kr-that-shift-jis-accepts", CodePage(949), "한글 바다", "바다 악단")
            };

            Assert.Multiple(() =>
            {
                foreach (var (name, encoding, title, artist) in cases)
                {
                    string path = Write(Folder(name), "chart.bms", $"#TITLE {title}\n#ARTIST {artist}\n#GENRE {title}\n#00011:01\n", encoding);
                    var map = Import(path).Map;
                    Assert.That(map?.Title, Is.EqualTo(title), name);
                    Assert.That(map?.Artist, Is.EqualTo(artist), name);
                    Assert.That(map?.Tags, Is.EqualTo(new[] { title }), name);
                }
            });
        }

        [Test]
        public void AUtf8MarkOverShiftJisTextIsReadAsShiftJis()
        {
            string path = Path.Combine(root, "marked.bms");
            // The title is on the first line, where bytes of the mark left in the text would hide it.
            byte[] body = CodePage(932).GetBytes("#TITLE 星空の約束\n#ARTIST つきあかり楽団\n#00011:01\n");
            File.WriteAllBytes(path, Encoding.UTF8.GetPreamble().Concat(body).ToArray());

            var map = Import(path).Map!;

            Assert.That(map.Title, Is.EqualTo("星空の約束"));
            Assert.That(map.Artist, Is.EqualTo("つきあかり楽団"));
        }

        // Three syllables are all the Korean some charts have, and four half-width katakana are only two byte pairs.
        [TestCase(949, "너에게", TestName = "three korean syllables are korean")]
        [TestCase(932, "ｱｲｳｴ", TestName = "four half-width katakana stay japanese")]
        public void ATitleThatIsTheOnlyTextOfItsLanguageIsRead(int codePage, string title)
        {
            string path = Write(root, "short.bms", $"#TITLE {title}\n#00011:01\n", CodePage(codePage));

            Assert.That(Import(path).Map!.Title, Is.EqualTo(title));
        }

        [TestCase(false, TestName = "a damaged byte in utf-8")]
        [TestCase(true, TestName = "a damaged byte in marked utf-8")]
        public void ADamagedByteCostsOneCharacterAndNotTheWholeFile(bool marked)
        {
            string path = Path.Combine(root, "damaged.bms");
            byte[] bytes = (marked ? Encoding.UTF8.GetPreamble() : Array.Empty<byte>())
                .Concat(Encoding.UTF8.GetBytes("#TITLE 星空の約束\n#ARTIST つきあかり楽団\n#GENRE "))
                .Append((byte)0xE6)
                .Concat(Encoding.ASCII.GetBytes("\n#00011:01\n"))
                .ToArray();
            File.WriteAllBytes(path, bytes);

            var map = Import(path).Map!;

            Assert.That(map.Title, Is.EqualTo("星空の約束"));
            Assert.That(map.Artist, Is.EqualTo("つきあかり楽団"));
            Assert.That(map.Tags, Is.EqualTo(new[] { "\uFFFD" }));
        }

        [Test]
        public void AFileTooBigToBeAChartIsRefusedAndItsNeighbourLoads()
        {
            string folder = Folder("too-big");
            using (var stream = File.Create(Path.Combine(folder, "a-huge.bms")))
                stream.SetLength(64 * 1024 * 1024 + 1);
            Write(folder, "b-good.bms", "#TITLE Good\n#00011:01\n");

            var result = Import(folder);

            Assert.That(result.Map!.Title, Is.EqualTo("Good"));
            Assert.That(result.Warnings.Select(w => (w.Code, w.Message, w.ChartName)), Is.EqualTo(new[]
            {
                ("ERR_IMPORT_CHART_INVALID", "This chart is too big or damaged to play.", "a-huge.bms")
            }));
        }

        [Test]
        public void AChartWhoseStopsTimesNotesAreOutOfBoundsIsSkipped()
        {
            // 45,000 stops and 45,000 objects: taps, long note ends and mines, a third each, so that all three count.
            var text = new StringBuilder("#BPM 120\n#STOP01 1\n");
            for (int measure = 0; measure < 150; measure++)
                text.Append(Taps("09", 300, measure)).Append(Taps("11", 100, measure))
                    .Append(Taps("51", 100, measure)).Append(Taps("D1", 100, measure));
            string path = Write(root, "stops.bms", text.ToString());

            var result = Import(path);

            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.Errors.Single().Code, Is.EqualTo("ERR_IMPORT_CHART_INVALID"));
        }

        [Test]
        public void ManyUnclosedBranchesDoNotSlowTheReading()
        {
            string NestedChart(int branches)
            {
                var text = new StringBuilder("#BPM 120\n");
                for (int i = 0; i < branches; i++)
                    text.Append("#RANDOM 1\n#IF 1\n");
                for (int i = 0; i < branches; i++)
                    text.Append("#00012:00\n");
                text.Append("#00011:01\n");
                return Write(root, $"nested-{branches}.bms", text.ToString());
            }

            TimeSpan Reading(string path)
            {
                var timer = Stopwatch.StartNew();
                var chart = Import(path).Map!.Charts[0];
                timer.Stop();
                Assert.That(chart.Notes, Has.Count.EqualTo(1));
                return timer.Elapsed;
            }

            string small = NestedChart(1_000);
            string large = NestedChart(8_000);
            TimeSpan smallTime = Fastest.Of(3, TimeSpan.Zero, () => Reading(small));

            // Eight times the lines take about eight times as long to read; looking through every open branch on every line
            // would take about sixty times as long. Both sizes are read on the same machine, so its speed cancels out. The
            // sizes are small so that code that does look through them still fails in seconds.
            TimeSpan enough = smallTime * 24;
            Assert.That(Fastest.Of(10, enough, () => Reading(large)), Is.LessThan(enough), $"1,000 branches read in {smallTime.TotalMilliseconds:F1} ms");
        }

        [Test]
        public void BytesNoEncodingAcceptsBecomeReplacementCharactersAndTheChartStillReads()
        {
            string path = Path.Combine(root, "broken.bms");
            // The first byte of a two-byte character, cut off by the end of its line.
            byte[] head = Encoding.ASCII.GetBytes("#TITLE Cut ");
            byte[] tail = Encoding.ASCII.GetBytes("\n#ARTIST Someone\n#00011:01\n");
            File.WriteAllBytes(path, head.Concat(new byte[] { 0x81 }).Concat(tail).ToArray());

            var map = Import(path).Map!;

            Assert.That(map.Title, Is.EqualTo("Cut \uFFFD"));
            Assert.That(map.Artist, Is.EqualTo("Someone"));
            Assert.That(map.Charts[0].Notes, Has.Count.EqualTo(1));
        }

        [Test]
        public void ASoundWithAJapaneseNameIsFound()
        {
            string folder = Folder("japanese-sound");
            Write(folder, "aaa.ogg", "another sound");
            Write(folder, "たいこ.wav", "drum");
            string path = Write(folder, "chart.bms", "#TITLE Drum\n#WAV01 たいこ.wav\n#00001:01\n#00011:01\n", CodePage(932));

            var result = Import(path);

            Assert.That(result.Map!.Audio, Is.EqualTo("たいこ.wav"));
            Assert.That(result.AssetPaths["たいこ.wav"], Is.EqualTo(Path.Combine(folder, "たいこ.wav")));
        }

        [Test]
        public void ASoundNamedInAnotherCaseAndFormatIsFoundInItsFolder()
        {
            string folder = Folder("wrong-case");
            Write(folder, "aaa.ogg", "another sound");
            Write(folder, Path.Combine("sounds", "kick.ogg"), "kick");
            string path = Write(folder, "chart.bms", "#TITLE Kick\n#WAV01 Sounds\\KICK.WAV\n#00001:01\n#00011:01\n");

            var result = Import(path);

            Assert.That(result.Map!.Audio, Is.EqualTo("kick.ogg"));
            Assert.That(result.AssetPaths["kick.ogg"], Is.EqualTo(Path.Combine(folder, "sounds", "kick.ogg")));
        }

        [Test]
        public void TheSpellingAskedForWinsOverAnotherCase()
        {
            string folder = Folder("two-cases");
            Write(folder, "Kick.wav", "upper");
            Write(folder, "kick.wav", "lower");
            if (Directory.GetFiles(folder).Length < 2)
                Assert.Ignore("This disk cannot hold two names that differ only in case, as on Windows and most Macs.");
            var index = new ChartFolderIndex(folder);

            Assert.That(index.Resolve("kick.wav"), Is.EqualTo(Path.Combine(folder, "kick.wav")));
            Assert.That(index.Resolve("Kick.wav"), Is.EqualTo(Path.Combine(folder, "Kick.wav")));
            Assert.That(index.Resolve("KICK.WAV"), Is.EqualTo(Path.Combine(folder, "Kick.wav")));
        }

        [Test]
        public void ANameThatLeavesTheSongFolderIsRefused()
        {
            string folder = Folder("inside");
            string outside = Write(root, "outside.wav", "not part of the song");
            Write(folder, Path.Combine("sub", "keep.txt"), "a folder to climb out of");
            var index = new ChartFolderIndex(folder);

            foreach (string name in new[] { "../outside.wav", "sub/../../outside.wav", "..\\outside.wav", outside, "sub/./keep.txt" })
            {
                Assert.That(index.Resolve(name), Is.Null, name);
            }

            string path = Write(folder, "chart.bms", "#TITLE Escape\n#WAV01 ../outside.wav\n#00001:01\n#00011:01\n");
            Assert.That(Import(path).AssetPaths.Values, Does.Not.Contain(outside));
        }

        [Test]
        public void AFolderOfSoundsIsListedOnce()
        {
            string folder = Folder("many-sounds");
            var chart = new StringBuilder("#TITLE Many\n#STAGEFILE missing.png\n");
            for (int i = 0; i < 1000; i++)
            {
                string id = $"{Base36(i / 36)}{Base36(i % 36)}";
                chart.Append("#WAV").Append(id).Append(" missing-").Append(i).Append(".wav\n");
                chart.Append("#BMP").Append(id).Append(" missing-").Append(i).Append(".png\n");
            }
            chart.Append("#00011:01\n");
            Write(folder, "a.bms", chart.ToString());
            Write(folder, "b.bms", chart.ToString());

            var listed = new List<string>();
            var importer = new MeasureChartImporter(directory =>
            {
                listed.Add(directory);
                return new DirectoryInfo(directory).EnumerateFileSystemInfos();
            });

            Assert.That(importer.ImportDirectory(folder).Succeeded, Is.True);
            Assert.That(listed, Is.EqualTo(new[] { folder }));
        }

        private static char Base36(int value) => (char)(value < 10 ? '0' + value : 'A' + value - 10);

        [TestCase("#WAV01 song.ogg\n#00001:01\n#00011:02\n", false, TestName = "OneSoundPlacedOnceInTheBackgroundIsTheSong")]
        [TestCase("#WAV01 song.ogg\n#00001:01\n#00101:01\n#00011:02\n", true, TestName = "ASoundPlacedTwiceIsNotTheSong")]
        [TestCase("#WAV01 song.ogg\n#WAV02 b.ogg\n#00001:0102\n#00011:02\n", true, TestName = "SeveralBackgroundSoundsAreNotTheSong")]
        [TestCase("#WAV01 song.ogg\n#00011:01\n", true, TestName = "ANoteSoundAloneIsNotTheSong")]
        [TestCase("#WAV01 missing.ogg\n#WAV02 b.ogg\n#00001:01\n#00011:02\n", true, TestName = "AStandInForAMissingBackgroundSoundIsNotTheSong")]
        public void AKeySoundIsNotTakenForTheSong(string body, bool keySound)
        {
            string songs = Path.Combine(root, "songs");
            string folder = Folder(Path.Combine("songs", "set"));
            Write(folder, "song.ogg", "song");
            Write(folder, "b.ogg", "sound");
            Write(folder, "chart.bms", "#TITLE Set\n#BPM 120\n" + body);

            Assert.That(Import(folder).AudioIsKeySound, Is.EqualTo(keySound));
            var set = new ExternalFolderChartSource(songs).ScanSets().Single();
            Assert.That(set.AudioIsKeySound, Is.EqualTo(keySound));
            Assert.That(MusicSongList.HasMusic(set), Is.EqualTo(!keySound));
            Assert.That(set.AudioFilePath, Is.Not.Null, "gameplay still plays the file");
        }

        [Test]
        public void AChartKeepsItsIdentityWhateverSharesItsFolder()
        {
            string folder = Folder("identity");
            string chart = Write(folder, "b.bms", "#TITLE Own\n#BPM 150\n#00011:0101\n");
            string alone = Import(chart).Map!.Charts[0].ChartHash;
            Assert.That(Import(folder).Map!.Charts[0].ChartHash, Is.EqualTo(alone));

            // The neighbour sorts first and has another tempo, so the map's timing list comes from it.
            Write(folder, "a.bms", "#TITLE Own\n#BPM 120\n#00012:01\n");
            var map = Import(folder).Map!;

            Assert.That(map.Charts[1].ChartHash, Is.EqualTo(alone));
            Assert.That(map.Charts[1].Play.TimingPoints!.Single().Bpm, Is.EqualTo(150.0));
        }

        [Test]
        public void PlaysAndReplaysSavedUnderTheEarlierIdentityStillBelongToTheChart()
        {
            string songs = Path.Combine(root, "songs");
            string folder = Folder(Path.Combine("songs", "set"));
            Write(folder, "music.ogg", "music");
            Write(folder, "a.bms", "#TITLE Set\n#BPM 120\n#WAV01 music.ogg\n#00001:01\n#00012:01\n");
            Write(folder, "b.bms", "#TITLE Set\n#BPM 150\n#WAV01 music.ogg\n#00001:01\n#00011:0101\n");

            // A package stores one timing list for its charts and hashes what it stores, which is the rule earlier
            // builds applied to a mounted folder.
            string package = Path.Combine(root, "set.ortm");
            Assert.That(new MeasureChartImporter().ConvertToOrtm(folder, package).Succeeded, Is.True);
            string earlier = OrtmPackage.Read(package).Map.Charts[1].ChartHash;

            var set = new ExternalFolderChartSource(songs).ScanSets().Single();
            var first = set.Difficulties[0];
            var second = set.Difficulties[1];
            Assert.That(first.EarlierChartHash, Is.Empty);
            Assert.That(second.EarlierChartHash, Is.EqualTo(earlier));
            Assert.That(second.ChartHash, Is.Not.EqualTo(earlier));
            Assert.That(RtmParser.ReadDetached(second)!.EarlierChartHash, Is.EqualTo(earlier));

            string dataRoot = Folder("data");
            using var database = OpenRtDatabase.Open(dataRoot, writable: true);
            var store = new PlayStore(database);
            store.UpsertBatchAsync(new[]
            {
                Play("old.ortr", earlier, score: 900_000),
                Play("new.ortr", second.ChartHash, score: 800_000)
            }).GetAwaiter().GetResult();

            Assert.That(store.GetTopPlaysForChart(second.ChartHash, earlierChartHash: second.EarlierChartHash).Select(p => p.ReplayPath),
                Is.EqualTo(new[] { "old.ortr", "new.ortr" }));
            Assert.That(store.GetTopPlaysForChart(first.ChartHash, earlierChartHash: first.EarlierChartHash), Is.Empty);

            var profile = new ProfileSummaryService(store, earlierChartHashes: () => new Dictionary<string, string> { [earlier] = second.ChartHash });
            var top = profile.GetModeSummary(second.Keymode).TopPlays;
            Assert.That(top.Select(p => p.ChartHash), Is.EqualTo(new[] { second.ChartHash }));

            var written = ReplayPath.WriteAtomic(dataRoot, Replay(earlier), "Set");
            Assert.That(Game.TryLoadReplayForPlayback(dataRoot, written.RelativePath, second.ChartHash, second.EarlierChartHash).Succeeded, Is.True);
            Assert.That(Game.TryLoadReplayForPlayback(dataRoot, written.RelativePath, first.ChartHash, first.EarlierChartHash).ErrorCode,
                Is.EqualTo("ERR_REPLAY_CHART_MISMATCH"));
        }

        // Each kind of id in two cases: tempos aa and AA, stops bb and BB, and the long note end ZZ beside the sound zz.
        private const string TwoCases =
            "#TITLE Cases\n#BPM 150\n#BPMaa 100\n#BPMAA 200\n#STOPbb 48\n#STOPBB 192\n#LNOBJ ZZ\n"
            + "#WAV01 a.wav\n#WAVzz b.wav\n"
            + "#00008:aa\n#00011:01zz\n#00108:AA\n#00109:bb\n#00111:01ZZ\n#00209:BB\n#00211:01\n#00311:01\n";

        // After the lines that depend on it, where a chart may put it.
        private const string Base62Line = "#BASE 62\n";

        private static IEnumerable<(long Start, OrtmNoteKind Kind, long Length)> NotesOf(OrtmChart chart) =>
            chart.Notes.Select(n => (n.StartTicks, n.Kind, n.HoldLengthTicks));

        [Test]
        public void IdsThatDifferOnlyInCaseStayApartInABase62Chart()
        {
            var map = Import(Write(root, "cases.bms", TwoCases + Base62Line)).Map!;

            Assert.That(map.TimingPoints.Select(t => (t.TimeTicks, t.Bpm)), Is.EqualTo(new[] { (0L, 100.0), (24_000_000L, 200.0) }));
            Assert.That(NotesOf(map.Charts[0]), Is.EqualTo(new[]
            {
                (0L, OrtmNoteKind.Tap, 0L),
                (12_000_000L, OrtmNoteKind.Tap, 0L),
                (24_000_000L, OrtmNoteKind.Hold, 9_000_000L),
                (39_000_000L, OrtmNoteKind.Tap, 0L),
                (63_000_000L, OrtmNoteKind.Tap, 0L)
            }));
            Assert.That(map.Charts[0].Notes[1].Sound, Is.Not.Null, "zz is a sound, not the long note end ZZ");
        }

        [Test]
        public void WithoutBase62IdsThatDifferOnlyInCaseAreOne()
        {
            var map = Import(Write(root, "cases.bms", TwoCases)).Map!;

            // The later line of an id wins, so both changes state one tempo, and the second is none.
            Assert.That(map.TimingPoints.Select(t => (t.TimeTicks, t.Bpm)), Is.EqualTo(new[] { (0L, 200.0) }));
            Assert.That(NotesOf(map.Charts[0]), Is.EqualTo(new[]
            {
                (0L, OrtmNoteKind.Hold, 6_000_000L),
                (12_000_000L, OrtmNoteKind.Hold, 18_000_000L),
                (36_000_000L, OrtmNoteKind.Tap, 0L),
                (60_000_000L, OrtmNoteKind.Tap, 0L)
            }));
        }

        // Builds before base 62 ids were told apart read such a chart as one without the #BASE line.
        [Test]
        public void ABase62ChartKeepsTheIdentityItHadBeforeItsIdsWereToldApart()
        {
            var before = Import(Write(root, "before.bms", TwoCases));
            var now = Import(Write(root, "now.bms", TwoCases + Base62Line));

            Assert.That(before.EarlierChartHashes, Is.EqualTo(new string?[] { null }));
            Assert.That(now.Map!.Charts[0].ChartHash, Is.Not.EqualTo(before.Map!.Charts[0].ChartHash));
            Assert.That(now.EarlierChartHashes, Is.EqualTo(new[] { before.Map.Charts[0].ChartHash }));
        }

        [Test]
        public void ABase62ChartWhoseIdsNeedNoCaseKeepsItsIdentity()
        {
            const string plain = "#BPM 150\n#BPMaa 100\n#STOPbb 48\n#LNOBJ ZZ\n#00008:aa\n#00109:bb\n#00111:01ZZ\n";

            var before = Import(Write(root, "before.bms", plain));
            var now = Import(Write(root, "now.bms", plain + Base62Line));

            Assert.That(now.Map!.Charts[0].ChartHash, Is.EqualTo(before.Map!.Charts[0].ChartHash));
            Assert.That(now.EarlierChartHashes, Is.EqualTo(new string?[] { null }));
        }

        // A chart after another in its folder was once hashed against the first one's tempos, and has plays saved so.
        [Test]
        public void ANeighbourOfABase62ChartKeepsItsIdentities()
        {
            const string neighbour = "#BPM 120\n#00011:01\n";
            string before = Folder("before");
            Write(before, "a.bms", TwoCases);
            Write(before, "b.bms", neighbour);
            string now = Folder("now");
            Write(now, "a.bms", TwoCases + Base62Line);
            Write(now, "b.bms", neighbour);

            var was = Import(before);
            var result = Import(now);

            Assert.That(was.EarlierChartHashes[1], Is.Not.Null);
            Assert.That(result.Map!.Charts[1].ChartHash, Is.EqualTo(was.Map!.Charts[1].ChartHash));
            Assert.That(result.EarlierChartHashes[1], Is.EqualTo(was.EarlierChartHashes[1]));
            Assert.That(result.EarlierChartHashes[0], Is.EqualTo(was.Map.Charts[0].ChartHash));
        }

        // Very hard to very easy, then what is not a rank. Builds before very easy was told apart gave it the 5.5 of normal.
        [TestCase("#RANK 0\n", 9.0, TestName = "rank 0 is very hard")]
        [TestCase("#RANK 1\n", 7.5, TestName = "rank 1 is hard")]
        [TestCase("#RANK 2\n", 5.5, TestName = "rank 2 is normal")]
        [TestCase("#RANK 3\n", 3.5, TestName = "rank 3 is easy")]
        [TestCase("#RANK 4\n", 1.5, TestName = "rank 4 is very easy")]
        [TestCase("", 5.5, TestName = "no rank is normal")]
        [TestCase("#RANK 5\n", 5.5, TestName = "a rank above very easy is normal")]
        [TestCase("#RANK -1\n", 5.5, TestName = "a rank below very hard is normal")]
        [TestCase("#RANK easy\n", 5.5, TestName = "a rank in words is normal")]
        [TestCase("#RANK 4\n#RANK 3\n", 3.5, TestName = "the last rank wins")]
        public void TheRankOfAChartSetsItsOverallDifficulty(string rank, double od)
        {
            var result = Import(Write(root, "rank.bms", "#BPM 120\n" + rank + "#00011:01\n"));

            Assert.That(result.Map!.Charts[0].OverallDifficulty, Is.EqualTo(od));
            Assert.That(result.EarlierChartHashes[0], od == 1.5 ? Is.Not.Null : Is.Null);
        }

        [TestCase(TwoCases + Base62Line, TwoCases, TestName = "a base 62 chart")]
        [TestCase("#BPM 120\n#RANK 4\n#00011:01\n", "#BPM 120\n#RANK 2\n#00011:01\n", TestName = "a very easy chart")]
        public void PlaysAndReplaysOfAChartThatIsReadAnotherWayStayWithIt(string chart, string readBefore)
        {
            string songs = Path.Combine(root, "songs");
            Write(Folder(Path.Combine("songs", "set")), "a.bms", chart);
            // The identity earlier builds gave the chart, which is that of what they read.
            string earlier = Import(Write(root, "before.bms", readBefore)).Map!.Charts[0].ChartHash;

            var listed = new ExternalFolderChartSource(songs).ScanSets().Single().Difficulties.Single();
            Assert.That(listed.ChartHash, Is.Not.EqualTo(earlier));
            Assert.That(listed.EarlierChartHash, Is.EqualTo(earlier));

            string dataRoot = Folder("data");
            using var database = OpenRtDatabase.Open(dataRoot, writable: true);
            var store = new PlayStore(database);
            store.UpsertBatchAsync(new[] { Play("old.ortr", earlier, score: 900_000) }).GetAwaiter().GetResult();
            Assert.That(store.GetTopPlaysForChart(listed.ChartHash, earlierChartHash: listed.EarlierChartHash).Select(p => p.ReplayPath),
                Is.EqualTo(new[] { "old.ortr" }));

            var written = ReplayPath.WriteAtomic(dataRoot, Replay(earlier), "Set");
            Assert.That(Game.TryLoadReplayForPlayback(dataRoot, written.RelativePath, listed.ChartHash, listed.EarlierChartHash).Succeeded, Is.True);
        }

        [Test]
        public void TheModeRatingCountsOldAndNewPlaysOfAChartOnce()
        {
            using var database = OpenRtDatabase.Open(Folder("rating"), writable: true);
            var store = new PlayStore(database);
            store.UpsertBatchAsync(new[]
            {
                Play("old.ortr", "old-hash", score: 1) with { RhythmScore = 10.0, R7Grade = "A" },
                Play("new.ortr", "new-hash", score: 1) with { RhythmScore = 20.0, R7Grade = "A" },
                Play("other.ortr", "other-hash", score: 1) with { RhythmScore = 30.0, R7Grade = "A" }
            }).GetAwaiter().GetResult();
            var keymode = KeymodeKey.Vsrg(6, 1UL);
            var renamed = new Dictionary<string, string> { ["old-hash"] = "new-hash" };

            double? rating = Game.ReadModeRating(store, keymode, renamed);

            Assert.That(rating, Is.EqualTo(25.0));
            Assert.That(rating, Is.EqualTo(new ProfileSummaryService(store, earlierChartHashes: () => renamed).GetModeSummary(keymode).OverallRating));
            Assert.That(Game.ReadModeRating(store, keymode, new Dictionary<string, string>()), Is.EqualTo(20.0));

            // The map is not left behind on a pooled connection for a later caller.
            using var connection = database.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT current_chart_hash('old-hash');";
            Assert.That(() => command.ExecuteScalar(), Throws.TypeOf<SqliteException>());
        }

        private static PlayRecord Play(string replayPath, string chartHash, long score) => new()
        {
            ReplayPath = replayPath,
            ChartHash = chartHash,
            Mode = GameMode.Vsrg,
            KeyCount = 6,
            ScratchMask = 1UL,
            Score = score,
            Accuracy = 95.0,
            AccuracyE5 = 9_500_000,
            // Only a play judged at R7 counts for a rating.
            R7Grade = "S",
            R7Score = score,
            R7Accuracy = 95.0,
            R7AccuracyE5 = 9_500_000,
            R7Version = R7Evaluator.Version,
            PlaybackRate = 1.0,
            RatePermille = 1000,
            PlayedAtUtc = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero).ToString("O", CultureInfo.InvariantCulture)
        };

        private static OrtrReplay Replay(string chartHash) => new()
        {
            Origin = OrtrReplay.OriginOpenRt,
            ChartHash = Convert.FromHexString(chartHash),
            ChartName = "Set",
            Player = "Mira",
            PlayedAtUnixSeconds = 1_784_116_800UL,
            GameVersion = "0.1.0",
            Ruleset = OrtrReplay.RulesetOpenRt,
            RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
            RatePermille = 1000,
            WindowsTicks = new long[] { 195_000, 495_000, 825_000, 1_125_000, 1_365_000, 1_735_000 },
            Events = new List<OrtrEvent>()
        };

        /// <summary>One measure per channel, in the order given, with <paramref name="count"/> taps in each.</summary>
        private static string OneMeasureEach(int count, params string[] channels) =>
            string.Concat(channels.Select((channel, measure) => Taps(channel, count, measure)));

        /// <summary>The lanes of the chart's notes in the order they are played, one per run of the same lane.</summary>
        private static int[] LanesInTurn(OrtmChart chart)
        {
            var lanes = new List<int>();
            foreach (var note in chart.Notes)
            {
                if (lanes.Count == 0 || lanes[^1] != note.Key) lanes.Add(note.Key);
            }
            return lanes.ToArray();
        }

        [Test]
        public void AnEighteenButtonChartHasALaneForEveryButtonFromLeftToRight()
        {
            string body = "#BPM 120\n" + OneMeasureEach(2,
                "11", "12", "13", "14", "15", "18", "19", "16", "17",
                "21", "22", "23", "24", "25", "28", "29", "26", "27")
                + "#01861:0101\n#019E7:01\n";

            var chart = Import(Write(root, "eighteen.pms", body)).Map!.Charts[0];

            Assert.That((chart.KeyCount, chart.ScratchMask), Is.EqualTo((18, 0UL)));
            Assert.That(LanesInTurn(chart), Is.EqualTo(Enumerable.Range(0, 18).Concat(new[] { 9, 17 })));
            Assert.That(chart.Notes[^2].Kind, Is.EqualTo(OrtmNoteKind.Hold));
            Assert.That(chart.Notes[^1].Kind, Is.EqualTo(OrtmNoteKind.Mine));
            Assert.That(chart.Notes, Has.Count.EqualTo(38));
        }

        [TestCase(new[] { "16", "11", "12", "13", "14", "15", "21", "22", "23", "24", "25", "26" }, "10K+2",
            TestName = "five keys and a scratch a side")]
        [TestCase(new[] { "16", "11", "12", "13", "14", "15", "18", "19", "21", "22", "23", "24", "25", "28", "29", "26" }, "14K+2",
            TestName = "seven keys and a scratch a side")]
        public void ATwoPlayerChartHasAScratchAtEachEdge(string[] channels, string label)
        {
            string folder = Folder("double");
            Write(folder, "a-double.bms", "#BPM 120\n" + OneMeasureEach(2, channels));
            string single = Write(folder, "b-single.bms", "#BPM 120\n" + Taps("11", 16));

            var result = Import(folder);

            Assert.That(result.Warnings, Is.Empty);
            Assert.That(result.Map!.Charts, Has.Count.EqualTo(2));
            Assert.That(result.Map.Charts[1].ChartHash, Is.EqualTo(Import(single).Map!.Charts[0].ChartHash));

            var chart = result.Map.Charts[0];
            int lanes = channels.Length;
            Assert.That(chart.Keymode.Label, Is.EqualTo(label));
            Assert.That(chart.ScratchMask, Is.EqualTo(1UL | (1UL << (lanes - 1))));
            Assert.That(LanesInTurn(chart), Is.EqualTo(Enumerable.Range(0, lanes)));
            foreach (var side in new[] { ScratchSide.Left, ScratchSide.Right })
                Assert.That(VsrgKeybindMap.GetVisualColumnOrder(lanes, chart.ScratchMask, side), Is.EqualTo(Enumerable.Range(0, lanes)), side.ToString());
        }

        [Test]
        public void ANineButtonChartWrittenBothWaysKeepsEveryNote()
        {
            // Buttons 6 to 9 mostly on the second player's channels, with two of them on the first player's.
            var second = Import(Write(root, "second.pms", "#BPM 120\n"
                + OneMeasureEach(10, "11", "12", "13", "14", "15")
                + Taps("22", 20, 5) + Taps("18", 10, 6) + Taps("19", 10, 7) + Taps("25", 20, 8)
                + Taps("21", 1, 9))).Map!.Charts[0];
            // The other way round: mostly the first player's, with two buttons left for the second player's notes.
            var first = Import(Write(root, "first.pms", "#BPM 120\n"
                + OneMeasureEach(10, "11", "12", "13", "14", "15")
                + Taps("18", 20, 5) + Taps("19", 20, 6) + Taps("22", 10, 7) + Taps("23", 10, 8))).Map!.Charts[0];

            foreach (var (chart, count) in new[] { (second, 110), (first, 110) })
            {
                Assert.That((chart.KeyCount, chart.ScratchMask), Is.EqualTo((9, 0UL)));
                Assert.That(LanesInTurn(chart), Is.EqualTo(Enumerable.Range(0, 9)));
                Assert.That(chart.Notes, Has.Count.EqualTo(count));
                Assert.That(chart.Notes.Select(n => (n.StartTicks, n.Key)), Is.Unique);
            }
        }

        [Test]
        public void ButtonsThatDoNotFitNineLanesMakeAnEighteenLaneChart()
        {
            var chart = Import(Write(root, "full.pms", "#BPM 120\n"
                + OneMeasureEach(20, "11", "12", "13", "14", "15", "16", "22", "23", "24", "25"))).Map!.Charts[0];

            Assert.That(chart.KeyCount, Is.EqualTo(18));
            Assert.That(LanesInTurn(chart), Is.EqualTo(new[] { 0, 1, 2, 3, 4, 7, 10, 11, 12, 13 }));
            Assert.That(chart.Notes, Has.Count.EqualTo(200));
        }

        [Test]
        public void ASecondPlayersPedalDoesNotMakeATwoPlayerChart()
        {
            var chart = Import(Write(root, "pedal.bms", "#BPM 120\n" + Taps("11", 16) + Taps("27", 16))).Map!.Charts[0];

            Assert.That(chart.Keymode.Label, Is.EqualTo("5K+1"));
            Assert.That(chart.Notes, Has.Count.EqualTo(16));
        }

        [Test]
        public void StrayNotesInUnusedLanesLeaveAChartPlayable()
        {
            // A few notes, although they are a large part of a tiny chart, and many notes that are a small part of a big one.
            var tiny = Import(Write(root, "tiny.bms", "#BPM 120\n" + Taps("11", 8) + Taps("21", 8)));
            var large = Import(Write(root, "large.bms", "#BPM 120\n" + Taps("11", 200) + Taps("21", 12)));

            Assert.That(tiny.Map!.Charts[0].Notes, Has.Count.EqualTo(8));
            Assert.That(large.Map!.Charts[0].Notes, Has.Count.EqualTo(200));
        }

        [Test]
        public void AStrayNoteDoesNotChangeWhichChannelsHoldTheNineKeys()
        {
            string path = Write(root, "upper.pms", "#BPM 120\n" + Taps("11", 4) + Taps("18", 4, 1) + Taps("19", 4, 2)
                + Taps("16", 4, 3) + Taps("17", 4, 4) + Taps("22", 1, 5));

            var chart = Import(path).Map!.Charts[0];

            Assert.That(chart.Notes.Select(n => (int)n.Key).Distinct().OrderBy(k => k), Is.EqualTo(new[] { 0, 5, 6, 7, 8 }));
            Assert.That(chart.Notes, Has.Count.EqualTo(20));
        }

        [TestCase("#SWITCH 3\n#00011:01\n#CASE 1\n#00012:01\n#SKIP\n#CASE 2\n#00013:01\n#SKIP\n#DEF\n#00014:01\n#ENDSW\n#00015:01\n",
            new[] { 2, 5 }, TestName = "a switch takes case 1 up to its skip")]
        [TestCase("#SWITCH 3\n#CASE 1\n#00011:01\n#CASE 2\n#00012:01\n#SKIP\n#CASE 3\n#00013:01\n#ENDSW\n",
            new[] { 1, 2 }, TestName = "a case without a skip falls through")]
        [TestCase("#SETSWITCH 2\n#CASE 2\n#00012:01\n#SKIP\n#DEF\n#00014:01\n#SKIP\n#ENDSW\n",
            new[] { 4 }, TestName = "a switch without case 1 takes its default")]
        [TestCase("#SWITCH 2\n#CASE 1\n#RANDOM 2\n#IF 2\n#00011:01\n#SKIP\n#ENDIF\n#00012:01\n#SKIP\n#CASE 2\n#00013:01\n#ENDSW\n",
            new[] { 2 }, TestName = "a skip inside a branch not taken does nothing")]
        [TestCase("#RANDOM 2\n#IF 2\n#00011:01\n#IF 1\n#00012:01\n#ENDIF\n#ENDRANDOM\n#00013:01\n",
            new[] { 2, 3 }, TestName = "a missing endif ends at the next if")]
        [TestCase("#RANDOM 2\n#IF 2\n#00011:01\n#ENDRANDOM\n#00012:01\n",
            new[] { 2 }, TestName = "a missing endif ends with its random")]
        [TestCase("#RANDOM 3\n#IF 2\n#00011:01\n#ELSEIF 1\n#00012:01\n#ELSE\n#00013:01\n#END IF\n#00014:01\n",
            new[] { 2, 4 }, TestName = "an else-if chain takes the branch for 1")]
        [TestCase("#IF 2\n#RANDOM 2\n#IF 1\n#00011:01\n#ENDIF\n#SWITCH 2\n#CASE 1\n#00012:01\n#ENDSW\n#ENDRANDOM\n#00013:01\n#ENDIF\n#00014:01\n",
            new[] { 4 }, TestName = "nothing inside a branch not taken is read")]
        public void OneFixedBranchIsRead(string body, int[] keys)
        {
            var chart = Import(Write(root, "branch.bme", "#BPM 120\n" + body)).Map!.Charts[0];

            Assert.That(chart.Notes.Select(n => (int)n.Key).OrderBy(k => k), Is.EqualTo(keys));
        }

        [Test]
        public void HalvesOfATickAreRoundedUpThroughSeveralTemposAndStops()
        {
            // Notes on odd 2048ths of a measure at 150 BPM fall half way between two ticks, so a sum that is off by its
            // last bit gives some of them the tick before. The tempos, written in hex, are
            // 150 with stretches at 200, 100, 50 and 250 between, of uneven lengths.
            var text = new StringBuilder("#TITLE Pinned\n#BPM 150\n#STOP01 12\n");
            string tempos = "96009600000096C80000000096640000009600003200009600FA009664960000";
            string notes = string.Concat(Enumerable.Range(0, 2048).Select(i => i % 8 == 1 ? "01" : "00"));
            for (int measure = 0; measure < 8; measure++)
                text.Append(CultureInfo.InvariantCulture,
                    $"#{measure:000}03:{tempos}\n#{measure:000}09:01010101\n#{measure:000}11:{notes}\n");

            var chart = Import(Write(root, "pinned.bms", text.ToString())).Map!.Charts[0];

            // A 2048th is a whole number of picoseconds at each of these tempos. A stop of 12 units lasts 128 of them.
            var expected = new List<long>();
            long picoseconds = 0, step = 0;
            for (int place = 0; place < 8 * 2048; place++)
            {
                int row = place % 2048;
                int tempo = row % 64 == 0 ? Convert.ToInt32(tempos.Substring(row / 32, 2), 16) : 0;
                if (tempo > 0) step = 240_000_000_000_000 / 2048 / tempo;
                if (row % 8 == 1) expected.Add((picoseconds + 50_000) / 100_000);
                if (row % 512 == 0) picoseconds += 128 * step;
                picoseconds += step;
            }
            Assert.That(expected, Has.Count.EqualTo(8 * 256));
            Assert.That(chart.Notes.Select(note => note.StartTicks), Is.EqualTo(expected));
        }

        [Test]
        public void ThirtyThousandTempoChangesPlaceNotesAtTheRightTimes()
        {
            string folder = Folder("flicker");
            Write(folder, "music.ogg", "music");
            var text = new StringBuilder("#TITLE Flicker\n#BPM 120\n#BPM01 120\n#BPM02 240\n#STOP01 48\n#WAV01 music.ogg\n#00001:01\n");
            // Each measure changes tempo 200 times, between 120 and 240, and stops for one beat at its start: 1.5 s of
            // music and 0.5 s of stop.
            string changes = string.Concat(Enumerable.Repeat("0102", 100));
            for (int measure = 0; measure < 150; measure++)
                text.Append(CultureInfo.InvariantCulture, $"#{measure:000}08:{changes}\n#{measure:000}09:01\n");
            text.Append("#07511:0001\n#15011:01\n");
            Write(folder, "flicker.bms", text.ToString());

            var map = Import(folder).Map!;
            var chart = map.Charts[0];

            Assert.That(map.TimingPoints, Has.Count.EqualTo(30_000));
            // Half of measure 75 is 113.25 s of music after 76 stops; measure 150 is 225 s of music after 150 stops.
            Assert.That(chart.Notes[0].StartTicks, Is.EqualTo(1_512_500_000L).Within(2));
            Assert.That(chart.Notes[1].StartTicks, Is.EqualTo(3_000_000_000L).Within(2));

            string package = Path.Combine(root, "flicker.ortm");
            Assert.That(new MeasureChartImporter().ConvertToOrtm(folder, package).Succeeded, Is.True);
            Assert.That(OrtmPackage.Read(package).Map.Charts[0].ChartHash, Is.EqualTo(Import(folder).Map!.Charts[0].ChartHash));
        }

        [Test]
        public void AChartPastTheTempoLimitIsSkippedWithAPlainMessage()
        {
            string folder = Folder("limit");
            var big = new StringBuilder("#TITLE Big\n#BPM 120\n#BPM01 150\n");
            for (int measure = 0; measure <= OrtmPackage.MaxTimingPoints / 200; measure++)
                big.Append(Taps("08", 200, measure));
            big.Append("#00011:01\n");
            Write(folder, "a-big.bms", big.ToString());
            Write(folder, "b-good.bms", "#TITLE Good\n#BPM 120\n#00011:01\n");

            var result = Import(folder);

            Assert.That(result.Succeeded, Is.True);
            Assert.That(result.Map!.Title, Is.EqualTo("Good"));
            var warning = result.Warnings.Single();
            Assert.That(warning.Code, Is.EqualTo("ERR_IMPORT_CHART_INVALID"));
            Assert.That(warning.Message, Is.EqualTo("This chart is too big or damaged to play."));
        }
    }
}
