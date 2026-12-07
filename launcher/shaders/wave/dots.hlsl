// The ring's particles (glass-wave-renderer.ts DOT_VERT / DOT_FRAG) on Direct3D 11. WebGL draws each dot as
// a point sprite (gl_PointSize / gl_PointCoord); D3D11 has none, so each dot is a quad of two triangles made
// from SV_VertexID (6 vertices a dot), uPoint pixels on a side, with the same coverage sum in the pixel shader.
// Blend ONE, INV_SRC_ALPHA over the wave, as the kit's blendFunc(ONE, ONE_MINUS_SRC_ALPHA).
// fxc /T vs_5_0 /E VS /O3 /Fo dots_vs.cso dots.hlsl ; fxc /T ps_5_0 /E PS /O3 /Fo dots_ps.cso dots.hlsl
cbuffer Dots : register(b0)
{
    float2 uSize;   // the wave's area, points
    float2 uPx;     // the target, pixels
    float uPoint;   // the sprite's side, pixels
    float uScale;   // pixels a point
    float2 pad;
    float4 uDot[128]; // x, y (points), z = size in pt * 10 (integer part) + opacity (fraction)
};

struct V
{
    float4 pos : SV_Position;
    float2 q : TEXCOORD0;   // gl_PointCoord - 0.5
    float a : TEXCOORD1;
};

static const float2 CORNER[6] = { float2(-0.5, -0.5), float2(0.5, -0.5), float2(-0.5, 0.5), float2(-0.5, 0.5), float2(0.5, -0.5), float2(0.5, 0.5) };

V VS(uint id : SV_VertexID)
{
    V o;
    float3 d = uDot[id / 6].xyz;
    float2 c = CORNER[id % 6];
    float2 clip = float2(d.x / uSize.x * 2.0 - 1.0, 1.0 - d.y / uSize.y * 2.0);
    clip += c * uPoint / uPx * float2(2.0, -2.0);
    o.pos = float4(clip, 0.0, 1.0);
    o.q = c;
    o.a = d.z;
    return o;
}

float4 PS(V v) : SV_Target
{
    float a = frac(v.a);
    float size = floor(v.a) / 10.0;
    float r = length(v.q) * uPoint;
    float edge = size * uScale * 0.5;
    float cov = saturate(edge - r + 0.5);
    return float4(a * cov, a * cov, a * cov, a * cov);
}
