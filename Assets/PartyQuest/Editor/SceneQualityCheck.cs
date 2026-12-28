using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace PartyQuest.Editor
{
    public static class SceneQualityCheck
    {
        public static void RunMapChecks()
        {
            RunRuntimeChecks();
            Run();
        }

        public static void RunRuntimeChecks()
        {
            CheckBakedSurfaceDetails();
            InteractionChecks.Run();
            CheckWalkability();
            VariantChecks.Run();
        }

        private static void CheckBakedSurfaceDetails()
        {
            foreach (string name in SceneReflections.Names)
            {
                var cube = Resources.Load<Cubemap>("PartyQuestMap/Reflections/" + name);
                if (cube == null || cube.width != 128 || cube.mipmapCount < 5)
                    throw new InvalidOperationException("Missing or invalid scene reflection: " + name);
                if (cube.isReadable)
                {
                    var first = cube.GetPixels(CubemapFace.PositiveX, 3);
                    var second = cube.GetPixels(CubemapFace.NegativeZ, 3);
                    float difference = 0;
                    for (int i = 0; i < first.Length; i++)
                        difference += (first[i] - second[i]).maxColorComponent * (first[i] - second[i]).maxColorComponent;
                    if (difference / first.Length < 0.00001f)
                        throw new InvalidOperationException("Scene reflection has empty faces: " + name);
                }
            }
            foreach (string name in new[] { "Lower", "Upper" })
            {
                var map = Resources.Load<Texture2D>("PartyQuestMap/FloorContact" + name);
                if (map == null || map.width != 1024 || map.height != 768)
                    throw new InvalidOperationException("Missing floor contact shading: " + name);
            }
            Debug.Log("PartyQuest baked surface detail checks passed.");
        }

        public static void CheckGazebo()
        {
            var root = new GameObject("Gazebo check");
            try
            {
                if (!ImportedHouse.TryCreate(root.transform, out _, out _, false))
                    throw new InvalidOperationException("Could not load the map.");
                Physics.SyncTransforms();
                SimulateWalk("gazebo", new[] {
                    new Vector3(9.3f, 0.02f, -15.4f), new Vector3(11.5f, 0.30f, -15.4f)
                }, 0.30f);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        public static void DiagnoseBedroom()
        {
            var root = new GameObject("Bedroom diagnostics");
            var cameraObject = new GameObject("Diagnostic camera");
            var camera = cameraObject.AddComponent<Camera>();
            var target = new RenderTexture(1280, 800, 24);
            var pixels = new Texture2D(1280, 800, TextureFormat.RGB24, false);
            var previousSky = RenderSettings.skybox;
            var sky = new Material(Resources.Load<Shader>("PartyQuestNightSky"));
            try
            {
                RenderSettings.skybox = sky;
                if (!ImportedHouse.TryCreate(root.transform, out _, out _, false))
                    throw new InvalidOperationException("Could not load the map.");
                camera.clearFlags = CameraClearFlags.Skybox;
                camera.nearClipPlane = 0.06f;
                camera.farClipPlane = 70f;
                camera.fieldOfView = 70f;
                camera.targetTexture = target;
                string directory = Path.GetFullPath(".cache/previews/diagnostics");
                Directory.CreateDirectory(directory);
                Capture(camera, target, pixels, directory, "bedroom-original", new Vector3(-6.4f, 5.1f, 3.6f), new Vector3(-7.5f, 4.8f, 1.8f));
                DiagnoseBedroomSurface(camera, target, pixels);
            }
            finally
            {
                camera.targetTexture = null;
                RenderSettings.skybox = previousSky;
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(pixels);
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(sky);
            }
        }

        [MenuItem("PartyQuest/Check kitchen walkability")]
        public static void CheckWalkability()
        {
            int previousMipmapLimit = QualitySettings.globalTextureMipmapLimit;
            if (Application.isBatchMode) QualitySettings.globalTextureMipmapLimit = 2;
            var root = new GameObject("Walkability check");
            try
            {
                if (!ImportedHouse.TryCreate(root.transform, out _, out _, false))
                    throw new InvalidOperationException("Could not load the map.");
                Physics.SyncTransforms();
                CheckShellEnvelope(root.transform);
                CheckKitchenParts(root.transform);
                CheckBedsideTables(root.transform);
                CheckUpperFloorFurniture(root.transform);
                CheckHotTub(root.transform);
                CheckWalkableFaces(root.transform);
                CheckOpenableObjects(root.transform);
                // Walk through the kitchen entrance and into the room at player height.
                var route = new[] {
                    new Vector3(6.2f, 0.2f, -1.45f),
                    new Vector3(3.1f, 0.2f, -1.45f),
                    new Vector3(3.1f, 0.2f, -3.0f)
                };
                var blocked = new Dictionary<string, Vector3>();
                for (int segment = 1; segment < route.Length; segment++)
                {
                    int steps = Mathf.CeilToInt(Vector3.Distance(route[segment - 1], route[segment]) / 0.1f);
                    for (int step = 0; step <= steps; step++)
                    {
                        var p = Vector3.Lerp(route[segment - 1], route[segment], (float)step / steps);
                        var hits = Physics.OverlapCapsule(p + Vector3.up * 0.24f,
                            p + Vector3.up * 1.46f, 0.20f, ~0, QueryTriggerInteraction.Ignore);
                        foreach (var hit in hits)
                            if (hit.GetComponent<FloorSurface>() == null && !blocked.ContainsKey(hit.name))
                                blocked.Add(hit.name, p);
                    }
                }
                AuditNavigation();
                foreach (var hit in blocked)
                    Debug.LogError("Kitchen route blocked by " + hit.Key + " at " + hit.Value);
                if (blocked.Count != 0)
                    throw new InvalidOperationException("Kitchen route has " + blocked.Count + " blocking colliders.");
                SimulateWalk("kitchen", route, route[route.Length - 1].y);
                SimulateWalk("stairs", new[] {
                    new Vector3(-0.75f, 0.24f, 4.3f),
                    new Vector3(-0.75f, 3.157f, -0.35f)
                }, 3.157f);
                SimulateWalk("stairs down", new[] {
                    new Vector3(-0.75f, 3.157f, -0.35f),
                    new Vector3(-0.75f, 0.24f, 4.3f)
                }, 0.24f);
                SimulateWalk("gazebo", new[] {
                    new Vector3(9.3f, 0.02f, -15.4f),
                    new Vector3(11.5f, 0.30f, -15.4f)
                }, 0.30f);
                SimulateWalk("hot tub entry", new[] {
                    new Vector3(1.8f, 0.02f, -13.7f), new Vector3(1.8f, 1.18f, -15.38f)
                }, 1.18f);
                Debug.Log("PartyQuest kitchen walkability passed.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                QualitySettings.globalTextureMipmapLimit = previousMipmapLimit;
            }
        }

        private static void CheckBedsideTables(Transform root)
        {
            var environment = root.Find("House Party environment/Static environment");
            foreach (var table in new[] {
                ("BedsideTable_Left", new Vector3(-7.68f, 4.5f, 0.63f), 3.75f),
                ("BedsideTable_Right", new Vector3(-7.68f, 4.5f, 3.25f), 3.696f)
            })
            {
                var collider = environment != null ? environment.Find(table.Item1)?.GetComponent<MeshCollider>() : null;
                if (collider == null || !collider.Raycast(new Ray(table.Item2, Vector3.down), out var hit, 1f) ||
                    Mathf.Abs(hit.point.y - table.Item3) > 0.08f ||
                    Mathf.Abs(collider.bounds.min.y - 3.157f) > 0.04f)
                    throw new InvalidOperationException("Bedside table does not support its lamp: " + table.Item1);
            }
            Debug.Log("PartyQuest bedside table support checks passed.");
        }

        private static void CheckUpperFloorFurniture(Transform root)
        {
            var environment = root.Find("House Party environment/Static environment");
            if (environment == null) throw new InvalidOperationException("Missing map.");
            var expected = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
                "PlantA_LOD0", "Desk", "AshleysBed_mdl", "Washer", "BedsideTable_Left", "BedsideTable_Right"
            };
            bool bedsideBulbAligned = false;
            foreach (var renderer in environment.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (renderer.name.Equals("AshleysBed_mdl", StringComparison.OrdinalIgnoreCase) &&
                    renderer.bounds.min.x < 3.95f)
                    throw new InvalidOperationException("Bedroom furniture crosses the bathroom wall.");
                if (Mathf.Abs(renderer.bounds.min.y - 3.157f) < 0.04f)
                    expected.Remove(renderer.name);
                if (renderer.name.Equals("Bulb", StringComparison.OrdinalIgnoreCase) &&
                    Vector3.Distance(renderer.bounds.center, new Vector3(4.33f, 4.29f, 3.15f)) < 0.08f)
                    bedsideBulbAligned = true;
            }
            if (expected.Count != 0)
                throw new InvalidOperationException("Upper-floor furniture is not aligned: " + string.Join(", ", expected));
            if (!bedsideBulbAligned)
                throw new InvalidOperationException("Bedroom lamp bulb is outside its shade.");
            Debug.Log("PartyQuest upper-floor furniture alignment passed.");
        }

        private static void CheckHotTub(Transform root)
        {
            var environment = root.Find("House Party environment/Static environment");
            var shell = environment != null ? environment.Find("mHEP_HotTub") : null;
            var water = environment != null ? environment.Find("mHEP_HotTub_Water") : null;
            if (shell == null || shell.GetComponent<MeshCollider>() == null || water == null)
                throw new InvalidOperationException("Hot tub shell or water is missing.");
            var renderer = water.GetComponent<Renderer>();
            if (renderer == null || renderer.sharedMaterial.shader.name != "PartyQuest/Water" ||
                Mathf.Abs(renderer.bounds.center.y - 1.04f) > 0.04f ||
                Vector3.Distance(renderer.bounds.center, new Vector3(1.8f, 1.04f, -16.93f)) > 0.25f)
                throw new InvalidOperationException("Hot tub water is misplaced.");
            Debug.Log("PartyQuest hot tub placement checks passed.");
        }

        private static void CheckShellEnvelope(Transform root)
        {
            var shell = root.Find("House Party environment/Static environment/House_exterior_LOD0");
            var outer = shell != null ? shell.GetComponent<MeshCollider>() : null;
            var inner = shell != null ? shell.Find("House shell interior collision")?.GetComponent<MeshCollider>() : null;
            if (outer == null || inner == null) throw new InvalidOperationException("House shell collision is missing.");
            // The shell must cover the upper wall while leaving both door openings clear.
            var wallRay = new Ray(new Vector3(8.5f, 6.4f, -3f), Vector3.back);
            if (!inner.Raycast(wallRay, out _, 2.2f))
                throw new InvalidOperationException("Upper-storey shell has an interior gap.");
            var openings = new[] {
                new Ray(new Vector3(0.9f, 1.5f, 4f), Vector3.forward),
                new Ray(new Vector3(0.9f, 1.5f, 6f), Vector3.back),
                new Ray(new Vector3(0.1f, 1.5f, -3.8f), Vector3.back),
                new Ray(new Vector3(0.1f, 1.5f, -5.8f), Vector3.forward)
            };
            foreach (var ray in openings)
                if (outer.Raycast(ray, out _, 2f) || inner.Raycast(ray, out _, 2f))
                    throw new InvalidOperationException("House shell blocks a doorway.");
            Debug.Log("PartyQuest shell collision and doorway checks passed.");
        }

        private static void CheckKitchenParts(Transform root)
        {
            var environment = root.Find("House Party environment/Static environment");
            if (environment == null) throw new InvalidOperationException("Missing static environment.");
            var fridge = environment.Find("Fridge_Prefab")?.GetComponent<Renderer>();
            if (fridge == null) throw new InvalidOperationException("Missing fridge.");
            foreach (string name in new[] { "SM_Door_Top", "SM_Door_Bottom" })
            {
                var panel = environment.parent.Find(name)?.GetComponent<Renderer>();
                if (panel == null || Vector3.Distance(fridge.bounds.ClosestPoint(panel.bounds.center),
                    panel.bounds.center) > 0.4f)
                    throw new InvalidOperationException("Fridge panel is detached: " + name);
            }
            var upperFridgePanel = GetVertexBounds(environment.parent.Find("SM_Door_Top"));
            var lowerFridgePanel = GetVertexBounds(environment.parent.Find("SM_Door_Bottom"));
            if (upperFridgePanel.size.z > 0.3f ||
                Mathf.Abs(upperFridgePanel.center.x - lowerFridgePanel.center.x) > 0.05f ||
                Mathf.Abs(upperFridgePanel.min.y - lowerFridgePanel.max.y) > 0.02f)
                throw new InvalidOperationException("Fridge panels are not aligned.");
            foreach (string name in new[] { "CabinetDoor_TopNarrow_L_LP", "CabinetDoor_TopNarrow_R_LP" })
            {
                var panel = environment.parent.Find(name)?.GetComponent<Renderer>();
                if (panel == null || panel.bounds.size.x < panel.bounds.size.z * 2f)
                    throw new InvalidOperationException("Cabinet panel is open: " + name);
            }
            var microwave = environment.Find("BodyExternal")?.GetComponent<Renderer>();
            if (microwave == null)
                throw new InvalidOperationException("Microwave shell is missing.");
            CheckCounterSupport(microwave);
            var block = environment.Find("Block_LP")?.GetComponent<Renderer>();
            if (block == null) throw new InvalidOperationException("Kitchen utensil stand is missing.");
            CheckCounterSupport(block);
            bool pearFound = false;
            foreach (var item in environment.parent.GetComponentsInChildren<Grabbable>())
            {
                if (!item.name.StartsWith("Pear_prefab", StringComparison.OrdinalIgnoreCase)) continue;
                var renderer = item.GetComponent<Renderer>();
                if (renderer == null || Vector3.Distance(renderer.bounds.center, new Vector3(2.325f, 1.26f, -4.19f)) > 0.25f)
                    continue;
                CheckCounterSupport(renderer);
                pearFound = true;
            }
            if (!pearFound) throw new InvalidOperationException("Kitchen fruit is missing from the counter.");
            Debug.Log("PartyQuest microwave counter support passed.");
        }

        private static void CheckCounterSupport(Renderer renderer)
        {
            var bounds = renderer.bounds;
            var point = new Vector3(bounds.center.x, bounds.min.y + 0.08f, bounds.center.z);
            var hits = Physics.RaycastAll(point, Vector3.down, 0.20f, ~0, QueryTriggerInteraction.Ignore);
            bool supported = false;
            foreach (var hit in hits)
            {
                if (hit.collider.name == "KitchenSetCombined" && Mathf.Abs(hit.point.y - bounds.min.y) < 0.05f)
                    supported = true;
            }
            if (!supported) throw new InvalidOperationException(renderer.name + " is not supported by the counter.");
        }

        private static void SimulateWalk(string label, Vector3[] route, float expectedHeight)
        {
            var player = new GameObject("Walking test");
            try
            {
                player.transform.position = route[0] + Vector3.up * 0.05f;
                var motor = player.AddComponent<CharacterController>();
                motor.height = 1.7f;
                motor.radius = 0.22f;
                motor.center = new Vector3(0, 0.85f, 0);
                motor.stepOffset = QuestPlayer.StepHeight;
                Physics.SyncTransforms();
                for (int segment = 1; segment < route.Length; segment++)
                {
                    var goal = route[segment];
                    for (int frame = 0; frame < 600; frame++)
                    {
                        var remaining = Vector3.ProjectOnPlane(goal - player.transform.position, Vector3.up);
                        if (remaining.magnitude < 0.06f) break;
                        var horizontal = Vector3.ClampMagnitude(remaining, 1.7f / 60f);
                        motor.Move(horizontal + Vector3.down * (1.16f / 60f));
                    }
                    var distance = Vector3.ProjectOnPlane(goal - player.transform.position, Vector3.up).magnitude;
                    if (distance > 0.15f)
                    {
                        var at = player.transform.position;
                        var direction = Vector3.ProjectOnPlane(goal - at, Vector3.up).normalized;
                        foreach (var hit in Physics.CapsuleCastAll(at + Vector3.up * 0.28f,
                            at + Vector3.up * 1.45f, 0.19f, direction, 0.8f, ~0, QueryTriggerInteraction.Ignore))
                            Debug.LogWarning("Walk blocker " + hit.collider.name + " at " + hit.point + " normal " + hit.normal);
                        foreach (var hit in Physics.OverlapCapsule(at + direction * 0.3f + Vector3.up * 0.28f,
                            at + direction * 0.3f + Vector3.up * 1.45f, 0.19f, ~0, QueryTriggerInteraction.Ignore))
                            Debug.LogWarning("Walk overlap " + hit.name);
                    }
                    if (distance > 0.15f)
                        throw new InvalidOperationException(label + " walk stopped at " + player.transform.position +
                            " before " + goal + " (distance " + distance + ").");
                }
                if (Mathf.Abs(player.transform.position.y - expectedHeight) > 0.35f)
                    throw new InvalidOperationException(label + " walk ended at height " + player.transform.position.y);
                Debug.Log("PartyQuest " + label + " movement passed at " + player.transform.position);
            }
            finally { UnityEngine.Object.DestroyImmediate(player); }
        }

        private sealed class NavigationCell
        {
            public Vector3 floor;
            public Collider support;
            public string blockers;
            public int component;
            public int x, z;
        }

        private static void AuditNavigation()
        {
            const float spacing = 0.5f;
            var columns = new Dictionary<Vector2Int, List<NavigationCell>>();
            var cells = new List<NavigationCell>();
            for (int x = -20; x <= 40; x++)
            for (int z = -44; z <= 16; z++)
            {
                var hits = Physics.RaycastAll(new Vector3(x * spacing, 5.2f, z * spacing),
                    Vector3.down, 6.2f, ~0, QueryTriggerInteraction.Ignore);
                var column = new List<NavigationCell>();
                foreach (var hit in hits)
                {
                    if (hit.collider.GetComponent<FloorSurface>() == null ||
                        hit.point.y < -0.6f || hit.point.y > 4.5f) continue;
                    bool duplicate = false;
                    foreach (var cell in column)
                        if (Mathf.Abs(cell.floor.y - hit.point.y) < 0.15f) duplicate = true;
                    if (duplicate) continue;
                    var p = hit.point;
                    var names = new HashSet<string>();
                    foreach (var overlap in Physics.OverlapCapsule(p + Vector3.up * 0.25f,
                        p + Vector3.up * 1.46f, 0.20f, ~0, QueryTriggerInteraction.Ignore))
                        if (overlap != hit.collider) names.Add(overlap.name);
                    var sample = new NavigationCell {
                        floor = p, support = hit.collider, blockers = string.Join("|", names),
                        x = x, z = z
                    };
                    column.Add(sample);
                    cells.Add(sample);
                }
                if (column.Count != 0) columns.Add(new Vector2Int(x, z), column);
            }

            int component = 0;
            var sizes = new List<int>();
            var queue = new Queue<NavigationCell>();
            var offsets = new[] { Vector2Int.left, Vector2Int.right, Vector2Int.up, Vector2Int.down };
            foreach (var start in cells)
            {
                if (start.blockers.Length != 0 || start.component != 0) continue;
                component++;
                int size = 0;
                start.component = component;
                queue.Enqueue(start);
                while (queue.Count > 0)
                {
                    var current = queue.Dequeue();
                    size++;
                    foreach (var offset in offsets)
                    {
                        if (!columns.TryGetValue(new Vector2Int(current.x + offset.x, current.z + offset.y),
                            out var neighbors)) continue;
                        foreach (var next in neighbors)
                        {
                            if (next.component != 0 || next.blockers.Length != 0 ||
                                Mathf.Abs(next.floor.y - current.floor.y) > 0.28f) continue;
                            var delta = next.floor - current.floor;
                            if (delta.sqrMagnitude < 0.001f) continue;
                            bool blocked = false;
                            foreach (var hit in Physics.CapsuleCastAll(current.floor + Vector3.up * 0.25f,
                                current.floor + Vector3.up * 1.46f, 0.20f, delta.normalized,
                                delta.magnitude, ~0, QueryTriggerInteraction.Ignore))
                                if (hit.collider != current.support && hit.collider != next.support)
                                    blocked = true;
                            if (blocked) continue;
                            next.component = component;
                            queue.Enqueue(next);
                        }
                    }
                }
                sizes.Add(size);
            }
            string directory = Path.GetFullPath(".cache/coverage");
            Directory.CreateDirectory(directory);
            using (var writer = new StreamWriter(Path.Combine(directory, "navigation.csv"), false, Encoding.UTF8))
            {
                writer.WriteLine("x,y,z,component,blockers");
                foreach (var cell in cells)
                    writer.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0:F2},{1:F3},{2:F2},{3},\"{4}\"",
                        cell.floor.x, cell.floor.y, cell.floor.z, cell.component, cell.blockers.Replace("\"", "\"\"")));
            }
            sizes.Sort((a, b) => b.CompareTo(a));
            Debug.Log("PartyQuest navigation samples " + cells.Count + ", connected regions " + component +
                ", largest regions " + string.Join(", ", sizes.GetRange(0, Mathf.Min(10, sizes.Count))));
        }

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
            if (doors < 6 || pickups < 1) throw new InvalidOperationException("Scene interactions are missing.");
            var gazebo = root.transform.Find("House Party environment/Static environment/LP_Gazebo");
            var rug = root.transform.Find("House Party environment/Static environment/Gazebo Rug");
            var shell = root.transform.Find("House Party environment/Static environment/House_exterior_LOD0");
            if (SystemInfo.supports3DTextures && (shell == null ||
                !Array.Exists(shell.GetComponent<Renderer>().sharedMaterials, m => m.GetFloat("_HasInteriorBacking") > 0.5f)))
                throw new InvalidOperationException("Interior wall backing is missing.");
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
                Capture(camera, target, pixels, directory, "kitchen", new Vector3(3.1f, 1.85f, -1.45f), new Vector3(3.1f, 1.65f, -4.5f));
                Capture(camera, target, pixels, directory, "kitchen-entry", new Vector3(6.2f, 1.85f, -1.45f), new Vector3(3.1f, 1.65f, -1.45f));
                Capture(camera, target, pixels, directory, "kitchen-reference", new Vector3(4.8f, 1.85f, -1.3f), new Vector3(1.3f, 1.65f, -4.8f));
                TraceKitchen(camera);
                Capture(camera, target, pixels, directory, "kitchen-wide", new Vector3(1.5f, 1.65f, 0.2f), new Vector3(1.5f, 1.55f, -4.5f));
                Capture(camera, target, pixels, directory, "upstairs", new Vector3(5.7f, 5.1f, -1.7f), new Vector3(7.7f, 4.9f, -3.2f));
                Capture(camera, target, pixels, directory, "bedroom", new Vector3(-6.4f, 5.1f, 3.6f), new Vector3(-7.5f, 4.8f, 1.8f));
                if (Environment.GetEnvironmentVariable("PARTYQUEST_SURFACE_DIAGNOSTICS") == "1")
                    DiagnoseBedroomSurface(camera, target, pixels);
                Capture(camera, target, pixels, directory, "bedside", new Vector3(-6.5f, 4.5f, 0.1f), new Vector3(-7.7f, 3.9f, 0.63f));
                Capture(camera, target, pixels, directory, "garage", new Vector3(-4.5f, 1.7f, 1.8f), new Vector3(-7.5f, 1.5f, 1.8f));
                Capture(camera, target, pixels, directory, "backyard", new Vector3(1.5f, 1.7f, -5.8f), new Vector3(3, 1.4f, -12));
                Capture(camera, target, pixels, directory, "hot-tub", new Vector3(1.8f, 1.7f, -12.8f), new Vector3(1.8f, 1f, -17f));
                if (Environment.GetEnvironmentVariable("PARTYQUEST_PLACEMENT_PREVIEWS") == "1")
                {
                    Capture(camera, target, pixels, directory, "placement-kitchen", new Vector3(4.8f, 1.85f, -1.3f), new Vector3(1.3f, 1.65f, -4.8f));
                    Capture(camera, target, pixels, directory, "placement-upstairs", new Vector3(2.5f, 5.1f, 2.5f), new Vector3(4.7f, 4.4f, 3f));
                    Capture(camera, target, pixels, directory, "placement-wine-rack", new Vector3(-2.1f, 1.5f, -2.5f), new Vector3(-1.1f, 0.5f, -4.3f));
                    Capture(camera, target, pixels, directory, "placement-wall-art", new Vector3(-3f, 1.9f, -0.1f), new Vector3(-3f, 1.9f, -1.84f));
                    Capture(camera, target, pixels, directory, "placement-upstairs-art", new Vector3(3.7f, 4.9f, -0.2f), new Vector3(3.7f, 4.9f, -1.43f));
                    Capture(camera, target, pixels, directory, "placement-bed", new Vector3(2.8f, 5.1f, 4.5f), new Vector3(4.9f, 4.3f, 2.8f));
                    Capture(camera, target, pixels, directory, "placement-bed-room", new Vector3(6.7f, 5.1f, 2.8f), new Vector3(5.3f, 4.3f, 2.8f));
                    Capture(camera, target, pixels, directory, "placement-desk", new Vector3(6.2f, 5.1f, -1.3f), new Vector3(7.67f, 4.1f, -2.94f));
                }
                Capture(camera, target, pixels, directory, "garden", new Vector3(7, 1.7f, -7.5f), new Vector3(6, 1, -13));
                Capture(camera, target, pixels, directory, "gazebo", new Vector3(9.5f, 1.8f, -12f), new Vector3(12.5f, 1.5f, -15.3f));
                Capture(camera, target, pixels, directory, "front", new Vector3(0.8f, 1.7f, 7.3f), new Vector3(1, 1.5f, 4.7f));
                Capture(camera, target, pixels, directory, "door", new Vector3(3.9f, 1.7f, -1.4f), new Vector3(5.3f, 1.5f, -1.4f));
                var environment = root.transform.Find("House Party environment");
                if (environment == null || !WinterContent.Apply(environment))
                    throw new InvalidOperationException("Winter environment could not be loaded.");
                Capture(camera, target, pixels, directory, "kitchen-winter", new Vector3(4.8f, 1.85f, -1.3f), new Vector3(1.3f, 1.65f, -4.8f));
                Capture(camera, target, pixels, directory, "kitchen-winter-wide", new Vector3(1.5f, 1.65f, 0.2f), new Vector3(1.5f, 1.55f, -4.5f));
                Capture(camera, target, pixels, directory, "winter-gazebo", new Vector3(9.5f, 1.8f, -12f), new Vector3(12.5f, 1.5f, -15.3f));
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

        private static void DiagnoseBedroomSurface(Camera camera, RenderTexture target, Texture2D pixels)
        {
            var ray = camera.ViewportPointToRay(new Vector3(940f / 1280f, 1 - 200f / 800f));
            var hits = Physics.RaycastAll(ray, 20f, ~0, QueryTriggerInteraction.Ignore);
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            Renderer renderer = null;
            foreach (var hit in hits)
            {
                var candidate = hit.collider.GetComponent<Renderer>();
                if (candidate == null) continue;
                renderer = candidate;
                Debug.Log("PartyQuest bedroom surface: " + candidate.name + " at " + hit.point + " UV2 " + hit.lightmapCoord);
                break;
            }
            if (renderer == null) return;
            string directory = Path.GetFullPath(".cache/previews/diagnostics");
            Directory.CreateDirectory(directory);
            var saved = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(saved);
            var properties = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(properties);
            var eye = new Vector3(-6.4f, 5.1f, 3.6f);
            var look = new Vector3(-7.5f, 4.8f, 1.8f);
            try
            {
                properties.SetFloat("_HasDirection", 0);
                renderer.SetPropertyBlock(properties);
                Capture(camera, target, pixels, directory, "bedroom-no-direction", eye, look);
                renderer.SetPropertyBlock(saved);
                renderer.GetPropertyBlock(properties);
                properties.SetFloat("_HasBakedLight", 0);
                renderer.SetPropertyBlock(properties);
                Capture(camera, target, pixels, directory, "bedroom-no-bake", eye, look);
                properties.SetFloat("_HasNormal", 0);
                renderer.SetPropertyBlock(properties);
                Capture(camera, target, pixels, directory, "bedroom-no-bake-normal", eye, look);
            }
            finally { renderer.SetPropertyBlock(saved); }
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

        private static void CheckWalkableFaces(Transform root)
        {
            int samples = 0;
            foreach (var floor in root.GetComponentsInChildren<FloorSurface>())
            {
                var filter = floor.GetComponent<MeshFilter>();
                var collider = floor.GetComponent<MeshCollider>();
                if (filter == null || collider == null) continue;
                var mesh = filter.sharedMesh;
                var v = mesh.vertices;
                var t = mesh.triangles;
                int stride = Mathf.Max(1, t.Length / 3 / 150);
                for (int i = 0; i + 2 < t.Length; i += stride * 3)
                {
                    var a = floor.transform.TransformPoint(v[t[i]]);
                    var b = floor.transform.TransformPoint(v[t[i + 1]]);
                    var c = floor.transform.TransformPoint(v[t[i + 2]]);
                    var normal = Vector3.Cross(b - a, c - a);
                    if (normal.sqrMagnitude < 1e-10f || Mathf.Abs(normal.normalized.y) < 0.8f) continue;
                    var p = (a + b + c) / 3;
                    if (!collider.Raycast(new Ray(p + Vector3.up * 0.08f, Vector3.down), out var hit, 0.16f) ||
                        hit.normal.y < 0.7f)
                        throw new InvalidOperationException("Missing upward floor collision on " + floor.name + " at " + p);
                    samples++;
                }
            }
            if (samples < 100) throw new InvalidOperationException("Too few floor collision samples.");
            Debug.Log("PartyQuest walkable collision samples passed. Count " + samples);
        }

        private static void CheckOpenableObjects(Transform root)
        {
            var doors = root.GetComponentsInChildren<DoorHinge>();
            if (doors.Length < 35) throw new InvalidOperationException("Missing source openable objects: " + doors.Length);
            var axes = new[] { Vector3.right, Vector3.left, Vector3.forward, Vector3.back, Vector3.up, Vector3.down };
            foreach (var door in doors)
            {
                var position = door.transform.localPosition;
                var rotation = door.transform.localRotation;
                bool reachable = false;
                foreach (var collider in door.GetComponentsInChildren<Collider>())
                {
                    var bounds = collider.bounds;
                    foreach (var axis in axes)
                    {
                        float distance = bounds.extents.magnitude + 0.3f;
                        if (!collider.Raycast(new Ray(bounds.center + axis * distance, -axis), out var hit, distance * 2))
                            continue;
                        if (InteractionQueries.DoorAt(hit.point + hit.normal * 0.06f, -hit.normal) == door)
                            reachable = true;
                    }
                }
                if (!reachable) throw new InvalidOperationException("Openable object cannot be targeted: " + door.name);
                door.Toggle();
                door.Advance(1f);
                bool moved = Vector3.Distance(position, door.transform.localPosition) > 0.02f ||
                    Quaternion.Angle(rotation, door.transform.localRotation) > 5f;
                if (!moved) throw new InvalidOperationException("Openable object did not move: " + door.name);
                door.Toggle();
                door.Advance(1f);
                if (Vector3.Distance(position, door.transform.localPosition) > 0.001f ||
                    Quaternion.Angle(rotation, door.transform.localRotation) > 0.1f)
                    throw new InvalidOperationException("Openable object did not close: " + door.name);
            }
            Physics.SyncTransforms();
            Debug.Log("PartyQuest source openable object checks passed. Count " + doors.Length);
        }

        private static Bounds GetVertexBounds(Transform transform)
        {
            var vertices = transform.GetComponent<MeshFilter>().sharedMesh.vertices;
            var bounds = new Bounds(transform.TransformPoint(vertices[0]), Vector3.zero);
            foreach (var vertex in vertices) bounds.Encapsulate(transform.TransformPoint(vertex));
            return bounds;
        }

        private static void TraceKitchen(Camera camera)
        {
            foreach (var point in new[] { new Vector2(625, 323), new Vector2(550, 320),
                new Vector2(675, 440), new Vector2(220, 500), new Vector2(140, 680), new Vector2(260, 420) })
            {
                var ray = camera.ViewportPointToRay(new Vector3(point.x / 1280f, 1f - point.y / 800f));
                var hits = Physics.RaycastAll(ray, 30f, ~0, QueryTriggerInteraction.Ignore);
                Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
                var names = new List<string>();
                for (int i = 0; i < Mathf.Min(4, hits.Length); i++)
                    names.Add(hits[i].collider.name + " " + hits[i].point.ToString("F2"));
                Debug.Log("PartyQuest kitchen trace " + point + " " + string.Join(" / ", names));
            }
        }
    }
}
