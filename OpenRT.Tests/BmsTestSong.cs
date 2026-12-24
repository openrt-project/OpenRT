using System;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using static OpenRT.Tests.KeySoundTestKit;

namespace OpenRT.Tests
{
    /// <summary>
    /// A made-up BMS song in a folder of its own: eight short sounds half a second or more apart, three of them in the
    /// background and five on notes, the last of which ends a hold with a sound other than its start.
    /// </summary>
    internal static class BmsTestSong
    {
        /// <summary>
        /// How long each sound of the song is, in frames: 100 ms. The tempo processor that keeps the pitch at another speed
        /// leaves out stretches of some 20 ms, and can lose a sound that is no longer than that.
        /// </summary>
        public const int SoundFrames = 4410;

        /// <summary>When the background sounds 1, 2 and 8 play, in milliseconds.</summary>
        public static readonly double[] BackgroundTimes = { 2000, 5000, 6000 };

        /// <summary>When the note sounds 3 to 7 play, in milliseconds: three taps, then a hold's start and its end.</summary>
        public static readonly double[] NoteTimes = { 2500, 3000, 4000, 3500, 4500 };

        private const string Chart =
            "#PLAYER 1\n#TITLE Sounds\n#BPM 120\n"
            + "#00101:01000000\n#00201:00000200\n#00301:08\n"
            + "#00111:00030000\n#00112:00000400\n#00213:05000000\n"
            + "#00151:00000006\n#00251:00070000\n";

        /// <summary>Writes the song into <paramref name="songs"/> and reads it back as the library does, with its notes.</summary>
        /// <param name="secondChart">Adds a second difficulty of the song, with a note and a background sound at 8000 ms.</param>
        public static BeatmapSet Write(string songs, string name = "set", bool secondChart = false)
        {
            string folder = Path.Combine(songs, name);
            Directory.CreateDirectory(folder);
            var sounds = new StringBuilder();
            for (int id = 1; id <= 8; id++)
            {
                sounds.Append($"#WAV0{id} s0{id}.wav\n");
                File.WriteAllBytes(Path.Combine(folder, $"s0{id}.wav"), Wave(Click(0, SoundFrames)));
            }
            File.WriteAllText(Path.Combine(folder, "chart.bms"), Chart + sounds, new UTF8Encoding(false));
            if (secondChart)
                File.WriteAllText(Path.Combine(folder, "second.bms"), Chart + "#00401:01\n#00412:03\n" + sounds, new UTF8Encoding(false));
            return Read(songs, name);
        }

        public static BeatmapSet Read(string songs, string name = "set")
        {
            BeatmapSet set = new ExternalFolderChartSource(songs).ScanSets().Single(found => Path.GetFileName(found.FolderPath) == name);
            foreach (var difficulty in set.Difficulties)
                Assert.That(RtmParser.LoadDifficulty(difficulty), Is.True);
            return set;
        }
    }
}
