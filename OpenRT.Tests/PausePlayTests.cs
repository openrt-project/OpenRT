using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Input;
using OpenRT.Skinning;
using OpenRT.Timing;
using OpenRT.UI.Screens;

namespace OpenRT.Tests
{
    /// <summary>Pausing a play: the clock and the music stand still, nothing is judged, holds survive a pause by the rules of PlayfieldDrawable.PauseHolds, and a retry waits the retry delay.</summary>
    [TestFixture]
    public class PausePlayTests
    {
        /// <summary>A track that moves with a fake wall clock while it plays and stands still while it does not.</summary>
        private sealed class FakeTrack : IClock
        {
            private readonly System.Func<double> wall;
            private double position;
            private double startedAt;

            public FakeTrack(System.Func<double> wall)
            {
                this.wall = wall;
            }

            public double Rate => 1.0;
            public bool IsRunning { get; private set; }
            public double CurrentTime => IsRunning ? position + (wall() - startedAt) : position;

            public void Play(double from)
            {
                position = from;
                startedAt = wall();
                IsRunning = true;
            }

            public void Pause()
            {
                position = CurrentTime;
                IsRunning = false;
            }

            public void Resume()
            {
                startedAt = wall();
                IsRunning = true;
            }
        }

        private double wall;
        private FakeTrack track = null!;
        private LeadInClock leadIn = null!;
        private InterpolatingFramedClock master = null!;

        [SetUp]
        public void SetUp()
        {
            wall = 10_000.0;
            track = new FakeTrack(() => wall);
            leadIn = new LeadInClock(track, track.Play, 1500.0, () => wall, track.Pause, track.Resume);
            master = new InterpolatingFramedClock();
            // It smooths the frames by a stopwatch of its own. On the test's wall time, a frame takes as long as Frames says.
            var frameTime = new FakeTrack(() => wall);
            frameTime.Play(0.0);
            typeof(InterpolatingFramedClock).GetField("realtimeClock", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(master, new FramedClock(frameTime));
            master.ChangeSource(leadIn);
        }

        private void Frames(int count, double wallStepMs)
        {
            for (int i = 0; i < count; i++)
            {
                wall += wallStepMs;
                leadIn.Update();
                master.ProcessFrame();
            }
        }

        [Test]
        public void NoChartTimePassesWhilePausedDuringTheLeadIn()
        {
            Frames(10, 16.0);
            leadIn.Pause();
            Frames(2, 16.0);
            double frozen = master.CurrentTime;
            Assert.That(frozen, Is.LessThan(0.0), "still in the lead-in");

            Frames(200, 16.0);

            Assert.That(master.CurrentTime, Is.EqualTo(frozen), "3 s of wall time changed nothing");
            Assert.That(master.IsRunning, Is.False);
            Assert.That(leadIn.Started, Is.False, "the delay running out while paused does not start the track");
        }

        [Test]
        public void TheLeadInResumesWithTheDelayItHadLeft()
        {
            Frames(10, 100.0);
            double before = leadIn.CurrentTime;
            leadIn.Pause();
            wall += 60_000.0;
            Assert.That(leadIn.CurrentTime, Is.EqualTo(before), "a minute of pause");

            leadIn.Resume();

            Assert.That(leadIn.CurrentTime, Is.EqualTo(before).Within(1e-9));
            wall += 499.0;
            leadIn.Update();
            Assert.That(leadIn.Started, Is.False);
            wall += 2.0;
            leadIn.Update();
            Assert.That(leadIn.Started, Is.True, "the remaining 500 ms ran out");
        }

        [Test]
        public void NoChartTimePassesWhilePausedDuringPlayAndPlayResumesFromThere()
        {
            leadIn.StartAt(0.0);
            Frames(30, 16.0);
            Assert.That(master.CurrentTime, Is.GreaterThan(400.0));

            leadIn.Pause();
            Frames(3, 16.0);
            double frozen = master.CurrentTime;
            Frames(500, 16.0);

            Assert.That(master.CurrentTime, Is.EqualTo(frozen), "8 s of wall time changed nothing");
            Assert.That(master.ElapsedFrameTime, Is.EqualTo(0.0));
            Assert.That(track.IsRunning, Is.False, "the music is stopped");

            leadIn.Resume();
            Frames(10, 16.0);

            Assert.That(track.IsRunning, Is.True);
            Assert.That(master.CurrentTime, Is.EqualTo(frozen + 160.0).Within(40.0), "play continues from where it stopped, not from the wall time passed");
        }

        [Test]
        public void PausingTwiceStopsTheTrackOnceAndResumingAUnpausedClockDoesNothing()
        {
            int pauses = 0, resumes = 0;
            var clock = new LeadInClock(track, track.Play, 0.0, () => wall, () => pauses++, () => resumes++);
            clock.StartAt(0.0);

            clock.Resume();
            clock.Pause();
            clock.Pause();
            clock.Resume();
            clock.Resume();

            Assert.That(pauses, Is.EqualTo(1));
            Assert.That(resumes, Is.EqualTo(1));
        }

        [Test]
        public void PausingBeforeTheTrackStartedNeverTouchesTheTrack()
        {
            int pauses = 0, resumes = 0;
            var clock = new LeadInClock(track, track.Play, 1500.0, () => wall, () => pauses++, () => resumes++);

            clock.Pause();
            clock.Resume();

            Assert.That(pauses + resumes, Is.EqualTo(0), "resuming must not start music that is still waiting out the delay");
        }

        // ---------------------------------------------------------------- held keys

        private static (PlayfieldDrawable Playfield, ScoreProcessor Scores, BeatmapDifficulty Chart) PlayfieldWithAHold()
        {
            var scores = new ScoreProcessor();
            var playfield = new PlayfieldDrawable(new SkinManager("TestSkins"), new AudioManager(), scores);
            var chart = new BeatmapDifficulty { Name = "Pause" };
            chart.Notes.Add(new HitNote { Key = "A", StartTime = ChartTime.FromMilliseconds(1000), EndTime = ChartTime.FromMilliseconds(3000), TypeString = "hold" });
            chart.Notes.Add(new HitNote { Key = "A", StartTime = ChartTime.FromMilliseconds(5000), TypeString = "tap" });
            playfield.LoadDifficulty(chart);
            return (playfield, scores, chart);
        }

        [Test]
        public void AHoldWhoseKeyStaysDownThroughAPauseCarriesOn()
        {
            var (playfield, scores, chart) = PlayfieldWithAHold();
            playfield.HandleKeyDown("A", 1000.0);

            playfield.PauseHolds(1500.0);
            playfield.ResumeHolds();
            playfield.Update(1500.0 + scores.WindowMiss + 50.0, 16.0);

            Assert.That(chart.Notes[0].Holding, Is.True);
            Assert.That(scores.CountMiss, Is.EqualTo(0));

            playfield.HandleKeyUp("A", 3000.0);
            Assert.That(scores.CountMiss, Is.EqualTo(0), "let go at its end after the pause, as without one");
        }

        [Test]
        public void AHoldLetGoDuringAPauseCarriesOnWhenPressedAgainWithinTheMissWindowAfterTheResume()
        {
            var (playfield, scores, chart) = PlayfieldWithAHold();
            playfield.HandleKeyDown("A", 1000.0);
            playfield.PauseHolds(1500.0);

            playfield.HandleKeyUp("A", 1500.0);
            Assert.That(scores.CountMiss, Is.EqualTo(0), "not judged while paused");
            playfield.ResumeHolds();

            playfield.HandleKeyDown("A", 1600.0);

            Assert.That(chart.Notes[0].Holding, Is.True, "pressing again within the window carries the hold on");
            playfield.Update(1500.0 + scores.WindowMiss + 1.0 + InputTiming.LateInputMs, 16.0);
            Assert.That(scores.CountMiss, Is.EqualTo(0));
        }

        [Test]
        public void AHoldLetGoDuringAPauseAndNotPressedAgainCountsAsLetGoAtThePause()
        {
            var (playfield, scores, chart) = PlayfieldWithAHold();
            playfield.HandleKeyDown("A", 1000.0);
            playfield.PauseHolds(1500.0);
            playfield.HandleKeyUp("A", 1500.0);
            playfield.ResumeHolds();

            // A play settles what is overdue this far behind its clock.
            playfield.Update(1500.0 + scores.WindowMiss + InputTiming.LateInputMs, 16.0);
            Assert.That(scores.CountMiss, Is.EqualTo(0), "the window is still open");
            playfield.Update(1500.0 + scores.WindowMiss + 1.0 + InputTiming.LateInputMs, 16.0);

            Assert.That(scores.CountMiss, Is.EqualTo(1), "released long before the end: a miss, as any early release");
            Assert.That(chart.Notes[0].ReleasedWithMiss, Is.True);
            Assert.That(chart.Notes[0].ReleaseTimeMs, Is.EqualTo(1500.0), "counted at the pause, not at the resume");
        }

        [Test]
        public void APausePastTheHoldsEndLessTheMissWindowCostsNoMiss()
        {
            var (playfield, scores, chart) = PlayfieldWithAHold();
            playfield.HandleKeyDown("A", 1000.0);
            playfield.PauseHolds(2950.0);
            playfield.HandleKeyUp("A", 2950.0);
            playfield.ResumeHolds();

            playfield.Update(2950.0 + scores.WindowMiss + 1.0 + InputTiming.LateInputMs, 16.0);

            Assert.That(scores.CountMiss, Is.EqualTo(0), "the pause came within the miss window of the hold's end");
            Assert.That(chart.Notes[0].ReleasedWithMiss, Is.False);
        }

        [Test]
        public void PausingAgainDoesNotMoveTheWindowOfAHoldLetGoInAnEarlierPause()
        {
            var (playfield, scores, chart) = PlayfieldWithAHold();
            playfield.HandleKeyDown("A", 1000.0);
            playfield.PauseHolds(1500.0);
            playfield.HandleKeyUp("A", 1500.0);
            playfield.ResumeHolds();
            playfield.PauseHolds(1500.0 + scores.WindowMiss - 5.0);
            playfield.ResumeHolds();

            playfield.HandleKeyDown("A", 1500.0 + scores.WindowMiss + 1.0);

            Assert.That(chart.Notes[0].Holding, Is.False, "the window still ends a miss window after the first pause");
        }

        [Test]
        public void TappingPauseTwiceToFreeAFingerDoesNotKeepAHoldThatWasLetGo()
        {
            var (playfield, scores, chart) = PlayfieldWithAHold();
            playfield.HandleKeyDown("A", 1000.0);

            playfield.PauseHolds(1100.0);
            playfield.HandleKeyUp("A", 1100.0);
            playfield.ResumeHolds();
            playfield.Update(1100.0 + scores.WindowMiss + 1.0 + InputTiming.LateInputMs, 16.0);

            Assert.That(chart.Notes[0].Holding, Is.False);
            Assert.That(scores.CountMiss, Is.EqualTo(1), "no free head hit: the lifted finger counts as an early release");
        }

        [Test]
        public void AKeyLiftedDuringAPauseAndPressedAfterTheWindowHitsTheNextNoteNormally()
        {
            var (playfield, _, chart) = PlayfieldWithAHold();
            playfield.HandleKeyDown("A", 1000.0);
            playfield.PauseHolds(1500.0);
            playfield.HandleKeyUp("A", 1500.0);
            playfield.ResumeHolds();

            playfield.HandleKeyDown("A", 5000.0);

            Assert.That(chart.Notes[1].Hit, Is.True);
        }

        // ---------------------------------------------------------------- retry delay

        [Test]
        public void ARetryWaitsTheRetryDelayAndAFirstStartTheInitialDelay()
        {
            Assert.That(PlayStartDelay.LeadInMs(PlayStart.First, 1500, 400), Is.EqualTo(1500));
            Assert.That(PlayStartDelay.LeadInMs(PlayStart.Retry, 1500, 400), Is.EqualTo(400));
            Assert.That(PlayStartDelay.LeadInMs(PlayStart.Retry, 1500, 0), Is.EqualTo(0), "a retry delay of 0 starts at once");
        }

        // ---------------------------------------------------------------- cursor

        [Test]
        public void TheCursorIsHiddenOnlyWhileAPlayRunsWithNoOverlay()
        {
            Assert.That(CursorRule.IsVisible(ScreenState.Gameplay, paused: false), Is.False);

            Assert.That(CursorRule.IsVisible(ScreenState.Gameplay, paused: true), Is.True, "the pause menu is clicked");
            Assert.That(CursorRule.IsVisible(ScreenState.Results, paused: false), Is.True);
            Assert.That(CursorRule.IsVisible(ScreenState.SongSelect, paused: false), Is.True);
            Assert.That(CursorRule.IsVisible(ScreenState.Gameplay, paused: false, settingsOpen: true), Is.True, "Ctrl+O opens settings over a play");
            Assert.That(CursorRule.IsVisible(ScreenState.Gameplay, paused: false, galleryOpen: true), Is.True);
        }

        [TestCase(ScreenState.SongSelect)]
        [TestCase(ScreenState.Results)]
        public void EveryScreenButThePlayShowsTheCursorPausedOrNot(ScreenState screen)
        {
            Assert.That(CursorRule.IsVisible(screen, paused: false), Is.True);
            Assert.That(CursorRule.IsVisible(screen, paused: true), Is.True);
        }

        // ---------------------------------------------------------------- hold meter placement

        [TestCase(1920, 1080, 141.5f)]
        [TestCase(1600, 900, 161.1f)]
        [TestCase(1280, 720, 190.5f)]
        [TestCase(2560, 1440, 140f)]
        [TestCase(1920, 1200, 140f)]
        public void TheHoldMeterSitsBelowTheSongTitleRowInEveryWindowSize(int width, int height, float expectedCentreY)
        {
            var (scale, _, offsetY) = OpenRT.Graphics.VeldridRenderer.Letterbox(width, height, 1920f, 1080f);

            float centreY = UI.Screens.HoldMeterView.CentreYFor(scale, offsetY);

            Assert.That(centreY, Is.EqualTo(expectedCentreY).Within(0.1f));
            float discTopPx = (centreY - 43.5f + offsetY) * scale;
            Assert.That(discTopPx, Is.GreaterThanOrEqualTo(98f - 0.01f), "the disc starts below the title row (bottom at 92 px) and its gap");
        }

        // ---------------------------------------------------------------- pause menu

        [Test]
        public void ThePauseMenuListsResumeRetryAndBackWithResumeFocusedFirst()
        {
            var menu = new PauseMenu();

            Assert.That(PauseMenu.Actions, Is.EqualTo(new[] { PauseAction.Resume, PauseAction.Retry, PauseAction.BackToSongSelect }));
            Assert.That(menu.FocusedAction, Is.EqualTo(PauseAction.Resume));
        }

        [Test]
        public void ThePauseMenuFocusWrapsAndResetGoesBackToResume()
        {
            var menu = new PauseMenu();
            var seen = new List<PauseAction>();

            for (int i = 0; i < 4; i++)
            {
                menu.MoveFocus(1);
                seen.Add(menu.FocusedAction);
            }
            Assert.That(seen, Is.EqualTo(new[] { PauseAction.Retry, PauseAction.BackToSongSelect, PauseAction.Resume, PauseAction.Retry }));

            menu.MoveFocus(-1);
            menu.MoveFocus(-1);
            Assert.That(menu.FocusedAction, Is.EqualTo(PauseAction.BackToSongSelect));

            menu.Reset();
            Assert.That(menu.FocusedAction, Is.EqualTo(PauseAction.Resume));
        }

        [Test]
        public void ThePauseMenuButtonsAreCenteredOnTheCanvasInOrder()
        {
            float? previousY = null;
            foreach (var action in PauseMenu.Actions)
            {
                float? found = null;
                for (float y = 0f; y < PauseMenu.CanvasHeight; y += 2f)
                {
                    if (PauseMenu.ActionAt(new System.Numerics.Vector2(PauseMenu.CanvasWidth / 2f, y)) == action)
                    {
                        found = y;
                        break;
                    }
                }
                Assert.That(found, Is.Not.Null, $"{action} has a place on the card");
                if (previousY is { } above) Assert.That(found!.Value, Is.GreaterThan(above), "the buttons are stacked top to bottom");
                previousY = found;
            }
            Assert.That(PauseMenu.ActionAt(new System.Numerics.Vector2(10f, 10f)), Is.Null);
        }
    }
}
