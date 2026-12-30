using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>Song select drawn with the menu rail and the header player, by the real renderer.</summary>
    [TestFixture]
    public class MenuRailUiTests
    {
        private static Stage3UiAuditTests.HeadlessCanvas? canvas;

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

        private static IReadOnlyList<PreviewChart> Charts => UiCapture.BuildVsrgSampleCharts();

        private static (IReadOnlyList<SongSelectHit> Hits, IReadOnlyList<UiTextRecord> Texts) Draw(SongSelectView view)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var theme = PreviewTheme.For(canvas.Shipped, new UiPreferences { Mode = ThemeMode.Light });
            IReadOnlyList<SongSelectHit> hits = Array.Empty<SongSelectHit>();
            var (_, texts) = canvas.DrawAndRecord("menu-rail", r =>
                hits = PreviewScreens.SongSelect(r, theme, view, canvas.Images, UiCapture.Width, UiCapture.Height));
            return (hits, texts);
        }

        private static bool InHeader(SongSelectHit hit) => hit.Action is SongSelectHit.TabAction or SongSelectHit.ModeMoreAction
            or SongSelectHit.RulesetAction or SongSelectHit.SpeedDecreaseAction or SongSelectHit.SpeedResetAction
            or SongSelectHit.SpeedIncreaseAction or SongSelectHit.ModsAction or SongSelectHit.UserPillAction
            or SongSelectHit.PreviousSongAction or SongSelectHit.PlayPauseAction or SongSelectHit.NextSongAction or SongSelectHit.SeekAction;

        [TestCase(false, 1, null)]
        [TestCase(true, 1, null)]
        [TestCase(true, 7, null)]
        [TestCase(true, 11, MenuRailScenes.LongTitle)]
        public void TheHeaderControlsStayBesideTheRailAndApartFromOneAnother(bool twelve, int active, string? title)
        {
            var view = MenuRailScenes.Build(Charts, twelve ? MenuRailScenes.TwelveModes : MenuRailScenes.FourModes, active, title: title);

            var (hits, _) = Draw(view);

            var header = hits.Where(InHeader).ToList();
            Assert.That(header.Select(h => h.Action), Does.Contain(SongSelectHit.SeekAction), "the full player is there");
            Assert.That(header.Where(h => h.Action == SongSelectHit.TabAction).Select(h => h.Index), Does.Contain(active));
            Assert.Multiple(() =>
            {
                foreach (var hit in header)
                {
                    Assert.That(hit.Rect.X, Is.GreaterThanOrEqualTo(MenuRail.Width), hit.Action);
                    Assert.That(hit.Rect.Right, Is.LessThanOrEqualTo(1920f), hit.Action);
                    Assert.That(hit.Rect.Bottom, Is.LessThanOrEqualTo(PreviewScreens.PersistentHeaderHeight), hit.Action);
                }
                // The seek bar's click area runs under the play buttons' row by design, so the player counts as one control.
                var controls = header.Where(h => !h.Action.StartsWith("player-", StringComparison.Ordinal)).Select(h => h.Rect).ToList();
                var player = header.Where(h => h.Action.StartsWith("player-", StringComparison.Ordinal)).Select(h => h.Rect).ToList();
                controls.Add(new RectangleF(player.Min(r => r.X), player.Min(r => r.Y), player.Max(r => r.Right) - player.Min(r => r.X), player.Max(r => r.Bottom) - player.Min(r => r.Y)));
                controls = controls.OrderBy(r => r.X).ToList();
                for (int i = 1; i < controls.Count; i++)
                    Assert.That(controls[i].X, Is.GreaterThanOrEqualTo(controls[i - 1].Right), $"control at {controls[i].X} overlaps the one before");
                foreach (var hit in hits.Where(h => h.Action != SongSelectHit.RailAction))
                    Assert.That(hit.Rect.X, Is.GreaterThanOrEqualTo(MenuRail.Width), $"{hit.Action} lies under the rail");
            });
        }

        [Test]
        public void TwelveModesShowThreeTabsAndListTheOthersWithTheirSongs()
        {
            var view = MenuRailScenes.Build(Charts, MenuRailScenes.TwelveModes) with { ModeMenuOpen = true };

            var (hits, texts) = Draw(view);

            Assert.That(hits.Where(h => h.Action == SongSelectHit.TabAction).Select(h => h.Index), Is.EqualTo(new[] { 0, 1, 4 }));
            Assert.That(hits.Count(h => h.Action == SongSelectHit.ModeMoreAction), Is.EqualTo(1));
            // A row for each mode behind More, and one for each layout of a mode with several.
            Assert.That(hits.Where(h => h.Action == SongSelectHit.ModeChoiceAction).Select(h => h.Index),
                Is.EqualTo(new[] { 2, 3, 3, 5, 5, 5, 6, 7, 7, 8, 8, 8, 9, 9, 10, 10, 10, 11, 11 }));
            var lines = texts.Select(t => t.Text).ToList();
            Assert.That(lines, Does.Contain(Texts.Sidebar.ShowOtherModes()));
            Assert.That(lines, Does.Contain(Texts.Common.SongCount(1)));
            Assert.That(lines, Does.Contain(Texts.Common.SongCount(1371)));
        }

        [Test]
        public void FourModesHaveNoMoreTab()
        {
            var (hits, _) = Draw(MenuRailScenes.Build(Charts, MenuRailScenes.FourModes));

            Assert.That(hits.Count(h => h.Action == SongSelectHit.TabAction), Is.EqualTo(4));
            Assert.That(hits.Any(h => h.Action == SongSelectHit.ModeMoreAction), Is.False);
        }

        [Test]
        public void TheRailStandsForTheBrandNameAndTheSettingsButton()
        {
            var (hits, texts) = Draw(MenuRailScenes.Build(Charts, MenuRailScenes.FourModes));

            Assert.That(hits.Where(h => h.Action == SongSelectHit.RailAction).Select(h => h.Index), Is.EqualTo(new[] { 0, 1, 2, 3, 4, 5, 6 }));
            Assert.That(hits.Any(h => h.Action == SongSelectHit.SettingsAction), Is.False);
            Assert.That(texts.Select(t => t.Text), Does.Not.Contain("OpenRT"));
            foreach (var entry in MenuRail.Entries)
                Assert.That(texts.Select(t => t.Text), Does.Contain(entry.Label));
        }

        [Test]
        public void TheSentenceOfAnEmptyLibraryIsShownInFullForEveryMode()
        {
            foreach (var mode in new[] { KeymodeKey.Typing, KeymodeKey.Vsrg(4), KeymodeKey.Vsrg(8, 1UL), KeymodeKey.Vsrg(18) })
            {
                string message = SongSelectKeymodeTabs.EmptyLibraryMessage(mode);
                var view = MenuRailScenes.NoSong(Charts) with
                {
                    EmptyHeading = SongSelectKeymodeTabs.EmptyLibraryHeading(mode),
                    EmptyMessage = message
                };

                var (_, texts) = Draw(view);

                Assert.That(texts.Select(t => t.Text), Does.Contain(message), mode.Label);
            }
        }

        [Test]
        public void TheButtonsOfAnEmptyLibraryCarryTheirWords()
        {
            var (_, texts) = Draw(MenuRailScenes.NoSong(Charts));

            Assert.That(texts.Select(t => t.Text), Does.Contain(Texts.Common.OpenFolder()).And.Contain(Texts.SongSelect.AddFolder()));
        }

        [Test]
        public void WithoutAnySongTheHeaderHasNoPlayer()
        {
            var (hits, texts) = Draw(MenuRailScenes.NoSong(Charts));

            Assert.That(hits.Where(h => h.Action.StartsWith("player-", StringComparison.Ordinal)), Is.Empty);
            Assert.That(texts.Select(t => t.Text), Does.Not.Contain(Texts.Sidebar.PlayerEmpty()));
        }

        [Test]
        public void ASongThatCannotPlayLeavesTheWayPastIt()
        {
            var view = MenuRailScenes.Build(Charts, MenuRailScenes.FourModes) with
            {
                Player = new NowPlaying("", "", 0, 0, MusicPlayerState.NothingToPlay, CanPrevious: true, CanNext: true)
            };

            var (hits, texts) = Draw(view);

            Assert.That(hits.Where(h => h.Action.StartsWith("player-", StringComparison.Ordinal)).Select(h => h.Action),
                Is.EqualTo(new[] { SongSelectHit.PreviousSongAction, SongSelectHit.NextSongAction }));
            Assert.That(texts.Select(t => t.Text), Does.Contain(Texts.Sidebar.PlayerEmpty()));
        }

        [TestCase(ThemeMode.Light, MenuRailStyle.IconsAndLabels)]
        [TestCase(ThemeMode.Dark, MenuRailStyle.IconsAndLabels)]
        [TestCase(ThemeMode.Light, MenuRailStyle.IconsOnly)]
        [TestCase(ThemeMode.Dark, MenuRailStyle.IconsOnly)]
        public void TheRailTheTooltipAndTheMoreListPassUiAuditsInEveryAccent(ThemeMode mode, MenuRailStyle style)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var view = MenuRailScenes.Build(Charts, MenuRailScenes.TwelveModes, style: style) with
            {
                ModeMenuOpen = true,
                ModeMenuHighlight = 0,
                RailTooltip = style == MenuRailStyle.IconsOnly ? MenuRail.IndexOf(RailDestination.Rulesets) : -1
            };
            var ratingChips = new HashSet<string>(Charts.Select(c => PreviewScreens.RatingChip(c.Rating)), StringComparer.Ordinal);

            foreach (var (accent, theme) in canvas.ThemesFor(mode))
            {
                var audit = canvas.DrawAndAudit($"menu-rail-{style}-{mode}-{accent}", r =>
                    PreviewScreens.SongSelect(r, theme, view, canvas.Images, UiCapture.Width, UiCapture.Height));

                // The list covers parts of the panels under it, so only what is drawn whole is held to the cut-text rule.
                Stage3UiAuditTests.AssertAuditClean(audit, ignoreContrast: f => ratingChips.Contains(f.Text));
            }
        }

        // ---------------------------------------------------------------- the screen's own tooltip and focus order

        private static SongSelectInput EmptyInput(MenuRailStyle style) => new(
            Array.Empty<ChartListItem>(), -1, null, LibraryState.Empty, null, Array.Empty<string>(), "", "Search", "Title",
            "Nothing here yet.", new[] { "Open folder" }, null, Array.Empty<(string, string)>(), "",
            ShowPersistentHeader: true, RailStyle: style);

        private static IReadOnlyList<string> DrawScreen(SongSelectScreen screen, MenuRailStyle style)
        {
            var theme = PreviewTheme.For(canvas!.Shipped, new UiPreferences { Mode = ThemeMode.Light });
            var (_, texts) = canvas.DrawAndRecord("menu-rail-screen", r => screen.Draw(r, theme, canvas.Images, EmptyInput(style)));
            return texts.Select(t => t.Text).ToList();
        }

        [Test]
        public void IconsAloneNameTheEntryUnderThePointerOrTheKeyboard()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var screen = new SongSelectScreen(Path.GetTempPath()) { SynchronousArt = true };
            Assert.That(DrawScreen(screen, MenuRailStyle.IconsOnly), Does.Not.Contain(Texts.Sidebar.AddFiles()));

            var import = MenuRail.EntryRect(MenuRail.IndexOf(RailDestination.Import), MenuRailStyle.IconsOnly, 1080f);
            screen.PointerMoved(new Vector2(import.X + 10f, import.Y + 10f), 0);
            Assert.That(DrawScreen(screen, MenuRailStyle.IconsOnly), Does.Contain(Texts.Sidebar.AddFiles()));

            screen.ClearHover();
            screen.SetFocus(SongSelectFocus.Rail);
            screen.Visibility.NoteKey(Key.Down);
            screen.MoveRail(1);
            var named = DrawScreen(screen, MenuRailStyle.IconsOnly);
            Assert.That(named, Does.Contain(Texts.Sidebar.OpenMusic()));
            Assert.That(named, Does.Not.Contain(Texts.Sidebar.AddFiles()));
        }

        [Test]
        public void ADrawnRailJoinsTheTabOrderAndIsClickable()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var screen = new SongSelectScreen(Path.GetTempPath()) { SynchronousArt = true };

            DrawScreen(screen, MenuRailStyle.IconsAndLabels);
            screen.MoveFocus(1);

            Assert.That(screen.FocusedStop, Is.EqualTo(SongSelectFocus.Rail));
            int settings = MenuRail.IndexOf(RailDestination.Settings);
            var button = MenuRail.EntryRect(settings, MenuRailStyle.IconsAndLabels, 1080f);
            var hit = screen.HitAt(new Vector2(button.X + 5f, button.Y + 5f));
            Assert.That((hit?.Hit.Action, hit?.Hit.Index), Is.EqualTo((SongSelectHit.RailAction, settings)));
        }
    }
}
