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
        private HouseLife residents;
        private readonly Vector4[] feet = new Vector4[4];
        private readonly float[] distances = new float[4];
        private static readonly int Shadows = Shader.PropertyToID("_PQFeet");

        private void LateUpdate()
        {
            if (residents == null) { residents = GetComponent<HouseLife>(); return; }
            if (residents.View == null || SessionSettings.Lite) return;
            var eye = residents.View.transform.position;
            for (int i=0;i<4;i++) { distances[i]=49; feet[i]=Vector4.zero; }
            foreach (var actor in residents.Actors)
            {
                if (actor == null) continue;
                var p=actor.transform.position;
                float d=(p-eye).sqrMagnitude;
                if (d>=distances[3]) continue;
                int j=3;
                while (j>0 && d<distances[j-1])
                {
                    distances[j]=distances[j-1]; feet[j]=feet[j-1]; j--;
                }
                distances[j]=d;
                feet[j]=new Vector4(p.x,p.y,p.z,Mathf.Clamp01((49-d)*0.04f));
            }
            Shader.SetGlobalVectorArray(Shadows,feet);
        }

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