struct Field
{
    float d;
    float2 n;
    float2 q;
    float2 raw;
    float g;
};

static const float3 _454[5] = { float3(0.57099997997283935546875f, 0.0f, 0.0f), float3(0.342999994754791259765625f, 0.2060000002384185791015625f, 0.0f), float3(0.086000002920627593994140625f, 0.587999999523162841796875f, 0.086000002920627593994140625f), float3(0.0f, 0.2060000002384185791015625f, 0.342999994754791259765625f), float3(0.0f, 0.0f, 0.57099997997283935546875f) };

uniform float uF[19];
uniform float2 uSize;
Texture2D<float4> uC0 : register(t0);
SamplerState _uC0_sampler : register(s0);
Texture2D<float4> uC1 : register(t1);
SamplerState _uC1_sampler : register(s1);
Texture2D<float4> uC2 : register(t2);
SamplerState _uC2_sampler : register(s2);
Texture2D<float4> uR0 : register(t3);
SamplerState _uR0_sampler : register(s3);
Texture2D<float4> uR1 : register(t4);
SamplerState _uR1_sampler : register(s4);
Texture2D<float4> uR2 : register(t5);
SamplerState _uR2_sampler : register(s5);
uniform int uRound;
uniform float3 uLumps[7];
uniform int uPalCount;
uniform float3 uPal[9];
uniform float2 uPx;
uniform int uLive;
uniform int uRevealed;
uniform int uLens;
uniform float uLensWidth;
uniform float uAmplitude;
uniform float uAberration;
uniform float uBlurAhead;
uniform float uBlurBehind;
uniform float uBlur;
uniform float uNear;
uniform int uContent;
uniform float uFloor;
uniform float uRelease;
uniform int uSame;
uniform float uCorner;
uniform float uRimWidth;
uniform float uUneven;
uniform float uHairW;
uniform float uLead;
uniform float uTail;
uniform float uStrength;
uniform float uRimSoftness;
uniform float uPulse;
uniform float uHairO;
uniform float3 uAhead;
uniform float3 uBehind;
uniform float uHairWhite;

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

Field fieldAt(float2 p)
{
    float2 raw = p - float2(uF[0], uF[1]);
    float cs = cos(uF[14]);
    float sn = sin(uF[14]);
    float2 q = float2((cs * raw.x) + (sn * raw.y), ((-sn) * raw.x) + (cs * raw.y));
    float spine = uF[2];
    float radius = uF[3];
    float squash = uF[4];
    float time = uF[5];
    float swell = uF[7];
    float mx = q.x * squash;
    float2 v = float2(max(abs(mx) - spine, 0.0f), q.y);
    float l = max(length(v), 0.001000000047497451305389404296875f);
    float2 grad = float2((v.x * sign(q.x)) * squash, v.y) / l.xx;
    float g = max(length(grad), 0.001000000047497451305389404296875f);
    float bend;
    if (uF[15] > 0.5f)
    {
        float a = atan2(q.y, q.x);
        bend = (0.62000000476837158203125f * sin((2.0f * a) + (time * 1.10000002384185791015625f))) + (0.37999999523162841796875f * sin(((3.0f * a) - (time * 1.5f)) + 1.7000000476837158203125f));
    }
    else
    {
        float s = mx * 0.0057999999262392520904541015625f;
        bend = (0.62000000476837158203125f * sin(s + (time * 1.10000002384185791015625f))) + (0.37999999523162841796875f * sin(((s * 2.099999904632568359375f) - (time * 1.5f)) + 1.7000000476837158203125f));
    }
    float2 n = grad / g.xx;
    Field o;
    o.d = ((l - radius) / g) + (swell * bend);
    o.n = float2((cs * n.x) - (sn * n.y), (sn * n.x) + (cs * n.y));
    o.q = q;
    o.raw = raw;
    o.g = g;
    return o;
}

float heldAt(float2 p)
{
    if (uF[16] <= 0.0f)
    {
        return 1.0f;
    }
    return smoothstep(uF[16] * 0.89999997615814208984375f, uF[16] * 1.7999999523162841796875f, length(p - float2(uF[0], uF[1])));
}

float3 side(Texture2D<float4> a, SamplerState _a_sampler, Texture2D<float4> b, SamplerState _b_sampler, Texture2D<float4> c, SamplerState _c_sampler, float2 s, float tn, float tf)
{
    float2 uv = clamp(s, 0.5f.xx, uSize - 0.5f.xx) / uSize;
    float3 col = a.SampleLevel(_a_sampler, uv, 0.0f).xyz;
    if (tn > 0.0f)
    {
        col = lerp(col, b.SampleLevel(_b_sampler, uv, 0.0f).xyz, tn.xxx);
    }
    if (tf > 0.0f)
    {
        col = lerp(col, c.SampleLevel(_c_sampler, uv, 0.0f).xyz, tf.xxx);
    }
    return col;
}

float3 lensed(int which, float2 s, float2 split, float tn, float tf)
{
    if (dot(split, split) < 0.0625f)
    {
        float3 _368;
        if (which == 0)
        {
            float2 param = s;
            float param_1 = tn;
            float param_2 = tf;
            _368 = side(uC0, _uC0_sampler, uC1, _uC1_sampler, uC2, _uC2_sampler, param, param_1, param_2);
        }
        else
        {
            float2 param_3 = s;
            float param_4 = tn;
            float param_5 = tf;
            _368 = side(uR0, _uR0_sampler, uR1, _uR1_sampler, uR2, _uR2_sampler, param_3, param_4, param_5);
        }
        return _368;
    }
    float3 o = 0.0f.xxx;
    float3 _414;
    for (int i = 0; i < 5; i++)
    {
        float along = ((float(i) / 4.0f) * 2.0f) - 1.0f;
        if (which == 0)
        {
            float2 param_6 = s + (split * along);
            float param_7 = tn;
            float param_8 = tf;
            _414 = side(uC0, _uC0_sampler, uC1, _uC1_sampler, uC2, _uC2_sampler, param_6, param_7, param_8);
        }
        else
        {
            float2 param_9 = s + (split * along);
            float param_10 = tn;
            float param_11 = tf;
            _414 = side(uR0, _uR0_sampler, uR1, _uR1_sampler, uR2, _uR2_sampler, param_9, param_10, param_11);
        }
        float3 c = _414;
        o += (c * _454[i]);
    }
    return o;
}

float continuousRectSDF(float2 p, float2 halfSize, float radius)
{
    float a = min(radius * 1.52866494655609130859375f, min(halfSize.x, halfSize.y));
    float2 q = abs(p) - (halfSize - a.xx);
    bool _488 = q.x <= 0.0f;
    bool _495;
    if (!_488)
    {
        _495 = q.y <= 0.0f;
    }
    else
    {
        _495 = _488;
    }
    if (_495)
    {
        return max(abs(p.x) - halfSize.x, abs(p.y) - halfSize.y);
    }
    float2 u = q / a.xx;
    float norm = pow(pow(u.x, 3.2599999904632568359375f) + pow(u.y, 3.2599999904632568359375f), 0.3067484796047210693359375f);
    float2 gg = pow(u / max(norm, 9.9999997473787516355514526367188e-05f).xx, 2.2599999904632568359375f.xx);
    return ((norm - 1.0f) * a) / max(length(gg), 0.001000000047497451305389404296875f);
}

float edgeSDF(float2 p, float2 halfSize, float radius)
{
    if (uRound == 0)
    {
        float2 param = p;
        float2 param_1 = halfSize;
        float param_2 = radius;
        return continuousRectSDF(param, param_1, param_2);
    }
    float r = min(radius, min(halfSize.x, halfSize.y));
    float2 q = abs(p) - (halfSize - r.xx);
    return (length(max(q, 0.0f.xx)) + min(max(q.x, q.y), 0.0f)) - r;
}

float dither(float2 p)
{
    return frac(52.98291778564453125f * frac(dot(p, float2(0.067110560834407806396484375f, 0.005837149918079376220703125f)))) - 0.5f;
}

float2 perimeterAt(float2 p, float2 halfSize, float r)
{
    float ex = max(halfSize.x - r, 0.0f);
    float ey = max(halfSize.y - r, 0.0f);
    float arc = 1.57079637050628662109375f * r;
    float P = 4.0f * ((ex + ey) + arc);
    float ax = abs(p.x);
    float ay = abs(p.y);
    if ((ax > ex) && (ay > ey))
    {
        float2 v = p - float2(sign(p.x) * ex, sign(p.y) * ey);
        bool _649 = p.x >= 0.0f;
        bool _655;
        if (_649)
        {
            _655 = p.y < 0.0f;
        }
        else
        {
            _655 = _649;
        }
        float a;
        float base;
        if (_655)
        {
            a = atan2(v.x, -v.y);
            base = ex;
        }
        else
        {
            if (p.x >= 0.0f)
            {
                a = atan2(v.y, v.x);
                base = (ex + arc) + (2.0f * ey);
            }
            else
            {
                if (p.y >= 0.0f)
                {
                    a = atan2(-v.x, v.y);
                    base = ((3.0f * ex) + (2.0f * arc)) + (2.0f * ey);
                }
                else
                {
                    a = atan2(-v.y, -v.x);
                    base = ((3.0f * ex) + (3.0f * arc)) + (4.0f * ey);
                }
            }
        }
        return float2(base + (r * clamp(a, 0.0f, 1.57079637050628662109375f)), P);
    }
    bool _734;
    if (ax > ex)
    {
        _734 = true;
    }
    else
    {
        bool _742;
        if (ay > ey)
        {
            _742 = false;
        }
        else
        {
            _742 = (halfSize.x - ax) < (halfSize.y - ay);
        }
        _734 = _742;
    }
    bool sideHit = _734;
    if (sideHit)
    {
        float _764;
        if (p.x >= 0.0f)
        {
            _764 = (ex + arc) + (p.y + ey);
        }
        else
        {
            _764 = (((3.0f * ex) + (3.0f * arc)) + (2.0f * ey)) + (ey - p.y);
        }
        return float2(_764, P);
    }
    float _796;
    if (p.y < 0.0f)
    {
        float _802;
        if (p.x >= 0.0f)
        {
            _802 = p.x;
        }
        else
        {
            _802 = P + p.x;
        }
        _796 = _802;
    }
    else
    {
        _796 = ((ex + (2.0f * arc)) + (2.0f * ey)) + (ex - p.x);
    }
    return float2(_796, P);
}

float rimThickness(float s, float P)
{
    float t = 0.07999999821186065673828125f;
    for (int i = 0; i < 7; i++)
    {
        float ds = s - uLumps[i].x;
        ds -= (P * floor((ds / P) + 0.5f));
        float k = ds / uLumps[i].y;
        t += (uLumps[i].z * exp((-k) * k));
    }
    return t / 1.04980003833770751953125f;
}

float3 paletteAt(float u)
{
    float x = frac(u) * float(uPalCount);
    int i = min(int(x), (uPalCount - 1));
    int _915;
    if ((i + 1) == uPalCount)
    {
        _915 = 0;
    }
    else
    {
        _915 = i + 1;
    }
    int j = _915;
    float m = frac(x);
    m = (m * m) * (3.0f - (2.0f * m));
    return lerp(uPal[i], uPal[j], m.xxx);
}

float3 oklabToSRGB(float3 c)
{
    float l = (c.x + (0.3963377773761749267578125f * c.y)) + (0.21580375730991363525390625f * c.z);
    float m = (c.x - (0.1055613458156585693359375f * c.y)) - (0.06385417282581329345703125f * c.z);
    float s = (c.x - (0.089484177529811859130859375f * c.y)) - (1.2914855480194091796875f * c.z);
    l = (l * l) * l;
    m = (m * m) * m;
    s = (s * s) * s;
    float3 lin = clamp(float3(((4.076741695404052734375f * l) - (3.30771160125732421875f * m)) + (0.2309699356555938720703125f * s), (((-1.26843798160552978515625f) * l) + (2.60975742340087890625f * m)) - (0.341319382190704345703125f * s), (((-0.0041960864327847957611083984375f) * l) - (0.70341861248016357421875f * m)) + (1.7076146602630615234375f * s)), 0.0f.xxx, 1.0f.xxx);
    return lerp(lin * 12.9200000762939453125f, (pow(lin, 0.4166666567325592041015625f.xxx) * 1.05499994754791259765625f) - 0.054999999701976776123046875f.xxx, step(0.003130800090730190277099609375f.xxx, lin));
}

void frag_main()
{
    float2 p = float2(gl_FragCoord.x, uPx.y - gl_FragCoord.y) * (uSize.x / uPx.x);
    if (uLive == 0)
    {
        float3 _1088;
        if (uRevealed == 1)
        {
            _1088 = uR0.SampleLevel(_uR0_sampler, p / uSize, 0.0f).xyz;
        }
        else
        {
            _1088 = uC0.SampleLevel(_uC0_sampler, p / uSize, 0.0f).xyz;
        }
        outColor = float4(_1088, 1.0f);
        return;
    }
    float2 param = p;
    Field w = fieldAt(param);
    float energy = uF[6];
    float gravity = uF[10];
    float2 param_1 = p;
    float held = heldAt(param_1);
    float2 s = p;
    float2 split = 0.0f.xx;
    if (uLens == 1)
    {
        float u = w.d / (uLensWidth * ((w.d > 0.0f) ? 0.85000002384185791015625f : 1.5f));
        float lift = exp((-u) * u);
        float r = max(length(w.raw), 1.0f);
        float2 swollen = (((w.n * energy) * uAmplitude) * lift) * held;
        float2 inward = w.raw / r.xx;
        s = (p - swollen) + (((inward * gravity) * exp((-r) / 900.0f)) * held);
        split = (swollen - (((inward * gravity) * exp((-r) / 240.0f)) * held)) * uAberration;
    }
    float bu = w.d / ((w.d > 0.0f) ? uBlurAhead : uBlurBehind);
    float radius = ((energy * uBlur) * exp((-bu) * bu)) * held;
    float tn = clamp(radius / max(uNear, 0.001000000047497451305389404296875f), 0.0f, 1.0f);
    tn = (tn * tn) * (3.0f - (2.0f * tn));
    float tf = clamp((radius - uNear) / max(uBlur - uNear, 0.001000000047497451305389404296875f), 0.0f, 1.0f);
    tf = (tf * tf) * (3.0f - (2.0f * tf));
    float cover = 1.0f;
    bool _1266 = uContent == 1;
    bool _1273;
    if (_1266)
    {
        _1273 = uF[17] > 0.5f;
    }
    else
    {
        _1273 = _1266;
    }
    if (_1273)
    {
        cover = smoothstep(-60.0f, 60.0f, w.d);
    }
    if (uContent == 0)
    {
        cover = 0.0f;
    }
    float own = uFloor;
    if (own < 1.0f)
    {
        float moved = max(smoothstep(0.02999999932944774627685546875f, 0.4000000059604644775390625f, length(s - p)), smoothstep(0.02999999932944774627685546875f, 0.4000000059604644775390625f, length(split)));
        own = max(own, max(moved, smoothstep(0.0f, 0.60000002384185791015625f, radius)));
        float _1315;
        if (uRelease > 0.0f)
        {
            _1315 = smoothstep((-uRelease) - 40.0f, -uRelease, w.d);
        }
        else
        {
            _1315 = 1.0f;
        }
        float kept = _1315;
        if ((uSame == 0) && (uContent == 1))
        {
            own = max(own, (1.0f - smoothstep(0.89999997615814208984375f, 1.0f, cover)) * kept);
        }
    }
    float3 col = 0.0f.xxx;
    if (own > 0.0f)
    {
        if (uSame == 1)
        {
            int param_2 = 0;
            float2 param_3 = s;
            float2 param_4 = split;
            float param_5 = tn;
            float param_6 = tf;
            col = lensed(param_2, param_3, param_4, param_5, param_6);
        }
        else
        {
            bool _1366 = uRevealed == 1;
            bool _1373;
            if (_1366)
            {
                _1373 = w.d <= 66.0f;
            }
            else
            {
                _1373 = _1366;
            }
            bool showRevealed = _1373 && (cover < 1.0f);
            if (showRevealed)
            {
                int param_7 = 1;
                float2 param_8 = s;
                float2 param_9 = split;
                float param_10 = tn;
                float param_11 = tf;
                col = lensed(param_7, param_8, param_9, param_10, param_11);
            }
            if (cover > 0.0f)
            {
                int param_12 = 0;
                float2 param_13 = s;
                float2 param_14 = split;
                float param_15 = tn;
                float param_16 = tf;
                col = lerp(col, lensed(param_12, param_13, param_14, param_15, param_16), cover.xxx);
            }
        }
    }
    float d = w.d;
    float time = uF[5];
    float glow = uF[11];
    float rim = uF[13];
    float2 c = p - (uSize * 0.5f);
    float2 param_17 = c;
    float2 param_18 = uSize * 0.5f;
    float param_19 = uCorner;
    float inset = max(-edgeSDF(param_17, param_18, param_19), 0.0f);
    bool _1441 = rim > 0.0f;
    bool _1462;
    if (_1441)
    {
        _1462 = inset < max((uRimWidth * 2.2000000476837158203125f) * (1.0f + (1.89999997615814208984375f * uUneven)), (uHairW * 0.5f) + 0.75f);
    }
    else
    {
        _1462 = _1441;
    }
    bool nearEdge = _1462;
    if ((glow <= 0.0f) && (!nearEdge))
    {
        float2 param_20 = gl_FragCoord.xy;
        outColor = float4((col + (dither(param_20) / 255.0f).xxx) * own, own);
        return;
    }
    bool ring = uF[15] > 0.5f;
    float turn = atan2(w.q.y, w.q.x);
    float along = w.q.x * 0.0068000000901520252227783203125f;
    float _1504;
    if (ring)
    {
        _1504 = 0.5f + ((0.5f * sin((2.0f * turn) + (time * 1.39999997615814208984375f))) * cos((turn - (time * 0.699999988079071044921875f)) + 1.2000000476837158203125f));
    }
    else
    {
        _1504 = 0.5f + ((0.5f * sin((along * 1.2999999523162841796875f) + (time * 1.39999997615814208984375f))) * cos(((along * 0.60000002384185791015625f) - (time * 0.699999988079071044921875f)) + 1.2000000476837158203125f));
    }
    float lobes = _1504;
    float bandA = 0.0f;
    if ((glow > 0.0f) && (d < uLead))
    {
        if (d >= 0.0f)
        {
            float k = 1.0f - (d / uLead);
            bandA = ((k * k) * k) * ((k * ((k * 6.0f) - 15.0f)) + 10.0f);
        }
        else
        {
            bandA = pow(1.0f - clamp((-d) / (uTail * lerp(0.60000002384185791015625f, 1.2999999523162841796875f, lobes)), 0.0f, 1.0f), 2.2999999523162841796875f);
        }
        bandA *= (((glow * uStrength) * lerp(0.60000002384185791015625f, 1.0f, exp((-inset) / 140.0f))) * held);
    }
    float aroundA = atan2(c.y / uSize.y, c.x / uSize.x);
    float rimA = 0.0f;
    float hairA = 0.0f;
    float shimmer = 0.5f;
    if (nearEdge)
    {
        float2 param_21 = c;
        float2 param_22 = uSize * 0.5f;
        float param_23 = uCorner;
        float2 edge = perimeterAt(param_21, param_22, param_23);
        float thickness = 1.0f;
        if (uUneven > 0.0f)
        {
            float param_24 = edge.x;
            float param_25 = edge.y;
            thickness = max(1.0f + ((rimThickness(param_24, param_25) - 1.0f) * uUneven), 0.039999999105930328369140625f);
        }
        float hk = inset / (uRimWidth * thickness);
        float hug = exp((-hk) * hk);
        float reached = 1.0f - smoothstep((-uLead) * 0.699999988079071044921875f, uLead * 0.5f, d);
        float kept_1 = smoothstep(-uRimSoftness, uRimSoftness, d + ((uF[3] - uF[12]) / w.g));
        shimmer = 0.5f + (0.5f * sin((time * 3.400000095367431640625f) - (((edge.x / edge.y) * 4.0f) * 3.1415927410125732421875f)));
        rimA = (((hug * reached) * kept_1) * rim) * lerp(1.0f, 0.699999988079071044921875f + (0.300000011920928955078125f * shimmer), uPulse);
        if (uHairW > 0.0f)
        {
            float _line = 1.0f - smoothstep(uHairW * 0.5f, (uHairW * 0.5f) + 0.75f, inset);
            float hairKept = smoothstep(-uRimSoftness, uRimSoftness, d + ((uF[3] - uF[18]) / w.g));
            hairA = (((((_line * reached) * hairKept) * rim) * uHairO) * lerp(0.5f, 1.0f, smoothstep(0.100000001490116119384765625f, 1.5f, thickness))) * lerp(1.0f, 0.550000011920928955078125f + (0.449999988079071044921875f * shimmer), uPulse);
        }
    }
    float a = 1.0f - ((1.0f - bandA) * (1.0f - rimA));
    float total = 1.0f - ((1.0f - a) * (1.0f - hairA));
    if (total <= 0.0005000000237487256526947021484375f)
    {
        float2 param_26 = gl_FragCoord.xy;
        outColor = float4((col + (dither(param_26) / 255.0f).xxx) * own, own);
        return;
    }
    float _1808;
    if (ring)
    {
        _1808 = turn / 6.283185482025146484375f;
    }
    else
    {
        _1808 = along * 0.20000000298023223876953125f;
    }
    float _1829;
    if (ring)
    {
        _1829 = 0.0f;
    }
    else
    {
        _1829 = 0.0500000007450580596923828125f * sin((w.q.y * 0.0089999996125698089599609375f) + time);
    }
    float flow = (((0.62000000476837158203125f + _1808) + (time * 0.12999999523162841796875f)) + (d * 0.00150000001303851604461669921875f)) + _1829;
    float param_27 = flow;
    float3 lab = paletteAt(param_27);
    lab = lerp(lab, uAhead, (0.5f * exp(-pow((d - 30.0f) / 50.0f, 2.0f))).xxx);
    lab = lerp(lab, uBehind, (0.5f * exp(-pow((d + 84.0f) / 72.0f, 2.0f))).xxx);
    float3 _1877 = lab;
    float2 _1879 = _1877.yz * 1.2200000286102294921875f;
    lab.y = _1879.x;
    lab.z = _1879.y;
    lab = lerp(lab, float3(0.9900000095367431640625f, 0.0f, 0.0f), (0.699999988079071044921875f * exp(-pow((d + 8.0f) / 26.0f, 2.0f))).xxx);
    float param_28 = ((aroundA / 6.283185482025146484375f) + (time * (0.119999997317790985107421875f + (0.25f * uPulse)))) + (inset * 0.00120000005699694156646728515625f);
    float3 rimLab = paletteAt(param_28);
    float3 _1915 = rimLab;
    float2 _1917 = _1915.yz * 1.10000002384185791015625f;
    rimLab.y = _1917.x;
    rimLab.z = _1917.y;
    lab = lerp(lab, rimLab, (rimA / ((rimA + bandA) + 9.9999997473787516355514526367188e-05f)).xxx);
    float3 param_29 = lab;
    float3 rgb = oklabToSRGB(param_29);
    if (hairA > 0.0f)
    {
        float3 param_30 = rimLab;
        float3 hair = lerp(oklabToSRGB(param_30), 1.0f.xxx, (uHairWhite * (0.5f + (0.5f * shimmer))).xxx);
        rgb = (((rgb * a) * (1.0f - hairA)) + (hair * hairA)) / total.xxx;
    }
    float2 param_31 = gl_FragCoord.xy;
    float _noise = (dither(param_31) * 2.0f) / 255.0f;
    float over = clamp(total + _noise, 0.0f, 1.0f);
    outColor = float4(((col * own) * (1.0f - over)) + (clamp(rgb + _noise.xxx, 0.0f.xxx, 1.0f.xxx) * over), 1.0f - ((1.0f - own) * (1.0f - over)));
}

SPIRV_Cross_Output main(SPIRV_Cross_Input stage_input)
{
    gl_FragCoord = stage_input.gl_FragCoord;
    gl_FragCoord.y = uPx.y - gl_FragCoord.y; // Classy: GL row origin
    gl_FragCoord.w = 1.0 / gl_FragCoord.w;
    frag_main();
    SPIRV_Cross_Output stage_output;
    stage_output.outColor = outColor;
    return stage_output;
}
