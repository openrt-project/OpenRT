using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Skinning;
using OpenRT.Storage;

namespace OpenRT.Tests.Storage
{
    /// <summary>
    /// Settings saved before Rhythm Judge had its names read as they were and are written under today's names. The files under
    /// <c>Fixtures/SavedData</c> were written by two builds: 0.1.0-alpha.1 (without Rhythm Judge), and a development build of
    /// 0.1.0 from before the names (Rhythm Judge saved as Pulse).
    /// </summary>
    [TestFixture]
    public class RhythmJudgeNamesUpgradeTests
    {
        private const string Release = "0.1.0-alpha.1";
        private const string Development = "before-rhythm-judge";

        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-names-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        private static string Fixture(string build, string file)
        {
            for (string? dir = TestContext.CurrentContext.TestDirectory; dir != null; dir = Path.GetDirectoryName(dir))
            {
                string candidate = Path.Combine(dir, "OpenRT.Tests", "Fixtures", "SavedData", build, file);
                if (File.Exists(candidate)) return candidate;
            }
            throw new FileNotFoundException($"ERR_SAVED_DATA_FIXTURE_MISSING: {build}/{file} was not found above the test directory");
        }

        private sealed record Choices(int Level, string Typing, string Lanes, string FourKeys, string SevenKeys, bool StandardScores);

        // One run of the game: what it starts with, then whether the player changes a setting before leaving.
        private Choices Run(bool change = false, Action<string>? report = null)
        {
            report ??= _ => { };
            var player = new SkinManager(Path.Combine(root, "Skins"));
            var lanes = new VsrgSettings(report);
            using var store = new SettingsStore(root, report);
            SettingsMigrations.Apply(store);
            lanes.BindTo(store);
            store.Bind("timing.rhythmJudge", player.RhythmJudgeLevel);
            store.Bind("scores.standardizeJ4", player.StandardizeR7Scores);
            store.Bind("display.showFps", player.ShowFps);
            var choices = new Choices(player.RhythmJudgeLevel.Value, lanes.TypingActiveRulesetId.Value,
                lanes.Resolve(KeymodeKey.Vsrg(5)).ActiveRulesetId, lanes.Resolve(KeymodeKey.Vsrg(4)).ActiveRulesetId,
                lanes.Resolve(KeymodeKey.Vsrg(7)).ActiveRulesetId, player.StandardizeR7Scores.Value);
            if (change) player.ShowFps.Value = !player.ShowFps.Value;
            return choices;
        }

        private JObject SettingsFile() => JObject.Parse(File.ReadAllText(Path.Combine(root, SettingsStore.FileName)));

        private void CopySettings(string build) =>
            File.Copy(Fixture(build, "settings.json"), Path.Combine(root, SettingsStore.FileName), overwrite: true);

        [Test]
        public void DevelopmentSettingsKeepEveryChoiceAndAreWrittenUnderTodaysNames()
        {
            CopySettings(Development);
            var expected = new Choices(9, "builtin:typing-rhythm-judge", "builtin:vsrg-rhythm-judge-r9",
                "builtin:vsrg-continuous-j5", "builtin:vsrg-rhythm-judge-r11", true);
            var said = new List<string>();

            Assert.That(Run(change: true, said.Add), Is.EqualTo(expected));

            JObject file = SettingsFile();
            Assert.That((int?)file["timing.rhythmJudge"], Is.EqualTo(9));
            JToken modes = file["modes"]!;
            Assert.That((string?)modes["typing"]!["activeRulesetId"], Is.EqualTo("builtin:typing-rhythm-judge"));
            Assert.That((string?)modes["vsrg"]!["defaults"]!["activeRulesetId"], Is.EqualTo("builtin:vsrg-rhythm-judge-r9"));
            Assert.That((string?)modes["vsrg"]!["profiles"]!["7K"]!["activeRulesetId"], Is.EqualTo("builtin:vsrg-rhythm-judge-r11"));
            Assert.That(Run(report: said.Add), Is.EqualTo(expected));
            Assert.That(said, Is.Empty);
        }

        [Test]
        public void ALevelSavedUnderTodaysNameGoesBeforeBothOlderOnes()
        {
            CopySettings(Development);
            JObject file = SettingsFile();
            file["timing.rhythmJudge"] = 3;
            file["timing.judge"] = 6;
            File.WriteAllText(Path.Combine(root, SettingsStore.FileName), file.ToString());
            Assert.That((int?)file["timing.pulse"], Is.EqualTo(9), "the file holds all three");

            Assert.That(Run().Level, Is.EqualTo(3));
        }

        [Test]
        public void ReleaseSettingsBecomeRhythmJudgeAboutAsStrict()
        {
            CopySettings(Release);
            var expected = new Choices(11, "builtin:typing-rhythm-judge", "builtin:vsrg-rhythm-judge-r7",
                "builtin:vsrg-rhythm-judge-r7", "builtin:vsrg-continuous-j5", true);

            Assert.That(Run(change: true), Is.EqualTo(expected));
            Assert.That(Run(), Is.EqualTo(expected));
            Assert.That((int?)SettingsFile()["timing.rhythmJudge"], Is.EqualTo(11));
        }

        [Test]
        public void ASavedLevelGoesBeforeTheOneWorkedOutFromTheJudgeLevel()
        {
            CopySettings(Development);
            JObject file = SettingsFile();
            file["timing.judge"] = 6;
            File.WriteAllText(Path.Combine(root, SettingsStore.FileName), file.ToString());

            Assert.That(Run().Level, Is.EqualTo(9));
        }

        [TestCase("builtin:vsrg-pulse-p14")]
        [TestCase("builtin:vsrg-rhythm-judge-r0")]
        [TestCase("builtin:rules-of-a-newer-build")]
        public void AnIdThisBuildDoesNotHaveIsKeptAndSaid(string id)
        {
            File.WriteAllText(Path.Combine(root, SettingsStore.FileName),
                new JObject { ["modes"] = new JObject { ["vsrg"] = new JObject { ["defaults"] = new JObject { ["activeRulesetId"] = id } } } }.ToString());
            var said = new List<string>();

            Choices choices = Run(change: true, said.Add);

            Assert.That(choices.Lanes, Is.EqualTo(id));
            Assert.That(VsrgRulesetChoice.Parse(choices.Lanes), Is.EqualTo(VsrgRulesetChoice.Default));
            Assert.That(said, Has.Some.Contains("ERR_SETTINGS_RULESET_UNKNOWN").And.Some.Contains(id));
            Assert.That((string?)SettingsFile()["modes"]!["vsrg"]!["defaults"]!["activeRulesetId"], Is.EqualTo(id));
        }

        [Test]
        public void EveryIdOfTheFormerNameNamesTheSameRulesToday()
        {
            Assert.That(RulesetLibrary.CurrentRulesetId("builtin:typing-pulse"), Is.EqualTo(RulesetLibrary.IdTypingRhythmJudge));
            for (int level = 1; level <= 13; level++)
            {
                string today = RulesetLibrary.CurrentRulesetId($"Builtin:VSRG-pulse-p{level}");
                Assert.That(today, Is.EqualTo($"builtin:vsrg-rhythm-judge-r{level}"));
                Assert.That(VsrgRulesetChoice.Parse(today).RhythmJudgeLevel, Is.EqualTo(level));
            }
            foreach (string kept in new[] { "builtin:vsrg-continuous-j4", "builtin:vsrg-rhythm-judge-r3", "my-pulse-rules" })
                Assert.That(RulesetLibrary.CurrentRulesetId(kept), Is.EqualTo(kept));
        }

        [TestCase(Development, new[] { "builtin:typing-rhythm-judge", "builtin:vsrg-rhythm-judge-r7" })]
        [TestCase(Release, new[] { "builtin:typing-standard-j4" })]
        public void PinnedRulesetsStayPinned(string build, string[] expected)
        {
            var library = new RulesetLibrary(root);
            library.EnsureDirectory();
            File.Copy(Fixture(build, "pinned.json"), library.PinnedFilePath);

            Assert.That(library.PinnedIds, Is.EquivalentTo(expected));

            library.TogglePinned(RulesetLibrary.IdVsrgTimedOd9);
            Assert.That(JArray.Parse(File.ReadAllText(library.PinnedFilePath)).Select(id => (string?)id),
                Is.EquivalentTo(expected.Append(RulesetLibrary.IdVsrgTimedOd9)));
        }
    }
}
