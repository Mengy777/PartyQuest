using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace PartyQuest
{
    public static class ImportedHouse
    {
        private const string ResourcePath = "PartyQuestMap/house";

        public static bool TryCreate(Transform parent, out Vector3 spawn, out Quaternion facing, bool combineStatic = true)
        {
            spawn = Vector3.zero;
            facing = Quaternion.identity;
            var asset = Resources.Load<TextAsset>(ResourcePath);
            if (asset == null)
            {
                Debug.LogError("PartyQuest map resource is missing: " + ResourcePath);
                return false;
            }
            var root = new GameObject("House Party environment");
            root.transform.SetParent(parent, false);
            SceneAppearance appearance = null;
            try
            {
                appearance = new SceneAppearance();
                var lifetime = root.AddComponent<SceneAppearanceLifetime>();
                lifetime.appearance = appearance;
                var staticRoot = new GameObject("Static environment");
                staticRoot.transform.SetParent(root.transform, false);
                GameObject frontDoorObject = null, frontDoorGlass = null;
                Vector3 frontDoorSourcePivot = Vector3.zero;
                GameObject microwaveDoor = null;
                var drawerProps = new List<GameObject>();
                var pickupAttachments = new List<GameObject>();
                var pickupRoots = new List<GameObject>();
                Bounds? frontFrame = null, slideFrame = null;
                GameObject slideLeft = null, slideRight = null, glassLeft = null, glassRight = null;
                using (var reader = new BinaryReader(new MemoryStream(asset.bytes), Encoding.UTF8))
                {
                    if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "PQM3")
                        throw new InvalidDataException("Re-export the local scene with the current exporter.");
                    uint count = reader.ReadUInt32();
                    if (count == 0 || count > 20000) throw new InvalidDataException("Invalid object count.");
                    for (uint item = 0; item < count; item++)
                    {
                        string name = Encoding.UTF8.GetString(reader.ReadBytes(reader.ReadUInt16()));
                        int category = reader.ReadByte();
                        bool hasNormals = reader.ReadByte() != 0;
                        var pivot = ReadVector(reader);
                        int light = reader.ReadInt16();
                        uint vertexCount = reader.ReadUInt32();
                        int subCount = reader.ReadUInt16();
                        if (category > 7 || vertexCount == 0 || vertexCount > 5000000 || subCount == 0 || subCount > 256)
                            throw new InvalidDataException("Invalid mesh header.");
                        bool door = category == 5 && name.Equals("FrontDoor_Door", StringComparison.OrdinalIgnoreCase);
                        // The upper fridge panel is stored open. The lower panel is already closed.
                        bool fridgePanel = category == 5 &&
                            name.Equals("SM_Door_Top", StringComparison.OrdinalIgnoreCase);
                        bool cabinetPanel = category == 5 &&
                            (name.Equals("CabinetDoor_TopNarrow_L_LP", StringComparison.OrdinalIgnoreCase) ||
                             name.Equals("CabinetDoor_TopNarrow_R_LP", StringComparison.OrdinalIgnoreCase));
                        bool diningDoor = category == 5 && name.StartsWith("DiningCabinetDoor_", StringComparison.Ordinal);
                        bool diningDrawer = category == 5 && name.StartsWith("DiningDeskDrawer_", StringComparison.Ordinal);
                        bool sourceDoor = category == 5 && (name.StartsWith("OpenableDoor_", StringComparison.Ordinal) ||
                            name.StartsWith("SourceKitchenDoor_", StringComparison.Ordinal));
                        bool fridgeLower = category == 5 && name.Equals("SM_Door_Bottom", StringComparison.OrdinalIgnoreCase);
                        bool sourceDrawer = category == 5 && (name.StartsWith("OpenableBedside_", StringComparison.Ordinal) ||
                            name.StartsWith("OpenableStudyDrawer_", StringComparison.Ordinal));
                        bool microwaveDoorPart = name.StartsWith("MicrowavePanel_", StringComparison.Ordinal);
                        bool applianceDoor = category == 6 && (name == "D_Door" || name == "LP_Safe_Door");
                        bool pivoted = door || fridgePanel || cabinetPanel || diningDoor || diningDrawer || sourceDoor ||
                            fridgeLower || sourceDrawer || microwaveDoorPart || applianceDoor;
                        var vertices = new Vector3[(int)vertexCount];
                        var normals = new Vector3[(int)vertexCount];
                        var uv = new Vector2[(int)vertexCount];
                        var uv2 = new Vector2[(int)vertexCount];
                        var bounds = new Bounds();
                        for (int i = 0; i < vertices.Length; i++)
                        {
                            var v = ReadVector(reader);
                            if (pivoted) v -= pivot;
                            vertices[i] = v;
                            normals[i] = ReadVector(reader);
                            uv[i] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                            uv2[i] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                            if (i == 0) bounds = new Bounds(v, Vector3.zero);
                            else bounds.Encapsulate(v);
                        }
                        bool movable = category == 6 && !pivoted && !applianceDoor &&
                            CanPickUp(name, bounds);
                        var mesh = new Mesh { name = name };
                        lifetime.meshes.Add(mesh);
                        var objectCenter = bounds.center;
                        if (movable)
                            for (int i = 0; i < vertices.Length; i++) vertices[i] -= objectCenter;
                        if (vertices.Length > 65535) mesh.indexFormat = IndexFormat.UInt32;
                        mesh.vertices = vertices;
                        if (hasNormals) mesh.normals = normals;
                        mesh.uv = uv;
                        mesh.uv2 = uv2;
                        mesh.subMeshCount = subCount;
                        var materials = new Material[subCount];
                        for (int s = 0; s < subCount; s++)
                        {
                            int material = checked((int)reader.ReadUInt32());
                            uint indexCount = reader.ReadUInt32();
                            if (indexCount == 0 || indexCount > 15000000 || indexCount % 3 != 0)
                                throw new InvalidDataException("Invalid triangle count.");
                            var indices = new int[(int)indexCount];
                            for (int i = 0; i < indices.Length; i++)
                            {
                                uint index = reader.ReadUInt32();
                                if (index >= vertexCount) throw new InvalidDataException("Invalid vertex index.");
                                indices[i] = (int)index;
                            }
                            mesh.SetTriangles(indices, s, false);
                            var center = bounds.center + (pivoted ? pivot : Vector3.zero);
                            bool exterior = category == 7 || Mathf.Abs(center.x) > 10f || Mathf.Abs(center.z) > 6f;
                            bool exteriorShell = name.Equals("House_exterior_LOD0", StringComparison.OrdinalIgnoreCase);
                            materials[s] = appearance.Get(material, light, exterior || exteriorShell, exteriorShell);
                        }
                        if (!hasNormals) mesh.RecalculateNormals();
                        mesh.RecalculateTangents();
                        mesh.RecalculateBounds();
                        var obj = new GameObject(name);
                        if (microwaveDoorPart)
                        {
                            if (microwaveDoor == null)
                            {
                                microwaveDoor = new GameObject("Microwave door");
                                microwaveDoor.transform.SetParent(root.transform, false);
                                microwaveDoor.transform.localPosition = pivot;
                                microwaveDoor.AddComponent<DoorHinge>().SetDirection(1f);
                            }
                            obj.transform.SetParent(microwaveDoor.transform, false);
                        }
                        else
                        {
                            obj.transform.SetParent(pivoted || movable ? root.transform : staticRoot.transform, false);
                            if (pivoted) obj.transform.localPosition = pivot;
                        }
                        if (fridgePanel)
                        {
                            obj.transform.localPosition = pivot;
                            // Align the source upper panel with the closed lower panel.
                            obj.transform.localRotation = Quaternion.Euler(0, 108, 0);
                        }
                        if (cabinetPanel)
                        {
                            obj.transform.localPosition = pivot;
                            obj.transform.localRotation = Quaternion.Euler(0,
                                name.IndexOf("_L_", StringComparison.OrdinalIgnoreCase) >= 0 ? -90 : 90, 0);
                        }
                        if (movable) obj.transform.localPosition = objectCenter;
                        obj.AddComponent<MeshFilter>().sharedMesh = mesh;
                        var renderer = obj.AddComponent<MeshRenderer>();
                        renderer.sharedMaterials = materials;
                        if (category == 6 && !movable && !pivoted && !IsPickupAttachment(name) &&
                            mesh.bounds.size.magnitude < 0.65f &&
                            !name.StartsWith("Outlet", StringComparison.OrdinalIgnoreCase))
                            drawerProps.Add(obj);
                        var surfaceCenter = bounds.center + (pivoted ? pivot : Vector3.zero);
                        bool indoorSurface = category != 7 && Mathf.Abs(surfaceCenter.x) <= 10f &&
                            Mathf.Abs(surfaceCenter.z) <= 6f;
                        if (indoorSurface)
                        {
                            // The source uses HDRP exposure. Match the darker interior
                            // response of its ceiling, wood and painted surfaces separately.
                            float exposure = category == 2 ? 0.22f : category == 1 ? 0.40f :
                                category == 0 ? 0.48f : category == 3 ? 0.55f :
                                category == 6 ? 0.65f : 0.80f;
                            var properties = new MaterialPropertyBlock();
                            bool microwavePart = IsMicrowavePart(name);
                            if (diningDoor || diningDrawer) exposure = 1.05f;
                            if (cabinetPanel) exposure = 2.2f;
                            if (microwavePart) exposure = 2.4f;
                            bool bedsideTable = name.StartsWith("BedsideTable_", StringComparison.Ordinal);
                            if (bedsideTable) exposure = 1.3f;
                            properties.SetFloat("_SurfaceExposure", exposure);
                            if (category == 0 && name.StartsWith("Walls", StringComparison.OrdinalIgnoreCase))
                            {
                                properties.SetFloat("_BakedLightLimit", 2.0f);
                                // Some source wall lightmap regions are unlit in the
                                // static export. Keep their plaster visible indoors.
                                properties.SetVector("_BakedLightFloor", new Vector4(0.8f, 0.61f, 0.42f, 0));
                                if (name.Equals("Walls_10", StringComparison.OrdinalIgnoreCase))
                                    properties.SetFloat("_LaundryPlaster", 1);
                            }
                            if (category == 1 || category == 3)
                                properties.SetVector("_SurfaceTint", new Vector4(0.90f, 0.94f, 1.25f, 1f));
                            else if (diningDoor || diningDrawer)
                                properties.SetVector("_SurfaceTint", new Vector4(1.35f, 0.94f, 0.65f, 1f));
                            else if (cabinetPanel || microwavePart || bedsideTable)
                                properties.SetVector("_SurfaceTint", new Vector4(1.12f, 0.99f, 0.83f, 1f));
                            else if (name.Equals("LP_WineRack", StringComparison.OrdinalIgnoreCase))
                                properties.SetVector("_SurfaceTint", new Vector4(1.5f, 0.72f, 0.17f, 1f));
                            renderer.SetPropertyBlock(properties);
                        }
                        // Large floor and wall meshes span several rooms. A single
                        // cubemap on them produces conspicuous misplaced reflections.
                        if (category != 0 && category != 1 && category != 2 && category != 3 &&
                            Array.Exists(materials, m => m.GetFloat("_CanReflect") > 0.5f))
                            SceneReflections.Apply(renderer, staticRoot.transform.InverseTransformPoint(renderer.bounds.center));
                        if (category == 1) appearance.ApplyFloorContact(renderer);
                        if (name.Equals("FrontDoor_Door", StringComparison.OrdinalIgnoreCase))
                        {
                            frontDoorObject = obj;
                            frontDoorSourcePivot = pivot;
                        }
                        // This is the actual glass mesh from the source door prefab.
                        if (category == 4 && name.Equals("Glass", StringComparison.OrdinalIgnoreCase) &&
                            Vector3.Distance(pivot, new Vector3(0.29f, 1.63f, 5.36f)) < 0.25f)
                            frontDoorGlass = obj;
                        if (name.Equals("FrontDoor_Post", StringComparison.OrdinalIgnoreCase)) frontFrame = mesh.bounds;
                        if (name.Equals("Door_slide", StringComparison.OrdinalIgnoreCase)) slideFrame = mesh.bounds;
                        if (name.Equals("DoorSlide_L", StringComparison.OrdinalIgnoreCase)) slideLeft = obj;
                        if (name.Equals("DoorSlide_R", StringComparison.OrdinalIgnoreCase)) slideRight = obj;
                        if (name.Equals("DoorSlide_glass_L", StringComparison.OrdinalIgnoreCase)) glassLeft = obj;
                        if (name.Equals("DoorSlide_glass_R", StringComparison.OrdinalIgnoreCase)) glassRight = obj;

                        if (movable)
                        {
                            var collider = obj.AddComponent<BoxCollider>();
                            collider.center = mesh.bounds.center;
                            collider.size = Vector3.Max(mesh.bounds.size, Vector3.one * 0.005f);
                            var body = obj.AddComponent<Rigidbody>();
                            float size = mesh.bounds.size.magnitude;
                            body.mass = Mathf.Clamp(0.12f + size * size * size * 0.6f, 0.1f, size > 0.85f ? 18f : 8f);
                            body.isKinematic = true;
                            obj.AddComponent<Grabbable>().SetSnapshotId((int)item);
                            obj.AddComponent<PropImpactAudio>();
                            obj.AddComponent<LocalLightReceiver>();
                            pickupRoots.Add(obj);
                        }
                        else if (category == 6 && IsPickupAttachment(name))
                        {
                            // Liquid and inner surfaces travel with their container.
                            pickupAttachments.Add(obj);
                        }
                        else if (category == 6 && !microwaveDoorPart && !applianceDoor)
                        {
                            if (FurnitureNeedsCollision(name))
                            {
                                // Combined furniture can surround an entire walkable space.
                                // Use its actual surfaces so the open areas stay traversable.
                                var size = mesh.bounds.size;
                                bool thin = Mathf.Min(size.x, Mathf.Min(size.y, size.z)) < 0.12f;
                                SceneCollision.Add(obj, mesh, materials, category, lifetime, thin);
                            }
                        }
                        else if (name.Equals("House_exterior_LOD0", StringComparison.OrdinalIgnoreCase))
                        {
                            AddShellCollision(obj, mesh, lifetime);
                        }
                        else if (category != 7 || name.Equals("LP_Gazebo", StringComparison.OrdinalIgnoreCase) ||
                            name.Equals("mHEP_HotTub", StringComparison.OrdinalIgnoreCase))
                        {
                            SceneCollision.Add(obj, mesh, materials, category, lifetime,
                                category == 0 || category == 1 || category == 2 || category == 3 ||
                                category == 4 || category == 5);
                            if (name.Equals("LP_Gazebo", StringComparison.OrdinalIgnoreCase))
                                AddGazeboEntry(obj, mesh.bounds, lifetime);
                            if (name.Equals("mHEP_HotTub", StringComparison.OrdinalIgnoreCase))
                                AddHotTubEntry(obj, lifetime);
                        }
                        if (category == 1 || category == 3) obj.AddComponent<FloorSurface>();
                        if (name.StartsWith("F_Grass_", StringComparison.Ordinal) || name.StartsWith("Plant_Bush", StringComparison.Ordinal)
                            || name.StartsWith("GrassBig", StringComparison.Ordinal) || name.StartsWith("SpurgeGrass", StringComparison.Ordinal))
                        {
                            // Shared constants keep the grass in static batches.
                            foreach (var vegetation in materials)
                                if (vegetation != null) vegetation.SetFloat("_PQWind", 10f);
                        }
                        bool lightSwitch = category == 6 && name.StartsWith("SourceSkin_Switch_mesh_", StringComparison.Ordinal)
                            && Mathf.Abs(pivot.x) < 10f && Mathf.Abs(pivot.z) < 7f && pivot.y > 0f;
                        bool television = name == "Computer" || name == "Washer" || name == "MicrowavePanel_Mechanism"
                            || category == 6 && (name.Equals("Screen", StringComparison.OrdinalIgnoreCase)
                            || name.Equals("TV", StringComparison.OrdinalIgnoreCase)
                            || name.Equals("TV (1)", StringComparison.OrdinalIgnoreCase)
                            || name.Equals("TV_Hanging", StringComparison.OrdinalIgnoreCase)
                            || name.Equals("TV_masterbedroomfallback", StringComparison.OrdinalIgnoreCase));
                        if (lightSwitch || television)
                            obj.AddComponent<WorldControl>().Initialize(lightSwitch, renderer, mesh);
                        if (door && bounds.SqrDistance(Vector3.zero) < 0.25f)
                        {
                            var hinge = obj.AddComponent<DoorHinge>();
                            if (name.EndsWith("_R", StringComparison.OrdinalIgnoreCase)) hinge.SetDirection(-1f);
                        }
                        if (diningDoor)
                        {
                            var hinge = obj.AddComponent<DoorHinge>();
                            hinge.SetDirection(name.EndsWith("_L", StringComparison.Ordinal) ? 1f : -1f);
                        }
                        if (diningDrawer)
                            obj.AddComponent<DoorHinge>().SetSlide(Vector3.forward * 0.38f);
                        if (sourceDrawer)
                            obj.AddComponent<DoorHinge>().SetSlide(name.StartsWith("OpenableBedside_", StringComparison.Ordinal)
                                ? Vector3.right * 0.25f : Vector3.left * 0.38f);
                        if (sourceDoor || fridgeLower || applianceDoor)
                        {
                            var hinge = obj.AddComponent<DoorHinge>();
                            bool positive = name.EndsWith("_Pos", StringComparison.Ordinal) ||
                                name.StartsWith("SourceKitchenDoor_L_", StringComparison.Ordinal);
                            hinge.SetDirection(positive ? 1f : -1f);
                        }
                        if (fridgePanel || cabinetPanel)
                        {
                            // These source panels have a hinge pivot and are closed by the rotations above.
                            var hinge = obj.AddComponent<DoorHinge>();
                            bool left = cabinetPanel && name.IndexOf("_L_", StringComparison.OrdinalIgnoreCase) >= 0;
                            hinge.SetClosedRotation(fridgePanel ? 108f : left ? -90f : 90f);
                            hinge.SetDirection(left ? 1f : -1f);
                        }
                    }
                }
                if (frontDoorObject != null && frontFrame.HasValue)
                {
                    CloseFrontDoor(frontDoorObject, frontFrame.Value);
                    if (frontDoorGlass != null)
                    {
                        // The exported glass vertices are in source scene coordinates.
                        // Apply the same pivot, scale and rotation as the door panel.
                        frontDoorGlass.transform.SetParent(frontDoorObject.transform, false);
                        frontDoorGlass.transform.localPosition = -frontDoorSourcePivot;
                        frontDoorGlass.transform.localRotation = Quaternion.identity;
                        frontDoorGlass.transform.localScale = Vector3.one;
                    }
                    else Debug.LogWarning("PartyQuest: source entry glass is missing.");
                }
                if (slideFrame.HasValue && slideLeft != null && slideRight != null)
                {
                    var frame = slideFrame.Value;
                    ConfigureSlider(root.transform, slideLeft, glassLeft, frame.center.x - frame.size.x * 0.25f,
                        frame.center.z - 0.03f, Vector3.right * 1.1f);
                    ConfigureSlider(root.transform, slideRight, glassRight, frame.center.x + frame.size.x * 0.25f,
                        frame.center.z + 0.03f, Vector3.left * 1.1f);
                }
                if (Application.isPlaying)
                {
                    var fire = new GameObject("Fireplace flame");
                    fire.transform.SetParent(root.transform, false);
                    fire.AddComponent<FireVisual>().Initialize(new Vector3(-7.42f, 0.43f, -3.89f), 0.86f, 0.57f, 90f);
                    var pit = new GameObject("Fire pit flame");
                    pit.transform.SetParent(root.transform, false);
                    pit.AddComponent<FireVisual>().Initialize(new Vector3(-8.39f, 0.38f, -11.79f), 0.65f, 0.40f, 0f);
                }
                AttachPickupSurfaces(pickupAttachments, pickupRoots);
                AttachDrawerContents(root.transform, drawerProps);
                if (combineStatic)
                {
                    try { StaticBatchingUtility.Combine(staticRoot); }
                    catch (Exception e) { Debug.LogWarning("Static batching unavailable: " + e.Message); }
                }
                Resources.UnloadAsset(asset);
                Physics.SyncTransforms();
                // Start in the living room shown in the scene preview.
                spawn = FindSpawn(new Vector3(5f, 0f, 1f));
                var direction = Vector3.ProjectOnPlane(new Vector3(7.5f, 0f, 2.5f) - spawn, Vector3.up);
                if (direction.sqrMagnitude > 0.01f) facing = Quaternion.LookRotation(direction.normalized);
                Debug.Log("Loaded textured local house environment.");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError("Local house could not be loaded: " + e);
                SceneAppearance.DestroyResource(root);
                appearance?.Dispose();
                return false;
            }
        }

#if UNITY_EDITOR
        public static void ReleasePreviewResources(Transform root)
        {
            foreach (var lifetime in root.GetComponentsInChildren<SceneAppearanceLifetime>(true))
                lifetime.Release();
        }
#endif

        private static void AddShellCollision(GameObject shell, Mesh mesh, SceneAppearanceLifetime lifetime)
        {
            // MeshCollider triangles are one-sided. Keep both faces solid so the
            // player cannot leave through the shell from either direction.
            shell.AddComponent<MeshCollider>().sharedMesh = mesh;
            var triangles = mesh.triangles;
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int swap = triangles[i + 1];
                triangles[i + 1] = triangles[i + 2];
                triangles[i + 2] = swap;
            }
            var innerMesh = new Mesh { name = "House shell interior collision" };
            innerMesh.vertices = mesh.vertices;
            innerMesh.triangles = triangles;
            innerMesh.RecalculateBounds();
            lifetime.meshes.Add(innerMesh);
            var inner = new GameObject("House shell interior collision");
            inner.transform.SetParent(shell.transform, false);
            inner.AddComponent<MeshCollider>().sharedMesh = innerMesh;
        }

        private static void AddGazeboEntry(GameObject gazebo, Bounds bounds, SceneAppearanceLifetime lifetime)
        {
            // The open side faces the garden path. The other edges have railings.
            // Bridge the deck's stepped lip for the character controller.
            float back = bounds.min.z + 0.8f, front = bounds.max.z - 1.8f;
            float edge = bounds.min.x;
            var rampMesh = new Mesh { name = "Gazebo entrance slope" };
            rampMesh.vertices = new[] {
                new Vector3(edge - 0.6f, -0.02f, back), new Vector3(edge - 0.6f, -0.02f, front),
                new Vector3(edge + 0.35f, 0.305f, front), new Vector3(edge + 0.35f, 0.305f, back)
            };
            rampMesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            rampMesh.RecalculateBounds();
            lifetime.meshes.Add(rampMesh);
            var ramp = new GameObject("Gazebo entrance collision");
            ramp.transform.SetParent(gazebo.transform, false);
            ramp.AddComponent<MeshCollider>().sharedMesh = rampMesh;
            ramp.AddComponent<FloorSurface>();
        }

        private static void AddHotTubEntry(GameObject tub, SceneAppearanceLifetime lifetime)
        {
            // Bridge the original three risers for the character controller.
            var mesh = new Mesh { name = "Hot tub entry collision" };
            mesh.vertices = new[] {
                new Vector3(1.25f, -0.02f, -13.9f), new Vector3(2.35f, -0.02f, -13.9f),
                new Vector3(2.35f, 1.18f, -15.42f), new Vector3(1.25f, 1.18f, -15.42f)
            };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateBounds();
            lifetime.meshes.Add(mesh);
            var entry = new GameObject("Hot tub entry collision");
            entry.transform.SetParent(tub.transform, false);
            entry.AddComponent<MeshCollider>().sharedMesh = mesh;
            entry.AddComponent<FloorSurface>();
        }

        private static void CloseFrontDoor(GameObject door, Bounds frame)
        {
            var mesh = door.GetComponent<MeshFilter>().sharedMesh;
            var pivot = door.transform.localPosition;
            var size = mesh.bounds.size;
            bool sourceX = size.x >= size.z;
            float sourceSign = Mathf.Sign(sourceX ? mesh.bounds.center.x : mesh.bounds.center.z);
            var current = (sourceX ? Vector3.right : Vector3.forward) * sourceSign;
            bool alongX = frame.size.x >= frame.size.z;
            float min = alongX ? frame.min.x : frame.min.z;
            float max = alongX ? frame.max.x : frame.max.z;
            float coordinate = alongX ? pivot.x : pivot.z;
            bool fromMin = Mathf.Abs(coordinate - min) <= Mathf.Abs(coordinate - max);
            var desired = (alongX ? Vector3.right : Vector3.forward) * (fromMin ? 1f : -1f);
            float yaw = Vector3.SignedAngle(current, desired, Vector3.up);
            float width = max - min - 0.20f;
            var scale = Vector3.one;
            if (sourceX) scale.x = width / Mathf.Max(size.x, 0.01f);
            else scale.z = width / Mathf.Max(size.z, 0.01f);
            scale.y = (frame.size.y - 0.18f) / Mathf.Max(size.y, 0.01f);
            // Align the transformed panel bounds to the opening. The source
            // hinge pivot is offset from the panel edge on some editions.
            var rotation = Quaternion.Euler(0, yaw, 0);
            var oriented = new Bounds();
            for (int i = 0; i < 8; i++)
            {
                var corner = mesh.bounds.center + Vector3.Scale(mesh.bounds.extents,
                    new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                corner = rotation * Vector3.Scale(corner, scale);
                if (i == 0) oriented = new Bounds(corner, Vector3.zero);
                else oriented.Encapsulate(corner);
            }
            var closedPivot = frame.center - oriented.center;
            closedPivot.y = frame.min.y + 0.01f - oriented.min.y;
            door.transform.localScale = scale;
            door.transform.localPosition = closedPivot;
            var hinge = door.GetComponent<DoorHinge>() ?? door.AddComponent<DoorHinge>();
            hinge.SetClosedRotation(yaw);
            hinge.SetDirection(-1f);
        }

        private static void AttachDrawerContents(Transform root, List<GameObject> props)
        {
            var drawers = root.GetComponentsInChildren<DoorHinge>(true);
            var items = root.GetComponentsInChildren<Grabbable>(true);
            foreach (var item in items)
            {
                DoorHinge best = null;
                float distance = float.MaxValue;
                foreach (var drawer in drawers)
                {
                    if (drawer.ContainsItem(item.transform.position, out float d) && d < distance)
                    {
                        best = drawer;
                        distance = d;
                    }
                }
                if (best != null) item.AttachTo(best.transform);
            }
            foreach (var prop in props)
            {
                var filter = prop.GetComponent<MeshFilter>();
                if (filter == null) continue;
                Vector3 center = prop.transform.TransformPoint(filter.sharedMesh.bounds.center);
                DoorHinge best = null;
                float distance = float.MaxValue;
                foreach (var drawer in drawers)
                    if (drawer.ContainsItem(center, out float d) && d < distance)
                    {
                        best = drawer;
                        distance = d;
                    }
                if (best != null) prop.transform.SetParent(best.transform, true);
            }
        }

        private static void ConfigureSlider(Transform parent, GameObject panel, GameObject glass, float centerX, float centerZ, Vector3 opening)
        {
            var center = panel.GetComponent<MeshFilter>().sharedMesh.bounds.center;
            var group = new GameObject("Sliding door");
            group.transform.SetParent(parent, false);
            panel.transform.SetParent(group.transform, true);
            if (glass != null) glass.transform.SetParent(group.transform, true);
            group.transform.localPosition = new Vector3(centerX - center.x, 0, centerZ - center.z);
            group.AddComponent<DoorHinge>().SetSlide(opening);
        }

        private static Vector3 ReadVector(BinaryReader reader)
        {
            return new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        }

        private static bool FurnitureNeedsCollision(string name)
        {
            name = name.ToLowerInvariant();
            return name == "bodyexternal" || name.Contains("sofa") || name.Contains("couch") || name.Contains("chair") ||
                name.Contains("bed") || name.Contains("desk") || name.Contains("table") ||
                name.Contains("cabinet") || name.Contains("drawer") || name.Contains("shelf") || name.Contains("fridge") ||
                name.Contains("counter") || name.Contains("dresser") || name.Contains("sink") ||
                name.Contains("armchair") || name.Contains("kitchen") || name.Contains("bathtub") || name.Contains("toilet");
        }

        private static bool IsMicrowavePart(string name)
        {
            switch (name.ToLowerInvariant())
            {
                case "bodyexternal":
                case "doorexternal":
                case "doorinside":
                case "glass":
                case "mechanism":
                case "hinges":
                case "topbutton":
                case "bottombutton":
                case "turntable":
                    return true;
                default: return false;
            }
        }

        private static bool IsKnifeBlockPart(string name)
        {
            switch (name.ToLowerInvariant())
            {
                case "block_lp":
                case "knife_lp":
                case "knife1_lp":
                case "knife2_lp":
                    return true;
                default: return false;
            }
        }

        private static bool IsUpperKitchenContent(string name, Bounds bounds)
        {
            var p = bounds.center;
            if (p.x < 1.45f || p.x > 2.8f || p.y < 1.8f || p.y > 2.8f ||
                p.z < -4.5f || p.z > -3.7f) return false;
            name = name.ToLowerInvariant();
            return name.StartsWith("plate") || name.StartsWith("canned05food") ||
                name.StartsWith("bottle01condiment");
        }

        private static bool IsLooseCounterFruit(string name, Bounds bounds)
        {
            var p = bounds.center;
            if (p.x < 2.2f || p.x > 2.45f || p.y < 1.19f || p.y > 1.3f ||
                p.z < -4.4f || p.z > -4.1f) return false;
            return name.StartsWith("Pear_prefab", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("Banana_prefab", StringComparison.OrdinalIgnoreCase);
        }

        private static readonly string[] PortableItems =
        {
            "fridgefood_", "cup", "plate", "apple_prefab", "pear_prefab", "banana_prefab",
            "canned", "cereal", "coffee01container", "bottle0", "diningbottle_", "peanutbutter",
            "jelly", "banningsoda", "cracker", "pastries", "hamburger", "lp_pizza", "pot",
            "container01salt", "book", "dvd", "notebook", "pencil", "pen", "marker", "ruler",
            "calculator", "credit card", "remote", "keyboard", "laptopclosed", "mp3dock",
            "headphones", "vase", "photoframe", "candlebig", "candlesmall", "candle_holder",
            "shampoo", "toothbrush", "toothpaste", "soap_", "balsam_", "toiletpaper",
            "props_preBathroom_".ToLowerInvariant(), "shp_pre_", "towel", "pillow",
            "soderhamn_pillows", "folded clothes", "clothesbasket", "sneakers", "blouse",
            "peluches_", "cuttingboard", "scissors", "boxsmall", "boxmid", "boxbig", "box002",
            "garagebox", "trashbag", "stickers", "magnet", "guitaracoustic", "lp_canvas_",
            "computer", "printer", "turntable", "plant", "sack01container", "box",
            "lp_flamingo", "picture01_", "picture02_", "picturesetc", "owlpic", "birchpic"
        };
        private static readonly string[] PortableFurniture =
        {
            "diningfrankchair", "alu_chair", "chairleather_", "officechair", "lawnchair",
            "porch_stool", "poufsmall", "armchair", "coffeetable", "porch_table"
        };

        private static bool IsPickupAttachment(string name)
        {
            return name.StartsWith("GarageBoxCap", StringComparison.OrdinalIgnoreCase) ||
                (name.StartsWith("DiningBottle_", StringComparison.OrdinalIgnoreCase) &&
                (name.EndsWith("_Liquid", StringComparison.OrdinalIgnoreCase) ||
                 name.EndsWith("_inside", StringComparison.OrdinalIgnoreCase)));
        }

        public static bool CanPickUp(string name, Bounds bounds)
        {
            if (string.IsNullOrEmpty(name) || IsPickupAttachment(name)) return false;
            string lower = name.ToLowerInvariant();
            float size = bounds.size.magnitude;
            if (size < 0.008f) return false;
            foreach (string prefix in PortableItems)
                if (lower.StartsWith(prefix, StringComparison.Ordinal) && size <= 1.5f) return true;
            foreach (string prefix in PortableFurniture)
                if (lower.StartsWith(prefix, StringComparison.Ordinal) && size <= 2.6f) return true;
            return false;
        }

        private static void AttachPickupSurfaces(List<GameObject> surfaces, List<GameObject> roots)
        {
            foreach (var surface in surfaces)
            {
                string name = surface.name;
                int suffix = name.LastIndexOf('_');
                bool boxCap = name.StartsWith("GarageBoxCap", StringComparison.OrdinalIgnoreCase);
                if (!boxCap && suffix <= 0) continue;
                string parentName = boxCap ? "GarageBox" + name.Substring("GarageBoxCap".Length)
                    : name.Substring(0, suffix);
                GameObject best = null;
                float distance = float.MaxValue;
                var renderer = surface.GetComponent<Renderer>();
                foreach (var candidate in roots)
                {
                    if (!candidate.name.Equals(parentName, StringComparison.OrdinalIgnoreCase)) continue;
                    float d = (candidate.transform.position - renderer.bounds.center).sqrMagnitude;
                    if (d < distance) { best = candidate; distance = d; }
                }
                if (best != null && distance < (boxCap ? 1f : 0.25f))
                    surface.transform.SetParent(best.transform, true);
            }
        }

        private static Vector3 FindSpawn(Vector3 preferred)
        {
            var candidates = new System.Collections.Generic.List<Vector3> { preferred };
            for (int x = -10; x <= 10; x++)
                for (int z = -7; z <= 7; z++)
                    candidates.Add(new Vector3(x * 0.75f, 0, z * 0.75f));
            candidates.Sort((a, b) =>
                Vector3.SqrMagnitude(Vector3.ProjectOnPlane(a - preferred, Vector3.up))
                .CompareTo(Vector3.SqrMagnitude(Vector3.ProjectOnPlane(b - preferred, Vector3.up))));
            foreach (var candidate in candidates)
            {
                var origin = new Vector3(candidate.x, 2.8f, candidate.z);
                var hits = Physics.RaycastAll(origin, Vector3.down, 5f, ~0, QueryTriggerInteraction.Ignore);
                foreach (var hit in hits)
                {
                    if (hit.collider.GetComponent<FloorSurface>() == null || hit.point.y < -0.7f || hit.point.y > 1f)
                        continue;
                    var p = hit.point + Vector3.up * 0.04f;
                    if (!Physics.CheckCapsule(p + Vector3.up * 0.30f, p + Vector3.up * 1.50f,
                            0.20f, ~0, QueryTriggerInteraction.Ignore))
                        return p;
                }
            }
            return new Vector3(-3, 0.5f, -2);
        }
    }
}
