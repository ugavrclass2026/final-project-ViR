// Textured toy (VelChat-generated prizes): base texture with soft fake lighting, a coloured rim so the
// toys pop under neon, and environment dissolve. Two-sided: generated surfaces can be single-sided.
Shader "ViR/PrizeToy"
{
    Properties
    {
        _BaseMap ("Texture", 2D) = "white" {}
        _Tint ("Tint", Color) = (1, 1, 1, 1)
        _Rim ("Rim Strength", Range(0, 2)) = 0.6
        [HDR] _RimColor ("Rim Color", Color) = (0.7, 0.5, 1, 1)
        _EnvChannel ("Environment Channel", Float) = 0
        [HDR] _EdgeColor ("Dissolve Edge Color", Color) = (2, 0.8, 3, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "ViRCommon.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _Tint;
                float _Rim;
                float4 _RimColor;
                float _EnvChannel;
                float4 _EdgeColor;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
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
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                return o;
            }

            half4 frag(Varyings i, bool front : SV_IsFrontFace) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float edge = ViR_ApplyDissolve(i.positionWS, _EnvChannel);
                float3 n = normalize(i.normalWS) * (front ? 1 : -1);
                float3 v = normalize(GetCameraPositionWS() - i.positionWS);
                float3 l = normalize(float3(0.3, 0.85, -0.45));
                float wrap = saturate((dot(n, l) + 0.4) / 1.4);       // soft, plush-friendly wrap lighting
                float3 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb * _Tint.rgb;
                float fresnel = pow(1.0 - saturate(dot(n, v)), 3.0);
                float3 col = albedo * (0.5 + 0.7 * wrap) * ViR_Ambient(n);
                col += fresnel * _Rim * _RimColor.rgb;
                col += edge * _EdgeColor.rgb;
                return half4(col, 1);
            }
            ENDHLSL
        }
    }
}
