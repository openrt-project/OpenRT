using System;
using System.Numerics;
using OpenRT.Graphics.Batches;
using OpenRT.Graphics.Shaders;

namespace OpenRT.Graphics
{
    /// <summary>The outlines that <see cref="LayeredShapes"/> draws layers of.</summary>
    public enum LayeredForm
    {
        Circle,
        Diamond,

        /// <summary>A broad arrow that points up.</summary>
        Arrow,

        /// <summary>A disc with a hole.</summary>
        HoledDisc,

        /// <summary>A diamond with rounded corners and a hole.</summary>
        HoledDiamond
    }

    /// <summary>
    /// The four vertices of a layered shape, in the order top left, top right, bottom right, bottom left of its quad. Only
    /// <see cref="FragmentShaderKind.Layered"/> reads them as they are meant, so they are no span of vertices that could be
    /// added like those of any other quad: <see cref="QuadBatch.AddLayered"/> takes them whole and draws them with that
    /// shader.
    /// </summary>
    public readonly struct LayeredQuad
    {
        private readonly Vertex2D first;
        private readonly Vertex2D second;
        private readonly Vertex2D third;
        private readonly Vertex2D fourth;

        internal LayeredQuad(in Vertex2D first, in Vertex2D second, in Vertex2D third, in Vertex2D fourth)
        {
            this.first = first;
            this.second = second;
            this.third = third;
            this.fourth = fourth;
        }

        /// <summary>The vertex of <paramref name="corner"/>, 0 to 3.</summary>
        public Vertex2D this[int corner] => corner switch
        {
            0 => first,
            1 => second,
            2 => third,
            3 => fourth,
            _ => throw new ArgumentOutOfRangeException(nameof(corner), corner, "A quad has four corners.")
        };

        internal void CopyTo(Span<Vertex2D> target)
        {
            target[0] = first;
            target[1] = second;
            target[2] = third;
            target[3] = fourth;
        }
    }

    /// <summary>
    /// Vertex data for shapes of several layers that lie on each other, such as a note's fill, rim and edge: one quad holds
    /// them all, and the fragment shader measures the shape once and blends the layers itself, so no pixel is shaded once
    /// for each layer. The shapes reuse the vertex format of every other quad (the texture is the one white pixel), and
    /// have a fragment shader of their own, <see cref="FragmentShaderKind.Layered"/>.
    /// <para>
    /// <see cref="Vertex2D.ShapeType"/> is the kind of the shape plus <see cref="KindCount"/> times one measure in whole
    /// steps. <see cref="Vertex2D.TexCoords"/> is the place in the shape's texture square, whose side is the shape's
    /// diameter divided by <see cref="DiameterShare"/>.
    /// <see cref="Vertex2D.Color"/> is the fill. A second colour takes eight bits a channel: red and green in
    /// <see cref="Vertex2D.ExtraParam"/>, blue and alpha in <see cref="Vertex2D.Stroke"/>.
    /// </para>
    /// <list type="bullet">
    /// <item>Note (kind: the <see cref="LayeredForm"/>): the form with a white rim and a black edge inside its outline.
    /// The measure is the edge's thickness, ExtraParam the rim's, Stroke the opacity of rim and edge. A holed form has a
    /// rim around its hole too, and a dark tint of the fill in it.</item>
    /// <item>Ringed (kind: <see cref="RingedKind"/> plus the form): the fill with an outline of the second colour, around the
    /// hole too. The measure is the outline's thickness.</item>
    /// <item>Mine (kind <see cref="MineKind"/>): a star of the vertex colour, a dark middle and a white cross. ExtraParam is
    /// half the width of the cross's strokes, Stroke the opacity of the middle and the cross.</item>
    /// <item>Bordered (kind <see cref="BorderedKind"/>): an upright rectangle of the second colour with the vertex colour
    /// inside its left and right border. TexCoords runs across the rectangle and the measure is one border's share of its
    /// width.</item>
    /// </list>
    /// Thicknesses and stroke widths are in units of the texture square. Sizes and widths given to the methods are in the
    /// canvas's units. All methods give a <see cref="LayeredQuad"/>, clockwise on screen, and return false, with a quad that
    /// covers nothing, for input that draws nothing. A note's and a ringed shape's quad holds only the shape and
    /// <see cref="SdfShapes.EdgeMargin"/> around it.
    /// </summary>
    public static class LayeredShapes
    {
        public const int RingedKind = 5;
        public const int MineKind = 10;
        public const int BorderedKind = 11;

        /// <summary>The room for kinds below the measure in a shape type.</summary>
        public const int KindCount = 16;

        /// <summary>How much of the texture square's side a shape's diameter takes; the shader's radius is half of it.</summary>
        public const float DiameterShare = 0.92f;

        /// <summary>Steps of an outline's thickness in one unit of the texture square.</summary>
        public const float ThicknessSteps = 262144f;

        /// <summary>Steps of a border in the width of its rectangle.</summary>
        public const float BorderSteps = 65536f;

        private const float ThinnestOutline = 0.002f;
        private const float ThickestOutline = 0.2f;

        // How far along an axis a form on its corner reaches, as a share of its diameter. The legs of the arrow run at 45
        // degrees from 0.66 of the radius and are round, 0.34 of the radius to each side; the rounded diamond's sides lie
        // where a diamond of 1.0995 of the radius has its own.
        private const float DiamondReach = 0.5f;
        private const float ArrowReach = 0.5f * (0.66f + 0.34f * 1.41421356f);
        private const float HoledDiamondReach = 0.5f * 1.0995f;

        /// <summary>A form with a rim and an edge, <paramref name="size"/> across.</summary>
        /// <param name="centre">The shape's centre.</param>
        /// <param name="size">The shape's diameter.</param>
        /// <param name="form">The outline.</param>
        /// <param name="quarterTurns">How many quarter turns clockwise the form is turned.</param>
        /// <param name="fill">The fill's colour.</param>
        /// <param name="rimWidth">The white rim's width inside the outline.</param>
        /// <param name="edgeWidth">The black edge's width inside the outline.</param>
        /// <param name="opacity">The opacity of rim and edge.</param>
        /// <param name="quad">The shape's quad.</param>
        public static bool TryNote(
            Vector2 centre, float size, LayeredForm form, int quarterTurns, Vector4 fill,
            float rimWidth, float edgeWidth, float opacity, out LayeredQuad quad)
        {
            quad = default;
            if (!IsDrawn(centre, size)) return false;

            float shapeType = ShapeType((int)form, Thickness(form, size, edgeWidth) * ThicknessSteps);
            quad = QuadAround(centre, size, ReachOf(form), quarterTurns, fill, shapeType, Thickness(form, size, rimWidth), opacity);
            return true;
        }

        /// <summary>A form filled and outlined, <paramref name="size"/> across. Either colour may be transparent.</summary>
        /// <param name="centre">The shape's centre.</param>
        /// <param name="size">The shape's diameter.</param>
        /// <param name="form">The outline.</param>
        /// <param name="quarterTurns">How many quarter turns clockwise the form is turned.</param>
        /// <param name="fill">The fill's colour.</param>
        /// <param name="outline">The outline's colour.</param>
        /// <param name="width">The outline's width inside the form's edge.</param>
        /// <param name="quad">The shape's quad.</param>
        public static bool TryRinged(
            Vector2 centre, float size, LayeredForm form, int quarterTurns, Vector4 fill, Vector4 outline, float width,
            out LayeredQuad quad)
        {
            quad = default;
            if (!IsDrawn(centre, size)) return false;

            float shapeType = ShapeType(RingedKind + (int)form, Thickness(form, size, width) * ThicknessSteps);
            var (redGreen, blueAlpha) = Pack(outline);
            quad = QuadAround(centre, size, ReachOf(form), quarterTurns, fill, shapeType, redGreen, blueAlpha);
            return true;
        }

        /// <summary>A mine, <paramref name="size"/> across.</summary>
        /// <param name="centre">The mine's centre.</param>
        /// <param name="size">The mine's width.</param>
        /// <param name="colour">The star's colour; the middle is a dark shade of it.</param>
        /// <param name="strokeWidth">The width of the cross's strokes.</param>
        /// <param name="opacity">The opacity of the middle and the cross.</param>
        /// <param name="quad">The mine's quad.</param>
        public static bool TryMine(Vector2 centre, float size, Vector4 colour, float strokeWidth, float opacity, out LayeredQuad quad)
        {
            quad = default;
            if (!IsDrawn(centre, size)) return false;

            float halfStroke = strokeWidth * 0.5f * DiameterShare / size;
            quad = QuadAround(centre, size, 0f, 0, colour, ShapeType(MineKind, 0f), halfStroke, opacity);
            return true;
        }

        /// <summary>
        /// An upright rectangle with a border along its left and right sides, such as the straight part of a long note's
        /// body. The fill lies over the border's colour, which shows through a translucent fill.
        /// </summary>
        public static bool TryBordered(RectangleF area, Vector4 fill, Vector4 edge, float border, out LayeredQuad quad)
        {
            quad = default;
            if (!float.IsFinite(area.X) || !float.IsFinite(area.Y) || !float.IsFinite(area.Right) || !float.IsFinite(area.Bottom)
                || !(area.Width > 0f) || !(area.Height > 0f))
                return false;

            float shapeType = ShapeType(BorderedKind, Math.Clamp(border / area.Width, 0f, 0.5f) * BorderSteps);
            var (redGreen, blueAlpha) = Pack(edge);
            quad = new LayeredQuad(
                new Vertex2D(new Vector2(area.X, area.Y), new Vector2(0f, 0f), fill, shapeType, redGreen, blueAlpha),
                new Vertex2D(new Vector2(area.Right, area.Y), new Vector2(1f, 0f), fill, shapeType, redGreen, blueAlpha),
                new Vertex2D(new Vector2(area.Right, area.Bottom), new Vector2(1f, 1f), fill, shapeType, redGreen, blueAlpha),
                new Vertex2D(new Vector2(area.X, area.Bottom), new Vector2(0f, 1f), fill, shapeType, redGreen, blueAlpha));
            return true;
        }

        /// <summary>
        /// The thickness, in units of the texture square, of an outline <paramref name="width"/> wide in a shape
        /// <paramref name="size"/> across, kept within what the shader draws.
        /// </summary>
        public static float Thickness(LayeredForm form, float size, float width)
        {
            // An outline is twice this thickness wide. The shader measures the diamond along the axes, which is the
            // square root of two times the distance across its side.
            float thickness = width * DiameterShare / (2f * size) * (form == LayeredForm.Diamond ? MathF.Sqrt(2f) : 1f);
            return Math.Clamp(thickness, ThinnestOutline, ThickestOutline);
        }

        /// <summary>A colour as the two numbers that hold eight bits of each channel.</summary>
        public static (float RedGreen, float BlueAlpha) Pack(Vector4 colour)
        {
            static float Byte(float channel) => MathF.Round(Math.Clamp(channel, 0f, 1f) * 255f);
            return (Byte(colour.X) * 256f + Byte(colour.Y), Byte(colour.Z) * 256f + Byte(colour.W));
        }

        private static float ShapeType(int kind, float measure) => kind + KindCount * MathF.Round(measure);

        // A form on its corner reaches this far; 0 for a form that fills its box.
        private static float ReachOf(LayeredForm form) => form switch
        {
            LayeredForm.Diamond => DiamondReach,
            LayeredForm.Arrow => ArrowReach,
            LayeredForm.HoledDiamond => HoledDiamondReach,
            _ => 0f
        };

        // The quad holds the shape and the room its antialiased edge fades out in, no more: a diamond standing on a
        // corner for a form that reaches that way, about half the square's pixels, and otherwise a square.
        private static LayeredQuad QuadAround(
            Vector2 centre, float size, float reach, int quarterTurns, Vector4 colour, float shapeType, float extraParam,
            float stroke)
        {
            float perUnit = DiameterShare / size;

            Vertex2D Corner(float x, float y)
            {
                // The place in the shape that lies here once it is turned: the offset turned back.
                Vector2 local = (quarterTurns & 3) switch
                {
                    1 => new Vector2(y, -x),
                    2 => new Vector2(-x, -y),
                    3 => new Vector2(-y, x),
                    _ => new Vector2(x, y)
                };
                return new Vertex2D(
                    centre + new Vector2(x, y), new Vector2(0.5f) + local * perUnit, colour, shapeType, extraParam, stroke);
            }

            if (reach > 0f)
            {
                // A margin across a side that runs at 45 degrees is the square root of two times as long along an axis.
                float tip = size * reach + SdfShapes.EdgeMargin * MathF.Sqrt(2f);
                return new LayeredQuad(Corner(0f, -tip), Corner(tip, 0f), Corner(0f, tip), Corner(-tip, 0f));
            }

            // Never past the texture square.
            float half = MathF.Min(size * 0.5f + SdfShapes.EdgeMargin, size / DiameterShare * 0.5f);
            return new LayeredQuad(Corner(-half, -half), Corner(half, -half), Corner(half, half), Corner(-half, half));
        }

        private static bool IsDrawn(Vector2 centre, float size) =>
            float.IsFinite(centre.X) && float.IsFinite(centre.Y) && float.IsFinite(size) && size >= SdfShapes.MinimumExtent;
    }
}
