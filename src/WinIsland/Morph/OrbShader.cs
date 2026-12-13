namespace WinIsland.Morph
{
    /// <summary>
    /// SkSL source for the orb. Every look is a weighted blend of signed-distance shapes, so changing
    /// the weights morphs one look into another with no pop. Output is premultiplied RGBA.
    /// Compiled once per process (see <see cref="OrbView"/>).
    /// </summary>
    public static class OrbShader
    {
        public const string Source = @"
uniform float2 iResolution;
uniform float  iTime;
uniform float  iLevel;    // 0..1 audio / activity
uniform float  iSpin;     // rotation angle, radians
uniform float4 wA;        // weights: circle, blob, flower, star
uniform float4 wB;        // weights: duet, saturn, wave, (spare = circle)
uniform float4 c0; uniform float4 c1; uniform float4 c2; uniform float4 c3;   // palette

const float PI = 3.14159265;

float smin(float a, float b, float k) {
    float h = clamp(0.5 + 0.5 * (b - a) / k, 0.0, 1.0);
    return mix(b, a, h) - k * h * (1.0 - h);
}

float3 palette(float x) {
    x = fract(x) * 4.0;
    float3 col = mix(c0.rgb, c1.rgb, clamp(x, 0.0, 1.0));
    col = mix(col, c2.rgb, clamp(x - 1.0, 0.0, 1.0));
    col = mix(col, c3.rgb, clamp(x - 2.0, 0.0, 1.0));
    col = mix(col, c0.rgb, clamp(x - 3.0, 0.0, 1.0));
    return col;
}

float shapeSdf(float2 p, float t) {
    float r = length(p);
    float a = atan(p.y, p.x);
    float R = 0.62;
    float dCircle = r - R;
    float dBlob   = r - R * (0.92 + (0.05 + 0.12 * iLevel) * sin(3.0 * a + t * 1.7) + 0.04 * sin(5.0 * a - t * 2.3));
    float dFlower = r - R * (0.86 + 0.14 * cos(5.0 * a + t * 2.0));
    float dStar   = r - R * (0.72 + 0.40 * pow(abs(cos(3.0 * a)), 6.0));
    float2 o      = float2(cos(t * 0.9), sin(t * 0.9)) * 0.28 * (0.6 + 0.4 * sin(t * 0.5));
    float dDuet   = smin(length(p - o) - 0.36, length(p + o) - 0.36, 0.22);
    float dSaturn = r - R * 0.72;
    float dWave   = r - R * (0.95 + 0.05 * sin(12.0 * a - t * 6.0) * (0.4 + iLevel));
    return dot(wA, float4(dCircle, dBlob, dFlower, dStar))
         + dot(wB, float4(dDuet, dSaturn, dWave, dCircle));
}

half4 main(float2 fc) {
    float s  = min(iResolution.x, iResolution.y);
    float2 p = (fc - 0.5 * iResolution) / (0.5 * s);          // -1..1
    float cs = cos(iSpin), sn = sin(iSpin);
    float2 q = float2(cs * p.x - sn * p.y, sn * p.x + cs * p.y);
    float t  = iTime;
    float px = 2.0 / s;

    // body
    float d    = shapeSdf(q, t);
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
    col += pow(diff, 24.0) * 0.35;                               // specular
    col += smoothstep(-0.12, 0.0, d) * 0.25 * palette(sw + 0.5); // rim light

    float3 prem = col * body;
    float alpha = body;

    // Saturn ring: back half hidden by the planet, front half drawn over it; fades with its weight
    float tilt  = 0.32;
    float2 rp   = float2(q.x, q.y / tilt);
    float ringD = abs(length(rp) - 0.82) - 0.09;
    float ring  = smoothstep(px / tilt, -px / tilt, ringD) * wB.y;
    float vis   = q.y > 0.0 ? ring : ring * (1.0 - body);
    float3 ringCol = mix(c2.rgb, c3.rgb, 0.5 + 0.5 * sin(length(rp) * 40.0));
    prem  = prem * (1.0 - vis) + ringCol * vis;
    alpha = alpha * (1.0 - vis) + vis;

    // outer glow, faded out before the edge of the box so it never shows a square
    float edge = smoothstep(1.0, 0.8, max(abs(p.x), abs(p.y)));
    float glow = exp(-max(d, 0.0) * 9.0) * 0.45 * (0.6 + 0.4 * iLevel) * (1.0 - alpha) * edge;
    prem  += palette(t * 0.05) * glow;
    alpha += glow;

    return half4(half3(prem), half(alpha));    // premultiplied
}";
    }
}
