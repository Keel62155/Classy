// The kit's control-glass VERTEX shader (controls/glass/runtime.ts): vUv = the quad corner's place in the
// layers, v = 1 at the top. Drawn here as one full-screen triangle from SV_VertexID, no vertex buffer.
struct Out
{
    float2 vUv : TEXCOORD0;
    float4 pos : SV_Position;
};
Out main(uint id : SV_VertexID)
{
    float2 t = float2((id << 1) & 2, id & 2);
    Out o;
    o.pos = float4(t * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
    o.vUv = float2(t.x, 1.0 - t.y);
    return o;
}
