using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace PartyQuest.Editor
{
    public static class ReferenceViewCapture
    {
        [Serializable] private class View
        {
            public int id;
            public int candidate;
            public Vector3 eye;
            public Vector3 target;
            public float fov;
            public float roll;
            public bool winter;
        }
        [Serializable] private class ViewList { public View[] views; }

        public static void Search()
        {
            string directory = Path.GetFullPath(".cache/reference-review/search");
            Directory.CreateDirectory(directory);
            var views = JsonUtility.FromJson<ViewList>(
                File.ReadAllText(".cache/reference-review/search-poses.json")).views;
            if (views == null || views.Length < 39) throw new InvalidDataException("Missing search poses.");
            var sky = Resources.Load<Shader>("PartyQuestNightSky");
            if (sky == null) throw new InvalidOperationException("Missing sky.");
            RenderSettings.skybox = new Material(sky);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.58f, 0.64f, 0.72f);
            RenderSettings.fog = false;
            var root = new GameObject("Reference search");
            var cameraObject = new GameObject("Search camera");
            var camera = cameraObject.AddComponent<Camera>();
            var target = new RenderTexture(512, 288, 24);
            var pixels = new Texture2D(512, 288, TextureFormat.RGB24, false);
            try
            {
                if (!ImportedHouse.TryCreate(root.transform, out _, out _, false))
                    throw new InvalidOperationException("Map could not be loaded.");
                var environment = root.transform.Find("House Party environment");
                if (environment == null || !WinterContent.Apply(environment))
                    throw new InvalidOperationException("Winter map unavailable.");
                var winter = environment.Find("Winter environment").gameObject;
                camera.nearClipPlane = 0.06f;
                camera.farClipPlane = 70f;
                camera.clearFlags = CameraClearFlags.Skybox;
                camera.targetTexture = target;
                camera.aspect = 16f / 9f;
                foreach (var view in views)
                {
                    string folder = Path.Combine(directory, view.id.ToString("D2"));
                    Directory.CreateDirectory(folder);
                    string file = Path.Combine(folder, view.candidate.ToString("D2") + ".jpg");
                    if (File.Exists(file)) continue;
                    winter.SetActive(view.winter);
                    camera.transform.SetPositionAndRotation(view.eye,
                        Quaternion.LookRotation(view.target - view.eye, Vector3.up));
                    camera.fieldOfView = view.fov;
                    camera.Render();
                    RenderTexture.active = target;
                    pixels.ReadPixels(new Rect(0, 0, 512, 288), 0, 0);
                    pixels.Apply();
                    File.WriteAllBytes(file, pixels.EncodeToJPG(75));
                    if (view.candidate == 24) Debug.Log("Search completed " + view.id);
                }
            }
            finally
            {
                RenderTexture.active = null;
                camera.targetTexture = null;
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(pixels);
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        public static void Run()
        {
            string directory = Path.GetFullPath(Environment.GetEnvironmentVariable("PARTYQUEST_REFERENCE_OUTPUT") ?? ".cache/reference-review/unity");
            Directory.CreateDirectory(directory);
            string poses = Environment.GetEnvironmentVariable("PARTYQUEST_REFERENCE_POSES") ?? "tools/reference-views.json";
            var views = JsonUtility.FromJson<ViewList>(File.ReadAllText(poses)).views;
            if (views == null || views.Length != 39) throw new InvalidDataException("Expected 39 views.");
            var sky = Resources.Load<Shader>("PartyQuestNightSky");
            var depthShader = Shader.Find("Hidden/PartyQuest/ReferenceDepth");
            if (sky == null || depthShader == null || !depthShader.isSupported)
                throw new InvalidOperationException("Reference shaders unavailable.");
            RenderSettings.skybox = new Material(sky);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.58f, 0.64f, 0.72f);
            RenderSettings.fog = false;
            var root = new GameObject("Reference capture");
            var cameraObject = new GameObject("Reference camera");
            var camera = cameraObject.AddComponent<Camera>();
            var color = new RenderTexture(1280, 720, 24);
            var depth = new RenderTexture(640, 360, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var pixels = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            var depths = new Texture2D(640, 360, TextureFormat.RGBAFloat, false, true);
            try
            {
                if (!ImportedHouse.TryCreate(root.transform, out _, out _, false))
                    throw new InvalidOperationException("Map could not be loaded.");
                var environment = root.transform.Find("House Party environment");
                if (environment == null || !WinterContent.Apply(environment))
                    throw new InvalidOperationException("Winter map could not be loaded.");
                var winter = environment.Find("Winter environment").gameObject;
                camera.nearClipPlane = 0.06f;
                camera.farClipPlane = 70f;
                camera.aspect = 16f / 9f;
                foreach (var view in views)
                {
                    winter.SetActive(view.winter);
                    camera.transform.SetPositionAndRotation(view.eye,
                        Quaternion.LookRotation(view.target - view.eye, Vector3.up) * Quaternion.Euler(0, 0, view.roll));
                    camera.fieldOfView = view.fov;
                    camera.clearFlags = CameraClearFlags.Skybox;
                    camera.targetTexture = color;
                    camera.Render();
                    RenderTexture.active = color;
                    pixels.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
                    pixels.Apply();
                    string stem = Path.Combine(directory, view.id.ToString("D2"));
                    File.WriteAllBytes(stem + ".png", pixels.EncodeToPNG());
                    camera.clearFlags = CameraClearFlags.SolidColor;
                    camera.backgroundColor = Color.black;
                    camera.targetTexture = depth;
                    camera.RenderWithShader(depthShader, "");
                    RenderTexture.active = depth;
                    depths.ReadPixels(new Rect(0, 0, 640, 360), 0, 0);
                    depths.Apply();
                    var colors = depths.GetPixels();
                    var values = new float[640 * 360];
                    for (int y = 0; y < 360; y++)
                        for (int x = 0; x < 640; x++)
                            values[y * 640 + x] = colors[(359 - y) * 640 + x].r;
                    var bytes = new byte[values.Length * sizeof(float)];
                    Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
                    File.WriteAllBytes(stem + ".depth", bytes);
                    Debug.Log("Captured reference view " + view.id);
                }
            }
            finally
            {
                RenderTexture.active = null;
                camera.targetTexture = null;
                color.Release();
                depth.Release();
                UnityEngine.Object.DestroyImmediate(color);
                UnityEngine.Object.DestroyImmediate(depth);
                UnityEngine.Object.DestroyImmediate(pixels);
                UnityEngine.Object.DestroyImmediate(depths);
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
    }
}
