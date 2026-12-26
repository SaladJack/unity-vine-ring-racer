using System.Collections.Generic;
using RingRace.Core;
using UnityEngine;

namespace RingRace.Unity
{
    public readonly struct BoostPadInfo
    {
        public readonly float T;
        public readonly float LateralOffset;
        public readonly Vector3 WorldPosition;

        public BoostPadInfo(float t, float lateralOffset, Vector3 worldPosition)
        {
            T = t;
            LateralOffset = lateralOffset;
            WorldPosition = worldPosition;
        }
    }

    /// <summary>
    /// 100% Unified Blender Environment Loader:
    /// Instantiates Assets/Resources/RingRace/VineRingEnvironment.prefab (Sky Garden track plus
    /// decorative floating islands, giant vines, foliage, and mechanical rings) and wires
    /// MeshColliders only onto the drivable road meshes and guardrails.
    /// </summary>
    public sealed class VineRingTrackBuilder
    {
        public readonly List<BoostPadInfo> BoostPads = new List<BoostPadInfo>();
        public Transform CenterCoreTransform { get; private set; }
        public Collider RoadDeckCollider { get; private set; }

        private static readonly (float t, float lat)[] MainBoostPads =
        {
            (0.025f,  0.0f),
            (0.160f,  2.2f),
            (0.268f, -2.0f),
            (0.370f,  0.0f),
            (0.490f, -1.8f),
            (0.615f, -2.2f),
            (0.723f, +2.0f),
            (0.818f,  0.0f),
            (0.900f,  0.0f),
        };

        private static readonly string[] DrivableMeshNames =
        {
            "RoadDeck",
            "RollerCoasterLoops",
            "ShortcutBridges",
            "JumpRamps",
        };

        public GameObject BuildWorld(VineRingSpline spline, TrackGraph graph = null)
        {
            BoostPads.Clear();
            graph ??= new TrackGraph(spline);
            PopulateBoostPadInfos(spline, graph);

            var root = new GameObject("VineRingWorld");
            var envPrefab = Resources.Load<GameObject>("RingRace/VineRingEnvironment");
            if (envPrefab == null)
            {
                Debug.LogError("[VineRingTrackBuilder] Missing Blender prefab Resources/RingRace/VineRingEnvironment!");
                return root;
            }

            var envObj = Object.Instantiate(envPrefab, root.transform, false);
            envObj.name = "VineRingEnvironment_Blender";

            // Configure drivable track MeshColliders on TrackLayer (Layer 8) for 4-corner suspension raycasts!
            foreach (string meshName in DrivableMeshNames)
            {
                Transform t = envObj.transform.Find(meshName);
                if (t == null) continue;
                t.gameObject.layer = AntiGravityRacer.TrackLayer;
                var mf = t.GetComponent<MeshFilter>();
                var mc = t.GetComponent<MeshCollider>();
                if (mc == null) mc = t.gameObject.AddComponent<MeshCollider>();
                if (mf != null && mc.sharedMesh == null) mc.sharedMesh = mf.sharedMesh;
                if (meshName == "RoadDeck") RoadDeckCollider = mc;
            }

            // Configure Guardrails collider on WallLayer (Layer 10) for smooth physical wall bounce/slide
            Transform rails = envObj.transform.Find("Guardrails");
            if (rails != null)
            {
                rails.gameObject.layer = AntiGravityRacer.WallLayer;
                var mf = rails.GetComponent<MeshFilter>();
                var mc = rails.GetComponent<MeshCollider>();
                if (mc == null) mc = rails.gameObject.AddComponent<MeshCollider>();
                if (mf != null && mc.sharedMesh == null) mc.sharedMesh = mf.sharedMesh;
            }

            HideLegacyDecor(envObj.transform);

            var sceneryPrefab = Resources.Load<GameObject>("RingRace/SkyGardenScenery");
            if (sceneryPrefab != null)
            {
                var sceneryObj = Object.Instantiate(sceneryPrefab, root.transform, false);
                sceneryObj.name = "SkyGardenScenery_Blender";
                foreach (var col in sceneryObj.GetComponentsInChildren<Collider>(true))
                {
                    Object.Destroy(col);
                }

                Transform gardenCore = sceneryObj.transform.Find("RingCenterCore");
                if (gardenCore != null) CenterCoreTransform = gardenCore;
            }

            if (CenterCoreTransform == null)
            {
                Transform core = envObj.transform.Find("RingCenterCore");
                if (core != null) CenterCoreTransform = core;
            }

            return root;
        }

        private static void HideLegacyDecor(Transform envRoot)
        {
            string[] legacy =
            {
                "VineTrunksAndRoots",
                "MegastructureRing",
                "RingCenterCore",
                "OrbitalStarfield",
            };
            foreach (string name in legacy)
            {
                Transform child = envRoot.Find(name);
                if (child != null) child.gameObject.SetActive(false);
            }
        }

        private void PopulateBoostPadInfos(VineRingSpline spline, TrackGraph graph)
        {
            foreach (var (t, lat) in MainBoostPads)
            {
                SplineFrame f = spline.EvaluateFrame(t);
                BoostPads.Add(new BoostPadInfo(t, lat, f.Position + f.Right * lat + f.Normal * 0.08f));
            }
            foreach (var fk in graph.Forks)
            {
                SplineFrame sf = fk.EvaluateFrame(0.45f);
                BoostPads.Add(new BoostPadInfo(sf.T, 0f, sf.Position + sf.Normal * 0.10f));
            }
        }
    }
}
