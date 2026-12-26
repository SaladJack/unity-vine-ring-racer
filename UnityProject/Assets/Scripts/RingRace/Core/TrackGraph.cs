using System;
using System.Collections.Generic;
using UnityEngine;

namespace RingRace.Core
{
    public enum TrackZoneType
    {
        MainTrack = 0,
        Shortcut = 1,
        VerticalLoop = 2,
    }

    public sealed class ForkBranch
    {
        public readonly int Id;
        public readonly string Name;
        public readonly float TStart;
        public readonly float TEnd;
        public readonly float SideSign; // -1 = LEFT, +1 = RIGHT
        public readonly float ElevationBoost;
        public readonly float Width;
        public readonly float SignpostT;

        public readonly float MainArcLength;
        public readonly float ShortcutArcLength;

        private readonly VineRingSpline _main;
        private readonly Vector3 _p0;
        private readonly Vector3 _p1;
        private readonly Vector3 _m0;
        private readonly Vector3 _m1;
        private readonly SplineFrame[] _samples;
        private const int Samples = 64;

        public ForkBranch(VineRingSpline main, int id, string name, float t0, float t1, float sideSign, float elevBoost, float width, float signT)
        {
            _main = main;
            Id = id;
            Name = name;
            TStart = t0;
            TEnd = t1;
            SideSign = sideSign;
            ElevationBoost = elevBoost;
            Width = width;
            SignpostT = signT;

            SplineFrame f0 = main.EvaluateFrame(t0);
            SplineFrame f1 = main.EvaluateFrame(t1);
            _p0 = f0.Position + f0.Right * (sideSign * 2.6f);
            _p1 = f1.Position + f1.Right * (sideSign * 2.6f);
            float chord = Vector3.Distance(_p0, _p1);
            _m0 = f0.Tangent * (chord * 0.72f);
            _m1 = f1.Tangent * (chord * 0.72f);

            _samples = new SplineFrame[Samples + 1];
            float scLen = 0f;
            for (int i = 0; i <= Samples; i++)
            {
                float s = (float)i / Samples;
                _samples[i] = EvaluateFrame(s);
                if (i > 0) scLen += Vector3.Distance(_samples[i].Position, _samples[i - 1].Position);
            }
            ShortcutArcLength = scLen;

            float mainLen = 0f;
            Vector3 prev = main.EvaluatePosition(t0);
            for (int i = 1; i <= Samples; i++)
            {
                float t = Mathf.Lerp(t0, t1, (float)i / Samples);
                Vector3 cur = main.EvaluatePosition(t);
                mainLen += Vector3.Distance(cur, prev);
                prev = cur;
            }
            MainArcLength = mainLen;
        }

        public Vector3 EvaluatePosition(float s)
        {
            s = Mathf.Clamp01(s);
            float s2 = s * s;
            float s3 = s2 * s;
            Vector3 basePos =
                _p0 * (2f * s3 - 3f * s2 + 1f) +
                _m0 * (s3 - 2f * s2 + s) +
                _p1 * (-2f * s3 + 3f * s2) +
                _m1 * (s3 - s2);
            float sinPi = Mathf.Sin(Mathf.PI * s);
            float lift = sinPi * sinPi * ElevationBoost;
            Vector3 inward = -VineRingSpline.GetOutwardGravityDirection(basePos);
            return basePos + inward * lift;
        }

        public SplineFrame EvaluateFrame(float s)
        {
            s = Mathf.Clamp01(s);
            const float eps = 1e-3f;
            float s0 = Mathf.Max(0f, s - eps);
            float s1 = Mathf.Min(1f, s + eps);
            Vector3 pos = EvaluatePosition(s);
            Vector3 tangent = (EvaluatePosition(s1) - EvaluatePosition(s0)).normalized;
            Vector3 gravity = VineRingSpline.GetOutwardGravityDirection(pos);
            Vector3 inward = -gravity;
            Vector3 normal = (inward - tangent * Vector3.Dot(inward, tangent)).normalized;
            Vector3 right = Vector3.Cross(normal, tangent).normalized;
            normal = Vector3.Cross(tangent, right).normalized;
            float mappedT = Mathf.Lerp(TStart, TEnd, s);
            return new SplineFrame(mappedT, pos, tangent, normal, right, gravity);
        }

        public bool FindClosest(Vector3 worldPos, out float bestS, out SplineFrame bestFrame, out float lateral, out float vertical, out float dist)
        {
            return FindClosest(worldPos, false, 0f, out bestS, out bestFrame, out lateral, out vertical, out dist);
        }

        public bool FindClosest(Vector3 worldPos, bool alreadyInShortcut, float prevS, out float bestS, out SplineFrame bestFrame, out float lateral, out float vertical, out float dist)
        {
            int startIdx = 0;
            int endIdx = Samples;
            if (alreadyInShortcut)
            {
                int prevIdx = Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(prevS) * Samples), 0, Samples);
                startIdx = Mathf.Max(0, prevIdx - 4);
                endIdx = Mathf.Min(Samples, prevIdx + 14);
            }

            int bestIdx = startIdx;
            float bestSqr = float.MaxValue;
            for (int i = startIdx; i <= endIdx; i++)
            {
                float sqr = (_samples[i].Position - worldPos).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    bestIdx = i;
                }
            }

            bestS = (float)bestIdx / Samples;
            bestFrame = _samples[bestIdx];
            Vector3 delta = worldPos - bestFrame.Position;
            float along = Vector3.Dot(delta, bestFrame.Tangent);
            float segLen = ShortcutArcLength / Samples;
            bestS = Mathf.Clamp01(bestS + Mathf.Clamp(along / Mathf.Max(0.1f, segLen), -0.6f, 0.6f) / Samples);
            bestFrame = EvaluateFrame(bestS);
            delta = worldPos - bestFrame.Position;
            lateral = Vector3.Dot(delta, bestFrame.Right);
            vertical = Vector3.Dot(delta, bestFrame.Normal);
            dist = delta.magnitude;
            if (alreadyInShortcut)
            {
                return dist < 11f && Mathf.Abs(lateral) < Width * 0.72f;
            }
            return dist < 14f;
        }
    }

    public sealed class LoopSection
    {
        public readonly int Id;
        public readonly float TEntry;
        public readonly float Radius;
        public readonly float Width;
        public readonly float EntryLat;
        public readonly float ExitLat;
        public readonly float MergeDt;
        public readonly float LoopArcLength;

        private readonly VineRingSpline _main;
        private readonly SplineFrame _entryFrame;
        private readonly SplineFrame[] _samples;
        private const int LoopSamples = 72;
        private const int MergeSamples = 20;

        public LoopSection(VineRingSpline main, int id, float tEntry, float radius, float width, float entryLat, float exitLat, float mergeDt)
        {
            _main = main;
            Id = id;
            TEntry = tEntry;
            Radius = radius;
            Width = width;
            EntryLat = entryLat;
            ExitLat = exitLat;
            MergeDt = mergeDt;
            _entryFrame = main.EvaluateFrame(tEntry);

            _samples = new SplineFrame[LoopSamples + MergeSamples + 1];
            float len = 0f;
            for (int i = 0; i <= LoopSamples; i++)
            {
                _samples[i] = EvaluateLoopFrame((float)i / LoopSamples);
                if (i > 0) len += Vector3.Distance(_samples[i].Position, _samples[i - 1].Position);
            }
            LoopArcLength = len;
            for (int j = 1; j <= MergeSamples; j++)
            {
                _samples[LoopSamples + j] = EvaluateMergeFrame((float)j / MergeSamples);
            }
        }

        public SplineFrame EvaluateLoopFrame(float u)
        {
            u = Mathf.Clamp01(u);
            Vector3 P0 = _entryFrame.Position;
            Vector3 T0 = _entryFrame.Tangent;
            Vector3 N0 = _entryFrame.Normal;
            Vector3 R0 = _entryFrame.Right;

            float ang = u * Mathf.PI * 2f;
            float smoothU = 3f * u * u - 2f * u * u * u;
            float lat = Mathf.Lerp(EntryLat, ExitLat, smoothU);
            float fwd = Radius * Mathf.Sin(ang);
            float up = Radius * (1f - Mathf.Cos(ang));
            Vector3 pos = P0 + T0 * fwd + N0 * up + R0 * lat;

            float latDeriv = (ExitLat - EntryLat) * (6f * u - 6f * u * u) / (2f * Mathf.PI);
            Vector3 tangent = (T0 * (Radius * Mathf.Cos(ang)) + N0 * (Radius * Mathf.Sin(ang)) + R0 * latDeriv).normalized;
            Vector3 inwardLoop = -T0 * Mathf.Sin(ang) + N0 * Mathf.Cos(ang);
            Vector3 right = Vector3.Cross(inwardLoop, tangent).normalized;
            Vector3 normal = Vector3.Cross(tangent, right).normalized;
            Vector3 gravity = VineRingSpline.GetOutwardGravityDirection(pos);
            float mappedT = VineRingSpline.Repeat01(TEntry + u * 0.012f);
            return new SplineFrame(mappedT, pos, tangent, normal, right, gravity);
        }

        public SplineFrame EvaluateMergeFrame(float s)
        {
            s = Mathf.Clamp01(s);
            float smoothS = 3f * s * s - 2f * s * s * s;
            float tCur = VineRingSpline.Repeat01(TEntry + MergeDt * s);
            SplineFrame mf = _main.EvaluateFrame(tCur);
            float lat = ExitLat * (1f - smoothS);
            Vector3 pos = mf.Position + mf.Right * lat;
            return new SplineFrame(tCur, pos, mf.Tangent, mf.Normal, mf.Right, mf.GravityDir);
        }

        public SplineFrame EvaluateFullFrame(float progress01)
        {
            progress01 = Mathf.Clamp01(progress01);
            float split = (float)LoopSamples / (LoopSamples + MergeSamples);
            if (progress01 <= split)
            {
                return EvaluateLoopFrame(progress01 / split);
            }
            return EvaluateMergeFrame((progress01 - split) / (1f - split));
        }

        public bool FindClosest(Vector3 worldPos, out float progress01, out SplineFrame bestFrame, out float lateral, out float vertical, out float dist)
        {
            int bestIdx = 0;
            float bestSqr = float.MaxValue;
            for (int i = 0; i < _samples.Length; i++)
            {
                float sqr = (_samples[i].Position - worldPos).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    bestIdx = i;
                }
            }
            progress01 = (float)bestIdx / (_samples.Length - 1);
            bestFrame = _samples[bestIdx];
            Vector3 delta = worldPos - bestFrame.Position;
            lateral = Vector3.Dot(delta, bestFrame.Right);
            vertical = Vector3.Dot(delta, bestFrame.Normal);
            dist = delta.magnitude;
            return dist < 12f && Mathf.Abs(vertical) < 5.5f && Mathf.Abs(lateral) < Width * 0.72f;
        }

        public bool FindClosest(
            Vector3 worldPos,
            bool alreadyInLoop,
            float prevProgress01,
            Vector3 carForward,
            out float progress01,
            out SplineFrame bestFrame,
            out float lateral,
            out float vertical,
            out float dist)
        {
            int maxIdx = _samples.Length - 1;
            int startIdx;
            int endIdx;

            if (alreadyInLoop)
            {
                int prevIdx = Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(prevProgress01) * maxIdx), 0, maxIdx);
                startIdx = Mathf.Max(0, prevIdx - 4);
                endIdx = Mathf.Min(maxIdx, prevIdx + 20);
            }
            else
            {
                startIdx = 0;
                endIdx = Mathf.Min(maxIdx, 12);
            }

            int bestIdx = startIdx;
            float bestSqr = float.MaxValue;
            for (int i = startIdx; i <= endIdx; i++)
            {
                float sqr = (_samples[i].Position - worldPos).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    bestIdx = i;
                }
            }

            progress01 = (float)bestIdx / maxIdx;
            bestFrame = _samples[bestIdx];
            Vector3 delta = worldPos - bestFrame.Position;
            lateral = Vector3.Dot(delta, bestFrame.Right);
            vertical = Vector3.Dot(delta, bestFrame.Normal);
            dist = delta.magnitude;

            if (alreadyInLoop)
            {
                return dist < 16f && Mathf.Abs(vertical) < 7.0f && Mathf.Abs(lateral) < Width * 0.92f;
            }

            return bestIdx <= 12
                   && progress01 <= 0.13f
                   && Vector3.Dot(carForward, bestFrame.Tangent) > 0.35f
                   && dist < 9.5f
                   && Mathf.Abs(vertical) < 4.5f
                   && Mathf.Abs(lateral) < Width * 0.62f;
        }
    }

    public readonly struct JumpRampZone
    {
        public readonly int Id;
        public readonly float T;
        public readonly float LateralOffset;
        public readonly float Width;
        public readonly float Length;
        public readonly float Height;

        public JumpRampZone(int id, float t, float lat, float width, float length, float height)
        {
            Id = id;
            T = t;
            LateralOffset = lat;
            Width = width;
            Length = length;
            Height = height;
        }

        public float EvaluateHeight(float u)
        {
            u = Mathf.Clamp01(u);
            return Height * u * u;
        }

        /// <summary>Exit launch angle in degrees at u = 1: atan(2 * Height / Length).</summary>
        public float LaunchAngleDegrees => Mathf.Atan2(2f * Height, Length) * Mathf.Rad2Deg;
    }

    public readonly struct TrackSurfaceMatch
    {
        public readonly TrackZoneType ZoneType;
        public readonly int ZoneId;
        public readonly float ZoneProgress;
        public readonly float MainT;
        public readonly int MainHintIndex;
        public readonly SplineFrame Frame;
        public readonly float LateralOffset;
        public readonly float VerticalOffset;
        public readonly float Distance;

        public TrackSurfaceMatch(
            TrackZoneType zoneType, int zoneId, float zoneProgress,
            float mainT, int mainHintIndex, SplineFrame frame,
            float lateralOffset, float verticalOffset, float distance)
        {
            ZoneType = zoneType;
            ZoneId = zoneId;
            ZoneProgress = zoneProgress;
            MainT = mainT;
            MainHintIndex = mainHintIndex;
            Frame = frame;
            LateralOffset = lateralOffset;
            VerticalOffset = verticalOffset;
            Distance = distance;
        }
    }

    /// <summary>
    /// Shared track topology matching generate_vine_ring.py 100%:
    /// Main giant vine ring + 2 branching shortcuts (converging to single finish at t=0)
    /// + 2 roller-coaster 360-deg vertical loops + 4 concave-up physical jump ramps.
    /// </summary>
    public sealed class TrackGraph
    {
        public VineRingSpline MainSpline { get; }
        public IReadOnlyList<ForkBranch> Forks => _forks;
        public IReadOnlyList<LoopSection> Loops => _loops;
        public IReadOnlyList<JumpRampZone> JumpRamps => _ramps;

        private readonly List<ForkBranch> _forks = new List<ForkBranch>();
        private readonly List<LoopSection> _loops = new List<LoopSection>();
        private readonly List<JumpRampZone> _ramps = new List<JumpRampZone>();

        public TrackGraph(VineRingSpline mainSpline)
        {
            MainSpline = mainSpline ?? new VineRingSpline();

            _forks.Add(new ForkBranch(MainSpline, 0, "翡翠藤桥近道", 0.095f, 0.230f, -1f, 3.2f, 10.2f, 0.082f));
            _forks.Add(new ForkBranch(MainSpline, 1, "穹顶捷径桥",   0.550f, 0.680f, +1f, 3.5f, 10.2f, 0.535f));

            _loops.Add(new LoopSection(MainSpline, 0, 0.285f, 18.0f, 10.5f, -2.0f, +11.0f, 0.042f));
            _loops.Add(new LoopSection(MainSpline, 1, 0.740f, 19.0f, 10.5f, +2.0f, -11.0f, 0.042f));

            _ramps.Add(new JumpRampZone(0, 0.048f,  0.0f, 8.6f, 16.0f, 2.35f));
            _ramps.Add(new JumpRampZone(1, 0.420f, -1.5f, 8.6f, 17.0f, 2.65f));
            _ramps.Add(new JumpRampZone(2, 0.855f, +1.2f, 8.6f, 16.5f, 2.50f));
            _ramps.Add(new JumpRampZone(3, 0.930f,  0.0f, 9.0f, 17.5f, 2.70f));
        }

        public TrackSurfaceMatch FindNearestSurface(
            Vector3 worldPos,
            int mainHintIndex,
            TrackZoneType prevZone,
            int prevZoneId,
            float prevZoneProgress,
            Vector3 carForward)
        {
            ClosestSampleResult mainRes = MainSpline.FindClosestSample(worldPos, mainHintIndex);
            var best = new TrackSurfaceMatch(
                TrackZoneType.MainTrack, -1, mainRes.T,
                mainRes.T, mainRes.SampleIndex, mainRes.Frame,
                mainRes.LateralOffset, mainRes.VerticalOffset, mainRes.Distance);

            // 1. If already inside a vertical loop, stay locked until smoothly exiting merge apron
            if (prevZone == TrackZoneType.VerticalLoop && prevZoneId >= 0 && prevZoneId < _loops.Count)
            {
                var lp = _loops[prevZoneId];
                if (lp.FindClosest(worldPos, true, prevZoneProgress, carForward, out float u, out SplineFrame lf, out float lat, out float vert, out float d)
                    && u < 0.985f)
                {
                    return new TrackSurfaceMatch(
                        TrackZoneType.VerticalLoop, lp.Id, u,
                        lf.T, mainRes.SampleIndex, lf, lat, vert, d);
                }
            }

            // 2. Otherwise check if cleanly entering any vertical loop at its real entry
            for (int i = 0; i < _loops.Count; i++)
            {
                var lp = _loops[i];
                if (lp.FindClosest(worldPos, false, 0f, carForward, out float u, out SplineFrame lf, out float lat, out float vert, out float d))
                {
                    bool elevatedInLoop = u > 0.04f && mainRes.VerticalOffset > 2.0f;
                    if (elevatedInLoop || d + 0.35f < best.Distance || Mathf.Abs(lat) < lp.Width * 0.50f)
                    {
                        best = new TrackSurfaceMatch(
                            TrackZoneType.VerticalLoop, lp.Id, u,
                            lf.T, mainRes.SampleIndex, lf, lat, vert, d);
                    }
                }
            }

            if (best.ZoneType == TrackZoneType.VerticalLoop)
            {
                return best;
            }

            // 3. If already inside a shortcut, stay locked until smoothly merging back to main
            if (prevZone == TrackZoneType.Shortcut && prevZoneId >= 0 && prevZoneId < _forks.Count)
            {
                var fk = _forks[prevZoneId];
                if (fk.FindClosest(worldPos, true, prevZoneProgress, out float s, out SplineFrame sf, out float lat, out float vert, out float d)
                    && s < 0.97f)
                {
                    return new TrackSurfaceMatch(
                        TrackZoneType.Shortcut, fk.Id, s,
                        sf.T, mainRes.SampleIndex, sf, lat, vert, d);
                }
            }

            // 4. Otherwise check if cleanly entering a branching shortcut
            for (int i = 0; i < _forks.Count; i++)
            {
                var fk = _forks[i];
                if (fk.FindClosest(worldPos, false, 0f, out float s, out SplineFrame sf, out float lat, out float vert, out float d))
                {
                    if (s > 0.03f && s < 0.35f && d + 0.35f < best.Distance && Mathf.Abs(lat) < fk.Width * 0.62f)
                    {
                        best = new TrackSurfaceMatch(
                            TrackZoneType.Shortcut, fk.Id, s,
                            sf.T, mainRes.SampleIndex, sf, lat, vert, d);
                    }
                }
            }

            return best;
        }

        public TrackSurfaceMatch FindNearestSurface(Vector3 worldPos, int mainHintIndex = -1)
        {
            ClosestSampleResult mainRes = MainSpline.FindClosestSample(worldPos, mainHintIndex);
            var best = new TrackSurfaceMatch(
                TrackZoneType.MainTrack, -1, mainRes.T,
                mainRes.T, mainRes.SampleIndex, mainRes.Frame,
                mainRes.LateralOffset, mainRes.VerticalOffset, mainRes.Distance);

            // Check vertical loops (strongly prefer when car is elevated inside the loop!)
            for (int i = 0; i < _loops.Count; i++)
            {
                var lp = _loops[i];
                if (lp.FindClosest(worldPos, out float u, out SplineFrame lf, out float lat, out float vert, out float d))
                {
                    // Prefer loop when closer than main or elevated above main road
                    bool elevatedInLoop = u > 0.04f && u < 0.76f && mainRes.VerticalOffset > 2.2f;
                    if (elevatedInLoop || d + 0.5f < best.Distance)
                    {
                        best = new TrackSurfaceMatch(
                            TrackZoneType.VerticalLoop, lp.Id, u,
                            lf.T, mainRes.SampleIndex, lf, lat, vert, d);
                    }
                }
            }

            // Check branching shortcuts (only if not elevated in a loop)
            if (best.ZoneType != TrackZoneType.VerticalLoop)
            {
                for (int i = 0; i < _forks.Count; i++)
                {
                    var fk = _forks[i];
                    if (fk.FindClosest(worldPos, out float s, out SplineFrame sf, out float lat, out float vert, out float d))
                    {
                        if (s > 0.04f && s < 0.96f && d + 0.35f < best.Distance)
                        {
                            best = new TrackSurfaceMatch(
                                TrackZoneType.Shortcut, fk.Id, s,
                                sf.T, mainRes.SampleIndex, sf, lat, vert, d);
                        }
                    }
                }
            }

            return best;
        }

        /// <summary>Returns the approaching ForkBranch if t is within [SignpostT - 0.025, TStart + 0.015].</summary>
        public ForkBranch GetApproachingFork(float t)
        {
            float u = VineRingSpline.Repeat01(t);
            for (int i = 0; i < _forks.Count; i++)
            {
                var fk = _forks[i];
                if (u >= fk.SignpostT - 0.025f && u <= fk.TStart + 0.015f)
                    return fk;
            }
            return null;
        }
    }
}
