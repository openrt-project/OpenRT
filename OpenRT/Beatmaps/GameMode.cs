using System;
using System.Collections.Generic;
using System.Numerics;
using OpenRT.Formats;

namespace OpenRT.Beatmaps
{
    /// <summary>Gameplay mode of a chart.</summary>
    public enum GameMode : byte
    {
        Typing = 0,
        Vsrg = 1
    }

    /// <summary>Functional role of a column in a VSRG chart.</summary>
    public enum LaneRole : byte
    {
        Normal = 0,
        Scratch = 1
    }

    /// <summary>
    /// Identifies a chart's keymode: either Typing (41 positional keyboard keys) or VSRG (1 to 18 lanes with an
    /// optional scratch bitmask).
    /// </summary>
    public readonly record struct KeymodeKey(GameMode Mode, int KeyCount, ulong ScratchMask = 0)
    {
        public const int MinVsrgKeyCount = 1;
        public const int MaxVsrgKeyCount = 18;

        /// <summary>Canonical keymode for Typing charts (41 positional keys, no scratch lanes).</summary>
        public static KeymodeKey Typing => new(GameMode.Typing, FormatKeys.KeyCount, 0UL);

        /// <summary>Creates a VSRG keymode with the given lane count and optional scratch bitmask.</summary>
        public static KeymodeKey Vsrg(int keyCount, ulong scratchMask = 0) => new(GameMode.Vsrg, keyCount, scratchMask);

        /// <summary>Number of lanes marked as scratch in <see cref="ScratchMask"/>.</summary>
        public int ScratchCount => BitOperations.PopCount(ScratchMask);

        /// <summary>Whether any lane is marked as a scratch lane.</summary>
        public bool HasScratch => Mode == GameMode.Vsrg && ScratchMask != 0UL;

        /// <summary>
        /// Whether this keymode satisfies mode bounds: Typing requires 41 keys and mask 0; VSRG requires 1..18 keys
        /// with no bits set in <see cref="ScratchMask"/> at or above <see cref="KeyCount"/>.
        /// </summary>
        public bool IsValid => Mode switch
        {
            GameMode.Typing => KeyCount == FormatKeys.KeyCount && ScratchMask == 0UL,
            GameMode.Vsrg => KeyCount is >= MinVsrgKeyCount and <= MaxVsrgKeyCount
                && (ScratchMask & ~ValidMaskFor(KeyCount)) == 0UL,
            _ => false
        };

        /// <summary>Returns the role of the zero-based <paramref name="column"/>.</summary>
        public LaneRole RoleOf(int column)
        {
            if ((uint)column >= (uint)KeyCount)
                throw new ArgumentOutOfRangeException(nameof(column), column, $"ERR_KEYMODE_COLUMN_OUT_OF_RANGE: column must be 0 to {KeyCount - 1}, got {column}.");

            if (Mode != GameMode.Vsrg || column >= 64)
                return LaneRole.Normal;

            return ((ScratchMask >> column) & 1UL) != 0UL ? LaneRole.Scratch : LaneRole.Normal;
        }

        /// <summary>Human-readable label such as <c>"Typing"</c>, <c>"4K"</c>, <c>"7K"</c>, or <c>"7K+1"</c>.</summary>
        public string Label
        {
            get
            {
                if (Mode == GameMode.Typing)
                    return "Typing";

                if (Mode == GameMode.Vsrg)
                {
                    if (HasScratch)
                    {
                        int scratch = ScratchCount;
                        return $"{KeyCount - scratch}K+{scratch}";
                    }
                    return $"{KeyCount}K";
                }

                return $"Mode{(byte)Mode}-{KeyCount}K";
            }
        }

        /// <summary>Builds a scratch bitmask from per-lane roles (length 0 to <see cref="MaxVsrgKeyCount"/>).</summary>
        public static ulong MaskFromRoles(IReadOnlyList<LaneRole> roles)
        {
            ArgumentNullException.ThrowIfNull(roles);
            if (roles.Count > MaxVsrgKeyCount)
                throw new ArgumentOutOfRangeException(nameof(roles), roles.Count, $"ERR_KEYMODE_INVALID: lane role count {roles.Count} exceeds maximum {MaxVsrgKeyCount}.");

            ulong mask = 0UL;
            for (int i = 0; i < roles.Count; i++)
            {
                LaneRole role = roles[i];
                if (role == LaneRole.Scratch)
                    mask |= 1UL << i;
                else if (role != LaneRole.Normal)
                    throw new ArgumentOutOfRangeException(nameof(roles), role, $"ERR_KEYMODE_INVALID: unknown lane role {(byte)role} at column {i}.");
            }
            return mask;
        }

        /// <summary>Expands a scratch bitmask into an array of <paramref name="keyCount"/> lane roles.</summary>
        public static LaneRole[] RolesFromMask(int keyCount, ulong scratchMask)
        {
            if (keyCount < MinVsrgKeyCount || keyCount > MaxVsrgKeyCount)
                throw new ArgumentOutOfRangeException(nameof(keyCount), keyCount, $"ERR_KEYMODE_INVALID: VSRG keyCount must be {MinVsrgKeyCount} to {MaxVsrgKeyCount}, got {keyCount}.");
            if ((scratchMask & ~ValidMaskFor(keyCount)) != 0UL)
                throw new ArgumentOutOfRangeException(nameof(scratchMask), scratchMask, $"ERR_KEYMODE_INVALID: scratchMask 0x{scratchMask:X} has bits outside 0..{keyCount - 1}.");

            var roles = new LaneRole[keyCount];
            for (int i = 0; i < keyCount; i++)
                roles[i] = ((scratchMask >> i) & 1UL) != 0UL ? LaneRole.Scratch : LaneRole.Normal;
            return roles;
        }

        private static ulong ValidMaskFor(int keyCount) => (1UL << keyCount) - 1UL;
    }

    /// <summary>A scroll-velocity multiplier change at a chart tick.</summary>
    public readonly record struct ScrollVelocityPoint(long TimeTicks, double Multiplier)
    {
        /// <summary>Timestamp in milliseconds.</summary>
        public double TimeMs => TimeTicks / 10_000.0;
    }

    /// <summary>
    /// From <paramref name="TimeTicks"/> on, the chart stands at beat <paramref name="Beat"/> and a beat lasts
    /// <paramref name="BeatLengthMs"/>. A list of these, sorted by time, is the beat count of a chart whose source counts
    /// beats through stops and tempo changes.
    /// </summary>
    public readonly record struct BeatAnchor(long TimeTicks, double Beat, double BeatLengthMs);
}
