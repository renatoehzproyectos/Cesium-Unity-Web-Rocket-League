Shader "RocketWorld/Beckwith Original Field"
{
    Properties
    {
        _FieldSkin ("RocketGym FieldSkin Park", 2D) = "white" {}
        _GrassMask ("RocketGym Park Grass Mask", 2D) = "white" {}
        _FieldPattern ("RocketGym Field Grass Pattern", 2D) = "white" {}
        _DirtTex ("RocketGym Rocky Dirt", 2D) = "gray" {}
        _NoiseTex ("RocketGym Grass Noise", 2D) = "gray" {}
        _FieldTint ("Field tint", Color) = (1,1,1,1)
        _DetailStrength ("Detail strength", Range(0,1)) = 0.22
        _WearStrength ("Wear strength", Range(0,1)) = 0.55
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "ForwardUnlit"
            Tags { "LightMode"="UniversalForward" }
            Cull Back
            ZWrite On
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_FieldSkin); SAMPLER(sampler_FieldSkin);
            TEXTURE2D(_GrassMask); SAMPLER(sampler_GrassMask);
            TEXTURE2D(_FieldPattern); SAMPLER(sampler_FieldPattern);
            TEXTURE2D(_DirtTex); SAMPLER(sampler_DirtTex);
            TEXTURE2D(_NoiseTex); SAMPLER(sampler_NoiseTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _FieldSkin_ST;
                float4 _GrassMask_ST;
                float4 _FieldPattern_ST;
                float4 _DirtTex_ST;
                float4 _NoiseTex_ST;
                half4 _FieldTint;
                half _DetailStrength;
                half _WearStrength;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionHCS : SV_POSITION; float2 uv : TEXCOORD0; float3 worldPos : TEXCOORD1; };

            Varyings vert(Attributes input)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(input.positionOS.xyz);
                o.positionHCS = p.positionCS;
                o.worldPos = p.positionWS;
                o.uv = input.uv;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                // The field-skin is the original RocketGym texture, not a generated grass substitute.
                float2 uv = TRANSFORM_TEX(i.uv, _FieldSkin);
                half4 fieldOverlay = SAMPLE_TEXTURE2D(_FieldSkin, sampler_FieldSkin, uv);
                half4 fieldPattern = SAMPLE_TEXTURE2D(_FieldPattern, sampler_FieldPattern, TRANSFORM_TEX(i.uv, _FieldPattern));
                half mask = SAMPLE_TEXTURE2D(_GrassMask, sampler_GrassMask, TRANSFORM_TEX(i.uv, _GrassMask)).r;
                half3 dirt = SAMPLE_TEXTURE2D(_DirtTex, sampler_DirtTex, TRANSFORM_TEX(i.uv * 7.0, _DirtTex)).rgb;
                half4 noise = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, TRANSFORM_TEX(i.uv * 13.0, _NoiseTex));

                // RocketGym's FieldSkin is a translucent overlay (its alpha is intentionally
                // sparse), not a complete opaque grass bitmap. Keep its alpha when compositing.
                half3 baseGrass = dirt * half3(0.76h, 1.06h, 0.48h);
                half3 baseColor = lerp(baseGrass, fieldOverlay.rgb, saturate(fieldOverlay.a * 1.65h));
                // The original quarter-field pattern contains the pitch markings and mowing arcs.
                baseColor = lerp(baseColor, fieldPattern.rgb, saturate(fieldPattern.a * 0.90h));

                // White source-mask areas remain grass; darker worn patches reveal dirt.
                half wear = saturate((0.82h - mask) * 0.95h) * _WearStrength;
                baseColor = lerp(baseColor, dirt * half3(0.90h, 0.86h, 0.68h), wear * 0.68h);
                half detail = lerp(0.90h, 1.10h, noise.g);
                baseColor *= lerp(1.0h, detail, _DetailStrength);
                baseColor *= _FieldTint.rgb;
                return half4(saturate(baseColor), 1.0h);
            }
            ENDHLSL
        }
    }
}
