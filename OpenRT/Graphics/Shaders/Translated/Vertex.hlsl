cbuffer _17_19 : register(b0)
{
    row_major float4x4 _19_m0 : packoffset(c0);
};


static float4 gl_Position;
static float2 _25;
static float2 _36;
static float2 _37;
static float4 _39;
static float4 _41;
static int _44;
static float _46;
static float _50;
static float _51;
static float _53;
static float _54;

struct SPIRV_Cross_Input
{
    float2 _25 : TEXCOORD0;
    float2 _37 : TEXCOORD1;
    float4 _41 : TEXCOORD2;
    float _46 : TEXCOORD3;
    float _51 : TEXCOORD4;
    float _54 : TEXCOORD5;
};

struct SPIRV_Cross_Output
{
    float2 _36 : TEXCOORD0;
    float4 _39 : TEXCOORD1;
    nointerpolation int _44 : TEXCOORD2;
    float _50 : TEXCOORD3;
    float _53 : TEXCOORD4;
    float4 gl_Position : SV_Position;
};

void vert_main()
{
    gl_Position = mul(float4(_25, 0.0f, 1.0f), _19_m0);
    _36 = _37;
    _39 = _41;
    _44 = int(_46);
    _50 = _51;
    _53 = _54;
}

SPIRV_Cross_Output main(SPIRV_Cross_Input stage_input)
{
    _25 = stage_input._25;
    _37 = stage_input._37;
    _41 = stage_input._41;
    _46 = stage_input._46;
    _51 = stage_input._51;
    _54 = stage_input._54;
    vert_main();
    SPIRV_Cross_Output stage_output;
    stage_output.gl_Position = gl_Position;
    stage_output._36 = _36;
    stage_output._39 = _39;
    stage_output._44 = _44;
    stage_output._50 = _50;
    stage_output._53 = _53;
    return stage_output;
}
