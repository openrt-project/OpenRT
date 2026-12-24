using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using NUnit.Framework;
using OpenRT.Formats;

namespace OpenRT.Tests.Formats
{
    [TestFixture]
    public class PackageArchiveTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-pkg-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }

        // Windows refuses a reader that does not share writing while another program holds the file open to write it.
        [Test]
        public void APackageAnotherProgramHoldsOpenIsStillOpened()
        {
            string path = Path.Combine(root, "held.ortm");
            using (var package = PackageArchive.Create())
            {
                package.SetEntry("map.cbor", new byte[] { 1 });
                package.Save(path);
            }
            using var writer = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);

            using var opened = PackageArchive.Open(path);

            Assert.That(opened.Contains("map.cbor"), Is.True);
        }

        [Test]
        public void RoundTripSupportsStoreDeflateUtf8PathsAndSetsUtf8Flags()
        {
            string path = Path.Combine(root, "map.ortm");
            byte[] cbor = { 0xA1, 0x00, 0x82, 0x01, 0x00 };
            byte[] audio = Encoding.UTF8.GetBytes("fake-ogg-stream");
            byte[] image = Encoding.UTF8.GetBytes("fake-png-stream");
            string stemDotsName = "tracks/wait...ogg";
            string maxName = new string('a', PackageArchive.MaxEntryNameBytes);

            using (var pkg = PackageArchive.Create())
            {
                pkg.SetEntry("map.cbor", cbor, CompressionLevel.Optimal);
                pkg.SetEntry("café/日本語.png", image, CompressionLevel.NoCompression);
                pkg.SetEntry(stemDotsName, audio, CompressionLevel.NoCompression);
                pkg.SetEntry(maxName, new byte[] { 1, 2, 3 }, CompressionLevel.Optimal);
                pkg.Save(path);
            }

            Assert.That(Directory.GetFiles(root, "*.tmp"), Is.Empty);
            byte[] rawZip = File.ReadAllBytes(path);
            AssertAllHeadersHaveUtf8Flag(rawZip);

            using var reopened = PackageArchive.Open(path);
            Assert.That(reopened.EntryNames, Is.EqualTo(new[] { "map.cbor", "café/日本語.png", stemDotsName, maxName }));
            Assert.That(reopened.ReadAllBytes("map.cbor"), Is.EqualTo(cbor));
            Assert.That(reopened.ReadAllBytes("café/日本語.png"), Is.EqualTo(image));
            Assert.That(reopened.ReadAllBytes(stemDotsName), Is.EqualTo(audio));
            Assert.That(reopened.ReadAllBytes(maxName), Is.EqualTo(new byte[] { 1, 2, 3 }));
        }

        [Test]
        public void ResavePreservesUnknownEntriesAndAtomicallyReplacesOpenFile()
        {
            string path = Path.Combine(root, "package.ortm");
            byte[] unknownBinary = { 0xDE, 0xAD, 0xBE, 0xEF };

            using (var initial = PackageArchive.Create())
            {
                initial.SetEntry("map.cbor", new byte[] { 1, 2, 3 });
                initial.SetEntry("extras/unknown.dat", unknownBinary, CompressionLevel.NoCompression);
                initial.SetText("notes.txt", "keep me");
                initial.Save(path);
            }

            using (var reopened = PackageArchive.Open(path))
            {
                reopened.SetEntry("map.cbor", new byte[] { 4, 5, 6, 7 });
                reopened.Save(path);
                Assert.That(reopened.ReadAllBytes("map.cbor"), Is.EqualTo(new byte[] { 4, 5, 6, 7 }));
                Assert.That(reopened.ReadAllBytes("extras/unknown.dat"), Is.EqualTo(unknownBinary));
                Assert.That(reopened.ReadText("notes.txt"), Is.EqualTo("keep me"));
            }
        }

        [TestCase("")]
        [TestCase("/map.cbor")]
        [TestCase("images\\bg.png")]
        [TestCase("..")]
        [TestCase("../evil.txt")]
        [TestCase("a/../b.txt")]
        [TestCase("a/..")]
        [TestCase("a//b.txt")]
        [TestCase("dir/")]
        public void SetEntryRejectsUnsafeEntryNames(string badName)
        {
            using var pkg = PackageArchive.Create();
            Assert.That(
                () => pkg.SetEntry(badName, new byte[] { 1 }),
                Throws.TypeOf<ArgumentException>().With.Message.Contain("ERR_PACKAGE_ENTRY_NAME_INVALID"));
        }

        [Test]
        public void SetEntryRejectsNamesExceeding255Utf8Bytes()
        {
            using var pkg = PackageArchive.Create();
            string ascii256 = new string('a', 256);
            string utf8Over255 = new string('水', 86); // 86 * 3 = 258 UTF-8 bytes, < 255 UTF-16 chars

            Assert.That(
                () => pkg.SetEntry(ascii256, new byte[] { 1 }),
                Throws.TypeOf<ArgumentException>().With.Message.Contain("ERR_PACKAGE_ENTRY_NAME_TOO_LONG"));
            Assert.That(
                () => pkg.SetEntry(utf8Over255, new byte[] { 1 }),
                Throws.TypeOf<ArgumentException>().With.Message.Contain("ERR_PACKAGE_ENTRY_NAME_TOO_LONG"));
        }

        [Test]
        public void OpenRejectsEmptyOrCorruptArchive()
        {
            Assert.That(
                () => PackageArchive.Open(new MemoryStream(Array.Empty<byte>())),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_PACKAGE_INVALID"));

            Assert.That(
                () => PackageArchive.Open(new MemoryStream(Encoding.UTF8.GetBytes("not a zip archive at all"))),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_PACKAGE_INVALID"));

            byte[] cdBeforeLfh = new byte[69];
            BinaryPrimitives.WriteUInt32LittleEndian(cdBeforeLfh.AsSpan(0, 4), 0x02014b50);
            BinaryPrimitives.WriteUInt16LittleEndian(cdBeforeLfh.AsSpan(8, 2), 0x0800);
            BinaryPrimitives.WriteUInt16LittleEndian(cdBeforeLfh.AsSpan(28, 2), 1);
            cdBeforeLfh[46] = (byte)'a';
            BinaryPrimitives.WriteUInt32LittleEndian(cdBeforeLfh.AsSpan(47, 4), 0x06054b50);
            BinaryPrimitives.WriteUInt16LittleEndian(cdBeforeLfh.AsSpan(55, 2), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(cdBeforeLfh.AsSpan(57, 2), 1);
            BinaryPrimitives.WriteUInt32LittleEndian(cdBeforeLfh.AsSpan(59, 4), 47);
            BinaryPrimitives.WriteUInt32LittleEndian(cdBeforeLfh.AsSpan(63, 4), 0);
            Assert.That(
                () => PackageArchive.Open(new MemoryStream(cdBeforeLfh)),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_PACKAGE_INVALID"));
        }

        [Test]
        public void OpenRejectsMissingUtf8FlagInCentralOrLocalHeader()
        {
            byte[] valid = BuildPackageBytes(("map.cbor", new byte[] { 1, 2, 3 }, CompressionLevel.NoCompression));

            byte[] missingCdFlag = (byte[])valid.Clone();
            PatchZipHeaders(missingCdFlag, (b, cd, _) =>
            {
                ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(cd + 8, 2));
                BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(cd + 8, 2), (ushort)(flags & ~0x0800));
            });
            Assert.That(
                () => PackageArchive.Open(new MemoryStream(missingCdFlag)),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_PACKAGE_ENTRY_UTF8_FLAG_MISSING"));

            byte[] missingLfhFlag = (byte[])valid.Clone();
            PatchZipHeaders(missingLfhFlag, (b, _, lfh) =>
            {
                ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(lfh + 6, 2));
                BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(lfh + 6, 2), (ushort)(flags & ~0x0800));
            });
            Assert.That(
                () => PackageArchive.Open(new MemoryStream(missingLfhFlag)),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_PACKAGE_ENTRY_UTF8_FLAG_MISSING"));
        }

        [Test]
        public void OpenRejectsEncryptedAndUnsupportedCompressionEntries()
        {
            byte[] valid = BuildPackageBytes(("map.cbor", new byte[] { 1, 2, 3 }, CompressionLevel.Optimal));

            byte[] encrypted = (byte[])valid.Clone();
            PatchZipHeaders(encrypted, (b, cd, lfh) =>
            {
                ushort cdFlags = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(cd + 8, 2));
                BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(cd + 8, 2), (ushort)(cdFlags | 0x0001));
                ushort lfhFlags = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(lfh + 6, 2));
                BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(lfh + 6, 2), (ushort)(lfhFlags | 0x0001));
            });
            Assert.That(
                () => PackageArchive.Open(new MemoryStream(encrypted)),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_PACKAGE_ENTRY_ENCRYPTED"));

            byte[] deflate64 = (byte[])valid.Clone();
            PatchZipHeaders(deflate64, (b, cd, lfh) =>
            {
                BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(cd + 10, 2), 9);
                BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(lfh + 8, 2), 9);
            });
            Assert.That(
                () => PackageArchive.Open(new MemoryStream(deflate64)),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_PACKAGE_COMPRESSION_UNSUPPORTED"));
        }

        [TestCase("/abs.txt", "ERR_PACKAGE_ENTRY_NAME_INVALID")]
        [TestCase("dir\\file.txt", "ERR_PACKAGE_ENTRY_NAME_INVALID")]
        [TestCase("../escape.txt", "ERR_PACKAGE_ENTRY_NAME_INVALID")]
        [TestCase("sub/../escape.txt", "ERR_PACKAGE_ENTRY_NAME_INVALID")]
        [TestCase("..", "ERR_PACKAGE_ENTRY_NAME_INVALID")]
        public void OpenRejectsBadEntryNamesInArchive(string badName, string expectedCode)
        {
            byte[] zip = BuildRawZipWithUtf8Flag((badName, new byte[] { 1 }));
            Assert.That(
                () => PackageArchive.Open(new MemoryStream(zip)),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain(expectedCode));
        }

        [Test]
        public void OpenRejectsEmptyNameOverlongNameAndDuplicateEntries()
        {
            byte[] emptyNameZip = BuildSingleEntryRawZip(Array.Empty<byte>(), Array.Empty<byte>());
            Assert.That(
                () => PackageArchive.Open(new MemoryStream(emptyNameZip)),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_PACKAGE_ENTRY_NAME_INVALID"));

            byte[] overlongZip = BuildRawZipWithUtf8Flag((new string('x', 256), new byte[] { 1 }));
            Assert.That(
                () => PackageArchive.Open(new MemoryStream(overlongZip)),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_PACKAGE_ENTRY_NAME_TOO_LONG"));

            byte[] duplicateZip = BuildRawZipWithUtf8Flag(("map.cbor", new byte[] { 1 }), ("map.cbor", new byte[] { 2 }));
            Assert.That(
                () => PackageArchive.Open(new MemoryStream(duplicateZip)),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_PACKAGE_ENTRY_DUPLICATE"));
        }

        [Test]
        public void OpenRejectsOver2GiBHeadersAndStreamingZipBombWithForgedHeaders()
        {
            byte[] over2GiB = BuildPackageBytes(
                ("a.bin", new byte[] { 1 }, CompressionLevel.NoCompression),
                ("b.bin", new byte[] { 2 }, CompressionLevel.NoCompression));
            PatchZipHeaders(over2GiB, (b, cd, _) =>
                BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(cd + 24, 4), 0x40000001u));

            Assert.That(
                () => PackageArchive.Open(new MemoryStream(over2GiB)),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_PACKAGE_SIZE_EXCEEDED"));

            byte[] bomb = BuildPackageBytes(("bomb.bin", new byte[100_000], CompressionLevel.Optimal));
            PatchZipHeaders(bomb, (b, cd, lfh) =>
            {
                BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(cd + 24, 4), 10u);
                BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(lfh + 22, 4), 10u);
            });

            Assert.That(
                () => PackageArchive.Open(new MemoryStream(bomb), maxUnpackedBytes: 65_536),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_PACKAGE_SIZE_EXCEEDED"));
            Assert.That(
                () => PackageArchive.Open(new MemoryStream(bomb), maxUnpackedBytes: 200_000),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_PACKAGE_INVALID"));
        }

        [Test]
        public void ReadEntryLimitAndMissingEntryAreEnforced()
        {
            byte[] valid = BuildPackageBytes(("map.cbor", new byte[1024], CompressionLevel.Optimal));
            using var pkg = PackageArchive.Open(new MemoryStream(valid));

            Assert.That(
                () => pkg.ReadAllBytes("map.cbor", maxBytes: 512),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_PACKAGE_SIZE_EXCEEDED"));
            Assert.That(
                () => pkg.ReadAllBytes("missing.cbor"),
                Throws.TypeOf<FileNotFoundException>().With.Message.Contain("ERR_PACKAGE_ENTRY_MISSING"));
            Assert.That(pkg.TryReadAllBytes("missing.cbor", out _), Is.False);
        }

        private static byte[] BuildPackageBytes(params (string Name, byte[] Data, CompressionLevel Level)[] entries)
        {
            using var ms = new MemoryStream();
            using (var pkg = PackageArchive.Create())
            {
                foreach (var (name, data, level) in entries)
                    pkg.SetEntry(name, data, level);
                pkg.Save(ms);
            }
            return ms.ToArray();
        }

        private static byte[] BuildRawZipWithUtf8Flag(params (string Name, byte[] Data)[] entries)
        {
            using var ms = new MemoryStream();
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: Encoding.UTF8))
            {
                foreach (var (name, data) in entries)
                {
                    var entry = zip.CreateEntry(name, CompressionLevel.NoCompression);
                    using var stream = entry.Open();
                    stream.Write(data, 0, data.Length);
                }
            }
            byte[] bytes = ms.ToArray();
            PatchZipHeaders(bytes, (b, cd, lfh) =>
            {
                ushort cdFlags = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(cd + 8, 2));
                BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(cd + 8, 2), (ushort)(cdFlags | 0x0800));
                ushort lfhFlags = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(lfh + 6, 2));
                BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(lfh + 6, 2), (ushort)(lfhFlags | 0x0800));
            });
            return bytes;
        }

        private static byte[] BuildSingleEntryRawZip(byte[] nameBytes, byte[] emptyData)
        {
            int lfhSize = 30 + nameBytes.Length + emptyData.Length;
            int cdSize = 46 + nameBytes.Length;
            byte[] bytes = new byte[lfhSize + cdSize + 22];

            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0, 4), 0x04034b50);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4, 2), 20);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(6, 2), 0x0800);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(26, 2), (ushort)nameBytes.Length);
            nameBytes.CopyTo(bytes.AsSpan(30));

            int cd = lfhSize;
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(cd, 4), 0x02014b50);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(cd + 4, 2), 20);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(cd + 6, 2), 20);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(cd + 8, 2), 0x0800);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(cd + 28, 2), (ushort)nameBytes.Length);
            nameBytes.CopyTo(bytes.AsSpan(cd + 46));

            int eocd = lfhSize + cdSize;
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(eocd, 4), 0x06054b50);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(eocd + 8, 2), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(eocd + 10, 2), 1);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(eocd + 12, 4), (uint)cdSize);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(eocd + 16, 4), (uint)lfhSize);
            return bytes;
        }

        [Test]
        public void NonSeekableStreamOpensAndValidatesCleanly()
        {
            byte[] zip = BuildPackageBytes(("map.cbor", new byte[] { 10, 20, 30 }, CompressionLevel.Optimal));
            using var nonSeekable = new NonSeekableReadStream(zip);
            using var pkg = PackageArchive.Open(nonSeekable);
            Assert.That(pkg.ReadAllBytes("map.cbor"), Is.EqualTo(new byte[] { 10, 20, 30 }));
        }

        private static void AssertAllHeadersHaveUtf8Flag(byte[] zipBytes)
        {
            PatchZipHeaders(zipBytes, (b, cd, lfh) =>
            {
                ushort cdFlags = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(cd + 8, 2));
                ushort lfhFlags = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(lfh + 6, 2));
                Assert.That(cdFlags & 0x0800, Is.EqualTo(0x0800));
                Assert.That(lfhFlags & 0x0800, Is.EqualTo(0x0800));
            });
        }

        private static void PatchZipHeaders(byte[] zipBytes, Action<byte[], int, int> patch)
        {
            int eocd = zipBytes.Length - 22;
            while (eocd >= 0 && BinaryPrimitives.ReadUInt32LittleEndian(zipBytes.AsSpan(eocd, 4)) != 0x06054b50)
                eocd--;

            ushort count = BinaryPrimitives.ReadUInt16LittleEndian(zipBytes.AsSpan(eocd + 10, 2));
            int cd = (int)BinaryPrimitives.ReadUInt32LittleEndian(zipBytes.AsSpan(eocd + 16, 4));

            for (int i = 0; i < count; i++)
            {
                ushort nameLen = BinaryPrimitives.ReadUInt16LittleEndian(zipBytes.AsSpan(cd + 28, 2));
                ushort extraLen = BinaryPrimitives.ReadUInt16LittleEndian(zipBytes.AsSpan(cd + 30, 2));
                ushort commentLen = BinaryPrimitives.ReadUInt16LittleEndian(zipBytes.AsSpan(cd + 32, 2));
                int lfh = (int)BinaryPrimitives.ReadUInt32LittleEndian(zipBytes.AsSpan(cd + 42, 4));
                patch(zipBytes, cd, lfh);
                cd += 46 + nameLen + extraLen + commentLen;
            }
        }

        [Test]
        public void SaveToWriteOnlyStreamSetsUtf8FlagsViaBuffer()
        {
            var backing = new MemoryStream();
            using (var writeOnly = new WriteOnlySeekableStream(backing))
            using (var pkg = PackageArchive.Create())
            {
                pkg.SetEntry("map.cbor", new byte[] { 1, 2, 3 });
                pkg.Save(writeOnly);
            }

            byte[] written = backing.ToArray();
            AssertAllHeadersHaveUtf8Flag(written);
            using var reopened = PackageArchive.Open(new MemoryStream(written));
            Assert.That(reopened.ReadAllBytes("map.cbor"), Is.EqualTo(new byte[] { 1, 2, 3 }));
        }

        private sealed class NonSeekableReadStream : Stream
        {
            private readonly MemoryStream inner;
            public NonSeekableReadStream(byte[] data) => inner = new MemoryStream(data);
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
        }

        private sealed class WriteOnlySeekableStream : Stream
        {
            private readonly MemoryStream inner;
            public WriteOnlySeekableStream(MemoryStream inner) => this.inner = inner;
            public override bool CanRead => false;
            public override bool CanSeek => true;
            public override bool CanWrite => true;
            public override long Length => inner.Length;
            public override long Position { get => inner.Position; set => inner.Position = value; }
            public override void Flush() => inner.Flush();
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
            public override void SetLength(long value) => inner.SetLength(value);
            public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
        }
    }
}
