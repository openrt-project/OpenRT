using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using OpenRT.Beatmaps;
using OpenRT.Formats;

namespace OpenRT.Library
{
    /// <summary>
    /// What a listed song is like now. An archive is told apart from an earlier one by its length and write time, a song
    /// folder by its 64-bit stamp. <paramref name="Written"/> decides which of two copies of a song is shown,
    /// <paramref name="IsFolder"/> tells a song folder from an archive file, and <paramref name="Format"/> names its
    /// <c>chart_readers</c> format.
    /// </summary>
    internal readonly record struct FoundSong(long Length, long WriteTicks, long Stamp, DateTime Written, bool IsFolder, string? Format = null);

    /// <summary>
    /// Fast Pass 1 check of one listed song without walking its inner files. For an archive this is complete
    /// (<paramref name="NeedsDeepCheck"/> is false); for a folder it carries the directory's own write time and leaves
    /// per-file stamp verification to Pass 2.
    /// </summary>
    internal readonly record struct FastSong(long Length, long WriteTicks, string? Format, bool NeedsDeepCheck, bool IsFolder);

    /// <summary>
    /// One place songs come from. It only lists its songs and reads one of them; the library remembers them and decides
    /// which to read.
    /// </summary>
    internal abstract class SongSource
    {
        protected SongSource(string root) => Root = root;

        /// <summary>The directory the songs lie under.</summary>
        public string Root { get; }

        /// <summary>Whether songs are missing when the directory is not there, as for one the player named.</summary>
        public bool MustBeThere { get; init; }

        /// <summary>Whether the player added the directory, so that song settings show how far it is read.</summary>
        public virtual bool IsAddedFolder => false;

        /// <summary>Whether <see cref="LookFast"/> implements a fast Pass 1 metadata check separate from <see cref="Look"/>.</summary>
        public virtual bool SupportsFastCheck => false;

        /// <summary><see cref="BeatmapSet.SourceKind"/> of every song from here, or null when the song itself says it.</summary>
        public virtual int? SourceKind => null;

        /// <summary>Whether a source that <see cref="MustBeThere"/> is there now.</summary>
        /// <param name="folderIsThere">Whether a folder is there with its songs.</param>
        public virtual bool IsThere(Func<string, bool> folderIsThere) => folderIsThere(Root);

        /// <summary>What to call a song while the library is read; empty when there is no name for it.</summary>
        /// <param name="read">The song, or null when it could not be read.</param>
        public virtual string NameOf(string path, BeatmapSet? read) => Path.GetFileName(path);

        /// <summary>
        /// Checks only whether <see cref="Root"/> is currently accessible (without enumerating songs). Returns false for
        /// missing or unmounted roots so their remembered entries are omitted from the initial cached list.
        /// </summary>
        public virtual bool ProbeRoot(IReadOnlyDictionary<string, ChartIndexEntry> known) =>
            Directory.Exists(Root) && (!MustBeThere || !SongLibrary.HasLostEverything(Root, known));

        /// <summary>
        /// The full paths of the songs, as they are found; none when the directory is not there.
        /// <paramref name="skipped"/> is told of each folder below it that is left out.
        /// </summary>
        /// <exception cref="IOException">The directory cannot be listed.</exception>
        /// <exception cref="UnauthorizedAccessException">The directory may not be listed.</exception>
        public abstract IEnumerable<string> List(Action<string, FolderSkip>? skipped = null);

        /// <summary>
        /// The same, for a source that searches many folders on the way to a song: <paramref name="goOn"/> is asked before
        /// each of them, may hold the search, and ends it with false.
        /// </summary>
        public virtual IEnumerable<string> List(Action<string, FolderSkip>? skipped, Func<bool> goOn) => List(skipped);

        /// <summary>
        /// Lists songs while allowing <paramref name="isKnownSongFolder"/> to recognize already-indexed leaf song folders
        /// whose directory write time has not changed without scanning their files in Pass 1.
        /// </summary>
        public virtual IEnumerable<string> List(
            Action<string, FolderSkip>? skipped,
            Func<bool> goOn,
            Func<string, bool>? isKnownSongFolder) => List(skipped, goOn);

        /// <summary>
        /// Fast Pass 1 metadata check of <paramref name="path"/> (single stat), or null when the song is gone (when
        /// <see cref="SupportsFastCheck"/> is true) or when the source has no separate fast path.
        /// </summary>
        public virtual FastSong? LookFast(string path) => null;

        /// <summary>The song at <paramref name="path"/> without reading it, or null when it is gone.</summary>
        /// <exception cref="InvalidDataException">One of its files has a date that no calendar has.</exception>
        public abstract FoundSong? Look(string path);

        /// <summary>The song with summaries of its charts, or null when it holds none that can be read.</summary>
        public abstract BeatmapSet? Read(string path);

        /// <summary>The files <see cref="Read"/> takes the song's charts from.</summary>
        public abstract IEnumerable<string> ChartFiles(string path);

        /// <summary>
        /// A deterministic 64-bit fingerprint of the names, sizes and write times of everything directly in
        /// <paramref name="folder"/>, where a link counts as what it points to, and the newest write time of the folder
        /// and its files. When <paramref name="registry"/> is provided, also determines the highest-priority reader format.
        /// </summary>
        protected static (long Stamp, DateTime Written, string? Format) Examine(
            string folder,
            string salt,
            ChartImporterRegistry? registry = null)
        {
            var directory = new DirectoryInfo(folder);
            DateTime written = WrittenAt(directory);
            var described = new StringBuilder(salt).Append('\n');
            IReadOnlyList<IChartImporter>? importers = registry?.Importers;
            int bestImporter = importers?.Count ?? 0;

            foreach (var entry in directory.EnumerateFileSystemInfos().OrderBy(e => e.Name, StringComparer.Ordinal))
            {
                // Windows lists a folder with the time its parent last noted, which lags behind a file added inside it.
                if (entry is DirectoryInfo) entry.Refresh();
                if (entry is FileInfo)
                {
                    if (WrittenAt(entry) is var changed && changed > written) written = changed;
                    if (importers != null && bestImporter > 0)
                    {
                        for (int i = 0; i < bestImporter; i++)
                        {
                            if (importers[i].Reads(entry.Name))
                            {
                                bestImporter = i;
                                break;
                            }
                        }
                    }
                }

                FileSystemInfo target = TargetOf(entry);
                described.Append(entry.Name).Append('\0');
                if (target is FileInfo file && file.Exists)
                    described.Append(file.Length.ToString(CultureInfo.InvariantCulture)).Append('\0');
                described.Append(WrittenAt(target).Ticks.ToString(CultureInfo.InvariantCulture)).Append('\n');
            }

            Span<byte> hash = stackalloc byte[32];
            SHA256.HashData(Encoding.UTF8.GetBytes(described.ToString()), hash);
            long stamp = BinaryPrimitives.ReadInt64LittleEndian(hash);
            string? format = importers != null && bestImporter < importers.Count
                ? ChartReading.FormatForImporterId(importers[bestImporter].FormatId)
                : null;
            return (stamp, written, format);
        }

        /// <summary>
        /// When a file or folder was last written. A damaged disk or archive can leave one with a date past the year 9999, for
        /// which .NET has no number.
        /// </summary>
        protected static DateTime WrittenAt(FileSystemInfo entry)
        {
            try
            {
                return entry.LastWriteTimeUtc;
            }
            catch (ArgumentOutOfRangeException ex)
            {
                throw new InvalidDataException($"{entry.Name} has a date that no calendar has", ex);
            }
        }

        /// <summary>The archive at <paramref name="path"/> (following links to the real file), or null when it is gone.</summary>
        protected static FoundSong? LookArchive(string path)
        {
            if (ChartLibrary.ResolveArchiveFile(path) is not { } file) return null;
            var written = WrittenAt(file);
            return new FoundSong(file.Length, written.Ticks, 0L, written, IsFolder: false, Format: ArchiveFormatOf(path));
        }

        /// <summary>Fast Pass 1 check of the archive at <paramref name="path"/> (following links), or null when it is gone.</summary>
        protected static FastSong? LookArchiveFast(string path)
        {
            if (ChartLibrary.ResolveArchiveFile(path) is not { } file) return null;
            var written = WrittenAt(file);
            return new FastSong(file.Length, written.Ticks, ArchiveFormatOf(path), NeedsDeepCheck: false, IsFolder: false);
        }

        protected static string? ArchiveFormatOf(string path) =>
            RtmParser.IsOrtmArchive(path) ? ChartReading.FormatOrtm
            : RtmParser.IsOszArchive(path) ? ChartReading.FormatOsu
            : string.Equals(Path.GetExtension(path), RtmParser.ArchiveExtension, StringComparison.OrdinalIgnoreCase) ? ChartReading.FormatRtm
            : null;

        // A link that leads in a circle stands for itself: it must not keep the song beside it out of the library.
        private static FileSystemInfo TargetOf(FileSystemInfo entry)
        {
            if ((entry.Attributes & FileAttributes.ReparsePoint) == 0) return entry;
            try
            {
                return entry.ResolveLinkTarget(returnFinalTarget: true) ?? entry;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[WARN] ERR_LIBRARY_LINK_UNRESOLVED: {entry.FullName}: {ex.Message}");
                return entry;
            }
        }
    }

    /// <summary>The <c>.rtm</c>, <c>.ortm</c> and <c>.osz</c> archives directly in one chart folder.</summary>
    internal sealed class ArchiveSource : SongSource
    {
        public ArchiveSource(string root) : base(root) { }

        public override bool SupportsFastCheck => true;

        public override IEnumerable<string> List(Action<string, FolderSkip>? skipped = null) =>
            ChartLibrary.ArchivesIn(Root).Select(Path.GetFullPath);

        public override FastSong? LookFast(string path) => LookArchiveFast(path);

        public override FoundSong? Look(string path) => LookArchive(path);

        public override BeatmapSet? Read(string path) => RtmParser.ReadArchive(path);

        public override IEnumerable<string> ChartFiles(string path) => new[] { path };
    }

    /// <summary>The Rhythm Typer sets extracted into <c>Cache/Songs/</c>, one folder each.</summary>
    internal sealed class ExtractedSource : SongSource
    {
        public ExtractedSource(string root) : base(root) { }

        public override bool SupportsFastCheck => true;

        public override IEnumerable<string> List(Action<string, FolderSkip>? skipped = null) => Directory.Exists(Root)
            ? Directory.GetDirectories(Root).Select(Path.GetFullPath).OrderBy(p => p, StringComparer.Ordinal)
            : Enumerable.Empty<string>();

        public override FastSong? LookFast(string path)
        {
            var dir = new DirectoryInfo(path);
            if (!dir.Exists) return null;
            long ticks = (dir.Attributes & FileAttributes.ReparsePoint) != 0 ? 0L : WrittenAt(dir).Ticks;
            return new FastSong(0, ticks, ChartReading.FormatRtm, NeedsDeepCheck: true, IsFolder: true);
        }

        public override FoundSong? Look(string path)
        {
            var dir = new DirectoryInfo(path);
            if (!dir.Exists) return null;
            var dirWritten = WrittenAt(dir);
            var (stamp, _, _) = Examine(path, "extracted");
            return new FoundSong(0, dirWritten.Ticks, stamp, dirWritten, IsFolder: true, Format: ChartReading.FormatRtm);
        }

        public override BeatmapSet? Read(string path) => RtmParser.LoadFromDirectory(path);

        public override IEnumerable<string> ChartFiles(string path) =>
            Directory.EnumerateFiles(path).Where(file => file.EndsWith(".json", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The chart folders and chart archives (<c>.rtm</c>, <c>.ortm</c>, <c>.osz</c>) under one folder the player added,
    /// which stay where they are and are only read.
    /// </summary>
    internal sealed class ExternalSource : SongSource
    {
        private readonly ChartImporterRegistry registry = ChartImporterRegistry.Default;
        private readonly Func<DirectoryInfo, IEnumerable<DirectoryInfo>>? listSubfolders;

        public ExternalSource(string root, Func<DirectoryInfo, IEnumerable<DirectoryInfo>>? listSubfolders = null) : base(root) =>
            this.listSubfolders = listSubfolders;

        public override bool IsAddedFolder => true;

        public override bool SupportsFastCheck => true;

        public override IEnumerable<string> List(Action<string, FolderSkip>? skipped = null) => List(skipped, () => true);

        public override IEnumerable<string> List(Action<string, FolderSkip>? skipped, Func<bool> goOn) =>
            List(skipped, goOn, isKnownSongFolder: null);

        public override IEnumerable<string> List(
            Action<string, FolderSkip>? skipped,
            Func<bool> goOn,
            Func<string, bool>? isKnownSongFolder) => Directory.Exists(Root)
                ? ExternalFolderChartSource.WalkSongs(Root, registry, skipped, listSubfolders, goOn, isKnownSongFolder)
                : Enumerable.Empty<string>();

        public override FastSong? LookFast(string path)
        {
            if (Directory.Exists(path))
            {
                var dir = new DirectoryInfo(path);
                long ticks = (dir.Attributes & FileAttributes.ReparsePoint) != 0 ? 0L : WrittenAt(dir).Ticks;
                return new FastSong(0, ticks, Format: null, NeedsDeepCheck: true, IsFolder: true);
            }
            return ChartLibrary.IsChartArchive(path) ? LookArchiveFast(path) : null;
        }

        public override FoundSong? Look(string path)
        {
            if (Directory.Exists(path))
            {
                var dir = new DirectoryInfo(path);
                var dirWritten = WrittenAt(dir);
                // A song without an online id is named by its place under the added folder, so another folder reads it again.
                var (stamp, written, format) = Examine(path, Root, registry);
                return new FoundSong(0, dirWritten.Ticks, stamp, written, IsFolder: true, Format: format);
            }
            return ChartLibrary.IsChartArchive(path) ? LookArchive(path) : null;
        }

        public override BeatmapSet? Read(string path)
        {
            if (Directory.Exists(path))
                return ExternalFolderChartSource.LoadFolder(path, Root, loadNotes: false, registry);
            return ChartLibrary.IsChartArchive(path) ? RtmParser.ReadArchive(path) : null;
        }

        public override IEnumerable<string> ChartFiles(string path)
        {
            if (Directory.Exists(path))
                return Directory.EnumerateFiles(path).Where(file => !ChartLibrary.IsChartArchive(file) && registry.IsSupportedFile(file));
            return ChartLibrary.IsChartArchive(path) ? new[] { path } : Enumerable.Empty<string>();
        }
    }
}
