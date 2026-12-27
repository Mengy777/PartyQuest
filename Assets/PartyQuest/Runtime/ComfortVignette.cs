using UnityEngine;
using UnityEngine.Rendering;

namespace PartyQuest
{
    public sealed class ComfortVignette : System.IDisposable
    {
        private GameObject surface;
        private Material material;
        private Mesh mesh;
        private float strength;

        public ComfortVignette(Transform camera)
        {
            var shader = Resources.Load<Shader>("PartyQuestComfortVignette");
            if (shader == null || !shader.isSupported) return;
            material = new Material(shader);
            mesh = new Mesh { name = "Comfort overlay" };
            mesh.vertices = new[] { new Vector3(-1, -1, 0), new Vector3(1, -1, 0),
                new Vector3(1, 1, 0), new Vector3(-1, 1, 0) };
            mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
            mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            mesh.RecalculateBounds();
            surface = new GameObject("Comfort vignette");
            surface.layer = 2;
            surface.transform.SetParent(camera, false);
            surface.transform.localPosition = new Vector3(0, 0, 0.12f);
            surface.transform.localScale = new Vector3(0.6f, 0.6f, 1);
            surface.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = surface.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            surface.SetActive(false);
        }

        public void Tick(float motion, bool enabled)
        {
            if (surface == null) return;
            float target = enabled ? Mathf.Clamp01(motion) * 0.78f : 0f;
            strength = Mathf.MoveTowards(strength, target, Time.deltaTime * 3f);
            surface.SetActive(strength > 0.005f);
            material.SetFloat("_Strength", strength);
        }

        public void Dispose()
        {
            if (surface != null) Object.Destroy(surface);
            if (material != null) Object.Destroy(material);
            if (mesh != null) Object.Destroy(mesh);
        }
    }
}
