using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Graphics;
using OpenRT.Snapshots;

namespace OpenRT.Tests
{
    [TestFixture]
    public class SnapshotComparerTests
    {
        private static readonly RgbaPixel Grey = new(100, 100, 100, 255);

        private string root = null!;

        [SetUp]
        public void SetUp() => root = Directory.CreateTempSubdirectory("openrt-snapshot-compare-").FullName;

        [TearDown]
        public void TearDown() => Directory.Delete(root, recursive: true);

        private static RgbaImage Solid(int width, int height, RgbaPixel color) => new(width, height, color);

        private static SnapshotRules Rules(string json) => SnapshotRules.Parse(json);

        private static ShotResult Compare(RgbaImage baseline, RgbaImage run, SnapshotRules rules, string shot = "light-song-select")
            => SnapshotComparer.Compare(baseline, run, shot, rules, makeDiffImage: true).Result;

        [Test]
        public void TestIdenticalImagesAreTheSame()
        {
            var a = Solid(10, 10, Grey);
            var b = Solid(10, 10, Grey);

            var (result, diff) = SnapshotComparer.Compare(a, b, "x", SnapshotRules.Strict, makeDiffImage: true);

            Assert.That(result.Verdict, Is.EqualTo(ShotVerdict.Same));
            Assert.That(result.ComparedPixels, Is.EqualTo(100));
            Assert.That(diff, Is.Null);
        }

        [Test]
        public void TestOneDifferingPixelFailsStrictRules()
        {
            var a = Solid(10, 10, Grey);
            var b = Solid(10, 10, Grey);
            b[3, 4] = new RgbaPixel(200, 100, 100, 255);

            var (result, diff) = SnapshotComparer.Compare(a, b, "x", SnapshotRules.Strict, makeDiffImage: true);

            Assert.That(result.Verdict, Is.EqualTo(ShotVerdict.Different));
            Assert.That(result.DifferingPixels, Is.EqualTo(1));
            Assert.That(diff, Is.Not.Null);
            Assert.That(diff![3, 4], Is.EqualTo(new RgbaPixel(255, 0, 60, 255)));
        }

        [Test]
        public void TestAPixelWithinTheThresholdIsNotADifference()
        {
            var a = Solid(10, 10, Grey);
            var b = Solid(10, 10, new RgbaPixel(105, 95, 100, 255));
            var rules = Rules("""{ "defaults": { "pixelThreshold": 5 } }""");

            Assert.That(Compare(a, b, rules).Verdict, Is.EqualTo(ShotVerdict.Same));
            Assert.That(Compare(a, b, Rules("""{ "defaults": { "pixelThreshold": 4 } }""")).Verdict, Is.EqualTo(ShotVerdict.Different));
        }

        [Test]
        public void TestMaskedAreaIsLeftOutOfTheComparison()
        {
            var a = Solid(100, 100, Grey);
            var b = Solid(100, 100, Grey);
            // The bottom-right quarter changes, as an FPS readout does.
            for (int y = 50; y < 100; y++)
                for (int x = 50; x < 100; x++)
                    b[x, y] = new RgbaPixel(255, 255, 255, 255);
            var rules = Rules("""{ "masks": [ { "name": "readout", "x": 0.5, "y": 0.5, "width": 0.5, "height": 0.5 } ] }""");

            var result = Compare(a, b, rules);

            Assert.That(result.Verdict, Is.EqualTo(ShotVerdict.Same));
            Assert.That(result.ComparedPixels, Is.EqualTo(7500));
        }

        [Test]
        public void TestAMaskOnlyAppliesToTheShotsItNames()
        {
            var a = Solid(100, 100, Grey);
            var b = Solid(100, 100, Grey);
            b[90, 90] = new RgbaPixel(255, 255, 255, 255);
            var rules = Rules("""{ "masks": [ { "name": "corner", "shot": "game-*", "x": 0.5, "y": 0.5, "width": 0.5, "height": 0.5 } ] }""");

            Assert.That(Compare(a, b, rules, "game-screen").Verdict, Is.EqualTo(ShotVerdict.Same));
            Assert.That(Compare(a, b, rules, "light-hud").Verdict, Is.EqualTo(ShotVerdict.Different));
        }

        [Test]
        public void TestTheShareCapAllowsFewDifferingPixelsAndNotMany()
        {
            var a = Solid(10, 10, Grey);
            var few = Solid(10, 10, Grey);
            few[0, 0] = new RgbaPixel(255, 0, 0, 255);
            var many = Solid(10, 10, Grey);
            for (int x = 0; x < 10; x++) many[x, 0] = new RgbaPixel(255, 0, 0, 255);
            var rules = Rules("""{ "defaults": { "maxDifferingShare": 0.02 } }""");

            Assert.That(Compare(a, few, rules).Verdict, Is.EqualTo(ShotVerdict.Allowed));
            Assert.That(Compare(a, many, rules).Verdict, Is.EqualTo(ShotVerdict.Different));
        }

        [Test]
        public void TestAShotTolerancesOverrideTheDefaultsFieldByField()
        {
            var rules = Rules("""
                { "defaults": { "pixelThreshold": 8, "maxDifferingShare": 0.0 },
                  "tolerances": [ { "shot": "game-*", "maxDifferingShare": 0.5 }, { "shot": "game-screen", "pixelThreshold": 30 } ] }
                """);

            Assert.That(rules.LimitsFor("light-hud"), Is.EqualTo(new SnapshotLimits(8, 0.0)));
            Assert.That(rules.LimitsFor("game-search"), Is.EqualTo(new SnapshotLimits(8, 0.5)));
            Assert.That(rules.LimitsFor("game-screen"), Is.EqualTo(new SnapshotLimits(30, 0.5)));
        }

        [Test]
        public void TestANoisyShotIsReportedAsNoisyAndNeverFails()
        {
            var a = Solid(10, 10, Grey);
            var b = Solid(10, 10, new RgbaPixel(0, 0, 0, 255));
            var rules = Rules("""{ "noisy": [ "gameplay-judgment-*", "gameplay-dense" ] }""");

            Assert.That(Compare(a, b, rules, "gameplay-judgment-top").Verdict, Is.EqualTo(ShotVerdict.Noisy));
            Assert.That(Compare(a, b, rules, "gameplay-dense").Verdict, Is.EqualTo(ShotVerdict.Noisy));
            Assert.That(Compare(a, b, rules, "gameplay-denser").Verdict, Is.EqualTo(ShotVerdict.Different));
        }

        [Test]
        public void TestANoisyShotThatMatchesIsTheSame()
        {
            var a = Solid(10, 10, Grey);
            var b = Solid(10, 10, Grey);
            var rules = Rules("""{ "noisy": [ "gameplay-dense" ] }""");

            Assert.That(Compare(a, b, rules, "gameplay-dense").Verdict, Is.EqualTo(ShotVerdict.Same));
        }

        [Test]
        public void TestDifferentSizesAreReportedWithoutAPixelComparison()
        {
            var a = Solid(10, 10, Grey);
            var b = Solid(12, 10, Grey);

            var result = Compare(a, b, SnapshotRules.Strict);

            Assert.That(result.Verdict, Is.EqualTo(ShotVerdict.SizeMismatch));
            Assert.That(result.Detail, Does.Contain("10x10").And.Contain("12x10"));
        }

        [Test]
        public void TestFoldersAreComparedByNameIgnoringTheNumberPrefix()
        {
            string baseline = Folder("baseline"), run = Folder("run");
            Save(baseline, "05-light-hud.png", Solid(8, 8, Grey));
            Save(run, "07-light-hud.png", Solid(8, 8, Grey));

            var report = SnapshotComparer.CompareFolders(baseline, run, SnapshotRules.Strict, partialRun: false);

            Assert.That(report.Shots.Select(s => (s.Name, s.Verdict)), Is.EqualTo(new[] { ("light-hud", ShotVerdict.Same) }));
            Assert.That(report.Passed, Is.True);
        }

        [Test]
        public void TestAShotOnlyInTheBaselineIsMissingAndAShotOnlyInTheRunIsExtra()
        {
            string baseline = Folder("baseline"), run = Folder("run");
            Save(baseline, "01-old.png", Solid(8, 8, Grey));
            Save(baseline, "02-kept.png", Solid(8, 8, Grey));
            Save(run, "01-kept.png", Solid(8, 8, Grey));
            Save(run, "02-new.png", Solid(8, 8, Grey));

            var report = SnapshotComparer.CompareFolders(baseline, run, SnapshotRules.Strict, partialRun: false);

            Assert.That(report.Count(ShotVerdict.OnlyInBaseline), Is.EqualTo(1));
            Assert.That(report.Count(ShotVerdict.OnlyInRun), Is.EqualTo(1));
            Assert.That(report.Passed, Is.False);
            string lines = string.Join("\n", report.Lines());
            Assert.That(lines, Does.Contain("ERR_SNAPSHOT_MISSING: old").And.Contain("ERR_SNAPSHOT_EXTRA: new"));
        }

        [Test]
        public void TestAFilteredRunIsNotMissingTheShotsItNeverTook()
        {
            string baseline = Folder("baseline"), run = Folder("run");
            Save(baseline, "01-a.png", Solid(8, 8, Grey));
            Save(baseline, "02-b.png", Solid(8, 8, Grey));
            Save(run, "02-b.png", Solid(8, 8, Grey));

            var report = SnapshotComparer.CompareFolders(baseline, run, SnapshotRules.Strict, partialRun: true);

            Assert.That(report.Shots.Select(s => s.Name), Is.EqualTo(new[] { "b" }));
            Assert.That(report.Passed, Is.True);
        }

        [Test]
        public void TestADifferingShotGetsADiffImageInsideTheRunFolderThatIsNotAShot()
        {
            string baseline = Folder("baseline"), run = Folder("run");
            Save(baseline, "01-a.png", Solid(8, 8, Grey));
            Save(run, "01-a.png", Solid(8, 8, new RgbaPixel(0, 0, 0, 255)));

            var report = SnapshotComparer.CompareFolders(baseline, run, SnapshotRules.Strict, partialRun: false);

            string diffPath = Path.Combine(run, SnapshotComparer.DiffFolderName, "a.png");
            Assert.That(report.Shots.Single().DiffImagePath, Is.EqualTo(diffPath));
            Assert.That(File.Exists(diffPath), Is.True);
            Assert.That(SnapshotComparer.IndexShots(run).Keys, Is.EqualTo(new[] { "a" }));
        }

        [Test]
        public void TestAFileThatIsNotAnImageIsReportedAsUnreadable()
        {
            string baseline = Folder("baseline"), run = Folder("run");
            Save(baseline, "01-a.png", Solid(8, 8, Grey));
            File.WriteAllText(Path.Combine(run, "01-a.png"), "not a png");

            var report = SnapshotComparer.CompareFolders(baseline, run, SnapshotRules.Strict, partialRun: false);

            Assert.That(report.Shots.Single().Verdict, Is.EqualTo(ShotVerdict.Unreadable));
            Assert.That(string.Join("\n", report.Lines()), Does.Contain("ERR_SNAPSHOT_UNREADABLE: a"));
        }

        [Test]
        public void TestATruncatedOrEmptyShotIsReportedAsUnreadableOnEitherSide()
        {
            byte[] whole = TestImages.Png(TestImages.Gradient(32, 32));
            byte[][] broken = [whole[..(whole.Length / 2)], whole[..10], [], TestImages.RandomBytes()];

            for (int i = 0; i < broken.Length; i++)
            {
                string baseline = Folder("baseline" + i), run = Folder("run" + i);
                Save(baseline, "01-a.png", TestImages.Gradient(32, 32));
                File.WriteAllBytes(Path.Combine(run, "01-a.png"), broken[i]);

                var runBroken = SnapshotComparer.CompareFolders(baseline, run, SnapshotRules.Strict, partialRun: false);
                Assert.That(runBroken.Shots.Single().Verdict, Is.EqualTo(ShotVerdict.Unreadable), $"broken run shot {i}");
                Assert.That(runBroken.Shots.Single().Detail, Does.StartWith("run shot:"), $"broken run shot {i}");

                File.WriteAllBytes(Path.Combine(baseline, "01-a.png"), broken[i]);
                Save(run, "01-a.png", TestImages.Gradient(32, 32));

                var baselineBroken = SnapshotComparer.CompareFolders(baseline, run, SnapshotRules.Strict, partialRun: false);
                Assert.That(baselineBroken.Shots.Single().Verdict, Is.EqualTo(ShotVerdict.Unreadable), $"broken baseline shot {i}");
                Assert.That(baselineBroken.Shots.Single().Detail, Does.StartWith("baseline shot:"), $"broken baseline shot {i}");
            }
        }

        [Test]
        public void TestTheDiffPictureDecodesBackToWhatCompareDrew()
        {
            string baseline = Folder("baseline"), run = Folder("run");
            Save(baseline, "01-a.png", Solid(8, 8, Grey));
            var changed = Solid(8, 8, Grey);
            changed[2, 5] = new RgbaPixel(255, 255, 255, 255);
            Save(run, "01-a.png", changed);

            var report = SnapshotComparer.CompareFolders(baseline, run, SnapshotRules.Strict, partialRun: false);

            Assert.That(ImageDecoding.DecodeFile(report.Shots.Single().DiffImagePath!, out var diff), Is.EqualTo(ImageReadStatus.Ok));
            var (_, expected) = SnapshotComparer.Compare(Solid(8, 8, Grey), changed, "a", SnapshotRules.Strict, makeDiffImage: true);
            Assert.That(diff!.Pixels, Is.EqualTo(expected!.Pixels));
        }

        [Test]
        public void TestRulesThatAreOutOfRangeAreRejectedWithTheirCode()
        {
            Assert.That(() => Rules("""{ "defaults": { "pixelThreshold": 300 } }"""), Throws.TypeOf<InvalidDataException>().With.Message.Contains("ERR_SNAPSHOT_RULES_INVALID"));
            Assert.That(() => Rules("""{ "defaults": { "maxDifferingShare": 1.5 } }"""), Throws.TypeOf<InvalidDataException>().With.Message.Contains("ERR_SNAPSHOT_RULES_INVALID"));
            Assert.That(() => Rules("""{ "masks": [ { "name": "x", "x": 0.9, "y": 0, "width": 0.5, "height": 1 } ] }"""), Throws.TypeOf<InvalidDataException>());
            Assert.That(() => Rules("""{ "masks": [ { "name": "x", "x": 0 } ] }"""), Throws.TypeOf<InvalidDataException>());
            Assert.That(() => Rules("not json"), Throws.TypeOf<InvalidDataException>());
            Assert.That(() => SnapshotRules.Load(Path.Combine(root, "missing.json")), Throws.TypeOf<InvalidDataException>().With.Message.Contains("ERR_SNAPSHOT_RULES_INVALID"));
        }

        [Test]
        public void TestTheShippedRulesMaskTheReadoutAndAllowTheDeliberateSkinErrors()
        {
            var rules = SnapshotRules.Load(SnapshotRules.DefaultPath);

            var mask = rules.MasksFor("light-song-select").Single();
            Assert.That((mask.X, mask.Y), Is.EqualTo((0.74, 0.84)));
            Assert.That(mask.X + mask.Width, Is.EqualTo(1.0).Within(1e-9));
            Assert.That(mask.Y + mask.Height, Is.EqualTo(1.0).Within(1e-9));
            Assert.That(rules.IsErrorCodeAllowed("ERR_SKIN_ARCHIVE_UNREADABLE"), Is.True);
            Assert.That(rules.IsErrorCodeAllowed("ERR_SKIN_IMPORT_FAILED"), Is.True);
            Assert.That(rules.IsErrorCodeAllowed("ERR_SNAPSHOT_DENSE_RUN_NO_CHART"), Is.False);
            Assert.That(rules.IsNoisy("gameplay-judgment-top"), Is.True);
            Assert.That(rules.IsNoisy("gameplay-key-look-per-key"), Is.True);
            Assert.That(rules.IsNoisy("game-volume-gameplay"), Is.True);
            Assert.That(rules.IsNoisy("light-song-select"), Is.False);
        }

        private string Folder(string name) => Directory.CreateDirectory(Path.Combine(root, name)).FullName;

        private static void Save(string folder, string file, RgbaImage image) => PngFile.Write(Path.Combine(folder, file), image.Pixels, image.Width, image.Height);
    }
}
