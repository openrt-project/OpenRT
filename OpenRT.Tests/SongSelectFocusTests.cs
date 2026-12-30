using System;
using System.Numerics;
using System.Reflection;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT.Tests
{
    /// <summary>The song select's focus, clicks and held presses, with the frame it last drew set by hand.</summary>
    [TestFixture]
    public class SongSelectFocusTests
    {
        private SongSelectScreen screen = null!;

        [SetUp]
        public void SetUp() => screen = new SongSelectScreen(Path.GetTempPath());

        private void Draw(params SongSelectHit[] hits)
        {
            var field = typeof(SongSelectScreen).GetField("drawn", BindingFlags.NonPublic | BindingFlags.Instance)!;
            field.SetValue(screen, Activator.CreateInstance(field.FieldType, hits, Array.Empty<ChartListItem>(), null));
        }

        private void SetField(string name, object value) =>
            typeof(SongSelectScreen).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(screen, value);

        private static SongSelectHit Row(int index, float y) => new(SongSelectHit.RowAction, index, new RectangleF(0f, y, 500f, 80f));

        private static SongSelectHit List() => new(SongSelectHit.ListAction, -1, new RectangleF(0f, 0f, 500f, 800f));

        private SongSelectFocus[] TabAround(int presses, int direction = 1)
        {
            var seen = new SongSelectFocus[presses];
            for (int i = 0; i < presses; i++)
            {
                screen.MoveFocus(direction);
                seen[i] = screen.FocusedStop;
            }
            return seen;
        }

        [Test]
        public void TheListHasTheFocusToBeginWith()
        {
            Assert.That(screen.FocusedStop, Is.EqualTo(SongSelectFocus.List));
        }

        [Test]
        public void TabWalksTheButtonsTheSearchAndTheListAndWraps()
        {
            Assert.That(TabAround(5), Is.EqualTo(new[]
            {
                SongSelectFocus.Mods, SongSelectFocus.Settings, SongSelectFocus.Search, SongSelectFocus.List, SongSelectFocus.Mods
            }));
        }

        [Test]
        public void ShiftTabWalksTheSameOrderBackwards()
        {
            Assert.That(TabAround(4, -1), Is.EqualTo(new[]
            {
                SongSelectFocus.Search, SongSelectFocus.Settings, SongSelectFocus.Mods, SongSelectFocus.List
            }));
        }

        [Test]
        public void TheDifficultyButtonsJoinTheOrderWhileTheScreenShowsSome()
        {
            SetField("pillCount", 3);
            SetField("activePill", 1);

            Assert.That(TabAround(5), Is.EqualTo(new[]
            {
                SongSelectFocus.Mods, SongSelectFocus.Settings, SongSelectFocus.Difficulties, SongSelectFocus.Search, SongSelectFocus.List
            }));
        }

        [Test]
        public void TheDifficultyFocusMovesWithLeftAndRightAndStopsAtTheEnds()
        {
            SetField("pillCount", 3);
            SetField("activePill", 1);
            TabAround(3);
            Assert.That(screen.FocusedStop, Is.EqualTo(SongSelectFocus.Difficulties));

            Assert.That(screen.MovePill(1), Is.True);
            Assert.That(screen.MovePill(1), Is.True);
            Assert.That(screen.MovePill(1), Is.True, "the key is taken at the end too");
            Assert.That(screen.MovePill(-1), Is.True);
            Assert.That(screen.MovePill(-1), Is.True);
            Assert.That(screen.MovePill(-1), Is.True);
        }

        [Test]
        public void LeftAndRightAreNotTakenWhileTheFocusIsElsewhere()
        {
            SetField("pillCount", 3);

            Assert.That(screen.MovePill(1), Is.False);
        }

        [Test]
        public void AClickOnARowOrADifficultyLeavesTheFocusOnTheList()
        {
            screen.SetFocus(SongSelectFocus.Search);
            screen.NoteClick(SongSelectHit.RowAction);
            Assert.That(screen.FocusedStop, Is.EqualTo(SongSelectFocus.List));

            screen.SetFocus(SongSelectFocus.Mods);
            screen.NoteClick(SongSelectHit.PillAction);
            Assert.That(screen.FocusedStop, Is.EqualTo(SongSelectFocus.List));
        }

        [Test]
        public void AClickOnTheSearchBoxMovesTheFocusThere()
        {
            screen.NoteClick(SongSelectHit.SearchAction);

            Assert.That(screen.FocusedStop, Is.EqualTo(SongSelectFocus.Search));
        }

        [TestCase(SongSelectHit.ModsAction)]
        [TestCase(SongSelectHit.SettingsAction)]
        public void AClickOnModsOrSettingsLeavesTheKeyboardFocusWhereItWas(string action)
        {
            screen.NoteClick(action);

            Assert.That(screen.FocusedStop, Is.EqualTo(SongSelectFocus.List), "Enter after the overlay closes still plays");
        }

        [Test]
        public void AClickOnModsOrSettingsDoesNotMoveAFocusAlreadyElsewhere()
        {
            screen.SetFocus(SongSelectFocus.Search);

            screen.NoteClick(SongSelectHit.ModsAction);

            Assert.That(screen.FocusedStop, Is.EqualTo(SongSelectFocus.Search));
        }

        [Test]
        public void MovingTheSelectionWithTheArrowKeysPutsTheFocusOnTheList()
        {
            screen.SetFocus(SongSelectFocus.Mods);

            screen.NoteSelectionMoved();

            Assert.That(screen.FocusedStop, Is.EqualTo(SongSelectFocus.List));
        }

        [Test]
        public void AClickIsOnTheRowThePressLandedOnEvenIfTheListMovedBeforeTheRelease()
        {
            Draw(List(), Row(4, 100f));
            Assert.That(screen.PressList(new Vector2(50f, 120f), 0.0), Is.True);

            Draw(List(), Row(5, 100f));
            var outcome = screen.ReleaseList(new Vector2(50f, 120f), 30.0, out var clicked);

            Assert.That(outcome, Is.EqualTo(DragOutcome.Click));
            Assert.That(clicked!.Value.Hit.Index, Is.EqualTo(4));
        }

        [Test]
        public void APressOutsideTheListIsLeftToTheCaller()
        {
            Draw(new SongSelectHit(SongSelectHit.SettingsAction, -1, new RectangleF(600f, 0f, 100f, 40f)));

            Assert.That(screen.PressList(new Vector2(620f, 20f), 0.0), Is.False);
        }

        [Test]
        public void ACancelledPressClicksNothingOnRelease()
        {
            Draw(List(), Row(4, 100f));
            screen.PressList(new Vector2(50f, 120f), 0.0);

            screen.CancelPointer();
            var outcome = screen.ReleaseList(new Vector2(50f, 120f), 30.0, out var clicked);

            Assert.That(outcome, Is.EqualTo(DragOutcome.None));
            Assert.That(clicked, Is.Null);
        }

        [Test]
        public void ADragNeverClicksTheRowItStartedOn()
        {
            Draw(List(), Row(4, 100f));
            screen.PressList(new Vector2(50f, 120f), 0.0);
            screen.PointerMoved(new Vector2(50f, 60f), 10.0);

            var outcome = screen.ReleaseList(new Vector2(50f, 60f), 20.0, out _);

            Assert.That(outcome, Is.EqualTo(DragOutcome.Dragged));
        }

        [Test]
        public void TheHoverIsForgottenWhenTheOverlayLeavesTheScreen()
        {
            screen.PointerMoved(new Vector2(10f, 10f), 0.0);
            screen.UnderOverlay = true;
            Assert.That(Hover(), Is.Not.Null, "kept while the overlay is up, where no moves arrive");

            screen.UnderOverlay = false;

            Assert.That(Hover(), Is.Null);
        }

        [Test]
        public void SingleModeTypingKeepsTabStopCountIdenticalWhileMultiModeAddsTabsAndRuleset()
        {
            screen.SyncTopControls(visibleTabCount: 1, activeTabIndex: 0, rulesetSwitcherVisible: false);
            Assert.That(TabAround(4), Is.EqualTo(new[]
            {
                SongSelectFocus.Mods, SongSelectFocus.Settings, SongSelectFocus.Search, SongSelectFocus.List
            }));

            screen.SyncTopControls(visibleTabCount: 3, activeTabIndex: 1, rulesetSwitcherVisible: true);
            Assert.That(TabAround(6), Is.EqualTo(new[]
            {
                SongSelectFocus.Tabs, SongSelectFocus.Ruleset, SongSelectFocus.Mods, SongSelectFocus.Settings, SongSelectFocus.Search, SongSelectFocus.List
            }));

            // Hiding tabs and ruleset switcher demotes focus safely back to List.
            screen.SetFocus(SongSelectFocus.Tabs);
            screen.SyncTopControls(visibleTabCount: 1, activeTabIndex: 0, rulesetSwitcherVisible: false);
            Assert.That(screen.FocusedStop, Is.EqualTo(SongSelectFocus.List));
        }

        [Test]
        public void MixedKeycountSetPillsResolveStrictlyAgainstFilteredDifficulties()
        {
            var km4 = KeymodeKey.Vsrg(4);
            var km7 = KeymodeKey.Vsrg(7);
            var set = new BeatmapSet { Meta = new BeatmapMeta { SongName = "Mixed Pack" } };
            var typingDiff = new BeatmapDifficulty { Name = "RT Normal", Mode = GameMode.Typing, KeyCount = OpenRT.Formats.FormatKeys.KeyCount, ParentSet = set };
            var diff4kA = new BeatmapDifficulty { Name = "4K Hyper", Mode = GameMode.Vsrg, KeyCount = 4, ParentSet = set };
            var diff7k = new BeatmapDifficulty { Name = "7K Another", Mode = GameMode.Vsrg, KeyCount = 7, ParentSet = set };
            var diff4kB = new BeatmapDifficulty { Name = "4K Another", Mode = GameMode.Vsrg, KeyCount = 4, ParentSet = set };
            set.Difficulties.AddRange(new[] { typingDiff, diff4kA, diff7k, diff4kB });

            var filtered4k = SongSelectScreen.FilterHeroDifficulties(set, km4);
            Assert.That(filtered4k, Is.EqualTo(new[] { diff4kA, diff4kB }));

            var field = typeof(SongSelectScreen).GetField("drawn", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var hits = new[]
            {
                new SongSelectHit(SongSelectHit.PillAction, 0, new RectangleF(10f, 300f, 120f, 40f)),
                new SongSelectHit(SongSelectHit.PillAction, 1, new RectangleF(140f, 300f, 120f, 40f))
            };
            object frame = Activator.CreateInstance(field.FieldType, hits, Array.Empty<ChartListItem>(), set)!;
            field.FieldType.GetProperty("FilteredDifficulties")!.SetValue(frame, filtered4k);
            field.SetValue(screen, frame);
            SetField("pillCount", 2);
            SetField("pillFocus", 1);

            var hit0 = screen.HitAt(new Vector2(40f, 320f));
            var hit1 = screen.HitAt(new Vector2(180f, 320f));
            Assert.That(hit0?.Item?.Difficulty, Is.SameAs(diff4kA));
            Assert.That(hit1?.Item?.Difficulty, Is.SameAs(diff4kB));
            Assert.That(screen.FocusedPillItem()?.Difficulty, Is.SameAs(diff4kB));
            Assert.That(hit0?.Item?.Difficulty.Keymode, Is.EqualTo(km4));
            Assert.That(hit1?.Item?.Difficulty.Keymode, Is.EqualTo(km4));
            Assert.That(hit1?.Item?.Difficulty.Keymode, Is.Not.EqualTo(km7));
        }

        [Test]
        public void ScoringPopoverControlsWinHitTestingOverPopoverAreaAndUnderlyingRows()
        {
            var row = Row(0, 100f);
            var area = new SongSelectHit(SongSelectHit.ScoringPopoverAreaAction, -1, new RectangleF(50f, 70f, 440f, 260f));
            var tab = new SongSelectHit(SongSelectHit.ScoringTabAction, 0, new RectangleF(62f, 160f, 416f, 28f));
            var chip = new SongSelectHit(SongSelectHit.ScoringEtternaLevelAction, 0, new RectangleF(450f, 160f, 28f, 28f));
            Draw(List(), row, area, tab, chip);

            Assert.That(screen.HitAt(new Vector2(464f, 174f))?.Hit.Action, Is.EqualTo(SongSelectHit.ScoringEtternaLevelAction));
            Assert.That(screen.HitAt(new Vector2(200f, 174f))?.Hit.Action, Is.EqualTo(SongSelectHit.ScoringTabAction));
            Assert.That(screen.HitAt(new Vector2(100f, 100f))?.Hit.Action, Is.EqualTo(SongSelectHit.ScoringPopoverAreaAction));
        }

        [TestCase(SongSelectHit.PreviousSongAction)]
        [TestCase(SongSelectHit.PlayPauseAction)]
        [TestCase(SongSelectHit.NextSongAction)]
        [TestCase(SongSelectHit.LikeSongAction)]
        [TestCase(SongSelectHit.RulesetAction)]
        [TestCase(SongSelectHit.ScoringTabAction)]
        [TestCase(SongSelectHit.ScoringRhythmJudgeLevelAction)]
        [TestCase(SongSelectHit.ScoringDoneAction)]
        public void ClickingMusicBarOrScoringControlsLeavesSearchFocus(string action)
        {
            screen.SetFocus(SongSelectFocus.Search);
            screen.NoteClick(action);
            Assert.That(screen.FocusedStop, Is.EqualTo(SongSelectFocus.List));

            screen.SyncTopControls(visibleTabCount: 2, activeTabIndex: 0, rulesetSwitcherVisible: true);
            screen.SetFocus(SongSelectFocus.Ruleset);
            screen.NoteClick(action);
            Assert.That(screen.FocusedStop, Is.EqualTo(SongSelectFocus.Ruleset), "non-search focus is left intact");
        }

        [Test]
        public void RhythmTyperTabMenuSupportsClickKeyboardNavigationTogglesAndDismissal()
        {
            var rtTab = new SongSelectKeymodeTab(KeymodeKey.Typing, 4, 2)
            {
                TypingChoice = TypingVariation.Keys40,
                TypingVariations = new[]
                {
                    new TypingVariationCount(TypingVariation.Keys30, 2),
                    new TypingVariationCount(TypingVariation.Keys31, 1),
                    new TypingVariationCount(TypingVariation.Keys40, 1),
                    new TypingVariationCount(TypingVariation.Keys41, 0)
                },
                TypingAlsoShow = new[]
                {
                    new TypingVariationSwitch(TypingVariation.Keys30, false, 2),
                    new TypingVariationSwitch(TypingVariation.Keys31, false, 1),
                    new TypingVariationSwitch(TypingVariation.Keys41, false, 0)
                },
                ListedCount = 1
            };
            var modes = new[] { rtTab, new SongSelectKeymodeTab(KeymodeKey.Vsrg(4), 1, 1) };
            var tabRect = new RectangleF(100f, 16f, 140f, 32f);
            var areaRect = new RectangleF(100f, 58f, 250f, 300f);
            var choice30 = new SongSelectHit(SongSelectHit.ModeChoiceAction, 0, new RectangleF(106f, 64f, 238f, 36f), null, TypingVariation.Keys30);
            var choice31 = new SongSelectHit(SongSelectHit.ModeChoiceAction, 0, new RectangleF(106f, 100f, 238f, 36f), null, TypingVariation.Keys31);
            var choice40 = new SongSelectHit(SongSelectHit.ModeChoiceAction, 0, new RectangleF(106f, 136f, 238f, 36f), null, TypingVariation.Keys40);
            var choice41 = new SongSelectHit(SongSelectHit.ModeChoiceAction, 0, new RectangleF(106f, 172f, 238f, 36f), null, TypingVariation.Keys41);
            var toggle30 = new SongSelectHit(SongSelectHit.ModeToggleAction, 0, new RectangleF(106f, 236f, 238f, 36f), null, TypingVariation.Keys30);
            var hits = new[]
            {
                new SongSelectHit(SongSelectHit.TabAction, 0, tabRect),
                new SongSelectHit(SongSelectHit.ModeMenuAreaAction, -1, areaRect),
                choice30, choice31, choice40, choice41, toggle30
            };

            var drawnField = typeof(SongSelectScreen).GetField("drawn", BindingFlags.NonPublic | BindingFlags.Instance)!;
            object frame = Activator.CreateInstance(drawnField.FieldType, hits, Array.Empty<ChartListItem>(), null)!;
            drawnField.FieldType.GetProperty("Modes")!.SetValue(frame, modes);
            drawnField.SetValue(screen, frame);
            screen.SyncTopControls(visibleTabCount: 2, activeTabIndex: 0, rulesetSwitcherVisible: false);

            // Keyboard opens the menu with active primary variation (40K at index 2) highlighted.
            screen.SetFocus(SongSelectFocus.Tabs);
            Assert.That(screen.OpenLayoutMenu(), Is.True);
            Assert.That(screen.IsModeMenuOpen, Is.True);
            Assert.That(screen.HandleModeMenuKey(Veldrid.Key.Enter, out var pickedInitial), Is.True);
            Assert.That(pickedInitial?.TypingVariation, Is.EqualTo(TypingVariation.Keys40));
            Assert.That(screen.IsModeMenuOpen, Is.False);

            // Clicking the active tab opens the menu; clicking a toggle keeps it open; clicking outside dismisses it.
            Assert.That(screen.PressModeMenu(new Vector2(150f, 30f), out var tabPick), Is.True);
            Assert.That((screen.IsModeMenuOpen, tabPick), Is.EqualTo((true, (SongSelectHit?)null)));

            Assert.That(screen.PressModeMenu(new Vector2(150f, 250f), out var togglePick), Is.True);
            Assert.That((screen.IsModeMenuOpen, togglePick?.Action, togglePick?.TypingVariation),
                Is.EqualTo((true, SongSelectHit.ModeToggleAction, (TypingVariation?)TypingVariation.Keys30)));

            Assert.That(screen.PressModeMenu(new Vector2(900f, 500f), out var outsidePick), Is.False);
            Assert.That((screen.IsModeMenuOpen, outsidePick), Is.EqualTo((false, (SongSelectHit?)null)));

            // Down opens from Tabs focus; Escape closes without picking.
            Assert.That(screen.HandleModeMenuKey(Veldrid.Key.Down, out _), Is.True);
            Assert.That(screen.IsModeMenuOpen, Is.True);
            Assert.That(screen.HandleModeMenuKey(Veldrid.Key.Escape, out var escPick), Is.True);
            Assert.That((screen.IsModeMenuOpen, escPick), Is.EqualTo((false, (SongSelectHit?)null)));
        }

        private Vector2? Hover() => (Vector2?)typeof(SongSelectScreen).GetField("hover", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(screen);
    }
}
