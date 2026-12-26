using Unity.Entities;
using Unity.Mathematics;

namespace CyberCity.Core
{
    public enum TrafficLightPhase : byte
    {
        NsGreen = 0,
        NsYellow = 1,
        AllRedToEw = 2,
        EwGreen = 3,
        EwYellow = 4,
        AllRedToNs = 5,
    }

    public enum SignalColor : byte
    {
        Red = 0,
        Yellow = 1,
        Green = 2,
    }

    public enum VehicleLodMode : byte
    {
        FarFieldStaticInstance = 0,
        NearFieldPhysics = 1,
    }

    public enum PedestrianState : byte
    {
        Walking = 0,
        WaitingAtCrosswalk = 1,
        CrossingCrosswalk = 2,
    }

    public struct RoadLaneBlob
    {
        public int LaneId;
        public float3 StartPos;
        public float3 EndPos;
        public float3 Tangent;
        public float Length;
        public float SpeedLimit;
        public byte IsOverpass;
        public byte IsNorthSouth; // 1 = NS, 0 = EW
        public byte Tier;         // 0 = Ground, 1..4 = Overpass tiers
        public int TargetIntersectionId; // -1 if none / overpass
        public int NextLane0;
        public int NextLane1;
        public int NextLaneCount;
    }

    public struct SidewalkEdgeBlob
    {
        public int EdgeId;
        public float3 StartPos;
        public float3 EndPos;
        public float3 Tangent;
        public float Length;
        public byte IsCrosswalk;
        public byte IsNorthSouthCrosswalk; // 1 = crosses along NS (uses NsPedWalk), 0 = crosses along EW (uses EwPedWalk)
        public int IntersectionId;         // -1 if regular sidewalk
        public int NextEdge0;
        public int NextEdge1;
        public int NextEdgeCount;
    }

    public struct IntersectionBlob
    {
        public int IntersectionId;
        public float3 CenterPos;
        public float InitialPhaseOffset;
    }

    public struct CityGraphBlob
    {
        public BlobArray<RoadLaneBlob> Lanes;
        public BlobArray<SidewalkEdgeBlob> Sidewalks;
        public BlobArray<IntersectionBlob> Intersections;
    }

    public struct CityGraphSingleton : IComponentData
    {
        public BlobAssetReference<CityGraphBlob> Graph;
    }

    public struct CitySimulationConfig : IComponentData
    {
        public float3 ViewerPosition;
        public float NearEnterRadius;
        public float NearExitRadius;
        public int MaxNearPhysicsVehicles;
        public float DeltaTimeOverride; // > 0 for deterministic tests
        public byte RunMode;            // 0 = live, 1 = manual step only
    }

    public struct TrafficIntersectionComponent : IComponentData
    {
        public int IntersectionId;
        public float3 CenterPos;
        public float CycleTimer;
        public float GreenDuration;
        public float YellowDuration;
        public float AllRedDuration;
        public TrafficLightPhase CurrentPhase;
        public SignalColor NsSignal;
        public SignalColor EwSignal;
        public byte NsPedWalk; // 1 = pedestrians crossing parallel to NS traffic may walk
        public byte EwPedWalk; // 1 = pedestrians crossing parallel to EW traffic may walk
    }

    public struct TrafficVehicleComponent : IComponentData
    {
        public int VehicleId;
        public byte VariantIndex; // 0=Sedan, 1=Van, 2=Truck, 3=SpinnerTaxi
        public int LaneIndex;
        public float DistanceAlongLane;
        public float Speed;
        public float DesiredSpeed;
        public float MaxAccel;
        public float ComfortDecel;
        public float Length;
        public float3 Position;
        public quaternion Rotation;
        public float3 Velocity;
        public float4 ColorTint;
        public byte IsStoppedForLight;
        public byte IsYieldingToLeader;
    }

    public struct VehicleLodComponent : IComponentData
    {
        public VehicleLodMode CurrentLod;
        public int PhysicsPoolSlot; // -1 if far-field
        public float DistanceToViewer;
        public float NearEnterRadius;
        public float NearExitRadius;
    }

    public struct PedestrianCrowdComponent : IComponentData
    {
        public int PedestrianId;
        public int EdgeIndex;
        public float DistanceAlongEdge;
        public float MoveSpeed;
        public float LateralOffset;
        public float3 Position;
        public quaternion Rotation;
        public PedestrianState State;
        public int VatClipIndex;       // 0=Idle, 1=Walk, 2=Run
        public float VatNormalizedTime;
        public float AnimSpeedScale;
        public float4 ColorTint;
        public float4 EmissiveTint;
    }

    /// <summary>Pure deterministic helper for hysteresis LOD decisions.</summary>
    public static class VehicleLodRules
    {
        public static VehicleLodMode EvaluateNextMode(
            VehicleLodMode current,
            float distance,
            float enterRadius,
            float exitRadius)
        {
            if (current == VehicleLodMode.FarFieldStaticInstance)
            {
                return distance <= enterRadius
                    ? VehicleLodMode.NearFieldPhysics
                    : VehicleLodMode.FarFieldStaticInstance;
            }
            return distance >= exitRadius
                ? VehicleLodMode.FarFieldStaticInstance
                : VehicleLodMode.NearFieldPhysics;
        }
    }
}
