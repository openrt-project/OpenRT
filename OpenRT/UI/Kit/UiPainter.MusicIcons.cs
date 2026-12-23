using System;
using System.Numerics;
using OpenRT.Framework.Graphics;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// The music screen's icons: strokes on a 24 by 24 grid, centered on (<c>cx</c>, <c>cy</c>) and fitted into a square of
    /// <c>size</c> pixels. Drawing them allocates nothing.
    /// </summary>
    public sealed partial class UiPainter
    {
        /// <summary>A heart: filled for a liked song, an outline otherwise.</summary>
        public void HeartIcon(float cx, float cy, float size, bool filled, Colour4 colour)
        {
            float s = size / 24f, thickness = Math.Max(1.6f, 2f * s);
            Vector2 At(float x, float y) => new(cx + (x - 12f) * s, cy + (y - 12f) * s);
            if (filled)
            {
                // Two lobes and the point under them.
                Circle(cx - 4.2f * s, cy - 3f * s, 4.9f * s, colour);
                Circle(cx + 4.2f * s, cy - 3f * s, 4.9f * s, colour);
                Triangle(At(3.6f, 10.8f), At(20.4f, 10.8f), At(12f, 20.5f), colour, s);
                Triangle(At(7f, 8f), At(17f, 8f), At(12f, 14f), colour);
                return;
            }
            Arc(cx - 4.3f * s, cy - 2.8f * s, 4.4f * s, thickness, 235f, 175f, colour);
            Arc(cx + 4.3f * s, cy - 2.8f * s, 4.4f * s, thickness, 310f, 175f, colour);
            Capsule(At(4.1f, 11.6f), At(12f, 19.8f), thickness, colour);
            Capsule(At(19.9f, 11.6f), At(12f, 19.8f), thickness, colour);
        }

        /// <summary>Two crossing arrows.</summary>
        public void ShuffleIcon(float cx, float cy, float size, Colour4 colour)
        {
            IconLine(cx, cy, size, 4f, 20f, 20f, 4f, colour);
            IconLine(cx, cy, size, 16f, 4f, 20f, 4f, colour);
            IconLine(cx, cy, size, 20f, 4f, 20f, 8f, colour);
            IconLine(cx, cy, size, 4f, 4f, 9f, 9f, colour);
            IconLine(cx, cy, size, 14f, 14f, 20f, 20f, colour);
            IconLine(cx, cy, size, 16f, 20f, 20f, 20f, colour);
            IconLine(cx, cy, size, 20f, 20f, 20f, 16f, colour);
        }

        /// <summary>A loop of two arrows; <paramref name="one"/> adds a mark for repeating a single song.</summary>
        public void RepeatIcon(float cx, float cy, float size, bool one, Colour4 colour)
        {
            IconLine(cx, cy, size, 3f, 12f, 3f, 9f, colour);
            IconLine(cx, cy, size, 3f, 9f, 6f, 6f, colour);
            IconLine(cx, cy, size, 6f, 6f, 21f, 6f, colour);
            IconLine(cx, cy, size, 17f, 2f, 21f, 6f, colour);
            IconLine(cx, cy, size, 21f, 6f, 17f, 10f, colour);
            IconLine(cx, cy, size, 21f, 12f, 21f, 15f, colour);
            IconLine(cx, cy, size, 21f, 15f, 18f, 18f, colour);
            IconLine(cx, cy, size, 18f, 18f, 3f, 18f, colour);
            IconLine(cx, cy, size, 7f, 14f, 3f, 18f, colour);
            IconLine(cx, cy, size, 3f, 18f, 7f, 22f, colour);
            if (!one) return;
            IconLine(cx, cy, size, 10.5f, 10.5f, 12.5f, 9f, colour);
            IconLine(cx, cy, size, 12.5f, 9f, 12.5f, 15f, colour);
        }

        /// <summary>A list with a plus: add to the queue.</summary>
        public void QueueAddIcon(float cx, float cy, float size, Colour4 colour)
        {
            IconLine(cx, cy, size, 4f, 6f, 20f, 6f, colour);
            IconLine(cx, cy, size, 4f, 12f, 14f, 12f, colour);
            IconLine(cx, cy, size, 4f, 18f, 11f, 18f, colour);
            IconLine(cx, cy, size, 18f, 13f, 18f, 19f, colour);
            IconLine(cx, cy, size, 15f, 16f, 21f, 16f, colour);
        }

        /// <summary>A cross: remove.</summary>
        public void RemoveIcon(float cx, float cy, float size, Colour4 colour)
        {
            IconLine(cx, cy, size, 6f, 6f, 18f, 18f, colour);
            IconLine(cx, cy, size, 18f, 6f, 6f, 18f, colour);
        }

        /// <summary>Two columns of dots: something that can be dragged.</summary>
        public void GrabIcon(float cx, float cy, float size, Colour4 colour)
        {
            float s = size / 24f, radius = Math.Max(1.2f, 1.5f * s);
            for (int row = -1; row <= 1; row++)
            {
                Circle(cx - 3f * s, cy + row * 6f * s, radius, colour);
                Circle(cx + 3f * s, cy + row * 6f * s, radius, colour);
            }
        }

        /// <summary>A dial with its needle: playback speed.</summary>
        public void SpeedIcon(float cx, float cy, float size, Colour4 colour)
        {
            float s = size / 24f;
            Arc(cx, cy + 1f * s, 9f * s, Math.Max(1.6f, 2f * s), 250f, 220f, colour);
            IconLine(cx, cy, size, 12f, 14f, 16f, 9f, colour);
        }

        /// <summary>An arrow down beside lines: sort order.</summary>
        public void SortIcon(float cx, float cy, float size, Colour4 colour)
        {
            IconLine(cx, cy, size, 7f, 4f, 7f, 20f, colour);
            IconLine(cx, cy, size, 4f, 17f, 7f, 20f, colour);
            IconLine(cx, cy, size, 7f, 20f, 10f, 17f, colour);
            IconLine(cx, cy, size, 14f, 6f, 21f, 6f, colour);
            IconLine(cx, cy, size, 14f, 12f, 19f, 12f, colour);
            IconLine(cx, cy, size, 14f, 18f, 17f, 18f, colour);
        }

        private void IconLine(float cx, float cy, float size, float x1, float y1, float x2, float y2, Colour4 colour)
        {
            float s = size / 24f;
            Capsule(new Vector2(cx + (x1 - 12f) * s, cy + (y1 - 12f) * s), new Vector2(cx + (x2 - 12f) * s, cy + (y2 - 12f) * s),
                Math.Max(1.6f, 2f * s), colour);
        }
    }
}
