using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using OpenRT.Beatmaps;
using OpenRT.Formats.Importers;

namespace OpenRT.Formats
{
    /// <summary>
    /// Reads the files the sounds of one chart set name, from its song folder or its <c>.osz</c> archive. A name is
    /// matched without regard to case, and then with another audio extension, as <see cref="ChartFolderIndex"/> matches
    /// it; in an archive it starts from <see cref="ChartSound.Folder"/>. Nothing is listed or opened before the first
    /// read. Safe to call from several threads.
    /// </summary>
    public sealed class ChartSoundFiles
    {
        /// <summary>Longer than any sound a chart plays: a quarter of an hour of 16-bit stereo at 44.1 kHz fits.</summary>
        public const long MaxSoundFileBytes = 160L * 1024 * 1024;

        private readonly object sync = new();
        private readonly ChartFolderIndex? folder;
        private readonly string? archivePath;
        private ChartFolderIndex.EntryNames? entries;

        /// <summary>A set of another kind of package has no sound files, so every read of it finds none.</summary>
        public ChartSoundFiles(BeatmapSet set)
        {
            ArgumentNullException.ThrowIfNull(set);
            if (set.ArchivePath != null)
            {
                if (set.ArchivePath.EndsWith(ManiaChartImporter.ArchiveExtension, StringComparison.OrdinalIgnoreCase))
                    archivePath = set.ArchivePath;
            }
            else if (!string.IsNullOrEmpty(set.FolderPath))
            {
                folder = new ChartFolderIndex(set.FolderPath);
            }
        }

        /// <summary>
        /// The bytes of the file of <paramref name="sound"/>, or null when there is none. A name that would leave the
        /// chart's folder stands for none.
        /// </summary>
        /// <exception cref="IOException">The file or the archive cannot be read.</exception>
        /// <exception cref="UnauthorizedAccessException">The file or the archive may not be read.</exception>
        /// <exception cref="InvalidDataException">The archive is damaged, or the file is larger than <see cref="MaxSoundFileBytes"/>.</exception>
        public byte[]? Read(ChartSound sound)
        {
            if (archivePath != null) return ReadEntry(sound);
            if (Find(sound.Name) is not { } path) return null;

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return ReadWhole(stream, stream.Length, sound.Name);
        }

        private string? Find(string name)
        {
            // The folder listings are filled as names reach into them.
            lock (sync) return folder?.ResolveAudio(name);
        }

        private byte[]? ReadEntry(ChartSound sound)
        {
            // Each read opens the archive for itself: an open one cannot be read from two threads.
            using var zip = ZipFile.OpenRead(archivePath!);
            var names = Entries(zip);
            foreach (string candidate in ChartFolderIndex.AudioNames(sound.Name))
            {
                if (names.Find(sound.Folder + candidate) is not { } found || zip.GetEntry(found) is not { } entry) continue;
                using var stream = entry.Open();
                return ReadWhole(stream, entry.Length, sound.Name);
            }
            return null;
        }

        private ChartFolderIndex.EntryNames Entries(ZipArchive zip)
        {
            lock (sync) return entries ??= new ChartFolderIndex.EntryNames(zip.Entries.Select(e => e.FullName).ToList());
        }

        // The size is what the open file or the archive entry says it holds; the read stops there.
        private static byte[] ReadWhole(Stream stream, long length, string name)
        {
            if (length > MaxSoundFileBytes)
                throw new InvalidDataException($"ERR_CHART_SOUND_TOO_LARGE: {name} holds {length} bytes, over the limit of {MaxSoundFileBytes}.");
            var bytes = new byte[length];
            stream.ReadExactly(bytes);
            return bytes;
        }
    }
}
