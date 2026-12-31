using UnityEngine;

namespace PartyQuest
{
    public sealed class WorldControl : MonoBehaviour
    {
        internal string Key => name + "#" + transform.GetSiblingIndex();
        public bool IsLight { get; private set; }
        public bool IsOn { get; private set; } = true;
        public Renderer Surface { get; private set; }
        internal WorldLightZones Zones;
        internal WorldControl Screen;
        public Vector3 Center => Surface != null ? Surface.bounds.center : transform.position;

        public void Initialize(bool light, Renderer surface, Mesh mesh)
        {
            IsLight = light;
            Surface = surface;
            if (GetComponent<Collider>() == null)
            {
                var box = gameObject.AddComponent<BoxCollider>();
                box.center = mesh.bounds.center;
                box.size = Vector3.Max(mesh.bounds.size, Vector3.one * 0.025f);
            }
        }

        public void Toggle()
        {
            if (!IsLight && Screen != null && Screen != this) { Screen.Toggle(); return; }
            IsOn = !IsOn;
            if (IsLight) Zones?.Refresh();
            else if (Surface != null)
            {
                var block = new MaterialPropertyBlock();
                Surface.GetPropertyBlock(block);
                block.SetFloat("_PQScreenOn", IsOn ? 1f : 0f);
                Surface.SetPropertyBlock(block);
            }
            WorldAudio.Play(WorldAudio.Effect.Door, Center, 0.35f);
        }
    }

    // Baked lighting is dimmed in smoothly blended regions around the source switches.
    public sealed class WorldLightZones : MonoBehaviour
    {
        private const int Width = 48, Height = 18, Depth = 36;
        private static readonly int Active = Shader.PropertyToID("_PQZonesActive");
        private static readonly int Volume = Shader.PropertyToID("_PQZones");
        private readonly WorldControl[] lights = new WorldControl[32];
        private readonly int[] nearest = new int[Width * Height * Depth];
        private readonly int[] second = new int[Width * Height * Depth];
        private readonly float[] blend = new float[Width * Height * Depth];
        private readonly Color32[] pixels = new Color32[Width * Height * Depth];
        private int count;
        private Texture3D texture;

        public void Initialize(Transform root)
        {
            var controls = root.GetComponentsInChildren<WorldControl>(true);
            foreach (var c in controls)
            {
                c.Zones = this;
                if (c.IsLight && count < lights.Length) lights[count++] = c;
            }
            foreach (var c in controls)
            {
                if (c.IsLight || c.name.Equals("Screen", System.StringComparison.OrdinalIgnoreCase)) continue;
                float best = 2.25f;
                foreach (var candidate in controls)
                {
                    if (!candidate.name.Equals("Screen", System.StringComparison.OrdinalIgnoreCase)) continue;
                    float d = (candidate.Center - c.Center).sqrMagnitude;
                    if (d < best) { best = d; c.Screen = candidate; }
                }
            }
            if (count == 0 || !SystemInfo.supports3DTextures) return;
            var centers = new Vector3[count];
            for (int j = 0; j < count; j++) centers[j] = lights[j].Center;
            for (int z = 0, i = 0; z < Depth; z++)
                for (int y = 0; y < Height; y++)
                    for (int x = 0; x < Width; x++, i++)
                    {
                        Vector3 p = new Vector3(-10.5f + (x + 0.5f) * 21f / Width,
                            -0.25f + (y + 0.5f) * 7.5f / Height, -7.5f + (z + 0.5f) * 15f / Depth);
                        float a = float.MaxValue, b = float.MaxValue;
                        int ai = 0, bi = 0;
                        for (int j = 0; j < count; j++)
                        {
                            Vector3 d = centers[j] - p;
                            float score = d.x * d.x + d.z * d.z + d.y * d.y * 3f;
                            if (score < a) { b = a; bi = ai; a = score; ai = j; }
                            else if (score < b) { b = score; bi = j; }
                        }
                        nearest[i] = ai; second[i] = count > 1 ? bi : ai;
                        blend[i] = count > 1 ? 0.5f * (1f - Mathf.SmoothStep(0f, 1f, (b - a) / 2f)) : 0f;
                    }
            texture = new Texture3D(Width, Height, Depth, TextureFormat.RGBA32, false);
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;
            Shader.SetGlobalTexture(Volume, texture);
            Shader.SetGlobalFloat(Active, 1f);
            Refresh();
        }

        public void Refresh()
        {
            if (texture == null) return;
            for (int i = 0; i < pixels.Length; i++)
            {
                float a = lights[nearest[i]].IsOn ? 1f : 0.12f;
                float b = lights[second[i]].IsOn ? 1f : 0.12f;
                byte v = (byte)Mathf.RoundToInt(255f * Mathf.Lerp(a, b, blend[i]));
                pixels[i] = new Color32(v, v, v, 255);
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
        }

        private void OnDestroy()
        {
            Shader.SetGlobalFloat(Active, 0f);
            if (texture != null) Destroy(texture);
        }
    }
}