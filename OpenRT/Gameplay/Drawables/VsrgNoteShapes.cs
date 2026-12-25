using System;
using System.Numerics;
using OpenRT.Formats;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;

namespace OpenRT.Gameplay.Drawables
{
    /// <summary>What a lane's notes and receptor look like when they are not bars.</summary>
    public enum VsrgNoteForm
    {
        Circle,
        Diamond,
        ArrowLeft,
        ArrowDown,
        ArrowUp,
        ArrowRight,

        /// <summary>The middle lane of an arrow skin: a rounded diamond with a hole.</summary>
        ArrowMiddle,

        /// <summary>A scratch lane of an arrow skin: a disc with a hole.</summary>
        ArrowDisc
    }

    /// <summary>
    /// The proportions of Mania's circle, diamond and arrow notes and of the mine, and how they are drawn. The playfield and
    /// the skin editor's preview both use this. Bars have a size of their own: the lane's width by the skin's note height.
    /// </summary>
    public static class VsrgNoteShapes
    {
        // The share of its lane's width a shape spans at the default note height. A diamond covers half the area of its
        // box and an arrow less than half, so they span more than a circle to weigh about the same.
        private const float CircleShare = 0.93f;
        private const float DiamondShare = 0.95f;
        private const float ArrowShare = 0.95f;

        // How much larger than in another lane a shape may be in a wider lane, which is the scratch lane.
        private const float WideLaneGrowth = 1.15f;

        // A long note's body, as a share of its head, and the height of its point as a share of the body's width.
        private const float BodyShare = 0.84f;
        private const float ArrowPointShare = 0.36f;
        private const float DiamondPointShare = 0.5f;

        // The hole of the arrow skin's middle and scratch notes, as a share of the note.
        private const float HoleShare = 0.3f;

        // A mine, as a share of a note of the same lane.
        private const float MineShare = 0.68f;

        // The receptor's ring, and a note's light rim and dark edge, as shares of the shape.
        private const float RingShare = 0.06f;
        private const float RimShare = 0.04f;
        private const float EdgeShare = 0.022f;

        private const float SmallestSize = 8f;
        private const float SmallestRing = 1.5f;

        // Shapes of the shader (ShaderSources).
        private const float CircleSdf = 1f;
        private const float DiamondSdf = 6f;
        private const float SquareSdf = 9f;
        private const float ArrowSdf = 15f;
        private const float RoundDiamondSdf = 16f;

        // The shader draws a shape within 0.46 of the quad's side from its centre.
        private const float QuadFill = 0.92f;

        /// <summary>True for the shapes drawn here; false for bars.</summary>
        public static bool IsShape(string noteShape) => noteShape is "circle" or "diamond" or "arrow";

        /// <summary>The form of the notes of a lane under the skin's shape.</summary>
        /// <param name="noteShape">The skin's shape.</param>
        /// <param name="scratch">Whether it is a scratch lane.</param>
        /// <param name="position">The lane's place from the left among the lanes that are not scratch lanes.</param>
        /// <param name="lanes">How many lanes are not scratch lanes.</param>
        public static VsrgNoteForm FormOf(string noteShape, bool scratch, int position, int lanes) => noteShape switch
        {
            "diamond" => VsrgNoteForm.Diamond,
            "arrow" => scratch ? VsrgNoteForm.ArrowDisc : ArrowAt(position, lanes),
            _ => VsrgNoteForm.Circle
        };

        /// <summary>
        /// Which way the arrow of a lane points. The direction belongs to the lane's place, whatever the scroll direction
        /// and wherever a chart's notes are moved. Up to seven lanes have a set of their own; more repeat the set of half
        /// of them, around a middle lane when their number is odd.
        /// </summary>
        /// <param name="position">The lane's place from the left among the lanes that are not scratch lanes.</param>
        /// <param name="lanes">How many lanes are not scratch lanes.</param>
        public static VsrgNoteForm ArrowAt(int position, int lanes)
        {
            const VsrgNoteForm L = VsrgNoteForm.ArrowLeft, D = VsrgNoteForm.ArrowDown, U = VsrgNoteForm.ArrowUp,
                R = VsrgNoteForm.ArrowRight, M = VsrgNoteForm.ArrowMiddle;

            while (lanes > 7)
            {
                int half = lanes / 2;
                int middle = lanes % 2;
                if (middle == 1 && position == half) return M;
                if (position >= half) position -= half + middle;
                lanes = half;
            }

            return (lanes, position) switch
            {
                (2, 0) or (3, 0) or (4, 0) or (5, 0) or (6, 0) or (6, 3) or (7, 0) or (7, 4) => L,
                (4, 1) or (5, 1) or (6, 1) or (7, 1) => D,
                (4, 2) or (5, 3) or (6, 4) or (7, 5) => U,
                (2, 1) or (3, 2) or (4, 3) or (5, 4) or (6, 2) or (6, 5) or (7, 2) or (7, 6) => R,
                _ => M
            };
        }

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

        /// <summary>The width of a long note's body for a head of this size.</summary>
        public static float BodyWidth(float size) => size * BodyShare;

        /// <summary>The width of a mine in a lane whose notes have this size.</summary>
        public static float MineSize(float size) => size * MineShare;

        /// <summary>How thick the ring of a receptor of this size is.</summary>
        public static float RingWidth(float size) => MathF.Max(SmallestRing, size * RingShare);

        /// <summary>The form filled, its box centred on <paramref name="centre"/>.</summary>
        public static void Fill(VeldridRenderer renderer, VsrgNoteForm form, Vector2 centre, float size, Colour4 colour)
        {
            float hole = form is VsrgNoteForm.ArrowMiddle or VsrgNoteForm.ArrowDisc ? HoleShare : 0f;
            renderer.DrawShape(QuadOf(form, centre, size), colour, SdfOf(form), hole);
        }

        /// <summary>
        /// The outline of <see cref="Fill"/>'s form, <paramref name="width"/> pixels wide inside its edge, around its hole
        /// too.
        /// </summary>
        public static void Outline(VeldridRenderer renderer, VsrgNoteForm form, Vector2 centre, float size, float width, Colour4 colour)
        {
            Ring(renderer, form, centre, size, width, colour);
            if (form is VsrgNoteForm.ArrowMiddle or VsrgNoteForm.ArrowDisc)
                Ring(renderer, form, centre, size * HoleShare + width * 2f, width, colour);
        }

        /// <summary>
        /// A tap note or a long note's head: the form with a light rim and a thin dark edge, which keeps notes that overlap
        /// apart.
        /// </summary>
        public static void Note(VeldridRenderer renderer, VsrgNoteForm form, Vector2 centre, float size, Colour4 colour, float opacity)
        {
            // Behind the hole, so that what lies under a note, such as a long note's body, does not fill half of it.
            if (form is VsrgNoteForm.ArrowMiddle or VsrgNoteForm.ArrowDisc)
            {
                Colour4 inside = new Colour4(colour.R * 0.14f, colour.G * 0.14f, colour.B * 0.14f, colour.A * opacity);
                renderer.DrawShape(QuadOf(form, centre, size * (HoleShare + RimShare)), inside, SdfOf(form));
            }

            Fill(renderer, form, centre, size, colour.MultiplyAlpha(opacity));
            Outline(renderer, form, centre, size, MathF.Max(1f, size * RimShare), Colour4.White.MultiplyAlpha(0.55f * opacity));
            Ring(renderer, form, centre, size, MathF.Max(1f, size * EdgeShare), Colour4.Black.MultiplyAlpha(0.45f * opacity));
        }

        /// <summary>
        /// The receptor of a lane of shaped notes: an outline of the note's form and size, so that a note lands on it.
        /// Pressed, it fills with <paramref name="pressedColour"/> and its outline turns white.
        /// </summary>
        public static void Receptor(
            VeldridRenderer renderer,
            VsrgNoteForm form,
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

            Fill(renderer, form, centre, size, fill);
            Outline(renderer, form, centre, size, pressed ? width * 1.3f : width, ring);
        }

        /// <summary>
        /// A long note's body from its head to its tail, outlined, as wide as <see cref="BodyWidth"/>. Its far end is
        /// round for round notes and pointed for the others, pointing away from the head. The colours should be opaque:
        /// the parts of the body overlap.
        /// </summary>
        /// <param name="renderer">What draws.</param>
        /// <param name="form">The lane's form.</param>
        /// <param name="centreX">The lane's centre.</param>
        /// <param name="headY">The end at the head, which the head covers.</param>
        /// <param name="tailY">The middle of the far end.</param>
        /// <param name="away">The direction on screen from head to tail: -1 up, 1 down.</param>
        /// <param name="width">The body's width.</param>
        /// <param name="fill">The body's colour.</param>
        /// <param name="edge">The outline's colour.</param>
        /// <param name="endFill">The far end's colour.</param>
        public static void LongNoteBody(
            VeldridRenderer renderer,
            VsrgNoteForm form,
            float centreX,
            float headY,
            float tailY,
            float away,
            float width,
            Colour4 fill,
            Colour4 edge,
            Colour4 endFill)
        {
            float line = MathF.Max(1.2f, width * 0.028f);
            bool round = form is VsrgNoteForm.Circle or VsrgNoteForm.ArrowDisc;
            float point = width * (form == VsrgNoteForm.Diamond ? DiamondPointShare : ArrowPointShare);
            // A round end reaches half a width past the tail; a pointed one is centred on it. Both ends of the straight
            // part lie on whole pixels, so that no seam shows where the end joins it.
            float join = MathF.Round(round ? tailY : tailY - away * point * 0.5f);
            float start = MathF.Round(headY);
            // A pointed end is centred on the tail. Once the tail is nearer to the head than half the point, the straight
            // part would turn round and reach past the head, on the far side of the receptor under a held note.
            if ((join - start) * away < 0f)
                join = start;
            float top = MathF.Min(start, join);
            float height = MathF.Abs(join - start);

            if (height > 0f)
                renderer.DrawQuad(Quad.FromRectangle(centreX - width * 0.5f, top, width, height), edge);

            if (round)
            {
                Fill(renderer, VsrgNoteForm.Circle, new Vector2(centreX, join), width, edge);
                if (height > 0f)
                    renderer.DrawQuad(Quad.FromRectangle(centreX - width * 0.5f + line, top, width - line * 2f, height), fill);
                Fill(renderer, VsrgNoteForm.Circle, new Vector2(centreX, join), width - line * 2f, endFill);
                return;
            }

            float half = width * 0.5f;
            float tip = join + away * point;
            renderer.DrawTriangle(new Vector2(centreX - half, join), new Vector2(centreX + half, join), new Vector2(centreX, tip), edge);
            if (height > 0f)
                renderer.DrawQuad(Quad.FromRectangle(centreX - half + line, top, width - line * 2f, height), fill);
            // Moved in by the line's width from both slopes.
            float inner = half - line;
            float innerTip = tip - away * line * MathF.Sqrt(half * half + point * point) / half;
            if (inner > 0f && (innerTip - join) * away > 0f)
                renderer.DrawTriangle(new Vector2(centreX - inner, join), new Vector2(centreX + inner, join), new Vector2(centreX, innerTip), endFill);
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
            Fill(renderer, VsrgNoteForm.Diamond, centre, size, points);

            Colour4 dark = new Colour4(colour.R * 0.20f, colour.G * 0.16f, colour.B * 0.18f, opacity);
            Fill(renderer, VsrgNoteForm.Circle, centre, size * 0.62f, dark);

            float arm = size * 0.14f;
            float stroke = MathF.Max(1.6f, size * 0.10f);
            Colour4 cross = Colour4.White.MultiplyAlpha(0.98f * opacity);
            renderer.DrawCapsule(centre + new Vector2(-arm, -arm), centre + new Vector2(arm, arm), stroke, cross);
            renderer.DrawCapsule(centre + new Vector2(arm, -arm), centre + new Vector2(-arm, arm), stroke, cross);
        }

        private static void Ring(VeldridRenderer renderer, VsrgNoteForm form, Vector2 centre, float size, float width, Colour4 colour)
        {
            // The shader's ring is twice this share of the quad wide. It measures the diamond along the axes, which is
            // the square root of two times the distance across its side.
            float thickness = width * QuadFill / (2f * size) * (form == VsrgNoteForm.Diamond ? MathF.Sqrt(2f) : 1f);
            renderer.DrawShape(QuadOf(form, centre, size), colour, SdfOf(form), -Math.Clamp(thickness, 0.002f, 0.2f));
        }

        private static float SdfOf(VsrgNoteForm form) => form switch
        {
            VsrgNoteForm.Diamond => DiamondSdf,
            VsrgNoteForm.ArrowLeft or VsrgNoteForm.ArrowDown or VsrgNoteForm.ArrowUp or VsrgNoteForm.ArrowRight => ArrowSdf,
            VsrgNoteForm.ArrowMiddle => RoundDiamondSdf,
            _ => CircleSdf
        };

        // The shader's arrow points up; the other directions turn the quad's corners around the centre.
        private static Quad QuadOf(VsrgNoteForm form, Vector2 centre, float size)
        {
            float half = size / QuadFill * 0.5f;
            var topLeft = new Vector2(centre.X - half, centre.Y - half);
            var topRight = new Vector2(centre.X + half, centre.Y - half);
            var bottomLeft = new Vector2(centre.X - half, centre.Y + half);
            var bottomRight = new Vector2(centre.X + half, centre.Y + half);
            return form switch
            {
                VsrgNoteForm.ArrowRight => new Quad(topRight, bottomRight, topLeft, bottomLeft),
                VsrgNoteForm.ArrowDown => new Quad(bottomRight, bottomLeft, topRight, topLeft),
                VsrgNoteForm.ArrowLeft => new Quad(bottomLeft, topLeft, bottomRight, topRight),
                _ => new Quad(topLeft, topRight, bottomLeft, bottomRight)
            };
        }
    }
}
