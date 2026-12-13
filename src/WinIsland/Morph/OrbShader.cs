namespace WinIsland.Morph
{
    /// <summary>
    /// SkSL source for the orb. The orb is always morphing between two shapes, iA and iB (indexes into
    /// <see cref="OrbIcon"/>), by iMix. Only those two signed-distance functions run per pixel, so adding
    /// icons does not make a frame slower. iMix may overshoot past 1 a little: the shape "pops" past its
    /// target and settles. Output is premultiplied RGBA.
    /// </summary>
    public static class OrbShader
    {
        public const string Source = @"
uniform float2 iResolution;
uniform float  iTime;
uniform float  iLevel;    // 0..1 audio / activity
uniform float  iSpin;     // rotation angle, radians
uniform float  iA;        // shape we come from (OrbIcon index)
uniform float  iB;        // shape we go to
uniform float  iMix;      // 0 = A, 1 = B (may overshoot slightly)
uniform float  iRing;     // Saturn ring weight 0..1
uniform float2 iScale;    // squash and stretch
uniform float4 c0; uniform float4 c1; uniform float4 c2; uniform float4 c3;   // palette

const float PI = 3.14159265;
const float R  = 0.62;

float dot2(float2 v) { return dot(v, v); }

float3 palette(float x) {
    x = fract(x) * 4.0;
    float3 col = mix(c0.rgb, c1.rgb, clamp(x, 0.0, 1.0));
    col = mix(col, c2.rgb, clamp(x - 1.0, 0.0, 1.0));
    col = mix(col, c3.rgb, clamp(x - 2.0, 0.0, 1.0));
    col = mix(col, c0.rgb, clamp(x - 3.0, 0.0, 1.0));
    return col;
}

float smin(float a, float b, float k) {
    float h = clamp(0.5 + 0.5 * (b - a) / k, 0.0, 1.0);
    return mix(b, a, h) - k * h * (1.0 - h);
}

float sdSeg(float2 p, float2 a, float2 b) {
    float2 pa = p - a, ba = b - a;
    float h = clamp(dot(pa, ba) / dot(ba, ba), 0.0, 1.0);
    return length(pa - ba * h);
}

float sdBox(float2 p, float2 b) {
    float2 d = abs(p) - b;
    return length(max(d, 0.0)) + min(max(d.x, d.y), 0.0);
}

float sdTri(float2 p, float2 p0, float2 p1, float2 p2) {
    float2 e0 = p1 - p0, e1 = p2 - p1, e2 = p0 - p2;
    float2 v0 = p - p0, v1 = p - p1, v2 = p - p2;
    float2 pq0 = v0 - e0 * clamp(dot(v0, e0) / dot(e0, e0), 0.0, 1.0);
    float2 pq1 = v1 - e1 * clamp(dot(v1, e1) / dot(e1, e1), 0.0, 1.0);
    float2 pq2 = v2 - e2 * clamp(dot(v2, e2) / dot(e2, e2), 0.0, 1.0);
    float s = sign(e0.x * e2.y - e0.y * e2.x);
    float2 d = min(min(float2(dot(pq0, pq0), s * (v0.x * e0.y - v0.y * e0.x)),
                       float2(dot(pq1, pq1), s * (v1.x * e1.y - v1.y * e1.x))),
                       float2(dot(pq2, pq2), s * (v2.x * e2.y - v2.y * e2.x)));
    return -sqrt(d.x) * sign(d.y);
}

float sdHeart(float2 p) {
    p.x = abs(p.x);
    if (p.y + p.x > 1.0) return sqrt(dot2(p - float2(0.25, 0.75))) - sqrt(2.0) / 4.0;
    return sqrt(min(dot2(p - float2(0.0, 1.0)), dot2(p - 0.5 * max(p.x + p.y, 0.0)))) * sign(p.x - p.y);
}

float sdMoon(float2 p, float d, float ra, float rb) {
    p.y = abs(p.y);
    float a = (ra * ra - rb * rb + d * d) / (2.0 * d);
    float b = sqrt(max(ra * ra - a * a, 0.0));
    if (d * (p.x * b - p.y * a) > d * d * max(b - p.y, 0.0)) return length(p - float2(a, b));
    return max(length(p) - ra, -(length(p - float2(d, 0.0)) - rb));
}

// q: rotated position, y down (screen). u: same with y up, for the upright icons.
float shape(float id, float2 q, float t) {
    int k = int(id + 0.5);
    float r = length(q);
    float a = atan(q.y, q.x);
    float2 u = float2(q.x, -q.y);
    if (k == 0) return r - R;                                                             // circle
    if (k == 1) return r - R * (0.92 + (0.05 + 0.12 * iLevel) * sin(3.0 * a + t * 1.7) + 0.04 * sin(5.0 * a - t * 2.3)); // blob
    if (k == 2) return r - R * (0.86 + 0.14 * cos(5.0 * a + t * 2.0));                     // flower
    if (k == 3) return r - R * (0.72 + 0.40 * pow(abs(cos(3.0 * a)), 6.0));                // star
    if (k == 4) {                                                                         // duet
        float2 o = float2(cos(t * 0.9), sin(t * 0.9)) * 0.28 * (0.6 + 0.4 * sin(t * 0.5));
        return smin(length(q - o) - 0.36, length(q + o) - 0.36, 0.22);
    }
    if (k == 5) return r - R * 0.72;                                                      // saturn (planet)
    if (k == 6) return r - R * (0.95 + 0.05 * sin(12.0 * a - t * 6.0) * (0.4 + iLevel));   // wave
    if (k == 7) return sdHeart(u + float2(0.0, 0.5));                                     // heart
    if (k == 8) {                                                                         // music note
        float h1 = length((u - float2(-0.30, -0.36)) * float2(1.0, 1.25)) / 1.12 - 0.2;
        float h2 = length((u - float2(0.26, -0.26)) * float2(1.0, 1.25)) / 1.12 - 0.2;
        float s1 = sdBox(u - float2(-0.13, 0.05), float2(0.065, 0.41));
        float s2 = sdBox(u - float2(0.43, 0.15), float2(0.065, 0.41));
        float bm = sdSeg(u, float2(-0.13, 0.42), float2(0.43, 0.52)) - 0.1;
        return min(min(min(h1, h2), min(s1, s2)), bm);
    }
    if (k == 9) {                                                                         // lightning bolt
        float t1 = sdTri(u, float2(0.16, 0.66), float2(-0.36, -0.03), float2(0.06, -0.03));
        float t2 = sdTri(u, float2(-0.16, -0.66), float2(0.36, 0.05), float2(-0.06, 0.05));
        return min(t1, t2) - 0.03;
    }
    if (k == 10) {                                                                        // crescent moon
        float cs = cos(0.45), sn = sin(0.45);
        float2 m = float2(cs * u.x + sn * u.y, -sn * u.x + cs * u.y) + float2(0.1, 0.0);
        return sdMoon(m, 0.34, 0.6, 0.5);
    }
    if (k == 11) {                                                                        // cloud
        float d = length(u - float2(-0.30, -0.06)) - 0.25;
        d = smin(d, length(u - float2(0.02, 0.12)) - 0.33, 0.08);
        d = smin(d, length(u - float2(0.32, -0.03)) - 0.25, 0.08);
        return smin(d, sdBox(u - float2(0.0, -0.18), float2(0.42, 0.13)) - 0.13, 0.08);
    }
    if (k == 12) return sdTri(u, float2(-0.26, 0.46), float2(-0.26, -0.46), float2(0.54, 0.0)) - 0.07; // play
    if (k == 13) return min(sdSeg(u, float2(-0.44, 0.02), float2(-0.13, -0.30)),            // check mark
                            sdSeg(u, float2(-0.13, -0.30), float2(0.46, 0.33))) - 0.135;
    if (k == 14) return r - R * (0.30 + 0.80 * pow(abs(cos(2.0 * a)), 10.0));              // sparkle
    if (k == 15) return smin(length(u - float2(0.0, -0.16)) - 0.42,                       // drop
                             sdTri(u, float2(0.0, 0.66), float2(-0.33, -0.04), float2(0.33, -0.04)), 0.1);
    // 16: chat bubble
    return min(sdBox(u - float2(0.0, 0.1), float2(0.38, 0.2)) - 0.22,
               sdTri(u, float2(-0.32, -0.18), float2(-0.04, -0.18), float2(-0.44, -0.56)));
}

half4 main(float2 fc) {
    float s  = min(iResolution.x, iResolution.y);
    float2 p = (fc - 0.5 * iResolution) / (0.5 * s);          // -1..1
    float cs = cos(iSpin), sn = sin(iSpin);
    float2 q = float2(cs * p.x - sn * p.y, sn * p.x + cs * p.y) / iScale;
    float t  = iTime;
    float px = 2.0 / s;

    // body: morph between two shapes
    float d    = mix(shape(iA, q, t), shape(iB, q, t), iMix);
    float body = smoothstep(px, -px, d);
    float a    = atan(q.y, q.x);
    float r    = length(q);
    float sw   = a / (2.0 * PI) + t * 0.06 + 0.25 * sin(r * 5.0 - t * 1.3) + 0.15 * sin(a * 2.0 + t * 0.7);
    float3 col = palette(sw);

    // fake 3D lighting (light from top-left)
    float2 qs  = q / 0.7;
    float3 n   = normalize(float3(qs, sqrt(max(0.0, 1.0 - dot(qs, qs)))));
    float diff = clamp(dot(n, normalize(float3(-0.5, -0.6, 0.8))), 0.0, 1.0);
    col *= 0.55 + 0.6 * diff;
    col += pow(diff, 24.0) * 0.35;                                // specular
    col += smoothstep(-0.12, 0.0, d) * 0.25 * palette(sw + 0.5);   // rim light

    float3 prem = col * body;
    float alpha = body;

    // Saturn ring: back half hidden by the planet, front half drawn over it; fades with its weight
    if (iRing > 0.001) {
        float tilt  = 0.32;
        float2 rp   = float2(q.x, q.y / tilt);
        float ringD = abs(length(rp) - 0.82) - 0.09;
        float ring  = smoothstep(px / tilt, -px / tilt, ringD) * iRing;
        float vis   = q.y > 0.0 ? ring : ring * (1.0 - body);
        float3 ringCol = mix(c2.rgb, c3.rgb, 0.5 + 0.5 * sin(length(rp) * 40.0));
        prem  = prem * (1.0 - vis) + ringCol * vis;
        alpha = alpha * (1.0 - vis) + vis;
    }

    // outer glow, faded out before the edge of the box so it never shows a square
    float edge = smoothstep(1.0, 0.8, max(abs(p.x), abs(p.y)));
    float glow = exp(-max(d, 0.0) * 9.0) * 0.45 * (0.6 + 0.4 * iLevel) * (1.0 - alpha) * edge;
    prem  += palette(t * 0.05) * glow;
    alpha += glow;

    return half4(half3(prem), half(alpha));    // premultiplied
}";
    }
}
