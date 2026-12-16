// Trim lights of the arena: a flat team coloured, alpha blended, double sided sheet (the original draws them as simple blended colour).
Shader "RocketWorld/TeamGlow"
{
    Properties { _Color ("Colour (rgb) + opacity (a)", Color) = (0.14, 0.45, 0.77, 0.45) }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent" }
        Pass
        {
            Name "TeamGlow"
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };
            Varyings vert(Attributes IN) { Varyings o; o.positionCS = TransformObjectToHClip(IN.positionOS.xyz); return o; }
            half4 frag(Varyings IN) : SV_Target { return half4(_Color.rgb, _Color.a); }
            ENDHLSL
        }
    }
    Fallback Off
}
