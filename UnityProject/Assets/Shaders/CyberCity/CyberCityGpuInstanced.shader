Shader "CyberCity/GpuInstancedLit"
{
    Properties
    {
        _BaseMap ("Albedo", 2D) = "white" {}
        _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Bump Scale", Float) = 1.0
        _MetallicGlossMap ("Metallic Gloss Map", 2D) = "white" {}
        _Metallic ("Metallic", Range(0, 1)) = 0.25
        _Smoothness ("Smoothness", Range(0, 1)) = 0.5
        _EmissionMap ("Emission Map", 2D) = "black" {}
        [HDR] _EmissionColor ("Emission Color", Color) = (0, 0, 0, 1)
        _UsePerInstanceTint ("Use Per-Instance Tint", Float) = 1.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Geometry"
        }
        LOD 200

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        struct GpuInstanceData
        {
            float4x4 ObjectToWorld;
            float4 ColorTint;
            float4 BoundsSphere;
        };

        StructuredBuffer<GpuInstanceData> _GpuInstances;
        StructuredBuffer<uint> _VisibleIndices;

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            float4 _BaseColor;
            float _BumpScale;
            float _Metallic;
            float _Smoothness;
            float4 _EmissionColor;
            float _UsePerInstanceTint;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "UniversalForward"
            Tags { "LightMode" = "UniversalForward" }

            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma shader_feature_local _NORMALMAP
            #pragma shader_feature_local _METALLICSPECGLOSSMAP
            #pragma shader_feature_local _EMISSION
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap);
            SAMPLER(sampler_BumpMap);
            TEXTURE2D(_MetallicGlossMap);
            SAMPLER(sampler_MetallicGlossMap);
            TEXTURE2D(_EmissionMap);
            SAMPLER(sampler_EmissionMap);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float4 tangentWS  : TEXCOORD2;
                float2 uv         : TEXCOORD3;
                float4 instColor  : TEXCOORD4;
                float  fogFactor  : TEXCOORD5;
            };

            Varyings Vert(Attributes input, uint svInstanceID : SV_InstanceID)
            {
                Varyings output = (Varyings)0;
                uint instIdx = _VisibleIndices[svInstanceID];
                GpuInstanceData inst = _GpuInstances[instIdx];

                float3 posWS = mul(inst.ObjectToWorld, float4(input.positionOS.xyz, 1.0)).xyz;
                float3x3 rotScale = (float3x3)inst.ObjectToWorld;
                float3 normWS = normalize(mul(rotScale, input.normalOS));
                float3 tangWS = normalize(mul(rotScale, input.tangentOS.xyz));

                output.positionCS = TransformWorldToHClip(posWS);
                output.positionWS = posWS;
                output.normalWS = normWS;
                output.tangentWS = float4(tangWS, input.tangentOS.w);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.instColor = inst.ColorTint;
                output.fogFactor = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half4 texCol = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                half3 tint = lerp(half3(1.0h, 1.0h, 1.0h), (half3)input.instColor.rgb, (half)_UsePerInstanceTint);
                half3 albedo = texCol.rgb * (half3)_BaseColor.rgb * tint;

                half metallic = (half)_Metallic;
                half smoothness = (half)_Smoothness;
                #ifdef _METALLICSPECGLOSSMAP
                    half4 mg = SAMPLE_TEXTURE2D(_MetallicGlossMap, sampler_MetallicGlossMap, input.uv);
                    metallic *= mg.r;
                    smoothness *= mg.a;
                #endif

                half3 normalWS = normalize(input.normalWS);
                #ifdef _NORMALMAP
                    half4 nSample = SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, input.uv);
                    half3 normalTS = UnpackNormalScale(nSample, _BumpScale);
                    half3 tangentWS = normalize(input.tangentWS.xyz);
                    half3 bitangentWS = cross(normalWS, tangentWS) * input.tangentWS.w;
                    normalWS = normalize(tangentWS * normalTS.x + bitangentWS * normalTS.y + normalWS * normalTS.z);
                #endif

                half3 emission = 0;
                #ifdef _EMISSION
                    half3 emitTex = SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, input.uv).rgb;
                    emission = emitTex * (half3)_EmissionColor.rgb;
                #endif

                half3 viewDirWS = normalize(GetWorldSpaceViewDir(input.positionWS));
                Light mainLight = GetMainLight(TransformWorldToShadowCoord(input.positionWS));
                half NdotL = saturate(dot(normalWS, mainLight.direction));
                half atten = NdotL * mainLight.shadowAttenuation;

                half3 diffColor = albedo * (1.0h - metallic * 0.75h);
                half3 diffuse = diffColor * mainLight.color * atten;
                half3 ambient = SampleSH(normalWS) * diffColor * 1.15h;

                half3 halfDir = normalize(mainLight.direction + viewDirWS);
                half specPow = lerp(8.0h, 96.0h, smoothness);
                half spec = pow(saturate(dot(normalWS, halfDir)), specPow);
                half3 specColor = lerp(half3(0.04h, 0.04h, 0.04h), albedo, metallic);
                half3 specular = mainLight.color * specColor * spec * (0.25h + 0.75h * smoothness) * NdotL;

                half3 color = ambient + diffuse + specular + emission;
                color = MixFog(color, input.fogFactor);
                return half4(color, 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex DepthVert
            #pragma fragment DepthFrag

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            Varyings DepthVert(Attributes input, uint svInstanceID : SV_InstanceID)
            {
                Varyings output = (Varyings)0;
                uint instIdx = _VisibleIndices[svInstanceID];
                GpuInstanceData inst = _GpuInstances[instIdx];
                float3 posWS = mul(inst.ObjectToWorld, float4(input.positionOS.xyz, 1.0)).xyz;
                output.positionCS = TransformWorldToHClip(posWS);
                return output;
            }

            half4 DepthFrag(Varyings input) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }
    }
    FallBack "Universal Render Pipeline/Lit"
}
