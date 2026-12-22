using NUnit.Framework;
using OpenRT.UI.Notifications;

namespace OpenRT.Tests
{
    [TestFixture]
    public class ToastMotionTests
    {
        [Test]
        public void AToastWithoutASlotIsMoving()
        {
            Assert.That(NotificationOverlay.IsMoving(new NotificationToast()), Is.True);
        }

        [Test]
        public void AToastSlidingInOrMakingRoomIsMoving()
        {
            Assert.That(NotificationOverlay.IsMoving(new NotificationToast { Placed = true, Slide = 120f }), Is.True);
            Assert.That(NotificationOverlay.IsMoving(new NotificationToast { Placed = true, TargetOffset = 80f, CurrentOffset = 12f }), Is.True);
        }

        [Test]
        public void AToastWithinHalfAUnitOfItsSlotIsAtRest()
        {
            var toast = new NotificationToast { Placed = true, Slide = 0.3f, TargetOffset = 80f, CurrentOffset = 79.7f };

            Assert.That(NotificationOverlay.IsMoving(toast), Is.False);
        }
    }
}
