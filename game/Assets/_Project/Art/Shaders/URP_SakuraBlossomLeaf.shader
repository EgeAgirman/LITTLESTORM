Shader "LittleStorm/URP_SakuraBlossomLeaf"
{
    Properties
    {
        _ShadowPink("Petal Shadow Pink", Color) = (0.88, 0.48, 0.68, 1.0)
        _MainPink("Sakura Main Pink", Color) = (1.00, 0.72, 0.85, 1.0)
        _HighlightPink("Sunlit Blossom Tip", Color) = (1.00, 0.91, 0.96, 1.0)
        _WindSpeed("Wind Speed", Float) = 1.6
        _WindAmp("Wind Flutter", Float) = 0.065
        _Cutoff("Alpha Cutoff", Range(0.1, 0.9)) = 0.42
        _OcclusionFade("Occlusion Fade", Range(0, 1)) = 0.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "TransparentCutout"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "AlphaTest"
        }

        Cull Off

        Pass
        {
            Name "SakuraBlossomForward"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS   : TEXCOORD2;
                float  fogFactor  : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _ShadowPink;
                half4 _MainPink;
                half4 _HighlightPink;
                float _WindSpeed;
                float _WindAmp;
                half  _Cutoff;
                half  _OcclusionFade;
            CBUFFER_END

            // Draws a crisp 5-petal Sakura cherry blossom silhouette in local UV
            float SakuraFlowerMask(float2 uv, float2 center, float radius, float rot)
            {
                float2 p = uv - center;
                float s = sin(rot);
                float c = cos(rot);
                p = float2(p.x * c - p.y * s, p.x * s + p.y * c);
                float r = length(p);
                float ang = atan2(p.y, p.x);
                // 5 scalloped sakura petals
                float petalWave = 0.72 + 0.28 * cos(ang * 5.0);
                return 1.0 - smoothstep(radius * petalWave * 0.78, radius * petalWave, r);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);

                float3 posWS = TransformObjectToWorld(IN.positionOS.xyz);
                // Gentle natural breeze flutter on outer sakura blossom leaves
                float phase = posWS.x * 0.9 + posWS.z * 0.7 + _Time.y * _WindSpeed;
                float flutter = sin(phase) * _WindAmp;
                float flutter2 = cos(phase * 1.45 + posWS.y) * (_WindAmp * 0.55);
                posWS.x += flutter;
                posWS.y += flutter2 * 0.5;
                posWS.z += flutter2;

                OUT.positionWS = posWS;
                OUT.positionCS = TransformWorldToHClip(posWS);
                OUT.normalWS   = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uv         = IN.uv;
                OUT.fogFactor  = ComputeFogFactor(OUT.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);

                float2 uv = IN.uv;
                // Cluster of 7 overlapping 5-petal sakura cherry blossoms per leaf card (lush, airy, realistic!)
                float m = 0.0;
                m = max(m, SakuraFlowerMask(uv, float2(0.50, 0.52), 0.27, 0.2));
                m = max(m, SakuraFlowerMask(uv, float2(0.28, 0.56), 0.22, 1.1));
                m = max(m, SakuraFlowerMask(uv, float2(0.72, 0.54), 0.22, 2.4));
                m = max(m, SakuraFlowerMask(uv, float2(0.38, 0.30), 0.21, 0.7));
                m = max(m, SakuraFlowerMask(uv, float2(0.64, 0.31), 0.20, 1.9));
                m = max(m, SakuraFlowerMask(uv, float2(0.42, 0.74), 0.21, 2.8));
                m = max(m, SakuraFlowerMask(uv, float2(0.62, 0.73), 0.19, 0.4));

                clip(m - _Cutoff);

                if (_OcclusionFade > 0.002h)
                {
                    static const float bayer4x4[16] = {
                         0.0/16.0,  8.0/16.0,  2.0/16.0, 10.0/16.0,
                        12.0/16.0,  4.0/16.0, 14.0/16.0,  6.0/16.0,
                         3.0/16.0, 11.0/16.0,  1.0/16.0,  9.0/16.0,
                        15.0/16.0,  7.0/16.0, 13.0/16.0,  5.0/16.0
                    };
                    int2 px = int2(IN.positionCS.xy) & 3;
                    float thresh = bayer4x4[px.y * 4 + px.x];
                    clip((1.0 - _OcclusionFade * 0.72) - thresh);
                }

                // Harmonious sakura pink shading: soft rose underside -> vibrant sakura pink -> sunlit cream-pink tips
                float3 N = normalize(IN.normalWS);
                float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                float3 V = SafeNormalize(GetWorldSpaceViewDir(IN.positionWS));

                // Spherical canopy normal blend so foliage reads as lush, soft, painterly blossom clouds
                half wrapNdotL = saturate((half)(dot(N, mainLight.direction) * 0.5 + 0.5));
                half upGrad = saturate((half)(N.y * 0.5 + 0.55));
                half atten = lerp(0.55h, 1.0h, mainLight.shadowAttenuation);

                // Cohesive 3-tone sakura pink gradient (all tones match seamlessly!)
                half petalCenter = saturate((half)((1.0 - length(uv - 0.5) * 1.45) * 0.5 + 0.5));
                half3 albedo = lerp(_ShadowPink.rgb, _MainPink.rgb, saturate(wrapNdotL * 0.75h + upGrad * 0.35h));
                albedo = lerp(albedo, _HighlightPink.rgb, saturate(upGrad * wrapNdotL * 0.75h + petalCenter * 0.22h));

                // Soft translucent sunlight glow through delicate cherry blossom petals
                half backLit = pow(saturate(dot(V, -mainLight.direction)), 2.5h) * 0.28h;
                half3 lit = (mainLight.color * (0.62h + 0.42h * wrapNdotL) * atten) + SampleSH(N) * 0.48h + mainLight.color * backLit;

                half3 color = saturate(albedo * lit);
                color = MixFog(color, IN.fogFactor);
                return half4(color, 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0
            Cull Off

            HLSLPROGRAM
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            float3 _LightDirection;
            half _Cutoff;
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            Varyings ShadowVert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                float3 posWS = TransformObjectToWorld(IN.positionOS.xyz);
                float3 normWS = TransformObjectToWorldNormal(IN.normalOS);
                float4 posCS = TransformWorldToHClip(ApplyShadowBias(posWS, normWS, _LightDirection));
                #if UNITY_REVERSED_Z
                    posCS.z = min(posCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    posCS.z = max(posCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                OUT.positionCS = posCS;
                OUT.uv = IN.uv;
                return OUT;
            }
            float SakuraFlowerMaskS(float2 uv, float2 center, float radius)
            {
                return 1.0 - smoothstep(radius * 0.72, radius, length(uv - center));
            }
            half4 ShadowFrag(Varyings IN) : SV_Target
            {
                float2 uv = IN.uv;
                float m = max(SakuraFlowerMaskS(uv, float2(0.50, 0.52), 0.30),
                          max(SakuraFlowerMaskS(uv, float2(0.30, 0.54), 0.24),
                              SakuraFlowerMaskS(uv, float2(0.70, 0.54), 0.24)));
                clip(m - _Cutoff);
                return 0;
            }
            ENDHLSL
        }
    }
    FallBack "Universal Render Pipeline/Lit"
}
