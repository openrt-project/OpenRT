using OpenRT.Framework.Graphics;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// The accent colour as shown on screen while its target changes (a new map selected, a new preset).
    /// A change waits <see cref="CooldownMs"/> without further changes, so scrolling quickly through
    /// maps does not flicker, then blends from the colour on screen to the target over
    /// <see cref="DurationMs"/>. A change during a blend freezes the colour where it is and waits again.
    /// </summary>
    public sealed class AccentTransition
    {
        public double CooldownMs { get; set; } = 300.0;
        public double DurationMs { get; set; } = 450.0;

        private Colour4 shown;
        private Colour4 from;
        private Colour4 to;
        private Colour4 pending;
        private double pendingSince;
        private double blendStart;
        private bool blending;

        public Colour4 Current => shown;

        /// <summary>Whether the colour on screen is still on its way: a change is waiting out the cooldown, or a blend is running.</summary>
        public bool IsMoving => blending || pending != to;

        public AccentTransition(Colour4 initial)
        {
            shown = from = to = pending = initial;
        }

        /// <summary>Jumps straight to <paramref name="colour"/> (first frame, or transitions turned off).</summary>
        public void Snap(Colour4 colour)
        {
            shown = from = to = pending = colour;
            blending = false;
        }

        /// <summary>Advances to <paramref name="nowMs"/> with <paramref name="target"/> as the wanted colour; returns the colour to draw.</summary>
        public Colour4 Update(double nowMs, Colour4 target)
        {
            if (target != pending)
            {
                pending = target;
                pendingSince = nowMs;
                if (blending)
                {
                    // Freeze mid-blend; the next blend starts from what is on screen.
                    blending = false;
                    from = to = shown;
                }
            }

            if (!blending && pending != to && nowMs - pendingSince >= CooldownMs)
            {
                from = shown;
                to = pending;
                blendStart = nowMs;
                blending = true;
            }

            if (blending)
            {
                float t = DurationMs <= 0 ? 1f : (float)((nowMs - blendStart) / DurationMs);
                shown = Colour4.Lerp(from, to, UiColourMath.SmoothStep(t));
                if (t >= 1f)
                {
                    shown = to;
                    blending = false;
                }
            }

            return shown;
        }
    }
}
