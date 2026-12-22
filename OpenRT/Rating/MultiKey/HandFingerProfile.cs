using System;
using System.Collections.Generic;
using OpenRT.Beatmaps;

namespace OpenRT.Rating
{
    /// <summary>Symmetric hand assignment for a VSRG lane.</summary>
    public enum HandSide : byte
    {
        Left = 0,
        Center = 1,
        Right = 2
    }

    /// <summary>Anatomical finger role assigned to a VSRG lane.</summary>
    public enum FingerRole : byte
    {
        Thumb = 0,
        Index = 1,
        Middle = 2,
        Ring = 3,
        Pinky = 4,
        Turntable = 5
    }

    /// <summary>Ergonomic and hand-mapping metadata for one column in a <see cref="HandFingerProfile"/>.</summary>
    public readonly record struct LaneTopology(
        int Column,
        HandSide Hand,
        FingerRole Finger,
        double ErgonomicWeight,
        bool IsScratch,
        int NormalIndex,
        int OutwardDistance);

    /// <summary>
    /// Keycount-specialized, mirror-symmetric hand and finger layout for VSRG keymodes across 1K to 18K.
    /// Specialized layouts cover 4K, 6K, 7K (center thumb), and scratch-aware modes such as 7K+1 using
    /// <see cref="KeymodeKey.RoleOf"/> rather than hardcoded column indices.
    /// </summary>
    public sealed class HandFingerProfile
    {
        private const double IndexWeight = 1.00;
        private const double MiddleWeight = 1.06;
        private const double ThumbWeight = 1.10;
        private const double RingWeight = 1.16;
        private const double ScratchWeight = 1.22;
        private const double FallbackOutwardStep = 0.06;
        private const double MaxFallbackWeight = 1.30;

        private readonly LaneTopology[] lanes;

        private HandFingerProfile(KeymodeKey keymode, LaneTopology[] lanes, int normalKeyCount, int scratchKeyCount, double keyCountScale)
        {
            Keymode = keymode;
            this.lanes = lanes;
            NormalKeyCount = normalKeyCount;
            ScratchKeyCount = scratchKeyCount;
            KeyCountScale = keyCountScale;
        }

        /// <summary>Sanitized VSRG keymode represented by this profile.</summary>
        public KeymodeKey Keymode { get; }

        /// <summary>Total number of lanes (normal plus scratch).</summary>
        public int KeyCount => lanes.Length;

        /// <summary>Number of non-scratch lanes.</summary>
        public int NormalKeyCount { get; }

        /// <summary>Number of scratch lanes.</summary>
        public int ScratchKeyCount { get; }

        /// <summary>Smooth keycount normalization multiplier anchored at 1.0 for 4K.</summary>
        public double KeyCountScale { get; }

        /// <summary>All lane topologies in column order <c>0..KeyCount-1</c>.</summary>
        public IReadOnlyList<LaneTopology> Lanes => lanes;

        /// <summary>Returns the topology for zero-based <paramref name="column"/>.</summary>
        public LaneTopology this[int column] => lanes[column];

        /// <summary>Builds a sanitized <see cref="HandFingerProfile"/> for <paramref name="keymode"/>.</summary>
        public static HandFingerProfile Create(KeymodeKey keymode) =>
            Create(keymode.KeyCount, keymode.Mode == GameMode.Vsrg ? keymode.ScratchMask : 0UL);

        /// <summary>Builds a sanitized <see cref="HandFingerProfile"/> for a VSRG key count and scratch bitmask.</summary>
        public static HandFingerProfile Create(int keyCount, ulong scratchMask = 0UL)
        {
            int clampedKeys = Math.Clamp(keyCount, KeymodeKey.MinVsrgKeyCount, KeymodeKey.MaxVsrgKeyCount);
            ulong validMask = (1UL << clampedKeys) - 1UL;
            ulong sanitizedMask = scratchMask & validMask;
            var keymode = KeymodeKey.Vsrg(clampedKeys, sanitizedMask);

            var lanes = new LaneTopology[clampedKeys];
            Span<int> normalColumns = stackalloc int[clampedKeys];
            int normalCount = 0;
            int scratchCount = 0;

            for (int c = 0; c < clampedKeys; c++)
            {
                if (keymode.RoleOf(c) == LaneRole.Scratch)
                {
                    HandSide scratchHand = ResolveScratchHand(c, clampedKeys);
                    int outward = ResolveScratchOutward(c, clampedKeys);
                    lanes[c] = new LaneTopology(c, scratchHand, FingerRole.Turntable, ScratchWeight, true, -1, outward);
                    scratchCount++;
                }
                else
                {
                    normalColumns[normalCount++] = c;
                }
            }

            AssignNormalLanes(lanes, normalColumns[..normalCount]);
            double keyScale = ComputeKeyCountScale(clampedKeys);
            return new HandFingerProfile(keymode, lanes, normalCount, scratchCount, keyScale);
        }

        /// <summary>Returns the mirror column index for <paramref name="column"/>.</summary>
        public int MirrorColumn(int column) => KeyCount - 1 - column;

        /// <summary>Mirrors the low <paramref name="keyCount"/> bits of <paramref name="scratchMask"/>.</summary>
        public static ulong MirrorScratchMask(int keyCount, ulong scratchMask)
        {
            int clampedKeys = Math.Clamp(keyCount, KeymodeKey.MinVsrgKeyCount, KeymodeKey.MaxVsrgKeyCount);
            ulong mirrored = 0UL;
            for (int c = 0; c < clampedKeys; c++)
            {
                if (((scratchMask >> c) & 1UL) != 0UL)
                    mirrored |= 1UL << (clampedKeys - 1 - c);
            }
            return mirrored;
        }

        private static HandSide ResolveScratchHand(int column, int keyCount)
        {
            int twiceCol = column * 2;
            int threshold = keyCount - 1;
            if (twiceCol < threshold) return HandSide.Left;
            if (twiceCol > threshold) return HandSide.Right;
            return HandSide.Center;
        }

        private static int ResolveScratchOutward(int column, int keyCount)
        {
            int half = keyCount / 2;
            if (column * 2 < keyCount - 1)
                return Math.Max(0, half - column);
            if (column * 2 > keyCount - 1)
                return Math.Max(0, column - (keyCount - 1 - half));
            return 0;
        }

        private static void AssignNormalLanes(LaneTopology[] lanes, ReadOnlySpan<int> normalColumns)
        {
            int count = normalColumns.Length;
            if (count == 0)
                return;

            switch (count)
            {
                case 4:
                    SetNormal(lanes, normalColumns[0], 0, HandSide.Left, FingerRole.Middle, MiddleWeight, 1);
                    SetNormal(lanes, normalColumns[1], 1, HandSide.Left, FingerRole.Index, IndexWeight, 0);
                    SetNormal(lanes, normalColumns[2], 2, HandSide.Right, FingerRole.Index, IndexWeight, 0);
                    SetNormal(lanes, normalColumns[3], 3, HandSide.Right, FingerRole.Middle, MiddleWeight, 1);
                    return;

                case 6:
                    SetNormal(lanes, normalColumns[0], 0, HandSide.Left, FingerRole.Ring, RingWeight, 2);
                    SetNormal(lanes, normalColumns[1], 1, HandSide.Left, FingerRole.Middle, MiddleWeight, 1);
                    SetNormal(lanes, normalColumns[2], 2, HandSide.Left, FingerRole.Index, IndexWeight, 0);
                    SetNormal(lanes, normalColumns[3], 3, HandSide.Right, FingerRole.Index, IndexWeight, 0);
                    SetNormal(lanes, normalColumns[4], 4, HandSide.Right, FingerRole.Middle, MiddleWeight, 1);
                    SetNormal(lanes, normalColumns[5], 5, HandSide.Right, FingerRole.Ring, RingWeight, 2);
                    return;

                case 7:
                    SetNormal(lanes, normalColumns[0], 0, HandSide.Left, FingerRole.Ring, RingWeight, 2);
                    SetNormal(lanes, normalColumns[1], 1, HandSide.Left, FingerRole.Middle, MiddleWeight, 1);
                    SetNormal(lanes, normalColumns[2], 2, HandSide.Left, FingerRole.Index, IndexWeight, 0);
                    SetNormal(lanes, normalColumns[3], 3, HandSide.Center, FingerRole.Thumb, ThumbWeight, 0);
                    SetNormal(lanes, normalColumns[4], 4, HandSide.Right, FingerRole.Index, IndexWeight, 0);
                    SetNormal(lanes, normalColumns[5], 5, HandSide.Right, FingerRole.Middle, MiddleWeight, 1);
                    SetNormal(lanes, normalColumns[6], 6, HandSide.Right, FingerRole.Ring, RingWeight, 2);
                    return;

                default:
                    AssignGeneralNormalLanes(lanes, normalColumns);
                    return;
            }
        }

        private static void AssignGeneralNormalLanes(LaneTopology[] lanes, ReadOnlySpan<int> normalColumns)
        {
            int count = normalColumns.Length;
            if (count == 1)
            {
                SetNormal(lanes, normalColumns[0], 0, HandSide.Center, FingerRole.Index, IndexWeight, 0);
                return;
            }

            bool hasCenter = (count & 1) == 1;
            int half = count / 2;

            for (int k = 0; k < half; k++)
            {
                int outward = (half - 1) - k;
                double weight = Math.Min(MaxFallbackWeight, IndexWeight + FallbackOutwardStep * outward);
                SetNormal(lanes, normalColumns[k], k, HandSide.Left, FingerForOutward(outward), weight, outward);
            }

            if (hasCenter)
            {
                double centerWeight = count is >= 5 and <= 9 ? ThumbWeight : MiddleWeight;
                SetNormal(lanes, normalColumns[half], half, HandSide.Center, FingerRole.Thumb, centerWeight, 0);
            }

            int rightStart = hasCenter ? half + 1 : half;
            for (int k = rightStart; k < count; k++)
            {
                int outward = k - rightStart;
                double weight = Math.Min(MaxFallbackWeight, IndexWeight + FallbackOutwardStep * outward);
                SetNormal(lanes, normalColumns[k], k, HandSide.Right, FingerForOutward(outward), weight, outward);
            }
        }

        private static FingerRole FingerForOutward(int outward) => outward switch
        {
            0 => FingerRole.Index,
            1 => FingerRole.Middle,
            2 => FingerRole.Ring,
            _ => FingerRole.Pinky
        };

        private static void SetNormal(
            LaneTopology[] lanes,
            int column,
            int normalIndex,
            HandSide hand,
            FingerRole finger,
            double weight,
            int outward)
        {
            lanes[column] = new LaneTopology(column, hand, finger, weight, false, normalIndex, outward);
        }

        private static double ComputeKeyCountScale(int keyCount)
        {
            if (keyCount <= 4)
                return 0.85 + 0.0375 * keyCount;

            int extraPrimary = Math.Min(keyCount - 4, 8);
            int extraWide = Math.Max(0, keyCount - 12);
            return 1.00 + 0.035 * extraPrimary + 0.015 * extraWide;
        }
    }
}
