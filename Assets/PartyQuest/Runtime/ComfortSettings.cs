using UnityEngine;

namespace PartyQuest
{
    public static class ComfortSettings
    {
        private const string Prefix = "PartyQuest.Comfort.";
        private static bool loaded;
        private static int speed, turn, teleport, vignette, effects, ambience;
        private static readonly float[] Speeds = { 1.2f, 1.7f, 2.2f };

        private static void Load()
        {
            if (loaded) return;
            speed = Mathf.Clamp(PlayerPrefs.GetInt(Prefix + "Speed", 1), 0, 2);
            turn = Mathf.Clamp(PlayerPrefs.GetInt(Prefix + "Turn", 0), 0, 2);
            teleport = PlayerPrefs.GetInt(Prefix + "Teleport", 1) == 0 ? 0 : 1;
            vignette = PlayerPrefs.GetInt(Prefix + "Vignette", 1) == 0 ? 0 : 1;
            effects = Mathf.Clamp(PlayerPrefs.GetInt(Prefix + "Effects", 3), 0, 4);
            ambience = Mathf.Clamp(PlayerPrefs.GetInt(Prefix + "Ambience", 2), 0, 4);
            loaded = true;
        }

        public static float MoveSpeed { get { Load(); return Speeds[speed]; } }
        public static int SnapDegrees { get { Load(); return turn == 1 ? 45 : 30; } }
        public static bool SmoothTurn { get { Load(); return turn == 2; } }
        public static bool TeleportEnabled { get { Load(); return teleport != 0; } }
        public static string SpeedLabel { get { Load(); return new[] { "Slow", "Normal", "Fast" }[speed]; } }
        public static string TurnLabel { get { Load(); return new[] { "Snap 30", "Snap 45", "Smooth" }[turn]; } }
        public static string TeleportLabel => TeleportEnabled ? "On" : "Off";
        public static bool VignetteEnabled { get { Load(); return vignette != 0; } }
        public static string VignetteLabel => VignetteEnabled ? "On" : "Off";

        public static float EffectsVolume { get { Load(); return effects * 0.25f; } }
        public static float AmbienceVolume { get { Load(); return ambience * 0.25f; } }
        public static string EffectsLabel => Mathf.RoundToInt(EffectsVolume * 100) + "%";
        public static string AmbienceLabel => Mathf.RoundToInt(AmbienceVolume * 100) + "%";
        public static void CycleEffects() { Load(); effects = (effects + 1) % 5; Save(); }
        public static void CycleAmbience() { Load(); ambience = (ambience + 1) % 5; Save(); }

        public static void CycleSpeed() { Load(); speed = (speed + 1) % 3; Save(); }
        public static void CycleTurn() { Load(); turn = (turn + 1) % 3; Save(); }
        public static void ToggleTeleport() { Load(); teleport = 1 - teleport; Save(); }
        public static void ToggleVignette() { Load(); vignette = 1 - vignette; Save(); }

        private static void Save()
        {
            PlayerPrefs.SetInt(Prefix + "Speed", speed);
            PlayerPrefs.SetInt(Prefix + "Turn", turn);
            PlayerPrefs.SetInt(Prefix + "Teleport", teleport);
            PlayerPrefs.SetInt(Prefix + "Vignette", vignette);
            PlayerPrefs.SetInt(Prefix + "Effects", effects);
            PlayerPrefs.SetInt(Prefix + "Ambience", ambience);
            PlayerPrefs.Save();
        }
    }
}
