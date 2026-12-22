using System;
using System.Collections.Generic;
using OpenRT.Beatmaps;

namespace OpenRT.Gameplay.Mods
{
    public enum ModCategory
    {
        DifficultyReduction,
        DifficultyIncrease,
        Special
    }

    public class Mod
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string ShortName { get; set; } = "";
        public string Description { get; set; } = "";
        public ModCategory Category { get; set; }
        public double PlaybackRate { get; set; } = 1.0;
        public bool PreservesPitch { get; set; } = true;
        public List<string> IncompatibleWith { get; set; } = new();

        /// <summary>Gameplay mode this mod applies to, or null when it applies to all modes.</summary>
        public GameMode? ApplicableMode { get; set; }

        /// <summary>Whether this mod is applicable in <paramref name="mode"/>.</summary>
        public bool IsApplicableTo(GameMode mode) => ApplicableMode == null || ApplicableMode == mode;
    }
}
