using System;
using OpenRT.Framework.Graphics;
using OpenRT.Skinning;

namespace OpenRT.Gameplay.Drawables
{
    /// <summary>
    /// The opaque colours of a long note that is drawn as let go, worked out from one colour: its body, its edges and the
    /// end cap of a bar. Opaque, since a held key lights the lane behind the note.
    /// </summary>
    public readonly record struct VsrgLetGoColours(Colour4 Body, Colour4 Edge, Colour4 BarEnd)
    {
        // The edges and the end cap of the default gray. Another colour gets its own as far above it.
        private static readonly Colour4 DefaultBody = Colour4.FromHex(DefaultColours.LetGoHold);
        private static readonly Colour4 DefaultEdge = new(0.30f, 0.32f, 0.38f);
        private static readonly Colour4 DefaultBarEnd = new(0.23f, 0.25f, 0.29f);

        /// <summary>The colours of a note whose body is <paramref name="body"/>.</summary>
        public static VsrgLetGoColours From(Colour4 body) =>
            new(body, Outline(body, DefaultEdge), Outline(body, DefaultBarEnd));

        // As far above the body as the default's stands above the default gray, and at least as light as that, so that a
        // dark colour still shows its outline on black.
        private static Colour4 Outline(Colour4 body, Colour4 reference)
        {
            float r = Math.Min(1f, body.R + reference.R - DefaultBody.R);
            float g = Math.Min(1f, body.G + reference.G - DefaultBody.G);
            float b = Math.Min(1f, body.B + reference.B - DefaultBody.B);
            float light = Light(r, g, b);
            float missing = Light(reference.R, reference.G, reference.B) - light;
            if (missing > 0f)
            {
                float towardWhite = missing / (1f - light);
                r += (1f - r) * towardWhite;
                g += (1f - g) * towardWhite;
                b += (1f - b) * towardWhite;
            }

            return new Colour4(r, g, b);
        }

        // Relative weights of the channels to the eye (ITU-R BT.709).
        private static float Light(float r, float g, float b) => 0.2126f * r + 0.7152f * g + 0.0722f * b;
    }
}
