using System.Collections.Generic;
using NUnit.Framework;
using OpenRT.Audio;

namespace OpenRT.Tests
{
    [TestFixture]
    public class VolumeControlStateTests
    {
        private sealed class FakeLevels : IVolumeLevels
        {
            public Dictionary<VolumeMeter, int> Values { get; } = new()
            {
                [VolumeMeter.Master] = 50,
                [VolumeMeter.Music] = 60,
                [VolumeMeter.Hitsounds] = 70,
                [VolumeMeter.Buttons] = 80
            };

            public int Writes { get; private set; }
            public bool Muted { get; set; }
            public int Get(VolumeMeter meter) => Values[meter];

            public void Set(VolumeMeter meter, int percent)
            {
                Values[meter] = percent;
                Writes++;
            }
        }

        private FakeLevels levels = null!;
        private VolumeControlState state = null!;

        [SetUp]
        public void SetUp()
        {
            levels = new FakeLevels();
            state = new VolumeControlState(levels);
        }

        // Shows the control at 0 ms and lets its first fade finish.
        private void Shown()
        {
            state.Step(1, 0);
            Assert.That(state.Visible, Is.True);
        }

        [Test]
        public void StartsHiddenWithNothingDrawn()
        {
            Assert.That(state.Visible, Is.False);
            Assert.That(state.IsDrawn(0), Is.False);
            Assert.That(state.Opacity(0), Is.EqualTo(0f));
            Assert.That(state.Selected, Is.EqualTo(VolumeMeter.Master));
        }

        [Test]
        public void TheFirstPressOnlyShowsTheControl()
        {
            state.Step(1, 1000);

            Assert.That(state.Visible, Is.True);
            Assert.That(levels.Values[VolumeMeter.Master], Is.EqualTo(50));
            Assert.That(levels.Writes, Is.Zero);
        }

        [Test]
        public void TheSecondPressChangesTheSelectedMeterByOnePercent()
        {
            Shown();
            state.Step(1, 500);
            state.Step(-1, 1000);

            Assert.That(levels.Values[VolumeMeter.Master], Is.EqualTo(50));
            Assert.That(levels.Writes, Is.EqualTo(2));
        }

        [Test]
        public void ThePressThatShowsDoesNotCountTowardTheStepSize()
        {
            Shown();
            state.Step(1, 100);

            Assert.That(levels.Values[VolumeMeter.Master], Is.EqualTo(51));
        }

        [Test]
        public void PressesInQuickSuccessionStepByOneTwoThreeAndThenFive()
        {
            Shown();
            var seen = new List<int>();
            for (int i = 0; i < 6; i++)
            {
                state.Step(1, 1000 + i * 50);
                seen.Add(levels.Values[VolumeMeter.Master]);
            }

            Assert.That(seen, Is.EqualTo(new[] { 51, 53, 56, 61, 66, 71 }));
        }

        [Test]
        public void APauseOf150MsStartsOverAtOnePercent()
        {
            Shown();
            state.Step(1, 1000);
            state.Step(1, 1050);
            state.Step(1, 1200);

            Assert.That(levels.Values[VolumeMeter.Master], Is.EqualTo(50 + 1 + 2 + 1));
        }

        [Test]
        public void APress149MsAfterThePreviousOneStillTakesTheLargerStep()
        {
            Shown();
            state.Step(1, 1000);
            state.Step(1, 1149);

            Assert.That(levels.Values[VolumeMeter.Master], Is.EqualTo(50 + 1 + 2));
        }

        [Test]
        public void SeveralNotchesAtOneInstantAccelerateToo()
        {
            Shown();
            state.Step(1, 1000);
            state.Step(1, 1000);
            state.Step(1, 1000);

            Assert.That(levels.Values[VolumeMeter.Master], Is.EqualTo(50 + 1 + 2 + 3));
        }

        [Test]
        public void LevelsStayBetween0And100()
        {
            Shown();
            levels.Values[VolumeMeter.Master] = 98;
            for (int i = 0; i < 4; i++) state.Step(1, 1000 + i * 50);
            Assert.That(levels.Values[VolumeMeter.Master], Is.EqualTo(100));

            levels.Values[VolumeMeter.Master] = 3;
            for (int i = 0; i < 4; i++) state.Step(-1, 2000 + i * 50);
            Assert.That(levels.Values[VolumeMeter.Master], Is.EqualTo(0));
        }

        [Test]
        public void APressAtTheLimitWritesNothingButKeepsTheControlShown()
        {
            Shown();
            levels.Values[VolumeMeter.Master] = 100;
            int writes = levels.Writes;

            state.Step(1, 900);
            state.Update(1800);

            Assert.That(levels.Writes, Is.EqualTo(writes));
            Assert.That(state.Visible, Is.True);
        }

        [Test]
        public void AStepOfZeroDirectionDoesNothing()
        {
            state.Step(0, 0);

            Assert.That(state.Visible, Is.False);
        }

        [Test]
        public void SelectMovesBetweenMetersOnlyWhileVisible()
        {
            Assert.That(state.Select(1, 0), Is.False);
            Assert.That(state.Selected, Is.EqualTo(VolumeMeter.Master));

            Shown();
            Assert.That(state.Select(1, 10), Is.True);
            Assert.That(state.Selected, Is.EqualTo(VolumeMeter.Music));
            state.Select(1, 20);
            state.Select(1, 30);
            Assert.That(state.Selected, Is.EqualTo(VolumeMeter.Buttons));
            state.Select(1, 40);
            Assert.That(state.Selected, Is.EqualTo(VolumeMeter.Buttons), "stops at the last meter");
            state.Select(-1, 50);
            Assert.That(state.Selected, Is.EqualTo(VolumeMeter.Hitsounds));
        }

        [Test]
        public void StepsChangeTheSelectedMeterOnly()
        {
            Shown();
            state.Select(1, 10);
            state.Step(1, 500);

            Assert.That(levels.Values[VolumeMeter.Music], Is.EqualTo(61));
            Assert.That(levels.Values[VolumeMeter.Master], Is.EqualTo(50));
        }

        [Test]
        public void TheMasterVolumeIsSelectedEachTimeTheControlOpens()
        {
            Shown();
            state.Select(1, 10);
            state.Update(2000);
            Assert.That(state.Visible, Is.False);

            state.Step(1, 3000);

            Assert.That(state.Selected, Is.EqualTo(VolumeMeter.Master));
        }

        [Test]
        public void HidesOneSecondAfterTheLastChange()
        {
            Shown();
            state.Step(1, 400);

            state.Update(1399);
            Assert.That(state.Visible, Is.True);
            state.Update(1400);
            Assert.That(state.Visible, Is.False);
        }

        [Test]
        public void SelectingAMeterRestartsTheHideTimer()
        {
            Shown();
            state.Select(1, 900);

            state.Update(1500);

            Assert.That(state.Visible, Is.True);
        }

        [Test]
        public void StaysWhileThePointerIsOverTheCardAndHidesASecondAfterItLeaves()
        {
            Shown();
            state.PointerMoved(true, VolumeMeter.Music, 100);

            state.Update(5000);
            Assert.That(state.Visible, Is.True);

            state.PointerMoved(false, null, 5000);
            state.Update(5999);
            Assert.That(state.Visible, Is.True);
            state.Update(6000);
            Assert.That(state.Visible, Is.False);
        }

        [Test]
        public void PointingAtAMeterSelectsIt()
        {
            Shown();

            state.PointerMoved(true, VolumeMeter.Hitsounds, 100);

            Assert.That(state.Selected, Is.EqualTo(VolumeMeter.Hitsounds));
        }

        [Test]
        public void PointingAtTheCardBetweenMetersKeepsTheSelection()
        {
            Shown();
            state.Select(1, 10);

            state.PointerMoved(true, null, 100);

            Assert.That(state.Selected, Is.EqualTo(VolumeMeter.Music));
            Assert.That(state.PointerOverCard, Is.True);
        }

        [Test]
        public void MovingThePointerOverTheCardOfAHiddenControlDoesNothing()
        {
            state.PointerMoved(true, VolumeMeter.Buttons, 100);

            Assert.That(state.Visible, Is.False);
            Assert.That(state.PointerOverCard, Is.False);
            Assert.That(state.Selected, Is.EqualTo(VolumeMeter.Master));
        }

        [Test]
        public void APressOnTheCardKeepsItShown()
        {
            Shown();
            state.Pressed(900);

            state.Update(1800);

            Assert.That(state.Visible, Is.True);
        }

        [Test]
        public void TogglingTheMuteFlipsItAndLeavesTheLevelsAlone()
        {
            Shown();

            state.ToggleMute(100);
            Assert.That(state.Muted, Is.True);
            Assert.That(levels.Values[VolumeMeter.Master], Is.EqualTo(50));
            Assert.That(levels.Writes, Is.Zero);

            state.ToggleMute(200);
            Assert.That(state.Muted, Is.False);
        }

        [Test]
        public void TogglingTheMuteKeepsTheControlShown()
        {
            Shown();
            state.ToggleMute(900);

            state.Update(1800);

            Assert.That(state.Visible, Is.True);
        }

        [Test]
        public void FadesInOver100Ms()
        {
            state.Step(1, 1000);

            Assert.That(state.Opacity(1000), Is.EqualTo(0f));
            Assert.That(state.Opacity(1050), Is.EqualTo(0.5f).Within(0.001f));
            Assert.That(state.Opacity(1100), Is.EqualTo(1f));
            Assert.That(state.Opacity(5000), Is.EqualTo(1f));
        }

        [Test]
        public void FadesOutOver100MsAndIsNotDrawnAfterwards()
        {
            Shown();
            state.Update(1000);

            Assert.That(state.Visible, Is.False);
            Assert.That(state.IsDrawn(1050), Is.True);
            Assert.That(state.Opacity(1050), Is.EqualTo(0.5f).Within(0.001f));
            Assert.That(state.IsDrawn(1100), Is.False);
            Assert.That(state.Opacity(1100), Is.EqualTo(0f));
        }

        [Test]
        public void ShowingAgainDuringTheFadeOutRisesFromTheCurrentOpacity()
        {
            Shown();
            state.Update(1000);

            state.Step(1, 1040);

            Assert.That(state.Visible, Is.True);
            Assert.That(state.Opacity(1040), Is.EqualTo(0.6f).Within(0.001f));
            Assert.That(state.Opacity(1080), Is.EqualTo(1f));
        }

        [Test]
        public void TheSnapshotIsNullUntilShownAndAfterTheFadeOut()
        {
            Assert.That(state.Snapshot(0), Is.Null);

            Shown();
            state.Update(1000);
            Assert.That(state.Snapshot(1050), Is.Not.Null);
            Assert.That(state.Snapshot(1100), Is.Null);
        }

        [Test]
        public void TheSnapshotCarriesTheOpacitySelectionMuteAndLevels()
        {
            Shown();
            state.Select(1, 10);
            state.ToggleMute(20);

            var snapshot = state.Snapshot(500)!;

            Assert.That(snapshot.Opacity, Is.EqualTo(1f));
            Assert.That(snapshot.Selected, Is.EqualTo(VolumeMeter.Music));
            Assert.That(snapshot.Muted, Is.True);
            Assert.That(snapshot.LevelOf(VolumeMeter.Master), Is.EqualTo(50));
            Assert.That(snapshot.LevelOf(VolumeMeter.Music), Is.EqualTo(60));
            Assert.That(snapshot.LevelOf(VolumeMeter.Hitsounds), Is.EqualTo(70));
            Assert.That(snapshot.LevelOf(VolumeMeter.Buttons), Is.EqualTo(80));
        }

        [Test]
        public void APressWhileFadingOutOnlyShowsItAgain()
        {
            Shown();
            state.Update(1000);
            int writes = levels.Writes;

            state.Step(1, 1040);

            Assert.That(levels.Writes, Is.EqualTo(writes));
        }
    }
}
