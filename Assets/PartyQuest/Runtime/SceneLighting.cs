using System;
using UnityEngine;

namespace PartyQuest
{
    // Fixed source lights illuminate moving meshes that cannot use static lightmaps.
    public static class SceneLighting
    {
        [Serializable] private sealed class LightFile { public LightData[] lights; }
        [Serializable] private sealed class LightData
        {
            public float[] position, color;
            public float intensity, radius;
        }

        private static LightData[] lights;
        private static readonly Vector4[] positions = new Vector4[4], colors = new Vector4[4];
        private static readonly float[] scores = new float[4];
        private static readonly MaterialPropertyBlock block = new MaterialPropertyBlock();

        private static void Load()
        {
            if (lights != null) return;
            var asset = Resources.Load<TextAsset>("PartyQuestMap/LocalLights");
            lights = asset != null ? JsonUtility.FromJson<LightFile>(asset.text)?.lights : null;
            if (lights == null) lights = Array.Empty<LightData>();
            if (asset != null) Resources.UnloadAsset(asset);
        }

        public static void Apply(Renderer[] renderers, Vector3 point)
        {
            if (renderers == null) return;
            Load();
            Array.Clear(positions, 0, positions.Length);
            Array.Clear(colors, 0, colors.Length);
            Array.Clear(scores, 0, scores.Length);
            foreach (var light in lights)
            {
                if (light.position == null || light.position.Length < 3 || light.color == null || light.color.Length < 3) continue;
                var pos = new Vector3(light.position[0], light.position[1], light.position[2]);
                Vector3 delta = pos - point;
                float d = delta.magnitude;
                if (d >= light.radius || d < 0.01f) continue;
                float t = Mathf.Clamp01((d / light.radius - 0.65f) / 0.35f);
                float fade = 1f - t * t * (3f - 2f * t);
                float score = light.intensity / (12.5664f * (d * d + 1f)) * fade;
                int slot = 3;
                if (score <= scores[slot]) continue;
                // Exclude lights behind solid walls at the receiver position.
                if (d > 0.35f && Physics.Raycast(point + delta.normalized * 0.08f, delta.normalized,
                    d - 0.23f, ~(1 << 2), QueryTriggerInteraction.Ignore)) continue;
                while (slot > 0 && score > scores[slot - 1])
                {
                    scores[slot] = scores[slot - 1]; positions[slot] = positions[slot - 1];
                    colors[slot] = colors[slot - 1]; slot--;
                }
                scores[slot] = score;
                positions[slot] = new Vector4(pos.x, pos.y, pos.z, light.radius);
                // Convert source HDRP intensities to the bounded linear range used
                // by the Quest surface shader. Raw values bleach nearby meshes.
                float energy = Mathf.Min(light.intensity / 12.5664f * 0.06f, 3f);
                colors[slot] = new Vector4(light.color[0] * energy, light.color[1] * energy, light.color[2] * energy, 1);
            }
            foreach (var renderer in renderers)
            {
                if (renderer == null) continue;
                renderer.GetPropertyBlock(block);
                block.SetFloat("_HasLocalLights", 1);
                block.SetVectorArray("_LocalLightPositions", positions);
                block.SetVectorArray("_LocalLightColors", colors);
                renderer.SetPropertyBlock(block);
            }
        }
    }

    public sealed class LocalLightReceiver : MonoBehaviour
    {
        private Renderer[] renderers;
        private Vector3 last;
        private float next;
        private int reflectionZone = -1;
        private void UpdateReflections(Vector3 point)
        {
            int zone = SceneReflections.Closest(point);
            if (zone == reflectionZone) return;
            reflectionZone = zone;
            foreach (var renderer in renderers) if (renderer != null) SceneReflections.Apply(renderer, point);
        }
        private void Start()
        {
            renderers = GetComponentsInChildren<Renderer>();
            last = transform.position;
            SceneLighting.Apply(renderers, last);
            UpdateReflections(last);
        }
        private void LateUpdate()
        {
            if (Time.time < next || (transform.position - last).sqrMagnitude < 0.0625f) return;
            last = transform.position;
            next = Time.time + 0.25f;
            SceneLighting.Apply(renderers, last);
            UpdateReflections(last);
        }
    }
}
