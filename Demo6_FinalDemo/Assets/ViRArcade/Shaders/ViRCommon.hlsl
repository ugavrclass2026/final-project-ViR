#ifndef VIR_COMMON_INCLUDED
#define VIR_COMMON_INCLUDED

// Set every frame by EnvironmentManager.
// Dissolve amount per environment channel: x = Arcade, y = Dance, z = Claw, w = Air Hockey (0..1, 1 = fully gone).
// Channel 4 (UI) is never dissolved.
float4 _ArcadeDissolve;
// Channels 4..7 (x = Zap-a-Zorb). Channel 15 (UI) is never dissolved.
float4 _ArcadeDissolve2;
// Hemisphere "ambient" tint for the active environment. a > 0 means it has been set.
float4 _ArcadeAmbientTop;
float4 _ArcadeAmbientBottom;

float ViR_Hash13(float3 p)
{
    p = frac(p * 0.1031);
    p += dot(p, p.zyx + 31.32);
    return frac((p.x + p.y) * p.z);
}

float ViR_ValueNoise(float3 p)
{
    float3 i = floor(p);
    float3 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    float n000 = ViR_Hash13(i);
    float n100 = ViR_Hash13(i + float3(1, 0, 0));
    float n010 = ViR_Hash13(i + float3(0, 1, 0));
    float n110 = ViR_Hash13(i + float3(1, 1, 0));
    float n001 = ViR_Hash13(i + float3(0, 0, 1));
    float n101 = ViR_Hash13(i + float3(1, 0, 1));
    float n011 = ViR_Hash13(i + float3(0, 1, 1));
    float n111 = ViR_Hash13(i + float3(1, 1, 1));
    float nx00 = lerp(n000, n100, f.x);
    float nx10 = lerp(n010, n110, f.x);
    float nx01 = lerp(n001, n101, f.x);
    float nx11 = lerp(n011, n111, f.x);
    return lerp(lerp(nx00, nx10, f.y), lerp(nx01, nx11, f.y), f.z);
}

float ViR_EnvDissolve(float channel)
{
    float4 mask = float4(channel < 0.5, abs(channel - 1.0) < 0.5, abs(channel - 2.0) < 0.5, abs(channel - 3.0) < 0.5);
    float4 mask2 = float4(abs(channel - 4.0) < 0.5, abs(channel - 5.0) < 0.5, abs(channel - 6.0) < 0.5, abs(channel - 7.0) < 0.5);
    return saturate(dot(_ArcadeDissolve, mask) + dot(_ArcadeDissolve2, mask2));
}

// Clips dissolved pixels and returns 0..1 edge glow for pixels right at the dissolve front.
float ViR_ApplyDissolve(float3 positionWS, float channel)
{
    float d = ViR_EnvDissolve(channel);
    if (d <= 0.001) return 0.0;
    float n = ViR_ValueNoise(positionWS * 3.5) * 0.65 + ViR_ValueNoise(positionWS * 11.0) * 0.35;
    float threshold = d * 1.1 - 0.05;
    clip(n - threshold);
    return 1.0 - saturate((n - threshold) / 0.08);
}

// Cheap fake lighting so everything reads as 3D without real-time lights (Quest friendly).
float3 ViR_Ambient(float3 normalWS)
{
    if (_ArcadeAmbientTop.a <= 0.0) return float3(1, 1, 1);
    return lerp(_ArcadeAmbientBottom.rgb, _ArcadeAmbientTop.rgb, normalWS.y * 0.5 + 0.5);
}

#endif
