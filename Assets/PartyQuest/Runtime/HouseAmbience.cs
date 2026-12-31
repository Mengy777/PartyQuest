using UnityEngine;

namespace PartyQuest
{
    // Local loops are quiet and spatial, so the house remains calm when the
    // listener is in another room. Clips are generated once per scene.
    public sealed class HouseAmbience : MonoBehaviour
    {
        private enum Sound { Fire, Water, Fridge, Room }
        private readonly AudioClip[] clips = new AudioClip[4];
        private AudioSource[] sources;
        private int count;
        private float nextVolume;

        public void Initialize(Transform environment)
        {
            if (environment == null) return;
            clips[0] = Make(Sound.Fire); clips[1] = Make(Sound.Water); clips[2] = Make(Sound.Fridge);
            clips[3] = Make(Sound.Room);
            sources = new AudioSource[7];
            foreach (var r in environment.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (r.name == "Fireplace") Add(r.bounds.center, Sound.Fire, 0.12f, 5f);
                else if (r.name == "mHEP_HotTub_Water") Add(r.bounds.center, Sound.Water, 0.085f, 6f);
                else if (r.name == "Fridge_Prefab") Add(r.bounds.center, Sound.Fridge, 0.045f, 3f);
            }
            // Outdoor fire pit uses the same quiet crackle.
            var fire = environment.Find("Fire pit flame");
            if (fire != null) Add(new Vector3(-8.39f, 0.38f, -11.79f), Sound.Fire, 0.08f, 5f);
            Add(new Vector3(5.2f, 1.2f, 0.5f), Sound.Room, 0.014f, 4f);
            Add(new Vector3(2.0f, 1.2f, -2.7f), Sound.Room, 0.012f, 3.5f);
            Add(new Vector3(-2.5f, 4.3f, 0.2f), Sound.Room, 0.012f, 4f);
        }

        private void Add(Vector3 position, Sound sound, float volume, float range)
        {
            if (count >= sources.Length) return;
            var go = new GameObject("Ambient " + sound);
            go.transform.SetParent(transform, true);
            go.transform.position = position;
            var source = go.AddComponent<AudioSource>();
            source.clip = clips[(int)sound]; source.loop = true; source.playOnAwake = false;
            source.spatialBlend = 1f; source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = 0.65f; source.maxDistance = range;
            source.volume = volume * ComfortSettings.AmbienceVolume;
            source.dopplerLevel = 0f;
            source.Play();
            sources[count++] = source;
            go.AddComponent<AmbientLevel>().Initialize(volume);
        }

        private void Update()
        {
            if (Time.unscaledTime < nextVolume) return;
            nextVolume = Time.unscaledTime + 0.5f;
            var listener = Camera.main;
            for (int i = 0; i < count; i++)
            {
                var source = sources[i];
                if (source == null || listener == null) continue;
                Vector3 origin = listener.transform.position;
                Vector3 delta = source.transform.position - origin;
                bool blocked = delta.sqrMagnitude < source.maxDistance * source.maxDistance &&
                    Physics.Raycast(origin, delta.normalized, Mathf.Max(0, delta.magnitude - 0.4f), 1, QueryTriggerInteraction.Ignore);
                source.volume = source.GetComponent<AmbientLevel>().Level * ComfortSettings.AmbienceVolume * (blocked ? 0.32f : 1f);
            }
        }

        private static AudioClip Make(Sound kind)
        {
            const int rate = 22050, length = rate * 6;
            var samples = new float[length];
            uint seed = 5937u + (uint)kind * 71u;
            float low = 0f, slower = 0f, pop = 0f, frequency = 0f, phase = 0f;
            for (int i = 0; i < length; i++)
            {
                seed = 1664525u * seed + 1013904223u;
                float noise = (seed >> 8) / 16777215f * 2f - 1f;
                low += (kind == Sound.Water ? 0.20f : 0.06f) * (noise - low);
                slower += 0.009f * (noise - slower);
                if (kind == Sound.Fire && seed % 1300u == 0u) pop = 0.7f;
                if (kind == Sound.Water && seed % 2500u == 0u) { pop = 0.25f; frequency = 300f + (seed % 350u); }
                float value;
                if (kind == Sound.Fire) { value = low * 0.5f + noise * pop; pop *= 0.992f; }
                else if (kind == Sound.Water)
                {
                    phase += (frequency + (1f - pop) * 180f) * (2f * Mathf.PI / rate);
                    value = low * 0.6f + Mathf.Sin(phase) * pop;
                    pop *= 0.9992f;
                }
                else if (kind == Sound.Room)
                {
                    low += 0.014f * (noise - low);
                    value = low * 0.30f + slower * 0.08f;
                }
                else
                {
                    float t = i / (float)rate;
                    value = Mathf.Sin(2f * Mathf.PI * 60f * t) * 0.08f
                        + Mathf.Sin(2f * Mathf.PI * 120f * t) * 0.025f + slower * 0.18f;
                }
                float edge = Mathf.Min(1f, Mathf.Min(i, length - 1 - i) / 450f);
                samples[i] = Mathf.Clamp(value * edge, -1f, 1f);
            }
            var clip = AudioClip.Create("PartyQuest " + kind, length, 1, rate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private void OnDestroy()
        {
            foreach (var clip in clips) if (clip != null) Destroy(clip);
        }
    }

    public sealed class AmbientLevel : MonoBehaviour
    {
        public float Level { get; private set; }
        public void Initialize(float level) => Level = level;
    }
}