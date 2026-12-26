using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace CyberCity.Core
{
    /// <summary>
    /// Burst-compiled ECS VAT Crowd Simulation System:
    /// - Pedestrians walk along city sidewalks (VAT clip 1 = Walk)
    /// - Hold at curb on Red crosswalk signals (VAT clip 0 = Idle)
    /// - Cross crosswalks on Green walk signals (VAT clip 1 = Walk or clip 2 = Run)
    /// - Advances normalized VAT clip playback time strictly on CPU/ECS with zero GameObjects or SkinnedMeshRenderers.
    /// </summary>
    [BurstCompile]
    [UpdateAfter(typeof(TrafficLightScheduleSystem))]
    public partial struct PedestrianVatCrowdSystem : ISystem
    {
        private EntityQuery _lightQuery;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<CityGraphSingleton>();
            state.RequireForUpdate<PedestrianCrowdComponent>();
            _lightQuery = state.GetEntityQuery(ComponentType.ReadOnly<TrafficIntersectionComponent>());
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var graph = SystemAPI.GetSingleton<CityGraphSingleton>().Graph;
            if (!graph.IsCreated) return;

            float dt = SystemAPI.Time.DeltaTime;
            if (SystemAPI.TryGetSingleton<CitySimulationConfig>(out var cfg))
            {
                if (cfg.RunMode != 0) return;
                if (cfg.DeltaTimeOverride > 0f) dt = cfg.DeltaTimeOverride;
            }
            dt = math.clamp(dt, 0.001f, 0.1f);

            int numInts = math.max(1, graph.Value.Intersections.Length);
            var signals = new NativeArray<IntersectionSignalState>(numInts, Allocator.TempJob);
            var lightArr = _lightQuery.ToComponentDataArray<TrafficIntersectionComponent>(Allocator.Temp);
            for (int i = 0; i < lightArr.Length; i++)
            {
                var l = lightArr[i];
                if (l.IntersectionId >= 0 && l.IntersectionId < numInts)
                {
                    signals[l.IntersectionId] = new IntersectionSignalState
                    {
                        NsSignal = l.NsSignal,
                        EwSignal = l.EwSignal,
                        NsPedWalk = l.NsPedWalk,
                        EwPedWalk = l.EwPedWalk,
                    };
                }
            }
            lightArr.Dispose();

            var job = new PedestrianStepJob
            {
                Graph = graph,
                Signals = signals,
                DeltaTime = dt,
            };

            job.Run();
            signals.Dispose();
        }
    }

    [BurstCompile]
    public partial struct PedestrianStepJob : IJobEntity
    {
        [ReadOnly] public BlobAssetReference<CityGraphBlob> Graph;
        [ReadOnly] public NativeArray<IntersectionSignalState> Signals;
        public float DeltaTime;

        public void Execute(ref PedestrianCrowdComponent ped)
        {
            ref var edges = ref Graph.Value.Sidewalks;
            if (edges.Length == 0) return;

            int edgeIdx = math.clamp(ped.EdgeIndex, 0, edges.Length - 1);
            var edge = edges[edgeIdx];

            // Check crosswalk signal if waiting at curb (first 1.6m of crosswalk edge)
            bool waiting = false;
            if (edge.IsCrosswalk != 0 && ped.DistanceAlongEdge < 1.6f &&
                edge.IntersectionId >= 0 && edge.IntersectionId < Signals.Length)
            {
                var sig = Signals[edge.IntersectionId];
                byte canWalk = edge.IsNorthSouthCrosswalk != 0 ? sig.NsPedWalk : sig.EwPedWalk;
                if (canWalk == 0)
                {
                    waiting = true;
                }
            }

            if (waiting)
            {
                ped.State = PedestrianState.WaitingAtCrosswalk;
                ped.VatClipIndex = 0; // Idle
                ped.VatNormalizedTime = math.frac(ped.VatNormalizedTime + DeltaTime * 0.55f);
            }
            else
            {
                bool isCrossing = edge.IsCrosswalk != 0;
                bool isBriskRunner = isCrossing && ((ped.PedestrianId % 3) == 0);
                float speedMult = isBriskRunner ? 1.85f : (isCrossing ? 1.25f : 1.0f);
                float speed = ped.MoveSpeed * speedMult;

                ped.State = isCrossing ? PedestrianState.CrossingCrosswalk : PedestrianState.Walking;
                ped.VatClipIndex = isBriskRunner ? 2 : 1; // 2=Run, 1=Walk
                float animRate = (isBriskRunner ? 1.25f : 0.92f) * ped.AnimSpeedScale;
                ped.VatNormalizedTime = math.frac(ped.VatNormalizedTime + DeltaTime * animRate);

                float newDist = ped.DistanceAlongEdge + speed * DeltaTime;
                if (newDist >= edge.Length)
                {
                    newDist = 0f;
                    if (edge.NextEdgeCount > 0)
                    {
                        int chooseSecond = edge.NextEdgeCount > 1 && (((ped.PedestrianId * 17) + edgeIdx) % 2 == 1) ? 1 : 0;
                        int nextIdx = chooseSecond == 1 ? edge.NextEdge1 : edge.NextEdge0;
                        if (nextIdx >= 0 && nextIdx < edges.Length)
                        {
                            edgeIdx = nextIdx;
                            edge = edges[edgeIdx];
                        }
                    }
                }
                ped.EdgeIndex = edgeIdx;
                ped.DistanceAlongEdge = newDist;
            }

            float3 right = math.normalize(math.cross(math.up(), edge.Tangent));
            float t = math.saturate(ped.DistanceAlongEdge / math.max(0.1f, edge.Length));
            ped.Position = math.lerp(edge.StartPos, edge.EndPos, t) + right * ped.LateralOffset;
            ped.Rotation = quaternion.LookRotationSafe(edge.Tangent, math.up());
        }
    }
}
