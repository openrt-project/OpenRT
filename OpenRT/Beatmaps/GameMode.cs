using System;
using System.Collections.Generic;
using System.Globalization;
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
    /// A keymode, also called a lane layout: Typing (41 positional keyboard keys), or VSRG with 1 to 18 lanes, some of
    /// them scratches, in one block or in two halves of the same size.
    /// </summary>
    /// <remarks>
    /// Two VSRG layouts with the same number of lanes are interchangeable: lane <c>i</c> of one is lane <c>i</c> of the
    /// other, so a chart made for one plays in the other with the same notes, judgments, score and combo. They differ in
    /// keys, look and settings. A chart's own layout is the one <see cref="Own"/> reads from its file, and each own
    /// layout has a <see cref="Home"/>, the keymode its charts are named by where no way of playing them is chosen.
    /// </remarks>
    public readonly record struct KeymodeKey : IComparable<KeymodeKey>
    {
        public const int MinVsrgKeyCount = 1;
        public const int MaxVsrgKeyCount = 18;

        private const string DoubleWord = "DOUBLE";

        /// <param name="halves">
        /// Whether the lanes form two halves. It holds only for an even number of lanes without a scratch or with one
        /// in each half at mirrored places; a scratch as first and last lane forms two halves by itself.
        /// </param>
        public KeymodeKey(GameMode mode, int keyCount, ulong scratchMask = 0, bool halves = false)
        {
            Mode = mode;
            KeyCount = keyCount;
            ScratchMask = scratchMask;
            IsDouble = mode == GameMode.Vsrg
                && keyCount is >= 2 and <= MaxVsrgKeyCount && keyCount % 2 == 0
                && (scratchMask == EdgeScratches(keyCount)
                    || (MirrorsItsHalves(keyCount, scratchMask) && (halves || scratchMask != 0UL)));
        }

        public GameMode Mode { get; }

        /// <summary>Number of lanes, scratches included.</summary>
        public int KeyCount { get; }

        /// <summary>Bit <c>i</c> is set when lane <c>i</c> is a scratch.</summary>
        public ulong ScratchMask { get; }

        /// <summary>Whether the lanes form two halves of the same size, one for each hand.</summary>
        public bool IsDouble { get; }

        /// <summary>Canonical keymode for Typing charts (41 positional keys, no scratch lanes).</summary>
        public static KeymodeKey Typing => new(GameMode.Typing, FormatKeys.KeyCount, 0UL);

        /// <summary>Creates a VSRG keymode with the given lane count and optional scratch bitmask.</summary>
        public static KeymodeKey Vsrg(int keyCount, ulong scratchMask = 0) => new(GameMode.Vsrg, keyCount, scratchMask);

        /// <summary>A VSRG keymode of two halves with <paramref name="keyCount"/> lanes together.</summary>
        public static KeymodeKey Double(int keyCount, ulong scratchMask = 0) => new(GameMode.Vsrg, keyCount, scratchMask, halves: true);

        /// <summary>The mask of a scratch as the first and as the last of <paramref name="keyCount"/> lanes.</summary>
        public static ulong EdgeScratches(int keyCount) =>
            keyCount is >= 2 and <= MaxVsrgKeyCount ? 1UL | (1UL << (keyCount - 1)) : 0UL;

        /// <summary>
        /// A chart's own layout, from what its file says: the lanes, those it names as scratches, and whether it names two
        /// halves. A file that names neither scratch nor halves leaves 8 and 16 lanes open, and they are taken as 7K+1
        /// and 14K+2. This is the only place that assumes anything, so a better reading changes no stored chart.
        /// </summary>
        public static KeymodeKey Own(GameMode mode, int keyCount, ulong scratchMask, bool twoHalves)
        {
            var said = new KeymodeKey(mode, keyCount, scratchMask, twoHalves);
            if (mode != GameMode.Vsrg || scratchMask != 0UL || twoHalves) return said;
            return keyCount switch
            {
                8 => Vsrg(8, 1UL),
                16 => Vsrg(16, EdgeScratches(16)),
                _ => said
            };
        }

        /// <summary>
        /// The keymode a saved play was played in, from the lanes, scratches and halves it stores. Where it stores no
        /// halves (<paramref name="halves"/> 0), its lanes and scratches are read as a chart file's are.
        /// </summary>
        public static KeymodeKey OfPlay(GameMode mode, int keyCount, ulong scratchMask, int halves) =>
            halves == 0 ? Own(mode, keyCount, scratchMask, false) : new KeymodeKey(mode, keyCount, scratchMask, halves == 2);

        /// <summary>
        /// The halves a play of this keymode has to store, 1 or 2, for <see cref="OfPlay"/> to give it back; 0 where the
        /// lanes and scratches say it.
        /// </summary>
        public int StoredHalves => this == OfPlay(Mode, KeyCount, ScratchMask, 0) ? 0 : IsDouble ? 2 : 1;

        /// <summary>The named VSRG layouts with <paramref name="keyCount"/> lanes, in the order they are listed.</summary>
        public static IReadOnlyList<KeymodeKey> LayoutsWith(int keyCount) => keyCount switch
        {
            6 => new[] { Vsrg(6, 1UL), Vsrg(6) },
            8 => new[] { Vsrg(8, 1UL), Vsrg(8), Double(8) },
            10 => new[] { Vsrg(10), Double(10) },
            12 => new[] { Vsrg(12, EdgeScratches(12)), Vsrg(12) },
            16 => new[] { Vsrg(16, EdgeScratches(16)), Vsrg(16) },
            18 => new[] { Vsrg(18), Double(18) },
            >= MinVsrgKeyCount and <= MaxVsrgKeyCount => new[] { Vsrg(keyCount) },
            _ => Array.Empty<KeymodeKey>()
        };

        /// <summary>Whether a chart of one of the two layouts can be played in the other, lane for lane.</summary>
        public bool IsInterchangeableWith(KeymodeKey other) => Mode == other.Mode && KeyCount == other.KeyCount;

        /// <summary>
        /// The keymode the Music screen and the profile name charts of this own layout by: 6K for 5K+1, 12K for 10K+2, 18K
        /// for 9K Double, and for every other layout itself.
        /// </summary>
        public KeymodeKey Home => (Mode, KeyCount, ScratchCount, IsDouble) switch
        {
            (GameMode.Vsrg, 6, 1, _) => Vsrg(6),
            (GameMode.Vsrg, 12, 2, true) => Vsrg(12),
            (GameMode.Vsrg, 18, 0, true) => Vsrg(18),
            _ => this
        };

        /// <summary>
        /// Reads a lane layout's <see cref="Label"/>, such as <c>7K</c>, <c>7K+1</c>, <c>4K Double</c> or <c>10K+2</c>, in
        /// any case. One scratch is the first lane, and two are the first and the last.
        /// </summary>
        public static bool TryParse(string? label, out KeymodeKey keymode)
        {
            keymode = default;
            if (string.IsNullOrWhiteSpace(label)) return false;

            string text = label.Trim().ToUpperInvariant();
            bool halves = text.EndsWith(" " + DoubleWord, StringComparison.Ordinal);
            if (halves) text = text[..^DoubleWord.Length].TrimEnd();

            int plus = text.IndexOf('+');
            string lanesText = plus < 0 ? text : text[..plus];
            if (lanesText.EndsWith('K')) lanesText = lanesText[..^1];
            if (!int.TryParse(lanesText, NumberStyles.None, CultureInfo.InvariantCulture, out int lanes)
                || lanes < 1 || lanes > MaxVsrgKeyCount)
                return false;

            if (plus < 0)
            {
                int total = halves ? lanes * 2 : lanes;
                if (total > MaxVsrgKeyCount) return false;
                keymode = halves ? Double(total) : Vsrg(total);
                return true;
            }

            if (halves
                || !int.TryParse(text[(plus + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int scratches)
                || scratches < 1 || scratches > MaxVsrgKeyCount - lanes)
                return false;

            int keyCount = lanes + scratches;
            keymode = Vsrg(keyCount, scratches == 2 ? EdgeScratches(keyCount) : (1UL << scratches) - 1UL);
            return true;
        }

        /// <summary>The name with the lanes and the scratch mask, for logs and error messages.</summary>
        public override string ToString() => $"{Label} (lanes {KeyCount}, scratches 0x{ScratchMask:X})";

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

        /// <summary>
        /// The layout's name, such as <c>Typing</c>, <c>7K</c>, <c>7K+1</c>, <c>4K Double</c> or <c>10K+2</c>: the keys
        /// besides the scratches, then the scratches; two halves without a scratch name the keys of one half.
        /// </summary>
        public string Label
        {
            get
            {
                if (Mode == GameMode.Typing)
                    return "Typing";

                if (Mode != GameMode.Vsrg)
                    return $"Mode{(byte)Mode}-{KeyCount}K";

                if (HasScratch)
                    return $"{KeyCount - ScratchCount}K+{ScratchCount}";

                return IsDouble ? $"{KeyCount / 2}K Double" : $"{KeyCount}K";
            }
        }

        /// <summary>
        /// The order layouts are listed in: Typing first, then by the keys besides the scratches, then by the scratches,
        /// with one block before two halves.
        /// </summary>
        public int CompareTo(KeymodeKey other)
        {
            int order = ((byte)Mode).CompareTo((byte)other.Mode);
            if (order == 0) order = (KeyCount - ScratchCount).CompareTo(other.KeyCount - other.ScratchCount);
            if (order == 0) order = ScratchCount.CompareTo(other.ScratchCount);
            if (order == 0) order = IsDouble.CompareTo(other.IsDouble);
            return order != 0 ? order : ScratchMask.CompareTo(other.ScratchMask);
        }

        // Whether the lanes of one half, read from the outside, are scratches where those of the other half are.
        private static bool MirrorsItsHalves(int keyCount, ulong scratchMask)
        {
            int half = keyCount / 2;
            int scratches = 0;
            for (int lane = 0; lane < half; lane++)
            {
                bool left = ((scratchMask >> lane) & 1UL) != 0UL;
                bool right = ((scratchMask >> (keyCount - 1 - lane)) & 1UL) != 0UL;
                if (left != right) return false;
                if (left) scratches++;
            }
            return scratches <= 1;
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
