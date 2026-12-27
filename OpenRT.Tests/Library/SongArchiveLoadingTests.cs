using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using OpenRT.Beatmaps;
using OpenRT.Formats;

namespace OpenRT.Tests.Library
{
    /// <summary>
    /// Songs packed as <c>.rtm</c> and <c>.ortm</c> through the library: what is unpacked, what is refused, and what the
    /// other songs make of it.
    /// </summary>
    [TestFixture]
    public class SongArchiveLoadingTests
    {
        private const string Difficulty = "{ \"name\": \"Normal\", \"notes\": [ { \"key\": \"a\", \"time\": 1000, \"type\": \"tap\" } ] }";

        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-song-archives-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(ChartLibrary.ImportDirectory(root));
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private string Rtm(string name, params (string Name, string Text)[] entries)
        {
            string path = Path.Combine(ChartLibrary.ImportDirectory(root), name);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (var (entry, text) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(entry).Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
            return path;
        }

        private static (string, string) Meta(string title) => ("meta.json", $"{{ \"songName\": \"{title}\" }}");

        private static byte[] Bytes(char fill) => Encoding.UTF8.GetBytes(new string(fill, 500));

        private string Ortm(string name)
        {
            string path = Path.Combine(ChartLibrary.ImportDirectory(root), name);
            var map = new OrtmMap
            {
                Title = "Packed",
                Artist = "Artist",
                Mapper = "Mapper",
                Audio = "audio.ogg",
                Backgrounds = new List<string> { "bg.png" },
                Video = "clip.mp4",
                TimingPoints = new List<OrtmTimingPoint> { new() { TimeTicks = 0L, Bpm = 120.0 } },
                Charts = new List<OrtmChart>
                {
                    new()
                    {
                        Name = "Normal",
                        Notes = new List<OrtmNote> { new(10_000_000L, FormatKeys.FromRhythmTyper("a"), OrtmNoteKind.Tap) }
                    }
                }
            };
            using var assets = PackageArchive.Create();
            assets.SetEntry("audio.ogg", Bytes('a'));
            assets.SetEntry("bg.png", Bytes('b'));
            assets.SetEntry("clip.mp4", Bytes('c'));
            OrtmPackage.Write(path, map, assets);
            return path;
        }

        [Test]
        public void AChartOfAPackageLoadsWithoutUnpackingItsMedia()
        {
            string path = Ortm("song.ortm");
            ZipDamage.BreakData(path, "audio.ogg");
            ZipDamage.BreakData(path, "clip.mp4");

            var set = RtmParser.ReadArchive(path)!;

            Assert.That(set.Meta.SongName, Is.EqualTo("Packed"));
            Assert.That(RtmParser.LoadDifficulty(set.Difficulties.Single()), Is.True);
            Assert.That(set.Difficulties[0].Notes, Has.Count.EqualTo(1));
        }

        [Test]
        public void ABrokenEntryOfAPackageKeepsOnlyThatFileFromBeingUnpacked()
        {
            string path = Ortm("song.ortm");
            ZipDamage.BreakData(path, "clip.mp4");
            var set = RtmParser.ReadArchive(path)!;

            RtmParser.ExtractMedia(set, Path.Combine(root, "media"));

            Assert.That(File.ReadAllBytes(set.AudioFilePath!), Is.EqualTo(Bytes('a')));
            Assert.That(File.ReadAllBytes(set.BackgroundFilePath!), Is.EqualTo(Bytes('b')));
            Assert.That(Directory.GetFiles(Path.GetDirectoryName(set.AudioFilePath!)!, "*.tmp"), Is.Empty);
        }

        [Test]
        public void ADroppedPackageWithABrokenEntryIsNotCopied()
        {
            string dropped = Ortm("dropped.ortm");
            ZipDamage.BreakData(dropped, "audio.ogg");
            string charts = Path.Combine(root, "charts");

            var result = FileDropImport.Import(new[] { dropped }, charts, Path.Combine(root, "skins")).Single();

            Assert.That(result.Outcome, Is.EqualTo(DropOutcome.Unreadable));
            Assert.That(Directory.Exists(charts) ? Directory.GetFiles(charts) : Array.Empty<string>(), Is.Empty);
        }

        [Test]
        public void APackageEntryNamedInAnotherCaseIsStillMissing()
        {
            string good = Ortm("good.ortm");
            string path = Path.Combine(root, "cased.ortm");
            using (var source = PackageArchive.Open(good))
            using (var cased = PackageArchive.Create())
            {
                cased.SetEntry("map.cbor", source.ReadAllBytes("map.cbor"));
                cased.SetEntry("Audio.ogg", Bytes('a'));
                cased.Save(path);
            }

            Assert.That(RtmParser.ReadArchive(path), Is.Null);
            Assert.That(() => OrtmPackage.Read(path), Throws.TypeOf<InvalidDataException>().With.Message.StartsWith("ERR_ORTM_ENTRY_MISSING"));
        }

        [TestCase(false, TestName = "a dropped .ortm replaces a damaged installed copy")]
        [TestCase(true, TestName = "a dropped .osz replaces a damaged installed copy")]
        public void ADroppedSongRepairsADamagedInstalledCopy(bool beatmap)
        {
            string dropped = beatmap
                ? Rtm("dropped.osz",
                    ("a.osu", "osu file format v14\n[General]\nAudioFilename: audio.ogg\nMode: 3\n[Difficulty]\nCircleSize:4\n" +
                        "[TimingPoints]\n0,500\n[HitObjects]\n64,192,1000,1,0,0:0:0:0:\n"),
                    ("audio.ogg", new string('a', 500)))
                : Ortm("dropped.ortm");
            string charts = Path.Combine(root, "charts");
            string skins = Path.Combine(root, "skins");
            var first = FileDropImport.Import(new[] { dropped }, charts, skins).Single();
            Assert.That(first.Outcome, Is.EqualTo(DropOutcome.Added), $"{first.Error}");
            // The map still reads, so the library lists the song.
            ZipDamage.StateSize(first.Destination!, "audio.ogg", 100_000);
            Assert.That(RtmParser.ReadArchive(first.Destination!), Is.Not.Null);

            var again = FileDropImport.Import(new[] { dropped }, charts, skins).Single();

            Assert.That(again.Outcome, Is.EqualTo(DropOutcome.Replaced));
            Assert.That(again.Destination, Is.EqualTo(first.Destination));
            using var repaired = PackageArchive.Open(first.Destination!);
            Assert.That(FileDropImport.Import(new[] { dropped }, charts, skins).Single().Outcome, Is.EqualTo(DropOutcome.AlreadyPresent));
        }

        [Test]
        public void APackageThatIsOnlyBusyOrNotReadableIsNotDamaged()
        {
            string path = Ortm("song.ortm");
            string folder = Path.Combine(root, "folder.ortm");
            Directory.CreateDirectory(folder);
            Assert.That(FileDropImport.IsDamagedPackage(path), Is.False);
            Assert.That(FileDropImport.IsDamagedPackage(folder), Is.False, "a folder cannot be read as a file");
            ZipDamage.StateSize(path, "audio.ogg", 100_000);

            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert.That(FileDropImport.IsDamagedPackage(path), Is.False, "another program has it to itself");

            Assert.That(FileDropImport.IsDamagedPackage(path), Is.True);
        }

        [TestCase(typeof(InvalidDataException), true)]
        [TestCase(typeof(EndOfStreamException), true)]
        [TestCase(typeof(IOException), false)]
        [TestCase(typeof(FileNotFoundException), false)]
        [TestCase(typeof(UnauthorizedAccessException), false)]
        public void TheErrorTellsDamageFromAFileThatCannotBeReadNow(Type error, bool damage)
        {
            Assert.That(FileDropImport.MeansDamage((Exception)Activator.CreateInstance(error)!), Is.EqualTo(damage));
        }

        [Test]
        public void WhatAKilledGameLeftHalfUnpackedIsRemoved()
        {
            var set = RtmParser.ReadArchive(Rtm("song.rtm", Meta("Song"), ("audio.mp3", "the song"), ("normal.rtm.json", Difficulty)))!;
            string media = Path.Combine(root, "media");
            string folder = Path.Combine(media, "song");
            Directory.CreateDirectory(folder);
            string left = Path.Combine(folder, "audio.mp3.0123abcd.tmp");
            File.WriteAllText(left, "half a so");
            // Only Windows refuses to delete a file held like this; it must not stop the song from being unpacked.
            using var held = new FileStream(Path.Combine(folder, "other.4567cdef.tmp"), FileMode.Create, FileAccess.Write, FileShare.None);

            RtmParser.ExtractMedia(set, media);

            Assert.That(File.Exists(left), Is.False);
            Assert.That(set.AudioFilePath, Is.EqualTo(Path.Combine(folder, "audio.mp3")));
            Assert.That(File.ReadAllText(set.AudioFilePath!), Is.EqualTo("the song"));
        }

        [TestCase(false, TestName = "a song with a broken chart is refused and the others load")]
        [TestCase(true, TestName = "a song with an oversized chart is refused and the others load")]
        public void ARefusedSongLeavesTheOthersLoading(bool oversized)
        {
            string bad = Rtm("bad.rtm", Meta("Bad"), ("normal.rtm.json", Difficulty));
            // The archive states a size over the limit, which is refused before anything is unpacked.
            if (oversized) ZipDamage.StateSize(bad, "normal.rtm.json", 300 * 1024 * 1024);
            else ZipDamage.BreakData(bad, "normal.rtm.json");
            Rtm("good.rtm", Meta("Good"), ("normal.rtm.json", Difficulty));

            var sets = TestLibraryFolder.Read(root);

            Assert.That(sets.Select(s => s.Meta.SongName), Is.EqualTo(new[] { "Good" }));
        }

        [Test]
        public void AFileAnArchiveNamesInAnotherCaseIsFound()
        {
            string path = Rtm("cases.rtm",
                ("meta.json", "{ \"audioFile\": \"SONG.MP3\", \"backgroundFiles\": [\"art/BG.png\"] }"),
                ("first.mp3", "not the song"), ("Song.mp3", "the song"),
                ("first.png", "not the picture"), ("Art/bg.PNG", "the picture"),
                ("normal.rtm.json", Difficulty));

            var set = RtmParser.ReadArchive(path)!;

            Assert.That(set.AudioEntryName, Is.EqualTo("Song.mp3"));
            Assert.That(set.BackgroundEntryName, Is.EqualTo("Art/bg.PNG"));
        }

        [Test]
        public void AFileASongFolderNamesInAnotherCaseIsFound()
        {
            string folder = Path.Combine(root, "set");
            Directory.CreateDirectory(Path.Combine(folder, "Art"));
            File.WriteAllText(Path.Combine(folder, "meta.json"),
                "{ \"audioFile\": \"SONG.MP3\", \"backgroundFiles\": [\"art/BG.png\"], \"difficulties\": [ { \"filename\": \"NORMAL.rtm.json\" } ] }");
            File.WriteAllText(Path.Combine(folder, "first.mp3"), "not the song");
            File.WriteAllText(Path.Combine(folder, "Song.mp3"), "the song");
            File.WriteAllText(Path.Combine(folder, "Art", "bg.PNG"), "the picture");
            File.WriteAllText(Path.Combine(folder, "Normal.rtm.json"), Difficulty);

            var set = RtmParser.LoadFromDirectory(folder)!;

            Assert.That(set.Difficulties.Select(d => d.Name), Is.EqualTo(new[] { "Normal" }));
            Assert.That(set.AudioFilePath, Is.EqualTo(Path.Combine(folder, "Song.mp3")));
            Assert.That(set.BackgroundFilePath, Is.EqualTo(Path.Combine(folder, "Art", "bg.PNG")));
        }
    }
}
