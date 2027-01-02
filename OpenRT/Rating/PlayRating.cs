using System;
using System.Collections.Generic;
using System.Globalization;
using OpenRT.Beatmaps;
using OpenRT.Rating.Official;

namespace OpenRT.Rating
{
    /// <summary>A play's hit counts per judgment tier, as the score processor keeps them.</summary>
    public readonly record struct JudgmentCounts(int Marvelous, int Perfect, int Great, int Good, int Bad, int Miss);

    /// <summary>Structured outcome of computing the results tile rating for a play.</summary>
    public readonly record struct PlayRatingOutcome(string? Number, string? ErrorCode = null, string? ErrorMessage = null)
    {
        public bool HasError => ErrorCode != null;
    }

    /// <summary>
    /// The number the results screen shows for a play: the Rhythm Score, or with the official ratings on, the official
    /// performance points (pp).
    /// </summary>
    public static class PlayRating
    {
        public const string PerformanceFailedCode = "ERR_RATING_PERFORMANCE_FAILED";

        /// <summary>
        /// The official formula judges a play in three hit tiers (perfect, good, ok) and misses; OpenRT has five hit tiers.
        /// They map in rank order: marvelous and perfect to perfect, great to good, good and bad to ok. The formula reads only
        /// the miss count and the total of the four, so the split between the hit tiers does not change the result.
        /// </summary>
        public static OfficialJudgments ToOfficial(JudgmentCounts counts) =>
            new(counts.Marvelous + counts.Perfect, counts.Great, counts.Good + counts.Bad, counts.Miss);

        /// <summary>
        /// Computes the formatted results-tile rating and any diagnostic error for a play of a loaded <paramref name="difficulty"/>
        /// at playback <paramref name="rate"/>.
        /// </summary>
        public static PlayRatingOutcome Evaluate(bool official, BeatmapSet set, BeatmapDifficulty difficulty, double rate, double accuracy, JudgmentCounts counts,
            double? overallDifficulty = null)
        {
            if (!official)
            {
                var rating = RhythmRating.Rate(set, difficulty, rate);
                return new PlayRatingOutcome(rating.Rr is double rr ? Format(RhythmScore.Calculate(rr, accuracy)) : null);
            }

            try
            {
                var officialJudgments = ToOfficial(counts);
                double pp;
                if (OfficialModResolver.TryFromRate(rate) is { } speed)
                {
                    pp = overallDifficulty is double od
                        ? OfficialPerformance.Calculate(difficulty, accuracy, officialJudgments, speed, od)
                        : OfficialPerformance.Calculate(difficulty, accuracy, officialJudgments, speed);
                }
                else if (overallDifficulty is double customOd)
                {
                    pp = OfficialPerformance.Calculate(difficulty, accuracy, officialJudgments, rate, customOd);
                }
                else
                {
                    pp = OfficialPerformance.Calculate(difficulty, accuracy, officialJudgments, rate);
                }
                return new PlayRatingOutcome(Format(pp));
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NullReferenceException or IndexOutOfRangeException or KeyNotFoundException)
            {
                return new PlayRatingOutcome(null, PerformanceFailedCode, ex.Message);
            }
        }

        /// <summary>
        /// Computes the formatted results-tile rating and any diagnostic error using an explicit <see cref="OfficialMods"/> speed value.
        /// </summary>
        public static PlayRatingOutcome Evaluate(bool official, BeatmapSet set, BeatmapDifficulty difficulty, double rate, double accuracy, JudgmentCounts counts, OfficialMods mods,
            double? overallDifficulty = null)
        {
            if (!official)
            {
                var rating = RhythmRating.Rate(set, difficulty, rate);
                return new PlayRatingOutcome(rating.Rr is double rr ? Format(RhythmScore.Calculate(rr, accuracy)) : null);
            }

            try
            {
                double pp = overallDifficulty is double od
                    ? OfficialPerformance.Calculate(difficulty, accuracy, ToOfficial(counts), mods, od)
                    : OfficialPerformance.Calculate(difficulty, accuracy, ToOfficial(counts), mods);
                return new PlayRatingOutcome(Format(pp));
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NullReferenceException or IndexOutOfRangeException or KeyNotFoundException)
            {
                return new PlayRatingOutcome(null, PerformanceFailedCode, ex.Message);
            }
        }

        /// <summary>
        /// The number of the tile for a play of a loaded <paramref name="difficulty"/> at playback <paramref name="rate"/>, with two
        /// decimals; null when the chart has no Rhythm Rating at that rate or the official calculation fails (reported through
        /// <paramref name="onWarning"/> when provided). Rating takes a fraction of a second, so call it off the frame thread.
        /// </summary>
        /// <param name="accuracy">The play's accuracy in percent, 0 to 100.</param>
        /// <param name="overallDifficulty">The OD override the play was judged at, or null for the chart's own; ignored for the Rhythm Score.</param>
        public static string? NumberFor(bool official, BeatmapSet set, BeatmapDifficulty difficulty, double rate, double accuracy, JudgmentCounts counts,
            double? overallDifficulty = null, Action<string>? onWarning = null)
        {
            var outcome = Evaluate(official, set, difficulty, rate, accuracy, counts, overallDifficulty);
            if (outcome.HasError)
                onWarning?.Invoke($"[WARN] {outcome.ErrorCode}: {difficulty.Name}: {outcome.ErrorMessage}");
            return outcome.Number;
        }

        /// <summary>
        /// The number of the tile for a play of a loaded <paramref name="difficulty"/> at playback <paramref name="rate"/>
        /// using an explicit <see cref="OfficialMods"/> speed value for official pp.
        /// </summary>
        public static string? NumberFor(bool official, BeatmapSet set, BeatmapDifficulty difficulty, double rate, double accuracy, JudgmentCounts counts, OfficialMods mods,
            double? overallDifficulty = null, Action<string>? onWarning = null)
        {
            var outcome = Evaluate(official, set, difficulty, rate, accuracy, counts, mods, overallDifficulty);
            if (outcome.HasError)
                onWarning?.Invoke($"[WARN] {outcome.ErrorCode}: {difficulty.Name}: {outcome.ErrorMessage}");
            return outcome.Number;
        }

        private static string Format(double value) => value.ToString("0.00", CultureInfo.InvariantCulture);
    }
}
