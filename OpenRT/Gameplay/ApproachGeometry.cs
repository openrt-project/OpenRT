using System;

namespace OpenRT.Gameplay
{
    /// <summary>
    /// The durations and look settings of approach indicators, in chart milliseconds. The game keeps its approach time and fade
    /// times in seconds and scales them by the playback rate; <see cref="Scaled"/> does the same.
    /// </summary>
    /// <param name="ApproachMs">How long an indicator takes to close in on its note.</param>
    /// <param name="FadeInMs">How long an indicator takes to become fully opaque once it appears.</param>
    /// <param name="FadeOutMs">How long an indicator takes to fade away after its note is hit or starts.</param>
    /// <param name="StartScale">The indicator's size at the start of the approach, as a multiple of the key size (at least 1).</param>
    /// <param name="Easing">The curve of the approach.</param>
    /// <param name="Hidden">Whether indicators fade out as they close in.</param>
    /// <param name="HiddenFadePoint">How far through the approach a hidden indicator is gone, in (0, 1].</param>
    public readonly record struct ApproachTiming(
        int ApproachMs,
        int FadeInMs,
        int FadeOutMs,
        float StartScale,
        ApproachEasing Easing,
        bool Hidden,
        float HiddenFadePoint)
    {
        /// <summary>A copy with the three durations multiplied by <paramref name="rate"/> and rounded to whole milliseconds (halves away from zero).</summary>
        public ApproachTiming Scaled(double rate) => this with
        {
            ApproachMs = ScaleMs(ApproachMs, rate),
            FadeInMs = ScaleMs(FadeInMs, rate),
            FadeOutMs = ScaleMs(FadeOutMs, rate),
        };

        private static int ScaleMs(int ms, double rate) => (int)Math.Round(ms * rate, MidpointRounding.AwayFromZero);
    }

    /// <summary>What to draw for a tap or catch note's approach indicator. <see cref="Size"/> is a multiple of the key size.</summary>
    public readonly record struct TapApproach(bool Visible, float Size, float Opacity);

    /// <summary>Where a hold is in its life, which decides what its rings do.</summary>
    public enum HoldApproachPhase
    {
        /// <summary>Not yet approaching: both rings rest at the start scale and nothing is opaque.</summary>
        BeforeApproach,
        /// <summary>The rings close in on the start.</summary>
        Approach,
        /// <summary>The release ring has begun closing in while the start is still ahead (a short hold, or an early release).</summary>
        ApproachRelease,
        /// <summary>The hold is under way and the release ring has not begun.</summary>
        Hold,
        /// <summary>The hold is under way and the release ring is closing in on the end.</summary>
        HoldRelease,
        /// <summary>The hold has ended: the outer ring rests at the key size and the inner ring is gone.</summary>
        AfterRelease,
    }

    /// <summary>How the player has handled a hold so far. Times are judged chart times (input times with the audio offset applied), rounded to whole milliseconds.</summary>
    /// <param name="Active">The hold is currently being held down.</param>
    /// <param name="HitMs">When the hold's start was hit, or null if it has not been.</param>
    /// <param name="ReleaseMs">When the key was let go, or null if it has not been.</param>
    /// <param name="ReleasedWithMiss">The release was judged a miss, so the ring keeps to the hold's scheduled end.</param>
    public readonly record struct HoldState(bool Active, int? HitMs, int? ReleaseMs, bool ReleasedWithMiss);

    /// <summary>
    /// What to draw for a hold's rings. Radii are multiples of the key size. <see cref="Inner"/> is negative for the reverse
    /// release ring, where its magnitude is the radius and the sign tells the drawer to cut the ring out of the hold's body
    /// instead of drawing the start ring. <see cref="HiddenOuter"/> and <see cref="HiddenInner"/> scale the stroke opacity of each
    /// ring (1 unless hidden mode is on).
    /// </summary>
    public readonly record struct HoldApproach(
        bool Visible,
        float Outer,
        float Inner,
        float Opacity,
        HoldApproachPhase Phase,
        float HiddenOuter,
        float HiddenInner);

    /// <summary>
    /// Rhythm Typer's approach indicator rules: how big a note's ring is and how opaque, for a given moment. The current time
    /// is milliseconds on the clock the drawing uses, fractional because the audio clock is; the caller applies any visual offset to
    /// <c>nowMs</c> beforehand. Note and timing positions are chart times; durations are whole milliseconds.
    /// </summary>
    public static partial class ApproachGeometry
    {
        /// <summary>
        /// Whether a note's ring grows from the key instead of closing in on it. Reversing flips only holds when mixed approach is
        /// on. Combined approach is not a direction: the caller draws every note a second time with the opposite flag.
        /// </summary>
        public static bool Reversed(bool isHold, bool reverseSetting, bool mixed) =>
            isHold ? (mixed ? !reverseSetting : reverseSetting) : reverseSetting;

        /// <summary>
        /// The beat grid of a stepped approach, or null when no grid fits. Candidate steps are 8, 4, 2, 1, 1/2, 1/4 and 1/8 of a
        /// beat unit (a quarter note's length scaled by 4 over the time signature denominator); the first whose length divides
        /// the approach time between 2 and 4 times, inclusive, wins. Evaluated once per frame for the timing point in effect.
        /// </summary>
        public static ApproachStep? StepInfo(TimeSpan timingPoint, double bpm, int denominator, int approachMs)
        {
            if (bpm <= 0 || denominator <= 0 || approachMs <= 0) return null;

            double unitMs = 60000.0 / bpm * (4.0 / denominator);
            foreach (double multiplier in StepMultipliers)
            {
                double stepMs = multiplier * unitMs;
                double ratio = approachMs / stepMs;
                if (ratio >= 2.0 && ratio <= 4.0) return new ApproachStep(stepMs, timingPoint);
            }
            return null;
        }

        private static readonly double[] StepMultipliers = { 8.0, 4.0, 2.0, 1.0, 0.5, 0.25, 0.125 };

        /// <summary>
        /// A tap or catch note's ring. Not visible before the approach begins or once the fade after the note's start (or its
        /// hit, when hit early) is over. Early hits snap the ring to the key size and fade it from the hit. Under hidden mode an
        /// unhit note vanishes at its start instead of fading. <paramref name="hitMs"/> is null while unhit.
        /// </summary>
        public static TapApproach Tap(double nowMs, TimeSpan start, int? hitMs, bool reverse, in ApproachTiming t, ApproachStep? step)
        {
            double startMs = start.TotalMilliseconds;
            double untilStart = startMs - nowMs;
            if (untilStart > t.ApproachMs || untilStart < -t.FadeOutMs) return default;

            if (hitMs is int hit && hit < startMs)
                return new TapApproach(true, 1f, ClampOpacity(1.0 - Fraction(nowMs - hit, t.FadeOutMs)));

            if (untilStart > 0)
            {
                double elapsed = t.ApproachMs - untilStart;
                double progress = elapsed / t.ApproachMs;
                double eased = Ease(t.Easing, elapsed, t.ApproachMs, nowMs, step);
                double size = reverse ? eased : t.StartScale - (t.StartScale - 1.0) * eased;
                double opacity = t.FadeInMs <= 0 ? 1.0 : Math.Min(1.0, elapsed / t.FadeInMs);
                if (t.Hidden) opacity *= HiddenFade(progress, t.HiddenFadePoint);
                return new TapApproach(true, (float)Math.Max(0.0, size), ClampOpacity(opacity));
            }

            if (t.Hidden && hitMs is null) return default;
            return new TapApproach(true, 1f, ClampOpacity(1.0 - Fraction(-untilStart, t.FadeOutMs)));
        }

        /// <summary>
        /// A hold's rings. Without an early release the release ring closes in on <paramref name="end"/>; an early,
        /// non-missed release moves the end to the release itself. Not visible before the first ring appears (forward holds
        /// appear one approach earlier than reverse ones, at rest) or after the fade past the end.
        /// </summary>
        public static HoldApproach Hold(double nowMs, TimeSpan start, TimeSpan end, in HoldState s, bool reverse, in ApproachTiming t, ApproachStep? step)
        {
            double startMs = start.TotalMilliseconds;
            double endMs = end.TotalMilliseconds;
            double approach = t.ApproachMs;
            double scale = t.StartScale;
            double approachStart = startMs - approach;

            bool releasedEarly = s.ReleaseMs is int released && released < endMs;
            bool releaseEndsHold = releasedEarly && !s.ReleasedWithMiss;
            double releaseMs = s.ReleaseMs ?? 0;
            double holdEnd = releaseEndsHold ? releaseMs : endMs;
            double releaseRingStart = holdEnd - approach;

            double windowStart = reverse ? approachStart : approachStart - approach;
            if (nowMs < windowStart || nowMs > holdEnd + t.FadeOutMs) return default;

            double opacity = HoldOpacity(nowMs, startMs, holdEnd, releaseMs, releasedEarly, s.ReleasedWithMiss, t);

            double outer;
            double inner;
            HoldApproachPhase phase;

            if (nowMs < approachStart)
            {
                phase = HoldApproachPhase.BeforeApproach;
                outer = scale;
                inner = scale;
            }
            else if (nowMs < startMs)
            {
                if (releasedEarly && nowMs >= holdEnd)
                {
                    phase = HoldApproachPhase.AfterRelease;
                    outer = 1.0;
                    inner = 0.0;
                }
                else
                {
                    double eased = Ease(t.Easing, nowMs - approachStart, t.ApproachMs, nowMs, step);
                    bool releaseRingClosing = nowMs >= releaseRingStart && nowMs < holdEnd;
                    phase = releaseRingClosing ? HoldApproachPhase.ApproachRelease : HoldApproachPhase.Approach;

                    if (reverse)
                    {
                        outer = eased;
                        inner = releaseRingClosing ? -Ease(t.Easing, nowMs - releaseRingStart, t.ApproachMs, nowMs, step) : 0.0;
                    }
                    else
                    {
                        outer = releaseRingClosing
                            ? scale - Ease(t.Easing, nowMs - releaseRingStart, t.ApproachMs, nowMs, step) * (scale - 1.0)
                            : scale;
                        bool started = (s.Active && nowMs < startMs) || (s.HitMs is int hit && hit < startMs);
                        inner = started ? 1.0 : Math.Max(0.0, scale - (scale - 1.0) * eased);
                    }
                }
            }
            else if (nowMs < holdEnd)
            {
                bool releaseRingClosing = nowMs >= releaseRingStart;
                phase = releaseRingClosing ? HoldApproachPhase.HoldRelease : HoldApproachPhase.Hold;

                if (reverse)
                {
                    outer = 1.0;
                    inner = releaseRingClosing ? -Ease(t.Easing, nowMs - releaseRingStart, t.ApproachMs, nowMs, step) : 0.0;
                }
                else
                {
                    inner = 1.0;
                    outer = !releaseRingClosing
                        ? scale
                        : releaseEndsHold ? 1.0 : scale - Ease(t.Easing, nowMs - releaseRingStart, t.ApproachMs, nowMs, step) * (scale - 1.0);
                }
            }
            else
            {
                if (t.Hidden && s.ReleaseMs is null && s.HitMs is null) return default;
                phase = HoldApproachPhase.AfterRelease;
                outer = 1.0;
                inner = 0.0;
            }

            double hiddenOuter = 1.0;
            double hiddenInner = 1.0;
            if (t.Hidden && phase != HoldApproachPhase.AfterRelease)
            {
                hiddenOuter = HiddenRingFactor(outer, t.HiddenFadePoint, scale, reverse);
                hiddenInner = HiddenRingFactor(Math.Abs(inner), t.HiddenFadePoint, scale, reverse);
            }

            return new HoldApproach(true, (float)outer, (float)inner, ClampOpacity(opacity), phase, (float)hiddenOuter, (float)hiddenInner);
        }

        private static double HoldOpacity(
            double nowMs, double startMs, double holdEnd, double releaseMs,
            bool releasedEarly, bool releasedWithMiss, in ApproachTiming t)
        {
            if (nowMs < startMs)
            {
                double appears = startMs - t.ApproachMs;
                if (nowMs < appears) return 0.0;
                if (nowMs < appears + t.FadeInMs) return (nowMs - appears) / t.FadeInMs;
                return 1.0;
            }

            double missed = releasedWithMiss ? 0.5 : 1.0;
            if (nowMs < holdEnd)
                return releasedWithMiss && releasedEarly && nowMs >= releaseMs ? 0.5 : 1.0;

            double sinceEnd = nowMs - holdEnd;
            if (sinceEnd <= 0) return missed;
            if (sinceEnd <= t.FadeOutMs) return missed - missed * sinceEnd / t.FadeOutMs;
            return 0.0;
        }

        /// <summary>Opacity multiplier of a hidden tap ring: gone once <paramref name="progress"/> reaches the fade point.</summary>
        private static double HiddenFade(double progress, double fadePoint)
        {
            if (fadePoint <= 0) return progress > 0 ? 0.0 : 1.0;
            return Math.Max(0.0, 1.0 - progress / fadePoint);
        }

        /// <summary>
        /// Stroke opacity multiplier of one hold ring at <paramref name="radius"/> under hidden mode. A forward ring is fully
        /// visible at the start scale and gone from the radius the fade point leaves it at; a reverse ring is the mirror image.
        /// </summary>
        private static double HiddenRingFactor(double radius, double fadePoint, double scale, bool reverse)
        {
            if (reverse)
            {
                if (fadePoint <= 0) return radius > 0 ? 0.0 : 1.0;
                return Math.Clamp(1.0 - radius / fadePoint, 0.0, 1.0);
            }

            double gone = scale * (1.0 - fadePoint) + fadePoint;
            if (scale - gone <= 0) return 1.0;
            return Math.Clamp((radius - gone) / (scale - gone), 0.0, 1.0);
        }

        /// <summary>How far through a fade lasting <paramref name="durationMs"/> the time <paramref name="elapsedMs"/> is, in [0, 1]; a zero-length fade is over as soon as any time has passed.</summary>
        private static double Fraction(double elapsedMs, double durationMs)
        {
            if (durationMs <= 0) return elapsedMs > 0 ? 1.0 : 0.0;
            return Math.Clamp(elapsedMs / durationMs, 0.0, 1.0);
        }

        private static float ClampOpacity(double value) => (float)Math.Clamp(value, 0.0, 1.0);
    }
}
