using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.Data.Sqlite;
using Newtonsoft.Json;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Rating.Official;
using OpenRT.Storage;

namespace OpenRT.Rating
{
    /// <summary>
    /// Ratings for the chart library, worked out in the background and kept in a cache file: Rhythm Rating and the
    /// official star rating at each rate in <see cref="Rates"/> for each difficulty. Ratings belong to a chart's notes
    /// (see <see cref="KeyOf"/>) and stay while its song is away; a difficulty without a chart identity is rated again when
    /// its archive or folder changes. The whole file is discarded when the RR model, the calculator
    /// (<see cref="RhythmRating.Version"/>), the official formula version or the rate list changes. Rating one chart
    /// takes a fraction of a second on the one <see cref="DefaultWorkers"/> thread, so a first pass over a large library can
    /// take hours; the difficulties in view jump the queue, and <see cref="Pause"/> holds it during play. Every read is one
    /// dictionary lookup and safe on any thread, so the frame threads never wait.
    /// </summary>
    public sealed class RatingCache : IDisposable
    {
        private const int FileVersion = 6;
        private const double InputTolerance = 1e-6;
        private const int SaveEvery = 200;
        private const int StoreSaveEvery = 64;
        private static readonly TimeSpan JoinTimeout = TimeSpan.FromSeconds(2);
        private static readonly JsonSerializer Serializer = new();

        /// <summary>
        /// Rating threads when none is asked for. Rating allocates heavily, and each collection stops the frame threads too, so
        /// the song select's frame time under a first pass grows with every thread added; one thread keeps it close to its
        /// idle value at the price of a longer first pass. Thread priority does not help: it may have no effect on Linux.
        /// </summary>
        public const int DefaultWorkers = 1;

        /// <summary>The most difficulties kept ahead of the queue; the nearest to the middle of the list come first.</summary>
        public const int MaxUrgent = 64;

        /// <summary>
        /// The playback rates every difficulty is rated at, ascending: half time, normal speed and double time. A later rate
        /// grid only lengthens this list; <see cref="ChartRatings.RatingAt"/> looks values up by rate.
        /// </summary>
        public static IReadOnlyList<double> Rates { get; } = new[] { RhythmRating.HalfTimeRate, 1.0, RhythmRating.DoubleTimeRate };

        private sealed class CacheFile
        {
            [JsonProperty("version")] public int Version { get; set; }
            [JsonProperty("model")] public string Model { get; set; } = "";
            [JsonProperty("official")] public string Official { get; set; } = "";
            [JsonProperty("rates")] public List<double> RateList { get; set; } = new();
            [JsonProperty("entries")] public IDictionary<string, ChartRatings> Entries { get; set; } = new Dictionary<string, ChartRatings>();
        }

        private readonly string? path;
        private readonly RatingStore? store;
        private readonly string modelFingerprint;
        private readonly int workerCount;
        private readonly bool persist;
        private readonly RatingCalculatorRegistry calculators;
        private readonly Func<BeatmapDifficulty, ChartRatings> rater;
        private readonly ConcurrentDictionary<string, ChartRatings> entries = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, RatingScope> entryScopes = new(StringComparer.Ordinal);
        private readonly CancellationTokenSource stop = new();
        private readonly object saveLock = new();
        private readonly object startLock = new();
        private readonly object dirtyLock = new();
        private readonly Dictionary<string, RatingScope> dirtyUpserts = new(StringComparer.Ordinal);
        private readonly HashSet<(string Key, RatingScope Scope)> dirtyRemovals = new();

        // gate guards the queue, the urgent list, the keys being rated and the worker list. A worker leaves the list inside
        // the same critical section that finds nothing to do, so a difficulty queued right after is never left without one.
        private readonly object gate = new();
        private readonly Queue<BeatmapDifficulty> queue = new();
        private readonly List<BeatmapDifficulty> urgent = new();
        private readonly HashSet<string> inFlightKeys = new(StringComparer.Ordinal);
        private readonly Dictionary<string, (long Length, long Ticks, int Generation)> inFlightStamps = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> keyGenerations = new(StringComparer.Ordinal);
        private readonly Dictionary<string, BeatmapDifficulty> staleRetries = new(StringComparer.Ordinal);
        private readonly List<Thread> workers = new();
        private HashSet<string>? activeWantedKeys;

        private bool paused;
        private int sinceSave;
        private int pending;
        private int flushing;
        private int computed;
        private int progress;

        /// <summary>Difficulties still waiting in the queue.</summary>
        public int Pending => Volatile.Read(ref pending);

        /// <summary>Difficulties rated by the background threads since the cache was opened.</summary>
        public int Computed => Volatile.Read(ref computed);

        /// <summary>Counts every rating stored since the cache was opened; a changed value means new ratings can be shown.</summary>
        public int Progress => Volatile.Read(ref progress);

        /// <summary>
        /// Whether ratings are still being worked out (queued, jumped ahead or in progress) or a rating thread has yet to save them.
        /// Waits for the lock the rating threads hold while they look at an archive's size and date, so not for the draw or update
        /// thread.
        /// </summary>
        public bool Busy
        {
            get
            {
                lock (gate) return !Drained || Volatile.Read(ref flushing) > 0;
            }
        }

        // Called with gate held.
        private bool Drained => queue.Count == 0 && urgent.Count == 0 && inFlightKeys.Count == 0;

        /// <param name="path">The cache file; none when empty.</param>
        /// <param name="modelPath">The RR model file whose content keys the cache; the shipped model when null.</param>
        /// <param name="workers">Rating threads; <see cref="DefaultWorkers"/> when 0.</param>
        /// <param name="persist">False to read the cache file but never write it (visual snapshots leave the data folder as it is).</param>
        /// <param name="rater">How one difficulty is rated; <see cref="Rate"/> when null. Replaceable so tests need no archives.</param>
        public RatingCache(
            string path,
            string? modelPath = null,
            int workers = 0,
            bool persist = true,
            Func<BeatmapDifficulty, ChartRatings>? rater = null,
            RatingCalculatorRegistry? calculators = null)
        {
            this.path = path;
            this.persist = persist;
            this.calculators = calculators ?? RatingCalculatorRegistry.Default;
            this.rater = rater ?? (difficulty => Rate(difficulty, this.calculators));
            modelFingerprint = Fingerprint(modelPath ?? RhythmRatingModel.DefaultPath);
            workerCount = workers > 0 ? workers : DefaultWorkers;
            Load();
        }

        /// <param name="store">SQLite-backed rating store.</param>
        /// <param name="modelPath">The RR model file whose content keys the cache; the shipped model when null.</param>
        /// <param name="workers">Rating threads; <see cref="DefaultWorkers"/> when 0.</param>
        /// <param name="persist">False to read ratings without writing changes back to the store.</param>
        /// <param name="rater">How one difficulty is rated; <see cref="Rate(BeatmapDifficulty)"/> when null. Replaceable so tests need no archives.</param>
        /// <param name="calculators">Optional calculator registry for non-Typing modes; <see cref="RatingCalculatorRegistry.Default"/> when null.</param>
        public RatingCache(
            RatingStore store,
            string? modelPath = null,
            int workers = 0,
            bool persist = true,
            Func<BeatmapDifficulty, ChartRatings>? rater = null,
            RatingCalculatorRegistry? calculators = null)
        {
            ArgumentNullException.ThrowIfNull(store);
            this.store = store;
            this.persist = persist;
            this.calculators = calculators ?? RatingCalculatorRegistry.Default;
            this.rater = rater ?? (difficulty => Rate(difficulty, this.calculators));
            modelFingerprint = Fingerprint(modelPath ?? RhythmRatingModel.DefaultPath);
            workerCount = workers > 0 ? workers : DefaultWorkers;
            Load();
        }

        /// <summary>
        /// The key of a difficulty's ratings, wherever the song lies: its chart identity with <see cref="RatingHash"/>, which
        /// tells apart the ratings of charts that have the same notes but another overall difficulty, tempo or layout. A
        /// difficulty without an identity has <see cref="PlaceKeyOf"/>.
        /// </summary>
        public static string KeyOf(BeatmapDifficulty difficulty) =>
            string.IsNullOrEmpty(difficulty.ChartHash) ? PlaceKeyOf(difficulty) : KeyOf(difficulty.ChartHash, difficulty.RatingHash);

        internal static string KeyOf(string chartHash, string ratingHash) =>
            string.IsNullOrEmpty(ratingHash) ? chartHash : $"{chartHash}:{ratingHash}";

        /// <summary>The place of a difficulty's song and its entry in it.</summary>
        internal static string PlaceKeyOf(BeatmapDifficulty difficulty) =>
            $"{difficulty.ParentSet?.Place}|{difficulty.EntryName ?? difficulty.Name}";

        /// <summary>The ratings of <paramref name="difficulty"/> when they are known (cheap: one lookup, safe on any thread).</summary>
        public bool TryGet(BeatmapDifficulty difficulty, out ChartRatings ratings)
        {
            if (entries.TryGetValue(KeyOf(difficulty), out ratings!) && InputsMatch(ratings, difficulty))
                return true;
            // A rating of a file that was replaced since it was listed is kept by the place alone (KeyFor).
            if (!string.IsNullOrEmpty(difficulty.ChartHash)
                && entries.TryGetValue(PlaceKeyOf(difficulty), out ratings!)
                && InputsMatch(ratings, difficulty))
            {
                return true;
            }
            ratings = null!;
            return false;
        }

        /// <summary>
        /// The ratings of <paramref name="difficulty"/> at <paramref name="rate"/>; null while it is not rated, when the chart
        /// could not be rated, or when <paramref name="rate"/> is not one of <see cref="Rates"/>.
        /// </summary>
        public RateRating? RatingAt(BeatmapDifficulty difficulty, double rate) =>
            TryGet(difficulty, out var ratings) ? ratings.RatingAt(rate) : null;

        /// <summary>
        /// Cached skillset ratings for <paramref name="difficulty"/> at <paramref name="rate"/>, or null while unrated,
        /// failed, or when the calculator produces no skillset breakdown.
        /// </summary>
        public SkillsetRatings? TryGetSkillsets(BeatmapDifficulty difficulty, double rate) =>
            RatingAt(difficulty, rate)?.Skillsets;

        /// <summary>
        /// Starts rating every difficulty of <paramref name="sets"/> that has no ratings, replacing what an earlier call left
        /// waiting. Ratings kept by the place of a difficulty that now has a chart identity move to it. Ratings of songs that
        /// are not in <paramref name="sets"/> stay. Call again after the library is reloaded.
        /// </summary>
        public void Start(IEnumerable<BeatmapSet> sets)
        {
            // Two overlapping calls (a reload during a reload) would each replace the queue with a list built from entries the
            // other is still changing.
            lock (startLock)
            {
                var wanted = new HashSet<string>(StringComparer.Ordinal);
                var wantedStamps = new Dictionary<string, (long Length, long Ticks, BeatmapDifficulty Difficulty)>(StringComparer.Ordinal);
                var candidates = new List<(string Key, long Length, long Ticks, BeatmapDifficulty Difficulty)>();
                // Copies of one chart share a key; a failed rating holds while the files of any of them are the ones it saw.
                var stamps = new HashSet<(string Key, long Length, long Ticks)>();
                foreach (var set in sets)
                {
                    var (length, ticks) = Stamp(set);
                    foreach (var difficulty in set.Difficulties)
                    {
                        string key = KeyOf(difficulty);
                        wanted.Add(key);
                        wanted.Add(PlaceKeyOf(difficulty));
                        wantedStamps[key] = (length, ticks, difficulty);
                        candidates.Add((key, length, ticks, difficulty));
                        stamps.Add((key, length, ticks));
                    }
                }
                if (candidates.Count == 0) return;

                bool canSaveNow;
                lock (gate)
                {
                    activeWantedKeys = wanted;
                    var todo = new List<BeatmapDifficulty>();
                    var queued = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var (key, length, ticks, difficulty) in candidates)
                    {
                        var scope = ScopeOf(difficulty);
                        string place = PlaceKeyOf(difficulty);
                        bool identified = key != place;
                        if (entries.TryGetValue(key, out var known))
                        {
                            bool stampHolds = !identified ? known.Length == length && known.WriteTicks == ticks
                                : !known.Failed || stamps.Contains((key, known.Length, known.WriteTicks));
                            if (stampHolds && Fits(key, known, scope, difficulty))
                            {
                                if (identified && entries.TryGetValue(place, out var left)) Forget(place, left, scope);
                                continue;
                            }
                            Forget(key, known, scope);
                        }
                        if (identified && entries.TryGetValue(place, out var earlier))
                        {
                            // The list can be older than the file; the place then holds a rating of notes the listed identity
                            // does not name.
                            bool holds = (difficulty.ParentSet?.ListedFile ?? (length, ticks)) == (length, ticks)
                                && earlier.Length == length && earlier.WriteTicks == ticks && Fits(place, earlier, scope, difficulty);
                            Forget(place, earlier, scope);
                            if (holds)
                            {
                                Keep(key, earlier, scope);
                                continue;
                            }
                        }
                        if (queued.Add(key)) todo.Add(difficulty);
                    }

                    foreach (var inFlightKey in inFlightKeys)
                    {
                        if (!wantedStamps.TryGetValue(inFlightKey, out var target))
                        {
                            if (wanted.Contains(inFlightKey)) continue;
                            keyGenerations[inFlightKey] = keyGenerations.GetValueOrDefault(inFlightKey) + 1;
                            staleRetries.Remove(inFlightKey);
                            continue;
                        }
                        // A chart identity names the notes, so only a rating kept by place can be of changed files.
                        if (inFlightKey == PlaceKeyOf(target.Difficulty) && inFlightStamps.TryGetValue(inFlightKey, out var currentStamp))
                        {
                            if (currentStamp.Length != target.Length || currentStamp.Ticks != target.Ticks)
                                keyGenerations[inFlightKey] = keyGenerations.GetValueOrDefault(inFlightKey) + 1;

                            // A key removed and re-added while still in flight already has a bumped generation;
                            // queue a retry so the discarded in-flight result never leaves the key unrated.
                            if (keyGenerations.GetValueOrDefault(inFlightKey) != currentStamp.Generation)
                                staleRetries[inFlightKey] = target.Difficulty;
                        }
                    }

                    queue.Clear();
                    // The urgent list belongs to the view and outlives a restart: Prioritize may already have sent the new
                    // library's rows, and it sends them again only when the view changes. Only difficulties that left the
                    // library go.
                    urgent.RemoveAll(difficulty => !Wanted(difficulty, wanted));
                    foreach (var difficulty in todo) queue.Enqueue(difficulty);
                    pending = queue.Count;
                    EnsureWorkers();
                    canSaveNow = todo.Count == 0 && inFlightKeys.Count == 0 && !paused;
                }
                if (canSaveNow) SaveIfChanged();
            }
        }

        private static bool Wanted(BeatmapDifficulty difficulty, HashSet<string> wanted) =>
            wanted.Contains(KeyOf(difficulty)) || wanted.Contains(PlaceKeyOf(difficulty));

        internal static double? InputOdOf(BeatmapDifficulty difficulty) =>
            double.IsFinite(difficulty.OverallDifficulty) ? difficulty.OverallDifficulty : null;

        private static IReadOnlyList<TimingPoint>? ChartTimingOf(BeatmapDifficulty difficulty) =>
            difficulty.ChartTimingPoints is { Count: > 0 } chartPoints
                ? chartPoints
                : difficulty.TimingPoints is { Count: > 0 } diffPoints
                    ? diffPoints
                    : null;

        private static double? FirstFiniteTimingBpm(IReadOnlyList<TimingPoint> points)
        {
            List<SnapTimingPoint> sorted = Snaps.TimingFromPoints(points);
            if (sorted.Count == 0)
                return null;
            for (int i = 0; i < sorted.Count; i++)
            {
                if (!double.IsFinite(sorted[i].TimeSeconds) || !double.IsFinite(sorted[i].Bpm))
                    return null;
            }
            return sorted[0].Bpm;
        }

        internal static double? InputTempoOf(BeatmapDifficulty difficulty, BeatmapSet? set = null)
        {
            BeatmapMeta? meta = (set ?? difficulty.ParentSet)?.Meta;
            if (meta != null)
            {
                if (!double.IsFinite(meta.Bpm))
                    return null;
                if (meta.TimingPoints is { Count: > 0 } metaPoints)
                    return FirstFiniteTimingBpm(metaPoints);
                return meta.Bpm > 0.0 ? meta.Bpm : 120.0;
            }

            IReadOnlyList<TimingPoint>? chartPoints = ChartTimingOf(difficulty);
            if (chartPoints != null)
                return FirstFiniteTimingBpm(chartPoints);
            return 0.0;
        }

        internal static string InputTimingHashOf(BeatmapDifficulty difficulty, BeatmapSet? set = null)
        {
            BeatmapMeta? meta = (set ?? difficulty.ParentSet)?.Meta;
            if (meta != null)
                return RatingHash.TimingOf(meta);

            IReadOnlyList<TimingPoint>? chartPoints = ChartTimingOf(difficulty);
            if (chartPoints != null)
                return RatingHash.TimingOf(chartPoints);
            return RatingHash.TimingOf(Array.Empty<TimingPoint>());
        }

        private static bool InputsMatch(ChartRatings known, BeatmapDifficulty difficulty)
        {
            if (known.Failed) return true;
            if (known.OverallDifficulty is not double storedOd || !double.IsFinite(storedOd)
                || InputOdOf(difficulty) is not double expectedOd
                || !(Math.Abs(storedOd - expectedOd) <= InputTolerance))
            {
                return false;
            }
            if (known.TempoBpm is not double storedBpm || !double.IsFinite(storedBpm)
                || InputTempoOf(difficulty) is not double expectedBpm
                || !(Math.Abs(storedBpm - expectedBpm) <= InputTolerance))
            {
                return false;
            }
            if (string.IsNullOrEmpty(known.TimingHash))
                return false;
            string expectedTiming = InputTimingHashOf(difficulty);
            if (string.IsNullOrEmpty(expectedTiming)
                || !string.Equals(known.TimingHash, expectedTiming, StringComparison.Ordinal))
            {
                return false;
            }
            return true;
        }

        private static bool CoversRates(ChartRatings known)
        {
            if (known.Failed) return true;
            if (known.At == null || known.At.Count != Rates.Count) return false;
            for (int i = 0; i < Rates.Count; i++)
            {
                if (known.RatingAt(Rates[i]) == null) return false;
            }
            return true;
        }

        // The importer can read an unchanged file differently, and OD, tempo, playback rates or calculator versions may
        // differ from the cached row, so all stored inputs must match the chart.
        private bool Fits(string key, ChartRatings known, RatingScope scope, BeatmapDifficulty difficulty)
        {
            if (entryScopes.TryGetValue(key, out var knownScope) && knownScope != scope)
                return false;
            if (!string.IsNullOrEmpty(known.ChartHash) && !string.IsNullOrEmpty(difficulty.ChartHash)
                && !string.Equals(known.ChartHash, difficulty.ChartHash, StringComparison.Ordinal))
            {
                return false;
            }
            return InputsMatch(known, difficulty) && CoversRates(known);
        }

        // Called with gate held.
        private void Forget(string key, ChartRatings known, RatingScope scope)
        {
            if (!entries.TryRemove(KeyValuePair.Create(key, known))) return;
            var kept = entryScopes.TryRemove(key, out var knownScope) ? knownScope : scope;
            keyGenerations[key] = keyGenerations.GetValueOrDefault(key) + 1;
            MarkRemoved(key, kept);
            Interlocked.Increment(ref sinceSave);
        }

        // Called with gate held.
        private void Keep(string key, ChartRatings ratings, RatingScope scope)
        {
            entries[key] = ratings;
            entryScopes[key] = scope;
            MarkUpserted(key, scope);
            Interlocked.Increment(ref sinceSave);
        }

        // A rating of notes that may not be the listed chart's belongs to the place only, and the next Start replaces it:
        // notes or rating inputs other than the listed ones, or an archive that is no longer the file that was listed.
        // Call it after the read, so that a file replaced while it was read counts too.
        private static string KeyFor(BeatmapDifficulty difficulty, string key, ChartRatings ratings)
        {
            bool otherNotes = !string.IsNullOrEmpty(ratings.ChartHash) && !string.IsNullOrEmpty(difficulty.ChartHash)
                && (!string.Equals(ratings.ChartHash, difficulty.ChartHash, StringComparison.Ordinal)
                    || (ratings.RatingHash.Length > 0 && !string.Equals(ratings.RatingHash, difficulty.RatingHash, StringComparison.Ordinal)));
            var set = difficulty.ParentSet;
            bool otherFile = set?.ListedFile is { } listed && listed != Stamp(set);
            return otherNotes || otherFile ? PlaceKeyOf(difficulty) : key;
        }

        /// <summary>
        /// Makes <paramref name="difficulties"/> (the ones in view, nearest the middle first) the next to be rated, in place
        /// of an earlier call's. Those that already have ratings are left out and at most <see cref="MaxUrgent"/> are kept,
        /// so calling it as the list scrolls never grows anything. A chart the library did not have at the last
        /// <see cref="Start"/>, such as one of a scan that still runs, is rated and kept like any other.
        /// </summary>
        public void Prioritize(IEnumerable<BeatmapDifficulty> difficulties)
        {
            var wanted = Unrated(difficulties);
            lock (gate) Urge(wanted);
        }

        /// <summary>
        /// <see cref="Prioritize"/> without waiting: false, and nothing changed, while the queue is busy, as while it is
        /// rebuilt for a large library.
        /// </summary>
        internal bool TryPrioritize(IEnumerable<BeatmapDifficulty> difficulties)
        {
            var wanted = Unrated(difficulties);
            if (!Monitor.TryEnter(gate)) return false;
            try
            {
                Urge(wanted);
            }
            finally
            {
                Monitor.Exit(gate);
            }
            return true;
        }

        private List<BeatmapDifficulty> Unrated(IEnumerable<BeatmapDifficulty> difficulties)
        {
            var wanted = new List<BeatmapDifficulty>();
            foreach (var difficulty in difficulties)
            {
                if (wanted.Count >= MaxUrgent) break;
                if (!TryGet(difficulty, out _)) wanted.Add(difficulty);
            }
            return wanted;
        }

        // Called with gate held.
        private void Urge(List<BeatmapDifficulty> wanted)
        {
            urgent.Clear();
            urgent.AddRange(wanted);
            foreach (var difficulty in wanted)
            {
                activeWantedKeys?.Add(KeyOf(difficulty));
                activeWantedKeys?.Add(PlaceKeyOf(difficulty));
            }
            EnsureWorkers();
        }

        /// <summary>
        /// Rates one difficulty now on the calling thread. A chart that cannot be read comes back <see cref="ChartRatings.Failed"/>;
        /// when only the official calculation fails, the star ratings are null and the Rhythm Ratings are kept.
        /// VSRG charts compute through <see cref="RatingCalculatorRegistry.Default"/>.
        /// </summary>
        public static ChartRatings Rate(BeatmapDifficulty difficulty) =>
            Rate(difficulty, RatingCalculatorRegistry.Default);

        /// <summary>
        /// Rates one difficulty now on the calling thread using <paramref name="calculators"/> for non-Typing modes.
        /// </summary>
        public static ChartRatings Rate(BeatmapDifficulty difficulty, RatingCalculatorRegistry calculators)
        {
            ArgumentNullException.ThrowIfNull(difficulty);
            ArgumentNullException.ThrowIfNull(calculators);

            var set = difficulty.ParentSet;
            var (length, ticks) = set == null ? (0L, 0L) : Stamp(set);
            var full = RtmParser.ReadDetached(difficulty);

            if (difficulty.Mode != GameMode.Typing)
            {
                if (full == null)
                    return new ChartRatings { Length = length, WriteTicks = ticks, Failed = true };

                var calculator = calculators.Resolve(difficulty.Mode, difficulty.KeyCount);
                if (calculator == null)
                    return new ChartRatings { Length = length, WriteTicks = ticks, Failed = true };

                string chartHash = !string.IsNullOrEmpty(full.ChartHash) ? full.ChartHash : (difficulty.ChartHash ?? "");
                string ratingHash = !string.IsNullOrEmpty(full.ChartHash) ? full.RatingHash : difficulty.RatingHash;
                var vsrgRatings = new ChartRatings
                {
                    Length = length,
                    WriteTicks = ticks,
                    ChartHash = chartHash,
                    RatingHash = ratingHash,
                    OverallDifficulty = InputOdOf(full),
                    TempoBpm = InputTempoOf(full, set),
                    TimingHash = InputTimingHashOf(full, set)
                };
                if (calculator is ISkillsetRatingCalculator skillsetCalculator)
                {
                    for (int i = 0; i < Rates.Count; i++)
                    {
                        double rate = Rates[i];
                        var breakdown = skillsetCalculator.CalculateBreakdown(full, rate);
                        bool rated = double.IsFinite(breakdown.Overall) && breakdown.Overall > 0.0;
                        vsrgRatings.At.Add(new RateRating
                        {
                            Rate = rate,
                            RrStatus = rated ? RatingStatus.Rated : RatingStatus.Unrated,
                            Rr = rated ? breakdown.Overall : null,
                            Sr = rated ? breakdown.Overall : null,
                            Skillsets = rated ? breakdown.Skillsets : null
                        });
                    }
                    return vsrgRatings;
                }

                for (int i = 0; i < Rates.Count; i++)
                {
                    double rate = Rates[i];
                    var computedResult = calculator.Calculate(full, rate);
                    bool rated = double.IsFinite(computedResult.Overall) && computedResult.Overall > 0.0;
                    vsrgRatings.At.Add(new RateRating
                    {
                        Rate = rate,
                        RrStatus = rated ? RatingStatus.Rated : RatingStatus.Unrated,
                        Rr = rated ? computedResult.Overall : null,
                        Sr = rated ? computedResult.Overall : null
                    });
                }
                return vsrgRatings;
            }

            if (set == null || full == null) return new ChartRatings { Length = length, WriteTicks = ticks, Failed = true };

            var results = RhythmRating.RateAt(set, full, Rates);
            var ratings = new ChartRatings
            {
                Length = length,
                WriteTicks = ticks,
                ChartHash = full.ChartHash,
                RatingHash = full.RatingHash,
                OverallDifficulty = InputOdOf(full),
                TempoBpm = InputTempoOf(full, set),
                TimingHash = InputTimingHashOf(full, set)
            };
            bool loggedFailure = false;
            for (int i = 0; i < Rates.Count; i++)
            {
                double rate = Rates[i];
                var result = results[i];
                if (result.Status == RatingStatus.Failed && !loggedFailure)
                {
                    loggedFailure = true;
                    Console.WriteLine($"[WARN] {result.ErrorCode ?? "ERR_RATING_FAILED"}: {PlaceKeyOf(difficulty)}: {result.ErrorMessage}");
                }
                ratings.At.Add(new RateRating
                {
                    Rate = rate,
                    RrStatus = result.Status,
                    Rr = result.Status == RatingStatus.Rated ? result.Rr : null,
                    Sr = StarRatingAt(difficulty, full, rate)
                });
            }
            return ratings;
        }

        /// <summary>
        /// Rates one difficulty's official stars at <paramref name="overallDifficulty"/> in place of its own (the OD override), at
        /// each rate in <see cref="Rates"/>. It carries no Rhythm Rating and is meant for a cache that never persists (see
        /// <c>OdOverrideRatings</c>), so an override never reaches the cache file. A chart that cannot be read comes back
        /// <see cref="ChartRatings.Failed"/>; when only the official calculation fails, the stars are null.
        /// </summary>
        public static ChartRatings RateOfficial(BeatmapDifficulty difficulty, double overallDifficulty)
        {
            var set = difficulty.ParentSet;
            var (length, ticks) = set == null ? (0L, 0L) : Stamp(set);
            var full = RtmParser.ReadDetached(difficulty);
            if (set == null || full == null) return new ChartRatings { Length = length, WriteTicks = ticks, Failed = true };

            var ratings = new ChartRatings { Length = length, WriteTicks = ticks };
            foreach (double rate in Rates)
                ratings.At.Add(new RateRating { Rate = rate, RrStatus = RatingStatus.Unrated, Sr = StarRatingAt(difficulty, full, rate, overallDifficulty) });
            return ratings;
        }

        // The game's own speed mods change the typing sections as well as the notes, while a free rate leaves them alone, so
        // the three speeds of the mod menu take the mod's value and any other rate the free-rate value. An overall difficulty
        // override applies to the three speeds only: the free-rate formulas have no input for it.
        private static double? StarRatingAt(BeatmapDifficulty difficulty, BeatmapDifficulty full, double rate, double? overallDifficulty = null)
        {
            try
            {
                OfficialMods? mods = null;
                if (Math.Abs(rate - 1.0) <= ChartRatings.RateTolerance) mods = OfficialMods.None;
                else if (Math.Abs(rate - RhythmRating.DoubleTimeRate) <= ChartRatings.RateTolerance) mods = OfficialMods.DoubleTime;
                else if (Math.Abs(rate - RhythmRating.HalfTimeRate) <= ChartRatings.RateTolerance) mods = OfficialMods.HalfTime;

                if (mods is { } speed)
                    return overallDifficulty is double od ? OfficialStarRating.Calculate(full, speed, od) : OfficialStarRating.Calculate(full, speed);
                if (overallDifficulty != null)
                    throw new ArgumentOutOfRangeException(nameof(rate), rate, "ERR_RATING_OD_OVERRIDE_RATE: an overall difficulty override is rated at the mod speeds only");
                return OfficialStarRating.Calculate(full, rate);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NullReferenceException or IndexOutOfRangeException or KeyNotFoundException)
            {
                Console.WriteLine($"[WARN] ERR_RATING_OFFICIAL_FAILED: {PlaceKeyOf(difficulty)}: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Rates <paramref name="difficulty"/> on the calling thread when it has no ratings yet, and keeps the result
        /// (visual snapshots rate the charts on screen this way, so their labels never depend on background progress).
        /// </summary>
        public ChartRatings RateNow(BeatmapDifficulty difficulty)
        {
            if (TryGet(difficulty, out var known)) return known;
            var ratings = RateGuarded(difficulty);
            string key = KeyFor(difficulty, KeyOf(difficulty), ratings);
            ChartRatings stored = ratings;
            bool updated = false;
            entries.AddOrUpdate(
                key,
                _ =>
                {
                    updated = true;
                    return ratings;
                },
                (_, existing) =>
                {
                    if (InputsMatch(existing, difficulty))
                    {
                        stored = existing;
                        updated = false;
                        return existing;
                    }
                    stored = ratings;
                    updated = true;
                    return ratings;
                });
            if (updated)
            {
                var scope = ScopeOf(difficulty);
                entryScopes[key] = scope;
                MarkUpserted(key, scope);
                Interlocked.Increment(ref progress);
                Interlocked.Increment(ref sinceSave);
            }
            return stored;
        }

        // A background thread's unhandled exception ends the whole process, and the rating code runs on charts from
        // anywhere: a chart that breaks it is logged and marked failed instead, like an unreadable one.
        private ChartRatings RateGuarded(BeatmapDifficulty difficulty)
        {
            try
            {
                ChartRatings result = rater(difficulty);
                if (result != null && !result.Failed)
                {
                    if (result.OverallDifficulty is not double od || !double.IsFinite(od))
                        result.OverallDifficulty = InputOdOf(difficulty);
                    if (result.TempoBpm is not double bpm || !double.IsFinite(bpm))
                        result.TempoBpm = InputTempoOf(difficulty);
                    if (string.IsNullOrEmpty(result.TimingHash))
                        result.TimingHash = InputTimingHashOf(difficulty);

                    if (result.OverallDifficulty is not double validOd || !double.IsFinite(validOd)
                        || result.TempoBpm is not double validBpm || !double.IsFinite(validBpm)
                        || string.IsNullOrEmpty(result.TimingHash))
                    {
                        var (length, ticks) = result.Length != 0 || result.WriteTicks != 0
                            ? (result.Length, result.WriteTicks)
                            : difficulty.ParentSet == null ? (0L, 0L) : Stamp(difficulty.ParentSet);
                        return new ChartRatings { Length = length, WriteTicks = ticks, Failed = true };
                    }
                }
                return result!;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Console.WriteLine($"[ERROR] ERR_RATING_FAILED: {PlaceKeyOf(difficulty)}: {ex.GetType().Name}: {ex.Message}");
                var (length, ticks) = difficulty.ParentSet == null ? (0L, 0L) : Stamp(difficulty.ParentSet);
                return new ChartRatings { Length = length, WriteTicks = ticks, Failed = true };
            }
        }

        // Called with gate held.
        private void EnsureWorkers()
        {
            // Workers are started again by Resume; a paused cache would only park them.
            if (paused) return;
            workers.RemoveAll(t => !t.IsAlive);
            int wanted = Math.Min(workerCount, queue.Count + urgent.Count);
            while (workers.Count < wanted && !stop.IsCancellationRequested)
            {
                var thread = new Thread(Work) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "chart rating" };
                workers.Add(thread);
                thread.Start();
            }
        }

        // Called with gate held; null when nothing is left, in which case the calling worker has left the worker list.
        private (BeatmapDifficulty? Difficulty, string Key, int Generation) TakeNext()
        {
            while (urgent.Count > 0)
            {
                var difficulty = urgent[0];
                urgent.RemoveAt(0);
                if (Claim(difficulty, out string key, out int generation)) return (difficulty, key, generation);
            }
            while (queue.Count > 0)
            {
                var difficulty = queue.Dequeue();
                bool claimed = Claim(difficulty, out string key, out int generation);
                Volatile.Write(ref pending, queue.Count);
                if (claimed) return (difficulty, key, generation);
            }
            workers.Remove(Thread.CurrentThread);
            return (null, "", 0);
        }

        // The key is taken once here: the identity of a chart changes when its replaced file is loaded while it is rated.
        private bool Claim(BeatmapDifficulty difficulty, out string key, out int generation)
        {
            key = KeyOf(difficulty);
            if (TryGet(difficulty, out _) || !inFlightKeys.Add(key))
            {
                generation = 0;
                return false;
            }
            var (length, ticks) = difficulty.ParentSet == null ? (0L, 0L) : Stamp(difficulty.ParentSet);
            generation = keyGenerations.GetValueOrDefault(key);
            inFlightStamps[key] = (length, ticks, generation);
            return true;
        }

        private void Work()
        {
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    BeatmapDifficulty? difficulty;
                    string key = "";
                    int claimedGeneration = 0;
                    bool shouldSave = false;
                    lock (gate)
                    {
                        // A paused cache holds its workers here, between charts, until it is resumed or disposed; waiting on the
                        // gate costs no polling, and Dispose wakes them.
                        while (paused && !stop.IsCancellationRequested) Monitor.Wait(gate);
                        if (stop.IsCancellationRequested)
                        {
                            workers.Remove(Thread.CurrentThread);
                            difficulty = null;
                        }
                        else
                        {
                            (difficulty, key, claimedGeneration) = TakeNext();
                        }

                        // The last thread to leave saves what is left. It counts as saving before Busy can find the queue empty.
                        if (difficulty == null && Drained && !paused)
                        {
                            Interlocked.Increment(ref flushing);
                            shouldSave = true;
                        }
                    }
                    if (difficulty == null)
                    {
                        if (shouldSave) SaveAsWorker();
                        break;
                    }

                    ChartRatings? result = null;
                    try
                    {
                        result = RateGuarded(difficulty);
                    }
                    finally
                    {
                        lock (gate)
                        {
                            inFlightKeys.Remove(key);
                            inFlightStamps.Remove(key);
                            if (result != null)
                            {
                                bool removedWhileInFlight = activeWantedKeys != null
                                    && !activeWantedKeys.Contains(key) && !Wanted(difficulty, activeWantedKeys);
                                bool staleGeneration = keyGenerations.GetValueOrDefault(key) != claimedGeneration;
                                if (removedWhileInFlight)
                                {
                                    entries.TryRemove(key, out _);
                                    RatingScope removedScope = entryScopes.TryRemove(key, out var existingScope) ? existingScope : ScopeOf(difficulty);
                                    MarkRemoved(key, removedScope);
                                    Interlocked.Increment(ref sinceSave);
                                }
                                else if (staleGeneration)
                                {
                                    if (staleRetries.Remove(key, out var latest) && !entries.ContainsKey(key))
                                    {
                                        queue.Enqueue(latest);
                                        pending = queue.Count;
                                        EnsureWorkers();
                                    }
                                }
                                else
                                {
                                    Keep(KeyFor(difficulty, key, result), result, ScopeOf(difficulty));
                                    Interlocked.Increment(ref computed);
                                    Interlocked.Increment(ref progress);
                                }
                            }

                            int pendingSave = Volatile.Read(ref sinceSave);
                            if (pendingSave > 0 && !paused && !stop.IsCancellationRequested && CanPersist)
                            {
                                // A JSON file save rewrites every entry so its gap scales with cache size; SQLite flushes incremental diffs.
                                int threshold = store != null ? StoreSaveEvery : Math.Max(SaveEvery, entries.Count / 10);
                                if (pendingSave >= threshold || Drained)
                                {
                                    Interlocked.Increment(ref flushing);
                                    shouldSave = true;
                                }
                            }
                        }
                    }
                    if (shouldSave) SaveAsWorker();
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // The worker ends; the next Start or Prioritize replaces it. Only the bookkeeping around a rating can get here.
                Console.WriteLine($"[ERROR] ERR_RATING_WORKER_FAILED: {ex.GetType().Name}: {ex.Message}");
                lock (gate) workers.Remove(Thread.CurrentThread);
            }
        }

        // For a rating thread that has raised flushing.
        private void SaveAsWorker()
        {
            try
            {
                SaveIfChanged();
            }
            finally
            {
                Interlocked.Decrement(ref flushing);
            }
        }

        /// <summary>
        /// What a set's ratings were made from: its archive's size and write time, or for a folder set the total size and the
        /// latest write time of its meta.json and chart files, so an edit rates it again and a chart that failed can recover. A
        /// song of osu!lazer has a mark of its chart files in place of the write time.
        /// (0, 0) when there is nothing to read.
        /// </summary>
        private static (long Length, long Ticks) Stamp(BeatmapSet set)
        {
            try
            {
                if (set.StoredFiles is { } stored) return stored.ChartStamp();
                if (set.ArchivePath != null)
                {
                    var info = ChartLibrary.ResolveArchiveFile(set.ArchivePath);
                    return info != null ? (info.Length, info.LastWriteTimeUtc.Ticks) : (0, 0);
                }

                if (string.IsNullOrEmpty(set.FolderPath) || !Directory.Exists(set.FolderPath)) return (0, 0);
                long length = 0, ticks = 0;
                if (set.SourceKind == RtmParser.ExternalFolderSourceKind)
                {
                    foreach (var file in new DirectoryInfo(set.FolderPath).EnumerateFiles())
                    {
                        if (!ChartImporterRegistry.Default.IsSupportedFile(file.FullName)) continue;
                        length += file.Length;
                        ticks = Math.Max(ticks, file.LastWriteTimeUtc.Ticks);
                    }
                    return (length, ticks);
                }
                foreach (var file in new DirectoryInfo(set.FolderPath).EnumerateFiles("*.json"))
                {
                    if (!file.Name.Equals("meta.json", StringComparison.OrdinalIgnoreCase) && !file.Name.EndsWith(".rtm.json", StringComparison.OrdinalIgnoreCase)) continue;
                    length += file.Length;
                    ticks = Math.Max(ticks, file.LastWriteTimeUtc.Ticks);
                }
                return (length, ticks);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return (0, 0);
            }
        }

        private static string Fingerprint(string modelPath)
        {
            try
            {
                return RhythmRating.FormulaOf(File.ReadAllBytes(modelPath));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return "missing";
            }
        }

        private static bool SameRates(IReadOnlyList<double> left, IReadOnlyList<double> right)
        {
            if (left.Count != right.Count) return false;
            for (int i = 0; i < left.Count; i++)
            {
                if (Math.Abs(left[i] - right[i]) > ChartRatings.RateTolerance) return false;
            }
            return true;
        }

        private bool CanPersist => persist && (store == null || store.Database.IsWritable);

        private void Load()
        {
            if (store != null)
            {
                try
                {
                    foreach (var (key, value) in store.LoadValid(modelFingerprint, OfficialFormulas.CacheVersion, Rates))
                    {
                        if (value?.At != null && !value.At.Contains(null!))
                        {
                            entries[key] = value;
                            entryScopes[key] = RatingScope.Typing;
                        }
                    }

                    foreach (var calculator in calculators.Calculators)
                    {
                        foreach (var item in store.LoadValidForCalculator(GameMode.Vsrg, calculator.CalcId, calculator.CalcVersion, Rates))
                        {
                            if (item.Ratings?.At != null && !item.Ratings.At.Contains(null!)
                                && entries.TryAdd(item.RatingKey, item.Ratings))
                            {
                                entryScopes[item.RatingKey] = item.Scope;
                            }
                        }
                    }
                }
                catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
                {
                    Console.WriteLine($"[WARN] ERR_RATING_CACHE_UNREADABLE: {store.Database.DatabasePath}: {ex.Message}; rating again");
                }
                return;
            }

            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            try
            {
                var file = JsonConvert.DeserializeObject<CacheFile>(File.ReadAllText(path));
                if (file == null || file.Version != FileVersion || file.Model != modelFingerprint || file.Official != OfficialFormulas.CacheVersion) return;
                // A damaged file is dropped as a whole or entry by entry: a null list would throw here, and a null rating later on the draw thread.
                if (file.RateList == null || file.Entries == null || !SameRates(file.RateList, Rates)) return;
                foreach (var (key, value) in file.Entries)
                {
                    if (value?.At != null && !value.At.Contains(null!)) entries[key] = value;
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[WARN] ERR_RATING_CACHE_UNREADABLE: {path}: {ex.Message}; rating again");
            }
        }

        /// <summary>Persists pending cache changes. Does nothing when persistence is disabled or the store is read-only.</summary>
        public void Save()
        {
            if (!CanPersist) return;
            lock (saveLock) Write();
        }

        // The check and the write share one critical section, so a thread that arrives while another is writing waits for it
        // and then finds nothing left to write; Dispose relies on this to return only after the last write finished.
        private void SaveIfChanged()
        {
            if (!CanPersist) return;
            lock (saveLock)
            {
                if (Volatile.Read(ref sinceSave) > 0 || HasDirtyStoreChanges()) Write();
            }
        }

        // Called with saveLock held.
        private void Write()
        {
            Interlocked.Exchange(ref sinceSave, 0);
            if (store != null)
            {
                WriteStore();
                return;
            }
            if (string.IsNullOrEmpty(path)) return;
            // The entries are written as they are enumerated: the dictionary tolerates concurrent changes, and no copy of the
            // library's ratings or one big string is built.
            var file = new CacheFile
            {
                Version = FileVersion,
                Model = modelFingerprint,
                Official = OfficialFormulas.CacheVersion,
                RateList = Rates.ToList(),
                Entries = entries
            };
            // The process id in the name keeps two running copies of the game from writing one temporary file.
            string temporary = $"{path}.{Environment.ProcessId}.tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var text = new StreamWriter(stream, new UTF8Encoding(false)))
                using (var json = new JsonTextWriter(text))
                {
                    Serializer.Serialize(json, file);
                }
                FileReplacement.Move(temporary, path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                Console.WriteLine($"[WARN] ERR_RATING_CACHE_SAVE_FAILED: {path}: {ex.Message}");
                try
                {
                    File.Delete(temporary);
                }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
                {
                    // The leftover temporary file is overwritten by the next save.
                }
            }
        }

        private RatingScope ScopeOf(BeatmapDifficulty difficulty)
        {
            if (difficulty.Mode == GameMode.Typing)
                return RatingScope.Typing;

            var calculator = calculators.Resolve(difficulty.Mode, difficulty.KeyCount);
            string calcId = calculator?.CalcId ?? VsrgBaselineRatingCalculator.DefaultCalcId;
            string calcVersion = calculator?.CalcVersion ?? VsrgBaselineRatingCalculator.DefaultCalcVersion;
            return new RatingScope(difficulty.Mode, difficulty.KeyCount, calcId, calcVersion);
        }

        private void MarkUpserted(string key, RatingScope scope)
        {
            if (store == null) return;
            lock (dirtyLock)
            {
                dirtyRemovals.Remove((key, scope));
                dirtyUpserts[key] = scope;
            }
        }

        private void MarkRemoved(string key, RatingScope scope)
        {
            if (store == null) return;
            lock (dirtyLock)
            {
                if (dirtyUpserts.TryGetValue(key, out var pendingScope) && pendingScope == scope)
                    dirtyUpserts.Remove(key);
                dirtyRemovals.Add((key, scope));
            }
        }

        private bool HasDirtyStoreChanges()
        {
            if (store == null) return false;
            lock (dirtyLock)
            {
                return dirtyUpserts.Count > 0 || dirtyRemovals.Count > 0;
            }
        }

        // Called with saveLock held.
        private void WriteStore()
        {
            if (store == null || !store.Database.IsWritable) return;

            List<KeyValuePair<string, RatingScope>> upsertPairs;
            List<(string Key, RatingScope Scope)> removedPairs;
            lock (dirtyLock)
            {
                if (dirtyUpserts.Count == 0 && dirtyRemovals.Count == 0)
                    return;
                upsertPairs = new List<KeyValuePair<string, RatingScope>>(dirtyUpserts);
                removedPairs = new List<(string Key, RatingScope Scope)>(dirtyRemovals);
                dirtyUpserts.Clear();
                dirtyRemovals.Clear();
            }

            var upserts = new List<ScopedChartRating>(upsertPairs.Count);
            var removals = new List<(string RatingKey, RatingScope Scope)>(removedPairs.Count);
            for (int i = 0; i < removedPairs.Count; i++)
                removals.Add((removedPairs[i].Key, removedPairs[i].Scope));

            for (int i = 0; i < upsertPairs.Count; i++)
            {
                var (key, scope) = upsertPairs[i];
                if (entries.TryGetValue(key, out var value))
                    upserts.Add(new ScopedChartRating(key, scope, value));
                else
                    removals.Add((key, scope));
            }

            try
            {
                store.SaveScopedChanges(upserts, removals, modelFingerprint, OfficialFormulas.CacheVersion);
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or ObjectDisposedException or InvalidOperationException)
            {
                lock (dirtyLock)
                {
                    foreach (var item in upserts)
                    {
                        if (!dirtyRemovals.Contains((item.RatingKey, item.Scope)))
                            dirtyUpserts.TryAdd(item.RatingKey, item.Scope);
                    }
                    foreach (var (key, scope) in removals)
                    {
                        if (!(dirtyUpserts.TryGetValue(key, out var pendingScope) && pendingScope == scope))
                            dirtyRemovals.Add((key, scope));
                    }
                }
                Interlocked.Increment(ref sinceSave);
                Console.WriteLine($"[WARN] ERR_RATING_CACHE_SAVE_FAILED: {store.Database.DatabasePath}: {ex.Message}");
            }
        }

        /// <summary>
        /// Stops rating new charts until <see cref="Resume"/> (the game is being played, and the allocations of rating would
        /// pause it mid-song). A worker finishes the chart it is on and then waits without using the processor.
        /// <see cref="Prioritize"/> keeps updating the urgent list while paused, and <see cref="Dispose"/> still returns promptly.
        /// </summary>
        public void Pause()
        {
            lock (gate) paused = true;
        }

        /// <summary>Continues rating after <see cref="Pause"/>.</summary>
        public void Resume()
        {
            bool shouldFlush;
            lock (gate)
            {
                if (!paused) return;
                paused = false;
                Monitor.PulseAll(gate);
                EnsureWorkers();
                shouldFlush = !Busy;
            }
            if (shouldFlush) SaveIfChanged();
        }

        /// <summary>Whether rating is paused.</summary>
        public bool IsPaused
        {
            get
            {
                lock (gate) return paused;
            }
        }

        public void Dispose()
        {
            stop.Cancel();
            List<Thread> running;
            lock (gate)
            {
                Monitor.PulseAll(gate);
                running = workers.ToList();
            }
            // One deadline for all of them, so a slow chart delays the exit once and not once per thread.
            var waited = Stopwatch.StartNew();
            foreach (var thread in running)
            {
                var left = JoinTimeout - waited.Elapsed;
                thread.Join(left > TimeSpan.Zero ? left : TimeSpan.Zero);
            }
            // The cancellation source stays undisposed: a worker still finishing a chart reads it after the join gives up.
            SaveIfChanged();
        }
    }
}
