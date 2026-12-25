using System.ComponentModel;
using OpenRT.Configuration;

namespace OpenRT.Tests
{
    public class FilePickerTests
    {
        [Test]
        [Platform("Win")]
        public async Task ADialogAskedForOnTheThreadPoolGetsASingleThreadedApartment()
        {
            var (caller, dialog) = await Task.Run(() =>
                (Thread.CurrentThread.GetApartmentState(), FilePicker.OnDialogThread(() => Thread.CurrentThread.GetApartmentState())));

            Assert.That(caller, Is.Not.EqualTo(ApartmentState.STA), "the thread pool has no such apartment, so the picker has to bring one");
            Assert.That(dialog, Is.EqualTo(ApartmentState.STA));
        }

        [Test]
        public void AFailedDialogThrowsItsOwnErrorToTheCaller()
        {
            var thrown = Assert.Throws<Win32Exception>(() => FilePicker.OnDialogThread<string?>(() => throw new Win32Exception(5, "no dialog")));
            Assert.That(thrown!.Message, Is.EqualTo("no dialog"));
        }
    }
}
