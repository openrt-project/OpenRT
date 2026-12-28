using System.IO.Compression;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay;
using OpenRT.Storage;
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
            Damage(rtm, "hitsounds/soft-hitclap.wav");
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

        // Overwrites the start of an entry's packed bytes with a block type that no deflate stream has.
        private static void Damage(string archive, string entry)
        {
            byte[] bytes = File.ReadAllBytes(archive);
            int name = bytes.AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(entry));
            Assert.That(name, Is.GreaterThan(0));
            // The entry's data follows its name in its local header, which has no extra field.
            bytes.AsSpan(name + entry.Length, 8).Fill(0xFF);
            File.WriteAllBytes(archive, bytes);
        }

        private static string[] HitSoundEntries(string archive)
        {
            using var zip = ZipFile.OpenRead(archive);
            return zip.Entries.Select(e => e.FullName).Where(n => n.StartsWith("hitsounds/", StringComparison.Ordinal))
                .OrderBy(n => n, StringComparer.Ordinal).ToArray();
        }
    }
}
