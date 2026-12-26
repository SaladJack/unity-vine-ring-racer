using System.Collections;
using System.IO;
using AeroplaneChess.Unity;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace AeroplaneChess.Tests.PlayMode
{
    public sealed class VisualPreviewPlayModeTest
    {
        [UnityTest]
        public IEnumerator CaptureRenderedPreviewScreenshot()
        {
            var controllerObj = new GameObject("AeroplaneChessController", typeof(AeroplaneChessController));
            var controller = controllerObj.GetComponent<AeroplaneChessController>();
            yield return null;
            yield return null;

            controller.FastForwardDemoTurns(55, 777);
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return null;

            // Render live GameCanvas through Main Camera into an exact 1920x1080 RenderTexture
            var cam = Camera.main;
            Assert.IsNotNull(cam, "Main Camera should exist");

            var canvas = Object.FindAnyObjectByType<Canvas>();
            Assert.IsNotNull(canvas, "GameCanvas should exist");

            var prevMode = canvas.renderMode;
            var prevCam = canvas.worldCamera;
            var prevPlaneDist = canvas.planeDistance;

            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = 5f;
            Canvas.ForceUpdateCanvases();
            yield return null;

            int width = 1920;
            int height = 1080;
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

            // Restore canvas mode
            canvas.renderMode = prevMode;
            canvas.worldCamera = prevCam;
            canvas.planeDistance = prevPlaneDist;

            string outPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "preview.png"));
            File.WriteAllBytes(outPath, tex.EncodeToPNG());
            Object.Destroy(tex);

            Assert.IsTrue(File.Exists(outPath), $"Preview PNG was not created at {outPath}");
            Assert.Greater(new FileInfo(outPath).Length, 20000, "Preview PNG should not be empty/blank");
            Debug.Log($"[VisualPreviewPlayModeTest] Saved rendered preview to {outPath}");

            Object.Destroy(controllerObj);
        }
    }
}
