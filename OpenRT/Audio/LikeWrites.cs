using System;
using System.Collections.Generic;

namespace OpenRT.Audio
{
    /// <summary>
    /// Follows the writes of likes until the player hears how they ended, and says what the store holds for a song whose last
    /// change failed. The update thread begins and takes; a write settles on the thread that makes it, and one the queue
    /// refuses settles at once, before those still waiting there.
    /// </summary>
    internal sealed class LikeWrites
    {
        private sealed class Song
        {
            // When the song was liked, as the store has it and as the last change wants it; null for no like.
            public DateTime? Stored, Wanted;
            public int UnderWay, Latest;
            public bool LatestFailed;
        }

        private readonly object sync = new();
        // A song stays here until its end is taken, so that what it shows meanwhile is never mistaken for what is stored.
        private readonly Dictionary<string, Song> songs = new(StringComparer.Ordinal);
        private int changes;

        /// <summary>
        /// A write is about to be asked for that changes the like of <paramref name="key"/> from <paramref name="before"/> to
        /// <paramref name="after"/>. Returns what to call once with whether it was stored; any thread may call it.
        /// </summary>
        public Action<bool> Begin(string key, DateTime? before, DateTime? after)
        {
            lock (sync)
            {
                if (!songs.TryGetValue(key, out var song)) songs[key] = song = new Song { Stored = before };
                int change = ++changes;
                song.Latest = change;
                song.Wanted = after;
                song.UnderWay++;
                return stored => Settle(song, change, after, stored);
            }
        }

        private void Settle(Song song, int change, DateTime? after, bool stored)
        {
            lock (sync)
            {
                if (stored) song.Stored = after;
                if (song.Latest == change) song.LatestFailed = !stored;
                song.UnderWay--;
            }
        }

        /// <summary>
        /// The songs that have no write under way any more and whose last change failed, with the like the store holds for each
        /// and whether that is another state than the player asked for.
        /// </summary>
        public IReadOnlyList<(string Key, DateTime? Stored, bool Lost)> TakeFailed()
        {
            lock (sync)
            {
                if (songs.Count == 0) return Array.Empty<(string, DateTime?, bool)>();
                var failed = new List<(string, DateTime?, bool)>();
                foreach (var (key, song) in songs)
                {
                    if (song.UnderWay > 0) continue;
                    // Removing an entry does not disturb the enumeration of a dictionary.
                    songs.Remove(key);
                    if (song.LatestFailed) failed.Add((key, song.Stored, song.Stored.HasValue != song.Wanted.HasValue));
                }
                return failed;
            }
        }
    }
}
