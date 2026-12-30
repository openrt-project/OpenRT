using System;
using System.Collections.Generic;
using System.Threading;
using Newtonsoft.Json;

namespace OpenRT.Rating
{
    /// <summary>One difficulty's ratings at one playback rate.</summary>
    public sealed class RateRating
    {
        /// <summary>The playback rate: 1 is normal speed, 1.5 double time, 0.75 half time.</summary>
        [JsonProperty("rate")] public double Rate { get; set; }

        /// <summary>Rhythm Rating; null unless <see cref="RrStatus"/> is <see cref="RatingStatus.Rated"/>.</summary>
        [JsonProperty("rr")] public double? Rr { get; set; }

        /// <summary>Whether the chart has a Rhythm Rating at this rate, is beyond human play there, or could not be rated.</summary>
        [JsonProperty("rrStatus", DefaultValueHandling = DefaultValueHandling.Ignore)] public RatingStatus RrStatus { get; set; }

        /// <summary>
        /// The official star rating, with the formula version in <see cref="Official.OfficialFormulas.FormulaVersion"/>;
        /// null when the official calculation failed on this chart.
        /// </summary>
        [JsonProperty("sr")] public double? Sr { get; set; }

        /// <summary>Optional per-skillset difficulty breakdown for VSRG calculators; null for Typing charts.</summary>
        [JsonProperty("skillsets", NullValueHandling = NullValueHandling.Ignore)] public SkillsetRatings? Skillsets { get; set; }

        // The numbers as shown, written on first display and kept so that drawing a row does not write them again. Two
        // threads may write the same number, which is harmless: the strings are equal.
        [JsonIgnore] internal string? RrText { get; set; }
        [JsonIgnore] internal string? SrText { get; set; }
    }

    /// <summary>
    /// A difficulty's ratings at every rate the cache works out. The rates are stored with the values, so a cache that
    /// rates more rates later only has more entries in <see cref="At"/>.
    /// </summary>
    public sealed class ChartRatings
    {
        /// <summary>The largest difference between two rates that still counts as the same rate.</summary>
        public const double RateTolerance = 1e-6;

        /// <summary>The archive's size and write time when the ratings were made; a different archive is rated again.</summary>
        [JsonProperty("length")] public long Length { get; set; }
        [JsonProperty("ticks")] public long WriteTicks { get; set; }

        /// <summary>Optional content hash of the rated difficulty for hash-indexed VSRG skillset lookups.</summary>
        [JsonProperty("chartHash", DefaultValueHandling = DefaultValueHandling.Ignore)] public string ChartHash { get; set; } = "";

        /// <summary>Overall difficulty the stored rating was calculated from, or null when unrecorded.</summary>
        [JsonProperty("od", DefaultValueHandling = DefaultValueHandling.Ignore)] public double? OverallDifficulty { get; set; }

        /// <summary>Primary chart tempo (BPM) the stored rating was calculated from, or null when unrecorded.</summary>
        [JsonProperty("bpm", DefaultValueHandling = DefaultValueHandling.Ignore)] public double? TempoBpm { get; set; }

        /// <summary>Compact hash of the chart timing points the stored rating was calculated from, or empty.</summary>
        [JsonProperty("timingHash", DefaultValueHandling = DefaultValueHandling.Ignore)] public string TimingHash { get; set; } = "";

        /// <summary>
        /// The <see cref="Rating.RatingHash"/> of the chart as it was read for the rating. It is part of the key the ratings are
        /// kept under and is not stored with them.
        /// </summary>
        [JsonIgnore] public string RatingHash { get; set; } = "";

        /// <summary>
        /// The chart could not be read or rated; it has no ratings and is not tried again until its archive changes.
        /// </summary>
        [JsonProperty("failed", DefaultValueHandling = DefaultValueHandling.Ignore)] public bool Failed { get; set; }

        /// <summary>The ratings by rate, empty when <see cref="Failed"/>.</summary>
        [JsonProperty("at")] public List<RateRating> At { get; set; } = new();

        // Lazy O(1) index over the 31 standard grid speeds (0.50x..2.00x, 0.05x step) so speed switches
        // and frame-thread reads never linearly scan At or allocate.
        [JsonIgnore] private volatile RateRating?[]? gridBySpeed;
        [JsonIgnore] private int gridBuiltCount = -1;

        /// <summary>Pre-builds the O(1) grid speed table so the first frame-thread read allocates nothing.</summary>
        internal void WarmGrid()
        {
            if (Failed || At == null) return;
            int count = At.Count;
            if (Volatile.Read(ref gridBuiltCount) != count || gridBySpeed == null)
                BuildGrid(count);
        }

        /// <summary>
        /// O(1) lookup by grid speed index (0..30 for 0.50x..2.00x in 0.05x steps); returns null when
        /// the chart failed or that speed has not been calculated yet.
        /// </summary>
        internal RateRating? RatingAtIndex(int speedIndex)
        {
            if (Failed || (uint)speedIndex >= RatingBlobCodec.GridSpeedCount)
                return null;
            List<RateRating>? list = At;
            if (list == null || list.Count == 0)
                return null;
            int count = list.Count;
            int built = Volatile.Read(ref gridBuiltCount);
            RateRating?[]? grid = gridBySpeed;
            if (built != count || grid == null)
                grid = BuildGrid(count);
            return grid[speedIndex];
        }

        private RateRating?[] BuildGrid(int count)
        {
            var grid = new RateRating?[RatingBlobCodec.GridSpeedCount];
            List<RateRating> list = At;
            int limit = Math.Min(count, list.Count);
            for (int i = 0; i < limit; i++)
            {
                RateRating? entry = list[i];
                if (entry != null && RatingBlobCodec.TryGetSpeedIndex(entry.Rate, out int idx))
                    grid[idx] = entry;
            }
            gridBySpeed = grid;
            Volatile.Write(ref gridBuiltCount, limit);
            return grid;
        }

        /// <summary>
        /// The ratings at exactly <paramref name="rate"/> (within <see cref="RateTolerance"/>), or null when that rate was not
        /// rated or the chart <see cref="Failed"/>. A rate between two rated ones is not interpolated here.
        /// </summary>
        public RateRating? RatingAt(double rate)
        {
            if (Failed || At == null || At.Count == 0)
                return null;
            if (RatingBlobCodec.TryGetSpeedIndex(rate, out int idx))
                return RatingAtIndex(idx);
            for (int i = 0; i < At.Count; i++)
            {
                var entry = At[i];
                if (entry != null && Math.Abs(entry.Rate - rate) <= RateTolerance) return entry;
            }
            return null;
        }

        /// <summary>
        /// Returns a new immutable <see cref="ChartRatings"/> combining all calculated speeds from
        /// <paramref name="existing"/> and <paramref name="incoming"/> without mutating either input.
        /// </summary>
        internal static ChartRatings Merge(ChartRatings existing, ChartRatings incoming)
        {
            var byGrid = new RateRating?[RatingBlobCodec.GridSpeedCount];
            List<RateRating>? extra = null;

            void AddEntries(List<RateRating>? source)
            {
                if (source == null) return;
                for (int i = 0; i < source.Count; i++)
                {
                    RateRating? entry = source[i];
                    if (entry == null) continue;
                    if (RatingBlobCodec.TryGetSpeedIndex(entry.Rate, out int idx))
                    {
                        byGrid[idx] = entry;
                        continue;
                    }
                    extra ??= new List<RateRating>();
                    int replaced = -1;
                    for (int j = 0; j < extra.Count; j++)
                    {
                        if (Math.Abs(extra[j].Rate - entry.Rate) <= RateTolerance)
                        {
                            replaced = j;
                            break;
                        }
                    }
                    if (replaced >= 0) extra[replaced] = entry;
                    else extra.Add(entry);
                }
            }

            AddEntries(existing.At);
            AddEntries(incoming.At);

            int total = extra?.Count ?? 0;
            for (int i = 0; i < byGrid.Length; i++)
            {
                if (byGrid[i] != null) total++;
            }

            var mergedAt = new List<RateRating>(total);
            for (int i = 0; i < byGrid.Length; i++)
            {
                if (byGrid[i] is { } gridEntry)
                    mergedAt.Add(gridEntry);
            }
            if (extra != null)
            {
                for (int i = 0; i < extra.Count; i++)
                    mergedAt.Add(extra[i]);
            }

            var merged = new ChartRatings
            {
                Length = incoming.Length != 0 || incoming.WriteTicks != 0 ? incoming.Length : existing.Length,
                WriteTicks = incoming.Length != 0 || incoming.WriteTicks != 0 ? incoming.WriteTicks : existing.WriteTicks,
                ChartHash = !string.IsNullOrEmpty(incoming.ChartHash) ? incoming.ChartHash : existing.ChartHash,
                RatingHash = !string.IsNullOrEmpty(incoming.RatingHash) ? incoming.RatingHash : existing.RatingHash,
                OverallDifficulty = incoming.OverallDifficulty ?? existing.OverallDifficulty,
                TempoBpm = incoming.TempoBpm ?? existing.TempoBpm,
                TimingHash = !string.IsNullOrEmpty(incoming.TimingHash) ? incoming.TimingHash : existing.TimingHash,
                Failed = false,
                At = mergedAt
            };
            merged.gridBySpeed = byGrid;
            Volatile.Write(ref merged.gridBuiltCount, mergedAt.Count);
            return merged;
        }
    }
}
