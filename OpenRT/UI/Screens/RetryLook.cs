using System;

namespace OpenRT.UI.Screens
{
    /// <summary>Where the screen change of "try again" stands.</summary>
    public enum RetryPhase
    {
        None,

        /// <summary>The retry key is held; the progress is how full its meter is.</summary>
        Held,

        /// <summary>The old play stands still while the screen goes black.</summary>
        Falling,

        /// <summary>The play has started again and waits in black for its sounds.</summary>
        Waiting,

        /// <summary>The play has started again and the screen stays black for a moment.</summary>
        Black,

        /// <summary>The new play gets light.</summary>
        Rising
    }

    /// <summary>A phase of the change and how far it is, from 0 to 1.</summary>
    /// <param name="From">How black the screen already was when it started to fall.</param>
    public readonly record struct RetryState(RetryPhase Phase, float Progress, float From = 0f);

    /// <summary>What is painted out of the picture.</summary>
    /// <param name="Black">The share of black laid over it, from 0 to 1.</param>
    /// <param name="UnderOverlays">The black hides the play only: the pause menu, the hold meter and cards stay in front of it.</param>
    public readonly record struct RetryPaint(float Black, bool UnderOverlays = false);

    /// <summary>What "try again" looks like: the one place that turns a moment of the change into what is painted.</summary>
    public static class RetryLook
    {
        public static RetryPaint Of(RetryState state) => state.Phase switch
        {
            RetryPhase.Held => new(HoldMeterView.RetryDimming(state.Progress)),
            RetryPhase.Falling => new(state.From + (1f - state.From) * Soft(state.Progress)),
            RetryPhase.Waiting => new(1f, UnderOverlays: true),
            RetryPhase.Black => new(1f),
            RetryPhase.Rising => new(1f - Soft(state.Progress)),
            _ => default
        };

        /// <summary>
        /// The black laid over the whole screen of a frame, from the state when the frame was begun and the state once its
        /// screen had been drawn. The change moves on while a frame is drawn, so what the frame shows can be older than
        /// <paramref name="now"/> says.
        /// </summary>
        public static float OverAll(RetryState begun, RetryState now)
        {
            RetryPaint before = Of(begun), after = Of(now);
            // A play that waits is black under the overlays, which a frame begun before the wait has not drawn.
            if (after.UnderOverlays) return before.UnderOverlays ? 0f : 1f;
            // The change was called off meanwhile, and the frame may still show what it covered.
            return now.Phase == RetryPhase.None ? before.Black : after.Black;
        }

        // Slow at both ends and fastest in the middle.
        private static float Soft(float progress)
        {
            float x = Math.Clamp(progress, 0f, 1f);
            return x < 0.5f ? 2f * x * x : 1f - (2f - 2f * x) * (2f - 2f * x) / 2f;
        }
    }
}
