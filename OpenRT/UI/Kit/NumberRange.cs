using System;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// The values a number setting may hold: a range and a step counted from its minimum. The slider and the typed number
    /// field both take this rule, so a value means the same whichever way it was entered.
    /// </summary>
    /// <param name="Step">The distance between values, or zero or less for a continuous range.</param>
    public readonly record struct NumberRange(double Min, double Max, double Step)
    {
        /// <summary>
        /// The value for <paramref name="raw"/>: inside the range and on a step. A value half way between two steps moves away
        /// from zero, so typing 1235 into a field of step 10 gives 1240 and -12.5 into a field of step 1 gives -13. The result
        /// keeps four decimals, which drops the float noise that repeated steps would otherwise store in the settings file.
        /// </summary>
        public double Normalize(double raw)
        {
            double clamped = Math.Clamp(raw, Min, Max);
            if (Step <= 0) return Math.Round(clamped, 4);
            // The step count is cut to nine decimals before its half is judged: a decimal step carries float noise, and
            // 0.35 / 0.1 is 3.4999999999999996, which would otherwise snap down although 0.35 is half way between 0.3 and 0.4.
            double count = Math.Round((clamped - Min) / Step, 9);
            double below = Math.Floor(count);
            double rest = count - below;
            double steps = rest > 0.5 || rest == 0.5 && clamped > 0 ? below + 1 : below;
            return Math.Round(Math.Clamp(Min + steps * Step, Min, Max), 4);
        }
    }
}
