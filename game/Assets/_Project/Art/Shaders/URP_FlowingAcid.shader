Shader "LittleStorm/URP_FlowingAcid"
{
    Properties
    {
        _DeepAcidColor ("Deep Acid Color", Color) = (0.07, 0.22, 0.04, 1)
        _MidAcidColor  ("Mid Acid Color", Color)  = (0.24, 0.62, 0.06, 1)
        _BrightAcidColor ("Bright Toxic Veins", Color) = (0.64, 0.96, 0.14, 1)
        _FoamColor ("Acid Foam / Bubbles", Color) = (0.86, 1.00, 0.42, 1)
        _FlowSpeed ("Flow Speed", Range(0.05, 1.5)) = 0.28
        _NoiseScale ("Swirl Scale", Range(0.2, 4.0)) = 0.95
        _GlowStrength ("Toxic Glow Strength", Range(0.5, 3.0)) = 1.45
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
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float2 uv         : TEXCOORD2;
                float  fogFactor  : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _DeepAcidColor;
                half4 _MidAcidColor;
                half4 _BrightAcidColor;
                half4 _FoamColor;
                float _FlowSpeed;
                float _NoiseScale;
                half  _GlowStrength;
            CBUFFER_END

            float AcidHash(float2 p)
            {
                p = frac(p * float2(127.1, 311.7));
                p += dot(p, p + 34.5);
                return frac(p.x * p.y);
            }

            float AcidNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = AcidHash(i);
                float b = AcidHash(i + float2(1.0, 0.0));
                float c = AcidHash(i + float2(0.0, 1.0));
                float d = AcidHash(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            float AcidFbm(float2 p)
            {
                float v = 0.0;
                v += 0.55 * AcidNoise(p);
                v += 0.30 * AcidNoise(p * 2.13 + float2(5.2, 1.7));
                v += 0.15 * AcidNoise(p * 4.37 + float2(1.9, 8.3));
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
                OUT.normalWS = normInputs.normalWS;
                OUT.uv = IN.uv;
                OUT.fogFactor = ComputeFogFactor(posInputs.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                float t = _Time.y * _FlowSpeed;
                float2 wp = IN.positionWS.xz * _NoiseScale;

                // Organic domain-warped toxic swirling currents
                float2 warp = float2(
                    AcidFbm(wp + float2(t * 0.65, -t * 0.42)),
                    AcidFbm(wp + float2(-t * 0.48, t * 0.58) + float2(4.1, 2.7))
                );
                float swirl = AcidFbm(wp * 1.15 + warp * 1.75 - float2(t * 0.25, t * 0.18));
                float veins = smoothstep(0.54, 0.82, swirl);

                // Subtle animated micro-bubbling fizz spots (organic, never flat circles)
                float2 fizzUV = wp * 2.8 + warp * 0.8;
                float fizzNoise = AcidNoise(fizzUV + float2(0.0, t * 0.9));
                float fizzPulse = 0.5 + 0.5 * sin(t * 5.2 + fizzNoise * 12.0);
                float foam = smoothstep(0.76, 0.92, fizzNoise) * fizzPulse * 0.65;

                // Blend deep murky sludge -> toxic chartreuse -> bright glowing veins
                half3 baseCol = lerp(_DeepAcidColor.rgb, _MidAcidColor.rgb, smoothstep(0.22, 0.68, swirl));
                baseCol = lerp(baseCol, _BrightAcidColor.rgb, veins * 0.85);
                baseCol = lerp(baseCol, _FoamColor.rgb, foam);

                // Subtle wet liquid specular highlight from sun
                float3 N = normalize(IN.normalWS + float3((warp.x - 0.5) * 0.28, 0.0, (warp.y - 0.5) * 0.28));
                float3 V = SafeNormalize(GetWorldSpaceViewDir(IN.positionWS));
                Light mainLight = GetMainLight();
                float3 H = SafeNormalize(mainLight.direction + V);
                half spec = pow(saturate(dot(N, H)), 42.0h) * 0.42h;

                half3 color = baseCol * _GlowStrength + mainLight.color * spec;
                color = MixFog(color, IN.fogFactor);
                return half4(color, 1.0h);
            }
            ENDHLSL
        }
    }
}
