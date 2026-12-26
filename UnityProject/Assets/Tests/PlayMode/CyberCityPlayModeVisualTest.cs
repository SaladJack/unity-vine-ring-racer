using System.Collections;
using System.IO;
using CyberCity.Core;
using CyberCity.Unity;
using NUnit.Framework;
using RingRace.Unity;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace AeroplaneChess.Tests.PlayMode
{
    public sealed class CyberCityPlayModeVisualTest
    {
        [UnityTest]
        public IEnumerator VerifyCyberCityEcsTrafficVatCrowdAndCaptureScreenshots()
        {
            var loadOp = SceneManager.LoadSceneAsync("AntiGravityRingRace", LoadSceneMode.Single);
            Assert.IsNotNull(loadOp, "AntiGravityRingRace scene must be in Build Settings");
            while (!loadOp.isDone) yield return null;

            yield return null;
            yield return null;

            var raceCtrl = Object.FindAnyObjectByType<RingRaceController>();
            var city = Object.FindAnyObjectByType<CyberCitySimulationBridge>();
            Assert.IsNotNull(raceCtrl, "RingRaceController missing in AntiGravityRingRace");
            Assert.IsNotNull(city, "CyberCitySimulationBridge missing in AntiGravityRingRace");
            Assert.IsTrue(city.IsInitialized, "CyberCitySimulationBridge must be initialized");

            // Verify mass ECS scale
            Assert.GreaterOrEqual(city.ActiveIntersectionCount, 25, "Expected 25 signalized intersections");
            Assert.GreaterOrEqual(city.ActiveVehicleCount, 400, "Expected 400+ ECS traffic vehicles");
            Assert.GreaterOrEqual(city.ActivePedestrianCount, 1000, "Expected 1000+ ECS VAT pedestrians");

            // Verify zero SkinnedMeshRenderers on pedestrians (100% VAT!)
            var skinned = Object.FindObjectsByType<SkinnedMeshRenderer>();
            Assert.AreEqual(0, skinned.Length, "Crowd must be 100% VAT with zero SkinnedMeshRenderers");

            // 1. Capture active race chase-camera view showing cyberpunk skyline, overpasses above/below ring, traffic & HUD
            raceCtrl.EnablePlayerDemoPilot(true);
            for (int i = 0; i < 32; i++)
            {
                raceCtrl.StepSimulation(0.04f);
                city.StepSimulation(0.04f);
                yield return null;
            }
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return null;

            Assert.Greater(city.FarFieldInstancedCount, 300, "Far-field static mesh instances must render");

            var mainCam = Camera.main;
            Assert.IsNotNull(mainCam, "Main Camera must exist");
            string raceOut = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "cybercity_race_playmode_preview.png"));
            yield return CaptureCameraWithHud(mainCam, raceCtrl.Hud.Canvas, raceOut, city);

            // 1b. Capture low front-3/4 hero close-up of the player supercar resting cleanly on the wet Poly Haven asphalt track
            if (raceCtrl.PlayerRacer != null)
            {
                var heroCamGo = new GameObject("HeroPreviewCamera", typeof(Camera));
                var heroCam = heroCamGo.GetComponent<Camera>();
                heroCam.CopyFrom(mainCam);
                heroCam.fieldOfView = 38f;
                var heroUrp = heroCamGo.AddComponent<UniversalAdditionalCameraData>();
                heroUrp.SetRenderer(1);
                heroUrp.renderPostProcessing = true;
                heroUrp.antialiasing = AntialiasingMode.FastApproximateAntialiasing;

                Transform pt = raceCtrl.PlayerRacer.transform;
                heroCam.transform.position = pt.position + pt.forward * 5.0f + pt.right * 2.85f + pt.up * 0.92f;
                heroCam.transform.LookAt(pt.position + pt.up * 0.22f, pt.up);
                city.SetViewerOverride(heroCam.transform);
                city.RenderInstancedNow(heroCam);
                string heroOut = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "cybercity_hero_car_preview.png"));
                SaveRenderTexture(heroCam, heroOut);
                Object.Destroy(heroCamGo);
            }

            // 2. Capture street & intersection close-up verifying near-field physics promotion, traffic lights & VAT pedestrians
            var streetCamGo = new GameObject("StreetPreviewCamera", typeof(Camera));
            var streetCam = streetCamGo.GetComponent<Camera>();
            streetCam.CopyFrom(mainCam);
            streetCam.fieldOfView = 60f;
            streetCam.farClipPlane = 2400f;
            var streetUrp = streetCamGo.AddComponent<UniversalAdditionalCameraData>();
            streetUrp.SetRenderer(1);
            streetUrp.renderPostProcessing = true;
            streetUrp.antialiasing = AntialiasingMode.FastApproximateAntialiasing;
            // Frame intersection (0, GroundY, 0) showing zebra crosswalk, queuing cars, glowing traffic lights,
            // VAT pedestrians, Tier 1 neon overpass above the street, and the giant vine ring overhead!
            Vector3 intCenter = new Vector3(0f, CyberCityLayoutSpec.GroundY, 0f);
            streetCam.transform.position = intCenter + new Vector3(-20f, 4.8f, -21f);
            streetCam.transform.LookAt(intCenter + new Vector3(4f, 5.5f, 10f), Vector3.up);

            city.SetViewerOverride(streetCam.transform);
            for (int i = 0; i < 12; i++)
            {
                city.StepSimulation(0.05f);
                yield return new WaitForFixedUpdate();
            }
            yield return null;

            Assert.Greater(city.NearFieldPhysicsCount, 0, "Expected near-field physics vehicles promoted near street intersection camera");
            Assert.Greater(city.RenderedVatPedestrianCount, 1000, "Expected 1000+ GPU-instanced VAT pedestrians rendered");

            string streetOut = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "cybercity_street_crowd_preview.png"));
            yield return CaptureCameraOnly(streetCam, streetOut, city);

            // 3. Capture wide cyberpunk metropolis + vine ring + multi-level overpasses overview (clear of foreground towers)
            streetCam.fieldOfView = 56f;
            streetCam.transform.position = new Vector3(360f, 55f, -460f);
            streetCam.transform.LookAt(new Vector3(0f, -15f, 0f), Vector3.up);
            string overviewOut = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "cybercity_overview_preview.png"));
            yield return CaptureCameraOnly(streetCam, overviewOut, city);

            city.SetViewerOverride(null);
            // (Hero close-up captured in step 1b on clean wet asphalt straightaway)

            Object.Destroy(streetCamGo);

            // Verify zero pink/error materials across entire loaded scene
            foreach (var r in Object.FindObjectsByType<MeshRenderer>())
            {
                foreach (var mat in r.sharedMaterials)
                {
                    if (mat == null) continue;
                    Assert.IsNotNull(mat.shader, $"Null shader on {mat.name}");
                    Assert.AreNotEqual("Hidden/InternalErrorShader", mat.shader.name, $"Pink error shader on {r.name}/{mat.name}");
                }
            }

            Assert.IsTrue(city.IsGpuDrivenActive, "GPU-Driven RenderMeshIndirect pipeline must be active on Vulkan/OpenGLCore!");
            Assert.Greater(city.GpuBuildingInstanceCount, 40, "City buildings must be registered in persistent GPU buffers");
            Assert.Greater(city.IndirectDrawCallCount, 0, "Expected O(1) GPU-driven RenderMeshIndirect draw calls");
            Debug.Log($"[CyberCityPlayModeVisualTest] PASSED! GpuDriven={city.IsGpuDrivenActive} (IndirectDraws={city.IndirectDrawCallCount}, GpuBuildings={city.GpuBuildingInstanceCount}), Vehicles={city.ActiveVehicleCount} (NearPhys={city.NearFieldPhysicsCount}, FarInst={city.FarFieldInstancedCount}), VATPeds={city.RenderedVatPedestrianCount}, Intersections={city.ActiveIntersectionCount}");
        }

        private static IEnumerator CaptureCameraWithHud(Camera cam, Canvas canvas, string outPath, CyberCitySimulationBridge city)
        {
            var prevMode = canvas.renderMode;
            var prevCam = canvas.worldCamera;
            var prevDist = canvas.planeDistance;
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = 1.2f;
            Canvas.ForceUpdateCanvases();
            yield return null;

            city.RenderInstancedNow(cam);
            SaveRenderTexture(cam, outPath);

            canvas.renderMode = prevMode;
            canvas.worldCamera = prevCam;
            canvas.planeDistance = prevDist;
        }

        private static IEnumerator CaptureCameraOnly(Camera cam, string outPath, CyberCitySimulationBridge city)
        {
            yield return null;
            city.RenderInstancedNow(cam);
            SaveRenderTexture(cam, outPath);
        }

        private static void SaveRenderTexture(Camera cam, string outPath)
        {
            const int w = 1920;
            const int h = 1080;
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
            var prevTarget = cam.targetTexture;
            var prevActive = RenderTexture.active;

            cam.targetTexture = rt;
            cam.Render();

            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();

            cam.targetTexture = prevTarget;
            RenderTexture.active = prevActive;
            rt.Release();
            Object.Destroy(rt);

            File.WriteAllBytes(outPath, tex.EncodeToPNG());
            Object.Destroy(tex);
            Assert.IsTrue(File.Exists(outPath), $"Failed to save screenshot {outPath}");
            Assert.Greater(new FileInfo(outPath).Length, 30000, $"Screenshot {outPath} is unexpectedly small/blank");
            Debug.Log($"[CyberCityPlayModeVisualTest] Saved {outPath}");
        }
    }
}
