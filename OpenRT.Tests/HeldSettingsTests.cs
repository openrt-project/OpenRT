using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.Configuration;
using OpenRT.Framework.Bindables;
using OpenRT.Storage;
using OpenRT.UI.Notifications;

namespace OpenRT.Tests
{
    /// <summary>
    /// The settings while another program holds their file, or while nothing can be written. A file opened without sharing stands
    /// for the other program, and a folder where a file is to be written for a disk that takes none.
    /// </summary>
    [TestFixture]
    public class HeldSettingsTests
    {
        private const string Saved = """{ "settings.version": 2, "timing.audioOffset": -24.0, "future.setting": 42 }""";
        private const string Unfinished = """{ "settings.version": 2, "timing.audioOffset": 5.0, "future.setting": 42 }""";
        private static readonly DateTime Noon = new(2030, 5, 2, 12, 0, 0, DateTimeKind.Utc);

        private string dir = "";
        private readonly List<string> reports = new();
        private readonly List<int> waits = new();
        private readonly BindableDouble offset = new(0.0, -1000.0, 1000.0, 1.0);

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-held-settings-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            reports.Clear();
            waits.Clear();
        }

        [TearDown]
        public void TearDown() => Directory.Delete(dir, true);

        private string FilePath => Path.Combine(dir, SettingsStore.FileName);
        private string Temporary => FilePath + ".new";

        private string[] Files() => Directory.EnumerateFileSystemEntries(dir).Select(entry => Path.GetFileName(entry)!).Order(StringComparer.Ordinal).ToArray();

        private static FileStream Hold(string file) => new(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        // Shared with the save, which replaces the file at any moment.
        private static double? OffsetIn(string file)
        {
            using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            return (double?)JObject.Parse(reader.ReadToEnd())["timing.audioOffset"];
        }

        // The settings of one run of the game. The offset has its default until it is bound.
        private SettingsStore Start(Action<int>? wait = null, bool writable = true, int saveAgainDelayMs = SettingsStore.SaveAgainDelayMs)
        {
            offset.UnbindAll();
            offset.Value = 0.0;
            var store = new SettingsStore(dir, reports.Add, writable, new FilePatience(waits.Add + wait), saveAgainDelayMs);
            store.Bind("timing.audioOffset", offset);
            return store;
        }

        private void Write(string file, string text, DateTime time)
        {
            File.WriteAllText(file, text);
            File.SetLastWriteTimeUtc(file, time);
        }

        // ---------------------------------------------------------------- 1: a held file

        [TestCase(true)]
        [TestCase(false)]
        public void AFreeFileOrNoneIsNotWaitedFor(bool there)
        {
            if (there) File.WriteAllText(FilePath, Saved);

            using var store = Start();

            Assert.That((offset.Value, store.StartedUnread), Is.EqualTo((there ? -24.0 : 0.0, false)));
            Assert.That(waits, Is.Empty);
        }

        [Test]
        public void AFileHeldForAMomentIsReadOnceItIsFree()
        {
            File.WriteAllText(FilePath, Saved);
            using var other = Hold(FilePath);

            using var store = Start(wait: _ =>
            {
                if (waits.Count == 3) other.Dispose();
            });

            Assert.That((offset.Value, store.StartedUnread, waits.Count), Is.EqualTo((-24.0, false, 3)));
        }

        [Test]
        public void ARunWhoseFileStaysHeldWritesNothingEvenOnceTheFileIsFree()
        {
            File.WriteAllText(FilePath, Saved);
            var other = Hold(FilePath);
            using (var store = Start())
            {
                Assert.That((offset.Value, store.StartedUnread), Is.EqualTo((0.0, true)));
                Assert.That(waits.Sum(), Is.EqualTo(FilePatience.LimitMs));
                offset.Value = 5.0;
                store.Flush();
                Assert.That(Files(), Is.EqualTo(new[] { SettingsStore.FileName }));

                other.Dispose();
                offset.Value = 6.0;
                store.Flush();
            }

            Assert.That(Files(), Is.EqualTo(new[] { SettingsStore.FileName }));
            Assert.That(File.ReadAllText(FilePath), Is.EqualTo(Saved));
            using var next = Start();
            Assert.That(offset.Value, Is.EqualTo(-24.0));
        }

        [Test]
        public void TheWindowAndTheSettingsWaitForAHeldFileOnlyOnce()
        {
            File.WriteAllText(FilePath, Saved);
            using var other = Hold(FilePath);
            var patience = new FilePatience(waits.Add);

            WindowModes.AtStartup(dir, macOs: false, patience);
            using var store = new SettingsStore(dir, reports.Add, patience: patience);

            Assert.That(store.StartedUnread, Is.True);
            Assert.That(waits.Sum(), Is.EqualTo(FilePatience.LimitMs), "all waits of the start together");
        }

        // ---------------------------------------------------------------- 2: a damaged file

        [Test]
        public void ADamagedFileThatCannotBeCopiedStaysAndNothingElseIsWritten()
        {
            File.WriteAllText(FilePath, "{ broken");
            // A folder with something in it, which no system replaces by a file.
            Directory.CreateDirectory(Path.Combine(FilePath + ".bad", "kept"));

            using (var store = Start())
            {
                Assert.That(store.StartedUnread, Is.True);
                offset.Value = 5.0;
            }

            Assert.That(File.ReadAllText(FilePath), Is.EqualTo("{ broken"));
            Assert.That(Files(), Is.EqualTo(new[] { SettingsStore.FileName, SettingsStore.FileName + ".bad" }));
        }

        [Test]
        public void ACopyThatFailsLeavesTheEarlierCopyWhole()
        {
            File.WriteAllText(FilePath, "{ broken");
            File.WriteAllText(FilePath + ".bad", "earlier");
            Directory.CreateDirectory(FilePath + ".bad.tmp");

            using (Start()) offset.Value = 5.0;

            Assert.That(File.ReadAllText(FilePath + ".bad"), Is.EqualTo("earlier"));
            Assert.That(File.ReadAllText(FilePath), Is.EqualTo("{ broken"));
        }

        [Test]
        public void AStoreThatOnlyReadsWritesNoCopyAndFinishesNoSave()
        {
            Write(FilePath, "{ broken", Noon);
            WindowModes.AtStartup(dir, macOs: false);
            Assert.That(Files(), Is.EqualTo(new[] { SettingsStore.FileName }));

            Write(Temporary, Unfinished, Noon.AddHours(1));
            using var store = Start(writable: false);

            Assert.That(offset.Value, Is.EqualTo(5.0), "what the start that writes will read");
            Assert.That(Files(), Is.EqualTo(new[] { SettingsStore.FileName, SettingsStore.FileName + ".new" }));
        }

        // ---------------------------------------------------------------- 3: saves that fail or are not finished

        [TestCase(0)]
        [TestCase(1)]
        public void ASaveCutShortBeforeTheRenameIsFinishedByTheNextStart(int secondsAfterTheSettings)
        {
            Write(FilePath, Saved, Noon);
            Write(Temporary, Unfinished, Noon.AddSeconds(secondsAfterTheSettings));

            using var store = Start();

            Assert.That(offset.Value, Is.EqualTo(5.0));
            Assert.That(File.ReadAllText(FilePath), Is.EqualTo(Unfinished));
            Assert.That(Files(), Is.EqualTo(new[] { SettingsStore.FileName }));
            Assert.That(reports, Has.Some.Contains(Temporary));
        }

        [Test]
        public void ATemporaryFileOfAnOlderVersionIsNotUsed()
        {
            Write(FilePath, Saved, Noon);
            Write(FilePath + ".tmp", """{ "timing.audioOffset": 0.0 }""", Noon.AddHours(1));

            using var store = Start();

            Assert.That(offset.Value, Is.EqualTo(-24.0));
            Assert.That(File.ReadAllText(FilePath), Is.EqualTo(Saved));
        }

        [Test]
        public void AnUnfinishedSaveThatStillCannotBeFinishedIsUsedAndSavedLater()
        {
            Directory.CreateDirectory(Path.Combine(FilePath, "kept"));
            Write(Temporary, Unfinished, Noon);

            using var store = Start(saveAgainDelayMs: 1);
            Assert.That(offset.Value, Is.EqualTo(5.0));
            Directory.Delete(FilePath, true);

            HangGuard.Until(() => File.Exists(FilePath), "the save to be finished");
            Assert.That(OffsetIn(FilePath), Is.EqualTo(5.0));
        }

        [Test]
        public void AWholeTemporaryFileIsNeitherWrittenAgainNorLostToALaterSaveThatFails()
        {
            using var store = Start();
            Directory.CreateDirectory(Path.Combine(FilePath, "kept"));
            offset.Value = 5.0;
            store.Flush();
            File.SetLastWriteTimeUtc(Temporary, Noon);
            store.Flush();
            Assert.That(File.GetLastWriteTimeUtc(Temporary), Is.EqualTo(Noon), "the same settings are written once");

            Directory.CreateDirectory(Temporary + ".part");
            offset.Value = 6.0;
            store.Flush();

            Assert.That(OffsetIn(Temporary), Is.EqualTo(5.0));
        }

        [Test]
        public void AChangeDuringAFailedSaveDoesNotWaitForTheRetry()
        {
            using var store = new SettingsStore(dir, _ =>
            {
                // Where the first save reports its failure.
                if (offset.Value != 5.0) return;
                Directory.Delete(Temporary);
                offset.Value = 6.0;
            }, saveAgainDelayMs: 2 * HangGuard.LimitMs);
            offset.Value = 0.0;
            store.Bind("timing.audioOffset", offset);
            Directory.CreateDirectory(Temporary);
            offset.Value = 5.0;
            store.Flush();

            HangGuard.Until(() => File.Exists(FilePath), "the change to be saved");

            Assert.That(OffsetIn(FilePath), Is.EqualTo(6.0));
        }

        [TestCase(Unfinished, -1, TestName = "{m}(older than the settings)")]
        [TestCase("""{ "settings.version": 2, "timing.aud""", 1, TestName = "{m}(half written)")]
        [TestCase("", 1, TestName = "{m}(empty)")]
        public void ATemporaryFileThatDoesNotCountIsDeleted(string text, int hoursAfterTheSettings)
        {
            Write(FilePath, Saved, Noon);
            Write(Temporary, text, Noon.AddHours(hoursAfterTheSettings));

            using var store = Start();

            Assert.That(offset.Value, Is.EqualTo(-24.0));
            Assert.That(File.ReadAllText(FilePath), Is.EqualTo(Saved));
            Assert.That(Files(), Is.EqualTo(new[] { SettingsStore.FileName }));
            Assert.That(reports, Has.Some.Contains(Temporary));
        }

        [Test]
        public void AFailedSaveIsTriedAgainWithoutAnotherChange()
        {
            File.WriteAllText(FilePath, Saved);
            using var store = Start(saveAgainDelayMs: 1);
            Directory.CreateDirectory(Temporary);
            offset.Value = 5.0;
            store.Flush();
            int saves = store.SaveCount;

            HangGuard.Until(() => store.SaveCount > saves + 2, "further saves without a change");
            Assert.That(OffsetIn(FilePath), Is.EqualTo(-24.0), "the old file stays whole");
            Directory.Delete(Temporary);

            HangGuard.Until(() => OffsetIn(FilePath) == 5.0, "the change to be saved");
        }

        [Test]
        public void ClosingTriesAFailedSaveAgainForALimitedTime()
        {
            File.WriteAllText(FilePath, Saved);
            var store = Start(wait: _ =>
            {
                if (waits.Count == 3) Directory.Delete(Temporary);
            });
            Directory.CreateDirectory(Temporary);
            offset.Value = 5.0;
            store.Dispose();
            Assert.That((OffsetIn(FilePath), waits.Count), Is.EqualTo(((double?)5.0, 3)));

            waits.Clear();
            store = Start();
            Directory.CreateDirectory(Temporary);
            offset.Value = 6.0;
            store.Dispose();
            Assert.That(waits.Sum(), Is.EqualTo(FilePatience.LimitMs));
        }

        [Test]
        public void AChangeWhoseFileCannotBeReplacedUntilTheEndIsThereAtTheNextStart()
        {
            // A folder with something in it cannot be replaced, as a held file cannot on Windows.
            var store = Start();
            Directory.CreateDirectory(Path.Combine(FilePath, "kept"));
            offset.Value = 5.0;
            store.Dispose();
            Directory.Delete(FilePath, true);

            using var next = Start();

            Assert.That(offset.Value, Is.EqualTo(5.0));
            Assert.That(Files(), Is.EqualTo(new[] { SettingsStore.FileName }));
        }

        [Test, Platform("Win")]
        public void AChangeMadeWhileAnotherProgramReadsTheFileIsThereAtTheNextStart()
        {
            File.WriteAllText(FilePath, Saved);
            var store = Start();
            using (new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                offset.Value = 5.0;
                store.Dispose();
                Assert.That(OffsetIn(FilePath), Is.EqualTo(-24.0), "the reader kept the save out");
            }

            using var next = Start();

            Assert.That(offset.Value, Is.EqualTo(5.0));
        }

        // ---------------------------------------------------------------- 4: changes at risk

        [Test]
        public void ChangesAreAtRiskOnceSavesKeepFailingAndNotWhileClosing()
        {
            using var store = Start();
            int told = 0;
            store.ChangesAtRisk += () => told++;
            Directory.CreateDirectory(Temporary);
            offset.Value = 5.0;
            store.Flush();
            Assert.That(told, Is.Zero, "a file can be held for a moment");
            for (int i = 0; i < 3; i++) store.Flush();
            Assert.That(told, Is.EqualTo(1));

            Directory.Delete(Temporary);
            store.Flush();
            Directory.CreateDirectory(Temporary);
            offset.Value = 6.0;
            store.Dispose();
            Assert.That(told, Is.EqualTo(1), "nobody sees a notice of a game that closes");
        }

        [Test]
        public void ChangesThatWaitInTheTemporaryFileAreNotAtRisk()
        {
            using var store = Start();
            int told = 0;
            store.ChangesAtRisk += () => told++;
            Directory.CreateDirectory(Path.Combine(FilePath, "kept"));
            offset.Value = 5.0;

            for (int i = 0; i < 4; i++) store.Flush();

            Assert.That((told, OffsetIn(Temporary)), Is.EqualTo((0, (double?)5.0)));
        }

        [Test]
        public void TheGameSaysOnceThatItCouldNotReadTheSettingsAndShowsTheirWindowMode()
        {
            using var rig = new ScreenRig();
            string file = Path.Combine(rig.Root, SettingsStore.FileName);
            File.WriteAllText(file, Saved);
            rig.Set("settingsPatience", new FilePatience(waits.Add));
            // The window mode was read before another program took the file.
            var opened = WindowModes.Other(rig.Skins.WindowMode.Value);
            rig.Set("appliedWindowMode", opened);
            using (Hold(file)) rig.Call("BindSettings");

            Assert.That(Told(rig), Is.EqualTo(new[] { Texts.Messages.SettingsUnreadable() }));
            Assert.That(rig.Get<int>("pendingWindowMode"), Is.EqualTo((int)rig.Skins.WindowMode.Value));
        }

        [Test]
        public void TheGameSaysThatChangesCannotBeSaved()
        {
            using var rig = new ScreenRig();
            rig.Call("BindSettings");
            var settings = rig.Get<SettingsStore>("settings");
            Directory.CreateDirectory(Path.Combine(rig.Root, SettingsStore.FileName + ".new"));
            rig.Skins.ShowFps.Value = !rig.Skins.ShowFps.Value;

            for (int i = 0; i < 3; i++) settings.Flush();

            Assert.That(Told(rig), Is.EqualTo(new[] { Texts.Messages.SettingsUnsaved() }));
            Directory.Delete(Path.Combine(rig.Root, SettingsStore.FileName + ".new"));
        }

        private static string[] Told(ScreenRig rig) => ((List<NotificationToast>)ScreenRig.Peek(rig.Toasts, "activeToasts")!)
            .Where(toast => toast.Title == Texts.Messages.SettingsNoticeTitle()).Select(toast => toast.Description).ToArray();

        // ---------------------------------------------------------------- 5: closing

        [Test]
        public void AChangeAfterClosingIsLeftAlone()
        {
            var store = Start();
            offset.Value = 5.0;
            store.Dispose();
            int saves = store.SaveCount;

            Assert.That(() => offset.Value = 6.0, Throws.Nothing);
            store.Flush();
            store.Dispose();

            Assert.That((OffsetIn(FilePath), store.SaveCount), Is.EqualTo(((double?)5.0, saves)));
        }

        [Test]
        public void ClosingWaitsForASaveThatIsUnderWay()
        {
            using var failing = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            // The first save fails, and is held where it reports that.
            var store = new SettingsStore(dir, _ =>
            {
                if (failing.IsSet) return;
                failing.Set();
                release.Wait(HangGuard.Limit);
            });
            store.Bind("timing.audioOffset", offset);
            Directory.CreateDirectory(Temporary);
            offset.Value = offset.Value + 5.0;
            var saving = Task.Run(store.Flush);
            HangGuard.Wait(failing, "the save to run");
            Directory.Delete(Temporary);

            var closing = Task.Run(store.Dispose);
            bool leftEarly = closing.Wait(200);
            release.Set();

            HangGuard.Wait("the save and the closing to end", saving, closing);
            Assert.That(leftEarly, Is.False);
            Assert.That(OffsetIn(FilePath), Is.EqualTo(offset.Value));
        }
    }
}
