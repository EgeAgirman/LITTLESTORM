Shader "LittleStorm/URP_CloudShadowSweep"
{
    Properties
    {
        _ShadowColor("Shadow Color", Color) = (0.32, 0.48, 0.68, 0.22)
        _SweepOrigin("Sweep Origin WS", Vector) = (0, 0, 0, 0)
        _SweepDir("Sweep Direction WS", Vector) = (1, 0, 0, 0)
        _SweepProgress("Sweep Progress", Range(0, 1)) = 0.0
        _SweepSpan("Sweep Span", Float) = 21.0
        _GradientWidth("Gradient Softness", Float) = 0.42
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent-5"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Cull Back
        ZWrite Off
        ZTest LEqual
        Offset -1, -1
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            Name "CloudShadowSweepPass"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ShadowColor;
                float4 _SweepOrigin;
                float4 _SweepDir;
                float _SweepProgress;
                float _SweepSpan;
                float _GradientWidth;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 positionWS  : TEXCOORD0;
                float  fogFactor   : TEXCOORD1;
            };

            float Hash21(float2 p)
            {
                p = frac(p * float2(127.1, 311.7));
                p += dot(p, p + 34.5);
                return frac(p.x * p.y);
            }

            float ValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                return lerp(
                    lerp(Hash21(i), Hash21(i + float2(1.0, 0.0)), u.x),
                    lerp(Hash21(i + float2(0.0, 1.0)), Hash21(i + float2(1.0, 1.0)), u.x),
                    u.y);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionHCS = posInputs.positionCS;
                OUT.positionWS  = posInputs.positionWS;
                OUT.fogFactor   = ComputeFogFactor(posInputs.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float t = _Time.y * 0.16;
                float2 p = IN.positionWS.xz * 0.12 + float2(t, -t * 0.6);
                float cloudMottle = ValueNoise(p) * 0.65 + ValueNoise(p * 2.1 - float2(t * 0.8, t * 0.5)) * 0.35;

                // Soft linear + gradient sweep from unlocked neighbor edge across to the far side
                float2 dirXZ = _SweepDir.xz;
                float len = max(0.001, length(dirXZ));
                dirXZ /= len;

                float proj = dot(IN.positionWS.xz - _SweepOrigin.xz, dirXZ);
                float normPos = (proj + _SweepSpan * 0.52) / max(1.0, _SweepSpan * 1.04);

                // Organic cloud-shaped receding shadow edge
                float edgePos = lerp(-_GradientWidth, 1.0 + _GradientWidth, _SweepProgress);
                float warpedPos = normPos + (cloudMottle - 0.5) * 0.28;
                float shadowMask = smoothstep(edgePos - _GradientWidth, edgePos + _GradientWidth, warpedPos);

                // Subtle moving dappled cloud shadow density variation
                half mottleAlpha = lerp(0.82h, 1.12h, (half)cloudMottle);
                half alpha = _ShadowColor.a * (half)shadowMask * mottleAlpha;

                // Also softly fade out at the very end so zero lingering trace remains
                alpha *= (half)(1.0 - smoothstep(0.88, 1.0, _SweepProgress));

                half3 rgb = MixFog(_ShadowColor.rgb, IN.fogFactor);
                return half4(rgb, saturate(alpha));
            }
            ENDHLSL
        }
    }
}
