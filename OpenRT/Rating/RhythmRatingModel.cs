using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace OpenRT.Rating
{
    /// <summary>
    /// Chart measures that decide whether a difficulty is beyond human play, in chart time at the
    /// original speed: the most notes starting within any one second, the shortest gap between two
    /// notes on the same key, the most distinct keys starting at one moment, and the typing speed
    /// needed for 95% accuracy.
    /// </summary>
    public readonly record struct ChartLimits(int PeakNotes1s, double? MinSameKeyGapMs, int MaxChordNotes, double TypingCps95);

    /// <summary>
    /// The fitted Rhythm Rating model: RR is
    /// <c>max(0, intercept + sum over skills of weight * response(skill value))</c>, and a difficulty is
    /// unrated when it is beyond human play at the rate it is rated at. A response is <c>ln(1 + x)</c>, or
    /// <c>2 * (sqrt(1 + x) - 1)</c> for a skill that the model's <c>responses</c> name <c>sqrt</c>. Both start with the
    /// same slope, so a weight means the same for easy charts; the square root keeps growing where the logarithm
    /// flattens, for skills in which twice the strain is a real wall. The model is data, shipped as
    /// <c>Resources/Rating/rr-model.json</c>, so a refit replaces that file only.
    /// </summary>
    public sealed class RhythmRatingModel
    {
        private static readonly string[] SkillNames = { "stream", "jack", "chord", "prec", "ergo", "disp", "stam", "type" };

        private static readonly object DefaultLock = new();
        private static RhythmRatingModel? defaultModel;

        public double Intercept { get; }

        private readonly IReadOnlyDictionary<string, double> weights;
        private readonly IReadOnlySet<string> squareRootSkills;
        private readonly UnratedLimits? unrated;

        private sealed record UnratedLimits(double? MaxNotesPerSecond, double? MinSameKeyGapMs, double? MaxChordNotes, double? MaxTypingCps);

        private RhythmRatingModel(
            double intercept, IReadOnlyDictionary<string, double> weights, IReadOnlySet<string> squareRootSkills, UnratedLimits? unrated)
        {
            Intercept = intercept;
            this.weights = weights;
            this.squareRootSkills = squareRootSkills;
            this.unrated = unrated;
        }

        /// <summary>Where the game ships the model: next to the executable.</summary>
        public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "Resources", "Rating", "rr-model.json");

        /// <summary>
        /// The shipped model, read once. Throws <see cref="RatingException"/> (ERR_RATING_MODEL_MISSING or
        /// ERR_RATING_MODEL_INVALID) while it cannot be read; a later call tries again.
        /// </summary>
        public static RhythmRatingModel Default
        {
            get
            {
                lock (DefaultLock)
                {
                    return defaultModel ??= Load(DefaultPath);
                }
            }
        }

        /// <summary>Reads a model file. Throws <see cref="RatingException"/> when it is missing or malformed.</summary>
        public static RhythmRatingModel Load(string path)
        {
            string json;
            try
            {
                json = File.ReadAllText(path);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                throw new RatingException(RatingException.ModelMissing, $"no model at {path}", ex);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new RatingException(RatingException.ModelInvalid, $"cannot read {path}: {ex.Message}", ex);
            }
            return Parse(json);
        }

        /// <summary>Parses model JSON. Throws <see cref="RatingException"/> (ERR_RATING_MODEL_INVALID) when it is malformed.</summary>
        public static RhythmRatingModel Parse(string json)
        {
            try
            {
                var root = JObject.Parse(json);
                if (root["intercept"] is not { Type: JTokenType.Integer or JTokenType.Float } interceptToken)
                    throw new RatingException(RatingException.ModelInvalid, "the model has no numeric intercept");
                double intercept = FiniteNumber(interceptToken, "intercept");

                var weights = new Dictionary<string, double>();
                if (root["weights"] is JObject weightObject)
                {
                    foreach (var property in weightObject.Properties())
                    {
                        if (property.Value.Type is JTokenType.Integer or JTokenType.Float) weights[property.Name] = FiniteNumber(property.Value, $"weight of '{property.Name}'");
                    }
                }

                var squareRootSkills = ReadSquareRootSkills(root["responses"]);

                UnratedLimits? unrated = null;
                if (root["unrated"] is JObject unratedObject)
                {
                    unrated = new UnratedLimits(
                        Number(unratedObject, "maxNotesPerSecond"),
                        Number(unratedObject, "minSameKeyGapMs"),
                        Number(unratedObject, "maxChordNotes"),
                        Number(unratedObject, "maxTypingCps"));
                }

                return new RhythmRatingModel(intercept, weights, squareRootSkills, unrated);
            }
            catch (JsonException ex)
            {
                throw new RatingException(RatingException.ModelInvalid, $"the model is not valid JSON: {ex.Message}", ex);
            }
        }

        // The JSON reader takes NaN, Infinity and numbers too large for a double. As a weight, any of them makes every rating
        // useless; as a limit, it lets every chart or none be rated.
        private static double FiniteNumber(JToken token, string what)
        {
            double value = (double)token;
            return double.IsFinite(value)
                ? value
                : throw new RatingException(RatingException.ModelInvalid, $"the model's {what} is not a finite number");
        }

        private static double? Number(JObject obj, string name) =>
            obj[name] is { Type: JTokenType.Integer or JTokenType.Float } token ? FiniteNumber(token, $"limit '{name}'") : null;

        /// <summary>
        /// The skills whose response is a square root. A skill or a response the game does not know fails: reading it as a
        /// logarithm would give ratings that look right and are not the model's.
        /// </summary>
        private static HashSet<string> ReadSquareRootSkills(JToken? responses)
        {
            var skills = new HashSet<string>();
            if (responses == null) return skills;
            if (responses is not JObject responseObject)
                throw new RatingException(RatingException.ModelInvalid, "the model's responses are not an object");

            foreach (var property in responseObject.Properties())
            {
                string? response = property.Value.Type == JTokenType.String ? property.Value.Value<string>() : null;
                if (Array.IndexOf(SkillNames, property.Name) < 0 || response is not ("log" or "sqrt"))
                    throw new RatingException(RatingException.ModelInvalid, $"the model has an unknown response for '{property.Name}'");
                if (response == "sqrt") skills.Add(property.Name);
            }
            return skills;
        }

        private double Response(string skill, double value)
        {
            double strain = Math.Max(0, value);
            return squareRootSkills.Contains(skill) ? 2 * (Math.Sqrt(1 + strain) - 1) : RatingMath.Log1P(strain);
        }

        /// <summary>RR from one set of skill values, floored at 0; null when a skill value is not finite.</summary>
        public double? RhythmRating(SkillValues skills)
        {
            double[] raw = { skills.Stream, skills.Jack, skills.Chord, skills.Prec, skills.Ergo, skills.Disp, skills.Stam, skills.Type };
            foreach (double value in raw)
            {
                if (!double.IsFinite(value)) return null;
            }

            double sum = 0;
            for (int i = 0; i < SkillNames.Length; i++)
            {
                sum += (weights.TryGetValue(SkillNames[i], out double w) ? w : 0) * Response(SkillNames[i], raw[i]);
            }
            return Math.Max(0, Intercept + sum);
        }

        /// <summary>
        /// Whether a difficulty is beyond human play at a speed rate: more notes in one second than the
        /// model allows, two notes on one key closer than its minimum gap, a chord with more keys than a
        /// player has fingers, or typing faster than any human to reach 95% accuracy. Speed does not
        /// change chord width, so that limit ignores the rate.
        /// </summary>
        public bool IsUnrated(ChartLimits limits, double rate)
        {
            if (unrated == null) return false;

            if (unrated.MaxNotesPerSecond is { } maxNotes && limits.PeakNotes1s * rate > maxNotes) return true;
            if (unrated.MaxChordNotes is { } maxChord && limits.MaxChordNotes > maxChord) return true;
            if (unrated.MaxTypingCps is { } maxTyping && limits.TypingCps95 * rate > maxTyping) return true;
            return unrated.MinSameKeyGapMs is { } minGap && limits.MinSameKeyGapMs is { } gap && gap / rate < minGap;
        }
    }
}
