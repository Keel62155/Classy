// Full-screen triangle for the glass pixel shader. The kit's own vertex shader (glass.vert) draws a
// quad from a 2D attribute `a` with gl_Position = vec4(a, 0, 1); this covers the same viewport from
// SV_VertexID, with no vertex buffer. The pixel shader reads only SV_Position.
float4 main(uint id : SV_VertexID) : SV_Position
{
    float2 uv = float2((id << 1) & 2, id & 2);
    return float4(uv * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
}
