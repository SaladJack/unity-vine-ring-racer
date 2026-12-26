using CyberCity.Core;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace CyberCity.Unity
{
    /// <summary>
    /// Scene-level bridge running the UE5 CitySample-style ECS Traffic & VAT Crowd simulation
    /// inside a dedicated Unity ECS World ("CyberCityWorld"):
    /// - Instantiates static Blender Cyberpunk City & multi-level overpasses (above & below the vine ring)
    /// - Populates 25 signalized intersections, 520 vehicles (ground + 4 overpass tiers), 1,200 VAT pedestrians
    /// - Drives near-field physics pool promotion/demotion with hysteresis radii
    /// - Drives zero-GC GPU instanced rendering for far-field vehicles, VAT pedestrians, and traffic light lamps
    /// </summary>
    public sealed class CyberCitySimulationBridge : MonoBehaviour
    {
        [Header("Population Settings")]
        [SerializeField] private int _groundVehicleCount = 280;
        [SerializeField] private int _overpassVehicleCount = 240;
        [SerializeField] private int _pedestrianCount = 1200;

        [Header("Hybrid Traffic LOD Settings")]
        [SerializeField] private float _nearEnterRadius = 56f;
        [SerializeField] private float _nearExitRadius = 70f;
        [SerializeField] private int _maxNearPhysicsVehicles = 24;

        public World EcsWorld { get; private set; }
        public CyberCityLayoutSpec Layout { get; private set; }
        public CyberCityAssetCatalog Catalog { get; private set; }
        public NearFieldTrafficPhysicsPool PhysicsPool { get; private set; }
        public CyberCityInstancedRenderer InstancedRenderer { get; private set; }

        public int ActiveIntersectionCount => _initialized ? _lightQuery.CalculateEntityCount() : 0;
        public int ActiveVehicleCount => _initialized ? _vehicleQuery.CalculateEntityCount() : 0;
        public int ActivePedestrianCount => _initialized ? _pedestrianQuery.CalculateEntityCount() : 0;
        public int NearFieldPhysicsCount => PhysicsPool != null ? PhysicsPool.ActivePhysicsCount : 0;
        public int FarFieldInstancedCount => InstancedRenderer != null ? InstancedRenderer.LastFarFieldVehicleDrawCount : 0;
        public int RenderedVatPedestrianCount => InstancedRenderer != null ? InstancedRenderer.LastPedestrianDrawCount : 0;
        public bool IsGpuDrivenActive => InstancedRenderer != null && InstancedRenderer.IsGpuDrivenActive;
        public int IndirectDrawCallCount => InstancedRenderer != null ? InstancedRenderer.IndirectDrawCallCount : 0;
        public int GpuBuildingInstanceCount => InstancedRenderer != null ? InstancedRenderer.TotalBuildingInstances : 0;
        public bool IsInitialized => _initialized;

        private EntityManager _em;
        private Entity _configEntity;
        private Entity _graphEntity;
        private BlobAssetReference<CityGraphBlob> _graphBlob;
        private EntityQuery _lightQuery;
        private EntityQuery _vehicleQuery;
        private EntityQuery _pedestrianQuery;

        private SystemHandle _lightSys;
        private SystemHandle _vehSys;
        private SystemHandle _pedSys;
        private GameObject _cityEnvInstance;
        private bool _initialized;

        private Transform _viewerOverride;
        private Camera _cachedMainCamera;

        public void SetViewerOverride(Transform viewer) => _viewerOverride = viewer;

        private void Start()
        {
            InitializeCity();
        }

        public void InitializeCity()
        {
            if (_initialized) return;

            Catalog = Resources.Load<CyberCityAssetCatalog>("CyberCity/CyberCityAssetCatalog");
            if (Catalog == null)
            {
                Debug.LogError("[CyberCitySimulationBridge] Missing Resources/CyberCity/CyberCityAssetCatalog!");
                return;
            }

            Layout = new CyberCityLayoutSpec();

            // Configure dedicated physics layer isolation (CyberTrafficLayer=11 vs CyberCityStaticLayer=12)
            // Keep race TrackLayer(8)/RacerLayer(9)/WallLayer(10) cleanly separated from city traffic!
            Physics.IgnoreLayerCollision(CyberPhysicsVehicle.CyberTrafficLayer, 8, true);
            Physics.IgnoreLayerCollision(CyberPhysicsVehicle.CyberTrafficLayer, 9, true);
            Physics.IgnoreLayerCollision(CyberPhysicsVehicle.CyberTrafficLayer, 10, true);
            Physics.IgnoreLayerCollision(CyberPhysicsVehicle.CyberCityStaticLayer, 8, true);
            Physics.IgnoreLayerCollision(CyberPhysicsVehicle.CyberCityStaticLayer, 9, true);
            Physics.IgnoreLayerCollision(CyberPhysicsVehicle.CyberCityStaticLayer, 10, true);

            // Instantiate static cyberpunk metropolis & elevated overpasses prefab
            if (Catalog.CityEnvironmentPrefab != null)
            {
                _cityEnvInstance = Instantiate(Catalog.CityEnvironmentPrefab, transform, false);
                _cityEnvInstance.name = "CyberCityEnvironment_Static";
            }

            // Create dedicated Unity ECS World for clean multi-scene & test isolation
            EcsWorld = new World("CyberCityWorld");
            _em = EcsWorld.EntityManager;
            _lightSys = EcsWorld.GetOrCreateSystem<TrafficLightScheduleSystem>();
            _vehSys = EcsWorld.GetOrCreateSystem<TrafficVehicleSimulationSystem>();
            _pedSys = EcsWorld.GetOrCreateSystem<PedestrianVatCrowdSystem>();

            _graphBlob = CyberCityGraphBuilder.BuildGraphBlob(Layout);
            _graphEntity = _em.CreateEntity(typeof(CityGraphSingleton));
            _em.SetComponentData(_graphEntity, new CityGraphSingleton { Graph = _graphBlob });

            Vector3 viewerPos = GetViewerPosition();
            _configEntity = _em.CreateEntity(typeof(CitySimulationConfig));
            _em.SetComponentData(_configEntity, new CitySimulationConfig
            {
                ViewerPosition = viewerPos,
                NearEnterRadius = _nearEnterRadius,
                NearExitRadius = _nearExitRadius,
                MaxNearPhysicsVehicles = _maxNearPhysicsVehicles,
                DeltaTimeOverride = 0f,
                RunMode = 0,
            });

            _lightQuery = _em.CreateEntityQuery(ComponentType.ReadOnly<TrafficIntersectionComponent>());
            _vehicleQuery = _em.CreateEntityQuery(
                ComponentType.ReadWrite<TrafficVehicleComponent>(),
                ComponentType.ReadWrite<VehicleLodComponent>());
            _pedestrianQuery = _em.CreateEntityQuery(ComponentType.ReadWrite<PedestrianCrowdComponent>());

            SpawnIntersections();
            SpawnVehicles();
            SpawnPedestrians();

            PhysicsPool = new NearFieldTrafficPhysicsPool(transform, Catalog, _maxNearPhysicsVehicles);
            InstancedRenderer = new CyberCityInstancedRenderer(Catalog, Layout);
            if (_cityEnvInstance != null)
            {
                Transform bldgRoot = _cityEnvInstance.transform.Find("Buildings");
                if (bldgRoot != null)
                {
                    InstancedRenderer.RegisterBuildingsFromHierarchy(bldgRoot);
                }
            }

            _initialized = true;
            // Perform one initial step & LOD sync immediately so frame 0 renders populated city
            StepSimulation(0.016f, submitRendering: Camera.allCamerasCount > 0);
        }

        private void SpawnIntersections()
        {
            ref var ints = ref _graphBlob.Value.Intersections;
            for (int i = 0; i < ints.Length; i++)
            {
                var bi = ints[i];
                var e = _em.CreateEntity(typeof(TrafficIntersectionComponent));
                TrafficLightScheduleSystem.EvaluatePhase(
                    bi.InitialPhaseOffset, 12f, 2.5f, 1.5f,
                    out float wrapped, out var phase, out var nsSig, out var ewSig, out byte nsWalk, out byte ewWalk);
                _em.SetComponentData(e, new TrafficIntersectionComponent
                {
                    IntersectionId = bi.IntersectionId,
                    CenterPos = bi.CenterPos,
                    CycleTimer = wrapped,
                    GreenDuration = 12f,
                    YellowDuration = 2.5f,
                    AllRedDuration = 1.5f,
                    CurrentPhase = phase,
                    NsSignal = nsSig,
                    EwSignal = ewSig,
                    NsPedWalk = nsWalk,
                    EwPedWalk = ewWalk,
                });
            }
        }

        private void SpawnVehicles()
        {
            ref var lanes = ref _graphBlob.Value.Lanes;
            var groundLanes = new System.Collections.Generic.List<int>();
            var overpassLanes = new System.Collections.Generic.List<int>();
            for (int i = 0; i < lanes.Length; i++)
            {
                if (lanes[i].IsOverpass != 0) overpassLanes.Add(i);
                else groundLanes.Add(i);
            }

            var rng = new System.Random(133742);
            Color[] bodyPalette =
            {
                new Color(0.16f, 0.78f, 0.98f), // Electric Cyan
                new Color(0.95f, 0.22f, 0.62f), // Neon Magenta
                new Color(1.00f, 0.76f, 0.14f), // Cyber Taxi Gold
                new Color(0.18f, 0.92f, 0.56f), // Emerald Tech
                new Color(0.84f, 0.88f, 0.96f), // Chrome Silver
                new Color(0.28f, 0.34f, 0.52f), // Slate Metallic
                new Color(0.96f, 0.36f, 0.18f), // Sunset Orange
                new Color(0.68f, 0.28f, 0.98f), // Plasma Violet
            };

            int vehId = 0;
            SpawnVehicleBatch(groundLanes, _groundVehicleCount, false, rng, bodyPalette, ref vehId);
            SpawnVehicleBatch(overpassLanes, _overpassVehicleCount, true, rng, bodyPalette, ref vehId);
        }

        private void SpawnVehicleBatch(
            System.Collections.Generic.List<int> pool,
            int count,
            bool overpass,
            System.Random rng,
            Color[] bodyPalette,
            ref int vehId)
        {
            if (pool.Count == 0) return;
            ref var lanes = ref _graphBlob.Value.Lanes;
            for (int i = 0; i < count; i++)
            {
                int laneIdx = pool[i % pool.Count];
                var lane = lanes[laneIdx];
                int slotOnLane = i / pool.Count;
                int totalOnLane = Mathf.Max(1, (count + pool.Count - 1) / pool.Count);
                float dist = ((slotOnLane + 0.5f) / totalOnLane) * Mathf.Max(10f, lane.Length - 18f);

                byte variant = (byte)rng.Next(0, 4);
                float length = variant == 2 ? 7.2f : variant == 1 ? 5.4f : 4.6f;
                Color tint = variant == 3 ? bodyPalette[2] : bodyPalette[rng.Next(bodyPalette.Length)];

                float t = math.saturate(dist / math.max(0.1f, lane.Length));
                float3 pos = math.lerp(lane.StartPos, lane.EndPos, t);
                float desSpeed = overpass ? (20f + (float)rng.NextDouble() * 9f) : (12f + (float)rng.NextDouble() * 4.5f);

                var e = _em.CreateEntity(typeof(TrafficVehicleComponent), typeof(VehicleLodComponent));
                _em.SetComponentData(e, new TrafficVehicleComponent
                {
                    VehicleId = vehId++,
                    VariantIndex = variant,
                    LaneIndex = laneIdx,
                    DistanceAlongLane = dist,
                    Speed = desSpeed * 0.7f,
                    DesiredSpeed = desSpeed,
                    MaxAccel = 3.8f,
                    ComfortDecel = 4.6f,
                    Length = length,
                    Position = pos,
                    Rotation = quaternion.LookRotationSafe(lane.Tangent, math.up()),
                    Velocity = lane.Tangent * (desSpeed * 0.7f),
                    ColorTint = new float4(tint.r, tint.g, tint.b, 1f),
                });
                _em.SetComponentData(e, new VehicleLodComponent
                {
                    CurrentLod = VehicleLodMode.FarFieldStaticInstance,
                    PhysicsPoolSlot = -1,
                    DistanceToViewer = 999f,
                    NearEnterRadius = _nearEnterRadius,
                    NearExitRadius = _nearExitRadius,
                });
            }
        }

        private void SpawnPedestrians()
        {
            ref var edges = ref _graphBlob.Value.Sidewalks;
            if (edges.Length == 0) return;

            var rng = new System.Random(900123);
            Color[] jacketPalette =
            {
                new Color(0.88f, 0.20f, 0.48f),
                new Color(0.14f, 0.80f, 0.96f),
                new Color(0.96f, 0.68f, 0.16f),
                new Color(0.24f, 0.88f, 0.56f),
                new Color(0.68f, 0.30f, 0.96f),
                new Color(0.82f, 0.86f, 0.94f),
                new Color(0.32f, 0.38f, 0.52f),
            };
            Color[] neonPalette =
            {
                new Color(0.12f, 0.95f, 1.0f),
                new Color(1.0f, 0.20f, 0.78f),
                new Color(1.0f, 0.76f, 0.18f),
                new Color(0.22f, 1.0f, 0.62f),
            };

            for (int i = 0; i < _pedestrianCount; i++)
            {
                int edgeIdx = i % edges.Length;
                var edge = edges[edgeIdx];
                float dist = (float)rng.NextDouble() * Mathf.Max(0.5f, edge.Length - 0.5f);
                float lat = (float)(rng.NextDouble() * 2.0 - 1.0) * 1.15f;
                float3 right = math.normalize(math.cross(math.up(), edge.Tangent));
                float t = math.saturate(dist / math.max(0.1f, edge.Length));
                float3 pos = math.lerp(edge.StartPos, edge.EndPos, t) + right * lat;

                Color j = jacketPalette[rng.Next(jacketPalette.Length)];
                Color em = neonPalette[rng.Next(neonPalette.Length)];

                var e = _em.CreateEntity(typeof(PedestrianCrowdComponent));
                _em.SetComponentData(e, new PedestrianCrowdComponent
                {
                    PedestrianId = i,
                    EdgeIndex = edgeIdx,
                    DistanceAlongEdge = dist,
                    MoveSpeed = 1.45f + (float)rng.NextDouble() * 0.75f,
                    LateralOffset = lat,
                    Position = pos,
                    Rotation = quaternion.LookRotationSafe(edge.Tangent, math.up()),
                    State = edge.IsCrosswalk != 0 ? PedestrianState.CrossingCrosswalk : PedestrianState.Walking,
                    VatClipIndex = 1, // Walk
                    VatNormalizedTime = (float)rng.NextDouble(),
                    AnimSpeedScale = 0.85f + (float)rng.NextDouble() * 0.35f,
                    ColorTint = new float4(j.r, j.g, j.b, 1f),
                    EmissiveTint = new float4(em.r, em.g, em.b, 1f),
                });
            }
        }

        private Vector3 GetViewerPosition()
        {
            if (_viewerOverride != null) return _viewerOverride.position;
            if (_cachedMainCamera == null) _cachedMainCamera = Camera.main;
            return _cachedMainCamera != null ? _cachedMainCamera.transform.position : new Vector3(0f, CyberCityLayoutSpec.GroundY + 12f, 0f);
        }

        public void RenderInstancedNow()
        {
            if (!_initialized || InstancedRenderer == null) return;
            var vehs = _vehicleQuery.ToComponentDataArray<TrafficVehicleComponent>(Allocator.Temp);
            var lods = _vehicleQuery.ToComponentDataArray<VehicleLodComponent>(Allocator.Temp);
            InstancedRenderer.RenderAll(vehs, lods, _pedestrianQuery, _lightQuery, GetViewerPosition(), _cachedMainCamera);
            vehs.Dispose();
            lods.Dispose();
        }

        public void RenderInstancedNow(Camera targetCamera)
        {
            if (!_initialized || InstancedRenderer == null) return;
            var vehs = _vehicleQuery.ToComponentDataArray<TrafficVehicleComponent>(Allocator.Temp);
            var lods = _vehicleQuery.ToComponentDataArray<VehicleLodComponent>(Allocator.Temp);
            Vector3 viewerPos = targetCamera != null ? targetCamera.transform.position : GetViewerPosition();
            InstancedRenderer.RenderAll(vehs, lods, _pedestrianQuery, _lightQuery, viewerPos, targetCamera);
            vehs.Dispose();
            lods.Dispose();
        }

        public void StepSimulation(float dt, bool submitRendering = true)
        {
            if (!_initialized || EcsWorld == null || !EcsWorld.IsCreated) return;

            Vector3 viewerPos = GetViewerPosition();
            var cfg = _em.GetComponentData<CitySimulationConfig>(_configEntity);
            cfg.ViewerPosition = viewerPos;
            cfg.NearEnterRadius = _nearEnterRadius;
            cfg.NearExitRadius = _nearExitRadius;
            cfg.DeltaTimeOverride = Mathf.Clamp(dt, 0.001f, 0.1f);
            cfg.RunMode = 0;
            _em.SetComponentData(_configEntity, cfg);

            _lightSys.Update(EcsWorld.Unmanaged);
            _vehSys.Update(EcsWorld.Unmanaged);
            _pedSys.Update(EcsWorld.Unmanaged);
            EcsWorld.Unmanaged.ResolveSystemStateRef(_lightSys).Dependency.Complete();
            EcsWorld.Unmanaged.ResolveSystemStateRef(_vehSys).Dependency.Complete();
            EcsWorld.Unmanaged.ResolveSystemStateRef(_pedSys).Dependency.Complete();

            var entities = _vehicleQuery.ToEntityArray(Allocator.Temp);
            var vehs = _vehicleQuery.ToComponentDataArray<TrafficVehicleComponent>(Allocator.Temp);
            var lods = _vehicleQuery.ToComponentDataArray<VehicleLodComponent>(Allocator.Temp);

            PhysicsPool.SyncAndUpdateLod(_em, entities, vehs, lods, ref _graphBlob.Value, _nearEnterRadius, _nearExitRadius);
            if (submitRendering)
            {
                InstancedRenderer.RenderAll(vehs, lods, _pedestrianQuery, _lightQuery, viewerPos);
            }

            entities.Dispose();
            vehs.Dispose();
            lods.Dispose();
        }

        private void FixedUpdate()
        {
            if (!_initialized || PhysicsPool == null || !_graphBlob.IsCreated) return;
            PhysicsPool.StepPhysicsVehicles(_em, ref _graphBlob.Value, Time.fixedDeltaTime);
        }

        private void Update()
        {
            if (!_initialized) return;
            StepSimulation(Mathf.Min(Time.deltaTime, 0.05f), submitRendering: Camera.allCamerasCount > 0);
        }

        private void OnDestroy()
        {
            InstancedRenderer?.Release();
            InstancedRenderer = null;

            if (EcsWorld != null && EcsWorld.IsCreated)
            {
                if (_graphBlob.IsCreated) _graphBlob.Dispose();
                EcsWorld.Dispose();
                EcsWorld = null;
            }
            _initialized = false;
        }
    }
}
