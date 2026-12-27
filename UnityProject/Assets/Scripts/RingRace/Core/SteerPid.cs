using UnityEngine;

namespace RingRace.Core
{
    /// <summary>
    /// Steering PID. Proportional gain turns toward the error, integral gain removes a
    /// lingering bias, and derivative gain damps the measured turn rate so the car
    /// settles instead of weaving across the lane.
    /// </summary>
    public sealed class SteerPid
    {
        public float Kp;
        public float Ki;
        public float Kd;
        public float IntegralLimit = 1.25f;
        public float OutputLimit = 1f;

        private float _integral;

        public SteerPid(float kp, float ki, float kd)
        {
            Kp = kp;
            Ki = ki;
            Kd = kd;
        }

        public float Integral => _integral;

        public void Reset()
        {
            _integral = 0f;
        }

        /// <param name="error">Positive error asks for a positive steer command.</param>
        /// <param name="measuredRate">Positive rate means the car is already turning toward positive steer.</param>
        public float Step(float error, float measuredRate, float dt)
        {
            if (dt <= 0f) return 0f;

            _integral = Mathf.Clamp(_integral + error * dt, -IntegralLimit, IntegralLimit);
            float output = Kp * error + Ki * _integral - Kd * measuredRate;
            return Mathf.Clamp(output, -OutputLimit, OutputLimit);
        }
    }
}
