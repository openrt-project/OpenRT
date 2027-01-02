using System;
using System.Globalization;

namespace OpenRT.Gameplay.Mods
{
    /// <summary>
    /// The OD override mod, a mod of the typing mode: while it is on in official rating mode, every chart is judged and rated
    /// at one overall difficulty the player chose, in place of its own. This holds the rules of that value;
    /// <see cref="ModManager"/> holds the value.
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
        public static double Normalize(double raw)
        {
            if (double.IsNaN(raw)) return DefaultValue;
            double clamped = Math.Clamp(raw, Min, Max);
            // Cut the step count to nine decimals before judging its half so float noise in raw / 0.1 never snaps a midpoint down.
            double count = Math.Round((clamped - Min) / Step, 9);
            double below = Math.Floor(count);
            double rest = count - below;
            double steps = rest > 0.5 || (rest == 0.5 && clamped > 0) ? below + 1 : below;
            return Math.Round(Math.Clamp(Min + steps * Step, Min, Max), 4);
        }

        /// <summary>The value with one decimal, as the field and the chip show it ("8.5").</summary>
        public static string Format(double od) => od.ToString("0.0", CultureInfo.InvariantCulture);
    }
}
