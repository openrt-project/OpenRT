using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay;
using OpenRT.Skinning;

namespace OpenRT.Tests.Gameplay
{
    [TestFixture]
    public class ManiaNoteColouringTests
    {
        private string root = "";
        private SkinManager skins = null!;

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-mania-colouring-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            skins = new SkinManager(Path.Combine(root, "Skins"));
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        private static Colour4 Hex(string hex) => Colour4.FromHex(hex);

        private static TimeSpan Ms(double milliseconds) => ChartTime.FromMilliseconds(milliseconds);

        [Test]
        public void NotesAreColoredByLaneUnlessThePlayerChoosesTheBeat()
        {
            Assert.That(skins.ManiaNoteColours.Value, Is.EqualTo(ManiaNoteColouring.ByLane));
            Assert.That(ManiaNoteColouringOptions.Resolve(skins.CurrentVsrgSkin.Value, skins.ManiaNoteColours.Value).ByBeat, Is.False);
        }

        [TestCase(null, ManiaNoteColouring.ByLane, false)]
        [TestCase(null, ManiaNoteColouring.ByBeat, true)]
        [TestCase(true, ManiaNoteColouring.ByLane, true)]
        [TestCase(true, ManiaNoteColouring.ByBeat, true)]
        [TestCase(false, ManiaNoteColouring.ByLane, false)]
        [TestCase(false, ManiaNoteColouring.ByBeat, false)]
        public void TheLaneSkinsChoiceWinsOverThePlayers(bool? skinChoice, ManiaNoteColouring player, bool byBeat)
        {
            var skin = new SkinData { SnapColoringEnabled = skinChoice };

            Assert.That(ManiaNoteColouringOptions.Resolve(skin, player).ByBeat, Is.EqualTo(byBeat));
        }

        [Test]
        public void TheDefaultColorOfEveryDivisionIsManias()
        {
            var palette = ManiaNoteColouringOptions.Resolve(new SkinData(), ManiaNoteColouring.ByBeat).Palette;

            var colours = new[] { 1, 2, 3, 4, 6, 8, 12, 16, 0 }.Select(palette.ColourFor);

            Assert.That(colours, Is.EqualTo(new[]
            {
                "#FF4040", "#4D7CFF", "#3DDC5A", "#FFDB3B", "#FF4FC8", "#FF9A2E", "#35E6F0", "#A8A8A8", "#FFFFFF"
            }.Select(Hex)));
        }

        [Test]
        public void ASkinsColorReplacesTheDivisionItNamesAndNoOther()
        {
            var skin = new SkinData
            {
                SnapColoringEnabled = true,
                SnapColors = new Dictionary<string, object> { ["2"] = "#010203", ["4"] = 7 }
            };

            var palette = ManiaNoteColouringOptions.Resolve(skin, ManiaNoteColouring.ByLane).Palette;

            Assert.Multiple(() =>
            {
                Assert.That(palette.ColourFor(2), Is.EqualTo(Hex("#010203")));
                Assert.That(palette.ColourFor(1), Is.EqualTo(Hex("#FF4040")), "a division the skin does not name");
                Assert.That(palette.ColourFor(4), Is.EqualTo(Hex("#FFDB3B")), "a value that is no color");
            });
        }

        [Test]
        public void ATableWithoutAChoiceColorsNothing()
        {
            var skin = new SkinData { SnapColors = new Dictionary<string, object> { ["1"] = "#010203" } };

            var palette = ManiaNoteColouringOptions.Resolve(skin, ManiaNoteColouring.ByBeat).Palette;

            Assert.That(palette.ColourFor(1), Is.EqualTo(Hex("#FF4040")));
        }

        // The reader of a package fills every division with RhythmTyper's color, which must not pass for the skin's own.
        [Test]
        public void APackagedSkinsUnnamedDivisionsKeepEachModesDefault()
        {
            var orts = new OrtsSkin { Name = "Packaged" };
            var snap = new OrtsSnapColoring { Enabled = true };
            snap.Colors["1"] = "#010203";
            orts.NoteColoring.Snap = snap;

            var skin = OrtsPackage.ToSkinData(orts);
            var mania = ManiaNoteColouringOptions.Resolve(skin, ManiaNoteColouring.ByLane).Palette;
            var rhythmTyper = skins.CurrentNoteColouringFor(skin).Palette;

            Assert.Multiple(() =>
            {
                Assert.That(mania.ColourFor(1), Is.EqualTo(Hex("#010203")));
                Assert.That(mania.ColourFor(2), Is.EqualTo(Hex("#4D7CFF")));
                Assert.That(rhythmTyper.ColourFor(2), Is.EqualTo(Hex("#6666FF")));
                Assert.That(OrtsPackage.FromSkinData(skin).NoteColoring.Snap!.Colors.Keys, Is.EqualTo(new[] { "1" }),
                    "written again, the file names what it named");
            });
        }

        [Test]
        public void RhythmTypersSwitchLeavesManiaAlone()
        {
            skins.SnapColoringEnabled.Value = true;

            Assert.That(ManiaNoteColouringOptions.Resolve(skins.CurrentVsrgSkin.Value, skins.ManiaNoteColours.Value).ByBeat, Is.False);
        }

        private static BeatmapDifficulty Chart()
        {
            var chart = new BeatmapDifficulty { KeyCount = 4, Mode = GameMode.Vsrg };
            chart.TimingPoints.Add(new TimingPoint { Time = Ms(0), Bpm = 120.0 });
            chart.Notes.Add(new HitNote { Column = 0, TypeString = "tap", Time = Ms(500) });
            chart.Notes.Add(new HitNote { Column = 1, TypeString = "hold", RawStartTime = Ms(625), EndTime = Ms(1000) });
            return chart;
        }

        [Test]
        public void EachNoteTakesTheColorOfTheBeatItStartsOn()
        {
            var colours = ManiaNoteColours.For(Chart(), ManiaNoteColouringOptions.Resolve(new SkinData(), ManiaNoteColouring.ByBeat));

            Assert.Multiple(() =>
            {
                Assert.That(colours.ByBeat, Is.True);
                Assert.That(colours.Of(0), Is.EqualTo(Hex("#FF4040")));
                // RhythmTyper's hold rule does not reach here: a long note has its head's color.
                Assert.That(colours.Of(1), Is.EqualTo(Hex("#FFDB3B")));
                Assert.That(colours.Of(2), Is.Null);
            });
        }

        [Test]
        public void ByLaneNoNoteHasABeatColor()
        {
            var colours = ManiaNoteColours.For(Chart(), ManiaNoteColouringOptions.Resolve(new SkinData(), ManiaNoteColouring.ByLane));

            Assert.That((colours.ByBeat, colours.Of(0), colours.Of(1)), Is.EqualTo((false, (Colour4?)null, (Colour4?)null)));
        }

        [Test]
        public void AFramesLookUpAllocatesNothing()
        {
            var colours = ManiaNoteColours.For(Chart(), ManiaNoteColouringOptions.Resolve(new SkinData(), ManiaNoteColouring.ByBeat));
            colours.Of(0);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) colours.Of(i % 2);
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
        }
    }
}
