using CyberCity.Core;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace CyberCity.Unity
{
    /// <summary>
    /// Pooled near-field physical traffic vehicle (UE5 CitySample near-field LOD):
    /// - Real Rigidbody + BoxCollider on dedicated CyberTrafficLayer (11)
    /// - 4-corner raycast spring-damper suspension onto CyberCityStaticLayer (12) road/overpass decks
    /// - Force-driven throttle/braking obeying ECS traffic lights & car-following signals
    /// - Seamless ActivateFromEcs / SyncBackToEcs for zero-pop promotion & demotion
    /// </summary>
    [RequireComponent(typeof(Rigidbody), typeof(BoxCollider))]
    public sealed class CyberPhysicsVehicle : MonoBehaviour
    {
        public const int CyberTrafficLayer = 11;
        public const int CyberCityStaticLayer = 12;

        public int BoundVehicleId { get; private set; } = -1;
        public Entity BoundEntity { get; private set; } = Entity.Null;
        public int PoolSlot { get; private set; }
        public bool IsActiveInWorld => gameObject.activeSelf;

        private Rigidbody _rb;
        private BoxCollider _col;
        private MeshFilter _mf;
        private MeshRenderer _mr;
        private MaterialPropertyBlock _mpb;
        private float _targetSpeed;
        private float _roadSurfaceY;
        private bool _shouldStop;

        private static readonly Vector3[] WheelOffsets =
        {
            new Vector3(-0.75f, 0.45f, +1.45f),
            new Vector3(+0.75f, 0.45f, +1.45f),
            new Vector3(-0.75f, 0.45f, -1.45f),
            new Vector3(+0.75f, 0.45f, -1.45f),
        };

        private const float RestLen = 0.65f;
        private const float MaxRay = 1.65f;
        private const float SpringK = 28000f;
        private const float DamperC = 3200f;

        public void Initialize(int poolSlot)
        {
            PoolSlot = poolSlot;
            gameObject.layer = CyberTrafficLayer;
            _rb = GetComponent<Rigidbody>();
            _rb.mass = 1450f;
            _rb.linearDamping = 0.25f;
            _rb.angularDamping = 2.8f;
            _rb.useGravity = true;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

            _col = GetComponent<BoxCollider>();
            _col.size = new Vector3(1.9f, 1.35f, 4.5f);
            _col.center = new Vector3(0f, 0.72f, 0f);

            var meshGo = new GameObject("MeshLOD0");
            meshGo.layer = CyberTrafficLayer;
            meshGo.transform.SetParent(transform, false);
            _mf = meshGo.AddComponent<MeshFilter>();
            _mr = meshGo.AddComponent<MeshRenderer>();
            _mpb = new MaterialPropertyBlock();

            gameObject.SetActive(false);
        }

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        public void ActivateFromEcs(Entity entity, in TrafficVehicleComponent state, Mesh lod0Mesh, Material[] mats, Color tint)
        {
            BoundEntity = entity;
            BoundVehicleId = state.VehicleId;
            _mf.sharedMesh = lod0Mesh;
            _mr.sharedMaterials = mats;
            _mpb.SetColor(BaseColorId, tint);
            _mr.SetPropertyBlock(_mpb, 0);

            _col.size = state.VariantIndex == 2
                ? new Vector3(2.35f, 2.5f, 7.0f)
                : state.VariantIndex == 1
                    ? new Vector3(2.05f, 2.0f, 5.2f)
                    : new Vector3(1.9f, 1.35f, 4.5f);
            _col.center = new Vector3(0f, _col.size.y * 0.5f + 0.08f, 0f);

            _roadSurfaceY = state.Position.y;
            transform.position = (Vector3)state.Position + Vector3.up * 0.12f;
            transform.rotation = state.Rotation;
            _rb.position = transform.position;
            _rb.rotation = transform.rotation;
            _rb.linearVelocity = state.Velocity;
            _rb.angularVelocity = Vector3.zero;
            _targetSpeed = state.Speed;
            _shouldStop = state.IsStoppedForLight != 0 || state.IsYieldingToLeader != 0;

            gameObject.SetActive(true);
        }

        public void StepPhysics(in TrafficVehicleComponent ecsState, ref CityGraphBlob graph, float dt)
        {
            if (!IsActiveInWorld || dt <= 0f) return;

            int laneIdx = math.clamp(ecsState.LaneIndex, 0, graph.Lanes.Length - 1);
            var lane = graph.Lanes[laneIdx];
            _roadSurfaceY = lane.StartPos.y;
            _shouldStop = ecsState.IsStoppedForLight != 0 || ecsState.IsYieldingToLeader != 0;
            _targetSpeed = _shouldStop ? 0f : math.min(ecsState.DesiredSpeed, lane.SpeedLimit);

            // 1. 4-corner raycast wheel suspension onto CyberCityStaticLayer (with ground-plane safety fallback)
            int staticMask = 1 << CyberCityStaticLayer;
            Vector3 up = Vector3.up;
            int grounded = 0;

            for (int i = 0; i < WheelOffsets.Length; i++)
            {
                Vector3 wp = transform.TransformPoint(WheelOffsets[i]);
                float hitDist;
                Vector3 hitNormal = up;
                if (Physics.Raycast(wp, -transform.up, out RaycastHit hit, MaxRay, staticMask, QueryTriggerInteraction.Ignore))
                {
                    hitDist = hit.distance;
                    hitNormal = hit.normal;
                    grounded++;
                }
                else
                {
                    // Fallback support against exact lane deck elevation so pooled cars never fall between collider seams
                    float localH = wp.y - _roadSurfaceY;
                    if (localH <= MaxRay)
                    {
                        hitDist = Mathf.Max(0.05f, localH);
                        grounded++;
                    }
                    else
                    {
                        continue;
                    }
                }

                float comp = Mathf.Max(0f, RestLen - hitDist);
                float vAlong = Vector3.Dot(_rb.GetPointVelocity(wp), hitNormal);
                float force = Mathf.Max(0f, comp * SpringK - vAlong * DamperC);
                _rb.AddForceAtPosition(hitNormal * force, wp, ForceMode.Force);
            }

            // 2. Stabilize upright orientation gently
            Vector3 tiltAxis = Vector3.Cross(transform.up, Vector3.up);
            _rb.AddTorque(tiltAxis * 4500f - _rb.angularVelocity * 1200f, ForceMode.Force);

            // 3. Lane steering lookahead torque
            float lookDist = Mathf.Clamp(ecsState.DistanceAlongLane + 10.0f, 0f, lane.Length);
            Vector3 targetPt = math.lerp(lane.StartPos, lane.EndPos, lookDist / math.max(0.1f, lane.Length));
            Vector3 toTarget = targetPt - transform.position;
            toTarget.y = 0f;
            if (toTarget.sqrMagnitude > 0.25f)
            {
                Vector3 desiredFwd = toTarget.normalized;
                float steerAngle = Vector3.SignedAngle(transform.forward, desiredFwd, Vector3.up);
                float yawTorque = Mathf.Clamp(steerAngle / 28f, -1f, 1f) * 8500f;
                _rb.AddTorque(Vector3.up * yawTorque, ForceMode.Force);
            }

            // 4. Longitudinal drive / brake force obeying ECS signals
            float fwdSpeed = Vector3.Dot(_rb.linearVelocity, transform.forward);
            float speedErr = _targetSpeed - fwdSpeed;
            float driveAccel = _shouldStop
                ? Mathf.Clamp(speedErr * 5.0f, -12f, 0f)
                : Mathf.Clamp(speedErr * 2.6f, -10f, 6.5f);
            if (grounded > 0)
            {
                _rb.AddForce(transform.forward * (driveAccel * _rb.mass), ForceMode.Force);
                // Cancel excessive lateral slip
                Vector3 latVel = Vector3.Dot(_rb.linearVelocity, transform.right) * transform.right;
                _rb.AddForce(-latVel * (_rb.mass * 4.2f), ForceMode.Force);
            }
        }

        public void SyncBackToEcs(ref TrafficVehicleComponent ecsState, ref CityGraphBlob graph)
        {
            ecsState.Position = _rb.position;
            ecsState.Rotation = _rb.rotation;
            ecsState.Velocity = _rb.linearVelocity;
            float fwdSpeed = Mathf.Max(0f, Vector3.Dot(_rb.linearVelocity, transform.forward));
            ecsState.Speed = fwdSpeed;

            // Project physical position back onto current lane so demotion never pops!
            int laneIdx = math.clamp(ecsState.LaneIndex, 0, graph.Lanes.Length - 1);
            var lane = graph.Lanes[laneIdx];
            float3 delta = (float3)_rb.position - lane.StartPos;
            float proj = math.dot(delta, lane.Tangent);
            if (proj >= lane.Length && lane.NextLaneCount > 0 && lane.NextLane0 >= 0)
            {
                ecsState.LaneIndex = lane.NextLane0;
                var nextLane = graph.Lanes[lane.NextLane0];
                ecsState.DistanceAlongLane = math.clamp(math.dot((float3)_rb.position - nextLane.StartPos, nextLane.Tangent), 0f, nextLane.Length - 0.1f);
            }
            else
            {
                ecsState.DistanceAlongLane = math.clamp(proj, 0f, math.max(0.1f, lane.Length - 0.1f));
            }
        }

        public void Deactivate()
        {
            BoundEntity = Entity.Null;
            BoundVehicleId = -1;
            gameObject.SetActive(false);
        }
    }
}
