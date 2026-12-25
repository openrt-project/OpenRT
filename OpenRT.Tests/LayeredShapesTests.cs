using System.Numerics;
using NUnit.Framework;
using OpenRT.Graphics;
using OpenRT.Graphics.Batches;

namespace OpenRT.Tests
{
    /// <summary>
    /// The vertex data of the shapes drawn in layers. The fragment shader's reading of it is mirrored here in C#, so a
    /// mistake in the packing or in the turning shows up without a graphics device.
    /// </summary>
    [TestFixture]
    public class LayeredShapesTests
    {
        private static readonly Vector4 Fill = new(0.2f, 0.4f, 0.6f, 0.8f);
        private static readonly Vector2 Centre = new(300.25f, 180.75f);

        private static (int Kind, int Measure) Read(float shapeType)
        {
            int code = (int)shapeType;
            return (code % 16, code / 16);
        }

        private static Vertex2D[] Corners(in LayeredQuad quad) => new[] { quad[0], quad[1], quad[2], quad[3] };

        private static Vector4 Unpack(float redGreen, float blueAlpha)
        {
            float a = MathF.Floor(redGreen + 0.5f);
            float b = MathF.Floor(blueAlpha + 0.5f);
            return new Vector4(MathF.Floor(a / 256f), a % 256f, MathF.Floor(b / 256f), b % 256f) / 255f;
        }

        // Where on the screen a place of the texture square lies: the quad's two sides are straight in both.
        private static Vector2 OnScreen(Vertex2D[] v, Vector2 place)
        {
            var across = v[1].TexCoords - v[0].TexCoords;
            var down = v[3].TexCoords - v[0].TexCoords;
            var from = place - v[0].TexCoords;
            float determinant = across.X * down.Y - across.Y * down.X;
            float s = (from.X * down.Y - from.Y * down.X) / determinant;
            float t = (across.X * from.Y - across.Y * from.X) / determinant;
            return v[0].Position + (v[1].Position - v[0].Position) * s + (v[3].Position - v[0].Position) * t;
        }

        [TestCase(LayeredForm.Circle)]
        [TestCase(LayeredForm.Diamond)]
        [TestCase(LayeredForm.Arrow)]
        [TestCase(LayeredForm.HoledDisc)]
        [TestCase(LayeredForm.HoledDiamond)]
        public void TheShapeTypeHoldsTheKindAndOneThickness(LayeredForm form)
        {
            Assert.That(LayeredShapes.TryNote(Centre, 100f, form, 0, Fill, 4f, 2.2f, 0.5f, out var note));
            Assert.That(LayeredShapes.TryRinged(Centre, 100f, form, 0, Fill, Fill, 6f, out var ringed));

            var (noteKind, edge) = Read(note[0].ShapeType);
            var (ringedKind, outline) = Read(ringed[0].ShapeType);
            Assert.That(noteKind, Is.EqualTo((int)form));
            Assert.That(ringedKind, Is.EqualTo(LayeredShapes.RingedKind + (int)form));
            Assert.That(edge / LayeredShapes.ThicknessSteps, Is.EqualTo(LayeredShapes.Thickness(form, 100f, 2.2f)).Within(1e-5f));
            Assert.That(outline / LayeredShapes.ThicknessSteps, Is.EqualTo(LayeredShapes.Thickness(form, 100f, 6f)).Within(1e-5f));
            Assert.That(note[0].ExtraParam, Is.EqualTo(LayeredShapes.Thickness(form, 100f, 4f)));
            Assert.That(note[0].Stroke, Is.EqualTo(0.5f));
        }

        [Test]
        public void TheThicknessStaysWithinWhatTheShaderDraws()
        {
            Assert.That(LayeredShapes.Thickness(LayeredForm.Circle, 100f, 0f), Is.EqualTo(0.002f));
            Assert.That(LayeredShapes.Thickness(LayeredForm.Circle, 8f, 40f), Is.EqualTo(0.2f));
            Assert.That(
                LayeredShapes.Thickness(LayeredForm.Diamond, 100f, 6f),
                Is.EqualTo(LayeredShapes.Thickness(LayeredForm.Circle, 100f, 6f) * MathF.Sqrt(2f)).Within(1e-6f));
        }

        [Test]
        public void ASecondColourComesBackToTheNearestStepOf255()
        {
            var random = new Random(7);
            for (int i = 0; i < 20000; i++)
            {
                var colour = new Vector4(random.NextSingle(), random.NextSingle(), random.NextSingle(), random.NextSingle());
                var (redGreen, blueAlpha) = LayeredShapes.Pack(colour);

                // Interpolation across the quad may move a constant by a small share of itself.
                Vector4 read = Unpack(redGreen * 1.000002f, blueAlpha * 0.999998f);

                Assert.That(Vector4.Abs(read - colour).Length(), Is.LessThanOrEqualTo(1f / 255f), $"{colour}");
            }

            Assert.That(Unpack(LayeredShapes.Pack(Vector4.One).RedGreen, LayeredShapes.Pack(Vector4.One).BlueAlpha), Is.EqualTo(Vector4.One));
            var (low, high) = LayeredShapes.Pack(new Vector4(-1f, 2f, -0.5f, 1.5f));
            Assert.That(Unpack(low, high), Is.EqualTo(new Vector4(0f, 1f, 0f, 1f)));
        }

        // The upright form points up, so its top in the texture square is where the turned form points.
        [TestCase(0, 0f, -1f)]
        [TestCase(1, 1f, 0f)]
        [TestCase(2, 0f, 1f)]
        [TestCase(3, -1f, 0f)]
        [TestCase(5, 1f, 0f)]
        public void TheFormTurnsClockwiseByQuarters(int quarterTurns, float x, float y)
        {
            Assert.That(LayeredShapes.TryNote(Centre, 92f, LayeredForm.Arrow, quarterTurns, Fill, 4f, 2f, 1f, out var quad));

            Vector2 tip = OnScreen(Corners(quad), new Vector2(0.5f, 0.1f)) - Centre;

            Assert.That(tip.X, Is.EqualTo(x * 40f).Within(1e-3f));
            Assert.That(tip.Y, Is.EqualTo(y * 40f).Within(1e-3f));
        }

        private static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            float t = Math.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0f, 1f);
            return (p - (a + ab * t)).Length();
        }

        // The fragment shader's distance functions, in units of the texture square.
        private static float Distance(LayeredForm form, Vector2 p, float r)
        {
            switch (form)
            {
                case LayeredForm.Diamond:
                    return (MathF.Abs(p.X) + MathF.Abs(p.Y) - r) / MathF.Sqrt(2f);
                case LayeredForm.Arrow:
                    float c = r * 0.34f;
                    var half = new Vector2(MathF.Abs(p.X), p.Y);
                    var tip = new Vector2(0f, c - r);
                    return MathF.Min(
                        DistanceToSegment(half, tip, new Vector2(r - c, 0f)),
                        DistanceToSegment(half, tip, new Vector2(0f, r - c))) - c;
                case LayeredForm.HoledDiamond:
                    float corner = r * 0.24f;
                    float halfSide = (r + corner * 0.41421356f) * 0.70710678f;
                    var q = new Vector2(MathF.Abs(p.X + p.Y), MathF.Abs(p.Y - p.X)) * 0.70710678f - new Vector2(halfSide - corner);
                    return Vector2.Max(q, Vector2.Zero).Length() + MathF.Min(MathF.Max(q.X, q.Y), 0f) - corner;
                default:
                    return p.Length() - r;
            }
        }

        private static bool Holds(Vertex2D[] quad, Vector2 point)
        {
            for (int i = 0; i < 4; i++)
            {
                var side = quad[(i + 1) % 4].Position - quad[i].Position;
                var to = point - quad[i].Position;
                if (side.X * to.Y - side.Y * to.X < -1e-3f) return false;
            }
            return true;
        }

        [Test]
        public void TheQuadHoldsTheShapeAndItsSoftEdge(
            [Values] LayeredForm form, [Values(0, 1, 2, 3)] int quarterTurns, [Values(20f, 47.5f, 141.6f)] float size)
        {
            Assert.That(LayeredShapes.TryNote(Centre, size, form, quarterTurns, Fill, 1f, 1f, 1f, out var quad));
            Vertex2D[] vertices = Corners(quad);
            float perUnit = LayeredShapes.DiameterShare / size;
            int inside = 0;

            // The shader shades a pixel up to half a pixel outside the edge; three quarters are asked for here.
            for (float y = -size * 0.6f; y <= size * 0.6f; y += 0.25f)
            {
                for (float x = -size * 0.6f; x <= size * 0.6f; x += 0.25f)
                {
                    var screen = new Vector2(x, y);
                    Vector2 local = quarterTurns switch
                    {
                        1 => new Vector2(y, -x),
                        2 => new Vector2(-x, -y),
                        3 => new Vector2(-y, x),
                        _ => screen
                    };
                    if (Distance(form, local * perUnit, LayeredShapes.DiameterShare * 0.5f) > 0.75f * perUnit) continue;

                    inside++;
                    if (!Holds(vertices, Centre + screen)) Assert.Fail($"{form} turned {quarterTurns}, {size}: {screen} is cut off");
                }
            }

            Assert.That(inside, Is.GreaterThan(0));
        }

        [TestCase(LayeredForm.Diamond, 0.6f)]
        [TestCase(LayeredForm.Arrow, 0.75f)]
        [TestCase(LayeredForm.HoledDiamond, 0.7f)]
        [TestCase(LayeredForm.Circle, 1.1f)]
        [TestCase(LayeredForm.HoledDisc, 1.1f)]
        public void AQuadIsNotMuchLargerThanItsShape(LayeredForm form, float share)
        {
            Assert.That(LayeredShapes.TryNote(Centre, 140f, form, 0, Fill, 1f, 1f, 1f, out var quad));
            Vertex2D[] vertices = Corners(quad);

            var first = vertices[2].Position - vertices[0].Position;
            var second = vertices[3].Position - vertices[1].Position;
            float area = MathF.Abs(first.X * second.Y - first.Y * second.X) * 0.5f;

            // Against the square of the shape's diameter.
            Assert.That(area / (140f * 140f), Is.LessThan(share));
        }

        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(0f)]
        [TestCase(-4f)]
        public void NothingIsDrawnWithoutASize(float size)
        {
            Assert.That(LayeredShapes.TryNote(Centre, size, LayeredForm.Circle, 0, Fill, 1f, 1f, 1f, out var note), Is.False);
            Assert.That(LayeredShapes.TryRinged(Centre, size, LayeredForm.Circle, 0, Fill, Fill, 1f, out var ringed), Is.False);
            Assert.That(LayeredShapes.TryMine(Centre, size, Fill, 2f, 1f, out var mine), Is.False);
            Assert.That(LayeredShapes.TryBordered(new RectangleF(0f, 0f, size, 10f), Fill, Fill, 1f, out var bordered), Is.False);
            foreach (var quad in new[] { note, ringed, mine, bordered })
                Assert.That(Corners(quad), Is.All.EqualTo(default(Vertex2D)));
        }

        [Test]
        public void ABorderIsAShareOfTheWidthAndNeverMoreThanHalf()
        {
            Assert.That(LayeredShapes.TryBordered(new RectangleF(10f, 20f, 80f, 40f), Fill, Fill, 2f, out var wide));
            var (kind, border) = Read(wide[0].ShapeType);
            Assert.That(kind, Is.EqualTo(LayeredShapes.BorderedKind));
            Assert.That(border / LayeredShapes.BorderSteps, Is.EqualTo(2f / 80f).Within(1e-4f));
            Assert.That(wide[2].Position, Is.EqualTo(new Vector2(90f, 60f)));
            Assert.That(wide[2].TexCoords, Is.EqualTo(Vector2.One));

            Assert.That(LayeredShapes.TryBordered(new RectangleF(10f, 20f, 3f, 40f), Fill, Fill, 2f, out var narrow));
            Assert.That(Read(narrow[0].ShapeType).Measure / LayeredShapes.BorderSteps, Is.EqualTo(0.5f));
        }
    }
}
