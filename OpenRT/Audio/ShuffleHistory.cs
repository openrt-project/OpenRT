using System;
using System.Collections.Generic;

namespace OpenRT.Audio
{
    /// <summary>
    /// The order a music player with shuffle plays songs in. A round lets every song play once before any plays again, the next
    /// song is chosen at random from the songs the caller lists now (so a search narrows the shuffle), and the songs played this
    /// session are kept so that the previous one can be returned to. Songs are compared by reference unless a comparer is given.
    /// Not thread-safe.
    /// </summary>
    public sealed class ShuffleHistory<T> where T : class
    {
        /// <summary>The most songs remembered for <see cref="Back"/>; the oldest are dropped first.</summary>
        public const int MaxHistory = 256;

        private readonly Random random;
        private readonly IEqualityComparer<T> comparer;
        private readonly HashSet<T> round;
        private readonly List<T> history = new();

        /// <param name="random">Chooses among the candidates; tests pass a seeded one.</param>
        /// <param name="comparer">What makes two songs the same one; null compares references.</param>
        public ShuffleHistory(Random? random = null, IEqualityComparer<T>? comparer = null)
        {
            this.random = random ?? new Random();
            this.comparer = comparer ?? ReferenceEqualityComparer.Instance;
            round = new HashSet<T>(this.comparer);
        }

        /// <summary>How many songs have played in the current round.</summary>
        public int PlayedInRound => round.Count;

        /// <summary>How many songs are remembered for <see cref="Back"/>, the one playing now included.</summary>
        public int HistoryCount => history.Count;

        /// <summary>Whether <paramref name="song"/> has played in the current round.</summary>
        public bool HasPlayed(T song) => round.Contains(song);

        /// <summary>The song most recently noted, or null before any.</summary>
        public T? Latest => history.Count > 0 ? history[^1] : null;

        /// <summary>
        /// <paramref name="song"/> has started playing: it counts as played in this round and becomes the latest song of the
        /// history, unless it already is (another difficulty of the same song, or a return through <see cref="Back"/>).
        /// </summary>
        public void Note(T song)
        {
            round.Add(song);
            if (history.Count > 0 && comparer.Equals(history[^1], song)) return;
            history.Add(song);
            if (history.Count > MaxHistory) history.RemoveRange(0, history.Count - MaxHistory);
        }

        /// <summary>
        /// <paramref name="song"/> plays in place of the latest one, as when stepping back beyond the history into a list: the
        /// song left behind must not be what <see cref="Back"/> returns next.
        /// </summary>
        public void ReplaceLatest(T song)
        {
            round.Add(song);
            if (history.Count == 0) history.Add(song);
            else history[^1] = song;
        }

        /// <summary>
        /// The song to play after <paramref name="current"/>: a random one of <paramref name="songs"/> that has not played in this
        /// round, never <paramref name="current"/> while another song is listed. When every listed song has played, a new round
        /// starts with <paramref name="current"/> as its first. Null for an empty list; with only the current song listed, that
        /// song.
        /// </summary>
        public T? PickNext(IReadOnlyList<T> songs, T? current)
        {
            if (songs.Count == 0) return null;

            var pick = PickUnplayed(songs, current);
            if (pick != null) return pick;

            StartRound(current);
            return PickUnplayed(songs, current) ?? songs[0];
        }

        /// <summary>
        /// Like <see cref="PickNext"/> without starting a new round: null when every listed song other than
        /// <paramref name="current"/> has played in this one.
        /// </summary>
        public T? PickUnplayed(IReadOnlyList<T> songs, T? current)
        {
            var candidates = new List<T>(songs.Count);
            foreach (var song in songs)
            {
                if ((current == null || !comparer.Equals(song, current)) && !round.Contains(song)) candidates.Add(song);
            }

            return candidates.Count == 0 ? null : candidates[random.Next(candidates.Count)];
        }

        /// <summary>Starts a new round, with <paramref name="current"/> as its first song when there is one.</summary>
        public void StartRound(T? current)
        {
            round.Clear();
            if (current != null) round.Add(current);
        }

        /// <summary>
        /// The song played before the latest one that <paramref name="isAvailable"/> still accepts (a song may have left the
        /// library), or null when there is none. The history is cut back to the song returned, so it is the latest again and a
        /// further call goes one song further back.
        /// </summary>
        public T? Back(Func<T, bool> isAvailable)
        {
            for (int i = history.Count - 2; i >= 0; i--)
            {
                if (!isAvailable(history[i])) continue;
                var found = history[i];
                history.RemoveRange(i + 1, history.Count - i - 1);
                return found;
            }
            return null;
        }

        /// <summary>Follows songs that go by another name now; they keep their place in the history and the round.</summary>
        public void Rename(Func<T, T> renamed)
        {
            for (int i = 0; i < history.Count; i++) history[i] = renamed(history[i]);
            var heard = new List<T>(round);
            round.Clear();
            foreach (var song in heard) round.Add(renamed(song));
        }

        /// <summary>Forgets the round and the history, as when the library is replaced and every song is a new object.</summary>
        public void Clear()
        {
            round.Clear();
            history.Clear();
        }
    }
}
