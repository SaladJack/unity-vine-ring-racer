using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace AeroplaneChess.Editor
{
    public static class RingRaceBlenderSetup
    {
        private const string TexturesDir = "Assets/Textures/RingRace";
        private const string ModelsDir = "Assets/Models/RingRace";
        private const string MaterialsDir = "Assets/Materials/RingRace";
        private const string ResourcesDir = "Assets/Resources/RingRace";

        private const string EnvFbxPath = ModelsDir + "/VineRingEnvironment.fbx";
        private const string SceneryFbxPath = ModelsDir + "/SkyGardenScenery.fbx";
        private const string RacerFbxPath = ModelsDir + "/HoverRacer.fbx";
        private const string EnvPrefabPath = ResourcesDir + "/VineRingEnvironment.prefab";
        private const string SceneryPrefabPath = ResourcesDir + "/SkyGardenScenery.prefab";
        private const string RacerPrefabPath = ResourcesDir + "/HoverRacer.prefab";

        [MenuItem("RingRace/Setup Blender PBR Assets & Scene")]
        public static void SetupAll()
        {
            Directory.CreateDirectory(MaterialsDir);
            Directory.CreateDirectory(ResourcesDir);

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            ConfigureTextures();
            var mats = BuildPbrMaterials();
            ConfigureFbxAndRemap(EnvFbxPath, new Dictionary<string, Material>
            {
                { "RoadDeckMat", mats["RoadDeckMat"] },
                { "VineBarkMat", mats["VineBarkMat"] },
                { "MetalTrussMat", mats["MetalTrussMat"] },
                { "BoostPadMat", mats["BoostPadMat"] },
                { "JumpRampMat", mats["JumpRampMat"] },
                { "GuideLightMat", mats["GuideLightMat"] },
                { "ShortcutGlowMat", mats["ShortcutGlowMat"] },
                { "CoreGlowMat", mats["CoreGlowMat"] },
            });
            if (File.Exists(SceneryFbxPath))
            {
                ConfigureFbxAndRemap(SceneryFbxPath, new Dictionary<string, Material>
                {
                    { "RoadDeckMat", mats["RoadDeckMat"] },
                    { "VineBarkMat", mats["VineBarkMat"] },
                    { "MetalTrussMat", mats["MetalTrussMat"] },
                    { "BoostPadMat", mats["BoostPadMat"] },
                    { "JumpRampMat", mats["JumpRampMat"] },
                    { "GuideLightMat", mats["GuideLightMat"] },
                    { "ShortcutGlowMat", mats["ShortcutGlowMat"] },
                    { "CoreGlowMat", mats["CoreGlowMat"] },
                    { "GardenLeafMat", mats["GardenLeafMat"] },
                    { "GardenStoneMat", mats["GardenStoneMat"] },
                    { "GardenBronzeMat", mats["GardenBronzeMat"] },
                    { "GardenWaterMat", mats["GardenWaterMat"] },
                });
            }
            ConfigureFbxAndRemap(RacerFbxPath, new Dictionary<string, Material>
            {
                { "BodyPaint", mats["RacerBodyMat"] },
                { "CarbonTrim", mats["RacerCarbonMat"] },
                { "CanopyGlass", mats["RacerCanopyMat"] },
                { "HeadlightLED", mats["RacerHeadlightMat"] },
                { "ThrusterGlow", mats["RacerThrusterMat"] },
            });

            BuildEnvironmentPrefab(mats);
            BuildSceneryPrefab();
            BuildRacerPrefab(mats);

            RingRaceSceneBuilder.BuildScene();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[RingRaceBlenderSetup] Completed PBR textures, URP Lit materials, prefabs, and AntiGravityRingRace.unity!");
        }

        private static void ConfigureTextures()
        {
            if (!Directory.Exists(TexturesDir)) return;
            string[] files = Directory.GetFiles(TexturesDir, "*.png");
            foreach (string file in files)
            {
                string assetPath = file.Replace("\\", "/");
                var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
                if (importer == null) continue;

                string name = Path.GetFileNameWithoutExtension(assetPath);
                bool isNormal = name.EndsWith("_Normal");
                bool isLinearData = name.EndsWith("_MetallicSmoothness");
                bool isBoostPad = name.StartsWith("BoostPad_") || name.StartsWith("JumpRamp_");

                importer.textureType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                importer.sRGBTexture = !isNormal && !isLinearData;
                importer.wrapMode = isBoostPad ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
                importer.filterMode = FilterMode.Trilinear;
                importer.anisoLevel = 8;
                importer.mipmapEnabled = true;
                importer.maxTextureSize = 1024;
                importer.SaveAndReimport();
            }
        }

        private static Dictionary<string, Material> BuildPbrMaterials()
        {
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            if (urpLit == null)
            {
                urpLit = Shader.Find("Standard");
            }

            var mats = new Dictionary<string, Material>();

            const string realTex = "Assets/RealisticAssets/Textures";
            Texture2D LoadReal(string rel) => AssetDatabase.LoadAssetAtPath<Texture2D>($"{realTex}/{rel}");

            mats["RoadDeckMat"] = CreateOrUpdateLitMat(urpLit, "RoadDeckMat",
                baseColor: new Color(0.90f, 0.91f, 0.86f, 1f),
                albedo: null,
                normal: LoadTex("Road_Normal.png"),
                bumpScale: 0.22f,
                metallicGloss: null,
                metallic: 0.12f,
                smoothness: 0.48f,
                emissionMap: null,
                emissionColor: Color.black);

            mats["VineBarkMat"] = CreateOrUpdateLitMat(urpLit, "VineBarkMat",
                baseColor: new Color(0.24f, 0.50f, 0.18f, 1f),
                albedo: null,
                normal: LoadTex("Bark_Normal.png"),
                bumpScale: 0.70f,
                metallicGloss: null,
                metallic: 0.04f,
                smoothness: 0.28f,
                emissionMap: null,
                emissionColor: Color.black);

            mats["MetalTrussMat"] = CreateOrUpdateLitMat(urpLit, "MetalTrussMat",
                baseColor: new Color(0.72f, 0.54f, 0.28f, 1f),
                albedo: null,
                normal: LoadTex("Metal_Normal.png"),
                bumpScale: 0.40f,
                metallicGloss: null,
                metallic: 0.82f,
                smoothness: 0.62f,
                emissionMap: null,
                emissionColor: Color.black);

            mats["BoostPadMat"] = CreateOrUpdateLitMat(urpLit, "BoostPadMat",
                baseColor: Color.white,
                albedo: LoadTex("BoostPad_Albedo.png"),
                normal: LoadTex("BoostPad_Normal.png"),
                bumpScale: 1.1f,
                metallicGloss: LoadTex("BoostPad_MetallicSmoothness.png"),
                metallic: 1.0f,
                smoothness: 1.0f,
                emissionMap: LoadTex("BoostPad_Emission.png"),
                emissionColor: new Color(2.1f, 2.3f, 2.6f));

            mats["GuideLightMat"] = CreateOrUpdateLitMat(urpLit, "GuideLightMat",
                baseColor: new Color(0.32f, 0.88f, 0.96f, 1f),
                albedo: null, normal: null, bumpScale: 1f, metallicGloss: null,
                metallic: 0.1f, smoothness: 0.8f,
                emissionMap: null,
                emissionColor: new Color(0.35f, 1.35f, 1.55f));

            mats["CoreGlowMat"] = CreateOrUpdateLitMat(urpLit, "CoreGlowMat",
                baseColor: new Color(1.0f, 0.84f, 0.42f, 1f),
                albedo: null, normal: null, bumpScale: 1f, metallicGloss: null,
                metallic: 0.1f, smoothness: 0.85f,
                emissionMap: null,
                emissionColor: new Color(2.6f, 1.65f, 0.45f));

            mats["RacerBodyMat"] = CreateOrUpdateLitMat(urpLit, "RacerBodyMat",
                baseColor: new Color(0.78f, 0.09f, 0.12f, 1f),
                albedo: null,
                normal: null,
                bumpScale: 1.0f,
                metallicGloss: null,
                metallic: 0.84f,
                smoothness: 0.94f,
                emissionMap: null,
                emissionColor: Color.black);

            mats["RacerCarbonMat"] = CreateOrUpdateLitMat(urpLit, "RacerCarbonMat",
                baseColor: new Color(0.08f, 0.09f, 0.11f, 1f),
                albedo: LoadReal("MetalPlate02/metal_plate_02_diff_2k.jpg"),
                normal: LoadReal("MetalPlate02/metal_plate_02_nor_gl_2k.jpg"),
                bumpScale: 0.55f,
                metallicGloss: null,
                metallic: 0.55f,
                smoothness: 0.72f,
                emissionMap: null,
                emissionColor: Color.black);

            mats["RacerCanopyMat"] = CreateOrUpdateLitMat(urpLit, "RacerCanopyMat",
                baseColor: new Color(0.02f, 0.03f, 0.05f, 1f),
                albedo: null, normal: null, bumpScale: 1f, metallicGloss: null,
                metallic: 0.18f, smoothness: 0.98f,
                emissionMap: null,
                emissionColor: Color.black);

            mats["RacerThrusterMat"] = CreateOrUpdateLitMat(urpLit, "RacerThrusterMat",
                baseColor: new Color(0.22f, 0.94f, 1.0f, 1f),
                albedo: null, normal: null, bumpScale: 1f, metallicGloss: null,
                metallic: 0.0f, smoothness: 0.85f,
                emissionMap: null,
                emissionColor: new Color(0.45f, 2.0f, 2.4f));

            AssetDatabase.SaveAssets();
            mats["JumpRampMat"] = CreateOrUpdateLitMat(urpLit, "JumpRampMat",
                baseColor: Color.white,
                albedo: LoadTex("JumpRamp_Albedo.png"),
                normal: LoadTex("JumpRamp_Normal.png"),
                bumpScale: 1.15f,
                metallicGloss: LoadTex("JumpRamp_MetallicSmoothness.png"),
                metallic: 1.0f,
                smoothness: 1.0f,
                emissionMap: LoadTex("JumpRamp_Emission.png"),
                emissionColor: new Color(2.4f, 1.7f, 0.35f));

            mats["ShortcutGlowMat"] = CreateOrUpdateLitMat(urpLit, "ShortcutGlowMat",
                baseColor: new Color(0.25f, 1.0f, 0.58f, 1f),
                albedo: null, normal: null, bumpScale: 1f, metallicGloss: null,
                metallic: 0.2f, smoothness: 0.85f,
                emissionMap: null,
                emissionColor: new Color(0.55f, 2.4f, 1.25f));

            mats["RacerHeadlightMat"] = CreateOrUpdateLitMat(urpLit, "RacerHeadlightMat",
                baseColor: new Color(0.92f, 0.98f, 1.0f, 1f),
                albedo: null, normal: null, bumpScale: 1f, metallicGloss: null,
                metallic: 0.1f, smoothness: 0.95f,
                emissionMap: null,
                emissionColor: new Color(2.6f, 3.0f, 3.4f));

            mats["RacerCarbonMat"] = CreateOrUpdateLitMat(urpLit, "RacerCarbonMat",
                baseColor: new Color(0.22f, 0.24f, 0.28f, 1f),
                albedo: LoadTex("Carbon_Albedo.png"),
                normal: LoadTex("Carbon_Normal.png"),
                bumpScale: 1.1f,
                metallicGloss: LoadTex("Carbon_MetallicSmoothness.png"),
                metallic: 1.0f,
                smoothness: 1.0f,
                emissionMap: null,
                emissionColor: Color.black);

            mats["GardenLeafMat"] = CreateOrUpdateLitMat(urpLit, "GardenLeafMat",
                baseColor: new Color(0.20f, 0.62f, 0.28f, 1f),
                albedo: null, normal: null, bumpScale: 1f, metallicGloss: null,
                metallic: 0.02f, smoothness: 0.34f,
                emissionMap: null, emissionColor: Color.black);

            mats["GardenStoneMat"] = CreateOrUpdateLitMat(urpLit, "GardenStoneMat",
                baseColor: new Color(0.64f, 0.60f, 0.50f, 1f),
                albedo: null, normal: null, bumpScale: 1f, metallicGloss: null,
                metallic: 0.05f, smoothness: 0.28f,
                emissionMap: null, emissionColor: Color.black);

            mats["GardenBronzeMat"] = CreateOrUpdateLitMat(urpLit, "GardenBronzeMat",
                baseColor: new Color(0.74f, 0.52f, 0.24f, 1f),
                albedo: null, normal: null, bumpScale: 1f, metallicGloss: null,
                metallic: 0.86f, smoothness: 0.68f,
                emissionMap: null, emissionColor: Color.black);

            mats["GardenWaterMat"] = CreateOrUpdateLitMat(urpLit, "GardenWaterMat",
                baseColor: new Color(0.30f, 0.74f, 0.84f, 0.92f),
                albedo: null, normal: null, bumpScale: 1f, metallicGloss: null,
                metallic: 0.08f, smoothness: 0.92f,
                emissionMap: null,
                emissionColor: new Color(0.12f, 0.42f, 0.52f));

            return mats;
        }

        private static Texture2D LoadTex(string filename)
        {
            return AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesDir}/{filename}");
        }

        private static Material CreateOrUpdateLitMat(
            Shader shader,
            string matName,
            Color baseColor,
            Texture2D albedo,
            Texture2D normal,
            float bumpScale,
            Texture2D metallicGloss,
            float metallic,
            float smoothness,
            Texture2D emissionMap,
            Color emissionColor)
        {
            string path = $"{MaterialsDir}/{matName}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader) { name = matName };
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                mat.shader = shader;
            }

            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseColor);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", baseColor);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", albedo);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", albedo);

            if (normal != null && mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", normal);
                mat.SetFloat("_BumpScale", bumpScale);
                mat.EnableKeyword("_NORMALMAP");
            }
            else
            {
                if (mat.HasProperty("_BumpMap")) mat.SetTexture("_BumpMap", null);
                mat.DisableKeyword("_NORMALMAP");
            }

            if (metallicGloss != null && mat.HasProperty("_MetallicGlossMap"))
            {
                mat.SetTexture("_MetallicGlossMap", metallicGloss);
                mat.SetFloat("_Metallic", metallic);
                mat.SetFloat("_Smoothness", smoothness);
                mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            }
            else
            {
                if (mat.HasProperty("_MetallicGlossMap")) mat.SetTexture("_MetallicGlossMap", null);
                if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
                if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
                mat.DisableKeyword("_METALLICSPECGLOSSMAP");
            }

            if (emissionMap != null || emissionColor.maxColorComponent > 0.001f)
            {
                if (mat.HasProperty("_EmissionMap")) mat.SetTexture("_EmissionMap", emissionMap);
                if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", emissionColor);
                mat.EnableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            else
            {
                if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", Color.black);
                mat.DisableKeyword("_EMISSION");
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void ConfigureFbxAndRemap(string fbxPath, Dictionary<string, Material> remap)
        {
            var importer = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (importer == null)
            {
                Debug.LogError($"[RingRaceBlenderSetup] Missing ModelImporter for {fbxPath}");
                return;
            }

            importer.isReadable = true;
            importer.importNormals = ModelImporterNormals.Import;
            importer.importTangents = ModelImporterTangents.CalculateMikk;
            importer.importAnimation = false;
            importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;

            foreach (var kv in remap)
            {
                var id = new AssetImporter.SourceAssetIdentifier(typeof(Material), kv.Key);
                importer.AddRemap(id, kv.Value);
            }

            importer.SaveAndReimport();
        }

        private static void BuildEnvironmentPrefab(Dictionary<string, Material> mats)
        {
            var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(EnvFbxPath);
            if (fbx == null)
            {
                Debug.LogError($"[RingRaceBlenderSetup] Could not load {EnvFbxPath}");
                return;
            }

            GameObject instance = Object.Instantiate(fbx);
            instance.name = "VineRingEnvironment";

            // Ensure RoadDeck has a MeshCollider for driving/raycast physics
            Transform road = instance.transform.Find("RoadDeck");
            if (road != null)
            {
                var mf = road.GetComponent<MeshFilter>();
                var mc = road.GetComponent<MeshCollider>();
                if (mc == null) mc = road.gameObject.AddComponent<MeshCollider>();
                if (mf != null) mc.sharedMesh = mf.sharedMesh;
            }

            PrefabUtility.SaveAsPrefabAsset(instance, EnvPrefabPath);
            Object.DestroyImmediate(instance);
        }

        private static void BuildSceneryPrefab()
        {
            var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(SceneryFbxPath);
            if (fbx == null)
            {
                Debug.LogWarning($"[RingRaceBlenderSetup] Sky Garden scenery FBX missing at {SceneryFbxPath}");
                return;
            }

            GameObject instance = Object.Instantiate(fbx);
            instance.name = "SkyGardenScenery";
            foreach (var col in instance.GetComponentsInChildren<Collider>(true))
            {
                Object.DestroyImmediate(col);
            }

            PrefabUtility.SaveAsPrefabAsset(instance, SceneryPrefabPath);
            Object.DestroyImmediate(instance);
        }

        private static void BuildRacerPrefab(Dictionary<string, Material> mats)
        {
            var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(RacerFbxPath);
            if (fbx == null)
            {
                Debug.LogError($"[RingRaceBlenderSetup] Could not load {RacerFbxPath}");
                return;
            }

            var wrapper = new GameObject("HoverRacer");
            GameObject instance = Object.Instantiate(fbx, wrapper.transform, true);
            instance.name = "HoverRacerMesh";

            PrefabUtility.SaveAsPrefabAsset(wrapper, RacerPrefabPath);
            Object.DestroyImmediate(wrapper);
        }
    }
}
