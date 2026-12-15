Shader "LittleStorm/URP_StylizedCloudSprite"
{
    Properties
    {
        [PerRendererData] _MainTex("Sprite Texture", 2D) = "white" {}
        _Color("Tint", Color) = (1, 1, 1, 1)
        _WaveSpeed("Billow Speed", Float) = 0.28
        _WaveAmp("Billow Amplitude", Float) = 0.022
        _Dissolve("Dissolve Amount", Range(0, 1)) = 0.0
        _DissolveSoftness("Dissolve Softness", Range(0.05, 0.6)) = 0.42
        _SweepProgress("Linear Sweep Progress", Range(0, 1)) = 0.0
        _SweepOrigin("Sweep Origin WS", Vector) = (0, 0, 0, 0)
        _SweepDir("Sweep Direction WS", Vector) = (1, 0, 0, 0)
        _SweepSpan("Sweep Span", Float) = 18.0
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
            "PreviewType" = "Plane"
            "CanUseSpriteAtlas" = "True"
        }

        Cull Off
        Lighting Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            Name "CloudSpriteUnlit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _Color;
                float _WaveSpeed;
                float _WaveAmp;
                float _Dissolve;
                float _DissolveSoftness;
                float _SweepProgress;
                float4 _SweepOrigin;
                float4 _SweepDir;
                float _SweepSpan;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                half4  color      : COLOR;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv          : TEXCOORD0;
                half4  color       : TEXCOORD1;
                float3 positionWS  : TEXCOORD2;
                float  fogFactor   : TEXCOORD3;
            };

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float ValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i);
                float b = Hash21(i + float2(1.0, 0.0));
                float c = Hash21(i + float2(0.0, 1.0));
                float d = Hash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            float CloudFbm(float2 p)
            {
                float v = 0.0;
                float a = 0.55;
                v += a * ValueNoise(p); p *= 2.03; a *= 0.5;
                v += a * ValueNoise(p + float2(13.7, 5.2)); p *= 2.07; a *= 0.5;
                v += a * ValueNoise(p + float2(3.1, 21.9));
                return v;
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionHCS = posInputs.positionCS;
                OUT.positionWS  = posInputs.positionWS;
                OUT.uv          = TRANSFORM_TEX(IN.uv, _MainTex);
                OUT.color       = IN.color * _Color;
                OUT.fogFactor   = ComputeFogFactor(posInputs.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float t = _Time.y * _WaveSpeed;

                // World-space flowing cloud mist noise so adjacent sprites merge seamlessly like one cloud sea!
                float2 worldFlow = IN.positionWS.xz * 0.11 + float2(t * 0.35, -t * 0.18);
                float fbm1 = CloudFbm(worldFlow);
                float fbm2 = CloudFbm(worldFlow * 1.9 - float2(t * 0.25, t * 0.30));
                float mistNoise = saturate(fbm1 * 0.65 + fbm2 * 0.35);

                // Soft internal billowing UV warp (safely damped near sprite edges so zero square borders)
                float edgeSafe = saturate(min(min(IN.uv.x, 1.0 - IN.uv.x), min(IN.uv.y, 1.0 - IN.uv.y)) * 5.0);
                float2 warp = (float2(fbm1, fbm2) - 0.5) * (_WaveAmp * 2.2 * edgeSafe);

                half4 texCol = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, saturate(IN.uv + warp));

                // Volumetric painterly cloud lighting: warm sunlit cream-gold crowns + cool sky-lavender shaded bellies
                Light mainLight = GetMainLight();
                float2 sunOffset = normalize(mainLight.direction.xz + float2(0.001, 0.001)) * 0.14;
                float sunSample = CloudFbm(worldFlow + sunOffset);
                // Self-shadowing directional gradient + silver-lining rim along cloud billow edges
                half sunLit = saturate((half)((mistNoise - sunSample) * 1.9 + 0.56 + (IN.uv.y - 0.45) * 0.48));
                half silverRim = smoothstep(0.12h, 0.52h, texCol.a) * (1.0h - smoothstep(0.52h, 0.88h, texCol.a));

                half3 cloudShadowTint = half3(0.68h, 0.78h, 0.94h);
                half3 cloudSunTint    = lerp(half3(1.00h, 0.98h, 0.95h), saturate(mainLight.color * 1.08h), 0.38h);
                half3 litTint         = lerp(cloudShadowTint, cloudSunTint, sunLit);
                half3 baseRgb         = saturate(texCol.rgb * IN.color.rgb * litTint + half3(0.14h, 0.13h, 0.11h) * silverRim);
                half alpha            = texCol.a * IN.color.a;

                // Soft wispy edge feathering using world-space fBM for dreamy atmospheric mist
                alpha *= smoothstep(0.08, 0.54, texCol.a + (mistNoise - 0.46) * 0.42);

                // Linear gradient sweep + wispy organic curl-dissolve when an island unlocks!
                if (_Dissolve > 0.001 || _SweepProgress > 0.001)
                {
                    float2 dirXZ = _SweepDir.xz;
                    float dirLen = max(0.001, length(dirXZ));
                    dirXZ /= dirLen;

                    float proj = dot(IN.positionWS.xz - _SweepOrigin.xz, dirXZ);
                    float normPos = saturate((proj + _SweepSpan * 0.55) / max(1.0, _SweepSpan * 1.1));

                    // Combine linear front + organic wispy cloud noise so edges curl away & evaporate softly
                    float sweepMask = smoothstep(
                        _SweepProgress * 1.38 - 0.42,
                        _SweepProgress * 1.38 + 0.28,
                        normPos + (mistNoise - 0.5) * 0.46);

                    // Global wispy cloud evaporation on top of linear sweep
                    float cloudBody = saturate(texCol.a * 0.55 + mistNoise * 0.55);
                    float dissThreshold = _Dissolve * (1.0 + _DissolveSoftness);
                    float dissMask = smoothstep(dissThreshold - _DissolveSoftness, dissThreshold + 0.10, cloudBody);

                    alpha *= (half)(sweepMask * dissMask);
                }

                // Distance fog blending
                half3 finalRgb = MixFog(baseRgb, IN.fogFactor);
                return half4(finalRgb, saturate(alpha));
            }
            ENDHLSL
        }
    }
}
