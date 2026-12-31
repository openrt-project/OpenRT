using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Formats;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.Localization;
using OpenRT.Storage;
using OpenRT.Tests.Localization;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    [TestFixture]
    public class ScoreCardsTests
    {
        private SongSelectScreen screen = null!;

        [SetUp]
        public void SetUp() => screen = new SongSelectScreen(System.IO.Path.GetTempPath());

        private void SetDrawnHits(params SongSelectHit[] hits)
        {
            var field = typeof(SongSelectScreen).GetField("drawn", BindingFlags.NonPublic | BindingFlags.Instance)!;
            field.SetValue(screen, Activator.CreateInstance(field.FieldType, hits, Array.Empty<ChartListItem>(), null));
        }

        private void SetPillCount(int count, int active = 0)
        {
            typeof(SongSelectScreen).GetField("pillCount", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(screen, count);
            typeof(SongSelectScreen).GetField("activePill", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(screen, active);
        }

        private static ScoreRow[] MakeRows(int count) =>
            Enumerable.Range(0, count)
                .Select(i => new ScoreRow("S", 9_000_000 - i * 10_000, 99.0 - i * 0.1, 500 - i, "", "just now", $"Replays/2026-07/r{i}.ortr", "J7"))
                .ToArray();

        private SongSelectFocus[] WalkTabs(int count, int direction = 1)
        {
            var stops = new SongSelectFocus[count];
            for (int i = 0; i < count; i++)
            {
                screen.MoveFocus(direction);
                stops[i] = screen.FocusedStop;
            }
            return stops;
        }

        [Test]
        public void ZeroScoresPreservesEmptyDatabaseTabOrderAndPopulatedScoresAddModeAndRows()
        {
            screen.SyncScores(Array.Empty<ScoreRow>(), ScoreListState.Empty, r7Mode: false, chartKey: "c1");
            Assert.That(WalkTabs(4), Is.EqualTo(new[]
            {
                SongSelectFocus.Mods, SongSelectFocus.Settings, SongSelectFocus.Search, SongSelectFocus.List
            }));

            SetPillCount(2, active: 0);
            screen.SyncScores(MakeRows(3), ScoreListState.Ready, r7Mode: false, chartKey: "c1");
            Assert.That(WalkTabs(7), Is.EqualTo(new[]
            {
                SongSelectFocus.Mods, SongSelectFocus.Settings, SongSelectFocus.Difficulties,
                SongSelectFocus.ScoreMode, SongSelectFocus.Scores, SongSelectFocus.Search, SongSelectFocus.List
            }));

            // In J4 mode with 0 rows on the chart, ScoreMode remains reachable to toggle back while Scores is omitted.
            screen.SyncScores(Array.Empty<ScoreRow>(), ScoreListState.Empty, r7Mode: true, chartKey: "c2");
            Assert.That(WalkTabs(6), Is.EqualTo(new[]
            {
                SongSelectFocus.Mods, SongSelectFocus.Settings, SongSelectFocus.Difficulties,
                SongSelectFocus.ScoreMode, SongSelectFocus.Search, SongSelectFocus.List
            }));
        }

        [Test]
        public void ClickingScoreCardsAndModeSegmentsRaisesCallbacksAndResolvesAboveScoresArea()
        {
            var modeChanges = new List<bool>();
            var selectedIndices = new List<int>();
            screen.OnScoreModeChanged += modeChanges.Add;
            screen.OnScoreSelected += selectedIndices.Add;
            screen.SyncScores(MakeRows(4), ScoreListState.Ready, r7Mode: false, chartKey: "c1", viewportHeight: 200f);

            SetDrawnHits(
                new SongSelectHit(SongSelectHit.ScoresAreaAction, -1, new RectangleF(40f, 700f, 900f, 200f)),
                new SongSelectHit(SongSelectHit.ScoreModePlayedAction, -1, new RectangleF(800f, 664f, 64f, 28f)),
                new SongSelectHit(SongSelectHit.ScoreModeR7Action, -1, new RectangleF(866f, 664f, 44f, 28f)),
                new SongSelectHit(SongSelectHit.ScoreAction, 0, new RectangleF(48f, 700f, 884f, 52f)),
                new SongSelectHit(SongSelectHit.ScoreAction, 2, new RectangleF(48f, 804f, 884f, 52f)));

            var j4Hit = screen.HitAt(new Vector2(880f, 675f));
            Assert.That(j4Hit, Is.Not.Null);
            Assert.That(screen.HandleScoreClick(j4Hit!.Value.Hit), Is.True);
            Assert.That(screen.IsR7Scores, Is.True);
            Assert.That(screen.FocusedStop, Is.EqualTo(SongSelectFocus.ScoreMode));
            Assert.That(modeChanges, Is.EqualTo(new[] { true }));

            // Clicking the already-selected J4 segment is a no-op; clicking Played switches back.
            Assert.That(screen.HandleScoreClick(j4Hit.Value.Hit), Is.True);
            Assert.That(modeChanges, Has.Count.EqualTo(1));
            Assert.That(screen.HandleScoreClick(screen.HitAt(new Vector2(820f, 675f))!.Value.Hit), Is.True);
            Assert.That(modeChanges, Is.EqualTo(new[] { true, false }));

            var rowHit = screen.HitAt(new Vector2(200f, 820f));
            Assert.That(rowHit!.Value.Hit.Action, Is.EqualTo(SongSelectHit.ScoreAction));
            Assert.That(screen.HandleScoreClick(rowHit.Value.Hit), Is.True);
            Assert.That(selectedIndices, Is.EqualTo(new[] { 2 }));
            Assert.That(screen.SelectedScoreIndex, Is.EqualTo(2));
            Assert.That(screen.FocusedStop, Is.EqualTo(SongSelectFocus.Scores));
        }

        [Test]
        public void KeyboardScoreNavigationSwitchesModesScrollsRowsIntoViewAndResetsOnChartChange()
        {
            var modeChanges = new List<bool>();
            var opened = new List<int>();
            screen.OnScoreModeChanged += modeChanges.Add;
            screen.OnScoreSelected += opened.Add;
            // Viewport fits exactly 3 rows out of 8 rows.
            float threeRows = 3f * PreviewScreens.ScoreRowHeight;
            screen.SyncScores(MakeRows(8), ScoreListState.Ready, r7Mode: false, chartKey: "chart-a", viewportHeight: threeRows);

            screen.SetFocus(SongSelectFocus.ScoreMode);
            Assert.That(screen.MoveScoreMode(1), Is.True);
            Assert.That(screen.IsR7Scores, Is.True);
            Assert.That(screen.ToggleScoreMode(), Is.True);
            Assert.That(screen.IsR7Scores, Is.False);
            Assert.That(modeChanges, Is.EqualTo(new[] { true, false }));

            screen.SetFocus(SongSelectFocus.Scores);
            for (int step = 0; step < 4; step++)
                Assert.That(screen.MoveScoreSelection(1), Is.True);
            Assert.That(screen.SelectedScoreIndex, Is.EqualTo(4));
            Assert.That(screen.ScoreScrollOffset, Is.EqualTo(2f * PreviewScreens.ScoreRowHeight).Within(0.01f));

            Assert.That(screen.ActivateFocusedScore(), Is.True);
            Assert.That(opened, Is.EqualTo(new[] { 4 }));

            for (int step = 0; step < 3; step++)
                Assert.That(screen.MoveScoreSelection(-1), Is.True);
            Assert.That(screen.SelectedScoreIndex, Is.EqualTo(1));
            Assert.That(screen.ScoreScrollOffset, Is.EqualTo(1f * PreviewScreens.ScoreRowHeight).Within(0.01f));

            // Changing ScoreChartKey resets scroll and selection back to the top row.
            screen.SyncScores(MakeRows(8), ScoreListState.Ready, r7Mode: false, chartKey: "chart-b", viewportHeight: threeRows);
            Assert.That(screen.SelectedScoreIndex, Is.EqualTo(0));
            Assert.That(screen.ScoreScrollOffset, Is.EqualTo(0f));
        }

        [Test]
        public void WheelScrollOverScoresClampsToBoundsAndIdentifiesScoresRegion()
        {
            // 6 rows = 336 px content, 160 px viewport => maxScroll = 176 px.
            screen.SyncScores(MakeRows(6), ScoreListState.Ready, r7Mode: false, chartKey: "c1", viewportHeight: 160f);
            SetDrawnHits(
                new SongSelectHit(SongSelectHit.ScoresAreaAction, -1, new RectangleF(40f, 700f, 900f, 160f)),
                new SongSelectHit(SongSelectHit.ListAction, -1, new RectangleF(1100f, 200f, 780f, 780f)));

            Assert.That(screen.IsOverScores(new Vector2(250f, 750f)), Is.True);
            Assert.That(screen.IsOverScores(new Vector2(1200f, 400f)), Is.False);

            // Positive wheel notches scroll up (clamped at 0); negative wheel notches scroll down (clamped at maxScroll).
            screen.ScrollScores(2f);
            Assert.That(screen.ScoreScrollOffset, Is.EqualTo(0f));

            screen.ScrollScores(-1f);
            Assert.That(screen.ScoreScrollOffset, Is.EqualTo(2f * PreviewScreens.ScoreRowHeight).Within(0.01f));

            screen.ScrollScores(-10f);
            Assert.That(screen.ScoreScrollOffset, Is.EqualTo(6f * PreviewScreens.ScoreRowHeight - 160f).Within(0.01f));

            screen.ScrollScores(10f);
            Assert.That(screen.ScoreScrollOffset, Is.EqualTo(0f));
        }

        [Test, CancelAfter(HangGuard.LimitMs)]
        public void PropertyRandomScoreScrollAndSelectionOperationsMaintainBoundsInvariants()
        {
            var rng = new Random(89_2026);
            float viewport = 180f;
            int rows = 10;
            screen.SyncScores(MakeRows(rows), ScoreListState.Ready, r7Mode: false, chartKey: "p0", viewportHeight: viewport);
            screen.SetFocus(SongSelectFocus.Scores);

            for (int iter = 0; iter < 1000; iter++)
            {
                int op = rng.Next(5);
                switch (op)
                {
                    case 0:
                        rows = rng.Next(0, 51);
                        viewport = (float)(52.0 + rng.NextDouble() * 340.0);
                        screen.SyncScores(MakeRows(rows), rows > 0 ? ScoreListState.Ready : ScoreListState.Empty, r7Mode: rng.Next(2) == 1, chartKey: $"p{rng.Next(4)}", viewportHeight: viewport);
                        if (rows > 0) screen.SetFocus(SongSelectFocus.Scores);
                        break;
                    case 1:
                        screen.ScrollScores((float)(rng.NextDouble() * 12.0 - 6.0));
                        break;
                    case 2:
                        if (screen.MoveScoreSelection(rng.Next(2) == 0 ? -1 : 1) && rows > 0)
                        {
                            float top = screen.SelectedScoreIndex * PreviewScreens.ScoreRowHeight;
                            float bottom = top + PreviewScreens.ScoreRowHeight;
                            Assert.That(top, Is.GreaterThanOrEqualTo(screen.ScoreScrollOffset - 0.01f), $"iter={iter}");
                            Assert.That(bottom, Is.LessThanOrEqualTo(screen.ScoreScrollOffset + viewport + 0.01f), $"iter={iter}");
                        }
                        break;
                    case 3:
                        screen.MoveFocus(rng.Next(2) == 0 ? -1 : 1);
                        break;
                    case 4:
                        screen.SelectScoreMode(rng.Next(2) == 1);
                        break;
                }

                float maxScroll = Math.Max(0f, rows * PreviewScreens.ScoreRowHeight - viewport);
                Assert.That(screen.ScoreScrollOffset, Is.InRange(-0.001f, maxScroll + 0.001f), $"iter={iter}");
                Assert.That(screen.SelectedScoreIndex, Is.InRange(0, Math.Max(0, rows - 1)), $"iter={iter}");
            }
        }

        [Test]
        public void PlayRecordProjectionsBuildScoreRowAlternateJ4AndStoredTimingFallbacks()
        {
            var now = new DateTimeOffset(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);
            var j7Record = new PlayRecord
            {
                ReplayPath = "Replays/2026-07/play-j7.ortr",
                PlayedAtUtc = "2026-07-15T11:50:00Z",
                Ruleset = (int)OrtrReplay.RulesetOpenRt,
                Grade = "A",
                Score = 7_500_000,
                Accuracy = 94.20,
                MaxCombo = 412,
                Marvelous = 280, Perfect = 90, Great = 25, Good = 10, Bad = 2, Miss = 3,
                JudgeLevel = 7,
                RatePermille = 1500,
                Mods = "",
                RhythmScore = 28.45,
                MeanErrorMs = -4.25,
                UnstableRate = 82.6,
                R7Grade = "S",
                R7Score = 8_420_000,
                R7Accuracy = 98.10,
                R7Marvelous = 365, R7Perfect = 35, R7Great = 5, R7Good = 2, R7Bad = 0, R7Miss = 3
            };

            var playedRow = Game.ProjectScoreRow(j7Record, isR7: false, now);
            var j4Row = Game.ProjectScoreRow(j7Record, isR7: true, now);
            Assert.That((playedRow.Grade, playedRow.Score, playedRow.Accuracy, playedRow.Mods, playedRow.JudgeLabel, playedRow.When),
                Is.EqualTo(("A", 7_500_000L, 94.20, PlaybackSpeed.Format(1500), Texts.Common.JudgeLevel(7), Texts.Common.AgeMinutes(10))));
            Assert.That((j4Row.Grade, j4Row.Score, j4Row.Accuracy, j4Row.JudgeLabel),
                Is.EqualTo(("S", 8_420_000L, 98.10, Texts.Common.JudgeLevel(7))));

            var pastResult = Game.BuildPastPlayResult(j7Record, preferR7: true, canExport: true, now);
            Assert.That(pastResult.PrimaryActionLabel, Is.EqualTo(PlayResult.PlayAction));
            Assert.That(pastResult.AlternateR7, Is.Not.Null);
            Assert.That((pastResult.AlternateR7!.Grade, pastResult.AlternateR7.Score, pastResult.AlternateR7.Accuracy),
                Is.EqualTo(("S", 8_420_000L, 98.10)));
            Assert.That(pastResult.IsR7Selected, Is.True);
            Assert.That(pastResult.CanExportReplay, Is.True);
            Assert.That(pastResult.TimingStatusText, Is.EqualTo(Texts.Results.ErrorGraphPending()));
            Assert.That(pastResult.PlayedText, Is.EqualTo(Texts.Results.FinishedEarlier(Texts.Common.AgeMinutes(10))));
            (string At, string Text)[] ages =
            {
                ("2026-07-15T11:59:30Z", Texts.Results.FinishedNow()),
                ("2026-07-14T11:00:00Z", Texts.Results.FinishedDayBefore()),
                ("not-a-time", Texts.Results.FinishedUndated())
            };
            foreach (var (at, text) in ages)
                Assert.That(Game.BuildPastPlayResult(j7Record with { PlayedAtUtc = at }, preferR7: true, canExport: true, now).PlayedText,
                    Is.EqualTo(text), at);
            Assert.That(pastResult.MeanError, Is.EqualTo(-4.25).Within(1e-9), "falls back to stored SQLite MeanErrorMs before .ortr hydration");
            Assert.That(pastResult.UnstableRate, Is.EqualTo(82.6).Within(1e-9), "falls back to stored SQLite UnstableRate before .ortr hydration");

            var hydrated = pastResult with { HitErrors = new double[] { -10.0, 10.0 }, TimingStatusWords = null };
            Assert.That(hydrated.MeanError, Is.EqualTo(0.0).Within(1e-9));
            Assert.That(hydrated.UnstableRate, Is.EqualTo(100.0).Within(1e-9));

            var r7Native = j7Record with { JudgeLevel = null, RhythmJudgeLevel = R7Evaluator.Level };
            Assert.That(Game.BuildAlternateR7(r7Native), Is.Null, "plays made at R7 omit AlternateR7");
            Assert.That(Game.BuildPastPlayResult(r7Native, preferR7: true, canExport: false, now).IsR7Selected, Is.False);
            Assert.That(Game.BuildPastPlayResult(r7Native, preferR7: true, canExport: false, now).TimingStatusText, Is.EqualTo(Texts.Results.ErrorGraphMissing()));
        }

        [Test]
        public void APlayNotJudgedYetShowsDashesOnItsScoreCard()
        {
            UiCapture.EnsureVulkanLoader();
            using var canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var charts = UiCapture.BuildVsrgSampleCharts();
            var now = new DateTimeOffset(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);
            var judged = new PlayRecord
            {
                PlayedAtUtc = "2026-07-15T11:50:00Z", Grade = "SS", Score = 987_654, Accuracy = 99.9, MaxCombo = 412,
                R7Grade = "A", R7Score = 912_345, R7Accuracy = 95.5
            };
            var waiting = judged with { R7Grade = "", R7Score = 0, R7Accuracy = 0.0 };

            List<string> Draw(PlayRecord record)
            {
                var view = UiCapture.BuildVsrgSongSelectView(charts) with { Scores = new[] { Game.ProjectScoreRow(record, isR7: false, now) } };
                var theme = PreviewTheme.For(canvas!.Shipped, new UiPreferences { Mode = ThemeMode.Light });
                var (_, texts) = canvas.DrawAndRecord("score-card", r =>
                    PreviewScreens.SongSelect(r, theme, view, canvas.Images, UiCapture.Width, UiCapture.Height));
                return texts.Select(t => t.Text).ToList();
            }

            var played = Draw(judged);
            var unjudged = Draw(waiting);

            Assert.That(played, Does.Contain(Texts.Common.PercentValue("99.90")).And.Contain("987,654").And.Contain(Texts.Common.ComboLength(412)));
            Assert.That(unjudged, Does.Not.Contain(Texts.Common.PercentValue("99.90")).And.Not.Contain(Texts.Common.PercentValue("0.00")).And.Not.Contain("987,654").And.Not.Contain(Texts.Common.ComboLength(412)));
            Assert.That(unjudged.Count(t => t == "--") - played.Count(t => t == "--"), Is.EqualTo(2), "the accuracy and the score");
            Assert.That(unjudged.Count(t => t == "-") - played.Count(t => t == "-"), Is.EqualTo(2), "the grade and the combo");
        }

        // The words the game has, with those of the given entries in their place.
        private static void WithWords(string screen, string entries, Action read)
        {
            using var folder = new TextFolder();
            folder.Write("en", screen, entries);
            using (TextStore.Use(TextSet.Read(folder.Path, TextSet.English, _ => { }, FluentFiles.ReadBuiltIn())))
                read();
        }

        [Test]
        public void TheSentenceAboutAPlayedDateDoesNotDependOnTheWordsOfItsAge()
        {
            var now = new DateTimeOffset(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);
            var record = new PlayRecord { ReplayPath = "Replays/2026-07/play.ortr", Grade = "A", RatePermille = 1000 };
            WithWords("common", "common-age-one-day = just now\ncommon-date-missing = just now\n", () =>
            {
                (string At, string Text)[] ages =
                {
                    ("2026-07-15T11:59:00Z", Texts.Results.FinishedEarlier(Texts.Common.AgeMinutes(1))),
                    ("2026-07-14T12:00:00Z", Texts.Results.FinishedDayBefore()),
                    ("2026-07-13T12:00:00Z", Texts.Results.FinishedEarlier(Texts.Common.AgeDays(2))),
                    ("not-a-time", Texts.Results.FinishedUndated())
                };
                foreach (var (at, text) in ages)
                {
                    var past = Game.BuildPastPlayResult(record with { PlayedAtUtc = at }, preferR7: false, canExport: false, now);
                    Assert.That(past.PlayedText, Is.EqualTo(text), at);
                }
            });
        }

        [Test]
        public void TheColourOfAnUnnamedPlayerDoesNotFollowTheWords()
        {
            uint colour = UiPainter.AvatarSeed("Player");
            WithWords("common", "common-player-unnamed = Spieler\n", () =>
                Assert.That(
                    (UiPainter.AvatarSeed(Texts.Common.PlayerUnnamed()), UiPainter.AvatarSeed(null)),
                    Is.EqualTo((colour, colour))));
        }

        private sealed class ScoreRoutingHost : IGameInputHost
        {
            public List<string> Calls { get; } = new();
            public ScreenState CurrentScreen { get; set; } = ScreenState.SongSelect;
            public bool OverScores { get; set; }
            public bool OnScoreMode { get; set; }
            public bool OnScores { get; set; }
            public bool HasResultsJ4 { get; set; }

            public Vector2 ToCanvas(Vector2 p, float w, float h) => p;
            public void RequestScreenshot() { }
            public void CycleWindowMode() { }
            public Audio.VolumeControlState Volume => null!;
            public UI.Kit.VolumeHit VolumeHitAt(Vector2 p) => UI.Kit.VolumeHit.Outside;
            public bool ToggleGallery() => false;
            public bool GalleryOpen => false;
            public void CloseGallery() { }
            public void HandleGalleryKey(Key key) { }
            public bool SettingsOpen => false;
            public bool SkinEditorOpen => false;
            public SkinEditorScreen SkinEditor => null!;
            public void OpenSettings() { }
            public void CloseSettings() { }
            public bool SettingsSidebarOpen => false;
            public void OpenSettingsSidebar() { }
            public void CloseSettingsSidebar() { }
            public bool HasSearchQuery => false;
            public void TypeSearch(char c) { }
            public void EraseSearch(bool w) { }
            public void ClearSearch() { }
            public void CycleSort() { }
            public void RefreshLibrary() { }
            public void OpenMods() { }
            public void MoveSelection(int d, bool r) => Calls.Add($"MoveSelection:{d}");
            public void ConfirmSelection() => Calls.Add("ConfirmSelection");
            public void MoveSongSelectFocus(int d) { }
            public bool ActivateSongSelectButton() => false;
            public bool MoveSongSelectDifficulty(int d) => false;
            public bool MoveSongSelectScoreMode(int d) { if (!OnScoreMode) return false; Calls.Add($"ScoreMode:{d}"); return true; }
            public bool MoveSongSelectScore(int d) { if (!OnScores) return false; Calls.Add($"ScoreRow:{d}"); return true; }
            public void PressSongSelect(Vector2 p, double t) { }
            public void MoveSongSelectPointer(Vector2 p, double t) { }
            public void ReleaseSongSelect(Vector2 p, double t) { }
            public void ScrollSongList(float n) => Calls.Add($"ScrollList:{n}");
            public bool TryScrollSongSelectScores(float n, Vector2 p) { if (!OverScores) return false; Calls.Add($"ScrollScores:{n}"); return true; }
            public void ReturnToSongSelect() { }
            public void MoveResultsFocus(int d) { }
            public void ActivateResultsFocus() { }
            public bool MoveResultsScoreMode(int d) { if (!HasResultsJ4) return false; Calls.Add($"ResultsJ4:{d}"); return true; }
            public void MoveResultsPointer(Vector2 p) { }
            public void RetryPlay() { }
            public void ClickResults(Vector2 p) { }
            public bool IsAutoplay => false;
            public bool TrySkipIntro() => false;
            public bool IsOverSkipButton(Vector2 p) => false;
            public Key? FreeTypingKey => null;
            public bool IsFreeTypingOpen => false;
            public bool ToggleFreeTyping(in TimestampedKeyEvent e) => false;
            public void PlayfieldText(char c) { }
            public void DropTextOfKey(in TimestampedKeyEvent e) { }
            public void PlayfieldKeyDown(in TimestampedKeyEvent e) { }
            public void PlayfieldKeyUp(in TimestampedKeyEvent e) { }
            public void HoldKeyDown(HoldAction a, bool r, double t) { }
            public void HoldKeyUp(HoldAction a, double t) { }
            public bool IsPaused => false;
            public PauseMenu PauseMenu => null!;
            public void ResumePlay() { }
        }

        [Test]
        public void InputLayersRouteWheelOverScoresAndScoreKeyboardArrowsBeforeChartDefaults()
        {
            var host = new ScoreRoutingHost();
            var songLayer = new SongSelectInputLayer(host);
            var resultsLayer = new ResultsInputLayer(host);

            host.OverScores = true;
            songLayer.HandleWheel(-1f, new Vector2(200f, 800f));
            host.OverScores = false;
            songLayer.HandleWheel(-1f, new Vector2(1400f, 500f));

            host.OnScoreMode = true;
            songLayer.HandleKeyDown(new TimestampedKeyEvent(Key.Right, true, ModifierKeys.None, 0));
            host.OnScoreMode = false;
            host.OnScores = true;
            songLayer.HandleKeyDown(new TimestampedKeyEvent(Key.Down, true, ModifierKeys.None, 0));

            host.CurrentScreen = ScreenState.Results;
            host.HasResultsJ4 = true;
            resultsLayer.HandleKeyDown(new TimestampedKeyEvent(Key.Right, true, ModifierKeys.None, 0));

            Assert.That(host.Calls, Is.EqualTo(new[]
            {
                "ScrollScores:-1", "ScrollList:-1", "ScoreMode:1", "ScoreRow:1", "ResultsJ4:1"
            }));
        }
    }
}
