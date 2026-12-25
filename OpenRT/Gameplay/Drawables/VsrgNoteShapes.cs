using System;
using System.Numerics;
using OpenRT.Formats;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;

namespace OpenRT.Gameplay.Drawables
{
    /// <summary>
    /// The proportions of Mania's round, diamond and arrow notes and of the mine, and how they are drawn. The playfield and
    /// the skin editor's preview both use this. Bars have a size of their own: the lane's width by the skin's note height.
    /// </summary>
    public static class VsrgNoteShapes
    {
        // The share of its lane's width a shape spans at the default note height. A diamond covers half the area of its
        // box and an arrow less than half, so they span more than a circle to weigh about the same.
        private const float CircleShare = 0.88f;
        private const float DiamondShare = 0.92f;
        private const float ArrowShare = 0.90f;

        // How much larger than in another lane a shape may be in a wider lane, which is the scratch lane.
        private const float WideLaneGrowth = 1.15f;

        // A long note's body and end cap, as shares of its head. An arrow is half as wide at its centre, where the body
        // ends, as at its base, so its body is the narrowest.
        private const float CircleBodyShare = 0.66f;
        private const float DiamondBodyShare = 0.62f;
        private const float ArrowBodyShare = 0.46f;

        // A mine, as a share of a note of the same lane.
        private const float MineShare = 0.68f;

        // The receptor's ring, and a note's light rim and dark edge, as shares of the shape.
        private const float RingShare = 0.065f;
        private const float RimShare = 0.065f;
        private const float EdgeShare = 0.025f;

        private const float SmallestSize = 8f;
        private const float SmallestRing = 1.5f;

        private const float CircleSdf = 1f;
        private const float DiamondSdf = 6f;
        private const float TriangleUpSdf = 7f;
        private const float SquareSdf = 9f;
        private const float TriangleDownSdf = 10f;

        // The shader draws a shape within 0.46 of the quad's side from its centre.
        private const float QuadFill = 0.92f;

        // The shader's triangle reaches from its radius above the centre to 0.866 of it below, so its box sits this share
        // of its width off the quad's centre, towards its point.
        private const float ArrowCentreShift = 0.0335f;

        /// <summary>True for the shapes drawn here; false for bars.</summary>
        public static bool IsShape(string noteShape) => noteShape is "circle" or "diamond" or "arrow";

        /// <summary>
        /// The width of a tap note, and of its receptor, in a lane <paramref name="laneWidth"/> wide.
        /// <paramref name="noteHeight"/> is the skin's <c>noteHeight</c>: the default gives the shape's share of the lane,
        /// other values grow or shrink it in proportion, and it is never wider than the lane.
        /// </summary>
        /// <param name="noteShape">The skin's shape.</param>
        /// <param name="laneWidth">The lane's width in pixels.</param>
        /// <param name="normalLaneWidth">The width of a lane that is not a scratch lane.</param>
        /// <param name="noteHeight">The skin's note height, not scaled to the window.</param>
        public static float Diameter(string noteShape, float laneWidth, float normalLaneWidth, float noteHeight)
        {
            float room = MathF.Min(laneWidth, normalLaneWidth * WideLaneGrowth);
            float share = noteShape switch
            {
                "diamond" => DiamondShare,
                "arrow" => ArrowShare,
                _ => CircleShare
            };
            float wanted = room * MathF.Min(1f, share * noteHeight / (float)OrtsDefaults.VsrgNoteHeight);
            return MathF.Max(MathF.Min(room, SmallestSize), wanted);
        }

        /// <summary>The width of a long note's body and end cap for a head of this size.</summary>
        public static float BodyWidth(string noteShape, float size) => size * noteShape switch
        {
            "diamond" => DiamondBodyShare,
            "arrow" => ArrowBodyShare,
            _ => CircleBodyShare
        };

        /// <summary>The width of a mine in a lane whose notes have this size.</summary>
        public static float MineSize(float size) => size * MineShare;

        /// <summary>How thick the ring of a receptor of this size is.</summary>
        public static float RingWidth(float size) => MathF.Max(SmallestRing, size * RingShare);

        /// <summary>How wide a shape is along the horizontal line through its centre.</summary>
        public static float WidthAtCentre(string noteShape, float size) => noteShape == "arrow" ? size * 0.5f : size;

        /// <summary>The shape filled, its box centred on <paramref name="centre"/>. Arrows point the way notes travel.</summary>
        public static void Fill(VeldridRenderer renderer, string noteShape, bool upscroll, Vector2 centre, float size, Colour4 colour)
        {
            renderer.DrawShape(QuadOf(noteShape, upscroll, centre, size), colour, SdfOf(noteShape, upscroll));
        }

        /// <summary>The outline of <see cref="Fill"/>'s shape, <paramref name="width"/> pixels wide inside its edge.</summary>
        public static void Outline(VeldridRenderer renderer, string noteShape, bool upscroll, Vector2 centre, float size, float width, Colour4 colour)
        {
            Quad quad = QuadOf(noteShape, upscroll, centre, size);
            // The shader's outline reaches this share of the quad to each side of a line drawn that far inside the edge. It
            // measures a diamond along the axes, which is the square root of two times the distance across its side.
            float thickness = width * QuadFill / (2f * size) * (noteShape == "diamond" ? MathF.Sqrt(2f) : 1f);
            renderer.DrawShape(quad, colour, SdfOf(noteShape, upscroll), -Math.Clamp(thickness, 0.002f, 0.2f));
        }

        /// <summary>
        /// A tap note or a long note's head: the shape with a light rim and a thin dark edge, which keeps notes that overlap
        /// apart.
        /// </summary>
        public static void Note(VeldridRenderer renderer, string noteShape, bool upscroll, Vector2 centre, float size, Colour4 colour, float opacity)
        {
            Fill(renderer, noteShape, upscroll, centre, size, colour.MultiplyAlpha(opacity));
            Outline(renderer, noteShape, upscroll, centre, size, MathF.Max(1f, size * RimShare), Colour4.White.MultiplyAlpha(0.40f * opacity));
            Outline(renderer, noteShape, upscroll, centre, size, MathF.Max(1f, size * EdgeShare), Colour4.Black.MultiplyAlpha(0.45f * opacity));
        }

        /// <summary>
        /// The receptor of a lane of shaped notes: a ring of the note's shape and size, so that a note lands on it. Pressed,
        /// it fills with <paramref name="pressedColour"/> and its ring turns white.
        /// </summary>
        public static void Receptor(
            VeldridRenderer renderer,
            string noteShape,
            bool upscroll,
            Vector2 centre,
            float size,
            bool pressed,
            bool scratch,
            Colour4 accent,
            Colour4 idleColour,
            Colour4 pressedColour,
            Colour4 scratchColour,
            float opacity)
        {
            Colour4 fill = pressed
                ? pressedColour.MultiplyAlpha(0.85f * opacity)
                : scratch
                    ? new Colour4(scratchColour.R * 0.35f, scratchColour.G * 0.35f, scratchColour.B * 0.35f, 0.70f * opacity)
                    : idleColour.MultiplyAlpha(0.22f * opacity);
            Colour4 ring = pressed
                ? Colour4.White.MultiplyAlpha(0.95f * opacity)
                : accent.MultiplyAlpha((scratch ? 0.90f : 0.72f) * opacity);
            float width = RingWidth(size);

            Fill(renderer, noteShape, upscroll, centre, size, fill);
            Outline(renderer, noteShape, upscroll, centre, size, pressed ? width * 1.3f : width, ring);
        }

        /// <summary>
        /// A mine, <paramref name="size"/> pixels across: an eight-pointed star with a dark middle and a white cross, the
        /// same for every note shape and unlike all of them.
        /// </summary>
        public static void Mine(VeldridRenderer renderer, Vector2 centre, float size, Colour4 colour, float opacity)
        {
            Colour4 points = colour.MultiplyAlpha(0.98f * opacity);
            float square = size * 0.73f;
            renderer.DrawShape(Quad.FromRectangle(centre.X - square * 0.5f, centre.Y - square * 0.5f, square, square), points, SquareSdf);
            Fill(renderer, "diamond", false, centre, size, points);

            Colour4 dark = new Colour4(colour.R * 0.20f, colour.G * 0.16f, colour.B * 0.18f, opacity);
            Fill(renderer, "circle", false, centre, size * 0.62f, dark);

            float arm = size * 0.14f;
            float stroke = MathF.Max(1.6f, size * 0.10f);
            Colour4 cross = Colour4.White.MultiplyAlpha(0.98f * opacity);
            renderer.DrawCapsule(centre + new Vector2(-arm, -arm), centre + new Vector2(arm, arm), stroke, cross);
            renderer.DrawCapsule(centre + new Vector2(arm, -arm), centre + new Vector2(-arm, arm), stroke, cross);
        }

        private static float SdfOf(string noteShape, bool upscroll) => noteShape switch
        {
            "diamond" => DiamondSdf,
            "arrow" => upscroll ? TriangleUpSdf : TriangleDownSdf,
            _ => CircleSdf
        };

        private static Quad QuadOf(string noteShape, bool upscroll, Vector2 centre, float size)
        {
            float side = size / QuadFill;
            float shift = noteShape == "arrow" ? size * ArrowCentreShift : 0f;
            float y = centre.Y + (upscroll ? shift : -shift);
            return Quad.FromRectangle(centre.X - side * 0.5f, y - side * 0.5f, side, side);
        }
    }
}
