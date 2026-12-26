using System.Collections.Generic;
using System.IO;
using CyberCity.Unity;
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

        [MenuItem("RingRace/Build AntiGravityRingRace Scene")]
        public static void BuildScene()
        {
            Ensure3DRendererAtIndex1();

            Directory.CreateDirectory("Assets/Scenes");
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Configure Main Camera with URP Renderer index 1 (3D) + Post Processing + FXAA
            var camObj = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
            camObj.tag = "MainCamera";
            var cam = camObj.GetComponent<Camera>();
            cam.orthographic = false;
            cam.fieldOfView = 64f;
            cam.nearClipPlane = 0.3f;
            cam.farClipPlane = 2400f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.024f, 0.036f, 0.088f, 1f);
            camObj.transform.position = new Vector3(0f, -145f, -12f);

            var urpCamData = camObj.AddComponent<UniversalAdditionalCameraData>();
            urpCamData.SetRenderer(1);
            urpCamData.renderPostProcessing = true;
            urpCamData.antialiasing = AntialiasingMode.FastApproximateAntialiasing;
            camObj.AddComponent<RingChaseCamera>();

            // Primary crisp orbital sunlight with soft shadows
            var sunObj = new GameObject("Orbital Sun Light");
            var sunLight = sunObj.AddComponent<Light>();
            sunLight.type = LightType.Directional;
            sunLight.color = new Color(1.0f, 0.96f, 0.89f);
            sunLight.intensity = 2.25f;
            sunLight.shadows = LightShadows.Soft;
            sunLight.shadowStrength = 0.78f;
            sunObj.transform.rotation = Quaternion.Euler(36f, -38f, 0f);

            // Cool secondary orbital rim light for realistic metallic/bark depth in shadows
            var rimObj = new GameObject("Orbital Rim Light");
            var rimLight = rimObj.AddComponent<Light>();
            rimLight.type = LightType.Directional;
            rimLight.color = new Color(0.48f, 0.68f, 0.95f);
            rimLight.intensity = 0.65f;
            rimLight.shadows = LightShadows.None;
            rimObj.transform.rotation = Quaternion.Euler(-30f, 145f, 0f);

            // Realistic orbital trilight ambient gradient
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.24f, 0.32f, 0.44f, 1f);
            RenderSettings.ambientEquatorColor = new Color(0.16f, 0.20f, 0.24f, 1f);
            RenderSettings.ambientGroundColor = new Color(0.08f, 0.10f, 0.12f, 1f);

            // Cyberpunk atmospheric horizon fog & deep neon ambient gradient
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.032f, 0.048f, 0.115f, 1f);
            RenderSettings.fogDensity = 0.00068f;

            // Global URP Post-Processing Volume (ACES Tonemapping + neon Bloom + subtle Vignette)
            var profile = EnsureVolumeProfile();
            var volObj = new GameObject("Global PostProcess Volume");
            var vol = volObj.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.priority = 1f;
            vol.sharedProfile = profile;

            // Self-bootstrapping RingRace controller
            var controllerObj = new GameObject("RingRaceController", typeof(RingRaceController));
            controllerObj.transform.position = Vector3.zero;

            // UE5 CitySample-style ECS Cyberpunk City, Traffic, Overpasses & VAT Crowd controller
            var cityObj = new GameObject("CyberCityECSController", typeof(CyberCitySimulationBridge));
            cityObj.transform.position = Vector3.zero;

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
            Debug.Log($"[RingRaceSceneBuilder] Configured {Renderer3DAssetPath} (index 1) and built realistic PBR {RingRaceScenePath}");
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
            {
                tone = profile.Add<Tonemapping>(true);
            }
            tone.active = true;
            tone.mode.overrideState = true;
            tone.mode.value = TonemappingMode.ACES;

            if (!profile.TryGet(out Bloom bloom))
            {
                bloom = profile.Add<Bloom>(true);
            }
            bloom.active = true;
            bloom.threshold.overrideState = true;
            bloom.threshold.value = 0.90f;
            bloom.intensity.overrideState = true;
            bloom.intensity.value = 0.48f;
            bloom.scatter.overrideState = true;
            bloom.scatter.value = 0.68f;

            if (!profile.TryGet(out Vignette vig))
            {
                vig = profile.Add<Vignette>(true);
            }
            vig.active = true;
            vig.intensity.overrideState = true;
            vig.intensity.value = 0.22f;
            vig.smoothness.overrideState = true;
            vig.smoothness.value = 0.45f;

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
