Shader "LittleStorm/URP_AmethystCrystal"
{
    Properties
    {
        _DeepColor("Deep Amethyst Core", Color) = (0.34, 0.08, 0.66, 1.0)
        _BrightColor("Luminous Violet Face", Color) = (0.76, 0.34, 1.00, 1.0)
        _RimGlowColor("Crystal Rim HDR", Color) = (1.65, 0.88, 2.40, 1.0)
        _GlowPulse("Pulse Strength", Range(0.0, 1.0)) = 0.25
        _Smoothness("Crystal Gloss", Range(0.2, 1.0)) = 0.92
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Geometry"
        }

        Pass
        {
            Name "AmethystCrystalForward"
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
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float  fogFactor  : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _DeepColor;
                half4 _BrightColor;
                half4 _RimGlowColor;
                half  _GlowPulse;
                half  _Smoothness;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS);
                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS   = NormalizeNormalPerVertex(normInputs.normalWS);
                OUT.fogFactor  = ComputeFogFactor(posInputs.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);

                float3 wp = IN.positionWS;
                float3 N = normalize(IN.normalWS);
                float3 V = SafeNormalize(GetWorldSpaceViewDir(wp));
                float4 shadowCoord = TransformWorldToShadowCoord(wp);
                Light mainLight = GetMainLight(shadowCoord);

                half ndotl = saturate(dot(N, mainLight.direction));
                half upGrad = saturate((half)(N.y * 0.5 + 0.5));
                half fresnel = pow(1.0h - saturate(dot(N, V)), 2.4h);
                half pulse = 1.0h + _GlowPulse * (half)sin(_Time.y * 2.4 + wp.x * 0.9 + wp.z * 0.7);

                // Internal faceted crystal color gradient (deep royal amethyst -> luminous violet -> glowing rim)
                half3 crystalBody = lerp(_DeepColor.rgb, _BrightColor.rgb, saturate(ndotl * 0.65h + upGrad * 0.45h));

                // Razor-sharp crystalline specular glint
                float3 H = SafeNormalize(mainLight.direction + V);
                half spec = pow(saturate(dot(N, H)), lerp(24.0h, 110.0h, _Smoothness)) * 1.15h;

                half3 emission = _RimGlowColor.rgb * (fresnel * 0.52h + 0.14h) * pulse;
                half3 lit = mainLight.color * (0.45h + 0.65h * ndotl) + SampleSH(N) * 0.55h;

                half3 color = crystalBody * lit + mainLight.color * spec + emission;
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
            HLSLPROGRAM
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            float3 _LightDirection;
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            Varyings ShadowPassVertex(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                float3 posWS = TransformObjectToWorld(IN.positionOS.xyz);
                float3 normWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.positionCS = TransformWorldToHClip(ApplyShadowBias(posWS, normWS, _LightDirection));
                return OUT;
            }
            half4 ShadowPassFragment(Varyings IN) : SV_Target { return 0; }
            ENDHLSL
        }
    }
    FallBack "Universal Render Pipeline/Lit"
}
