using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;
using OpenRT.Beatmaps;
using OpenRT.Rating;
using OpenRT.Storage;

namespace OpenRT.UI.Screens
{
    /// <summary>
    /// <see cref="IProfileSkillsetProvider"/> backed by <see cref="RatingStore.TryLoadSkillsetsByChartHash"/>,
    /// scaling cached VSRG chart skillsets by play accuracy via <see cref="VsrgPerformanceCalculator"/>.
    /// </summary>
    public sealed class RatingStoreSkillsetProvider : IProfileSkillsetProvider
    {
        private static readonly SkillsetId[] NonScratchOrder =
        {
            SkillsetId.Stream,
            SkillsetId.Jumpstream,
            SkillsetId.Handstream,
            SkillsetId.Stamina,
            SkillsetId.JackSpeed,
            SkillsetId.Chordjack,
            SkillsetId.Technical
        };

        private static readonly SkillsetId[] ScratchOrder =
        {
            SkillsetId.Stream,
            SkillsetId.Jumpstream,
            SkillsetId.Handstream,
            SkillsetId.Stamina,
            SkillsetId.JackSpeed,
            SkillsetId.Chordjack,
            SkillsetId.Technical,
            SkillsetId.Scratch
        };

        private readonly RatingStore ratingStore;
        private readonly RatingCalculatorRegistry calculators;

        public RatingStoreSkillsetProvider(RatingStore ratingStore, RatingCalculatorRegistry? calculators = null)
        {
            this.ratingStore = ratingStore ?? throw new ArgumentNullException(nameof(ratingStore));
            this.calculators = calculators ?? RatingCalculatorRegistry.Default;
        }

        public IReadOnlyList<ProfileSkillsetValue>? GetSkillsets(
            string chartHash,
            string ratingHash,
            KeymodeKey keymode,
            double playbackRate,
            double accuracyPercent)
        {
            if (keymode.Mode != GameMode.Vsrg || string.IsNullOrWhiteSpace(chartHash))
                return null;

            double safeRate = double.IsFinite(playbackRate) && playbackRate > 0.0 ? playbackRate : 1.0;
            var calculator = calculators.Resolve(keymode.Mode, keymode.KeyCount);
            string calcId = calculator?.CalcId ?? MultiKeyRatingCalculator.DefaultCalcId;
            string calcVersion = calculator?.CalcVersion ?? MultiKeyRatingCalculator.DefaultCalcVersion;

            SkillsetRatings? cached;
            try
            {
                cached = ratingStore.TryLoadSkillsetsByChartHash(
                    chartHash,
                    keymode.Mode,
                    keymode.KeyCount,
                    calcId,
                    calcVersion,
                    safeRate,
                    ratingHash);
            }
            catch (Exception ex) when (ex is SqliteException or IOException or ObjectDisposedException or InvalidOperationException)
            {
                Console.WriteLine($"[WARN] ERR_PROFILE_SKILLSET_LOOKUP_FAILED: {chartHash}: {ex.Message}");
                return null;
            }

            if (cached is not { HasAnyPositive: true } raw)
                return null;

            var breakdown = new VsrgDifficultyBreakdown(
                raw.MaxSkillset,
                safeRate,
                keymode,
                raw,
                AverageNps: 0.0,
                PeakNps: 0.0,
                HoldRatio: 0.0,
                MineRatio: 0.0,
                ChordRatio: 0.0,
                ScratchRatio: 0.0,
                PlayableNoteCount: 0,
                EffectiveDurationSeconds: 0.0);

            var scaled = VsrgPerformanceCalculator.Calculate(breakdown, accuracyPercent).Skillsets;
            var order = keymode.HasScratch ? ScratchOrder : NonScratchOrder;
            var values = new ProfileSkillsetValue[order.Length];
            for (int i = 0; i < order.Length; i++)
                values[i] = new ProfileSkillsetValue(ProfileSkillsetLabels.Normalize(order[i].ToString()), scaled[order[i]]);
            return values;
        }
    }
}
