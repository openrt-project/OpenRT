using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Formats;

namespace OpenRT.Tests.Library
{
    [TestFixture]
    public class SongFolderWalkTests
    {
        private TestLibraryFolder folder = null!;

        [SetUp]
        public void SetUp() => folder = new TestLibraryFolder();

        [TearDown]
        public void TearDown() => folder.Dispose();

        private static string Levels(int count) => Path.Combine(Enumerable.Range(1, count).Select(i => $"level-{i}").ToArray());

        private static void Link(string link, string target)
        {
            try
            {
                Directory.CreateSymbolicLink(link, target);
            }
            catch (IOException ex)
            {
                Assert.Ignore("This system does not let the test make a link: " + ex.Message);
            }
            catch (UnauthorizedAccessException ex)
            {
                Assert.Ignore("This system does not let the test make a link: " + ex.Message);
            }
        }

        private List<string> Found() =>
            ExternalFolderChartSource.DiscoverChartFolders(folder.External, ChartImporterRegistry.Default);

        [Test]
        public void ASongSevenFoldersDeepIsListed()
        {
            string song = folder.OsuFolder(Path.Combine(Levels(6), "song"), "Deep");

            Assert.That(Found(), Is.EqualTo(new[] { song }));
            Assert.That(folder.Load(out _).Select(s => s.Meta.SongName), Is.EqualTo(new[] { "Deep" }));
        }

        [Test]
        public void EachFolderDeeperThanTheSearchGoesIsReported()
        {
            string lost = folder.OsuFolder(Path.Combine(Levels(ExternalFolderChartSource.MaxScanDepth), "too-deep"), "Lost");
            string near = folder.OsuFolder("near", "Near");
            var skipped = new List<(string, FolderSkip)>();

            var found = ExternalFolderChartSource.WalkChartFolders(folder.External, ChartImporterRegistry.Default,
                (path, reason) => skipped.Add((path, reason))).ToList();

            Assert.That(found, Is.EqualTo(new[] { near }));
            Assert.That(skipped, Is.EqualTo(new[] { (lost, FolderSkip.TooDeep) }));
        }

        [Test]
        public void ALinkToItsOwnParentIsNotFollowedAndNoSongIsListedTwice()
        {
            string song = folder.OsuFolder(Path.Combine("pack", "song"), "Once");
            string pack = Path.GetDirectoryName(song)!;
            Link(Path.Combine(pack, "again"), pack);
            Link(Path.Combine(pack, "up"), folder.External);
            Link(Path.Combine(pack, "out"), folder.Root);

            Assert.That(Found(), Is.EqualTo(new[] { song }));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ALinkedSongFolderIsListedOnceHoweverItsTargetIsWritten(bool trailingSeparator)
        {
            string away = Path.Combine(folder.Root, "away");
            Directory.Move(folder.OsuFolder("song", "Once"), away);
            string target = trailingSeparator ? away + Path.DirectorySeparatorChar : away;
            Link(Path.Combine(folder.External, "first"), away);
            Link(Path.Combine(folder.External, "second"), target);

            Assert.That(Found(), Is.EqualTo(new[] { Path.Combine(folder.External, "first") }));
        }

        [Test]
        public void ASongAlsoReachedThroughALinkKeepsItsRealPlace()
        {
            string song = folder.OsuFolder(Path.Combine("z-real", "song"), "Once");
            Link(Path.Combine(folder.External, "a-link"), Path.GetDirectoryName(song)!);

            Assert.That(Found(), Is.EqualTo(new[] { song }));
        }
    }
}
