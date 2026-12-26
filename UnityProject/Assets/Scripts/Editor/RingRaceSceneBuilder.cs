using System.Collections.Generic;
using System.IO;
using RingRace.Unity;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace AeroplaneChess.Editor
{
    public static class RingRaceSceneBuilder
    {
        private const string Main2DScenePath = "Assets/Scenes/MainGame.unity";
        private const string RingRaceScenePath = "Assets/Scenes/AntiGravityRingRace.unity";
        private const string UrpAssetPath = "Assets/Settings/UniversalRP.asset";
        private const string Renderer3DAssetPath = "Assets/Settings/Renderer3D.asset";
        private const string VolumeProfilePath = "Assets/Settings/RingRaceVolumeProfile.asset";
        private const string SkyboxMatPath = "Assets/Materials/RingRace/SkyGardenSkybox.mat";

        [MenuItem("RingRace/Build AntiGravityRingRace Scene")]
        public static void BuildScene()
        {
            Ensure3DRendererAtIndex1();

            Directory.CreateDirectory("Assets/Scenes");
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Configure Main Camera with URP Renderer index 1 (3D) + Skybox + Post Processing + FXAA
            var camObj = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
            camObj.tag = "MainCamera";
            var cam = camObj.GetComponent<Camera>();
            cam.orthographic = false;
            cam.fieldOfView = 62f;
            cam.nearClipPlane = 0.3f;
            cam.farClipPlane = 3200f;
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.backgroundColor = new Color(0.42f, 0.74f, 0.88f, 1f);
            camObj.transform.position = new Vector3(0f, -145f, -12f);

            var urpCamData = camObj.AddComponent<UniversalAdditionalCameraData>();
            urpCamData.SetRenderer(1);
            urpCamData.renderPostProcessing = true;
            urpCamData.antialiasing = AntialiasingMode.FastApproximateAntialiasing;
            camObj.AddComponent<RingChaseCamera>();

            var sunObj = new GameObject("Sky Garden Sun");
            var sunLight = sunObj.AddComponent<Light>();
            sunLight.type = LightType.Directional;
            sunLight.color = new Color(1.0f, 0.96f, 0.86f);
            sunLight.intensity = 1.85f;
            sunLight.shadows = LightShadows.Soft;
            sunLight.shadowStrength = 0.62f;
            sunObj.transform.rotation = Quaternion.Euler(48f, -28f, 0f);

            var rimObj = new GameObject("Sky Garden Fill Light");
            var rimLight = rimObj.AddComponent<Light>();
            rimLight.type = LightType.Directional;
            rimLight.color = new Color(0.62f, 0.84f, 0.92f);
            rimLight.intensity = 0.55f;
            rimLight.shadows = LightShadows.None;
            rimObj.transform.rotation = Quaternion.Euler(18f, 142f, 0f);

            var skyMat = EnsureSkyGardenSkybox();
            RenderSettings.skybox = skyMat;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.52f, 0.76f, 0.90f, 1f);
            RenderSettings.ambientEquatorColor = new Color(0.46f, 0.62f, 0.48f, 1f);
            RenderSettings.ambientGroundColor = new Color(0.22f, 0.28f, 0.20f, 1f);
            RenderSettings.ambientIntensity = 1.12f;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
            RenderSettings.reflectionIntensity = 0.95f;
            RenderSettings.defaultReflectionResolution = 256;

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.62f, 0.82f, 0.88f, 1f);
            RenderSettings.fogDensity = 0.00028f;

            // Global URP Post-Processing Volume (ACES Tonemapping + Natural Bloom + Color Grading + Subtle Vignette)
            var profile = EnsureVolumeProfile();
            var volObj = new GameObject("Global PostProcess Volume");
            var vol = volObj.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.priority = 1f;
            vol.sharedProfile = profile;

            var controllerObj = new GameObject("RingRaceController", typeof(RingRaceController));
            controllerObj.transform.position = Vector3.zero;

            EditorSceneManager.SaveScene(scene, RingRaceScenePath);

            // Keep MainGame.unity intact at index 0 and register AntiGravityRingRace.unity at index 1
            var buildScenes = new List<EditorBuildSettingsScene>();
            if (File.Exists(Main2DScenePath))
            {
                buildScenes.Add(new EditorBuildSettingsScene(Main2DScenePath, true));
            }
            buildScenes.Add(new EditorBuildSettingsScene(RingRaceScenePath, true));
            EditorBuildSettings.scenes = buildScenes.ToArray();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[RingRaceSceneBuilder] Configured {Renderer3DAssetPath} and built Sky Garden {RingRaceScenePath}");
        }

        private static Material EnsureSkyGardenSkybox()
        {
            Directory.CreateDirectory("Assets/Materials/RingRace");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(SkyboxMatPath);
            Shader sky = Shader.Find("Skybox/Procedural");
            if (sky == null) sky = Shader.Find("Skybox/Cubemap");
            if (mat == null)
            {
                mat = new Material(sky) { name = "SkyGardenSkybox" };
                AssetDatabase.CreateAsset(mat, SkyboxMatPath);
            }
            else
            {
                mat.shader = sky;
            }

            if (mat.HasProperty("_SunSize")) mat.SetFloat("_SunSize", 0.045f);
            if (mat.HasProperty("_SunSizeConvergence")) mat.SetFloat("_SunSizeConvergence", 6f);
            if (mat.HasProperty("_AtmosphereThickness")) mat.SetFloat("_AtmosphereThickness", 0.85f);
            if (mat.HasProperty("_SkyTint")) mat.SetColor("_SkyTint", new Color(0.42f, 0.68f, 0.86f));
            if (mat.HasProperty("_GroundColor")) mat.SetColor("_GroundColor", new Color(0.55f, 0.74f, 0.78f));
            if (mat.HasProperty("_Exposure")) mat.SetFloat("_Exposure", 1.35f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static VolumeProfile EnsureVolumeProfile()
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumeProfilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, VolumeProfilePath);
            }

            if (!profile.TryGet(out Tonemapping tone))
                tone = profile.Add<Tonemapping>(true);
            tone.active = true;
            tone.mode.overrideState = true;
            tone.mode.value = TonemappingMode.ACES;

            if (!profile.TryGet(out Bloom bloom))
                bloom = profile.Add<Bloom>(true);
            bloom.active = true;
            bloom.threshold.overrideState = true;
            bloom.threshold.value = 0.95f;
            bloom.intensity.overrideState = true;
            bloom.intensity.value = 0.28f;
            bloom.scatter.overrideState = true;
            bloom.scatter.value = 0.65f;

            if (!profile.TryGet(out ColorAdjustments colorAdj))
                colorAdj = profile.Add<ColorAdjustments>(true);
            colorAdj.active = true;
            colorAdj.postExposure.overrideState = true;
            colorAdj.postExposure.value = 0.12f;
            colorAdj.contrast.overrideState = true;
            colorAdj.contrast.value = 10f;
            colorAdj.saturation.overrideState = true;
            colorAdj.saturation.value = 14f;

            if (!profile.TryGet(out Vignette vig))
                vig = profile.Add<Vignette>(true);
            vig.active = true;
            vig.intensity.overrideState = true;
            vig.intensity.value = 0.22f;
            vig.smoothness.overrideState = true;
            vig.smoothness.value = 0.48f;

            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            return profile;
        }

        private static void Ensure3DRendererAtIndex1()
        {
            var renderer3D = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(Renderer3DAssetPath);
            if (renderer3D == null)
            {
                renderer3D = ScriptableObject.CreateInstance<UniversalRendererData>();
                renderer3D.renderingMode = RenderingMode.Forward;

                var ppData = AssetDatabase.LoadAssetAtPath<PostProcessData>(
                    "Packages/com.unity.render-pipelines.universal/Runtime/Data/PostProcessData.asset");
                if (ppData != null)
                {
                    renderer3D.postProcessData = ppData;
                }

                AssetDatabase.CreateAsset(renderer3D, Renderer3DAssetPath);
                EditorUtility.SetDirty(renderer3D);
            }

            // Remove ScreenSpaceAmbientOcclusion if present (causes Blitter double-init exception on Unity 6000.7 -nographics headless tests;
            // real Poly Haven scanned AO maps are wired directly to URP Lit & GpuInstancedLit materials instead)
            if (renderer3D.rendererFeatures != null && renderer3D.rendererFeatures.Count > 0)
            {
                var rSo = new SerializedObject(renderer3D);
                var featsProp = rSo.FindProperty("m_RendererFeatures");
                var mapProp = rSo.FindProperty("m_RendererFeatureMap");
                for (int i = renderer3D.rendererFeatures.Count - 1; i >= 0; i--)
                {
                    var feat = renderer3D.rendererFeatures[i];
                    if (feat == null || feat.GetType().Name.Contains("ScreenSpaceAmbientOcclusion"))
                    {
                        if (featsProp != null && i < featsProp.arraySize) featsProp.DeleteArrayElementAtIndex(i);
                        if (mapProp != null && i < mapProp.arraySize) mapProp.DeleteArrayElementAtIndex(i);
                        if (feat != null) Object.DestroyImmediate(feat, true);
                    }
                }
                rSo.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(renderer3D);
            }

            var urpAsset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(UrpAssetPath);
            if (urpAsset == null)
            {
                Debug.LogError($"[RingRaceSceneBuilder] Could not load {UrpAssetPath}");
                return;
            }

            var so = new SerializedObject(urpAsset);
            var listProp = so.FindProperty("m_RendererDataList");
            var defaultIdxProp = so.FindProperty("m_DefaultRendererIndex");

            if (listProp != null)
            {
                if (listProp.arraySize < 2)
                {
                    listProp.arraySize = 2;
                }
                listProp.GetArrayElementAtIndex(1).objectReferenceValue = renderer3D;
            }

            if (defaultIdxProp != null)
            {
                defaultIdxProp.intValue = 0;
            }

            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(urpAsset);
            AssetDatabase.SaveAssets();
        }
    }
}
