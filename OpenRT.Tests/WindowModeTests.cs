using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.Configuration;
using OpenRT.Skinning;

namespace OpenRT.Tests
{
    /// <summary>The window mode setting: what old settings files hold, and what the window keys change to.</summary>
    [TestFixture]
    public class WindowModeTests
    {
        private string dir = "";

        private string FilePath => Path.Combine(dir, SettingsStore.FileName);

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-window-mode-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(dir, recursive: true);

        // Loaded as on a Mac, where no saved choice is moved.
        private (WindowMode Mode, List<string> Reports) Load()
        {
            var reports = new List<string>();
            var skins = new SkinManager(Path.Combine(dir, "Skins"));
            using var store = new SettingsStore(dir, reports.Add);
            SettingsMigrations.Apply(store, macOs: true);
            store.Bind("display.windowMode", skins.WindowMode);
            return (skins.WindowMode.Value, reports);
        }

        [TestCase("\"Borderless\"", WindowMode.Fullscreen)]
        [TestCase("\"borderless\"", WindowMode.Fullscreen)]
        [TestCase("1", WindowMode.Fullscreen)]
        [TestCase("\"Fullscreen\"", WindowMode.Fullscreen)]
        [TestCase("2", WindowMode.Fullscreen)]
        [TestCase("\"Windowed\"", WindowMode.Windowed)]
        [TestCase("0", WindowMode.Windowed)]
        public void ASavedModeOfAnyBuildIsRead(string saved, WindowMode expected)
        {
            File.WriteAllText(FilePath, $$"""{ "display.windowMode": {{saved}} }""");

            var (mode, reports) = Load();

            Assert.That(mode, Is.EqualTo(expected));
            Assert.That(reports, Is.Empty);
        }

        [Test]
        public void ASavedBorderlessIsWrittenBackAsFullscreen()
        {
            File.WriteAllText(FilePath, """{ "display.windowMode": "Borderless" }""");
            var skins = new SkinManager(Path.Combine(dir, "Skins"));
            using (var store = new SettingsStore(dir, _ => { }))
            {
                SettingsMigrations.Apply(store);
                store.Bind("display.windowMode", skins.WindowMode);
                store.Bind("display.showFps", skins.ShowFps);
                skins.ShowFps.Value = !skins.ShowFps.Value;
            }

            Assert.That((string?)JObject.Parse(File.ReadAllText(FilePath))["display.windowMode"], Is.EqualTo("Fullscreen"));
        }

        [Test]
        public void ANewPlayerStartsFullscreenExceptOnAMac()
        {
            Assert.That(WindowModes.AtStartup(dir, macOs: false), Is.EqualTo(WindowMode.Fullscreen));
            Assert.That(WindowModes.AtStartup(dir, macOs: true), Is.EqualTo(WindowMode.Windowed));
            Assert.That(new SkinManager(Path.Combine(dir, "Skins")).WindowMode.Value,
                Is.EqualTo(WindowModes.Default(OperatingSystem.IsMacOS())), "the settings screen shows what the window does");
            Assert.That(File.Exists(FilePath), Is.False, "looking writes nothing");
        }

        [TestCase("\"Windowed\"", WindowMode.Windowed)]
        [TestCase("\"Borderless\"", WindowMode.Fullscreen)]
        [TestCase("\"Fullscreen\"", WindowMode.Fullscreen)]
        public void ASavedChoiceIsKeptOnEverySystem(string saved, WindowMode expected)
        {
            File.WriteAllText(FilePath, $$"""{ "settings.version": 1, "display.windowMode": {{saved}} }""");

            Assert.That(WindowModes.AtStartup(dir, macOs: false), Is.EqualTo(expected));
            Assert.That(WindowModes.AtStartup(dir, macOs: true), Is.EqualTo(expected));
        }

        [TestCase("{ \"display.windowMode\": 99 }")]
        [TestCase("{ \"display.windowMode\": \"Tiny\" }")]
        [TestCase("not a settings file")]
        public void AValueOrFileThatCannotBeReadStartsAsForANewPlayer(string file)
        {
            File.WriteAllText(FilePath, file);

            Assert.That(WindowModes.AtStartup(dir, macOs: false), Is.EqualTo(WindowMode.Fullscreen));
            Assert.That(WindowModes.AtStartup(dir, macOs: true), Is.EqualTo(WindowMode.Windowed));
        }

        // One run of the game: the mode its window opens in, then what the player does before leaving.
        private WindowMode Run(bool macOs = false, Action<SkinManager>? play = null)
        {
            var opened = WindowModes.AtStartup(dir, macOs);
            var skins = new SkinManager(Path.Combine(dir, "Skins"));
            // A new SkinManager starts with the default of the system the test runs on, and nothing is saved until a value changes.
            skins.WindowMode.Default = WindowModes.Default(macOs);
            skins.WindowMode.SetDefault();
            using var store = new SettingsStore(dir, _ => { });
            SettingsMigrations.Apply(store, macOs);
            store.Bind("display.windowMode", skins.WindowMode);
            store.Bind("display.showFps", skins.ShowFps);
            play?.Invoke(skins);
            return opened;
        }

        private static void ChangeAnotherSetting(SkinManager skins) => skins.ShowFps.Value = !skins.ShowFps.Value;

        [TestCase("\"Windowed\"")]
        [TestCase("0")]
        public void AWindowSavedByTheFirstAlphaBecomesFullscreen(string saved)
        {
            File.WriteAllText(FilePath, $$"""{ "display.windowMode": {{saved}}, "timing.audioOffset": -30, "future.key": "kept" }""");

            Assert.That(Run(play: ChangeAnotherSetting), Is.EqualTo(WindowMode.Fullscreen));

            var file = JObject.Parse(File.ReadAllText(FilePath));
            Assert.That((string?)file["display.windowMode"], Is.EqualTo("Fullscreen"));
            Assert.That((int?)file["settings.version"], Is.EqualTo(2));
            Assert.That((int?)file["timing.audioOffset"], Is.EqualTo(-30));
            Assert.That((string?)file["future.key"], Is.EqualTo("kept"));
        }

        [Test]
        public void AWindowChosenAfterwardsStays()
        {
            File.WriteAllText(FilePath, """{ "display.windowMode": "Windowed" }""");

            Assert.That(Run(play: skins => skins.WindowMode.Value = WindowMode.Windowed), Is.EqualTo(WindowMode.Fullscreen));

            Assert.That(Run(), Is.EqualTo(WindowMode.Windowed));
            Assert.That(Run(), Is.EqualTo(WindowMode.Windowed));
        }

        [TestCase(false, WindowMode.Windowed)]
        [TestCase(true, WindowMode.Fullscreen)]
        public void ANewPlayersFirstChoiceStays(bool macOs, WindowMode chosen)
        {
            Assert.That(Run(macOs, skins => skins.WindowMode.Value = chosen), Is.Not.EqualTo(chosen));

            Assert.That(Run(macOs), Is.EqualTo(chosen));
        }

        [Test]
        public void AMacKeepsTheWindowTheFirstAlphaSaved()
        {
            File.WriteAllText(FilePath, """{ "display.windowMode": "Windowed" }""");

            Assert.That(Run(macOs: true, play: ChangeAnotherSetting), Is.EqualTo(WindowMode.Windowed));
            Assert.That(Run(macOs: true), Is.EqualTo(WindowMode.Windowed));
            Assert.That((string?)JObject.Parse(File.ReadAllText(FilePath))["display.windowMode"], Is.EqualTo("Windowed"));
        }

        [Test]
        public void ABorderlessSavedByTheFirstAlphaBecomesFullscreen()
        {
            File.WriteAllText(FilePath, """{ "display.windowMode": "Borderless" }""");

            Assert.That(Run(), Is.EqualTo(WindowMode.Fullscreen));
            Assert.That(Run(macOs: true), Is.EqualTo(WindowMode.Fullscreen));
        }

        [Test]
        public void AFileWithoutTheSettingStartsAsForANewPlayer()
        {
            File.WriteAllText(FilePath, """{ "timing.audioOffset": -30 }""");

            Assert.That(WindowModes.AtStartup(dir, macOs: false), Is.EqualTo(WindowMode.Fullscreen));
            Assert.That(WindowModes.AtStartup(dir, macOs: true), Is.EqualTo(WindowMode.Windowed));
        }

        [TestCase("3")]
        [TestCase("\"next\"")]
        [TestCase("null")]
        public void ANewerOrUnreadableVersionIsLeftAsItIs(string version)
        {
            File.WriteAllText(FilePath, $$"""{ "settings.version": {{version}}, "display.windowMode": "Windowed" }""");

            Assert.That(Run(play: ChangeAnotherSetting), Is.EqualTo(WindowMode.Windowed));

            var file = JObject.Parse(File.ReadAllText(FilePath));
            Assert.That(JToken.DeepEquals(file["settings.version"], JToken.Parse(version)), Is.True);
            Assert.That((string?)file["display.windowMode"], Is.EqualTo("Windowed"));
        }

        [Test]
        public void TheWindowKeysChangeBetweenTheTwoModes()
        {
            Assert.That(WindowModes.Other(WindowMode.Windowed), Is.EqualTo(WindowMode.Fullscreen));
            Assert.That(WindowModes.Other(WindowMode.Fullscreen), Is.EqualTo(WindowMode.Windowed));
        }
    }
}
