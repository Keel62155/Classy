static const float _1092[4] = { 0.0f, 0.0f, 0.0f, 0.0f };

uniform float uUnit;
uniform float2 uSize;
Texture2D<float4> uBack : register(t0);
SamplerState _uBack_sampler : register(s0);
uniform float uBackSkip;
uniform float3 uSurface;
uniform float4 uAroundBox;
Texture2D<float4> uAround : register(t3);
SamplerState _uAround_sampler : register(s3);
uniform float uAroundScale;
uniform float2 uHalf;
uniform float uBodyX;
uniform float4 uCorners;
uniform float3 uDrop;
uniform float uDropCount;
uniform float4 uDrops[4];
uniform float2 uBlobShape;
uniform float2 uBlobNeck;
uniform float2 uBlobFade;
uniform float4 uBlob;
uniform float4 uNear[4];
uniform float4 uNearShape[4];
uniform float uNearCount;
uniform float4 uBlobLine;
uniform float4 uFieldCorners;
uniform float uEdgeBand;
uniform float uBendCurve;
uniform float uCssPx;
uniform float2 uRadial;
uniform float2 uCenter;
uniform float4 uFrostPass;
uniform float uDevicePx;
Texture2D<float4> uFrostPic : register(t2);
SamplerState _uFrostPic_sampler : register(s2);
uniform float uBevel;
uniform float uRefract;
uniform float uBlurShift;
uniform float uShadow;
uniform float uShadowSoft;
uniform float uShadowOffset;
uniform float2 uLightDir;
uniform float3 uBorder;
uniform float uBorderWidth;
uniform float uBorderAlpha;
uniform float4 uMirror;
uniform float uReach;
uniform float uSoft;
uniform float4 uNearShade[4];
uniform float4 uNearLook[4];
uniform float4 uNearLine[4];
uniform float4 uNearMirror[4];
uniform float2 uNearPair[4];
uniform float uNearFade;
uniform float4 uNearGlow[4];
uniform float4 uNearLight[4];
uniform float uShadowFlush;
uniform float4 uGlow;
uniform float2 uGlowHalo;
uniform float uFrost;
uniform float4 uBlobMat;
uniform float uFrostBlur;
uniform float uTextured;
uniform float4 uBezel;
uniform float uSaturation;
uniform float uFrostEdge;
uniform float uFrostMix;
uniform float uDisp;
uniform float uBand;
uniform float uMag;
uniform float uBlurCenter;
uniform float uBlurEdge;
uniform float4 uBlobLook;
uniform float3 uColor;
uniform float uEdgeClear;
uniform float uTopRefl;
uniform float uTopBase;
uniform float4 uNearTint[4];
uniform float uInner;
uniform float uRimWidth;
uniform float uLightMix;
uniform float4 uSeen;
uniform float2 uUnder;
uniform float2 uBounce;
uniform float uRim;
uniform float uFresnel;
uniform float uFall;
uniform float uGlowBlob;
uniform float4 uLight;
uniform float uCaustic;
uniform float uOutlineWidth;
uniform float4 uOutline;
uniform float uBezelShine;
Texture2D<float4> uFront : register(t1);
SamplerState _uFront_sampler : register(s1);
uniform float uRadius;
uniform float uFieldRadius;

static float4 gl_FragCoord;
static float4 outColor;

struct SPIRV_Cross_Input
{
    float4 gl_FragCoord : SV_Position;
};

struct SPIRV_Cross_Output
{
    float4 outColor : SV_Target0;
};

float roundRect(float2 p, float2 b, float r)
{
    float2 q = (abs(p) - b) + r.xx;
    return (length(max(q, 0.0f.xx)) + min(max(q.x, q.y), 0.0f)) - r;
}

float bodyRect(float2 p, float4 r)
{
    float _363;
    if (p.x < 0.0f)
    {
        float _369;
        if (p.y < 0.0f)
        {
            _369 = r.x;
        }
        else
        {
            _369 = r.w;
        }
        _363 = _369;
    }
    else
    {
        float _382;
        if (p.y < 0.0f)
        {
            _382 = r.y;
        }
        else
        {
            _382 = r.z;
        }
        _363 = _382;
    }
    float2 param = p;
    float2 param_1 = uHalf;
    float param_2 = _363;
    return roundRect(param, param_1, param_2);
}

float melt(float a, float b, float k)
{
    float h = clamp(0.5f + ((0.5f * (a - b)) / k), 0.0f, 1.0f);
    return lerp(a, b, h) - ((k * h) * (1.0f - h));
}

float bodyShape(float2 p)
{
    float2 param = p - float2(uBodyX, 0.0f);
    float4 param_1 = uCorners;
    float body = bodyRect(param, param_1);
    if (uDrop.y > 0.0f)
    {
        float d = length(p - float2(uDrop.x, 0.0f)) - uDrop.y;
        float k = max(uDrop.z, 0.001000000047497451305389404296875f);
        float h = clamp(0.5f + ((0.5f * (d - body)) / k), 0.0f, 1.0f);
        body = lerp(d, body, h) - ((k * h) * (1.0f - h));
    }
    for (int i = 0; i < 4; i++)
    {
        if (float(i) >= uDropCount)
        {
            break;
        }
        float param_2 = length(p - uDrops[i].xy) - uDrops[i].z;
        float param_3 = body;
        float param_4 = max(uDrops[i].w, 0.001000000047497451305389404296875f);
        body = melt(param_2, param_3, param_4);
    }
    return body;
}

float blobSoft(float2 p)
{
    float k = uBlobShape.y;
    if (uBlobNeck.y > 0.0f)
    {
        float n = (p.x - uBlobNeck.x) / uBlobNeck.y;
        k *= exp(0.20000000298023223876953125f - sqrt((n * n) + 0.039999999105930328369140625f));
    }
    if (uBlobFade.x > 0.0f)
    {
        float back = smoothstep(-uHalf.y, (-uHalf.y) + ((2.0f * uHalf.y) * max(uBlobFade.y, 0.00999999977648258209228515625f)), p.y * sign(uBlob.y));
        k *= lerp(1.0f, back, uBlobFade.x);
    }
    return max(k, 0.001000000047497451305389404296875f);
}

float selfShape(float2 p)
{
    float2 param = p;
    float s = bodyShape(param);
    if (uBlobShape.y <= 0.0f)
    {
        return s;
    }
    float2 param_1 = p - uBlob.xy;
    float2 param_2 = uBlob.zw;
    float param_3 = uBlobShape.x;
    float2 param_4 = p;
    float param_5 = roundRect(param_1, param_2, param_3);
    float param_6 = s;
    float param_7 = blobSoft(param_4);
    return melt(param_5, param_6, param_7);
}

float nearBox(int i, float2 p)
{
    float2 param = p - uNear[i].xy;
    float2 param_1 = uNear[i].zw;
    float param_2 = uNearShape[i].x;
    return roundRect(param, param_1, param_2);
}

float shape(float2 p)
{
    float2 param = p;
    float s = selfShape(param);
    for (int i = 0; i < 4; i++)
    {
        if (float(i) >= uNearCount)
        {
            break;
        }
        int param_1 = i;
        float2 param_2 = p;
        float param_3 = nearBox(param_1, param_2);
        float param_4 = s;
        float param_5 = max(uNearShape[i].z, 0.001000000047497451305389404296875f);
        s = melt(param_3, param_4, param_5);
    }
    return s;
}

float caster(float2 p)
{
    bool _686 = uBlobShape.y > 0.0f;
    bool _693;
    if (_686)
    {
        _693 = uBlobLine.z > 0.5f;
    }
    else
    {
        _693 = _686;
    }
    float _694;
    if (_693)
    {
        float2 param = p;
        _694 = bodyShape(param);
    }
    else
    {
        float2 param_1 = p;
        _694 = shape(param_1);
    }
    return _694;
}

float dim(float k)
{
    return pow(clamp(k, 0.0f, 1.0f), 0.4545454680919647216796875f);
}

float height(float2 p, float bevel)
{
    float2 param = p;
    float t = pow(clamp((-shape(param)) / bevel, 0.0f, 1.0f), 0.71428573131561279296875f);
    return sqrt(1.0f - ((1.0f - t) * (1.0f - t)));
}

float field(float2 p)
{
    float2 param = p - float2(uBodyX, 0.0f);
    float4 param_1 = uFieldCorners;
    float f = bodyRect(param, param_1);
    if (uBlobShape.y > 0.0f)
    {
        float2 param_2 = p - uBlob.xy;
        float2 param_3 = uBlob.zw;
        float param_4 = uBlobShape.x;
        float2 param_5 = p;
        float param_6 = roundRect(param_2, param_3, param_4);
        float param_7 = f;
        float param_8 = blobSoft(param_5);
        f = melt(param_6, param_7, param_8);
    }
    for (int i = 0; i < 4; i++)
    {
        if (float(i) >= uNearCount)
        {
            break;
        }
        float2 param_9 = p - uNear[i].xy;
        float2 param_10 = uNear[i].zw;
        float param_11 = uNearShape[i].y;
        float param_12 = roundRect(param_9, param_10, param_11);
        float param_13 = f;
        float param_14 = max(uNearShape[i].z, 0.001000000047497451305389404296875f);
        f = melt(param_12, param_13, param_14);
    }
    return f;
}

float frostDeep(float d)
{
    if (uFrostPass.x < 1.5f)
    {
        return 0.0f;
    }
    float band = (4.0f * uFrostPass.y) * uDevicePx;
    return 1.0f - smoothstep(-band, (-0.5f) * band, d);
}

float3 frostPicture()
{
    float3 _1021 = uFrostPic.Sample(_uFrostPic_sampler, gl_FragCoord.xy * uFrostPass.zw).xyz;
    return _1021;
}

float2 toUv(float2 d)
{
    float2 q = d * uUnit;
    return clamp(float2(q.x / uSize.x, 1.0f - (q.y / uSize.y)), 0.0005000000237487256526947021484375f.xx, 0.999499976634979248046875f.xx);
}

float3 backdrop(float2 st, float lod)
{
    float4 c = uBack.SampleLevel(_uBack_sampler, st, max(lod - uBackSkip, 0.0f));
    return c.xyz + (uSurface * (1.0f - c.w));
}

float3 frosted(float2 p, float sigma)
{
    float lod = max(log2((sigma * 0.800000011920928955078125f) * uUnit) - 0.5f, 0.0f);
    float3 sum = 0.0f.xxx;
    float total = 0.0f;
    for (int i = 0; i < 32; i++)
    {
        float f = float(i) + 0.5f;
        float r = (sqrt(f / 32.0f) * 2.5f) * sigma;
        float a = f * 2.3999631404876708984375f;
        float w = exp((((-0.5f) * r) * r) / (sigma * sigma));
        float2 param = p + (float2(cos(a), sin(a)) * r);
        float2 param_1 = toUv(param);
        float param_2 = lod;
        sum += (backdrop(param_1, param_2) * w);
        total += w;
    }
    return sum / total.xxx;
}

float radialRatio(float d)
{
    return clamp(1.0f - (abs(d) / ((min(uHalf.x, uHalf.y) * uEdgeBand) / 0.3499999940395355224609375f)), 0.0f, 1.0f);
}

float2 radialBend(float2 q, float d)
{
    float2 c = q - float2(uBodyX, 0.0f);
    float param = d;
    float k = pow(radialRatio(param), uBendCurve) * smoothstep(1.5f * uCssPx, (-0.5f) * uCssPx, d);
    return (((-c) / max(length(c), 9.9999997473787516355514526367188e-05f).xx) * k) * uRadial;
}

float3 frostedRadial(float2 q, float dq, float sigma)
{
    float lod = max(log2((sigma * 0.800000011920928955078125f) * uUnit) - 0.5f, 0.0f);
    float3 sum = 0.0f.xxx;
    float total = 0.0f;
    for (int i = 0; i < 32; i++)
    {
        float f = float(i) + 0.5f;
        float r = (sqrt(f / 32.0f) * 2.5f) * sigma;
        float a = f * 2.3999631404876708984375f;
        float2 t = q + (float2(cos(a), sin(a)) * r);
        float2 param = t;
        float dt = shape(param);
        float w = exp((((-0.5f) * r) * r) / (sigma * sigma)) * step(dt, 0.0f);
        float2 param_1 = t;
        float param_2 = dt;
        float2 param_3 = (uCenter + t) + radialBend(param_1, param_2);
        float2 param_4 = toUv(param_3);
        float param_5 = lod;
        sum += (backdrop(param_4, param_5) * w);
        total += w;
    }
    float3 _960;
    if (total > 9.9999997473787516355514526367188e-05f)
    {
        _960 = sum / total.xxx;
    }
    else
    {
        float2 param_6 = q;
        float param_7 = dq;
        float2 param_8 = (uCenter + q) + radialBend(param_6, param_7);
        float2 param_9 = toUv(param_8);
        float param_10 = lod;
        _960 = backdrop(param_9, param_10);
    }
    return _960;
}

float3 bent(float2 p, float2 bend, float split, float lod)
{
    float2 param = p + (bend * (1.0f + split));
    float2 param_1 = toUv(param);
    float param_2 = lod;
    float2 param_3 = p + bend;
    float2 param_4 = toUv(param_3);
    float param_5 = lod;
    float2 param_6 = p + (bend * (1.0f - split));
    float2 param_7 = toUv(param_6);
    float param_8 = lod;
    return float3(backdrop(param_1, param_2).x, backdrop(param_4, param_5).y, backdrop(param_7, param_8).z);
}

float3 dim(float3 k)
{
    return pow(clamp(k, 0.0f.xxx, 1.0f.xxx), 0.4545454680919647216796875f.xxx);
}

float3 around(float2 d, float spread)
{
    float2 st = clamp((d - uAroundBox.xy) / uAroundBox.zw, 0.00200000009499490261077880859375f.xx, 0.99800002574920654296875f.xx);
    float4 c = uAround.SampleLevel(_uAround_sampler, float2(st.x, 1.0f - st.y), log2(max(spread * uAroundScale, 1.0f)));
    return c.xyz + (uSurface * (1.0f - c.w));
}

void frag_main()
{
    bool _1029 = uFrostPass.x > 0.5f;
    bool _1035;
    if (_1029)
    {
        _1035 = uFrostPass.x < 1.5f;
    }
    else
    {
        _1035 = _1029;
    }
    bool pre = _1035;
    float2 _1038;
    if (pre)
    {
        _1038 = gl_FragCoord.xy * uFrostPass.y;
    }
    else
    {
        _1038 = gl_FragCoord.xy;
    }
    float2 fc = _1038;
    float _1052;
    if (pre)
    {
        _1052 = 1.0f + ((2.0f * uFrostPass.y) * uDevicePx);
    }
    else
    {
        _1052 = 1.0f;
    }
    float frostReach = _1052;
    float2 px = float2(fc.x, uSize.y - fc.y);
    float2 local = (px / uUnit.xx) - uCenter;
    float2 param = local;
    float dist = shape(param);
    float side = -1.0f;
    float share = 1.0f;
    float mine = dist;
    float nearTotal = 1.0f;
    float nearT[4] = _1092;
    float nearD[4] = _1092;
    float scale = 1.0f;
    float bevel = uBevel;
    float _refract = uRefract;
    float blurShift = uBlurShift;
    float shadowAmount = uShadow;
    float shadowSoft = uShadowSoft;
    float shadowOffset = uShadowOffset;
    float ny = local.y / uHalf.y;
    float nx = (local.x - uBodyX) / uHalf.x;
    float ly = local.y;
    float2 lightDir = uLightDir;
    float3 lineColor = uBorder;
    float lineAlpha = step(9.9999997473787516355514526367188e-05f, uBorderWidth) * uBorderAlpha;
    float lineWidth = uBorderWidth;
    float3 mirrorShape = float3(uMirror.z, uReach, uSoft);
    float glowNear = 0.0f;
    float lightNear = 0.0f;
    float ownLight = 1.0f;
    if (uNearCount > 0.0f)
    {
        float2 param_1 = local;
        mine = selfShape(param_1);
        float nearest = 1000000000.0f;
        float sumScale = 1.0f;
        float sumBevel = uBevel;
        float sumRefract = uRefract;
        float3 sumShadow = float3(uShadow, uShadowSoft, uShadowOffset);
        float3 sumPlace = float3(ny, nx, ly);
        float2 sumDir = uLightDir;
        float3 sumLine = uBorder * lineAlpha;
        float sumAlpha = lineAlpha;
        float sumWidth = uBorderWidth * lineAlpha;
        float3 sumMirror = mirrorShape;
        float apartAll = 0.0f;
        float glowJoined = 0.0f;
        float lightJoined = 0.0f;
        for (int i = 0; i < 4; i++)
        {
            if (float(i) >= uNearCount)
            {
                break;
            }
            int param_2 = i;
            float2 param_3 = local;
            float d = nearBox(param_2, param_3);
            nearD[i] = d;
            nearest = min(nearest, d);
            float t = clamp(0.5f + ((mine - d) / max(uNearShape[i].z, 0.001000000047497451305389404296875f)), 0.0f, 1.0f);
            nearT[i] = t;
            float r = t / max(1.0f - t, 9.9999997473787516355514526367188e-05f);
            nearTotal += r;
            float4 n = uNear[i];
            sumScale += (r * uNearShade[i].w);
            sumBevel += (r * uNearShape[i].w);
            sumRefract += (r * uNearLook[i].x);
            sumShadow += (uNearShade[i].xyz * r);
            sumPlace += (float3((local.y - n.y) / n.w, (local.x - n.x) / n.z, local.y - n.y) * r);
            sumDir += (float2(cos(uNearLook[i].w), sin(uNearLook[i].w)) * r);
            float a = uNearLine[i].w;
            sumLine += (uNearLine[i].xyz * (r * a));
            sumAlpha += (r * a);
            sumWidth += ((r * a) * uNearLook[i].z);
            sumMirror += (uNearMirror[i].xyz * r);
            float join = uNearPair[i].y * exp((-max(d - mine, 0.0f)) / max(uHalf.y * uNearFade, 0.5f));
            float apart = r * (1.0f - join);
            apartAll += apart;
            float2 gd = (local - uNearGlow[i].xy) / max(uNearGlow[i].z, 1.0f).xx;
            float glow = uNearGlow[i].w * exp(-dot(gd, gd));
            float light = uNearLight[i].w * max(1.0f - (length(local - uNearLight[i].xy) / max(uNearLight[i].z, 0.001000000047497451305389404296875f)), 0.0f);
            glowNear += (apart * glow);
            lightNear += (apart * light);
            glowJoined += (join * glow);
            lightJoined += (join * light);
        }
        side = mine - nearest;
        share = clamp(0.5f - (side / (4.0f * uDevicePx)), 0.0f, 1.0f);
        scale = sumScale / nearTotal;
        bevel = sumBevel / nearTotal;
        _refract = sumRefract / nearTotal;
        blurShift = uBlurShift + log2(max(scale, 0.001000000047497451305389404296875f));
        shadowAmount = sumShadow.x / nearTotal;
        shadowSoft = sumShadow.y / nearTotal;
        shadowOffset = sumShadow.z / nearTotal;
        ny = sumPlace.x / nearTotal;
        nx = sumPlace.y / nearTotal;
        ly = sumPlace.z / nearTotal;
        if (dot(sumDir, sumDir) > 9.9999999747524270787835121154785e-07f)
        {
            lightDir = normalize(sumDir);
        }
        lineAlpha = sumAlpha / nearTotal;
        if (sumAlpha > 9.9999997473787516355514526367188e-05f)
        {
            lineColor = sumLine / sumAlpha.xxx;
            lineWidth = sumWidth / sumAlpha;
        }
        mirrorShape = sumMirror / nearTotal.xxx;
        glowNear = (glowNear / nearTotal) + glowJoined;
        lightNear = (lightNear / nearTotal) + lightJoined;
        ownLight = 1.0f - (apartAll / nearTotal);
    }
    float vFade = (smoothstep(-0.100000001490116119384765625f, 0.89999997615814208984375f, ny) * 0.920000016689300537109375f) + 0.07999999821186065673828125f;
    float outside = lerp(smoothstep((-4.0f) * scale, 14.0f * scale, dist), 1.0f, uShadowFlush);
    float2 param_4 = local - float2(0.0f, shadowOffset);
    float near = 1.0f - smoothstep((-6.0f) * scale, shadowSoft, caster(param_4));
    float2 param_5 = local - float2(0.0f, shadowOffset * 1.60000002384185791015625f);
    float far = 1.0f - smoothstep((-10.0f) * scale, shadowSoft * 1.5f, caster(param_5));
    float border = min(min(px.x, px.y), min(uSize.x - px.x, uSize.y - px.y));
    float sh = clamp((((near + far) * shadowAmount) * vFade) * outside, 0.0f, 0.85000002384185791015625f) * smoothstep(0.0f, 14.0f, border);
    float param_6 = 1.0f - sh;
    float4 outsideCol = float4(0.0f, 0.0f, 0.0f, 1.0f - dim(param_6));
    float glowAt = 0.0f;
    if (uGlow.w > 0.0f)
    {
        float2 gd_1 = (local - uGlow.xy) / max(uGlow.z, 1.0f).xx;
        glowAt = uGlow.w * exp(-dot(gd_1, gd_1));
        if (uGlowHalo.x > 0.5f)
        {
            float _1668;
            if (uGlowHalo.x > 1.5f)
            {
                float2 param_7 = local - uBlob.xy;
                float2 param_8 = uBlob.zw;
                float param_9 = uBlobShape.x;
                _1668 = roundRect(param_7, param_8, param_9);
            }
            else
            {
                float2 param_10 = local - float2(uBodyX, 0.0f);
                float4 param_11 = uCorners;
                _1668 = bodyRect(param_10, param_11);
            }
            float edgeDist = _1668;
            float halo = ((glowAt * uGlowHalo.y) * exp((-max(edgeDist, 0.0f)) / 28.0f)) * smoothstep(0.0f, 14.0f, border);
            float pageL = max(dot(uSurface, float3(0.2125999927520751953125f, 0.715200006961822509765625f, 0.072200000286102294921875f)), 9.9999997473787516355514526367188e-05f);
            float pageMax = max(max(uSurface.x, uSurface.y), uSurface.z);
            float cover = clamp((((pow(pageL, 1.0f / (1.0f + halo)) / pageL) - 1.0f) * pageMax) / max(1.0f - pageMax, 0.001000000047497451305389404296875f), 0.0f, 1.0f);
            outsideCol = float4((uSurface / max(pageMax, 0.001000000047497451305389404296875f).xxx) * cover, cover + (outsideCol.w * (1.0f - cover)));
        }
    }
    float aa = max(fwidth(dist), 9.9999997473787516355514526367188e-05f);
    float mask = 1.0f - smoothstep(-aa, aa, dist);
    float cover_1 = 1.0f;
    if (uNearCount > 0.0f)
    {
        outsideCol *= share;
        float fade = 4.0f * uCssPx;
        for (int i_1 = 0; i_1 < 4; i_1++)
        {
            if (float(i_1) >= uNearCount)
            {
                break;
            }
            float s = mine - nearD[i_1];
            if (uNearPair[i_1].x > 0.5f)
            {
                cover_1 *= step(s, fade + (2.0f * uDevicePx));
            }
            else
            {
                cover_1 *= smoothstep(fade, -fade, s);
            }
        }
        if ((cover_1 <= 0.0f) && (!pre))
        {
            outColor = outsideCol * (1.0f - mask);
            return;
        }
    }
    if ((mask <= 0.0f) && (!pre))
    {
        outColor = outsideCol;
        return;
    }
    float lit = 1.0f;
    if (uBlobShape.y > 0.0f)
    {
        float2 param_12 = local - float2(uBodyX, 0.0f);
        float4 param_13 = uCorners;
        lit = 1.0f - smoothstep(-2.0f, 8.0f, bodyRect(param_12, param_13));
    }
    float own = (1.0f - lit) * uBlobLine.z;
    float frostCover = lerp(uFrost, uBlobMat.x, own);
    float frostBlur = lerp(uFrostBlur, uBlobMat.y, own);
    float bendCurve = lerp(uBendCurve, uBlobMat.z, own);
    float edgeBand = lerp(uEdgeBand, uBlobMat.w, own);
    float e = 1.25f * scale;
    float2 param_14 = local;
    float param_15 = bevel;
    float h = height(param_14, param_15);
    float2 param_16 = local + float2(e, 0.0f);
    float param_17 = bevel;
    float2 param_18 = local + float2(0.0f, e);
    float param_19 = bevel;
    float2 grad = float2(height(param_16, param_17) - h, height(param_18, param_19) - h) / e.xx;
    float3 normal = normalize(float3(((-grad) * 42.0f) * scale, 1.0f));
    float depth = clamp(1.0f - h, 0.0f, 1.0f);
    float edge = 1.0f - smoothstep(0.0f, bevel * edgeBand, -dist);
    float2 param_20 = local + float2(e, 0.0f);
    float2 param_21 = local + float2(0.0f, e);
    float2 dir = normalize(float2(shape(param_20) - dist, shape(param_21) - dist) + 9.9999999747524270787835121154785e-07f.xx);
    bool _1981 = uTextured > 0.5f;
    bool _1988;
    if (_1981)
    {
        _1988 = uBezel.x > 0.0f;
    }
    else
    {
        _1988 = _1981;
    }
    float3 glass;
    if (_1988)
    {
        float2 param_22 = local;
        float fd = field(param_22);
        float2 param_23 = local + float2(e, 0.0f);
        float2 param_24 = local + float2(0.0f, e);
        float2 way = normalize(float2(field(param_23) - fd, field(param_24) - fd) + 9.9999999747524270787835121154785e-07f.xx);
        float x = clamp((-dist) / uBezel.x, 0.0f, 1.0f);
        float pull = uBezel.y * (1.0f - sqrt((2.0f - x) * x));
        float2 middle = uCenter + float2(uBodyX, 0.0f);
        float2 base = (middle + ((local - float2(uBodyX, 0.0f)) / uBezel.z.xx)) - (way * pull);
        float2 spread = (way * pull) * uBezel.w;
        bool split = ((dot(spread, spread) * uUnit) * uUnit) >= 0.039999999105930328369140625f;
        if ((frostBlur > 0.0f) && (dist < frostReach))
        {
            float param_25 = dist;
            float deep = frostDeep(param_25);
            float3 _2084;
            if (deep > 0.0f)
            {
                _2084 = frostPicture();
            }
            else
            {
                _2084 = 0.0f.xxx;
            }
            float3 frost = _2084;
            if (deep < 1.0f)
            {
                float3 _2096;
                if (split)
                {
                    float2 param_26 = base + (spread * 0.777800023555755615234375f);
                    float param_27 = frostBlur;
                    float2 param_28 = base;
                    float param_29 = frostBlur;
                    float2 param_30 = base - (spread * 0.777800023555755615234375f);
                    float param_31 = frostBlur;
                    _2096 = float3(frosted(param_26, param_27).x, frosted(param_28, param_29).y, frosted(param_30, param_31).z);
                }
                else
                {
                    float2 param_32 = base;
                    float param_33 = frostBlur;
                    _2096 = frosted(param_32, param_33);
                }
                float3 here = _2096;
                frost = lerp(here, frost, deep.xxx);
            }
            if (pre)
            {
                outColor = float4(frost, 1.0f);
                return;
            }
            glass = frost;
        }
        else
        {
            if (split)
            {
                float wide = max(log2(max((length(spread) * uUnit) / 3.0f, 1.0f)), 0.0f);
                float2 param_34 = base + spread;
                float2 param_35 = toUv(param_34);
                float param_36 = wide;
                float3 a_1 = backdrop(param_35, param_36);
                float2 param_37 = base + (spread * 0.66670000553131103515625f);
                float2 param_38 = toUv(param_37);
                float param_39 = wide;
                float3 b = backdrop(param_38, param_39);
                float2 param_40 = base + (spread * 0.33329999446868896484375f);
                float2 param_41 = toUv(param_40);
                float param_42 = wide;
                float3 c = backdrop(param_41, param_42);
                float2 param_43 = base;
                float2 param_44 = toUv(param_43);
                float param_45 = wide;
                float3 d_1 = backdrop(param_44, param_45);
                float2 param_46 = base - (spread * 0.33329999446868896484375f);
                float2 param_47 = toUv(param_46);
                float param_48 = wide;
                float3 f = backdrop(param_47, param_48);
                float2 param_49 = base - (spread * 0.66670000553131103515625f);
                float2 param_50 = toUv(param_49);
                float param_51 = wide;
                float3 g = backdrop(param_50, param_51);
                float2 param_52 = base - spread;
                float2 param_53 = toUv(param_52);
                float param_54 = wide;
                float3 k = backdrop(param_53, param_54);
                glass = float3(((a_1.x + (b.x * 0.66670000553131103515625f)) + (c.x * 0.33329999446868896484375f)) * 0.5f, (((((b.y * 0.33329999446868896484375f) + (c.y * 0.66670000553131103515625f)) + d_1.y) + (f.y * 0.66670000553131103515625f)) + (g.y * 0.33329999446868896484375f)) / 3.0f, (((f.z * 0.33329999446868896484375f) + (g.z * 0.66670000553131103515625f)) + k.z) * 0.5f);
            }
            else
            {
                float2 param_55 = base;
                float2 param_56 = toUv(param_55);
                float param_57 = 0.0f;
                glass = backdrop(param_56, param_57);
            }
        }
        if (uSaturation != 1.0f)
        {
            glass = max(lerp(dot(glass, float3(0.2125999927520751953125f, 0.715200006961822509765625f, 0.072200000286102294921875f)).xxx, glass, uSaturation.xxx), 0.0f.xxx);
        }
    }
    else
    {
        bool _2301 = uTextured > 0.5f;
        bool _2314;
        if (_2301)
        {
            bool _2306 = uRadial.x > 0.0f;
            bool _2313;
            if (!_2306)
            {
                _2313 = uRadial.y > 0.0f;
            }
            else
            {
                _2313 = _2306;
            }
            _2314 = _2313;
        }
        else
        {
            _2314 = _2301;
        }
        if (_2314)
        {
            float param_58 = dist;
            float ratio = radialRatio(param_58);
            float sharpLod = max(uBlurShift, 0.0f);
            if ((uFrostBlur > 0.0f) && (dist < frostReach))
            {
                float param_59 = dist;
                float deep_1 = frostDeep(param_59);
                float3 _2339;
                if (deep_1 > 0.0f)
                {
                    _2339 = frostPicture();
                }
                else
                {
                    _2339 = 0.0f.xxx;
                }
                float3 frost_1 = _2339;
                if (deep_1 < 1.0f)
                {
                    float2 param_60 = local;
                    float param_61 = dist;
                    float param_62 = uFrostBlur * lerp(1.0f, uFrostEdge, pow(ratio, 1.2999999523162841796875f));
                    frost_1 = lerp(frostedRadial(param_60, param_61, param_62), frost_1, deep_1.xxx);
                }
                if (pre)
                {
                    outColor = float4(frost_1, 1.0f);
                    return;
                }
                float3 _2379;
                if (uFrostMix < 1.0f)
                {
                    float2 param_63 = local;
                    float param_64 = dist;
                    float2 param_65 = uCenter + local;
                    float2 param_66 = radialBend(param_63, param_64);
                    float param_67 = uDisp * 0.3499999940395355224609375f;
                    float param_68 = sharpLod;
                    _2379 = lerp(bent(param_65, param_66, param_67, param_68), frost_1, uFrostMix.xxx);
                }
                else
                {
                    _2379 = frost_1;
                }
                glass = _2379;
            }
            else
            {
                float2 param_69 = local;
                float param_70 = dist;
                float2 param_71 = uCenter + local;
                float2 param_72 = radialBend(param_69, param_70);
                float param_73 = uDisp * 0.3499999940395355224609375f;
                float param_74 = sharpLod;
                glass = bent(param_71, param_72, param_73, param_74);
            }
            if (uSaturation != 1.0f)
            {
                glass = max(lerp(dot(glass, float3(0.2125999927520751953125f, 0.715200006961822509765625f, 0.072200000286102294921875f)).xxx, glass, uSaturation.xxx), 0.0f.xxx);
            }
        }
        else
        {
            if (uTextured > 0.5f)
            {
                float bendEdge = edge;
                float2 bendDir = dir;
                if (uBand > 0.0f)
                {
                    float2 param_75 = local;
                    float fd_1 = field(param_75);
                    float2 param_76 = local + float2(e, 0.0f);
                    float2 param_77 = local + float2(0.0f, e);
                    bendDir = normalize(float2(field(param_76) - fd_1, field(param_77) - fd_1) + 9.9999999747524270787835121154785e-07f.xx);
                    bendEdge = 1.0f - smoothstep(0.0f, uBand, -fd_1);
                }
                float2 magnified = local / ((uMag * h) + 1.0f).xx;
                float2 bend = ((-bendDir) * _refract) * pow(bendEdge, bendCurve);
                float split_1 = (uDisp * 0.3499999940395355224609375f) * (1.0f - own);
                float lod = max(lerp(uBlurCenter, uBlurEdge, pow(bendEdge, 1.2999999523162841796875f)) + blurShift, 0.0f);
                float2 at = uCenter + magnified;
                if ((frostBlur > 0.0f) && (dist < frostReach))
                {
                    float param_78 = dist;
                    float deep_2 = frostDeep(param_78);
                    float3 _2533;
                    if (deep_2 > 0.0f)
                    {
                        _2533 = frostPicture();
                    }
                    else
                    {
                        _2533 = 0.0f.xxx;
                    }
                    float3 frost_2 = _2533;
                    if (deep_2 < 1.0f)
                    {
                        float2 param_79 = at + bend;
                        float param_80 = frostBlur * lerp(1.0f, uFrostEdge, pow(bendEdge, 1.2999999523162841796875f));
                        frost_2 = lerp(frosted(param_79, param_80), frost_2, deep_2.xxx);
                    }
                    if (pre)
                    {
                        outColor = float4(frost_2, 1.0f);
                        return;
                    }
                    float3 _2570;
                    if (uFrostMix < 1.0f)
                    {
                        float2 param_81 = at;
                        float2 param_82 = bend;
                        float param_83 = split_1;
                        float param_84 = lod;
                        _2570 = lerp(bent(param_81, param_82, param_83, param_84), frost_2, uFrostMix.xxx);
                    }
                    else
                    {
                        _2570 = frost_2;
                    }
                    glass = _2570;
                }
                else
                {
                    float2 param_85 = at;
                    float2 param_86 = bend;
                    float param_87 = split_1;
                    float param_88 = lod;
                    glass = bent(param_85, param_86, param_87, param_88);
                }
                float vivid = lerp(uSaturation, uBlobLook.w, own);
                if (vivid != 1.0f)
                {
                    glass = max(lerp(dot(glass, float3(0.2125999927520751953125f, 0.715200006961822509765625f, 0.072200000286102294921875f)).xxx, glass, vivid.xxx), 0.0f.xxx);
                }
            }
            else
            {
                glass = lerp(uSurface, uColor, (1.0f - (edge * uEdgeClear)).xxx);
            }
        }
    }
    if (pre)
    {
        outColor = 0.0f.xxxx;
        return;
    }
    float top = (((((1.0f - smoothstep(-0.0500000007450580596923828125f, 0.75f, ny)) * (1.0f - (nx * 0.119999997317790985107421875f))) * uTopRefl) * 0.60000002384185791015625f) + uTopBase) * lit;
    float3 param_89 = 1.0f.xxx - (float3(1.0f, 1.0f, 0.7200000286102294921875f) * top);
    float3 topDim = dim(param_89);
    glass *= topDim;
    float3 seenThrough = glass;
    glass = lerp(glass, lerp(uColor, uBlobLook.xyz, own.xxx), (frostCover * step(0.5f, uTextured)).xxx);
    float mirrorShare = 1.0f;
    if (uNearCount > 0.0f)
    {
        float3 sumLook = glass;
        float sumW = 1.0f;
        float sumMirrors = 1.0f;
        float _2717;
        float _2725;
        float3 _2744;
        for (int i_2 = 0; i_2 < 4; i_2++)
        {
            if (float(i_2) >= uNearCount)
            {
                break;
            }
            bool clearNear = uNearLook[i_2].y > 0.5f;
            if (clearNear == (uTextured > 0.5f))
            {
                _2717 = nearT[i_2];
            }
            else
            {
                if (clearNear)
                {
                    _2725 = 0.0f;
                }
                else
                {
                    _2725 = min(1.0f, 2.0f * nearT[i_2]);
                }
                _2717 = _2725;
            }
            float t_1 = _2717;
            float w = t_1 / max(1.0f - t_1, 9.9999997473787516355514526367188e-05f);
            if (clearNear)
            {
                _2744 = lerp(seenThrough, uNearTint[i_2].xyz, uNearTint[i_2].w.xxx);
            }
            else
            {
                _2744 = lerp(uSurface, uNearTint[i_2].xyz, (1.0f - (edge * uEdgeClear)).xxx) * topDim;
            }
            float3 look = _2744;
            sumLook += (look * w);
            sumW += w;
            sumMirrors += (w * uNearMirror[i_2].w);
        }
        glass = sumLook / sumW.xxx;
        mirrorShare = sumMirrors / sumW;
        for (int i_3 = 0; i_3 < 4; i_3++)
        {
            if (float(i_3) >= uNearCount)
            {
                break;
            }
            mirrorShare *= (1.0f - ((4.0f * nearT[i_3]) * (1.0f - nearT[i_3])));
        }
    }
    float up = clamp(-dir.y, 0.0f, 1.0f);
    float right = clamp(dir.x, 0.0f, 1.0f);
    float left = clamp(-dir.x, 0.0f, 1.0f);
    float down = clamp(dir.y, 0.0f, 1.0f);
    float inner = uInner * lit;
    float innerBand = smoothstep(bevel * (-0.189999997615814208984375f), bevel * (-0.0240000002086162567138671875f), dist);
    float param_90 = 1.0f - (((innerBand * (((up + (left * 0.60000002384185791015625f)) + (right * 0.300000011920928955078125f)) + (down * 0.1500000059604644775390625f))) * inner) * 2.2000000476837158203125f);
    glass *= dim(param_90);
    float deepBand = smoothstep(bevel * (-0.730000019073486328125f), bevel * (-0.12999999523162841796875f), dist);
    float param_91 = 1.0f - (((deepBand * left) * inner) * 2.0f);
    glass *= dim(param_91);
    float hx = (dist + (bevel * 0.449999988079071044921875f)) / (bevel * 0.2599999904632568359375f);
    float ring = exp((-hx) * hx);
    float param_92 = 1.0f - (((ring * ((((right * 0.89999997615814208984375f) + (up * 0.5f)) + (left * 0.4000000059604644775390625f)) + (down * 0.300000011920928955078125f))) * inner) * 1.5f);
    glass *= dim(param_92);
    float fresnel = pow(clamp(1.0f - normal.z, 0.0f, 1.0f), 6.0f);
    float rimW = max(uDevicePx * 1.10000002384185791015625f, scale) * uRimWidth;
    float rimLine = 1.0f - smoothstep(0.0f, rimW * 1.60000002384185791015625f, abs(dist + (rimW * 1.7999999523162841796875f)));
    float fall = exp((-(ly / (30.0f * scale))) * (ly / (30.0f * scale)));
    float studio = ((((right * right) * fall) * 0.89999997615814208984375f) + ((down * down) * 0.20000000298023223876953125f)) + ((left * left) * 0.550000011920928955078125f);
    float lightCos = dot(dir, lightDir);
    float facing = clamp(lightCos, 0.0f, 1.0f);
    float away = clamp(-lightCos, 0.0f, 1.0f);
    float aimed = ((facing * facing) * 0.89999997615814208984375f) + ((away * away) * 0.550000011920928955078125f);
    float lean = uLightMix * 0.4000000059604644775390625f;
    float rimDir = lerp(studio, aimed, lean);
    float front = lerp(right, facing, lean);
    float back = lerp(left, away, lean);
    float into = clamp((-dist) / mirrorShape.x, 0.0f, 1.0f);
    float look_1 = mirrorShape.y * (1.0f - into);
    float2 rimAt = (uCenter + local) - (dir * dist);
    float2 across = (float2(-dir.y, dir.x) * mirrorShape.z) * 0.699999988079071044921875f;
    bool mirrors = ((uMirror.x + uMirror.y) > 0.0f) && (into < 1.0f);
    float inside = min(uHalf.x, uHalf.y);
    float3 seen = 0.0f.xxx;
    bool3 _3091 = mirrors.xxx;
    float3 under = float3(_3091.x ? 0.0f.xxx.x : uSurface.x, _3091.y ? 0.0f.xxx.y : uSurface.y, _3091.z ? 0.0f.xxx.z : uSurface.z);
    for (int i_4 = 0; i_4 < 3; i_4++)
    {
        float ahead = look_1 * (0.4000000059604644775390625f + (0.300000011920928955078125f * float(i_4)));
        float2 at_1 = rimAt + (dir * ahead);
        float2 param_93 = at_1;
        float param_94 = mirrorShape.z;
        float2 param_95 = at_1 + across;
        float param_96 = mirrorShape.z;
        float2 param_97 = at_1 - across;
        float param_98 = mirrorShape.z;
        seen += ((((around(param_93, param_94) * 0.4000000059604644775390625f) + (around(param_95, param_96) * 0.300000011920928955078125f)) + (around(param_97, param_98) * 0.300000011920928955078125f)) * uSeen[i_4]);
        if (mirrors)
        {
            float2 below = rimAt - (dir * min(ahead, inside));
            float2 param_99 = below;
            float param_100 = mirrorShape.z;
            float2 param_101 = below + across;
            float param_102 = mirrorShape.z;
            float2 param_103 = below - across;
            float param_104 = mirrorShape.z;
            under += ((((around(param_99, param_100) * 0.4000000059604644775390625f) + (around(param_101, param_102) * 0.300000011920928955078125f)) + (around(param_103, param_104) * 0.300000011920928955078125f)) * uSeen[i_4]);
        }
    }
    float3 lies = abs(under - uSurface);
    under = lerp(uSurface, under, smoothstep(uUnder.x, uUnder.y, max(max(lies.x, lies.y), lies.z)).xxx);
    float seenMax = max(max(seen.x, seen.y), seen.z);
    float3 bounce = lerp(1.0f.xxx, seen / max(seenMax, 0.001000000047497451305389404296875f).xxx, (smoothstep(0.07999999821186065673828125f, 0.5f, seenMax) * uBounce.y).xxx);
    float3 rimCol = lerp(1.0f.xxx, bounce, (down * 0.60000002384185791015625f).xxx);
    rimCol = lerp(rimCol, bounce * uBounce.x, (back * 0.85000002384185791015625f).xxx);
    glass += ((rimCol * (((rimLine * rimDir) * uRim) + (((fresnel * front) * uFresnel) * step(0.001000000047497451305389404296875f, uRim)))) * lit);
    float3 differs = (seen - under) * uSeen.w;
    float much = max(max(abs(differs.x), abs(differs.y)), abs(differs.z));
    float3 hue = differs / max(much, 9.9999997473787516355514526367188e-05f).xxx;
    much = min(much, 1.0f);
    float band = (pow(1.0f - into, uFall) * uMirror.y) * smoothstep(0.0f, rimW * 1.7999999523162841796875f, -dist);
    float mirror = (min(lit * max(rimLine * uMirror.x, band), 1.0f) * much) * mirrorShare;
    glass *= (1.0f.xxx - ((max(-hue, 0.0f.xxx) * mirror) * uMirror.w));
    glass += (max(clamp(under + hue, 0.0f.xxx, 1.0f.xxx) - glass, 0.0f.xxx) * mirror);
    float glassL = max(dot(glass, float3(0.2125999927520751953125f, 0.715200006961822509765625f, 0.072200000286102294921875f)), 9.9999997473787516355514526367188e-05f);
    float glowHere = glowAt * lerp(uGlowBlob, 1.0f, lit);
    if (uNearCount > 0.0f)
    {
        glowHere = (glowHere * ownLight) + glowNear;
    }
    glass *= (pow(glassL, 1.0f / (1.0f + glowHere)) / glassL);
    float _3396;
    if (uLight.w > 0.0f)
    {
        _3396 = uLight.w * max(1.0f - (length(local - uLight.xy) / max(uLight.z, 0.001000000047497451305389404296875f)), 0.0f);
    }
    else
    {
        _3396 = 0.0f;
    }
    float white = _3396;
    if (uNearCount > 0.0f)
    {
        white = (white * ownLight) + lightNear;
    }
    if (white > 0.0f)
    {
        glass = lerp(glass, 1.0f.xxx, min(white, 1.0f).xxx);
    }
    glass += ((((float3(1.0f, 0.920000016689300537109375f, 0.86000001430511474609375f) * smoothstep(0.7200000286102294921875f, 0.980000019073486328125f, depth)) * down) * uCaustic) * lit);
    glass = lerp(glass, lineColor, (smoothstep((-lineWidth) - aa, (-lineWidth) + aa, dist) * lineAlpha).xxx);
    if (uOutlineWidth > 0.0f)
    {
        glass = lerp(glass, uOutline.xyz, (smoothstep((-uOutlineWidth) - aa, (-uOutlineWidth) + aa, dist) * uOutline.w).xxx);
    }
    if (uBezelShine > 0.0f)
    {
        float toLight = abs(dir.x + dir.y);
        float along = max(-dist, 0.0f) / ((1.2200000286102294921875f * uCssPx) * sqrt(max(1.0f, toLight)));
        if (along < 1.0f)
        {
            glass = lerp(glass, 1.0f.xxx, ((uBezelShine * pow(min(1.0f, toLight), 1.5f)) * (1.0f - pow(along, 1.5f))).xxx);
        }
    }
    glass = lerp(glass, uBlobLine.w.xxx, ((smoothstep((-uBlobLine.x) - aa, (-uBlobLine.x) + aa, dist) * uBlobLine.y) * own).xxx);
    float4 col = lerp(outsideCol, float4(clamp(glass, 0.0f.xxx, 1.0f.xxx), 1.0f), (mask * cover_1).xxxx);
    float4 fg = (((uFront.Sample(_uFront_sampler, gl_FragCoord.xy / uSize) * mask) * cover_1) * uFrost) * step(0.5f, uTextured);
    outColor = fg + (col * (1.0f - fg.w));
}

SPIRV_Cross_Output main(SPIRV_Cross_Input stage_input)
{
    gl_FragCoord = stage_input.gl_FragCoord;
    gl_FragCoord.y = uSize.y - gl_FragCoord.y; // Classy: GL row origin (bottom) from D3D SV_Position (top)
    gl_FragCoord.w = 1.0 / gl_FragCoord.w;
    frag_main();
    SPIRV_Cross_Output stage_output;
    stage_output.outColor = outColor;
    return stage_output;
}
