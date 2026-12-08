Shader "Capstone/UI/Garden Settings Gear"
{
    Properties
    {
        [PerRendererData] _MainTex ("Gear texture", 2D) = "white" {}
        _OutlineWidth ("Outline width in texture UVs", Float) = 0.04
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" }
        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }
        Cull Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend One OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            CGPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            sampler2D _MainTex;
            float _OutlineWidth;
            float4 _ClipRect;

            struct Attributes
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 localPosition : TEXCOORD1;
                fixed4 color : COLOR;
            };

            Varyings Vert(Attributes input)
            {
                Varyings result;
                result.position = UnityObjectToClipPos(input.vertex);
                result.localPosition = input.vertex.xy;
                result.uv = input.uv;
                result.color = input.color;
                return result;
            }

            fixed AlphaAt(float2 uv)
            {
                return tex2D(_MainTex, uv).a;
            }

            fixed4 Frag(Varyings input) : SV_Target
            {
                fixed4 wood = tex2D(_MainTex, input.uv);
                float2 horizontal = float2(_OutlineWidth, 0);
                float2 vertical = horizontal.yx;
                float2 diagonal = (horizontal + vertical) * 0.70710678;
                float2 otherDiagonal = float2(diagonal.x, -diagonal.y);

                // Extend the original silhouette in eight directions. Alpha
                // also describes the center hole, so both edges get the rim.
                fixed coverage = max(wood.a, max(AlphaAt(input.uv + horizontal), AlphaAt(input.uv - horizontal)));
                coverage = max(coverage, max(AlphaAt(input.uv + vertical), AlphaAt(input.uv - vertical)));
                coverage = max(coverage, max(AlphaAt(input.uv + diagonal), AlphaAt(input.uv - diagonal)));
                coverage = max(coverage, max(AlphaAt(input.uv + otherDiagonal), AlphaAt(input.uv - otherDiagonal)));

                fixed whiteRim = coverage - wood.a;
                fixed4 result = fixed4(wood.rgb * input.color.rgb * wood.a + whiteRim, coverage);
                #ifdef UNITY_UI_CLIP_RECT
                result *= UnityGet2DClipping(input.localPosition, _ClipRect);
                #endif
                return result * input.color.a;
            }
            ENDCG
        }
    }
}
