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
        private IReadOnlyList<AntiGravityRacer> _allRacers;
        private float _preferredLane;
        private bool _takeShortcut0;
        private bool _takeShortcut1;
        private int _lastLap = -1;
        private readonly SteerPid _steerPid = new SteerPid(1.85f, 0.42f, 0.48f);

        public AntiGravityRacer Racer => _racer;
        public bool TakingShortcut0 => _takeShortcut0;
        public bool TakingShortcut1 => _takeShortcut1;

        public void Initialize(
            AntiGravityRacer racer,
            TrackGraph graph,
            IReadOnlyList<BoostPadInfo> boostPads,
            float preferredLane,
            float phase,
            bool initialShortcut0,
            bool initialShortcut1,
            IReadOnlyList<AntiGravityRacer> allRacers = null)
        {
            _racer = racer;
            _graph = graph;
            _boostPads = boostPads;
            _allRacers = allRacers;
            _preferredLane = preferredLane;
            _takeShortcut0 = initialShortcut0;
            _takeShortcut1 = initialShortcut1;
            _racer.UseExternalControl = true;
        }

        public void StepAI(float dt, int currentLap = 1, bool isPlayerAutopilot = false)
        {
            if (_racer == null || _graph == null) return;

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

            Vector3 lookTarget = Compute3DLookaheadTarget(out bool wantBoost, out float zoneTargetSpeedMs);

            // Convert 3D lookahead target into the car's local frame (works identically upside-down in loops!)
            Vector3 toTarget = lookTarget - _racer.transform.position;
            Vector3 localDir = toTarget.sqrMagnitude > 1e-6f
                ? _racer.transform.InverseTransformDirection(toTarget.normalized)
                : Vector3.forward;
            float yawErr = Mathf.Atan2(localDir.x, Mathf.Max(0.15f, localDir.z));
            float localYawRate = _racer.Body != null ? Vector3.Dot(_racer.Body.angularVelocity, _racer.transform.up) : 0f;
            float steer = _steerPid.Step(yawErr, localYawRate, Mathf.Max(0.001f, dt));
            if (Mathf.Abs(yawErr) < 0.025f && Mathf.Abs(localYawRate) < 0.15f)
            {
                steer = 0f;
                _steerPid.Reset();
            }

            // Curvature & zone-aware speed control (realistic throttle/braking before tight bends & loop entries)
            float curvDeg = AutopilotController.EstimateCurvatureDegrees(_graph.MainSpline, _racer.CurrentT, 0.040f);
            float targetSpeedMs = zoneTargetSpeedMs;
            if (_racer.CurrentZone == TrackZoneType.MainTrack && curvDeg > 18f)
            {
                float bendT = Mathf.Clamp01((curvDeg - 18f) / 30f);
                float curvSpeed = Mathf.Lerp(85f, 56f, bendT);
                targetSpeedMs = Mathf.Min(targetSpeedMs, curvSpeed);
            }
            if (Mathf.Abs(yawErr) > 0.30f)
            {
                targetSpeedMs = Mathf.Min(targetSpeedMs, 48f);
            }

            float speedErr = targetSpeedMs - _racer.ForwardSpeed;
            float throttle;
            if (speedErr > 6f) throttle = 1.0f;
            else if (speedErr > -2f) throttle = Mathf.Clamp01(0.55f + speedErr * 0.08f);
            else throttle = Mathf.Clamp(speedErr * 0.12f, -0.95f, 0f);

            // Opportunistic nitro on clear straights
            if (!wantBoost && curvDeg < 18f && Mathf.Abs(yawErr) < 0.14f && _racer.Nitro > 45f && _racer.ForwardSpeed < targetSpeedMs - 2f)
            {
                wantBoost = true;
            }
            wantBoost = wantBoost && _racer.ForwardSpeed < targetSpeedMs - 2f && Mathf.Abs(yawErr) < 0.22f;

            _racer.SetControlInput(throttle, steer, wantBoost);
        }

        private Vector3 Compute3DLookaheadTarget(out bool wantBoost, out float targetSpeedMs)
        {
            wantBoost = false;
            targetSpeedMs = 96f;
            float speed = Mathf.Max(18f, _racer.ForwardSpeed);
            float lookDist = Mathf.Clamp(speed * 0.30f, 12f, 22f);
            if (Mathf.Abs(_racer.LateralOffset) > 3.5f)
            {
                float shrink = Mathf.Clamp01((Mathf.Abs(_racer.LateralOffset) - 3.5f) / 3.5f);
                lookDist *= Mathf.Lerp(1f, 0.70f, shrink);
            }
            float lookDt = lookDist / Mathf.Max(100f, _graph.MainSpline.TotalLength);
            float t = _racer.CurrentT;

            // 1. Inside a 360-deg Roller-Coaster Vertical Loop -> follow loop spline smoothly!
            if (_racer.CurrentZone == TrackZoneType.VerticalLoop && _racer.CurrentZoneId >= 0 && _racer.CurrentZoneId < _graph.Loops.Count)
            {
                var lp = _graph.Loops[_racer.CurrentZoneId];
                bool onMerge = _racer.CurrentZoneProgress >= 0.78f;
                float stepU = onMerge ? 0.11f : 0.075f;
                targetSpeedMs = onMerge ? 68f : 62f;
                float nextU = Mathf.Min(1f, _racer.CurrentZoneProgress + stepU);
                if (nextU < 0.97f)
                {
                    wantBoost = !onMerge && _racer.ForwardSpeed < 56f;
                    SplineFrame lf = lp.EvaluateFullFrame(nextU);
                    return lf.Position + lf.Normal * 0.8f;
                }
            }

            // 2. Approaching a Roller-Coaster Loop entry -> align dead-center with EntryLat well before entry!
            for (int i = 0; i < _graph.Loops.Count; i++)
            {
                var lp = _graph.Loops[i];
                float ahead = VineRingSpline.Repeat01(lp.TEntry - t);
                if (ahead <= 0.095f && ahead >= 0.0f)
                {
                    float latErr = Mathf.Abs(_racer.LateralOffset - lp.EntryLat);
                    targetSpeedMs = (ahead <= 0.085f && latErr > 2.0f) ? 55f : 66f;
                    wantBoost = ahead < 0.040f && latErr < 1.5f;
                    if (ahead <= 0.014f)
                    {
                        SplineFrame lf = lp.EvaluateLoopFrame(0.055f);
                        return lf.Position + lf.Normal * 0.8f;
                    }
                    SplineFrame ef = _graph.MainSpline.EvaluateFrame(VineRingSpline.Repeat01(t + lookDt * 0.75f));
                    return ef.Position + ef.Right * lp.EntryLat + ef.Normal * 0.8f;
                }
            }

            // 3. Inside a Branching Shortcut -> follow the shortcut skybridge smoothly!
            if (_racer.CurrentZone == TrackZoneType.Shortcut && _racer.CurrentZoneId >= 0 && _racer.CurrentZoneId < _graph.Forks.Count)
            {
                var fk = _graph.Forks[_racer.CurrentZoneId];
                float sp = _racer.CurrentZoneProgress;
                // Entry & exit S-bends have R~26m curvature; slow smoothly before exit merge!
                targetSpeedMs = (sp < 0.38f || sp > 0.56f) ? 33f : 44f;
                float scLook = Mathf.Clamp(speed * 0.18f, 7.5f, 12.0f);
                float nextS = sp + scLook / Mathf.Max(40f, fk.ShortcutArcLength);
                if (nextS < 0.97f)
                {
                    SplineFrame sf = fk.EvaluateFrame(nextS);
                    if (nextS > 0.42f && nextS < 0.55f && _racer.ForwardSpeed < 44f) wantBoost = true;
                    return sf.Position + sf.Normal * 0.8f;
                }
            }

            // 4. Approaching a Fork Split -> align on Main first, then enter Shortcut cleanly!
            bool inAlignmentZone = false;
            for (int i = 0; i < _graph.Forks.Count; i++)
            {
                var fk = _graph.Forks[i];
                bool takeSc = (i == 0) ? _takeShortcut0 : _takeShortcut1;
                float distToStart = VineRingSpline.Repeat01(fk.TStart - t);
                if (takeSc)
                {
                    if (distToStart <= 0.085f && distToStart > 0.008f)
                    {
                        inAlignmentZone = true;
                        targetSpeedMs = distToStart < 0.045f ? 42f : 54f;
                        SplineFrame mf = _graph.MainSpline.EvaluateFrame(VineRingSpline.Repeat01(t + lookDt * 0.75f));
                        return mf.Position + mf.Right * (fk.SideSign * 2.6f) + mf.Normal * 0.8f;
                    }
                    if (distToStart <= 0.008f || (t >= fk.TStart && t < fk.TStart + 0.025f))
                    {
                        targetSpeedMs = 42f;
                        float curS = t >= fk.TStart
                            ? Mathf.Clamp01((t - fk.TStart) / Mathf.Max(0.01f, fk.TEnd - fk.TStart))
                            : 0f;
                        SplineFrame sf = fk.EvaluateFrame(Mathf.Clamp(curS + 0.07f, 0.06f, 0.95f));
                        return sf.Position + sf.Normal * 0.8f;
                    }
                }
                else if (distToStart <= 0.060f || (t >= fk.TStart && t <= fk.TEnd))
                {
                    inAlignmentZone = true;
                    targetSpeedMs = Mathf.Min(targetSpeedMs, 62f);
                    SplineFrame mf = _graph.MainSpline.EvaluateFrame(VineRingSpline.Repeat01(t + lookDt));
                    return mf.Position + mf.Right * (-fk.SideSign * 2.6f) + mf.Normal * 0.8f;
                }
            }

            // 5. Approaching OR Crossing a Jump Ramp -> aim cleanly across ramp at curvature-safe ballistic speed!
            for (int i = 0; i < _graph.JumpRamps.Count; i++)
            {
                var rp = _graph.JumpRamps[i];
                float signedAhead = AutopilotController.SignedDeltaT(t, rp.T);
                if (signedAhead >= -0.016f && signedAhead <= 0.088f)
                {
                    inAlignmentZone = true;
                    // Per-ramp launch speed & inside-edge offset (stays on ramp width AND lands squarely on curved road!)
                    float aimLat = rp.LateralOffset;
                    float rampSpeed = 40f;
                    if (rp.Id == 0) { aimLat = 0.0f; rampSpeed = 42f; }
                    else if (rp.Id == 1) { aimLat = 1.0f; rampSpeed = 32f; }
                    else if (rp.Id == 2) { aimLat = 1.8f; rampSpeed = 38f; }
                    else if (rp.Id == 3) { aimLat = -1.6f; rampSpeed = 32f; }

                    targetSpeedMs = signedAhead > 0.045f ? Mathf.Min(targetSpeedMs, rampSpeed + 14f) : rampSpeed;
                    wantBoost = false;
                    float rampLookScale = Mathf.Abs(_racer.LateralOffset - aimLat) > 1.5f ? 0.55f : 0.78f;
                    SplineFrame rf = _graph.MainSpline.EvaluateFrame(VineRingSpline.Repeat01(t + lookDt * rampLookScale));
                    return rf.Position + rf.Right * aimLat + rf.Normal * 0.9f;
                }
            }

            // 6. Standard main-ring racing line + boost pad seeking + gentle rival avoidance
            float targetLat = Mathf.Clamp(_preferredLane, -3.5f, 3.5f);
            if (!inAlignmentZone && _boostPads != null)
            {
                float bestAhead = 0.045f;
                for (int i = 0; i < _boostPads.Count; i++)
                {
                    float ahead = VineRingSpline.Repeat01(_boostPads[i].T - t);
                    if (ahead > 0.006f && ahead < bestAhead)
                    {
                        float padT = _boostPads[i].T;
                        if (!OverlapsFeatureAlignmentZone(padT))
                        {
                            bestAhead = ahead;
                            targetLat = _boostPads[i].LateralOffset;
                        }
                    }
                }
            }

            // Gentle rival avoidance on MainTrack
            if (_allRacers != null && _racer.CurrentZone == TrackZoneType.MainTrack)
            {
                float totalLen = Mathf.Max(100f, _graph.MainSpline.TotalLength);
                for (int i = 0; i < _allRacers.Count; i++)
                {
                    var other = _allRacers[i];
                    if (other == null || other == _racer || other.CurrentZone != TrackZoneType.MainTrack) continue;
                    float fwdDist = AutopilotController.SignedDeltaT(t, other.CurrentT) * totalLen;
                    if (fwdDist > 2f && fwdDist < 14f && Mathf.Abs(other.LateralOffset - targetLat) < 2.2f)
                    {
                        float dodgeDir = other.LateralOffset >= 0f ? -1f : 1f;
                        targetLat += dodgeDir * 2.6f;
                        break;
                    }
                }
            }

            targetLat = Mathf.Clamp(targetLat, -4.2f, 4.2f);
            SplineFrame mainF = _graph.MainSpline.EvaluateFrame(VineRingSpline.Repeat01(t + lookDt));
            return mainF.Position + mainF.Right * targetLat + mainF.Normal * 0.85f;
        }

        private bool OverlapsFeatureAlignmentZone(float padT)
        {
            for (int i = 0; i < _graph.JumpRamps.Count; i++)
            {
                float d = AutopilotController.SignedDeltaT(padT, _graph.JumpRamps[i].T);
                if (d >= -0.016f && d <= 0.055f) return true;
            }
            for (int i = 0; i < _graph.Loops.Count; i++)
            {
                float d = VineRingSpline.Repeat01(_graph.Loops[i].TEntry - padT);
                if (d <= 0.075f) return true;
            }
            for (int i = 0; i < _graph.Forks.Count; i++)
            {
                float d = VineRingSpline.Repeat01(_graph.Forks[i].TStart - padT);
                if (d <= 0.055f) return true;
            }
            return false;
        }
    }
}
