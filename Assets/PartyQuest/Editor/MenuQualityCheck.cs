using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace PartyQuest.Editor
{
    public static class MenuQualityCheck
    {
        public static void RunAll()
        {
            Run();
            SceneQualityCheck.Run();
        }

        [MenuItem("PartyQuest/Check menu and hand previews")]
        public static void Run()
        {
            string directory = Path.GetFullPath(".cache/previews/current");
            Directory.CreateDirectory(directory);
            var cameraObject = new GameObject("Quality camera");
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.025f, 0.035f, 0.055f);
            camera.fieldOfView = 42;
            camera.nearClipPlane = 0.03f;
            Vector2[] spokes = { Vector2.up, Vector2.right, Vector2.down, Vector2.left };
            for (int i = 0; i < spokes.Length; i++)
                if (MapSelectionMenu.SectorAt(spokes[i] * 0.22f) != i)
                    throw new Exception("Interaction direction " + i);
            if (MapSelectionMenu.SectorAt(Vector2.zero) != -1 ||
                MapSelectionMenu.SectorAt(Vector2.one * 0.14f) != -1 ||
                MapSelectionMenu.SectorAt(Vector2.right * 0.4f) != -1)
                throw new Exception("Wheel dead zones");
            var menu = new MapSelectionMenu();
            GameObject handsRoot = null;
            ProceduralHand left = null, right = null;
            try
            {
                cameraObject.transform.position = new Vector3(0, 0, -1.6f);
                menu.ShowPreview(cameraObject.transform, MapVariant.Base, false);
                if (!menu.IsOpen) throw new Exception("Map menu could not be created.");
                Physics.SyncTransforms();
                menu.SelectAt(camera.transform.position + Vector3.up * 0.015f, Vector3.forward);
                if (GameObject.Find("Normal") == null && GameObject.Find("Обычный") == null) throw new Exception("Normal mode missing");
                Capture(camera, Path.Combine(directory, "menu.jpg"));
                menu.Close();

                handsRoot = new GameObject("Hand preview");
                left = new ProceduralHand(handsRoot.transform, false);
                right = new ProceduralHand(handsRoot.transform, true);
                left.Root.transform.localPosition = new Vector3(-0.22f, 0, 0);
                right.Root.transform.localPosition = new Vector3(0.22f, 0, 0);
                left.Root.transform.localRotation = PreviewRotation(new Vector3(-0.28f, 0.94f, 0.15f), -1);
                right.Root.transform.localRotation = PreviewRotation(new Vector3(0.28f, 0.94f, 0.15f), 1);
                cameraObject.transform.position = new Vector3(0, 0, -0.9f);
                left.SetPose(0, 0, 0, 1);
                right.SetPose(0, 0, 0, 1);
                Capture(camera, Path.Combine(directory, "hands-open.jpg"));
                left.SetPose(1, 1, 1, 1);
                right.SetPose(1, 1, 1, 1);
                Capture(camera, Path.Combine(directory, "hands-grip.jpg"));
                Debug.Log("PartyQuest menu and hand previews written to " + directory);
            }
            finally
            {
                menu.Close();
                left?.Dispose();
                right?.Dispose();
                if (handsRoot != null) UnityEngine.Object.DestroyImmediate(handsRoot);
                UnityEngine.Object.DestroyImmediate(cameraObject);
            }
        }

        private static Quaternion PreviewRotation(Vector3 direction, float side)
        {
            direction.Normalize();
            var dorsal = Vector3.ProjectOnPlane(Vector3.back * side, direction).normalized;
            return Quaternion.LookRotation(direction, Vector3.Cross(direction, dorsal));
        }

        private static void CheckHit(Camera camera, Vector3 target, string expected)
        {
            var ray = new Ray(camera.transform.position, target - camera.transform.position);
            if (!Physics.Raycast(ray, out var hit, 5f) || hit.collider.name != expected)
                throw new Exception("Menu button ray missed " + expected);
        }

        private static void Capture(Camera camera, string path)
        {
            var target = new RenderTexture(1200, 800, 24);
            var pixels = new Texture2D(1200, 800, TextureFormat.RGB24, false);
            var previous = RenderTexture.active;
            try
            {
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, 1200, 800), 0, 0);
                pixels.Apply();
                File.WriteAllBytes(path, pixels.EncodeToJPG(95));
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = previous;
                UnityEngine.Object.DestroyImmediate(pixels);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }
    }
}
