using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace PartyQuest
{
    [Serializable] internal sealed class SceneMaterialData
    {
        public float[] tint, baseST, normalST, maskST, emission, emissionST, maskRemapMin, maskRemapMax, waterColor;
        public string @base, normal, mask, emissionMap, detailNormal, iris;
        public bool hair;
        public float irisRadius;
        public float[] irisInner, irisOuter;
        public float metallic, smoothness, normalScale, cutoff;
        public bool transparent, water;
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
        private readonly Texture2D outdoorLow, outdoorMiddle, outdoorHigh;
        private readonly Texture2D floorContactLower, floorContactUpper;
        private Texture3D interiorBacking;

        public SceneAppearance(string manifest = "PartyQuestMap/SceneV3/materials")
        {
            var asset = Resources.Load<TextAsset>(manifest);
            if (asset == null) throw new InvalidOperationException("Scene material data is missing.");
            data = JsonUtility.FromJson<SceneAppearanceData>(asset.text);
            Resources.UnloadAsset(asset);
            if (data == null || data.materials == null || data.lightmaps == null)
                throw new InvalidOperationException("Scene material data is invalid.");
            outdoorLow = Resources.Load<Texture2D>("PartyQuestMap/OutdoorLightLow");
            outdoorMiddle = Resources.Load<Texture2D>("PartyQuestMap/OutdoorLightMiddle");
            outdoorHigh = Resources.Load<Texture2D>("PartyQuestMap/OutdoorLightHigh");
            floorContactLower = Resources.Load<Texture2D>("PartyQuestMap/FloorContactLower");
            floorContactUpper = Resources.Load<Texture2D>("PartyQuestMap/FloorContactUpper");
            if (manifest == "PartyQuestMap/SceneV3/materials" && SystemInfo.supports3DTextures)
                interiorBacking = LoadInteriorBacking();
        }

        private static Texture3D LoadInteriorBacking()
        {
            var asset = Resources.Load<TextAsset>("PartyQuestMap/InteriorBacking");
            if (asset == null) return null;
            var bytes = asset.GetData<byte>();
            if (bytes.Length < 12) { Resources.UnloadAsset(asset); return null; }
            int width = ReadInt(bytes, 0), height = ReadInt(bytes, 4), depth = ReadInt(bytes, 8);
            if (width != 85 || height != 31 || depth != 244 || bytes.Length != 12 + width * height * depth * 4)
            {
                Debug.LogWarning("Invalid interior backing volume.");
                Resources.UnloadAsset(asset);
                return null;
            }
            var texture = new Texture3D(width, height, depth, GraphicsFormat.R8G8B8A8_UNorm, TextureCreationFlags.None)
            {
                name = "Interior wall backing",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            texture.SetPixelData(bytes, 0, 12);
            texture.Apply(false, true);
            Resources.UnloadAsset(asset);
            return texture;
        }

        private static int ReadInt(Unity.Collections.NativeArray<byte> bytes, int offset)
        {
            return bytes[offset] | bytes[offset + 1] << 8 | bytes[offset + 2] << 16 | bytes[offset + 3] << 24;
        }

        public void ApplyFloorContact(Renderer renderer)
        {
            if (floorContactLower == null || floorContactUpper == null) return;
            var properties = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(properties);
            properties.SetTexture("_FloorContactLower", floorContactLower);
            properties.SetTexture("_FloorContactUpper", floorContactUpper);
            properties.SetFloat("_HasFloorContact", 1);
            renderer.SetPropertyBlock(properties);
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

        public Material Get(int index, int light, bool nightExterior, bool interiorShell = false)
        {
            if (index < 0 || index >= data.materials.Length || light < -1 || light >= data.lightmaps.Length)
                throw new InvalidOperationException("Invalid scene material reference.");
            long key = ((long)index << 32) | ((uint)(light + 1) << 2) |
                (nightExterior ? 1u : 0u) | (interiorShell ? 2u : 0u);
            if (materials.TryGetValue(key, out var existing)) return existing;
            var source = data.materials[index];
            if (source.water)
            {
                var shader = Resources.Load<Shader>("PartyQuestWater");
                if (shader == null) throw new InvalidOperationException("Hot tub water shader is missing.");
                var water = new Material(shader);
                var wave = Texture(source.normal, source.normalWrap);
                if (wave != null) water.SetTexture("_WaveNormal", wave);
                water.SetVector("_WaterColor", Vector(source.waterColor));
                if (outdoorLow != null && outdoorMiddle != null)
                {
                    water.SetTexture("_OutdoorLightLow", outdoorLow);
                    water.SetTexture("_OutdoorLightMiddle", outdoorMiddle);
                }
                materials.Add(key, water);
                return water;
            }
            var material = SurfaceMaterials.Create(Color.white);
            material.SetInt("_Cull", (int)CullMode.Off);
            material.SetFloat("_InteriorShell", interiorShell && !source.transparent && source.cutoff <= 0 ? 1 : 0);
            if (interiorShell && interiorBacking != null)
            {
                material.SetTexture("_InteriorBacking", interiorBacking);
                material.SetFloat("_HasInteriorBacking", 1);
            }
            material.SetVector("_Color", Vector(source.tint));
            material.SetVector("_BaseST", Vector(source.baseST));
            material.SetVector("_NormalST", Vector(source.normalST));
            material.SetVector("_MaskST", Vector(source.maskST));
            material.SetVector("_EmissionColor", Vector(source.emission));
            material.SetVector("_EmissionST", Vector(source.emissionST));
            var baseMap = Texture(source.@base, source.baseWrap);
            var normal = Texture(source.normal, source.normalWrap);
            var detailNormal = Texture(source.detailNormal, 0);
            var iris = Texture(source.iris, 1);
            var mask = Texture(source.mask, source.maskWrap);
            var emission = Texture(source.emissionMap, source.emissionWrap);
            if (baseMap != null) material.SetTexture("_BaseMap", baseMap);
            if (normal != null) material.SetTexture("_NormalMap", normal);
            if (detailNormal != null) material.SetTexture("_DetailNormalMap", detailNormal);
            if (iris != null)
            {
                material.SetTexture("_IrisMap", iris);
                material.SetFloat("_IrisRadius", Mathf.Clamp(source.irisRadius, 0.05f, 0.45f));
                if (source.irisInner != null) material.SetVector("_IrisInner", Vector(source.irisInner));
                if (source.irisOuter != null) material.SetVector("_IrisOuter", Vector(source.irisOuter));
            }
            material.SetFloat("_HasIris", iris != null ? 1 : 0);
            material.SetFloat("_HasDetailNormal", detailNormal != null ? 1 : 0);
            material.SetFloat("_HairSurface", source.hair ? 1 : 0);
            if (mask != null) material.SetTexture("_MaskMap", mask);
            if (emission != null) material.SetTexture("_EmissionMap", emission);
            material.SetFloat("_HasNormal", normal != null ? 1 : 0);
            material.SetFloat("_HasMask", mask != null ? 1 : 0);
            material.SetVector("_MaskRemapMin", source.maskRemapMin == null ? Vector4.zero : Vector(source.maskRemapMin));
            material.SetVector("_MaskRemapMax", source.maskRemapMax == null ? Vector4.one : Vector(source.maskRemapMax));
            float maxMetal = mask != null && source.maskRemapMax != null ? source.maskRemapMax[0] : source.metallic;
            float maxSmooth = mask != null && source.maskRemapMax != null ? source.maskRemapMax[3] : source.smoothness;
            material.SetFloat("_CanReflect", source.transparent || maxMetal > 0.25f || maxSmooth > 0.65f ? 1 : 0);
            material.SetFloat("_TransparentSurface", source.transparent ? 1 : 0);
            material.SetFloat("_HasEmissionMap", emission != null ? 1 : 0);
            material.SetFloat("_NormalScale", source.normalScale);
            material.SetFloat("_Metallic", source.metallic);
            material.SetFloat("_Smoothness", source.smoothness);
            material.SetFloat("_Cutoff", source.cutoff);
            material.SetFloat("_HasBakedLight", light >= 0 ? 1 : 0);
            material.SetFloat("_NightOutside", nightExterior ? 1 : 0);
            bool outdoor = nightExterior && outdoorLow != null && outdoorMiddle != null && outdoorHigh != null;
            material.SetFloat("_HasOutdoorLight", outdoor ? 1 : 0);
            if (outdoor)
            {
                material.SetTexture("_OutdoorLightLow", outdoorLow);
                material.SetTexture("_OutdoorLightMiddle", outdoorMiddle);
                material.SetTexture("_OutdoorLightHigh", outdoorHigh);
            }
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

        internal static void DestroyResource(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }

        public void Dispose()
        {
            DestroyResource(interiorBacking);
            interiorBacking = null;
            foreach (var material in materials.Values) DestroyResource(material);
            foreach (var texture in lights.Values) DestroyResource(texture);
            materials.Clear();
            lights.Clear();
        }
    }

    internal sealed class SceneAppearanceLifetime : MonoBehaviour
    {
        internal SceneAppearance appearance;
        internal readonly List<Mesh> meshes = new List<Mesh>();
        internal void Release()
        {
            appearance?.Dispose();
            appearance = null;
            foreach (var mesh in meshes) SceneAppearance.DestroyResource(mesh);
            meshes.Clear();
        }

        private void OnDestroy() => Release();
    }
}
