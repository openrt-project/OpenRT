using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Configuration;
using OpenRT.Graphics;
using OpenRT.Skinning;
using OpenRT.UI.Kit;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>The two background dim settings: the play dim and the song select dim, their defaults, saved keys and rows.</summary>
    [TestFixture]
    public class BackgroundDimSettingTests
    {
        private string dir = "";
        private SkinManager skins = null!;
        private AudioManager audio = null!;
        private SettingsScreen page = null!;

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-background-dim-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            skins = new SkinManager(Path.Combine(dir, "Skins"));
            audio = new AudioManager();
            var names = new[] { "default" };
            page = new SettingsScreen(new SettingsEnvironment(skins, audio, () => names, () => "default", _ => { }, () => true, () => { }, () => { }), () => { });
        }

        [TearDown]
        public void TearDown()
        {
            audio.Dispose();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        [Test]
        public void PlayDimsToEightyPercentAndTheSongSelectToFifty()
        {
            Assert.That(skins.BackgroundDim.Value, Is.EqualTo(80.0));
            Assert.That(skins.SongSelectDim.Value, Is.EqualTo(50.0));
        }

        [Test]
        public void TheSongSelectDimTakesWholePercentsFromZeroToOneHundred()
        {
            skins.SongSelectDim.Value = 130;
            Assert.That(skins.SongSelectDim.Value, Is.EqualTo(100.0));
            skins.SongSelectDim.Value = -5;
            Assert.That(skins.SongSelectDim.Value, Is.EqualTo(0.0));

            var info = page.Settings.Single(s => s.Label == Texts.Settings.SelectBackgroundDarkening());
            Assert.That(info.Number, Is.EqualTo(new SettingNumber(0.0, 100.0, 1.0, NumberEntry.Percent)));
        }

        [Test]
        public void TheSongSelectDimIsSavedUnderItsGameplayKeyAndRestored()
        {
            using (var store = new SettingsStore(dir, _ => { }))
            {
                store.Bind("gameplay.songSelectDim", skins.SongSelectDim);
                skins.SongSelectDim.Value = 35;
                store.Flush();
            }

            Assert.That(File.ReadAllText(Path.Combine(dir, SettingsStore.FileName)), Does.Contain("\"gameplay.songSelectDim\": 35"));

            var restored = new SkinManager(Path.Combine(dir, "Restored"));
            using var next = new SettingsStore(dir, _ => { });
            next.Bind("gameplay.songSelectDim", restored.SongSelectDim);
            Assert.That(restored.SongSelectDim.Value, Is.EqualTo(35.0));
        }

        [Test]
        public void TheRowsSitInOrderUnderMenuThemeAndUiSkinWithTheirWording()
        {
            var appearance = page.Settings.Where(s => s.Section == Texts.Settings.SectionMenuLook()).ToList();

            Assert.That(appearance.Select(s => s.Label), Is.EqualTo(new[] { Texts.Settings.MenuTheme(), Texts.Settings.MenuSkin(), Texts.Settings.PlayBackgroundDarkening(), Texts.Settings.SelectBackgroundDarkening(), Texts.Settings.BackdropColour(), Texts.Settings.SideMenu(), Texts.Settings.NewVersionNotice() }));
            Assert.That(appearance[2].Description, Is.EqualTo("Darkens the map background during play."));
            var songSelect = appearance[3];
            Assert.That(songSelect.Description, Is.EqualTo("Darkens the map background on song select."));
            Assert.That(songSelect.Keywords, Is.EqualTo(new[] { "dim", "darken", "wallpaper", "menu", "select", "brightness" }));
        }

        [Test]
        public void TheSongSelectDimAtItsStartLeavesThePictureAsTheSkinDimsIt(
            [Values(0f, 0.55f, 1f)] float skinDim)
        {
            Assert.That(BackgroundBlend.SongSelectShade(skinDim, skins.SongSelectDim.Value), Is.EqualTo(skinDim));
            Assert.That(BackgroundBlend.SongSelectShade(skinDim, 0.0), Is.Zero);
            Assert.That(BackgroundBlend.SongSelectShade(skinDim, 100.0), Is.EqualTo(1f));
            for (int percent = 1; percent <= 100; percent++)
                Assert.That(BackgroundBlend.SongSelectShade(skinDim, percent),
                    Is.GreaterThanOrEqualTo(BackgroundBlend.SongSelectShade(skinDim, percent - 1)), $"{percent} %");
        }

        [Test]
        public void ATypedValueSetsTheSongSelectDim()
        {
            Assert.That(page.EditNumber(Texts.Settings.SelectBackgroundDarkening()), Is.True);
            foreach (char character in "35") page.HandleText(character);
            page.HandleKey(Key.Enter, ModifierKeys.None);

            Assert.That(skins.SongSelectDim.Value, Is.EqualTo(35.0));
            Assert.That(skins.BackgroundDim.Value, Is.EqualTo(80.0), "the play dim stays");
        }
    }
}
