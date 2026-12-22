using System;
using System.Numerics;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Skinning;
using OpenRT.UI.Screens;

namespace OpenRT.UI.Preview
{
    /// <summary>
    /// A quality-check sheet of the gameplay keyboard's label placement: every key shape in a column, each with a key at rest
    /// and a pressed one side by side, and one row per awkward label (wide, narrow and symbol glyphs). A faint cross marks
    /// each key's centre, so a label's offset from it shows by eye. The keys use the current skin's colors and the same
    /// label code as the keyboard.
    /// </summary>
    public sealed class KeyLabelSheet
    {
        private static readonly string[] Labels = { "W", "M", "I", ";", ",", ".", "/" };

        private readonly SkinData skin;
        private readonly float labelSize;

        /// <param name="labelSize">The player's label size setting, which every skin is drawn with.</param>
        public KeyLabelSheet(SkinData skin, float labelSize)
        {
            this.skin = skin;
            this.labelSize = labelSize;
        }

        /// <summary>Draws the sheet over the whole viewport.</summary>
        public void Draw(VeldridRenderer renderer)
        {
            float width = renderer.ViewportWidth;
            float height = renderer.ViewportHeight;
            float scale = Math.Min(width / 1920f, height / 1080f);
            renderer.DrawQuad(Quad.FromRectangle(0f, 0f, width, height), new Colour4(0.09f, 0.09f, 0.11f, 1f));

            var shapes = SettingsLabels.ShapeIds;
            float keySize = 96f * scale;
            float keyPitch = 108f * scale;
            float cellWidth = width / shapes.Count;
            float captionY = 36f * scale;
            float firstRowY = 84f * scale + keySize * 0.5f;
            float rowPitch = Math.Min(keyPitch, (height - firstRowY - keySize * 0.5f - 12f * scale) / (Labels.Length - 1));
            var guide = new Colour4(1f, 1f, 1f, 0.16f);
            var outline = new Colour4(0.75f, 0.75f, 0.8f, 1f);
            var ring = new Colour4(0.3f, 0.85f, 1f, 1f);

            for (int s = 0; s < shapes.Count; s++)
            {
                string shapeId = shapes[s];
                float shapeIdx = new SkinVisual { ShapeType = shapeId }.GetShapeTypeIndex();
                float cellCentre = cellWidth * (s + 0.5f);
                DrawCaption(renderer, shapeId, cellCentre, captionY, 20f * scale);

                for (int row = 0; row < Labels.Length; row++)
                {
                    float cy = firstRowY + row * rowPitch;
                    for (int pressedIndex = 0; pressedIndex < 2; pressedIndex++)
                    {
                        bool pressed = pressedIndex == 1;
                        float pressScale = pressed ? 0.9f : 1f;
                        var centre = new Vector2(cellCentre + (pressed ? 0.5f : -0.5f) * keyPitch * 0.9f, cy);
                        float radius = KeyGeometry.DrawnRadius(keySize, scale) * pressScale;

                        if (radius > 0f)
                        {
                            float side = KeyGeometry.FillQuadSide(radius, shapeIdx);
                            var fill = Colour4.Lerp(skin.Colors.GetKeyColor("a"), skin.Colors.GetKeyPressedColor("a"), pressed ? 1f : 0f).MultiplyAlpha(0.9f);
                            renderer.DrawShape(Quad.FromRectangle(centre.X - side * 0.5f, centre.Y - side * 0.5f, side, side), fill, shapeIdx);
                        }

                        if (radius > 0f)
                        {
                            // A rest key's fill is nearly the background's color, so a thin stroke shows its silhouette. The stroke is drawn as an approach ring is, with its center line on the key's edge (cyan on the pressed key), so a ring that does not meet the edge shows as a gap or an overlap.
                            var (strokeSide, thickness) = KeyGeometry.StrokeQuad(radius, 2f, shapeIdx);
                            renderer.DrawShape(Quad.FromRectangle(centre.X - strokeSide * 0.5f, centre.Y - strokeSide * 0.5f, strokeSide, strokeSide), pressed ? ring : outline, shapeIdx, -thickness);
                        }

                        float arm = keySize * 0.5f;
                        renderer.DrawQuad(Quad.FromRectangle(centre.X - arm, centre.Y - 0.5f, arm * 2f, 1f), guide);
                        renderer.DrawQuad(Quad.FromRectangle(centre.X - 0.5f, centre.Y - arm, 1f, arm * 2f), guide);

                        float fontSize = labelSize * scale * pressScale;
                        VirtualKeyboardDrawable.DrawLabel(renderer, Labels[row], shapeIdx, false, centre, radius, fontSize, skin.Colors.GetKeyLabelColor("a", pressed));
                    }
                }
            }
        }

        private static void DrawCaption(VeldridRenderer renderer, string text, float centreX, float y, float size)
        {
            var glyph = renderer.FontAtlas.GetText(text, size, FontFace.Text, FontWeight.Medium);
            float left = MathF.Round(centreX - glyph.Width / 2f - glyph.Padding);
            renderer.DrawTexturedQuad(glyph.Texture, Quad.FromRectangle(left, MathF.Round(y - glyph.Padding), glyph.TextureWidth, glyph.TextureHeight), new Colour4(0.8f, 0.8f, 0.85f, 1f));
        }
    }
}
