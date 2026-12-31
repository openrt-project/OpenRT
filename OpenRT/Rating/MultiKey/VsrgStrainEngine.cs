using System;
using System.Buffers;
using System.Collections.Generic;
using System.Numerics;
using OpenRT.Beatmaps;

namespace OpenRT.Rating
{
    /// <summary>
    /// Continuous event-driven exponential-decay strain engine for multi-key VSRG charts.
    /// Guarantees strict mathematical rate monotonicity (via raw-chart-time section grouping and non-increasing
    /// gap kernels) and mirror symmetry across left and right hand reductions.
    /// </summary>
    public static class VsrgStrainEngine
    {
        private const double MinSpanSeconds = 1.0;
        private const double PeakWindowSeconds = 1.0;
        private const double PeakWindowEpsilon = 1e-9;
        private const double DtMinSeconds = 0.005;
        private const double InitialRawGapMs = 500.0;
        private const double SectionDurationRawMs = 500.0;

        private const double TauStream = 0.45;
        private const double TauJumpstream = 0.45;
        private const double TauHandstream = 0.45;
        private const double TauStamina = 4.50;
        private const double TauJack = 0.40;
        private const double TauChordjack = 0.45;
        private const double TauTechnical = 0.50;
        private const double TauScratch = 0.50;

        private const double BurstSectionWeight = 0.90;
        private const double StaminaSectionWeight = 0.96;
        private const double ScratchContentionWindowSec = 0.120;

        private const double RatingExponent = 0.88;
        private const double OverallNormExponent = 3.2;
        private const double OverallNormScale = 0.90;

        private const double ScaleStream = 2.55;
        private const double ScaleJumpstream = 2.55;
        private const double ScaleHandstream = 2.55;
        private const double ScaleStamina = 2.55;
        private const double ScaleJack = 2.15;
        private const double ScaleChordjack = 1.65;
        private const double ScaleTechnical = 1.30;
        private const double ScaleScratch = 2.15;

        /// <summary>Evaluates a prepared chart at a single finite playback <paramref name="rate"/> (&gt; 0).</summary>
        public static VsrgDifficultyBreakdown Evaluate(PreparedVsrgChart chart, double rate)
        {
            ArgumentNullException.ThrowIfNull(chart);
            ValidateRate(rate);

            int rowCount = chart.Rows.Length;
            if (rowCount == 0)
            {
                return new VsrgDifficultyBreakdown(
                    0.0,
                    rate,
                    chart.Keymode,
                    SkillsetRatings.Zero,
                    0.0,
                    0.0,
                    chart.HoldRatio,
                    chart.MineRatio,
                    chart.ChordRatio,
                    chart.ScratchRatio,
                    0,
                    0.0);
            }

            double[] rented = ArrayPool<double>.Shared.Rent(rowCount * SkillsetRatings.Count);
            try
            {
                return EvaluateCore(chart, rate, rented, rowCount);
            }
            finally
            {
                ArrayPool<double>.Shared.Return(rented);
            }
        }

        /// <summary>Evaluates <paramref name="chart"/> across all <paramref name="rates"/>, reusing a single rented buffer and distinct-gap power tables.</summary>
        internal static VsrgRateSweepResult EvaluateSweep(PreparedVsrgChart chart, IReadOnlyList<double> rates)
        {
            ArgumentNullException.ThrowIfNull(chart);
            ArgumentNullException.ThrowIfNull(rates);

            var entries = new VsrgRateSweepEntry[rates.Count];
            for (int r = 0; r < rates.Count; r++)
                ValidateRate(rates[r]);

            int rowCount = chart.Rows.Length;
            if (rowCount == 0)
            {
                for (int r = 0; r < rates.Count; r++)
                {
                    double rate = rates[r];
                    entries[r] = new VsrgRateSweepEntry(
                        rate,
                        new VsrgDifficultyBreakdown(
                            0.0, rate, chart.Keymode, SkillsetRatings.Zero,
                            0.0, 0.0, chart.HoldRatio, chart.MineRatio, chart.ChordRatio, chart.ScratchRatio, 0, 0.0));
                }
                return new VsrgRateSweepResult(chart.Keymode, entries);
            }

            if (rates.Count == 0)
                return new VsrgRateSweepResult(chart.Keymode, entries);

            double[] rented = ArrayPool<double>.Shared.Rent(rowCount * SkillsetRatings.Count);
            try
            {
                if (rates.Count == 1)
                {
                    double rate = rates[0];
                    entries[0] = new VsrgRateSweepEntry(rate, EvaluateCore(chart, rate, rented, rowCount));
                    return new VsrgRateSweepResult(chart.Keymode, entries);
                }

                SweepPlan plan = BuildSweepPlan(chart);
                var tables = new SweepRateTables(plan.UniqueRowGaps.Length, plan.UniqueColGaps.Length, plan.UniqueScratchGaps.Length, plan.ScratchEnabled);
                for (int r = 0; r < rates.Count; r++)
                {
                    double rate = rates[r];
                    entries[r] = new VsrgRateSweepEntry(rate, EvaluateFromPlan(chart, plan, tables, rate, rented, rowCount));
                }
            }
            finally
            {
                ArrayPool<double>.Shared.Return(rented);
            }

            return new VsrgRateSweepResult(chart.Keymode, entries);
        }

        private readonly struct PrecomputedRow
        {
            public readonly int RowGapId;
            public readonly int JackHitStart;
            public readonly byte JackHitCount;
            public readonly byte Flags; // bit 0: StartsNewSection, bit 1: HasCj
            public readonly double StreamCoeff;
            public readonly double JsCoeff;
            public readonly double HsCoeff;
            public readonly double StaminaCoeff;
            public readonly double CjCoeff;
            public readonly double TechCoeff;

            public bool StartsNewSection => (Flags & 1) != 0;
            public bool HasCj => (Flags & 2) != 0;

            public PrecomputedRow(
                int rowGapId,
                int jackHitStart,
                byte jackHitCount,
                byte flags,
                double streamCoeff,
                double jsCoeff,
                double hsCoeff,
                double staminaCoeff,
                double cjCoeff,
                double techCoeff)
            {
                RowGapId = rowGapId;
                JackHitStart = jackHitStart;
                JackHitCount = jackHitCount;
                Flags = flags;
                StreamCoeff = streamCoeff;
                JsCoeff = jsCoeff;
                HsCoeff = hsCoeff;
                StaminaCoeff = staminaCoeff;
                CjCoeff = cjCoeff;
                TechCoeff = techCoeff;
            }
        }

        private readonly struct PrecomputedJackHit
        {
            public readonly byte Column;
            public readonly int GapId;
            public readonly double Coeff;

            public PrecomputedJackHit(byte column, int gapId, double coeff)
            {
                Column = column;
                GapId = gapId;
                Coeff = coeff;
            }
        }

        private readonly struct PrecomputedScratchRow
        {
            public readonly int ScratchGapId;
            public readonly byte ScratchCount;
            public readonly byte LeftNormalCount;
            public readonly byte RightNormalCount;
            public readonly byte Flags; // bit 0: HasScratch, bit 1: HasLeftScratch, bit 2: HasRightScratch
            public readonly double TimeMs;
            public readonly double PriorLeftNormalMs;
            public readonly double PriorRightNormalMs;
            public readonly double PriorLeftScratchMs;
            public readonly double PriorRightScratchMs;

            public bool HasScratch => (Flags & 1) != 0;
            public bool HasLeftScratch => (Flags & 2) != 0;
            public bool HasRightScratch => (Flags & 4) != 0;

            public PrecomputedScratchRow(
                int scratchGapId,
                byte scratchCount,
                byte leftNormalCount,
                byte rightNormalCount,
                byte flags,
                double timeMs,
                double priorLeftNormalMs,
                double priorRightNormalMs,
                double priorLeftScratchMs,
                double priorRightScratchMs)
            {
                ScratchGapId = scratchGapId;
                ScratchCount = scratchCount;
                LeftNormalCount = leftNormalCount;
                RightNormalCount = rightNormalCount;
                Flags = flags;
                TimeMs = timeMs;
                PriorLeftNormalMs = priorLeftNormalMs;
                PriorRightNormalMs = priorRightNormalMs;
                PriorLeftScratchMs = priorLeftScratchMs;
                PriorRightScratchMs = priorRightScratchMs;
            }
        }

        private sealed class SweepPlan
        {
            public required PrecomputedRow[] Rows { get; init; }
            public required PrecomputedJackHit[] JackHits { get; init; }
            public required PrecomputedScratchRow[] ScratchRows { get; init; }
            public required double[] UniqueRowGaps { get; init; }
            public required double[] UniqueColGaps { get; init; }
            public required double[] UniqueScratchGaps { get; init; }
            public required bool ScratchEnabled { get; init; }
            public required bool HasAnyChordjack { get; init; }
        }

        private sealed class SweepRateTables
        {
            public readonly double[] Speed25;
            public readonly double[] Speed30;
            public readonly double[] Speed40;
            public readonly double[] Exp45;
            public readonly double[] ExpStamina;
            public readonly double[] Exp50;
            public readonly double[] SpeedContention;
            public readonly double[] JackPow;
            public readonly double[] JackExp;
            public readonly double[] ScratchPow;

            public SweepRateTables(int rowGapCount, int colGapCount, int scratchGapCount, bool scratchEnabled)
            {
                Speed25 = new double[rowGapCount];
                Speed30 = new double[rowGapCount];
                Speed40 = new double[rowGapCount];
                Exp45 = new double[rowGapCount];
                ExpStamina = new double[rowGapCount];
                Exp50 = new double[rowGapCount];
                SpeedContention = scratchEnabled ? new double[rowGapCount] : Array.Empty<double>();
                JackPow = new double[colGapCount];
                JackExp = new double[colGapCount];
                ScratchPow = scratchEnabled ? new double[scratchGapCount] : Array.Empty<double>();
            }
        }

        private static int RegisterGap(Dictionary<long, int> map, List<double> list, double gapMs)
        {
            double canonical = gapMs == 0.0 ? 0.0 : gapMs;
            long bits = BitConverter.DoubleToInt64Bits(canonical);
            if (!map.TryGetValue(bits, out int id))
            {
                id = list.Count;
                map[bits] = id;
                list.Add(canonical);
            }
            return id;
        }

        private static SweepPlan BuildSweepPlan(PreparedVsrgChart chart)
        {
            ChordRow[] rows = chart.Rows;
            HandFingerProfile profile = chart.Profile;
            int rowCount = rows.Length;
            bool scratchEnabled = chart.Keymode.HasScratch && chart.ScratchNoteCount > 0;

            var preRows = new PrecomputedRow[rowCount];
            var jackHits = new List<PrecomputedJackHit>(chart.PlayableNoteCount);
            var scratchRows = scratchEnabled ? new PrecomputedScratchRow[rowCount] : Array.Empty<PrecomputedScratchRow>();

            var rowGapMap = new Dictionary<long, int>(128);
            var uniqueRowGaps = new List<double>(128);
            var colGapMap = new Dictionary<long, int>(256);
            var uniqueColGaps = new List<double>(256);
            var scratchGapMap = scratchEnabled ? new Dictionary<long, int>(64) : null;
            var uniqueScratchGaps = scratchEnabled ? new List<double>(64) : null;

            Span<double> colLastTimeMs = stackalloc double[KeymodeKey.MaxVsrgKeyCount];
            colLastTimeMs.Fill(-1.0);

            double firstRowTimeMs = rows[0].TimeMs;
            long currentSection = 0;
            int rowsSinceJump = int.MaxValue;
            int rowsSinceHand = int.MaxValue;
            double prevRawGapMs = -1.0;

            double lastScratchMs = -1.0;
            double lastLeftScratchMs = -1.0;
            double lastRightScratchMs = -1.0;
            double lastLeftNormalMs = -1.0;
            double lastRightNormalMs = -1.0;
            bool hasAnyChordjack = false;

            for (int i = 0; i < rowCount; i++)
            {
                ChordRow row = rows[i];
                long secIdx = (long)Math.Floor((row.TimeMs - firstRowTimeMs) / SectionDurationRawMs);
                byte flags = 0;
                if (i > 0 && secIdx != currentSection)
                {
                    flags |= 1;
                    currentSection = secIdx;
                }

                double rawDtRowMs = i > 0 ? Math.Max(0.0, row.TimeMs - rows[i - 1].TimeMs) : InitialRawGapMs;
                int rowGapId = RegisterGap(rowGapMap, uniqueRowGaps, rawDtRowMs);

                uint prevMask = i > 0 ? rows[i - 1].ColumnMask : 0U;
                int overlapCount = i > 0 ? BitOperations.PopCount(row.ColumnMask & prevMask) : 0;
                int chordSize = Math.Max(1, (int)row.ChordSize);
                int normalChordSize = row.ChordSize > row.ScratchCount ? (row.ChordSize - row.ScratchCount) : 0;
                int prevNormalSize = i > 0
                    ? (rows[i - 1].ChordSize > rows[i - 1].ScratchCount ? (rows[i - 1].ChordSize - rows[i - 1].ScratchCount) : 0)
                    : 0;
                double nonJackFraction = (double)(chordSize - overlapCount) / chordSize;
                double rowErg = row.AverageErgonomicWeight;

                double streamShape = normalChordSize <= 1 ? 1.00 : (normalChordSize == 2 ? 0.85 : 0.65);
                double streamCoeff = streamShape * (0.15 + 0.85 * nonJackFraction) * rowErg;

                double jsWeight = 0.0;
                if (normalChordSize == 2)
                {
                    jsWeight = prevNormalSize == 1 ? 2.35 : (i == 0 ? 1.10 : 0.55);
                    rowsSinceJump = 0;
                }
                else if (normalChordSize == 1)
                {
                    if (rowsSinceJump < int.MaxValue) rowsSinceJump++;
                    jsWeight = rowsSinceJump switch { 1 => 1.15, 2 => 0.85, 3 => 0.60, _ => 0.0 };
                }
                else
                {
                    if (rowsSinceJump < int.MaxValue) rowsSinceJump++;
                }
                double jsCoeff = jsWeight * (0.35 + 0.65 * nonJackFraction) * rowErg;

                double hsWeight = 0.0;
                if (normalChordSize >= 3)
                {
                    double handSizeFactor = 1.0 + 0.20 * Math.Min(normalChordSize - 3, 4);
                    hsWeight = prevNormalSize <= 2 ? 2.65 * handSizeFactor : 0.60 * handSizeFactor;
                    rowsSinceHand = 0;
                }
                else
                {
                    if (rowsSinceHand < int.MaxValue) rowsSinceHand++;
                    hsWeight = rowsSinceHand switch { 1 => 1.15, 2 => 0.85, 3 => 0.60, _ => 0.0 };
                }
                double hsCoeff = hsWeight * (0.40 + 0.60 * nonJackFraction) * rowErg;

                double staminaCoeff = 0.095 * Math.Pow(chordSize, 0.72) * rowErg;

                int jackHitStart = jackHits.Count;
                uint remainingCols = row.ColumnMask;
                while (remainingCols != 0U)
                {
                    int c = BitOperations.TrailingZeroCount(remainingCols);
                    remainingCols &= remainingCols - 1U;

                    if (colLastTimeMs[c] >= 0.0)
                    {
                        double rawDtColMs = Math.Max(0.0, row.TimeMs - colLastTimeMs[c]);
                        int colGapId = RegisterGap(colGapMap, uniqueColGaps, rawDtColMs);
                        bool immediateRepeat = i > 0 && ((prevMask >> c) & 1U) != 0U;
                        double repeatMult = immediateRepeat ? 1.35 : 0.45;
                        double chordDamp = chordSize == 1 ? 1.0 : (chordSize == 2 ? 0.80 : 0.72);
                        double colCoeff = profile[c].ErgonomicWeight * repeatMult * chordDamp * 0.28;
                        jackHits.Add(new PrecomputedJackHit((byte)c, colGapId, colCoeff));
                    }
                    colLastTimeMs[c] = row.TimeMs;
                }
                byte jackHitCount = (byte)(jackHits.Count - jackHitStart);

                double cjCoeff = 0.0;
                if (normalChordSize >= 2 && prevNormalSize >= 2)
                {
                    double overlapBoost = 1.0 + 0.55 * overlapCount;
                    double chordDensity = Math.Pow(normalChordSize, 0.85);
                    cjCoeff = 0.95 * chordDensity * overlapBoost * rowErg;
                    flags |= 2;
                    hasAnyChordjack = true;
                }

                double rhythmIrreg = 0.0;
                if (i >= 2)
                {
                    double maxGap = Math.Max(prevRawGapMs, rawDtRowMs);
                    if (maxGap > 1.0 && maxGap <= 600.0)
                    {
                        double rawRatio = Math.Abs(rawDtRowMs - prevRawGapMs) / maxGap;
                        if (rawRatio > 0.08)
                            rhythmIrreg = (rawRatio - 0.08) / 0.92;
                    }
                }

                double anchorScore = 0.0;
                if (i >= 2)
                {
                    uint anchorMask = row.ColumnMask & rows[i - 2].ColumnMask & ~prevMask;
                    int anchorCount = BitOperations.PopCount(anchorMask);
                    if (anchorCount > 0)
                    {
                        bool movingOtherFingers = i >= 3 && prevMask != rows[i - 3].ColumnMask;
                        anchorScore = Math.Min(anchorCount, 2) * (movingOtherFingers ? 0.95 : 0.45);
                    }
                }

                double holdTech = 0.85 * Math.Min((int)row.ActiveHoldOverlapCount, 4)
                    + (row.HasHoldStart ? 0.25 : 0.0)
                    + 0.65 * Math.Min((int)row.NearbyHoldReleaseCount, 3);

                double crossoverTech = 0.0;
                if (row.CenterCount > 0 && (row.LeftCount > 0 || row.RightCount > 0))
                {
                    crossoverTech = 0.70;
                }
                else if (i > 0)
                {
                    ChordRow prev = rows[i - 1];
                    bool toCenter = row.CenterCount > 0 && (prev.LeftCount > 0 || prev.RightCount > 0);
                    bool fromCenter = prev.CenterCount > 0 && (row.LeftCount > 0 || row.RightCount > 0);
                    if (toCenter || fromCenter)
                        crossoverTech = 0.70;
                }

                double mineTech = 0.65 * Math.Min((int)row.NearbyMineCount, 3);
                double techFeature = 1.65 * rhythmIrreg + 0.90 * anchorScore + holdTech + crossoverTech + mineTech;
                double techCoeff = techFeature * rowErg;

                preRows[i] = new PrecomputedRow(
                    rowGapId,
                    jackHitStart,
                    jackHitCount,
                    flags,
                    streamCoeff,
                    jsCoeff,
                    hsCoeff,
                    staminaCoeff,
                    cjCoeff,
                    techCoeff);

                if (scratchEnabled)
                {
                    int scratchGapId = -1;
                    byte scFlags = 0;
                    if (row.HasScratch)
                    {
                        scFlags |= 1;
                        double rawDtScratchMs = lastScratchMs >= 0.0 ? Math.Max(0.0, row.TimeMs - lastScratchMs) : InitialRawGapMs;
                        scratchGapId = RegisterGap(scratchGapMap!, uniqueScratchGaps!, rawDtScratchMs);
                    }
                    if (row.LeftScratchMask != 0U) scFlags |= 2;
                    if (row.RightScratchMask != 0U) scFlags |= 4;

                    scratchRows[i] = new PrecomputedScratchRow(
                        scratchGapId,
                        row.ScratchCount,
                        row.LeftNormalCount,
                        row.RightNormalCount,
                        scFlags,
                        row.TimeMs,
                        lastLeftNormalMs,
                        lastRightNormalMs,
                        lastLeftScratchMs,
                        lastRightScratchMs);

                    if (row.HasScratch) lastScratchMs = row.TimeMs;
                    if (row.LeftScratchMask != 0U) lastLeftScratchMs = row.TimeMs;
                    if (row.RightScratchMask != 0U) lastRightScratchMs = row.TimeMs;
                    if (row.LeftNormalMask != 0U) lastLeftNormalMs = row.TimeMs;
                    if (row.RightNormalMask != 0U) lastRightNormalMs = row.TimeMs;
                }

                prevRawGapMs = rawDtRowMs;
            }

            return new SweepPlan
            {
                Rows = preRows,
                JackHits = jackHits.ToArray(),
                ScratchRows = scratchRows,
                UniqueRowGaps = uniqueRowGaps.ToArray(),
                UniqueColGaps = uniqueColGaps.ToArray(),
                UniqueScratchGaps = uniqueScratchGaps != null ? uniqueScratchGaps.ToArray() : Array.Empty<double>(),
                ScratchEnabled = scratchEnabled,
                HasAnyChordjack = hasAnyChordjack
            };
        }

        private static VsrgDifficultyBreakdown EvaluateFromPlan(
            PreparedVsrgChart chart,
            SweepPlan plan,
            SweepRateTables tables,
            double rate,
            double[] buffer,
            int stride)
        {
            double invRateMs = 1000.0 * rate;
            double[] uniqueRowGaps = plan.UniqueRowGaps;
            double[] speed25Table = tables.Speed25;
            double[] speed30Table = tables.Speed30;
            double[] speed40Table = tables.Speed40;
            double[] exp45Table = tables.Exp45;
            double[] expStaminaTable = tables.ExpStamina;
            double[] exp50Table = tables.Exp50;
            double[] speedContentionTable = tables.SpeedContention;
            bool hasCj = plan.HasAnyChordjack;
            bool scratchEnabled = plan.ScratchEnabled;

            for (int u = 0; u < uniqueRowGaps.Length; u++)
            {
                double dtRow = Math.Max(uniqueRowGaps[u] / invRateMs, DtMinSeconds);
                double invDt015 = 1.0 / (dtRow + 0.015);
                speed25Table[u] = Math.Pow(invDt015, 0.25);
                speed30Table[u] = Math.Pow(invDt015, 0.30);
                if (hasCj)
                    speed40Table[u] = Math.Pow(1.0 / (dtRow + 0.020), 0.40);
                exp45Table[u] = Math.Exp(-dtRow / TauStream);
                expStaminaTable[u] = Math.Exp(-dtRow / TauStamina);
                exp50Table[u] = Math.Exp(-dtRow / TauTechnical);
                if (scratchEnabled)
                    speedContentionTable[u] = Math.Pow(1.0 / (dtRow + 0.025), 0.30);
            }

            double[] uniqueColGaps = plan.UniqueColGaps;
            double[] jackPowTable = tables.JackPow;
            double[] jackExpTable = tables.JackExp;
            for (int u = 0; u < uniqueColGaps.Length; u++)
            {
                double dtCol = Math.Max(uniqueColGaps[u] / invRateMs, DtMinSeconds);
                jackPowTable[u] = Math.Pow(1.0 / (dtCol + 0.030), 1.25);
                jackExpTable[u] = Math.Exp(-dtCol / TauJack);
            }

            double[] scratchPowTable = tables.ScratchPow;
            if (scratchEnabled)
            {
                double[] uniqueScratchGaps = plan.UniqueScratchGaps;
                for (int u = 0; u < uniqueScratchGaps.Length; u++)
                {
                    double dtScratch = Math.Max(uniqueScratchGaps[u] / invRateMs, DtMinSeconds);
                    scratchPowTable[u] = Math.Pow(1.0 / (dtScratch + 0.025), 0.55);
                }
            }

            Span<double> pStream = buffer.AsSpan(0 * stride, stride);
            Span<double> pJump = buffer.AsSpan(1 * stride, stride);
            Span<double> pHand = buffer.AsSpan(2 * stride, stride);
            Span<double> pStamina = buffer.AsSpan(3 * stride, stride);
            Span<double> pJack = buffer.AsSpan(4 * stride, stride);
            Span<double> pChordjack = buffer.AsSpan(5 * stride, stride);
            Span<double> pTech = buffer.AsSpan(6 * stride, stride);
            Span<double> pScratch = buffer.AsSpan(7 * stride, stride);

            Span<double> colJackStrain = stackalloc double[KeymodeKey.MaxVsrgKeyCount];
            colJackStrain.Clear();

            double sStream = 0.0, sJump = 0.0, sHand = 0.0, sStamina = 0.0;
            double sChordjack = 0.0, sTech = 0.0, sScratch = 0.0;

            double curStream = 0.0, curJump = 0.0, curHand = 0.0, curStamina = 0.0;
            double curJack = 0.0, curChordjack = 0.0, curTech = 0.0, curScratch = 0.0;

            int sectionCount = 0;
            PrecomputedRow[] preRows = plan.Rows;
            PrecomputedJackHit[] jackHits = plan.JackHits;
            PrecomputedScratchRow[] scratchRows = plan.ScratchRows;

            for (int i = 0; i < preRows.Length; i++)
            {
                ref readonly PrecomputedRow row = ref preRows[i];
                if (row.StartsNewSection)
                {
                    pStream[sectionCount] = curStream;
                    pJump[sectionCount] = curJump;
                    pHand[sectionCount] = curHand;
                    pStamina[sectionCount] = curStamina;
                    pJack[sectionCount] = curJack;
                    pChordjack[sectionCount] = curChordjack;
                    pTech[sectionCount] = curTech;
                    pScratch[sectionCount] = curScratch;
                    sectionCount++;

                    curStream = curJump = curHand = curStamina = 0.0;
                    curJack = curChordjack = curTech = curScratch = 0.0;
                }

                int rg = row.RowGapId;
                double speed25 = speed25Table[rg];
                double exp45 = exp45Table[rg];

                sStream = sStream * exp45 + row.StreamCoeff * speed25;
                sJump = sJump * exp45 + row.JsCoeff * speed25;
                sHand = sHand * exp45 + row.HsCoeff * speed25;
                sStamina = sStamina * expStaminaTable[rg] + row.StaminaCoeff * speed25;

                double rowJackPeak = 0.0;
                int hitStart = row.JackHitStart;
                int hitEnd = hitStart + row.JackHitCount;
                for (int h = hitStart; h < hitEnd; h++)
                {
                    ref readonly PrecomputedJackHit hit = ref jackHits[h];
                    int c = hit.Column;
                    double strain = colJackStrain[c] * jackExpTable[hit.GapId] + hit.Coeff * jackPowTable[hit.GapId];
                    colJackStrain[c] = strain;
                    if (strain > rowJackPeak)
                        rowJackPeak = strain;
                }

                double cjDelta = row.HasCj ? row.CjCoeff * speed40Table[rg] : 0.0;
                sChordjack = sChordjack * exp45 + cjDelta;

                double exp50 = exp50Table[rg];
                sTech = sTech * exp50 + row.TechCoeff * speed30Table[rg];

                if (scratchEnabled)
                {
                    ref readonly PrecomputedScratchRow sc = ref scratchRows[i];
                    double scratchDelta = 0.0;
                    double speedContention = speedContentionTable[rg];

                    if (sc.HasScratch)
                    {
                        scratchDelta += sc.ScratchCount * 1.40 * scratchPowTable[sc.ScratchGapId];

                        double leftContention = ComputeScratchContention(
                            sc.HasLeftScratch, sc.LeftNormalCount, sc.TimeMs, sc.PriorLeftNormalMs, rate);
                        double rightContention = ComputeScratchContention(
                            sc.HasRightScratch, sc.RightNormalCount, sc.TimeMs, sc.PriorRightNormalMs, rate);
                        scratchDelta += (leftContention + rightContention) * speedContention;
                    }

                    double leftAfter = ComputePostScratchContention(
                        sc.LeftNormalCount, !sc.HasLeftScratch, sc.TimeMs, sc.PriorLeftScratchMs, rate);
                    double rightAfter = ComputePostScratchContention(
                        sc.RightNormalCount, !sc.HasRightScratch, sc.TimeMs, sc.PriorRightScratchMs, rate);
                    scratchDelta += (leftAfter + rightAfter) * speedContention;

                    sScratch = sScratch * exp50 + scratchDelta;
                }

                if (sStream > curStream) curStream = sStream;
                if (sJump > curJump) curJump = sJump;
                if (sHand > curHand) curHand = sHand;
                if (sStamina > curStamina) curStamina = sStamina;
                if (rowJackPeak > curJack) curJack = rowJackPeak;
                if (sChordjack > curChordjack) curChordjack = sChordjack;
                if (sTech > curTech) curTech = sTech;
                if (sScratch > curScratch) curScratch = sScratch;
            }

            pStream[sectionCount] = curStream;
            pJump[sectionCount] = curJump;
            pHand[sectionCount] = curHand;
            pStamina[sectionCount] = curStamina;
            pJack[sectionCount] = curJack;
            pChordjack[sectionCount] = curChordjack;
            pTech[sectionCount] = curTech;
            pScratch[sectionCount] = curScratch;
            sectionCount++;

            double keyScale = chart.Profile.KeyCountScale;
            double rStream = FinalizeSkillset(pStream[..sectionCount], BurstSectionWeight, ScaleStream * keyScale);
            double rJump = FinalizeSkillset(pJump[..sectionCount], BurstSectionWeight, ScaleJumpstream * keyScale);
            double rHand = FinalizeSkillset(pHand[..sectionCount], BurstSectionWeight, ScaleHandstream * keyScale);
            double rStamina = FinalizeSkillset(pStamina[..sectionCount], StaminaSectionWeight, ScaleStamina * keyScale);
            double rJack = FinalizeSkillset(pJack[..sectionCount], BurstSectionWeight, ScaleJack * keyScale);
            double rChordjack = FinalizeSkillset(pChordjack[..sectionCount], BurstSectionWeight, ScaleChordjack * keyScale);
            double rTech = FinalizeSkillset(pTech[..sectionCount], BurstSectionWeight, ScaleTechnical * keyScale);
            double rScratch = scratchEnabled
                ? FinalizeSkillset(pScratch[..sectionCount], BurstSectionWeight, ScaleScratch * keyScale)
                : 0.0;

            var skillsets = new SkillsetRatings(rStream, rJump, rHand, rStamina, rJack, rChordjack, rTech, rScratch);
            double overall = ComputeOverall(skillsets);

            double effectiveDurationSeconds = Math.Max(MinSpanSeconds, chart.RawSpanSeconds) / rate;
            double averageNps = chart.PlayableNoteCount / effectiveDurationSeconds;
            double peakNps = ComputePeakNps(chart.Notes, rate);

            return new VsrgDifficultyBreakdown(
                overall,
                rate,
                chart.Keymode,
                skillsets,
                averageNps,
                peakNps,
                chart.HoldRatio,
                chart.MineRatio,
                chart.ChordRatio,
                chart.ScratchRatio,
                chart.PlayableNoteCount,
                effectiveDurationSeconds);
        }

        internal static void ValidateRate(double rate)
        {
            if (!double.IsFinite(rate) || rate <= 0.0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(rate),
                    rate,
                    "ERR_RATING_INVALID_RATE: rate must be finite and greater than 0.");
            }
        }

        private static VsrgDifficultyBreakdown EvaluateCore(PreparedVsrgChart chart, double rate, double[] buffer, int stride)
        {
            ChordRow[] rows = chart.Rows;
            HandFingerProfile profile = chart.Profile;
            int rowCount = rows.Length;
            int keyCount = profile.KeyCount;
            bool scratchEnabled = chart.Keymode.HasScratch && chart.ScratchNoteCount > 0;

            Span<double> pStream = buffer.AsSpan(0 * stride, stride);
            Span<double> pJump = buffer.AsSpan(1 * stride, stride);
            Span<double> pHand = buffer.AsSpan(2 * stride, stride);
            Span<double> pStamina = buffer.AsSpan(3 * stride, stride);
            Span<double> pJack = buffer.AsSpan(4 * stride, stride);
            Span<double> pChordjack = buffer.AsSpan(5 * stride, stride);
            Span<double> pTech = buffer.AsSpan(6 * stride, stride);
            Span<double> pScratch = buffer.AsSpan(7 * stride, stride);

            Span<double> colJackStrain = stackalloc double[KeymodeKey.MaxVsrgKeyCount];
            Span<double> colLastTimeMs = stackalloc double[KeymodeKey.MaxVsrgKeyCount];
            colJackStrain.Clear();
            colLastTimeMs.Fill(-1.0);

            double sStream = 0.0, sJump = 0.0, sHand = 0.0, sStamina = 0.0;
            double sChordjack = 0.0, sTech = 0.0, sScratch = 0.0;

            double curStream = 0.0, curJump = 0.0, curHand = 0.0, curStamina = 0.0;
            double curJack = 0.0, curChordjack = 0.0, curTech = 0.0, curScratch = 0.0;

            int sectionCount = 0;
            double firstRowTimeMs = rows[0].TimeMs;
            long currentSection = 0;

            int rowsSinceJump = int.MaxValue;
            int rowsSinceHand = int.MaxValue;
            double prevRawGapMs = -1.0;

            double lastScratchMs = -1.0;
            double lastLeftScratchMs = -1.0;
            double lastRightScratchMs = -1.0;
            double lastLeftNormalMs = -1.0;
            double lastRightNormalMs = -1.0;

            for (int i = 0; i < rowCount; i++)
            {
                ChordRow row = rows[i];
                long secIdx = (long)Math.Floor((row.TimeMs - firstRowTimeMs) / SectionDurationRawMs);
                if (i > 0 && secIdx != currentSection)
                {
                    pStream[sectionCount] = curStream;
                    pJump[sectionCount] = curJump;
                    pHand[sectionCount] = curHand;
                    pStamina[sectionCount] = curStamina;
                    pJack[sectionCount] = curJack;
                    pChordjack[sectionCount] = curChordjack;
                    pTech[sectionCount] = curTech;
                    pScratch[sectionCount] = curScratch;
                    sectionCount++;

                    curStream = curJump = curHand = curStamina = 0.0;
                    curJack = curChordjack = curTech = curScratch = 0.0;
                    currentSection = secIdx;
                }

                double rawDtRowMs = i > 0 ? Math.Max(0.0, row.TimeMs - rows[i - 1].TimeMs) : InitialRawGapMs;
                double dtRow = Math.Max(rawDtRowMs / (1000.0 * rate), DtMinSeconds);

                uint prevMask = i > 0 ? rows[i - 1].ColumnMask : 0U;
                int overlapCount = i > 0 ? BitOperations.PopCount(row.ColumnMask & prevMask) : 0;
                int chordSize = Math.Max(1, (int)row.ChordSize);
                int normalChordSize = row.ChordSize > row.ScratchCount ? (row.ChordSize - row.ScratchCount) : 0;
                int prevNormalSize = i > 0
                    ? (rows[i - 1].ChordSize > rows[i - 1].ScratchCount ? (rows[i - 1].ChordSize - rows[i - 1].ScratchCount) : 0)
                    : 0;
                double nonJackFraction = (double)(chordSize - overlapCount) / chordSize;
                double rowErg = row.AverageErgonomicWeight;

                double speed25 = Math.Pow(1.0 / (dtRow + 0.015), 0.25);
                double speed30 = Math.Pow(1.0 / (dtRow + 0.015), 0.30);

                // Stream
                double streamShape = normalChordSize <= 1 ? 1.00 : (normalChordSize == 2 ? 0.85 : 0.65);
                double streamDelta = streamShape * (0.15 + 0.85 * nonJackFraction) * rowErg * speed25;
                sStream = sStream * Math.Exp(-dtRow / TauStream) + streamDelta;

                // Jumpstream (uses normal-key chord size so turntable + single key scores as Scratch, not Jumpstream)
                double jsWeight = 0.0;
                if (normalChordSize == 2)
                {
                    jsWeight = prevNormalSize == 1 ? 2.35 : (i == 0 ? 1.10 : 0.55);
                    rowsSinceJump = 0;
                }
                else if (normalChordSize == 1)
                {
                    if (rowsSinceJump < int.MaxValue) rowsSinceJump++;
                    jsWeight = rowsSinceJump switch { 1 => 1.15, 2 => 0.85, 3 => 0.60, _ => 0.0 };
                }
                else
                {
                    if (rowsSinceJump < int.MaxValue) rowsSinceJump++;
                }
                double jsDelta = jsWeight * (0.35 + 0.65 * nonJackFraction) * rowErg * speed25;
                sJump = sJump * Math.Exp(-dtRow / TauJumpstream) + jsDelta;

                // Handstream
                double hsWeight = 0.0;
                if (normalChordSize >= 3)
                {
                    double handSizeFactor = 1.0 + 0.20 * Math.Min(normalChordSize - 3, 4);
                    hsWeight = prevNormalSize <= 2 ? 2.65 * handSizeFactor : 0.60 * handSizeFactor;
                    rowsSinceHand = 0;
                }
                else
                {
                    if (rowsSinceHand < int.MaxValue) rowsSinceHand++;
                    hsWeight = rowsSinceHand switch { 1 => 1.15, 2 => 0.85, 3 => 0.60, _ => 0.0 };
                }
                double hsDelta = hsWeight * (0.40 + 0.60 * nonJackFraction) * rowErg * speed25;
                sHand = sHand * Math.Exp(-dtRow / TauHandstream) + hsDelta;

                // Stamina (long time constant leaky integrator)
                double staminaDelta = 0.095 * Math.Pow(chordSize, 0.72) * rowErg * speed25;
                sStamina = sStamina * Math.Exp(-dtRow / TauStamina) + staminaDelta;

                // JackSpeed (per-column consecutive hit speed)
                double rowJackPeak = 0.0;
                uint remainingCols = row.ColumnMask;
                while (remainingCols != 0U)
                {
                    int c = BitOperations.TrailingZeroCount(remainingCols);
                    remainingCols &= remainingCols - 1U;

                    if (colLastTimeMs[c] >= 0.0)
                    {
                        double rawDtColMs = Math.Max(0.0, row.TimeMs - colLastTimeMs[c]);
                        double dtCol = Math.Max(rawDtColMs / (1000.0 * rate), DtMinSeconds);
                        bool immediateRepeat = i > 0 && ((prevMask >> c) & 1U) != 0U;
                        double repeatMult = immediateRepeat ? 1.35 : 0.45;
                        double chordDamp = chordSize == 1 ? 1.0 : (chordSize == 2 ? 0.80 : 0.72);
                        double colDelta = profile[c].ErgonomicWeight * repeatMult * chordDamp
                            * 0.28 * Math.Pow(1.0 / (dtCol + 0.030), 1.25);
                        colJackStrain[c] = colJackStrain[c] * Math.Exp(-dtCol / TauJack) + colDelta;
                        if (colJackStrain[c] > rowJackPeak)
                            rowJackPeak = colJackStrain[c];
                    }
                    colLastTimeMs[c] = row.TimeMs;
                }

                // Chordjack (consecutive multi-note normal chords)
                double cjDelta = 0.0;
                if (normalChordSize >= 2 && prevNormalSize >= 2)
                {
                    double overlapBoost = 1.0 + 0.55 * overlapCount;
                    double chordDensity = Math.Pow(normalChordSize, 0.85);
                    cjDelta = 0.95 * chordDensity * overlapBoost * rowErg * Math.Pow(1.0 / (dtRow + 0.020), 0.40);
                }
                sChordjack = sChordjack * Math.Exp(-dtRow / TauChordjack) + cjDelta;

                // Technical (irregular rhythm, anchors, holds, center-thumb crossovers, mine proximity)
                double rhythmIrreg = 0.0;
                if (i >= 2)
                {
                    double maxGap = Math.Max(prevRawGapMs, rawDtRowMs);
                    if (maxGap > 1.0 && maxGap <= 600.0)
                    {
                        double rawRatio = Math.Abs(rawDtRowMs - prevRawGapMs) / maxGap;
                        if (rawRatio > 0.08)
                            rhythmIrreg = (rawRatio - 0.08) / 0.92;
                    }
                }

                double anchorScore = 0.0;
                if (i >= 2)
                {
                    uint anchorMask = row.ColumnMask & rows[i - 2].ColumnMask & ~prevMask;
                    int anchorCount = BitOperations.PopCount(anchorMask);
                    if (anchorCount > 0)
                    {
                        bool movingOtherFingers = i >= 3 && prevMask != rows[i - 3].ColumnMask;
                        anchorScore = Math.Min(anchorCount, 2) * (movingOtherFingers ? 0.95 : 0.45);
                    }
                }

                double holdTech = 0.85 * Math.Min((int)row.ActiveHoldOverlapCount, 4)
                    + (row.HasHoldStart ? 0.25 : 0.0)
                    + 0.65 * Math.Min((int)row.NearbyHoldReleaseCount, 3);

                double crossoverTech = 0.0;
                if (row.CenterCount > 0 && (row.LeftCount > 0 || row.RightCount > 0))
                {
                    crossoverTech = 0.70;
                }
                else if (i > 0)
                {
                    ChordRow prev = rows[i - 1];
                    bool toCenter = row.CenterCount > 0 && (prev.LeftCount > 0 || prev.RightCount > 0);
                    bool fromCenter = prev.CenterCount > 0 && (row.LeftCount > 0 || row.RightCount > 0);
                    if (toCenter || fromCenter)
                        crossoverTech = 0.70;
                }

                double mineTech = 0.65 * Math.Min((int)row.NearbyMineCount, 3);
                double techFeature = 1.65 * rhythmIrreg + 0.90 * anchorScore + holdTech + crossoverTech + mineTech;
                double techDelta = techFeature * rowErg * speed30;
                sTech = sTech * Math.Exp(-dtRow / TauTechnical) + techDelta;

                // Scratch (scratch burst speed + symmetric same-hand normal-key contention)
                if (scratchEnabled)
                {
                    double scratchDecay = Math.Exp(-dtRow / TauScratch);
                    double scratchDelta = 0.0;
                    double speedContention = Math.Pow(1.0 / (dtRow + 0.025), 0.30);

                    if (row.HasScratch)
                    {
                        double rawDtScratchMs = lastScratchMs >= 0.0 ? Math.Max(0.0, row.TimeMs - lastScratchMs) : InitialRawGapMs;
                        double dtScratch = Math.Max(rawDtScratchMs / (1000.0 * rate), DtMinSeconds);
                        scratchDelta += row.ScratchCount * 1.40 * Math.Pow(1.0 / (dtScratch + 0.025), 0.55);

                        double leftContention = ComputeScratchContention(
                            row.LeftScratchMask != 0U, row.LeftNormalCount, row.TimeMs, lastLeftNormalMs, rate);
                        double rightContention = ComputeScratchContention(
                            row.RightScratchMask != 0U, row.RightNormalCount, row.TimeMs, lastRightNormalMs, rate);
                        scratchDelta += (leftContention + rightContention) * speedContention;
                    }

                    double leftAfter = ComputePostScratchContention(
                        row.LeftNormalCount, row.LeftScratchMask == 0U, row.TimeMs, lastLeftScratchMs, rate);
                    double rightAfter = ComputePostScratchContention(
                        row.RightNormalCount, row.RightScratchMask == 0U, row.TimeMs, lastRightScratchMs, rate);
                    scratchDelta += (leftAfter + rightAfter) * speedContention;

                    sScratch = sScratch * scratchDecay + scratchDelta;

                    if (row.HasScratch) lastScratchMs = row.TimeMs;
                    if (row.LeftScratchMask != 0U) lastLeftScratchMs = row.TimeMs;
                    if (row.RightScratchMask != 0U) lastRightScratchMs = row.TimeMs;
                    if (row.LeftNormalMask != 0U) lastLeftNormalMs = row.TimeMs;
                    if (row.RightNormalMask != 0U) lastRightNormalMs = row.TimeMs;
                }

                if (sStream > curStream) curStream = sStream;
                if (sJump > curJump) curJump = sJump;
                if (sHand > curHand) curHand = sHand;
                if (sStamina > curStamina) curStamina = sStamina;
                if (rowJackPeak > curJack) curJack = rowJackPeak;
                if (sChordjack > curChordjack) curChordjack = sChordjack;
                if (sTech > curTech) curTech = sTech;
                if (sScratch > curScratch) curScratch = sScratch;

                prevRawGapMs = rawDtRowMs;
            }

            pStream[sectionCount] = curStream;
            pJump[sectionCount] = curJump;
            pHand[sectionCount] = curHand;
            pStamina[sectionCount] = curStamina;
            pJack[sectionCount] = curJack;
            pChordjack[sectionCount] = curChordjack;
            pTech[sectionCount] = curTech;
            pScratch[sectionCount] = curScratch;
            sectionCount++;

            double keyScale = profile.KeyCountScale;
            double rStream = FinalizeSkillset(pStream[..sectionCount], BurstSectionWeight, ScaleStream * keyScale);
            double rJump = FinalizeSkillset(pJump[..sectionCount], BurstSectionWeight, ScaleJumpstream * keyScale);
            double rHand = FinalizeSkillset(pHand[..sectionCount], BurstSectionWeight, ScaleHandstream * keyScale);
            double rStamina = FinalizeSkillset(pStamina[..sectionCount], StaminaSectionWeight, ScaleStamina * keyScale);
            double rJack = FinalizeSkillset(pJack[..sectionCount], BurstSectionWeight, ScaleJack * keyScale);
            double rChordjack = FinalizeSkillset(pChordjack[..sectionCount], BurstSectionWeight, ScaleChordjack * keyScale);
            double rTech = FinalizeSkillset(pTech[..sectionCount], BurstSectionWeight, ScaleTechnical * keyScale);
            double rScratch = scratchEnabled
                ? FinalizeSkillset(pScratch[..sectionCount], BurstSectionWeight, ScaleScratch * keyScale)
                : 0.0;

            var skillsets = new SkillsetRatings(rStream, rJump, rHand, rStamina, rJack, rChordjack, rTech, rScratch);
            double overall = ComputeOverall(skillsets);

            double effectiveDurationSeconds = Math.Max(MinSpanSeconds, chart.RawSpanSeconds) / rate;
            double averageNps = chart.PlayableNoteCount / effectiveDurationSeconds;
            double peakNps = ComputePeakNps(chart.Notes, rate);

            return new VsrgDifficultyBreakdown(
                overall,
                rate,
                chart.Keymode,
                skillsets,
                averageNps,
                peakNps,
                chart.HoldRatio,
                chart.MineRatio,
                chart.ChordRatio,
                chart.ScratchRatio,
                chart.PlayableNoteCount,
                effectiveDurationSeconds);
        }

        private static double ComputeScratchContention(
            bool hasHandScratch,
            int sameHandNormalCount,
            double rowTimeMs,
            double lastHandNormalMs,
            double rate)
        {
            if (!hasHandScratch)
                return 0.0;

            double contention = 0.95 * sameHandNormalCount;
            if (lastHandNormalMs >= 0.0)
            {
                double dtPrior = Math.Max((rowTimeMs - lastHandNormalMs) / (1000.0 * rate), DtMinSeconds);
                if (dtPrior < ScratchContentionWindowSec)
                    contention += 0.85 * ((ScratchContentionWindowSec - dtPrior) / ScratchContentionWindowSec);
            }
            return contention;
        }

        private static double ComputePostScratchContention(
            int sameHandNormalCount,
            bool noScratchOnHand,
            double rowTimeMs,
            double lastHandScratchMs,
            double rate)
        {
            if (sameHandNormalCount <= 0 || !noScratchOnHand || lastHandScratchMs < 0.0)
                return 0.0;

            double dtAfter = Math.Max((rowTimeMs - lastHandScratchMs) / (1000.0 * rate), DtMinSeconds);
            if (dtAfter >= ScratchContentionWindowSec)
                return 0.0;

            return 0.85 * sameHandNormalCount * ((ScratchContentionWindowSec - dtAfter) / ScratchContentionWindowSec);
        }

        private static double FinalizeSkillset(Span<double> sectionPeaks, double decayWeight, double scale)
        {
            if (sectionPeaks.Length == 0)
                return 0.0;

            sectionPeaks.Sort();
            double sum = 0.0;
            double weight = 1.0 - decayWeight;
            for (int i = sectionPeaks.Length - 1; i >= 0; i--)
            {
                double v = sectionPeaks[i];
                if (v <= 0.0)
                    break;
                sum += v * weight;
                weight *= decayWeight;
            }

            if (sum <= 0.0 || !double.IsFinite(sum))
                return 0.0;

            double rating = scale * Math.Pow(sum, RatingExponent);
            return double.IsFinite(rating) && rating > 0.0 ? rating : 0.0;
        }

        private static double ComputeOverall(SkillsetRatings s)
        {
            double acc = Math.Pow(s.Stream, OverallNormExponent)
                + Math.Pow(s.Jumpstream, OverallNormExponent)
                + Math.Pow(s.Handstream, OverallNormExponent)
                + Math.Pow(s.Stamina, OverallNormExponent)
                + Math.Pow(s.JackSpeed, OverallNormExponent)
                + Math.Pow(s.Chordjack, OverallNormExponent)
                + Math.Pow(s.Technical, OverallNormExponent)
                + Math.Pow(s.Scratch, OverallNormExponent);

            if (acc <= 0.0 || !double.IsFinite(acc))
                return 0.0;

            double overall = OverallNormScale * Math.Pow(acc, 1.0 / OverallNormExponent);
            return double.IsFinite(overall) && overall > 0.0 ? overall : 0.0;
        }

        private static double ComputePeakNps(NoteEvent[] sortedNotes, double rate)
        {
            double windowRawMs = PeakWindowSeconds * 1000.0 * rate;
            double limit = windowRawMs + PeakWindowEpsilon * 1000.0 * rate;
            int peak = 0;
            int left = 0;

            for (int right = 0; right < sortedNotes.Length; right++)
            {
                while (sortedNotes[right].StartTimeMs - sortedNotes[left].StartTimeMs > limit)
                    left++;
                int count = right - left + 1;
                if (count > peak)
                    peak = count;
            }

            return peak;
        }
    }
}
