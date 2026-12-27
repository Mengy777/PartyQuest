using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace PartyQuest.Editor
{
    public static class SceneQualityCheck
    {
        public static void Run()
        {
            int previousMipmapLimit = QualitySettings.globalTextureMipmapLimit;
            try
            {
                if (Application.isBatchMode) QualitySettings.globalTextureMipmapLimit = 2;
                RunPreview();
            }
            finally
            {
                QualitySettings.globalTextureMipmapLimit = previousMipmapLimit;
            }
        }

        private static void RunPreview()
        {
            string directory = Path.GetFullPath(".cache/previews/current");
            Directory.CreateDirectory(directory);
            var sky = Resources.Load<Shader>("PartyQuestNightSky");
            if (sky == null || !sky.isSupported) throw new InvalidOperationException("Night sky shader is unavailable.");
            RenderSettings.skybox = new Material(sky);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.58f, 0.64f, 0.72f);
            RenderSettings.fog = false;
            var root = new GameObject("Scene quality check");
            if (!ImportedHouse.TryCreate(root.transform, out _, out _, false))
                throw new InvalidOperationException("Could not load the exported map.");
            int doors = root.GetComponentsInChildren<DoorHinge>().Length;
            int pickups = root.GetComponentsInChildren<Grabbable>().Length;
            if (doors != 3 || pickups < 1) throw new InvalidOperationException("Scene interactions are missing.");
            var gazebo = root.transform.Find("House Party environment/Static environment/LP_Gazebo");
            var rug = root.transform.Find("House Party environment/Static environment/Gazebo Rug");
            if (gazebo == null || gazebo.GetComponent<MeshCollider>() == null || rug == null)
                throw new InvalidOperationException("Garden gazebo or its collision is missing.");

            Debug.Log($"PartyQuest preview environment loaded. Doors: {doors}, pickups: {pickups}.");
            var cameraObject = new GameObject("Preview camera");
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.nearClipPlane = 0.06f;
            camera.farClipPlane = 70f;
            camera.fieldOfView = 70f;
            var target = new RenderTexture(1280, 800, 24);
            var pixels = new Texture2D(1280, 800, TextureFormat.RGB24, false);
            camera.targetTexture = target;
            try
            {
                Capture(camera, target, pixels, directory, "living", new Vector3(6.8f, 1.7f, 2.3f), new Vector3(5.4f, 1.6f, -0.7f));
                Capture(camera, target, pixels, directory, "hall", new Vector3(1.7f, 1.7f, 4.5f), new Vector3(1.7f, 1.6f, -2f));
                Capture(camera, target, pixels, directory, "kitchen", new Vector3(3.7f, 1.7f, 0.9f), new Vector3(0.1f, 1.6f, -5f));
                Capture(camera, target, pixels, directory, "backyard", new Vector3(1.5f, 1.7f, -5.8f), new Vector3(3, 1.4f, -12));
                Capture(camera, target, pixels, directory, "garden", new Vector3(7, 1.7f, -7.5f), new Vector3(6, 1, -13));
                Capture(camera, target, pixels, directory, "gazebo", new Vector3(9.5f, 1.8f, -12f), new Vector3(12.5f, 1.5f, -15.3f));
                Capture(camera, target, pixels, directory, "front", new Vector3(0.8f, 1.7f, 7.3f), new Vector3(1, 1.5f, 4.7f));
                Capture(camera, target, pixels, directory, "door", new Vector3(3.9f, 1.7f, -1.4f), new Vector3(5.3f, 1.5f, -1.4f));
                Debug.Log("PartyQuest scene previews written to " + directory);
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = null;
                UnityEngine.Object.DestroyImmediate(pixels);
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static void Capture(Camera camera, RenderTexture target, Texture2D pixels, string directory,
            string name, Vector3 position, Vector3 lookAt)
        {
            camera.transform.SetPositionAndRotation(position, Quaternion.LookRotation(lookAt - position));
            camera.Render();
            var previous = RenderTexture.active;
            RenderTexture.active = target;
            pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
            pixels.Apply();
            File.WriteAllBytes(Path.Combine(directory, name + ".jpg"), pixels.EncodeToJPG(90));
            Debug.Log("PartyQuest preview captured " + name);
            RenderTexture.active = previous;
        }
    }
}
