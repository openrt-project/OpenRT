using System;
using System.Collections;
using System.Collections.Generic;

namespace OpenRT.Audio
{
    /// <summary>What happens when the queue and the list are played through, or the song ends.</summary>
    public enum RepeatMode
    {
        // The numbers are what the database stores.
        /// <summary>Playback stops after the last song.</summary>
        Off = 0,

        /// <summary>The list starts over.</summary>
        All = 1,

        /// <summary>A song that ends plays again.</summary>
        One = 2
    }

    /// <summary>
    /// Which song the music player plays, by set key: the current song, the songs the player queued (Up next), and the list
    /// playback goes through once Up next is empty. It holds no audio, clock or thread; the caller starts whatever song a
    /// method returns, from its beginning. Not thread-safe.
    /// </summary>
    /// <remarks>
    /// A song the library no longer lists, or that failed to play, stays where it is and is passed over, so it is still there
    /// when a reload brings it back.
    /// </remarks>
    public sealed class MusicQueue
    {
        // A song can be queued twice and places shift as songs leave, so each queued song is named by an id of its own.
        private readonly record struct Entry(long Id, string Key);

        // A live view of the queued keys, so reading Up next copies nothing.
        private sealed class QueuedKeys(List<Entry> entries) : IReadOnlyList<string>
        {
            public string this[int index] => entries[index].Key;

            public int Count => entries.Count;

            public IEnumerator<string> GetEnumerator()
            {
                foreach (var entry in entries) yield return entry.Key;
            }

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }

        private readonly Func<string, bool> isListed;
        private readonly Random random;
        private readonly ShuffleHistory<string> history;
        private readonly List<Entry> upNext = new();
        private long lastEntryId;
        private readonly HashSet<string> failed = new(StringComparer.Ordinal);
        private List<string> songs = new();
        private Dictionary<string, int> songIndex = new(StringComparer.Ordinal);
        private List<Entry>? cleared;
        // The last current song that was in the list: the list goes on from it when the current song is not in it.
        private string? anchor;
        private bool shuffle;

        /// <param name="isListed">Whether the library has the song now; asked again every time, so a reload needs no call.</param>
        /// <param name="random">Chooses the shuffled songs; tests pass a seeded one.</param>
        public MusicQueue(Func<string, bool> isListed, Random? random = null)
        {
            ArgumentNullException.ThrowIfNull(isListed);
            this.isListed = isListed;
            this.random = random ?? new Random();
            history = new ShuffleHistory<string>(this.random, StringComparer.Ordinal);
            UpNext = new QueuedKeys(upNext);
        }

        /// <summary>The song playing or paused, or null before any. It can be one that cannot be played.</summary>
        public string? Current { get; private set; }

        /// <summary>The queued songs in the order they play. This is a live view, so reading it copies nothing.</summary>
        public IReadOnlyList<string> UpNext { get; }

        public RepeatMode Repeat { get; set; } = RepeatMode.All;

        /// <summary>
        /// Whether songs of the list are picked at random, each once before any again. Up next keeps its own order either way.
        /// </summary>
        public bool Shuffle
        {
            get => shuffle;
            set
            {
                if (value && !shuffle) history.StartRound(Current);
                shuffle = value;
            }
        }

        /// <summary>
        /// Names the queued song at <paramref name="index"/> for as long as it stays in Up next, through moves and an undone
        /// clear. Never 0.
        /// </summary>
        public long EntryId(int index) => upNext[index].Id;

        /// <summary>Where the queued song named <paramref name="entryId"/> is in Up next now, or -1 when it has left.</summary>
        public int IndexOfEntry(long entryId)
        {
            for (int i = 0; i < upNext.Count; i++)
            {
                if (upNext[i].Id == entryId) return i;
            }
            return -1;
        }

        /// <summary>
        /// Whether, without repeat, the list has nothing left for after the current song: no song that can be played follows
        /// it in the list's order, or with shuffle on every other one has been heard this round. Up next is not counted.
        /// </summary>
        public bool ListEndsHere => Repeat == RepeatMode.Off && (shuffle ? !HasUnheard(Current) : PickFollowing() == null);

        /// <summary>Whether <see cref="UndoClear"/> has something to bring back.</summary>
        public bool CanUndoClear => cleared != null;

        /// <summary>Whether the song failed to play and is passed over until it is picked again or the library reloads.</summary>
        public bool HasFailed(string key) => failed.Contains(key);

        /// <summary>
        /// Sets the list playback goes through once Up next is empty, in its order. When the song it was at is gone from the
        /// new list, it goes on after the nearest song before it that is still there.
        /// </summary>
        public void SetSongs(IReadOnlyList<string> list)
        {
            ArgumentNullException.ThrowIfNull(list);
            var next = new List<string>(list.Count);
            var index = new Dictionary<string, int>(list.Count, StringComparer.Ordinal);
            foreach (string key in list)
            {
                if (index.TryAdd(key, next.Count)) next.Add(key);
            }

            if (Current != null && index.ContainsKey(Current))
            {
                anchor = Current;
            }
            else if (anchor != null && !index.ContainsKey(anchor))
            {
                string? before = null;
                if (songIndex.TryGetValue(anchor, out int at))
                {
                    for (int i = at - 1; i >= 0 && before == null; i--)
                    {
                        if (index.ContainsKey(songs[i])) before = songs[i];
                    }
                }
                anchor = before;
            }

            songs = next;
            songIndex = index;
        }

        /// <summary>The player picked <paramref name="key"/>: it becomes the current song. Up next is left alone.</summary>
        public void Play(string key)
        {
            ArgumentException.ThrowIfNullOrEmpty(key);
            failed.Remove(key);
            // With every listed song heard, a shuffle would stop right after this one; the pick starts a new round.
            if (shuffle && !HasUnheard(key)) history.StartRound(key);
            MakeCurrent(key);
        }

        /// <summary>Puts the song at the end of Up next. A song can be queued more than once.</summary>
        public void Add(string key)
        {
            ArgumentException.ThrowIfNullOrEmpty(key);
            upNext.Add(NewEntry(key));
        }

        private Entry NewEntry(string key) => new(++lastEntryId, key);

        /// <summary>Removes the queued song at <paramref name="index"/>; false when there is none.</summary>
        public bool RemoveAt(int index)
        {
            if (index < 0 || index >= upNext.Count) return false;
            upNext.RemoveAt(index);
            return true;
        }

        /// <summary>Moves the queued song at <paramref name="from"/> so that it ends up at <paramref name="to"/>.</summary>
        public bool Move(int from, int to)
        {
            if (from < 0 || from >= upNext.Count || to < 0 || to >= upNext.Count) return false;
            var entry = upNext[from];
            upNext.RemoveAt(from);
            upNext.Insert(to, entry);
            return true;
        }

        /// <summary>Empties Up next, keeping what was in it for <see cref="UndoClear"/>; false when it is empty already.</summary>
        public bool Clear()
        {
            if (upNext.Count == 0) return false;
            cleared = new List<Entry>(upNext);
            upNext.Clear();
            return true;
        }

        /// <summary>Puts the cleared songs back, ahead of any queued since; false when there is nothing to bring back.</summary>
        public bool UndoClear()
        {
            if (cleared == null) return false;
            upNext.InsertRange(0, cleared);
            cleared = null;
            return true;
        }

        /// <summary>
        /// Turns shuffle on and queues every song of <paramref name="list"/> but the current one in a random order, in place of
        /// Up next; <see cref="UndoClear"/> brings the replaced songs back, and has nothing to bring back when Up next was
        /// empty. The current song is not changed.
        /// </summary>
        public void ShuffleAll(IReadOnlyList<string> list)
        {
            SetSongs(list);
            var order = new List<string>(songs.Count);
            foreach (string key in songs)
            {
                if (key != Current && CanPlay(key)) order.Add(key);
            }
            for (int i = order.Count - 1; i > 0; i--)
            {
                int other = random.Next(i + 1);
                (order[i], order[other]) = (order[other], order[i]);
            }

            shuffle = true;
            history.StartRound(Current);
            // An older clear is forgotten even with nothing to replace: undoing this must not bring back unrelated songs.
            cleared = upNext.Count > 0 ? new List<Entry>(upNext) : null;
            upNext.Clear();
            foreach (string key in order) upNext.Add(NewEntry(key));
        }

        /// <summary>
        /// The next button. The song it goes to, which is the current one only when the list has no other; null when there is
        /// nothing to go to, which leaves the current song as it is.
        /// </summary>
        public string? Next() => Advance(ended: false);

        /// <summary>The current song played to its end. The song to start, or null when playback stops.</summary>
        public string? SongEnded() => Advance(ended: true);

        /// <summary>
        /// The current song cannot be played. It is marked and the next one returned; null when no song is left to try, so a
        /// library of broken songs is gone through once and no more.
        /// </summary>
        public string? SongFailed()
        {
            if (Current == null) return null;
            failed.Add(Current);
            return Advance(ended: false);
        }

        /// <summary>
        /// The previous button: within <see cref="MusicTiming.RestartAfterPlayedMs"/> of the start the song played before,
        /// later the current song again. Null without a current song.
        /// </summary>
        /// <param name="positionMs">The position in the current song.</param>
        public string? Previous(double positionMs)
        {
            if (Current == null) return null;
            if (MusicTiming.PreviousRestartsSong((long)positionMs)) return Current;

            string current = Current;
            string? back = history.Back(key => key != current && CanPlay(key));
            if (back != null)
            {
                MakeCurrent(back);
                return back;
            }

            // Nothing was heard before this song. In list order there is still a song above it.
            if (!shuffle && songIndex.TryGetValue(current, out int at))
            {
                for (int step = 1; step < songs.Count; step++)
                {
                    int i = at - step;
                    if (i < 0)
                    {
                        if (Repeat != RepeatMode.All) break;
                        i += songs.Count;
                    }
                    if (!CanPlay(songs[i])) continue;
                    history.ReplaceLatest(songs[i]);
                    MakeCurrent(songs[i]);
                    return songs[i];
                }
            }
            return current;
        }

        /// <summary>
        /// Takes over a saved player: the current song and Up next. Set <see cref="Shuffle"/>, <see cref="Repeat"/> and the list
        /// as well; songs the library has not listed yet are kept.
        /// </summary>
        public void Restore(string? current, IEnumerable<string> queued)
        {
            ArgumentNullException.ThrowIfNull(queued);
            upNext.Clear();
            foreach (string key in queued) upNext.Add(NewEntry(key));
            cleared = null;
            failed.Clear();
            history.Clear();
            Current = null;
            anchor = null;
            if (!string.IsNullOrEmpty(current)) MakeCurrent(current);
        }

        /// <summary>
        /// Follows songs whose key changed (<see cref="OpenRT.Storage.MusicStore.FollowRenames"/>): they keep their place in
        /// the list, Up next, the history and the shuffle round. Call it before <see cref="SetSongs"/> gets the reloaded list.
        /// </summary>
        public void Rename(IReadOnlyDictionary<string, string> renames)
        {
            ArgumentNullException.ThrowIfNull(renames);
            if (renames.Count == 0) return;

            string Renamed(string key) => renames.TryGetValue(key, out string? to) ? to : key;
            for (int i = 0; i < upNext.Count; i++) upNext[i] = upNext[i] with { Key = Renamed(upNext[i].Key) };
            for (int i = 0; cleared != null && i < cleared.Count; i++) cleared[i] = cleared[i] with { Key = Renamed(cleared[i].Key) };
            history.Rename(Renamed);
            if (Current != null) Current = Renamed(Current);
            if (anchor != null) anchor = Renamed(anchor);
            SetSongs(songs.ConvertAll(Renamed));
        }

        /// <summary>The library was read again: songs that failed to play get another try.</summary>
        public void LibraryChanged() => failed.Clear();

        private bool CanPlay(string key) => !failed.Contains(key) && isListed(key);

        // Stops at the first one and builds nothing, since the music screen asks this each time it publishes.
        private bool HasUnheard(string? current)
        {
            foreach (string key in songs)
            {
                if (key != current && !history.HasPlayed(key) && CanPlay(key)) return true;
            }
            return false;
        }

        private List<string> Playable()
        {
            var playable = new List<string>(songs.Count);
            foreach (string key in songs)
            {
                if (CanPlay(key)) playable.Add(key);
            }
            return playable;
        }

        private void MakeCurrent(string key)
        {
            Current = key;
            history.Note(key);
            if (songIndex.ContainsKey(key)) anchor = key;
        }

        private string? Advance(bool ended)
        {
            if (ended && Repeat == RepeatMode.One && Current != null && CanPlay(Current)) return Current;

            for (int i = 0; i < upNext.Count; i++)
            {
                string queued = upNext[i].Key;
                if (!CanPlay(queued)) continue;
                upNext.RemoveAt(i);
                MakeCurrent(queued);
                return queued;
            }

            string? next = shuffle ? PickShuffled() : PickFollowing();
            if (next != null) MakeCurrent(next);
            return next;
        }

        private string? PickShuffled()
        {
            var playable = Playable();
            return history.PickUnplayed(playable, Current)
                ?? (Repeat == RepeatMode.All ? history.PickNext(playable, Current) : null);
        }

        private string? PickFollowing()
        {
            int start = anchor != null && songIndex.TryGetValue(anchor, out int at) ? at + 1 : 0;
            for (int step = 0; step < songs.Count; step++)
            {
                int i = start + step;
                if (i >= songs.Count)
                {
                    if (Repeat != RepeatMode.All) return null;
                    i -= songs.Count;
                }
                if (CanPlay(songs[i])) return songs[i];
            }
            return null;
        }
    }
}
