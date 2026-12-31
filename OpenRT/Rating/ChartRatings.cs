using System;
using System.Collections.Generic;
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

        /// <summary>
        /// The ratings at exactly <paramref name="rate"/> (within <see cref="RateTolerance"/>), or null when that rate was not
        /// rated or the chart <see cref="Failed"/>. A rate between two rated ones is not interpolated here.
        /// </summary>
        public RateRating? RatingAt(double rate)
        {
            foreach (var entry in At)
            {
                if (Math.Abs(entry.Rate - rate) <= RateTolerance) return entry;
            }
            return null;
        }
    }
}
