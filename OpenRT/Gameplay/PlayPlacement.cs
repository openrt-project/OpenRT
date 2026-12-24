using System;
using System.Numerics;

namespace OpenRT.Gameplay
{
    /// <summary>
    /// How far across the window something of a play reaches, in window units, and the point of it that stands in the
    /// middle of the room it is given.
    /// </summary>
    public readonly record struct PlayExtent(float Left, float Right, float Middle)
    {
        /// <summary>This extent, grown to reach from <paramref name="left"/> to <paramref name="right"/> as well.</summary>
        public PlayExtent Including(float left, float right) => this with { Left = Math.Min(Left, left), Right = Math.Max(Right, right) };
    }

    /// <summary>
    /// Where the picture of a paused play goes while the settings cover the left of the window: <see cref="Scale"/> times
    /// its size, moved by <see cref="Offset"/> window units.
    /// </summary>
    public readonly record struct PlayPlacement(float Scale, Vector2 Offset)
    {
        /// <summary>
        /// Puts <paramref name="play"/> into the part of <paramref name="window"/> right of its first
        /// <paramref name="coveredWidth"/> units, leaving <paramref name="gap"/> on both sides. A play that fits keeps its
        /// size; a wider one is made just small enough. Its middle goes to the middle of that part, or as near as lets all
        /// of it be seen, and the picture keeps its place between the window's top and bottom.
        /// </summary>
        public static PlayPlacement Beside(Vector2 window, float coveredWidth, float gap, PlayExtent play)
        {
            float left = coveredWidth + gap;
            float right = Math.Max(left + 1f, window.X - gap);
            float width = Math.Max(1f, play.Right - play.Left);
            float scale = Math.Min(1f, (right - left) / width);
            float move = (left + right) / 2f - play.Middle * scale;
            float leftmost = left - play.Left * scale;
            // Rounding can leave the room a hair narrower than the play scaled to it.
            float rightmost = Math.Max(leftmost, right - play.Right * scale);
            return new PlayPlacement(scale, new Vector2(Math.Clamp(move, leftmost, rightmost), window.Y / 2f * (1f - scale)));
        }
    }
}
