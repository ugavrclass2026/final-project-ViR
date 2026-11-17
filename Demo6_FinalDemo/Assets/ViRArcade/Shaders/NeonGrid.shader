// Transparent animated neon floor grid. Fades out toward the edge so the real floor shows through passthrough.
Shader "ViR/NeonGrid"
{
    Properties
    {
        [HDR] _LineColor ("Line Color", Color) = (0.2, 0.9, 1, 1)
        [HDR] _PulseColor ("Pulse Color", Color) = (1, 0.3, 0.9, 1)
        _FillColor ("Fill (alpha = opacity)", Color) = (0.08, 0.02, 0.15, 0.35)
        _CellSize ("Cell Size (m)", Float) = 0.5
        _LineWidth ("Line Width", Range(0.005, 0.2)) = 0.03
        _Radius ("Fade Radius (m)", Float) = 3.5
        _PulseSpeed ("Pulse Speed", Float) = 0.8
        _EnvChannel ("Environment Channel", Float) = 0
        [HDR] _EdgeColor ("Dissolve Edge Color", Color) = (2, 0.8, 3, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-10" }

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
                float4 _LineColor;
                float4 _PulseColor;
                float4 _FillColor;
                float _CellSize;
                float _LineWidth;
                float _Radius;
                float _PulseSpeed;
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

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float edge = ViR_ApplyDissolve(i.positionWS, _EnvChannel);

                float2 p = (i.positionWS.xz - i.centerWS.xz) / _CellSize;
                // Distance to the nearest grid line, in cell units (0..0.5), anti-aliased with fwidth.
                float2 d = abs(frac(p - 0.5) - 0.5);
                float2 aa = fwidth(p);
                float2 lines = 1.0 - smoothstep(_LineWidth, _LineWidth + aa, d);
                float lineMask = max(lines.x, lines.y);

                float dist = length(i.positionWS.xz - i.centerWS.xz);
                float fade = 1.0 - smoothstep(_Radius * 0.55, _Radius, dist);
                float pulse = pow(saturate(sin(dist * 2.2 - _Time.y * _PulseSpeed * 6.2831) * 0.5 + 0.5), 8.0);

                float3 lineCol = lerp(_LineColor.rgb, _PulseColor.rgb, pulse);
                float3 col = lerp(_FillColor.rgb, lineCol, lineMask) + edge * _EdgeColor.rgb;
                float a = saturate((_FillColor.a + lineMask * (0.75 + pulse * 0.25)) * fade + edge);
                return half4(col, a);
            }
            ENDHLSL
        }
    }
}
