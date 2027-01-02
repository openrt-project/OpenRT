using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Formats;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Mods;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Localization;
using OpenRT.Rating;
using OpenRT.Storage;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// Unit and headless drawn verification for consistent UI rendering on Song Select and overlay screens:
    /// stale-while-revalidate score loading, stable layout geometry across state transitions, cover-art
    /// transitions without placeholder flash, and bounded foreground text rasterization without pop-in.
    /// </summary>
    [TestFixture]
    public sealed class ConsistentUiRenderingTests
    {
        private const string LocalProfileId = "0123456789abcdef0123456789abcdef";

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

        private static PlayRecord MakePlay(string name, string chartHash, int ratePermille, long score, int accE5) => new()
        {
            ReplayPath = $"Replays/2026-12/{name}.ortr",
            ReplaySha256 = name.PadRight(64, 'a')[..64],
            ChartHash = chartHash,
            ProfileId = LocalProfileId,
            PlayedAtUtc = "2026-12-30T12:00:00Z",
            Ruleset = (int)OrtrReplay.RulesetOpenRt,
            Score = score,
            Accuracy = accE5 / 100_000.0,
            AccuracyE5 = accE5,
            MaxCombo = 250,
            Grade = "S",
            JudgeLevel = 7,
            RatePermille = ratePermille,
            Mods = "",
            RhythmScore = 24.0,
            R7Version = R7Evaluator.Version,
            R7Score = score - 25_000,
            R7Accuracy = (accE5 - 100_000) / 100_000.0,
            R7AccuracyE5 = accE5 - 100_000,
            R7Grade = "A"
        };

        private static void SetupCharts(ScreenRig rig)
        {
            var tabs = rig.Get<SongSelectKeymodeTabs>("keymodeTabs");
            tabs.Rebuild(rig.Sets);
            tabs.SelectKeymode(KeymodeKey.Vsrg(4));
            rig.Call("PublishKeymodeTabSnapshot");
            rig.Charts.PopulateBeatmaps(rig.Sets);
            rig.Set("highlighted", rig.Charts.Items[0]);
        }

        [Test]
        public void ScoreQueryKeepsPreviousRowsWithinGraceWindowAndShowsLoadingAfterGrace()
        {
            using var rig = new ScreenRig();
            rig.Skins.PlayerProfileId.Value = LocalProfileId;
            rig.Skins.PlayerName.Value = "Nova";
            SetupCharts(rig);
            var chartA = rig.Charts.Items[0].Difficulty;
            var chartB = rig.Charts.Items.Count > 1
                ? rig.Charts.Items[1].Difficulty
                : new BeatmapDifficulty
                {
                    ParentSet = chartA.ParentSet,
                    Name = "Another",
                    Mode = GameMode.Vsrg,
                    KeyCount = 4,
                    ChartHash = new string('b', 64)
                };

            var store = rig.Get<PlayStore>("playStore");
            store.UpsertAsync(MakePlay("chartA", chartA.ChartHash!, 1000, 960_000, 98_500_00)).GetAwaiter().GetResult();
            store.UpsertAsync(MakePlay("chartB", chartB.ChartHash!, 1000, 910_000, 96_200_00)).GetAwaiter().GetResult();

            // Load chart A scores so cachedSongSelectScores is populated.
            SongSelectInput loadedA = null!;
            HangGuard.Until(() =>
            {
                loadedA = (SongSelectInput)rig.Call("SongSelectInputNow")!;
                return loadedA.ScoreState == ScoreListState.Ready && !loadedA.ScoresStale;
            }, "chart A scores to load");
            Assert.That(loadedA.Scores!.Select(s => s.ReplayPath), Is.EqualTo(new[] { "Replays/2026-12/chartA.ortr" }));

            // Mark a pending query for chart B at t = 1000 ms without letting a worker overwrite cachedSongSelectScores yet.
            var keyType = typeof(Game).GetNestedType("ScoreQueryKey", BindingFlags.NonPublic)!;
            object pendingKeyB = Activator.CreateInstance(keyType, new object?[]
            {
                chartB.ChartHash ?? "", chartB.SourceFileSha256 ?? "", chartB.SourceChart ?? "",
                chartB.Keymode, false, false, 1000,
                rig.Get<int>("playSaveGeneration"), 0, rig.Get<int>("avatarGeneration"), null
            })!;
            object scoreReadsLock = rig.Get<object>("scoreReadsLock");
            lock (scoreReadsLock)
            {
                rig.Set("pendingScoreQueryKey", pendingKeyB);
                rig.Set("pendingScoreQuerySinceMs", 1000.0);
            }

            // Within the grace window (< 120 ms), previous chart A rows stay visible and State does NOT flash Loading.
            var at0 = (ITuple)rig.Call("ResolveSongSelectScoresAt", LibraryState.Loaded, chartB, 1000.0)!;
            var at80 = (ITuple)rig.Call("ResolveSongSelectScoresAt", LibraryState.Loaded, chartB, 1080.0)!;
            var at119 = (ITuple)rig.Call("ResolveSongSelectScoresAt", LibraryState.Loaded, chartB, 1119.0)!;
            Assert.Multiple(() =>
            {
                Assert.That((ScoreListState)at0[1]!, Is.EqualTo(ScoreListState.Ready));
                Assert.That((bool)at0[6]!, Is.True, "stale flag must mark previous rows during grace");
                Assert.That(((IReadOnlyList<ScoreRow>)at0[0]!).Single().ReplayPath, Is.EqualTo("Replays/2026-12/chartA.ortr"));

                Assert.That((ScoreListState)at80[1]!, Is.EqualTo(ScoreListState.Ready));
                Assert.That((bool)at80[6]!, Is.True);

                Assert.That((ScoreListState)at119[1]!, Is.EqualTo(ScoreListState.Ready));
                Assert.That((bool)at119[6]!, Is.True);
            });

            // Once the query stays pending at or past ScoreLoadGraceMs (120 ms), switch to Loading skeleton state.
            var at120 = (ITuple)rig.Call("ResolveSongSelectScoresAt", LibraryState.Loaded, chartB, 1000.0 + Game.ScoreLoadGraceMs)!;
            Assert.Multiple(() =>
            {
                Assert.That((ScoreListState)at120[1]!, Is.EqualTo(ScoreListState.Loading));
                Assert.That((IReadOnlyList<ScoreRow>)at120[0]!, Is.Empty);
                Assert.That((bool)at120[6]!, Is.False);
            });

            // Clear synthetic pending marker and let real query for chart B resolve cleanly in one swap.
            lock (scoreReadsLock) rig.Set("pendingScoreQueryKey", null);
            rig.Set("highlighted", new ChartListItem(chartB.ParentSet!, chartB));
            SongSelectInput loadedB = null!;
            HangGuard.Until(() =>
            {
                loadedB = (SongSelectInput)rig.Call("SongSelectInputNow")!;
                return loadedB.ScoreState == ScoreListState.Ready && !loadedB.ScoresStale;
            }, "chart B scores to resolve");
            Assert.That(loadedB.Scores!.Select(s => s.ReplayPath), Is.EqualTo(new[] { "Replays/2026-12/chartB.ortr" }));
        }

        [Test]
        public void StaleScoreRowsBlockClicksKeyboardActivationAndWrongChartReplayOpen()
        {
            using var rig = new ScreenRig();
            rig.Skins.PlayerProfileId.Value = LocalProfileId;
            rig.Skins.PlayerName.Value = "Nova";
            SetupCharts(rig);
            var chartA = rig.Charts.Items[0].Difficulty;
            var chartB = rig.Charts.Items.Count > 1
                ? rig.Charts.Items[1].Difficulty
                : new BeatmapDifficulty
                {
                    ParentSet = chartA.ParentSet,
                    Name = "DifferentChart",
                    Mode = GameMode.Vsrg,
                    KeyCount = 4,
                    ChartHash = new string('c', 64)
                };

            var store = rig.Get<PlayStore>("playStore");
            store.UpsertAsync(MakePlay("chartA", chartA.ChartHash!, 1000, 955_000, 98_100_00)).GetAwaiter().GetResult();

            SongSelectInput loadedA = null!;
            HangGuard.Until(() =>
            {
                loadedA = (SongSelectInput)rig.Call("SongSelectInputNow")!;
                return loadedA.ScoreState == ScoreListState.Ready && !loadedA.ScoresStale;
            }, "chart A scores to load");

            // Layer 1: SongSelectScreen demotes Scores focus, omits Scores from Tab order (keeping ScoreMode reachable),
            // and rejects MoveScoreSelection, SelectScore, and ActivateFocusedScore while scoresStale is true.
            var fired = new List<int>();
            var screen = new SongSelectScreen(Path.GetTempPath());
            screen.OnScoreSelected += fired.Add;
            screen.SyncScores(loadedA.Scores, ScoreListState.Ready, r7Mode: false, chartKey: "chart-a", stale: false);
            screen.SetFocus(SongSelectFocus.Scores);
            Assert.That(screen.FocusedStop, Is.EqualTo(SongSelectFocus.Scores));

            screen.SyncScores(loadedA.Scores, ScoreListState.Ready, r7Mode: false, chartKey: "chart-b", stale: true);
            Assert.That(screen.FocusedStop, Is.EqualTo(SongSelectFocus.ScoreMode), "stale sync must demote Scores focus to ScoreMode");

            screen.SetFocus(SongSelectFocus.Scores);
            Assert.That(screen.FocusedStop, Is.EqualTo(SongSelectFocus.ScoreMode), "SetFocus(Scores) must demote while stale");

            var forwardStops = new List<SongSelectFocus>();
            for (int i = 0; i < 10; i++) { screen.MoveFocus(1); forwardStops.Add(screen.FocusedStop); }
            var backwardStops = new List<SongSelectFocus>();
            for (int i = 0; i < 10; i++) { screen.MoveFocus(-1); backwardStops.Add(screen.FocusedStop); }

            Assert.Multiple(() =>
            {
                Assert.That(forwardStops, Does.Not.Contain(SongSelectFocus.Scores), "Tab must skip stale score rows");
                Assert.That(backwardStops, Does.Not.Contain(SongSelectFocus.Scores), "Shift+Tab must skip stale score rows");
                Assert.That(forwardStops, Does.Contain(SongSelectFocus.ScoreMode), "ScoreMode stays reachable while stale");
                Assert.That(screen.MoveScoreSelection(1), Is.False);
                Assert.That(screen.SelectScore(0), Is.False);
                Assert.That(screen.ActivateFocusedScore(), Is.False);
                Assert.That(fired, Is.Empty);
            });

            // Layer 2: Game.OpenSelectedScoreCard refuses to open chart A's cached replay while highlighted chart is chart B.
            rig.Set("highlighted", new ChartListItem(chartB.ParentSet!, chartB));
            rig.Call("OpenSelectedScoreCard", 0);
            Assert.That(rig.Screen, Is.EqualTo(ScreenState.SongSelect));

            // Layer 3: Drawn Song Select suppresses ScoreAction hitboxes while ScoresStale is true, while still drawing the rows.
            if (canvas != null)
            {
                var charts = UiCapture.BuildVsrgSampleCharts();
                var baseView = MenuRailScenes.Build(charts, MenuRailScenes.FourModes) with
                {
                    Scores = loadedA.Scores!,
                    ScoreState = ScoreListState.Ready
                };
                var (_, theme) = canvas.ThemesFor(ThemeMode.Light).First();
                IReadOnlyList<SongSelectHit> freshHits = Array.Empty<SongSelectHit>();
                IReadOnlyList<SongSelectHit> staleHits = Array.Empty<SongSelectHit>();
                canvas.DrawAndRecord("scores-fresh-hits", r =>
                    freshHits = PreviewScreens.SongSelect(r, theme, baseView with { ScoresStale = false }, canvas.Images, UiCapture.Width, UiCapture.Height));
                var (_, staleTexts) = canvas.DrawAndRecord("scores-stale-hits", r =>
                    staleHits = PreviewScreens.SongSelect(r, theme, baseView with { ScoresStale = true }, canvas.Images, UiCapture.Width, UiCapture.Height));

                Assert.Multiple(() =>
                {
                    Assert.That(freshHits.Any(h => h.Action == SongSelectHit.ScoreAction), Is.True);
                    Assert.That(staleHits.Any(h => h.Action == SongSelectHit.ScoreAction), Is.False, "stale rows must not emit click hitboxes");
                    Assert.That(staleTexts.Select(t => t.Text), Does.Contain("955,000"), "stale score row remains visually displayed during grace");
                });
            }
        }

        [TestCase(ThemeMode.Light)]
        [TestCase(ThemeMode.Dark)]
        public void ScoreHeaderControlsKeepExactCoordinatesAcrossLoadingEmptyErrorAndLoadedStates(ThemeMode mode)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var charts = UiCapture.BuildVsrgSampleCharts();
            var baseView = MenuRailScenes.Build(charts, MenuRailScenes.FourModes) with
            {
                PlaybackRatePermille = 1250,
                AllSpeedsScores = false,
                IsR7Scores = false
            };
            var ratingChips = new HashSet<string>(charts.Select(c => PreviewScreens.RatingChip(c.Rating)), StringComparer.Ordinal);
            var (_, theme) = canvas.ThemesFor(mode).First();

            (IReadOnlyList<SongSelectHit> Hits, UiShotAudit Audit) DrawState(string tag, ScoreListState state, IReadOnlyList<ScoreRow> rows)
            {
                IReadOnlyList<SongSelectHit> hits = Array.Empty<SongSelectHit>();
                var (audit, _) = canvas!.DrawAndRecord(tag, r =>
                    hits = PreviewScreens.SongSelect(r, theme, baseView with { ScoreState = state, Scores = rows }, canvas.Images, UiCapture.Width, UiCapture.Height));
                return (hits, audit);
            }

            var (loadingHits, loadingAudit) = DrawState($"scores-geom-loading-{mode}", ScoreListState.Loading, Array.Empty<ScoreRow>());
            var (emptyHits, emptyAudit) = DrawState($"scores-geom-empty-{mode}", ScoreListState.Empty, Array.Empty<ScoreRow>());
            var (errorHits, errorAudit) = DrawState($"scores-geom-error-{mode}", ScoreListState.Error, Array.Empty<ScoreRow>());
            var (readyHits, readyAudit) = DrawState($"scores-geom-ready-{mode}", ScoreListState.Ready, PreviewSamples.LocalScores);

            Stage3UiAuditTests.AssertAuditClean(loadingAudit, ignoreContrast: f => ratingChips.Contains(f.Text));
            Stage3UiAuditTests.AssertAuditClean(emptyAudit, ignoreContrast: f => ratingChips.Contains(f.Text));
            Stage3UiAuditTests.AssertAuditClean(errorAudit, ignoreContrast: f => ratingChips.Contains(f.Text));
            Stage3UiAuditTests.AssertAuditClean(readyAudit, ignoreContrast: f => ratingChips.Contains(f.Text));

            static void AssertSameRect(RectangleF actual, RectangleF expected, string label)
            {
                Assert.That(actual.X, Is.EqualTo(expected.X).Within(0.01f), $"{label}.X");
                Assert.That(actual.Y, Is.EqualTo(expected.Y).Within(0.01f), $"{label}.Y");
                Assert.That(actual.Width, Is.EqualTo(expected.Width).Within(0.01f), $"{label}.Width");
                Assert.That(actual.Height, Is.EqualTo(expected.Height).Within(0.01f), $"{label}.Height");
            }

            var readySpeed = readyHits.Single(h => h.Action == SongSelectHit.ScoreScopeSpeedAction).Rect;
            var readyAll = readyHits.Single(h => h.Action == SongSelectHit.ScoreScopeAllAction).Rect;
            var readyArea = readyHits.Single(h => h.Action == SongSelectHit.ScoresAreaAction).Rect;
            var readyPlayed = readyHits.Single(h => h.Action == SongSelectHit.ScoreModePlayedAction).Rect;
            var readyR7 = readyHits.Single(h => h.Action == SongSelectHit.ScoreModeR7Action).Rect;

            Assert.Multiple(() =>
            {
                foreach (var (name, hits) in new[] { ("Loading", loadingHits), ("Empty", emptyHits), ("Error", errorHits) })
                {
                    AssertSameRect(hits.Single(h => h.Action == SongSelectHit.ScoreScopeSpeedAction).Rect, readySpeed, $"{name} ScoreScopeSpeed");
                    AssertSameRect(hits.Single(h => h.Action == SongSelectHit.ScoreScopeAllAction).Rect, readyAll, $"{name} ScoreScopeAll");
                    AssertSameRect(hits.Single(h => h.Action == SongSelectHit.ScoresAreaAction).Rect, readyArea, $"{name} ScoresArea");
                }
                Assert.That(readyAll.Right, Is.LessThan(readyPlayed.X), "speed toggle stays strictly left of Played | R7");
                Assert.That(readyPlayed.Right, Is.LessThanOrEqualTo(readyR7.X));
            });
        }

        [TestCase(ThemeMode.Light)]
        [TestCase(ThemeMode.Dark)]
        public void TransientStatusBannerAndLibraryStatesKeepSongListAndRowGeometryStable(ThemeMode mode)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var data = PreviewData.Samples();
            var (_, theme) = canvas.ThemesFor(mode).First();
            var ratingTexts = new HashSet<string>(
                data.Charts.SelectMany(c => new[]
                {
                    PreviewScreens.RatingChip(c.Rating),
                    c.Rating.Value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                }),
                StringComparer.Ordinal);

            IReadOnlyList<SongSelectHit> loadedHits = Array.Empty<SongSelectHit>();
            var (loadedAudit, _) = canvas.DrawAndRecord($"status-geom-loaded-{mode}", r =>
                loadedHits = PreviewScreens.SongSelect(r, theme, PreviewSamples.SongSelect(data, LibraryState.Loaded, 0), canvas.Images, UiCapture.Width, UiCapture.Height));

            IReadOnlyList<SongSelectHit> errorHits = Array.Empty<SongSelectHit>();
            var (errorAudit, errorTexts) = canvas.DrawAndRecord($"status-geom-error-{mode}", r =>
                errorHits = PreviewScreens.SongSelect(r, theme, PreviewSamples.SongSelect(data, LibraryState.Error, 0), canvas.Images, UiCapture.Width, UiCapture.Height));

            IReadOnlyList<SongSelectHit> loadingHits = Array.Empty<SongSelectHit>();
            var (loadingAudit, _) = canvas.DrawAndRecord($"status-geom-loading-{mode}", r =>
                loadingHits = PreviewScreens.SongSelect(r, theme, PreviewSamples.SongSelect(data, LibraryState.Loading, 0), canvas.Images, UiCapture.Width, UiCapture.Height));

            Stage3UiAuditTests.AssertAuditClean(loadedAudit, ignoreContrast: f => ratingTexts.Contains(f.Text));
            Stage3UiAuditTests.AssertAuditClean(errorAudit, ignoreContrast: f => ratingTexts.Contains(f.Text));
            Stage3UiAuditTests.AssertAuditClean(loadingAudit, ignoreContrast: f => ratingTexts.Contains(f.Text));

            var loadedList = loadedHits.Single(h => h.Action == SongSelectHit.ListAction).Rect;
            var errorList = errorHits.Single(h => h.Action == SongSelectHit.ListAction).Rect;
            var loadingList = loadingHits.Single(h => h.Action == SongSelectHit.ListAction).Rect;
            var loadedScores = loadedHits.Single(h => h.Action == SongSelectHit.ScoresAreaAction).Rect;
            var errorScores = errorHits.Single(h => h.Action == SongSelectHit.ScoresAreaAction).Rect;
            var loadingScores = loadingHits.Single(h => h.Action == SongSelectHit.ScoresAreaAction).Rect;

            var loadedRows = loadedHits.Where(h => h.Action == SongSelectHit.RowAction).OrderBy(h => h.Index).ToList();
            var errorRows = errorHits.Where(h => h.Action == SongSelectHit.RowAction).OrderBy(h => h.Index).ToList();

            Assert.Multiple(() =>
            {
                Assert.That(errorList, Is.EqualTo(loadedList), "error status banner must not shift list bounds");
                Assert.That(loadingList, Is.EqualTo(loadedList), "loading status banner must not shift list bounds");
                Assert.That(errorScores, Is.EqualTo(loadedScores), "error status must not shift scores panel");
                Assert.That(loadingScores, Is.EqualTo(loadedScores), "loading state must keep scores panel Y/height aligned");

                Assert.That(loadedRows.Count, Is.GreaterThanOrEqualTo(3));
                Assert.That(errorRows.Count, Is.GreaterThanOrEqualTo(3));
                for (int i = 0; i < 3; i++)
                {
                    Assert.That(errorRows[i].Rect.Y, Is.EqualTo(loadedRows[i].Rect.Y).Within(0.01f),
                        $"row {i} must keep identical Y coordinate when status banner appears");
                }
                // Status banner sits cleanly at the bottom of the list and no row hitbox reaches into it.
                float bannerTop = errorList.Bottom - 76f;
                Assert.That(errorRows.All(r => r.Rect.Bottom <= bannerTop), Is.True, "row hitboxes must stay above status banner");
                Assert.That(errorTexts.Select(t => t.Text), Does.Contain(Texts.SongSelect.ShowLoadFault()));
            });
        }

        [Test]
        public void CoverArtKeepsPreviousReadyTextureWithinGraceWindowAndCrossfadesWithoutPlaceholderFlash()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            string tempDir = Path.Combine(Path.GetTempPath(), "openrt-cover-transition-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string coverA = Path.Combine(tempDir, "cover-a.png");
                string coverB = Path.Combine(tempDir, "cover-b.png");
                string coverC = Path.Combine(tempDir, "cover-c.png");
                File.WriteAllBytes(coverA, TestImages.Png(new RgbaImage(64, 36, new RgbaPixel(210, 45, 45, 255))));
                File.WriteAllBytes(coverB, TestImages.Png(new RgbaImage(64, 36, new RgbaPixel(45, 110, 210, 255))));
                File.WriteAllBytes(coverC, TestImages.Png(new RgbaImage(64, 36, new RgbaPixel(45, 190, 95, 255))));

                using var images = new UiImageCache(canvas.Renderer.TextureManager);
                const int w = 320, h = 180;
                const string slot = "songselect-hero";

                void StepFrame(double clockSeconds)
                {
                    canvas!.Renderer.Begin(canvas.Target.Framebuffer, new RgbaFloat(0f, 0f, 0f, 1f));
                    images.ClockSeconds = clockSeconds;
                    images.BeginFrame();
                    canvas.Renderer.End(present: false);
                }

                // Decode cover A synchronously so it is ready in the slot.
                images.LazyLoading = false;
                StepFrame(1.0);
                var viewA = images.CoverArt(coverA, w, h, pending: false, slot: slot);
                Assert.Multiple(() =>
                {
                    Assert.That(viewA.State, Is.EqualTo(ArtState.Ready));
                    Assert.That(viewA.Texture, Is.Not.Null);
                    Assert.That(viewA.PlaceholderOpacity, Is.EqualTo(0f));
                });

                // Switch to lazy loading and request cover B: within CoverGraceSeconds, cover A stays shown with zero placeholder flash.
                images.LazyLoading = true;
                StepFrame(1.0);
                var pendingUnpack = images.CoverArt(null, w, h, pending: true, slot: slot);
                Assert.Multiple(() =>
                {
                    Assert.That(pendingUnpack.State, Is.EqualTo(ArtState.Loading));
                    Assert.That(pendingUnpack.Texture, Is.SameAs(viewA.Texture), "pending unpack must hold previous ready cover");
                    Assert.That(pendingUnpack.PlaceholderOpacity, Is.EqualTo(0f), "no placeholder shimmer flash during unpack grace");
                });

                StepFrame(1.05);
                var loadingB = images.CoverArt(coverB, w, h, pending: false, slot: slot);
                Assert.Multiple(() =>
                {
                    Assert.That(loadingB.State, Is.EqualTo(ArtState.Loading));
                    Assert.That(loadingB.Texture, Is.SameAs(viewA.Texture), "decoding cover B must hold cover A within grace");
                    Assert.That(loadingB.PlaceholderOpacity, Is.EqualTo(0f), "no placeholder shimmer flash during decode grace");
                });

                // Wait for cover B to finish decoding & uploading off-thread while staying within the grace clock.
                ArtView readyB = default;
                double clock = 1.08;
                HangGuard.Until(() =>
                {
                    StepFrame(clock);
                    readyB = images.CoverArt(coverB, w, h, pending: false, slot: slot);
                    return readyB.State == ArtState.Ready;
                }, "cover B to upload");

                Assert.Multiple(() =>
                {
                    Assert.That(readyB.Texture, Is.Not.Null);
                    Assert.That(readyB.Texture, Is.Not.SameAs(viewA.Texture));
                    Assert.That(readyB.PlaceholderOpacity, Is.EqualTo(0f), "never flashed placeholder");
                    Assert.That(readyB.PreviousTexture, Is.SameAs(viewA.Texture), "crossfades smoothly from cover A");
                    Assert.That(readyB.PreviousOpacity, Is.EqualTo(1f).Within(1e-5f));
                });

                // Mid-fade and post-fade progression.
                StepFrame(clock + ArtPlaceholder.HandOverSeconds / 2.0);
                var midFade = images.CoverArt(coverB, w, h, pending: false, slot: slot);
                Assert.That(midFade.PreviousOpacity, Is.EqualTo(0.5f).Within(1e-4f));

                StepFrame(clock + ArtPlaceholder.HandOverSeconds + 0.01);
                var doneFade = images.CoverArt(coverB, w, h, pending: false, slot: slot);
                Assert.Multiple(() =>
                {
                    Assert.That(doneFade.PreviousTexture, Is.Null);
                    Assert.That(doneFade.PreviousOpacity, Is.EqualTo(0f));
                });

                // Exceeding CoverGraceSeconds while still loading falls back cleanly to the placeholder.
                StepFrame(5.0);
                var graceStart = images.CoverArt(coverC, w, h, pending: false, slot: slot);
                Assert.That(graceStart.Texture, Is.SameAs(readyB.Texture));
                Assert.That(graceStart.PlaceholderOpacity, Is.EqualTo(0f));

                StepFrame(5.0 + UiImageCache.CoverGraceSeconds + 0.02);
                var afterGrace = images.CoverArt(coverC, w, h, pending: false, slot: slot);
                Assert.Multiple(() =>
                {
                    Assert.That(afterGrace.State, Is.EqualTo(ArtState.Loading));
                    Assert.That(afterGrace.Texture, Is.Null, "past grace window falls back to placeholder");
                    Assert.That(afterGrace.PlaceholderOpacity, Is.EqualTo(1f));
                });

                // Switching to a song with genuinely no art clears the slot immediately and shows Missing state.
                StepFrame(6.0);
                var noArt = images.CoverArt(null, w, h, pending: false, slot: slot);
                Assert.Multiple(() =>
                {
                    Assert.That(noArt.State, Is.EqualTo(ArtState.Missing));
                    Assert.That(noArt.Texture, Is.Null);
                    Assert.That(noArt.PlaceholderOpacity, Is.EqualTo(1f));
                });
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
            }
        }

        [Test]
        public void ForegroundUiTextRendersOnFirstFrameWhileFastScrollAndDeferredRowsStayBounded()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            Assert.That(FontAtlas.DefaultSyncBudgetMs, Is.GreaterThanOrEqualTo(4.0),
                "default foreground sync budget must cover a single UI state update without piecemeal pop-in");

            // Use a dedicated FontAtlas on a fresh renderer so none of these unique titles are pre-cached.
            using var target = Stage3UiAuditTests.HeadlessCanvas.ReducedTarget(canvas.Device, 1920, 1080);
            using var renderer = new VeldridRenderer(canvas.Device, 1920, 1080, target.Framebuffer.OutputDescription);
            using var images = new UiImageCache(renderer.TextureManager);
            var (_, theme) = canvas.ThemesFor(ThemeMode.Light).First();

            string uniqueTag = Guid.NewGuid().ToString("N")[..8];
            var selectedChart = new PreviewChart(
                Title: $"Sora Horizon {uniqueTag}",
                Artist: $"Kaze Ensemble {uniqueTag}",
                Mapper: $"chartmaker-{uniqueTag}",
                Difficulty: $"Hyper {uniqueTag}",
                Rating: ShownRating.Rated(RatingKind.Rhythm, 28.4),
                Bpm: 184,
                LengthSeconds: 145,
                Notes: 1234,
                Od: 8.5,
                Language: "Japanese",
                DifficultiesInSet: 2,
                BackgroundPath: null,
                ArtColour: Colour4.FromHex("#3B82F6"),
                VibrantColour: Colour4.FromHex("#60A5FA"),
                Keymode: KeymodeKey.Vsrg(4));

            var rows = new List<PreviewChart> { selectedChart };
            for (int i = 1; i <= 10; i++)
            {
                rows.Add(selectedChart with
                {
                    Title = $"Background Row {uniqueTag} #{i}",
                    Artist = $"Row Artist {uniqueTag} #{i}",
                    Difficulty = $"RowDiff {uniqueTag} #{i}"
                });
            }

            var view = MenuRailScenes.Build(rows, MenuRailScenes.FourModes) with
            {
                Selected = selectedChart,
                Theme = selectedChart,
                SetCharts = new[] { selectedChart },
                Rows = rows,
                SelectedRow = 0,
                PlaybackRatePermille = 1250
            };

            List<string> DrawOnce(double syncBudgetMs, SongSelectView drawView)
            {
                var recorder = new UiTextRecorder();
                recorder.Begin();
                UiPainter.Audit = recorder;
                try
                {
                    renderer.Begin(target.Framebuffer, new RgbaFloat(0f, 0f, 0f, 1f));
                    renderer.FontAtlas.DeferredRasterisation = true;
                    renderer.FontAtlas.SyncBudgetMs = syncBudgetMs;
                    renderer.FontAtlas.BeginFrame();
                    PreviewScreens.SongSelect(renderer, theme, drawView, images, UiCapture.Width, UiCapture.Height);
                    renderer.End(present: false);
                }
                finally
                {
                    UiPainter.Audit = null;
                }
                return recorder.End().Select(t => t.Text).ToList();
            }

            // Warm static chrome (header, rail, score heading) on a separate chart so frame 1 measures a real song/speed switch.
            var warmupChart = selectedChart with
            {
                Title = "Warmup Chrome Song",
                Artist = "Warmup Artist",
                Mapper = "warmup",
                Difficulty = "Normal"
            };
            var warmupView = MenuRailScenes.Build(new[] { warmupChart }, MenuRailScenes.FourModes) with
            {
                Selected = warmupChart,
                Theme = warmupChart,
                SetCharts = new[] { warmupChart },
                Rows = new[] { warmupChart },
                SelectedRow = 0,
                PlaybackRatePermille = 1000
            };
            DrawOnce(FontAtlas.DefaultSyncBudgetMs, warmupView);

            // 1. Normal single-step UI update (DefaultSyncBudgetMs): foreground hero and speed badge render on frame 1;
            //    unselected list rows remain Deferred so large libraries never stall the draw thread.
            var frame1 = DrawOnce(FontAtlas.DefaultSyncBudgetMs, view);
            Assert.Multiple(() =>
            {
                Assert.That(frame1, Does.Contain(selectedChart.Title), "hero title renders on first frame");
                Assert.That(frame1, Does.Contain(selectedChart.Artist), "hero artist renders on first frame");
                Assert.That(frame1, Does.Contain(ModWords.FormatSpeed(1250)), "hero speed badge and header speed chip render immediately");
                Assert.That(frame1.Any(t => t.StartsWith($"Background Row {uniqueTag} #", StringComparison.Ordinal)), Is.False,
                    "unselected list rows stay deferred off the draw thread");
                Assert.That(renderer.FontAtlas.PendingRasterisations, Is.GreaterThan(0),
                    "deferred background row lines are queued to workers");
            });

            // 2. Fast-scroll mode (SyncBudgetMs = 0.0): interactive hero speed badge
            //    still renders immediately with a brand-new speed while fast-scrolled hero details defer cleanly.
            var fastChart = selectedChart with { Title = $"Fast Scroll Song {uniqueTag}", Artist = $"Fast Artist {uniqueTag}" };
            var fastView = view with
            {
                Selected = fastChart,
                Theme = fastChart,
                SetCharts = new[] { fastChart },
                PlaybackRatePermille = 1500
            };
            var fastFrame = DrawOnce(0.0, fastView);
            Assert.Multiple(() =>
            {
                Assert.That(fastFrame, Does.Contain(ModWords.FormatSpeed(1500)), "interactive speed badge stays immediate during fast scroll");
                Assert.That(fastFrame, Does.Not.Contain(fastChart.Title), "fast-scroll budgeted hero title still defers at SyncBudgetMs = 0");
            });

            // 3. Policy cap check: MinBudgetedLines covers foreground updates even after a slow title, stays capped,
            //    and yields completely when SyncBudgetMs is zero (fast scroll).
            var policy = new TextRasterPolicy(FontAtlas.DefaultSyncBudgetMs, FontAtlas.DefaultMinSyncLines) { Deferral = true };
            policy.BeginFrame();
            policy.ChargeBudgetedLine(20.0);
            Assert.That(policy.RasteriseNow(TextPriority.Budgeted), Is.True, "remaining foreground lines stay synchronous up to MinBudgetedLines");
            for (int i = 1; i < FontAtlas.DefaultMinSyncLines; i++) policy.ChargeBudgetedLine(1.0);
            Assert.That(policy.RasteriseNow(TextPriority.Budgeted), Is.False, "excess lines defer once both time and line caps are reached");
            policy.SyncBudgetMs = 0.0;
            policy.BeginFrame();
            Assert.That(policy.RasteriseNow(TextPriority.Budgeted), Is.False, "fast scroll (SyncBudgetMs = 0) defers all budgeted lines");
        }

        [Test]
        public void ReturningToCachedChartCancelsInFlightStaleScoreWorker()
        {
            using var rig = new ScreenRig();
            rig.Skins.PlayerProfileId.Value = LocalProfileId;
            rig.Skins.PlayerName.Value = "Nova";
            SetupCharts(rig);
            var chartA = rig.Charts.Items[0].Difficulty;
            var chartB = rig.Charts.Items.Count > 1
                ? rig.Charts.Items[1].Difficulty
                : new BeatmapDifficulty
                {
                    ParentSet = chartA.ParentSet,
                    Name = "SlowChart",
                    Mode = GameMode.Vsrg,
                    KeyCount = 4,
                    ChartHash = new string('d', 64)
                };

            var store = rig.Get<PlayStore>("playStore");
            store.UpsertAsync(MakePlay("chartA", chartA.ChartHash!, 1000, 965_000, 98_800_00)).GetAwaiter().GetResult();

            SongSelectInput loadedA = null!;
            HangGuard.Until(() =>
            {
                loadedA = (SongSelectInput)rig.Call("SongSelectInputNow")!;
                return loadedA.ScoreState == ScoreListState.Ready && !loadedA.ScoresStale;
            }, "chart A scores to load");

            // Simulate an in-flight slow worker for chart B at generation genB.
            var keyType = typeof(Game).GetNestedType("ScoreQueryKey", BindingFlags.NonPublic)!;
            object pendingKeyB = Activator.CreateInstance(keyType, new object?[]
            {
                chartB.ChartHash ?? "", chartB.SourceFileSha256 ?? "", chartB.SourceChart ?? "",
                chartB.Keymode, false, false, 1000,
                rig.Get<int>("playSaveGeneration"), 0, rig.Get<int>("avatarGeneration"), null
            })!;
            object scoreReadsLock = rig.Get<object>("scoreReadsLock");
            int genB;
            lock (scoreReadsLock)
            {
                genB = rig.Get<int>("scoreReadGeneration") + 1;
                rig.Set("scoreReadGeneration", genB);
                rig.Set("pendingScoreQueryKey", pendingKeyB);
                rig.Set("pendingScoreQuerySinceMs", 2000.0);
            }

            // Returning to cached chart A cancels chart B's pending query and bumps scoreReadGeneration.
            var returnedA = (ITuple)rig.Call("ResolveSongSelectScoresAt", LibraryState.Loaded, chartA, 2040.0)!;
            Assert.Multiple(() =>
            {
                Assert.That((ScoreListState)returnedA[1]!, Is.EqualTo(ScoreListState.Ready));
                Assert.That((bool)returnedA[6]!, Is.False);
                Assert.That(rig.Get<object?>("pendingScoreQueryKey"), Is.Null, "pending query must be cleared on cache hit");
                Assert.That(rig.Get<int>("scoreReadGeneration"), Is.GreaterThan(genB), "generation must advance to invalidate stale worker");
            });

            // When the stale worker for chart B eventually finishes with genB, it must NOT overwrite chart A's cached rows.
            Func<List<PlayRecord>> staleFetch = () => new List<PlayRecord> { MakePlay("chartB", chartB.ChartHash!, 1000, 800_000, 91_000_00) };
            rig.Call("ExecuteSongSelectScoreRead", staleFetch, pendingKeyB, false, LocalProfileId, "Nova", "", null, genB);

            var stillA = (ITuple)rig.Call("ResolveSongSelectScoresAt", LibraryState.Loaded, chartA, 2060.0)!;
            Assert.That(((IReadOnlyList<ScoreRow>)stillA[0]!).Single().ReplayPath, Is.EqualTo("Replays/2026-12/chartA.ortr"));
        }

        [Test]
        public void MultiCardLargeCoversWithNullSlotDoNotCollideOrStickBusyFade()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            string tempDir = Path.Combine(Path.GetTempPath(), "openrt-multicard-cover-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var paths = new string[4];
                for (int i = 0; i < paths.Length; i++)
                {
                    paths[i] = Path.Combine(tempDir, $"card-{i}.png");
                    File.WriteAllBytes(paths[i], TestImages.Png(new RgbaImage(64, 36, new RgbaPixel((byte)(40 + i * 50), 90, (byte)(220 - i * 40), 255))));
                }

                using var images = new UiImageCache(canvas.Renderer.TextureManager) { LazyLoading = true };
                // Match GetMapsView card dimensions (292x138 = 40,296 px > LargeArtPixels).
                const int cardW = 292, cardH = 138;
                Assert.That(cardW * cardH, Is.GreaterThan(UiImageCache.LargeArtPixels));

                void StepFrame(double clockSeconds)
                {
                    canvas!.Renderer.Begin(canvas.Target.Framebuffer, new RgbaFloat(0f, 0f, 0f, 1f));
                    images.ClockSeconds = clockSeconds;
                    images.BeginFrame();
                    canvas.Renderer.End(present: false);
                }

                // Request all 4 large cards in the same frame with slot: null until every card is uploaded.
                var views = new ArtView[paths.Length];
                double clock = 1.0;
                HangGuard.Until(() =>
                {
                    StepFrame(clock);
                    clock += 0.016;
                    for (int i = 0; i < paths.Length; i++)
                        views[i] = images.CoverArt(paths[i], cardW, cardH, pending: false, slot: null);
                    return views.All(v => v.State == ArtState.Ready);
                }, "all 4 multi-card covers to upload");

                // Advance past placeholder hand-over so normal fades settle, then check steady-state frames.
                clock += ArtPlaceholder.HandOverSeconds + 0.05;
                var tracker = new BusyTracker();
                UiBusy.Track(tracker);
                try
                {
                    StepFrame(clock);
                    for (int i = 0; i < paths.Length; i++)
                        views[i] = images.CoverArt(paths[i], cardW, cardH, pending: false, slot: null);
                    _ = tracker.TakeFrame();

                    StepFrame(clock + 0.016);
                    for (int i = 0; i < paths.Length; i++)
                        views[i] = images.CoverArt(paths[i], cardW, cardH, pending: false, slot: null);
                    var busy = tracker.TakeFrame();

                    Assert.Multiple(() =>
                    {
                        Assert.That(views.Select(v => v.Texture).Distinct().Count(), Is.EqualTo(paths.Length),
                            "each card must keep its own distinct texture without cross-card slot collision");
                        Assert.That(views.All(v => v.PreviousTexture == null && v.PreviousOpacity == 0f && v.PlaceholderOpacity == 0f), Is.True,
                            "null-slot multi-card covers must never crossfade against sibling cards");
                        Assert.That(busy & BusySource.ArtFade, Is.EqualTo(BusySource.None),
                            "multi-card grid must not leave BusySource.ArtFade permanently active");
                    });
                }
                finally
                {
                    UiBusy.Track(null);
                }

                // Cover() clears lastShown when transitioning to a song with no art (!pending), so a subsequent unpacking
                // song (pending: true) does not resurrect the older song's backdrop.
                images.LazyLoading = false;
                StepFrame(10.0);
                var backdropA = images.Cover(paths[0], 480, 270, 0f, pending: false);
                Assert.That(backdropA, Is.Not.Null);
                Assert.That(images.Cover(null, 480, 270, 0f, pending: false), Is.Null);
                Assert.That(images.Cover(null, 480, 270, 0f, pending: true), Is.Null,
                    "no-art song must clear backdrop stand-in so later pending unpack does not show an older song");
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
