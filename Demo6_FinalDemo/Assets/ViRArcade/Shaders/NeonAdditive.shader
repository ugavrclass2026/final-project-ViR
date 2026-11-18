// Additive soft glow: particles (shape 0), glow strips behind neon tubes (shape 1), light beams (shape 2).
// No textures needed. Uses vertex color, so particle color-over-lifetime works.
Shader "ViR/NeonAdditive"
{
    Properties
    {
        [HDR] _Color ("Color", Color) = (1, 0.4, 1, 1)
        [Enum(Soft Circle,0,Strip,1,Beam,2,Trail,3)] _Shape ("Shape", Float) = 0
        _Intensity ("Intensity", Range(0, 4)) = 1
        _EnvChannel ("Environment Channel", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+10" "IgnoreProjector" = "True" }

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha One
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "ViRCommon.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
                float _Shape;
                float _Intensity;
                float _EnvChannel;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 color : COLOR;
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
                o.color = v.color;
                o.uv = v.uv;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float fadeEnv = 1.0 - ViR_EnvDissolve(_EnvChannel);
                float a;
                if (_Shape < 0.5)
                {
                    float r = length(i.uv - 0.5) * 2.0;
                    a = pow(saturate(1.0 - r), 2.0);
                }
                else if (_Shape < 1.5)
                {
                    float d = abs(i.uv.x - 0.5) * 2.0; // strip runs along V, falls off across U
                    a = pow(saturate(1.0 - d), 2.5);
                }
                else if (_Shape > 2.5)
                {
                    // Trail (TrailRenderer: v runs across the ribbon; fade along it comes from vertex colour)
                    a = pow(saturate(1.0 - abs(i.uv.y - 0.5) * 2.0), 2.0);
                }
                else
                {
                    float3 n = normalize(i.normalWS);
                    float3 v = normalize(GetCameraPositionWS() - i.positionWS);
                    float facing = pow(abs(dot(n, v)), 1.5);
                    a = facing * pow(saturate(1.0 - i.uv.y), 1.5) * 0.35;
                }
                float3 col = _Color.rgb * i.color.rgb * _Intensity;
                return half4(col, saturate(a * i.color.a * _Color.a * fadeEnv));
            }
            ENDHLSL
        }
    }
}
