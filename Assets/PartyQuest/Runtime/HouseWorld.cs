using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace PartyQuest
{
    public sealed class HouseWorld : MonoBehaviour
    {
        public MapVariant ActiveVariant { get; private set; } = MapVariant.Base;
        public bool WinterAvailable { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RegisterSceneReload()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single) StartPrototype();
        }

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
            var sky = Resources.Load<Shader>("PartyQuestNightSky");
            if (sky != null) RenderSettings.skybox = new Material(sky);

            bool loaded = ImportedHouse.TryCreate(transform, out var spawn, out var facing);
            if (!loaded)
            {
                Debug.LogError("PartyQuest: map loading failed.");
                spawn = Vector3.zero;
                facing = Quaternion.identity;
                var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
                floor.name = "Error screen floor";
                floor.transform.position = new Vector3(0, -0.12f, 0);
                floor.transform.localScale = new Vector3(8, 0.24f, 8);
                AddText(transform, "PartyQuest\nMap could not be loaded", new Vector3(0, 1.6f, 2.5f), 0.10f);
            }

            WinterAvailable = loaded && WinterContent.IsAvailable;
            if (WinterAvailable && MapVariantSettings.Read() == MapVariant.Winter)
            {
                var environment = transform.Find("House Party environment");
                if (environment != null)
                {
                    if (WinterContent.Apply(environment)) ActiveVariant = MapVariant.Winter;
                }
            }

            CharacterLibrary characters = null;
            if (loaded)
            {
                characters = gameObject.AddComponent<CharacterLibrary>();
                characters.Initialize();
            }
            var player = new GameObject("XR Player");
            player.transform.SetPositionAndRotation(spawn, facing);
            player.AddComponent<QuestPlayer>();

            if (loaded)
            {
                var head = player.transform.Find("Head");
                if (head != null)
                {
                    var notice = AddText(head, "PartyQuest | Y: maps", new Vector3(0, -0.42f, 1.5f), 0.015f);
                    Destroy(notice, 8f);
                }
                Debug.Log("PartyQuest: textured scene ready.");
            }
        }

        public void SelectVariant(MapVariant variant)
        {
            if (variant != MapVariant.Base && (variant != MapVariant.Winter || !WinterAvailable)) return;
            if (variant == ActiveVariant) return;
            MapVariantSettings.Save(variant);
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex, LoadSceneMode.Single);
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
        public bool IsOpen => open;
        private float angle;
        private float direction = 1f;
        private float closedRotation;
        private bool sliding;
        private Vector3 closedPosition, slideOffset;
        private float slideAmount;
        public void SetDirection(float value) { direction = Mathf.Sign(value); }
        public void SetClosedRotation(float value)
        {
            closedRotation = value;
            transform.localRotation = Quaternion.Euler(0, value, 0);
        }
        public void SetSlide(Vector3 offset)
        {
            sliding = true;
            closedPosition = transform.localPosition;
            slideOffset = offset;
        }
        public bool ContainsItem(Vector3 worldPoint, out float distance)
        {
            distance = float.MaxValue;
            if (!sliding) return false;
            var filter = GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) return false;
            var bounds = filter.sharedMesh.bounds;
            // The drawer body extends behind its front panel.
            bounds.Encapsulate(bounds.center - slideOffset.normalized * 0.38f);
            bounds.Expand(new Vector3(0.06f, 0.12f, 0.06f));
            var local = transform.InverseTransformPoint(worldPoint);
            if (!bounds.Contains(local)) return false;
            distance = (local - bounds.center).sqrMagnitude;
            return true;
        }
        public void Toggle() { open = !open; }
        private void Update() => Advance(Time.deltaTime);

        public void Advance(float deltaTime)
        {
            if (sliding)
            {
                slideAmount = Mathf.MoveTowards(slideAmount, open ? 1f : 0f, deltaTime * 1.5f);
                transform.localPosition = closedPosition + slideOffset * slideAmount;
                return;
            }
            angle = Mathf.MoveTowards(angle, open ? 95f * direction : 0f, 120f * deltaTime);
            transform.localRotation = Quaternion.Euler(0, closedRotation + angle, 0);
        }
    }

    public sealed class Grabbable : MonoBehaviour
    {
        private Rigidbody body;
        private int originalLayer;
        private bool held;
        private Vector3 homePosition;
        private Quaternion homeRotation;
        private Transform homeParent;
        private Vector3 homeLocalPosition;
        private Quaternion homeLocalRotation;
        public bool IsHeld => held;
        private bool hasGripRotation;
        private Quaternion gripRotation;
        private void Awake()
        {
            body = GetComponent<Rigidbody>();
            originalLayer = gameObject.layer;
            homePosition = transform.position;
            homeRotation = transform.rotation;
        }

        public void AttachTo(Transform container)
        {
            transform.SetParent(container, true);
            homeParent = container;
            homeLocalPosition = transform.localPosition;
            homeLocalRotation = transform.localRotation;
            body.isKinematic = true;
        }

        public bool TryHold()
        {
            if (held) return false;
            held = true;
            hasGripRotation = false;
            transform.SetParent(null, true);
            body.isKinematic = true;
            gameObject.layer = 2;
            return true;
        }

        public void Follow(Transform hand, float distance = 0.14f)
        {
            if (!held) return;
            if (!hasGripRotation)
            {
                gripRotation = Quaternion.Inverse(hand.rotation) * body.rotation;
                hasGripRotation = true;
            }
            body.position = hand.position + hand.forward * distance;
            body.rotation = hand.rotation * gripRotation;
        }

        public void Release(Vector3 velocity)
        {
            if (!held) return;
            held = false;
            gameObject.layer = originalLayer;
            body.isKinematic = false;
            body.linearVelocity = Vector3.ClampMagnitude(velocity, 6f);
        }

        public bool ResetToHome()
        {
            if (held || body == null) return false;
            body.isKinematic = true;
            if (homeParent != null)
            {
                transform.SetParent(homeParent, false);
                transform.localPosition = homeLocalPosition;
                transform.localRotation = homeLocalRotation;
            }
            else
            {
                body.position = homePosition;
                body.rotation = homeRotation;
            }
            gameObject.layer = originalLayer;
            return true;
        }

        private void FixedUpdate()
        {
            if (!held && body != null && !body.isKinematic && body.position.y < -8f)
                ResetToHome();
        }
    }
}
