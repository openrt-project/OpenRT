using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Input;
using OpenRT.Skinning;
using OpenRT.UI.Kit;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// The "Instant pause", "Hold to pause" and "Hold to retry" settings: their defaults, ranges and steps, the hold time each
    /// key gets, and where the settings screen shows them.
    /// </summary>
    [TestFixture]
    public class HoldTimeSettingTests
    {
        private string dir = "";
        private SkinManager skins = null!;
        private AudioManager audio = null!;
        private SettingsScreen settings = null!;

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-hold-time-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            skins = new SkinManager(Path.Combine(dir, "Skins"));
            audio = new AudioManager();
            var names = new[] { "default" };
            settings = new SettingsScreen(new SettingsEnvironment(skins, audio, () => names, () => "default", _ => { }, () => true, () => { }, () => { }), () => { });
        }

        [TearDown]
        public void TearDown()
        {
            audio.Dispose();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        [Test]
        public void BothHoldTimesAreHalfASecondUpToFiveInStepsOfATenthOfASecond()
        {
            Assert.That(skins.InstantPause.Value, Is.False);
            foreach (var hold in new[] { skins.PauseHoldMs, skins.RetryHoldMs })
            {
                Assert.That(hold.Value, Is.EqualTo(500));

                hold.Value = 99_999;
                Assert.That(hold.Value, Is.EqualTo(5000));
                hold.Value = -5;
                Assert.That(hold.Value, Is.EqualTo(0), "0 acts on the press");
            }
        }

        [Test]
        public void EachKeyUsesItsOwnHoldTime()
        {
            skins.PauseHoldMs.Value = 1200;
            skins.RetryHoldMs.Value = 3000;

            Assert.That(skins.HoldMs(HoldAction.Pause), Is.EqualTo(1200));
            Assert.That(skins.HoldMs(HoldAction.Retry), Is.EqualTo(3000));
        }

        [Test]
        public void InstantPauseActsOnThePressForPauseOnly()
        {
            skins.PauseHoldMs.Value = 1200;
            skins.RetryHoldMs.Value = 3000;

            skins.InstantPause.Value = true;

            Assert.That(skins.HoldMs(HoldAction.Pause), Is.EqualTo(0));
            Assert.That(skins.HoldMs(HoldAction.Retry), Is.EqualTo(3000));
            Assert.That(skins.PauseHoldMs.Value, Is.EqualTo(1200), "the pause hold is kept for when Instant pause is turned off");
        }

        [Test]
        public void TheSettingsScreenShowsThemFirstInGameplayWithTheHoldsInSeconds()
        {
            var rows = settings.Settings.Where(s => s.Section == Texts.Settings.SectionDuringPlay()).Take(3).ToList();

            Assert.That(rows[0].Label, Is.EqualTo(Texts.Settings.PauseWithoutHolding()));
            Assert.That(rows[0].Description, Is.EqualTo(Texts.Settings.PauseWithoutHoldingDescription()));
            Assert.That(rows[0].Keywords, Is.EqualTo(new[] { "pause", "hold", "escape", "quit", "immediate", "menu" }));
            Assert.That(rows[0].Number, Is.Null);

            Assert.That(rows[1].Label, Is.EqualTo(Texts.Settings.PauseHoldTime()));
            Assert.That(rows[1].Description, Is.EqualTo("How long Esc must be held."));
            Assert.That(rows[1].Keywords, Is.EqualTo(new[] { "pause", "hold", "escape", "quit", "delay", "menu" }));
            Assert.That(rows[1].Number, Is.EqualTo(new SettingNumber(0, 5000, 100, NumberEntry.Seconds)));

            Assert.That(rows[2].Label, Is.EqualTo(Texts.Settings.RetryHoldTime()));
            Assert.That(rows[2].Description, Is.EqualTo("How long ` must be held."));
            Assert.That(rows[2].Keywords, Is.EqualTo(new[] { "retry", "restart", "hold", "delay", "backtick", "tilde" }));
            Assert.That(rows[2].Number, Is.EqualTo(new SettingNumber(0, 5000, 100, NumberEntry.Seconds)));
        }

        [Test]
        public void InstantPauseDimsThePauseHoldRowButNotTheRetryOne()
        {
            skins.InstantPause.Value = true;

            Assert.That(settings.EditNumber(Texts.Settings.PauseHoldTime()), Is.False, "dimmed while Instant pause is on");
            Assert.That(settings.EditNumber(Texts.Settings.RetryHoldTime()), Is.True);

            settings.HandleKey(Key.Escape, ModifierKeys.None);
            skins.InstantPause.Value = false;

            Assert.That(settings.EditNumber(Texts.Settings.PauseHoldTime()), Is.True);
        }

        [Test]
        public void ThePauseHoldRowSaysWhyOnlyWhileItIsDimmed()
        {
            string Describe() => settings.Settings.First(s => s.Label == Texts.Settings.PauseHoldTime()).Description;

            Assert.That(Describe(), Is.EqualTo("How long Esc must be held."));

            skins.InstantPause.Value = true;
            Assert.That(Describe(), Is.EqualTo("How long Esc must be held. Needs Instant pause off."));

            skins.InstantPause.Value = false;
            Assert.That(Describe(), Is.EqualTo("How long Esc must be held."));
        }
    }
}
