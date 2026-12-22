using System;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.UI.Screens;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// Round level meters, built only from the antialiased arc and the skin's text, so they stay smooth at any size and
    /// restyle with the skin.
    /// </summary>
    public sealed partial class UiPainter
    {
        // The ring starts at the bottom left (clock-face 225 degrees) and runs clockwise for 270 degrees, which leaves the
        // bottom open for a control of the meter's own.
        private const float DialStartDegrees = 225f;
        private const float DialSweepDegrees = 270f;

        /// <summary>
        /// A volume dial centered on (<paramref name="cx"/>, <paramref name="cy"/>): a ring of <paramref name="diameter"/> pixels whose
        /// colored arc shows <paramref name="level"/> (0 to 100), with the level as text in the middle.
        /// </summary>
        /// <param name="selected">Draws the arc in the full accent and the text in the full text color; otherwise the arc is softened.</param>
        /// <param name="muted">Dims the arc and the text; the level is shown unchanged.</param>
        /// <param name="under">
        /// The opaque color behind the dial. The track and the dimmed arc are mixed with it instead of being drawn translucent, so the
        /// round ends of overlapping strokes never show a seam.
        /// </param>
        /// <param name="valueOffsetY">Moves the text down (or up when negative), for a caller that adds a line under it.</param>
        public void VolumeDial(float cx, float cy, float diameter, double level, bool selected, bool muted, Colour4 under, float valueOffsetY = 0f)
        {
            float thickness = MathF.Round(diameter * 0.087f);
            float radius = diameter / 2f - thickness / 2f;
            float fraction = (float)Math.Clamp(level / 100.0, 0.0, 1.0);

            var track = Over(C.Text.MultiplyAlpha(0.12f), under);
            var arc = muted ? Colour4.Lerp(C.Accent, under, 0.68f) : selected ? C.Accent : Colour4.Lerp(C.Accent, under, 0.18f);
            Arc(cx, cy, radius, thickness, DialStartDegrees, DialSweepDegrees, track);
            Arc(cx, cy, radius, thickness, DialStartDegrees, DialSweepDegrees * fraction, arc);

            // The value is whole text per level (0% to 100%), so the glyph cache serves every frame after the first showing of a level.
            TextMiddle(SettingsLabels.Volume(level), cx, cy + valueOffsetY, MathF.Round(diameter * 0.26f), muted ? C.Faint : C.Text, Skin.Type.NumberFace, FontWeight.Bold, TextAlign.Centre, tabular: true);
        }
    }
}
