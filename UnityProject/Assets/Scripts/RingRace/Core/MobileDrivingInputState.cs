using UnityEngine;

namespace RingRace.Core
{
    /// <summary>
    /// Thread-safe, zero-allocation mobile touch driving input container that merges cleanly
    /// with desktop keyboard input for <see cref="RingRace.Unity.AntiGravityRacer"/>.
    /// </summary>
    public sealed class MobileDrivingInputState
    {
        public bool SteerLeftHeld { get; set; }
        public bool SteerRightHeld { get; set; }

        /// <summary>
        /// Continuous analog steering from a touch steering pad (-1 = full left, +1 = full right).
        /// Takes precedence over discrete left/right flags when non-zero.
        /// </summary>
        public float AnalogSteer { get; set; }

        public bool ThrottleHeld { get; set; }
        public bool BrakeHeld { get; set; }
        public bool BoostHeld { get; set; }

        private bool _resetPending;

        public bool HasResetPending => _resetPending;

        public bool HasManualDrivingInput =>
            SteerLeftHeld ||
            SteerRightHeld ||
            Mathf.Abs(AnalogSteer) > 0.05f ||
            ThrottleHeld ||
            BrakeHeld ||
            BoostHeld;

        public void RequestReset()
        {
            _resetPending = true;
        }

        public bool ConsumeReset()
        {
            if (!_resetPending) return false;
            _resetPending = false;
            return true;
        }

        public void Clear()
        {
            SteerLeftHeld = false;
            SteerRightHeld = false;
            AnalogSteer = 0f;
            ThrottleHeld = false;
            BrakeHeld = false;
            BoostHeld = false;
            _resetPending = false;
        }

        public float ComputeTouchThrottle()
        {
            float t = 0f;
            if (ThrottleHeld) t += 1f;
            if (BrakeHeld) t -= 1f;
            return t;
        }

        public float ComputeTouchSteer()
        {
            if (Mathf.Abs(AnalogSteer) > 0.001f)
            {
                return Mathf.Clamp(AnalogSteer, -1f, 1f);
            }

            float s = 0f;
            if (SteerRightHeld) s += 1f;
            if (SteerLeftHeld) s -= 1f;
            return s;
        }

        public void CombineWithKeyboard(
            float kbThrottle,
            float kbSteer,
            bool kbBoost,
            bool kbReset,
            out float throttle,
            out float steer,
            out bool boost,
            out bool reset)
        {
            throttle = Mathf.Clamp(kbThrottle + ComputeTouchThrottle(), -1f, 1f);
            steer = Mathf.Clamp(kbSteer + ComputeTouchSteer(), -1f, 1f);
            boost = kbBoost || BoostHeld;
            reset = kbReset || ConsumeReset();
        }
    }
}
