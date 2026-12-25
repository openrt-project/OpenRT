using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Rating;
using OpenRT.Skinning;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using OpenRT.UI.Kit;
using OpenRT.Updates;

namespace OpenRT.Tests
{
    /// <summary>The check for newer versions as the game's update step runs it, with a stand-in for the list of releases.</summary>
    [TestFixture]
    public class UpdateNoticeGameTests
    {
        private sealed class Releases : IReleaseFeed
        {
            public Task<ReleaseAnswer> AskAsync(CancellationToken cancel) =>
                Task.FromResult<ReleaseAnswer>(new ReleaseAnswer.Listed(null, 0));
        }

        private static readonly DateTimeOffset Now = new(2030, 5, 2, 12, 0, 0, TimeSpan.Zero);

        private ScreenRig rig = null!;
        private UpdateChecker checker = null!;

        [SetUp]
        public void SetUp()
        {
            rig = new ScreenRig();
            rig.Set("odRatings", new OdOverrideRatings());
            // The update step asks for the window's size, which without a window only this field can give.
            var shape = typeof(Game).GetNestedType("WindowShape", BindingFlags.NonPublic)!;
            rig.Set("snapshotShape", Activator.CreateInstance(shape, 1920u, 1080u));
            checker = new UpdateChecker(new Releases(), rig.Skins.Updates, rig.Toasts, "0.1.0-alpha.1", () => Now, _ => { }, _ => { });
            rig.Set("updateChecker", checker);
        }

        [TearDown]
        public void TearDown()
        {
            checker.Dispose();
            rig.Dispose();
        }

        private void Step() => rig.Call("Update");

        // A newer version is already known, so that nothing has to be asked.
        private void KnowANewerVersion()
        {
            rig.Skins.Updates.Newest.Value = "0.1.0-alpha.2";
            rig.Skins.Updates.LastAsked.Value = Now.ToUnixTimeSeconds();
        }

        [Test]
        public void NothingIsAskedBeforeTheSongsHaveLoaded()
        {
            rig.Set("libraryApplied", false);
            Step();
            Assert.That((checker.Pending, rig.Skins.Updates.LastAsked.Value), Is.EqualTo(((Task?)null, 0L)));

            rig.Set("libraryApplied", true);
            Step();

            Assert.That(rig.Skins.Updates.LastAsked.Value, Is.EqualTo(Now.ToUnixTimeSeconds()));
        }

        [Test]
        public void NothingIsAskedDuringAPlay()
        {
            rig.Screen = ScreenState.Gameplay;
            // A paused play, whose background work is already held back, needs no chart for a step.
            rig.Set("paused", true);
            rig.Set("ratingsPausedForPlay", true);

            Step();

            Assert.That((checker.Pending, rig.Skins.Updates.LastAsked.Value), Is.EqualTo(((Task?)null, 0L)));
        }

        [Test]
        public void TheNoticeShowsOnSongSelectTheMusicScreenAndTheProfile()
        {
            KnowANewerVersion();

            Step();
            Assert.That(rig.Toasts.HasNotice, Is.True, "song select");

            rig.Call("OpenMusic");
            Step();
            Assert.That(rig.Toasts.HasNotice, Is.True, "music");

            rig.Call("OpenProfile");
            Step();
            Assert.That(rig.Toasts.HasNotice, Is.True, "profile");
        }

        [TestCase("results")]
        [TestCase("settings page")]
        [TestCase("settings panel")]
        [TestCase("mods")]
        [TestCase("rulesets")]
        [TestCase("skin gallery")]
        public void TheNoticeIsAwayFromEverythingElse(string place)
        {
            KnowANewerVersion();
            using var skins = new UiSkinLibrary(UiSkinLoader.DefaultDirectory, watch: false);
            Step();
            Assert.That(rig.Toasts.HasNotice, Is.True);

            switch (place)
            {
                case "results":
                    rig.Screen = ScreenState.Results;
                    break;
                case "settings page":
                    rig.Call("OpenSettings");
                    break;
                case "settings panel":
                    rig.Call("OpenSettingsSidebar");
                    break;
                case "mods":
                    rig.Call("OpenMods");
                    break;
                case "rulesets":
                    rig.Call("OpenRulesetManager");
                    break;
                default:
                    rig.Set("skinGallery", new SkinGallery(skins, _ => PreviewData.Samples(), rig.Skins) { IsOpen = true });
                    break;
            }
            Step();

            Assert.That(rig.Toasts.HasNotice, Is.False);
        }
    }
}
