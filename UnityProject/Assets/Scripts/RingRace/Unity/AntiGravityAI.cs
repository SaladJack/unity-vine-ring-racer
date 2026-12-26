using System.Collections.Generic;
using RingRace.Core;
using UnityEngine;

namespace RingRace.Unity
{
    /// <summary>
    /// 3D Pure-Pursuit Physics AI Driver (used by BOTH rival AI cars and Player AI Autopilot).
    /// Drives using the exact same real Rigidbody inputs (throttle, steer, boost),
    /// dynamically choosing Main vs Shortcut at Forks, boosting cleanly into 360-deg Vertical Loops,
    /// and launching straight over Jump Ramps!
    /// </summary>
    public sealed class AntiGravityAI : MonoBehaviour
    {
        private AntiGravityRacer _racer;
        private TrackGraph _graph;
        private IReadOnlyList<BoostPadInfo> _boostPads;
        private float _preferredLane;
        private float _phase;
        private float _time;
        private bool _takeShortcut0;
        private bool _takeShortcut1;
        private int _lastLap = -1;

        public bool TakingShortcut0 => _takeShortcut0;
        public bool TakingShortcut1 => _takeShortcut1;

        public void Initialize(
            AntiGravityRacer racer,
            TrackGraph graph,
            IReadOnlyList<BoostPadInfo> boostPads,
            float preferredLane,
            float phase,
            bool initialShortcut0,
            bool initialShortcut1)
        {
            _racer = racer;
            _graph = graph;
            _boostPads = boostPads;
            _preferredLane = preferredLane;
            _phase = phase;
            _takeShortcut0 = initialShortcut0;
            _takeShortcut1 = initialShortcut1;
            _racer.UseExternalControl = true;
        }

        public void StepAI(float dt, int currentLap = 1, bool isPlayerAutopilot = false)
        {
            if (_racer == null || _graph == null) return;
            _time += dt;

            // Vary fork choice across laps so player autopilot showcases both shortcuts & main routes
            if (currentLap != _lastLap)
            {
                _lastLap = currentLap;
                if (isPlayerAutopilot)
                {
                    _takeShortcut0 = (currentLap % 2 == 1); // Laps 1 & 3 take Fork 1 shortcut
                    _takeShortcut1 = true;                  // Always take dramatic Fork 2 shortcut!
                }
            }

            Vector3 lookTarget = Compute3DLookaheadTarget(out bool wantBoost);

            // Convert 3D lookahead target into the car's local frame (works identically upside-down in loops!)
            Vector3 localDir = _racer.transform.InverseTransformDirection((lookTarget - _racer.transform.position).normalized);
            float yawErr = Mathf.Atan2(localDir.x, Mathf.Max(0.15f, localDir.z));
            float steer = Mathf.Clamp(yawErr * 2.35f, -1f, 1f);

            // Slight speed modulation on sharp steering, full throttle into loops & ramps!
            float throttle = Mathf.Abs(yawErr) > 0.65f ? 0.72f : 1.0f;
            if (_racer.CurrentZone == TrackZoneType.VerticalLoop)
            {
                throttle = 1.0f;
                wantBoost = true; // Keep high speed through 360-deg loop!
            }

            if (!wantBoost && _racer.Nitro > 65f && Mathf.Abs(yawErr) < 0.22f)
            {
                wantBoost = true;
            }

            _racer.SetControlInput(throttle, steer, wantBoost);
        }

        private Vector3 Compute3DLookaheadTarget(out bool wantBoost)
        {
            wantBoost = false;
            float speed = Mathf.Max(18f, _racer.ForwardSpeed);
            float lookDist = Mathf.Clamp(speed * 0.34f, 14f, 26f);
            float lookDt = lookDist / Mathf.Max(100f, _graph.MainSpline.TotalLength);
            float t = _racer.CurrentT;

            // 1. Inside a 360-deg Roller-Coaster Vertical Loop -> follow loop spline!
            if (_racer.CurrentZone == TrackZoneType.VerticalLoop && _racer.CurrentZoneId >= 0 && _racer.CurrentZoneId < _graph.Loops.Count)
            {
                var lp = _graph.Loops[_racer.CurrentZoneId];
                float nextU = Mathf.Min(1f, _racer.CurrentZoneProgress + 0.14f);
                if (nextU < 0.96f)
                {
                    wantBoost = true;
                    SplineFrame lf = lp.EvaluateFullFrame(nextU);
                    return lf.Position + lf.Normal * 0.8f;
                }
            }

            // 2. Approaching a Roller-Coaster Loop entry -> align cleanly with EntryLat and boost!
            for (int i = 0; i < _graph.Loops.Count; i++)
            {
                var lp = _graph.Loops[i];
                float ahead = VineRingSpline.Repeat01(lp.TEntry - t);
                if (ahead <= 0.055f && ahead >= 0.0f)
                {
                    wantBoost = true;
                    if (ahead < 0.015f)
                    {
                        SplineFrame lf = lp.EvaluateLoopFrame(0.08f);
                        return lf.Position + lf.Normal * 0.8f;
                    }
                    SplineFrame ef = _graph.MainSpline.EvaluateFrame(VineRingSpline.Repeat01(t + lookDt * 0.8f));
                    return ef.Position + ef.Right * lp.EntryLat + ef.Normal * 0.8f;
                }
            }

            // 3. Inside a Branching Shortcut -> follow the shortcut skybridge smoothly!
            if (_racer.CurrentZone == TrackZoneType.Shortcut && _racer.CurrentZoneId >= 0 && _racer.CurrentZoneId < _graph.Forks.Count)
            {
                var fk = _graph.Forks[_racer.CurrentZoneId];
                float nextS = _racer.CurrentZoneProgress + lookDist / Mathf.Max(40f, fk.ShortcutArcLength);
                if (nextS < 0.98f)
                {
                    SplineFrame sf = fk.EvaluateFrame(nextS);
                    if (nextS > 0.35f && nextS < 0.55f) wantBoost = true;
                    return sf.Position + sf.Normal * 0.8f;
                }
            }

            // 4. Approaching a Fork Split -> steer into Shortcut if chosen, or away toward Main!
            for (int i = 0; i < _graph.Forks.Count; i++)
            {
                var fk = _graph.Forks[i];
                bool takeSc = (i == 0) ? _takeShortcut0 : _takeShortcut1;
                float distToStart = VineRingSpline.Repeat01(fk.TStart - t);
                if (takeSc && (distToStart <= 0.045f || (t >= fk.TStart && t < fk.TStart + 0.025f)))
                {
                    float targetS = t >= fk.TStart ? Mathf.Clamp01((t - fk.TStart) / (fk.TEnd - fk.TStart) + 0.14f) : 0.12f;
                    SplineFrame sf = fk.EvaluateFrame(targetS);
                    return sf.Position + sf.Normal * 0.8f;
                }
                if (!takeSc && t >= fk.TStart - 0.025f && t <= fk.TEnd)
                {
                    // Stay comfortably on the Main side opposite the shortcut split
                    SplineFrame mf = _graph.MainSpline.EvaluateFrame(VineRingSpline.Repeat01(t + lookDt));
                    return mf.Position + mf.Right * (-fk.SideSign * 2.2f) + mf.Normal * 0.8f;
                }
            }

            // 5. Approaching a Jump Ramp -> aim straight onto the ramp at high speed!
            for (int i = 0; i < _graph.JumpRamps.Count; i++)
            {
                var rp = _graph.JumpRamps[i];
                float ahead = VineRingSpline.Repeat01(rp.T - t);
                if (ahead <= 0.040f)
                {
                    wantBoost = true;
                    SplineFrame rf = _graph.MainSpline.EvaluateFrame(VineRingSpline.Repeat01(t + lookDt));
                    return rf.Position + rf.Right * rp.LateralOffset + rf.Normal * 0.9f;
                }
            }

            // 6. Standard main-ring racing line + boost pad seeking
            float targetLat = _preferredLane + Mathf.Sin(_time * 0.7f + _phase) * 1.4f;
            if (_boostPads != null)
            {
                float bestAhead = 0.045f;
                for (int i = 0; i < _boostPads.Count; i++)
                {
                    float ahead = VineRingSpline.Repeat01(_boostPads[i].T - t);
                    if (ahead > 0.004f && ahead < bestAhead)
                    {
                        bestAhead = ahead;
                        targetLat = _boostPads[i].LateralOffset;
                    }
                }
            }

            targetLat = Mathf.Clamp(targetLat, -4.5f, 4.5f);
            SplineFrame mainF = _graph.MainSpline.EvaluateFrame(VineRingSpline.Repeat01(t + lookDt));
            return mainF.Position + mainF.Right * targetLat + mainF.Normal * 0.85f;
        }
    }
}
