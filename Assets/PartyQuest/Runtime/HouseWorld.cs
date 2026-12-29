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
        private PhysicalHandDriver physicalOwner, secondaryOwner;
        private Collider[] itemShapes;
        private Vector3 localAnchor, secondaryAnchor;
        private Quaternion physicalRotation;
        private void Awake()
        {
            body = GetComponent<Rigidbody>();
            itemShapes = GetComponentsInChildren<Collider>(true);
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

        public bool CanJoin(PhysicalHandDriver hand) => held && physicalOwner != null
            && secondaryOwner == null && physicalOwner != hand;

        private bool OwnsHand(PhysicalHandDriver hand) => physicalOwner == hand || secondaryOwner == hand;

        private Vector3 FindAnchor(PhysicalHandDriver hand)
        {
            Vector3 desired = hand.Body.position + hand.Body.rotation * Vector3.forward * 0.075f;
            Vector3 anchor = body.worldCenterOfMass;
            float best = float.MaxValue;
            foreach (var shape in itemShapes)
            {
                if (shape == null || !shape.enabled || shape.isTrigger) continue;
                Vector3 point = shape.ClosestPoint(desired);
                float distance = (point - desired).sqrMagnitude;
                if (distance < best) { best = distance; anchor = point; }
            }
            return transform.InverseTransformPoint(anchor);
        }

        public bool TryHold(PhysicalHandDriver hand)
        {
            if (body == null || hand == null || !hand.Tracked) return false;
            if (held)
            {
                if (!CanJoin(hand)) return false;
                secondaryOwner = hand;
                secondaryAnchor = FindAnchor(hand);
            }
            else
            {
                held = true;
                physicalOwner = hand;
                transform.SetParent(null, true);
                localAnchor = FindAnchor(hand);
                physicalRotation = Quaternion.Inverse(hand.Body.rotation) * body.rotation;
                body.isKinematic = false;
                body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                body.interpolation = RigidbodyInterpolation.Interpolate;
                body.maxAngularVelocity = 25f;
            }
            IgnoreHand(hand, true);
            hand.SetLoaded(true);
            hand.PlayContact(0.35f);
            return true;
        }

        public void RebaseFor(PhysicalHandDriver hand, Vector3 pivot, Quaternion rotation, Vector3 translation)
        {
            // Only the primary hand moves the item when both hands hold it.
            if (physicalOwner != hand || body == null) return;
            body.position = HandMath.RebasePoint(body.position, pivot, rotation, translation);
            body.rotation = rotation * body.rotation;
            body.linearVelocity = rotation * body.linearVelocity;
            body.angularVelocity = rotation * body.angularVelocity;
        }

        public void ReleaseHand(PhysicalHandDriver hand)
        {
            if (hand == null || !OwnsHand(hand)) return;
            if (secondaryOwner == null || !secondaryOwner.Tracked)
            {
                if (hand == secondaryOwner)
                {
                    secondaryOwner = null;
                    hand.SetLoaded(false);
                    StartCoroutine(RestoreHandCollision(hand));
                }
                else Release(hand.Velocity);
                return;
            }
            if (hand == secondaryOwner)
            {
                secondaryOwner = null;
                hand.SetLoaded(false);
                StartCoroutine(RestoreHandCollision(hand));
                return;
            }
            physicalOwner = secondaryOwner;
            secondaryOwner = null;
            localAnchor = secondaryAnchor;
            physicalRotation = Quaternion.Inverse(physicalOwner.Body.rotation) * body.rotation;
            hand.SetLoaded(false);
            StartCoroutine(RestoreHandCollision(hand));
        }

        private void IgnoreHand(PhysicalHandDriver hand, bool ignore)
        {
            if (hand == null || hand.Shapes == null) return;
            foreach (var shape in itemShapes)
                if (shape != null)
                    foreach (var palm in hand.Shapes)
                        if (palm != null) Physics.IgnoreCollision(shape, palm, ignore);
        }

        private System.Collections.IEnumerator RestoreHandCollision(PhysicalHandDriver hand)
        {
            yield return new WaitForSeconds(0.12f);
            while (hand != null && held && OwnsHand(hand)) yield return null;
            while (hand != null)
            {
                bool overlapping = false;
                foreach (var shape in itemShapes)
                {
                    if (shape == null || !shape.enabled) continue;
                    foreach (var palm in hand.Shapes)
                    {
                        if (palm == null || !palm.enabled) continue;
                        if (Physics.ComputePenetration(shape, shape.transform.position, shape.transform.rotation,
                            palm, palm.transform.position, palm.transform.rotation, out _, out _))
                        { overlapping = true; break; }
                    }
                    if (overlapping) break;
                }
                if (!overlapping) break;
                yield return null;
            }
            IgnoreHand(hand, false);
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
            if (physicalOwner != null)
            {
                var oldOwner = physicalOwner;
                physicalOwner = null;
                oldOwner.SetLoaded(false);
                StartCoroutine(RestoreHandCollision(oldOwner));
                body.angularVelocity = Vector3.ClampMagnitude(oldOwner.AngularVelocity, 12f);
                if (secondaryOwner != null)
                {
                    var second = secondaryOwner;
                    secondaryOwner = null;
                    second.SetLoaded(false);
                    StartCoroutine(RestoreHandCollision(second));
                }
            }
            gameObject.layer = originalLayer;
            body.isKinematic = false;
            body.linearVelocity = Vector3.ClampMagnitude(velocity, 6f);
        }

        public bool ResetToHome()
        {
            if (held || body == null) return false;
            body.collisionDetectionMode = CollisionDetectionMode.Discrete;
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
            if (held && physicalOwner != null && physicalOwner.Tracked)
            {
                var hand = physicalOwner.Body;
                Vector3 anchor = transform.TransformPoint(localAnchor);
                Vector3 target = hand.position + hand.rotation * Vector3.forward * 0.075f;
                Vector3 targetVelocity = hand.GetPointVelocity(target);
                float reducedMass = 1f / (1f / body.mass + 1f / hand.mass);
                Vector3 force = HandMath.PositionForce(target - anchor,
                    targetVelocity - body.GetPointVelocity(anchor), reducedMass, 6f, 90f);
                force = Vector3.ClampMagnitude(force - Physics.gravity * body.mass, 90f);
                body.AddForceAtPosition(force, anchor, ForceMode.Force);
                physicalOwner.ApplyReaction(-force, target);
                body.AddTorque(HandMath.Torque(body, hand.rotation * physicalRotation,
                    hand.angularVelocity, 5f, secondaryOwner != null ? 4f : 8f), ForceMode.Force);
                if (secondaryOwner != null && secondaryOwner.Tracked)
                {
                    var second = secondaryOwner.Body;
                    Vector3 a = transform.TransformPoint(secondaryAnchor);
                    Vector3 t = second.position + second.rotation * Vector3.forward * 0.075f;
                    Vector3 f = HandMath.PositionForce(t - a,
                        second.GetPointVelocity(t) - body.GetPointVelocity(a),
                        1f / (1f / (body.mass * 0.5f) + 1f / second.mass), 6f, 90f);
                    body.AddForceAtPosition(f, a, ForceMode.Force);
                    secondaryOwner.ApplyReaction(-f, t);
                }
                else if (secondaryOwner != null) ReleaseHand(secondaryOwner);
            }
            else if (held && physicalOwner != null && !physicalOwner.Tracked) ReleaseHand(physicalOwner);
            else if (!held && body != null && !body.isKinematic && body.position.y < -8f)
                ResetToHome();
        }

        private void OnDestroy()
        {
            if (physicalOwner != null) { IgnoreHand(physicalOwner, false); physicalOwner.SetLoaded(false); }
            if (secondaryOwner != null) { IgnoreHand(secondaryOwner, false); secondaryOwner.SetLoaded(false); }
        }
    }
}
