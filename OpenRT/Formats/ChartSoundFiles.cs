using System;
using System.IO;
using OpenRT.Beatmaps;
using OpenRT.Formats.Importers;
using OpenRT.Library;

namespace OpenRT.Formats
{
    /// <summary>
    /// Reads the files the sounds of one chart set name, from its song folder or its <c>.osz</c> archive. A name is
    /// matched without regard to case, and then with another audio extension, as <see cref="SongFiles.FindAudio"/>
    /// matches it; in an archive it starts from <see cref="ChartSound.Folder"/>. Nothing is listed or opened before the
    /// first read, and the archive then stays open until this is disposed. Safe to call from several threads.
    /// </summary>
    public sealed class ChartSoundFiles : IDisposable
    {
        /// <summary>Longer than any sound a chart plays: a quarter of an hour of 16-bit stereo at 44.1 kHz fits.</summary>
        public const long MaxSoundFileBytes = 160L * 1024 * 1024;

        private readonly object sync = new();
        private readonly Func<ISongFiles>? open;
        private readonly bool packed;
        private ISongFiles? files;
        private bool disposed;

        /// <summary>A set of another kind of package has no sound files, so every read of it finds none.</summary>
        public ChartSoundFiles(BeatmapSet set)
        {
            ArgumentNullException.ThrowIfNull(set);
            if (set.ArchivePath is { } archive)
            {
                packed = true;
                if (archive.EndsWith(ManiaChartImporter.ArchiveExtension, StringComparison.OrdinalIgnoreCase))
                    open = () => SongFiles.OpenArchive(archive);
            }
            else if (set.FolderPath is { Length: > 0 } folder)
            {
                open = () => SongFiles.OpenFolder(folder);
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
            // An open archive cannot be read from two threads, and the folder listings are filled as names reach into them.
            lock (sync)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (open == null) return null;
                if ((files ??= open()).FindAudio(sound.Name, packed ? sound.Folder : "") is not { } file) return null;

                long length = file.Length;
                if (length > MaxSoundFileBytes)
                    throw new InvalidDataException($"ERR_CHART_SOUND_TOO_LARGE: {sound.Name} holds {length} bytes, over the limit of {MaxSoundFileBytes}.");
                return file.ReadAll(MaxSoundFileBytes);
            }
        }

        public void Dispose()
        {
            lock (sync)
            {
                disposed = true;
                files?.Dispose();
                files = null;
            }
        }
    }
}
