using System;
using System.Globalization;
using System.Threading;
using OpenRT.Beatmaps;

namespace OpenRT.Rating
{
    /// <summary>Which rating a screen shows for a difficulty.</summary>
    public enum RatingKind
    {
        /// <summary>Rhythm Rating (RR), the app's own difficulty.</summary>
        Rhythm,

        /// <summary>The official star rating.</summary>
        Official,

        /// <summary>VSRG difficulty rating produced by a keymode rating calculator.</summary>
        Vsrg
    }

    /// <summary>How far a difficulty's rating is.</summary>
    public enum ShownState
    {
        /// <summary>Not worked out yet; the background pass has not reached the difficulty.</summary>
        Pending,

        /// <summary>Worked out, and there is no rating: beyond human play at this speed, or the chart could not be rated.</summary>
        Unrated,

        /// <summary>A rating exists.</summary>
        Rated
    }

    /// <summary>
    /// The one rating a difficulty shows at the selected speed, and its number as shown: the same value feeds the list rows,
    /// the difficulty buttons, the details, the search and the sort. The words around the number are the screen's.
    /// </summary>
    public readonly struct ShownRating : IEquatable<ShownRating>
    {
        /// <summary>What a rating that is not worked out yet shows in place of its number.</summary>
        public const string PendingText = "…";

        // The number is written once with the rating, because a list row asks for it on every frame it is drawn.
        private readonly string? tileValue;

        public RatingKind Kind { get; }
        public ShownState State { get; }

        /// <summary>The rating; 0 unless <see cref="State"/> is <see cref="ShownState.Rated"/>.</summary>
        public double Value { get; }

        private ShownRating(RatingKind kind, ShownState state, double value, string tileValue)
        {
            Kind = kind;
            State = state;
            Value = value;
            this.tileValue = tileValue;
        }

        public static ShownRating Pending(RatingKind kind) => new(kind, ShownState.Pending, 0, PendingText);

        public static ShownRating Unrated(RatingKind kind) => new(kind, ShownState.Unrated, 0, "");

        public static ShownRating Rated(RatingKind kind, double value) =>
            double.IsFinite(value) ? Rated(kind, value, NumberTextOf(value)) : Unrated(kind);

        /// <summary>
        /// A rated rating with its number already written (see <see cref="NumberTextOf"/>), for a caller that keeps it beside
        /// the value and so writes it once.
        /// </summary>
        public static ShownRating Rated(RatingKind kind, double value, string numberText) =>
            double.IsFinite(value) ? new(kind, ShownState.Rated, value, numberText) : Unrated(kind);

        // Shared table of formatted hundredths strings for 0.00..99.99 so warm speed switches across large
        // libraries reuse existing string instances and perform zero heap allocations on the frame thread.
        private const int CachedHundredthsLimit = 10000;
        private static readonly string?[] HundredthsTextCache = new string?[CachedHundredthsLimit];

        /// <summary>The number of a rating as shown, with two decimals.</summary>
        public static string NumberTextOf(double value)
        {
            double floored = Math.Floor(value * 100 + 1e-9);
            if (floored >= 0.0 && floored < CachedHundredthsLimit)
            {
                int idx = (int)floored;
                return HundredthsTextCache[idx] ??= (idx / 100.0).ToString("0.00", CultureInfo.InvariantCulture);
            }
            return (floored / 100.0).ToString("0.00", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// The number as shown and as the search compares it: cut to two decimals, not rounded, so a chart never shows a
        /// rating higher than its value. The small addition keeps a value such as 2.3, stored as 2.29999..., from showing 2.29.
        /// </summary>
        public static double Hundredths(double value) => Math.Floor(value * 100 + 1e-9) / 100;

        /// <summary>The value of a rated rating as the search compares it, or null while it is pending or unrated.</summary>
        public double? SearchValue => State == ShownState.Rated ? Hundredths(Value) : null;

        /// <summary>Whether a chip draws a star before its text: the official rating, while it has a value or may get one.</summary>
        public bool ShowsStar => Kind == RatingKind.Official && State != ShownState.Unrated;

        /// <summary>
        /// The number as shown, <see cref="PendingText"/> while it is pending, or empty without a rating, which a screen says in
        /// words of its own.
        /// </summary>
        public string TileValue => tileValue ?? PendingText;

        public bool Equals(ShownRating other) => Kind == other.Kind && State == other.State && Value.Equals(other.Value);

        public override bool Equals(object? obj) => obj is ShownRating other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Kind, State, Value);

        public static bool operator ==(ShownRating left, ShownRating right) => left.Equals(right);

        public static bool operator !=(ShownRating left, ShownRating right) => !left.Equals(right);

        public override string ToString() => $"{Kind} {State} {TileValue}";
    }

    /// <summary>
    /// The rating song select shows, search and sort use: the Rhythm Rating or the official star rating from a
    /// <see cref="RatingCache"/>, at the selected speed. Reads are one dictionary lookup and safe on any thread; the speed
    /// and the kind are set on the update thread when the mods or the setting change.
    /// </summary>
    public sealed class ShownRatings
    {
        private const int DefaultRateIndex = 10; // 1.00x on the 0.50x..2.00x (0.05x step) grid

        private readonly RatingCache cache;
        private readonly OdOverrideRatings? overrides;
        private long rateBits = BitConverter.DoubleToInt64Bits(1.0);
        private int rateIndex = DefaultRateIndex;
        private long odBits = BitConverter.DoubleToInt64Bits(double.NaN);
        private int official;

        /// <param name="overrides">Where the official stars at an OD override are kept; null for a screen without the override.</param>
        public ShownRatings(RatingCache cache, OdOverrideRatings? overrides = null)
        {
            this.cache = cache;
            this.overrides = overrides;
        }

        /// <summary>
        /// The OD every chart is rated at in the official rating, or null for each chart's own. Setting it points the
        /// <see cref="OdOverrideRatings"/> at the same value, so the stars shown are never those of another OD; a chart not rated at
        /// it yet is pending. It has no effect on the Rhythm Rating.
        /// </summary>
        public double? OdOverride
        {
            get
            {
                double value = BitConverter.Int64BitsToDouble(Interlocked.Read(ref odBits));
                return double.IsNaN(value) ? null : value;
            }
            set
            {
                // The ratings change first: a read between the two lines finds the new cache empty (pending), never the old OD's stars.
                overrides?.SetOd(value);
                Interlocked.Exchange(ref odBits, BitConverter.DoubleToInt64Bits(value ?? double.NaN));
            }
        }

        /// <summary>The playback rate shown: one of <see cref="RatingCache.Rates"/>.</summary>
        public double Rate
        {
            get => BitConverter.Int64BitsToDouble(Interlocked.Read(ref rateBits));
            set
            {
                int idx = RatingBlobCodec.TryGetSpeedIndex(value, out int foundIdx) ? foundIdx : -1;
                Volatile.Write(ref rateIndex, idx);
                Interlocked.Exchange(ref rateBits, BitConverter.DoubleToInt64Bits(value));
                cache.SetActiveRate(value);
                overrides?.SetActiveRate(value);
            }
        }

        /// <summary>Whether the official star rating is shown instead of Rhythm Rating.</summary>
        public bool Official
        {
            get => Volatile.Read(ref official) != 0;
            set => Volatile.Write(ref official, value ? 1 : 0);
        }

        public RatingKind Kind => Official ? RatingKind.Official : RatingKind.Rhythm;

        /// <summary>Counts the ratings stored by the cache (and the OD override's); a changed value means shown ratings may have changed.</summary>
        public int Progress => overrides == null ? cache.Progress : HashCode.Combine(cache.Progress, overrides.Progress);

        /// <summary>The rating of <paramref name="difficulty"/> at the shown speed and of the shown kind.</summary>
        public ShownRating Of(BeatmapDifficulty difficulty)
        {
            int idx = Volatile.Read(ref rateIndex);
            if (difficulty.Mode == GameMode.Vsrg)
            {
                if (!cache.TryGet(difficulty, out var vsrgFound) || vsrgFound == null)
                    return ShownRating.Pending(RatingKind.Vsrg);
                if (vsrgFound.Failed)
                    return ShownRating.Unrated(RatingKind.Vsrg);
                RateRating? vsrgAt = idx >= 0 ? vsrgFound.RatingAtIndex(idx) : vsrgFound.RatingAt(Rate);
                if (vsrgAt == null)
                    return idx >= 0 ? ShownRating.Pending(RatingKind.Vsrg) : ShownRating.Unrated(RatingKind.Vsrg);
                if (vsrgAt is not { RrStatus: RatingStatus.Rated, Rr: double vsrgVal } || !double.IsFinite(vsrgVal))
                    return ShownRating.Unrated(RatingKind.Vsrg);
                vsrgAt.RrText ??= ShownRating.NumberTextOf(vsrgVal);
                return ShownRating.Rated(RatingKind.Vsrg, vsrgVal, vsrgAt.RrText);
            }

            var kind = Kind;
            // The stars at an OD override come from their own cache; the Rhythm Rating is never rated at one.
            bool overridden = kind == RatingKind.Official && overrides != null && OdOverride != null;
            ChartRatings? found;
            bool known = overridden ? overrides!.TryGet(difficulty, out found) : cache.TryGet(difficulty, out found);
            if (!known || found == null) return ShownRating.Pending(kind);
            if (found.Failed) return ShownRating.Unrated(kind);
            RateRating? at = idx >= 0 ? found.RatingAtIndex(idx) : found.RatingAt(Rate);
            if (at == null) return idx >= 0 ? ShownRating.Pending(kind) : ShownRating.Unrated(kind);
            if (kind == RatingKind.Official)
            {
                if (at.Sr is not double stars || !double.IsFinite(stars)) return ShownRating.Unrated(kind);
                at.SrText ??= ShownRating.NumberTextOf(stars);
                return ShownRating.Rated(kind, stars, at.SrText);
            }
            if (at is not { RrStatus: RatingStatus.Rated, Rr: double rr } || !double.IsFinite(rr)) return ShownRating.Unrated(kind);
            at.RrText ??= ShownRating.NumberTextOf(rr);
            return ShownRating.Rated(kind, rr, at.RrText);
        }
    }
}
