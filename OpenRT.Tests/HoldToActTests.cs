using NUnit.Framework;
using OpenRT.Input;

namespace OpenRT.Tests
{
    [TestFixture]
    public class HoldToActTests
    {
        private const int Hold = 3000;

        [Test]
        public void TheMeterFillsOverTheHoldTimeAndActsOnlyWhenFull()
        {
            var holds = new HoldToAct();
            holds.Press(HoldAction.Pause, repeat: false, 1000, Hold);

            Assert.That(holds.Progress(HoldAction.Pause, 1000), Is.EqualTo(0f));
            Assert.That(holds.Progress(HoldAction.Pause, 2500), Is.EqualTo(0.5f).Within(1e-6));
            Assert.That(holds.Tick(3999), Is.Null, "one millisecond short");
            Assert.That(holds.Tick(4000), Is.EqualTo(HoldAction.Pause));
        }

        [Test]
        public void AnActionFiresOnceAndClearsEveryMeter()
        {
            var holds = new HoldToAct();
            holds.Press(HoldAction.Pause, false, 0, Hold);
            holds.Press(HoldAction.Retry, false, 500, Hold);

            Assert.That(holds.Tick(3000), Is.EqualTo(HoldAction.Pause));

            Assert.That(holds.Tick(3500), Is.Null, "the other key's hold was dropped with it");
            Assert.That(holds.Strongest(3500), Is.Null);
        }

        [Test]
        public void AnEarlyReleaseDrainsAFullMeterInTwoHundredMilliseconds()
        {
            var holds = new HoldToAct();
            holds.Press(HoldAction.Retry, false, 0, Hold);

            Assert.That(holds.Release(HoldAction.Retry, 1500), Is.False);

            Assert.That(holds.Progress(HoldAction.Retry, 1500), Is.EqualTo(0.5f).Within(1e-6));
            Assert.That(holds.Progress(HoldAction.Retry, 1550), Is.EqualTo(0.25f).Within(1e-6), "a full meter drains in 200 ms, so a half one in 100");
            Assert.That(holds.Progress(HoldAction.Retry, 1600), Is.EqualTo(0f));
            Assert.That(holds.Progress(HoldAction.Retry, 9000), Is.EqualTo(0f));
            Assert.That(holds.Tick(9000), Is.Null, "a released hold never acts");
        }

        [Test]
        public void AReleaseAfterTheHoldTimeActsEvenIfNoTickSawItFull()
        {
            var holds = new HoldToAct();
            holds.Press(HoldAction.Pause, false, 0, Hold);

            Assert.That(holds.Release(HoldAction.Pause, 3000), Is.True);
        }

        [Test]
        public void AKeyRepeatNeverStartsRestartsOrExtendsAHold()
        {
            var holds = new HoldToAct();
            Assert.That(holds.Press(HoldAction.Pause, repeat: true, 0, Hold), Is.False);
            Assert.That(holds.Strongest(10), Is.Null, "a repeat alone starts nothing");

            holds.Press(HoldAction.Pause, false, 100, Hold);
            holds.Press(HoldAction.Pause, repeat: true, 2000, Hold);
            holds.Press(HoldAction.Pause, false, 2500, Hold);

            Assert.That(holds.Tick(3099), Is.Null);
            Assert.That(holds.Tick(3100), Is.EqualTo(HoldAction.Pause), "counted from the first press");
        }

        [Test]
        public void AHoldTimeOfZeroActsOnThePress()
        {
            var holds = new HoldToAct();

            Assert.That(holds.Press(HoldAction.Retry, false, 500, 0), Is.True);
            Assert.That(holds.Strongest(500), Is.Null, "there is no meter to show");
            Assert.That(holds.Press(HoldAction.Retry, repeat: true, 520, 0), Is.False, "a repeat does not act again");
        }

        [Test]
        public void EscAndTheRetryKeyAreIndependent()
        {
            var holds = new HoldToAct();
            holds.Press(HoldAction.Pause, false, 0, Hold);
            holds.Press(HoldAction.Retry, false, 1000, Hold);
            holds.Release(HoldAction.Pause, 1000);

            Assert.That(holds.Progress(HoldAction.Retry, 2000), Is.EqualTo(1f / 3f).Within(1e-6), "releasing Esc leaves the retry meter filling");
            Assert.That(holds.Strongest(2000)!.Value.Action, Is.EqualTo(HoldAction.Retry));
            Assert.That(holds.Tick(4000), Is.EqualTo(HoldAction.Retry));
        }

        [Test]
        public void APressWhileTheMeterDrainsContinuesFromWhereItHasDrainedTo()
        {
            var holds = new HoldToAct();
            holds.Press(HoldAction.Pause, false, 0, Hold);
            holds.Release(HoldAction.Pause, 3000 - 1);
            float drained = holds.Progress(HoldAction.Pause, 3000 - 1 + 100);
            Assert.That(drained, Is.EqualTo(0.5f).Within(0.01f));

            holds.Press(HoldAction.Pause, false, 3000 - 1 + 100, Hold);

            Assert.That(holds.Progress(HoldAction.Pause, 3000 - 1 + 100), Is.EqualTo(drained).Within(0.001f), "no jump in the meter");
            Assert.That(holds.Tick(3000 - 1 + 100 + 1500), Is.Null);
            Assert.That(holds.Tick(3000 - 1 + 100 + 1502), Is.EqualTo(HoldAction.Pause), "only the rest of the hold remains");
        }

        [Test]
        public void ReleasingEveryKeyDrainsThemAllAsAWindowFocusLossDoes()
        {
            var holds = new HoldToAct();
            holds.Press(HoldAction.Pause, false, 0, Hold);
            holds.Press(HoldAction.Retry, false, 0, Hold);

            holds.ReleaseAll(1000);

            Assert.That(holds.Tick(10_000), Is.Null);
            Assert.That(holds.Strongest(1200), Is.Null);
        }

        [Test]
        public void ResetEmptiesEveryMeterAtOnce()
        {
            var holds = new HoldToAct();
            holds.Press(HoldAction.Pause, false, 0, Hold);
            holds.Reset();

            Assert.That(holds.Progress(HoldAction.Pause, 1000), Is.EqualTo(0f));
            Assert.That(holds.Tick(5000), Is.Null);
        }
    }
}
