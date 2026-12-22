using System;

namespace OpenRT.Gameplay
{
    /// <summary>The curves Rhythm Typer offers for how fast an approach indicator closes in.</summary>
    public enum ApproachEasing
    {
        Linear,
        CubicIn,
        CubicOut,
        CubicInOut,
        ExpoIn,
        ExpoOut,
        ExpoInOut,
        BounceOut,
        BackOut,
        /// <summary>The "Metronome" setting: progress advances in steps that land on the beat.</summary>
        Stepped,
    }

    /// <summary>
    /// The beat grid a <see cref="ApproachEasing.Stepped"/> approach snaps to: progress advances at multiples of
    /// <see cref="StepMs"/> milliseconds counted from <see cref="Anchor"/> (the time of the timing point in effect).
    /// </summary>
    public readonly record struct ApproachStep(double StepMs, TimeSpan Anchor);

    public static partial class ApproachGeometry
    {
        /// <summary>Reads a Rhythm Typer easing name ("linear", "cubicIn", ..., "stepped"); an unknown or missing name is linear.</summary>
        public static ApproachEasing ParseEasing(string? name) => name switch
        {
            "linear" => ApproachEasing.Linear,
            "cubicIn" => ApproachEasing.CubicIn,
            "cubicOut" => ApproachEasing.CubicOut,
            "cubicInOut" => ApproachEasing.CubicInOut,
            "expoIn" => ApproachEasing.ExpoIn,
            "expoOut" => ApproachEasing.ExpoOut,
            "expoInOut" => ApproachEasing.ExpoInOut,
            "bounceOut" => ApproachEasing.BounceOut,
            "backOut" => ApproachEasing.BackOut,
            "stepped" => ApproachEasing.Stepped,
            _ => ApproachEasing.Linear,
        };

        /// <summary>
        /// Eased progress of an approach, 0 at its start and 1 at its end, for <paramref name="elapsedMs"/> milliseconds into an
        /// approach lasting <paramref name="approachMs"/>. <see cref="ApproachEasing.Linear"/> is not clamped, so an elapsed time
        /// outside the approach extrapolates; every other curve clamps first. <see cref="ApproachEasing.BackOut"/> overshoots 1.
        /// A <see cref="ApproachEasing.Stepped"/> approach with a <paramref name="step"/> holds the progress it had at the last
        /// step boundary before <paramref name="nowMs"/> (the same clock as the one the step's anchor uses); without a step it
        /// falls back to thirds. A non-positive approach has no length to progress through and reads as complete.
        /// </summary>
        public static double Ease(ApproachEasing easing, double elapsedMs, int approachMs, double nowMs, ApproachStep? step)
        {
            if (approachMs <= 0) return 1.0;

            if (easing == ApproachEasing.Stepped && step is { } grid && grid.StepMs > 0)
            {
                // The double modulo keeps the phase non-negative when now is before the anchor.
                double phase = ((nowMs - grid.Anchor.TotalMilliseconds) % grid.StepMs + grid.StepMs) % grid.StepMs;
                return Math.Clamp((elapsedMs - phase) / approachMs, 0.0, 1.0);
            }

            double x = elapsedMs / approachMs;
            if (easing == ApproachEasing.Linear) return x;
            return Curve(easing, Math.Clamp(x, 0.0, 1.0));
        }

        private static double Curve(ApproachEasing easing, double e)
        {
            switch (easing)
            {
                case ApproachEasing.CubicIn:
                    return e * e * e;
                case ApproachEasing.CubicOut:
                    return 1.0 - Math.Pow(1.0 - e, 3);
                case ApproachEasing.CubicInOut:
                    return e < 0.5 ? 4.0 * e * e * e : 1.0 - Math.Pow(-2.0 * e + 2.0, 3) / 2.0;
                case ApproachEasing.ExpoIn:
                    return e == 0.0 ? 0.0 : Math.Pow(2.0, 10.0 * e - 10.0);
                case ApproachEasing.ExpoOut:
                    return e == 1.0 ? 1.0 : 1.0 - Math.Pow(2.0, -10.0 * e);
                case ApproachEasing.ExpoInOut:
                    if (e == 0.0) return 0.0;
                    if (e == 1.0) return 1.0;
                    return e < 0.5 ? Math.Pow(2.0, 20.0 * e - 10.0) / 2.0 : (2.0 - Math.Pow(2.0, -20.0 * e + 10.0)) / 2.0;
                case ApproachEasing.BounceOut:
                    return BounceOut(e);
                case ApproachEasing.BackOut:
                    // Rhythm Typer's back curve overshoots harder than the common s = 1.70158: 1 + (s + 1)(e - 1)^3 + s(e - 1)^2 with s = 3.
                    return 1.0 + 4.0 * Math.Pow(e - 1.0, 3) + 3.0 * Math.Pow(e - 1.0, 2);
                case ApproachEasing.Stepped:
                    return Math.Floor(3.0 * e) / 3.0;
                default:
                    return e;
            }
        }

        // The standard four-parabola bounce (7.5625 and 2.75 are its published constants).
        private static double BounceOut(double e)
        {
            const double n = 7.5625;
            const double d = 2.75;
            if (e < 1.0 / d) return n * e * e;
            if (e < 2.0 / d)
            {
                e -= 1.5 / d;
                return n * e * e + 0.75;
            }
            if (e < 2.5 / d)
            {
                e -= 2.25 / d;
                return n * e * e + 0.9375;
            }
            e -= 2.625 / d;
            return n * e * e + 0.984375;
        }
    }
}
