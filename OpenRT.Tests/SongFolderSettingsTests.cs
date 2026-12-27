using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.UI.Notifications;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>The song folders in the settings, through the game's own input: adding one, removing one, and a disk that takes no change.</summary>
    [TestFixture]
    public class SongFolderSettingsTests
    {
        private ScreenRig rig = null!;
        private string first = "";
        private string second = "";

        [SetUp]
        public void SetUp()
        {
            rig = new ScreenRig(songFolders: true);
            first = MakeFolder("First");
            second = MakeFolder("Second");
            Assert.That(ChartLibrary.AddExternalFolder(rig.Root, first), Is.True);
            Assert.That(ChartLibrary.AddExternalFolder(rig.Root, second), Is.True);
            rig.Page.RefreshCatalog();
            rig.Call("OpenSettings");
        }

        [TearDown]
        public void TearDown() => rig?.Dispose();

        private string MakeFolder(string name) => Directory.CreateDirectory(Path.Combine(rig.Root, "packs", name)).FullName;

        private List<NotificationToast> Told => ((IEnumerable<NotificationToast>)ScreenRig.Peek(rig.Toasts, "activeToasts")!).ToList();

        private List<string> Listed => ChartLibrary.ExternalFolders(rig.Root);

        private void FocusRow(string row)
        {
            rig.Page.SelectSection(Texts.Settings.SectionBringOver());
            for (int i = 0; i < 20 && rig.Page.FocusedRow != row; i++) rig.Press(Key.Down);
            Assert.That(rig.Page.FocusedRow, Is.EqualTo(row));
        }

        // The disk answers as a full one does, or as one that takes no changes.
        private void LetTheDiskFail(Exception failure) => rig.Set("songFolders", new SongFolderChanges(rig.Root, rig.Toasts, () => { })
        {
            Move = (_, _, _) => throw failure
        });

        private static IEnumerable<Exception> DiskFailures()
        {
            yield return new IOException("no space left");
            yield return new UnauthorizedAccessException("not allowed");
        }

        [TestCaseSource(nameof(DiskFailures))]
        public void AFolderThatCannotBeRemovedStaysAndThePlayerIsTold(Exception failure)
        {
            LetTheDiskFail(failure);
            FocusRow(Texts.Settings.SongFolder("First"));

            rig.Press(Key.Enter);

            Assert.That(Told.Select(toast => (toast.Description, toast.Type)),
                Is.EqualTo(new[] { (Texts.Import.SongFolderRemoveFailed("First"), ToastType.Warning) }));
            Assert.That(Listed, Is.EqualTo(new[] { first, second }));
            Assert.That(Directory.GetFiles(rig.Root, "*.tmp"), Is.Empty);
        }

        [TestCaseSource(nameof(DiskFailures))]
        public void AFolderThatCannotBeAddedIsLeftOutAndThePlayerIsTold(Exception failure)
        {
            LetTheDiskFail(failure);
            string third = MakeFolder("Third");
            rig.Set("folderPick", Task.FromResult(new FilePickerResult(third)));

            rig.Call("UpdateDroppedFiles");

            Assert.That(Told.Select(toast => (toast.Description, toast.Type)),
                Is.EqualTo(new[] { (Texts.Import.SongFolderAddFailed("Third"), ToastType.Warning) }));
            Assert.That(Listed, Is.EqualTo(new[] { first, second }));
        }
    }
}
