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

            gameObject.AddComponent<WorldAudio>();
            gameObject.AddComponent<PerformanceMonitor>();
            if (loaded)
            {
                var zones = gameObject.AddComponent<WorldLightZones>();
                zones.Initialize(transform.Find("House Party environment"));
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
                var environment = transform.Find("House Party environment");
                var navigation = gameObject.AddComponent<HouseNavigation>();
                navigation.Begin(environment);
                var life = gameObject.AddComponent<HouseLife>();
                life.Initialize(navigation, environment);
                gameObject.AddComponent<HouseAmbience>().Initialize(environment);
                characters = gameObject.AddComponent<CharacterLibrary>();
                characters.Initialize();
            }
            if (loaded) WorldSave.RestoreSpawn(ref spawn, ref facing);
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
        private bool automatic;
        private float velocity, manualTime, npcCloseAt;
        public bool PassageOpen => sliding ? slideAmount >= 0.78f : Mathf.Abs(angle) >= 75f;
        public void OpenForNpc()
        {
            if (open && npcCloseAt == 0f) return;
            if (!open)
            {
                open = true;
                automatic = true;
                velocity = 0f;
                WorldAudio.Play(WorldAudio.Effect.Door, transform.position, 0.4f);
            }
            npcCloseAt = Time.time + 5f;
        }
        public void ResetForHouse()
        {
            open = false; angle = 0f; slideAmount = 0f;
            velocity = 0f; manualTime = 0f; npcCloseAt = 0f; automatic = false;
            ApplyPose();
        }
        private string snapshotKey;
        public string SnapshotKey
        {
            get
            {
                if (snapshotKey == null)
                {
                    Vector3 p = sliding && transform.parent != null ? transform.parent.TransformPoint(closedPosition) : transform.position;
                    snapshotKey = name + "|" + Mathf.RoundToInt(p.x * 1000f) + "|" + Mathf.RoundToInt(p.y * 1000f)
                        + "|" + Mathf.RoundToInt(p.z * 1000f);
                }
                return snapshotKey;
            }
        }
        public float SnapshotAmount => sliding ? slideAmount : Mathf.Abs(angle) / 95f;
        public void RestoreState(float amount, bool targetOpen)
        {
            amount = Mathf.Clamp01(amount);
            open = targetOpen; velocity = 0f; npcCloseAt = 0f; manualTime = 0f;
            if (sliding) slideAmount = amount; else angle = amount * 95f * direction;
            automatic = Mathf.Abs(amount - (open ? 1f : 0f)) > 0.001f;
            ApplyPose();
        }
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
        public void Toggle()
        {
            npcCloseAt = 0f;
            open = !open;
            automatic = true;
            velocity = 0f;
            WorldAudio.Play(WorldAudio.Effect.Door, transform.position, 0.65f);
        }
        public void Push(Vector3 point, Vector3 displacement)
        {
            if (displacement.sqrMagnitude < 0.000001f) return;
            automatic = false;
            npcCloseAt = 0f;
            manualTime = Time.time + 0.12f;
            if (sliding)
            {
                Vector3 axis = transform.parent != null ? transform.parent.TransformVector(slideOffset) : slideOffset;
                float step = Vector3.Dot(displacement, axis) / Mathf.Max(0.0001f, axis.sqrMagnitude);
                slideAmount = Mathf.Clamp01(slideAmount + step);
                velocity = Mathf.Clamp(step / Mathf.Max(Time.deltaTime, 0.01f), -2f, 2f);
            }
            else
            {
                Vector3 a = Vector3.ProjectOnPlane(point - transform.position, transform.up);
                Vector3 b = Vector3.ProjectOnPlane(point + displacement - transform.position, transform.up);
                if (a.sqrMagnitude < 0.015f || b.sqrMagnitude < 0.015f) return;
                float step = Mathf.Clamp(Vector3.SignedAngle(a, b, transform.up) * direction, -12f, 12f);
                angle = Mathf.Clamp(angle * direction + step, 0f, 95f) * direction;
                velocity = Mathf.Clamp(step / Mathf.Max(Time.deltaTime, 0.01f), -180f, 180f);
            }
            open = sliding ? slideAmount > 0.5f : angle * direction > 47.5f;
            ApplyPose();
        }

        private void ApplyPose()
        {
            _ = SnapshotKey;
            if (sliding) transform.localPosition = closedPosition + slideOffset * slideAmount;
            else transform.localRotation = Quaternion.Euler(0, closedRotation + angle, 0);
        }

        private void Update() => Advance(Time.deltaTime);

        public void Advance(float deltaTime)
        {
            if (npcCloseAt > 0f && Time.time >= npcCloseAt)
            {
                npcCloseAt = 0f;
                if (open) { open = false; automatic = true; velocity = 0f; }
            }
            if (automatic)
            {
                if (sliding)
                {
                    slideAmount = Mathf.MoveTowards(slideAmount, open ? 1f : 0f, deltaTime * 1.5f);
                    if (Mathf.Approximately(slideAmount, open ? 1f : 0f)) automatic = false;
                }
                else
                {
                    angle = Mathf.MoveTowards(angle, open ? 95f * direction : 0f, 120f * deltaTime);
                    if (Mathf.Approximately(angle, open ? 95f * direction : 0f)) automatic = false;
                }
            }
            else if (Time.time > manualTime && Mathf.Abs(velocity) > 0.01f)
            {
                if (sliding) slideAmount = Mathf.Clamp01(slideAmount + velocity * deltaTime);
                else angle = Mathf.Clamp(angle * direction + velocity * deltaTime, 0f, 95f) * direction;
                velocity *= Mathf.Exp(-12f * deltaTime);
                open = sliding ? slideAmount > 0.5f : angle * direction > 47.5f;
            }
            ApplyPose();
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
        public bool CanTransferFrom(PhysicalHandDriver hand) => held && physicalOwner == hand && secondaryOwner == null;
        private bool hasGripRotation;
        private Quaternion gripRotation;
        private PhysicalHandDriver physicalOwner, secondaryOwner;
        private Collider[] itemShapes;
        private Vector3 localAnchor, secondaryAnchor;
        private ConfigurableJoint primaryJoint, secondaryJoint;
        private Vector3 primaryStart, secondaryStart;
        private float primaryTime, secondaryTime;
        private bool initialized;
        private float settleUntil, stableContactSince = -1f, lastSupport = -1f;
        private HouseActor supportActor;
        private HouseLife supportLife;
        private float nextSupport;
        public Vector3 ClosestPoint(Vector3 point)
        {
            Vector3 best = transform.position; float distance = float.MaxValue;
            foreach (var shape in itemShapes)
            {
                if (shape == null || !shape.enabled || shape.isTrigger) continue;
                Vector3 p = shape.ClosestPoint(point); float d = (p - point).sqrMagnitude;
                if (d < distance) { distance = d; best = p; }
            }
            return best;
        }
        private void EndSupport()
        {
            if (supportActor != null) supportActor.EndAssist(this);
            supportActor = null;
        }
        private void SupportLargeItem()
        {
            if (body == null || body.mass < 2f || !held || physicalOwner == null) { EndSupport(); return; }
            if (supportActor != null)
            {
                if (!supportActor.UpdateAssist(this, out var point)) { EndSupport(); nextSupport = Time.time + 1f; return; }
                body.AddForceAtPosition(Vector3.up * Mathf.Min(60f, body.mass * 9.81f * 0.45f), point, ForceMode.Force);
                return;
            }
            if (Time.time < nextSupport) return;
            nextSupport = Time.time + 0.5f;
            if (supportLife == null) supportLife = FindFirstObjectByType<HouseLife>();
            if (supportLife == null) return;
            var candidate = supportLife.FindSupport(this, out var p);
            if (candidate != null && candidate.BeginAssist(this, p)) supportActor = candidate;
        }
        private void Awake() => Initialize();

        private void Initialize()
        {
            if (initialized) return;
            body = GetComponent<Rigidbody>();
            if (body != null)
            {
                body.interpolation = RigidbodyInterpolation.Interpolate;
                body.solverIterations = 8; body.solverVelocityIterations = 3;
                body.sleepThreshold = 0.025f; body.maxDepenetrationVelocity = 2f;
            }
            itemShapes = GetComponentsInChildren<Collider>(true);
            foreach (var shape in itemShapes)
                if (shape != null && !shape.isTrigger)
                    shape.contactOffset = Mathf.Clamp(shape.bounds.size.magnitude * 0.012f, 0.003f, 0.009f);
            originalLayer = gameObject.layer;
            homePosition = transform.position;
            homeRotation = transform.rotation;
            initialized = true;
        }

        public void AttachTo(Transform container)
        {
            Initialize();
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
                secondaryJoint = CreateGripJoint(hand, secondaryAnchor, false, out secondaryStart);
                secondaryTime = 0f;
            }
            else
            {
                held = true;
                physicalOwner = hand;
                transform.SetParent(null, true);
                localAnchor = FindAnchor(hand);
                body.isKinematic = false;
                body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                body.interpolation = RigidbodyInterpolation.Interpolate;
                body.maxAngularVelocity = 25f;
                body.solverIterations = 12;
                body.solverVelocityIterations = 4;
                primaryJoint = CreateGripJoint(hand, localAnchor, true, out primaryStart);
                primaryTime = 0f;
            }
            IgnoreHand(hand, true);
            hand.SetLoaded(true);
            WorldAudio.Play(WorldAudio.Effect.Grab, transform.position, 0.5f);
            return true;
        }

        private ConfigurableJoint CreateGripJoint(PhysicalHandDriver hand, Vector3 local, bool lockRotation,
            out Vector3 start)
        {
            // Both anchors start at the same world point. PhysX solves the two bodies
            // together, including their contact impulses and the object's mass.
            Vector3 world = transform.TransformPoint(local);
            start = Quaternion.Inverse(hand.Body.rotation) * (world - hand.Body.position);
            var joint = gameObject.AddComponent<ConfigurableJoint>();
            joint.autoConfigureConnectedAnchor = false;
            joint.connectedBody = hand.Body;
            joint.anchor = local;
            joint.connectedAnchor = start;
            // A bounded, damped drive absorbs contact impulses. The linear limit
            // prevents a heavy object from drifting away from the hand.
            joint.xMotion = joint.yMotion = joint.zMotion = ConfigurableJointMotion.Limited;
            joint.linearLimit = new SoftJointLimit { limit = 0.10f };
            float mass = Mathf.Clamp(body.mass, 0.1f, 18f);
            float reducedMass = mass * hand.Body.mass / (mass + hand.Body.mass);
            float spring = Mathf.Clamp(480f + mass * 100f, 490f, 1100f);
            float damping = 2f * Mathf.Sqrt(spring * reducedMass) * 1.05f;
            var linear = new JointDrive { positionSpring = spring, positionDamper = damping, maximumForce = Mathf.Clamp(140f + mass * 9f, 140f, 300f) };
            joint.xDrive = joint.yDrive = joint.zDrive = linear;
            joint.angularXMotion = joint.angularYMotion = joint.angularZMotion = ConfigurableJointMotion.Free;
            if (lockRotation)
            {
                joint.rotationDriveMode = RotationDriveMode.Slerp;
                joint.slerpDrive = new JointDrive { positionSpring = 30f, positionDamper = 3f, maximumForce = 12f };
            }
            joint.enableCollision = false;
            joint.projectionMode = JointProjectionMode.None;
            return joint;
        }

        private static void RemoveGripJoint(ref ConfigurableJoint joint)
        {
            if (joint == null) return;
            joint.xMotion = joint.yMotion = joint.zMotion = ConfigurableJointMotion.Free;
            joint.angularXMotion = joint.angularYMotion = joint.angularZMotion = ConfigurableJointMotion.Free;
            if (Application.isPlaying) Destroy(joint);
            else DestroyImmediate(joint);
            joint = null;
        }

        private static void AdvanceGrip(ConfigurableJoint joint, Vector3 start, ref float elapsed)
        {
            if (joint == null) return;
            elapsed += Time.fixedDeltaTime;
            float t = Mathf.Clamp01(elapsed / 0.12f);
            t = t * t * (3f - 2f * t);
            joint.connectedAnchor = Vector3.Lerp(start, Vector3.forward * 0.075f, t);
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
                    RemoveGripJoint(ref secondaryJoint);
                    hand.SetLoaded(false);
                    StartCoroutine(RestoreHandCollision(hand));
                }
                else Release(hand.Velocity);
                return;
            }
            if (hand == secondaryOwner)
            {
                secondaryOwner = null;
                RemoveGripJoint(ref secondaryJoint);
                hand.SetLoaded(false);
                StartCoroutine(RestoreHandCollision(hand));
                return;
            }
            RemoveGripJoint(ref primaryJoint);
            RemoveGripJoint(ref secondaryJoint);
            physicalOwner = secondaryOwner;
            secondaryOwner = null;
            localAnchor = secondaryAnchor;
            primaryJoint = CreateGripJoint(physicalOwner, localAnchor, true, out primaryStart);
            primaryTime = 0f;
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
            EndSupport();
            RemoveGripJoint(ref primaryJoint);
            RemoveGripJoint(ref secondaryJoint);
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
            body.useGravity = !SandboxController.FloatItems;
            body.linearVelocity = Vector3.ClampMagnitude(velocity, 6f);
            BeginSettling();
            WorldAudio.Play(WorldAudio.Effect.Grab, transform.position, 0.35f);
        }

        public int SnapshotId { get; private set; } = -1;
        public void SetSnapshotId(int id) => SnapshotId = id;

        public bool AtHome
        {
            get
            {
                if (homeParent != null && transform.parent == homeParent)
                    return (transform.localPosition - homeLocalPosition).sqrMagnitude < 0.0004f
                        && Quaternion.Angle(transform.localRotation, homeLocalRotation) < 2f;
                return (transform.position - homePosition).sqrMagnitude < 0.0004f
                    && Quaternion.Angle(transform.rotation, homeRotation) < 2f;
            }
        }

        public bool RestoreWorldPose(Vector3 position, Quaternion rotation)
        {
            if (held || body == null) return false;
            if (!ResetToHome()) return false;
            if (AtHome && (transform.position - position).sqrMagnitude < 0.0004f
                && Quaternion.Angle(transform.rotation, rotation) < 2f) return true;
            transform.SetParent(null, true);
            body.position = position; body.rotation = rotation;
            body.isKinematic = false; body.useGravity = !SandboxController.FloatItems;
            body.linearVelocity = Vector3.zero; body.angularVelocity = Vector3.zero;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            return true;
        }

        private bool[] npcShapeStates;

        public bool TakeForNpc(Transform grip)
        {
            if (held || body == null || grip == null) return false;
            held = true;
            body.collisionDetectionMode = CollisionDetectionMode.Discrete;
            body.isKinematic = true;
            npcShapeStates = new bool[itemShapes.Length];
            for (int i = 0; i < itemShapes.Length; i++)
            {
                if (itemShapes[i] == null) continue;
                npcShapeStates[i] = itemShapes[i].enabled;
                itemShapes[i].enabled = false;
            }
            transform.SetParent(grip, false);
            transform.localPosition = Vector3.zero;
            transform.localRotation = Quaternion.identity;
            return true;
        }

        public bool TransferFromNpc(PhysicalHandDriver hand)
        {
            if (npcShapeStates == null || hand == null || !hand.Tracked) return false;
            Vector3 position = transform.position;
            ReleaseFromNpc(position);
            return TryHold(hand);
        }

        public void ReleaseFromNpc(Vector3 position)
        {
            if (npcShapeStates == null || body == null) return;
            transform.SetParent(null, true);
            body.position = position;
            held = false;
            body.isKinematic = false;
            body.useGravity = !SandboxController.FloatItems;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            for (int i = 0; i < itemShapes.Length; i++)
                if (itemShapes[i] != null) itemShapes[i].enabled = npcShapeStates[i];
            npcShapeStates = null;
            BeginSettling();
        }

        private void BeginSettling()
        {
            settleUntil = Time.time + 3f;
            stableContactSince = -1f; lastSupport = -1f;
        }
        private void OnCollisionStay(Collision collision)
        {
            if (held || Time.time > settleUntil) return;
            for (int i = 0; i < collision.contactCount; i++)
                if (collision.GetContact(i).normal.y > 0.65f) { lastSupport = Time.time; break; }
        }
        private void SettleOnSupport()
        {
            if (body == null || body.isKinematic || held || Time.time > settleUntil || Time.time - lastSupport > 0.12f) return;
            if (body.linearVelocity.sqrMagnitude > 0.025f || body.angularVelocity.sqrMagnitude > 0.09f)
            { stableContactSince = -1f; return; }
            if (stableContactSince < 0f) stableContactSince = Time.time;
            body.linearVelocity *= 0.94f;
            body.angularVelocity *= 0.90f;
            if (Time.time - stableContactSince > 0.55f) { body.Sleep(); settleUntil = 0f; }
        }

        public void PrepareSpawn()
        {
            Initialize();
            homeParent = null;
            homePosition = transform.position;
            homeRotation = transform.rotation;
            body.isKinematic = false;
            body.useGravity = !SandboxController.FloatItems;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
        }

        public void ApplyGravitySetting()
        {
            if (body != null && !body.isKinematic && !held) body.useGravity = !SandboxController.FloatItems;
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
            SettleOnSupport();
            SupportLargeItem();
            if (held && physicalOwner != null && physicalOwner.Tracked)
            {
                AdvanceGrip(primaryJoint, primaryStart, ref primaryTime);
                if (secondaryOwner != null)
                {
                    if (secondaryOwner.Tracked) AdvanceGrip(secondaryJoint, secondaryStart, ref secondaryTime);
                    else ReleaseHand(secondaryOwner);
                }
            }
            else if (held && physicalOwner != null && !physicalOwner.Tracked) ReleaseHand(physicalOwner);
            else if (!held && body != null && !body.isKinematic && body.position.y < -8f)
                ResetToHome();
        }

        private void OnDestroy()
        {
            EndSupport();
            RemoveGripJoint(ref primaryJoint);
            RemoveGripJoint(ref secondaryJoint);
            if (physicalOwner != null) { IgnoreHand(physicalOwner, false); physicalOwner.SetLoaded(false); }
            if (secondaryOwner != null) { IgnoreHand(secondaryOwner, false); secondaryOwner.SetLoaded(false); }
        }
    }
}
