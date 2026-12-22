using System;
using System.Numerics;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Skinning;

namespace OpenRT.UI.Components
{
    public class UIButtonDrawable : Drawable
    {
        private readonly SkinManager skinManager;
        public string Text { get; set; }
        public string? Shortcut { get; set; }
        public Colour4? CustomBackground { get; set; }
        public Colour4? CustomForeground { get; set; }
        public float CornerRadius { get; set; } = 6f;
        public bool IsActive { get; set; } = false;

        public event Action? OnClick;

        public UIButtonDrawable(string text, SkinManager skinManager, string? shortcut = null)
        {
            Text = text;
            this.skinManager = skinManager;
            Shortcut = shortcut;
        }

        public bool HandleClick(Vector2 mousePos)
        {
            Vector2 pos = DrawPosition;
            Vector2 sz = DrawSize;
            if (mousePos.X >= pos.X && mousePos.X <= pos.X + sz.X &&
                mousePos.Y >= pos.Y && mousePos.Y <= pos.Y + sz.Y)
            {
                OnClick?.Invoke();
                return true;
            }
            return false;
        }

        public override void Draw(VeldridRenderer renderer)
        {
            if (!IsPresent) return;

            var skin = skinManager.CurrentSkin.Value;
            Vector2 pos = DrawPosition;
            Vector2 sz = DrawSize;

            Quad btnQuad = Quad.FromRectangle(pos.X, pos.Y, sz.X, sz.Y);

            // Background
            Colour4 bgCol = CustomBackground ?? (IsActive
                ? skin.Colors.Accent.MultiplyAlpha(0.35f * Alpha)
                : new Colour4(0.12f, 0.14f, 0.22f, 0.85f * Alpha));

            Colour4? borderCol = IsActive
                ? skin.Colors.Accent.MultiplyAlpha(0.9f * Alpha)
                : new Colour4(0.22f, 0.25f, 0.35f, 0.6f * Alpha);

            renderer.DrawCard(btnQuad, bgCol, borderCol, CornerRadius, 1.2f);

            // Render Text + Shortcut
            string fullText = string.IsNullOrEmpty(Shortcut) ? Text : $"{Text} ({Shortcut})";
            var glyph = renderer.FontAtlas.GetOrCreateText(fullText, 13f, true);
            Vector2 textPos = new Vector2(
                pos.X + (sz.X - glyph.Width) * 0.5f,
                pos.Y + (sz.Y - glyph.Height) * 0.5f
            );

            Colour4 fgCol = CustomForeground ?? (IsActive ? skin.Colors.Accent : Colour4.White);
            renderer.DrawTexturedQuad(glyph.Texture, Quad.FromRectangle(textPos.X, textPos.Y, glyph.Width, glyph.Height), fgCol.MultiplyAlpha(Alpha));
        }
    }
}
