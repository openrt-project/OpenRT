using System;
using System.Numerics;
using OpenRT.Graphics.Batches;

namespace OpenRT.Graphics
{
    /// <summary>
    /// Vertex data for the antialiased arc, triangle and capsule shapes. The shapes reuse the vertex format of every other
    /// quad: for these shape types the fragment shader reads <see cref="Vertex2D.TexCoords"/> as shape data instead of
    /// texture coordinates (the texture is the one white pixel), so no vertex gets any larger.
    /// <list type="bullet">
    /// <item>Arc: an oriented rectangle whose frame has the arc's middle pointing along local +y. TexCoords is the local
    /// position in units of the centerline radius, ExtraParam the half thickness in the same units, Stroke the half sweep
    /// in radians (<see cref="FullRingHalfSweep"/> for a full ring).</item>
    /// <item>Capsule: an oriented rectangle along the segment. TexCoords is the local position in pixels, ExtraParam the
    /// half length of the straight part, Stroke the radius of the ends.</item>
    /// <item>Triangle: the three corners of the triangle grown by <see cref="EdgeMargin"/>, drawn as one real triangle.
    /// TexCoords.x, TexCoords.y and ExtraParam are the distances in pixels to the three edge lines (positive inside), which
    /// the rasterizer interpolates exactly; Stroke is the corner radius. The shader recovers each edge's direction from the
    /// screen-space gradient of its distance.</item>
    /// </list>
    /// All builders fill four vertices in the order top left, top right, bottom right, bottom left of
    /// <see cref="QuadBatch"/>, and return false, leaving the vertices untouched, for input that draws nothing.
    /// </summary>
    public static class SdfShapes
    {
        public const float ArcShape = 12f;
        public const float TriangleShape = 13f;
        public const float CapsuleShape = 14f;

        /// <summary>Extra pixels around a shape, on the 1920x1080 canvas, that its antialiased edge fades out in.</summary>
        public const float EdgeMargin = 2f;

        /// <summary>The half sweep an arc carries to mean a full ring; above any real half sweep, which is at most pi.</summary>
        public const float FullRingHalfSweep = 4f;

        /// <summary>Segments shorter than this, and arcs with a radius below it, are not drawn.</summary>
        public const float MinimumExtent = 0.01f;

        /// <summary>A triangle whose shortest altitude is below this is less than a quarter pixel across and is not drawn.</summary>
        public const float MinimumTriangleAltitude = 0.25f;

        /// <summary>
        /// A triangle corner whose grown point would lie more than this many edge margins from the corner (a corner sharper than
        /// about 3 degrees) is not drawn: the quad would span the screen for a shape too thin to see.
        /// </summary>
        public const float MaximumCornerMiter = 40f;

        private const float DegreesToRadians = MathF.PI / 180f;

        /// <summary>The angle in degrees brought into [0, 360); non-finite angles become 0.</summary>
        public static float NormalizeDegrees(float degrees)
        {
            if (!float.IsFinite(degrees)) return 0f;
            float wrapped = degrees % 360f;
            if (wrapped < 0f) wrapped += 360f;
            // A tiny negative angle rounds up to exactly 360 when 360 is added to it.
            return wrapped >= 360f ? 0f : wrapped;
        }

        /// <summary>
        /// The unit direction of a clock-face angle on screen: 0 degrees points up, 90 right, 180 down, so angles grow clockwise.
        /// </summary>
        public static Vector2 Direction(float degrees)
        {
            float radians = NormalizeDegrees(degrees) * DegreesToRadians;
            return new Vector2(MathF.Sin(radians), -MathF.Cos(radians));
        }

        /// <summary>
        /// A ring segment around <paramref name="centre"/>: <paramref name="radius"/> is the centerline, <paramref name="thickness"/>
        /// the width across it, and both ends are round. It starts at the clock-face angle <paramref name="startDegrees"/> (see
        /// <see cref="Direction"/>) and runs clockwise for <paramref name="sweepDegrees"/>; a negative sweep runs the other way
        /// from the same start. A sweep of 360 or more is a full ring; a sweep of 0 draws nothing.
        /// </summary>
        public static bool TryArc(Vector2 centre, float radius, float thickness, float startDegrees, float sweepDegrees, Vector4 colour, Span<Vertex2D> vertices)
        {
            RequireFour(vertices);
            if (!IsFinite(centre) || !float.IsFinite(radius) || !float.IsFinite(thickness) || !float.IsFinite(startDegrees) || !float.IsFinite(sweepDegrees))
                return false;
            if (radius < MinimumExtent || thickness <= 0f) return false;

            float sweep = MathF.Min(MathF.Abs(sweepDegrees), 360f);
            if (sweep < MinimumExtent) return false;
            float start = sweepDegrees < 0f ? startDegrees - sweep : startDegrees;

            float halfSweep = sweep * 0.5f * DegreesToRadians;
            float middle = NormalizeDegrees(start + sweep * 0.5f) * DegreesToRadians;
            var up = new Vector2(MathF.Sin(middle), -MathF.Cos(middle));
            var right = new Vector2(MathF.Cos(middle), MathF.Sin(middle));

            float halfThickness = thickness * 0.5f;
            var (halfWidth, bottom, top) = ArcBounds(radius, thickness, sweep);

            float full = sweep >= 360f ? FullRingHalfSweep : halfSweep;
            float unit = 1f / radius;
            float extra = halfThickness * unit;
            Vertex2D Corner(float x, float y) =>
                new(centre + right * x + up * y, new Vector2(x * unit, y * unit), colour, ArcShape, extra, full);

            vertices[0] = Corner(-halfWidth, top);
            vertices[1] = Corner(halfWidth, top);
            vertices[2] = Corner(halfWidth, bottom);
            vertices[3] = Corner(-halfWidth, bottom);
            return true;
        }

        /// <summary>
        /// The half width and the lowest and highest local y of the rectangle that holds an arc and its antialiased edge, in the
        /// frame whose +y points at the middle of the arc. A sweep of 180 or more spans the whole ring sideways.
        /// </summary>
        public static (float HalfWidth, float Bottom, float Top) ArcBounds(float radius, float thickness, float sweepDegrees)
        {
            float halfThickness = thickness * 0.5f;
            float halfSweep = Math.Clamp(sweepDegrees, 0f, 360f) * 0.5f * DegreesToRadians;
            float halfWidth = radius * MathF.Sin(MathF.Min(halfSweep, MathF.PI / 2f)) + halfThickness + EdgeMargin;
            float top = radius + halfThickness + EdgeMargin;
            float bottom = radius * MathF.Cos(halfSweep) - halfThickness - EdgeMargin;
            return (halfWidth, bottom, top);
        }

        /// <summary>
        /// A straight segment from <paramref name="from"/> to <paramref name="to"/>, <paramref name="thickness"/> wide, with round
        /// ends that reach half a thickness beyond the two points. A zero-length segment draws nothing.
        /// </summary>
        public static bool TryCapsule(Vector2 from, Vector2 to, float thickness, Vector4 colour, Span<Vertex2D> vertices)
        {
            RequireFour(vertices);
            if (!IsFinite(from) || !IsFinite(to) || !float.IsFinite(thickness) || thickness <= 0f) return false;

            Vector2 along = to - from;
            float length = along.Length();
            if (!float.IsFinite(length) || length < MinimumExtent) return false;

            var right = along / length;
            var down = new Vector2(-right.Y, right.X);
            var middle = (from + to) * 0.5f;
            float halfLength = length * 0.5f;
            float radius = thickness * 0.5f;
            float halfWidth = halfLength + radius + EdgeMargin;
            float halfHeight = radius + EdgeMargin;
            Vertex2D Corner(float x, float y) =>
                new(middle + right * x + down * y, new Vector2(x, y), colour, CapsuleShape, halfLength, radius);

            vertices[0] = Corner(-halfWidth, -halfHeight);
            vertices[1] = Corner(halfWidth, -halfHeight);
            vertices[2] = Corner(halfWidth, halfHeight);
            vertices[3] = Corner(-halfWidth, halfHeight);
            return true;
        }

        /// <summary>
        /// A filled triangle through three points, with corners rounded by <paramref name="cornerRadius"/> (kept within the
        /// largest circle that fits inside the triangle). Collinear points, slivers thinner than
        /// <see cref="MinimumTriangleAltitude"/> and corners sharper than <see cref="MaximumCornerMiter"/> allows draw nothing.
        /// </summary>
        public static bool TryTriangle(Vector2 a, Vector2 b, Vector2 c, float cornerRadius, Vector4 colour, Span<Vertex2D> vertices)
        {
            RequireFour(vertices);
            if (!IsFinite(a) || !IsFinite(b) || !IsFinite(c)) return false;

            float twiceArea = MathF.Abs(Cross(b - a, c - a));
            float lengthA = (c - b).Length(), lengthB = (a - c).Length(), lengthC = (b - a).Length();
            float longest = MathF.Max(lengthA, MathF.Max(lengthB, lengthC));
            if (!float.IsFinite(twiceArea) || longest < MinimumExtent || twiceArea / longest < MinimumTriangleAltitude) return false;

            // Edge i is opposite corner i; its normal points into the triangle.
            var n0 = InwardNormal(b, c, a);
            var n1 = InwardNormal(c, a, b);
            var n2 = InwardNormal(a, b, c);

            // The grown corner lies EdgeMargin * sqrt(2 / (1 + dot)) from the corner, where dot is the dot product of the two inward normals.
            float smallestDot = 2f / (MaximumCornerMiter * MaximumCornerMiter) - 1f;
            if (Vector2.Dot(n1, n2) < smallestDot || Vector2.Dot(n2, n0) < smallestDot || Vector2.Dot(n0, n1) < smallestDot) return false;

            float inradius = twiceArea / (lengthA + lengthB + lengthC);
            float radius = float.IsNaN(cornerRadius) ? 0f : Math.Clamp(cornerRadius, 0f, inradius);

            // Moving two edges out by the margin puts their corner back along the bisector.
            Vector2 Grown(Vector2 corner, Vector2 first, Vector2 second) =>
                corner - (first + second) * (EdgeMargin / (1f + Vector2.Dot(first, second)));

            Vertex2D Corner(Vector2 position)
            {
                float e0 = Vector2.Dot(n0, position - b);
                float e1 = Vector2.Dot(n1, position - c);
                float e2 = Vector2.Dot(n2, position - a);
                return new Vertex2D(position, new Vector2(e0, e1), colour, TriangleShape, e2, radius);
            }

            vertices[0] = Corner(Grown(a, n1, n2));
            vertices[1] = Corner(Grown(b, n2, n0));
            vertices[2] = Corner(Grown(c, n0, n1));
            // The quad's second half is the degenerate triangle (2, 3, 0): repeating corner 2 gives it no area.
            vertices[3] = vertices[2];
            return true;
        }

        private static Vector2 InwardNormal(Vector2 from, Vector2 to, Vector2 opposite)
        {
            var direction = Vector2.Normalize(to - from);
            var normal = new Vector2(-direction.Y, direction.X);
            return Vector2.Dot(normal, opposite - from) >= 0f ? normal : -normal;
        }

        private static float Cross(Vector2 u, Vector2 v) => u.X * v.Y - u.Y * v.X;

        private static bool IsFinite(Vector2 v) => float.IsFinite(v.X) && float.IsFinite(v.Y);

        private static void RequireFour(Span<Vertex2D> vertices)
        {
            if (vertices.Length < 4) throw new ArgumentException("A shape needs room for four vertices.", nameof(vertices));
        }
    }
}
