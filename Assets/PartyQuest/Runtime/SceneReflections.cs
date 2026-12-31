using UnityEngine;

namespace PartyQuest
{
    // Baked scene reflections keep glass and polished surfaces inexpensive on Quest.
    public static class SceneReflections
    {
        public static readonly string[] Names = {
            "Living", "Kitchen", "Hall", "Upstairs", "Bedroom", "Garage", "Patio", "Gazebo", "HotTub"
        };
        public static readonly Vector3[] Positions = {
            new Vector3(6.18f, 1.7f, 2.09f), new Vector3(2.82f, 1.7f, -2.27f),
            new Vector3(1.55f, 1.7f, 3.18f), new Vector3(5.18f, 4.78f, -1.55f),
            new Vector3(-5.82f, 4.78f, 3.27f), new Vector3(-4.09f, 1.7f, 1.64f),
            new Vector3(1.5f, 1.7f, -5.8f), new Vector3(9.5f, 1.8f, -12f),
            new Vector3(1.8f, 1.8f, -17f)
        };
        private static readonly Cubemap[] maps = new Cubemap[Names.Length];
        private static bool loaded;
        private static readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
        public static bool CaptureMode { get; set; }

        public static int Closest(Vector3 point)
        {
            int best = 0;
            float distance = float.PositiveInfinity;
            for (int i = 0; i < Positions.Length; i++)
            {
                var delta = point - Positions[i];
                float d = delta.x * delta.x + delta.z * delta.z + delta.y * delta.y * 4;
                if (d < distance) { distance = d; best = i; }
            }
            return best;
        }

        public static void Apply(Renderer renderer, Vector3 center)
        {
            if (CaptureMode) return;
            if (!loaded)
            {
                for (int i = 0; i < maps.Length; i++)
                    maps[i] = Resources.Load<Cubemap>("PartyQuestMap/Reflections/" + Names[i]);
                loaded = true;
            }
            var map = maps[Closest(center)];
            if (map == null) return;
            renderer.GetPropertyBlock(properties);
            properties.SetTexture("_ReflectionProbe", map);
            properties.SetFloat("_HasReflectionProbe", 1);
            renderer.SetPropertyBlock(properties);
        }
    }
}
