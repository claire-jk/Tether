// 手繪筆觸特效：依進度展開，再用雜訊從尾端溶解。不受燈光影響、沒有發光。
// UV：x＝沿筆觸方向（0 尾、1 頭），y＝1 外緣、0 內緣。
Shader "Tether/FX/Stroke"
{
    Properties
    {
        [NoScaleOffset] _MainTex ("筆觸（A＝濃度）", 2D) = "white" {}
        [NoScaleOffset] _NoiseTex ("溶解雜訊（R，可重複拼接）", 2D) = "gray" {}
        _NoiseScale ("雜訊密度（沿筆觸, 橫向）", Vector) = (3, 1, 0, 0)
        _Softness ("溶解邊緣柔和度", Range(0.01, 0.5)) = 0.08
        _TailBias ("尾端先消失的程度", Range(0, 3)) = 1
        [HideInInspector] _Color ("顏色", Color) = (1, 1, 1, 1)
        [HideInInspector] _Front ("展開進度", Range(0, 1)) = 1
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
                half4 _Color;
                float4 _NoiseScale;
                float _Softness;
                float _TailBias;
                float _Front;
                float _Dissolve;
                float _Seed;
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
                // 整條筆觸壓縮在「起點到武器」之間，筆頭才會一直貼著武器
                float front = max(_Front, 0.001);
                float along = input.uv.x / front;
                half density = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, float2(along, input.uv.y)).a;
                density *= step(along, 1.0);

                float noise = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, input.uv * _NoiseScale.xy + _Seed).r;
                float threshold = _Dissolve * (1.0 + _TailBias + _Softness);
                half keep = saturate((noise + along * _TailBias - threshold) / _Softness + 1.0);

                return half4(_Color.rgb, _Color.a * density * keep);
            }
            ENDHLSL
        }
    }
}
