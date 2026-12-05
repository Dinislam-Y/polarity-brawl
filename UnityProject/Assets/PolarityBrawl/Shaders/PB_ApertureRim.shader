Shader "PolarityBrawl/Aperture Rounded Rim"
{
    Properties
    {
        [MainColor] _BaseColor("Rim color", Color) = (0.08,0.33,0.95,1)
        _HighlightColor("Rim highlight", Color) = (0.42,0.82,1.0,1)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            ZWrite On
            Cull Back
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _HighlightColor;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                return output;
            }
            half4 Frag(Varyings input) : SV_Target
            {
                half bevel = sin(saturate(input.uv.x) * 3.14159265h);
                half light = .65h + .35h * cos(input.uv.y * 6.2831853h - 2.2h);
                half3 color = _BaseColor.rgb * (.45h + .55h * bevel);
                color = lerp(color, _HighlightColor.rgb, pow(bevel, 3.0h) * light * .75h);
                return half4(color, 1);
            }
            ENDHLSL
        }
    }
}
