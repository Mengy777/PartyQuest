using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace PartyQuest.Editor
{
    public static class CharacterQualityCheck
    {
        private static void SaveView(Camera camera, string filename)
        {
            var target = new RenderTexture(1280, 800, 24);
            var pixels = new Texture2D(1280, 800, TextureFormat.RGB24, false);
            var previous = RenderTexture.active;
            try
            {
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, 1280, 800), 0, 0);
                pixels.Apply();
                string directory = Path.GetFullPath(".cache/character-review");
                Directory.CreateDirectory(directory);
                File.WriteAllBytes(Path.Combine(directory, filename + ".png"), pixels.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = previous;
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(pixels);
            }
        }

        public static void ReviewYardAndAvatar()
        {
            var root = new GameObject("Yard review");
            var cameraObject = new GameObject("Review camera");
            var camera = cameraObject.AddComponent<Camera>();
            var previousSky = RenderSettings.skybox;
            var sky = new Material(Resources.Load<Shader>("PartyQuestNightSky"));
            try
            {
                RenderSettings.skybox = sky;
                if (!ImportedHouse.TryCreate(root.transform, out _, out _, false))
                    throw new InvalidOperationException("Map could not be loaded.");
                Physics.SyncTransforms();
                var library = root.AddComponent<CharacterLibrary>();
                library.Initialize(false);
                var roster = Resources.Load<TextAsset>("PartyQuestCharacters/roster");
                var names = roster.text.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
                int total = 0;
                for (int i = 0; i < names.Length; i++)
                {
                    var rig = library.Create(names[i], root.transform, false);
                    if (rig == null) throw new InvalidOperationException("Missing " + names[i]);
                    rig.transform.position = CharacterLibrary.RosterPoint(i);
                    rig.Freeze();
                    var renderers = rig.GetComponentsInChildren<MeshRenderer>();
                    if (renderers.Length < 3) throw new InvalidOperationException("Invisible " + names[i]);
                    foreach (var renderer in renderers)
                        if (!renderer.enabled || renderer.GetComponent<MeshFilter>().sharedMesh == null)
                            throw new InvalidOperationException("Invalid static mesh " + names[i]);
                    total++;
                }
                Debug.Log("PartyQuest visible frozen roster: " + total);
                camera.clearFlags = CameraClearFlags.Skybox;
                camera.fieldOfView = 80;
                camera.nearClipPlane = 0.09f;
                camera.transform.position = new Vector3(0, 1.8f, -6.0f);
                camera.transform.rotation = Quaternion.LookRotation(new Vector3(0, -0.05f, -1));
                SaveView(camera, "yard-from-deck");
                var avatar = library.Create("playermale", root.transform, true);
                avatar.transform.position = new Vector3(0, 0, -0.14f * (1.65f / 1.685f));
                avatar.transform.localScale = Vector3.one * (1.65f / 1.685f);
                avatar.Stand();
                foreach (var part in avatar.GetComponentsInChildren<Transform>(true))
                    part.gameObject.layer = 30;
                camera.cullingMask = 1 << 30;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(.24f, .27f, .30f);
                camera.transform.position = new Vector3(0, 1.65f, 0);
                camera.transform.rotation = Quaternion.identity;
                SaveView(camera, "avatar-forward");
                camera.transform.rotation = Quaternion.Euler(72, 0, 0);
                SaveView(camera, "avatar-down");
            }
            finally
            {
                RenderSettings.skybox = previousSky;
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(sky);
            }
        }

        public static void ConfigureTextures()
        {
            const string folder = "Assets/LocalGame/Resources/PartyQuestCharacters/Textures";
            foreach (string file in Directory.GetFiles(folder, "*.png"))
                AssetDatabase.ImportAsset(file.Replace('\\', '/'), ImportAssetOptions.ForceUpdate);
            Debug.Log("PartyQuest character textures configured.");
        }

        public static void ConfigureAndReview()
        {
            ConfigureTextures();
            Run();
            Capture();
            CaptureDetails();
        }

        public static void CaptureDetails()
        {
            var root = new GameObject("Character detail review");
            var cameraObject = new GameObject("Detail camera");
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.24f, .27f, .30f);
            camera.nearClipPlane = 0.04f;
            camera.fieldOfView = 38;
            var library = root.AddComponent<CharacterLibrary>();
            library.Initialize(false);
            try
            {
                foreach (string name in new[] { "playermale", "frank", "amy", "katherine" })
                {
                    var rig = library.Create(name, root.transform, false);
                    if (rig == null) throw new InvalidOperationException(name);
                    rig.Stand();
                    camera.transform.position = new Vector3(0, 1.56f, 0.85f);
                    camera.transform.rotation = Quaternion.LookRotation(new Vector3(0, 1.56f, 0) - camera.transform.position);
                    SaveView(camera, "detail-" + name);
                    UnityEngine.Object.DestroyImmediate(rig.gameObject);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(cameraObject);
            }
        }

        public static void Review()
        {
            Run();
            InteractionChecks.Run();
            Capture();
        }

        public static void Run()
        {
            var root = new GameObject("Character review");
            var library = root.AddComponent<CharacterLibrary>();
            library.Initialize(false);
            try
            {
                var roster = Resources.Load<TextAsset>("PartyQuestCharacters/roster");
                if (roster == null) throw new InvalidOperationException("Character roster missing.");
                var names = roster.text.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
                if (names.Length < 17) throw new InvalidOperationException("Incomplete character roster.");
                foreach (string name in names)
                {
                    var rig = library.Create(name, root.transform, false);
                    if (rig == null) throw new InvalidOperationException("Missing character " + name);
                    rig.Stand();
                    var skins = rig.GetComponentsInChildren<SkinnedMeshRenderer>();
                    if (skins.Length < 3) throw new InvalidOperationException("Incomplete outfit: " + name);
                    var bounds = new Bounds();
                    bool initialized = false;
                    foreach (var skin in skins)
                    {
                        var mesh = new Mesh();
                        skin.BakeMesh(mesh);
                        var b = mesh.bounds;
                        if (!initialized) { bounds = b; initialized = true; }
                        else bounds.Encapsulate(b);
                        UnityEngine.Object.DestroyImmediate(mesh);
                    }
                    if (bounds.size.y < 1.35f || bounds.size.y > 2.3f)
                        throw new InvalidOperationException(name + " has invalid standing height " + bounds.size.y);
                    UnityEngine.Object.DestroyImmediate(rig.gameObject);
                }
                Debug.Log("PartyQuest character rigs passed: " + names.Length);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        public static void Capture()
        {
            var root = new GameObject("Character preview");
            var cameraObject = new GameObject("Preview camera");
            var lightObject = new GameObject("Preview light");
            var target = new RenderTexture(1440, 800, 24);
            var pixels = new Texture2D(1440, 800, TextureFormat.RGB24, false);
            var library = root.AddComponent<CharacterLibrary>();
            library.Initialize(false);
            try
            {
                string[] names = { "playermale", "frank", "lizkatz", "dojacat" };
                for (int i = 0; i < names.Length; i++)
                {
                    var rig = library.Create(names[i], root.transform, false);
                    if (rig == null) throw new InvalidOperationException(names[i]);
                    rig.transform.localPosition = new Vector3((i - 1.5f) * 1.45f, 0, 0);
                    rig.Stand();
                }
                var light = lightObject.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1.2f;
                lightObject.transform.rotation = Quaternion.Euler(35, -25, 0);
                var camera = cameraObject.AddComponent<Camera>();
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(.24f, .27f, .30f);
                camera.transform.position = new Vector3(0, 1.05f, 8.2f);
                camera.transform.rotation = Quaternion.LookRotation(Vector3.back);
                camera.fieldOfView = 25;
                camera.targetTexture = target;
                camera.Render();
                var old = RenderTexture.active;
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                pixels.Apply();
                RenderTexture.active = old;
                string dir = Path.GetFullPath(".cache/character-review");
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, "roster.png"), pixels.EncodeToPNG());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(lightObject);
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(pixels);
            }
        }
    }
}
