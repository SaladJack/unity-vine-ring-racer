using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace CyberCity.Core
{
    /// <summary>
    /// Builds the ECS BlobAssetReference<CityGraphBlob> containing the full 5x5 urban road network,
    /// 4 elevated overpass loops (tiers 1..4 weaving above and below the vine ring), 25 signalized
    /// intersections, sidewalks, and crosswalks linked to orthogonal intersection walk signals.
    /// </summary>
    public static class CyberCityGraphBuilder
    {
        public static BlobAssetReference<CityGraphBlob> BuildGraphBlob(CyberCityLayoutSpec layout)
        {
            var lanes = new List<RoadLaneBlob>(256);
            var sidewalks = new List<SidewalkEdgeBlob>(512);
            var intersections = new List<IntersectionBlob>(32);

            var xs = CyberCityLayoutSpec.GridXs;
            var zs = CyberCityLayoutSpec.GridZs;
            int nx = xs.Length;
            int nz = zs.Length;
            float gy = CyberCityLayoutSpec.GroundY;

            // 1. Intersections with green-wave phase offsets
            for (int iz = 0; iz < nz; iz++)
            {
                for (int ix = 0; ix < nx; ix++)
                {
                    int id = iz * nx + ix;
                    float offset = ((ix + iz) % 4) * 6.5f;
                    intersections.Add(new IntersectionBlob
                    {
                        IntersectionId = id,
                        CenterPos = new float3(xs[ix], gy, zs[iz]),
                        InitialPhaseOffset = offset,
                    });
                }
            }

            // Track outgoing lanes from each intersection by direction (0=+X, 1=-X, 2=+Z, 3=-Z) and sub-lane (0=inner, 1=outer)
            var outLaneMap = new int[nx * nz, 4, 2];
            for (int i = 0; i < nx * nz; i++)
                for (int d = 0; d < 4; d++)
                    for (int s = 0; s < 2; s++)
                        outLaneMap[i, d, s] = -1;

            int AddLane(float3 start, float3 end, float speedLimit, bool isOverpass, bool isNs, byte tier, int targetInt)
            {
                float3 diff = end - start;
                float len = math.max(0.1f, math.length(diff));
                int id = lanes.Count;
                lanes.Add(new RoadLaneBlob
                {
                    LaneId = id,
                    StartPos = start,
                    EndPos = end,
                    Tangent = diff / len,
                    Length = len,
                    SpeedLimit = speedLimit,
                    IsOverpass = (byte)(isOverpass ? 1 : 0),
                    IsNorthSouth = (byte)(isNs ? 1 : 0),
                    Tier = tier,
                    TargetIntersectionId = targetInt,
                    NextLane0 = -1,
                    NextLane1 = -1,
                    NextLaneCount = 0,
                });
                return id;
            }

            void SetNextLanes(int laneIdx, int n0, int n1 = -1)
            {
                var l = lanes[laneIdx];
                if (n0 >= 0 && n1 >= 0 && n0 != n1)
                {
                    l.NextLane0 = n0;
                    l.NextLane1 = n1;
                    l.NextLaneCount = 2;
                }
                else if (n0 >= 0)
                {
                    l.NextLane0 = n0;
                    l.NextLane1 = n0;
                    l.NextLaneCount = 1;
                }
                else if (n1 >= 0)
                {
                    l.NextLane0 = n1;
                    l.NextLane1 = n1;
                    l.NextLaneCount = 1;
                }
                lanes[laneIdx] = l;
            }

            float[] offsets = { CyberCityLayoutSpec.RoadLaneOffsetInner, CyberCityLayoutSpec.RoadLaneOffsetOuter };
            var laneEntryDir = new List<int>(256);
            var laneSubIdx = new List<int>(256);

            // 2. Ground NS streets (+Z and -Z, 2 lanes each way)
            for (int ix = 0; ix < nx; ix++)
            {
                for (int iz = 0; iz < nz - 1; iz++)
                {
                    int intA = iz * nx + ix;
                    int intB = (iz + 1) * nx + ix;
                    float x = xs[ix];
                    float zA = zs[iz];
                    float zB = zs[iz + 1];

                    for (int s = 0; s < 2; s++)
                    {
                        float off = offsets[s];
                        // Northbound (+Z) uses right side (+X)
                        int nb = AddLane(new float3(x + off, gy, zA), new float3(x + off, gy, zB), 15.5f, false, true, 0, intB);
                        outLaneMap[intA, 2, s] = nb;
                        laneEntryDir.Add(2);
                        laneSubIdx.Add(s);

                        // Southbound (-Z) uses left side (-X)
                        int sb = AddLane(new float3(x - off, gy, zB), new float3(x - off, gy, zA), 15.5f, false, true, 0, intA);
                        outLaneMap[intB, 3, s] = sb;
                        laneEntryDir.Add(3);
                        laneSubIdx.Add(s);
                    }
                }
            }

            // 3. Ground EW avenues (+X and -X, 2 lanes each way)
            for (int iz = 0; iz < nz; iz++)
            {
                for (int ix = 0; ix < nx - 1; ix++)
                {
                    int intA = iz * nx + ix;
                    int intB = iz * nx + (ix + 1);
                    float z = zs[iz];
                    float xA = xs[ix];
                    float xB = xs[ix + 1];

                    for (int s = 0; s < 2; s++)
                    {
                        float off = offsets[s];
                        // Eastbound (+X) uses right side (-Z)
                        int eb = AddLane(new float3(xA, gy, z - off), new float3(xB, gy, z - off), 15.5f, false, false, 0, intB);
                        outLaneMap[intA, 0, s] = eb;
                        laneEntryDir.Add(0);
                        laneSubIdx.Add(s);

                        // Westbound (-X) uses left side (+Z)
                        int wb = AddLane(new float3(xB, gy, z + off), new float3(xA, gy, z + off), 15.5f, false, false, 0, intA);
                        outLaneMap[intB, 1, s] = wb;
                        laneEntryDir.Add(1);
                        laneSubIdx.Add(s);
                    }
                }
            }

            // Connect every ground lane smoothly at its target intersection (straight or valid turn, never dead-end!)
            int groundLaneCount = lanes.Count;
            for (int i = 0; i < groundLaneCount; i++)
            {
                int targetInt = lanes[i].TargetIntersectionId;
                int dir = laneEntryDir[i];
                int sub = laneSubIdx[i];

                // Dir encoding: 0=+X, 1=-X, 2=+Z, 3=-Z
                int leftDir = dir == 0 ? 2 : dir == 1 ? 3 : dir == 2 ? 1 : 0;
                int rightDir = dir == 0 ? 3 : dir == 1 ? 2 : dir == 2 ? 0 : 1;
                int revDir = dir == 0 ? 1 : dir == 1 ? 0 : dir == 2 ? 3 : 2;

                int straight = outLaneMap[targetInt, dir, sub];
                int turnLeft = outLaneMap[targetInt, leftDir, sub];
                int turnRight = outLaneMap[targetInt, rightDir, sub];
                int uTurn = outLaneMap[targetInt, revDir, sub];

                if (straight >= 0)
                {
                    int alt = turnRight >= 0 ? turnRight : turnLeft;
                    SetNextLanes(i, straight, alt);
                }
                else if (turnLeft >= 0 || turnRight >= 0)
                {
                    SetNextLanes(i, turnLeft >= 0 ? turnLeft : turnRight, turnRight >= 0 ? turnRight : turnLeft);
                }
                else
                {
                    SetNextLanes(i, uTurn);
                }
            }

            // 4. Elevated Overpass Loops (Tiers 1..4 weaving above AND below the vine ring!)
            //    Each loop has 2 forward + 2 reverse lanes (4 total) for dense continuous overhead & underpass traffic!
            float[] overpassOffsets = { 2.1f, 4.7f };
            foreach (var loop in layout.OverpassLoops)
            {
                var corners = loop.Corners;
                int nc = corners.Length;
                float spd = loop.Tier >= 3 ? 28.0f : 23.0f;

                for (int s = 0; s < overpassOffsets.Length; s++)
                {
                    float off = overpassOffsets[s];
                    int[] fwdIds = new int[nc];
                    int[] revIds = new int[nc];

                    for (int i = 0; i < nc; i++)
                    {
                        float3 a = corners[i];
                        float3 b = corners[(i + 1) % nc];
                        float3 fwd = math.normalize(b - a);
                        float3 right = math.normalize(math.cross(math.up(), fwd));
                        bool isNs = math.abs(fwd.z) > math.abs(fwd.x);

                        // Forward loop lanes (right side)
                        fwdIds[i] = AddLane(a + right * off, b + right * off, spd, true, isNs, loop.Tier, -1);
                        // Reverse loop lanes (left side)
                        revIds[i] = AddLane(b - right * off, a - right * off, spd, true, isNs, loop.Tier, -1);
                    }

                    for (int i = 0; i < nc; i++)
                    {
                        SetNextLanes(fwdIds[i], fwdIds[(i + 1) % nc]);
                        SetNextLanes(revIds[i], revIds[(i - 1 + nc) % nc]);
                    }
                }
            }

            // 5. Sidewalk & Crosswalk Graph (for VAT Pedestrian Crowd!)
            // Build sidewalk corner nodes around each intersection (4 corners: NE, NW, SW, SE)
            var cornerNodes = new float3[nx * nz, 4];
            var cornerOutEdges = new List<int>[nx * nz, 4];
            float swOff = CyberCityLayoutSpec.SidewalkOffset;

            for (int iz = 0; iz < nz; iz++)
            {
                for (int ix = 0; ix < nx; ix++)
                {
                    int id = iz * nx + ix;
                    float3 c = new float3(xs[ix], gy + 0.25f, zs[iz]);
                    cornerNodes[id, 0] = c + new float3(+swOff, 0f, +swOff); // NE
                    cornerNodes[id, 1] = c + new float3(-swOff, 0f, +swOff); // NW
                    cornerNodes[id, 2] = c + new float3(-swOff, 0f, -swOff); // SW
                    cornerNodes[id, 3] = c + new float3(+swOff, 0f, -swOff); // SE
                    for (int k = 0; k < 4; k++) cornerOutEdges[id, k] = new List<int>(4);
                }
            }

            var edgeEndCorner = new List<(int intId, int cornerIdx)>(512);

            int AddSidewalkEdge(int iA, int cA, int iB, int cB, bool isCrosswalk, bool isNsCross, int intId)
            {
                float3 pA = cornerNodes[iA, cA];
                float3 pB = cornerNodes[iB, cB];
                float3 d = pB - pA;
                float len = math.max(0.1f, math.length(d));
                int eid = sidewalks.Count;
                sidewalks.Add(new SidewalkEdgeBlob
                {
                    EdgeId = eid,
                    StartPos = pA,
                    EndPos = pB,
                    Tangent = d / len,
                    Length = len,
                    IsCrosswalk = (byte)(isCrosswalk ? 1 : 0),
                    IsNorthSouthCrosswalk = (byte)(isNsCross ? 1 : 0),
                    IntersectionId = intId,
                    NextEdge0 = -1,
                    NextEdge1 = -1,
                    NextEdgeCount = 0,
                });
                cornerOutEdges[iA, cA].Add(eid);
                edgeEndCorner.Add((iB, cB));
                return eid;
            }

            // Bidirectional crosswalks around every intersection (4 sides x 2 directions)
            for (int id = 0; id < nx * nz; id++)
            {
                // North crosswalk (EW walking): NE <-> NW (uses EwPedWalk)
                AddSidewalkEdge(id, 0, id, 1, true, false, id);
                AddSidewalkEdge(id, 1, id, 0, true, false, id);
                // South crosswalk (EW walking): SE <-> SW
                AddSidewalkEdge(id, 3, id, 2, true, false, id);
                AddSidewalkEdge(id, 2, id, 3, true, false, id);
                // East crosswalk (NS walking): NE <-> SE (uses NsPedWalk)
                AddSidewalkEdge(id, 0, id, 3, true, true, id);
                AddSidewalkEdge(id, 3, id, 0, true, true, id);
                // West crosswalk (NS walking): NW <-> SW
                AddSidewalkEdge(id, 1, id, 2, true, true, id);
                AddSidewalkEdge(id, 2, id, 1, true, true, id);
            }

            // Bidirectional sidewalk links along NS streets
            for (int ix = 0; ix < nx; ix++)
            {
                for (int iz = 0; iz < nz - 1; iz++)
                {
                    int intA = iz * nx + ix;
                    int intB = (iz + 1) * nx + ix;
                    // East sidewalk: A.NE <-> B.SE
                    AddSidewalkEdge(intA, 0, intB, 3, false, true, -1);
                    AddSidewalkEdge(intB, 3, intA, 0, false, true, -1);
                    // West sidewalk: A.NW <-> B.SW
                    AddSidewalkEdge(intA, 1, intB, 2, false, true, -1);
                    AddSidewalkEdge(intB, 2, intA, 1, false, true, -1);
                }
            }

            // Bidirectional sidewalk links along EW avenues
            for (int iz = 0; iz < nz; iz++)
            {
                for (int ix = 0; ix < nx - 1; ix++)
                {
                    int intA = iz * nx + ix;
                    int intB = iz * nx + (ix + 1);
                    // North sidewalk: A.NE <-> B.NW
                    AddSidewalkEdge(intA, 0, intB, 1, false, false, -1);
                    AddSidewalkEdge(intB, 1, intA, 0, false, false, -1);
                    // South sidewalk: A.SE <-> B.SW
                    AddSidewalkEdge(intA, 3, intB, 2, false, false, -1);
                    AddSidewalkEdge(intB, 2, intA, 3, false, false, -1);
                }
            }

            // Wire up valid next sidewalk/crosswalk choices at every corner (avoid immediate U-turn when options exist)
            for (int i = 0; i < sidewalks.Count; i++)
            {
                var e = sidewalks[i];
                var (ei, ec) = edgeEndCorner[i];
                var outs = cornerOutEdges[ei, ec];
                int n0 = -1, n1 = -1;
                foreach (int cand in outs)
                {
                    // Skip immediate exact reverse edge if possible
                    var ce = sidewalks[cand];
                    bool isReverse = math.distancesq(ce.EndPos, e.StartPos) < 0.25f;
                    if (isReverse && outs.Count > 1) continue;
                    if (n0 < 0) n0 = cand;
                    else if (n1 < 0) { n1 = cand; break; }
                }
                if (n0 < 0 && outs.Count > 0) n0 = outs[0];
                e.NextEdge0 = n0;
                e.NextEdge1 = n1 >= 0 ? n1 : n0;
                e.NextEdgeCount = (n0 >= 0 && n1 >= 0 && n0 != n1) ? 2 : (n0 >= 0 ? 1 : 0);
                sidewalks[i] = e;
            }

            // Build BlobAsset
            var builder = new BlobBuilder(Allocator.Temp);
            ref var root = ref builder.ConstructRoot<CityGraphBlob>();

            var bLanes = builder.Allocate(ref root.Lanes, lanes.Count);
            for (int i = 0; i < lanes.Count; i++) bLanes[i] = lanes[i];

            var bSw = builder.Allocate(ref root.Sidewalks, sidewalks.Count);
            for (int i = 0; i < sidewalks.Count; i++) bSw[i] = sidewalks[i];

            var bInt = builder.Allocate(ref root.Intersections, intersections.Count);
            for (int i = 0; i < intersections.Count; i++) bInt[i] = intersections[i];

            var blob = builder.CreateBlobAssetReference<CityGraphBlob>(Allocator.Persistent);
            builder.Dispose();
            return blob;
        }
    }
}
