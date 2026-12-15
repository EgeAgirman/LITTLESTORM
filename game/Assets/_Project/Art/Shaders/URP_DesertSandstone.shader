Shader "LittleStorm/URP_DesertSandstone"
{
    Properties
    {
        _SandRed("Terracotta Band", Color) = (0.72, 0.34, 0.16, 1.0)
        _SandOchre("Warm Ochre Band", Color) = (0.86, 0.56, 0.25, 1.0)
        _SandBeige("Sun-Bleached Sandstone", Color) = (0.94, 0.78, 0.48, 1.0)
        _SandDust("Windblown Top Sand", Color) = (0.96, 0.84, 0.56, 1.0)
        _StrataScale("Strata Frequency", Float) = 3.2
        _BumpStrength("Sandstone Grain Bump", Range(0.0, 2.0)) = 0.72
        _BlockGridStrength("Ancient Masonry Block Strength", Range(0.0, 1.0)) = 0.0
        _Smoothness("Smoothness", Range(0.0, 1.0)) = 0.16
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
                half4 _SandRed;
                half4 _SandOchre;
                half4 _SandBeige;
                half4 _SandDust;
                float _StrataScale;
                half  _BumpStrength;
                half  _BlockGridStrength;
                half  _Smoothness;
            CBUFFER_END

            float Hash31(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.yzx + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            float Noise3D(float3 x)
            {
                float3 i = floor(x);
                float3 f = frac(x);
                f = f * f * (3.0 - 2.0 * f);
                float n000 = Hash31(i + float3(0,0,0));
                float n100 = Hash31(i + float3(1,0,0));
                float n010 = Hash31(i + float3(0,1,0));
                float n110 = Hash31(i + float3(1,1,0));
                float n001 = Hash31(i + float3(0,0,1));
                float n101 = Hash31(i + float3(1,0,1));
                float n011 = Hash31(i + float3(0,1,1));
                float n111 = Hash31(i + float3(1,1,1));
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
                OUT.normalWS   = NormalizeNormalPerVertex(normInputs.normalWS);
                OUT.fogFactor  = ComputeFogFactor(posInputs.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);

                float3 wp = IN.positionWS;
                float3 baseN = normalize(IN.normalWS);

                // Warped horizontal sedimentary sandstone bands (Grand Canyon / Sahara layered rock!)
                float warp = Noise3D(wp * 0.95) * 0.65 + Noise3D(wp * 2.4) * 0.25;
                float bandCoord = wp.y * _StrataScale + warp * 1.45;
                float bandA = 0.5 + 0.5 * sin(bandCoord * 3.14159);
                float bandB = 0.5 + 0.5 * sin(bandCoord * 6.8 + 1.4);

                half3 rockCol = lerp(_SandRed.rgb, _SandOchre.rgb, (half)smoothstep(0.18, 0.82, bandA));
                rockCol = lerp(rockCol, _SandBeige.rgb, (half)(smoothstep(0.45, 0.92, bandB) * 0.55));

                // Fine desert sandstone grain & procedural bump normal
                float g0 = Noise3D(wp * 5.4);
                float g1 = Noise3D(wp * 13.5);
                float grain = (g0 * 0.6 + g1 * 0.4) - 0.5;
                rockCol = saturate(rockCol * (1.0h + (half)(grain * 0.16)));

                float hx = Noise3D((wp + float3(0.04, 0, 0)) * 5.8) - Noise3D((wp - float3(0.04, 0, 0)) * 5.8);
                float hy = Noise3D((wp + float3(0, 0.04, 0)) * 5.8) - Noise3D((wp - float3(0, 0.04, 0)) * 5.8);
                float hz = Noise3D((wp + float3(0, 0, 0.04)) * 5.8) - Noise3D((wp - float3(0, 0, 0.04)) * 5.8);
                float3 N = normalize(baseN - float3(hx, hy, hz) * (_BumpStrength * 0.85));

                // Optional ancient chiseled sandstone masonry blocks (for stepped Pyramids!)
                if (_BlockGridStrength > 0.01h)
                {
                    float rowY = wp.y * 2.78;
                    float rowIdx = floor(rowY);
                    float colCoord = (abs(baseN.x) > abs(baseN.z) ? wp.z : wp.x) * 1.35 + fmod(rowIdx, 2.0) * 0.5;
                    float fy = frac(rowY);
                    float fx = frac(colCoord);
                    float seamH = 1.0 - smoothstep(0.03, 0.085, min(fy, 1.0 - fy));
                    float seamV = 1.0 - smoothstep(0.025, 0.07, min(fx, 1.0 - fx));
                    float seam = max(seamH, seamV);

                    float blockHash = Hash31(float3(floor(colCoord), rowIdx, 3.7));
                    half blockTint = lerp(0.88h, 1.10h, (half)blockHash);
                    rockCol = lerp(rockCol, rockCol * blockTint * (1.0h - (half)seam * 0.34h), _BlockGridStrength);
                }

                // Windblown golden desert sand settling naturally on upward-facing ledges
                half topDust = smoothstep(0.62h, 0.90h, (half)N.y);
                rockCol = lerp(rockCol, _SandDust.rgb, topDust * 0.42h);

                float4 shadowCoord = TransformWorldToShadowCoord(wp);
                Light mainLight = GetMainLight(shadowCoord);
                float3 V = SafeNormalize(GetWorldSpaceViewDir(wp));

                half ndotl = saturate(dot(N, mainLight.direction));
                half atten = mainLight.shadowAttenuation * mainLight.distanceAttenuation;
                half3 direct = mainLight.color * (smoothstep(-0.10h, 0.65h, dot(N, mainLight.direction)) * atten);

                // Additional warm torch / lamp lights (Forward & Forward+)
                #ifdef _ADDITIONAL_LIGHTS
                InputData inputData = (InputData)0;
                inputData.positionWS = wp;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);
                uint pixelLightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(pixelLightCount)
                    Light al = GetAdditionalLight(lightIndex, wp);
                    half aNdotL = saturate(dot(N, al.direction)) * 0.85h + 0.15h;
                    direct += al.color * aNdotL * (al.distanceAttenuation * al.shadowAttenuation);
                LIGHT_LOOP_END
                #endif

                float3 H = SafeNormalize(mainLight.direction + V);
                half spec = pow(saturate(dot(N, H)), 24.0h) * _Smoothness * 0.25h * atten;
                half3 ambient = SampleSH(N) * 0.95h;

                half3 color = rockCol * (direct + ambient) + mainLight.color * spec;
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
