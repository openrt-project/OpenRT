using System.Collections.Generic;
using System.IO;
using System.Numerics;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics.Fonts;
using OpenRT.Skinning;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>The judgment indicator at the top of the playfield: its curve, its place and the settings that govern it.</summary>
    [TestFixture]
    public class JudgmentIndicatorTests
    {
        private static BeatmapDifficulty Chart(params string[] keys)
        {
            var diff = new BeatmapDifficulty { Name = "Indicator" };
            // The notes lie far past every clock these tests use, so the playfield's automatic miss check never judges them.
            for (int i = 0; i < keys.Length; i++)
                diff.Notes.Add(new HitNote { Key = keys[i], StartTime = ChartTime.FromMilliseconds(100_000 + i * 500), TypeString = "tap" });
            return diff;
        }

        private static (PlayfieldDrawable Playfield, ScoreProcessor Scores, SkinManager Skins, BeatmapDifficulty Chart) Playfield(JudgmentPosition position = JudgmentPosition.TopOfPlayfield)
        {
            var skins = new SkinManager("TestSkins");
            skins.JudgmentPosition.Value = position;
            var scores = new ScoreProcessor();
            var playfield = new PlayfieldDrawable(skins, new AudioManager(), scores);
            var chart = Chart("A", "S", "D");
            playfield.LoadDifficulty(chart);
            return (playfield, scores, skins, chart);
        }

        [TestCase(0.0, 0.8f, 1f)]
        [TestCase(60.0, 0.95f, 1f)]
        [TestCase(120.0, 1.1f, 1f)]
        [TestCase(160.0, 1.05f, 1f)]
        [TestCase(200.0, 1.0f, 1f)]
        [TestCase(560.0, 1.0f, 1f)]
        [TestCase(680.0, 1.0f, 0.5f)]
        [TestCase(800.0, 1.0f, 0f)]
        public void TheIndicatorPopsInSettlesAndFadesOnItsCurve(double elapsedMs, float scale, float alpha)
        {
            Assert.That(JudgmentIndicator.Scale(elapsedMs), Is.EqualTo(scale).Within(1e-4f), "scale");
            Assert.That(JudgmentIndicator.Alpha(elapsedMs), Is.EqualTo(alpha).Within(1e-4f), "alpha");
        }

        [Test]
        public void TheIndicatorIsVisibleOnlyDuringItsLifetime()
        {
            Assert.That(JudgmentIndicator.IsVisible(-1.0), Is.False);
            Assert.That(JudgmentIndicator.IsVisible(0.0), Is.True);
            Assert.That(JudgmentIndicator.IsVisible(800.0), Is.True);
            Assert.That(JudgmentIndicator.IsVisible(800.5), Is.False);
        }

        [Test]
        public void ARealMillisecondLastsLongerOnTheChartClockAtAHigherRate()
        {
            Assert.That(JudgmentIndicator.ElapsedRealMs(1900.0, 1000.0, 1.5), Is.EqualTo(600.0).Within(1e-9));
            Assert.That(JudgmentIndicator.ChartLifetimeMs(1.5), Is.EqualTo(1200.0).Within(1e-9));
            Assert.That(JudgmentIndicator.ChartLifetimeMs(0.0), Is.EqualTo(800.0), "a rate that is not positive counts as 1");
        }

        [Test]
        public void EachJudgmentHasItsWordAndSize()
        {
            var expected = new (HitResult Result, string Text, float Size)[]
            {
                (HitResult.Marvelous, Texts.Play.FirstTierPopup(), 62f), (HitResult.Perfect, Texts.Play.SecondTierPopup(), 62f),
                (HitResult.Great, Texts.Play.ThirdTierPopup(), 58f),
                (HitResult.Good, Texts.Play.FourthTierPopup(), 54f), (HitResult.Bad, Texts.Play.FifthTierPopup(), 52f),
                (HitResult.Miss, Texts.Play.SixthTierPopup(), 50f)
            };
            foreach (var (result, text, size) in expected)
            {
                Assert.That(JudgmentIndicator.Text(result), Is.EqualTo(text), result.ToString());
                Assert.That(JudgmentIndicator.SizePx(result), Is.EqualTo(size), result.ToString());
            }
            Assert.That(JudgmentIndicator.Text(HitResult.None), Is.EqualTo(""));
        }

        [Test]
        public void WithoutAKeyboardTheIndicatorSitsAtTheDefaultKeyboardsPlaceOnTheCanvasAtEverySize()
        {
            var (full, fullScale) = JudgmentIndicator.Placement(null, 1920f, 1080f);
            Assert.That(full, Is.EqualTo(new Vector2(960f, 240f)));
            Assert.That(fullScale, Is.EqualTo(1f));

            var (small, smallScale) = JudgmentIndicator.Placement(null, 1280f, 720f);
            Assert.That(small.X, Is.EqualTo(640f).Within(1e-3f));
            Assert.That(small.Y, Is.EqualTo(160f).Within(1e-3f));
            Assert.That(smallScale, Is.EqualTo(2f / 3f).Within(1e-5f));

            // A wide window centres the canvas sideways; a tall one centres it downwards.
            Assert.That(JudgmentIndicator.Placement(null, 2560f, 1080f).Centre, Is.EqualTo(new Vector2(1280f, 240f)));
            Assert.That(JudgmentIndicator.Placement(null, 1920f, 1200f).Centre, Is.EqualTo(new Vector2(960f, 300f)));
        }

        [Test]
        public void ASizeInPointsRasterisesToTheCanvasPixelSize()
        {
            var drawn = new TextRasteriser(new TextLayout()).RasteriseGlyph("H", JudgmentIndicator.SizePx(HitResult.Perfect) * JudgmentIndicator.PointsPerPixel, true);
            float capitalHeight = drawn.Capital.Bottom - drawn.Capital.Top;

            // A capital letter is about 0.7 of the em square, so a 62 px em is a capital near 44 px.
            Assert.That(capitalHeight / 62f, Is.InRange(0.66f, 0.78f));
        }

        [Test]
        public void ANewJudgmentReplacesTheOneShown()
        {
            var (playfield, scores, _, chart) = Playfield();

            scores.ApplyJudgment(HitResult.Great, 5.0, 1000.0, "A", chart.Notes[0]);
            Assert.That(playfield.TopJudgmentResult, Is.EqualTo(HitResult.Great));

            scores.ApplyJudgment(HitResult.Miss, 170.0, 1100.0, "S", chart.Notes[1]);
            Assert.That(playfield.TopJudgmentResult, Is.EqualTo(HitResult.Miss));
            Assert.That(playfield.PopupCount, Is.EqualTo(0), "the top indicator is shown instead of a popup on the note");
        }

        [Test]
        public void TheDefaultIsTheTopOfThePlayfield()
        {
            Assert.That(new SkinManager("TestSkins").JudgmentPosition.Value, Is.EqualTo(JudgmentPosition.TopOfPlayfield));
        }

        [Test]
        public void TheSettingSwitchesBetweenTheIndicatorAndPopupsOnTheNotes()
        {
            var (playfield, scores, skins, chart) = Playfield();

            scores.ApplyJudgment(HitResult.Good, 40.0, 1000.0, "A", chart.Notes[0]);
            Assert.That(playfield.TopJudgmentResult, Is.EqualTo(HitResult.Good));
            Assert.That(playfield.PopupCount, Is.EqualTo(0));

            playfield.Flush();
            skins.JudgmentPosition.Value = JudgmentPosition.OnEachNote;
            scores.ApplyJudgment(HitResult.Good, 40.0, 1000.0, "A", chart.Notes[0]);
            Assert.That(playfield.TopJudgmentResult, Is.Null);
            Assert.That(playfield.PopupCount, Is.EqualTo(1));

            scores.ApplyJudgment(HitResult.Good, 40.0, 1100.0, "S", chart.Notes[1]);
            Assert.That(playfield.PopupCount, Is.EqualTo(2), "popups on notes still stack");
        }

        [TestCase(JudgmentPosition.TopOfPlayfield)]
        [TestCase(JudgmentPosition.OnEachNote)]
        public void MarvelousFollowsShowMarvelousAndPerfectIsShownByDefault(JudgmentPosition position)
        {
            var (playfield, scores, skins, chart) = Playfield(position);
            int Shown() => position == JudgmentPosition.TopOfPlayfield ? (playfield.TopJudgmentResult.HasValue ? 1 : 0) : playfield.PopupCount;

            scores.ApplyJudgment(HitResult.Marvelous, 0.0, 1000.0, "A", chart.Notes[0]);
            Assert.That(Shown(), Is.EqualTo(1), "marvelous is shown by default");

            playfield.Flush();
            skins.ShowMarvelousJudgments.Value = false;
            scores.ApplyJudgment(HitResult.Marvelous, 0.0, 1100.0, "S", chart.Notes[1]);
            Assert.That(Shown(), Is.EqualTo(0), "marvelous is hidden with Show marvelous off");

            scores.ApplyJudgment(HitResult.Perfect, 10.0, 1200.0, "D", chart.Notes[2]);
            Assert.That(Shown(), Is.EqualTo(1));
        }

        [TestCase(JudgmentPosition.TopOfPlayfield)]
        [TestCase(JudgmentPosition.OnEachNote)]
        public void HidePerfectHidesMarvelousAndPerfectButNotTheRest(JudgmentPosition position)
        {
            var (playfield, scores, skins, chart) = Playfield(position);
            int Shown() => position == JudgmentPosition.TopOfPlayfield ? (playfield.TopJudgmentResult.HasValue ? 1 : 0) : playfield.PopupCount;
            skins.ShowMarvelousJudgments.Value = true;
            skins.HidePerfectJudgments.Value = true;

            scores.ApplyJudgment(HitResult.Marvelous, 0.0, 1000.0, "A", chart.Notes[0]);
            scores.ApplyJudgment(HitResult.Perfect, 10.0, 1100.0, "S", chart.Notes[1]);
            Assert.That(Shown(), Is.EqualTo(0));

            scores.ApplyJudgment(HitResult.Great, 60.0, 1200.0, "D", chart.Notes[2]);
            Assert.That(Shown(), Is.EqualTo(1));
        }

        [Test]
        public void AHiddenJudgmentReplacesTheIndicatorWithNothing()
        {
            var (playfield, scores, skins, chart) = Playfield();
            skins.HidePerfectJudgments.Value = true;

            scores.ApplyJudgment(HitResult.Good, 40.0, 1000.0, "A", chart.Notes[0]);
            Assert.That(playfield.TopJudgmentResult, Is.EqualTo(HitResult.Good));
            scores.ApplyJudgment(HitResult.Perfect, 10.0, 1100.0, "S", chart.Notes[1]);

            Assert.That(playfield.TopJudgmentResult, Is.Null, "the earlier judgment is not current any more");
        }

        [Test]
        public void AHiddenMarvelousAlsoReplacesTheIndicator()
        {
            var (playfield, scores, skins, chart) = Playfield();
            skins.ShowMarvelousJudgments.Value = false;

            scores.ApplyJudgment(HitResult.Good, 40.0, 1000.0, "A", chart.Notes[0]);
            scores.ApplyJudgment(HitResult.Marvelous, 0.0, 1100.0, "S", chart.Notes[1]);

            Assert.That(playfield.TopJudgmentResult, Is.Null);
        }

        [Test]
        public void OnEachNoteAHiddenJudgmentSpawnsNothingAndLeavesTheOthers()
        {
            var (playfield, scores, skins, chart) = Playfield(JudgmentPosition.OnEachNote);
            skins.HidePerfectJudgments.Value = true;

            scores.ApplyJudgment(HitResult.Good, 40.0, 1000.0, "A", chart.Notes[0]);
            scores.ApplyJudgment(HitResult.Perfect, 10.0, 1100.0, "S", chart.Notes[1]);

            Assert.That(playfield.PopupCount, Is.EqualTo(1));
        }

        [Test]
        public void FlushClearsTheIndicator()
        {
            var (playfield, scores, _, chart) = Playfield();
            scores.ApplyJudgment(HitResult.Great, 5.0, 1000.0, "A", chart.Notes[0]);
            Assert.That(playfield.TopJudgmentResult, Is.Not.Null);

            playfield.Flush();

            Assert.That(playfield.TopJudgmentResult, Is.Null);
        }

        [Test]
        public void LoadingAChartClearsTheIndicator()
        {
            var (playfield, scores, _, chart) = Playfield();
            scores.ApplyJudgment(HitResult.Great, 5.0, 1000.0, "A", chart.Notes[0]);

            playfield.LoadDifficulty(Chart("D"));

            Assert.That(playfield.TopJudgmentResult, Is.Null);
        }

        [Test]
        public void TheIndicatorLastsEightHundredMillisecondsAtNormalSpeed()
        {
            var (playfield, scores, _, chart) = Playfield();
            scores.ApplyJudgment(HitResult.Great, 5.0, 1000.0, "A", chart.Notes[0]);

            playfield.Update(1800.0, 16.0);
            Assert.That(playfield.TopJudgmentResult, Is.EqualTo(HitResult.Great));

            playfield.Update(1801.0, 16.0);
            Assert.That(playfield.TopJudgmentResult, Is.Null);
        }

        [Test]
        public void TheIndicatorLastsTheSameRealTimeAtAHigherPlaybackRate()
        {
            var (playfield, scores, _, chart) = Playfield();
            playfield.PlaybackRate = 1.5;
            scores.ApplyJudgment(HitResult.Great, 5.0, 1000.0, "A", chart.Notes[0]);

            // 800 real milliseconds are 1200 chart milliseconds at 1.5x.
            playfield.Update(2200.0, 16.0);
            Assert.That(playfield.TopJudgmentResult, Is.EqualTo(HitResult.Great));

            playfield.Update(2201.0, 16.0);
            Assert.That(playfield.TopJudgmentResult, Is.Null);
        }

        [Test]
        public void TheIndicatorExpiresOnTheClockItIsDrawnWith()
        {
            var (playfield, scores, _, chart) = Playfield();
            playfield.RenderOffsetMs = 100.0;
            scores.ApplyJudgment(HitResult.Great, 5.0, 1000.0, "A", chart.Notes[0]);
            // Drawn at the update clock less the render offset, so its fade ends at 1900 on the update clock.
            playfield.Update(1850.0, 16.0);
            Assert.That(playfield.TopJudgmentResult, Is.EqualTo(HitResult.Great));
            playfield.Update(1901.0, 16.0);
            Assert.That(playfield.TopJudgmentResult, Is.Null);
        }

        [Test]
        public void AnIndicatorAheadOfARestartedClockExpires()
        {
            var (playfield, scores, _, chart) = Playfield();
            scores.ApplyJudgment(HitResult.Great, 5.0, 180_000.0, "A", chart.Notes[0]);

            playfield.Update(-1500.0, 16.0);

            Assert.That(playfield.TopJudgmentResult, Is.Null);
        }

        [Test]
        public void ANewerJudgmentSurvivesTheExpiryOfTheOldOne()
        {
            var (playfield, scores, _, chart) = Playfield();
            scores.ApplyJudgment(HitResult.Great, 5.0, 1000.0, "A", chart.Notes[0]);
            scores.ApplyJudgment(HitResult.Good, 40.0, 1700.0, "S", chart.Notes[1]);

            playfield.Update(2400.0, 16.0);

            Assert.That(playfield.TopJudgmentResult, Is.EqualTo(HitResult.Good), "700 ms old, so still on show");
        }

        [Test]
        public void ThePositionIsSavedByNameAndRestoredNextTime()
        {
            string dir = Path.Combine(Path.GetTempPath(), "openrt-judgment-position-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var reports = new List<string>();
                using (var store = new SettingsStore(dir, reports.Add))
                {
                    var position = new SkinManager("TestSkins").JudgmentPosition;
                    store.Bind("gameplay.judgmentPosition", position);
                    Assert.That(position.Value, Is.EqualTo(JudgmentPosition.TopOfPlayfield), "nothing saved yet keeps the default");
                    position.Value = JudgmentPosition.OnEachNote;
                    store.Flush();
                }

                using var next = new SettingsStore(dir, reports.Add);
                var restored = new SkinManager("TestSkins").JudgmentPosition;
                next.Bind("gameplay.judgmentPosition", restored);

                Assert.That(restored.Value, Is.EqualTo(JudgmentPosition.OnEachNote));
                Assert.That(File.ReadAllText(Path.Combine(dir, SettingsStore.FileName)), Does.Contain("\"OnEachNote\""));
                Assert.That(reports, Is.Empty);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        [Test]
        public void ThePositionLabelsAreDistinctAndInDeclarationOrder()
        {
            var labels = SettingsLabels.EnumOptions<JudgmentPosition>(SettingsLabels.JudgmentPosition);

            Assert.That(labels, Is.EqualTo(new[] { Texts.Settings.JudgmentPositionPlayfield(), Texts.Settings.JudgmentPositionNote() }));
        }

        [Test]
        public void TheSettingsScreenOffersThePositionDropdownAboveTheSizeRow()
        {
            var dir = Path.Combine(Path.GetTempPath(), "openrt-judgment-screen-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var skins = new SkinManager(Path.Combine(dir, "Skins"));
            using var audio = new AudioManager();
            try
            {
                var screen = new SettingsScreen(new SettingsEnvironment(
                    skins, audio, () => new[] { "default" }, () => "default", _ => { }, () => true, () => { }, () => { }), () => { });
                screen.SelectSection(Texts.Settings.SectionDuringPlay());
                screen.OpenDropdown(Texts.Settings.JudgmentPosition(), 0);
                Assert.That(screen.FocusedRow, Is.EqualTo(Texts.Settings.JudgmentPosition()));

                // Escape closes the list, Down moves to the next row, and Right steps the dropdown to its second option.
                screen.HandleKey(Key.Escape, ModifierKeys.None);
                screen.HandleKey(Key.Right, ModifierKeys.None);
                Assert.That(skins.JudgmentPosition.Value, Is.EqualTo(JudgmentPosition.OnEachNote));

                screen.HandleKey(Key.Down, ModifierKeys.None);
                Assert.That(screen.FocusedRow, Is.EqualTo(Texts.Settings.JudgmentSize()));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }
    }
}
