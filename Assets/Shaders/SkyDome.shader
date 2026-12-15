// The two sky domes of Beckwith Park (outer "Park" dome and the "PartlyCloudy" dome), ported from the recovered original pixel shaders
// (RocketGym: recovered-sky-shaders.js). The clouds are two scrolling samples of one noise texture; _CB59 / _CB60 carry the scroll offsets
// (the original's skyCB[59] / skyCB[60]) and are advanced every frame by SkyDomes.cs.
Shader "RocketWorld/SkyDome"
{
    Properties
    {
        _MainTex ("Noise_Smoke_03_Pack", 2D) = "white" {}
        _Variant ("0 = Park dome, 1 = PartlyCloudy dome", Float) = 0
        _CB57 ("SelectionColor", Vector) = (0, 0, 0, 1)
        _CB58 ("UpperSky", Vector) = (0.02895, 0.14937, 0.34916, 1)
        _CB59 ("Scroll A", Vector) = (0, 0, 0, 0)
        _CB60 ("Scroll B", Vector) = (0, 0, 0, 0)
        _Exposure ("Output scale", Float) = 0.95
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Background" "IgnoreProjector" = "True" }
        Pass
        {
            Name "SkyDome"
            ZWrite Off
            ZTest LEqual
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float _Variant;
                float4 _CB57, _CB58, _CB59, _CB60;
                float _Exposure;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; float2 uv2 : TEXCOORD1; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float alpha : TEXCOORD1; };

            Varyings vert(Attributes IN)
            {
                Varyings o;
                float4 clip = TransformObjectToHClip(IN.positionOS.xyz);
                // pin the dome to the far plane: it is a backdrop at infinity
                #if UNITY_REVERSED_Z
                    clip.z = 0;
                #else
                    clip.z = clip.w;
                #endif
                o.positionCS = clip;
                o.uv = IN.uv;
                o.alpha = IN.uv2.x;
                return o;
            }

            // the original textures are sampled with DirectX UVs (row 0 at v = 0); Unity textures start at the bottom, hence 1 - v
            float4 Tex(float2 uv) { return SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, float2(uv.x, 1.0 - uv.y)); }

            float3 SkyPark(float2 uv, float alpha)
            {
                float4 v3 = float4(uv, 0, 0);
                float vw = alpha;
                float4 r0 = 0, r1 = 0, r2 = 0, r3 = 0;
                r0.xy = (v3.xyxx + _CB60.xyxx).xy;
                r0.xy = Tex(r0.xy).xy;
                r0.zw = (v3.xxxy * float4(0, 0, 6.0, 5.0) + _CB59.xxxy).zw;
                r1.xy = Tex(v3.xy).xy;
                r0.zw = (r1.xxxx * float4(0, 0, 0.2, 0.2) + r0.zzzw).zw;
                r0.zw = Tex(r0.zw).xy;
                r0.xy = r0.xy + r0.zw;
                r0.xy = r0.xy + r1.xy;
                r0.x = -r0.x + v3.y;
                r0.y = r0.y - 0.125;
                r0.y = saturate(r0.y * 4.0);
                r0.x = r0.x + vw;
                r0.x = saturate(r0.x - 1.0);
                r0.z = exp2(log2(abs(v3.y)) * 32.0);
                r0.z = (abs(v3.y) < 1e-6) ? 0.0 : r0.z;
                r0.w = 1.0 - r0.z;
                r0.x = r0.w * r0.x;
                r1.xyz = v3.yyy * float3(0.0, -0.4017070531845093, -0.8603410720825195) + float3(0.98895, 0.99131, 0.99241);
                r1.xyz = r0.yyy * r1.xyz + float3(0.01105, 0.00869, 0.00759);
                r2.xyz = float3(2.538158, 4.101602, 5.354171) - _CB58.xyz;
                float yy = v3.y * v3.y;
                float y4 = yy * yy;
                r2.xyz = y4 * r2.xyz + _CB58.xyz;
                r3.xyz = float3(1.0, 0.598293, 0.139659) - r2.xyz;
                r2.xyz = r0.z * r3.xyz + r2.xyz;
                r1.xyz = -yy * r2.xyz + r1.xyz;
                float3 t = yy * r2.xyz;
                float3 c = r0.x * r1.xyz + t;
                return c + _CB57.xyz;
            }

            float3 SkyCloudy(float2 uv, float alpha)
            {
                float4 v3 = float4(uv, 0, 0);
                float vw = alpha;
                float4 r0 = 0, r1 = 0, r2 = 0;
                r0.xy = (v3.xyxx * float4(3.0, 3.9375, 0, 0) + _CB60.xyxx).xy;
                r0.xy = Tex(r0.xy).xz;
                r0.zw = (v3.xxxy * float4(0, 0, 8.0, 7.5) + _CB59.xxxy).zw;
                r1.xy = Tex(v3.xy).xz;
                r0.zw = (r1.xxxx * float4(0, 0, 0.2, 0.2) + r0.zzzw).zw;
                r0.zw = Tex(r0.zw).xz;
                r0.xy = r0.xy + r0.zw;
                r0.xy = r0.xy + r1.xy;
                float yOld = r0.y;
                float3 base = float3(yOld * 4.526814937591553 + 0.00797048956155777,
                                     yOld * 5.647158145904541 + 0.027623290196061134,
                                     yOld * 5.886895179748535 + 0.018850799649953842);
                float m = -r0.x + v3.y;
                m = m + vw;
                m = m - 0.875;
                m = saturate(m * 4.0);
                float s = saturate(v3.y);
                s = s * s;
                float s4 = s * s; s4 = s4 * s4;
                float s9 = s * s4;                       // (v^2)^... the original's second power chain, kept as is
                float fall = -s * s + 1.0;
                m = m * fall;
                float q = v3.y * v3.y; q = q * q;
                float3 d = float3(0.02766013, 0.61177957, 1.0) - _CB58.xyz;
                float3 sky = q * d + _CB58.xyz;
                float3 e = float3(6.0995, 7.7505, 8.0) - sky;
                float3 w = s9 * e + sky;
                float3 hi = base - w * 2.0;
                float3 lo = w * 2.0;
                float3 c = m * hi + lo;
                return c + _CB57.xyz;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 c = (_Variant < 0.5) ? SkyPark(IN.uv, IN.alpha) : SkyCloudy(IN.uv, IN.alpha);
                c = saturate(c) * _Exposure;           // the original is shown clamped; stay below the bloom threshold
                return half4(c, 1);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
