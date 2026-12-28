using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace PartyQuest.Editor
{
    public static class DiningRoomReview
    {
        public static void RunNightAndKitchen()
        {
            string directory = Path.GetFullPath("References/Map/2026-12-28/NightAndKitchen");
            Directory.CreateDirectory(directory);
            var sky = Resources.Load<Shader>("PartyQuestNightSky");
            if (sky == null) throw new InvalidOperationException("Missing sky.");
            RenderSettings.skybox = new Material(sky);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.58f, 0.64f, 0.72f);
            RenderSettings.fog = false;
            var root = new GameObject("Night and kitchen review");
            var cameraObject = new GameObject("Review camera");
            var camera = cameraObject.AddComponent<Camera>();
            var target = new RenderTexture(1600, 900, 24);
            var pixels = new Texture2D(1600, 900, TextureFormat.RGB24, false);
            try
            {
                if (!ImportedHouse.TryCreate(root.transform, out _, out _, false))
                    throw new InvalidOperationException("Map could not be loaded.");
                camera.nearClipPlane = 0.06f;
                camera.farClipPlane = 70f;
                camera.clearFlags = CameraClearFlags.Skybox;
                camera.targetTexture = target;
                camera.aspect = 16f / 9f;
                camera.fieldOfView = 75f;
                var eyes = new[] { new Vector3(1.2f, 1.65f, -2.6f), new Vector3(0, 1.7f, -10f),
                    new Vector3(0, 1.7f, -10f) };
                var aims = new[] { new Vector3(2.6f, 1.35f, -0.6f), new Vector3(0, 1.5f, -16f),
                    new Vector3(0, 1.5f, -4f) };
                for (int i = 0; i < eyes.Length; i++)
                {
                    camera.transform.SetPositionAndRotation(eyes[i], Quaternion.LookRotation(aims[i] - eyes[i]));
                    camera.Render();
                    RenderTexture.active = target;
                    pixels.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0);
                    pixels.Apply();
                    File.WriteAllBytes(Path.Combine(directory, (i + 1).ToString("D2") + ".png"), pixels.EncodeToPNG());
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

        public static void RunFinal()
        {
            SceneReflectionBaker.Bake();
            Run();
            SceneQualityCheck.RunRuntimeChecks();
        }

        public static void Run()
        {
            string directory = Path.GetFullPath(Environment.GetEnvironmentVariable("PARTYQUEST_DINING_OUTPUT")
                ?? ".cache/dining-review");
            Directory.CreateDirectory(directory);
            var sky = Resources.Load<Shader>("PartyQuestNightSky");
            if (sky == null) throw new InvalidOperationException("Missing sky.");
            RenderSettings.skybox = new Material(sky);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.58f, 0.64f, 0.72f);
            RenderSettings.fog = false;
            var root = new GameObject("Dining review");
            var cameraObject = new GameObject("Dining review camera");
            var camera = cameraObject.AddComponent<Camera>();
            var target = new RenderTexture(1920, 1080, 24);
            var pixels = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
            Vector3[] eyes = {
                new Vector3(5.54f, 1.70f, -1.486f), new Vector3(5.52f, 1.65f, -2.55f),
                new Vector3(7.65f, 1.70f, -1.35f), new Vector3(5.60f, 1.65f, -3.30f),
                new Vector3(7.55f, 1.70f, -3.65f), new Vector3(6.85f, 1.75f, -1.12f)
            };
            Vector3[] aims = {
                new Vector3(7.42f, 1.50f, -2.29f), new Vector3(8.10f, 1.35f, -1.95f),
                new Vector3(6.35f, 1.40f, -3.05f), new Vector3(7.45f, 1.40f, -2.15f),
                new Vector3(5.65f, 1.45f, -1.70f), new Vector3(7.10f, 1.40f, -2.70f)
            };
            bool wholeMap = Environment.GetEnvironmentVariable("PARTYQUEST_WHOLE_MAP") == "1";
            if (wholeMap)
            {
                eyes = new[] {
                    new Vector3(0.3f, 1.7f, -1.5f), new Vector3(5.4f, 1.7f, 0.3f),
                    new Vector3(-4.8f, 1.7f, 0.5f), new Vector3(0.7f, 4.7f, -1.8f),
                    new Vector3(3.7f, 4.7f, 1.3f), new Vector3(-4.2f, 4.7f, 0.1f),
                    new Vector3(0.0f, 4.7f, -2.1f), new Vector3(-5.5f, 1.7f, 1.0f)
                };
                aims = new[] {
                    new Vector3(3.4f, 1.4f, -3.0f), new Vector3(7.5f, 1.4f, 2.7f),
                    new Vector3(-3.2f, 1.4f, -3.4f), new Vector3(2.5f, 4.0f, -3.5f),
                    new Vector3(5.1f, 4.2f, 3.0f), new Vector3(-7.0f, 4.1f, 2.0f),
                    new Vector3(0.9f, 4.1f, -3.3f), new Vector3(-7.5f, 1.4f, 4.0f)
                };
            }
            try
            {
                if (!ImportedHouse.TryCreate(root.transform, out _, out _, false))
                    throw new InvalidOperationException("Map could not be loaded.");
                camera.nearClipPlane = 0.06f;
                camera.farClipPlane = 70f;
                camera.clearFlags = CameraClearFlags.Skybox;
                camera.targetTexture = target;
                camera.aspect = 16f / 9f;
                if (!wholeMap)
                for (int i = 0; i < eyes.Length; i++)
                {
                    eyes[i].x /= 1.1f;
                    eyes[i].z /= 1.1f;
                    aims[i].x /= 1.1f;
                    aims[i].z /= 1.1f;
                }
                camera.fieldOfView = 80f;
                for (int i = 0; i < eyes.Length; i++)
                {
                    camera.fieldOfView = i == 0 ? 90f : 80f;
                    camera.transform.SetPositionAndRotation(eyes[i], Quaternion.LookRotation(aims[i] - eyes[i], Vector3.up));
                    camera.Render();
                    RenderTexture.active = target;
                    pixels.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0);
                    pixels.Apply();
                    File.WriteAllBytes(Path.Combine(directory, (i + 1).ToString("D2") + ".png"), pixels.EncodeToPNG());
                }
                Debug.Log("Dining-room review saved to " + directory);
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
    }
}
