using RingRace.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace RingRace.Unity
{
    /// <summary>
    /// 360-degree physics-aware chase camera:
    /// Tracks real Rigidbody hypercar across the giant outward-gravity vine ring,
    /// branching shortcuts, airborne jump arcs, and 360-degree roller-coaster vertical loops!
    /// Dragging the mouse or swiping the screen orbits the camera around the car,
    /// then the view eases back behind the car after the drag ends.
    /// </summary>
    public sealed class RingChaseCamera : MonoBehaviour
    {
        public AntiGravityRacer Target { get; set; }

        private Camera _cam;
        private Vector3 _smoothedUp = Vector3.up;
        private Vector3 _smoothedForward = Vector3.forward;
        private bool _initialized;

        private Vector3 _chasePosition;
        private Quaternion _chaseRotation = Quaternion.identity;
        private float _lookYaw;
        private float _lookPitch;
        private bool _looking;
        private int _lookPointerId = int.MinValue;
        private Vector2 _lookStart;
        private bool _lookDragArmed;

        private const float BaseFov = 65f;
        private const float BoostFov = 80f;
        private const float FollowDistance = 8.4f;
        private const float FollowHeight = 3.3f;
        private const float LookAheadDist = 17.5f;
        private const float LookYawSensitivity = 0.16f;
        private const float LookPitchSensitivity = 0.08f;
        private const float MaxLookYaw = 140f;
        private const float MinLookPitch = -8f;
        private const float MaxLookPitch = 18f;
        private const float LookDragThreshold = 6f;
        private const float MinCameraHeight = 1.8f;

        private void Awake()
        {
            _cam = GetComponent<Camera>();
        }

        public void SnapToTarget()
        {
            if (Target == null) return;
            _smoothedUp = ComputeDesiredUp();
            _smoothedForward = ComputeDesiredForward();
            _lookYaw = 0f;
            _lookPitch = 0f;
            ApplyCameraPose(1f);
            _chasePosition = transform.position;
            _chaseRotation = transform.rotation;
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

            UpdateLookInput(dt);

            Vector3 desiredUp = ComputeDesiredUp();
            float upRate = Target.CurrentZone == TrackZoneType.VerticalLoop ? 11.0f : 7.5f;
            _smoothedUp = Vector3.Slerp(_smoothedUp, desiredUp, 1f - Mathf.Exp(-upRate * dt)).normalized;

            Vector3 desiredFwd = ComputeDesiredForward();
            _smoothedForward = Vector3.Slerp(_smoothedForward, desiredFwd, 1f - Mathf.Exp(-8.5f * dt)).normalized;

            ApplyCameraPose(1f - Mathf.Exp(-12.0f * dt));
            _chasePosition = transform.position;
            _chaseRotation = transform.rotation;
            ApplyLookOrbit();

            if (_cam != null)
            {
                float speedRatio = Mathf.Clamp01(Target.SpeedKmh / 260f);
                float targetFov = Target.IsBoosting ? BoostFov : Mathf.Lerp(BaseFov, BaseFov + 9f, speedRatio);
                _cam.fieldOfView = Mathf.Lerp(_cam.fieldOfView, targetFov, 1f - Mathf.Exp(-6f * dt));
            }
        }

        private void UpdateLookInput(float dt)
        {
            Vector2 delta = Vector2.zero;
            bool held = false;

            var mouse = Mouse.current;
            bool mouseHeld = mouse != null && (mouse.leftButton.isPressed || mouse.rightButton.isPressed);
            if (mouseHeld)
            {
                int mouseId = -1;
                if (!_looking && (mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame))
                {
                    if (!IsPointerOverUi(mouseId))
                    {
                        _lookPointerId = mouseId;
                        _lookStart = mouse.position.ReadValue();
                        _lookDragArmed = false;
                        _looking = true;
                    }
                }

                if (_looking && _lookPointerId == mouseId)
                {
                    held = true;
                    Vector2 pos = mouse.position.ReadValue();
                    if (!_lookDragArmed && (pos - _lookStart).sqrMagnitude >= LookDragThreshold * LookDragThreshold)
                    {
                        _lookDragArmed = true;
                    }
                    if (_lookDragArmed) delta = mouse.delta.ReadValue();
                }
            }
            else if (_lookPointerId < 0)
            {
                _looking = false;
                _lookDragArmed = false;
            }

            var touchscreen = Touchscreen.current;
            if (touchscreen != null)
            {
                foreach (TouchControl touch in touchscreen.touches)
                {
                    if (!touch.press.isPressed && !touch.press.wasReleasedThisFrame) continue;
                    int fingerId = touch.touchId.ReadValue();
                    if (touch.press.wasPressedThisFrame && !_looking && !IsPointerOverUi(fingerId))
                    {
                        _lookPointerId = fingerId;
                        _lookStart = touch.position.ReadValue();
                        _lookDragArmed = false;
                        _looking = true;
                    }

                    if (_looking && _lookPointerId == fingerId && touch.press.isPressed)
                    {
                        held = true;
                        Vector2 pos = touch.position.ReadValue();
                        if (!_lookDragArmed && (pos - _lookStart).sqrMagnitude >= LookDragThreshold * LookDragThreshold)
                        {
                            _lookDragArmed = true;
                        }
                        if (_lookDragArmed) delta = touch.delta.ReadValue();
                    }
                }
            }

            if (held && _lookDragArmed)
            {
                _lookYaw = Mathf.Clamp(_lookYaw + delta.x * LookYawSensitivity, -MaxLookYaw, MaxLookYaw);
                _lookPitch = Mathf.Clamp(_lookPitch - delta.y * LookPitchSensitivity, MinLookPitch, MaxLookPitch);
                return;
            }

            if (!held)
            {
                _looking = false;
                _lookPointerId = int.MinValue;
                _lookDragArmed = false;
            }

            float blend = 1f - Mathf.Exp(-5.5f * dt);
            _lookYaw = Mathf.Lerp(_lookYaw, 0f, blend);
            _lookPitch = Mathf.Lerp(_lookPitch, 0f, blend);
            if (Mathf.Abs(_lookYaw) < 0.05f) _lookYaw = 0f;
            if (Mathf.Abs(_lookPitch) < 0.05f) _lookPitch = 0f;
        }

        private static bool IsPointerOverUi(int pointerId)
        {
            if (EventSystem.current == null) return false;
            return pointerId < 0
                ? EventSystem.current.IsPointerOverGameObject()
                : EventSystem.current.IsPointerOverGameObject(pointerId);
        }

        private void ApplyLookOrbit()
        {
            if (Target == null) return;
            if (Mathf.Abs(_lookYaw) < 0.01f && Mathf.Abs(_lookPitch) < 0.01f)
            {
                transform.position = _chasePosition;
                transform.rotation = _chaseRotation;
                return;
            }

            Vector3 up = _smoothedUp.sqrMagnitude > 1e-6f ? _smoothedUp.normalized : Vector3.up;
            Vector3 pivot = Target.transform.position + up * 1.15f;
            // Orbit from this frame's chase pose. Using the already-orbited transform
            // would apply the look angle again every frame and swing the camera off the car.
            Vector3 fromPivot = _chasePosition - pivot;
            if (fromPivot.sqrMagnitude < 1e-4f) return;

            Vector3 right = Vector3.Cross(up, _smoothedForward);
            if (right.sqrMagnitude < 1e-6f) right = Vector3.Cross(up, Vector3.forward);
            right.Normalize();

            Quaternion orbit = Quaternion.AngleAxis(_lookYaw, up) * Quaternion.AngleAxis(_lookPitch, right);
            Vector3 orbitPos = pivot + orbit * fromPivot;
            float height = Vector3.Dot(orbitPos - Target.transform.position, up);
            if (height < MinCameraHeight)
            {
                orbitPos += up * (MinCameraHeight - height);
            }
            transform.position = orbitPos;
            Vector3 lookDir = (pivot + up * 0.4f) - transform.position;
            if (lookDir.sqrMagnitude > 1e-6f)
            {
                transform.rotation = Quaternion.LookRotation(lookDir.normalized, up);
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

            Vector3 fromPos = _chasePosition.sqrMagnitude > 1e-6f ? _chasePosition : transform.position;
            transform.position = blend >= 0.999f ? desiredPos : Vector3.Lerp(fromPos, desiredPos, blend);
            Vector3 lookDir = (lookTarget - transform.position).normalized;
            if (lookDir.sqrMagnitude > 1e-6f)
            {
                Quaternion desiredRot = Quaternion.LookRotation(lookDir, _smoothedUp);
                Quaternion fromRot = _chaseRotation;
                transform.rotation = blend >= 0.999f ? desiredRot : Quaternion.Slerp(fromRot, desiredRot, blend);
            }
        }
    }
}
