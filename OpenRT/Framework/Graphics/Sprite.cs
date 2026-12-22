using System;
using System.Numerics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Graphics.Textures;

namespace OpenRT.Framework.Graphics
{
    public class Sprite : Drawable
    {
        public Texture2D? Texture { get; set; }

        public override void Draw(VeldridRenderer renderer)
        {
            if (!IsPresent) return;
            if (Texture == null)
            {
                renderer.DrawQuad(ScreenSpaceDrawQuad, Colour.MultiplyAlpha(Alpha));
            }
            else
            {
                renderer.DrawTexturedQuad(Texture, ScreenSpaceDrawQuad, Colour.MultiplyAlpha(Alpha));
            }
        }
    }

    public class SpriteText : Drawable
    {
        private string text = "";
        private float fontSize = 20f;
        private bool isBold = false;
        private FontGlyph? glyph;
        private bool isDirty = true;

        public string Text
        {
            get => text;
            set
            {
                if (text == value) return;
                text = value;
                isDirty = true;
            }
        }

        public float FontSize
        {
            get => fontSize;
            set
            {
                if (Math.Abs(fontSize - value) < 0.01f) return;
                fontSize = value;
                isDirty = true;
            }
        }

        public bool IsBold
        {
            get => isBold;
            set
            {
                if (isBold == value) return;
                isBold = value;
                isDirty = true;
            }
        }

        public override void UpdateLayout(Vector2 parentSize, Vector2 parentDrawPosition)
        {
            if (isDirty)
            {
                // We'll update size when drawn or in update
                isDirty = false;
            }
            base.UpdateLayout(parentSize, parentDrawPosition);
        }

        public override void Draw(VeldridRenderer renderer)
        {
            if (!IsPresent || string.IsNullOrEmpty(text)) return;

            glyph = renderer.FontAtlas.GetOrCreateText(text, fontSize, isBold);
            if (Size == Vector2.Zero)
            {
                Size = new Vector2(glyph.Width, glyph.Height);
            }

            Quad quad = Quad.FromRectangle(DrawPosition.X, DrawPosition.Y, glyph.Width, glyph.Height);
            renderer.DrawTexturedQuad(glyph.Texture, quad, Colour.MultiplyAlpha(Alpha));
        }
    }
}
