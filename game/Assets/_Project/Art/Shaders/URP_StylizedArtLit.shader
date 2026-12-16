Shader "LittleStorm/URP_StylizedArtLit"
{
    Properties
    {
        [MainTexture] _BaseMap("Base Map", 2D) = "white" {}
        [MainColor] _BaseColor("Base Color", Color) = (1,1,1,1)
        _Smoothness("Smoothness", Range(0.0, 1.0)) = 0.25
        _Metallic("Metallic", Range(0.0, 1.0)) = 0.0
        [HDR] _EmissionColor("Emission Color", Color) = (0,0,0,0)
        _RimColor("Rim Color", Color) = (1.0, 0.96, 0.86, 1.0)
        _RimStrength("Rim Strength", Range(0.0, 1.0)) = 0.34
        _RimPower("Rim Power", Range(1.0, 6.0)) = 3.2
        _ShadowTint("Shadow Bounce Tint", Color) = (0.38, 0.48, 0.72, 1.0)
        _GrainStrength("Painterly Grain Strength", Range(0.0, 0.25)) = 0.08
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
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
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
                float4 positionCS  : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float3 normalWS    : TEXCOORD1;
                float3 positionWS  : TEXCOORD2;
                float3 positionOS  : TEXCOORD3;
                float  fogFactor   : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4  _BaseColor;
                half   _Smoothness;
                half   _Metallic;
                half4  _EmissionColor;
                half4  _RimColor;
                half   _RimStrength;
                half   _RimPower;
                half4  _ShadowTint;
                half   _GrainStrength;
            CBUFFER_END

            float ArtHash(float3 p)
            {
                p = frac(p * 0.3183099 + 0.1);
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }

            float ArtNoise3D(float3 x)
            {
                float3 i = floor(x);
                float3 f = frac(x);
                f = f * f * (3.0 - 2.0 * f);
                float n000 = ArtHash(i + float3(0,0,0));
                float n100 = ArtHash(i + float3(1,0,0));
                float n010 = ArtHash(i + float3(0,1,0));
                float n110 = ArtHash(i + float3(1,1,0));
                float n001 = ArtHash(i + float3(0,0,1));
                float n101 = ArtHash(i + float3(1,0,1));
                float n011 = ArtHash(i + float3(0,1,1));
                float n111 = ArtHash(i + float3(1,1,1));
                float nx00 = lerp(n000, n100, f.x);
                float nx10 = lerp(n010, n110, f.x);
                float nx01 = lerp(n001, n101, f.x);
                float nx11 = lerp(n011, n111, f.x);
                return lerp(lerp(nx00, nx10, f.y), lerp(nx01, nx11, f.y), f.z);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);

                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS);

                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.positionOS = IN.positionOS.xyz;
                OUT.normalWS   = NormalizeNormalPerVertex(normInputs.normalWS);
                OUT.uv         = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.fogFactor  = ComputeFogFactor(posInputs.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);

                half4 texCol = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv);
                half3 baseCol = texCol.rgb * _BaseColor.rgb;

                // Subtle 3D painterly brush/stone grain so surfaces never look like flat plastic
                float grain = ArtNoise3D(IN.positionWS * 3.4) * 0.65 + ArtNoise3D(IN.positionWS * 8.5) * 0.35;
                half grainMod = 1.0h + (half)((grain - 0.5) * _GrainStrength * 2.0);

                // Subtle soft top-down vertical AO gradient (richer depth on characters, trees, rocks)
                float3 normalWS = normalize(IN.normalWS);
                half hemiAo = lerp(0.84h, 1.08h, saturate((half)(normalWS.y * 0.5 + 0.5)));
                half3 albedo = saturate(baseCol * grainMod * hemiAo);

                float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                float3 viewDirWS = SafeNormalize(GetWorldSpaceViewDir(IN.positionWS));

                half rawNdotL = dot(normalWS, mainLight.direction);
                half shadowAtten = mainLight.shadowAttenuation * mainLight.distanceAttenuation;

                // Soft stylized half-Lambert diffuse with rich cool sky-bounce in shadowed faces
                half litFactor = smoothstep(-0.18h, 0.58h, rawNdotL) * shadowAtten;
                half3 shadowCol = lerp(SampleSH(normalWS), _ShadowTint.rgb * 0.68h, 0.38h);
                half3 sunCol = mainLight.color * lerp(0.88h, 1.12h, litFactor);
                half3 directDiffuse = lerp(shadowCol, sunCol + shadowCol * 0.32h, litFactor);

                // Crisp stylized Blinn-Phong specular highlight (metallic & glossy materials gleam cleanly)
                float3 halfVec = SafeNormalize(mainLight.direction + viewDirWS);
                half specPow = lerp(14.0h, 72.0h, _Smoothness);
                half specStrength = lerp(0.18h, 0.72h, max(_Smoothness, _Metallic));
                half spec = pow(saturate(dot(normalWS, halfVec)), specPow) * specStrength * shadowAtten;
                half3 specTint = lerp(mainLight.color, albedo * mainLight.color, _Metallic);

                // Sun-aligned Fresnel atmospheric rim light (makes characters, trees, rocks pop off the background!)
                half fresnel = pow(1.0h - saturate(dot(normalWS, viewDirWS)), _RimPower);
                half sunRimMask = saturate(rawNdotL * 0.5h + 0.65h) * saturate(normalWS.y * 0.5h + 0.65h);
                half3 rim = _RimColor.rgb * mainLight.color * (fresnel * _RimStrength * sunRimMask);

                // Additional point/spot lights (Forward & Forward+)
                half3 addLights = half3(0, 0, 0);
                #ifdef _ADDITIONAL_LIGHTS
                InputData inputData = (InputData)0;
                inputData.positionWS = IN.positionWS;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);
                uint pixelLightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(pixelLightCount)
                    Light al = GetAdditionalLight(lightIndex, IN.positionWS);
                    half aNdotL = saturate(dot(normalWS, al.direction)) * 0.85h + 0.15h;
                    addLights += al.color * aNdotL * (al.distanceAttenuation * al.shadowAttenuation);
                LIGHT_LOOP_END
                #endif

                half3 color = albedo * (directDiffuse + addLights) + specTint * spec + rim + _EmissionColor.rgb;
                color = MixFog(color, IN.fogFactor);
                return half4(color, 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings ShadowPassVertex(Attributes IN)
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
                return OUT;
            }

            half4 ShadowPassFragment(Varyings IN) : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings DepthOnlyVertex(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                return OUT;
            }

            half4 DepthOnlyFragment(Varyings IN) : SV_Target { return 0; }
            ENDHLSL
        }
    }
    FallBack "Universal Render Pipeline/Lit"
}
