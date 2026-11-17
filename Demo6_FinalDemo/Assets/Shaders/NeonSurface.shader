// Opaque "polished plastic + neon" surface with environment dissolve. Unlit-cost, Quest friendly.
Shader "ViR/NeonSurface"
{
    Properties
    {
        _BaseColor ("Base Color", Color) = (0.2, 0.15, 0.35, 1)
        [HDR] _EmissionColor ("Emission", Color) = (0, 0, 0, 0)
        _Rim ("Rim Strength", Range(0, 2)) = 0.5
        [HDR] _RimColor ("Rim Color", Color) = (0.6, 0.4, 1, 1)
        _EnvChannel ("Environment Channel (0 Arcade, 1 Dance, 2 Claw, 3 UI)", Float) = 0
        [HDR] _EdgeColor ("Dissolve Edge Color", Color) = (2, 0.8, 3, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "ViRCommon.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float4 _EmissionColor;
                float _Rim;
                float4 _RimColor;
                float _EnvChannel;
                float4 _EdgeColor;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float edge = ViR_ApplyDissolve(i.positionWS, _EnvChannel);

                float3 n = normalize(i.normalWS);
                float3 v = normalize(GetCameraPositionWS() - i.positionWS);
                float3 l = normalize(float3(0.35, 0.85, -0.4));
                float diffuse = 0.45 + 0.55 * saturate(dot(n, l));
                float spec = pow(saturate(dot(n, normalize(l + v))), 48.0) * 0.35;
                float fresnel = pow(1.0 - saturate(dot(n, v)), 3.0);

                float3 col = _BaseColor.rgb * diffuse * ViR_Ambient(n) + spec;
                col += _EmissionColor.rgb;
                col += fresnel * _Rim * _RimColor.rgb;
                col += edge * _EdgeColor.rgb;
                return half4(col, 1);
            }
            ENDHLSL
        }
    }
}
