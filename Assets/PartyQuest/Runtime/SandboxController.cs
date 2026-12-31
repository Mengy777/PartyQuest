using System;
using System.Collections.Generic;
using UnityEngine;

namespace PartyQuest
{
    public sealed class SandboxController : MonoBehaviour
    {
        private readonly List<Grabbable> catalog = new List<Grabbable>();
        private readonly List<GameObject> spawned = new List<GameObject>();
        private readonly List<CharacterRig> actors = new List<CharacterRig>();
        private readonly HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Collider[] overlaps = new Collider[48];
        private CharacterLibrary library;
        private GameObject container;
        private Transform head;
        private bool ready;
        public static bool FloatItems { get; private set; }
        public static bool Haptics { get; private set; } = true;
        public bool ActorsPaused { get; private set; }
        public int SpawnedCount => spawned.Count;

        public void Prepare(Transform view)
        {
            if (ready) return;
            head = view;
            library = FindFirstObjectByType<CharacterLibrary>();
            var items = FindObjectsByType<Grabbable>(FindObjectsSortMode.None);
            Array.Sort(items, (a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
            foreach (var item in items)
            {
                if (item == null || item.IsHeld || !seen.Add(item.name)) continue;
                var shape = item.GetComponent<Collider>();
                if (shape != null && shape.bounds.size.magnitude <= 1.5f) catalog.Add(item);
            }
            container = new GameObject("Sandbox objects");
            ready = true;
        }

        public int Count(bool characters) => characters ? (library != null ? library.Names.Count : 0) : catalog.Count;
        public string NameAt(bool characters, int index)
        {
            if (index < 0 || index >= Count(characters)) return "";
            return characters ? library.Names[index] : catalog[index] != null ? catalog[index].name : "";
        }

        private bool Placement(bool character, out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.zero; rotation = Quaternion.identity;
            if (head == null) return false;
            Vector3 forward = Vector3.ProjectOnPlane(head.forward, Vector3.up).normalized;
            if (forward.sqrMagnitude < 0.1f) return false;
            Vector3 p = head.position + forward * 1.05f;
            var hits = Physics.RaycastAll(p + Vector3.up * 0.35f, Vector3.down, 3.2f, ~4, QueryTriggerInteraction.Ignore);
            float nearest = float.MaxValue;
            foreach (var hit in hits)
            {
                if (hit.collider.GetComponent<FloorSurface>() == null || hit.normal.y < 0.7f || hit.distance >= nearest) continue;
                nearest = hit.distance; position = hit.point + Vector3.up * 0.035f;
            }
            if (nearest == float.MaxValue) return false;
            float radius = character ? 0.25f : 0.16f;
            float height = character ? 1.75f : 0.34f;
            int n = Physics.OverlapCapsuleNonAlloc(position + Vector3.up * radius,
                position + Vector3.up * (height - radius), radius, overlaps, ~4, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
                if (overlaps[i].GetComponent<FloorSurface>() == null) return false;
            rotation = Quaternion.LookRotation(-forward, Vector3.up);
            return n < overlaps.Length;
        }

        public string Spawn(bool characters, int index)
        {
            if (!ready || index < 0 || index >= Count(characters)) return "Unavailable";
            if (spawned.Count >= 24 || (characters && actors.Count >= 6)) return "Spawn limit reached";
            if (!Placement(characters, out var point, out var rotation)) return "No clear floor ahead";
            GameObject instance;
            if (characters)
            {
                var rig = library.Create(library.Names[index], container.transform, false);
                if (rig == null) return "Character unavailable";
                rig.transform.SetPositionAndRotation(point, rotation);
                rig.Stand();
                rig.SetAmbientMotion(0f, Time.time);
                rig.enabled = !ActorsPaused;
                actors.Add(rig);
                instance = rig.gameObject;
            }
            else
            {
                var source = catalog[index];
                if (source == null || source.IsHeld) return "Item unavailable";
                instance = Instantiate(source.gameObject, point + Vector3.up * 0.20f, rotation, container.transform);
                var item = instance.GetComponent<Grabbable>();
                if (item == null) { Destroy(instance); return "Item unavailable"; }
                item.PrepareSpawn();
            }
            spawned.Add(instance);
            return "Spawned " + NameAt(characters, index);
        }

        public string ClearSpawned()
        {
            int count = spawned.Count;
            foreach (var obj in spawned) if (obj != null) Destroy(obj);
            spawned.Clear(); actors.Clear();
            return "Removed " + count;
        }

        public string ToggleActors()
        {
            ActorsPaused = !ActorsPaused;
            foreach (var actor in actors) if (actor != null) actor.enabled = !ActorsPaused;
            return ActorsPaused ? "Actors paused" : "Actors active";
        }

        public static void ToggleFloat()
        {
            FloatItems = !FloatItems;
            foreach (var body in FindObjectsByType<Grabbable>(FindObjectsSortMode.None))
                body.ApplyGravitySetting();
        }

        public static void ToggleHaptics() => Haptics = !Haptics;

        private void OnDestroy()
        {
            if (container != null) Destroy(container);
        }
    }
}
