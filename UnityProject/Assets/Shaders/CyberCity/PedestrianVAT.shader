Shader "CyberCity/PedestrianVAT"
{
    Properties
    {
        _BaseMap ("Albedo", 2D) = "white" {}
        _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _Metallic ("Metallic", Range(0, 1)) = 0.22
        _Smoothness ("Smoothness", Range(0, 1)) = 0.45
        _EmissionMap ("Emission Map", 2D) = "black" {}
        [HDR] _EmissionColor ("Emission Color", Color) = (1, 1, 1, 1)

        [NoScaleOffset] _VatPosTex ("VAT Position EXR", 2D) = "black" {}
        [NoScaleOffset] _VatNormTex ("VAT Normal EXR", 2D) = "bump" {}
        _VatBoundsMin ("VAT Bounds Min", Vector) = (-0.5, -0.05, -0.5, 0)
        _VatBoundsMax ("VAT Bounds Max", Vector) = (0.5, 1.8, 0.7, 0)
        _VatTexSize ("VAT Tex Size (W, H, 1/W, 1/H)", Vector) = (390, 84, 0.002564, 0.011905)

        // Default non-instanced fallback values
        _VatClipParams ("VAT Clip Params (Start, Count, NormTime, Loop)", Vector) = (0, 30, 0, 1)
        _InstanceColor ("Instance Color Tint", Color) = (0.9, 0.9, 0.95, 1)
        _EmissiveTint ("Emissive Accent Tint", Color) = (0.2, 0.95, 1.0, 1)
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

        TEXTURE2D(_VatPosTex);
        SAMPLER(sampler_VatPosTex);
        TEXTURE2D(_VatNormTex);
        SAMPLER(sampler_VatNormTex);

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            float4 _BaseColor;
            float _Metallic;
            float _Smoothness;
            float4 _EmissionColor;
            float4 _VatBoundsMin;
            float4 _VatBoundsMax;
            float4 _VatTexSize;
        CBUFFER_END

        UNITY_INSTANCING_BUFFER_START(Props)
            UNITY_DEFINE_INSTANCED_PROP(float4, _VatClipParams)
            UNITY_DEFINE_INSTANCED_PROP(float4, _InstanceColor)
            UNITY_DEFINE_INSTANCED_PROP(float4, _EmissiveTint)
        UNITY_INSTANCING_BUFFER_END(Props)

        #ifdef DOTS_INSTANCING_ON
            UNITY_DOTS_INSTANCING_START(MaterialPropertyMetadata)
                UNITY_DOTS_INSTANCED_PROP(float4, _VatClipParams)
                UNITY_DOTS_INSTANCED_PROP(float4, _InstanceColor)
                UNITY_DOTS_INSTANCED_PROP(float4, _EmissiveTint)
            UNITY_DOTS_INSTANCING_END(MaterialPropertyMetadata)

            #define GET_VAT_CLIP_PARAMS() UNITY_ACCESS_DOTS_INSTANCED_PROP_WITH_DEFAULT(float4, _VatClipParams)
            #define GET_INSTANCE_COLOR()  UNITY_ACCESS_DOTS_INSTANCED_PROP_WITH_DEFAULT(float4, _InstanceColor)
            #define GET_EMISSIVE_TINT()   UNITY_ACCESS_DOTS_INSTANCED_PROP_WITH_DEFAULT(float4, _EmissiveTint)
        #else
            #define GET_VAT_CLIP_PARAMS() UNITY_ACCESS_INSTANCED_PROP(Props, _VatClipParams)
            #define GET_INSTANCE_COLOR()  UNITY_ACCESS_INSTANCED_PROP(Props, _InstanceColor)
            #define GET_EMISSIVE_TINT()   UNITY_ACCESS_INSTANCED_PROP(Props, _EmissiveTint)
        #endif

        #ifdef _CYBERCITY_GPU_INDIRECT
        struct GpuPedestrianInstance
        {
            float4x4 ObjectToWorld;
            float4 VatClipParams;
            float4 ColorTint;
            float4 EmissiveTint;
            float4 BoundsSphere;
        };
        StructuredBuffer<GpuPedestrianInstance> _GpuPedestrians;
        StructuredBuffer<uint> _VisibleIndices;
        #endif

        void SampleVAT(float2 vatUv, float4 clipParams, out float3 outPosOS, out float3 outNormOS)
        {
            float startFrame = clipParams.x;
            float frameCount = max(1.0, clipParams.y);
            float normTime = clipParams.z;
            float looping = clipParams.w;

            float tCycle = looping > 0.5 ? frac(normTime) : saturate(normTime);
            float localFrame = tCycle * frameCount;
            float f0 = floor(localFrame);
            float f1 = looping > 0.5 ? fmod(f0 + 1.0, frameCount) : min(f0 + 1.0, frameCount - 1.0);
            float fracF = frac(localFrame);

            float r0 = startFrame + f0;
            float r1 = startFrame + f1;

            float u = vatUv.x;
            float v0 = (r0 + 0.5) * _VatTexSize.w;
            float v1 = (r1 + 0.5) * _VatTexSize.w;

            float3 p0 = SAMPLE_TEXTURE2D_LOD(_VatPosTex, sampler_VatPosTex, float2(u, v0), 0).rgb;
            float3 p1 = SAMPLE_TEXTURE2D_LOD(_VatPosTex, sampler_VatPosTex, float2(u, v1), 0).rgb;
            float3 pEnc = lerp(p0, p1, fracF);
            outPosOS = lerp(_VatBoundsMin.xyz, _VatBoundsMax.xyz, pEnc);

            float3 n0 = SAMPLE_TEXTURE2D_LOD(_VatNormTex, sampler_VatNormTex, float2(u, v0), 0).rgb;
            float3 n1 = SAMPLE_TEXTURE2D_LOD(_VatNormTex, sampler_VatNormTex, float2(u, v1), 0).rgb;
            float3 nDec = lerp(n0, n1, fracF) * 2.0 - 1.0;
            float nLen = max(1e-5, length(nDec));
            outNormOS = nDec / nLen;
        }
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
            #pragma multi_compile_instancing
            #pragma instancing_options renderinglayer
            #pragma multi_compile _ _CYBERCITY_GPU_INDIRECT
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _SHADOWS_SOFT
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            TEXTURE2D(_EmissionMap);
            SAMPLER(sampler_EmissionMap);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                float2 vatUv      : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float2 uv         : TEXCOORD2;
                float  fogFactor  : TEXCOORD3;
                #ifdef _CYBERCITY_GPU_INDIRECT
                float4 instColor  : TEXCOORD4;
                float4 emitTint   : TEXCOORD5;
                #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings Vert(Attributes input, uint svInstanceID : SV_InstanceID)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                #ifdef _CYBERCITY_GPU_INDIRECT
                    uint instIdx = _VisibleIndices[svInstanceID];
                    GpuPedestrianInstance inst = _GpuPedestrians[instIdx];
                    float3 animPosOS, animNormOS;
                    SampleVAT(input.vatUv, inst.VatClipParams, animPosOS, animNormOS);

                    float3 posWS = mul(inst.ObjectToWorld, float4(animPosOS, 1.0)).xyz;
                    output.positionWS = posWS;
                    output.positionCS = TransformWorldToHClip(posWS);
                    output.normalWS = normalize(mul((float3x3)inst.ObjectToWorld, animNormOS));
                    output.instColor = inst.ColorTint;
                    output.emitTint = inst.EmissiveTint;
                #else
                    float4 clipParams = GET_VAT_CLIP_PARAMS();
                    float3 animPosOS, animNormOS;
                    SampleVAT(input.vatUv, clipParams, animPosOS, animNormOS);

                    VertexPositionInputs posInputs = GetVertexPositionInputs(animPosOS);
                    output.positionCS = posInputs.positionCS;
                    output.positionWS = posInputs.positionWS;
                    output.normalWS = TransformObjectToWorldNormal(animNormOS);
                #endif

                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.fogFactor = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);

                #ifdef _CYBERCITY_GPU_INDIRECT
                    float4 instColor = input.instColor;
                    float4 emitTint = input.emitTint;
                #else
                    float4 instColor = GET_INSTANCE_COLOR();
                    float4 emitTint = GET_EMISSIVE_TINT();
                #endif

                half4 texCol = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                half3 albedo = texCol.rgb * _BaseColor.rgb * instColor.rgb;

                half3 emitTex = SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, input.uv).rgb;
                half3 emission = emitTex * _EmissionColor.rgb * emitTint.rgb * 0.25h;

                half3 normalWS = normalize(input.normalWS);

                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
                inputData.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                inputData.fogCoord = InitializeInputDataFog(float4(input.positionWS, 1.0), input.fogFactor);
                inputData.bakedGI = SampleSH(normalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                inputData.shadowMask = half4(1.0h, 1.0h, 1.0h, 1.0h);

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = albedo;
                surfaceData.metallic = (half)_Metallic * 0.35h;
                surfaceData.specular = half3(0.0h, 0.0h, 0.0h);
                surfaceData.smoothness = (half)_Smoothness * 0.55h;
                surfaceData.normalTS = half3(0.0h, 0.0h, 1.0h);
                surfaceData.emission = emission;
                surfaceData.occlusion = 1.0h;
                surfaceData.alpha = 1.0h;

                half4 color = UniversalFragmentPBR(inputData, surfaceData);
                color.rgb = MixFog(color.rgb, inputData.fogCoord);
                return color;
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_instancing
            #pragma multi_compile _ _CYBERCITY_GPU_INDIRECT
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 vatUv      : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings ShadowVert(Attributes input, uint svInstanceID : SV_InstanceID)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                #ifdef _CYBERCITY_GPU_INDIRECT
                    uint instIdx = _VisibleIndices[svInstanceID];
                    GpuPedestrianInstance inst = _GpuPedestrians[instIdx];
                    float3 animPosOS, animNormOS;
                    SampleVAT(input.vatUv, inst.VatClipParams, animPosOS, animNormOS);
                    float3 posWS = mul(inst.ObjectToWorld, float4(animPosOS, 1.0)).xyz;
                    output.positionCS = TransformWorldToHClip(posWS);
                #else
                    float4 clipParams = GET_VAT_CLIP_PARAMS();
                    float3 animPosOS, animNormOS;
                    SampleVAT(input.vatUv, clipParams, animPosOS, animNormOS);
                    output.positionCS = TransformObjectToHClip(animPosOS);
                #endif
                return output;
            }

            half4 ShadowFrag(Varyings input) : SV_Target
            {
                return 0;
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
            #pragma multi_compile_instancing
            #pragma multi_compile _ _CYBERCITY_GPU_INDIRECT
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 vatUv      : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings DepthVert(Attributes input, uint svInstanceID : SV_InstanceID)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                #ifdef _CYBERCITY_GPU_INDIRECT
                    uint instIdx = _VisibleIndices[svInstanceID];
                    GpuPedestrianInstance inst = _GpuPedestrians[instIdx];
                    float3 animPosOS, animNormOS;
                    SampleVAT(input.vatUv, inst.VatClipParams, animPosOS, animNormOS);
                    float3 posWS = mul(inst.ObjectToWorld, float4(animPosOS, 1.0)).xyz;
                    output.positionCS = TransformWorldToHClip(posWS);
                #else
                    float4 clipParams = GET_VAT_CLIP_PARAMS();
                    float3 animPosOS, animNormOS;
                    SampleVAT(input.vatUv, clipParams, animPosOS, animNormOS);
                    output.positionCS = TransformObjectToHClip(animPosOS);
                #endif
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
