using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using OpenRT.Library;
using OpenRT.Storage;

namespace OpenRT.Formats
{
    /// <summary>
    /// Reads and writes OpenRT zip packages (<c>.ortm</c>, <c>.orts</c>, <c>.ortr</c>, <c>.ortb</c>), enforcing
    /// UTF-8 entry flags, safe entry paths, Store/Deflate compression, non-encryption, name length limits,
    /// streaming 2 GiB unpacked bounds, unknown-entry preservation on re-save, and atomic writes.
    /// </summary>
    public sealed class PackageArchive : IDisposable
    {
        /// <summary>Maximum cumulative unpacked size across all entries in a package (2 GiB).</summary>
        public const long MaxUnpackedBytes = 2L * 1024 * 1024 * 1024;

        /// <summary>Maximum encoded UTF-8 byte length of a single entry name.</summary>
        public const int MaxEntryNameBytes = 255;

        private const int StreamBufferBytes = 65536;
        private const ushort Utf8Flag = 0x0800;
        private const ushort EncryptedFlagsMask = 0x0001 | 0x0040;
        private const ushort CompressionStore = 0;
        private const ushort CompressionDeflate = 8;
        private const ushort CompressionAes = 99;
        private const uint SignatureLocalFileHeader = 0x04034b50;
        private const uint SignatureCentralDirectory = 0x02014b50;
        private const uint SignatureEndOfCentralDirectory = 0x06054b50;
        private const uint SignatureZip64EndOfCentralDirectory = 0x06064b50;
        private const uint SignatureZip64Locator = 0x07064b50;
        private const ushort Zip64ExtraFieldId = 0x0001;

        private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        private readonly record struct SourceEntryMeta(
            ushort CompressionMethod,
            long UncompressedSize,
            long CompressedSize,
            long DataOffset,
            bool IsDirectory);
        private readonly record struct PendingEntry(byte[] Data, CompressionLevel Compression);
        private readonly record struct CentralDirectoryInfo(long Offset, ulong EntryCount, ulong Size);

        private string? sourcePath;
        private Stream? sourceStream;
        private bool ownsSourceStream;
        private ZipArchive? sourceArchive;
        private Dictionary<string, SourceEntryMeta> sourceEntries = new(StringComparer.Ordinal);
        private readonly Dictionary<string, PendingEntry> pendingEntries = new(StringComparer.Ordinal);
        private readonly HashSet<string> removedEntries = new(StringComparer.Ordinal);
        private readonly List<string> entryOrder = new();
        private bool disposed;

        private PackageArchive()
        {
        }

        /// <summary>Creates an empty in-memory package ready for entries and saving.</summary>
        public static PackageArchive Create() => new();

        /// <summary>
        /// Opens and validates an existing package file at <paramref name="path"/>.
        /// </summary>
        public static PackageArchive Open(string path, long maxUnpackedBytes = MaxUnpackedBytes)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            string fullPath = Path.GetFullPath(path);
            var stream = SongFiles.OpenShared(fullPath);
            try
            {
                return OpenCore(stream, leaveOpen: false, fullPath, maxUnpackedBytes);
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }

        /// <summary>
        /// Opens and validates an existing package from <paramref name="stream"/>. Non-seekable streams are buffered
        /// within the unpacked size limit before validation.
        /// </summary>
        public static PackageArchive Open(Stream stream, bool leaveOpen = false, long maxUnpackedBytes = MaxUnpackedBytes)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (!stream.CanRead)
                throw new ArgumentException("ERR_PACKAGE_INVALID: package stream must be readable.", nameof(stream));
            if (maxUnpackedBytes <= 0 || maxUnpackedBytes > MaxUnpackedBytes)
                throw new ArgumentOutOfRangeException(nameof(maxUnpackedBytes), maxUnpackedBytes, $"ERR_PACKAGE_SIZE_EXCEEDED: limit must be 1 to {MaxUnpackedBytes} bytes.");

            if (stream.CanSeek)
                return OpenCore(stream, leaveOpen, sourcePath: null, maxUnpackedBytes);

            var buffered = CopyToBoundedMemory(stream, maxUnpackedBytes + (16L * 1024 * 1024));
            try
            {
                if (!leaveOpen)
                    stream.Dispose();
                return OpenCore(buffered, leaveOpen: false, sourcePath: null, maxUnpackedBytes);
            }
            catch
            {
                buffered.Dispose();
                throw;
            }
        }

        private static MemoryStream CopyToBoundedMemory(Stream source, long maxBytes)
        {
            var ms = new MemoryStream();
            byte[] buffer = ArrayPool<byte>.Shared.Rent(StreamBufferBytes);
            try
            {
                long total = 0;
                int read;
                while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    total += read;
                    if (total > maxBytes)
                        throw new InvalidDataException($"ERR_PACKAGE_SIZE_EXCEEDED: package stream exceeds {maxBytes} bytes.");
                    ms.Write(buffer, 0, read);
                }
                ms.Position = 0;
                return ms;
            }
            catch
            {
                ms.Dispose();
                throw;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        /// <summary>
        /// Checks what a package's two lists of entries state, by the same rules as <see cref="Open(string, long)"/>, without
        /// unpacking anything, and returns the number of entries. A reader that uses it checks each entry's content as it
        /// reads it.
        /// </summary>
        internal static int ValidateHeaders(Stream stream, long maxUnpackedBytes) =>
            ValidateZipHeaders(stream, maxUnpackedBytes).Count;

        private static PackageArchive OpenCore(Stream workingStream, bool leaveOpen, string? sourcePath, long maxUnpackedBytes)
        {
            if (maxUnpackedBytes <= 0 || maxUnpackedBytes > MaxUnpackedBytes)
                throw new ArgumentOutOfRangeException(nameof(maxUnpackedBytes), maxUnpackedBytes, $"ERR_PACKAGE_SIZE_EXCEEDED: limit must be 1 to {MaxUnpackedBytes} bytes.");

            var metas = ValidateZipHeaders(workingStream, maxUnpackedBytes);
            workingStream.Position = 0;

            ZipArchive archive;
            try
            {
                archive = new ZipArchive(workingStream, ZipArchiveMode.Read, leaveOpen: true, entryNameEncoding: StrictUtf8);
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException($"ERR_PACKAGE_INVALID: {ex.Message}", ex);
            }
            try
            {
                if (archive.Entries.Count != metas.Count)
                    throw new InvalidDataException("ERR_PACKAGE_INVALID: central directory entry count mismatch.");

                var order = new List<string>(metas.Count);
                byte[] buffer = ArrayPool<byte>.Shared.Rent(StreamBufferBytes);
                try
                {
                    long totalUnpacked = 0;
                    foreach (var entry in archive.Entries)
                    {
                        if (entry.IsEncrypted)
                            throw new InvalidDataException($"ERR_PACKAGE_ENTRY_ENCRYPTED: entry '{entry.FullName}' is encrypted.");
                        if (!metas.TryGetValue(entry.FullName, out var meta))
                            throw new InvalidDataException($"ERR_PACKAGE_INVALID: unexpected entry '{entry.FullName}'.");

                        using var slice = new BoundedSliceStream(workingStream, meta.DataOffset, meta.CompressedSize);
                        using var deflate = meta.CompressionMethod == CompressionDeflate
                            ? new DeflateStream(slice, CompressionMode.Decompress, leaveOpen: true)
                            : null;
                        Stream payloadStream = deflate ?? (Stream)slice;

                        long actualUnpacked = 0;
                        int read;
                        while ((read = payloadStream.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            actualUnpacked += read;
                            totalUnpacked += read;
                            if (totalUnpacked > maxUnpackedBytes)
                                throw new InvalidDataException($"ERR_PACKAGE_SIZE_EXCEEDED: archive unpacked size exceeds {maxUnpackedBytes} bytes.");
                            if (meta.IsDirectory)
                                throw new InvalidDataException($"ERR_PACKAGE_ENTRY_NAME_INVALID: directory entry '{entry.FullName}' cannot hold data.");
                        }

                        if (actualUnpacked != meta.UncompressedSize)
                            throw new InvalidDataException($"ERR_PACKAGE_INVALID: entry '{entry.FullName}' unpacked to {actualUnpacked} bytes, expected {meta.UncompressedSize}.");

                        if (!meta.IsDirectory)
                            order.Add(entry.FullName);
                    }
                }
                catch (InvalidDataException ex) when (!ex.Message.StartsWith("ERR_PACKAGE_", StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"ERR_PACKAGE_INVALID: {ex.Message}", ex);
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                }

                var package = new PackageArchive
                {
                    sourcePath = sourcePath,
                    sourceStream = workingStream,
                    ownsSourceStream = !leaveOpen,
                    sourceArchive = archive,
                    sourceEntries = metas
                };
                package.entryOrder.AddRange(order);
                return package;
            }
            catch
            {
                archive.Dispose();
                throw;
            }
        }

        /// <summary>Active file entry names in archive order.</summary>
        public IReadOnlyList<string> EntryNames
        {
            get
            {
                ThrowIfDisposed();
                return entryOrder.ToArray();
            }
        }

        /// <summary>Whether an active file entry named <paramref name="entryName"/> exists.</summary>
        public bool Contains(string entryName)
        {
            ThrowIfDisposed();
            if (string.IsNullOrEmpty(entryName)) return false;
            if (pendingEntries.ContainsKey(entryName)) return true;
            return !removedEntries.Contains(entryName)
                && sourceEntries.TryGetValue(entryName, out var meta)
                && !meta.IsDirectory;
        }

        /// <summary>Opens a readable stream for <paramref name="entryName"/>.</summary>
        public Stream OpenRead(string entryName)
        {
            ThrowIfDisposed();
            ArgumentException.ThrowIfNullOrEmpty(entryName);

            if (pendingEntries.TryGetValue(entryName, out var pending))
                return new MemoryStream(pending.Data, writable: false);

            if (!removedEntries.Contains(entryName)
                && sourceEntries.TryGetValue(entryName, out var meta)
                && !meta.IsDirectory
                && sourceArchive != null)
            {
                var entry = sourceArchive.GetEntry(entryName);
                if (entry != null)
                    return entry.Open();
            }

            throw new FileNotFoundException($"ERR_PACKAGE_ENTRY_MISSING: entry '{entryName}' does not exist in package.", entryName);
        }

        /// <summary>Reads all bytes of <paramref name="entryName"/>, refusing entries larger than <paramref name="maxBytes"/>.</summary>
        public byte[] ReadAllBytes(string entryName, long maxBytes = MaxUnpackedBytes)
        {
            if (!TryReadAllBytes(entryName, out byte[] data, maxBytes))
                throw new FileNotFoundException($"ERR_PACKAGE_ENTRY_MISSING: entry '{entryName}' does not exist in package.", entryName);
            return data;
        }

        /// <summary>
        /// Reads <paramref name="entryName"/> into <paramref name="data"/> if present. Throws if the entry exceeds
        /// <paramref name="maxBytes"/>.
        /// </summary>
        public bool TryReadAllBytes(string entryName, out byte[] data, long maxBytes = MaxUnpackedBytes)
        {
            ThrowIfDisposed();
            if (maxBytes < 0 || maxBytes > MaxUnpackedBytes)
                throw new ArgumentOutOfRangeException(nameof(maxBytes), maxBytes, $"ERR_PACKAGE_SIZE_EXCEEDED: limit must be 0 to {MaxUnpackedBytes} bytes.");

            if (string.IsNullOrEmpty(entryName))
            {
                data = Array.Empty<byte>();
                return false;
            }

            if (pendingEntries.TryGetValue(entryName, out var pending))
            {
                if (pending.Data.Length > maxBytes)
                    throw new InvalidDataException($"ERR_PACKAGE_SIZE_EXCEEDED: entry '{entryName}' exceeds {maxBytes} bytes.");
                data = pending.Data.ToArray();
                return true;
            }

            if (!removedEntries.Contains(entryName)
                && sourceEntries.TryGetValue(entryName, out var meta)
                && !meta.IsDirectory
                && sourceArchive != null)
            {
                var entry = sourceArchive.GetEntry(entryName);
                if (entry != null)
                {
                    if (meta.UncompressedSize > maxBytes)
                        throw new InvalidDataException($"ERR_PACKAGE_SIZE_EXCEEDED: entry '{entryName}' exceeds {maxBytes} bytes.");
                    using var stream = entry.Open();
                    data = ReadStreamBounded(stream, entryName, maxBytes);
                    return true;
                }
            }

            data = Array.Empty<byte>();
            return false;
        }

        /// <summary>Reads <paramref name="entryName"/> as UTF-8 text (accepting an optional UTF-8 byte order mark).</summary>
        public string ReadText(string entryName, long maxBytes = MaxUnpackedBytes)
        {
            byte[] bytes = ReadAllBytes(entryName, maxBytes);
            using var reader = new StreamReader(new MemoryStream(bytes, writable: false), StrictUtf8, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }

        /// <summary>Adds or replaces <paramref name="entryName"/> with <paramref name="data"/>.</summary>
        public void SetEntry(string entryName, ReadOnlyMemory<byte> data, CompressionLevel compression = CompressionLevel.Optimal)
        {
            ThrowIfDisposed();
            ValidateWritableEntryName(entryName);

            long currentWithoutEntry = ComputeTotalUnpackedSizeExcluding(entryName);
            if (currentWithoutEntry + data.Length > MaxUnpackedBytes)
                throw new InvalidDataException($"ERR_PACKAGE_SIZE_EXCEEDED: package unpacked size exceeds {MaxUnpackedBytes} bytes.");

            bool existed = Contains(entryName);
            removedEntries.Remove(entryName);
            pendingEntries[entryName] = new PendingEntry(data.ToArray(), compression);
            if (!existed)
                entryOrder.Add(entryName);
        }

        /// <summary>Adds or replaces <paramref name="entryName"/> by reading <paramref name="content"/> within package size limits.</summary>
        public void SetEntry(string entryName, Stream content, CompressionLevel compression = CompressionLevel.Optimal)
        {
            ThrowIfDisposed();
            ArgumentNullException.ThrowIfNull(content);
            ValidateWritableEntryName(entryName);

            long budget = MaxUnpackedBytes - ComputeTotalUnpackedSizeExcluding(entryName);
            byte[] bytes = ReadStreamBounded(content, entryName, budget);
            SetEntry(entryName, bytes, compression);
        }

        /// <summary>Adds or replaces <paramref name="entryName"/> with UTF-8 text without a byte order mark.</summary>
        public void SetText(string entryName, string text, CompressionLevel compression = CompressionLevel.Optimal)
        {
            ArgumentNullException.ThrowIfNull(text);
            SetEntry(entryName, StrictUtf8.GetBytes(text), compression);
        }

        /// <summary>Removes <paramref name="entryName"/> from the package; returns false if absent.</summary>
        public bool RemoveEntry(string entryName)
        {
            ThrowIfDisposed();
            if (!Contains(entryName))
                return false;

            pendingEntries.Remove(entryName);
            if (sourceEntries.ContainsKey(entryName))
                removedEntries.Add(entryName);
            entryOrder.Remove(entryName);
            return true;
        }

        /// <summary>
        /// Writes the package atomically to <paramref name="path"/> via a <c>.tmp</c> file, <c>Flush(true)</c>,
        /// and <c>File.Move</c>, preserving untouched entries (including unknown ones).
        /// </summary>
        public void Save(string path)
        {
            ThrowIfDisposed();
            ArgumentException.ThrowIfNullOrWhiteSpace(path);

            string fullPath = Path.GetFullPath(path);
            string? directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            long totalSize = ComputeTotalUnpackedSizeExcluding(null);
            if (totalSize > MaxUnpackedBytes)
                throw new InvalidDataException($"ERR_PACKAGE_SIZE_EXCEEDED: package unpacked size exceeds {MaxUnpackedBytes} bytes.");

            string temporary = fullPath + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
            bool sameAsSource = sourcePath != null && string.Equals(
                fullPath,
                sourcePath,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
            try
            {
                using (var outStream = new FileStream(temporary, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                {
                    WriteToStream(outStream);
                    // Ensure all archive bytes reach disk before atomic replacement.
                    outStream.Flush(flushToDisk: true);
                }

                if (sameAsSource)
                    ReleaseSourceHandles();

                FileReplacement.Move(temporary, fullPath, overwrite: true);

                if (sameAsSource)
                    ReopenSource(fullPath);
            }
            catch
            {
                try
                {
                    if (File.Exists(temporary))
                        File.Delete(temporary);
                }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
                {
                    Console.WriteLine($"[WARN] ERR_PACKAGE_SAVE_CLEANUP_FAILED: {temporary}: {cleanup.Message}");
                }
                throw;
            }
        }

        /// <summary>Writes the package to <paramref name="destination"/>, leaving <paramref name="destination"/> open.</summary>
        public void Save(Stream destination)
        {
            ThrowIfDisposed();
            ArgumentNullException.ThrowIfNull(destination);
            if (!destination.CanWrite)
                throw new ArgumentException("ERR_PACKAGE_INVALID: destination stream must be writable.", nameof(destination));

            long totalSize = ComputeTotalUnpackedSizeExcluding(null);
            if (totalSize > MaxUnpackedBytes)
                throw new InvalidDataException($"ERR_PACKAGE_SIZE_EXCEEDED: package unpacked size exceeds {MaxUnpackedBytes} bytes.");

            WriteToStream(destination);
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            ReleaseSourceHandles();
            pendingEntries.Clear();
            removedEntries.Clear();
            entryOrder.Clear();
        }

        private void ReleaseSourceHandles()
        {
            sourceArchive?.Dispose();
            sourceArchive = null;
            if (ownsSourceStream)
                sourceStream?.Dispose();
            sourceStream = null;
            ownsSourceStream = false;
        }
        private void ReopenSource(string fullPath)
        {
            var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            try
            {
                var updated = ValidateZipHeaders(stream, MaxUnpackedBytes);
                stream.Position = 0;
                var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true, entryNameEncoding: StrictUtf8);
                sourcePath = fullPath;
                sourceStream = stream;
                ownsSourceStream = true;
                sourceArchive = archive;
                sourceEntries = updated;
                pendingEntries.Clear();
                removedEntries.Clear();
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }

        private void WriteToStream(Stream destination)
        {
            if (!destination.CanRead || !destination.CanSeek)
            {
                using var buffer = new MemoryStream();
                WriteToSeekableReadableStream(buffer);
                buffer.Position = 0;
                buffer.CopyTo(destination);
                return;
            }

            WriteToSeekableReadableStream(destination);
        }

        private void WriteToSeekableReadableStream(Stream destination)
        {
            long baseOffset = destination.Position;
            using (var zip = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: Encoding.UTF8))
            {
                byte[] buffer = ArrayPool<byte>.Shared.Rent(StreamBufferBytes);
                try
                {
                    foreach (string name in entryOrder)
                    {
                        if (pendingEntries.TryGetValue(name, out var pending))
                        {
                            var entry = zip.CreateEntry(name, pending.Compression);
                            using var outEntry = entry.Open();
                            outEntry.Write(pending.Data, 0, pending.Data.Length);
                            continue;
                        }

                        if (!removedEntries.Contains(name)
                            && sourceEntries.TryGetValue(name, out var meta)
                            && !meta.IsDirectory
                            && sourceArchive != null)
                        {
                            var sourceEntry = sourceArchive.GetEntry(name);
                            if (sourceEntry == null)
                                continue;

                            var level = meta.CompressionMethod == CompressionStore
                                ? CompressionLevel.NoCompression
                                : CompressionLevel.Optimal;
                            var targetEntry = zip.CreateEntry(name, level);
                            using var inStream = sourceEntry.Open();
                            using var outStream = targetEntry.Open();
                            int read;
                            while ((read = inStream.Read(buffer, 0, buffer.Length)) > 0)
                                outStream.Write(buffer, 0, read);
                        }
                    }
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                }
            }

            EnsureUtf8FlagsSet(destination, baseOffset);
        }
        private long ComputeTotalUnpackedSizeExcluding(string? excludedEntry)
        {
            long total = 0;
            foreach (string name in entryOrder)
            {
                if (excludedEntry != null && string.Equals(name, excludedEntry, StringComparison.Ordinal))
                    continue;
                if (pendingEntries.TryGetValue(name, out var pending))
                    total += pending.Data.Length;
                else if (!removedEntries.Contains(name) && sourceEntries.TryGetValue(name, out var meta))
                    total += meta.UncompressedSize;
            }
            return total;
        }

        private static byte[] ReadStreamBounded(Stream stream, string entryName, long maxBytes)
        {
            using var ms = new MemoryStream();
            byte[] buffer = ArrayPool<byte>.Shared.Rent(StreamBufferBytes);
            try
            {
                long total = 0;
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    total += read;
                    if (total > maxBytes)
                        throw new InvalidDataException($"ERR_PACKAGE_SIZE_EXCEEDED: entry '{entryName}' exceeds {maxBytes} bytes.");
                    ms.Write(buffer, 0, read);
                }
                return ms.ToArray();
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(disposed, this);

        private static void ValidateWritableEntryName(string? entryName)
        {
            if (GetEntryNameError(entryName, allowDirectoryTrailingSlash: false, out string code) is { } message)
                throw new ArgumentException($"{code}: {message}", nameof(entryName));
        }

        private static string? GetEntryNameError(string? name, bool allowDirectoryTrailingSlash, out string errorCode)
        {
            errorCode = "ERR_PACKAGE_ENTRY_NAME_INVALID";
            if (string.IsNullOrEmpty(name))
                return "entry name cannot be empty.";
            if (name.IndexOf('\0') >= 0)
                return $"entry name '{name}' contains a null byte.";
            if (name[0] == '/')
                return $"entry name '{name}' cannot start with '/'.";
            if (name.IndexOf('\\') >= 0)
                return $"entry name '{name}' cannot contain '\\'.";

            if (StrictUtf8.GetByteCount(name) > MaxEntryNameBytes)
            {
                errorCode = "ERR_PACKAGE_ENTRY_NAME_TOO_LONG";
                return $"entry name '{name}' exceeds {MaxEntryNameBytes} UTF-8 bytes.";
            }

            ReadOnlySpan<char> span = name.AsSpan();
            if (span[^1] == '/')
            {
                if (!allowDirectoryTrailingSlash)
                    return $"entry name '{name}' cannot end with '/'.";
                span = span[..^1];
                if (span.IsEmpty)
                    return "entry name cannot be '/'.";
            }

            return HasInvalidPathSegment(span)
                ? $"entry name '{name}' contains an invalid path segment."
                : null;
        }
        private static bool HasInvalidPathSegment(ReadOnlySpan<char> span)
        {
            while (!span.IsEmpty)
            {
                int slash = span.IndexOf('/');
                ReadOnlySpan<char> segment = slash >= 0 ? span[..slash] : span;
                if (segment.IsEmpty || segment.SequenceEqual(".."))
                    return true;
                if (slash < 0)
                    break;
                span = span[(slash + 1)..];
            }
            return false;
        }

        private static CentralDirectoryInfo LocateCentralDirectory(Stream stream, long baseOffset)
        {
            long streamLength = stream.Length;
            if (streamLength - baseOffset < 22)
                throw new InvalidDataException("ERR_PACKAGE_INVALID: stream is too short to be a zip archive.");

            long minOffset = Math.Max(baseOffset, streamLength - 22 - 65535);
            int tailLength = (int)(streamLength - minOffset);
            byte[] tail = ArrayPool<byte>.Shared.Rent(tailLength);
            try
            {
                stream.Position = minOffset;
                stream.ReadExactly(tail.AsSpan(0, tailLength));
                ReadOnlySpan<byte> span = tail.AsSpan(0, tailLength);

                int foundIndex = -1;
                for (int i = tailLength - 22; i >= 0; i--)
                {
                    if (BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(i, 4)) != SignatureEndOfCentralDirectory)
                        continue;
                    ushort commentLen = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(i + 20, 2));
                    if (i + 22 + commentLen == tailLength)
                    {
                        foundIndex = i;
                        break;
                    }
                }

                if (foundIndex < 0)
                    throw new InvalidDataException("ERR_PACKAGE_INVALID: end-of-central-directory record not found.");

                long eocdOffset = minOffset + foundIndex;
                ReadOnlySpan<byte> eocd = span.Slice(foundIndex, 22);
                ushort diskNumber = BinaryPrimitives.ReadUInt16LittleEndian(eocd.Slice(4, 2));
                ushort cdDisk = BinaryPrimitives.ReadUInt16LittleEndian(eocd.Slice(6, 2));
                ushort entriesOnDisk16 = BinaryPrimitives.ReadUInt16LittleEndian(eocd.Slice(8, 2));
                ushort totalEntries16 = BinaryPrimitives.ReadUInt16LittleEndian(eocd.Slice(10, 2));
                uint cdSize32 = BinaryPrimitives.ReadUInt32LittleEndian(eocd.Slice(12, 4));
                uint cdOffset32 = BinaryPrimitives.ReadUInt32LittleEndian(eocd.Slice(16, 4));

                return ResolveCentralDirectoryInfo(
                    stream, baseOffset, eocdOffset, diskNumber, cdDisk, entriesOnDisk16, totalEntries16, cdSize32, cdOffset32);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(tail);
            }
        }
        private static CentralDirectoryInfo ResolveCentralDirectoryInfo(
            Stream stream,
            long baseOffset,
            long eocdOffset,
            ushort diskNumber,
            ushort cdDisk,
            ushort entriesOnDisk16,
            ushort totalEntries16,
            uint cdSize32,
            uint cdOffset32)
        {
            ulong totalEntries = totalEntries16;
            ulong cdSize = cdSize32;
            ulong cdOffset = cdOffset32;
            bool hasZip64 = false;

            if (eocdOffset - baseOffset >= 20)
            {
                Span<byte> loc = stackalloc byte[20];
                stream.Position = eocdOffset - 20;
                stream.ReadExactly(loc);
                if (BinaryPrimitives.ReadUInt32LittleEndian(loc[..4]) == SignatureZip64Locator)
                {
                    hasZip64 = true;
                    ulong relZip64Offset = BinaryPrimitives.ReadUInt64LittleEndian(loc.Slice(8, 8));
                    uint totalDisks = BinaryPrimitives.ReadUInt32LittleEndian(loc.Slice(16, 4));
                    if (totalDisks > 1 || relZip64Offset > (ulong)(eocdOffset - baseOffset - 20) || relZip64Offset + 56 > (ulong)(eocdOffset - baseOffset))
                        throw new InvalidDataException("ERR_PACKAGE_INVALID: invalid ZIP64 locator.");

                    Span<byte> z64 = stackalloc byte[56];
                    stream.Position = baseOffset + (long)relZip64Offset;
                    stream.ReadExactly(z64);
                    if (BinaryPrimitives.ReadUInt32LittleEndian(z64[..4]) != SignatureZip64EndOfCentralDirectory)
                        throw new InvalidDataException("ERR_PACKAGE_INVALID: invalid ZIP64 end-of-central-directory record.");

                    uint zDisk = BinaryPrimitives.ReadUInt32LittleEndian(z64.Slice(16, 4));
                    uint zCdDisk = BinaryPrimitives.ReadUInt32LittleEndian(z64.Slice(20, 4));
                    ulong zEntriesOnDisk = BinaryPrimitives.ReadUInt64LittleEndian(z64.Slice(24, 8));
                    totalEntries = BinaryPrimitives.ReadUInt64LittleEndian(z64.Slice(32, 8));
                    cdSize = BinaryPrimitives.ReadUInt64LittleEndian(z64.Slice(40, 8));
                    cdOffset = BinaryPrimitives.ReadUInt64LittleEndian(z64.Slice(48, 8));
                    if (zDisk != 0 || zCdDisk != 0 || zEntriesOnDisk != totalEntries)
                        throw new InvalidDataException("ERR_PACKAGE_INVALID: multi-disk ZIP64 archives are not supported.");
                }
            }

            if (!hasZip64)
            {
                if (diskNumber != 0 || cdDisk != 0 || entriesOnDisk16 != totalEntries16)
                    throw new InvalidDataException("ERR_PACKAGE_INVALID: multi-disk zip archives are not supported.");
                if (totalEntries16 == 0xFFFF || cdSize32 == 0xFFFFFFFF || cdOffset32 == 0xFFFFFFFF)
                    throw new InvalidDataException("ERR_PACKAGE_INVALID: missing ZIP64 locator.");
            }

            ulong available = (ulong)(eocdOffset - baseOffset);
            if (cdSize > available || cdOffset > available - cdSize)
                throw new InvalidDataException("ERR_PACKAGE_INVALID: central directory extends past archive bounds.");

            return new CentralDirectoryInfo(baseOffset + (long)cdOffset, totalEntries, cdSize);
        }
        private static Dictionary<string, SourceEntryMeta> ValidateZipHeaders(Stream stream, long maxUnpackedBytes)
        {
            var cd = LocateCentralDirectory(stream, 0);
            var metas = new Dictionary<string, SourceEntryMeta>(StringComparer.Ordinal);
            long cdEnd = cd.Offset + (long)cd.Size;
            long cursor = cd.Offset;
            ulong declaredTotal = 0;

            Span<byte> header = stackalloc byte[46];
            Span<byte> localHeader = stackalloc byte[30];
            Span<byte> nameBuffer = stackalloc byte[MaxEntryNameBytes];

            for (ulong i = 0; i < cd.EntryCount; i++)
            {
                if (cursor + 46 > cdEnd)
                    throw new InvalidDataException("ERR_PACKAGE_INVALID: truncated central directory entry.");

                stream.Position = cursor;
                stream.ReadExactly(header);
                if (BinaryPrimitives.ReadUInt32LittleEndian(header[..4]) != SignatureCentralDirectory)
                    throw new InvalidDataException("ERR_PACKAGE_INVALID: invalid central directory signature.");

                ushort gpbf = BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(8, 2));
                ushort method = BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(10, 2));
                uint compSize32 = BinaryPrimitives.ReadUInt32LittleEndian(header.Slice(20, 4));
                uint uncompSize32 = BinaryPrimitives.ReadUInt32LittleEndian(header.Slice(24, 4));
                ushort nameLen = BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(28, 2));
                ushort extraLen = BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(30, 2));
                ushort commentLen = BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(32, 2));
                uint localOffset32 = BinaryPrimitives.ReadUInt32LittleEndian(header.Slice(42, 4));

                if ((gpbf & EncryptedFlagsMask) != 0 || method == CompressionAes)
                    throw new InvalidDataException("ERR_PACKAGE_ENTRY_ENCRYPTED: encrypted archive entries are not supported.");
                if ((gpbf & Utf8Flag) == 0)
                    throw new InvalidDataException("ERR_PACKAGE_ENTRY_UTF8_FLAG_MISSING: archive entry lacks UTF-8 language encoding flag.");
                if (method != CompressionStore && method != CompressionDeflate)
                    throw new InvalidDataException($"ERR_PACKAGE_COMPRESSION_UNSUPPORTED: compression method {method} is not Store or Deflate.");
                if (nameLen == 0)
                    throw new InvalidDataException("ERR_PACKAGE_ENTRY_NAME_INVALID: entry name cannot be empty.");
                if (nameLen > MaxEntryNameBytes)
                    throw new InvalidDataException($"ERR_PACKAGE_ENTRY_NAME_TOO_LONG: entry name exceeds {MaxEntryNameBytes} UTF-8 bytes.");

                long nextCursor = cursor + 46L + nameLen + extraLen + commentLen;
                if (nextCursor > cdEnd)
                    throw new InvalidDataException("ERR_PACKAGE_INVALID: central directory entry exceeds central directory bounds.");

                Span<byte> nameBytes = nameBuffer[..nameLen];
                stream.ReadExactly(nameBytes);

                string name;
                try
                {
                    name = StrictUtf8.GetString(nameBytes);
                }
                catch (DecoderFallbackException ex)
                {
                    throw new InvalidDataException($"ERR_PACKAGE_ENTRY_NAME_INVALID: entry name is not valid UTF-8: {ex.Message}", ex);
                }

                if (GetEntryNameError(name, allowDirectoryTrailingSlash: true, out string code) is { } nameError)
                    throw new InvalidDataException($"{code}: {nameError}");
                if (metas.ContainsKey(name))
                    throw new InvalidDataException($"ERR_PACKAGE_ENTRY_DUPLICATE: duplicate archive entry '{name}'.");

                var (uncompSize, compSize, localOffset) = ResolveEntrySizes(stream, extraLen, uncompSize32, compSize32, localOffset32);
                if (uncompSize > (ulong)maxUnpackedBytes || declaredTotal > (ulong)maxUnpackedBytes - uncompSize)
                    throw new InvalidDataException($"ERR_PACKAGE_SIZE_EXCEEDED: archive unpacks to more than {maxUnpackedBytes} bytes.");
                declaredTotal += uncompSize;
                bool isDirectory = name.EndsWith('/');
                if (isDirectory && uncompSize != 0)
                    throw new InvalidDataException($"ERR_PACKAGE_ENTRY_NAME_INVALID: directory entry '{name}' cannot hold data.");

                if (cd.Offset < 30 || localOffset > (ulong)(cd.Offset - 30))
                    throw new InvalidDataException($"ERR_PACKAGE_INVALID: local header offset out of bounds for '{name}'.");

                stream.Position = (long)localOffset;
                stream.ReadExactly(localHeader);
                if (BinaryPrimitives.ReadUInt32LittleEndian(localHeader[..4]) != SignatureLocalFileHeader)
                    throw new InvalidDataException($"ERR_PACKAGE_INVALID: invalid local file header for '{name}'.");

                ushort lfhGpbf = BinaryPrimitives.ReadUInt16LittleEndian(localHeader.Slice(6, 2));
                ushort lfhMethod = BinaryPrimitives.ReadUInt16LittleEndian(localHeader.Slice(8, 2));
                ushort lfhNameLen = BinaryPrimitives.ReadUInt16LittleEndian(localHeader.Slice(26, 2));
                ushort lfhExtraLen = BinaryPrimitives.ReadUInt16LittleEndian(localHeader.Slice(28, 2));
                if ((lfhGpbf & EncryptedFlagsMask) != 0 || lfhMethod == CompressionAes)
                    throw new InvalidDataException($"ERR_PACKAGE_ENTRY_ENCRYPTED: entry '{name}' is encrypted.");
                if ((lfhGpbf & Utf8Flag) == 0)
                    throw new InvalidDataException($"ERR_PACKAGE_ENTRY_UTF8_FLAG_MISSING: entry '{name}' lacks UTF-8 language encoding flag.");
                if (lfhMethod != CompressionStore && lfhMethod != CompressionDeflate)
                    throw new InvalidDataException($"ERR_PACKAGE_COMPRESSION_UNSUPPORTED: compression method {lfhMethod} is not Store or Deflate.");
                if (lfhMethod != method)
                    throw new InvalidDataException($"ERR_PACKAGE_INVALID: mismatched compression method for '{name}'.");

                long dataOffset = (long)localOffset + 30L + lfhNameLen + lfhExtraLen;
                if (compSize > (ulong)cd.Offset || dataOffset > cd.Offset - (long)compSize)
                    throw new InvalidDataException($"ERR_PACKAGE_INVALID: entry '{name}' payload extends past central directory.");

                metas.Add(name, new SourceEntryMeta(method, (long)uncompSize, (long)compSize, dataOffset, isDirectory));
                cursor = nextCursor;
            }

            if (cursor != cdEnd)
                throw new InvalidDataException("ERR_PACKAGE_INVALID: central directory size mismatch.");

            return metas;
        }

        private static (ulong UncompressedSize, ulong CompressedSize, ulong LocalOffset) ResolveEntrySizes(
            Stream stream,
            ushort extraLen,
            uint uncompSize32,
            uint compSize32,
            uint localOffset32)
        {
            ulong uncompSize = uncompSize32;
            ulong compSize = compSize32;
            ulong localOffset = localOffset32;
            bool needUncomp = uncompSize32 == 0xFFFFFFFF;
            bool needComp = compSize32 == 0xFFFFFFFF;
            bool needOffset = localOffset32 == 0xFFFFFFFF;
            if (!needUncomp && !needComp && !needOffset)
                return (uncompSize, compSize, localOffset);

            byte[] rented = ArrayPool<byte>.Shared.Rent(extraLen);
            Span<byte> extra = rented.AsSpan(0, extraLen);
            try
            {
                stream.ReadExactly(extra);
                int pos = 0;
                while (pos + 4 <= extra.Length)
                {
                    ushort id = BinaryPrimitives.ReadUInt16LittleEndian(extra.Slice(pos, 2));
                    ushort size = BinaryPrimitives.ReadUInt16LittleEndian(extra.Slice(pos + 2, 2));
                    pos += 4;
                    if (pos + size > extra.Length)
                        break;

                    if (id == Zip64ExtraFieldId)
                    {
                        int fieldPos = pos;
                        if (needUncomp)
                        {
                            if (fieldPos + 8 > pos + size) throw new InvalidDataException("ERR_PACKAGE_INVALID: truncated ZIP64 size.");
                            uncompSize = BinaryPrimitives.ReadUInt64LittleEndian(extra.Slice(fieldPos, 8));
                            fieldPos += 8;
                        }
                        if (needComp)
                        {
                            if (fieldPos + 8 > pos + size) throw new InvalidDataException("ERR_PACKAGE_INVALID: truncated ZIP64 compressed size.");
                            compSize = BinaryPrimitives.ReadUInt64LittleEndian(extra.Slice(fieldPos, 8));
                            fieldPos += 8;
                        }
                        if (needOffset)
                        {
                            if (fieldPos + 8 > pos + size) throw new InvalidDataException("ERR_PACKAGE_INVALID: truncated ZIP64 offset.");
                            localOffset = BinaryPrimitives.ReadUInt64LittleEndian(extra.Slice(fieldPos, 8));
                        }
                        return (uncompSize, compSize, localOffset);
                    }
                    pos += size;
                }
                throw new InvalidDataException("ERR_PACKAGE_INVALID: missing ZIP64 extra field.");
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
        private static void EnsureUtf8FlagsSet(Stream stream, long baseOffset)
        {
            var cd = LocateCentralDirectory(stream, baseOffset);
            long cursor = cd.Offset;
            Span<byte> cdHeader = stackalloc byte[46];
            Span<byte> lfhGpbfBytes = stackalloc byte[2];
            Span<byte> cdGpbfBytes = stackalloc byte[2];

            for (ulong i = 0; i < cd.EntryCount; i++)
            {
                stream.Position = cursor;
                stream.ReadExactly(cdHeader);

                ushort gpbf = BinaryPrimitives.ReadUInt16LittleEndian(cdHeader.Slice(8, 2));
                uint compSize32 = BinaryPrimitives.ReadUInt32LittleEndian(cdHeader.Slice(20, 4));
                uint uncompSize32 = BinaryPrimitives.ReadUInt32LittleEndian(cdHeader.Slice(24, 4));
                ushort nameLen = BinaryPrimitives.ReadUInt16LittleEndian(cdHeader.Slice(28, 2));
                ushort extraLen = BinaryPrimitives.ReadUInt16LittleEndian(cdHeader.Slice(30, 2));
                ushort commentLen = BinaryPrimitives.ReadUInt16LittleEndian(cdHeader.Slice(32, 2));
                uint localOffset32 = BinaryPrimitives.ReadUInt32LittleEndian(cdHeader.Slice(42, 4));

                if ((gpbf & Utf8Flag) == 0)
                {
                    BinaryPrimitives.WriteUInt16LittleEndian(cdGpbfBytes, (ushort)(gpbf | Utf8Flag));
                    stream.Position = cursor + 8;
                    stream.Write(cdGpbfBytes);
                }

                ulong localOffset = localOffset32;
                if (localOffset32 == 0xFFFFFFFF)
                {
                    stream.Position = cursor + 46 + nameLen;
                    (_, _, localOffset) = ResolveEntrySizes(stream, extraLen, uncompSize32, compSize32, localOffset32);
                }

                long lfhGpbfOffset = baseOffset + (long)localOffset + 6;
                stream.Position = lfhGpbfOffset;
                stream.ReadExactly(lfhGpbfBytes);
                ushort lfhGpbf = BinaryPrimitives.ReadUInt16LittleEndian(lfhGpbfBytes);
                if ((lfhGpbf & Utf8Flag) == 0)
                {
                    BinaryPrimitives.WriteUInt16LittleEndian(lfhGpbfBytes, (ushort)(lfhGpbf | Utf8Flag));
                    stream.Position = lfhGpbfOffset;
                    stream.Write(lfhGpbfBytes);
                }

                cursor += 46L + nameLen + extraLen + commentLen;
            }

            stream.Position = stream.Length;
        }

        private sealed class BoundedSliceStream : Stream
        {
            private readonly Stream inner;
            private long remaining;

            public BoundedSliceStream(Stream inner, long startOffset, long length)
            {
                this.inner = inner;
                remaining = length;
                inner.Position = startOffset;
            }

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            public override int Read(byte[] buffer, int offset, int count)
            {
                if (remaining <= 0 || count <= 0) return 0;
                int toRead = (int)Math.Min(count, remaining);
                int read = inner.Read(buffer, offset, toRead);
                remaining -= read;
                return read;
            }

            public override int Read(Span<byte> buffer)
            {
                if (remaining <= 0 || buffer.IsEmpty) return 0;
                int toRead = (int)Math.Min(buffer.Length, remaining);
                int read = inner.Read(buffer[..toRead]);
                remaining -= read;
                return read;
            }
        }
    }
}
