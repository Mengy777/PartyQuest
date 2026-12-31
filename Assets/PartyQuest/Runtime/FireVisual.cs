using UnityEngine;
using UnityEngine.Rendering;

namespace PartyQuest
{
    public sealed class FireVisual : MonoBehaviour
    {
        private Mesh mesh;
        private Material material;

        public void Initialize(Vector3 center, float width, float height, float yaw)
        {
            var shader = Resources.Load<Shader>("PartyQuestFlame");
            if (shader == null) return;
            material = new Material(shader);
            mesh = new Mesh { name = "Flame surface" };
            mesh.vertices = new[] { new Vector3(-0.5f, 0, 0), new Vector3(0.5f, 0, 0),
                new Vector3(-0.5f, 1, 0), new Vector3(0.5f, 1, 0) };
            mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one };
            mesh.triangles = new[] { 0, 2, 1, 1, 2, 3 };
            mesh.RecalculateBounds();
            for (int i = -1; i <= 1; i++)
            {
                var part = new GameObject("Flame");
                part.transform.SetParent(transform, false);
                part.transform.position = center;
                part.transform.rotation = Quaternion.Euler(0, yaw + i * 32f, 0);
                part.transform.localScale = new Vector3(width, height * (1f - Mathf.Abs(i) * 0.12f), 1);
                part.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = part.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }
        }
        private void OnDestroy()
        {
            if (mesh != null) Destroy(mesh);
            if (material != null) Destroy(material);
        }
    }
}
