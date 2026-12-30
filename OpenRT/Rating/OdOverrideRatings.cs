using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using OpenRT.Beatmaps;

namespace OpenRT.Rating
{
    /// <summary>
    /// The official star ratings of the whole library at one overall difficulty (the OD override), kept in memory only. Each value
    /// of the override gets a fresh <see cref="RatingCache"/> that never persists, so nothing of an override reaches
    /// the database, and a changed value drops the old ratings at once instead of leaving charts rated at the wrong OD on
    /// screen. The cache brings what a background pass needs: the rows in view rate first (<see cref="Prioritize"/>), rating
    /// holds during play (<see cref="Pause"/>), and a chart not rated yet reads as pending.
    /// <para>
    /// Reads are one dictionary lookup and safe on any thread. <see cref="SetOd"/>, <see cref="Pause"/> and <see cref="Resume"/>
    /// are called on the update thread; <see cref="Start"/> walks the library and is called off it.
    /// </para>
    /// </summary>
    public sealed class OdOverrideRatings : IDisposable
    {
        private readonly Func<BeatmapDifficulty, double, ChartRatings> rater;
        private readonly object gate = new();

        private RatingCache? cache;
        private double? od;
        private double activeRate = 1.0;
        private IReadOnlyList<BeatmapSet> library = Array.Empty<BeatmapSet>();
        private bool paused;
        private bool disposed;
        // The current cache was created less than SettleMs ago and is held back; Settle lets it run.
        private bool settling;
        private int generation;

        /// <summary>How long an overall difficulty must hold before the library is rated at it, in milliseconds.</summary>
        public const int SettleMs = 250;

        /// <param name="rater">How one difficulty is rated at an overall difficulty; <see cref="RatingCache.RateOfficial"/> when null. Replaceable so tests need no archives.</param>
        public OdOverrideRatings(Func<BeatmapDifficulty, double, ChartRatings>? rater = null)
        {
            this.rater = rater ?? RatingCache.RateOfficial;
        }

        /// <summary>The overall difficulty the ratings are made at, or null while there is no override.</summary>
        public double? Od
        {
            get
            {
                lock (gate) return od;
            }
        }

        /// <summary>Changes whenever ratings may have changed: a rating arrived, or the override changed.</summary>
        public int Progress => HashCode.Combine(Volatile.Read(ref generation), Volatile.Read(ref cache)?.Progress ?? 0);

        /// <summary>Whether ratings are still being worked out.</summary>
        public bool Busy => Volatile.Read(ref cache)?.Busy ?? false;

        /// <summary>
        /// Makes <paramref name="value"/> the overall difficulty to rate at, or null for none. The ratings of the old value are dropped
        /// at once. Background rating of the library (see <see cref="Start"/>) at the new value begins only after the value has held
        /// for <see cref="SettleMs"/>: a held Up or Down key changes it many times a second, and a rating pass for each would run
        /// several rating threads at once. <see cref="TryGet"/>, <see cref="Prioritize"/> and <see cref="RateNow"/> work at once.
        /// Nothing slow runs on the calling thread: an old cache is wound down on the thread pool.
        /// </summary>
        public void SetOd(double? value)
        {
            RatingCache? retired;
            RatingCache? created = null;
            int ticket;
            lock (gate)
            {
                if (disposed || od == value) return;
                od = value;
                ticket = ++generation;
                retired = cache;
                settling = false;
                if (value is double overallDifficulty)
                {
                    // An empty path is never a file, so nothing is read from the real cache file under the same keys.
                    created = new RatingCache(string.Empty, persist: false, rater: difficulty => rater(difficulty, overallDifficulty));
                    created.SetActiveRate(activeRate);
                    created.Pause();
                    settling = true;
                }
                Volatile.Write(ref cache, created);
            }

            // Disposing waits up to two seconds for a chart being rated.
            if (retired != null) Task.Run(retired.Dispose);
            if (created != null) Task.Delay(SettleMs).ContinueWith(_ => Settle(ticket), TaskScheduler.Default);
        }

        // The value held: start the pass, unless a later change, a disposal or a play has overtaken it.
        private void Settle(int ticket)
        {
            RatingCache? current;
            IReadOnlyList<BeatmapSet> sets;
            lock (gate)
            {
                if (disposed || ticket != generation || !settling) return;
                settling = false;
                current = cache;
                sets = library;
                if (!paused) current?.Resume();
            }
            // Starting stamps every archive of the library.
            if (current != null && sets.Count > 0) current.Start(sets);
        }

        /// <summary>
        /// Remembers <paramref name="sets"/> as the library and queues every difficulty of it at the current override. Walks every
        /// archive, so call it off the update thread; does nothing to the queue while there is no override.
        /// </summary>
        public void Start(IReadOnlyList<BeatmapSet> sets)
        {
            RatingCache? current;
            lock (gate)
            {
                library = sets;
                // A cache still settling is started with the library once it has.
                current = settling ? null : cache;
            }
            current?.Start(sets);
        }

        /// <summary>The ratings of <paramref name="difficulty"/> at the override when they are known (one lookup, safe on any thread).</summary>
        public bool TryGet(BeatmapDifficulty difficulty, out ChartRatings ratings)
        {
            var current = Volatile.Read(ref cache);
            if (current != null) return current.TryGet(difficulty, out ratings);
            ratings = null!;
            return false;
        }

        /// <summary>Updates the active display speed so urgent prioritization targets it.</summary>
        internal void SetActiveRate(double rate)
        {
            if (!double.IsFinite(rate) || rate <= 0.0) return;
            lock (gate)
            {
                activeRate = rate;
                cache?.SetActiveRate(rate);
            }
        }

        /// <summary>Makes <paramref name="difficulties"/> (the ones in view, nearest the middle first) the next to be rated.</summary>
        public void Prioritize(IEnumerable<BeatmapDifficulty> difficulties) => Volatile.Read(ref cache)?.Prioritize(difficulties);

        /// <summary><see cref="Prioritize"/> without waiting; false while the queue is busy.</summary>
        internal bool TryPrioritize(IEnumerable<BeatmapDifficulty> difficulties) =>
            Volatile.Read(ref cache)?.TryPrioritize(difficulties) ?? true;

        /// <summary>Rates <paramref name="difficulty"/> now on the calling thread when it has no ratings at the override yet (visual snapshots).</summary>
        public ChartRatings? RateNow(BeatmapDifficulty difficulty) => Volatile.Read(ref cache)?.RateNow(difficulty);

        /// <summary>Stops rating new charts until <see cref="Resume"/> (the game is being played), also for the caches a later override creates.</summary>
        public void Pause()
        {
            lock (gate)
            {
                paused = true;
                cache?.Pause();
            }
        }

        /// <summary>Continues rating after <see cref="Pause"/>.</summary>
        public void Resume()
        {
            lock (gate)
            {
                paused = false;
                // A cache that is still settling is let go by Settle.
                if (!settling) cache?.Resume();
            }
        }

        public void Dispose()
        {
            RatingCache? retired;
            lock (gate)
            {
                disposed = true;
                retired = cache;
                Volatile.Write(ref cache, null);
            }
            retired?.Dispose();
        }
    }
}
