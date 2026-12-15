Shader "LittleStorm/URP_FlowingLava"
{
    Properties
    {
        _CrustColor("Cooled Crust Color", Color) = (0.14, 0.04, 0.02, 1.0)
        _MagmaMidColor("Molten Orange HDR", Color) = (1.85, 0.42, 0.03, 1.0)
        _MagmaHotColor("White-Hot Core HDR", Color) = (3.10, 1.85, 0.35, 1.0)
        _FlowSpeed("Flow Speed", Float) = 0.42
        _FlowScale("Flow Scale", Float) = 0.85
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
            Name "FlowingLavaForward"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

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
                half4 _CrustColor;
                half4 _MagmaMidColor;
                half4 _MagmaHotColor;
                float _FlowSpeed;
                float _FlowScale;
            CBUFFER_END

            float LavaHash(float2 p)
            {
                p = frac(p * float2(127.1, 311.7));
                p += dot(p, p + 34.53);
                return frac(p.x * p.y);
            }

            float LavaNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                return lerp(
                    lerp(LavaHash(i), LavaHash(i + float2(1, 0)), u.x),
                    lerp(LavaHash(i + float2(0, 1)), LavaHash(i + float2(1, 1)), u.x),
                    u.y);
            }

            float LavaFbm(float2 p)
            {
                float v = 0.0;
                v += 0.55 * LavaNoise(p);
                v += 0.30 * LavaNoise(p * 2.08 + float2(9.2, 13.7));
                v += 0.15 * LavaNoise(p * 4.15 - float2(5.1, 17.3));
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
                OUT.fogFactor  = ComputeFogFactor(posInputs.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);

                float t = _Time.y * _FlowSpeed;
                float3 wp = IN.positionWS;

                // Downward slope flow on volcano flanks + slow organic swirl on horizontal lava lakes/ponds
                float2 uvFlow = float2(wp.x + wp.z * 0.65, wp.y * 1.15 + wp.z * 0.55) * _FlowScale;
                float2 warp = float2(
                    LavaFbm(uvFlow + float2(t * 0.45, t * 0.85)),
                    LavaFbm(uvFlow * 1.3 - float2(t * 0.35, -t * 0.65)));
                float magma = LavaFbm(uvFlow * 1.6 + (warp - 0.5) * 1.45 + float2(0.0, t * 1.25));

                float pulse = 0.90 + 0.10 * sin(_Time.y * 2.8 + magma * 6.0);

                // Layered temperature ramp: dark cooled crust islands -> glowing orange rivers -> white-hot magma veins
                half crustMask = (half)smoothstep(0.32, 0.56, magma);
                half hotMask   = (half)smoothstep(0.62, 0.86, magma);

                half3 col = lerp(_CrustColor.rgb, _MagmaMidColor.rgb, crustMask);
                col = lerp(col, _MagmaHotColor.rgb, hotMask) * (half)pulse;

                col = MixFog(col, IN.fogFactor);
                return half4(col, 1.0h);
            }
            ENDHLSL
        }
    }
    FallBack "Universal Render Pipeline/Unlit"
}
