using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Formats;
using OpenRT.Gameplay.Mods;
using OpenRT.Graphics;
using OpenRT.Localization;
using OpenRT.Storage;
using OpenRT.Tests.Localization;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// End-to-end, interaction, and headless audit coverage for filtering Song Select local scores
    /// by chosen playback speed and toggling to all speeds ranked by Rhythm Score.
    /// </summary>
    [TestFixture]
    public sealed class SongSelectScoreSpeedTests
    {
        private const string LocalProfileId = "0123456789abcdef0123456789abcdef";
        private const string ForeignProfileId = "fedcba9876543210fedcba9876543210";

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

        private static PlayRecord MakePlay(
            string name,
            string chartHash,
            int ratePermille,
            long score,
            int accE5,
            double? rhythmScore,
            string profileId = LocalProfileId,
            string mods = "",
            string sourceFileSha256 = "",
            string sourceChart = "") => new()
        {
            ReplayPath = $"Replays/2026-12/{name}.ortr",
            ReplaySha256 = name.PadRight(64, 'a')[..64],
            ChartHash = chartHash,
            SourceFileSha256 = sourceFileSha256,
            SourceChart = sourceChart,
            ProfileId = profileId,
            PlayedAtUtc = "2026-12-29T12:00:00Z",
            Ruleset = (int)OrtrReplay.RulesetOpenRt,
            Score = score,
            Accuracy = accE5 / 100_000.0,
            AccuracyE5 = accE5,
            MaxCombo = 300,
            Grade = "S",
            JudgeLevel = 7,
            RatePermille = ratePermille,
            Mods = mods,
            RhythmScore = rhythmScore,
            R7Version = R7Evaluator.Version,
            R7Score = score,
            R7Accuracy = accE5 / 100_000.0,
            R7AccuracyE5 = accE5,
            R7Grade = "S"
        };

        private static SongSelectInput LoadScores(ScreenRig rig)
        {
            SongSelectInput input = null!;
            HangGuard.Until(() =>
            {
                input = (SongSelectInput)rig.Call("SongSelectInputNow")!;
                return input.ScoreState != ScoreListState.Loading;
            }, "Song Select scores to finish loading off-thread");
            return input;
        }

        private static void SelectFirstChart(ScreenRig rig)
        {
            var tabs = rig.Get<SongSelectKeymodeTabs>("keymodeTabs");
            tabs.Rebuild(rig.Sets);
            tabs.SelectKeymode(KeymodeKey.Vsrg(4));
            rig.Call("PublishKeymodeTabSnapshot");
            rig.Charts.PopulateBeatmaps(rig.Sets);
            rig.Set("highlighted", rig.Charts.Items[0]);
        }

        [Test]
        public void DefaultModeFiltersByChosenSpeedAndRefreshesOnSpeedStep()
        {
            using var rig = new ScreenRig();
            rig.Skins.PlayerProfileId.Value = LocalProfileId;
            rig.Skins.PlayerName.Value = "Nova";
            SelectFirstChart(rig);
            var selected = rig.Charts.Items[0];
            string hash = selected.Difficulty.ChartHash!;

            var store = rig.Get<PlayStore>("playStore");
            store.UpsertAsync(MakePlay("slow50", hash, 500, 1_000_000, 100_000_00, 11.5)).GetAwaiter().GetResult();
            store.UpsertAsync(MakePlay("normal100", hash, 1000, 950_000, 98_500_00, 22.0)).GetAwaiter().GetResult();
            store.UpsertAsync(MakePlay("fast125", hash, 1250, 920_000, 96_000_00, 29.5, mods: "hidden")).GetAwaiter().GetResult();
            store.UpsertAsync(MakePlay("unrated150", hash, 1500, 900_000, 94_000_00, null)).GetAwaiter().GetResult();

            // Default 1.00x shows only the 1.00x play; 0.50x 100% play never outranks it.
            var at100 = LoadScores(rig);
            Assert.Multiple(() =>
            {
                Assert.That(at100.AllSpeedsScores, Is.False);
                Assert.That(at100.ScoreState, Is.EqualTo(ScoreListState.Ready));
                Assert.That(at100.Scores!.Select(s => s.ReplayPath), Is.EqualTo(new[] { "Replays/2026-12/normal100.ortr" }));
                Assert.That(at100.Scores![0].Mods, Is.EqualTo(""));
            });

            // Stepping speed to 1.25x refreshes asynchronously to 1.25x plays.
            rig.Call("SetPlaybackRatePermille", 1250, false, double.NaN);
            var at125 = LoadScores(rig);
            Assert.Multiple(() =>
            {
                Assert.That(at125.ScoreState, Is.EqualTo(ScoreListState.Ready));
                Assert.That(at125.Scores!.Select(s => s.ReplayPath), Is.EqualTo(new[] { "Replays/2026-12/fast125.ortr" }));
                Assert.That(at125.Scores![0].Mods, Does.Contain(PlaybackSpeed.Format(1250)));
            });

            // Stepping to a speed with no saved plays yields an empty state.
            rig.Call("SetPlaybackRatePermille", 1750, false, double.NaN);
            var at175 = LoadScores(rig);
            Assert.Multiple(() =>
            {
                Assert.That(at175.ScoreState, Is.EqualTo(ScoreListState.Empty));
                Assert.That(at175.Scores, Is.Empty);
            });
        }

        [Test]
        public void AllSpeedsOrdersByRhythmScoreWithNullLastUnifiedSpeedBadgesProfileOwnershipAndEarlierReadings()
        {
            using var rig = new ScreenRig();
            rig.Skins.PlayerProfileId.Value = LocalProfileId;
            rig.Skins.PlayerName.Value = "Nova";
            SelectFirstChart(rig);
            var selected = rig.Charts.Items[0];
            selected.Difficulty.SourceFileSha256 = new string('s', 64);
            selected.Difficulty.SourceChart = "Normal";
            string hash = selected.Difficulty.ChartHash!;
            string earlierHash = new string('e', 64);

            var store = rig.Get<PlayStore>("playStore");
            store.UpsertAsync(MakePlay("slow50", hash, 500, 1_000_000, 100_000_00, 12.0, profileId: ForeignProfileId)).GetAwaiter().GetResult();
            store.UpsertAsync(MakePlay("normal100", hash, 1000, 950_000, 98_500_00, 22.0, profileId: LocalProfileId)).GetAwaiter().GetResult();
            store.UpsertAsync(MakePlay("fast125", hash, 1250, 920_000, 96_000_00, 29.5, profileId: LocalProfileId, mods: "hidden")).GetAwaiter().GetResult();
            store.UpsertAsync(MakePlay("earlier100", earlierHash, 1000, 910_000, 95_000_00, 18.0, profileId: LocalProfileId,
                sourceFileSha256: selected.Difficulty.SourceFileSha256, sourceChart: selected.Difficulty.SourceChart)).GetAwaiter().GetResult();
            store.UpsertAsync(MakePlay("unrated150", hash, 1500, 900_000, 94_000_00, null, profileId: ForeignProfileId)).GetAwaiter().GetResult();

            // At 1.00x chosen speed, both the current 1.00x play and the earlier-reading 1.00x play appear.
            var at100 = LoadScores(rig);
            Assert.That(at100.Scores!.Select(s => (s.ReplayPath, s.IsEarlierReading, s.IsOwnPlay)), Is.EqualTo(new[]
            {
                ("Replays/2026-12/normal100.ortr", false, true),
                ("Replays/2026-12/earlier100.ortr", true, true)
            }));

            // Switch to All speeds: ordered by Rhythm Score DESC, null RS last, every row shows unified 0.00x speed.
            rig.SongSelect.SelectScoreSpeedScope(allSpeeds: true);
            var all = LoadScores(rig);
            Assert.Multiple(() =>
            {
                Assert.That(all.AllSpeedsScores, Is.True);
                Assert.That(all.ScoreState, Is.EqualTo(ScoreListState.Ready));
                Assert.That(all.Scores!.Select(s => s.ReplayPath), Is.EqualTo(new[]
                {
                    "Replays/2026-12/fast125.ortr",
                    "Replays/2026-12/normal100.ortr",
                    "Replays/2026-12/earlier100.ortr",
                    "Replays/2026-12/slow50.ortr",
                    "Replays/2026-12/unrated150.ortr"
                }));
                Assert.That(all.Scores![0].Mods, Is.EqualTo($"{Texts.Mods.FadingNotesBadge()} {PlaybackSpeed.Format(1250)}"));
                Assert.That(all.Scores![1].Mods, Is.EqualTo(PlaybackSpeed.Format(1000)));
                Assert.That(all.Scores![2].Mods, Is.EqualTo(PlaybackSpeed.Format(1000)));
                Assert.That(all.Scores![2].IsEarlierReading, Is.True);
                Assert.That(all.Scores![3].Mods, Is.EqualTo(PlaybackSpeed.Format(500)));
                Assert.That(all.Scores![3].IsOwnPlay, Is.False);
                Assert.That(all.Scores![3].PlayerName, Is.EqualTo(Texts.Common.OtherPlayer()));
                Assert.That(all.Scores![4].Mods, Is.EqualTo(PlaybackSpeed.Format(1500)));
            });

            // Selecting row 0 opens Results for the 1.25x top Rhythm Score play.
            rig.SongSelect.SyncScores(all.Scores, all.ScoreState, r7Mode: false, chartKey: all.ScoreChartKey,
                allSpeeds: true, showSpeedScope: true, ratePermille: 1000);
            Assert.That(rig.SongSelect.SelectScore(0), Is.True);
            Assert.That(rig.Screen, Is.EqualTo(ScreenState.Results));
            Assert.That(rig.Get<PlayResult>("playResult").Score, Is.EqualTo(920_000));
        }

        [Test]
        public void ClickingHeaderToggleEmptyButtonAndKeyboardScoreScopeSwitchCleanly()
        {
            using var rig = new ScreenRig();
            rig.Charts.PopulateBeatmaps(rig.Sets);
            var selected = rig.Charts.Items[0];
            rig.Set("highlighted", selected);

            var scopeSpeedRect = new RectangleF(620f, 664f, 66f, 28f);
            var scopeAllRect = new RectangleF(688f, 664f, 96f, 28f);
            var showAllEmptyRect = new RectangleF(320f, 790f, 180f, 38f);
            var scoresArea = new RectangleF(40f, 700f, 900f, 260f);

            rig.SongSelect.SyncScores(Array.Empty<ScoreRow>(), ScoreListState.Empty, r7Mode: false, chartKey: "c1",
                viewportHeight: 260f, hasLibrary: true, allSpeeds: false, showSpeedScope: true, ratePermille: 1250);
            rig.ShowSongSelectControls(new[]
            {
                new SongSelectHit(SongSelectHit.ScoresAreaAction, -1, scoresArea),
                new SongSelectHit(SongSelectHit.ScoreScopeSpeedAction, -1, scopeSpeedRect),
                new SongSelectHit(SongSelectHit.ScoreScopeAllAction, -1, scopeAllRect),
                new SongSelectHit(SongSelectHit.ScoreShowAllSpeedsAction, -1, showAllEmptyRect)
            }, rig.Charts.Items);

            // Hit-testing resolves controls above ScoresArea, and wheel containment covers them all.
            Assert.Multiple(() =>
            {
                Assert.That(rig.SongSelect.HitAt(ScreenRig.Centre(scopeSpeedRect))?.Hit.Action, Is.EqualTo(SongSelectHit.ScoreScopeSpeedAction));
                Assert.That(rig.SongSelect.HitAt(ScreenRig.Centre(scopeAllRect))?.Hit.Action, Is.EqualTo(SongSelectHit.ScoreScopeAllAction));
                Assert.That(rig.SongSelect.HitAt(ScreenRig.Centre(showAllEmptyRect))?.Hit.Action, Is.EqualTo(SongSelectHit.ScoreShowAllSpeedsAction));
                Assert.That(rig.SongSelect.IsOverScores(ScreenRig.Centre(scopeAllRect)), Is.True);
                Assert.That(rig.SongSelect.IsOverScores(ScreenRig.Centre(showAllEmptyRect)), Is.True);
            });

            // Clicking the empty-state "Show all speeds" button switches to All speeds and focuses ScoreScope.
            rig.Click(showAllEmptyRect);
            Assert.That(rig.Get<bool>("allSpeedsScores"), Is.True);
            Assert.That(rig.SongSelect.AllSpeedsScores, Is.True);
            Assert.That(rig.SongSelect.FocusedStop, Is.EqualTo(SongSelectFocus.ScoreScope));

            // Clicking the speed segment switches back to chosen speed.
            rig.Click(scopeSpeedRect);
            Assert.That(rig.Get<bool>("allSpeedsScores"), Is.False);
            Assert.That(rig.SongSelect.AllSpeedsScores, Is.False);

            // Keyboard Left/Right and Enter/Space control ScoreScope when focused.
            rig.SongSelect.SetFocus(SongSelectFocus.ScoreScope);
            rig.Press(Key.Right);
            Assert.That(rig.Get<bool>("allSpeedsScores"), Is.True);
            rig.Press(Key.Left);
            Assert.That(rig.Get<bool>("allSpeedsScores"), Is.False);
            rig.Press(Key.Enter);
            Assert.That(rig.Get<bool>("allSpeedsScores"), Is.True);
            rig.Press(Key.Space, text: ' ');
            Assert.That(rig.Get<bool>("allSpeedsScores"), Is.False);
            Assert.That(rig.Get<string>("searchQuery"), Is.Empty);

            // When library becomes empty, ScoreScope focus demotes cleanly back to List.
            rig.SongSelect.SyncScores(Array.Empty<ScoreRow>(), ScoreListState.Empty, r7Mode: false, chartKey: null,
                viewportHeight: 260f, hasLibrary: false, allSpeeds: false, showSpeedScope: false, ratePermille: 1250);
            Assert.That(rig.SongSelect.FocusedStop, Is.EqualTo(SongSelectFocus.List));
        }

        [TestCase(1000, false, true, ThemeMode.Light)]
        [TestCase(1250, false, false, ThemeMode.Light)]
        [TestCase(1250, false, false, ThemeMode.Dark)]
        [TestCase(1250, true, true, ThemeMode.Light)]
        [TestCase(1250, true, true, ThemeMode.Dark)]
        [TestCase(1250, true, false, ThemeMode.Dark)]
        public void ScoresHeaderToggleEmptyStateAndAllSpeedsRowsPassUiAuditsWithZeroOverlap(
            int ratePermille, bool allSpeeds, bool populated, ThemeMode mode)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var charts = UiCapture.BuildVsrgSampleCharts();
            var now = new DateTimeOffset(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
            ScoreRow[] rows = populated
                ? new[]
                {
                    Game.ProjectScoreRow(MakePlay("a", "h", 1250, 960_000, 98_400_00, 31.2), false, now, LocalProfileId, "Nova", alwaysShowSpeed: allSpeeds),
                    Game.ProjectScoreRow(MakePlay("b", "h", 1000, 940_000, 97_200_00, 24.5, ForeignProfileId), false, now, LocalProfileId, "Nova", alwaysShowSpeed: allSpeeds),
                    Game.ProjectScoreRow(MakePlay("c", "old", 750, 910_000, 95_100_00, 14.0), false, now, LocalProfileId, "Nova", isEarlierReading: true, alwaysShowSpeed: allSpeeds)
                }
                : Array.Empty<ScoreRow>();

            var baseView = MenuRailScenes.Build(charts, MenuRailScenes.FourModes);
            var view = baseView with
            {
                Scores = rows,
                ScoreState = populated ? ScoreListState.Ready : ScoreListState.Empty,
                PlaybackRatePermille = ratePermille,
                AllSpeedsScores = allSpeeds
            };
            var ratingChips = new HashSet<string>(charts.Select(c => PreviewScreens.RatingChip(c.Rating)), StringComparer.Ordinal);
            var (_, theme) = canvas.ThemesFor(mode).First();

            IReadOnlyList<SongSelectHit> hits = Array.Empty<SongSelectHit>();
            var (audit, texts) = canvas.DrawAndRecord($"score-speed-{ratePermille}-{allSpeeds}-{populated}-{mode}", r =>
                hits = PreviewScreens.SongSelect(r, theme, view, canvas.Images, UiCapture.Width, UiCapture.Height));

            Stage3UiAuditTests.AssertAuditClean(audit, ignoreContrast: f => ratingChips.Contains(f.Text));

            var speedHit = hits.Single(h => h.Action == SongSelectHit.ScoreScopeSpeedAction);
            var allHit = hits.Single(h => h.Action == SongSelectHit.ScoreScopeAllAction);
            Assert.That(speedHit.Rect.Right, Is.LessThanOrEqualTo(allHit.Rect.X), "speed and All speeds segments must not overlap");

            var drawn = texts.Select(t => t.Text).ToList();
            string expectedSpeed = PlaybackSpeed.Format(ratePermille);
            Assert.That(drawn, Does.Contain(expectedSpeed));
            Assert.That(drawn, Does.Contain(Texts.SongSelect.ScoresAllSpeeds()));

            if (populated)
            {
                var playedHit = hits.Single(h => h.Action == SongSelectHit.ScoreModePlayedAction);
                var r7Hit = hits.Single(h => h.Action == SongSelectHit.ScoreModeR7Action);
                Assert.That(allHit.Rect.Right, Is.LessThan(playedHit.Rect.X), "speed scope toggle sits cleanly left of Played | R7");
                Assert.That(playedHit.Rect.Right, Is.LessThanOrEqualTo(r7Hit.Rect.X));
                if (allSpeeds)
                {
                    Assert.That(drawn, Does.Contain(PlaybackSpeed.Format(1250)));
                    Assert.That(drawn, Does.Contain(PlaybackSpeed.Format(1000)));
                    Assert.That(drawn, Does.Contain(PlaybackSpeed.Format(750)));
                }
            }
            else if (!allSpeeds)
            {
                Assert.That(drawn, Does.Contain(Texts.SongSelect.ScoresEmptyAtSpeed(expectedSpeed)));
                Assert.That(drawn, Does.Contain(Texts.SongSelect.ShowAllSpeeds()));
                var emptyBtn = hits.Single(h => h.Action == SongSelectHit.ScoreShowAllSpeedsAction);
                Assert.That(emptyBtn.Rect.Y, Is.GreaterThan(speedHit.Rect.Bottom));
            }
            else
            {
                Assert.That(drawn, Does.Contain(Texts.SongSelect.ScoresEmpty()));
                Assert.That(hits.Any(h => h.Action == SongSelectHit.ScoreShowAllSpeedsAction), Is.False);
            }
        }

        [Test]
        public void ScoreSpeedLabelsAndEmptyMessagesComeFromFluentFiles()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var charts = UiCapture.BuildVsrgSampleCharts();
            var view = MenuRailScenes.Build(charts, MenuRailScenes.FourModes) with
            {
                Scores = Array.Empty<ScoreRow>(),
                ScoreState = ScoreListState.Empty,
                PlaybackRatePermille = 1250,
                AllSpeedsScores = false
            };

            using var folder = new TextFolder();
            folder.Write("en", "song-select",
                "song-select-scores-all-speeds = Every pace\n" +
                "song-select-scores-empty-at-speed = Nothing at { $speed }\n" +
                "song-select-show-all-speeds = View every pace\n");
            using var used = TextStore.Use(TextSet.Read(folder.Path, TextSet.English, _ => { }, FluentFiles.ReadBuiltIn()));

            var (_, theme) = canvas.ThemesFor(ThemeMode.Light).First();
            var texts = canvas.DrawAndRecord("score-speed-words", r =>
                PreviewScreens.SongSelect(r, theme, view, canvas.Images, UiCapture.Width, UiCapture.Height))
                .Texts.Select(t => t.Text).ToList();

            Assert.Multiple(() =>
            {
                Assert.That(texts, Does.Contain("Every pace"));
                Assert.That(texts, Does.Contain($"Nothing at {PlaybackSpeed.Format(1250)}"));
                Assert.That(texts, Does.Contain("View every pace"));
            });
        }

        [Test]
        public void StaleCacheFromPreviousSpeedDoesNotOpenResultsAndAllSpeedsStaysCachedAcrossSpeedSteps()
        {
            using var rig = new ScreenRig();
            rig.Skins.PlayerProfileId.Value = LocalProfileId;
            rig.Skins.PlayerName.Value = "Nova";
            SelectFirstChart(rig);
            string hash = rig.Charts.Items[0].Difficulty.ChartHash!;

            var store = rig.Get<PlayStore>("playStore");
            store.UpsertAsync(MakePlay("normal100", hash, 1000, 950_000, 98_500_00, 22.0)).GetAwaiter().GetResult();
            store.UpsertAsync(MakePlay("fast125", hash, 1250, 920_000, 96_000_00, 29.5)).GetAwaiter().GetResult();

            var at100 = LoadScores(rig);
            rig.SongSelect.SyncScores(at100.Scores, at100.ScoreState, r7Mode: false, chartKey: at100.ScoreChartKey,
                allSpeeds: false, showSpeedScope: true, ratePermille: 1000);

            // Change speed to 1.25x without refreshing the score cache yet: clicking stale row 0 must not open the 1.00x replay.
            rig.Call("SetPlaybackRatePermille", 1250, false, double.NaN);
            rig.Call("OpenSelectedScoreCard", 0);
            Assert.That(rig.Screen, Is.EqualTo(ScreenState.SongSelect));

            // Switch to All speeds, load, then step speed: cache remains Ready with the same All speeds rows.
            rig.SongSelect.SelectScoreSpeedScope(allSpeeds: true);
            var allBefore = LoadScores(rig);
            Assert.That(allBefore.Scores, Has.Count.EqualTo(2));

            rig.Call("SetPlaybackRatePermille", 1500, false, double.NaN);
            var allAfterImmediate = (SongSelectInput)rig.Call("SongSelectInputNow")!;
            Assert.Multiple(() =>
            {
                Assert.That(allAfterImmediate.ScoreState, Is.EqualTo(ScoreListState.Ready));
                Assert.That(allAfterImmediate.AllSpeedsScores, Is.True);
                Assert.That(allAfterImmediate.Scores!.Select(s => s.ReplayPath), Is.EqualTo(new[]
                {
                    "Replays/2026-12/fast125.ortr",
                    "Replays/2026-12/normal100.ortr"
                }));
            });
        }
    }
}
