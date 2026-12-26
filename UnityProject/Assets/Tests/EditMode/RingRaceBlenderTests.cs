using NUnit.Framework;
using RingRace.Core;
using UnityEditor;
using UnityEngine;

namespace AeroplaneChess.Tests.EditMode
{
    public class RingRaceBlenderTests
    {
        [Test]
        public void BlenderAssets_LoadWithValidPbrUrpMaterials()
        {
            var env = Resources.Load<GameObject>("RingRace/VineRingEnvironment");
            var scenery = Resources.Load<GameObject>("RingRace/SkyGardenScenery");
            var racer = Resources.Load<GameObject>("RingRace/HoverRacer");
            Assert.IsNotNull(env, "VineRingEnvironment prefab must exist in Assets/Resources/RingRace");
            Assert.IsNotNull(scenery, "SkyGardenScenery prefab must exist in Assets/Resources/RingRace");
            Assert.IsNotNull(racer, "HoverRacer prefab must exist in Assets/Resources/RingRace");

            foreach (var root in new[] { env, scenery, racer })
            {
                var renderers = root.GetComponentsInChildren<MeshRenderer>(true);
                Assert.Greater(renderers.Length, 0, $"{root.name} must have MeshRenderers");
                foreach (var mr in renderers)
                {
                    foreach (var mat in mr.sharedMaterials)
                    {
                        Assert.IsNotNull(mat, $"Null material on {mr.name}");
                        Assert.IsNotNull(mat.shader, $"Null shader on {mat.name}");
                        Assert.IsFalse(mat.shader.name.Contains("Error"), $"Error shader on {mat.name}");
                    }
                }
            }
        }

        [Test]
        public void BlenderNormalMaps_ConfiguredAsNormalMapImporter()
        {
            string[] normalPaths =
            {
                "Assets/Textures/RingRace/Road_Normal.png",
                "Assets/Textures/RingRace/Bark_Normal.png",
                "Assets/Textures/RingRace/Metal_Normal.png",
                "Assets/Textures/RingRace/BoostPad_Normal.png",
                "Assets/Textures/RingRace/Racer_Normal.png",
            };

            foreach (string path in normalPaths)
            {
                var imp = AssetImporter.GetAtPath(path) as TextureImporter;
                Assert.IsNotNull(imp, $"Missing texture importer at {path}");
                Assert.AreEqual(TextureImporterType.NormalMap, imp.textureType, $"{path} must be NormalMap");
            }
        }

        [Test]
        public void BlenderRoadDeck_AlignsWithin20cmOfVineRingSpline360()
        {
            var env = Resources.Load<GameObject>("RingRace/VineRingEnvironment");
            Assert.IsNotNull(env);

            Transform roadT = env.transform.Find("RoadDeck");
            Assert.IsNotNull(roadT, "RoadDeck child missing from VineRingEnvironment");
            var mf = roadT.GetComponent<MeshFilter>();
            Assert.IsNotNull(mf);
            Assert.IsNotNull(mf.sharedMesh);

            Mesh mesh = mf.sharedMesh;
            Vector3[] verts = mesh.vertices;
            Assert.Greater(verts.Length, 4000, "RoadDeck should be a 480-segment high-res mesh");

            // Transform vertices into world space (root at identity)
            Matrix4x4 l2w = roadT.localToWorldMatrix;
            var worldVerts = new Vector3[verts.Length];
            for (int i = 0; i < verts.Length; i++)
            {
                worldVerts[i] = l2w.MultiplyPoint3x4(verts[i]);
            }

            var spline = new VineRingSpline();
            float maxError = 0f;
            const int checkSamples = 48; // every 7.5 degrees around full 360° ring
            for (int s = 0; s < checkSamples; s++)
            {
                float t = (float)s / checkSamples;
                SplineFrame f = spline.EvaluateFrame(t);
                // Centerline point should match a RoadDeck centerline vertex within < 0.2m!
                float bestDist = float.MaxValue;
                for (int i = 0; i < worldVerts.Length; i++)
                {
                    float d = Vector3.Distance(worldVerts[i], f.Position);
                    if (d < bestDist) bestDist = d;
                }
                if (bestDist > maxError) maxError = bestDist;
            }

            Assert.Less(maxError, 0.20f, $"RoadDeck centerline deviated from VineRingSpline by {maxError:F4}m (limit 0.20m)");
        }

        [Test]
        public void BlenderEnvironment_ContainsAllUnifiedTrackFeatures_LoopsForksRampsStarfield()
        {
            var env = Resources.Load<GameObject>("RingRace/VineRingEnvironment");
            Assert.IsNotNull(env);

            string[] requiredMeshes =
            {
                "RoadDeck",
                "Guardrails",
                "RollerCoasterLoops",
                "ShortcutBridges",
                "JumpRamps",
                "ForkSignposts",
                "OrbitalStarfield",
                "StartGantry",
                "BoostPads",
            };

            var scenery = Resources.Load<GameObject>("RingRace/SkyGardenScenery");
            Assert.IsNotNull(scenery, "SkyGardenScenery prefab must exist in Assets/Resources/RingRace");
            string[] gardenMeshes =
            {
                "FloatingIslands",
                "GardenFoliage",
                "VineTrunksAndRoots",
                "MegastructureRing",
                "InnerGardenIsles",
                "NearTrackGardens",
            };
            foreach (string childName in gardenMeshes)
            {
                Transform child = scenery.transform.Find(childName);
                Assert.IsNotNull(child, $"Sky Garden mesh '{childName}' missing from SkyGardenScenery.prefab");
                var gardenMf = child.GetComponent<MeshFilter>();
                Assert.IsNotNull(gardenMf?.sharedMesh, $"MeshFilter/Mesh missing on {childName}");
                Assert.Greater(gardenMf.sharedMesh.vertexCount, 20, $"{childName} mesh is unexpectedly empty");
            }

            foreach (string childName in requiredMeshes)
            {
                Transform child = env.transform.Find(childName);
                Assert.IsNotNull(child, $"Unified Blender mesh '{childName}' missing from VineRingEnvironment.prefab");
                var mf = child.GetComponent<MeshFilter>();
                Assert.IsNotNull(mf?.sharedMesh, $"MeshFilter/Mesh missing on {childName}");
                Assert.Greater(mf.sharedMesh.vertexCount, 20, $"{childName} mesh is unexpectedly empty");
            }
        }

        [Test]
        public void BlenderHypercar_IsHighDetailSculptedMeshWithMultiMaterialSlots()
        {
            var racer = Resources.Load<GameObject>("RingRace/HoverRacer");
            Assert.IsNotNull(racer);

            var mf = racer.GetComponentInChildren<MeshFilter>(true);
            var mr = racer.GetComponentInChildren<MeshRenderer>(true);
            Assert.IsNotNull(mf?.sharedMesh, "HoverRacer must have a valid Blender mesh");
            Assert.Greater(mf.sharedMesh.vertexCount, 2000, "Redesigned sculpted hypercar should have > 2000 vertices");
            Assert.GreaterOrEqual(mr.sharedMaterials.Length, 4, "HoverRacer must have multi-material PBR slots");
        }
    }
}
