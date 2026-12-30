using UnityEngine;
using UnityEngine.SceneManagement;

namespace PartyQuest
{
    public static class WorldSave
    {
        private const string Key = "PartyQuest.WorldSave.";
        private static bool pending;
        public static bool Exists => PlayerPrefs.GetInt(Key + "Version", 0) == 1;

        public static void Save(Transform player, MapVariant variant)
        {
            if (player == null) return;
            var p = player.position;
            if (!Finite(p)) return;
            PlayerPrefs.SetFloat(Key + "X", p.x);
            PlayerPrefs.SetFloat(Key + "Y", p.y);
            PlayerPrefs.SetFloat(Key + "Z", p.z);
            PlayerPrefs.SetFloat(Key + "Yaw", player.eulerAngles.y);
            PlayerPrefs.SetInt(Key + "Variant", (int)variant);
            PlayerPrefs.SetInt(Key + "Version", 1);
            PlayerPrefs.Save();
        }

        public static bool Load()
        {
            if (!Exists) return false;
            var variant = (MapVariant)PlayerPrefs.GetInt(Key + "Variant", 0);
            MapVariantSettings.Save(variant == MapVariant.Winter && WinterContent.IsAvailable
                ? MapVariant.Winter : MapVariant.Base);
            pending = true;
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex, LoadSceneMode.Single);
            return true;
        }

        private static bool Finite(Vector3 p) => !float.IsNaN(p.x) && !float.IsNaN(p.y) && !float.IsNaN(p.z)
            && !float.IsInfinity(p.x) && !float.IsInfinity(p.y) && !float.IsInfinity(p.z);

        public static void RestoreSpawn(ref Vector3 spawn, ref Quaternion facing)
        {
            if (!pending) return;
            pending = false;
            if (!Exists) return;
            var p = new Vector3(PlayerPrefs.GetFloat(Key + "X"), PlayerPrefs.GetFloat(Key + "Y"),
                PlayerPrefs.GetFloat(Key + "Z"));
            if (!Finite(p) || p.sqrMagnitude > 10000f) return;
            Physics.SyncTransforms();
            if (!Physics.Raycast(p + Vector3.up * 0.35f, Vector3.down, out var hit, 0.85f, ~4,
                QueryTriggerInteraction.Ignore) || hit.normal.y < 0.7f) return;
            var feet = hit.point + Vector3.up * 0.045f;
            var overlaps = new Collider[32];
            int count = Physics.OverlapCapsuleNonAlloc(feet + Vector3.up * 0.23f,
                feet + Vector3.up * 1.48f, 0.20f, overlaps, ~4, QueryTriggerInteraction.Ignore);
            if (count >= overlaps.Length) return;
            for (int i = 0; i < count; i++)
                if (overlaps[i].GetComponent<FloorSurface>() == null) return;
            spawn = feet;
            facing = Quaternion.Euler(0f, PlayerPrefs.GetFloat(Key + "Yaw", 0f), 0f);
        }
    }
}