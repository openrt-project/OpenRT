using System;
using System.IO;
using System.Runtime.CompilerServices;
using OpenRT.Beatmaps;
using OpenRT.Formats.Importers;
using OpenRT.Library;

namespace OpenRT.Formats
{
    /// <summary>
    /// Finds how a set's music is to be decoded. It is asked of the set's own files rather than stored with the library, so
    /// that the songs a library already holds need no new import: a song folder by the importer that reads it, a map package
    /// by its <c>map.cbor</c>.
    /// </summary>
    internal static class AudioReaders
    {
        /// <summary>
        /// The reader for <paramref name="set"/>'s music, remembered on the set. A set whose files cannot be read for now gets
        /// <see cref="AudioReader.Default"/> and is asked again the next time.
        /// </summary>
        public static AudioReader Of(BeatmapSet set)
        {
            if (set.AudioReader is { } known) return known.Value;
            try
            {
                if (Find(set) is not { } found) return AudioReader.Default;
                set.AudioReader = new StrongBox<AudioReader>(found);
                return found;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException
                || ex is OverflowException || ex is FormatException)
            {
                Console.WriteLine($"[WARN] ERR_AUDIO_READER_UNKNOWN: {set.SetKey}: {ex.GetType().Name}");
                return AudioReader.Default;
            }
        }

        // Null when no importer knows the folder's charts, as while its drive is away or for an extracted Rhythm Typer song.
        private static AudioReader? Find(BeatmapSet set)
        {
            if (set.ArchivePath is { } archive)
            {
                if (!RtmParser.IsOrtmArchive(archive)) return AudioReader.Default;
                using var files = SongFiles.OpenArchive(archive);
                return OrtmPackage.Read(files).Map.AudioReader;
            }

            // osu!'s own charts are the only ones there.
            if (set.StoredFiles != null) return AudioReader.Default;

            return ChartImporterRegistry.Default.FindForDirectory(set.FolderPath) switch
            {
                null => null,
                StepChartImporter => AudioReader.StepMania,
                _ => AudioReader.Default
            };
        }
    }
}
