using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PartyQuest
{
    internal static class SceneCollision
    {
        public static void Add(GameObject target, Mesh visual, Material[] materials, int category,
            SceneAppearanceLifetime lifetime, bool twoSided)
        {
            bool walkable = category == 1 || category == 3;
            bool filter = false;
            if (category == 6)
                foreach (var material in materials)
                    if (material != null && material.renderQueue >= 3000 && material.HasProperty("_Color") &&
                        material.GetColor("_Color").a < 0.05f) filter = true;
            if (!walkable && !filter && !twoSided)
            {
                target.AddComponent<MeshCollider>().sharedMesh = visual;
                return;
            }
            var vertices = visual.vertices;
            var triangles = new List<int>();
            for (int sub = 0; sub < visual.subMeshCount; sub++)
            {
                var material = materials[sub];
                // Fully transparent source surfaces are not physical barriers.
                if (category == 6 && material != null && material.renderQueue >= 3000 &&
                    material.HasProperty("_Color") && material.GetColor("_Color").a < 0.05f) continue;
                var indices = visual.GetTriangles(sub);
                for (int i = 0; i < indices.Length; i += 3)
                {
                    int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                    var normal = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
                    if (normal.sqrMagnitude < 1e-12f) continue;
                    // Some imported floor and stair triangles face down. Give the
                    // walking surface an upward face for the character controller.
                    if (walkable && normal.y < -normal.magnitude * 0.5f)
                    {
                        int swap = b; b = c; c = swap;
                    }
                    triangles.Add(a); triangles.Add(b); triangles.Add(c);
                }
            }
            if (triangles.Count == 0) return;
            Mesh collision = visual;
            if (walkable || filter)
            {
                collision = new Mesh { name = visual.name + " collision" };
                if (vertices.Length > 65535) collision.indexFormat = IndexFormat.UInt32;
                collision.vertices = vertices;
                collision.SetTriangles(triangles, 0);
                collision.RecalculateBounds();
                lifetime.meshes.Add(collision);
            }
            target.AddComponent<MeshCollider>().sharedMesh = collision;
            if (!twoSided) return;

            // Separate reverse faces survive PhysX mesh cleaning.
            for (int i = 0; i < triangles.Count; i += 3)
            {
                int swap = triangles[i + 1]; triangles[i + 1] = triangles[i + 2]; triangles[i + 2] = swap;
            }
            var reverse = new Mesh { name = visual.name + " reverse collision" };
            if (vertices.Length > 65535) reverse.indexFormat = IndexFormat.UInt32;
            reverse.vertices = vertices;
            reverse.SetTriangles(triangles, 0);
            reverse.RecalculateBounds();
            lifetime.meshes.Add(reverse);
            var back = new GameObject("Reverse collision");
            back.transform.SetParent(target.transform, false);
            back.AddComponent<MeshCollider>().sharedMesh = reverse;
        }
    }
}
