Shader "MindfulGarden/Natural Memory Leaf Glow"
{
    Properties
    {
        _Round("Round mote", Float) = 0
        _Opacity("Slow shimmer", Float) = 1
        _Tint("Tint", Color) = (1,1,1,1)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha One
            Cull Off ZWrite Off ZTest LEqual Offset -1, -1
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct Attributes { float4 positionOS:POSITION; float2 uv:TEXCOORD0; half4 color:COLOR; };
            struct Varyings { float4 positionCS:SV_POSITION; float2 uv:TEXCOORD0; half4 color:COLOR; };
            CBUFFER_START(UnityPerMaterial)
            float _Round, _Opacity;
            half4 _Tint;
            CBUFFER_END
            Varyings Vert(Attributes input)
            {
                Varyings output; output.positionCS=TransformObjectToHClip(input.positionOS.xyz);
                output.uv=input.uv; output.color=_Round>.5?input.color:half4(1,1,1,1); return output;
            }
            half4 Frag(Varyings input):SV_Target
            {
                float2 p=input.uv*2-1;
                float fade=_Round>.5?saturate(1-dot(p,p)):saturate(1-input.uv.y);
                fade*=fade;
                return half4(input.color.rgb*_Tint.rgb,input.color.a*_Tint.a*fade*_Opacity);
            }
            ENDHLSL
        }
    }
}
