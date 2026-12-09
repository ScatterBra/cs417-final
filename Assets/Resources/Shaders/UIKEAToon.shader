// UIKEA soft cel shader (TDD Alpha: Toon Shaders) for URP.
// - main light quantised into a few bands with soft edges, shadows received
// - the dark side is tinted cool instead of going black, plus ambient (SH)
// - a faint warm rim light, and a thin inverted-hull outline
// Property names (_BaseColor, _BaseMap, _Smoothness) match URP/Lit so a material
// can switch between the two shaders at runtime and keep its colour.
Shader "UIKEA/Toon"
{
    Properties
    {
        _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _BaseMap ("Base Map", 2D) = "white" {}
        _ShadowTint ("Shadow Tint", Color) = (0.62, 0.66, 0.82, 1)
        _Bands ("Light Bands", Range(1, 5)) = 3
        _BandSoftness ("Band Softness", Range(0.001, 0.45)) = 0.08
        _AmbientStrength ("Ambient Strength", Range(0, 1)) = 0.35
        _RimColor ("Rim Color", Color) = (1, 0.95, 0.85, 1)
        _RimStrength ("Rim Strength", Range(0, 1)) = 0.18
        _RimPower ("Rim Power", Range(1, 8)) = 4
        _OutlineColor ("Outline Color", Color) = (0.20, 0.16, 0.14, 1)
        _OutlineWidth ("Outline Width (px)", Range(0, 4)) = 1.1
        _OutlineDepthPush ("Outline Depth Push (fraction of distance)", Range(0, 0.01)) = 0.0015
        _Smoothness ("Smoothness (unused, kept for Lit swaps)", Range(0, 1)) = 0.05
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseColor;
            float4 _BaseMap_ST;
            float4 _ShadowTint;
            float _Bands;
            float _BandSoftness;
            float _AmbientStrength;
            float4 _RimColor;
            float _RimStrength;
            float _RimPower;
            float4 _OutlineColor;
            float _OutlineWidth;
            float _OutlineDepthPush;
            float _Smoothness;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "ToonForward"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog
            #pragma multi_compile_instancing // VR single-pass instanced: one draw, both eyes

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 positionWS : TEXCOORD2;
                float fogFactor : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes i)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs p = GetVertexPositionInputs(i.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(i.normalOS);
                o.uv = TRANSFORM_TEX(i.uv, _BaseMap);
                o.fogFactor = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            // Quantise 0..1 lighting into N bands; each step is a smoothstep so the
            // edges stay soft (the "soft cel" look) instead of aliasing.
            float Cel(float x)
            {
                float bands = max(1.0, _Bands);
                float scaled = saturate(x) * bands;
                float w = min(_BandSoftness * bands, 0.49);
                float stepped = floor(scaled) + smoothstep(0.5 - w, 0.5 + w, frac(scaled));
                return saturate(stepped / bands);
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half4 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv) * _BaseColor;
                float3 n = normalize(i.normalWS);

                Light light = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                float ndl = saturate(dot(n, light.direction));
                float toon = Cel(ndl * light.shadowAttenuation);

                // dark side: cool tint, never black; lit side: full colour * light colour
                half3 direct = lerp(_ShadowTint.rgb, light.color, toon);
                half3 ambient = SampleSH(n) * _AmbientStrength;

                float3 viewDir = normalize(GetWorldSpaceViewDir(i.positionWS));
                float rim = pow(1.0 - saturate(dot(n, viewDir)), _RimPower) * _RimStrength * (0.35 + 0.65 * toon);

                half3 color = albedo.rgb * (direct + ambient) + _RimColor.rgb * rim;
                color = MixFog(color, i.fogFactor);
                return half4(color, 1.0);
            }
            ENDHLSL
        }

        // Inverted-hull outline, a constant number of pixels wide.
        Pass
        {
            Name "ToonOutline"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Cull Front
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float fogFactor : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes i)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                // Push the hull a little away from the camera (a fraction of its distance,
                // so the same on screen near and far). Without it, back faces lying on or
                // just inside a visible face (wall joints, a door in its frame, arch slices)
                // fight that face for the pixel and speckle it with outline colour.
                float3 posVS = TransformWorldToView(TransformObjectToWorld(i.positionOS.xyz));
                posVS.z *= 1.0 + _OutlineDepthPush; // view space looks down -z: further away
                float4 cs = TransformWViewToHClip(posVS);
                float3 nWS = TransformObjectToWorldNormal(i.normalOS);
                float2 nCS = mul((float3x3)GetWorldToHClipMatrix(), nWS).xy;
                float len = max(length(nCS), 1e-5);
                float2 offset = nCS / len * (_OutlineWidth * 2.0 / _ScreenParams.y) * cs.w;
                offset.x *= _ScreenParams.y / _ScreenParams.x; // keep it round on wide screens
                cs.xy += offset;
                o.positionCS = cs;
                o.fogFactor = ComputeFogFactor(cs.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                return half4(MixFog(_OutlineColor.rgb, i.fogFactor), 1.0);
            }
            ENDHLSL
        }

        // shadows and depth come straight from URP/Lit, so the house still casts
        // shadows and works with SSAO / the depth prepass
        UsePass "Universal Render Pipeline/Lit/SHADOWCASTER"
        UsePass "Universal Render Pipeline/Lit/DEPTHONLY"
        UsePass "Universal Render Pipeline/Lit/DEPTHNORMALS"
    }

    FallBack "Universal Render Pipeline/Lit"
}
