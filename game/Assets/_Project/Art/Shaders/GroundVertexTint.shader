Shader "LittleStorm/URP_GroundVertexTint"
{
    Properties
    {
        [MainTexture] _BaseMap("Base Map", 2D) = "white" {}
        [MainColor] _BaseColor("Base Color", Color) = (1,1,1,1)
        [Normal] _BumpMap("Normal Map", 2D) = "bump" {}
        _BumpScale("Normal Strength", Range(0.0, 2.0)) = 0.85
        _Smoothness("Smoothness", Range(0.0, 1.0)) = 0.22
        _AmbientBoost("Ambient Boost", Range(0.5, 1.5)) = 1.05
        _MicroDetailStrength("Micro Detail Strength", Range(0.0, 0.35)) = 0.14
        _MicroNormalStrength("Micro Normal Strength", Range(0.0, 1.0)) = 0.32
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
                half4  color      : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS  : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float3 normalWS    : TEXCOORD1;
                float3 positionWS  : TEXCOORD2;
                half4  color       : COLOR;
                float  fogFactor   : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap);
            SAMPLER(sampler_BumpMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BumpMap_ST;
                half4  _BaseColor;
                half   _BumpScale;
                half   _Smoothness;
                half   _AmbientBoost;
                half   _MicroDetailStrength;
                half   _MicroNormalStrength;
            CBUFFER_END

            // Resolution-independent smooth quintic value noise (zero pixelation at any zoom!)
            float GroundHash21(float2 p)
            {
                p = frac(p * float2(127.1, 311.7));
                p += dot(p, p + 34.53);
                return frac(p.x * p.y);
            }

            float GroundNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
                float a = GroundHash21(i);
                float b = GroundHash21(i + float2(1.0, 0.0));
                float c = GroundHash21(i + float2(0.0, 1.0));
                float d = GroundHash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            float GroundFbm(float2 p)
            {
                float v = 0.0;
                v += 0.55 * GroundNoise(p);
                v += 0.30 * GroundNoise(p * 2.13 + float2(17.3, 9.1));
                v += 0.15 * GroundNoise(p * 4.41 + float2(5.7, 23.4));
                return v;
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
                OUT.normalWS   = NormalizeNormalPerVertex(normInputs.normalWS);
                OUT.uv         = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.color      = IN.color;
                OUT.fogFactor  = ComputeFogFactor(posInputs.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);

                // World-space continuous UVs eliminate seam stretching and low-res texel blockiness
                float2 worldUv = IN.positionWS.xz * 0.16 * _BaseMap_ST.xy + _BaseMap_ST.zw;
                half4 texCol = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, worldUv);

                // Clean, subtle macro tonal depth + infinite-resolution micro-detail (no weird color shifts!)
                float macroVar = GroundNoise(IN.positionWS.xz * 0.09 + float2(3.1, 7.4));
                float2 microPos = IN.positionWS.xz * 1.95;
                float microCenter = GroundFbm(microPos);
                float microDx = GroundFbm(microPos + float2(0.08, 0.0)) - microCenter;
                float microDz = GroundFbm(microPos + float2(0.0, 0.08)) - microCenter;

                half microShade = 1.0h + (half)((microCenter - 0.5) * _MicroDetailStrength * 1.35 + (macroVar - 0.5) * 0.07);
                half3 albedo = saturate(texCol.rgb * _BaseColor.rgb * IN.color.rgb * microShade);

                // Automatic rocky cliff strata shading on steep parcel sides (zero stretched ground UVs!)
                float3 baseNormal = normalize(IN.normalWS);
                half slopeMask = 1.0h - smoothstep(0.55h, 0.84h, (half)baseNormal.y);
                if (slopeMask > 0.01h)
                {
                    float cliffStrata = GroundFbm(float2(IN.positionWS.x + IN.positionWS.z, IN.positionWS.y * 2.6) * 0.50);
                    half3 cliffCol = albedo * lerp(half3(0.60h, 0.58h, 0.58h), half3(0.84h, 0.82h, 0.80h), (half)cliffStrata);
                    albedo = lerp(albedo, cliffCol, slopeMask * 0.78h);
                }

                // Unpack tangent-space normal from _BumpMap and apply in world XZ plane + procedural micro-normal
                half4 bumpSample = SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, worldUv);
                float3 mapNormal = UnpackNormalRGB(bumpSample, _BumpScale);

                // Blend texture normal + infinite-res procedural micro-normal smoothly on top of mesh normal
                float3 tangentWS = normalize(cross(float3(0.0, 0.0, 1.0), baseNormal) + float3(0.0001, 0.0, 0.0));
                if (abs(baseNormal.y) > 0.5)
                    tangentWS = normalize(cross(baseNormal, float3(0.0, 0.0, 1.0)));
                float3 bitangentWS = normalize(cross(baseNormal, tangentWS));

                float3 perturbedNormal = normalize(
                    baseNormal * mapNormal.z
                    + tangentWS * (mapNormal.x - microDx * _MicroNormalStrength * 2.6)
                    + bitangentWS * (mapNormal.y - microDz * _MicroNormalStrength * 2.6));

                float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                float3 viewDirWS = SafeNormalize(GetWorldSpaceViewDir(IN.positionWS));

                half rawNdotL = dot(perturbedNormal, mainLight.direction);
                half shadowAtten = mainLight.shadowAttenuation * mainLight.distanceAttenuation;

                // Clean, faithful stylized lighting (preserves exact biome ground colors without blue/orange distortion)
                half litFactor = smoothstep(-0.10h, 0.65h, rawNdotL) * shadowAtten;
                half3 ambientCol = SampleSH(perturbedNormal) * _AmbientBoost;
                half3 direct = mainLight.color * litFactor;

                float3 halfVec = SafeNormalize(mainLight.direction + viewDirWS);
                half specPower = lerp(16.0h, 54.0h, _Smoothness);
                half spec = pow(saturate(dot(perturbedNormal, halfVec)), specPower) * _Smoothness * 0.26h * shadowAtten;
                half3 specular = mainLight.color * spec;

                // Support biome lamps & point/spot lights (Forward & Forward+) so they illuminate the parcels!
                #ifdef _ADDITIONAL_LIGHTS
                InputData inputData = (InputData)0;
                inputData.positionWS = IN.positionWS;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);
                uint pixelLightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(pixelLightCount)
                    Light addLight = GetAdditionalLight(lightIndex, IN.positionWS);
                    half addNdotL = saturate(dot(perturbedNormal, addLight.direction));
                    half addAtten = addLight.distanceAttenuation * addLight.shadowAttenuation;
                    direct += addLight.color * (addNdotL * 0.85h + 0.15h) * addAtten;
                LIGHT_LOOP_END
                #endif

                half3 color = albedo * (direct + ambientCol) + specular;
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

            half4 ShadowPassFragment(Varyings IN) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }
    }
    FallBack "Universal Render Pipeline/Lit"
}
