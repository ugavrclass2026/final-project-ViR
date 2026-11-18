// Air hockey playing surface: dark glossy deck with a grid of air holes, neon markings (centre line,
// face-off circle, goal creases), a soft glow under the puck and mallets, and a goal flash.
// UV: u across the table (0..1 = -W/2..W/2), v along it (0 = side B end, 1 = side A end; the quad lies flat with v toward +Z).
Shader "ViR/AirTableSurface"
{
    Properties
    {
        _Size ("Table size (W, L) m", Vector) = (0.95, 1.9, 0, 0)
        _Base ("Deck colour", Color) = (0.04, 0.03, 0.1, 1)
        [HDR] _LineA ("Side A colour", Color) = (0.1, 0.9, 1, 1)
        [HDR] _LineB ("Side B colour", Color) = (1, 0.25, 0.75, 1)
        [HDR] _Center ("Centre colour", Color) = (0.6, 0.3, 1, 1)
        _HoleSpacing ("Air hole spacing (m)", Float) = 0.025
        _Air ("Air on (0..1)", Range(0, 1)) = 1
        _Puck ("Puck (x, y table m, glow, speed)", Vector) = (0, 0, 1, 0)
        _MalletA ("Mallet A (x, y)", Vector) = (0, -0.6, 0, 0)
        _MalletB ("Mallet B (x, y)", Vector) = (0, 0.6, 0, 0)
        _GoalFlash ("Goal flash (A, B)", Vector) = (0, 0, 0, 0)
        _EnvChannel ("Environment Channel", Float) = 3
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
                float4 _Size;
                float4 _Base;
                float4 _LineA;
                float4 _LineB;
                float4 _Center;
                float _HoleSpacing;
                float _Air;
                float4 _Puck;
                float4 _MalletA;
                float4 _MalletB;
                float4 _GoalFlash;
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
                o.uv = v.uv;
                return o;
            }

            float Band(float d, float w, float aa) { return 1.0 - smoothstep(w, w + aa, abs(d)); }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float edge = ViR_ApplyDissolve(i.positionWS, _EnvChannel);

                float2 p = float2(i.uv.x - 0.5, 0.5 - i.uv.y) * _Size.xy; // table metres: x across, y along (A at -y)
                float aa = max(fwidth(p.x), 1e-4) * 1.5;
                float hy = _Size.y * 0.5;

                float3 n = normalize(i.normalWS);
                float3 v = normalize(GetCameraPositionWS() - i.positionWS);
                float fresnel = pow(1.0 - saturate(dot(n, v)), 4.0);
                float3 col = _Base.rgb * (0.85 + 0.3 * fresnel);

                // Air holes: small dark pits with a faint rim, pulsing slightly when the blower is on.
                float2 cell = frac(p / _HoleSpacing) - 0.5;
                float hole = 1.0 - smoothstep(0.08, 0.08 + aa / _HoleSpacing, length(cell));
                float ring = Band(length(cell) - 0.12, 0.02, aa / _HoleSpacing);
                col = lerp(col, col * 0.25, hole);
                col += _Center.rgb * ring * 0.05 * (0.6 + 0.4 * _Air);

                // Markings
                float centreLine = Band(p.y, 0.004, aa);
                float faceoff = Band(length(p) - 0.12, 0.003, aa);
                float creaseA = Band(length(p - float2(0, -hy)) - 0.17, 0.003, aa) * step(p.y, -hy + 0.17);
                float creaseB = Band(length(p - float2(0, hy)) - 0.17, 0.003, aa) * step(hy - 0.17, p.y);
                float sideTint = smoothstep(-0.05, 0.05, p.y); // 0 on A's half, 1 on B's
                float3 halfCol = lerp(_LineA.rgb, _LineB.rgb, sideTint);
                col += _Center.rgb * (centreLine + faceoff);
                col += _LineA.rgb * creaseA + _LineB.rgb * creaseB;
                // Faint half tint so each player's side is obvious
                col += halfCol * 0.025;

                // Light pooled under the puck and mallets
                float dp = length(p - _Puck.xy);
                col += float3(1.0, 0.95, 0.7) * _Puck.z * exp(-dp * dp / 0.004) * (0.35 + 0.25 * saturate(_Puck.w / 6.0));
                float da = length(p - _MalletA.xy);
                float db = length(p - _MalletB.xy);
                col += _LineA.rgb * exp(-da * da / 0.006) * 0.25;
                col += _LineB.rgb * exp(-db * db / 0.006) * 0.25;

                // Goal flash: the conceding half lights up
                col += _LineA.rgb * _GoalFlash.x * (1.0 - sideTint) * 0.35;
                col += _LineB.rgb * _GoalFlash.y * sideTint * 0.35;

                col += edge * _EdgeColor.rgb;
                return half4(col, 1);
            }
            ENDHLSL
        }
    }
}
