using UnityEngine;

namespace PartyQuest
{
    // Small generated effects keep the standalone build independent of audio assets.
    public sealed class WorldAudio : MonoBehaviour
    {
        public enum Effect { WoodStep, TileStep, GrassStep, Door, Grab, Impact, CarpetStep, ConcreteStep, StairStep }
        private static WorldAudio instance;
        private readonly AudioClip[] clips = new AudioClip[9];
        private readonly AudioSource[] voices = new AudioSource[8];
        private AudioSource ambience;
        private Camera listener;
        private AudioClip wind;
        private int voice;
        private readonly float[] nextEffect = new float[9];
        private Vector3 lastStep;
        private float nextStep, nextGround;
        private Effect step = Effect.WoodStep;

        private void Awake()
        {
            instance = this;
            for (int i = 0; i < clips.Length; i++) clips[i] = MakeClip((Effect)i);
            for (int i = 0; i < voices.Length; i++)
            {
                var source = new GameObject("Spatial effect " + i);
                source.transform.SetParent(transform, false);
                voices[i] = source.AddComponent<AudioSource>();
                voices[i].playOnAwake = false;
                voices[i].spatialBlend = 1f;
                voices[i].minDistance = 0.7f;
                voices[i].maxDistance = 12f;
                voices[i].rolloffMode = AudioRolloffMode.Linear;
            }
            wind = MakeWind();
            ambience = gameObject.AddComponent<AudioSource>();
            ambience.clip = wind;
            ambience.loop = true;
            ambience.spatialBlend = 0f;
            ambience.volume = 0f;
            ambience.Play();
        }

        public static void Play(Effect effect, Vector3 position, float strength = 1f)
        {
            if (instance == null || instance.voices.Length == 0) return;
            int index = (int)effect;
            float now = Time.time;
            float volume = Mathf.Clamp01(strength) * ComfortSettings.EffectsVolume;
            if (volume < 0.015f || now < instance.nextEffect[index]) return;
            // One quiet voice per event. Never stack one-shots on an occupied source.
            AudioSource audio = null;
            for (int i = 0; i < instance.voices.Length; i++)
            {
                int slot = (instance.voice + i) % instance.voices.Length;
                if (instance.voices[slot].isPlaying) continue;
                audio = instance.voices[slot];
                instance.voice = (slot + 1) % instance.voices.Length;
                break;
            }
            if (audio == null) return;
            instance.nextEffect[index] = now + (effect == Effect.Impact ? 0.18f :
                effect == Effect.Grab ? 0.14f : effect == Effect.Door ? 0.22f : 0.075f);
            audio.transform.position = position;
            audio.pitch = Random.Range(0.97f, 1.03f);
            audio.volume = volume * 0.48f;
            audio.clip = instance.clips[index];
            audio.Play();
        }

        public static void Step(Vector3 feet, float speed)
        {
            if (instance == null || speed < 0.15f || Time.time < instance.nextStep) return;
            if (Time.time >= instance.nextGround)
            {
                instance.nextGround = Time.time + 0.3f;
                if (Physics.Raycast(feet + Vector3.up * 0.22f, Vector3.down, out var hit, 0.6f, ~4,
                    QueryTriggerInteraction.Ignore))
                {
                    instance.step = SurfaceStep(hit.collider);
                }
            }
            if ((feet - instance.lastStep).sqrMagnitude < 0.025f) return;
            instance.lastStep = feet;
            Play(instance.step, feet, Mathf.Clamp01(speed * 0.35f));
            instance.nextStep = Time.time + Mathf.Lerp(0.65f, 0.36f, Mathf.Clamp01(speed / 2.2f));
        }

        public static Effect SurfaceStep(Collider collider)
        {
            for (Transform t = collider != null ? collider.transform : null; t != null; t = t.parent)
            {
                string n = t.name.ToLowerInvariant();
                if (n.Contains("stair") || n.Contains("step")) return Effect.StairStep;
                if (n.Contains("carpet") || n.Contains("rug")) return Effect.CarpetStep;
                if (n.Contains("grass") || n.Contains("ground") || n.Contains("lawn")) return Effect.GrassStep;
                if (n.Contains("tile") || n.Contains("bath")) return Effect.TileStep;
                if (n.Contains("concrete") || n.Contains("patio") || n.Contains("pav") || n.Contains("garage"))
                    return Effect.ConcreteStep;
                if (n.Contains("wood") || n.Contains("floor")) return Effect.WoodStep;
            }
            return Effect.WoodStep;
        }

        public static void ActorStep(Vector3 feet, ref Effect surface, ref float nextProbe)
        {
            if (instance == null || instance.listener == null ||
                (instance.listener.transform.position - feet).sqrMagnitude > 100f) return;
            if (Time.time >= nextProbe)
            {
                nextProbe = Time.time + 0.65f;
                if (Physics.Raycast(feet + Vector3.up * 0.2f, Vector3.down, out var hit, 0.65f, ~4,
                    QueryTriggerInteraction.Ignore)) surface = SurfaceStep(hit.collider);
            }
            Play(surface, feet, 0.32f);
        }

        private void Update()
        {
            if (listener == null) listener = Camera.main;
            if (listener == null || ambience == null) return;
            float outdoor = 1f - InteriorWeight(listener.transform.position);
            float target = Mathf.Lerp(0.018f, 0.095f, outdoor) * ComfortSettings.AmbienceVolume;
            ambience.volume = Mathf.MoveTowards(ambience.volume, target, Time.deltaTime * 0.12f);
        }

        public static float InteriorWeight(Vector3 p)
        {
            float x = Mathf.Min(p.x + 10.5f, 10.5f - p.x);
            float z = Mathf.Min(p.z + 7.5f, 7.5f - p.z);
            return Mathf.SmoothStep(0f, 1f, Mathf.Min(x, z) / 1.2f);
        }

        private static AudioClip MakeClip(Effect effect)
        {
            const int rate = 24000;
            float duration = effect == Effect.Door ? 0.34f : effect == Effect.Impact ? 0.16f : 0.19f;
            var samples = new float[(int)(rate * duration)];
            uint seed = (uint)(371 + (int)effect * 1297);
            float low = 0f;
            float tone = effect == Effect.TileStep ? 370f : effect == Effect.GrassStep ? 100f :
                effect == Effect.CarpetStep ? 85f : effect == Effect.ConcreteStep ? 245f :
                effect == Effect.StairStep ? 210f : 175f;
            for (int i = 0; i < samples.Length; i++)
            {
                seed = 1664525u * seed + 1013904223u;
                float noise = ((seed >> 8) / 16777215f) * 2f - 1f;
                float filter = effect == Effect.CarpetStep ? 0.08f :
                    effect == Effect.TileStep || effect == Effect.ConcreteStep ? 0.32f : 0.18f;
                low += filter * (noise - low);
                float t = i / (float)rate;
                float env = Mathf.Min(1f, i / 70f) * Mathf.Exp(-t * (effect == Effect.Door ? 12f : 35f));
                float oscillation = Mathf.Sin(2f * Mathf.PI * (tone * t - 80f * t * t));
                // Soft, filtered impacts avoid a pitched beep on every step.
                samples[i] = env * (low * 0.65f + oscillation * (effect == Effect.Door ? 0.035f : 0.012f));
            }
            var clip = AudioClip.Create("PartyQuest " + effect, samples.Length, 1, rate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private static AudioClip MakeWind()
        {
            const int rate = 24000;
            var samples = new float[rate * 4];
            uint seed = 8371;
            float low = 0f;
            for (int i = 0; i < samples.Length; i++)
            {
                seed = 1664525u * seed + 1013904223u;
                float noise = ((seed >> 8) / 16777215f) * 2f - 1f;
                low += 0.045f * (noise - low);
                // Fade the seam of the loop.
                float edge = Mathf.Min(1f, Mathf.Min(i, samples.Length - 1 - i) / 600f);
                samples[i] = low * 1.7f * edge;
            }
            var clip = AudioClip.Create("Night wind", samples.Length, 1, rate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private void OnDestroy()
        {
            if (instance == this) instance = null;
            foreach (var clip in clips) if (clip != null) Destroy(clip);
            if (wind != null) Destroy(wind);
        }
    }
}
