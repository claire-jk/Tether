// 爆炸氣浪：保留原圖明暗，用雜訊從中心往外碎開。顏色由頂點色決定（線性色彩），不受燈光影響。
Shader "Tether/FX/Burst"
{
    Properties
    {
        [NoScaleOffset] _MainTex ("氣浪（RGB＝明暗，A＝形狀）", 2D) = "white" {}
        [NoScaleOffset] _NoiseTex ("溶解雜訊（R，可重複拼接）", 2D) = "gray" {}
        _NoiseScale ("雜訊密度", Float) = 2
        _Softness ("溶解邊緣柔和度", Range(0.01, 0.5)) = 0.1
        _CenterBias ("中心先消失的程度", Range(0, 3)) = 0.8
        [HideInInspector] _Dissolve ("溶解進度", Range(0, 1)) = 0
        [HideInInspector] _Seed ("雜訊偏移", Float) = 0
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
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            TEXTURE2D(_NoiseTex);
            SAMPLER(sampler_NoiseTex);

            CBUFFER_START(UnityPerMaterial)
                float _NoiseScale;
                float _Softness;
                float _CenterBias;
                float _Dissolve;
                float _Seed;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.color = input.color;
                output.uv = input.uv;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half4 color = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv) * input.color;
                float noise = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, input.uv * _NoiseScale + _Seed).r;
                float outward = saturate(length(input.uv - 0.5) * 2.0);
                float threshold = _Dissolve * (1.0 + _CenterBias + _Softness);
                color.a *= saturate((noise + outward * _CenterBias - threshold) / _Softness + 1.0);
                return color;
            }
            ENDHLSL
        }
    }
}
