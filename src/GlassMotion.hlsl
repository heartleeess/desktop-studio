// Rounded button bevel and local refraction.
// Optical reference: https://github.com/Muggleee/liquid-glass
sampler2D Scene : register(s0);
float2 Focus : register(c0);
float Activity : register(c1);
float2 Bounds : register(c2);

float4 main(float2 uv : TEXCOORD0) : COLOR0 {
    float2 pixel = (uv - 0.5) * Bounds;
    float radius = min(10.0, Bounds.y * 0.5);
    float2 inset = abs(pixel) - Bounds * 0.5 + radius;
    float2 corner = max(inset, 0.0);
    float distance = length(corner) + min(max(inset.x, inset.y), 0.0) - radius;
    float2 axis = float2(step(inset.y, inset.x), step(inset.x, inset.y));
    float2 normal = normalize(corner + axis * 0.001) * sign(pixel);
    float bevel = saturate(1.0 + distance * 0.21);

    float2 offset = uv - Focus;
    float2 local = offset * float2(Bounds.x / Bounds.y, 1.0);
    float falloff = saturate(1.0 - dot(local, local) * 13.0);
    float lens = falloff * falloff * Activity;
    float2 shift = offset * (0.42 * lens) - normal * (3.5 * bevel * bevel) / Bounds;
    float4 color = tex2D(Scene, saturate(uv + shift));
    color.r = tex2D(Scene, saturate(uv + shift * 1.22)).r;
    color.b = tex2D(Scene, saturate(uv + shift * 0.78)).b;

    float facing = saturate(0.42 - dot(normal, float2(0.23, 0.51)));
    float highlight = bevel * bevel * facing * 0.35 + lens * 0.28;
    color.rgb += (color.a - color.rgb) * highlight;
    return color;
}


