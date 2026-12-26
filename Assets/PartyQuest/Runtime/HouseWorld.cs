using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PartyQuest
{
    public sealed class HouseWorld : MonoBehaviour
    {
        private readonly Dictionary<string, Material> materials = new Dictionary<string, Material>();
        private Material baseMaterial;
        private Transform world;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void StartPrototype()
        {
            if (FindFirstObjectByType<HouseWorld>() != null) return;
            new GameObject("PartyQuest").AddComponent<HouseWorld>();
        }

        private void Awake()
        {
            world = transform;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.58f, 0.64f, 0.72f);
            RenderSettings.fog = false;

            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.transform.SetParent(world);
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.89f, 0.74f);
            sun.intensity = 1.1f;
            sun.shadows = LightShadows.Hard;
            QualitySettings.shadowDistance = 18f;
            sun.transform.rotation = Quaternion.Euler(48f, -35f, 0f);

            if (ImportedHouse.TryCreate(world, out var spawn, out var facing))
            {
                AddInteriorLights();
                AddLocalProps(spawn);
                var player = new GameObject("XR Player");
                player.transform.SetPositionAndRotation(spawn, facing);
                player.AddComponent<QuestPlayer>();
                return;
            }
            var floor = Box("Floor", new Vector3(0, -0.12f, 0), new Vector3(12, 0.24f, 10), "D3AA7A");
            floor.AddComponent<FloorSurface>();
            const string wall = "E6DCCB";
            const string trim = "416B6A";
            Box("West wall", new Vector3(-6, 1.55f, 0), new Vector3(0.2f, 3.1f, 10), wall);
            Box("East wall", new Vector3(6, 1.55f, 0), new Vector3(0.2f, 3.1f, 10), wall);
            Box("North wall", new Vector3(0, 1.55f, 5), new Vector3(12, 3.1f, 0.2f), wall);
            Box("South wall", new Vector3(0, 1.55f, -5), new Vector3(12, 3.1f, 0.2f), wall);
            Box("Partition A", new Vector3(0, 1.55f, -3.05f), new Vector3(0.18f, 3.1f, 3.9f), wall);
            Box("Partition B", new Vector3(0, 1.55f, 3.05f), new Vector3(0.18f, 3.1f, 3.9f), wall);
            Box("Door lintel", new Vector3(0, 2.75f, 0), new Vector3(0.18f, 0.7f, 2.2f), wall);
            Box("West skirting", new Vector3(-5.87f, 0.09f, 0), new Vector3(0.06f, 0.18f, 9.8f), trim, false);
            Box("North skirting", new Vector3(0, 0.09f, 4.87f), new Vector3(11.8f, 0.18f, 0.06f), trim, false);
            Box("Lounge rug", new Vector3(-3.4f, 0.012f, 1.8f), new Vector3(3.4f, 0.024f, 3.0f), "6E9B94", false);
            Box("Study rug", new Vector3(3.2f, 0.012f, 1.8f), new Vector3(3.7f, 0.024f, 3.1f), "B27C65", false);

            var hinge = new GameObject("Door hinge");
            hinge.transform.SetParent(world, false);
            hinge.transform.position = new Vector3(0, 0, -1.02f);
            hinge.AddComponent<DoorHinge>();
            var panel = Box("Door", new Vector3(0, 1.19f, 1.02f), new Vector3(0.09f, 2.38f, 2.04f), "547D78", true, hinge.transform);
            Box("Handle", new Vector3(-0.10f, 1.08f, 1.81f), new Vector3(0.15f, 0.08f, 0.16f), "C7A46D", false, hinge.transform);

            // Lounge furniture is made entirely from original primitive geometry.
            Box("Sofa base", new Vector3(-4.8f, 0.31f, 2.0f), new Vector3(1.05f, 0.42f, 2.5f), "396A6D");
            Box("Sofa back", new Vector3(-5.23f, 0.78f, 2.0f), new Vector3(0.22f, 0.86f, 2.5f), "396A6D");
            for (int i = 0; i < 3; i++)
                Box("Seat cushion", new Vector3(-4.68f, 0.58f, 1.17f + i * 0.83f), new Vector3(0.78f, 0.18f, 0.78f), "71938B");
            for (int i = -1; i <= 1; i += 2)
                Box("Sofa arm", new Vector3(-4.76f, 0.61f, 2f + i * 1.21f), new Vector3(1.0f, 0.43f, 0.16f), "396A6D");
            Box("Table top", new Vector3(-2.9f, 0.58f, 1.9f), new Vector3(1.25f, 0.13f, 0.9f), "886342");
            Legs(new Vector3(-2.9f, 0.28f, 1.9f), 0.47f, 0.30f, 0.5f);
            Box("Desk", new Vector3(4.5f, 0.86f, 2.1f), new Vector3(1.25f, 0.16f, 2.15f), "967453");
            Legs(new Vector3(4.5f, 0.4f, 2.1f), 0.49f, 0.89f, 0.78f);
            Box("Shelf", new Vector3(3.8f, 1.05f, -4.62f), new Vector3(2.5f, 2.1f, 0.42f), "825E43");
            for (int i = 0; i < 4; i++)
                Box("Shelf trim", new Vector3(3.8f, 0.35f + i * 0.49f, -4.36f), new Vector3(2.42f, 0.07f, 0.15f), "B59168", false);

            SpawnItem(PrimitiveType.Cube, "Wood block", new Vector3(-2.9f, 0.81f, 1.9f), new Vector3(0.22f, 0.22f, 0.22f), "BC704B");
            SpawnItem(PrimitiveType.Sphere, "Ball", new Vector3(-2.55f, 0.80f, 2.1f), Vector3.one * 0.25f, "E6B65D");
            SpawnItem(PrimitiveType.Cube, "Book", new Vector3(4.45f, 1.04f, 2.2f), new Vector3(0.30f, 0.10f, 0.40f), "668CAA");

            var rig = new GameObject("XR Player");
            rig.transform.position = new Vector3(-3.2f, 0, -2.6f);
            rig.AddComponent<QuestPlayer>();
        }

        private void Legs(Vector3 center, float dx, float height, float dz)
        {
            for (int x = -1; x <= 1; x += 2)
                for (int z = -1; z <= 1; z += 2)
                    Box("Leg", center + new Vector3(x * dx, 0, z * dz), new Vector3(0.09f, height, 0.09f), "725039");
        }

        private GameObject Box(string name, Vector3 position, Vector3 size, string color, bool collision = true, Transform parent = null)
        {
            return Shape(PrimitiveType.Cube, name, position, size, color, collision, parent);
        }

        private void AddInteriorLights()
        {
            var positions = new[]
            {
                new Vector3(-5, 2.7f, 2), new Vector3(0, 2.7f, 2),
                new Vector3(5.5f, 2.7f, 2), new Vector3(2, 2.7f, -3),
                new Vector3(-5, 5.9f, 1), new Vector3(-2, 5.9f, -3),
                new Vector3(2, 5.9f, -2), new Vector3(6, 5.9f, 2)
            };
            foreach (var position in positions)
            {
                var light = new GameObject("Interior light").AddComponent<Light>();
                light.transform.SetParent(world, false);
                light.transform.localPosition = position;
                light.type = LightType.Point;
                light.color = new Color(1f, 0.86f, 0.70f);
                light.intensity = 1.2f;
                light.range = 5f;
                light.shadows = LightShadows.None;
            }
        }

        private void AddLocalProps(Vector3 spawn)
        {
            var offsets = new[] { new Vector3(1.1f, 0, 0), new Vector3(-1.1f, 0, 0),
                new Vector3(0, 0, 1.2f), new Vector3(0, 0, -1.2f) };
            int placed = 0;
            foreach (var offset in offsets)
            {
                var origin = spawn + offset + Vector3.up * 1.4f;
                if (!Physics.Raycast(origin, Vector3.down, out var hit, 2f, ~0, QueryTriggerInteraction.Ignore) ||
                    hit.collider.GetComponent<FloorSurface>() == null) continue;
                var center = hit.point + Vector3.up * 0.18f;
                if (Physics.CheckSphere(center, 0.15f, ~0, QueryTriggerInteraction.Ignore)) continue;
                if (placed++ == 0)
                    SpawnItem(PrimitiveType.Sphere, "Practice ball", center, Vector3.one * 0.24f, "D68B52");
                else
                {
                    SpawnItem(PrimitiveType.Cube, "Practice block", center, Vector3.one * 0.22f, "547D78");
                    break;
                }
            }
        }

        private GameObject Shape(PrimitiveType type, string name, Vector3 position, Vector3 size, string color, bool collision, Transform parent = null)
        {
            var obj = GameObject.CreatePrimitive(type);
            obj.name = name;
            obj.transform.SetParent(parent != null ? parent : world, false);
            obj.transform.localPosition = position;
            obj.transform.localScale = size;
            var renderer = obj.GetComponent<Renderer>();
            if (baseMaterial == null) baseMaterial = renderer.sharedMaterial;
            if (!materials.TryGetValue(color, out var material))
            {
                material = new Material(baseMaterial);
                ColorUtility.TryParseHtmlString("#" + color, out var parsed);
                material.color = parsed;
                materials.Add(color, material);
            }
            renderer.sharedMaterial = material;
            if (!collision) Destroy(obj.GetComponent<Collider>());
            return obj;
        }

        private void SpawnItem(PrimitiveType type, string name, Vector3 position, Vector3 size, string color)
        {
            var obj = Shape(type, name, position, size, color, true);
            var body = obj.AddComponent<Rigidbody>();
            body.mass = 0.35f;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            obj.AddComponent<Grabbable>();
        }

        private void OnDestroy()
        {
            foreach (var material in materials.Values)
                if (material != null) Destroy(material);
        }
    }

    public sealed class FloorSurface : MonoBehaviour { }

    public sealed class DoorHinge : MonoBehaviour
    {
        private bool open;
        private float angle;
        private float direction = 1f;
        public void SetDirection(float value) { direction = Mathf.Sign(value); }
        public void Toggle() { open = !open; }
        private void Update()
        {
            angle = Mathf.MoveTowards(angle, open ? 95f * direction : 0f, 120f * Time.deltaTime);
            transform.localRotation = Quaternion.Euler(0, angle, 0);
        }
    }

    public sealed class Grabbable : MonoBehaviour
    {
        private Rigidbody body;
        private int originalLayer;
        private bool held;
        private void Awake() { body = GetComponent<Rigidbody>(); originalLayer = gameObject.layer; }

        public bool TryHold()
        {
            if (held) return false;
            held = true;
            body.isKinematic = true;
            gameObject.layer = 2;
            return true;
        }

        public void Follow(Transform hand)
        {
            if (!held) return;
            body.position = hand.position + hand.forward * 0.14f;
            body.rotation = hand.rotation;
        }

        public void Release(Vector3 velocity)
        {
            if (!held) return;
            held = false;
            gameObject.layer = originalLayer;
            body.isKinematic = false;
            body.linearVelocity = Vector3.ClampMagnitude(velocity, 6f);
        }
    }
}
