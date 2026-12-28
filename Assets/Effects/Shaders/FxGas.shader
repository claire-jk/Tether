// 氣團：保留原圖明暗，紋理隨時間流動扭曲，再用雜訊碎開。每一團各自有進度，可以同一批畫。
// 頂點色是顏色與透明度（線性色彩），不受燈光影響。
// UV0：這一團裡的位置（0–1）；UV1：在圖集裡的範圍（xy 左下、zw 大小）；UV2：x 溶解進度、y 雜訊偏移。
Shader "Tether/FX/Gas"
{
    Properties
    {
        [NoScaleOffset] _MainTex ("圖集（RGB＝明暗，A＝形狀）", 2D) = "white" {}
        [NoScaleOffset] _NoiseTex ("雜訊（R，可重複拼接）", 2D) = "gray" {}
        _NoiseScale ("溶解雜訊密度", Float) = 0.6
        _Softness ("溶解邊緣柔和度", Range(0.01, 1)) = 0.4
        _Warp ("扭曲幅度", Range(0, 0.4)) = 0.16
        _WarpScale ("扭曲雜訊密度", Float) = 0.3
        _Flow ("扭曲流動速度", Float) = 0.3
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
                float _Warp;
                float _WarpScale;
                float _Flow;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                half4 color : COLOR;
                float2 local : TEXCOORD0;
                float4 frame : TEXCOORD1;
                float2 state : TEXCOORD2;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                float2 local : TEXCOORD0;
                float4 frame : TEXCOORD1;
                float2 state : TEXCOORD2;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.color = input.color;
                output.local = input.local;
                output.frame = input.frame;
                output.state = input.state;
                return output;
            }

            float Noise(float2 uv)
            {
                return SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, uv).r;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 p = input.local;
                float seed = input.state.y;
                float drift = _Time.y * _Flow;
                float2 bend = float2(Noise(p * _WarpScale + float2(drift, seed)),
                                     Noise(p.yx * _WarpScale + float2(seed, drift))) - 0.5;
                // 靠近圖的邊緣就不扭曲，才不會取到圖集裡隔壁的圖
                float inside = saturate(16.0 * p.x * (1.0 - p.x) * p.y * (1.0 - p.y));
                float2 q = saturate(p + bend * 2.0 * _Warp * inside);

                half4 color = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.frame.xy + q * input.frame.zw) * input.color;
                float threshold = input.state.x * (1.0 + _Softness);
                color.a *= saturate((Noise(q * _NoiseScale + seed) - threshold) / _Softness + 1.0);
                return color;
            }
            ENDHLSL
        }
    }
}
