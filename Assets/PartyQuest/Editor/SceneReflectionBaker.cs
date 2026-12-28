using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace PartyQuest.Editor
{
    public static class SceneReflectionBaker
    {
        private const string Folder = "Assets/LocalGame/Resources/PartyQuestMap/Reflections";
        private const int Size = 128;

        [MenuItem("PartyQuest/Bake scene reflections")]
        public static void Bake()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                throw new InvalidOperationException("Reflection baking requires a graphics device.");
            Directory.CreateDirectory(Folder);
            AssetDatabase.Refresh();
            var root = new GameObject("Reflection baking");
            var cameraObject = new GameObject("Reflection camera");
            var camera = cameraObject.AddComponent<Camera>();
            var target = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                dimension = TextureDimension.Cube, useMipMap = false, autoGenerateMips = false
            };
            var readback = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
            var previousTarget = RenderTexture.active;
            var previousSky = RenderSettings.skybox;
            var previousCapture = SceneReflections.CaptureMode;
            int previousMipmapLimit = QualitySettings.globalTextureMipmapLimit;
            Material sky = null;
            try
            {
                SceneReflections.CaptureMode = true;
                QualitySettings.globalTextureMipmapLimit = 2;
                var shader = Resources.Load<Shader>("PartyQuestNightSky");
                if (shader == null) throw new InvalidOperationException("Night sky shader is missing.");
                sky = new Material(shader);
                RenderSettings.skybox = sky;
                if (!ImportedHouse.TryCreate(root.transform, out _, out _, false))
                    throw new InvalidOperationException("Could not load the map.");
                camera.enabled = false;
                camera.clearFlags = CameraClearFlags.Skybox;
                camera.nearClipPlane = 0.06f;
                camera.farClipPlane = 70f;
                target.Create();
                for (int i = 0; i < SceneReflections.Names.Length; i++)
                {
                    camera.transform.position = SceneReflections.Positions[i];
                    if (!camera.RenderToCubemap(target))
                        throw new InvalidOperationException("Cubemap rendering failed: " + SceneReflections.Names[i]);
                    var cube = new Cubemap(Size, TextureFormat.RGBA32, true) { name = SceneReflections.Names[i] };
                    for (int face = 0; face < 6; face++)
                    {
                        Graphics.SetRenderTarget(target, 0, (CubemapFace)face);
                        readback.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
                        readback.Apply();
                        cube.SetPixels(readback.GetPixels(), (CubemapFace)face);
                    }
                    cube.Apply(true);
                    string path = Folder + "/" + SceneReflections.Names[i] + ".asset";
                    var existing = AssetDatabase.LoadAssetAtPath<Cubemap>(path);
                    if (existing == null) AssetDatabase.CreateAsset(cube, path);
                    else
                    {
                        EditorUtility.CopySerialized(cube, existing);
                        EditorUtility.SetDirty(existing);
                        UnityEngine.Object.DestroyImmediate(cube);
                    }
                    Debug.Log("PartyQuest reflection baked: " + SceneReflections.Names[i]);
                }
                AssetDatabase.SaveAssets();
            }
            finally
            {
                RenderTexture.active = previousTarget;
                RenderSettings.skybox = previousSky;
                SceneReflections.CaptureMode = previousCapture;
                QualitySettings.globalTextureMipmapLimit = previousMipmapLimit;
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(readback);
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(root);
                if (sky != null) UnityEngine.Object.DestroyImmediate(sky);
            }
        }
    }
}
