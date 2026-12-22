using System;
using OpenRT.Formats;

namespace OpenRT.Storyboards
{
    /// <summary>
    /// Evaluates storyboard easing curves (<c>docs/formats/ortb.md</c>, section "Eases").
    /// Unlike approach-ring <c>linear</c>, every curve clamps progress to <c>[0, 1]</c> first.
    /// </summary>
    public static class StoryboardEasing
    {
        private const double BounceN = 7.5625;
        private const double BounceD = 2.75;

        /// <summary>
        /// Computes clamped progress <c>(songTimeTicks - startTicks) / durationTicks</c> in <c>[0, 1]</c>.
        /// Zero-duration changes evaluate to <c>1.0</c> at and after <paramref name="startTicks"/>.
        /// </summary>
        public static double ComputeProgress(long songTimeTicks, long startTicks, long durationTicks)
        {
            if (durationTicks <= 0)
                return songTimeTicks >= startTicks ? 1.0 : 0.0;
            if (songTimeTicks <= startTicks)
                return 0.0;

            // Unsigned subtraction yields the exact positive tick delta without signed Int64 overflow.
            ulong elapsed = (ulong)songTimeTicks - (ulong)startTicks;
            if (elapsed >= (ulong)durationTicks)
                return 1.0;

            return (double)elapsed / durationTicks;
        }

        /// <summary>Evaluates an ease by raw byte identifier; unknown IDs <c>16..255</c> fall back to linear.</summary>
        public static double Evaluate(byte easeId, double progress) => Evaluate((OrtbEase)easeId, progress);

        /// <summary>
        /// Evaluates ease curve <paramref name="ease"/> at <paramref name="progress"/> (clamped to <c>[0, 1]</c>).
        /// Unknown enum values fall back to <see cref="OrtbEase.Linear"/>.
        /// </summary>
        public static double Evaluate(OrtbEase ease, double progress)
        {
            if (double.IsNaN(progress) || progress <= 0.0)
                return 0.0;
            if (progress >= 1.0)
                return 1.0;

            switch (ease)
            {
                case OrtbEase.Linear:
                    return progress;
                case OrtbEase.CubicIn:
                    return progress * progress * progress;
                case OrtbEase.CubicOut:
                {
                    double u = 1.0 - progress;
                    return 1.0 - u * u * u;
                }
                case OrtbEase.CubicInOut:
                {
                    if (progress < 0.5)
                        return 4.0 * progress * progress * progress;
                    double u = -2.0 * progress + 2.0;
                    return 1.0 - (u * u * u) * 0.5;
                }
                case OrtbEase.ExpoIn:
                    return Math.Pow(2.0, 10.0 * progress - 10.0);
                case OrtbEase.ExpoOut:
                    return 1.0 - Math.Pow(2.0, -10.0 * progress);
                case OrtbEase.ExpoInOut:
                    return progress < 0.5
                        ? Math.Pow(2.0, 20.0 * progress - 10.0) * 0.5
                        : (2.0 - Math.Pow(2.0, -20.0 * progress + 10.0)) * 0.5;
                case OrtbEase.BounceOut:
                    return BounceOut(progress);
                case OrtbEase.BackOut:
                {
                    // Overshoots 1.0 using s = 3 to match OpenRT's approach-ring backOut curve.
                    double u = progress - 1.0;
                    return 1.0 + 4.0 * u * u * u + 3.0 * u * u;
                }
                case OrtbEase.Jump:
                    return 0.0;
                case OrtbEase.SineIn:
                    return 1.0 - Math.Cos(Math.PI * progress * 0.5);
                case OrtbEase.SineOut:
                    return Math.Sin(Math.PI * progress * 0.5);
                case OrtbEase.SineInOut:
                    return -(Math.Cos(Math.PI * progress) - 1.0) * 0.5;
                case OrtbEase.QuadIn:
                    return progress * progress;
                case OrtbEase.QuadOut:
                {
                    double u = 1.0 - progress;
                    return 1.0 - u * u;
                }
                case OrtbEase.QuadInOut:
                {
                    if (progress < 0.5)
                        return 2.0 * progress * progress;
                    double u = -2.0 * progress + 2.0;
                    return 1.0 - (u * u) * 0.5;
                }
                default:
                    return progress;
            }
        }

        private static double BounceOut(double p)
        {
            if (p < 1.0 / BounceD)
                return BounceN * p * p;
            if (p < 2.0 / BounceD)
            {
                double q = p - 1.5 / BounceD;
                return BounceN * q * q + 0.75;
            }
            if (p < 2.5 / BounceD)
            {
                double q = p - 2.25 / BounceD;
                return BounceN * q * q + 0.9375;
            }
            double qLast = p - 2.625 / BounceD;
            return BounceN * qLast * qLast + 0.984375;
        }
    }
}
