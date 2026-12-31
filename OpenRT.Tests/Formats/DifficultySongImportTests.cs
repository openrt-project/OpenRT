using System.Formats.Cbor;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Library.OsuLazer;
using OpenRT.Rating;
using OpenRT.Storage;
using static OpenRT.Tests.KeySoundTestKit;

namespace OpenRT.Tests.Formats
{
    /// <summary>Made-up sets whose difficulties have songs of their own, in every format that can say so.</summary>
    [TestFixture]
    public class DifficultySongImportTests
    {
        private string root = null!;

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-song-formats-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }

        private string Folder(string name, params (string File, string Text)[] files)
        {
            string folder = Path.Combine(root, name);
            Directory.CreateDirectory(folder);
            foreach (var (file, text) in files) File.WriteAllText(Path.Combine(folder, file), text, new UTF8Encoding(false));
            return folder;
        }

        private string Zip(string name, params (string Entry, string Text)[] entries)
        {
            string path = Path.Combine(root, name);
            if (File.Exists(path)) File.Delete(path);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (var (entry, text) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(entry).Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
            return path;
        }

        private static string Osu(string version, string audio, string title, int preview, string beatMs, int note) =>
            $"osu file format v14\n\n[General]\nAudioFilename: {audio}\nPreviewTime: {preview}\nMode: 3\n\n[Metadata]\n"
            + $"Title:{title}\nArtist:{title} Artist\nCreator:Mapper\nVersion:{version}\n\n[Difficulty]\nCircleSize:4\nOverallDifficulty:8\n\n"
            + $"[TimingPoints]\n0,{beatMs},4,2,0,100,1,0\n\n[HitObjects]\n64,192,{note},1,0,0:0:0:0:\n";

        // A pack of four difficulties: two of one song, one of another, and one whose song is not there.
        private static (string, string)[] Pack(string second = "two.ogg", string fourth = "gone.ogg") => new[]
        {
            ("a.osu", Osu("A", "one.ogg", "First", 1000, "500", 1000)),
            ("b.osu", Osu("B", second, "Second", 5000, "250", 1100)),
            ("c.osu", Osu("C", "one.ogg", "First", 1000, "500", 1200)),
            ("d.osu", Osu("D", fourth, "Fourth", 7000, "500", 1300)),
            ("one.ogg", "first song"),
            ("two.ogg", "the second song")
        };

        private static BeatmapDifficulty Named(BeatmapSet set, string name) => set.Difficulties.Single(d => d.Name == name);

        [Test]
        public void EachDifficultyOfAnOsuSongFolderHasTheSongItNames()
        {
            string folder = Folder("pack", Pack());

            var set = RtmParser.LoadFromExternalFolder(folder)!;

            Assert.That((set.Meta.SongName, set.AudioFilePath, set.Meta.PreviewTime.TotalMilliseconds, set.Meta.Bpm),
                Is.EqualTo(("First", Path.Combine(folder, "one.ogg"), 1000.0, 120.0)));
            Assert.That((Named(set, "A").Song, Named(set, "C").Song), Is.EqualTo(((DifficultySong?)null, (DifficultySong?)null)));
            var second = Named(set, "B");
            Assert.That((set.AudioFileOf(second), set.PreviewMsOf(second), set.TitleOf(second), set.ArtistOf(second), set.BpmOf(second)),
                Is.EqualTo((Path.Combine(folder, "two.ogg"), 5000.0, "Second", "Second Artist", 240.0)));
            var lost = Named(set, "D");
            Assert.That((lost.Song!.AudioName, File.Exists(set.AudioFileOf(lost))), Is.EqualTo(("gone.ogg", false)));
        }

        [Test]
        public void ASongOfItsOwnIsNoPartOfAChartsIdentity()
        {
            var pack = RtmParser.LoadFromExternalFolder(Folder("pack", Pack()))!;
            var one = RtmParser.LoadFromExternalFolder(Folder("one", Pack("one.ogg", "one.ogg")))!;

            Assert.That(pack.Difficulties.Select(d => d.ChartHash), Is.EqualTo(one.Difficulties.Select(d => d.ChartHash)));
            Assert.That(one.Difficulties.Select(d => d.Song), Is.All.Null);
        }

        [Test]
        public void AnAddedOszPackKeepsEverySongAndOnlyTheLostOneIsSilent()
        {
            string songs = Path.Combine(root, "songs");
            var dropped = FileDropImport.Import(new[] { Zip("pack.osz", Pack()) }, songs, Path.Combine(root, "skins")).Single();
            Assert.That(dropped.Outcome, Is.EqualTo(DropOutcome.Added));

            var set = RtmParser.ReadArchive(dropped.Destination!)!;
            string media = Path.Combine(root, "media");
            RtmParser.ExtractMedia(set, media);
            foreach (var difficulty in set.Difficulties) RtmParser.ExtractSong(set, difficulty, media);

            Assert.That(set.Difficulties, Has.Count.EqualTo(4));
            Assert.That(File.ReadAllText(set.AudioFileOf(Named(set, "A"))!), Is.EqualTo("first song"));
            Assert.That(File.ReadAllText(set.AudioFileOf(Named(set, "B"))!), Is.EqualTo("the second song"));
            Assert.That(set.TitleOf(Named(set, "B")), Is.EqualTo("Second"));
            Assert.That(set.AudioFileOf(Named(set, "D")), Is.Null);
        }

        [Test]
        public void AddingAPackAgainReplacesACopyThatHoldsOneSong()
        {
            string songs = Path.Combine(root, "songs");
            string skins = Path.Combine(root, "skins");
            string osz = Zip("pack.osz", Pack("one.ogg", "one.ogg"));
            var written = File.GetLastWriteTimeUtc(osz);
            var first = FileDropImport.Import(new[] { osz }, songs, skins).Single();
            Zip("pack.osz", Pack());
            File.SetLastWriteTimeUtc(osz, written);

            var again = FileDropImport.Import(new[] { osz }, songs, skins).Single();
            var third = FileDropImport.Import(new[] { osz }, songs, skins).Single();

            Assert.That((first.Outcome, again.Outcome, third.Outcome),
                Is.EqualTo((DropOutcome.Added, DropOutcome.Replaced, DropOutcome.AlreadyPresent)));
        }

        private static OrtmMap Map(Func<DifficultySong?> song) => new()
        {
            Title = "Title",
            Artist = "Artist",
            Mapper = "Mapper",
            Audio = "one.ogg",
            TimingPoints = new List<OrtmTimingPoint> { new() { Bpm = 120 } },
            Charts = new List<OrtmChart>
            {
                new() { Name = "A", Notes = new List<OrtmNote> { new(10_000_000, 1, OrtmNoteKind.Tap) }, Song = song() }
            }
        };

        [Test]
        public void AMapOfOneSongIsWrittenAsBeforeAndItsIdentityDoesNotChange()
        {
            byte[] before = OrtmPackage.EncodeMapCbor(Map(() => null));

            byte[] sounds = OrtmPackage.EncodeMapCbor(Map(() => new DifficultySong { SoundGroup = 1, ClipName = "clip.ogg" }));
            var own = Map(() => new DifficultySong { AudioName = "two.ogg", PreviewTime = TimeSpan.FromSeconds(3), Title = "Two" });
            var plain = Map(() => null);
            byte[] extended = OrtmPackage.EncodeMapCbor(own);
            OrtmPackage.EncodeMapCbor(plain);

            Assert.That(sounds, Is.EqualTo(before));
            Assert.That(extended, Is.Not.EqualTo(before));
            Assert.That(own.Charts[0].ChartHash, Is.EqualTo(plain.Charts[0].ChartHash));
        }

        [Test]
        public void TheSongMapOfAPackageIsReadBackAndKeptWhenTheMapsOwnAudioIsLost()
        {
            var map = Map(() => new DifficultySong
            {
                AudioName = "two.ogg",
                PreviewTime = TimeSpan.FromSeconds(3),
                Title = "Two",
                TitleRomanized = "Ni",
                Artist = "Other",
                ArtistRomanized = "Hoka",
                VideoName = "two.mp4",
                VideoStartTime = TimeSpan.FromSeconds(1)
            });
            map.Charts[0].UnknownSongKeys[40] = new byte[] { 0x01 };
            string path = Path.Combine(root, "map.ortm");
            using (var assets = PackageArchive.Create())
            {
                assets.SetEntry("two.ogg", new byte[] { 1 });
                assets.SetEntry(OrtmPackage.MapEntryName, OrtmPackage.EncodeMapCbor(map), CompressionLevel.Optimal);
                assets.Save(path);
            }

            using var package = PackageArchive.Open(path);
            var read = OrtmPackage.Read(package);

            var chart = read.Map.Charts.Single();
            var song = chart.Song!;
            Assert.That(
                (song.AudioName, song.PreviewTime.TotalSeconds, song.Title, song.TitleRomanized, song.Artist, song.ArtistRomanized,
                    song.VideoName, song.VideoStartTime!.Value.TotalSeconds),
                Is.EqualTo(("two.ogg", 3.0, "Two", "Ni", "Other", "Hoka", "two.mp4", 1.0)));
            Assert.That(chart.UnknownSongKeys.Keys, Is.EqualTo(new[] { 40 }));
            Assert.That(OrtmPackage.EncodeMapCbor(read.Map), Is.EqualTo(OrtmPackage.EncodeMapCbor(map)));
            Assert.That(read.Warnings.Select(w => w.Code), Does.Contain("ERR_ORTM_ASSET_MISSING"));
        }

        [Test]
        public void StepManiaFilesAndChartsNameTheirOwnMusic()
        {
            static string Sm(string title, string music, int sample) =>
                $"#TITLE:{title};\n#ARTIST:Artist;\n#MUSIC:{music};\n#SAMPLESTART:{sample};\n#OFFSET:0;\n#BPMS:0=120;\n"
                + "#NOTES:\n dance-single:\n :\n Easy:\n 1:\n :\n1000\n0100\n0010\n0001\n;\n";
            static string Block(string difficulty, string tags) =>
                $"#NOTEDATA:;\n#STEPSTYPE:dance-single;\n#DIFFICULTY:{difficulty};\n#METER:1;\n{tags}#NOTES:\n1000\n0100\n0010\n0001\n;\n";
            var files = RtmParser.LoadFromExternalFolder(Folder("sm",
                ("1.sm", Sm("First", "one.ogg", 10)), ("2.sm", Sm("Second", "two.ogg", 20)),
                ("one.ogg", "1"), ("two.ogg", "2")))!;
            var charts = RtmParser.LoadFromExternalFolder(Folder("ssc",
                ("song.ssc", "#TITLE:Song;\n#MUSIC:one.ogg;\n#SAMPLESTART:10;\n#BPMS:0=120;\n" + Block("Easy", "")
                    + Block("Hard", "#MUSIC:two.ogg;\n")),
                ("one.ogg", "1"), ("two.ogg", "2")))!;

            var second = files.Difficulties[1];
            Assert.That(files.Difficulties[0].Song, Is.Null);
            Assert.That((second.Song!.AudioName, files.TitleOf(second), files.PreviewMsOf(second)),
                Is.EqualTo(("two.ogg", "Second", 20_000.0)));
            var hard = charts.Difficulties[1];
            Assert.That(charts.Difficulties[0].Song, Is.Null);
            Assert.That((hard.Song!.AudioName, charts.TitleOf(hard), charts.PreviewMsOf(hard)), Is.EqualTo(("two.ogg", "Song", 10_000.0)));
        }

        private static string OneFile(string title, string file, string header = "") =>
            $"#TITLE {title}\n#BPM 120\n{header}#WAV01 {file}\n#00001:01\n#00011:ZZ\n";

        [Test]
        public void BmsChartsOfSeveralSongFilesEachPlayTheirOwn()
        {
            var set = RtmParser.LoadFromExternalFolder(Folder("bms",
                ("a.bms", OneFile("One", "one.ogg")), ("b.bms", OneFile("Two", "two.ogg", "#PREVIEW clip.ogg\n")),
                ("c.bms", OneFile("Three", "three.ogg")),
                ("one.ogg", "1"), ("two.ogg", "2"), ("clip.ogg", "c")))!;
            foreach (var difficulty in set.Difficulties) Assert.That(RtmParser.LoadDifficulty(difficulty), Is.True);

            var (one, two, three) = (set.Difficulties[0], set.Difficulties[1], set.Difficulties[2]);
            Assert.That(set.Difficulties.Select(d => (d.PlaysNoMusic, d.Sounds.Count)), Is.All.EqualTo((false, 0)));
            Assert.That(one.Song, Is.Null);
            Assert.That((Path.GetFileName(set.AudioFileOf(two)), set.TitleOf(two), Path.GetFileName(BeatmapSet.ClipOf(two))),
                Is.EqualTo(("two.ogg", "Two", "clip.ogg")));
            Assert.That((three.Song!.AudioName, File.Exists(set.AudioFileOf(three))), Is.EqualTo(("three.ogg", false)));
        }

        [Test]
        public void KeySoundedBmsChartsAreToldApartBySoundsAndTitles()
        {
            string folder = Folder("keyed");
            string Chart(string title, string prefix)
            {
                var text = new StringBuilder($"#TITLE {title}\n#BPM 120\n");
                for (int i = 1; i <= 3; i++)
                {
                    text.Append($"#WAV0{i} {prefix}{i}.wav\n");
                    File.WriteAllBytes(Path.Combine(folder, $"{prefix}{i}.wav"), Wave(Click(0, 441)));
                }
                return text.Append("#00101:01000000\n#00111:00020000\n#00212:00000300\n").ToString();
            }
            File.WriteAllText(Path.Combine(folder, "a.bms"), Chart("Song [NORMAL]", "s"));
            File.WriteAllText(Path.Combine(folder, "b.bms"), Chart("Song [HYPER]", "t"));
            File.WriteAllText(Path.Combine(folder, "c.bms"), Chart("Another (SP)", "u"));
            File.WriteAllText(Path.Combine(folder, "d.bms"), Chart("Song renamed", "s"));

            var set = RtmParser.LoadFromExternalFolder(folder)!;

            Assert.That(set.Difficulties.Select(BeatmapSet.SongIdOf), Is.EqualTo(new[] { "", "", "sounds:1", "" }));
            Assert.That(set.TitleOf(set.Difficulties[2]), Is.EqualTo("Another (SP)"));
        }

        private static string Meta() =>
            "{ \"songName\": \"Map\", \"artistName\": \"Artist\", \"audioFile\": \"one.mp3\", \"previewTime\": 1000, \"bpm\": 150, "
            + "\"timingPoints\": [ { \"time\": 0.5, \"bpm\": 150 } ] }";

        private static string Diff(string name, string own = "") =>
            $"{{ \"name\": \"{name}\", \"overallDifficulty\": 7, {own}\"notes\": [ {{ \"key\": \"a\", \"time\": 1000 }}, "
            + "{ \"key\": \"s\", \"time\": 1500 } ] }";

        private const string OwnSong =
            "\"audioFile\": \"two.mp3\", \"previewTime\": 3000, \"bpm\": 200, \"offset\": 250, "
            + "\"timingPoints\": [ { \"offset\": 250, \"bpm\": 200 } ], ";

        private string Rtm(string name, string second = OwnSong) => Zip(name,
            ("meta.json", Meta()), ("a.rtm.json", Diff("A")), ("b.rtm.json", Diff("B", second)),
            ("c.rtm.json", Diff("C", "\"audioFile\": \"gone.mp3\", \"previewTime\": 4000, \"bpm\": 90, \"timingPoints\": [ { \"offset\": 0, \"bpm\": 90 } ], ")),
            ("one.mp3", "1"), ("two.mp3", "2"));

        [Test]
        public void ARhythmTyperDifficultyWithItsOwnSongHasItsTimingAndMissingOwnSongFallsBack()
        {
            string path = Rtm("pack.rtm");
            var set = RtmParser.ReadArchive(path)!;
            var converted = OrtmConverter.ReadRtmIdentities(path, 1 << 20).Charts.ToDictionary(c => c.Entry, c => c.ChartHash);

            var second = Named(set, "B");
            Assert.That((second.Song!.AudioName, set.PreviewMsOf(second), set.BpmOf(second)), Is.EqualTo(("two.mp3", 3000.0, 200.0)));
            Assert.That(second.ChartHash, Is.EqualTo(converted["b.rtm.json"]));
            Assert.That(RtmParser.LoadDifficulty(second), Is.True);
            Assert.That(second.TimingPoints.Select(p => (p.Time.TotalMilliseconds, p.Bpm)), Is.EqualTo(new[] { (250.0, 200.0) }));

            var first = RtmParser.ReadDetached(Named(set, "A"))!;
            Assert.That(first.ChartHash, Is.EqualTo(converted["a.rtm.json"]));

            var missing = Named(set, "C");
            Assert.That((missing.Song, set.PreviewMsOf(missing), set.BpmOf(missing)), Is.EqualTo(((DifficultySong?)null, 1000.0, 150.0)));
            Assert.That(RtmParser.LoadDifficulty(missing), Is.True);
            Assert.That(missing.ChartTimingPoints, Is.Null);
            Assert.That(missing.TimingPoints.Select(p => p.Bpm), Is.EqualTo(new[] { 150.0 }));
            Assert.That(missing.ChartHash, Is.EqualTo(converted["c.rtm.json"]));
        }

        [Test]
        public void ARhythmTyperDifficultyIsRatedByItsOwnTiming()
        {
            // A tempo of 0 gives a song no beat grid, so its notes have no rhythm to be rated by.
            var set = RtmParser.ReadArchive(Rtm("pack.rtm", "\"audioFile\": \"two.mp3\", \"timingPoints\": [ { \"offset\": 0, \"bpm\": 0 } ], "))!;
            var second = RtmParser.ReadDetached(Named(set, "B"))!;
            var first = RtmParser.ReadDetached(Named(set, "A"))!;

            Assert.That(RatingChart.From(set, second).Notes.Select(n => n.SnapRel),
                Is.Not.EqualTo(RatingChart.From(set, first).Notes.Select(n => n.SnapRel)));
            Assert.That(second.RatingHash, Is.Not.EqualTo(first.RatingHash));
        }

        [Test]
        public void ConvertingAndExportingKeepADifficultysSongAndIdentity()
        {
            string source = Rtm("pack.rtm");
            string ortm = Path.Combine(root, "pack.ortm");
            string back = Path.Combine(root, "back.rtm");

            var converted = OrtmConverter.ConvertRtmToOrtm(source, ortm);
            var exported = OrtmConverter.ExportOrtmToRtm(ortm, back);

            Assert.That((converted.Succeeded, exported.Succeeded), Is.EqualTo((true, true)));
            var package = RtmParser.ReadArchive(ortm)!;
            var returned = RtmParser.ReadArchive(back)!;
            string media = Path.Combine(root, "media");
            var second = Named(returned, "B");
            RtmParser.ExtractMedia(returned, media);
            RtmParser.ExtractSong(returned, second, media);
            Assert.That(File.ReadAllText(returned.AudioFileOf(second)!), Is.EqualTo("2"));
            Assert.That((returned.PreviewMsOf(second), returned.BpmOf(second)), Is.EqualTo((3000.0, 200.0)));
            Assert.That(second.ChartHash, Is.EqualTo(Named(package, "B").ChartHash));
            Assert.That((package.PreviewMsOf(Named(package, "B")), package.BpmOf(Named(package, "B"))), Is.EqualTo((3000.0, 200.0)));
            Assert.That(Named(returned, "A").Song, Is.Null);
            Assert.That(Named(package, "C").Song, Is.Null);
            Assert.That(Named(returned, "C").Song, Is.Null);
        }

        [Test]
        public void AnOsuLazerSetWithOwnSongsResolvesAndRoundTripsThroughLibraryStore()
        {
            string lazerRoot = Directory.CreateDirectory(Path.Combine(root, "lazer")).FullName;
            var files = new List<LazerFile>();
            foreach (var (name, text) in Pack())
            {
                byte[] bytes = Encoding.UTF8.GetBytes(text);
                string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
                string dest = LazerLocation.FileOf(lazerRoot, hash);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.WriteAllBytes(dest, bytes);
                files.Add(new LazerFile(name, hash));
            }

            var stored = new LazerSongFiles(lazerRoot, new LazerSet(Guid.NewGuid(), null, 0, DateTimeOffset.UtcNow, Array.Empty<LazerChart>(), files));
            var set = ExternalFolderChartSource.LoadStored(stored, loadNotes: false)!;

            var first = Named(set, "A");
            var second = Named(set, "B");
            var lost = Named(set, "D");
            Assert.That(File.ReadAllText(set.AudioFileOf(first)!), Is.EqualTo("first song"));
            Assert.That(File.ReadAllText(set.AudioFileOf(second)!), Is.EqualTo("the second song"));
            Assert.That(set.AudioFileOf(lost), Is.Null);
            Assert.That((MusicSongList.HasMusic(set, second), MusicSongList.HasMusic(set, lost)), Is.EqualTo((true, false)));

            using var db = OpenRtDatabase.Open(Path.Combine(root, "db"));
            var store = new LibraryStore(db);
            store.ApplyChanges(new Dictionary<string, ChartIndexEntry> { [stored.Place] = ChartIndexEntry.FromFolder(set) }, Array.Empty<string>());
            var restored = store.LoadEntries()[stored.Place].ToSet(stored.Place);

            Assert.That(File.ReadAllText(restored.AudioFileOf(Named(restored, "B"))!), Is.EqualTo("the second song"));
            Assert.That(restored.AudioFileOf(Named(restored, "D")), Is.Null);
        }

        [Test]
        public void AnExternalFolderArchiveUnpacksEachDifficultysOwnSong()
        {
            string external = Directory.CreateDirectory(Path.Combine(root, "external")).FullName;
            string osz = Path.Combine(external, "pack.osz");
            File.Move(Zip("pack.osz", Pack()), osz);

            var set = new ExternalFolderChartSource(external).ScanSets().Single();
            string media = Path.Combine(root, "media");
            RtmParser.ExtractMedia(set, media);
            foreach (var difficulty in set.Difficulties) RtmParser.ExtractSong(set, difficulty, media);

            Assert.That(File.ReadAllText(set.AudioFileOf(Named(set, "A"))!), Is.EqualTo("first song"));
            Assert.That(File.ReadAllText(set.AudioFileOf(Named(set, "B"))!), Is.EqualTo("the second song"));
            Assert.That(set.AudioFileOf(Named(set, "D")), Is.Null);
        }

        [Test]
        public void ExternalFolderMissingOwnSongIsLeftOutOfMusicListBeforeAndAfterLibraryReload()
        {
            string folder = Folder("missing-own", Pack());

            var fresh = RtmParser.LoadFromExternalFolder(folder)!;
            var freshLost = Named(fresh, "D");
            Assert.That(freshLost.Song!.AudioName, Is.EqualTo("gone.ogg"));
            Assert.That(fresh.AudioFileOf(freshLost), Is.Null);
            Assert.That(MusicSongList.HasMusic(fresh, freshLost), Is.False);

            var freshList = MusicSongList.Build(new[] { fresh });
            Assert.That(freshList.LeftOutSongs, Is.True);
            Assert.That(freshList.Songs.Select(s => s.Key), Is.EquivalentTo(new[]
            {
                fresh.SongKeyOf(Named(fresh, "A")),
                fresh.SongKeyOf(Named(fresh, "B"))
            }));

            using var db = OpenRtDatabase.Open(Path.Combine(root, "db-missing"));
            var store = new LibraryStore(db);
            store.ApplyChanges(new Dictionary<string, ChartIndexEntry> { [folder] = ChartIndexEntry.FromFolder(fresh) }, Array.Empty<string>());
            var restored = store.LoadEntries()[folder].ToSet(folder);
            var restoredLost = Named(restored, "D");

            Assert.That(restoredLost.Song!.AudioName, Is.EqualTo("gone.ogg"));
            Assert.That(restored.AudioFileOf(restoredLost), Is.Null);
            Assert.That(restored.AudioFileOf(Named(restored, "B")), Is.EqualTo(Path.Combine(folder, "two.ogg")));
            Assert.That(MusicSongList.HasMusic(restored, restoredLost), Is.False);

            var restoredList = MusicSongList.Build(new[] { restored });
            Assert.That(restoredList.LeftOutSongs, Is.True);
            Assert.That(restoredList.Songs.Select(s => s.Key), Is.EquivalentTo(new[]
            {
                restored.SongKeyOf(Named(restored, "A")),
                restored.SongKeyOf(Named(restored, "B"))
            }));
        }

        [Test]
        public void OrtmMissingMapAudioAndMissingChartVideoAreReportedAndExcludedFromMusicList()
        {
            string ortm = Path.Combine(root, "missing-map-audio.ortm");
            var map = new OrtmMap
            {
                FormatMajorVersion = 2,
                FormatMinorVersion = 0,
                Title = "Pack",
                Artist = "Artist",
                Mapper = "Mapper",
                Audio = "missing-set.ogg",
                TimingPoints = { new OrtmTimingPoint { TimeTicks = 0, Bpm = 120.0 } },
                Charts =
                {
                    new OrtmChart
                    {
                        Name = "SetSong",
                        Mode = GameMode.Vsrg,
                        KeyCount = 4,
                        OverallDifficulty = 7.0,
                        Notes = { new OrtmNote(10_000_000L, 0, OrtmNoteKind.Tap) }
                    },
                    new OrtmChart
                    {
                        Name = "OwnSong",
                        Mode = GameMode.Vsrg,
                        KeyCount = 4,
                        OverallDifficulty = 7.0,
                        Notes = { new OrtmNote(10_000_000L, 1, OrtmNoteKind.Tap) },
                        Song = new DifficultySong
                        {
                            AudioName = "two.ogg",
                            Title = "Second",
                            VideoName = "missing-video.mp4"
                        }
                    }
                }
            };
            byte[] cbor = OrtmPackage.EncodeMapCbor(map);
            using (var pkg = PackageArchive.Create())
            {
                pkg.SetEntry("map.cbor", cbor, CompressionLevel.Optimal);
                pkg.SetEntry("two.ogg", Encoding.UTF8.GetBytes("the second song"), CompressionLevel.NoCompression);
                pkg.Save(ortm);
            }

            var read = OrtmPackage.Read(ortm);
            Assert.That(read.Warnings.Any(w => w.Code == "ERR_ORTM_ASSET_MISSING" && w.Message.Contains("missing-set.ogg")), Is.True);
            Assert.That(read.Warnings.Any(w => w.Code == "ERR_ORTM_ASSET_MISSING" && w.Message.Contains("missing-video.mp4")), Is.True);

            var set = RtmParser.ReadArchive(ortm)!;
            Assert.That(set.AudioEntryName, Is.Null);
            Assert.That(MusicSongList.HasMusic(set), Is.False);
            var list = MusicSongList.Build(new[] { set });
            Assert.That(list.LeftOutSongs, Is.True);
            Assert.That(list.Songs.Select(s => s.Key), Is.EqualTo(new[] { set.SongKeyOf(Named(set, "OwnSong")) }));
        }

        [TestCase("", TestName = "EmptySongAudio")]
        [TestCase("../evil.ogg", TestName = "TraversalSongAudio")]
        [TestCase("a.\0mp3", TestName = "NullByteSongAudio")]
        public void CraftedOrtmInvalidChartSongAudioIsRejectedWithoutCorruptingSiblingsOrCrashingExtract(string badAudio)
        {
            string ortm = Path.Combine(root, $"crafted-{Guid.NewGuid():N}.ortm");
            var writer = new CborWriter(CborConformanceMode.Lax);
            writer.WriteStartMap(7);
            writer.WriteUInt64(0); writer.WriteStartArray(2); writer.WriteUInt64(2); writer.WriteUInt64(0); writer.WriteEndArray();
            writer.WriteUInt64(1); writer.WriteTextString("Pack");
            writer.WriteUInt64(3); writer.WriteTextString("Artist");
            writer.WriteUInt64(5); writer.WriteTextString("Mapper");
            writer.WriteUInt64(12); writer.WriteTextString("one.ogg");
            writer.WriteUInt64(17);
            writer.WriteStartArray(1);
            writer.WriteStartMap(2);
            writer.WriteUInt64(1); writer.WriteInt64(0);
            writer.WriteUInt64(2); writer.WriteDouble(120.0);
            writer.WriteEndMap();
            writer.WriteEndArray();
            writer.WriteUInt64(18);
            writer.WriteStartArray(2);

            void WritePlay(int lane)
            {
                writer.WriteStartMap(5);
                writer.WriteUInt64(1); writer.WriteDouble(7.0);
                writer.WriteUInt64(2); writer.WriteStartArray(1); writer.WriteInt64(10_000_000L); writer.WriteEndArray();
                writer.WriteUInt64(3); writer.WriteByteString(new byte[] { (byte)lane });
                writer.WriteUInt64(10); writer.WriteUInt64(1);
                writer.WriteUInt64(11); writer.WriteUInt64(4);
                writer.WriteEndMap();
            }

            // Chart 0: valid sibling chart using the set's song.
            writer.WriteStartMap(2);
            writer.WriteUInt64(1); writer.WriteTextString("Good");
            writer.WriteUInt64(4); WritePlay(0);
            writer.WriteEndMap();

            // Chart 1: crafted invalid chart[12].song.audio.
            writer.WriteStartMap(3);
            writer.WriteUInt64(1); writer.WriteTextString("Bad");
            writer.WriteUInt64(4); WritePlay(1);
            writer.WriteUInt64(12);
            writer.WriteStartMap(1);
            writer.WriteUInt64(1); writer.WriteTextString(badAudio);
            writer.WriteEndMap();
            writer.WriteEndMap();

            writer.WriteEndArray();
            writer.WriteEndMap();

            byte[] cbor = writer.Encode();
            using (var pkg = PackageArchive.Create())
            {
                pkg.SetEntry("map.cbor", cbor, CompressionLevel.Optimal);
                pkg.SetEntry("one.ogg", Encoding.UTF8.GetBytes("first song"), CompressionLevel.NoCompression);
                pkg.Save(ortm);
            }

            var read = OrtmPackage.Read(ortm);
            Assert.That(read.Map.Charts.Select(c => c.Name), Is.EqualTo(new[] { "Good" }));
            Assert.That(read.Warnings.Any(w => w.Code == "ERR_ORTM_CHART_INVALID"), Is.True);

            var set = RtmParser.ReadArchive(ortm)!;
            Assert.That(set.Difficulties, Has.Count.EqualTo(1));
            Assert.That(BeatmapSet.SongIdOf(set.Difficulties[0]), Is.EqualTo(""));

            // Defense in depth: direct in-memory invalid AudioName never throws in ExtractSong or splits AudioFileOf/Id.
            var probe = new BeatmapDifficulty { Name = "Probe", ParentSet = set, Song = new DifficultySong { AudioName = badAudio } };
            Assert.DoesNotThrow(() => RtmParser.ExtractSong(set, probe, Path.Combine(root, "media")));
            Assert.That(probe.Song.AudioPath, Is.Null);
            if (badAudio.Length == 0)
            {
                Assert.That(BeatmapSet.SongIdOf(probe), Is.EqualTo(""));
                Assert.That(set.AudioFileOf(probe), Is.EqualTo(set.AudioFilePath));
            }
        }
    }
}
