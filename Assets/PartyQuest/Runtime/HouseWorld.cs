using UnityEngine;
using UnityEngine.Rendering;

namespace PartyQuest
{
    public sealed class HouseWorld : MonoBehaviour
    {
        public const string BuildId = "1.1 Textured house";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void StartPrototype()
        {
            if (FindFirstObjectByType<HouseWorld>() != null) return;
            new GameObject("PartyQuest").AddComponent<HouseWorld>();
        }

        private void Awake()
        {
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.58f, 0.64f, 0.72f);
            RenderSettings.fog = false;

            bool loaded = ImportedHouse.TryCreate(transform, out var spawn, out var facing);
            if (!loaded)
            {
                Debug.LogError("PartyQuest " + BuildId + ": map loading failed.");
                spawn = Vector3.zero;
                facing = Quaternion.identity;
                var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
                floor.name = "Error screen floor";
                floor.transform.position = new Vector3(0, -0.12f, 0);
                floor.transform.localScale = new Vector3(8, 0.24f, 8);
                AddText(transform, "PartyQuest 1.1\nMap could not be loaded", new Vector3(0, 1.6f, 2.5f), 0.10f);
            }

            var player = new GameObject("XR Player");
            player.transform.SetPositionAndRotation(spawn, facing);
            player.AddComponent<QuestPlayer>();

            if (loaded)
            {
                var head = player.transform.Find("Head");
                if (head != null)
                {
                    var notice = AddText(head, "PartyQuest " + BuildId, new Vector3(0, -0.42f, 1.5f), 0.015f);
                    Destroy(notice, 8f);
                }
                Debug.Log("PartyQuest " + BuildId + ": textured scene ready.");
            }
        }

        private static GameObject AddText(Transform parent, string text, Vector3 position, float size)
        {
            var obj = new GameObject("Build status");
            obj.transform.SetParent(parent, false);
            obj.transform.localPosition = position;
            var label = obj.AddComponent<TextMesh>();
            label.text = text;
            label.fontSize = 48;
            label.characterSize = size;
            label.anchor = TextAnchor.MiddleCenter;
            label.alignment = TextAlignment.Center;
            label.color = Color.white;
            return obj;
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
