using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Graphics;
using OpenRT.Library;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// The buttons of the settings that take something away, and the song folders among them, through the game's own input:
    /// what a press does and how it is taken back, what the key hints say, and a disk that takes no change.
    /// </summary>
    [TestFixture]
    public class SongFolderSettingsTests
    {
        private static readonly KeymodeKey FourKeys = KeymodeKey.Vsrg(4);
        private static readonly RectangleF UndoButton = new(1700f, 920f, 100f, 38f);

        private static Stage3UiAuditTests.HeadlessCanvas? canvas;
        private ScreenRig rig = null!;
        private string first = "";
        private string second = "";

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

        [SetUp]
        public void SetUp()
        {
            rig = new ScreenRig(laneModes: true, songFolders: true);
            first = MakeFolder("First");
            second = MakeFolder("Second");
            Assert.That(ChartLibrary.AddExternalFolder(rig.Root, first), Is.True);
            Assert.That(ChartLibrary.AddExternalFolder(rig.Root, second), Is.True);
            rig.Page.RefreshCatalog();
            rig.Call("OpenSettings");
            rig.Page.SetModeFilter(null);
            rig.Page.SelectKeymode(FourKeys);
        }

        [TearDown]
        public void TearDown() => rig?.Dispose();

        private string MakeFolder(string name) => Directory.CreateDirectory(Path.Combine(rig.Root, "packs", name)).FullName;

        private List<NotificationToast> Told => ((IEnumerable<NotificationToast>)ScreenRig.Peek(rig.Toasts, "activeToasts")!).ToList();

        private List<string> Listed => ChartLibrary.ExternalFolders(rig.Root);

        private VsrgSettings Lanes => rig.Get<VsrgSettings>("vsrgSettings");

        private void FocusRow(string section, string row)
        {
            rig.Page.SelectSection(section);
            for (int i = 0; i < 40 && rig.Page.FocusedRow != row; i++) rig.Press(Key.Down);
            Assert.That(rig.Page.FocusedRow, Is.EqualTo(row));
        }

        private void FocusFolder(string name) => FocusRow(Texts.Settings.SectionBringOver(), Texts.Settings.SongFolder(name));

        private void ClickButtonOf(string row)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            rig.Draw(canvas!);
            var rows = ScreenRig.Drawn<IReadOnlyList<SettingRow?>>(rig.Page, "Rows");
            rig.Click(ScreenRig.Drawn<IReadOnlyList<KitControls.RowHit>>(rig.Page, "Hits")
                .First(hit => hit.Part == KitControls.HitPart.Button && rows[hit.Index]?.Label == row).Rect);
        }

        private void Undo(bool byMouse)
        {
            if (!byMouse)
            {
                rig.Press(Key.Z, ModifierKeys.Control);
                return;
            }
            // Where the draw thread would have put the message.
            rig.Toasts.ActionRects = new ActionToastRects(new RectangleF(1400f, 900f, 500f, 100f), UndoButton);
            rig.Click(UndoButton);
        }

        // ---------------------------------------------------------------- taking a removal or a reset back

        [TestCase("enter", false)]
        [TestCase("space", true)]
        [TestCase("click", true)]
        public void ARemovedFolderComesBackToItsPlace(string press, bool undoByMouse)
        {
            FocusFolder("First");

            if (press == "enter") rig.Press(Key.Enter);
            else if (press == "space") rig.Press(Key.Space, ModifierKeys.None, ' ');
            else ClickButtonOf(Texts.Settings.SongFolder("First"));

            Assert.That((Listed.Single(), rig.Toasts.HasActionToast), Is.EqualTo((second, true)));
            Assert.That(Told.Single().Description, Is.EqualTo(Texts.Import.SongFolderRemoved("First")));

            Undo(undoByMouse);

            Assert.That(Listed, Is.EqualTo(new[] { first, second }));
            Assert.That(rig.Page.Settings.Select(setting => setting.Label), Does.Contain(Texts.Settings.SongFolder("First")), "its row is back");
            Assert.That(rig.Get<bool>("libraryReloadDue"), Is.True, "its songs are read again");
        }

        [Test]
        public void AFolderWhoseDriveIsAwayComesBackAsWell()
        {
            Directory.Delete(first);
            FocusFolder("First");
            rig.Press(Key.Enter);

            Undo(byMouse: false);

            Assert.That(Listed, Is.EqualTo(new[] { first, second }));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ResetKeysComeBack(bool undoByMouse)
        {
            Assert.That(Lanes.TrySetLanePrimary(FourKeys, 0, Key.Q, out _), Is.True);
            FocusRow(Texts.Settings.SectionLaneKeys(), Texts.Settings.LaneKeysReset());

            rig.Press(Key.Enter);
            Assert.That(Lanes.GetProfile(FourKeys)?.Keybinds, Is.Null);

            Undo(undoByMouse);
            Assert.That(Lanes.GetKeybindMap(FourKeys).GetBinding(0).PrimaryKey, Is.EqualTo(Key.Q));
        }

        [Test]
        public void KeysChosenAfterTheResetStay()
        {
            Assert.That(Lanes.TrySetLanePrimary(FourKeys, 0, Key.Q, out _), Is.True);
            FocusRow(Texts.Settings.SectionLaneKeys(), Texts.Settings.LaneKeysReset());
            rig.Press(Key.Enter);
            Assert.That(Lanes.TrySetLanePrimary(FourKeys, 0, Key.W, out _), Is.True);

            Undo(byMouse: false);

            Assert.That(Lanes.GetKeybindMap(FourKeys).GetBinding(0).PrimaryKey, Is.EqualTo(Key.W));
        }

        [Test]
        public void ResetOverridesComeBackButOneSetSinceStays()
        {
            Lanes.SetProfileScrollSpeed(FourKeys, 1200.0);
            Lanes.SetProfileUpscroll(FourKeys, true);
            FocusRow(Texts.Settings.SectionLaneModes(), Texts.Settings.OwnKeymodeReset());

            rig.Press(Key.Enter);
            Assert.That(Lanes.HasOverrides(FourKeys), Is.False);
            Lanes.SetProfileScrollSpeed(FourKeys, 700.0);
            Undo(byMouse: false);

            var profile = Lanes.GetProfile(FourKeys)!;
            Assert.That((profile.ScrollSpeedPxPerSec, profile.Upscroll), Is.EqualTo(((double?)700.0, (bool?)true)));
        }

        [Test]
        public void AResetThatChangesNothingOffersNothing()
        {
            FocusRow(Texts.Settings.SectionLaneKeys(), Texts.Settings.LaneKeysReset());

            rig.Press(Key.Enter);

            Assert.That(Told, Is.Empty);
        }

        // ---------------------------------------------------------------- the key hints

        private string? EnterHint => rig.Page.KeyHints.Where(hint => hint.Key == "Enter").Select(hint => hint.Label).SingleOrDefault();

        [Test]
        public void TheHintOfEnterSaysWhatItDoesOnTheFocusedRow()
        {
            string bringOver = Texts.Settings.SectionBringOver();
            FocusRow(bringOver, Texts.Settings.OtherGameFile());
            Assert.That(EnterHint, Is.EqualTo(Texts.Settings.ChooseFile()));
            FocusRow(bringOver, Texts.Settings.NewSongFolder());
            Assert.That(EnterHint, Is.EqualTo(Texts.Settings.AddSongFolder()));
            FocusFolder("Second");
            Assert.That(EnterHint, Is.EqualTo(Texts.Common.RemoveEntry()));

            FocusRow(Texts.Settings.SectionLaneKeys(), Texts.Settings.LaneKeysReset());
            Assert.That(EnterHint, Is.EqualTo(Texts.Settings.ResetLaneKeys()));

            FocusRow(Texts.Settings.SectionLaneModes(), Texts.Settings.OwnKeymodeReset());
            Assert.That(EnterHint, Is.Null, "a dimmed button does nothing");
            Lanes.SetProfileUpscroll(FourKeys, true);
            Assert.That(EnterHint, Is.EqualTo(Texts.Settings.ResetKeymodeSettings()));

            FocusRow(Texts.Settings.SectionLaneModes(), Texts.Settings.NotesRiseUp());
            Assert.That(EnterHint, Is.EqualTo(Texts.Common.OpenOrSwitch()));
        }

        // ---------------------------------------------------------------- a disk that takes no change

        // The disk answers as a full one does, or as one that takes no changes.
        private void LetTheDiskFail(Exception failure) => rig.Set("songFolders", new SongFolderChanges(rig.Root, rig.Toasts, () => { })
        {
            Disk = ChartLibrary.SettingsDisk.Real with { Move = (_, _, _) => throw failure }
        });

        private static IEnumerable<Exception> DiskFailures()
        {
            yield return new IOException("no space left");
            yield return new UnauthorizedAccessException("not allowed");
        }

        private void AssertTold(string message) =>
            Assert.That(Told.Select(toast => (toast.Description, toast.Type)), Is.EqualTo(new[] { (message, ToastType.Warning) }));

        [TestCaseSource(nameof(DiskFailures))]
        public void AFolderThatCannotBeRemovedStaysAndThePlayerIsTold(Exception failure)
        {
            LetTheDiskFail(failure);
            FocusFolder("First");

            rig.Press(Key.Enter);

            AssertTold(Texts.Import.SongFolderRemoveFailed("First"));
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

            AssertTold(Texts.Import.SongFolderAddFailed("Third"));
            Assert.That(Listed, Is.EqualTo(new[] { first, second }));
        }

        // Another program can hold the list for good, or only while the first of several reads is made.
        [TestCase("removal", int.MaxValue)]
        [TestCase("removal", 1)]
        [TestCase("addition", int.MaxValue)]
        [TestCase("addition", 1)]
        public void AListThatCannotBeOpenedIsNotTakenForAnEmptyOne(string change, int failingReads)
        {
            int reads = 0;
            rig.Set("songFolders", new SongFolderChanges(rig.Root, rig.Toasts, () => { })
            {
                Disk = ChartLibrary.SettingsDisk.Real with
                {
                    Read = file => ++reads <= failingReads ? throw new IOException("in use") : File.ReadAllText(file)
                }
            });

            if (change == "removal")
            {
                FocusFolder("First");
                rig.Press(Key.Enter);
                AssertTold(Texts.Import.SongFolderRemoveFailed("First"));
            }
            else
            {
                rig.Set("folderPick", Task.FromResult(new FilePickerResult(MakeFolder("Third"))));
                rig.Call("UpdateDroppedFiles");
                AssertTold(Texts.Import.SongFolderAddFailed("Third"));
            }

            Assert.That(Listed, Is.EqualTo(new[] { first, second }));
        }

        // ---------------------------------------------------------------- a folder that is away

        [Test]
        public void TheRowOfAFolderThatIsAwayHasRoomForWhatToDo()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            Directory.Delete(first);
            rig.Get<SongLibrary>("songLibrary").Load();
            FocusFolder("First");
            var theme = PreviewTheme.For(canvas!.Shipped, new UiPreferences { Mode = ThemeMode.Light });

            var (_, texts) = canvas.DrawAndRecord("away", r => rig.Page.Draw(r, theme, canvas.Images, UiCapture.BuildVsrgSampleCharts()[0]));

            string drawn = string.Join(" ", texts.Select(text => text.Text.Trim()));
            Assert.That(drawn, Does.Contain(Texts.Settings.SongFolderAway("").Trim()), "only the path may be cut");
        }

        [Test]
        public void AFolderThatCannotBePutBackIsTold()
        {
            bool full = false;
            rig.Set("songFolders", new SongFolderChanges(rig.Root, rig.Toasts, () => { })
            {
                Disk = ChartLibrary.SettingsDisk.Real with
                {
                    Move = (from, to, overwrite) =>
                    {
                        if (full) throw new IOException("no space left");
                        File.Move(from, to, overwrite);
                    }
                }
            });
            FocusFolder("First");
            rig.Press(Key.Enter);
            full = true;

            Undo(byMouse: false);

            AssertTold(Texts.Import.SongFolderAddFailed("First"));
            Assert.That(Listed, Is.EqualTo(new[] { second }));
        }

        // ---------------------------------------------------------------- folder picker errors and cancellation

        [Test]
        public void AFolderPickerErrorShowsToastAndReleasesThePickLock()
        {
            int starts = 0;
            var pending = new TaskCompletionSource<FilePickerResult>();
            rig.Set("folderPickerAvailable", (Func<bool>)(() => true));
            rig.Set("startFolderPick", (Func<string, IntPtr, Task<FilePickerResult>>)((_, _) =>
            {
                starts++;
                return starts == 1 ? pending.Task : Task.FromResult(FilePickerResult.Canceled);
            }));

            rig.Call("AddExternalFolderWithPicker");
            rig.Call("AddExternalFolderWithPicker");
            Assert.That(starts, Is.EqualTo(1), "a second click while the dialog is open does not open another");

            pending.SetResult(FilePickerResult.Error("IFileOpenDialog.Show failed (0x80004005)"));
            rig.Call("UpdateDroppedFiles");

            AssertTold(Texts.Import.FolderWindowFailed());
            Assert.That(Listed, Is.EqualTo(new[] { first, second }));
            Assert.That(rig.Get<Task<FilePickerResult>?>("folderPick"), Is.Null);

            rig.Call("AddExternalFolderWithPicker");
            Assert.That(starts, Is.EqualTo(2), "releasing the lock lets the player try again");
        }

        [Test]
        public void AFaultedFolderPickerShowsToastAndReleasesThePickLock()
        {
            int starts = 0;
            var pending = new TaskCompletionSource<FilePickerResult>();
            rig.Set("folderPickerAvailable", (Func<bool>)(() => true));
            rig.Set("startFolderPick", (Func<string, IntPtr, Task<FilePickerResult>>)((_, _) =>
            {
                starts++;
                return starts == 1 ? pending.Task : Task.FromResult(FilePickerResult.Canceled);
            }));

            rig.Call("AddExternalFolderWithPicker");
            pending.SetException(new InvalidOperationException("dialog crashed"));
            rig.Call("UpdateDroppedFiles");

            AssertTold(Texts.Import.FolderWindowFailed());
            Assert.That(Listed, Is.EqualTo(new[] { first, second }));
            Assert.That(rig.Get<Task<FilePickerResult>?>("folderPick"), Is.Null);

            rig.Call("AddExternalFolderWithPicker");
            Assert.That(starts, Is.EqualTo(2));
        }

        [Test]
        public void ACanceledFolderPickerShowsNoToastAndReleasesThePickLock()
        {
            int starts = 0;
            var pending = new TaskCompletionSource<FilePickerResult>();
            rig.Set("folderPickerAvailable", (Func<bool>)(() => true));
            rig.Set("startFolderPick", (Func<string, IntPtr, Task<FilePickerResult>>)((_, _) =>
            {
                starts++;
                return starts == 1 ? pending.Task : Task.FromResult(FilePickerResult.Canceled);
            }));

            rig.Call("AddExternalFolderWithPicker");
            rig.Call("AddExternalFolderWithPicker");
            Assert.That(starts, Is.EqualTo(1));

            pending.SetResult(FilePickerResult.Canceled);
            rig.Call("UpdateDroppedFiles");

            Assert.That(Told, Is.Empty);
            Assert.That(Listed, Is.EqualTo(new[] { first, second }));
            Assert.That(rig.Get<Task<FilePickerResult>?>("folderPick"), Is.Null);

            rig.Call("AddExternalFolderWithPicker");
            Assert.That(starts, Is.EqualTo(2));
        }
    }
}
