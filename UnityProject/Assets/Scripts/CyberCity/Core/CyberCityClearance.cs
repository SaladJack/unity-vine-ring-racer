using System.Collections.Generic;
using RingRace.Core;
using UnityEngine;

namespace CyberCity.Core
{
    /// <summary>
    /// Fast track-clearance validator sampling the full AntiGravityRingRace topology:
    /// Main VineRingSpline + 2 branching shortcuts + 2 360-deg vertical loops + 4 jump ramps.
    /// Guarantees zero buildings, billboards, or overpass decks clip into the racing track.
    /// </summary>
    public sealed class CyberCityClearance
    {
        private readonly Vector3[] _trackSamples;
        private readonly float[] _sampleRadii;

        public CyberCityClearance(VineRingSpline spline = null, TrackGraph graph = null)
        {
            spline ??= new VineRingSpline();
            graph ??= new TrackGraph(spline);

            var pts = new List<Vector3>(1024);
            var rads = new List<float>(1024);

            // Main ring track (480 samples, half-width 7.5m + guardrail/camera margin)
            for (int i = 0; i < spline.SampleCount; i++)
            {
                SplineFrame f = spline.GetSample(i);
                pts.Add(f.Position + f.Normal * 1.5f);
                rads.Add(11.5f);
            }

            // Shortcut bridges
            foreach (var fk in graph.Forks)
            {
                for (int i = 0; i <= 48; i++)
                {
                    SplineFrame sf = fk.EvaluateFrame(i / 48f);
                    pts.Add(sf.Position + sf.Normal * 1.5f);
                    rads.Add(9.0f);
                }
            }

            // Roller-coaster 360-deg vertical loops (generous clearance tube)
            foreach (var lp in graph.Loops)
            {
                for (int i = 0; i <= 64; i++)
                {
                    SplineFrame lf = lp.EvaluateFullFrame(i / 64f);
                    pts.Add(lf.Position + lf.Normal * 1.5f);
                    rads.Add(10.5f);
                }
            }

            // Jump ramps (elevated arc clearance)
            foreach (var rm in graph.JumpRamps)
            {
                SplineFrame rf = spline.EvaluateFrame(rm.T);
                pts.Add(rf.Position + rf.Normal * (rm.Height + 6.0f));
                rads.Add(13.0f);
            }

            _trackSamples = pts.ToArray();
            _sampleRadii = rads.ToArray();
        }

        public float GetMinSurfaceClearance(Vector3 worldPos)
        {
            float best = float.MaxValue;
            for (int i = 0; i < _trackSamples.Length; i++)
            {
                float d = Vector3.Distance(worldPos, _trackSamples[i]) - _sampleRadii[i];
                if (d < best) best = d;
            }
            return best;
        }

        public bool IsPointClear(Vector3 worldPos, float extraMargin = 4.0f)
        {
            return GetMinSurfaceClearance(worldPos) >= extraMargin;
        }

        public bool IsBoxClear(Bounds bounds, float extraMargin = 4.0f)
        {
            // Check EVERY sampled track/loop/fork/ramp sphere directly against the building AABB
            // so tall skyscrapers can never slip between sparse grid samples!
            Vector3 bMin = bounds.min;
            Vector3 bMax = bounds.max;
            for (int i = 0; i < _trackSamples.Length; i++)
            {
                Vector3 p = _trackSamples[i];
                float r = _sampleRadii[i] + extraMargin;
                float cx = Mathf.Clamp(p.x, bMin.x, bMax.x);
                float cy = Mathf.Clamp(p.y, bMin.y, bMax.y);
                float cz = Mathf.Clamp(p.z, bMin.z, bMax.z);
                float dx = p.x - cx;
                float dy = p.y - cy;
                float dz = p.z - cz;
                if (dx * dx + dy * dy + dz * dz < r * r)
                    return false;
            }
            return true;
        }

        public bool IsSegmentClear(Vector3 a, Vector3 b, float step = 8.0f, float extraMargin = 4.0f)
        {
            float dist = Vector3.Distance(a, b);
            int steps = Mathf.Max(2, Mathf.CeilToInt(dist / step));
            for (int i = 0; i <= steps; i++)
            {
                Vector3 p = Vector3.Lerp(a, b, (float)i / steps);
                if (!IsPointClear(p, extraMargin))
                    return false;
            }
            return true;
        }
    }
}
