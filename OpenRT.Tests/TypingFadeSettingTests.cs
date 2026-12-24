using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Skinning;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>The Gameplay setting for how long typing sections fade in and out.</summary>
    [TestFixture]
    public class TypingFadeSettingTests
    {
        private string dir = "";
        private SkinManager skins = null!;
        private AudioManager audio = null!;
        private SettingsScreen screen = null!;

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-typing-fade-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            skins = new SkinManager(Path.Combine(dir, "Skins"));
            audio = new AudioManager();
            var names = new[] { "default" };
            screen = new SettingsScreen(new SettingsEnvironment(skins, audio, () => names, () => "default", _ => { }, () => true, () => { }, () => { }), () => { });
        }

        [TearDown]
        public void TearDown()
        {
            audio.Dispose();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        private SettingInfo Row() => screen.Settings.Single(s => s.Label == Texts.Settings.TypingFadeTime());

        [Test]
        public void TheRowIsInGameplayWithItsDescriptionRangeAndStep()
        {
            var row = Row();

            Assert.That(row.Section, Is.EqualTo(Texts.Settings.SectionDuringPlay()));
            Assert.That(row.Description, Is.EqualTo("How long typing sections fade in and out."));
            Assert.That(row.Number!.Min, Is.EqualTo(0));
            Assert.That(row.Number.Max, Is.EqualTo(2000));
            Assert.That(row.Number.Step, Is.EqualTo(10));
        }

        [Test]
        public void TheRowIsFoundByWordsPeopleSearchFor()
        {
            var row = Row();

            Assert.That(row.Keywords, Is.SupersetOf(new[] { "typing", "text", "lyrics", "fade" }));
            Assert.That(row.Keywords.Count, Is.LessThanOrEqualTo(SettingsSearch.MaxKeywords));
            Assert.That(row.Keywords.All(k => k == k.ToLowerInvariant() && !k.Contains(' ')), Is.True);
        }

        [Test]
        public void TheArrowKeysMoveTheFadeByTenMillisecondsSoAnyStoredValueCanBeReached()
        {
            skins.TypingFadeMs.Value = 330;
            screen.SetQuery(Texts.Settings.TypingFadeTime());
            screen.HandleKey(Key.Enter, ModifierKeys.None);

            screen.HandleKey(Key.Right, ModifierKeys.None);
            Assert.That(skins.TypingFadeMs.Value, Is.EqualTo(340));

            screen.HandleKey(Key.Left, ModifierKeys.None);
            screen.HandleKey(Key.Left, ModifierKeys.None);
            Assert.That(skins.TypingFadeMs.Value, Is.EqualTo(320));
        }

        [Test]
        public void ZeroReadsOffAndEveryOtherValueReadsInMilliseconds()
        {
            Assert.That(SettingsLabels.MillisecondsOrOff(0), Is.EqualTo("Off"));
            Assert.That(SettingsLabels.MillisecondsOrOff(50), Is.EqualTo("50 ms"));
            Assert.That(SettingsLabels.MillisecondsOrOff(200), Is.EqualTo("200 ms"));
            Assert.That(SettingsLabels.MillisecondsOrOff(2000), Is.EqualTo("2000 ms"));
        }
    }
}
