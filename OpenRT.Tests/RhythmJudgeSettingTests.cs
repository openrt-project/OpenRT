using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// The Rhythm Judge level of the typing mode: its default and range, its saved value, its row in Settings > Timing, and what
    /// settings saved before Rhythm Judge was the default turn into.
    /// </summary>
    [TestFixture]
    public class RhythmJudgeSettingTests
    {
        private string dir = "";
        private SkinManager skins = null!;
        private AudioManager audio = null!;
        private SettingsScreen settings = null!;

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-rhythm-judge-setting-" + Guid.NewGuid().ToString("N"));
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

        private string FilePath => Path.Combine(dir, SettingsStore.FileName);

        private void FocusRhythmJudgeRow()
        {
            settings.SelectSection(Texts.Settings.SectionTiming());
            for (int i = 0; i < 12 && settings.FocusedRow != Texts.Settings.JudgingStrictness(); i++) Assert.That(settings.HandleKey(Key.Down, ModifierKeys.None), Is.True);
            Assert.That(settings.FocusedRow, Is.EqualTo(Texts.Settings.JudgingStrictness()));
        }

        [Test]
        public void TheLevelStartsAtR7AndStaysInRange()
        {
            Assert.That(skins.RhythmJudgeLevel.Value, Is.EqualTo(7));

            skins.RhythmJudgeLevel.Value = 0;
            Assert.That(skins.RhythmJudgeLevel.Value, Is.EqualTo(1));
            skins.RhythmJudgeLevel.Value = 20;
            Assert.That(skins.RhythmJudgeLevel.Value, Is.EqualTo(13));
        }

        [TestCase(0, 1)]
        [TestCase(20, 13)]
        public void ASavedLevelOutsideTheRangeIsClamped(int saved, int level)
        {
            File.WriteAllText(FilePath, $$"""{ "timing.rhythmJudge": {{saved}} }""");

            Assert.That(Run().TypingLevel, Is.EqualTo(level));
        }

        [Test]
        public void TheTimingSectionOffersTheRhythmJudgeRowWithItsWordingAndKeywords()
        {
            var row = settings.Settings.Single(s => s.Label == Texts.Settings.JudgingStrictness());

            Assert.That(row.Section, Is.EqualTo(Texts.Settings.SectionTiming()));
            Assert.That(row.Description, Is.EqualTo("How strict hit timing is in RhythmTyper."));
            Assert.That(row.Keywords, Does.Contain("judge").And.Contain("od").And.Contain("windows"));
            Assert.That(SettingsLabels.RhythmJudgeOptions, Has.Count.EqualTo(13));
            Assert.That((SettingsLabels.RhythmJudgeOptions[0], SettingsLabels.RhythmJudgeOptions[6], SettingsLabels.RhythmJudgeOptions[12]),
                Is.EqualTo(("R1 (easiest)", "R7 (standard)", "R13 (strictest)")));
        }

        [Test]
        public void TheRhythmJudgeRowChoosesTheLevelFromItsDropdown()
        {
            FocusRhythmJudgeRow();
            Assert.That(settings.HandleKey(Key.Enter, ModifierKeys.None), Is.True);
            Assert.That(settings.HasOpenDropdown, Is.True);

            for (int i = 0; i < 3; i++) settings.HandleKey(Key.Down, ModifierKeys.None);
            settings.HandleKey(Key.Enter, ModifierKeys.None);

            Assert.That(skins.RhythmJudgeLevel.Value, Is.EqualTo(10));
        }

        [Test]
        public void TheRhythmJudgeRowDoesNothingWhileOfficialRatingsAreOn()
        {
            skins.ShowOfficialRatings.Value = true;
            FocusRhythmJudgeRow();

            settings.HandleKey(Key.Enter, ModifierKeys.None);
            Assert.That(settings.HasOpenDropdown, Is.False);

            settings.HandleKey(Key.Right, ModifierKeys.None);
            Assert.That(skins.RhythmJudgeLevel.Value, Is.EqualTo(7));

            skins.ShowOfficialRatings.Value = false;
            settings.HandleKey(Key.Right, ModifierKeys.None);
            Assert.That(skins.RhythmJudgeLevel.Value, Is.EqualTo(8));
        }

        // ---- settings saved before Rhythm Judge was the default ----

        private sealed record Choices(int TypingLevel, string Typing, string Lanes, string SevenKeys);

        // One run of the game: what it starts with, then what the player changes before leaving.
        private Choices Run(Action<SkinManager, VsrgSettings>? play = null)
        {
            var player = new SkinManager(Path.Combine(dir, "Skins"));
            var lanes = new VsrgSettings(_ => { });
            using var store = new SettingsStore(dir, _ => { });
            SettingsMigrations.Apply(store);
            lanes.BindTo(store);
            store.Bind("timing.rhythmJudge", player.RhythmJudgeLevel);
            store.Bind("display.showFps", player.ShowFps);
            var choices = new Choices(player.RhythmJudgeLevel.Value, lanes.TypingActiveRulesetId.Value,
                lanes.Resolve(KeymodeKey.Vsrg(4)).ActiveRulesetId, lanes.Resolve(KeymodeKey.Vsrg(7)).ActiveRulesetId);
            play?.Invoke(player, lanes);
            return choices;
        }

        private static void ChangeAnotherSetting(SkinManager player, VsrgSettings lanes) => player.ShowFps.Value = !player.ShowFps.Value;

        private void Save(int judge, string typing, string shared, string? sevenKeys = null)
        {
            var file = new JObject
            {
                ["timing.judge"] = judge,
                ["timing.audioOffset"] = -30,
                ["future.key"] = "kept",
                ["modes"] = new JObject
                {
                    ["typing"] = new JObject { ["activeRulesetId"] = typing },
                    ["vsrg"] = new JObject
                    {
                        ["defaults"] = new JObject { ["activeRulesetId"] = shared },
                        ["profiles"] = sevenKeys == null ? new JObject() : new JObject
                        {
                            ["7K"] = new JObject { ["activeRulesetId"] = sevenKeys }
                        }
                    }
                }
            };
            File.WriteAllText(FilePath, file.ToString());
        }

        private static readonly Choices AllR7 = new(7, "builtin:typing-rhythm-judge", "builtin:vsrg-rhythm-judge-r7", "builtin:vsrg-rhythm-judge-r7");

        [Test]
        public void ANewPlayerStartsAtR7InBothModesEveryTime()
        {
            Assert.That(Run(), Is.EqualTo(AllR7));
            Assert.That(File.Exists(FilePath), Is.False, "nothing is written until something changes");

            Assert.That(Run(ChangeAnotherSetting), Is.EqualTo(AllR7));
            Assert.That(Run(), Is.EqualTo(AllR7));
            Assert.That((int?)JObject.Parse(File.ReadAllText(FilePath))[SettingsStore.VersionKey], Is.EqualTo(2));
        }

        [Test]
        public void TheFormerDefaultsBecomeR7AndTheSecondStartChangesNothing()
        {
            Save(4, "builtin:typing-standard-j4", "builtin:vsrg-continuous-j4");

            Assert.That(Run(), Is.EqualTo(AllR7));
            Assert.That(Run(ChangeAnotherSetting), Is.EqualTo(AllR7));
            string written = File.ReadAllText(FilePath);

            Assert.That(Run(), Is.EqualTo(AllR7));
            Assert.That(File.ReadAllText(FilePath), Is.EqualTo(written));

            var file = JObject.Parse(written);
            Assert.That((int?)file["timing.rhythmJudge"], Is.EqualTo(7));
            Assert.That((int?)file["timing.judge"], Is.EqualTo(4), "an older build still reads its own level");
            Assert.That((int?)file["timing.audioOffset"], Is.EqualTo(-30));
            Assert.That((string?)file["future.key"], Is.EqualTo("kept"));
        }

        [TestCase(4, 7)]
        [TestCase(5, 9)]
        [TestCase(6, 11)]
        [TestCase(7, 13)]
        [TestCase(8, 13)]
        [TestCase(9, 13)]
        public void ASavedJudgeLevelBecomesTheRhythmJudgeLevelAboutAsStrict(int judge, int level)
        {
            Save(judge, "builtin:typing-standard-j4", "builtin:vsrg-continuous-j4");

            Assert.That(Run().TypingLevel, Is.EqualTo(level));
        }

        [TestCase("builtin:vsrg-continuous-j5")]
        [TestCase("builtin:vsrg-timed-od8")]
        [TestCase("builtin:vsrg-timed-chart-od")]
        public void ASharedLaneChoiceOtherThanJ4Stays(string shared)
        {
            Save(4, "builtin:typing-standard-j4", shared);

            Assert.That(Run(ChangeAnotherSetting).Lanes, Is.EqualTo(shared));
            Assert.That(Run().Lanes, Is.EqualTo(shared));
        }

        [Test]
        public void J4ChosenForOneKeyCountStays()
        {
            Save(4, "builtin:typing-standard-j4", "builtin:vsrg-continuous-j4", sevenKeys: "builtin:vsrg-continuous-j4");

            var expected = AllR7 with { SevenKeys = "builtin:vsrg-continuous-j4" };
            Assert.That(Run(ChangeAnotherSetting), Is.EqualTo(expected));
            Assert.That(Run(), Is.EqualTo(expected));
        }

        [Test]
        public void J4ChosenAfterwardsStays()
        {
            Save(4, "builtin:typing-standard-j4", "builtin:vsrg-continuous-j4");

            Run((_, lanes) => lanes.ActiveRulesetId.Value = "builtin:vsrg-continuous-j4");

            Assert.That(Run().Lanes, Is.EqualTo("builtin:vsrg-continuous-j4"));
            Assert.That(Run().Lanes, Is.EqualTo("builtin:vsrg-continuous-j4"));
        }

        [Test]
        public void ALevelChosenAfterwardsStays()
        {
            Save(6, "builtin:typing-standard-j4", "builtin:vsrg-continuous-j4");

            Run((player, _) => player.RhythmJudgeLevel.Value = 3);

            Assert.That(Run().TypingLevel, Is.EqualTo(3));
        }

        [Test]
        public void SettingsOfANewerVersionKeepTheirLaneChoice()
        {
            Save(4, "builtin:typing-standard-j4", "builtin:vsrg-continuous-j4");
            var file = JObject.Parse(File.ReadAllText(FilePath));
            file[SettingsStore.VersionKey] = 3;
            File.WriteAllText(FilePath, file.ToString());

            Assert.That(Run().Lanes, Is.EqualTo("builtin:vsrg-continuous-j4"));
        }
    }
}
