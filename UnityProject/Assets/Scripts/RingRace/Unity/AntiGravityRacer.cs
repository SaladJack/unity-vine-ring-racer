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

        private Material _thrusterMat;
        private TrailRenderer _trail;
        private Color _baseGlowColor;

        // 4-Corner Suspension Geometry (local space)
        private static readonly Vector3[] SuspensionCorners =
        {
            new Vector3(-0.82f, 0.36f,  1.45f), // FL
            new Vector3( 0.82f, 0.36f,  1.45f), // FR
            new Vector3(-0.86f, 0.36f, -1.45f), // RL
            new Vector3( 0.86f, 0.36f, -1.45f), // RR
        };

        private const float RestLength = 0.82f;
        private const float MaxRayDist = 1.65f;
        private const float SpringK = 38000f;
        private const float DamperC = 5800f;
        private const float OutwardGravityAccel = 28f;
        private const float BaseMaxSpeed = 66f;      // ~238 km/h
        private const float BoostMaxSpeed = 94f;     // ~338 km/h
        private const float EngineForce = 56000f;    // N (mass 1200 kg -> ~46 m/s^2)
        private const float BoostForce = 44000f;     // N extra thrust
        private const float BrakeForce = 68000f;
        private const float LateralGrip = 11.5f;     // 1/s lateral velocity damping
        private const float SteerTorque = 24000f;    // N*m yaw torque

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

            PlaceOnSpline(CurrentT, startLateralOffset, 0f);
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

            var col = GetComponent<BoxCollider>();
            if (col == null) col = gameObject.AddComponent<BoxCollider>();
            col.size = new Vector3(1.96f, 0.68f, 4.35f);
            col.center = new Vector3(0f, 0.48f, 0.02f);

            var physMat = new PhysicsMaterial("HypercarChassisMat")
            {
                dynamicFriction = 0.06f,
                staticFriction = 0.04f,
                bounciness = 0.16f,
                frictionCombine = PhysicsMaterialCombine.Minimum,
                bounceCombine = PhysicsMaterialCombine.Average,
            };
            col.sharedMaterial = physMat;
        }

        public void SetControlInput(float throttle, float steer, bool boost)
        {
            _extThrottle = Mathf.Clamp(throttle, -1f, 1f);
            _extSteer = Mathf.Clamp(steer, -1f, 1f);
            _extBoost = boost;
        }

        public void ResetToCenterline()
        {
            PlaceOnSpline(CurrentT, 0f, Mathf.Max(ForwardSpeed * 0.45f, 18f));
        }

        private void PlaceOnSpline(float t, float latOffset, float initialSpeed)
        {
            SplineFrame f = _spline.EvaluateFrame(t);
            Vector3 pos = f.Position + f.Right * latOffset + f.Normal * (RestLength + 0.12f);
            Quaternion rot = Quaternion.LookRotation(f.Tangent, f.Normal);
            transform.SetPositionAndRotation(pos, rot);
            if (_rb != null)
            {
                _rb.position = pos;
                _rb.rotation = rot;
                _rb.linearVelocity = f.Tangent * initialSpeed;
                _rb.angularVelocity = Vector3.zero;
            }
            TrackNormal = f.Normal;
            TrackForward = f.Tangent;
            GravityDirection = f.GravityDir;
            ForwardSpeed = initialSpeed;
            LateralVelocity = 0f;
            _stuckTimer = 0f;
            _offTrackTimer = 0f;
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
                        float forceMag = Mathf.Max(0f, SpringK * compression - DamperC * cornerNormalVel);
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

            // 3. Track Topology Query (MainTrack / Shortcut / VerticalLoop)
            TrackSurfaceMatch match = _graph.FindNearestSurface(_rb.position, HintSampleIndex);
            CurrentT = match.MainT;
            HintSampleIndex = match.MainHintIndex;
            CurrentZone = match.ZoneType;
            CurrentZoneId = match.ZoneId;
            CurrentZoneProgress = match.ZoneProgress;
            LateralOffset = match.LateralOffset;
            TrackForward = match.Frame.Tangent;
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

            if (hits > 0)
            {
                Vector3 fwdOnSurf = Vector3.ProjectOnPlane(transform.forward, TrackNormal).normalized;
                Vector3 rightOnSurf = Vector3.Cross(TrackNormal, fwdOnSurf).normalized;
                float speed = vel.magnitude;

                // Speed-scaled Aerodynamic / Magnetic Downforce (extra strong inside 360-deg vertical loops!)
                bool inLoop = CurrentZone == TrackZoneType.VerticalLoop || Vector3.Dot(TrackNormal, -GravityDirection) < 0.72f;
                float downforceAccel = inLoop
                    ? (42f + 0.016f * speed * speed)
                    : (16f + 0.008f * speed * speed);
                _rb.AddForce(-TrackNormal * (downforceAccel * _rb.mass), ForceMode.Force);

                // Forward Engine & Nitro Thrust
                float maxSpeed = (IsBoosting ? BoostMaxSpeed : BaseMaxSpeed) * _maxSpeedMultiplier;
                if (throttle > 0.01f)
                {
                    if (ForwardSpeed < maxSpeed)
                    {
                        float thrust = EngineForce * throttle + (IsBoosting ? BoostForce : 0f);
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

                // Lateral hover-tire grip (counteracts slide with smooth high-speed drift feel)
                float latVelSurf = Vector3.Dot(vel, rightOnSurf);
                float gripForce = -latVelSurf * LateralGrip * _rb.mass;
                _rb.AddForce(rightOnSurf * gripForce, ForceMode.Force);

                // Steering Yaw Torque (speed-sensitive so tight corners & forks feel crisp)
                float steerScale = Mathf.Clamp01(Mathf.Abs(ForwardSpeed) / 10f);
                float yawDir = ForwardSpeed >= -0.5f ? 1f : -1f;
                _rb.AddTorque(TrackNormal * (steer * yawDir * SteerTorque * steerScale), ForceMode.Force);

                // Smooth PD surface alignment torque (keeps car flush on banked vines, ramps & 360-deg loops!)
                ApplyUpAlignmentTorque(TrackNormal, inLoop ? 26000f : 18000f, 3800f);
            }
            else
            {
                // Airborne control: gentle aero attitude stabilization so jump ramp landings feel awesome!
                Vector3 desiredUp = -GravityDirection;
                ApplyUpAlignmentTorque(desiredUp, 7500f, 2200f);
                _rb.AddTorque(transform.up * (steer * 4500f), ForceMode.Force);
            }

            // 6. Auto-recovery failsafe if ever knocked off-track or stuck
            if (match.Distance > 26f)
            {
                _offTrackTimer += dt;
                if (_offTrackTimer > 1.2f)
                {
                    PlaceOnSpline(CurrentT, 0f, 22f);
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
                    PlaceOnSpline(CurrentT, 0f, 24f);
                    return;
                }
            }
            else
            {
                _stuckTimer = 0f;
            }

            UpdateVisualEffects();
        }

        private void ApplyUpAlignmentTorque(Vector3 targetUp, float kp, float kd)
        {
            Vector3 axis = Vector3.Cross(transform.up, targetUp);
            float sinAngle = axis.magnitude;
            if (sinAngle > 1e-4f)
            {
                axis /= sinAngle;
                float angle = Mathf.Asin(Mathf.Clamp01(sinAngle));
                if (Vector3.Dot(transform.up, targetUp) < 0f) angle = Mathf.PI - angle;
                Vector3 angVelPerp = Vector3.ProjectOnPlane(_rb.angularVelocity, transform.up);
                Vector3 torque = axis * (angle * kp) - angVelPerp * kd;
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
            throttle = 0f;
            steer = 0f;
            boost = false;
            reset = false;

            var kb = Keyboard.current;
            if (kb == null) return;

            if (kb.wKey.isPressed || kb.upArrowKey.isPressed) throttle += 1f;
            if (kb.sKey.isPressed || kb.downArrowKey.isPressed) throttle -= 1f;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) steer += 1f;
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) steer -= 1f;
            boost = kb.spaceKey.isPressed || kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
            reset = kb.rKey.wasPressedThisFrame;
        }

        private void UpdateVisualEffects()
        {
            if (_thrusterMat != null)
            {
                float intensity = IsBoosting ? 4.4f : 1.8f;
                _thrusterMat.SetColor("_EmissionColor", _baseGlowColor * intensity);
            }
            if (_trail != null)
            {
                _trail.emitting = ForwardSpeed > 12f;
                _trail.widthMultiplier = IsBoosting ? 1.10f : 0.45f;
            }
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
