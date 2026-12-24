using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Configuration;
using OpenRT.Skinning;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>The Frame limit setting: how it reads, how it is saved, and what becomes of the setting it took over from.</summary>
    [TestFixture]
    public class FrameLimitSettingsTests
    {
        private string dir = "";
        private SkinManager skins = null!;
        private AudioManager audio = null!;

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-frame-limit-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            skins = new SkinManager(Path.Combine(dir, "Skins"));
            audio = new AudioManager();
        }

        [TearDown]
        public void TearDown()
        {
            audio.Dispose();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        private SettingsScreen Screen(Func<double>? refresh)
        {
            var names = new[] { "default" };
            var screen = new SettingsScreen(new SettingsEnvironment(
                skins, audio, () => names, () => "default", _ => { }, () => true, () => { }, () => { }, ScreenRefreshHz: refresh), () => { });
            screen.SelectSection(Texts.Settings.SectionScreen());
            return screen;
        }

        private static SettingInfo FrameLimitRow(SettingsScreen screen) => screen.Settings.Single(s => s.Label == Texts.Settings.FrameLimit());

        [Test]
        public void TheDisplaySectionListsItsSettings()
        {
            var labels = Screen(refresh: null).Settings.Where(s => s.Section == Texts.Settings.SectionScreen()).Select(s => s.Label).ToArray();

            Assert.That(labels, Is.EqualTo(new[] { Texts.Settings.WindowMode(), Texts.Settings.FrameLimit(), Texts.Settings.FrameCounter() }));
        }

        [Test]
        public void TheChoicesCarryTheNumbersOfTheScreen()
        {
            Assert.That(SettingsLabels.EnumOptions<FrameLimit>(limit => SettingsLabels.FrameLimit(limit, 240)),
                Is.EqualTo(new[] { "VSync", "2x (480 FPS)", "4x (960 FPS)", "8x (1920 FPS)", "Unlimited" }));
            Assert.That(SettingsLabels.FrameLimit(FrameLimit.Refresh4x, 0), Is.EqualTo("4x (240 FPS)"), "unknown counts as 60 Hz");
        }

        [Test]
        public void EachChoiceSaysWhatItDoes()
        {
            var said = Enum.GetValues<FrameLimit>().Select(limit => SettingsLabels.FrameLimitDescription(limit, 144)).ToArray();

            Assert.That(said, Is.EqualTo(new[]
            {
                "Draws one frame for each screen refresh.",
                "Draws up to 288 frames a second.",
                "Draws up to 576 frames a second.",
                "Draws up to 1152 frames a second.",
                "Draws as many frames as it can; uses more power."
            }));
        }

        [Test]
        public void TheRowChoosesALimitAndFollowsTheScreen()
        {
            double hz = 144;
            var screen = Screen(() => hz);
            Assert.That(FrameLimitRow(screen).Description, Is.EqualTo("Draws one frame for each screen refresh."));

            screen.HandleKey(Key.Down, ModifierKeys.None);
            screen.HandleKey(Key.Right, ModifierKeys.None);
            screen.HandleKey(Key.Right, ModifierKeys.None);
            Assert.That(skins.FrameLimit.Value, Is.EqualTo(FrameLimit.Refresh4x));
            Assert.That(FrameLimitRow(screen).Description, Is.EqualTo("Draws up to 576 frames a second."));

            hz = 240;
            Assert.That(FrameLimitRow(screen).Description, Is.EqualTo("Draws up to 960 frames a second."));
        }

        [TestCase("99")]
        [TestCase("\"Fast\"")]
        public void ADamagedFrameLimitReadsAsTheDefaultAndIsSavedAsIt(string damaged)
        {
            string path = Path.Combine(dir, SettingsStore.FileName);
            File.WriteAllText(path, $$"""{ "display.frameLimit": {{damaged}} }""");
            using (var store = new SettingsStore(dir, _ => { }))
            {
                store.Bind("display.showFps", skins.ShowFps);
                store.Bind("display.frameLimit", skins.FrameLimit);
                Assert.That(skins.FrameLimit.Value, Is.EqualTo(FrameLimit.VSync));

                // The row has VSync chosen, so one step to the right is the choice after it.
                var screen = Screen(refresh: null);
                screen.HandleKey(Key.Down, ModifierKeys.None);
                screen.HandleKey(Key.Right, ModifierKeys.None);
                Assert.That(skins.FrameLimit.Value, Is.EqualTo(FrameLimit.Refresh2x));
                screen.HandleKey(Key.Left, ModifierKeys.None);
            }

            Assert.That((string?)JObject.Parse(File.ReadAllText(path))["display.frameLimit"], Is.EqualTo("VSync"));
        }

        [Test]
        public void ADamagedFrameLimitIsSavedAsTheDefaultWhenAnotherSettingChanges()
        {
            string path = Path.Combine(dir, SettingsStore.FileName);
            File.WriteAllText(path, """{ "display.frameLimit": 99 }""");
            using (var store = new SettingsStore(dir, _ => { }))
            {
                store.Bind("display.showFps", skins.ShowFps);
                store.Bind("display.frameLimit", skins.FrameLimit);
                skins.ShowFps.Value = !skins.ShowFps.Value;
            }

            Assert.That((string?)JObject.Parse(File.ReadAllText(path))["display.frameLimit"], Is.EqualTo("VSync"));
        }

        [Test]
        public void AFileWithTheOldThreadingSettingLoadsWithoutAWarningAndKeepsItsOtherSettings()
        {
            string path = Path.Combine(dir, SettingsStore.FileName);
            File.WriteAllText(path, """
                {
                  "display.executionMode": "SingleThreaded",
                  "display.windowMode": "Borderless",
                  "display.showFps": false,
                  "timing.audioOffset": -30
                }
                """);
            var reports = new List<string>();
            using (var store = new SettingsStore(dir, reports.Add))
            {
                SettingsMigrations.Apply(store);
                store.Bind("display.windowMode", skins.WindowMode);
                store.Bind("display.showFps", skins.ShowFps);
                store.Bind("display.frameLimit", skins.FrameLimit);
                store.Bind("timing.audioOffset", skins.AudioOffset);

                Assert.That(skins.FrameLimit.Value, Is.EqualTo(FrameLimit.VSync), "the pace the game had before");
                Assert.That(skins.WindowMode.Value, Is.EqualTo(WindowMode.Fullscreen));
                Assert.That(skins.ShowFps.Value, Is.False);
                Assert.That(skins.AudioOffset.Value, Is.EqualTo(-30));
                skins.FrameLimit.Value = FrameLimit.Unlimited;
            }

            Assert.That(reports, Is.Empty);
            var saved = JObject.Parse(File.ReadAllText(path));
            Assert.That((string?)saved["display.frameLimit"], Is.EqualTo("Unlimited"));
            Assert.That((string?)saved["display.windowMode"], Is.EqualTo("Fullscreen"));
            Assert.That((int?)saved["timing.audioOffset"], Is.EqualTo(-30));
            Assert.That((string?)saved["display.executionMode"], Is.EqualTo("SingleThreaded"), "kept for older builds");
        }
    }
}
