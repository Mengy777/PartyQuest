using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PartyQuest
{
    [Serializable] internal sealed class SceneMaterialData
    {
        public float[] tint, baseST, normalST, maskST, emission, emissionST;
        public string @base, normal, mask, emissionMap;
        public float metallic, smoothness, normalScale, cutoff;
        public bool transparent;
        public int baseWrap, normalWrap, maskWrap, emissionWrap;
    }

    [Serializable] internal sealed class SceneLightData
    {
        public string color, direction;
    }

    [Serializable] internal sealed class SceneAppearanceData
    {
        public SceneMaterialData[] materials;
        public SceneLightData[] lightmaps;
    }

    internal sealed class SceneAppearance : IDisposable
    {
        private readonly SceneAppearanceData data;
        private readonly Dictionary<long, Material> materials = new Dictionary<long, Material>();
        private readonly Dictionary<int, Texture2D> lights = new Dictionary<int, Texture2D>();

        public SceneAppearance(string manifest = "PartyQuestMap/SceneV3/materials")
        {
            var asset = Resources.Load<TextAsset>(manifest);
            if (asset == null) throw new InvalidOperationException("Scene material data is missing.");
            data = JsonUtility.FromJson<SceneAppearanceData>(asset.text);
            Resources.UnloadAsset(asset);
            if (data == null || data.materials == null || data.lightmaps == null)
                throw new InvalidOperationException("Scene material data is invalid.");
        }

        private static Vector4 Vector(float[] values)
        {
            if (values == null || values.Length != 4) throw new InvalidOperationException("Invalid material vector.");
            return new Vector4(values[0], values[1], values[2], values[3]);
        }

        private static Texture2D Texture(string path, int wrap)
        {
            if (string.IsNullOrEmpty(path)) return null;
            var texture = Resources.Load<Texture2D>(path);
            if (texture == null) throw new InvalidOperationException("Missing scene texture " + path);
            texture.wrapMode = wrap == 1 ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
            return texture;
        }

        private Texture2D Light(int index)
        {
            if (lights.TryGetValue(index, out var existing)) return existing;
            var asset = Resources.Load<TextAsset>(data.lightmaps[index].color);
            if (asset == null) throw new InvalidOperationException("Missing baked lightmap " + index);
            var bytes = asset.GetData<byte>();
            if (bytes.Length < 8) throw new InvalidOperationException("Invalid baked lightmap.");
            int width = (int)((uint)bytes[0] | (uint)bytes[1] << 8 | (uint)bytes[2] << 16 | (uint)bytes[3] << 24);
            int height = (int)((uint)bytes[4] | (uint)bytes[5] << 8 | (uint)bytes[6] << 16 | (uint)bytes[7] << 24);
            if (width <= 0 || height <= 0 || (long)width * height * 8 + 8 != bytes.Length)
                throw new InvalidOperationException("Invalid baked lightmap dimensions.");
            var texture = new Texture2D(width, height, TextureFormat.RGBAHalf, true, true)
            {
                name = "Baked lightmap " + index,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear
            };
            texture.SetPixelData(bytes, 0, 8);
            texture.Apply(true, true);
            Resources.UnloadAsset(asset);
            lights.Add(index, texture);
            return texture;
        }

        public Material Get(int index, int light, bool nightExterior, bool singleSided = false)
        {
            if (index < 0 || index >= data.materials.Length || light < -1 || light >= data.lightmaps.Length)
                throw new InvalidOperationException("Invalid scene material reference.");
            long key = ((long)index << 32) | ((uint)(light + 1) << 2) |
                (nightExterior ? 1u : 0u) | (singleSided ? 2u : 0u);
            if (materials.TryGetValue(key, out var existing)) return existing;
            var source = data.materials[index];
            var material = SurfaceMaterials.Create(Color.white);
            material.SetInt("_Cull", singleSided ? (int)CullMode.Back : (int)CullMode.Off);
            material.SetVector("_Color", Vector(source.tint));
            material.SetVector("_BaseST", Vector(source.baseST));
            material.SetVector("_NormalST", Vector(source.normalST));
            material.SetVector("_MaskST", Vector(source.maskST));
            material.SetVector("_EmissionColor", Vector(source.emission));
            material.SetVector("_EmissionST", Vector(source.emissionST));
            var baseMap = Texture(source.@base, source.baseWrap);
            var normal = Texture(source.normal, source.normalWrap);
            var mask = Texture(source.mask, source.maskWrap);
            var emission = Texture(source.emissionMap, source.emissionWrap);
            if (baseMap != null) material.SetTexture("_BaseMap", baseMap);
            if (normal != null) material.SetTexture("_NormalMap", normal);
            if (mask != null) material.SetTexture("_MaskMap", mask);
            if (emission != null) material.SetTexture("_EmissionMap", emission);
            material.SetFloat("_HasNormal", normal != null ? 1 : 0);
            material.SetFloat("_HasMask", mask != null ? 1 : 0);
            material.SetFloat("_HasEmissionMap", emission != null ? 1 : 0);
            material.SetFloat("_NormalScale", source.normalScale);
            material.SetFloat("_Metallic", source.metallic);
            material.SetFloat("_Smoothness", source.smoothness);
            material.SetFloat("_Cutoff", source.cutoff);
            material.SetFloat("_HasBakedLight", light >= 0 ? 1 : 0);
            material.SetFloat("_NightOutside", nightExterior ? 1 : 0);
            if (light >= 0)
            {
                material.SetTexture("_BakedLight", Light(light));
                var direction = Texture(data.lightmaps[light].direction, 1);
                if (direction != null) material.SetTexture("_BakedDirection", direction);
                material.SetFloat("_HasDirection", direction != null ? 1 : 0);
            }
            if (source.transparent)
            {
                material.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                material.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                material.SetInt("_ZWrite", 0);
                material.renderQueue = (int)RenderQueue.Transparent;
            }
            else if (source.cutoff > 0) material.renderQueue = (int)RenderQueue.AlphaTest;
            materials.Add(key, material);
            return material;
        }

        public void Dispose()
        {
            foreach (var material in materials.Values) if (material != null) UnityEngine.Object.Destroy(material);
            foreach (var texture in lights.Values) if (texture != null) UnityEngine.Object.Destroy(texture);
            materials.Clear();
            lights.Clear();
        }
    }

    internal sealed class SceneAppearanceLifetime : MonoBehaviour
    {
        internal SceneAppearance appearance;
        internal readonly List<Mesh> meshes = new List<Mesh>();
        private void OnDestroy()
        {
            appearance?.Dispose();
            foreach (var mesh in meshes) if (mesh != null) UnityEngine.Object.Destroy(mesh);
        }
    }
}
