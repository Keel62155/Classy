// The wave renderer's two small passes (glass-wave-renderer.ts COPY_FRAG and BLUR_FRAG), written in
// HLSL directly: they read the texture where they write (top row first), so a picture keeps its
// rows through the downsample and both blurs. Drawn with shaders\fullscreen.vs.cso (SV_Position only).
// fxc /T ps_5_0 /E Copy /O3 /Fo copy.cso util.hlsl ; fxc /T ps_5_0 /E Blur /O3 /Fo blur.cso util.hlsl
Texture2D<float4> uTex : register(t0);
SamplerState uSampler : register(s0);
cbuffer Params : register(b0)
{
    float2 uOut;   // the target's size, px
    float2 uStep;  // one texel along the blur's axis
    float uSigma;
    float uLod;
};

float4 Copy(float4 pos : SV_Position) : SV_Target
{
    return uTex.SampleLevel(uSampler, pos.xy / uOut, uLod);
}

float4 Blur(float4 pos : SV_Position) : SV_Target
{
    float2 uv = pos.xy / uOut;
    float r = min(ceil(uSigma * 3.0), 48.0);
    float4 acc = 0;
    float wsum = 0;
    [loop] for (float i = -r; i <= r; i += 1.0)
    {
        float w = exp(-0.5 * i * i / (uSigma * uSigma));
        acc += uTex.SampleLevel(uSampler, uv + uStep * i, 0) * w;
        wsum += w;
    }
    return acc / wsum;
}
