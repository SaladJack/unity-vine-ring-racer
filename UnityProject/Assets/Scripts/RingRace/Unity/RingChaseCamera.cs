using RingRace.Core;
using UnityEngine;

namespace RingRace.Unity
{
    /// <summary>
    /// 360-degree physics-aware chase camera:
    /// Tracks real Rigidbody hypercar across the giant outward-gravity vine ring,
    /// branching shortcuts, airborne jump arcs, and 360-degree roller-coaster vertical loops!
    /// </summary>
    public sealed class RingChaseCamera : MonoBehaviour
    {
        public AntiGravityRacer Target { get; set; }

        private Camera _cam;
        private Vector3 _smoothedUp = Vector3.up;
        private Vector3 _smoothedForward = Vector3.forward;
        private bool _initialized;

        private const float BaseFov = 65f;
        private const float BoostFov = 80f;
        private const float FollowDistance = 8.4f;
        private const float FollowHeight = 3.3f;
        private const float LookAheadDist = 17.5f;

        private void Awake()
        {
            _cam = GetComponent<Camera>();
        }

        public void SnapToTarget()
        {
            if (Target == null) return;
            _smoothedUp = ComputeDesiredUp();
            _smoothedForward = ComputeDesiredForward();
            ApplyCameraPose(1f);
            _initialized = true;
        }

        public void StepCamera(float dt)
        {
            if (Target == null) return;
            if (!_initialized)
            {
                SnapToTarget();
                return;
            }

            Vector3 desiredUp = ComputeDesiredUp();
            float upRate = Target.CurrentZone == TrackZoneType.VerticalLoop ? 11.0f : 7.5f;
            _smoothedUp = Vector3.Slerp(_smoothedUp, desiredUp, 1f - Mathf.Exp(-upRate * dt)).normalized;

            Vector3 desiredFwd = ComputeDesiredForward();
            _smoothedForward = Vector3.Slerp(_smoothedForward, desiredFwd, 1f - Mathf.Exp(-8.5f * dt)).normalized;

            ApplyCameraPose(1f - Mathf.Exp(-12.0f * dt));

            if (_cam != null)
            {
                float speedRatio = Mathf.Clamp01(Target.SpeedKmh / 260f);
                float targetFov = Target.IsBoosting ? BoostFov : Mathf.Lerp(BaseFov, BaseFov + 9f, speedRatio);
                _cam.fieldOfView = Mathf.Lerp(_cam.fieldOfView, targetFov, 1f - Mathf.Exp(-6f * dt));
            }
        }

        private Vector3 ComputeDesiredUp()
        {
            if (Target.CurrentZone == TrackZoneType.VerticalLoop)
            {
                // Follow the 360-degree vertical loop normal so the loop feels exhilarating!
                return Target.TrackNormal.sqrMagnitude > 1e-6f ? Target.TrackNormal.normalized : Target.transform.up;
            }
            Vector3 inward = -VineRingSpline.GetOutwardGravityDirection(Target.transform.position);
            Vector3 blended = Vector3.Slerp(inward, Target.TrackNormal, 0.55f);
            return blended.sqrMagnitude > 1e-6f ? blended.normalized : Target.TrackNormal;
        }

        private Vector3 ComputeDesiredForward()
        {
            if (Target.Body != null && Target.Body.linearVelocity.sqrMagnitude > 36f)
            {
                return Vector3.Slerp(Target.transform.forward, Target.Body.linearVelocity.normalized, 0.45f).normalized;
            }
            return Target.transform.forward.sqrMagnitude > 1e-6f ? Target.transform.forward : Target.TrackForward;
        }

        private void ApplyCameraPose(float blend)
        {
            Vector3 desiredPos = Target.transform.position - _smoothedForward * FollowDistance + _smoothedUp * FollowHeight;
            Vector3 lookTarget = Target.transform.position + _smoothedForward * LookAheadDist + _smoothedUp * 2.4f;

            transform.position = blend >= 0.999f ? desiredPos : Vector3.Lerp(transform.position, desiredPos, blend);
            Vector3 lookDir = (lookTarget - transform.position).normalized;
            if (lookDir.sqrMagnitude > 1e-6f)
            {
                Quaternion desiredRot = Quaternion.LookRotation(lookDir, _smoothedUp);
                transform.rotation = blend >= 0.999f ? desiredRot : Quaternion.Slerp(transform.rotation, desiredRot, blend);
            }
        }
    }
}
