using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Storage;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>A settings file dropped on the window while something is open that it would push aside.</summary>
    [TestFixture]
    public class SettingsFileDropTests
    {
        private static Stage3UiAuditTests.HeadlessCanvas? canvas;
        private ScreenRig rig = null!;
        private string file = "";

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            UiCapture.EnsureVulkanLoader();
            canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            UiPainter.Audit = null;
            canvas?.Dispose();
            canvas = null;
        }

        [SetUp]
        public void SetUp()
        {
            rig = new ScreenRig();
            rig.Skins.PlayerName.Value = "Before";
            file = Path.Combine(rig.Root, "exported.json");
            File.WriteAllText(file, """{ "version": 1, "exportDate": "2030-01-02T03:04:05.000Z", "audio": { "masterVolume": 37 } }""");
        }

        [TearDown]
        public void TearDown() => rig?.Dispose();

        private double MasterVolume => rig.Get<AudioManager>("audioManager").MasterVolume.Value;

        private bool Told(string description) => ((IEnumerable)ScreenRig.Peek(rig.Toasts, "activeToasts")!)
            .Cast<NotificationToast>().Any(toast => toast.Title == Texts.Import.FailureTitle() && toast.Description == description);

        // The editor over a copy of a built-in ruleset, with a change made by the arrow keys and not saved.
        private void EditARuleset()
        {
            rig.Call("OpenRulesetManager");
            var copy = rig.Rulesets.Clone(RulesetLibrary.IdVsrgContinuousJ4, "Mine");
            Assert.That(rig.Editor.Open(copy.Id), Is.True);
            rig.Press(Key.Tab, ModifierKeys.Control);
            rig.Press(Key.Tab, ModifierKeys.Control);
            for (int i = 0; i < 20 && !rig.Editor.IsDirty; i++)
            {
                rig.Press(Key.Right);
                if (!rig.Editor.IsDirty) rig.Press(Key.Down);
            }

            Assert.That(rig.Editor.IsDirty, Is.True);
        }

        private void Discard(bool byMouse)
        {
            Assert.That(rig.Editor.HasDialog, Is.True, "the editor asks first");
            if (byMouse)
            {
                if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
                rig.Draw(canvas);
                rig.Click(ScreenRig.Drawn<RulesetEditorHits>(rig.Editor, "Hits").DialogButtons[1]);
            }
            else
            {
                rig.Press(Key.Tab);
                rig.Press(Key.Enter);
            }

            rig.Settle();
        }

        private void KeepEditing(bool byMouse)
        {
            Assert.That(rig.Editor.HasDialog, Is.True, "the editor asks first");
            if (byMouse)
            {
                if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
                rig.Draw(canvas);
                rig.Click(ScreenRig.Drawn<RulesetEditorHits>(rig.Editor, "Hits").DialogButtons[0]);
            }
            else
            {
                rig.Press(Key.Enter);
            }

            rig.Settle();
        }

        [Test]
        public void AFileAsksBeforeItDropsUnsavedRulesetEdits()
        {
            EditARuleset();
            double volume = MasterVolume;

            rig.Drop(file);

            Assert.That((rig.Editor.IsOpen, rig.Editor.HasDialog, rig.Editor.IsDirty, rig.PageOpen), Is.EqualTo((true, true, true, false)));
            Assert.That(MasterVolume, Is.EqualTo(volume), "nothing is read in before the answer");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AFileIsReadInOnceTheEditsAreDiscarded(bool byMouse)
        {
            EditARuleset();
            rig.Drop(file);

            Discard(byMouse);

            Assert.That((rig.Editor.IsOpen, rig.Manager.IsOpen, rig.PageOpen), Is.EqualTo((false, false, true)));
            Assert.That(rig.Page.ShownSection, Is.EqualTo(SettingsCatalog.ImportSectionName));
            Assert.That(MasterVolume, Is.LessThan(100.0), "the file turns the volume down");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AFileIsLeftAloneWhenThePlayerKeepsEditing(bool byMouse)
        {
            EditARuleset();
            double volume = MasterVolume;
            rig.Drop(file);

            KeepEditing(byMouse);

            Assert.That((rig.Editor.IsOpen, rig.Editor.HasDialog, rig.Editor.IsDirty, rig.PageOpen), Is.EqualTo((true, false, true, false)));
            Assert.That(Told("exported.json"), Is.True, "the player is told the file was left out");

            // Leaving later is leaving the editor only: the file does not come back.
            rig.Press(Key.Escape);
            Discard(byMouse: false);

            Assert.That((rig.Editor.IsOpen, rig.PageOpen, MasterVolume), Is.EqualTo((false, false, volume)));
        }

        [Test]
        public void AFileThatIsNoExportSaysSoAndAsksNothingOfTheEditor()
        {
            EditARuleset();
            string other = Path.Combine(rig.Root, "notes.json");
            File.WriteAllText(other, """["milk", "bread"]""");

            rig.Drop(other);

            Assert.That((rig.Editor.IsOpen, rig.Editor.HasDialog, rig.Editor.IsDirty, rig.PageOpen), Is.EqualTo((true, false, true, false)));
            Assert.That(Told(Texts.Import.FailureLine("notes.json", Texts.Import.SettingsFileUnrecognized())), Is.True);
        }

        [Test]
        public void AFileOpensTheSettingsAtOnceOverAnEditorWithNothingUnsaved()
        {
            rig.Call("OpenRulesetManager");
            var copy = rig.Rulesets.Clone(RulesetLibrary.IdVsrgContinuousJ4, "Mine");
            Assert.That(rig.Editor.Open(copy.Id), Is.True);

            rig.Drop(file);

            Assert.That((rig.Editor.IsOpen, rig.PageOpen), Is.EqualTo((false, true)));
            Assert.That(MasterVolume, Is.LessThan(100.0), "the file turns the volume down");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AFileClosesTheModsThatWouldLieOverTheSettings(bool overThePanel)
        {
            if (overThePanel) rig.Press(Key.O, ModifierKeys.Control);
            if (overThePanel) rig.Call("OpenMods");
            else rig.Press(Key.F1);
            Assert.That(rig.Mods.IsOpen, Is.True);

            rig.Drop(file);

            Assert.That((rig.Mods.IsOpen, rig.PageOpen), Is.EqualTo((false, true)));
            rig.Press(Key.Escape);
            Assert.That(rig.PageOpen, Is.False, "the page takes the keys");
        }
    }
}
