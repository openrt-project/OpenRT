using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Newtonsoft.Json;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Rating.Official;
using OpenRT.Storage;

namespace OpenRT.Rating
{
    /// <summary>
    /// Ratings for the chart library, worked out in the background and kept in SQLite (or a JSON cache file):
    /// Rhythm Rating, official star ratings, and per-layout Mania ratings at each rate in <see cref="Rates"/>.
    /// Reads use a compact binary <see cref="RatingKey"/> and per-difficulty slot table so frame threads perform
    /// zero string allocations and never wait on background rating work.
    /// </summary>
    public sealed class RatingCache : IDisposable
    {
        private const int FileVersion = 6;
        private const double InputTolerance = 1e-6;
        private const int SaveEvery = 200;
        private const int StoreSaveEvery = 64;
        private static readonly TimeSpan JoinTimeout = TimeSpan.FromSeconds(2);
        private static readonly JsonSerializer Serializer = new();
        private static int nextCacheId;
        private static long nextEntryId;

        /// <summary>
        /// Rating threads when none is asked for. Rating allocates heavily, and each collection stops the frame threads too, so
        /// the song select's frame time under a first pass grows with every thread added; one thread keeps it close to its
        /// idle value at the price of a longer first pass. Thread priority does not help: it may have no effect on Linux.
        /// </summary>
        public const int DefaultWorkers = 1;

        /// <summary>The most difficulties kept ahead of the queue; the nearest to the middle of the list come first.</summary>
        public const int MaxUrgent = 64;

        /// <summary>
        /// The 31 playback rates every difficulty is rated at, ascending from 0.50x to 2.00x in 0.05x steps.
        /// Every speed is calculated exactly; <see cref="ChartRatings.RatingAt"/> never interpolates.
        /// </summary>
        public static IReadOnlyList<double> Rates { get; } = BuildGridRates();

        private static readonly double[][] SingleGridRateArrays = BuildSingleGridRateArrays();

        private static IReadOnlyList<double> BuildGridRates()
        {
            var rates = new double[RatingBlobCodec.GridSpeedCount];
            for (int i = 0; i < rates.Length; i++)
                rates[i] = RatingBlobCodec.SpeedAtIndex(i);
            return Array.AsReadOnly(rates);
        }

        private static double[][] BuildSingleGridRateArrays()
        {
            var arrays = new double[RatingBlobCodec.GridSpeedCount][];
            for (int i = 0; i < arrays.Length; i++)
                arrays[i] = new[] { RatingBlobCodec.SpeedAtIndex(i) };
            return arrays;
        }

        private static double[] SingleRateArray(double rate) =>
            RatingBlobCodec.TryGetSpeedIndex(rate, out int idx) ? SingleGridRateArrays[idx] : new[] { rate };

        private static double NormalizeGridRate(double rate) =>
            RatingBlobCodec.TryGetSpeedIndex(rate, out int idx) ? RatingBlobCodec.SpeedAtIndex(idx) : 1.0;

        private enum WorkTier : byte
        {
            Urgent = 0,
            TypingNormal = 1,
            ManiaAllSpeeds = 2,
            TypingRemaining = 3
        }

        private readonly record struct UrgentWorkItem(BeatmapDifficulty Difficulty, double TargetRate);

        private readonly record struct CompactCacheKey(string CalcId, RatingKey Key);
        private readonly record struct EngineRatingKey(string Engine, RatingKey Key);

        private sealed class SlotEntry
        {
            public SlotEntry(long entryId, CompactCacheKey cacheKey, CalcInfo calculator, ChartRatings ratings, bool requiresInputCheck)
            {
                EntryId = entryId;
                CacheKey = cacheKey;
                Calculator = calculator;
                Ratings = ratings;
                RequiresInputCheck = requiresInputCheck;
            }

            public long EntryId { get; }
            public CompactCacheKey CacheKey { get; }
            public CalcInfo Calculator { get; }
            public ChartRatings Ratings { get; }
            public bool RequiresInputCheck { get; }
        }

        private sealed class DifficultyLookupCache
        {
            public DifficultyLookupCache(
                int cacheId,
                int slot,
                long entryId,
                string? chartHash,
                string? ratingHash,
                string? placeContainer,
                string? placeEntry,
                KeymodeKey keymode,
                long odBits,
                long metaBpmBits,
                ulong timingFingerprint)
            {
                CacheId = cacheId;
                Slot = slot;
                EntryId = entryId;
                ChartHash = chartHash;
                RatingHash = ratingHash;
                PlaceContainer = placeContainer;
                PlaceEntry = placeEntry;
                Keymode = keymode;
                OdBits = odBits;
                MetaBpmBits = metaBpmBits;
                TimingFingerprint = timingFingerprint;
            }

            public readonly int CacheId;
            public readonly int Slot;
            public readonly long EntryId;
            public readonly string? ChartHash;
            public readonly string? RatingHash;
            public readonly string? PlaceContainer;
            public readonly string? PlaceEntry;
            public readonly KeymodeKey Keymode;
            public readonly long OdBits;
            public readonly long MetaBpmBits;
            public readonly ulong TimingFingerprint;
        }

        private sealed class CacheFile
        {
            [JsonProperty("version")] public int Version { get; set; }
            [JsonProperty("model")] public string Model { get; set; } = "";
            [JsonProperty("official")] public string Official { get; set; } = "";
            [JsonProperty("rates")] public List<double> RateList { get; set; } = new();
            [JsonProperty("entries")] public IDictionary<string, ChartRatings> Entries { get; set; } = new Dictionary<string, ChartRatings>();
        }

        private readonly int cacheId = Interlocked.Increment(ref nextCacheId);
        private readonly string? path;
        private readonly RatingStore? store;
        private readonly string modelFingerprint;
        private readonly int workerCount;
        private readonly bool persist;
        private readonly RatingCalculatorRegistry calculators;
        private readonly bool supportsPartialSpeeds;
        private readonly Func<BeatmapDifficulty, IReadOnlyList<double>, ChartRatings> rater;
        private long activeRateBits = BitConverter.DoubleToInt64Bits(1.0);

        // Compact in-memory slot table: TryGet reads a single array slot with zero string allocations.
        private readonly object slotWriteLock = new();
        private volatile SlotEntry?[] slotArray = new SlotEntry?[256];
        private int nextSlot;
        private readonly Stack<int> freeSlots = new();
        private readonly ConcurrentDictionary<CompactCacheKey, int> keyToSlot = new();
        private readonly ConcurrentDictionary<EngineRatingKey, CompactCacheKey> ownerByRatingKey = new();
        // Maintained only when backed by a legacy JSON file.
        private readonly ConcurrentDictionary<string, ChartRatings>? jsonEntries;

        private readonly CancellationTokenSource stop = new();
        private readonly Task? loadTask;
        private volatile bool loaded;
        private readonly object saveLock = new();
        private readonly object startLock = new();
        private readonly object dirtyLock = new();
        private readonly Dictionary<CompactCacheKey, CalcInfo> dirtyUpserts = new();
        private readonly Dictionary<CompactCacheKey, CalcInfo> dirtyRemovals = new();

        private readonly object gate = new();
        private readonly List<UrgentWorkItem> urgent = new();
        private readonly Queue<BeatmapDifficulty> typingNormalQueue = new();
        private readonly Queue<BeatmapDifficulty> maniaQueue = new();
        private readonly Queue<BeatmapDifficulty> typingRemainingQueue = new();
        private readonly Dictionary<CompactCacheKey, UrgentWorkItem> deferredUrgent = new();
        private readonly Dictionary<CompactCacheKey, BeatmapDifficulty> deferredTypingNormal = new();
        private readonly Dictionary<CompactCacheKey, BeatmapDifficulty> deferredMania = new();
        private readonly Dictionary<CompactCacheKey, BeatmapDifficulty> deferredTypingRemaining = new();
        private readonly HashSet<CompactCacheKey> inFlightKeys = new();
        private readonly Dictionary<CompactCacheKey, (long Length, long Ticks, int Generation)> inFlightStamps = new();
        private readonly Dictionary<CompactCacheKey, int> keyGenerations = new();
        private readonly Dictionary<CompactCacheKey, BeatmapDifficulty> staleRetries = new();
        private readonly List<Thread> workers = new();
        private HashSet<CompactCacheKey>? activeWantedKeys;

        private bool paused;
        private int sinceSave;
        private int pending;
        private int flushing;
        private int computed;
        private int progress;

        /// <summary>The playback speed currently shown on song select; prioritized rows rate this speed first.</summary>
        public double ActiveRate
        {
            get => BitConverter.Int64BitsToDouble(Interlocked.Read(ref activeRateBits));
            set => SetActiveRate(value);
        }

        /// <summary>Updates the active playback speed targeted by urgent prioritization (lock-free, zero-allocation).</summary>
        public void SetActiveRate(double rate)
        {
            if (!double.IsFinite(rate) || rate <= 0.0) return;
            Interlocked.Exchange(ref activeRateBits, BitConverter.DoubleToInt64Bits(rate));
        }

        /// <summary>Difficulties still waiting in the queue.</summary>
        public int Pending => Volatile.Read(ref pending);

        /// <summary>Difficulties rated by the background threads since the cache was opened.</summary>
        public int Computed => Volatile.Read(ref computed);

        /// <summary>Counts every rating stored since the cache was opened; a changed value means new ratings can be shown.</summary>
        public int Progress => Volatile.Read(ref progress);

        /// <summary>Whether the initial load from SQLite (or JSON) has finished.</summary>
        internal bool IsLoaded => loaded;

        /// <summary>
        /// Whether ratings are still being worked out (queued, jumped ahead or in progress), still loading from storage, or a rating thread has yet to save them.
        /// Waits for the lock the rating threads hold while they look at an archive's size and date, so not for the draw or update
        /// thread.
        /// </summary>
        public bool Busy
        {
            get
            {
                if (!loaded) return true;
                lock (gate) return !Drained || Volatile.Read(ref flushing) > 0;
            }
        }

        // Called with gate held.
        private int QueuedCount => typingNormalQueue.Count + maniaQueue.Count + typingRemainingQueue.Count;

        // Called with gate held.
        private int DeferredCount =>
            deferredUrgent.Count + deferredTypingNormal.Count + deferredMania.Count + deferredTypingRemaining.Count;

        // Called with gate held.
        private bool Drained => QueuedCount == 0 && urgent.Count == 0 && inFlightKeys.Count == 0 && DeferredCount == 0;

        /// <param name="path">The cache file; none when empty.</param>
        /// <param name="modelPath">The RR model file whose content keys the cache; the shipped model when null.</param>
        /// <param name="workers">Rating threads; <see cref="DefaultWorkers"/> when 0.</param>
        /// <param name="persist">False to read the cache file but never write it (visual snapshots leave the data folder as it is).</param>
        /// <param name="rater">How one difficulty is rated; <see cref="Rate(BeatmapDifficulty)"/> when null. Replaceable so tests need no archives.</param>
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
            supportsPartialSpeeds = rater == null;
            this.rater = rater != null
                ? (difficulty, _) => rater(difficulty)
                : (difficulty, rates) => Rate(difficulty, rates, this.calculators);
            modelFingerprint = Fingerprint(modelPath ?? RhythmRatingModelFiles.DefaultPath);
            workerCount = workers > 0 ? workers : DefaultWorkers;
            jsonEntries = new ConcurrentDictionary<string, ChartRatings>(StringComparer.Ordinal);
            Load();
            loaded = true;
        }

        /// <param name="store">SQLite-backed rating store.</param>
        /// <param name="modelPath">The RR model file whose content keys the cache; the shipped model when null.</param>
        /// <param name="workers">Rating threads; <see cref="DefaultWorkers"/> when 0.</param>
        /// <param name="persist">False to read ratings without writing changes back to the store.</param>
        /// <param name="rater">How one difficulty is rated; <see cref="Rate(BeatmapDifficulty)"/> when null. Replaceable so tests need no archives.</param>
        /// <param name="calculators">Optional calculator registry for non-Typing modes; <see cref="RatingCalculatorRegistry.Default"/> when null.</param>
        /// <param name="loadAsync">True to load cached ratings from SQLite on a background thread so startup can read songs concurrently.</param>
        public RatingCache(
            RatingStore store,
            string? modelPath = null,
            int workers = 0,
            bool persist = true,
            Func<BeatmapDifficulty, ChartRatings>? rater = null,
            RatingCalculatorRegistry? calculators = null,
            bool loadAsync = false)
        {
            ArgumentNullException.ThrowIfNull(store);
            this.store = store;
            this.persist = persist;
            this.calculators = calculators ?? RatingCalculatorRegistry.Default;
            supportsPartialSpeeds = rater == null;
            this.rater = rater != null
                ? (difficulty, _) => rater(difficulty)
                : (difficulty, rates) => Rate(difficulty, rates, this.calculators);
            modelFingerprint = Fingerprint(modelPath ?? RhythmRatingModelFiles.DefaultPath);
            workerCount = workers > 0 ? workers : DefaultWorkers;
            if (loadAsync)
            {
                loaded = false;
                loadTask = Task.Factory.StartNew(LoadFromStoreAsync, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            }
            else
            {
                Load();
                loaded = true;
            }
        }

        /// <summary>
        /// Internal constructor accepting a rate-subset rater so tests can verify the 4-stage work order and
        /// lossless partial-to-full SQLite merging deterministically without chart archives.
        /// </summary>
        internal RatingCache(
            RatingStore store,
            Func<BeatmapDifficulty, IReadOnlyList<double>, ChartRatings> subsetRater,
            string? modelPath = null,
            int workers = 0,
            bool persist = true,
            RatingCalculatorRegistry? calculators = null)
        {
            ArgumentNullException.ThrowIfNull(store);
            ArgumentNullException.ThrowIfNull(subsetRater);
            this.store = store;
            this.persist = persist;
            this.calculators = calculators ?? RatingCalculatorRegistry.Default;
            supportsPartialSpeeds = true;
            rater = subsetRater;
            modelFingerprint = Fingerprint(modelPath ?? RhythmRatingModelFiles.DefaultPath);
            workerCount = workers > 0 ? workers : DefaultWorkers;
            Load();
            loaded = true;
        }

        private void LoadFromStoreAsync()
        {
            try
            {
                Load(stop.Token);
                if (!stop.IsCancellationRequested && !keyToSlot.IsEmpty)
                    Interlocked.Increment(ref progress);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Console.WriteLine($"[WARN] ERR_RATING_CACHE_UNREADABLE: {store?.Database.DatabasePath}: {ex.Message}; rating again");
            }
            finally
            {
                loaded = true;
                if (!stop.IsCancellationRequested)
                {
                    lock (gate) EnsureWorkers();
                }
            }
        }

        private void WaitForLoad()
        {
            if (loadTask is { } task && !task.IsCompleted)
            {
                try
                {
                    task.Wait();
                }
                catch (AggregateException)
                {
                    // LoadFromStoreAsync logs and absorbs non-fatal failures.
                }
            }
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

        /// <summary>
        /// The ratings of <paramref name="difficulty"/> when they are known (zero-allocation fast-path slot lookup,
        /// safe on any thread).
        /// </summary>
        public bool TryGet(BeatmapDifficulty difficulty, out ChartRatings ratings)
        {
            long odBits = BitConverter.DoubleToInt64Bits(difficulty.OverallDifficulty);
            ulong timingFp = ComputeTimingFingerprint(difficulty, out long metaBpmBits);
            string? placeContainer = difficulty.ParentSet?.ArchivePath ?? difficulty.ParentSet?.FolderPath;
            string? placeEntry = difficulty.EntryName ?? difficulty.Name;
            KeymodeKey keymode = difficulty.Keymode;

            if (difficulty.CachedRatingLookup is DifficultyLookupCache cached
                && cached.CacheId == cacheId
                && cached.OdBits == odBits
                && cached.MetaBpmBits == metaBpmBits
                && cached.TimingFingerprint == timingFp
                && cached.Keymode == keymode
                && ReferenceEquals(cached.ChartHash, difficulty.ChartHash)
                && ReferenceEquals(cached.RatingHash, difficulty.RatingHash)
                && ReferenceEquals(cached.PlaceContainer, placeContainer)
                && ReferenceEquals(cached.PlaceEntry, placeEntry))
            {
                SlotEntry?[] arr = slotArray;
                int slot = cached.Slot;
                if ((uint)slot < (uint)arr.Length && arr[slot] is { } fastEntry
                    && fastEntry.EntryId == cached.EntryId
                    && (!fastEntry.RequiresInputCheck || InputsMatch(fastEntry.Ratings, difficulty)))
                {
                    ratings = fastEntry.Ratings;
                    return true;
                }
            }

            string calcId = CalcIdOf(difficulty);
            RatingKey key = RatingKey.FromDifficulty(difficulty);
            if (TryGetByCompactKey(new CompactCacheKey(calcId, key), difficulty, out int foundSlot, out long foundEntryId, out ratings))
            {
                CacheDifficultySlot(difficulty, foundSlot, foundEntryId, placeContainer, placeEntry, keymode, odBits, metaBpmBits, timingFp);
                return true;
            }

            // A rating of a file that was replaced since it was listed is kept by the place alone (KeyFor).
            if (!string.IsNullOrEmpty(difficulty.ChartHash))
            {
                RatingKey placeKey = RatingKey.FromPlace(difficulty);
                if (TryGetByCompactKey(new CompactCacheKey(calcId, placeKey), difficulty, out foundSlot, out foundEntryId, out ratings))
                {
                    CacheDifficultySlot(difficulty, foundSlot, foundEntryId, placeContainer, placeEntry, keymode, odBits, metaBpmBits, timingFp);
                    return true;
                }
            }

            if (jsonEntries != null)
            {
                if (jsonEntries.TryGetValue(KeyOf(difficulty), out ratings!) && InputsMatch(ratings, difficulty))
                    return true;
                if (!string.IsNullOrEmpty(difficulty.ChartHash)
                    && jsonEntries.TryGetValue(PlaceKeyOf(difficulty), out ratings!)
                    && InputsMatch(ratings, difficulty))
                {
                    return true;
                }
            }

            ratings = null!;
            return false;
        }

        private bool TryGetByCompactKey(CompactCacheKey cacheKey, BeatmapDifficulty difficulty, out int slot, out long entryId, out ChartRatings ratings)
        {
            if (keyToSlot.TryGetValue(cacheKey, out slot))
            {
                SlotEntry?[] arr = slotArray;
                if ((uint)slot < (uint)arr.Length && arr[slot] is { } entry
                    && entry.CacheKey == cacheKey
                    && (!entry.RequiresInputCheck || InputsMatch(entry.Ratings, difficulty)))
                {
                    entryId = entry.EntryId;
                    ratings = entry.Ratings;
                    return true;
                }
            }
            slot = -1;
            entryId = 0;
            ratings = null!;
            return false;
        }

        private void CacheDifficultySlot(
            BeatmapDifficulty difficulty,
            int slot,
            long entryId,
            string? placeContainer,
            string? placeEntry,
            KeymodeKey keymode,
            long odBits,
            long metaBpmBits,
            ulong timingFp)
        {
            difficulty.CachedRatingLookup = new DifficultyLookupCache(
                cacheId,
                slot,
                entryId,
                difficulty.ChartHash,
                difficulty.RatingHash,
                placeContainer,
                placeEntry,
                keymode,
                odBits,
                metaBpmBits,
                timingFp);
        }

        private static ulong ComputeTimingFingerprint(BeatmapDifficulty difficulty, out long metaBpmBits)
        {
            BeatmapMeta? meta = difficulty.ParentSet?.Meta;
            IReadOnlyList<TimingPoint>? points;
            if (meta != null)
            {
                metaBpmBits = BitConverter.DoubleToInt64Bits(meta.Bpm);
                points = meta.TimingPoints;
            }
            else
            {
                metaBpmBits = 0L;
                points = ChartTimingOf(difficulty);
            }

            const ulong prime = 1099511628211UL;
            if (points == null || points.Count == 0)
            {
                return meta != null
                    ? (0x9E3779B97F4A7C15UL ^ (ulong)meta.Offset.Ticks) * prime
                    : 0x517CC1B727220A95UL;
            }

            ulong h = 14695981039346656037UL ^ (ulong)points.Count;
            for (int i = 0; i < points.Count; i++)
            {
                TimingPoint? p = points[i];
                if (p == null)
                    continue;
                h = (h ^ (ulong)p.Time.Ticks) * prime;
                h = (h ^ (ulong)BitConverter.DoubleToInt64Bits(p.Bpm)) * prime;
                if (p.Offset is TimeSpan off)
                    h = (h ^ (ulong)off.Ticks ^ 0xA5A5A5A5UL) * prime;
                if (p.TimeSeconds is double sec)
                    h = (h ^ (ulong)BitConverter.DoubleToInt64Bits(sec) ^ 0x5A5A5A5AUL) * prime;
                if (p.TimeSignature is { Length: >= 2 } sig)
                    h = (h ^ ((ulong)(uint)sig[0] << 32 | (uint)sig[1])) * prime;
            }
            return h;
        }

        private bool TryGetSlotEntry(CompactCacheKey cacheKey, out SlotEntry entry)
        {
            if (keyToSlot.TryGetValue(cacheKey, out int slot))
            {
                SlotEntry?[] arr = slotArray;
                if ((uint)slot < (uint)arr.Length && arr[slot] is { } found && found.CacheKey == cacheKey)
                {
                    entry = found;
                    return true;
                }
            }
            entry = null!;
            return false;
        }

        private int StoreSlotEntry(
            CompactCacheKey cacheKey,
            CalcInfo calc,
            ChartRatings ratings,
            bool requiresInputCheck = false,
            bool onlyIfAbsent = false)
        {
            ratings.WarmGrid();
            lock (slotWriteLock)
            {
                if (keyToSlot.TryGetValue(cacheKey, out int existingSlot))
                {
                    if (onlyIfAbsent) return existingSlot;
                    SlotEntry? prev = (uint)existingSlot < (uint)slotArray.Length ? slotArray[existingSlot] : null;
                    long entryId = prev != null && prev.CacheKey == cacheKey
                        ? prev.EntryId
                        : Interlocked.Increment(ref nextEntryId);
                    slotArray[existingSlot] = new SlotEntry(entryId, cacheKey, calc, ratings, requiresInputCheck);
                    if (cacheKey.Key.Length == RatingKey.ShortLength)
                        ownerByRatingKey[new EngineRatingKey(calc.Engine, cacheKey.Key)] = cacheKey;
                    return existingSlot;
                }

                long newEntryId = Interlocked.Increment(ref nextEntryId);
                var entry = new SlotEntry(newEntryId, cacheKey, calc, ratings, requiresInputCheck);
                int slot = freeSlots.Count > 0 ? freeSlots.Pop() : nextSlot++;
                if (slot >= slotArray.Length)
                {
                    var grown = new SlotEntry?[slotArray.Length * 2];
                    Array.Copy(slotArray, grown, slotArray.Length);
                    slotArray = grown;
                }

                slotArray[slot] = entry;
                keyToSlot[cacheKey] = slot;
                if (cacheKey.Key.Length == RatingKey.ShortLength)
                    ownerByRatingKey[new EngineRatingKey(calc.Engine, cacheKey.Key)] = cacheKey;
                return slot;
            }
        }

        private bool TryRemoveSlotEntry(CompactCacheKey cacheKey, ChartRatings? expectedRatings, out CalcInfo? removedCalc)
        {
            lock (slotWriteLock)
            {
                removedCalc = null;
                if (!keyToSlot.TryGetValue(cacheKey, out int slot))
                    return false;

                SlotEntry? existing = (uint)slot < (uint)slotArray.Length ? slotArray[slot] : null;
                if (existing == null || existing.CacheKey != cacheKey)
                    return false;
                if (expectedRatings != null && !ReferenceEquals(existing.Ratings, expectedRatings))
                    return false;

                removedCalc = existing.Calculator;
                slotArray[slot] = null;
                keyToSlot.TryRemove(cacheKey, out _);
                freeSlots.Push(slot);
                if (cacheKey.Key.Length == RatingKey.ShortLength)
                {
                    var ownerKey = new EngineRatingKey(existing.Calculator.Engine, cacheKey.Key);
                    if (ownerByRatingKey.TryGetValue(ownerKey, out var currentOwner) && currentOwner == cacheKey)
                        ownerByRatingKey.TryRemove(ownerKey, out _);
                }
                return true;
            }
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
        /// <param name="sets">Sets currently in the library.</param>
        /// <param name="verifyFilesOnDisk">
        /// False when the library has already validated file sizes and write times so archives reuse <see cref="BeatmapSet.ListedFile"/>
        /// without redundant disk stats. Identified non-failed charts never stat the disk either way.
        /// </param>
        public void Start(IEnumerable<BeatmapSet> sets, bool verifyFilesOnDisk = true)
        {
            WaitForLoad();
            if (stop.IsCancellationRequested) return;

            lock (startLock)
            {
                if (stop.IsCancellationRequested) return;
                var wanted = new HashSet<CompactCacheKey>();
                var wantedStamps = new Dictionary<CompactCacheKey, (long Length, long Ticks, BeatmapDifficulty Difficulty)>();
                var candidates = new List<(CompactCacheKey Key, CompactCacheKey PlaceKey, CalcInfo Calc, long Length, long Ticks, bool Stamped, BeatmapDifficulty Difficulty)>();
                var stamps = new HashSet<(CompactCacheKey Key, long Length, long Ticks)>();
                var stampedSets = new Dictionary<BeatmapSet, (long Length, long Ticks)>(ReferenceEqualityComparer.Instance);

                (long Length, long Ticks) StampOf(BeatmapSet set)
                {
                    if (stampedSets.TryGetValue(set, out var cached)) return cached;
                    var value = !verifyFilesOnDisk && set.ListedFile is { } listed ? listed : Stamp(set);
                    stampedSets[set] = value;
                    return value;
                }

                foreach (var set in sets)
                {
                    foreach (var difficulty in set.Difficulties)
                    {
                        CalcInfo calc = CalcInfoOf(difficulty);
                        var key = new CompactCacheKey(calc.Id, RatingKey.FromDifficulty(difficulty));
                        var placeKey = new CompactCacheKey(calc.Id, RatingKey.FromPlace(difficulty));
                        wanted.Add(key);
                        wanted.Add(placeKey);

                        bool identified = !string.IsNullOrEmpty(difficulty.ChartHash);
                        bool needsStamp = !identified;
                        if (!needsStamp)
                        {
                            if (TryGetSlotEntry(key, out var existingEntry))
                            {
                                needsStamp = existingEntry.Ratings.Failed;
                            }
                            else if (jsonEntries != null && jsonEntries.TryGetValue(KeyOf(difficulty), out var jsonExisting))
                            {
                                needsStamp = jsonExisting.Failed;
                            }
                            else
                            {
                                needsStamp = TryGetSlotEntry(placeKey, out _)
                                    || (jsonEntries != null && jsonEntries.ContainsKey(PlaceKeyOf(difficulty)));
                            }
                        }

                        long length = 0, ticks = 0;
                        if (needsStamp)
                        {
                            (length, ticks) = StampOf(set);
                            stamps.Add((key, length, ticks));
                        }

                        wantedStamps[key] = (length, ticks, difficulty);
                        candidates.Add((key, placeKey, calc, length, ticks, needsStamp, difficulty));
                    }
                }
                if (candidates.Count == 0) return;

                bool canSaveNow;
                lock (gate)
                {
                    activeWantedKeys = wanted;
                    var todoTypingNormal = new List<BeatmapDifficulty>();
                    var todoMania = new List<BeatmapDifficulty>();
                    var todoTypingRemaining = new List<BeatmapDifficulty>();
                    var queuedTypingNormal = new HashSet<CompactCacheKey>();
                    var queuedMania = new HashSet<CompactCacheKey>();
                    var queuedTypingRemaining = new HashSet<CompactCacheKey>();

                    foreach (var (key, placeKey, calc, length, ticks, stamped, difficulty) in candidates)
                    {
                        bool identified = !string.IsNullOrEmpty(difficulty.ChartHash);
                        long effectiveLength = length;
                        long effectiveTicks = ticks;
                        bool hasStamp = stamped;

                        void EnsureStamp()
                        {
                            if (hasStamp || difficulty.ParentSet == null) return;
                            (effectiveLength, effectiveTicks) = StampOf(difficulty.ParentSet);
                            stamps.Add((key, effectiveLength, effectiveTicks));
                            hasStamp = true;
                        }

                        // If an unidentified difficulty's layout changed under the same place key within the same engine
                        // (e.g. 7K -> 4K), drop the stale layout row unless that previous layout is also wanted.
                        if (key.Key.Length == RatingKey.ShortLength
                            && ownerByRatingKey.TryGetValue(new EngineRatingKey(calc.Engine, key.Key), out var previousOwner)
                            && previousOwner != key
                            && !wanted.Contains(previousOwner)
                            && TryGetSlotEntry(previousOwner, out var staleOwnerEntry))
                        {
                            Forget(previousOwner, staleOwnerEntry.Ratings, staleOwnerEntry.Calculator);
                        }

                        if (!TryGetSlotEntry(key, out var knownEntry) && jsonEntries != null
                            && jsonEntries.TryGetValue(KeyOf(difficulty), out var jsonKnown))
                        {
                            StoreSlotEntry(key, calc, jsonKnown, requiresInputCheck: true);
                            TryGetSlotEntry(key, out knownEntry);
                        }

                        ChartRatings? keptKnown = null;
                        if (knownEntry != null)
                        {
                            ChartRatings known = knownEntry.Ratings;
                            if (!identified || known.Failed) EnsureStamp();
                            bool stampHolds = !identified ? known.Length == effectiveLength && known.WriteTicks == effectiveTicks
                                : !known.Failed || stamps.Contains((key, known.Length, known.WriteTicks));
                            if (stampHolds && FitsInputs(knownEntry, difficulty))
                            {
                                if (identified && TryGetSlotEntry(placeKey, out var leftEntry))
                                    Forget(placeKey, leftEntry.Ratings, leftEntry.Calculator, PlaceKeyOf(difficulty));
                                if (known.Failed || CoversRates(known) || (!supportsPartialSpeeds && known.At.Count > 0))
                                    continue;
                                keptKnown = known;
                            }
                            else
                            {
                                Forget(key, known, knownEntry.Calculator, KeyOf(difficulty));
                            }
                        }

                        if (keptKnown == null && identified)
                        {
                            if (!TryGetSlotEntry(placeKey, out var earlierEntry) && jsonEntries != null
                                && jsonEntries.TryGetValue(PlaceKeyOf(difficulty), out var jsonPlaceKnown))
                            {
                                StoreSlotEntry(placeKey, calc, jsonPlaceKnown, requiresInputCheck: true);
                                TryGetSlotEntry(placeKey, out earlierEntry);
                            }

                            if (earlierEntry != null)
                            {
                                EnsureStamp();
                                ChartRatings earlier = earlierEntry.Ratings;
                                bool holds = (difficulty.ParentSet?.ListedFile ?? (effectiveLength, effectiveTicks)) == (effectiveLength, effectiveTicks)
                                    && earlier.Length == effectiveLength && earlier.WriteTicks == effectiveTicks && FitsInputs(earlierEntry, difficulty);
                                Forget(placeKey, earlier, earlierEntry.Calculator, PlaceKeyOf(difficulty));
                                if (holds)
                                {
                                    Keep(key, earlier, calc, KeyOf(difficulty));
                                    if (earlier.Failed || CoversRates(earlier) || (!supportsPartialSpeeds && earlier.At.Count > 0))
                                        continue;
                                    keptKnown = earlier;
                                }
                            }
                        }

                        if (difficulty.Mode == GameMode.Typing)
                        {
                            if (!supportsPartialSpeeds)
                            {
                                if (queuedTypingNormal.Add(key)) todoTypingNormal.Add(difficulty);
                            }
                            else
                            {
                                if (keptKnown?.RatingAt(1.0) == null && queuedTypingNormal.Add(key))
                                    todoTypingNormal.Add(difficulty);
                                if ((keptKnown == null || !CoversRates(keptKnown)) && queuedTypingRemaining.Add(key))
                                    todoTypingRemaining.Add(difficulty);
                            }
                        }
                        else
                        {
                            if (queuedMania.Add(key)) todoMania.Add(difficulty);
                        }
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
                        if (string.IsNullOrEmpty(target.Difficulty.ChartHash)
                            && inFlightStamps.TryGetValue(inFlightKey, out var currentStamp))
                        {
                            if (currentStamp.Length != target.Length || currentStamp.Ticks != target.Ticks)
                                keyGenerations[inFlightKey] = keyGenerations.GetValueOrDefault(inFlightKey) + 1;

                            if (keyGenerations.GetValueOrDefault(inFlightKey) != currentStamp.Generation)
                                staleRetries[inFlightKey] = target.Difficulty;
                        }
                    }

                    typingNormalQueue.Clear();
                    maniaQueue.Clear();
                    typingRemainingQueue.Clear();
                    PruneDeferred(wanted);
                    urgent.RemoveAll(item => !Wanted(item.Difficulty, wanted));
                    foreach (var difficulty in todoTypingNormal) typingNormalQueue.Enqueue(difficulty);
                    foreach (var difficulty in todoMania) maniaQueue.Enqueue(difficulty);
                    foreach (var difficulty in todoTypingRemaining) typingRemainingQueue.Enqueue(difficulty);
                    Volatile.Write(ref pending, QueuedCount);
                    EnsureWorkers();
                    canSaveNow = QueuedCount == 0 && inFlightKeys.Count == 0 && !paused;
                }
                if (canSaveNow) SaveIfChanged();
            }
        }

        // Called with gate held.
        private void PruneDeferred(HashSet<CompactCacheKey> wanted)
        {
            static void Prune<T>(Dictionary<CompactCacheKey, T> map, HashSet<CompactCacheKey> keep)
            {
                if (map.Count == 0) return;
                List<CompactCacheKey>? remove = null;
                foreach (var k in map.Keys)
                {
                    if (!keep.Contains(k))
                    {
                        remove ??= new List<CompactCacheKey>();
                        remove.Add(k);
                    }
                }
                if (remove != null)
                {
                    for (int i = 0; i < remove.Count; i++) map.Remove(remove[i]);
                }
            }

            Prune(deferredUrgent, wanted);
            Prune(deferredTypingNormal, wanted);
            Prune(deferredMania, wanted);
            Prune(deferredTypingRemaining, wanted);
        }

        private bool Wanted(BeatmapDifficulty difficulty, HashSet<CompactCacheKey> wanted)
        {
            string calcId = CalcIdOf(difficulty);
            return wanted.Contains(new CompactCacheKey(calcId, RatingKey.FromDifficulty(difficulty)))
                || wanted.Contains(new CompactCacheKey(calcId, RatingKey.FromPlace(difficulty)));
        }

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
            if (known.At == null || known.At.Count < Rates.Count) return false;
            for (int i = 0; i < RatingBlobCodec.GridSpeedCount; i++)
            {
                if (known.RatingAtIndex(i) == null) return false;
            }
            return true;
        }

        private static IReadOnlyList<double> MissingRates(ChartRatings? known)
        {
            if (known == null || known.At == null || known.At.Count == 0)
                return Rates;
            var missing = new List<double>(RatingBlobCodec.GridSpeedCount);
            for (int i = 0; i < RatingBlobCodec.GridSpeedCount; i++)
            {
                if (known.RatingAtIndex(i) == null)
                    missing.Add(RatingBlobCodec.SpeedAtIndex(i));
            }
            return missing;
        }

        private static bool FitsInputs(SlotEntry entry, BeatmapDifficulty difficulty)
        {
            ChartRatings known = entry.Ratings;
            if (!string.IsNullOrEmpty(known.ChartHash) && !string.IsNullOrEmpty(difficulty.ChartHash)
                && !string.Equals(known.ChartHash, difficulty.ChartHash, StringComparison.Ordinal))
            {
                return false;
            }
            if (entry.RequiresInputCheck && !InputsMatch(known, difficulty))
                return false;
            return true;
        }

        // Called with gate held.
        private void Forget(CompactCacheKey cacheKey, ChartRatings known, CalcInfo calc, string? jsonKey = null)
        {
            if (!TryRemoveSlotEntry(cacheKey, known, out var removedCalc))
                return;
            if (jsonEntries != null && jsonKey != null)
                jsonEntries.TryRemove(KeyValuePair.Create(jsonKey, known));
            keyGenerations[cacheKey] = keyGenerations.GetValueOrDefault(cacheKey) + 1;
            MarkRemoved(cacheKey, removedCalc ?? calc);
            Interlocked.Increment(ref sinceSave);
        }

        // Called with gate held.
        private void Keep(CompactCacheKey cacheKey, ChartRatings ratings, CalcInfo calc, string? jsonKey = null)
        {
            StoreSlotEntry(cacheKey, calc, ratings);
            if (jsonEntries != null && jsonKey != null)
                jsonEntries[jsonKey] = ratings;
            MarkUpserted(cacheKey, calc);
            Interlocked.Increment(ref sinceSave);
        }

        private CompactCacheKey KeyFor(BeatmapDifficulty difficulty, CompactCacheKey key, ChartRatings ratings, out string? jsonKey)
        {
            bool otherNotes = !string.IsNullOrEmpty(ratings.ChartHash) && !string.IsNullOrEmpty(difficulty.ChartHash)
                && (!string.Equals(ratings.ChartHash, difficulty.ChartHash, StringComparison.Ordinal)
                    || (ratings.RatingHash.Length > 0 && !string.Equals(ratings.RatingHash, difficulty.RatingHash, StringComparison.Ordinal)));
            var set = difficulty.ParentSet;
            bool otherFile = set?.ListedFile is { } listed && listed != Stamp(set);
            if (otherNotes || otherFile)
            {
                jsonKey = jsonEntries != null ? PlaceKeyOf(difficulty) : null;
                return new CompactCacheKey(key.CalcId, RatingKey.FromPlace(difficulty));
            }
            jsonKey = jsonEntries != null ? KeyOf(difficulty) : null;
            return key;
        }

        /// <summary>
        /// Makes <paramref name="difficulties"/> (the ones in view, nearest the middle first) the next to be rated at the
        /// currently chosen speed, in place of an earlier call's. Those that already have that speed rated are left out
        /// and at most <see cref="MaxUrgent"/> are kept, so calling it as the list scrolls never grows anything. A chart
        /// the library did not have at the last <see cref="Start"/>, such as one of a scan that still runs, is rated and
        /// kept like any other.
        /// </summary>
        public void Prioritize(IEnumerable<BeatmapDifficulty> difficulties) =>
            Prioritize(difficulties, ActiveRate);

        /// <summary>Like <see cref="Prioritize(IEnumerable{BeatmapDifficulty})"/>, targeting <paramref name="rate"/>.</summary>
        public void Prioritize(IEnumerable<BeatmapDifficulty> difficulties, double rate)
        {
            WaitForLoad();
            double targetRate = NormalizeGridRate(rate);
            var wanted = Unrated(difficulties, targetRate);
            lock (gate) Urge(wanted, targetRate);
        }

        /// <summary>
        /// <see cref="Prioritize(IEnumerable{BeatmapDifficulty})"/> without waiting: false, and nothing changed, while the
        /// queue is busy, as while it is rebuilt for a large library.
        /// </summary>
        internal bool TryPrioritize(IEnumerable<BeatmapDifficulty> difficulties) =>
            TryPrioritize(difficulties, ActiveRate);

        internal bool TryPrioritize(IEnumerable<BeatmapDifficulty> difficulties, double rate)
        {
            if (!loaded) return false;
            double targetRate = NormalizeGridRate(rate);
            var wanted = Unrated(difficulties, targetRate);
            if (!Monitor.TryEnter(gate)) return false;
            try
            {
                Urge(wanted, targetRate);
            }
            finally
            {
                Monitor.Exit(gate);
            }
            return true;
        }

        private List<BeatmapDifficulty> Unrated(IEnumerable<BeatmapDifficulty> difficulties, double targetRate)
        {
            var wanted = new List<BeatmapDifficulty>();
            foreach (var difficulty in difficulties)
            {
                if (wanted.Count >= MaxUrgent) break;
                if (NeedsUrgentRating(difficulty, targetRate)) wanted.Add(difficulty);
            }
            return wanted;
        }

        private bool NeedsUrgentRating(BeatmapDifficulty difficulty, double targetRate)
        {
            if (!TryGet(difficulty, out var known))
                return true;
            if (known.Failed)
                return false;
            if (!supportsPartialSpeeds)
                return false;
            if (difficulty.Mode == GameMode.Typing)
                return known.RatingAt(targetRate) == null;
            return !CoversRates(known);
        }

        // Called with gate held.
        private void Urge(List<BeatmapDifficulty> wanted, double targetRate)
        {
            urgent.Clear();
            deferredUrgent.Clear();
            for (int i = 0; i < wanted.Count; i++)
                urgent.Add(new UrgentWorkItem(wanted[i], targetRate));
            if (activeWantedKeys != null)
            {
                foreach (var difficulty in wanted)
                {
                    string calcId = CalcIdOf(difficulty);
                    activeWantedKeys.Add(new CompactCacheKey(calcId, RatingKey.FromDifficulty(difficulty)));
                    activeWantedKeys.Add(new CompactCacheKey(calcId, RatingKey.FromPlace(difficulty)));
                }
            }
            EnsureWorkers();
        }

        /// <summary>
        /// Rates one difficulty now on the calling thread. A chart that cannot be read comes back <see cref="ChartRatings.Failed"/>;
        /// when only the official calculation fails, the star ratings are null and the Rhythm Ratings are kept.
        /// VSRG charts compute through <see cref="RatingCalculatorRegistry.Default"/>.
        /// </summary>
        public static ChartRatings Rate(BeatmapDifficulty difficulty) =>
            Rate(difficulty, Rates, RatingCalculatorRegistry.Default);

        /// <summary>
        /// Rates one difficulty now on the calling thread using <paramref name="calculators"/> for non-Typing modes.
        /// </summary>
        public static ChartRatings Rate(BeatmapDifficulty difficulty, RatingCalculatorRegistry calculators) =>
            Rate(difficulty, Rates, calculators);

        /// <summary>
        /// Rates one difficulty now on the calling thread at the exact playback speeds in <paramref name="rates"/>.
        /// For Mania charts, prepares once across all speeds (unless the chart contains rolls) and uses distinct-gap
        /// power tables. For RhythmTyper charts, shares hand-placement caches and workspaces across speeds.
        /// </summary>
        public static ChartRatings Rate(BeatmapDifficulty difficulty, IReadOnlyList<double> rates, RatingCalculatorRegistry? calculators = null)
        {
            ArgumentNullException.ThrowIfNull(difficulty);
            ArgumentNullException.ThrowIfNull(rates);
            calculators ??= RatingCalculatorRegistry.Default;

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
                    var sweep = skillsetCalculator.CalculateRateSweep(full, rates);
                    for (int i = 0; i < sweep.Entries.Count; i++)
                    {
                        var entry = sweep.Entries[i];
                        var breakdown = entry.Breakdown;
                        bool rated = double.IsFinite(breakdown.Overall) && breakdown.Overall > 0.0;
                        vsrgRatings.At.Add(new RateRating
                        {
                            Rate = entry.Rate,
                            RrStatus = rated ? RatingStatus.Rated : RatingStatus.Unrated,
                            Rr = rated ? breakdown.Overall : null,
                            Sr = rated ? breakdown.Overall : null,
                            Skillsets = rated ? breakdown.Skillsets : null
                        });
                    }
                    vsrgRatings.WarmGrid();
                    return vsrgRatings;
                }

                for (int i = 0; i < rates.Count; i++)
                {
                    double rate = rates[i];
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
                vsrgRatings.WarmGrid();
                return vsrgRatings;
            }

            if (set == null || full == null) return new ChartRatings { Length = length, WriteTicks = ticks, Failed = true };

            var results = RhythmRating.RateAt(set, full, rates);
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
            for (int i = 0; i < rates.Count; i++)
            {
                double rate = rates[i];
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
            ratings.WarmGrid();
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
            ratings.WarmGrid();
            return ratings;
        }

        private static double? StarRatingAt(BeatmapDifficulty difficulty, BeatmapDifficulty full, double rate, double? overallDifficulty = null)
        {
            try
            {
                if (OfficialModResolver.TryFromRate(rate, ChartRatings.RateTolerance) is { } speed)
                    return overallDifficulty is double od ? OfficialStarRating.Calculate(full, speed, od) : OfficialStarRating.Calculate(full, speed);
                return overallDifficulty is double customOd
                    ? OfficialStarRating.Calculate(full, rate, customOd)
                    : OfficialStarRating.Calculate(full, rate);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NullReferenceException or IndexOutOfRangeException or KeyNotFoundException)
            {
                Console.WriteLine($"[WARN] ERR_RATING_OFFICIAL_FAILED: {PlaceKeyOf(difficulty)}: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Rates <paramref name="difficulty"/> on the calling thread when it has no ratings yet (or is missing
        /// speeds from <see cref="Rates"/>), and keeps the result (visual snapshots rate the charts on screen this
        /// way, so their labels never depend on background progress).
        /// </summary>
        public ChartRatings RateNow(BeatmapDifficulty difficulty)
        {
            WaitForLoad();
            ChartRatings? known = null;
            if (TryGet(difficulty, out var existingKnown))
            {
                if (existingKnown.Failed || !supportsPartialSpeeds || CoversRates(existingKnown))
                    return existingKnown;
                known = existingKnown;
            }

            IReadOnlyList<double> neededRates = supportsPartialSpeeds ? MissingRates(known) : Rates;
            var ratings = RateGuarded(difficulty, neededRates);
            CalcInfo calc = CalcInfoOf(difficulty);
            var baseKey = new CompactCacheKey(calc.Id, RatingKey.FromDifficulty(difficulty));
            var targetKey = KeyFor(difficulty, baseKey, ratings, out string? jsonKey);

            ChartRatings stored;
            bool updated;
            lock (slotWriteLock)
            {
                if (TryGetSlotEntry(targetKey, out var existing)
                    && (!existing.RequiresInputCheck || InputsMatch(existing.Ratings, difficulty)))
                {
                    if (existing.Ratings.Failed || !supportsPartialSpeeds || CoversRates(existing.Ratings))
                    {
                        stored = existing.Ratings;
                        updated = false;
                    }
                    else if (ratings.Failed && !existing.Ratings.Failed && existing.Ratings.At is { Count: > 0 })
                    {
                        stored = existing.Ratings;
                        updated = false;
                    }
                    else
                    {
                        ChartRatings merged = ratings.Failed ? ratings : ChartRatings.Merge(existing.Ratings, ratings);
                        StoreSlotEntry(targetKey, calc, merged);
                        if (jsonEntries != null && jsonKey != null)
                            jsonEntries[jsonKey] = merged;
                        stored = merged;
                        updated = true;
                    }
                }
                else
                {
                    ChartRatings finalRatings = targetKey == baseKey && known != null && !known.Failed && !ratings.Failed
                        ? ChartRatings.Merge(known, ratings)
                        : ratings;
                    StoreSlotEntry(targetKey, calc, finalRatings);
                    if (jsonEntries != null && jsonKey != null)
                        jsonEntries[jsonKey] = finalRatings;
                    stored = finalRatings;
                    updated = true;
                }
            }

            if (updated)
            {
                MarkUpserted(targetKey, calc);
                Interlocked.Increment(ref progress);
                Interlocked.Increment(ref sinceSave);
            }
            return stored;
        }

        private ChartRatings RateGuarded(BeatmapDifficulty difficulty, IReadOnlyList<double> rates)
        {
            try
            {
                ChartRatings result = rater(difficulty, rates);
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
                    result.WarmGrid();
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
            if (paused || !loaded) return;
            workers.RemoveAll(t => !t.IsAlive);
            int wanted = Math.Min(workerCount, QueuedCount + urgent.Count);
            while (workers.Count < wanted && !stop.IsCancellationRequested)
            {
                var thread = new Thread(Work) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "chart rating" };
                workers.Add(thread);
                thread.Start();
            }
        }

        // Called with gate held; null when nothing is left, in which case the calling worker has left the worker list.
        private (BeatmapDifficulty? Difficulty, CompactCacheKey Key, CalcInfo? Calc, IReadOnlyList<double>? RatesToCompute, int Generation) TakeNext()
        {
            // Tier 1: visible/prioritized rows at the currently chosen speed.
            while (urgent.Count > 0)
            {
                UrgentWorkItem item = urgent[0];
                urgent.RemoveAt(0);
                if (TryClaim(item.Difficulty, WorkTier.Urgent, item.TargetRate, out var key, out var calc, out var ratesToCompute, out int generation))
                    return (item.Difficulty, key, calc, ratesToCompute, generation);
            }

            // Tier 2: RhythmTyper charts at 1.00x first.
            while (typingNormalQueue.Count > 0)
            {
                BeatmapDifficulty difficulty = typingNormalQueue.Dequeue();
                bool claimed = TryClaim(difficulty, WorkTier.TypingNormal, 1.0, out var key, out var calc, out var ratesToCompute, out int generation);
                Volatile.Write(ref pending, QueuedCount);
                if (claimed) return (difficulty, key, calc, ratesToCompute, generation);
            }

            // Tier 3: Mania charts across all 31 speeds in a single job.
            while (maniaQueue.Count > 0)
            {
                BeatmapDifficulty difficulty = maniaQueue.Dequeue();
                bool claimed = TryClaim(difficulty, WorkTier.ManiaAllSpeeds, 1.0, out var key, out var calc, out var ratesToCompute, out int generation);
                Volatile.Write(ref pending, QueuedCount);
                if (claimed) return (difficulty, key, calc, ratesToCompute, generation);
            }

            // Tier 4: RhythmTyper charts for the remaining speeds on the 31-speed grid.
            while (typingRemainingQueue.Count > 0)
            {
                BeatmapDifficulty difficulty = typingRemainingQueue.Dequeue();
                bool claimed = TryClaim(difficulty, WorkTier.TypingRemaining, 1.0, out var key, out var calc, out var ratesToCompute, out int generation);
                Volatile.Write(ref pending, QueuedCount);
                if (claimed) return (difficulty, key, calc, ratesToCompute, generation);
            }

            workers.Remove(Thread.CurrentThread);
            return (null, default, null, null, 0);
        }

        // Called with gate held.
        private bool TryClaim(
            BeatmapDifficulty difficulty,
            WorkTier tier,
            double targetRate,
            out CompactCacheKey key,
            out CalcInfo calc,
            out IReadOnlyList<double> ratesToCompute,
            out int generation)
        {
            calc = CalcInfoOf(difficulty);
            key = new CompactCacheKey(calc.Id, RatingKey.FromDifficulty(difficulty));
            ratesToCompute = Rates;
            generation = 0;

            bool hasKnown = TryGet(difficulty, out var known);
            if (!supportsPartialSpeeds)
            {
                if (hasKnown) return false;
                ratesToCompute = Rates;
            }
            else
            {
                if (hasKnown && known.Failed)
                    return false;

                switch (tier)
                {
                    case WorkTier.Urgent:
                        if (difficulty.Mode == GameMode.Typing)
                        {
                            if (hasKnown && known.RatingAt(targetRate) != null)
                                return false;
                            ratesToCompute = SingleRateArray(targetRate);
                        }
                        else
                        {
                            if (hasKnown && CoversRates(known))
                                return false;
                            ratesToCompute = Rates;
                        }
                        break;
                    case WorkTier.TypingNormal:
                        if (hasKnown && known.RatingAt(1.0) != null)
                            return false;
                        ratesToCompute = SingleRateArray(1.0);
                        break;
                    case WorkTier.ManiaAllSpeeds:
                        if (hasKnown && CoversRates(known))
                            return false;
                        ratesToCompute = Rates;
                        break;
                    case WorkTier.TypingRemaining:
                        IReadOnlyList<double> missing = MissingRates(hasKnown ? known : null);
                        if (missing.Count == 0)
                            return false;
                        ratesToCompute = missing;
                        break;
                }
            }

            if (!inFlightKeys.Add(key))
            {
                // Another worker is currently rating this chart (e.g., 1.00x); defer this tier so it runs
                // immediately once the in-flight job finishes rather than being dropped.
                switch (tier)
                {
                    case WorkTier.Urgent:
                        deferredUrgent[key] = new UrgentWorkItem(difficulty, targetRate);
                        break;
                    case WorkTier.TypingNormal:
                        deferredTypingNormal[key] = difficulty;
                        break;
                    case WorkTier.ManiaAllSpeeds:
                        deferredMania[key] = difficulty;
                        break;
                    case WorkTier.TypingRemaining:
                        deferredTypingRemaining[key] = difficulty;
                        break;
                }
                return false;
            }
            var (length, ticks) = string.IsNullOrEmpty(difficulty.ChartHash) && difficulty.ParentSet != null
                ? Stamp(difficulty.ParentSet)
                : (0L, 0L);
            generation = keyGenerations.GetValueOrDefault(key);
            inFlightStamps[key] = (length, ticks, generation);
            return true;
        }

        // Called with gate held.
        private void RequeueStaleDifficulty(BeatmapDifficulty latest)
        {
            if (latest.Mode == GameMode.Typing)
            {
                typingNormalQueue.Enqueue(latest);
                if (supportsPartialSpeeds)
                    typingRemainingQueue.Enqueue(latest);
            }
            else
            {
                maniaQueue.Enqueue(latest);
            }
        }

        // Called with gate held.
        private void ReleaseDeferred(CompactCacheKey key)
        {
            if (deferredUrgent.Remove(key, out var du) && NeedsUrgentRating(du.Difficulty, du.TargetRate))
                urgent.Insert(0, du);
            if (deferredTypingNormal.Remove(key, out var dn))
                typingNormalQueue.Enqueue(dn);
            if (deferredMania.Remove(key, out var dm))
                maniaQueue.Enqueue(dm);
            if (deferredTypingRemaining.Remove(key, out var dr))
                typingRemainingQueue.Enqueue(dr);
        }

        private void Work()
        {
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    BeatmapDifficulty? difficulty;
                    CompactCacheKey key = default;
                    CalcInfo? calc = null;
                    IReadOnlyList<double>? ratesToCompute = null;
                    int claimedGeneration = 0;
                    bool shouldSave = false;
                    lock (gate)
                    {
                        while (paused && !stop.IsCancellationRequested) Monitor.Wait(gate);
                        if (stop.IsCancellationRequested)
                        {
                            workers.Remove(Thread.CurrentThread);
                            difficulty = null;
                        }
                        else
                        {
                            (difficulty, key, calc, ratesToCompute, claimedGeneration) = TakeNext();
                        }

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
                        result = RateGuarded(difficulty, ratesToCompute!);
                    }
                    finally
                    {
                        lock (gate)
                        {
                            inFlightKeys.Remove(key);
                            inFlightStamps.Remove(key);
                            if (result != null && calc != null)
                            {
                                bool removedWhileInFlight = activeWantedKeys != null
                                    && !activeWantedKeys.Contains(key) && !Wanted(difficulty, activeWantedKeys);
                                bool staleGeneration = keyGenerations.GetValueOrDefault(key) != claimedGeneration;
                                if (removedWhileInFlight)
                                {
                                    deferredUrgent.Remove(key);
                                    deferredTypingNormal.Remove(key);
                                    deferredMania.Remove(key);
                                    deferredTypingRemaining.Remove(key);
                                    TryRemoveSlotEntry(key, null, out var removedCalc);
                                    if (jsonEntries != null)
                                        jsonEntries.TryRemove(KeyOf(difficulty), out _);
                                    MarkRemoved(key, removedCalc ?? calc);
                                    Interlocked.Increment(ref sinceSave);
                                }
                                else if (staleGeneration)
                                {
                                    deferredUrgent.Remove(key);
                                    deferredTypingNormal.Remove(key);
                                    deferredMania.Remove(key);
                                    deferredTypingRemaining.Remove(key);
                                    if (staleRetries.Remove(key, out var latest) && !keyToSlot.ContainsKey(key))
                                    {
                                        RequeueStaleDifficulty(latest);
                                        Volatile.Write(ref pending, QueuedCount);
                                        EnsureWorkers();
                                    }
                                }
                                else
                                {
                                    var targetKey = KeyFor(difficulty, key, result, out string? jsonKey);
                                    bool wasComplete = false;
                                    bool storedUpdated = true;
                                    ChartRatings toStore = result;
                                    lock (slotWriteLock)
                                    {
                                        if (TryGetSlotEntry(targetKey, out var existingEntry)
                                            && (!existingEntry.RequiresInputCheck || InputsMatch(existingEntry.Ratings, difficulty)))
                                        {
                                            wasComplete = existingEntry.Ratings.Failed || CoversRates(existingEntry.Ratings);
                                            if (result.Failed && !existingEntry.Ratings.Failed && existingEntry.Ratings.At is { Count: > 0 })
                                            {
                                                toStore = existingEntry.Ratings;
                                                storedUpdated = false;
                                            }
                                            else if (!result.Failed && !existingEntry.Ratings.Failed)
                                            {
                                                toStore = ChartRatings.Merge(existingEntry.Ratings, result);
                                            }
                                        }
                                        if (storedUpdated)
                                            Keep(targetKey, toStore, calc, jsonKey);
                                    }
                                    if (storedUpdated)
                                    {
                                        Interlocked.Increment(ref progress);
                                        if (!supportsPartialSpeeds || (!wasComplete && (toStore.Failed || CoversRates(toStore))))
                                            Interlocked.Increment(ref computed);
                                    }

                                    ReleaseDeferred(key);
                                    Volatile.Write(ref pending, QueuedCount);
                                    if (QueuedCount > 0 || urgent.Count > 0)
                                        EnsureWorkers();
                                }
                            }
                            else
                            {
                                ReleaseDeferred(key);
                                Volatile.Write(ref pending, QueuedCount);
                                if (QueuedCount > 0 || urgent.Count > 0)
                                    EnsureWorkers();
                            }

                            int pendingSave = Volatile.Read(ref sinceSave);
                            if (pendingSave > 0 && !paused && !stop.IsCancellationRequested && CanPersist)
                            {
                                int threshold = store != null ? StoreSaveEvery : Math.Max(SaveEvery, keyToSlot.Count / 10);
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
                Console.WriteLine($"[ERROR] ERR_RATING_WORKER_FAILED: {ex.GetType().Name}: {ex.Message}");
                lock (gate) workers.Remove(Thread.CurrentThread);
            }
        }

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

        private void Load(CancellationToken cancel = default)
        {
            if (store != null)
            {
                try
                {
                    if (cancel.IsCancellationRequested) return;
                    CalcInfo typingCalc = RatingCatalog.ForTyping(modelFingerprint);
                    foreach (var (key, value) in store.LoadPartial(modelFingerprint, OfficialFormulas.CacheVersion, Rates, cancel))
                    {
                        if (cancel.IsCancellationRequested) return;
                        var ck = new CompactCacheKey(typingCalc.Id, key);
                        if (value?.At != null && !value.At.Contains(null!) && !keyToSlot.ContainsKey(ck))
                            StoreSlotEntry(ck, typingCalc, value, onlyIfAbsent: true);
                    }

                    foreach (var calculator in calculators.Calculators)
                    {
                        if (cancel.IsCancellationRequested) return;
                        string engine = calculator is MultiKeyRatingCalculator
                            ? RatingCatalog.ManiaMultiKeyEngine
                            : calculator is VsrgBaselineRatingCalculator
                                ? RatingCatalog.ManiaBaselineEngine
                                : calculator.CalcId;

                        foreach (var item in store.LoadPartialForEngine(
                            engine,
                            calculator.CalcVersion,
                            Rates,
                            candidate => MatchesActiveCalculator(candidate, calculator),
                            cancel))
                        {
                            if (cancel.IsCancellationRequested) return;
                            var ck = new CompactCacheKey(item.Calculator.Id, item.RatingKey);
                            if (item.Ratings?.At != null && !item.Ratings.At.Contains(null!) && !keyToSlot.ContainsKey(ck))
                                StoreSlotEntry(ck, item.Calculator, item.Ratings, onlyIfAbsent: true);
                        }
                    }
                }
                catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or ObjectDisposedException)
                {
                    if (!cancel.IsCancellationRequested)
                        Console.WriteLine($"[WARN] ERR_RATING_CACHE_UNREADABLE: {store.Database.DatabasePath}: {ex.Message}; rating again");
                }
                return;
            }

            if (string.IsNullOrEmpty(path) || !File.Exists(path) || jsonEntries == null) return;
            try
            {
                var file = JsonConvert.DeserializeObject<CacheFile>(File.ReadAllText(path));
                if (file == null || file.Version != FileVersion || file.Model != modelFingerprint || file.Official != OfficialFormulas.CacheVersion) return;
                if (file.RateList == null || file.Entries == null || !SameRates(file.RateList, Rates)) return;
                CalcInfo typingCalc = RatingCatalog.ForTyping(modelFingerprint);
                foreach (var (key, value) in file.Entries)
                {
                    if (value?.At != null && !value.At.Contains(null!))
                    {
                        jsonEntries[key] = value;
                        if (RatingKey.TryFromJsonEntry(key, value, out var rk) && rk.IsValid)
                            StoreSlotEntry(new CompactCacheKey(typingCalc.Id, rk), typingCalc, value, requiresInputCheck: true);
                    }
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
            if (string.IsNullOrEmpty(path) || jsonEntries == null) return;
            var file = new CacheFile
            {
                Version = FileVersion,
                Model = modelFingerprint,
                Official = OfficialFormulas.CacheVersion,
                RateList = Rates.ToList(),
                Entries = jsonEntries
            };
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

        private static bool MatchesActiveCalculator(CalcInfo candidate, IRatingCalculator calculator)
        {
            if (!string.Equals(candidate.ModelSha256, "", StringComparison.Ordinal))
                return false;
            if (candidate.Decimals != RatingCatalog.DefaultDecimals)
                return false;

            IReadOnlyList<RatingSlot> expectedSlots = calculator is ISkillsetRatingCalculator
                ? (IsScratchCalcId(candidate.Id) ? RatingCatalog.ManiaScratchSlots : RatingCatalog.ManiaNonScratchSlots)
                : Array.Empty<RatingSlot>();

            if (candidate.Slots.Count != expectedSlots.Count)
                return false;
            for (int i = 0; i < expectedSlots.Count; i++)
            {
                if (!string.Equals(candidate.Slots[i].Key, expectedSlots[i].Key, StringComparison.Ordinal))
                    return false;
            }
            return true;
        }

        private static bool IsScratchCalcId(string calcId)
        {
            if (!calcId.StartsWith("mania-", StringComparison.Ordinal))
                return false;
            int k = calcId.IndexOf('k', 6);
            if (k < 0 || k == calcId.Length - 1)
                return false;
            int end = calcId.IndexOf('-', k + 1);
            if (end < 0)
                end = calcId.Length;
            if (end <= k + 1)
                return false;
            for (int i = k + 1; i < end; i++)
            {
                if (!char.IsAsciiDigit(calcId[i]))
                    return false;
            }
            return true;
        }

        private string CalcIdOf(BeatmapDifficulty difficulty)
        {
            if (difficulty.Mode == GameMode.Typing)
                return RatingCatalog.TypingCalcId;

            var calculator = calculators.Resolve(difficulty.Mode, difficulty.KeyCount);
            if (calculator == null || calculator is MultiKeyRatingCalculator)
                return RatingCatalog.CalcIdFor(difficulty.Keymode);
            return RatingCatalog.ForKeymode(difficulty.Keymode, engineOverride: calculator).Id;
        }

        private CalcInfo CalcInfoOf(BeatmapDifficulty difficulty)
        {
            if (difficulty.Mode == GameMode.Typing)
                return RatingCatalog.ForTyping(modelFingerprint);

            var calculator = calculators.Resolve(difficulty.Mode, difficulty.KeyCount);
            return RatingCatalog.ForKeymode(difficulty.Keymode, engineOverride: calculator);
        }

        private void MarkUpserted(CompactCacheKey key, CalcInfo calc)
        {
            if (store == null) return;
            lock (dirtyLock)
            {
                dirtyRemovals.Remove(key);
                dirtyUpserts[key] = calc;
            }
        }

        private void MarkRemoved(CompactCacheKey key, CalcInfo calc)
        {
            if (store == null) return;
            lock (dirtyLock)
            {
                dirtyUpserts.Remove(key);
                dirtyRemovals[key] = calc;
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

            List<KeyValuePair<CompactCacheKey, CalcInfo>> upsertPairs;
            List<KeyValuePair<CompactCacheKey, CalcInfo>> removedPairs;
            lock (dirtyLock)
            {
                if (dirtyUpserts.Count == 0 && dirtyRemovals.Count == 0)
                    return;
                upsertPairs = new List<KeyValuePair<CompactCacheKey, CalcInfo>>(dirtyUpserts);
                removedPairs = new List<KeyValuePair<CompactCacheKey, CalcInfo>>(dirtyRemovals);
                dirtyUpserts.Clear();
                dirtyRemovals.Clear();
            }

            CalcInfo starsCalc = RatingCatalog.ForOfficialStars(OfficialFormulas.CacheVersion);
            var grouped = new Dictionary<string, (CalcInfo Calc, List<PackedChartRatingRow> Upserts, List<RatingKey> Removals)>(StringComparer.Ordinal);

            (CalcInfo Calc, List<PackedChartRatingRow> Upserts, List<RatingKey> Removals) Bucket(CalcInfo calc)
            {
                string bucketKey = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{calc.Id}\0{calc.Version}\0{calc.Revision}\0{calc.Engine}\0{calc.Scale}\0{calc.Decimals}\0{RatingCatalog.SerializeSlotsJson(calc.Slots)}\0{calc.ModelSha256}");
                if (!grouped.TryGetValue(bucketKey, out var b))
                {
                    b = (calc, new List<PackedChartRatingRow>(), new List<RatingKey>());
                    grouped[bucketKey] = b;
                }
                return b;
            }

            for (int i = 0; i < removedPairs.Count; i++)
            {
                var (ck, calc) = removedPairs[i];
                Bucket(calc).Removals.Add(ck.Key);
                if (string.Equals(calc.Id, RatingCatalog.TypingCalcId, StringComparison.Ordinal))
                    Bucket(starsCalc).Removals.Add(ck.Key);
            }

            for (int i = 0; i < upsertPairs.Count; i++)
            {
                var (ck, calc) = upsertPairs[i];
                bool isTyping = string.Equals(calc.Id, RatingCatalog.TypingCalcId, StringComparison.Ordinal);
                if (TryGetSlotEntry(ck, out var entry))
                {
                    Bucket(calc).Upserts.Add(RatingStore.EncodeRow(calc, ck.Key, entry.Ratings, forOfficialStars: false));
                    if (isTyping)
                    {
                        if (!entry.Ratings.Failed)
                            Bucket(starsCalc).Upserts.Add(RatingStore.EncodeRow(starsCalc, ck.Key, entry.Ratings, forOfficialStars: true));
                        else
                            Bucket(starsCalc).Removals.Add(ck.Key);
                    }
                }
                else
                {
                    Bucket(calc).Removals.Add(ck.Key);
                    if (isTyping)
                        Bucket(starsCalc).Removals.Add(ck.Key);
                }
            }

            var batches = new List<(CalcInfo, IReadOnlyList<PackedChartRatingRow>, IReadOnlyList<RatingKey>)>(grouped.Count);
            foreach (var b in grouped.Values)
                batches.Add((b.Calc, b.Upserts, b.Removals));

            try
            {
                store.SavePackedBatches(batches);
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or ObjectDisposedException or InvalidOperationException)
            {
                lock (dirtyLock)
                {
                    foreach (var (ck, calc) in upsertPairs)
                    {
                        if (!dirtyRemovals.ContainsKey(ck))
                            dirtyUpserts.TryAdd(ck, calc);
                    }
                    foreach (var (ck, calc) in removedPairs)
                    {
                        if (!dirtyUpserts.ContainsKey(ck))
                            dirtyRemovals.TryAdd(ck, calc);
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
            WaitForLoad();
            List<Thread> running;
            lock (gate)
            {
                Monitor.PulseAll(gate);
                running = workers.ToList();
            }
            var waited = Stopwatch.StartNew();
            foreach (var thread in running)
            {
                var left = JoinTimeout - waited.Elapsed;
                thread.Join(left > TimeSpan.Zero ? left : TimeSpan.Zero);
            }
            SaveIfChanged();
        }
    }
}
