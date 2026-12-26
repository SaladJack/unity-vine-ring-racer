using System.Collections.Generic;
using RingRace.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace RingRace.Unity
{
    /// <summary>
    /// Real Rigidbody Anti-Gravity Hypercar Physics Simulation:
    /// - 4-corner raycast spring-damper suspension onto Blender MeshColliders (main road, 360-deg loops, shortcuts, jump ramps)
    /// - Real outward radial anti-gravity (ballistic jump arcs!) + speed-scaled aerodynamic/magnetic downforce for 360-deg loops
    /// - Real engine thrust, quadratic aero drag, lateral hover-grip with drift slip, steering yaw torque, and physical collisions
    /// - 100% Blender-authored HoverRacer.fbx visual model (zero Unity primitives)
    /// </summary>
    public sealed class AntiGravityRacer : MonoBehaviour
    {
        public const int TrackLayer = 8;
        public const int RacerLayer = 9;
        public const int WallLayer = 10;

        public int RacerId { get; private set; }
        public string DisplayName { get; private set; }
        public bool IsPlayer { get; private set; }

        public float CurrentT { get; private set; }
        public int HintSampleIndex { get; private set; } = -1;
        public float LateralOffset { get; private set; }
        public float LateralVelocity { get; private set; }
        public float ForwardSpeed { get; private set; } // m/s
        public float SpeedKmh => Mathf.Abs(ForwardSpeed) * 3.6f;
        public float Nitro { get; private set; } = 100f; // 0..100
        public bool IsBoosting { get; private set; }
        public float BoostPadTimer { get; private set; }

        public Vector3 TrackNormal { get; private set; } = Vector3.up;
        public Vector3 TrackForward { get; private set; } = Vector3.forward;
        public Vector3 GravityDirection { get; private set; } = Vector3.down;

        public TrackZoneType CurrentZone { get; private set; } = TrackZoneType.MainTrack;
        public int CurrentZoneId { get; private set; } = -1;
        public float CurrentZoneProgress { get; private set; }
        public bool IsGrounded => GroundedCorners > 0;
        public int GroundedCorners { get; private set; }
        public bool IsAirborne => !IsGrounded && AirTime >= 0.20f;
        public float AirTime { get; private set; }
        public float MaxAirTimeRecorded { get; private set; }
        public string LastJumpBanner { get; private set; } = string.Empty;
        public float JumpBannerTimer { get; private set; }

        public Rigidbody Body => _rb;
        public bool UseExternalControl { get; set; }
        public MobileDrivingInputState TouchInput { get; set; }

        private VineRingSpline _spline;
        private TrackGraph _graph;
        private IReadOnlyList<BoostPadInfo> _boostPads;
        private Rigidbody _rb;

        private float _extThrottle;
        private float _extSteer;
        private bool _extBoost;
        private float _maxSpeedMultiplier = 1f;
        private float _stuckTimer;
        private float _offTrackTimer;
        private Collider _selfCollider;
        private Collider _roadDeckCollider;
        private bool _ignoringRoadDeckForShortcut;

        private Material _thrusterMat;
        private TrailRenderer _trail;
        private Color _baseGlowColor;
        private bool _hasVisualState;
        private bool _lastBoostVisual;
        private bool _lastTrailEmitting;

        private static PhysicsMaterial _sharedChassisMat;
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        // 4-Corner Suspension Geometry (local space)
        private static readonly Vector3[] SuspensionCorners =
        {
            new Vector3(-0.82f, 0.50f,  1.45f), // FL
            new Vector3( 0.82f, 0.50f,  1.45f), // FR
            new Vector3(-0.86f, 0.50f, -1.45f), // RL
            new Vector3( 0.86f, 0.50f, -1.45f), // RR
        };

        private const float RestLength = 1.05f;
        private const float MaxRayDist = 2.30f;
        private const float SpringK = 54000f;
        private const float DamperC = 6800f;
        private const float OutwardGravityAccel = 28f;
        private const float BaseMaxSpeed = 66f;      // ~238 km/h
        private const float BoostMaxSpeed = 94f;     // ~338 km/h
        private const float EngineForce = 56000f;    // N (mass 1200 kg -> ~46 m/s^2)
        private const float BoostForce = 44000f;     // N extra thrust
        private const float BrakeForce = 68000f;
        private const float LateralGrip = 16.0f;     // 1/s lateral velocity damping
        private const float SteerTorque = 34000f;    // N*m yaw torque

        public void Initialize(
            int racerId,
            string displayName,
            bool isPlayer,
            VineRingSpline spline,
            TrackGraph graph,
            IReadOnlyList<BoostPadInfo> boostPads,
            float startT,
            float startLateralOffset,
            Color primaryColor,
            Color glowColor,
            float speedMultiplier = 1f)
        {
            RacerId = racerId;
            DisplayName = displayName;
            IsPlayer = isPlayer;
            _spline = spline;
            _graph = graph ?? new TrackGraph(spline);
            _boostPads = boostPads;
            _maxSpeedMultiplier = speedMultiplier;
            _baseGlowColor = glowColor;

            gameObject.layer = RacerLayer;
            SetupPhysicsBody();
            BuildBlenderCarVisuals(primaryColor, glowColor);

            CurrentT = VineRingSpline.Repeat01(startT);
            LateralOffset = startLateralOffset;
            Nitro = 100f;
            BoostPadTimer = 0f;
            AirTime = 0f;
            MaxAirTimeRecorded = 0f;
            JumpBannerTimer = 0f;
            LastJumpBanner = string.Empty;

            PlaceOnSpline(CurrentT, startLateralOffset, 0f, avoidHazards: false);
        }

        private void SetupPhysicsBody()
        {
            _rb = GetComponent<Rigidbody>();
            if (_rb == null) _rb = gameObject.AddComponent<Rigidbody>();
            _rb.mass = 1200f;
            _rb.useGravity = false;
            _rb.linearDamping = 0.06f;
            _rb.angularDamping = 2.8f;
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
            _rb.centerOfMass = new Vector3(0f, 0.28f, -0.05f);

            var oldBox = GetComponent<BoxCollider>();
            if (oldBox != null) Destroy(oldBox);

            var col = GetComponent<CapsuleCollider>();
            if (col == null) col = gameObject.AddComponent<CapsuleCollider>();
            col.direction = 2; // Z-axis longitudinal capsule
            col.radius = 0.60f;
            col.height = 4.10f;
            col.center = new Vector3(0f, 1.04f, 0.02f);

            if (_sharedChassisMat == null)
            {
                _sharedChassisMat = new PhysicsMaterial("HypercarChassisMat")
                {
                    dynamicFriction = 0.02f,
                    staticFriction = 0.02f,
                    bounciness = 0.08f,
                    frictionCombine = PhysicsMaterialCombine.Minimum,
                    bounceCombine = PhysicsMaterialCombine.Minimum,
                };
            }
            col.sharedMaterial = _sharedChassisMat;
            _selfCollider = col;
        }

        public void SetRoadDeckCollider(Collider roadDeckCollider)
        {
            _roadDeckCollider = roadDeckCollider;
        }

        public void SetControlInput(float throttle, float steer, bool boost)
        {
            _extThrottle = Mathf.Clamp(throttle, -1f, 1f);
            _extSteer = Mathf.Clamp(steer, -1f, 1f);
            _extBoost = boost;
        }

        public void ResetToCenterline()
        {
            PlaceOnSpline(CurrentT, 0f, Mathf.Max(ForwardSpeed * 0.45f, 18f), avoidHazards: true);
        }

        private void PlaceOnSpline(float t, float latOffset, float initialSpeed, bool avoidHazards = true)
        {
            t = VineRingSpline.Repeat01(t);
            if (avoidHazards && _graph != null)
            {
                float totalLen = Mathf.Max(100f, _spline.TotalLength);
                for (int i = 0; i < _graph.JumpRamps.Count; i++)
                {
                    var rp = _graph.JumpRamps[i];
                    float halfDt = 0.5f * rp.Length / totalLen;
                    float delta = AutopilotController.SignedDeltaT(rp.T, t);
                    if (delta >= -(halfDt + 0.005f) && delta <= (halfDt + 0.006f))
                    {
                        t = VineRingSpline.Repeat01(rp.T + halfDt + 0.010f);
                    }
                }
                for (int i = 0; i < _graph.Loops.Count; i++)
                {
                    var lp = _graph.Loops[i];
                    float delta = AutopilotController.SignedDeltaT(lp.TEntry, t);
                    if (delta >= -0.006f && delta <= 0.014f)
                    {
                        t = VineRingSpline.Repeat01(lp.TEntry - 0.014f);
                        latOffset = lp.EntryLat;
                    }
                }
            }

            SplineFrame f = _spline.EvaluateFrame(t);
            Vector3 probePos = f.Position + f.Right * latOffset + f.Normal * 6.5f;
            Vector3 pos;
            Vector3 up;
            Vector3 fwd;
            if (Physics.Raycast(probePos, -f.Normal, out RaycastHit hit, 10f, 1 << TrackLayer, QueryTriggerInteraction.Ignore))
            {
                up = hit.normal.normalized;
                fwd = Vector3.ProjectOnPlane(f.Tangent, up);
                if (fwd.sqrMagnitude < 1e-6f) fwd = f.Tangent;
                else fwd.Normalize();
                pos = hit.point + up * (RestLength + 0.12f);
            }
            else
            {
                up = f.Normal;
                fwd = f.Tangent;
                pos = f.Position + f.Right * latOffset + f.Normal * (RestLength + 0.12f);
            }

            Quaternion rot = Quaternion.LookRotation(fwd, up);
            transform.SetPositionAndRotation(pos, rot);
            if (_rb != null)
            {
                _rb.position = pos;
                _rb.rotation = rot;
                _rb.linearVelocity = fwd * initialSpeed;
                _rb.angularVelocity = Vector3.zero;
            }
            CurrentT = VineRingSpline.Repeat01(t);
            HintSampleIndex = -1;
            CurrentZone = TrackZoneType.MainTrack;
            CurrentZoneId = -1;
            CurrentZoneProgress = 0f;
            AirTime = 0f;
            TrackNormal = up;
            TrackForward = fwd;
            GravityDirection = f.GravityDir;
            ForwardSpeed = initialSpeed;
            LateralVelocity = 0f;
            _stuckTimer = 0f;
            _offTrackTimer = 0f;
            if (_ignoringRoadDeckForShortcut && _selfCollider != null && _roadDeckCollider != null)
            {
                Physics.IgnoreCollision(_selfCollider, _roadDeckCollider, false);
                _ignoringRoadDeckForShortcut = false;
            }
        }

        /// <summary>Called from RingRaceController.FixedUpdate with Time.fixedDeltaTime.</summary>
        public void StepPhysics(float dt)
        {
            if (_spline == null || _rb == null || dt <= 0f) return;

            float throttle;
            float steer;
            bool wantBoost;

            if (IsPlayer && !UseExternalControl)
            {
                ReadPlayerInput(out throttle, out steer, out wantBoost, out bool wantReset);
                if (wantReset)
                {
                    ResetToCenterline();
                    return;
                }
            }
            else
            {
                throttle = _extThrottle;
                steer = _extSteer;
                wantBoost = _extBoost;
            }

            if (JumpBannerTimer > 0f) JumpBannerTimer = Mathf.Max(0f, JumpBannerTimer - dt);
            if (BoostPadTimer > 0f) BoostPadTimer = Mathf.Max(0f, BoostPadTimer - dt);

            // 1. Outward radial anti-gravity force (always active -> real ballistic jump arcs!)
            GravityDirection = VineRingSpline.GetOutwardGravityDirection(_rb.position);
            _rb.AddForce(GravityDirection * (OutwardGravityAccel * _rb.mass), ForceMode.Force);

            // 2. 4-Corner Raycast Spring-Damper Suspension onto Blender Track MeshColliders
            int trackMask = 1 << TrackLayer;
            Vector3 avgNormal = Vector3.zero;
            int hits = 0;

            for (int i = 0; i < SuspensionCorners.Length; i++)
            {
                Vector3 worldOrigin = transform.TransformPoint(SuspensionCorners[i]);
                Vector3 rayDir = -transform.up;
                if (Physics.Raycast(worldOrigin, rayDir, out RaycastHit hit, MaxRayDist, trackMask, QueryTriggerInteraction.Ignore))
                {
                    hits++;
                    avgNormal += hit.normal;
                    float compression = Mathf.Max(0f, RestLength - hit.distance);
                    if (compression > 0f)
                    {
                        float cornerNormalVel = Vector3.Dot(_rb.GetPointVelocity(worldOrigin), hit.normal);
                        float springForce = SpringK * compression;
                        float damperForce = DamperC * cornerNormalVel;
                        if (compression > 0.35f)
                        {
                            springForce += 140000f * (compression - 0.35f);
                            damperForce -= 3500f * Mathf.Max(0f, -cornerNormalVel);
                        }
                        float forceMag = Mathf.Max(0f, springForce - damperForce);
                        _rb.AddForceAtPosition(hit.normal * forceMag, worldOrigin, ForceMode.Force);
                    }
                }
            }

            // Detect landing from a Jump Ramp and award Nitro bonus!
            bool wasAirborne = AirTime >= 0.30f;
            GroundedCorners = hits;
            if (hits > 0)
            {
                if (wasAirborne)
                {
                    float bonus = Mathf.Clamp(AirTime * 22f, 10f, 35f);
                    Nitro = Mathf.Min(100f, Nitro + bonus);
                    LastJumpBanner = $"飞跃腾空 {AirTime:F1}s · 氮气 +{bonus:F0}%";
                    JumpBannerTimer = 2.6f;
                }
                AirTime = 0f;
                TrackNormal = (avgNormal / hits).normalized;
            }
            else
            {
                AirTime += dt;
                if (AirTime > MaxAirTimeRecorded) MaxAirTimeRecorded = AirTime;
            }

            // 3. Track Topology Query (MainTrack / Shortcut / VerticalLoop) with continuity
            TrackSurfaceMatch match = _graph.FindNearestSurface(
                _rb.position, HintSampleIndex, CurrentZone, CurrentZoneId, CurrentZoneProgress, transform.forward);
            CurrentT = match.MainT;
            HintSampleIndex = match.MainHintIndex;
            CurrentZone = match.ZoneType;
            CurrentZoneId = match.ZoneId;
            CurrentZoneProgress = match.ZoneProgress;
            LateralOffset = match.LateralOffset;
            TrackForward = match.Frame.Tangent;

            bool shouldIgnoreRoadDeck = CurrentZone == TrackZoneType.Shortcut
                && CurrentZoneId == 0
                && CurrentZoneProgress >= 0.50f
                && CurrentZoneProgress < 0.97f;
            if (shouldIgnoreRoadDeck != _ignoringRoadDeckForShortcut && _selfCollider != null && _roadDeckCollider != null)
            {
                Physics.IgnoreCollision(_selfCollider, _roadDeckCollider, shouldIgnoreRoadDeck);
                _ignoringRoadDeckForShortcut = shouldIgnoreRoadDeck;
            }
            if (hits == 0)
            {
                TrackNormal = Vector3.Slerp(TrackNormal, match.Frame.Normal, 1f - Mathf.Exp(-3.5f * dt)).normalized;
            }

            // 4. Nitro & Boost Pad Check
            CheckBoostPads();
            bool nitroActive = wantBoost && Nitro > 2f && throttle >= -0.05f;
            if (nitroActive) Nitro = Mathf.Max(0f, Nitro - 24f * dt);
            else Nitro = Mathf.Min(100f, Nitro + 9.5f * dt);
            IsBoosting = nitroActive || BoostPadTimer > 0f;

            // 5. Real Driving Forces (Engine Thrust, Aero Drag, Magnetic Loop Downforce, Lateral Grip, Steering Torque)
            Vector3 vel = _rb.linearVelocity;
            ForwardSpeed = Vector3.Dot(vel, transform.forward);
            LateralVelocity = Vector3.Dot(vel, transform.right);

            bool inLoopZone = CurrentZone == TrackZoneType.VerticalLoop && CurrentZoneId >= 0 && CurrentZoneId < _graph.Loops.Count;
            if (hits > 0)
            {
                Vector3 fwdOnSurf = Vector3.ProjectOnPlane(transform.forward, TrackNormal).normalized;
                Vector3 rightOnSurf = Vector3.Cross(TrackNormal, fwdOnSurf).normalized;
                float speed = vel.magnitude;

                // Speed-smart Aerodynamic / Magnetic Downforce (strong adhesion inside 360-deg loops without crushing suspension!)
                bool inLoop = inLoopZone || Vector3.Dot(TrackNormal, -GravityDirection) < 0.72f;
                float downforceAccel = inLoop
                    ? Mathf.Max(22f, 58f - 0.010f * speed * speed)
                    : (14f + 0.0025f * speed * speed);
                _rb.AddForce(-TrackNormal * (downforceAccel * _rb.mass), ForceMode.Force);

                // Forward Engine & Nitro Thrust (don't fire extra boost thrust while gently feathering/coasting)
                float maxSpeed = (IsBoosting ? BoostMaxSpeed : BaseMaxSpeed) * _maxSpeedMultiplier;
                if (throttle > 0.01f)
                {
                    if (ForwardSpeed < maxSpeed)
                    {
                        float thrust = EngineForce * throttle + (IsBoosting && throttle > 0.65f ? BoostForce : 0f);
                        _rb.AddForce(fwdOnSurf * thrust, ForceMode.Force);
                    }
                }
                else if (throttle < -0.01f)
                {
                    _rb.AddForce(fwdOnSurf * (BrakeForce * throttle), ForceMode.Force);
                }

                // Quadratic aerodynamic drag + gentle speed limiter
                float dragMag = 0.0065f * ForwardSpeed * Mathf.Abs(ForwardSpeed) * _rb.mass;
                _rb.AddForce(-fwdOnSurf * dragMag, ForceMode.Force);

                // Lateral hover-tire grip (counteracts slide with crisp high-speed drift feel)
                float latVelSurf = Vector3.Dot(vel, rightOnSurf);
                float gripForce = -latVelSurf * LateralGrip * _rb.mass;
                _rb.AddForce(rightOnSurf * gripForce, ForceMode.Force);

                // Steering Yaw Torque (speed-sensitive so tight corners & forks feel crisp)
                float steerScale = Mathf.Clamp(Mathf.Abs(ForwardSpeed) / 7f, 0.25f, 1f);
                float yawDir = ForwardSpeed >= -0.5f ? 1f : -1f;
                _rb.AddTorque(TrackNormal * (steer * yawDir * SteerTorque * steerScale), ForceMode.Force);

                // Smooth PD surface alignment torque with curvature-feedforward pitch rate inside vertical loops!
                Vector3 alignNormal = inLoop
                    ? Vector3.Slerp(TrackNormal, match.Frame.Normal, 0.45f).normalized
                    : TrackNormal;
                Vector3 targetAngVel = Vector3.zero;
                if (inLoopZone && CurrentZoneProgress < 0.78f)
                {
                    float loopR = _graph.Loops[CurrentZoneId].Radius;
                    targetAngVel = -transform.right * (Mathf.Max(0f, ForwardSpeed) / Mathf.Max(8f, loopR));
                }
                ApplyUpAlignmentTorque(alignNormal, inLoop ? 52000f : 28000f, inLoop ? 5200f : 4200f, targetAngVel);
            }
            else
            {
                // Magnetic recovery pull if momentarily airborne inside a vertical loop deck envelope
                if (inLoopZone && match.Distance < 5.0f)
                {
                    _rb.AddForce(-match.Frame.Normal * (45f * _rb.mass), ForceMode.Force);
                }

                // Airborne control: aero attitude stabilization so jump ramp landings are dead straight!
                Vector3 desiredUp = match.Distance < 18f ? match.Frame.Normal : -GravityDirection;
                ApplyUpAlignmentTorque(desiredUp, 9000f, 2800f);
                float yawRate = Vector3.Dot(_rb.angularVelocity, transform.up);
                _rb.AddTorque(transform.up * (steer * 1600f - yawRate * 2800f), ForceMode.Force);
            }

            // 5b. Anti-gravity energy-rail magnetic containment (real AddForce, keeps hovercars from vaulting over the 1.15m rails)
            ApplyMagneticGuardrailContainment(match, hits);

            // 6. Auto-recovery failsafe if ever knocked off-track or stuck
            if (match.Distance > 26f)
            {
                _offTrackTimer += dt;
                if (_offTrackTimer > 1.2f)
                {
                    PlaceOnSpline(CurrentT, 0f, 22f, avoidHazards: true);
                    return;
                }
            }
            else
            {
                _offTrackTimer = 0f;
            }

            if (Mathf.Abs(ForwardSpeed) < 3.5f && throttle > 0.35f)
            {
                _stuckTimer += dt;
                if (_stuckTimer > 3.2f)
                {
                    PlaceOnSpline(CurrentT, 0f, 24f, avoidHazards: true);
                    return;
                }
            }
            else
            {
                _stuckTimer = 0f;
            }

            UpdateVisualEffects();
        }

        private void ApplyMagneticGuardrailContainment(in TrackSurfaceMatch match, int hits)
        {
            if (Mathf.Abs(match.VerticalOffset) > 6.5f) return;

            float lat = match.LateralOffset;
            float side = lat >= 0f ? 1f : -1f;
            float absLat = Mathf.Abs(lat);
            float threshold;

            if (match.ZoneType == TrackZoneType.MainTrack)
            {
                float t = match.MainT;
                // Keep fork splits/merges and loop exit merges completely open!
                if (side < 0f && ((t >= 0.088f && t <= 0.125f) || (t >= 0.200f && t <= 0.231f) || (t >= 0.733f && t <= 0.793f)))
                    return;
                if (side > 0f && ((t >= 0.542f && t <= 0.580f) || (t >= 0.650f && t <= 0.690f) || (t >= 0.278f && t <= 0.338f)))
                    return;
                threshold = 5.4f;
            }
            else if (match.ZoneType == TrackZoneType.Shortcut)
            {
                if (match.ZoneProgress < 0.06f || match.ZoneProgress > 0.94f) return;
                threshold = 3.6f;
            }
            else // VerticalLoop
            {
                if (match.ZoneProgress < 0.03f || match.ZoneProgress > 0.95f) return;
                threshold = 3.9f;
            }

            if (absLat <= threshold) return;

            Vector3 right = match.Frame.Right;
            float vLat = Vector3.Dot(_rb.linearVelocity, right);
            if (vLat * side > 0f)
            {
                _rb.AddForce(-right * (vLat * 24f * _rb.mass), ForceMode.Force);
            }
            float excess = absLat - threshold;
            float pushAccel = Mathf.Min(130f, excess * 95f);
            _rb.AddForce(-right * (side * pushAccel * _rb.mass), ForceMode.Force);
        }

        private void ApplyUpAlignmentTorque(Vector3 targetUp, float kp, float kd, Vector3 targetAngVel = default)
        {
            Vector3 axis = Vector3.Cross(transform.up, targetUp);
            float sinAngle = axis.magnitude;
            if (sinAngle > 1e-4f)
            {
                axis /= sinAngle;
                float angle = Mathf.Asin(Mathf.Clamp01(sinAngle));
                if (Vector3.Dot(transform.up, targetUp) < 0f) angle = Mathf.PI - angle;
                Vector3 angVelErr = Vector3.ProjectOnPlane(_rb.angularVelocity - targetAngVel, transform.up);
                Vector3 torque = axis * (angle * kp) - angVelErr * kd;
                _rb.AddTorque(torque, ForceMode.Force);
            }
        }

        private void CheckBoostPads()
        {
            if (_boostPads == null) return;
            Vector3 pos = _rb.position;
            for (int i = 0; i < _boostPads.Count; i++)
            {
                if ((_boostPads[i].WorldPosition - pos).sqrMagnitude < 22f)
                {
                    BoostPadTimer = 1.65f;
                    Nitro = Mathf.Min(100f, Nitro + 18f);
                    break;
                }
            }
        }

        private void ReadPlayerInput(out float throttle, out float steer, out bool boost, out bool reset)
        {
            float kbThrottle = 0f;
            float kbSteer = 0f;
            bool kbBoost = false;
            bool kbReset = false;

            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) kbThrottle += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) kbThrottle -= 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) kbSteer += 1f;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) kbSteer -= 1f;
                kbBoost = kb.spaceKey.isPressed || kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
                kbReset = kb.rKey.wasPressedThisFrame;
            }

            if (TouchInput != null)
            {
                TouchInput.CombineWithKeyboard(kbThrottle, kbSteer, kbBoost, kbReset, out throttle, out steer, out boost, out reset);
            }
            else
            {
                throttle = kbThrottle;
                steer = kbSteer;
                boost = kbBoost;
                reset = kbReset;
            }
        }

        private void UpdateVisualEffects()
        {
            bool boostNow = IsBoosting;
            bool trailNow = boostNow && ForwardSpeed > 24f;
            if (!_hasVisualState || boostNow != _lastBoostVisual)
            {
                if (_thrusterMat != null)
                {
                    float intensity = boostNow ? 4.4f : 1.8f;
                    _thrusterMat.SetColor(EmissionColorId, _baseGlowColor * intensity);
                }
                if (_trail != null)
                {
                    _trail.widthMultiplier = boostNow ? 0.26f : 0.08f;
                }
                _lastBoostVisual = boostNow;
            }
            if (!_hasVisualState || trailNow != _lastTrailEmitting)
            {
                if (_trail != null)
                {
                    _trail.emitting = trailNow;
                }
                _lastTrailEmitting = trailNow;
            }
            _hasVisualState = true;
        }

        private void BuildBlenderCarVisuals(Color primaryColor, Color glowColor)
        {
            var racerPrefab = Resources.Load<GameObject>("RingRace/HoverRacer");
            if (racerPrefab == null)
            {
                Debug.LogError("[AntiGravityRacer] Missing Blender prefab Resources/RingRace/HoverRacer!");
                return;
            }

            var modelObj = Instantiate(racerPrefab, transform, false);
            modelObj.name = "HoverRacer_Blender";
            modelObj.transform.localPosition = Vector3.zero;
            modelObj.transform.localRotation = Quaternion.identity;
            modelObj.transform.localScale = Vector3.one;

            // Remove any colliders inside visual child so root BoxCollider governs physics cleanly
            foreach (var c in modelObj.GetComponentsInChildren<Collider>(true))
            {
                Destroy(c);
            }

            // Apply per-racer metallic clearcoat paint tint & thruster glow tint
            var renderers = modelObj.GetComponentsInChildren<MeshRenderer>(true);
            foreach (var mr in renderers)
            {
                var mats = mr.materials; // instanced per racer
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null) continue;
                    string n = mats[i].name;
                    if (n.Contains("BodyPaint") || n.Contains("RacerBody"))
                    {
                        mats[i].SetColor("_BaseColor", primaryColor);
                    }
                    else if (n.Contains("Thruster"))
                    {
                        mats[i].SetColor("_BaseColor", glowColor);
                        mats[i].EnableKeyword("_EMISSION");
                        mats[i].SetColor("_EmissionColor", glowColor * 2.4f);
                        _thrusterMat = mats[i];
                    }
                }
                mr.materials = mats;
            }

            // Sleek afterburner trail behind twin rear turbine nozzles
            var trailObj = new GameObject("JetTrail");
            trailObj.transform.SetParent(transform, false);
            trailObj.transform.localPosition = new Vector3(0f, 0.39f, -2.35f);
            _trail = trailObj.AddComponent<TrailRenderer>();
            _trail.time = 0.42f;
            _trail.startWidth = 0.72f;
            _trail.endWidth = 0.04f;
            _trail.minVertexDistance = 0.4f;
            var trailShader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            var trailMat = new Material(trailShader);
            trailMat.SetColor("_BaseColor", new Color(glowColor.r, glowColor.g, glowColor.b, 0.65f));
            _trail.material = trailMat;
            _trail.startColor = new Color(glowColor.r, glowColor.g, glowColor.b, 0.72f);
            _trail.endColor = new Color(glowColor.r, glowColor.g, glowColor.b, 0f);
        }
    }
}
