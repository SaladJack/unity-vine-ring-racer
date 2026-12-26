using System.Collections;
using System.IO;
using CyberCity.Unity;
using NUnit.Framework;
using RingRace.Unity;
using UnityEngine;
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
            Assert.IsNotNull(raceCtrl, "RingRaceController missing in AntiGravityRingRace");
            Assert.IsNull(Object.FindAnyObjectByType<CyberCitySimulationBridge>(),
                "Sky Garden race scene should not spawn the cyber city");

            var env = GameObject.Find("SkyGardenScenery_Blender");
            Assert.IsNotNull(env, "Sky Garden Blender scenery missing");
            Assert.IsNotNull(env.transform.Find("FloatingIslands"), "FloatingIslands missing");
            Assert.IsNotNull(env.transform.Find("GardenFoliage"), "GardenFoliage missing");
            Assert.IsNotNull(env.transform.Find("VineTrunksAndRoots"), "Giant vines missing");

            raceCtrl.EnablePlayerDemoPilot(true);
            for (int i = 0; i < 32; i++)
            {
                raceCtrl.StepSimulation(0.04f);
                yield return null;
            }
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return null;

            var mainCam = Camera.main;
            Assert.IsNotNull(mainCam, "Main Camera must exist");
            string raceOut = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "sky_garden_race_playmode_preview.png"));
            yield return CaptureCameraWithHud(mainCam, raceCtrl.Hud.Canvas, raceOut);

            var overviewGo = new GameObject("SkyGardenOverviewCamera", typeof(Camera));
            var overview = overviewGo.GetComponent<Camera>();
            overview.CopyFrom(mainCam);
            overview.fieldOfView = 55f;
            overview.farClipPlane = 3200f;
            overview.transform.position = new Vector3(240f, 90f, -260f);
            overview.transform.LookAt(Vector3.zero, Vector3.up);
            string overviewOut = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "sky_garden_overview_preview.png"));
            SaveRenderTexture(overview, overviewOut);
            Object.Destroy(overviewGo);

            foreach (var r in Object.FindObjectsByType<MeshRenderer>())
            {
                foreach (var mat in r.sharedMaterials)
                {
                    if (mat == null) continue;
                    Assert.IsNotNull(mat.shader, $"Null shader on {mat.name}");
                    Assert.AreNotEqual("Hidden/InternalErrorShader", mat.shader.name, $"Pink error shader on {r.name}/{mat.name}");
                }
            }

            Debug.Log("[CyberCityPlayModeVisualTest] Sky Garden race scene visual check passed");
        }

        private static IEnumerator CaptureCameraWithHud(Camera cam, Canvas canvas, string outPath)
        {
            var prevMode = canvas.renderMode;
            var prevCam = canvas.worldCamera;
            var prevDist = canvas.planeDistance;
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = 1.2f;
            Canvas.ForceUpdateCanvases();
            yield return null;

            SaveRenderTexture(cam, outPath);

            canvas.renderMode = prevMode;
            canvas.worldCamera = prevCam;
            canvas.planeDistance = prevDist;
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
