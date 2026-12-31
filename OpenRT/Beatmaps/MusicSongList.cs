using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenRT.Beatmaps.Filtering;
using OpenRT.Storage;

namespace OpenRT.Beatmaps
{
    /// <summary>Which songs the music list shows.</summary>
    public enum MusicSet
    {
        AllSongs,
        Liked,
        RecentlyPlayed,
        MostPlayed
    }

    /// <summary>A column the music list can be sorted by.</summary>
    public enum MusicSort
    {
        /// <summary>A to Z.</summary>
        Title,

        /// <summary>A to Z.</summary>
        Artist,

        /// <summary>Lowest first.</summary>
        Bpm,

        /// <summary>Shortest first.</summary>
        Length,

        /// <summary>Newest first; songs with no known date come last.</summary>
        DateAdded
    }

    /// <summary>
    /// One row of the music list: one song of a set, however many charts are played to it. A set has one song, unless some of
    /// its difficulties have songs of their own.
    /// </summary>
    public sealed class MusicSong
    {
        public required BeatmapSet Set { get; init; }

        /// <summary>One of the set's difficulties played to this song, whose song, art and names the row shows.</summary>
        public required BeatmapDifficulty Difficulty { get; init; }

        /// <summary>Names the song in likes and in the queue (<see cref="BeatmapSet.SongKeyOf"/>).</summary>
        public required string Key { get; init; }

        public required string Title { get; init; }
        public required string Artist { get; init; }
        public required string Mapper { get; init; }
        public double Bpm { get; init; }

        /// <summary>The end of the last note of the song's longest chart; the music itself can be longer or shorter.</summary>
        public TimeSpan Length { get; init; }

        /// <summary>The modes and key counts the song has charts for.</summary>
        public required IReadOnlyList<KeymodeKey> Modes { get; init; }

        /// <summary>When the set arrived in the library (UTC); <see cref="DateTime.MinValue"/> when unknown.</summary>
        public DateTime DateAdded { get; init; }
    }

    /// <summary>
    /// What the player has done with the library: likes and listens by set key, plays by chart hash. Do not change the
    /// dictionaries while <see cref="MusicSongList.Show"/> runs; give it a copy.
    /// </summary>
    public sealed record MusicActivity(
        IReadOnlyDictionary<string, SongState> Songs,
        IReadOnlyDictionary<string, ChartPlays> Plays)
    {
        public static readonly MusicActivity Empty = new(
            new Dictionary<string, SongState>(StringComparer.Ordinal),
            new Dictionary<string, ChartPlays>(StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The songs of the music player, made once from a loaded library. It does not change afterwards, so any thread may read
    /// it. Building and <see cref="Show"/> go through the whole library: call them on a worker thread and keep the result.
    /// </summary>
    public sealed class MusicSongList
    {
        private readonly IReadOnlyList<MusicSong> songs;
        private readonly Dictionary<string, MusicSong> byKey;

        private MusicSongList(IReadOnlyList<MusicSong> songs, Dictionary<string, MusicSong> byKey, bool leftOutSongs)
        {
            this.songs = songs;
            this.byKey = byKey;
            LeftOutSongs = leftOutSongs;
        }

        /// <summary>Whether a song with charts is not listed because it has no music of its own (<see cref="HasMusic"/>).</summary>
        public bool LeftOutSongs { get; }

        /// <summary>Every song, by title.</summary>
        public IReadOnlyList<MusicSong> Songs => songs;

        public MusicSong? Find(string key) => byKey.GetValueOrDefault(key);

        public bool Contains(string key) => byKey.ContainsKey(key);

        /// <summary>
        /// Whether the set has music of its own: an audio file, on disk or in its archive, that is not merely one of the sounds
        /// a key-sounded chart is assembled from (<see cref="BeatmapSet.AudioIsKeySound"/>).
        /// </summary>
        public static bool HasMusic(BeatmapSet set) =>
            !set.AudioIsKeySound && (!string.IsNullOrEmpty(set.AudioFilePath) || !string.IsNullOrEmpty(set.AudioEntryName));

        /// <summary><see cref="HasMusic(BeatmapSet)"/> for the song of one difficulty.</summary>
        public static bool HasMusic(BeatmapSet set, BeatmapDifficulty difficulty) =>
            BeatmapSet.SongIdOf(difficulty).Length == 0 ? HasMusic(set)
            : difficulty.Song is { AudioName.Length: > 0, AudioMissing: false } own
                && (set.ArchivePath != null || own.AudioPath != null);

        /// <summary>Makes the list from the loaded sets, leaving out those without music (<see cref="HasMusic"/>).</summary>
        /// <param name="dateAddedOf">When a set was added, asked once per listed set (<see cref="DateAddedProvider.Get"/>).</param>
        public static MusicSongList Build(
            IReadOnlyList<BeatmapSet> sets,
            Func<BeatmapSet, DateTime>? dateAddedOf = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(sets);
            var rows = new List<MusicSong>(sets.Count);
            var byKey = new Dictionary<string, MusicSong>(sets.Count, StringComparer.Ordinal);
            var modes = new List<KeymodeKey>();
            var songs = new List<BeatmapDifficulty>();
            bool leftOutSongs = false;
            foreach (var set in sets)
            {
                cancellationToken.ThrowIfCancellationRequested();
                // Likes and the queue name a song by its key, so a set without one cannot be listed.
                if (string.IsNullOrEmpty(set.SetKey) || set.Difficulties.Count == 0) continue;

                DateTime? added = null;
                SongsOf(set, songs);
                foreach (var first in songs)
                {
                    string key = set.SongKeyOf(first);
                    if (byKey.ContainsKey(key)) continue;
                    if (!HasMusic(set, first))
                    {
                        leftOutSongs = true;
                        continue;
                    }

                    var length = TimeSpan.Zero;
                    modes.Clear();
                    foreach (var difficulty in set.Difficulties)
                    {
                        if (!BeatmapSet.SameSong(difficulty, first)) continue;
                        if (difficulty.Length > length) length = difficulty.Length;
                        var mode = difficulty.Keymode;
                        if (!modes.Contains(mode)) modes.Add(mode);
                    }
                    modes.Sort(static (left, right) => left.CompareTo(right));

                    var song = new MusicSong
                    {
                        Set = set,
                        Difficulty = first,
                        Key = key,
                        Title = set.TitleOf(first) ?? "",
                        Artist = set.ArtistOf(first) ?? "",
                        Mapper = set.Meta.Mapper ?? "",
                        Bpm = set.BpmOf(first),
                        Length = length,
                        Modes = modes.ToArray(),
                        DateAdded = added ??= dateAddedOf?.Invoke(set) ?? DateTime.MinValue
                    };
                    rows.Add(song);
                    byKey.Add(key, song);
                }
            }

            rows.Sort(CompareTitles);
            return new MusicSongList(rows.AsReadOnly(), byKey, leftOutSongs);
        }

        /// <summary>
        /// The songs of <paramref name="set"/> that match <paramref name="query"/>, in order. The rows are the list's own, and
        /// the whole list by title is <see cref="Songs"/> itself.
        /// </summary>
        /// <param name="set">Which songs: all, liked, or those with a play or a listen (both count).</param>
        /// <param name="sort">
        /// Null for the set's own order: newest first for recently played, most first for most played, else by title.
        /// </param>
        /// <param name="query">The song select search syntax, over every mode; a song matches when any of its charts does.</param>
        public IReadOnlyList<MusicSong> Show(
            MusicSet set,
            MusicSort? sort,
            string? query,
            MusicActivity activity,
            SearchContext? search = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(activity);
            bool searching = !string.IsNullOrWhiteSpace(query);
            if (set == MusicSet.AllSongs && !searching && sort is null or MusicSort.Title) return songs;

            // The rank orders recently and most played songs, highest first.
            var members = new List<(MusicSong Song, long Rank)>();
            var counted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var song in songs)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var state = activity.Songs.GetValueOrDefault(song.Key);
                switch (set)
                {
                    case MusicSet.Liked:
                        if (state is { Liked: true }) members.Add((song, 0));
                        break;

                    case MusicSet.RecentlyPlayed:
                    case MusicSet.MostPlayed:
                        var (plays, lastPlayed) = PlaysOf(song, activity.Plays, counted);
                        if (set == MusicSet.MostPlayed)
                        {
                            long total = (long)plays + (state?.ListenCount ?? 0);
                            if (total > 0) members.Add((song, total));
                            break;
                        }

                        long last = Math.Max(lastPlayed?.Ticks ?? 0, state?.LastListenedUtc?.Ticks ?? 0);
                        if (last > 0) members.Add((song, last));
                        break;

                    default:
                        members.Add((song, 0));
                        break;
                }
            }

            if (searching && members.Count > 0)
            {
                var sets = members.Select(m => m.Song.Set).Distinct(ReferenceEqualityComparer.Instance).Cast<BeatmapSet>();
                var matched = new HashSet<string>(StringComparer.Ordinal);
                foreach (var found in ChartSearch.Run(query, SortMode.Title, sets, search))
                {
                    foreach (var difficulty in found.Difficulties) matched.Add(found.Set.SongKeyOf(difficulty));
                }
                members.RemoveAll(m => !matched.Contains(m.Song.Key));
                cancellationToken.ThrowIfCancellationRequested();
            }

            members.Sort((left, right) => Compare(left, right, sort));
            var shown = new MusicSong[members.Count];
            for (int i = 0; i < shown.Length; i++) shown[i] = members[i].Song;
            return shown;
        }

        // The first difficulty of each song of the set, in the set's order.
        private static void SongsOf(BeatmapSet set, List<BeatmapDifficulty> songs)
        {
            songs.Clear();
            foreach (var difficulty in set.Difficulties)
            {
                bool listed = false;
                for (int i = 0; i < songs.Count && !listed; i++) listed = BeatmapSet.SameSong(songs[i], difficulty);
                if (!listed) songs.Add(difficulty);
            }
        }

        // Charts with the same notes share their plays, so one hash is counted once per song.
        private static (int Count, DateTime? Last) PlaysOf(
            MusicSong song,
            IReadOnlyDictionary<string, ChartPlays> plays,
            HashSet<string> counted)
        {
            int count = 0;
            DateTime? last = null;
            if (plays.Count == 0) return (count, last);

            counted.Clear();
            foreach (var difficulty in song.Set.Difficulties)
            {
                if (!BeatmapSet.SameSong(difficulty, song.Difficulty)) continue;
                Add(difficulty.ChartHash);
            }
            return (count, last);

            void Add(string hash)
            {
                if (hash.Length == 0 || !counted.Add(hash) || !plays.TryGetValue(hash, out var chart)) return;
                count += chart.Count;
                if (last == null || chart.LastPlayedUtc > last) last = chart.LastPlayedUtc ?? last;
            }
        }

        private static int Compare((MusicSong Song, long Rank) left, (MusicSong Song, long Rank) right, MusicSort? sort)
        {
            var a = left.Song;
            var b = right.Song;
            int comparison = sort switch
            {
                null => right.Rank.CompareTo(left.Rank),
                MusicSort.Artist => ChartSorter.CompareText(a.Artist, b.Artist),
                MusicSort.Bpm => a.Bpm.CompareTo(b.Bpm),
                MusicSort.Length => a.Length.CompareTo(b.Length),
                MusicSort.DateAdded => b.DateAdded.CompareTo(a.DateAdded),
                _ => 0
            };
            return comparison != 0 ? comparison : CompareTitles(a, b);
        }

        private static int CompareTitles(MusicSong left, MusicSong right)
        {
            int comparison = ChartSorter.CompareText(left.Title, right.Title);
            if (comparison == 0) comparison = ChartSorter.CompareText(left.Artist, right.Artist);
            return comparison != 0 ? comparison : string.CompareOrdinal(left.Key, right.Key);
        }
    }
}
