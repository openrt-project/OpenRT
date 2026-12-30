using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Formats;
using OpenRT.Graphics;
using OpenRT.Localization;
using OpenRT.Rating;
using OpenRT.Storage;
using OpenRT.Tests.Localization;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;

namespace OpenRT.Tests
{
    /// <summary>
    /// Song select asks for its words as it draws, also for what it loaded before: a saved play, a chart whose file gives
    /// no title or mapper, and the modes of the header.
    /// </summary>
    [TestFixture]
    public class SongSelectWordsTests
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

        // A view as the game loads it: the chart carries the loader's stand-in names and the row is a stored play.
        private static SongSelectView LoadedView()
        {
            var view = MenuRailScenes.Build(UiCapture.BuildVsrgSampleCharts(), MenuRailScenes.FourModes);
            var unnamed = new BeatmapMeta();
            var chart = view.Selected! with
            {
                Title = unnamed.SongName,
                Artist = unnamed.ArtistName,
                Mapper = unnamed.Mapper,
                Rating = ShownRating.Unrated(RatingKind.Vsrg)
            };
            const string profileId = "0123456789abcdef0123456789abcdef";
            var now = new DateTimeOffset(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);
            var play = new PlayRecord
            {
                ReplayPath = "Replays/2026-07/play.ortr",
                ProfileId = profileId,
                PlayedAtUtc = "2026-07-15T11:50:00Z",
                Ruleset = (int)OrtrReplay.RulesetOpenRt,
                Grade = "A",
                Score = 7_500_000,
                Accuracy = 94.20,
                MaxCombo = 412,
                JudgeLevel = 7,
                RatePermille = 1000,
                R7Grade = "S"
            };
            return view with
            {
                Theme = chart,
                Selected = chart,
                SetCharts = new[] { chart },
                Rows = new[] { chart },
                Scores = new[] { Game.ProjectScoreRow(play, isR7: false, now, currentProfileId: profileId) },
                ScoreState = ScoreListState.Ready,
                Player = new NowPlaying(unnamed.SongName, unnamed.ArtistName, 51_000, 134_000, MusicPlayerState.Playing, CanPrevious: true, CanNext: true)
            };
        }

        private static List<string> Draw(SongSelectView view)
        {
            var theme = PreviewTheme.For(canvas!.Shipped, new UiPreferences { Mode = ThemeMode.Light });
            return canvas.DrawAndRecord("song-select-words", r =>
                PreviewScreens.SongSelect(r, theme, view, canvas.Images, UiCapture.Width, UiCapture.Height)).Texts.Select(t => t.Text).ToList();
        }

        [Test]
        public void EveryKindOfRatingIsDrawnUnderItsOwnName()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var view = LoadedView();
            List<string> Rated(RatingKind kind, double value)
            {
                var chart = view.Selected! with { Rating = ShownRating.Rated(kind, value) };
                return Draw(view with { Theme = chart, Selected = chart, SetCharts = new[] { chart }, Rows = new[] { chart } });
            }

            var rhythm = Rated(RatingKind.Rhythm, 24.37);
            var official = Rated(RatingKind.Official, 8.17);
            var keymode = Rated(RatingKind.Vsrg, 12.5);

            Assert.Multiple(() =>
            {
                Assert.That(rhythm, Has.Some.EqualTo(Texts.SongSelect.GameRatingShort("24.37")));
                Assert.That(rhythm, Has.Some.EqualTo(Texts.SongSelect.GameRating()).IgnoreCase);
                Assert.That(official, Has.Some.EqualTo(Texts.SongSelect.OriginalRating()).IgnoreCase);
                Assert.That(official, Has.None.EqualTo(Texts.SongSelect.GameRating()).IgnoreCase);
                Assert.That(official, Has.None.EqualTo(Texts.SongSelect.GameRatingShort("8.17")), "only the Rhythm Rating is marked");
                Assert.That(keymode, Has.Some.EqualTo(Texts.Common.ChartDifficulty()).IgnoreCase);
            });
        }

        [Test]
        public void TheWordsAreChosenAsTheyAreDrawn()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var view = LoadedView();

            var before = Draw(view);

            Assert.Multiple(() =>
            {
                foreach (string word in new[]
                {
                    Texts.Common.SongTitleMissing(), Texts.Common.ArtistNameMissing(), Texts.Common.ChartAuthor(Texts.Common.MapperNameMissing()),
                    Texts.Common.RatingMissing(), Texts.Common.PlayerUnnamed(),
                    Texts.Common.TypingMode(), Texts.Sidebar.ChooseSong(), Texts.SongSelect.ScoreList(), Texts.SongSelect.NoteCount()
                })
                {
                    Assert.That(before, Has.Some.EqualTo(word).IgnoreCase);
                }
            });

            // The details and the rows draw the new words too: only the old ones being gone shows that the player asked.
            string oldTitle = Texts.Common.SongTitleMissing(), oldArtist = Texts.Common.ArtistNameMissing();
            using var folder = new TextFolder();
            folder.Write("en", "common",
                "common-song-title-missing = Nameless\ncommon-artist-name-missing = No one\n" +
                "common-mapper-name-missing = Nobody\ncommon-chart-author = by { $mapper }\n" +
                "common-rating-missing = No rank\ncommon-player-unnamed = Somebody\ncommon-typing-mode = Letters\n");
            folder.Write("en", "sidebar", "sidebar-choose-song = Go\n");
            folder.Write("en", "song-select", "song-select-score-list = Records\nsong-select-note-count = Taps\n");
            using var used = TextStore.Use(TextSet.Read(folder.Path, TextSet.English, _ => { }, FluentFiles.ReadBuiltIn()));

            // The same view, which has been drawn before.
            var after = Draw(view);

            Assert.Multiple(() =>
            {
                foreach (string word in new[]
                {
                    "Nameless", "No one", "by Nobody", "No rank", "Somebody", "Letters", "Go", "Records", "Taps"
                })
                {
                    Assert.That(after, Has.Some.EqualTo(word).IgnoreCase);
                }
                Assert.That(after, Has.None.EqualTo(oldTitle));
                Assert.That(after, Has.None.EqualTo(oldArtist));
            });
        }
    }
}
