using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.Configuration;
using OpenRT.Framework.Bindables;
using OpenRT.Skinning;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;

namespace OpenRT.Tests
{
    [TestFixture]
    public class SettingsStoreTests
    {
        private string dir = "";
        private readonly List<string> reports = new();

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-settings-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            reports.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        private string FilePath => Path.Combine(dir, SettingsStore.FileName);

        [Test]
        public void ChangedSettingsAreSavedAndRestoredNextTime()
        {
            using (var store = new SettingsStore(dir, reports.Add))
            {
                var offset = new BindableDouble(0.0, -1000.0, 1000.0, 1.0);
                var mode = new Bindable<WindowMode>(WindowMode.Windowed);
                store.Bind("timing.audioOffset", offset);
                store.Bind("display.windowMode", mode);
                offset.Value = -24.0;
                mode.Value = WindowMode.Fullscreen;
                store.Flush();
            }

            Assert.That((string?)JObject.Parse(File.ReadAllText(FilePath))["display.windowMode"], Is.EqualTo("Fullscreen"), "enums are saved by name");

            using var next = new SettingsStore(dir, reports.Add);
            var restoredOffset = new BindableDouble(0.0, -1000.0, 1000.0, 1.0);
            var restoredMode = new Bindable<WindowMode>(WindowMode.Windowed);
            next.Bind("timing.audioOffset", restoredOffset);
            next.Bind("display.windowMode", restoredMode);
            Assert.That(restoredOffset.Value, Is.EqualTo(-24.0));
            Assert.That(restoredMode.Value, Is.EqualTo(WindowMode.Fullscreen));
            Assert.That(reports, Is.Empty);
        }

        [Test]
        public void AValueThatCannotBeReadKeepsTheDefault()
        {
            File.WriteAllText(FilePath, "{ \"display.showFps\": \"not a bool\", \"timing.initialDelay\": 99 }");
            using var store = new SettingsStore(dir, reports.Add);
            var showFps = new BindableBool(true);
            var delay = new BindableDouble(1.5, 0.0, 3.0, 0.1);

            store.Bind("display.showFps", showFps);
            store.Bind("timing.initialDelay", delay);

            Assert.That(showFps.Value, Is.True);
            Assert.That(reports, Has.Some.Contains("ERR_SETTINGS_VALUE_INVALID"));
            Assert.That(delay.Value, Is.EqualTo(3.0), "an out-of-range number is clamped by the setting itself");
        }

        [Test]
        public void AChangeWhoseSaveFailedIsWrittenByTheNextFlush()
        {
            using var store = new SettingsStore(dir, reports.Add);
            var showFps = new BindableBool(false);
            store.Bind("display.showFps", showFps);
            // A folder in the file's place fails every save, whatever the system allows for an open file.
            Directory.CreateDirectory(FilePath);
            showFps.Value = true;
            store.Flush();
            Assert.That(reports, Has.Some.Contains("ERR_SETTINGS_SAVE_FAILED"));
            Directory.Delete(FilePath);

            store.Flush();

            Assert.That(JObject.Parse(File.ReadAllText(FilePath))["display.showFps"]!.Value<bool>(), Is.True);
        }

        [Test]
        public void LeavingTheGameWaitsForASaveThatIsStillRunning()
        {
            using var failing = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            // The first save fails and is held where it reports that, still inside the write.
            void HoldTheFirstReport(string line)
            {
                if (failing.IsSet) return;
                failing.Set();
                release.Wait(HangGuard.Limit);
            }
            using var store = new SettingsStore(dir, HoldTheFirstReport);
            var showFps = new BindableBool(false);
            store.Bind("display.showFps", showFps);
            Directory.CreateDirectory(FilePath);
            showFps.Value = true;
            var running = Task.Run(store.Flush);
            HangGuard.Wait(failing, "the first save to run");
            Directory.Delete(FilePath);

            var leaving = Task.Run(store.Flush);
            bool leftEarly = leaving.Wait(200);
            release.Set();

            HangGuard.Wait("both saves to finish", running, leaving);
            Assert.That(leftEarly, Is.False);
            Assert.That(JObject.Parse(File.ReadAllText(FilePath))["display.showFps"]!.Value<bool>(), Is.True);
        }

        [Test]
        public void AnUnreadableFileIsKeptAsideAndDefaultsAreUsed()
        {
            File.WriteAllText(FilePath, "{ broken");
            using var store = new SettingsStore(dir, reports.Add);
            var showFps = new BindableBool(true);
            store.Bind("display.showFps", showFps);

            Assert.That(showFps.Value, Is.True);
            Assert.That(File.ReadAllText(FilePath + ".bad"), Is.EqualTo("{ broken"));
            Assert.That(reports, Has.Some.Contains("ERR_SETTINGS_UNREADABLE"));
        }

        [Test]
        public void KeysThisBuildDoesNotKnowSurviveASave()
        {
            File.WriteAllText(FilePath, "{ \"future.setting\": 42 }");
            using (var store = new SettingsStore(dir, reports.Add))
            {
                var showFps = new BindableBool(true);
                store.Bind("display.showFps", showFps);
                showFps.Value = false;
                store.Flush();
            }

            var saved = JObject.Parse(File.ReadAllText(FilePath));
            Assert.That((int?)saved["future.setting"], Is.EqualTo(42));
            Assert.That((bool?)saved["display.showFps"], Is.False);
        }

        [Test]
        public void AReadOnlyStoreNeverWrites()
        {
            using (var store = new SettingsStore(dir, reports.Add, writable: false))
            {
                var showFps = new BindableBool(true);
                store.Bind("display.showFps", showFps);
                showFps.Value = false;
                store.Flush();
            }

            Assert.That(File.Exists(FilePath), Is.False);
        }

        [Test]
        public void AnOldKeyIsCarriedOverToItsNewKeyAndKept()
        {
            File.WriteAllText(FilePath, "{ \"gameplay.approachRate\": 10.0, \"timing.initialDelay\": 0.75 }");
            using (var store = new SettingsStore(dir, reports.Add))
            {
                SettingsMigrations.Apply(store);
                var approach = new BindableInt(1300, 200, 10000, 10);
                var delay = new BindableInt(1500, 0, 3000, 100);
                store.Bind("gameplay.approachTimeMs", approach);
                store.Bind("timing.initialDelayMs", delay);
                Assert.That(approach.Value, Is.EqualTo(450), "approach rate 10 was a 450 ms approach");
                Assert.That(delay.Value, Is.EqualTo(750));
                approach.Value = 420;
                store.Flush();
            }

            var saved = JObject.Parse(File.ReadAllText(FilePath));
            Assert.That((int?)saved["gameplay.approachTimeMs"], Is.EqualTo(420));
            Assert.That((double?)saved["gameplay.approachRate"], Is.EqualTo(10.0), "an older build still finds its own key");
            Assert.That(reports, Is.Empty);
        }

        [Test]
        public void ASavedNewKeyIsNotOverwrittenByTheOldOne()
        {
            File.WriteAllText(FilePath, "{ \"gameplay.approachRate\": 10.0, \"gameplay.approachTimeMs\": 900 }");
            using var store = new SettingsStore(dir, reports.Add);
            SettingsMigrations.Apply(store);
            var approach = new BindableInt(1300, 200, 10000, 10);
            store.Bind("gameplay.approachTimeMs", approach);
            Assert.That(approach.Value, Is.EqualTo(900));
        }

        [Test]
        public void AnUnreadableOldValueKeepsTheNewDefault()
        {
            File.WriteAllText(FilePath, "{ \"timing.initialDelay\": \"soon\" }");
            using var store = new SettingsStore(dir, reports.Add);
            SettingsMigrations.Apply(store);
            var delay = new BindableInt(1500, 0, 3000, 100);
            store.Bind("timing.initialDelayMs", delay);
            Assert.That(delay.Value, Is.EqualTo(1500));
            Assert.That(reports, Has.Some.Contains("ERR_SETTINGS_MIGRATION_FAILED"));
        }

        [TestCase(1.0, 1680)]
        [TestCase(5.0, 1200)]
        [TestCase(7.5, 825)]
        [TestCase(10.0, 450)]
        public void LegacyApproachRatesKeepTheirApproachTime(double rate, int expectedMs)
        {
            Assert.That(SettingsMigrations.ApproachTimeFromLegacyRate(rate), Is.EqualTo(expectedMs));
        }

        [Test]
        public void ABurstOfChangesIsOneWriteOfTheLastValueAfterTheDelay()
        {
            const int attempts = 20;
            var burst = new System.Diagnostics.Stopwatch();
            SettingsStore changed;
            string file;
            bool writtenAtOnce;
            int savedAtOnce;

            // A stall in the middle of the burst can outlast the delay and split it into two writes, which says nothing about
            // the store: the burst is repeated on a fresh store until a run of it has no stall.
            for (int attempt = 1; ; attempt++)
            {
                string folder = FolderOfItsOwn();
                file = Path.Combine(folder, SettingsStore.FileName);
                changed = new SettingsStore(folder, reports.Add);
                var volume = new BindableDouble(100.0, 0.0, 100.0);
                changed.Bind("audio.master", volume, SettingsStore.QuickSaveDelayMs);

                burst.Restart();
                for (int percent = 99; percent >= 80; percent--) volume.Value = percent;
                writtenAtOnce = File.Exists(file);
                savedAtOnce = changed.SaveCount;
                burst.Stop();

                if (burst.ElapsedMilliseconds < SettingsStore.QuickSaveDelayMs / 2 || attempt == attempts) break;
                changed.Dispose();
            }

            using var store = changed;
            Assume.That(burst.ElapsedMilliseconds, Is.LessThan(SettingsStore.QuickSaveDelayMs / 2), "the burst ran without a stall");

            Assert.That(writtenAtOnce, Is.False, "nothing is written on the thread that changes the value");
            Assert.That(savedAtOnce, Is.Zero);
            HangGuard.Until(() => File.Exists(file) && store.SaveCount > 0, "the pending change to be written without a Flush");
            Assert.That((double?)JObject.Parse(File.ReadAllText(file))["audio.master"], Is.EqualTo(80.0));

            // Another delay later nothing more has been written: the twenty steps were one write.
            System.Threading.Thread.Sleep(SettingsStore.QuickSaveDelayMs * 3);
            Assert.That(store.SaveCount, Is.EqualTo(1));
        }

        // For a test that repeats itself: a save that a slow disk holds up past Dispose must not land in the next attempt.
        private string FolderOfItsOwn() => Directory.CreateDirectory(Path.Combine(dir, Guid.NewGuid().ToString("N"))).FullName;

        [Test]
        public void ASettingBoundWithTheQuickDelayIsSavedBeforeADefaultOneWould()
        {
            TimeSpan TimeToWriteAQuickChange()
            {
                string folder = FolderOfItsOwn();
                string file = Path.Combine(folder, SettingsStore.FileName);
                using var store = new SettingsStore(folder, reports.Add);
                var quick = new BindableDouble(100.0, 0.0, 100.0);
                var slow = new BindableDouble(100.0, 0.0, 100.0);
                store.Bind("audio.master", quick, SettingsStore.QuickSaveDelayMs);
                store.Bind("display.scale", slow);

                // A default-delay change is still waiting after the quick delay has long passed. A slow machine can oversleep
                // the default delay too, and then the attempt says nothing.
                var sinceSlow = System.Diagnostics.Stopwatch.StartNew();
                slow.Value = 50.0;
                System.Threading.Thread.Sleep(SettingsStore.QuickSaveDelayMs * 2);
                bool written = File.Exists(file);
                if (sinceSlow.ElapsedMilliseconds >= SettingsStore.SaveDelayMs - 50) return TimeSpan.MaxValue;
                Assert.That(written, Is.False);

                var sinceQuick = System.Diagnostics.Stopwatch.StartNew();
                quick.Value = 40.0;
                HangGuard.Until(() => File.Exists(file), "the quick change to be written");
                return sinceQuick.Elapsed;
            }

            // Written after the default delay instead, every attempt would take at least that long.
            var enough = TimeSpan.FromMilliseconds(SettingsStore.SaveDelayMs - 50);
            var fastest = Fastest.Of(20, enough, TimeToWriteAQuickChange);
            Assume.That(fastest, Is.Not.EqualTo(TimeSpan.MaxValue), "a sleep ended inside the default delay");
            Assert.That(fastest, Is.LessThan(enough), "the quick change is written well before the default delay");
        }

        [Test]
        public void RestoringAValueDoesNotWriteTheFile()
        {
            File.WriteAllText(FilePath, "{ \"display.showFps\": false }");
            var before = File.GetLastWriteTimeUtc(FilePath);
            using (var store = new SettingsStore(dir, reports.Add))
            {
                store.Bind("display.showFps", new BindableBool(true));
                store.Flush();
            }

            Assert.That(File.GetLastWriteTimeUtc(FilePath), Is.EqualTo(before));
        }

        [Test]
        public void PlayerNameAndStoryboardVisualsKeepTheirDefaultsWhenAbsent()
        {
            var skins = new SkinManager(Path.Combine(dir, "Skins"));
            using var store = new SettingsStore(dir, reports.Add);
            store.Bind("player.name", skins.PlayerName);
            store.Bind("gameplay.storyboardVisuals", skins.StoryboardVisuals);

            Assert.That(skins.PlayerName.Value, Is.EqualTo(""));
            if (!string.IsNullOrEmpty(Environment.UserName))
                Assert.That(skins.PlayerName.Value, Is.Not.EqualTo(Environment.UserName));
            Assert.That(skins.StoryboardVisuals.Value, Is.True);
            Assert.That(reports, Is.Empty);
        }

        [Test]
        public void PlayerNameRoundTripsNonBlankAndBlankValues()
        {
            var skins = new SkinManager(Path.Combine(dir, "Skins"));
            using (var store = new SettingsStore(dir, reports.Add))
            {
                store.Bind("player.name", skins.PlayerName);
                skins.PlayerName.Value = "Mira Lin";
                store.Flush();
            }

            Assert.That((string?)JObject.Parse(File.ReadAllText(FilePath))["player.name"], Is.EqualTo("Mira Lin"));

            var restored = new SkinManager(Path.Combine(dir, "Restored"));
            using (var next = new SettingsStore(dir, reports.Add))
            {
                next.Bind("player.name", restored.PlayerName);
                Assert.That(restored.PlayerName.Value, Is.EqualTo("Mira Lin"));

                restored.PlayerName.Value = "";
                next.Flush();
            }

            Assert.That((string?)JObject.Parse(File.ReadAllText(FilePath))["player.name"], Is.EqualTo(""));

            var blank = new SkinManager(Path.Combine(dir, "Blank"));
            using var reload = new SettingsStore(dir, reports.Add);
            reload.Bind("player.name", blank.PlayerName);
            Assert.That(blank.PlayerName.Value, Is.EqualTo(""));
            Assert.That(reports, Is.Empty);
        }

        [TestCase("  \tMira\nLin\u007F  ", "MiraLin")]
        [TestCase("   \t\r\n  ", "")]
        [TestCase("  Renée 太郎  ", "Renée 太郎")]
        [TestCase("123456789012345678901234567890123456", "12345678901234567890123456789012")]
        public void SavedPlayerNameIsSanitizedOnLoadAndWrittenCleanOnNextSave(string raw, string expected)
        {
            File.WriteAllText(FilePath, new JObject { ["player.name"] = raw }.ToString());
            var skins = new SkinManager(Path.Combine(dir, "Skins"));
            using (var store = new SettingsStore(dir, reports.Add))
            {
                store.Bind("player.name", skins.PlayerName);
                store.Bind("gameplay.storyboardVisuals", skins.StoryboardVisuals);
                Assert.That(skins.PlayerName.Value, Is.EqualTo(expected));
                skins.StoryboardVisuals.Value = false;
                store.Flush();
            }

            Assert.That((string?)JObject.Parse(File.ReadAllText(FilePath))["player.name"], Is.EqualTo(expected));

            var reloaded = new SkinManager(Path.Combine(dir, "Reloaded"));
            using var next = new SettingsStore(dir, reports.Add);
            next.Bind("player.name", reloaded.PlayerName);
            Assert.That(reloaded.PlayerName.Value, Is.EqualTo(expected));
            Assert.That(reports, Is.Empty);
        }

        [Test]
        public void StoryboardVisualsSavesAndReloadsBothValuesAndRejectsInvalidJson()
        {
            var skins = new SkinManager(Path.Combine(dir, "Skins"));
            using (var store = new SettingsStore(dir, reports.Add))
            {
                store.Bind("gameplay.storyboardVisuals", skins.StoryboardVisuals);
                skins.StoryboardVisuals.Value = false;
                store.Flush();
            }

            Assert.That((bool?)JObject.Parse(File.ReadAllText(FilePath))["gameplay.storyboardVisuals"], Is.False);

            var disabled = new SkinManager(Path.Combine(dir, "Disabled"));
            using (var next = new SettingsStore(dir, reports.Add))
            {
                next.Bind("gameplay.storyboardVisuals", disabled.StoryboardVisuals);
                Assert.That(disabled.StoryboardVisuals.Value, Is.False);

                disabled.StoryboardVisuals.Value = true;
                next.Flush();
            }

            var enabled = new SkinManager(Path.Combine(dir, "Enabled"));
            using (var reload = new SettingsStore(dir, reports.Add))
            {
                reload.Bind("gameplay.storyboardVisuals", enabled.StoryboardVisuals);
                Assert.That(enabled.StoryboardVisuals.Value, Is.True);
                Assert.That(reports, Is.Empty);
            }

            File.WriteAllText(FilePath, "{ \"gameplay.storyboardVisuals\": \"not a bool\", \"player.name\": [1, 2] }");
            var fallback = new SkinManager(Path.Combine(dir, "Fallback"));
            using var bad = new SettingsStore(dir, reports.Add);
            bad.Bind("gameplay.storyboardVisuals", fallback.StoryboardVisuals);
            bad.Bind("player.name", fallback.PlayerName);
            Assert.That(fallback.StoryboardVisuals.Value, Is.True);
            Assert.That(fallback.PlayerName.Value, Is.EqualTo(""));
            Assert.That(reports, Has.Some.Contains("ERR_SETTINGS_VALUE_INVALID"));
        }

        [Test]
        public void ModesMigrationIsIdempotentAndPreservesLegacyFlatKeysAndUnknownKeys()
        {
            File.WriteAllText(FilePath, """
            {
              "skin.keySize": 1.25,
              "timing.audioOffset": -12,
              "future.flatKey": "kept",
              "modes": {
                "futureMode": { "enabled": true },
                "vsrg": {
                  "defaults": {
                    "scrollSpeedPxPerSec": 1150.0
                  }
                }
              }
            }
            """);

            using (var store = new SettingsStore(dir, reports.Add))
            {
                SettingsMigrations.Apply(store);
                SettingsMigrations.Apply(store);
                var vsrg = new VsrgSettings(reports.Add);
                vsrg.BindTo(store);

                Assert.That(vsrg.ScrollSpeed.Value, Is.EqualTo(1150.0), "existing vsrg default is preserved");
                Assert.That(vsrg.TypingActiveRulesetId.Value, Is.EqualTo(OpenRT.Storage.RulesetLibrary.IdTypingRhythmJudge));
                vsrg.Upscroll.Value = true;
                store.Flush();
            }

            var saved = JObject.Parse(File.ReadAllText(FilePath));
            Assert.That((double?)saved["skin.keySize"], Is.EqualTo(1.25));
            Assert.That((int?)saved["timing.audioOffset"], Is.EqualTo(-12));
            Assert.That((string?)saved["future.flatKey"], Is.EqualTo("kept"));
            Assert.That((bool?)saved["modes"]?["futureMode"]?["enabled"], Is.True);
            Assert.That((double?)saved["modes"]?["vsrg"]?["defaults"]?["scrollSpeedPxPerSec"], Is.EqualTo(1150.0));
            Assert.That((bool?)saved["modes"]?["vsrg"]?["defaults"]?["upscroll"], Is.True);
            Assert.That(reports, Is.Empty);
        }

        [Test]
        public void UiSkinSelectionPersistsAcrossRestartsAndFallsBackToDefaultWhenMissing()
        {
            string uiSkinsDir = Path.Combine(dir, "UiSkins");
            Directory.CreateDirectory(uiSkinsDir);
            File.WriteAllText(Path.Combine(uiSkinsDir, "nightfall.json"), """{ "name": "nightfall", "extends": "default" }""");

            using (var library = new UiSkinLibrary(uiSkinsDir, watch: false))
            using (var store = new SettingsStore(dir, reports.Add))
            {
                var skins = new SkinManager(Path.Combine(dir, "Skins"));
                store.Bind("ui.skin", skins.UiSkin);
                using var gallery = new SkinGallery(library, _ => PreviewData.Samples(), skins);
                Game.RestoreUiSkin(gallery, skins);
                Assert.That(gallery.SkinName, Is.EqualTo(UiSkinLoader.DefaultName));

                Game.SelectUiSkin(gallery, skins, "nightfall");
                store.Flush();

                Assert.That(gallery.SkinName, Is.EqualTo("nightfall"));
                Assert.That(skins.UiSkin.Value, Is.EqualTo("nightfall"));
            }

            Assert.That((string?)JObject.Parse(File.ReadAllText(FilePath))["ui.skin"], Is.EqualTo("nightfall"));

            using (var library = new UiSkinLibrary(uiSkinsDir, watch: false))
            using (var store = new SettingsStore(dir, reports.Add))
            {
                var skins = new SkinManager(Path.Combine(dir, "Skins"));
                store.Bind("ui.skin", skins.UiSkin);
                using var gallery = new SkinGallery(library, _ => PreviewData.Samples(), skins);
                Game.RestoreUiSkin(gallery, skins);

                Assert.That(gallery.SkinName, Is.EqualTo("nightfall"));
            }

            File.Delete(Path.Combine(uiSkinsDir, "nightfall.json"));

            using (var library = new UiSkinLibrary(uiSkinsDir, watch: false))
            using (var store = new SettingsStore(dir, reports.Add))
            {
                var skins = new SkinManager(Path.Combine(dir, "Skins"));
                store.Bind("ui.skin", skins.UiSkin);
                using var gallery = new SkinGallery(library, _ => PreviewData.Samples(), skins);
                Game.RestoreUiSkin(gallery, skins);

                Assert.That(gallery.SkinName, Is.EqualTo(UiSkinLoader.DefaultName));
            }
            Assert.That(reports, Is.Empty);
        }
    }
}
