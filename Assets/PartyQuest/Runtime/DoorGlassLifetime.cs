using UnityEngine;

namespace PartyQuest
{
    internal sealed class DoorGlassLifetime : MonoBehaviour
    {
        private Mesh mesh;
        private Material material;
        public void Initialize(Mesh m, Material mat) { mesh = m; material = mat; }
        private void OnDestroy()
        {
            if (mesh != null) Destroy(mesh);
            if (material != null) Destroy(material);
        }
    }
}
