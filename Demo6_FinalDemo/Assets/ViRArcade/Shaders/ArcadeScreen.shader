// Procedural "attract mode" arcade screen. No textures.
// Style 0 = Dance (four lanes of scrolling arrows), Style 1 = Claw (bouncing prizes + sweeping claw).
Shader "ViR/ArcadeScreen"
{
    Properties
    {
        [Enum(Dance,0,Claw,1)] _Style ("Style", Float) = 0
        [HDR] _ColorA ("Color A", Color) = (1, 0.2, 0.8, 1)
        [HDR] _ColorB ("Color B", Color) = (0.2, 0.9, 1, 1)
        _Background ("Background", Color) = (0.04, 0.01, 0.1, 1)
        _Brightness ("Brightness", Range(0, 4)) = 1
        _Speed ("Speed", Float) = 1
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

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "ViRCommon.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Style;
                float4 _ColorA;
                float4 _ColorB;
                float4 _Background;
                float _Brightness;
                float _Speed;
                float _EnvChannel;
                float4 _EdgeColor;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.uv = v.uv;
                return o;
            }

            // Signed distance to an upward chevron arrow centred at 0, size ~0.5
            float ArrowSDF(float2 p)
            {
                p.x = abs(p.x);
                float2 a = float2(0.0, 0.35);
                float2 b = float2(0.35, 0.0);
                float2 pa = p - a, ba = b - a;
                float h = saturate(dot(pa, ba) / dot(ba, ba));
                float head = length(pa - ba * h) - 0.09;
                float shaft = max(abs(p.x) - 0.09, abs(p.y + 0.12) - 0.3);
                return min(head, shaft);
            }

            float3 DanceScreen(float2 uv, float t)
            {
                float3 col = _Background.rgb;
                float lanes = 4.0;
                float lane = floor(uv.x * lanes);
                float2 cell = float2(frac(uv.x * lanes) - 0.5, uv.y);
                // Arrow rotation per lane: left, down, up, right
                float ang = lane < 0.5 ? 1.5708 : (lane < 1.5 ? 3.1416 : (lane < 2.5 ? 0.0 : -1.5708));
                float s = sin(ang), c = cos(ang);

                // Target row at the top
                float2 tp = float2(cell.x, (uv.y - 0.85) * 4.0 / 1.0);
                float2 trot = float2(c * tp.x - s * tp.y, s * tp.x + c * tp.y);
                float target = abs(ArrowSDF(trot * 1.4)) - 0.02;
                col += _ColorB.rgb * 0.6 * (1.0 - smoothstep(0.0, 0.03, target));

                // Scrolling arrows: each lane gets its own offset
                float speed = 0.35 * _Speed;
                float y = frac(uv.y * 2.0 - t * speed + lane * 0.37);
                float2 ap = float2(cell.x, (y - 0.5) * 2.0);
                float2 arot = float2(c * ap.x - s * ap.y, s * ap.x + c * ap.y);
                float arrow = ArrowSDF(arot * 1.4);
                float3 laneCol = lerp(_ColorA.rgb, _ColorB.rgb, lane / 3.0);
                col += laneCol * (1.0 - smoothstep(0.0, 0.025, arrow));
                col += laneCol * 0.35 * exp(-max(arrow, 0.0) * 18.0);

                // Beat flash
                float beat = pow(frac(t * 2.0), 6.0);
                col += _ColorA.rgb * 0.08 * (1.0 - beat);
                return col;
            }

            float3 ClawScreen(float2 uv, float t)
            {
                float3 col = _Background.rgb + float3(0.05, 0.02, 0.06) * uv.y;
                // Prize balls bouncing in the bottom half
                [unroll] for (int k = 0; k < 7; k++)
                {
                    float fk = k;
                    float x = 0.1 + fk * 0.13;
                    float bounce = abs(sin(t * (1.5 + fk * 0.21) + fk));
                    float y = 0.12 + bounce * 0.12;
                    float r = 0.055 + 0.015 * frac(fk * 0.618);
                    float d = length((uv - float2(x, y)) * float2(1.0, 1.3)) - r;
                    float3 pc = lerp(_ColorA.rgb, _ColorB.rgb, frac(fk * 0.37));
                    col = lerp(col, pc, 1.0 - smoothstep(0.0, 0.01, d));
                    col += pc * 0.15 * exp(-max(d, 0.0) * 25.0);
                }
                // Sweeping claw: a vertical cable and a two-prong hook
                float cx = 0.5 + 0.35 * sin(t * 0.8);
                float cableLen = 0.55 + 0.12 * sin(t * 1.6);
                float cable = abs(uv.x - cx) - 0.006;
                cable = max(cable, -(uv.y - cableLen));
                float2 hp = uv - float2(cx, cableLen);
                float hook = abs(length(hp * float2(1.0, 1.4)) - 0.05) - 0.01;
                hook = max(hook, hp.y);
                float claw = min(cable, hook);
                col += float3(1, 1, 1) * 0.9 * (1.0 - smoothstep(0.0, 0.008, claw));
                // Top rail
                col += _ColorB.rgb * 0.8 * (1.0 - smoothstep(0.0, 0.01, abs(uv.y - 0.92) - 0.01));
                return col;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float edge = ViR_ApplyDissolve(i.positionWS, _EnvChannel);
                float t = _Time.y;
                float3 col = _Style < 0.5 ? DanceScreen(i.uv, t) : ClawScreen(i.uv, t);

                // CRT feel: scanlines + vignette
                col *= 0.88 + 0.12 * sin(i.uv.y * 360.0);
                float2 vq = i.uv - 0.5;
                col *= 1.0 - dot(vq, vq) * 1.2;
                col *= _Brightness;
                col += edge * _EdgeColor.rgb;
                return half4(col, 1);
            }
            ENDHLSL
        }
    }
}
