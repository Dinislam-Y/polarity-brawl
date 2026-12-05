Shader "PolarityBrawl/Aperture Cavity Wall"
{
    Properties
    {
        [MainColor] _BaseColor("Upper inner wall", Color) = (0.255, 0.286, 0.322, 1)
        _SurfaceY("Ground height", Float) = 0.12
        _FadeDepth("Wall fade depth", Float) = 0.5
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
                float _SurfaceY;
                float _FadeDepth;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; half3 normalWS : TEXCOORD0; float3 positionWS : TEXCOORD1; };
            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                return output;
            }
            half4 Frag(Varyings input) : SV_Target
            {
                // A deep shaft has a readable upper wall and a dark recess. Only
                // the wall is shaded: falling source materials remain unchanged.
                half height = saturate(1.0 - (_SurfaceY - input.positionWS.y) / max(_FadeDepth, 0.001));
                half depthShade = height * (0.4h + 0.6h * height);
                half facing = 0.65h + 0.35h * saturate(dot(normalize(input.normalWS),
                    normalize(half3(-0.4h, 0.7h, -0.6h))));
                return half4(_BaseColor.rgb * depthShade * facing * 1.65h, 1);
            }
            ENDHLSL
        }
    }
}
