using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using OpenRT.Beatmaps;

namespace OpenRT.MapDownloads
{
    /// <summary>Whether the library has a listed map.</summary>
    public enum MapPresence
    {
        Absent,

        /// <summary>This version of it was downloaded or a later one, or, when none was, all its charts are in the library.</summary>
        Present,

        /// <summary>An earlier version of it was downloaded, even when its charts have the same notes.</summary>
        Outdated
    }

    /// <summary>
    /// Which listed maps the player has, worked out from the library and the list of downloads on this computer; the server is
    /// told nothing. Use it on the update thread. The charts of the library are indexed on a worker, so a question costs a few
    /// look-ups whatever the library holds, and <see cref="Look"/> says when the answers may have changed.
    /// </summary>
    internal sealed class OwnedMaps
    {
        // A chart that is opened takes the identity of the notes its file has by then, so the index is made again from time to time.
        private static readonly TimeSpan Age = TimeSpan.FromSeconds(5);

        private readonly DownloadStore store;
        private readonly Func<DateTimeOffset> clock;
        private readonly Action lookAgain;

        // Never changed once it is here: a new index takes its place.
        private Dictionary<string, BeatmapSet> byHash = new(StringComparer.Ordinal);
        private Task<(Dictionary<string, BeatmapSet> Index, bool Changed)>? indexing;
        private IReadOnlyList<BeatmapSet> library = Array.Empty<BeatmapSet>();
        private IReadOnlyList<BeatmapSet>? indexed;
        private DateTimeOffset indexedAt;
        private object? records;
        private int version;

        /// <param name="lookAgain">Has the files of the installed maps looked for again, on another thread.</param>
        public OwnedMaps(DownloadStore store, Func<DateTimeOffset> clock, Action lookAgain)
        {
            this.store = store;
            this.clock = clock;
            this.lookAgain = lookAgain;
        }

        public void SetLibrary(IReadOnlyList<BeatmapSet> sets) => library = sets;

        /// <summary>
        /// Takes a finished index, has a new one made when it is due, and returns a number that rises whenever the charts of the
        /// library or the installed maps have changed.
        /// </summary>
        public int Look()
        {
            if (!ReferenceEquals(records, store.PresentRecords))
            {
                records = store.PresentRecords;
                version++;
            }
            if (indexing is { IsCompleted: true } made)
            {
                indexing = null;
                // A library that changed while it was read leaves the index as it was, until the next one.
                if (made.IsCompletedSuccessfully)
                {
                    byHash = made.Result.Index;
                    if (made.Result.Changed) version++;
                }
            }

            var now = clock();
            if (indexing != null || (ReferenceEquals(indexed, library) && now - indexedAt < Age)) return version;
            indexed = library;
            indexedAt = now;
            // A map the player has since removed counts until this has run.
            lookAgain();
            var sets = library;
            var before = byHash;
            indexing = Task.Run(() => Index(sets, before));
            return version;
        }

        public MapPresence Presence(ListedMap map)
        {
            Look();
            // The version comes first: an update of the tempo or the overall difficulty alone leaves every chart its identity.
            if (store.Present(map.Number) is { } record)
                return record.Version >= map.Version ? MapPresence.Present : MapPresence.Outdated;
            return HasCharts(map) ? MapPresence.Present : MapPresence.Absent;
        }

        /// <summary>
        /// The library set that is the map; null when the library has not read it, or has it not. It searches the library as it is
        /// now, which the index may not have caught up with: for a map the player chose, not for a list.
        /// </summary>
        public BeatmapSet? SetOf(ListedMap map)
        {
            // The downloaded file first: another song can hold the same notes at another tempo.
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            return (FileOf(map.Number) is { } path
                    ? library.FirstOrDefault(s => s.Difficulties.Count > 0 && string.Equals(s.ArchivePath, path, comparison))
                    : null)
                ?? SetWithCharts(map);
        }

        /// <summary>The file a download of the map left; null when there is none.</summary>
        public string? FileOf(long number)
        {
            Look();
            return store.Present(number) is { } record ? store.PathOf(record) : null;
        }

        // The set of the first listed chart, when the library has every listed chart.
        private BeatmapSet? SetWithCharts(ListedMap map)
        {
            if (map.Difficulties.Count == 0) return null;
            string first = map.Difficulties[0].Hash;
            var missing = map.Difficulties.Select(d => d.Hash).ToHashSet(StringComparer.Ordinal);
            BeatmapSet? found = null;
            foreach (var set in library)
            {
                foreach (var difficulty in set.Difficulties)
                {
                    if (missing.Remove(difficulty.ChartHash) && difficulty.ChartHash == first) found = set;
                    if (missing.Count == 0) return found;
                }
            }
            return null;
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

        private static (Dictionary<string, BeatmapSet> Index, bool Changed) Index(IReadOnlyList<BeatmapSet> sets,
            Dictionary<string, BeatmapSet> before)
        {
            var index = new Dictionary<string, BeatmapSet>(before.Count, StringComparer.Ordinal);
            bool added = false;
            foreach (var set in sets)
            {
                foreach (var difficulty in set.Difficulties)
                {
                    if (string.IsNullOrEmpty(difficulty.ChartHash) || !index.TryAdd(difficulty.ChartHash, set)) continue;
                    added |= !before.ContainsKey(difficulty.ChartHash);
                }
            }
            return (index, added || index.Count != before.Count);
        }
    }
}
