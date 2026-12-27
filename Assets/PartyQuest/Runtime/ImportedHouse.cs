using System;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace PartyQuest
{
    public static class ImportedHouse
    {
        private const string ResourcePath = "PartyQuestMap/house";

        public static bool TryCreate(Transform parent, out Vector3 spawn, out Quaternion facing)
        {
            spawn = Vector3.zero;
            facing = Quaternion.identity;
            var asset = Resources.Load<TextAsset>(ResourcePath);
            if (asset == null) return false;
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
                Vector3? frontDoor = null;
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
                        bool door = category == 5 &&
                            (name.Equals("FrontDoor_Door", StringComparison.OrdinalIgnoreCase) ||
                             name.Equals("Door", StringComparison.OrdinalIgnoreCase) ||
                             name.StartsWith("LP_Kitchen_", StringComparison.OrdinalIgnoreCase));
                        var vertices = new Vector3[(int)vertexCount];
                        var normals = new Vector3[(int)vertexCount];
                        var uv = new Vector2[(int)vertexCount];
                        var uv2 = new Vector2[(int)vertexCount];
                        var bounds = new Bounds();
                        for (int i = 0; i < vertices.Length; i++)
                        {
                            var v = ReadVector(reader);
                            if (door) v -= pivot;
                            vertices[i] = v;
                            normals[i] = ReadVector(reader);
                            uv[i] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                            uv2[i] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                            if (i == 0) bounds = new Bounds(v, Vector3.zero);
                            else bounds.Encapsulate(v);
                        }
                        var mesh = new Mesh { name = name };
                        lifetime.meshes.Add(mesh);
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
                            materials[s] = appearance.Get(material, light);
                        }
                        if (!hasNormals) mesh.RecalculateNormals();
                        mesh.RecalculateTangents();
                        mesh.RecalculateBounds();
                        var obj = new GameObject(name);
                        obj.transform.SetParent(door ? root.transform : staticRoot.transform, false);
                        if (door) obj.transform.localPosition = pivot;
                        obj.AddComponent<MeshFilter>().sharedMesh = mesh;
                        obj.AddComponent<MeshRenderer>().sharedMaterials = materials;

                        if (category == 6)
                        {
                            if (FurnitureNeedsCollision(name))
                            {
                                var collider = obj.AddComponent<BoxCollider>();
                                collider.center = mesh.bounds.center;
                                collider.size = mesh.bounds.size;
                            }
                        }
                        else if (category != 7)
                        {
                            var collider = obj.AddComponent<MeshCollider>();
                            collider.sharedMesh = mesh;
                        }
                        if (category == 1 || category == 3) obj.AddComponent<FloorSurface>();
                        if (door && bounds.SqrDistance(Vector3.zero) < 0.25f)
                        {
                            var hinge = obj.AddComponent<DoorHinge>();
                            if (name.EndsWith("_R", StringComparison.OrdinalIgnoreCase)) hinge.SetDirection(-1f);
                        }
                        if (name.Equals("FrontDoor_Door", StringComparison.OrdinalIgnoreCase))
                            frontDoor = bounds.center + pivot;
                    }
                }
                try { StaticBatchingUtility.Combine(staticRoot); }
                catch (Exception e) { Debug.LogWarning("Static batching unavailable: " + e.Message); }
                Resources.UnloadAsset(asset);
                Physics.SyncTransforms();
                spawn = FindSpawn(frontDoor ?? new Vector3(-3, 0, -2));
                var direction = Vector3.ProjectOnPlane(-spawn, Vector3.up);
                if (direction.sqrMagnitude > 0.01f) facing = Quaternion.LookRotation(direction.normalized);
                Debug.Log("Loaded textured local house environment.");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError("Local house could not be loaded: " + e);
                UnityEngine.Object.Destroy(root);
                appearance?.Dispose();
                return false;
            }
        }

        private static Vector3 ReadVector(BinaryReader reader)
        {
            return new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        }

        private static bool FurnitureNeedsCollision(string name)
        {
            name = name.ToLowerInvariant();
            return name.Contains("sofa") || name.Contains("couch") || name.Contains("chair") ||
                name.Contains("bed") || name.Contains("desk") || name.Contains("table") ||
                name.Contains("cabinet") || name.Contains("shelf") || name.Contains("fridge") ||
                name.Contains("counter") || name.Contains("dresser") || name.Contains("sink") ||
                name.Contains("armchair") || name.Contains("kitchen") || name.Contains("bathtub") || name.Contains("toilet");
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
