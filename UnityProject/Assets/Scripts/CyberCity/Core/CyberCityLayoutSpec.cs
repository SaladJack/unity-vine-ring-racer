using System.Collections.Generic;
using UnityEngine;

namespace CyberCity.Core
{
    public enum BuildingVariant : byte
    {
        SkyscraperTowerA = 0, // 24x24x100
        ArcologyB = 1,        // 28x28x110
        MegablockC = 2,       // 32x26x55
        CyberSpireD = 3,      // 22x22x130
    }

    public readonly struct BuildingPlacement
    {
        public readonly BuildingVariant Variant;
        public readonly Vector3 BasePosition;
        public readonly float YawDegrees;
        public readonly Vector3 Scale;

        public BuildingPlacement(BuildingVariant variant, Vector3 basePosition, float yawDegrees, Vector3 scale)
        {
            Variant = variant;
            BasePosition = basePosition;
            YawDegrees = yawDegrees;
            Scale = scale;
        }
    }

    public readonly struct BillboardPlacement
    {
        public readonly bool IsWide;
        public readonly Vector3 Position;
        public readonly float YawDegrees;
        public readonly float Scale;

        public BillboardPlacement(bool isWide, Vector3 position, float yawDegrees, float scale = 1f)
        {
            IsWide = isWide;
            Position = position;
            YawDegrees = yawDegrees;
            Scale = scale;
        }
    }

    public readonly struct OverpassSegmentPlacement
    {
        public readonly byte Tier;
        public readonly Vector3 Start;
        public readonly Vector3 End;
        public readonly Vector3 Center;
        public readonly float Length;
        public readonly float YawDegrees;

        public OverpassSegmentPlacement(byte tier, Vector3 start, Vector3 end)
        {
            Tier = tier;
            Start = start;
            End = end;
            Center = (start + end) * 0.5f;
            Vector3 d = end - start;
            Length = d.magnitude;
            YawDegrees = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        }
    }

    public readonly struct OverpassLoopDef
    {
        public readonly byte Tier;
        public readonly string Name;
        public readonly float ElevationY;
        public readonly Vector3[] Corners;

        public OverpassLoopDef(byte tier, string name, float elevationY, Vector3[] corners)
        {
            Tier = tier;
            Name = name;
            ElevationY = elevationY;
            Corners = corners;
        }
    }

    public readonly struct TrafficPolePlacement
    {
        public readonly int IntersectionId;
        public readonly byte CornerIndex; // 0=NE, 1=NW, 2=SW, 3=SE
        public readonly byte IsNorthSouthFace; // 1=controls NS approaching traffic, 0=EW
        public readonly Vector3 BasePosition;
        public readonly float YawDegrees;

        public TrafficPolePlacement(int intersectionId, byte cornerIndex, byte isNs, Vector3 basePos, float yaw)
        {
            IntersectionId = intersectionId;
            CornerIndex = cornerIndex;
            IsNorthSouthFace = isNs;
            BasePosition = basePos;
            YawDegrees = yaw;
        }
    }

    /// <summary>
    /// Single source of truth for the Cyberpunk Metropolis spatial layout around the 150m VineRing.
    /// Shared by Blender prefab assembly in Unity Editor, ECS graph builder, instanced signal renderer,
    /// and EditMode spatial clearance verification tests.
    /// </summary>
    public sealed class CyberCityLayoutSpec
    {
        public const float GroundY = -206f;
        public const float IntersectionHalfSize = 12f; // 24x24m intersection tile
        public const float RoadLaneOffsetInner = 2.4f;
        public const float RoadLaneOffsetOuter = 5.8f;
        public const float SidewalkOffset = 10.6f;

        public static readonly float[] GridXs = { -220f, -110f, 0f, 110f, 220f };
        public static readonly float[] GridZs = { -180f, -90f, 0f, 90f, 180f };

        public readonly List<Vector3> Intersections = new List<Vector3>();
        public readonly List<OverpassLoopDef> OverpassLoops = new List<OverpassLoopDef>();
        public readonly List<OverpassSegmentPlacement> OverpassSegments = new List<OverpassSegmentPlacement>();
        public readonly List<Vector3> OverpassPillars = new List<Vector3>();
        public readonly List<BuildingPlacement> Buildings = new List<BuildingPlacement>();
        public readonly List<BillboardPlacement> Billboards = new List<BillboardPlacement>();
        public readonly List<TrafficPolePlacement> TrafficPoles = new List<TrafficPolePlacement>();
        public readonly List<(Vector3 pos, float yaw)> StreetLamps = new List<(Vector3, float)>();

        public readonly CyberCityClearance Clearance;

        public CyberCityLayoutSpec(CyberCityClearance clearance = null)
        {
            Clearance = clearance ?? new CyberCityClearance();
            BuildIntersectionsAndPoles();
            BuildOverpassLoops();
            BuildBuildingsAndBillboards();
            BuildStreetLamps();
        }

        private void BuildIntersectionsAndPoles()
        {
            int id = 0;
            for (int iz = 0; iz < GridZs.Length; iz++)
            {
                for (int ix = 0; ix < GridXs.Length; ix++)
                {
                    Vector3 c = new Vector3(GridXs[ix], GroundY, GridZs[iz]);
                    Intersections.Add(c);

                    // 4 signal poles at corners, overhanging oncoming lanes
                    TrafficPoles.Add(new TrafficPolePlacement(id, 0, 1, c + new Vector3(+10.8f, 0f, +10.8f), 180f));
                    TrafficPoles.Add(new TrafficPolePlacement(id, 1, 0, c + new Vector3(-10.8f, 0f, +10.8f), 270f));
                    TrafficPoles.Add(new TrafficPolePlacement(id, 2, 1, c + new Vector3(-10.8f, 0f, -10.8f), 0f));
                    TrafficPoles.Add(new TrafficPolePlacement(id, 3, 0, c + new Vector3(+10.8f, 0f, -10.8f), 90f));
                    id++;
                }
            }
        }

        private void BuildOverpassLoops()
        {
            // Tier 1: Underpass Viaduct BELOW MegastructureRing bottom (-180.4m), 16m above GroundY (-206m)
            OverpassLoops.Add(new OverpassLoopDef(1, "UnderpassViaduct_Tier1", -190f, new[]
            {
                new Vector3(-230f, -190f, -38f),
                new Vector3(+230f, -190f, -38f),
                new Vector3(+230f, -190f, +12f),
                new Vector3(-230f, -190f, +12f),
            }));

            // Tier 2: Mid-Level Overhead Skyway ABOVE the bottom race track (right in chase-cam FOV!)
            OverpassLoops.Add(new OverpassLoopDef(2, "OverheadSkyway_Tier2", -104f, new[]
            {
                new Vector3(-56f, -104f, -140f),
                new Vector3(+42f, -104f, -140f),
                new Vector3(+42f, -104f, +140f),
                new Vector3(-56f, -104f, +140f),
            }));

            // Tier 3: Upper-Interior Skyway weaving through the upper half of the giant ring
            OverpassLoops.Add(new OverpassLoopDef(3, "UpperInteriorSkyway_Tier3", 86f, new[]
            {
                new Vector3(-215f, 86f, -48f),
                new Vector3(+215f, 86f, -48f),
                new Vector3(+215f, 86f, +48f),
                new Vector3(-215f, 86f, +48f),
            }));

            // Tier 4: Crown Expressway ABOVE the top of the 150m ring (ring top <= +168m, expressway at +194m)
            OverpassLoops.Add(new OverpassLoopDef(4, "CrownExpressway_Tier4", 194f, new[]
            {
                new Vector3(-235f, 194f, -20f),
                new Vector3(+235f, 194f, -20f),
                new Vector3(+235f, 194f, +20f),
                new Vector3(-235f, 194f, +20f),
            }));

            foreach (var loop in OverpassLoops)
            {
                var c = loop.Corners;
                for (int i = 0; i < c.Length; i++)
                {
                    Vector3 a = c[i];
                    Vector3 b = c[(i + 1) % c.Length];
                    OverpassSegments.Add(new OverpassSegmentPlacement(loop.Tier, a, b));

                    // Place piers every ~55m along clear positions (skip piers under track footprint!)
                    float segLen = Vector3.Distance(a, b);
                    int spans = Mathf.Max(2, Mathf.RoundToInt(segLen / 58f));
                    for (int s = 0; s < spans; s++)
                    {
                        float f = (s + 0.5f) / spans;
                        Vector3 top = Vector3.Lerp(a, b, f) + Vector3.down * 1.9f;
                        // Check pillar vertical shaft clearance to avoid colliding with race track
                        Vector3 bot = new Vector3(top.x, GroundY, top.z);
                        if (loop.Tier <= 2 || Clearance.IsSegmentClear(top, bot, 16f, 6f))
                        {
                            // Keep Tier 1/2 pillars clear of track too
                            if (Clearance.IsSegmentClear(top, bot, 14f, 4f))
                            {
                                OverpassPillars.Add(top);
                            }
                        }
                    }
                }
            }
        }

        private void BuildBuildingsAndBillboards()
        {
            var rng = new System.Random(20261226);

            // Inner city block centers between 5x5 grid roads
            var candidates = new List<(Vector3 pos, bool outer)>();
            for (int iz = 0; iz < GridZs.Length - 1; iz++)
            {
                for (int ix = 0; ix < GridXs.Length - 1; ix++)
                {
                    float cx = (GridXs[ix] + GridXs[ix + 1]) * 0.5f;
                    float cz = (GridZs[iz] + GridZs[iz + 1]) * 0.5f;
                    // 2x2 sub-lots per city block
                    for (int ox = -1; ox <= 1; ox += 2)
                    {
                        for (int oz = -1; oz <= 1; oz += 2)
                        {
                            candidates.Add((new Vector3(cx + ox * 24f, GroundY, cz + oz * 20f), false));
                        }
                    }
                }
            }

            // Dramatic outer skyline canyon ring surrounding the entire city & vine ring
            for (int ix = -3; ix <= 3; ix++)
            {
                float x = ix * 102f;
                candidates.Add((new Vector3(x, GroundY, -255f), true));
                candidates.Add((new Vector3(x, GroundY, +255f), true));
                candidates.Add((new Vector3(x, GroundY, -320f), true));
                candidates.Add((new Vector3(x, GroundY, +320f), true));
            }
            for (int iz = -2; iz <= 2; iz++)
            {
                float z = iz * 95f;
                candidates.Add((new Vector3(-305f, GroundY, z), true));
                candidates.Add((new Vector3(+305f, GroundY, z), true));
                candidates.Add((new Vector3(-370f, GroundY, z), true));
                candidates.Add((new Vector3(+370f, GroundY, z), true));
            }

            foreach (var (pos, outer) in candidates)
            {
                var variant = (BuildingVariant)rng.Next(0, 4);
                float baseH = variant switch
                {
                    BuildingVariant.SkyscraperTowerA => 100f,
                    BuildingVariant.ArcologyB => 110f,
                    BuildingVariant.MegablockC => 55f,
                    _ => 130f,
                };
                float footprint = variant switch
                {
                    BuildingVariant.SkyscraperTowerA => 24f,
                    BuildingVariant.ArcologyB => 28f,
                    BuildingVariant.MegablockC => 32f,
                    _ => 22f,
                };

                float sx = outer ? (float)(1.15 + rng.NextDouble() * 0.55) : (float)(0.85 + rng.NextDouble() * 0.35);
                float sy = outer ? (float)(1.65 + rng.NextDouble() * 1.45) : (float)(0.75 + rng.NextDouble() * 1.35);
                float yaw = rng.Next(0, 4) * 90f;

                // Ensure massive ring corridor stays crystal clear!
                // If building is near the ring plane (|z| < 62 and |x| < 185), try capping height or skipping.
                float worldW = footprint * sx;
                float worldH = baseH * sy;
                var box = new Bounds(pos + Vector3.up * (worldH * 0.5f), new Vector3(worldW, worldH, worldW));
                if (!Clearance.IsBoxClear(box, 14f))
                {
                    // Retry with low-rise cyberpunk podium height if clear of ground track
                    float capSy = Mathf.Clamp(26f / baseH, 0.2f, 0.55f);
                    float capH = baseH * capSy;
                    var lowBox = new Bounds(pos + Vector3.up * (capH * 0.5f), new Vector3(worldW, capH, worldW));
                    if (!Clearance.IsBoxClear(lowBox, 14f))
                        continue;
                    sy = capSy;
                    worldH = capH;
                }

                Buildings.Add(new BuildingPlacement(variant, pos, yaw, new Vector3(sx, sy, sx)));

                // Attach glowing holographic billboards on flanking facades
                if (rng.NextDouble() < (outer ? 0.55 : 0.42) && worldH > 55f)
                {
                    bool wide = rng.NextDouble() < 0.45;
                    float bh = Mathf.Lerp(GroundY + 32f, GroundY + Mathf.Min(worldH - 18f, 180f), (float)rng.NextDouble());
                    float faceSign = pos.z > 0 ? -1f : 1f;
                    Vector3 bPos = new Vector3(pos.x, bh, pos.z + faceSign * (worldW * 0.5f + 1.8f));
                    if (Clearance.IsPointClear(bPos, 8f))
                    {
                        Billboards.Add(new BillboardPlacement(wide, bPos, faceSign < 0 ? 0f : 180f, wide ? 1.15f : 1.0f));
                    }
                }
            }

            // Hero sky-signs framing the opening chase view along the bottom canyon!
            Vector3[] heroWide =
            {
                new Vector3(-78f, GroundY + 72f, +68f),
                new Vector3(+86f, GroundY + 86f, -66f),
                new Vector3(+15f, -96f, +140f),
                new Vector3(-12f, -96f, -140f),
            };
            foreach (var hp in heroWide)
            {
                if (Clearance.IsPointClear(hp, 8f))
                {
                    Billboards.Add(new BillboardPlacement(true, hp, hp.z > 0 ? 0f : 180f, 1.35f));
                }
            }
        }

        private void BuildStreetLamps()
        {
            foreach (float x in GridXs)
            {
                for (float z = GridZs[0] + 25f; z < GridZs[^1]; z += 30f)
                {
                    // Skip intersections
                    bool nearInt = false;
                    foreach (float gz in GridZs)
                        if (Mathf.Abs(z - gz) < 16f) nearInt = true;
                    if (nearInt) continue;

                    StreetLamps.Add((new Vector3(x - 10.6f, GroundY, z), 0f));
                    StreetLamps.Add((new Vector3(x + 10.6f, GroundY, z), 180f));
                }
            }
        }
    }
}
