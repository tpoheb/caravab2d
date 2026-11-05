Shader "Caravan/Particles/Bird Wing Flap"
{
    Properties
    {
        [MainTexture] _BaseMap ("Силуэт птицы", 2D) = "white" {}
        [MainColor] _BaseColor ("Цвет", Color) = (0.15, 0.12, 0.1, 1)
        _FlapSpeed ("Взмахов в секунду", Range(0, 8)) = 1.8
        _FlapAmount ("Амплитуда взмаха", Range(0, 0.85)) = 0.65
        _BodyHalfWidth ("Полуширина неподвижного тела", Range(0.01, 0.2)) = 0.075
        _BodyCenter ("Ось тела по вертикали текстуры", Range(0.3, 0.7)) = 0.5
        _PhaseSpread ("Различие фаз по положению птиц", Range(0, 5)) = 1.5
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent" }
        Pass
        {
            Name "BirdUnlit"
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                float _FlapSpeed, _FlapAmount, _BodyHalfWidth, _BodyCenter, _PhaseSpread;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.color = input.color * _BaseColor;
                output.uv = input.uv;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                // Пространственная фаза плавно меняется при полёте и рассинхронизирует стаю.
                float phase = dot(input.positionWS, float3(0.73, 0.31, 1.17)) * _PhaseSpread;
                float wave = 0.5 + 0.5 * sin(_Time.y * _FlapSpeed * 6.2831853 + phase);
                float wingScale = 1 - _FlapAmount * wave;
                float2 uv = input.uv;
                float offset = uv.y - _BodyCenter;
                // Тело остаётся неподвижным, сжимаются только участки за корнями крыльев.
                float wingDistance = max(0, abs(offset) - _BodyHalfWidth);
                uv.y = _BodyCenter + sign(offset) * (min(abs(offset), _BodyHalfWidth)
                    + wingDistance / max(0.15, wingScale));
                // Не растягиваем край текстуры за пределами силуэта.
                half inside = step(0, uv.y) * step(uv.y, 1);
                half4 color = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, TRANSFORM_TEX(uv, _BaseMap));
                color *= input.color;
                color.a *= inside;
                return color;
            }
            ENDHLSL
        }
    }
}
