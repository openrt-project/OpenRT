using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Configuration;
using OpenRT.Input;
using OpenRT.Skinning;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// The key-binding row of the free typing key, on the settings page and in the sidebar (which read the same catalog): its text in
    /// each state, what a key does while it waits, the refused keys and their remark, and how the setting is saved. The screens are
    /// the real ones, fed keys as the input layers feed them; nothing is drawn.
    /// </summary>
    [TestFixture("page")]
    [TestFixture("sidebar")]
    public class KeyBindingRowTests
    {
        private static string Row => Texts.Settings.FreeTypingKey();

        private readonly string kind;
        private string dir = "";
        private SkinManager skins = null!;
        private AudioManager audio = null!;
        private SettingsScreen page = null!;
        private SettingsSidebar sidebar = null!;

        public KeyBindingRowTests(string kind)
        {
            this.kind = kind;
        }

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-key-binding-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            skins = new SkinManager(Path.Combine(dir, "Skins"));
            audio = new AudioManager();
            var names = new[] { "default" };
            var environment = new SettingsEnvironment(skins, audio, () => names, () => "default", _ => { }, () => true, () => { }, () => { });
            page = new SettingsScreen(environment, () => { });
            sidebar = new SettingsSidebar(environment, () => { }, (_, _, _) => { });
        }

        [TearDown]
        public void TearDown()
        {
            audio.Dispose();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        private bool OnPage => kind == "page";

        private bool IsCapturing => OnPage ? page.IsCapturingKey : sidebar.IsCapturingKey;

        private string? Text => OnPage ? page.KeyBindingText(Row) : sidebar.KeyBindingText(Row);

        private string? Note => OnPage ? page.KeyBindingNote(Row) : sidebar.KeyBindingNote(Row);

        private string? Focused => OnPage ? page.FocusedRow : sidebar.FocusedRow;

        private void Offer(Key key)
        {
            if (OnPage) page.HandleCapturedKey(key);
            else sidebar.HandleCapturedKey(key);
        }

        private void Press(Key key)
        {
            if (OnPage) page.HandleKey(key, ModifierKeys.None);
            else sidebar.HandleKey(key, ModifierKeys.None);
        }

        private bool BeginCapture() => OnPage ? page.BeginKeyCapture(Row) : sidebar.BeginKeyCapture(Row);

        // The keyboard's way to the row: its section, then the arrow keys down to it.
        private void FocusTheRow()
        {
            if (OnPage) page.SelectSection(Texts.Settings.SectionDuringPlay());
            else sidebar.SelectSection(Texts.Settings.SectionDuringPlay());
            for (int i = 0; i < 40 && Focused != Row; i++) Press(Key.Down);
            Assert.That(Focused, Is.EqualTo(Row));
        }

        // ---------------------------------------------------------------- where it is and what it says

        [Test]
        public void TheRowIsUnderTypingRightAfterTheCapsLockIndicator()
        {
            var rows = (OnPage ? page.Settings : sidebar.Settings).Where(s => s.Section == Texts.Settings.SectionDuringPlay()).ToList();
            int caps = rows.FindIndex(r => r.Label == Texts.Settings.CapsLockWarning());

            Assert.That(caps, Is.GreaterThanOrEqualTo(0));
            Assert.That(rows[caps + 1].Label, Is.EqualTo(Row));
            Assert.That(rows[caps + 1].Description, Is.EqualTo("Opens an unscored text box during a play."));
            Assert.That(rows[caps + 1].Keywords, Is.Not.Empty);
            Assert.That(rows[caps + 1].Keywords.Count, Is.LessThanOrEqualTo(SettingsSearch.MaxKeywords));
        }

        [Test]
        public void TheRowIsFoundBySearchingItsWords()
        {
            foreach (string words in new[] { "free typing", "typing key", "hotkey" })
            {
                if (OnPage) page.SetQuery(words);
                else sidebar.SetQuery(words);

                Assert.That(OnPage ? page.FocusedRow : sidebar.FocusedRow, Is.EqualTo(Row), words);
            }
        }

        [Test]
        public void TheButtonSaysNoneUntilAKeyIsBound()
        {
            Assert.That(skins.FreeTypingKey.Value, Is.Null);
            Assert.That(Text, Is.EqualTo("None"));
            Assert.That(IsCapturing, Is.False);
        }

        [TestCase(Key.F12)]
        [TestCase(Key.F11)]
        [TestCase(Key.A)]
        [TestCase((Key)9999)]
        public void AHandEditedSavedKeyThePlayIgnoresShowsAsNone(Key saved)
        {
            skins.FreeTypingKey.Value = saved;

            Assert.That(Text, Is.EqualTo("None"));
        }

        [Test]
        public void AnotherRowHasNoKeyBindingText()
        {
            Assert.That(OnPage ? page.KeyBindingText(Texts.Settings.CapsLockWarning()) : sidebar.KeyBindingText(Texts.Settings.CapsLockWarning()), Is.Null);
        }

        // ---------------------------------------------------------------- binding

        [Test]
        public void EnterOnTheFocusedRowStartsWaitingAndTheButtonAsksForAKey()
        {
            FocusTheRow();

            Press(Key.Enter);

            Assert.That(IsCapturing, Is.True);
            Assert.That(Text, Is.EqualTo(Texts.Settings.KeyWaiting()));
            Assert.That(Note, Is.Null);
        }

        [Test]
        public void TheNextKeyIsBoundAndTheButtonShowsItsName()
        {
            BeginCapture();

            Offer(Key.F2);

            Assert.That(skins.FreeTypingKey.Value, Is.EqualTo(Key.F2));
            Assert.That(Text, Is.EqualTo("F2"));
            Assert.That(IsCapturing, Is.False);
        }

        [TestCase(Key.Enter, "Enter")]
        [TestCase(Key.Space, "Space")]
        [TestCase(Key.Tab, "Tab")]
        [TestCase(Key.Number3, "3")]
        [TestCase(Key.Minus, "-")]
        [TestCase(Key.ShiftLeft, "Left Shift")]
        [TestCase(Key.Up, "Up")]
        public void AKeyThePlayDoesNotUseCanBeBound(Key key, string name)
        {
            BeginCapture();

            Offer(key);

            Assert.That(skins.FreeTypingKey.Value, Is.EqualTo(key));
            Assert.That(Text, Is.EqualTo(name));
        }

        [Test]
        public void ABoundKeyCanBeReplacedByWaitingAgain()
        {
            skins.FreeTypingKey.Value = Key.F2;
            BeginCapture();
            Assert.That(Text, Is.EqualTo(Texts.Settings.KeyWaiting()), "the button asks for a key whatever it held");

            Offer(Key.F3);

            Assert.That(skins.FreeTypingKey.Value, Is.EqualTo(Key.F3));
        }

        [Test]
        public void EscCancelsTheWaitAndKeepsTheBinding()
        {
            skins.FreeTypingKey.Value = Key.F2;
            BeginCapture();

            Offer(Key.Escape);

            Assert.That(IsCapturing, Is.False);
            Assert.That(skins.FreeTypingKey.Value, Is.EqualTo(Key.F2));
            Assert.That(Text, Is.EqualTo("F2"));
        }

        [TestCase(Key.BackSpace)]
        [TestCase(Key.Delete)]
        public void BackspaceAndDeleteClearTheBindingToNone(Key key)
        {
            skins.FreeTypingKey.Value = Key.F2;
            BeginCapture();

            Offer(key);

            Assert.That(skins.FreeTypingKey.Value, Is.Null);
            Assert.That(Text, Is.EqualTo("None"));
            Assert.That(IsCapturing, Is.False);
        }

        [Test]
        public void ARightClickOnTheButtonClearsTheBindingWhetherOrNotItWaits()
        {
            skins.FreeTypingKey.Value = Key.F2;
            Assert.That(OnPage ? page.ClearKeyBinding(Row) : sidebar.ClearKeyBinding(Row), Is.True);
            Assert.That(skins.FreeTypingKey.Value, Is.Null);
            Assert.That(Text, Is.EqualTo("None"));

            skins.FreeTypingKey.Value = Key.F2;
            BeginCapture();
            if (OnPage) page.ClearKeyBinding(Row);
            else sidebar.ClearKeyBinding(Row);

            Assert.That(skins.FreeTypingKey.Value, Is.Null);
            Assert.That(IsCapturing, Is.False);
        }

        [Test]
        public void ARightClickOnAnotherRowDoesNothing()
        {
            Assert.That(OnPage ? page.ClearKeyBinding(Texts.Settings.CapsLockWarning()) : sidebar.ClearKeyBinding(Texts.Settings.CapsLockWarning()), Is.False);
        }

        [Test]
        public void AKeyIsIgnoredWhileNoRowWaits()
        {
            Offer(Key.F2);

            Assert.That(skins.FreeTypingKey.Value, Is.Null);
        }

        [Test]
        public void ReopeningTheScreenEndsAWaitNobodyFinished()
        {
            BeginCapture();

            if (OnPage) page.Open();
            else sidebar.Open();

            Assert.That(IsCapturing, Is.False);
            Assert.That(Text, Is.EqualTo("None"));
        }

        [Test]
        public void CancelKeyCaptureStopsTheWaitAndKeepsTheBinding()
        {
            skins.FreeTypingKey.Value = Key.F2;
            BeginCapture();

            if (OnPage) page.CancelKeyCapture();
            else sidebar.CancelKeyCapture();

            Assert.That(IsCapturing, Is.False);
            Assert.That(skins.FreeTypingKey.Value, Is.EqualTo(Key.F2));
        }

        // ---------------------------------------------------------------- refused keys

        private static readonly Key[] RefusedKeys =
        {
            Key.Q, Key.W, Key.E, Key.R, Key.T, Key.Y, Key.U, Key.I, Key.O, Key.P,
            Key.A, Key.S, Key.D, Key.F, Key.G, Key.H, Key.J, Key.K, Key.L, Key.Semicolon,
            Key.Z, Key.X, Key.C, Key.V, Key.B, Key.N, Key.M, Key.Comma, Key.Period, Key.Slash,
            Key.Tilde, Key.AltLeft, Key.AltRight, Key.F11, Key.F12
        };

        [TestCaseSource(nameof(RefusedKeys))]
        public void AKeyThePlayUsesIsRefusedWithANoteAndTheRowKeepsWaiting(Key key)
        {
            skins.FreeTypingKey.Value = Key.F2;
            BeginCapture();

            Offer(key);

            Assert.That(IsCapturing, Is.True);
            Assert.That(Note, Is.EqualTo("Used during play"));
            Assert.That(Text, Is.EqualTo(Texts.Settings.KeyWaiting()));
            Assert.That(skins.FreeTypingKey.Value, Is.EqualTo(Key.F2));
        }

        [Test]
        public void AfterARefusalTheNextGoodKeyIsBoundAndTheNoteGoes()
        {
            BeginCapture();
            Offer(Key.A);
            Assert.That(Note, Is.EqualTo("Used during play"));

            Offer(Key.F5);

            Assert.That(skins.FreeTypingKey.Value, Is.EqualTo(Key.F5));
            Assert.That(Note, Is.Null);
        }

        [Test]
        public void AfterARefusalEscCancelsAndTheNoteGoes()
        {
            BeginCapture();
            Offer(Key.Tilde);

            Offer(Key.Escape);

            Assert.That(IsCapturing, Is.False);
            Assert.That(Note, Is.Null);
        }

        [Test]
        public void ANewWaitStartsWithoutTheOldNote()
        {
            BeginCapture();
            Offer(Key.A);
            Offer(Key.Escape);

            BeginCapture();

            Assert.That(Note, Is.Null);
        }

        // ---------------------------------------------------------------- saving

        [Test]
        public void TheKeyIsSavedByNameAndRestoredNextTime()
        {
            using (var store = new SettingsStore(dir, _ => { }))
            {
                store.Bind("gameplay.freeTypingKey", skins.FreeTypingKey);
                skins.FreeTypingKey.Value = Key.F2;
                store.Flush();
            }
            Assert.That((string?)JObject.Parse(File.ReadAllText(Path.Combine(dir, SettingsStore.FileName)))["gameplay.freeTypingKey"], Is.EqualTo("F2"));

            var next = new SkinManager(Path.Combine(dir, "Skins2"));
            using var restored = new SettingsStore(dir, _ => { });
            restored.Bind("gameplay.freeTypingKey", next.FreeTypingKey);

            Assert.That(next.FreeTypingKey.Value, Is.EqualTo(Key.F2));
        }

        [Test]
        public void ClearingTheKeyIsSavedAsNone()
        {
            using (var store = new SettingsStore(dir, _ => { }))
            {
                store.Bind("gameplay.freeTypingKey", skins.FreeTypingKey);
                skins.FreeTypingKey.Value = Key.F2;
                skins.FreeTypingKey.Value = null;
                store.Flush();
            }

            var next = new SkinManager(Path.Combine(dir, "Skins2"));
            using var restored = new SettingsStore(dir, _ => { });
            restored.Bind("gameplay.freeTypingKey", next.FreeTypingKey);

            Assert.That(next.FreeTypingKey.Value, Is.Null);
        }

        [Test]
        public void ASavedKeyNameNobodyKnowsKeepsTheDefault()
        {
            File.WriteAllText(Path.Combine(dir, SettingsStore.FileName), "{ \"gameplay.freeTypingKey\": \"NotAKey\" }");
            var reports = new System.Collections.Generic.List<string>();
            using var store = new SettingsStore(dir, reports.Add);

            store.Bind("gameplay.freeTypingKey", skins.FreeTypingKey);

            Assert.That(skins.FreeTypingKey.Value, Is.Null);
            Assert.That(reports, Has.Some.Contains("ERR_SETTINGS_VALUE_INVALID"));
        }
    }
}
