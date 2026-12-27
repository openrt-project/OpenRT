using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.MapDownloads;

namespace OpenRT.Tests.MapDownloads
{
    /// <summary>Downloaded maps as the game's own update step takes them into the library.</summary>
    [TestFixture]
    public class MapDownloadGameTests
    {
        private DownloadWorld world = null!;
        private ScreenRig rig = null!;

        [SetUp]
        public void SetUp()
        {
            world = new DownloadWorld();
            rig = new ScreenRig();
            rig.Set("mapDownloads", world.Service);
        }

        [TearDown]
        public void TearDown()
        {
            // The game's end disposes the service, which the world then only cleans up after.
            rig.Dispose();
            world.Dispose();
        }

        private bool ReloadDue => rig.Get<bool>("libraryReloadDue");

        private void Step() => rig.Call("UpdateMapDownloads");

        [Test]
        public void ADownloadedMapHasTheLibraryReadAgainEvenAwayFromSongSelect()
        {
            rig.Screen = ScreenState.Results;
            var map = DownloadWorld.RhythmTyper();
            var listed = world.Listed(map);
            world.Service.Downloads.Add(listed);

            HangGuard.Until(() =>
            {
                Step();
                return ReloadDue;
            }, "the library to be due for reading");

            Assert.That(world.State(), Is.EqualTo(new DownloadState.Done(DownloadOutcome.Installed)));
            Assert.That(rig.Call("SelectDownloadedMap", listed), Is.True);
            Assert.That(rig.Get<DroppedFile>("dropSelection").Destination, Is.EqualTo(world.Service.FileOf(listed.Number)));
        }

        [Test]
        public void AMapThatLandsWhileTheLibraryIsReadWaitsForTheEndOfTheRead()
        {
            rig.Set("libraryLoading", true);
            world.Service.Downloads.Add(world.Listed(DownloadWorld.RhythmTyper()));
            HangGuard.Until(() =>
            {
                Step();
                return world.State() is DownloadState.Done;
            }, "the map to be downloaded");
            Step();

            Assert.That(ReloadDue, Is.False, "the read goes on");

            rig.Set("libraryLoading", false);
            Step();
            Assert.That(ReloadDue, Is.True);
        }

        [Test]
        public void AMapThePlayerLacksCannotBeSelected()
        {
            var listed = world.Listed(DownloadWorld.RhythmTyper());

            Assert.That(rig.Call("SelectDownloadedMap", listed), Is.False);
            Assert.That(ReloadDue, Is.False);
        }
    }
}
