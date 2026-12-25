using System;

namespace OpenRT.Graphics.Shaders
{
    /// <summary>
    /// The fragment shaders. Each has a pipeline of its own, and every quad is drawn with one of them. Where the processor
    /// draws the picture, a pixel pays for the size of the shader that draws it, not only for the branch it takes, so shapes
    /// that need much code of their own get a shader of their own (docs/testing.md, "Translated shaders", says how to add
    /// one). A graphics chip hardly shows that cost.
    /// </summary>
    public enum FragmentShaderKind
    {
        /// <summary>Textures and the single shapes, types 0 to 14.</summary>
        Single,

        /// <summary>The shapes of several layers (<see cref="OpenRT.Graphics.LayeredShapes"/>).</summary>
        Layered
    }

    /// <summary>
    /// The shaders in Vulkan GLSL: one vertex shader and the fragment shaders of <see cref="FragmentShaderKind"/>. The game
    /// loads translations of them (<see cref="TranslatedShaders"/>), which are renewed after every change here;
    /// docs/testing.md says how.
    /// </summary>
    public static class ShaderSources
    {
        /// <summary>The whole source of one fragment shader.</summary>
        public static string Fragment(FragmentShaderKind kind) => kind switch
        {
            FragmentShaderKind.Single => FragmentStart + SharedFunctions + SingleShapes,
            FragmentShaderKind.Layered => FragmentStart + SharedFunctions + LayeredShapeFunctions,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "There is no such fragment shader.")
        };

        public const string VertexShader = @"
#version 450

layout(location = 0) in vec2 Position;
layout(location = 1) in vec2 TexCoords;
layout(location = 2) in vec4 Color;
layout(location = 3) in float ShapeType;
layout(location = 4) in float ExtraParam;
layout(location = 5) in float Stroke;

layout(location = 0) out vec2 fsin_TexCoords;
layout(location = 1) out vec4 fsin_Color;
layout(location = 2) out flat int fsin_ShapeType;
layout(location = 3) out float fsin_ExtraParam;
layout(location = 4) out float fsin_Stroke;

layout(set = 0, binding = 0) uniform ProjectionBuffer
{
    mat4 Projection;
};

void main()
{
    gl_Position = Projection * vec4(Position, 0.0, 1.0);
    fsin_TexCoords = TexCoords;
    fsin_Color = Color;
    fsin_ShapeType = int(ShapeType);
    fsin_ExtraParam = ExtraParam;
    fsin_Stroke = Stroke;
}
";

        // What every fragment shader starts with. The inputs are the vertex shader's outputs. Direct3D matches the two stages
        // by their places in this list, and the translation drops the inputs a shader does not read, so what a fragment
        // shader reads has to be the first of them.
        private const string FragmentStart = @"
#version 450

layout(location = 0) in vec2 fsin_TexCoords;
layout(location = 1) in vec4 fsin_Color;
layout(location = 2) in flat int fsin_ShapeType;
layout(location = 3) in float fsin_ExtraParam;
layout(location = 4) in float fsin_Stroke;

layout(location = 0) out vec4 fsout_Color;
";

        // What more than one fragment shader calls. A function that only one of them calls stands in that shader's text.
        private const string SharedFunctions = @"
float sdDiamond(vec2 p, float r)
{
    return (abs(p.x) + abs(p.y)) - r;
}

float sdCapsuleLocal(vec2 p, float halfLength, float radius)
{
    return length(vec2(p.x - clamp(p.x, -halfLength, halfLength), p.y)) - radius;
}

// How much of the pixel lies inside a distance function's edge.
float coverage(float dist)
{
    float delta = max(length(vec2(dFdx(dist), dFdy(dist))), 0.001);
    return clamp(0.5 - dist / delta, 0.0, 1.0);
}
";

        // FragmentShaderKind.Single.
        private const string SingleShapes = @"
layout(set = 1, binding = 0) uniform texture2D MainTexture;
layout(set = 1, binding = 1) uniform sampler MainSampler;

// Signed Distance Field (SDF) Primitives
float sdHeart(vec2 p)
{
    p.x = abs(p.x);
    if (p.y + p.x > 1.0)
        return sqrt(dot(p - vec2(0.25, 0.75), p - vec2(0.25, 0.75))) - sqrt(2.0)/4.0;
    return sqrt(min(dot(p - vec2(0.0, 1.0), p - vec2(0.0, 1.0)),
                    dot(p - 0.5 * max(p.x + p.y, 0.0), p - 0.5 * max(p.x + p.y, 0.0)))) * sign(p.x - p.y);
}

float sdStar5(vec2 p, float r, float rf)
{
    const vec2 k1 = vec2(0.809016994375, -0.587785252292);
    const vec2 k2 = vec2(-k1.x, k1.y);
    p.x = abs(p.x);
    p -= 2.0 * max(dot(k1, p), 0.0) * k1;
    p -= 2.0 * max(dot(k2, p), 0.0) * k2;
    p.x = abs(p.x);
    p.y -= r;
    vec2 ba = rf * vec2(-k1.y, k1.x) - vec2(0, 1);
    float h = clamp(dot(p, ba) / dot(ba, ba), 0.0, r);
    return length(p - ba * h) * sign(p.y * ba.x - p.x * ba.y);
}

float sdHexagon(vec2 p, float r)
{
    const vec3 k = vec3(-0.866025404, 0.5, 0.577350269);
    p = abs(p);
    p -= 2.0 * min(dot(k.xy, p), 0.0) * k.xy;
    p -= vec2(clamp(p.x, -k.z * r, k.z * r), r);
    return length(p) * sign(p.y);
}

float sdTriangleIsosceles(vec2 p, vec2 q)
{
    p.x = abs(p.x);
    vec2 a = p - q * clamp(dot(p, q) / dot(q, q), 0.0, 1.0);
    vec2 b = p - q * vec2(clamp(p.x / q.x, 0.0, 1.0), 1.0);
    float k = sign(q.y);
    float d = min(dot(a, a), dot(b, b));
    float s = max(k * (p.x * q.y - p.y * q.x), k * (p.y - q.y));
    return sqrt(d) * sign(s);
}

// Shapes 12 to 14 carry their geometry in the vertex data instead of in a quad's unit square (see SdfShapes.cs).
// None of the functions below branches on per-fragment values, because the caller takes screen-space derivatives of the result.

// An arc of centerline radius 1 whose middle points along +y, with round ends of radius halfThickness (all in units of the radius).
float sdArcRound(vec2 p, float halfSweep, float halfThickness)
{
    vec2 sc = vec2(sin(halfSweep), cos(halfSweep));
    vec2 q = vec2(abs(p.x), p.y);
    float ring = abs(length(q) - 1.0);
    float cap = length(q - sc);
    float d = (sc.y * q.x > sc.x * q.y) ? cap : ring;
    // A halfSweep above 3.5 (above pi; SdfShapes.FullRingHalfSweep is 4) is a full ring with no ends.
    return (halfSweep > 3.5 ? ring : d) - halfThickness;
}

// The vector from the corner where the lines of two edges meet to the fragment, given the unit normals of the lines and the
// fragment's signed distances to them.
vec2 cornerOffset(vec2 nj, vec2 nk, float fj, float fk)
{
    float c = dot(nj, nk);
    float k = 1.0 / max(1.0 - c * c, 1e-6);
    return nj * ((fj - c * fk) * k) + nk * ((fk - c * fj) * k);
}

// Squared distance from the fragment to the segment between two corners, given the fragment's offset from each corner, the
// unit normal of the segment's line and the fragment's signed distance to that line.
float segmentDistanceSq(vec2 offsetA, vec2 offsetB, vec2 n, float f)
{
    vec2 t = vec2(-n.y, n.x);
    float ua = -dot(offsetA, t);
    float ub = -dot(offsetB, t);
    float along = max(max(min(ua, ub), -max(ua, ub)), 0.0);
    return along * along + f * f;
}

// A triangle with corners rounded by r, from the fragment's distances e to the three edge lines (positive inside). The
// rounded triangle is the triangle pulled in by r on every side, grown by r again. Each line's normal is the direction its
// distance changes fastest on screen.
float sdTriangleEdges(vec3 e, float r)
{
    vec2 n0 = normalize(vec2(dFdx(e.x), dFdy(e.x)));
    vec2 n1 = normalize(vec2(dFdx(e.y), dFdy(e.y)));
    vec2 n2 = normalize(vec2(dFdx(e.z), dFdy(e.z)));
    vec3 f = e - vec3(r);

    vec2 o0 = cornerOffset(n1, n2, f.y, f.z);
    vec2 o1 = cornerOffset(n2, n0, f.z, f.x);
    vec2 o2 = cornerOffset(n0, n1, f.x, f.y);
    float d2 = min(segmentDistanceSq(o1, o2, n0, f.x), min(segmentDistanceSq(o2, o0, n1, f.y), segmentDistanceSq(o0, o1, n2, f.z)));

    bool insidePulledIn = min(f.x, min(f.y, f.z)) >= 0.0;
    return insidePulledIn ? -min(e.x, min(e.y, e.z)) : sqrt(d2) - r;
}

float evalShapeSDF(vec2 p, int shapeType, float r)
{
    if (shapeType == 1) // Circle
    {
        return length(p) - r;
    }
    else if (shapeType == 2) // Rounded Rectangle
    {
        vec2 b = vec2(r * 0.80);
        vec2 q = abs(p) - b;
        return min(max(q.x, q.y), 0.0) + length(max(q, vec2(0.0))) - (r * 0.20);
    }
    else if (shapeType == 3) // Heart
    {
        // The heart's lobes fill 0.936 of the radius sideways and its point sits 0.775 below the key's centre, so it is wider
        // than the distance function's heart (0.6 wide by 1.1 tall, point at the origin, lobes up). The stretch is not uniform, so the
        // distance is scaled by the geometric mean of the two stretches: an outline is within 10% of its width everywhere.
        // Every length follows r, so a cutout's heart is a smaller copy of the outer one.
        float u = max(r, 0.01) / 0.46;
        vec2 hp = vec2(p.x * 1.393, (0.3565 * u - p.y) * 1.721) / u;
        return sdHeart(hp) * (0.646 * u);
    }
    else if (shapeType == 4) // Star
    {
        // The inner radius is half the outer, as in the game's star; the ratio must not follow r, or a cutout's star
        // would have different proportions from its outer star. The distance function's star points toward +y, so y is flipped to
        // point it up the screen.
        return sdStar5(vec2(p.x, -p.y), r, 0.5);
    }
    else if (shapeType == 5) // Hexagon
    {
        // Points up and down, as the game's hexagon, with its corners on the radius. The distance function's hexagon is given
        // its flat-to-flat half width, 0.866 of the corner radius, and turned a quarter turn by swapping the axes.
        return sdHexagon(vec2(p.y, p.x), r * 0.866025404);
    }
    else if (shapeType == 6) // Diamond
    {
        return sdDiamond(p, r);
    }
    else if (shapeType == 7) // Triangle
    {
        // As the game's triangle: the point is at the top of the radius and the base, 2r wide, is 0.866r below the key's
        // centre. The distance function's triangle has its point at the origin and widens toward +y, which is down the screen.
        vec2 tp = vec2(p.x, p.y + r);
        return sdTriangleIsosceles(tp, vec2(r, r * 1.866025404));
    }
    else if (shapeType == 10) // Triangle turned half a turn about the key's centre
    {
        vec2 tp = vec2(p.x, -p.y + r);
        return sdTriangleIsosceles(tp, vec2(r, r * 1.866025404));
    }
    else if (shapeType == 8) // Fallback circular ring
    {
        return length(p) - r;
    }
    else if (shapeType == 9) // Square: 0.04 larger than the others, so a filled square covers the whole quad
    {
        vec2 q = abs(p) - vec2(r + 0.04);
        return length(max(q, vec2(0.0))) + min(max(q.x, q.y), 0.0);
    }
    return 0.0;
}

void main()
{
    vec4 texColor = texture(sampler2D(MainTexture, MainSampler), fsin_TexCoords);
    // Shapes 12 to 14 use the texture coordinates as shape data, so their sample is replaced by white.
    if (fsin_ShapeType >= 12 && fsin_ShapeType <= 14)
        texColor = vec4(1.0);
    vec4 baseColor = texColor * fsin_Color;

    vec2 p = fsin_TexCoords - vec2(0.5); // Center normalized to [-0.5, 0.5]
    float alpha = 1.0;
    float dist = 0.0;
    bool isShape = true;

    // Determine thickness for outline mode and compute safe non-clipping base radii
    float thickness = fsin_ExtraParam < -0.001 ? -fsin_ExtraParam : 0.0;
    float safeRadius = clamp(0.46 - thickness, 0.05, 0.46);

    // Shape types:
    // 0: Normal quad/textured
    // 1: Circle
    // 2: Rounded rectangle
    // 3: Heart
    // 4: Star
    // 5: Hexagon
    // 6: Diamond
    // 7: Triangle
    // 8: Annular Shape / Donut Cutout
    // 9: Square
    // 10: Triangle turned half a turn
    // 11: Rounded rectangle crossed by a soft band leaning like '/'; ExtraParam is the pixel corner radius (0 allowed) and
    //     Stroke is how far the band has crossed the quad, 0 (just left of it) to 1 (just right of it)
    // A positive Stroke on a pixel rounded rectangle draws only an outline that many pixels wide, inside its edge.
    // 12: Arc, 13: Triangle with rounded corners, 14: Capsule. Their TexCoords, ExtraParam and Stroke hold the shape (see SdfShapes.cs).

    if (fsin_ShapeType >= 1 && fsin_ShapeType <= 11)
    {
        // Special case: Pixel-accurate Rounded Rect on Cards/HUD (where ExtraParam >= 1.0 represents pixel corner radius)
        if ((fsin_ShapeType == 2 && fsin_ExtraParam >= 1.0) || fsin_ShapeType == 11)
        {
            vec2 dUvX = vec2(dFdx(fsin_TexCoords.x), dFdy(fsin_TexCoords.x));
            vec2 dUvY = vec2(dFdx(fsin_TexCoords.y), dFdy(fsin_TexCoords.y));
            vec2 pixelSize = vec2(1.0 / max(length(dUvX), 0.00001), 1.0 / max(length(dUvY), 0.00001));

            float rPix = fsin_ExtraParam;
            rPix = min(rPix, min(pixelSize.x, pixelSize.y) * 0.5);

            vec2 p_pix = (fsin_TexCoords - vec2(0.5)) * pixelSize;
            vec2 b_pix = pixelSize * 0.5 - vec2(rPix);
            vec2 q = abs(p_pix) - b_pix;
            float distPix = min(max(q.x, q.y), 0.0) + length(max(q, vec2(0.0))) - rPix;

            if (fsin_ShapeType == 2 && fsin_Stroke > 0.0)
                distPix = abs(distPix + fsin_Stroke * 0.5) - fsin_Stroke * 0.5;
            alpha = clamp(0.5 - distPix, 0.0, 1.0);

            if (fsin_ShapeType == 11)
            {
                // The band is measured along the top edge in widths of the rectangle: a line at distance s from the left
                // edge leans left by 0.55 of its height going down, so a point (u, v) lies on the line at u + lean * v.
                // The band reaches 0.30 of the width to each side of its centre and falls off linearly; its centre starts
                // that far left of the rectangle and ends that far right of it.
                float lean = 0.55 * pixelSize.y / pixelSize.x;
                float reach = 0.30;
                float along = fsin_TexCoords.x + lean * fsin_TexCoords.y;
                float centre = -reach + fsin_Stroke * (1.0 + lean + 2.0 * reach);
                alpha *= clamp(1.0 - abs(along - centre) / reach, 0.0, 1.0);
            }
            isShape = false;
        }
        else
        {
            float s_out = evalShapeSDF(p, fsin_ShapeType, safeRadius);

            if (fsin_ExtraParam < -0.001)
            {
                // Outline ring mode for all shapes (shrinking approach rings & keycap borders)
                dist = abs(s_out) - thickness;
            }
            else if (fsin_ExtraParam > 0.001 && fsin_ExtraParam < 1.0)
            {
                // Universal Annular Donut Cutout mode across all shapes (Hold Note bodies)
                float innerCutout = clamp(fsin_ExtraParam, 0.0, 0.98);
                float s_in = evalShapeSDF(p, fsin_ShapeType, safeRadius * innerCutout);
                dist = max(s_out, -s_in);
            }
            else
            {
                // Solid shape fill
                dist = s_out;
            }
        }
    }
    else if (fsin_ShapeType >= 12 && fsin_ShapeType <= 14)
    {
        float sdf;
        if (fsin_ShapeType == 12)
            sdf = sdArcRound(fsin_TexCoords, fsin_Stroke, fsin_ExtraParam);
        else if (fsin_ShapeType == 13)
            sdf = sdTriangleEdges(vec3(fsin_TexCoords, fsin_ExtraParam), fsin_Stroke);
        else
            sdf = sdCapsuleLocal(fsin_TexCoords, fsin_ExtraParam, fsin_Stroke);

        // An arc's distance is in units of its radius, so its change per pixel can lie far below the 0.001 floor the quad
        // shapes use (0.001 at a radius of 1000 pixels); the floor here only keeps the division finite.
        float edgeWidth = max(length(vec2(dFdx(sdf), dFdy(sdf))), 1e-6);
        alpha = clamp(0.5 - sdf / edgeWidth, 0.0, 1.0);
        isShape = false;
    }
    else
    {
        isShape = false;
    }

    if (isShape)
        alpha = coverage(dist);

    if (alpha <= 0.001)
        discard;

    fsout_Color = vec4(baseColor.rgb, baseColor.a * alpha);
}
";

        // FragmentShaderKind.Layered: several layers on each other, drawn from one quad and blended here (see
        // LayeredShapes.cs). Each layer has its own distance and edge, so it looks as it does drawn on its own.
        private const string LayeredShapeFunctions = @"
float sdSegment(vec2 p, vec2 a, vec2 b)
{
    vec2 pa = p - a;
    vec2 ba = b - a;
    float h = clamp(dot(pa, ba) / dot(ba, ba), 0.0, 1.0);
    return length(pa - ba * h);
}

// A broad arrow that points up the screen and fills a square of half side r: two legs at 45 degrees from the tip and a
// stem, all of one width with round ends.
float sdArrow(vec2 p, float r)
{
    float c = r * 0.34;
    vec2 tip = vec2(0.0, c - r);
    p.x = abs(p.x);
    return min(sdSegment(p, tip, vec2(r - c, 0.0)), sdSegment(p, tip, vec2(0.0, r - c))) - c;
}

// A square standing on a corner, with round corners, whose corners reach r from the centre.
float sdRoundDiamond(vec2 p, float r)
{
    float corner = r * 0.24;
    float halfSide = (r + corner * 0.41421356) * 0.70710678;
    vec2 q = vec2(abs(p.x + p.y), abs(p.y - p.x)) * 0.70710678 - vec2(halfSide - corner);
    return length(max(q, vec2(0.0))) + min(max(q.x, q.y), 0.0) - corner;
}

// Lays a colour over the layers so far, which are premultiplied.
vec4 over(vec4 under, vec3 colour, float alpha)
{
    return vec4(colour * alpha, alpha) + under * (1.0 - alpha);
}

// The coverage of an outline twice the thickness wide inside the edge. An arrow or a rounded diamond is not the same
// form when made smaller, so an outline is measured inside the full-size edge.
float outlineCoverage(float dist, float thickness)
{
    return coverage(abs(dist + thickness) - thickness);
}

// The forms of LayeredForm: circle, diamond, arrow, disc with a hole, rounded diamond with a hole.
// One way out, here and in layeredShape: the Direct3D translation turns an early return into a loop, and its compiler
// can refuse screen derivatives there.
float formDistance(vec2 p, int form, float r)
{
    float dist;
    if (form == 1) dist = sdDiamond(p, r);
    else if (form == 2) dist = sdArrow(p, r);
    else if (form == 4) dist = sdRoundDiamond(p, r);
    else dist = length(p) - r;
    return dist;
}

// Eight bits a channel: red and green in one number, blue and alpha in the other.
vec4 unpackColour(float redGreen, float blueAlpha)
{
    float a = floor(redGreen + 0.5);
    float b = floor(blueAlpha + 0.5);
    return vec4(floor(a / 256.0), mod(a, 256.0), floor(b / 256.0), mod(b, 256.0)) / 255.0;
}

// A note: the fill, a white rim and a black edge. A hole is 0.3 of the note; under it a dark tint of the fill, 0.34 of
// the note, keeps what lies under a note, such as a long note's body, from filling half of it.
vec4 noteLayers(vec2 p, int form, vec4 fill, float rim, float edge, float opacity)
{
    bool holed = form >= 3;
    float dist = formDistance(p, form, 0.46);
    float body = dist;
    vec4 layers = vec4(0.0);
    if (holed)
    {
        layers = over(layers, fill.rgb * 0.14, fill.a * coverage(formDistance(p, form, 0.46 * 0.34)));
        body = max(dist, -formDistance(p, form, 0.46 * 0.3));
    }
    layers = over(layers, fill.rgb, fill.a * coverage(body));
    layers = over(layers, vec3(1.0), 0.55 * opacity * outlineCoverage(dist, rim));
    // The hole's rim runs along a form of 0.3 of the note and twice the rim's width: a radius of 0.138 + 2 rim.
    if (holed)
        layers = over(layers, vec3(1.0), 0.55 * opacity * outlineCoverage(formDistance(p, form, 0.46 * 0.3 + 2.0 * rim), rim));
    return over(layers, vec3(0.0), 0.45 * opacity * outlineCoverage(dist, edge));
}

// A filled form with an outline, around its hole too.
vec4 ringedLayers(vec2 p, int form, vec4 fill, vec4 outline, float thickness)
{
    bool holed = form >= 3;
    float dist = formDistance(p, form, 0.46);
    float body = dist;
    if (holed)
        body = max(dist, -formDistance(p, form, 0.46 * 0.3));
    vec4 layers = over(vec4(0.0), fill.rgb, fill.a * coverage(body));
    layers = over(layers, outline.rgb, outline.a * outlineCoverage(dist, thickness));
    if (holed)
        layers = over(layers, outline.rgb, outline.a * outlineCoverage(formDistance(p, form, 0.46 * 0.3 + 2.0 * thickness), thickness));
    return layers;
}

// Whether a pixel lies between the two hard edges of a quad along one axis, decided as the rasterizer decides for a quad
// of its own: it rounds corners to 1/256 of a pixel, so a centre within half of that past the low edge is inside, and
// one within half of that before the high edge is outside.
float between(float at, float low, float high)
{
    float rounding = length(vec2(dFdx(at), dFdy(at))) / 512.0;
    return step(low - rounding, at) * (1.0 - step(high - rounding, at));
}

// An eight-pointed star of a square and a diamond, a dark middle and a white cross. Lengths are shares of the mine's
// width, which is 0.92 of the texture square: the square is 0.73, the middle 0.62, each arm of the cross 0.14.
vec4 mineLayers(vec2 p, vec4 colour, float halfStroke, float opacity)
{
    float side = 0.73 * 0.46;
    vec2 q = abs(p) - vec2(side);
    float square = coverage(length(max(q, vec2(0.0))) + min(max(q.x, q.y), 0.0))
        * between(p.x, -side, side) * between(p.y, -side, side);
    vec4 layers = over(vec4(0.0), colour.rgb, colour.a * square);
    layers = over(layers, colour.rgb, colour.a * coverage(sdDiamond(p, 0.46)));
    layers = over(layers, colour.rgb * vec3(0.20, 0.16, 0.18), opacity * coverage(length(p) - 0.62 * 0.46));
    // Along the two diagonals, x along one stroke and y along the other.
    vec2 turned = vec2(p.x + p.y, p.y - p.x) * 0.70710678;
    float halfArm = 0.14 * 0.92 * 1.41421356;
    layers = over(layers, vec3(1.0), 0.98 * opacity * coverage(sdCapsuleLocal(turned, halfArm, halfStroke)));
    return over(layers, vec3(1.0), 0.98 * opacity * coverage(sdCapsuleLocal(turned.yx, halfArm, halfStroke)));
}

// An upright rectangle with a border on its left and right, without antialiasing, as a plain quad has none.
vec4 borderedLayers(float across, vec4 fill, vec4 edge, float border)
{
    vec4 layers = over(vec4(0.0), edge.rgb, edge.a);
    return over(layers, fill.rgb, fill.a * between(across, border, 1.0 - border));
}

// The shape type is the kind plus 16 times one measure in whole steps. Kinds 0 to 4 are a note of that form, 5 to 9 a
// filled and outlined one, 10 a mine, 11 a bordered rectangle.
vec4 layeredShape()
{
    int kind = fsin_ShapeType % 16;
    float measure = float(fsin_ShapeType / 16);
    vec2 p = fsin_TexCoords - vec2(0.5);

    vec4 layers;
    if (kind < 5)
        layers = noteLayers(p, kind, fsin_Color, fsin_ExtraParam, measure / 262144.0, fsin_Stroke);
    else if (kind < 10)
        layers = ringedLayers(p, kind - 5, fsin_Color, unpackColour(fsin_ExtraParam, fsin_Stroke), measure / 262144.0);
    else if (kind == 10)
        layers = mineLayers(p, fsin_Color, fsin_ExtraParam, fsin_Stroke);
    else
        layers = borderedLayers(fsin_TexCoords.x, fsin_Color, unpackColour(fsin_ExtraParam, fsin_Stroke), measure / 65536.0);
    return layers;
}

void main()
{
    vec4 layers = layeredShape();
    if (layers.a <= 0.001)
        discard;

    fsout_Color = vec4(layers.rgb / layers.a, layers.a);
}
";
    }
}
