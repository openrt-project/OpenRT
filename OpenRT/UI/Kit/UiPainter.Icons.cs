using System;
using System.Numerics;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// Transport and volume icons, each built only from the antialiased shapes (rounded rectangles, triangles, arcs and
    /// capsules), so they stay smooth at any size. Every icon is centered on (<c>cx</c>, <c>cy</c>) and fits a square of
    /// <c>size</c> pixels. The pieces of an icon overlap where they meet, which leaves no seam in an opaque colour; a
    /// translucent colour shows slightly stronger where two pieces cross.
    /// </summary>
    public sealed partial class UiPainter
    {
        /// <summary>The most sound waves <see cref="SpeakerIcon"/> shows.</summary>
        public const int SpeakerWaveCount = 3;

        /// <summary>A right-pointing triangle with softened corners.</summary>
        public void PlayIcon(float cx, float cy, float size, Colour4 colour)
        {
            // The triangle's centroid sits a third of its width from its base; shifting it right of the box's middle by 0.08 of
            // the width makes it look centered.
            const float width = 0.68f, halfHeight = 0.39f;
            Triangle(
                IconPoint(cx, cy, size, -width * 0.42f, -halfHeight),
                IconPoint(cx, cy, size, width * 0.58f, 0f),
                IconPoint(cx, cy, size, -width * 0.42f, halfHeight),
                colour, size * 0.09f);
        }

        /// <summary>Two upright bars with rounded corners.</summary>
        public void PauseIcon(float cx, float cy, float size, Colour4 colour)
        {
            float barWidth = size * 0.22f, barHeight = size * 0.74f, offset = size * 0.21f;
            float radius = IconBarRadius(size);
            Fill(new RectangleF(cx - offset - barWidth / 2f, cy - barHeight / 2f, barWidth, barHeight), colour, radius);
            Fill(new RectangleF(cx + offset - barWidth / 2f, cy - barHeight / 2f, barWidth, barHeight), colour, radius);
        }

        /// <summary>A circular arrow: an open arc running clockwise from the lower right round to the upper left, ending in an arrow head.</summary>
        public void RetryIcon(float cx, float cy, float size, Colour4 colour)
        {
            const float startDegrees = 60f, sweepDegrees = 245f;
            float radius = size * 0.34f, thickness = Math.Max(1.4f, size * 0.11f);
            Arc(cx, cy, radius, thickness, startDegrees, sweepDegrees, colour);

            // The head points along the arc's tangent at its end, with its base across the arc's width and a little wider.
            float end = (startDegrees + sweepDegrees) * MathF.PI / 180f;
            var origin = new Vector2(cx + radius * MathF.Sin(end), cy - radius * MathF.Cos(end));
            var along = new Vector2(MathF.Cos(end), MathF.Sin(end));
            var across = new Vector2(-along.Y, along.X);
            float halfBase = thickness * 1.35f, length = thickness * 2.1f;
            Triangle(origin + across * halfBase, origin - across * halfBase, origin + along * length, colour, thickness * 0.2f);
        }

        /// <summary>A right-pointing triangle followed by a bar: skip to the next song.</summary>
        public void NextIcon(float cx, float cy, float size, Colour4 colour) => SkipIcon(cx, cy, size, colour, 1f);

        /// <summary>A bar followed by a left-pointing triangle: back to the previous song.</summary>
        public void PreviousIcon(float cx, float cy, float size, Colour4 colour) => SkipIcon(cx, cy, size, colour, -1f);

        /// <summary>
        /// A loudspeaker facing right with <paramref name="level"/> sound waves in front of it, from 0 (none) to
        /// <see cref="SpeakerWaveCount"/>; other levels are held to that range.
        /// </summary>
        public void SpeakerIcon(float cx, float cy, float size, int level, Colour4 colour)
        {
            SpeakerBody(cx, cy, size, colour);

            float thickness = Math.Max(1.2f, size * 0.075f);
            int waves = Math.Clamp(level, 0, SpeakerWaveCount);
            var origin = IconPoint(cx, cy, size, SpeakerConeBase, 0f);
            for (int wave = 0; wave < waves; wave++)
                Arc(origin.X, origin.Y, size * (0.19f + 0.14f * wave), thickness, 50f, 80f, colour);
        }

        /// <summary>
        /// A loudspeaker with a slash across it, for a muted volume. With <paramref name="cut"/> (the colour behind the icon), a
        /// band of it is drawn around the slash first, so the slash stands apart from the body instead of merging with it; like
        /// the panel edges, this assumes an opaque, even background.
        /// </summary>
        public void SpeakerMutedIcon(float cx, float cy, float size, Colour4 colour, Colour4? cut = null)
        {
            SpeakerBody(cx, cy, size, colour);
            var from = IconPoint(cx, cy, size, -0.40f, -0.40f);
            var to = IconPoint(cx, cy, size, 0.42f, 0.40f);
            float thickness = Math.Max(1.4f, size * 0.08f);
            if (cut is Colour4 background)
            {
                // The band's ends are pulled in by its extra width, so its round ends meet the slash's ends and it erases
                // nothing beyond them.
                float gap = Math.Max(1f, size * 0.05f);
                var inward = Vector2.Normalize(to - from) * gap;
                Capsule(from + inward, to - inward, thickness + 2f * gap, background);
            }
            Capsule(from, to, thickness, colour);
        }

        /// <summary>A head over shoulders: a player or an account.</summary>
        public void PersonIcon(float cx, float cy, float size, Colour4 colour)
        {
            float thickness = Math.Max(1.6f, size * 0.1f);
            Ring(cx, cy - size * 0.2f, size * 0.22f, thickness, colour);
            Arc(cx, cy + size * 0.5f, size * 0.36f, thickness, -90f, 180f, colour);
        }

        /// <summary>A closed padlock: what is kept secret.</summary>
        public void LockIcon(float cx, float cy, float size, Colour4 colour)
        {
            float thickness = Math.Max(1.6f, size * 0.1f);
            Arc(cx, cy - size * 0.1f, size * 0.22f, thickness, -90f, 180f, colour);
            Fill(new RectangleF(cx - size * 0.36f, cy - size * 0.1f, size * 0.72f, size * 0.54f), colour, size * 0.1f);
        }

        /// <summary>A lowercase i in a ring: more is said about what stands beside it.</summary>
        public void InfoIcon(float cx, float cy, float size, Colour4 colour)
        {
            float thickness = Math.Max(1.6f, size * 0.1f);
            Ring(cx, cy, size * 0.5f, thickness, colour);
            Circle(cx, cy - size * 0.21f, thickness * 0.6f, colour);
            Capsule(new Vector2(cx, cy - size * 0.01f), new Vector2(cx, cy + size * 0.22f), thickness, colour);
        }

        /// <summary>An arrow leaving a corner: what opens outside the game.</summary>
        public void OutsideIcon(float cx, float cy, float size, Colour4 colour)
        {
            float thickness = Math.Max(1.6f, size * 0.1f), half = size * 0.38f;
            var tip = new Vector2(cx + half, cy - half);
            Capsule(new Vector2(cx - size * 0.04f, cy + size * 0.04f), tip, thickness, colour);
            Capsule(tip, new Vector2(cx + size * 0.04f, cy - half), thickness, colour);
            Capsule(tip, new Vector2(cx + half, cy - size * 0.04f), thickness, colour);
            Capsule(new Vector2(cx - half, cy - size * 0.24f), new Vector2(cx - half, cy + half), thickness, colour);
            Capsule(new Vector2(cx - half, cy + half), new Vector2(cx + size * 0.24f, cy + half), thickness, colour);
            Capsule(new Vector2(cx - half, cy - size * 0.24f), new Vector2(cx - size * 0.2f, cy - size * 0.24f), thickness, colour);
            Capsule(new Vector2(cx + size * 0.24f, cy + size * 0.2f), new Vector2(cx + size * 0.24f, cy + half), thickness, colour);
        }

        // The x of the cone's wide end, in units of the icon size from its center.
        private const float SpeakerConeBase = -0.04f;

        private void SpeakerBody(float cx, float cy, float size, Colour4 colour)
        {
            // The cone's tip lies inside the box and its sides cross the box's top and bottom edges 0.24 of the size left of the
            // icon's center. The box runs one corner radius under the cone, so its rounded corners are hidden and the two read
            // as one body with a flared end.
            float bodyRadius = Math.Max(1f, size * 0.04f);
            Fill(new RectangleF(cx - size * 0.46f, cy - size * 0.14f, size * 0.22f + bodyRadius, size * 0.28f), colour, bodyRadius);
            Triangle(
                IconPoint(cx, cy, size, -0.38f, 0f),
                IconPoint(cx, cy, size, SpeakerConeBase, -0.34f),
                IconPoint(cx, cy, size, SpeakerConeBase, 0.34f),
                colour, size * 0.03f);
        }

        private void SkipIcon(float cx, float cy, float size, Colour4 colour, float direction)
        {
            const float halfSpan = 0.36f, halfHeight = 0.37f, barWidth = 0.14f, gap = 0.05f;
            // The triangle runs from the far end of the icon to just short of the bar, which sits at the near end.
            float tip = halfSpan - barWidth - gap;
            Triangle(
                IconPoint(cx, cy, size, -halfSpan * direction, -halfHeight),
                IconPoint(cx, cy, size, tip * direction, 0f),
                IconPoint(cx, cy, size, -halfSpan * direction, halfHeight),
                colour, size * 0.06f);

            float barLeft = direction > 0f ? cx + size * (halfSpan - barWidth) : cx - size * halfSpan;
            Fill(new RectangleF(barLeft, cy - size * halfHeight, size * barWidth, size * halfHeight * 2f), colour, IconBarRadius(size));
        }

        // Rounded-rectangle drawing falls back to a plain quad below one pixel of radius, so bars keep at least that.
        private static float IconBarRadius(float size) => Math.Max(1f, size * 0.07f);

        private static Vector2 IconPoint(float cx, float cy, float size, float unitX, float unitY) =>
            new(cx + unitX * size, cy + unitY * size);
    }
}
