#version 330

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
            float _315 = sdArrow(param_2, param_3);
            dist = _315;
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
    int kind = vdspv_fsin2 % 16;
    float measure = float(vdspv_fsin2 / 16);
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

void main()
{
    vec4 layers = layeredShape();
    if (layers.w <= 0.001000000047497451305389404296875)
    {
        discard;
    }
    fsout_Color = vec4(layers.xyz / vec3(layers.w), layers.w);
}

