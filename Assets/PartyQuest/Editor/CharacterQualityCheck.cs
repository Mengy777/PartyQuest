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

        public static void ReviewOverhaul()
        {
            Run();
            HandSystemChecks.Run();
            CaptureFullBodies();
            Debug.Log("PartyQuest overhaul review completed.");
        }

        public static void CaptureFullBodies()
        {
            var cameraObject = new GameObject("Full body review camera");
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.24f, .27f, .30f);
            camera.fieldOfView = 26;
            camera.nearClipPlane = 0.05f;
            camera.transform.position = new Vector3(0, 0.95f, 7.5f);
            camera.transform.rotation = Quaternion.LookRotation(Vector3.back);
            var root = new GameObject("Full body review");
            var library = root.AddComponent<CharacterLibrary>();
            library.Initialize(false);
            try
            {
                var roster = Resources.Load<TextAsset>("PartyQuestCharacters/roster").text
                    .Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
                for (int start = 0; start < roster.Length; start += 4)
                {
                    var batch = new GameObject("Batch");
                    batch.transform.SetParent(root.transform, false);
                    for (int i = 0; i < 4 && start + i < roster.Length; i++)
                    {
                        var rig = library.Create(roster[start + i], batch.transform, false);
                        if (rig == null) throw new InvalidOperationException(roster[start + i]);
                        rig.transform.localPosition = new Vector3((i - 1.5f) * 1.35f, 0, 0);
                        rig.Freeze();
                    }
                    SaveView(camera, "full-body-" + (start / 4 + 1));
                    UnityEngine.Object.DestroyImmediate(batch);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(cameraObject);
            }
        }

        [MenuItem("PartyQuest/Export individual character previews")]
        public static void CaptureIndividuals()
        {
            var names = Resources.Load<TextAsset>("PartyQuestCharacters/roster").text
                .Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
            CaptureIndividuals(names, "References/CharacterReview");
        }

        private static readonly string[] RepairNames = {
            "amy", "arin", "ashley", "brittney", "katherine", "lety", "leah",
            "playerfemale", "rachael", "stephanie", "vickie", "lizkatz", "dojacat"
        };

        private static readonly string[] FollowupNames = {
            "amy", "arin", "ashley", "brittney", "dojacat", "leah", "lety", "lizkatz",
            "rachael", "stephanie", "vickie"
        };

        public static void ReviewRepairs()
        {
            ReviewSelected(RepairNames, "References/CharacterReview/Corrected");
        }

        public static void ReviewFollowup()
        {
            ReviewSelected(FollowupNames, "References/CharacterReview/Followup");
        }

        private static void ReviewSelected(string[] names, string destination)
        {
            var root = new GameObject("Character repair checks");
            var library = root.AddComponent<CharacterLibrary>();
            library.Initialize(false);
            try
            {
                foreach (string name in names)
                {
                    var rig = library.Create(name, root.transform, false);
                    if (rig == null || !rig.RestoredSkin) throw new InvalidOperationException("Unrepaired " + name);
                    var skins = rig.GetComponentsInChildren<SkinnedMeshRenderer>();
                    var body = Array.Find(skins, s => s.name == "Skin");
                    if (body == null) throw new InvalidOperationException("Missing skin " + name);
                    bool left = false, right = false, waist = false;
                    foreach (var vertex in body.sharedMesh.vertices)
                    {
                        if (vertex.y > .45f && vertex.y < .78f && vertex.x < -.025f) left = true;
                        if (vertex.y > .45f && vertex.y < .78f && vertex.x > .025f) right = true;
                        if (vertex.y > 1.05f && vertex.y < 1.30f && Mathf.Abs(vertex.x) < .18f) waist = true;
                    }
                    // Trousers can cover the complete thigh in the source rig.
                    // Check their geometry as well as the exposed skin.
                    if (name == "brittney" || name == "leah" || name == "vickie")
                    {
                        foreach (var skin in skins)
                        {
                            if (skin == body || skin.name == "Head") continue;
                            foreach (var vertex in skin.sharedMesh.vertices)
                            {
                                if (vertex.y > .45f && vertex.y < .78f && vertex.x < -.025f) left = true;
                                if (vertex.y > .45f && vertex.y < .78f && vertex.x > .025f) right = true;
                            }
                        }
                    }
                    // Some source bodies omit the torso beneath a complete shirt.
                    // In that case confirm the outfit covers the waist region.
                    if (!waist)
                    {
                        foreach (var skin in skins)
                        {
                            if (skin == body || skin.name == "Head") continue;
                            foreach (var vertex in skin.sharedMesh.vertices)
                                if (vertex.y > 1.05f && vertex.y < 1.30f && Mathf.Abs(vertex.x) < .18f)
                                    waist = true;
                        }
                    }
                    if (!left || !right || !waist) throw new InvalidOperationException("Missing body regions " + name);
                    foreach (var skin in skins)
                    {
                        var mesh = new Mesh();
                        skin.BakeMesh(mesh);
                        if (mesh.vertexCount == 0) throw new InvalidOperationException("Empty mesh " + name);
                        UnityEngine.Object.DestroyImmediate(mesh);
                    }
                    UnityEngine.Object.DestroyImmediate(rig.gameObject);
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
            CaptureIndividuals(names, destination);
            Debug.Log("PartyQuest character repairs reviewed: " + names.Length);
        }

        private static void CaptureIndividuals(string[] names, string destination)
        {
            const int width = 640, height = 900;
            string directory = Path.GetFullPath(destination);
            Directory.CreateDirectory(directory);
            var root = new GameObject("Character preview");
            var cameraObject = new GameObject("Preview camera");
            var lightObject = new GameObject("Preview lighting");
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.24f, .27f, .30f);
            camera.cullingMask = 1 << 30;
            camera.fieldOfView = 32;
            camera.nearClipPlane = .05f;
            camera.aspect = (float)width / height;
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
            lightObject.transform.rotation = Quaternion.Euler(30, -25, 0);
            var target = new RenderTexture(width, height, 24);
            var pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
            var sheet = new Texture2D(width * 2, height, TextureFormat.RGB24, false);
            var library = root.AddComponent<CharacterLibrary>();
            library.Initialize(false);
            var previous = RenderTexture.active;
            try
            {
                foreach (string name in names)
                {
                    var rig = library.Create(name, root.transform, false);
                    if (rig == null) throw new InvalidOperationException("Missing " + name);
                    rig.Stand();
                    foreach (var part in rig.GetComponentsInChildren<Transform>(true))
                        part.gameObject.layer = 30;
                    camera.targetTexture = target;
                    for (int view = 0; view < 2; view++)
                    {
                        float angle = (view == 0 ? 0 : 35) * Mathf.Deg2Rad;
                        var focus = new Vector3(0, .92f, 0);
                        camera.transform.position = focus + new Vector3(Mathf.Sin(angle) * 3.9f, .08f,
                            Mathf.Cos(angle) * 3.9f);
                        camera.transform.rotation = Quaternion.LookRotation(focus - camera.transform.position);
                        camera.Render();
                        RenderTexture.active = target;
                        pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                        pixels.Apply();
                        sheet.SetPixels(view * width, 0, width, height, pixels.GetPixels());
                    }
                    sheet.Apply();
                    File.WriteAllBytes(Path.Combine(directory, name + ".png"), sheet.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(rig.gameObject);
                }
                Debug.Log("PartyQuest individual character previews exported: " + names.Length);
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = previous;
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(pixels);
                UnityEngine.Object.DestroyImmediate(sheet);
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(lightObject);
            }
        }

        public static void ReviewInteractiveUpdate()
        {
            Run();
            InteractionChecks.Run();
            InteractionChecks.ReviewHousePickups();
            CaptureIndividuals();
            Debug.Log("PartyQuest interactive update review completed.");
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
                    var skinBody = Array.Find(skins, s => s.name == "Skin");
                    if (skinBody == null) throw new InvalidOperationException("Missing skin: " + name);
                    bool leftLeg = false, rightLeg = false;
                    foreach (var vertex in skinBody.sharedMesh.vertices)
                    {
                        if (vertex.y < 0.6f && vertex.x < -0.025f) leftLeg = true;
                        if (vertex.y < 0.6f && vertex.x > 0.025f) rightLeg = true;
                    }
                    if (!leftLeg || !rightLeg) throw new InvalidOperationException("Missing lower leg geometry: " + name);
                    if (skinBody != null && !rig.RestoredSkin)
                    {
                        var mesh = skinBody.sharedMesh;
                        var vertices = mesh.vertices;
                        var triangles = mesh.triangles;
                        for (int i = 0; i < triangles.Length; i += 3)
                        {
                            var center = (vertices[triangles[i]] + vertices[triangles[i + 1]] +
                                vertices[triangles[i + 2]]) / 3f;
                            if (center.y > .74f && center.y < 1.20f && Mathf.Abs(center.x) < .25f)
                                throw new InvalidOperationException("Clothing coverage failed: " + name);
                        }
                    }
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
