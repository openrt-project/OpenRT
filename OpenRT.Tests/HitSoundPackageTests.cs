using System.IO.Compression;
using System.Text;
using System.Text.Json;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay;
using OpenRT.Library;
using OpenRT.Storage;
using OpenRT.Tests.Library;
using static OpenRT.Tests.HitSoundTestKit;

namespace OpenRT.Tests
{
    /// <summary>A map's hit sound files on the way from a Rhythm Typer map to a .ortm and back.</summary>
    [TestFixture]
    public class HitSoundPackageTests
    {
        private string root = "";

        [SetUp]
        public void SetUp() => root = Path.Combine(Path.GetTempPath(), "openrt-hit-packages-" + Guid.NewGuid().ToString("N"));

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        [Test]
        public void AConvertedMapKeepsItsHitSoundFilesAndItsChart()
        {
            var sounds = new Dictionary<string, byte[]>
            {
                ["hitsounds/soft-hitclap.wav"] = Tone(880),
                ["hitsounds/deeper/soft-hitnormal3.wav"] = Tone(440),
                ["hitsounds/notes.txt"] = new byte[] { 1 },
            };
            string[] notes = { Tap(1000, """{"sampleSet":"soft","volume":50,"index":3,"sounds":{"hitnormal":true,"hitclap":true}}"""), Hold(2000, 3000, DrumHold) };
            string rtm = Write(root, notes, true, sounds, "With", inside: "map/");
            string without = Write(root, notes, false, name: "Without");
            string ortm = Path.Combine(root, "converted.ortm");
            string plainOrtm = Path.Combine(root, "plain.ortm");

            OrtmConvertResult converted = OrtmConverter.ConvertRtmToOrtm(rtm, ortm);
            OrtmConvertResult plain = OrtmConverter.ConvertRtmToOrtm(without, plainOrtm);

            Assert.That(converted.Succeeded && plain.Succeeded, Is.True);
            Assert.That(HitSoundEntries(ortm), Is.EqualTo(new[] { "hitsounds/soft-hitclap.wav", "hitsounds/soft-hitnormal3.wav" }));
            Assert.That(converted.Map!.Charts[0].ChartHash, Is.EqualTo(plain.Map!.Charts[0].ChartHash), "sounds are no part of the chart");

            BeatmapSet set = Read(ortm);
            Assert.That(set.Meta.HasCustomHitsounds, Is.True);
            Assert.That(Read(plainOrtm).Meta.HasCustomHitsounds, Is.False);
            HitSoundPlan plan = HitSoundPlan.Of(set.Difficulties[0], set.Meta.HasCustomHitsounds)!;
            Assert.That(plan.Names, Does.Contain("soft-hitnormal3"), "the variant survives the package");
            using (HitSoundSources sources = HitSoundSources.Open(set, plan))
            {
                Assert.That(sources.Sources.Select(s => s.Read()!.Length), Is.EquivalentTo(new[] { Tone(880).Length, Tone(440).Length }));
            }

            string back = Path.Combine(root, "back.rtm");
            Assert.That(OrtmConverter.ExportOrtmToRtm(ortm, back).Succeeded, Is.True);
            BeatmapSet exported = Read(back);
            Assert.That(exported.Meta.HasCustomHitsounds, Is.True);
            Assert.That(HitSoundEntries(back), Is.EqualTo(HitSoundEntries(ortm)));
            Assert.That(exported.Difficulties[0].Notes[0].Hitsound!.Index, Is.EqualTo(3));
        }

        [Test]
        public void ADamagedHitSoundDoesNotKeepAMapFromBeingConverted()
        {
            var files = new Dictionary<string, byte[]>
            {
                ["hitsounds/soft-hitclap.wav"] = Tone(880),
                ["hitsounds/soft-hitnormal.wav"] = Tone(440),
            };
            string rtm = Write(root, new[] { Tap(1000, Clap) }, true, files);
            ZipDamage.BreakData(rtm, "hitsounds/soft-hitclap.wav");
            string ortm = Path.Combine(root, "converted.ortm");

            OrtmConvertResult converted = OrtmConverter.ConvertRtmToOrtm(rtm, ortm);

            Assert.That(converted.Succeeded, Is.True);
            Assert.That(converted.Warnings.Select(w => w.Code), Does.Contain("ERR_ORTM_HITSOUND_DAMAGED"));
            Assert.That(HitSoundEntries(ortm), Is.EqualTo(new[] { "hitsounds/soft-hitnormal.wav" }));
        }

        [Test]
        public void ASongKeptAmongTheHitSoundsIsNoHitSound()
        {
            // Over the limit of a hit sound, under the one of a song.
            var files = new Dictionary<string, byte[]> { ["hitsounds/song.wav"] = new byte[HitSoundFiles.MaxFileBytes + 1] };
            string rtm = Write(root, new[] { Tap(1000, Clap) }, false, files);
            using (var zip = ZipFile.Open(rtm, ZipArchiveMode.Update))
            {
                ZipArchiveEntry meta = zip.GetEntry("meta.json")!;
                string text;
                using (var reader = new StreamReader(meta.Open())) text = reader.ReadToEnd();
                meta.Delete();
                using var writer = new StreamWriter(zip.CreateEntry("meta.json").Open());
                writer.Write(text.Replace("\"audio.wav\"", "\"hitsounds/song.wav\""));
            }
            string ortm = Path.Combine(root, "converted.ortm");

            OrtmConvertResult converted = OrtmConverter.ConvertRtmToOrtm(rtm, ortm);

            Assert.That((converted.Succeeded, converted.Map?.Audio), Is.EqualTo((true, "hitsounds/song.wav")));
            Assert.That(HitSoundEntries(ortm), Is.EqualTo(new[] { "hitsounds/song.wav" }));
            Assert.That(Read(ortm).Meta.HasCustomHitsounds, Is.False, "the map brings no hit sounds");
        }

        [Test]
        public void ANoteWithoutAHitSoundSoundsTheSameAfterAnExport()
        {
            var files = new Dictionary<string, byte[]>
            {
                ["hitsounds/normal-hitnormal.wav"] = Tone(440),
                ["hitsounds/normal-sliderslide.wav"] = Tone(220),
            };
            string rtm = Write(root, new[] { Tap(1000, null), Hold(2000, 3000, null) }, true, files);
            string ortm = Path.Combine(root, "converted.ortm"), back = Path.Combine(root, "back.rtm");
            List<string> played = Played(rtm, out _);
            Assert.That(played[0], Is.EqualTo("note 0: default 1"), "the note chooses nothing, so the game's own hit sound");

            Assert.That(OrtmConverter.ConvertRtmToOrtm(rtm, ortm).Succeeded, Is.True);
            Assert.That(OrtmConverter.ExportOrtmToRtm(ortm, back).Succeeded, Is.True);

            Assert.That(Played(ortm, out _), Is.EqualTo(played));
            Assert.That(Played(back, out _), Is.EqualTo(played));
        }

        [Test]
        public void EveryNoteSoundsTheSameInAPackageAndAfterAnExport()
        {
            const int maps = 60;
            int withFiles = 0;
            for (int seed = 0; seed < maps; seed++)
            {
                var random = new Random(seed);
                string folder = Path.Combine(root, "map" + seed);
                string rtm = Write(folder, InventedNotes(random), random.Next(5) != 0, InventedFiles(random), inside: seed % 4 == 0 ? "map/" : "");
                string ortm = Path.Combine(folder, "converted.ortm"), back = Path.Combine(folder, "back.rtm");
                List<string> played = Played(rtm, out int files);
                if (files > 0) withFiles++;

                Assert.That(OrtmConverter.ConvertRtmToOrtm(rtm, ortm).Succeeded, Is.True, $"map {seed} converts");
                Assert.That(Played(ortm, out _), Is.EqualTo(played), $"map {seed} as a package");
                Assert.That(OrtmConverter.ExportOrtmToRtm(ortm, back).Succeeded, Is.True, $"map {seed} is exported");
                Assert.That(Played(back, out _), Is.EqualTo(played), $"map {seed} after an export");
            }
            Assert.That(withFiles, Is.GreaterThan(maps / 2), "most of the maps are heard through files of their own");
        }

        // Taps, catches and holds, a third of them without a hit sound.
        private static List<string> InventedNotes(Random random)
        {
            string Sounds() => "\"sounds\":{" + string.Join(",", HitSoundFiles.Sounds.Select(
                sound => $"\"{sound}\":{(random.Next(2) == 0 ? "true" : "false")}")) + "}";
            string Volume() => $"\"volume\":{random.Next(0, 5) * 25}";
            var notes = new List<string>();
            for (int i = random.Next(3, 20); i > 0; i--)
            {
                bool hold = random.Next(3) == 0;
                string? hitsound = null;
                if (random.Next(3) != 0)
                {
                    string set = $"\"sampleSet\":\"{Pick(random, HitSoundFiles.Sets)}\",\"index\":{random.Next(0, 3)}";
                    string rest = !hold ? Volume() + "," + Sounds()
                        : "\"start\":{" + Volume() + "," + Sounds() + "},"
                            + "\"hold\":{" + Volume() + $",\"loop\":\"{Pick(random, HitSoundFiles.Sets)}\"" + "},"
                            + "\"end\":{" + Volume() + "," + Sounds() + "}";
                    hitsound = "{" + set + "," + rest + "}";
                }
                string note = hold ? Hold(i * 1000, i * 1000 + 400, hitsound) : Tap(i * 1000, hitsound);
                notes.Add(random.Next(5) == 0 ? note.Replace("\"type\":\"tap\"", "\"type\":\"catch\"") : note);
            }
            return notes;
        }

        // Each file has a size of its own, so that one can be told from another with the same name.
        private static Dictionary<string, byte[]> InventedFiles(Random random)
        {
            var files = new Dictionary<string, byte[]>();
            for (int i = random.Next(0, 30); i > 0; i--)
            {
                string sound = random.Next(5) == 0 ? HitSoundFiles.Loop : Pick(random, HitSoundFiles.Sounds) + Pick(random, new[] { "", "", "1", "2" });
                string folder = Pick(random, new[] { "", "", "deeper/" });
                files[$"hitsounds/{folder}{Pick(random, HitSoundFiles.Sets)}-{sound}{Pick(random, new[] { ".wav", ".wav", ".ogg", ".mp3" })}"] = new byte[200 + i];
            }
            return files;
        }

        private static string Pick(Random random, IReadOnlyList<string> choices) => choices[random.Next(choices.Count)];

        [Test]
        public void APackageWithADamagedHitSoundIsExportedWithoutIt()
        {
            var files = new Dictionary<string, byte[]>
            {
                ["hitsounds/soft-hitclap.wav"] = Tone(880),
                ["hitsounds/soft-hitnormal.wav"] = Tone(440),
            };
            string ortm = Path.Combine(root, "converted.ortm"), back = Path.Combine(root, "back.rtm");
            Assert.That(OrtmConverter.ConvertRtmToOrtm(Write(root, new[] { Tap(1000, Clap) }, true, files), ortm).Succeeded, Is.True);
            ZipDamage.BreakData(ortm, "hitsounds/soft-hitclap.wav");

            OrtmConvertResult exported = OrtmConverter.ExportOrtmToRtm(ortm, back);

            Assert.That(exported.Succeeded, Is.True, string.Join("; ", exported.Errors.Select(e => e.Message)));
            Assert.That(exported.Warnings.Select(w => w.Code), Does.Contain("ERR_ORTM_HITSOUND_DAMAGED"));
            Assert.That(HitSoundEntries(back), Is.EqualTo(new[] { "hitsounds/soft-hitnormal.wav" }));
            Assert.That(Read(back).Meta.HasCustomHitsounds, Is.True, "the other one is there");
        }

        [Test]
        public void APackageWhoseHitSoundsAreAllDamagedIsExportedAsAMapWithoutAny()
        {
            var files = new Dictionary<string, byte[]> { ["hitsounds/soft-hitclap.wav"] = Tone(880) };
            string ortm = Path.Combine(root, "converted.ortm"), back = Path.Combine(root, "back.rtm");
            Assert.That(OrtmConverter.ConvertRtmToOrtm(Write(root, new[] { Tap(1000, Clap) }, true, files), ortm).Succeeded, Is.True);
            ZipDamage.BreakData(ortm, "hitsounds/soft-hitclap.wav");

            OrtmConvertResult exported = OrtmConverter.ExportOrtmToRtm(ortm, back);

            Assert.That(exported.Succeeded, Is.True, string.Join("; ", exported.Errors.Select(e => e.Message)));
            Assert.That(HitSoundEntries(back), Is.Empty);
            Assert.That(SaysItBringsHitSounds(back), Is.False);
        }

        private const string TapWithoutVolume = """{"sampleSet":"normal","sounds":{"hitnormal":true}}""";

        // Notes that choose at most the plain hit sound, which a map with hit sound files plays in another way.
        private static readonly string[] PlainNotes =
            { Tap(1000, Plain), Tap(2000, TapWithoutVolume), Hold(3000, 4000, null), Hold(5000, 6000, PlainHold), Hold(7000, 8000, Plain) };

        // The map says that it brings hit sounds, and has no file the game takes for one.
        [TestCase(null, 0)]
        [TestCase("hitsounds/Soft-hitclap.wav", 300)]
        [TestCase("hitsounds/soft-hitclap.wav", (int)HitSoundFiles.MaxFileBytes + 1)]
        public void AMapThatSaysItBringsHitSoundsAndHasNoneSoundsLikeOneWithoutAny(string? file, int bytes)
        {
            var files = new Dictionary<string, byte[]>();
            if (file != null) files[file] = new byte[bytes];
            string rtm = Write(root, PlainNotes, true, files);
            string ortm = Path.Combine(root, "converted.ortm"), back = Path.Combine(root, "back.rtm");
            List<string> without = Played(Write(root, PlainNotes, false, name: "Without"), out _);
            Assert.That(without, Is.EqualTo(PlainNotes.Select((_, i) => $"note {i}: default 1")), "nothing at the end of a hold");

            Assert.That(OrtmConverter.ConvertRtmToOrtm(rtm, ortm).Succeeded, Is.True);
            Assert.That(OrtmConverter.ExportOrtmToRtm(ortm, back).Succeeded, Is.True);

            Assert.That(Played(rtm, out _), Is.EqualTo(without), "in place");
            Assert.That(Played(ortm, out _), Is.EqualTo(without), "in the package");
            Assert.That(Played(back, out _), Is.EqualTo(without), "after an export");
        }

        // A library holds many thousand maps, so listing one goes by the names and sizes in the archive it has open. A damaged
        // file shows that nothing is unpacked: it counts like any other.
        [TestCase(false)]
        [TestCase(true)]
        public void AListingOpensAMapOnceAndUnpacksNoHitSound(bool package)
        {
            const string sound = "hitsounds/soft-hitclap.wav";
            string map = Write(root, PlainNotes, true, new Dictionary<string, byte[]> { [sound] = Tone(880) });
            if (package)
            {
                string ortm = Path.Combine(root, "converted.ortm");
                Assert.That(OrtmConverter.ConvertRtmToOrtm(map, ortm).Succeeded, Is.True);
                map = ortm;
            }
            ZipDamage.BreakData(map, sound);

            long before = SongFiles.FilesOpenedOnThisThread;
            BeatmapSet set = RtmParser.ReadArchive(map)!;

            Assert.That(SongFiles.FilesOpenedOnThisThread - before, Is.EqualTo(1));
            Assert.That(set.Meta.HasCustomHitsounds, Is.True);
        }

        [Test]
        public void AMapInAFolderKeepsWhatItSaysAboutHitSounds()
        {
            string says = Write(root, PlainNotes, true, name: "Says"), saysNot = Write(root, PlainNotes, false, name: "SaysNot");

            Assert.That(LoadUnpacked(says, Path.Combine(root, "folders"))!.Meta.HasCustomHitsounds, Is.True);
            Assert.That(LoadUnpacked(saysNot, Path.Combine(root, "folders"))!.Meta.HasCustomHitsounds, Is.False);
        }

        // A map names its files as it likes. Unpacked on Windows, names that differ in case are one file, and "." is the folder
        // itself everywhere. A file and a folder of one name cannot be unpacked at all. Files of the map among themselves are told
        // apart by their exact names.
        [TestCase("meta.json", false)]
        [TestCase("Meta.json", false)]
        [TestCase("Invented-Hard.rtm.json", false)]
        [TestCase("invented-hard.rtm.json", false)]
        [TestCase("./Invented-Hard.rtm.json", false)]
        [TestCase("././META.json", false)]
        [TestCase(".", false)]
        [TestCase("meta.json/cover.png", false)]
        [TestCase("./invented-hard.rtm.json/cover.png", false)]
        [TestCase("pictures/meta.json/cover.png", true)]
        [TestCase("pictures/meta.json", true)]
        [TestCase("Audio.wav", true)]
        public void AnExportKeepsItsOwnFileInsteadOfAPictureOfThatName(string name, bool stays)
        {
            byte[] picture = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
            string ortm = PackageWith(map => map.Backgrounds = new List<string> { name }, (name, picture));
            string back = Path.Combine(root, "back.rtm");

            OrtmConvertResult exported = OrtmConverter.ExportOrtmToRtm(ortm, back);

            Assert.That(exported.Succeeded, Is.True, string.Join("; ", exported.Errors.Select(e => e.Message)));
            using (var zip = ZipFile.OpenRead(back))
            {
                Assert.That(zip.Entries.Select(e => e.FullName), Is.Unique);
                Assert.That(zip.Entries.Count(e => e.Length == picture.Length), Is.EqualTo(stays ? 1 : 0));
            }
            BeatmapSet read = Read(back);
            Assert.That((read.Meta.SongName, read.Difficulties.Single().Name), Is.EqualTo(("Invented", "Hard")));
            Assert.That(LoadUnpacked(back, Path.Combine(root, "folders"))!.Difficulties.Select(d => d.Name), Is.EqualTo(new[] { "Hard" }), "unpacked");
            Assert.That(Played(back, out _), Is.EqualTo(Played(ortm, out _)));
            Assert.That(exported.Warnings.Select(w => w.Code), Is.EqualTo(stays ? Array.Empty<string>() : new[] { "ERR_ORTM_EXPORT_NAME_TAKEN" }));
        }

        // The same holds for the hit sounds and their folder.
        [TestCase("hitsounds", true, false)]
        [TestCase("./HitSounds", true, false)]
        [TestCase("hitsounds/soft-hitclap.wav/cover.png", true, false)]
        [TestCase("hitsounds/./soft-hitclap.wav", true, false)]
        [TestCase("HitSounds/Soft-HitClap.wav", true, false)]
        [TestCase("hitsounds", false, true)]
        [TestCase("hitsounds/soft-hitclap.wav/cover.png", false, true)]
        [TestCase("hitsounds/cover.png", true, true)]
        [TestCase("hitsounds/soft-hitclap.wav.png", true, true)]
        public void AnExportKeepsItsHitSoundsInsteadOfAPictureOfTheirName(string name, bool withHitSound, bool stays)
        {
            const string sound = "hitsounds/soft-hitclap.wav";
            var files = new List<(string, byte[])> { (name, new byte[] { 0x89, 0x50, 0x4E, 0x47 }) };
            if (withHitSound) files.Add((sound, Tone(880)));
            string ortm = PackageWith(map => map.Backgrounds = new List<string> { name }, files.ToArray());
            string back = Path.Combine(root, "back.rtm");

            OrtmConvertResult exported = OrtmConverter.ExportOrtmToRtm(ortm, back);

            using (var zip = ZipFile.OpenRead(back))
            {
                Assert.That(zip.GetEntry(name), stays ? Is.Not.Null : Is.Null);
                Assert.That(zip.GetEntry(sound), withHitSound ? Is.Not.Null : Is.Null);
            }
            Assert.That(LoadUnpacked(back, Path.Combine(root, "folders"))!.Difficulties.Select(d => d.Name), Is.EqualTo(new[] { "Hard" }), "unpacked");
            Assert.That(exported.Warnings.Select(w => w.Code), Is.EqualTo(stays ? Array.Empty<string>() : new[] { "ERR_ORTM_EXPORT_NAME_TAKEN" }));
        }

        // A damaged hit sound is not written, so nothing lies in the folder and its name is free.
        [TestCase(true)]
        [TestCase(false)]
        public void AFileCalledLikeTheFolderStaysWhenNoHitSoundCanBeRead(bool isTheSong)
        {
            const string sound = "hitsounds/soft-hitclap.wav", name = "hitsounds";
            byte[] file = Tone(440);
            string ortm = PackageWith(map =>
            {
                if (isTheSong) map.Audio = name;
                else map.Backgrounds = new List<string> { name };
            }, (name, file), (sound, Tone(880)));
            ZipDamage.BreakData(ortm, sound);
            string back = Path.Combine(root, "back.rtm");

            OrtmConvertResult exported = OrtmConverter.ExportOrtmToRtm(ortm, back);

            using (var zip = ZipFile.OpenRead(back))
            {
                using var kept = new MemoryStream();
                Assert.That(zip.GetEntry(name), Is.Not.Null);
                zip.GetEntry(name)!.Open().CopyTo(kept);
                Assert.That(kept.ToArray(), Is.EqualTo(file));
                Assert.That(zip.GetEntry(sound), Is.Null);
            }
            Assert.That(exported.Warnings.Select(w => w.Code), Is.EqualTo(new[] { "ERR_ORTM_HITSOUND_DAMAGED" }));
            Assert.That(LoadUnpacked(back, Path.Combine(root, "folders"))!.Difficulties.Select(d => d.Name), Is.EqualTo(new[] { "Hard" }), "unpacked");
        }

        // Also one so small that it would be silence as a hit sound.
        [TestCase(true, false)]
        [TestCase(true, true)]
        [TestCase(false, true)]
        public void ASongOrPictureThatIsADamagedHitSoundEndsTheExport(bool isTheSong, bool under100Bytes)
        {
            const string name = "hitsounds/soft-hitclap.wav";
            string ortm = PackageWith(map =>
            {
                if (isTheSong) map.Audio = name;
                else map.Backgrounds = new List<string> { name };
            }, (name, under100Bytes ? new byte[60] : Tone(880)));
            ZipDamage.BreakData(ortm, name);
            string back = Path.Combine(root, "back.rtm");

            Assert.That(OrtmConverter.ExportOrtmToRtm(ortm, back).Succeeded, Is.False);

            Assert.That(File.Exists(back), Is.False);
        }

        [Test]
        public void ASongWithTheNameOfAHitSoundIsExportedOnce()
        {
            const string song = "hitsounds/soft-hitclap.wav";
            string ortm = PackageWith(map => map.Audio = song, (song, Tone(880)));
            string back = Path.Combine(root, "back.rtm");

            Assert.That(OrtmConverter.ExportOrtmToRtm(ortm, back).Succeeded, Is.True);

            Assert.That(HitSoundEntries(back), Is.EqualTo(new[] { song }));
            Assert.That(SaysItBringsHitSounds(back), Is.True);
            Assert.That(Played(back, out _), Is.EqualTo(Played(ortm, out _)));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void APictureOfAChartThatIsADamagedHitSoundEndsTheConversion(bool under100Bytes)
        {
            const string name = "hitsounds/soft-hitclap.wav";
            var files = new Dictionary<string, byte[]> { [name] = under100Bytes ? new byte[60] : Tone(880) };
            string rtm = Write(root, new[] { Tap(1000, Clap) }, true, files);
            using (var zip = ZipFile.Open(rtm, ZipArchiveMode.Update))
            {
                zip.GetEntry("Invented.rtm.json")!.Delete();
                using var chart = new StreamWriter(zip.CreateEntry("Invented.rtm.json").Open());
                chart.Write($$"""{"diffId":"invented","name":"Hard","overallDifficulty":5,"bgFile":"{{name}}","notes":[{{Tap(1000, Clap)}}]}""");
            }
            string ortm = Path.Combine(root, "converted.ortm");
            Assert.That(OrtmConverter.ConvertRtmToOrtm(rtm, ortm).Map!.Charts.Single().Background, Is.EqualTo(name));
            File.Delete(ortm);
            ZipDamage.BreakData(rtm, name);

            Assert.That(OrtmConverter.ConvertRtmToOrtm(rtm, ortm).Succeeded, Is.False);
            Assert.That(File.Exists(ortm), Is.False);
        }

        private static readonly byte[] InventedPicture = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        // A hit sound goes into the package under its plain name, whatever folder it is in, and the picture has that name already.
        [TestCase("", "hitsounds/deeper/soft-hitclap.wav", 4000, false)]
        [TestCase("", "hitsounds/deeper/soft-hitclap.wav", 4000, true)]
        [TestCase("", "hitsounds/deeper/soft-hitclap.wav", 60, true)]
        [TestCase("map/", "map/hitsounds/soft-hitclap.wav", 4000, true)]
        [TestCase("map/", "map/hitsounds/soft-hitclap.wav", 60, true)]
        public void APictureOfAChartStaysBesideAHitSoundOfItsName(string inside, string sound, int bytes, bool damaged)
        {
            const string picture = "hitsounds/soft-hitclap.wav";
            string rtm = MapOf(inside, new[] { ChartWith(picture) }, (sound, new byte[bytes]), (picture, InventedPicture));
            if (damaged) ZipDamage.BreakData(rtm, sound);
            string ortm = Path.Combine(root, "converted.ortm");

            OrtmConvertResult converted = OrtmConverter.ConvertRtmToOrtm(rtm, ortm);

            Assert.That(converted.Succeeded, Is.True, string.Join("; ", converted.Errors.Select(e => e.Message)));
            Assert.That(converted.Map!.Charts.Single().Background, Is.EqualTo(picture));
            using var package = PackageArchive.Open(ortm);
            Assert.That(package.ReadAllBytes(picture), Is.EqualTo(InventedPicture));
        }

        [TestCase(4000)]
        [TestCase(60)]
        public void ADamagedPictureOfAChartEndsTheConversionBesideAHitSoundOfItsName(int bytes)
        {
            const string picture = "hitsounds/soft-hitclap.wav";
            string rtm = MapOf("", new[] { ChartWith(picture) }, ("hitsounds/deeper/soft-hitclap.wav", Tone(880)), (picture, new byte[bytes]));
            ZipDamage.BreakData(rtm, picture);
            string ortm = Path.Combine(root, "converted.ortm");

            Assert.That(OrtmConverter.ConvertRtmToOrtm(rtm, ortm).Succeeded, Is.False);
            Assert.That(File.Exists(ortm), Is.False);
        }

        // As a hit sound, a small damaged file is silence and a larger one is left out.
        [TestCase("hitsounds/soft-hitclap.wav", 60, true)]
        [TestCase("hitsounds/soft-hitclap.wav", 4000, false)]
        [TestCase("hard.png", 4000, false)]
        public void ADamagedPictureOfARefusedChartDoesNotEndTheConversion(string picture, int bytes, bool stays)
        {
            string[] charts = { ChartWith(picture, notes: "5"), ChartWith(picture, typingSections: "5"), ChartWith("cover.png") };
            string rtm = MapOf("", charts, ("cover.png", InventedPicture), (picture, new byte[bytes]));
            ZipDamage.BreakData(rtm, picture);
            string ortm = Path.Combine(root, "converted.ortm");

            OrtmConvertResult converted = OrtmConverter.ConvertRtmToOrtm(rtm, ortm);

            Assert.That(converted.Succeeded, Is.True, string.Join("; ", converted.Errors.Select(e => e.Message)));
            Assert.That(converted.Map!.Charts.Single().Background, Is.EqualTo("cover.png"));
            using var package = PackageArchive.Open(ortm);
            Assert.That(package.EntryNames.Contains(picture), Is.EqualTo(stays));
        }

        private static string ChartWith(string picture, string? notes = null, string typingSections = "[]") =>
            $$"""{"name":"Hard","overallDifficulty":5,"bgFile":"{{picture}}","notes":{{notes ?? $"[{Tap(1000, Clap)}]"}},"typingSections":{{typingSections}}}""";

        // A map that brings hit sounds, with its own files in a folder of the archive and the others under their full names.
        private string MapOf(string inside, string[] charts, params (string Name, byte[] Bytes)[] files)
        {
            Directory.CreateDirectory(root);
            string path = Path.Combine(root, "Invented.rtm");
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            void Add(string entry, byte[] bytes)
            {
                using var stream = zip.CreateEntry(entry).Open();
                stream.Write(bytes);
            }

            string listed = string.Join(",", charts.Select((_, i) => $$"""{"filename":"{{i}}.rtm.json"}"""));
            Add(inside + "meta.json", Encoding.UTF8.GetBytes(
                $$"""{"songName":"Invented","artistName":"The Lantern Club","audioFile":"audio.wav","hasCustomHitsounds":true,"difficulties":[{{listed}}]}"""));
            for (int i = 0; i < charts.Length; i++) Add($"{inside}{i}.rtm.json", Encoding.UTF8.GetBytes(charts[i]));
            Add(inside + "audio.wav", Tone(440));
            foreach (var (name, bytes) in files) Add(name, bytes);
            return path;
        }

        [Test]
        public void AnExportHoldsTheVideoAndEachPicture()
        {
            string[] names = { "hard.png", "clip.mp4", "cover.png" };
            string ortm = PackageWith(map =>
            {
                map.Charts[0].Background = names[0];
                map.Video = names[1];
                map.Backgrounds = new List<string> { names[2] };
            }, names.Select(name => (name, Tone(440))).ToArray());
            string back = Path.Combine(root, "back.rtm");

            Assert.That(OrtmConverter.ExportOrtmToRtm(ortm, back).Succeeded, Is.True);

            using var zip = ZipFile.OpenRead(back);
            Assert.That(zip.Entries.Select(e => e.FullName), Is.SupersetOf(names));
        }

        [Test]
        public void ASongThatIsAHitSoundButForAFolderNameIsNotWrittenBesideIt()
        {
            const string sound = "hitsounds/soft-hitclap.wav", song = "hitsounds/./soft-hitclap.wav";
            string ortm = PackageWith(map => map.Audio = song, (song, Tone(440)), (sound, Tone(880)));
            string back = Path.Combine(root, "back.rtm");

            OrtmConvertResult exported = OrtmConverter.ExportOrtmToRtm(ortm, back);

            Assert.That(HitSoundEntries(back), Is.EqualTo(new[] { sound }));
            Assert.That(exported.Warnings.Select(w => w.Code), Is.EqualTo(new[] { "ERR_ORTM_EXPORT_NAME_TAKEN" }));
        }

        // The package of a map with one note, changed and with more files.
        private string PackageWith(Action<OrtmMap> change, params (string Name, byte[] Bytes)[] files)
        {
            string from = Path.Combine(root, "from.ortm"), changed = Path.Combine(root, "changed.ortm");
            OrtmMap map = OrtmConverter.ConvertRtmToOrtm(Write(root, new[] { Tap(1000, Clap) }, false), from).Map!;
            change(map);
            using var package = PackageArchive.Open(from);
            foreach (var (name, bytes) in files) package.SetEntry(name, bytes);
            OrtmPackage.Write(changed, map, package);
            return changed;
        }

        // What the map itself says, which the game does not take for granted.
        private static bool SaysItBringsHitSounds(string rtm)
        {
            using var zip = ZipFile.OpenRead(rtm);
            using var meta = JsonDocument.Parse(zip.GetEntry("meta.json")!.Open());
            return meta.RootElement.GetProperty("hasCustomHitsounds").GetBoolean();
        }

        // docs/formats/ortm.md: a file under 100 bytes is silence on purpose. The game goes by its size alone.
        [TestCase(true)]
        [TestCase(false)]
        public void ADamagedFileThatStandsForSilenceStaysSilent(bool inThePackage)
        {
            const string sound = "hitsounds/soft-hitnormal.wav";
            var files = new Dictionary<string, byte[]> { [sound] = new byte[60] };
            string rtm = Write(root, new[] { Tap(1000, Clap) }, true, files);
            string ortm = Path.Combine(root, "converted.ortm"), back = Path.Combine(root, "back.rtm");
            List<string> played = Played(rtm, out int heard);
            Assert.That(heard, Is.EqualTo(1), "the note is heard through the file");
            if (!inThePackage) ZipDamage.BreakData(rtm, sound);

            OrtmConvertResult converted = OrtmConverter.ConvertRtmToOrtm(rtm, ortm);
            if (inThePackage) ZipDamage.BreakData(ortm, sound);
            OrtmConvertResult exported = OrtmConverter.ExportOrtmToRtm(ortm, back);

            Assert.That((converted.Succeeded, exported.Succeeded), Is.EqualTo((true, true)));
            Assert.That(converted.Warnings.Concat(exported.Warnings).Select(w => w.Code), Does.Not.Contain("ERR_ORTM_HITSOUND_DAMAGED"), "nothing that can be heard is lost");
            Assert.That(Played(ortm, out _), Is.EqualTo(played), "in the package");
            Assert.That(Played(back, out _), Is.EqualTo(played), "after an export");
        }

        [Test]
        public void APackageWithADamagedSongIsNotExported()
        {
            string ortm = Path.Combine(root, "converted.ortm"), back = Path.Combine(root, "back.rtm");
            Assert.That(OrtmConverter.ConvertRtmToOrtm(Write(root, new[] { Tap(1000, Clap) }, false), ortm).Succeeded, Is.True);
            // Packed, because damage shows only in packed data and a song is stored as it is.
            using (var package = PackageArchive.Open(ortm))
            {
                package.SetEntry("audio.wav", Tone(440));
                package.Save(ortm);
            }
            ZipDamage.BreakData(ortm, "audio.wav");

            OrtmConvertResult exported = OrtmConverter.ExportOrtmToRtm(ortm, back);

            Assert.That((exported.Succeeded, exported.Errors.Count), Is.EqualTo((false, 1)));
            Assert.That(Directory.GetFiles(root).Select(Path.GetFileName), Is.EquivalentTo(new[] { "Invented.rtm", "converted.ortm" }), "nothing half written stays");
        }

        // docs/formats/ortm.md: only an entry directly under hitsounds/ is a hit sound.
        [Test]
        public void AFileInAFolderBelowIsNoHitSoundOfAPackage()
        {
            string plain = Path.Combine(root, "plain.ortm");
            string own = Path.Combine(root, "own.ortm"), back = Path.Combine(root, "back.rtm");
            var files = new Dictionary<string, byte[]> { ["hitsounds/soft-hitclap.wav"] = new byte[300] };
            Assert.That(OrtmConverter.ConvertRtmToOrtm(Write(root, new[] { Tap(1000, Clap) }, false, name: "Plain"), plain).Succeeded, Is.True);
            Assert.That(OrtmConverter.ConvertRtmToOrtm(Write(root, new[] { Tap(1000, Clap) }, true, files, "Own"), own).Succeeded, Is.True);
            AddBefore(plain, "hitsounds/old/soft-hitclap.wav", new byte[200]);
            AddBefore(own, "hitsounds/old/soft-hitclap.wav", new byte[200]);

            Assert.That(Read(plain).Meta.HasCustomHitsounds, Is.False);
            Assert.That(Played(own, out _), Is.EqualTo(new[] { "note 0: soft-hitclap (300 bytes) 0.5, default 0.5" }));
            Assert.That(OrtmConverter.ExportOrtmToRtm(own, back).Succeeded, Is.True);
            Assert.That(Played(back, out _), Is.EqualTo(Played(own, out _)));
            Assert.That(OrtmConverter.ExportOrtmToRtm(plain, back).Succeeded, Is.True);
            Assert.That(HitSoundEntries(back), Is.Empty);
        }

        // Writes the package again with one more entry, listed first.
        private static void AddBefore(string package, string entry, byte[] bytes)
        {
            using var written = PackageArchive.Create();
            using (var source = PackageArchive.Open(package))
            {
                written.SetEntry(entry, bytes);
                foreach (string name in source.EntryNames) written.SetEntry(name, source.ReadAllBytes(name));
            }
            written.Save(package);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ALargePictureKeptAmongTheHitSoundsStaysInTheMap(bool bringsHitSounds)
        {
            // Over the limit of a hit sound. The map names no picture, so its first one is its background.
            var files = new Dictionary<string, byte[]>
            {
                ["hitsounds/bg.png"] = new byte[HitSoundFiles.MaxFileBytes + 1],
                ["hitsounds/soft-hitclap.wav"] = Tone(880),
            };
            string rtm = Write(root, new[] { Tap(1000, Clap) }, bringsHitSounds, files);
            string ortm = Path.Combine(root, "converted.ortm"), back = Path.Combine(root, "back.rtm");

            OrtmConvertResult converted = OrtmConverter.ConvertRtmToOrtm(rtm, ortm);
            OrtmConvertResult exported = OrtmConverter.ExportOrtmToRtm(ortm, back);

            Assert.That((converted.Succeeded, exported.Succeeded), Is.EqualTo((true, true)));
            Assert.That(converted.Map!.Backgrounds, Is.EqualTo(new[] { "hitsounds/bg.png" }));
            string[] kept = bringsHitSounds ? new[] { "hitsounds/bg.png", "hitsounds/soft-hitclap.wav" } : new[] { "hitsounds/bg.png" };
            Assert.That(HitSoundEntries(ortm), Is.EqualTo(kept));
            Assert.That(HitSoundEntries(back), Is.EqualTo(kept));
        }

        [Test]
        public void ACopyConvertedWithoutItsSoundsIsMadeAgain()
        {
            var files = new Dictionary<string, byte[]> { ["hitsounds/soft-hitclap.wav"] = Tone(880) };
            string songs = ChartLibrary.ImportDirectory(root);
            string rtm = Path.GetFullPath(Write(songs, new[] { Tap(1000, Clap) }, true, files));
            using var database = OpenRtDatabase.Open(root);
            var store = new LibraryStore(database);
            List<BeatmapSet> sets = ChartLibrary.LoadAll(root, store);
            Assert.That(sets.Single().Meta.HasCustomHitsounds, Is.True);
            // The copy as it was made before hit sounds were kept: under the name without them.
            string before = OrtmConversionWorker.ConvertedPathFor(root, rtm);
            string old = Write(Path.Combine(root, "old"), new[] { Tap(1000, Clap) }, false);
            Assert.That(OrtmConverter.ConvertRtmToOrtm(old, Path.Combine(root, "old.ortm")).Succeeded, Is.True);
            Directory.CreateDirectory(Path.GetDirectoryName(before)!);
            File.Copy(Path.Combine(root, "old.ortm"), before);
            var file = new FileInfo(rtm);
            store.RecordConversion(rtm, before, file.Length, file.LastWriteTimeUtc.Ticks, new List<(string Name, string ChartHash)>());

            using (var worker = new OrtmConversionWorker(root, store))
            {
                worker.Start(sets);
                HangGuard.Until(() => !worker.Busy, "the worker to be done");
                Assert.That(worker.Converted, Is.EqualTo(1), "the map is converted again");
            }

            string after = OrtmConversionWorker.ConvertedPathFor(root, rtm, hasHitSounds: true);
            Assert.That(after, Does.EndWith("-sounds.ortm"));
            Assert.That(HitSoundEntries(after), Is.EqualTo(new[] { "hitsounds/soft-hitclap.wav" }));
            using (var worker = new OrtmConversionWorker(root, store))
            {
                worker.Start(ChartLibrary.LoadAll(root, store));
                Assert.That(worker.Busy, Is.False, "and then it stays");
                Assert.That(File.Exists(before), Is.False, "the old copy goes at a later start");
            }
        }

        // What the game plays for each note when it is hit and, for a hold, held to its end. A sound of the map is given by
        // its name and the size of its file.
        private static List<string> Played(string archive, out int files)
        {
            BeatmapSet set = Read(archive);
            BeatmapDifficulty chart = set.Difficulties[0];
            if (HitSoundPlan.Of(chart, set.Meta.HasCustomHitsounds) is not { } plan)
            {
                // Without a plan the playfield plays the game's hit sound for each press, and nothing at the end of a hold.
                files = 0;
                return chart.Notes.Select((_, i) => $"note {i}: default 1").ToList();
            }
            var output = new RecordingHitSounds();
            var sizes = new Dictionary<string, int>();
            if (set.Meta.HasCustomHitsounds)
            {
                using HitSoundSources sources = HitSoundSources.Open(set, plan);
                foreach (var source in sources.Sources) sizes[plan.Names[source.Id - 1]] = source.Read()!.Length;
            }
            output.Load(plan, sizes.Keys.ToArray());
            files = sizes.Count;

            var play = new HitSoundPlay(plan, output);
            var notes = new List<string>();
            for (int i = 0; i < chart.Notes.Count; i++)
            {
                play.Hit(i);
                if (chart.Notes[i].Type == NoteType.Hold) play.Complete(i);
                notes.Add($"note {i}: " + string.Join(", ", output.Take().Select(WithSize)));
            }
            return notes;

            string WithSize(string heard) =>
                string.Join(' ', heard.Split(' ').Select(word => sizes.TryGetValue(word, out int size) ? $"{word} ({size} bytes)" : word));
        }

        private static BeatmapSet? LoadUnpacked(string archive, string folders)
        {
            string target = Path.Combine(folders, Path.GetFileNameWithoutExtension(archive));
            Directory.CreateDirectory(target);
            ZipFile.ExtractToDirectory(archive, target, overwriteFiles: true);
            return RtmParser.LoadFromDirectory(target);
        }

        private static string[] HitSoundEntries(string archive)
        {
            using var zip = ZipFile.OpenRead(archive);
            return zip.Entries.Select(e => e.FullName).Where(n => n.StartsWith("hitsounds/", StringComparison.Ordinal))
                .OrderBy(n => n, StringComparer.Ordinal).ToArray();
        }
    }
}
