using System.Numerics;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;

namespace OpenRT.UI.Kit
{
    public sealed partial class UiPainter
    {
        // The logo is designed on a square this many units wide.
        private const float LogoGrid = 256f;

        /// <summary>
        /// The OpenRT logo, a keycap lettered RT inside an open ring, centered on (<paramref name="cx"/>, <paramref name="cy"/>)
        /// and <paramref name="size"/> across. It takes the skin's accent, so it follows the player's accent colour.
        /// </summary>
        public void Logo(float cx, float cy, float size)
        {
            float k = size / LogoGrid;
            var origin = new Vector2(cx - size / 2f, cy - size / 2f);
            Vector2 At(float x, float y) => origin + new Vector2(x, y) * k;
            RectangleF Box(float x, float y, float width, float height) => new(origin.X + x * k, origin.Y + y * k, width * k, height * k);

            var accent = C.Accent;
            float ring = 20f * k;
            // The ring is a rounded square left open at its top right corner, where the dot sits.
            Capsule(At(150f, 12f), At(68f, 12f), ring, accent);
            Arc(At(68f, 68f).X, At(68f, 68f).Y, 56f * k, ring, 270f, 90f, accent);
            Capsule(At(12f, 68f), At(12f, 188f), ring, accent);
            Arc(At(68f, 188f).X, At(68f, 188f).Y, 56f * k, ring, 180f, 90f, accent);
            Capsule(At(68f, 244f), At(188f, 244f), ring, accent);
            Arc(At(188f, 188f).X, At(188f, 188f).Y, 56f * k, ring, 90f, 90f, accent);
            Capsule(At(244f, 188f), At(244f, 106f), ring, accent);
            Circle(At(218f, 38f).X, At(218f, 38f).Y, 20f * k, accent);

            Fill(Box(38f, 52f, 180f, 166f), Over(new Colour4(0f, 0f, 0f, 0.3f), accent), 40f * k);
            Fill(Box(38f, 38f, 180f, 164f), accent, 40f * k);
            LogoLetters(At(128f, 122f), 0.98f * k, C.OnAccent);
        }

        private void LogoLetters(Vector2 centre, float scale, Colour4 colour)
        {
            Vector2 At(float x, float y) => centre + new Vector2(x, y) * scale;
            // One pixel of corner radius keeps the edges of the bars antialiased.
            void Stroke(float left, float top, float right, float bottom) =>
                Fill(new RectangleF(centre.X + left * scale, centre.Y + top * scale, (right - left) * scale, (bottom - top) * scale), colour, 1f);

            // R: stem, the bars of the bowl, its round side, and the leg.
            Stroke(-75f, -48.75f, -52f, 48.75f);
            Stroke(-75f, -48.75f, -34f, -25.75f);
            Stroke(-63.5f, -1.75f, -34f, 21.25f);
            var bowl = At(-34f, -13.75f);
            Arc(bowl.X, bowl.Y, 23.5f * scale, 23f * scale, 0f, 180f, colour);
            Triangle(At(-53f, 7.75f), At(-24f, 7.75f), At(7f, 48.75f), colour);
            Triangle(At(-53f, 7.75f), At(7f, 48.75f), At(-22f, 48.75f), colour);

            // T.
            Stroke(8f, -48.75f, 75f, -25.75f);
            Stroke(30f, -48.75f, 53f, 48.75f);
        }
    }
}
