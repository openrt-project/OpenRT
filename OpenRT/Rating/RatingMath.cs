using System;
using System.Collections.Generic;

namespace OpenRT.Rating
{
    /// <summary>Numeric helpers of the rating calculator.</summary>
    internal static class RatingMath
    {
        public static double ApplyDecay(double initialStrain, double decayFactor, double timeDelta) =>
            initialStrain * Math.Pow(decayFactor, timeDelta);

        /// <summary>Population variance; 0 for fewer than two values.</summary>
        public static double Variance(IReadOnlyList<double> values)
        {
            if (values.Count < 2) return 0;
            double sum = 0;
            foreach (double v in values) sum += v;
            double mean = sum / values.Count;
            double deviation = 0;
            foreach (double v in values) deviation += Math.Pow(v - mean, 2);
            return deviation / values.Count;
        }

        /// <summary>
        /// Rounds half toward positive infinity. Column positions and rhythm grids are computed with this
        /// rounding, which differs from <see cref="Math.Round(double)"/> on exact halves.
        /// </summary>
        public static double RoundHalfUp(double value)
        {
            double floor = Math.Floor(value);
            return value - floor >= 0.5 ? floor + 1 : floor;
        }

        /// <summary>ln(1 + x), accurate for small x.</summary>
        public static double Log1P(double x)
        {
            double u = 1.0 + x;
            if (u == 1.0) return x;
            if (double.IsInfinity(u)) return Math.Log(u);
            return Math.Log(u) * x / (u - 1.0);
        }
    }
}
