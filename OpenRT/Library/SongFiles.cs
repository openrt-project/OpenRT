using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Formats.Importers;
using OpenRT.Storage;

namespace OpenRT.Library
{
    /// <summary>
    /// The files of one song, whether they lie in a folder, in an archive or under other names among those of other songs. Only
    /// the song's own files are listed and found, and no file is unpacked before it is read. Use it from one thread at a time,
    /// and dispose it to let go of an archive.
    /// </summary>
    public interface ISongFiles : IDisposable
    {
        /// <summary>The file name of the song's folder or of its archive; empty for a song that has neither.</summary>
        string Name { get; }

        /// <summary>Whether the files are packed in an archive, which formats read as one unit.</summary>
        bool IsPacked { get; }

        /// <summary>
        /// The names of the files, with '/' between folders: of an archive every file, in its order; else the files that lie in
        /// no folder inside the song, by name or in the order of the list.
        /// </summary>
        IReadOnlyList<string> Names { get; }

        /// <summary>
        /// The file called <paramref name="name"/>, in a folder below where the name says so, or null when there is none.
        /// A file spelled exactly like the name wins; else the first one, in a fixed order, that differs only in case; else
        /// the first that differs in Unicode form. A name can never lead outside the song.
        /// </summary>
        SongFile? Find(string? name);
    }

    /// <summary>
    /// One file of a song. Every way of reading it takes the most bytes the caller accepts and refuses a larger file.
    /// </summary>
    /// <remarks>
    /// Reading throws <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> when the file cannot be read,
    /// and <see cref="InvalidDataException"/> when it is over the limit or its archive is damaged.
    /// </remarks>
    public abstract class SongFile
    {
        private const long MaxStatedAllocationBytes = 64 * 1024 * 1024;

        private protected SongFile(string name) => Name = name;

        /// <summary>The name inside the song, with '/' between folders.</summary>
        public string Name { get; }

        /// <summary>
        /// The bytes the file holds; for an entry of an archive, the bytes the archive states, past which nothing is
        /// unpacked.
        /// </summary>
        public abstract long Length { get; }

        /// <summary>A stream that reads the file once from its start.</summary>
        public abstract Stream OpenRead(long limit);

        /// <summary>
        /// A stream that can seek, with a handle of its own, which stays usable after the song's files are disposed. The
        /// caller disposes it.
        /// </summary>
        public abstract Stream OpenSeekable(long limit);

        /// <summary>The whole file.</summary>
        public byte[] ReadAll(long limit)
        {
            using var stream = OpenRead(limit);
            if (stream.Length > Array.MaxLength) throw TooLarge(stream.Length, Array.MaxLength);

            // An archive can state any size, so beyond this memory follows what is really unpacked.
            if (stream.Length > MaxStatedAllocationBytes)
            {
                using var grown = new MemoryStream();
                stream.CopyTo(grown);
                return grown.Length == stream.Length
                    ? grown.ToArray()
                    : throw new EndOfStreamException($"ERR_SONG_FILE_DAMAGED: {Name} ended before the {stream.Length} bytes it held.");
            }

            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            return bytes;
        }

        private protected InvalidDataException TooLarge(long length, long limit) =>
            new($"ERR_SONG_FILE_TOO_LARGE: {Name} holds {length} bytes, over the limit of {limit}.");
    }

    /// <summary>Opens the files of a song, and looks names up in them the ways chart formats do.</summary>
    public static class SongFiles
    {
        // Another program, such as the game the songs came from, may change or delete a file OpenRT holds open.
        private const FileShare Sharing = FileShare.ReadWrite | FileShare.Delete;

        [ThreadStatic] private static long filesOpened;

        /// <summary>How many times this thread has opened a file, or an archive, through <see cref="OpenShared"/>.</summary>
        internal static long FilesOpenedOnThisThread => filesOpened;

        private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        /// <summary>Opens a file for reading so that other programs can still write and delete it.</summary>
        public static FileStream OpenShared(string path)
        {
            filesOpened++;
            return new FileStream(path, FileMode.Open, FileAccess.Read, Sharing);
        }

        /// <summary>
        /// The files of a song of the library, wherever it lies, or null when <paramref name="set"/> lies nowhere. It throws what
        /// <see cref="OpenArchive"/> throws.
        /// </summary>
        public static ISongFiles? OpenSong(BeatmapSet set)
        {
            ArgumentNullException.ThrowIfNull(set);
            if (set.StoredFiles is { } stored) return stored.Open();
            if (set.ArchivePath is { } archive) return OpenArchive(archive);
            return string.IsNullOrEmpty(set.FolderPath) ? null : OpenFolder(set.FolderPath);
        }

        /// <summary>
        /// The files of a song that lie under other names: <paramref name="files"/> gives the path of each name in the song. Of
        /// two files with one name the first counts. Nothing on the disk is asked before a file is read.
        /// </summary>
        internal static ISongFiles OpenListed(IEnumerable<(string Name, string Path)> files) => new ListedFiles(files);

        /// <summary>The files of the song folder <paramref name="path"/>. Nothing is listed until it is asked for.</summary>
        /// <param name="listFolder">Lists the entries of one folder; null reads the disk.</param>
        public static ISongFiles OpenFolder(string path, Func<string, IEnumerable<FileSystemInfo>>? listFolder = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            return new FolderFiles(Path.GetFullPath(path), listFolder);
        }

        /// <summary>
        /// The files of a song packed in the archive <paramref name="path"/>: the whole archive, or the folder
        /// <paramref name="folder"/> inside it. An <c>.ortm</c> package follows the rules of packages, and an <c>.osz</c>
        /// archive is refused for an unsafe or doubled entry name, an encrypted entry, or more than
        /// <paramref name="maxUnpackedBytes"/> of stated content. Only the archive's list of entries is read here.
        /// </summary>
        /// <exception cref="InvalidDataException">The archive is damaged or breaks a rule of its kind.</exception>
        /// <exception cref="IOException">The archive cannot be read.</exception>
        /// <exception cref="UnauthorizedAccessException">The archive may not be read.</exception>
        public static ISongFiles OpenArchive(string path, string folder = "", long maxUnpackedBytes = PackageArchive.MaxUnpackedBytes)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            string extension = Path.GetExtension(path);
            return Open(path, folder,
                package: extension.Equals(OrtmPackage.Extension, StringComparison.OrdinalIgnoreCase),
                beatmap: extension.Equals(ManiaChartImporter.ArchiveExtension, StringComparison.OrdinalIgnoreCase),
                maxUnpackedBytes);
        }

        /// <summary><see cref="OpenArchive"/> with the rules of an OpenRT package, whatever the file is called.</summary>
        public static ISongFiles OpenPackage(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            return Open(path, folder: "", package: true, beatmap: false, PackageArchive.MaxUnpackedBytes);
        }

        /// <summary>
        /// For a song in an archive, the first file with the file name of <paramref name="name"/> in any of its folders, one
        /// spelled exactly before one that differs in case: charts and archives do not always agree on folders. Null for a
        /// song folder.
        /// </summary>
        public static SongFile? FindByFileName(this ISongFiles files, string? name)
        {
            ArgumentNullException.ThrowIfNull(files);
            if (!files.IsPacked || string.IsNullOrEmpty(name)) return null;

            string wanted = FileNameOf(name);
            if (wanted.Length == 0) return null;
            string? found = files.Names.FirstOrDefault(n => FileNameOf(n).Equals(wanted, StringComparison.Ordinal))
                ?? files.Names.FirstOrDefault(n => FileNameOf(n).Equals(wanted, StringComparison.OrdinalIgnoreCase));
            return found == null ? null : files.Find(found);
        }

        /// <summary>
        /// The audio file a chart names from <paramref name="folder"/>: the written name, then the same name as
        /// <c>.ogg</c>, <c>.mp3</c>, <c>.wav</c> or <c>.flac</c>. Null for an unsafe name.
        /// </summary>
        public static SongFile? FindAudio(this ISongFiles files, string? name, string folder = "")
        {
            ArgumentNullException.ThrowIfNull(files);
            foreach (string candidate in ChartFolderIndex.AudioNames(name))
            {
                if (files.Find(folder + candidate) is { } found) return found;
            }
            return null;
        }

        /// <summary>The first name of <see cref="ISongFiles.Names"/>, by name, with one of <paramref name="extensions"/>.</summary>
        public static string? FirstWithExtensions(this ISongFiles files, IReadOnlyList<string> extensions)
        {
            ArgumentNullException.ThrowIfNull(files);
            return files.Names
                .Where(name => extensions.Any(extension => name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(name => name, StringComparer.Ordinal)
                .FirstOrDefault();
        }

        /// <summary>
        /// Writes <paramref name="file"/> to <paramref name="destination"/> through a temporary file beside it, so that
        /// nobody reads half a file.
        /// </summary>
        internal static void Extract(SongFile file, string destination, long limit, bool flushToDisk = false)
        {
            string temporary = destination + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
            try
            {
                using (var source = file.OpenRead(limit))
                using (var target = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    source.CopyTo(target);
                    target.Flush(flushToDisk);
                }
                FileReplacement.Move(temporary, destination, overwrite: true);
            }
            finally
            {
                try
                {
                    if (File.Exists(temporary)) File.Delete(temporary);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    Console.WriteLine($"[WARN] ERR_SONG_FILE_CLEANUP_FAILED: {temporary}: {ex.Message}");
                }
            }
        }

        private static string FileNameOf(string name) => name[(name.LastIndexOfAny(['/', '\\']) + 1)..];

        private static ISongFiles Open(string path, string folder, bool package, bool beatmap, long maxUnpackedBytes)
        {
            if (maxUnpackedBytes <= 0 || maxUnpackedBytes > PackageArchive.MaxUnpackedBytes)
                throw new ArgumentOutOfRangeException(nameof(maxUnpackedBytes), maxUnpackedBytes, $"ERR_PACKAGE_SIZE_EXCEEDED: limit must be 1 to {PackageArchive.MaxUnpackedBytes} bytes.");

            string prefix = "";
            if (folder.Length > 0)
            {
                // The folder is taken as the archive spells it: the check only refuses, because it would also trim the name.
                string inside = folder.TrimEnd('/');
                if (ChartImportUtilities.SanitizeRelativeEntryName(inside) == null)
                    throw new ArgumentException($"ERR_SONG_FILE_FOLDER_INVALID: '{folder}' is not a folder inside an archive.", nameof(folder));
                prefix = inside + "/";
            }

            var stream = OpenShared(path);
            ZipArchive? zip = null;
            try
            {
                int declared = -1;
                if (package)
                {
                    declared = PackageArchive.ValidateHeaders(stream, maxUnpackedBytes);
                    stream.Position = 0;
                }

                zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false, package ? StrictUtf8 : null);
                if (declared >= 0 && zip.Entries.Count != declared)
                    throw new InvalidDataException("ERR_PACKAGE_INVALID: central directory entry count mismatch.");
                if (beatmap) CheckBeatmapArchive(zip, maxUnpackedBytes);

                string name = prefix.Length == 0 ? Path.GetFileName(path) : FileNameOf(prefix.TrimEnd('/'));
                return new ArchiveFiles(zip, name, prefix);
            }
            catch
            {
                zip?.Dispose();
                stream.Dispose();
                throw;
            }
        }

        // The rules of an .osz archive, all of them about what the archive states: the content of an entry is checked when
        // it is read.
        private static void CheckBeatmapArchive(ZipArchive zip, long maxUnpackedBytes)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            long declaredTotal = 0;
            foreach (var entry in zip.Entries)
            {
                string name = entry.FullName;
                CheckBeatmapEntryName(name);
                if (!seen.Add(name))
                    throw new InvalidDataException($"ERR_IMPORT_DUPLICATE_ENTRY: duplicate archive entry '{name}'.");
                if (entry.IsEncrypted)
                    throw new InvalidDataException($"ERR_IMPORT_ARCHIVE_INVALID: archive entry '{name}' is encrypted.");
                if (entry.Length < 0 || entry.Length > maxUnpackedBytes || declaredTotal > maxUnpackedBytes - entry.Length)
                    throw new InvalidDataException($"ERR_IMPORT_SIZE_EXCEEDED: archive unpacks to more than {maxUnpackedBytes} bytes.");
                if (name.EndsWith('/') && entry.Length > 0)
                    throw new InvalidDataException($"ERR_IMPORT_ARCHIVE_INVALID: directory entry '{name}' cannot contain data.");
                declaredTotal += entry.Length;
            }
        }

        private static void CheckBeatmapEntryName(string name)
        {
            if (string.IsNullOrEmpty(name))
                throw new InvalidDataException("ERR_IMPORT_PATH_TRAVERSAL: archive entry name cannot be empty.");
            if (name.IndexOf('\0') >= 0)
                throw new InvalidDataException($"ERR_IMPORT_PATH_TRAVERSAL: archive entry '{name}' contains a null byte.");
            if (name[0] == '/' || name[0] == '\\')
                throw new InvalidDataException($"ERR_IMPORT_PATH_TRAVERSAL: archive entry '{name}' uses an absolute path.");
            if (name.IndexOf('\\') >= 0)
                throw new InvalidDataException($"ERR_IMPORT_PATH_TRAVERSAL: archive entry '{name}' contains a backslash.");
            if (name.Length >= 2 && char.IsLetter(name[0]) && name[1] == ':')
                throw new InvalidDataException($"ERR_IMPORT_PATH_TRAVERSAL: archive entry '{name}' uses a drive-qualified path.");
            if (Encoding.UTF8.GetByteCount(name) > PackageArchive.MaxEntryNameBytes)
                throw new InvalidDataException($"ERR_IMPORT_ARCHIVE_INVALID: archive entry '{name}' exceeds {PackageArchive.MaxEntryNameBytes} UTF-8 bytes.");

            string trimmed = name.EndsWith('/') ? name[..^1] : name;
            if (trimmed.Length == 0)
                throw new InvalidDataException("ERR_IMPORT_PATH_TRAVERSAL: archive entry cannot be root '/'.");
            if (trimmed.Split('/').Any(segment => segment.Length == 0 || segment == "." || segment == ".."))
                throw new InvalidDataException($"ERR_IMPORT_PATH_TRAVERSAL: archive entry '{name}' contains an invalid path segment.");
        }

        private sealed class FolderFiles : ISongFiles
        {
            private readonly string root;
            private readonly ChartFolderIndex index;
            private List<string>? names;
            private HashSet<string>? listed;
            private bool disposed;

            public FolderFiles(string root, Func<string, IEnumerable<FileSystemInfo>>? listFolder)
            {
                this.root = root;
                index = new ChartFolderIndex(root, listFolder);
            }

            public string Name => Path.GetFileName(root);

            public bool IsPacked => false;

            public IReadOnlyList<string> Names
            {
                get
                {
                    ObjectDisposedException.ThrowIf(disposed, this);
                    return names ??= index.Files().Select(file => Path.GetFileName(file)).ToList();
                }
            }

            public SongFile? Find(string? name)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (string.IsNullOrEmpty(name)) return null;

                // A name the folder lists is taken as it stands, even one no chart could write, such as with a leading space.
                if ((listed ??= new HashSet<string>(Names, StringComparer.Ordinal)).Contains(name))
                    return new DiskFile(name, Path.Combine(root, name));
                return index.Resolve(name) is { } path
                    ? new DiskFile(Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/'), path)
                    : null;
            }

            public void Dispose() => disposed = true;
        }

        private sealed class ListedFiles : ISongFiles
        {
            private readonly Dictionary<string, string> paths = new(StringComparer.Ordinal);
            private readonly ChartFolderIndex.EntryNames lookup;
            private bool disposed;

            public ListedFiles(IEnumerable<(string Name, string Path)> files)
            {
                var listed = new List<string>();
                foreach (var (name, path) in files)
                {
                    if (paths.TryAdd(name, path)) listed.Add(name);
                }
                Names = listed.Where(name => !name.Contains('/')).ToList();
                lookup = new ChartFolderIndex.EntryNames(new List<string>(listed));
            }

            public string Name => "";

            public bool IsPacked => false;

            public IReadOnlyList<string> Names { get; }

            public SongFile? Find(string? name)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (string.IsNullOrEmpty(name)) return null;

                string? found = paths.ContainsKey(name) ? name
                    : ChartImportUtilities.SanitizeRelativeEntryName(name) is { } safe ? lookup.Find(safe)
                    : null;
                return found == null ? null : new DiskFile(found, paths[found]);
            }

            public void Dispose() => disposed = true;
        }

        private sealed class ArchiveFiles : ISongFiles
        {
            private readonly ZipArchive zip;
            private readonly Dictionary<string, ZipArchiveEntry> entries = new(StringComparer.Ordinal);
            private readonly ChartFolderIndex.EntryNames lookup;
            private bool disposed;

            public ArchiveFiles(ZipArchive zip, string name, string prefix)
            {
                this.zip = zip;
                Name = name;

                var listed = new List<string>(zip.Entries.Count);
                foreach (var entry in zip.Entries)
                {
                    // A folder's own entry has no file name.
                    if (entry.Name.Length == 0 || !entry.FullName.StartsWith(prefix, StringComparison.Ordinal)) continue;
                    string relative = entry.FullName[prefix.Length..];
                    if (relative.Length > 0 && entries.TryAdd(relative, entry)) listed.Add(relative);
                }
                Names = listed;
                lookup = new ChartFolderIndex.EntryNames(new List<string>(listed));
            }

            public string Name { get; }

            public bool IsPacked => true;

            public IReadOnlyList<string> Names { get; }

            public SongFile? Find(string? name)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (string.IsNullOrEmpty(name)) return null;

                string? found = entries.ContainsKey(name) ? name
                    : ChartImportUtilities.SanitizeRelativeEntryName(name) is { } safe ? lookup.Find(safe)
                    : null;
                return found == null ? null : new EntryFile(found, entries[found]);
            }

            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                zip.Dispose();
            }
        }

        private sealed class DiskFile : SongFile
        {
            private readonly string path;

            public DiskFile(string name, string path) : base(name) => this.path = path;

            // Asked of an open handle, which for a link is the file it points to.
            public override long Length
            {
                get
                {
                    using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, Sharing);
                    return RandomAccess.GetLength(handle);
                }
            }

            public override Stream OpenRead(long limit)
            {
                var stream = (FileStream)OpenSeekable(limit);
                return new CountedStream(stream, stream.Length, entryName: null);
            }

            public override Stream OpenSeekable(long limit)
            {
                var stream = OpenShared(path);
                if (stream.Length <= limit) return stream;

                long length = stream.Length;
                stream.Dispose();
                throw TooLarge(length, limit);
            }
        }

        private sealed class EntryFile : SongFile
        {
            private readonly ZipArchiveEntry entry;

            public EntryFile(string name, ZipArchiveEntry entry) : base(name) => this.entry = entry;

            public override long Length => entry.Length;

            public override Stream OpenRead(long limit)
            {
                if (entry.Length < 0 || entry.Length > limit) throw TooLarge(entry.Length, limit);
                return new CountedStream(entry.Open(), entry.Length, Name);
            }

            // A packed entry cannot seek, so it is unpacked into a file that goes away when the stream is closed.
            public override Stream OpenSeekable(long limit)
            {
                using var source = OpenRead(limit);
                string temporary = Path.Combine(Path.GetTempPath(), $"openrt-song-{Guid.NewGuid():N}.tmp");
                var copy = new FileStream(
                    temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Delete, bufferSize: 65536, FileOptions.DeleteOnClose);
                try
                {
                    // Only Windows removes the file itself when the game is killed; elsewhere an open file needs no name.
                    if (!OperatingSystem.IsWindows()) File.Delete(temporary);
                    source.CopyTo(copy);
                    copy.Position = 0;
                    return copy;
                }
                catch
                {
                    copy.Dispose();
                    throw;
                }
            }
        }

        /// <summary>
        /// Reads no more than the length the file had, or its archive states. An entry that ends before that length is
        /// damaged, so it is refused rather than handed on cut short.
        /// </summary>
        private sealed class CountedStream : Stream
        {
            private readonly Stream source;
            private readonly long length;
            private readonly string? entryName;
            private long position;

            public CountedStream(Stream source, long length, string? entryName)
            {
                this.source = source;
                this.length = length;
                this.entryName = entryName;
            }

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => length;
            public override long Position { get => position; set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

            public override int Read(Span<byte> buffer)
            {
                if (buffer.IsEmpty || position >= length) return 0;

                int read = source.Read(buffer[..(int)Math.Min(buffer.Length, length - position)]);
                if (read == 0 && entryName != null)
                    throw new InvalidDataException($"ERR_SONG_FILE_DAMAGED: {entryName} does not unpack to the {length} bytes its archive states.");
                position += read;
                return read;
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) source.Dispose();
                base.Dispose(disposing);
            }
        }
    }
}
