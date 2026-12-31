using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Beatmaps.Filtering;
using OpenRT.Configuration;
using OpenRT.Gameplay.Mods;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.Rating;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;
using static OpenRT.Tests.SearchTestData;

namespace OpenRT.Tests
{
    /// <summary>
    /// End-to-end and unit coverage for the Song Select header speed control chip, keyboard shortcuts,
    /// scaled BPM/length readout vs unscaled search filtering, and debounced re-sort/preview audio updates.
    /// </summary>
    [TestFixture]
    public class SongSelectSpeedControlTests
    {
        private static readonly RectangleF SpeedChipRect = new(1420f, 13f, 146f, 38f);
        private static readonly RectangleF SpeedMinusRect = new(1422f, 15f, 30f, 34f);
        private static readonly RectangleF SpeedResetRect = new(1454f, 15f, 78f, 34f);
        private static readonly RectangleF SpeedPlusRect = new(1534f, 15f, 30f, 34f);
        private static readonly RectangleF ListRect = new(1000f, 200f, 800f, 700f);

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

        private static SongSelectHit[] SpeedHits() => new[]
        {
            new SongSelectHit(SongSelectHit.SpeedChipAreaAction, -1, SpeedChipRect),
            new SongSelectHit(SongSelectHit.SpeedDecreaseAction, -1, SpeedMinusRect),
            new SongSelectHit(SongSelectHit.SpeedResetAction, -1, SpeedResetRect),
            new SongSelectHit(SongSelectHit.SpeedIncreaseAction, -1, SpeedPlusRect),
            new SongSelectHit(SongSelectHit.ListAction, -1, ListRect)
        };

        // ---------------------------------------------------------------- scaling and debouncer math

        [Test]
        public void ScaleLengthSecondsAndScaleBpmScaleAccuratelyAcrossBounds()
        {
            Assert.Multiple(() =>
            {
                Assert.That(PlaybackSpeed.ScaleLengthSeconds(143, 1000), Is.EqualTo(143));
                Assert.That(PlaybackSpeed.ScaleLengthSeconds(143, 1150), Is.EqualTo(124));
                Assert.That(PlaybackSpeed.ScaleLengthSeconds(120, 500), Is.EqualTo(240));
                Assert.That(PlaybackSpeed.ScaleLengthSeconds(120, 2000), Is.EqualTo(60));
                Assert.That(PlaybackSpeed.ScaleLengthSeconds(1, 2000), Is.EqualTo(1));
                Assert.That(PlaybackSpeed.ScaleLengthSeconds(0, 1500), Is.EqualTo(0));
                Assert.That(PlaybackSpeed.ScaleLengthSeconds(-10, 1500), Is.EqualTo(0));

                Assert.That(PlaybackSpeed.ScaleBpm(192.0, 1000), Is.EqualTo(192.0));
                Assert.That(PlaybackSpeed.ScaleBpm(192.0, 1150), Is.EqualTo(220.8).Within(0.001));
                Assert.That(PlaybackSpeed.ScaleBpm(180.0, 500), Is.EqualTo(90.0).Within(0.001));
                Assert.That(PlaybackSpeed.ScaleBpm(180.0, 2000), Is.EqualTo(360.0).Within(0.001));
                Assert.That(PlaybackSpeed.ScaleBpm(0.0, 1500), Is.EqualTo(0.0));
                Assert.That(PlaybackSpeed.ScaleBpm(double.NaN, 1500), Is.EqualTo(0.0));
            });
        }

        [Test]
        public void PlaybackSpeedDebouncerCoalescesRapidStepsIntoSingleFireAfterDelay()
        {
            var debouncer = new PlaybackSpeedDebouncer(180.0);
            Assert.That(debouncer.IsPending, Is.False);
            Assert.That(debouncer.TryFire(1000.0), Is.False);

            debouncer.Schedule(1000.0);
            debouncer.Schedule(1060.0);
            debouncer.Schedule(1120.0);

            Assert.That(debouncer.IsPending, Is.True);
            Assert.That(debouncer.TryFire(1200.0), Is.False, "only 80 ms since last step");
            Assert.That(debouncer.TryFire(1299.0), Is.False, "still 1 ms short of 180 ms delay");
            Assert.That(debouncer.TryFire(1300.0), Is.True, "fires once after 180 ms quiet window");
            Assert.That(debouncer.IsPending, Is.False);
            Assert.That(debouncer.TryFire(1500.0), Is.False, "does not fire twice without a new step");

            debouncer.Schedule(2000.0);
            debouncer.Cancel();
            Assert.That(debouncer.IsPending, Is.False);
            Assert.That(debouncer.TryFire(3000.0), Is.False);
        }

        // ---------------------------------------------------------------- hit-testing, clicks, wheel, bounds

        [Test]
        public void SpeedChipSubControlsWinHitTestingOverChipContainerArea()
        {
            using var rig = new ScreenRig();
            rig.ShowSongSelectControls(SpeedHits(), Array.Empty<ChartListItem>());

            Assert.Multiple(() =>
            {
                Assert.That(rig.SongSelect.HitAt(ScreenRig.Centre(SpeedMinusRect))?.Hit.Action, Is.EqualTo(SongSelectHit.SpeedDecreaseAction));
                Assert.That(rig.SongSelect.HitAt(ScreenRig.Centre(SpeedResetRect))?.Hit.Action, Is.EqualTo(SongSelectHit.SpeedResetAction));
                Assert.That(rig.SongSelect.HitAt(ScreenRig.Centre(SpeedPlusRect))?.Hit.Action, Is.EqualTo(SongSelectHit.SpeedIncreaseAction));
                Assert.That(rig.SongSelect.HitAt(new Vector2(SpeedChipRect.X + 1f, SpeedChipRect.Y + 1f))?.Hit.Action, Is.EqualTo(SongSelectHit.SpeedChipAreaAction));
                Assert.That(rig.SongSelect.IsOverSpeedChip(ScreenRig.Centre(SpeedResetRect)), Is.True);
                Assert.That(rig.SongSelect.IsOverSpeedChip(new Vector2(1200f, 500f)), Is.False);
            });
        }

        [Test]
        public void SpeedChipClicksStepByPoint05OrPoint10WithShiftResetAndRespectBounds()
        {
            using var rig = new ScreenRig();
            rig.Charts.PopulateBeatmaps(rig.Sets);
            rig.ShowSongSelectControls(SpeedHits(), rig.Charts.Items);

            int Speed() => rig.Get<int>("playbackRatePermille");

            Assert.That(Speed(), Is.EqualTo(1000));

            rig.Click(SpeedPlusRect);
            Assert.That(Speed(), Is.EqualTo(1050));

            rig.Click(SpeedPlusRect, ModifierKeys.Shift);
            Assert.That(Speed(), Is.EqualTo(1150));

            rig.Click(SpeedMinusRect);
            Assert.That(Speed(), Is.EqualTo(1100));

            rig.Click(SpeedMinusRect, ModifierKeys.Shift);
            Assert.That(Speed(), Is.EqualTo(1000));

            rig.Click(SpeedPlusRect, ModifierKeys.Shift);
            Assert.That(Speed(), Is.EqualTo(1100));
            rig.Click(SpeedResetRect);
            Assert.That(Speed(), Is.EqualTo(1000));

            // Clicking speed controls never steals keyboard focus from the list so Enter still plays.
            Assert.That(rig.SongSelect.FocusedStop, Is.EqualTo(SongSelectFocus.List));

            // Clamp at lower bound (0.50x).
            for (int i = 0; i < 8; i++) rig.Click(SpeedMinusRect, ModifierKeys.Shift);
            Assert.That(Speed(), Is.EqualTo(PlaybackSpeed.MinPermille));
            rig.Click(SpeedMinusRect);
            Assert.That(Speed(), Is.EqualTo(PlaybackSpeed.MinPermille));

            // Clamp at upper bound (2.00x).
            for (int i = 0; i < 20; i++) rig.Click(SpeedPlusRect, ModifierKeys.Shift);
            Assert.That(Speed(), Is.EqualTo(PlaybackSpeed.MaxPermille));
            rig.Click(SpeedPlusRect);
            Assert.That(Speed(), Is.EqualTo(PlaybackSpeed.MaxPermille));
        }

        [Test]
        public void WheelOverSpeedChipStepsSpeedAndConsumesEventWithoutScrollingSongList()
        {
            using var rig = new ScreenRig();
            rig.Charts.PopulateBeatmaps(rig.Sets);
            rig.ShowSongSelectControls(SpeedHits(), rig.Charts.Items);

            var scroll = ScreenRig.Peek(rig.SongSelect, "scroll")!;
            float ScrollTarget() => (float)scroll.GetType().GetProperty("Target")!.GetValue(scroll)!;
            int Speed() => rig.Get<int>("playbackRatePermille");

            float beforeScroll = ScrollTarget();
            rig.Wheel(1f, ScreenRig.Centre(SpeedResetRect));
            Assert.That(Speed(), Is.EqualTo(1050));
            Assert.That(ScrollTarget(), Is.EqualTo(beforeScroll), "wheel over speed chip must not scroll the song list");

            rig.Wheel(1f, ScreenRig.Centre(SpeedChipRect), ModifierKeys.Shift);
            Assert.That(Speed(), Is.EqualTo(1150));
            Assert.That(ScrollTarget(), Is.EqualTo(beforeScroll));

            rig.Wheel(-1f, ScreenRig.Centre(SpeedMinusRect), ModifierKeys.Shift);
            Assert.That(Speed(), Is.EqualTo(1050));
            Assert.That(ScrollTarget(), Is.EqualTo(beforeScroll));
        }

        [Test]
        public void WheelOverSpeedChipIsBlockedByScoringPopoverPausedGameplaySidebarAndSidebarPopups()
        {
            using var rig = new ScreenRig();
            rig.Charts.PopulateBeatmaps(rig.Sets);
            rig.ShowSongSelectControls(SpeedHits(), rig.Charts.Items);
            int Speed() => rig.Get<int>("playbackRatePermille");

            // Open ScoringPopover blocks speed wheel.
            rig.Set("rulesetMenuOpen", true);
            rig.Wheel(1f, ScreenRig.Centre(SpeedResetRect));
            Assert.That(Speed(), Is.EqualTo(PlaybackSpeed.DefaultPermille));
            rig.Set("rulesetMenuOpen", false);

            // Settings sidebar open over paused Gameplay blocks speed wheel.
            rig.Screen = ScreenState.Gameplay;
            rig.Set("paused", true);
            rig.Set("settingsSidebarOpen", true);
            rig.Panel.Open();
            rig.Wheel(1f, ScreenRig.Centre(SpeedResetRect));
            Assert.That(Speed(), Is.EqualTo(PlaybackSpeed.DefaultPermille));

            // Back on Song Select with sidebar open: dropdown and colour picker block speed wheel.
            rig.Set("paused", false);
            rig.Screen = ScreenState.SongSelect;
            rig.Press(Key.Enter);
            Assert.That(rig.Panel.HasOpenDropdown, Is.True);
            rig.Wheel(1f, ScreenRig.Centre(SpeedResetRect));
            Assert.That(Speed(), Is.EqualTo(PlaybackSpeed.DefaultPermille));
            rig.Press(Key.Escape);
            Assert.That(rig.Panel.HasOpenDropdown, Is.False);

            rig.Panel.SelectSection(Texts.Settings.SectionMenuLook());
            rig.Panel.OpenColourPicker(Texts.Settings.BackdropColour());
            Assert.That(rig.Panel.HasColourPicker, Is.True);
            rig.Wheel(1f, ScreenRig.Centre(SpeedResetRect));
            Assert.That(Speed(), Is.EqualTo(PlaybackSpeed.DefaultPermille));
            rig.Panel.CloseColourPicker();

            // With no sub-popup open over Song Select, the header speed chip still responds beside the sidebar.
            rig.Wheel(1f, ScreenRig.Centre(SpeedResetRect));
            Assert.That(Speed(), Is.EqualTo(1050));
        }

        [Test]
        public void SamePumpRolloverTypingKeepsSearchCharactersAndLeavesSpeedAtNormal()
        {
            using var rig = new ScreenRig();
            var queue = rig.Get<InputEventQueue>("inputQueue");
            int Speed() => rig.Get<int>("playbackRatePermille");
            string Search() => rig.Get<string>("searchQuery");

            const double firstStamp = 2000.0;
            queue.EnqueueKey(Key.K, true, ModifierKeys.None, firstStamp);
            queue.EnqueueKey(Key.Minus, true, ModifierKeys.None, firstStamp);
            queue.EnqueueText('k', firstStamp);
            queue.EnqueueText('-', firstStamp);
            rig.Call("ProcessQueuedInput", firstStamp);

            Assert.That(Search(), Is.EqualTo("k-"));
            Assert.That(Speed(), Is.EqualTo(PlaybackSpeed.DefaultPermille));

            rig.Set("searchQuery", "");
            const double secondStamp = 2100.0;
            queue.EnqueueKey(Key.A, true, ModifierKeys.None, secondStamp);
            queue.EnqueueKey(Key.Plus, true, ModifierKeys.None, secondStamp);
            queue.EnqueueText('a', secondStamp);
            queue.EnqueueText('=', secondStamp);
            rig.Call("ProcessQueuedInput", secondStamp);

            Assert.That(Search(), Is.EqualTo("a="));
            Assert.That(Speed(), Is.EqualTo(PlaybackSpeed.DefaultPermille));
        }

        [Test]
        public void FocusedSpeedStopAdjustsWithLeftRightAndResetsWithEnterOrSpace()
        {
            using var rig = new ScreenRig();
            rig.SongSelect.SyncRail(true, RailDestination.Play);
            rig.SongSelect.SetFocus(SongSelectFocus.Speed);

            int Speed() => rig.Get<int>("playbackRatePermille");

            rig.Press(Key.Right);
            Assert.That(Speed(), Is.EqualTo(1050));

            rig.Press(Key.Right, ModifierKeys.Shift);
            Assert.That(Speed(), Is.EqualTo(1150));

            rig.Press(Key.Left);
            Assert.That(Speed(), Is.EqualTo(1100));

            rig.Press(Key.Enter);
            Assert.That(Speed(), Is.EqualTo(1000));

            rig.Press(Key.Left, ModifierKeys.Shift);
            Assert.That(Speed(), Is.EqualTo(900));

            rig.Press(Key.Space, text: ' ');
            Assert.That(Speed(), Is.EqualTo(1000));
            Assert.That(rig.Get<string>("searchQuery"), Is.Empty);
        }

        // ---------------------------------------------------------------- keyboard shortcuts, chord, search safety, debounce

        [Test]
        public void EndToEndKeyboardShortcutsChordResetSearchSafetyAndModalIsolation()
        {
            using var rig = new ScreenRig();
            int Speed() => rig.Get<int>("playbackRatePermille");
            string Search() => rig.Get<string>("searchQuery");

            // Empty search: '-' and '=' step speed and drop their characters.
            rig.Press(Key.Plus, text: '=');
            rig.Press(Key.Plus, ModifierKeys.Shift, text: '+');
            Assert.That((Speed(), Search()), Is.EqualTo((1150, "")));

            // Pressing '-' and '=' together within 50 ms resets to 1.00x.
            rig.Press(Key.Minus, text: '-', atMs: 5000.0);
            Assert.That(Speed(), Is.EqualTo(1100));
            rig.Press(Key.Plus, text: '=', atMs: 5030.0);
            Assert.That((Speed(), Search()), Is.EqualTo((1000, "")));

            // Non-empty search: plain '=' and '-' stay search text ("stars>=5").
            rig.Type("stars");
            rig.Press(Key.Period, ModifierKeys.Shift, text: '>');
            rig.Press(Key.Plus, text: '=');
            rig.Press(Key.Number5, text: '5');
            Assert.That((Speed(), Search()), Is.EqualTo((1000, "stars>=5")));

            // Ctrl+- / Ctrl+= / Ctrl+Shift+= / Ctrl+0 still work while search is non-empty.
            rig.Press(Key.Plus, ModifierKeys.Control | ModifierKeys.Shift);
            Assert.That((Speed(), Search()), Is.EqualTo((1100, "stars>=5")));

            rig.Press(Key.Number0, ModifierKeys.Control);
            Assert.That((Speed(), Search()), Is.EqualTo((1000, "stars>=5")));

            // While Mods modal is open, speed keys are ignored.
            rig.Mods.Open();
            rig.Press(Key.Plus, ModifierKeys.Control);
            Assert.That(Speed(), Is.EqualTo(1000));
            rig.Mods.Close();
        }

        [Test]
        public void RapidSpeedStepsUpdateVisibleRatingsImmediatelyAndDebounceResortAndPreviewAudio()
        {
            using var rig = new ScreenRig();
            rig.Charts.PopulateBeatmaps(rig.Sets);
            rig.Set("searchSort", SortMode.Rating);
            rig.Set("searchDueMs", double.NaN);

            var audio = rig.Get<AudioManager>("audioManager");
            AudioTrack? track = audio.IsInitialized ? audio.LoadMusic(rig.Sets[0]) : null;
            if (track != null)
            {
                track.SetRate(1.0, preservePitch: true);
                rig.Set("currentTrack", track);
            }

            var shownRatings = rig.Get<ShownRatings>("shownRatings");

            // Three rapid steps (40 ms apart) from 1.00x -> 1.15x.
            rig.Press(Key.Plus, text: '=', atMs: 2000.0);
            rig.Press(Key.Plus, text: '=', atMs: 2040.0);
            rig.Press(Key.Plus, text: '=', atMs: 2080.0);

            Assert.Multiple(() =>
            {
                Assert.That(rig.Get<int>("playbackRatePermille"), Is.EqualTo(1150));
                Assert.That(shownRatings.Rate, Is.EqualTo(1.15).Within(0.0001), "visible rows read updated rating immediately");
                Assert.That(double.IsNaN(rig.Get<double>("searchDueMs")), Is.True, "full-list re-sort is debounced during rapid steps");
                if (track != null)
                    Assert.That(track.Rate, Is.EqualTo(1.0).Within(0.0001), "preview music speed waits for debounce");
            });

            // Before 180 ms elapses after the last step (2080 + 179 = 2259), still pending.
            rig.Call("UpdateSpeedChangeDebounce", 2259.0);
            Assert.That(double.IsNaN(rig.Get<double>("searchDueMs")), Is.True);
            if (track != null)
                Assert.That(track.Rate, Is.EqualTo(1.0).Within(0.0001));

            // At 180 ms after the last step (2080 + 180 = 2260), a single debounced update fires.
            rig.Call("UpdateSpeedChangeDebounce", 2260.0);
            Assert.Multiple(() =>
            {
                Assert.That(double.IsNaN(rig.Get<double>("searchDueMs")), Is.False, "full-list re-sort is scheduled once after debounce");
                if (track != null)
                    Assert.That(track.Rate, Is.EqualTo(1.15).Within(0.0001), "preview music rate updates once after debounce");
            });
        }

        // ---------------------------------------------------------------- search filter invariance

        [Test]
        public void SearchFiltersForBpmAndLengthAlwaysMatchUnscaledBaseChartValues()
        {
            var library = new List<BeatmapSet>
            {
                With(Set("Slow Track", "Artist A", "mapper", "", bpm: 120), Diff("Normal", stars: 3.0, lengthMs: 180_000)),
                With(Set("Fast Track", "Artist B", "mapper", "", bpm: 192), Diff("Insane", stars: 5.0, lengthMs: 100_000))
            };

            // Regardless of RatingOf speed context, bpm>=180 and length<=120s match base values (Fast Track only).
            foreach (double rate in new[] { 0.50, 1.00, 1.50, 2.00 })
            {
                var context = new SearchContext { RatingOf = d => d.StarRating * Math.Pow(rate, 0.88) };
                var bpmMatches = ChartSearch.Run("bpm>=180", SortMode.Rating, library, context);
                var lengthMatches = ChartSearch.Run("length<=120s", SortMode.Rating, library, context);

                Assert.That(bpmMatches.Select(m => m.Set.Meta.SongName), Is.EqualTo(new[] { "Fast Track" }), $"rate={rate}");
                Assert.That(lengthMatches.Select(m => m.Set.Meta.SongName), Is.EqualTo(new[] { "Fast Track" }), $"rate={rate}");
            }
        }

        // ---------------------------------------------------------------- headless UI rendering and audit

        [TestCase(500, ThemeMode.Dark)]
        [TestCase(500, ThemeMode.Light)]
        [TestCase(1000, ThemeMode.Dark)]
        [TestCase(1000, ThemeMode.Light)]
        [TestCase(1150, ThemeMode.Dark)]
        [TestCase(1150, ThemeMode.Light)]
        [TestCase(2000, ThemeMode.Dark)]
        [TestCase(2000, ThemeMode.Light)]
        public void SpeedControlChipScaledStatsAndTooltipsPassUiAudits(int ratePermille, ThemeMode mode)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var charts = UiCapture.BuildVsrgSampleCharts();
            var baseView = MenuRailScenes.Build(charts, MenuRailScenes.FourModes);
            var selected = baseView.Selected!;
            var view = baseView with
            {
                PlaybackRatePermille = ratePermille,
                SpeedChipHovered = true
            };
            var ratingChips = new HashSet<string>(charts.Select(c => PreviewScreens.RatingChip(c.Rating)), StringComparer.Ordinal);

            var (_, theme) = canvas.ThemesFor(mode).First();
            IReadOnlyList<SongSelectHit> hits = Array.Empty<SongSelectHit>();
            var (audit, texts) = canvas.DrawAndRecord($"speed-chip-{ratePermille}-{mode}", r =>
                hits = PreviewScreens.SongSelect(r, theme, view, canvas.Images, UiCapture.Width, UiCapture.Height));

            Stage3UiAuditTests.AssertAuditClean(audit, ignoreContrast: f => ratingChips.Contains(f.Text));

            var drawnLines = texts.Select(t => t.Text).ToList();
            string expectedSpeed = PlaybackSpeed.Format(ratePermille);
            string expectedTip = ratePermille <= PlaybackSpeed.MinPermille
                ? Texts.Sidebar.SpeedMinimumTip(PlaybackSpeed.Format(PlaybackSpeed.MinPermille))
                : ratePermille >= PlaybackSpeed.MaxPermille
                    ? Texts.Sidebar.SpeedMaximumTip(PlaybackSpeed.Format(PlaybackSpeed.MaxPermille))
                    : !PlaybackSpeed.IsNormal(ratePermille)
                        ? Texts.Sidebar.SpeedResetTip(PlaybackSpeed.Format(PlaybackSpeed.DefaultPermille))
                        : Texts.Sidebar.SpeedStepTip();

            int scaledSeconds = PlaybackSpeed.ScaleLengthSeconds(selected.LengthSeconds, ratePermille);
            string scaledLengthText = $"{scaledSeconds / 60}:{scaledSeconds % 60:00}";
            string scaledBpmText = PlaybackSpeed.ScaleBpm(selected.Bpm, ratePermille).ToString("0", System.Globalization.CultureInfo.InvariantCulture);
            string baseLengthText = $"{selected.LengthSeconds / 60}:{selected.LengthSeconds % 60:00}";
            string baseBpmText = selected.Bpm.ToString("0", System.Globalization.CultureInfo.InvariantCulture);

            Assert.Multiple(() =>
            {
                Assert.That(hits.Any(h => h.Action == SongSelectHit.SpeedDecreaseAction), Is.True);
                Assert.That(hits.Any(h => h.Action == SongSelectHit.SpeedResetAction), Is.True);
                Assert.That(hits.Any(h => h.Action == SongSelectHit.SpeedIncreaseAction), Is.True);
                Assert.That(drawnLines, Does.Contain(expectedSpeed));
                Assert.That(drawnLines, Does.Contain(expectedTip));
                Assert.That(drawnLines, Does.Contain(scaledLengthText));
                Assert.That(drawnLines, Does.Contain(scaledBpmText));
                if (PlaybackSpeed.IsNormal(ratePermille))
                {
                    Assert.That(drawnLines, Does.Not.Contain(Texts.SongSelect.BaseValue(baseLengthText)));
                    Assert.That(drawnLines, Does.Not.Contain(Texts.SongSelect.BaseValue(baseBpmText)));
                }
                else
                {
                    Assert.That(drawnLines, Does.Contain(Texts.SongSelect.BaseValue(baseLengthText)));
                    Assert.That(drawnLines, Does.Contain(Texts.SongSelect.BaseValue(baseBpmText)));
                }
            });
        }
    }
}
