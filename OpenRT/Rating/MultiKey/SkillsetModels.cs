using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using OpenRT.Beatmaps;

namespace OpenRT.Rating
{
    /// <summary>Skillset dimensions evaluated by the multi-key VSRG rating engine.</summary>
    public enum SkillsetId : byte
    {
        Stream = 0,
        Jumpstream = 1,
        Handstream = 2,
        Stamina = 3,
        JackSpeed = 4,
        Chordjack = 5,
        Technical = 6,
        Scratch = 7
    }

    /// <summary>Immutable per-skillset difficulty or performance ratings for a VSRG chart.</summary>
    public readonly record struct SkillsetRatings(
        double Stream,
        double Jumpstream,
        double Handstream,
        double Stamina,
        double JackSpeed,
        double Chordjack,
        double Technical,
        double Scratch)
    {
        /// <summary>Total number of skillset dimensions.</summary>
        public const int Count = 8;

        /// <summary>All-zero skillset ratings.</summary>
        public static SkillsetRatings Zero => default;

        /// <summary>Returns the rating for <paramref name="id"/>.</summary>
        public double this[SkillsetId id] => id switch
        {
            SkillsetId.Stream => Stream,
            SkillsetId.Jumpstream => Jumpstream,
            SkillsetId.Handstream => Handstream,
            SkillsetId.Stamina => Stamina,
            SkillsetId.JackSpeed => JackSpeed,
            SkillsetId.Chordjack => Chordjack,
            SkillsetId.Technical => Technical,
            SkillsetId.Scratch => Scratch,
            _ => throw new ArgumentOutOfRangeException(nameof(id), id, "ERR_SKILLSET_ID_INVALID: unknown skillset id.")
        };

        /// <summary>Skillset with the highest finite rating; breaks ties by lowest <see cref="SkillsetId"/> ordinal.</summary>
        public SkillsetId DominantSkillset
        {
            get
            {
                SkillsetId best = SkillsetId.Stream;
                double bestValue = SanitizeNonNegative(Stream);

                CheckCandidate(SkillsetId.Jumpstream, Jumpstream, ref best, ref bestValue);
                CheckCandidate(SkillsetId.Handstream, Handstream, ref best, ref bestValue);
                CheckCandidate(SkillsetId.Stamina, Stamina, ref best, ref bestValue);
                CheckCandidate(SkillsetId.JackSpeed, JackSpeed, ref best, ref bestValue);
                CheckCandidate(SkillsetId.Chordjack, Chordjack, ref best, ref bestValue);
                CheckCandidate(SkillsetId.Technical, Technical, ref best, ref bestValue);
                CheckCandidate(SkillsetId.Scratch, Scratch, ref best, ref bestValue);

                return best;
            }
        }

        /// <summary>Highest finite rating across all skillsets, or 0 when none are positive.</summary>
        public double MaxSkillset => SanitizeNonNegative(this[DominantSkillset]);

        /// <summary>Whether at least one skillset has a strictly positive finite rating.</summary>
        public bool HasAnyPositive => MaxSkillset > 0.0;

        /// <summary>Returns a copy with every skillset multiplied by non-negative finite <paramref name="factor"/>.</summary>
        public SkillsetRatings Scale(double factor)
        {
            double f = SanitizeNonNegative(factor);
            if (f == 0.0)
                return Zero;

            return new SkillsetRatings(
                SanitizeNonNegative(Stream) * f,
                SanitizeNonNegative(Jumpstream) * f,
                SanitizeNonNegative(Handstream) * f,
                SanitizeNonNegative(Stamina) * f,
                SanitizeNonNegative(JackSpeed) * f,
                SanitizeNonNegative(Chordjack) * f,
                SanitizeNonNegative(Technical) * f,
                SanitizeNonNegative(Scratch) * f);
        }

        /// <summary>Player-facing display label for <paramref name="id"/>.</summary>
        public static string DisplayName(SkillsetId id) => id switch
        {
            SkillsetId.Stream => Texts.Common.PatternStream(),
            SkillsetId.Jumpstream => Texts.Common.PatternJumpstream(),
            SkillsetId.Handstream => Texts.Common.PatternHandstream(),
            SkillsetId.Stamina => Texts.Common.PatternStamina(),
            SkillsetId.JackSpeed => Texts.Common.PatternJack(),
            SkillsetId.Chordjack => Texts.Common.PatternChordjack(),
            SkillsetId.Technical => Texts.Common.PatternTechnical(),
            SkillsetId.Scratch => Texts.Common.PatternScratch(),
            _ => throw new ArgumentOutOfRangeException(nameof(id), id, "ERR_SKILLSET_ID_INVALID: unknown skillset id.")
        };

        /// <summary>Serializes all 8 skillsets to compact culture-invariant JSON using <c>G17</c> precision.</summary>
        public string SerializeCompact()
        {
            var inv = CultureInfo.InvariantCulture;
            return string.Create(
                inv,
                $"{{\"st\":{SanitizeNonNegative(Stream).ToString("G17", inv)},\"js\":{SanitizeNonNegative(Jumpstream).ToString("G17", inv)},\"hs\":{SanitizeNonNegative(Handstream).ToString("G17", inv)},\"sm\":{SanitizeNonNegative(Stamina).ToString("G17", inv)},\"jk\":{SanitizeNonNegative(JackSpeed).ToString("G17", inv)},\"cj\":{SanitizeNonNegative(Chordjack).ToString("G17", inv)},\"tc\":{SanitizeNonNegative(Technical).ToString("G17", inv)},\"sc\":{SanitizeNonNegative(Scratch).ToString("G17", inv)}}}");
        }

        /// <summary>Parses a compact skillset JSON string produced by <see cref="SerializeCompact"/>.</summary>
        public static bool TryParseCompact(string? raw, out SkillsetRatings value)
        {
            value = Zero;
            if (string.IsNullOrWhiteSpace(raw))
                return false;

            string trimmed = raw.Trim();
            if (trimmed[0] != '{')
                return false;

            try
            {
                using var doc = JsonDocument.Parse(trimmed);
                JsonElement root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    return false;

                if (!TryReadNonNegative(root, "st", out double st)
                    || !TryReadNonNegative(root, "js", out double js)
                    || !TryReadNonNegative(root, "hs", out double hs)
                    || !TryReadNonNegative(root, "sm", out double sm)
                    || !TryReadNonNegative(root, "jk", out double jk)
                    || !TryReadNonNegative(root, "cj", out double cj)
                    || !TryReadNonNegative(root, "tc", out double tc)
                    || !TryReadNonNegative(root, "sc", out double sc))
                {
                    return false;
                }

                value = new SkillsetRatings(st, js, hs, sm, jk, cj, tc, sc);
                return true;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        private static void CheckCandidate(SkillsetId id, double candidate, ref SkillsetId best, ref double bestValue)
        {
            double clean = SanitizeNonNegative(candidate);
            if (clean > bestValue)
            {
                best = id;
                bestValue = clean;
            }
        }

        private static bool TryReadNonNegative(JsonElement root, string propertyName, out double result)
        {
            result = 0.0;
            if (!root.TryGetProperty(propertyName, out JsonElement prop) || prop.ValueKind != JsonValueKind.Number)
                return false;

            if (!prop.TryGetDouble(out double parsed) || !double.IsFinite(parsed) || parsed < 0.0)
                return false;

            result = parsed;
            return true;
        }

        private static double SanitizeNonNegative(double v) =>
            double.IsFinite(v) && v > 0.0 ? v : 0.0;
    }

    /// <summary>Complete difficulty breakdown for a VSRG chart at a single playback rate.</summary>
    public readonly record struct VsrgDifficultyBreakdown(
        double Overall,
        double Rate,
        KeymodeKey Keymode,
        SkillsetRatings Skillsets,
        double AverageNps,
        double PeakNps,
        double HoldRatio,
        double MineRatio,
        double ChordRatio,
        double ScratchRatio,
        int PlayableNoteCount,
        double EffectiveDurationSeconds)
    {
        /// <summary>Zero-difficulty breakdown for charts with no playable notes.</summary>
        public static VsrgDifficultyBreakdown Zero(KeymodeKey keymode, double rate) =>
            new(0.0, rate, keymode, SkillsetRatings.Zero, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0, 0.0);

        /// <summary>Projects this breakdown onto the legacy <see cref="ChartRatingResult"/> summary.</summary>
        public ChartRatingResult ToChartRatingResult() =>
            new(Overall, AverageNps, PeakNps, HoldRatio, MineRatio, ChordRatio);
    }

    /// <summary>Accuracy-scaled performance rating derived from a <see cref="VsrgDifficultyBreakdown"/>.</summary>
    public readonly record struct VsrgPerformanceRating(
        double Overall,
        double AccuracyPercent,
        double Rate,
        KeymodeKey Keymode,
        SkillsetRatings Skillsets,
        double AccuracyMultiplier);

    /// <summary>One rate sample inside a <see cref="VsrgRateSweepResult"/>.</summary>
    public readonly record struct VsrgRateSweepEntry(double Rate, VsrgDifficultyBreakdown Breakdown);

    /// <summary>Difficulty breakdowns computed across multiple playback rates for a single chart.</summary>
    public sealed record VsrgRateSweepResult(KeymodeKey Keymode, IReadOnlyList<VsrgRateSweepEntry> Entries);
}
