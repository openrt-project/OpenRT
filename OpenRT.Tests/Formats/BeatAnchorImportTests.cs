using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Mods;

namespace OpenRT.Tests.Formats
{
    /// <summary>The beat count step and measure charts bring, read the way a song folder is played.</summary>
    [TestFixture]
    public class BeatAnchorImportTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-beat-anchor-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        private BeatmapDifficulty Played(string file, string text)
        {
            File.WriteAllText(Path.Combine(root, file), text);
            File.WriteAllText(Path.Combine(root, "audio.ogg"), "stand-in audio");
            var listed = ExternalFolderChartSource.LoadFolder(root, loadNotes: false)!.Difficulties.Single();
            Assert.That(listed.BeatAnchors, Is.Null, "a listed chart carries no notes and no beat count");
            Assert.That(RtmParser.LoadDifficulty(listed), Is.True);
            return listed;
        }

        private static (double TimeMs, int? Division)[] Places(BeatmapDifficulty chart)
        {
            var grid = BeatGrid.Of(chart);
            return chart.Notes.Select(n => (n.StartTime.TotalMilliseconds, grid.DivisionAt(n.StartTime))).ToArray();
        }

        // 120 BPM, a stop of 100 ms on beat 1, and 240 BPM from beat 2.5. Eight rows a measure, a row every half beat.
        private const string Steps = """
            #TITLE:Stops;
            #ARTIST:Made Up;
            #MUSIC:audio.ogg;
            #OFFSET:0;
            #BPMS:0=120,2.5=240;
            #STOPS:1=0.1;
            #NOTES:
                 dance-single:
                 :
                 Hard:
                 9:
                 0,0,0,0,0:
            1000
            0000
            0100
            0000
            0010
            0001
            1000
            0000
            ;
            """;

        [Test]
        public void AStepChartCountsItsBeatsThroughStopsAndTempoChanges()
        {
            var chart = Played("stops.sm", Steps);

            // Beats 0, 1, 2, 2.5 and 3.
            Assert.That(Places(chart), Is.EqualTo(new (double, int?)[]
            {
                (0.0, 1), (500.0, 1), (1100.0, 1), (1350.0, 2), (1475.0, 1)
            }));
        }

        // 120 BPM, eight rows a measure. The warp from beat 1 to beat 2.5 has a stop of 100 ms on beat 1.5, and beat 3 has a delay
        // of 50 ms.
        [Test]
        public void AStepChartCountsItsBeatsThroughWarpsAndDelays()
        {
            var chart = Played("warps.ssc", """
                #VERSION:0.83;
                #TITLE:Warps;
                #ARTIST:Made Up;
                #MUSIC:audio.ogg;
                #OFFSET:0;
                #BPMS:0=120;
                #WARPS:1=1.5;
                #STOPS:1.5=0.1;
                #DELAYS:3=0.05;
                #NOTEDATA:;
                #STEPSTYPE:dance-single;
                #DIFFICULTY:Hard;
                #METER:9;
                #NOTES:
                1000
                0100
                0010
                0001
                1000
                0100
                0010
                0001
                ;
                """);

            // Beats 0, 0.5, 1.5, 2.5, 3 and 3.5. Beats 1 and 2 are left out.
            Assert.That(Places(chart), Is.EqualTo(new (double, int?)[]
            {
                (0.0, 1), (250.0, 2), (500.0, 2), (600.0, 2), (900.0, 1), (1150.0, 2)
            }));
        }

        [Test]
        public void AModdedChartKeepsItsBeatCount()
        {
            var chart = Played("stops.sm", Steps);

            var mirrored = VsrgChartTransforms.Apply(chart, new VsrgTransformOptions { Mirror = true });

            Assert.That(Places(mirrored), Is.EqualTo(Places(chart)));
        }

        // Measure 0 holds three and a half beats, with a stop of half a beat on beat 1: its seven places are half a beat
        // apart. Measure 1 starts its beats anew.
        private const string Measures = """
            #TITLE Measures
            #ARTIST Made Up
            #BPM 120
            #STOP01 24
            #WAV01 audio.ogg
            #00002:0.875
            #00009:00000100000000
            #00011:01000100000101
            #00111:01010000
            """;

        [Test]
        public void AMeasureChartCountsThroughStopsAndStartsItsBeatsAtEachMeasureLine()
        {
            var chart = Played("measures.bms", Measures);

            // Beats 0, 1, 2.5 and 3 of the first measure, then beats 0 and 1 of the second.
            Assert.That(Places(chart), Is.EqualTo(new (double, int?)[]
            {
                (0.0, 1), (500.0, 1), (1500.0, 2), (1750.0, 1), (2000.0, 1), (2500.0, 1)
            }));
        }
    }
}
