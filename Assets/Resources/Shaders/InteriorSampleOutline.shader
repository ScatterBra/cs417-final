Shader "UIKEA/Interior Sample Outline"
{
    Properties
    {
        _OutlineTint ("Outline tint", Color) = (0.13, 0.96, 0.72, 1)
        _OutlinePixels ("Outline pixels", Range(1, 6)) = 3
        _MeshCenter ("Mesh center", Vector) = (0, 0, 0, 0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Geometry+20" "RenderType"="Opaque" }
        Pass
        {
            Name "SampleSilhouette"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Front
            ZWrite Off
            ZTest LEqual
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _OutlineTint;
                float4 _MeshCenter;
                float _OutlinePixels;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                float4 vertex = TransformObjectToHClip(input.positionOS);
                float4 center = TransformObjectToHClip(_MeshCenter.xyz);
                // Expand from the projected center. Split vertices on hard-edged swatches stay joined.
                float2 resolution = GetScaledScreenParams().xy;
                float2 radial = (vertex.xy / max(vertex.w, 1e-5) - center.xy / max(center.w, 1e-5)) * resolution;
                float2 direction = radial * rsqrt(max(dot(radial, radial), 1e-6));
                vertex.xy += direction * (_OutlinePixels * 2.0 / resolution) * vertex.w;
                output.positionCS = vertex;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                return _OutlineTint;
            }
            ENDHLSL
        }
    }
}
