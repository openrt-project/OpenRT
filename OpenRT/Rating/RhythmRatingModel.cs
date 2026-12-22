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
    /// <c>max(0, intercept + sum over skills of weight * ln(1 + skill value))</c>, and a difficulty is
    /// unrated when it is beyond human play at the rate it is rated at. The model is data, shipped as
    /// <c>Resources/Rating/rr-model.json</c>, so a refit replaces that file only.
    /// </summary>
    public sealed class RhythmRatingModel
    {
        private static readonly string[] SkillNames = { "stream", "jack", "chord", "prec", "ergo", "disp", "stam", "type" };

        private static readonly object DefaultLock = new();
        private static RhythmRatingModel? defaultModel;

        public double Intercept { get; }

        private readonly IReadOnlyDictionary<string, double> weights;
        private readonly UnratedLimits? unrated;

        private sealed record UnratedLimits(double? MaxNotesPerSecond, double? MinSameKeyGapMs, double? MaxChordNotes, double? MaxTypingCps);

        private RhythmRatingModel(double intercept, IReadOnlyDictionary<string, double> weights, UnratedLimits? unrated)
        {
            Intercept = intercept;
            this.weights = weights;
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
                if (root["intercept"] is not { Type: JTokenType.Integer or JTokenType.Float } intercept)
                    throw new RatingException(RatingException.ModelInvalid, "the model has no numeric intercept");

                var weights = new Dictionary<string, double>();
                if (root["weights"] is JObject weightObject)
                {
                    foreach (var property in weightObject.Properties())
                    {
                        if (property.Value.Type is JTokenType.Integer or JTokenType.Float) weights[property.Name] = property.Value.Value<double>();
                    }
                }

                UnratedLimits? unrated = null;
                if (root["unrated"] is JObject unratedObject)
                {
                    unrated = new UnratedLimits(
                        Number(unratedObject, "maxNotesPerSecond"),
                        Number(unratedObject, "minSameKeyGapMs"),
                        Number(unratedObject, "maxChordNotes"),
                        Number(unratedObject, "maxTypingCps"));
                }

                return new RhythmRatingModel(intercept.Value<double>(), weights, unrated);
            }
            catch (JsonException ex)
            {
                throw new RatingException(RatingException.ModelInvalid, $"the model is not valid JSON: {ex.Message}", ex);
            }
        }

        private static double? Number(JObject obj, string name) =>
            obj[name] is { Type: JTokenType.Integer or JTokenType.Float } token ? token.Value<double>() : null;

        /// <summary>Features the model weighs: ln(1 + skill value), which tames the long tail of dense charts.</summary>
        private static double[] Features(SkillValues skills)
        {
            double[] values = { skills.Stream, skills.Jack, skills.Chord, skills.Prec, skills.Ergo, skills.Disp, skills.Stam, skills.Type };
            var features = new double[values.Length];
            for (int i = 0; i < values.Length; i++) features[i] = RatingMath.Log1P(Math.Max(0, double.IsNaN(values[i]) ? 0 : values[i]));
            return features;
        }

        /// <summary>RR from one set of skill values, floored at 0; null when a skill value is not finite.</summary>
        public double? RhythmRating(SkillValues skills)
        {
            double[] raw = { skills.Stream, skills.Jack, skills.Chord, skills.Prec, skills.Ergo, skills.Disp, skills.Stam, skills.Type };
            foreach (double value in raw)
            {
                if (!double.IsFinite(value)) return null;
            }

            var x = Features(skills);
            double sum = 0;
            for (int i = 0; i < SkillNames.Length; i++)
            {
                sum += (weights.TryGetValue(SkillNames[i], out double w) ? w : 0) * x[i];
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
