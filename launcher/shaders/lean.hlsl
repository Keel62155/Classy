// glass-gather.ts FRAGMENT (Liquid Glass UI, MIT): the page leaning in towards a point while the work runs.
// Ported by hand to HLSL (no GL rows to undo: the picture is top row first and px comes from SV_Position).
// Drawn with fullscreen.vs.cso into a target the size of the field at uDpr.
// fxc /T ps_5_0 /E main /O3 /Fo lean.ps.cso lean.hlsl
Texture2D<float4> uPage : register(t0);
SamplerState uSampler : register(s0);
cbuffer Lean : register(b0)
{
    float2 uRes;     // the field, DIPs
    float2 uO;       // the point, DIPs from the field's top left
    float uDpr;
    float uSpan;     // the length the lean is measured by
    float uReach;    // where the field ends, from the point
    float uScale;    // 0..1, how hard the page moves, by the span
    float uGather;   // pull towards the point (up to 2)
    float uHaze;     // 0..1, how much the gather softens
    float uFront;    // the crest, from the point
    float uWidth;    // crest half-width
    float4 uWave;    // the haze, the crest, the trough and the wake
    float2 uLean;    // the pull at the point, and the share of the span it fades over
    float uRing;     // 0..1, ripple strength
    float uSplit;    // how far apart the colours are read at the crest
    float4 uKeep;    // what is left as it is: centre and half size (no size: nothing is)
    float uKeepR;    // its corner radius
};

float4 page(float2 p, float lod) { return uPage.SampleLevel(uSampler, clamp(p / uRes, 0.0, 1.0), lod); }

float4 soft(float2 p, float r)
{
    if (r < 0.4) return page(p, 0.0);
    float lod = max(0.0, log2(r * uDpr / 5.0));
    float4 acc = page(p, lod);
    [unroll] for (int i = 1; i < 16; i++)
    {
        float fi = float(i);
        float a = fi * 2.39996;
        acc += page(p + float2(cos(a), sin(a)) * sqrt(fi / 16.0) * r, lod);
    }
    return acc / 16.0;
}

float4 main(float4 pos : SV_Position) : SV_Target
{
    float2 px = pos.xy / uDpr;
    float2 d = px - uO;
    float dist = length(d);
    float2 dir = dist > 0.001 ? d / dist : float2(0.0, 0.0);
    float within = 1.0 - smoothstep(0.6 * uReach, uReach, dist);

    float near = exp(-dist / (uLean.y * uSpan));
    float2 move = d * uGather * uLean.x * near;
    float blur = uHaze * uWave.x * uScale * near * near * smoothstep(48.0, 48.0 + 0.22 * uSpan, dist);

    float u = (dist - uFront) / uWidth;
    float crest = exp(-u * u);
    float trough = exp(-pow((u + 2.6) / 1.4, 2.0));
    move -= dir * (crest * uWave.y - trough * uWave.z) * uRing * uScale;
    blur += uWave.w * uScale * uRing * exp(-pow((u * 0.5 + 0.2) / 0.9, 2.0));

    move *= within;
    blur *= within;

    float shown = smoothstep(0.2, 1.2, length(move) + blur);
    if (uKeep.z > 0.0)
    {
        float2 q = abs(px - uKeep.xy) - uKeep.zw + uKeepR;
        shown *= smoothstep(-0.5, 0.5, length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - uKeepR);
    }
    if (shown <= 0.0) return float4(0, 0, 0, 0);

    float2 sp = px + move;
    float4 col = soft(sp, blur);
    float split = crest * uRing * uSplit * uScale * within;
    if (split > 0.3)
    {
        float lod = max(0.0, log2(blur * uDpr / 5.0));
        col.r = page(sp + dir * split, lod).r;
        col.b = page(sp - dir * split, lod).b;
    }
    return float4(col.rgb * shown, shown);
}
