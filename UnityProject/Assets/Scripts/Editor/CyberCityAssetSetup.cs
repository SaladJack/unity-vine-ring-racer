using System.Collections.Generic;
using System.IO;
using CyberCity.Core;
using CyberCity.Unity;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace AeroplaneChess.Editor
{
    /// <summary>
    /// Automates importing all Blender 4.3.2 CyberCity textures, VAT EXRs + JSON config,
    /// FBX models, URP Lit + custom PedestrianVAT materials (with GPU Instancing enabled),
    /// building CyberCityEnvironment.prefab from CyberCityLayoutSpec (all Blender meshes,
    /// zero Unity primitives), wiring CyberCityAssetCatalog.asset, and rebuilding AntiGravityRingRace.unity.
    /// </summary>
    public static class CyberCityAssetSetup
    {
        private const string TexturesDir = "Assets/Textures/CyberCity";
        private const string ModelsDir = "Assets/Models/CyberCity";
        private const string MaterialsDir = "Assets/Materials/CyberCity";
        private const string ResourcesDir = "Assets/Resources/CyberCity";
        private const string VatDir = "Assets/VAT/Pedestrians";

        private const string BuildingsFbx = ModelsDir + "/CyberCityBuildings.fbx";
        private const string OverpassFbx = ModelsDir + "/CyberCityOverpass.fbx";
        private const string VehiclesFbx = ModelsDir + "/CyberTrafficVehicles.fbx";
        private const string PedestrianRiggedFbx = ModelsDir + "/CyberPedestrian.fbx";
        private const string PedestrianVatFbx = ModelsDir + "/CyberPedestrian_VAT.fbx";

        private const string EnvPrefabPath = ResourcesDir + "/CyberCityEnvironment.prefab";
        private const string VatConfigAssetPath = ResourcesDir + "/PedestrianVatConfig.asset";
        private const string CatalogAssetPath = ResourcesDir + "/CyberCityAssetCatalog.asset";
        private const string VatJsonPath = VatDir + "/Pedestrian_VAT_Config.json";
        private const string VatPosPath = VatDir + "/Pedestrian_VAT_Pos.exr";
        private const string VatNormPath = VatDir + "/Pedestrian_VAT_Norm.exr";

        [MenuItem("CyberCity/Setup All CyberCity Assets, VAT & Scene")]
        public static void SetupAll()
        {
            Directory.CreateDirectory(MaterialsDir);
            Directory.CreateDirectory(ResourcesDir);

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            ConfigurePbrTextures();
            ConfigureVatExrTextures();
            var mats = BuildMaterials();
            ConfigureFbxModels(mats);
            var vatConfig = BuildVatConfigAsset(mats["PedestrianVatMat"]);
            BuildEnvironmentPrefab();
            BuildAssetCatalog(mats, vatConfig);

            RingRaceSceneBuilder.BuildScene();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[CyberCityAssetSetup] Successfully configured all CyberCity PBR textures, VAT EXRs/config, FBX models, environment prefab, catalog, and AntiGravityRingRace.unity!");
        }

        private static void ConfigurePbrTextures()
        {
            if (!Directory.Exists(TexturesDir)) return;
            foreach (string file in Directory.GetFiles(TexturesDir, "*.png"))
            {
                string path = file.Replace("\\", "/");
                var imp = AssetImporter.GetAtPath(path) as TextureImporter;
                if (imp == null) continue;

                string name = Path.GetFileNameWithoutExtension(path);
                bool isNormal = name.EndsWith("_Normal");
                bool isLinear = name.EndsWith("_MetallicSmoothness");

                imp.textureType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                imp.sRGBTexture = !isNormal && !isLinear;
                imp.wrapMode = name.StartsWith("NeonBillboard_") ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
                imp.filterMode = FilterMode.Trilinear;
                imp.anisoLevel = 8;
                imp.mipmapEnabled = true;
                imp.maxTextureSize = 1024;
                imp.SaveAndReimport();
            }
        }

        private static void ConfigureVatExrTextures()
        {
            foreach (string path in new[] { VatPosPath, VatNormPath })
            {
                var imp = AssetImporter.GetAtPath(path) as TextureImporter;
                if (imp == null)
                {
                    Debug.LogError($"[CyberCityAssetSetup] Missing VAT TextureImporter at {path}");
                    continue;
                }
                imp.textureType = TextureImporterType.Default;
                imp.sRGBTexture = false;
                imp.mipmapEnabled = false;
                imp.npotScale = TextureImporterNPOTScale.None;
                imp.filterMode = FilterMode.Point;
                imp.wrapMode = TextureWrapMode.Clamp;
                imp.textureCompression = TextureImporterCompression.Uncompressed;
                imp.isReadable = true;
                imp.maxTextureSize = 4096;
                imp.SaveAndReimport();
            }
        }

        private static Dictionary<string, Material> BuildMaterials()
        {
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Shader vatShader = Shader.Find("CyberCity/PedestrianVAT");
            if (vatShader == null)
            {
                Debug.LogError("[CyberCityAssetSetup] Shader 'CyberCity/PedestrianVAT' not found! Falling back to URP Lit.");
                vatShader = urpLit;
            }

            var m = new Dictionary<string, Material>();

            m["BuildingFacadeAMat"] = MakeLit(urpLit, "BuildingFacadeAMat", Color.white, "BuildingFacadeA_Albedo.png", "BuildingFacadeA_Normal.png", "BuildingFacadeA_MetallicSmoothness.png", "BuildingFacadeA_Emission.png", new Color(2.4f, 2.5f, 2.8f), 1.0f, 1.0f, 1.2f);
            m["BuildingFacadeBMat"] = MakeLit(urpLit, "BuildingFacadeBMat", Color.white, "BuildingFacadeB_Albedo.png", "BuildingFacadeB_Normal.png", "BuildingFacadeB_MetallicSmoothness.png", "BuildingFacadeB_Emission.png", new Color(2.2f, 2.0f, 1.9f), 1.0f, 1.0f, 1.35f);
            m["BuildingFacadeCMat"] = MakeLit(urpLit, "BuildingFacadeCMat", Color.white, "BuildingFacadeC_Albedo.png", "BuildingFacadeC_Normal.png", "BuildingFacadeC_MetallicSmoothness.png", "BuildingFacadeC_Emission.png", new Color(2.4f, 2.2f, 2.8f), 1.0f, 1.0f, 1.2f);
            m["CityRoadMat"] = MakeLit(urpLit, "CityRoadMat", Color.white, "CityRoad_Albedo.png", "CityRoad_Normal.png", "CityRoad_MetallicSmoothness.png", "CityRoad_Emission.png", new Color(1.6f, 2.0f, 2.2f), 1.0f, 1.0f, 1.1f);
            m["OverpassConcreteMat"] = MakeLit(urpLit, "OverpassConcreteMat", Color.white, "OverpassConcrete_Albedo.png", "OverpassConcrete_Normal.png", "OverpassConcrete_MetallicSmoothness.png", "OverpassConcrete_Emission.png", new Color(2.0f, 2.2f, 2.6f), 1.0f, 1.0f, 1.25f);
            m["NeonBillboardMat"] = MakeLit(urpLit, "NeonBillboardMat", Color.white, "NeonBillboard_Albedo.png", "NeonBillboard_Normal.png", "NeonBillboard_MetallicSmoothness.png", "NeonBillboard_Emission.png", new Color(2.8f, 2.8f, 2.8f), 1.0f, 1.0f, 0.8f);
            m["MetalTrimMat"] = MakeLit(urpLit, "MetalTrimMat", new Color(0.16f, 0.19f, 0.25f), null, null, null, null, Color.black, 0.82f, 0.65f, 1f);
            m["CrosswalkPaintMat"] = MakeLit(urpLit, "CrosswalkPaintMat", new Color(0.88f, 0.92f, 0.96f), null, null, null, null, new Color(0.18f, 0.22f, 0.26f), 0.05f, 0.45f, 1f);
            m["NeonCyanMat"] = MakeLit(urpLit, "NeonCyanMat", new Color(0.18f, 0.92f, 1.0f), null, null, null, null, new Color(0.45f, 2.6f, 3.0f), 0.1f, 0.9f, 1f);
            m["NeonMagentaMat"] = MakeLit(urpLit, "NeonMagentaMat", new Color(1.0f, 0.22f, 0.78f), null, null, null, null, new Color(2.8f, 0.45f, 2.2f), 0.1f, 0.9f, 1f);
            m["NeonAmberMat"] = MakeLit(urpLit, "NeonAmberMat", new Color(1.0f, 0.72f, 0.16f), null, null, null, null, new Color(2.8f, 1.75f, 0.35f), 0.1f, 0.9f, 1f);

            // Traffic light emissive indicator materials
            m["SignalRedMat"] = MakeLit(urpLit, "SignalRedMat", new Color(1.0f, 0.15f, 0.12f), null, null, null, null, new Color(3.6f, 0.30f, 0.22f), 0.0f, 0.9f, 1f);
            m["SignalYellowMat"] = MakeLit(urpLit, "SignalYellowMat", new Color(1.0f, 0.82f, 0.12f), null, null, null, null, new Color(3.4f, 2.5f, 0.28f), 0.0f, 0.9f, 1f);
            m["SignalGreenMat"] = MakeLit(urpLit, "SignalGreenMat", new Color(0.15f, 1.0f, 0.42f), null, null, null, null, new Color(0.35f, 3.2f, 1.1f), 0.0f, 0.9f, 1f);
            m["CrosswalkWalkMat"] = MakeLit(urpLit, "CrosswalkWalkMat", new Color(0.20f, 0.96f, 1.0f), null, null, null, null, new Color(0.35f, 2.8f, 3.2f), 0.0f, 0.9f, 1f);
            m["CrosswalkStopMat"] = MakeLit(urpLit, "CrosswalkStopMat", new Color(1.0f, 0.22f, 0.18f), null, null, null, null, new Color(3.0f, 0.35f, 0.25f), 0.0f, 0.9f, 1f);

            // Traffic vehicles (4 distinct body mats so MaterialPropertyBlock/instancing works cleanly)
            m["TrafficBodyMat"] = MakeLit(urpLit, "TrafficBodyMat", Color.white, "TrafficCar_Albedo.png", "TrafficCar_Normal.png", "TrafficCar_MetallicSmoothness.png", "TrafficCar_Emission.png", new Color(0.45f, 0.95f, 1.2f), 1.0f, 1.0f, 1.0f);
            m["TrafficTrimMat"] = MakeLit(urpLit, "TrafficTrimMat", new Color(0.08f, 0.10f, 0.14f), null, null, null, null, Color.black, 0.55f, 0.65f, 1f);
            m["TrafficHeadlightMat"] = MakeLit(urpLit, "TrafficHeadlightMat", new Color(0.95f, 0.98f, 1.0f), null, null, null, null, new Color(3.0f, 3.4f, 4.0f), 0.0f, 0.95f, 1f);
            m["TrafficTaillightMat"] = MakeLit(urpLit, "TrafficTaillightMat", new Color(1.0f, 0.15f, 0.20f), null, null, null, null, new Color(3.4f, 0.35f, 0.40f), 0.0f, 0.95f, 1f);

            // Custom URP HLSL VAT Pedestrian Material
            string vatMatPath = $"{MaterialsDir}/PedestrianVatMat.mat";
            var vatMat = AssetDatabase.LoadAssetAtPath<Material>(vatMatPath);
            if (vatMat == null)
            {
                vatMat = new Material(vatShader) { name = "PedestrianVatMat" };
                AssetDatabase.CreateAsset(vatMat, vatMatPath);
            }
            else
            {
                vatMat.shader = vatShader;
            }
            vatMat.enableInstancing = true;
            if (vatMat.HasProperty("_BaseMap")) vatMat.SetTexture("_BaseMap", LoadTex("Pedestrian_Albedo.png"));
            if (vatMat.HasProperty("_BaseColor")) vatMat.SetColor("_BaseColor", Color.white);
            if (vatMat.HasProperty("_EmissionMap")) vatMat.SetTexture("_EmissionMap", LoadTex("Pedestrian_Emission.png"));
            if (vatMat.HasProperty("_EmissionColor")) vatMat.SetColor("_EmissionColor", new Color(1.4f, 1.4f, 1.4f));
            if (vatMat.HasProperty("_Metallic")) vatMat.SetFloat("_Metallic", 0.25f);
            if (vatMat.HasProperty("_Smoothness")) vatMat.SetFloat("_Smoothness", 0.48f);
            EditorUtility.SetDirty(vatMat);
            m["PedestrianVatMat"] = vatMat;

            AssetDatabase.SaveAssets();
            return m;
        }

        private static Texture2D LoadTex(string file) => AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesDir}/{file}");

        private static Material MakeLit(
            Shader shader, string matName, Color baseColor,
            string albedo, string normal, string metalGloss, string emission,
            Color emitColor, float metallic, float smoothness, float bumpScale)
        {
            string path = $"{MaterialsDir}/{matName}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader) { name = matName };
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                mat.shader = shader;
            }
            mat.enableInstancing = true;

            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseColor);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", albedo != null ? LoadTex(albedo) : null);

            if (normal != null && mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", LoadTex(normal));
                mat.SetFloat("_BumpScale", bumpScale);
                mat.EnableKeyword("_NORMALMAP");
            }
            else mat.DisableKeyword("_NORMALMAP");

            if (metalGloss != null && mat.HasProperty("_MetallicGlossMap"))
            {
                mat.SetTexture("_MetallicGlossMap", LoadTex(metalGloss));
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

            // Ensure _EMISSION keyword persists cleanly in Unity 6 URP serialized materials
            if (emission != null || emitColor.maxColorComponent > 0.001f)
            {
                if (mat.HasProperty("_EmissionMap")) mat.SetTexture("_EmissionMap", emission != null ? LoadTex(emission) : null);
                if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", emitColor);
                mat.EnableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeIndirectEmission;
            }
            else
            {
                if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", Color.black);
                mat.DisableKeyword("_EMISSION");
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void ConfigureFbxModels(Dictionary<string, Material> mats)
        {
            RemapFbx(BuildingsFbx, false, mats);
            RemapFbx(OverpassFbx, false, mats);
            RemapFbx(VehiclesFbx, false, mats);
            RemapFbx(PedestrianRiggedFbx, true, mats);
            RemapFbx(PedestrianVatFbx, false, mats);
        }

        private static void RemapFbx(string path, bool importAnim, Dictionary<string, Material> mats)
        {
            var imp = AssetImporter.GetAtPath(path) as ModelImporter;
            if (imp == null)
            {
                Debug.LogError($"[CyberCityAssetSetup] Missing ModelImporter for {path}");
                return;
            }
            imp.isReadable = true;
            imp.importNormals = ModelImporterNormals.Import;
            imp.importTangents = ModelImporterTangents.CalculateMikk;
            imp.importAnimation = importAnim;
            imp.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            foreach (var kv in mats)
            {
                imp.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), kv.Key), kv.Value);
            }
            imp.SaveAndReimport();
        }

        private static VatAnimationConfig BuildVatConfigAsset(Material vatMat)
        {
            var cfg = AssetDatabase.LoadAssetAtPath<VatAnimationConfig>(VatConfigAssetPath);
            if (cfg == null)
            {
                cfg = ScriptableObject.CreateInstance<VatAnimationConfig>();
                AssetDatabase.CreateAsset(cfg, VatConfigAssetPath);
            }
            string json = File.ReadAllText(VatJsonPath);
            cfg.PopulateFromJson(json);
            cfg.PositionTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(VatPosPath);
            cfg.NormalTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(VatNormPath);

            var vatFbx = AssetDatabase.LoadAssetAtPath<GameObject>(PedestrianVatFbx);
            if (vatFbx != null)
            {
                var mf = vatFbx.GetComponentInChildren<MeshFilter>(true);
                if (mf != null) cfg.VatMesh = mf.sharedMesh;
            }

            cfg.ApplyToMaterial(vatMat);
            EditorUtility.SetDirty(cfg);
            EditorUtility.SetDirty(vatMat);
            AssetDatabase.SaveAssets();
            return cfg;
        }

        private static void BuildEnvironmentPrefab()
        {
            var layout = new CyberCityLayoutSpec();
            var bldgRoot = AssetDatabase.LoadAssetAtPath<GameObject>(BuildingsFbx);
            var overRoot = AssetDatabase.LoadAssetAtPath<GameObject>(OverpassFbx);
            if (bldgRoot == null || overRoot == null)
            {
                Debug.LogError("[CyberCityAssetSetup] Missing CyberCityBuildings.fbx or CyberCityOverpass.fbx!");
                return;
            }

            var root = new GameObject("CyberCityEnvironment");

            // Helper preserving the FBX child's internal (-90, 0, 0) rotation and (100, 100, 100) cm->m scale!
            GameObject FindChild(GameObject src, string name) => src.transform.Find(name)?.gameObject;
            GameObject Spawn(GameObject template, Transform parent, Vector3 pos, Quaternion rot, Vector3 scale, int layer = CyberPhysicsVehicle.CyberCityStaticLayer)
            {
                if (template == null) return null;
                var pivot = new GameObject(template.name);
                pivot.layer = layer;
                pivot.transform.SetParent(parent, false);
                pivot.transform.position = pos;
                pivot.transform.rotation = rot;
                pivot.transform.localScale = scale;

                var go = Object.Instantiate(template, pivot.transform, false);
                go.name = template.name + "_Mesh";
                go.layer = layer;
                go.transform.localPosition = Vector3.zero;
                // Preserve template.transform.localRotation & localScale from Blender FBX import!
                return pivot;
            }

            // 1. Buildings
            var bldgGroup = new GameObject("Buildings").transform;
            bldgGroup.SetParent(root.transform, false);
            GameObject[] bldgTemplates =
            {
                FindChild(bldgRoot, "Skyscraper_TowerA"),
                FindChild(bldgRoot, "Skyscraper_ArcologyB"),
                FindChild(bldgRoot, "Megablock_MidRiseC"),
                FindChild(bldgRoot, "Tower_CyberSpireD"),
            };
            foreach (var b in layout.Buildings)
            {
                Spawn(bldgTemplates[(int)b.Variant], bldgGroup, b.BasePosition, Quaternion.Euler(0f, b.YawDegrees, 0f), b.Scale);
            }

            // 2. Holographic Neon Billboards
            var bbGroup = new GameObject("Billboards").transform;
            bbGroup.SetParent(root.transform, false);
            var bbVert = FindChild(bldgRoot, "Billboard_VerticalHolo");
            var bbWide = FindChild(bldgRoot, "Billboard_WideSkySign");
            foreach (var bb in layout.Billboards)
            {
                Spawn(bb.IsWide ? bbWide : bbVert, bbGroup, bb.Position, Quaternion.Euler(0f, bb.YawDegrees, 0f), Vector3.one * bb.Scale);
            }

            // 3. Ground City Street Grid (Intersections + Straight Road Segments + Sidewalks + Dark Base Ground Slab)
            var roadGroup = new GameObject("GroundStreetGrid").transform;
            roadGroup.SetParent(root.transform, false);
            var intTile = FindChild(overRoot, "Road_IntersectionTile");
            var strTile = FindChild(overRoot, "Road_StraightSegment");
            float gy = CyberCityLayoutSpec.GroundY;

            // Ground plane slab (uses Road_StraightSegment scaled underneath city blocks so no void gaps exist)
            var groundBase = Spawn(strTile, roadGroup, new Vector3(0f, gy - 0.5f, 0f), Quaternion.identity, new Vector3(58f, 1.0f, 44f));
            if (groundBase != null)
            {
                groundBase.name = "CityGroundBaseSlab";
                var col = groundBase.AddComponent<BoxCollider>();
                col.size = new Vector3(16f, 0.5f, 20f);
                col.center = new Vector3(0f, -0.25f, 0f);
            }

            foreach (var ic in layout.Intersections)
            {
                var tile = Spawn(intTile, roadGroup, ic, Quaternion.identity, Vector3.one);
                if (tile != null)
                {
                    var col = tile.AddComponent<BoxCollider>();
                    col.size = new Vector3(24f, 0.5f, 24f);
                    col.center = new Vector3(0f, -0.25f, 0f);
                }
            }

            // NS segments between intersections
            foreach (float x in CyberCityLayoutSpec.GridXs)
            {
                for (int iz = 0; iz < CyberCityLayoutSpec.GridZs.Length - 1; iz++)
                {
                    float z0 = CyberCityLayoutSpec.GridZs[iz] + CyberCityLayoutSpec.IntersectionHalfSize;
                    float z1 = CyberCityLayoutSpec.GridZs[iz + 1] - CyberCityLayoutSpec.IntersectionHalfSize;
                    float len = z1 - z0;
                    var seg = Spawn(strTile, roadGroup, new Vector3(x, gy, (z0 + z1) * 0.5f), Quaternion.identity, new Vector3(1f, 1f, len / 20f));
                    if (seg != null)
                    {
                        var col = seg.AddComponent<BoxCollider>();
                        col.size = new Vector3(16f, 0.5f, 20f);
                        col.center = new Vector3(0f, -0.25f, 0f);
                    }
                }
            }
            // EW segments between intersections
            foreach (float z in CyberCityLayoutSpec.GridZs)
            {
                for (int ix = 0; ix < CyberCityLayoutSpec.GridXs.Length - 1; ix++)
                {
                    float x0 = CyberCityLayoutSpec.GridXs[ix] + CyberCityLayoutSpec.IntersectionHalfSize;
                    float x1 = CyberCityLayoutSpec.GridXs[ix + 1] - CyberCityLayoutSpec.IntersectionHalfSize;
                    float len = x1 - x0;
                    var seg = Spawn(strTile, roadGroup, new Vector3((x0 + x1) * 0.5f, gy, z), Quaternion.Euler(0f, 90f, 0f), new Vector3(1f, 1f, len / 20f));
                    if (seg != null)
                    {
                        var col = seg.AddComponent<BoxCollider>();
                        col.size = new Vector3(16f, 0.5f, 20f);
                        col.center = new Vector3(0f, -0.25f, 0f);
                    }
                }
            }

            // 4. Multi-Level Elevated Overpasses (Tiers 1..4 weaving BOTH above AND below the ring!)
            var overGroup = new GameObject("ElevatedOverpasses").transform;
            overGroup.SetParent(root.transform, false);
            var deckTpl = FindChild(overRoot, "Overpass_DeckSegment");
            var pillarTpl = FindChild(overRoot, "Overpass_Pillar");

            foreach (var seg in layout.OverpassSegments)
            {
                int pieces = Mathf.Max(1, Mathf.RoundToInt(seg.Length / 20f));
                float scaleZ = seg.Length / (pieces * 20f);
                Quaternion rot = Quaternion.Euler(0f, seg.YawDegrees, 0f);
                for (int p = 0; p < pieces; p++)
                {
                    float f = (p + 0.5f) / pieces;
                    Vector3 pos = Vector3.Lerp(seg.Start, seg.End, f);
                    var deck = Spawn(deckTpl, overGroup, pos, rot, new Vector3(1f, 1f, scaleZ));
                    if (deck != null)
                    {
                        deck.name = $"OverpassDeck_T{seg.Tier}";
                        var col = deck.AddComponent<BoxCollider>();
                        col.size = new Vector3(14f, 0.6f, 20f);
                        col.center = new Vector3(0f, -0.3f, 0f);
                    }
                }
            }

            foreach (var top in layout.OverpassPillars)
            {
                float height = Mathf.Max(10f, top.y - gy);
                Spawn(pillarTpl, overGroup, top, Quaternion.identity, new Vector3(1f, height / 20f, 1f));
            }

            // 5. Traffic Light Poles & Street Lamps
            var propsGroup = new GameObject("StreetFurniture").transform;
            propsGroup.SetParent(root.transform, false);
            var poleTpl = FindChild(overRoot, "TrafficLight_Pole");
            var lampTpl = FindChild(bldgRoot, "StreetLamp_Cyber");

            foreach (var pole in layout.TrafficPoles)
            {
                Spawn(poleTpl, propsGroup, pole.BasePosition, Quaternion.Euler(0f, pole.YawDegrees, 0f), Vector3.one);
            }
            foreach (var (pos, yaw) in layout.StreetLamps)
            {
                Spawn(lampTpl, propsGroup, pos, Quaternion.Euler(0f, yaw, 0f), Vector3.one);
            }

            PrefabUtility.SaveAsPrefabAsset(root, EnvPrefabPath);
            Object.DestroyImmediate(root);
        }

        private static void BuildAssetCatalog(Dictionary<string, Material> mats, VatAnimationConfig vatConfig)
        {
            var cat = AssetDatabase.LoadAssetAtPath<CyberCityAssetCatalog>(CatalogAssetPath);
            if (cat == null)
            {
                cat = ScriptableObject.CreateInstance<CyberCityAssetCatalog>();
                AssetDatabase.CreateAsset(cat, CatalogAssetPath);
            }

            cat.CityEnvironmentPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(EnvPrefabPath);

            // Bake FBX child node rotation (-90,0,0) and scale (100,100,100 cm->m) into standalone Unity-space Mesh assets
            // so Graphics.RenderMeshInstanced and CyberPhysicsVehicle render at true 1:1 meter scale facing +Z!
            string bakedMeshesDir = ResourcesDir + "/Meshes";
            Directory.CreateDirectory(bakedMeshesDir);

            Mesh BakeChildMesh(GameObject fbxRoot, string childName, string outName)
            {
                Transform child = fbxRoot?.transform.Find(childName);
                var mf = child?.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) return null;

                Mesh src = mf.sharedMesh;
                Matrix4x4 xf = Matrix4x4.TRS(Vector3.zero, child.localRotation, child.localScale);

                string assetPath = $"{bakedMeshesDir}/{outName}.asset";
                Mesh dst = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
                if (dst == null)
                {
                    dst = new Mesh { name = outName };
                    AssetDatabase.CreateAsset(dst, assetPath);
                }
                else
                {
                    dst.Clear();
                }

                Vector3[] verts = src.vertices;
                Vector3[] norms = src.normals;
                for (int i = 0; i < verts.Length; i++)
                {
                    verts[i] = xf.MultiplyPoint3x4(verts[i]);
                }
                if (norms != null && norms.Length == verts.Length)
                {
                    Matrix4x4 nMat = xf.inverse.transpose;
                    for (int i = 0; i < norms.Length; i++)
                    {
                        norms[i] = nMat.MultiplyVector(norms[i]).normalized;
                    }
                }

                dst.vertices = verts;
                dst.normals = norms;
                dst.uv = src.uv;
                dst.uv2 = src.uv2;
                dst.subMeshCount = src.subMeshCount;
                for (int sm = 0; sm < src.subMeshCount; sm++)
                {
                    dst.SetTriangles(src.GetTriangles(sm), sm);
                }
                dst.RecalculateTangents();
                dst.RecalculateBounds();
                EditorUtility.SetDirty(dst);
                return dst;
            }

            var vehRoot = AssetDatabase.LoadAssetAtPath<GameObject>(VehiclesFbx);
            string[] vehNames = { "CyberSedan", "CyberHoverVan", "CyberTruck", "CyberSpinnerTaxi" };
            cat.VehicleLod0Meshes = new Mesh[4];
            cat.VehicleLod1Meshes = new Mesh[4];
            cat.VehicleBodyMaterials = new Material[4];
            for (int i = 0; i < 4; i++)
            {
                cat.VehicleLod0Meshes[i] = BakeChildMesh(vehRoot, $"{vehNames[i]}_LOD0", $"{vehNames[i]}_LOD0_Unity");
                cat.VehicleLod1Meshes[i] = BakeChildMesh(vehRoot, $"{vehNames[i]}_LOD1", $"{vehNames[i]}_LOD1_Unity");
                cat.VehicleBodyMaterials[i] = mats["TrafficBodyMat"];
            }
            cat.VehicleTrimMaterial = mats["TrafficTrimMat"];
            cat.VehicleHeadlightMaterial = mats["TrafficHeadlightMat"];
            cat.VehicleTaillightMaterial = mats["TrafficTaillightMat"];

            cat.PedestrianVatConfig = vatConfig;
            cat.PedestrianVatMesh = vatConfig != null ? vatConfig.VatMesh : null;
            cat.PedestrianVatMaterial = mats["PedestrianVatMat"];

            var overRoot = AssetDatabase.LoadAssetAtPath<GameObject>(OverpassFbx);
            cat.TrafficLampMesh = BakeChildMesh(overRoot, "TrafficLight_Lens", "TrafficLight_Lens_Unity");
            cat.SignalRedMat = mats["SignalRedMat"];
            cat.SignalYellowMat = mats["SignalYellowMat"];
            cat.SignalGreenMat = mats["SignalGreenMat"];
            cat.CrosswalkWalkMat = mats["CrosswalkWalkMat"];
            cat.CrosswalkStopMat = mats["CrosswalkStopMat"];

            cat.GpuCullCompute = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Shaders/CyberCity/CyberCityGpuCull.compute");
            cat.GpuInstancedShader = Shader.Find("CyberCity/GpuInstancedLit");

            EditorUtility.SetDirty(cat);
            AssetDatabase.SaveAssets();
        }

        [MenuItem("CyberCity/Wire GPU-Driven Shaders to Catalog")]
        public static void WireGpuDrivenAssets()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var cat = AssetDatabase.LoadAssetAtPath<CyberCityAssetCatalog>(CatalogAssetPath);
            if (cat == null)
            {
                Debug.LogError($"[CyberCityAssetSetup] Missing catalog at {CatalogAssetPath}");
                return;
            }
            cat.GpuCullCompute = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Shaders/CyberCity/CyberCityGpuCull.compute");
            cat.GpuInstancedShader = Shader.Find("CyberCity/GpuInstancedLit");
            if (cat.GpuCullCompute == null) Debug.LogError("[CyberCityAssetSetup] Failed to load CyberCityGpuCull.compute!");
            if (cat.GpuInstancedShader == null) Debug.LogError("[CyberCityAssetSetup] Failed to find shader CyberCity/GpuInstancedLit!");
            EditorUtility.SetDirty(cat);
            AssetDatabase.SaveAssets();
            Debug.Log($"[CyberCityAssetSetup] Wired GPU-Driven assets: compute={cat.GpuCullCompute != null}, shader={cat.GpuInstancedShader != null}");
        }
    }
}
