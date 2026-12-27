using System.Runtime.CompilerServices;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.UI.Preview;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// Charts of Rhythm Typer that play but have no identity, so that no play on them can be saved: song select says so where
    /// the scores would be, and the results say it again.
    /// </summary>
    [TestFixture]
    public class UnfitChartTests
    {
        private static Stage3UiAuditTests.HeadlessCanvas? canvas;

        private string root = "";
        private AudioManager audio = null!;
        private PlayToTheEnd? open;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            UiCapture.EnsureVulkanLoader();
            canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            canvas?.Dispose();
            canvas = null;
        }

        [SetUp]
        public void SetUp()
        {
            if (canvas == null) Assert.Ignore("no Vulkan device to draw with");
            root = Path.Combine(Path.GetTempPath(), "openrt-unfit-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            audio = new AudioManager(AudioManager.NoSoundDevice);
        }

        [TearDown]
        public void TearDown()
        {
            open?.Dispose();
            open = null;
            audio?.Dispose();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        // What the panel of scores says in place of scores, once the chart is chosen and read; null for its usual words.
        private static string? InPlaceOfScores(PlayToTheEnd game, BeatmapSet set)
        {
            var chart = set.Difficulties[0];
            game.Rig.Call("LoadChartData", set, chart);
            var panel = (ITuple)game.Rig.Call("ResolveSongSelectScores", LibraryState.Loaded, chart)!;
            return (string?)panel[2];
        }

        [TestCase("""{"key":"a","startTime":3500,"endTime":3500,"type":"hold"}""", 120.0, TestName = "AHoldOfNoLength")]
        [TestCase("""{"key":"f13","time":3500,"type":"tap"}""", 120.0, TestName = "AnUnknownKey")]
        [TestCase("", -120.0, TestName = "ANegativeTempo")]
        public void AChartWithoutAnIdentitySaysThatItsPlaysAreNotSaved(string oddNote, double bpm)
        {
            var game = open = new PlayToTheEnd(root, audio, canvas!);
            var set = game.Archive(oddNote, bpm);

            Assert.That(InPlaceOfScores(game, set), Is.EqualTo(Texts.SongSelect.PlaysUnsavable()), "before the play");
            game.Play(set);
            game.ShowResults();
            game.Saved();

            Assert.That(game.Result!.Perfect + game.Result.Marvelous, Is.GreaterThan(0), "it can be played");
            Assert.That((game.Result.SaveNotice, game.Result.CanSaveAgain), Is.EqualTo((PlaySaveNotice.ChartUnfit, false)));
            Assert.That(game.ReplayFiles, Is.Empty);
        }

        [Test]
        public void AChartWithAnIdentitySaysNothing()
        {
            var game = open = new PlayToTheEnd(root, audio, canvas!);
            var set = game.Archive("""{"key":"a","startTime":3500,"endTime":3600,"type":"hold"}""");

            Assert.That(InPlaceOfScores(game, set), Is.Null);
            game.Play(set);
            game.ShowResults();
            game.Saved();

            Assert.That((game.Result!.SaveNotice, game.Plays(set).Count), Is.EqualTo((PlaySaveNotice.None, 1)));
        }

        [Test]
        public void AChartThatIsNotReadYetIsNotCalledUnfit()
        {
            var game = open = new PlayToTheEnd(root, audio, canvas!);
            var chart = game.Archive("""{"key":"f13","time":3500,"type":"tap"}""").Difficulties[0];
            chart.IsLoaded = false;

            OpenRT.Gameplay.Recording.ChartHashResolver.Resolve(chart.ParentSet, chart);

            Assert.That(chart.HasNoIdentity, Is.False);
        }
    }
}
