#version 330

uniform sampler2D MainTexture;

flat in int vdspv_fsin2;
in vec2 vdspv_fsin0;
in vec4 vdspv_fsin1;
in float vdspv_fsin3;
in float vdspv_fsin4;
layout(location = 0) out vec4 fsout_Color;

float sdDiamond(vec2 p, float r)
{
    return (abs(p.x) + abs(p.y)) - r;
}

float sdSegment(vec2 p, vec2 a, vec2 b)
{
    vec2 pa = p - a;
    vec2 ba = b - a;
    float h = clamp(dot(pa, ba) / dot(ba, ba), 0.0, 1.0);
    return length(pa - (ba * h));
}

float sdArrow(inout vec2 p, float r)
{
    float c = r * 0.3400000035762786865234375;
    vec2 tip = vec2(0.0, c - r);
    p.x = abs(p.x);
    vec2 param = p;
    vec2 param_1 = tip;
    vec2 param_2 = vec2(r - c, 0.0);
    vec2 param_3 = p;
    vec2 param_4 = tip;
    vec2 param_5 = vec2(0.0, r - c);
    return min(sdSegment(param, param_1, param_2), sdSegment(param_3, param_4, param_5)) - c;
}

float sdRoundDiamond(vec2 p, float r)
{
    float corner = r * 0.23999999463558197021484375;
    float halfSide = (r + (corner * 0.4142135679721832275390625)) * 0.707106769084930419921875;
    vec2 q = (vec2(abs(p.x + p.y), abs(p.y - p.x)) * 0.707106769084930419921875) - vec2(halfSide - corner);
    return (length(max(q, vec2(0.0))) + min(max(q.x, q.y), 0.0)) - corner;
}

float formDistance(vec2 p, int form, float r)
{
    float dist;
    if (form == 1)
    {
        vec2 param = p;
        float param_1 = r;
        dist = sdDiamond(param, param_1);
    }
    else
    {
        if (form == 2)
        {
            vec2 param_2 = p;
            float param_3 = r;
            float _1059 = sdArrow(param_2, param_3);
            dist = _1059;
        }
        else
        {
            if (form == 4)
            {
                vec2 param_4 = p;
                float param_5 = r;
                dist = sdRoundDiamond(param_4, param_5);
            }
            else
            {
                dist = length(p) - r;
            }
        }
    }
    return dist;
}

float coverage(float dist)
{
    float delta = max(length(vec2(dFdx(dist), dFdy(dist))), 0.001000000047497451305389404296875);
    return clamp(0.5 - (dist / delta), 0.0, 1.0);
}

vec4 over(vec4 under, vec3 colour, float alpha)
{
    return vec4(colour * alpha, alpha) + (under * (1.0 - alpha));
}

float outlineCoverage(float dist, float thickness)
{
    float param = abs(dist + thickness) - thickness;
    return coverage(param);
}

vec4 noteLayers(vec2 p, int form, vec4 fill, float rim, float edge, float opacity)
{
    bool holed = form >= 3;
    vec2 param = p;
    int param_1 = form;
    float param_2 = 0.4600000083446502685546875;
    float dist = formDistance(param, param_1, param_2);
    float body = dist;
    vec4 layers = vec4(0.0);
    if (holed)
    {
        vec2 param_3 = p;
        int param_4 = form;
        float param_5 = 0.1563999950885772705078125;
        float param_6 = formDistance(param_3, param_4, param_5);
        vec4 param_7 = layers;
        vec3 param_8 = fill.xyz * 0.14000000059604644775390625;
        float param_9 = fill.w * coverage(param_6);
        layers = over(param_7, param_8, param_9);
        vec2 param_10 = p;
        int param_11 = form;
        float param_12 = 0.13799999654293060302734375;
        body = max(dist, -formDistance(param_10, param_11, param_12));
    }
    float param_13 = body;
    vec4 param_14 = layers;
    vec3 param_15 = fill.xyz;
    float param_16 = fill.w * coverage(param_13);
    layers = over(param_14, param_15, param_16);
    float param_17 = dist;
    float param_18 = rim;
    vec4 param_19 = layers;
    vec3 param_20 = vec3(1.0);
    float param_21 = (0.550000011920928955078125 * opacity) * outlineCoverage(param_17, param_18);
    layers = over(param_19, param_20, param_21);
    if (holed)
    {
        vec2 param_22 = p;
        int param_23 = form;
        float param_24 = 0.13799999654293060302734375 + (2.0 * rim);
        float param_25 = formDistance(param_22, param_23, param_24);
        float param_26 = rim;
        vec4 param_27 = layers;
        vec3 param_28 = vec3(1.0);
        float param_29 = (0.550000011920928955078125 * opacity) * outlineCoverage(param_25, param_26);
        layers = over(param_27, param_28, param_29);
    }
    float param_30 = dist;
    float param_31 = edge;
    vec4 param_32 = layers;
    vec3 param_33 = vec3(0.0);
    float param_34 = (0.449999988079071044921875 * opacity) * outlineCoverage(param_30, param_31);
    return over(param_32, param_33, param_34);
}

vec4 unpackColour(float redGreen, float blueAlpha)
{
    float a = floor(redGreen + 0.5);
    float b = floor(blueAlpha + 0.5);
    return vec4(floor(a / 256.0), mod(a, 256.0), floor(b / 256.0), mod(b, 256.0)) / vec4(255.0);
}

vec4 ringedLayers(vec2 p, int form, vec4 fill, vec4 outline, float thickness)
{
    bool holed = form >= 3;
    vec2 param = p;
    int param_1 = form;
    float param_2 = 0.4600000083446502685546875;
    float dist = formDistance(param, param_1, param_2);
    float body = dist;
    if (holed)
    {
        vec2 param_3 = p;
        int param_4 = form;
        float param_5 = 0.13799999654293060302734375;
        body = max(dist, -formDistance(param_3, param_4, param_5));
    }
    float param_6 = body;
    vec4 param_7 = vec4(0.0);
    vec3 param_8 = fill.xyz;
    float param_9 = fill.w * coverage(param_6);
    vec4 layers = over(param_7, param_8, param_9);
    float param_10 = dist;
    float param_11 = thickness;
    vec4 param_12 = layers;
    vec3 param_13 = outline.xyz;
    float param_14 = outline.w * outlineCoverage(param_10, param_11);
    layers = over(param_12, param_13, param_14);
    if (holed)
    {
        vec2 param_15 = p;
        int param_16 = form;
        float param_17 = 0.13799999654293060302734375 + (2.0 * thickness);
        float param_18 = formDistance(param_15, param_16, param_17);
        float param_19 = thickness;
        vec4 param_20 = layers;
        vec3 param_21 = outline.xyz;
        float param_22 = outline.w * outlineCoverage(param_18, param_19);
        layers = over(param_20, param_21, param_22);
    }
    return layers;
}

float between(float at, float low, float high)
{
    float rounding = length(vec2(dFdx(at), dFdy(at))) / 512.0;
    return step(low - rounding, at) * (1.0 - step(high - rounding, at));
}

float sdCapsuleLocal(vec2 p, float halfLength, float radius)
{
    return length(vec2(p.x - clamp(p.x, -halfLength, halfLength), p.y)) - radius;
}

vec4 mineLayers(vec2 p, vec4 colour, float halfStroke, float opacity)
{
    float side = 0.335799992084503173828125;
    vec2 q = abs(p) - vec2(side);
    float param = length(max(q, vec2(0.0))) + min(max(q.x, q.y), 0.0);
    float param_1 = p.x;
    float param_2 = -side;
    float param_3 = side;
    float param_4 = p.y;
    float param_5 = -side;
    float param_6 = side;
    float square = (coverage(param) * between(param_1, param_2, param_3)) * between(param_4, param_5, param_6);
    vec4 param_7 = vec4(0.0);
    vec3 param_8 = colour.xyz;
    float param_9 = colour.w * square;
    vec4 layers = over(param_7, param_8, param_9);
    vec2 param_10 = p;
    float param_11 = 0.4600000083446502685546875;
    float param_12 = sdDiamond(param_10, param_11);
    vec4 param_13 = layers;
    vec3 param_14 = colour.xyz;
    float param_15 = colour.w * coverage(param_12);
    layers = over(param_13, param_14, param_15);
    float param_16 = length(p) - 0.28519999980926513671875;
    vec4 param_17 = layers;
    vec3 param_18 = colour.xyz * vec3(0.20000000298023223876953125, 0.1599999964237213134765625, 0.180000007152557373046875);
    float param_19 = opacity * coverage(param_16);
    layers = over(param_17, param_18, param_19);
    vec2 turned = vec2(p.x + p.y, p.y - p.x) * 0.707106769084930419921875;
    float halfArm = 0.18215070664882659912109375;
    vec2 param_20 = turned;
    float param_21 = halfArm;
    float param_22 = halfStroke;
    float param_23 = sdCapsuleLocal(param_20, param_21, param_22);
    vec4 param_24 = layers;
    vec3 param_25 = vec3(1.0);
    float param_26 = (0.980000019073486328125 * opacity) * coverage(param_23);
    layers = over(param_24, param_25, param_26);
    vec2 param_27 = turned.yx;
    float param_28 = halfArm;
    float param_29 = halfStroke;
    float param_30 = sdCapsuleLocal(param_27, param_28, param_29);
    vec4 param_31 = layers;
    vec3 param_32 = vec3(1.0);
    float param_33 = (0.980000019073486328125 * opacity) * coverage(param_30);
    return over(param_31, param_32, param_33);
}

vec4 borderedLayers(float across, vec4 fill, vec4 edge, float border)
{
    vec4 param = vec4(0.0);
    vec3 param_1 = edge.xyz;
    float param_2 = edge.w;
    vec4 layers = over(param, param_1, param_2);
    float param_3 = across;
    float param_4 = border;
    float param_5 = 1.0 - border;
    vec4 param_6 = layers;
    vec3 param_7 = fill.xyz;
    float param_8 = fill.w * between(param_3, param_4, param_5);
    return over(param_6, param_7, param_8);
}

vec4 layeredShape()
{
    int code = vdspv_fsin2 - 15;
    int kind = code % 16;
    float measure = float(code / 16);
    vec2 p = vdspv_fsin0 - vec2(0.5);
    vec4 layers;
    if (kind < 5)
    {
        vec2 param = p;
        int param_1 = kind;
        vec4 param_2 = vdspv_fsin1;
        float param_3 = vdspv_fsin3;
        float param_4 = measure / 262144.0;
        float param_5 = vdspv_fsin4;
        layers = noteLayers(param, param_1, param_2, param_3, param_4, param_5);
    }
    else
    {
        if (kind < 10)
        {
            float param_6 = vdspv_fsin3;
            float param_7 = vdspv_fsin4;
            vec2 param_8 = p;
            int param_9 = kind - 5;
            vec4 param_10 = vdspv_fsin1;
            vec4 param_11 = unpackColour(param_6, param_7);
            float param_12 = measure / 262144.0;
            layers = ringedLayers(param_8, param_9, param_10, param_11, param_12);
        }
        else
        {
            if (kind == 10)
            {
                vec2 param_13 = p;
                vec4 param_14 = vdspv_fsin1;
                float param_15 = vdspv_fsin3;
                float param_16 = vdspv_fsin4;
                layers = mineLayers(param_13, param_14, param_15, param_16);
            }
            else
            {
                float param_17 = vdspv_fsin3;
                float param_18 = vdspv_fsin4;
                float param_19 = vdspv_fsin0.x;
                vec4 param_20 = vdspv_fsin1;
                vec4 param_21 = unpackColour(param_17, param_18);
                float param_22 = measure / 65536.0;
                layers = borderedLayers(param_19, param_20, param_21, param_22);
            }
        }
    }
    return layers;
}

float sdHeart(inout vec2 p)
{
    p.x = abs(p.x);
    if ((p.y + p.x) > 1.0)
    {
        return sqrt(dot(p - vec2(0.25, 0.75), p - vec2(0.25, 0.75))) - 0.3535533845424652099609375;
    }
    return sqrt(min(dot(p - vec2(0.0, 1.0), p - vec2(0.0, 1.0)), dot(p - vec2(0.5 * max(p.x + p.y, 0.0)), p - vec2(0.5 * max(p.x + p.y, 0.0))))) * sign(p.x - p.y);
}

float sdStar5(inout vec2 p, float r, float rf)
{
    p.x = abs(p.x);
    p -= (vec2(0.809017002582550048828125, -0.587785243988037109375) * (2.0 * max(dot(vec2(0.809017002582550048828125, -0.587785243988037109375), p), 0.0)));
    p -= (vec2(-0.809017002582550048828125, -0.587785243988037109375) * (2.0 * max(dot(vec2(-0.809017002582550048828125, -0.587785243988037109375), p), 0.0)));
    p.x = abs(p.x);
    p.y -= r;
    vec2 ba = (vec2(0.587785243988037109375, 0.809017002582550048828125) * rf) - vec2(0.0, 1.0);
    float h = clamp(dot(p, ba) / dot(ba, ba), 0.0, r);
    return length(p - (ba * h)) * sign((p.y * ba.x) - (p.x * ba.y));
}

float sdHexagon(inout vec2 p, float r)
{
    p = abs(p);
    p -= (vec2(-0.866025388240814208984375, 0.5) * (2.0 * min(dot(vec2(-0.866025388240814208984375, 0.5), p), 0.0)));
    p -= vec2(clamp(p.x, (-0.57735025882720947265625) * r, 0.57735025882720947265625 * r), r);
    return length(p) * sign(p.y);
}

float sdTriangleIsosceles(inout vec2 p, vec2 q)
{
    p.x = abs(p.x);
    vec2 a = p - (q * clamp(dot(p, q) / dot(q, q), 0.0, 1.0));
    vec2 b = p - (q * vec2(clamp(p.x / q.x, 0.0, 1.0), 1.0));
    float k = sign(q.y);
    float d = min(dot(a, a), dot(b, b));
    float s = max(k * ((p.x * q.y) - (p.y * q.x)), k * (p.y - q.y));
    return sqrt(d) * sign(s);
}

float evalShapeSDF(vec2 p, int shapeType, float r)
{
    if (shapeType == 1)
    {
        return length(p) - r;
    }
    else
    {
        if (shapeType == 2)
        {
            vec2 b = vec2(r * 0.800000011920928955078125);
            vec2 q = abs(p) - b;
            return (min(max(q.x, q.y), 0.0) + length(max(q, vec2(0.0)))) - (r * 0.20000000298023223876953125);
        }
        else
        {
            if (shapeType == 3)
            {
                float u = max(r, 0.00999999977648258209228515625) / 0.4600000083446502685546875;
                vec2 hp = vec2(p.x * 1.39300000667572021484375, ((0.3564999997615814208984375 * u) - p.y) * 1.7209999561309814453125) / vec2(u);
                vec2 param = hp;
                float _859 = sdHeart(param);
                return _859 * (0.64600002765655517578125 * u);
            }
            else
            {
                if (shapeType == 4)
                {
                    vec2 param_1 = vec2(p.x, -p.y);
                    float param_2 = r;
                    float param_3 = 0.5;
                    float _881 = sdStar5(param_1, param_2, param_3);
                    return _881;
                }
                else
                {
                    if (shapeType == 5)
                    {
                        vec2 param_4 = vec2(p.y, p.x);
                        float param_5 = r * 0.866025388240814208984375;
                        float _899 = sdHexagon(param_4, param_5);
                        return _899;
                    }
                    else
                    {
                        if (shapeType == 6)
                        {
                            vec2 param_6 = p;
                            float param_7 = r;
                            return sdDiamond(param_6, param_7);
                        }
                        else
                        {
                            if (shapeType == 7)
                            {
                                vec2 tp = vec2(p.x, p.y + r);
                                vec2 param_8 = tp;
                                vec2 param_9 = vec2(r, r * 1.866025447845458984375);
                                float _935 = sdTriangleIsosceles(param_8, param_9);
                                return _935;
                            }
                            else
                            {
                                if (shapeType == 10)
                                {
                                    vec2 tp_1 = vec2(p.x, (-p.y) + r);
                                    vec2 param_10 = tp_1;
                                    vec2 param_11 = vec2(r, r * 1.866025447845458984375);
                                    float _959 = sdTriangleIsosceles(param_10, param_11);
                                    return _959;
                                }
                                else
                                {
                                    if (shapeType == 8)
                                    {
                                        return length(p) - r;
                                    }
                                    else
                                    {
                                        if (shapeType == 9)
                                        {
                                            vec2 q_1 = abs(p) - vec2(r + 0.039999999105930328369140625);
                                            return length(max(q_1, vec2(0.0))) + min(max(q_1.x, q_1.y), 0.0);
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
    }
    return 0.0;
}

float sdArcRound(vec2 p, float halfSweep, float halfThickness)
{
    vec2 sc = vec2(sin(halfSweep), cos(halfSweep));
    vec2 q = vec2(abs(p.x), p.y);
    float ring = abs(length(q) - 1.0);
    float cap = length(q - sc);
    float d = ((sc.y * q.x) > (sc.x * q.y)) ? cap : ring;
    return ((halfSweep > 3.5) ? ring : d) - halfThickness;
}

vec2 cornerOffset(vec2 nj, vec2 nk, float fj, float fk)
{
    float c = dot(nj, nk);
    float k = 1.0 / max(1.0 - (c * c), 9.9999999747524270787835121154785e-07);
    return (nj * ((fj - (c * fk)) * k)) + (nk * ((fk - (c * fj)) * k));
}

float segmentDistanceSq(vec2 offsetA, vec2 offsetB, vec2 n, float f)
{
    vec2 t = vec2(-n.y, n.x);
    float ua = -dot(offsetA, t);
    float ub = -dot(offsetB, t);
    float along = max(max(min(ua, ub), -max(ua, ub)), 0.0);
    return (along * along) + (f * f);
}

float sdTriangleEdges(vec3 e, float r)
{
    vec2 n0 = normalize(vec2(dFdx(e.x), dFdy(e.x)));
    vec2 n1 = normalize(vec2(dFdx(e.y), dFdy(e.y)));
    vec2 n2 = normalize(vec2(dFdx(e.z), dFdy(e.z)));
    vec3 f = e - vec3(r);
    vec2 param = n1;
    vec2 param_1 = n2;
    float param_2 = f.y;
    float param_3 = f.z;
    vec2 o0 = cornerOffset(param, param_1, param_2, param_3);
    vec2 param_4 = n2;
    vec2 param_5 = n0;
    float param_6 = f.z;
    float param_7 = f.x;
    vec2 o1 = cornerOffset(param_4, param_5, param_6, param_7);
    vec2 param_8 = n0;
    vec2 param_9 = n1;
    float param_10 = f.x;
    float param_11 = f.y;
    vec2 o2 = cornerOffset(param_8, param_9, param_10, param_11);
    vec2 param_12 = o1;
    vec2 param_13 = o2;
    vec2 param_14 = n0;
    float param_15 = f.x;
    vec2 param_16 = o2;
    vec2 param_17 = o0;
    vec2 param_18 = n1;
    float param_19 = f.y;
    vec2 param_20 = o0;
    vec2 param_21 = o1;
    vec2 param_22 = n2;
    float param_23 = f.z;
    float d2 = min(segmentDistanceSq(param_12, param_13, param_14, param_15), min(segmentDistanceSq(param_16, param_17, param_18, param_19), segmentDistanceSq(param_20, param_21, param_22, param_23)));
    bool insidePulledIn = min(f.x, min(f.y, f.z)) >= 0.0;
    float _657;
    if (insidePulledIn)
    {
        _657 = -min(e.x, min(e.y, e.z));
    }
    else
    {
        _657 = sqrt(d2) - r;
    }
    return _657;
}

void singleShape()
{
    vec4 texColor = texture(MainTexture, vdspv_fsin0);
    bool _1610 = vdspv_fsin2 >= 12;
    bool _1616;
    if (_1610)
    {
        _1616 = vdspv_fsin2 <= 14;
    }
    else
    {
        _1616 = _1610;
    }
    if (_1616)
    {
        texColor = vec4(1.0);
    }
    vec4 baseColor = texColor * vdspv_fsin1;
    vec2 p = vdspv_fsin0 - vec2(0.5);
    float alpha = 1.0;
    float dist = 0.0;
    bool isShape = true;
    float _1635;
    if (vdspv_fsin3 < (-0.001000000047497451305389404296875))
    {
        _1635 = -vdspv_fsin3;
    }
    else
    {
        _1635 = 0.0;
    }
    float thickness = _1635;
    float safeRadius = clamp(0.4600000083446502685546875 - thickness, 0.0500000007450580596923828125, 0.4600000083446502685546875);
    bool _1648 = vdspv_fsin2 >= 1;
    bool _1654;
    if (_1648)
    {
        _1654 = vdspv_fsin2 <= 11;
    }
    else
    {
        _1654 = _1648;
    }
    if (_1654)
    {
        bool _1658 = vdspv_fsin2 == 2;
        bool _1663;
        if (_1658)
        {
            _1663 = vdspv_fsin3 >= 1.0;
        }
        else
        {
            _1663 = _1658;
        }
        bool _1669;
        if (!_1663)
        {
            _1669 = vdspv_fsin2 == 11;
        }
        else
        {
            _1669 = _1663;
        }
        if (_1669)
        {
            vec2 dUvX = vec2(dFdx(vdspv_fsin0.x), dFdy(vdspv_fsin0.x));
            vec2 dUvY = vec2(dFdx(vdspv_fsin0.y), dFdy(vdspv_fsin0.y));
            vec2 pixelSize = vec2(1.0 / max(length(dUvX), 9.9999997473787516355514526367188e-06), 1.0 / max(length(dUvY), 9.9999997473787516355514526367188e-06));
            float rPix = vdspv_fsin3;
            rPix = min(rPix, min(pixelSize.x, pixelSize.y) * 0.5);
            vec2 p_pix = (vdspv_fsin0 - vec2(0.5)) * pixelSize;
            vec2 b_pix = (pixelSize * 0.5) - vec2(rPix);
            vec2 q = abs(p_pix) - b_pix;
            float distPix = (min(max(q.x, q.y), 0.0) + length(max(q, vec2(0.0)))) - rPix;
            bool _1739 = vdspv_fsin2 == 2;
            bool _1744;
            if (_1739)
            {
                _1744 = vdspv_fsin4 > 0.0;
            }
            else
            {
                _1744 = _1739;
            }
            if (_1744)
            {
                distPix = abs(distPix + (vdspv_fsin4 * 0.5)) - (vdspv_fsin4 * 0.5);
            }
            alpha = clamp(0.5 - distPix, 0.0, 1.0);
            if (vdspv_fsin2 == 11)
            {
                float lean = (0.550000011920928955078125 * pixelSize.y) / pixelSize.x;
                float reach = 0.300000011920928955078125;
                float along = vdspv_fsin0.x + (lean * vdspv_fsin0.y);
                float centre = (-reach) + (vdspv_fsin4 * ((1.0 + lean) + (2.0 * reach)));
                alpha *= clamp(1.0 - (abs(along - centre) / reach), 0.0, 1.0);
            }
            isShape = false;
        }
        else
        {
            vec2 param = p;
            int param_1 = vdspv_fsin2;
            float param_2 = safeRadius;
            float s_out = evalShapeSDF(param, param_1, param_2);
            if (vdspv_fsin3 < (-0.001000000047497451305389404296875))
            {
                dist = abs(s_out) - thickness;
            }
            else
            {
                bool _1820 = vdspv_fsin3 > 0.001000000047497451305389404296875;
                bool _1825;
                if (_1820)
                {
                    _1825 = vdspv_fsin3 < 1.0;
                }
                else
                {
                    _1825 = _1820;
                }
                if (_1825)
                {
                    float innerCutout = clamp(vdspv_fsin3, 0.0, 0.980000019073486328125);
                    vec2 param_3 = p;
                    int param_4 = vdspv_fsin2;
                    float param_5 = safeRadius * innerCutout;
                    float s_in = evalShapeSDF(param_3, param_4, param_5);
                    dist = max(s_out, -s_in);
                }
                else
                {
                    dist = s_out;
                }
            }
        }
    }
    else
    {
        bool _1849 = vdspv_fsin2 >= 12;
        bool _1854;
        if (_1849)
        {
            _1854 = vdspv_fsin2 <= 14;
        }
        else
        {
            _1854 = _1849;
        }
        if (_1854)
        {
            float sdf;
            if (vdspv_fsin2 == 12)
            {
                vec2 param_6 = vdspv_fsin0;
                float param_7 = vdspv_fsin4;
                float param_8 = vdspv_fsin3;
                sdf = sdArcRound(param_6, param_7, param_8);
            }
            else
            {
                if (vdspv_fsin2 == 13)
                {
                    vec3 param_9 = vec3(vdspv_fsin0, vdspv_fsin3);
                    float param_10 = vdspv_fsin4;
                    sdf = sdTriangleEdges(param_9, param_10);
                }
                else
                {
                    vec2 param_11 = vdspv_fsin0;
                    float param_12 = vdspv_fsin3;
                    float param_13 = vdspv_fsin4;
                    sdf = sdCapsuleLocal(param_11, param_12, param_13);
                }
            }
            float edgeWidth = max(length(vec2(dFdx(sdf), dFdy(sdf))), 9.9999999747524270787835121154785e-07);
            alpha = clamp(0.5 - (sdf / edgeWidth), 0.0, 1.0);
            isShape = false;
        }
        else
        {
            isShape = false;
        }
    }
    if (isShape)
    {
        float delta = length(vec2(dFdx(dist), dFdy(dist)));
        delta = max(delta, 0.001000000047497451305389404296875);
        alpha = clamp(0.5 - (dist / delta), 0.0, 1.0);
    }
    if (alpha <= 0.001000000047497451305389404296875)
    {
        discard;
    }
    fsout_Color = vec4(baseColor.xyz, baseColor.w * alpha);
}

void main()
{
    if (vdspv_fsin2 >= 15)
    {
        vec4 layers = layeredShape();
        if (layers.w <= 0.001000000047497451305389404296875)
        {
            discard;
        }
        fsout_Color = vec4(layers.xyz / vec3(layers.w), layers.w);
    }
    else
    {
        singleShape();
    }
}

