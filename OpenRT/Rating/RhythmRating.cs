// The rating model (strain calculator, skills, posture model and Rhythm Rating model) matches its reference
// implementation's output for every chart; keep the two in step when either side's formulas change. The Rhythm Score is
// OpenRT's own.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using OpenRT.Beatmaps;

namespace OpenRT.Rating
{
    /// <summary>How a rating attempt ended.</summary>
    public enum RatingStatus
    {
        /// <summary>The chart has a Rhythm Rating.</summary>
        Rated,

        /// <summary>The chart is beyond human play at this rate: skill values exist, but no rating.</summary>
        Unrated,

        /// <summary>The input or the model was unusable; see <see cref="RatingResult.ErrorCode"/>.</summary>
        Failed,
    }

    /// <summary>The outcome of rating a difficulty at one playback rate.</summary>
    public sealed class RatingResult
    {
        public RatingStatus Status { get; }

        /// <summary>The Rhythm Rating; null unless <see cref="Status"/> is <see cref="RatingStatus.Rated"/>.</summary>
        public double? Rr { get; }

        /// <summary>Whether the chart is beyond human play at this rate.</summary>
        public bool Unrated => Status == RatingStatus.Unrated;

        public SkillValues Skills { get; }

        /// <summary>The strain total of the skill values (the calculator's older single-number difficulty).</summary>
        public double Total { get; }

        /// <summary>The measures behind <see cref="Unrated"/>; null when rating failed.</summary>
        public ChartLimits? Limits { get; }

        /// <summary>An ERR_RATING_* code when <see cref="Status"/> is <see cref="RatingStatus.Failed"/>.</summary>
        public string? ErrorCode { get; }

        public string? ErrorMessage { get; }

        private RatingResult(RatingStatus status, double? rr, SkillValues skills, double total, ChartLimits? limits, string? errorCode, string? errorMessage)
        {
            Status = status;
            Rr = rr;
            Skills = skills;
            Total = total;
            Limits = limits;
            ErrorCode = errorCode;
            ErrorMessage = errorMessage;
        }

        internal static RatingResult Computed(RatingStatus status, double? rr, StrainResult strain, ChartLimits limits) =>
            new(status, rr, strain.Skills, strain.Total, limits, null, null);

        internal static RatingResult Failure(RatingException error) =>
            new(RatingStatus.Failed, null, default, 0, null, error.Code, error.Message);
    }

    /// <summary>
    /// Rhythm Rating (RR): the skill a player needs to average 95% accuracy on a difficulty, on an open,
    /// unbounded scale shared with player ratings and the Rhythm Score.
    /// </summary>
    public static class RhythmRating
    {
        /// <summary>
        /// The dated version of the Rhythm Rating calculator (<c>docs/versions/rhythm-rating.md</c>), or <c>draft</c> while
        /// it can still change. Update it with every change here, in the calculator or in how a chart is handed to it that
        /// can change a number: the game then rates its library again, and a list of ratings written by
        /// <see cref="MapRatingsCommand"/> is told apart by it. A change of the model file alone needs no new version,
        /// because <see cref="FormulaOf"/> also names the file's content.
        /// </summary>
        public const string Version = "2026-12-31";

        /// <summary>
        /// Names the numbers the calculator gives with a model: <see cref="Version"/> and a hash of the model file.
        /// Ratings under one name are comparable.
        /// </summary>
        internal static string FormulaOf(byte[] model) =>
            $"rr-{Version}-{Convert.ToHexStringLower(SHA256.HashData(model))[..16]}";

        /// <summary>
        /// Rates a loaded difficulty at a playback rate with the shipped model. Never throws: a chart or
        /// model that cannot be rated returns <see cref="RatingStatus.Failed"/> with an ERR_RATING_* code.
        /// Notes at one time must be in the order of the chart file, as <see cref="RtmParser"/> keeps them:
        /// the order of a chord's keys changes its ergonomics. The work is CPU-bound, about 0.15 ms per note
        /// per rate, so call it off the frame thread; it keeps no state between calls and is thread-safe.
        /// </summary>
        /// <param name="set">The set the difficulty belongs to (its timing points set the rhythm snaps).</param>
        /// <param name="difficulty">A difficulty whose notes are loaded (<see cref="RtmParser.LoadDifficulty"/>).</param>
        /// <param name="rate">1.0 for normal speed, or any positive playback rate from 0.1 to 2.0.</param>
        public static RatingResult Rate(BeatmapSet set, BeatmapDifficulty difficulty, double rate) =>
            Rate(set, difficulty, rate, null);

        /// <summary>As <see cref="Rate(BeatmapSet, BeatmapDifficulty, double)"/>, with an explicit model (null for the shipped one).</summary>
        public static RatingResult Rate(BeatmapSet set, BeatmapDifficulty difficulty, double rate, RhythmRatingModel? model)
        {
            try
            {
                var rated = Prepare(set, difficulty, model);
                return rated.At(rate);
            }
            catch (RatingException ex)
            {
                return RatingResult.Failure(ex);
            }
        }

        /// <summary>
        /// Rates a loaded difficulty at each of <paramref name="rates"/>, sharing the work of reading the chart; the results
        /// are in the order of the rates. Never throws; a chart that cannot be read fails at every rate. See
        /// <see cref="Rate(BeatmapSet, BeatmapDifficulty, double)"/>.
        /// </summary>
        public static IReadOnlyList<RatingResult> RateAt(BeatmapSet set, BeatmapDifficulty difficulty, IReadOnlyList<double> rates, RhythmRatingModel? model = null)
        {
            var results = new RatingResult[rates.Count];
            try
            {
                var rated = Prepare(set, difficulty, model);
                for (int i = 0; i < results.Length; i++) results[i] = rated.At(rates[i]);
            }
            catch (RatingException ex)
            {
                var failure = RatingResult.Failure(ex);
                Array.Fill(results, failure);
            }
            return results;
        }

        private sealed class PreparedChart
        {
            // Skill.Process closes one 400 ms section per loop step, so a rating's time grows with the span of the notes
            // (memory does not: repeated section peaks are stored as runs). A chart with clamped joke-chart times would need
            // over 10^12 steps. A span beyond this bound (about 116 days at the rated speed, 25 million steps per skill)
            // fails with ERR_RATING_CHART_TOO_LONG; the longest chart the reference tool rates, with notes at plus and
            // minus 2^31 ms, spans about 5.7 * 10^9 ms at half time.
            private const double MaxRatedSpanMs = 10_000_000_000;

            private readonly RatingChart chart;
            private readonly RatingNote[] sortedNotes;
            private readonly int holdCount;
            private readonly ChartLimits limits;
            private readonly RhythmRatingModel model;
            private readonly StrainCalculator.StrainWorkspace workspace = new();

            public PreparedChart(RatingChart chart, RhythmRatingModel model)
            {
                this.chart = chart;
                this.model = model;
                limits = chart.Limits();
                sortedNotes = chart.Notes.OrderBy(n => n.Start).ToArray();
                int holds = 0;
                for (int i = 0; i < sortedNotes.Length; i++)
                {
                    if (sortedNotes[i].IsHold) holds++;
                }
                holdCount = holds;
            }

            public RatingResult At(double rate)
            {
                if (double.IsNaN(rate) || double.IsInfinity(rate) || rate <= 0)
                    return RatingResult.Failure(new RatingException(RatingException.RateInvalid, $"rate {rate} is not a positive number"));

                if (sortedNotes.Length > 0)
                {
                    double safeRate = ModUtils.SafeRate(rate);
                    bool neutral = ModUtils.IsNeutral(safeRate);
                    double first = neutral ? sortedNotes[0].Start : sortedNotes[0].Start / safeRate;
                    double last = neutral ? sortedNotes[^1].Start : sortedNotes[^1].Start / safeRate;
                    if (last - first > MaxRatedSpanMs)
                        return RatingResult.Failure(new RatingException(RatingException.ChartTooLong, $"the notes span more than {MaxRatedSpanMs} ms at rate {rate}"));
                }

                double od = ModUtils.ScaleOd(chart.OverallDifficulty, rate);
                var strain = StrainCalculator.CalculateAtRate(sortedNotes, holdCount, rate, od, chart.Sections, workspace);

                if (model.IsUnrated(limits, rate)) return RatingResult.Computed(RatingStatus.Unrated, null, strain, limits);

                double? rr = model.RhythmRating(strain.Skills);
                if (rr == null)
                    return RatingResult.Failure(new RatingException(RatingException.SkillNotFinite, "a skill value is not a finite number"));
                return RatingResult.Computed(RatingStatus.Rated, rr, strain, limits);
            }
        }

        private static PreparedChart Prepare(BeatmapSet? set, BeatmapDifficulty? difficulty, RhythmRatingModel? model)
        {
            if (set == null || difficulty == null)
                throw new RatingException(RatingException.InputMissing, "a set and a difficulty are required");
            if (!difficulty.IsLoaded)
                throw new RatingException(RatingException.DifficultyNotLoaded, $"the notes of '{difficulty.Name}' are not loaded");

            try
            {
                return new PreparedChart(RatingChart.From(set, difficulty), model ?? RhythmRatingModel.Default);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NullReferenceException or KeyNotFoundException or IndexOutOfRangeException)
            {
                throw new RatingException(RatingException.ChartInvalid, $"the chart of '{difficulty.Name}' cannot be read: {ex.Message}", ex);
            }
        }
    }
}
