// The rating model (strain calculator, skills, posture model, Rhythm Rating model and
// Rhythm Score) matches its reference implementation's output
// for every chart; keep the two in step when either side's formulas change.
using System;
using System.Collections.Generic;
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

        /// <summary>Playback rate of the DoubleTime mod.</summary>
        public const double DoubleTimeRate = 1.5;

        /// <summary>Playback rate of the HalfTime mod.</summary>
        public const double HalfTimeRate = 0.75;

        /// <summary>
        /// Rates a loaded difficulty at a playback rate with the shipped model. Never throws: a chart or
        /// model that cannot be rated returns <see cref="RatingStatus.Failed"/> with an ERR_RATING_* code.
        /// Notes at one time must be in the order of the chart file, as <see cref="RtmParser"/> keeps them:
        /// the order of a chord's keys changes its ergonomics. The work is CPU-bound, about 0.15 ms per note
        /// per rate, so call it off the frame thread; it keeps no state between calls and is thread-safe.
        /// </summary>
        /// <param name="set">The set the difficulty belongs to (its timing points set the rhythm snaps).</param>
        /// <param name="difficulty">A difficulty whose notes are loaded (<see cref="RtmParser.LoadDifficulty"/>).</param>
        /// <param name="rate">1 for no mod, <see cref="DoubleTimeRate"/>, <see cref="HalfTimeRate"/> or any rate from 0.1 to 2.</param>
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
        /// Rates a loaded difficulty with no mod, DoubleTime and HalfTime, sharing the work of reading the
        /// chart. Never throws; see <see cref="Rate(BeatmapSet, BeatmapDifficulty, double)"/>.
        /// </summary>
        public static (RatingResult Nm, RatingResult Dt, RatingResult Ht) RateAll(BeatmapSet set, BeatmapDifficulty difficulty, RhythmRatingModel? model = null)
        {
            try
            {
                var rated = Prepare(set, difficulty, model);
                return (rated.At(1.0), rated.At(DoubleTimeRate), rated.At(HalfTimeRate));
            }
            catch (RatingException ex)
            {
                var failure = RatingResult.Failure(ex);
                return (failure, failure, failure);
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

            private static double SpanMs(System.Collections.Generic.List<RatingNote> notes)
            {
                if (notes.Count == 0) return 0;
                double first = notes[0].Start, last = notes[0].Start;
                foreach (var note in notes)
                {
                    if (note.Start < first) first = note.Start;
                    if (note.Start > last) last = note.Start;
                }
                return last - first;
            }

            private readonly RatingChart chart;
            private readonly ChartLimits limits;
            private readonly RhythmRatingModel model;

            public PreparedChart(RatingChart chart, RhythmRatingModel model)
            {
                this.chart = chart;
                this.model = model;
                limits = chart.Limits();
            }

            public RatingResult At(double rate)
            {
                if (double.IsNaN(rate) || double.IsInfinity(rate) || rate <= 0)
                    return RatingResult.Failure(new RatingException(RatingException.RateInvalid, $"rate {rate} is not a positive number"));

                var notes = ModUtils.ScaleNotes(chart.Notes, rate);
                if (SpanMs(notes) > MaxRatedSpanMs)
                    return RatingResult.Failure(new RatingException(RatingException.ChartTooLong, $"the notes span more than {MaxRatedSpanMs} ms at rate {rate}"));
                var sections = ModUtils.ScaleSections(chart.Sections, rate);
                double od = ModUtils.ScaleOd(chart.OverallDifficulty, rate);
                var strain = StrainCalculator.Calculate(notes, od, sections);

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
