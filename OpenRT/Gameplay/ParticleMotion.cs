using System;
using System.Numerics;

namespace OpenRT.Gameplay
{
    /// <summary>
    /// How a hit particle flies: its sideways speed dies away and gravity pulls it down. Each step is the exact solution over
    /// its length, so the particle is in the same place however many steps the time is cut into.
    /// </summary>
    public static class ParticleMotion
    {
        /// <summary>Pixels per second, per second.</summary>
        public const float Gravity = 300f;

        // Sideways speed keeps 0.98 of itself over each millisecond: e^(-drag * 0.001) = 0.98.
        private static readonly float DragPerSecond = (float)(-1000.0 * Math.Log(0.98));

        public static (Vector2 Position, Vector2 Velocity) Step(Vector2 position, Vector2 velocity, double elapsedMs)
        {
            float seconds = (float)(elapsedMs / 1000.0);
            float keep = MathF.Exp(-DragPerSecond * seconds);
            position.X += velocity.X * (1f - keep) / DragPerSecond;
            position.Y += velocity.Y * seconds + 0.5f * Gravity * seconds * seconds;
            return (position, new Vector2(velocity.X * keep, velocity.Y + Gravity * seconds));
        }
    }
}
