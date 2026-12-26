using System;
using UnityEngine;

namespace RingRace.Core
{
    public readonly struct SplineFrame
    {
        public readonly float T;
        public readonly Vector3 Position;
        public readonly Vector3 Tangent;
        public readonly Vector3 Normal;
        public readonly Vector3 Right;
        public readonly Vector3 GravityDir;

        public SplineFrame(float t, Vector3 position, Vector3 tangent, Vector3 normal, Vector3 right, Vector3 gravityDir)
        {
            T = t;
            Position = position;
            Tangent = tangent;
            Normal = normal;
            Right = right;
            GravityDir = gravityDir;
        }
    }

    public readonly struct ClosestSampleResult
    {
        public readonly int SampleIndex;
        public readonly float T;
        public readonly SplineFrame Frame;
        public readonly float LateralOffset;
        public readonly float VerticalOffset;
        public readonly float Distance;

        public ClosestSampleResult(int sampleIndex, float t, SplineFrame frame, float lateralOffset, float verticalOffset, float distance)
        {
            SampleIndex = sampleIndex;
            T = t;
            Frame = frame;
            LateralOffset = lateralOffset;
            VerticalOffset = verticalOffset;
            Distance = distance;
        }
    }

    /// <summary>
    /// Closed 3D vine-like winding track along the inner surface of a giant vertical ring in the XY plane.
    /// Gravity always points radially outward (+XY away from the ring center axis (0,0,z)).
    /// </summary>
    public sealed class VineRingSpline
    {
        public const float DefaultBaseRadius = 150f;
        public const float DefaultTrackWidth = 15f;
        public const int DefaultSampleCount = 480;

        public float BaseRadius { get; }
        public float TrackWidth { get; }
        public int SampleCount { get; }
        public float TotalLength { get; }

        private readonly SplineFrame[] _samples;

        public VineRingSpline(float baseRadius = DefaultBaseRadius, float trackWidth = DefaultTrackWidth, int sampleCount = DefaultSampleCount)
        {
            BaseRadius = baseRadius;
            TrackWidth = trackWidth;
            SampleCount = Math.Max(64, sampleCount);
            _samples = new SplineFrame[SampleCount];

            for (int i = 0; i < SampleCount; i++)
            {
                float t = (float)i / SampleCount;
                _samples[i] = EvaluateFrame(t);
            }

            float len = 0f;
            for (int i = 0; i < SampleCount; i++)
            {
                int next = (i + 1) % SampleCount;
                len += Vector3.Distance(_samples[i].Position, _samples[next].Position);
            }
            TotalLength = len;
        }

        public static float Repeat01(float t)
        {
            float r = t % 1f;
            return r < 0f ? r + 1f : r;
        }

        /// <summary>
        /// Outward centrifugal gravity direction: always points radially away from the ring Z-axis (0, 0, p.z).
        /// </summary>
        public static Vector3 GetOutwardGravityDirection(Vector3 worldPos)
        {
            Vector3 radial = new Vector3(worldPos.x, worldPos.y, 0f);
            float sqrMag = radial.sqrMagnitude;
            if (sqrMag < 1e-8f)
            {
                return Vector3.down;
            }
            return radial / Mathf.Sqrt(sqrMag);
        }

        /// <summary>
        /// Evaluates the closed vine centerline position for t in [0, 1).
        /// Starts at bottom of the vertical ring (theta = -PI/2) so t=0 begins at the bottom driving upward-right!
        /// </summary>
        public Vector3 EvaluatePosition(float t)
        {
            float u = Repeat01(t);
            float theta = u * Mathf.PI * 2f - Mathf.PI * 0.5f;

            float r = BaseRadius
                      + 12f * Mathf.Sin(4f * theta + 0.3f)
                      + 6f * Mathf.Cos(6f * theta - 0.5f);

            float z = 26f * Mathf.Sin(3f * theta)
                      + 14f * Mathf.Cos(5f * theta + 0.6f)
                      + 7f * Mathf.Sin(7f * theta - 0.4f);

            return new Vector3(r * Mathf.Cos(theta), r * Mathf.Sin(theta), z);
        }

        public SplineFrame EvaluateFrame(float t)
        {
            float u = Repeat01(t);
            const float eps = 1e-4f;

            Vector3 pos = EvaluatePosition(u);
            Vector3 pPrev = EvaluatePosition(u - eps);
            Vector3 pNext = EvaluatePosition(u + eps);

            Vector3 tangent = (pNext - pPrev).normalized;
            Vector3 gravityDir = GetOutwardGravityDirection(pos);
            Vector3 inwardUp = -gravityDir;

            // Project inward radial direction orthogonal to tangent
            Vector3 baseNormal = inwardUp - Vector3.Dot(inwardUp, tangent) * tangent;
            if (baseNormal.sqrMagnitude < 1e-6f)
            {
                baseNormal = Vector3.Cross(tangent, Vector3.forward);
            }
            baseNormal.Normalize();

            // Subtle natural banking into lateral Z turns while keeping normal strongly inward
            float theta = u * Mathf.PI * 2f - Mathf.PI * 0.5f;
            float zSecondDeriv =
                -26f * 9f * Mathf.Sin(3f * theta)
                - 14f * 25f * Mathf.Cos(5f * theta + 0.6f)
                - 7f * 49f * Mathf.Sin(7f * theta - 0.4f);
            float bankRad = Mathf.Clamp(zSecondDeriv * 0.00035f, -0.20f, 0.20f);

            Vector3 normal = (Quaternion.AngleAxis(bankRad * Mathf.Rad2Deg, tangent) * baseNormal).normalized;
            // Ensure normal strictly faces inward toward ring center
            if (Vector3.Dot(normal, inwardUp) < 0f)
            {
                normal = -normal;
            }

            // Unity left-handed basis: Cross(Up, Forward) = Right
            Vector3 right = Vector3.Cross(normal, tangent).normalized;
            normal = Vector3.Cross(tangent, right).normalized;

            return new SplineFrame(u, pos, tangent, normal, right, gravityDir);
        }

        public SplineFrame GetSample(int index)
        {
            int idx = ((index % SampleCount) + SampleCount) % SampleCount;
            return _samples[idx];
        }

        public ClosestSampleResult FindClosestSample(Vector3 worldPos, int hintIndex = -1)
        {
            int bestIdx = 0;
            float bestSqrDist = float.MaxValue;

            if (hintIndex >= 0)
            {
                int center = ((hintIndex % SampleCount) + SampleCount) % SampleCount;
                const int window = 28;
                for (int offset = -window; offset <= window; offset++)
                {
                    int idx = ((center + offset) % SampleCount + SampleCount) % SampleCount;
                    float sqr = (_samples[idx].Position - worldPos).sqrMagnitude;
                    if (sqr < bestSqrDist)
                    {
                        bestSqrDist = sqr;
                        bestIdx = idx;
                    }
                }
            }

            // Fallback to full scan if no hint or far from hint
            if (hintIndex < 0 || bestSqrDist > 900f)
            {
                bestSqrDist = float.MaxValue;
                for (int i = 0; i < SampleCount; i++)
                {
                    float sqr = (_samples[i].Position - worldPos).sqrMagnitude;
                    if (sqr < bestSqrDist)
                    {
                        bestSqrDist = sqr;
                        bestIdx = i;
                    }
                }
            }

            // Sub-sample refinement along tangent
            SplineFrame baseFrame = _samples[bestIdx];
            Vector3 delta = worldPos - baseFrame.Position;
            float along = Vector3.Dot(delta, baseFrame.Tangent);
            float approxSegLen = TotalLength / SampleCount;
            float dt = Mathf.Clamp(along / Mathf.Max(0.01f, approxSegLen), -0.6f, 0.6f) / SampleCount;
            float refinedT = Repeat01(baseFrame.T + dt);

            SplineFrame refinedFrame = EvaluateFrame(refinedT);
            Vector3 refinedDelta = worldPos - refinedFrame.Position;
            float lateral = Vector3.Dot(refinedDelta, refinedFrame.Right);
            float vertical = Vector3.Dot(refinedDelta, refinedFrame.Normal);
            float dist = refinedDelta.magnitude;

            int refinedIdx = Mathf.FloorToInt(refinedT * SampleCount) % SampleCount;
            return new ClosestSampleResult(refinedIdx, refinedT, refinedFrame, lateral, vertical, dist);
        }
    }
}
