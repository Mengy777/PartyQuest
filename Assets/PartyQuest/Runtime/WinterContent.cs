using System;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace PartyQuest
{
    public static class WinterContent
    {
        private const string MapPath = "PartyQuestMap/winter";

        public static bool IsAvailable
        {
            get
            {
                var asset = Resources.Load<TextAsset>(MapPath);
                if (asset == null) return false;
                Resources.UnloadAsset(asset);
                return true;
            }
        }

        public static bool Apply(Transform environment)
        {
            var asset = Resources.Load<TextAsset>(MapPath);
            if (asset == null || environment == null) return false;
            var root = new GameObject("Winter environment");
            root.transform.SetParent(environment, false);
            SceneAppearance appearance = null;
            try
            {
                appearance = new SceneAppearance("PartyQuestMap/SceneWinter/materials");
                var lifetime = root.AddComponent<SceneAppearanceLifetime>();
                lifetime.appearance = appearance;
                using (var reader = new BinaryReader(new MemoryStream(asset.bytes), Encoding.UTF8))
                {
                    if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "PQM3")
                        throw new InvalidDataException("Invalid winter scene.");
                    uint count = reader.ReadUInt32();
                    if (count == 0 || count > 20000) throw new InvalidDataException("Invalid winter object count.");
                    for (uint i = 0; i < count; i++)
                    {
                        string name = Encoding.UTF8.GetString(reader.ReadBytes(reader.ReadUInt16()));
                        int category = reader.ReadByte();
                        bool normalsPresent = reader.ReadByte() != 0;
                        ReadVector(reader);
                        int light = reader.ReadInt16();
                        uint vertexCount = reader.ReadUInt32();
                        int subCount = reader.ReadUInt16();
                        if (category != 7 || !normalsPresent || light != -1 ||
                            vertexCount == 0 || vertexCount > 5000000 || subCount != 1)
                            throw new InvalidDataException("Invalid winter mesh: " + name);
                        var vertices = new Vector3[(int)vertexCount];
                        var normals = new Vector3[(int)vertexCount];
                        var uv = new Vector2[(int)vertexCount];
                        for (int v = 0; v < vertices.Length; v++)
                        {
                            vertices[v] = ReadVector(reader);
                            normals[v] = ReadVector(reader);
                            uv[v] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                            reader.ReadSingle();
                            reader.ReadSingle();
                        }
                        int material = checked((int)reader.ReadUInt32());
                        uint indexCount = reader.ReadUInt32();
                        if (indexCount == 0 || indexCount > 15000000 || indexCount % 3 != 0)
                            throw new InvalidDataException("Invalid winter triangles: " + name);
                        var indices = new int[(int)indexCount];
                        for (int t = 0; t < indices.Length; t++)
                        {
                            uint index = reader.ReadUInt32();
                            if (index >= vertexCount) throw new InvalidDataException("Invalid winter index.");
                            indices[t] = (int)index;
                        }
                        var mesh = new Mesh { name = name };
                        lifetime.meshes.Add(mesh);
                        if (vertices.Length > 65535) mesh.indexFormat = IndexFormat.UInt32;
                        mesh.vertices = vertices;
                        mesh.normals = normals;
                        mesh.uv = uv;
                        mesh.SetTriangles(indices, 0);
                        mesh.RecalculateTangents();
                        var obj = new GameObject(name);
                        obj.transform.SetParent(root.transform, false);
                        obj.AddComponent<MeshFilter>().sharedMesh = mesh;
                        var renderer = obj.AddComponent<MeshRenderer>();
                        renderer.sharedMaterial = appearance.Get(material, -1, false);
                        if (name.EndsWith(" Shrubs", StringComparison.Ordinal) ||
                            name.EndsWith(" Balls", StringComparison.Ordinal))
                        {
                            var properties = new MaterialPropertyBlock();
                            bool foliage = name.EndsWith(" Shrubs", StringComparison.Ordinal);
                            properties.SetFloat("_SurfaceExposure", foliage ? 2.4f : 1.6f);
                            if (foliage) properties.SetVector("_SurfaceTint", new Vector4(0.95f, 1.25f, 0.85f, 1f));
                            renderer.SetPropertyBlock(properties);
                        }
                    }
                }
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError("PartyQuest winter scene could not be loaded: " + e);
                UnityEngine.Object.Destroy(root);
                appearance?.Dispose();
                return false;
            }
            finally { Resources.UnloadAsset(asset); }
        }

        private static Vector3 ReadVector(BinaryReader reader)
        {
            return new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        }
    }
}
