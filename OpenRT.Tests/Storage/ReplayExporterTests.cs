using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Storage;

namespace OpenRT.Tests.Storage
{
    [TestFixture]
    public class ReplayExporterTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-replay-exporter-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private static OrtrReplay CreateMinimalReplay() => new()
        {
            Origin = OrtrReplay.OriginOpenRt,
            ChartHash = Enumerable.Repeat((byte)0x42, NotesIdentity.DigestByteLength).ToArray(),
            ChartName = "Orbit",
            ProfileId = "0123456789abcdef0123456789abcdef",
            PlayedAtUnixSeconds = 1_783_709_112UL,
            GameVersion = "0.1.0",
            Ruleset = OrtrReplay.RulesetOpenRt,
            RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
            Mods = new() { "double-time" },
            RatePermille = 1500,
            WindowsTicks = new long[] { 225_000, 450_000, 900_000, 1_350_000, 1_800_000, 1_800_000 },
            ReleaseWindowsTicks = new long[] { 225_000, 450_000, 900_000, 1_350_000, 1_800_000, 1_800_000 },
            Events = new()
        };

        [Test]
        public void ExportOrtrCopiesValidReplayIntoExportsWithIdenticalBytesAndZeroTempResidue()
        {
            var written = ReplayPath.WriteAtomic(root, CreateMinimalReplay(), "Paper Satellites");
            byte[] expectedBytes = File.ReadAllBytes(written.FullPath);

            var result = ReplayExporter.ExportOrtr(root, written.RelativePath);

            Assert.That(result.Succeeded, Is.True, result.ErrorMessage);
            Assert.That(result.ErrorCode, Is.Null);
            Assert.That(result.ExportedPath, Is.Not.Null);
            Assert.That(Path.GetDirectoryName(result.ExportedPath!), Is.EqualTo(Path.GetFullPath(ReplayExporter.ExportsDirectory(root))));
            Assert.That(Path.GetFileName(result.ExportedPath!), Is.EqualTo(Path.GetFileName(written.FullPath)));
            Assert.That(File.ReadAllBytes(result.ExportedPath!), Is.EqualTo(expectedBytes));
            Assert.That(Directory.GetFiles(ReplayExporter.ExportsDirectory(root), "*.part"), Is.Empty);
        }

        [Test]
        public void ExportOrtrAppendsSuffix2AndSuffix3WithoutClobberingExistingExports()
        {
            var written = ReplayPath.WriteAtomic(root, CreateMinimalReplay(), "Paper Satellites");
            string stem = Path.GetFileNameWithoutExtension(written.FullPath);

            var first = ReplayExporter.ExportOrtr(root, written.RelativePath);
            File.WriteAllBytes(first.ExportedPath!, new byte[] { 1, 2, 3 });

            var second = ReplayExporter.ExportOrtr(root, written.FullPath);
            File.WriteAllBytes(second.ExportedPath!, new byte[] { 4, 5, 6 });

            var third = ReplayExporter.ExportOrtr(root, written.RelativePath);

            Assert.That(first.Succeeded, Is.True);
            Assert.That(second.Succeeded, Is.True);
            Assert.That(third.Succeeded, Is.True);
            Assert.That(Path.GetFileName(first.ExportedPath!), Is.EqualTo($"{stem}.ortr"));
            Assert.That(Path.GetFileName(second.ExportedPath!), Is.EqualTo($"{stem}-2.ortr"));
            Assert.That(Path.GetFileName(third.ExportedPath!), Is.EqualTo($"{stem}-3.ortr"));
            Assert.That(File.ReadAllBytes(first.ExportedPath!), Is.EqualTo(new byte[] { 1, 2, 3 }), "first export must not be overwritten");
            Assert.That(File.ReadAllBytes(second.ExportedPath!), Is.EqualTo(new byte[] { 4, 5, 6 }), "second export must not be overwritten");
        }

        [Test]
        public void ExportOrtrConcurrentExportsProduceUniqueNonClobberingFiles()
        {
            var written = ReplayPath.WriteAtomic(root, CreateMinimalReplay(), "Concurrent Map");
            const int count = 12;
            var results = new ConcurrentBag<ReplayExportResult>();

            Parallel.For(0, count, _ => results.Add(ReplayExporter.ExportOrtr(root, written.RelativePath)));

            Assert.That(results.All(r => r.Succeeded && r.ExportedPath != null), Is.True);
            var distinctPaths = results.Select(r => r.ExportedPath!).Distinct(StringComparer.Ordinal).ToArray();
            Assert.That(distinctPaths, Has.Length.EqualTo(count));
            Assert.That(distinctPaths.All(File.Exists), Is.True);
            Assert.That(Directory.GetFiles(ReplayExporter.ExportsDirectory(root), "*.part"), Is.Empty);
        }

        [Test]
        public void ExportOrtrThatFailsInTheMoveLeavesExportingFreeForAnotherThread()
        {
            var written = ReplayPath.WriteAtomic(root, CreateMinimalReplay(), "Paper Satellites");

            var failed = ReplayExporter.ExportOrtr(root, written.RelativePath, (_, _, _) => throw new IOException("file in use"));

            Assert.That(failed.ErrorCode, Is.EqualTo(ReplayExporter.ErrReplayExportFailed));
            // The thread that failed could enter a lock it still holds again, so the next export has to come from another one.
            ReplayExportResult? later = null;
            var other = new Thread(() => later = ReplayExporter.ExportOrtr(root, written.RelativePath)) { IsBackground = true };
            other.Start();
            var limit = HangGuard.Limit;
            if (!other.Join(limit)) HangGuard.Fail("an export on another thread; the failed export left the export lock held", limit);
            Assert.That(later!.Succeeded, Is.True, later.ErrorMessage);
        }

        [TestCase("")]
        [TestCase("   ")]
        [TestCase("Replays/2026-07/does-not-exist.ortr")]
        [TestCase("Replays/2026-07/not-an-ortr.txt")]
        public void ExportOrtrMissingOrInvalidPathReturnsErrReplayNotFound(string inputPath)
        {
            string txtFile = Path.Combine(ChartLibrary.ReplaysDirectory(root), "2026-07", "not-an-ortr.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(txtFile)!);
            File.WriteAllText(txtFile, "not a replay");

            var result = ReplayExporter.ExportOrtr(root, inputPath);

            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.ExportedPath, Is.Null);
            Assert.That(result.ErrorCode, Is.EqualTo(ReplayExporter.ErrReplayNotFound));
        }

        [Test]
        public void ExportOrtrRejectsDotDotTraversalAndPathsOutsideReplays()
        {
            string outsideRoot = Path.Combine(Path.GetTempPath(), "openrt-outside-" + Guid.NewGuid().ToString("N") + ".ortr");
            string siblingInDataRoot = Path.Combine(root, "secret.ortr");
            File.WriteAllBytes(outsideRoot, new byte[] { 9, 9, 9 });
            File.WriteAllBytes(siblingInDataRoot, new byte[] { 8, 8, 8 });
            try
            {
                Assert.That(ReplayExporter.ExportOrtr(root, "secret.ortr").ErrorCode, Is.EqualTo(ReplayExporter.ErrReplayNotFound));
                Assert.That(ReplayExporter.ExportOrtr(root, "Replays/../secret.ortr").ErrorCode, Is.EqualTo(ReplayExporter.ErrReplayNotFound));
                Assert.That(ReplayExporter.ExportOrtr(root, $"Replays/../../{Path.GetFileName(outsideRoot)}").ErrorCode, Is.EqualTo(ReplayExporter.ErrReplayNotFound));
                Assert.That(ReplayExporter.ExportOrtr(root, outsideRoot).ErrorCode, Is.EqualTo(ReplayExporter.ErrReplayNotFound));
                Assert.That(ReplayExporter.ExportOrtr(root, "Replays/2026-07/bad\0name.ortr").ErrorCode, Is.EqualTo(ReplayExporter.ErrReplayNotFound));
                Assert.That(Directory.Exists(ReplayExporter.ExportsDirectory(root)), Is.False);
            }
            finally
            {
                if (File.Exists(outsideRoot)) File.Delete(outsideRoot);
            }
        }

        [Test]
        public void ExportOrtrRejectsTrailingWhitespaceTrailingDotsAndControlChars()
        {
            var written = ReplayPath.WriteAtomic(root, CreateMinimalReplay(), "Trailing Check");
            string[] malformed =
            {
                written.RelativePath + " ",
                written.RelativePath + ".",
                written.RelativePath + " . ",
                written.RelativePath + "\t",
                written.RelativePath + "\n",
                written.FullPath + " ",
                written.FullPath + ".",
                written.RelativePath.Replace("Replays/", "Replays /", StringComparison.Ordinal),
                written.RelativePath.Replace("Replays/", "Replays./", StringComparison.Ordinal),
                written.RelativePath.Replace(".ortr", ".ortr\u0001", StringComparison.Ordinal)
            };

            foreach (string candidate in malformed)
            {
                var res = ReplayExporter.ExportOrtr(root, candidate);
                Assert.That(res.Succeeded, Is.False, $"Expected rejection for '{candidate}'.");
                Assert.That(res.ExportedPath, Is.Null, $"Expected null ExportedPath for '{candidate}'.");
                Assert.That(res.ErrorCode, Is.EqualTo(ReplayExporter.ErrReplayNotFound), $"Expected ERR_REPLAY_NOT_FOUND for '{candidate}'.");
            }

            Assert.That(Directory.Exists(ReplayExporter.ExportsDirectory(root)), Is.False);
            Assert.That(ReplayExporter.ExportOrtr(root, written.RelativePath).Succeeded, Is.True);
        }

        [Test]
        public void ExportOrtrRejectsSymlinkEscapingReplaysButAllowsInternalSymlink()
        {
            var written = ReplayPath.WriteAtomic(root, CreateMinimalReplay(), "Valid Replay");
            string outsideTarget = Path.Combine(root, "outside-secret.ortr");
            File.Copy(written.FullPath, outsideTarget);

            string monthDir = Path.GetDirectoryName(written.FullPath)!;
            string escapingLink = Path.Combine(monthDir, "escape-link.ortr");
            string internalLink = Path.Combine(monthDir, "internal-link.ortr");
            try
            {
                File.CreateSymbolicLink(escapingLink, outsideTarget);
                File.CreateSymbolicLink(internalLink, written.FullPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Assert.Ignore($"Symbolic links unavailable in current environment: {ex.Message}");
                return;
            }

            var escaped = ReplayExporter.ExportOrtr(root, ReplayPath.NormalizeRelativePath(root, escapingLink));
            var allowed = ReplayExporter.ExportOrtr(root, ReplayPath.NormalizeRelativePath(root, internalLink));

            Assert.That(escaped.Succeeded, Is.False);
            Assert.That(escaped.ErrorCode, Is.EqualTo(ReplayExporter.ErrReplayNotFound));
            Assert.That(allowed.Succeeded, Is.True, allowed.ErrorMessage);
        }

        [Test]
        public void RelativeTimeFormatsElapsedBucketsCompactUtcAndMalformedStrings()
        {
            var now = new DateTimeOffset(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);

            Assert.That(RelativeTime.Format("2026-07-15T12:00:30Z", now), Is.EqualTo(Texts.Common.AgeSeconds()));
            Assert.That(RelativeTime.Format("2026-07-15T11:59:01Z", now), Is.EqualTo(Texts.Common.AgeSeconds()));
            Assert.That(RelativeTime.Format("2026-07-15T11:55:00Z", now), Is.EqualTo(Texts.Common.AgeMinutes(5)));
            Assert.That(RelativeTime.Format("2026-07-15T09:00:00Z", now), Is.EqualTo(Texts.Common.AgeHours(3)));
            Assert.That(RelativeTime.Format("2026-07-14T11:00:00Z", now), Is.EqualTo(Texts.Common.AgeOneDay()));
            Assert.That(RelativeTime.Format("2026-07-11T12:00:00Z", now), Is.EqualTo(Texts.Common.AgeDays(4)));
            Assert.That(RelativeTime.Format("2026-07-01T08:30:00Z", now), Is.EqualTo("2026-07-01"));
            Assert.That(RelativeTime.Format("20260715T114500Z", now), Is.EqualTo(Texts.Common.AgeMinutes(15)));
            Assert.That(RelativeTime.Format(null, now), Is.EqualTo(Texts.Common.DateMissing()));
            Assert.That(RelativeTime.Format("", now), Is.EqualTo(Texts.Common.DateMissing()));
            Assert.That(RelativeTime.Format("not-a-timestamp", now), Is.EqualTo(Texts.Common.DateMissing()));
        }
    }
}
