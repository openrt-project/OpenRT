using System;
using System.Collections.Generic;

namespace OpenRT.Rating.Skills
{
    /// <summary>
    /// A skill's strain over the time of the chart: it jumps up at each row and falls exponentially until the next one.
    /// The falls are kept by the strain they start and end at, which is all that <see cref="WeighHardestFirst"/> needs, so
    /// memory and time follow the number of rows and not the span of the chart.
    /// </summary>
    internal sealed class StrainCurve
    {
        // Seconds of harder play after which a moment counts only the decay factor as much.
        private const double SecondsPerDecay = 0.4;

        private readonly double fallRate;
        private readonly List<double> tops = new();
        private readonly List<double> bottoms = new();

        /// <param name="decayFactor">What is left of a strain after one second, between 0 and 1.</param>
        public StrainCurve(double decayFactor)
        {
            fallRate = -Math.Log(decayFactor);
        }

        /// <summary>Adds the fall from the strain just after a row to the strain just before the next.</summary>
        public void AddFall(double top, double bottom)
        {
            if (top == 0) return;
            tops.Add(top);
            bottoms.Add(bottom);
        }

        /// <summary>
        /// Top-heavy average over time: the hardest moment of the chart counts fully and a moment with t seconds of harder
        /// play elsewhere counts <paramref name="decay"/>^(t / 0.4), so the hardest stretch defines the result. It reads the
        /// strain at every moment, not at the ends of sections of fixed length: where notes fall relative to such a grid
        /// changes with the playback speed, which would make a chart rate lower when it is sped up.
        /// </summary>
        /// <remarks>
        /// With m(y) the seconds spent above strain y and k = -ln(decay) / 0.4, the average is the integral of
        /// 1 - e^(-k m(y)) over y. Between two neighbouring tops or bottoms the number n of falls that cross y is fixed and m
        /// grows by n / fallRate per unit of ln y, which gives each part in closed form. The sum is divided by
        /// 1 - <paramref name="decay"/>, as the sum 1 + decay + decay^2 + ... over equal peaks would be.
        /// </remarks>
        public double WeighHardestFirst(double decay)
        {
            // Which top belongs to which bottom does not matter, so both lists are sorted where they are.
            tops.Sort();
            bottoms.Sort();

            double weightRate = -Math.Log(decay) / SecondsPerDecay;
            int high = tops.Count - 1;
            int low = bottoms.Count - 1;
            int crossing = 0;
            double level = high >= 0 ? tops[high] : 0;
            double secondsAbove = 0;
            double total = 0;
            while (high >= 0 || low >= 0)
            {
                bool isTop = low < 0 || (high >= 0 && tops[high] >= bottoms[low]);
                double next = isTop ? tops[high--] : bottoms[low--];

                // Written so that a strain that is not a number ends up in the total instead of being passed over.
                if (!(next >= level))
                {
                    double secondsAboveNext = secondsAbove + (crossing == 0 ? 0 : crossing * Math.Log(level / next) / fallRate);
                    double steepness = weightRate * crossing / fallRate;
                    double skipped = (level * Math.Exp(-weightRate * secondsAbove) - next * Math.Exp(-weightRate * secondsAboveNext)) / (steepness + 1);
                    total += level - next - skipped;
                    secondsAbove = secondsAboveNext;
                    level = next;
                }
                crossing += isTop ? 1 : -1;
            }

            // Falls that all end above nothing leave a band under the lowest of them that no fall crosses.
            if (level > 0) total += level * (1 - Math.Exp(-weightRate * secondsAbove));
            return total / (1 - decay);
        }
    }
}
