using System;
using System.Numerics;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.UI.Kit;

namespace OpenRT.UI.Preview
{
    /// <summary>
    /// A quality-check sheet of the antialiased shapes and icons, drawn on a light and a dark half of the 1920x1080 canvas: arcs
    /// at several sweeps and thicknesses, arcs joined end to end, triangles pointing four ways with sharp and rounded corners,
    /// capsules at several angles, and every icon at three sizes. Edges, round ends and joins are checked by eye at zoom.
    /// </summary>
    public sealed class KitShapesSheet
    {
        private const float CanvasWidth = 1920f, CanvasHeight = 1080f;
        private static readonly float[] Sweeps = { 10f, 45f, 135f, 270f, 359f, 360f };
        private static readonly float[] Thicknesses = { 4f, 10f, 16f };
        private static readonly float[] Angles = { 0f, 15f, 45f, 80f };
        private static readonly float[] IconSizes = { 16f, 24f, 38f };

        private readonly UiSkin skin = new();

        /// <summary>Draws the sheet over the whole canvas.</summary>
        public void Draw(VeldridRenderer renderer)
        {
            renderer.SetVirtualViewport(CanvasWidth, CanvasHeight);
            var painter = new UiPainter(renderer, skin);
            var lightBackground = Colour4.FromHex("#F2F3F7");
            var darkBackground = Colour4.FromHex("#15171D");
            painter.Fill(new RectangleF(0f, 0f, CanvasWidth / 2f, CanvasHeight), lightBackground);
            painter.Fill(new RectangleF(CanvasWidth / 2f, 0f, CanvasWidth / 2f, CanvasHeight), darkBackground);
            DrawHalf(painter, 0f, lightBackground, Colour4.FromHex("#1D2028"), Colour4.FromHex("#6A4DF0"), Colour4.FromHex("#5D6270"));
            DrawHalf(painter, CanvasWidth / 2f, darkBackground, Colour4.FromHex("#F2F3F7"), Colour4.FromHex("#9C86FF"), Colour4.FromHex("#9CA1AD"));
        }

        private static void DrawHalf(UiPainter p, float left, Colour4 background, Colour4 ink, Colour4 accent, Colour4 caption)
        {
            const float captionSize = 16f;
            float x0 = left + 30f;

            p.Text("Arcs: sweeps 10, 45, 135, 270, 359, 360 at thickness 4, 10, 16", x0, 20f, captionSize, caption);
            for (int row = 0; row < Thicknesses.Length; row++)
            {
                for (int column = 0; column < Sweeps.Length; column++)
                {
                    float cx = x0 + 60f + column * 150f, cy = 90f + row * 92f;
                    p.Arc(cx, cy, 36f, Thicknesses[row], 200f, Sweeps[column], accent);
                }
            }

            p.Text("Arcs joined end to end: two halves, four quarters, a 270 degree meter in three parts", x0, 346f, captionSize, caption);
            p.Arc(x0 + 60f, 410f, 36f, 12f, 0f, 180f, ink);
            p.Arc(x0 + 60f, 410f, 36f, 12f, 180f, 180f, accent);
            for (int quarter = 0; quarter < 4; quarter++)
                p.Arc(x0 + 210f, 410f, 36f, 12f, 90f * quarter, 90f, quarter % 2 == 0 ? ink : accent);
            for (int part = 0; part < 3; part++)
                p.Arc(x0 + 360f, 410f, 36f, 12f, 225f + 90f * part, 90f, part % 2 == 0 ? ink : accent);
            p.Arc(x0 + 510f, 410f, 36f, 3f, 0f, 360f, ink);
            p.Arc(x0 + 510f, 410f, 24f, 3f, 0f, -270f, accent);
            p.Arc(x0 + 510f, 410f, 12f, 3f, 90f, 90f, ink);

            p.Text("Triangles: four ways, sharp then rounded corners; two scalene", x0, 476f, captionSize, caption);
            for (int variant = 0; variant < 2; variant++)
            {
                float rounding = variant == 0 ? 0f : 10f;
                for (int way = 0; way < 4; way++)
                {
                    var centre = new Vector2(x0 + 45f + (variant * 4 + way) * 90f, 540f);
                    var tip = centre + SdfShapes.Direction(90f * way) * 34f;
                    var one = centre + SdfShapes.Direction(90f * way + 120f) * 34f;
                    var two = centre + SdfShapes.Direction(90f * way + 240f) * 34f;
                    p.Triangle(tip, one, two, ink, rounding);
                }
            }
            for (int variant = 0; variant < 2; variant++)
            {
                var centre = new Vector2(x0 + 45f + (8 + variant) * 90f, 540f);
                p.Triangle(centre + new Vector2(-34f, 26f), centre + new Vector2(36f, 8f), centre + new Vector2(-6f, -34f), accent, variant == 0 ? 0f : 8f);
            }

            p.Text("Capsules: 0, 15, 45 and 80 degrees, thickness 6 and 14", x0, 606f, captionSize, caption);
            for (int angle = 0; angle < Angles.Length; angle++)
            {
                float radians = Angles[angle] * MathF.PI / 180f;
                var along = new Vector2(MathF.Cos(radians), MathF.Sin(radians)) * 30f;
                for (int width = 0; width < 2; width++)
                {
                    var centre = new Vector2(x0 + 60f + (angle * 2 + width) * 110f, 672f);
                    p.Capsule(centre - along, centre + along, width == 0 ? 6f : 14f, width == 0 ? ink : accent);
                }
            }

            p.Text("Icons at 16, 24 and 38 px; speaker at levels 0 to 3", x0, 740f, captionSize, caption);
            float[] rowY = { 782f, 832f, 898f };
            for (int size = 0; size < IconSizes.Length; size++)
            {
                float s = IconSizes[size], y = rowY[size];
                for (int column = 0; column < 6; column++)
                {
                    float x = x0 + 40f + column * 90f;
                    switch (column)
                    {
                        case 0: p.PlayIcon(x, y, s, ink); break;
                        case 1: p.PauseIcon(x, y, s, ink); break;
                        case 2: p.NextIcon(x, y, s, ink); break;
                        case 3: p.PreviousIcon(x, y, s, ink); break;
                        case 4: p.SpeakerIcon(x, y, s, UiPainter.SpeakerWaveCount, ink); break;
                        default: p.SpeakerMutedIcon(x, y, s, ink, background); break;
                    }
                }
            }
            for (int level = 0; level <= UiPainter.SpeakerWaveCount; level++)
                p.SpeakerIcon(x0 + 40f + level * 90f, 980f, 38f, level, accent);
            p.SpeakerIcon(x0 + 40f + 4 * 90f, 980f, 38f, -1, caption);
            p.SpeakerIcon(x0 + 40f + 5 * 90f, 980f, 38f, 9, caption);
            p.SpeakerMutedIcon(x0 + 40f + 6 * 90f, 980f, 38f, ink);
        }
    }
}
