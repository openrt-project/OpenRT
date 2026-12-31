using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Configuration;
using OpenRT.Framework.Graphics;
using OpenRT.Skinning;
using OpenRT.UI.Kit;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>The background colour setting: its default, its saved form, and its row in Settings > Appearance.</summary>
    [TestFixture]
    public class BackgroundColourSettingTests
    {
        private static string RowLabel => Texts.Settings.BackdropColour();

        private string dir = "";

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-background-colour-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        [Test]
        public void TheColourStartsBlack()
        {
            var skins = new SkinManager(Path.Combine(dir, "Skins"));

            Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#000000"));
            Assert.That(skins.BackgroundColourValue, Is.EqualTo(Colour4.Black));
        }

        [Test]
        public void TheColourIsSavedUnderItsGameplayKeyAndRestored()
        {
            var skins = new SkinManager(Path.Combine(dir, "Skins"));
            using (var store = new SettingsStore(dir, _ => { }))
            {
                store.Bind("gameplay.backgroundColour", skins.BackgroundColour);
                skins.BackgroundColour.Value = "#1A1A2E";
                store.Flush();
            }

            Assert.That(File.ReadAllText(Path.Combine(dir, SettingsStore.FileName)), Does.Contain("\"gameplay.backgroundColour\": \"#1A1A2E\""));

            var restored = new SkinManager(Path.Combine(dir, "Restored"));
            using var next = new SettingsStore(dir, _ => { });
            next.Bind("gameplay.backgroundColour", restored.BackgroundColour);
            Assert.That(restored.BackgroundColour.Value, Is.EqualTo("#1A1A2E"));
            Assert.That(restored.BackgroundColourValue, Is.EqualTo(Colour4.FromHex("#1A1A2E")));
        }

        [TestCase("not a colour")]
        [TestCase("#12")]
        [TestCase("")]
        public void TextThatIsNoCompleteHexColourDrawsAsBlack(string text)
        {
            var skins = new SkinManager(Path.Combine(dir, "Skins"));
            skins.BackgroundColour.Value = "#336699";
            var original = Console.Out;
            var log = new StringWriter();
            Console.SetOut(log);
            try
            {
                skins.BackgroundColour.Value = text;
            }
            finally
            {
                Console.SetOut(original);
            }

            Assert.That(skins.BackgroundColourValue, Is.EqualTo(Colour4.Black));
            Assert.That(log.ToString(), Does.Contain("[WARN] ERR_SKIN_BACKGROUND_COLOUR_INVALID").And.Contain($"'{text}'"));
        }

        [Test]
        public void TheDrawnColourFollowsEachChangeOfTheSetting()
        {
            var skins = new SkinManager(Path.Combine(dir, "Skins"));

            skins.BackgroundColour.Value = "#336699";
            Assert.That(skins.BackgroundColourValue, Is.EqualTo(Colour4.FromHex("#336699")));
        }

        [Test]
        public void ASavedInvalidColourIsReportedAtStartupAndDrawsBlack()
        {
            File.WriteAllText(Path.Combine(dir, SettingsStore.FileName), "{ \"gameplay.backgroundColour\": \"nope\" }");
            var skins = new SkinManager(Path.Combine(dir, "Skins"));
            var original = Console.Out;
            var log = new StringWriter();
            Console.SetOut(log);
            try
            {
                using var store = new SettingsStore(dir, _ => { });
                store.Bind("gameplay.backgroundColour", skins.BackgroundColour);
            }
            finally
            {
                Console.SetOut(original);
            }

            Assert.That(skins.BackgroundColourValue, Is.EqualTo(Colour4.Black));
            Assert.That(log.ToString(), Does.Contain("ERR_SKIN_BACKGROUND_COLOUR_INVALID"));
        }

        [Test]
        public void TheRowSitsUnderTheDimRowsWithItsWordingAndKeywords()
        {
            using var audio = new AudioManager();
            var skins = new SkinManager(Path.Combine(dir, "Skins"));
            var page = new SettingsScreen(Environment(skins, audio), () => { });

            var appearance = page.Settings.Where(s => s.Section == Texts.Settings.SectionMenuLook()).ToList();
            int dim = appearance.FindIndex(s => s.Label == Texts.Settings.SelectBackgroundDarkening());
            var row = appearance[dim + 1];

            Assert.That(row.Label, Is.EqualTo(RowLabel));
            Assert.That(row.Description, Is.EqualTo(Texts.Settings.BackdropColourDescription()));
            Assert.That(row.Keywords, Is.EqualTo(new[] { "colour", "black", "backdrop", "wallpaper", "solid", "fill" }));
            Assert.That(row.Number, Is.Null);
        }

        private static SettingsEnvironment Environment(SkinManager skins, AudioManager audio)
        {
            var names = new[] { "default" };
            return new SettingsEnvironment(skins, audio, () => names, () => "default", _ => { }, () => true, () => { }, () => { });
        }

        /// <summary>The row on the full page and in the sidebar, which hold the same row type and take the same keys.</summary>
        [TestFixture("page")]
        [TestFixture("sidebar")]
        public class OnEachSurface
        {
            private readonly string surface;
            private string dir = "";
            private SkinManager skins = null!;
            private AudioManager audio = null!;
            private SettingsScreen page = null!;
            private SettingsSidebar sidebar = null!;
            private int left;

            public OnEachSurface(string surface)
            {
                this.surface = surface;
            }

            [SetUp]
            public void SetUp()
            {
                dir = Path.Combine(Path.GetTempPath(), "openrt-background-colour-row-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                skins = new SkinManager(Path.Combine(dir, "Skins"));
                audio = new AudioManager();
                left = 0;
                var environment = Environment(skins, audio);
                page = new SettingsScreen(environment, () => left++);
                sidebar = new SettingsSidebar(environment, () => left++, (_, _) => { });
                FocusTheRow();
            }

            [TearDown]
            public void TearDown()
            {
                audio.Dispose();
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }

            private bool OnPage => surface == "page";

            private bool Press(Key key) => OnPage ? page.HandleKey(key, ModifierKeys.None) : sidebar.HandleKey(key, ModifierKeys.None);

            private void Type(string text)
            {
                foreach (char character in text)
                {
                    if (OnPage) page.HandleText(character);
                    else sidebar.HandleText(character);
                }
            }

            private string? FocusedRow => OnPage ? page.FocusedRow : sidebar.FocusedRow;

            private bool Editing => OnPage ? page.IsEditingColour : sidebar.IsEditingColour;

            private bool PickerOpen => OnPage ? page.HasColourPicker : sidebar.HasColourPicker;

            // Typing the hex in place, as a click on the hex text starts it; Enter opens the picker instead.
            private void StartTyping()
            {
                bool started = OnPage ? page.EditColour(RowLabel) : sidebar.EditColour(RowLabel);
                Assert.That(started, Is.True);
            }

            private string? Draft => OnPage ? page.ColourDraft : sidebar.ColourDraft;

            private string Query => OnPage ? page.Query : sidebar.Query;

            private void FocusTheRow()
            {
                for (int i = 0; i < 10 && FocusedRow != RowLabel; i++) Press(Key.Down);
                Assert.That(FocusedRow, Is.EqualTo(RowLabel));
            }

            [Test]
            public void EnterOpensThePickerWithTheHexTypedInAndSelected()
            {
                Press(Key.Enter);

                Assert.That(PickerOpen, Is.True);
                Assert.That(Editing, Is.False, "the picker's hex field is not the in-place field");

                // The hex text is selected, so the first digits replace the whole colour.
                Type("1A1A2E");
                Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#1A1A2E"));
            }

            [Test]
            public void TypedDigitsShowAsYouTypeAndEnterKeepsTheColour()
            {
                StartTyping();
                Type("1A1A2E");

                Assert.That(Draft, Is.EqualTo("#1A1A2E"));
                Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#1A1A2E"), "a complete colour follows the typing");

                Press(Key.Enter);
                Assert.That(Editing, Is.False);
                Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#1A1A2E"));
            }

            [Test]
            public void EscapePutsTheOldColourBackAndStaysOnTheScreen()
            {
                skins.BackgroundColour.Value = "#336699";
                StartTyping();
                Type("#FF0000");
                Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#FF0000"));

                Assert.That(Press(Key.Escape), Is.True);

                Assert.That(Editing, Is.False);
                Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#336699"));
                Assert.That(left, Is.EqualTo(0), "Esc reverted the field instead of leaving");
            }

            [Test]
            public void TheShorthandIsNotPreviewedOnTheWayToSixDigits()
            {
                StartTyping();
                Type("#2B1");

                Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#000000"), "#2B1 would read as #22BB11");

                Type("B3F");
                Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#2B1B3F"));
            }

            [Test]
            public void EnterStillCommitsAShorthand()
            {
                StartTyping();
                Type("#abc");
                Press(Key.Enter);

                Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#AABBCC"));
            }

            [Test]
            public void AnIncompleteColourGoesBackToTheOldOneWhenCommitted()
            {
                skins.BackgroundColour.Value = "#336699";
                StartTyping();
                Type("#12");

                Press(Key.Enter);

                Assert.That(Editing, Is.False);
                Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#336699"));
            }

            [Test]
            public void CharactersThatAreNoHexDigitAreIgnoredWhileTyping()
            {
                StartTyping();
                Type("#zz1 g2");

                Assert.That(Draft, Is.EqualTo("#12"));
            }

            [Test]
            public void MoreThanSixDigitsAreIgnored()
            {
                StartTyping();
                Type("ABCDEF12345");

                Assert.That(Draft, Is.EqualTo("#ABCDEF"));
            }

            [Test]
            public void BackspaceDeletesAndTheFirstOneClearsTheSelectedText()
            {
                StartTyping();
                Type("ABC");

                Press(Key.BackSpace);
                Assert.That(Draft, Is.EqualTo("#AB"));

                Press(Key.Escape);
                StartTyping();
                Press(Key.BackSpace);
                Assert.That(Draft, Is.EqualTo(""));
            }

            [Test]
            public void MovingToAnotherRowKeepsTheCompleteColour()
            {
                StartTyping();
                Type("102030");

                Press(Key.Up);

                Assert.That(Editing, Is.False);
                Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#102030"));
                Assert.That(FocusedRow, Is.EqualTo(Texts.Settings.SelectBackgroundDarkening()));
            }

            [Test]
            public void SpaceOpensThePickerToo()
            {
                Press(Key.Space);

                Assert.That(PickerOpen, Is.True);
            }

            [Test]
            public void ATypedCharacterWithoutEditingGoesToTheSearchNotTheColour()
            {
                Type("a");

                Assert.That(Editing, Is.False);
                Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#000000"));
                Assert.That(Query, Is.EqualTo("a"));
            }

            [Test]
            public void LeftAndRightDoNothingToTheColour()
            {
                Press(Key.Right);
                Press(Key.Left);

                Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#000000"));
                Assert.That(Editing, Is.False);
            }

            [Test]
            public void TheEditingHelperFocusesTheRowAndStartsTyping()
            {
                bool started = OnPage ? page.EditColour(RowLabel) : sidebar.EditColour(RowLabel);

                Assert.That(started, Is.True);
                Assert.That(Editing, Is.True);
                Assert.That(OnPage ? page.EditColour(Texts.Settings.PlayBackgroundDarkening()) : sidebar.EditColour(Texts.Settings.PlayBackgroundDarkening()), Is.False, "a slider row has no colour field");
            }
        }
    }

    /// <summary>The text of a hex colour field while it is typed in.</summary>
    [TestFixture]
    public class HexFieldEditTests
    {
        [Test]
        public void ItStartsWithTheColourSelected()
        {
            var edit = new HexFieldEdit("#336699");

            Assert.That(edit.Draft, Is.EqualTo("#336699"));
            Assert.That(edit.Original, Is.EqualTo("#336699"));
            Assert.That(edit.Selected, Is.True);
        }

        [Test]
        public void TheFirstDigitReplacesTheSelectionAndBringsTheHash()
        {
            var edit = new HexFieldEdit("#336699");
            edit.Type('a');

            Assert.That(edit.Draft, Is.EqualTo("#a"));
            Assert.That(edit.Selected, Is.False);
        }

        [Test]
        public void AHashIsOnlyEverTheFirstCharacter()
        {
            var edit = new HexFieldEdit("#336699");
            edit.Type('#');
            edit.Type('1');
            edit.Type('#');

            Assert.That(edit.Draft, Is.EqualTo("#1"));
        }

        [Test]
        public void TheDraftStopsAtSevenCharacters()
        {
            var edit = new HexFieldEdit("#336699");
            foreach (char digit in "0123456789ABCDEF") edit.Type(digit);

            Assert.That(edit.Draft, Is.EqualTo("#012345"));
        }

        [TestCase('g')]
        [TestCase(' ')]
        [TestCase('-')]
        public void ACharacterThatIsNoHexDigitChangesNothing(char character)
        {
            var edit = new HexFieldEdit("#336699");
            edit.Type(character);

            Assert.That(edit.Draft, Is.EqualTo("#336699"));
            Assert.That(edit.Selected, Is.True);
        }

        [Test]
        public void BackspaceClearsAllWhenSelectedOrWhenWholeAndOtherwiseDeletesOne()
        {
            var edit = new HexFieldEdit("#336699");
            edit.Backspace(whole: false);
            Assert.That(edit.Draft, Is.EqualTo(""));

            edit.Type('1');
            edit.Type('2');
            edit.Type('3');
            edit.Backspace(whole: false);
            Assert.That(edit.Draft, Is.EqualTo("#12"));

            edit.Backspace(whole: true);
            Assert.That(edit.Draft, Is.EqualTo(""));
        }
    }
}
