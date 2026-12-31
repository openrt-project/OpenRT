using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using OpenRT.Beatmaps;
using OpenRT.Formats.Importers;

namespace OpenRT.MapDownloads
{
    /// <summary>
    /// Puts the files of a downloaded map together in the form of its game, an <c>.rtm</c> or <c>.osz</c> archive, and hands it
    /// to the same import a file dropped onto the window goes through. Use it for one map at a time.
    /// </summary>
    internal sealed class MapInstaller
    {
        private const string RhythmTyper = "rhythmtyper";
        private const string Osu = "osu";

        // Already packed formats, which packing again would only take time over.
        private static readonly string[] Packed = { ".mp3", ".ogg", ".flac", ".jpg", ".jpeg", ".png", ".webp", ".mp4", ".webm", ".mkv" };

        private readonly DownloadStore store;
        private readonly string skinsDirectory;
        private readonly IDownloadDisk disk;
        private readonly Action<JobRecord> save;

        /// <param name="save">Writes the record of a download, and returns once it is written.</param>
        public MapInstaller(DownloadStore store, string skinsDirectory, IDownloadDisk disk, Action<JobRecord> save)
        {
            this.store = store;
            this.skinsDirectory = skinsDirectory;
            this.disk = disk;
            this.save = save;
        }

        /// <summary>Whether maps of <paramref name="game"/> can be put together.</summary>
        public static bool Reads(string game) => game is RhythmTyper or Osu;

        public bool IsAssembled(JobRecord job) => File.Exists(ArchivePath(job));

        /// <summary>
        /// Makes the archive from the downloaded files, which are removed once it is whole. Returns false, with the files
        /// left as they are, when <paramref name="playing"/> turns true before it is.
        /// </summary>
        /// <exception cref="DownloadFailedException">There is no room or the folder takes no file.</exception>
        public bool Assemble(JobRecord job, Func<bool> playing, CancellationToken cancel)
        {
            string files = store.FilesFolder(job.Number);
            string archive = ArchivePath(job);
            string temporary = archive + ".tmp";
            Directory.CreateDirectory(Path.GetDirectoryName(archive)!);
            CheckSpace(job.Files.Sum(f => f.Bytes));
            try
            {
                using (var zip = new ZipArchive(new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None), ZipArchiveMode.Create))
                {
                    var buffer = new byte[64 * 1024];
                    foreach (var file in job.Files)
                    {
                        bool packed = Packed.Contains(Path.GetExtension(file.Name), StringComparer.OrdinalIgnoreCase);
                        var entry = zip.CreateEntry(file.Name, packed ? CompressionLevel.NoCompression : CompressionLevel.Fastest);
                        using var source = new FileStream(Path.Combine(files, file.Sha256), FileMode.Open, FileAccess.Read, FileShare.Read);
                        using var target = entry.Open();
                        int read;
                        while ((read = source.Read(buffer)) > 0)
                        {
                            cancel.ThrowIfCancellationRequested();
                            if (playing()) return false;
                            target.Write(buffer, 0, read);
                        }
                    }
                }
                File.Move(temporary, archive, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
            Directory.Delete(files, recursive: true);
            return true;
        }

        /// <summary>
        /// Imports the assembled map unless the library has it already. The player's own copy of a map, or one they changed, is
        /// never written over.
        /// </summary>
        /// <param name="library">The sets of the library.</param>
        /// <exception cref="DownloadFailedException">The game cannot read the map, or the copy failed.</exception>
        public DownloadOutcome Import(JobRecord job, IReadOnlyList<BeatmapSet> library)
        {
            string archive = ArchivePath(job);
            var set = RtmParser.ReadArchive(archive);
            if (set == null || set.Difficulties.Count == 0)
                throw new DownloadFailedException(DownloadFailure.NotImportable, "the map holds no chart the game can read");
            // A set's id has to be a plain name.
            if (set.SetKey.Contains('/') || !MapNames.AreSafe(new[] { set.SetKey }))
                throw new DownloadFailedException(DownloadFailure.UnsafeName, "the set's id is not a safe name");
            string mapsetId = set.Meta.MapsetId;

            string destination = Path.Combine(store.ChartsDirectory, Path.GetFileNameWithoutExtension(archive)
                + (job.Game == Osu ? FileDropImport.OrtmChartExtension : FileDropImport.ChartExtension));
            // The import gives the file it writes the archive's time, so an import of this download that wrote it and ended
            // before the record was written is told by that.
            bool landed = job.Importing && File.Exists(destination)
                && File.GetLastWriteTimeUtc(destination) == File.GetLastWriteTimeUtc(archive);

            var record = store.Installed(job.Number);
            bool ours = record != null && File.Exists(store.PathOf(record));
            if (ours && !landed && !store.IsUnchanged(record!)) return DownloadOutcome.KeptPlayerCopy;

            // An import that was interrupted may have left its own file, which the import below takes as already there.
            if (!job.Importing)
            {
                // The library shows one set for each key, so another map under this one's key would hide or be hidden. An
                // earlier download that this one replaces is not another map.
                var held = library.FirstOrDefault(s => s.SetKey == set.SetKey && s.Difficulties.Count > 0
                    && !(ours && s.ArchivePath == store.PathOf(record!)));
                if (held != null) return Matches(held, job.Hashes) ? DownloadOutcome.AlreadyPresent : DownloadOutcome.KeptPlayerCopy;
                // The import would replace an older file of this name that holds the same set.
                if (!ours && File.Exists(destination) && RtmParser.ReadArchive(destination)?.Meta.MapsetId == mapsetId)
                    return DownloadOutcome.KeptPlayerCopy;
            }

            // Before the mark below, so that a try that stops for want of room leaves no mark.
            CheckSpace(new FileInfo(archive).Length);
            job.Importing = true;
            save(job);
            // The import keeps an installed file that is not older, which a clock set back would make of the earlier download.
            if (ours && !landed && File.Exists(destination) && File.GetLastWriteTimeUtc(destination) is var earlier && earlier >= File.GetLastWriteTimeUtc(archive))
                File.SetLastWriteTimeUtc(archive, earlier.AddSeconds(2));
            var result = FileDropImport.Import(
                new[] { archive }, store.ChartsDirectory, skinsDirectory,
                storyboardsDirectory: null, rulesetsDirectory: null, written: null,
                replaceAcrossNames: false).Single();
            if (result.Outcome is DropOutcome.Unreadable or DropOutcome.Unsupported || (result.Outcome != DropOutcome.Failed && result.Destination == null))
                throw new DownloadFailedException(DownloadFailure.NotImportable, result.Error?.Detail ?? "the import refused the map");
            if (result.Outcome == DropOutcome.Failed)
            {
                // A failed copy leaves no file behind that a later try could take for its own.
                job.Importing = false;
                CheckSpace(new FileInfo(archive).Length);
                throw new DownloadFailedException(DownloadFailure.Unwritable, result.Error?.Detail ?? "the copy failed");
            }

            string installed = result.Destination!;
            var written = new FileInfo(installed);
            store.Record(new InstalledMap(job.Number, job.Version, written.Name, written.Length, DownloadStore.HashOf(installed)));
            // A new title gives a new file name; the earlier download, unchanged, would stay beside it.
            if (ours && record!.File != written.Name && store.IsUnchanged(record)) RemoveEarlier(store.PathOf(record));
            return DownloadOutcome.Installed;
        }

        private static void RemoveEarlier(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The new version is installed all the same; the library shows the newer of the two.
                Console.WriteLine($"[WARN] ERR_MAPS_EARLIER_KEPT: {Path.GetFileName(path)}: {ex.Message}");
            }
        }

        // A set whose charts have no identity cannot be compared and counts as the same.
        private static bool Matches(BeatmapSet held, List<string> listed)
        {
            var hashes = held.Difficulties.Select(d => d.ChartHash).Where(h => !string.IsNullOrEmpty(h)).ToHashSet(StringComparer.Ordinal);
            return hashes.Count == 0 || listed.All(hashes.Contains);
        }

        // A folder for each version: an archive left by a failed download of an earlier one is never taken for this one.
        private string ArchivePath(JobRecord job) => Path.Combine(store.VersionFolder(job.Number, job.Version),
            MapNames.FileStem(job.Artist, job.Title, job.Number) + (job.Game == Osu ? ManiaChartImporter.ArchiveExtension : FileDropImport.ChartExtension));

        private void CheckSpace(long bytes)
        {
            if (disk.FreeBytes(store.ChartsDirectory) is { } free && free < bytes + MapFetch.SpareBytes)
                throw new DownloadFailedException(DownloadFailure.NoSpace, $"{bytes} bytes are needed and {free} are free");
        }
    }
}
