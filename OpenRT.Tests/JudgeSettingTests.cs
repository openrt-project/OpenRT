using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Configuration;
using OpenRT.Skinning;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>The Judge setting: its default and range, its saved value, and its row in Settings > Timing.</summary>
    [TestFixture]
    public class JudgeSettingTests
    {
        private string dir = "";
        private SkinManager skins = null!;
        private AudioManager audio = null!;
        private SettingsScreen settings = null!;

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-judge-setting-" + Guid.NewGuid().ToString("N"));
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

        private void FocusJudgeRow()
        {
            settings.SelectSection("Timing");
            for (int i = 0; i < 12 && settings.FocusedRow != "Judge"; i++) Assert.That(settings.HandleKey(Key.Down, ModifierKeys.None), Is.True);
            Assert.That(settings.FocusedRow, Is.EqualTo("Judge"));
        }

        [Test]
        public void TheJudgeStartsAtJudge4AndStaysInRange()
        {
            Assert.That(skins.JudgeLevel.Value, Is.EqualTo(4));

            skins.JudgeLevel.Value = 3;
            Assert.That(skins.JudgeLevel.Value, Is.EqualTo(4));
            skins.JudgeLevel.Value = 12;
            Assert.That(skins.JudgeLevel.Value, Is.EqualTo(9));
        }

        [Test]
        public void TheJudgeIsSavedUnderItsTimingKeyAndRestored()
        {
            using (var store = new SettingsStore(dir, _ => { }))
            {
                store.Bind("timing.judge", skins.JudgeLevel);
                skins.JudgeLevel.Value = 7;
                store.Flush();
            }

            Assert.That(File.ReadAllText(Path.Combine(dir, SettingsStore.FileName)), Does.Contain("\"timing.judge\": 7"));

            var restored = new SkinManager(Path.Combine(dir, "Restored"));
            using var next = new SettingsStore(dir, _ => { });
            next.Bind("timing.judge", restored.JudgeLevel);
            Assert.That(restored.JudgeLevel.Value, Is.EqualTo(7));
        }

        [Test]
        public void ASavedLevelOutsideTheRangeIsClamped()
        {
            File.WriteAllText(Path.Combine(dir, SettingsStore.FileName), "{ \"timing.judge\": 2 }");

            using var store = new SettingsStore(dir, _ => { });
            store.Bind("timing.judge", skins.JudgeLevel);

            Assert.That(skins.JudgeLevel.Value, Is.EqualTo(4));
        }

        [Test]
        public void TheTimingSectionOffersTheJudgeRowWithItsWordingAndKeywords()
        {
            var row = settings.Settings.Single(s => s.Label == "Judge");

            Assert.That(row.Section, Is.EqualTo("Timing"));
            Assert.That(row.Description, Is.EqualTo("How strict hit timing is in RhythmTyper."));
            Assert.That(row.Keywords, Does.Contain("od").And.Contain("windows").And.Contain("j4"));
            Assert.That(SettingsLabels.JudgeOptions, Is.EqualTo(new[] { "Judge 4 (standard)", "Judge 5", "Judge 6", "Judge 7", "Judge 8", "Judge 9" }));
        }

        [Test]
        public void TheJudgeRowChoosesTheLevelFromItsDropdown()
        {
            FocusJudgeRow();
            Assert.That(settings.HandleKey(Key.Enter, ModifierKeys.None), Is.True);
            Assert.That(settings.HasOpenDropdown, Is.True);

            for (int i = 0; i < 3; i++) settings.HandleKey(Key.Down, ModifierKeys.None);
            settings.HandleKey(Key.Enter, ModifierKeys.None);

            Assert.That(skins.JudgeLevel.Value, Is.EqualTo(7));
        }

        [Test]
        public void TheJudgeRowDoesNothingWhileOfficialRatingsAreOn()
        {
            skins.ShowOfficialRatings.Value = true;
            FocusJudgeRow();

            settings.HandleKey(Key.Enter, ModifierKeys.None);
            Assert.That(settings.HasOpenDropdown, Is.False);

            settings.HandleKey(Key.Right, ModifierKeys.None);
            Assert.That(skins.JudgeLevel.Value, Is.EqualTo(4));

            skins.ShowOfficialRatings.Value = false;
            settings.HandleKey(Key.Right, ModifierKeys.None);
            Assert.That(skins.JudgeLevel.Value, Is.EqualTo(5));
        }
    }
}
