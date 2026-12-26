using System.Collections;
using System.IO;
using NUnit.Framework;
using RingRace.Unity;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace AeroplaneChess.Tests.PlayMode
{
    public sealed class RingRaceVisualTest
    {
        [UnityTest]
        public IEnumerator CaptureAntiGravityRingRacePreview()
        {
            var loadOp = SceneManager.LoadSceneAsync("AntiGravityRingRace", LoadSceneMode.Single);
            Assert.IsNotNull(loadOp, "AntiGravityRingRace scene must be registered in Build Settings");
            while (!loadOp.isDone)
            {
                yield return null;
            }

            yield return null;
            yield return null;

            var controller = Object.FindAnyObjectByType<RingRaceController>();
            Assert.IsNotNull(controller, "RingRaceController should exist in AntiGravityRingRace scene");
            Assert.IsNotNull(controller.PlayerRacer, "PlayerRacer should be spawned");
            Assert.AreEqual(4, controller.AllRacers.Count, "Expected Player + 3 AI rivals");

            // Verify zero pink/missing materials across all rendered objects
            var renderers = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None);
            Assert.Greater(renderers.Length, 20, "Procedural vine track and racers should create 3D meshes");
            foreach (var r in renderers)
            {
                Assert.IsNotNull(r.sharedMaterial, $"Renderer {r.name} has null material");
                Assert.IsNotNull(r.sharedMaterial.shader, $"Renderer {r.name} has null shader");
                Assert.AreNotEqual("Hidden/InternalErrorShader", r.sharedMaterial.shader.name,
                    $"Renderer {r.name} is using pink error shader!");
            }

            // Drive with the default AI autopilot on real fixed updates so the chase camera matches Play Mode.
            controller.EnablePlayerDemoPilot(true);
            Time.captureDeltaTime = Time.fixedDeltaTime;
            for (int i = 0; i < 180; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Time.captureDeltaTime = 0f;
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return null;

            var cam = Camera.main;
            Assert.IsNotNull(cam, "Main Camera must exist");
            var canvas = controller.Hud.Canvas;
            Assert.IsNotNull(canvas, "RingRaceHUD Canvas must exist");

            // Temporarily bind HUD Canvas to Main Camera so exact 1920x1080 RenderTexture captures both 3D world + Chinese HUD
            var prevMode = canvas.renderMode;
            var prevCam = canvas.worldCamera;
            var prevPlaneDist = canvas.planeDistance;

            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = 1.2f;
            Canvas.ForceUpdateCanvases();
            yield return null;

            const int width = 1920;
            const int height = 1080;
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var prevTarget = cam.targetTexture;
            var prevActive = RenderTexture.active;

            cam.targetTexture = rt;
            cam.Render();

            RenderTexture.active = rt;
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();

            cam.targetTexture = prevTarget;
            RenderTexture.active = prevActive;
            rt.Release();
            Object.Destroy(rt);

            canvas.renderMode = prevMode;
            canvas.worldCamera = prevCam;
            canvas.planeDistance = prevPlaneDist;

            string outPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "ring_race_preview.png"));
            File.WriteAllBytes(outPath, tex.EncodeToPNG());
            Object.Destroy(tex);

            Assert.IsTrue(File.Exists(outPath), $"Preview PNG was not created at {outPath}");
            Assert.Greater(new FileInfo(outPath).Length, 30000, "Preview PNG should not be empty/blank");
            Debug.Log($"[RingRaceVisualTest] Saved rendered preview to {outPath}");

            var env = GameObject.Find("SkyGardenScenery_Blender");
            Assert.IsNotNull(env, "Sky Garden scenery missing");
            Assert.IsNotNull(env.transform.Find("FloatingIslands"), "FloatingIslands missing from Sky Garden");
            Assert.IsNotNull(env.transform.Find("GardenFoliage"), "GardenFoliage missing from Sky Garden");

            var overviewGo = new GameObject("SkyGardenOverviewCamera", typeof(Camera));
            var overview = overviewGo.GetComponent<Camera>();
            overview.CopyFrom(cam);
            overview.fieldOfView = 52f;
            overview.farClipPlane = 3200f;
            overview.transform.position = new Vector3(260f, 110f, -280f);
            overview.transform.LookAt(new Vector3(0f, 10f, 0f), Vector3.up);
            SaveCameraPng(overview, Path.GetFullPath(Path.Combine(Application.dataPath, "..", "sky_garden_overview_preview.png")));

            if (controller.PlayerRacer != null)
            {
                Transform pt = controller.PlayerRacer.transform;
                overview.fieldOfView = 48f;
                overview.transform.position = pt.position - pt.forward * 7.5f + pt.up * 2.4f + pt.right * 3.2f;
                overview.transform.LookAt(pt.position + pt.up * 0.6f, pt.up);
                SaveCameraPng(overview, Path.GetFullPath(Path.Combine(Application.dataPath, "..", "sky_garden_chase_close_preview.png")));
            }

            Object.Destroy(overviewGo);
        }

        private static void SaveCameraPng(Camera cam, string outPath)
        {
            const int width = 1920;
            const int height = 1080;
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var prevTarget = cam.targetTexture;
            var prevActive = RenderTexture.active;
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();
            cam.targetTexture = prevTarget;
            RenderTexture.active = prevActive;
            rt.Release();
            Object.Destroy(rt);
            File.WriteAllBytes(outPath, tex.EncodeToPNG());
            Object.Destroy(tex);
            Assert.IsTrue(File.Exists(outPath), $"Preview PNG was not created at {outPath}");
            Assert.Greater(new FileInfo(outPath).Length, 30000, "Preview PNG should not be empty/blank");
        }
    }
}
