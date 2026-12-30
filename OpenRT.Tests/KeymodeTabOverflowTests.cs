using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Graphics;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>Which mode tabs stay in the header when they do not all fit, and the list the others go to.</summary>
    [TestFixture]
    public class KeymodeTabOverflowTests
    {
        private static KeymodeTabSplit Split(IReadOnlyList<SongSelectKeymodeTab> modes, int active, float available, float tabWidth = 60f) =>
            KeymodeTabOverflow.Split(modes.Select(_ => tabWidth).ToList(), modes, active, gap: 2f, padding: 6f, moreWidth: 70f, available);

        [Test]
        public void EveryTabShowsWhileTheyAllFit()
        {
            var split = Split(MenuRailScenes.FourModes, 1, available: 6f + 4 * 60f + 3 * 2f);

            Assert.That(split.Shown, Is.EqualTo(new[] { 0, 1, 2, 3 }));
            Assert.That(split.More, Is.Empty);
        }

        [Test]
        public void ARowTooLongKeepsTheCoreModesWithSongsAndPutsTheRestBehindMore()
        {
            var modes = MenuRailScenes.TwelveModes;

            var split = Split(modes, active: 1, available: 600f);

            Assert.That(split.Shown.Select(i => modes[i].Label), Is.EqualTo(new[] { Texts.Common.TypingMode(), Texts.Common.ModeKeys(4), Texts.Common.ModeKeys(7) }),
                "7K+1 has no songs here, so it is in the list");
            Assert.That(split.More, Has.Count.EqualTo(9));
            Assert.That(split.Shown.Concat(split.More).OrderBy(i => i), Is.EqualTo(Enumerable.Range(0, 12)));
        }

        [Test]
        public void TheModeInUseKeepsATabInItsPlaceEvenWhenItComesFromTheList()
        {
            var modes = MenuRailScenes.TwelveModes;

            var split = Split(modes, active: 6, available: 600f);

            Assert.That(split.Shown.Select(i => modes[i].Label), Is.EqualTo(new[] { Texts.Common.TypingMode(), Texts.Common.ModeKeys(4), Texts.Common.ModeKeys(7), Texts.Common.ModeKeys(9) }));
            Assert.That(split.More, Does.Not.Contain(6));
        }

        [Test]
        public void ARowTooNarrowForTheKeptModesStillShowsTheModeInUse()
        {
            var split = Split(MenuRailScenes.TwelveModes, active: 7, available: 6f + 70f + 2 * 62f);

            Assert.That(split.Shown, Is.EqualTo(new[] { 0, 7 }), "kept modes leave from the end");
            Assert.That(Split(MenuRailScenes.TwelveModes, active: 7, available: 0f).Shown, Is.EqualTo(new[] { 7 }));
        }

        [Test]
        public void ARowOfKeptModesTooLongFoldsOnlyAsManyAsItMust()
        {
            // Room for two tabs and More, where all four are kept modes.
            var split = Split(MenuRailScenes.FourModes, active: 1, available: 6f + 70f + 2 * 62f);

            Assert.That(split.Shown, Is.EqualTo(new[] { 0, 1 }), "they leave from the end, one at a time");
        }

        [Test]
        public void ARowThatFitsBuildsNothing()
        {
            var first = Split(MenuRailScenes.FourModes, 1, available: 1000f);

            Assert.That(Split(MenuRailScenes.FourModes, 1, available: 1000f).Shown, Is.SameAs(first.Shown));
        }

        [Test]
        public void SwitchingModeClosesTheList()
        {
            var screen = Screen(More, Area, Choice(4, 66f));
            screen.SyncTopControls(3, 1, false);
            screen.PressModeMenu(Centre(More), out _);

            screen.SyncTopControls(3, 1, false);
            Assert.That(screen.IsModeMenuOpen, Is.True, "the same mode leaves it open");
            screen.SyncTopControls(3, 2, false);
            Assert.That(screen.IsModeMenuOpen, Is.False);
        }

        [Test]
        public void AModeCountsEachSongOnceHoweverManyDifficultiesItHas()
        {
            static BeatmapDifficulty Chart(string name, KeymodeKey keymode) =>
                new() { Name = name, Mode = keymode.Mode, KeyCount = keymode.KeyCount, ScratchMask = keymode.ScratchMask };

            var first = new BeatmapSet { Meta = new BeatmapMeta { SongName = "One" } };
            first.Difficulties.Add(Chart("Easy", KeymodeKey.Vsrg(4)));
            first.Difficulties.Add(Chart("Hard", KeymodeKey.Vsrg(4)));
            first.Difficulties.Add(Chart("Seven", KeymodeKey.Vsrg(7)));
            var second = new BeatmapSet { Meta = new BeatmapMeta { SongName = "Two" } };
            second.Difficulties.Add(Chart("Easy", KeymodeKey.Vsrg(4)));

            var tabs = SongSelectKeymodeTabs.BuildTabs(new[] { first, second });

            var four = tabs.Single(t => t.Keymode == KeymodeKey.Vsrg(4));
            Assert.That((four.ChartCount, four.SongCount), Is.EqualTo((3, 2)));
            Assert.That(tabs.Single(t => t.Keymode == KeymodeKey.Vsrg(7)).SongCount, Is.EqualTo(1));
            Assert.That(tabs.Single(t => t.Keymode == KeymodeKey.Typing).StaysInView, Is.False);
            Assert.That(four.StaysInView, Is.True);
        }

        // ---------------------------------------------------------------- the list behind More

        private static SongSelectScreen Screen(params SongSelectHit[] hits)
        {
            var screen = new SongSelectScreen(Path.GetTempPath());
            var field = typeof(SongSelectScreen).GetField("drawn", BindingFlags.NonPublic | BindingFlags.Instance)!;
            field.SetValue(screen, Activator.CreateInstance(field.FieldType, hits, Array.Empty<ChartListItem>(), null));
            return screen;
        }

        private static SongSelectHit More => new(SongSelectHit.ModeMoreAction, -1, new RectangleF(300f, 16f, 70f, 32f));
        private static SongSelectHit Area => new(SongSelectHit.ModeMenuAreaAction, -1, new RectangleF(300f, 60f, 250f, 90f));
        private static SongSelectHit Choice(int tab, float y) => new(SongSelectHit.ModeChoiceAction, tab, new RectangleF(306f, y, 238f, 36f));
        private static SongSelectHit Mods => new(SongSelectHit.ModsAction, -1, new RectangleF(900f, 13f, 70f, 38f));

        private static Vector2 Centre(SongSelectHit hit) => new(hit.Rect.X + hit.Rect.Width / 2f, hit.Rect.Y + hit.Rect.Height / 2f);

        [Test]
        public void APressOnMoreOpensTheListAndAPickNamesItsTab()
        {
            var screen = Screen(More, Area, Choice(4, 66f), Choice(7, 102f));

            Assert.That(screen.PressModeMenu(Centre(More), out var none), Is.True);
            Assert.That((screen.IsModeMenuOpen, none?.Index), Is.EqualTo((true, (int?)null)));

            Assert.That(screen.PressModeMenu(Centre(Choice(7, 102f)), out var chosen), Is.True);
            Assert.That((screen.IsModeMenuOpen, chosen?.Index), Is.EqualTo((false, 7)));
        }

        [Test]
        public void APressElsewhereClosesTheListAndStillActs()
        {
            var screen = Screen(More, Area, Choice(4, 66f), Mods);
            screen.PressModeMenu(Centre(More), out _);

            Assert.That(screen.PressModeMenu(Centre(Mods), out var chosen), Is.False);
            Assert.That((screen.IsModeMenuOpen, chosen?.Index), Is.EqualTo((false, (int?)null)));
        }

        [Test]
        public void DownOnTheFocusedTabsOpensTheListAndEnterPicks()
        {
            var screen = Screen(More, Area, Choice(4, 66f), Choice(7, 102f));
            Assert.That(screen.HandleModeMenuKey(Key.Down, out _), Is.False, "the list has the focus, so Down is its");
            screen.SyncTopControls(3, 1, false);
            screen.SetFocus(SongSelectFocus.Tabs);

            Assert.That(screen.HandleModeMenuKey(Key.Down, out _), Is.True);
            Assert.That(screen.IsModeMenuOpen, Is.True);
            screen.HandleModeMenuKey(Key.Down, out _);
            screen.HandleModeMenuKey(Key.Down, out _);
            Assert.That(screen.HandleModeMenuKey(Key.Enter, out var chosen), Is.True);

            Assert.That((screen.IsModeMenuOpen, chosen?.Index), Is.EqualTo((false, 7)), "the highlight stops at the last row");
        }

        [Test]
        public void EscapeClosesTheListAndAnyOtherKeyClosesItAndActsAsUsual()
        {
            var screen = Screen(More, Area, Choice(4, 66f));
            screen.PressModeMenu(Centre(More), out _);
            Assert.That(screen.HandleModeMenuKey(Key.Escape, out _), Is.True);
            Assert.That(screen.IsModeMenuOpen, Is.False);

            screen.PressModeMenu(Centre(More), out _);
            Assert.That(screen.HandleModeMenuKey(Key.A, out _), Is.False);
            Assert.That(screen.IsModeMenuOpen, Is.False);
        }
    }
}
