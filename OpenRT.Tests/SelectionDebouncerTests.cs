using NUnit.Framework;
using OpenRT.UI.Kit;

namespace OpenRT.Tests
{
    [TestFixture]
    public class SelectionDebouncerTests
    {
        [Test]
        public void NothingFiresWithoutAChange()
        {
            Assert.That(new SelectionDebouncer().TryFire(10_000), Is.False);
        }

        [Test]
        public void ItFiresOnceAfterTheDelay()
        {
            var debounce = new SelectionDebouncer(150);
            debounce.Changed(1000);

            Assert.That(debounce.TryFire(1149), Is.False);
            Assert.That(debounce.TryFire(1150), Is.True);
            Assert.That(debounce.TryFire(1200), Is.False, "a change fires once");
            Assert.That(debounce.IsPending, Is.False);
        }

        [Test]
        public void EachChangeRestartsTheWait()
        {
            var debounce = new SelectionDebouncer(150);
            debounce.Changed(1000);
            debounce.Changed(1100);

            Assert.That(debounce.TryFire(1200), Is.False);
            Assert.That(debounce.TryFire(1250), Is.True);
        }

        [Test]
        public void AHeldKeyDoublesTheWait()
        {
            var debounce = new SelectionDebouncer(150);
            debounce.Changed(1000);
            debounce.KeyRepeated(1000);

            Assert.That(debounce.TryFire(1200), Is.False);
            debounce.KeyRepeated(1280);
            Assert.That(debounce.TryFire(1299), Is.False);
            Assert.That(debounce.TryFire(1300), Is.True);
        }

        [Test]
        public void ALetGoKeyReturnsTheWaitToNormalOnceItsRepeatsStop()
        {
            var debounce = new SelectionDebouncer(150);
            debounce.KeyRepeated(1000);
            debounce.Changed(1100);

            Assert.That(debounce.TryFire(1250), Is.True, "the last repeat is more than the repeat window old");
        }

        [Test]
        public void CancelDropsAWaitingChange()
        {
            var debounce = new SelectionDebouncer(150);
            debounce.Changed(1000);
            debounce.Cancel();

            Assert.That(debounce.TryFire(5000), Is.False);
        }
    }
}
