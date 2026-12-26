using System.IO;
using CyberCity.Core;
using CyberCity.Unity;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace AeroplaneChess.Tests.EditMode
{
    public sealed class CyberCityTests
    {
        [Test]
        public void VatConfig_MatchesBlenderJsonMetadata1To1()
        {
            string jsonPath = "Assets/VAT/Pedestrians/Pedestrian_VAT_Config.json";
            Assert.IsTrue(File.Exists(jsonPath), "Blender-exported Pedestrian_VAT_Config.json must exist");

            var cfg = Resources.Load<VatAnimationConfig>("CyberCity/PedestrianVatConfig");
            Assert.IsNotNull(cfg, "PedestrianVatConfig.asset must exist in Assets/Resources/CyberCity");

            var jsonCopy = ScriptableObject.CreateInstance<VatAnimationConfig>();
            try
            {
                jsonCopy.PopulateFromJson(File.ReadAllText(jsonPath));

                Assert.AreEqual(jsonCopy.MeshName, cfg.MeshName);
                Assert.AreEqual(jsonCopy.RigName, cfg.RigName);
                Assert.AreEqual(jsonCopy.VertexCount, cfg.VertexCount);
                Assert.AreEqual(jsonCopy.TextureWidth, cfg.TextureWidth);
                Assert.AreEqual(jsonCopy.TextureHeight, cfg.TextureHeight);
                Assert.AreEqual(jsonCopy.TotalFrames, cfg.TotalFrames);
                Assert.AreEqual(jsonCopy.Fps, cfg.Fps);
                Assert.Less(Vector3.Distance(jsonCopy.BoundsMin, cfg.BoundsMin), 1e-4f);
                Assert.Less(Vector3.Distance(jsonCopy.BoundsMax, cfg.BoundsMax), 1e-4f);

                Assert.GreaterOrEqual(cfg.Clips.Length, 3, "Expected Idle, Walk, Run clips");
                Assert.IsTrue(cfg.TryGetClip("Idle", out var idle, out _));
                Assert.IsTrue(cfg.TryGetClip("Walk", out var walk, out _));
                Assert.IsTrue(cfg.TryGetClip("Run", out var run, out _));
                Assert.AreEqual("Idle", idle.sourceActionName);
                Assert.AreEqual("Walk", walk.sourceActionName);
                Assert.AreEqual("Run", run.sourceActionName);
                Assert.AreEqual(cfg.TotalFrames, idle.frameCount + walk.frameCount + run.frameCount);
            }
            finally
            {
                Object.DestroyImmediate(jsonCopy);
            }
        }

        [Test]
        public void VatTextures_ReadableLinearUncompressedAndMatchRestPoseBounds()
        {
            var cfg = Resources.Load<VatAnimationConfig>("CyberCity/PedestrianVatConfig");
            Assert.IsNotNull(cfg);
            Assert.IsNotNull(cfg.PositionTexture, "Position EXR texture must be assigned");
            Assert.IsNotNull(cfg.NormalTexture, "Normal EXR texture must be assigned");
            Assert.IsNotNull(cfg.VatMesh, "Static VAT mesh must be assigned");

            Assert.AreEqual(cfg.TextureWidth, cfg.PositionTexture.width);
            Assert.AreEqual(cfg.TextureHeight, cfg.PositionTexture.height);
            Assert.AreEqual(cfg.TextureWidth, cfg.NormalTexture.width);
            Assert.AreEqual(cfg.TextureHeight, cfg.NormalTexture.height);

            // Check linear, uncompressed, readable TextureImporter settings
            foreach (string texPath in new[] { cfg.PositionTexturePath, cfg.NormalTexturePath })
            {
                var imp = AssetImporter.GetAtPath(texPath) as TextureImporter;
                Assert.IsNotNull(imp, $"Missing importer for {texPath}");
                Assert.IsFalse(imp.sRGBTexture, $"{texPath} must be linear (sRGB=false)");
                Assert.IsFalse(imp.mipmapEnabled, $"{texPath} must have mipmaps disabled");
                Assert.AreEqual(TextureImporterCompression.Uncompressed, imp.textureCompression);
                Assert.IsTrue(imp.isReadable, $"{texPath} must be readable for validation");
            }

            // Verify decoded heights sit cleanly within [BoundsMin.y, BoundsMax.y] ~ [0, 1.78m]
            float minY = float.MaxValue;
            float maxY = float.MinValue;
            for (int x = 0; x < cfg.PositionTexture.width; x++)
            {
                Color p = cfg.PositionTexture.GetPixel(x, 0);
                Vector3 decoded = cfg.DecodePosition(p);
                if (decoded.y < minY) minY = decoded.y;
                if (decoded.y > maxY) maxY = decoded.y;
            }
            Assert.Less(minY, 0.05f, $"Decoded feet should touch near Y=0 (got {minY})");
            Assert.Greater(maxY, 1.65f, $"Decoded head should reach ~1.78m (got {maxY})");
            Assert.Greater(cfg.VatMesh.uv2.Length, 0, "VAT mesh must carry UV2 (UV_VAT) vertex index lookup channel");
        }

        [Test]
        public void CyberCityAssets_ZeroErrorShadersAndInstancingEnabled()
        {
            var cat = Resources.Load<CyberCityAssetCatalog>("CyberCity/CyberCityAssetCatalog");
            Assert.IsNotNull(cat, "CyberCityAssetCatalog.asset must exist");
            Assert.IsNotNull(cat.CityEnvironmentPrefab, "CityEnvironmentPrefab missing");
            Assert.IsNotNull(cat.PedestrianVatMaterial, "PedestrianVatMaterial missing");
            Assert.AreEqual("CyberCity/PedestrianVAT", cat.PedestrianVatMaterial.shader.name);
            Assert.IsTrue(cat.PedestrianVatMaterial.enableInstancing, "PedestrianVatMaterial must enable GPU instancing");

            for (int i = 0; i < 4; i++)
            {
                Assert.IsNotNull(cat.VehicleLod0Meshes[i], $"Vehicle LOD0[{i}] missing");
                Assert.IsNotNull(cat.VehicleLod1Meshes[i], $"Vehicle LOD1[{i}] missing");
                Assert.Greater(cat.VehicleLod0Meshes[i].bounds.size.z, 3.8f, $"Vehicle LOD0[{i}] must be true meter scale facing +Z (got {cat.VehicleLod0Meshes[i].bounds.size})");
                Assert.Greater(cat.VehicleLod1Meshes[i].bounds.size.z, 3.8f, $"Vehicle LOD1[{i}] must be true meter scale facing +Z (got {cat.VehicleLod1Meshes[i].bounds.size})");
                Assert.IsNotNull(cat.VehicleBodyMaterials[i], $"VehicleBodyMat[{i}] missing");
                Assert.IsTrue(cat.VehicleBodyMaterials[i].enableInstancing);
            }

            // Guard against FBX 1/100 scale regressions in CyberCityEnvironment.prefab
            var bldg = cat.CityEnvironmentPrefab.transform.Find("Buildings/Skyscraper_TowerA");
            Assert.IsNotNull(bldg, "Skyscraper_TowerA missing from prefab");
            var bldgRend = bldg.GetComponentInChildren<MeshRenderer>();
            Assert.IsNotNull(bldgRend);
            Assert.Greater(bldgRend.bounds.size.y, 40f, $"Skyscraper_TowerA must be true meter height (got {bldgRend.bounds.size.y:F2}m)");

            var deck = cat.CityEnvironmentPrefab.transform.Find("ElevatedOverpasses/OverpassDeck_T1");
            Assert.IsNotNull(deck, "OverpassDeck_T1 missing from prefab");
            var deckRend = deck.GetComponentInChildren<MeshRenderer>();
            Assert.IsNotNull(deckRend);
            Assert.Greater(Mathf.Max(deckRend.bounds.size.x, deckRend.bounds.size.z), 15f, $"OverpassDeck_T1 must be true meter span (got {deckRend.bounds.size})");

            foreach (var r in cat.CityEnvironmentPrefab.GetComponentsInChildren<MeshRenderer>(true))
            {
                foreach (var mat in r.sharedMaterials)
                {
                    Assert.IsNotNull(mat, $"Null material on {r.name}");
                    Assert.IsNotNull(mat.shader, $"Null shader on {mat.name}");
                    Assert.IsFalse(mat.shader.name.Contains("Error"), $"Error shader on {mat.name}");
                }
            }
        }

        [Test]
        public void CyberCityLayout_OverpassesExistAboveAndBelowRingWithSafeClearance()
        {
            var layout = new CyberCityLayoutSpec();
            Assert.AreEqual(25, layout.Intersections.Count, "Expected 5x5 = 25 signalized intersections");
            Assert.GreaterOrEqual(layout.Buildings.Count, 40, "Expected dense cyberpunk skyline buildings");
            Assert.GreaterOrEqual(layout.OverpassLoops.Count, 4, "Expected 4 elevated overpass tiers");

            bool hasBelowBottom = false;
            bool hasAboveBottom = false;
            bool hasAboveTop = false;
            foreach (var loop in layout.OverpassLoops)
            {
                if (loop.ElevationY < -160f) hasBelowBottom = true;
                if (loop.ElevationY > -135f && loop.ElevationY < -90f) hasAboveBottom = true;
                if (loop.ElevationY > 180f) hasAboveTop = true;
            }
            Assert.IsTrue(hasBelowBottom, "Must include an underpass viaduct below the ring bottom (~-148m)");
            Assert.IsTrue(hasAboveBottom, "Must include an overhead skyway above the bottom race track");
            Assert.IsTrue(hasAboveTop, "Must include a high-altitude crown expressway above the ring top (~+168m)");

            // Verify every overpass deck segment stays safely clear of the race track, loops, forks, and ramps!
            foreach (var seg in layout.OverpassSegments)
            {
                Assert.IsTrue(layout.Clearance.IsSegmentClear(seg.Start, seg.End, 8f, 3f),
                    $"Overpass Tier {seg.Tier} segment {seg.Start}->{seg.End} intruded on race track clearance!");
            }

            // Verify ZERO buildings intersect ANY track/loop/fork/ramp sample!
            foreach (var b in layout.Buildings)
            {
                float baseH = b.Variant switch
                {
                    BuildingVariant.SkyscraperTowerA => 100f,
                    BuildingVariant.ArcologyB => 110f,
                    BuildingVariant.MegablockC => 55f,
                    _ => 130f,
                };
                float baseW = b.Variant switch
                {
                    BuildingVariant.SkyscraperTowerA => 24f,
                    BuildingVariant.ArcologyB => 28f,
                    BuildingVariant.MegablockC => 32f,
                    _ => 22f,
                };
                float worldW = baseW * b.Scale.x;
                float worldH = baseH * b.Scale.y;
                var box = new Bounds(b.BasePosition + Vector3.up * (worldH * 0.5f), new Vector3(worldW, worldH, worldW));
                Assert.IsTrue(layout.Clearance.IsBoxClear(box, 6f),
                    $"Building {b.Variant} at {b.BasePosition} (W={worldW:F1}, H={worldH:F1}) clips the race track!");
            }
        }

        [Test]
        public void EcsTrafficLightSystem_CyclesOrthogonalPhasesDeterministically()
        {
            using var world = new World("TestTrafficLights");
            var em = world.EntityManager;
            var sys = world.GetOrCreateSystem<TrafficLightScheduleSystem>();

            var cfgE = em.CreateEntity(typeof(CitySimulationConfig));
            em.SetComponentData(cfgE, new CitySimulationConfig { DeltaTimeOverride = 13.0f, RunMode = 0 });

            var e = em.CreateEntity(typeof(TrafficIntersectionComponent));
            em.SetComponentData(e, new TrafficIntersectionComponent
            {
                IntersectionId = 0,
                CycleTimer = 0f,
                GreenDuration = 12f,
                YellowDuration = 2.5f,
                AllRedDuration = 1.5f,
            });

            // t = 13.0s -> NsYellow
            sys.Update(world.Unmanaged);
            world.Unmanaged.ResolveSystemStateRef(sys).Dependency.Complete();
            var s1 = em.GetComponentData<TrafficIntersectionComponent>(e);
            Assert.AreEqual(TrafficLightPhase.NsYellow, s1.CurrentPhase);
            Assert.AreEqual(SignalColor.Yellow, s1.NsSignal);
            Assert.AreEqual(SignalColor.Red, s1.EwSignal);
            Assert.AreEqual(0, s1.NsPedWalk);

            // Advance another 4.0s -> t = 17.0s -> EwGreen + EwPedWalk=1
            em.SetComponentData(cfgE, new CitySimulationConfig { DeltaTimeOverride = 4.0f, RunMode = 0 });
            sys.Update(world.Unmanaged);
            world.Unmanaged.ResolveSystemStateRef(sys).Dependency.Complete();
            var s2 = em.GetComponentData<TrafficIntersectionComponent>(e);
            Assert.AreEqual(TrafficLightPhase.EwGreen, s2.CurrentPhase);
            Assert.AreEqual(SignalColor.Red, s2.NsSignal);
            Assert.AreEqual(SignalColor.Green, s2.EwSignal);
            Assert.AreEqual(1, s2.EwPedWalk);
        }

        [Test]
        public void EcsTrafficVehicleSystem_StopsAtRedQueuesWithoutOverlapAndGoesOnGreen()
        {
            using var world = new World("TestTrafficVehicles");
            var em = world.EntityManager;
            var vehSys = world.GetOrCreateSystem<TrafficVehicleSimulationSystem>();

            var layout = new CyberCityLayoutSpec();
            var graph = CyberCityGraphBuilder.BuildGraphBlob(layout);
            try
            {
                var ge = em.CreateEntity(typeof(CityGraphSingleton));
                em.SetComponentData(ge, new CityGraphSingleton { Graph = graph });
                var ce = em.CreateEntity(typeof(CitySimulationConfig));
                em.SetComponentData(ce, new CitySimulationConfig { DeltaTimeOverride = 0.05f, RunMode = 0 });

                // Pick a ground NS lane entering a known intersection
                int laneIdx = 0;
                var lane = graph.Value.Lanes[laneIdx];
                Assert.AreEqual(0, lane.IsOverpass);
                int targetInt = lane.TargetIntersectionId;

                var le = em.CreateEntity(typeof(TrafficIntersectionComponent));
                em.SetComponentData(le, new TrafficIntersectionComponent
                {
                    IntersectionId = targetInt,
                    NsSignal = SignalColor.Red,
                    EwSignal = SignalColor.Green,
                    NsPedWalk = 0,
                    EwPedWalk = 1,
                });

                // Place leader approaching red stop line and follower right behind it
                var vLead = em.CreateEntity(typeof(TrafficVehicleComponent), typeof(VehicleLodComponent));
                var vFollow = em.CreateEntity(typeof(TrafficVehicleComponent), typeof(VehicleLodComponent));
                float startLead = math.max(5f, lane.Length - 28f);
                em.SetComponentData(vLead, new TrafficVehicleComponent
                {
                    VehicleId = 1, LaneIndex = laneIdx, DistanceAlongLane = startLead,
                    Speed = 10f, DesiredSpeed = 15f, MaxAccel = 3.5f, ComfortDecel = 5.0f, Length = 4.6f,
                });
                em.SetComponentData(vLead, new VehicleLodComponent { CurrentLod = VehicleLodMode.FarFieldStaticInstance, PhysicsPoolSlot = -1 });

                em.SetComponentData(vFollow, new TrafficVehicleComponent
                {
                    VehicleId = 2, LaneIndex = laneIdx, DistanceAlongLane = startLead - 10f,
                    Speed = 10f, DesiredSpeed = 15f, MaxAccel = 3.5f, ComfortDecel = 5.0f, Length = 4.6f,
                });
                em.SetComponentData(vFollow, new VehicleLodComponent { CurrentLod = VehicleLodMode.FarFieldStaticInstance, PhysicsPoolSlot = -1 });

                for (int i = 0; i < 80; i++)
                {
                    vehSys.Update(world.Unmanaged);
                    world.Unmanaged.ResolveSystemStateRef(vehSys).Dependency.Complete();
                }

                var leadState = em.GetComponentData<TrafficVehicleComponent>(vLead);
                var followState = em.GetComponentData<TrafficVehicleComponent>(vFollow);
                Assert.Less(leadState.Speed, 0.5f, "Leader must stop at red light");
                Assert.Less(followState.Speed, 0.5f, "Follower must queue behind stopped leader");
                float gap = leadState.DistanceAlongLane - followState.DistanceAlongLane - 4.6f;
                Assert.Greater(gap, 2.0f, $"Follower overlapped leader! gap={gap:F2}m");

                // Switch NS to Green -> vehicles must accelerate forward cleanly!
                em.SetComponentData(le, new TrafficIntersectionComponent
                {
                    IntersectionId = targetInt,
                    NsSignal = SignalColor.Green,
                    EwSignal = SignalColor.Red,
                    NsPedWalk = 1,
                    EwPedWalk = 0,
                });
                for (int i = 0; i < 40; i++)
                {
                    vehSys.Update(world.Unmanaged);
                    world.Unmanaged.ResolveSystemStateRef(vehSys).Dependency.Complete();
                }
                var leadGo = em.GetComponentData<TrafficVehicleComponent>(vLead);
                Assert.Greater(leadGo.Speed, 4.0f, "Leader must accelerate when signal turns Green");
            }
            finally
            {
                graph.Dispose();
            }
        }

        [Test]
        public void EcsVehicleLod_PromotesAndDemotesWithHysteresis()
        {
            const float enterR = 55f;
            const float exitR = 70f;

            Assert.AreEqual(VehicleLodMode.FarFieldStaticInstance,
                VehicleLodRules.EvaluateNextMode(VehicleLodMode.FarFieldStaticInstance, 60f, enterR, exitR));
            Assert.AreEqual(VehicleLodMode.NearFieldPhysics,
                VehicleLodRules.EvaluateNextMode(VehicleLodMode.FarFieldStaticInstance, 52f, enterR, exitR));
            // Inside hysteresis deadband [55, 70], stay NearFieldPhysics (no popping!)
            Assert.AreEqual(VehicleLodMode.NearFieldPhysics,
                VehicleLodRules.EvaluateNextMode(VehicleLodMode.NearFieldPhysics, 63f, enterR, exitR));
            Assert.AreEqual(VehicleLodMode.FarFieldStaticInstance,
                VehicleLodRules.EvaluateNextMode(VehicleLodMode.NearFieldPhysics, 71f, enterR, exitR));
        }

        [Test]
        public void EcsPedestrianVatSystem_SwitchesIdleAtRedAndWalkRunAtGreen()
        {
            using var world = new World("TestPedVat");
            var em = world.EntityManager;
            var pedSys = world.GetOrCreateSystem<PedestrianVatCrowdSystem>();

            var layout = new CyberCityLayoutSpec();
            var graph = CyberCityGraphBuilder.BuildGraphBlob(layout);
            try
            {
                var ge = em.CreateEntity(typeof(CityGraphSingleton));
                em.SetComponentData(ge, new CityGraphSingleton { Graph = graph });
                var ce = em.CreateEntity(typeof(CitySimulationConfig));
                em.SetComponentData(ce, new CitySimulationConfig { DeltaTimeOverride = 0.2f, RunMode = 0 });

                // Find an NS crosswalk edge
                int cwIdx = -1;
                for (int i = 0; i < graph.Value.Sidewalks.Length; i++)
                {
                    if (graph.Value.Sidewalks[i].IsCrosswalk != 0 && graph.Value.Sidewalks[i].IsNorthSouthCrosswalk != 0)
                    {
                        cwIdx = i;
                        break;
                    }
                }
                Assert.GreaterOrEqual(cwIdx, 0);
                int intId = graph.Value.Sidewalks[cwIdx].IntersectionId;

                var le = em.CreateEntity(typeof(TrafficIntersectionComponent));
                em.SetComponentData(le, new TrafficIntersectionComponent
                {
                    IntersectionId = intId, NsPedWalk = 0, EwPedWalk = 1,
                });

                var pe = em.CreateEntity(typeof(PedestrianCrowdComponent));
                em.SetComponentData(pe, new PedestrianCrowdComponent
                {
                    PedestrianId = 3, EdgeIndex = cwIdx, DistanceAlongEdge = 0.4f, MoveSpeed = 1.6f, AnimSpeedScale = 1f,
                });

                pedSys.Update(world.Unmanaged);
                world.Unmanaged.ResolveSystemStateRef(pedSys).Dependency.Complete();
                var redState = em.GetComponentData<PedestrianCrowdComponent>(pe);
                Assert.AreEqual(PedestrianState.WaitingAtCrosswalk, redState.State);
                Assert.AreEqual(0, redState.VatClipIndex, "Pedestrian waiting at Red must switch VAT clip to Idle (0)");

                // Turn pedestrian walk signal Green -> should cross with Run (clip 2 for id%3==0)
                em.SetComponentData(le, new TrafficIntersectionComponent
                {
                    IntersectionId = intId, NsPedWalk = 1, EwPedWalk = 0,
                });
                pedSys.Update(world.Unmanaged);
                world.Unmanaged.ResolveSystemStateRef(pedSys).Dependency.Complete();
                var greenState = em.GetComponentData<PedestrianCrowdComponent>(pe);
                Assert.AreEqual(PedestrianState.CrossingCrosswalk, greenState.State);
                Assert.AreEqual(2, greenState.VatClipIndex, "Pedestrian crossing on Green should switch VAT clip to Run/Walk");
                Assert.Greater(greenState.DistanceAlongEdge, redState.DistanceAlongEdge);
            }
            finally
            {
                graph.Dispose();
            }
        }

        [Test]
        public void GpuDrivenPipeline_ComputeShaderIndirectArgsAndShadersValid()
        {
            // 1. Verify blittable struct sizes match HLSL std430 layout 1:1
            Assert.AreEqual(96, System.Runtime.InteropServices.Marshal.SizeOf<GpuInstanceData>(), "GpuInstanceData must be 96 bytes (16-byte aligned)");
            Assert.AreEqual(128, System.Runtime.InteropServices.Marshal.SizeOf<GpuPedestrianInstance>(), "GpuPedestrianInstance must be 128 bytes (16-byte aligned)");
            Assert.AreEqual(20, CyberCityGpuLayout.IndirectArgsStride, "IndirectDrawIndexedArgs stride must be 5 * sizeof(uint) = 20 bytes");

            // 2. Verify catalog wires compute shader and GPU instanced URP shader cleanly
            var cat = Resources.Load<CyberCityAssetCatalog>("CyberCity/CyberCityAssetCatalog");
            Assert.IsNotNull(cat, "CyberCityAssetCatalog missing");
            Assert.IsNotNull(cat.GpuCullCompute, "GpuCullCompute must be wired on CyberCityAssetCatalog");
            Assert.IsNotNull(cat.GpuInstancedShader, "GpuInstancedShader must be wired on CyberCityAssetCatalog");

            // 3. Verify compute kernels exist (use live FindKernel when compute is active, source pragma check on Null -nographics)
            if (SystemInfo.supportsComputeShaders && SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                Assert.IsTrue(cat.GpuCullCompute.HasKernel(CyberCityGpuLayout.GpuCullKernelClear));
                Assert.IsTrue(cat.GpuCullCompute.HasKernel(CyberCityGpuLayout.GpuCullKernelInstances));
                Assert.IsTrue(cat.GpuCullCompute.HasKernel(CyberCityGpuLayout.GpuCullKernelPedestrians));
                Assert.GreaterOrEqual(cat.GpuCullCompute.FindKernel(CyberCityGpuLayout.GpuCullKernelClear), 0);
                Assert.GreaterOrEqual(cat.GpuCullCompute.FindKernel(CyberCityGpuLayout.GpuCullKernelInstances), 0);
                Assert.GreaterOrEqual(cat.GpuCullCompute.FindKernel(CyberCityGpuLayout.GpuCullKernelPedestrians), 0);
            }
            else
            {
                string computePath = AssetDatabase.GetAssetPath(cat.GpuCullCompute);
                Assert.IsTrue(File.Exists(computePath), $"Compute shader file missing at {computePath}");
                string src = File.ReadAllText(computePath);
                Assert.IsTrue(src.Contains($"#pragma kernel {CyberCityGpuLayout.GpuCullKernelClear}"));
                Assert.IsTrue(src.Contains($"#pragma kernel {CyberCityGpuLayout.GpuCullKernelInstances}"));
                Assert.IsTrue(src.Contains($"#pragma kernel {CyberCityGpuLayout.GpuCullKernelPedestrians}"));
            }

            // 4. Verify zero-error GPU-driven shaders
            Assert.AreEqual("CyberCity/GpuInstancedLit", cat.GpuInstancedShader.name);
            Assert.IsFalse(ShaderUtil.ShaderHasError(cat.GpuInstancedShader), "CyberCity/GpuInstancedLit has shader compile errors!");
            Assert.IsNotNull(cat.PedestrianVatMaterial?.shader);
            Assert.IsFalse(ShaderUtil.ShaderHasError(cat.PedestrianVatMaterial.shader), "CyberCity/PedestrianVAT has shader compile errors!");
            Assert.AreNotEqual("Hidden/InternalErrorShader", cat.GpuInstancedShader.name);

            // 5. Verify indirect args template builder populates correct submesh command layout
            var mesh = cat.VehicleLod1Meshes[0];
            Assert.IsNotNull(mesh);
            var args = new uint[mesh.subMeshCount * CyberCityGpuLayout.IndirectArgsUintsPerCommand];
            for (int sm = 0; sm < mesh.subMeshCount; sm++)
            {
                CyberCityGpuLayout.WriteSubMeshIndirectArgs(args, sm, mesh, sm);
                int o = sm * CyberCityGpuLayout.IndirectArgsUintsPerCommand;
                Assert.AreEqual(mesh.GetIndexCount(sm), args[o + 0]);
                Assert.AreEqual(0u, args[o + 1]);
                Assert.AreEqual(mesh.GetIndexStart(sm), args[o + 2]);
                Assert.AreEqual(mesh.GetBaseVertex(sm), args[o + 3]);
                Assert.AreEqual(0u, args[o + 4]);
            }
        }
    }
}
