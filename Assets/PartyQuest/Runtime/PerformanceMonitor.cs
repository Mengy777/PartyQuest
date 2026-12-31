using UnityEngine;

namespace PartyQuest
{
    // Frame timing uses unscaled time and does not allocate per frame.
    public sealed class PerformanceMonitor : MonoBehaviour
    {
        public static float FramesPerSecond { get; private set; }
        public static float FrameMilliseconds { get; private set; }
        public static float P95Milliseconds { get; private set; }
        public static float TrackingSampleAgeMs { get; private set; }
        public static int PhysicsStepsPerSecond { get; private set; }
        private readonly float[] timings = new float[120], sorted = new float[120];
        private float elapsed;
        private int frames, sampleIndex, sampleCount, fixedSteps;
        private PhysicalHandDriver[] hands;
        private float nextHandScan;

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

        private void FixedUpdate() => fixedSteps++;

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            timings[sampleIndex] = dt * 1000f;
            sampleIndex = (sampleIndex + 1) % timings.Length;
            sampleCount = Mathf.Min(sampleCount + 1, timings.Length);
            elapsed += dt;
            frames++;
            if (elapsed < 1f) return;
            FramesPerSecond = frames / elapsed;
            FrameMilliseconds = 1000f * elapsed / frames;
            System.Array.Copy(timings, sorted, sampleCount);
            System.Array.Sort(sorted, 0, sampleCount);
            P95Milliseconds = sorted[Mathf.Clamp(Mathf.CeilToInt(sampleCount * 0.95f) - 1, 0, sampleCount - 1)];
            PhysicsStepsPerSecond = Mathf.RoundToInt(fixedSteps / elapsed);
            if (hands == null || Time.unscaledTime >= nextHandScan)
            {
                hands = FindObjectsByType<PhysicalHandDriver>(FindObjectsSortMode.None);
                nextHandScan = Time.unscaledTime + 10f;
            }
            TrackingSampleAgeMs = 0f;
            foreach (var hand in hands) if (hand != null) TrackingSampleAgeMs = Mathf.Max(TrackingSampleAgeMs, hand.TrackingSampleAgeMs);
            elapsed = 0f;
            frames = fixedSteps = 0;
        }
    }
}