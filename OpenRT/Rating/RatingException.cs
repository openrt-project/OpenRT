using System;

namespace OpenRT.Rating
{
    /// <summary>
    /// A rating input or the rating model is unusable. The message starts with the deterministic
    /// <c>ERR_RATING_*</c> code, also available as <see cref="Code"/>.
    /// </summary>
    public sealed class RatingException : Exception
    {
        public const string ModelMissing = "ERR_RATING_MODEL_MISSING";
        public const string ModelInvalid = "ERR_RATING_MODEL_INVALID";
        public const string DifficultyNotLoaded = "ERR_RATING_DIFFICULTY_NOT_LOADED";
        public const string InputMissing = "ERR_RATING_INPUT_MISSING";
        public const string RateInvalid = "ERR_RATING_RATE_INVALID";
        public const string SkillNotFinite = "ERR_RATING_SKILL_NOT_FINITE";
        public const string ChartInvalid = "ERR_RATING_CHART_INVALID";
        public const string ChartTooLong = "ERR_RATING_CHART_TOO_LONG";

        public string Code { get; }

        public RatingException(string code, string detail, Exception? inner = null)
            : base($"{code}: {detail}", inner)
        {
            Code = code;
        }
    }
}
