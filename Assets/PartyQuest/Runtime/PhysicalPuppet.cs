using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace PartyQuest
{
    public sealed class PuppetPart : MonoBehaviour
    {
        public PhysicalPuppet Owner { get; internal set; }
        public CharacterContacts.Limb Limb { get; internal set; }
    }

    // Bodies are allocated only when a character is touched. They live outside
    // the navigation hierarchy so moving the avatar cannot teleport the physics.
    [DefaultExecutionOrder(-40)]
    public sealed class PhysicalPuppet : MonoBehaviour
    {
        private sealed class Node
        {
            public Transform bone;
            public Rigidbody body;
            public CapsuleCollider collider;
            public ConfigurableJoint joint;
            public int parent;
            public Quaternion startLocal, jointSpace, desiredLocal;
            public CharacterContacts.Limb limb;
        }
        private sealed class Grip
        {
            public PhysicalHandDriver hand;
            public ConfigurableJoint joint;
            public CharacterContacts.Limb limb;
        }
        private readonly List<Node> nodes = new List<Node>(15);
        private readonly Grip[] grips = new Grip[8];
        private readonly RaycastHit[] groundHits = new RaycastHit[32];
        private CharacterRig rig;
        private HouseActor actor;
        private GameObject physicsRoot;
        private Vector3 hipLocal;
        private Quaternion upright;
        private float activated, lastInteraction;
        private bool built;
        public bool Active { get; private set; }
        public int PartCount => nodes.Count;
        public bool IsHolding => Holding;
        public CharacterContacts Contacts { get; private set; }
        private bool Holding
        {
            get { for (int i = 0; i < grips.Length; i++) if (grips[i] != null) return true; return false; }
        }

        private bool Build()
        {
            if (built) return nodes.Count >= 3;
            built = true;
            rig = GetComponent<CharacterRig>(); actor = GetComponent<HouseActor>();
            Contacts = GetComponent<CharacterContacts>();
            if (rig == null || actor == null || Contacts == null) return false;
            Transform hips = rig.FindBone("hip", "hips"), chest = rig.FindBone("chest", "chestUpper", "chestLower");
            Transform head = rig.FindBone("head"), abdomen = rig.FindBone("abdomen2", "abdomenUpper", "abdomen");
            if (hips == null || chest == null || head == null) return false;
            physicsRoot = new GameObject("Physical puppet " + name);
            physicsRoot.SetActive(false);
            Vector3 right = transform.right, up = transform.up;
            Add(hips, hips.position - right * 0.07f, hips.position + right * 0.07f, 0.135f, 12f, -1, 0, CharacterContacts.Limb.None);
            Add(chest, abdomen != null ? abdomen.position : hips.position + up * 0.15f,
                head.position - up * 0.12f, 0.16f, 19f, 0, 28, CharacterContacts.Limb.None);
            Add(head, head.position + up * 0.04f, head.position + up * 0.16f, 0.09f, 4.5f, 1, 35, CharacterContacts.Limb.None);
            AddArm(true, 1); AddArm(false, 1);
            AddLeg(true, 0); AddLeg(false, 0);
            return true;
        }
        private void AddArm(bool left, int parent)
        {
            string s = left ? "l" : "r";
            var upper = rig.FindBone(s + "ShldrBend", s + "Shldr", left ? "LeftArm" : "RightArm");
            var fore = rig.FindBone(s + "ForearmBend", s + "Forearm", left ? "LeftForeArm" : "RightForeArm");
            var hand = rig.FindBone(s + "Hand", left ? "LeftHand" : "RightHand");
            var finger = rig.FindBone(s + "Mid1");
            if (upper == null || fore == null || hand == null) return;
            var limb = left ? CharacterContacts.Limb.LeftArm : CharacterContacts.Limb.RightArm;
            int u = Add(upper, upper.position, fore.position, 0.055f, 2.5f, parent, 100, limb);
            int f = Add(fore, fore.position, hand.position, 0.045f, 1.8f, u, 105, limb);
            Add(hand, hand.position, finger != null ? finger.position : hand.position + hand.forward * 0.07f,
                0.035f, 0.65f, f, 40, limb);
        }
        private void AddLeg(bool left, int parent)
        {
            string s = left ? "l" : "r";
            var thigh = rig.FindBone(s + "ThighBend", s + "Thigh", left ? "LeftUpLeg" : "RightUpLeg");
            var shin = rig.FindBone(s + "Shin", left ? "LeftLeg" : "RightLeg");
            var foot = rig.FindBone(s + "Foot", left ? "LeftFoot" : "RightFoot");
            if (thigh == null || shin == null || foot == null) return;
            var limb = left ? CharacterContacts.Limb.LeftLeg : CharacterContacts.Limb.RightLeg;
            int t = Add(thigh, thigh.position, shin.position, 0.08f, 8f, parent, 75, limb);
            int s1 = Add(shin, shin.position, foot.position, 0.06f, 3.5f, t, 90, limb);
            Add(foot, foot.position - transform.forward * 0.035f, foot.position + transform.forward * 0.14f,
                0.045f, 1.1f, s1, 35, limb);
        }
        private int Add(Transform bone, Vector3 a, Vector3 b, float radius, float mass, int parent,
            int limit, CharacterContacts.Limb limb)
        {
            var go = new GameObject("Puppet " + bone.name);
            go.transform.SetParent(physicsRoot.transform, false);
            go.transform.SetPositionAndRotation(bone.position, bone.rotation);
            var part = go.AddComponent<PuppetPart>(); part.Owner = this; part.Limb = limb;
            var shape = new GameObject("Contact");
            shape.transform.SetParent(go.transform, false);
            shape.transform.position = (a + b) * 0.5f;
            if ((b - a).sqrMagnitude > 0.00001f) shape.transform.rotation = Quaternion.FromToRotation(Vector3.up, b - a);
            var collider = shape.AddComponent<CapsuleCollider>();
            collider.direction = 1; collider.radius = radius * transform.lossyScale.y;
            collider.height = Vector3.Distance(a, b) + 2f * collider.radius;
            collider.contactOffset = 0.008f;
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = mass; rb.linearDamping = 0.25f; rb.angularDamping = 1.4f;
            rb.solverIterations = 12; rb.solverVelocityIterations = 5;
            rb.maxAngularVelocity = 12f; rb.maxDepenetrationVelocity = 2f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            var node = new Node { bone = bone, body = rb, collider = collider, parent = parent, limb = limb };
            if (parent >= 0)
            {
                var joint = go.AddComponent<ConfigurableJoint>();
                joint.autoConfigureConnectedAnchor = false; joint.connectedBody = nodes[parent].body;
                joint.anchor = Vector3.zero;
                joint.connectedAnchor = nodes[parent].body.transform.InverseTransformPoint(bone.position);
                string boneName = bone.name.ToLowerInvariant();
                bool hinge = boneName.Contains("forearm") || boneName.Contains("shin") || boneName.Contains("lowerleg");
                Vector3 axis = transform.right;
                float flex = 0f;
                if (hinge)
                {
                    Vector3 incoming = (bone.position - nodes[parent].bone.position).normalized;
                    Vector3 outgoing = (b - bone.position).normalized;
                    flex = Vector3.Angle(incoming, outgoing);
                    Vector3 bendAxis = Vector3.Cross(incoming, outgoing);
                    if (bendAxis.sqrMagnitude > 0.0025f) axis = bendAxis.normalized;
                    else if (boneName.Contains("forearm")) axis = Vector3.Cross(incoming, transform.forward).normalized;
                    if (axis.sqrMagnitude < 0.5f) axis = transform.right;
                }
                Vector3 secondary = Vector3.ProjectOnPlane(transform.forward, axis).normalized;
                if (secondary.sqrMagnitude < 0.5f) secondary = Vector3.ProjectOnPlane(transform.up, axis).normalized;
                joint.axis = bone.InverseTransformDirection(axis).normalized;
                joint.secondaryAxis = bone.InverseTransformDirection(secondary).normalized;
                joint.xMotion = joint.yMotion = joint.zMotion = ConfigurableJointMotion.Locked;
                joint.angularXMotion = joint.angularYMotion = joint.angularZMotion = ConfigurableJointMotion.Limited;
                float swing = hinge ? 12f : Mathf.Min(limit, limb == CharacterContacts.Limb.None ? 25f : 55f);
                joint.lowAngularXLimit = new SoftJointLimit { limit = hinge ? -Mathf.Min(flex + 8f, 170f) : -limit };
                joint.highAngularXLimit = new SoftJointLimit { limit = hinge ? Mathf.Min(145f - flex, 150f) : limit };
                joint.angularYLimit = joint.angularZLimit = new SoftJointLimit { limit = swing };
                joint.rotationDriveMode = RotationDriveMode.Slerp;
                joint.slerpDrive = new JointDrive { positionSpring = 240f, positionDamper = 28f, maximumForce = 110f };
                joint.projectionMode = JointProjectionMode.PositionAndRotation;
                joint.projectionDistance = 0.08f; joint.projectionAngle = 15f;
                node.joint = joint;
                node.jointSpace = Quaternion.LookRotation(Vector3.Cross(joint.axis, joint.secondaryAxis), joint.secondaryAxis);
            }
            nodes.Add(node); return nodes.Count - 1;
        }

        public bool Activate()
        {
            if (Active) return true;
            if (!Build()) return false;
            hipLocal = transform.InverseTransformPoint(nodes[0].bone.position);
            upright = nodes[0].bone.rotation;
            foreach (var n in nodes) n.body.transform.SetPositionAndRotation(n.bone.position, n.bone.rotation);
            foreach (var n in nodes)
            {
                if (n.parent >= 0) n.startLocal = n.desiredLocal = Quaternion.Inverse(nodes[n.parent].bone.rotation) * n.bone.rotation;
                if (n.joint != null) n.joint.targetRotation = Quaternion.identity;
            }
            actor.SuspendForPhysics(); Contacts.SetPhysical(true);
            Active = true; activated = lastInteraction = Time.time;
            physicsRoot.SetActive(true);
            foreach (var a in nodes)
                foreach (var b in nodes)
                    if (a != b) Physics.IgnoreCollision(a.collider, b.collider, true);
            foreach (var n in nodes) { n.body.linearVelocity = Vector3.zero; n.body.angularVelocity = Vector3.zero; }
            Physics.SyncTransforms();
            return true;
        }
        public bool Grab(CharacterContacts.Limb limb, PhysicalHandDriver hand, Vector3 point)
        {
            if (!Active || hand == null || hand.Body == null || limb == CharacterContacts.Limb.None) return false;
            int slot = ((int)limb - 1) * 2;
            if (grips[slot] != null) slot++;
            if (grips[slot] != null) return false;
            Node best = null; float distance = float.MaxValue;
            foreach (var n in nodes)
            {
                if (n.limb != limb) continue;
                float d = (n.collider.ClosestPoint(point) - point).sqrMagnitude;
                if (d < distance) { best = n; distance = d; }
            }
            if (best == null) return false;
            var joint = best.body.gameObject.AddComponent<ConfigurableJoint>();
            joint.autoConfigureConnectedAnchor = false; joint.connectedBody = hand.Body;
            joint.anchor = best.body.transform.InverseTransformPoint(point);
            joint.connectedAnchor = hand.Body.transform.InverseTransformPoint(point);
            joint.xMotion = joint.yMotion = joint.zMotion = ConfigurableJointMotion.Limited;
            joint.linearLimit = new SoftJointLimit { limit = 0.045f };
            var drive = new JointDrive { positionSpring = 700f, positionDamper = 45f, maximumForce = 230f };
            joint.xDrive = joint.yDrive = joint.zDrive = drive;
            joint.angularXMotion = joint.angularYMotion = joint.angularZMotion = ConfigurableJointMotion.Free;
            joint.enableCollision = false;
            grips[slot] = new Grip { hand = hand, joint = joint, limb = limb };
            IgnoreHand(hand, true); lastInteraction = Time.time; return true;
        }
        private void IgnoreHand(PhysicalHandDriver hand, bool ignore)
        {
            if (hand == null || hand.Shapes == null) return;
            foreach (var n in nodes) foreach (var c in hand.Shapes)
                if (c != null && n.collider != null) Physics.IgnoreCollision(n.collider, c, ignore);
        }
        public void Release(CharacterContacts.Limb limb, PhysicalHandDriver hand)
        {
            for (int i = 0; i < grips.Length; i++)
                if (grips[i] != null && grips[i].limb == limb && grips[i].hand == hand) ReleaseSlot(i);
        }
        private void ReleaseSlot(int slot)
        {
            var grip = grips[slot]; if (grip == null) return;
            if (grip.joint != null)
            {
                grip.joint.xMotion = grip.joint.yMotion = grip.joint.zMotion = ConfigurableJointMotion.Free;
                Destroy(grip.joint);
            }
            grips[slot] = null; lastInteraction = Time.time;
            if (Contacts != null) Contacts.ForgetGrip(grip.limb, grip.hand);
            if (grip.hand != null) StartCoroutine(RestoreCollision(grip.hand));
        }
        private IEnumerator RestoreCollision(PhysicalHandDriver hand)
        {
            yield return new WaitForSeconds(0.15f);
            while (Active && hand != null)
            {
                bool overlap = false;
                foreach (var n in nodes) foreach (var c in hand.Shapes)
                {
                    if (c == null || !c.enabled) continue;
                    if (Physics.ComputePenetration(n.collider, n.collider.transform.position, n.collider.transform.rotation,
                        c, c.transform.position, c.transform.rotation, out _, out _)) overlap = true;
                }
                if (!overlap) break;
                yield return null;
            }
            IgnoreHand(hand, false);
        }
        public void Impulse(Vector3 velocity, Vector3 point)
        {
            if (!Active) return;
            Node best = nodes[0]; float distance = float.MaxValue;
            foreach (var n in nodes)
            {
                float d = (n.collider.ClosestPoint(point) - point).sqrMagnitude;
                if (d < distance) { distance = d; best = n; }
            }
            best.body.AddForceAtPosition(Vector3.ClampMagnitude(velocity * 0.7f, 3f), point, ForceMode.Impulse);
            lastInteraction = Time.time;
        }
        private void Update()
        {
            if (!Active) return;
            transform.position = nodes[0].body.transform.position - transform.TransformVector(hipLocal);
            for (int i = 0; i < grips.Length; i++)
                if (grips[i] != null && (grips[i].hand == null || !grips[i].hand.Tracked)) ReleaseSlot(i);
            if (!Holding && Time.time - lastInteraction > 2.5f && nodes[0].body.linearVelocity.sqrMagnitude < 1.2f)
                TryRecover();
        }
        private void FixedUpdate()
        {
            if (!Active) return;
            foreach (var n in nodes)
            {
                if (n.joint == null) continue;
                Quaternion desired = n.desiredLocal;
                n.joint.targetRotation = Quaternion.Inverse(n.jointSpace) * Quaternion.Inverse(desired) * n.startLocal * n.jointSpace;
            }
            // A bounded support force lets a lightly pushed character regain balance.
            // While held, gravity and joint constraints determine the motion.
            if (Holding) return;
            var hip = nodes[0].body;
            int count = Physics.RaycastNonAlloc(hip.position + Vector3.up * 0.1f, Vector3.down, groundHits, 2.7f, ~4,
                QueryTriggerInteraction.Ignore);
            float floor = float.NegativeInfinity;
            for (int i = 0; i < count; i++)
            {
                var h = groundHits[i];
                if (h.normal.y < 0.65f || h.collider.GetComponentInParent<PuppetPart>() != null
                    || h.collider.GetComponentInParent<CharacterContacts>() != null) continue;
                floor = Mathf.Max(floor, h.point.y);
            }
            if (!float.IsNegativeInfinity(floor))
            {
                float error = floor + 0.89f * transform.lossyScale.y - hip.position.y;
                float force = Mathf.Clamp(hip.mass * 5.3f * 9.81f + error * 750f - hip.linearVelocity.y * 75f, 0f, 1100f);
                hip.AddForce(Vector3.up * force, ForceMode.Force);
                Vector3 torque = HandMath.Torque(hip, upright, Vector3.zero, 2.2f, 90f);
                hip.AddTorque(torque, ForceMode.Force);
            }
        }
        public void ApplyToRig()
        {
            if (!Active) return;
            // Capture the animated pose before writing any physical transforms.
            foreach (var n in nodes)
                if (n.parent >= 0) n.desiredLocal = Quaternion.Inverse(nodes[n.parent].bone.rotation) * n.bone.rotation;
            foreach (var n in nodes) n.bone.SetPositionAndRotation(n.body.transform.position, n.body.transform.rotation);
        }
        public void ResetRigBones()
        {
            if (!Active) return;
            foreach (var n in nodes) rig.ResetRigBone(n.bone);
        }
        [System.Serializable]
        public sealed class PosePart
        {
            public Vector3 position;
            public Quaternion rotation;
        }

        public List<PosePart> CapturePose()
        {
            if (!Active) return null;
            var result = new List<PosePart>(nodes.Count);
            foreach (var n in nodes)
                result.Add(new PosePart { position = n.body.position, rotation = n.body.rotation });
            return result;
        }

        public bool RestorePose(List<PosePart> pose)
        {
            if (pose == null || pose.Count < 3 || pose.Count > 20) return false;
            foreach (var part in pose)
            {
                if (part == null || float.IsNaN(part.position.sqrMagnitude) || part.position.sqrMagnitude > 10000f
                    || float.IsNaN(Quaternion.Dot(part.rotation, part.rotation))
                    || Quaternion.Dot(part.rotation, part.rotation) < 0.5f
                    || Quaternion.Dot(part.rotation, part.rotation) > 1.5f) return false;
            }
            if (!Activate() || pose.Count != nodes.Count) return false;
            for (int i = 0; i < nodes.Count; i++)
            {
                nodes[i].body.position = pose[i].position;
                nodes[i].body.rotation = pose[i].rotation;
                nodes[i].body.linearVelocity = Vector3.zero;
                nodes[i].body.angularVelocity = Vector3.zero;
            }
            lastInteraction = Time.time;
            Physics.SyncTransforms();
            return true;
        }
        private void TryRecover()
        {
            var life = actor != null ? actor.Life : null;
            if (life == null || life.Navigation == null) return;
            Vector3 hip = nodes[0].body.position;
            var filter = new UnityEngine.AI.NavMeshQueryFilter { agentTypeID = life.Navigation.AgentType, areaMask = UnityEngine.AI.NavMesh.AllAreas };
            if (!UnityEngine.AI.NavMesh.SamplePosition(hip, out var hit, 1.8f, filter)) return;
            if (Vector3.Distance(hit.position, hip) > 1.35f || !actor.ResumeFromPhysics(hit.position, transform.rotation)) return;
            rig.BeginRecovery(); ResetRigBones();
            Active = false; physicsRoot.SetActive(false); Contacts.SetPhysical(false);
            Destroy(physicsRoot); physicsRoot = null; nodes.Clear(); built = false;
        }
        public void Dispose()
        {
            Active = false;
            if (physicsRoot != null) { Destroy(physicsRoot); physicsRoot = null; }
        }
        private void OnDestroy() { Dispose(); }
    }
}
