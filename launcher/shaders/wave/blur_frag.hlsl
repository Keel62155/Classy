uniform float uSigma;
Texture2D<float4> uTex : register(t0);
SamplerState _uTex_sampler : register(s0);
uniform float2 uStep;

static float2 vUv;
static float4 outColor;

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
    float r = ceil(uSigma * 3.0f);
    float4 acc = 0.0f.xxxx;
    float wsum = 0.0f;
    for (float i = -48.0f; i <= 48.0f; i += 1.0f)
    {
        if (abs(i) > r)
        {
            continue;
        }
        float w = exp((((-0.5f) * i) * i) / (uSigma * uSigma));
        acc += (uTex.Sample(_uTex_sampler, vUv + (uStep * i)) * w);
        wsum += w;
    }
    outColor = acc / wsum.xxxx;
}

SPIRV_Cross_Output main(SPIRV_Cross_Input stage_input)
{
    vUv = stage_input.vUv;
    frag_main();
    SPIRV_Cross_Output stage_output;
    stage_output.outColor = outColor;
    return stage_output;
}
