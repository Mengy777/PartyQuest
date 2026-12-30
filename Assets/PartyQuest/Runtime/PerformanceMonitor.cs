using UnityEngine;

namespace PartyQuest
{
    // Frame timing uses unscaled time and does not allocate per frame.
    public sealed class PerformanceMonitor : MonoBehaviour
    {
        public static float FramesPerSecond { get; private set; }
        public static float FrameMilliseconds { get; private set; }
        private float elapsed;
        private int frames;

        private void Awake()
        {
            if (Application.isMobilePlatform)
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 72;
                Time.maximumDeltaTime = 0.1f;
                Time.maximumParticleDeltaTime = 0.03f;
            }
        }

        private void Update()
        {
            elapsed += Time.unscaledDeltaTime;
            frames++;
            if (elapsed < 1f) return;
            FramesPerSecond = frames / elapsed;
            FrameMilliseconds = 1000f * elapsed / frames;
            elapsed = 0f;
            frames = 0;
        }
    }
}