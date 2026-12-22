using System.Numerics;
using NUnit.Framework;
using OpenRT.Graphics;
using OpenRT.Graphics.Batches;

namespace OpenRT.Tests
{
    /// <summary>
    /// The vertex data of the arc, triangle and capsule shapes. The fragment shader is mirrored here in C# on attributes
    /// interpolated across the quad, and compared with distances worked out another way, so a mistake in the packing, in the
    /// bounds or in the shader's formulas shows up as a wrong distance.
    /// </summary>
    [TestFixture]
    public class SdfShapesTests
    {
        private static readonly Vector4 Colour = new(0.2f, 0.4f, 0.6f, 0.8f);
        private const float Tolerance = 0.02f;

        // ------------------------------------------------------------ helpers

        private static Vertex2D[] Untouched()
        {
            var vertices = new Vertex2D[4];
            Array.Fill(vertices, new Vertex2D(new Vector2(-777f, -777f), Vector2.Zero, Vector4.Zero, -1f, -1f, -1f));
            return vertices;
        }

        private static bool IsUntouched(Vertex2D[] vertices) =>
            vertices.All(v => v.ShapeType == -1f && v.ExtraParam == -1f && v.Stroke == -1f && v.Position == new Vector2(-777f, -777f));

        private static Vertex2D[] Arc(Vector2 centre, float radius, float thickness, float start, float sweep, out bool drawn)
        {
            var vertices = Untouched();
            drawn = SdfShapes.TryArc(centre, radius, thickness, start, sweep, Colour, vertices);
            return vertices;
        }

        private static Vertex2D[] Capsule(Vector2 from, Vector2 to, float thickness, out bool drawn)
        {
            var vertices = Untouched();
            drawn = SdfShapes.TryCapsule(from, to, thickness, Colour, vertices);
            return vertices;
        }

        private static Vertex2D[] Triangle(Vector2 a, Vector2 b, Vector2 c, float radius, out bool drawn)
        {
            var vertices = Untouched();
            drawn = SdfShapes.TryTriangle(a, b, c, radius, Colour, vertices);
            return vertices;
        }

        private static float Cross(Vector2 u, Vector2 v) => u.X * v.Y - u.Y * v.X;

        // A seed that is the same in every run, so a failing case can be repeated.
        private static int Seed(params float[] values)
        {
            unchecked
            {
                int seed = 17;
                foreach (float value in values) seed = seed * 31 + BitConverter.SingleToInt32Bits(value);
                return seed;
            }
        }

        private static bool InsideConvex(Vector2[] ring, Vector2 point)
        {
            bool positive = false, negative = false;
            for (int i = 0; i < ring.Length; i++)
            {
                float side = Cross(ring[(i + 1) % ring.Length] - ring[i], point - ring[i]);
                positive |= side > 1e-3f;
                negative |= side < -1e-3f;
            }
            return !(positive && negative);
        }

        private static Vector2[] Ring(Vertex2D[] vertices, int count) => vertices.Take(count).Select(v => v.Position).ToArray();

        // A point of the quad by its fractions across (s) and down (t), with the vertex attributes interpolated the way the rasterizer does.
        private static Vertex2D Bilinear(Vertex2D[] v, float s, float t)
        {
            static float Mix(float a, float b, float f) => a + (b - a) * f;
            Vector2 Mix2(Vector2 a, Vector2 b, float f) => a + (b - a) * f;
            Vertex2D Row(Vertex2D left, Vertex2D right) => new(
                Mix2(left.Position, right.Position, s), Mix2(left.TexCoords, right.TexCoords, s), Vector4.Zero,
                left.ShapeType, Mix(left.ExtraParam, right.ExtraParam, s), Mix(left.Stroke, right.Stroke, s));
            var top = Row(v[0], v[1]);
            var bottom = Row(v[3], v[2]);
            return new Vertex2D(
                Mix2(top.Position, bottom.Position, t), Mix2(top.TexCoords, bottom.TexCoords, t), Vector4.Zero,
                top.ShapeType, Mix(top.ExtraParam, bottom.ExtraParam, t), Mix(top.Stroke, bottom.Stroke, t));
        }

        private static Vertex2D Barycentric(Vertex2D[] v, float u, float w)
        {
            float a = 1f - u - w;
            return new Vertex2D(
                v[0].Position * a + v[1].Position * u + v[2].Position * w,
                v[0].TexCoords * a + v[1].TexCoords * u + v[2].TexCoords * w, Vector4.Zero, v[0].ShapeType,
                v[0].ExtraParam * a + v[1].ExtraParam * u + v[2].ExtraParam * w,
                v[0].Stroke * a + v[1].Stroke * u + v[2].Stroke * w);
        }

        private static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            float t = ab.LengthSquared() < 1e-12f ? 0f : Math.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0f, 1f);
            return (p - (a + ab * t)).Length();
        }

        // ------------------------------------------------------------ the fragment shader, mirrored

        private static float ArcSdf(Vector2 uv, float halfSweep, float halfThickness)
        {
            var sc = new Vector2(MathF.Sin(halfSweep), MathF.Cos(halfSweep));
            var q = new Vector2(MathF.Abs(uv.X), uv.Y);
            float ring = MathF.Abs(q.Length() - 1f);
            float cap = (q - sc).Length();
            float d = sc.Y * q.X > sc.X * q.Y ? cap : ring;
            return (halfSweep > 3.5f ? ring : d) - halfThickness;
        }

        private static float CapsuleSdf(Vector2 p, float halfLength, float radius) =>
            new Vector2(p.X - Math.Clamp(p.X, -halfLength, halfLength), p.Y).Length() - radius;

        private static Vector2 CornerOffset(Vector2 nj, Vector2 nk, float fj, float fk)
        {
            float c = Vector2.Dot(nj, nk);
            float k = 1f / MathF.Max(1f - c * c, 1e-6f);
            return nj * ((fj - c * fk) * k) + nk * ((fk - c * fj) * k);
        }

        private static float SegmentDistanceSq(Vector2 offsetA, Vector2 offsetB, Vector2 n, float f)
        {
            var t = new Vector2(-n.Y, n.X);
            float ua = -Vector2.Dot(offsetA, t), ub = -Vector2.Dot(offsetB, t);
            float along = MathF.Max(MathF.Max(MathF.Min(ua, ub), -MathF.Max(ua, ub)), 0f);
            return along * along + f * f;
        }

        // The normals the shader takes from the screen-space gradients of the three distances: here from the primitive's own corners.
        private static Vector2[] EdgeNormals(Vertex2D[] v)
        {
            float[] Values(int i) => new[] { Edge(v[0], i), Edge(v[1], i), Edge(v[2], i) };
            var d1 = v[1].Position - v[0].Position;
            var d2 = v[2].Position - v[0].Position;
            float det = Cross(d1, d2);
            var normals = new Vector2[3];
            for (int i = 0; i < 3; i++)
            {
                var e = Values(i);
                float g1 = e[1] - e[0], g2 = e[2] - e[0];
                var gradient = new Vector2((g1 * d2.Y - g2 * d1.Y) / det, (g2 * d1.X - g1 * d2.X) / det);
                normals[i] = Vector2.Normalize(gradient);
            }
            return normals;
        }

        private static float Edge(Vertex2D vertex, int index) => index switch
        {
            0 => vertex.TexCoords.X,
            1 => vertex.TexCoords.Y,
            _ => vertex.ExtraParam
        };

        private static float TriangleSdf(Vector3 e, float r, Vector2[] n)
        {
            var f = e - new Vector3(r);
            var o0 = CornerOffset(n[1], n[2], f.Y, f.Z);
            var o1 = CornerOffset(n[2], n[0], f.Z, f.X);
            var o2 = CornerOffset(n[0], n[1], f.X, f.Y);
            float d2 = MathF.Min(SegmentDistanceSq(o1, o2, n[0], f.X), MathF.Min(SegmentDistanceSq(o2, o0, n[1], f.Y), SegmentDistanceSq(o0, o1, n[2], f.Z)));
            bool inside = MathF.Min(f.X, MathF.Min(f.Y, f.Z)) >= 0f;
            return inside ? -MathF.Min(e.X, MathF.Min(e.Y, e.Z)) : MathF.Sqrt(d2) - r;
        }

        // ------------------------------------------------------------ angles

        [TestCase(0f, 0f)]
        [TestCase(360f, 0f)]
        [TestCase(-90f, 270f)]
        [TestCase(725f, 5f)]
        [TestCase(-720f, 0f)]
        [TestCase(-1e-9f, 0f)]
        [TestCase(float.NaN, 0f)]
        [TestCase(float.PositiveInfinity, 0f)]
        [TestCase(float.NegativeInfinity, 0f)]
        public void AnAngleIsBroughtIntoOneTurn(float degrees, float expected)
        {
            Assert.That(SdfShapes.NormalizeDegrees(degrees), Is.EqualTo(expected).Within(1e-3f));
        }

        [Test]
        public void EveryFiniteAngleLandsInZeroToBelow360()
        {
            var random = new Random(3);
            for (int i = 0; i < 5000; i++)
            {
                float degrees = (float)((random.NextDouble() - 0.5) * Math.Pow(10, random.Next(0, 8)));
                float normal = SdfShapes.NormalizeDegrees(degrees);
                Assert.That(normal, Is.GreaterThanOrEqualTo(0f).And.LessThan(360f), $"{degrees}");
            }
        }

        [TestCase(0f, 0f, -1f)]
        [TestCase(90f, 1f, 0f)]
        [TestCase(180f, 0f, 1f)]
        [TestCase(270f, -1f, 0f)]
        [TestCase(-90f, -1f, 0f)]
        public void AnAngleIsAClockFacePointingUpAtZeroAndTurningClockwise(float degrees, float x, float y)
        {
            var direction = SdfShapes.Direction(degrees);

            Assert.That(direction.X, Is.EqualTo(x).Within(1e-5f));
            Assert.That(direction.Y, Is.EqualTo(y).Within(1e-5f));
        }

        // ------------------------------------------------------------ arcs

        public static IEnumerable<TestCaseData> ArcCases()
        {
            foreach (float radius in new[] { 6f, 36f, 140f, 520f })
                foreach (float thickness in new[] { 1f, 4f, 16f, 40f })
                    foreach (float start in new[] { 0f, 45f, 200f, 359f, -90f, 725f })
                        foreach (float sweep in new[] { 10f, 45f, 90f, 135f, 180f, 270f, 359f, 360f, -60f })
                            yield return new TestCaseData(radius, thickness, start, sweep)
                                .SetName($"{{m}}(r={radius}, t={thickness}, from {start}, sweep {sweep})");
        }

        // The distance from a point to the centerline of the arc, worked out from the angle of the point.
        private static float DistanceToCentreline(Vector2 p, Vector2 centre, float radius, float start, float sweep)
        {
            if (sweep < 0f)
            {
                start += sweep;
                sweep = -sweep;
            }
            var d = p - centre;
            float angle = MathF.Atan2(d.X, -d.Y) * 180f / MathF.PI;
            float relative = SdfShapes.NormalizeDegrees(angle - start);
            if (sweep >= 360f || relative <= sweep) return MathF.Abs(d.Length() - radius);
            var first = centre + SdfShapes.Direction(start) * radius;
            var last = centre + SdfShapes.Direction(start + sweep) * radius;
            return MathF.Min((p - first).Length(), (p - last).Length());
        }

        [TestCaseSource(nameof(ArcCases))]
        public void AnArcQuadHoldsEveryPointWithinHalfAThicknessAndTheEdgeMarginOfItsCenterline(float radius, float thickness, float start, float sweep)
        {
            var centre = new Vector2(310f, -45f);
            var vertices = Arc(centre, radius, thickness, start, sweep, out bool drawn);
            Assert.That(drawn, Is.True);
            var ring = Ring(vertices, 4);
            float reach = thickness / 2f + SdfShapes.EdgeMargin * 0.995f;

            var random = new Random(Seed(radius, thickness, start, sweep));
            float span = radius + thickness / 2f + SdfShapes.EdgeMargin + 2f;
            for (int i = 0; i < 400; i++)
            {
                var p = centre + new Vector2((float)(random.NextDouble() * 2 - 1), (float)(random.NextDouble() * 2 - 1)) * span;
                if (DistanceToCentreline(p, centre, radius, start, sweep) > reach) continue;
                Assert.That(InsideConvex(ring, p), Is.True, $"{p} is within {reach} px of the arc but outside its quad");
            }
        }

        [TestCaseSource(nameof(ArcCases))]
        public void AnArcQuadIsNoLargerThanTheSquareAroundItsRing(float radius, float thickness, float start, float sweep)
        {
            var vertices = Arc(Vector2.Zero, radius, thickness, start, sweep, out _);

            float side = (vertices[1].Position - vertices[0].Position).Length();
            float height = (vertices[3].Position - vertices[0].Position).Length();
            float square = 2f * (radius + thickness / 2f + SdfShapes.EdgeMargin);
            Assert.That(side, Is.LessThanOrEqualTo(square + 1e-3f));
            Assert.That(height, Is.LessThanOrEqualTo(square + 1e-3f));
        }

        [TestCaseSource(nameof(ArcCases))]
        public void AnArcsInterpolatedVertexDataGivesTheDistanceToItsRoundedBand(float radius, float thickness, float start, float sweep)
        {
            var centre = new Vector2(-120f, 80f);
            var vertices = Arc(centre, radius, thickness, start, sweep, out _);

            var random = new Random(Seed(radius, thickness, start, sweep, 1f));
            for (int i = 0; i < 60; i++)
            {
                var sample = Bilinear(vertices, (float)random.NextDouble(), (float)random.NextDouble());
                float shader = ArcSdf(sample.TexCoords, sample.Stroke, sample.ExtraParam) * radius;
                float reference = DistanceToCentreline(sample.Position, centre, radius, start, sweep) - thickness / 2f;
                Assert.That(shader, Is.EqualTo(reference).Within(Tolerance + radius * 2e-5f), $"at {sample.Position}");
            }
        }

        [Test]
        public void AnArcCarriesTheHalfSweepInRadiansAndTheHalfThicknessInRadii()
        {
            var vertices = Arc(Vector2.Zero, 50f, 10f, 30f, 90f, out _);

            Assert.That(vertices.All(v => v.ShapeType == SdfShapes.ArcShape), Is.True);
            Assert.That(vertices.All(v => Math.Abs(v.Stroke - MathF.PI / 4f) < 1e-6f), Is.True);
            Assert.That(vertices.All(v => Math.Abs(v.ExtraParam - 0.1f) < 1e-6f), Is.True);
            Assert.That(vertices.All(v => v.Color == Colour), Is.True);
        }

        [TestCase(360f)]
        [TestCase(361f)]
        [TestCase(720f)]
        [TestCase(-360f)]
        public void ASweepOfAFullTurnOrMoreIsAFullRing(float sweep)
        {
            var vertices = Arc(Vector2.Zero, 50f, 10f, 30f, sweep, out bool drawn);

            Assert.That(drawn, Is.True);
            Assert.That(vertices.All(v => v.Stroke == SdfShapes.FullRingHalfSweep), Is.True);
            Assert.That(SdfShapes.FullRingHalfSweep, Is.GreaterThan(3.5f), "the shader reads a half sweep above 3.5 as a full ring");
            Assert.That(3.5f, Is.GreaterThan(MathF.PI));
        }

        [Test]
        public void ANegativeSweepDrawsTheArcThatEndsAtTheStart()
        {
            var backwards = Arc(new Vector2(5f, 6f), 40f, 8f, 10f, -40f, out _);
            var forwards = Arc(new Vector2(5f, 6f), 40f, 8f, -30f, 40f, out _);

            for (int i = 0; i < 4; i++)
            {
                Assert.That(Vector2.Distance(backwards[i].Position, forwards[i].Position), Is.LessThan(1e-3f));
                Assert.That(backwards[i].Stroke, Is.EqualTo(forwards[i].Stroke).Within(1e-6f));
            }
        }

        public static IEnumerable<TestCaseData> NothingArcs()
        {
            yield return new TestCaseData(40f, 8f, 0f, 0f).SetName("{m}: a sweep of 0");
            yield return new TestCaseData(40f, 8f, 90f, 0.0001f).SetName("{m}: a sweep of a ten-thousandth of a degree");
            yield return new TestCaseData(0f, 8f, 0f, 90f).SetName("{m}: a radius of 0");
            yield return new TestCaseData(-5f, 8f, 0f, 90f).SetName("{m}: a negative radius");
            yield return new TestCaseData(40f, 0f, 0f, 90f).SetName("{m}: a thickness of 0");
            yield return new TestCaseData(40f, -3f, 0f, 90f).SetName("{m}: a negative thickness");
            yield return new TestCaseData(float.NaN, 8f, 0f, 90f).SetName("{m}: a radius that is not a number");
            yield return new TestCaseData(40f, float.NaN, 0f, 90f).SetName("{m}: a thickness that is not a number");
            yield return new TestCaseData(40f, 8f, float.NaN, 90f).SetName("{m}: a start that is not a number");
            yield return new TestCaseData(40f, 8f, 0f, float.NaN).SetName("{m}: a sweep that is not a number");
            yield return new TestCaseData(40f, 8f, 0f, float.PositiveInfinity).SetName("{m}: an infinite sweep");
        }

        [TestCaseSource(nameof(NothingArcs))]
        public void AnArcThatCannotBeSeenDrawsNothingAndDoesNotThrow(float radius, float thickness, float start, float sweep)
        {
            var vertices = Untouched();
            bool drawn = true;

            Assert.DoesNotThrow(() => drawn = SdfShapes.TryArc(Vector2.Zero, radius, thickness, start, sweep, Colour, vertices));

            Assert.That(drawn, Is.False);
            Assert.That(IsUntouched(vertices), Is.True);
        }

        [Test]
        public void AnArcAtAnInfiniteCentreDrawsNothing()
        {
            var vertices = Arc(new Vector2(float.PositiveInfinity, 0f), 40f, 8f, 0f, 90f, out bool drawn);

            Assert.That(drawn, Is.False);
            Assert.That(IsUntouched(vertices), Is.True);
        }

        [Test]
        public void ArcBoundsFollowTheSweep()
        {
            var (quarterWidth, quarterBottom, quarterTop) = SdfShapes.ArcBounds(100f, 10f, 90f);
            var (halfWidth, halfBottom, _) = SdfShapes.ArcBounds(100f, 10f, 180f);
            var (fullWidth, fullBottom, fullTop) = SdfShapes.ArcBounds(100f, 10f, 360f);
            float margin = SdfShapes.EdgeMargin;

            Assert.That(quarterWidth, Is.EqualTo(100f * MathF.Sin(MathF.PI / 4f) + 5f + margin).Within(1e-3f));
            Assert.That(quarterTop, Is.EqualTo(105f + margin).Within(1e-3f));
            Assert.That(quarterBottom, Is.EqualTo(100f * MathF.Cos(MathF.PI / 4f) - 5f - margin).Within(1e-3f));
            Assert.That(halfWidth, Is.EqualTo(105f + margin).Within(1e-3f));
            Assert.That(halfBottom, Is.EqualTo(-5f - margin).Within(1e-3f));
            Assert.That(fullWidth, Is.EqualTo(105f + margin).Within(1e-3f));
            Assert.That(fullBottom, Is.EqualTo(-(105f + margin)).Within(1e-3f));
            Assert.That(fullTop, Is.EqualTo(105f + margin).Within(1e-3f));
        }

        // ------------------------------------------------------------ capsules

        public static IEnumerable<TestCaseData> CapsuleCases()
        {
            foreach (float angle in new[] { 0f, 15f, 45f, 80f, 135f, 200f, 359f })
                foreach (float length in new[] { 0.5f, 4f, 30f, 400f })
                    foreach (float thickness in new[] { 0.5f, 4f, 14f, 60f })
                        yield return new TestCaseData(angle, length, thickness)
                            .SetName($"{{m}}(angle {angle}, length {length}, thickness {thickness})");
        }

        private static (Vector2 From, Vector2 To) Segment(float angle, float length)
        {
            float radians = angle * MathF.PI / 180f;
            var along = new Vector2(MathF.Cos(radians), MathF.Sin(radians)) * (length / 2f);
            var middle = new Vector2(-33f, 71f);
            return (middle - along, middle + along);
        }

        [TestCaseSource(nameof(CapsuleCases))]
        public void ACapsuleQuadHoldsEveryPointWithinHalfAThicknessAndTheEdgeMarginOfItsSegment(float angle, float length, float thickness)
        {
            var (from, to) = Segment(angle, length);
            var vertices = Capsule(from, to, thickness, out bool drawn);
            Assert.That(drawn, Is.True);
            var ring = Ring(vertices, 4);
            float reach = thickness / 2f + SdfShapes.EdgeMargin * 0.995f;

            var random = new Random(Seed(angle, length, thickness));
            float span = length / 2f + reach + 2f;
            var middle = (from + to) / 2f;
            for (int i = 0; i < 300; i++)
            {
                var p = middle + new Vector2((float)(random.NextDouble() * 2 - 1), (float)(random.NextDouble() * 2 - 1)) * span;
                if (DistanceToSegment(p, from, to) > reach) continue;
                Assert.That(InsideConvex(ring, p), Is.True, $"{p} is within {reach} px of the segment but outside its quad");
            }
        }

        [TestCaseSource(nameof(CapsuleCases))]
        public void ACapsulesInterpolatedVertexDataGivesTheDistanceToItsRoundedBand(float angle, float length, float thickness)
        {
            var (from, to) = Segment(angle, length);
            var vertices = Capsule(from, to, thickness, out _);

            var random = new Random(Seed(angle, length, thickness, 1f));
            for (int i = 0; i < 60; i++)
            {
                var sample = Bilinear(vertices, (float)random.NextDouble(), (float)random.NextDouble());
                float shader = CapsuleSdf(sample.TexCoords, sample.ExtraParam, sample.Stroke);
                float reference = DistanceToSegment(sample.Position, from, to) - thickness / 2f;
                Assert.That(shader, Is.EqualTo(reference).Within(Tolerance), $"at {sample.Position}");
            }
        }

        [Test]
        public void ACapsuleCarriesItsHalfLengthAndItsRadius()
        {
            var vertices = Capsule(new Vector2(10f, 10f), new Vector2(10f, 50f), 12f, out _);

            Assert.That(vertices.All(v => v.ShapeType == SdfShapes.CapsuleShape), Is.True);
            Assert.That(vertices.All(v => v.ExtraParam == 20f && v.Stroke == 6f), Is.True);
        }

        public static IEnumerable<TestCaseData> NothingCapsules()
        {
            yield return new TestCaseData(new Vector2(5f, 5f), new Vector2(5f, 5f), 4f).SetName("{m}: a zero-length segment");
            yield return new TestCaseData(new Vector2(5f, 5f), new Vector2(5.001f, 5f), 4f).SetName("{m}: a segment of a thousandth of a pixel");
            yield return new TestCaseData(new Vector2(0f, 0f), new Vector2(30f, 0f), 0f).SetName("{m}: a thickness of 0");
            yield return new TestCaseData(new Vector2(0f, 0f), new Vector2(30f, 0f), -2f).SetName("{m}: a negative thickness");
            yield return new TestCaseData(new Vector2(0f, 0f), new Vector2(30f, 0f), float.NaN).SetName("{m}: a thickness that is not a number");
            yield return new TestCaseData(new Vector2(float.NaN, 0f), new Vector2(30f, 0f), 4f).SetName("{m}: a start that is not a number");
            yield return new TestCaseData(new Vector2(0f, 0f), new Vector2(float.PositiveInfinity, 0f), 4f).SetName("{m}: an infinite end");
        }

        [TestCaseSource(nameof(NothingCapsules))]
        public void ACapsuleThatCannotBeSeenDrawsNothingAndDoesNotThrow(Vector2 from, Vector2 to, float thickness)
        {
            var vertices = Untouched();
            bool drawn = true;

            Assert.DoesNotThrow(() => drawn = SdfShapes.TryCapsule(from, to, thickness, Colour, vertices));

            Assert.That(drawn, Is.False);
            Assert.That(IsUntouched(vertices), Is.True);
        }

        // ------------------------------------------------------------ triangles

        private static float SmallestCornerDegrees(Vector2 a, Vector2 b, Vector2 c)
        {
            float Corner(Vector2 at, Vector2 one, Vector2 two) =>
                MathF.Acos(Math.Clamp(Vector2.Dot(Vector2.Normalize(one - at), Vector2.Normalize(two - at)), -1f, 1f)) * 180f / MathF.PI;
            return MathF.Min(Corner(a, b, c), MathF.Min(Corner(b, c, a), Corner(c, a, b)));
        }

        private static IEnumerable<(Vector2 A, Vector2 B, Vector2 C)> Triangles()
        {
            var random = new Random(19);
            yield return (new Vector2(0f, -34f), new Vector2(-34f, 25f), new Vector2(34f, 25f));
            yield return (new Vector2(-34f, 26f), new Vector2(36f, 8f), new Vector2(-6f, -34f));
            yield return (new Vector2(0f, 0f), new Vector2(200f, 0f), new Vector2(100f, 6f));
            yield return (new Vector2(0f, 0f), new Vector2(40f, 0f), new Vector2(-60f, 14f));
            yield return (new Vector2(10f, 10f), new Vector2(11f, 40f), new Vector2(60f, 11f));
            for (int i = 0; i < 40; i++)
            {
                Vector2 Point() => new((float)(random.NextDouble() * 300 - 150), (float)(random.NextDouble() * 300 - 150));
                var (a, b, c) = (Point(), Point(), Point());
                float altitude = MathF.Abs(Cross(b - a, c - a)) / MathF.Max((b - a).Length(), MathF.Max((c - b).Length(), (a - c).Length()));
                if (altitude >= 6f && SmallestCornerDegrees(a, b, c) >= 5f) yield return (a, b, c);
            }
        }

        public static IEnumerable<TestCaseData> TriangleCases()
        {
            int index = 0;
            foreach (var (a, b, c) in Triangles())
            {
                foreach (float rounding in new[] { 0f, 4f, 12f })
                    yield return new TestCaseData(a, b, c, rounding).SetName($"{{m}}(triangle {index}, rounding {rounding})");
                index++;
            }
        }

        private static float Inradius(Vector2 a, Vector2 b, Vector2 c) =>
            MathF.Abs(Cross(b - a, c - a)) / ((b - c).Length() + (c - a).Length() + (a - b).Length());

        // The signed distance to a convex polygon given counterclockwise or clockwise: negative inside.
        private static float PolygonSdf(Vector2 p, Vector2[] corners)
        {
            float distance = float.MaxValue;
            for (int i = 0; i < corners.Length; i++)
                distance = MathF.Min(distance, DistanceToSegment(p, corners[i], corners[(i + 1) % corners.Length]));
            return InsideConvex(corners, p) ? -distance : distance;
        }

        // The triangle pulled in by r on every side: each edge's line moved inward and neighbouring lines met.
        private static Vector2[] PulledIn(Vector2 a, Vector2 b, Vector2 c, float r)
        {
            var corners = new[] { a, b, c };
            var centroid = (a + b + c) / 3f;
            var lines = new (Vector2 Point, Vector2 Direction)[3];
            for (int i = 0; i < 3; i++)
            {
                var from = corners[i];
                var to = corners[(i + 1) % 3];
                var direction = Vector2.Normalize(to - from);
                var normal = new Vector2(-direction.Y, direction.X);
                if (Vector2.Dot(normal, centroid - from) < 0f) normal = -normal;
                lines[i] = (from + normal * r, direction);
            }
            Vector2 Meet((Vector2 Point, Vector2 Direction) one, (Vector2 Point, Vector2 Direction) two)
            {
                float t = Cross(two.Point - one.Point, two.Direction) / Cross(one.Direction, two.Direction);
                return one.Point + one.Direction * t;
            }
            return new[] { Meet(lines[2], lines[0]), Meet(lines[0], lines[1]), Meet(lines[1], lines[2]) };
        }

        private static float ReferenceTriangleSdf(Vector2 p, Vector2 a, Vector2 b, Vector2 c, float radius)
        {
            if (radius <= 0f) return PolygonSdf(p, new[] { a, b, c });
            // At the largest radius the pulled-in triangle is a point, and the shape is the inscribed circle.
            if (radius >= Inradius(a, b, c) * 0.999f)
            {
                float la = (b - c).Length(), lb = (c - a).Length(), lc = (a - b).Length();
                var incentre = (a * la + b * lb + c * lc) / (la + lb + lc);
                return (p - incentre).Length() - radius;
            }
            return PolygonSdf(p, PulledIn(a, b, c, radius)) - radius;
        }

        // Points near the edges and corners of the triangle, where the shape's antialiased edge is drawn.
        private static IEnumerable<Vector2> PointsNearTheOutline(Vector2 a, Vector2 b, Vector2 c, Random random, int count)
        {
            var corners = new[] { a, b, c };
            for (int i = 0; i < count; i++)
            {
                var offset = new Vector2((float)(random.NextDouble() * 2 - 1), (float)(random.NextDouble() * 2 - 1)) * 6f;
                int edge = random.Next(3);
                if (i % 3 == 0) yield return corners[edge] + offset * 1.5f;
                else yield return Vector2.Lerp(corners[edge], corners[(edge + 1) % 3], (float)random.NextDouble()) + offset;
            }
        }

        // The vertex data the rasterizer would give a point of the primitive.
        private static Vertex2D AtPosition(Vertex2D[] v, Vector2 p)
        {
            var d1 = v[1].Position - v[0].Position;
            var d2 = v[2].Position - v[0].Position;
            float det = Cross(d1, d2);
            float u = Cross(p - v[0].Position, d2) / det;
            float w = Cross(d1, p - v[0].Position) / det;
            return Barycentric(v, u, w);
        }

        [TestCaseSource(nameof(TriangleCases))]
        public void ATriangleQuadHoldsEveryPointWithinTheEdgeMarginOfTheRoundedTriangle(Vector2 a, Vector2 b, Vector2 c, float rounding)
        {
            var vertices = Triangle(a, b, c, rounding, out bool drawn);
            Assert.That(drawn, Is.True);
            var ring = Ring(vertices, 3);
            float radius = Math.Min(rounding, Inradius(a, b, c));

            var random = new Random(Seed(a.X, a.Y, b.X, b.Y, c.X, c.Y, rounding));
            var low = Vector2.Min(a, Vector2.Min(b, c)) - new Vector2(SdfShapes.EdgeMargin + 2f);
            var high = Vector2.Max(a, Vector2.Max(b, c)) + new Vector2(SdfShapes.EdgeMargin + 2f);
            for (int i = 0; i < 500; i++)
            {
                var p = low + new Vector2((float)random.NextDouble(), (float)random.NextDouble()) * (high - low);
                if (ReferenceTriangleSdf(p, a, b, c, radius) > SdfShapes.EdgeMargin * 0.995f) continue;
                Assert.That(InsideConvex(ring, p), Is.True, $"{p} is within the edge margin of the triangle but outside its quad");
            }
        }

        [TestCaseSource(nameof(TriangleCases))]
        public void ATrianglesInterpolatedVertexDataGivesTheDistanceToItsRoundedShape(Vector2 a, Vector2 b, Vector2 c, float rounding)
        {
            var vertices = Triangle(a, b, c, rounding, out _);
            float radius = Math.Min(rounding, Inradius(a, b, c));
            var normals = EdgeNormals(vertices);

            var random = new Random(Seed(a.X, a.Y, b.X, b.Y, c.X, c.Y, rounding, 1f));
            int compared = 0;
            foreach (var p in PointsNearTheOutline(a, b, c, random, 150))
            {
                // Far from the outline a very thin triangle loses precision in the shader as well; only the antialiased edge matters.
                float reference = ReferenceTriangleSdf(p, a, b, c, radius);
                if (MathF.Abs(reference) > SdfShapes.EdgeMargin * 3f || !InsideConvex(Ring(vertices, 3), p)) continue;
                var sample = AtPosition(vertices, p);
                var e = new Vector3(sample.TexCoords.X, sample.TexCoords.Y, sample.ExtraParam);
                Assert.That(TriangleSdf(e, sample.Stroke, normals), Is.EqualTo(reference).Within(Tolerance), $"at {p}");
                compared++;
            }
            Assert.That(compared, Is.GreaterThan(3), "the samples must reach the antialiased edge");
        }

        [TestCaseSource(nameof(TriangleCases))]
        public void TheGrownCornersOfATriangleLieOnTheEdgeLinesMovedOutByTheMargin(Vector2 a, Vector2 b, Vector2 c, float rounding)
        {
            var vertices = Triangle(a, b, c, rounding, out _);

            // The grown corners lie on the lines of the original edges moved out by the margin.
            foreach (var corner in vertices.Take(3))
            {
                float nearest = new[] { corner.TexCoords.X, corner.TexCoords.Y, corner.ExtraParam }.Min();
                Assert.That(nearest, Is.EqualTo(-SdfShapes.EdgeMargin).Within(0.05f));
            }
        }

        [Test]
        public void ATriangleCarriesItsEdgeDistancesAndItsRadiusAndRepeatsItsLastCorner()
        {
            var vertices = Triangle(new Vector2(0f, 0f), new Vector2(100f, 0f), new Vector2(0f, 100f), 5f, out _);

            Assert.That(vertices.All(v => v.ShapeType == SdfShapes.TriangleShape && v.Stroke == 5f && v.Color == Colour), Is.True);
            Assert.That(vertices[3].Position, Is.EqualTo(vertices[2].Position));
            Assert.That(vertices[3].TexCoords, Is.EqualTo(vertices[2].TexCoords));
            Assert.That(vertices[3].ExtraParam, Is.EqualTo(vertices[2].ExtraParam));
        }

        [Test]
        public void ARadiusLargerThanTheInscribedCircleIsHeldToIt()
        {
            var a = new Vector2(0f, 0f);
            var b = new Vector2(30f, 0f);
            var c = new Vector2(0f, 40f);

            var vertices = Triangle(a, b, c, 500f, out _);

            Assert.That(vertices[0].Stroke, Is.EqualTo(Inradius(a, b, c)).Within(1e-4f));
            Assert.That(Inradius(a, b, c), Is.EqualTo(10f).Within(1e-4f));
        }

        [Test]
        public void AnInfiniteRadiusIsHeldToTheInscribedCircle()
        {
            var a = new Vector2(0f, 0f);
            var b = new Vector2(30f, 0f);
            var c = new Vector2(0f, 40f);

            var vertices = Triangle(a, b, c, float.PositiveInfinity, out bool drawn);

            Assert.That(drawn, Is.True);
            Assert.That(vertices[0].Stroke, Is.EqualTo(Inradius(a, b, c)).Within(1e-4f));
        }

        [TestCase(-4f)]
        [TestCase(float.NegativeInfinity)]
        [TestCase(float.NaN)]
        public void ARadiusThatIsNegativeOrNotANumberLeavesTheCornersSharp(float radius)
        {
            var vertices = Triangle(new Vector2(0f, 0f), new Vector2(50f, 0f), new Vector2(0f, 50f), radius, out bool drawn);

            Assert.That(drawn, Is.True);
            Assert.That(vertices.All(v => v.Stroke == 0f), Is.True);
        }

        [Test]
        public void ATriangleGivenClockwiseDrawsTheSameShapeAsCounterclockwise()
        {
            var a = new Vector2(3f, 4f);
            var b = new Vector2(80f, 20f);
            var c = new Vector2(30f, 90f);

            var backward = Triangle(a, c, b, 6f, out _);
            var normals = EdgeNormals(backward);

            var random = new Random(4);
            for (int i = 0; i < 40; i++)
            {
                float u = (float)random.NextDouble() * 0.5f, w = (float)random.NextDouble() * 0.5f;
                var sample = Barycentric(backward, u, w);
                var e = new Vector3(sample.TexCoords.X, sample.TexCoords.Y, sample.ExtraParam);
                Assert.That(TriangleSdf(e, sample.Stroke, normals), Is.EqualTo(ReferenceTriangleSdf(sample.Position, a, b, c, 6f)).Within(Tolerance));
            }
        }

        public static IEnumerable<TestCaseData> NothingTriangles()
        {
            yield return new TestCaseData(new Vector2(0f, 0f), new Vector2(10f, 10f), new Vector2(20f, 20f)).SetName("{m}: three points in a line");
            yield return new TestCaseData(new Vector2(5f, 5f), new Vector2(5f, 5f), new Vector2(5f, 5f)).SetName("{m}: one point three times");
            yield return new TestCaseData(new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(30f, 0f)).SetName("{m}: two equal points");
            yield return new TestCaseData(new Vector2(0f, 0f), new Vector2(1000f, 0f), new Vector2(500f, 0.1f)).SetName("{m}: a sliver under a quarter of a pixel tall");
            yield return new TestCaseData(new Vector2(0f, 0f), new Vector2(30f, 0f), new Vector2(float.NaN, 20f)).SetName("{m}: a corner that is not a number");
            yield return new TestCaseData(new Vector2(0f, 0f), new Vector2(30f, 0f), new Vector2(0f, float.PositiveInfinity)).SetName("{m}: an infinite corner");
        }

        [TestCaseSource(nameof(NothingTriangles))]
        public void ATriangleThatCannotBeSeenDrawsNothingAndDoesNotThrow(Vector2 a, Vector2 b, Vector2 c)
        {
            var vertices = Untouched();
            bool drawn = true;

            Assert.DoesNotThrow(() => drawn = SdfShapes.TryTriangle(a, b, c, 4f, Colour, vertices));

            Assert.That(drawn, Is.False);
            Assert.That(IsUntouched(vertices), Is.True);
        }

        [Test]
        public void ATriangleJustTallEnoughAndBluntEnoughIsDrawnWithNoCornerFarFromTheShape()
        {
            var vertices = Triangle(new Vector2(0f, 0f), new Vector2(100f, 0f), new Vector2(50f, 6f), 0f, out bool drawn);

            Assert.That(drawn, Is.True);
            float reach = SdfShapes.EdgeMargin * SdfShapes.MaximumCornerMiter + 100f;
            Assert.That(vertices.All(v => MathF.Abs(v.Position.X) < reach && MathF.Abs(v.Position.Y) < reach), Is.True);
        }

        [Test]
        public void ACornerSharperThanTheMiterLimitDrawsNothingWhateverTheAltitude()
        {
            var vertices = Untouched();

            bool drawn = SdfShapes.TryTriangle(new Vector2(0f, 0f), new Vector2(100f, 0f), new Vector2(50f, 0.6f), 0f, Colour, vertices);

            Assert.That(drawn, Is.False);
            Assert.That(IsUntouched(vertices), Is.True);
        }

        // ------------------------------------------------------------ all shapes

        [Test]
        public void EveryBuilderRefusesAnArrayWithoutRoomForFourVertices()
        {
            var tooSmall = new Vertex2D[3];

            Assert.Throws<ArgumentException>(() => SdfShapes.TryArc(Vector2.Zero, 10f, 2f, 0f, 90f, Colour, tooSmall));
            Assert.Throws<ArgumentException>(() => SdfShapes.TryCapsule(Vector2.Zero, new Vector2(9f, 0f), 2f, Colour, tooSmall));
            Assert.Throws<ArgumentException>(() => SdfShapes.TryTriangle(Vector2.Zero, new Vector2(9f, 0f), new Vector2(0f, 9f), 0f, Colour, tooSmall));
        }

        [Test]
        public void TheNewShapeTypesFollowTheExistingOnesWithoutChangingThem()
        {
            Assert.That(SdfShapes.ArcShape, Is.EqualTo(12f));
            Assert.That(SdfShapes.TriangleShape, Is.EqualTo(13f));
            Assert.That(SdfShapes.CapsuleShape, Is.EqualTo(14f));
        }
    }
}
