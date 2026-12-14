Shader "RocketWorld/Beckwith Animated Sky"
{
 Properties { _CloudTex ("Original RocketGym cloud noise", 2D) = "gray" {} _CloudLayer ("Cloud layer", Float) = 1 _CloudStrength ("Cloud strength", Range(0,1)) = 0.82 }
 SubShader
 {
  Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
  Pass
  {
   Name "BeckwithSky"
   Tags { "LightMode"="SRPDefaultUnlit" }
   Cull Off ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
   HLSLPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
   TEXTURE2D(_CloudTex); SAMPLER(sampler_CloudTex);
   CBUFFER_START(UnityPerMaterial)
    float4 _CloudTex_ST; float _CloudLayer; float _CloudStrength;
   CBUFFER_END
   struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; };
   struct Varyings { float4 positionHCS : SV_POSITION; float2 uv : TEXCOORD0; float alpha : TEXCOORD1; };
   Varyings vert(Attributes input)
   {
    Varyings output; output.positionHCS = TransformObjectToHClip(input.positionOS.xyz);
    output.uv = TRANSFORM_TEX(input.uv, _CloudTex); output.alpha = input.color.a; return output;
   }
   half4 frag(Varyings input) : SV_Target
   {
    float h = saturate(input.uv.y);
    half3 sky = lerp(half3(0.58,0.72,0.86), half3(0.12,0.34,0.66), smoothstep(0.04,0.96,h));
    if (_CloudLayer < 0.5) return half4(sky, 1.0);
    float t = _Time.y;
    float2 uvA = input.uv * float2(3.0,2.0) + float2(t*0.0032,t*0.0011);
    float2 uvB = input.uv * float2(7.0,4.5) + float2(-t*0.0017,t*0.0021);
    half4 nA = SAMPLE_TEXTURE2D(_CloudTex,sampler_CloudTex,uvA);
    half4 nB = SAMPLE_TEXTURE2D(_CloudTex,sampler_CloudTex,uvB);
    float noise = nA.r*0.58 + nA.g*0.20 + nB.b*0.22;
    float cloud = smoothstep(0.48,0.73,noise) * input.alpha * _CloudStrength;
    cloud *= smoothstep(0.03,0.32,h);
    half3 cloudColor = lerp(half3(0.60,0.70,0.80),half3(0.98,0.99,1.0),saturate(nB.g*1.3));
    return half4(lerp(sky,cloudColor,cloud),saturate(input.alpha+0.12));
   }
   ENDHLSL
  }
 }
}
