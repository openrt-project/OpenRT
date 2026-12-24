using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Skinning;
using OpenRT.Input;
using OpenRT.Localization;
using OpenRT.Configuration;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// The settings sidebar's own behavior: which section is open, the keys, the search and its grouping, number fields, and
    /// what the Open settings page button hands over. The screen is the real one over the real catalog, fed keys and characters
    /// as the window feeds them; the full page is built from the same environment to compare what both show.
    /// </summary>
    [TestFixture]
    public class SettingsSidebarTests
    {
        private string dir = "";
        private SkinManager skins = null!;
        private AudioManager audio = null!;
        private SettingsSidebar sidebar = null!;
        private SettingsScreen page = null!;
        private int closed;
        private readonly List<(string? Section, string Query)> pageRequests = new();
        private readonly List<bool> spaceRequests = new();

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-settings-sidebar-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            skins = new SkinManager(Path.Combine(dir, "Skins"));
            audio = new AudioManager();
            closed = 0;
            pageRequests.Clear();
            spaceRequests.Clear();
            var names = new[] { "default", "other" };
            var environment = new SettingsEnvironment(skins, audio, () => names, () => "default", _ => { }, () => true, () => { }, () => { });
            sidebar = new SettingsSidebar(environment, () => closed++, (section, query, bySpace) =>
            {
                pageRequests.Add((section, query));
                spaceRequests.Add(bySpace);
            });
            page = new SettingsScreen(environment, () => { });
        }

        [TearDown]
        public void TearDown()
        {
            audio.Dispose();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        private bool Press(Key key, ModifierKeys modifiers = ModifierKeys.None) => sidebar.HandleKey(key, modifiers);

        private void Press(Key key, int times)
        {
            for (int i = 0; i < times; i++) Press(key);
        }

        private void Type(string text)
        {
            foreach (char character in text) sidebar.HandleText(character);
        }

        // ---------------------------------------------------------------- sections

        [Test]
        public void TheFirstSectionStartsOpen()
        {
            Assert.That(sidebar.OpenSection, Is.EqualTo(Texts.Settings.SectionMenuLook()));
            Assert.That(sidebar.SectionNames[0], Is.EqualTo(Texts.Settings.SectionMenuLook()));
        }

        [Test]
        public void OpeningASectionClosesTheOneThatWasOpen()
        {
            sidebar.SelectSection(Texts.Settings.SectionTiming());

            Assert.That(sidebar.OpenSection, Is.EqualTo(Texts.Settings.SectionTiming()));
            Assert.That(sidebar.FocusedRow, Is.EqualTo(Texts.Settings.MusicTimingShift()));
        }

        [Test]
        public void AnUnknownSectionChangesNothing()
        {
            sidebar.SelectSection(Texts.Settings.SectionTiming());
            sidebar.SelectSection("No such section");

            Assert.That(sidebar.OpenSection, Is.EqualTo(Texts.Settings.SectionTiming()));
        }

        [Test]
        public void ControlTabOpensTheNextSectionAndShiftControlTabThePrevious()
        {
            var names = sidebar.SectionNames;

            Press(Key.Tab, ModifierKeys.Control);
            Assert.That(sidebar.OpenSection, Is.EqualTo(names[1]));

            Press(Key.Tab, ModifierKeys.Control);
            Assert.That(sidebar.OpenSection, Is.EqualTo(names[2]));

            Press(Key.Tab, ModifierKeys.Control | ModifierKeys.Shift);
            Assert.That(sidebar.OpenSection, Is.EqualTo(names[1]));
        }

        [Test]
        public void ControlTabWrapsAroundTheSections()
        {
            var names = sidebar.SectionNames;

            Press(Key.Tab, ModifierKeys.Control | ModifierKeys.Shift);
            Assert.That(sidebar.OpenSection, Is.EqualTo(names[^1]));

            Press(Key.Tab, ModifierKeys.Control);
            Assert.That(sidebar.OpenSection, Is.EqualTo(names[0]));
        }

        [Test]
        public void TabAndControlTabAreUsedBySidebar()
        {
            Assert.That(Press(Key.Tab, ModifierKeys.Control), Is.True);
            Assert.That(Press(Key.Tab), Is.True);
        }

        [Test]
        public void ANumberTypedFromTheKeyboardKeepsTheFocusOnItsRow()
        {
            sidebar.SelectSection(Texts.Settings.SectionTiming());
            Press(Key.Enter);
            sidebar.HandleText('5');
            Press(Key.Enter);

            Assert.That(skins.AudioOffset.Value, Is.EqualTo(5));
            Assert.That(sidebar.FocusedRow, Is.EqualTo(Texts.Settings.MusicTimingShift()));
        }

        [Test]
        public void TheOpenSectionIsKeptWhenTheSidebarOpensAgain()
        {
            sidebar.SelectSection(Texts.Settings.SectionSound());
            sidebar.Open();

            Assert.That(sidebar.OpenSection, Is.EqualTo(Texts.Settings.SectionSound()));
        }

        [Test]
        public void OpeningTheSidebarClearsTheSearchAndPutsTheFocusInTheRows()
        {
            Type("offset");
            Press(Key.Tab);

            sidebar.Open();

            Assert.That(sidebar.Query, Is.Empty);
            Assert.That(sidebar.FocusedControl, Is.EqualTo(SidebarFocus.Rows));
        }

        // ---------------------------------------------------------------- tab order and arrows

        [Test]
        public void TheFocusStartsInTheRows()
        {
            Assert.That(sidebar.FocusedControl, Is.EqualTo(SidebarFocus.Rows));
        }

        [Test]
        public void TabWalksTheControlsInOrderAndWraps()
        {
            var seen = new List<SidebarFocus>();
            for (int i = 0; i < 6; i++)
            {
                Press(Key.Tab);
                seen.Add(sidebar.FocusedControl);
            }

            Assert.That(seen, Is.EqualTo(new[] { SidebarFocus.OpenPage, SidebarFocus.Close, SidebarFocus.Search, SidebarFocus.Sections, SidebarFocus.Rows, SidebarFocus.OpenPage }));
        }

        [Test]
        public void ShiftTabWalksTheControlsBackwardsAndWraps()
        {
            var seen = new List<SidebarFocus>();
            for (int i = 0; i < 6; i++)
            {
                Press(Key.Tab, ModifierKeys.Shift);
                seen.Add(sidebar.FocusedControl);
            }

            Assert.That(seen, Is.EqualTo(new[] { SidebarFocus.Sections, SidebarFocus.Search, SidebarFocus.Close, SidebarFocus.OpenPage, SidebarFocus.Rows, SidebarFocus.Sections }));
        }

        [Test]
        public void ArrowKeysMoveInsideTheRowsOfTheOpenSection()
        {
            sidebar.SelectSection(Texts.Settings.SectionDuringPlay());
            string first = sidebar.FocusedRow!;

            Press(Key.Down, 2);
            string third = sidebar.FocusedRow!;
            Press(Key.Up);

            Assert.That(third, Is.Not.EqualTo(first));
            Assert.That(sidebar.FocusedRow, Is.Not.EqualTo(third));
            Assert.That(sidebar.FocusedControl, Is.EqualTo(SidebarFocus.Rows));
        }

        [Test]
        public void AnArrowKeyFromAnotherControlGoesBackIntoTheRows()
        {
            Press(Key.Tab);
            Assert.That(sidebar.FocusedControl, Is.EqualTo(SidebarFocus.OpenPage));

            Press(Key.Down);

            Assert.That(sidebar.FocusedControl, Is.EqualTo(SidebarFocus.Rows));
        }

        [Test]
        public void TheRowsKeepTheirFocusWhileAnotherControlHasIt()
        {
            sidebar.SelectSection(Texts.Settings.SectionDuringPlay());
            Press(Key.Down, 3);
            string row = sidebar.FocusedRow!;

            Press(Key.Tab, 5);

            Assert.That(sidebar.FocusedControl, Is.EqualTo(SidebarFocus.Rows));
            Assert.That(sidebar.FocusedRow, Is.EqualTo(row));
        }

        // ---------------------------------------------------------------- search

        [Test]
        public void TypedCharactersGoToTheSearch()
        {
            Type("offset");

            Assert.That(sidebar.Query, Is.EqualTo("offset"));
        }

        [Test]
        public void ASearchStartsWithAnyCharacterAndNeverWithASpace()
        {
            Type(" ");
            Assert.That(sidebar.Query, Is.Empty);

            Type("f");
            Assert.That(sidebar.Query, Is.EqualTo("f"));
        }

        [Test]
        public void TheSearchGroupsTheMatchesBySectionWithTheirCounts()
        {
            Type("offset");

            var groups = sidebar.ResultGroups;
            var expected = sidebar.Settings
                .Where(s => SettingsSearch.Matches(s.Label, s.Description, s.Section, s.Keywords, "offset"))
                .GroupBy(s => s.Section)
                .Select(g => (g.Key, g.Count()))
                .ToList();

            Assert.That(groups, Is.EqualTo(expected));
            Assert.That(groups, Does.Contain((Texts.Settings.SectionTypingKeyboard(), 1)));
            Assert.That(groups.First(g => g.Section == Texts.Settings.SectionTiming()).Count, Is.GreaterThanOrEqualTo(3));
            Assert.That(groups.Select(g => g.Section), Is.EqualTo(sidebar.SectionNames.Where(n => groups.Any(g => g.Section == n))));
        }

        [Test]
        public void TheSummaryNamesTheMatchesAndTheSectionsLikeTheSettingsPage()
        {
            Type("offset");

            var groups = sidebar.ResultGroups;
            int total = groups.Sum(g => g.Count);

            Assert.That(sidebar.ResultSummary, Is.EqualTo($"{total} settings match \"offset\" in {groups.Count} {(groups.Count == 1 ? "section" : "sections")}."));
        }

        [Test]
        public void ASearchWithNoMatchSaysSo()
        {
            Type("zzqqxx");

            Assert.That(sidebar.ResultGroups, Is.Empty);
            Assert.That(sidebar.ResultSummary, Is.EqualTo("No settings match \"zzqqxx\"."));
        }

        [Test]
        public void NoSummaryShowsWhileNotSearching()
        {
            Assert.That(sidebar.ResultSummary, Is.Null);
            Assert.That(sidebar.ResultGroups, Is.Empty);
        }

        [Test]
        public void TheSearchFindsWhatTheSettingsPageFinds()
        {
            sidebar.SetQuery("transparent");
            page.SetQuery("transparent");

            Assert.That(sidebar.ResultGroups, Is.Not.Empty);
            Assert.That(sidebar.ResultGroups.Sum(g => g.Count), Is.EqualTo(page.Settings
                .Count(s => SettingsSearch.Matches(s.Label, s.Description, s.Section, s.Keywords, "transparent"))));
        }

        [Test]
        public void ArrowKeysMoveOverTheResultsAndEnterGoesToTheFocusedSetting()
        {
            Type("offset");
            Press(Key.Down, 2);
            string result = sidebar.FocusedRow!;

            Press(Key.Enter);

            Assert.That(sidebar.Query, Is.Empty);
            Assert.That(sidebar.FocusedRow, Is.EqualTo(result));
            Assert.That(sidebar.Settings.First(s => s.Label == result).Section, Is.EqualTo(sidebar.OpenSection));
        }

        [Test]
        public void ControlTabMovesBetweenResultGroupsWhileSearching()
        {
            Type("offset");
            string first = sidebar.FocusedRow!;

            Press(Key.Tab, ModifierKeys.Control);
            string second = sidebar.FocusedRow!;

            Assert.That(second, Is.Not.EqualTo(first));
            Assert.That(sidebar.Settings.First(s => s.Label == second).Section, Is.Not.EqualTo(sidebar.Settings.First(s => s.Label == first).Section));
            Assert.That(sidebar.Query, Is.EqualTo("offset"));
        }

        // ---------------------------------------------------------------- Esc

        [Test]
        public void EscClearsTheSearchBeforeItLeaves()
        {
            Type("offset");

            Press(Key.Escape);
            Assert.That(sidebar.Query, Is.Empty);
            Assert.That(closed, Is.EqualTo(0));

            Press(Key.Escape);
            Assert.That(closed, Is.EqualTo(1));
        }

        [Test]
        public void EscRevertsANumberFieldBeforeItClearsTheSearch()
        {
            Type("audio offset");
            string row = sidebar.FocusedRow!;
            Assert.That(sidebar.EditNumber(row), Is.True);
            Type("25");

            Press(Key.Escape);
            Assert.That(sidebar.IsEditingNumber, Is.False);
            Assert.That(skins.AudioOffset.Value, Is.EqualTo(0));
            Assert.That(sidebar.Query, Is.EqualTo("audio offset"));

            Press(Key.Escape);
            Assert.That(sidebar.Query, Is.Empty);
            Assert.That(closed, Is.EqualTo(0));

            Press(Key.Escape);
            Assert.That(closed, Is.EqualTo(1));
        }

        // ---------------------------------------------------------------- number fields

        [Test]
        public void EnterOnANumberRowOpensItsFieldWithTheValueSelected()
        {
            sidebar.SelectSection(Texts.Settings.SectionTiming());

            Press(Key.Enter);

            Assert.That(sidebar.IsEditingNumber, Is.True);
            Assert.That(sidebar.NumberDraft, Is.EqualTo("0"));
        }

        [Test]
        public void EnterCommitsTheTypedNumber()
        {
            sidebar.SelectSection(Texts.Settings.SectionTiming());
            Press(Key.Enter);
            Type("25");

            Press(Key.Enter);

            Assert.That(sidebar.IsEditingNumber, Is.False);
            Assert.That(skins.AudioOffset.Value, Is.EqualTo(25));
        }

        [Test]
        public void ClosingKeepsTheTypedNumber()
        {
            sidebar.SelectSection(Texts.Settings.SectionTiming());
            Press(Key.Enter);
            Type("25");

            sidebar.CommitNumberEdit();

            Assert.That(skins.AudioOffset.Value, Is.EqualTo(25));
            Assert.That(sidebar.IsEditingNumber, Is.False);
        }

        [Test]
        public void ControlTabKeepsTheTypedNumberBeforeItOpensTheNextSection()
        {
            sidebar.SelectSection(Texts.Settings.SectionTiming());
            Press(Key.Enter);
            Type("40");

            Press(Key.Tab, ModifierKeys.Control);

            Assert.That(skins.AudioOffset.Value, Is.EqualTo(40));
            Assert.That(sidebar.IsEditingNumber, Is.False);
        }

        [Test]
        public void ANumberFieldTakesTheTypedCharactersNotTheSearch()
        {
            sidebar.SelectSection(Texts.Settings.SectionTiming());
            Press(Key.Enter);

            Type("12");

            Assert.That(sidebar.Query, Is.Empty);
            Assert.That(sidebar.NumberDraft, Is.EqualTo("12"));
        }

        [Test]
        public void ArrowKeysStepTheNumberWhileItsFieldIsOpen()
        {
            sidebar.SelectSection(Texts.Settings.SectionTiming());
            Press(Key.Enter);

            Press(Key.Up);

            Assert.That(sidebar.NumberDraft, Is.EqualTo("1"));
            Assert.That(skins.AudioOffset.Value, Is.EqualTo(1));
        }

        [Test]
        public void ARangeLimitedCommitLeavesARemark()
        {
            sidebar.SelectSection(Texts.Settings.SectionTiming());
            Press(Key.Enter);
            Type("99999");

            Press(Key.Enter);

            Assert.That(skins.AudioOffset.Value, Is.EqualTo(1000));
            Assert.That(sidebar.NumberNote(Texts.Settings.MusicTimingShift()), Is.Not.Null);
        }

        [Test]
        public void ASettingReadsTheSameInTheSidebarAndOnThePage()
        {
            skins.ApproachTimeMs.Value = 900;
            sidebar.SelectSection(Texts.Settings.SectionDuringPlay());
            page.SelectSection(Texts.Settings.SectionDuringPlay());

            Assert.That(sidebar.EditNumber(Texts.Settings.NoteLeadTime()), Is.True);
            Assert.That(page.EditNumber(Texts.Settings.NoteLeadTime()), Is.True);
            Assert.That(sidebar.NumberDraft, Is.EqualTo("900"));
            Assert.That(page.NumberDraft, Is.EqualTo(sidebar.NumberDraft));

            sidebar.HandleKey(Key.Escape, ModifierKeys.None);
            page.HandleKey(Key.Escape, ModifierKeys.None);
            skins.ApproachTimeMs.Value = 1250;

            sidebar.EditNumber(Texts.Settings.NoteLeadTime());
            page.EditNumber(Texts.Settings.NoteLeadTime());
            Assert.That(page.NumberDraft, Is.EqualTo("1250"));
            Assert.That(sidebar.NumberDraft, Is.EqualTo("1250"));
        }

        [Test]
        public void ANumberTypedInTheSidebarShowsOnThePage()
        {
            sidebar.SelectSection(Texts.Settings.SectionDuringPlay());
            sidebar.EditNumber(Texts.Settings.NoteLeadTime());
            Type("770");
            Press(Key.Enter);

            page.SelectSection(Texts.Settings.SectionDuringPlay());
            page.EditNumber(Texts.Settings.NoteLeadTime());

            Assert.That(page.NumberDraft, Is.EqualTo("770"));
        }

        [Test]
        public void TheSidebarListsTheSettingsOfThePageInTheSameOrder()
        {
            Assert.That(sidebar.Settings.Select(s => (s.Section, s.Label)), Is.EqualTo(page.Settings.Select(s => (s.Section, s.Label))));
            Assert.That(sidebar.Settings.Select(s => s.Keywords), Is.EqualTo(page.Settings.Select(s => s.Keywords)));
        }

        // ---------------------------------------------------------------- the full page

        [Test]
        public void OpenSettingsPageHandsOverTheOpenSection()
        {
            sidebar.SelectSection(Texts.Settings.SectionSound());
            Press(Key.Tab);
            Assert.That(sidebar.FocusedControl, Is.EqualTo(SidebarFocus.OpenPage));

            Press(Key.Enter);

            Assert.That(pageRequests, Is.EqualTo(new[] { ((string?)Texts.Settings.SectionSound(), "") }));
        }

        [Test]
        public void OpenSettingsPageHandsOverTheSearch()
        {
            Type("offset");
            Press(Key.Tab);
            Assert.That(sidebar.FocusedControl, Is.EqualTo(SidebarFocus.OpenPage));

            Press(Key.Enter);

            Assert.That(pageRequests.Single().Query, Is.EqualTo("offset"));
        }

        [Test]
        public void TabOffTheLastFieldKeepsTheTypedNumberAndMovesToTheButton()
        {
            sidebar.SelectSection(Texts.Settings.SectionTiming());
            Press(Key.Enter);
            Type("25");

            Press(Key.Tab);

            Assert.That(sidebar.IsEditingNumber, Is.False);
            Assert.That(skins.AudioOffset.Value, Is.EqualTo(25));
            Assert.That(sidebar.FocusedControl, Is.EqualTo(SidebarFocus.OpenPage));
        }

        [Test]
        public void SpaceOnTheButtonOpensThePageAndTypesNoSearch()
        {
            Press(Key.Tab);

            Press(Key.Space);
            Type(" ");

            Assert.That(pageRequests, Has.Count.EqualTo(1));
            Assert.That(sidebar.Query, Is.Empty);
        }

        [Test]
        public void TheButtonTellsTheCallbackWhetherSpaceOpenedThePage()
        {
            Press(Key.Tab);
            Press(Key.Enter);
            Press(Key.Space);

            Assert.That(spaceRequests, Is.EqualTo(new[] { false, true }));
        }

        // ---------------------------------------------------------------- the section list and the buttons

        [Test]
        public void ArrowKeysMoveOverTheSectionListAndEnterOpensTheSection()
        {
            var names = sidebar.SectionNames;
            sidebar.SelectSection(names[1]);
            Press(Key.Tab, ModifierKeys.Shift);
            Assert.That(sidebar.FocusedControl, Is.EqualTo(SidebarFocus.Sections));
            Assert.That(sidebar.FocusedSection, Is.EqualTo(names[1]), "the focus starts on the shown section");

            Press(Key.Down);
            Assert.That(sidebar.FocusedSection, Is.EqualTo(names[2]));
            Assert.That(sidebar.OpenSection, Is.EqualTo(names[1]), "the arrows only move the focus");

            Press(Key.Enter);
            Assert.That(sidebar.OpenSection, Is.EqualTo(names[2]));
            Assert.That(sidebar.FocusedControl, Is.EqualTo(SidebarFocus.Sections));
        }

        [Test]
        public void TheSectionListStopsAtItsEnds()
        {
            Press(Key.Tab, ModifierKeys.Shift);

            Press(Key.Up);
            Assert.That(sidebar.FocusedSection, Is.EqualTo(sidebar.SectionNames[0]));

            Press(Key.Down, sidebar.SectionNames.Count + 3);
            Assert.That(sidebar.FocusedSection, Is.EqualTo(sidebar.SectionNames[^1]));
        }

        [TestCase(Key.Enter)]
        [TestCase(Key.Space)]
        public void TheCloseButtonClosesThePanel(Key key)
        {
            Press(Key.Tab, 2);
            Assert.That(sidebar.FocusedControl, Is.EqualTo(SidebarFocus.Close));

            Press(key);
            Type(key == Key.Space ? " " : "");

            Assert.That(closed, Is.EqualTo(1));
            Assert.That(pageRequests, Is.Empty);
            Assert.That(sidebar.Query, Is.Empty);
        }

        [Test]
        public void ASpaceOnAButtonPressesItWhileASearchHoldsText()
        {
            Type("offset");
            Press(Key.Tab);

            Assert.That(Press(Key.Space), Is.True);
            Type(" ");

            Assert.That(pageRequests.Single().Query, Is.EqualTo("offset"));
            Assert.That(sidebar.Query, Is.EqualTo("offset"));
        }

        // ---------------------------------------------------------------- the header's mode

        [Test]
        public void ThePanelFollowsTheModeThePlayerPicksAndKeepsItsOwnFilterUntilThen()
        {
            var mode = GameMode.Typing;
            var environment = new SettingsEnvironment(skins, audio, () => new[] { "default" }, () => "default", _ => { }, () => true, () => { }, () => { },
                Vsrg: new VsrgSettings(), ActiveMode: () => mode, ActiveKeymode: () => mode == GameMode.Vsrg ? KeymodeKey.Vsrg(4) : KeymodeKey.Typing);
            var panel = new SettingsSidebar(environment, () => { }, (_, _, _) => { });
            panel.SelectSection(Texts.Settings.SectionSound());

            panel.SetModeFilter(null);
            panel.FollowActiveMode();
            Assert.That(panel.ModeFilter, Is.Null, "the player's choice stays while the game's mode does");

            mode = GameMode.Vsrg;
            panel.FollowActiveMode();

            Assert.That(panel.ModeFilter, Is.EqualTo(GameMode.Vsrg));
            Assert.That(panel.SectionNames, Does.Contain(Texts.Settings.SectionLaneKeys()).And.Not.Contain(Texts.Settings.SectionTypingKeyboard()));
            Assert.That(panel.OpenSection, Is.EqualTo(Texts.Settings.SectionSound()));
        }

        private SettingsEnvironment TwoModes(Func<GameMode> mode) =>
            new(skins, audio, () => new[] { "default" }, () => "default", _ => { }, () => true, () => { }, () => { },
                Vsrg: new VsrgSettings(), ActiveMode: mode, ActiveKeymode: () => mode() == GameMode.Vsrg ? KeymodeKey.Vsrg(4) : KeymodeKey.Typing);

        [Test]
        public void ASectionFocusStaysOnTheShownSectionWhenTheHeaderChangesTheMode()
        {
            var mode = GameMode.Typing;
            var panel = new SettingsSidebar(TwoModes(() => mode), () => { }, (_, _, _) => { });
            panel.SelectSection(Texts.Settings.SectionDuringPlay());
            int before = panel.SectionNames.ToList().IndexOf(Texts.Settings.SectionDuringPlay());

            mode = GameMode.Vsrg;
            panel.FollowActiveMode();
            panel.HandleKey(Key.Tab, ModifierKeys.Shift);
            panel.HandleKey(Key.Tab, ModifierKeys.Shift);

            Assert.That(panel.SectionNames.ToList().IndexOf(Texts.Settings.SectionDuringPlay()), Is.Not.EqualTo(before), "the section moved in the list");
            Assert.That((panel.FocusedControl, panel.FocusedSection), Is.EqualTo((SidebarFocus.Sections, Texts.Settings.SectionDuringPlay())));
        }

        [Test]
        public void ASectionFocusStaysOnTheShownSectionWhenThePagesModeButtonChangesTheMode()
        {
            var full = new SettingsScreen(TwoModes(() => GameMode.Typing), () => { });
            full.SelectSection(Texts.Settings.SectionDuringPlay());
            full.HandleKey(Key.Tab, ModifierKeys.Shift);
            full.HandleKey(Key.Tab, ModifierKeys.Shift);
            Assert.That((full.FocusedControl, full.FocusedSection), Is.EqualTo((SettingsFocus.Sections, Texts.Settings.SectionDuringPlay())));

            full.CycleModeFilter();

            Assert.That((full.FocusedSection, full.ShownSection), Is.EqualTo((Texts.Settings.SectionDuringPlay(), Texts.Settings.SectionDuringPlay())));
        }

        [Test]
        public void TheShownSectionStaysWhenTheWordsAndTheModeChangeTogether()
        {
            var mode = GameMode.Typing;
            var panel = new SettingsSidebar(TwoModes(() => mode), () => { }, (_, _, _) => { });
            var full = new SettingsScreen(TwoModes(() => mode), () => { });
            panel.SelectSection(Texts.Settings.SectionDuringPlay());
            full.SelectSection(Texts.Settings.SectionDuringPlay());
            using var folder = new OpenRT.Tests.Localization.TextFolder();
            folder.Write("en", "settings", "settings-section-during-play = While playing\n");
            using var words = TextStore.Use(TextSet.Read(folder.Path, TextSet.English, _ => { }, FluentFiles.ReadBuiltIn()));

            // The section is not at the same place in the other mode's list, so only finding it again keeps it shown.
            mode = GameMode.Vsrg;
            panel.FollowActiveMode();
            full.CycleModeFilter();

            Assert.That((panel.OpenSection, full.ShownSection), Is.EqualTo((Texts.Settings.SectionDuringPlay(), Texts.Settings.SectionDuringPlay())));
        }

        [TestCase(Key.Enter)]
        [TestCase(Key.Space)]
        public void TheKeyboardReachesTheModeButtonBetweenTheSectionsAndTheRows(Key key)
        {
            var panel = new SettingsSidebar(TwoModes(() => GameMode.Typing), () => { }, (_, _, _) => { });
            panel.SetQuery("offset");
            panel.HandleKey(Key.Tab, ModifierKeys.Shift);
            Assert.That(panel.FocusedControl, Is.EqualTo(SidebarFocus.ModeFilter));

            Assert.That(panel.HandleKey(key, ModifierKeys.None), Is.True);
            if (key == Key.Space) panel.HandleText(' ');

            Assert.That((panel.ModeFilter, panel.Query, panel.FocusedControl), Is.EqualTo((GameMode.Vsrg, "offset", SidebarFocus.ModeFilter)));
            panel.HandleKey(Key.Tab, ModifierKeys.Shift);
            Assert.That(panel.FocusedControl, Is.EqualTo(SidebarFocus.Sections));
            panel.HandleKey(Key.Tab, ModifierKeys.None);
            panel.HandleKey(Key.Tab, ModifierKeys.None);
            Assert.That(panel.FocusedControl, Is.EqualTo(SidebarFocus.Rows));
        }

        [TestCase(Key.Enter)]
        [TestCase(Key.Space)]
        public void TheKeyboardReachesThePagesModeButtonToo(Key key)
        {
            var full = new SettingsScreen(TwoModes(() => GameMode.Typing), () => { });
            full.SetQuery("offset");
            full.HandleKey(Key.Tab, ModifierKeys.Shift);
            Assert.That(full.FocusedControl, Is.EqualTo(SettingsFocus.ModeFilter));

            Assert.That(full.HandleKey(key, ModifierKeys.None), Is.True);
            if (key == Key.Space) full.HandleText(' ');

            Assert.That((full.ModeFilter, full.Query, full.FocusedControl), Is.EqualTo((GameMode.Vsrg, "offset", SettingsFocus.ModeFilter)));
        }

        [Test]
        public void ASpaceThatOpenedThePanelIsNoSearchText()
        {
            sidebar.SetQuery("audio");
            sidebar.IgnoreNextSpace();

            Type(" ");

            Assert.That(sidebar.Query, Is.EqualTo("audio"));
        }
    }
}
