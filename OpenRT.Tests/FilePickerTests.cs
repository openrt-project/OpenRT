using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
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

        [Test]
        public void ShowHResultDistinguishesSuccessCancelAndFailure()
        {
            Assert.Multiple(() =>
            {
                Assert.That(FilePicker.ClassifyShowHResult(WindowsDialogHResults.SOk), Is.EqualTo(WindowsDialogShowOutcome.Succeeded));
                Assert.That(FilePicker.ClassifyShowHResult(WindowsDialogHResults.SFalse), Is.EqualTo(WindowsDialogShowOutcome.Succeeded));
                Assert.That(FilePicker.ClassifyShowHResult(WindowsDialogHResults.ErrorCancelled), Is.EqualTo(WindowsDialogShowOutcome.Canceled));
                Assert.That(FilePicker.ClassifyShowHResult(unchecked((int)0x80004005)), Is.EqualTo(WindowsDialogShowOutcome.Failed));
                Assert.That(FilePicker.ClassifyShowHResult(unchecked((int)0x80070005)), Is.EqualTo(WindowsDialogShowOutcome.Failed));
                Assert.That(FilePicker.ClassifyShowHResult(unchecked((int)0x8007000E)), Is.EqualTo(WindowsDialogShowOutcome.Failed));
            });
        }

        [TestCase(WindowsDialogHResults.SOk)]
        [TestCase(WindowsDialogHResults.SFalse)]
        public void RunWithOleBalancesSOkAndSFalseWithOleUninitialize(int initHResult)
        {
            int uninitCalls = 0;
            WindowsOleInitOutcome? seenOutcome = null;

            string result = FilePicker.RunWithOle(
                () => initHResult,
                () => uninitCalls++,
                outcome =>
                {
                    seenOutcome = outcome;
                    return "ok";
                });

            Assert.Multiple(() =>
            {
                Assert.That(result, Is.EqualTo("ok"));
                Assert.That(seenOutcome, Is.EqualTo(WindowsOleInitOutcome.Initialized));
                Assert.That(uninitCalls, Is.EqualTo(1));
            });
        }

        [Test]
        public void RunWithOleStillUninitializesWhenActionThrows()
        {
            int uninitCalls = 0;

            var thrown = Assert.Throws<InvalidOperationException>(() =>
                FilePicker.RunWithOle<string>(
                    () => WindowsDialogHResults.SOk,
                    () => uninitCalls++,
                    _ => throw new InvalidOperationException("dialog boom")));

            Assert.That(thrown!.Message, Is.EqualTo("dialog boom"));
            Assert.That(uninitCalls, Is.EqualTo(1));
        }

        [Test]
        public void RunWithOleProceedsWithoutUninitializingOnRpcEChangedMode()
        {
            int uninitCalls = 0;
            WindowsOleInitOutcome? seenOutcome = null;

            string result = FilePicker.RunWithOle(
                () => WindowsDialogHResults.RpcEChangedMode,
                () => uninitCalls++,
                outcome =>
                {
                    seenOutcome = outcome;
                    return "mta";
                });

            Assert.Multiple(() =>
            {
                Assert.That(result, Is.EqualTo("mta"));
                Assert.That(seenOutcome, Is.EqualTo(WindowsOleInitOutcome.ChangedMode));
                Assert.That(uninitCalls, Is.Zero);
            });
        }

        [TestCase(unchecked((int)0x8007000E))]
        [TestCase(unchecked((int)0x8004000E))]
        public void RunWithOleThrowsWithoutRunningActionOrUninitializingOnFailure(int initHResult)
        {
            int actionCalls = 0;
            int uninitCalls = 0;

            var thrown = Assert.Throws<COMException>(() =>
                FilePicker.RunWithOle(
                    () => initHResult,
                    () => uninitCalls++,
                    _ =>
                    {
                        actionCalls++;
                        return "unreachable";
                    }));

            Assert.Multiple(() =>
            {
                Assert.That(thrown!.HResult, Is.EqualTo(initHResult));
                Assert.That(actionCalls, Is.Zero);
                Assert.That(uninitCalls, Is.Zero);
            });
        }

        [Test]
        public void FallbackBrowseDialogRunsWhenModernDialogInstantiationFails()
        {
            int fallbackCalls = 0;

            var picked = FilePicker.PickWindowsFolderWithFallback(
                () => new WindowsFolderDialogAttempt(Instantiated: false, Result: null, InstantiationHResult: unchecked((int)0x80040154)),
                () =>
                {
                    fallbackCalls++;
                    return FilePickerResult.Picked(@"C:\Songs");
                });

            Assert.Multiple(() =>
            {
                Assert.That(fallbackCalls, Is.EqualTo(1));
                Assert.That(picked.Failed, Is.False);
                Assert.That(picked.Path, Is.EqualTo(@"C:\Songs"));
            });
        }

        [Test]
        public void FallbackBrowseDialogDoesNotRunWhenModernDialogSucceedsCancelsOrErrors()
        {
            int fallbackCalls = 0;
            Func<FilePickerResult> fallback = () =>
            {
                fallbackCalls++;
                return FilePickerResult.Picked(@"C:\Fallback");
            };

            var picked = FilePicker.PickWindowsFolderWithFallback(
                () => new WindowsFolderDialogAttempt(Instantiated: true, Result: FilePickerResult.Picked(@"C:\Modern")),
                fallback);
            var canceled = FilePicker.PickWindowsFolderWithFallback(
                () => new WindowsFolderDialogAttempt(Instantiated: true, Result: FilePickerResult.Canceled),
                fallback);
            var failed = FilePicker.PickWindowsFolderWithFallback(
                () => new WindowsFolderDialogAttempt(Instantiated: true, Result: FilePickerResult.Error("IFileOpenDialog.Show failed (0x80004005)")),
                fallback);

            Assert.Multiple(() =>
            {
                Assert.That(fallbackCalls, Is.Zero);
                Assert.That((picked.Path, picked.Failed), Is.EqualTo((@"C:\Modern", false)));
                Assert.That((canceled.Path, canceled.Failed), Is.EqualTo(((string?)null, false)));
                Assert.That((failed.Path, failed.Failed), Is.EqualTo(((string?)null, true)));
            });
        }

        [Test]
        public void FilePickerResultFactoriesDistinguishPickedCanceledAndError()
        {
            var picked = FilePickerResult.Picked("/songs");
            var canceled = FilePickerResult.Canceled;
            var error = FilePickerResult.Error("dialog failed");

            Assert.Multiple(() =>
            {
                Assert.That((picked.Path, picked.Failed, picked.ErrorMessage), Is.EqualTo(("/songs", false, (string?)null)));
                Assert.That((canceled.Path, canceled.Failed, canceled.ErrorMessage), Is.EqualTo(((string?)null, false, (string?)null)));
                Assert.That((error.Path, error.Failed, error.ErrorMessage), Is.EqualTo(((string?)null, true, "dialog failed")));
            });
        }
    }
}
