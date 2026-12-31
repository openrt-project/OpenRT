using System;
using System.Collections.Generic;
using OpenRT.Beatmaps;

namespace OpenRT.Rating
{
    /// <summary>
    /// Pure-C# deterministic baseline difficulty calculator for VSRG charts across 1K to 18K (with optional scratch lanes).
    /// Computes average NPS, 1-second sliding-window peak NPS (excluding mines), hold ratio, mine ratio, chord ratio,
    /// and a rate-monotonic overall difficulty rating.
    /// </summary>
    public sealed class VsrgBaselineRatingCalculator : IRatingCalculator
    {
        public const string DefaultCalcId = "vsrg-baseline";

        /// <summary>
        /// The dated version of Mania baseline difficulty rating (<c>docs/versions/mania-baseline-difficulty.md</c>), or
        /// <c>draft</c> while it can still change.
        /// </summary>
        public const string DefaultCalcVersion = "2026-12-31";

        private const double MinSpanSeconds = 1.0;
        private const double PeakWindowSeconds = 1.0;
        private const double PeakWindowEpsilon = 1e-9;
        private const double ChordToleranceMs = 1.0;

        public static VsrgBaselineRatingCalculator Instance { get; } = new();

        public string CalcId => DefaultCalcId;
        public string CalcVersion => DefaultCalcVersion;

        public bool Supports(GameMode mode, int keyCount) =>
            mode == GameMode.Vsrg
            && keyCount >= KeymodeKey.MinVsrgKeyCount
            && keyCount <= KeymodeKey.MaxVsrgKeyCount;

        public ChartRatingResult Calculate(BeatmapDifficulty diff, double rate)
        {
            ArgumentNullException.ThrowIfNull(diff);
            if (!double.IsFinite(rate) || rate <= 0.0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(rate),
                    rate,
                    "ERR_RATING_INVALID_RATE: rate must be finite and greater than 0.");
            }

            // A roll counts as the presses it asks for at this speed.
            List<HitNote>? notes = RollPresses.AsTaps(diff.Notes, rate);
            if (notes == null || notes.Count == 0)
                return ChartRatingResult.Zero;

            int totalNotes = 0;
            int mineCount = 0;
            int holdCount = 0;
            var rawMs = new List<double>(notes.Count);

            for (int i = 0; i < notes.Count; i++)
            {
                HitNote? note = notes[i];
                if (note == null) continue;
                totalNotes++;

                if (note.Type == NoteType.Mine)
                {
                    mineCount++;
                    continue;
                }

                if (note.Type == NoteType.Hold)
                    holdCount++;

                rawMs.Add(note.StartTime.TotalMilliseconds);
            }

            if (totalNotes == 0)
                return ChartRatingResult.Zero;

            double mineRatio = (double)mineCount / totalNotes;
            int playableCount = rawMs.Count;
            if (playableCount == 0)
                return new ChartRatingResult(0.0, 0.0, 0.0, 0.0, mineRatio, 0.0);

            rawMs.Sort();

            double rawSpanSeconds = (rawMs[playableCount - 1] - rawMs[0]) / 1000.0;
            double effectiveDurationSeconds = Math.Max(MinSpanSeconds, rawSpanSeconds) / rate;
            double averageNps = playableCount / effectiveDurationSeconds;

            double peakNps = ComputePeakNps(rawMs, rate);
            double holdRatio = (double)holdCount / playableCount;
            double chordRatio = ComputeChordRatio(rawMs);

            double density = 0.65 * averageNps + 0.35 * peakNps;
            double keyFactor = 1.0 + 0.04 * Math.Max(0, diff.KeyCount - 4);
            double scratchFactor = diff.Keymode.HasScratch ? 1.05 : 1.0;
            double weightedDensity = density
                * (1.0 + 0.12 * holdRatio)
                * (1.0 + 0.15 * chordRatio)
                * (1.0 + 0.05 * mineRatio)
                * keyFactor
                * scratchFactor;

            double overall = weightedDensity > 0.0 ? Math.Pow(weightedDensity, 0.85) * 1.15 : 0.0;
            return new ChartRatingResult(overall, averageNps, peakNps, holdRatio, mineRatio, chordRatio);
        }

        private static double ComputePeakNps(List<double> sortedRawMs, double rate)
        {
            double windowRawMs = PeakWindowSeconds * 1000.0 * rate;
            double limit = windowRawMs + PeakWindowEpsilon * 1000.0 * rate;
            int peak = 0;
            int left = 0;

            for (int right = 0; right < sortedRawMs.Count; right++)
            {
                while (sortedRawMs[right] - sortedRawMs[left] > limit)
                    left++;
                int count = right - left + 1;
                if (count > peak)
                    peak = count;
            }

            return peak;
        }

        private static double ComputeChordRatio(List<double> sortedRawMs)
        {
            int notesInChords = 0;
            int i = 0;
            while (i < sortedRawMs.Count)
            {
                int j = i + 1;
                while (j < sortedRawMs.Count && sortedRawMs[j] - sortedRawMs[i] <= ChordToleranceMs)
                    j++;
                int groupSize = j - i;
                if (groupSize >= 2)
                    notesInChords += groupSize;
                i = j;
            }

            return (double)notesInChords / sortedRawMs.Count;
        }
    }
}
