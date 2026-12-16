Shader "LittleStorm/URP_AutumnMapleLeaf"
{
    Properties
    {
        _CrimsonLeaf("Deep Crimson Maple", Color) = (0.76, 0.14, 0.08, 1.0)
        _OrangeLeaf("Burnt Orange Maple", Color) = (0.96, 0.42, 0.08, 1.0)
        _GoldenLeaf("Sunlit Golden Amber", Color) = (1.00, 0.78, 0.18, 1.0)
        _WindSpeed("Wind Speed", Float) = 1.5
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
            Name "AutumnMapleForward"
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
                half4 _CrimsonLeaf;
                half4 _OrangeLeaf;
                half4 _GoldenLeaf;
                float _WindSpeed;
                float _WindAmp;
                half  _Cutoff;
                half  _OcclusionFade;
            CBUFFER_END

            // Crisp 5-lobed pointed Autumn Maple leaf silhouette in local UV
            float MapleLeafMask(float2 uv, float2 center, float radius, float rot)
            {
                float2 p = uv - center;
                float s = sin(rot);
                float c = cos(rot);
                p = float2(p.x * c - p.y * s, p.x * s + p.y * c);
                float r = length(p);
                float ang = atan2(p.y, p.x);
                // 5 sharp maple lobes + gentle serrated edge
                float lobe = 0.60 + 0.32 * abs(cos(ang * 2.5)) + 0.08 * cos(ang * 10.0);
                return 1.0 - smoothstep(radius * lobe * 0.78, radius * lobe, r);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);

                float3 posWS = TransformObjectToWorld(IN.positionOS.xyz);
                float phase = posWS.x * 0.85 + posWS.z * 0.75 + _Time.y * _WindSpeed;
                posWS.x += sin(phase) * _WindAmp;
                posWS.y += cos(phase * 1.4 + posWS.y) * (_WindAmp * 0.35);
                posWS.z += cos(phase * 1.2 + posWS.x) * (_WindAmp * 0.65);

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
                m = max(m, MapleLeafMask(uv, float2(0.50, 0.50), 0.30, 0.3));
                m = max(m, MapleLeafMask(uv, float2(0.28, 0.56), 0.24, 1.2));
                m = max(m, MapleLeafMask(uv, float2(0.72, 0.52), 0.24, 2.3));
                m = max(m, MapleLeafMask(uv, float2(0.40, 0.28), 0.22, 0.8));
                m = max(m, MapleLeafMask(uv, float2(0.64, 0.30), 0.22, 1.9));
                m = max(m, MapleLeafMask(uv, float2(0.46, 0.74), 0.22, 2.7));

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
                float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                float3 V = SafeNormalize(GetWorldSpaceViewDir(IN.positionWS));

                half wrapNdotL = saturate((half)(dot(N, mainLight.direction) * 0.5 + 0.5));
                half upGrad = saturate((half)(N.y * 0.5 + 0.55));
                half atten = lerp(0.55h, 1.0h, mainLight.shadowAttenuation);

                // Smooth organic autumn color blend across the tree (crimson shadow -> burnt orange -> sunlit gold!)
                float colorWave = 0.5 + 0.5 * sin(IN.positionWS.x * 0.55 + IN.positionWS.z * 0.45 + IN.positionWS.y * 0.70);
                half3 albedo = lerp(_CrimsonLeaf.rgb, _OrangeLeaf.rgb, saturate((half)(colorWave * 0.75 + wrapNdotL * 0.45)));
                albedo = lerp(albedo, _GoldenLeaf.rgb, saturate(upGrad * wrapNdotL * 0.82h * (half)(0.55 + colorWave * 0.45)));

                // Warm sunlit autumn translucency glow
                half backLit = pow(saturate(dot(V, -mainLight.direction)), 2.6h) * 0.30h;
                half3 lit = (mainLight.color * (0.62h + 0.42h * wrapNdotL) * atten) + SampleSH(N) * 0.46h + mainLight.color * backLit;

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
            half4 ShadowFrag(Varyings IN) : SV_Target
            {
                float d = length(IN.uv - 0.5);
                clip((1.0 - smoothstep(0.28, 0.46, d)) - _Cutoff);
                return 0;
            }
            ENDHLSL
        }
    }
    FallBack "Universal Render Pipeline/Lit"
}
