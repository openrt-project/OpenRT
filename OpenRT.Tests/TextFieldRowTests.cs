using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Graphics;
using OpenRT.Skinning;
using OpenRT.UI.Kit;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// Player name and storyboard visual settings: defaults, normalization, <see cref="TextFieldEdit"/> draft behavior,
    /// and interactive editing across <see cref="SettingsScreen"/> and <see cref="SettingsSidebar"/>.
    /// </summary>
    [TestFixture]
    public class TextFieldRowTests
    {
        private string dir = "";

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-text-field-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        [Test]
        public void SkinManagerDefaultsPlayerNameBlankAndStoryboardVisualsEnabled()
        {
            var skins = new SkinManager(Path.Combine(dir, "Skins"));

            Assert.That(skins.PlayerName.Value, Is.EqualTo(""));
            if (!string.IsNullOrEmpty(Environment.UserName))
                Assert.That(skins.PlayerName.Value, Is.Not.EqualTo(Environment.UserName));
            Assert.That(skins.StoryboardVisuals.Value, Is.True);
            Assert.That(SkinManager.MaxPlayerNameLength, Is.EqualTo(32));
        }

        [TestCase(null, "")]
        [TestCase("", "")]
        [TestCase("   \t\r\n  ", "")]
        [TestCase("\0\n\r\t\u007F", "")]
        [TestCase("  Mira Lin  ", "Mira Lin")]
        [TestCase("\0Mira\n \rLin\t\u007F", "Mira Lin")]
        [TestCase("  Renée 太郎  ", "Renée 太郎")]
        [TestCase("1234567890123456789012345678901234567890", "12345678901234567890123456789012")]
        public void NormalizePlayerNameSanitizesTrimsPreservesUnicodeAndClamps(string? raw, string expected)
        {
            Assert.That(SkinManager.NormalizePlayerName(raw), Is.EqualTo(expected));
        }

        [Test]
        public void NormalizePlayerNameAvoidsSplittingSurrogatePairAndTrimsTrailingSpaceAfterClamp()
        {
            string withSurrogateAtLimit = new string('a', 31) + "\U0001F3B5";
            Assert.That(SkinManager.NormalizePlayerName(withSurrogateAtLimit), Is.EqualTo(new string('a', 31)));

            string withSpaceAtLimit = new string('a', 31) + " b";
            Assert.That(SkinManager.NormalizePlayerName(withSpaceAtLimit), Is.EqualTo(new string('a', 31)));
        }

        [Test]
        public void PlayerNameBindableNormalizesAssignedValues()
        {
            var skins = new SkinManager(Path.Combine(dir, "Skins"));

            skins.PlayerName.Value = "  \tMira\n Lin\u007F  ";

            Assert.That(skins.PlayerName.Value, Is.EqualTo("Mira Lin"));
        }

        [Test]
        public void NormalizePlayerNameSatisfiesIdempotencyAndBoundsAcrossBoundedSamples()
        {
            const string alphabet = "abCD 09é太\0\n\r\t\u007F";
            var rng = new Random(1337);
            var timer = Stopwatch.StartNew();

            for (int run = 0; run < 1000; run++)
            {
                Assert.That(timer.Elapsed, Is.LessThan(HangGuard.Limit), HangGuard.Message("the property to finish"));
                int length = rng.Next(0, 48);
                var chars = new char[length];
                for (int i = 0; i < length; i++) chars[i] = alphabet[rng.Next(alphabet.Length)];
                string raw = new string(chars);

                string normalized = SkinManager.NormalizePlayerName(raw);

                Assert.That(normalized.Length, Is.LessThanOrEqualTo(SkinManager.MaxPlayerNameLength), $"run {run}");
                Assert.That(normalized, Is.EqualTo(normalized.Trim()), $"run {run}");
                Assert.That(normalized.Any(char.IsControl), Is.False, $"run {run}");
                Assert.That(SkinManager.NormalizePlayerName(normalized), Is.EqualTo(normalized), $"idempotent at run {run}");
            }
        }

        // ---------------------------------------------------------------- TextFieldEdit

        [Test]
        public void TextFieldEditMarksExistingTextSelectedAndBlankTextUnselected()
        {
            var existing = new TextFieldEdit("Mira Lin");
            Assert.That(existing.Original, Is.EqualTo("Mira Lin"));
            Assert.That(existing.Draft, Is.EqualTo("Mira Lin"));
            Assert.That(existing.Selected, Is.True);
            Assert.That(existing.MaxLength, Is.EqualTo(SkinManager.MaxPlayerNameLength));

            var blank = new TextFieldEdit("");
            Assert.That(blank.Original, Is.EqualTo(""));
            Assert.That(blank.Draft, Is.EqualTo(""));
            Assert.That(blank.Selected, Is.False);

            var fromNull = new TextFieldEdit(null);
            Assert.That(fromNull.Original, Is.EqualTo(""));
            Assert.That(fromNull.Draft, Is.EqualTo(""));
            Assert.That(fromNull.Selected, Is.False);
        }

        [TestCase(0)]
        [TestCase(-4)]
        public void TextFieldEditRejectsNonPositiveMaxLength(int maxLength)
        {
            var ex = Assert.Throws<ArgumentOutOfRangeException>(() => _ = new TextFieldEdit("Mira", maxLength));
            Assert.That(ex!.Message, Does.Contain("ERR_TEXT_FIELD_MAX_LENGTH"));
        }

        [Test]
        public void FirstTypedCharacterReplacesSelectedDraftAndSubsequentCharactersAppend()
        {
            var edit = new TextFieldEdit("Old Name");

            edit.Insert('S');
            Assert.That(edit.Draft, Is.EqualTo("S"));
            Assert.That(edit.Selected, Is.False);

            foreach (char ch in "ora Park") edit.Insert(ch);
            Assert.That(edit.Draft, Is.EqualTo("Sora Park"));
            Assert.That(edit.Original, Is.EqualTo("Old Name"));
        }

        [Test]
        public void BackspaceClearsSelectedDraftDeletesOneWhenUnselectedAndWholeClearsAll()
        {
            var edit = new TextFieldEdit("Old Name");

            edit.Backspace();
            Assert.That(edit.Draft, Is.EqualTo(""));
            Assert.That(edit.Selected, Is.False);

            edit.Backspace();
            Assert.That(edit.Draft, Is.EqualTo(""));

            foreach (char ch in "Kaito") edit.Insert(ch);
            edit.Backspace();
            Assert.That(edit.Draft, Is.EqualTo("Kait"));

            edit.Backspace(whole: true);
            Assert.That(edit.Draft, Is.EqualTo(""));
        }

        [TestCase('\0')]
        [TestCase('\n')]
        [TestCase('\r')]
        [TestCase('\t')]
        [TestCase('\u007F')]
        public void TextFieldEditRejectsControlCharactersWithoutClearingSelection(char control)
        {
            var edit = new TextFieldEdit("Mira");

            edit.Insert(control);

            Assert.That(edit.Draft, Is.EqualTo("Mira"));
            Assert.That(edit.Selected, Is.True);
        }

        [Test]
        public void TextFieldEditIgnoresCharactersBeyondMaxLength()
        {
            var edit = new TextFieldEdit("", maxLength: 5);
            foreach (char ch in "Mira Lin") edit.Insert(ch);
            Assert.That(edit.Draft, Is.EqualTo("Mira "));

            var defaultMax = new TextFieldEdit("");
            for (int i = 0; i < 40; i++) defaultMax.Insert((char)('a' + (i % 26)));
            Assert.That(defaultMax.Draft.Length, Is.EqualTo(SkinManager.MaxPlayerNameLength));
        }

        [Test]
        public void TextFieldEditCommitReturnsNormalizedValueAndClearsSelection()
        {
            var edit = new TextFieldEdit("  Renée 太郎  ");

            string committed = edit.Commit();

            Assert.That(committed, Is.EqualTo("Renée 太郎"));
            Assert.That(edit.Draft, Is.EqualTo("Renée 太郎"));
            Assert.That(edit.Selected, Is.False);

            var whitespaceOnly = new TextFieldEdit("   ");
            Assert.That(whitespaceOnly.Commit(), Is.EqualTo(""));
            Assert.That(whitespaceOnly.Draft, Is.EqualTo(""));
        }

        [Test]
        public void TextFieldEditHoldsLengthAndControlInvariantsAcrossBoundedEdits()
        {
            const string alphabet = "abCD 09é太\0\n\r\t\u007F";
            var rng = new Random(2026);
            var timer = Stopwatch.StartNew();

            for (int run = 0; run < 1000; run++)
            {
                Assert.That(timer.Elapsed, Is.LessThan(HangGuard.Limit), HangGuard.Message("the property to finish"));
                int maxLength = rng.Next(1, 40);
                var edit = new TextFieldEdit("Mira", maxLength);

                int steps = rng.Next(1, 25);
                for (int step = 0; step < steps; step++)
                {
                    int op = rng.Next(10);
                    if (op < 7) edit.Insert(alphabet[rng.Next(alphabet.Length)]);
                    else if (op < 9) edit.Backspace(whole: op == 8);
                    else edit.Commit();

                    Assert.That(edit.Draft.Length, Is.LessThanOrEqualTo(maxLength), $"run {run} step {step}");
                    Assert.That(edit.Draft.Any(char.IsControl), Is.False, $"run {run} step {step}");
                }

                string committed = edit.Commit();
                Assert.That(committed.Length, Is.LessThanOrEqualTo(maxLength));
                Assert.That(committed, Is.EqualTo(edit.Draft));
                Assert.That(edit.Selected, Is.False);
                Assert.That(edit.Commit(), Is.EqualTo(committed), "commit is idempotent");
            }
        }

        [Test]
        public void TextFieldEditPreservesSurrogatePairsOnClampAndBackspace()
        {
            const string pair = "\U0001F3B5";
            var clamped = new TextFieldEdit("ab" + pair, maxLength: 3);
            Assert.That(clamped.Draft, Is.EqualTo("ab"));

            var edit = new TextFieldEdit("a" + pair, maxLength: 10);
            edit.Commit();
            edit.Backspace();
            Assert.That(edit.Draft, Is.EqualTo("a"));
        }

        [Test]
        public void PlayerNameBindToNormalizesWithoutReentrancy()
        {
            var skins = new SkinManager(Path.Combine(dir, "Skins"));
            var mirror = new OpenRT.Framework.Bindables.Bindable<string>("");
            mirror.BindTo(skins.PlayerName);

            var observed = new List<string>();
            skins.PlayerName.ValueChanged += e => observed.Add(e.NewValue);
            skins.PlayerName.Value = "  \tMira\nLin  ";

            Assert.That(skins.PlayerName.Value, Is.EqualTo("MiraLin"));
            Assert.That(mirror.Value, Is.EqualTo("MiraLin"));
            Assert.That(observed, Is.EqualTo(new[] { "MiraLin" }));
        }

        private static SettingsEnvironment EnvironmentOf(SkinManager skins, AudioManager audio)
        {
            var names = new[] { "default" };
            return new SettingsEnvironment(skins, audio, () => names, () => "default", _ => { }, () => true, () => { }, () => { });
        }

        /// <summary>
        /// Storyboard visuals and Player name on both <see cref="SettingsScreen"/> and <see cref="SettingsSidebar"/>,
        /// which share the same catalog and text-field editing mechanics.
        /// </summary>
        [TestFixture("page")]
        [TestFixture("sidebar")]
        public class OnEachSurface
        {
            private const string StoryboardRow = "Storyboard visuals";
            private const string PlayerNameRow = "Player name";

            private static readonly Assembly GameAssembly = typeof(SettingsScreen).Assembly;
            private static readonly RectangleF ListRect = new(80f, 160f, 560f, 700f);
            private static readonly RectangleF FieldRect = new(340f, 320f, 260f, 38f);
            private static readonly Vector2 InsideField = new(420f, 338f);
            private static readonly Vector2 OutsideField = new(12f, 12f);

            private readonly string surface;
            private string dir = "";
            private SkinManager skins = null!;
            private AudioManager audio = null!;
            private SettingsScreen page = null!;
            private SettingsSidebar sidebar = null!;
            private int closed;

            public OnEachSurface(string surface)
            {
                this.surface = surface;
            }

            [SetUp]
            public void SetUp()
            {
                dir = Path.Combine(Path.GetTempPath(), "openrt-text-field-surface-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                skins = new SkinManager(Path.Combine(dir, "Skins"));
                audio = new AudioManager();
                closed = 0;
                var env = EnvironmentOf(skins, audio);
                page = new SettingsScreen(env, () => closed++);
                sidebar = new SettingsSidebar(env, () => closed++, (_, _, _) => { });
            }

            [TearDown]
            public void TearDown()
            {
                audio.Dispose();
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }

            private bool OnPage => surface == "page";
            private bool IsEditingText => OnPage ? page.IsEditingText : sidebar.IsEditingText;
            private bool IsEditingNumber => OnPage ? page.IsEditingNumber : sidebar.IsEditingNumber;
            private string? TextDraft => OnPage ? page.TextDraft : sidebar.TextDraft;
            private string? FocusedRow => OnPage ? page.FocusedRow : sidebar.FocusedRow;
            private string Query => OnPage ? page.Query : sidebar.Query;
            private IReadOnlyList<SettingInfo> Settings => OnPage ? page.Settings : sidebar.Settings;

            private bool Press(Key key, ModifierKeys modifiers = ModifierKeys.None) =>
                OnPage ? page.HandleKey(key, modifiers) : sidebar.HandleKey(key, modifiers);

            private void Type(string text)
            {
                foreach (char ch in text)
                {
                    if (OnPage) page.HandleText(ch);
                    else sidebar.HandleText(ch);
                }
            }

            private void Strike(Key key, char character, ModifierKeys modifiers = ModifierKeys.None)
            {
                Press(key, modifiers);
                if (OnPage) page.HandleText(character);
                else sidebar.HandleText(character);
            }

            private void SelectSection(string name)
            {
                if (OnPage) page.SelectSection(name);
                else sidebar.SelectSection(name);
            }

            private void SetQuery(string query)
            {
                if (OnPage) page.SetQuery(query);
                else sidebar.SetQuery(query);
            }

            private void PointerDown(Vector2 point, double timeMs = 0.0)
            {
                if (OnPage) page.PointerDown(point, timeMs);
                else sidebar.PointerDown(point, timeMs);
            }

            private void PointerUp(Vector2 point, double timeMs = 10.0)
            {
                if (OnPage) page.PointerUp(point, timeMs);
                else sidebar.PointerUp(point, timeMs);
            }

            private void Click(Vector2 point, double downMs = 0.0)
            {
                PointerDown(point, downMs);
                PointerUp(point, downMs + 10.0);
            }

            private void FocusGameplayRow(string label)
            {
                SelectSection(Texts.Settings.SectionDuringPlay());
                for (int i = 0; i < 40 && FocusedRow != label; i++) Press(Key.Down);
                Assert.That(FocusedRow, Is.EqualTo(label));
            }

            // A frame cannot be drawn without a GPU, so hit regions are installed into the private drawn frame as GameInputRoutingTests does.
            private void SetDrawnRowHit(string rowLabel, string hitPart, RectangleF rect)
            {
                object target = OnPage ? page : sidebar;
                var row = target.GetType().GetMethod("FindRow", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(target, new object[] { rowLabel })!;
                var kitHit = GameAssembly.GetType("OpenRT.UI.Kit.KitControls+RowHit", true)!;
                var kitPart = GameAssembly.GetType("OpenRT.UI.Kit.KitControls+HitPart", true)!;
                var hit = Activator.CreateInstance(kitHit, Enum.Parse(kitPart, hitPart), 0, 0, rect, default(RectangleF))!;
                var hits = Array.CreateInstance(kitHit, 1);
                hits.SetValue(hit, 0);
                var rowType = GameAssembly.GetType("OpenRT.UI.Screens.SettingRow", true)!;
                var rows = Array.CreateInstance(rowType, 1);
                rows.SetValue(row, 0);
                var field = target.GetType().GetField("drawn", BindingFlags.NonPublic | BindingFlags.Instance)!;
                object frame = OnPage
                    ? Activator.CreateInstance(field.FieldType, hits, rows, Array.Empty<RectangleF>(), default(RectangleF), default(RectangleF), ListRect)!
                    : Activator.CreateInstance(field.FieldType, hits, rows, new RectangleF(24f, 24f, 680f, 1000f), default(RectangleF), default(RectangleF), ListRect)!;
                field.SetValue(target, frame);
            }

            [Test]
            public void StoryboardVisualsAndPlayerNameAppearAtTheBottomOfGameplay()
            {
                var gameplay = Settings.Where(s => s.Section == Texts.Settings.SectionDuringPlay()).ToList();
                int freeTyping = gameplay.FindIndex(s => s.Label == Texts.Settings.FreeTypingKey());

                Assert.That(freeTyping, Is.GreaterThanOrEqualTo(0));
                Assert.That(gameplay.Count, Is.EqualTo(freeTyping + 4));
                Assert.That(gameplay[freeTyping + 1].Label, Is.EqualTo(StoryboardRow));
                Assert.That(gameplay[freeTyping + 2].Label, Is.EqualTo(PlayerNameRow));
                Assert.That(gameplay[freeTyping + 3].Label, Is.EqualTo(Texts.Settings.ComparisonLevelScores()));
                Assert.That(gameplay[freeTyping + 1].Keywords, Does.Contain("storyboard"));
                Assert.That(gameplay[freeTyping + 2].Keywords, Does.Contain("player").And.Contain("replay"));
            }

            [TestCase("storyboard", StoryboardRow)]
            [TestCase("player", PlayerNameRow)]
            [TestCase("replay", PlayerNameRow)]
            public void SearchKeywordsDiscoverStoryboardVisualsAndPlayerName(string query, string expectedRow)
            {
                SetQuery(query);

                Assert.That(FocusedRow, Is.EqualTo(expectedRow));
            }

            [Test]
            public void StoryboardVisualsTogglesViaKeyboardAndClick()
            {
                Assert.That(skins.StoryboardVisuals.Value, Is.True);
                FocusGameplayRow(StoryboardRow);

                Press(Key.Enter);
                Assert.That(skins.StoryboardVisuals.Value, Is.False);

                Press(Key.Space);
                Type(" ");
                Assert.That(skins.StoryboardVisuals.Value, Is.True);
                Assert.That(Query, Is.Empty);

                SetDrawnRowHit(StoryboardRow, "Toggle", FieldRect);
                Click(InsideField);
                Assert.That(skins.StoryboardVisuals.Value, Is.False);
            }

            [Test]
            public void ClickingPlayerNameFieldOpensEditingAndClickingOutsideCommits()
            {
                skins.PlayerName.Value = "Old Name";
                SelectSection(Texts.Settings.SectionDuringPlay());
                SetDrawnRowHit(PlayerNameRow, "TextField", FieldRect);

                Click(InsideField, downMs: 0.0);

                Assert.That(IsEditingText, Is.True);
                Assert.That(IsEditingNumber, Is.True);
                Assert.That(FocusedRow, Is.EqualTo(PlayerNameRow));
                Assert.That(TextDraft, Is.EqualTo("Old Name"));

                Type("  Sora Park  ");
                Click(InsideField, downMs: 20.0);
                Assert.That(IsEditingText, Is.True, "clicking inside the active text field keeps editing open");
                Assert.That(TextDraft, Is.EqualTo("  Sora Park  "));

                PointerDown(OutsideField, timeMs: 40.0);

                Assert.That(IsEditingText, Is.False);
                Assert.That(skins.PlayerName.Value, Is.EqualTo("Sora Park"));
            }

            [Test]
            public void EnterActivatesPlayerNameTypesCharactersAndCommitsNormalizedValue()
            {
                skins.PlayerName.Value = "Old Name";
                FocusGameplayRow(PlayerNameRow);

                Press(Key.Enter);
                Assert.That(IsEditingText, Is.True);
                Assert.That(TextDraft, Is.EqualTo("Old Name"));

                Strike(Key.M, 'M', ModifierKeys.Shift);
                Type("ira Lin");
                Assert.That(TextDraft, Is.EqualTo("Mira Lin"));
                Assert.That(skins.PlayerName.Value, Is.EqualTo("Old Name"), "setting waits until commit");

                Press(Key.Enter);
                Assert.That(IsEditingText, Is.False);
                Assert.That(TextDraft, Is.Null);
                Assert.That(skins.PlayerName.Value, Is.EqualTo("Mira Lin"));
            }

            [TestCase("")]
            [TestCase("Old Name")]
            public void SpaceActivatesPlayerNameSwallowingActivationSpaceWhilePreservingInternalSpaces(string initial)
            {
                skins.PlayerName.Value = initial;
                FocusGameplayRow(PlayerNameRow);

                // The window delivers Key.Space and then the ' ' character for the activating press.
                Press(Key.Space);
                Type(" ");

                Assert.That(IsEditingText, Is.True);
                Assert.That(TextDraft, Is.EqualTo(initial));
                Assert.That(Query, Is.Empty);

                Strike(Key.M, 'M', ModifierKeys.Shift);
                Strike(Key.I, 'i');
                Strike(Key.R, 'r');
                Strike(Key.A, 'a');
                Strike(Key.Space, ' ');
                Strike(Key.L, 'L', ModifierKeys.Shift);
                Strike(Key.I, 'i');
                Strike(Key.N, 'n');

                Assert.That(TextDraft, Is.EqualTo("Mira Lin"));
                Assert.That(Query, Is.Empty);

                Press(Key.Enter);
                Assert.That(IsEditingText, Is.False);
                Assert.That(skins.PlayerName.Value, Is.EqualTo("Mira Lin"));
            }

            [Test]
            public void BackspaceAndControlBackspaceEditTheActivePlayerNameDraft()
            {
                skins.PlayerName.Value = "Old Name";
                FocusGameplayRow(PlayerNameRow);
                Press(Key.Enter);

                Press(Key.BackSpace);
                Assert.That(TextDraft, Is.EqualTo(""));

                Type("Kaito");
                Press(Key.BackSpace);
                Assert.That(TextDraft, Is.EqualTo("Kait"));

                Press(Key.BackSpace, ModifierKeys.Control);
                Assert.That(TextDraft, Is.EqualTo(""));

                Press(Key.Enter);
                Assert.That(skins.PlayerName.Value, Is.EqualTo(""));
            }

            [Test]
            public void EscapeRevertsPlayerNameWithoutClosingAndNextEscapeClosesSurface()
            {
                skins.PlayerName.Value = "Mira Lin";
                FocusGameplayRow(PlayerNameRow);
                Press(Key.Enter);
                Type("Unsaved Draft");

                Assert.That(Press(Key.Escape), Is.True);
                Assert.That(IsEditingText, Is.False);
                Assert.That(skins.PlayerName.Value, Is.EqualTo("Mira Lin"));
                Assert.That(closed, Is.Zero);

                Press(Key.Escape);
                Assert.That(closed, Is.EqualTo(1));
            }

            [Test]
            public void EditTextHelperOpensOnlyTextFieldRows()
            {
                bool openedText = OnPage ? page.EditText(PlayerNameRow) : sidebar.EditText(PlayerNameRow);
                Assert.That(openedText, Is.True);
                Assert.That(IsEditingText, Is.True);
                Assert.That(FocusedRow, Is.EqualTo(PlayerNameRow));

                bool openedToggle = OnPage ? page.EditText(StoryboardRow) : sidebar.EditText(StoryboardRow);
                Assert.That(openedToggle, Is.False);
            }

            [Test]
            public void TypingShortcutAndSearchKeysEditsDraftWithoutSearchingNavigatingOrClosing()
            {
                FocusGameplayRow(PlayerNameRow);
                Press(Key.Enter);

                Strike(Key.Q, 'q');
                Strike(Key.Slash, '/');
                Strike(Key.A, 'a');
                Strike(Key.Number7, '7');

                Assert.That(IsEditingText, Is.True);
                Assert.That(TextDraft, Is.EqualTo("q/a7"));
                Assert.That(Query, Is.Empty);
                Assert.That(FocusedRow, Is.EqualTo(PlayerNameRow));
                Assert.That(closed, Is.Zero);

                foreach (Key navKey in new[] { Key.Up, Key.Down, Key.Left, Key.Right, Key.Home, Key.End, Key.Delete, Key.ShiftLeft, Key.ControlLeft })
                    Assert.That(Press(navKey), Is.True, navKey.ToString());

                Assert.That(IsEditingText, Is.True);
                Assert.That(TextDraft, Is.EqualTo("q/a7"));
                Assert.That(FocusedRow, Is.EqualTo(PlayerNameRow));
                Assert.That(closed, Is.Zero);
            }

            [Test]
            public void TabAndControlTabCommitPlayerNameWithoutClosingAndRejectTabCharacter()
            {
                FocusGameplayRow(PlayerNameRow);
                Press(Key.Enter);
                Type("Mira");

                Press(Key.Tab);
                Type("\t");

                Assert.That(IsEditingText, Is.False);
                Assert.That(skins.PlayerName.Value, Is.EqualTo("Mira"));
                Assert.That(closed, Is.Zero);
                if (OnPage) Assert.That(page.FocusedControl, Is.EqualTo(SettingsFocus.Back));
                else Assert.That(sidebar.FocusedControl, Is.EqualTo(SidebarFocus.OpenPage));

                FocusGameplayRow(PlayerNameRow);
                Press(Key.Enter);
                Type("Renée");

                Press(Key.Tab, ModifierKeys.Control);

                Assert.That(IsEditingText, Is.False);
                Assert.That(skins.PlayerName.Value, Is.EqualTo("Renée"));
                Assert.That(closed, Is.Zero);
                string activeSection = OnPage ? page.ShownSection : sidebar.OpenSection!;
                Assert.That(activeSection, Is.EqualTo(Texts.Settings.SectionNoteColours()));
            }
        }
    }
}