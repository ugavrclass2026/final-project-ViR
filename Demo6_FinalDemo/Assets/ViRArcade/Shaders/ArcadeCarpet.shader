// Blacklight arcade carpet: near-black pile with glowing neon squiggles, planets, rings and stars,
// like the cosmic carpets in real arcades and bowling alleys. Procedural in world space (no texture),
// fades out at the edge so the real floor shows beyond it in passthrough.
Shader "ViR/ArcadeCarpet"
{
    Properties
    {
        _Base ("Pile colour", Color) = (0.03, 0.02, 0.07, 0.92)
        [HDR] _C1 ("Neon 1", Color) = (0.1, 0.92, 1, 1)
        [HDR] _C2 ("Neon 2", Color) = (1, 0.25, 0.72, 1)
        [HDR] _C3 ("Neon 3", Color) = (1, 0.92, 0.35, 1)
        [HDR] _C4 ("Neon 4", Color) = (0.58, 0.22, 1, 1)
        _Scale ("Pattern scale", Float) = 1
        _Radius ("Fade radius (m)", Float) = 4
        _Glow ("Glow", Range(0, 2)) = 0.85
        _EnvChannel ("Environment Channel", Float) = 0
        [HDR] _EdgeColor ("Dissolve Edge Color", Color) = (2, 0.8, 3, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-20" }

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "ViRCommon.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Base;
                float4 _C1, _C2, _C3, _C4;
                float _Scale;
                float _Radius;
                float _Glow;
                float _EnvChannel;
                float4 _EdgeColor;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 centerWS : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.centerWS = TransformObjectToWorld(float3(0, 0, 0));
                o.positionCS = TransformWorldToHClip(o.positionWS);
                return o;
            }

            float2 Hash22(float2 p)
            {
                float3 q = frac(float3(p.xyx) * float3(0.1031, 0.1030, 0.0973));
                q += dot(q, q.yzx + 33.33);
                return frac((q.xx + q.yz) * q.zy);
            }

            float3 Pick(float h)
            {
                return h < 0.25 ? _C1.rgb : h < 0.5 ? _C2.rgb : h < 0.75 ? _C3.rgb : _C4.rgb;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float edge = ViR_ApplyDissolve(i.positionWS, _EnvChannel);
                float2 w = (i.positionWS.xz - i.centerWS.xz) / _Scale;
                float aa = max(fwidth(w.x), 1e-4) * 1.5;

                // Pile: fine fibre noise so it reads as carpet, not plastic
                float fibre = ViR_ValueNoise(float3(w * 90.0, 0)) * 0.5 + ViR_ValueNoise(float3(w * 23.0, 1)) * 0.5;
                float3 col = _Base.rgb * (0.7 + 0.6 * fibre);
                float3 glow = 0;

                // Squiggles: wavy neon worms, one per 0.7 m cell
                {
                    float2 c = floor(w / 0.7);
                    float2 h = Hash22(c);
                    float2 f = (frac(w / 0.7) - 0.5) * 0.7;
                    float ang = h.x * 6.2832;
                    float2 r = float2(cos(ang) * f.x - sin(ang) * f.y, sin(ang) * f.x + cos(ang) * f.y);
                    float wave = r.y - 0.06 * sin(r.x * 22.0 + h.y * 6.0);
                    float len = 1.0 - smoothstep(0.2, 0.26, abs(r.x));
                    float stroke = (1.0 - smoothstep(0.012, 0.012 + aa, abs(wave))) * len;
                    glow += Pick(h.y) * stroke;
                }
                // Planets with rings, one per 1.1 m cell (only some cells)
                {
                    float2 c = floor(w / 1.1 + 0.37);
                    float2 h = Hash22(c + 17.0);
                    float2 f = (frac(w / 1.1 + 0.37) - 0.5) * 1.1 - (h - 0.5) * 0.4;
                    float rad = 0.05 + 0.05 * h.x;
                    float disc = 1.0 - smoothstep(rad, rad + aa, length(f));
                    float2 rf = float2(f.x, f.y * 2.6);
                    float ringD = abs(length(rf) - rad * 1.9);
                    float ring = (1.0 - smoothstep(0.008, 0.008 + aa, ringD)) * step(0.45, h.y);
                    float show = step(0.35, frac(h.x * 7.13));
                    glow += Pick(frac(h.y * 3.7)) * (disc * 0.8 + ring) * show;
                }
                // Stars and dots
                {
                    float2 c = floor(w / 0.16);
                    float2 h = Hash22(c + 41.0);
                    float2 f = (frac(w / 0.16) - 0.5) * 0.16 - (h - 0.5) * 0.09;
                    float d = length(f);
                    float star = (1.0 - smoothstep(0.006, 0.006 + aa, d)) * step(0.55, h.x);
                    // four-point sparkle on a few
                    float spark = step(0.92, h.y) * (1.0 - smoothstep(0.0, 0.003 + aa, min(abs(f.x), abs(f.y)))) * (1.0 - smoothstep(0.0, 0.03, d));
                    glow += Pick(h.y) * (star + spark);
                }

                col += glow * _Glow;
                float dist = length(i.positionWS.xz - i.centerWS.xz);
                float fade = 1.0 - smoothstep(_Radius * 0.6, _Radius, dist);
                col += edge * _EdgeColor.rgb;
                return half4(col, saturate(_Base.a * fade + edge));
            }
            ENDHLSL
        }
    }
}
