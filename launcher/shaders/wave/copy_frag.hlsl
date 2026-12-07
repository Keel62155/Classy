Texture2D<float4> uTex : register(t0);
SamplerState _uTex_sampler : register(s0);
uniform float uLod;

static float4 outColor;
static float2 vUv;

struct SPIRV_Cross_Input
{
    float2 vUv : TEXCOORD0;
};

struct SPIRV_Cross_Output
{
    float4 outColor : SV_Target0;
};

void frag_main()
{
    outColor = uTex.SampleLevel(_uTex_sampler, vUv, uLod);
}

SPIRV_Cross_Output main(SPIRV_Cross_Input stage_input)
{
    vUv = stage_input.vUv;
    frag_main();
    SPIRV_Cross_Output stage_output;
    stage_output.outColor = outColor;
    return stage_output;
}
