// Transparent tinted glass / UI backing with a fresnel glow edge and environment dissolve.
Shader "ViR/NeonGlass"
{
    Properties
    {
        _BaseColor ("Tint (alpha = opacity)", Color) = (0.3, 0.6, 1, 0.12)
        _Rim ("Rim Strength", Range(0, 3)) = 1
        [HDR] _RimColor ("Rim Color", Color) = (0.5, 0.9, 1, 1)
        _EnvChannel ("Environment Channel", Float) = 0
        [HDR] _EdgeColor ("Dissolve Edge Color", Color) = (2, 0.8, 3, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "ViRCommon.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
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
                float fresnel = pow(1.0 - abs(dot(n, v)), 2.5);
                float3 col = _BaseColor.rgb + fresnel * _Rim * _RimColor.rgb + edge * _EdgeColor.rgb;
                float a = saturate(_BaseColor.a + fresnel * _Rim * 0.6 + edge);
                return half4(col, a);
            }
            ENDHLSL
        }
    }
}
