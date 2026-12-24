using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;

namespace OpenRT.Tests.Formats
{
    /// <summary>
    /// Which charts say that their set's music file is no part of them: those made of their own sounds, without a song
    /// file. The set still names a file, the one it plays.
    /// </summary>
    [TestFixture]
    public class ChartMusicTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-chart-music-" + Guid.NewGuid().ToString("N"));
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
                File.WriteAllText(Path.Combine(folder, file), text, new UTF8Encoding(false));
            return folder;
        }

        private static (string Name, string Text) Audio(string name) => (name, "stand-in audio");

        private static BeatmapSet Mount(string folder) => RtmParser.LoadFromExternalFolder(folder)!;

        private static BeatmapDifficulty[] Loaded(BeatmapSet set)
        {
            foreach (var difficulty in set.Difficulties)
                Assert.That(RtmParser.LoadDifficulty(difficulty), Is.True);
            return set.Difficulties.ToArray();
        }

        private static bool[] PlaysNoMusic(BeatmapSet set) => Loaded(set).Select(d => d.PlaysNoMusic).ToArray();

        private const string Keyed =
            "#BPM 120\n#WAV01 kick.wav\n#WAV02 snare.wav\n#00001:01\n#00011:0102\n";

        private static string Mania(string audio, string hitObjects) =>
            "osu file format v14\n\n[General]\nAudioFilename: " + audio + "\nMode: 3\n\n"
            + "[Metadata]\nTitle:Made Up\nArtist:Made Up\nCreator:Made Up\nVersion:4K\n\n"
            + "[Difficulty]\nCircleSize:4\nOverallDifficulty:8\n\n"
            + "[TimingPoints]\n0,500,4,1,0,100,1,0\n\n[HitObjects]\n" + hitObjects + "\n";

        [Test]
        public void AChartOfSoundsSaysSoAndItsSetStillNamesAFile()
        {
            string folder = Folder("keyed", ("chart.bms", Keyed), Audio("kick.wav"), Audio("snare.wav"));
            var set = Mount(folder);

            Assert.That(PlaysNoMusic(set), Is.EqualTo(new[] { true }));
            Assert.That(set.AudioFilePath, Is.EqualTo(Path.Combine(folder, "kick.wav")));
        }

        [Test]
        public void ASongFilePlacedAfterTheStartIsOneOfTheSounds()
        {
            var chart = Loaded(Mount(Folder("late",
                ("chart.bms", "#BPM 120\n#WAV01 song.ogg\n#00101:01\n#00111:ZZ\n"), Audio("song.ogg")))).Single();

            Assert.That(chart.PlaysNoMusic, Is.True);
            Assert.That(chart.BackgroundSounds.Single().TimeTicks, Is.EqualTo(ChartTime.FromMilliseconds(2000).Ticks));
        }

        [Test]
        public void AnotherFileOfTheFolderIsNotTheSongOfAChartOfSounds()
        {
            var set = Mount(Folder("gone", ("chart.bms", Keyed), Audio("preview.ogg")));

            Assert.That(PlaysNoMusic(set), Is.EqualTo(new[] { true }));
        }

        [Test]
        public void OneSongFileAtTheStartUnderSilentNotesIsTheMusic()
        {
            string folder = Folder("one-file",
                ("chart.bms", "#BPM 120\n#WAV01 song.ogg\n#00001:01\n#00011:ZZ\n"), Audio("song.ogg"));
            var set = Mount(folder);
            var chart = Loaded(set).Single();

            Assert.That(set.AudioFilePath, Is.EqualTo(Path.Combine(folder, "song.ogg")));
            Assert.That(chart.PlaysNoMusic, Is.False);
            Assert.That(chart.Sounds, Is.Empty);
            Assert.That(chart.BackgroundSounds, Is.Empty);
        }

        // A file can lose its name when an archive is unpacked; the chart still has the one song.
        [Test]
        public void AOneSongChartStillFindsAMisnamedSong()
        {
            string folder = Folder("renamed",
                ("chart.bms", "#BPM 120\n#WAV01 song.ogg\n#00001:01\n#00011:ZZ\n"), Audio("Song final.ogg"));
            var set = Mount(folder);

            Assert.That(set.AudioFilePath, Is.EqualTo(Path.Combine(folder, "Song final.ogg")));
            Assert.That(PlaysNoMusic(set), Is.EqualTo(new[] { false }));
        }

        [Test]
        public void AChartThatNamesNoSoundPlaysTheAudioOfItsFolder()
        {
            string folder = Folder("plain", ("chart.bms", "#BPM 120\n#00011:01\n"), Audio("track.ogg"));
            var set = Mount(folder);

            Assert.That(set.AudioFilePath, Is.EqualTo(Path.Combine(folder, "track.ogg")));
            Assert.That(PlaysNoMusic(set), Is.EqualTo(new[] { false }));
        }

        [Test]
        public void ASongFileBesideAKeySoundedChartIsASoundOfItsOwnChart()
        {
            var charts = Loaded(Mount(Folder("mixed",
                ("a-one-file.bms", "#BPM 120\n#WAV01 song.ogg\n#00001:01\n#00011:ZZ\n"),
                ("b-keyed.bms", Keyed),
                Audio("song.ogg"), Audio("kick.wav"), Audio("snare.wav"))));

            Assert.That(charts.Select(c => c.PlaysNoMusic), Is.EqualTo(new[] { true, true }));
            Assert.That(charts[0].BackgroundSounds.Single().TimeTicks, Is.Zero);
        }

        [TestCase("virtual", "64,192,1000,1,0,0:0:0:0:", TestName = "a virtual song is no music")]
        [TestCase("missing.mp3", "64,192,1000,1,0,0:0:0:70:kick.wav", TestName = "a note sound does not stand in for a lost song")]
        public void AManiaChartWithoutASongFileSaysSo(string audio, string note)
        {
            var set = Mount(Folder("virtual", ("chart.osu", Mania(audio, note)), Audio("kick.wav")));

            Assert.That(PlaysNoMusic(set), Is.EqualTo(new[] { true }));
        }

        [Test]
        public void AManiaChartKeepsTheSongItNamesBesideItsNoteSounds()
        {
            string folder = Folder("song",
                ("chart.osu", Mania("song.mp3", "64,192,1000,1,0,0:0:0:70:kick.wav")), Audio("song.mp3"), Audio("kick.wav"));
            var set = Mount(folder);

            Assert.That(set.AudioFilePath, Is.EqualTo(Path.Combine(folder, "song.mp3")));
            Assert.That(PlaysNoMusic(set), Is.EqualTo(new[] { false }));
        }

        [Test]
        public void AManiaChartWithoutSoundsStillFindsAMisnamedSong()
        {
            string folder = Folder("misnamed", ("chart.osu", Mania("song.mp3", "64,192,1000,1,0,0:0:0:0:")), Audio("Song final.mp3"));
            var set = Mount(folder);

            Assert.That(set.AudioFilePath, Is.EqualTo(Path.Combine(folder, "Song final.mp3")));
            Assert.That(PlaysNoMusic(set), Is.EqualTo(new[] { false }));
        }

        [Test]
        public void AnArchiveOfAKeySoundedSongSaysSoInTheLibrary()
        {
            string archive = Path.Combine(root, "keyed.osz");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            {
                foreach (var (name, text) in new[] { ("chart.osu", Mania("virtual", "64,192,1000,1,0,0:0:0:70:kick.wav")), Audio("kick.wav") })
                {
                    using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                    writer.Write(text);
                }
            }

            var set = RtmParser.ReadArchive(archive)!;

            Assert.That(PlaysNoMusic(set), Is.EqualTo(new[] { true }));
        }

        // Two charts with the same notes have one identity, so the identity alone cannot say which file is asked for.
        [Test]
        public void TheSecondOfTwoChartsWithTheSameNotesIsReadFromItsOwnFile()
        {
            string folder = Folder("twins",
                ("a.bms", "#BPM 120\n#SUBTITLE First\n#WAV01 first.wav\n#00011:01\n"),
                ("b.bms", "#BPM 120\n#SUBTITLE Second\n#WAV01 second.wav\n#00011:01\n"),
                Audio("first.wav"), Audio("second.wav"));
            var set = Mount(folder);
            Assert.That(set.Difficulties[1].ChartHash, Is.EqualTo(set.Difficulties[0].ChartHash));

            var loaded = RtmParser.ReadDetached(set.Difficulties[1])!;

            Assert.That(loaded.Name, Is.EqualTo("Second"));
            Assert.That(loaded.Sounds.Single().Name, Is.EqualTo("second.wav"));
        }

        // A file deleted or added moves the charts of a folder to other places, where the twin of one can stand.
        [TestCase(true, TestName = "twins are told apart after a file before them is deleted")]
        [TestCase(false, TestName = "twins are told apart after a file is added before them")]
        public void TwinsKeepTheirOwnSoundsWhenTheirFolderHasChanged(bool deleted)
        {
            const string other = "#BPM 120\n#SUBTITLE Other\n#00012:01\n";
            string folder = Folder("moved",
                ("a.bms", "#BPM 120\n#SUBTITLE First\n#WAV01 first.wav\n#00011:01\n"),
                ("b.bms", "#BPM 120\n#SUBTITLE Second\n#WAV01 second.wav\n#00011:01\n"),
                Audio("first.wav"), Audio("second.wav"));
            string before = Path.Combine(folder, "0.bms");
            if (deleted) File.WriteAllText(before, other);
            var set = Mount(folder);
            var first = set.Difficulties.Single(d => d.Name == "First");
            var second = set.Difficulties.Single(d => d.Name == "Second");
            Assert.That(second.ChartHash, Is.EqualTo(first.ChartHash));

            if (deleted) File.Delete(before);
            else File.WriteAllText(before, other);

            Assert.Multiple(() =>
            {
                foreach (var (twin, sound) in new[] { (first, "first.wav"), (second, "second.wav") })
                {
                    var loaded = RtmParser.ReadDetached(twin)!;
                    Assert.That((loaded.Name, loaded.Sounds.Single().Name), Is.EqualTo((twin.Name, sound)));
                }
            });
        }
    }
}
