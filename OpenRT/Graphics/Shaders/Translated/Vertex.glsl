#version 330

layout(std140) uniform ProjectionBuffer
{
    mat4 Projection;
} _20;

layout(location = 0) in vec2 Position;
out vec2 vdspv_fsin0;
layout(location = 1) in vec2 TexCoords;
out vec4 vdspv_fsin1;
layout(location = 2) in vec4 Color;
flat out int vdspv_fsin2;
layout(location = 3) in float ShapeType;
out float vdspv_fsin3;
layout(location = 4) in float ExtraParam;
out float vdspv_fsin4;
layout(location = 5) in float Stroke;

void main()
{
    gl_Position = _20.Projection * vec4(Position, 0.0, 1.0);
    vdspv_fsin0 = TexCoords;
    vdspv_fsin1 = Color;
    vdspv_fsin2 = int(ShapeType);
    vdspv_fsin3 = ExtraParam;
    vdspv_fsin4 = Stroke;
}

