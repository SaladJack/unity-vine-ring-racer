using UnityEngine;

namespace RingRace.Core
{
    /// <summary>
    /// Maps a steering-pad press into -1..1. Local X is measured from the rect pivot,
    /// so the left half is negative only after subtracting the rect center.
    /// </summary>
    public static class SteeringPadMath
    {
        public static float Normalize(float localX, float rectCenterX, float halfWidth)
        {
            float halfW = Mathf.Max(1f, halfWidth);
            float normalized = Mathf.Clamp((localX - rectCenterX) / halfW, -1f, 1f);
            float abs = Mathf.Abs(normalized);
            if (abs < 0.06f) return 0f;
            return Mathf.Sign(normalized) * Mathf.Clamp01((abs - 0.06f) / 0.55f);
        }
    }
}
