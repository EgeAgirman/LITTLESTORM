Shader "LittleStorm/URP_CrystalFoliageLeaf"
{
    Properties
    {
        _ShadowViolet("Deep Violet Leaf", Color) = (0.46, 0.16, 0.78, 1.0)
        _MainPurple("Crystal Purple Leaf", Color) = (0.76, 0.36, 0.98, 1.0)
        _GlowLavender("Luminous Lavender Tip", Color) = (1.15, 0.80, 1.45, 1.0)
        _WindSpeed("Shimmer Speed", Float) = 1.6
        _WindAmp("Wind Flutter", Float) = 0.055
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
            Name "CrystalLeafForward"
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
                half4 _ShadowViolet;
                half4 _MainPurple;
                half4 _GlowLavender;
                float _WindSpeed;
                float _WindAmp;
                half  _Cutoff;
                half  _OcclusionFade;
            CBUFFER_END

            // Sharp faceted diamond-crystal leaf silhouette
            float CrystalPetalMask(float2 uv, float2 center, float radius, float rot)
            {
                float2 p = uv - center;
                float s = sin(rot);
                float c = cos(rot);
                p = float2(p.x * c - p.y * s, p.x * s + p.y * c);
                // Diamond / 4-pointed crystal leaf distance (L1-weighted)
                float d = abs(p.x) * 1.15 + abs(p.y) * 0.85;
                return 1.0 - smoothstep(radius * 0.72, radius, d);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);

                float3 posWS = TransformObjectToWorld(IN.positionOS.xyz);
                float phase = posWS.x * 0.9 + posWS.z * 0.7 + _Time.y * _WindSpeed;
                posWS.x += sin(phase) * _WindAmp;
                posWS.z += cos(phase * 1.3 + posWS.y) * (_WindAmp * 0.65);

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
                float m = 0.0;
                m = max(m, CrystalPetalMask(uv, float2(0.50, 0.50), 0.30, 0.2));
                m = max(m, CrystalPetalMask(uv, float2(0.28, 0.55), 0.24, 0.9));
                m = max(m, CrystalPetalMask(uv, float2(0.72, 0.52), 0.24, -0.8));
                m = max(m, CrystalPetalMask(uv, float2(0.42, 0.28), 0.22, 0.5));
                m = max(m, CrystalPetalMask(uv, float2(0.60, 0.74), 0.22, -0.4));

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

                float3 N = normalize(IN.normalWS);
                Light mainLight = GetMainLight(TransformWorldToShadowCoord(IN.positionWS));
                half wrapNdotL = saturate((half)(dot(N, mainLight.direction) * 0.5 + 0.5));
                half upGrad = saturate((half)(N.y * 0.5 + 0.55));
                half shimmer = 0.86h + 0.14h * (half)sin(_Time.y * 3.0 + IN.positionWS.x * 2.1 + IN.positionWS.z * 1.7);

                half3 albedo = lerp(_ShadowViolet.rgb, _MainPurple.rgb, saturate(wrapNdotL * 0.75h + upGrad * 0.35h));
                albedo = lerp(albedo, _GlowLavender.rgb, saturate(upGrad * wrapNdotL * 0.75h));

                half3 lit = (mainLight.color * (0.55h + 0.50h * wrapNdotL)) + SampleSH(N) * 0.45h;
                half3 color = albedo * lit * shimmer;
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
            half4 ShadowFrag(Varyings IN) : SV_Target
            {
                float d = length(IN.uv - 0.5);
                clip((1.0 - smoothstep(0.26, 0.45, d)) - _Cutoff);
                return 0;
            }
            ENDHLSL
        }
    }
    FallBack "Universal Render Pipeline/Lit"
}
