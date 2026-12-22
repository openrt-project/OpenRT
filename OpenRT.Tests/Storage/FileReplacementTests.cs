using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Storage;

namespace OpenRT.Tests.Storage
{
    [TestFixture]
    public class FileReplacementTests
    {
        private string folder = "";
        private string source = "";
        private string target = "";
        private readonly List<int> waits = new();

        [SetUp]
        public void SetUp()
        {
            folder = Path.Combine(Path.GetTempPath(), "openrt-replacement-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            source = Path.Combine(folder, "new.tmp");
            target = Path.Combine(folder, "saved.json");
            File.WriteAllText(source, "new");
            waits.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }

        // A move that another program blocks for the first tries.
        private static Action<string, string, bool> BlockedFor(int tries, Func<Exception> error, Action? counted = null) =>
            (from, to, overwrite) =>
            {
                counted?.Invoke();
                if (tries-- > 0) throw error();
                File.Move(from, to, overwrite);
            };

        private static IEnumerable<TestCaseData> BlockedErrors()
        {
            yield return new TestCaseData(new Func<Exception>(() => new UnauthorizedAccessException())).SetName("{m}(access denied)");
            yield return new TestCaseData(new Func<Exception>(() => new IOException())).SetName("{m}(sharing violation)");
        }

        [TestCaseSource(nameof(BlockedErrors))]
        public void ABlockedFileIsReplacedOnceItIsFree(Func<Exception> error)
        {
            File.WriteAllText(target, "old");

            FileReplacement.Move(source, target, overwrite: true, attempts: 12, BlockedFor(3, error), waits.Add);

            Assert.That(File.ReadAllText(target), Is.EqualTo("new"));
            Assert.That(File.Exists(source), Is.False);
            Assert.That(waits, Is.EqualTo(new[] { 2, 4, 8 }));
        }

        [Test]
        public void AFileThatStaysBlockedKeepsItsContentAndReportsTheReason()
        {
            File.WriteAllText(target, "old");
            int tries = 0;

            Assert.Throws<UnauthorizedAccessException>(() =>
                FileReplacement.Move(source, target, overwrite: true, attempts: 5, BlockedFor(int.MaxValue, () => new UnauthorizedAccessException(), () => tries++), waits.Add));

            Assert.That(tries, Is.EqualTo(5));
            Assert.That(waits, Has.Count.EqualTo(4));
            Assert.That(File.ReadAllText(target), Is.EqualTo("old"));
        }

        [Test]
        public void ANameThatIsTakenIsReportedAtOnce()
        {
            File.WriteAllText(target, "old");

            Assert.Throws<IOException>(() => FileReplacement.Move(source, target, overwrite: false, attempts: 12, File.Move, waits.Add));

            Assert.That(waits, Is.Empty);
            Assert.That(File.ReadAllText(target), Is.EqualTo("old"));
        }

        [Test]
        public void AMissingSourceIsReportedAtOnce()
        {
            File.Delete(source);

            Assert.Throws<FileNotFoundException>(() => FileReplacement.Move(source, target, overwrite: true, attempts: 12, File.Move, waits.Add));

            Assert.That(waits, Is.Empty);
        }

        [Test, Platform("Win")]
        public void AReaderThatClosesInTimeDoesNotStopTheSave()
        {
            File.WriteAllText(target, "old");
            using var reader = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read);

            // The reader lets go at the first wait, so it is the next attempt that gets the file through, however long the
            // machine takes to get there.
            FileReplacement.Move(source, target, overwrite: true, attempts: 12, File.Move, delayMs =>
            {
                waits.Add(delayMs);
                reader.Dispose();
                Thread.Sleep(delayMs);
            });

            Assert.That(waits, Is.Not.Empty, "the open file refused the first attempt");
            Assert.That(File.ReadAllText(target), Is.EqualTo("new"));
        }

        [Test, Platform("Win")]
        public void AFileThatStaysOpenIsTriedForAWhileBeforeTheSaveGivesUp()
        {
            File.WriteAllText(target, "old");
            using var reader = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read);
            var watch = System.Diagnostics.Stopwatch.StartNew();

            Assert.That(() => FileReplacement.Move(source, target, overwrite: true),
                Throws.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>());

            // The waits add up to about 200 ms, and a slow machine only makes them longer.
            Assert.That(watch.ElapsedMilliseconds, Is.GreaterThanOrEqualTo(100));
        }
    }
}
