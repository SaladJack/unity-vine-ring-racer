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
        private const string RacerFbxPath = ModelsDir + "/HoverRacer.fbx";
        private const string EnvPrefabPath = ResourcesDir + "/VineRingEnvironment.prefab";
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
            ConfigureFbxAndRemap(RacerFbxPath, new Dictionary<string, Material>
            {
                { "BodyPaint", mats["RacerBodyMat"] },
                { "CarbonTrim", mats["RacerCarbonMat"] },
                { "CanopyGlass", mats["RacerCanopyMat"] },
                { "HeadlightLED", mats["RacerHeadlightMat"] },
                { "RacerBodyMat", mats["RacerBodyMat"] },
                { "RacerCarbonMat", mats["RacerCarbonMat"] },
                { "RacerCanopyMat", mats["RacerCanopyMat"] },
                { "RacerHeadlightMat", mats["RacerHeadlightMat"] },
                { "RacerThrusterMat", mats["RacerThrusterMat"] },
                { "RacerTireMat", mats["RacerTireMat"] },
                { "RacerAlloyMat", mats["RacerAlloyMat"] },
                { "RacerBrakeMat", mats["RacerBrakeMat"] },
                { "ThrusterGlow", mats["RacerThrusterMat"] },
            });

            BuildEnvironmentPrefab(mats);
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
                baseColor: new Color(0.70f, 0.72f, 0.76f, 1f),
                albedo: LoadReal("AsphaltTrack/asphalt_track_diff_2k.jpg") ?? LoadTex("Road_Albedo.png"),
                normal: LoadReal("AsphaltTrack/asphalt_track_nor_gl_2k.jpg") ?? LoadTex("Road_Normal.png"),
                bumpScale: 2.0f,
                metallicGloss: LoadReal("AsphaltTrack/asphalt_track_metal_smooth_2k.png") ?? LoadTex("Road_MetallicSmoothness.png"),
                metallic: 1.0f,
                smoothness: 1.0f,
                emissionMap: null,
                emissionColor: Color.black);
            var roadAo = LoadReal("AsphaltTrack/asphalt_track_ao_2k.jpg");
            if (roadAo != null && mats["RoadDeckMat"].HasProperty("_OcclusionMap"))
            {
                mats["RoadDeckMat"].SetTexture("_OcclusionMap", roadAo);
                mats["RoadDeckMat"].SetFloat("_OcclusionStrength", 0.85f);
                mats["RoadDeckMat"].EnableKeyword("_OCCLUSIONMAP");
            }
            mats["RoadDeckMat"].SetTextureScale("_BaseMap", new Vector2(8f, 10f));

            mats["VineBarkMat"] = CreateOrUpdateLitMat(urpLit, "VineBarkMat",
                baseColor: new Color(0.55f, 0.56f, 0.58f, 1f),
                albedo: LoadReal("BrushedConcrete/brushed_concrete_diff_2k.jpg") ?? LoadTex("Bark_Albedo.png"),
                normal: LoadReal("BrushedConcrete/brushed_concrete_nor_gl_2k.jpg") ?? LoadTex("Bark_Normal.png"),
                bumpScale: 1.35f,
                metallicGloss: LoadReal("BrushedConcrete/brushed_concrete_metal_smooth_2k.png") ?? LoadTex("Bark_MetallicSmoothness.png"),
                metallic: 1.0f,
                smoothness: 1.0f,
                emissionMap: null,
                emissionColor: Color.black);

            mats["MetalTrussMat"] = CreateOrUpdateLitMat(urpLit, "MetalTrussMat",
                baseColor: new Color(0.76f, 0.78f, 0.82f, 1f),
                albedo: LoadReal("MetalPlate02/metal_plate_02_diff_2k.jpg") ?? LoadTex("Metal_Albedo.png"),
                normal: LoadReal("MetalPlate02/metal_plate_02_nor_gl_2k.jpg") ?? LoadTex("Metal_Normal.png"),
                bumpScale: 1.15f,
                metallicGloss: LoadReal("MetalPlate02/metal_plate_02_metal_smooth_2k.png") ?? LoadTex("Metal_MetallicSmoothness.png"),
                metallic: 1.0f,
                smoothness: 1.0f,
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
                baseColor: new Color(0.06f, 0.065f, 0.08f, 1f),
                albedo: null,
                normal: null,
                bumpScale: 1.0f,
                metallicGloss: null,
                metallic: 0.35f,
                smoothness: 0.68f,
                emissionMap: null,
                emissionColor: Color.black);

            mats["RacerTireMat"] = CreateOrUpdateLitMat(urpLit, "RacerTireMat",
                baseColor: new Color(0.055f, 0.058f, 0.064f, 1f),
                albedo: null, normal: null, bumpScale: 1f, metallicGloss: null,
                metallic: 0.02f, smoothness: 0.24f,
                emissionMap: null, emissionColor: Color.black);

            mats["RacerAlloyMat"] = CreateOrUpdateLitMat(urpLit, "RacerAlloyMat",
                baseColor: new Color(0.82f, 0.84f, 0.88f, 1f),
                albedo: null, normal: null, bumpScale: 1f, metallicGloss: null,
                metallic: 0.92f, smoothness: 0.86f,
                emissionMap: null, emissionColor: Color.black);

            mats["RacerBrakeMat"] = CreateOrUpdateLitMat(urpLit, "RacerBrakeMat",
                baseColor: new Color(0.86f, 0.14f, 0.10f, 1f),
                albedo: null, normal: null, bumpScale: 1f, metallicGloss: null,
                metallic: 0.65f, smoothness: 0.82f,
                emissionMap: null, emissionColor: Color.black);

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
                baseColor: new Color(0.72f, 0.74f, 0.78f, 1f),
                albedo: LoadReal("AsphaltTrack/asphalt_track_diff_2k.jpg") ?? LoadTex("JumpRamp_Albedo.png"),
                normal: LoadReal("AsphaltTrack/asphalt_track_nor_gl_2k.jpg") ?? LoadTex("JumpRamp_Normal.png"),
                bumpScale: 1.65f,
                metallicGloss: LoadReal("AsphaltTrack/asphalt_track_metal_smooth_2k.png") ?? LoadTex("JumpRamp_MetallicSmoothness.png"),
                metallic: 1.0f,
                smoothness: 1.0f,
                emissionMap: LoadTex("JumpRamp_Emission.png"),
                emissionColor: new Color(1.35f, 0.92f, 0.24f));
            mats["JumpRampMat"].SetTextureScale("_BaseMap", new Vector2(4f, 5f));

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
