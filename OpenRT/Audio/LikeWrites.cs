using System;
using System.Collections.Generic;

namespace OpenRT.Audio
{
    /// <summary>
    /// Follows the writes of likes until each is stored or has failed, and says what the store holds for a song whose last
    /// change failed. The update thread begins and takes; the writes settle on the thread that makes them, in their order.
    /// </summary>
    internal sealed class LikeWrites
    {
        private sealed class Song
        {
            // When the song was liked as the store has it, null for no like.
            public DateTime? Stored;
            public int Latest;
        }

        private readonly object sync = new();
        private readonly Dictionary<string, Song> unsettled = new(StringComparer.Ordinal);
        private readonly List<(string Key, DateTime? Stored)> failed = new();
        private int changes;

        /// <summary>
        /// A write is about to be asked for that changes the like of <paramref name="key"/> from <paramref name="before"/> to
        /// <paramref name="after"/>. Returns what to call once with whether it was stored; any thread may call it.
        /// </summary>
        public Action<bool> Begin(string key, DateTime? before, DateTime? after)
        {
            int change = ++changes;
            lock (sync)
            {
                // A song with an earlier write under way shows what that one asked for, which may not be stored yet.
                if (!unsettled.TryGetValue(key, out var song)) unsettled[key] = song = new Song { Stored = before };
                song.Latest = change;
            }
            return stored => Settle(key, change, after, stored);
        }

        private void Settle(string key, int change, DateTime? after, bool stored)
        {
            lock (sync)
            {
                var song = unsettled[key];
                if (stored) song.Stored = after;
                // A later change of the same song says how it ends.
                if (song.Latest != change) return;
                unsettled.Remove(key);
                if (!stored) failed.Add((key, song.Stored));
            }
        }

        /// <summary>The songs whose last change failed since the last call, with the like the store holds for each.</summary>
        public IReadOnlyList<(string Key, DateTime? Stored)> TakeFailed()
        {
            lock (sync)
            {
                if (failed.Count == 0) return Array.Empty<(string, DateTime?)>();
                var taken = failed.ToArray();
                failed.Clear();
                return taken;
            }
        }
    }
}
