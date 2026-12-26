using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Beatmaps;

namespace OpenRT.MapDownloads
{
    /// <summary>Whether the library has a listed map.</summary>
    public enum MapPresence
    {
        Absent,

        /// <summary>All its charts are in the library, or this version of it was downloaded.</summary>
        Present,

        /// <summary>An earlier version of it was downloaded, and its charts differ.</summary>
        Outdated
    }

    /// <summary>
    /// Which listed maps the player has, worked out from the library and the list of downloads on this computer; the server is
    /// told nothing. Use it on the update thread. A question costs a few look-ups, so a page may ask for every map it draws.
    /// </summary>
    internal sealed class OwnedMaps
    {
        // Chart identities of archives are filled in by background work, so the index is made again from time to time.
        private static readonly TimeSpan Age = TimeSpan.FromSeconds(5);

        private readonly DownloadStore store;
        private readonly Func<DateTimeOffset> clock;
        private readonly Action lookAgain;
        private readonly Dictionary<string, BeatmapSet> byHash = new(StringComparer.Ordinal);

        private IReadOnlyList<BeatmapSet> library = Array.Empty<BeatmapSet>();
        private IReadOnlyList<BeatmapSet>? indexed;
        private DateTimeOffset indexedAt;

        /// <param name="lookAgain">Has the files of the installed maps looked for again, on another thread.</param>
        public OwnedMaps(DownloadStore store, Func<DateTimeOffset> clock, Action lookAgain)
        {
            this.store = store;
            this.clock = clock;
            this.lookAgain = lookAgain;
        }

        public void SetLibrary(IReadOnlyList<BeatmapSet> sets) => library = sets;

        public MapPresence Presence(ListedMap map)
        {
            Refresh();
            if (HasCharts(map)) return MapPresence.Present;
            if (store.Present(map.Number) is not { } record) return MapPresence.Absent;
            return record.Version >= map.Version ? MapPresence.Present : MapPresence.Outdated;
        }

        /// <summary>The library set that is the map; null when the library has not read it, or has it not.</summary>
        public BeatmapSet? SetOf(ListedMap map)
        {
            Refresh();
            if (HasCharts(map)) return byHash[map.Difficulties[0].Hash];
            if (FileOf(map.Number) is not { } path) return null;
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            return library.FirstOrDefault(s => s.Difficulties.Count > 0 && string.Equals(s.ArchivePath, path, comparison));
        }

        /// <summary>The file a download of the map left; null when there is none.</summary>
        public string? FileOf(long number)
        {
            Refresh();
            return store.Present(number) is { } record ? store.PathOf(record) : null;
        }

        // Whether every listed chart is in the library. A loop, so that asking for each drawn map builds no object.
        private bool HasCharts(ListedMap map)
        {
            for (int i = 0; i < map.Difficulties.Count; i++)
            {
                if (!byHash.ContainsKey(map.Difficulties[i].Hash)) return false;
            }
            return map.Difficulties.Count > 0;
        }

        private void Refresh()
        {
            var now = clock();
            if (ReferenceEquals(indexed, library) && now - indexedAt < Age) return;
            indexed = library;
            indexedAt = now;
            // A map the player has since removed counts until this has run.
            lookAgain();
            byHash.Clear();
            foreach (var set in library)
            {
                foreach (var difficulty in set.Difficulties)
                {
                    if (!string.IsNullOrEmpty(difficulty.ChartHash)) byHash.TryAdd(difficulty.ChartHash, set);
                }
            }
        }
    }
}
