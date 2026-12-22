using System;
using System.Numerics;

namespace OpenRT.Framework.Graphics
{
    public enum Easing
    {
        None,
        OutQuad,
        InQuad,
        InOutQuad,
        OutCubic,
        InCubic,
        InOutCubic,
        OutElastic,
        OutBack,
        InOutBack,
        OutBounce
    }

    public static class Interpolation
    {
        public static float ApplyEasing(Easing easing, float t)
        {
            t = Math.Clamp(t, 0f, 1f);
            return easing switch
            {
                Easing.OutQuad => 1f - (1f - t) * (1f - t),
                Easing.InQuad => t * t,
                Easing.InOutQuad => t < 0.5f ? 2f * t * t : 1f - MathF.Pow(-2f * t + 2f, 2f) / 2f,
                Easing.OutCubic => 1f - MathF.Pow(1f - t, 3f),
                Easing.InCubic => t * t * t,
                Easing.InOutCubic => t < 0.5f ? 4f * t * t * t : 1f - MathF.Pow(-2f * t + 2f, 3f) / 2f,
                Easing.OutElastic => t == 0 ? 0 : t == 1 ? 1 : MathF.Pow(2f, -10f * t) * MathF.Sin((t * 10f - 0.75f) * (2f * MathF.PI) / 3f) + 1f,
                Easing.OutBack => 1f + 2.70158f * MathF.Pow(t - 1f, 3f) + 1.70158f * MathF.Pow(t - 1f, 2f),
                Easing.InOutBack => t < 0.5f
                    ? (MathF.Pow(2f * t, 2f) * ((2.592389f + 1f) * 2f * t - 2.592389f)) / 2f
                    : (MathF.Pow(2f * t - 2f, 2f) * ((2.592389f + 1f) * (t * 2f - 2f) + 2.592389f) + 2f) / 2f,
                Easing.OutBounce => OutBounce(t),
                _ => t
            };
        }

        private static float OutBounce(float t)
        {
            const float n1 = 7.5625f;
            const float d1 = 2.75f;

            if (t < 1f / d1)
                return n1 * t * t;
            if (t < 2f / d1)
                return n1 * (t -= 1.5f / d1) * t + 0.75f;
            if (t < 2.5f / d1)
                return n1 * (t -= 2.25f / d1) * t + 0.9375f;
            return n1 * (t -= 2.625f / d1) * t + 0.984375f;
        }

        public static float ValueAt(double time, float startValue, float endValue, double startTime, double endTime, Easing easing = Easing.None)
        {
            if (time <= startTime) return startValue;
            if (time >= endTime) return endValue;
            if (startTime == endTime) return endValue;

            float t = (float)((time - startTime) / (endTime - startTime));
            float easedT = ApplyEasing(easing, t);
            return startValue + (endValue - startValue) * easedT;
        }

        public static Vector2 ValueAt(double time, Vector2 startValue, Vector2 endValue, double startTime, double endTime, Easing easing = Easing.None)
        {
            if (time <= startTime) return startValue;
            if (time >= endTime) return endValue;
            if (startTime == endTime) return endValue;

            float t = (float)((time - startTime) / (endTime - startTime));
            float easedT = ApplyEasing(easing, t);
            return Vector2.Lerp(startValue, endValue, easedT);
        }

        public static Colour4 ValueAt(double time, Colour4 startValue, Colour4 endValue, double startTime, double endTime, Easing easing = Easing.None)
        {
            if (time <= startTime) return startValue;
            if (time >= endTime) return endValue;
            if (startTime == endTime) return endValue;

            float t = (float)((time - startTime) / (endTime - startTime));
            float easedT = ApplyEasing(easing, t);
            return Colour4.Lerp(startValue, endValue, easedT);
        }

        public static double Damp(double start, double final, double @base, double exponent)
        {
            return start + (final - start) * (1.0 - Math.Pow(@base, exponent));
        }

        public static double DampContinuously(double current, double target, double halfTime, double elapsedTime)
        {
            if (halfTime <= 0.001) return target;
            double exponent = elapsedTime / halfTime;
            return Damp(current, target, 0.5, exponent);
        }
    }
}
