Shader "UIKEA/Inspection Ink"
{
    Properties
    {
        _MainTex ("Letter mask", 2D) = "white" {}
        _InkColor ("Ink", Color) = (1, 0.83, 0.44, 1)
        _UVInk ("Requires ultraviolet", Float) = 0
        _LampOn ("Lamp on", Float) = 0
        _ViewDirection ("Raking view direction", Vector) = (0, 0, -1, 0)
        _LampPosition ("Lamp position", Vector) = (0, 0, 0, 0)
        _LampDirection ("Lamp direction", Vector) = (0, 0, 1, 0)
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _InkColor, _ViewDirection, _LampPosition, _LampDirection;
                float _UVInk, _LampOn;
            CBUFFER_END
            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float2 uv : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.uv = input.uv;
                return output;
            }
            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);
                float raking = smoothstep(0.89, 0.96, dot(view, _ViewDirection.xyz));
                float3 ray = input.positionWS - _LampPosition.xyz;
                float distanceToLamp = max(length(ray), 0.0001);
                float beam = smoothstep(0.90, 0.98, dot(ray / distanceToLamp, _LampDirection.xyz));
                float range = 1.0 - smoothstep(1.15, 1.7, distanceToLamp);
                float exposure = lerp(raking, _LampOn * beam * range, _UVInk);
                half mask = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv).a;
                return half4(_InkColor.rgb, _InkColor.a * mask * exposure);
            }
            ENDHLSL
        }
    }
}
