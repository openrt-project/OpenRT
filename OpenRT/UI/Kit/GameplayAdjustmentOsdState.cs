using System;

namespace OpenRT.UI.Kit
{
    /// <summary>Which gameplay setting the adjustment OSD is displaying.</summary>
    public enum GameplayAdjustmentKind
    {
        ScrollSpeed,
        ApproachTime,
        LocalOffset
    }

    /// <summary>Optional status note shown beneath the formatted value in the gameplay adjustment OSD.</summary>
    public enum GameplayAdjustmentNotice
    {
        None,
        AppliesNextPlay,
        PauseToAdjust
    }

    /// <summary>
    /// Immutable frame snapshot of the gameplay adjustment OSD, handed from the update thread to the draw thread.
    /// Carries typed identifiers and numeric values rather than pre-rendered words so language changes apply immediately.
    /// </summary>
    public sealed record GameplayAdjustmentSnapshot(
        GameplayAdjustmentKind Kind,
        double Value,
        GameplayAdjustmentNotice Notice,
        int? SecondaryOffsetMs,
        float Opacity,
        float SlideOffset);

    /// <summary>
    /// Deterministic state machine for the unified live gameplay adjustment OSD (scroll speed, approach time, and local
    /// beatmap audio offset). Handles smooth fade-in, hold, and fade-out on a caller-supplied wall-clock timeline (ms)
    /// and replaces values in-place on repeated adjustments without stacking or flashing.
    /// </summary>
    public sealed class GameplayAdjustmentOsdState
    {
        /// <summary>Duration of the ease-out fade-in from fully transparent to opaque, in milliseconds.</summary>
        public const double FadeInMs = 140.0;

        /// <summary>How long the OSD stays fully opaque after the most recent adjustment, in milliseconds.</summary>
        public const double HoldMs = 1350.0;

        /// <summary>Duration of the ease-in fade-out after the hold expires, in milliseconds.</summary>
        public const double FadeOutMs = 280.0;

        /// <summary>Maximum subtle vertical settle offset during fade-in/fade-out, in 1080p canvas units.</summary>
        public const float MaxSlideOffset = 8f;

        private readonly object sync = new();
        private bool active;
        private GameplayAdjustmentKind kind;
        private double value;
        private GameplayAdjustmentNotice notice;
        private int? secondaryOffsetMs;
        private double fadeInStartMs;
        private double fadeInDurationMs;
        private float fadeInStartOpacity;
        private double lastUpdateMs;

        /// <summary>Whether an entry is currently active (including while fading in or out).</summary>
        public bool IsActive
        {
            get
            {
                lock (sync) return active;
            }
        }

        /// <summary>
        /// Displays or updates the OSD in-place at <paramref name="nowMs"/>, resetting the hold timer.
        /// If the OSD is already visible or fading, opacity rises smoothly from its current level without flashing.
        /// </summary>
        public void Show(
            GameplayAdjustmentKind adjustmentKind,
            double adjustmentValue,
            GameplayAdjustmentNotice adjustmentNotice,
            double nowMs,
            int? totalOffsetMs = null)
        {
            if (!double.IsFinite(nowMs)) return;

            lock (sync)
            {
                float currentOpacity = ComputeOpacityLocked(nowMs);
                active = true;
                kind = adjustmentKind;
                value = adjustmentValue;
                notice = adjustmentNotice;
                secondaryOffsetMs = totalOffsetMs;
                lastUpdateMs = nowMs;

                if (currentOpacity >= 0.999f)
                {
                    fadeInStartOpacity = 1f;
                    fadeInStartMs = nowMs;
                    fadeInDurationMs = 0.0;
                }
                else
                {
                    fadeInStartOpacity = currentOpacity;
                    fadeInStartMs = nowMs;
                    fadeInDurationMs = FadeInMs * (1.0 - currentOpacity);
                }
            }
        }

        /// <summary>Immediately hides the OSD and discards any active entry.</summary>
        public void Clear()
        {
            lock (sync)
            {
                active = false;
                secondaryOffsetMs = null;
                fadeInStartOpacity = 0f;
                fadeInDurationMs = 0.0;
            }
        }

        /// <summary>Retires an expired entry once its fade-out finishes.</summary>
        public void Update(double nowMs)
        {
            if (!double.IsFinite(nowMs)) return;

            lock (sync)
            {
                if (!active) return;
                if (nowMs >= lastUpdateMs + HoldMs + FadeOutMs)
                    active = false;
            }
        }

        /// <summary>Current opacity in <c>[0, 1]</c> at <paramref name="nowMs"/>.</summary>
        public float Opacity(double nowMs)
        {
            if (!double.IsFinite(nowMs)) return 0f;
            lock (sync) return ComputeOpacityLocked(nowMs);
        }

        /// <summary>Whether the OSD is active and within its visible window at <paramref name="nowMs"/>.</summary>
        public bool IsDrawn(double nowMs)
        {
            if (!double.IsFinite(nowMs)) return false;
            lock (sync) return active && nowMs < lastUpdateMs + HoldMs + FadeOutMs;
        }

        /// <summary>Returns the current draw snapshot at <paramref name="nowMs"/>, or null when hidden or expired.</summary>
        public GameplayAdjustmentSnapshot? Snapshot(double nowMs)
        {
            if (!double.IsFinite(nowMs)) return null;

            lock (sync)
            {
                if (!active || nowMs >= lastUpdateMs + HoldMs + FadeOutMs) return null;
                float alpha = ComputeOpacityLocked(nowMs);
                float slide = -MaxSlideOffset * (1f - alpha);
                return new GameplayAdjustmentSnapshot(kind, value, notice, secondaryOffsetMs, alpha, slide);
            }
        }

        private float ComputeOpacityLocked(double nowMs)
        {
            if (!active) return 0f;

            double fadeOutStartMs = lastUpdateMs + HoldMs;
            if (nowMs >= fadeOutStartMs)
            {
                double outElapsed = nowMs - fadeOutStartMs;
                if (outElapsed >= FadeOutMs) return 0f;
                float progress = (float)Math.Clamp(outElapsed / FadeOutMs, 0.0, 1.0);
                // Ease-in quadratic fade-out for a gentle exit.
                return 1f - progress * progress;
            }

            if (fadeInDurationMs <= 0.0) return 1f;
            double inElapsed = nowMs - fadeInStartMs;
            if (inElapsed <= 0.0) return fadeInStartOpacity;
            if (inElapsed >= fadeInDurationMs) return 1f;

            float t = (float)Math.Clamp(inElapsed / fadeInDurationMs, 0.0, 1.0);
            float eased = 1f - (1f - t) * (1f - t) * (1f - t);
            return fadeInStartOpacity + (1f - fadeInStartOpacity) * eased;
        }
    }
}
