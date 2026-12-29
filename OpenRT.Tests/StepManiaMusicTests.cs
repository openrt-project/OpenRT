using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Formats.Importers;

namespace OpenRT.Tests
{
    /// <summary>
    /// Which songs have their music decoded as StepMania decodes it: those of a StepMania song folder, also as the library
    /// remembers them and after they were made into a map package. Every chart and file here is made up.
    /// </summary>
    [TestFixture]
    public class StepManiaMusicTests
    {
        private const string Steps =
            "#TITLE:Made Up;\n#ARTIST:Made Up;\n#MUSIC:song.mp3;\n#OFFSET:-0.250;\n#BPMS:0.000=120.000;\n"
            + "#NOTES:\n     dance-single:\n     :\n     Hard:\n     9:\n     0,0,0,0,0:\n1000\n0100\n0010\n0001\n;\n";

        internal const string Mania =
            "osu file format v14\n\n[General]\nAudioFilename: song.mp3\nMode: 3\n\n"
            + "[Metadata]\nTitle:Made Up\nArtist:Made Up\nCreator:Made Up\nVersion:4K\n\n"
            + "[Difficulty]\nCircleSize:4\nOverallDifficulty:8\n\n[TimingPoints]\n0,500,4,1,0,100,1,0\n\n[HitObjects]\n"
            + "64,192,1000,1,0,0:0:0:0:\n";

        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-stepmania-music-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private string Folder(string name, string chartName, string chart, byte[]? music = null)
        {
            string folder = Path.Combine(root, name);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, chartName), chart);
            File.WriteAllBytes(Path.Combine(folder, "song.mp3"), music ?? Mp3StartTests.Mp3("Info", lame: true, itunes: false));
            return folder;
        }

        private static BeatmapSet Load(string folder) => ExternalFolderChartSource.LoadFolder(folder)!;

        [TestCase("chart.sm")]
        [TestCase("chart.ssc")]
        public void ASongFolderOfStepChartsIsReadForStepMania(string chartName)
        {
            string chart = chartName.EndsWith(".sm", StringComparison.Ordinal)
                ? Steps
                : "#TITLE:Made Up;\n#MUSIC:song.mp3;\n#OFFSET:0;\n#BPMS:0.000=120.000;\n#NOTEDATA:;\n#STEPSTYPE:dance-single;\n"
                    + "#DIFFICULTY:Hard;\n#METER:9;\n#OFFSET:0.5;\n#NOTES:\n1000\n0100\n0010\n0001\n;\n";

            var set = Load(Folder("steps", chartName, chart));

            Assert.That(AudioReaders.Of(set), Is.EqualTo(AudioReader.StepMania));
        }

        // The library keeps no word on this, so that a song it already holds is read right without a new import.
        [Test]
        public void ASongTheLibraryRemembersIsReadForStepMania()
        {
            string folder = Folder("steps", "chart.sm", Steps);

            var remembered = ChartIndexEntry.FromFolder(Load(folder)).ToSet(folder);

            Assert.That(AudioReaders.Of(remembered), Is.EqualTo(AudioReader.StepMania));
        }

        [Test]
        public void ASongFolderOfAnotherGameIsReadAsItIs()
        {
            var set = Load(Folder("mania", "chart.osu", Mania));

            Assert.That(AudioReaders.Of(set), Is.EqualTo(AudioReader.Default));
            Assert.That(set.AudioReader?.Value, Is.EqualTo(AudioReader.Default), "its folder is not searched again");
        }

        [Test]
        public void ASongWhoseFolderWasAwayIsReadForStepManiaOnceItIsBack()
        {
            string folder = Folder("steps", "chart.sm", Steps), away = folder + " away";
            var set = Load(folder);
            Directory.Move(folder, away);
            Assert.That(AudioReaders.Of(set), Is.EqualTo(AudioReader.Default));
            Directory.Move(away, folder);

            Assert.That(AudioReaders.Of(set), Is.EqualTo(AudioReader.StepMania));
        }

        [Test]
        public void AMapPackageMadeFromStepChartsKeepsTheWordAndTheChartsTheirIdentity()
        {
            string folder = Folder("steps", "chart.sm", Steps);
            string package = Path.Combine(root, "steps.ortm");

            var converted = new StepChartImporter().ConvertToOrtm(folder, package);
            Assert.That(converted.Succeeded, Is.True);
            var read = OrtmPackage.Read(package).Map;
            var set = RtmParser.ReadArchive(package)!;

            Assert.That(read.AudioReader, Is.EqualTo(AudioReader.StepMania));
            Assert.That((read.FormatMajorVersion, read.FormatMinorVersion), Is.EqualTo((2, 1)));
            Assert.That(read.Charts.Single().ChartHash, Is.EqualTo(Load(folder).Difficulties.Single().ChartHash));
            Assert.That(AudioReaders.Of(set), Is.EqualTo(AudioReader.StepMania));
        }

        [Test]
        public void AMapPackageOfAnotherGameSaysNothingAboutItsAudio()
        {
            string package = Path.Combine(root, "mania.ortm");

            var converted = new ManiaChartImporter().ConvertToOrtm(Folder("mania", "chart.osu", Mania), package);
            Assert.That(converted.Succeeded, Is.True);
            var set = RtmParser.ReadArchive(package)!;

            Assert.That(OrtmPackage.Read(package).Map.AudioReader, Is.EqualTo(AudioReader.Default));
            Assert.That(AudioReaders.Of(set), Is.EqualTo(AudioReader.Default));
        }

        // A later version may name another reader here: this one keeps the word and plays the audio as it is.
        [Test]
        public void AnUnknownAudioReaderIsKept()
        {
            string package = PackageWithKey19("unknown.ortm", writer => writer.WriteUInt64(7));

            var read = OrtmPackage.Read(package).Map;
            string saved = Path.Combine(root, "saved.ortm");
            using (var assets = PackageArchive.Open(package))
                OrtmPackage.Write(saved, read, assets);

            Assert.That(read.AudioReader, Is.EqualTo((AudioReader)7));
            Assert.That(OrtmPackage.Read(saved).Map.AudioReader, Is.EqualTo((AudioReader)7));
        }

        [Test]
        public void AnAudioReaderOfAWrongTypeIsRefused()
        {
            string package = PackageWithKey19("text.ortm", writer => writer.WriteTextString("StepMania"));

            Assert.That(() => OrtmPackage.Read(package),
                Throws.TypeOf<InvalidDataException>().With.Message.StartsWith("ERR_ORTM_FIELD_INVALID"));
        }

        // A package of osu!mania charts, written again with a key 19 of the given value.
        private string PackageWithKey19(string name, Action<CborWriter> value)
        {
            string converted = Path.Combine(root, "plain.ortm");
            Assert.That(new ManiaChartImporter().ConvertToOrtm(Folder("mania", "chart.osu", Mania), converted).Succeeded, Is.True);
            string package = Path.Combine(root, name);
            using var assets = PackageArchive.Open(converted);
            OrtmPackage.Write(package, OrtmPackage.Read(converted).Map, assets,
                new Dictionary<int, byte[]> { [19] = DeterministicCbor.Encode(value) });
            return package;
        }

        // Selecting a chart reads the map, which saves the music's load a second read of it.
        [Test]
        public void LoadingAChartOfAPackageRemembersItsAudioReader()
        {
            string package = Path.Combine(root, "steps.ortm");
            Assert.That(new StepChartImporter().ConvertToOrtm(Folder("steps", "chart.sm", Steps), package).Succeeded, Is.True);
            var set = RtmParser.ReadArchive(package)!;

            Assert.That(OrtmPackage.LoadDifficulty(package, 0, set), Is.Not.Null);

            Assert.That(set.AudioReader?.Value, Is.EqualTo(AudioReader.StepMania));
        }

        [Test]
        public void APackageThatCannotBeReadGetsNoCorrectionAndIsAskedAgain()
        {
            string package = Path.Combine(root, "broken.ortm");
            File.WriteAllText(package, "no package");
            var set = new BeatmapSet { ArchivePath = package };

            Assert.That(AudioReaders.Of(set), Is.EqualTo(AudioReader.Default));
            Assert.That(set.AudioReader, Is.Null);
        }

        // The Info frame is one more frame of the track, and no delay is taken off it.
        [Test]
        public void TheTrackOfAStepManiaSongHasTheStartItsGameHas()
        {
            using var audio = new AudioManager();
            if (!audio.IsInitialized) Assert.Ignore("BASS is not available in this test environment");
            var set = Load(Folder("steps", "chart.sm", Steps));
            string plain = Path.Combine(root, "plain.mp3");
            File.WriteAllBytes(plain, Mp3StartTests.Mp3(null, lame: false, itunes: false));

            using var music = audio.LoadMusic(set)!;
            using var bare = audio.LoadTrack(plain)!;

            Assert.That(music.Length - bare.Length, Is.EqualTo(Mp3StartTests.FrameSamples / 44.1).Within(0.1));
        }
    }
}
