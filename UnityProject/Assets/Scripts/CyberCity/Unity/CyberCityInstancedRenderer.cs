using System;
using System.Collections.Generic;
using CyberCity.Core;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace CyberCity.Unity
{
    /// <summary>
    /// True GPU-Driven Rendering Pipeline for CyberCity (Unity 6 URP):
    /// - Static city buildings (all variants & submeshes): persistent GraphicsBuffers uploaded ONCE,
    ///   culled on GPU by CyberCityGpuCull.compute, drawn with O(1) Graphics.RenderMeshIndirect calls.
    /// - Dynamic ECS far-field traffic vehicles (4 variants): packed directly into blittable
    ///   NativeArray<GpuInstanceData> -> GraphicsBuffer.SetData, culled & compacted on GPU, drawn via RenderMeshIndirect.
    /// - Dynamic ECS VAT pedestrians (1,200+ crowd): packed directly into blittable
    ///   NativeArray<GpuPedestrianInstance> -> GraphicsBuffer.SetData, culled & compacted on GPU, drawn via RenderMeshIndirect.
    /// - Zero per-instance CPU frustum culling, zero sorting, zero Matrix4x4[] batch copies.
    /// - Gracefully skips GPU buffer/compute work on headless Null devices while preserving ECS stats.
    /// </summary>
    public sealed class CyberCityInstancedRenderer
    {
        private const int MaxBatchSize = 1023;
        private const int MaxVehiclesPerVariant = 512;
        private const int MaxPedestrians = 2048;
        private const int MaxIndirectCommands = 64;

        private const float BuildingMaxDrawDist = 1400f;
        private const float VehicleMaxDrawDist = 900f;
        private const float PedestrianMaxDrawDist = 420f;

        // Compute shader property IDs
        private static readonly int ArgCountId = Shader.PropertyToID("_ArgCount");
        private static readonly int InstanceCountId = Shader.PropertyToID("_InstanceCount");
        private static readonly int VisibleOffsetId = Shader.PropertyToID("_VisibleOffset");
        private static readonly int ArgsBaseIndexId = Shader.PropertyToID("_ArgsBaseIndex");
        private static readonly int SubMeshCountId = Shader.PropertyToID("_SubMeshCount");
        private static readonly int FrustumPlanesId = Shader.PropertyToID("_FrustumPlanes");
        private static readonly int CameraPosAndMaxDistId = Shader.PropertyToID("_CameraPosAndMaxDist");
        private static readonly int MinDrawDistId = Shader.PropertyToID("_MinDrawDist");
        private static readonly int ArgsBufferId = Shader.PropertyToID("_ArgsBuffer");
        private static readonly int VisibleIndicesId = Shader.PropertyToID("_VisibleIndices");
        private static readonly int InstancesId = Shader.PropertyToID("_Instances");
        private static readonly int PedestriansId = Shader.PropertyToID("_Pedestrians");

        // Graphics shader property IDs
        private static readonly int GpuInstancesId = Shader.PropertyToID("_GpuInstances");
        private static readonly int GpuPedestriansId = Shader.PropertyToID("_GpuPedestrians");
        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int BumpMapId = Shader.PropertyToID("_BumpMap");
        private static readonly int BumpScaleId = Shader.PropertyToID("_BumpScale");
        private static readonly int MetallicGlossMapId = Shader.PropertyToID("_MetallicGlossMap");
        private static readonly int OcclusionMapId = Shader.PropertyToID("_OcclusionMap");
        private static readonly int OcclusionStrengthId = Shader.PropertyToID("_OcclusionStrength");
        private static readonly int MetallicId = Shader.PropertyToID("_Metallic");
        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
        private static readonly int EmissionMapId = Shader.PropertyToID("_EmissionMap");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly int UsePerInstanceTintId = Shader.PropertyToID("_UsePerInstanceTint");

        private sealed class GpuBuildingBucket
        {
            public Mesh Mesh;
            public Material[] GpuMaterials;
            public int SubMeshCount;
            public int InstanceCount;
            public int ArgBaseIndex;
            public GraphicsBuffer InstanceBuffer;
            public GraphicsBuffer VisibleIndexBuffer;
            public MaterialPropertyBlock Mpb;
        }

        private sealed class GpuVehicleBucket
        {
            public Mesh Mesh;
            public Material[] GpuMaterials;
            public int SubMeshCount;
            public int ArgBaseIndex;
            public int LastCount;
            public float LocalSphereRadius;
            public float3 LocalSphereCenter;
            public NativeArray<GpuInstanceData> CpuBuffer;
            public GraphicsBuffer InstanceBuffer;
            public GraphicsBuffer VisibleIndexBuffer;
            public MaterialPropertyBlock Mpb;
        }

        private readonly struct PrecomputedPole
        {
            public readonly int IntersectionId;
            public readonly byte IsNorthSouthFace;
            public readonly Matrix4x4 RedA, RedB;
            public readonly Matrix4x4 YellowA, YellowB;
            public readonly Matrix4x4 GreenA, GreenB;
            public readonly Matrix4x4 PedA, PedB;

            public PrecomputedPole(in TrafficPolePlacement pole)
            {
                IntersectionId = pole.IntersectionId;
                IsNorthSouthFace = pole.IsNorthSouthFace;

                Quaternion rot = Quaternion.Euler(0f, pole.YawDegrees, 0f);
                Vector3 headBase = pole.BasePosition + rot * new Vector3(3.6f, 5.75f, 0f);
                Vector3 faceZ = rot * new Vector3(0f, 0f, 0.28f);
                Vector3 lampScale = Vector3.one * 0.62f;

                Vector3 redCenter = headBase + new Vector3(0f, +0.52f, 0f);
                RedA = Matrix4x4.TRS(redCenter + faceZ, rot, lampScale);
                RedB = Matrix4x4.TRS(redCenter - faceZ, rot, lampScale);

                YellowA = Matrix4x4.TRS(headBase + faceZ, rot, lampScale);
                YellowB = Matrix4x4.TRS(headBase - faceZ, rot, lampScale);

                Vector3 greenCenter = headBase + new Vector3(0f, -0.52f, 0f);
                GreenA = Matrix4x4.TRS(greenCenter + faceZ, rot, lampScale);
                GreenB = Matrix4x4.TRS(greenCenter - faceZ, rot, lampScale);

                Vector3 pedBase = pole.BasePosition + rot * new Vector3(0f, 2.8f, -0.22f);
                Vector3 pedFaceZ = rot * new Vector3(0f, 0f, 0.18f);
                Vector3 pedScale = Vector3.one * 0.42f;
                PedA = Matrix4x4.TRS(pedBase + pedFaceZ, rot, pedScale);
                PedB = Matrix4x4.TRS(pedBase - pedFaceZ, rot, pedScale);
            }
        }

        private readonly CyberCityAssetCatalog _catalog;
        private readonly ComputeShader _cullCompute;
        private readonly Shader _gpuInstancedShader;
        private readonly int _clearKernel = -1;
        private readonly int _cullInstancesKernel = -1;
        private readonly int _cullPedestriansKernel = -1;

        private readonly List<GpuBuildingBucket> _buildingBuckets = new List<GpuBuildingBucket>(8);
        private readonly GpuVehicleBucket[] _vehicleBuckets = new GpuVehicleBucket[4];
        private readonly List<Material> _ownedMaterials = new List<Material>(32);

        private NativeArray<GpuPedestrianInstance> _pedCpuBuffer;
        private GraphicsBuffer _pedInstanceBuffer;
        private GraphicsBuffer _pedVisibleBuffer;
        private Material _pedGpuMaterial;
        private MaterialPropertyBlock _pedMpb;
        private int _pedArgIndex = -1;
        private readonly Vector4[] _vatClipBaseParams;

        private GraphicsBuffer _argsBuffer;
        private readonly uint[] _argsCpuTemplate = new uint[MaxIndirectCommands * CyberCityGpuLayout.IndirectArgsUintsPerCommand];
        private int _totalArgCommands;
        private bool _argsDirty = true;

        private readonly Plane[] _frustumPlanes = new Plane[6];
        private readonly Vector4[] _frustumPlaneVecs = new Vector4[6];
        private readonly int[] _vehCounts = new int[4];
        private readonly Bounds _hugeWorldBounds = new Bounds(Vector3.zero, new Vector3(3600f, 2400f, 3600f));

        // Precomputed traffic light poles (compact emissive lamps)
        private readonly PrecomputedPole[] _poles;
        private readonly TrafficIntersectionComponent[] _intersectionStateById;
        private readonly List<Matrix4x4> _sigRed = new List<Matrix4x4>(128);
        private readonly List<Matrix4x4> _sigYellow = new List<Matrix4x4>(128);
        private readonly List<Matrix4x4> _sigGreen = new List<Matrix4x4>(128);
        private readonly List<Matrix4x4> _pedWalk = new List<Matrix4x4>(128);
        private readonly List<Matrix4x4> _pedStop = new List<Matrix4x4>(128);
        private readonly Matrix4x4[] _lampBatch = new Matrix4x4[MaxBatchSize];
        private readonly Bounds _cityLampBounds;

        private Camera _cachedMainCam;
        private bool _released;

        public bool IsGpuDrivenActive { get; private set; }
        public int TotalBuildingInstances { get; private set; }
        public int BuildingBucketCount => _buildingBuckets.Count;
        public int IndirectDrawCallCount { get; private set; }
        public int LastFarFieldVehicleDrawCount { get; private set; }
        public int LastPedestrianDrawCount { get; private set; }
        public int LastSignalLampDrawCount { get; private set; }
        public GraphicsBuffer DebugIndirectArgsBuffer => _argsBuffer;

        public CyberCityInstancedRenderer(CyberCityAssetCatalog catalog, CyberCityLayoutSpec layout)
        {
            _catalog = catalog;

            // Precompute traffic light poles
            int poleCount = layout.TrafficPoles.Count;
            _poles = new PrecomputedPole[poleCount];
            int maxIntId = Mathf.Max(25, layout.Intersections.Count);
            Vector3 lampMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 lampMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            for (int i = 0; i < poleCount; i++)
            {
                var p = layout.TrafficPoles[i];
                _poles[i] = new PrecomputedPole(p);
                if (p.IntersectionId > maxIntId) maxIntId = p.IntersectionId;
                lampMin = Vector3.Min(lampMin, p.BasePosition);
                lampMax = Vector3.Max(lampMax, p.BasePosition + new Vector3(0f, 8f, 0f));
            }
            _intersectionStateById = new TrafficIntersectionComponent[maxIntId + 8];
            _cityLampBounds = poleCount > 0
                ? new Bounds((lampMin + lampMax) * 0.5f, (lampMax - lampMin) + new Vector3(24f, 16f, 24f))
                : new Bounds(Vector3.zero, new Vector3(600f, 400f, 600f));

            // Pre-cache VAT clip parameters
            if (_catalog.PedestrianVatConfig != null && _catalog.PedestrianVatConfig.Clips != null && _catalog.PedestrianVatConfig.Clips.Length > 0)
            {
                var clips = _catalog.PedestrianVatConfig.Clips;
                _vatClipBaseParams = new Vector4[clips.Length];
                for (int i = 0; i < clips.Length; i++)
                {
                    _vatClipBaseParams[i] = new Vector4(clips[i].startFrame, Mathf.Max(1, clips[i].frameCount), 0f, clips[i].looping ? 1f : 0f);
                }
            }
            else
            {
                _vatClipBaseParams = new[] { new Vector4(0f, 1f, 0f, 1f) };
            }

            // Initialize GPU-Driven Compute + Indirect Arguments pipeline when supported
            _cullCompute = _catalog.GpuCullCompute;
            _gpuInstancedShader = _catalog.GpuInstancedShader != null
                ? _catalog.GpuInstancedShader
                : Shader.Find("CyberCity/GpuInstancedLit");

            bool canUseGpu = SystemInfo.supportsComputeShaders
                             && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null
                             && _cullCompute != null
                             && _gpuInstancedShader != null
                             && _gpuInstancedShader.isSupported;

            if (canUseGpu)
            {
                try
                {
                    _clearKernel = _cullCompute.FindKernel(CyberCityGpuLayout.GpuCullKernelClear);
                    _cullInstancesKernel = _cullCompute.FindKernel(CyberCityGpuLayout.GpuCullKernelInstances);
                    _cullPedestriansKernel = _cullCompute.FindKernel(CyberCityGpuLayout.GpuCullKernelPedestrians);

                    // Combined Target.IndirectArguments | Target.Structured with stride 4 (uint)
                    // works identically as RWStructuredBuffer<uint> in Vulkan/GLSL compute and as IndirectArgs!
                    _argsBuffer = new GraphicsBuffer(
                        GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Structured,
                        MaxIndirectCommands * CyberCityGpuLayout.IndirectArgsUintsPerCommand,
                        sizeof(uint));

                    InitVehicleBuckets();
                    InitPedestrianBucket();
                    IsGpuDrivenActive = true;
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[CyberCityInstancedRenderer] Failed to initialize GPU-driven pipeline: {ex.Message}");
                    IsGpuDrivenActive = false;
                    Release();
                    _released = false;
                }
            }
        }

        private void InitVehicleBuckets()
        {
            for (int vIdx = 0; vIdx < 4; vIdx++)
            {
                Mesh mesh = vIdx < _catalog.VehicleLod1Meshes.Length ? _catalog.VehicleLod1Meshes[vIdx] : null;
                var bodyMat = vIdx < _catalog.VehicleBodyMaterials.Length ? _catalog.VehicleBodyMaterials[vIdx] : null;
                if (mesh == null || bodyMat == null) continue;

                Material[] srcMats = { bodyMat, _catalog.VehicleTrimMaterial, _catalog.VehicleHeadlightMaterial, _catalog.VehicleTaillightMaterial };
                int subCount = Mathf.Min(mesh.subMeshCount, srcMats.Length);
                if (subCount <= 0 || _totalArgCommands + subCount > MaxIndirectCommands) continue;

                int argBase = _totalArgCommands;
                for (int sm = 0; sm < subCount; sm++)
                {
                    CyberCityGpuLayout.WriteSubMeshIndirectArgs(_argsCpuTemplate, argBase + sm, mesh, sm);
                }
                _totalArgCommands += subCount;
                _argsDirty = true;

                var instBuf = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxVehiclesPerVariant, CyberCityGpuLayout.GpuInstanceStride);
                var visBuf = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxVehiclesPerVariant, sizeof(uint));
                var mpb = new MaterialPropertyBlock();
                mpb.SetBuffer(GpuInstancesId, instBuf);
                mpb.SetBuffer(VisibleIndicesId, visBuf);

                var gpuMats = new Material[subCount];
                for (int sm = 0; sm < subCount; sm++)
                {
                    gpuMats[sm] = CreateGpuLitMaterial(srcMats[sm], useInstanceTint: sm == 0);
                }

                Bounds mb = mesh.bounds;
                _vehicleBuckets[vIdx] = new GpuVehicleBucket
                {
                    Mesh = mesh,
                    GpuMaterials = gpuMats,
                    SubMeshCount = subCount,
                    ArgBaseIndex = argBase,
                    LocalSphereCenter = mb.center,
                    LocalSphereRadius = Mathf.Max(2.5f, mb.extents.magnitude),
                    CpuBuffer = new NativeArray<GpuInstanceData>(MaxVehiclesPerVariant, Allocator.Persistent),
                    InstanceBuffer = instBuf,
                    VisibleIndexBuffer = visBuf,
                    Mpb = mpb,
                };
            }
        }

        private void InitPedestrianBucket()
        {
            if (_catalog.PedestrianVatMesh == null || _catalog.PedestrianVatMaterial == null || _catalog.PedestrianVatConfig == null)
                return;
            if (_totalArgCommands + 1 > MaxIndirectCommands)
                return;

            _pedArgIndex = _totalArgCommands++;
            CyberCityGpuLayout.WriteSubMeshIndirectArgs(_argsCpuTemplate, _pedArgIndex, _catalog.PedestrianVatMesh, 0);
            _argsDirty = true;

            _pedCpuBuffer = new NativeArray<GpuPedestrianInstance>(MaxPedestrians, Allocator.Persistent);
            _pedInstanceBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxPedestrians, CyberCityGpuLayout.GpuPedestrianStride);
            _pedVisibleBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxPedestrians, sizeof(uint));

            _pedGpuMaterial = new Material(_catalog.PedestrianVatMaterial)
            {
                name = "PedestrianVatMat_GpuIndirect"
            };
            _pedGpuMaterial.EnableKeyword("_CYBERCITY_GPU_INDIRECT");
            _catalog.PedestrianVatConfig.ApplyToMaterial(_pedGpuMaterial);
            _ownedMaterials.Add(_pedGpuMaterial);

            _pedMpb = new MaterialPropertyBlock();
            _pedMpb.SetBuffer(GpuPedestriansId, _pedInstanceBuffer);
            _pedMpb.SetBuffer(VisibleIndicesId, _pedVisibleBuffer);
        }

        /// <summary>
        /// Extracts all static building meshes/transforms under CyberCityEnvironment/Buildings once,
        /// uploads them into persistent GPU GraphicsBuffers, and disables those GameObjects so CPU
        /// rendering submission becomes O(1) RenderMeshIndirect calls per building variant.
        /// </summary>
        public void RegisterBuildingsFromHierarchy(Transform buildingsRoot)
        {
            if (!IsGpuDrivenActive || buildingsRoot == null) return;

            var groups = new Dictionary<Mesh, List<MeshRenderer>>();
            var renderers = buildingsRoot.GetComponentsInChildren<MeshRenderer>(false);
            int total = 0;

            for (int i = 0; i < renderers.Length; i++)
            {
                var mr = renderers[i];
                var mf = mr.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                if (!groups.TryGetValue(mf.sharedMesh, out var list))
                {
                    list = new List<MeshRenderer>(32);
                    groups.Add(mf.sharedMesh, list);
                }
                list.Add(mr);
                total++;
            }

            foreach (var kv in groups)
            {
                Mesh mesh = kv.Key;
                List<MeshRenderer> list = kv.Value;
                int count = list.Count;
                if (count == 0) continue;

                var srcMats = list[0].sharedMaterials;
                int subCount = Mathf.Min(mesh.subMeshCount, srcMats.Length);
                if (subCount <= 0 || _totalArgCommands + subCount > MaxIndirectCommands) continue;

                int argBase = _totalArgCommands;
                for (int sm = 0; sm < subCount; sm++)
                {
                    CyberCityGpuLayout.WriteSubMeshIndirectArgs(_argsCpuTemplate, argBase + sm, mesh, sm);
                }
                _totalArgCommands += subCount;
                _argsDirty = true;

                var data = new GpuInstanceData[count];
                for (int i = 0; i < count; i++)
                {
                    var mr = list[i];
                    Bounds b = mr.bounds;
                    data[i] = new GpuInstanceData
                    {
                        ObjectToWorld = (float4x4)mr.localToWorldMatrix,
                        ColorTint = new float4(1f, 1f, 1f, 1f),
                        BoundsSphere = new float4(b.center.x, b.center.y, b.center.z, b.extents.magnitude),
                    };
                }

                var instBuf = new GraphicsBuffer(GraphicsBuffer.Target.Structured, count, CyberCityGpuLayout.GpuInstanceStride);
                instBuf.SetData(data);
                var visBuf = new GraphicsBuffer(GraphicsBuffer.Target.Structured, count, sizeof(uint));

                var mpb = new MaterialPropertyBlock();
                mpb.SetBuffer(GpuInstancesId, instBuf);
                mpb.SetBuffer(VisibleIndicesId, visBuf);

                var gpuMats = new Material[subCount];
                for (int sm = 0; sm < subCount; sm++)
                {
                    gpuMats[sm] = CreateGpuLitMaterial(srcMats[sm], useInstanceTint: false);
                }

                _buildingBuckets.Add(new GpuBuildingBucket
                {
                    Mesh = mesh,
                    GpuMaterials = gpuMats,
                    SubMeshCount = subCount,
                    InstanceCount = count,
                    ArgBaseIndex = argBase,
                    InstanceBuffer = instBuf,
                    VisibleIndexBuffer = visBuf,
                    Mpb = mpb,
                });
            }

            TotalBuildingInstances = total;
            if (_buildingBuckets.Count > 0)
            {
                // Disable static building GameObjects now that they live in persistent GPU buffers!
                buildingsRoot.gameObject.SetActive(false);
            }
        }

        private Material CreateGpuLitMaterial(Material src, bool useInstanceTint)
        {
            var mat = new Material(_gpuInstancedShader)
            {
                name = (src != null ? src.name : "CyberCityMat") + "_GpuIndirect"
            };
            mat.SetFloat(UsePerInstanceTintId, useInstanceTint ? 1f : 0f);

            if (src != null)
            {
                if (src.HasProperty(BaseMapId))
                {
                    mat.SetTexture(BaseMapId, src.GetTexture(BaseMapId));
                    mat.SetTextureScale(BaseMapId, src.GetTextureScale(BaseMapId));
                    mat.SetTextureOffset(BaseMapId, src.GetTextureOffset(BaseMapId));
                }
                if (src.HasProperty(BaseColorId)) mat.SetColor(BaseColorId, src.GetColor(BaseColorId));
                if (src.HasProperty(MetallicId)) mat.SetFloat(MetallicId, src.GetFloat(MetallicId));
                if (src.HasProperty(SmoothnessId)) mat.SetFloat(SmoothnessId, src.GetFloat(SmoothnessId));

                Texture bump = src.HasProperty(BumpMapId) ? src.GetTexture(BumpMapId) : null;
                if (bump != null && src.IsKeywordEnabled("_NORMALMAP"))
                {
                    mat.SetTexture(BumpMapId, bump);
                    mat.SetFloat(BumpScaleId, src.HasProperty(BumpScaleId) ? src.GetFloat(BumpScaleId) : 1f);
                    mat.EnableKeyword("_NORMALMAP");
                }
                else
                {
                    mat.DisableKeyword("_NORMALMAP");
                }

                Texture mg = src.HasProperty(MetallicGlossMapId) ? src.GetTexture(MetallicGlossMapId) : null;
                if (mg != null && src.IsKeywordEnabled("_METALLICSPECGLOSSMAP"))
                {
                    mat.SetTexture(MetallicGlossMapId, mg);
                    mat.EnableKeyword("_METALLICSPECGLOSSMAP");
                }
                else
                {
                    mat.DisableKeyword("_METALLICSPECGLOSSMAP");
                }

                Texture ao = src.HasProperty(OcclusionMapId) ? src.GetTexture(OcclusionMapId) : null;
                if (ao != null)
                {
                    mat.SetTexture(OcclusionMapId, ao);
                    mat.SetFloat(OcclusionStrengthId, src.HasProperty(OcclusionStrengthId) ? src.GetFloat(OcclusionStrengthId) : 1f);
                    mat.EnableKeyword("_OCCLUSIONMAP");
                }
                else
                {
                    mat.DisableKeyword("_OCCLUSIONMAP");
                }

                bool hasEmit = src.IsKeywordEnabled("_EMISSION")
                               || (src.HasProperty(EmissionColorId) && src.GetColor(EmissionColorId).maxColorComponent > 0.001f);
                if (hasEmit)
                {
                    if (src.HasProperty(EmissionMapId)) mat.SetTexture(EmissionMapId, src.GetTexture(EmissionMapId));
                    if (src.HasProperty(EmissionColorId)) mat.SetColor(EmissionColorId, src.GetColor(EmissionColorId));
                    mat.EnableKeyword("_EMISSION");
                }
                else
                {
                    mat.SetColor(EmissionColorId, Color.black);
                    mat.DisableKeyword("_EMISSION");
                }
            }

            _ownedMaterials.Add(mat);
            return mat;
        }

        public void RenderAll(EntityQuery vehicleQuery, EntityQuery pedestrianQuery, EntityQuery lightQuery)
        {
            var vehs = vehicleQuery.ToComponentDataArray<TrafficVehicleComponent>(Allocator.Temp);
            var lods = vehicleQuery.ToComponentDataArray<VehicleLodComponent>(Allocator.Temp);
            Camera cam = GetActiveCamera();
            Vector3 viewerPos = cam != null ? cam.transform.position : Vector3.zero;
            RenderAll(vehs, lods, pedestrianQuery, lightQuery, viewerPos, cam);
            vehs.Dispose();
            lods.Dispose();
        }

        public void RenderAll(
            NativeArray<TrafficVehicleComponent> vehs,
            NativeArray<VehicleLodComponent> lods,
            EntityQuery pedestrianQuery,
            EntityQuery lightQuery,
            Vector3 viewerPos,
            Camera renderCamera = null)
        {
            Camera cam = renderCamera != null ? renderCamera : GetActiveCamera();
            int farVehicles = UploadVehiclesToGpu(vehs, lods);
            LastFarFieldVehicleDrawCount = farVehicles;

            int pedCount = UploadPedestriansToGpu(pedestrianQuery);
            LastPedestrianDrawCount = pedCount;

            if (IsGpuDrivenActive && cam != null)
            {
                FlushIndirectArgsIfDirty();
                DispatchGpuCulling(cam);
                IndirectDrawCallCount = SubmitIndirectDraws();
            }
            else
            {
                IndirectDrawCallCount = 0;
            }

            RenderTrafficLights(lightQuery);
        }

        private Camera GetActiveCamera()
        {
            if (_cachedMainCam == null || !_cachedMainCam.isActiveAndEnabled)
            {
                _cachedMainCam = Camera.main;
            }
            return _cachedMainCam;
        }

        private void FlushIndirectArgsIfDirty()
        {
            if (!_argsDirty || _argsBuffer == null || _totalArgCommands == 0) return;
            _argsBuffer.SetData(_argsCpuTemplate, 0, 0, _totalArgCommands * CyberCityGpuLayout.IndirectArgsUintsPerCommand);
            _argsDirty = false;
        }

        private int UploadVehiclesToGpu(NativeArray<TrafficVehicleComponent> vehs, NativeArray<VehicleLodComponent> lods)
        {
            int totalFar = 0;
            Array.Clear(_vehCounts, 0, 4);
            float3 oneScale = new float3(1f, 1f, 1f);

            for (int i = 0; i < vehs.Length; i++)
            {
                if (lods[i].CurrentLod != VehicleLodMode.FarFieldStaticInstance) continue;
                totalFar++;

                if (!IsGpuDrivenActive) continue;
                int vIdx = Mathf.Clamp(vehs[i].VariantIndex, 0, 3);
                var bucket = _vehicleBuckets[vIdx];
                if (bucket == null) continue;
                int slot = _vehCounts[vIdx];
                if (slot >= MaxVehiclesPerVariant) continue;

                var v = vehs[i];
                float3 sphereCenter = v.Position + math.rotate(v.Rotation, bucket.LocalSphereCenter);
                bucket.CpuBuffer[slot] = new GpuInstanceData
                {
                    ObjectToWorld = float4x4.TRS(v.Position, v.Rotation, oneScale),
                    ColorTint = v.ColorTint,
                    BoundsSphere = new float4(sphereCenter.x, sphereCenter.y, sphereCenter.z, bucket.LocalSphereRadius),
                };
                _vehCounts[vIdx] = slot + 1;
            }

            if (IsGpuDrivenActive)
            {
                for (int vIdx = 0; vIdx < 4; vIdx++)
                {
                    var bucket = _vehicleBuckets[vIdx];
                    if (bucket == null) continue;
                    bucket.LastCount = _vehCounts[vIdx];
                    if (_vehCounts[vIdx] > 0)
                    {
                        bucket.InstanceBuffer.SetData(bucket.CpuBuffer, 0, 0, _vehCounts[vIdx]);
                    }
                }
            }

            return totalFar;
        }

        private int UploadPedestriansToGpu(EntityQuery pedestrianQuery)
        {
            var peds = pedestrianQuery.ToComponentDataArray<PedestrianCrowdComponent>(Allocator.Temp);
            int total = peds.Length;

            if (IsGpuDrivenActive && _pedInstanceBuffer != null && total > 0)
            {
                int writeCount = Mathf.Min(total, MaxPedestrians);
                int clipMax = _vatClipBaseParams.Length - 1;
                float3 oneScale = new float3(1f, 1f, 1f);
                float3 sphereOffset = new float3(0f, 0.9f, 0f);

                for (int i = 0; i < writeCount; i++)
                {
                    var p = peds[i];
                    int clipIdx = Mathf.Clamp(p.VatClipIndex, 0, clipMax);
                    Vector4 clipParam = _vatClipBaseParams[clipIdx];
                    clipParam.z = p.VatNormalizedTime;
                    float3 c = p.Position + sphereOffset;

                    _pedCpuBuffer[i] = new GpuPedestrianInstance
                    {
                        ObjectToWorld = float4x4.TRS(p.Position, p.Rotation, oneScale),
                        VatClipParams = clipParam,
                        ColorTint = p.ColorTint,
                        EmissiveTint = p.EmissiveTint,
                        BoundsSphere = new float4(c.x, c.y, c.z, 1.35f),
                    };
                }

                _pedInstanceBuffer.SetData(_pedCpuBuffer, 0, 0, writeCount);
            }

            peds.Dispose();
            return total;
        }

        private void DispatchGpuCulling(Camera cam)
        {
            // 1. Reset ALL indirect instance counts on GPU (zero CPU readbacks!)
            _cullCompute.SetInt(ArgCountId, _totalArgCommands);
            _cullCompute.SetBuffer(_clearKernel, ArgsBufferId, _argsBuffer);
            _cullCompute.Dispatch(_clearKernel, (_totalArgCommands + 63) / 64, 1, 1);

            // 2. Compute camera frustum planes once (zero-alloc)
            GeometryUtility.CalculateFrustumPlanes(cam, _frustumPlanes);
            for (int i = 0; i < 6; i++)
            {
                Vector3 n = _frustumPlanes[i].normal;
                _frustumPlaneVecs[i] = new Vector4(n.x, n.y, n.z, _frustumPlanes[i].distance);
            }
            Vector3 camPos = cam.transform.position;
            _cullCompute.SetVectorArray(FrustumPlanesId, _frustumPlaneVecs);
            _cullCompute.SetFloat(MinDrawDistId, 0f);

            // 3. GPU-cull static city buildings
            _cullCompute.SetVector(CameraPosAndMaxDistId, new Vector4(camPos.x, camPos.y, camPos.z, BuildingMaxDrawDist));
            _cullCompute.SetBuffer(_cullInstancesKernel, ArgsBufferId, _argsBuffer);
            for (int i = 0; i < _buildingBuckets.Count; i++)
            {
                var b = _buildingBuckets[i];
                if (b.InstanceCount == 0) continue;
                _cullCompute.SetInt(InstanceCountId, b.InstanceCount);
                _cullCompute.SetInt(VisibleOffsetId, 0);
                _cullCompute.SetInt(ArgsBaseIndexId, b.ArgBaseIndex);
                _cullCompute.SetInt(SubMeshCountId, b.SubMeshCount);
                _cullCompute.SetBuffer(_cullInstancesKernel, InstancesId, b.InstanceBuffer);
                _cullCompute.SetBuffer(_cullInstancesKernel, VisibleIndicesId, b.VisibleIndexBuffer);
                _cullCompute.Dispatch(_cullInstancesKernel, (b.InstanceCount + 63) / 64, 1, 1);
            }

            // 4. GPU-cull far-field traffic vehicles (per variant)
            _cullCompute.SetVector(CameraPosAndMaxDistId, new Vector4(camPos.x, camPos.y, camPos.z, VehicleMaxDrawDist));
            for (int vIdx = 0; vIdx < 4; vIdx++)
            {
                var vb = _vehicleBuckets[vIdx];
                if (vb == null || vb.LastCount == 0) continue;
                _cullCompute.SetInt(InstanceCountId, vb.LastCount);
                _cullCompute.SetInt(VisibleOffsetId, 0);
                _cullCompute.SetInt(ArgsBaseIndexId, vb.ArgBaseIndex);
                _cullCompute.SetInt(SubMeshCountId, vb.SubMeshCount);
                _cullCompute.SetBuffer(_cullInstancesKernel, InstancesId, vb.InstanceBuffer);
                _cullCompute.SetBuffer(_cullInstancesKernel, VisibleIndicesId, vb.VisibleIndexBuffer);
                _cullCompute.Dispatch(_cullInstancesKernel, (vb.LastCount + 63) / 64, 1, 1);
            }

            // 5. GPU-cull VAT pedestrians
            int pedCount = Mathf.Min(LastPedestrianDrawCount, MaxPedestrians);
            if (pedCount > 0 && _pedArgIndex >= 0 && _pedInstanceBuffer != null)
            {
                _cullCompute.SetVector(CameraPosAndMaxDistId, new Vector4(camPos.x, camPos.y, camPos.z, PedestrianMaxDrawDist));
                _cullCompute.SetInt(InstanceCountId, pedCount);
                _cullCompute.SetInt(VisibleOffsetId, 0);
                _cullCompute.SetInt(ArgsBaseIndexId, _pedArgIndex);
                _cullCompute.SetInt(SubMeshCountId, 1);
                _cullCompute.SetBuffer(_cullPedestriansKernel, ArgsBufferId, _argsBuffer);
                _cullCompute.SetBuffer(_cullPedestriansKernel, PedestriansId, _pedInstanceBuffer);
                _cullCompute.SetBuffer(_cullPedestriansKernel, VisibleIndicesId, _pedVisibleBuffer);
                _cullCompute.Dispatch(_cullPedestriansKernel, (pedCount + 63) / 64, 1, 1);
            }
        }

        private int SubmitIndirectDraws()
        {
            int draws = 0;

            // O(1) indirect draw calls per building bucket submesh
            for (int i = 0; i < _buildingBuckets.Count; i++)
            {
                var b = _buildingBuckets[i];
                for (int sm = 0; sm < b.SubMeshCount; sm++)
                {
                    var rp = new RenderParams(b.GpuMaterials[sm])
                    {
                        shadowCastingMode = ShadowCastingMode.Off,
                        receiveShadows = true,
                        matProps = b.Mpb,
                        worldBounds = _hugeWorldBounds,
                    };
                    Graphics.RenderMeshIndirect(rp, b.Mesh, _argsBuffer, 1, b.ArgBaseIndex + sm);
                    draws++;
                }
            }

            // O(1) indirect draw calls per far-field vehicle variant submesh
            for (int vIdx = 0; vIdx < 4; vIdx++)
            {
                var vb = _vehicleBuckets[vIdx];
                if (vb == null || vb.LastCount == 0) continue;
                for (int sm = 0; sm < vb.SubMeshCount; sm++)
                {
                    var rp = new RenderParams(vb.GpuMaterials[sm])
                    {
                        shadowCastingMode = ShadowCastingMode.Off,
                        receiveShadows = true,
                        matProps = vb.Mpb,
                        worldBounds = _hugeWorldBounds,
                    };
                    Graphics.RenderMeshIndirect(rp, vb.Mesh, _argsBuffer, 1, vb.ArgBaseIndex + sm);
                    draws++;
                }
            }

            // Single O(1) indirect draw call for the entire 1,200+ VAT pedestrian crowd!
            if (LastPedestrianDrawCount > 0 && _pedArgIndex >= 0 && _pedGpuMaterial != null)
            {
                var rp = new RenderParams(_pedGpuMaterial)
                {
                    shadowCastingMode = ShadowCastingMode.Off,
                    receiveShadows = true,
                    matProps = _pedMpb,
                    worldBounds = _hugeWorldBounds,
                };
                Graphics.RenderMeshIndirect(rp, _catalog.PedestrianVatMesh, _argsBuffer, 1, _pedArgIndex);
                draws++;
            }

            return draws;
        }

        private void RenderTrafficLights(EntityQuery lightQuery)
        {
            if (_catalog.TrafficLampMesh == null) return;

            _sigRed.Clear();
            _sigYellow.Clear();
            _sigGreen.Clear();
            _pedWalk.Clear();
            _pedStop.Clear();

            var lights = lightQuery.ToComponentDataArray<TrafficIntersectionComponent>(Allocator.Temp);
            for (int i = 0; i < lights.Length; i++)
            {
                int id = lights[i].IntersectionId;
                if (id >= 0 && id < _intersectionStateById.Length) _intersectionStateById[id] = lights[i];
            }
            lights.Dispose();

            for (int i = 0; i < _poles.Length; i++)
            {
                ref readonly var pole = ref _poles[i];
                if (pole.IntersectionId < 0 || pole.IntersectionId >= _intersectionStateById.Length) continue;
                var st = _intersectionStateById[pole.IntersectionId];

                SignalColor sig = pole.IsNorthSouthFace != 0 ? st.NsSignal : st.EwSignal;
                bool walk = pole.IsNorthSouthFace != 0 ? st.NsPedWalk != 0 : st.EwPedWalk != 0;

                if (sig == SignalColor.Red) { _sigRed.Add(pole.RedA); _sigRed.Add(pole.RedB); }
                else if (sig == SignalColor.Yellow) { _sigYellow.Add(pole.YellowA); _sigYellow.Add(pole.YellowB); }
                else { _sigGreen.Add(pole.GreenA); _sigGreen.Add(pole.GreenB); }

                if (walk) { _pedWalk.Add(pole.PedA); _pedWalk.Add(pole.PedB); }
                else { _pedStop.Add(pole.PedA); _pedStop.Add(pole.PedB); }
            }

            LastSignalLampDrawCount = _sigRed.Count + _sigYellow.Count + _sigGreen.Count + _pedWalk.Count + _pedStop.Count;

            DrawLampBatch(_sigRed, _catalog.SignalRedMat);
            DrawLampBatch(_sigYellow, _catalog.SignalYellowMat);
            DrawLampBatch(_sigGreen, _catalog.SignalGreenMat);
            DrawLampBatch(_pedWalk, _catalog.CrosswalkWalkMat);
            DrawLampBatch(_pedStop, _catalog.CrosswalkStopMat);
        }

        private void DrawLampBatch(List<Matrix4x4> list, Material mat)
        {
            if (mat == null || list.Count == 0) return;
            for (int start = 0; start < list.Count; start += MaxBatchSize)
            {
                int count = Mathf.Min(MaxBatchSize, list.Count - start);
                for (int k = 0; k < count; k++) _lampBatch[k] = list[start + k];
                var rp = new RenderParams(mat)
                {
                    shadowCastingMode = ShadowCastingMode.Off,
                    receiveShadows = false,
                    worldBounds = _cityLampBounds,
                };
                Graphics.RenderMeshInstanced(rp, _catalog.TrafficLampMesh, 0, _lampBatch, count);
            }
        }

        public void Release()
        {
            if (_released) return;
            _released = true;

            for (int i = 0; i < _buildingBuckets.Count; i++)
            {
                var b = _buildingBuckets[i];
                b.InstanceBuffer?.Release();
                b.InstanceBuffer = null;
                b.VisibleIndexBuffer?.Release();
                b.VisibleIndexBuffer = null;
            }
            _buildingBuckets.Clear();

            for (int i = 0; i < _vehicleBuckets.Length; i++)
            {
                var vb = _vehicleBuckets[i];
                if (vb == null) continue;
                if (vb.CpuBuffer.IsCreated) vb.CpuBuffer.Dispose();
                vb.InstanceBuffer?.Release();
                vb.InstanceBuffer = null;
                vb.VisibleIndexBuffer?.Release();
                vb.VisibleIndexBuffer = null;
                _vehicleBuckets[i] = null;
            }

            if (_pedCpuBuffer.IsCreated) _pedCpuBuffer.Dispose();
            _pedInstanceBuffer?.Release();
            _pedInstanceBuffer = null;
            _pedVisibleBuffer?.Release();
            _pedVisibleBuffer = null;

            _argsBuffer?.Release();
            _argsBuffer = null;

            for (int i = 0; i < _ownedMaterials.Count; i++)
            {
                if (_ownedMaterials[i] != null) UnityEngine.Object.Destroy(_ownedMaterials[i]);
            }
            _ownedMaterials.Clear();
            IsGpuDrivenActive = false;
        }
    }
}
