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

        private (WindowMode Mode, List<string> Reports) Load()
        {
            var reports = new List<string>();
            var skins = new SkinManager(Path.Combine(dir, "Skins"));
            using var store = new SettingsStore(dir, reports.Add);
            SettingsMigrations.Apply(store);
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
            File.WriteAllText(FilePath, $$"""{ "display.windowMode": {{saved}} }""");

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

        [Test]
        public void TheWindowKeysChangeBetweenTheTwoModes()
        {
            Assert.That(WindowModes.Other(WindowMode.Windowed), Is.EqualTo(WindowMode.Fullscreen));
            Assert.That(WindowModes.Other(WindowMode.Fullscreen), Is.EqualTo(WindowMode.Windowed));
        }
    }
}
