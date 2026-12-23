using System;
using System.Globalization;
using OpenRT.UI.Kit;

namespace OpenRT.Gameplay.Mods
{
    /// <summary>
    /// The OD override mod: while it is on in official rating mode, every chart is judged and rated at one overall difficulty
    /// the player chose, in place of its own; a lane chart is judged by it only under osu!mania rules. This holds the rules
    /// of that value; <see cref="ModManager"/> holds the value.
    /// </summary>
    public static class OdOverrideMod
    {
        public const string Id = "od-override";

        public const double Min = 0;

        /// <summary>The official formulas take at most OD 11 (see <c>OfficialModTransforms.MaxOverallDifficulty</c>).</summary>
        public const double Max = 11;

        public const double Step = 0.1;

        /// <summary>The value the field holds before the mod is first turned on and a chart's OD can seed it.</summary>
        public const double DefaultValue = 5;

        /// <summary><paramref name="raw"/> inside 0 to 11 and on a step of 0.1; the same rule the number field applies to typed text.</summary>
        public static double Normalize(double raw) => double.IsNaN(raw) ? DefaultValue : new NumberRange(Min, Max, Step).Normalize(raw);

        /// <summary>The value with one decimal, as the field and the chip show it ("8.5").</summary>
        public static string Format(double od) => od.ToString("0.0", CultureInfo.InvariantCulture);

        /// <summary>The chip of the active mod: "OD 8.5".</summary>
        public static string ChipText(double od) => "OD " + Format(od);
    }
}
