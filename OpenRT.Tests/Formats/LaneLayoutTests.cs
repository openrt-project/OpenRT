using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Formats.Importers;
using OpenRT.Gameplay.Drawables;
using OpenRT.Input;
using OpenRT.Skinning;
using Veldrid;

namespace OpenRT.Tests.Formats
{
    /// <summary>Lane layouts: their names, which ones interchange, and the own layout of charts from every source.</summary>
    [TestFixture]
    public class LaneLayoutTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-layout-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        // Every layout of the four shapes the name formula has, for 1 to 18 lanes.
        private static IEnumerable<(KeymodeKey Layout, string Name)> EveryShape()
        {
            for (int n = 1; n <= KeymodeKey.MaxVsrgKeyCount; n++)
            {
                yield return (KeymodeKey.Vsrg(n), $"{n}K");
                if (n >= 2) yield return (KeymodeKey.Vsrg(n, 1UL), $"{n - 1}K+1");
                if (n % 2 == 0) yield return (KeymodeKey.Double(n), $"{n / 2}K Double");
                if (n % 2 == 0 && n >= 4) yield return (KeymodeKey.Vsrg(n, KeymodeKey.EdgeScratches(n)), $"{n - 2}K+2");
            }
        }

        [Test]
        public void EveryLayoutIsNamedByOneFormulaAndReadBackFromItsName()
        {
            var seen = new HashSet<KeymodeKey>();
            foreach (var (layout, name) in EveryShape())
            {
                Assert.That(layout.IsValid, Is.True, name);
                Assert.That(layout.Label, Is.EqualTo(name));
                Assert.That(seen.Add(layout), Is.True, name);
                Assert.That(KeymodeKey.TryParse(name, out var read), Is.True, name);
                Assert.That(read, Is.EqualTo(layout), name);
                Assert.That(KeymodeKey.TryParse($"  {name.ToLowerInvariant()} ", out read) && read == layout, Is.True, name);
            }
        }

        [TestCase("8K", 8, 0UL, false)]
        [TestCase("5K+1", 6, 1UL, false)]
        [TestCase("10K+2", 12, 1UL | (1UL << 11), true)]
        [TestCase("14K+2", 16, 1UL | (1UL << 15), true)]
        [TestCase("16K", 16, 0UL, false)]
        [TestCase("4K Double", 8, 0UL, true)]
        public void ANameGivesItsLanesScratchesAndHalves(string name, int lanes, ulong scratches, bool halves)
        {
            Assert.That(KeymodeKey.TryParse(name, out var layout), Is.True);
            Assert.That((layout.KeyCount, layout.ScratchMask, layout.IsDouble), Is.EqualTo((lanes, scratches, halves)));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("Typing")]
        [TestCase("19K")]
        [TestCase("0K+1")]
        [TestCase("10K Double")]
        [TestCase("4K+1 Double")]
        [TestCase("18K+1")]
        [TestCase("4K+")]
        public void AnUnknownNameIsNoLayout(string? name)
        {
            Assert.That(KeymodeKey.TryParse(name, out _), Is.False);
        }

        [Test]
        public void HalvesNeedAnEvenNumberOfLanesAndScratchesThatMirror()
        {
            Assert.That(KeymodeKey.Double(7).IsDouble, Is.False);
            Assert.That(KeymodeKey.Double(8, 1UL).IsDouble, Is.False);
            Assert.That(KeymodeKey.Double(8, (1UL << 3) | (1UL << 4)).IsDouble, Is.True);
            Assert.That(KeymodeKey.Vsrg(12, KeymodeKey.EdgeScratches(12)), Is.EqualTo(KeymodeKey.Double(12, KeymodeKey.EdgeScratches(12))));
        }

        [Test]
        public void InterchangeableLayoutsAreThoseWithAsManyLanes()
        {
            var layouts = EveryShape().Select(shape => shape.Layout).Append(KeymodeKey.Typing).ToList();
            foreach (var a in layouts)
            {
                Assert.That(a.IsInterchangeableWith(a), Is.True, a.Label);
                foreach (var b in layouts)
                {
                    Assert.That(a.IsInterchangeableWith(b), Is.EqualTo(a.Mode == b.Mode && a.KeyCount == b.KeyCount), $"{a.Label} {b.Label}");
                    Assert.That(a.IsInterchangeableWith(b), Is.EqualTo(b.IsInterchangeableWith(a)));
                    foreach (var c in layouts.Where(c => a.IsInterchangeableWith(b) && b.IsInterchangeableWith(c)))
                        Assert.That(a.IsInterchangeableWith(c), Is.True);
                }
            }
        }

        [Test]
        public void APlayStoresHalvesOnlyWhereItsLanesAndScratchesDoNotSayThem()
        {
            foreach (var (layout, _) in EveryShape())
            {
                Assert.That(KeymodeKey.OfPlay(layout.Mode, layout.KeyCount, layout.ScratchMask, layout.StoredHalves), Is.EqualTo(layout), layout.Label);
                Assert.That(layout.StoredHalves, Is.EqualTo(layout.IsDouble && !layout.HasScratch ? 2 : 0), layout.Label);
            }
            // A play may say that its lanes form one block.
            Assert.That(KeymodeKey.OfPlay(GameMode.Vsrg, 8, 0UL, 1), Is.EqualTo(KeymodeKey.Vsrg(8)));
        }

        [TestCase(6, "5K+1, 6K")]
        [TestCase(8, "7K+1, 8K, 4K Double")]
        [TestCase(10, "10K, 5K Double")]
        [TestCase(12, "10K+2, 12K, 6K Double")]
        [TestCase(14, "14K, 7K Double")]
        [TestCase(16, "14K+2, 16K, 8K Double")]
        [TestCase(18, "18K, 9K Double")]
        public void TheNamedLayoutsOfALaneCount(int lanes, string names)
        {
            var layouts = KeymodeKey.LayoutsWith(lanes);

            Assert.That(string.Join(", ", layouts.Select(layout => layout.Label)), Is.EqualTo(names));
            Assert.That(layouts, Is.Ordered);
        }

        [Test]
        public void EveryOtherLaneCountHasOneLayout()
        {
            foreach (int lanes in new[] { 1, 2, 3, 4, 5, 7, 9, 11, 13, 15, 17 })
                Assert.That(KeymodeKey.LayoutsWith(lanes), Is.EqualTo(new[] { KeymodeKey.Vsrg(lanes) }), $"{lanes}");
        }

        [Test]
        public void AFileThatNamesNeitherScratchNorHalvesIsReadAsOsuReadsItsCharts()
        {
            for (int lanes = 1; lanes <= KeymodeKey.MaxVsrgKeyCount; lanes++)
            {
                string expected = lanes > 10 && lanes % 2 == 0 ? $"{lanes / 2}K Double" : $"{lanes}K";
                Assert.That(new OrtmChart { Mode = GameMode.Vsrg, KeyCount = lanes }.Keymode.Label, Is.EqualTo(expected));
                Assert.That(new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = lanes }.Keymode.Label, Is.EqualTo(expected));
            }
            Assert.That(new OrtmChart { Mode = GameMode.Vsrg, KeyCount = 8, TwoHalves = true }.Keymode.Label, Is.EqualTo("4K Double"));
        }

        [TestCase(4, "", "4K")]
        [TestCase(6, "", "6K")]
        [TestCase(6, "0", "6K")]
        [TestCase(6, "1", "5K+1")]
        [TestCase(7, "1", "7K")]
        [TestCase(8, "", "8K")]
        [TestCase(8, "0", "8K")]
        [TestCase(8, "1", "7K+1")]
        [TestCase(10, "1", "10K")]
        [TestCase(11, "", "11K")]
        [TestCase(12, "0", "6K Double")]
        [TestCase(12, "1", "10K+2")]
        [TestCase(14, "", "7K Double")]
        [TestCase(14, "1", "7K Double")]
        [TestCase(15, "1", "15K")]
        [TestCase(16, "0", "8K Double")]
        [TestCase(16, "1", "14K+2")]
        [TestCase(18, "1", "9K Double")]
        public void AnOsuChartHasTheLayoutItsSpecialStyleSays(int keys, string specialStyle, string layout)
        {
            var chart = new ManiaChartImporter().ImportFile(Osu(keys, specialStyle)).Map!.Charts.Single();

            Assert.That(chart.ScratchMask, Is.Zero, "the play map names no scratch");
            Assert.That(chart.TwoHalves, Is.False);
            Assert.That(chart.Keymode.Label, Is.EqualTo(layout));
        }

        [TestCase(6, "5K+1")]
        [TestCase(8, "7K+1")]
        [TestCase(12, "10K+2")]
        [TestCase(16, "14K+2")]
        public void TheSpecialStyleIsNoPartOfTheChartsIdentityAndAPackageKeepsIt(int keys, string layout)
        {
            var plain = new ManiaChartImporter().ImportFile(Osu(keys, "0")).Map!.Charts.Single();
            var marked = new ManiaChartImporter().ImportFile(Osu(keys, "1")).Map!.Charts.Single();
            Write("audio.ogg", "sound");
            string package = Path.Combine(root, "marked.ortm");
            Assert.That(new ManiaChartImporter().ConvertToOrtm(Osu(keys, "1"), package).Succeeded, Is.True);

            var read = OrtmPackage.Read(package).Map;
            var chart = read.Charts.Single();

            Assert.That(marked.ChartHash, Is.EqualTo(plain.ChartHash).And.Not.Empty);
            Assert.That(chart.ChartHash, Is.EqualTo(plain.ChartHash));
            Assert.That((chart.ScratchMask, chart.Keymode.Label), Is.EqualTo((0UL, layout)));
            Assert.That(OrtmPackage.ToBeatmapSet(OrtmPackage.Read(package), package, loadNotes: false).Difficulties.Single().Keymode.Label,
                Is.EqualTo(layout));
        }

        [TestCase(8, "8K")]
        [TestCase(12, "6K Double")]
        [TestCase(18, "9K Double")]
        public void APackageStoresNoLayoutThatAnOsuFileDoesNotSay(int keys, string layout)
        {
            Write("audio.ogg", "sound");
            string package = Path.Combine(root, "silent.ortm");
            Assert.That(new ManiaChartImporter().ConvertToOrtm(Osu(keys, ""), package).Succeeded, Is.True);

            var read = OrtmPackage.Read(package);
            var chart = read.Map.Charts.Single();
            var listed = OrtmPackage.ToBeatmapSet(read, package, loadNotes: false).Difficulties.Single();

            Assert.That((chart.ScratchMask, chart.LayoutScratchMask, chart.TwoHalves), Is.EqualTo((0UL, 0UL, false)));
            Assert.That(read.Map.FormatMinorVersion, Is.EqualTo(OrtmPackage.CurrentMinorVersion), "no layout key is written");
            Assert.That((listed.ScratchMask, listed.TwoHalves), Is.EqualTo((0UL, false)));
            Assert.That((chart.Keymode.Label, listed.Keymode.Label), Is.EqualTo((layout, layout)));
        }

        [Test]
        public void TheReadingOfAnEarlierBuildHasTheSameLayout()
        {
            // The times of a file this old are read differently today, so its saved plays are watched on the earlier reading.
            string old = Write("old.osu", File.ReadAllText(Osu(8, "1")).Replace("osu file format v14", "osu file format v3"));

            var imported = new ManiaChartImporter().ImportFile(old);

            Assert.That(imported.EarlierCharts.Single()!.Keymode, Is.EqualTo(imported.Map!.Charts.Single().Keymode));
            Assert.That(imported.Map.Charts.Single().Keymode.Label, Is.EqualTo("7K+1"));
        }

        [TestCase("plain", false)]
        [TestCase("special style", true)]
        [TestCase("two halves", true)]
        public void APackageWithALayoutKeyIsWrittenAtTheMinorVersionThatHasIt(string chart, bool later)
        {
            Write("audio.ogg", "sound");
            string package = Path.Combine(root, "versioned.ortm");
            var converted = chart == "two halves"
                ? new StepChartImporter().ConvertToOrtm(Write("song.ssc",
                    "#TITLE:T;\n#MUSIC:audio.ogg;\n#BPMS:0=120;\n#NOTEDATA:;\n#STEPSTYPE:dance-double;\n#DIFFICULTY:Hard;\n#METER:5;\n#NOTES:\n10000001\n;\n"), package)
                : new ManiaChartImporter().ConvertToOrtm(Osu(8, chart == "plain" ? "0" : "1"), package);
            Assert.That(converted.Succeeded, Is.True);

            var map = OrtmPackage.Read(package).Map;

            Assert.That(map.FormatMajorVersion, Is.EqualTo(2));
            Assert.That(map.FormatMinorVersion, Is.EqualTo(later ? OrtmPackage.LaneLayoutMinorVersion : OrtmPackage.CurrentMinorVersion));
        }

        [TestCase(8, 1UL << 8, 0UL)]
        [TestCase(8, 1UL, 2UL)]
        public void APackageRefusesLayoutScratchesThatDoNotFit(int lanes, ulong layoutScratches, ulong laneRoles)
        {
            var map = new ManiaChartImporter().ImportFile(Osu(lanes, "1")).Map!;
            map.Charts[0].ScratchMask = laneRoles;
            map.Charts[0].LayoutScratchMask = layoutScratches;

            var refused = Assert.Throws<InvalidDataException>(() => OrtmPackage.EncodeMapCbor(map));

            Assert.That(refused!.Message, Does.StartWith("ERR_ORTM_CHART_INVALID"));
        }

        [TestCase("dance-single", "4K")]
        [TestCase("dance-double", "4K Double")]
        [TestCase("dance-solo", "6K")]
        [TestCase("pump-single", "5K")]
        [TestCase("kb7-single", "7K")]
        [TestCase("pnm-nine", "9K")]
        public void AStepChartIsReadByItsStepType(string stepType, string layout)
        {
            string row = new('1', layout == "4K Double" ? 8 : int.Parse(layout[..1]));
            string path = Write("song.ssc",
                $"#TITLE:T;\n#MUSIC:audio.ogg;\n#BPMS:0=120;\n#NOTEDATA:;\n#STEPSTYPE:{stepType};\n#DIFFICULTY:Hard;\n#METER:5;\n#NOTES:\n{row}\n;\n");

            var chart = new StepChartImporter().ImportFile(path).Map!.Charts.Single();

            Assert.That(chart.Keymode.Label, Is.EqualTo(layout));
            Assert.That(chart.TwoHalves, Is.EqualTo(layout == "4K Double"));
        }

        [TestCase("a.bms", "16 11 12 13 14 15", "5K+1", false)]
        [TestCase("a.bms", "16 11 12 13 14 15 18 19", "7K+1", false)]
        [TestCase("a.bms", "16 11 12 13 14 15 21 22 23 24 25 26", "10K+2", true)]
        [TestCase("a.bms", "16 11 12 13 14 15 18 19 21 22 23 24 25 28 29 26", "14K+2", true)]
        [TestCase("a.pms", "11 12 13 14 15 22 23 24 25", "9K", false)]
        [TestCase("a.pms", "11 12 13 14 15 18 19 16 17 21 22 23 24 25 28 29 26 27", "9K Double", true)]
        public void AMeasureChartIsReadByTheChannelsItUses(string file, string channels, string layout, bool halves)
        {
            string body = "#BPM 120\n" + string.Concat(channels.Split(' ')
                .Select((channel, measure) => $"#{measure:000}{channel}:{string.Concat(Enumerable.Repeat("01", 12))}\n"));

            var chart = new MeasureChartImporter().ImportFile(Write(file, body)).Map!.Charts.Single();

            Assert.That(chart.Keymode.Label, Is.EqualTo(layout));
            Assert.That(chart.TwoHalves, Is.EqualTo(halves));
        }

        [Test]
        public void APackageKeepsTheHalvesBesideTheChartsIdentity()
        {
            string path = Write("song.ssc",
                "#TITLE:T;\n#MUSIC:audio.ogg;\n#BPMS:0=120;\n#NOTEDATA:;\n#STEPSTYPE:dance-double;\n#DIFFICULTY:Hard;\n#METER:5;\n#NOTES:\n10000001\n;\n");
            Write("audio.ogg", "sound");
            string package = Path.Combine(root, "double.ortm");
            Assert.That(new StepChartImporter().ConvertToOrtm(path, package).Succeeded, Is.True);

            var read = OrtmPackage.Read(package).Map;
            var chart = read.Charts.Single();

            Assert.That(chart.Keymode.Label, Is.EqualTo("4K Double"));
            Assert.That((read.FormatMajorVersion, read.FormatMinorVersion), Is.EqualTo((2, OrtmPackage.LaneLayoutMinorVersion)));
            var oneBlock = new OrtmChart { Name = chart.Name, Play = chart.Play };
            Assert.That(chart.ChartHash, Is.EqualTo(ChartIdentity.ComputeFromModel(read.TimingPoints, oneBlock.Play)));
        }

        [Test]
        public void EveryLayoutHasDefaultKeys()
        {
            Key[] eight = { Key.A, Key.S, Key.D, Key.F, Key.J, Key.K, Key.L, Key.Semicolon };
            Assert.That(Keys(KeymodeKey.Double(8)), Is.EqualTo(eight));
            Assert.That(Keys(KeymodeKey.Vsrg(8)), Is.EqualTo(eight));
            Assert.That(Keys(KeymodeKey.Vsrg(6)), Is.EqualTo(new[] { Key.S, Key.D, Key.F, Key.J, Key.K, Key.L }));
            Assert.That(Keys(KeymodeKey.Vsrg(6, 1UL)), Is.EqualTo(new[] { Key.A, Key.D, Key.F, Key.Space, Key.J, Key.K }));
            Assert.That(Keys(KeymodeKey.Vsrg(8, 1UL)), Is.EqualTo(new[] { Key.A, Key.S, Key.D, Key.F, Key.Space, Key.J, Key.K, Key.L }));
            Assert.That(VsrgKeybindMap.CreateDefault(KeymodeKey.Vsrg(8, 1UL)).GetBinding(0).AlternateKey, Is.EqualTo(Key.ShiftLeft));
            var right = VsrgKeybindMap.CreateDefault(KeymodeKey.Vsrg(6, 1UL), ScratchSide.Right).GetBinding(0);
            Assert.That((right.PrimaryKey, right.AlternateKey), Is.EqualTo((Key.Semicolon, (Key?)Key.ShiftRight)));

            static Key[] Keys(KeymodeKey layout)
            {
                var map = VsrgKeybindMap.CreateDefault(layout);
                return Enumerable.Range(0, layout.KeyCount).Select(lane => map.GetBinding(lane).PrimaryKey).ToArray();
            }
        }

        [Test]
        public void EachHalfOfADoubleIsColoredAsItsSingleLayout()
        {
            var four = VsrgSkinData.DefaultPaletteForKeymode(KeymodeKey.Vsrg(4));
            Assert.That(VsrgSkinData.DefaultPaletteForKeymode(KeymodeKey.Double(8)), Is.EqualTo(four.Concat(four)));

            var fifteen = VsrgSkinData.DefaultPaletteForKeymode(KeymodeKey.Vsrg(8, 1UL));
            Assert.That(VsrgSkinData.DefaultPaletteForKeymode(KeymodeKey.Vsrg(16, KeymodeKey.EdgeScratches(16))),
                Is.EqualTo(fifteen.Concat(Enumerable.Reverse(fifteen))));
        }

        [TestCase("4K Double")]
        [TestCase("5K Double")]
        [TestCase("10K+2")]
        [TestCase("14K+2")]
        [TestCase("9K Double")]
        public void TwoHalvesStandApartInsideTheScreen(string name)
        {
            Assert.That(KeymodeKey.TryParse(name, out var layout), Is.True);
            foreach (var (width, height) in new[] { (1920, 1080), (1280, 720) })
            {
                var lanes = VsrgPlayfieldLayout.Compute(width, height, layout.KeyCount, layout.ScratchMask,
                    twoHalves: true).VisualColumns;
                float spacing = lanes[1].X - lanes[0].Right;
                for (int i = 1; i < lanes.Count; i++)
                {
                    float space = lanes[i].X - lanes[i - 1].Right;
                    if (i == layout.KeyCount / 2) Assert.That(space, Is.GreaterThan(spacing + 8f), "between the halves");
                    else Assert.That(space, Is.EqualTo(spacing).Within(0.01f), $"lane {i}");
                }
                Assert.That(lanes[0].X, Is.GreaterThanOrEqualTo(0f));
                Assert.That(lanes[^1].Right, Is.LessThanOrEqualTo(width));
            }
        }

        [Test]
        public void TheArrowsOfFourKeyDoublePointTheSameWayInBothHalves()
        {
            var layout = VsrgPlayfieldLayout.Compute(1920, 1080, 8, noteShape: "arrow", twoHalves: true);
            var forms = layout.VisualColumns.Select(column => layout.FormOf(column)).ToList();

            Assert.That(forms.Take(4), Is.EqualTo(new[] { VsrgNoteForm.ArrowLeft, VsrgNoteForm.ArrowDown, VsrgNoteForm.ArrowUp, VsrgNoteForm.ArrowRight }));
            Assert.That(forms.Skip(4), Is.EqualTo(forms.Take(4)));
            Assert.That(VsrgNoteShapes.FormOf("arrow", scratch: false, 3, 6, twoHalves: true),
                Is.EqualTo(VsrgNoteShapes.FormOf("arrow", scratch: false, 0, 3)), "each half counts for itself");
        }

        private string Osu(int keys, string specialStyle)
        {
            string mark = specialStyle.Length > 0 ? $"SpecialStyle: {specialStyle}\n" : "";
            return Write($"chart{keys}-{specialStyle}.osu",
                $"osu file format v14\n[General]\nAudioFilename: audio.ogg\nMode: 3\n{mark}[Difficulty]\nCircleSize:{keys}\n"
                + "[TimingPoints]\n0,500,4,1,0,100,1,0\n[HitObjects]\n0,192,1000,1,0,0:0:0:0:\n");
        }

        private string Write(string name, string text)
        {
            string path = Path.Combine(root, name);
            File.WriteAllText(path, text);
            return path;
        }
    }
}
