Shader "LittleStorm/URP_StylizedOcclusionCutout"
{
    Properties
    {
        [MainTexture] _BaseMap("Base Map", 2D) = "white" {}
        [MainColor] _BaseColor("Base Color", Color) = (1, 1, 1, 1)
        _Smoothness("Smoothness", Range(0, 1)) = 0.15
        _Metallic("Metallic", Range(0, 1)) = 0.0
        _OcclusionFade("Occlusion Fade", Range(0, 1)) = 0.0
        _CutoutRadius("Cutout Radius", Float) = 1.20
        _CutoutFeather("Cutout Feather", Float) = 1.80
        _MinAlpha("Min Alpha", Range(0.05, 0.85)) = 0.48
        _EdgeRimTint("Edge Rim Tint", Color) = (0.92, 0.96, 1.0, 1.0)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent"
        }

        // Pass 1: Depth Prepass — writes frontmost silhouette depth only so internal tree leaves
        // or building interiors never bleed through each other (zero Z-sorting artifacts!).
        Pass
        {
            Name "OcclusionDepthPrepass"
            Tags { "LightMode" = "SRPDefaultUnlit" }

            Cull Back
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
            };

            Varyings DepthVert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                return OUT;
            }

            half4 DepthFrag(Varyings IN) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }

        // Pass 2: Silky smooth alpha-blended ForwardLit pass with subtle radial translucency
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Cull Back
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _SHADOWS_SOFT
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            float4 _OcclusionPlayerPos;
            float4 _OcclusionCamPos;

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half _Smoothness;
                half _Metallic;
                half _OcclusionFade;
                float _CutoutRadius;
                float _CutoutFeather;
                half _MinAlpha;
                half4 _EdgeRimTint;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                half4  color      : COLOR;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float3 positionWS  : TEXCOORD1;
                float3 normalWS    : TEXCOORD2;
                half4  color       : TEXCOORD3;
                float  fogFactor   : TEXCOORD4;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS);

                OUT.positionHCS = posInputs.positionCS;
                OUT.positionWS  = posInputs.positionWS;
                OUT.normalWS    = NormalizeNormalPerVertex(normInputs.normalWS);
                OUT.uv          = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.color       = IN.color;
                OUT.fogFactor   = ComputeFogFactor(posInputs.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half outAlpha = 1.0h;
                half subtleRim = 0.0h;

                if (_OcclusionFade > 0.002h)
                {
                    float3 camPos    = _OcclusionCamPos.xyz;
                    float3 playerPos = _OcclusionPlayerPos.xyz;
                    float3 camToPlayer = playerPos - camPos;
                    float distToPlayer = max(0.001, length(camToPlayer));
                    float3 rayDir = camToPlayer / distToPlayer;

                    float3 camToFrag = IN.positionWS - camPos;
                    float projT = dot(camToFrag, rayDir);

                    // Strictly fade ONLY geometry standing in front of the player (closer to the camera)
                    float frontFactor = smoothstep(distToPlayer - 0.15, distToPlayer - 0.85, projT);

                    float3 closestOnRay = camPos + rayDir * clamp(projT, 0.0, distToPlayer);
                    float perpDist = length(IN.positionWS - closestOnRay);

                    // Gentle translucency right over the player while keeping the tree/structure clearly recognizable
                    float radialMask = 1.0 - smoothstep(_CutoutRadius, _CutoutRadius + _CutoutFeather, perpDist);
                    float fadeAmount = _OcclusionFade * frontFactor * lerp(0.24, 1.0, radialMask);

                    outAlpha = lerp(1.0h, _MinAlpha, (half)fadeAmount);

                    // Whisper-subtle natural Fresnel edge so the faded silhouette still feels solid & refined
                    float3 viewDir = normalize(camPos - IN.positionWS);
                    float fresnel = pow(1.0 - saturate(dot(normalize(IN.normalWS), viewDir)), 3.0);
                    subtleRim = (half)(fadeAmount * fresnel * 0.14);
                }

                half4 texCol = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv);
                half3 vCol = (IN.color.r + IN.color.g + IN.color.b) > 0.001h ? IN.color.rgb : half3(1.0h, 1.0h, 1.0h);
                half3 albedo = texCol.rgb * _BaseColor.rgb * vCol;

                float3 normalWS = normalize(IN.normalWS);
                float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                Light mainLight = GetMainLight(shadowCoord);

                float NdotL = saturate(dot(normalWS, mainLight.direction));
                float atten = mainLight.distanceAttenuation * mainLight.shadowAttenuation;

                half3 diffuse = albedo * mainLight.color * (NdotL * atten);
                half3 ambient = albedo * SampleSH(normalWS);

                float3 viewDirWS = normalize(GetWorldSpaceViewDir(IN.positionWS));
                float3 halfVec = normalize(mainLight.direction + viewDirWS);
                float NdotH = saturate(dot(normalWS, halfVec));
                float specPower = exp2(10.0 * _Smoothness + 1.0);
                half3 spec = mainLight.color * (pow(NdotH, specPower) * _Smoothness * 0.25 * atten);

                half3 finalRGB = diffuse + ambient + spec + _EdgeRimTint.rgb * subtleRim;
                finalRGB = MixFog(finalRGB, IN.fogFactor);
                return half4(finalRGB, outAlpha);
            }
            ENDHLSL
        }

        // Pass 3: Keep ground shadows completely intact while object is translucent
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            Varyings ShadowPassVertex(Attributes IN)
            {
                Varyings OUT;
                float3 posWS = TransformObjectToWorld(IN.positionOS.xyz);
                float3 normWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.positionCS = TransformWorldToHClip(ApplyShadowBias(posWS, normWS, _LightDirection));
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
