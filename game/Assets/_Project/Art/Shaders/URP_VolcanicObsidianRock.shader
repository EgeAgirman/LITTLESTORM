Shader "LittleStorm/URP_VolcanicObsidianRock"
{
    Properties
    {
        _RockColorDark("Obsidian Dark", Color) = (0.045, 0.042, 0.052, 1.0)
        _RockColorLight("Basalt Ridge", Color) = (0.16, 0.145, 0.155, 1.0)
        _LavaCoreColor("Lava Core HDR", Color) = (2.6, 1.25, 0.18, 1.0)
        _LavaEdgeColor("Lava Edge HDR", Color) = (1.5, 0.24, 0.02, 1.0)
        _CrackScale("Crack Scale", Float) = 1.85
        _CrackWidth("Crack Width", Range(0.02, 0.25)) = 0.11
        _CrackGlow("Crack Glow Strength", Range(0.0, 2.5)) = 1.45
        _Smoothness("Obsidian Smoothness", Range(0.0, 1.0)) = 0.48
        _BumpStrength("Rock Bump Strength", Range(0.0, 2.0)) = 0.85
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
                half4 _RockColorDark;
                half4 _RockColorLight;
                half4 _LavaCoreColor;
                half4 _LavaEdgeColor;
                float _CrackScale;
                float _CrackWidth;
                half  _CrackGlow;
                half  _Smoothness;
                half  _BumpStrength;
            CBUFFER_END

            float3 Hash33(float3 p)
            {
                p = frac(p * float3(0.1031, 0.1030, 0.0973));
                p += dot(p, p.yxz + 33.33);
                return frac((p.xxy + p.yxx) * p.zyx);
            }

            float Noise3D(float3 x)
            {
                float3 i = floor(x);
                float3 f = frac(x);
                f = f * f * (3.0 - 2.0 * f);
                float n000 = Hash33(i + float3(0,0,0)).x;
                float n100 = Hash33(i + float3(1,0,0)).x;
                float n010 = Hash33(i + float3(0,1,0)).x;
                float n110 = Hash33(i + float3(1,1,0)).x;
                float n001 = Hash33(i + float3(0,0,1)).x;
                float n101 = Hash33(i + float3(1,0,1)).x;
                float n011 = Hash33(i + float3(0,1,1)).x;
                float n111 = Hash33(i + float3(1,1,1)).x;
                float nx00 = lerp(n000, n100, f.x);
                float nx10 = lerp(n010, n110, f.x);
                float nx01 = lerp(n001, n101, f.x);
                float nx11 = lerp(n011, n111, f.x);
                return lerp(lerp(nx00, nx10, f.y), lerp(nx01, nx11, f.y), f.z);
            }

            // 3D Voronoi cellular edge distance (F2 - F1) for realistic fractured volcanic lava cracks
            float VoronoiEdge3D(float3 p)
            {
                float3 n = floor(p);
                float3 f = frac(p);
                float d1 = 8.0;
                float d2 = 8.0;
                for (int k = -1; k <= 1; k++)
                {
                    for (int j = -1; j <= 1; j++)
                    {
                        for (int i = -1; i <= 1; i++)
                        {
                            float3 g = float3(i, j, k);
                            float3 o = Hash33(n + g);
                            float3 r = g + o - f;
                            float d = dot(r, r);
                            if (d < d1) { d2 = d1; d1 = d; }
                            else if (d < d2) { d2 = d; }
                        }
                    }
                }
                return sqrt(d2) - sqrt(d1);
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

                // Multi-scale procedural rugged volcanic rock relief & bump normal
                float r0 = Noise3D(wp * 3.8);
                float r1 = Noise3D(wp * 9.5);
                float rockH = r0 * 0.65 + r1 * 0.35;
                float hx = Noise3D((wp + float3(0.04, 0, 0)) * 5.2) - Noise3D((wp - float3(0.04, 0, 0)) * 5.2);
                float hy = Noise3D((wp + float3(0, 0.04, 0)) * 5.2) - Noise3D((wp - float3(0, 0.04, 0)) * 5.2);
                float hz = Noise3D((wp + float3(0, 0, 0.04)) * 5.2) - Noise3D((wp - float3(0, 0, 0.04)) * 5.2);
                float3 N = normalize(baseN - float3(hx, hy, hz) * (_BumpStrength * 1.15));

                // Fractured glowing magma cracks via warped 3D Voronoi, masked by organic irregular pockets
                // so glowing lava veins are scattered naturally instead of uniform across every surface!
                float3 crackPos = wp * _CrackScale + float3(r0, r1, r0 - r1) * 0.38;
                float edge = VoronoiEdge3D(crackPos);
                float macroPocket = Noise3D(wp * 0.44 + float3(5.3, 1.7, 9.1)) * 0.68
                                  + Noise3D(wp * 1.12 - float3(3.1, 7.4, 2.2)) * 0.32;
                float scatterMask = smoothstep(0.46, 0.74, macroPocket);

                float pulse = 0.84 + 0.16 * sin(_Time.y * 2.2 + wp.x * 1.4 + wp.z * 1.1);
                float crackOuter = (1.0 - smoothstep(_CrackWidth * 0.30, _CrackWidth * 1.45, edge)) * scatterMask;
                float crackCore  = (1.0 - smoothstep(0.0, _CrackWidth * 0.48, edge)) * scatterMask;

                half3 rockAlbedo = lerp(_RockColorDark.rgb, _RockColorLight.rgb, (half)smoothstep(0.25, 0.82, rockH));
                // Darken rock right next to fissures for authentic scorched obsidian rim
                rockAlbedo *= (1.0h - (half)crackOuter * 0.45h);

                float4 shadowCoord = TransformWorldToShadowCoord(wp);
                Light mainLight = GetMainLight(shadowCoord);
                float3 V = SafeNormalize(GetWorldSpaceViewDir(wp));

                half ndotl = saturate(dot(N, mainLight.direction));
                half atten = mainLight.shadowAttenuation * mainLight.distanceAttenuation;
                half3 addLit = half3(0, 0, 0);
                #ifdef _ADDITIONAL_LIGHTS
                InputData inputData = (InputData)0;
                inputData.positionWS = wp;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);
                uint pixelLightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(pixelLightCount)
                    Light al = GetAdditionalLight(lightIndex, wp);
                    half aNdotL = saturate(dot(N, al.direction)) * 0.85h + 0.15h;
                    addLit += al.color * aNdotL * (al.distanceAttenuation * al.shadowAttenuation);
                LIGHT_LOOP_END
                #endif
                half3 lit = mainLight.color * (ndotl * atten) + addLit + SampleSH(N) * 0.85h;

                // Sharp glossy obsidian specular highlights on smooth rock planes
                float3 H = SafeNormalize(mainLight.direction + V);
                half spec = pow(saturate(dot(N, H)), lerp(18.0h, 68.0h, _Smoothness)) * _Smoothness * 0.65h * atten;

                // Subtle warm magma bounce rim
                half fresnel = pow(1.0h - saturate(dot(N, V)), 3.2h);
                half3 rim = half3(0.45h, 0.16h, 0.06h) * fresnel * 0.42h;

                half3 magmaEmission = lerp(_LavaEdgeColor.rgb, _LavaCoreColor.rgb, (half)crackCore)
                                    * (half)(crackOuter * _CrackGlow * pulse);

                half3 color = rockAlbedo * lit + mainLight.color * spec + rim + magmaEmission;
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
