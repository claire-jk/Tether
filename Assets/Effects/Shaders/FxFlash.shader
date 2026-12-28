// 受擊閃白：把角色圖混向單一顏色。只在閃白的瞬間替換角色原本的材質，由 RigFlash 控制。
// 骨骼變形由 CPU 算好（Player 設定的 Mesh Deformation），所以不需要另外處理蒙皮。
Shader "Tether/FX/Flash"
{
    Properties
    {
        [NoScaleOffset] _MainTex ("角色圖", 2D) = "white" {}
        [HideInInspector] _Tint ("角色目前的顏色", Color) = (1, 1, 1, 1)
        [HideInInspector] _FlashColor ("閃白的顏色", Color) = (1, 1, 1, 1)
        [HideInInspector] _Flash ("強度", Range(0, 1)) = 0
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }

        Pass
        {
            Tags { "LightMode" = "Universal2D" }
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            Cull Off
            ZWrite Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
                half4 _FlashColor;
                half _Flash;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.uv = input.uv;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half4 color = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv) * _Tint;
                color.rgb = lerp(color.rgb, _FlashColor.rgb, _Flash);
                return color;
            }
            ENDHLSL
        }
    }
}
