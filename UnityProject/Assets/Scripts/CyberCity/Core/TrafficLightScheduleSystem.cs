using Unity.Burst;
using Unity.Entities;

namespace CyberCity.Core
{
    /// <summary>
    /// Burst-compiled ECS Traffic Light Scheduling System.
    /// Drives cyclic orthogonal Green / Yellow / All-Red phases & pedestrian crosswalk signals.
    /// </summary>
    [BurstCompile]
    public partial struct TrafficLightScheduleSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<TrafficIntersectionComponent>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            float dt = SystemAPI.Time.DeltaTime;
            if (SystemAPI.TryGetSingleton<CitySimulationConfig>(out var cfg))
            {
                if (cfg.RunMode != 0) return;
                if (cfg.DeltaTimeOverride > 0f) dt = cfg.DeltaTimeOverride;
            }

            var job = new AdvanceTrafficLightJob { DeltaTime = dt };
            job.Run();
        }

        [BurstCompile]
        public static void EvaluatePhase(
            float cycleTimer,
            float greenDur,
            float yellowDur,
            float allRedDur,
            out float wrappedTimer,
            out TrafficLightPhase phase,
            out SignalColor nsSignal,
            out SignalColor ewSignal,
            out byte nsPedWalk,
            out byte ewPedWalk)
        {
            float halfCycle = greenDur + yellowDur + allRedDur;
            float fullCycle = halfCycle * 2f;
            wrappedTimer = fullCycle > 0.001f ? (cycleTimer % fullCycle) : 0f;
            if (wrappedTimer < 0f) wrappedTimer += fullCycle;

            if (wrappedTimer < greenDur)
            {
                phase = TrafficLightPhase.NsGreen;
                nsSignal = SignalColor.Green;
                ewSignal = SignalColor.Red;
                nsPedWalk = 1;
                ewPedWalk = 0;
            }
            else if (wrappedTimer < greenDur + yellowDur)
            {
                phase = TrafficLightPhase.NsYellow;
                nsSignal = SignalColor.Yellow;
                ewSignal = SignalColor.Red;
                nsPedWalk = 0;
                ewPedWalk = 0;
            }
            else if (wrappedTimer < halfCycle)
            {
                phase = TrafficLightPhase.AllRedToEw;
                nsSignal = SignalColor.Red;
                ewSignal = SignalColor.Red;
                nsPedWalk = 0;
                ewPedWalk = 0;
            }
            else if (wrappedTimer < halfCycle + greenDur)
            {
                phase = TrafficLightPhase.EwGreen;
                nsSignal = SignalColor.Red;
                ewSignal = SignalColor.Green;
                nsPedWalk = 0;
                ewPedWalk = 1;
            }
            else if (wrappedTimer < halfCycle + greenDur + yellowDur)
            {
                phase = TrafficLightPhase.EwYellow;
                nsSignal = SignalColor.Red;
                ewSignal = SignalColor.Yellow;
                nsPedWalk = 0;
                ewPedWalk = 0;
            }
            else
            {
                phase = TrafficLightPhase.AllRedToNs;
                nsSignal = SignalColor.Red;
                ewSignal = SignalColor.Red;
                nsPedWalk = 0;
                ewPedWalk = 0;
            }
        }
    }

    [BurstCompile]
    public partial struct AdvanceTrafficLightJob : IJobEntity
    {
        public float DeltaTime;

        public void Execute(ref TrafficIntersectionComponent light)
        {
            TrafficLightScheduleSystem.EvaluatePhase(
                light.CycleTimer + DeltaTime,
                light.GreenDuration,
                light.YellowDuration,
                light.AllRedDuration,
                out float wrapped,
                out TrafficLightPhase phase,
                out SignalColor nsSig,
                out SignalColor ewSig,
                out byte nsWalk,
                out byte ewWalk);

            light.CycleTimer = wrapped;
            light.CurrentPhase = phase;
            light.NsSignal = nsSig;
            light.EwSignal = ewSig;
            light.NsPedWalk = nsWalk;
            light.EwPedWalk = ewWalk;
        }
    }
}
