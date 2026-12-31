using System;
using System.Collections.Generic;

namespace OpenRT.Rating.Official
{
    /// <summary>
    /// The mods the official formulas react to. Both formulas see mods only through the speed change they
    /// cause, so the other mods (no fail, sudden death, hard rock, ...) have no member here.
    /// </summary>
    [Flags]
    public enum OfficialMods
    {
        None = 0,
        DoubleTime = 1,
        Nightcore = 2,
        HalfTime = 4,
        Daycore = 8,
    }

    /// <summary>Maps mod names to <see cref="OfficialMods"/> the way the game resolves them.</summary>
    public static class OfficialModResolver
    {
        /// <summary>
        /// Resolves one mod name. Case, spaces, hyphens and underscores are ignored, so "NC", "nightcore" and
        /// "double-time" all resolve. Returns <see cref="OfficialMods.None"/> for a name the formulas ignore.
        /// </summary>
        public static OfficialMods Resolve(string? name)
        {
            if (string.IsNullOrEmpty(name)) return OfficialMods.None;

            var normalised = new System.Text.StringBuilder(name.Length);
            foreach (char c in name)
            {
                if (c is '-' or '_' || char.IsWhiteSpace(c)) continue;
                normalised.Append(char.ToLowerInvariant(c));
            }

            return normalised.ToString() switch
            {
                "nc" or "nightcore" => OfficialMods.Nightcore,
                "dt" or "doubletime" => OfficialMods.DoubleTime,
                "ht" or "halftime" => OfficialMods.HalfTime,
                "dc" or "daycore" => OfficialMods.Daycore,
                _ => OfficialMods.None,
            };
        }

        /// <summary>Resolves a list of mod names; null entries and names the formulas ignore contribute nothing.</summary>
        public static OfficialMods FromNames(IEnumerable<string?>? names)
        {
            var mods = OfficialMods.None;
            if (names == null) return mods;
            foreach (var name in names) mods |= Resolve(name);
            return mods;
        }

        /// <summary>
        /// Maps a playback speed multiplier to the matching official speed mod (<see cref="OfficialMods.None"/> at
        /// 1.00x, <see cref="OfficialMods.DoubleTime"/> at 1.50x, <see cref="OfficialMods.HalfTime"/> at 0.75x), or
        /// null for any other custom speed.
        /// </summary>
        public static OfficialMods? TryFromRate(double rate, double tolerance = ChartRatings.RateTolerance)
        {
            if (!double.IsFinite(rate) || rate <= 0.0) return null;
            if (Math.Abs(rate - 1.0) <= tolerance) return OfficialMods.None;
            if (Math.Abs(rate - OfficialModTransforms.FastSpeed) <= tolerance) return OfficialMods.DoubleTime;
            if (Math.Abs(rate - OfficialModTransforms.SlowSpeed) <= tolerance) return OfficialMods.HalfTime;
            return null;
        }

        /// <summary>
        /// Maps an integer permille speed to the matching official speed mod (<c>1000</c> -> <see cref="OfficialMods.None"/>,
        /// <c>1500</c> -> <see cref="OfficialMods.DoubleTime"/>, <c>750</c> -> <see cref="OfficialMods.HalfTime"/>), or
        /// null for any other speed.
        /// </summary>
        public static OfficialMods? TryFromRatePermille(int ratePermille) => ratePermille switch
        {
            1000 => OfficialMods.None,
            1500 => OfficialMods.DoubleTime,
            750 => OfficialMods.HalfTime,
            _ => null,
        };
    }
}
