using System;
using System.Collections.Generic;
using UnityEngine;

namespace RingRace.Core
{
    /// <summary>Boost pad location expressed in track coordinates (normalized t + lateral offset in meters).</summary>
    public readonly struct AutopilotPad
    {
        public readonly float T;
        public readonly float LateralOffset;

        public AutopilotPad(float t, float lateralOffset)
        {
            T = t;
            LateralOffset = lateralOffset;
        }
    }

    /// <summary>Rival car snapshot in track coordinates.</summary>
    public readonly struct AutopilotRival
    {
        public readonly float T;
        public readonly float LateralOffset;
        public readonly float ForwardSpeed;

        public AutopilotRival(float t, float lateralOffset, float forwardSpeed)
        {
            T = t;
            LateralOffset = lateralOffset;
            ForwardSpeed = forwardSpeed;
        }
    }

    /// <summary>Everything the autopilot needs to know about the player car and its surroundings.</summary>
    public struct AutopilotObservation
    {
        public float CurrentT;
        public float LateralOffset;
        public float LateralVelocity;
        public float ForwardSpeed;
        public float Nitro;          // 0..100
        public float TrackWidth;
        public float TrackLength;    // meters per lap
        public bool RaceFinished;
        public IReadOnlyList<AutopilotPad> Pads;
        public IReadOnlyList<AutopilotRival> Rivals;
    }

    /// <summary>Virtual player inputs produced by the autopilot.</summary>
    public struct AutopilotCommand
    {
        public float Throttle;   // -1..1
        public float Steer;      // -1..1 (positive = toward +lateral / right)
        public bool Boost;
        public float TargetLane; // debug/telemetry
        public bool Overtaking;  // debug/telemetry

        public static AutopilotCommand Idle => new AutopilotCommand { Throttle = 0f, Steer = 0f, Boost = false };
    }

    /// <summary>
    /// Pure, unit-testable AI autopilot ("AI 自动托管跑图") for the player car on the anti-gravity vine ring.
    /// Produces realistic (throttle, steer, boost) inputs from the car pose, speed, spline lookahead,
    /// nearby boost pads and nearby rival cars (overtaking / avoidance).
    /// The car is constrained to the spline, so "driving" means choosing a lateral lane and managing speed.
    /// </summary>
    public sealed class AutopilotController
    {
        public const float DefaultLane = 0f;
        public const float PadLookaheadT = 0.05f;
        public const float RivalLookaheadT = 0.022f;
        public const float RivalAlongsideT = 0.0045f;
        public const float CarHalfWidth = 1.25f;
        public const float OvertakeGap = 3.3f;
        public const float SteerGain = 0.42f;
        public const float SteerIntegral = 0.10f;
        public const float SteerDamping = 0.14f;
        public const float SharpTurnDegrees = 24f;
        public const float CruiseThrottleAfterFinish = 0.62f;

        /// <summary>AI autopilot is ON by default so the race can be watched hands-free.</summary>
        public bool Enabled { get; private set; } = true;

        public AutopilotCommand LastCommand { get; private set; }

        private readonly SteerPid _steerPid = new SteerPid(SteerGain, SteerIntegral, SteerDamping);

        public void SetEnabled(bool enabled)
        {
            Enabled = enabled;
            _steerPid.Reset();
            if (!enabled) LastCommand = AutopilotCommand.Idle;
        }

        public bool Toggle()
        {
            SetEnabled(!Enabled);
            return Enabled;
        }

        /// <summary>Signed forward distance from <paramref name="fromT"/> to <paramref name="toT"/> in (-0.5, 0.5].</summary>
        public static float SignedDeltaT(float fromT, float toT)
        {
            float d = VineRingSpline.Repeat01(toT - fromT);
            return d > 0.5f ? d - 1f : d;
        }

        /// <summary>Total tangent turning (degrees) of the centerline over the next <paramref name="lookaheadT"/> of the loop.</summary>
        public static float EstimateCurvatureDegrees(VineRingSpline spline, float t, float lookaheadT)
        {
            if (spline == null) return 0f;
            const int steps = 4;
            float total = 0f;
            Vector3 prev = spline.EvaluateFrame(t).Tangent;
            for (int i = 1; i <= steps; i++)
            {
                Vector3 next = spline.EvaluateFrame(t + lookaheadT * i / steps).Tangent;
                total += Vector3.Angle(prev, next);
                prev = next;
            }
            return total;
        }

        public AutopilotCommand Compute(VineRingSpline spline, in AutopilotObservation obs, float dt = 0.02f)
        {
            float halfLimit = Mathf.Max(1f, obs.TrackWidth * 0.5f - 1.15f - 0.35f);
            float targetLane = DefaultLane;

            // 1) Aim for the nearest boost pad ahead (within lookahead window).
            bool padTargeted = false;
            if (obs.Pads != null)
            {
                float bestAhead = PadLookaheadT;
                for (int i = 0; i < obs.Pads.Count; i++)
                {
                    float ahead = VineRingSpline.Repeat01(obs.Pads[i].T - obs.CurrentT);
                    if (ahead > 0.0008f && ahead < bestAhead)
                    {
                        bestAhead = ahead;
                        targetLane = obs.Pads[i].LateralOffset;
                        padTargeted = true;
                    }
                }
            }

            // 2) Rival handling: overtake slower cars ahead, avoid cars alongside.
            bool overtaking = false;
            bool blockedClose = false;
            if (obs.Rivals != null)
            {
                int blocker = -1;
                float blockerAhead = float.MaxValue;
                for (int i = 0; i < obs.Rivals.Count; i++)
                {
                    float d = SignedDeltaT(obs.CurrentT, obs.Rivals[i].T);
                    float latGap = Mathf.Abs(obs.Rivals[i].LateralOffset - targetLane);

                    if (d > 0f && d < RivalLookaheadT && latGap < CarHalfWidth * 2f)
                    {
                        // Rival ahead in (or near) our intended lane: pick a passing side.
                        if (d < blockerAhead)
                        {
                            blockerAhead = d;
                            blocker = i;
                        }
                    }
                    else if (Mathf.Abs(d) <= RivalAlongsideT && Mathf.Abs(obs.Rivals[i].LateralOffset - obs.LateralOffset) < CarHalfWidth * 1.9f)
                    {
                        // Side-by-side: push away from the rival.
                        float dir = obs.LateralOffset >= obs.Rivals[i].LateralOffset ? 1f : -1f;
                        targetLane = obs.LateralOffset + dir * 1.6f;
                        blockedClose = true;
                    }
                }

                if (blocker >= 0)
                {
                    float rivalLat = obs.Rivals[blocker].LateralOffset;
                    float rightLane = rivalLat + OvertakeGap;
                    float leftLane = rivalLat - OvertakeGap;
                    bool rightOk = rightLane <= halfLimit;
                    bool leftOk = leftLane >= -halfLimit;

                    float chosen;
                    if (rightOk && leftOk)
                    {
                        // Prefer the side closer to our current lane / pad line for a smooth pass.
                        float anchor = padTargeted ? targetLane : obs.LateralOffset;
                        chosen = Mathf.Abs(rightLane - anchor) <= Mathf.Abs(leftLane - anchor) ? rightLane : leftLane;
                    }
                    else if (rightOk) chosen = rightLane;
                    else if (leftOk) chosen = leftLane;
                    else chosen = rivalLat >= 0f ? -halfLimit : halfLimit;

                    targetLane = chosen;
                    overtaking = true;
                    if (blockerAhead < 0.006f) blockedClose = true;
                }
            }

            targetLane = Mathf.Clamp(targetLane, -halfLimit, halfLimit);

            // 3) PID steering toward the target lane. Lateral velocity is the damping term.
            float laneErr = targetLane - obs.LateralOffset;
            float steer = _steerPid.Step(laneErr, obs.LateralVelocity, Mathf.Max(0.001f, dt));
            if (Mathf.Abs(laneErr) < 0.08f && Mathf.Abs(obs.LateralVelocity) < 0.4f)
            {
                steer = 0f;
                _steerPid.Reset();
            }

            // 4) Throttle: full ahead; ease slightly in very sharp bends at high speed; cruise after finish.
            float lookaheadT = Mathf.Clamp(Mathf.Max(obs.ForwardSpeed, 20f) * 1.1f / Mathf.Max(1f, obs.TrackLength), 0.02f, 0.08f);
            float curvature = EstimateCurvatureDegrees(spline, obs.CurrentT, lookaheadT);
            float throttle = 1f;
            if (curvature > SharpTurnDegrees && obs.ForwardSpeed > 55f && !overtaking)
            {
                throttle = 0.82f;
            }
            if (obs.RaceFinished)
            {
                throttle = CruiseThrottleAfterFinish;
            }

            // 5) Nitro boost on clear, relatively straight sections when there is enough nitro.
            // Boost decision uses a short, speed-independent lookahead so fast laps still find straights.
            float boostCurvature = EstimateCurvatureDegrees(spline, obs.CurrentT, 0.03f);
            bool straightish = boostCurvature < SharpTurnDegrees + 4f;
            bool boost = !obs.RaceFinished
                         && obs.Nitro > 30f
                         && straightish
                         && !blockedClose
                         && obs.ForwardSpeed > 18f
                         && Mathf.Abs(laneErr) < 4.5f;

            var cmd = new AutopilotCommand
            {
                Throttle = throttle,
                Steer = steer,
                Boost = boost,
                TargetLane = targetLane,
                Overtaking = overtaking,
            };
            LastCommand = cmd;
            return cmd;
        }
    }
}
