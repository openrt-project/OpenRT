using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Formats.Importers;
using OpenRT.Gameplay.Mods;

namespace OpenRT.Tests.Formats
{
    /// <summary>The single sounds of BMS, PMS and osu!mania charts: which note has which, and what plays by itself.</summary>
    [TestFixture]
    public class ChartSoundImportTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-chart-sounds-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private string Folder(string name, params (string Name, string Text)[] files)
        {
            string folder = Path.Combine(root, name);
            Directory.CreateDirectory(folder);
            foreach (var (file, text) in files)
            {
                string path = Path.Combine(folder, file);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, text, new UTF8Encoding(false));
            }
            return folder;
        }

        private OrtmChart Measure(string text, string extension = ".bme")
        {
            string folder = Folder(Guid.NewGuid().ToString("N"), ("chart" + extension, text));
            var result = new MeasureChartImporter().ImportDirectory(folder);
            Assert.That(result.Errors, Is.Empty);
            return result.Map!.Charts[0];
        }

        private OrtmChart Mania(string text)
        {
            var result = new ManiaChartImporter().ImportDirectory(Folder(Guid.NewGuid().ToString("N"), ("chart.osu", text)));
            Assert.That(result.Errors, Is.Empty);
            return result.Map!.Charts[0];
        }

        internal static byte[]? Read(ChartSoundFiles files, string name) => files.Read(new ChartSound(1, name));

        private static long Ms(double milliseconds) => ChartTime.FromMilliseconds(milliseconds).Ticks;

        /// <summary>The names of a note's sound and of its end sound, or null for none.</summary>
        private static (string? Start, string? End) Names(OrtmChart chart, NoteSound? sound)
        {
            string? Name(int id) => id == 0 ? null : chart.Sounds.Single(s => s.Id == id).Name;
            return sound == null ? (null, null) : (Name(sound.SoundId), Name(sound.EndSoundId));
        }

        private static (string?, string?) SoundAt(OrtmChart chart, double milliseconds, int lane) =>
            Names(chart, chart.Notes.Single(n => n.StartTicks == Ms(milliseconds) && n.Key == lane).Sound);

        private static (long, string, float)[] Background(OrtmChart chart) =>
            chart.BackgroundSounds
                .Select(b => (b.TimeTicks, chart.Sounds.Single(s => s.Id == b.SoundId).Name, b.Volume))
                .ToArray();

        // At 120 BPM a measure is 2,000 ms. Lane 0 is the scratch, so channel 11 is lane 1.
        private const string Keys =
            "#BPM 120\n#LNOBJ ZZ\n#STOP01 48\n"
            + "#WAV01 kick.wav\n#WAV02 snare.ogg\n#WAV03 ride.wav\n#WAV0A Bass.wav\n#WAVZZ marker.wav\n#WAV05 unused.wav\n";

        [Test]
        public void EveryNoteKeepsItsSound()
        {
            // Two notes, one of them with no definition; a hold closed by #LNOBJ; a mine.
            var chart = Measure(Keys + "#00011:0102\n#00112:0Q00\n#00213:0300ZZ00\n#002D4:01000000\n");

            Assert.Multiple(() =>
            {
                Assert.That(SoundAt(chart, 0, 1), Is.EqualTo(("kick.wav", (string?)null)));
                Assert.That(SoundAt(chart, 1000, 1), Is.EqualTo(("snare.ogg", (string?)null)));
                Assert.That(chart.Notes.Single(n => n.Key == 2).Sound, Is.Null);
                Assert.That(chart.Notes.Single(n => n.Kind == OrtmNoteKind.Hold).EndTicks, Is.EqualTo(Ms(5000)));
                Assert.That(SoundAt(chart, 4000, 3), Is.EqualTo(("ride.wav", (string?)null)));
                Assert.That(chart.Notes.Single(n => n.Kind == OrtmNoteKind.Mine).Sound, Is.Null);
                Assert.That(chart.Sounds, Is.EqualTo(new[]
                {
                    new ChartSound(1, "kick.wav"), new ChartSound(2, "snare.ogg"), new ChartSound(3, "ride.wav")
                }));
                Assert.That(chart.BackgroundSounds, Is.Empty);
            });
        }

        [Test]
        public void ALongNoteKeepsTheSoundOfItsEndOnlyWhenItIsAnother()
        {
            var chart = Measure(Keys + "#00051:0101\n#00052:010A\n#00053:000001Q0\n#00054:00Q00001\n");

            Assert.Multiple(() =>
            {
                Assert.That(SoundAt(chart, 0, 1), Is.EqualTo(("kick.wav", (string?)null)), "same sound at both ends");
                Assert.That(SoundAt(chart, 0, 2), Is.EqualTo(("kick.wav", "Bass.wav")));
                Assert.That(SoundAt(chart, 1000, 3), Is.EqualTo(("kick.wav", (string?)null)), "end without a definition");
                Assert.That(SoundAt(chart, 500, 4), Is.EqualTo(((string?)null, "kick.wav")), "start without a definition");
                Assert.That(chart.Notes.Select(n => n.Kind), Is.All.EqualTo(OrtmNoteKind.Hold));
            });
        }

        [Test]
        public void EveryBackgroundSoundKeepsItsTime()
        {
            // Twelve in one measure, a second layer on the same measure, and one beside a note after a stop.
            var chart = Measure(Keys + "#00001:010101010101010101010101\n#00001:02\n#00009:00010000\n#00101:0003\n#00111:0001\n");

            var expected = new List<(long, string, float)> { (0, "kick.wav", 1f), (0, "snare.ogg", 1f) };
            for (int i = 1; i < 12; i++)
            {
                // The stop of one beat, 500 ms, begins at 500 ms: later sounds come that much later.
                double at = 2000.0 * i / 12;
                expected.Add((Ms(at > 500 ? at + 500 : at), "kick.wav", 1f));
            }
            expected.Add((Ms(3500), "ride.wav", 1f));

            var background = Background(chart);
            Assert.That(background.Select(b => b.Item2), Is.EqualTo(expected.Select(b => b.Item2)));
            Assert.That(background.Select(b => b.Item1), Is.EqualTo(expected.Select(b => b.Item1)).Within(1));
            Assert.That(chart.Notes.Single().StartTicks, Is.EqualTo(chart.BackgroundSounds[^1].TimeTicks));
        }

        [TestCase("#VOLWAV 80\n", 0.8f, TestName = "a percentage")]
        [TestCase("#VOLWAV 150\n", 1.5f, TestName = "louder than the files")]
        [TestCase("#VOLWAV 0\n", 1f, TestName = "nothing is not a volume")]
        [TestCase("#VOLWAV 400\n", 1f, TestName = "past twice the files is ignored")]
        public void VolWavSetsTheVolumeOfEverySound(string header, float volume)
        {
            var chart = Measure(Keys + header + "#00001:02\n#00051:010A\n");

            Assert.That(chart.BackgroundSounds.Single().Volume, Is.EqualTo(volume));
            Assert.That(chart.Notes.Single().Sound!.Volume, Is.EqualTo(volume));
            Assert.That(chart.Notes.Single().Sound!.EndVolume, Is.EqualTo(volume));
        }

        [Test]
        public void Base62TellsTwoCasesApartAndBase36DoesNot()
        {
            const string body = "#WAVaa lower.wav\n#WAVAA upper.wav\n#00011:aaAA\n#00001:aa\n";

            // #BASE may come after the definitions it governs.
            var sixtyTwo = Measure("#BPM 120\n" + body + "#BASE 62\n");
            var thirtySix = Measure("#BPM 120\n" + body);

            Assert.Multiple(() =>
            {
                Assert.That(SoundAt(sixtyTwo, 0, 1), Is.EqualTo(("lower.wav", (string?)null)));
                Assert.That(SoundAt(sixtyTwo, 1000, 1), Is.EqualTo(("upper.wav", (string?)null)));
                Assert.That(Background(sixtyTwo).Single().Item2, Is.EqualTo("lower.wav"));
                Assert.That(sixtyTwo.Sounds.Select(s => s.Id), Is.EqualTo(new[] { 10 * 62 + 10, 36 * 62 + 36 }));
                // The later of the two definitions is the one id there is.
                Assert.That(thirtySix.Sounds, Is.EqualTo(new[] { new ChartSound(10 * 36 + 10, "upper.wav") }));
                Assert.That(thirtySix.Notes.Select(n => n.Sound!.SoundId), Is.All.EqualTo(10 * 36 + 10));
            });
        }

        [Test]
        public void ANoteOfALaneTheChartDoesNotHaveSoundsInTheBackground()
        {
            // A pedal note and a pedal long note, a few second-player notes, and an invisible note.
            var chart = Measure(Keys + "#00011:0100\n#00117:0002\n#00257:030A\n#00321:01\n#00431:0A\n");

            Assert.Multiple(() =>
            {
                Assert.That(chart.KeyCount, Is.EqualTo(8));
                Assert.That(chart.Notes, Has.Count.EqualTo(1));
                Assert.That(Background(chart), Is.EqualTo(new[]
                {
                    (Ms(3000), "snare.ogg", 1f), (Ms(4000), "ride.wav", 1f), (Ms(5000), "Bass.wav", 1f), (Ms(6000), "kick.wav", 1f)
                }));
            });
        }

        [Test]
        public void ButtonChartsKeepTheSoundsOfTheirNinthButtonsAndStrays()
        {
            var chart = Measure("#BPM 120\n#WAV01 a.wav\n#WAV02 b.wav\n#00011:01\n#00025:0001\n#00016:0002\n", ".pms");

            Assert.Multiple(() =>
            {
                Assert.That(chart.KeyCount, Is.EqualTo(9));
                Assert.That(SoundAt(chart, 1000, 8), Is.EqualTo(("a.wav", (string?)null)));
                Assert.That(Background(chart), Is.EqualTo(new[] { (Ms(1000), "b.wav", 1f) }));
            });
        }

        [Test]
        public void ASoundDefinedInABranchThatIsNotTakenIsNotTheChartsSound()
        {
            var chart = Measure(Keys + "#RANDOM 2\n#IF 2\n#WAV01 other.wav\n#00001:02\n#ENDIF\n#ENDRANDOM\n#00011:01\n");

            Assert.That(SoundAt(chart, 0, 1), Is.EqualTo(("kick.wav", (string?)null)));
            Assert.That(chart.BackgroundSounds, Is.Empty);
        }

        [Test]
        public void TheEndSoundOfALongNoteWithoutLengthStillPlays()
        {
            var chart = Measure(Keys + "#00051:01\n#00051:0A\n");

            Assert.That(chart.Notes.Single().Kind, Is.EqualTo(OrtmNoteKind.Tap));
            Assert.That(SoundAt(chart, 0, 1), Is.EqualTo(("kick.wav", (string?)null)));
            Assert.That(Background(chart), Is.EqualTo(new[] { (0L, "Bass.wav", 1f) }));
        }

        [Test]
        public void TheSongOfAOneFileChartIsNotAlsoOneOfItsSounds()
        {
            var chart = Measure("#BPM 120\n#WAV01 song.ogg\n#00001:01\n#00011:ZZ\n");
            string folder = Folder("one-file", ("chart.bms", "#BPM 120\n#WAV01 song.ogg\n#00001:01\n#00011:ZZ\n"), ("song.ogg", "x"));
            var mounted = new MeasureChartImporter().ImportDirectory(folder);

            // Without the file there is no music, and the sound stays one the chart asks for.
            Assert.That(chart.BackgroundSounds, Has.Count.EqualTo(1));
            Assert.That(mounted.Map!.Charts[0].PlaysNoMusic, Is.False);
            Assert.That(mounted.Map.Charts[0].Sounds, Is.Empty);
            Assert.That(mounted.Map.Charts[0].BackgroundSounds, Is.Empty);
        }

        private static string ManiaSong(string audio, string note) =>
            "osu file format v14\n\n[General]\nAudioFilename: " + audio + "\nMode: 3\n\n[Difficulty]\nCircleSize:4\n\n"
            + "[TimingPoints]\n0,500\n\n[HitObjects]\n64,192,1000,1,0," + note + "\n";

        // The set plays the first chart's song, which the second one, made of its own sounds, must not have over them.
        [Test]
        public void AChartSaysWhenTheMusicOfItsSetIsNotItsOwn()
        {
            string folder = Folder("shared",
                ("a.osu", ManiaSong("song.mp3", "0:0:0:0:")), ("b.osu", ManiaSong("virtual", "0:0:0:70:kick.wav")),
                ("c.osu", ManiaSong("song.mp3", "0:0:0:70:kick.wav")), ("song.mp3", "x"), ("kick.wav", "x"));

            var set = RtmParser.LoadFromExternalFolder(folder)!;

            Assert.That(set.AudioFilePath, Is.EqualTo(Path.Combine(folder, "song.mp3")));
            foreach (var difficulty in set.Difficulties) Assert.That(RtmParser.LoadDifficulty(difficulty), Is.True);
            Assert.That(set.Difficulties.Select(d => d.PlaysNoMusic), Is.EqualTo(new[] { false, true, false }));
            Assert.That(VsrgChartTransforms.Apply(set.Difficulties[1], new VsrgTransformOptions { Mirror = true }).PlaysNoMusic, Is.True);
        }

        [Test]
        public void AMeasureChartOfSoundsSaysItPlaysNoMusic()
        {
            Assert.That(Loaded(Playable).PlaysNoMusic, Is.True);
            Assert.That(Loaded("#BPM 120\n#00011:01\n").PlaysNoMusic, Is.False);
        }

        private static string ManiaText(string timing, string hitObjects, string events = "", string general = "") =>
            "osu file format v14\n\n[General]\nAudioFilename: virtual\nMode: 3\n" + general + "\n"
            + "[Metadata]\nTitle:Made Up\nArtist:Made Up\nCreator:Made Up\nVersion:4K\n\n"
            + "[Difficulty]\nCircleSize:4\nOverallDifficulty:8\n\n[Events]\n" + events
            + "\n[TimingPoints]\n" + timing + "\n\n[HitObjects]\n" + hitObjects + "\n";

        [Test]
        public void ManiaNotesKeepTheFileAndVolumeOfTheirExtras()
        {
            var chart = Mania(ManiaText(
                "0,500,4,1,0,60,1,0\n2000,-100,4,1,0,30,0,0",
                "64,192,1000,1,0,0:0:0:70:kick.wav\n"
                // A volume of 0 takes the section's, which starts up to 5 ms after the note.
                + "192,192,1994,1,0,0:0:0:0:kick.wav\n"
                + "320,192,1996,5,0,1:2:3:0:Snare.wav\n"
                // A sound chosen by sample set and number, here number 3, is not read.
                + "448,192,1000,1,14,1:2:3:80:\n"
                + "64,192,1500,1,0\n"
                // A hold's end time comes first, and its end decides the section.
                + "192,192,1500,128,0,2500:0:0:0:0:ride.wav\n"
                + "320,192,1500,128,0,1600:0:0:0:45:ride.wav\n"));

            (string?, float)? At(double time, int lane)
            {
                var sound = chart.Notes.Single(n => n.StartTicks == Ms(time) && n.Key == lane).Sound;
                return sound == null ? null : (Names(chart, sound).Start, sound.Volume);
            }

            Assert.Multiple(() =>
            {
                Assert.That(At(1000, 0), Is.EqualTo(("kick.wav", 0.7f)));
                Assert.That(At(1994, 1), Is.EqualTo(("kick.wav", 0.6f)));
                Assert.That(At(1996, 2), Is.EqualTo(("Snare.wav", 0.3f)));
                Assert.That(At(1000, 3), Is.Null);
                Assert.That(At(1500, 0), Is.Null);
                Assert.That(At(1500, 1), Is.EqualTo(("ride.wav", 0.3f)));
                Assert.That(At(1500, 2), Is.EqualTo(("ride.wav", 0.45f)));
                Assert.That(chart.Notes.Select(n => n.Sound?.EndSoundId ?? 0), Is.All.Zero);
                Assert.That(chart.Sounds.Select(s => s.Name), Is.EquivalentTo(new[] { "kick.wav", "Snare.wav", "ride.wav" }));
                Assert.That(chart.Sounds.Select(s => s.Id), Is.EqualTo(new[] { 1, 2, 3 }));
            });
        }

        [Test]
        public void ManiaSampleEventsAreBackgroundSounds()
        {
            var chart = Mania(ManiaText(
                "0,500,4,1,0,100,1,0", "64,192,1000,1,0,0:0:0:70:kick.wav",
                "0,0,\"cover.jpg\",0,0\nSample,2000,0,\"sb\\loop.wav\",50\n5,-20,3,kick.wav\n"
                + "Sample,100,1,\"fail.wav\",100\nSample,200,Fail,\"fail.wav\"\nSample,300,0,\"mute.wav\",0\nSample,400,Pass,\"pass.wav\"\n"));

            Assert.That(Background(chart), Is.EqualTo(new[]
            {
                (Ms(-20), "kick.wav", 1f), (Ms(400), "pass.wav", 1f), (Ms(2000), "sb\\loop.wav", 0.5f)
            }));
            Assert.That(chart.Notes.Single().Sound!.SoundId, Is.EqualTo(chart.BackgroundSounds[0].SoundId));
        }

        // osu! reads a path written with doubled backslashes as one written with single ones.
        [Test]
        public void ADoubledBackslashInASamplePathIsOneSeparator()
        {
            var chart = Mania(ManiaText("0,500,4,1,0,100,1,0", "64,192,1000,1,0,0:0:0:0:", "Sample,0,0,\"sb\\\\loop.wav\"\n"));
            string folder = Folder("backslashes", ("sb/loop.wav", "loop bytes"));

            Assert.That(chart.Sounds.Select(s => s.Name), Is.EqualTo(new[] { "sb\\loop.wav" }));
            using var sounds = new ChartSoundFiles(new BeatmapSet { FolderPath = folder });
            Assert.That(Read(sounds, chart.Sounds[0].Name),
                Is.EqualTo(Encoding.UTF8.GetBytes("loop bytes")));
        }

        [Test]
        public void ASampleVolumeOfTheChartStandsForSectionsThatWriteNone()
        {
            var chart = Mania(ManiaText(
                "0,500,4", "64,192,1000,1,0,0:0:0:0:kick.wav", general: "SampleVolume: 40\n"));

            Assert.That(chart.Notes.Single().Sound!.Volume, Is.EqualTo(0.4f));
        }

        private static void AssertSameSounds(BeatmapDifficulty loaded, OrtmChart read)
        {
            Assert.Multiple(() =>
            {
                Assert.That(loaded.Sounds, Is.Not.Empty.And.EqualTo(read.Sounds));
                Assert.That(loaded.BackgroundSounds, Is.Not.Empty.And.EqualTo(read.BackgroundSounds));
                Assert.That(loaded.Notes.Select(n => n.Sound), Is.EqualTo(read.Notes.Select(n => n.Sound)));
                Assert.That(loaded.Notes.Select(n => n.Sound), Has.Some.Not.Null);
            });
        }

        private const string Playable = Keys + "#00001:01\n#00101:02\n#00011:0102\n#00052:010A\n";

        [Test]
        public void ASongFolderInTheLibraryGivesTheSoundsOfItsFiles()
        {
            string folder = Folder("library",
                ("a.bme", "#SUBTITLE First\n" + Playable),
                // The same notes, and so the same identity, under other sounds.
                ("b.bme", "#SUBTITLE Second\n" + Playable.Replace("kick.wav", "other.wav")));
            var direct = new MeasureChartImporter().ImportDirectory(folder).Map!;
            var set = RtmParser.LoadFromExternalFolder(folder)!;
            Assert.That(set.Difficulties[1].ChartHash, Is.EqualTo(set.Difficulties[0].ChartHash));

            for (int i = 0; i < 2; i++)
            {
                var difficulty = set.Difficulties[i];
                Assert.That(difficulty.IsLoaded, Is.False);
                Assert.That(difficulty.Sounds, Is.Empty);
                Assert.That(RtmParser.LoadDifficulty(difficulty), Is.True);
                AssertSameSounds(difficulty, direct.Charts[i]);
            }
        }

        private string Archive(string name, params (string Name, string Text)[] files)
        {
            string path = Path.Combine(root, name);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (var (file, text) in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry(file).Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
            return path;
        }

        [Test]
        public void AnArchiveInTheLibraryGivesTheSoundsOfItsFiles()
        {
            string text = ManiaText("0,500,4,1,0,100,1,0", "64,192,1000,1,0,0:0:0:70:kick.wav", "Sample,0,0,\"loop.wav\"\n");
            string archive = Archive("keyed.osz", ("chart.osu", text), ("KICK.ogg", "kick bytes"), ("sb/loop.wav", "loop bytes"));
            var set = RtmParser.ReadArchive(archive)!;
            var difficulty = set.Difficulties.Single();

            Assert.That(RtmParser.LoadDifficulty(difficulty), Is.True);

            AssertSameSounds(difficulty, new ManiaChartImporter().ImportFile(archive).Map!.Charts[0]);
            using var files = new ChartSoundFiles(set);
            Assert.That(Read(files, "kick.wav"), Is.EqualTo(Encoding.UTF8.GetBytes("kick bytes")));
            Assert.That(Read(files, "sb\\Loop.wav"), Is.EqualTo(Encoding.UTF8.GetBytes("loop bytes")));
            Assert.That(Read(files, "gone.wav"), Is.Null);
            Assert.That(Read(files, "../keyed.osz"), Is.Null);
        }

        private static string Keyed(string sounds) =>
            ManiaText("0,500,4,1,0,100,1,0", "64,192,1000,1,0,0:0:0:70:kick.wav", sounds);

        /// <summary>The bytes behind each sound of each difficulty of an archive, as text.</summary>
        private static string[][] SoundsOf(string archive)
        {
            var set = RtmParser.ReadArchive(archive)!;
            using var files = new ChartSoundFiles(set);
            return set.Difficulties.Select(difficulty =>
            {
                Assert.That(RtmParser.LoadDifficulty(difficulty), Is.True);
                return difficulty.Sounds
                    .Select(sound => files.Read(sound) is { } bytes ? Encoding.UTF8.GetString(bytes) : "none")
                    .ToArray();
            }).ToArray();
        }

        // As a zipped folder comes, from a Mac: the song one level down, with the system's own files beside it.
        [Test]
        public void AnArchiveOfAFolderGivesTheSoundsOfTheSongInIt()
        {
            string archive = Archive("folder.osz",
                ("Song/chart.osu", Keyed("Sample,0,0,\"sb/loop.wav\"\n")), ("Song/kick.wav", "kick bytes"),
                ("Song/sb/loop.wav", "loop bytes"), ("__MACOSX/Song/._kick.wav", "resource fork"), ("readme.txt", "hello"));

            Assert.That(SoundsOf(archive).Single(), Is.EquivalentTo(new[] { "kick bytes", "loop bytes" }));
        }

        [Test]
        public void EachChartOfAnArchiveReadsTheSoundsBesideIt()
        {
            string archive = Archive("two.osz",
                ("One/a.osu", Keyed("")), ("One/kick.wav", "the first"),
                ("Two/b.osu", Keyed("")), ("Two/kick.wav", "the second"),
                ("root.osu", Keyed("")), ("kick.wav", "the root's"));

            Assert.That(SoundsOf(archive), Is.EqualTo(new[]
            {
                new[] { "the first" }, new[] { "the root's" }, new[] { "the second" }
            }));
        }

        [Test]
        public void ASoundIsReadWhateverItsCaseAndAudioExtension()
        {
            Folder("outside", ("secret.wav", "not of this song"));
            string folder = Folder("song", ("chart.bms", Playable), ("Kick.OGG", "kick bytes"), ("Sounds/Snare.wav", "snare bytes"));
            var set = new BeatmapSet { FolderPath = folder };
            using var files = new ChartSoundFiles(set);

            // A file added after the reader was made is still found: nothing is listed before the first read.
            File.WriteAllText(Path.Combine(folder, "late.wav"), "late bytes");

            Assert.Multiple(() =>
            {
                Assert.That(Read(files, "kick.wav"), Is.EqualTo(Encoding.UTF8.GetBytes("kick bytes")));
                Assert.That(Read(files, "sounds\\snare.ogg"), Is.EqualTo(Encoding.UTF8.GetBytes("snare bytes")));
                Assert.That(Read(files, "late.wav"), Is.EqualTo(Encoding.UTF8.GetBytes("late bytes")));
                Assert.That(Read(files, "ride.wav"), Is.Null);
                Assert.That(Read(files, "../outside/secret.wav"), Is.Null);
                Assert.That(Read(files, ""), Is.Null);
                using var package = new ChartSoundFiles(new BeatmapSet { ArchivePath = Path.Combine(root, "map.ortm") });
                Assert.That(Read(package, "kick.wav"), Is.Null);
            });
        }

        private BeatmapDifficulty Loaded(string text)
        {
            var set = RtmParser.LoadFromExternalFolder(Folder(Guid.NewGuid().ToString("N"), ("chart.bme", text)), loadNotes: true)!;
            return set.Difficulties.Single();
        }

        [Test]
        public void AChartIsFoundByItsIdentityWhenItsFolderHasChanged()
        {
            string folder = Folder("changed", ("b.bme", "#SUBTITLE Wanted\n" + Playable));
            var set = RtmParser.LoadFromExternalFolder(folder)!;

            // A file added since the scan now takes the chart's place in the folder.
            File.WriteAllText(Path.Combine(folder, "a.bme"), "#SUBTITLE New\n" + Keys + "#00011:03\n");

            var loaded = RtmParser.ReadDetached(set.Difficulties.Single())!;
            Assert.That(loaded.Name, Is.EqualTo("Wanted"));
        }

        // A file that goes away or breaks is an error of that sound, not "there is no such sound".
        [Test]
        public void ASoundOfAVanishedOrDamagedArchiveCannotBeRead()
        {
            string archive = Archive("gone.osz", ("kick.wav", "kick bytes"));
            using var files = new ChartSoundFiles(new BeatmapSet { ArchivePath = archive });

            File.WriteAllText(archive, "not an archive");
            Assert.Throws<InvalidDataException>(() => Read(files, "kick.wav"));
            File.Delete(archive);
            Assert.Throws<FileNotFoundException>(() => Read(files, "kick.wav"));
        }

        [Test]
        public void AChartsSoundsComeFromOneOpenedArchive()
        {
            string archive = Archive("held.osz", ("kick.wav", "kick bytes"), ("snare.wav", "snare bytes"));
            using var files = new ChartSoundFiles(new BeatmapSet { ArchivePath = archive });
            Assert.That(Read(files, "kick.wav"), Is.Not.Null);

            // Another program may delete the song while its sounds are still being read.
            File.Delete(archive);

            Assert.That(Read(files, "snare.wav"), Is.EqualTo(Encoding.UTF8.GetBytes("snare bytes")));
        }

        [Test]
        public void ASoundFileThatVanishesAfterItWasListedCannotBeRead()
        {
            string folder = Folder("vanishes", ("kick.wav", "kick bytes"), ("snare.wav", "snare bytes"));
            using var files = new ChartSoundFiles(new BeatmapSet { FolderPath = folder });
            Assert.That(Read(files, "kick.wav"), Is.Not.Null);

            File.Delete(Path.Combine(folder, "snare.wav"));

            Assert.Throws<FileNotFoundException>(() => Read(files, "snare.wav"));
        }

        [TestCase(false, TestName = "a song folder is read from many threads at once")]
        [TestCase(true, TestName = "an archive is read from many threads at once")]
        public void SoundsAreReadFromManyThreadsAtOnce(bool packed)
        {
            var sounds = Enumerable.Range(0, 64)
                .Select(i => (Name: $"Sub{i % 8}/sound{i}.wav", Text: $"bytes {i}"))
                .ToArray();
            string folder = Folder("parallel", sounds);
            var set = packed
                ? new BeatmapSet { ArchivePath = Archive("parallel.osz", sounds) }
                : new BeatmapSet { FolderPath = folder };

            for (int round = 0; round < 20; round++)
            {
                using var files = new ChartSoundFiles(set);
                var read = new string[sounds.Length];
                Parallel.For(0, sounds.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 },
                    i => read[i] = Encoding.UTF8.GetString(Read(files, sounds[i].Name)!));
                Assert.That(read, Is.EqualTo(sounds.Select(s => s.Text)));
            }
        }
    }
}
