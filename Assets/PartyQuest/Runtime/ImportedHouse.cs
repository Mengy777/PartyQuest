using System;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace PartyQuest
{
    // Loads locally exported static architecture. The licensed data is never committed.
    public static class ImportedHouse
    {
        private const string ResourcePath = "PartyQuestMap/house";

        public static bool TryCreate(Transform parent, out Vector3 spawn, out Quaternion facing)
        {
            spawn = Vector3.zero;
            facing = Quaternion.identity;
            var asset = Resources.Load<TextAsset>(ResourcePath);
            if (asset == null) return false;
            var root = new GameObject("House Party architecture");
            root.transform.SetParent(parent, false);
            Material[] materials = null;
            try
            {
                var primitive = GameObject.CreatePrimitive(PrimitiveType.Cube);
                var baseMaterial = primitive.GetComponent<Renderer>().sharedMaterial;
                primitive.SetActive(false);
                UnityEngine.Object.Destroy(primitive);
                materials = new Material[12];
                Vector3? frontDoor = null;

                using (var reader = new BinaryReader(new MemoryStream(asset.bytes), Encoding.UTF8))
                {
                    if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "PQM2")
                        throw new InvalidDataException("Unsupported house data format.");
                    uint count = reader.ReadUInt32();
                    if (count == 0 || count > 10000) throw new InvalidDataException("Invalid object count.");
                    for (uint item = 0; item < count; item++)
                    {
                        int nameLength = reader.ReadUInt16();
                        string name = Encoding.UTF8.GetString(reader.ReadBytes(nameLength));
                        int category = reader.ReadByte();
                        bool hasNormals = reader.ReadByte() != 0;
                        var color = new Color(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                        var pivot = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                        uint vertexCount = reader.ReadUInt32();
                        uint indexCount = reader.ReadUInt32();
                        if (category >= 7 || vertexCount == 0 || vertexCount > 5000000 ||
                            indexCount == 0 || indexCount > 15000000 || indexCount % 3 != 0)
                            throw new InvalidDataException("Invalid mesh data.");

                        bool isDoor = category == 5 &&
                            (name.Equals("FrontDoor_Door", StringComparison.OrdinalIgnoreCase) ||
                             name.Equals("Door", StringComparison.OrdinalIgnoreCase) ||
                             name.StartsWith("LP_Kitchen_", StringComparison.OrdinalIgnoreCase));
                        var vertices = new Vector3[(int)vertexCount];
                        var normals = new Vector3[(int)vertexCount];
                        var uv = new Vector2[(int)vertexCount];
                        for (int i = 0; i < vertices.Length; i++)
                        {
                            vertices[i] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                            normals[i] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                            uv[i] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                        }
                        var indices = new int[(int)indexCount];
                        for (int i = 0; i < indices.Length; i++)
                        {
                            uint value = reader.ReadUInt32();
                            if (value >= vertexCount) throw new InvalidDataException("Invalid triangle index.");
                            indices[i] = (int)value;
                        }

                        var bounds = new Bounds(vertices[0], Vector3.zero);
                        foreach (var v in vertices) bounds.Encapsulate(v);
                        // A pivot outside the door is unsuitable for rotation.
                        isDoor = isDoor && bounds.SqrDistance(pivot) < 0.25f;
                        if (isDoor)
                            for (int i = 0; i < vertices.Length; i++) vertices[i] -= pivot;

                        var obj = new GameObject(name);
                        obj.transform.SetParent(root.transform, false);
                        if (isDoor) obj.transform.localPosition = pivot;
                        var mesh = new Mesh { name = name };
                        if (vertices.Length > 65535) mesh.indexFormat = IndexFormat.UInt32;
                        mesh.vertices = vertices;
                        if (hasNormals) mesh.normals = normals;
                        mesh.uv = uv;
                        mesh.triangles = indices;
                        if (!hasNormals) mesh.RecalculateNormals();
                        mesh.RecalculateBounds();
                        obj.AddComponent<MeshFilter>().sharedMesh = mesh;
                        var renderer = obj.AddComponent<MeshRenderer>();
                        int materialIndex = category == 6 ? FurnitureMaterial(name) : category;
                        if (materials[materialIndex] == null)
                        {
                            if (category == 6) color = FurnitureColor(materialIndex);
                            materials[materialIndex] = new Material(baseMaterial) { color = color };
                            if (materials[materialIndex].HasProperty("_Glossiness"))
                                materials[materialIndex].SetFloat("_Glossiness", category == 4 ? 0.65f : 0.18f);
                        }
                        renderer.sharedMaterial = materials[materialIndex];

                        if (category == 6 && !name.Equals("KitchenSetCombined", StringComparison.OrdinalIgnoreCase))
                        {
                            if (FurnitureNeedsCollision(name))
                            {
                                var collider = obj.AddComponent<BoxCollider>();
                                collider.center = mesh.bounds.center;
                                collider.size = mesh.bounds.size;
                            }
                        }
                        else
                        {
                            var collider = obj.AddComponent<MeshCollider>();
                            collider.sharedMesh = mesh;
                        }
                        if (category == 1 || category == 3) obj.AddComponent<FloorSurface>();
                        if (isDoor)
                        {
                            var hinge = obj.AddComponent<DoorHinge>();
                            if (name.EndsWith("_R", StringComparison.OrdinalIgnoreCase)) hinge.SetDirection(-1f);
                        }
                        if (name.Equals("FrontDoor_Door", StringComparison.OrdinalIgnoreCase))
                            frontDoor = bounds.center;
                    }
                }
                Physics.SyncTransforms();
                spawn = FindSpawn(frontDoor ?? new Vector3(-3, 0, -2));
                var direction = Vector3.ProjectOnPlane(-spawn, Vector3.up);
                if (direction.sqrMagnitude > 0.01f) facing = Quaternion.LookRotation(direction.normalized);
                Debug.Log("Loaded local house architecture.");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError("Local house could not be loaded: " + e.Message);
                UnityEngine.Object.Destroy(root);
                if (materials != null)
                    foreach (var material in materials) if (material != null) UnityEngine.Object.Destroy(material);
                return false;
            }
        }

        private static int FurnitureMaterial(string name)
        {
            name = name.ToLowerInvariant();
            if (name.Contains("fridge") || name.Contains("tv")) return 7;
            if (name.Contains("sofa") || name.Contains("couch") || name.Contains("bed") || name.Contains("chair") || name.Contains("armchair")) return 8;
            if (name.Contains("carpet") || name.Contains("curtain")) return 9;
            if (name.Contains("plant")) return 10;
            return 11;
        }

        private static bool FurnitureNeedsCollision(string name)
        {
            name = name.ToLowerInvariant();
            return name.Contains("sofa") || name.Contains("couch") || name.Contains("chair") ||
                name.Contains("bed") || name.Contains("desk") || name.Contains("table") ||
                name.Contains("cabinet") || name.Contains("shelf") || name.Contains("fridge") ||
                name.Contains("counter") || name.Contains("dresser") || name.Contains("sink") ||
                name.Contains("armchair") || name.Contains("kitchen");
        }

        private static Color FurnitureColor(int index)
        {
            switch (index)
            {
                case 7: return new Color(0.72f, 0.73f, 0.71f);
                case 8: return new Color(0.32f, 0.47f, 0.46f);
                case 9: return new Color(0.57f, 0.39f, 0.30f);
                case 10: return new Color(0.29f, 0.46f, 0.25f);
                default: return new Color(0.48f, 0.32f, 0.21f);
            }
        }

        private static Vector3 FindSpawn(Vector3 entrance)
        {
            var inward = Vector3.ProjectOnPlane(-entrance, Vector3.up).normalized;
            var preferred = entrance + inward * 1.6f;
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
