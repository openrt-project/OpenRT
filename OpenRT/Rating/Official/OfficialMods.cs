using System;
using System.Collections.Generic;
using OpenRT.Gameplay.Mods;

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
        /// Resolves the active mods by id, falling back to the short name for a mod without an id, which is
        /// the order the game uses.
        /// </summary>
        public static OfficialMods FromMods(IEnumerable<Mod>? mods)
        {
            var resolved = OfficialMods.None;
            if (mods == null) return resolved;
            foreach (var mod in mods)
            {
                if (mod == null) continue;
                resolved |= Resolve(string.IsNullOrEmpty(mod.Id) ? mod.ShortName : mod.Id);
            }
            return resolved;
        }
    }
}
