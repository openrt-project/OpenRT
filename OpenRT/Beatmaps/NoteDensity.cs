using System;
using System.Collections.Generic;
using System.Threading;

namespace OpenRT.Beatmaps
{
    /// <summary>
    /// How densely a song's hardest-working chart is filled with notes over time, as bar heights from 0 to 1 for the seek bar.
    /// </summary>
    public static class NoteDensity
    {
        private const int NotesPerCancellationCheck = 4096;

        /// <summary>
        /// The difficulty with the most notes to hit (mines are not counted) among those of one song of the set, or null when
        /// it has none.
        /// </summary>
        /// <param name="songId">The song's <see cref="DifficultySong.Id"/>; empty for the set's own.</param>
        public static BeatmapDifficulty? Densest(BeatmapSet set, string songId = "")
        {
            ArgumentNullException.ThrowIfNull(set);
            BeatmapDifficulty? densest = null;
            foreach (var difficulty in set.Difficulties)
            {
                if (BeatmapSet.SongIdOf(difficulty) != songId) continue;
                if (densest == null || difficulty.NoteCount - difficulty.MineCount > densest.NoteCount - densest.MineCount)
                    densest = difficulty;
            }
            return densest;
        }

        /// <summary>
        /// Splits the song into <paramref name="bars"/> equal spans and counts the notes starting in each, scaled so the
        /// fullest bar is 1. All zeros for a chart without notes. Mines are not counted.
        /// </summary>
        /// <param name="songLengthMs">
        /// The length the bars cover, which is the music's so that they line up with the seek position; 0 or less covers up to
        /// the end of the last note.
        /// </param>
        public static float[] Of(IReadOnlyList<HitNote> notes, int bars, double songLengthMs = 0, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(notes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bars);

            var density = new float[bars];
            double span = double.IsFinite(songLengthMs) && songLengthMs > 0.0 ? songLengthMs : 0.0;
            if (span == 0.0)
            {
                foreach (var note in notes)
                    span = Math.Max(span, note.EffectiveEndTime.TotalMilliseconds);
            }

            float fullest = 0f;
            for (int i = 0; i < notes.Count; i++)
            {
                if (i % NotesPerCancellationCheck == 0) cancellationToken.ThrowIfCancellationRequested();
                var note = notes[i];
                if (note.Type == NoteType.Mine) continue;

                // A note outside the music (before its start or after its end) belongs to the nearest bar.
                double at = span > 0.0 ? note.StartTime.TotalMilliseconds / span : 0.0;
                int bar = (int)Math.Clamp(at * bars, 0.0, bars - 1);
                fullest = Math.Max(fullest, ++density[bar]);
            }

            for (int i = 0; fullest > 0f && i < bars; i++) density[i] /= fullest;
            return density;
        }
    }

    /// <summary>
    /// Computes <see cref="NoteDensity"/> synchronously and keeps the latest results. Safe to call from any thread;
    /// callers schedule background execution when needed. The arrays it returns are shared: read them, do not change them.
    /// </summary>
    public sealed class NoteDensityCache
    {
        private readonly record struct Key(BeatmapDifficulty Difficulty, int Bars, long SongLengthMs);

        private readonly int capacity;
        // Least recently used first. The capacity is small enough that a scan beats keeping an index beside it.
        private readonly List<(Key Key, float[] Density)> entries = new();

        public NoteDensityCache(int capacity = 32)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
            this.capacity = capacity;
        }

        /// <summary>
        /// Returns the cached density for the densest chart of one song of <paramref name="set"/>, or null when not yet cached
        /// (or when the song has no chart).
        /// </summary>
        public float[]? TryGet(BeatmapSet set, int bars, double songLengthMs = 0, string songId = "")
        {
            ArgumentNullException.ThrowIfNull(set);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bars);

            var difficulty = NoteDensity.Densest(set, songId);
            if (difficulty == null) return null;
            return Find(new Key(difficulty, bars, NormalizeLengthMs(songLengthMs)));
        }

        /// <summary>
        /// The density of the chart with the most notes of one song of the set (<see cref="NoteDensity.Densest"/>). Returns
        /// a cached array at once when present; otherwise invokes <paramref name="loadNotes"/> on the caller's thread to read
        /// the chart. A chart that cannot be read gives a flat line and is read again next time.
        /// </summary>
        public float[] Get(
            BeatmapSet set,
            int bars,
            Func<BeatmapDifficulty, IReadOnlyList<HitNote>?> loadNotes,
            double songLengthMs = 0,
            CancellationToken cancellationToken = default,
            string songId = "")
        {
            ArgumentNullException.ThrowIfNull(set);
            ArgumentNullException.ThrowIfNull(loadNotes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bars);
            cancellationToken.ThrowIfCancellationRequested();

            var difficulty = NoteDensity.Densest(set, songId);
            if (difficulty == null) return new float[bars];

            var key = new Key(difficulty, bars, NormalizeLengthMs(songLengthMs));
            if (Find(key) is { } cached) return cached;

            cancellationToken.ThrowIfCancellationRequested();
            var notes = loadNotes(difficulty);
            if (notes == null) return new float[bars];

            var density = NoteDensity.Of(notes, bars, key.SongLengthMs, cancellationToken);
            Store(key, density);
            return density;
        }

        private static long NormalizeLengthMs(double songLengthMs) =>
            !double.IsFinite(songLengthMs) || songLengthMs <= 0.0
                ? 0L
                : songLengthMs >= long.MaxValue ? long.MaxValue : (long)songLengthMs;

        private float[]? Find(Key key)
        {
            lock (entries)
            {
                int at = entries.FindIndex(e => e.Key == key);
                if (at < 0) return null;
                var entry = entries[at];
                entries.RemoveAt(at);
                entries.Add(entry);
                return entry.Density;
            }
        }

        private void Store(Key key, float[] density)
        {
            lock (entries)
            {
                entries.RemoveAll(e => e.Key == key);
                entries.Add((key, density));
                if (entries.Count > capacity) entries.RemoveAt(0);
            }
        }
    }
}
