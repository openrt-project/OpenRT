using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Skinning;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT.Tests
{
    /// <summary>The player's choices for a Mania long note that was let go: what they start as, how they are kept and listed.</summary>
    [TestFixture]
    public class HeldAgainSettingTests
    {
        private string dir = "";

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-held-again-setting-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        private SkinManager Skins() => new(Path.Combine(dir, "Skins"));

        private static void Bind(SettingsStore store, SkinManager skins)
        {
            store.Bind("gameplay.maniaHeldAgain", skins.ManiaHeldAgain);
            store.Bind("gameplay.maniaLetGoColour", skins.ManiaLetGoColour);
            store.Bind("gameplay.maniaHeldAgainColour", skins.ManiaHeldAgainColour);
        }

        [Test]
        public void ANoteHeldAgainLightsUpUntilThePlayerChoosesOtherwise()
        {
            var skins = Skins();

            Assert.That(skins.ManiaHeldAgain.Value, Is.EqualTo(ManiaHeldAgainLook.LightsUp));
            Assert.That(skins.ManiaLetGoColourValue, Is.EqualTo(Colour4.FromHex(DefaultColours.LetGoHold)));
            Assert.That(skins.ManiaHeldAgainColourValue, Is.EqualTo(Colour4.FromHex(DefaultColours.HeldAgainHold)));
        }

        [Test]
        public void TheChoicesAreSavedAndRestored()
        {
            var skins = Skins();
            using (var store = new SettingsStore(dir, _ => { }))
            {
                Bind(store, skins);
                skins.ManiaHeldAgain.Value = ManiaHeldAgainLook.OwnColour;
                skins.ManiaLetGoColour.Value = "#336699";
                skins.ManiaHeldAgainColour.Value = "#AA2222";
                store.Flush();
            }

            var restored = Skins();
            using var next = new SettingsStore(dir, _ => { });
            Bind(next, restored);

            Assert.That(restored.ManiaHeldAgain.Value, Is.EqualTo(ManiaHeldAgainLook.OwnColour));
            Assert.That(restored.ManiaLetGoColourValue, Is.EqualTo(Colour4.FromHex("#336699")));
            Assert.That(restored.ManiaHeldAgainColourValue, Is.EqualTo(Colour4.FromHex("#AA2222")));
        }

        [TestCase("\"Sparkle\"", "\"nope\"")]
        [TestCase("7", "12")]
        [TestCase("null", "null")]
        [TestCase("{}", "[]")]
        public void AStoredValueThatCannotBeReadFallsBackToTheDefault(string choice, string colour)
        {
            File.WriteAllText(Path.Combine(dir, SettingsStore.FileName),
                $"{{ \"gameplay.maniaHeldAgain\": {choice}, \"gameplay.maniaLetGoColour\": {colour}, \"gameplay.maniaHeldAgainColour\": {colour} }}");
            var skins = Skins();

            using var store = new SettingsStore(dir, _ => { });
            Bind(store, skins);

            Assert.That(skins.ManiaHeldAgain.Value, Is.EqualTo(ManiaHeldAgainLook.LightsUp));
            Assert.That(skins.ManiaLetGoColourValue, Is.EqualTo(Colour4.FromHex(DefaultColours.LetGoHold)));
            Assert.That(skins.ManiaHeldAgainColourValue, Is.EqualTo(Colour4.FromHex(DefaultColours.HeldAgainHold)));
        }

        [Test]
        public void TheDefaultColourGivesTheGrayBodyItsEdgesAndTheBarsEnd()
        {
            var colours = VsrgLetGoColours.From(Skins().ManiaLetGoColourValue);

            // To the nearest of the 256 steps of a channel.
            static (int, int, int) Steps(Colour4 c) => ((int)Math.Round(c.R * 255f), (int)Math.Round(c.G * 255f), (int)Math.Round(c.B * 255f));
            Assert.That(Steps(colours.Body), Is.EqualTo((28, 31, 38)));
            Assert.That((colours.Edge.R, colours.Edge.G, colours.Edge.B),
                Is.EqualTo((0.30f, 0.32f, 0.38f)).Using<(float, float, float)>((a, b) => Near(a, b) ? 0 : 1));
            Assert.That((colours.BarEnd.R, colours.BarEnd.G, colours.BarEnd.B),
                Is.EqualTo((0.23f, 0.25f, 0.29f)).Using<(float, float, float)>((a, b) => Near(a, b) ? 0 : 1));

            static bool Near((float R, float G, float B) a, (float R, float G, float B) b) =>
                Math.Abs(a.R - b.R) < 0.001f && Math.Abs(a.G - b.G) < 0.001f && Math.Abs(a.B - b.B) < 0.001f;
        }

        [TestCase("#000000")]
        [TestCase("#FFFFFF")]
        [TestCase("#0000FF")]
        [TestCase("#FF0000")]
        [TestCase("#101010")]
        public void AnyColourStaysOpaqueWithAnOutlineAsLightAsTheGraysOnBlack(string hex)
        {
            var colours = VsrgLetGoColours.From(Colour4.FromHex(hex));
            var gray = VsrgLetGoColours.From(Colour4.FromHex(DefaultColours.LetGoHold));
            static float Light(Colour4 c) => 0.2126f * c.R + 0.7152f * c.G + 0.0722f * c.B;

            Assert.That((colours.Body.A, colours.Edge.A, colours.BarEnd.A), Is.EqualTo((1f, 1f, 1f)));
            Assert.That(colours.Body, Is.EqualTo(Colour4.FromHex(hex)));
            Assert.That(Light(colours.Edge), Is.GreaterThanOrEqualTo(Light(gray.Edge) - 0.001f));
            Assert.That(Light(colours.BarEnd), Is.GreaterThanOrEqualTo(Light(gray.BarEnd) - 0.001f));
        }

        [Test]
        public void TheOwnColourIsListedOnlyWhileItIsTheChoice([Values("page", "sidebar")] string surface)
        {
            using var audio = new AudioManager();
            var skins = Skins();
            var environment = SettingsScenes.Environment(skins, audio, UiSkinLoader.LoadAll(UiSkinLoader.DefaultDirectory, _ => { })[UiSkinLoader.DefaultName], () => GameMode.Vsrg);
            var page = new SettingsScreen(environment, () => { });
            var sidebar = new SettingsSidebar(environment, () => { }, (_, _) => { });
            string[] Listed() => (surface == "page" ? page.Settings : sidebar.Settings)
                .Select(s => s.Label)
                .Where(label => label == Texts.Settings.ManiaLetGoColour() || label == Texts.Settings.ManiaHeldAgain()
                    || label == Texts.Settings.ManiaHeldAgainColour())
                .ToArray();

            Assert.That(Listed(), Is.EqualTo(new[] { Texts.Settings.ManiaLetGoColour(), Texts.Settings.ManiaHeldAgain() }));

            skins.ManiaHeldAgain.Value = ManiaHeldAgainLook.OwnColour;
            Assert.That(Listed(), Is.EqualTo(new[]
            {
                Texts.Settings.ManiaLetGoColour(), Texts.Settings.ManiaHeldAgain(), Texts.Settings.ManiaHeldAgainColour()
            }));

            skins.ManiaHeldAgain.Value = ManiaHeldAgainLook.AsLetGo;
            Assert.That(Listed(), Has.Length.EqualTo(2));
        }
    }
}
