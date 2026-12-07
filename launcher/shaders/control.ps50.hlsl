cbuffer Lens : register(b0)
{
    float2 _27_uSize : packoffset(c0);
    float _27_uUnit : packoffset(c0.z);
    float2 _27_uCenter : packoffset(c1);
    float2 _27_uStretch : packoffset(c1.z);
    float2 _27_uHalf : packoffset(c2);
    float _27_uRadius : packoffset(c2.z);
    float _27_uBevel : packoffset(c2.w);
    float _27_uRefract : packoffset(c3);
    float2 _27_uShift : packoffset(c3.z);
    float _27_uMag : packoffset(c4);
    float _27_uDisp : packoffset(c4.y);
    float _27_uBlurC : packoffset(c4.z);
    float _27_uBlurE : packoffset(c4.w);
    float _27_uBlurShift : packoffset(c5);
    float3 _27_uSurface : packoffset(c6);
    float _27_uTopRefl : packoffset(c6.w);
    float3 _27_uFrostCenter : packoffset(c7);
    float3 _27_uFrostEdge : packoffset(c8);
    float _27_uFrost : packoffset(c8.w);
    float _27_uInner : packoffset(c9);
    float2 _27_uLightDir : packoffset(c9.z);
    float _27_uLightMix : packoffset(c10);
    float _27_uDevicePx : packoffset(c10.y);
    float _27_uRim : packoffset(c10.z);
    float _27_uCaustic : packoffset(c10.w);
    float4 _27_uLight : packoffset(c11);
    float _27_uLensOn : packoffset(c12);
    float _27_uFgHide : packoffset(c12.y);
    float _27_uShSoft : packoffset(c12.z);
    float _27_uShOff : packoffset(c12.w);
    float _27_uShOp : packoffset(c13);
};

Texture2D<float4> uBack : register(t1);
SamplerState _uBack_sampler : register(s1);
Texture2D<float4> uFront : register(t2);
SamplerState _uFront_sampler : register(s2);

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

static float2 px;
static float2 p;
static float2 st;
static float2 stBack;
static float4 baseTexel;
static float4 base;
static float2 local;
static float2 q;
static float dist;
static float2 qH;
static float h;
static float2 qHx;
static float2 qHy;
static float3 normal;
static float depth;
static float edge;
static float2 qDx;
static float2 qDy;
static float2 sdfDir;
static float2 refr;
static float2 origin;
static float2 magnified;
static float2 atG;
static float2 uvG;
static float disp;
static float2 atR;
static float2 uvR;
static float2 stR;
static float lod;
static float4 texelR;
static float2 uvGreen;
static float2 stG;
static float4 texelG;
static float2 atB;
static float2 uvB;
static float2 stB;
static float4 texelB;
static float3 glass;
static float nx;
static float up;
static float left;
static float right;
static float down;
static float lightCos;
static float facing;
static float3 rimCol;
static float away;
static float lean;
static float rimW;
static float aa;
static float mask;
static float2 stFg;
static float2 stFront;
static float4 fgTexel;
static float4 fg;
static float2 qNear;
static float2 qFar;
static float keep;
static float4 col;

void frag_main()
{
    px = float2(vUv.x, 1.0f - vUv.y) * _27_uSize;
    p = px / _27_uUnit.xx;
    st = float2(vUv.x, vUv.y);
    stBack = st;
    baseTexel = uBack.Sample(_uBack_sampler, stBack);
    base = baseTexel;
    local = (p - _27_uCenter) / _27_uStretch;
    q = (abs(local) - _27_uHalf) + _27_uRadius.xx;
    dist = (length(max(q, 0.0f.xx)) + min(max(q.x, q.y), 0.0f)) - _27_uRadius;
    qH = (abs(local) - _27_uHalf) + _27_uRadius.xx;
    h = sqrt(1.0f - pow(1.0f - pow(clamp((-((length(max(qH, 0.0f.xx)) + min(max(qH.x, qH.y), 0.0f)) - _27_uRadius)) / _27_uBevel, 0.0f, 1.0f), 0.71428573131561279296875f), 2.0f));
    qHx = (abs(local + float2(1.25f, 0.0f)) - _27_uHalf) + _27_uRadius.xx;
    qHy = (abs(local + float2(0.0f, 1.25f)) - _27_uHalf) + _27_uRadius.xx;
    normal = normalize(float3(-((float2(sqrt(1.0f - pow(1.0f - pow(clamp((-((length(max(qHx, 0.0f.xx)) + min(max(qHx.x, qHx.y), 0.0f)) - _27_uRadius)) / _27_uBevel, 0.0f, 1.0f), 0.71428573131561279296875f), 2.0f)) - h, sqrt(1.0f - pow(1.0f - pow(clamp((-((length(max(qHy, 0.0f.xx)) + min(max(qHy.x, qHy.y), 0.0f)) - _27_uRadius)) / _27_uBevel, 0.0f, 1.0f), 0.71428573131561279296875f), 2.0f)) - h) / 1.25f.xx) * 42.0f.xx), 1.0f));
    depth = clamp(1.0f - h, 0.0f, 1.0f);
    edge = smoothstep(_27_uBevel * 0.3499999940395355224609375f, 0.0f, -dist);
    qDx = (abs(local + float2(1.25f, 0.0f)) - _27_uHalf) + _27_uRadius.xx;
    qDy = (abs(local + float2(0.0f, 1.25f)) - _27_uHalf) + _27_uRadius.xx;
    sdfDir = normalize(float2(((length(max(qDx, 0.0f.xx)) + min(max(qDx.x, qDx.y), 0.0f)) - _27_uRadius) - dist, ((length(max(qDy, 0.0f.xx)) + min(max(qDy.x, qDy.y), 0.0f)) - _27_uRadius) - dist));
    refr = -((sdfDir * _27_uRefract.xx) * pow(edge, 1.60000002384185791015625f).xx);
    origin = _27_uCenter + _27_uShift;
    magnified = local * (1.0f / ((_27_uMag * h) + 1.0f)).xx;
    atG = ((origin + magnified) + refr) * _27_uUnit.xx;
    uvG = clamp(float2(atG.x / _27_uSize.x, 1.0f - (atG.y / _27_uSize.y)), 0.0005000000237487256526947021484375f.xx, 0.999499976634979248046875f.xx);
    disp = _27_uDisp * 0.3499999940395355224609375f;
    atR = ((origin + magnified) + (refr * (disp + 1.0f).xx)) * _27_uUnit.xx;
    uvR = clamp(float2(atR.x / _27_uSize.x, 1.0f - (atR.y / _27_uSize.y)), 0.0005000000237487256526947021484375f.xx, 0.999499976634979248046875f.xx);
    stR = uvR;
    lod = max(lerp(_27_uBlurC, _27_uBlurE, pow(edge, 1.2999999523162841796875f)) + _27_uBlurShift, 0.0f);
    texelR = uBack.SampleLevel(_uBack_sampler, stR, lod);
    uvGreen = uvG;
    stG = uvGreen;
    texelG = uBack.SampleLevel(_uBack_sampler, stG, lod);
    atB = ((origin + magnified) + (refr * (1.0f - disp).xx)) * _27_uUnit.xx;
    uvB = clamp(float2(atB.x / _27_uSize.x, 1.0f - (atB.y / _27_uSize.y)), 0.0005000000237487256526947021484375f.xx, 0.999499976634979248046875f.xx);
    stB = uvB;
    texelB = uBack.SampleLevel(_uBack_sampler, stB, lod);
    glass = float3((texelR.xyz + ((1.0f - texelR.w).xxx * _27_uSurface)).x, (texelG.xyz + ((1.0f - texelG.w).xxx * _27_uSurface)).y, (texelB.xyz + ((1.0f - texelB.w).xxx * _27_uSurface)).z);
    nx = local.x / _27_uHalf.x;
    glass *= pow(clamp(1.0f.xxx - (float3(1.0f, 1.0f, 0.7200000286102294921875f) * ((((smoothstep(0.75f, -0.0500000007450580596923828125f, local.y / _27_uHalf.y) * ((nx * (-0.119999997317790985107421875f)) + 1.0f)) * _27_uTopRefl) * 0.60000002384185791015625f) + 0.0199999995529651641845703125f).xxx), 0.0f.xxx, 1.0f.xxx), 0.4545454680919647216796875f.xxx);
    glass = lerp(glass, lerp(_27_uFrostCenter, _27_uFrostEdge, pow(depth, 1.60000002384185791015625f).xxx), _27_uFrost.xxx);
    up = clamp(-sdfDir.y, 0.0f, 1.0f);
    left = clamp(-sdfDir.x, 0.0f, 1.0f);
    right = clamp(sdfDir.x, 0.0f, 1.0f);
    down = clamp(sdfDir.y, 0.0f, 1.0f);
    glass *= pow(clamp(1.0f - (((smoothstep(_27_uBevel * (-0.189999997615814208984375f), _27_uBevel * (-0.0240000002086162567138671875f), dist) * (((up + (left * 0.60000002384185791015625f)) + (right * 0.300000011920928955078125f)) + (down * 0.1500000059604644775390625f))) * _27_uInner) * 2.2000000476837158203125f), 0.0f, 1.0f), 0.4545454680919647216796875f).xxx;
    glass *= pow(clamp(1.0f - (((smoothstep(_27_uBevel * (-0.730000019073486328125f), _27_uBevel * (-0.12999999523162841796875f), dist) * left) * _27_uInner) * 2.0f), 0.0f, 1.0f), 0.4545454680919647216796875f).xxx;
    glass *= pow(clamp(1.0f - (((exp(-pow((dist + (_27_uBevel * 0.449999988079071044921875f)) / (_27_uBevel * 0.2599999904632568359375f), 2.0f)) * ((((right * 0.89999997615814208984375f) + (up * 0.5f)) + (left * 0.4000000059604644775390625f)) + (down * 0.300000011920928955078125f))) * _27_uInner) * 1.5f), 0.0f, 1.0f), 0.4545454680919647216796875f).xxx;
    lightCos = dot(sdfDir, _27_uLightDir);
    facing = clamp(lightCos, 0.0f, 1.0f);
    rimCol = lerp(1.0f.xxx, lerp(float3(0.819999992847442626953125f, 0.89999997615814208984375f, 1.08000004291534423828125f), float3(1.2000000476837158203125f, 0.949999988079071044921875f, 0.7799999713897705078125f), smoothstep(0.100000001490116119384765625f, -0.5f, nx).xxx), (down * 0.60000002384185791015625f).xxx);
    away = clamp(-lightCos, 0.0f, 1.0f);
    lean = _27_uLightMix * 0.4000000059604644775390625f;
    rimCol = lerp(rimCol, float3(0.119999997317790985107421875f, 0.60000002384185791015625f, 1.2000000476837158203125f), (lerp(left, away, lean) * 0.85000002384185791015625f).xxx);
    rimW = max(_27_uDevicePx * 1.10000002384185791015625f, 1.0f);
    glass += (rimCol * (((smoothstep(rimW * 1.60000002384185791015625f, 0.0f, abs(dist + (rimW * 1.7999999523162841796875f))) * lerp((((pow(right, 2.0f) * exp(-pow(local.y / 30.0f, 2.0f))) * 0.89999997615814208984375f) + (pow(down, 2.0f) * 0.20000000298023223876953125f)) + (pow(left, 2.0f) * 0.550000011920928955078125f), (pow(facing, 2.0f) * 0.89999997615814208984375f) + (pow(away, 2.0f) * 0.550000011920928955078125f), lean)) * _27_uRim) + ((pow(clamp(1.0f - normal.z, 0.0f, 1.0f), 6.0f) * lerp(right, facing, lean)) * 0.0199999995529651641845703125f)).xxx);
    glass += (float3(1.0f, 0.920000016689300537109375f, 0.86000001430511474609375f) * ((smoothstep(0.7200000286102294921875f, 0.980000019073486328125f, depth) * down) * _27_uCaustic).xxx);
    glass = lerp(glass, 1.0f.xxx, (_27_uLight.w * max(1.0f - (length((p - _27_uCenter) - _27_uLight.xy) / max(_27_uLight.z, 0.001000000047497451305389404296875f)), 0.0f)).xxx);
    aa = max(fwidth(dist), 9.9999997473787516355514526367188e-05f);
    mask = smoothstep(aa, -aa, dist) * _27_uLensOn;
    stFg = float2(vUv.x, vUv.y);
    stFront = stFg;
    fgTexel = uFront.Sample(_uFront_sampler, stFront);
    fg = fgTexel * (1.0f - ((mask * (1.0f - _27_uFrost)) * _27_uFgHide)).xxxx;
    qNear = (abs(local - float2(0.0f, _27_uShOff)) - _27_uHalf) + _27_uRadius.xx;
    qFar = (abs(local - float2(0.0f, _27_uShOff * 1.60000002384185791015625f)) - _27_uHalf) + _27_uRadius.xx;
    float _981 = (clamp(((((1.0f - smoothstep(-6.0f, _27_uShSoft, (length(max(qNear, 0.0f.xx)) + min(max(qNear.x, qNear.y), 0.0f)) - _27_uRadius)) * _27_uShOp) + ((1.0f - smoothstep(-10.0f, _27_uShSoft * 1.5f, (length(max(qFar, 0.0f.xx)) + min(max(qFar.x, qFar.y), 0.0f)) - _27_uRadius)) * _27_uShOp)) * ((smoothstep(-0.100000001490116119384765625f, 0.89999997615814208984375f, local.y / _27_uHalf.y) * 0.920000016689300537109375f) + 0.07999999821186065673828125f)) * smoothstep(-4.0f, 14.0f, dist), 0.0f, 0.85000002384185791015625f) * smoothstep(0.0f, 14.0f, min(min(px.x, px.y), min(_27_uSize.x - px.x, _27_uSize.y - px.y)))) * _27_uLensOn;
    keep = pow(clamp(1.0f - _981, 0.0f, 1.0f), 0.4545454680919647216796875f);
    col = fg + (lerp(float4(base.xyz * keep.xxx, base.w + ((1.0f - base.w) * (1.0f - keep))), float4(clamp(glass, 0.0f.xxx, 1.0f.xxx), 1.0f), mask.xxxx) * (1.0f - fg.w).xxxx);
    outColor = max(float4(col.xyz, col.w), 0.0f.xxxx);
}

SPIRV_Cross_Output main(SPIRV_Cross_Input stage_input)
{
    vUv = stage_input.vUv;
    frag_main();
    SPIRV_Cross_Output stage_output;
    stage_output.outColor = outColor;
    return stage_output;
}
