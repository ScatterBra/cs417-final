Shader "UIKEA/Noren Cloth"
{
    Properties
    {
        _BaseMap ("Printed wave pattern", 2D) = "white" {}
        _NoiseTex ("Seamless wind field", 2D) = "gray" {}
        _BaseColor ("Dyed linen", Color) = (0.14,0.26,0.38,1)
        _Flutter ("Flutter", Range(0,0.12)) = 0.055
        _Phase ("Wind phase", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="AlphaTest" "RenderType"="TransparentCutout" }
        Pass
        {
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_NoiseTex); SAMPLER(sampler_NoiseTex);
            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float _Flutter, _Phase;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv;
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float windTime = _Time.y + _Phase;
                float2 gust = SAMPLE_TEXTURE2D(_NoiseTex,sampler_NoiseTex,
                    i.uv * float2(1.3,0.8) + windTime * float2(.11,-.06)).rg * 2 - 1;
                // The suspension rod pins the top edge while the split hems move freely.
                float slack = (1 - i.uv.y) * (1 - i.uv.y);
                float2 clothUV = i.uv + gust * _Flutter * slack;
                half4 pattern = SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,clothUV);
                clip(pattern.a - .48);
                half fold = .88 + .12 * cos(clothUV.x * 53 + gust.x * slack * _Flutter * 10);
                half3 dye = lerp(_BaseColor.rgb,half3(.96,.87,.69),pattern.r);
                return half4(dye * fold,1);
            }
            ENDHLSL
        }
    }
}
