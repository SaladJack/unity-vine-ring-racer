using System.IO;
using AeroplaneChess.Unity;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AeroplaneChess.Editor
{
    public static class MainSceneBuilder
    {
        private const string ScenePath = "Assets/Scenes/MainGame.unity";

        [MenuItem("AeroplaneChess/Build MainGame Scene")]
        public static void BuildMainScene()
        {
            Directory.CreateDirectory("Assets/Scenes");

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var camObj = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
            camObj.tag = "MainCamera";
            var cam = camObj.GetComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.086f, 0.106f, 0.149f, 1f);
            cam.orthographic = true;
            cam.orthographicSize = 5f;
            camObj.transform.position = new Vector3(0f, 0f, -10f);

            var controllerObj = new GameObject("AeroplaneChessController", typeof(AeroplaneChessController));
            controllerObj.transform.position = Vector3.zero;

            EditorSceneManager.SaveScene(scene, ScenePath);

            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(ScenePath, true)
            };

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[MainSceneBuilder] Built and registered {ScenePath}");
        }
    }
}
