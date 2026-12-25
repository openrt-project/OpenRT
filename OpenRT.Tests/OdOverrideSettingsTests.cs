using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Gameplay.Mods;
using OpenRT.Skinning;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// The OD override rows in Settings > Timing beside the Rhythm Judge row: they edit the mod menu's state, are dimmed in Rhythm Rating
    /// mode (the Rhythm Judge row in official mode), and say why only while dimmed. Rhythm Judge and OD override are each offered in both places.
    /// </summary>
    [TestFixture]
    public class OdOverrideSettingsTests
    {
        private const string NeedsOfficialOn = "Needs Official star rating & pp on.";
        private const string NeedsOfficialOff = "Needs Official star rating & pp off.";

        private string dir = "";
        private SkinManager skins = null!;
        private AudioManager audio = null!;
        private ModManager mods = null!;
        private SettingsScreen settings = null!;

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-od-settings-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            skins = new SkinManager(Path.Combine(dir, "Skins"));
            audio = new AudioManager();
            mods = new ModManager();
            settings = Screen(mods);
        }

        [TearDown]
        public void TearDown()
        {
            audio.Dispose();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        private SettingsScreen Screen(ModManager? withMods)
        {
            var names = new[] { "default" };
            return new SettingsScreen(new SettingsEnvironment(skins, audio, () => names, () => "default", _ => { }, () => true, () => { }, () => { }, Mods: withMods), () => { });
        }

        // The rating mode is the Ratings setting; the mod manager follows it as the game wires it.
        private void SetOfficial(bool official)
        {
            skins.ShowOfficialRatings.Value = official;
            mods.OfficialMode = official;
        }

        private string Describe(string label) => settings.Settings.First(s => s.Label == label).Description;

        private void Focus(string label)
        {
            settings.SelectSection(Texts.Settings.SectionTiming());
            for (int i = 0; i < 14 && settings.FocusedRow != label; i++) Assert.That(settings.HandleKey(Key.Down, ModifierKeys.None), Is.True);
            Assert.That(settings.FocusedRow, Is.EqualTo(label));
        }

        [Test]
        public void TheTimingSectionOffersTheTwoRowsRightAfterJudge()
        {
            var timing = settings.Settings.Where(s => s.Section == Texts.Settings.SectionTiming()).Select(s => s.Label).ToList();

            Assert.That(timing.SkipWhile(l => l != Texts.Settings.JudgingStrictness()).Take(3), Is.EqualTo(new[] { Texts.Settings.JudgingStrictness(), Texts.Settings.ForcedDifficulty(), Texts.Settings.ForcedDifficultyValue() }));
        }

        [Test]
        public void WithoutTheModsTheRowsAreLeftOut()
        {
            var bare = Screen(null);

            Assert.That(bare.Settings.Select(s => s.Label), Does.Not.Contain(Texts.Settings.ForcedDifficulty()));
            Assert.That(bare.Settings.Select(s => s.Label), Does.Not.Contain(Texts.Settings.ForcedDifficultyValue()));
            Assert.That(bare.Settings.Select(s => s.Label), Does.Contain(Texts.Settings.JudgingStrictness()));
        }

        [Test]
        public void TheRowsCarryTheirWordingRangeAndKeywords()
        {
            var toggle = settings.Settings.Single(s => s.Label == Texts.Settings.ForcedDifficulty());
            var value = settings.Settings.Single(s => s.Label == Texts.Settings.ForcedDifficultyValue());

            Assert.That(toggle.Number, Is.Null);
            Assert.That(value.Number!.Min, Is.EqualTo(0));
            Assert.That(value.Number.Max, Is.EqualTo(11));
            Assert.That(value.Number.Step, Is.EqualTo(0.1).Within(1e-12));
            foreach (var row in new[] { toggle, value })
            {
                Assert.That(row.Keywords.Count, Is.LessThanOrEqualTo(6));
                Assert.That(row.Keywords, Has.All.Matches<string>(k => k.Length > 0 && k == k.ToLowerInvariant() && !k.Contains(' ')));
                Assert.That(row.Keywords, Does.Contain("od").And.Contain("overall").And.Contain("difficulty").And.Contain("windows"));
            }
            Assert.That(toggle.Keywords, Does.Contain("strict").And.Contain("accuracy"));
        }

        [Test]
        public void BothRowsAreDimmedInRhythmRatingModeAndSayWhy()
        {
            SetOfficial(false);

            Assert.That(Describe(Texts.Settings.ForcedDifficulty()), Is.EqualTo($"Judges and rates every RhythmTyper chart at this OD. {NeedsOfficialOn}"));
            Assert.That(Describe(Texts.Settings.ForcedDifficultyValue()), Is.EqualTo($"The OD every RhythmTyper chart is judged and rated at. {NeedsOfficialOn}"));

            Focus(Texts.Settings.ForcedDifficulty());
            settings.HandleKey(Key.Enter, ModifierKeys.None);
            Assert.That(mods.IsModActive(OdOverrideMod.Id), Is.False, "a dimmed row changes nothing");
            Assert.That(settings.EditNumber(Texts.Settings.ForcedDifficultyValue()), Is.False);
        }

        [Test]
        public void TheValueRowIsAlsoDimmedWhileTheOverrideIsOffAndSaysSo()
        {
            SetOfficial(true);

            Assert.That(Describe(Texts.Settings.ForcedDifficulty()), Is.EqualTo("Judges and rates every RhythmTyper chart at this OD."), "no reason while the row is usable");
            Assert.That(Describe(Texts.Settings.ForcedDifficultyValue()), Is.EqualTo("The OD every RhythmTyper chart is judged and rated at. Needs OD override on."));
            Assert.That(settings.EditNumber(Texts.Settings.ForcedDifficultyValue()), Is.False);

            mods.ToggleMod(OdOverrideMod.Id);

            Assert.That(Describe(Texts.Settings.ForcedDifficultyValue()), Is.EqualTo("The OD every RhythmTyper chart is judged and rated at."));
            Assert.That(settings.EditNumber(Texts.Settings.ForcedDifficultyValue()), Is.True);
        }

        [Test]
        public void TheJudgeRowSaysWhyOnlyWhileItIsDimmedInOfficialMode()
        {
            SetOfficial(false);
            Assert.That(Describe(Texts.Settings.JudgingStrictness()), Is.EqualTo("How strict hit timing is in RhythmTyper."));

            SetOfficial(true);
            Assert.That(Describe(Texts.Settings.JudgingStrictness()), Is.EqualTo($"How strict hit timing is in RhythmTyper. {NeedsOfficialOff}"));
        }

        [Test]
        public void TheSwitchTurnsTheSameModOnThatTheModMenuShows()
        {
            SetOfficial(true);
            mods.ChartOd = () => 7.4;
            Focus(Texts.Settings.ForcedDifficulty());

            settings.HandleKey(Key.Enter, ModifierKeys.None);

            Assert.That(mods.IsModActive(OdOverrideMod.Id), Is.True);
            Assert.That(mods.OdOverride, Is.EqualTo(7.4), "the first turn on takes the selected chart's OD, as in the mod menu");

            settings.HandleKey(Key.Enter, ModifierKeys.None);
            Assert.That(mods.IsModActive(OdOverrideMod.Id), Is.False);
        }

        [Test]
        public void TheValueRowAndTheModMenuEditOneValue()
        {
            SetOfficial(true);
            mods.ToggleMod(OdOverrideMod.Id);
            var menu = new ModSelectScreen(mods, skins.RhythmJudgeLevel);
            menu.Open();
            while (menu.FocusedModId != OdOverrideMod.Id) menu.HandleKey(Key.Down, ModifierKeys.None);
            menu.HandleKey(Key.Right, ModifierKeys.None);
            foreach (char c in "8.2") menu.HandleText(c);
            menu.HandleKey(Key.Enter, ModifierKeys.None);
            Assert.That(mods.OdValue, Is.EqualTo(8.2));

            Focus(Texts.Settings.ForcedDifficultyValue());
            settings.HandleKey(Key.Right, ModifierKeys.None);
            Assert.That(mods.OdValue, Is.EqualTo(8.3).Within(1e-9), "the settings row steps the value the menu typed");

            Assert.That(settings.EditNumber(Texts.Settings.ForcedDifficultyValue()), Is.True);
            foreach (char c in "9.5") settings.HandleText(c);
            settings.HandleKey(Key.Enter, ModifierKeys.None);
            Assert.That(mods.OdValue, Is.EqualTo(9.5));
            Assert.That(mods.OdOverride, Is.EqualTo(9.5));
        }

        [Test]
        public void TheRhythmJudgeRowAndTheModMenuEditOneLevel()
        {
            SetOfficial(false);
            var menu = new ModSelectScreen(mods, skins.RhythmJudgeLevel);
            menu.Open();
            while (menu.FocusedModId != ModSelectScreen.RhythmJudgeId) menu.HandleKey(Key.Down, ModifierKeys.None);
            menu.HandleKey(Key.Right, ModifierKeys.None);
            menu.HandleKey(Key.Right, ModifierKeys.None);
            Assert.That(skins.RhythmJudgeLevel.Value, Is.EqualTo(9));

            Focus(Texts.Settings.JudgingStrictness());
            settings.HandleKey(Key.Right, ModifierKeys.None);
            Assert.That(skins.RhythmJudgeLevel.Value, Is.EqualTo(10));
        }
    }
}
