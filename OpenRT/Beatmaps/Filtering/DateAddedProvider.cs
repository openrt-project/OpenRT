using System;
using System.Collections.Concurrent;
using System.IO;

namespace OpenRT.Beatmaps.Filtering
{
    /// <summary>
    /// Reports when a set arrived in the library as the last write time of its archive, or of its folder
    /// for an extracted set; for a song of osu!lazer, when it was added there. Each location is read from disk once; <see cref="Clear"/> forgets the answers
    /// after the library is rescanned. Safe to call from several threads.
    /// </summary>
    public sealed class DateAddedProvider
    {
        private readonly ConcurrentDictionary<string, DateTime> cache = new(StringComparer.Ordinal);

        /// <summary>The write time in UTC, or <see cref="DateTime.MinValue"/> when the set has no location or it cannot be read.</summary>
        public DateTime Get(BeatmapSet set)
        {
            if (set.StoredFiles is { } stored)
                return stored.AddedUtc;

            string? path = set.ArchivePath ?? set.FolderPath;
            if (string.IsNullOrEmpty(path))
                return DateTime.MinValue;

            return cache.GetOrAdd(path, Read);
        }

        public void Clear() => cache.Clear();

        private static DateTime Read(string path)
        {
            try
            {
                if (File.Exists(path))
                    return File.GetLastWriteTimeUtc(path);
                if (Directory.Exists(path))
                    return Directory.GetLastWriteTimeUtc(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                Console.WriteLine($"[WARN] ERR_SEARCH_DATE_ADDED_UNREADABLE: {path}: {ex.Message}");
            }

            return DateTime.MinValue;
        }
    }
}
