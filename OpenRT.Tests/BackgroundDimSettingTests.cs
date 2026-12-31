using System;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Configuration;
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
        // The percent the menu skin of these tests dims a song's picture by.
        private const double SkinDim = 55.0;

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
            page = new SettingsScreen(new SettingsEnvironment(skins, audio, () => names, () => "default", _ => { }, () => true, () => { }, () => { },
                SongSelectSkinDim: () => SkinDim), () => { });
        }

        [TearDown]
        public void TearDown()
        {
            audio.Dispose();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        [Test]
        public void PlayDimsToEightyPercentAndTheSongSelectAsTheSkinDoes()
        {
            Assert.That(skins.BackgroundDim.Value, Is.EqualTo(80.0));
            Assert.That(skins.SongSelectDim.Value, Is.Null);
            Assert.That(SongSelectRow(), Is.EqualTo("55%"));
        }

        // The value the song select dim row shows.
        private string SongSelectRow()
        {
            var find = typeof(SettingsScreen).GetMethod("FindRow", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var row = (SettingRow)find.Invoke(page, new object[] { Texts.Settings.SelectBackgroundDarkening() })!;
            return ((KitControls.SliderControl)row.Display()).Value;
        }

        [Test]
        public void TheSongSelectDimTakesWholePercentsFromZeroToOneHundred()
        {
            var info = page.Settings.Single(s => s.Label == Texts.Settings.SelectBackgroundDarkening());
            Assert.That(info.Number, Is.EqualTo(new SettingNumber(0.0, 100.0, 1.0, NumberEntry.Percent)));
            Assert.That(info.Number, Is.EqualTo(page.Settings.Single(s => s.Label == Texts.Settings.PlayBackgroundDarkening()).Number), "as the play dim");

            TypeSongSelectDim("130");

            Assert.That(skins.SongSelectDim.Value, Is.EqualTo(100.0));
            Assert.That(SongSelectRow(), Is.EqualTo("100%"));
        }

        [Test]
        public void TheSongSelectDimThePlayerSetIsSavedAndRestored()
        {
            using (var store = new SettingsStore(dir, _ => { }))
            {
                store.Bind("gameplay.songSelectPictureDim", skins.SongSelectDim);
                skins.SongSelectDim.Value = 35;
                store.Flush();
            }

            Assert.That(File.ReadAllText(Path.Combine(dir, SettingsStore.FileName)), Does.Contain("\"gameplay.songSelectPictureDim\": 35"));

            var restored = new SkinManager(Path.Combine(dir, "Restored"));
            using var next = new SettingsStore(dir, _ => { });
            next.Bind("gameplay.songSelectPictureDim", restored.SongSelectDim);
            Assert.That(restored.SongSelectDim.Value, Is.EqualTo(35.0));
        }

        [Test]
        public void ASongSelectDimNobodySetStaysUnsetWhenSaved()
        {
            using (var store = new SettingsStore(dir, _ => { }))
            {
                store.Bind("gameplay.songSelectPictureDim", skins.SongSelectDim);
                store.Bind("gameplay.backgroundDim", skins.BackgroundDim);
                skins.BackgroundDim.Value = 40;
                store.Flush();
            }

            var restored = new SkinManager(Path.Combine(dir, "Restored"));
            using var next = new SettingsStore(dir, _ => { });
            next.Bind("gameplay.songSelectPictureDim", restored.SongSelectDim);

            Assert.That(restored.SongSelectDim.Value, Is.Null, "the skin's own dim, whatever skin that is");
        }

        [TestCase("\"a lot\"")]
        [TestCase("{}")]
        [TestCase("null")]
        public void AnUnreadableSongSelectDimLeavesTheSkinsOwn(string stored)
        {
            File.WriteAllText(Path.Combine(dir, SettingsStore.FileName), "{ \"gameplay.songSelectPictureDim\": " + stored + " }");

            using var store = new SettingsStore(dir, _ => { });
            store.Bind("gameplay.songSelectPictureDim", skins.SongSelectDim);

            Assert.That(skins.SongSelectDim.Value, Is.Null);
        }

        [Test]
        public void TheRowsSitInOrderUnderMenuThemeAndUiSkinWithTheirWording()
        {
            var appearance = page.Settings.Where(s => s.Section == Texts.Settings.SectionMenuLook()).ToList();

            Assert.That(appearance.Select(s => s.Label), Is.EqualTo(new[] { Texts.Settings.MenuTheme(), Texts.Settings.MenuSkin(), Texts.Settings.PlayBackgroundDarkening(), Texts.Settings.SelectBackgroundDarkening(), Texts.Settings.BackdropColour(), Texts.Settings.SideMenu(), Texts.Settings.NewVersionNotice() }));
            Assert.That(appearance[2].Description, Is.EqualTo(Texts.Settings.PlayBackgroundDarkeningDescription()));
            var songSelect = appearance[3];
            Assert.That(songSelect.Description, Is.EqualTo(Texts.Settings.SelectBackgroundDarkeningDescription()));
            Assert.That(songSelect.Keywords, Is.EqualTo(new[] { "dim", "darken", "wallpaper", "menu", "select", "brightness" }));
        }

        [Test]
        public void ATypedValueSetsTheSongSelectDim()
        {
            TypeSongSelectDim("35");

            Assert.That(skins.SongSelectDim.Value, Is.EqualTo(35.0));
            Assert.That(skins.BackgroundDim.Value, Is.EqualTo(80.0), "the play dim stays");
        }

        private void TypeSongSelectDim(string value)
        {
            Assert.That(page.EditNumber(Texts.Settings.SelectBackgroundDarkening()), Is.True);
            foreach (char character in value) page.HandleText(character);
            page.HandleKey(Key.Enter, ModifierKeys.None);
        }
    }
}
