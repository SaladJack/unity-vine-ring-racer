using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace CyberCity.Core
{
    public struct LaneVehicleEntry
    {
        public int VehicleId;
        public float DistanceAlongLane;
        public float Speed;
        public float Length;
    }

    public struct IntersectionSignalState
    {
        public SignalColor NsSignal;
        public SignalColor EwSignal;
        public byte NsPedWalk;
        public byte EwPedWalk;
    }

    /// <summary>
    /// Burst-compiled UE5 CitySample-style ECS Traffic Simulation System:
    /// - Builds per-lane occupancy index
    /// - Enforces Red/Yellow stop-line braking at signalized intersections
    /// - Enforces IDM-inspired car-following spacing so vehicles queue cleanly without overlap
    /// - Updates far-field vehicle world transforms and viewer distance for near-field physics LOD
    /// </summary>
    [BurstCompile]
    [UpdateAfter(typeof(TrafficLightScheduleSystem))]
    public partial struct TrafficVehicleSimulationSystem : ISystem
    {
        private EntityQuery _lightQuery;
        private EntityQuery _vehicleQuery;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<CityGraphSingleton>();
            state.RequireForUpdate<TrafficVehicleComponent>();
            _lightQuery = state.GetEntityQuery(ComponentType.ReadOnly<TrafficIntersectionComponent>());
            _vehicleQuery = state.GetEntityQuery(ComponentType.ReadOnly<TrafficVehicleComponent>());
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var graph = SystemAPI.GetSingleton<CityGraphSingleton>().Graph;
            if (!graph.IsCreated) return;

            float dt = SystemAPI.Time.DeltaTime;
            float3 viewerPos = float3.zero;
            if (SystemAPI.TryGetSingleton<CitySimulationConfig>(out var cfg))
            {
                if (cfg.RunMode != 0) return;
                if (cfg.DeltaTimeOverride > 0f) dt = cfg.DeltaTimeOverride;
                viewerPos = cfg.ViewerPosition;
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

            int vehCount = math.max(1, _vehicleQuery.CalculateEntityCount());
            var laneMap = new NativeParallelMultiHashMap<int, LaneVehicleEntry>(vehCount * 2, Allocator.TempJob);
            var vehArr = _vehicleQuery.ToComponentDataArray<TrafficVehicleComponent>(Allocator.Temp);
            for (int i = 0; i < vehArr.Length; i++)
            {
                var v = vehArr[i];
                laneMap.Add(v.LaneIndex, new LaneVehicleEntry
                {
                    VehicleId = v.VehicleId,
                    DistanceAlongLane = v.DistanceAlongLane,
                    Speed = v.Speed,
                    Length = v.Length,
                });
            }
            vehArr.Dispose();

            var job = new TrafficVehicleStepJob
            {
                Graph = graph,
                Signals = signals,
                LaneMap = laneMap,
                DeltaTime = dt,
                ViewerPosition = viewerPos,
            };

            job.Run();
            signals.Dispose();
            laneMap.Dispose();
        }
    }

    [BurstCompile]
    public partial struct TrafficVehicleStepJob : IJobEntity
    {
        [ReadOnly] public BlobAssetReference<CityGraphBlob> Graph;
        [ReadOnly] public NativeArray<IntersectionSignalState> Signals;
        [ReadOnly] public NativeParallelMultiHashMap<int, LaneVehicleEntry> LaneMap;
        public float DeltaTime;
        public float3 ViewerPosition;

        public void Execute(ref TrafficVehicleComponent veh, ref VehicleLodComponent lod)
        {
            ref var lanes = ref Graph.Value.Lanes;
            if (lanes.Length == 0) return;

            int laneIdx = math.clamp(veh.LaneIndex, 0, lanes.Length - 1);
            var lane = lanes[laneIdx];

            // Compute viewer distance for hybrid near-field physics LOD
            lod.DistanceToViewer = math.distance(veh.Position, ViewerPosition);

            // Near-field physics vehicles are integrated by Rigidbody; only update signal/leader hints!
            bool isPhysicsDriven = lod.CurrentLod == VehicleLodMode.NearFieldPhysics;

            const float stopLineMargin = 14.0f; // Stop cleanly before zebra crosswalks
            const float minGap = 3.2f;
            const float timeHeadway = 1.15f;

            float desiredSpeed = math.min(veh.DesiredSpeed, lane.SpeedLimit);
            float accel = veh.MaxAccel;
            float comfortDecel = veh.ComfortDecel;
            float maxBrake = comfortDecel * 2.8f;

            // 1. Check traffic light at target intersection
            bool stopForLight = false;
            float stopAccel = accel;
            if (lane.IsOverpass == 0 && lane.TargetIntersectionId >= 0 && lane.TargetIntersectionId < Signals.Length)
            {
                var sig = Signals[lane.TargetIntersectionId];
                SignalColor activeColor = lane.IsNorthSouth != 0 ? sig.NsSignal : sig.EwSignal;
                float stopLineDist = math.max(2f, lane.Length - stopLineMargin);
                float distToLine = stopLineDist - veh.DistanceAlongLane;

                if (activeColor != SignalColor.Green && distToLine >= -1.2f && distToLine < 34f)
                {
                    if (distToLine <= 0.6f)
                    {
                        stopForLight = true;
                        stopAccel = -maxBrake;
                    }
                    else
                    {
                        float stoppingDist = (veh.Speed * veh.Speed) / math.max(1f, 2f * comfortDecel);
                        // Stop on red, or on yellow if comfortably able to stop
                        if (activeColor == SignalColor.Red || stoppingDist <= distToLine + 2.5f)
                        {
                            stopForLight = true;
                            float desiredGap = math.max(0.25f, distToLine);
                            float vApproach = math.sqrt(math.max(0f, 2f * comfortDecel * desiredGap));
                            stopAccel = math.clamp((vApproach - veh.Speed) / math.max(0.05f, DeltaTime), -maxBrake, accel);
                            if (distToLine < 2.2f && veh.Speed < 2.0f)
                            {
                                stopAccel = -maxBrake;
                            }
                        }
                    }
                }
            }

            // 2. IDM car-following: find nearest leader ahead in same lane (and immediate next lane if near end)
            float bestGap = float.MaxValue;
            float leaderSpeed = desiredSpeed;

            if (LaneMap.TryGetFirstValue(laneIdx, out var entry, out var it))
            {
                do
                {
                    if (entry.VehicleId == veh.VehicleId) continue;
                    float gap = entry.DistanceAlongLane - veh.DistanceAlongLane - (veh.Length * 0.5f + entry.Length * 0.5f);
                    if (gap > -1.0f && gap < bestGap)
                    {
                        bestGap = gap;
                        leaderSpeed = entry.Speed;
                    }
                } while (LaneMap.TryGetNextValue(out entry, ref it));
            }

            // Also peek into next lane if within 22m of end
            float distToEnd = lane.Length - veh.DistanceAlongLane;
            if (distToEnd < 22f && lane.NextLaneCount > 0 && lane.NextLane0 >= 0)
            {
                if (LaneMap.TryGetFirstValue(lane.NextLane0, out var nEntry, out var nIt))
                {
                    do
                    {
                        if (nEntry.VehicleId == veh.VehicleId) continue;
                        float gap = distToEnd + nEntry.DistanceAlongLane - (veh.Length * 0.5f + nEntry.Length * 0.5f);
                        if (gap > -0.5f && gap < bestGap)
                        {
                            bestGap = gap;
                            leaderSpeed = nEntry.Speed;
                        }
                    } while (LaneMap.TryGetNextValue(out nEntry, ref nIt));
                }
            }

            // IDM free-flow acceleration
            float ratio = veh.Speed / math.max(0.5f, desiredSpeed);
            float idmAccel = accel * (1f - ratio * ratio * ratio * ratio);

            bool yielding = false;
            if (bestGap < 45f)
            {
                float s = math.max(0.15f, bestGap);
                float dv = veh.Speed - leaderSpeed;
                float sStar = minGap + math.max(0f, veh.Speed * timeHeadway + (veh.Speed * dv) / (2f * math.sqrt(accel * comfortDecel)));
                float followAccel = accel * (1f - ratio * ratio * ratio * ratio - (sStar / s) * (sStar / s));
                if (bestGap < minGap + 0.8f)
                {
                    followAccel = math.min(followAccel, -maxBrake);
                }
                if (followAccel < idmAccel - 0.5f || bestGap < minGap + 2.0f)
                {
                    yielding = true;
                }
                idmAccel = math.min(idmAccel, followAccel);
            }

            float finalAccel = stopForLight ? math.min(idmAccel, stopAccel) : idmAccel;
            finalAccel = math.clamp(finalAccel, -maxBrake, accel);

            veh.IsStoppedForLight = (byte)(stopForLight ? 1 : 0);
            veh.IsYieldingToLeader = (byte)(yielding ? 1 : 0);

            if (isPhysicsDriven)
            {
                return;
            }

            veh.Speed = math.clamp(veh.Speed + finalAccel * DeltaTime, 0f, desiredSpeed);
            // Snap tiny creep to zero when holding at red/queue
            if ((stopForLight || yielding) && veh.Speed < 0.15f && finalAccel < 0f)
            {
                veh.Speed = 0f;
            }

            float newDist = veh.DistanceAlongLane + veh.Speed * DeltaTime;
            if (newDist >= lane.Length)
            {
                newDist -= lane.Length;
                if (lane.NextLaneCount > 0)
                {
                    int chooseSecond = lane.NextLaneCount > 1 && (((veh.VehicleId * 31) + laneIdx) % 4 == 0) ? 1 : 0;
                    int nextIdx = chooseSecond == 1 ? lane.NextLane1 : lane.NextLane0;
                    if (nextIdx >= 0 && nextIdx < lanes.Length)
                    {
                        laneIdx = nextIdx;
                        lane = lanes[laneIdx];
                    }
                }
                newDist = math.clamp(newDist, 0f, math.max(0.1f, lane.Length - 0.01f));
            }

            veh.LaneIndex = laneIdx;
            veh.DistanceAlongLane = newDist;
            float t = math.saturate(newDist / math.max(0.1f, lane.Length));
            veh.Position = math.lerp(lane.StartPos, lane.EndPos, t);
            veh.Velocity = lane.Tangent * veh.Speed;
            veh.Rotation = quaternion.LookRotationSafe(lane.Tangent, math.up());
        }
    }
}
