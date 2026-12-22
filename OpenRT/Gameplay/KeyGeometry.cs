using System;
using System.Numerics;
using OpenRT.Graphics.Fonts;

namespace OpenRT.Gameplay
{
    /// <summary>
    /// The size and motion rules of the gameplay keyboard's keys, as Rhythm Typer draws them. All lengths are pixels on the
    /// current canvas; <c>canvasScale</c> is the canvas width over 1920 (the game's 1080p canvas is scale 1).
    /// </summary>
    public static class KeyGeometry
    {
        /// <summary>
        /// The drawn half-size of a shape as a fraction of its quad, which the shape shader reads from the same number. Most
        /// shapes leave a margin for edge smoothing; the square (shape 9) fills the quad to its edge.
        /// </summary>
        public static float ShapeExtent(float shapeIndex) => shapeIndex == 9f ? 0.5f : 0.46f;

        /// <summary>
        /// The radius the game draws a key's shape with: half the key's size less 1 px, on the canvas. Never negative.
        /// </summary>
        public static float DrawnRadius(float keySizePx, float canvasScale) => Math.Max(0f, keySizePx * 0.5f - canvasScale);

        /// <summary>The side of the square quad that makes the shape shader fill a shape out to <paramref name="radius"/>.</summary>
        public static float FillQuadSide(float radius, float shapeIndex) => radius / ShapeExtent(shapeIndex);

        /// <summary>
        /// The quad and shader thickness that stroke a shape <paramref name="strokePx"/> wide with the stroke's centre line on
        /// <paramref name="radius"/>, as a canvas stroke does. The shader draws an outline whose outer edge sits at the shape
        /// extent of the quad and whose width is twice its thickness parameter, a fraction of the quad.
        /// </summary>
        /// <param name="maxThickness">Past this the outline fills most of the quad, so a very thick stroke on a tiny shape is capped.</param>
        public static (float QuadSide, float Thickness) StrokeQuad(float radius, float strokePx, float shapeIndex, float maxThickness = 0.2f)
        {
            float side = (radius + strokePx * 0.5f) / ShapeExtent(shapeIndex);
            return (side, Math.Min(strokePx / (2f * side), maxThickness));
        }

        /// <summary>
        /// Where a key's label sits on its shape and how much room it has there, both in units of the shape's drawn radius:
        /// <see cref="CentreY"/> is the label centre's offset from the key's centre (positive is down) and
        /// <see cref="FitRadius"/> is the radius of the circle around that centre that lies inside the shape.
        /// </summary>
        public readonly record struct LabelSpot(float CentreY, float FitRadius);

        /// <summary>
        /// The label spot of each shape: the centre and radius of the largest circle inside the shape as the shader draws it.
        /// The circle, not the area's centroid, because the fit rule below keeps a label inside that same circle, so a label
        /// that fits is inside the shape wherever its corners fall. The numbers come from sampling the shape shader's
        /// distance function over the quad (400 by 400 points, clipped to the quad as the shader clips it) in units of the
        /// drawn radius:
        /// <list type="bullet">
        /// <item>Circle, rounded square and square are symmetric about the key's centre and touch the circle of the drawn
        /// radius, so they keep the centre.</item>
        /// <item>The hexagon's corners are on the radius at the top and bottom; its flat sides are 0.866 of the radius
        /// from the centre, which is the circle's radius.</item>
        /// <item>The diamond's inscribed circle is 1/sqrt(2) of its radius.</item>
        /// <item>The star's tips are lopsided (its bounding box is not centred) but its filled area and inscribed circle are
        /// centred; the circle reaches its concave corners at half the radius.</item>
        /// <item>The heart's lobes and point sit 0.62 above and 0.77 below the centre; its inscribed circle is centred
        /// 0.03 below it (the centroid is 0.06 above it).</item>
        /// <item>The triangle's base is 0.87 below the centre and its point 1.0 above, so its inscribed circle is centred
        /// 0.27 below it; the triangle turned half a turn is the mirror image, 0.27 above.</item>
        /// </list>
        /// The rows follow the shapes as the shader draws them; a change to a shape there needs its row derived again.
        /// </summary>
        public static LabelSpot LabelSpotOf(float shapeIndex) => (int)shapeIndex switch
        {
            3 => new LabelSpot(0.03f, 0.58f),
            4 => new LabelSpot(0f, 0.50f),
            5 => new LabelSpot(0f, 0.86f),
            6 => new LabelSpot(0f, 0.70f),
            7 => new LabelSpot(0.27f, 0.59f),
            10 => new LabelSpot(-0.27f, 0.59f),
            _ => new LabelSpot(0f, 1f)
        };

        /// <summary>The fraction of <see cref="LabelSpot.FitRadius"/> a label's corners may reach, which leaves a gap to the border.</summary>
        public const float LabelFitMargin = 0.9f;

        /// <summary>The point of a key at <paramref name="keyCentre"/> that its label is centred on.</summary>
        /// <param name="radius">The shape's drawn radius in pixels, including the press animation's scale.</param>
        public static Vector2 LabelCentre(Vector2 keyCentre, float radius, float shapeIndex) =>
            new(keyCentre.X, keyCentre.Y + LabelSpotOf(shapeIndex).CentreY * radius);

        /// <summary>
        /// The factor, at most 1, that shrinks a label whose ink box is <paramref name="inkWidth"/> by
        /// <paramref name="inkHeight"/> pixels so that the box's corners stay inside the shape's label circle. It depends
        /// only on the ratio of the box to <paramref name="radius"/>, so a key shrunk by the press animation keeps its
        /// label's fit.
        /// </summary>
        public static float LabelFitScale(float inkWidth, float inkHeight, float radius, float shapeIndex)
        {
            float halfDiagonal = 0.5f * MathF.Sqrt(inkWidth * inkWidth + inkHeight * inkHeight);
            if (!(halfDiagonal > 0f) || !(radius > 0f)) return 1f;
            float room = LabelFitMargin * LabelSpotOf(shapeIndex).FitRadius * radius;
            return Math.Min(1f, room / halfDiagonal);
        }

        /// <summary>
        /// Whether a label sits by the height of a capital letter: when it holds a capital letter or a digit, so the
        /// keys of a row share one baseline whatever tails or brackets their glyphs have. Other labels (punctuation,
        /// lower case) sit by the box that bounds their ink.
        /// </summary>
        public static bool LabelUsesCapitalHeight(string label)
        {
            foreach (char c in label)
            {
                if (char.IsUpper(c) || char.IsDigit(c)) return true;
            }
            return false;
        }

        /// <summary>
        /// The ink box of a label's text that its centre and fit are taken from: its horizontal extent is always the drawn
        /// glyphs', and its vertical extent is the capital height for a label <see cref="LabelUsesCapitalHeight"/> accepts.
        /// All values are in the text texture's pixels.
        /// </summary>
        public static InkBox LabelBox(string label, InkBox ink, (float Top, float Bottom) capital) =>
            LabelUsesCapitalHeight(label) ? new InkBox(ink.Left, capital.Top, ink.Right, capital.Bottom) : ink;

        /// <summary>
        /// How far from a text texture's top left its label's centre is, which is where the texture's corner must move
        /// from the label's target point.
        /// </summary>
        public static Vector2 LabelCentreInTexture(InkBox box) => new((box.Left + box.Right) * 0.5f, (box.Top + box.Bottom) * 0.5f);

        /// <summary>
        /// How far a key of the given <paramref name="column"/> (0-9) moves sideways when the keyboard is split: columns 0-4
        /// move left and 5-9 move right by half of the gap, which is <paramref name="split"/> key pitches
        /// (<paramref name="pitchPx"/> pixels each).
        /// </summary>
        public static float SplitShift(float split, float pitchPx, int column) => (column >= 5 ? 0.5f : -0.5f) * split * pitchPx;

        /// <summary>Milliseconds a key takes to shrink when pressed.</summary>
        public const double PressShrinkMs = 50.0;

        /// <summary>Milliseconds a key takes to grow back when released.</summary>
        public const double ReleaseGrowMs = 100.0;

        /// <summary>
        /// The key press animation's scale about the key's centre: a pressed key shrinks from 1 to 0.9 over
        /// <see cref="PressShrinkMs"/>, a released one grows from 0.9 to 1 over <see cref="ReleaseGrowMs"/>. A release
        /// starts at 0.9 whatever the press had reached, as in the game.
        /// </summary>
        /// <param name="elapsedChartMs">Chart time since the key last changed state, so the playback rate already applies.</param>
        public static float PressScale(bool pressed, double elapsedChartMs)
        {
            double t = Math.Max(0.0, elapsedChartMs);
            return pressed
                ? (float)(1.0 - 0.1 * Math.Min(1.0, t / PressShrinkMs))
                : (float)(0.9 + 0.1 * Math.Min(1.0, t / ReleaseGrowMs));
        }

        /// <summary>The scale a held key rests at: <see cref="PressScale"/> of a pressed key once <see cref="PressShrinkMs"/> have passed.</summary>
        public const float PressedRestScale = 0.9f;

        /// <summary>
        /// How a key's label follows the press animation without a new rasterisation in every frame of it: the label is
        /// rasterised at one of the two scales a key rests at (<see cref="PressedRestScale"/> and 1, whichever is nearer to
        /// <paramref name="pressScale"/>), and the texture is drawn scaled by the rest of the way. At a resting scale the draw
        /// scale is exactly 1, so a resting label is the unscaled texture; only the 50 and 100 ms of the animation draw a scaled
        /// one, by at most about 5%.
        /// </summary>
        /// <param name="pressScale">The key's <see cref="PressScale"/>, 1 when the animation is off.</param>
        public static (float RasterScale, float DrawScale) LabelRaster(float pressScale)
        {
            float raster = pressScale <= (PressedRestScale + 1f) * 0.5f ? PressedRestScale : 1f;
            float draw = pressScale / raster;
            // A float that is a hair off its rest scale must still draw the unscaled texture.
            return (raster, MathF.Abs(draw - 1f) < 1e-5f ? 1f : draw);
        }

        /// <summary>
        /// The blur radius, in pixels at 1080p, of the glow a hit leaves on its key: it starts at the player's hit glow
        /// setting (<paramref name="hitGlowPercent"/>, 0-100) and falls linearly to nothing over
        /// <paramref name="durationMs"/>. Returns 0 once the value is down to 1 or less, as the game stops drawing the glow
        /// there, and for a setting of 0.
        /// </summary>
        /// <param name="elapsedChartMs">Chart time since the hit, so the playback rate already applies.</param>
        /// <param name="durationMs">Chart milliseconds the glow lasts; the game takes it from the note fade-out setting, unscaled by the rate.</param>
        public static float HitGlowBlur(double elapsedChartMs, double durationMs, float hitGlowPercent)
        {
            if (!(durationMs > 0.0) || !(hitGlowPercent > 0f)) return 0f;
            double faded = 1.0 - Math.Min(1.0, Math.Max(0.0, elapsedChartMs) / durationMs);
            double blur = 100.0 * faded * Math.Min(hitGlowPercent, 100f) / 100.0;
            return blur > 1.0 ? (float)blur : 0f;
        }

        /// <summary>Blur radius of a full-strength press glow, the halo's reference width; a hit glow's blur can exceed it.</summary>
        public const float FullHaloBlurPx = 75f;

        /// <summary>
        /// How far a key's glow halo reaches past the key's edge: 0.12 of the key's size at <paramref name="strength"/> 1 (a full
        /// press glow, <see cref="FullHaloBlurPx"/>). It is also how far above the top row the keyboard's drawing reaches.
        /// </summary>
        public static float PressHaloPad(float keySizePx, float strength) => keySizePx * 0.12f * strength;

        /// <summary>
        /// A key's opacity: pressed keys are fully opaque; an idle key shows <paramref name="appearingKeysOpacity"/> (0-1)
        /// plus the rest of the way to opaque in proportion to its note's approach alpha.
        /// </summary>
        public static float KeyAlpha(bool pressed, float appearingKeysOpacity, float approachAlpha)
        {
            if (pressed) return 1f;
            float idle = Math.Clamp(appearingKeysOpacity, 0f, 1f);
            return Math.Clamp(idle + (1f - idle) * approachAlpha, 0f, 1f);
        }
    }
}
